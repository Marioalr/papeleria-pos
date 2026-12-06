using System.Diagnostics;
using System.Text.RegularExpressions;
using PapeleriaPos.Impresion;
using PapeleriaPos.Nucleo.Imagenes;
using SkiaSharp;
using Xunit.Abstractions;
using static PapeleriaPos.Pruebas.Impresion.FotosDeDocumentoDePrueba;

namespace PapeleriaPos.Pruebas.Impresion;

/// <summary>
/// «Mejorar documentos» (docs/propuestas/mejorar-documentos.md), con fotos e imágenes dibujadas (<see cref="FotosDeDocumentoDePrueba"/>):
/// lo que es foto de una hoja se endereza, se pone al derecho, se recorta y se aclara; lo demás no se toca y va con sus mismos bytes (C1);
/// sin margen de confianza no se voltea (C2); sin mesa en los cuatro lados no se recorta (C3).
/// </summary>
public class MejorarDocumentosTests(ITestOutputHelper salida)
{
    private AnalisisDeFoto? Analizar(byte[] datos, string nombre)
    {
        var imagen = ImagenesJuntadas.Preparar(datos)!;
        var reloj = Stopwatch.StartNew();
        var analisis = DocumentosEnFoto.Analizar(imagen);
        salida.WriteLine($"{nombre}: {analisis?.Camino} {analisis?.Resumen ?? "no se toca"} ({reloj.ElapsedMilliseconds} ms)");
        return analisis;
    }

    /// <summary>Que lo que se hizo deje la hoja derecha: el enderezado, el giro y lo que estaba girada suman una vuelta completa.</summary>
    private static void QuedaDerecha(AnalisisDeFoto a, double gradosDeLaFoto)
    {
        var total = ((a.Grados + a.Giro + gradosDeLaFoto) % 360 + 360) % 360;
        Assert.True(Math.Min(total, 360 - total) <= 1, $"Queda girada {total:0.#}°: {a.Resumen}");
    }

    public static TheoryData<string, double, int> Fotos => new()
    {
        { "chueca", 7, 0 },
        { "chueca al otro lado", -4, 0 },
        { "de lado", 93, 0 },
        { "de lado al otro lado", -88, 0 },
        { "de cabeza", 182, 0 },
        { "oscura", 6, 1 },
        { "con grano", -6, 4 },
        { "luz amarilla", -5, 2 },
        { "cámara mala", 178, 3 },
    };

    private static Camara CamaraDe(int cual) => cual switch
    {
        1 => new Camara { Luz = 0.35, Ruido = 6 },
        2 => new Camara { Luz = 0.8, Tinte = (1, 0.85, 0.55), Ruido = 3 },
        4 => new Camara { Ruido = 9, Borroso = 0 },
        3 => new Camara { Luz = 0.6, Ruido = 10, Borroso = 1.6f, Calidad = 45, Ancho = 600, Alto = 800 },
        _ => new Camara(),
    };

    [Theory]
    [MemberData(nameof(Fotos))]
    public void La_foto_de_una_hoja_queda_derecha_recortada_y_aclarada(string nombre, double grados, int camara)
    {
        using var hoja = Hoja(sello: true);
        var a = Analizar(Foto(hoja, grados, CamaraDe(camara)), nombre);
        Assert.NotNull(a);
        Assert.Equal(CaminoDeLaMejora.HojaConMesa, a.Camino);
        if (camara == 3 && a.Giro == 0)
            // Con una cámara mala y chica las letras miden unos pocos píxeles: sin margen de confianza no se voltea (C2); la endereza y
            // R la pone al derecho.
            QuedaDerecha(a with { Giro = 180 }, grados);
        else
            QuedaDerecha(a, grados);
        Assert.NotNull(a.Hoja);
        Assert.NotEqual(DefectosDeLaFoto.Ninguno, a.Defectos);
        if (camara == 1) Assert.True(a.Defectos.HasFlag(DefectosDeLaFoto.Oscura), a.Resumen);
        if (camara == 2) Assert.True(a.Defectos.HasFlag(DefectosDeLaFoto.Tono), a.Resumen);
        if (camara == 3) Assert.True(a.Defectos.HasFlag(DefectosDeLaFoto.Oscura), a.Resumen);
        if (camara == 4) Assert.True(a.Defectos.HasFlag(DefectosDeLaFoto.Grano), a.Resumen);
    }

