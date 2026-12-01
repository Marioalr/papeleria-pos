using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Extensions.DependencyInjection;
using System.Windows.Threading;
using Microsoft.Win32;
using PapeleriaPos.Impresion;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Nucleo.Imagenes;

namespace PapeleriaPos.Caja;

/// <summary>
/// «Juntar imágenes para Word» en la caja de Windows (docs/propuestas/juntar-imagenes.md): desde el panel de herramientas
/// (<c>Ctrl+Alt+H</c>, <c>J</c>; ver <see cref="HerramientasDeWindows"/>) empieza a juntar; cada imagen que se copie (en la app de WhatsApp,
/// en una página, varios archivos de una carpeta) entra sola y el contador la cuenta; el panel otra vez (<c>Ctrl+Alt+H</c>, <c>Enter</c>) o
/// un clic en el contador abre la ventanita, que copia todas para Word con su tamaño o abre un documento nuevo en Word. Lo de las imágenes
/// lo lleva <see cref="JuntaDeImagenes"/>; aquí va lo de Windows: el portapapeles, el contador y la ventanita.
/// <para>
/// Nada de lo juntado va a la base ni a la caja principal: vive en la memoria de la caja y se borra al cancelar, 15 minutos después de
/// copiarlo y al cerrar la caja. El documento de «Abrir en Word» se guarda en una carpeta temporal y se borra al abrir la caja. El
/// portapapeles que deja la caja no entra al historial de Windows. En el registro solo queda cuántas y de qué tamaño.
/// </para>
/// </summary>
internal sealed class JuntarImagenesDeWindows : IJuntarImagenes, IDisposable
{
    private const int WM_CLIPBOARDUPDATE = 0x031D;

    private readonly RegistroDiario _registro;
    private readonly string _archivoDeAjustes;
    private readonly JuntaDeImagenes _junta;
    private readonly Dispatcher _hilo;
    private readonly DispatcherTimer _reloj;
    private HwndSource? _mensajes;
    private bool _escuchandoElPortapapeles;
    private ContadorDeImagenes? _contador;
    private VentanitaDeHerramienta? _ventanita;
    private Point? _lugarDelContador;

    private readonly Dictionary<int, Task<ImagenEnLaVentanita>> _vistas = [];

    /// <summary>Cada herramienta abre como la dejaron: juntar y «Capturas» (docs/propuestas/recorte-de-capturas.md) guardan sus ajustes aparte.</summary>
    private AjustesDeJuntarImagenes _ajustesDeJuntar, _ajustesDeCapturas;

    /// <summary>Lo de fábrica de «Capturas»: son altas y angostas, 3 por hoja una al lado de la otra (por revisar con el dueño).</summary>
    internal static AjustesDeJuntarImagenes CapturasDeFabrica => new() { Modo = ModoDelTamano.PorHoja, PorHoja = 3 };

    public JuntarImagenesDeWindows(RegistroDiario registro, string carpetaDeLaCaja)
    {
        _registro = registro;
        _hilo = Dispatcher.CurrentDispatcher;
        _archivoDeAjustes = Path.Combine(carpetaDeLaCaja, "juntar-imagenes.json");
        var (ajustes, deCapturas, lugar) = LeerAjustes();
        _junta = new JuntaDeImagenes(ajustes);
        (_ajustesDeJuntar, _ajustesDeCapturas) = (ajustes, deCapturas);
        _lugarDelContador = lugar;
        _reloj = new DispatcherTimer(TimeSpan.FromSeconds(20), DispatcherPriority.Background, (_, _) => Revisar(), _hilo);
    }

    /// <summary>Donde se guardan los documentos de «Abrir en Word» hasta que la caja vuelve a abrir.</summary>
    public static string CarpetaTemporal => Path.Combine(Path.GetTempPath(), "PapeleriaPos-Juntar");

    /// <summary>Lo que se pide para terminar, en los avisos.</summary>
    private const string ParaTerminar = HerramientasDelPanel.Atajo + " para terminar";

    /// <summary>Prepara la ventana (invisible) que oye al portapapeles mientras se junta.</summary>
    public void Iniciar()
    {
        BorrarTemporales();
        _mensajes = new HwndSource(new HwndSourceParameters("PapeleriaPos.JuntarImagenes") { ParentWindow = new IntPtr(-3) }); // HWND_MESSAGE
        _mensajes.AddHook(AlRecibir);
    }

