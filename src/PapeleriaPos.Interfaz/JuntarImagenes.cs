using Microsoft.JSInterop;
using PapeleriaPos.Impresion;
using PapeleriaPos.Nucleo.Imagenes;

namespace PapeleriaPos.Interfaz;

/// <summary>Una imagen juntada, como se enseña en la ventanita: su miniatura (solo para la pantalla) y sus píxeles.</summary>
/// <param name="Miniatura">Un <c>data:</c> con el JPEG chico (112 px).</param>
/// <param name="Grande">Otro de 480 px, para verla grande con Espacio.</param>
/// <param name="Recorte">En «Capturas»: lo que deja el recorte automático, en píxeles de la imagen (null si no se recorta).</param>
/// <param name="MiniaturaRecortada">La miniatura de solo lo que deja el recorte.</param>
/// <param name="Quitado">Qué quitó el recorte («barras de arriba, fondo alrededor»).</param>
public sealed record ImagenEnLaVentanita(string Miniatura, string Grande, int AnchoPx, int AltoPx, RectanguloPx? Recorte = null,
    string? MiniaturaRecortada = null, string? Quitado = null)
{
    /// <summary>Las medidas como se ve: las de lo recortado, si se deja el recorte.</summary>
    public (int AnchoPx, int AltoPx) Medidas(bool recortada) => recortada && Recorte is { } r ? (r.Ancho, r.Alto) : (AnchoPx, AltoPx);
}

/// <summary>Una imagen en el orden que se dejó en la ventanita, con su giro (0, 90, 180 o 270, a la derecha).</summary>
/// <param name="Indice">Su lugar en <see cref="IJuntarImagenes.Imagenes"/>.</param>
/// <param name="SinFondo">Con la tecla F: va sin fondo (la de <see cref="IJuntarImagenes.QuitarFondoAsync"/>).</param>
/// <param name="SinRecorte">En «Capturas», con la tecla X: va completa, sin el recorte automático.</param>
public sealed record ImagenOrdenada(int Indice, int Giro, bool SinFondo = false, bool SinRecorte = false)
{
    /// <summary>Si va con el recorte automático (en «Capturas»; la que va sin fondo va completa).</summary>
    public bool Recortada(ImagenEnLaVentanita vista) => vista.Recorte is not null && !SinRecorte && !SinFondo;
}

/// <summary>Lo que contestó «Quitar fondo» para una imagen juntada: su vista sin fondo, o por qué no se pudo.</summary>
public sealed record FondoDeUnaJuntada(ImagenEnLaVentanita? Vista, string? Problema);

/// <summary>
/// Lo que la ventanita de «Juntar imágenes para Word» (docs/propuestas/juntar-imagenes.md) le pide a la caja de Windows: lo juntado, y
/// copiarlo, abrirlo en Word, seguir juntando o cancelar. La caja cierra la ventanita en cada uno.
/// </summary>
public interface IJuntarImagenes
{
    IReadOnlyList<ImagenEnLaVentanita> Imagenes { get; }

    /// <summary>Las que se copiaron dos veces y se contaron una.</summary>
    int Repetidas { get; }

    /// <summary>
    /// La herramienta «Capturas» (docs/propuestas/recorte-de-capturas.md): la misma ventanita, con el recorte automático en cada captura y la
    /// tecla X para quitarlo o ponerlo.
    /// </summary>
    bool SonCapturas { get; }

    /// <summary>El orden de la vez pasada, si se siguió juntando: la ventanita abre igual, con las nuevas al final.</summary>
    IReadOnlyList<ImagenOrdenada>? Orden { get; }

    /// <summary>Los de la vez pasada en esta caja.</summary>
    AjustesDeJuntarImagenes Ajustes { get; }

    /// <summary>Si la PC tiene Word: sin él, «Abrir en Word» sale apagado y «Copiar» sigue sirviendo.</summary>
    bool HayWord { get; }

