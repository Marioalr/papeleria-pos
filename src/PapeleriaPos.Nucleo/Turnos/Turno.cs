using System.Security.Cryptography;
using System.Text;

namespace PapeleriaPos.Nucleo.Turnos;

/// <summary>
/// Una caja de la sucursal. Lo que se registra en línea sale sin letra (<see cref="Ventas.Folios"/>): la serie de una caja secundaria solo
/// sirve para lo que cobra sin conexión (B-000123), y la caja principal no lleva.
/// </summary>
public class Caja : IVersionado
{
    public Guid Id { get; set; } = Ids.Nuevo();
    public Guid SucursalId { get; set; }
    public required string Nombre { get; set; }

    /// <summary>
    /// Única por sucursal: B, C… en las secundarias (la de sus folios sin conexión; «CEL», el celular, que no vende); vacía
    /// (<see cref="Ventas.Folios.SinLetra"/>) en la caja principal.
    /// </summary>
    public required string Serie { get; set; }

    public bool EsPrincipal { get; set; }
    public bool Activa { get; set; } = true;

    /// <summary>Huella de la llave del equipo dado de alta como esta caja. Vacía: ningún equipo la usa.</summary>
    public string? LlaveHuella { get; private set; }

    /// <summary>Nombre de la PC dada de alta (para reconocerla en la lista).</summary>
    public string? Equipo { get; private set; }

    public DateTime? AltaUtc { get; private set; }

    /// <summary>
    /// La impresora de tickets de esta caja como la tiene su ventana (<c>Impresora</c> de caja.json): «tcp://ip:9100» (en la red: el
    /// servicio le manda directo lo que cobra el celular), el nombre de una impresora de Windows (lo imprime la ventana de la caja) o
    /// vacía (sin impresora). Null: su ventana todavía no lo ha dicho. La dice la ventana cada vez que pregunta qué imprimir
    /// (docs/celular-como-caja.md, paso 11); el celular nunca le habla a la impresora.
    /// </summary>
    public string? ImpresoraDeTickets { get; private set; }

    /// <summary>Lo que dice la ventana de la caja de su impresora de tickets. Regresa si cambió.</summary>
    public bool PonerImpresoraDeTickets(string? impresora)
    {
        var nueva = (impresora ?? "").Trim();
        if (nueva.Length > LargoImpresora)
            nueva = nueva[..LargoImpresora];
        if (ImpresoraDeTickets == nueva)
            return false;
        ImpresoraDeTickets = nueva;
        return true;
    }

    public const int LargoImpresora = 200;

    public long Version { get; set; }
    public DateTime ModificadoUtc { get; set; }

    /// <summary>
    /// Da de alta un equipo como esta caja; el que tenía antes deja de servir. Devuelve la llave, que solo ve el equipo. Su huella nace en
    /// la forma nueva, con el tipo de equipo que dijo el alta (auditoría 2, A6-12): nunca hay uno por omisión.
    /// </summary>
    public string DarDeAlta(string equipo, DateTime ahoraUtc, TipoEquipo tipo)
    {
        var llave = LlaveCaja.Nueva();
        LlaveHuella = LlaveCaja.Huella(llave, tipo);
        Equipo = string.IsNullOrWhiteSpace(equipo) ? null : equipo.Trim();
        AltaUtc = ahoraUtc;
        return llave;
    }

    /// <summary>
    /// El equipo estrena llave (el segundo paso del cambio, ya con la llave nueva; docs/propuestas/sesion-y-tls.md, decisión 2): su huella
    /// queda en la forma nueva, con ese tipo, y la de antes deja de servir. El equipo, su nombre y su alta no cambian. Regresa la huella
    /// que se reemplazó, para recordarla (si vuelve a llegar, alguien más tenía esa llave).
    /// </summary>
    public string EstrenarLlave(string llaveNueva, TipoEquipo tipo)
    {
        var anterior = LlaveHuella ?? throw new InvalidOperationException($"{Nombre} no tiene equipo dado de alta.");
        LlaveHuella = LlaveCaja.Huella(llaveNueva, tipo);
        return anterior;
    }

    /// <summary>El tipo que dice la huella de su llave; null sin equipo o con una llave de antes (que todavía no lo dice).</summary>
    public TipoEquipo? Tipo => LlaveHuella is { } huella ? LlaveCaja.TipoDe(huella) : null;

