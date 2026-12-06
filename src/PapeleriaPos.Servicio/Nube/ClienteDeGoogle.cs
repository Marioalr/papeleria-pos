using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace PapeleriaPos.Servicio.Nube;

/// <summary>Google ya no deja subir con ese permiso (lo quitaron, se venció o se cambió el proyecto): hay que volver a conectar.</summary>
public sealed class NubeSinPermisoException(string message) : Exception(message);

/// <summary>La cuenta de Google ya no tiene espacio.</summary>
public sealed class NubeSinEspacioException(string message) : Exception(message);

/// <summary>El cliente de Google no es del tipo para aparatos: se conecta con el navegador (cliente «Desktop app»).</summary>
public sealed class ClienteSinAparatosException(string message) : Exception(message);

/// <summary>Lo que Google contestó mal (otra cosa que las de arriba): se reintenta en la siguiente vuelta.</summary>
public class NubeException(string message) : Exception(message);

/// <summary>
/// Drive contestó 401: el token de acceso (dura una hora) se venció, por ejemplo a media subida. No es «sin permiso» (revisión del #359, C4): se
/// pide otro y se sigue. Eso solo lo dice el token de renovación (<see cref="NubeSinPermisoException"/>).
/// </summary>
public sealed class NubeTokenVencidoException(string message) : NubeException(message);

/// <summary>Lo que se le muestra al dueño para autorizar desde su celular.</summary>
public sealed record CodigoDeAparato(string CodigoDelAparato, string CodigoParaEscribir, string Direccion, TimeSpan Vence, TimeSpan Cada);

/// <summary>Una copia que ya está en la carpeta de Drive.</summary>
public sealed record ArchivoEnLaNube(string Id, string Nombre, DateTime CreadoUtc, long Bytes);

