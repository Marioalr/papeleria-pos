using PapeleriaPos.Impresion;
using PapeleriaPos.Nucleo.Imagenes;
using SkiaSharp;

namespace PapeleriaPos.Pruebas.Impresion;

/// <summary>
/// «Quitar fondo» (docs/propuestas/quitar-fondo.md): la persona sale con los píxeles de la original, sobre el fondo que se pidió, con el
/// borde y la orilla de la ventanita y sin el halo de la pared vieja. Las fotos aquí son dibujos: ninguna foto de la tienda.
/// </summary>
public class QuitarFondoTests
{
    [Theory]
    [InlineData(1080, 1350, 512, 640)]
    [InlineData(960, 1280, 512, 672)]
    [InlineData(4032, 3024, 672, 512)]
    [InlineData(100, 200, 96, 192)] // chica: no se agranda
    public void Entra_al_modelo_con_el_lado_corto_a_512_en_multiplos_de_32(int ancho, int alto, int anchoEsperado, int altoEsperado) =>
        Assert.Equal((anchoEsperado, altoEsperado), QuitarFondo.TamanoParaElModelo(ancho, alto));

    [Fact]
    public void Sobre_blanco_lo_de_afuera_queda_blanco_y_la_persona_igual()
    {
        using var foto = Pared(200, 240);
        var mascara = Cuadro(200, 240, 50, 60, 150, 240);
        using var salida = Leer(FondoDe(foto, mascara, new AjustesDeQuitarFondo()));
        Assert.Equal((200, 240), (salida.Width, salida.Height));
        Assert.Equal(SKColors.White, salida.GetPixel(10, 10));
        Assert.Equal(new SKColor(200, 30, 30), salida.GetPixel(100, 150));
    }

    [Fact]
    public void Azul_y_otro_color()
    {
        using var foto = Pared(100, 100);
        var mascara = Cuadro(100, 100, 40, 40, 60, 60);
        using var azul = Leer(FondoDe(foto, mascara, new AjustesDeQuitarFondo { Fondo = FondoNuevo.Azul }));
        Assert.Equal(new SKColor(0x3B, 0x6F, 0xD8), azul.GetPixel(5, 5));
        using var otro = Leer(FondoDe(foto, mascara, new AjustesDeQuitarFondo { Fondo = FondoNuevo.Otro, OtroColor = "#F3E6C8" }));
        Assert.Equal(new SKColor(0xF3, 0xE6, 0xC8), otro.GetPixel(5, 5));
    }

    [Fact]
    public void Transparente_lleva_la_transparencia_en_el_png()
    {
        using var foto = Pared(100, 100);
        var mascara = Cuadro(100, 100, 40, 40, 60, 60);
        var png = FondoDe(foto, mascara, new AjustesDeQuitarFondo { Fondo = FondoNuevo.Transparente });
        using var codec = SKCodec.Create(new MemoryStream(png));
        Assert.Equal(SKEncodedImageFormat.Png, codec.EncodedFormat);
        using var salida = Leer(png);
        Assert.Equal(0, salida.GetPixel(5, 5).Alpha);
        Assert.Equal(255, salida.GetPixel(50, 50).Alpha);
    }

    [Fact]
    public void Borde_mas_crece_y_borde_menos_come()
    {
        using var foto = Pared(300, 300);
        var mascara = Cuadro(300, 300, 100, 100, 200, 300);
        int Persona(AjustesDeQuitarFondo a)
        {
            using var s = Leer(FondoDe(foto, mascara, a));
            var n = 0;
            for (var y = 0; y < 300; y++)
                for (var x = 0; x < 300; x++)
                    if (s.GetPixel(x, y) != SKColors.White)
                        n++;
            return n;
        }
        var normal = Persona(new AjustesDeQuitarFondo());
        Assert.True(Persona(new AjustesDeQuitarFondo().ConBorde(3)) > normal);
        Assert.True(Persona(new AjustesDeQuitarFondo().ConBorde(-3)) < normal);
    }

    [Fact]
    public void Comer_orilla_no_se_come_los_hombros_que_llegan_abajo()
    {
        var alfa = Cuadro(100, 100, 20, 50, 80, 100);
        Fondo.Morfologia(alfa, 100, 100, 5, crecer: false);
        Assert.Equal(255, alfa[99 * 100 + 50]); // abajo, en medio: sigue
        Assert.Equal(0, alfa[52 * 100 + 50]);   // arriba: se comió
        Assert.Equal(0, alfa[80 * 100 + 22]);   // a un lado: se comió
        Assert.Equal(255, alfa[80 * 100 + 26]);
    }

    [Fact]
    public void Orilla_dura_casi_no_deja_medios_tonos()
    {
        using var foto = Pared(200, 100);
        var mascara = Rampa(200, 100);
        using var dura = Leer(FondoDe(foto, mascara, new AjustesDeQuitarFondo { Fondo = FondoNuevo.Transparente, OrillaSuave = false }));
        var medios = Enumerable.Range(0, 200).Count(x => dura.GetPixel(x, 50).Alpha is > 10 and < 245);
        using var suave = Leer(FondoDe(foto, mascara, new AjustesDeQuitarFondo { Fondo = FondoNuevo.Transparente }));
        var mediosSuave = Enumerable.Range(0, 200).Count(x => suave.GetPixel(x, 50).Alpha is > 10 and < 245);
        Assert.True(medios < mediosSuave / 4, $"dura {medios}, suave {mediosSuave}");
    }

