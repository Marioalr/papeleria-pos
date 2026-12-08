using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.AspNetCore.Components.WebView.Wpf;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using PapeleriaPos.Interfaz;
using Xunit.Abstractions;
using ComponentBase = Microsoft.AspNetCore.Components.ComponentBase;

namespace PapeleriaPos.Caja.Pruebas;

/// <summary>
/// El panel de los trámites de verdad (2026-12-08): «/curp» nunca abrió en la tienda («La página oficial no abrió aquí») y ninguna
/// prueba creaba el panel; las de Linux usan uno falso. Aquí se arma como en la caja (MainWindow): la página de la caja en una
/// <see cref="VistaDeLaCaja"/>, la capa encima, y el panel con su propio navegador (PR #379: con el de la página de la caja, crear el panel
/// tronaba siempre con 0x8007139F). Nunca va a internet: abre una página en blanco. La carpeta del navegador del panel es una temporal:
/// nunca la de la PC. Sin WebView2 falla con su error; si algo se queda esperando, falla por tiempo.
/// </summary>
public sealed class PanelDeTramitesTests(ITestOutputHelper salida) : IDisposable
{
    private static readonly TimeSpan Plazo = TimeSpan.FromSeconds(180);

    private readonly string _carpeta = Directory.CreateTempSubdirectory("panel-tramites-").FullName;

    private string CarpetaDelNavegador => Path.Combine(_carpeta, "tramites-navegador");

