using PapeleriaPos.Impresiones.Medicion;

namespace PapeleriaPos.Impresiones.Pruebas;

/// <summary>
/// Con las curvas, el dueño (2026-12-01): un trabajo debe costar «al menos lo mismo que costaría un trabajo con apenas unos puntos menos de
/// tinta». Con una curva por tinta que baja de golpe (inventada para la prueba, <see cref="CurvaConBajadas"/>), entre 25 y 30 % y entre 75 y
/// 100 % de tinta el margen baja más rápido de lo que sube el costo, y más tinta cobraba menos. Ahora cada cara cobra por lo menos lo que
/// cobraría con menos tinta. Y con el mínimo de páginas, ninguna página debajo del cobro mínimo, aunque otra del trabajo lleve mucha tinta.
/// </summary>
public sealed class CurvasNuncaBajanTests
{
    /// <summary>Una curva por tinta inventada, con dos trechos donde el margen baja de golpe (25 → 30 % y 50 → 100 %).</summary>
    private static List<CurvePoint> CurvaConBajadas() =>
    [
        new(5, 250), new(20, 230), new(25, 220), new(30, 170), new(50, 130), new(100, 35), new(200, 25),
    ];

    /// <summary>Sin redondeo ni cobro mínimo, para ver los centavos; papel a $0.20, con o sin margen propio.</summary>
    private static CostSettings Costos(decimal? margenPapel = null, int minimoDePaginas = 0, decimal redondeo = 0, decimal minimo = 0)
    {
        var c = new CostSettings
        {
            Scaling = ScalingMode.ByCurves, RoundTo = redondeo, MinimumPrice = minimo, MinimumPages = minimoDePaginas, Extras = [],
        };
        c.Curves.ByCoverage = CurvaConBajadas();
        foreach (var p in c.Papers)
            (p.PackPrice, p.MarginPercent) = (p.PackSheets * 0.20m, margenPapel);
        return c;
    }

    private static PageCoverage BN(double tinta) => new(0, 0, 0, tinta / 100, tinta / 100, 93.5, false);

    private static PageCoverage Color(double tinta) => new(tinta / 400, tinta / 400, tinta / 400, tinta / 400, tinta / 100, 93.5, true);

    private static CostBreakdown Calcular(CostSettings cfg, IEnumerable<PageCoverage> paginas, bool color = false) =>
        CostCalculator.Calculate(new JobAnalysis(new JobSettings { Color = color }, paginas.ToList(), AnalysisLevel.Measured, null, null, TimeSpan.Zero), cfg);

    private static CostBreakdown Calcular(CostSettings cfg, int paginas, PageCoverage cobertura) =>
        Calcular(cfg, Enumerable.Repeat(cobertura, paginas), cobertura.HasColor);

    [Theory]
    [InlineData(null)]
    [InlineData(150.0)]
    public void Con_mas_tinta_nunca_cobra_menos(double? margenPapel)
    {
        var cfg = Costos((decimal?)margenPapel);
        var bajas = new List<string>();
        foreach (var (nombre, tope, pagina) in new (string, int, Func<double, PageCoverage>)[] { ("B/N", 100, BN), ("color", 400, Color) })
            foreach (var paginas in new[] { 1, 100 })
            {
                decimal antes = 0;
                for (var tinta = 1; tinta <= tope; tinta++)
                {
                    var precio = Calcular(cfg, paginas, pagina(tinta)).Price;
                    if (precio < antes)
                        bajas.Add($"{nombre}, {paginas} págs: {tinta - 1} % ${antes} y {tinta} % ${precio}");
                    antes = precio;
                }
            }
        Assert.True(bajas.Count == 0, $"{bajas.Count} bajadas:\n" + string.Join("\n", bajas.Take(10)));
    }

    /// <summary>Los dos trechos que encontró el barrido: el precio se queda parejo hasta que la curva lo alcanza.</summary>
    [Fact]
    public void Los_trechos_donde_la_curva_baja_se_quedan_parejos()
    {
        var cfg = Costos();
        var (a75, a100) = (Calcular(cfg, 100, BN(75)), Calcular(cfg, 100, BN(100)));
        Assert.True(a100.Price >= a75.Price, $"100 págs al 75 % ${a75.Price} y al 100 % ${a100.Price}.");
        Assert.Contains("al precio de menos tinta", a100.MarginTier);
        Assert.True(Calcular(cfg, 1, BN(30)).Price >= Calcular(cfg, 1, BN(25)).Price);
    }

    /// <summary>Donde la curva no baja, todo igual que antes: sin piso por tinta, el precio de la curva tal cual.</summary>
    [Fact]
    public void Fuera_de_los_trechos_queda_igual()
    {
        var cfg = Costos();
        foreach (var tinta in new[] { 1, 5, 10, 20, 25, 40, 50 })
        {
            var costo = Calcular(cfg, 1, BN(tinta));
            Assert.DoesNotContain("menos tinta", costo.MarginTier);
            // El precio es el de su margen: (costo − papel) × (1 + m) + papel × (1 + m), con el margen de la curva en su tinta.
            var margen = MarginCurves.Evaluate(cfg.Curves.ByCoverage, tinta)!.Value;
            Assert.Equal(Math.Round(costo.Total * (1 + margen / 100m), 2), Math.Round(costo.Price, 2));
        }
    }

