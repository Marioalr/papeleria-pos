using PapeleriaPos.Interfaz;
using SkiaSharp;

namespace PapeleriaPos.Pruebas.Interfaz;

/// <summary>
/// La miniatura chica de F2 (<see cref="MiniaturaChica.De"/>) se llama al pintar la tarjeta: con lo que no pueda leer, regresa la que
/// llegó y nunca truena (revisión de #306).
/// </summary>
public class MiniaturaChicaTests
{
    private static string Png(int ancho, int alto)
    {
        using var bitmap = new SKBitmap(ancho, alto);
        using (var lienzo = new SKCanvas(bitmap))
            lienzo.Clear(SKColors.SteelBlue);
        using var datos = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return "data:image/png;base64," + Convert.ToBase64String(datos.ToArray());
    }

    [Theory]
    [InlineData("")]
    [InlineData("data:image/png;base64,")]
    [InlineData("data:image/png;base64,AAAAAAAAAAAA")]
    [InlineData("data:image/png;base64,esto no es base64!!")]
    [InlineData("data:image/svg+xml,<svg xmlns='http://www.w3.org/2000/svg'/>")]
    [InlineData("/imagenes/sin-data.png")]
    public void Lo_que_no_puede_leer_lo_regresa_igual(string entrada) =>
        Assert.Equal(entrada, MiniaturaChica.De(entrada));

    [Fact]
    public void La_que_ya_es_chica_se_queda_igual()
    {
        var chica = Png(60, 80);
        Assert.Same(chica, MiniaturaChica.De(chica));
    }

    [Fact]
    public void La_grande_sale_en_JPEG_de_120_px_con_su_proporcion()
    {
        var resultado = MiniaturaChica.De(Png(320, 414));

        Assert.StartsWith("data:image/jpeg;base64,", resultado, StringComparison.Ordinal);
        using var leida = SKBitmap.Decode(Convert.FromBase64String(resultado[(resultado.IndexOf(',') + 1)..]));
        Assert.Equal((93, 120), (leida.Width, leida.Height));
    }
}
