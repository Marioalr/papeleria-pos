using PapeleriaPos.Impresiones.Contratos;
using PapeleriaPos.Impresiones.Datos;
using PapeleriaPos.Impresiones.Medicion;

namespace PapeleriaPos.Impresiones.Pruebas;

/// <summary>
/// Lo que pasa con un trabajo cuando la impresora cuenta tarde sus caras (A3, 2026-12-09). El dinero solo cambia mientras está por cobrar;
/// el precio, nunca. Nombres y montos inventados.
/// </summary>
public sealed class CuentaTardiaTests : IAsyncLifetime
{
    private BaseDelModulo _base = null!;

    private DateTime Ahora => _base.Pos.Hora.Ahora.UtcDateTime;

    public async Task InitializeAsync() => _base = await BaseDelModulo.CrearAsync();

    public async Task DisposeAsync() => await _base.DisposeAsync();

    private static TrabajoMedidoDto Trabajo(CajaDelPos caja, string documento, DateTime impresoUtc, int paginas) =>
        new(Guid.NewGuid(), caja.Id, null, "PC-PRUEBA", "Cola de prueba", 7, documento, "cajero", impresoUtc, EstadoTrabajo.Impreso,
            new AjustesTrabajoDto("Photo", "Plain", "NorthAmericaLetter", 215.9, 279.4, true, false, 1, 1, true),
            Enumerable.Range(0, paginas).Select(_ => new CoberturaPaginaDto(0.2, 0.2, 0.2, 0.1, 0.05, 50, false)).ToList(),
            true, null, null, impresoUtc.AddSeconds(-20));

    private static (long, long, long, long, double, int) Costos(TrabajoImpresion t) =>
        (t.CostoTintaCentavos, t.CostoPapelCentavos, t.CostoOtrosCentavos, t.CostoCentavos, t.TintaC + t.TintaM + t.TintaY + t.TintaK, t.CarasColor);

    [Fact]
    public async Task Por_cobrar_vuelve_el_costo_se_quita_el_chip_y_ya_se_puede_cambiar_el_papel()
    {
        var caja = _base.Pos.NuevaCaja("Caja 1");
        var medido = Trabajo(caja, "Foto lenta.jpg", Ahora, paginas: 1);
        await using var db = _base.Contexto();
        var trabajo = await _base.Registro(db).RegistrarAsync(medido);
        var (completo, precio) = (Costos(trabajo), trabajo.PrecioCentavos);
        await _base.Impresora(db).AplicarVerificacionAsync([new PageAuditor.JobCount(medido.Id, 1, 0)]);
        Assert.Equal((0L, 0L, 0L, 0L, 0d, 0), Costos(trabajo));

        var cambio = Assert.Single(await _base.Impresora(db).AcreditarCarasTardiasAsync([new CortosPendientes.Credito(medido.Id, 1)]));

        Assert.Equal((1, 1, EstadoCobroImpresion.PorCobrar), (cambio.Contadas, cambio.Caras, cambio.Cobro));
        Assert.DoesNotContain("Foto lenta", cambio.Trabajo + cambio.Pc);
        Assert.Equal(1, trabajo.CarasContadas);
        Assert.False(trabajo.FaltaronCaras);
        Assert.Equal(completo, Costos(trabajo));
        Assert.Equal(precio, trabajo.PrecioCentavos);
        // El papel ya no lo frena una cuenta corta.
        await _base.Registro(db).CambiarPapelAsync(trabajo.Id, new PapelDelInventario(Guid.NewGuid(), "Papel foto carta", 900, 300));
    }

