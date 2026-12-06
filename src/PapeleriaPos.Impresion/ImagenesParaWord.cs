using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using PapeleriaPos.Nucleo.Imagenes;
using SkiaSharp;

namespace PapeleriaPos.Impresion;

public enum FormatoDeImagen
{
    Png,
    Jpeg,
}

/// <summary>
/// Una imagen de «Juntar imágenes para Word» (docs/propuestas/juntar-imagenes.md), tal como llegó: <see cref="Datos"/> son los bytes del
/// PNG o del JPEG que se copió, sin achicar ni volver a comprimir (el dueño, 2026-11-28: WhatsApp ya las comprime, casi ninguna es foto,
/// y si se corrige algo en Word una achicada se ve mal). Solo se vuelve a escribir, en PNG y sin perder nada, la que hay que enderezar,
/// girar o pasar a gris, o la que llegó en otro formato que Word no lee en RTF (WebP, GIF, BMP).
/// </summary>
/// <param name="Huella">SHA-256 de lo que llegó: la misma imagen copiada dos veces se cuenta una vez.</param>
public sealed record ImagenJuntada(byte[] Datos, FormatoDeImagen Formato, int AnchoPx, int AltoPx, string Huella)
{
    public ImagenPorAcomodar ParaAcomodar(int giro) => giro % 180 == 0 ? new(AnchoPx, AltoPx) : new(AltoPx, AnchoPx);

    /// <summary>
    /// Si llegó en JPEG aunque <see cref="Datos"/> ya sea PNG (un JPEG con giro en su EXIF se vuelve a dibujar derecho, en PNG). Al mejorarla
    /// sale otra vez en JPEG (docs/propuestas/mejorar-documentos.md, §4; corrección R2 de la revisión).
    /// </summary>
    public bool LlegoEnJpeg { get; init; }
}

/// <summary>Leer, preparar y enseñar las imágenes que se juntan.</summary>
public static class ImagenesJuntadas
{
    /// <summary>Lo más grande que se acepta: una captura de 4K es de 8 megapíxeles; una foto de celular sin comprimir, de 12 a 50.</summary>
    public const long PixelesMaximos = 60_000_000;

    /// <summary>
    /// Lo que llegó del portapapeles o de un archivo. PNG y JPEG derechos van tal cual; lo demás se vuelve PNG (sin perder). Null si no es
    /// una imagen que se pueda leer.
    /// </summary>
    public static ImagenJuntada? Preparar(byte[] datos)
    {
        if (datos.Length == 0)
            return null;
        var huella = Convert.ToHexString(SHA256.HashData(datos));
        using var skData = SKData.CreateCopy(datos);
        using var codec = SKCodec.Create(skData);
        if (codec is null || (long)codec.Info.Width * codec.Info.Height is var pixeles && (pixeles <= 0 || pixeles > PixelesMaximos))
            return null;
        var formato = codec.EncodedFormat switch
        {
            SKEncodedImageFormat.Png => FormatoDeImagen.Png,
            SKEncodedImageFormat.Jpeg => FormatoDeImagen.Jpeg,
            _ => (FormatoDeImagen?)null,
        };
        if (formato is { } f && codec.EncodedOrigin is SKEncodedOrigin.TopLeft or SKEncodedOrigin.Default)
            return new ImagenJuntada(datos, f, codec.Info.Width, codec.Info.Height, huella);
        using var leida = SKBitmap.Decode(codec);
        if (leida is null)
            return null;
        var png = Dibujar(leida, codec.EncodedOrigin, gris: false);
        return png with { Huella = huella, LlegoEnJpeg = codec.EncodedFormat == SKEncodedImageFormat.Jpeg };
    }

