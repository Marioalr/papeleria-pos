using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace PapeleriaPos.Instalacion;

/// <summary>Lo que contestó una caja principal en GET /api/estado.</summary>
public sealed record EstadoDeLaPrincipal(Uri Direccion, bool Contesta, string? Version, IReadOnlyList<string> Sucursales, string? Error)
{
    /// <summary>Si esa PC está instalada como «La única caja» (<c>unaSolaCaja</c>; si no lo dice, no): no acepta otras cajas.</summary>
    public bool UnaSolaCaja { get; init; }

    /// <summary>Si esa caja principal todavía no tiene tienda (<c>tiendaNueva</c>; si no lo dice, no): falta terminar su instalación.</summary>
    public bool TiendaNueva { get; init; }

    /// <summary>
    /// Si de esa dirección no llegó ninguna respuesta (no se pudo conectar, o no contestó a tiempo): no es lo mismo que contestar otra cosa
    /// (otro programa, un error). Lo usa <c>mudanza-viva</c>: de una PC que contestó en la red como Papelería POS y luego calló, no se sabe
    /// qué tienda tiene.
    /// </summary>
    public bool SinRespuesta { get; init; }

    /// <summary>La dirección exacta que contestó (puede ser el puerto cifrado 5082 en lugar del 5080).</summary>
    internal Uri? DireccionQueContesto { get; init; }

    /// <summary>Por qué esta caja todavía no se puede dar de alta con esa caja principal; vacío si sí se puede (o si no contestó).</summary>
    public string? Aviso => !Contesta
        ? null
        : UnaSolaCaja
            ? "Esa PC está instalada como «La única caja»: no acepta otras cajas. Para agregar esta, corre el instalador en esa PC y elige "
                + "«Caja principal»; después da de alta esta."
            : TiendaNueva
                ? "Esa caja principal todavía no tiene tienda: termina primero su instalación (abre la caja en esa PC y pon la tienda y la "
                    + "cuenta del dueño), y después da de alta esta."
                : null;

    /// <summary>«192.168.1.50 · Matriz · versión 1.0.60», o por qué no.</summary>
    public string Texto => Contesta
        ? $"{BusquedaDeLaPrincipal.Corta(Direccion)}{(Sucursales.Count > 0 ? " · " + string.Join(", ", Sucursales) : "")}{(Version is { Length: > 0 } ? " · versión " + Version : "")}"
        : $"{BusquedaDeLaPrincipal.Corta(Direccion)}: {Error}";

    /// <summary>
    /// Si esa PC contesta con esa tienda (<see cref="NombreDeLaTienda"/>): sus sucursales son esas y no dice que su base esté sin tienda.
    /// Es lo único con que la mudanza reconoce una base desde fuera (api/estado no tiene un identificador de la base que dure).
    /// </summary>
    public bool TieneLaTienda(string? tienda) => Contesta && !TiendaNueva && NombreDeLaTienda.EsElMismo(NombreDeLaTienda.De(Sucursales), tienda);

    /// <summary>
    /// Si esa PC contesta con esa tienda (<see cref="NombreDeLaTienda"/>): si entregó <see cref="Sucursales"/>, las compara aquí; si no las
    /// entregó por venir sin llave desde la red (auditoría 2, A6-19), pregunta a <c>POST api/estado/tienda</c> con la huella de la tienda.
    /// Vacío (<c>null</c>) si esa PC contestó 404 (versión anterior) o no se pudo saber.
    /// </summary>
    public Task<bool?> MismaTiendaAsync(HttpMessageHandler? red, TimeSpan espera, string? tienda, CancellationToken ct = default)
    {
        if (!Contesta || TiendaNueva)
            return Task.FromResult<bool?>(false);
        if (Sucursales.Count > 0)
            return Task.FromResult<bool?>(TieneLaTienda(tienda));
        if (NombreDeLaTienda.Huella(tienda) is not { } huella)
            return Task.FromResult<bool?>(false);
        return BusquedaDeLaPrincipal.EsLaMismaTiendaAsync(DireccionQueContesto ?? Direccion, huella, red, espera, ct);
    }
}

