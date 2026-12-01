using PapeleriaPos.Impresiones.Contratos;
using PapeleriaPos.Impresiones.Datos;
using PapeleriaPos.Impresiones.Medicion;

namespace PapeleriaPos.Impresiones.Pruebas;

/// <summary>
/// El mínimo de hojas (el dueño, 2026-11-30): «si pongo 10 hojas, siempre que se impriman menos de 10 hojas, sin importar que tengan una
/// milésima de tinta, cobrará 2 × las hojas impresas». Por lo menos el cobro mínimo por cada hoja; si sale más (mucha tinta), lo de siempre.
/// </summary>
public sealed class MinimoDeHojasTests : IAsyncLifetime
{
    private BaseDelModulo _base = null!;

    private DateTime Ahora => _base.Pos.Hora.Ahora.UtcDateTime;

    public async Task InitializeAsync() => _base = await BaseDelModulo.CrearAsync();

    public async Task DisposeAsync() => await _base.DisposeAsync();

    /// <summary>Casi nada de tinta: una milésima.</summary>
    private static readonly PageCoverage Casi = new(0, 0, 0, 0.001, 0.001, 93.5, false);

    private static readonly PageCoverage Foto = new(0.6, 0.6, 0.6, 0.3, 0.8, 93.5, true);

    private static readonly PageCoverage Media = new(0, 0, 0, 0.10, 0.10, 93.5, false);

    private static QuoteResult Cotizar(CostSettings cfg, int paginas, PageCoverage cobertura, bool duplex) =>
        QuoteCalculator.Calculate(Enumerable.Repeat(cobertura with { AreaSqIn = 1 }, paginas).ToList(),
            new QuoteOptions { Color = false, Duplex = duplex }, cfg);

    private static CostSettings Costos(int minimoDeHojas) => new() { MinimumPrice = 2m, MinimumSheets = minimoDeHojas, Scaling = ScalingMode.None };

    private static CostBreakdown Calcular(CostSettings cfg, int paginas, PageCoverage cobertura, bool duplex = false, int copias = 1) =>
        CostCalculator.Calculate(new JobAnalysis(new JobSettings { Color = false, Duplex = duplex, Copies = copias },
            Enumerable.Repeat(cobertura, paginas).ToList(), AnalysisLevel.Measured, null, null, TimeSpan.Zero), cfg);

    /// <summary>Lo esperado con el tope: por lo menos $2 por hoja, pero nunca más que <paramref name="conDiez"/> (el mismo trabajo con 10 hojas).</summary>
    private static decimal Esperado(decimal normal, int hojas, decimal conDiez) =>
        hojas >= 10 ? normal : Math.Max(normal, Math.Min(2m * hojas, conDiez));

    private static decimal ConDiez(PageCoverage cobertura) => Calcular(Costos(0), 10, cobertura).Price;

    [Fact]
    public void Con_menos_hojas_cobra_el_minimo_por_cada_hoja_con_su_tope()
    {
        var sinMinimo = Calcular(Costos(0), 3, Casi);
        Assert.True(sinMinimo.Price < 6m, $"Sin el mínimo de hojas salía {sinMinimo.Price}.");

        // 3 hojas con el mínimo de 10: sube hacia $2 × 3, hasta lo que costaría con 10 hojas.
        var tres = Calcular(Costos(10), 3, Casi);
        Assert.Equal((Esperado(sinMinimo.Price, 3, ConDiez(Casi)), true), (tres.Price, tres.MinimumApplied));
        Assert.True(tres.Price > sinMinimo.Price);
        // 3 págs × 3 copias: 9 hojas.
        Assert.Equal(Esperado(Calcular(Costos(0), 3, Casi, copias: 3).Price, 9, ConDiez(Casi)), Calcular(Costos(10), 3, Casi, copias: 3).Price);
        // Dúplex: son hojas, no caras. 4 páginas en 2 hojas; su tope, 20 páginas en 10 hojas.
        Assert.Equal(Esperado(Calcular(Costos(0), 4, Casi, duplex: true).Price, 2, Calcular(Costos(0), 20, Casi, duplex: true).Price),
            Calcular(Costos(10), 4, Casi, duplex: true).Price);
        // 10 hojas o más: como siempre.
        Assert.Equal(Calcular(Costos(0), 10, Casi).Price, Calcular(Costos(10), 10, Casi).Price);
        // Con mucha tinta sale más: no baja.
        var foto = Calcular(Costos(0), 2, Foto);
        Assert.True(foto.Price > 4m, $"La foto salía {foto.Price}.");
        Assert.Equal(foto.Price, Calcular(Costos(10), 2, Foto).Price);
    }

