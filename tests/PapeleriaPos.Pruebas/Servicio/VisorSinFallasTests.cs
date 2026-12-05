using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.EventLog;
using PapeleriaPos.Pruebas.Interfaz;
using PapeleriaPos.Servicio;

// Los tipos del Visor (solo de Windows) aquí se registran y se comparan; en Linux nunca se escribe en él.
#pragma warning disable CA1416

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// El Visor de eventos nunca tumba lo que se estaba registrando (<see cref="VisorSinFallas"/>): en el CI, el primer aviso de un servicio
/// recién instalado no se pudo escribir en el Visor, y la excepción salió en medio de la primera migración de la base, que falló. Aquí el
/// Visor es uno de mentiras que falla igual (en Linux no hay Visor, y en Windows no se puede hacer fallar a voluntad).
/// </summary>
public sealed class VisorSinFallasTests : IDisposable
{
    private const string ComoFallo = "Cannot open log for source 'PapeleriaPos.Servicio'. You may not have write access.";

    private readonly string _carpeta = Path.Combine(Path.GetTempPath(), $"visor-sin-fallas-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_carpeta))
            Directory.Delete(_carpeta, recursive: true);
    }

    [Fact]
    public void Lo_que_falla_en_el_Visor_no_le_llega_a_quien_registra_y_los_demas_lo_tienen()
    {
        // Así lo hace Microsoft.Extensions.Logging sin esto: la falla del proveedor le sale a quien registra (la migración, una venta).
        using (var sinEnvolver = LoggerFactory.Create(l => l.AddProvider(new VisorQueFalla())))
            Assert.Throws<AggregateException>(() => sinEnvolver.CreateLogger("PapeleriaPos.Servicio.Prueba").LogWarning("un aviso"));

        var archivos = new RegistroEnMemoria();
        var fallas = new List<Exception>();
        using var fabrica = LoggerFactory.Create(l =>
        {
            l.AddProvider(archivos);
            l.AddProvider(new VisorSinFallas(new VisorQueFalla(), fallas.Add));
        });
        var log = fabrica.CreateLogger("PapeleriaPos.Servicio.Prueba");

        Assert.Null(Record.Exception(() =>
        {
            log.LogWarning("un aviso a media migración");
            log.LogError("y un error después");
            using (log.BeginScope("con su ámbito"))
                log.LogWarning("y otro dentro de un ámbito");
        }));
        Assert.Equal(["un aviso a media migración", "y un error después", "y otro dentro de un ámbito"], archivos.Textos);
        // Una vez por arranque, aunque siga fallando.
        Assert.Equal(ComoFallo, Assert.Single(fallas).Message);
    }

    [Fact]
    public void Si_el_Visor_ni_siquiera_da_su_registrador_tampoco_truena()
    {
        var archivos = new RegistroEnMemoria();
        var fallas = new List<Exception>();
        using var fabrica = LoggerFactory.Create(l =>
        {
            l.AddProvider(archivos);
            l.AddProvider(new VisorSinFallas(new VisorQueFalla(alCrear: true), fallas.Add));
        });

        Assert.Null(Record.Exception(() => fabrica.CreateLogger("PapeleriaPos.Servicio.Prueba").LogWarning("un aviso")));
        Assert.Equal(["un aviso"], archivos.Textos);
        Assert.Single(fallas);
    }

    [Fact]
    public void Envolver_lo_pone_en_lugar_del_Visor_con_su_filtro_de_solo_avisos()
    {
        var visor = new RegistroEnMemoria();
        var servicios = new ServiceCollection();
        servicios.AddLogging(l =>
        {
            // Como lo deja el arranque de ASP.NET Core en Windows (AddEventLog, sin depender de Windows aquí).
            l.AddFilter<EventLogLoggerProvider>(nivel => nivel >= LogLevel.Warning);
            l.Services.TryAddEnumerable(ServiceDescriptor.Singleton<ILoggerProvider, EventLogLoggerProvider>());
        });

        VisorSinFallas.Envolver(servicios, _ => visor);

        Assert.DoesNotContain(servicios, d => d.ImplementationType == typeof(EventLogLoggerProvider));
        using var proveedor = servicios.BuildServiceProvider();
        Assert.Single(proveedor.GetServices<ILoggerProvider>().OfType<VisorSinFallas>());
        var log = proveedor.GetRequiredService<ILoggerFactory>().CreateLogger("PapeleriaPos.Servicio.Prueba");
        log.LogInformation("esto no va al Visor");
        log.LogWarning("esto sí");
        Assert.Equal(["esto sí"], visor.Textos);
    }

