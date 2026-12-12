using PapeleriaPos.Nucleo.Imagenes;

namespace PapeleriaPos.Pruebas.Nucleo;

/// <summary>
/// El acomodo de «Juntar imágenes para Word» (docs/propuestas/juntar-imagenes.md): renglones de izquierda a derecha, a la siguiente hoja
/// cuando no cabe el renglón, y en «En hojas» el alto más grande con el que caben.
/// </summary>
public class AcomodoDeImagenesTests
{
    private static readonly Hoja Carta = Hoja.Carta; // 15.59 × 22.94 cm útiles

    private static List<ImagenPorAcomodar> Iguales(int cuantas, int ancho, int alto) =>
        Enumerable.Range(0, cuantas).Select(_ => new ImagenPorAcomodar(ancho, alto)).ToList();

    [Fact]
    public void Carta_con_los_margenes_de_Word_deja_15_59_por_22_94()
    {
        Assert.Equal(15.59, Carta.AnchoUtil, 2);
        Assert.Equal(22.94, Carta.AltoUtil, 2);
        var horizontal = Hoja.De(TamanoDeHoja.Carta, horizontal: true, 2.5, 2.5, 3, 3);
        Assert.Equal(27.94 - 6, horizontal.AnchoUtil, 2);
    }

    [Fact]
    public void En_alto_todas_salen_del_mismo_alto_y_el_ancho_sale_de_cada_una()
    {
        var a = AcomodoDeImagenes.Acomodar([new(1000, 2000), new(2000, 1000)], Carta, ModoDelTamano.Alto, 5, 0.3)!;
        Assert.All(a.Piezas, p => Assert.Equal(5, p.Alto, 6));
        Assert.Equal(2.5, a.Piezas[0].Ancho, 6);
        Assert.Equal(10, a.Piezas[1].Ancho, 6);
        Assert.Equal(2.8, a.Piezas[1].X, 6);
        Assert.Equal(0, a.Piezas[1].Renglon);
    }

    [Fact]
    public void Pasa_al_siguiente_renglon_cuando_ya_no_cabe_a_lo_ancho()
    {
        // 4 cm de ancho y 0.3 de separación: caben 3 por renglón (4 + 0.3 + 4 + 0.3 + 4 = 12.6; la cuarta llegaría a 16.9).
        var a = AcomodoDeImagenes.Acomodar(Iguales(7, 800, 1000), Carta, ModoDelTamano.Alto, 5, 0.3)!;
        Assert.Equal([0, 0, 0, 1, 1, 1, 2], a.Piezas.Select(p => p.Renglon));
        Assert.Equal(0, a.Piezas[3].X);
        Assert.Equal(5 + 0.3 + AcomodoDeImagenes.HolguraPorRenglon, a.Piezas[3].Y, 6);
        Assert.Equal(3, a.Renglones().Count);
    }

    [Fact]
    public void Pasa_a_la_siguiente_hoja_cuando_el_renglon_no_cabe_a_lo_alto()
    {
        // Renglones de 5 cm + 0.35: caben 4 por hoja (4 × 5.35 = 21.4; el quinto llegaría a 26.75 > 22.94).
        var a = AcomodoDeImagenes.Acomodar(Iguales(15, 800, 1000), Carta, ModoDelTamano.Alto, 5, 0.3)!;
        Assert.Equal(2, a.Hojas);
        Assert.All(a.Piezas.Take(12), p => Assert.Equal(1, p.HojaNumero));
        Assert.All(a.Piezas.Skip(12), p => Assert.Equal(2, p.HojaNumero));
        Assert.Equal(0, a.Piezas[12].Y);
    }

    [Fact]
    public void La_que_no_cabe_a_lo_ancho_se_achica_al_ancho_de_la_hoja_y_se_marca()
    {
        var panoramica = new ImagenPorAcomodar(1600, 400); // a 5 cm de alto mediría 20 cm
        var a = AcomodoDeImagenes.Acomodar([panoramica], Carta, ModoDelTamano.Alto, 5, 0.3)!;
        var p = Assert.Single(a.Piezas);
        Assert.True(p.Achicada);
        Assert.Equal(Carta.AnchoUtil, p.Ancho, 6);
        Assert.Equal(Carta.AnchoUtil / 4, p.Alto, 6);
    }

