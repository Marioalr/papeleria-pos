using System.Text.RegularExpressions;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Nucleo.Imagenes;
using PapeleriaPos.Pruebas.Impresion;
using SkiaSharp;

namespace PapeleriaPos.Pruebas.Interfaz;

/// <summary>Lo que se junta en «Juntar imágenes para Word», sin Windows: sin repetir, lo que no es imagen no cuenta, y los 15 minutos.</summary>
public class JuntaDeImagenesTests
{
    private static readonly DateTimeOffset Ahora = new(2026, 11, 28, 12, 0, 0, TimeSpan.FromHours(-6));

    [Fact]
    public void Solo_mientras_junta_entran_las_imagenes_y_la_misma_cuenta_una_vez()
    {
        var junta = new JuntaDeImagenes(new AjustesDeJuntarImagenes());
        var foto = ImagenesDePrueba.Foto(300, 600);
        Assert.Equal(LoQueSeCopio.NoEsImagen, junta.Agregar(foto, Ahora));

        junta.Empezar(Ahora);
        Assert.Equal(LoQueSeCopio.Nueva, junta.Agregar(foto, Ahora));
        Assert.Equal(LoQueSeCopio.Repetida, junta.Agregar(foto.ToArray(), Ahora));
        Assert.Equal(LoQueSeCopio.NoEsImagen, junta.Agregar("un nombre"u8.ToArray(), Ahora));
        Assert.Equal(LoQueSeCopio.Nueva, junta.Agregar(ImagenesDePrueba.Foto(301, 600, SKEncodedImageFormat.Png), Ahora));
        Assert.Equal(2, junta.Imagenes.Count);
        Assert.Equal(1, junta.Repetidas);
        Assert.Same(foto, junta.Imagenes[0].Datos);
    }

    [Fact]
    public void Terminar_sin_nada_no_abre_la_ventanita()
    {
        var junta = new JuntaDeImagenes(new AjustesDeJuntarImagenes());
        junta.Empezar(Ahora);
        Assert.False(junta.Terminar(Ahora));
        Assert.Equal(EstadoDeLaJunta.Nada, junta.Estado);
    }

    [Fact]
    public void Para_word_respeta_el_orden_los_giros_y_guarda_los_ajustes()
    {
        var junta = new JuntaDeImagenes(new AjustesDeJuntarImagenes());
        junta.Empezar(Ahora);
        junta.Agregar(ImagenesDePrueba.Foto(400, 800), Ahora);
        junta.Agregar(ImagenesDePrueba.Foto(800, 400, SKEncodedImageFormat.Png), Ahora);
        Assert.True(junta.Terminar(Ahora));
        var vista = junta.Vista(0);
        Assert.StartsWith("data:image/jpeg;base64,", vista.Miniatura);
        Assert.Equal((400, 800), (vista.AnchoPx, vista.AltoPx));

        var ajustes = new AjustesDeJuntarImagenes { Alto = 4 };
        var rtf = junta.ParaWord([new ImagenOrdenada(1, 0), new ImagenOrdenada(0, 90)], ajustes, conHoja: false, Ahora)!;
        // La segunda (800×400) va primero, como estaba; la primera, girada: 800×400 en PNG. Las dos de 4 cm de alto: 8 cm de ancho.
        var picts = Regex.Matches(rtf, @"\\pict\\(png|jpeg)blip\\picw(\d+)\\pich(\d+)\\picwgoal(\d+)\\pichgoal(\d+)");
        Assert.Equal(["png", "png"], picts.Select(m => m.Groups[1].Value));
        Assert.All(picts, m => Assert.Equal(("800", "400", "4535", "2268"), (m.Groups[2].Value, m.Groups[3].Value, m.Groups[4].Value, m.Groups[5].Value)));
        Assert.Equal(EstadoDeLaJunta.Copiadas, junta.Estado);
        Assert.Equal(ajustes, junta.Ajustes);
        Assert.Equal(2, junta.Orden!.Count);
        Assert.Null(junta.ParaWord([new ImagenOrdenada(0, 0)], ajustes with { Alto = 0 }, false, Ahora));
    }