    public void Dispose()
    {
        try
        {
            Directory.Delete(_carpeta, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // El navegador del panel puede tardar en soltar su carpeta: es temporal.
        }
    }

    [Fact]
    public async Task El_panel_abre_dos_tramites_seguidos_con_su_propio_navegador_privado()
    {
        var resultado = await EnUnaVentanaAsync(async (ventana, vista, capa) =>
        {
            var panel = Panel(ventana, vista, capa);
            var primero = await AbrirAsync(panel, capa);
            await panel.CerrarAsync();
            var segundo = await AbrirAsync(panel, capa);
            await panel.CerrarAsync();
            return (primero, segundo, Caja: vista.WebView.CoreWebView2.Environment.UserDataFolder);
        });

        salida.WriteLine($"Primer trámite (crea el navegador): {resultado.primero.Tardo.TotalMilliseconds:0} ms; segundo: {resultado.segundo.Tardo.TotalMilliseconds:0} ms.");
        foreach (var abierto in new[] { resultado.primero, resultado.segundo })
            Revisar(abierto, resultado.Caja);
        // El segundo trámite usa el mismo navegador del panel.
        Assert.Same(resultado.primero.Entorno, resultado.segundo.Entorno);
    }

    [Fact]
    public async Task Abrir_otro_mientras_el_de_antes_se_cierra_espera_o_lo_suelta_y_abre()
    {
        var antes = TramiteEnCurso.EsperaDelCierre;
        try
        {
            var resultado = await EnUnaVentanaAsync(async (ventana, vista, capa) =>
            {
                var panel = Panel(ventana, vista, capa);
                // Con su espera de siempre: el nuevo espera a que el de antes termine de cerrarse.
                await AbrirAsync(panel, capa);
                _ = panel.CerrarAsync();
                var esperando = await AbrirAsync(panel, capa);
                // Sin espera: el de antes se suelta como esté (SoltarElDeAntes) y el nuevo abre igual.
                TramiteEnCurso.EsperaDelCierre = TimeSpan.Zero;
                _ = panel.CerrarAsync();
                var soltando = await AbrirAsync(panel, capa);
                await panel.CerrarAsync();
                return (esperando, soltando, Caja: vista.WebView.CoreWebView2.Environment.UserDataFolder);
            });
            Revisar(resultado.esperando, resultado.Caja);
            Revisar(resultado.soltando, resultado.Caja);
            Assert.Contains("se soltó para abrir otro", LoQueSeAnoto());
        }
        finally
        {
            TramiteEnCurso.EsperaDelCierre = antes;
        }
    }

    /// <summary>Cuántos clientes seguidos en la prueba de la hora pico.</summary>
    private const int Clientes = 15;

    [Fact]
    public async Task En_la_hora_pico_cada_cliente_abre_su_tramite_en_cuanto_se_cierra_el_de_antes()
    {
        // El dueño (2026-12-08): un par de horas seguidas, CURP tras CURP (bajarla, imprimirla, una o dos copias, cobrar, el siguiente).
        // El siguiente /curp se pide en cuanto se cobró: el panel de antes todavía se está cerrando (borrando lo de su perfil) y el
        // nuevo espera a que termine (hasta EsperaDelCierre). Cada vuelta abre y carga, con el mismo navegador.
        var resultado = await EnUnaVentanaAsync(async (ventana, vista, capa) =>
        {
            var panel = Panel(ventana, vista, capa);
            var vueltas = new List<(Abierto Abierto, int Navegador, double MegasDelNavegador)>();
            var primero = await AbrirAsync(panel, capa);
            vueltas.Add((primero, NavegadorDe(capa), Megas(primero.Entorno)));
            for (var i = 1; i < Clientes; i++)
            {
                _ = panel.CerrarAsync();
                var abierto = await AbrirAsync(panel, capa);
                vueltas.Add((abierto, NavegadorDe(capa), Megas(abierto.Entorno)));
            }
            // Lo que tarda el cierre solo (borrar lo del perfil), esperándolo.
            var reloj = Stopwatch.StartNew();
            await panel.CerrarAsync();
            var cierre = reloj.Elapsed;
            // Sin panel un rato (entre clientes, sin prisa): ¿su navegador sigue vivo, o el siguiente lo vuelve a arrancar?
            var navegadorAntes = vueltas[^1].Navegador;
            await Task.Delay(TimeSpan.FromSeconds(5));
            var sigueVivo = Vivo(navegadorAntes);
            var despues = await AbrirAsync(panel, capa);
            var navegadorDespues = NavegadorDe(capa);
            await panel.CerrarAsync();
            return (vueltas, cierre, sigueVivo, despues, navegadorAntes, navegadorDespues, Caja: vista.WebView.CoreWebView2.Environment.UserDataFolder);
        });

        var (vueltas, cierre, sigueVivo, despues, navegadorAntes, navegadorDespues, caja) = resultado;
        for (var i = 0; i < vueltas.Count; i++)
            salida.WriteLine($"HORA PICO cliente {i + 1}: {vueltas[i].Abierto.Tardo.TotalMilliseconds:0} ms hasta la página lista; navegador {vueltas[i].Navegador}; "
                + $"memoria del navegador del panel {vueltas[i].MegasDelNavegador:0} MB");
        salida.WriteLine($"HORA PICO cierre solo (ClearBrowsingDataAsync y soltar el panel): {cierre.TotalMilliseconds:0} ms");
        salida.WriteLine($"HORA PICO 5 s sin panel: navegador {(sigueVivo ? "sigue vivo" : "terminó")}; el siguiente tardó {despues.Tardo.TotalMilliseconds:0} ms "
            + $"({(navegadorAntes == navegadorDespues ? "mismo navegador" : "navegador nuevo")})");
        foreach (var (abierto, _, _) in vueltas)
        {
            Revisar(abierto, caja);
            Assert.Same(vueltas[0].Abierto.Entorno, abierto.Entorno);
        }
        Revisar(despues, caja);
    }

    /// <summary>El proceso del navegador del panel abierto.</summary>
    private static int NavegadorDe(Canvas capa) => (int)capa.Children.OfType<WebView2>().Last().CoreWebView2.BrowserProcessId;

    private static bool Vivo(int proceso)
    {
        try
        {
            return !Process.GetProcessById(proceso).HasExited;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    /// <summary>La memoria (working set) de todos los procesos del navegador del panel.</summary>
    private static double Megas(CoreWebView2Environment? entorno)
    {
        if (entorno is null)
            return 0;
        long total = 0;
        foreach (var info in entorno.GetProcessInfos())
        {
            try
            {
                total += Process.GetProcessById(info.ProcessId).WorkingSet64;
            }
            catch (ArgumentException)
            {
            }
        }
        return total / 1024.0 / 1024.0;
    }

    [Fact]
    public async Task Si_crear_su_navegador_falla_Reintentar_crea_otro()
    {
        // Donde va la carpeta del navegador hay un archivo: crearlo falla.
        await File.WriteAllTextAsync(CarpetaDelNavegador, "no es una carpeta");
        var resultado = await EnUnaVentanaAsync(async (ventana, vista, capa) =>
        {
            var panel = Panel(ventana, vista, capa);
            Exception? primero = null;
            try
            {
                await panel.AbrirAsync(new Uri("about:blank"), new PoliticaDeNavegacion(["localhost"]), new LoQueDiceElPanel());
            }
            catch (Exception ex)
            {
                primero = ex;
            }
            File.Delete(CarpetaDelNavegador);
            // «Reintentar»: el navegador que falló no se quedó guardado; se crea otro.
            var segundo = await AbrirAsync(panel, capa);
            await panel.CerrarAsync();
            return (primero, segundo, Caja: vista.WebView.CoreWebView2.Environment.UserDataFolder);
        });
        Assert.NotNull(resultado.primero);
        Revisar(resultado.segundo, resultado.Caja);
    }

    private sealed record Abierto(Exception? AlAbrir, string? Resultado, string? Perfil, bool? Privado, string? Carpeta, CoreWebView2Environment? Entorno, TimeSpan Tardo);

    private PanelDeTramitesDeWindows Panel(Window ventana, VistaDeLaCaja vista, Canvas capa) =>
        new(ventana, capa, () => vista.WebView?.ZoomFactor ?? 1, () => vista.WebView?.Focus(), [], null, Registro, CarpetaDelNavegador);

    private RegistroDiario Registro => new(Path.Combine(_carpeta, "registros"), "caja");

    private string LoQueSeAnoto() => File.Exists(Registro.ArchivoDeHoy) ? File.ReadAllText(Registro.ArchivoDeHoy) : "";

    /// <summary>Abre un trámite en blanco y dice qué pasó: si abrir tronó, si la página cargó, y el perfil y la carpeta que tuvo el panel.</summary>
    private static async Task<Abierto> AbrirAsync(PanelDeTramitesDeWindows panel, Canvas capa)
    {
        // La política deja about:blank (PoliticaDeNavegacion.Permite): que la página no cargue o se bloquee no sería por ella.
        Assert.True(new PoliticaDeNavegacion(["localhost"]).Permite(new Uri("about:blank")));
        var atrapa = new LoQueDiceElPanel();
        var reloj = Stopwatch.StartNew();
        try
        {
            await panel.AbrirAsync(new Uri("about:blank"), new PoliticaDeNavegacion(["localhost"]), atrapa);
        }
        catch (Exception ex)
        {
            return new Abierto(ex, null, null, null, null, null, reloj.Elapsed);
        }
        await atrapa.Termino.Task;
        var tardo = reloj.Elapsed;
        var pagina = capa.Children.OfType<WebView2>().Last().CoreWebView2;
        return new Abierto(null, atrapa.Resultado, pagina.Profile.ProfileName, pagina.Profile.IsInPrivateModeEnabled, pagina.Environment.UserDataFolder,
            pagina.Environment, tardo);
    }

    /// <summary>Abrió y cargó, con el perfil «Tramites» InPrivate y en otra carpeta que la de la página de la caja.</summary>
    private void Revisar(Abierto abierto, string carpetaDeLaCaja)
    {
        // Primero: abrir el panel no truena (con el error completo, si truena). Lo de la tienda era esto.
        Assert.True(abierto.AlAbrir is null, $"El panel no abrió: {abierto.AlAbrir}");
        // Después: la página cargó.
        Assert.Equal("cargó", abierto.Resultado);
        Assert.Equal(PanelDeTramitesDeWindows.Perfil, abierto.Perfil);
        Assert.True(abierto.Privado);
        Assert.NotEqual(Path.GetFullPath(carpetaDeLaCaja), Path.GetFullPath(abierto.Carpeta!));
        Assert.Equal(Path.GetFullPath(CarpetaDelNavegador), Path.GetFullPath(abierto.Carpeta!));
    }

    /// <summary>
    /// Una ventana como la de la caja (la página de la caja y la capa del trámite encima), en el hilo de WPF de las pruebas: lo de
    /// adentro corre ahí, ya con la página de la caja lista. Lo que tarde más de <see cref="Plazo"/> falla en lugar de esperar para siempre.
    /// </summary>
    private static async Task<T> EnUnaVentanaAsync<T>(Func<Window, VistaDeLaCaja, Canvas, Task<T>> prueba)
    {
        var tarea = HiloDeWpf.Despachador.InvokeAsync(async () =>
        {
            Window? ventana = null;
            try
            {
                var vista = new VistaDeLaCaja { HostPage = Path.Combine(AppContext.BaseDirectory, "wwwroot", "index.html") };
                vista.RootComponents.Add(new RootComponent { Selector = "#app", ComponentType = typeof(PaginaVacia) });
                var servicios = new ServiceCollection();
                servicios.AddWpfBlazorWebView();
                vista.Services = servicios.BuildServiceProvider();
                var lista = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                vista.BlazorWebViewInitialized += (_, _) => lista.TrySetResult();
                var capa = new Canvas();
                var rejilla = new Grid();
                rejilla.Children.Add(vista);
                rejilla.Children.Add(capa);
                ventana = new Window
                {
                    Width = 1200, Height = 800, Left = 0, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false,
                    Content = rejilla,
                };
                ventana.Show();
                await lista.Task;
                return await prueba(ventana, vista, capa);
            }
            finally
            {
                ventana?.Close();
            }
        }).Task.Unwrap();
        if (await Task.WhenAny(tarea, Task.Delay(Plazo)) != tarea)
            Assert.Fail($"El panel no terminó en {Plazo.TotalSeconds:0} s (¿se quedó esperando a WebView2?).");
        return await tarea;
    }

    /// <summary>
    /// Un solo hilo de WPF para todas las pruebas, con su Application como la caja (App.xaml): BlazorWebView toma el despachador de
    /// Application.Current al crearse, y solo puede haber una por proceso.
    /// </summary>
    private static class HiloDeWpf
    {
        public static Dispatcher Despachador { get; } = Arrancar();

        private static Dispatcher Arrancar()
        {
            var listo = new TaskCompletionSource<Dispatcher>(TaskCreationOptions.RunContinuationsAsynchronously);
            var hilo = new Thread(() =>
            {
                var despachador = Dispatcher.CurrentDispatcher;
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(despachador));
                _ = Application.Current ?? new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                listo.SetResult(despachador);
                Dispatcher.Run();
            })
            {
                IsBackground = true,
                Name = "Ventana de la caja (pruebas)",
            };
            hilo.SetApartmentState(ApartmentState.STA);
            hilo.Start();
            return listo.Task.GetAwaiter().GetResult();
        }
    }

    /// <summary>La página de la caja, sin nada: aquí solo importa su navegador.</summary>
    private sealed class PaginaVacia : ComponentBase;

    /// <summary>Lo que el panel le dice al trámite: aquí solo si la página cargó o no, y por qué.</summary>
    private sealed class LoQueDiceElPanel : IAtrapaDocumentos
    {
        public TaskCompletionSource Termino { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public string? Resultado { get; private set; }

        public void Cargo()
        {
            Resultado ??= "cargó";
            Termino.TrySetResult();
        }

        public void NoCargo(FallaDeLaPagina falla, string? motivo = null)
        {
            Resultado ??= $"no cargó: {falla} ({motivo})";
            Termino.TrySetResult();
        }

        public void Bloqueado()
        {
            Resultado ??= "bloqueado";
            Termino.TrySetResult();
        }

        public string? DondeGuardar(string? extension, string? tipo) => null;

        public Task DescargadoAsync(string archivo) => Task.CompletedTask;

        public void NoSeDescargo()
        {
        }

        public bool Tecla(string tecla) => false;
    }
}
