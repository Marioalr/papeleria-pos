using System.Diagnostics;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using PapeleriaPos.Nucleo.Imagenes;
using SkiaSharp;

namespace PapeleriaPos.Impresion;

/// <summary>
/// «Quitar fondo» (docs/propuestas/quitar-fondo.md): encuentra a la persona con el modelo MODNet (retratos, Apache 2.0), en la caja y sin
/// internet. El modelo trabaja en chico (el lado corto a 512 px) y su máscara se agranda a la foto original: la persona sale con todos sus
/// píxeles. La sesión del modelo se carga la primera vez y se suelta con <see cref="Soltar"/> (la caja lo hace tras un rato sin usarla:
/// ocupa memoria y la caja 2 tiene poca).
/// </summary>
public sealed class QuitarFondo : IDisposable
{
    /// <summary>Donde lo deja la compilación (PapeleriaPos.Impresion.csproj, «BajarModeloDeFondo»).</summary>
    public static string RutaDeFabrica => Path.Combine(AppContext.BaseDirectory, "Modelos", "modnet.onnx");

    /// <summary>El lado corto con el que trabaja el modelo (el de su entrenamiento), y el múltiplo que piden sus capas.</summary>
    private const int LadoDelModelo = 512, Multiplo = 32;

    private readonly string _ruta;
    private readonly Lock _candado = new();
    private InferenceSession? _sesion;

    public QuitarFondo(string? ruta = null) => _ruta = ruta ?? RutaDeFabrica;

    public bool HayModelo => File.Exists(_ruta);

    /// <summary>Afinar la orilla con la foto (<see cref="OrillaFina"/>); se apaga solo para comparar en las pruebas.</summary>
    internal bool AfinarLaOrilla { get; set; } = true;

    /// <summary>
    /// La foto (los bytes que llegaron) con su máscara. Null si no es una imagen. Lanza <see cref="InvalidOperationException"/> si el modelo
    /// no está o no carga.
    /// </summary>
    public FotoSinFondo? Procesar(byte[] datos)
    {
        var reloj = Stopwatch.StartNew();
        var original = Leer(datos);
        if (original is null)
            return null;
        try
        {
            var alfa = Mascara(original);
            reloj.Stop();
            return new FotoSinFondo(original, alfa, reloj.Elapsed);
        }
        catch
        {
            original.Dispose();
            throw;
        }
    }

    /// <summary>La foto leída y derecha, en chico (JPEG, para el «Antes» de la pantalla), con su medida. Null si no es una imagen.</summary>
    public static (byte[] Jpeg, int AnchoPx, int AltoPx)? Ver(byte[] datos)
    {
        using var leida = Leer(datos);
        if (leida is null)
            return null;
        var (vista, _) = FotoSinFondo.Reducir(leida, null, FotoSinFondo.LadoDeLaVista);
        using (vista)
            return (FotoSinFondo.Jpeg(vista), leida.Width, leida.Height);
    }

    /// <summary>Suelta el modelo de la memoria; la siguiente foto lo vuelve a cargar.</summary>
    public void Soltar()
    {
        lock (_candado)
        {
            _sesion?.Dispose();
            _sesion = null;
        }
    }

    public void Dispose() => Soltar();