    [Fact]
    public void Los_filtros_del_Visor_en_la_configuracion_le_siguen_llegando()
    {
        var configuracion = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Logging:EventLog:LogLevel:Default"] = "Error" })
            .Build();
        var visor = new RegistroEnMemoria();
        var servicios = new ServiceCollection();
        servicios.AddLogging(l =>
        {
            l.AddConfiguration(configuracion.GetSection("Logging"));
            l.Services.TryAddEnumerable(ServiceDescriptor.Singleton<ILoggerProvider, EventLogLoggerProvider>());
        });

        VisorSinFallas.Envolver(servicios, _ => visor);

        using var proveedor = servicios.BuildServiceProvider();
        var log = proveedor.GetRequiredService<ILoggerFactory>().CreateLogger("PapeleriaPos.Servicio.Prueba");
        log.LogWarning("un aviso, que la configuración deja fuera del Visor");
        log.LogError("un error");
        Assert.Equal(["un error"], visor.Textos);
    }

    [Fact]
    public void Sin_el_Visor_no_cambia_nada()
    {
        var servicios = new ServiceCollection();
        servicios.AddLogging();
        var antes = servicios.ToList();

        VisorSinFallas.Envolver(servicios);

        Assert.Equal(antes, servicios);
    }

    [Fact]
    public async Task La_falla_del_Visor_se_anota_una_vez_en_el_registro_en_archivos()
    {
        var reloj = RelojDeLaRed.Nuevo();
        using var archivos = new RegistroDelServicio(_carpeta, [], reloj, juntar: TimeSpan.Zero);
        var servicios = new ServiceCollection();
        servicios.AddLogging(l => l.Services.TryAddEnumerable(ServiceDescriptor.Singleton<ILoggerProvider, EventLogLoggerProvider>()));
        servicios.AddSingleton<ILoggerProvider>(archivos);

        VisorSinFallas.Envolver(servicios, _ => new VisorQueFalla());

        using (var proveedor = servicios.BuildServiceProvider())
        {
            var log = proveedor.GetRequiredService<ILoggerFactory>().CreateLogger("PapeleriaPos.Servicio.Prueba");
            log.LogWarning("el primer aviso");
            log.LogWarning("el segundo");
            await archivos.AlDiaAsync();
        }

        var texto = File.ReadAllText(Path.Combine(_carpeta, $"servicio-{reloj.GetLocalNow():yyyy-MM-dd}.log"));
        Assert.Contains("Prueba  el primer aviso", texto);
        Assert.Contains("Prueba  el segundo", texto);
        Assert.Single(texto.Split('\n'), l => l.Contains("No se pudo escribir en el Visor de eventos de Windows", StringComparison.Ordinal));
        Assert.Contains(ComoFallo, texto);
    }

    [Fact]
    public async Task En_el_arranque_de_verdad_de_la_tienda_no_queda_un_Visor_suelto()
    {
        await using var servicio = await ServicioDePrueba.CrearSinTiendaAsync();
        NingunoSuelto(servicio.Fabrica.Services);
    }

    [Fact]
    public void En_el_arranque_de_verdad_del_central_tampoco()
    {
        using var central = new FabricaDePrueba(b =>
        {
            b.UseSetting(ModoCentral.Clave, "central");
            b.UseSetting("Datos:Carpeta", Path.Combine(_carpeta, "central"));
        });
        NingunoSuelto(central.Services);
    }

    // En Windows, el arranque de ASP.NET Core agrega el Visor: queda uno y envuelto. En Linux no hay Visor.
    private static void NingunoSuelto(IServiceProvider servicios)
    {
        var proveedores = servicios.GetServices<ILoggerProvider>().ToList();
        Assert.DoesNotContain(proveedores, p => p is EventLogLoggerProvider);
        Assert.Equal(OperatingSystem.IsWindows() ? 1 : 0, proveedores.OfType<VisorSinFallas>().Count());
    }

