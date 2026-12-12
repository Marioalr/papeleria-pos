using System.Net;
using System.Net.Sockets;

namespace PapeleriaPos.Interfaz;

/// <summary>
/// La red de la caja con la caja principal (entrega 5, parte 2, docs/propuesta-interfaz.md, «Rendimiento»): dos clientes
/// HTTP, cada uno con sus conexiones. El interactivo lleva lo que espera el cajero (cobrar, entrar, el turno), con un plazo
/// por operación (<see cref="Transporte"/>); el de fondo, lo que la caja hace sola (el latido, el aviso por SSE, los
/// cambios y la copia completa, la bandeja de salida). Así bajar la copia completa o el aviso, que se queda conectado, no
/// ocupan las conexiones del cobro.
/// <para>
/// Cada conexión, con keepalive de TCP corto: si el Wi-Fi se reconecta y una conexión queda medio muerta (la otra punta ya no
/// la conoce), se descubre en unos segundos y no en minutos; y las conexiones se renuevan cada poco, para no usar una vieja.
/// </para>
/// </summary>
public sealed class RedCaja : IDisposable
{
    /// <summary>Sin nada por una conexión este rato, TCP pregunta si la otra punta sigue ahí.</summary>
    public static readonly TimeSpan KeepAliveTras = TimeSpan.FromSeconds(5);

    /// <summary>Cada cuánto vuelve a preguntar si no contesta.</summary>
    public static readonly TimeSpan KeepAliveCada = TimeSpan.FromSeconds(2);

    /// <summary>Cuántas veces pregunta antes de darla por muerta: en total, unos 11 s sin respuesta.</summary>
    public const int KeepAliveIntentos = 3;

    /// <summary>Lo más que vive una conexión: después se abre otra (barato en la red de la tienda).</summary>
    public static readonly TimeSpan VidaDeLaConexion = TimeSpan.FromMinutes(2);

    /// <summary>Una conexión sin usar este rato se cierra: la siguiente operación abre una nueva, no una que quizá ya murió.</summary>
    public static readonly TimeSpan ConexionSinUsar = TimeSpan.FromSeconds(30);

    /// <summary>
    /// El tope de lo interactivo que no tiene plazo propio (lo de atrás: reportes, el catálogo, el inventario). Lo de la venta
    /// lleva el suyo, mucho menor (<see cref="Transporte.PlazoLectura"/>, <see cref="Transporte.PlazoEscritura"/>).
    /// </summary>
    public static readonly TimeSpan TopeInteractivo = TimeSpan.FromSeconds(15);

    /// <summary>
    /// El tope de un archivo que arma la caja principal (el Excel de un reporte, revisión del PR #134): unos años de tickets
    /// tardan más que lo de atrás, y pasar de <see cref="TopeInteractivo"/> no quiere decir que se haya ido.
    /// </summary>
    public static readonly TimeSpan TopeDescargas = TimeSpan.FromMinutes(2);

    public RedCaja(HttpMessageHandler interactivo, HttpMessageHandler fondo)
    {
        Interactivo = new HttpClient(interactivo) { Timeout = TopeInteractivo };
        // Las mismas conexiones que lo interactivo, con su propio tope.
        Descargas = new HttpClient(interactivo, disposeHandler: false) { Timeout = TopeDescargas };
        // Sin tope propio: el aviso se queda conectado; lo demás lleva su plazo en cada llamada.
        Fondo = new HttpClient(fondo) { Timeout = Timeout.InfiniteTimeSpan };
    }

    /// <summary>
    /// El saludo TLS con la caja principal (auditoría 2, A6-12; docs/propuestas/sesion-y-tls.md, «La primera conexión»): la primera
    /// conexión del programa puede tardar mientras Windows prepara lo suyo. Va aparte de conectar: una caja principal apagada se nota
    /// en lo que tarda conectar, como antes, y un saludo lento no se confunde con «sin conexión». Las operaciones de la venta llevan su
    /// plazo, mucho menor; por eso la ventana calienta la primera conexión al abrir (<see cref="ClienteCaja.CalentarAsync"/>).
    /// </summary>
    public static readonly TimeSpan Saludo = TimeSpan.FromSeconds(15);

    /// <summary>
    /// La de la caja de verdad: conectar a la caja principal tarda en la red de la tienda milisegundos. Por TLS, con la llave del
    /// servicio que tenga la conexión en ese momento; si cambia, las conexiones de antes se tiran.
    /// </summary>
    public static RedCaja Crear(ConexionCaja conexion) =>
        new(new ManejadorDeLaPrincipal(conexion, TimeSpan.FromSeconds(2)), new ManejadorDeLaPrincipal(conexion, TimeSpan.FromSeconds(3)));

    public HttpClient Interactivo { get; }

    /// <summary>Para bajar los archivos que arma la caja principal, con <see cref="TopeDescargas"/>.</summary>
    public HttpClient Descargas { get; }

    public HttpClient Fondo { get; }

