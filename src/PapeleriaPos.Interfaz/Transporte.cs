using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Text;
using System.Text.Json;
using PapeleriaPos.Nucleo.Contratos;

namespace PapeleriaPos.Interfaz;

/// <summary>
/// Las llamadas HTTP a la caja principal: cada una lleva la llave de esta caja y, si alguien entró, su sesión
/// (<see cref="SesionDelCircuito"/>, auditoría 2, 2G); se convierte en <see cref="ErrorCaja"/> si falla.
/// </summary>
/// <param name="sesion">
/// La de quien entró (la de <see cref="ClienteCaja"/>). Se pasa siempre, también vacía: un cliente sin ella escribe <c>sesion: null</c> y
/// dice por qué, y solo llama rutas que no la piden (lo fija SinSesionSoloRutasSinPersonaTests). Antes era opcional, y el puente de
/// eleventa se quedó sin ella sin que nadie lo notara (revisión del #365).
/// </param>
public sealed class Transporte(HttpClient http, ConexionCaja conexion, SesionDelCircuito? sesion)
{
    /// <summary>La versión de este binario (sin el hash de compilación), para compararla con la de la caja principal (A12-07).</summary>
    public static string VersionActual { get; } =
        typeof(Transporte).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "0";
    /// <summary>
    /// Lo que dice la página (Productos, Inventario, un folio, Ventas del día) cuando lo escrito trae una CURP: las páginas enseñan el
    /// mensaje del error tal cual, así que nunca lleva lo escrito, y dice qué hacer en cualquiera de ellas.
    /// </summary>
    public const string MensajeConCurp = "Eso es una CURP: aquí no se busca y no sale de esta caja. Una CURP se escanea o se teclea en la venta, que abre su trámite.";

    /// <summary>
    /// Lo más que el cajero espera una lectura de la venta que también se puede hacer con la copia (entrar, el turno, los
    /// permisos, la configuración; entrega 5, parte 2): pasado esto, se hace con la copia y la red cuenta como lenta. En la red
    /// de la tienda una lectura tarda milisegundos; 800 ms ya no es la red buena.
    /// </summary>
    public static readonly TimeSpan PlazoLectura = TimeSpan.FromMilliseconds(800);

    /// <summary>
    /// Lo más que el cajero espera el cobro y lo demás de la venta que escribe (el turno, una entrada o salida, un abono):
    /// pasado esto, va a la bandeja de salida con el mismo Id, como sin conexión. Son 2.5 s y no 2: en el piloto la caja
    /// principal espera hasta 2 s el folio de eleventa (<c>Eleventa:SegundosAlCobrar</c>), y con medio segundo más para la red y
    /// la base, un cobro con la red buena nunca se va a la bandeja solo por eso.
    /// </summary>
    public static readonly TimeSpan PlazoEscritura = TimeSpan.FromMilliseconds(2500);

    private static readonly AsyncLocal<(TimeSpan? Lectura, TimeSpan? Escritura)?> _plazosDeLaVenta = new();

    /// <summary>
    /// Lo que se hace con esto puesto lleva los plazos de la venta (en la caja de verdad, <see cref="PlazoLectura"/> y
    /// <see cref="PlazoEscritura"/>) en vez del tope del cliente: lo pone <see cref="ClienteCaja"/> en lo que también se puede
    /// hacer con la copia, solo para esa operación.
    /// </summary>
    internal static (TimeSpan? Lectura, TimeSpan? Escritura)? PlazosDeLaVenta
    {
        get => _plazosDeLaVenta.Value;
        set => _plazosDeLaVenta.Value = value;
    }

    public async Task<T> PutAsync<T>(string url, object cuerpo)
    {
        using var enviado = await EnviarAsync(HttpMethod.Put, url, cuerpo);
        var respuesta = enviado.Respuesta;
        await RevisarAsync(enviado);
        return (await LeerAsync<T>(respuesta))!;
    }

    /// <param name="conLlave">Otra llave de esta caja en lugar de la guardada: solo el estreno de la nueva (<see cref="EstrenoDeLaLlave"/>).</param>
    public async Task<T?> GetAsync<T>(
        string url, bool nadaEsNulo = false, bool noEncontradoEsNulo = false, Uri? servicio = null, TimeSpan? espera = null, string? conLlave = null)
    {
        using var enviado = await EnviarAsync(HttpMethod.Get, url, servicio: servicio, espera: espera, conLlave: conLlave);
        var respuesta = enviado.Respuesta;
        if ((nadaEsNulo && respuesta.StatusCode == HttpStatusCode.NoContent) || (noEncontradoEsNulo && respuesta.StatusCode == HttpStatusCode.NotFound))
            return default;
        await RevisarAsync(enviado);
        return await LeerAsync<T>(respuesta);
    }

