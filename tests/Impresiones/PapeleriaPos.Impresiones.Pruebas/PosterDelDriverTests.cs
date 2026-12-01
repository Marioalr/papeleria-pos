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
    private static byte[] DevMode(byte diseno = 0, short poster = 0, string modelo = "EPSON WF-6590 Series", int privado = 3704,
        ushort version = 0x0200)
    {
        var dm = new byte[220 + privado];
        Encoding.Unicode.GetBytes("Impresora").CopyTo(dm, 0);
        BinaryPrimitives.WriteUInt16LittleEndian(dm.AsSpan(66), version);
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
        // Otro tamaño de la parte privada u otra versión del driver (una actualización de Epson): sin leer hasta medirlo otra vez.
        Assert.Equal(1, DevModeDelDriver.HojasDelPoster(DevMode(4, -1, privado: 3800)));
        Assert.Equal(1, DevModeDelDriver.HojasDelPoster(DevMode(4, -1, version: 0x0300)));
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

    /// <summary>Lo que recuerda el cuadro del driver va sin el póster (revisión del PR #264): el siguiente PDF no abre con él. Lo demás igual.</summary>
    [Fact]
    public void Lo_que_se_recuerda_del_cuadro_va_sin_el_poster()
    {
        var con = DevMode(0x34, -2);
        con[220 + 0x100] = 7; // otra opción cualquiera
        var sin = DevModeDelDriver.SinPoster(con);
        Assert.Equal(9, DevModeDelDriver.HojasDelPoster(con));
        Assert.Equal(1, DevModeDelDriver.HojasDelPoster(sin));
        Assert.Equal((0x30, 7), (sin[220 + 0x0509], sin[220 + 0x100]));
        var normal = DevMode();
        Assert.Same(normal, DevModeDelDriver.SinPoster(normal));
    }

    /// <summary>Abrir el cuadro con el póster de la pantalla (revisión del PR #272): se pone y se quita; con otro driver, no se toca.</summary>
    [Fact]
    public void El_cuadro_abre_con_el_poster_de_la_pantalla()
    {
        foreach (var hojas in new[] { 2, 4, 9, 16 })
            Assert.Equal(hojas, DevModeDelDriver.HojasDelPoster(DevModeConCampos.Poner(DevMode(0x30), hojasDelPoster: hojas)));
        var conDobleCara = DevModeConCampos.Poner(DevMode(0x30), hojasDelPoster: 9);
        Assert.Equal(0x34, conDobleCara[220 + 0x0509]);
        Assert.Equal(1, DevModeDelDriver.HojasDelPoster(DevModeConCampos.Poner(DevMode(4, -1), hojasDelPoster: 1)));
        var otro = DevMode(modelo: "EPSON L3250 Series");
        Assert.Equal(otro, DevModeConCampos.Poner(otro, hojasDelPoster: 4));
    }

    /// <summary>Con póster, las páginas del documento son las del spool; si no las da, las impresas entre las hojas de cada una (revisión del PR #264).</summary>
    [Theory]
    [InlineData(1, 4, 4, 1)]
    [InlineData(0, 4, 4, 1)]
    [InlineData(0, 8, 4, 2)]
    [InlineData(0, 0, 9, 1)]
    [InlineData(2, 5, 1, 5)]
    [InlineData(3, 0, 1, 3)]
    public void Las_paginas_del_documento_con_poster(int total, int impresas, int poster, int paginas) =>
        Assert.Equal(paginas, DevModeDelDriver.PaginasDelDocumento(total, impresas, poster));

    /// <summary>Póster y doble cara: a una cara (cada hoja es un pedazo del cartel; revisión del PR #264). En B/N, la tinta es el gris por hoja.</summary>
    [Fact]
    public void Con_doble_cara_va_a_una_cara_y_en_BN_lleva_su_gris()
    {
        var cfg = Costos(ScalingMode.ByJobCost);
        JobAnalysis Con(bool duplex, bool color, int poster) => new(new JobSettings { PosterSheets = poster, Duplex = duplex, Color = color },
            [Foto], AnalysisLevel.Measured, null, null, TimeSpan.Zero);
        var duplex = CostCalculator.Calculate(Con(duplex: true, color: true, poster: 4), cfg);
        Assert.Equal((4, 4), (duplex.Sides, duplex.Sheets));
        var bn = CostCalculator.Calculate(Con(duplex: false, color: false, poster: 4), cfg);
        var unaBn = CostCalculator.Calculate(Con(duplex: false, color: false, poster: 1), cfg);
        Assert.Equal((0, 0.0, 4 * unaBn.InkK), (bn.ColorSides, bn.InkC, bn.InkK));
    }

    /// <summary>Al registrar, solo las hojas que da el driver (2, 4, 9, 16); otra cosa es sin póster (revisión del PR #264). Y con póster, P cobra sus hojas.</summary>
    [Fact]
    public async Task Al_registrar_se_acota_y_P_cobra_las_hojas_del_poster()
    {
        await using var db = _base.Contexto();
        var registro = _base.Registro(db);
        await registro.GuardarCostosAsync(PosDePrueba.Sucursal, Costos(ScalingMode.ByJobCost));
        var caja = _base.Pos.NuevaCaja("Caja 2");
        var raro = await registro.RegistrarAsync(Impreso(caja, "Raro.pdf", Ahora, poster: 7));
        Assert.Equal((1, 1), (raro.Caras, raro.Hojas));
        Assert.DoesNotContain("Póster", raro.Nota ?? "");

        var cartel = await registro.RegistrarAsync(Impreso(caja, "Cartel grande.pdf", Ahora, poster: 9));
        Assert.Equal(9, cartel.Hojas);
        // P recalcula con lo guardado del trabajo: el póster se queda (9 hojas de cartulina a $1).
        var enCartulina = await registro.CambiarPapelAsync(cartel.Id, new SolicitudPapelImpresion(Guid.Empty, "Carta", "Cartulina"));
        Assert.Equal((9, 900L), (enCartulina.Hojas, enCartulina.CostoPapelCentavos));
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
