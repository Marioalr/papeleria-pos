using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Datos;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Turnos;
using PapeleriaPos.Servicio.Telegram;

namespace PapeleriaPos.Servicio;

/// <summary>
/// Solo las cajas dadas de alta usan la API: cada llamada trae la llave de la caja, también la de la misma PC del servicio. Sin llave solo
/// se puede preguntar si el servicio está vivo, pedir el alta y pedirle que pruebe quién es (la caja que lo encontró en la red, antes de
/// mandarle su llave). La página del servicio trae la suya, de memoria (<see cref="ConexionCaja.LlaveDeLaPagina"/>), y desde esta misma PC
/// quedan sin llave los scripts (<see cref="SinLlaveDesdeEstaPc"/>).
/// </summary>
public static partial class SeguridadCajas
{
    public const string Encabezado = ClienteCaja.EncabezadoLlave;
    public const string EncabezadoAppProtocolo = "X-App-Protocolo";
    public const string EncabezadoAppVersion = "X-App-Version";
    public const string EncabezadoPosProtocolo = "X-Pos-Protocolo";
    public const string EncabezadoPosMinApp = "X-Pos-Min-App";
    public const string CodigoActualizaApp = "actualiza-app";
    public const int ProtocoloActual = 2;
    public const int ProtocoloMinimoApp = 2;
    public const string VersionMinimaApp = "0.5.12";
    private static readonly Version MinApp = Version.Parse(VersionMinimaApp);
    internal const string CajaDeLaLlave = "caja-de-la-llave";

