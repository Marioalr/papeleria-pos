using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PapeleriaPos.Interfaz;

namespace PapeleriaPos.Caja;

/// <summary>
/// El panel de herramientas (docs/propuestas/quitar-fondo-interfaz.md, «El panel»): una ventana chica al centro, encima de todo, con lo
/// que hay copiado arriba y la lista de herramientas, cada una con su letra. La letra abre directo; flechas y Enter, también; Esc cierra.
/// Es WPF puro (sin WebView2): abre al instante. Lo que se enseña y qué tecla es de quién lo decide <see cref="HerramientasDelPanel"/>.
/// </summary>
internal sealed class PanelDeHerramientas : Window
{
    private static readonly SolidColorBrush Tinta = Pincel(0x23, 0x43, 0x9b);
    private static readonly SolidColorBrush TintaClaro = Pincel(0xe8, 0xed, 0xf9);
    private static readonly SolidColorBrush Suave = Pincel(0x55, 0x63, 0x75);
    private static readonly SolidColorBrush Linea = Pincel(0xdf, 0xe4, 0xea);
    private static readonly SolidColorBrush Renglon = Pincel(0xf4, 0xf6, 0xf9);
    private static readonly SolidColorBrush Error = Pincel(0xb3, 0x26, 0x1e);

    private readonly IReadOnlyList<HerramientaDelPanel> _lista;
    private readonly StackPanel _renglones = new() { Margin = new Thickness(8) };
    private int _elegida;
    private bool _cerrando;

    /// <summary>La que se escogió (null si se cerró con Esc o con la ×).</summary>
    public HerramientaDelPanel? Escogida { get; private set; }

    public PanelDeHerramientas(IReadOnlyList<HerramientaDelPanel> lista, int elegida, string loCopiado, byte[]? miniatura)
    {
        _lista = lista;
        _elegida = elegida;
        Title = "Herramientas";
        Width = 470;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        WindowStyle = WindowStyle.ToolWindow;
        Topmost = true;
        ShowInTaskbar = false;
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 14;
        Background = Brushes.White;

        var arriba = new DockPanel { Background = Renglon, Margin = new Thickness(0) };
        var etiqueta = new TextBlock
        {
            Text = "EN EL PORTAPAPELES",
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            Foreground = Suave,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(16, 10, 10, 10),
        };
        DockPanel.SetDock(etiqueta, Dock.Left);
        arriba.Children.Add(etiqueta);
        var mini = _mini = new Border
        {
            Width = 40,
            Height = 40,
            CornerRadius = new CornerRadius(6),
            BorderBrush = Linea,
            BorderThickness = new Thickness(1),
            Background = Brushes.White,
            ClipToBounds = true,
            Margin = new Thickness(0, 8, 10, 8),
            Child = miniatura is not null && Leer(miniatura) is { } imagen
                ? new Image { Source = imagen, Stretch = Stretch.UniformToFill }
                : new TextBlock { Text = "—", Foreground = Suave, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        };
        DockPanel.SetDock(mini, Dock.Left);
        arriba.Children.Add(mini);
        arriba.Children.Add(new TextBlock { Text = loCopiado, VerticalAlignment = VerticalAlignment.Center, FontSize = 13.5 });

        var pie = new TextBlock
        {
            Text = "↑↓ escoger · Enter abrir · la letra abre directo · Esc cerrar",
            Foreground = Suave,
            FontSize = 12.5,
            Margin = new Thickness(16, 0, 16, 12),
        };

        var todo = new StackPanel();
        todo.Children.Add(arriba);
        todo.Children.Add(new Border { Height = 1, Background = Linea });
        todo.Children.Add(_renglones);
        todo.Children.Add(pie);
        Content = todo;
        Pintar();

        PreviewKeyDown += AlTeclear;
        Loaded += (_, _) => Activate();
        // Si se va a otra ventana sin escoger, se cierra (como un menú).
        Deactivated += (_, _) => Cerrar();
        Closing += (_, _) => _cerrando = true;
    }

    private void Pintar()
    {
        _renglones.Children.Clear();
        for (var i = 0; i < _lista.Count; i++)
        {
            var h = _lista[i];
            var elegida = i == _elegida;
            var tecla = new Border
            {
                Width = 52,
                Padding = new Thickness(4, 4, 4, 5),
                Margin = new Thickness(0, 0, 12, 0),
                BorderBrush = Pincel(0xc6, 0xcf, 0xda),
                BorderThickness = new Thickness(1, 1, 1, 3),
                CornerRadius = new CornerRadius(7),
                Background = Brushes.White,
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = h.Tecla,
                    FontFamily = new FontFamily("Cascadia Mono, Consolas"),
                    FontWeight = FontWeights.Bold,
                    FontSize = h.Tecla.Length > 1 ? 12 : 16,
                    Foreground = Tinta,
                    HorizontalAlignment = HorizontalAlignment.Center,
                },
            };
            var textos = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            textos.Children.Add(new TextBlock { Text = h.Nombre, FontWeight = FontWeights.SemiBold, FontSize = 15, Foreground = h.Peligro ? Error : Brushes.Black });
            textos.Children.Add(new TextBlock { Text = h.Ayuda, FontSize = 12.5, Foreground = Suave, TextWrapping = TextWrapping.Wrap });
            var fila = new DockPanel();
            DockPanel.SetDock(tecla, Dock.Left);
            fila.Children.Add(tecla);
            fila.Children.Add(textos);
            var renglon = new Border
            {
                Padding = new Thickness(10, 8, 10, 8),
                Margin = new Thickness(0, 0, 0, 4),
                CornerRadius = new CornerRadius(9),
                BorderThickness = new Thickness(2),
                BorderBrush = elegida ? Tinta : Brushes.Transparent,
                Background = elegida ? TintaClaro : Brushes.Transparent,
                Opacity = h.Apagada ? 0.5 : 1,
                Cursor = h.Apagada ? Cursors.Arrow : Cursors.Hand,
                Child = fila,
            };
            System.Windows.Automation.AutomationProperties.SetName(renglon, $"{h.Tecla}: {h.Nombre}. {h.Ayuda}");
            var esta = h;
            renglon.MouseLeftButtonUp += (_, _) => Escoger(esta);
            _renglones.Children.Add(renglon);
        }
    }

