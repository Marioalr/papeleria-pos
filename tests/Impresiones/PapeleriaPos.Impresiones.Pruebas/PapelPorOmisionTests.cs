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

    [Fact]
    public async Task El_papel_de_una_impresion_se_cambia_y_se_vuelve_a_calcular()
    {
        var caja = _base.Pos.NuevaCaja("CAJA1");
        await using (var db = _base.Contexto())
        {
            var registro = _base.Registro(db);
            var costos = await registro.CostosAsync(PosDePrueba.Sucursal);
            costos.PaperFor(PaperSize.Carta, "Normal")!.PackPrice = 100;
            costos.PaperFor(PaperSize.Carta, "Cartulina")!.PackPrice = 300;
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

        // No era cartulina: papel normal. Menos papel, mismo trabajo (2 caras, su tinta).
        TrabajoImpresion cambiado;
        await using (var db = _base.Contexto())
            cambiado = await _base.Registro(db).CambiarPapelAsync(trabajo.Id, new SolicitudPapelImpresion(Guid.NewGuid(), "Carta", "Normal"));
        Assert.Equal(("Papel normal", 2), (cambiado.TipoPapel, cambiado.Caras));
        Assert.True(cambiado.CostoPapelCentavos < trabajo.CostoPapelCentavos);
        Assert.True(cambiado.PrecioCentavos < trabajo.PrecioCentavos);
        Assert.Contains("Papel cambiado en F2 (antes: Carta · Cartulina)", cambiado.Nota);

        // Uno que no está en la lista, no; y ya cobrada, tampoco.
        await using (var db = _base.Contexto())
            await Assert.ThrowsAsync<ArgumentException>(() =>
                _base.Registro(db).CambiarPapelAsync(trabajo.Id, new SolicitudPapelImpresion(Guid.NewGuid(), "A4", "Vinil")));
        await using (var db = _base.Contexto())
        {
            (await db.Set<TrabajoImpresion>().SingleAsync(t => t.Id == trabajo.Id)).Cobrar(Guid.NewGuid(), ahora);
            await db.SaveChangesAsync();
        }
        await using (var db = _base.Contexto())
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                _base.Registro(db).CambiarPapelAsync(trabajo.Id, new SolicitudPapelImpresion(Guid.NewGuid(), "Carta", "Cartulina")));
    }

    [Fact]
    public async Task Unas_copias_tambien_cambian_de_papel()
    {
        var caja = _base.Pos.NuevaCaja("CAJA1");
        TrabajoImpresion copias;
        await using (var db = _base.Contexto())
        {
            var registro = _base.Registro(db);
            var costos = await registro.CostosAsync(PosDePrueba.Sucursal);
            costos.PaperFor(PaperSize.Carta, "Normal")!.PackPrice = 100;
            costos.PaperFor(PaperSize.Carta, "Cartulina")!.PackPrice = 300;
            await registro.GuardarCostosAsync(PosDePrueba.Sucursal, costos);
            copias = await registro.RegistrarCopiasAsync(new SolicitudCopias(Guid.NewGuid(), caja.Id, null, 4, false, "Carta", false, null, null));
        }
        TrabajoImpresion cambiadas;
        await using (var db = _base.Contexto())
            cambiadas = await _base.Registro(db).CambiarPapelAsync(copias.Id, new SolicitudPapelImpresion(Guid.NewGuid(), "Carta", "Cartulina"));
        Assert.Equal(("Cartulina", 4), (cambiadas.TipoPapel, cambiadas.Caras));
        Assert.True(cambiadas.CostoPapelCentavos > copias.CostoPapelCentavos);
    }

    /// <summary>S y P en F2 (al juntar con el #242): con un servicio marcado, el papel no se cambia (borraría lo que se cobró por el servicio).</summary>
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
            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                _base.Registro(db).CambiarPapelAsync(trabajo.Id, new SolicitudPapelImpresion(Guid.NewGuid(), "Carta", "Cartulina")));
            Assert.Equal(TrabajoImpresion.ConServicio, ex.Message);
        }
        await using (var db = _base.Contexto())
            Assert.Equal(1000, (await db.Set<TrabajoImpresion>().SingleAsync(t => t.Id == trabajo.Id)).PrecioCentavos);
    }
}