    /// <summary>Cómo va (para el panel).</summary>
    public EstadoDeLaJunta Estado
    {
        get
        {
            Revisar();
            return _junta.Estado;
        }
    }

    public int Juntadas => _junta.Imagenes.Count;

    /// <summary>La ventanita sigue abierta (minimizada o detrás): el panel solo ofrece regresar a ella.</summary>
    public bool VentanitaAbierta => _ventanita is not null;

    /// <summary>Un aviso en el contador (lo usan las otras herramientas: «Listo: pega en Word»).</summary>
    public void Avisar(ContadorDeImagenes.Color color, string titulo, string sub, byte[]? miniatura = null, TimeSpan? dura = null)
    {
        Contador().Mostrar(color, titulo, sub, miniatura, dura ?? TimeSpan.FromSeconds(6));
        // Si se estaba juntando, al terminar el aviso regresa a «Juntando…»; si no, se esconde.
        Contador().AlVencerse = () =>
        {
            if (_junta.Estado == EstadoDeLaJunta.Juntando)
                Juntando(destello: false);
            else if (_ventanita is { WindowState: WindowState.Minimized })
                Esperan();
            else
                Contador().Esconder();
        };
    }

    /// <summary>Desde el panel, «Juntar imágenes»: empieza de cero.</summary>
    public void EmpezarDesdeElPanel() => Empezar();

    /// <summary>
    /// Desde el panel, «Capturas»: empieza a juntar con el recorte automático, con la captura que estaba copiada (si había) como la primera.
    /// </summary>
    public void EmpezarCapturasDesdeElPanel(byte[]? primera)
    {
        Empezar(capturas: true);
        if (primera is null || _junta.Agregar(primera, DateTimeOffset.Now) != LoQueSeCopio.Nueva)
            return;
        PrepararVista(0);
        Juntando(destello: true);
        _ = MiniaturaAlContadorAsync(0);
    }

    /// <summary>Lo que se junta es de «Capturas» (para el panel).</summary>
    public bool SonCapturas => _junta.SonCapturas;

    /// <summary>Desde el panel (o un clic en el contador): termina de juntar, o vuelve a abrir lo de hace un rato.</summary>
    public void TerminarOVer() => Atajo();

    /// <summary>Desde el panel, «Cancelar la junta».</summary>
    public void CancelarDesdeElPanel() => Cancelar();

    // ── IJuntarImagenes (la ventanita) ──

    public IReadOnlyList<ImagenEnLaVentanita> Imagenes { get; private set; } = [];

    public int Repetidas => _junta.Repetidas;

    public IReadOnlyList<ImagenOrdenada>? Orden => _junta.Orden;

    public AjustesDeJuntarImagenes Ajustes => _junta.Ajustes;

    public bool HayWord => RutaDeWord() is not null;

    public Task CopiarAsync(IReadOnlyList<ImagenOrdenada> orden, AjustesDeJuntarImagenes ajustes) => _hilo.InvokeAsync(() =>
    {
        if (_junta.ParaWord(orden, ajustes, conHoja: false, DateTimeOffset.Now) is not { } rtf)
            return;
        GuardarAjustes();
        var datos = new DataObject();
        datos.SetData(DataFormats.Rtf, rtf);
        if (!PortapapelesDeImagenes.Poner(datos))
        {
            Contador().Mostrar(ContadorDeImagenes.Color.Rojo, "No se pudo copiar", $"Otro programa tenía el portapapeles: {HerramientasDelPanel.Atajo} y Enter",
                dura: TimeSpan.FromSeconds(8));
            Contador().AlVencerse = () => Contador().Esconder();
            CerrarVentanita();
            return;
        }
        _registro.Anotar($"Juntar imágenes: se copiaron para Word {JuntaDeImagenes.Resumen(orden.Count, ajustes, _junta.SonCapturas)}.");
        CerrarVentanita();
        Contador().Mostrar(ContadorDeImagenes.Color.Verde, $"{Cuantas(orden.Count)} {(orden.Count == 1 ? "lista" : "listas")}", "Pégalas en Word con Ctrl+V",
            dura: TimeSpan.FromSeconds(10));
        Contador().AlVencerse = () => Contador().Esconder();
    }).Task;