    public static IApplicationBuilder UsarLlavesDeCaja(this IApplicationBuilder app) => app.Use(async (contexto, siguiente) =>
    {
        var ruta = contexto.Request.Path;
        if (!ruta.StartsWithSegments("/api"))
        {
            await siguiente(contexto);
            return;
        }

        // Acuerdo de versiones App ↔ POS (auditoría 2, A5-05): cada respuesta dice el protocolo del POS y rechaza con 426 una app incompatible.
        contexto.Response.Headers[EncabezadoPosProtocolo] = ProtocoloActual.ToString(CultureInfo.InvariantCulture);
        contexto.Response.Headers[EncabezadoPosMinApp] = VersionMinimaApp;
        if (AppIncompatible(contexto.Request) is { } motivoVersion)
        {
            contexto.Response.StatusCode = StatusCodes.Status426UpgradeRequired;
            await contexto.Response.WriteAsJsonAsync(new ErrorDto(motivoVersion, CodigoActualizaApp));
            return;
        }

        // Por el HTTP de la red (decisión 6) solo habla una caja de antes, y el alta ya solo se hace cifrada, desde el primer arranque.
        var porLaRed = PorElHttpDeLaRed(contexto);
        if (porLaRed && ruta.StartsWithSegments("/api/alta"))
        {
            contexto.Response.StatusCode = StatusCodes.Status403Forbidden;
            await contexto.Response.WriteAsJsonAsync(new ErrorDto(ApiCajas.ActualizaEsteEquipo, ApiCajas.CodigoActualizaEsteEquipo));
            return;
        }

        // Con llave, se sabe qué caja es (y que sigue viva: su latido pasa por aquí, para la alerta de caja sin conexión). La huella se
        // busca en sus dos formas (auditoría 2, A6-12): la de antes y la nueva.
        var llave = contexto.Request.Headers[Encabezado].ToString();
        if (llave.Length > 0)
        {
            var db = contexto.RequestServices.GetRequiredService<PosDbContext>();
            // De memoria (entrega 5, parte 2): el latido, el aviso y el cobro de cada caja ya no leen la base para esto.
            var llaves = contexto.RequestServices.GetService<LlavesDeCajas>();
            var deLaLlave = llaves is not null ? await llaves.CajaAsync(db, llave) : await LlavesDeCajas.BuscarAsync(db, LlaveCaja.Guardadas(llave));
            if (deLaLlave is { } conocida)
            {
                // Cerrado el HTTP de la red, una llave de antes ya no sirve para nada, tampoco por TLS: el equipo se da de alta otra vez. Solo
                // la caja principal desde su misma PC, que la estrena en cuanto abre su ventana (decisión 6).
                if (conocida.DeAntes && !(conocida.EsPrincipal && DesdeEstaPc(contexto)) && YaCerrada(contexto, db))
                {
                    contexto.Response.StatusCode = StatusCodes.Status401Unauthorized;
                    await contexto.Response.WriteAsJsonAsync(new ErrorDto(LlaveDeAntesYaNoSirve, "caja-sin-alta"));
                    return;
                }
                // Por TLS, una llave de antes (pudo verse en la red) solo sirve para estrenar la nueva (decisión 6).
                if (conocida.DeAntes && contexto.Request.IsHttps && !EsElPrimerPasoDeLaLlaveNueva(ruta, conocida.Caja))
                {
                    contexto.Response.StatusCode = StatusCodes.Status401Unauthorized;
                    await contexto.Response.WriteAsJsonAsync(new ErrorDto("Esta caja tiene que estrenar su llave antes de seguir.", CodigoEstrenaTuLlave));
                    return;
                }
                // Y por el HTTP de la red, una llave nueva no sirve: ese equipo ya habla cifrado.
                if (!conocida.DeAntes && porLaRed)
                {
                    contexto.Response.StatusCode = StatusCodes.Status401Unauthorized;
                    await contexto.Response.WriteAsJsonAsync(new ErrorDto(LlaveNuevaSinCifrar, ApiLlavesDeLosEquipos.SoloCifrado));
                    return;
                }
                contexto.Items[CajaDeLaLlave] = conocida.Caja;
                if (conocida.DeAntes)
                    contexto.Items[LlaveDeAntes] = true;
                contexto.RequestServices.GetService<PresenciaCajas>()?.Visto(conocida.Caja, db.Reloj.GetUtcNow().UtcDateTime);
            }
            else if (!EsDeLaPagina(contexto, llave))
            {
                await AvisarSiEsReemplazadaAsync(contexto, db, llave);
            }
        }

        // La identidad, sin llave: la caja que encontró al servicio en la red le pide que pruebe quién es antes de mandarle su
        // llave (Descubrimiento); el servicio solo contesta a la red de la tienda. Y el segundo paso de estrenar llave, que ya trae la
        // nueva: la ruta revisa que sea la que se anotó en el primero.
        if (contexto.Items.ContainsKey(CajaDeLaLlave) || ruta.StartsWithSegments("/api/estado") || ruta.StartsWithSegments("/api/alta")
            || ruta.StartsWithSegments("/api/identidad") || EsDeLaPagina(contexto, llave) || SinLlaveDesdeEstaPc(contexto)
            || (llave.Length > 0 && !porLaRed && HttpMethods.IsPost(contexto.Request.Method) && RutaDeConfirmarLlaveNueva().IsMatch(ruta.Value ?? "")))
        {
            await siguiente(contexto);
            return;
        }
        contexto.Response.StatusCode = StatusCodes.Status401Unauthorized;
        await contexto.Response.WriteAsJsonAsync(new ErrorDto("Esta PC no está dada de alta como caja: el dueño la da de alta con su PIN.", "caja-sin-alta"));
    });

    /// <summary>Lo que se le contesta a una llave de antes con el HTTP de la red ya cerrado.</summary>
    public const string LlaveDeAntesYaNoSirve =
        "Esta caja se dio de alta antes de la red cifrada y ya no puede conectarse: actualízala y el dueño la da de alta otra vez.";

    /// <summary>Lo que se le contesta a una llave nueva por el HTTP de la red.</summary>
    public const string LlaveNuevaSinCifrar = "Este equipo ya habla cifrado: por aquí ya no se conecta.";