    /// <summary>
    /// El escalón (el dueño, 2026-11-30: «imprimir menos nunca cuesta más»): sin tope, 9 hojas costaban $18 y 10 hojas $6. De 1 a N + 2 hojas
    /// (y hasta 24 páginas, para el dúplex), el precio no baja al agregar páginas: margen único, por tramos y por curvas, con el papel en $0 y
    /// a $0.20, poca y media tinta, simple y dúplex. Y el precio especial (al cotizar), igual.
    /// </summary>
    [Fact]
    public void Imprimir_menos_nunca_cuesta_mas()
    {
        var configuraciones = new List<(string, CostSettings)>();
        foreach (var papel in new[] { 0m, 0.20m })
            foreach (var modo in new[] { ScalingMode.None, ScalingMode.ByJobCost, ScalingMode.ByCurves })
            {
                var cfg = ConPapel(Costos(10), papel);
                cfg.Scaling = modo;
                configuraciones.Add(($"{modo}, papel ${papel}", cfg));
            }
        foreach (var (nombre, cfg) in configuraciones)
            foreach (var (tinta, cobertura) in new[] { ("poca", Casi), ("media", Media) })
                foreach (var duplex in new[] { false, true })
                {
                    var precios = Enumerable.Range(1, 24).Select(n => Calcular(cfg, n, cobertura, duplex).Price).ToList();
                    var especiales = Enumerable.Range(1, 24).Select(n => Cotizar(cfg, n, cobertura, duplex).SpecialPrice).ToList();
                    for (var n = 1; n < precios.Count; n++)
                    {
                        Assert.True(precios[n - 1] <= precios[n],
                            $"{nombre}, {tinta}, {(duplex ? "dúplex" : "simple")}: {n} págs ${precios[n - 1]} y {n + 1} págs ${precios[n]}.");
                        Assert.True(especiales[n - 1] <= especiales[n],
                            $"Especial, {nombre}, {tinta}, {(duplex ? "dúplex" : "simple")}: {n} págs ${especiales[n - 1]} y {n + 1} págs ${especiales[n]}.");
                    }
                }
        // Lo que pidió el dueño, con los de fábrica: 9 ≤ 10 ≤ 11 hojas.
        var simple = Enumerable.Range(9, 3).Select(n => Calcular(Costos(10), n, Casi).Price).ToList();
        Assert.True(simple[0] <= simple[1] && simple[1] <= simple[2], $"9, 10 y 11 hojas: {string.Join(", ", simple)}.");
    }

    /// <summary>«Solo lo que salió» (el dueño, 2026-11-30): de un trabajo de 12 hojas, que salgan más nunca cuesta menos, en simple y en dúplex.</summary>
    [Fact]
    public void Solo_lo_que_salio_tampoco_baja_al_salir_mas()
    {
        foreach (var duplex in new[] { false, true })
        {
            var caras = duplex ? 24 : 12;
            var precios = Enumerable.Range(1, caras).Select(contadas => RegistroImpresiones.PrecioSoloLoQueSalio(new TrabajoImpresion
            {
                Tipo = TipoTrabajoImpresion.Impresion, Documento = "Doce.pdf", Pc = "", Cola = "", Tamano = "Carta", TipoPapel = "Normal",
                Calidad = "Normal", DetalleJson = "{}", Caras = caras, Paginas = caras, Hojas = 12, Duplex = duplex, CarasContadas = contadas,
                // Como lo deja la verificación: el costo, a lo que salió; el trabajo completo, $3.50 de costo al 100 % ($7).
                CostoCentavos = 350 * contadas / caras, MargenPorcentaje = 100, PrecioCentavos = 700,
            }, Costos(10)) ?? 700).ToList();
            for (var n = 1; n < precios.Count; n++)
                Assert.True(precios[n - 1] <= precios[n], $"{(duplex ? "Dúplex" : "Simple")}: salieron {n} caras ${precios[n - 1]} y {n + 1} caras ${precios[n]}.");
        }
    }

    /// <summary>Con 0 (como llega), todo igual que sin el mínimo de hojas: el precio y si se cobró el mínimo.</summary>
    [Fact]
    public void Con_cero_es_igual_que_antes()
    {
        var antes = new CostSettings { MinimumPrice = 2m, Scaling = ScalingMode.None };
        Assert.Equal(0, antes.MinimumSheets);
        foreach (var (paginas, cobertura, duplex) in new[] { (1, Casi, false), (3, Casi, false), (4, Casi, true), (2, Foto, false), (12, Casi, false) })
        {
            var a = Calcular(antes, paginas, cobertura, duplex);
            var b = Calcular(Costos(0), paginas, cobertura, duplex);
            Assert.Equal((a.Price, a.MinimumApplied), (b.Price, b.MinimumApplied));
        }
        Assert.Equal(0m, Costos(0).MinimumForSheets(3, 1m));
    }

    private static CostSettings ConPapel(CostSettings cfg, decimal porHoja)
    {
        foreach (var p in cfg.Papers)
            p.PackPrice = p.PackSheets * porHoja;
        return cfg;
    }