    public Task AbrirEnWordAsync(IReadOnlyList<ImagenOrdenada> orden, AjustesDeJuntarImagenes ajustes) => _hilo.InvokeAsync(() =>
    {
        if (RutaDeWord() is not { } word || _junta.ParaWord(orden, ajustes, conHoja: true, DateTimeOffset.Now) is not { } rtf)
            return;
        GuardarAjustes();
        CerrarVentanita();
        try
        {
            Directory.CreateDirectory(CarpetaTemporal);
            var archivo = Path.Combine(CarpetaTemporal, $"Juntar imágenes {DateTime.Now:HHmmss}.rtf");
            File.WriteAllBytes(archivo, DocumentoParaWord.Bytes(rtf));
            Process.Start(new ProcessStartInfo(word, $"\"{archivo}\"") { UseShellExecute = false, WorkingDirectory = CarpetaTemporal });
            _registro.Anotar($"Juntar imágenes: se abrieron en Word {JuntaDeImagenes.Resumen(orden.Count, ajustes, _junta.SonCapturas)}.");
            Contador().Mostrar(ContadorDeImagenes.Color.Verde, "Abriendo Word…", "Con la hoja y los márgenes puestos", dura: TimeSpan.FromSeconds(6));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            _registro.AnotarError("Juntar imágenes: no se pudo abrir Word", ex);
            Contador().Mostrar(ContadorDeImagenes.Color.Rojo, "No se pudo abrir Word", $"{HerramientasDelPanel.Atajo}, Enter, y copia con Enter", dura: TimeSpan.FromSeconds(8));
        }
        Contador().AlVencerse = () => Contador().Esconder();
    }).Task;

    /// <summary>Quien le quita el fondo a unos bytes (QuitarFondoDeWindows): el PNG sin fondo, o por qué no se pudo.</summary>
    public Func<byte[], Task<(byte[]? Png, string? Problema)>>? QuitadorDeFondo { get; set; }

    public async Task<FondoDeUnaJuntada> QuitarFondoAsync(int indice)
    {
        if (QuitadorDeFondo is not { } quitar || indice < 0 || indice >= _junta.Imagenes.Count)
            return new FondoDeUnaJuntada(null, "Quitar fondo no está disponible.");
        var (png, problema) = await quitar(_junta.Imagenes[indice].Datos);
        if (png is null)
            return new FondoDeUnaJuntada(null, problema);
        var vista = await Task.Run(() => _junta.PonerSinFondo(indice, png));
        return new FondoDeUnaJuntada(vista, vista is null ? "No se pudo leer la imagen sin fondo." : null);
    }

    public void JuntarMas(IReadOnlyList<ImagenOrdenada> orden, AjustesDeJuntarImagenes ajustes) => _hilo.Invoke(() =>
    {
        _junta.Seguir(orden, ajustes, DateTimeOffset.Now);
        CerrarVentanita();
        EmpezarAEscuchar();
        Juntando(destello: false);
    });

    public void Cancelar() => _hilo.Invoke(() =>
    {
        var cuantas = _junta.Imagenes.Count;
        Borrar();
        CerrarVentanita();
        if (cuantas > 0)
            _registro.Anotar($"Juntar imágenes: se cancelaron {Cuantas(cuantas)}.");
        Contador().Mostrar(ContadorDeImagenes.Color.Ambar, "Se borraron las imágenes juntadas", "", dura: TimeSpan.FromSeconds(3));
        Contador().AlVencerse = () => Contador().Esconder();
    });

    public void Recordar(AjustesDeJuntarImagenes ajustes) => _hilo.Invoke(() =>
    {
        _junta.Recordar(ajustes);
        GuardarAjustes();
    });

    public void Minimizar() => _hilo.BeginInvoke(DispatcherPriority.Background, () =>
    {
        if (_ventanita is { } ventanita)
            ventanita.WindowState = WindowState.Minimized;
    });

    // ── El portapapeles ──

    private IntPtr AlRecibir(IntPtr hwnd, int mensaje, IntPtr wParam, IntPtr lParam, ref bool atendido)
    {
        if (mensaje == WM_CLIPBOARDUPDATE)
        {
            atendido = true;
            // Ya fuera del aviso de Windows: el programa que copió todavía puede tener el portapapeles abierto.
            _hilo.BeginInvoke(DispatcherPriority.Background, LeerElPortapapeles);
        }
        return IntPtr.Zero;
    }