    Task CopiarAsync(IReadOnlyList<ImagenOrdenada> orden, AjustesDeJuntarImagenes ajustes);

    Task AbrirEnWordAsync(IReadOnlyList<ImagenOrdenada> orden, AjustesDeJuntarImagenes ajustes);

    /// <summary>
    /// La tecla F en una miniatura (docs/propuestas/quitar-fondo-interfaz.md, «Dentro de juntar»): le quita el fondo a esa imagen con el
    /// último fondo que se usó en «Quitar fondo». La caja la guarda; al copiar va sin fondo la que tenga <see cref="ImagenOrdenada.SinFondo"/>.
    /// </summary>
    Task<FondoDeUnaJuntada> QuitarFondoAsync(int indice);

    /// <summary>Cierra la ventanita y sigue juntando sobre las mismas.</summary>
    void JuntarMas(IReadOnlyList<ImagenOrdenada> orden, AjustesDeJuntarImagenes ajustes);

    /// <summary>Cierra y borra lo juntado.</summary>
    void Cancelar();

    /// <summary>
    /// Alt+M: la ventanita se minimiza tal como está (orden, giros, sin fondo, tamaño), para seguir en el POS o en otro programa; regresa con
    /// un clic en el contador o con el panel (el dueño, 2026-11-29).
    /// </summary>
    void Minimizar();

    /// <summary>Al guardar o borrar unos márgenes con nombre: se recuerdan ya, aunque luego no se copie.</summary>
    void Recordar(AjustesDeJuntarImagenes ajustes);
}

/// <summary>juntar.js: las teclas de la ventanita (sin que el navegador haga lo suyo con ellas) y poner el cursor en el número.</summary>
public sealed class ModuloJuntar(IJSRuntime js) : IAsyncDisposable
{
    private Task<IJSObjectReference>? _modulo;

    private Task<IJSObjectReference> Modulo => _modulo ??= js.InvokeAsync<IJSObjectReference>("import", "./_content/PapeleriaPos.Interfaz/juntar.js").AsTask();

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

/// <summary>Qué pasó con lo que se copió mientras se junta.</summary>
public enum LoQueSeCopio
{
    Nueva,

    /// <summary>La misma imagen ya estaba (misma huella): se cuenta una vez.</summary>
    Repetida,

    /// <summary>Un texto, un archivo que no es imagen: no cuenta ni avisa.</summary>
    NoEsImagen,
}

public enum EstadoDeLaJunta
{
    /// <summary>Nada juntado.</summary>
    Nada,

    /// <summary>Cada imagen que se copie entra.</summary>
    Juntando,

    /// <summary>Se terminó de juntar: la ventanita está abierta (o se cerró sin copiar).</summary>
    Juntadas,

    /// <summary>Ya se copiaron para Word: siguen guardadas un rato por si hay que volver a copiarlas.</summary>
    Copiadas,
}

/// <summary>
/// Lo que se junta en «Juntar imágenes para Word», sin nada de Windows (la caja de Windows pone el atajo, el portapapeles, el contador y
/// la ventanita): las imágenes tal como llegaron, sin repetir, el orden y los ajustes de la ventanita, y el bloque para Word. Nada de esto
/// se guarda en disco ni va a la caja principal; solo los ajustes.
/// </summary>
public sealed class JuntaDeImagenes
{
    /// <summary>Sin copiar nada en este tiempo, se deja de juntar sola.</summary>
    public static readonly TimeSpan SinCopiar = TimeSpan.FromMinutes(15);

    /// <summary>Lo juntado se borra este tiempo después de copiarlo (o de dejarlo sin copiar).</summary>
    public static readonly TimeSpan Guardadas = TimeSpan.FromMinutes(15);

    private readonly List<ImagenJuntada> _imagenes = [];
    private readonly List<ImagenEnLaVentanita?> _vistas = [];
    private readonly HashSet<string> _huellas = [];
    private readonly Dictionary<int, (ImagenJuntada Imagen, ImagenEnLaVentanita Vista)> _sinFondo = [];
    private readonly Dictionary<int, RecorteDeCaptura?> _recortes = [];

