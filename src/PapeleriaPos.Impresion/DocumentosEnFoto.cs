using PapeleriaPos.Nucleo.Imagenes;
using SkiaSharp;

namespace PapeleriaPos.Impresion;

/// <summary>
/// La foto de una hoja, mejorada (docs/propuestas/mejorar-documentos.md): <see cref="Imagen"/> es lo que va a Word y <see cref="Hoja"/>, si
/// se recortó, el rectángulo de la hoja dentro de ella (en píxeles de <see cref="Imagen"/>): lo de alrededor es el margen que va escondido
/// con <c>\piccrop</c>.
/// </summary>
public sealed record FotoMejorada(ImagenJuntada Imagen, RectanguloPx? Hoja, AnalisisDeFoto Analisis);

/// <summary>
/// Mejorar fotos de documentos (docs/propuestas/mejorar-documentos.md, §2 y §4): el análisis va en <see cref="MejoraDeDocumento"/>; aquí se
/// lee la imagen y se dibuja a tamaño completo, en una sola pasada (enderezar, el giro automático y el de <c>R</c>, el gris y el recorte con
/// su margen) y una sola compresión.
/// </summary>
public static class DocumentosEnFoto
{
    /// <summary>El margen alrededor de la hoja que va a Word escondido con <c>\piccrop</c>: esta parte del lado largo de la foto.</summary>
    public const double Margen = 0.06;

    /// <summary>La calidad del JPEG de una foto que llegó en JPEG y se mejora (una sola compresión con pérdida).</summary>
    public const int CalidadJpeg = 92;

    /// <summary>
    /// Qué le hace falta a la imagen, o null si no es la foto de una hoja, no hay nada que hacerle, parece captura o pasa de
    /// <see cref="MejoraDeDocumento.PixelesMaximos"/>. Con null va como llegó, con sus mismos bytes.
    /// </summary>
    public static AnalisisDeFoto? Analizar(ImagenJuntada imagen)
    {
        if ((long)imagen.AnchoPx * imagen.AltoPx > MejoraDeDocumento.PixelesMaximos || CapturasDePantalla.PareceCaptura(imagen.AnchoPx, imagen.AltoPx))
            return null;
        using var leida = SKBitmap.Decode(imagen.Datos);
        if (leida is null)
            return null;
        var factor = Math.Min(1.0, (double)MejoraDeDocumento.LadoParaAnalizar / Math.Max(leida.Width, leida.Height));
        int w = Math.Max(1, (int)Math.Round(leida.Width * factor)), h = Math.Max(1, (int)Math.Round(leida.Height * factor));
        using var chica = Copia(leida, new SKRect(0, 0, leida.Width, leida.Height), w, h);
        // El grano, a tamaño completo, en un pedazo del centro.
        var lado = Math.Min(MejoraDeDocumento.LadoParaElGrano, Math.Min(leida.Width, leida.Height));
        float gx = (leida.Width - lado) / 2f, gy = (leida.Height - lado) / 2f;
        using var pedazo = Copia(leida, new SKRect(gx, gy, gx + lado, gy + lado), lado, lado);
        var grano = MejoraDeDocumento.Grano(pedazo.GetPixelSpan(), lado, lado);
        return MejoraDeDocumento.Analizar(chica.GetPixelSpan(), w, h, grano);
    }

