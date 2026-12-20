using System.Net;
using System.Reflection;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PapeleriaPos.Datos.Central;
using PapeleriaPos.Nucleo.Central;
using PapeleriaPos.Servicio.Central;
using PapeleriaPos.Servicio.Central.Panel;

namespace PapeleriaPos.Servicio;

/// <summary>
/// El servidor central (docs/propuestas/central-subida-y-cuadre.md, «El modo central»): el mismo programa del servicio, con
/// <c>"PapeleriaPos": { "Modo": "Central" }</c> en su configuración (servicio.json, en la carpeta de datos; o la variable de entorno
/// <c>PapeleriaPos__Modo</c>). Corre en la nube, en Linux ARM de 64 bits.
/// <para>
/// Arranca solo lo suyo: su estado, el enlace de las sucursales, los lotes que suben (paso 4, <see cref="Central.ApiCentral"/>) y el
/// cuadre de cada réplica con su tienda (paso 6, <see cref="CuadreDelCentral"/>), con
/// <c>central.db</c> y una réplica por sucursal en su carpeta de datos. No arranca la venta, el puente de eleventa, Telegram, la vigilancia
/// de impresoras ni de la red, el descubrimiento en la red ni Control Print; no abre la base de una tienda como tal (las réplicas solo se
/// migran: nada de lo que la tienda corre al preparar su base) y no hace respaldos. Tampoco hay confianza local: ni el paso sin llave
/// desde la misma PC ni la página de la caja. Y no carga lo nativo del servicio (SkiaSharp para el logo y las fotos, OnnxRuntime para
/// quitar el fondo); el de SQLite sí, para sus bases.
/// </para>
/// <para>
/// Escucha solo en <c>Central:Urls</c> (por omisión, <c>http://localhost:5080</c>), no en el <c>Urls</c> de appsettings.json, que en la
/// tienda abre el 5080 a toda la red: en la nube se le pone su dirección de NetBird y nada más.
/// </para>
/// </summary>
public static class ModoCentral
{
    /// <summary>
    /// La clave del modo: con su sección propia, no «Modo» a secas, que leería también una variable de entorno «Modo» (o «MODO») de la
    /// máquina que nada tiene que ver, y detendría la tienda (revisión del PR #276).
    /// </summary>
    public const string Clave = "PapeleriaPos:Modo";

    /// <summary>El valor de <see cref="Clave"/> que lo prende (sin importar mayúsculas).</summary>
    public const string Nombre = "Central";

    /// <summary>Donde escucha si no se configura «Central:Urls»: solo en la misma máquina.</summary>
    public const string UrlsPorOmision = "http://localhost:5080";

    /// <summary>El valor de «Modo» de la tienda: el de siempre, igual que sin «Modo».</summary>
    public const string Tienda = "Tienda";

    /// <summary>
    /// El ajuste que enciende el panel mínimo de solo consulta (docs/propuestas/central-panel.md, «Apagado de fábrica»).
    /// Sin él (o en <c>false</c>), el panel no existe.
    /// </summary>
    public const string ClavePanel = "Central:Panel";

    /// <summary>El ajuste del certificado TLS (.pfx) cuando se enciende el panel.</summary>
    public const string ClaveCertificado = "Central:Certificado";
    public const string ClaveCertificadoClave = "Central:CertificadoClave";

    /// <summary>Si el panel del central está encendido (<see cref="ClavePanel"/>). Apagado de fábrica.</summary>
    public static bool PanelActivo(IConfiguration configuracion) => configuracion[ClavePanel] switch
    {
        null or "" => false,
        var valor when bool.TryParse(valor, out var activo) => activo,
        var valor => throw new InvalidOperationException(
            $"«{ClavePanel}» dice «{valor}»: solo puede ser true o false (o no estar); así no arranca."),
    };