/// <summary>
/// Google, solo lo que hace falta para la copia en la nube (auditoría 2, D8), con HTTP directo (sin paquetes de Google): el permiso
/// <c>drive.file</c> (solo ve y borra lo que creó este programa), la autorización desde el celular (el flujo para aparatos) o, si el proyecto
/// no tiene un cliente de ese tipo, con el navegador una sola vez (cliente «Desktop app», con PKCE y la dirección 127.0.0.1); luego el token
/// de renovación, la carpeta de las copias, la subida reanudable, la lista y el borrado (que no pasa por la papelera).
/// </summary>
public sealed class ClienteDeGoogle(HttpClient http, Uri? cuentas = null, Uri? autorizar = null, Uri? drive = null)
{
    /// <summary>
    /// El de verdad. Sin seguir redirecciones: Google contesta 308 a cada pedazo de una subida que sigue («Resume Incomplete»), y eso no es
    /// ir a otro lado.
    /// </summary>
    public static ClienteDeGoogle DeVerdad(TimeSpan plazo) =>
        new(new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false }) { Timeout = plazo });

    public const string Alcance = "https://www.googleapis.com/auth/drive.file";
    public const string NombreDeLaCarpeta = "Respaldos PapeleriaPos";

    /// <summary>
    /// La carpeta de las copias de una sucursal (revisión del #359, C5): con dos cajas principales en la misma cuenta, cada una la suya, con el
    /// nombre de su sucursal (el de la base, al conectar). Sin sucursal, la de siempre.
    /// </summary>
    public static string CarpetaDe(string? sucursal) =>
        sucursal?.Trim() is { Length: > 0 } nombre ? $"{NombreDeLaCarpeta} - {(nombre.Length > 80 ? nombre[..80] : nombre)}" : NombreDeLaCarpeta;

    /// <summary>Lo que se manda en cada pedazo de la subida: múltiplo de 256 KiB, como pide Google.</summary>
    public const int Pedazo = 8 * 1024 * 1024;

    /// <summary>
    /// Con el freno, pedazos más chicos (revisión del #359, N2): el freno espera entre pedazos, y con 8 MiB la subida iba a toda velocidad y luego
    /// paraba. Con las PC apagadas de noche, la copia suele subir a la mañana siguiente, con la tienda abierta.
    /// </summary>
    public const int PedazoConFreno = 1024 * 1024;

    private readonly Uri _cuentas = cuentas ?? new Uri("https://oauth2.googleapis.com/");
    private readonly Uri _autorizar = autorizar ?? new Uri("https://accounts.google.com/o/oauth2/v2/auth");
    private readonly Uri _drive = drive ?? new Uri("https://www.googleapis.com/");

    // ── La autorización (una vez, con nube-conectar) ──

    /// <summary>El código para escribir en el celular (google.com/device).</summary>
    public async Task<CodigoDeAparato> PedirCodigoAsync(string cliente, CancellationToken ct)
    {
        using var respuesta = await http.PostAsync(new Uri(_cuentas, "device/code"),
            new FormUrlEncodedContent([new("client_id", cliente), new("scope", Alcance)]), ct);
        var json = await LeerAsync(respuesta, ct);
        if (!respuesta.IsSuccessStatusCode)
        {
            var error = Texto(json, "error");
            if (error is "invalid_client" or "unauthorized_client")
                throw new ClienteSinAparatosException($"Google dice que ese cliente no es para aparatos ({error}).");
            throw new NubeException($"Google no dio el código ({(int)respuesta.StatusCode} {error}: {Texto(json, "error_description")}).");
        }
        return new CodigoDeAparato(Texto(json, "device_code")!, Texto(json, "user_code")!,
            Texto(json, "verification_url") ?? Texto(json, "verification_uri") ?? "https://www.google.com/device",
            TimeSpan.FromSeconds(Numero(json, "expires_in") ?? 1800), TimeSpan.FromSeconds(Math.Max(1, Numero(json, "interval") ?? 5)));
    }

    /// <summary>Espera a que el dueño autorice en su celular; devuelve el token de renovación.</summary>
    public async Task<string> EsperarAutorizacionAsync(string cliente, string secreto, CodigoDeAparato codigo, Func<TimeSpan, CancellationToken, Task> esperar,
        CancellationToken ct)
    {
        var cada = codigo.Cada;
        var reloj = Stopwatch.StartNew();
        while (reloj.Elapsed < codigo.Vence)
        {
            await esperar(cada, ct);
            using var respuesta = await http.PostAsync(new Uri(_cuentas, "token"), new FormUrlEncodedContent([
                new("client_id", cliente), new("client_secret", secreto), new("device_code", codigo.CodigoDelAparato),
                new("grant_type", "urn:ietf:params:oauth:grant-type:device_code")]), ct);
            var json = await LeerAsync(respuesta, ct);
            if (respuesta.IsSuccessStatusCode)
                return Texto(json, "refresh_token") ?? throw new NubeException("Google autorizó pero no dio el token de renovación.");
            switch (Texto(json, "error"))
            {
                case "authorization_pending":
                    continue;
                case "slow_down":
                    cada += TimeSpan.FromSeconds(5);
                    continue;
                case "access_denied":
                    throw new NubeException("En el celular se dijo que no: no se conectó la nube.");
                case "expired_token":
                    throw new NubeException("El código venció antes de autorizarlo: vuelve a correr nube-conectar.");
                case var error:
                    throw new NubeException($"Google no autorizó ({(int)respuesta.StatusCode} {error}: {Texto(json, "error_description")}).");
            }
        }
        throw new NubeException("El código venció antes de autorizarlo: vuelve a correr nube-conectar.");
    }

    /// <summary>
    /// Con el navegador de esta PC (cliente «Desktop app»): escucha en 127.0.0.1 en un puerto libre, abre la página de Google
    /// (<paramref name="abrir"/>) y espera a que regrese con el código; lo cambia por el token de renovación (con PKCE).
    /// </summary>
    public async Task<string> AutorizarConNavegadorAsync(string cliente, string secreto, Action<string> abrir, TimeSpan plazo, CancellationToken ct)
    {
        var escucha = new TcpListener(IPAddress.Loopback, 0);
        escucha.Start();
        try
        {
            var redireccion = $"http://127.0.0.1:{((IPEndPoint)escucha.LocalEndpoint).Port.ToString(CultureInfo.InvariantCulture)}/";
            var verificador = Base64Url(RandomNumberGenerator.GetBytes(32));
            var reto = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verificador)));
            var estado = Base64Url(RandomNumberGenerator.GetBytes(16));
            abrir($"{_autorizar}?client_id={Uri.EscapeDataString(cliente)}&redirect_uri={Uri.EscapeDataString(redireccion)}&response_type=code"
                + $"&scope={Uri.EscapeDataString(Alcance)}&code_challenge={reto}&code_challenge_method=S256&state={estado}&access_type=offline&prompt=consent");
            using var limite = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limite.CancelAfter(plazo);
            string? codigo = null;
            while (codigo is null)
            {
                TcpClient conexion;
                try
                {
                    conexion = await escucha.AcceptTcpClientAsync(limite.Token);
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    throw new NubeException("No regresó la autorización del navegador a tiempo: vuelve a correr nube-conectar.");
                }
                using (conexion)
                {
                    var flujo = conexion.GetStream();
                    var linea = await new StreamReader(flujo, Encoding.ASCII, leaveOpen: true).ReadLineAsync(limite.Token) ?? "";
                    var consulta = Consulta(linea);
                    // Solo cuenta lo que trae el «state» de esta vez (otra página que llegue aquí, como el ícono, no).
                    var deEstaVez = consulta.GetValueOrDefault("state") == estado;
                    var recibido = deEstaVez ? consulta.GetValueOrDefault("code") : null;
                    var error = deEstaVez ? consulta.GetValueOrDefault("error") : null;
                    var html = recibido is not null ? "Listo: ya puedes cerrar esta ventana y cerrar la sesión de Google en este navegador."
                        : error is not null ? $"No se autorizó ({WebUtility.HtmlEncode(error)})."
                        : "Esta página no es la que se esperaba.";
                    var cuerpo = Encoding.UTF8.GetBytes($"<!doctype html><meta charset=\"utf-8\"><title>PapeleriaPos</title><p>{html}</p>");
                    await flujo.WriteAsync(Encoding.ASCII.GetBytes(
                        $"HTTP/1.1 200 OK\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {cuerpo.Length}\r\nConnection: close\r\n\r\n"), limite.Token);
                    await flujo.WriteAsync(cuerpo, limite.Token);
                    if (error is not null)
                        throw new NubeException($"En el navegador no se autorizó ({error}): no se conectó la nube.");
                    codigo = recibido;
                }
            }
            using var respuesta = await http.PostAsync(new Uri(_cuentas, "token"), new FormUrlEncodedContent([
                new("client_id", cliente), new("client_secret", secreto), new("code", codigo), new("code_verifier", verificador),
                new("redirect_uri", redireccion), new("grant_type", "authorization_code")]), ct);
            var json = await LeerAsync(respuesta, ct);
            if (!respuesta.IsSuccessStatusCode)
                throw new NubeException($"Google no cambió el código ({(int)respuesta.StatusCode} {Texto(json, "error")}: {Texto(json, "error_description")}).");
            return Texto(json, "refresh_token") ?? throw new NubeException("Google autorizó pero no dio el token de renovación: vuelve a correr nube-conectar.");
        }
        finally
        {
            escucha.Stop();
        }
    }

    private static Dictionary<string, string> Consulta(string lineaDePedido)
    {
        // «GET /?code=…&state=… HTTP/1.1»
        var partes = lineaDePedido.Split(' ');
        var valores = new Dictionary<string, string>(StringComparer.Ordinal);
        var i = partes.Length < 2 ? -1 : partes[1].IndexOf('?', StringComparison.Ordinal);
        if (i < 0)
            return valores;
        foreach (var par in partes[1][(i + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var igual = par.IndexOf('=', StringComparison.Ordinal);
            if (igual > 0)
                valores[Uri.UnescapeDataString(par[..igual])] = Uri.UnescapeDataString(par[(igual + 1)..].Replace('+', ' '));
        }
        return valores;
    }

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    // ── Cada día (el servicio) ──

    /// <summary>Un token de acceso (dura una hora) con el de renovación.</summary>
    public async Task<string> TokenDeAccesoAsync(ConexionDeLaNube conexion, CancellationToken ct)
    {
        using var respuesta = await http.PostAsync(new Uri(_cuentas, "token"), new FormUrlEncodedContent([
            new("client_id", conexion.Cliente), new("client_secret", conexion.Secreto), new("refresh_token", conexion.TokenDeRenovacion),
            new("grant_type", "refresh_token")]), ct);
        var json = await LeerAsync(respuesta, ct);
        if (respuesta.IsSuccessStatusCode)
            return Texto(json, "access_token") ?? throw new NubeException("Google no dio el token de acceso.");
        if (Texto(json, "error") is "invalid_grant" or "invalid_client" or "unauthorized_client")
            throw new NubeSinPermisoException($"Google ya no deja subir ({Texto(json, "error")}: {Texto(json, "error_description")}).");
        throw new NubeException($"Google no dio el token de acceso ({(int)respuesta.StatusCode} {Texto(json, "error")}).");
    }

    /// <summary>La carpeta de las copias: la que se creó antes (si sigue ahí y no está en la papelera) o una nueva, con <paramref name="nombre"/>.</summary>
    public async Task<string> CarpetaAsync(string token, string? conocida, string nombre, CancellationToken ct)
    {
        if (conocida is not null)
        {
            using var pedido = Pedido(HttpMethod.Get, $"drive/v3/files/{Uri.EscapeDataString(conocida)}?fields=id,trashed", token);
            using var respuesta = await http.SendAsync(pedido, ct);
            if (respuesta.IsSuccessStatusCode && (await LeerAsync(respuesta, ct))?["trashed"]?.GetValue<bool>() != true)
                return conocida;
            if (respuesta.StatusCode is not (HttpStatusCode.NotFound or HttpStatusCode.OK))
                await Fallo(respuesta, "revisar la carpeta", ct);
        }
        using (var pedido = Pedido(HttpMethod.Post, "drive/v3/files?fields=id", token))
        {
            pedido.Content = JsonContent(new JsonObject { ["name"] = nombre, ["mimeType"] = "application/vnd.google-apps.folder" });
            using var respuesta = await http.SendAsync(pedido, ct);
            if (!respuesta.IsSuccessStatusCode)
                await Fallo(respuesta, "crear la carpeta", ct);
            return Texto(await LeerAsync(respuesta, ct), "id") ?? throw new NubeException("Google no dio la carpeta.");
        }
    }

    /// <summary>Empieza una subida reanudable; devuelve su dirección (dura una semana).</summary>
    public async Task<string> EmpezarSubidaAsync(string token, string carpeta, string nombre, long bytes, CancellationToken ct)
    {
        using var pedido = Pedido(HttpMethod.Post, "upload/drive/v3/files?uploadType=resumable&fields=id", token);
        pedido.Headers.Add("X-Upload-Content-Type", "application/octet-stream");
        pedido.Headers.Add("X-Upload-Content-Length", bytes.ToString(CultureInfo.InvariantCulture));
        pedido.Content = JsonContent(new JsonObject { ["name"] = nombre, ["parents"] = new JsonArray(carpeta) });
        using var respuesta = await http.SendAsync(pedido, ct);
        if (!respuesta.IsSuccessStatusCode)
            await Fallo(respuesta, "empezar la subida", ct);
        return respuesta.Headers.Location?.ToString() ?? throw new NubeException("Google no dio la dirección de la subida.");
    }

    /// <summary>Cuánto ya llegó de una subida a medias, o vacío si la subida venció (hay que empezar otra). <c>-1</c>: ya terminó.</summary>
    public async Task<long?> LlegoAsync(string token, string sesion, long bytes, CancellationToken ct)
    {
        using var pedido = new HttpRequestMessage(HttpMethod.Put, sesion) { Content = new ByteArrayContent([]) };
        pedido.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        pedido.Content.Headers.ContentRange = ContentRangeHeaderValue.Parse($"bytes */{bytes.ToString(CultureInfo.InvariantCulture)}");
        using var respuesta = await http.SendAsync(pedido, ct);
        if (respuesta.IsSuccessStatusCode)
            return -1;
        if (respuesta.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone)
            return null;
        if ((int)respuesta.StatusCode == 308)
            return Recibido(respuesta);
        await Fallo(respuesta, "ver cuánto llegó de la subida", ct);
        return null;
    }

    /// <summary>
    /// Sube el archivo desde <paramref name="desde"/> en pedazos, sin pasar de <paramref name="maximoKBps"/> (0: sin freno). Devuelve vacío si
    /// la subida venció; si se corta, truena y la siguiente vez se pregunta cuánto llegó (<see cref="LlegoAsync"/>).
    /// </summary>
    public async Task<bool> SubirAsync(string token, string sesion, string archivo, long desde, int maximoKBps, CancellationToken ct)
    {
        using var entrada = new FileStream(archivo, FileMode.Open, FileAccess.Read, FileShare.Read);
        var total = entrada.Length;
        var pedazo = maximoKBps > 0 ? PedazoConFreno : Pedazo;
        var bufer = new byte[pedazo];
        var reloj = Stopwatch.StartNew();
        long enEstaVuelta = 0;
        var sinAvanzar = 0;
        while (true)
        {
            entrada.Seek(desde, SeekOrigin.Begin);
            var largo = (int)Math.Min(pedazo, total - desde);
            entrada.ReadExactly(bufer, 0, largo);
            using var pedido = new HttpRequestMessage(HttpMethod.Put, sesion) { Content = new ByteArrayContent(bufer, 0, largo) };
            pedido.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            pedido.Content.Headers.ContentRange = new ContentRangeHeaderValue(desde, desde + largo - 1, total);
            using var respuesta = await http.SendAsync(pedido, ct);
            if (respuesta.IsSuccessStatusCode)
                return true;
            if (respuesta.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone)
                return false;
            if ((int)respuesta.StatusCode != 308)
                await Fallo(respuesta, "subir la copia", ct);
            var llego = Recibido(respuesta);
            // Google dice qué tiene; si tres veces seguidas no avanza, se deja para la siguiente vuelta (no se manda lo mismo para siempre).
            sinAvanzar = llego > desde ? 0 : sinAvanzar + 1;
            if (sinAvanzar >= 3)
                throw new NubeException("La subida no avanza: se sigue en la siguiente vuelta.");
            enEstaVuelta += Math.Max(0, llego - desde);
            desde = llego;
            if (maximoKBps > 0 && TimeSpan.FromSeconds(enEstaVuelta / 1024.0 / maximoKBps) - reloj.Elapsed is { Ticks: > 0 } espera)
                await Task.Delay(espera, ct);
        }
    }

    /// <summary>Las copias en la carpeta (solo las que subió este programa: así es <c>drive.file</c>).</summary>
    public async Task<IReadOnlyList<ArchivoEnLaNube>> ListarAsync(string token, string carpeta, CancellationToken ct)
    {
        var archivos = new List<ArchivoEnLaNube>();
        string? pagina = null;
        do
        {
            var consulta = Uri.EscapeDataString($"'{carpeta}' in parents and trashed = false");
            using var pedido = Pedido(HttpMethod.Get,
                $"drive/v3/files?q={consulta}&pageSize=1000&fields=nextPageToken,files(id,name,createdTime,size)"
                + (pagina is null ? "" : $"&pageToken={Uri.EscapeDataString(pagina)}"), token);
            using var respuesta = await http.SendAsync(pedido, ct);
            if (!respuesta.IsSuccessStatusCode)
                await Fallo(respuesta, "ver las copias", ct);
            var json = await LeerAsync(respuesta, ct);
            foreach (var archivo in json?["files"]?.AsArray() ?? [])
                archivos.Add(new ArchivoEnLaNube(Texto(archivo, "id")!, Texto(archivo, "name") ?? "",
                    DateTime.TryParse(Texto(archivo, "createdTime"), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out var creado) ? creado : DateTime.MinValue,
                    long.TryParse(Texto(archivo, "size"), CultureInfo.InvariantCulture, out var bytes) ? bytes : 0));
            pagina = Texto(json, "nextPageToken");
        }
        while (pagina is not null);
        return archivos;
    }

    /// <summary>Borra para siempre (sin pasar por la papelera, que contaría contra el espacio).</summary>
    public async Task BorrarAsync(string token, string id, CancellationToken ct)
    {
        using var pedido = Pedido(HttpMethod.Delete, $"drive/v3/files/{Uri.EscapeDataString(id)}", token);
        using var respuesta = await http.SendAsync(pedido, ct);
        if (!respuesta.IsSuccessStatusCode && respuesta.StatusCode != HttpStatusCode.NotFound)
            await Fallo(respuesta, "borrar una copia vieja", ct);
    }

    private HttpRequestMessage Pedido(HttpMethod metodo, string relativa, string token)
    {
        var pedido = new HttpRequestMessage(metodo, new Uri(_drive, relativa));
        pedido.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return pedido;
    }

    private static StringContent JsonContent(JsonObject json) => new(json.ToJsonString(), Encoding.UTF8, "application/json");

    /// <summary>Lo que Google ya tiene (el encabezado Range de un 308: «bytes=0-N»); sin él, nada.</summary>
    private static long Recibido(HttpResponseMessage respuesta) =>
        respuesta.Headers.TryGetValues("Range", out var rangos) && rangos.FirstOrDefault() is { } rango
        && rango.LastIndexOf('-') is var guion and > 0 && long.TryParse(rango[(guion + 1)..], CultureInfo.InvariantCulture, out var ultimo)
            ? ultimo + 1
            : 0;

    private static async Task Fallo(HttpResponseMessage respuesta, string que, CancellationToken ct)
    {
        var json = await LeerAsync(respuesta, ct);
        var razon = json?["error"]?["errors"]?.AsArray().FirstOrDefault()?["reason"]?.GetValue<string>() ?? Texto(json?["error"], "status");
        // La razón documentada de Drive para la cuenta llena (revisión del #359, N5); otras cuotas (las de pedidos por minuto) se reintentan.
        if (razon is "storageQuotaExceeded" && respuesta.StatusCode == HttpStatusCode.Forbidden)
            throw new NubeSinEspacioException("La cuenta de Google ya no tiene espacio.");
        // Un 401 de Drive es el token de acceso vencido, no el permiso (revisión del #359, C4).
        if (respuesta.StatusCode == HttpStatusCode.Unauthorized)
            throw new NubeTokenVencidoException($"Google no dejó {que}: el token de acceso se venció (401).");
        throw new NubeException($"Google no dejó {que} ({(int)respuesta.StatusCode}{(razon is null ? "" : " " + razon)}).");
    }

    private static async Task<JsonNode?> LeerAsync(HttpResponseMessage respuesta, CancellationToken ct)
    {
        var texto = await respuesta.Content.ReadAsStringAsync(ct);
        try
        {
            return string.IsNullOrWhiteSpace(texto) ? null : JsonNode.Parse(texto);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? Texto(JsonNode? json, string campo) =>
        json is JsonObject objeto && objeto[campo] is JsonValue valor && valor.TryGetValue<string>(out var texto) ? texto : null;

    private static double? Numero(JsonNode? json, string campo) =>
        json is JsonObject objeto && objeto[campo] is JsonValue valor
            ? valor.TryGetValue<double>(out var numero) ? numero : valor.TryGetValue<string>(out var texto) && double.TryParse(texto, CultureInfo.InvariantCulture, out numero) ? numero : null
            : null;
}
