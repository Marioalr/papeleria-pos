using System.Buffers.Binary;
using System.Text;
using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Impresiones.Contratos;
using PapeleriaPos.Impresiones.Datos;
using PapeleriaPos.Impresiones.Medicion;

namespace PapeleriaPos.Impresiones.Pruebas;

/// <summary>
/// El póster del driver de Epson (2026-11-30; medido en la tienda con diagnosticar-driver en la WF-6590): solo lo dice la parte privada del
/// DEVMODE. Antes ni la impresión ni Cotizar lo veían, y un póster 2×2 se cobraba como una hoja. Ahora cada página sale en sus hojas, cada una
/// con la tinta medida de su página, al imprimir y al cotizar.
/// </summary>
public sealed class PosterDelDriverTests : IAsyncLifetime
{
    private BaseDelModulo _base = null!;

    private DateTime Ahora => _base.Pos.Hora.Ahora.UtcDateTime;

    public async Task InitializeAsync() => _base = await BaseDelModulo.CrearAsync();

    public async Task DisposeAsync() => await _base.DisposeAsync();

    /// <summary>
    /// Un DEVMODE como el de la WF-6590 de la tienda: 220 bytes públicos y 3704 privados, con su tamaño al principio y el modelo en 0x3C; el
    /// diseño en 0x0509 y el tamaño del póster en 0x0528 (los bytes que cambiaron en la medición).
    /// </summary>
    private static byte[] DevMode(byte diseno = 0, short poster = 0, string modelo = "EPSON WF-6590 Series", int privado = 3704)
    {
        var dm = new byte[220 + privado];
        Encoding.Unicode.GetBytes("Impresora").CopyTo(dm, 0);
        BinaryPrimitives.WriteUInt16LittleEndian(dm.AsSpan(68), 220);
        BinaryPrimitives.WriteUInt16LittleEndian(dm.AsSpan(70), (ushort)privado);
        var p = dm.AsSpan(220);
        BinaryPrimitives.WriteInt32LittleEndian(p, privado);
        if (privado >= 0x52A)
        {
            Encoding.Unicode.GetBytes(modelo).CopyTo(p[0x3C..]);
            p[0x0509] = diseno;
            BinaryPrimitives.WriteInt16LittleEndian(p[0x0528..], poster);
        }
        return dm;
    }

    [Theory]
    [InlineData(4, -1, 4)]    // 2×2
    [InlineData(4, -2, 9)]    // 3×3
    [InlineData(4, -3, 16)]   // 4×4
    [InlineData(4, -4, 2)]    // 2×1
    [InlineData(0, 0, 1)]     // como estaba la cola
    [InlineData(1, 0, 1)]     // 2 o 4 por hoja
    [InlineData(0x30, 0, 1)]  // doble cara: prende la parte alta del diseño
    [InlineData(4, 0, 1)]     // un póster que no se midió: como antes
    public void Lee_las_hojas_del_poster_como_se_midieron(byte diseno, short poster, int hojas) =>
        Assert.Equal(hojas, DevModeDelDriver.HojasDelPoster(DevMode(diseno, poster)));

    [Fact]
    public void De_otro_modelo_o_sin_la_parte_privada_es_como_antes()
    {
        Assert.Equal(1, DevModeDelDriver.HojasDelPoster(DevMode(4, -1, modelo: "EPSON L3250 Series")));
        Assert.Equal(1, DevModeDelDriver.HojasDelPoster(DevMode(4, -1, privado: 16)));
        Assert.Equal(1, DevModeDelDriver.HojasDelPoster(null));
        Assert.Equal(1, DevModeDelDriver.HojasDelPoster(new byte[100]));
        Assert.Equal(("2×2", (string?)null), (DevModeDelDriver.NombreDelPoster(4), DevModeDelDriver.NombreDelPoster(1)));
    }

    private static readonly PageCoverage Foto = new(0.3, 0.3, 0.3, 0.1, 0.4, 93.5, true);

    private static JobAnalysis Trabajo(int paginas, int poster = 1, int porHoja = 1, int copias = 1) =>
        new(new JobSettings { PosterSheets = poster, PagesPerSheet = porHoja, Copies = copias }, Enumerable.Repeat(Foto, paginas).ToList(),
            AnalysisLevel.Measured, null, null, TimeSpan.Zero);

    private static CostSettings Costos(ScalingMode escala)
    {
        var cfg = new CostSettings { Scaling = escala };
        foreach (var p in cfg.Papers)
            p.PackPrice = p.PackSheets; // $1 por hoja
        return cfg;
    }

    /// <summary>
    /// Un póster 2×2 de una página cuesta y se cobra como 4 hojas con la tinta de esa página (la imagen crece a la hoja), con margen por
    /// tramos o por curvas; las páginas por hoja no cuentan con póster.
    /// </summary>
    [Theory]
    [InlineData(ScalingMode.ByJobCost)]
    [InlineData(ScalingMode.ByCurves)]
    public void Cada_pagina_sale_en_sus_hojas_con_su_tinta(ScalingMode escala)
    {
        var cfg = Costos(escala);
        var poster = CostCalculator.Calculate(Trabajo(1, poster: 4, porHoja: 4, copias: 2), cfg);
        var cuatro = CostCalculator.Calculate(Trabajo(4, copias: 2), cfg);

        Assert.Equal((1, 8, 8, 8), (poster.LogicalPages, poster.Sides, poster.Sheets, poster.ColorSides));
        Assert.Equal(cuatro.InkCost, poster.InkCost);
        Assert.Equal(cuatro.PaperCost, poster.PaperCost);
        Assert.Equal(cuatro.Total, poster.Total);
        Assert.Equal(cuatro.Price, poster.Price);
        Assert.True(poster.Price > CostCalculator.Calculate(Trabajo(1, copias: 2), cfg).Price);
    }

