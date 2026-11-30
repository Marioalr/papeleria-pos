using System.Diagnostics;
using System.Text.RegularExpressions;
using PapeleriaPos.Impresion;
using PapeleriaPos.Nucleo.Imagenes;
using Xunit.Abstractions;

namespace PapeleriaPos.Pruebas.Impresion;

/// <summary>
/// El recorte automático de capturas (docs/propuestas/recorte-de-capturas.md) con capturas dibujadas (<see cref="CapturasDePrueba"/>):
/// quita las barras y el fondo y deja lo que importa completo; lo que no parece captura no se toca. Y en Word va con <c>\piccrop</c>, con la
/// imagen completa dentro.
/// </summary>
public class RecorteDeCapturasTests(ITestOutputHelper salida)
{
    [Theory]
    [InlineData(CapturasDePrueba.Caso.VisorDePdf, 0.9)]
    [InlineData(CapturasDePrueba.Caso.VisorDeFotos, 0.9)]
    [InlineData(CapturasDePrueba.Caso.Chat, 0.9)]
    [InlineData(CapturasDePrueba.Caso.PaginaWeb, 0.75)]
    public void Deja_lo_que_importa_completo_y_quita_casi_todo_lo_demas(CapturasDePrueba.Caso caso, double coincide)
    {
        var (jpeg, importa) = CapturasDePrueba.Captura(caso);
        var imagen = ImagenesJuntadas.Preparar(jpeg)!;
        var reloj = Stopwatch.StartNew();
        var recorte = ImagenesJuntadas.RecorteDeCaptura(imagen);
        salida.WriteLine($"{caso}: {recorte?.Rectangulo} ({recorte?.Resumen}) en {reloj.ElapsedMilliseconds} ms; importa {importa}");
        Assert.NotNull(recorte);
        // Lo que importa, completo (con unos píxeles de tolerancia por la compresión).
        var holgado = new RectanguloPx(recorte.Rectangulo.X - 4, recorte.Rectangulo.Y - 4, recorte.Rectangulo.Ancho + 8, recorte.Rectangulo.Alto + 8);
        Assert.True(CapturasDePrueba.Contiene(holgado, importa), $"Se comió parte de lo que importa: {recorte.Rectangulo} y {importa}");
        Assert.True(CapturasDePrueba.Coincide(recorte.Rectangulo, importa) >= coincide, $"Dejó de más: {recorte.Rectangulo} y {importa}");
    }

    [Fact]
    public void Una_captura_ya_recortada_no_pierde_ni_el_primer_ni_el_ultimo_renglon()
    {
        var (jpeg, importa) = CapturasDePrueba.Captura(CapturasDePrueba.Caso.YaRecortada);
        var recorte = ImagenesJuntadas.RecorteDeCaptura(ImagenesJuntadas.Preparar(jpeg)!);
        // Puede quitar el blanco de la orilla, nada más.
        if (recorte is not null)
            Assert.True(CapturasDePrueba.Contiene(recorte.Rectangulo, importa), $"Se comió parte: {recorte.Rectangulo} ({recorte.Resumen})");
    }

    [Fact]
    public void Una_foto_alta_con_textura_no_se_toca()
    {
        var (jpeg, _) = CapturasDePrueba.Captura(CapturasDePrueba.Caso.FotoAltaConTextura);
        var recorte = ImagenesJuntadas.RecorteDeCaptura(ImagenesJuntadas.Preparar(jpeg)!);
        Assert.Null(recorte);
    }

    [Fact]
    public void Una_foto_de_camara_no_se_toca()
    {
        Assert.Null(ImagenesJuntadas.RecorteDeCaptura(ImagenesJuntadas.Preparar(ImagenesDePrueba.Foto(1600, 1200))!));
        Assert.Null(ImagenesJuntadas.RecorteDeCaptura(ImagenesJuntadas.Preparar(ImagenesDePrueba.Foto(1920, 1080))!));
        Assert.False(CapturasDePantalla.PareceCaptura(1600, 1200));
        Assert.True(CapturasDePantalla.PareceCaptura(1080, 2400));
        Assert.True(CapturasDePantalla.PareceCaptura(2400, 1080));
    }

    [Theory]
    [InlineData(0, 10, 20, 30, 40)]
    [InlineData(90, 100 - 20 - 40, 10, 40, 30)]
    [InlineData(180, 200 - 10 - 30, 100 - 20 - 40, 30, 40)]
    [InlineData(270, 20, 200 - 10 - 30, 40, 30)]
    public void El_recorte_se_gira_con_la_imagen(int giro, int x, int y, int ancho, int alto)
    {
        // Imagen de 200 × 100; el recorte, en (10, 20) de 30 × 40.
        Assert.Equal(new RectanguloPx(x, y, ancho, alto), new RectanguloPx(10, 20, 30, 40).Girado(giro, 200, 100));
    }

