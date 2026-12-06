using Microsoft.Data.Sqlite;
using PapeleriaPos.Datos;

namespace PapeleriaPos.Servicio;

/// <summary>
/// Lo de la sesión y TLS en el servicio de la tienda (auditoría 2, grupo 2G; docs/propuestas/sesion-y-tls.md), en un solo lugar para que
/// <c>Program.cs</c>, que comparten muchos grupos, cambie en tres renglones: <see cref="Agregar"/> (lo que se registra),
/// <see cref="UsarRedCifrada"/> (antes de todo lo demás) y <see cref="MapearApiRedCifrada"/> (las rutas).
/// </summary>
public static class RedCifrada
{
    public static void Agregar(WebApplicationBuilder builder)
    {
        PuertoCifrado.Configurar(builder);
        var cadena = RutasServicio.CadenaConexion(builder.Configuration);
        builder.Services.AddSingleton(proveedor => new TransicionDeLaRed(
            TransicionDeLaRed.Archivo(new SqliteConnectionStringBuilder(cadena).DataSource), proveedor.GetRequiredService<ILogger<TransicionDeLaRed>>()));
        builder.Services.AddSingleton<LlavesPorEstrenar>();
        builder.Services.AddSingleton<SesionesDeLaTienda>();
        // La transición (decisión 6): empieza, avisa y se cierra sola; Configuración › Cajas la cierra antes.
        builder.Services.AddSingleton<CierreDeLaRed>();
        builder.Services.AddHostedService(proveedor => proveedor.GetRequiredService<CierreDeLaRed>());
    }

    /// <summary>
    /// Antes de todo: por TLS solo sale /api, y las páginas del servicio (/conteo, la caja en el navegador, sus archivos) solo se abren en
    /// esta misma PC (decisión del dueño, 2026-12-04: el conteo sale de la red de la tienda; en el celular, la app).
    /// </summary>
    public static IApplicationBuilder UsarRedCifrada(this IApplicationBuilder app) => app.SoloLaApiPorTls().Use(async (contexto, siguiente) =>
    {
        if (!contexto.Request.Path.StartsWithSegments("/api") && !SeguridadCajas.EsLaMismaPc(contexto.Connection.RemoteIpAddress))
        {
            contexto.Response.StatusCode = StatusCodes.Status404NotFound;
            contexto.Response.ContentType = "text/plain; charset=utf-8";
            await contexto.Response.WriteAsync(PaginasSoloEnEstaPc);
            return;
        }
        await siguiente(contexto);
    });

    /// <summary>Lo que contesta una página del servicio pedida desde otro aparato.</summary>
    public const string PaginasSoloEnEstaPc =
        "Las páginas de Papelería POS solo se abren en la caja principal. Para contar o tomar fotos con el celular, usa la app.";

    public static void MapearApiRedCifrada(this IEndpointRouteBuilder app)
    {
        app.MapearApiLlavesDeLosEquipos();
        app.MapearApiSesion();
        app.MapearApiTransicionDeLaRed();
        app.MapearApiFirmaDeLaCopia();
    }
}
