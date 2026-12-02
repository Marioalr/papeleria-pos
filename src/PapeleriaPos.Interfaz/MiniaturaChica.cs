using SkiaSharp;

namespace PapeleriaPos.Interfaz;

/// <summary>
/// La miniatura de una tarjeta de F2 achicada para la tarjeta (2026-12-02, el dueño: F2 tardaba unos 2 s en abrir con 150 por cobrar). La
/// tarjeta la enseña a 46×60 px, pero llevaba la del agente completa (hasta 320 px, en PNG) dos veces: en la imagen y en <c>data-foto</c>,
/// para verla en grande con el mouse. Con 150 tarjetas eran decenas de MB que la pantalla recibía en cada apertura. Ahora la tarjeta lleva
/// una JPEG chica (unos KB) y la grande se pide solo al pasar el mouse.
/// </summary>
public static class MiniaturaChica
{
    /// <summary>El lado más largo: el doble de lo que se ve en la tarjeta, para una pantalla con escala.</summary>
    public const int Lado = 120;

    /// <summary>Un <c>data:</c> JPEG de a lo más <see cref="Lado"/> px por lado; la misma si no se puede leer (o ya es chica).</summary>
    public static string De(string dataUri)
    {
        if (string.IsNullOrEmpty(dataUri))
            return dataUri;
        var coma = dataUri.IndexOf(',', StringComparison.Ordinal);
        if (!dataUri.StartsWith("data:", StringComparison.Ordinal) || coma < 0 || !dataUri.AsSpan(0, coma).EndsWith(";base64", StringComparison.Ordinal))
            return dataUri;
        try
        {
            using var leida = SKBitmap.Decode(Convert.FromBase64String(dataUri[(coma + 1)..]));
            if (leida is null || Math.Max(leida.Width, leida.Height) <= Lado)
                return dataUri;
            var factor = (double)Lado / Math.Max(leida.Width, leida.Height);
            var info = new SKImageInfo(Math.Max(1, (int)Math.Round(leida.Width * factor)), Math.Max(1, (int)Math.Round(leida.Height * factor)));
            using var chica = new SKBitmap(info);
            using (var lienzo = new SKCanvas(chica))
            {
                lienzo.Clear(SKColors.White);
                using var imagen = SKImage.FromBitmap(leida);
                lienzo.DrawImage(imagen, new SKRect(0, 0, info.Width, info.Height), new SKSamplingOptions(SKCubicResampler.Mitchell));
            }
            using var jpeg = chica.Encode(SKEncodedImageFormat.Jpeg, 80);
            return jpeg is null || jpeg.Size == 0 ? dataUri : "data:image/jpeg;base64," + Convert.ToBase64String(jpeg.AsSpan());
        }
        catch (Exception)
        {
            // Se llama al pintar F2 (y la venta): nada de la miniatura la puede tumbar (revisión de #306: una imagen que no se lee, sin
            // memoria, la librería nativa que no carga). Se queda la que llegó.
            return dataUri;
        }
    }
}