    /// <summary>
    /// Sube cada que se borra lo juntado. Las vistas y los recortes se calculan aparte: uno que empezó con lo de antes no se guarda en lo
    /// nuevo (cancelar y empezar otra mientras se calculaba dejaba su recorte en la primera de la nueva).
    /// </summary>
    private int _generacion;

    public JuntaDeImagenes(AjustesDeJuntarImagenes ajustes) => Ajustes = ajustes;

    public EstadoDeLaJunta Estado { get; private set; }

    public IReadOnlyList<ImagenJuntada> Imagenes => _imagenes;

    public int Repetidas { get; private set; }

    public IReadOnlyList<ImagenOrdenada>? Orden { get; private set; }

    /// <summary>«Capturas»: cada una lleva el recorte automático (se calcula con su vista, aparte).</summary>
    public bool SonCapturas { get; private set; }

    public AjustesDeJuntarImagenes Ajustes { get; private set; }

    /// <summary>La última vez que pasó algo (se copió una imagen, se cerró la ventanita): de ahí cuentan los 15 minutos.</summary>
    public DateTimeOffset UltimoMovimiento { get; private set; }

    /// <summary>Empieza de cero: lo de antes se borra. Con <paramref name="capturas"/>, es la herramienta «Capturas», con sus ajustes.</summary>
    public void Empezar(DateTimeOffset ahora, bool capturas = false, AjustesDeJuntarImagenes? ajustes = null)
    {
        Borrar();
        SonCapturas = capturas;
        if (ajustes is not null)
            Ajustes = ajustes;
        Estado = EstadoDeLaJunta.Juntando;
        UltimoMovimiento = ahora;
    }

    /// <summary>El recorte automático de una (en «Capturas»; se calcula una vez). Null si no se recorta.</summary>
    public RecorteDeCaptura? Recorte(int indice)
    {
        if (!SonCapturas)
            return null;
        int generacion;
        ImagenJuntada imagen;
        lock (_recortes)
        {
            if (_recortes.TryGetValue(indice, out var hecho))
                return hecho;
            generacion = _generacion;
            if (indice >= _imagenes.Count)
                return null;
            imagen = _imagenes[indice];
        }
        var recorte = ImagenesJuntadas.RecorteDeCaptura(imagen);
        lock (_recortes)
        {
            if (generacion != _generacion)
                return recorte;
            return _recortes.TryAdd(indice, recorte) ? recorte : _recortes[indice];
        }
    }

    /// <summary>Sigue juntando sobre las mismas (desde la ventanita, «Juntar más»).</summary>
    public void Seguir(IReadOnlyList<ImagenOrdenada> orden, AjustesDeJuntarImagenes ajustes, DateTimeOffset ahora)
    {
        (Orden, Ajustes) = (orden, ajustes);
        Estado = EstadoDeLaJunta.Juntando;
        UltimoMovimiento = ahora;
    }

    /// <summary>Solo los ajustes (los márgenes con nombre): lo juntado sigue igual.</summary>
    public void Recordar(AjustesDeJuntarImagenes ajustes) => Ajustes = ajustes;

    /// <summary>Lo que se copió: una imagen (los bytes del PNG, del JPEG o del archivo, tal cual) entra si no estaba.</summary>
    public LoQueSeCopio Agregar(byte[] datos, DateTimeOffset ahora)
    {
        if (Estado != EstadoDeLaJunta.Juntando)
            return LoQueSeCopio.NoEsImagen;
        if (ImagenesJuntadas.Preparar(datos) is not { } imagen)
            return LoQueSeCopio.NoEsImagen;
        UltimoMovimiento = ahora;
        if (!_huellas.Add(imagen.Huella))
        {
            Repetidas++;
            return LoQueSeCopio.Repetida;
        }
        _imagenes.Add(imagen);
        _vistas.Add(null);
        return LoQueSeCopio.Nueva;
    }