    [Fact]
    public async Task Tres_de_cinco_luego_cinco_de_cinco_en_dos_pasos()
    {
        var caja = _base.Pos.NuevaCaja("Caja 1");
        var medido = Trabajo(caja, "Cinco caras.pdf", Ahora, paginas: 5);
        await using var db = _base.Contexto();
        var trabajo = await _base.Registro(db).RegistrarAsync(medido);
        var completo = Costos(trabajo);
        await _base.Impresora(db).AplicarVerificacionAsync([new PageAuditor.JobCount(medido.Id, 5, 1)]);

        await _base.Impresora(db).AcreditarCarasTardiasAsync([new CortosPendientes.Credito(medido.Id, 2)]);
        Assert.Equal(3, trabajo.CarasContadas);
        Assert.Equal((long)Math.Round(completo.Item1 * 0.6, MidpointRounding.AwayFromZero), trabajo.CostoTintaCentavos);
        await _base.Impresora(db).AcreditarCarasTardiasAsync([new CortosPendientes.Credito(medido.Id, 9)]);
        Assert.Equal(5, trabajo.CarasContadas);
        Assert.Equal(completo, Costos(trabajo));
    }

    [Fact]
    public void Cobrada_solo_cambia_la_cuenta_y_lo_resuelto_no_cambia()
    {
        TrabajoImpresion Corta(EstadoCobroImpresion cobro, long? precioCompleto = null)
        {
            var t = new TrabajoImpresion
            {
                Tipo = TipoTrabajoImpresion.Impresion, Documento = "Uno", Pc = "", Cola = "", Tamano = "Carta", TipoPapel = "Normal", Calidad = "Normal",
                DetalleJson = "{}", Caras = 2, CostoTintaCentavos = 200, CostoPapelCentavos = 40, CostoOtrosCentavos = 20, CostoCentavos = 260,
                PrecioCentavos = 1000,
            };
            t.AplicarCarasContadas(1);
            (t.Cobro, t.PrecioCompletoCentavos) = (cobro, precioCompleto);
            return t;
        }

        // Ya cobrada: la cuenta sí, el costo se queda como se cobró (igual que en la venta).
        var cobrada = Corta(EstadoCobroImpresion.Cobrada);
        Assert.Equal(1, cobrada.AcreditarCarasTardias(1));
        Assert.Equal((2, 130L, 1000L), (cobrada.CarasContadas!.Value, cobrada.CostoCentavos, cobrada.PrecioCentavos));
        // Resuelta por una persona: nada.
        foreach (var resuelta in new[] { Corta(EstadoCobroImpresion.NoVendida), Corta(EstadoCobroImpresion.PorCobrar, precioCompleto: 1000) })
        {
            Assert.Equal(0, resuelta.AcreditarCarasTardias(1));
            Assert.Equal(1, resuelta.CarasContadas);
        }
        // Por cobrar, pero de antes (sin «SinVerificar»): la cuenta sí, el costo no se puede volver a poner.
        var deAntes = Corta(EstadoCobroImpresion.PorCobrar);
        deAntes.DetalleJson = "{}";
        Assert.Equal(1, deAntes.AcreditarCarasTardias(1));
        Assert.Equal((2, 130L), (deAntes.CarasContadas!.Value, deAntes.CostoCentavos));
    }

    [Fact]
    public async Task Los_que_ya_no_esperan_se_reconocen()
    {
        var caja = _base.Pos.NuevaCaja("Caja 1");
        await using var db = _base.Contexto();
        var registro = _base.Registro(db);
        var ids = new List<Guid>();
        foreach (var nombre in new[] { "Espera.pdf", "No vendida.pdf", "Completa.pdf" })
        {
            var medido = Trabajo(caja, nombre, Ahora, paginas: 2);
            await registro.RegistrarAsync(medido);
            ids.Add(medido.Id);
        }
        await _base.Impresora(db).AplicarVerificacionAsync([new(ids[0], 2, 1), new(ids[1], 2, 1), new(ids[2], 2, 2)]);
        (await db.Set<TrabajoImpresion>().FindAsync(ids[1]))!.Cobro = EstadoCobroImpresion.NoVendida;
        await db.SaveChangesAsync();

        Assert.Equal([ids[1], ids[2]], await _base.Impresora(db).YaNoEsperanAsync(ids));
    }
}