    /// <summary>
    /// Revisa la versión/protocolo que manda la app del celular (<see cref="EncabezadoAppProtocolo"/> o <see cref="EncabezadoAppVersion"/>).
    /// Las llamadas que no traen esos encabezados (cajas de escritorio, scripts y pruebas de integración) pasan sin problema.
    /// </summary>
    internal static string? AppIncompatible(HttpRequest pedido)
    {
        var protocoloTexto = pedido.Headers[EncabezadoAppProtocolo].ToString().Trim();
        if (protocoloTexto.Length > 0
            && (!int.TryParse(protocoloTexto, NumberStyles.Integer, CultureInfo.InvariantCulture, out var protocolo) || protocolo < ProtocoloMinimoApp))
        {
            return "Actualiza la app del celular: esta versión ya no es compatible con Papelería POS.";
        }
        var versionTexto = pedido.Headers[EncabezadoAppVersion].ToString().Trim();
        if (versionTexto.Length > 0
            && (!Version.TryParse(versionTexto.Split(['+', '-'], 2)[0], out var version) || version < MinApp))
        {
            return "Actualiza la app del celular: esta versión ya no es compatible con Papelería POS.";
        }
        return null;
    }

    /// <summary>
    /// Si la petición llega por el HTTP de la red (el 5080 desde otra PC, decisión 6): ni TLS ni desde esta misma PC. Sin dirección es una
    /// llamada dentro del mismo proceso (las pruebas), como desde esta PC.
    /// </summary>
    internal static bool PorElHttpDeLaRed(HttpContext contexto) =>
        contexto.Connection.RemoteIpAddress is not null && !contexto.Request.IsHttps && !DesdeEstaPc(contexto);

    private static bool YaCerrada(HttpContext contexto, PosDbContext db) =>
        contexto.RequestServices.GetService<TransicionDeLaRed>()?.EtapaA(db.Reloj.GetUtcNow().UtcDateTime) == TransicionDeLaRed.Etapa.Cerrada;

    /// <summary>Si la llave de esta petición es de la forma de antes (<see cref="LlavesDeCajas.Conocida.DeAntes"/>).</summary>
    internal const string LlaveDeAntes = "llave-de-antes";

    /// <summary>El código de una llave de antes que llega por TLS a algo que no es estrenar la nueva.</summary>
    public const string CodigoEstrenaTuLlave = "estrena-tu-llave";

    private static bool EsElPrimerPasoDeLaLlaveNueva(PathString ruta, Guid caja) =>
        string.Equals(ruta.Value?.TrimEnd('/'), "/" + RutasDeLaRedCifrada.LlaveNueva(caja), StringComparison.OrdinalIgnoreCase);

    [GeneratedRegex("^/api/cajas/[0-9a-fA-F-]{36}/llave-nueva/confirmar/?$")]
    private static partial Regex RutaDeConfirmarLlaveNueva();

    /// <summary>La última vez que se avisó de cada caja: una llave reemplazada que llega a cada rato no escribe en la base cada vez.</summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, DateTime> AvisadasUtc = new();

    /// <summary>Lo más seguido que se vuelve a poner el aviso de una misma caja.</summary>
    private static readonly TimeSpan AvisarCada = TimeSpan.FromMinutes(10);

    /// <summary>
    /// Una llave que no es de ninguna caja: si es una que ya se reemplazó al estrenar llave (y no es el mismo equipo que todavía la
    /// mandaba, <see cref="TransicionDeLaRed.Gracia"/>), alguien más la tiene. Se avisa en el «!». Nunca detiene la respuesta.
    /// </summary>
    private static async Task AvisarSiEsReemplazadaAsync(HttpContext contexto, PosDbContext db, string llave)
    {
        if (contexto.RequestServices.GetService<TransicionDeLaRed>() is not { } transicion || transicion.DeLaHuella(LlaveCaja.Guardadas(llave)) is not { } reemplazada)
            return;
        var ahora = db.Reloj.GetUtcNow().UtcDateTime;
        if (ahora - reemplazada.CuandoUtc < TransicionDeLaRed.Gracia
            || (AvisadasUtc.TryGetValue(reemplazada.CajaId, out var antes) && ahora - antes < AvisarCada))
            return;
        AvisadasUtc[reemplazada.CajaId] = ahora;
        try
        {
            await ApiLlavesDeLosEquipos.AvisarLlaveReemplazadaAsync(db, reemplazada);
        }
        catch (Exception ex) when (ex is DbUpdateException or InvalidOperationException)
        {
            db.ChangeTracker.Clear();
            contexto.RequestServices.GetService<ILoggerFactory>()?.CreateLogger(nameof(SeguridadCajas))
                .LogWarning(ex, "No se pudo poner el aviso de la llave de antes de «{Caja}».", reemplazada.Caja);
        }
    }