    /// <summary>
    /// Lo que contestó: si no se entiende (lo contestó otra versión, u otro programa en ese puerto), un error como los demás. Si no, las
    /// pantallas, que solo atrapan <see cref="ErrorCaja"/>, tronaban con «Algo falló» y se llevaban el ticket.
    /// </summary>
    private static async Task<T?> LeerAsync<T>(HttpResponseMessage respuesta)
    {
        try
        {
            return await respuesta.Content.ReadFromJsonAsync<T>();
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            throw new ErrorCaja("El servicio contestó algo que esta caja no entiende (puede ser otra versión): avísale a quien instaló.", "otra-version");
        }
    }

    /// <summary>
    /// Lo que contesta, tal cual (la foto de un producto, entrega 13, parte 2); vacío si no está (404). Más de
    /// <paramref name="maximo"/> bytes no se recibe: no es lo que se pidió.
    /// </summary>
    /// <param name="ct">Para soltarla antes (se cierra la caja): sale como si no hubiera contestado a tiempo.</param>
    public async Task<byte[]?> GetBytesAsync(string url, TimeSpan? espera = null, int maximo = int.MaxValue, CancellationToken ct = default)
    {
        using var enviado = await EnviarAsync(HttpMethod.Get, url, espera: espera, ct: ct);
        var respuesta = enviado.Respuesta;
        if (respuesta.StatusCode == HttpStatusCode.NotFound)
            return null;
        await RevisarAsync(enviado);
        var datos = await respuesta.Content.ReadAsByteArrayAsync();
        return datos.Length <= maximo ? datos : throw new ErrorCaja($"La caja principal contestó con algo demasiado grande ({datos.Length:N0} bytes).");
    }

    /// <summary>
    /// Un archivo que arma la caja principal (el Excel de un reporte, entrega 9, parte 2), con el nombre que propone (el de su
    /// «Content-Disposition») y su tipo.
    /// </summary>
    public async Task<ArchivoPorGuardar> GetArchivoAsync(string url)
    {
        using var enviado = await EnviarAsync(HttpMethod.Get, url);
        var respuesta = enviado.Respuesta;
        await RevisarAsync(enviado);
        var encabezado = respuesta.Content.Headers.ContentDisposition;
        var nombre = encabezado?.FileNameStar ?? encabezado?.FileName?.Trim('"') ?? "archivo";
        var tipo = respuesta.Content.Headers.ContentType?.MediaType ?? "application/octet-stream";
        return new ArchivoPorGuardar(nombre, tipo, await respuesta.Content.ReadAsByteArrayAsync());
    }

    /// <param name="conLlave">Otra llave de esta caja en lugar de la guardada: solo el estreno de la nueva (<see cref="EstrenoDeLaLlave"/>).</param>
    public async Task<T> PostAsync<T>(string url, object? cuerpo, bool sinRespuesta = false, Uri? servicio = null, TimeSpan? espera = null,
        string? conLlave = null)
    {
        using var enviado = await EnviarAsync(HttpMethod.Post, url, cuerpo, servicio, espera, conLlave: conLlave);
        var respuesta = enviado.Respuesta;
        await RevisarAsync(enviado);
        return sinRespuesta ? default! : (await LeerAsync<T>(respuesta))!;
    }

    /// <summary>
    /// Como <see cref="PostAsync{T}"/>, pero quien llama la puede soltar mientras espera (Esc mientras «Leyendo eleventa…», terminar el puente,
    /// sección 6): entonces sale <see cref="OperationCanceledException"/>, no «no contestó a tiempo».
    /// </summary>
    public async Task<T> PostCancelableAsync<T>(string url, object? cuerpo, CancellationToken ct, TimeSpan? espera = null)
    {
        Enviado enviado;
        try
        {
            enviado = await EnviarAsync(HttpMethod.Post, url, cuerpo, espera: espera, ct: ct);
        }
        catch (ErrorCaja) when (ct.IsCancellationRequested)
        {
            throw new OperationCanceledException(ct);
        }
        using (enviado)
        {
            await RevisarAsync(enviado);
            return (await LeerAsync<T>(enviado.Respuesta))!;
        }
    }

