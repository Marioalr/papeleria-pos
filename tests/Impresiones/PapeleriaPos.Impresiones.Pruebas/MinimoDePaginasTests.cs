using PapeleriaPos.Impresiones.Contratos;
using PapeleriaPos.Impresiones.Datos;
using PapeleriaPos.Impresiones.Medicion;

namespace PapeleriaPos.Impresiones.Pruebas;

/// <summary>
/// El mínimo de páginas (el dueño, 2026-11-30): «si pongo 10 hojas, siempre que se impriman menos de 10 hojas, sin importar que tengan una
/// milésima de tinta, cobrará 2 × las hojas impresas». El 2026-12-01 lo precisó: «a menos de 10 páginas ninguna página cuesta menos de $2,
/// sin importar si son a doble cara o no». Cuenta páginas (caras impresas, con sus copias); si sale más (mucha tinta), lo de siempre.
/// </summary>
public sealed class MinimoDePaginasTests : IAsyncLifetime
{
    private BaseDelModulo _base = null!;

    private DateTime Ahora => _base.Pos.Hora.Ahora.UtcDateTime;

    public async Task InitializeAsync() => _base = await BaseDelModulo.CrearAsync();

    public async Task DisposeAsync() => await _base.DisposeAsync();

    /// <summary>Casi nada de tinta: una milésima.</summary>
    private static readonly PageCoverage Casi = new(0, 0, 0, 0.001, 0.001, 93.5, false);

    private static readonly PageCoverage Foto = new(0.6, 0.6, 0.6, 0.3, 0.8, 93.5, true);

    private static readonly PageCoverage Media = new(0, 0, 0, 0.10, 0.10, 93.5, false);

    private static QuoteResult Cotizar(CostSettings cfg, int paginas, PageCoverage cobertura, bool duplex = false) =>
        QuoteCalculator.Calculate(Enumerable.Repeat(cobertura, paginas).ToList(), new QuoteOptions { Color = false, Duplex = duplex }, cfg);

    private static CostSettings Costos(int minimoDePaginas) => new() { MinimumPrice = 2m, MinimumPages = minimoDePaginas, Scaling = ScalingMode.None };

    private static CostBreakdown Calcular(CostSettings cfg, int paginas, PageCoverage cobertura, bool duplex = false, int copias = 1, int porHoja = 1,
        int poster = 1) =>
        CostCalculator.Calculate(new JobAnalysis(new JobSettings { Color = false, Duplex = duplex, Copies = copias, PagesPerSheet = porHoja, PosterSheets = poster },
            Enumerable.Repeat(cobertura, paginas).ToList(), AnalysisLevel.Measured, null, null, TimeSpan.Zero), cfg);

    /// <summary>La regla tal cual (el dueño, 2026-12-01): debajo de N páginas, por lo menos $2 por página, a doble cara o no.</summary>
    [Fact]
    public void Con_menos_paginas_cobra_el_minimo_por_cada_pagina()
    {
        var sinMinimo = Calcular(Costos(0), 3, Casi);
        Assert.True(sinMinimo.Price < 6m, $"Sin el mínimo de páginas salía {sinMinimo.Price}.");

        var tres = Calcular(Costos(10), 3, Casi);
        Assert.Equal((6m, true, true), (tres.Price, tres.MinimumApplied, tres.MinimumPerPage));
        // 3 págs × 3 copias: 9 páginas, $18.
        Assert.Equal(18m, Calcular(Costos(10), 3, Casi, copias: 3).Price);
        // Dúplex: son páginas, no hojas («sin importar si son a doble cara o no»). 4 páginas en 2 hojas: $8; 2 páginas en 1 hoja: $4.
        Assert.Equal(8m, Calcular(Costos(10), 4, Casi, duplex: true).Price);
        Assert.Equal(4m, Calcular(Costos(10), 2, Casi, duplex: true).Price);
        // Lo que cuenta es la cara impresa: 2 por hoja, 4 páginas en 2 caras, $4. Póster 2×2 de una página: 4 caras, $8.
        Assert.Equal(4m, Calcular(Costos(10), 4, Casi, porHoja: 2).Price);
        Assert.Equal(8m, Calcular(Costos(10), 1, Casi, poster: 4).Price);
        // 10 páginas o más: como siempre.
        var diez = Calcular(Costos(10), 10, Casi);
        Assert.Equal((Calcular(Costos(0), 10, Casi).Price, false), (diez.Price, diez.MinimumPerPage));
        // Con mucha tinta sale más: no baja.
        var foto = Calcular(Costos(0), 2, Foto);
        Assert.True(foto.Price > 4m, $"La foto salía {foto.Price}.");
        Assert.Equal((foto.Price, false), (Calcular(Costos(10), 2, Foto).Price, Calcular(Costos(10), 2, Foto).MinimumPerPage));
        // Con margen por curvas y por tramos, igual.
        foreach (var modo in new[] { ScalingMode.ByCurves, ScalingMode.ByJobCost, ScalingMode.BySheetCost })
        {
            var cfg = Costos(10);
            cfg.Scaling = modo;
            Assert.Equal(6m, Calcular(cfg, 3, Casi).Price);
        }
    }

