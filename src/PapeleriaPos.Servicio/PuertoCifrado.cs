using System.Security.Authentication;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;

namespace PapeleriaPos.Servicio;

/// <summary>
/// El puerto TLS de la red de la tienda (auditoría 2, A6-12; docs/propuestas/sesion-y-tls.md, decisión 1): Kestrel atiende con
/// <see cref="CertificadoDelServicio"/> en <see cref="PuertoPorOmision"/> («Red:PuertoCifrado»), además del HTTP de siempre. El HTTP
/// sigue siendo la primera dirección de Kestrel: el aviso por UDP de quien busca el servicio en la red dice esa (hallazgo 13). Por TLS
/// solo sale <c>/api</c>; las páginas (<c>/conteo</c>, <c>/_blazor</c>, los archivos) no.
/// </summary>
public static class PuertoCifrado
{
    /// <summary>El de siempre de la red cifrada (el 5080 es el HTTP y el 5081, el UDP de buscar en la red).</summary>
    public const int PuertoPorOmision = 5082;

    /// <summary>El de «Red:PuertoCifrado»; 0, uno libre (las pruebas con Kestrel de verdad).</summary>
    public static int Puerto(IConfiguration configuracion) => configuracion.GetValue("Red:PuertoCifrado", PuertoPorOmision);

    /// <summary>
    /// Agrega el puerto TLS después de las direcciones que ya tenga el servicio («Urls»: appsettings.json, servicio.json o la línea de
    /// órdenes), con el certificado del servicio, TLS 1.2 y 1.3, y <see cref="CertificadoDelServicio.PlazoDeSaludo"/>.
    /// </summary>
    internal static void Configurar(WebApplicationBuilder builder)
    {
        builder.Services.AddSingleton<CertificadoDelServicio>();
        if (builder.Configuration.GetValue("Red:CalentarElSaludo", true))
            builder.Services.AddHostedService<CalentarElSaludo>();
        var urls = builder.Configuration["urls"];
        // «Red:Cifrado» en falso: sin el puerto TLS (la caja de prueba, que solo escucha en su PC).
        if (string.IsNullOrWhiteSpace(urls) || urls.Contains("https://", StringComparison.OrdinalIgnoreCase) || !builder.Configuration.GetValue("Red:Cifrado", true))
            return;
        // Cerrada la transición (decisión 6), el HTTP solo escucha en esta misma PC: la ventana de la caja principal y los scripts.
        // Con una base por poner (la mudanza), la de una tienda nueva todavía no: puede traer llaves de antes (TransicionDeLaRed.Reabrir).
        var laBase = Path.GetFullPath(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder(RutasServicio.CadenaConexion(builder.Configuration)).DataSource);
        if (TransicionDeLaRed.YaCerrada(TransicionDeLaRed.Archivo(laBase), laBase + ".restaurar"))
            urls = SoloEnEstaPc(urls);
        builder.WebHost.UseUrls($"{urls};https://*:{Puerto(builder.Configuration)}");
        builder.WebHost.ConfigureKestrel(kestrel => kestrel.ConfigureHttpsDefaults(tls =>
        {
            tls.SslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13;
            tls.HandshakeTimeout = CertificadoDelServicio.PlazoDeSaludo;
            tls.ServerCertificateSelector = (_, _) => kestrel.ApplicationServices.GetRequiredService<CertificadoDelServicio>().Certificado;
        }));
    }

    /// <summary>
    /// Las direcciones HTTP de la red, solo en esta misma PC: «http://*:5080» (o 0.0.0.0, «+», [::]) pasa a «http://localhost:5080». Las que
    /// ya son de una IP o de un nombre se quedan como están (las puso alguien a propósito).
    /// </summary>
    public static string SoloEnEstaPc(string urls) => string.Join(';', urls.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Select(url => System.Text.RegularExpressions.Regex.Replace(url, @"^(http://)(\*|\+|0\.0\.0\.0|\[::\])(:\d+)?", "${1}localhost$3",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase)));

    /// <summary>Por TLS, solo <c>/api</c>: lo demás contesta 404 sin llegar a la página.</summary>
    internal static IApplicationBuilder SoloLaApiPorTls(this IApplicationBuilder app) => app.Use(async (contexto, siguiente) =>
    {
        if (contexto.Request.IsHttps && !contexto.Request.Path.StartsWithSegments("/api"))
        {
            contexto.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }
        await siguiente(contexto);
    });

    /// <summary>
    /// El puerto TLS de las direcciones de este servicio ya arrancado; null sin él. El servidor de pruebas en memoria trae la dirección
    /// configurada aunque nadie escuche ahí: esas pruebas apagan «Red:CalentarElSaludo» (FabricaDePrueba).
    /// </summary>
    public static int? Escuchando(IServer servidor) =>
        servidor.Features.Get<IServerAddressesFeature>()?.Addresses
            .Where(a => a.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            .Select(a => Uri.TryCreate(a.Replace("*", "localhost").Replace("+", "localhost").Replace("[::]", "localhost"), UriKind.Absolute, out var u) ? u.Port : (int?)null)
            .FirstOrDefault(p => p is not null);
}
