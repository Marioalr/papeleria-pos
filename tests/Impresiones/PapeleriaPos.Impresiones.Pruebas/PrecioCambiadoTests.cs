using PapeleriaPos.Impresiones.Contratos;
using PapeleriaPos.Impresiones.Datos;
using PapeleriaPos.Impresiones.Medicion;

namespace PapeleriaPos.Impresiones.Pruebas;

/// <summary>
/// Cambiar a mano el precio de una impresión, o el de un lote (2026-11-29, aprobado por el dueño;
/// docs/propuestas/cambiar-precio-de-una-impresion.md): queda el de antes, quién y cuándo; se vuelve a él; nunca debajo del costo; con varias, lo
/// escrito se reparte y la suma es exacta.
/// </summary>
public sealed class PrecioCambiadoTests : IAsyncLifetime
{
    private BaseDelModulo _base = null!;
    private static readonly Guid Ana = Guid.NewGuid();

    private DateTime Ahora => _base.Pos.Hora.Ahora.UtcDateTime;

    public async Task InitializeAsync() => _base = await BaseDelModulo.CrearAsync();

    public async Task DisposeAsync() => await _base.DisposeAsync();

    private static TrabajoMedidoDto Trabajo(CajaDelPos caja, string documento, DateTime impresoUtc, int paginas = 1) =>
        new(Guid.NewGuid(), caja.Id, null, "PC-PRUEBA", "ControlPrint Lab (WF-6590)", 7, documento, "cajero", impresoUtc, EstadoTrabajo.Impreso,
            new AjustesTrabajoDto("Standard", "Plain", "NorthAmericaLetter", 215.9, 279.4, false, false, 1, 1, true),
            Enumerable.Range(0, paginas).Select(_ => new CoberturaPaginaDto(0, 0, 0, 0.05, 0.05, 93.5, false)).ToList(),
            true, null, null, impresoUtc.AddSeconds(-20));

    private PrecioDeImpresiones Precio(Microsoft.EntityFrameworkCore.DbContext db) => new(db, _base.Pos);

    [Theory]
    [InlineData(new long[] { 300, 300, 400 }, 5000, new long[] { 1500, 1500, 2000 })]
    [InlineData(new long[] { 100, 100, 100 }, 1000, new long[] { 334, 333, 333 })]
    [InlineData(new long[] { 0, 0 }, 501, new long[] { 251, 250 })]
    [InlineData(new long[] { 1450 }, 850, new long[] { 850 })]
    public void Lo_escrito_se_reparte_en_proporcion_y_suma_exacto(long[] pesos, long total, long[] esperado)
    {
        var partes = PrecioDeImpresiones.Repartir(pesos, total);
        Assert.Equal(esperado, partes);
        Assert.Equal(total, partes.Sum());
    }

    [Fact]
    public async Task Queda_el_de_antes_quien_y_cuando_y_se_vuelve_a_el()
    {
        var caja = _base.Pos.NuevaCaja("Caja 1");
        await using var db = _base.Contexto();
        var trabajo = await _base.Registro(db).RegistrarAsync(Trabajo(caja, "Tesis.pdf", Ahora, paginas: 12));
        var calculado = trabajo.PrecioCentavos;
        var precio = Precio(db);

        var leidos = await precio.LeerAsync(PosDePrueba.Sucursal, [trabajo.Id]);
        await precio.CambiarAsync(leidos, calculado + 1000, Ana, "  le sumé el engargolado  ");
        Assert.Equal(calculado + 1000, trabajo.PrecioCentavos);
        Assert.Equal((calculado, Ana, Ahora, "le sumé el engargolado"),
            (trabajo.PrecioAntesDelCambioCentavos, trabajo.PrecioCambiadoPorId, trabajo.PrecioCambiadoUtc, trabajo.NotaDelPrecio));

        // Otra vez: el de antes sigue siendo el calculado, y la nota vacía se va.
        await precio.CambiarAsync(leidos, calculado + 500, Ana, " ");
        Assert.Equal((calculado + 500, calculado, (string?)null), (trabajo.PrecioCentavos, trabajo.PrecioAntesDelCambioCentavos, trabajo.NotaDelPrecio));

        // Guardado: otro contexto lo lee igual.
        await using (var otro = _base.Contexto())
            Assert.Equal(calculado, (await otro.Set<TrabajoImpresion>().FindAsync(trabajo.Id))!.PrecioAntesDelCambioCentavos);

        await precio.VolverAsync(leidos);
        Assert.Equal((calculado, (long?)null, (Guid?)null), (trabajo.PrecioCentavos, trabajo.PrecioAntesDelCambioCentavos, trabajo.PrecioCambiadoPorId));
    }

