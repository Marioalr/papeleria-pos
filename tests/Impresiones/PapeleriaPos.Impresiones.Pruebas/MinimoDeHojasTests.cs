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

    private static CostSettings Costos(int minimoDeHojas) => new() { MinimumPrice = 2m, MinimumSheets = minimoDeHojas, Scaling = ScalingMode.None };

    private static CostBreakdown Calcular(CostSettings cfg, int paginas, PageCoverage cobertura, bool duplex = false, int copias = 1) =>
        CostCalculator.Calculate(new JobAnalysis(new JobSettings { Color = false, Duplex = duplex, Copies = copias },
            Enumerable.Repeat(cobertura, paginas).ToList(), AnalysisLevel.Measured, null, null, TimeSpan.Zero), cfg);

    [Fact]
    public void Con_menos_hojas_cobra_el_minimo_por_cada_hoja()
    {
        var sinMinimo = Calcular(Costos(0), 3, Casi);
        Assert.True(sinMinimo.Price < 6m, $"Sin el mínimo de hojas salía {sinMinimo.Price}.");

        // 3 hojas con el mínimo de 10: $2 × 3.
        var tres = Calcular(Costos(10), 3, Casi);
        Assert.Equal((6m, true), (tres.Price, tres.MinimumApplied));
        // 3 págs × 3 copias: 9 hojas, $18.
        Assert.Equal(18m, Calcular(Costos(10), 3, Casi, copias: 3).Price);
        // Dúplex: son hojas, no caras. 4 páginas en 2 hojas: $4.
        Assert.Equal(4m, Calcular(Costos(10), 4, Casi, duplex: true).Price);
        // 10 hojas o más: como siempre.
        Assert.Equal(Calcular(Costos(0), 10, Casi).Price, Calcular(Costos(10), 10, Casi).Price);
        // Con mucha tinta sale más: no baja.
        var foto = Calcular(Costos(0), 2, Foto);
        Assert.True(foto.Price > 4m, $"La foto salía {foto.Price}.");
        Assert.Equal(foto.Price, Calcular(Costos(10), 2, Foto).Price);
    }

    [Fact]
    public void El_precio_especial_con_minimo_y_solo_lo_que_salio_tambien_lo_llevan()
    {
        var cfg = Costos(10);
        cfg.Special.ApplyMinimum = true;
        var tres = Calcular(cfg, 3, Casi);
        Assert.Equal(6m, CostCalculator.SpecialPrice(tres.Total, tres.PaperCost, tres.Sides, tres.Price, cfg, tres.PaperMarginPercent, tres.Sheets));
        cfg.Special.ApplyMinimum = false;
        Assert.True(CostCalculator.SpecialPrice(tres.Total, tres.PaperCost, tres.Sides, tres.Price, cfg, tres.PaperMarginPercent, tres.Sheets) < 6m);

        // De 5 hojas salieron 2: por lo menos $4 (y nunca más que las 5).
        var t = new TrabajoImpresion
        {
            Tipo = TipoTrabajoImpresion.Impresion, Documento = "Atasco.pdf", Pc = "", Cola = "", Tamano = "Carta", TipoPapel = "Normal",
            Calidad = "Normal", DetalleJson = "{}", Caras = 5, Paginas = 5, CarasContadas = 2, CostoCentavos = 20, PrecioCentavos = 1000,
        };
        Assert.Equal(400L, RegistroImpresiones.PrecioSoloLoQueSalio(t, cfg));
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

        var medido = new TrabajoMedidoDto(Guid.NewGuid(), caja.Id, null, "PC-PRUEBA", "WF-6590", 7, "Tres hojas.pdf", "cajero", Ahora, EstadoTrabajo.Impreso,
            new AjustesTrabajoDto("Standard", "Plain", "NorthAmericaLetter", 215.9, 279.4, false, false, 1, 1, true),
            Enumerable.Range(0, 3).Select(_ => new CoberturaPaginaDto(0, 0, 0, 0.001, 0.001, 93.5, false)).ToList(), true, null, null, Ahora.AddSeconds(-20));
        var trabajo = await registro.RegistrarAsync(medido);
        Assert.Equal(600L, trabajo.PrecioCentavos);
    }
}