    /// <summary>
    /// Si la petición sale de esta misma PC y llega con el nombre <c>localhost</c> (como <see cref="SinLlaveDesdeEstaPc"/>): la ventana de
    /// la caja principal, los guiones y Edge en esta PC. Sin dirección, solo en el anfitrión de las pruebas (<see cref="SinDireccionDeLasPruebas"/>).
    /// </summary>
    internal static bool DesdeEstaPc(HttpContext contexto)
    {
        var ip = contexto.Connection.RemoteIpAddress;
        return ip is null
            ? SinDireccionDeLasPruebas(contexto)
            : EsLaMismaPc(ip) && contexto.Request.Host.Host.ToLowerInvariant() is "localhost" or "127.0.0.1" or "[::1]";
    }

    /// <summary>Si la petición sale de esta misma PC (sin mirar el nombre). Sin dirección, solo en el anfitrión de las pruebas.</summary>
    internal static bool EsLaMismaPc(HttpContext contexto) =>
        contexto.Connection.RemoteIpAddress is { } ip ? EsLaMismaPc(ip) : SinDireccionDeLasPruebas(contexto);

    internal static bool EsLaMismaPc(IPAddress ip) => IPAddress.IsLoopback(ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip);

    /// <summary>
    /// Una llamada sin dirección dentro del anfitrión de las pruebas (<see cref="Servicio.SinDireccionEsDeLasPruebas"/>): del mismo proceso.
    /// En el servicio de verdad, nunca: una petición sin dirección no es de esta PC ni se salta nada (cerrado por omisión).
    /// </summary>
    internal static bool SinDireccionDeLasPruebas(HttpContext contexto) =>
        contexto.Connection.RemoteIpAddress is null && contexto.RequestServices.GetService<SinDireccionEsDeLasPruebas>() is not null;