    /// <summary>Para la bandeja: el cuerpo ya va en JSON, tal como se guardó.</summary>
    public async Task PostJsonAsync(string url, string json, TimeSpan? espera = null)
    {
        using var enviado = await EnviarAsync(HttpMethod.Post, url, espera: espera, contenido: () => new StringContent(json, Encoding.UTF8, "application/json"));
        await RevisarAsync(enviado);
    }

    /// <summary>
    /// Lo que contestó la caja principal y la sesión con que salió la petición (vacía si salió sin ella): un 401 de sesión solo borra la
    /// sesión si sigue siendo esa (<see cref="SesionDelCircuito.Perdida"/>). Y la llave de la caja con que salió, si salió con ella (no con
    /// otra dicha en <c>conLlave</c>, como los pasos del estreno).
    /// </summary>
    private readonly record struct Enviado(HttpResponseMessage Respuesta, string? Sesion, string? LlaveDeLaCaja = null) : IDisposable
    {
        public void Dispose() => Respuesta.Dispose();
    }

    /// <summary>Lo que dice una petición que pasó su plazo: la caja principal está, pero no contestó a tiempo.</summary>
    internal static ErrorCaja NoContestoATiempo() =>
        new("La caja principal no contestó a tiempo. Vuelve a intentarlo en un momento.", "sin-conexion") { PorPlazo = true };

    /// <summary>
    /// Cada llamada va a la caja principal guardada y lleva la llave de esta caja. Un 401 <c>caja-sin-alta</c> para la llave con que salió
    /// solo llega a la pantalla (que da de alta la caja otra vez, o lo dice) si esa sigue siendo la llave de la caja cuando termina el
    /// estreno que vaya (<see cref="EstrenoDeLaLlave.YaEsOtraAsync"/>). Si un estreno la cambió mientras la petición iba, el 401 era para
    /// la de antes, y la petición va otra vez, una sola, con la de ahora. Se puede repetir: el servicio da ese 401 en la puerta
    /// (<c>SeguridadCajas</c>), antes de la ruta, o, en las rutas que también lo dan, al revisar lo que llegó, antes de escribir nada. Lo
    /// que se espera al estreno sale del plazo de la petición (el de la venta, si lo tiene); pasado, termina como cualquier petición que
    /// no contestó a tiempo.
    /// </summary>
    /// <param name="contenido">Lo que se manda, ya armado (la bandeja). Se arma otra vez para repetirla: se va con el primer mensaje.</param>
    private async Task<Enviado> EnviarAsync(
        HttpMethod metodo, string url, object? cuerpo = null, Uri? servicio = null, TimeSpan? espera = null, Func<HttpContent>? contenido = null,
        CancellationToken ct = default, string? conLlave = null)
    {
        // La prueba con una persona real puede simular que no hay conexión (lo suyo, la guía y los avisos, sí contesta).
        if (conexion.SimularSinConexion && !url.StartsWith("api/prueba/", StringComparison.Ordinal))
            throw new ErrorCaja("No hay conexión con el servicio de la caja principal (simulado en la prueba).", "sin-conexion") { NoSeMando = true };
        // Ninguna dirección con una CURP sale de la caja (revisión de #387, C3): ni una búsqueda de Productos, Inventario o un folio donde el
        // lector la tecleó, que iría en claro por la red de la tienda. Una completa (Curp.Contiene); el principio no, que puede ser un
        // código de verdad.
        if (Curp.Contiene(url) || Curp.Contiene(Uri.UnescapeDataString(url)))
            throw new ErrorCaja(MensajeConCurp, "curp") { NoSeMando = true };
        if (espera is null && PlazosDeLaVenta is { } plazos)
            espera = metodo == HttpMethod.Get ? plazos.Lectura : plazos.Escritura;
        var reloj = System.Diagnostics.Stopwatch.StartNew();
        var enviado = await EnviarUnaVezAsync(metodo, url, cuerpo, servicio, espera, contenido, ct, conLlave);
        if (enviado.LlaveDeLaCaja is not { } rechazada || !await EsCajaSinAltaAsync(enviado.Respuesta))
            return enviado;
        bool otraVez;
        try
        {
            otraVez = await EstrenoDeLaLlave.YaEsOtraAsync(this, conexion, rechazada, Restante(espera, reloj) ?? EstrenoDeLaLlave.Espera);
        }
        catch
        {
            enviado.Dispose();
            throw;
        }
        if (!otraVez)
            return enviado;
        enviado.Dispose();
        if (Restante(espera, reloj) is { } queda && queda <= TimeSpan.Zero)
            throw NoContestoATiempo();
        return await EnviarUnaVezAsync(metodo, url, cuerpo, servicio, Restante(espera, reloj), contenido, ct, conLlave);
    }