    [Fact]
    public void La_que_va_sin_fondo_se_cambia_por_su_png_al_copiar()
    {
        var junta = new JuntaDeImagenes(new AjustesDeJuntarImagenes());
        junta.Empezar(Ahora);
        junta.Agregar(ImagenesDePrueba.Foto(400, 800), Ahora); // JPEG
        Assert.True(junta.Terminar(Ahora));
        var sinFondo = ImagenesDePrueba.Foto(400, 800, SKEncodedImageFormat.Png);
        Assert.NotNull(junta.PonerSinFondo(0, sinFondo));
        Assert.Null(junta.PonerSinFondo(5, sinFondo));

        var ajustes = new AjustesDeJuntarImagenes { Alto = 4 };
        Assert.Contains(@"\jpegblip", junta.ParaWord([new ImagenOrdenada(0, 0)], ajustes, false, Ahora));
        Assert.Contains(@"\pngblip", junta.ParaWord([new ImagenOrdenada(0, 0, SinFondo: true)], ajustes, false, Ahora));
        junta.Borrar();
        junta.Empezar(Ahora);
        junta.Agregar(ImagenesDePrueba.Foto(400, 800), Ahora);
        junta.Terminar(Ahora);
        // Lo de antes se borró: sin su PNG, va la que llegó.
        Assert.Contains(@"\jpegblip", junta.ParaWord([new ImagenOrdenada(0, 0, SinFondo: true)], ajustes, false, Ahora));
    }

    [Fact]
    public void Se_vence_a_los_15_minutos_sin_copiar_o_despues_de_copiar()
    {
        var junta = new JuntaDeImagenes(new AjustesDeJuntarImagenes());
        junta.Empezar(Ahora);
        junta.Agregar(ImagenesDePrueba.Foto(100, 100), Ahora.AddMinutes(5));
        Assert.False(junta.Vencida(Ahora.AddMinutes(19)));
        Assert.True(junta.Vencida(Ahora.AddMinutes(20)));

        junta.Terminar(Ahora.AddMinutes(6));
        junta.ParaWord([new ImagenOrdenada(0, 0)], junta.Ajustes, false, Ahora.AddMinutes(7));
        Assert.False(junta.Vencida(Ahora.AddMinutes(21)));
        Assert.True(junta.Vencida(Ahora.AddMinutes(22)));
        junta.Borrar();
        Assert.Empty(junta.Imagenes);
        Assert.False(junta.Vencida(Ahora.AddDays(1)));
    }

    [Fact]
    public void Juntar_mas_sigue_sobre_las_mismas_con_su_orden()
    {
        var junta = new JuntaDeImagenes(new AjustesDeJuntarImagenes());
        junta.Empezar(Ahora);
        junta.Agregar(ImagenesDePrueba.Foto(100, 100), Ahora);
        junta.Terminar(Ahora);
        junta.Seguir([new ImagenOrdenada(0, 180)], new AjustesDeJuntarImagenes { Ancho = 3, Modo = ModoDelTamano.Ancho }, Ahora);
        Assert.Equal(EstadoDeLaJunta.Juntando, junta.Estado);
        Assert.Equal(LoQueSeCopio.Nueva, junta.Agregar(ImagenesDePrueba.Foto(120, 100), Ahora));
        Assert.Equal(2, junta.Imagenes.Count);
        Assert.Equal(180, junta.Orden![0].Giro);
        Assert.Equal("2 imágenes · ancho 3 cm", JuntaDeImagenes.Resumen(2, junta.Ajustes));
    }

    [Fact]
    public void Por_hoja_gira_en_word_la_que_sale_mas_grande_girada()
    {
        var junta = new JuntaDeImagenes(new AjustesDeJuntarImagenes());
        junta.Empezar(Ahora);
        junta.Agregar(ImagenesDePrueba.Foto(800, 400, SKEncodedImageFormat.Png), Ahora);
        Assert.True(junta.Terminar(Ahora));
        var ajustes = new AjustesDeJuntarImagenes { Modo = ModoDelTamano.PorHoja, PorHoja = 1 };
        var picts = Regex.Matches(junta.ParaWord([new ImagenOrdenada(0, 0)], ajustes, conHoja: true, Ahora)!, @"\\picw(\d+)\\pich(\d+)");
        Assert.Equal(("400", "800"), (picts[0].Groups[1].Value, picts[0].Groups[2].Value));
        // Sin «Girar», va como está.
        picts = Regex.Matches(junta.ParaWord([new ImagenOrdenada(0, 0)], ajustes with { Girar = false }, conHoja: true, Ahora)!, @"\\picw(\d+)\\pich(\d+)");
        Assert.Equal(("800", "400"), (picts[0].Groups[1].Value, picts[0].Groups[2].Value));
    }