/// <summary>
/// Encontrar la caja principal desde el asistente, como la encuentra la caja (src/PapeleriaPos.Interfaz/Descubrimiento.cs), con el
/// mismo protocolo y sin uno nuevo: la pregunta «PAPELERIAPOS?» por UDP al 5081, a toda la red y a la difusión de cada red de esta PC, y
/// la respuesta «PAPELERIAPOS 5080» con su puerto. Lo que contesta por UDP no prueba nada (cualquiera puede contestar): por eso después se
/// le pregunta a cada una su <c>api/estado</c> y solo cuenta la que dice ser Papelería POS. Una prueba revisa que esto sea lo mismo que
/// contesta el servicio (BusquedaDeLaPrincipalTests).
/// </summary>
public static class BusquedaDeLaPrincipal
{
    public const int PuertoDeBusqueda = 5081;
    public const int PuertoDelServicio = 5080;
    public const string Pregunta = "PAPELERIAPOS?";
    public const string Respuesta = "PAPELERIAPOS";

    /// <summary>Como se llama el servicio en su api/estado.</summary>
    public const string NombreDelServicio = "Papelería POS";

    /// <summary>
    /// «192.168.1.10» basta: sin esquema se usa http, y sin puerto el 5080 (como la pantalla de alta de la caja). Vacía si no se
    /// entiende.
    /// </summary>
    public static Uri? Direccion(string? texto)
    {
        texto = (texto ?? "").Trim();
        if (texto.Length == 0 || texto.Any(char.IsWhiteSpace))
            return null;
        var conEsquema = texto.Contains("://") ? texto : "http://" + texto;
        if (!Uri.TryCreate(conEsquema, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https") || uri.Host.Length == 0)
            return null;
        var conPuerto = !uri.IsDefaultPort || conEsquema[(conEsquema.IndexOf("://", StringComparison.Ordinal) + 3)..].Contains(':');
        return new UriBuilder(uri.Scheme, uri.Host, conPuerto ? uri.Port : PuertoDelServicio, "/").Uri;
    }

    /// <summary>Sin el puerto si es el 5080: «192.168.1.50» o «192.168.1.50:5090».</summary>
    public static string Corta(Uri direccion) => direccion.Port == PuertoDelServicio ? direccion.Host : direccion.Authority;

    /// <summary>
    /// Las cajas principales que contestan en la red durante <paramref name="espera"/>, sin repetir. <paramref name="destinos"/> cambia a
    /// dónde va la pregunta (las pruebas, a un puerto suyo en esta PC); sin ellos, a toda la red y a la difusión de cada red de esta PC.
    /// </summary>
    /// <param name="exigirQueSalga">
    /// Si la pregunta no se pudo mandar a ningún lado (sin red), SocketException en lugar de una lista vacía: nadie pudo contestar, y eso
    /// no es «nadie contestó». Lo pide <c>mudanza-viva</c>; para <c>buscar</c> es lo mismo.
    /// </param>
    public static async Task<IReadOnlyList<Uri>> BuscarAsync(TimeSpan espera, IReadOnlyList<IPEndPoint>? destinos = null, CancellationToken ct = default,
        bool exigirQueSalga = false)
    {
        using var udp = new UdpClient(AddressFamily.InterNetwork) { EnableBroadcast = true };
        SinCortesPorIcmp(udp.Client);
        udp.Client.Bind(new IPEndPoint(IPAddress.Any, 0));
        var pregunta = Encoding.UTF8.GetBytes(Pregunta);
        var (salio, porQueNo) = (false, SocketError.NetworkUnreachable);
        foreach (var destino in destinos ?? Difusiones())
        {
            try
            {
                await udp.SendAsync(pregunta, destino, ct);
                salio = true;
            }
            catch (SocketException ex)
            {
                // Una red que no deja difundir (o se acaba de caer): las demás sí.
                porQueNo = ex.SocketErrorCode;
            }
        }
        if (exigirQueSalga && !salio)
            throw new SocketException((int)porQueNo);
        var encontradas = new List<Uri>();
        using var limite = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limite.CancelAfter(espera);
        try
        {
            while (encontradas.Count < 64)
            {
                UdpReceiveResult recibido;
                try
                {
                    recibido = await udp.ReceiveAsync(limite.Token);
                }
                catch (SocketException ex) when (ex.SocketErrorCode is SocketError.ConnectionReset or SocketError.ConnectionRefused or SocketError.NetworkReset)
                {
                    continue;
                }
                if (LeerRespuesta(recibido.Buffer, recibido.RemoteEndPoint.Address) is { } uri && !encontradas.Contains(uri))
                    encontradas.Add(uri);
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            // Se acabó el tiempo de espera.
        }
        catch (SocketException)
        {
            // La red se fue mientras se esperaba: lo que contestó antes, sirve.
        }
        return encontradas;
    }

    /// <summary>La dirección del servicio que contestó (su IP y el puerto que dijo); vacía si no es una respuesta del POS.</summary>
    public static Uri? LeerRespuesta(ReadOnlySpan<byte> mensaje, IPAddress quien)
    {
        var partes = Encoding.UTF8.GetString(mensaje).Split(' ');
        if (partes is not [Respuesta, var puerto] || !int.TryParse(puerto, out var numero) || numero is <= 0 or > 65535)
            return null;
        var ip = quien.IsIPv4MappedToIPv6 ? quien.MapToIPv4() : quien;
        return new UriBuilder("http", ip.ToString(), numero, "/").Uri;
    }

    /// <summary>A dónde va la pregunta: toda la red (255.255.255.255) y la difusión de cada red de cable o Wi-Fi de esta PC.</summary>
    public static IReadOnlyList<IPEndPoint> Difusiones()
    {
        var destinos = new List<IPEndPoint> { new(IPAddress.Broadcast, PuertoDeBusqueda) };
        try
        {
            foreach (var tarjeta in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (tarjeta.OperationalStatus != OperationalStatus.Up || !EsDeLaTienda(tarjeta.NetworkInterfaceType))
                    continue;
                foreach (var direccion in tarjeta.GetIPProperties().UnicastAddresses)
                    if (Difusion(direccion.Address, direccion.PrefixLength) is { } difusion)
                        destinos.Add(new IPEndPoint(difusion, PuertoDeBusqueda));
            }
        }
        catch (Exception ex) when (ex is NetworkInformationException or PlatformNotSupportedException)
        {
            // Sin la lista de tarjetas, la pregunta va solo a toda la red.
        }
        return destinos.DistinctBy(d => d.ToString()).ToList();
    }

    /// <summary>La de difusión de esa red (192.168.0.255 con /24), como RedLocal.Difusiones de la caja; vacía si no aplica.</summary>
    public static IPAddress? Difusion(IPAddress direccion, int prefijo)
    {
        if (direccion.IsIPv4MappedToIPv6)
            direccion = direccion.MapToIPv4();
        if (direccion.AddressFamily != AddressFamily.InterNetwork || prefijo is < 8 or > 30 || IPAddress.IsLoopback(direccion))
            return null;
        var bytes = direccion.GetAddressBytes();
        var numero = (uint)bytes[0] << 24 | (uint)bytes[1] << 16 | (uint)bytes[2] << 8 | bytes[3];
        numero |= ~(uint.MaxValue << (32 - prefijo));
        return new IPAddress([(byte)(numero >> 24), (byte)(numero >> 16), (byte)(numero >> 8), (byte)numero]);
    }

    /// <summary>Las tarjetas de la red de la tienda: cable o Wi-Fi (no los túneles como una VPN), como RedLocal.EsDeLaTienda.</summary>
    public static bool EsDeLaTienda(NetworkInterfaceType tipo) => tipo is NetworkInterfaceType.Ethernet or NetworkInterfaceType.Ethernet3Megabit
        or NetworkInterfaceType.FastEthernetT or NetworkInterfaceType.FastEthernetFx or NetworkInterfaceType.GigabitEthernet
        or NetworkInterfaceType.Wireless80211;

    /// <summary>El puerto cifrado de la caja principal (auditoría 2, 2G), como el que da por omisión el servicio.</summary>
    public const int PuertoCifrado = 5082;

    /// <summary>
    /// Pregunta a esa dirección su api/estado, sin proxy y con poca espera. Solo «contesta» si dice ser Papelería POS: otro programa en
    /// ese puerto no cuenta. A otra PC se le pregunta a la vez por su puerto cifrado (auditoría 2, 2G; docs/propuestas/sesion-y-tls.md,
    /// hallazgo 14): cerrada la transición, el 5080 de una caja principal nueva ya solo escucha en su misma PC, y una de antes no tiene
    /// el cifrado. Si contestan las dos, cuenta la cifrada.
    /// </summary>
    public static async Task<EstadoDeLaPrincipal> ProbarAsync(Uri direccion, HttpMessageHandler? red = null, TimeSpan? espera = null,
        CancellationToken ct = default)
    {
        var tiempo = espera ?? TimeSpan.FromSeconds(4);
        if (red is not null || direccion.Scheme != Uri.UriSchemeHttp || direccion.IsLoopback)
            return await LeerAsync(direccion, direccion, Cliente(red, tiempo), ct);
        var cifrada = LeerAsync(direccion, new UriBuilder(Uri.UriSchemeHttps, direccion.Host, PuertoCifrado, "/").Uri, ClienteCifrado(tiempo), ct);
        var sinCifrar = LeerAsync(direccion, direccion, Cliente(null, tiempo), ct);
        var (porTls, porHttp) = (await cifrada, await sinCifrar);
        return porTls.Contesta || (porHttp is { Contesta: false, SinRespuesta: true } && !porTls.SinRespuesta) ? porTls : porHttp;
    }

    /// <summary>
    /// El cliente del puerto cifrado: acepta el certificado que presente, porque api/estado no lleva nada que guardar en secreto ni lo que
    /// contesta se usa para confiar. La llave del servicio la revisan después la prueba de identidad (<see cref="IdentidadDeLaPrincipal"/>)
    /// y el alta en la caja, con la huella larga.
    /// </summary>
    private static HttpClient ClienteCifrado(TimeSpan espera)
    {
        var cliente = new HttpClient(new SocketsHttpHandler
        {
            UseProxy = false,
            ConnectTimeout = espera,
            SslOptions = { RemoteCertificateValidationCallback = (_, _, _, _) => true },
        });
        cliente.Timeout = espera;
        cliente.MaxResponseContentBufferSize = 1024 * 1024;
        return cliente;
    }

    /// <summary>Lee el api/estado de <paramref name="donde"/>, a nombre de <paramref name="direccion"/> (la que se guarda y se enseña).</summary>
    private static async Task<EstadoDeLaPrincipal> LeerAsync(Uri direccion, Uri donde, HttpClient nuevo, CancellationToken ct)
    {
        using var cliente = nuevo;
        try
        {
            using var respuesta = await cliente.GetAsync(new Uri(donde, "api/estado"), ct);
            if (!respuesta.IsSuccessStatusCode)
                return new EstadoDeLaPrincipal(direccion, false, null, [], $"contestó con el código {(int)respuesta.StatusCode}, no como la caja principal");
            var json = JsonNode.Parse(await respuesta.Content.ReadAsByteArrayAsync(ct)) as JsonObject;
            if (json is null || Json.Texto(Json.Valor(json, "servicio")) != NombreDelServicio)
                return new EstadoDeLaPrincipal(direccion, false, null, [], "contesta, pero no es Papelería POS");
            var sucursales = (Json.Valor(json, "sucursales") as JsonArray)?.Select(Json.Texto).OfType<string>().ToList() ?? [];
            return new EstadoDeLaPrincipal(direccion, true, Json.Texto(Json.Valor(json, "version")), sucursales, null)
            {
                UnaSolaCaja = Json.SiNo(Json.Valor(json, "unaSolaCaja")),
                TiendaNueva = Json.SiNo(Json.Valor(json, "tiendaNueva")),
                DireccionQueContesto = donde,
            };
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return new EstadoDeLaPrincipal(direccion, false, null, [], NoContesto) { SinRespuesta = true };
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return new EstadoDeLaPrincipal(direccion, false, null, [], NoContesto);
        }
    }

    /// <summary>
    /// Pregunta a <c>POST api/estado/tienda</c> si ese servicio tiene esa tienda (por su huella SHA-256), cuando <c>GET api/estado</c>
    /// omitió las sucursales por venir sin llave desde la red (auditoría 2, A6-19). Vacío si contesta 404 (versión anterior) o falla.
    /// </summary>
    internal static async Task<bool?> EsLaMismaTiendaAsync(Uri donde, string huella, HttpMessageHandler? red, TimeSpan espera, CancellationToken ct = default)
    {
        using var cliente = red is null && donde.Scheme == Uri.UriSchemeHttps ? ClienteCifrado(espera) : Cliente(red, espera);
        try
        {
            var cuerpo = new JsonObject { ["huella"] = huella }.ToJsonString();
            using var contenido = new StringContent(cuerpo, Encoding.UTF8, "application/json");
            using var respuesta = await cliente.PostAsync(new Uri(donde, "api/estado/tienda"), contenido, ct);
            if (!respuesta.IsSuccessStatusCode)
                return null;
            if (JsonNode.Parse(await respuesta.Content.ReadAsByteArrayAsync(ct)) is not JsonObject json)
                return null;
            return Json.Valor(json, "misma") is JsonValue valor && valor.GetValueKind() is JsonValueKind.True or JsonValueKind.False
                ? valor.GetValueKind() == JsonValueKind.True
                : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>Lo que se dice de una dirección cuyo api/estado no se pudo leer.</summary>
    public const string NoContesto = "no contestó (¿está prendida y en la misma red?)";

    /// <summary>
    /// El cliente HTTP de todo lo que el ayudante pregunta por la red: sin proxy (son PC de la tienda, nunca internet) y con esa espera
    /// también para conectar, que si no Windows espera 21 s a una PC apagada. Lo que contesta el servicio son unos renglones: una
    /// respuesta de más de un mega no es suya y no se carga. <paramref name="red"/> es la de las pruebas (un manejador suyo o el
    /// servicio en memoria): no se cierra con el cliente.
    /// </summary>
    public static HttpClient Cliente(HttpMessageHandler? red, TimeSpan espera)
    {
        var cliente = red is null
            ? new HttpClient(new SocketsHttpHandler { UseProxy = false, ConnectTimeout = espera })
            : new HttpClient(red, disposeHandler: false);
        cliente.Timeout = espera;
        cliente.MaxResponseContentBufferSize = 1024 * 1024;
        return cliente;
    }

    /// <summary>SIO_UDP_CONNRESET: que Windows no corte la recepción por un «puerto inalcanzable» (ICMP), como en la caja.</summary>
    private const int SioUdpConnReset = unchecked((int)0x9800000C);

    private static void SinCortesPorIcmp(Socket socket)
    {
        if (!OperatingSystem.IsWindows())
            return;
        try
        {
            socket.IOControl(SioUdpConnReset, [0, 0, 0, 0], null);
        }
        catch (Exception ex) when (ex is SocketException or NotSupportedException or PlatformNotSupportedException)
        {
            // Sin eso, la recepción ya sigue escuchando tras «conexión reiniciada».
        }
    }
}
