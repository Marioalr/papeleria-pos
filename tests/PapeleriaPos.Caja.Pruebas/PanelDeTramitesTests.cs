using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using ComponentBase = Microsoft.AspNetCore.Components.ComponentBase;
using Microsoft.AspNetCore.Components.WebView.Wpf;
using Microsoft.Extensions.DependencyInjection;
using PapeleriaPos.Interfaz;

namespace PapeleriaPos.Caja.Pruebas;

/// <summary>
/// El panel de los trámites de verdad (2026-12-08): «/curp» nunca abrió en la tienda («La página oficial no abrió aquí») y ninguna
/// prueba creaba el panel; las de Linux usan uno falso. Aquí se arma como en la caja (MainWindow): la página de la caja en una
/// <see cref="VistaDeLaCaja"/>, la capa encima, y el panel con el navegador de esa página, su perfil «Tramites» e InPrivate. Nunca
/// va a internet: abre una página en blanco. Sin WebView2 en la PC falla con su error; si algo se queda esperando, falla por tiempo.
/// </summary>
public sealed class PanelDeTramitesTests
{
    private static readonly TimeSpan Plazo = TimeSpan.FromSeconds(90);

    [Fact]
    public async Task El_panel_abre_con_el_navegador_de_la_caja_y_carga_su_pagina()
    {
        var carpeta = Directory.CreateTempSubdirectory("panel-tramites-").FullName;
        try
        {
            var (alAbrirElPanel, resultado) = await EnUnaVentanaAsync(async (ventana, vista, capa) =>
            {
                var registro = new RegistroDiario(carpeta, "caja");
                var panel = new PanelDeTramitesDeWindows(ventana, capa, () => vista.WebView?.CoreWebView2, () => vista.WebView?.ZoomFactor ?? 1,
                    () => vista.WebView?.Focus(), [], null, registro);
                var atrapa = new LoQueDiceElPanel();
                // La política deja about:blank (PoliticaDeNavegacion.Permite): que la página no cargue o se bloquee no sería por ella.
                Assert.True(new PoliticaDeNavegacion(["localhost"]).Permite(new Uri("about:blank")));
                // Lo de la tienda: AbrirAsync truena al crear el panel. Esto, aparte de que la página cargue.
                Exception? alAbrir = null;
                try
                {
                    await panel.AbrirAsync(new Uri("about:blank"), new PoliticaDeNavegacion(["localhost"]), atrapa);
                }
                catch (Exception ex)
                {
                    alAbrir = ex;
                }
                if (alAbrir is null)
                    await atrapa.Termino.Task;
                await panel.CerrarAsync();
                return (alAbrir, atrapa.Resultado);
            });

            // Primero: abrir el panel no truena (con el error completo, si truena).
            Assert.True(alAbrirElPanel is null, $"El panel no abrió: {alAbrirElPanel}");
            // Después: la página cargó.
            Assert.Equal("cargó", resultado);
        }
        finally
        {
            try
            {
                Directory.Delete(carpeta, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    /// <summary>
    /// Una ventana como la de la caja (la página de la caja y la capa del trámite encima), en su propio hilo de WPF: lo de adentro corre
    /// ahí, ya con la página de la caja lista. Lo que tarde más de <see cref="Plazo"/> falla en lugar de esperar para siempre.
    /// </summary>
    private static async Task<T> EnUnaVentanaAsync<T>(Func<Window, VistaDeLaCaja, Canvas, Task<T>> prueba)
    {
        var resultado = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var hilo = new Thread(() =>
        {
            var despachador = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(despachador));
            // Como la caja (App.xaml): BlazorWebView toma el despachador de Application.Current al crearse, y sin ella truena
            // (NullReferenceException en su constructor, la primera corrida del #379). Una por proceso, en este hilo.
            _ = Application.Current ?? new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            despachador.InvokeAsync(async () =>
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
                    resultado.TrySetResult(await prueba(ventana, vista, capa));
                }
                catch (Exception ex)
                {
                    resultado.TrySetException(ex);
                }
                finally
                {
                    ventana?.Close();
                    despachador.BeginInvokeShutdown(DispatcherPriority.Background);
                }
            });
            Dispatcher.Run();
        })
        {
            IsBackground = true,
            Name = "Ventana de la caja (prueba)",
        };
        hilo.SetApartmentState(ApartmentState.STA);
        hilo.Start();
        if (await Task.WhenAny(resultado.Task, Task.Delay(Plazo)) != resultado.Task)
            Assert.Fail($"El panel no terminó en {Plazo.TotalSeconds:0} s (¿se quedó esperando a WebView2?).");
        return await resultado.Task;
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