    /// <summary>
    /// La imagen mejorada según <paramref name="analisis"/>, girada además <paramref name="giro"/> (lo de <c>R</c>: 90, 180 o 270 a la
    /// derecha) y en gris si se pide. Mismo formato que llegó (JPEG de calidad <see cref="CalidadJpeg"/> o PNG); resolución completa.
    /// </summary>
    public static FotoMejorada Mejorar(ImagenJuntada imagen, AnalisisDeFoto analisis, int giro = 0, bool gris = false)
    {
        using var leida = SKBitmap.Decode(imagen.Datos) ?? throw new InvalidOperationException("La imagen ya no se pudo leer.");
        double k = (double)leida.Width / analisis.AnchoAnalizado;
        var radianes = analisis.Grados * Math.PI / 180;
        double cos = Math.Abs(Math.Cos(radianes)), sen = Math.Abs(Math.Sin(radianes));
        double cx, cy;
        int ancho0, alto0;
        RectanguloPx? hoja = null;
        if (analisis.Hoja is { } h)
        {
            cx = h.CentroX * k;
            cy = h.CentroY * k;
            var margen = (int)Math.Round(Margen * Math.Max(leida.Width, leida.Height));
            int hw = Math.Max(1, (int)Math.Round(h.Ancho * k)), hh = Math.Max(1, (int)Math.Round(h.Alto * k));
            ancho0 = hw + 2 * margen;
            alto0 = hh + 2 * margen;
            hoja = new RectanguloPx(margen, margen, hw, hh);
        }
        else
        {
            cx = leida.Width / 2.0;
            cy = leida.Height / 2.0;
            ancho0 = (int)Math.Ceiling(leida.Width * cos + leida.Height * sen - 1e-6);
            alto0 = (int)Math.Ceiling(leida.Width * sen + leida.Height * cos - 1e-6);
        }
        var vueltas = (((analisis.Giro + giro) % 360) + 360) % 360;
        var (ancho, alto) = vueltas % 180 == 0 ? (ancho0, alto0) : (alto0, ancho0);
        hoja = hoja?.Girado(vueltas, ancho0, alto0);

        using var final = new SKBitmap(new SKImageInfo(ancho, alto, SKColorType.Rgba8888, SKAlphaType.Premul));
        using (var lienzo = new SKCanvas(final))
        {
            // Las esquinas que deja enderezar, y lo que quede fuera de la foto, en blanco.
            lienzo.Clear(SKColors.White);
            lienzo.Translate(ancho / 2f, alto / 2f);
            lienzo.RotateDegrees(vueltas);
            lienzo.RotateDegrees((float)analisis.Grados);
            lienzo.Translate((float)-cx, (float)-cy);
            using var pintura = new SKPaint();
            if (gris)
                pintura.ColorFilter = SKColorFilter.CreateColorMatrix(
                [
                    0.2126f, 0.7152f, 0.0722f, 0, 0,
                    0.2126f, 0.7152f, 0.0722f, 0, 0,
                    0.2126f, 0.7152f, 0.0722f, 0, 0,
                    0, 0, 0, 1, 0,
                ]);
            // Sin enderezar y sin recortar a media posición, píxel por píxel; si no, con un filtro que no emborrona.
            var exacto = analisis.Grados == 0 && Math.Abs(cx - Math.Round(cx)) < 1e-6 && Math.Abs(cy - Math.Round(cy)) < 1e-6
                && (ancho0 - leida.Width) % 2 == 0 && (alto0 - leida.Height) % 2 == 0;
            using var imagenSk = SKImage.FromBitmap(leida);
            lienzo.DrawImage(imagenSk, 0, 0,
                exacto ? new SKSamplingOptions(SKFilterMode.Nearest) : new SKSamplingOptions(SKCubicResampler.Mitchell), pintura);
        }

        if (analisis.Defectos != DefectosDeLaFoto.Ninguno)
        {
            var r = hoja ?? new RectanguloPx(0, 0, ancho, alto);
            Aclarar(final, new SKRectI(r.X, r.Y, r.X + r.Ancho, r.Y + r.Alto), analisis.Defectos.HasFlag(DefectosDeLaFoto.Grano));
        }

        // Como llegó: un JPEG que Preparar volvió PNG por el giro de su EXIF sale en JPEG (R2).
        var formato = imagen.Formato == FormatoDeImagen.Jpeg || imagen.LlegoEnJpeg ? FormatoDeImagen.Jpeg : FormatoDeImagen.Png;
        using var codificada = SKImage.FromBitmap(final)
            .Encode(formato == FormatoDeImagen.Jpeg ? SKEncodedImageFormat.Jpeg : SKEncodedImageFormat.Png, formato == FormatoDeImagen.Jpeg ? CalidadJpeg : 100);
        return new FotoMejorada(new ImagenJuntada(codificada.ToArray(), formato, ancho, alto, imagen.Huella) { LlegoEnJpeg = imagen.LlegoEnJpeg }, hoja, analisis);
    }