    [Fact]
    public void Cotizar_un_poster_da_lo_mismo_que_imprimirlo()
    {
        var cfg = Costos(ScalingMode.ByCurves);
        var doc = new[] { Foto, Foto with { C = 0.1, M = 0.1, Y = 0.1 } };
        var q = QuoteCalculator.Calculate(doc, new QuoteOptions { PosterSheets = 9, PagesPerSheet = 2 }, cfg);
        Assert.Equal((2, 18, 18, 1, 9), (q.Cost.LogicalPages, q.Cost.Sides, q.Cost.Sheets, q.Settings.PagesPerSheet, q.Settings.PosterSheets));
        // Cada página con su costo: las dos suman el trabajo.
        Assert.Equal(2, q.PageCosts.Count);
        Assert.Equal(q.Cost.Total, q.PageCosts.Sum(p => p.Cost), 6);
    }

    private static TrabajoMedidoDto Impreso(CajaDelPos caja, string documento, DateTime cuando, int poster) =>
        new(Guid.NewGuid(), caja.Id, null, "CAJA2", "WF-6590", 7, documento, "cajero", cuando, EstadoTrabajo.Impreso,
            new AjustesTrabajoDto("Standard", "Plain", "NorthAmericaLetter", 215.9, 279.4, true, false, 1, 1, true, poster),
            [new CoberturaPaginaDto(0.3, 0.3, 0.3, 0.1, 0.4, 90.5, true)], true, null, null, cuando.AddSeconds(-20));

    /// <summary>
    /// Lo impreso con póster: 4 caras y 4 hojas, y F2 dice por qué. Si se cotizó así, sale con los mismos ajustes (antes las caras se sacaban
    /// de las páginas por hoja y un póster nunca cuadraba); si se cotizó sin póster, no.
    /// </summary>
    [Fact]
    public async Task Lo_impreso_con_poster_cuenta_sus_hojas_y_se_liga_a_lo_cotizado_asi()
    {
        await using var db = _base.Contexto();
        var registro = _base.Registro(db);
        await registro.GuardarCostosAsync(PosDePrueba.Sucursal, Costos(ScalingMode.ByJobCost));
        var caja = _base.Pos.NuevaCaja("Caja 2");
        var pagina = new CoberturaPaginaDto(0.3, 0.3, 0.3, 0.1, 0.4, 93.5, true, 8.5, 11);
        await registro.CotizarAsync(new SolicitudCotizacion(PosDePrueba.Sucursal, null, [pagina], new OpcionesCotizacionDto(HojasDelPoster: 4),
            null, Guid.NewGuid(), "Cartel.pdf", 1, null), conCosto: false);
        await registro.CotizarAsync(new SolicitudCotizacion(PosDePrueba.Sucursal, null, [pagina], new OpcionesCotizacionDto(),
            null, Guid.NewGuid(), "Volante.pdf", 1, null), conCosto: false);

        _base.Pos.Hora.Ahora = _base.Pos.Hora.Ahora.AddMinutes(5);
        var cartel = await registro.RegistrarAsync(Impreso(caja, "Cartel.pdf", Ahora, poster: 4));
        Assert.Equal((1, 4, 4), (cartel.Paginas, cartel.Caras, cartel.Hojas));
        Assert.Contains("Póster 2×2: cada página sale en 4 hojas.", cartel.Nota);
        var volante = await registro.RegistrarAsync(Impreso(caja, "Volante.pdf", Ahora, poster: 4));

        var cotizaciones = await db.Set<CotizacionImpresion>().AsNoTracking().ToListAsync();
        Assert.Equal((4, cartel.Id, true), cotizaciones.Single(c => c.Documento == "Cartel.pdf") is var c1 ? (c1.Caras, c1.TrabajoId, c1.MismosAjustes)
            : default);
        Assert.Equal((volante.Id, false), cotizaciones.Single(c => c.Documento == "Volante.pdf") is var c2 ? (c2.TrabajoId, c2.MismosAjustes) : default);
    }

    /// <summary>Una caja de antes no manda las hojas del póster: el JSON sin el campo se lee como sin póster.</summary>
    [Fact]
    public void Una_caja_de_antes_no_lo_manda_y_es_sin_poster()
    {
        var json = """{"calidad":"Standard","tipoPapel":"Plain","tamano":"NorthAmericaLetter","anchoMm":215.9,"altoMm":279.4,"color":true,"duplex":false,"copias":1,"paginasPorHoja":1,"delPrintTicket":true}""";
        var ajustes = System.Text.Json.JsonSerializer.Deserialize<AjustesTrabajoDto>(json, CostSettings.Json)!;
        Assert.Equal(1, ajustes.HojasDelPoster);
    }
}
