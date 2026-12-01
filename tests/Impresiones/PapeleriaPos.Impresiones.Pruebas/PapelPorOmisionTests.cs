using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Impresiones.Contratos;
using PapeleriaPos.Impresiones.Medicion;

namespace PapeleriaPos.Impresiones.Pruebas;

/// <summary>
/// El papel por omisión y el papel de cada impresión (el dueño, 2026-11-29): lo que no dice su papel o trae uno que no está en la lista se cobra
/// con el papel por omisión; y en F2 se elige el papel correcto de una impresión, que se vuelve a calcular con la tinta que se midió.
/// </summary>
public sealed class PapelPorOmisionTests : IAsyncLifetime
{
    private BaseDelModulo _base = null!;

    public async Task InitializeAsync() => _base = await BaseDelModulo.CrearAsync();

    public async Task DisposeAsync() => await _base.DisposeAsync();

    private static CostSettings Costos(PaperDefault? porOmision = null) => new()
    {
        MarginPercent = 0, CleaningFactor = 1.0, RoundTo = 0, MinimumPrice = 0,
        Black = new InkCartridge { Name = "Negro", Price = 1000, IsoYield = 10000 },
        Cyan = new InkCartridge { Name = "Cian", Price = 700, IsoYield = 7000 },
        Magenta = new InkCartridge { Name = "Magenta", Price = 700, IsoYield = 7000 },
        Yellow = new InkCartridge { Name = "Amarillo", Price = 700, IsoYield = 7000 },
        Papers =
        [
            new PaperPrice { Size = PaperSize.Carta, Group = "Normal", PackPrice = 100m, PackSheets = 500 },
            new PaperPrice { Size = PaperSize.Carta, Group = "Cartulina", PackPrice = 100m, PackSheets = 100 },
        ],
        Maintenance = new MaintenanceBox { BoxPrice = 0, PagesPerBox = 0 }, Power = new PowerSettings { Watts = 0 },
        DefaultPaper = porOmision,
    };

    private static JobAnalysis Hoja(string tipo, double ancho = 215.9, double alto = 279.4) =>
        new(new JobSettings { MediaType = tipo, MediaWidthMm = ancho, MediaHeightMm = alto }, [new PageCoverage(0, 0, 0, 0.05, 0.05, 93.5, false)],
            AnalysisLevel.Measured, null, null, TimeSpan.Zero);

    [Fact]
    public void Sin_papel_conocido_o_fuera_de_la_lista_se_cobra_con_el_papel_por_omision()
    {
        var conCartulina = Costos(new PaperDefault(PaperSize.Carta, "Cartulina"));
        // Un tipo que no se conoce: el papel por omisión (cartulina, $1 la hoja).
        var desconocido = CostCalculator.Calculate(Hoja("PapelRaro"), conCartulina);
        Assert.Equal((1.00m, "Cartulina"), (desconocido.PaperCost, desconocido.PaperGroup));
        Assert.Contains(desconocido.Warnings, w => w.Contains("papel por omisión"));
        // La tinta no cambia con el papel por omisión (el dueño, 2026-11-30: «se debe tomar la tinta medida»): es la del tipo que mandó el driver.
        // Con un fotográfico por omisión (su tinta es 1.5 veces la normal), un tipo desconocido cobra el papel fotográfico, pero su tinta sigue igual.
        var conFoto = Costos(new PaperDefault(PaperSize.Carta, "Fotográfico brillante"));
        conFoto.Papers.Add(new PaperPrice { Size = PaperSize.Carta, Group = "Fotográfico brillante", PackPrice = 100m, PackSheets = 20 });
        var sinPorOmision = CostCalculator.Calculate(Hoja("PapelRaro"), Costos());
        var conFotoPorOmision = CostCalculator.Calculate(Hoja("PapelRaro"), conFoto);
        Assert.Equal("Fotográfico brillante", conFotoPorOmision.PaperGroup);
        Assert.NotEqual(sinPorOmision.InkFactor, CostCalculator.Calculate(Hoja("EpsonPhotoPaperGlossy"), conFoto).InkFactor);
        Assert.Equal((sinPorOmision.InkFactor, sinPorOmision.InkCost), (conFotoPorOmision.InkFactor, conFotoPorOmision.InkCost));
        // Uno que sí está en la lista: el suyo.
        Assert.Equal(0.20m, CostCalculator.Calculate(Hoja("Plain"), conCartulina).PaperCost);
        // Oficio normal no está en la lista: el papel por omisión.
        Assert.Equal((1.00m, PaperSize.Carta), CostCalculator.Calculate(Hoja("Plain", 215.9, 355.6), conCartulina) is var oficio
            ? (oficio.PaperCost, oficio.PaperSize) : default);
        // Sin papel por omisión, como antes: el tipo desconocido es normal y el oficio se estima desde carta.
        Assert.Equal(0.20m, CostCalculator.Calculate(Hoja("PapelRaro"), Costos()).PaperCost);
        Assert.Equal(PaperSize.Oficio, CostCalculator.Calculate(Hoja("Plain", 215.9, 355.6), Costos()).PaperSize);
    }

