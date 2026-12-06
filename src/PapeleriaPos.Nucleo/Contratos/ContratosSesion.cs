using PapeleriaPos.Nucleo.Turnos;

namespace PapeleriaPos.Nucleo.Contratos;

// Lo nuevo de la sesión y TLS (auditoría 2, grupo 2G; docs/propuestas/sesion-y-tls.md). Va aparte de Contratos.cs, que comparten muchos
// grupos: ninguno de los de antes cambia.

/// <summary>
/// La prueba de identidad versión 2 (<c>api/identidad/2</c>, solo por TLS): la prueba (HMAC, <c>Descubrimiento.PruebaDos</c>), la llave
/// pública del servicio, el puerto TLS en que contestó y la firma de todo eso con la llave del servicio. Después de un cambio de llave
/// planeado, además la llave de antes y la firma con ella de la de ahora (<c>Descubrimiento.MensajeDelCambioDeLlave</c>): un equipo que
/// todavía conoce la de antes aprende la nueva sin darse de alta otra vez.
/// </summary>
public sealed record IdentidadServicioDosDto(string Prueba, string LlaveDelServicio, int PuertoCifrado, string Firma, string? LlaveAnterior = null,
    string? FirmaDelCambio = null);

/// <summary>
/// El primer paso del cambio de llave de un equipo (decisión 2): con su llave de ahora, por TLS (o desde la misma PC, la ventana de la
/// caja principal), dice la huella sin tipo de la nueva (<c>LlaveCaja.HuellaSinTipo</c>). La llave nueva no viaja: en el segundo paso el
/// equipo la usa, y así prueba que la tiene.
/// </summary>
public sealed record SolicitudLlaveNueva(string HuellaSinTipo);

/// <summary>Lo que contesta el segundo paso: la llave nueva ya es la de la caja, con este tipo de equipo.</summary>
public sealed record LlaveEstrenadaDto(TipoEquipo Tipo);

/// <summary>
/// El equipo de una caja como lo enseña Configuración › Cajas (decisión 2): su tipo, si su llave todavía es de la forma de antes (pudo
/// verse en la red) y desde cuándo tiene la nueva (al estrenarla o desde el alta).
/// </summary>
public sealed record EquipoDeCajaDto(Guid CajaId, TipoEquipo Tipo, bool LlaveDeAntes, DateTime? LlaveNuevaDesdeUtc);

/// <summary>
/// El PIN de quien entró, con su sesión (decisión 2, b, y A6-18): quien administra pone el nuevo de 6 cifras antes de cualquier otra cosa,
/// distinto del de antes; un cajero, el suyo de 4 cuando quiera. Escrito dos veces, como en «Usuarios y permisos».
/// </summary>
public sealed record SolicitudMiPin(Guid UsuarioId, string Pin, string PinOtraVez);

/// <summary>
/// La huella larga de la llave del servicio (<c>HuellaLarga</c>), la que compara el dueño al dar de alta un equipo, y la llave completa
/// (para el código QR que lee el celular).
/// </summary>
public sealed record HuellaDelServicioDto(string Huella, string LlaveDelServicio);

/// <summary>Las rutas de la sesión y TLS que usan el servicio y sus clientes.</summary>
public static class RutasDeLaRedCifrada
{
    /// <summary>Quien entró pone su PIN: <c>POST</c> con <see cref="SolicitudMiPin"/> y la sesión.</summary>
    public static string MiPin(Guid cajaId) => $"api/cajas/{cajaId}/sesion/pin";

    /// <summary>Salir: cierra la sesión que trae la petición (<c>POST</c> sin cuerpo).</summary>
    public const string Salir = "api/sesion/salir";

    /// <summary>La cabecera de la sesión, de ida y de vuelta (nunca en la dirección).</summary>
    public const string EncabezadoSesion = "X-Sesion";

    /// <summary>La que dice, al entrar, que quien administra tiene que poner su PIN nuevo antes de cualquier otra cosa.</summary>
    public const string EncabezadoPinNuevo = "X-Sesion-Pin-Nuevo";

    /// <summary>El primer paso del cambio de llave: <c>POST</c> con <see cref="SolicitudLlaveNueva"/>.</summary>
    public static string LlaveNueva(Guid cajaId) => $"api/cajas/{cajaId}/llave-nueva";

    /// <summary>El segundo paso, ya con la llave nueva en su encabezado: <c>POST</c> sin cuerpo.</summary>
    public static string ConfirmarLlaveNueva(Guid cajaId) => $"api/cajas/{cajaId}/llave-nueva/confirmar";

    /// <summary>Los equipos de las cajas (<see cref="EquipoDeCajaDto"/>).</summary>
    public const string Equipos = "api/cajas/equipos";

    /// <summary>La huella larga del servicio (<see cref="HuellaDelServicioDto"/>).</summary>
    public const string HuellaDelServicio = "api/red-cifrada/huella";
}