    [Fact]
    public void En_ancho_todas_salen_del_mismo_ancho_y_el_renglon_mide_lo_de_la_mas_alta()
    {
        var a = AcomodoDeImagenes.Acomodar([new(1000, 1000), new(1000, 2000), new(1000, 500), new(1000, 1000)], Carta, ModoDelTamano.Ancho, 5, 0.5)!;
        Assert.All(a.Piezas, p => Assert.Equal(5, p.Ancho, 6));
        Assert.Equal([5, 10, 2.5, 5], a.Piezas.Select(p => Math.Round(p.Alto, 6)));
        // 5 + 0.5 + 5 + 0.5 + 5 = 16 > 15.59: dos por renglón... la tercera ya no cabe (11 + 5 = 16).
        Assert.Equal(1, a.Piezas[2].Renglon);
        Assert.Equal(10 + 0.5 + AcomodoDeImagenes.HolguraPorRenglon, a.Piezas[2].Y, 6);
    }

    [Fact]
    public void Las_que_tienen_pocos_pixeles_para_su_tamano_salen_borrosas()
    {
        // 5 cm ≈ 1.97 pulgadas: 240 px dan ~122 ppp (borrosa), 160 px ~81 (muy borrosa), 1600 px ~813 (bien).
        var a = AcomodoDeImagenes.Acomodar([new(240, 240), new(160, 160), new(1600, 1600)], Carta, ModoDelTamano.Alto, 5, 0.3)!;
        Assert.Equal([true, true, false], a.Piezas.Select(p => p.Borrosa));
        Assert.Equal([false, true, false], a.Piezas.Select(p => p.MuyBorrosa));
        Assert.Equal(240 / (5 / 2.54), a.Piezas[0].PuntosPorPulgada, 6);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void En_hojas_busca_el_alto_mas_grande_con_el_que_caben(int hojas)
    {
        var imagenes = Iguales(24, 1080, 2340);
        var a = AcomodoDeImagenes.Acomodar(imagenes, Carta, ModoDelTamano.EnHojas, hojas, 0.3)!;
        Assert.False(a.NoCaben);
        Assert.True(a.Hojas <= hojas, $"Salieron {a.Hojas} hojas con {a.AltoCalculado} cm");
        Assert.NotNull(a.AltoCalculado);
        // A décimas: con una décima más ya no caben.
        Assert.Equal(Math.Round(a.AltoCalculado!.Value, 1), a.AltoCalculado.Value, 9);
        var unaDecimaMas = AcomodoDeImagenes.Acomodar(imagenes, Carta, ModoDelTamano.Alto, a.AltoCalculado.Value + 0.1, 0.3)!;
        Assert.True(unaDecimaMas.Hojas > hojas);
        Assert.All(a.Piezas, p => Assert.Equal(a.AltoCalculado.Value, p.Alto, 6));
    }

    [Fact]
    public void En_hojas_dice_cuando_ni_con_el_alto_mas_chico_caben()
    {
        var a = AcomodoDeImagenes.Acomodar(Iguales(2000, 1000, 1000), Carta, ModoDelTamano.EnHojas, 1, 0.3)!;
        Assert.True(a.NoCaben);
        Assert.True(a.Hojas > 1);
        Assert.Equal(AcomodoDeImagenes.AltoMinimo, a.AltoCalculado);
    }

    [Fact]
    public void Una_mas_alta_que_ya_no_cabe_baja_con_todo_su_renglon_a_la_siguiente_hoja()
    {
        // En ancho: tres renglones de 5 cm, y en el cuarto la segunda mide 10 de alto: ese renglón ya no cabe y baja completo.
        var imagenes = Iguales(6, 1000, 1000).Concat([new ImagenPorAcomodar(1000, 1000), new ImagenPorAcomodar(500, 1000)]).ToList();
        var a = AcomodoDeImagenes.Acomodar(imagenes, Carta, ModoDelTamano.Ancho, 5, 0.3)!;
        var ultimo = a.Renglones()[^1];
        Assert.Equal(2, ultimo.Count);
        Assert.All(ultimo, p => Assert.Equal(2, p.HojaNumero));
        Assert.All(ultimo, p => Assert.Equal(0, p.Y));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-3)]
    [InlineData(double.NaN)]
    public void Sin_un_numero_que_sirva_no_hay_acomodo(double valor) =>
        Assert.Null(AcomodoDeImagenes.Acomodar(Iguales(3, 100, 100), Carta, ModoDelTamano.Alto, valor, 0.3));

    [Fact]
    public void Sin_imagenes_no_hay_acomodo() =>
        Assert.Null(AcomodoDeImagenes.Acomodar([], Carta, ModoDelTamano.Alto, 5, 0.3));