    /// <summary>
    /// La trampa del orden (revisión del #344): si UseWindowsService quedara debajo de <c>RegistroDelServicio.Agregar</c>, agregaría otro
    /// Visor, suelto (el envuelto ya no lo reconoce como suyo). Fuera de un servicio de Windows no agrega nada, así que aquí se agrega como él.
    /// Ese otro no llega suelto a la fábrica de registros, y tampoco envuelto junto al que ya estaba: cada aviso iría dos veces al Visor.
    /// </summary>
    [Fact]
    public async Task Un_Visor_que_se_agrega_despues_no_llega_suelto_ni_repetido()
    {
        // Sin envolver, ese Visor truena: en Linux ya al dar su registrador (no hay Visor), en Windows al revisar su filtro (que aquí falla).
        var sinEnvolver = ConOtroVisorDespues(envolver: false).BuildServiceProvider();
        try
        {
            Assert.NotNull(Record.Exception(() => sinEnvolver.GetRequiredService<ILoggerFactory>().CreateLogger("PapeleriaPos.Servicio.Prueba").LogWarning("un aviso")));
        }
        finally
        {
            Soltar(sinEnvolver);
        }

        // Con Envolver, el Visor (aquí uno de mentiras) recibe cada aviso una vez. El otro, que truena, se queda fuera: si llegara, aunque
        // fuera envuelto, dejaría en el registro en archivos la nota de que el Visor no se pudo escribir.
        var visor = new RegistroEnMemoria();
        var reloj = RelojDeLaRed.Nuevo();
        using var archivos = new RegistroDelServicio(_carpeta, [], reloj, juntar: TimeSpan.Zero);
        var servicios = ConOtroVisorDespues(envolver: true, _ => visor);
        servicios.AddSingleton<ILoggerProvider>(archivos);
        Assert.Single(servicios, d => d.ImplementationType == typeof(EventLogLoggerProvider));
        var proveedor = servicios.BuildServiceProvider();
        try
        {
            Assert.Null(Record.Exception(() => proveedor.GetRequiredService<ILoggerFactory>().CreateLogger("PapeleriaPos.Servicio.Prueba").LogWarning("un aviso")));
            await archivos.AlDiaAsync();
        }
        finally
        {
            Soltar(proveedor);
        }
        Assert.Equal(["un aviso"], visor.Textos);
        var texto = File.ReadAllText(archivos.ArchivoDeHoy);
        Assert.Contains("Prueba  un aviso", texto);
        Assert.DoesNotContain("No se pudo escribir en el Visor de eventos de Windows", texto);
    }

    // En Linux, el Visor (que ahí no hay) truena también al desecharse: eso no es lo que se prueba. En Windows se desecha como siempre.
    private static void Soltar(ServiceProvider proveedor)
    {
        try
        {
            proveedor.Dispose();
        }
        catch (PlatformNotSupportedException) when (!OperatingSystem.IsWindows())
        {
        }
    }

    // Como en Windows: el arranque de ASP.NET Core agrega el Visor, Agregar lo envuelve, y después otro lo agrega como UseWindowsService.
    // otroVisor: el que envuelve Agregar, en lugar del del Visor (como en Envolver).
    private static ServiceCollection ConOtroVisorDespues(bool envolver, Func<IServiceProvider, ILoggerProvider>? otroVisor = null)
    {
        var servicios = new ServiceCollection();
        servicios.AddLogging(l => l.Services.TryAddEnumerable(ServiceDescriptor.Singleton<ILoggerProvider, EventLogLoggerProvider>()));
        servicios.Configure<EventLogSettings>(s => s.Filter = (_, _) => throw new InvalidOperationException(ComoFallo));
        if (envolver)
            VisorSinFallas.Envolver(servicios, otroVisor);
        servicios.TryAddEnumerable(ServiceDescriptor.Singleton<ILoggerProvider, EventLogLoggerProvider>());
        return servicios;
    }

    /// <summary>Un Visor que falla como el del CI: al escribir, o (con <c>alCrear</c>) ya al dar su registrador.</summary>
    private sealed class VisorQueFalla(bool alCrear = false) : ILoggerProvider
    {
        public ILogger CreateLogger(string categoryName) => alCrear ? throw new InvalidOperationException(ComoFallo) : new Registrador();

        public void Dispose()
        {
        }

        private sealed class Registrador : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => throw new InvalidOperationException(ComoFallo);

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
                throw new InvalidOperationException(ComoFallo);
        }
    }
}