    private static bool EsDeLaPagina(HttpContext contexto, string llave) =>
        llave.Length > 0 && contexto.RequestServices.GetService<ConexionCaja>()?.LlaveDeLaPagina is { } propia
        && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(propia), Encoding.UTF8.GetBytes(llave));

    /// <summary>
    /// Sin llave, desde esta misma PC (auditoría, 2026-11-04). Antes pasaba todo: en Edge, solo escribiendo direcciones, salían los usuarios,
    /// los reportes y el hash de cada PIN; con PowerShell se cambiaba el PIN del dueño. Ahora, solo lo que usan los scripts y las guías en
    /// Edge, que no leen la llave de la caja; lo demás, como desde otra PC. Y solo si el Host es esta PC: una página de internet abierta
    /// aquí no llega con otro nombre que apunte a 127.0.0.1. La caja de la prueba con una persona sí sigue sin alta con su servicio: su base
    /// es de prueba. Lo que queda: la llave de caja.json la descifra cualquier cuenta de esta PC, y con una llave se le puede cambiar el PIN
    /// a otro (docs/plan.md, «Recomendaciones», la sesión en el servicio).
    /// </summary>
    private static bool SinLlaveDesdeEstaPc(HttpContext contexto)
    {
        if (contexto.Connection.RemoteIpAddress is null)
            return SinDireccionDeLasPruebas(contexto);
        if (!DesdeEstaPc(contexto))
            return false;
        return contexto.RequestServices.GetService<ModoPrueba>()?.Activo == true || EsDeLosScripts(contexto.Request);
    }

    private static bool EsDeLosScripts(HttpRequest pedido)
    {
        var ruta = pedido.Path.Value ?? "";
        if (ruta.Equals("/api/sesion", StringComparison.OrdinalIgnoreCase))
            return HttpMethods.IsPost(pedido.Method);
        // «Respaldar ahora», de juntar-datos-piloto.ps1; pide quién, y ese id ya no sale sin su PIN.
        if (RutaDeRespaldos().IsMatch(ruta))
            return HttpMethods.IsGet(pedido.Method) || HttpMethods.IsPost(pedido.Method);
        return HttpMethods.IsGet(pedido.Method) && (ruta.Equals("/api/cajas", StringComparison.OrdinalIgnoreCase)
            || ruta.Equals("/api/eleventa", StringComparison.OrdinalIgnoreCase) || ruta.Equals("/api/eleventa/envios", StringComparison.OrdinalIgnoreCase)
            || ruta.Equals("/api/controlprint", StringComparison.OrdinalIgnoreCase));
    }

    [GeneratedRegex("^/api/cajas/[^/]+/configuracion/respaldos$", RegexOptions.IgnoreCase)]
    private static partial Regex RutaDeRespaldos();

    /// <summary>Lo que contesta una ruta de administración a la llave del celular.</summary>
    public const string ElCelularNoAdministra = "Desde el celular no se administra: esto se hace en una caja, con tu PIN.";

    /// <summary>El código de <see cref="ElCelularNoAdministra"/>.</summary>
    public const string CodigoElCelularNoAdministra = "llave-del-celular";

    /// <summary>
    /// La llave del celular no administra (auditoría 2, D1, lo mínimo): usuarios y permisos, quitar el equipo de una caja y el central. El
    /// celular nunca entra como persona (A5-D1), así que no pierde nada. Qué llave es del celular lo dice <see cref="TipoDeEquipo"/>. Sin la
    /// llave de una caja (la página del servicio, los scripts de esta PC) pasa a lo de siempre.
    /// </summary>
    public static TBuilder SinLaLlaveDelCelular<TBuilder>(this TBuilder ruta) where TBuilder : IEndpointConventionBuilder =>
        ruta.AddEndpointFilter(async (contexto, siguiente) =>
        {
            var http = contexto.HttpContext;
            if (http.Items.TryGetValue(CajaDeLaLlave, out var valor) && valor is Guid caja
                && await TipoDeEquipo.EsCelularAsync(http.RequestServices.GetRequiredService<PosDbContext>(), caja, http.RequestAborted))
                return Results.Json(new ErrorDto(ElCelularNoAdministra, CodigoElCelularNoAdministra), statusCode: StatusCodes.Status403Forbidden);
            return await siguiente(contexto);
        });

    /// <summary>
    /// Una caja dada de alta solo opera su propia caja: el turno, la caja de la ruta y el <c>CajaId</c> de lo que
    /// manda tienen que ser los suyos.
    /// </summary>
    public static RouteGroupBuilder SoloSuCaja(this RouteGroupBuilder grupo) =>
        grupo.AddEndpointFilter(async (contexto, siguiente) =>
        {
            var http = contexto.HttpContext;
            if (!http.Items.TryGetValue(CajaDeLaLlave, out var valor) || valor is not Guid propia)
                return await siguiente(contexto);

            var pedidas = new List<Guid>();
            if (http.Request.RouteValues.TryGetValue("cajaId", out var caja) && Guid.TryParse(caja?.ToString(), out var cajaId))
                pedidas.Add(cajaId);
            // También la de la consulta (auditoría 2, 2G, decisión 5): «?cajaId=» de otra caja tampoco. Cualquiera de las que traiga.
            if (http.Request.Query.TryGetValue("cajaId", out var enConsulta))
            {
                foreach (var texto in enConsulta)
                    pedidas.Add(Guid.TryParse(texto, out var deConsulta) ? deConsulta : Guid.Empty);
            }
            if (http.Request.RouteValues.TryGetValue("turnoId", out var turno) && Guid.TryParse(turno?.ToString(), out var turnoId))
            {
                var db = http.RequestServices.GetRequiredService<PosDbContext>();
                if (await db.Turnos.Where(t => t.Id == turnoId).Select(t => (Guid?)t.CajaId).SingleOrDefaultAsync() is { } deTurno)
                    pedidas.Add(deTurno);
            }
            foreach (var argumento in contexto.Arguments)
            {
                if (argumento?.GetType().GetProperty("CajaId")?.GetValue(argumento) is Guid enCuerpo)
                    pedidas.Add(enCuerpo);
            }

            return pedidas.All(p => p == propia)
                ? await siguiente(contexto)
                : Results.Json(new ErrorDto("Esta PC está dada de alta como otra caja.", "otra-caja"), statusCode: StatusCodes.Status403Forbidden);
        });
}