    /// <summary>
    /// El salto en N es decisión del dueño (2026-11-30): «es preferible el salto hacia arriba (la hoja 9 más cara que la 10), debido a los
    /// márgenes en ese rango de hojas prácticamente nunca pasará, y con una breve instrucción al cajero se soluciona». Sin tope: 9 páginas
    /// cuestan por lo menos $18 y 10 páginas lo de siempre. Lo mismo en dúplex (9 páginas en 5 hojas contra 10 en 5) y con el precio
    /// especial: son la misma regla, no se les pone tope.
    /// </summary>
    [Fact]
    public void El_salto_en_el_minimo_de_paginas_es_decision_del_dueno()
    {
        var cfg = Costos(10);
        var (nueve, diez) = (Calcular(cfg, 9, Casi), Calcular(cfg, 10, Casi));
        Assert.Equal((18m, true), (nueve.Price, nueve.MinimumPerPage));
        Assert.Equal((Calcular(Costos(0), 10, Casi).Price, false), (diez.Price, diez.MinimumPerPage));
        Assert.True(nueve.Price > diez.Price, $"9 páginas ${nueve.Price} y 10 páginas ${diez.Price}.");

        // Dúplex: 9 páginas (5 hojas) $18; 10 páginas (5 hojas), lo de siempre.
        var (nueveDuplex, diezDuplex) = (Calcular(cfg, 9, Casi, duplex: true), Calcular(cfg, 10, Casi, duplex: true));
        Assert.Equal((5, 18m, 5), (nueveDuplex.Sheets, nueveDuplex.Price, diezDuplex.Sheets));
        Assert.True(nueveDuplex.Price > diezDuplex.Price);

        // El precio especial con el mínimo, igual: 9 páginas $18; 10 páginas, su especial.
        cfg.Special.ApplyMinimum = true;
        var (especialNueve, especialDiez) = (Cotizar(cfg, 9, Casi).SpecialPrice, Cotizar(cfg, 10, Casi).SpecialPrice);
        Assert.Equal(18m, especialNueve);
        Assert.True(especialNueve > especialDiez);
    }

    /// <summary>Cotizar da lo mismo que imprimir: el mismo cálculo.</summary>
    [Fact]
    public void Cotizar_da_lo_mismo_que_registrar()
    {
        foreach (var (paginas, duplex) in new[] { (3, false), (4, true), (12, false) })
            Assert.Equal(Calcular(Costos(10), paginas, Casi, duplex).Price, Cotizar(Costos(10), paginas, Casi, duplex).Cost.Price);
    }

    /// <summary>Con 0 (como llega), todo igual que sin el mínimo de páginas: el precio y si se cobró el mínimo.</summary>
    [Fact]
    public void Con_cero_es_igual_que_antes()
    {
        var antes = new CostSettings { MinimumPrice = 2m, Scaling = ScalingMode.None };
        Assert.Equal(0, antes.MinimumPages);
        foreach (var (paginas, cobertura, duplex) in new[] { (1, Casi, false), (3, Casi, false), (4, Casi, true), (2, Foto, false), (12, Casi, false) })
        {
            var a = Calcular(antes, paginas, cobertura, duplex);
            var b = Calcular(Costos(0), paginas, cobertura, duplex);
            Assert.Equal((a.Price, a.MinimumApplied, a.MinimumPerPage), (b.Price, b.MinimumApplied, b.MinimumPerPage));
        }
        Assert.Equal(0m, Costos(0).MinimumForPages(3));
    }

