using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Turnos;

namespace PapeleriaPos.Interfaz;

/// <summary>
/// El alta de esta caja en otra PC, por TLS (auditoría 2, A6-12; docs/propuestas/sesion-y-tls.md, decisión 1, «El alta de una caja o un
/// celular nuevo»). Todavía no hay llave del servicio guardada, así que se confía en la primera: la del certificado de esta conexión. El
/// dueño compara su <see cref="Huella"/> con la que enseña Configuración › Cajas en la caja principal antes de escribir su PIN; el usuario
/// y el PIN van fijados a esa misma llave, y la que llega en la respuesta del alta tiene que ser ella. Un alta nunca baja a HTTP.
/// </summary>
public sealed class AltaCifrada : IDisposable
{
    private readonly HttpClient _http;
    private readonly bool _propio;
    private readonly Transporte _transporte;

    private AltaCifrada(Uri direccion, string llaveDelServicio, HttpClient? http = null)
    {
        (Direccion, LlaveDelServicio) = (direccion, llaveDelServicio);
        _propio = http is null;
        _http = http ?? new HttpClient(RedCaja.Manejador(TimeSpan.FromSeconds(2), llaveDelServicio)) { Timeout = RedCaja.TopeInteractivo + RedCaja.Saludo };
        // Sin la llave de esta caja: el alta no la necesita, y una de antes no pasa por TLS. Sin sesión: todavía no entró nadie, y sus
        // rutas (el estado, las opciones y el alta) llevan usuario y PIN en la misma petición.
        _transporte = new Transporte(_http, new ConexionCaja { Servicio = direccion }, sesion: null);
    }

    /// <summary>La dirección TLS de <paramref name="servicio"/>: su IP con el puerto cifrado.</summary>
    private static Uri DireccionCifrada(Uri servicio, int puerto) =>
        new UriBuilder(servicio) { Scheme = Uri.UriSchemeHttps, Port = puerto, Path = "/" }.Uri;

    /// <summary>
    /// Para las pruebas: sobre un cliente que ya llega al servicio (el de memoria, sin TLS de verdad), con la llave que ese servicio dice
    /// tener. El cliente no se cierra con esta.
    /// </summary>
    internal static AltaCifrada SobreCliente(Uri servicio, int puerto, string llaveDelServicio, HttpClient http) =>
        new(DireccionCifrada(servicio, puerto), llaveDelServicio, http);

    /// <summary>La dirección TLS de la caja principal (su IP y el puerto cifrado).</summary>
    public Uri Direccion { get; }

    /// <summary>La llave pública del certificado de esta conexión, como la guarda la caja.</summary>
    public string LlaveDelServicio { get; }

    /// <summary>Lo que compara el dueño: la misma que enseña la caja principal en Configuración › Cajas.</summary>
    public string Huella => HuellaLarga.De(LlaveDelServicio)!;

    /// <summary>
    /// Se conecta por TLS a <paramref name="servicio"/> en <paramref name="puerto"/> y aprende la llave de su certificado. Ahí no viaja nada
    /// secreto (solo <c>api/estado</c>). Si no contesta cifrado (una caja principal sin actualizar), un <see cref="ErrorCaja"/>.
    /// </summary>
    public static async Task<AltaCifrada> AbrirAsync(Uri servicio, int puerto, CancellationToken ct = default)
    {
        var direccion = DireccionCifrada(servicio, puerto);
        string? vista = null;
        using var manejador = new SocketsHttpHandler
        {
            UseProxy = false,
            AllowAutoRedirect = false,
            ConnectTimeout = TimeSpan.FromSeconds(2) + RedCaja.Saludo,
            PooledConnectionLifetime = TimeSpan.Zero,
            SslOptions =
            {
                RemoteCertificateValidationCallback = (_, certificado, _, _) =>
                {
                    vista = LlaveFijada.LlaveDe(certificado);
                    return HuellaLarga.De(vista) is not null;
                },
            },
        };
        using var http = new HttpClient(manejador) { Timeout = TimeSpan.FromSeconds(3) + RedCaja.Saludo };
        try
        {
            using var respuesta = await http.GetAsync(new Uri(direccion, "api/estado"), ct);
            respuesta.EnsureSuccessStatusCode();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            throw new ErrorCaja(SinCifrar, "sin-red-cifrada");
        }
        return new AltaCifrada(direccion, vista ?? throw new ErrorCaja(SinCifrar, "sin-red-cifrada"));
    }

    /// <summary>
    /// Lo que dice la caja cuando la principal no contesta cifrado: puede ser una de antes, o una ya actualizada que no deja entrar por su
    /// puerto cifrado (su firewall, casi siempre). Desde aquí no se distinguen, así que la frase dice qué hacer en los dos casos. Cabe en
    /// tres renglones de la tarjeta del alta (FranjaSinCifrarTests).
    /// </summary>
    public const string SinCifrar =
        "La caja principal no contesta por la red cifrada, y el alta de una caja ya solo va cifrada: actualízala o, si ya está actualizada, "
        + "vuelve a correr ahí su actualización (abre el 5082).";

    /// <summary>El estado de la caja principal, por esta misma conexión.</summary>
    public Task<EstadoServicioDto?> EstadoAsync() => _transporte.GetAsync<EstadoServicioDto>("api/estado");

    public Task<List<SucursalAltaDto>> OpcionesAsync(SolicitudCredenciales credenciales) =>
        _transporte.PostAsync<List<SucursalAltaDto>>("api/alta/opciones", credenciales);

    /// <summary>El alta; si la llave del servicio de la respuesta no es la de esta conexión, un <see cref="ErrorCaja"/> y no se guarda nada.</summary>
    public async Task<AltaCajaDto> AltaAsync(SolicitudAltaCaja solicitud)
    {
        var alta = await _transporte.PostAsync<AltaCajaDto>("api/alta?tipo=caja", solicitud);
        if (!string.Equals(alta.LlaveDelServicio, LlaveDelServicio, StringComparison.Ordinal))
            throw new ErrorCaja("La caja principal contestó el alta con otra llave: no se guardó nada. Vuelve a empezar.", "otra-llave");
        return alta;
    }

    public void Dispose()
    {
        if (_propio)
            _http.Dispose();
    }
}

/// <summary>Cómo abre la pantalla del alta la red cifrada de la caja principal: por TLS de verdad, o lo que pongan las pruebas.</summary>
public class AperturaCifrada
{
    /// <inheritdoc cref="AltaCifrada.AbrirAsync"/>
    public virtual Task<AltaCifrada> AbrirAsync(Uri servicio, int puerto, CancellationToken ct = default) => AltaCifrada.AbrirAsync(servicio, puerto, ct);
}