    /// <summary>Terminar desde el panel (o un clic en el contador): termina, vuelve a abrir lo de hace un rato, o empieza.</summary>
    private void Atajo()
    {
        Revisar();
        switch (_junta.Estado)
        {
            case EstadoDeLaJunta.Juntando:
                DejarDeEscuchar();
                if (_junta.Terminar(DateTimeOffset.Now))
                    AbrirVentanita();
                else
                {
                    Contador().Mostrar(ContadorDeImagenes.Color.Ambar, "No juntaste ninguna imagen", "", dura: TimeSpan.FromSeconds(3));
                    Contador().AlVencerse = () => Contador().Esconder();
                }
                break;
            case EstadoDeLaJunta.Juntadas or EstadoDeLaJunta.Copiadas when _ventanita is null:
                // La de hace un rato (se cerró la ventanita con la ×, o se quiere copiar otra vez).
                AbrirVentanita();
                break;
            case EstadoDeLaJunta.Juntadas or EstadoDeLaJunta.Copiadas:
                // Minimizada (Alt+M, el botón de la ventana): regresa como estaba, con el teclado en ella.
                _ventanita!.Traer();
                break;
            default:
                Empezar();
                break;
        }
    }

    private void Empezar(bool capturas = false)
    {
        // Por si acaso: una ventanita de lo de antes no se queda abierta con las imágenes nuevas.
        CerrarVentanita();
        Borrar();
        Apartar();
        _junta.Empezar(DateTimeOffset.Now, capturas, capturas ? _ajustesDeCapturas : _ajustesDeJuntar);
        EmpezarAEscuchar();
        Contador().SinMiniatura();
        Juntando(destello: false);
        _reloj.Start();
    }

    private void Juntando(bool destello, byte[]? miniatura = null) =>
        Contador().Mostrar(ContadorDeImagenes.Color.Azul, $"{QueSeJunta} · {_junta.Imagenes.Count}", ParaTerminar, miniatura, destello: destello);

    private string QueSeJunta => _junta.SonCapturas ? "Juntando capturas" : "Juntando imágenes";

    private void EmpezarAEscuchar()
    {
        if (_escuchandoElPortapapeles || _mensajes is null)
            return;
        _escuchandoElPortapapeles = AddClipboardFormatListener(_mensajes.Handle);
        if (!_escuchandoElPortapapeles)
            _registro.Anotar($"Juntar imágenes: no se pudo escuchar el portapapeles (error {Marshal.GetLastWin32Error()}).");
    }

    private void DejarDeEscuchar()
    {
        if (_escuchandoElPortapapeles && _mensajes is not null)
            RemoveClipboardFormatListener(_mensajes.Handle);
        _escuchandoElPortapapeles = false;
    }

    /// <summary>Lo que se acaba de copiar (<see cref="PortapapelesDeImagenes.LoQueHay"/>), salvo lo que puso la caja misma.</summary>
    private void LeerElPortapapeles()
    {
        if (_junta.Estado != EstadoDeLaJunta.Juntando || PortapapelesDeImagenes.EsNuestro)
            return;
        var leidas = PortapapelesDeImagenes.Leer();
        if (leidas is null)
        {
            Contador().Mostrar(ContadorDeImagenes.Color.Rojo, "No alcancé a leer esa", "Cópiala otra vez", dura: TimeSpan.FromSeconds(3));
            Contador().AlVencerse = () => Juntando(destello: false);
            return;
        }
        var antes = _junta.Imagenes.Count;
        var repetidas = 0;
        foreach (var datos in leidas)
            if (_junta.Agregar(datos, DateTimeOffset.Now) == LoQueSeCopio.Repetida)
                repetidas++;
        var nuevas = _junta.Imagenes.Count - antes;
        for (var i = antes; i < _junta.Imagenes.Count; i++)
            PrepararVista(i);
        if (nuevas == 0 && repetidas > 0)
        {
            Contador().Mostrar(ContadorDeImagenes.Color.Ambar, $"Esa ya estaba · siguen {_junta.Imagenes.Count}", ParaTerminar,
                dura: TimeSpan.FromSeconds(2));
            Contador().AlVencerse = () => Juntando(destello: false);
        }
        else if (nuevas > 0)
        {
            var ultima = _junta.Imagenes.Count - 1;
            Juntando(destello: true);
            if (leidas.Count > 1)
                Contador().Mostrar(ContadorDeImagenes.Color.Azul, $"+{nuevas} de la carpeta · {_junta.Imagenes.Count}", ParaTerminar, destello: true);
            _ = MiniaturaAlContadorAsync(ultima);
        }
    }

    // ── La ventanita ──