    [Theory]
    [InlineData(Digital.PaginaLimpia)]
    [InlineData(Digital.Dibujo)]
    [InlineData(Digital.Invitacion)]
    [InlineData(Digital.Recibo)]
    [InlineData(Digital.TablaAcostada)]
    [InlineData(Digital.FondoDeSeguridad)]
    [InlineData(Digital.VolantePastel)]
    [InlineData(Digital.InvitacionKraft)]
    [InlineData(Digital.PaginaGris)]
    [InlineData(Digital.FormularioRosa)]
    [InlineData(Digital.ComprobanteDeTransferencia)]
    [InlineData(Digital.TarjetaGrisSobreVerde)]
    [InlineData(Digital.TarjetaKraftSobreNegro)]
    public void Lo_que_no_es_foto_de_una_hoja_no_se_toca_y_va_con_los_mismos_bytes(Digital cual)
    {
        var datos = DeWhatsApp(cual);
        var imagen = ImagenesJuntadas.Preparar(datos)!;
        Assert.Null(Analizar(datos, cual.ToString()));
        Assert.Equal(datos, ImagenesJuntadas.ComoVa(imagen, 0, gris: false).Datos);
    }

    // La invitación kraft y la página gris fotografiadas no se encuentran: el kraft es del tono de la mesa de prueba y el gris, con
    // sombra, no se separa de ella; tampoco la hoja gris de la tarjeta gris (R3). Es el mismo límite que la mesa clara
    // (docs/propuestas/mejorar-documentos.md, «Dónde se queda corto»): se quedan sin tocar, que es el lado seguro.
    [Theory]
    [InlineData(Digital.VolantePastel)]
    [InlineData(Digital.FormularioRosa)]
    public void El_mismo_diseno_fotografiado_chueco_y_con_sombra_si_se_mejora(Digital cual)
    {
        using var diseno = Diseno(cual);
        var a = Analizar(Foto(diseno, -6, new Camara { Sombra = 0.5 }), cual + " fotografiado");
        Assert.NotNull(a);
        QuedaDerecha(a, -6);
    }

    [Fact]
    public void Un_JPEG_con_giro_en_el_EXIF_sale_derecho_y_en_JPEG()
    {
        using var hoja = Hoja();
        var datos = ConGiroEnElExif(Foto(hoja, 7));
        var imagen = ImagenesJuntadas.Preparar(datos)!;
        // Preparar ya la dejó derecha (PNG, de pie): lo que no se mejora sigue como hoy.
        Assert.Equal(FormatoDeImagen.Png, imagen.Formato);
        Assert.True(imagen.LlegoEnJpeg);
        Assert.True(imagen.AltoPx > imagen.AnchoPx);
        var a = DocumentosEnFoto.Analizar(imagen)!;
        QuedaDerecha(a, 7);
        var mejorada = DocumentosEnFoto.Mejorar(imagen, a);
        Assert.Equal(FormatoDeImagen.Jpeg, mejorada.Imagen.Formato);
        Assert.Equal(SKEncodedImageFormat.Jpeg, SKCodec.Create(new MemoryStream(mejorada.Imagen.Datos)).EncodedFormat);
        Assert.True(mejorada.Imagen.AltoPx > mejorada.Imagen.AnchoPx);
    }

    [Theory]
    [InlineData(CapturasDePrueba.Caso.VisorDePdf)]
    [InlineData(CapturasDePrueba.Caso.PaginaWeb)]
    [InlineData(CapturasDePrueba.Caso.VisorDeFotos)]
    [InlineData(CapturasDePrueba.Caso.Chat)]
    [InlineData(CapturasDePrueba.Caso.YaRecortada)]
    [InlineData(CapturasDePrueba.Caso.FotoAltaConTextura)]
    public void Las_capturas_no_se_mejoran(CapturasDePrueba.Caso caso) =>
        Assert.Null(Analizar(CapturasDePrueba.Captura(caso).Jpeg, caso.ToString()));

    [Fact]
    public void Una_hoja_bien_fotografiada_que_llena_la_foto_no_se_toca()
    {
        using var hoja = Hoja();
        Assert.Null(Analizar(FotoLlena(hoja, new Camara { Sombra = 1, Ruido = 0, Ancho = 1200, Alto = 1553 }), "llena y limpia"));
    }

