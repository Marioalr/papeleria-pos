using Microsoft.JSInterop;
using PapeleriaPos.Impresion;
using PapeleriaPos.Nucleo.Imagenes;

namespace PapeleriaPos.Interfaz;

public enum EstadoDelFondo
{
    /// <summary>El modelo está buscando a la persona (uno o dos segundos).</summary>
    Trabajando,

    Listo,

    /// <summary>No encontró a nadie: se enseña la foto sin cambios y no se copia.</summary>
    SinPersona,

    /// <summary>El modelo no está o no cargó.</summary>
    NoSePudo,
}

/// <summary>
/// Lo que la ventanita de «Quitar fondo» (docs/propuestas/quitar-fondo-interfaz.md) le pide a la caja de Windows: la foto, cómo va con
/// cada ajuste, y copiarla, abrirla en Word o cerrar. La caja cierra la ventanita en cada uno.
/// </summary>
public interface IQuitarElFondo
{
    /// <summary>El trabajo de esta foto (la foto, el «Antes», el estado y las vistas).</summary>
    TrabajoDeFondo Trabajo { get; }

    /// <summary>Los de la vez pasada en esta caja.</summary>
    AjustesDeQuitarFondo Ajustes { get; }

    bool HayWord { get; }

    /// <param name="recorte">Con una medida: el recorte en píxeles de la foto.</param>
    Task CopiarAsync(AjustesDeQuitarFondo ajustes, Recorte? recorte);

    Task AbrirEnWordAsync(AjustesDeQuitarFondo ajustes, Recorte? recorte);

    void Cerrar();
}

/// <summary>
/// Una foto en «Quitar fondo», sin nada de Windows: se lee y se enseña de inmediato (el «Antes»), el modelo trabaja aparte, y luego se arma
/// lo que se ve y lo que se copia con cada ajuste. Solo vive en la memoria: nada va a disco, a la base ni a la caja principal.
/// </summary>
public sealed class TrabajoDeFondo : IDisposable
{
    /// <summary>El alto con que se pega en Word «la foto entera» (las medidas para documentos vienen en la entrega 2).</summary>
    public const double AltoEnWord = 9;

    private readonly Task<FotoSinFondo?> _procesando;
    private FotoSinFondo? _foto;
    private bool _soltada;

    private TrabajoDeFondo(string antes, int anchoPx, int altoPx, Task<FotoSinFondo?> procesando)
    {
        Antes = antes;
        AnchoPx = anchoPx;
        AltoPx = altoPx;
        _procesando = procesando;
        Listo = Esperar();
    }

    /// <summary>Lee la foto y pone al modelo a trabajar. Null si no es una imagen.</summary>
    public static TrabajoDeFondo? Empezar(QuitarFondo quitar, byte[] datos)
    {
        if (QuitarFondo.Ver(datos) is not { } vista)
            return null;
        var antes = $"data:image/jpeg;base64,{Convert.ToBase64String(vista.Jpeg)}";
        return new TrabajoDeFondo(antes, vista.AnchoPx, vista.AltoPx, Task.Run(() => quitar.Procesar(datos)));
    }

    /// <summary>Para las pruebas de la ventanita: con la foto que dé <paramref name="procesando"/> (que puede no terminar nunca).</summary>
    internal static TrabajoDeFondo DePrueba(Task<FotoSinFondo?> procesando, int anchoPx, int altoPx) =>
        new("data:image/jpeg;base64,", anchoPx, altoPx, procesando);

    /// <summary>Un <c>data:</c> JPEG chico de la original, para la pantalla.</summary>
    public string Antes { get; }

    public int AnchoPx { get; }

    public int AltoPx { get; }

    public EstadoDelFondo Estado => !Listo.IsCompleted ? EstadoDelFondo.Trabajando
        : _foto is null ? EstadoDelFondo.NoSePudo
        : _foto.HayPersona ? EstadoDelFondo.Listo : EstadoDelFondo.SinPersona;

    /// <summary>Por qué no se pudo (para el registro); null si se pudo.</summary>
    public string? Error { get; private set; }

    public TimeSpan? Tardo => _foto?.Tardo;

    /// <summary>Termina cuando el modelo contestó (bien o mal).</summary>
    public Task Listo { get; }

    private async Task Esperar()
    {
        try
        {
            _foto = await _procesando.ConfigureAwait(false);
            if (_soltada)
                _foto?.Dispose();
        }
        catch (InvalidOperationException ex)
        {
            Error = ex.InnerException is { } interna ? $"{ex.Message} ({interna.Message})" : ex.Message;
        }
    }

