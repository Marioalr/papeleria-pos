using PapeleriaPos.Impresiones.Medicion;

namespace PapeleriaPos.Impresiones.Pruebas;

/// <summary>
/// La regla del dueño (2026-11-30): el precio de una impresión nunca baja al crecer el trabajo. El barrido de ese día encontró dos escalones
/// que ya estaban: con el cobro mínimo «solo a lo de una cara», 1 página $2 y 2 páginas $1; y por tramos del costo del trabajo, 24 páginas
/// de mucha tinta $196 y 25 páginas $184. De 1 a 40 páginas, con poca, media y mucha tinta, en simple y dúplex, con cada modo del margen,
/// los dos alcances del mínimo, con el papel en $0 y a $0.20, con y sin margen de papel (general y por papel); y el precio especial. Sin el
/// mínimo de páginas: su salto en N hojas es decisión del dueño («es preferible el salto hacia arriba»).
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

    /// <summary>
    /// Los papeles: en $0; a $0.20 sin margen propio; a $0.20 con margen general de 400 %; a $0.50 con margen propio de 150 % (la tienda usa
    /// margen por papel). La segunda revisión del #283 encontró que con margen de papel, con más tinta, el piso bajaba.
    /// </summary>
    private static IEnumerable<(string Nombre, CostSettings Cfg)> Papeles(ScalingMode modo, MinimumScope alcance = MinimumScope.SinglePage)
    {
        foreach (var (nombre, porHoja, general, propio) in new (string, decimal, decimal?, decimal?)[]
                 {
                     ("papel $0", 0m, null, null), ("papel $0.20", 0.20m, null, null), ("papel $0.20 margen general 400 %", 0.20m, 400m, null),
                     ("papel $0.50 margen propio 150 %", 0.50m, null, 150m),
                 })
        {
            var cfg = new CostSettings { Scaling = modo, MinimumApplies = alcance, PaperMarginPercent = general };
            foreach (var p in cfg.Papers)
                (p.PackPrice, p.MarginPercent) = (p.PackSheets * porHoja, propio);
            yield return (nombre, cfg);
        }
    }

    [Theory]
    [MemberData(nameof(Modos))]
    public void Al_crecer_el_trabajo_el_precio_nunca_baja(ScalingMode modo)
    {
        var escalones = new List<string>();
        foreach (var alcance in new[] { MinimumScope.SinglePage, MinimumScope.AllJobs })
            foreach (var (papel, cfg) in Papeles(modo, alcance))
                {
                    foreach (var (tinta, cobertura) in Tintas)
                        foreach (var duplex in new[] { false, true })
                        {
                            var cotizados = Enumerable.Range(1, 40).Select(n => Cotizar(cfg, n, cobertura, duplex)).ToList();
                            for (var n = 1; n < cotizados.Count; n++)
                            {
                                var (antes, despues) = (cotizados[n - 1], cotizados[n]);
                                var donde = $"{papel}, {alcance}, {tinta}, {(duplex ? "dúplex" : "simple")}";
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
        foreach (var (papel, cfg) in Papeles(modo))
            foreach (var paginas in new[] { 1, 3, 10, 25, 60 })
                foreach (var color in new[] { false, true })
                    foreach (var duplex in new[] { false, true })
                    {
                        decimal? antes = null;
                        double tintaAntes = 0;
                        // A color, la tinta pasa de 100 % (hasta 300 %: los tres canales llenos y negro).
                        for (var t = 0.01; t <= (color ? 3.0 : 1.0); t += 0.01)
                        {
                            var cobertura = color ? new PageCoverage(t / 3, t / 3, t / 3, t / 4, t, 1, true) : new PageCoverage(0, 0, 0, t, t, 1, false);
                            var precio = Cotizar(cfg, paginas, cobertura, duplex).Cost.Price;
                            if (antes is { } a && precio < a)
                                escalones.Add($"{papel}, {paginas} págs, {(color ? "color" : "B/N")}, {(duplex ? "dúplex" : "simple")}: "
                                    + $"tinta {tintaAntes:P0} ${a} y {t:P0} ${precio}");
                            (antes, tintaAntes) = (precio, t);
                        }
                    }
        Assert.True(escalones.Count == 0, $"{escalones.Count} escalones con {modo}:\n" + string.Join("\n", escalones.Take(10)));
    }

    private static decimal Precio(CostSettings cfg, IReadOnlyList<PageCoverage> paginas, bool color, int copias = 1, int porHoja = 1, int poster = 1,
        bool duplex = false) =>
        QuoteCalculator.Calculate(paginas, new QuoteOptions { Color = color, Copies = copias, PagesPerSheet = porHoja, PosterSheets = poster, Duplex = duplex }, cfg)
            .Cost.Price;

    private static void NuncaBaja(List<string> escalones, string donde, IEnumerable<decimal> precios)
    {
        var lista = precios.ToList();
        for (var n = 1; n < lista.Count; n++)
            if (lista[n] < lista[n - 1])
                escalones.Add($"{donde}: {n} → {n + 1}: ${lista[n - 1]} y ${lista[n]}");
    }

    /// <summary>
    /// Trabajos grandes y otras formas de crecer (segunda revisión del #283): cruzar los tramos de $100, $500 y $1,000 (hasta 260 páginas de
    /// mucha tinta), más copias, páginas mezcladas (poca y mucha tinta), 2 por hoja y póster; por tramos del trabajo y de cada hoja, con
    /// cada papel.
    /// </summary>
    [Theory]
    [InlineData(ScalingMode.ByJobCost)]
    [InlineData(ScalingMode.BySheetCost)]
    public void Con_copias_paginas_mezcladas_2_por_hoja_poster_y_trabajos_grandes_nunca_baja(ScalingMode modo)
    {
        var (poca, mucha) = (Tintas[0].Cobertura, Tintas[2].Cobertura);
        var escalones = new List<string>();
        foreach (var (papel, cfg) in Papeles(modo, MinimumScope.AllJobs))
        {
            NuncaBaja(escalones, $"{papel}, páginas de mucha tinta", Enumerable.Range(1, 260).Select(n => Precio(cfg, Enumerable.Repeat(mucha, n).ToList(), true)));
            NuncaBaja(escalones, $"{papel}, dúplex de mucha tinta",
                Enumerable.Range(1, 260).Select(n => Precio(cfg, Enumerable.Repeat(mucha, n).ToList(), true, duplex: true)));
            NuncaBaja(escalones, $"{papel}, dúplex mezclado",
                Enumerable.Range(1, 160).Select(n => Precio(cfg, Enumerable.Range(0, n).Select(i => i % 2 == 0 ? mucha : poca).ToList(), true, duplex: true)));
            NuncaBaja(escalones, $"{papel}, copias de 3 páginas", Enumerable.Range(1, 40).Select(n => Precio(cfg, [mucha, mucha, poca], true, copias: n)));
            NuncaBaja(escalones, $"{papel}, páginas mezcladas",
                Enumerable.Range(1, 120).Select(n => Precio(cfg, Enumerable.Range(0, n).Select(i => i % 2 == 0 ? mucha : poca).ToList(), true)));
            NuncaBaja(escalones, $"{papel}, 2 por hoja", Enumerable.Range(1, 120).Select(n => Precio(cfg, Enumerable.Repeat(mucha, n).ToList(), true, porHoja: 2)));
            NuncaBaja(escalones, $"{papel}, póster 2×2", Enumerable.Range(1, 40).Select(n => Precio(cfg, Enumerable.Repeat(mucha, n).ToList(), true, poster: 4)));
        }
        Assert.True(escalones.Count == 0, $"{escalones.Count} escalones con {modo}:\n" + string.Join("\n", escalones.Take(10)));
        // Sí se cruzaron los tramos de $500 y $1,000.
        var grande = QuoteCalculator.Calculate(Enumerable.Repeat(mucha, 260).ToList(), new QuoteOptions { Color = true }, new CostSettings()).Cost;
        Assert.True(grande.Total > 1000m, $"260 páginas cuestan ${grande.Total}.");
    }

    /// <summary>Tres tramos con uno corto (de $100 a $105): el trecho parejo del primero cruza el segundo y sigue sin bajar.</summary>
    [Fact]
    public void Tres_tramos_con_uno_corto_nunca_baja()
    {
        var cfg = new CostSettings { Scaling = ScalingMode.ByJobCost, JobCostTiers = [new() { From = 0, Margin = 100 }, new() { From = 100, Margin = 80 }, new() { From = 105, Margin = 60 }] };
        var escalones = new List<string>();
        NuncaBaja(escalones, "páginas de mucha tinta", Enumerable.Range(1, 60).Select(n => Precio(cfg, Enumerable.Repeat(Tintas[2].Cobertura, n).ToList(), true)));
        var tintas = Enumerable.Range(1, 300).Select(i => i / 100.0).ToList();
        NuncaBaja(escalones, "25 páginas, más tinta",
            tintas.Select(t => Precio(cfg, Enumerable.Repeat(new PageCoverage(t / 3, t / 3, t / 3, t / 4, t, 1, true), 25).ToList(), true)));
        Assert.True(escalones.Count == 0, string.Join("\n", escalones.Take(10)));
    }

    /// <summary>
    /// Fuera del trecho parejo, igual que antes al centavo: el precio es el de siempre (costo con su margen, cobro mínimo para todo) salvo
    /// donde el de siempre queda debajo de lo más alto de un tramo de antes. De 1 a 260 páginas de mucha tinta, por tramos del trabajo.
    /// </summary>
    [Fact]
    public void Fuera_del_trecho_parejo_es_igual_que_antes_al_centavo()
    {
        var cfg = new CostSettings { Scaling = ScalingMode.ByJobCost, MinimumApplies = MinimumScope.AllJobs };
        var tramos = cfg.JobCostTiers.OrderBy(t => t.From).ToList();
        var dentro = 0;
        for (var n = 1; n <= 260; n++)
        {
            var c = QuoteCalculator.Calculate(Enumerable.Repeat(Tintas[2].Cobertura, n).ToList(), new QuoteOptions { Color = true }, cfg).Cost;
            var deSiempre = Math.Max(CostCalculator.PriceFor(c.Total, c.MarginPercent, cfg.RoundTo, c.PaperCost, c.PaperMarginPercent), cfg.MinimumPrice);
            var piso = Enumerable.Range(1, tramos.Count - 1).Where(j => tramos[j].From <= c.Total)
                .Select(j => CostCalculator.PriceFor(tramos[j].From, tramos[j - 1].Margin, cfg.RoundTo)).DefaultIfEmpty(0).Max();
            if (deSiempre >= piso)
                Assert.Equal(deSiempre, c.Price);
            else
            {
                Assert.Equal(piso, c.Price);
                dentro++;
            }
        }
        Assert.True(dentro > 0, "Ningún trabajo cayó en un trecho parejo.");
    }
}