    /// <summary>Una copia RGBA (sin premultiplicar) de <paramref name="origen"/> de <paramref name="w"/> × <paramref name="h"/>, sobre blanco.</summary>
    private static SKBitmap Copia(SKBitmap leida, SKRect origen, int w, int h)
    {
        var copia = new SKBitmap(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        using var lienzo = new SKCanvas(copia);
        lienzo.Clear(SKColors.White);
        using var imagenSk = SKImage.FromBitmap(leida);
        lienzo.DrawImage(imagenSk, origen, new SKRect(0, 0, w, h), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        return copia;
    }

    /// <summary>
    /// Aclarar la hoja (§2, paso 4), solo dentro de <paramref name="region"/>: quitar el grano si se midió, dividir cada color entre el papel
    /// de su zona (sombra, oscuridad y tono de la luz), estirar el contraste (tinta a negro, papel a blanco) y dar nitidez suave. Todo en el
    /// mismo mapa de bits: el papel de cada zona va en una copia de 1/8, y lo demás renglón por renglón.
    /// </summary>
    private static void Aclarar(SKBitmap mapa, SKRectI region, bool grano)
    {
        region.Intersect(new SKRectI(0, 0, mapa.Width, mapa.Height));
        if (region.Width < 16 || region.Height < 16)
            return;
        var pixeles = mapa.GetPixelSpan();
        var paso = mapa.RowBytes;
        if (grano)
            Promediar3x3(pixeles, paso, region, mezcla: 1, umbral: 0);

        // El papel de cada zona, canal por canal, en una copia de 1/8.
        int sw = Math.Max(2, region.Width / 8), sh = Math.Max(2, region.Height / 8);
        var papel = new float[3][];
        using (var chica = new SKBitmap(new SKImageInfo(sw, sh, SKColorType.Rgba8888, SKAlphaType.Unpremul)))
        {
            using (var lienzo = new SKCanvas(chica))
            using (var imagenSk = SKImage.FromBitmap(mapa))
                lienzo.DrawImage(imagenSk, new SKRect(region.Left, region.Top, region.Right, region.Bottom), new SKRect(0, 0, sw, sh),
                    new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
            var px = chica.GetPixelSpan();
            for (var c = 0; c < 3; c++)
            {
                var canal = new byte[sw * sh];
                for (var i = 0; i < canal.Length; i++)
                    canal[i] = px[i * 4 + c];
                papel[c] = MejoraDeDocumento.PapelDeCadaZona(canal, sw, sh);
            }
        }
        float Papel(int c, int x, int y)
        {
            // Bilineal, del centro de cada cuadrito de la copia chica.
            float fx = Math.Clamp((x - region.Left + 0.5f) * sw / region.Width - 0.5f, 0, sw - 1);
            float fy = Math.Clamp((y - region.Top + 0.5f) * sh / region.Height - 0.5f, 0, sh - 1);
            int x0 = (int)fx, y0 = (int)fy, x1 = Math.Min(sw - 1, x0 + 1), y1 = Math.Min(sh - 1, y0 + 1);
            float ax = fx - x0, ay = fy - y0;
            var p = papel[c];
            var arriba = p[y0 * sw + x0] * (1 - ax) + p[y0 * sw + x1] * ax;
            var abajo = p[y1 * sw + x0] * (1 - ax) + p[y1 * sw + x1] * ax;
            return Math.Max(12, arriba * (1 - ay) + abajo * ay);
        }

        // El negro y el blanco: después de dividir, la tinta más oscura (1.5 %) a 0 y el papel típico (93 % de la mediana) a 255.
        var conteo = new int[512];
        var total = 0;
        for (var y = region.Top; y < region.Bottom; y += 3)
            for (var x = region.Left; x < region.Right; x += 3)
            {
                var i = y * paso + x * 4;
                var v = (pixeles[i] / Papel(0, x, y) + pixeles[i + 1] / Papel(1, x, y) + pixeles[i + 2] / Papel(2, x, y)) * 255 / 3;
                conteo[Math.Clamp((int)v, 0, 511)]++;
                total++;
            }
        double Percentil(double p)
        {
            var acumulado = 0;
            for (var v = 0; v < conteo.Length; v++)
            {
                acumulado += conteo[v];
                if (acumulado >= total * p)
                    return v;
            }
            return 511;
        }
        double negro = Percentil(0.015), blanco = Percentil(0.5) * 0.93;
        if (blanco - negro < 30)
            blanco = negro + 30;
        var escala = 255 / (blanco - negro);
        for (var y = region.Top; y < region.Bottom; y++)
            for (var x = region.Left; x < region.Right; x++)
            {
                var i = y * paso + x * 4;
                for (var c = 0; c < 3; c++)
                {
                    var v = (pixeles[i + c] / Papel(c, x, y) * 255 - negro) * escala;
                    pixeles[i + c] = (byte)Math.Clamp(v + 0.5, 0, 255);
                }
            }

        // Nitidez suave: cada píxel se aleja un poco del promedio de sus vecinos, si la diferencia no es solo ruido.
        Promediar3x3(pixeles, paso, region, mezcla: -0.7f, umbral: 3);
    }

    /// <summary>
    /// Cada píxel de la región hacia el promedio 3 × 3 (<paramref name="mezcla"/> 1: el promedio; negativa: se aleja de él, para dar nitidez),
    /// solo si difiere del promedio más que <paramref name="umbral"/>. Con dos renglones guardados, sin otra copia de la imagen.
    /// </summary>
    private static void Promediar3x3(Span<byte> pixeles, int paso, SKRectI region, float mezcla, int umbral)
    {
        int x0 = region.Left, x1 = region.Right, ancho = (x1 - x0) * 4;
        var anterior = new byte[ancho];
        var actual = new byte[ancho];
        var siguiente = new byte[ancho];
        pixeles.Slice(region.Top * paso + x0 * 4, ancho).CopyTo(actual);
        actual.CopyTo(anterior, 0);
        for (var y = region.Top; y < region.Bottom; y++)
        {
            if (y + 1 < region.Bottom)
                pixeles.Slice((y + 1) * paso + x0 * 4, ancho).CopyTo(siguiente);
            else
                actual.CopyTo(siguiente, 0);
            var renglon = pixeles.Slice(y * paso + x0 * 4, ancho);
            for (var x = 0; x < x1 - x0; x++)
            {
                int izq = Math.Max(0, x - 1) * 4, der = Math.Min(x1 - x0 - 1, x + 1) * 4, aqui = x * 4;
                for (var c = 0; c < 3; c++)
                {
                    var suma = anterior[izq + c] + anterior[aqui + c] + anterior[der + c]
                        + actual[izq + c] + actual[aqui + c] + actual[der + c]
                        + siguiente[izq + c] + siguiente[aqui + c] + siguiente[der + c];
                    var promedio = suma / 9f;
                    var v = actual[aqui + c];
                    if (Math.Abs(v - promedio) <= umbral)
                        continue;
                    renglon[aqui + c] = (byte)Math.Clamp(v + (promedio - v) * mezcla + 0.5f, 0, 255);
                }
            }
            (anterior, actual, siguiente) = (actual, siguiente, anterior);
        }
    }
}