    [Fact]
    public void En_la_Configuracion_se_elige_uno_de_la_lista_o_ninguno()
    {
        var antes = Costos();
        var elegido = CostosEnLaConfiguracion.Aplicar(antes, CostosEnLaConfiguracion.De(antes) with { PapelPorOmision = new("Carta", "Cartulina") });
        Assert.Equal(new PaperDefault(PaperSize.Carta, "Cartulina"), elegido.DefaultPaper);
        Assert.Equal(new PapelPorOmisionDto("Carta", "Cartulina"), CostosEnLaConfiguracion.De(elegido).PapelPorOmision);
        Assert.Contains("el papel por omisión", CostosEnLaConfiguracion.Cambios(antes, elegido));
        Assert.Null(CostosEnLaConfiguracion.Aplicar(elegido, CostosEnLaConfiguracion.De(elegido) with { PapelPorOmision = null }).DefaultPaper);
        Assert.Throws<ArgumentException>(() => CostosEnLaConfiguracion.Aplicar(antes, CostosEnLaConfiguracion.De(antes) with { PapelPorOmision = new("A4", "Vinil") }));
    }

    private static readonly Guid Opalina = Guid.NewGuid();

    /// <summary>Una opalina del inventario: la hoja cuesta 80 centavos y se vende en $1.50.</summary>
    private static PapelDelInventario PapelOpalina(long? costo = 80) => new(Opalina, "Opalina carta 225 g", 150, costo);

    /// <summary>
    /// El papel del inventario en que salió (P en F2, 2026-11-30): la tinta medida no cambia (ni el tipo del driver); cambia el papel, que cuesta lo
    /// de su hoja y se cobra a su precio de menudeo, y queda el producto para el inventario.
    /// </summary>
    [Fact]
    public async Task El_papel_de_una_impresion_es_uno_del_inventario_y_la_tinta_no_cambia()
    {
        var caja = _base.Pos.NuevaCaja("CAJA1");
        await using (var db = _base.Contexto())
        {
            var registro = _base.Registro(db);
            var costos = await registro.CostosAsync(PosDePrueba.Sucursal);
            (costos.MarginPercent, costos.RoundTo, costos.MinimumPrice, costos.PaperMarginPercent) = (100, 0, 0, null);
            await registro.GuardarCostosAsync(PosDePrueba.Sucursal, costos);
        }
        var ahora = _base.Pos.Hora.Ahora.UtcDateTime;
        var medido = new TrabajoMedidoDto(Guid.NewGuid(), caja.Id, null, "CAJA1", "WF-6590", 7, "Invitación.pdf", "cajero", ahora, EstadoTrabajo.Impreso,
            new AjustesTrabajoDto("Standard", "ThickPaper", "NorthAmericaLetter", 215.9, 279.4, false, false, 1, 1, true),
            [new CoberturaPaginaDto(0, 0, 0, 0.05, 0.05, 93.5, false), new CoberturaPaginaDto(0, 0, 0, 0.05, 0.05, 93.5, false)], true, null, null,
            ahora.AddSeconds(-20));
        TrabajoImpresion trabajo;
        await using (var db = _base.Contexto())
            trabajo = await _base.Registro(db).RegistrarAsync(medido);
        Assert.Equal("Cartulina", trabajo.TipoPapel);
        var (tinta, otros) = (trabajo.CostoTintaCentavos, trabajo.CostoOtrosCentavos);

        TrabajoImpresion cambiado;
        await using (var db = _base.Contexto())
            cambiado = await _base.Registro(db).CambiarPapelAsync(trabajo.Id, PapelOpalina());
        // La tinta y lo demás, igual; el tipo del driver, igual.
        Assert.Equal((tinta, otros, "Cartulina", 2), (cambiado.CostoTintaCentavos, cambiado.CostoOtrosCentavos, cambiado.TipoPapel, cambiado.Hojas));
        // El papel: 2 hojas a 80 centavos; se cobra a $1.50 cada una, y lo demás con su margen (100 %).
        Assert.Equal((160L, tinta + otros + 160), (cambiado.CostoPapelCentavos, cambiado.CostoCentavos));
        Assert.Equal((tinta + otros) * 2 + 300, cambiado.PrecioCentavos, tolerance: 1);
        Assert.Equal((Opalina, "Opalina carta 225 g"), (cambiado.PapelVarianteId!.Value, cambiado.PapelProducto));
        Assert.Contains("Papel cambiado en F2 (antes: Carta · Cartulina)", cambiado.Nota);

        // Sin costo conocido, la hoja cuesta su precio. Sin precio, no se puede.
        await using (var db = _base.Contexto())
            Assert.Equal(300, (await _base.Registro(db).CambiarPapelAsync(trabajo.Id, PapelOpalina(costo: null))).CostoPapelCentavos);
        await using (var db = _base.Contexto())
            await Assert.ThrowsAsync<ArgumentException>(() =>
                _base.Registro(db).CambiarPapelAsync(trabajo.Id, PapelOpalina() with { PrecioHojaCentavos = 0 }));

        // Al cobrar, baja ese producto del inventario.
        await using (var db = _base.Contexto())
        {
            var usado = Assert.Single(await _base.EnLaVenta(db).PapelUsadoAsync(PosDePrueba.Sucursal,
                [await db.Set<TrabajoImpresion>().SingleAsync(t => t.Id == trabajo.Id)]));
            Assert.Equal((Opalina, 2), (usado.VarianteId, usado.Hojas));
        }

        // Ya cobrada, no.
        await using (var db = _base.Contexto())
        {
            (await db.Set<TrabajoImpresion>().SingleAsync(t => t.Id == trabajo.Id)).Cobrar(Guid.NewGuid(), ahora);
            await db.SaveChangesAsync();
        }
        await using (var db = _base.Contexto())
            await Assert.ThrowsAsync<InvalidOperationException>(() => _base.Registro(db).CambiarPapelAsync(trabajo.Id, PapelOpalina()));
    }

