using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using PapeleriaPos.Impresion;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Interfaz.Componentes;
using PapeleriaPos.Nucleo.Imagenes;

namespace PapeleriaPos.Caja;

/// <summary>
/// «Quitar fondo» en la caja de Windows (docs/propuestas/quitar-fondo.md): desde el panel de herramientas (<c>Ctrl+Alt+H</c>, <c>F</c>) con
/// una imagen copiada, abre la ventanita con la foto, que se procesa aparte; al copiar deja en el portapapeles el bloque para Word (y el
/// PNG, para otros programas) y se cierra. Lo de la foto lo lleva <see cref="TrabajoDeFondo"/>; aquí va lo de Windows.
/// <para>
/// Son caras de clientes para documentos: nada se guarda en disco (salvo el documento de «Abrir en Word», en la carpeta temporal que se
/// borra al abrir la caja), lo que se copia no entra al historial del portapapeles, y en el registro solo queda el tamaño y cuánto tardó.
/// El modelo se suelta de la memoria tras unos minutos sin usarlo (la caja 2 tiene poca).
/// </para>
/// </summary>
internal sealed class QuitarFondoDeWindows : IQuitarElFondo, IDisposable
{
    private static readonly TimeSpan SoltarElModeloTras = TimeSpan.FromMinutes(3);

    private readonly RegistroDiario _registro;
    private readonly JuntarImagenesDeWindows _juntar;
    private readonly string _archivoDeAjustes;
    private readonly QuitarFondo _quitar = new();
    private readonly Dispatcher _hilo;
    private readonly DispatcherTimer _soltar;
    private VentanitaDeHerramienta? _ventanita;
    private TrabajoDeFondo? _trabajo;

    /// <param name="juntar">Para los avisos: salen en el mismo contador.</param>
    public QuitarFondoDeWindows(RegistroDiario registro, JuntarImagenesDeWindows juntar, string carpetaDeLaCaja)
    {
        _registro = registro;
        _juntar = juntar;
        _hilo = Dispatcher.CurrentDispatcher;
        _archivoDeAjustes = Path.Combine(carpetaDeLaCaja, "quitar-fondo.json");
        Ajustes = LeerAjustes();
        _soltar = new DispatcherTimer(SoltarElModeloTras, DispatcherPriority.Background, (_, _) =>
        {
            _soltar!.Stop();
            if (_ventanita is null)
                _quitar.Soltar();
        }, _hilo);
        _soltar.Stop();
    }

    // ── IQuitarElFondo (la ventanita) ──

    public TrabajoDeFondo Trabajo => _trabajo ?? throw new InvalidOperationException("No hay foto en Quitar fondo.");

    public AjustesDeQuitarFondo Ajustes { get; private set; }

    public bool HayWord => JuntarImagenesDeWindows.RutaDeWord() is not null;

    /// <summary>Desde el panel: con la imagen que había copiada.</summary>
    public void Abrir(byte[] imagen)
    {
        if (_ventanita is not null)
        {
            _ventanita.Activate();
            return;
        }
        var trabajo = TrabajoDeFondo.Empezar(_quitar, imagen);
        if (trabajo is null)
        {
            _juntar.Avisar(ContadorDeImagenes.Color.Ambar, "Eso no se pudo leer como imagen", "Cópiala otra vez en WhatsApp");
            return;
        }
        _trabajo = trabajo;
        _soltar.Stop();
        _ = AnotarAlTerminarAsync(trabajo);
        _ventanita = new VentanitaDeHerramienta("Quitar fondo", "fondo.html", typeof(QuitarElFondo), 880, 640, servicios =>
        {
            servicios.AddSingleton<IQuitarElFondo>(this);
            servicios.AddSingleton(_registro);
            servicios.AddScoped<ModuloFondo>();
        });
        _ventanita.Closed += (_, _) =>
        {
            _ventanita = null;
            _trabajo?.Dispose();
            _trabajo = null;
            _soltar.Start();
        };
        _ventanita.Show();
    }

    public Task CopiarAsync(AjustesDeQuitarFondo ajustes, Recorte? recorte) => _hilo.InvokeAsync(() =>
    {
        if (_trabajo is not { } trabajo || trabajo.Png(ajustes, recorte) is not { } png)
            return;
        Guardar(ajustes);
        var datos = new DataObject();
        datos.SetData(DataFormats.Rtf, TrabajoDeFondo.ParaWord(png, ajustes, hoja: null));
        // Para pegar en otro programa que no sea Word (Paint, WhatsApp): la imagen tal cual, con su transparencia.
        datos.SetData("PNG", new MemoryStream(png));
        CerrarVentanita();
        if (!PortapapelesDeImagenes.Poner(datos))
        {
            _juntar.Avisar(ContadorDeImagenes.Color.Rojo, "No se pudo copiar", $"Otro programa tenía el portapapeles: {HerramientasDelPanel.Atajo}, F, Enter");
            return;
        }
        _registro.Anotar($"Quitar fondo: se copió para Word una foto de {trabajo.AnchoPx}×{trabajo.AltoPx} ({ajustes.Resumen()}).");
        _juntar.Avisar(ContadorDeImagenes.Color.Verde, "Listo: pega en Word con Ctrl+V",
            ajustes.Copias > 1 ? $"Tira de {ajustes.Copias}, con líneas de corte" : ajustes.MedidaElegida?.Texto ?? "Sin fondo", dura: TimeSpan.FromSeconds(8));
    }).Task;