    /// <summary>
    /// Con menos páginas que el mínimo, cada página por lo menos el cobro mínimo (el dueño: «ninguna página cuesta menos de $2»): 4 páginas de
    /// texto y una foto son 4 × $2 más la foto, no «$2 × 5 o lo calculado».
    /// </summary>
    [Fact]
    public void Con_el_minimo_de_paginas_cada_pagina_lleva_el_cobro_minimo()
    {
        var conMinimo = Costos(minimoDePaginas: 10, minimo: 2);
        var (texto, foto) = (BN(1), BN(90));
        var trabajo = Calcular(conMinimo, [texto, texto, texto, texto, foto]);
        var fotoSola = Calcular(Costos(), 1, foto).Price;
        Assert.True(fotoSola > 2m);
        Assert.Equal(Math.Round(8m + fotoSola, 2), Math.Round(trabajo.Price, 2));
        // Con el piso solo en el total salía menos: lo más alto entre lo calculado y $2 × 5.
        var sinMinimo = Calcular(Costos(), [texto, texto, texto, texto, foto]).Price;
        Assert.True(Math.Max(sinMinimo, 10m) < trabajo.Price, $"Sin el mínimo ${sinMinimo}, con él ${trabajo.Price}.");

        // Con 10 páginas o más, nada.
        var diez = Enumerable.Repeat(texto, 9).Append(foto).ToList();
        Assert.Equal(Calcular(Costos(minimo: 2), diez).Price, Calcular(conMinimo, diez).Price);
    }

    /// <summary>
    /// Con la curva de fábrica, que no baja de golpe, el piso por tinta nunca entra: el precio es el de antes (la misma cuenta que main), en
    /// B/N y en color, con pocas y con muchas caras (factor por caras distinto de 100 %).
    /// </summary>
    [Fact]
    public void Con_la_curva_de_fabrica_queda_igual_que_antes()
    {
        var cfg = new CostSettings { Scaling = ScalingMode.ByCurves };
        foreach (var paginas in new[] { 1, 5, 300 })
        {
            for (var tinta = 1; tinta <= 100; tinta++)
                Assert.DoesNotContain("menos tinta", Calcular(cfg, paginas, BN(tinta)).MarginTier);
            for (var tinta = 1; tinta <= 400; tinta += 3)
                Assert.DoesNotContain("menos tinta", Calcular(cfg, paginas, Color(tinta)).MarginTier);
        }
    }

    /// <summary>
    /// El piso por tinta con 2 por hoja, copias, páginas mezcladas (texto y una que crece), una mezcla de colores desigual y un factor por
    /// caras de 60 %: con más tinta, el precio nunca baja.
    /// </summary>
    [Fact]
    public void Con_mas_tinta_nunca_baja_en_cada_forma_del_trabajo()
    {
        var cfg = Costos();
        var conFactor = Costos();
        conFactor.Curves.BySides = [new(1, 60)];
        var casos = new (string Nombre, CostSettings Cfg, Func<int, CostBreakdown> Precio, int Tope)[]
        {
            ("2 por hoja", cfg, t => Calcular2(cfg, new JobSettings { PagesPerSheet = 2 }, Enumerable.Repeat(BN(t), 4)), 100),
            ("3 copias", cfg, t => Calcular2(cfg, new JobSettings { Copies = 3 }, Enumerable.Repeat(BN(t), 2)), 100),
            ("mezcladas", cfg, t => Calcular2(cfg, new JobSettings(), [BN(5), BN(5), BN(t)]), 100),
            ("CMYK desigual", cfg, t => Calcular2(cfg, new JobSettings { Color = true },
                [new PageCoverage(t * 0.006, t * 0.003, t * 0.001, 0, t / 100.0, 93.5, true)]), 400),
            ("factor 60 %", conFactor, t => Calcular(conFactor, 3, BN(t)), 100),
        };
        var bajas = new List<string>();
        foreach (var (nombre, _, precio, tope) in casos)
        {
            decimal antes = 0;
            for (var tinta = 1; tinta <= tope; tinta++)
            {
                var ahora = precio(tinta).Price;
                if (ahora < antes)
                    bajas.Add($"{nombre}: {tinta - 1} % ${antes} y {tinta} % ${ahora}");
                antes = ahora;
            }
        }
        Assert.True(bajas.Count == 0, $"{bajas.Count} bajadas:\n" + string.Join("\n", bajas.Take(10)));
    }

    private static CostBreakdown Calcular2(CostSettings cfg, JobSettings ajustes, IEnumerable<PageCoverage> paginas) =>
        CostCalculator.Calculate(new JobAnalysis(ajustes, paginas.ToList(), AnalysisLevel.Measured, null, null, TimeSpan.Zero), cfg);
}