    /// <summary>El equipo deja de poder usar el servicio; la caja, sus ventas y su serie se quedan.</summary>
    public void QuitarEquipo()
    {
        LlaveHuella = null;
        Equipo = null;
        AltaUtc = null;
    }

    public bool TieneEquipo => LlaveHuella is not null;
}

/// <summary>Qué es el equipo dado de alta como una caja: una PC (la ventana de la caja) o el celular (la app).</summary>
public enum TipoEquipo
{
    Caja,
    Celular,
}

/// <summary>
/// La llave con que una caja se identifica ante el servicio. El servicio solo guarda su huella (SHA-256): con la base
/// en la mano no se puede hacer pasar por una caja.
/// <para>
/// La huella tiene dos formas, en la misma columna (<see cref="Caja.LlaveHuella"/>, sin migración; auditoría 2, A6-12,
/// docs/propuestas/sesion-y-tls.md, decisión 2). La de antes (<see cref="HuellaDeAntes"/>, 64 cifras hexadecimales) es de una
/// llave que pudo verse en la red, cuando todo viajaba en claro. La nueva (<see cref="Huella(string, TipoEquipo)"/>) es de una
/// llave que nació o se estrenó por TLS: lleva el tipo de equipo («caja:» o «cel:») y otra codificación del SHA-256 con su propio
/// contexto. Así la forma dice, sin otra columna, si la llave es de antes y qué equipo es.
/// </para>
/// </summary>
public static class LlaveCaja
{
    /// <summary>Con qué se calcula la huella nueva: una huella de otro uso no coincide nunca con esta.</summary>
    private const string Contexto = "papeleria-pos/llave-de-caja/2\n";

    private const string DeCaja = "caja:";
    private const string DeCelular = "cel:";

    public static string Nueva() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>La forma nueva: el tipo y el SHA-256 de la llave con su contexto, en base64 para URL (de 47 o 48 letras).</summary>
    public static string Huella(string llave, TipoEquipo tipo) => (tipo == TipoEquipo.Celular ? DeCelular : DeCaja) + HuellaSinTipo(llave);

    /// <summary>
    /// La forma nueva sin el tipo: la llave del HMAC de la identidad versión 2 (<c>Descubrimiento.PruebaDos</c>). La calculan igual el
    /// servicio, la caja y la app (<c>Identidad.kt</c>), con los mismos casos de prueba.
    /// </summary>
    public static string HuellaSinTipo(string llave) =>
        Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(Contexto + llave))).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>La forma de antes de TLS (SHA-256 en hexadecimal): la de las llaves que pudieron verse en la red.</summary>
    public static string HuellaDeAntes(string llave) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(llave)));

    /// <summary>Las formas en que puede estar guardada la huella de esa llave: la de antes y la nueva de cada tipo.</summary>
    public static string[] Guardadas(string llave)
    {
        var sinTipo = HuellaSinTipo(llave);
        return [HuellaDeAntes(llave), DeCaja + sinTipo, DeCelular + sinTipo];
    }

    /// <summary>Si la huella guardada es de la forma de antes (la llave pudo verse en la red).</summary>
    public static bool EsDeAntes(string huella) => !huella.StartsWith(DeCaja, StringComparison.Ordinal) && !huella.StartsWith(DeCelular, StringComparison.Ordinal);

    /// <summary>El tipo que dice una huella de la forma nueva; null en una de antes.</summary>
    public static TipoEquipo? TipoDe(string huella) =>
        huella.StartsWith(DeCelular, StringComparison.Ordinal) ? TipoEquipo.Celular
        : huella.StartsWith(DeCaja, StringComparison.Ordinal) ? TipoEquipo.Caja
        : null;

    /// <summary>De una huella de la forma nueva, la parte sin el tipo (<see cref="HuellaSinTipo"/>); null en una de antes.</summary>
    public static string? SinTipo(string huella) =>
        huella.StartsWith(DeCelular, StringComparison.Ordinal) ? huella[DeCelular.Length..]
        : huella.StartsWith(DeCaja, StringComparison.Ordinal) ? huella[DeCaja.Length..]
        : null;
}

