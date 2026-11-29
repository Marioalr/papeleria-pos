using SkiaSharp;

namespace PapeleriaPos.Impresion;

/// <summary>
/// Afina la orilla de la máscara con los colores de la foto (el dueño, 2026-11-29, con una foto real: el pelo salía borroso y con un halo
/// claro). El modelo trabaja en chico y su orilla sale gruesa: no distingue un mechón de la pared que tiene junto. Aquí, para cada píxel de
/// la orilla se busca cerca el color de la persona (lo que el modelo da por persona segura) y el de la pared (lo que da por fondo seguro), y
/// la máscara dice qué tanto se parece a uno u otro: el mechón oscuro sobre la pared clara queda de persona, la pared entre mechones queda
/// de fondo. Donde persona y pared se parecen de color (pelo café sobre pared café), la máscara del modelo se queda como estaba.
/// <para>
/// Trabaja con la foto a lo más de <see cref="LadoDeTrabajo"/> px de lado (lo que manda WhatsApp ya cabe) y solo en el rectángulo de la
/// orilla: la memoria de la caja 2 no da para más.
/// </para>
/// </summary>
internal static class OrillaFina
{
    public const int LadoDeTrabajo = 1200;

    /// <summary>Con menos diferencia de color que esto (de 0 a 441) entre persona y pared, no se toca.</summary>
    private const float ContrasteMinimo = 45, ContrastePleno = 110;

