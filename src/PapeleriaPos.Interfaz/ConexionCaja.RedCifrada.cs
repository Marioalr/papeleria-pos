namespace PapeleriaPos.Interfaz;

/// <summary>
/// La red cifrada vista desde la conexión de esta caja (auditoría 2, A6-12; docs/propuestas/sesion-y-tls.md, decisiones 1, 2 y 6): a otra
/// PC se habla por TLS, con la llave del servicio fijada, en cuanto la llave de esta caja es de la forma nueva; en esta misma PC (la
/// ventana de la caja principal) sigue el HTTP de siempre por <c>localhost</c>. Lo guarda caja.json.
/// </summary>
public sealed partial class ConexionCaja
{
    /// <summary>El puerto TLS de siempre (el del servicio, <c>Red:PuertoCifrado</c>).</summary>
    public const int PuertoCifradoPorOmision = 5082;

    /// <summary>El puerto TLS de la caja principal: el de siempre, o el que dijo al probar quién es (identidad versión 2).</summary>
    public int PuertoCifrado { get; set; } = PuertoCifradoPorOmision;

    /// <summary>
    /// La llave de esta caja ya es de la forma nueva: la dio un alta por la red cifrada, o se estrenó (decisión 2). Con una de antes, por TLS
    /// solo se puede estrenar la nueva.
    /// </summary>
    public bool LlaveNueva { get; set; }

    /// <summary>Ya habló por TLS con su caja principal: desde entonces, no baja nunca a HTTP (ni a la identidad versión 1).</summary>
    public bool YaHabloTls { get; set; }

    /// <summary>
    /// La llave nueva mientras se estrena (<see cref="EstrenoDeLaLlave"/>): se guarda junto a la de ahora, sin borrar nada, antes de
    /// pedirle al servicio que la acepte. Si algo se corta, al volver se ve cuál de las dos sirve.
    /// </summary>
    public string? LlavePorEstrenar { get; set; }

    /// <summary>
    /// Un solo estreno de la llave a la vez (<see cref="EstrenoDeLaLlave"/>). También lo esperan las peticiones que recibieron 401
    /// <c>caja-sin-alta</c> (<see cref="Transporte"/>): si un estreno cambió la llave mientras iban, el 401 era para la de antes. Es un
    /// campo, no una propiedad: no va a caja.json.
    /// </summary>
    internal readonly SemaphoreSlim UnEstreno = new(1, 1);

    /// <summary>
    /// Al estrenar su llave, el servicio dijo que este equipo es un celular (una caja de PC que nunca abrió turno): no abre turno ni
    /// habla por nadie hasta que el dueño la dé de alta otra vez desde esta PC.
    /// </summary>
    public bool ComoCelular { get; set; }

    /// <summary>
    /// Lo que dice la franja de la caja de esta cuenta de Windows (auditoría 2, A6-13): una cuenta administradora con la caja todavía en la
    /// carpeta común, que se abra desde la cuenta de la venta. Vacío si nada.
    /// </summary>
    public string? AvisoDeLaCuenta { get; init; }

    /// <summary>La caja principal está en esta misma PC: se le habla por <c>localhost</c>, sin TLS.</summary>
    public bool ServicioEsEstaPc => Servicio.IsLoopback;

    /// <summary>Por TLS: a otra PC, con la llave del servicio conocida y la de esta caja ya nueva.</summary>
    public bool PorTls => !ServicioEsEstaPc && LlaveDelServicio is not null && LlaveNueva;

    /// <summary>A dónde van las llamadas: por TLS (<see cref="PorTls"/>), o la dirección de siempre.</summary>
    public Uri Destino => PorTls ? Cifrada(Servicio) : Servicio;

    /// <summary>La dirección TLS de un servicio: el mismo equipo, en <see cref="PuertoCifrado"/>.</summary>
    public Uri Cifrada(Uri servicio) => new UriBuilder(servicio) { Scheme = Uri.UriSchemeHttps, Port = PuertoCifrado, Path = "/" }.Uri;
}
