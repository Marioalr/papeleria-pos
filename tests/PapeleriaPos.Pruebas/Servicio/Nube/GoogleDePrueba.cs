using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using PapeleriaPos.Servicio.Nube;

namespace PapeleriaPos.Pruebas.Servicio.Nube;

/// <summary>Guarda los secretos como DPAPI pero sin DPAPI (no hay en Linux): ni el token ni el secreto quedan legibles en el archivo.</summary>
internal sealed class GuardaDePrueba : IGuardaSecretos
{
    public byte[] Proteger(byte[] datos) => [0x50, 0x50, .. datos.Select(b => (byte)(b ^ 0x5A))];

    public byte[] Desproteger(byte[] protegidos) =>
        protegidos is [0x50, 0x50, .. var resto] ? resto.Select(b => (byte)(b ^ 0x5A)).ToArray() : throw new System.Security.Cryptography.CryptographicException("No es de esta PC.");
}

/// <summary>
/// Google de mentiras, en memoria: lo que usa <see cref="ClienteDeGoogle"/> de OAuth (código para aparatos, tokens) y de Drive (carpeta,
/// subida reanudable, lista, borrado), con lo que haga falta para que una prueba lo haga fallar.
/// </summary>
internal sealed class GoogleDePrueba : HttpMessageHandler
{
    public static readonly Uri Cuentas = new("https://cuentas.prueba/");
    public static readonly Uri Autorizar = new("https://cuentas.prueba/autorizar");
    public static readonly Uri Drive = new("https://drive.prueba/");

    public sealed class Archivo
    {
        public required string Id { get; init; }
        public required string Nombre { get; init; }
        public string? Padre { get; init; }
        public bool EsCarpeta { get; init; }
        public DateTime CreadoUtc { get; init; } = DateTime.UtcNow;
        public byte[] Bytes { get; set; } = [];
    }

    private sealed class Subida
    {
        public required string Nombre { get; init; }
        public required string Padre { get; init; }
        public required long Total { get; init; }
        public MemoryStream Recibido { get; } = new();
        public string? Id { get; set; }
    }

    private readonly Dictionary<string, Subida> _subidas = [];
    private int _siguiente;

    public Dictionary<string, Archivo> Archivos { get; } = [];
    public List<string> Pedidos { get; } = [];

    /// <summary>Lo que contesta el token de renovación: vacío, uno bueno.</summary>
    public string? ErrorAlRenovar { get; set; }

    /// <summary>Lo que contesta device/code: vacío, un código.</summary>
    public string? ErrorDelCodigo { get; set; }

    /// <summary>Lo que contesta cada vez que se pregunta por el código del celular, en orden; al acabarse, el token.</summary>
    public Queue<string> MientrasAutoriza { get; } = new();

    /// <summary>Si truena la conexión (sin internet) en todo.</summary>
    public bool SinInternet { get; set; }

    /// <summary>Se corta la conexión al subir después de tantos pedazos (una vez).</summary>
    public int? CortarDespuesDePedazos { get; set; }

    /// <summary>Drive contesta 401 (el token de acceso vencido) al subir después de tantos pedazos (una vez).</summary>
    public int? VencerDespuesDePedazos { get; set; }

    /// <summary>Cuántas veces se pidió un token de acceso con el de renovación.</summary>
    public int Renovaciones { get; private set; }

    /// <summary>El tamaño de cada pedazo que llegó al subir, en orden.</summary>
    public List<int> Pedazos { get; } = [];

    /// <summary>Lo que truena en cualquier pedido (algo que el programa no espera); vacío, nada.</summary>
    public Exception? Tronar { get; set; }

    public long BytesSubidos { get; private set; }

    public string TokenDeRenovacion { get; } = "renovacion-de-prueba";

    /// <summary>Lo que llegó al cambiar el código del navegador por el token.</summary>
    public Dictionary<string, string>? CambioDelCodigo { get; private set; }

    public IEnumerable<Archivo> Carpetas => Archivos.Values.Where(a => a.EsCarpeta);

    public Archivo? Carpeta => Carpetas.SingleOrDefault();

    public IEnumerable<Archivo> Copias => Archivos.Values.Where(a => !a.EsCarpeta);