    /// <summary>
    /// Como va a Word: girada (90, 180 o 270, a la derecha) y en gris si se pidió. Sin cambios, la misma (los mismos bytes); con cambios, un
    /// PNG con todos sus píxeles.
    /// </summary>
    public static ImagenJuntada ComoVa(ImagenJuntada imagen, int giro, bool gris)
    {
        giro = ((giro % 360) + 360) % 360;
        if (giro == 0 && !gris)
            return imagen;
        using var leida = SKBitmap.Decode(imagen.Datos) ?? throw new InvalidOperationException("La imagen ya no se pudo leer.");
        var origen = giro switch
        {
            90 => SKEncodedOrigin.RightTop,
            180 => SKEncodedOrigin.BottomRight,
            270 => SKEncodedOrigin.LeftBottom,
            _ => SKEncodedOrigin.TopLeft,
        };
        return Dibujar(leida, origen, gris) with { Huella = imagen.Huella };
    }

    /// <summary>
    /// Una miniatura JPEG para la pantalla (nunca va a Word): a lo más <paramref name="lado"/> píxeles por lado, sobre blanco. Con
    /// <paramref name="solo"/>, solo ese pedazo (la captura ya recortada); con <paramref name="marcar"/>, la imagen completa con ese
    /// rectángulo en línea punteada (lo que va a dejar el recorte).
    /// </summary>
    public static byte[] Miniatura(ImagenJuntada imagen, int lado = 112, RectanguloPx? solo = null, RectanguloPx? marcar = null)
    {
        using var leida = SKBitmap.Decode(imagen.Datos) ?? throw new InvalidOperationException("La imagen ya no se pudo leer.");
        var origen = solo is { } s ? new SKRect(s.X, s.Y, s.X + s.Ancho, s.Y + s.Alto) : new SKRect(0, 0, leida.Width, leida.Height);
        var factor = Math.Min(1.0, lado / Math.Max(origen.Width, origen.Height));
        var info = new SKImageInfo(Math.Max(1, (int)Math.Round(origen.Width * factor)), Math.Max(1, (int)Math.Round(origen.Height * factor)));
        using var chica = new SKBitmap(info);
        using (var lienzo = new SKCanvas(chica))
        {
            lienzo.Clear(SKColors.White);
            using var imagenSk = SKImage.FromBitmap(leida);
            lienzo.DrawImage(imagenSk, origen, new SKRect(0, 0, info.Width, info.Height), new SKSamplingOptions(SKCubicResampler.Mitchell));
            if (marcar is { } m)
            {
                // Lo que se quita, oscurecido, y la orilla del recorte punteada.
                var dentro = new SKRect((float)(m.X * factor), (float)(m.Y * factor), (float)((m.X + m.Ancho) * factor), (float)((m.Y + m.Alto) * factor));
                using var sombra = new SKPaint { Color = new SKColor(0, 0, 0, 110) };
                lienzo.Save();
                lienzo.ClipRect(dentro, SKClipOperation.Difference);
                lienzo.DrawRect(new SKRect(0, 0, info.Width, info.Height), sombra);
                lienzo.Restore();
                using var linea = new SKPaint
                {
                    Color = new SKColor(230, 40, 40),
                    Style = SKPaintStyle.Stroke,
                    StrokeWidth = Math.Max(2, info.Width / 60f),
                    PathEffect = SKPathEffect.CreateDash([6, 4], 0),
                };
                lienzo.DrawRect(dentro, linea);
            }
        }
        using var jpeg = SKImage.FromBitmap(chica).Encode(SKEncodedImageFormat.Jpeg, 75);
        return jpeg.ToArray();
    }

    /// <summary>Solo el pedazo <paramref name="parte"/> de la imagen, en PNG (sin perder nada).</summary>
    public static ImagenJuntada Recortar(ImagenJuntada imagen, RectanguloPx parte)
    {
        using var leida = SKBitmap.Decode(imagen.Datos) ?? throw new InvalidOperationException("La imagen ya no se pudo leer.");
        using var pedazo = new SKBitmap();
        if (!leida.ExtractSubset(pedazo, new SKRectI(parte.X, parte.Y, parte.X + parte.Ancho, parte.Y + parte.Alto)))
            return imagen;
        using var png = SKImage.FromBitmap(pedazo).Encode(SKEncodedImageFormat.Png, 100);
        var bytes = png.ToArray();
        return new ImagenJuntada(bytes, FormatoDeImagen.Png, parte.Ancho, parte.Alto, imagen.Huella);
    }