    [Fact]
    public void El_precio_especial_con_minimo_y_solo_lo_que_salio_tambien_lo_llevan()
    {
        var cfg = Costos(10);
        cfg.Special.ApplyMinimum = true;
        var tres = Calcular(cfg, 3, Casi);
        var especial = CostCalculator.SpecialPrice(tres.Total, tres.PaperCost, tres.Sides, tres.Price, cfg, tres.PaperMarginPercent, tres.Sheets);
        Assert.Equal(tres.Price, especial);
        cfg.Special.ApplyMinimum = false;
        Assert.True(CostCalculator.SpecialPrice(tres.Total, tres.PaperCost, tres.Sides, tres.Price, cfg, tres.PaperMarginPercent, tres.Sheets) < especial);

        // De 5 hojas ($10) salieron 2: por lo menos $2 × 2 (y nunca más que las 5).
        var t = new TrabajoImpresion
        {
            Tipo = TipoTrabajoImpresion.Impresion, Documento = "Atasco.pdf", Pc = "", Cola = "", Tamano = "Carta", TipoPapel = "Normal",
            Calidad = "Normal", DetalleJson = "{}", Caras = 5, Paginas = 5, CarasContadas = 2, CostoCentavos = 20, PrecioCentavos = 1000,
        };
        Assert.Equal(400L, RegistroImpresiones.PrecioSoloLoQueSalio(t, cfg));
        // 12 hojas a $7 y salieron 9 (revisión de #283): el tope es el trabajo llevado a 10 hojas ($5.84), no los $7 de todas.
        var doce = new TrabajoImpresion
        {
            Tipo = TipoTrabajoImpresion.Impresion, Documento = "Doce.pdf", Pc = "", Cola = "", Tamano = "Carta", TipoPapel = "Normal",
            Calidad = "Normal", DetalleJson = "{}", Caras = 12, Paginas = 12, Hojas = 12, CarasContadas = 9, CostoCentavos = 50, PrecioCentavos = 700,
        };
        Assert.Equal(584L, RegistroImpresiones.PrecioSoloLoQueSalio(doce, cfg));
    }

    [Fact]
    public async Task Al_registrar_y_en_la_configuracion()
    {
        var caja = _base.Pos.NuevaCaja("Caja 1");
        await using var db = _base.Contexto();
        var registro = _base.Registro(db);
        var costos = await registro.CostosAsync(PosDePrueba.Sucursal);
        var pedidos = CostosEnLaConfiguracion.De(costos) with { CobroMinimo = 2, MinimoDeHojas = 10 };
        await registro.GuardarCostosAsync(PosDePrueba.Sucursal, CostosEnLaConfiguracion.Aplicar(costos, pedidos));
        Assert.Equal(10, CostosEnLaConfiguracion.De(await registro.CostosAsync(PosDePrueba.Sucursal)).MinimoDeHojas);
        Assert.Contains("el mínimo de hojas", CostosEnLaConfiguracion.Cambios(costos, CostosEnLaConfiguracion.Aplicar(costos, pedidos)));
        // Una caja de antes no lo manda: se queda como está.
        Assert.Equal(7, CostosEnLaConfiguracion.Aplicar(new CostSettings { MinimumSheets = 7 }, pedidos with { MinimoDeHojas = null }).MinimumSheets);
        Assert.Throws<ArgumentException>(() => CostosEnLaConfiguracion.Aplicar(costos, pedidos with { MinimoDeHojas = -1 }));
        // Hasta 500 hojas (revisión de #283).
        Assert.Throws<ArgumentException>(() => CostosEnLaConfiguracion.Aplicar(costos, pedidos with { MinimoDeHojas = 501 }));

        TrabajoMedidoDto Tres(string documento) => new(Guid.NewGuid(), caja.Id, null, "PC-PRUEBA", "WF-6590", 7, documento, "cajero", Ahora,
            EstadoTrabajo.Impreso, new AjustesTrabajoDto("Standard", "Plain", "NorthAmericaLetter", 215.9, 279.4, false, false, 1, 1, true),
            Enumerable.Range(0, 3).Select(_ => new CoberturaPaginaDto(0, 0, 0, 0.001, 0.001, 93.5, false)).ToList(), true, null, null, Ahora.AddSeconds(-20));
        var conMinimo = await registro.RegistrarAsync(Tres("Tres hojas.pdf"));
        await registro.GuardarCostosAsync(PosDePrueba.Sucursal, CostosEnLaConfiguracion.Aplicar(costos, pedidos with { MinimoDeHojas = 0 }));
        var sinMinimo = await registro.RegistrarAsync(Tres("Tres hojas sin mínimo.pdf"));
        var diez = await registro.RegistrarAsync(Tres("Diez hojas.pdf") with
        {
            Paginas = Enumerable.Range(0, 10).Select(_ => new CoberturaPaginaDto(0, 0, 0, 0.001, 0.001, 93.5, false)).ToList(),
        });
        Assert.Equal((long)(Esperado(sinMinimo.PrecioCentavos / 100m, 3, diez.PrecioCentavos / 100m) * 100), conMinimo.PrecioCentavos);
        Assert.True(conMinimo.PrecioCentavos > sinMinimo.PrecioCentavos);
    }
}