    [Fact]
    public void En_word_va_la_imagen_completa_con_lo_recortado_y_se_ve_del_tamano_del_acomodo()
    {
        var (jpeg, _) = CapturasDePrueba.Captura(CapturasDePrueba.Caso.VisorDePdf);
        var imagen = ImagenesJuntadas.Preparar(jpeg)!;
        var recorte = ImagenesJuntadas.RecorteDeCaptura(imagen)!.Rectangulo;
        var acomodo = AcomodoDeImagenes.Acomodar([new ImagenPorAcomodar(recorte.Ancho, recorte.Alto)], Hoja.Carta, ModoDelTamano.Ancho, 12, 0.3)!;
        var rtf = DocumentoParaWord.Rtf([imagen], acomodo, 0.3, lineasDeCorte: false, hoja: null, recortes: [recorte]);
        var m = Regex.Match(rtf, @"\\picw(\d+)\\pich(\d+)\\picwgoal(\d+)\\pichgoal(\d+)\\piccropl(\d+)\\piccropr(\d+)\\piccropt(\d+)\\piccropb(\d+)\n");
        Assert.True(m.Success, "Sin \\piccrop");
        int V(int g) => int.Parse(m.Groups[g].Value);
        // Los píxeles de la imagen completa (va tal cual, sin recortar de verdad).
        Assert.Equal((imagen.AnchoPx, imagen.AltoPx), (V(1), V(2)));
        Assert.Contains(Convert.ToHexString(jpeg.AsSpan(0, 64)).ToLowerInvariant(), rtf);
        // Lo que se ve: lo completo menos lo recortado = lo que pidió el acomodo (12 cm de ancho).
        Assert.Equal(DocumentoParaWord.Tw(12), V(3) - V(5) - V(6));
        Assert.Equal(DocumentoParaWord.Tw(acomodo.Piezas[0].Alto), V(4) - V(7) - V(8));
        // Y lo recortado, en proporción con los píxeles.
        Assert.Equal(recorte.Y / (double)imagen.AltoPx, V(7) / (double)V(4), 2);
    }

    [Fact]
    public void Con_un_recorte_fuerte_la_imagen_completa_no_pasa_del_tope_de_Word()
    {
        // Una captura muy larga de la que se deja un pedazo chico, a 15 cm: completa mediría más de un metro.
        var imagen = ImagenesJuntadas.Preparar(ImagenesDePrueba.Foto(1000, 8000, SkiaSharp.SKEncodedImageFormat.Png))!;
        var recorte = new RectanguloPx(0, 3500, 1000, 1000);
        var acomodo = AcomodoDeImagenes.Acomodar([new ImagenPorAcomodar(1000, 1000)], Hoja.Carta, ModoDelTamano.Ancho, 15, 0.3)!;
        var rtf = DocumentoParaWord.Rtf([imagen], acomodo, 0.3, false, null, recortes: [recorte]);
        var m = Regex.Match(rtf, @"\\pngblip\\picw(\d+)\\pich(\d+)\\picwgoal(\d+)\\pichgoal(\d+)\\piccropl(\d+)\\piccropr(\d+)\\piccropt(\d+)\\piccropb(\d+)");
        Assert.True(m.Success);
        int V(int g) => int.Parse(m.Groups[g].Value);
        Assert.True(V(4) <= DocumentoParaWord.TopeDeWord, $"pichgoal {V(4)}");
        Assert.True(V(2) < 8000);
        // Lo que se ve sigue siendo de 15 × 15 cm, con lo de alrededor todavía recortable en Word.
        Assert.Equal(DocumentoParaWord.Tw(15), V(3) - V(5) - V(6));
        Assert.InRange(V(4) - V(7) - V(8), DocumentoParaWord.Tw(15) - 1, DocumentoParaWord.Tw(15) + 1);
        Assert.True(V(7) > 0 && V(8) > 0);
    }

    [Fact]
    public void Sin_recortes_el_rtf_queda_como_antes()
    {
        var imagen = ImagenesJuntadas.Preparar(ImagenesDePrueba.Foto(400, 300))!;
        var acomodo = AcomodoDeImagenes.Acomodar([imagen.ParaAcomodar(0)], Hoja.Carta, ModoDelTamano.Alto, 5, 0.3)!;
        Assert.DoesNotContain(@"\piccrop", DocumentoParaWord.Rtf([imagen], acomodo, 0.3, false, null, recortes: [null]));
        Assert.DoesNotContain(@"\piccrop", DocumentoParaWord.Rtf([imagen], acomodo, 0.3, false, null));
    }

    [Fact]
    public void La_miniatura_puede_ser_solo_lo_recortado_o_la_completa_con_el_recorte_marcado()
    {
        var (jpeg, _) = CapturasDePrueba.Captura(CapturasDePrueba.Caso.Chat);
        var imagen = ImagenesJuntadas.Preparar(jpeg)!;
        var recorte = ImagenesJuntadas.RecorteDeCaptura(imagen)!.Rectangulo;
        using var solo = ImagenesDePrueba.Leer(ImagenesJuntadas.Miniatura(imagen, 200, solo: recorte));
        Assert.Equal(recorte.Ancho / (double)recorte.Alto, solo.Width / (double)solo.Height, 1);
        using var marcada = ImagenesDePrueba.Leer(ImagenesJuntadas.Miniatura(imagen, 200, marcar: recorte));
        Assert.Equal(200, marcada.Height);
    }
}