    [Fact]
    public async Task Unas_copias_tambien_cambian_de_papel_con_su_tinta_estimada()
    {
        var caja = _base.Pos.NuevaCaja("CAJA1");
        TrabajoImpresion copias;
        await using (var db = _base.Contexto())
            copias = await _base.Registro(db).RegistrarCopiasAsync(new SolicitudCopias(Guid.NewGuid(), caja.Id, null, 4, false, "Carta", false, null, null));
        TrabajoImpresion cambiadas;
        await using (var db = _base.Contexto())
            cambiadas = await _base.Registro(db).CambiarPapelAsync(copias.Id, PapelOpalina());
        Assert.Equal((copias.CostoTintaCentavos, 4 * 80L, "Opalina carta 225 g"), (cambiadas.CostoTintaCentavos, cambiadas.CostoPapelCentavos, cambiadas.PapelProducto));
    }

    /// <summary>S y P en F2: con un servicio marcado, el papel no se cambia (borraría lo que se cobró por el servicio).</summary>
    [Fact]
    public async Task Con_un_servicio_marcado_no_se_cambia_el_papel()
    {
        var caja = _base.Pos.NuevaCaja("CAJA1");
        var ahora = _base.Pos.Hora.Ahora.UtcDateTime;
        var medido = new TrabajoMedidoDto(Guid.NewGuid(), caja.Id, null, "CAJA1", "WF-6590", 7, "curp.pdf", "cajero", ahora, EstadoTrabajo.Impreso,
            new AjustesTrabajoDto("Standard", "Plain", "NorthAmericaLetter", 215.9, 279.4, false, false, 1, 1, true),
            [new CoberturaPaginaDto(0, 0, 0, 0.05, 0.05, 93.5, false)], true, null, null, ahora.AddSeconds(-20));
        TrabajoImpresion trabajo;
        await using (var db = _base.Contexto())
            trabajo = await _base.Registro(db).RegistrarAsync(medido);
        await using (var db = _base.Contexto())
            await new Datos.RegistroServiciosDeImpresion(db, _base.Pos).MarcarAsync(PosDePrueba.Sucursal,
                new SolicitudServicioImpresion(Guid.NewGuid(), [trabajo.Id], "curp", null, 1000));
        await using (var db = _base.Contexto())
        {
            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => _base.Registro(db).CambiarPapelAsync(trabajo.Id, PapelOpalina()));
            Assert.Equal(TrabajoImpresion.ConServicio, ex.Message);
        }
        await using (var db = _base.Contexto())
            Assert.Equal(1000, (await db.Set<TrabajoImpresion>().SingleAsync(t => t.Id == trabajo.Id)).PrecioCentavos);
    }
}
