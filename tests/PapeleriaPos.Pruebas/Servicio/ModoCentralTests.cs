using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using PapeleriaPos.Datos;
using PapeleriaPos.Servicio;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// El servidor central, paso 2 (docs/propuestas/central-subida-y-cuadre.md, «Pasos»): con «PapeleriaPos:Modo»: «Central» el servicio arranca vacío,
/// sin nada de la tienda, y su carpeta de datos fuera de Windows ya no es /usr/share.
/// </summary>
public sealed class ModoCentralTests : IDisposable
{
    private readonly string _carpeta = Path.Combine(Path.GetTempPath(), $"pos-central-{Guid.NewGuid():N}", "datos");

    public void Dispose()
    {
        var raiz = Path.GetDirectoryName(_carpeta)!;
        if (Directory.Exists(raiz))
            Directory.Delete(raiz, recursive: true);
    }

    /// <summary>Lo que la tienda sí contesta (<see cref="Sin_el_modo_arranca_la_tienda_como_siempre"/>): la página de la caja y su API.</summary>
    private static readonly string[] RutasDeLaTienda = ["/", "/api/estado", "/api/cajas"];

    private FabricaDePrueba Central() => new(b =>
    {
        b.UseSetting(ModoCentral.Clave, "central");
        b.UseSetting("Datos:Carpeta", _carpeta);
    });

    [Fact]
    public async Task Contesta_su_estado_y_nada_de_la_tienda()
    {
        await using var fabrica = Central();
        using var cliente = fabrica.CreateClient();

        var estado = await cliente.GetFromJsonAsync<EstadoDelCentral>("/api/central/estado");
        Assert.Equal(new EstadoDelCentral("Central", ModoCentral.Version), estado);

        // Ni la API de la tienda ni la página de la caja (la confianza local no existe en el central): aunque se pida desde la misma máquina.
        foreach (var ruta in RutasDeLaTienda)
            Assert.Equal(HttpStatusCode.NotFound, (await cliente.GetAsync(ruta)).StatusCode);
    }