    public Archivo Poner(string nombre, string padre, DateTime? creadoUtc = null, byte[]? bytes = null)
    {
        var archivo = new Archivo { Id = $"a{++_siguiente}", Nombre = nombre, Padre = padre, CreadoUtc = creadoUtc ?? DateTime.UtcNow, Bytes = bytes ?? [] };
        Archivos[archivo.Id] = archivo;
        return archivo;
    }

    public Archivo PonerCarpeta(string nombre = ClienteDeGoogle.NombreDeLaCarpeta)
    {
        var carpeta = new Archivo { Id = $"c{++_siguiente}", Nombre = nombre, EsCarpeta = true };
        Archivos[carpeta.Id] = carpeta;
        return carpeta;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage pedido, CancellationToken ct)
    {
        var uri = pedido.RequestUri!;
        Pedidos.Add($"{pedido.Method} {uri.AbsolutePath}");
        if (SinInternet)
            throw new HttpRequestException("Sin internet (prueba).");
        if (Tronar is { } tronar)
            throw tronar;
        if (uri.Host == Cuentas.Host)
            return await CuentasAsync(pedido, ct);
        Assert.Equal("Bearer acceso-de-prueba", pedido.Headers.Authorization?.ToString());
        var ruta = uri.AbsolutePath;
        var consulta = System.Web.HttpUtility.ParseQueryString(uri.Query);
        if (pedido.Method == HttpMethod.Post && ruta == "/upload/drive/v3/files")
        {
            var json = JsonNode.Parse(await pedido.Content!.ReadAsStringAsync(ct))!;
            var sesion = $"s{++_siguiente}";
            _subidas[sesion] = new Subida
            {
                Nombre = json["name"]!.GetValue<string>(), Padre = json["parents"]![0]!.GetValue<string>(),
                Total = long.Parse(pedido.Headers.GetValues("X-Upload-Content-Length").Single(), CultureInfo.InvariantCulture),
            };
            if (!Archivos.ContainsKey(_subidas[sesion].Padre))
                return Json(HttpStatusCode.NotFound, """{"error":{"code":404,"errors":[{"reason":"notFound"}]}}""");
            var respuesta = Json(HttpStatusCode.OK, "{}");
            respuesta.Headers.Location = new Uri(Drive, $"/sesion/{sesion}");
            return respuesta;
        }
        if (pedido.Method == HttpMethod.Put && ruta.StartsWith("/sesion/", StringComparison.Ordinal))
            return await SubirAsync(pedido, _subidas.GetValueOrDefault(ruta["/sesion/".Length..]), ct);
        if (pedido.Method == HttpMethod.Get && ruta == "/drive/v3/files")
        {
            var padre = consulta["q"]!.Split('\'')[1];
            var archivos = new JsonArray(Archivos.Values.Where(a => a.Padre == padre).Select(a => (JsonNode)new JsonObject
            {
                ["id"] = a.Id, ["name"] = a.Nombre, ["createdTime"] = a.CreadoUtc.ToString("O", CultureInfo.InvariantCulture),
                ["size"] = a.Bytes.Length.ToString(CultureInfo.InvariantCulture),
            }).ToArray());
            return Json(HttpStatusCode.OK, new JsonObject { ["files"] = archivos }.ToJsonString());
        }
        if (pedido.Method == HttpMethod.Post && ruta == "/drive/v3/files")
        {
            var carpeta = PonerCarpeta(JsonNode.Parse(await pedido.Content!.ReadAsStringAsync(ct))!["name"]!.GetValue<string>());
            return Json(HttpStatusCode.OK, $$"""{"id":"{{carpeta.Id}}"}""");
        }
        if (ruta.StartsWith("/drive/v3/files/", StringComparison.Ordinal))
        {
            var id = Uri.UnescapeDataString(ruta["/drive/v3/files/".Length..]);
            if (pedido.Method == HttpMethod.Delete)
                return Archivos.Remove(id) ? new HttpResponseMessage(HttpStatusCode.NoContent) : Json(HttpStatusCode.NotFound, "{}");
            return Archivos.ContainsKey(id) ? Json(HttpStatusCode.OK, $$"""{"id":"{{id}}","trashed":false}""") : Json(HttpStatusCode.NotFound, "{}");
        }
        throw new InvalidOperationException($"Google de prueba: no sabe {pedido.Method} {uri}.");
    }

