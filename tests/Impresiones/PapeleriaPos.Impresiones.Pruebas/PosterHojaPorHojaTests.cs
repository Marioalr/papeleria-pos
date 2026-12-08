using System.Text.Json;
using PapeleriaPos.Impresiones.Contratos;
using PapeleriaPos.Impresiones.Medicion;

namespace PapeleriaPos.Impresiones.Pruebas;

/// <summary>
/// P3-a de la investigación de los mosaicos (2026-12-07): con póster, la tinta de cada hoja, solo para verla. Las celdas de 12×12 se juntan en
/// hojas aquí (en Linux, como el resto del cálculo); el dibujo que las llena vive en el proyecto de Windows. El precio, el margen, el tramo, los
/// pisos, la tinta por canal y las caras a color no cambian con las hojas. Números inventados.
/// </summary>
public class PosterHojaPorHojaTests
{
    /// <summary>
    /// Llena las celdas como el dibujo (en B/N: gris y K iguales a la fracción de tinta de cada píxel), con <paramref name="tinta"/> por píxel.
    /// </summary>
    static InkCells Celdas(int ancho, int alto, Func<int, int, double> tinta)
    {
        var celdas = new InkCells(ancho, alto);
        var fila = InkCells.CeldaDe(alto);
        var columna = InkCells.CeldaDe(ancho);
        for (int y = 0; y < alto; y++)
            for (int x = 0; x < ancho; x++)
            {
                double t = tinta(x, y);
                int i = fila[y] * InkCells.N + columna[x];
                celdas.K[i] += t;
                celdas.Gray[i] += t;
            }
        return celdas;
    }

    [Theory]
    [InlineData(2550, 3300)]
    [InlineData(1001, 7)]
    [InlineData(13, 131)]
    [InlineData(12, 12)]
    public void Los_bordes_de_las_hojas_son_los_de_las_celdas(int ancho, int alto)
    {
        foreach (var n in new[] { 1, 2, 3, 4 })
            for (int r = 0; r <= n; r++)
            {
                Assert.Equal(InkCells.Borde(ancho, r, n), InkCells.Borde(ancho, r * InkCells.N / n));
                Assert.Equal(InkCells.Borde(alto, r, n), InkCells.Borde(alto, r * InkCells.N / n));
            }
    }

    [Fact]
    public void Las_hojas_conservan_la_tinta_y_el_corte_es_el_directo()
    {
        // 101 × 131 píxeles (no se dividen entre 12): la mitad de arriba negra hasta el borde exacto de las hojas de 2×2.
        int ancho = 101, alto = 131, mitad = InkCells.Borde(alto, 1, 2);
        var celdas = Celdas(ancho, alto, (x, y) => y < mitad ? 1 : 0);

        var hojas = PosterGrid.Sheets(celdas, 4)!;

        Assert.Equal([1.0, 1.0, 0.0, 0.0], hojas.Select(h => h.K));
        // La tinta se conserva: lo de cada hoja por sus píxeles es lo de la página.
        double pagina = celdas.K.Sum(), suma = 0;
        for (int r = 0; r < 2; r++)
            for (int q = 0; q < 2; q++)
                suma += hojas[r * 2 + q].K * (InkCells.Borde(alto, r + 1, 2) - InkCells.Borde(alto, r, 2))
                    * (InkCells.Borde(ancho, q + 1, 2) - InkCells.Borde(ancho, q, 2));
        Assert.Equal(pagina, suma, 6);
    }

    [Fact]
    public void De_dos_hojas_se_parte_a_lo_largo_del_lado_largo()
    {
        var deAlto = PosterGrid.Sheets(Celdas(60, 120, (_, y) => y < 60 ? 1 : 0), 2)!;
        var acostada = PosterGrid.Sheets(Celdas(120, 60, (x, _) => x < 60 ? 1 : 0), 2)!;

        Assert.Equal([1.0, 0.0], deAlto.Select(h => h.K));
        Assert.Equal([1.0, 0.0], acostada.Select(h => h.K));
        Assert.Null(PosterGrid.Sheets(Celdas(12, 12, (_, _) => 1), 3));
    }