    [Fact]
    public void Los_ajustes_guardan_el_numero_de_cada_modo()
    {
        var ajustes = new AjustesDeJuntarImagenes().ConValor(6);
        Assert.Equal(6, ajustes.Alto);
        ajustes = (ajustes with { Modo = ModoDelTamano.EnHojas }).ConValor(2.4);
        Assert.Equal(2, ajustes.Hojas);
        Assert.Equal(6, (ajustes with { Modo = ModoDelTamano.Alto }).Valor);
        Assert.Equal(2, ajustes.Valor);
    }

    // ── Alto y ancho (el dueño, 2026-12-09: «Medidas» con las dos) ──

    [Fact]
    public void Con_alto_y_ancho_todas_quedan_justo_de_esa_medida_aunque_se_deformen()
    {
        var a = AcomodoDeImagenes.Acomodar([new(1000, 2000), new(2000, 1000)], Carta, ModoDelTamano.AltoYAncho, 5, 0.3, ancho: 4)!;
        Assert.All(a.Piezas, p =>
        {
            Assert.Equal(5, p.Alto, 6);
            Assert.Equal(4, p.Ancho, 6);
            Assert.False(p.Achicada);
        });
        // Dos de 4 cm más la separación caben en un renglón.
        Assert.Equal([0, 0], a.Piezas.Select(p => p.Renglon));
        // Borrosa por el lado donde le tocan menos píxeles: la primera, 1000 px en 4 cm de ancho.
        Assert.Equal(1000 / (4 / 2.54), a.Piezas[0].PuntosPorPulgada, 3);
        Assert.Equal(1000 / (5 / 2.54), a.Piezas[1].PuntosPorPulgada, 3);
        Assert.All(a.Piezas, p => Assert.True(p.Deformada));
    }

    [Fact]
    public void Con_alto_y_ancho_de_su_misma_proporcion_o_casi_no_cuenta_como_deformada()
    {
        // 4 × 5 para una de 800 × 1000 es su proporción; 4.05 × 5 cambia 1.25 %, no se nota; 4.2 × 5, 5 %.
        Assert.False(Assert.Single(AcomodoDeImagenes.Acomodar([new(800, 1000)], Carta, ModoDelTamano.AltoYAncho, 5, 0.3, ancho: 4)!.Piezas).Deformada);
        Assert.False(Assert.Single(AcomodoDeImagenes.Acomodar([new(800, 1000)], Carta, ModoDelTamano.AltoYAncho, 5, 0.3, ancho: 4.05)!.Piezas).Deformada);
        Assert.True(Assert.Single(AcomodoDeImagenes.Acomodar([new(800, 1000)], Carta, ModoDelTamano.AltoYAncho, 5, 0.3, ancho: 4.2)!.Piezas).Deformada);
        // Con un solo número nunca.
        Assert.All(AcomodoDeImagenes.Acomodar([new(800, 1000), new(1000, 300)], Carta, ModoDelTamano.Alto, 5, 0.3)!.Piezas, p => Assert.False(p.Deformada));
    }

    [Fact]
    public void Con_alto_y_ancho_mas_grandes_que_la_hoja_se_achica_sin_deformarla_mas()
    {
        // 30 × 10 cm en una carta (15.59 útiles a lo ancho): se achica a lo ancho con la misma proporción, 3 a 1.
        var a = AcomodoDeImagenes.Acomodar([new(500, 500)], Carta, ModoDelTamano.AltoYAncho, 10, 0.3, ancho: 30)!;
        var p = Assert.Single(a.Piezas);
        Assert.True(p.Achicada);
        Assert.Equal(Carta.AnchoUtil, p.Ancho, 6);
        Assert.Equal(Carta.AnchoUtil / 3, p.Alto, 6);
    }

    [Fact]
    public void Con_alto_y_ancho_sin_el_ancho_no_hay_acomodo()
    {
        Assert.Null(AcomodoDeImagenes.Acomodar(Iguales(2, 100, 100), Carta, ModoDelTamano.AltoYAncho, 5, 0.3));
        Assert.Null(AcomodoDeImagenes.Acomodar(Iguales(2, 100, 100), Carta, ModoDelTamano.AltoYAncho, 5, 0.3, ancho: 0));
    }