    private async Task<HttpResponseMessage> CuentasAsync(HttpRequestMessage pedido, CancellationToken ct)
    {
        var forma = System.Web.HttpUtility.ParseQueryString(await pedido.Content!.ReadAsStringAsync(ct));
        if (pedido.RequestUri!.AbsolutePath == "/device/code")
        {
            Assert.Equal(ClienteDeGoogle.Alcance, forma["scope"]);
            return ErrorDelCodigo is { } error
                ? Json(HttpStatusCode.Unauthorized, $$"""{"error":"{{error}}","error_description":"Invalid client type."}""")
                : Json(HttpStatusCode.OK, """{"device_code":"aparato","user_code":"ABCD-EFGH","verification_url":"https://www.google.com/device","expires_in":1800,"interval":5}""");
        }
        switch (forma["grant_type"])
        {
            case "urn:ietf:params:oauth:grant-type:device_code":
                Assert.Equal("aparato", forma["device_code"]);
                return MientrasAutoriza.TryDequeue(out var mientras)
                    ? Json(mientras == "slow_down" ? HttpStatusCode.Forbidden : HttpStatusCode.PreconditionRequired, $$"""{"error":"{{mientras}}"}""")
                    : Json(HttpStatusCode.OK, $$"""{"access_token":"acceso-de-prueba","refresh_token":"{{TokenDeRenovacion}}","expires_in":3599}""");
            case "authorization_code":
                CambioDelCodigo = forma.AllKeys.ToDictionary(k => k!, k => forma[k]!);
                return Json(HttpStatusCode.OK, $$"""{"access_token":"acceso-de-prueba","refresh_token":"{{TokenDeRenovacion}}","expires_in":3599}""");
            case "refresh_token":
                Assert.Equal(TokenDeRenovacion, forma["refresh_token"]);
                Renovaciones++;
                return ErrorAlRenovar is { } error
                    ? Json(HttpStatusCode.BadRequest, $$"""{"error":"{{error}}","error_description":"Token has been expired or revoked."}""")
                    : Json(HttpStatusCode.OK, """{"access_token":"acceso-de-prueba","expires_in":3599}""");
            default:
                throw new InvalidOperationException($"Google de prueba: no sabe el grant {forma["grant_type"]}.");
        }
    }

    private async Task<HttpResponseMessage> SubirAsync(HttpRequestMessage pedido, Subida? subida, CancellationToken ct)
    {
        if (subida is null)
            return Json(HttpStatusCode.NotFound, "{}");
        var rango = pedido.Content!.Headers.ContentRange!;
        var datos = await pedido.Content.ReadAsByteArrayAsync(ct);
        if (rango.From is { } desde)
        {
            Assert.Equal(subida.Recibido.Length, desde);
            if (CortarDespuesDePedazos is 0)
            {
                CortarDespuesDePedazos = null;
                throw new HttpRequestException("Se cortó el internet a media subida (prueba).");
            }
            if (VencerDespuesDePedazos is 0)
            {
                VencerDespuesDePedazos = null;
                return Json(HttpStatusCode.Unauthorized,
                    """{"error":{"code":401,"message":"Invalid Credentials","errors":[{"reason":"authError","location":"Authorization"}]}}""");
            }
            CortarDespuesDePedazos--;
            VencerDespuesDePedazos--;
            Pedazos.Add(datos.Length);
            subida.Recibido.Write(datos);
            BytesSubidos += datos.Length;
        }
        if (subida.Recibido.Length == subida.Total)
        {
            subida.Id ??= Poner(subida.Nombre, subida.Padre, bytes: subida.Recibido.ToArray()).Id;
            return Json(HttpStatusCode.OK, $$"""{"id":"{{subida.Id}}"}""");
        }
        var incompleta = new HttpResponseMessage((HttpStatusCode)308) { Content = new StringContent("") };
        if (subida.Recibido.Length > 0)
            incompleta.Headers.TryAddWithoutValidation("Range", $"bytes=0-{subida.Recibido.Length - 1}");
        return incompleta;
    }

    private static HttpResponseMessage Json(HttpStatusCode codigo, string json) =>
        new(codigo) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    public ClienteDeGoogle Cliente() => new(new HttpClient(this, disposeHandler: false), Cuentas, Autorizar, Drive);
}
