using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Datos;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Control;
using PapeleriaPos.Nucleo.Usuarios;

namespace PapeleriaPos.Servicio;

/// <summary>
/// Quién entró, en el servicio (auditoría 2, R4 y A6-17; docs/propuestas/sesion-y-tls.md, decisión 4): al entrar con su PIN, la caja recibe
/// en la cabecera <see cref="Encabezado"/> un texto al azar, y lo manda en cada petición junto a su llave. Las rutas que reciben el id de
/// quien hace la acción lo comparan con el de la sesión (<see cref="SesionEnLasRutas"/>).
/// <para>
/// Solo se guarda la huella (SHA-256) de cada sesión, con la persona, la huella de la llave con que se entró, cuándo vence y el hash del PIN
/// de esa persona tal como estaba guardado (nunca algo sacado del PIN tecleado). Vive en memoria: si el servicio se reinicia, cada caja
/// vuelve a pedir el PIN. Reemplaza a las sesiones del conteo del celular, que vivían aparte.
/// </para>
/// </summary>
public sealed class SesionesDeLaTienda(TimeProvider reloj)
{
    /// <summary>La cabecera de la sesión, de ida y de vuelta. Nunca en la dirección: las direcciones van a registros.</summary>
    public const string Encabezado = RutasDeLaRedCifrada.EncabezadoSesion;

    /// <summary>
    /// La cabecera que dice, al entrar, que quien administra tiene que poner su PIN nuevo antes de cualquier otra cosa
    /// (<see cref="Nucleo.Usuarios.PinDeQuienAdministra"/>).
    /// </summary>
    public const string EncabezadoPinNuevo = RutasDeLaRedCifrada.EncabezadoPinNuevo;

    /// <summary>Con qué se entró: dice cuánto dura y si cierra la anterior.</summary>
    public enum Uso
    {
        /// <summary>Una caja con su ficha y su PIN (también la caja en el navegador de esta PC): más que un turno.</summary>
        Caja,

        /// <summary>El conteo del celular (<c>/conteo</c>, por la página de esta PC): como antes.</summary>
        Conteo,

        /// <summary>Un guion de esta PC (<c>juntar-datos-piloto.ps1</c>): vida corta.</summary>
        Guion,
    }

    /// <summary>Cuánto dura cada una. Sin vencimiento por no usarse: el cajero no vuelve a poner el PIN porque no hubo clientes.</summary>
    public static TimeSpan Duracion(Uso uso) => uso switch
    {
        Uso.Caja => TimeSpan.FromHours(16),
        Uso.Conteo => TimeSpan.FromHours(8),
        _ => TimeSpan.FromMinutes(15),
    };

    /// <summary>
    /// Cada cuánto se vuelve a leer el PIN de cada persona con sesión (lo cambió <c>pin-usuario</c>, en otro proceso) y si administra (le
    /// dieron el permiso desde otra caja o desde el central).
    /// </summary>
    public static readonly TimeSpan RevisarLosPinCada = TimeSpan.FromMinutes(2);

    /// <summary>
    /// Una sesión abierta. <see cref="PinPorCambiar"/>: quien administra entró con un PIN de antes y solo puede poner el nuevo.
    /// <see cref="PinDeQuienAdministra"/>: el PIN con que se entró ya es el de quien administra (de 6 cifras y de la red cifrada); si no, y a
    /// esa persona le dan un permiso de quien administra, la sesión se cierra (A6-18: quien administra se cuenta con los permisos de ahora).
    /// </summary>
    public sealed record Abierta(Guid UsuarioId, string Llave, Uso Uso, DateTime VenceUtc, string PinHash, bool PinPorCambiar, bool PinDeQuienAdministra);

    /// <summary>Lo que dice una sesión al revisarla.</summary>
    public enum Estado
    {
        /// <summary>No llegó ninguna.</summary>
        Sin,

        /// <summary>Venció, se cerró, o no es de ninguna (el servicio se reinició).</summary>
        Vencida,

        /// <summary>Es de otra llave: robar una sin la otra no sirve.</summary>
        OtraLlave,

        Vale,
    }

    private readonly ConcurrentDictionary<string, Abierta> _abiertas = new(StringComparer.Ordinal);
    private DateTime _pinesLeidosUtc = DateTime.MinValue;
    private readonly SemaphoreSlim _leyendo = new(1, 1);