    [Fact]
    public void En_la_orilla_no_queda_el_color_de_la_pared()
    {
        // Persona roja sobre pared verde, con la orilla mezclada (como la deja el modelo en el pelo): sobre blanco, la orilla va de rojo a
        // blanco, sin verde.
        using var foto = new SKBitmap(new SKImageInfo(200, 100, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        var mascara = Rampa(200, 100);
        for (var x = 0; x < 200; x++)
        {
            var a = mascara[50 * 200 + x] / 255.0;
            var c = new SKColor((byte)(200 * a + 40 * (1 - a)), (byte)(30 * a + 160 * (1 - a)), (byte)(30 * a + 60 * (1 - a)));
            for (var y = 0; y < 100; y++)
                foto.SetPixel(x, y, c);
        }
        using var salida = Leer(FondoDe(foto, mascara, new AjustesDeQuitarFondo()));
        for (var x = 0; x < 200; x++)
        {
            var p = salida.GetPixel(x, 50);
            Assert.True(Math.Abs(p.Green - p.Blue) <= 6, $"x={x}: {p}");
        }
    }

    [Fact]
    public void Las_manchas_sueltas_se_quitan_y_las_personas_se_quedan()
    {
        // Dos personas (una más chica) y una mancha de pared.
        var alfa = Cuadro(100, 100, 10, 30, 40, 100);
        Pintar(alfa, 100, 60, 50, 85, 100);
        Pintar(alfa, 100, 80, 5, 83, 8);
        QuitarFondo.SinIslas(alfa, 100, 100);
        Assert.Equal(255, alfa[60 * 100 + 20]);
        Assert.Equal(255, alfa[80 * 100 + 70]);
        Assert.Equal(0, alfa[6 * 100 + 81]);
    }

    [Fact]
    public void El_recorte_que_se_sale_de_la_foto_se_rellena_con_el_fondo()
    {
        using var quitar = new QuitarFondo();
        using var foto = new FotoSinFondo(Pared(100, 100), Cuadro(100, 100, 30, 20, 70, 100), TimeSpan.Zero);
        var png = foto.Png(new AjustesDeQuitarFondo { Fondo = FondoNuevo.Azul }, new Recorte(-20, -30, 60, 72));
        using var r = Leer(png);
        Assert.Equal((60, 72), (r.Width, r.Height));
        Assert.Equal(new SKColor(0x3B, 0x6F, 0xD8), r.GetPixel(2, 2));     // fuera de la foto
        Assert.Equal(new SKColor(200, 30, 30), r.GetPixel(55, 60));       // la persona (x 35, y 30 de la foto)
    }

    [Fact]
    public void La_orilla_fina_sigue_los_mechones_de_la_foto()
    {
        // Mechones oscuros de 2 px sobre pared clara, y la máscara gruesa del modelo: una rampa pareja de persona a fondo (como sale
        // agrandada de 512), que no distingue mechón de pared.
        const int w = 120, h = 80;
        using var foto = new SKBitmap(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        var alfa = new byte[w * h];
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var persona = x < 40;
                var mechon = x >= 40 && x < 80 && x % 6 < 2;
                foto.SetPixel(x, y, persona || mechon ? new SKColor(40, 30, 25) : new SKColor(225, 220, 210));
                alfa[y * w + x] = (byte)Math.Clamp(255 - (x - 40) * 255 / 40, 0, 255);
            }
        }
        OrillaFina.Afinar(foto, alfa);
        // Cada mechón queda más de persona que la pared que tiene junto (antes eran casi iguales).
        var diferencias = Enumerable.Range(42, 36).Where(x => x % 6 == 0).Select(x => alfa[40 * w + x] - alfa[40 * w + x + 3]).ToList();
        Assert.All(diferencias, d => Assert.True(d > 40, $"diferencias {string.Join(", ", diferencias)}"));
        // Lo claramente persona no cambia.
        Assert.Equal(255, alfa[40 * w + 10]);
    }

    [Fact]
    public void Lo_que_no_es_imagen_no_se_procesa()
    {
        using var quitar = new QuitarFondo(Path.Combine(Path.GetTempPath(), "no-existe.onnx"));
        Assert.Null(quitar.Procesar([]));
        Assert.Null(quitar.Procesar("texto"u8.ToArray()));
    }

    [Fact]
    public void Sin_el_modelo_avisa()
    {
        using var quitar = new QuitarFondo(Path.Combine(Path.GetTempPath(), "no-existe.onnx"));
        Assert.False(quitar.HayModelo);
        Assert.Throws<InvalidOperationException>(() => quitar.Procesar(ImagenesDePrueba.Foto(64, 64)));
    }

    [Fact]
    public void El_modelo_de_fabrica_esta_junto_al_programa_y_contesta_a_la_medida()
    {
        // La compilación lo baja (PapeleriaPos.Impresion.csproj). Una foto de lado: sale derecha y del tamaño de la original.
        using var quitar = new QuitarFondo();
        Assert.True(quitar.HayModelo, $"Falta {QuitarFondo.RutaDeFabrica}");
        var deLado = ImagenesDePrueba.ConOrientacion(ImagenesDePrueba.Foto(400, 300), 6);
        using var foto = quitar.Procesar(deLado)!;
        Assert.Equal((300, 400), (foto.AnchoPx, foto.AltoPx));
        using var png = Leer(foto.Png(new AjustesDeQuitarFondo()));
        Assert.Equal((300, 400), (png.Width, png.Height));
        using var vista = Leer(foto.Vista(new AjustesDeQuitarFondo()));
        Assert.True(Math.Max(vista.Width, vista.Height) <= FotoSinFondo.LadoDeLaVista);
        Assert.NotEmpty(foto.VistaDeAntes());
    }

    /// <summary>
    /// Para revisar a ojo con fotos de verdad (libres de derechos, nunca de la tienda): con TPV_FOTOS_FONDO apuntando a una carpeta, deja
    /// junto a cada JPEG su versión en blanco y transparente, y cuánto tardó.
    /// </summary>
    [Fact]
    public void Fotos_para_revisar_a_ojo()
    {
        var carpeta = Environment.GetEnvironmentVariable("TPV_FOTOS_FONDO");
        if (string.IsNullOrEmpty(carpeta) || !Directory.Exists(carpeta))
            return;
        var salida = Directory.CreateDirectory(Path.Combine(carpeta, "salida")).FullName;
        foreach (var (afinar, sufijo) in new[] { (false, "antes"), (true, "fina") })
        {
            using var quitar = new QuitarFondo { AfinarLaOrilla = afinar };
            foreach (var archivo in Directory.GetFiles(carpeta, "*.jpg"))
            {
                using var foto = quitar.Procesar(File.ReadAllBytes(archivo))!;
                var nombre = Path.GetFileNameWithoutExtension(archivo);
                var reloj = System.Diagnostics.Stopwatch.StartNew();
                File.WriteAllBytes(Path.Combine(salida, $"{nombre}-{sufijo}-blanco.png"), foto.Png(new AjustesDeQuitarFondo()));
                var componer = reloj.Elapsed;
                File.WriteAllBytes(Path.Combine(salida, $"{nombre}-{sufijo}-azul.png"), foto.Png(new AjustesDeQuitarFondo { Fondo = FondoNuevo.Azul }));
                File.AppendAllText(Path.Combine(salida, "tiempos.txt"),
                    $"{nombre} {sufijo}: {foto.AnchoPx}×{foto.AltoPx}, modelo {foto.Tardo.TotalMilliseconds:0} ms, componer {componer.TotalMilliseconds:0} ms, cobertura {foto.Cobertura:P0}, pico {System.Diagnostics.Process.GetCurrentProcess().PeakWorkingSet64 / 1048576} MB\n");
            }
        }
    }

    // ── Dibujos para probar ──

    private static byte[] FondoDe(SKBitmap foto, byte[] mascara, AjustesDeQuitarFondo ajustes) => Fondo.Componer(foto, mascara, ajustes);

    private static SKBitmap Leer(byte[] png) => ImagenesDePrueba.Leer(png);

    /// <summary>Una pared verde con una «persona» roja en medio (lo que tape la máscara de <see cref="Cuadro"/> en las pruebas).</summary>
    private static SKBitmap Pared(int ancho, int alto)
    {
        var foto = new SKBitmap(new SKImageInfo(ancho, alto, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        using var lienzo = new SKCanvas(foto);
        lienzo.Clear(new SKColor(40, 160, 60));
        using var rojo = new SKPaint { Color = new SKColor(200, 30, 30) };
        lienzo.DrawRect(ancho * 0.2f, alto * 0.2f, ancho * 0.6f, alto * 0.8f, rojo);
        return foto;
    }

    private static byte[] Cuadro(int ancho, int alto, int x0, int y0, int x1, int y1)
    {
        var alfa = new byte[ancho * alto];
        for (var y = y0; y < y1; y++)
            for (var x = x0; x < x1; x++)
                alfa[y * ancho + x] = 255;
        return alfa;
    }

    private static void Pintar(byte[] alfa, int ancho, int x0, int y0, int x1, int y1)
    {
        for (var y = y0; y < y1; y++)
            for (var x = x0; x < x1; x++)
                alfa[y * ancho + x] = 255;
    }

    /// <summary>Persona a la izquierda, fondo a la derecha, y en medio una orilla de 80 px que va de una a otro.</summary>
    private static byte[] Rampa(int ancho, int alto)
    {
        var alfa = new byte[ancho * alto];
        for (var y = 0; y < alto; y++)
            for (var x = 0; x < ancho; x++)
                alfa[y * ancho + x] = (byte)Math.Clamp(255 - (x - 60) * 255 / 80, 0, 255);
        return alfa;
    }
}
