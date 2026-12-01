using PapeleriaPos.Impresiones.Medicion;

namespace PapeleriaPos.Impresiones.Pruebas;

/// <summary>
/// La regla del dueño (2026-11-30): el precio de una impresión nunca baja al crecer el trabajo. El barrido de ese día encontró dos escalones
/// que ya estaban: con el cobro mínimo «solo a lo de una cara», 1 página $2 y 2 páginas $1; y por tramos del costo del trabajo, 24 páginas
/// de mucha tinta $196 y 25 páginas $184. De 1 a 40 páginas, con poca, media y mucha tinta, en simple y dúplex, con cada modo del margen,
/// los dos alcances del mínimo, con el papel en $0 y a $0.20; y el precio especial. Sin el mínimo de hojas: su salto en N hojas está por
/// decidir con el dueño (la regla tal cual, con tope, o sin umbral).
/// </summary>
public sealed class PrecioNuncaBajaTests
{
    private static readonly (string Nombre, PageCoverage Cobertura)[] Tintas =
    [
        ("poca", new(0, 0, 0, 0.01, 0.01, 1, false)),
        ("media", new(0, 0, 0, 0.10, 0.10, 1, false)),
        ("mucha", new(0.3, 0.3, 0.3, 0.2, 0.5, 1, true)),
    ];

    private static QuoteResult Cotizar(CostSettings cfg, int paginas, PageCoverage cobertura, bool duplex) =>
        QuoteCalculator.Calculate(Enumerable.Repeat(cobertura, paginas).ToList(),
            new QuoteOptions { Color = cobertura.HasColor, Duplex = duplex }, cfg);

    public static TheoryData<ScalingMode> Modos => [ScalingMode.None, ScalingMode.ByJobCost, ScalingMode.BySheetCost, ScalingMode.ByCurves];

    [Theory]
    [MemberData(nameof(Modos))]
    public void Al_crecer_el_trabajo_el_precio_nunca_baja(ScalingMode modo)
    {
        var escalones = new List<string>();
        foreach (var papel in new[] { 0m, 0.20m })
            foreach (var alcance in new[] { MinimumScope.SinglePage, MinimumScope.AllJobs })
                foreach (var minimoDeHojas in new[] { 0 })
                {
                    var cfg = new CostSettings { Scaling = modo, MinimumApplies = alcance, MinimumSheets = minimoDeHojas };
                    foreach (var p in cfg.Papers)
                        p.PackPrice = p.PackSheets * papel;
                    foreach (var (tinta, cobertura) in Tintas)
                        foreach (var duplex in new[] { false, true })
                        {
                            var cotizados = Enumerable.Range(1, 40).Select(n => Cotizar(cfg, n, cobertura, duplex)).ToList();
                            for (var n = 1; n < cotizados.Count; n++)
                            {
                                var (antes, despues) = (cotizados[n - 1], cotizados[n]);
                                var donde = $"papel ${papel}, {alcance}, mínimo de hojas {minimoDeHojas}, {tinta}, {(duplex ? "dúplex" : "simple")}";
                                if (despues.Cost.Price < antes.Cost.Price)
                                    escalones.Add($"{donde}: {n} págs ${antes.Cost.Price} y {n + 1} págs ${despues.Cost.Price}");
                                if (despues.SpecialPrice < antes.SpecialPrice)
                                    escalones.Add($"especial, {donde}: {n} págs ${antes.SpecialPrice} y {n + 1} págs ${despues.SpecialPrice}");
                            }
                        }
                }
        Assert.True(escalones.Count == 0, $"{escalones.Count} escalones con {modo}:\n" + string.Join("\n", escalones.Take(10)));
    }

    /// <summary>Los dos que encontró el barrido, con los costos de fábrica.</summary>
    [Fact]
    public void Los_dos_escalones_del_barrido_ya_no_estan()
    {
        // Cobro mínimo «solo a lo de una cara»: 2 páginas ya no cuestan menos que 1.
        var unaCara = new CostSettings { MinimumApplies = MinimumScope.SinglePage, Scaling = ScalingMode.None };
        var (una, dos) = (Cotizar(unaCara, 1, Tintas[0].Cobertura, false).Cost, Cotizar(unaCara, 2, Tintas[0].Cobertura, false).Cost);
        Assert.Equal(unaCara.MinimumPrice, una.Price);
        Assert.True(dos.Price >= una.Price, $"1 página ${una.Price} y 2 páginas ${dos.Price}.");

        // Por tramos del costo del trabajo: al cruzar de tramo, por lo menos lo del más grande del tramo de antes.
        var tramos = new CostSettings { Scaling = ScalingMode.ByJobCost };
        var precios = Enumerable.Range(1, 40).Select(n => Cotizar(tramos, n, Tintas[2].Cobertura, false).Cost).ToList();
        var cruce = Enumerable.Range(1, precios.Count - 1).FirstOrDefault(n => precios[n].MarginPercent < precios[n - 1].MarginPercent);
        Assert.True(cruce > 0, "Ningún trabajo de 1 a 40 páginas cruzó de tramo.");
        Assert.True(precios[cruce].Price >= precios[cruce - 1].Price, $"{cruce} págs ${precios[cruce - 1].Price} y {cruce + 1} págs ${precios[cruce].Price}.");
        // El tramo se queda: el margen sí baja (lo que cambia es el piso).
        Assert.True(precios[cruce].MarginPercent < precios[cruce - 1].MarginPercent);
    }

    /// <summary>
    /// Con más tinta tampoco baja (el dueño, 2026-11-30: «dos impresiones casi con la misma tinta y la que tenía un poco más salía más
    /// barata»): con las mismas páginas, la tinta sube de 1 % a 100 % en pasos chicos, en simple y dúplex, con cada modo del margen.
    /// </summary>
    [Theory]
    [MemberData(nameof(Modos))]
    public void Con_mas_tinta_el_precio_nunca_baja(ScalingMode modo)
    {
        var escalones = new List<string>();
        foreach (var papel in new[] { 0m, 0.20m })
            foreach (var paginas in new[] { 1, 3, 10, 25, 60 })
                foreach (var color in new[] { false, true })
                    foreach (var duplex in new[] { false, true })
                    {
                        var cfg = new CostSettings { Scaling = modo };
                        foreach (var p in cfg.Papers)
                            p.PackPrice = p.PackSheets * papel;
                        decimal? antes = null;
                        double tintaAntes = 0;
                        for (var t = 0.01; t <= 1.0; t += 0.01)
                        {
                            var cobertura = color ? new PageCoverage(t / 3, t / 3, t / 3, t / 4, t, 1, true) : new PageCoverage(0, 0, 0, t, t, 1, false);
                            var precio = Cotizar(cfg, paginas, cobertura, duplex).Cost.Price;
                            if (antes is { } a && precio < a)
                                escalones.Add($"papel ${papel}, {paginas} págs, {(color ? "color" : "B/N")}, {(duplex ? "dúplex" : "simple")}: "
                                    + $"tinta {tintaAntes:P0} ${a} y {t:P0} ${precio}");
                            (antes, tintaAntes) = (precio, t);
                        }
                    }
        Assert.True(escalones.Count == 0, $"{escalones.Count} escalones con {modo}:\n" + string.Join("\n", escalones.Take(10)));
    }
}