    /// <summary>La huella de la llave con que se entra (vacía sin llave: un guion de esta PC).</summary>
    public static string HuellaDeLaLlave(string? llave) =>
        string.IsNullOrEmpty(llave) ? "" : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("papeleria-pos/sesion/llave\n" + llave)));

    private static string Huella(string sesion) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sesion)));

    /// <summary>
    /// Abre una sesión y regresa el texto que va en <see cref="Encabezado"/>. Con la llave de una caja hay una sola: la anterior (otra persona,
    /// o la misma que volvió a entrar) se cierra. Con la de la página (la caja en el navegador y el conteo, en esta PC) cada circuito lleva la
    /// suya: el que la cierra es <c>ClienteCaja</c>, al salir.
    /// </summary>
    public string Abrir(Guid usuarioId, string llave, Uso uso, bool unaPorLlave, string pinHash, bool pinPorCambiar, bool pinDeQuienAdministra)
    {
        var ahora = reloj.GetUtcNow().UtcDateTime;
        foreach (var (huella, vieja) in _abiertas)
        {
            if (vieja.VenceUtc <= ahora || (unaPorLlave && vieja.Llave == llave))
                _abiertas.TryRemove(huella, out _);
        }
        var sesion = Base64Url(RandomNumberGenerator.GetBytes(32));
        _abiertas[Huella(sesion)] = new Abierta(usuarioId, llave, uso, ahora + Duracion(uso), pinHash, pinPorCambiar, pinDeQuienAdministra);
        return sesion;
    }

    /// <summary>Revisa la sesión que llegó con esa llave.</summary>
    public (Estado Estado, Abierta? Sesion) Revisar(string? sesion, string llave)
    {
        if (string.IsNullOrEmpty(sesion))
            return (Estado.Sin, null);
        if (!_abiertas.TryGetValue(Huella(sesion), out var abierta) || abierta.VenceUtc <= reloj.GetUtcNow().UtcDateTime)
            return (Estado.Vencida, null);
        return CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(abierta.Llave), Encoding.ASCII.GetBytes(llave))
            ? (Estado.Vale, abierta)
            : (Estado.OtraLlave, null);
    }

    /// <summary>Cierra esa sesión (salir).</summary>
    public void Cerrar(string? sesion)
    {
        if (!string.IsNullOrEmpty(sesion))
            _abiertas.TryRemove(Huella(sesion), out _);
    }

    /// <summary>Cierra las de esa persona (se le cambió el PIN, se dio de baja), menos <paramref name="excepto"/>.</summary>
    public void CerrarDe(Guid usuarioId, string? excepto = null)
    {
        var quedarse = string.IsNullOrEmpty(excepto) ? null : Huella(excepto);
        foreach (var (huella, abierta) in _abiertas)
        {
            if (abierta.UsuarioId == usuarioId && huella != quedarse)
                _abiertas.TryRemove(huella, out _);
        }
    }

    /// <summary>
    /// Quien entró ya puso su PIN nuevo: su sesión sigue, ya sin <see cref="Abierta.PinPorCambiar"/>, con el hash nuevo.
    /// <paramref name="pinDeQuienAdministra"/> solo es verdadero si el PIN nuevo cumple con el de quien administra (6 cifras); si es de 4
    /// cifras (un cajero), un ascenso posterior seguirá cerrando esta sesión (auditoría 2, A6-18).
    /// </summary>
    public void PinPuesto(string sesion, string pinHash, bool pinDeQuienAdministra)
    {
        var huella = Huella(sesion);
        if (_abiertas.TryGetValue(huella, out var abierta))
            _abiertas.TryUpdate(huella, abierta with { PinHash = pinHash, PinPorCambiar = false, PinDeQuienAdministra = pinDeQuienAdministra }, abierta);
    }

    /// <summary>Cuántas hay abiertas (las pruebas).</summary>
    public int Cuantas => _abiertas.Count;

    /// <summary>
    /// Que la siguiente petición con sesión vuelva a leer los PIN y los permisos (<see cref="RevisarLosPinAsync"/>) sin esperar
    /// <see cref="RevisarLosPinCada"/>: se acaban de cambiar permisos en esta caja.
    /// </summary>
    public void RevisarEnLaSiguiente() => _pinesLeidosUtc = DateTime.MinValue;

    /// <summary>
    /// Cada <see cref="RevisarLosPinCada"/>, vuelve a leer de la base el PIN de cada persona con sesión: la de quien cambió de PIN (también
    /// con <c>pin-usuario</c>, que corre en otro proceso) o se dio de baja se cierra. También la de quien entró con un PIN de cajero y ahora
    /// administra: al entrar otra vez se le pide el de 6 cifras. Lo llama el filtro de la sesión; entre una lectura y otra no lee nada.
    /// </summary>
    public async Task RevisarLosPinAsync(PosDbContext db, CancellationToken ct = default)
    {
        var ahora = reloj.GetUtcNow().UtcDateTime;
        if (ahora - _pinesLeidosUtc < RevisarLosPinCada || _abiertas.IsEmpty || !await _leyendo.WaitAsync(0, ct))
            return;
        try
        {
            var personas = _abiertas.Values.Select(a => a.UsuarioId).Distinct().ToList();
            var pines = await db.Usuarios.AsNoTracking().Where(u => personas.Contains(u.Id))
                .Select(u => new { u.Id, u.PinHash, u.Activo }).ToDictionaryAsync(u => u.Id, ct);
            // La de quien ya solo puede poner su PIN nuevo (PinPorCambiar) se queda: para eso es.
            var conPinDeCajero = _abiertas.Values.Where(a => !a.PinDeQuienAdministra && !a.PinPorCambiar).Select(a => (Guid?)a.UsuarioId).Distinct().ToList();
            var acciones = PinDeQuienAdministra.Acciones.ToList();
            var administran = conPinDeCajero.Count == 0
                ? []
                : (await db.PermisosUsuario.AsNoTracking()
                    .Where(p => conPinDeCajero.Contains(p.UsuarioId) && acciones.Contains(p.Accion) && p.Nivel == NivelPermiso.Permitido)
                    .Select(p => p.UsuarioId!.Value).ToListAsync(ct)).ToHashSet();
            foreach (var (huella, abierta) in _abiertas)
            {
                if (!pines.TryGetValue(abierta.UsuarioId, out var guardado) || !guardado.Activo || guardado.PinHash != abierta.PinHash
                    || (!abierta.PinDeQuienAdministra && !abierta.PinPorCambiar && administran.Contains(abierta.UsuarioId)))
                    _abiertas.TryRemove(huella, out _);
            }
            _pinesLeidosUtc = ahora;
        }
        finally
        {
            _leyendo.Release();
        }
    }

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