    [Fact]
    public void Cerrar_la_ventanita_despues_de_copiar_vuelve_a_contar_los_15_minutos()
    {
        var junta = new JuntaDeImagenes(new AjustesDeJuntarImagenes());
        junta.Empezar(Ahora);
        junta.Agregar(ImagenesDePrueba.Foto(400, 800), Ahora);
        Assert.True(junta.Terminar(Ahora));
        Assert.NotNull(junta.ParaWord([new ImagenOrdenada(0, 0)], new AjustesDeJuntarImagenes(), false, Ahora));
        // Se volvió a abrir y se dejó minimizada media hora: al cerrarla, cuentan desde ahí.
        junta.Dejar(Ahora.AddMinutes(30));
        Assert.False(junta.Vencida(Ahora.AddMinutes(31)));
    }

    [Fact]
    public void En_capturas_cada_captura_lleva_su_recorte_y_en_word_va_con_piccrop()
    {
        var junta = new JuntaDeImagenes(new AjustesDeJuntarImagenes());
        junta.Empezar(Ahora, capturas: true, new AjustesDeJuntarImagenes { Modo = ModoDelTamano.Ancho, Ancho = 6 });
        Assert.True(junta.SonCapturas);
        Assert.Equal(6, junta.Ajustes.Ancho);
        var (captura, _) = CapturasDePrueba.Captura(CapturasDePrueba.Caso.VisorDePdf);
        junta.Agregar(captura, Ahora);
        junta.Agregar(ImagenesDePrueba.Foto(1600, 1200), Ahora);
        Assert.True(junta.Terminar(Ahora));
        var vista = junta.Vista(0);
        Assert.NotNull(vista.Recorte);
        Assert.NotNull(vista.MiniaturaRecortada);
        Assert.Contains("fondo alrededor", vista.Quitado);
        Assert.Null(junta.Vista(1).Recorte);

        var rtf = junta.ParaWord([new ImagenOrdenada(0, 0), new ImagenOrdenada(1, 0)], junta.Ajustes, conHoja: false, Ahora)!;
        Assert.Single(Regex.Matches(rtf, @"\\piccropl"));
        // Con X va completa.
        var completa = junta.ParaWord([new ImagenOrdenada(0, 0, SinRecorte: true)], junta.Ajustes, conHoja: false, Ahora)!;
        Assert.DoesNotContain(@"\piccrop", completa);
        // Girada a la derecha, el recorte se gira con ella: lo que se quitaba arriba se quita a la derecha.
        double Parte(string rtf, string cual, string goal) =>
            double.Parse(Regex.Match(rtf, $@"\\{cual}(\d+)").Groups[1].Value) / double.Parse(Regex.Match(rtf, $@"\\{goal}(\d+)").Groups[1].Value);
        var derecha = junta.ParaWord([new ImagenOrdenada(0, 0)], junta.Ajustes, conHoja: false, Ahora)!;
        var girada = junta.ParaWord([new ImagenOrdenada(0, 90)], junta.Ajustes, conHoja: false, Ahora)!;
        Assert.Equal(Parte(derecha, "piccropt", "pichgoal"), Parte(girada, "piccropr", "picwgoal"), 2);
        Assert.Equal(Parte(derecha, "piccropb", "pichgoal"), Parte(girada, "piccropl", "picwgoal"), 2);
    }

    [Fact]
    public void Juntar_imagenes_no_recorta_aunque_sean_capturas()
    {
        var junta = new JuntaDeImagenes(new AjustesDeJuntarImagenes());
        junta.Empezar(Ahora);
        junta.Agregar(CapturasDePrueba.Captura(CapturasDePrueba.Caso.Chat).Jpeg, Ahora);
        Assert.True(junta.Terminar(Ahora));
        Assert.Null(junta.Vista(0).Recorte);
        Assert.DoesNotContain(@"\piccrop", junta.ParaWord([new ImagenOrdenada(0, 0)], junta.Ajustes, false, Ahora));
    }

    [Fact]
    public void Despues_de_borrar_un_recorte_de_lo_de_antes_no_queda_en_lo_nuevo()
    {
        var junta = new JuntaDeImagenes(new AjustesDeJuntarImagenes());
        junta.Empezar(Ahora, capturas: true);
        junta.Agregar(CapturasDePrueba.Captura(CapturasDePrueba.Caso.VisorDePdf).Jpeg, Ahora);
        Assert.NotNull(junta.Recorte(0));
        junta.Borrar();
        // Lo que pidiera una tarea vieja ya no encuentra imagen (ni truena).
        Assert.Null(junta.Recorte(0));
        junta.Empezar(Ahora, capturas: true);
        junta.Agregar(CapturasDePrueba.Captura(CapturasDePrueba.Caso.Chat).Jpeg, Ahora);
        Assert.Contains("barras de abajo", junta.Recorte(0)!.Resumen);
        Assert.InRange(junta.Recorte(0)!.Rectangulo.Y, 660, 720);
    }
}
