using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using PapeleriaPos.Impresion;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Nucleo.Imagenes;

namespace PapeleriaPos.Caja;

/// <summary>
/// El panel de herramientas en la caja de Windows (docs/propuestas/quitar-fondo-interfaz.md; el dueño, 2026-11-28: «con un solo comando
/// abrimos el panel y elegimos la herramienta»): <c>Ctrl+Alt+H</c> en cualquier programa abre <see cref="PanelDeHerramientas"/>, y lo que se
/// escoja va a juntar imágenes o a quitar fondo. Al cerrar el panel sin abrir una ventanita (Esc, empezar a juntar), el foco regresa a
/// donde estaba (WhatsApp), para seguir copiando.
/// </summary>
internal sealed class HerramientasDeWindows : IDisposable
{
    private const int IdDelAtajo = 0x4848; // «HH»
    private const uint MOD_ALT = 0x0001, MOD_CONTROL = 0x0002, MOD_NOREPEAT = 0x4000;
    private const uint VK_H = 0x48;
    private const int WM_HOTKEY = 0x0312;

    private readonly RegistroDiario _registro;
    private readonly JuntarImagenesDeWindows _juntar;
    private readonly QuitarFondoDeWindows _fondo;
    private readonly string _archivoDeLaUltima;
    private HwndSource? _mensajes;
    private bool _atajoRegistrado;
    private PanelDeHerramientas? _panel;
    private string? _ultima;