    [Fact]
    public async Task Nunca_debajo_del_costo_ni_en_cero_y_el_lote_suma_lo_escrito()
    {
        var caja = _base.Pos.NuevaCaja("Caja 1");
        await using var db = _base.Contexto();
        var registro = _base.Registro(db);
        var a = await registro.RegistrarAsync(Trabajo(caja, "Uno.pdf", Ahora, paginas: 4));
        var b = await registro.RegistrarAsync(Trabajo(caja, "Dos.pdf", Ahora, paginas: 8));
        var precio = Precio(db);
        var una = await precio.LeerAsync(PosDePrueba.Sucursal, [a.Id]);

        Assert.True(a.CostoCentavos > 1);
        var debajo = await Assert.ThrowsAsync<InvalidOperationException>(() => precio.CambiarAsync(una, a.CostoCentavos - 1, Ana, null));
        Assert.Equal(PrecioDeImpresiones.DebajoDelCosto, debajo.Message);
        await Assert.ThrowsAsync<ArgumentException>(() => precio.CambiarAsync(una, 0, Ana, null));
        Assert.Null(a.PrecioAntesDelCambioCentavos);
        // Justo en el costo sí.
        await precio.CambiarAsync(una, a.CostoCentavos, Ana, null);
        await precio.VolverAsync(una);

        // El lote: el total, repartido por su precio. Repartido, ninguna debajo de su costo.
        var lote = await precio.LeerAsync(PosDePrueba.Sucursal, [a.Id, b.Id]);
        var (precioA, precioB) = (a.PrecioCentavos, b.PrecioCentavos);
        await precio.CambiarAsync(lote, precioA + precioB + 100, Ana, null);
        Assert.Equal(precioA + precioB + 100, a.PrecioCentavos + b.PrecioCentavos);
        Assert.Equal((precioA, precioB), (a.PrecioAntesDelCambioCentavos, b.PrecioAntesDelCambioCentavos));
        await Assert.ThrowsAsync<InvalidOperationException>(() => precio.CambiarAsync(lote, a.CostoCentavos + 1, Ana, null));
    }

