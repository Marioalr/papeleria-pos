using System.Reflection;

namespace PapeleriaPos.Servicio;

/// <summary>
/// El servidor central (docs/propuestas/central-subida-y-cuadre.md, «El modo central»): el mismo programa del servicio, con
/// <c>"Modo": "Central"</c> en su configuración (servicio.json, en la carpeta de datos; o la variable de entorno <c>Modo</c>). Corre en
/// la nube, en Linux ARM de 64 bits.
/// <para>
/// Arranca solo lo suyo. Hoy (paso 2) no hay nada suyo todavía: contesta su estado y nada más. No arranca la venta, el puente de
/// eleventa, Telegram, la vigilancia de impresoras ni de la red, el descubrimiento en la red ni Control Print; no abre la base de una
/// tienda (ni la crea, ni la migra) y no hace respaldos. Tampoco hay confianza local: ni el paso sin llave desde la misma PC ni la página
/// de la caja. Y no carga lo nativo del servicio (SkiaSharp para el logo y las fotos, OnnxRuntime para quitar el fondo).
/// </para>
/// <para>
/// Escucha solo en <c>Central:Urls</c> (por omisión, <c>http://localhost:5080</c>), no en el <c>Urls</c> de appsettings.json, que en la
/// tienda abre el 5080 a toda la red: en la nube se le pone su dirección de NetBird y nada más.
/// </para>
/// </summary>
public static class ModoCentral
{
    /// <summary>El valor de «Modo» que lo prende (sin importar mayúsculas).</summary>
    public const string Nombre = "Central";

    /// <summary>Donde escucha si no se configura «Central:Urls»: solo en la misma máquina.</summary>
    public const string UrlsPorOmision = "http://localhost:5080";

    public static bool Activo(IConfiguration configuracion) =>
        string.Equals(configuracion["Modo"], Nombre, StringComparison.OrdinalIgnoreCase);

    /// <summary>Arma el central con lo que ya trae <paramref name="builder"/> (appsettings.json, servicio.json, el entorno).</summary>
    public static WebApplication Armar(WebApplicationBuilder builder)
    {
        var urls = builder.Configuration["Central:Urls"] is { Length: > 0 } propias ? propias : UrlsPorOmision;
        builder.WebHost.UseUrls(urls);
        // Como servicio de Windows también arranca (las pruebas en Windows); en Linux lo levanta systemd (paso 8, instalacion/central/).
        builder.Host.UseWindowsService(o => o.ServiceName = "PapeleriaPos");

        // La carpeta de datos tiene que existir y poderse escribir: lo de los pasos siguientes (central.db) va ahí. Si no se puede, no
        // arranca y lo dice, en lugar de arrancar a medias.
        var carpeta = RutasServicio.CarpetaDeDatos(builder.Configuration);
        Directory.CreateDirectory(carpeta);

        var app = builder.Build();
        app.Logger.LogInformation("Papelería POS {Version} en modo central, escuchando en {Urls}; datos en {Carpeta}.", Version, urls, carpeta);
        app.MapGet("/api/central/estado", () => new EstadoDelCentral(Nombre, Version));
        return app;
    }

    /// <summary>La versión del programa, sin el commit (1.0.84).</summary>
    public static string Version { get; } =
        typeof(ModoCentral).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "0";
}

/// <summary>Lo que contesta el central de sí mismo: que es el central y su versión. Nada de la carpeta ni de la máquina.</summary>
public sealed record EstadoDelCentral(string Modo, string Version);