    /// <summary>Se termina de juntar: true si hay algo que enseñar en la ventanita; sin nada, se vuelve a no tener nada.</summary>
    public bool Terminar(DateTimeOffset ahora)
    {
        UltimoMovimiento = ahora;
        if (_imagenes.Count == 0)
        {
            Borrar();
            return false;
        }
        Estado = EstadoDeLaJunta.Juntadas;
        return true;
    }

    /// <summary>La miniatura y la vista grande de una (se hacen una vez; pueden hacerse aparte, mientras se sigue juntando).</summary>
    public ImagenEnLaVentanita Vista(int indice)
    {
        int generacion;
        lock (_vistas)
        {
            if (_vistas[indice] is { } hecha)
                return hecha;
            generacion = Volatile.Read(ref _generacion);
        }
        var imagen = _imagenes[indice];
        var recorte = Recorte(indice);
        var vista = new ImagenEnLaVentanita(
            "data:image/jpeg;base64," + Convert.ToBase64String(ImagenesJuntadas.Miniatura(imagen)),
            "data:image/jpeg;base64," + Convert.ToBase64String(ImagenesJuntadas.Miniatura(imagen, 480)),
            imagen.AnchoPx, imagen.AltoPx,
            recorte?.Rectangulo,
            recorte is null ? null : "data:image/jpeg;base64," + Convert.ToBase64String(ImagenesJuntadas.Miniatura(imagen, solo: recorte.Rectangulo)),
            recorte?.Resumen);
        lock (_vistas)
            return generacion == Volatile.Read(ref _generacion) && indice < _vistas.Count ? _vistas[indice] ??= vista : vista;
    }

    /// <summary>La imagen <paramref name="indice"/> sin fondo (el PNG que dio «Quitar fondo»): se guarda con sus vistas, para la ventanita.</summary>
    public ImagenEnLaVentanita? PonerSinFondo(int indice, byte[] png)
    {
        if (indice < 0 || indice >= _imagenes.Count || ImagenesJuntadas.Preparar(png) is not { } imagen)
            return null;
        var vista = new ImagenEnLaVentanita(
            "data:image/jpeg;base64," + Convert.ToBase64String(ImagenesJuntadas.Miniatura(imagen)),
            "data:image/jpeg;base64," + Convert.ToBase64String(ImagenesJuntadas.Miniatura(imagen, 480)),
            imagen.AnchoPx, imagen.AltoPx);
        lock (_sinFondo)
            _sinFondo[indice] = (imagen, vista);
        return vista;
    }

    /// <summary>La que va a Word: sin fondo si así se dejó y ya está hecha; si no, la que llegó.</summary>
    private ImagenJuntada Original(ImagenOrdenada o)
    {
        lock (_sinFondo)
            return o.SinFondo && _sinFondo.TryGetValue(o.Indice, out var sin) ? sin.Imagen : _imagenes[o.Indice];
    }

