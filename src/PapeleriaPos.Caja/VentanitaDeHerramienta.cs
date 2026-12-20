using System.Windows;
using Microsoft.AspNetCore.Components.WebView;
using Microsoft.AspNetCore.Components.WebView.Wpf;
using Microsoft.Extensions.DependencyInjection;

namespace PapeleriaPos.Caja;

/// <summary>
/// La ventanita de una herramienta del panel (juntar imágenes, quitar fondo; docs/propuestas/quitar-fondo-interfaz.md): una ventana propia,
/// encima de todo y al centro, con una página Blazor (los mismos componentes y colores de la caja). Usa la misma carpeta de WebView2 que la
/// caja, así que no arranca otro navegador. La herramienta la cierra al copiar, abrir en Word o cancelar.
/// </summary>
internal sealed class VentanitaDeHerramienta : Window
{
    private readonly BlazorWebView _vista;
    private readonly ServiceProvider _servicios;
    private int _soltada;

    /// <param name="paginaHost">La página de wwwroot de la caja (juntar.html, fondo.html).</param>
    /// <param name="servicios">Lo que la página pide (la herramienta, su módulo de JavaScript).</param>
    public VentanitaDeHerramienta(string titulo, string paginaHost, Type componente, double ancho, double alto, Action<IServiceCollection> servicios)
    {
        Title = titulo;
        Width = ancho;
        Height = alto;
        MinWidth = 640;
        MinHeight = 440;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ShowInTaskbar = true;
        Topmost = true;
        var coleccion = new ServiceCollection();
        coleccion.AddWpfBlazorWebView();
        servicios(coleccion);
        _servicios = coleccion.BuildServiceProvider();
        _vista = new BlazorWebView
        {
            HostPage = $@"wwwroot\{paginaHost}",
            Services = _servicios,
        };
        _vista.RootComponents.Add(new RootComponent { Selector = "#app", ComponentType = componente });
        _vista.BlazorWebViewInitialized += AlIniciar;
        Content = _vista;
        // Al frente aunque WhatsApp lo esté: se abre desde el panel, con el atajo, desde otro programa.
        Loaded += AlCargar;
    }

    /// <summary>De vuelta al frente (aunque estuviera minimizada), con el teclado en la página: Enter y Alt+M sirven sin dar clic.</summary>
    public void Traer()
    {
        if (WindowState == WindowState.Minimized)
            WindowState = WindowState.Normal;
        Activate();
        _vista.WebView?.Focus();
    }

    protected override void OnClosed(EventArgs e)
    {
        _ = SoltarAsync();
        base.OnClosed(e);
    }

    internal async Task SoltarAsync()
    {
        if (Interlocked.Exchange(ref _soltada, 1) != 0)
            return;
        Loaded -= AlCargar;
        _vista.BlazorWebViewInitialized -= AlIniciar;
        _vista.RootComponents.Clear();
        Content = null;
        var webView = _vista.WebView;
        try
        {
            await _vista.DisposeAsync();
        }
        finally
        {
            webView?.Dispose();
            await _servicios.DisposeAsync();
        }
    }

    private void AlCargar(object sender, RoutedEventArgs e)
    {
        Activate();
        _vista.WebView?.Focus();
    }

    private void AlIniciar(object? sender, BlazorWebViewInitializedEventArgs e)
    {
        // Sin las teclas del navegador (Ctrl+R, Ctrl+F…), como en la caja; las de la ventanita las atrapa su .js.
        e.WebView.CoreWebView2.Settings.AreBrowserAcceleratorKeysEnabled = false;
        e.WebView.Focus();
    }
}