    /// <summary>
    /// Si <see cref="Clave"/> es «Central». Sin ella, o con «Tienda», es la tienda, como siempre. Cualquier otro valor («Centrl») no
    /// arranca (revisión del PR #263): un central con su modo mal escrito arrancaría como tienda, con su base, el 5080 abierto a toda la
    /// red y la confianza local. Por lo mismo, el servicio del sistema del central (paso 8) pone <c>PapeleriaPos__Modo=Central</c> en su
    /// propio entorno, no solo en servicio.json, que es opcional.
    /// </summary>
    public static bool Activo(IConfiguration configuracion) => configuracion[Clave] switch
    {
        null or "" => false,
        var modo when string.Equals(modo, Nombre, StringComparison.OrdinalIgnoreCase) => true,
        var modo when string.Equals(modo, Tienda, StringComparison.OrdinalIgnoreCase) => false,
        var modo => throw new InvalidOperationException(
            $"«{Clave}» dice «{modo}»: solo puede ser «{Nombre}» (el servidor central) o «{Tienda}» (o no estar). Corrígelo en servicio.json o "
            + "en la variable de entorno PapeleriaPos__Modo; así no arranca."),
    };

    /// <summary>
    /// Lo que dice el central si se le pide un verbo de la tienda (<c>pin-usuario</c>, <c>mudanza-sacar</c>): no tiene la base de una
    /// tienda, y en lugar de hacerlo arrancaría el servidor.
    /// </summary>
    public static string SinVerbosDeLaTienda(string verbo) =>
        $"«{verbo}» es de la tienda y este es el servidor central («{Clave}»: «{Nombre}»): no tiene la base de una tienda. No se hizo nada.";