    [Fact]
    public void Una_hoja_que_llena_la_foto_pero_con_sombra_se_aclara_sin_recortar()
    {
        using var hoja = Hoja();
        var a = Analizar(FotoLlena(hoja, new Camara { Sombra = 0.5, Ancho = 1200, Alto = 1553 }), "llena con sombra");
        Assert.NotNull(a);
        Assert.Equal(CaminoDeLaMejora.PapelConTinta, a.Camino);
        Assert.Null(a.Hoja);
        Assert.Equal(0, a.Giro);
        Assert.True(a.Defectos.HasFlag(DefectosDeLaFoto.Sombra), a.Resumen);
    }

    public static TheoryData<string, Contenido, AlineacionDelTexto, bool> SinVoltear => new()
    {
        { "alineado a la derecha", Contenido.Parrafos, AlineacionDelTexto.Derecha, false },
        { "justificado", Contenido.Parrafos, AlineacionDelTexto.Justificado, false },
        { "centrado", Contenido.Parrafos, AlineacionDelTexto.Centrado, false },
        { "tabla", Contenido.Tabla, AlineacionDelTexto.Izquierda, false },
        { "formulario", Contenido.Formulario, AlineacionDelTexto.Izquierda, false },
        { "con encabezado de color", Contenido.Parrafos, AlineacionDelTexto.Izquierda, true },
    };

    [Theory]
    [MemberData(nameof(SinVoltear))]
    public void Sin_margen_de_confianza_no_se_voltea(string nombre, Contenido contenido, AlineacionDelTexto alineacion, bool encabezado)
    {
        using var hoja = Hoja(contenido, alineacion, encabezado);
        // Derecha: no se voltea por error.
        var derecha = Analizar(Foto(hoja, 4), nombre);
        Assert.True(derecha is null || derecha.Giro == 0, derecha?.Resumen);
        // De cabeza: si no hay las dos señales, se queda como llegó (R la arregla); si las hay, queda derecha.
        var deCabeza = Analizar(Foto(hoja, 184), nombre + " de cabeza");
        Assert.True(deCabeza is null || deCabeza.Giro is 0 or 180, deCabeza?.Resumen);
    }

    [Fact]
    public void Una_credencial_fotografiada_no_se_voltea()
    {
        using var credencial = Credencial();
        var a = Analizar(Foto(credencial, 3, new Camara { Escala = 0.3 }), "credencial");
        Assert.True(a is null || a.Giro == 0, a?.Resumen);
    }