    [Fact]
    public void Las_medidas_dicen_el_modo_segun_lo_escrito_y_lo_recuerdan()
    {
        var ajustes = new AjustesDeJuntarImagenes();
        var dos = ajustes.ConMedidas(6, 9);
        Assert.Equal((ModoDelTamano.AltoYAncho, ModoDelTamano.AltoYAncho, 6.0, 9.0), (dos.Modo, dos.ModoDeLasMedidas, dos.Alto, dos.Ancho));
        var soloAncho = dos.ConMedidas(null, 7);
        Assert.Equal((ModoDelTamano.Ancho, 6.0, 7.0), (soloAncho.Modo, soloAncho.Alto, soloAncho.Ancho));
        Assert.Equal(ModoDelTamano.Alto, dos.ConMedidas(6, null).Modo);
        // Sin ninguna, se queda como estaba.
        Assert.Equal(ModoDelTamano.Ancho, soloAncho.ConMedidas(null, null).Modo);
        // Con las dos, el acomodo usa el ancho guardado.
        var p = Assert.Single(dos.Acomodar([new ImagenPorAcomodar(100, 100)])!.Piezas);
        Assert.Equal((6.0, 9.0), (Math.Round(p.Alto, 6), Math.Round(p.Ancho, 6)));
        Assert.Contains("alto 6 × ancho 9 cm", PapeleriaPos.Interfaz.JuntaDeImagenes.Resumen(1, dos));
    }

    // ── Por hoja (el dueño, 2026-11-29) ──

    private static void DentroDeLaHoja(Acomodo a, Hoja hoja) => Assert.All(a.Piezas, p =>
    {
        Assert.True(p.X + p.Ancho <= hoja.AnchoUtil + 1e-6, $"La {p.Indice} se sale a lo ancho");
        Assert.True(p.Y + p.Alto <= hoja.AltoUtil + 1e-6, $"La {p.Indice} se sale a lo alto");
    });

    [Fact]
    public void Una_por_hoja_es_la_hoja_completa_y_la_acostada_se_gira()
    {
        var a = AcomodoDeImagenes.Acomodar([new(2000, 1000), new(1000, 2000)], Carta, ModoDelTamano.PorHoja, 1, 0.3, girar: true)!;
        Assert.Equal(2, a.Hojas);
        Assert.True(a.SaltoEnCadaHoja);
        Assert.Equal([1, 2], a.Piezas.Select(p => p.HojaNumero));
        // La acostada, girada: de pie ocupa todo lo alto (menos la holgura del renglón).
        Assert.True(a.Piezas[0].Girada);
        Assert.Equal(Carta.AltoUtil - AcomodoDeImagenes.HolguraPorRenglon, a.Piezas[0].Alto, 6);
        Assert.Equal(a.Piezas[0].Alto / 2, a.Piezas[0].Ancho, 6);
        Assert.False(a.Piezas[1].Girada);
        DentroDeLaHoja(a, Carta);
    }

    [Fact]
    public void Sin_girar_la_acostada_ocupa_lo_ancho()
    {
        var a = AcomodoDeImagenes.Acomodar([new(2000, 1000)], Carta, ModoDelTamano.PorHoja, 1, 0.3, girar: false)!;
        Assert.False(a.Piezas[0].Girada);
        // Lo ancho, menos la holgura para el redondeo de Word.
        Assert.Equal(Carta.AnchoUtil - AcomodoDeImagenes.HolguraALoAncho, a.Piezas[0].Ancho, 6);
        Assert.Equal(a.Piezas[0].Ancho / 2, a.Piezas[0].Alto, 6);
    }

    [Fact]
    public void Tres_por_hoja_salen_del_mismo_tamano_en_cada_hoja_y_caben()
    {
        var a = AcomodoDeImagenes.Acomodar(Iguales(7, 1000, 1500), Carta, ModoDelTamano.PorHoja, 3, 0.3, girar: true)!;
        Assert.Equal(3, a.Hojas);
        Assert.Equal([3, 3, 1], a.Piezas.GroupBy(p => p.HojaNumero).Select(g => g.Count()));
        Assert.All(a.Piezas, p => Assert.Equal(a.Piezas[0].Alto, p.Alto, 6));
        // De pie, en dos columnas, salen más grandes que acostadas una abajo de otra.
        Assert.All(a.Piezas, p => Assert.False(p.Girada));
        Assert.True(a.Piezas[0].Alto > 10);
        DentroDeLaHoja(a, Carta);
        // Los renglones van seguidos, y cada hoja empieza renglón.
        Assert.Equal(Enumerable.Range(0, a.Renglones().Count), a.Renglones().Select(r => r[0].Renglon));
    }

    [Fact]
    public void Tres_acostadas_por_hoja_van_una_abajo_de_otra_sin_girar()
    {
        var a = AcomodoDeImagenes.Acomodar(Iguales(3, 1600, 900), Carta, ModoDelTamano.PorHoja, 3, 0.3, girar: true)!;
        Assert.Equal(1, a.Hojas);
        Assert.Equal(3, a.Renglones().Count);
        Assert.All(a.Piezas, p => Assert.False(p.Girada));
        DentroDeLaHoja(a, Carta);
    }