    /// <summary>Arma el central con lo que ya trae <paramref name="builder"/> (appsettings.json, servicio.json, el entorno).</summary>
    public static WebApplication Armar(WebApplicationBuilder builder)
    {
        var panelActivo = PanelActivo(builder.Configuration);
        var urls = RevisarUrls(builder.Configuration["Central:Urls"] is { Length: > 0 } propias ? propias : UrlsPorOmision, panelActivo);
        // Con «Kestrel:Endpoints» configurado, Kestrel no usa UseUrls (ni avisa): escucharía donde digan esos, sin revisar.
        if (builder.Configuration.GetSection("Kestrel:Endpoints").GetChildren().Any())
            throw new InvalidOperationException(
                "En el central no se usa «Kestrel:Endpoints»: Kestrel ignoraría «Central:Urls». Quítalo y pon la dirección en «Central:Urls»; "
                + "así no arranca.");
        builder.WebHost.UseUrls(urls);
        // Como servicio de Windows también arranca (las pruebas en Windows). En Linux lo levanta systemd (paso 8, instalacion/central/)
        // como un proceso simple: sin UseSystemd, la unidad es Type=simple.
        builder.Host.UseWindowsService(o => o.ServiceName = "PapeleriaPos");
        // Lo que falle en el Visor de eventos no tumba lo que se estaba registrando (VisorSinFallas, revisión del #344). El central no
        // tiene el registro en archivos de la tienda: ahí no queda la nota de que el Visor no se pudo escribir.
        VisorSinFallas.Envolver(builder.Services);

        X509Certificate2? certificadoPanel = null;
        if (builder.Configuration[ClaveCertificado] is { Length: > 0 } rutaCertificado)
        {
            if (!File.Exists(rutaCertificado))
                throw new InvalidOperationException($"«{ClaveCertificado}» apunta a «{rutaCertificado}», pero el archivo no existe; así no arranca.");
            certificadoPanel = X509CertificateLoader.LoadPkcs12FromFile(rutaCertificado, builder.Configuration[ClaveCertificadoClave]);
        }

        // El lote más grande que se acepta (el contrato): Kestrel corta antes lo que pase de ahí. La ruta lo vuelve a revisar al leer.
        builder.WebHost.ConfigureKestrel(o =>
        {
            o.Limits.MaxRequestBodySize = ContratoDeSubida.BytesComprimidosMaximos;
            if (panelActivo || urls.Contains("https://", StringComparison.OrdinalIgnoreCase))
            {
                o.ConfigureHttpsDefaults(tls =>
                {
                    tls.SslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13;
                    if (certificadoPanel is not null)
                        tls.ServerCertificate = certificadoPanel;
                });
            }
        });

        var carpeta = RutasServicio.CarpetaDeDatos(builder.Configuration);
        PrepararCarpeta(carpeta);
        // central.db, con su contexto y sus migraciones (no las de la tienda). Si no se puede, no arranca.
        CentralDbContext.PrepararAsync(carpeta).GetAwaiter().GetResult();

        // Las réplicas que ya hay, al día antes de atender (el central se actualiza antes que las tiendas): sin cancelarse a la mitad.
        // Una dañada no detiene a las demás: queda como aviso para el dueño y su sucursal recibe 503 mientras tanto.
        var replicas = new ReplicasDelCentral(carpeta);
        var problemas = replicas.PrepararLasQueHayAsync().GetAwaiter().GetResult();
        if (problemas.Count > 0)
            AvisarAlArrancarAsync(carpeta, problemas).GetAwaiter().GetResult();

        builder.Services.TryAddSingleton(TimeProvider.System);
        builder.Services.TryAddSingleton(replicas);
        builder.Services.TryAddSingleton(new OpcionesDelReceptor());
        builder.Services.TryAddSingleton(new OpcionesDelCuadre());
        builder.Services.AddSingleton(p => new EnlaceDeSucursales(carpeta, p.GetRequiredService<TimeProvider>()));
        builder.Services.AddSingleton(p => new ReceptorDeLotes(carpeta, p.GetRequiredService<ReplicasDelCentral>(),
            p.GetRequiredService<TimeProvider>(), p.GetRequiredService<ILogger<ReceptorDeLotes>>(), p.GetRequiredService<OpcionesDelReceptor>()));
        // El cuadre comparte el candado de los lotes: por eso recibe al mismo receptor.
        builder.Services.AddSingleton(p => new CuadreDelCentral(carpeta, p.GetRequiredService<ReplicasDelCentral>(),
            p.GetRequiredService<ReceptorDeLotes>(), p.GetRequiredService<TimeProvider>(), p.GetRequiredService<ILogger<CuadreDelCentral>>(),
            p.GetRequiredService<OpcionesDelCuadre>()));
        ApiCentral.AgregarLimites(builder.Services, builder.Configuration);
        if (panelActivo)
            PanelDelCentral.Agregar(builder, carpeta);

        var app = builder.Build();
        if (certificadoPanel is not null)
            app.Lifetime.ApplicationStopped.Register(certificadoPanel.Dispose);
        app.Logger.LogInformation("Papelería POS {Version} en modo central, escuchando en {Urls}; datos en {Carpeta}.", Version, urls, carpeta);
        foreach (var (sucursal, problema) in problemas)
            app.Logger.LogWarning("Réplica de la sucursal {Sucursal}: {Problema}", sucursal, problema);
        app.UseRateLimiter();
        if (panelActivo)
            PanelDelCentral.UsarMiddlewares(app);
        app.MapGet("/api/central/estado", () => new EstadoDelCentral(Nombre, Version));
        ApiCentral.Mapear(app);
        if (panelActivo)
            PanelDelCentral.Mapear(app);
        return app;
    }

    /// <summary>Lo que no se pudo con las réplicas al arrancar, como aviso para el dueño (uno por sucursal mientras dure).</summary>
    private static async Task AvisarAlArrancarAsync(string carpeta, IReadOnlyList<(Guid Sucursal, string Problema)> problemas)
    {
        await using var db = new CentralDbContext(CentralDbContext.Opciones(carpeta));
        var ahora = DateTime.UtcNow;
        foreach (var (sucursal, problema) in problemas)
        {
            if (await db.Avisos.FirstOrDefaultAsync(a => a.SucursalId == sucursal && a.Motivo == MotivosDeAviso.ReplicaDanada && a.ResueltoUtc == null)
                is { } vigente)
            {
                vigente.Veces++;
                vigente.UltimaUtc = ahora;
                vigente.Texto = problema;
            }
            else
                db.Avisos.Add(new AvisoDelCentral
                {
                    SucursalId = sucursal, FechaUtc = ahora, UltimaUtc = ahora, Texto = problema, Motivo = MotivosDeAviso.ReplicaDanada,
                });
        }
        await db.SaveChangesAsync();
    }