    [Fact]
    public void En_Cotizar_una_pagina_del_tamano_del_area_imprimible_da_lo_mismo_que_el_corte_directo()
    {
        // 3×3: 6 hojas al 80 % y 3 (la fila de abajo) al 20 %.
        int ancho = 120, alto = 156;
        var celdas = Celdas(ancho, alto, (_, y) => y < InkCells.Borde(alto, 2, 3) ? 0.8 : 0.2);
        var (imprimibleAncho, imprimibleAlto) = QuoteCalculator.PrintableIn(PaperSize.Carta);

        var directo = PosterGrid.Sheets(celdas, 9)!;
        var ajustado = PosterGrid.SheetsOfFittedPage(celdas, imprimibleAncho, imprimibleAlto, imprimibleAncho, imprimibleAlto, 9)!;

        Assert.Equal(directo.Select(h => Math.Round(h.K, 9)), ajustado.Select(h => Math.Round(h.K, 9)));
        Assert.Equal([0.8, 0.8, 0.8, 0.8, 0.8, 0.8, 0.2, 0.2, 0.2], directo.Select(h => Math.Round(h.K, 9)));
    }

    [Fact]
    public void En_Cotizar_una_pagina_que_no_es_carta_conserva_su_tinta_ajustada()
    {
        // Una página A4 acostada, llena al 50 %, en carta: lo de las 4 hojas suma la tinta de la página por el área que ocupa ya ajustada.
        double anchoPulg = 297 / 25.4, altoPulg = 210 / 25.4;
        var celdas = Celdas(240, 170, (_, _) => 0.5);
        var (imprimibleAncho, imprimibleAlto) = QuoteCalculator.PrintableIn(PaperSize.Carta);

        var hojas = PosterGrid.SheetsOfFittedPage(celdas, anchoPulg, altoPulg, imprimibleAncho, imprimibleAlto, 4)!;

        double areaHoja = imprimibleAncho * imprimibleAlto / 4;
        double ocupa = QuoteCalculator.PrintedArea(new PageCoverage(0, 0, 0, 0.5, 0.5, 1, false) { WidthIn = anchoPulg, HeightIn = altoPulg },
            imprimibleAncho, imprimibleAlto);
        Assert.Equal(0.5 * ocupa, hojas.Sum(h => h.K * areaHoja), 6);
    }

    [Theory]
    [InlineData(4, new[] { 0.6, 0.62, 0.58, 0.6 }, "Póster 2×2: las 4 hojas con ≈60 % de tinta.")]
    [InlineData(9, new[] { 0.8, 0.8, 0.8, 0.8, 0.8, 0.8, 0.2, 0.2, 0.2 }, "Póster 3×3: 6 hojas con ≈80 % de tinta y 3 con ≈20 %.")]
    [InlineData(16, new[] { 0.05, 0.1, 0.2, 0.3, 0.4, 0.5, 0.6, 0.7, 0.8, 0.9, 0.95, 0.9, 0.8, 0.7, 0.6, 0.5 },
        "Póster 4×4: 16 hojas de 5 % a 95 % de tinta.")]
    [InlineData(2, new[] { 0.9, 0.1 }, "Póster 2×1: 1 hoja con ≈90 % de tinta y 1 con ≈10 %.")]
    public void La_ficha_dice_las_hojas_en_uno_o_dos_grupos_o_el_rango(int poster, double[] tintas, string texto)
    {
        var hojas = tintas.Select(t => new SheetCoverage(0, 0, 0, t, t)).ToList();

        Assert.Equal(texto, PosterGrid.Texto(poster, hojas, color: false));
    }

    // ── El precio no cambia ──

    static JobAnalysis Poster(bool conHojas, bool color = true, int sheets = 9)
    {
        var hojas = Enumerable.Repeat(new SheetCoverage(0, 0, 0, 0.8, 0.8), 6).Concat(Enumerable.Repeat(new SheetCoverage(0, 0, 0, 0.2, 0.2), 3)).ToList();
        var pagina = new PageCoverage(0.01, 0.02, 0.03, 0.6, 0.61, 93.5, color) { Sheets = conHojas ? hojas : null };
        return new JobAnalysis(new JobSettings { Color = color, PosterSheets = sheets }, [pagina], AnalysisLevel.Measured, null, null, TimeSpan.Zero);
    }

    static string Todo(CostBreakdown c) => JsonSerializer.Serialize(c);

