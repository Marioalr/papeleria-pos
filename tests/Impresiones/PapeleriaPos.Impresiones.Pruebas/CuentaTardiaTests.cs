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

        Assert.Equal((1, 1, 1, EstadoCobroImpresion.PorCobrar), (cambio.Acreditadas, cambio.Contadas, cambio.Caras, cambio.Cobro));
        // El renglón del registro: el número del día, la PC, cuántas caras y las cuentas; nunca el nombre del documento.
        Assert.Equal($"La impresora 2 contó tarde 1 cara de {TrabajoImpresion.NombreEnTexto(trabajo.NumeroDelDia)} (PC «PC-PRUEBA»): ya cuenta 1 de 1.",
            cambio.Renglon(2));
        Assert.DoesNotContain("Foto lenta", cambio.Renglon(2));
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
        // En un trámite, con «SinVerificar»: su costo no se copió a ninguna venta, así que vuelve (revisión del #401).
        var tramite = Corta(EstadoCobroImpresion.EnTramite);
        Assert.Equal(1, tramite.AcreditarCarasTardias(1));
        Assert.Equal((2, 260L), (tramite.CarasContadas!.Value, tramite.CostoCentavos));
    }

    [Fact]
    public void El_renglon_de_varias_caras_y_de_una_cobrada()
    {
        var cobrada = new ServicioImpresora.CuentaTardia(Guid.NewGuid(), "«Impresión 12»", "CAJA2", 3, 5, 5, EstadoCobroImpresion.Cobrada);
        Assert.Equal("La impresora 1 contó tarde 3 caras de «Impresión 12» (PC «CAJA2»): ya cuenta 5 de 5; ya cobrada, el costo se queda como se "
            + "cobró.", cobrada.Renglon(1));
    }

    /// <summary>
    /// La revisora (2026-12-09): lo que una persona ya resolvió como «no salió» no recibe caras después, ni con «No vendida» ni con «Cobrar lo
    /// que salió». Sale de los pendientes, y si aun así le llegara un crédito, no cambia.
    /// </summary>
    [Fact]
    public async Task No_vendida_o_con_solo_lo_que_salio_no_recibe_caras_despues()
    {
        var caja = _base.Pos.NuevaCaja("Caja 1");
        await using var db = _base.Contexto();
        var registro = _base.Registro(db);
        var (noVendida, parcial) = (Trabajo(caja, "No salió.pdf", Ahora, paginas: 1), Trabajo(caja, "A medias.pdf", Ahora, paginas: 3));
        await registro.RegistrarAsync(noVendida);
        await registro.RegistrarAsync(parcial);
        await _base.Impresora(db).AplicarVerificacionAsync([new(noVendida.Id, 1, 0), new(parcial.Id, 3, 1)]);
        var cortos = new CortosPendientes();
        cortos.AlCerrar([new(noVendida.Id, 1, 0), new(parcial.Id, 3, 1)], 1000, 1001, Ahora);
        (await db.Set<TrabajoImpresion>().FindAsync(noVendida.Id))!.Cobro = EstadoCobroImpresion.NoVendida;
        await registro.SoloLoQueSalioAsync(parcial.Id);
        await db.SaveChangesAsync();

        // Como la vigilancia: antes de acreditar, los resueltos salen de los pendientes.
        foreach (var id in await _base.Impresora(db).YaNoEsperanAsync(cortos.Pendientes))
            cortos.Quitar(id);
        Assert.False(cortos.HayPendientes);
        Assert.Empty(cortos.AlLeerSinLote(1004, Ahora.AddSeconds(30)));
        // Y aunque llegara un crédito, no cambia nada.
        Assert.Empty(await _base.Impresora(db).AcreditarCarasTardiasAsync([new(noVendida.Id, 1), new(parcial.Id, 2)]));
        Assert.Equal((0, 1), ((await db.Set<TrabajoImpresion>().FindAsync(noVendida.Id))!.CarasContadas!.Value,
            (await db.Set<TrabajoImpresion>().FindAsync(parcial.Id))!.CarasContadas!.Value));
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
