using PapeleriaPos.Impresiones.Medicion;

namespace PapeleriaPos.Impresiones.Pruebas;

/// <summary>
/// Con las curvas (como cobra la tienda), el dueño (2026-12-01): un trabajo debe costar «al menos lo mismo que costaría un trabajo con apenas
/// unos puntos menos de tinta». Con su curva por tinta (5 % → 370 … 200 % → 30), entre 25 y 30 % y entre 75 y 100 % de tinta el margen baja más
/// rápido de lo que sube el costo: 100 páginas al 100 % salían en unos $429 y al 75 % en unos $450. Ahora cada cara cobra por lo menos lo que
/// cobraría con menos tinta. Y con el mínimo de páginas, ninguna página debajo del cobro mínimo, aunque otra del trabajo lleve mucha tinta.
/// </summary>
public sealed class CurvasNuncaBajanTests
{
    /// <summary>La curva por tinta de la tienda (foto del dueño, 2026-12-01).</summary>
    private static List<CurvePoint> CurvaDeLaTienda() =>
    [
        new(5, 370), new(10, 350), new(15, 330), new(20, 315), new(25, 300), new(30, 250), new(35, 225), new(40, 200), new(45, 190), new(50, 175),
        new(100, 50), new(200, 30),
    ];

    /// <summary>Sin redondeo ni cobro mínimo, para ver los centavos; papel a $0.20, con o sin margen propio.</summary>
    private static CostSettings Costos(decimal? margenPapel = null, int minimoDePaginas = 0, decimal redondeo = 0, decimal minimo = 0)
    {
        var c = new CostSettings
        {
            Scaling = ScalingMode.ByCurves, RoundTo = redondeo, MinimumPrice = minimo, MinimumPages = minimoDePaginas, Extras = [],
        };
        c.Curves.ByCoverage = CurvaDeLaTienda();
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
    public void Los_trechos_de_la_curva_de_la_tienda_se_quedan_parejos()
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
        // Sin la regla por página salía menos: lo calculado ya pasaba de $10.
        var sinMinimo = Calcular(Costos(), [texto, texto, texto, texto, foto]).Price;
        Assert.True(sinMinimo > 10m && sinMinimo < trabajo.Price, $"Sin el mínimo ${sinMinimo}, con él ${trabajo.Price}.");

        // Con 10 páginas o más, nada.
        var diez = Enumerable.Repeat(texto, 9).Append(foto).ToList();
        Assert.Equal(Calcular(Costos(minimo: 2), diez).Price, Calcular(conMinimo, diez).Price);
    }
}