    /// <summary>
    /// Las direcciones de «Central:Urls» (separadas por «;») tienen que ser una dirección concreta: la de NetBird o localhost
    /// (docs/propuestas/central-subida-y-cuadre.md, «Por dónde viaja»). Es una lista blanca (revisión del PR #276): «localhost» o una IP
    /// que no sea la de «todas» (0.0.0.0, [::], ni la IPv4 de todas dentro de IPv6). Kestrel abre en todas las redes de la máquina cualquier
    /// otra cosa, también un nombre de máquina («http://central:5080») o «*»; así no arranca. Devuelve la lista limpia, la que se le pasa a
    /// Kestrel.
    /// </summary>
    public static string RevisarUrls(string urls) => RevisarUrls(urls, panelActivo: false);

    public static string RevisarUrls(string urls, bool panelActivo)
    {
        var limpias = new List<string>();
        var tieneHttps = false;
        foreach (var url in urls.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            BindingAddress direccion;
            try
            {
                direccion = BindingAddress.Parse(url);
            }
            catch (FormatException ex)
            {
                throw new InvalidOperationException($"«Central:Urls» tiene «{url}», que no es una dirección: {ex.Message}", ex);
            }
            if (!string.Equals(direccion.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(direccion.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException($"«Central:Urls» tiene «{url}»: solo se admite http:// o https://; así no arranca.");
            }
            if (!EsConcreta(direccion.Host))
                throw new InvalidOperationException(
                    $"«Central:Urls» tiene «{url}», que no es una dirección concreta: Kestrel escucharía en todas las redes de la máquina. El "
                    + "central escucha solo en su dirección de NetBird (por ejemplo http://100.64.0.10:5080) o en localhost; así no arranca.");
            if (string.Equals(direccion.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
                tieneHttps = true;
            limpias.Add(url);
        }
        if (limpias.Count == 0)
            throw new InvalidOperationException("«Central:Urls» no tiene ninguna dirección; así no arranca.");
        if (panelActivo && !tieneHttps)
            throw new InvalidOperationException(
                $"Con «{ClavePanel}» encendido, «Central:Urls» debe incluir al menos una dirección «https://» (por ejemplo https://100.64.0.10:5443); así no arranca.");
        return string.Join(';', limpias);
    }

    private static bool EsConcreta(string host)
    {
        if (string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase))
            return true;
        if (!IPAddress.TryParse(host.Trim('[', ']'), out var ip))
            return false;
        if (ip.IsIPv4MappedToIPv6)
            ip = ip.MapToIPv4();
        return !ip.Equals(IPAddress.Any) && !ip.Equals(IPAddress.IPv6Any);
    }

    /// <summary>
    /// La carpeta de datos: central.db y las réplicas de las sucursales van ahí. Fuera de Windows queda solo para el usuario del servicio
    /// (0700; en systemd, StateDirectory=papeleriapos con StateDirectoryMode=0700). Y se prueba escribiendo de verdad: si no se puede, no
    /// arranca y dice por qué, en lugar de arrancar y fallar después.
    /// </summary>
    public static void PrepararCarpeta(string carpeta)
    {
        try
        {
            if (OperatingSystem.IsWindows())
                Directory.CreateDirectory(carpeta);
            else
            {
                const UnixFileMode SoloElUsuario = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
                Directory.CreateDirectory(carpeta, SoloElUsuario);
                if (File.GetUnixFileMode(carpeta) != SoloElUsuario)
                    File.SetUnixFileMode(carpeta, SoloElUsuario);
            }
            var prueba = Path.Combine(carpeta, $".escritura-{Environment.ProcessId}");
            File.WriteAllText(prueba, "");
            File.Delete(prueba);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException(
                $"El central no puede usar su carpeta de datos ({carpeta}): {ex.Message} Tiene que ser del usuario del servicio, con permisos "
                + "0700 (en systemd, StateDirectory=papeleriapos y StateDirectoryMode=0700); así no arranca.",
                ex);
        }
    }

    /// <summary>La versión del programa, sin el commit (1.0.84).</summary>
    public static string Version { get; } =
        typeof(ModoCentral).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "0";
}

/// <summary>Lo que contesta el central de sí mismo: que es el central y su versión. Nada de la carpeta ni de la máquina.</summary>
public sealed record EstadoDelCentral(string Modo, string Version);