    /// <summary>
    /// El bloque RTF para Word en el orden de la ventanita, con sus giros y en gris si se pidió; con la hoja para «Abrir en Word». Null si el
    /// número de los ajustes no sirve. Desde aquí cuentan los 15 minutos para borrarlas.
    /// </summary>
    public string? ParaWord(IReadOnlyList<ImagenOrdenada> orden, AjustesDeJuntarImagenes ajustes, bool conHoja, DateTimeOffset ahora)
    {
        // El acomodo, con las medidas como se ven (con el giro del cajero); en «Por hoja» puede girar alguna más.
        // En «Capturas», lo que deja el recorte (la que va sin fondo o con X, completa).
        var originales = orden.Select(Original).ToList();
        var recortes = orden.Select(o => o.SinRecorte || o.SinFondo ? null : Recorte(o.Indice)?.Rectangulo).ToList();
        var comoSeVen = originales.Select((im, i) =>
        {
            var (w, h) = recortes[i] is { } r ? (r.Ancho, r.Alto) : (im.AnchoPx, im.AltoPx);
            return orden[i].Giro % 180 == 0 ? new ImagenPorAcomodar(w, h) : new ImagenPorAcomodar(h, w);
        }).ToList();
        if (ajustes.Acomodar(comoSeVen) is not { } acomodo)
            return null;
        var giros = orden.Select((o, i) => o.Giro + (acomodo.Piezas[i].Girada ? 90 : 0)).ToList();
        var finales = originales.Select((im, i) => ImagenesJuntadas.ComoVa(im, giros[i], ajustes.BlancoYNegro)).ToList();
        // El recorte se calculó en la imagen derecha: se gira con ella.
        var recortesFinales = recortes.Select((r, i) => r?.Girado(giros[i], originales[i].AnchoPx, originales[i].AltoPx)).ToList();
        (Orden, Ajustes, Estado, UltimoMovimiento) = (orden, ajustes, EstadoDeLaJunta.Copiadas, ahora);
        return DocumentoParaWord.Rtf(finales, acomodo, ajustes.Separacion, ajustes.LineasDeCorte, conHoja ? ajustes.Hoja : null,
            recortesFinales.Any(r => r is not null) ? recortesFinales : null);
    }

    /// <summary>La ventanita se cerró sin copiar ni cancelar (con la × de la ventana): lo juntado se guarda un rato, como al copiar.</summary>
    public void Dejar(DateTimeOffset ahora)
    {
        // También si se había copiado y se volvió a abrir: los 15 minutos cuentan desde que se cerró.
        if (Estado is EstadoDeLaJunta.Juntadas or EstadoDeLaJunta.Copiadas)
            UltimoMovimiento = ahora;
    }

    /// <summary>Si ya pasó su tiempo: juntando, 15 minutos sin copiar; juntadas o copiadas, 15 minutos desde la última vez.</summary>
    public bool Vencida(DateTimeOffset ahora) =>
        Estado switch
        {
            EstadoDeLaJunta.Juntando => ahora - UltimoMovimiento >= SinCopiar,
            EstadoDeLaJunta.Juntadas or EstadoDeLaJunta.Copiadas => ahora - UltimoMovimiento >= Guardadas,
            _ => false,
        };

    /// <summary>Lo juntado se borra (cancelar, vencida, cerrar la caja). Los ajustes se quedan.</summary>
    public void Borrar()
    {
        _imagenes.Clear();
        lock (_vistas)
            _vistas.Clear();
        _huellas.Clear();
        lock (_sinFondo)
            _sinFondo.Clear();
        lock (_recortes)
        {
            _recortes.Clear();
            Interlocked.Increment(ref _generacion);
        }
        (Repetidas, Orden, Estado) = (0, null, EstadoDeLaJunta.Nada);
    }

    /// <summary>Para el registro de la caja: cuántas y cómo, nada de lo que muestran.</summary>
    public static string Resumen(int cuantas, AjustesDeJuntarImagenes ajustes, bool capturas = false) =>
        $"{cuantas} {(capturas ? (cuantas == 1 ? "captura" : "capturas") : cuantas == 1 ? "imagen" : "imágenes")} · " + ajustes.Modo switch
        {
            ModoDelTamano.Ancho => $"ancho {ajustes.Ancho.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)} cm",
            ModoDelTamano.AltoYAncho => $"alto {ajustes.Alto.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)} × ancho "
                + $"{ajustes.Ancho.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)} cm",
            ModoDelTamano.EnHojas => $"en {ajustes.Hojas} {(ajustes.Hojas == 1 ? "hoja" : "hojas")}{(ajustes.HojaCompleta ? ", hoja completa" : "")}",
            ModoDelTamano.PorHoja => $"{ajustes.PorHoja} por hoja{(ajustes.Girar ? "" : ", sin girar")}",
            _ => $"alto {ajustes.Alto.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)} cm",
        };
}