    /// <summary>Afina <paramref name="alfa"/> (del tamaño de <paramref name="foto"/>, 0 fondo y 255 persona) en su lugar.</summary>
    public static void Afinar(SKBitmap foto, byte[] alfa)
    {
        int w = foto.Width, h = foto.Height;
        var factor = Math.Min(1.0, (double)LadoDeTrabajo / Math.Max(w, h));
        if (factor >= 1)
        {
            AfinarAqui(foto.GetPixelSpan(), alfa, w, h);
            return;
        }
        int cw = Math.Max(1, (int)Math.Round(w * factor)), ch = Math.Max(1, (int)Math.Round(h * factor));
        using var chica = new SKBitmap(new SKImageInfo(cw, ch, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        foto.ScalePixels(chica, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        using var mascara = new SKBitmap(new SKImageInfo(w, h, SKColorType.Gray8, SKAlphaType.Opaque));
        alfa.CopyTo(mascara.GetPixelSpan());
        using var mascaraChica = new SKBitmap(new SKImageInfo(cw, ch, SKColorType.Gray8, SKAlphaType.Opaque));
        mascara.ScalePixels(mascaraChica, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        var alfaChica = mascaraChica.GetPixelSpan().ToArray();
        var antes = (byte[])alfaChica.Clone();
        AfinarAqui(chica.GetPixelSpan(), alfaChica, cw, ch);
        // Solo lo que cambió (la orilla) se lleva a la grande: la diferencia, agrandada.
        using var diferencia = new SKBitmap(new SKImageInfo(cw, ch, SKColorType.Gray8, SKAlphaType.Opaque));
        var d = diferencia.GetPixelSpan();
        for (var i = 0; i < d.Length; i++)
            d[i] = (byte)Math.Clamp(128 + (alfaChica[i] - antes[i]) / 2, 0, 255);
        using var grande = new SKBitmap(new SKImageInfo(w, h, SKColorType.Gray8, SKAlphaType.Opaque));
        diferencia.ScalePixels(grande, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None));
        var g = grande.GetPixelSpan();
        for (var i = 0; i < alfa.Length; i++)
            alfa[i] = (byte)Math.Clamp(alfa[i] + (g[i] - 128) * 2, 0, 255);
    }

    /// <summary>Solo en el rectángulo que encierra la orilla (más un margen): fuera de él no cambia nada y así se aparta menos memoria.</summary>
    private static void AfinarAqui(ReadOnlySpan<byte> rgbaCompleta, byte[] alfaCompleta, int anchoCompleto, int altoCompleto)
    {
        // La orilla: lo que no es claramente fondo ni claramente persona, más un margen para alcanzar los mechones sueltos.
        var margen = Math.Max(2, (int)Math.Round(Math.Min(anchoCompleto, altoCompleto) / 120.0));
        var franjaCompleta = Franja(alfaCompleta, anchoCompleto, altoCompleto, margen);
        int x0 = anchoCompleto, y0 = altoCompleto, x1 = -1, y1 = -1;
        for (var y = 0; y < altoCompleto; y++)
            for (var x = 0; x < anchoCompleto; x++)
                if (franjaCompleta[y * anchoCompleto + x])
                    (x0, y0, x1, y1) = (Math.Min(x0, x), Math.Min(y0, y), Math.Max(x1, x), Math.Max(y1, y));
        if (x1 < 0)
            return;
        // Para encontrar persona y pared seguras cerca, el rectángulo se agranda un poco más.
        var alcance = Math.Max(8, Math.Min(anchoCompleto, altoCompleto) / 12);
        x0 = Math.Max(0, x0 - alcance);
        y0 = Math.Max(0, y0 - alcance);
        x1 = Math.Min(anchoCompleto - 1, x1 + alcance);
        y1 = Math.Min(altoCompleto - 1, y1 + alcance);
        int w = x1 - x0 + 1, h = y1 - y0 + 1, n = w * h;
        var rgba = new byte[n * 4];
        var alfa = new byte[n];
        var franja = new bool[n];
        for (var y = 0; y < h; y++)
        {
            rgbaCompleta.Slice(((y0 + y) * anchoCompleto + x0) * 4, w * 4).CopyTo(rgba.AsSpan(y * w * 4, w * 4));
            Array.Copy(alfaCompleta, (y0 + y) * anchoCompleto + x0, alfa, y * w, w);
            Array.Copy(franjaCompleta, (y0 + y) * anchoCompleto + x0, franja, y * w, w);
        }
        PorColor(rgba, alfa, franja, w, h);
        for (var y = 0; y < h; y++)
            Array.Copy(alfa, y * w, alfaCompleta, (y0 + y) * anchoCompleto + x0, w);
    }

    private static void PorColor(byte[] rgba, byte[] alfa, bool[] franja, int w, int h)
    {
        var radio = Math.Max(3, Math.Min(w, h) / 60);
        var (persona, _) = Cercano(rgba, alfa, franja, w, h, radio, a => a >= 250);
        var (pared, ruidoDeLaPared) = Cercano(rgba, alfa, franja, w, h, radio, a => a <= 5);
        for (var i = 0; i < alfa.Length; i++)
        {
            // Solo lo que el modelo dejó a medias: lo que da por persona segura no se agujera (una mejilla clara junto a la pared blanca),
            // y lo que da por fondo seguro no se vuelve persona (las motitas de una pared de granito).
            if (!franja[i] || alfa[i] is <= 5 or >= 250 || persona[i] is not { } f || pared[i] is not { } b)
                continue;
            float dr = f.R - b.R, dg = f.G - b.G, db = f.B - b.B;
            var largo2 = dr * dr + dg * dg + db * db;
            var contraste = MathF.Sqrt(largo2);
            if (contraste < ContrasteMinimo)
                continue;
            // Qué tanto del camino de la pared a la persona está este color.
            var t = ((rgba[i * 4] - b.R) * dr + (rgba[i * 4 + 1] - b.G) * dg + (rgba[i * 4 + 2] - b.B) * db) / largo2;
            var porColor = Math.Clamp(t, 0f, 1f) * 255f;
            var confianza = Math.Clamp((contraste - ContrasteMinimo) / (ContrastePleno - ContrasteMinimo), 0f, 1f);
            // Una pared con textura (granito, ladrillo, hojas) tiene colores que se parecen al pelo: ahí se confía menos en el color.
            confianza *= Math.Clamp(1f - ruidoDeLaPared[i] / (0.35f * contraste), 0f, 1f);
            alfa[i] = (byte)Math.Clamp((int)Math.Round(porColor * confianza + alfa[i] * (1 - confianza)), 0, 255);
        }
    }

    /// <summary>
    /// Para cada píxel de la franja, el color promedio (y qué tanto varía) cerca de los que cumplen <paramref name="cuales"/>: en un cuadro de
    /// <paramref name="radio"/>, y si no hay, de 2·radio, 4·radio… (null si no hay en todo el rectángulo).
    /// </summary>
    private static ((float R, float G, float B)?[] Color, float[] Ruido) Cercano(byte[] rgba, byte[] alfa, bool[] franja, int w, int h, int radio,
        Func<byte, bool> cuales)
    {
        var n = w * h;
        var resultado = new (float, float, float)?[n];
        var ruido = new float[n];
        var cuadrados = new float[n];
        var falta = new List<int>();
        for (var i = 0; i < n; i++)
            if (franja[i])
                falta.Add(i);
        var r = new float[n];
        var g = new float[n];
        var b = new float[n];
        var c = new float[n];
        for (; falta.Count > 0 && radio < 2 * Math.Max(w, h); radio *= 2)
        {
            for (var i = 0; i < n; i++)
            {
                var si = cuales(alfa[i]) ? 1f : 0f;
                float pr = rgba[i * 4], pg = rgba[i * 4 + 1], pb = rgba[i * 4 + 2];
                (r[i], g[i], b[i], c[i]) = (pr * si, pg * si, pb * si, si);
                cuadrados[i] = (pr * pr + pg * pg + pb * pb) * si;
            }
            foreach (var plano in new[] { r, g, b, c, cuadrados })
                Fondo.CajaPublica(plano, w, h, radio);
            var siguen = new List<int>();
            foreach (var i in falta)
            {
                if (c[i] >= 0.5f)
                {
                    var (mr, mg, mb) = (r[i] / c[i], g[i] / c[i], b[i] / c[i]);
                    resultado[i] = (mr, mg, mb);
                    // Qué tanto varía el color alrededor (la desviación, de 0 a 441).
                    ruido[i] = MathF.Sqrt(MathF.Max(0, cuadrados[i] / c[i] - (mr * mr + mg * mg + mb * mb)));
                }
                else
                    siguen.Add(i);
            }
            falta = siguen;
        }
        return (resultado, ruido);
    }

    /// <summary>Lo que está a menos de <paramref name="margen"/> de un píxel que no es ni fondo (≤ 5) ni persona (≥ 250) claros.</summary>
    private static bool[] Franja(byte[] alfa, int w, int h, int margen)
    {
        var dudosa = new byte[alfa.Length];
        for (var i = 0; i < alfa.Length; i++)
            dudosa[i] = alfa[i] is > 5 and < 250 ? (byte)255 : (byte)0;
        Fondo.Morfologia(dudosa, w, h, margen, crecer: true);
        var franja = new bool[alfa.Length];
        for (var i = 0; i < alfa.Length; i++)
            franja[i] = dudosa[i] != 0;
        return franja;
    }
}