    private void AbrirVentanita()
    {
        Contador().Esconder();
        var cuantas = _junta.Imagenes.Count;
        for (var i = 0; i < cuantas; i++)
            PrepararVista(i);
        // Las miniaturas se hicieron mientras se juntaba; las que falten se esperan aquí (unos instantes con muchas).
        Imagenes = Task.WhenAll(Enumerable.Range(0, cuantas).Select(i => _vistas[i])).GetAwaiter().GetResult();
        _ventanita = new VentanitaDeHerramienta(_junta.SonCapturas ? "Capturas" : "Juntar imágenes", "juntar.html", typeof(Interfaz.Componentes.JuntarImagenes), 840, 600, servicios =>
        {
            servicios.AddSingleton<IJuntarImagenes>(this);
            servicios.AddSingleton(_registro);
            servicios.AddScoped<ModuloJuntar>();
        });
        var esta = _ventanita;
        // Minimizada sigue viva con todo lo que se movió en ella; el contador queda a la vista para regresar con un clic.
        esta.StateChanged += (_, _) =>
        {
            if (_ventanita != esta)
                return;
            if (esta.WindowState == WindowState.Minimized)
                Esperan();
            else
                Contador().Esconder();
        };
        esta.Closed += (_, _) =>
        {
            if (_ventanita == esta)
                _ventanita = null;
            // Cerrada desde la barra de tareas estando minimizada: el contador ya no tiene a dónde regresar.
            if (esta.WindowState == WindowState.Minimized)
                Contador().Esconder();
            _junta.Dejar(DateTimeOffset.Now);
        };
        esta.Show();
    }

    /// <summary>Con la ventanita minimizada: el contador dice cuántas esperan y cómo regresar.</summary>
    private void Esperan()
    {
        var n = _junta.Imagenes.Count;
        Contador().Mostrar(ContadorDeImagenes.Color.Azul, $"{Cuantas(n)} {(n == 1 ? "espera" : "esperan")} en {(_junta.SonCapturas ? "Capturas" : "Juntar")}",
            $"Clic aquí o {HerramientasDelPanel.Atajo} y V para volver");
        Contador().AlVencerse = null;
    }

    /// <summary>
    /// Se cierra un momento después: lo pide la propia ventanita desde un botón o una tecla, y su página termina de contestar antes de
    /// irse.
    /// </summary>
    private void CerrarVentanita()
    {
        var ventanita = _ventanita;
        _ventanita = null;
        if (ventanita is not null)
            _hilo.BeginInvoke(DispatcherPriority.Background, ventanita.Close);
    }

    private void PrepararVista(int indice)
    {
        if (!_vistas.ContainsKey(indice))
            _vistas[indice] = Task.Run(() => _junta.Vista(indice));
    }

    private async Task MiniaturaAlContadorAsync(int indice)
    {
        try
        {
            var vista = await _vistas[indice];
            // En «Capturas», ya recortada: así se ve de reojo si va bien.
            var miniatura = vista.MiniaturaRecortada ?? vista.Miniatura;
            var jpeg = Convert.FromBase64String(miniatura[(miniatura.IndexOf(',') + 1)..]);
            await _hilo.InvokeAsync(() =>
            {
                if (_junta.Estado == EstadoDeLaJunta.Juntando && _junta.Imagenes.Count - 1 == indice)
                    Contador().Mostrar(ContadorDeImagenes.Color.Azul, $"{QueSeJunta} · {_junta.Imagenes.Count}", ParaTerminar, jpeg);
            });
        }
        catch (Exception ex) when (ex is InvalidOperationException or FormatException or ArgumentOutOfRangeException)
        {
        }
    }

    // ── Los 15 minutos ──

    private void Revisar()
    {
        var ahora = DateTimeOffset.Now;
        if (!_junta.Vencida(ahora))
            return;
        if (_junta.Estado == EstadoDeLaJunta.Juntando)
        {
            // Se olvidó que estaba juntando: deja de escuchar, y lo juntado se queda para verlo con el atajo.
            DejarDeEscuchar();
            if (!_junta.Terminar(ahora))
            {
                Borrar();
                Contador().Esconder();
                return;
            }
            var n = _junta.Imagenes.Count;
            Contador().Mostrar(ContadorDeImagenes.Color.Ambar, "Se detuvo: 15 min sin copiar", $"{HerramientasDelPanel.Atajo} para ver {(n == 1 ? "la imagen" : $"las {n}")}");
            return;
        }
        if (_ventanita is not null)
            return;
        var cuantas = _junta.Imagenes.Count;
        Borrar();
        Contador().Esconder();
        _registro.Anotar($"Juntar imágenes: se borraron {Cuantas(cuantas)} (pasaron 15 minutos).");
    }

