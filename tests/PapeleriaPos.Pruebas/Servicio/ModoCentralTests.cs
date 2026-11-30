using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using PapeleriaPos.Datos;
using PapeleriaPos.Servicio;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// El servidor central, paso 2 (docs/propuestas/central-subida-y-cuadre.md, «Pasos»): con «Modo»: «Central» el servicio arranca vacío,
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
        b.UseSetting("Modo", "central");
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

        // Ni eleventa, Telegram, impresoras, red, descubrimiento, respaldos ni Control Print: ningún trabajo de fondo del POS.
        var propios = fabrica.Services.GetServices<IHostedService>()
            .Select(s => s.GetType())
            .Where(t => t.Assembly.GetName().Name?.StartsWith("PapeleriaPos", StringComparison.Ordinal) == true)
            .Select(t => t.FullName);
        Assert.Empty(propios);
        // Ni la base de una tienda: no se registra, y en la carpeta de datos no queda nada (la crea, vacía, para lo que sigue).
        Assert.Null(fabrica.Services.GetService<PosDbContext>());
        Assert.True(Directory.Exists(_carpeta));
        Assert.Empty(Directory.EnumerateFileSystemEntries(_carpeta));
    }

    [Fact]
    public async Task Sin_el_modo_arranca_la_tienda_como_siempre()
    {
        var sinModo = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Modo"] = "" }).Build();
        Assert.False(ModoCentral.Activo(sinModo));
        Assert.False(ModoCentral.Activo(new ConfigurationBuilder().Build()));

        await using var servicio = await ServicioDePrueba.CrearAsync();
        using var cliente = servicio.Fabrica.CreateClient();
        Assert.Equal(HttpStatusCode.NotFound, (await cliente.GetAsync("/api/central/estado")).StatusCode);
        foreach (var ruta in RutasDeLaTienda)
            Assert.NotEqual(HttpStatusCode.NotFound, (await cliente.GetAsync(ruta)).StatusCode);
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
}