    private void AlTeclear(object sender, KeyEventArgs e)
    {
        e.Handled = true;
        switch (e.Key)
        {
            case Key.Escape:
                Cerrar();
                return;
            case Key.Down or Key.Tab when !Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) || e.Key == Key.Down:
                _elegida = HerramientasDelPanel.Mover(_lista, _elegida, +1);
                Pintar();
                return;
            case Key.Up or Key.Tab:
                _elegida = HerramientasDelPanel.Mover(_lista, _elegida, -1);
                Pintar();
                return;
        }
        var tecla = e.Key switch
        {
            Key.Enter => "Enter",
            Key.Delete => "Delete",
            >= Key.A and <= Key.Z => e.Key.ToString(),
            _ => null,
        };
        if (tecla is not null && HerramientasDelPanel.PorTecla(_lista, tecla, _elegida) is { } h)
            Escoger(h);
    }

    private void Escoger(HerramientaDelPanel herramienta)
    {
        if (herramienta.Apagada)
            return;
        Escogida = herramienta;
        Cerrar();
    }

    private void Cerrar()
    {
        if (_cerrando)
            return;
        _cerrando = true;
        Close();
    }

    private Border? _mini;

    /// <summary>
    /// Cambia la miniatura cuando ya está abierto: la de una captura, con el recorte punteado (se calcula aparte, para no detener el panel).
    /// Más alta, para que se alcance a ver la captura entera.
    /// </summary>
    public void PonerMiniatura(byte[] jpeg)
    {
        if (_mini is null || Leer(jpeg, ancho: 120) is not { } imagen)
            return;
        _mini.Width = 44;
        _mini.Height = 92;
        _mini.Child = new Image { Source = imagen, Stretch = Stretch.Uniform };
    }

    private static BitmapImage? Leer(byte[] datos, int ancho = 80)
    {
        try
        {
            var imagen = new BitmapImage();
            imagen.BeginInit();
            imagen.CacheOption = BitmapCacheOption.OnLoad;
            imagen.DecodePixelWidth = ancho;
            imagen.StreamSource = new MemoryStream(datos);
            imagen.EndInit();
            imagen.Freeze();
            return imagen;
        }
        catch (Exception ex) when (ex is NotSupportedException or IOException or FileFormatException or ArgumentException)
        {
            return null;
        }
    }

    private static SolidColorBrush Pincel(byte r, byte g, byte b)
    {
        var pincel = new SolidColorBrush(Color.FromRgb(r, g, b));
        pincel.Freeze();
        return pincel;
    }
}
