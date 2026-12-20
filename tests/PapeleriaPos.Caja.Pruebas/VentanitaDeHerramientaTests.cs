using System.IO;
using System.Reflection;
using System.Windows.Threading;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace PapeleriaPos.Caja.Pruebas;

/// <summary>
/// A3-04: al cerrarse una ventanita de herramienta (juntar imágenes, quitar fondo), libera explícitamente el BlazorWebView,
/// su WebView2 y el proveedor de servicios sin depender de cuándo recoja la memoria el recolector.
/// </summary>
public sealed class VentanitaDeHerramientaTests
{
    private static string RaizDelRepositorio()
    {
        for (var carpeta = new DirectoryInfo(AppContext.BaseDirectory); carpeta is not null; carpeta = carpeta.Parent)
            if (File.Exists(Path.Combine(carpeta.FullName, "src", "PapeleriaPos.Caja", "VentanitaDeHerramienta.cs")))
                return carpeta.FullName;
        throw new InvalidOperationException("No se encontró el repositorio.");
    }

    private sealed class RecursoRastreado : IAsyncDisposable, IDisposable
    {
        public int VecesSoltado { get; private set; }

        public void Dispose() => VecesSoltado++;

        public ValueTask DisposeAsync()
        {
            VecesSoltado++;
            return ValueTask.CompletedTask;
        }
    }

    private sealed class ComponenteVacio : ComponentBase;

    [Fact]
    public async Task SoltarAsync_suelta_la_vista_los_eventos_y_los_servicios_una_sola_vez()
    {
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        RecursoRastreado? recurso = null;
        object? contenidoTrasCerrar = new();

        var hilo = new Thread(() =>
        {
            try
            {
                var recursoLocal = new RecursoRastreado();
                recurso = recursoLocal;
                var ventana = new VentanitaDeHerramienta(
                    "Herramienta",
                    "juntar.html",
                    typeof(ComponenteVacio),
                    800,
                    600,
                    servicios => servicios.AddSingleton(_ => recursoLocal));

                // ServiceProvider solo suelta singletons creados por fábrica una vez resueltos;
                // AddSingleton(instancia) no se suelta porque el dueño es quien la creó.
                var proveedor = (ServiceProvider)typeof(VentanitaDeHerramienta)
                    .GetField("_servicios", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .GetValue(ventana)!;
                Assert.Same(recursoLocal, proveedor.GetRequiredService<RecursoRastreado>());

                var alCerrar = ventana.SoltarAsync();
                alCerrar.GetAwaiter().GetResult();
                // Repetir el cierre no vuelve a soltar ni falla.
                ventana.SoltarAsync().GetAwaiter().GetResult();
                contenidoTrasCerrar = ventana.Content;
                tcs.SetResult();
            }
            catch (Exception ex)
            {
                tcs.SetException(ex);
            }
            finally
            {
                System.Windows.Threading.Dispatcher.CurrentDispatcher.InvokeShutdown();
            }
        });
        hilo.SetApartmentState(ApartmentState.STA);
        hilo.Start();

        await tcs.Task;
        Assert.Null(contenidoTrasCerrar);
        Assert.NotNull(recurso);
        Assert.Equal(1, recurso.VecesSoltado);
    }

    [Fact]
    public void OnClosed_dispara_la_limpieza_explicita_de_vista_y_webview()
    {
        var onClosed = typeof(VentanitaDeHerramienta).GetMethod(
            "OnClosed",
            BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(onClosed);
        Assert.Equal(typeof(VentanitaDeHerramienta), onClosed.DeclaringType);

        var raiz = RaizDelRepositorio();
        var codigo = File.ReadAllText(Path.Combine(raiz, "src", "PapeleriaPos.Caja", "VentanitaDeHerramienta.cs"));
        Assert.Contains("Loaded -= AlCargar", codigo);
        Assert.Contains("_vista.BlazorWebViewInitialized -= AlIniciar", codigo);
        Assert.Contains("Content = null", codigo);
        Assert.Contains("_vista.DisposeAsync()", codigo);
        Assert.Contains("webView?.Dispose()", codigo);
        Assert.Contains("_servicios.DisposeAsync()", codigo);
    }
}