    /// <summary>A lo más este alto (o ancho) se busca el recorte de una captura: los umbrales están pensados para eso y es rápido.</summary>
    public const int LadoParaElRecorte = 1200;

    /// <summary>
    /// El recorte automático de una captura de celular (docs/propuestas/recorte-de-capturas.md), en píxeles de la imagen. Null si no parece
    /// captura o no hay nada que quitar.
    /// </summary>
    public static RecorteDeCaptura? RecorteDeCaptura(ImagenJuntada imagen)
    {
        if (!CapturasDePantalla.PareceCaptura(imagen.AnchoPx, imagen.AltoPx))
            return null;
        using var leida = SKBitmap.Decode(imagen.Datos);
        if (leida is null)
            return null;
        var factor = Math.Min(1.0, (double)LadoParaElRecorte / Math.Max(leida.Width, leida.Height));
        int w = Math.Max(1, (int)Math.Round(leida.Width * factor)), h = Math.Max(1, (int)Math.Round(leida.Height * factor));
        using var chica = new SKBitmap(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        using (var lienzo = new SKCanvas(chica))
        {
            lienzo.Clear(SKColors.White);
            using var imagenSk = SKImage.FromBitmap(leida);
            lienzo.DrawImage(imagenSk, new SKRect(0, 0, w, h), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        }
        if (CapturasDePantalla.Calcular(chica.GetPixelSpan(), w, h) is not { } recorte)
            return null;
        return recorte with { Rectangulo = CapturasDePantalla.Escalar(recorte.Rectangulo, w, h, leida.Width, leida.Height) };
    }

    /// <summary>Endereza o gira, y pasa a gris si se pide; en PNG, del mismo tamaño en píxeles.</summary>
    private static ImagenJuntada Dibujar(SKBitmap leida, SKEncodedOrigin origen, bool gris)
    {
        var deLado = origen is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        var (ancho, alto) = deLado ? (leida.Height, leida.Width) : (leida.Width, leida.Height);
        using var final = new SKBitmap(new SKImageInfo(ancho, alto, SKColorType.Rgba8888, SKAlphaType.Premul));
        using (var lienzo = new SKCanvas(final))
        {
            lienzo.Clear(SKColors.Transparent);
            FotoDelProducto.Enderezar(lienzo, origen, leida.Width, leida.Height);
            using var pintura = new SKPaint();
            if (gris)
            {
                // La luminancia (Rec. 709), dejando la transparencia como venía.
                pintura.ColorFilter = SKColorFilter.CreateColorMatrix(
                [
                    0.2126f, 0.7152f, 0.0722f, 0, 0,
                    0.2126f, 0.7152f, 0.0722f, 0, 0,
                    0.2126f, 0.7152f, 0.0722f, 0, 0,
                    0, 0, 0, 1, 0,
                ]);
            }
            // Píxel por píxel (mismo tamaño, sin suavizar): nada se mezcla con su vecino.
            using var imagenSk = SKImage.FromBitmap(leida);
            lienzo.DrawImage(imagenSk, 0, 0, new SKSamplingOptions(SKFilterMode.Nearest), pintura);
        }
        using var png = SKImage.FromBitmap(final).Encode(SKEncodedImageFormat.Png, 100);
        var bytes = png.ToArray();
        return new ImagenJuntada(bytes, FormatoDeImagen.Png, ancho, alto, Convert.ToHexString(SHA256.HashData(bytes)));
    }
}

/// <summary>
/// El bloque que se pega en Word (formato RTF, el que Word entiende al copiar de otro documento): cada renglón del acomodo es un párrafo
/// con sus imágenes en línea, cada una con su tamaño en centímetros, la separación entre ellas (un espacio de 1 punto ensanchado) y debajo
/// del renglón. Word las pasa de hoja él solo. Con la hoja (para «Abrir en Word»), el documento lleva además su tamaño y sus márgenes.
/// </summary>
public static class DocumentoParaWord
{
    /// <summary>Twips (vigésimos de punto) por centímetro.</summary>
    public const double TwipsPorCm = 1440 / 2.54;

    /// <summary>Lo que mide un espacio en letra de 1 punto (unos 0.25 pt): se descuenta del ensanchado.</summary>
    private const int AnchoDelEspacio = 5;

    /// <param name="imagenes">Como van (ya giradas y en gris si se pidió), en el orden de <paramref name="acomodo"/>.</param>
    /// <param name="hoja">Para «Abrir en Word»: el tamaño de la hoja y sus márgenes. Null al copiar (se pega donde está el cursor).</param>
    /// <param name="recortes">
    /// Por imagen (en el orden de <paramref name="imagenes"/>), lo que se deja de ella, o null para toda. Va con el recorte de Word
    /// (<c>\piccrop…</c>): la imagen completa queda dentro y en Word se le regresa lo recortado con Recortar o Restablecer imagen
    /// (docs/propuestas/recorte-de-capturas.md). Las medidas del acomodo son las de lo que se deja.
    /// </param>
    public static string Rtf(IReadOnlyList<ImagenJuntada> imagenes, Acomodo acomodo, double separacion, bool lineasDeCorte, Hoja? hoja,
        IReadOnlyList<RectanguloPx?>? recortes = null)
    {
        var rtf = new StringBuilder();
        rtf.Append(@"{\rtf1\ansi\ansicpg1252\deff0{\fonttbl{\f0\fswiss Calibri;}}{\colortbl;\red154\green163\blue173;}");
        if (hoja is not null)
        {
            rtf.Append(CultureInfo.InvariantCulture, $@"\paperw{Tw(hoja.Ancho)}\paperh{Tw(hoja.Alto)}");
            rtf.Append(CultureInfo.InvariantCulture, $@"\margl{Tw(hoja.Izquierda)}\margr{Tw(hoja.Derecha)}\margt{Tw(hoja.Arriba)}\margb{Tw(hoja.Abajo)}");
            if (hoja.Ancho > hoja.Alto)
                rtf.Append(@"\landscape");
            rtf.Append(@"\sectd");
            if (hoja.Ancho > hoja.Alto)
                rtf.Append(@"\lndscpsxn");
        }
        rtf.Append('\n');
        var sepTw = Tw(Math.Max(0, separacion));
        var ensanchado = Math.Max(0, sepTw - AnchoDelEspacio);
        var hojaAnterior = 1;
        foreach (var renglon in acomodo.Renglones())
        {
            // «Por hoja»: cada hoja empieza en su página, aunque las primeras de la siguiente cupieran abajo.
            var salto = acomodo.SaltoEnCadaHoja && renglon[0].HojaNumero != hojaAnterior ? @"\pagebb" : "";
            hojaAnterior = renglon[0].HojaNumero;
            rtf.Append(CultureInfo.InvariantCulture, $@"\pard\plain\ql\li0\ri0\fi0\sb0\sa{sepTw}{salto}\sl0\f0\fs2 ");
            for (var i = 0; i < renglon.Count; i++)
            {
                if (i > 0)
                    rtf.Append(CultureInfo.InvariantCulture, $@"{{\fs2\expndtw{ensanchado} }}");
                var pieza = renglon[i];
                var imagen = imagenes[pieza.Indice];
                var recorte = recortes?[pieza.Indice] is { } r0 && r0.RecortaAlgo(imagen.AnchoPx, imagen.AltoPx) ? r0 : (RectanguloPx?)null;
                // Word no deja una imagen de más de 22 pulgadas, aunque casi todo esté recortado: si la completa pasaría de eso, va solo un
                // pedazo alrededor de lo que se ve (lo que cabe), y de ahí se recorta lo demás.
                if (recorte is { } grande && DentroDelTope(imagen, grande, pieza) is { } parte)
                {
                    imagen = ImagenesJuntadas.Recortar(imagen, parte);
                    recorte = new RectanguloPx(grande.X - parte.X, grande.Y - parte.Y, grande.Ancho, grande.Alto);
                }
                if (lineasDeCorte)
                    rtf.Append(@"{\chbrdr\brdrs\brdrw5\brdrcf1 ");
                rtf.Append(imagen.Formato == FormatoDeImagen.Png ? @"{\pict\pngblip" : @"{\pict\jpegblip");
                if (recorte is { } r && r.RecortaAlgo(imagen.AnchoPx, imagen.AltoPx))
                {
                    // Lo recortado se mide en twips del tamaño completo: cm por píxel de lo que se deja.
                    double sx = pieza.Ancho / r.Ancho, sy = pieza.Alto / r.Alto;
                    int izq = Tw(r.X * sx), der = Tw((imagen.AnchoPx - r.X - r.Ancho) * sx), arr = Tw(r.Y * sy), aba = Tw((imagen.AltoPx - r.Y - r.Alto) * sy);
                    rtf.Append(CultureInfo.InvariantCulture,
                        $@"\picw{imagen.AnchoPx}\pich{imagen.AltoPx}\picwgoal{Tw(pieza.Ancho) + izq + der}\pichgoal{Tw(pieza.Alto) + arr + aba}");
                    rtf.Append(CultureInfo.InvariantCulture, $@"\piccropl{izq}\piccropr{der}\piccropt{arr}\piccropb{aba}");
                }
                else
                    rtf.Append(CultureInfo.InvariantCulture,
                        $@"\picw{imagen.AnchoPx}\pich{imagen.AltoPx}\picwgoal{Tw(pieza.Ancho)}\pichgoal{Tw(pieza.Alto)}");
                rtf.Append('\n');
                Hex(rtf, imagen.Datos);
                rtf.Append('}');
                if (lineasDeCorte)
                    rtf.Append('}');
            }
            rtf.Append("\\par\n");
        }
        rtf.Append('}');
        return rtf.ToString();
    }

    /// <summary>RTF es texto de un byte por letra: así va al portapapeles y al archivo.</summary>
    public static byte[] Bytes(string rtf) => Encoding.ASCII.GetBytes(rtf);

    /// <summary>Lo más grande que Word deja una imagen: 22 pulgadas, en twips.</summary>
    public const int TopeDeWord = 22 * 1440;

    /// <summary>
    /// Si con el recorte <paramref name="r"/> la imagen completa pasaría de <see cref="TopeDeWord"/>: el pedazo de ella que sí cabe, con lo que
    /// se ve al centro. Null si cabe completa.
    /// </summary>
    internal static RectanguloPx? DentroDelTope(ImagenJuntada imagen, RectanguloPx r, PiezaAcomodada pieza)
    {
        double twPorPxX = pieza.Ancho * TwipsPorCm / r.Ancho, twPorPxY = pieza.Alto * TwipsPorCm / r.Alto;
        // Un poco abajo del tope, por el redondeo.
        int caben(double twPorPx, int total) => Math.Min(total, (int)Math.Floor((TopeDeWord - 40) / twPorPx));
        int anchoQueCabe = caben(twPorPxX, imagen.AnchoPx), altoQueCabe = caben(twPorPxY, imagen.AltoPx);
        if (anchoQueCabe >= imagen.AnchoPx && altoQueCabe >= imagen.AltoPx)
            return null;
        anchoQueCabe = Math.Max(anchoQueCabe, r.Ancho);
        altoQueCabe = Math.Max(altoQueCabe, r.Alto);
        int x = Math.Clamp(r.X - (anchoQueCabe - r.Ancho) / 2, 0, imagen.AnchoPx - anchoQueCabe);
        int y = Math.Clamp(r.Y - (altoQueCabe - r.Alto) / 2, 0, imagen.AltoPx - altoQueCabe);
        return new RectanguloPx(x, y, anchoQueCabe, altoQueCabe);
    }

    internal static int Tw(double cm) => (int)Math.Round(cm * TwipsPorCm, MidpointRounding.AwayFromZero);

    private static void Hex(StringBuilder rtf, byte[] datos)
    {
        const string Digitos = "0123456789abcdef";
        for (var i = 0; i < datos.Length; i++)
        {
            rtf.Append(Digitos[datos[i] >> 4]).Append(Digitos[datos[i] & 0xF]);
            if (i % 64 == 63)
                rtf.Append('\n');
        }
    }
}