    [Fact]
    public async Task Con_el_precio_cambiado_no_se_cobra_lo_cotizado_ni_solo_lo_que_salio_y_lo_cobrado_ya_no_cambia()
    {
        var caja = _base.Pos.NuevaCaja("Caja 1");
        await using var db = _base.Contexto();
        var registro = _base.Registro(db);
        var medido = Trabajo(caja, "Atasco.pdf", Ahora, paginas: 6);
        var trabajo = await registro.RegistrarAsync(medido);
        await _base.Impresora(db).AplicarVerificacionAsync([new PageAuditor.JobCount(medido.Id, 6, 2)]);
        var costos = await registro.CostosAsync(PosDePrueba.Sucursal);
        Assert.NotNull(RegistroImpresiones.PrecioSoloLoQueSalio(trabajo, costos));

        var precio = Precio(db);
        var leidos = await precio.LeerAsync(PosDePrueba.Sucursal, [trabajo.Id]);
        await precio.CambiarAsync(leidos, trabajo.PrecioCentavos, Ana, null);
        // Ya no se ofrece «cobrar lo que salió», y si se pide, dice por qué.
        Assert.Null(RegistroImpresiones.PrecioSoloLoQueSalio(trabajo, costos));
        var ex = Assert.Throws<InvalidOperationException>(() => trabajo.CobrarSoloLoQueSalio(100));
        Assert.Equal(TrabajoImpresion.ConPrecioCambiado, ex.Message);

        // Lo cotizado tampoco (revisión del PR #257: la prueba decía «lo cotizado» y no lo probaba).
        var cotizada = new TrabajoImpresion
        {
            Tipo = TipoTrabajoImpresion.Impresion, Documento = "Cotizada.pdf", Pc = "", Cola = "", Tamano = "Carta", TipoPapel = "Normal",
            Calidad = "Normal", DetalleJson = "{}", PrecioCentavos = 900, PrecioCotizadoCentavos = 800, PrecioImpresoCentavos = 900, CotizacionId = Guid.NewGuid(),
        };
        cotizada.CambiarPrecio(1000, Ana, Ahora, null);
        Assert.Equal(TrabajoImpresion.ConPrecioCambiado, Assert.Throws<InvalidOperationException>(() => cotizada.CobrarLoCotizado(true)).Message);

        // Cobrada, ni se lee para cambiarla ni vuelve.
        trabajo.Cobrar(Guid.NewGuid(), Ahora);
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => precio.LeerAsync(PosDePrueba.Sucursal, [trabajo.Id]));
        Assert.Throws<InvalidOperationException>(() => trabajo.VolverAlPrecioDeAntes());
    }

    [Fact]
    public void La_tarjeta_Copias_o_celular_no_cambia_de_precio()
    {
        var trabajo = new TrabajoImpresion
        {
            Tipo = TipoTrabajoImpresion.Contador, Documento = "Copias o celular", Pc = "", Cola = "", Tamano = "Carta", TipoPapel = "Normal",
            Calidad = "Normal", DetalleJson = "{}", PrecioCentavos = 500,
        };
        var ex = Assert.Throws<InvalidOperationException>(() => trabajo.CambiarPrecio(800, Ana, DateTime.UtcNow, null));
        Assert.Equal(TextosDelPrecio.ContadorSinPrecio, ex.Message);
    }

    /// <summary>
    /// Con el servicio (S, #242) y el papel (P, #247): con un servicio marcado el precio se cambia ahí; marcarlo sobre un precio cambiado toma
    /// como precio de la impresión el de antes del cambio; con el precio cambiado, el papel no se cambia (recalcular lo borraría).
    /// </summary>
    [Fact]
    public async Task Con_el_servicio_y_el_papel()
    {
        var caja = _base.Pos.NuevaCaja("Caja 1");
        await using var db = _base.Contexto();
        var trabajo = await _base.Registro(db).RegistrarAsync(Trabajo(caja, "curp de prueba.pdf", Ahora));
        var calculado = trabajo.PrecioCentavos;
        var precio = Precio(db);
        var leidos = await precio.LeerAsync(PosDePrueba.Sucursal, [trabajo.Id]);
        await precio.CambiarAsync(leidos, calculado + 300, Ana, null);

        var papel = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _base.Registro(db).CambiarPapelAsync(trabajo.Id, new PapelDelInventario(Guid.NewGuid(), "Bond", 100, 50)));
        Assert.Equal(TrabajoImpresion.ConPrecioCambiado, papel.Message);

        await new RegistroServiciosDeImpresion(db, _base.Pos).MarcarAsync(PosDePrueba.Sucursal,
            new SolicitudServicioImpresion(Ana, [trabajo.Id], "curp", null, 1000));
        Assert.Equal((1000L, calculado, (long?)null), (trabajo.PrecioCentavos, trabajo.PrecioSinServicioCentavos, trabajo.PrecioAntesDelCambioCentavos));
        var conServicio = Assert.Throws<InvalidOperationException>(() => trabajo.CambiarPrecio(2000, Ana, Ahora, null));
        Assert.Equal(TrabajoImpresion.ConServicio, conServicio.Message);
    }
}