    [Fact]
    public void Una_hoja_con_encabezado_de_color_que_toca_la_mesa_no_se_recorta()
    {
        using var hoja = Hoja(encabezado: true, encabezadoHastaLaOrilla: true);
        var a = Analizar(Foto(hoja, 5), "encabezado hasta la orilla");
        Assert.True(a?.Hoja is null, a?.Resumen);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(90)]
    [InlineData(270)]
    public void A_word_va_la_hoja_con_su_margen_y_el_rectangulo_cuadra_con_R(int r)
    {
        using var hoja = Hoja();
        var datos = Foto(hoja, 7);
        var imagen = ImagenesJuntadas.Preparar(datos)!;
        var a = DocumentosEnFoto.Analizar(imagen)!;
        var mejorada = DocumentosEnFoto.Mejorar(imagen, a, r);
        var sinGiro = DocumentosEnFoto.Mejorar(imagen, a);
        var hojaR = mejorada.Hoja!.Value;
        Assert.Equal(FormatoDeImagen.Jpeg, mejorada.Imagen.Formato);
        // Con R, el rectángulo es el de sin R, girado igual que la imagen.
        Assert.Equal(sinGiro.Hoja!.Value.Girado(r, sinGiro.Imagen.AnchoPx, sinGiro.Imagen.AltoPx), hojaR);
        // El margen: el 6 % del lado largo de la foto, de cada lado.
        var margen = (int)Math.Round(DocumentosEnFoto.Margen * Math.Max(imagen.AnchoPx, imagen.AltoPx));
        Assert.Equal(sinGiro.Hoja!.Value.X, margen);
        // La hoja, en proporción carta (con la orilla de mesa quitada), de pie sin R.
        Assert.InRange(sinGiro.Hoja.Value.Alto / (double)sinGiro.Hoja.Value.Ancho, 1.24, 1.36);
        using var leida = SKBitmap.Decode(mejorada.Imagen.Datos);
        Assert.Equal((mejorada.Imagen.AnchoPx, mejorada.Imagen.AltoPx), (leida.Width, leida.Height));
        // Dentro de la hoja, el papel ya blanco; en el margen, la mesa sin aclarar (oscura).
        Assert.True(Brillo(leida, hojaR.X + hojaR.Ancho / 2, hojaR.Y + hojaR.Alto / 2, 40) > 200);
        // En Word: la imagen con el recorte (\piccrop) y del tamaño que pidió el acomodo.
        var acomodo = AcomodoDeImagenes.Acomodar([new ImagenPorAcomodar(hojaR.Ancho, hojaR.Alto)], PapeleriaPos.Nucleo.Imagenes.Hoja.Carta, ModoDelTamano.Ancho, 15, 0.3)!;
        var rtf = DocumentoParaWord.Rtf([mejorada.Imagen], acomodo, 0.3, false, null, recortes: [hojaR]);
        var m = Regex.Match(rtf, @"\\jpegblip\\picw(\d+)\\pich(\d+)\\picwgoal(\d+)\\pichgoal(\d+)\\piccropl(\d+)\\piccropr(\d+)\\piccropt(\d+)\\piccropb(\d+)");
        Assert.True(m.Success);
        int V(int g) => int.Parse(m.Groups[g].Value);
        Assert.Equal(DocumentoParaWord.Tw(15), V(3) - V(5) - V(6));
        Assert.True(V(4) <= DocumentoParaWord.TopeDeWord);
    }

    [Fact]
    public void El_margen_no_se_aclara_y_las_esquinas_van_blancas()
    {
        using var hoja = Hoja();
        var imagen = ImagenesJuntadas.Preparar(Foto(hoja, 7, new Camara { Sombra = 0.5 }))!;
        var a = DocumentosEnFoto.Analizar(imagen)!;
        var mejorada = DocumentosEnFoto.Mejorar(imagen, a);
        var h = mejorada.Hoja!.Value;
        using var leida = SKBitmap.Decode(mejorada.Imagen.Datos);
        // La mesa del margen, a media altura a la izquierda: oscura como en la foto.
        Assert.True(Brillo(leida, h.X / 2, h.Y + h.Alto / 2, 4) < 140);
        // Lo de la hoja cerca de esa orilla (donde había más sombra): blanco.
        Assert.True(Brillo(leida, h.X + 30, h.Y + h.Alto / 2 + 15, 6) > 200);
    }

    [Fact]
    public void Sin_recorte_enderezada_las_esquinas_van_blancas()
    {
        using var hoja = Hoja();
        // De cerca, sin orillas de hoja, chueca y con sombra: camino B, sin recorte.
        var datos = FotoLlena(hoja, new Camara { Sombra = 0.5, Ancho = 1200, Alto = 1553 });
        using var derecha = SKBitmap.Decode(datos);
        using var chueca = new SKBitmap(derecha.Info);
        using (var c = new SKCanvas(chueca))
        {
            c.Clear(new SKColor(250, 249, 245));
            c.Translate(600, 776);
            c.RotateDegrees(5);
            c.Scale(1.15f);
            c.Translate(-600, -776);
            c.DrawBitmap(derecha, 0, 0);
        }
        var imagen = ImagenesJuntadas.Preparar(Codificar(chueca, SKEncodedImageFormat.Jpeg))!;
        var a = DocumentosEnFoto.Analizar(imagen)!;
        salida.WriteLine(a.Resumen);
        Assert.Equal(CaminoDeLaMejora.PapelConTinta, a.Camino);
        Assert.InRange(a.Grados, -6, -4);
        var mejorada = DocumentosEnFoto.Mejorar(imagen, a);
        Assert.Null(mejorada.Hoja);
        using var leida = SKBitmap.Decode(mejorada.Imagen.Datos);
        Assert.True(leida.Width > imagen.AnchoPx && leida.Height > imagen.AltoPx);
        Assert.True(Brillo(leida, 2, 2, 1) > 245);
    }