    /// <summary>Cómo queda, para la pantalla: un <c>data:</c> PNG chico. Null si todavía no está o no hay persona.</summary>
    public string? Vista(AjustesDeQuitarFondo ajustes) =>
        Estado == EstadoDelFondo.Listo && _foto is { } f ? $"data:image/png;base64,{Convert.ToBase64String(f.Vista(ajustes))}" : null;

    /// <summary>Lo que se copia: el PNG entero o en el recorte, con los píxeles de la original. Null si no está listo.</summary>
    public byte[]? Png(AjustesDeQuitarFondo ajustes, Recorte? recorte = null) =>
        Estado == EstadoDelFondo.Listo && _foto is { } f ? f.Png(ajustes, recorte) : null;

    /// <summary>El recorte para una medida, centrado en la cara. Null si no está listo.</summary>
    public Recorte? RecorteInicial(MedidaDeDocumento medida) => Estado == EstadoDelFondo.Listo && _foto is { } f ? f.RecorteInicial(medida) : null;

    /// <summary>
    /// La separación entre las fotos de la tira, en cm: ninguna, pegadas una al lado de la otra con su línea de corte (así caben 6 infantiles
    /// en un renglón de carta con los márgenes de Word).
    /// </summary>
    public const double SeparacionDeCopias = 0;

    /// <summary>
    /// El bloque para Word: la foto a la medida elegida (o a <see cref="AltoEnWord"/> cm de alto la foto entera), tantas veces como
    /// copias, acomodadas en renglones; con medida o con varias copias, con líneas de corte. Con la hoja, para «Abrir en Word».
    /// </summary>
    public static string ParaWord(byte[] png, AjustesDeQuitarFondo ajustes, Hoja? hoja)
    {
        var imagen = ImagenesJuntadas.Preparar(png) ?? throw new InvalidOperationException("La foto sin fondo no se pudo leer.");
        var copias = Math.Clamp(ajustes.Copias, 1, AjustesDeQuitarFondo.CopiasMaximas);
        var medida = ajustes.MedidaElegida;
        var separacion = SeparacionDeCopias;
        var hojaDelAcomodo = hoja ?? new AjustesDeJuntarImagenes().Hoja;
        var acomodo = AcomodoDeImagenes.Acomodar(Enumerable.Repeat(imagen.ParaAcomodar(0), copias).ToList(), hojaDelAcomodo, ModoDelTamano.Alto,
                medida?.Alto ?? AltoEnWord, separacion)
            ?? throw new InvalidOperationException("La foto no se pudo acomodar en la hoja.");
        return DocumentoParaWord.Rtf(Enumerable.Repeat(imagen, copias).ToList(), acomodo, separacion, lineasDeCorte: medida is not null || copias > 1, hoja);
    }

    /// <summary>Cómo queda la tira en una hoja carta con esa medida (para el aviso): cuántas por renglón, cuántos renglones y hojas.</summary>
    public static (int PorRenglon, int Renglones, int Hojas) Acomodo(int anchoPx, int altoPx, AjustesDeQuitarFondo ajustes)
    {
        var copias = Math.Clamp(ajustes.Copias, 1, AjustesDeQuitarFondo.CopiasMaximas);
        var pieza = new ImagenPorAcomodar(anchoPx, altoPx);
        var acomodo = AcomodoDeImagenes.Acomodar(Enumerable.Repeat(pieza, copias).ToList(), new AjustesDeJuntarImagenes().Hoja, ModoDelTamano.Alto,
            ajustes.MedidaElegida?.Alto ?? AltoEnWord, SeparacionDeCopias);
        if (acomodo is null)
            return (0, 0, 0);
        var renglones = acomodo.Renglones();
        return (renglones.FirstOrDefault()?.Count ?? 0, renglones.Count, acomodo.Hojas);
    }

    public void Dispose()
    {
        _soltada = true;
        _foto?.Dispose();
    }
}

/// <summary>fondo.js: las teclas de la ventanita de «Quitar fondo», sin que el navegador haga lo suyo con ellas.</summary>
public sealed class ModuloFondo(IJSRuntime js) : IAsyncDisposable
{
    private Task<IJSObjectReference>? _modulo;

    private Task<IJSObjectReference> Modulo => _modulo ??= js.InvokeAsync<IJSObjectReference>("import", "./_content/PapeleriaPos.Interfaz/fondo.js").AsTask();

    public async Task PrepararAsync<T>(DotNetObjectReference<T> ventanita) where T : class =>
        await (await Modulo).InvokeVoidAsync("preparar", ventanita);

    public async Task EnfocarAsync(string selector) => await (await Modulo).InvokeVoidAsync("enfocar", selector);

    public async ValueTask DisposeAsync()
    {
        if (_modulo is null)
            return;
        try
        {
            await (await _modulo).DisposeAsync();
        }
        catch (JSDisconnectedException)
        {
        }
    }
}