    [Fact]
    public void El_precio_especial_con_minimo_y_solo_lo_que_salio_tambien_lo_llevan()
    {
        var cfg = Costos(10);
        cfg.Special.ApplyMinimum = true;
        var tres = Calcular(cfg, 3, Casi);
        Assert.Equal(6m, CostCalculator.SpecialPrice(tres.Total, tres.PaperCost, tres.Sides, tres.Price, cfg, tres.PaperMarginPercent, tres.Sides));
        Assert.Equal(6m, Cotizar(cfg, 3, Casi).SpecialPrice);
        cfg.Special.ApplyMinimum = false;
        Assert.True(CostCalculator.SpecialPrice(tres.Total, tres.PaperCost, tres.Sides, tres.Price, cfg, tres.PaperMarginPercent, tres.Sides) < 6m);

        // De 5 páginas salieron 2: por lo menos $4 (y nunca más que las 5). En dúplex, 3 caras son 3 páginas: $6.
        TrabajoImpresion Atasco(bool duplex, int contadas, long completo = 1000) => new()
        {
            Tipo = TipoTrabajoImpresion.Impresion, Documento = "Atasco.pdf", Pc = "", Cola = "", Tamano = "Carta", TipoPapel = "Normal",
            Calidad = "Normal", DetalleJson = "{}", Caras = 5, Paginas = 5, CarasContadas = contadas, CostoCentavos = 20, PrecioCentavos = completo,
            Duplex = duplex,
        };
        Assert.Equal(400L, RegistroImpresiones.PrecioSoloLoQueSalio(Atasco(false, 2), cfg));
        Assert.Equal(600L, RegistroImpresiones.PrecioSoloLoQueSalio(Atasco(true, 3), cfg));
        // Nunca más que el trabajo completo: de uno de $3, salieron 4 páginas ($8 con el mínimo): $3.
        Assert.Equal(300L, RegistroImpresiones.PrecioSoloLoQueSalio(Atasco(false, 4, completo: 300), cfg));
    }

    [Fact]
    public async Task Al_registrar_y_en_la_configuracion()
    {
        var caja = _base.Pos.NuevaCaja("Caja 1");
        await using var db = _base.Contexto();
        var registro = _base.Registro(db);
        var costos = await registro.CostosAsync(PosDePrueba.Sucursal);
        var pedidos = CostosEnLaConfiguracion.De(costos) with { CobroMinimo = 2, MinimoDePaginas = 10 };
        await registro.GuardarCostosAsync(PosDePrueba.Sucursal, CostosEnLaConfiguracion.Aplicar(costos, pedidos));
        Assert.Equal(10, CostosEnLaConfiguracion.De(await registro.CostosAsync(PosDePrueba.Sucursal)).MinimoDePaginas);
        Assert.Contains("el mínimo de páginas", CostosEnLaConfiguracion.Cambios(costos, CostosEnLaConfiguracion.Aplicar(costos, pedidos)));
        // Una caja de antes no lo manda: se queda como está.
        Assert.Equal(7, CostosEnLaConfiguracion.Aplicar(new CostSettings { MinimumPages = 7 }, pedidos with { MinimoDePaginas = null }).MinimumPages);
        Assert.Throws<ArgumentException>(() => CostosEnLaConfiguracion.Aplicar(costos, pedidos with { MinimoDePaginas = -1 }));
        // Hasta 500 páginas (revisión de #283).
        Assert.Equal(500, CostosEnLaConfiguracion.Aplicar(costos, pedidos with { MinimoDePaginas = 500 }).MinimumPages);
        Assert.Throws<ArgumentException>(() => CostosEnLaConfiguracion.Aplicar(costos, pedidos with { MinimoDePaginas = 501 }));

        var medido = new TrabajoMedidoDto(Guid.NewGuid(), caja.Id, null, "PC-PRUEBA", "WF-6590", 7, "Tres hojas.pdf", "cajero", Ahora, EstadoTrabajo.Impreso,
            new AjustesTrabajoDto("Standard", "Plain", "NorthAmericaLetter", 215.9, 279.4, false, false, 1, 1, true),
            Enumerable.Range(0, 3).Select(_ => new CoberturaPaginaDto(0, 0, 0, 0.001, 0.001, 93.5, false)).ToList(), true, null, null, Ahora.AddSeconds(-20));
        var trabajo = await registro.RegistrarAsync(medido);
        // F2 dice por qué cuesta eso (revisión de #283).
        Assert.Equal((600L, "Mínimo por página: 3 × $2.00."), (trabajo.PrecioCentavos, trabajo.Nota));
    }

