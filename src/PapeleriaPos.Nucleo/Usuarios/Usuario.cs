namespace PapeleriaPos.Nucleo.Usuarios;

/// <summary>
/// De antes de la entrega 1: ya no hay roles, cada usuario tiene sus permisos (<see cref="Control.PermisoUsuario"/>). Nada
/// decide con esto: solo dice qué permisos recibe, al migrar, un usuario de antes (<see cref="Control.PermisosDeRoles"/>).
/// </summary>
public enum Rol
{
    Cajero,
    Encargado,
    Dueno,
}

public enum ResultadoPin
{
    Correcto,
    Incorrecto,
    /// <summary>Demasiados intentos fallidos: hay que esperar.</summary>
    Bloqueado,

    /// <summary>
    /// Todavía no tiene PIN (vino de eleventa, 2026-10-25): no entra hasta que el dueño se lo ponga, y no cuenta como intento
    /// fallido (<see cref="FichasEntrada.SinPin"/>).
    /// </summary>
    SinPin,
}

/// <summary>Quien usa el POS. En la caja entra con su usuario y un PIN corto, para cambiar de cajero rápido.</summary>
public class Usuario : IVersionado
{
    /// <summary>Los PIN malos seguidos de cada vuelta: al quinto, la cuenta espera.</summary>
    public const int IntentosPermitidos = 5;

    /// <summary>
    /// La primera espera. El freno es de la cuenta, desde cualquier aparato o dirección (auditoría 2, A6-18): cada bloqueo seguido espera el
    /// doble (5, 10, 20… minutos) hasta <see cref="EsperaMaxima"/>, como el freno de cada aparato. Así, quien prueba PIN desde varias
    /// direcciones ya no saca unos 1,440 al día, sino unos 30. Vuelve a cero con un PIN bueno, con uno nuevo o a <see cref="Olvido"/> sin
    /// bloquearse.
    /// </summary>
    public static readonly TimeSpan TiempoDeBloqueo = TimeSpan.FromMinutes(5);

    /// <summary>Lo más que espera la cuenta: de ahí en adelante, cinco PIN cada vez.</summary>
    public static readonly TimeSpan EsperaMaxima = TimeSpan.FromHours(4);

    /// <summary>Sin bloquearse este tiempo desde que terminó la última espera, la cuenta empieza otra vez con la primera.</summary>
    public static readonly TimeSpan Olvido = TimeSpan.FromDays(1);

    public Guid Id { get; set; } = Ids.Nuevo();
    public required string Nombre { get; set; }

    /// <summary>Único: con él se entra.</summary>
    public required string NombreUsuario { get; set; }

    public string PinHash { get; private set; } = "";

    /// <summary>De antes de la entrega 1 (ver <see cref="Usuarios.Rol"/>): la columna se queda, pero ya no decide nada.</summary>
    public Rol Rol { get; set; } = Rol.Cajero;

    /// <summary>
    /// La primera cuenta: la que se crea al instalar, con todos los permisos (al migrar, el dueño). Solo se dice en
    /// «Usuarios y permisos»; no tiene nada que los demás no puedan tener.
    /// </summary>
    public bool PrimeraCuenta { get; set; }

    /// <summary>Vacío: entra en todas las sucursales (el dueño de antes).</summary>
    public Guid? SucursalId { get; set; }

    /// <summary>
    /// El <c>USUARIOS.ID</c> de eleventa de quien vino de allá (importar-eleventa o la lectura del piloto, 2026-10-25): con él se
    /// le anota en eleventa lo que hace en la caja 2. Uno por sucursal. Vacío: se dio de alta aquí (lo suyo va a eleventa a
    /// nombre del cajero de la configuración, <c>Eleventa:Cajero</c>). De eleventa solo se traen el número y el nombre, nunca su
    /// clave.
    /// </summary>
    public int? EleventaId { get; set; }

    public bool Activo { get; set; } = true;

    /// <summary>
    /// En la base (la columna <c>IntentosFallidos</c>, sin migración): los PIN malos seguidos desde el último bueno, de todas las vueltas.
    /// De ahí salen los de esta vuelta (<see cref="IntentosFallidos"/>) y cuántas veces se ha bloqueado seguidas (<see cref="Bloqueos"/>).
    /// </summary>
    private int _intentosFallidos;

    /// <summary>Los PIN malos de esta vuelta (de 0 a 4): lo que dice «te quedan N intentos».</summary>
    public int IntentosFallidos => _intentosFallidos % IntentosPermitidos;

    /// <summary>Cuántas veces seguidas se ha bloqueado la cuenta desde su último PIN bueno.</summary>
    public int Bloqueos => _intentosFallidos / IntentosPermitidos;

    public DateTime? BloqueadoHastaUtc { get; private set; }

    /// <summary>Lo que espera la cuenta en su bloqueo número <paramref name="bloqueo"/> (el primero, 1): el doble cada vez, hasta <see cref="EsperaMaxima"/>.</summary>
    public static TimeSpan EsperaDelBloqueo(int bloqueo) =>
        bloqueo >= 7 ? EsperaMaxima : TimeSpan.FromTicks(Math.Min(TiempoDeBloqueo.Ticks << Math.Max(bloqueo - 1, 0), EsperaMaxima.Ticks));

    public long Version { get; set; }
    public DateTime ModificadoUtc { get; set; }

    /// <summary>
    /// Ya tiene PIN. Los que vienen de eleventa llegan sin él (2026-10-25): su ficha sale en la entrada, pero no entran ni
    /// autorizan hasta que el dueño se lo pone en «Usuarios y permisos» (o con <c>pin-usuario</c>).
    /// </summary>
    public bool TienePin => PinHash.Length > 0;

    /// <summary>Un PIN nuevo empieza sin intentos fallidos ni espera.</summary>
    public void EstablecerPin(string pin)
    {
        PinHash = Pin.Hash(pin);
        (_intentosFallidos, BloqueadoHastaUtc) = (0, null);
    }

    public ResultadoPin VerificarPin(string pin, DateTime ahoraUtc)
    {
        // Dado de baja no entra, tenga PIN o no: lo mismo que quien no existe, sin sumar intentos (revisión del PR #144; antes, uno
        // sin PIN oía «Todavía no tienes PIN…», que dice que la cuenta existe, y la caja sin conexión le decía otra cosa).
        if (!Activo)
            return ResultadoPin.Incorrecto;
        // Sin PIN no hay nada que adivinar: no suma intentos (si no, se bloquearía antes de tener uno).
        if (!TienePin)
            return ResultadoPin.SinPin;
        if (BloqueadoHastaUtc is { } hasta && ahoraUtc < hasta)
            return ResultadoPin.Bloqueado;

        if (Pin.Verificar(pin, PinHash))
        {
            _intentosFallidos = 0;
            BloqueadoHastaUtc = null;
            return ResultadoPin.Correcto;
        }

        // Un día sin bloquearse desde la última espera: empieza otra vez con la primera (los de esta vuelta se quedan).
        if (BloqueadoHastaUtc is { } ultima && ahoraUtc - ultima >= Olvido)
        {
            _intentosFallidos = IntentosFallidos;
            BloqueadoHastaUtc = null;
        }
        _intentosFallidos++;
        if (IntentosFallidos == 0)
        {
            BloqueadoHastaUtc = ahoraUtc + EsperaDelBloqueo(Bloqueos);
            return ResultadoPin.Bloqueado;
        }
        return ResultadoPin.Incorrecto;
    }
}