/// <summary>El tiempo de un cajero en una caja, desde que cuenta el fondo hasta el corte Z del encargado.</summary>
public class Turno
{
    public Guid Id { get; set; } = Ids.Nuevo();
    public Guid SucursalId { get; set; }
    public Guid CajaId { get; set; }
    public Guid CajeroId { get; set; }
    public DateTime AbiertoUtc { get; set; }

    /// <summary>No siempre es el mismo: se cuenta al abrir.</summary>
    public long FondoCentavos { get; set; }

    public DateTime? CerradoUtc { get; set; }

    /// <summary>Abierto en una caja sin conexión con la caja principal.</summary>
    public bool AbiertoEnContingencia { get; set; }

    public bool Abierto => CerradoUtc is null;
}

public enum TipoMovimientoCaja
{
    /// <summary>F7: entra efectivo que no es venta (cambio que se trae, un préstamo).</summary>
    Entrada,
    /// <summary>F8: sale efectivo (retiro, gasto, pago a un proveedor).</summary>
    Salida,
}

public class MovimientoCaja
{
    public Guid Id { get; set; } = Ids.Nuevo();
    public Guid TurnoId { get; set; }
    public TipoMovimientoCaja Tipo { get; set; }

    /// <summary>Siempre positivo; el tipo dice si entra o sale.</summary>
    public long MontoCentavos { get; set; }

    public required string Motivo { get; set; }
    public Guid UsuarioId { get; set; }
    public DateTime FechaUtc { get; set; }

    /// <summary>Hecho en una caja sin conexión con la caja principal; llegó después con la bandeja.</summary>
    public bool EnContingencia { get; set; }

    /// <summary>
    /// Cuándo llegó con la bandeja, si su turno ya tenía corte Z: no entró a ese corte (que no se cambia) y queda para
    /// revisarlo. El efectivo ya entró o salió del cajón, así que no se rechaza.
    /// </summary>
    public DateTime? FueraDeCorteUtc { get; set; }

    /// <summary>
    /// Cuándo se canceló, si era una equivocada (2026-10-22; antes se compensaba con la contraria): el corte ya no la cuenta y
    /// dice que se canceló. Solo en su mismo turno, antes de su corte.
    /// </summary>
    public DateTime? CanceladoUtc { get; private set; }

    public Guid? CanceladoPorId { get; private set; }
    public string? MotivoCancelacion { get; private set; }

    /// <summary>
    /// El Id de la solicitud que la canceló (la da la caja): si la misma llega otra vez porque se perdió la respuesta, ya está
    /// hecha y no es un error (revisión del PR #133).
    /// </summary>
    public Guid? CancelacionId { get; private set; }

    public bool Cancelado => CanceladoUtc is not null;

    /// <summary>La cancela, con motivo. El permiso, el turno y el piloto los revisa quien la guarda.</summary>
    /// <param name="cancelacionId">El de la solicitud de la caja, para reconocerla si llega otra vez.</param>
    public void Cancelar(Guid usuarioId, string motivo, DateTime ahoraUtc, Guid? cancelacionId = null)
    {
        if (Cancelado)
            throw new InvalidOperationException($"Esa {(Tipo == TipoMovimientoCaja.Entrada ? "entrada" : "salida")} ya se canceló.");
        if (string.IsNullOrWhiteSpace(motivo))
            throw new ArgumentException("La cancelación lleva motivo.");
        (CanceladoUtc, CanceladoPorId, MotivoCancelacion, CancelacionId) = (ahoraUtc, usuarioId, motivo.Trim(), cancelacionId);
    }
}

public enum MotivoApertura
{
    Venta,
    SinVenta,

    /// <summary>Un abono a la cuenta de un cliente en efectivo (o su cancelación), o su saldo a favor que se le devuelve.</summary>
    Abono,
}

/// <summary>Cada vez que se abre el cajón: con una venta o sin ella.</summary>
public class AperturaCajon
{
    public Guid Id { get; set; } = Ids.Nuevo();
    public Guid CajaId { get; set; }
    public Guid? TurnoId { get; set; }
    public Guid UsuarioId { get; set; }
    public MotivoApertura Motivo { get; set; }
    public Guid? VentaId { get; set; }
    public string? Nota { get; set; }
    public DateTime FechaUtc { get; set; }
}