    /// <summary>
    /// Con P (el papel del inventario, #258/#273) y al volver al de la Configuración, el mínimo de páginas se queda: 3 páginas a $6 no bajan
    /// (esas dos rutas tenían su propia copia del cobro mínimo).
    /// </summary>
    [Fact]
    public async Task Con_P_y_al_volver_al_papel_de_la_configuracion_no_baja()
    {
        var caja = _base.Pos.NuevaCaja("Caja 1");
        await using var db = _base.Contexto();
        var registro = _base.Registro(db);
        var costos = await registro.CostosAsync(PosDePrueba.Sucursal);
        await registro.GuardarCostosAsync(PosDePrueba.Sucursal,
            CostosEnLaConfiguracion.Aplicar(costos, CostosEnLaConfiguracion.De(costos) with { CobroMinimo = 2, MinimoDePaginas = 10 }));
        var medido = new TrabajoMedidoDto(Guid.NewGuid(), caja.Id, null, "PC-PRUEBA", "WF-6590", 7, "Tres con P.pdf", "cajero", Ahora, EstadoTrabajo.Impreso,
            new AjustesTrabajoDto("Standard", "Plain", "NorthAmericaLetter", 215.9, 279.4, false, false, 1, 1, true),
            Enumerable.Range(0, 3).Select(_ => new CoberturaPaginaDto(0, 0, 0, 0.001, 0.001, 93.5, false)).ToList(), true, null, null, Ahora.AddSeconds(-20));
        var trabajo = await registro.RegistrarAsync(medido);
        Assert.Equal(600L, trabajo.PrecioCentavos);

        // Un papel barato del inventario: $0.10 la hoja, cuesta $0.05.
        var conP = await registro.CambiarPapelAsync(trabajo.Id, new PapelDelInventario(Guid.NewGuid(), "Bond económico", 10, 5));
        Assert.Equal(600L, conP.PrecioCentavos);
        var vuelto = await registro.VolverAlPapelDeLaConfiguracionAsync(trabajo.Id);
        Assert.Equal(600L, vuelto.PrecioCentavos);
        // Y la regla sola: 3 páginas, por lo menos $6.
        var (_, _, precio, _) = RegistroImpresiones.ConPapel(1, 1, 3, 3, 100, new PapelDelInventario(Guid.NewGuid(), "Bond", 10, 5), Costos(10));
        Assert.Equal(600L, precio);
    }