    [Fact]
    public void Con_PNG_sale_PNG_y_en_gris_si_se_pide()
    {
        using var hoja = Hoja();
        using var foto = SKBitmap.Decode(Foto(hoja, 6));
        var imagen = ImagenesJuntadas.Preparar(Codificar(foto, SKEncodedImageFormat.Png))!;
        var a = DocumentosEnFoto.Analizar(imagen)!;
        var mejorada = DocumentosEnFoto.Mejorar(imagen, a, gris: true);
        Assert.Equal(FormatoDeImagen.Png, mejorada.Imagen.Formato);
        Assert.Equal(imagen.Huella, mejorada.Imagen.Huella);
        using var leida = SKBitmap.Decode(mejorada.Imagen.Datos);
        var color = leida.GetPixel(mejorada.Hoja!.Value.X + 50, mejorada.Hoja.Value.Y + 50);
        Assert.Equal(color.Red, color.Green);
        Assert.Equal(color.Green, color.Blue);
    }

    [Fact]
    public void Lo_que_pasa_de_25_megapixeles_va_como_llego()
    {
        var imagen = new ImagenJuntada([], FormatoDeImagen.Jpeg, 6000, 4500, "x");
        Assert.Null(DocumentosEnFoto.Analizar(imagen));
    }

    [Theory]
    [InlineData("de WhatsApp", 1200, 1600)]
    [InlineData("de 12 MP", 3000, 4000)]
    public void El_tiempo_y_la_memoria(string nombre, int ancho, int alto)
    {
        using var hoja = Hoja();
        var datos = Foto(hoja, 7, new Camara { Ancho = ancho, Alto = alto, Luz = 0.5, Ruido = 4 });
        var imagen = ImagenesJuntadas.Preparar(datos)!;
        GC.Collect();
        var antes = GC.GetAllocatedBytesForCurrentThread();
        var reloj = Stopwatch.StartNew();
        var a = DocumentosEnFoto.Analizar(imagen)!;
        var analizar = reloj.ElapsedMilliseconds;
        var mejorada = DocumentosEnFoto.Mejorar(imagen, a);
        var total = reloj.ElapsedMilliseconds;
        var gestionada = (GC.GetAllocatedBytesForCurrentThread() - antes) / 1e6;
        // Los mapas de bits de Skia (fuera del recolector): la foto leída y la de salida, 4 bytes por píxel.
        var mapas = 4.0 * (imagen.AnchoPx * (long)imagen.AltoPx + mejorada.Imagen.AnchoPx * (long)mejorada.Imagen.AltoPx) / 1e6;
        salida.WriteLine($"{nombre}: {a.Resumen}. Analizar {analizar} ms, mejorar {total - analizar} ms. Llegó {datos.Length / 1e6:0.00} MB, " +
            $"va {mejorada.Imagen.Datos.Length / 1e6:0.00} MB ({mejorada.Imagen.AnchoPx}×{mejorada.Imagen.AltoPx}). Memoria: {gestionada:0} MB " +
            $"pedidos en .NET (no todos a la vez) y {mapas:0} MB en los dos mapas de bits.");
        Assert.Equal(FormatoDeImagen.Jpeg, mejorada.Imagen.Formato);
        // Para verlas a ojo: PRUEBAS_GUARDAR_IMAGENES=<carpeta>.
        if (Environment.GetEnvironmentVariable("PRUEBAS_GUARDAR_IMAGENES") is { Length: > 0 } carpeta)
        {
            File.WriteAllBytes(Path.Combine(carpeta, $"{ancho}-antes.jpg"), datos);
            File.WriteAllBytes(Path.Combine(carpeta, $"{ancho}-despues.jpg"), mejorada.Imagen.Datos);
        }
    }

    private static double Brillo(SKBitmap mapa, int cx, int cy, int radio)
    {
        double suma = 0;
        var cuantos = 0;
        for (var y = cy - radio; y <= cy + radio; y++)
            for (var x = cx - radio; x <= cx + radio; x++)
            {
                var c = mapa.GetPixel(Math.Clamp(x, 0, mapa.Width - 1), Math.Clamp(y, 0, mapa.Height - 1));
                suma += c.Red * 0.299 + c.Green * 0.587 + c.Blue * 0.114;
                cuantos++;
            }
        return suma / cuantos;
    }
}
