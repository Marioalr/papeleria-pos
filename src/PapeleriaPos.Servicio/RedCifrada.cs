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

    /// <summary>Antes de todo: por TLS solo sale /api.</summary>
    public static IApplicationBuilder UsarRedCifrada(this IApplicationBuilder app) => app.SoloLaApiPorTls();

    public static void MapearApiRedCifrada(this IEndpointRouteBuilder app)
    {
        app.MapearApiLlavesDeLosEquipos();
        app.MapearApiSesion();
        app.MapearApiTransicionDeLaRed();
        app.MapearApiFirmaDeLaCopia();
    }
}