    /// <summary>
    /// En el trecho parejo de un cambio de tramo («nunca baja»), lo que se recalcula sin las páginas tampoco baja (segunda revisión del #283):
    /// con P (un papel del inventario del mismo precio), al volver al de la Configuración y en «solo lo que salió». De fábrica, de $100 de
    /// costo pasa de 100 % a 80 %: un trabajo de $101 cobra $200 (no $182).
    /// </summary>
    [Fact]
    public async Task En_el_trecho_parejo_P_volver_y_solo_lo_que_salio_no_bajan()
    {
        var porTramos = new CostSettings { Scaling = ScalingMode.ByJobCost };
        var papel = new PapelDelInventario(Guid.NewGuid(), "Bond", 1, 1);
        // La regla sola: $101 de costo al 80 % daría $182; con el piso del tramo, $200.
        Assert.Equal(20000L, RegistroImpresiones.ConPapel(10100, 0, 1, 1, 80, papel, porTramos).Precio);
        var salio = new TrabajoImpresion
        {
            Tipo = TipoTrabajoImpresion.Impresion, Documento = "Atasco grande.pdf", Pc = "", Cola = "", Tamano = "Carta", TipoPapel = "Normal",
            Calidad = "Normal", DetalleJson = "{}", Caras = 30, Paginas = 30, Hojas = 30, CarasContadas = 29, CostoCentavos = 10100, MargenPorcentaje = 80,
            PrecioCentavos = 25000,
        };
        Assert.Equal(20000L, RegistroImpresiones.PrecioSoloLoQueSalio(salio, porTramos));

        // Registrado en el trecho parejo: con P y al volver, no baja.
        var caja = _base.Pos.NuevaCaja("Caja 1");
        await using var db = _base.Contexto();
        var registro = _base.Registro(db);
        var costos = await registro.CostosAsync(PosDePrueba.Sucursal);
        Assert.Equal(ScalingMode.ByJobCost, costos.Scaling);
        TrabajoMedidoDto Medido(int paginas) => new(Guid.NewGuid(), caja.Id, null, "PC-PRUEBA", "WF-6590", 7, $"Parejo {paginas}.pdf", "cajero", Ahora,
            EstadoTrabajo.Impreso, new AjustesTrabajoDto("Standard", "Plain", "NorthAmericaLetter", 215.9, 279.4, true, false, 1, 1, true),
            Enumerable.Range(0, paginas).Select(_ => new CoberturaPaginaDto(0.3, 0.3, 0.3, 0.2, 0.5, 93.5, true)).ToList(), true, null, null,
            Ahora.AddSeconds(-20));
        var paginasEnElTrecho = Enumerable.Range(1, 200).First(n =>
        {
            var c = CostCalculator.Calculate(RegistroImpresiones.Analisis(Medido(n)), costos);
            return c.MarginPercent < 100 && c.Price > CostCalculator.PriceFor(c.Total, c.MarginPercent, costos.RoundTo, c.PaperCost, c.PaperMarginPercent);
        });
        var trabajo = await registro.RegistrarAsync(Medido(paginasEnElTrecho));
        var registrado = trabajo.PrecioCentavos;
        var conP = await registro.CambiarPapelAsync(trabajo.Id, papel);
        Assert.True(conP.PrecioCentavos >= registrado, $"Con P bajó de {registrado} a {conP.PrecioCentavos}.");
        var vuelto = await registro.VolverAlPapelDeLaConfiguracionAsync(trabajo.Id);
        Assert.Equal(registrado, vuelto.PrecioCentavos);
    }

    /// <summary>La nota del mínimo por página se pone o se quita al recalcular (P, volver, «solo lo que salió»), sin tocar lo demás de la nota.</summary>
    [Fact]
    public void La_nota_del_minimo_por_pagina_se_pone_o_se_quita()
    {
        var cfg = Costos(10);
        Assert.Equal("Póster 2×2. Mínimo por página: 4 × $2.00.", RegistroImpresiones.ConNotaDelMinimo("Póster 2×2. Mínimo por página: 3 × $2.00.", 4, cfg));
        Assert.Equal("Póster 2×2.", RegistroImpresiones.ConNotaDelMinimo("Póster 2×2. Mínimo por página: 3 × $2.00.", null, cfg));
        Assert.Null(RegistroImpresiones.ConNotaDelMinimo("Mínimo por página: 3 × $2.00.", null, cfg));
        Assert.Equal("Mínimo por página: 2 × $2.00.", RegistroImpresiones.ConNotaDelMinimo(null, 2, cfg));
    }

    /// <summary>
    /// Los costos guardados con «A todo» (o «A lo de una cara») se siguen leyendo; el ajuste ya no está en la Configuración ni cambia el precio
    /// (el mínimo vale para todo desde el #283).
    /// </summary>
    [Fact]
    public void Un_json_de_antes_con_MinimumApplies_se_lee_y_no_cambia_el_precio()
    {
        var aTodo = System.Text.Json.JsonSerializer.Deserialize<CostSettings>("""{ "MinimumApplies": "AllJobs", "MinimumPrice": 2, "Scaling": "None" }""",
            CostSettings.Json)!;
        var aUnaCara = System.Text.Json.JsonSerializer.Deserialize<CostSettings>("""{ "MinimumApplies": "SinglePage", "MinimumPrice": 2, "Scaling": "None" }""",
            CostSettings.Json)!;
        Assert.Equal((MinimumScope.AllJobs, 2m, 0), (aTodo.MinimumApplies, aTodo.MinimumPrice, aTodo.MinimumPages));
        Assert.True(CostosEnLaConfiguracion.De(aTodo).MinimoATodos);
        foreach (var (paginas, duplex) in new[] { (1, false), (2, false), (2, true), (5, true) })
        {
            var (a, b) = (Calcular(aTodo, paginas, Casi, duplex), Calcular(aUnaCara, paginas, Casi, duplex));
            Assert.Equal((a.Price, a.MinimumApplied), (b.Price, b.MinimumApplied));
            Assert.True(a.Price >= 2m);
        }
    }
}