    /// <summary>Lo que le queda al plazo de la petición; vacío si no tiene.</summary>
    private static TimeSpan? Restante(TimeSpan? espera, System.Diagnostics.Stopwatch reloj) => espera - reloj.Elapsed;

    /// <summary>
    /// Si es un 401 <c>caja-sin-alta</c>: la caja principal no conoce la llave con que salió. Lee el cuerpo, que ya está en memoria
    /// (<see cref="RevisarAsync"/> lo lee otra vez).
    /// </summary>
    private static async Task<bool> EsCajaSinAltaAsync(HttpResponseMessage respuesta)
    {
        if (respuesta.StatusCode != HttpStatusCode.Unauthorized)
            return false;
        try
        {
            return JsonSerializer.Deserialize<ErrorDto>(await respuesta.Content.ReadAsStringAsync(), JsonSerializerOptions.Web)?.Codigo == "caja-sin-alta";
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private async Task<Enviado> EnviarUnaVezAsync(
        HttpMethod metodo, string url, object? cuerpo, Uri? servicio, TimeSpan? espera, Func<HttpContent>? contenido, CancellationToken ct,
        string? conLlave)
    {
        using var mensaje = new HttpRequestMessage(metodo, new Uri(servicio ?? conexion.Destino, url));
        string? conSesion = null;
        string? deLaCaja = null;
        // Mientras la caja principal no pruebe otra vez quién es (después de una caída), la llave no sale (ConexionCaja.SinComprobar).
        var laDeLaCaja = conLlave is null ? conexion.Llave : null;
        if ((conLlave ?? laDeLaCaja ?? conexion.LlaveDeLaPagina) is { } llave && !conexion.SinComprobar)
        {
            mensaje.Headers.Add(ClienteCaja.EncabezadoLlave, llave);
            deLaCaja = laDeLaCaja;
            // La sesión va junto a la llave, nunca en la dirección (las direcciones van a registros), y sin la llave tampoco sale.
            if (sesion?.Texto is { } deQuienEntro)
            {
                mensaje.Headers.Add(RutasDeLaRedCifrada.EncabezadoSesion, deQuienEntro);
                conSesion = deQuienEntro;
            }
        }
        if (contenido is not null)
            mensaje.Content = contenido();
        else if (metodo != HttpMethod.Get)
            mensaje.Content = JsonContent.Create(cuerpo, cuerpo?.GetType() ?? typeof(object));
        using var limite = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limite.CancelAfter(espera ?? Timeout.InfiniteTimeSpan);
        try
        {
            var respuesta = await http.SendAsync(mensaje, limite.Token);
            sesion?.Recibir(respuesta);
            return new Enviado(respuesta, conSesion, deLaCaja);
        }
        catch (TaskCanceledException)
        {
            // Pasó su plazo (o el tope del cliente): la caja principal está, pero no contestó a tiempo.
            throw NoContestoATiempo();
        }
        catch (HttpRequestException ex)
        {
            throw new ErrorCaja("No hay conexión con la caja principal. Vuelve a intentarlo en un momento.", "sin-conexion")
            {
                NoSeMando = ex.HttpRequestError == HttpRequestError.ConnectionError,
            };
        }
    }

    /// <summary>
    /// Abre el aviso de la caja principal (SSE, entrega 5, parte 2): regresa en cuanto llegan sus encabezados, y lo que manda
    /// se lee del cuerpo mientras siga abierto. Vacío si el servicio no lo tiene (uno de antes: 404).
    /// </summary>
    public async Task<HttpResponseMessage?> AbrirAvisoAsync(string url, TimeSpan espera, CancellationToken ct)
    {
        using var mensaje = new HttpRequestMessage(HttpMethod.Get, new Uri(conexion.Destino, url));
        if ((conexion.Llave ?? conexion.LlaveDeLaPagina) is { } llave && !conexion.SinComprobar)
            mensaje.Headers.Add(ClienteCaja.EncabezadoLlave, llave);
        mensaje.Headers.Accept.ParseAdd("text/event-stream");
        using var cabeceras = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cabeceras.CancelAfter(espera);
        HttpResponseMessage respuesta;
        try
        {
            respuesta = await http.SendAsync(mensaje, HttpCompletionOption.ResponseHeadersRead, cabeceras.Token);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            throw new ErrorCaja("No hay conexión con la caja principal. Vuelve a intentarlo en un momento.", "sin-conexion") { PorPlazo = ex is TaskCanceledException };
        }
        if (respuesta.StatusCode == HttpStatusCode.NotFound)
        {
            respuesta.Dispose();
            return null;
        }
        try
        {
            await RevisarAsync(new Enviado(respuesta, Sesion: null));
        }
        catch
        {
            respuesta.Dispose();
            throw;
        }
        return respuesta;
    }

    /// <summary>
    /// Lo que dice lo que se hacía (el cobro, el «!», una página) cuando la caja principal pidió el PIN: «Pon tu PIN para seguir» sale
    /// encima, y esto se queda abajo también después de ponerlo, así que dice lo que pasó y lo que sigue (auditoría 2, 2G; revisión N4 del
    /// #365).
    /// </summary>
    public const string NoSeHizoPorElPin = "No se hizo: primero va tu PIN. Ya con él, hazlo otra vez.";

    private async Task RevisarAsync(Enviado enviado)
    {
        var respuesta = enviado.Respuesta;
        if (respuesta.IsSuccessStatusCode)
            return;
        ErrorDto? error = null;
        PreciosCambiadosDto? precios = null;
        ControlPrintAlCobrarDto? controlPrint = null;
        try
        {
            var cuerpo = await respuesta.Content.ReadAsStringAsync();
            error = JsonSerializer.Deserialize<ErrorDto>(cuerpo, JsonSerializerOptions.Web);
            // El cobro no se hizo porque cambió un precio (entrega 5): trae los de ahora.
            if (error?.Codigo == PreciosCambiadosDto.CodigoDelError)
                precios = JsonSerializer.Deserialize<PreciosCambiadosDto>(cuerpo, JsonSerializerOptions.Web);
            // O porque algo de Control Print ya no se puede cobrar así (2026-10-25): qué quitar y los precios de ahora.
            if (error?.Codigo == ControlPrintAlCobrarDto.CodigoDelError)
                controlPrint = JsonSerializer.Deserialize<ControlPrintAlCobrarDto>(cuerpo, JsonSerializerOptions.Web);
        }
        catch (Exception)
        {
            // Sin mensaje del servicio: se usa el genérico.
        }
        // La sesión ya no vale: la pantalla pide el PIN de la misma persona (auditoría 2, 2G). Una lectura de fondo no lo pide: lo pide lo
        // siguiente que haga la persona (revisión C1 del #365). Lo que se hacía lo dice con NoSeHizoPorElPin, no con «Pon tu PIN para
        // seguir.», que se quedaría ahí ya puesto el PIN (revisión N4). Solo si la sesión sigue siendo la que salió con la petición: un 401
        // que llega tarde, ya puesto el PIN bueno, no borra la nueva (Perdida lo revisa).
        var pidePin = sesion is not null && respuesta.StatusCode == HttpStatusCode.Unauthorized && SesionDelCircuito.EsDeSesion(error?.Codigo)
            && !SesionDelCircuito.EsDeFondo;
        if (pidePin)
            sesion!.Perdida(error!.Codigo!, enviado.Sesion);
        throw new ErrorCaja(pidePin ? NoSeHizoPorElPin : error?.Mensaje ?? ((int)respuesta.StatusCode >= 500
            ? "Hubo un problema al guardar esto y quedó anotado. Vuelve a intentarlo; si sigue igual, avísale al dueño."
            : respuesta.StatusCode == HttpStatusCode.UpgradeRequired
                ? "Esta caja y la principal tienen versiones distintas que no se entienden: actualiza la caja."
                : "Esta caja y el servicio no se entendieron (puede ser otra versión): avísale a quien instaló."), error?.Codigo)
        {
            PreciosCambiados = precios,
            ControlPrint = controlPrint,
            Estado = (int)respuesta.StatusCode,
        };
    }
}
