using PapeleriaPos.Impresiones.Medicion;

namespace PapeleriaPos.Impresiones.Windows.Pruebas;

/// <summary>
/// P3-a (2026-12-07): el dibujo de la página acumula también sus 12×12 celdas. La cobertura de la página sale idéntica (los mismos totales,
/// sumados en el mismo orden), y sin póster el agente no las calcula. Juntarlas en hojas se prueba en Linux (PosterHojaPorHojaTests).
/// </summary>
public class CeldasDelPosterTests
{
    [Fact]
    public void Con_celdas_la_cobertura_de_la_pagina_es_identica_y_las_celdas_suman_lo_mismo()
    {
        // 37 × 53 píxeles (no se dividen entre 12) con color, grises y blanco.
        int ancho = 37, alto = 53;
        var pixeles = new uint[ancho * alto];
        var azar = new Random(7);
        for (int i = 0; i < pixeles.Length; i++)
            pixeles[i] = i % 5 == 0 ? 0x00FFFFFFu : (uint)azar.Next(0, 0x01000000);

        var sola = PageRasterizer.Analyze(pixeles, 93.5);
        var celdas = new InkCells(ancho, alto);
        var conCeldas = PageRasterizer.Analyze(pixeles, 93.5, celdas);

        Assert.Equal((sola.C, sola.M, sola.Y, sola.K, sola.Gray, sola.HasColor), (conCeldas.C, conCeldas.M, conCeldas.Y, conCeldas.K, conCeldas.Gray, conCeldas.HasColor));
        Assert.Same(celdas, conCeldas.Cells);
        Assert.Equal(sola.K * pixeles.Length, celdas.K.Sum(), 6);
        Assert.Equal(sola.C * pixeles.Length, celdas.C.Sum(), 6);
        Assert.Equal(sola.Gray * pixeles.Length, celdas.Gray.Sum(), 6);
    }

    [Fact]
    public void El_agente_da_las_hojas_solo_con_poster()
    {
        JobAnalysis Medir(int poster)
        {
            using var s = File.OpenRead(Fixture.Path("black.spl"));
            return JobAnalyzer.Analyze(s, new JobSettings { PosterSheets = poster }, 1, new AnalysisOptions());
        }

        var sin = Medir(1);
        var con = Medir(4);

        Assert.All(sin.Pages, p => Assert.Null(p.Sheets));
        Assert.All(con.Pages, p => Assert.Equal(4, p.Sheets!.Count));
        Assert.All(con.Pages, p => Assert.Null(p.Cells));
        // La página, igual con o sin póster.
        Assert.Equal(sin.Pages.Select(p => p.K), con.Pages.Select(p => p.K));
    }
}