    public Task AbrirEnWordAsync(AjustesDeQuitarFondo ajustes, Recorte? recorte) => _hilo.InvokeAsync(() =>
    {
        if (JuntarImagenesDeWindows.RutaDeWord() is not { } word || _trabajo is not { } trabajo || trabajo.Png(ajustes, recorte) is not { } png)
            return;
        Guardar(ajustes);
        CerrarVentanita();
        try
        {
            Directory.CreateDirectory(JuntarImagenesDeWindows.CarpetaTemporal);
            var archivo = Path.Combine(JuntarImagenesDeWindows.CarpetaTemporal, $"Sin fondo {DateTime.Now:HHmmss}.rtf");
            File.WriteAllBytes(archivo, DocumentoParaWord.Bytes(TrabajoDeFondo.ParaWord(png, ajustes, new AjustesDeJuntarImagenes().Hoja)));
            Process.Start(new ProcessStartInfo(word, $"\"{archivo}\"") { UseShellExecute = false, WorkingDirectory = JuntarImagenesDeWindows.CarpetaTemporal });
            _registro.Anotar($"Quitar fondo: se abrió en Word una foto de {trabajo.AnchoPx}×{trabajo.AltoPx} ({ajustes.Resumen()}).");
            _juntar.Avisar(ContadorDeImagenes.Color.Verde, "Abriendo Word…", "Con la foto sin fondo");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            _registro.AnotarError("Quitar fondo: no se pudo abrir Word", ex);
            _juntar.Avisar(ContadorDeImagenes.Color.Rojo, "No se pudo abrir Word", "Copia con Enter y pega en Word");
        }
    }).Task;

    public void Cerrar() => _hilo.Invoke(CerrarVentanita);

    /// <summary>
    /// Para la tecla F de juntar: el PNG sin fondo de una imagen, con el último fondo y orilla que se usaron (sin medida ni borde), o por
    /// qué no se pudo.
    /// </summary>
    public async Task<(byte[]? Png, string? Problema)> SinFondoAsync(byte[] datos)
    {
        _soltar.Stop();
        var ajustes = Ajustes with { Borde = 0, Medida = null, Copias = 1 };
        try
        {
            return await Task.Run<(byte[]?, string?)>(() =>
            {
                using var foto = _quitar.Procesar(datos);
                if (foto is null)
                    return (null, "no se pudo leer como imagen.");
                if (!foto.HayPersona)
                    return (null, "no encontré a una persona.");
                _registro.Anotar($"Quitar fondo (en juntar): foto de {foto.AnchoPx}×{foto.AltoPx} lista en {foto.Tardo.TotalSeconds:0.0} s.");
                return (foto.Png(ajustes), null);
            });
        }
        catch (InvalidOperationException ex)
        {
            _registro.Anotar($"Quitar fondo (en juntar): no se pudo ({ex.Message}).");
            return (null, "no se pudo cargar la herramienta de fondo.");
        }
        finally
        {
            if (_ventanita is null)
                _soltar.Start();
        }
    }

    private void CerrarVentanita()
    {
        var ventanita = _ventanita;
        if (ventanita is not null)
            _hilo.BeginInvoke(DispatcherPriority.Background, ventanita.Close);
    }

    /// <summary>En el registro: cuánto tardó, o por qué no se pudo (sin la foto).</summary>
    private async Task AnotarAlTerminarAsync(TrabajoDeFondo trabajo)
    {
        await trabajo.Listo;
        switch (trabajo.Estado)
        {
            case EstadoDelFondo.NoSePudo:
                _registro.Anotar($"Quitar fondo: no se pudo ({trabajo.Error}).");
                break;
            case EstadoDelFondo.SinPersona:
                _registro.Anotar($"Quitar fondo: no encontró persona en una foto de {trabajo.AnchoPx}×{trabajo.AltoPx}.");
                break;
            default:
                _registro.Anotar($"Quitar fondo: foto de {trabajo.AnchoPx}×{trabajo.AltoPx} lista en {trabajo.Tardo?.TotalSeconds:0.0} s.");
                break;
        }
    }

    // ── Lo que se recuerda en esta caja ──

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };

    private AjustesDeQuitarFondo LeerAjustes()
    {
        try
        {
            if (File.Exists(_archivoDeAjustes) && JsonSerializer.Deserialize<AjustesDeQuitarFondo>(File.ReadAllText(_archivoDeAjustes), Json) is { } a)
                return a.ConBorde(a.Borde);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            _registro.Anotar($"Quitar fondo: no se pudieron leer los ajustes ({ex.GetType().Name}); se usan los de siempre.");
        }
        return new();
    }

    private void Guardar(AjustesDeQuitarFondo ajustes)
    {
        // El borde y la tira son de cada foto: se recuerdan el fondo, la orilla y las medidas.
        Ajustes = ajustes with { Borde = 0, Copias = 1 };
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_archivoDeAjustes)!);
            File.WriteAllText(_archivoDeAjustes, JsonSerializer.Serialize(Ajustes, Json));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _registro.AnotarSinRepetir("Quitar fondo: no se guardaron los ajustes", ex.GetType().Name);
        }
    }

    public void Dispose()
    {
        _soltar.Stop();
        CerrarVentanita();
        _trabajo?.Dispose();
        _quitar.Dispose();
    }
}