    public HerramientasDeWindows(RegistroDiario registro, string carpetaDeLaCaja)
    {
        _registro = registro;
        _juntar = new JuntarImagenesDeWindows(registro, carpetaDeLaCaja);
        _fondo = new QuitarFondoDeWindows(registro, _juntar, carpetaDeLaCaja);
        _juntar.QuitadorDeFondo = _fondo.SinFondoAsync;
        _archivoDeLaUltima = Path.Combine(carpetaDeLaCaja, "herramientas-ultima.txt");
        try
        {
            _ultima = File.Exists(_archivoDeLaUltima) ? File.ReadAllText(_archivoDeLaUltima).Trim() : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>Registra el atajo. Si otro programa ya lo tiene, se anota y se avisa una vez con el contador.</summary>
    public void Iniciar()
    {
        _juntar.Iniciar();
        _mensajes = new HwndSource(new HwndSourceParameters("PapeleriaPos.Herramientas") { ParentWindow = new IntPtr(-3) }); // HWND_MESSAGE
        _mensajes.AddHook(AlRecibir);
        _atajoRegistrado = RegisterHotKey(_mensajes.Handle, IdDelAtajo, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, VK_H);
        if (_atajoRegistrado)
            return;
        _registro.Anotar($"Herramientas: {HerramientasDelPanel.Atajo} lo usa otro programa (error {Marshal.GetLastWin32Error()}); el panel no abre con el atajo.");
        _juntar.Avisar(ContadorDeImagenes.Color.Rojo, $"{HerramientasDelPanel.Atajo} lo usa otro programa", "El panel de herramientas no abre con el atajo",
            dura: TimeSpan.FromSeconds(10));
    }

    private IntPtr AlRecibir(IntPtr hwnd, int mensaje, IntPtr wParam, IntPtr lParam, ref bool atendido)
    {
        if (mensaje == WM_HOTKEY && wParam.ToInt32() == IdDelAtajo)
        {
            atendido = true;
            AbrirElPanel();
        }
        return IntPtr.Zero;
    }

    private void AbrirElPanel()
    {
        if (_panel is not null)
        {
            // El atajo otra vez con el panel abierto: se cierra (como un menú).
            _panel.Close();
            return;
        }
        var antes = GetForegroundWindow();
        var (copiado, imagen) = PortapapelesDeImagenes.EsNuestro ? (LoCopiado.Otro, null) : PortapapelesDeImagenes.QueHay();
        byte[]? miniatura = null;
        var (ancho, alto) = (0, 0);
        if (imagen is not null && QuitarFondo.Ver(imagen) is { } vista)
        {
            (miniatura, ancho, alto) = vista;
            if (CapturasDePantalla.PareceCaptura(ancho, alto))
                copiado = LoCopiado.Captura;
        }
        else if (imagen is not null)
            copiado = LoCopiado.Otro;
        var lista = HerramientasDelPanel.Lista(_juntar.Estado, _juntar.Juntadas, copiado, _juntar.VentanitaAbierta, _juntar.SonCapturas);
        var panel = _panel = new PanelDeHerramientas(lista, HerramientasDelPanel.ElegidaAlAbrir(lista, _ultima, copiado), HerramientasDelPanel.TextoDelPortapapeles(copiado, ancho, alto), miniatura);
        if (copiado == LoCopiado.Captura && imagen is not null)
            _ = MiniaturaDelRecorteAsync(panel, imagen);
        _panel.Closed += (_, _) =>
        {
            var escogida = _panel?.Escogida;
            _panel = null;
            Hacer(escogida, imagen, antes, copiado);
        };
        _panel.Show();
    }

    /// <summary>
    /// Una captura copiada: la miniatura del panel enseña lo que dejaría el recorte (docs/propuestas/recorte-de-capturas.md). Se calcula
    /// aparte (unas décimas de segundo) y llega cuando esté, si el panel sigue abierto.
    /// </summary>
    private async Task MiniaturaDelRecorteAsync(PanelDeHerramientas panel, byte[] imagen)
    {
        try
        {
            var jpeg = await Task.Run(() =>
                ImagenesJuntadas.Preparar(imagen) is { } juntada && ImagenesJuntadas.RecorteDeCaptura(juntada) is { } recorte
                    ? ImagenesJuntadas.Miniatura(juntada, 240, marcar: recorte.Rectangulo)
                    : null);
            if (jpeg is not null && _panel == panel)
                panel.PonerMiniatura(jpeg);
        }
        catch (InvalidOperationException ex)
        {
            _registro.Anotar($"Capturas: no se pudo enseñar el recorte en el panel ({ex.Message}).");
        }
    }

    private void Hacer(HerramientaDelPanel? herramienta, byte[]? imagen, IntPtr antes, LoCopiado copiado)
    {
        switch (herramienta?.Id)
        {
            case HerramientasDelPanel.Juntar:
                Recordar(HerramientasDelPanel.Juntar);
                _juntar.EmpezarDesdeElPanel();
                Regresar(antes);
                break;
            case HerramientasDelPanel.Capturas:
                Recordar(HerramientasDelPanel.Capturas);
                _juntar.EmpezarCapturasDesdeElPanel(copiado == LoCopiado.Captura ? imagen : null);
                Regresar(antes);
                break;
            case HerramientasDelPanel.Terminar or HerramientasDelPanel.VerJuntadas:
                _juntar.TerminarOVer();
                break;
            case HerramientasDelPanel.CancelarJunta:
                _juntar.CancelarDesdeElPanel();
                Regresar(antes);
                break;
            case HerramientasDelPanel.Fondo when imagen is not null:
                Recordar(HerramientasDelPanel.Fondo);
                _fondo.Abrir(imagen);
                break;
            default:
                Regresar(antes);
                break;
        }
    }

    private static void Regresar(IntPtr ventana)
    {
        if (ventana != IntPtr.Zero)
            SetForegroundWindow(ventana);
    }

    private void Recordar(string id)
    {
        if (_ultima == id)
            return;
        _ultima = id;
        try
        {
            File.WriteAllText(_archivoDeLaUltima, id);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    public void Dispose()
    {
        if (_mensajes is not null)
        {
            if (_atajoRegistrado)
                UnregisterHotKey(_mensajes.Handle, IdDelAtajo);
            _mensajes.RemoveHook(AlRecibir);
            _mensajes.Dispose();
        }
        _panel?.Close();
        _fondo.Dispose();
        _juntar.Dispose();
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);
}