    /// <summary>Un manejador con el keepalive de TCP y las conexiones que se renuevan.</summary>
    /// <param name="conectar">Lo más que se espera a conectar (si la caja principal está apagada, falla en este tiempo).</param>
    /// <param name="llaveDelServicio">
    /// Para hablar por TLS: la llave pública del servicio, la única que se acepta (<see cref="LlaveFijada"/>). Entonces el plazo del
    /// manejador es conectar más <see cref="Saludo"/>, y conectar (TCP) lleva el suyo dentro de <see cref="ConectarAsync"/>. Sin ella,
    /// el manejador de siempre, y una dirección <c>https</c> no saluda con nadie.
    /// </param>
    /// <remarks>
    /// Sin proxy: la llave de la caja (X-Caja-Llave) va directo a la caja principal, nunca a un proxy de la red (WPAD). Sin seguir
    /// redirecciones: lo que cuenta es lo que contesta la caja principal, no a dónde mande.
    /// </remarks>
    /// <param name="saludo">Lo más que se espera el saludo TLS (las pruebas lo acortan); sin él, <see cref="Saludo"/>.</param>
    public static SocketsHttpHandler Manejador(TimeSpan conectar, string? llaveDelServicio = null, TimeSpan? saludo = null) => new()
    {
        UseProxy = false,
        AllowAutoRedirect = false,
        ConnectTimeout = llaveDelServicio is null ? conectar : conectar + (saludo ?? Saludo),
        PooledConnectionLifetime = VidaDeLaConexion,
        PooledConnectionIdleTimeout = ConexionSinUsar,
        AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Brotli,
        ConnectCallback = llaveDelServicio is null ? ConectarAsync : (contexto, ct) => ConectarAsync(contexto, conectar, ct),
        SslOptions = { RemoteCertificateValidationCallback = LlaveFijada.Revision(() => llaveDelServicio) },
    };

    /// <summary>Abre la conexión con el keepalive de TCP puesto (<see cref="ConKeepAlive"/>).</summary>
    internal static ValueTask<Stream> ConectarAsync(SocketsHttpConnectionContext contexto, CancellationToken ct) =>
        ConectarAsync(contexto, Timeout.InfiniteTimeSpan, ct);

    /// <summary>
    /// Abre la conexión con el keepalive de TCP puesto, con su propio plazo para conectar (por TLS, el del manejador incluye el saludo).
    /// Si no conecta a tiempo, es «no se pudo conectar», como una caja principal apagada.
    /// </summary>
    internal static async ValueTask<Stream> ConectarAsync(SocketsHttpConnectionContext contexto, TimeSpan conectar, CancellationToken ct)
    {
        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        using var plazo = CancellationTokenSource.CreateLinkedTokenSource(ct);
        plazo.CancelAfter(conectar);
        try
        {
            ConKeepAlive(socket);
            await socket.ConnectAsync(contexto.DnsEndPoint, plazo.Token);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            socket.Dispose();
            throw new SocketException((int)SocketError.TimedOut);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    /// <summary>
    /// El keepalive de TCP: tras <see cref="KeepAliveTras"/> sin nada, pregunta cada <see cref="KeepAliveCada"/> y, si no
    /// contesta <see cref="KeepAliveIntentos"/> veces, la conexión se da por muerta. Lo que el sistema no permita poner se queda
    /// como está (la conexión sirve igual).
    /// </summary>
    public static void ConKeepAlive(Socket socket)
    {
        Poner(() => socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true));
        Poner(() => socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveTime, (int)KeepAliveTras.TotalSeconds));
        Poner(() => socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveInterval, (int)KeepAliveCada.TotalSeconds));
        Poner(() => socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveRetryCount, KeepAliveIntentos));

        static void Poner(Action poner)
        {
            try
            {
                poner();
            }
            catch (Exception ex) when (ex is SocketException or PlatformNotSupportedException)
            {
                // Una versión de Windows que no lo tiene: la conexión sirve igual, solo tarda más en notar que murió.
            }
        }
    }

    public void Dispose()
    {
        Descargas.Dispose();
        Interactivo.Dispose();
        Fondo.Dispose();
    }
}

/// <summary>
/// El manejador de una caja con su caja principal (auditoría 2, A6-12): el de <see cref="RedCaja.Manejador"/> con la llave del
/// servicio que tenga la conexión, y uno nuevo cada vez que esa llave cambia (al darse de alta otra vez, o cuando el servicio cambia
/// la suya): las conexiones abiertas con la llave de antes se tiran, nunca se reúsan con la nueva.
/// </summary>
internal sealed class ManejadorDeLaPrincipal(ConexionCaja conexion, TimeSpan conectar) : HttpMessageHandler
{
    private readonly Lock _candado = new();
    private string? _llave;
    private HttpMessageInvoker? _actual;
    private volatile bool _cerrado;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage peticion, CancellationToken ct)
    {
        try
        {
            return await Actual().SendAsync(peticion, ct);
        }
        catch (ObjectDisposedException ex) when (!_cerrado)
        {
            // Justo cambió la llave y este manejador se tiró antes de mandar: como si no hubiera conexión (la siguiente va por el nuevo).
            throw new HttpRequestException(HttpRequestError.ConnectionError, "La llave del servicio cambió antes de mandar.", ex);
        }
    }

    private HttpMessageInvoker Actual()
    {
        var llave = conexion.LlaveDelServicio;
        lock (_candado)
        {
            if (_actual is null || _llave != llave)
            {
                _actual?.Dispose();
                (_llave, _actual) = (llave, new HttpMessageInvoker(RedCaja.Manejador(conectar, llave), disposeHandler: true));
            }
            return _actual;
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            lock (_candado)
            {
                _cerrado = true;
                _actual?.Dispose();
            }
        base.Dispose(disposing);
    }
}