    /// <summary>Leída y derecha (con el dato de giro del celular), en RGBA sin premultiplicar. A lo más 60 megapíxeles, como en juntar.</summary>
    internal static SKBitmap? Leer(byte[] datos)
    {
        if (datos.Length == 0)
            return null;
        using var skData = SKData.CreateCopy(datos);
        using var codec = SKCodec.Create(skData);
        if (codec is null || (long)codec.Info.Width * codec.Info.Height is var pixeles && (pixeles <= 0 || pixeles > ImagenesJuntadas.PixelesMaximos))
            return null;
        using var leida = SKBitmap.Decode(codec);
        if (leida is null)
            return null;
        var origen = codec.EncodedOrigin;
        var deLado = origen is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        var (ancho, alto) = deLado ? (leida.Height, leida.Width) : (leida.Width, leida.Height);
        var derecha = new SKBitmap(new SKImageInfo(ancho, alto, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        using (var lienzo = new SKCanvas(derecha))
        {
            // Lo transparente de un PNG queda blanco: el modelo no entiende transparencias.
            lienzo.Clear(SKColors.White);
            FotoDelProducto.Enderezar(lienzo, origen, leida.Width, leida.Height);
            using var imagen = SKImage.FromBitmap(leida);
            lienzo.DrawImage(imagen, 0, 0, new SKSamplingOptions(SKFilterMode.Nearest));
        }
        return derecha;
    }

    /// <summary>El tamaño con que entra al modelo: el lado corto a 512 y los dos en múltiplos de 32 (sin agrandar las chicas).</summary>
    internal static (int Ancho, int Alto) TamanoParaElModelo(int ancho, int alto)
    {
        // Más grande no ayuda: probado el 2026-11-29 a 768 y 1024, el modelo toma pedazos de pared por persona.
        var factor = Math.Min(1.0, (double)LadoDelModelo / Math.Min(ancho, alto));
        static int Redondear(double lado) => Math.Max(Multiplo, (int)Math.Round(lado / Multiplo) * Multiplo);
        return (Redondear(ancho * factor), Redondear(alto * factor));
    }

    /// <summary>La máscara a la medida de la foto: 0 fondo, 255 persona.</summary>
    private byte[] Mascara(SKBitmap foto)
    {
        var (w, h) = TamanoParaElModelo(foto.Width, foto.Height);
        using var chica = new SKBitmap(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        using (var lienzo = new SKCanvas(chica))
        using (var imagen = SKImage.FromBitmap(foto))
            lienzo.DrawImage(imagen, new SKRect(0, 0, w, h), new SKSamplingOptions(SKCubicResampler.Mitchell));

        // (x / 255 − 0.5) / 0.5, en planos R, G y B: lo que espera MODNet.
        var entrada = new DenseTensor<float>([1, 3, h, w]);
        var pixeles = chica.GetPixelSpan();
        var plano = w * h;
        var buffer = entrada.Buffer.Span;
        for (var i = 0; i < plano; i++)
        {
            buffer[i] = pixeles[i * 4] / 127.5f - 1f;
            buffer[plano + i] = pixeles[i * 4 + 1] / 127.5f - 1f;
            buffer[2 * plano + i] = pixeles[i * 4 + 2] / 127.5f - 1f;
        }

        float[] salida;
        lock (_candado)
        {
            var sesion = Sesion();
            var nombre = sesion.InputMetadata.Keys.First();
            using var resultados = sesion.Run([NamedOnnxValue.CreateFromTensor(nombre, entrada)]);
            salida = resultados.First().AsEnumerable<float>().ToArray();
        }
        if (salida.Length != plano)
            throw new InvalidOperationException($"El modelo de fondo contestó {salida.Length} valores en vez de {plano}.");

        var chicaAlfa = new byte[plano];
        for (var i = 0; i < plano; i++)
            chicaAlfa[i] = (byte)Math.Clamp((int)Math.Round(salida[i] * 255f), 0, 255);
        SinIslas(chicaAlfa, w, h);

        // A la medida de la foto, suavizado (bilineal): la orilla sigue la de la máscara chica sin escalones.
        using var mascaraChica = new SKBitmap(new SKImageInfo(w, h, SKColorType.Gray8, SKAlphaType.Opaque));
        chicaAlfa.CopyTo(mascaraChica.GetPixelSpan());
        using var grande = new SKBitmap(new SKImageInfo(foto.Width, foto.Height, SKColorType.Gray8, SKAlphaType.Opaque));
        mascaraChica.ScalePixels(grande, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None));
        var alfa = grande.GetPixelSpan().ToArray();
        if (AfinarLaOrilla)
            OrillaFina.Afinar(foto, alfa);
        return alfa;
    }

    /// <summary>
    /// Quita las manchas sueltas que el modelo a veces toma por persona (un pedazo de pared, una hoja): se quedan las partes grandes (la
    /// persona, o varias personas) y lo que esté pegado a ellas (la orilla suave del pelo).
    /// </summary>
    internal static void SinIslas(byte[] alfa, int w, int h)
    {
        var etiqueta = new int[alfa.Length];
        var tamanos = new List<int> { 0 };
        var pila = new Stack<int>();
        for (var inicio = 0; inicio < alfa.Length; inicio++)
        {
            if (alfa[inicio] < 128 || etiqueta[inicio] != 0)
                continue;
            var id = tamanos.Count;
            var tamano = 0;
            etiqueta[inicio] = id;
            pila.Push(inicio);
            while (pila.Count > 0)
            {
                var i = pila.Pop();
                tamano++;
                int x = i % w, y = i / w;
                if (x > 0) Visitar(i - 1);
                if (x < w - 1) Visitar(i + 1);
                if (y > 0) Visitar(i - w);
                if (y < h - 1) Visitar(i + w);
            }
            tamanos.Add(tamano);

            void Visitar(int j)
            {
                if (alfa[j] >= 128 && etiqueta[j] == 0)
                {
                    etiqueta[j] = id;
                    pila.Push(j);
                }
            }
        }
        if (tamanos.Count <= 1)
            return;
        // Se queda lo que mida al menos la décima parte de lo más grande.
        var minimo = tamanos.Max() / 10;
        var queda = new byte[alfa.Length];
        for (var i = 0; i < alfa.Length; i++)
            if (etiqueta[i] != 0 && tamanos[etiqueta[i]] >= minimo)
                queda[i] = 255;
        // Lo suave alrededor de lo que se queda (hasta 4 px a esta escala), también.
        Fondo.Morfologia(queda, w, h, 4, crecer: true);
        for (var i = 0; i < alfa.Length; i++)
            if (queda[i] == 0)
                alfa[i] = 0;
    }

    private InferenceSession Sesion()
    {
        if (_sesion is not null)
            return _sesion;
        if (!File.Exists(_ruta))
            throw new InvalidOperationException($"No está el modelo de fondo ({_ruta}).");
        try
        {
            var opciones = new SessionOptions
            {
                GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL,
                // La mitad de los núcleos: la caja sigue cobrando mientras tanto.
                IntraOpNumThreads = Math.Max(1, Environment.ProcessorCount / 2),
            };
            return _sesion = new InferenceSession(_ruta, opciones);
        }
        catch (OnnxRuntimeException ex)
        {
            throw new InvalidOperationException("No se pudo cargar el modelo de fondo.", ex);
        }
    }
}

/// <summary>
/// Una foto ya procesada: la original (derecha) y la máscara de la persona. Con ellas se arma lo que se copia, con el fondo, el borde y la
/// orilla de la ventanita, las veces que se cambien, sin volver a pasar por el modelo. Para la pantalla hay una copia chica que se arma
/// rápido. Solo vive en la memoria.
/// </summary>
public sealed class FotoSinFondo : IDisposable
{
    /// <summary>El lado mayor de la vista en la pantalla.</summary>
    public const int LadoDeLaVista = 520;

    private readonly SKBitmap _original;
    private readonly byte[] _alfa;
    private readonly SKBitmap _vista;
    private readonly byte[] _alfaDeLaVista;

    internal FotoSinFondo(SKBitmap original, byte[] alfa, TimeSpan tardo)
    {
        _original = original;
        _alfa = alfa;
        Tardo = tardo;
        var cubiertos = 0L;
        foreach (var a in alfa)
            if (a >= 128)
                cubiertos++;
        Cobertura = (double)cubiertos / alfa.Length;
        (_vista, _alfaDeLaVista) = Reducir(original, alfa, LadoDeLaVista);
    }

    public int AnchoPx => _original.Width;

    public int AltoPx => _original.Height;

    public TimeSpan Tardo { get; }

    /// <summary>La parte de la foto que es persona (de 0 a 1).</summary>
    public double Cobertura { get; }

    /// <summary>Si encontró a alguien: sin persona, se enseña la foto sin cambios y no se copia.</summary>
    public bool HayPersona => Cobertura >= CoberturaMinima;

    /// <summary>Con menos de esto de la foto como persona, se dice que no hay nadie.</summary>
    public const double CoberturaMinima = 0.02;

    /// <summary>
    /// Lo que se copia: PNG con los píxeles de la original, entera o en el <paramref name="recorte"/> (lo que se salga de la foto se
    /// rellena con el fondo).
    /// </summary>
    public byte[] Png(AjustesDeQuitarFondo ajustes, Recorte? recorte = null)
    {
        using var mapa = Fondo.ComponerMapa(_original, _alfa, ajustes);
        if (recorte is not { } r)
            return Fondo.Codificar(mapa);
        var w = Math.Max(1, (int)Math.Round(r.Ancho));
        var h = Math.Max(1, (int)Math.Round(r.Alto));
        using var recortado = new SKBitmap(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        using (var lienzo = new SKCanvas(recortado))
        {
            lienzo.Clear(ajustes.ColorDeFondo is { } c ? new SKColor(c.R, c.G, c.B) : SKColors.Transparent);
            using var imagen = SKImage.FromBitmap(mapa);
            // El recorte puede no caer en píxeles enteros: se escala lo justo para que mida lo que dice.
            lienzo.DrawImage(imagen, new SKRect((float)r.X, (float)r.Y, (float)(r.X + r.Ancho), (float)(r.Y + r.Alto)), new SKRect(0, 0, w, h),
                new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None));
        }
        return Fondo.Codificar(recortado);
    }

    /// <summary>El recorte para <paramref name="medida"/>, centrado en la cara (se busca en la vista chica: es lo mismo y más rápido).</summary>
    public Recorte RecorteInicial(MedidaDeDocumento medida)
    {
        var r = RecorteDeDocumento.CentradoEnLaCara(_alfaDeLaVista, _vista.Width, _vista.Height, medida.Aspecto);
        var factor = (double)_original.Width / _vista.Width;
        return new Recorte(r.X * factor, r.Y * factor, r.Ancho * factor, r.Alto * factor);
    }

    /// <summary>Para la pantalla: PNG chico (con transparencia si se pidió; la ventanita pone los cuadritos).</summary>
    public byte[] Vista(AjustesDeQuitarFondo ajustes) => Fondo.Componer(_vista, _alfaDeLaVista, ajustes);

    /// <summary>La original, chica, para el «Antes».</summary>
    public byte[] VistaDeAntes() => Jpeg(_vista);

    internal static byte[] Jpeg(SKBitmap mapa)
    {
        using var imagen = SKImage.FromBitmap(mapa);
        using var jpeg = imagen.Encode(SKEncodedImageFormat.Jpeg, 85);
        return jpeg.ToArray();
    }

    internal static (SKBitmap, byte[]) Reducir(SKBitmap original, byte[]? alfa, int lado)
    {
        var factor = Math.Min(1.0, (double)lado / Math.Max(original.Width, original.Height));
        var w = Math.Max(1, (int)Math.Round(original.Width * factor));
        var h = Math.Max(1, (int)Math.Round(original.Height * factor));
        var vista = new SKBitmap(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        original.ScalePixels(vista, new SKSamplingOptions(SKCubicResampler.Mitchell));
        if (alfa is null)
            return (vista, []);
        using var mascara = new SKBitmap(new SKImageInfo(original.Width, original.Height, SKColorType.Gray8, SKAlphaType.Opaque));
        alfa.CopyTo(mascara.GetPixelSpan());
        using var chica = new SKBitmap(new SKImageInfo(w, h, SKColorType.Gray8, SKAlphaType.Opaque));
        mascara.ScalePixels(chica, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        return (vista, chica.GetPixelSpan().ToArray());
    }

    public void Dispose()
    {
        _original.Dispose();
        _vista.Dispose();
    }
}

/// <summary>
/// Pone a la persona sobre el fondo nuevo: el borde (crecer o comer la máscara), la orilla (suave o dura) y, en la orilla, el color de la
/// persona sin el de la pared vieja (si no, queda un halo gris o verde alrededor del pelo).
/// </summary>
internal static class Fondo
{
    public static byte[] Componer(SKBitmap foto, byte[] alfaDelModelo, AjustesDeQuitarFondo ajustes)
    {
        using var mapa = ComponerMapa(foto, alfaDelModelo, ajustes);
        return Codificar(mapa);
    }

    /// <summary>Compresión ligera: el PNG sale un poco más grande pero mucho más rápido (las fotos grandes tardaban segundos).</summary>
    public static byte[] Codificar(SKBitmap mapa)
    {
        using var pixeles = mapa.PeekPixels();
        using var png = pixeles.Encode(new SKPngEncoderOptions(SKPngEncoderFilterFlags.AllFilters, zLibLevel: 3))
            ?? throw new InvalidOperationException("No se pudo armar el PNG sin fondo.");
        return png.ToArray();
    }

    public static SKBitmap ComponerMapa(SKBitmap foto, byte[] alfaDelModelo, AjustesDeQuitarFondo ajustes)
    {
        int w = foto.Width, h = foto.Height;
        var alfa = (byte[])alfaDelModelo.Clone();

        // Borde: cada paso, unos píxeles por cada 300 del lado corto (lo mismo a la vista que en la grande).
        if (ajustes.Borde != 0)
        {
            var radio = Math.Max(1, (int)Math.Round(Math.Abs(ajustes.Borde) * Math.Min(w, h) / 300.0));
            Morfologia(alfa, w, h, radio, crecer: ajustes.Borde > 0);
        }
        if (!ajustes.OrillaSuave)
        {
            // Dura: casi de golpe, con un píxel de suavizado.
            for (var i = 0; i < alfa.Length; i++)
                alfa[i] = alfa[i] < 110 ? (byte)0 : alfa[i] > 145 ? (byte)255 : (byte)((alfa[i] - 110) * 255 / 35);
        }

        var fuente = foto.GetPixelSpan();
        var orilla = ColorDeLaOrilla(foto, alfa);
        var fondo = ajustes.ColorDeFondo;
        var salida = new SKBitmap(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        var destino = salida.GetPixelSpan();
        for (var i = 0; i < alfa.Length; i++)
        {
            int a = alfa[i], p = i * 4;
            byte cr = fuente[p], cg = fuente[p + 1], cb = fuente[p + 2];
            if (a is > 0 and < 250 && orilla.Color(i % w, i / w) is { } c)
                (cr, cg, cb) = c;
            if (fondo is { } f)
            {
                destino[p] = (byte)((cr * a + f.R * (255 - a) + 127) / 255);
                destino[p + 1] = (byte)((cg * a + f.G * (255 - a) + 127) / 255);
                destino[p + 2] = (byte)((cb * a + f.B * (255 - a) + 127) / 255);
                destino[p + 3] = 255;
            }
            else
            {
                destino[p] = a == 0 ? (byte)0 : cr;
                destino[p + 1] = a == 0 ? (byte)0 : cg;
                destino[p + 2] = a == 0 ? (byte)0 : cb;
                destino[p + 3] = (byte)a;
            }
        }
        return salida;
    }

    /// <summary>Lado mayor de la copia chica donde se busca el color de la orilla: el color cambia despacio y así no tarda.</summary>
    private const int LadoParaElColor = 640;

    /// <summary>El color de la persona en la orilla, sacado de una copia chica de la foto (ver <see cref="ColorDeLaPersona"/>).</summary>
    private sealed class Orilla(float[] r, float[] g, float[] b, float[] peso, int ancho, double factor)
    {
        public (byte, byte, byte)? Color(int x, int y)
        {
            var i = Math.Min((int)(y * factor), peso.Length / ancho - 1) * ancho + Math.Min((int)(x * factor), ancho - 1);
            if (peso[i] <= 0)
                return null;
            return ((byte)Math.Clamp(r[i] / peso[i], 0, 255), (byte)Math.Clamp(g[i] / peso[i], 0, 255), (byte)Math.Clamp(b[i] / peso[i], 0, 255));
        }
    }

    private static Orilla ColorDeLaOrilla(SKBitmap foto, byte[] alfa)
    {
        int w = foto.Width, h = foto.Height;
        var factor = Math.Min(1.0, (double)LadoParaElColor / Math.Max(w, h));
        if (factor >= 1)
        {
            var (r, g, b, p) = ColorDeLaPersona(foto.GetPixelSpan(), alfa, w, h, Math.Max(3, Math.Min(w, h) / 150));
            return new Orilla(r, g, b, p, w, 1);
        }
        int cw = Math.Max(1, (int)(w * factor)), ch = Math.Max(1, (int)(h * factor));
        factor = Math.Min((double)cw / w, (double)ch / h);
        using var chica = new SKBitmap(new SKImageInfo(cw, ch, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        foto.ScalePixels(chica, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        using var mascara = new SKBitmap(new SKImageInfo(w, h, SKColorType.Gray8, SKAlphaType.Opaque));
        alfa.CopyTo(mascara.GetPixelSpan());
        using var mascaraChica = new SKBitmap(new SKImageInfo(cw, ch, SKColorType.Gray8, SKAlphaType.Opaque));
        mascara.ScalePixels(mascaraChica, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        var (cr, cg, cb, cp) = ColorDeLaPersona(chica.GetPixelSpan(), mascaraChica.GetPixelSpan().ToArray(), cw, ch, Math.Max(3, Math.Min(cw, ch) / 150));
        return new Orilla(cr, cg, cb, cp, cw, factor);
    }

    /// <summary>Crecer (máximo de los vecinos) o comer (mínimo) en un cuadro de <paramref name="radio"/>, por renglones y luego por columnas.</summary>
    internal static void Morfologia(byte[] alfa, int w, int h, int radio, bool crecer)
    {
        var linea = new byte[Math.Max(w, h)];
        var resultado = new byte[Math.Max(w, h)];
        for (var y = 0; y < h; y++)
        {
            Array.Copy(alfa, y * w, linea, 0, w);
            Ventana(linea, resultado, w, radio, crecer);
            Array.Copy(resultado, 0, alfa, y * w, w);
        }
        for (var x = 0; x < w; x++)
        {
            for (var y = 0; y < h; y++)
                linea[y] = alfa[y * w + x];
            Ventana(linea, resultado, h, radio, crecer);
            for (var y = 0; y < h; y++)
                alfa[y * w + x] = resultado[y];
        }
    }

    /// <summary>Máximo o mínimo en una ventana de 2·radio+1 (van Herk / Gil-Werman: no depende del radio). Fuera de la foto no cuenta: al crecer es fondo y al comer es persona (los hombros que llegan a la orilla de abajo no se comen).</summary>
    private static void Ventana(byte[] entrada, byte[] salida, int n, int radio, bool crecer)
    {
        var k = 2 * radio + 1;
        var total = n + 2 * radio;
        var relleno = crecer ? (byte)0 : (byte)255;
        Span<byte> izquierda = total <= 8192 ? stackalloc byte[total] : new byte[total];
        Span<byte> derecha = total <= 8192 ? stackalloc byte[total] : new byte[total];
        byte Valor(int j) => j < radio || j >= radio + n ? relleno : entrada[j - radio];
        byte Mejor(byte a, byte b) => crecer ? Math.Max(a, b) : Math.Min(a, b);
        for (var j = 0; j < total; j++)
            izquierda[j] = j % k == 0 ? Valor(j) : Mejor(izquierda[j - 1], Valor(j));
        for (var j = total - 1; j >= 0; j--)
            derecha[j] = j % k == k - 1 || j == total - 1 ? Valor(j) : Mejor(derecha[j + 1], Valor(j));
        for (var i = 0; i < n; i++)
            salida[i] = Mejor(derecha[i], izquierda[i + k - 1]);
    }

    /// <summary>
    /// Para cada píxel de la orilla, el color de la persona cerca: promedios en cuadros de <paramref name="radio"/>, 2·radio, 4·radio…
    /// solo de lo que es claramente persona (α ≥ 250); cada píxel se queda con el cuadro más chico que alcanzó persona.
    /// </summary>
    private static (float[] R, float[] G, float[] B, float[] Peso) ColorDeLaPersona(ReadOnlySpan<byte> rgba, byte[] alfa, int w, int h, int radio)
    {
        var n = w * h;
        var r = new float[n];
        var g = new float[n];
        var b = new float[n];
        var peso = new float[n];
        // Lo que ya es persona da su propio color (la orilla de la copia chica no siempre cae donde la de la grande); lo demás, el de cerca.
        var falta = new List<int>();
        for (var i = 0; i < n; i++)
        {
            if (alfa[i] < 250)
                falta.Add(i);
            else
                (r[i], g[i], b[i], peso[i]) = (rgba[i * 4], rgba[i * 4 + 1], rgba[i * 4 + 2], 1f);
        }
        if (falta.Count == 0)
            return (r, g, b, peso);
        var cr = new float[n];
        var cg = new float[n];
        var cb = new float[n];
        var cp = new float[n];
        for (; falta.Count > 0 && radio < 2 * Math.Max(w, h); radio *= 2)
        {
            for (var i = 0; i < n; i++)
            {
                var a = alfa[i] >= 250 ? 1f : 0f;
                cr[i] = rgba[i * 4] * a;
                cg[i] = rgba[i * 4 + 1] * a;
                cb[i] = rgba[i * 4 + 2] * a;
                cp[i] = a;
            }
            foreach (var plano in new[] { cr, cg, cb, cp })
                Caja(plano, w, h, radio);
            var siguen = new List<int>();
            foreach (var i in falta)
            {
                if (cp[i] >= 0.5f)
                    (r[i], g[i], b[i], peso[i]) = (cr[i], cg[i], cb[i], cp[i]);
                else
                    siguen.Add(i);
            }
            falta = siguen;
        }
        return (r, g, b, peso);
    }

    internal static void CajaPublica(float[] plano, int w, int h, int radio) => Caja(plano, w, h, radio);

    private static void Caja(float[] plano, int w, int h, int radio)
    {
        var tmp = new float[Math.Max(w, h)];
        for (var y = 0; y < h; y++)
        {
            var fila = y * w;
            float suma = 0;
            for (var x = -radio; x <= radio; x++)
                if (x >= 0 && x < w)
                    suma += plano[fila + x];
            for (var x = 0; x < w; x++)
            {
                tmp[x] = suma;
                var sale = x - radio;
                var entra = x + radio + 1;
                if (sale >= 0)
                    suma -= plano[fila + sale];
                if (entra < w)
                    suma += plano[fila + entra];
            }
            Array.Copy(tmp, 0, plano, fila, w);
        }
        for (var x = 0; x < w; x++)
        {
            float suma = 0;
            for (var y = -radio; y <= radio; y++)
                if (y >= 0 && y < h)
                    suma += plano[y * w + x];
            for (var y = 0; y < h; y++)
            {
                tmp[y] = suma;
                var sale = y - radio;
                var entra = y + radio + 1;
                if (sale >= 0)
                    suma -= plano[sale * w + x];
                if (entra < h)
                    suma += plano[entra * w + x];
            }
            for (var y = 0; y < h; y++)
                plano[y * w + x] = tmp[y];
        }
    }
}