    [Fact]
    public void En_hojas_a_hoja_completa_las_reparte_parejas_y_ocupan_lo_mas()
    {
        var imagenes = Iguales(7, 1000, 1500);
        var a = AcomodoDeImagenes.Acomodar(imagenes, Carta, ModoDelTamano.EnHojas, 3, 0.3, girar: true, hojaCompleta: true)!;
        Assert.Equal(3, a.Hojas);
        Assert.True(a.SaltoEnCadaHoja);
        Assert.Equal([3, 2, 2], a.Piezas.GroupBy(p => p.HojaNumero).Select(g => g.Count()));
        DentroDeLaHoja(a, Carta);
        // Más grandes que todas del mismo alto en renglones.
        var normal = AcomodoDeImagenes.Acomodar(imagenes, Carta, ModoDelTamano.EnHojas, 3, 0.3)!;
        Assert.True(a.Piezas[0].Alto >= normal.AltoCalculado);
        // Más hojas que imágenes: una por hoja.
        Assert.Equal(2, AcomodoDeImagenes.Acomodar(Iguales(2, 1000, 1500), Carta, ModoDelTamano.EnHojas, 5, 0.3, true, true)!.Hojas);
    }

    [Fact]
    public void Por_hoja_guarda_su_numero_aparte()
    {
        var ajustes = (new AjustesDeJuntarImagenes() with { Modo = ModoDelTamano.PorHoja }).ConValor(3.4);
        Assert.Equal(3, ajustes.PorHoja);
        Assert.Equal(3, ajustes.Valor);
        Assert.Equal(5, ajustes.Alto);
        Assert.True(ajustes.Girar);
    }

    [Fact]
    public void Los_margenes_con_nombre_se_eligen_se_guardan_y_se_borran()
    {
        var ajustes = new AjustesDeJuntarImagenes();
        Assert.Equal("Normal", ajustes.MargenesElegidos?.Nombre);
        var estrecho = ajustes.ConMargenes(ajustes.MargenesGuardados.Single(m => m.Nombre == "Estrecho"));
        Assert.Equal(1.27, estrecho.Hoja.Arriba, 6);
        Assert.Equal("Estrecho", estrecho.MargenesElegidos?.Nombre);

        var mios = (ajustes with { MargenArriba = 1, MargenAbajo = 1, MargenIzquierda = 2, MargenDerecha = 2 }).GuardarMargenes("  Mío ");
        Assert.Equal(["Normal", "Estrecho", "Mío"], mios.MargenesGuardados.Select(m => m.Nombre));
        Assert.Equal("Mío", mios.MargenesElegidos?.Nombre);
        // Con el mismo nombre (sin importar mayúsculas) se cambia, no se repite.
        var cambiados = (mios with { MargenArriba = 0.5 }).GuardarMargenes("mío");
        Assert.Equal(3, cambiados.MargenesGuardados.Count);
        Assert.Equal(0.5, cambiados.MargenesGuardados[2].Arriba, 6);
        Assert.Same(mios, mios.GuardarMargenes("   "));
        Assert.Equal(["Normal", "Estrecho"], cambiados.BorrarMargenes("Mío").MargenesGuardados.Select(m => m.Nombre));
        Assert.Null((ajustes with { MargenArriba = 4 }).MargenesElegidos);
    }

    [Fact]
    public void Por_hoja_sin_cuadricula_que_quepa_es_como_un_numero_que_no_sirve()
    {
        // Un «8» por «0.8» de separación: 9 por hoja ya no caben.
        Assert.Null(AcomodoDeImagenes.Acomodar(Iguales(9, 1000, 1500), Carta, ModoDelTamano.PorHoja, 9, 8, girar: true));
        Assert.Null(AcomodoDeImagenes.Acomodar(Iguales(9, 1000, 1500), Carta, ModoDelTamano.EnHojas, 1, 8, true, hojaCompleta: true));
    }

    [Fact]
    public void Dos_margenes_iguales_sale_elegido_el_ultimo_que_se_eligio_y_borrar_todos_regresa_los_de_fabrica()
    {
        var ajustes = new AjustesDeJuntarImagenes().GuardarMargenes("Oficina"); // mide igual que Normal
        Assert.Equal("Oficina", ajustes.MargenesElegidos?.Nombre);
        var normal = ajustes.ConMargenes(ajustes.MargenesGuardados[0]);
        Assert.Equal("Normal", normal.MargenesElegidos?.Nombre);
        var sinNinguno = ajustes.BorrarMargenes("Normal").BorrarMargenes("Estrecho").BorrarMargenes("Oficina");
        Assert.Equal(["Normal", "Estrecho"], sinNinguno.MargenesGuardados.Select(m => m.Nombre));
    }
}