    [Theory]
    [InlineData(ScalingMode.ByCurves, true)]
    [InlineData(ScalingMode.ByCurves, false)]
    [InlineData(ScalingMode.ByJobCost, true)]
    [InlineData(ScalingMode.BySheetCost, false)]
    [InlineData(ScalingMode.None, true)]
    public void Con_o_sin_las_hojas_el_calculo_sale_identico(ScalingMode modo, bool color)
    {
        var cfg = new CostSettings { Scaling = modo, MinimumPages = 10 };

        var sin = CostCalculator.Calculate(Poster(false, color), cfg);
        var con = CostCalculator.Calculate(Poster(true, color), cfg);

        // Precio, margen, tramo, pisos, tinta por canal y caras a color: todo igual.
        Assert.Equal(Todo(sin), Todo(con));
        Assert.Equal(JsonSerializer.Serialize(PageCosts.Compute(sin, Poster(false, color).Settings, Poster(false, color).Pages)),
            JsonSerializer.Serialize(PageCosts.Compute(con, Poster(true, color).Settings, Poster(true, color).Pages)));
        // «Solo lo que salió» (5 de las 9 caras), con lo guardado: lo mismo.
        Assert.Equal(CostCalculator.PriceWithFloors(sin.Total, sin.PaperCost, 5, sin.MarginPercent, cfg, sin.PaperMarginPercent),
            CostCalculator.PriceWithFloors(con.Total, con.PaperCost, 5, con.MarginPercent, cfg, con.PaperMarginPercent));
    }

    [Fact]
    public void Las_caras_a_color_del_poster_siguen_contando_todas_sus_hojas()
    {
        // Una página a color en 3×3, con 3 hojas en blanco: las 9 caras cuentan a color, como hoy (la calibración las compara con el contador).
        var hojas = Enumerable.Repeat(new SheetCoverage(0.3, 0.3, 0.3, 0.1, 0.4), 6).Concat(Enumerable.Repeat(new SheetCoverage(0, 0, 0, 0, 0), 3)).ToList();
        var pagina = new PageCoverage(0.2, 0.2, 0.2, 0.07, 0.27, 93.5, true);
        JobAnalysis Con(IReadOnlyList<SheetCoverage>? h) =>
            new(new JobSettings { Color = true, PosterSheets = 9 }, [pagina with { Sheets = h }], AnalysisLevel.Measured, null, null, TimeSpan.Zero);

        var cfg = new CostSettings();
        Assert.Equal(9, CostCalculator.Calculate(Con(hojas), cfg).ColorSides);
        Assert.Equal(9, CostCalculator.Calculate(Con(null), cfg).ColorSides);
    }

    // ── Versiones mezcladas ──

    /// <summary>La página como la conoce un servicio de antes (sin las hojas).</summary>
    sealed record CoberturaPaginaDeAntes(double C, double M, double Y, double K, double Gris, double AreaPulg2, bool ConColor, double? AnchoPulg = null,
        double? AltoPulg = null);

    [Fact]
    public void Un_servicio_de_antes_ignora_las_hojas_y_uno_nuevo_lee_lo_de_un_agente_de_antes()
    {
        var nueva = new CoberturaPaginaDto(0.01, 0.02, 0.03, 0.6, 0.61, 93.5, true, Hojas: [new(0, 0, 0, 0.9, 0.9), new(0, 0, 0, 0.3, 0.3)]);
        // Las opciones con que el servicio lee las solicitudes (las de la web) y con que guarda el detalle.
        foreach (var opciones in new[] { JsonSerializerOptions.Web, CostSettings.Json })
        {
            var json = JsonSerializer.Serialize(nueva, opciones);
            Assert.Contains("ojas", json);

            var deAntes = JsonSerializer.Deserialize<CoberturaPaginaDeAntes>(json, opciones)!;
            Assert.Equal(new CoberturaPaginaDeAntes(0.01, 0.02, 0.03, 0.6, 0.61, 93.5, true), deAntes);

            var deUnAgenteDeAntes = JsonSerializer.Deserialize<CoberturaPaginaDto>(JsonSerializer.Serialize(deAntes, opciones), opciones)!;
            Assert.Null(deUnAgenteDeAntes.Hojas);
            Assert.Null(deUnAgenteDeAntes.HojasMedidas());
        }
    }
}