    [Fact]
    public async Task No_arranca_ningun_trabajo_de_la_tienda_ni_abre_su_base()
    {
        await using var fabrica = Central();
        _ = fabrica.Server;

        // Ni eleventa, Telegram, impresoras, red, descubrimiento, respaldos ni Control Print: ningún trabajo de fondo del POS (ni uno suyo:
        // el paso 4 solo contesta).
        var propios = fabrica.Services.GetServices<IHostedService>()
            .Select(s => s.GetType())
            .Where(t => t.Assembly.GetName().Name?.StartsWith("PapeleriaPos", StringComparison.Ordinal) == true)
            .Select(t => t.FullName);
        Assert.Empty(propios);
        // Ni la base de una tienda: no se registra, y en la carpeta de datos queda solo central.db (paso 4; las réplicas, hasta que suba
        // una sucursal), solo para el usuario del servicio.
        Assert.Null(fabrica.Services.GetService<PosDbContext>());
        Assert.True(Directory.Exists(_carpeta));
        Assert.Equal([PapeleriaPos.Datos.Central.CentralDbContext.Archivo],
            Directory.EnumerateFileSystemEntries(_carpeta).Select(Path.GetFileName).Where(a => !a!.EndsWith("-wal", StringComparison.Ordinal) && !a.EndsWith("-shm", StringComparison.Ordinal)));
        if (!OperatingSystem.IsWindows())
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(_carpeta));
    }

    [Fact]
    public async Task Sus_rutas_son_exactamente_las_suyas()
    {
        await using var fabrica = Central();
        _ = fabrica.Server;

        var rutas = fabrica.Services.GetServices<EndpointDataSource>()
            .SelectMany(d => d.Endpoints)
            .OfType<RouteEndpoint>()
            .Select(e => e.RoutePattern.RawText)
            .Order();
        // Paso 4: el enlace (con el código) y los lotes (con la llave). Paso 6: el cuadre (con la llave). Y nada más
        // (CentralRecibeApiTests).
        Assert.Equal(["/api/central/cuadre", "/api/central/enlace", "/api/central/estado", "/api/central/lotes"], rutas);
    }

    [Theory]
    [InlineData("Centrl")]
    [InlineData("central ")]
    [InlineData("Sucursal")]
    public async Task Un_modo_mal_escrito_no_arranca(string modo)
    {
        var configuracion = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { [ModoCentral.Clave] = modo }).Build();
        var error = Assert.Throws<InvalidOperationException>(() => ModoCentral.Activo(configuracion));
        Assert.Contains($"«{modo}»", error.Message, StringComparison.Ordinal);

        // Ni como tienda: el servicio de verdad no arranca, y en su carpeta no crea ninguna base.
        await using var fabrica = new FabricaDePrueba(b =>
        {
            b.UseSetting(ModoCentral.Clave, modo);
            b.UseSetting("Datos:Carpeta", _carpeta);
        });
        var alArrancar = Assert.ThrowsAny<Exception>(() => fabrica.Server);
        Assert.Contains($"«{ModoCentral.Clave}»", alArrancar.GetBaseException().Message, StringComparison.Ordinal);
        Assert.False(Directory.Exists(_carpeta) && Directory.EnumerateFiles(_carpeta, "pos.db*").Any());
    }

    [Theory]
    [InlineData("http://*:5080")]
    [InlineData("http://+:5080")]
    [InlineData("http://0.0.0.0:5080")]
    [InlineData("http://[::]:5080")]
    [InlineData("http://localhost:5080;http://*:5081")]
    // Lo que no es localhost ni una IP, Kestrel lo abre en todas las redes (revisión del PR #276).
    [InlineData("http://central:5080")]
    [InlineData("http://0:5080")]
    [InlineData("http://[0:0:0:0:0:0:0:0]:5080")]
    [InlineData("http://[::ffff:0.0.0.0]:5080")]
    [InlineData(";")]
    public void No_escucha_en_todas_las_redes(string urls)
    {
        var error = Assert.Throws<InvalidOperationException>(() => ModoCentral.RevisarUrls(urls));
        Assert.Contains("«Central:Urls»", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(ModoCentral.UrlsPorOmision, ModoCentral.UrlsPorOmision)]
    [InlineData("http://LOCALHOST:5080", "http://LOCALHOST:5080")]
    [InlineData("http://100.64.0.10:5080", "http://100.64.0.10:5080")]
    [InlineData(" http://127.0.0.1:5080 ;; http://[fd00::1]:5080 ", "http://127.0.0.1:5080;http://[fd00::1]:5080")]
    public void Escucha_en_una_direccion_concreta(string urls, string limpias) => Assert.Equal(limpias, ModoCentral.RevisarUrls(urls));

    [Fact]
    public async Task Con_Kestrel_Endpoints_no_arranca()
    {
        // Kestrel:Endpoints manda sobre UseUrls sin avisar: escucharía donde diga, sin la revisión de Central:Urls.
        await using var fabrica = new FabricaDePrueba(b =>
        {
            b.UseSetting(ModoCentral.Clave, "Central");
            b.UseSetting("Datos:Carpeta", _carpeta);
            b.UseSetting("Kestrel:Endpoints:Todo:Url", "http://*:5080");
        });
        var error = Assert.ThrowsAny<Exception>(() => fabrica.Server);
        Assert.Contains("Kestrel:Endpoints", error.GetBaseException().Message, StringComparison.Ordinal);
    }

    [Fact]
    public void La_carpeta_que_ya_existe_abierta_queda_solo_para_el_usuario()
    {
        if (OperatingSystem.IsWindows())
            return;
        Directory.CreateDirectory(_carpeta);
        File.SetUnixFileMode(_carpeta, (UnixFileMode)Convert.ToInt32("755", 8));

        ModoCentral.PrepararCarpeta(_carpeta);

        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(_carpeta));
        Assert.Empty(Directory.EnumerateFileSystemEntries(_carpeta));
    }

    [Fact]
    public async Task Con_el_appsettings_de_siempre_no_abre_el_5080_a_toda_la_red()
    {
        // appsettings.json trae «Urls»: «http://*:5080» para la tienda; el central no lo toma.
        Assert.Contains("\"http://*:5080\"", File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "appsettings.json")), StringComparison.Ordinal);
        await using var fabrica = Central();
        Assert.Equal(ModoCentral.UrlsPorOmision, fabrica.Services.GetRequiredService<IConfiguration>()[WebHostDefaults.ServerUrlsKey]);
    }

    [Fact]
    public void Sin_poder_escribir_en_su_carpeta_no_arranca()
    {
        // Solo fuera de Windows y sin ser root (root escribe donde sea).
        if (OperatingSystem.IsWindows() || Environment.UserName == "root")
            return;
        var padre = Path.GetDirectoryName(_carpeta)!;
        Directory.CreateDirectory(padre);
        File.SetUnixFileMode(padre, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        try
        {
            var error = Assert.Throws<InvalidOperationException>(() => ModoCentral.PrepararCarpeta(_carpeta));
            Assert.Contains("0700", error.Message, StringComparison.Ordinal);

            // Y si ya existe pero no se puede escribir en ella, tampoco.
            File.SetUnixFileMode(padre, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            Directory.CreateDirectory(_carpeta);
            File.SetUnixFileMode(_carpeta, UnixFileMode.UserRead | UnixFileMode.UserExecute);
            File.SetUnixFileMode(padre, UnixFileMode.UserRead | UnixFileMode.UserExecute);
            Assert.Throws<InvalidOperationException>(() => ModoCentral.PrepararCarpeta(Path.Combine(_carpeta, "adentro")));
        }
        finally
        {
            File.SetUnixFileMode(padre, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            if (Directory.Exists(_carpeta))
                File.SetUnixFileMode(_carpeta, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    [Fact]
    public async Task Sin_el_modo_arranca_la_tienda_como_siempre()
    {
        foreach (var modo in new[] { "", "Tienda", "tienda" })
            Assert.False(ModoCentral.Activo(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { [ModoCentral.Clave] = modo }).Build()));
        // Un «Modo» a secas (una variable de entorno de la máquina que nada tiene que ver) no es el del POS: ni lo prende ni detiene la tienda.
        Assert.False(ModoCentral.Activo(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Modo"] = "Otro" }).Build()));
        Assert.False(ModoCentral.Activo(new ConfigurationBuilder().Build()));

        await using var servicio = await ServicioDePrueba.CrearAsync();
        using var cliente = servicio.Fabrica.CreateClient();
        Assert.Equal(HttpStatusCode.NotFound, (await cliente.GetAsync("/api/central/estado")).StatusCode);
        foreach (var ruta in RutasDeLaTienda)
            Assert.NotEqual(HttpStatusCode.NotFound, (await cliente.GetAsync(ruta)).StatusCode);
        // Ni las del central (paso 4): la tienda no recibe lotes ni enlaza.
        foreach (var ruta in new[] { PapeleriaPos.Nucleo.Central.ContratoDeSubida.RutaDeLotes, PapeleriaPos.Nucleo.Central.ContratoDeSubida.RutaDelEnlace })
            // La página de la caja atrapa cualquier GET, así que un POST ahí es 405 (y no 404): nadie lo atiende.
            Assert.Equal(HttpStatusCode.MethodNotAllowed, (await cliente.PostAsync(ruta, new StringContent("{}"))).StatusCode);
    }

    [Fact]
    public void La_carpeta_de_datos_fuera_de_Windows_es_var_lib()
    {
        var vacia = new ConfigurationBuilder().Build();
        var esperada = OperatingSystem.IsWindows()
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "PapeleriaPos")
            : "/var/lib/papeleriapos";
        Assert.Equal(esperada, RutasServicio.CarpetaDeDatos(vacia));
        Assert.Equal(Path.Combine(esperada, "servicio.json"), RutasServicio.ConfiguracionDeLaPc(vacia));
        Assert.DoesNotContain("/usr/share", RutasServicio.CarpetaDeDatos(vacia), StringComparison.Ordinal);

        var configurada = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Datos:Carpeta"] = _carpeta }).Build();
        Assert.Equal(_carpeta, RutasServicio.CarpetaDeDatos(configurada));
        Assert.Equal($"Data Source={Path.Combine(_carpeta, "pos.db")}", RutasServicio.CadenaConexion(configurada));
    }

    [Fact]
    public void El_panel_viene_apagado_de_fabrica_y_solo_enciende_con_Central_Panel()
    {
        Assert.False(ModoCentral.PanelActivo(new ConfigurationBuilder().Build()));
        foreach (var valor in new[] { "", "false", "False" })
            Assert.False(ModoCentral.PanelActivo(new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { [ModoCentral.ClavePanel] = valor }).Build()));

        foreach (var valor in new[] { "true", "True" })
            Assert.True(ModoCentral.PanelActivo(new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { [ModoCentral.ClavePanel] = valor }).Build()));

        var mala = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [ModoCentral.ClavePanel] = "si" }).Build();
        var error = Assert.Throws<InvalidOperationException>(() => ModoCentral.PanelActivo(mala));
        Assert.Contains(ModoCentral.ClavePanel, error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("http://100.64.0.10:5080")]
    [InlineData("http://localhost:5080")]
    public async Task Con_panel_encendido_y_sin_https_el_central_no_arranca_y_dice_por_que(string? urls)
    {
        await using var fabrica = new FabricaDePrueba(b =>
        {
            b.UseSetting(ModoCentral.Clave, "Central");
            b.UseSetting(ModoCentral.ClavePanel, "true");
            b.UseSetting("Datos:Carpeta", _carpeta);
            if (urls is not null)
                b.UseSetting("Central:Urls", urls);
        });
        var error = Assert.ThrowsAny<Exception>(() => fabrica.Server).GetBaseException();
        Assert.IsType<InvalidOperationException>(error);
        Assert.Contains("https://", error.Message, StringComparison.Ordinal);
        Assert.Contains("Central:Urls", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Sin_Central_Panel_no_registra_ni_mapea_ninguna_ruta_del_panel_ni_por_https()
    {
        await using var fabrica = Central();
        using var clienteHttps = fabrica.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
        });
        foreach (var ruta in new[] { "/", "/entrar", "/contrasena", "/panel.css" })
            Assert.Equal(HttpStatusCode.NotFound, (await clienteHttps.GetAsync(ruta)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await clienteHttps.PostAsync("/salir", new FormUrlEncodedContent([]))).StatusCode);
    }

    [Fact]
    public async Task Con_panel_encendido_y_https_si_arranca_y_mapea_las_rutas_del_panel()
    {
        await using var fabrica = new FabricaDePrueba(b =>
        {
            b.UseSetting(ModoCentral.Clave, "Central");
            b.UseSetting(ModoCentral.ClavePanel, "true");
            b.UseSetting("Central:Urls", "http://127.0.0.1:5080;https://127.0.0.1:5443");
            b.UseSetting("Datos:Carpeta", _carpeta);
        });
        _ = fabrica.Server;

        var rutas = fabrica.Services.GetServices<EndpointDataSource>()
            .SelectMany(d => d.Endpoints)
            .OfType<RouteEndpoint>()
            .Select(e => e.RoutePattern.RawText)
            .Distinct()
            .Order()
            .ToList();
        foreach (var esperada in new[] { "/", "/entrar", "/contrasena", "/salir", "/panel.css", "/api/central/estado" })
            Assert.Contains(esperada, rutas);
    }
}