    private void Borrar()
    {
        DejarDeEscuchar();
        _junta.Borrar();
        _vistas.Clear();
        Imagenes = [];
        // Si lo último en el portapapeles es el bloque para Word, también se quita.
        PortapapelesDeImagenes.QuitarLoNuestro();
        if (_junta.Estado == EstadoDeLaJunta.Nada)
            _reloj.Stop();
    }

    private ContadorDeImagenes Contador() => _contador ??= new ContadorDeImagenes(Atajo, lugar =>
    {
        _lugarDelContador = lugar;
        GuardarAjustes();
    }, _lugarDelContador);

    private string Cuantas(int n) => _junta.SonCapturas ? (n == 1 ? "1 captura" : $"{n} capturas") : n == 1 ? "1 imagen" : $"{n} imágenes";

    // ── Word ──

    /// <summary>Word, si está: Windows lo registra en «App Paths». Sin él, «Abrir en Word» sale apagado.</summary>
    internal static string? RutaDeWord()
    {
        foreach (var raiz in new[] { Registry.LocalMachine, Registry.CurrentUser })
        {
            try
            {
                using var llave = raiz.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\Winword.exe");
                if (llave?.GetValue(null) is string ruta && File.Exists(ruta.Trim('"')))
                    return ruta.Trim('"');
            }
            catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
            {
            }
        }
        return null;
    }

    internal static void BorrarTemporales()
    {
        try
        {
            if (Directory.Exists(CarpetaTemporal))
                Directory.Delete(CarpetaTemporal, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Word todavía tiene abierto uno: se borra la próxima vez.
        }
    }

    // ── Lo que se recuerda en esta caja ──

    private sealed record Guardado(AjustesDeJuntarImagenes? Ajustes, double? ContadorX, double? ContadorY, AjustesDeJuntarImagenes? AjustesDeCapturas = null);

    /// <summary>Los ajustes de lo que se está juntando, a su lugar (juntar o «Capturas»).</summary>
    /// <remarks>Los márgenes con nombre son de la caja, no de cada herramienta: los que se guardan en una salen en la otra.</remarks>
    private void Apartar()
    {
        if (_junta.SonCapturas)
            (_ajustesDeCapturas, _ajustesDeJuntar) = (_junta.Ajustes, _ajustesDeJuntar with { MargenesGuardados = _junta.Ajustes.MargenesGuardados });
        else
            (_ajustesDeJuntar, _ajustesDeCapturas) = (_junta.Ajustes, _ajustesDeCapturas with { MargenesGuardados = _junta.Ajustes.MargenesGuardados });
    }

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private (AjustesDeJuntarImagenes, AjustesDeJuntarImagenes, Point?) LeerAjustes()
    {
        try
        {
            if (File.Exists(_archivoDeAjustes) && JsonSerializer.Deserialize<Guardado>(File.ReadAllText(_archivoDeAjustes), Json) is { } g)
                return (g.Ajustes ?? new(), g.AjustesDeCapturas ?? CapturasDeFabrica, g.ContadorX is { } x && g.ContadorY is { } y ? new Point(x, y) : null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            _registro.Anotar($"Juntar imágenes: no se pudieron leer los ajustes ({ex.GetType().Name}); se usan los de siempre.");
        }
        return (new(), CapturasDeFabrica, null);
    }

    private void GuardarAjustes()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_archivoDeAjustes)!);
            Apartar();
            File.WriteAllText(_archivoDeAjustes, JsonSerializer.Serialize(new Guardado(_ajustesDeJuntar, _lugarDelContador?.X, _lugarDelContador?.Y, _ajustesDeCapturas), Json));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _registro.AnotarSinRepetir("Juntar imágenes: no se guardaron los ajustes", ex.GetType().Name);
        }
    }

    public void Dispose()
    {
        _reloj.Stop();
        if (_mensajes is not null)
        {
            DejarDeEscuchar();
            _mensajes.RemoveHook(AlRecibir);
            _mensajes.Dispose();
        }
        Borrar();
        CerrarVentanita();
        _contador?.Close();
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool AddClipboardFormatListener(IntPtr hwnd);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RemoveClipboardFormatListener(IntPtr hwnd);

}
