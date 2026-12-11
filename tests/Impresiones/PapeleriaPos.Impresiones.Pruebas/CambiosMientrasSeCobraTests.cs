using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using PapeleriaPos.Impresiones.Contratos;
using PapeleriaPos.Impresiones.Datos;
using PapeleriaPos.Impresiones.Medicion;

namespace PapeleriaPos.Impresiones.Pruebas;

/// <summary>
/// Una impresión que se cobra en una caja mientras en otra (o en la vigilancia de la impresora) se le cambia algo (auditoría 2, A8-01). Lo
/// que se cobró manda: el cambio de la otra no se escribe sobre una impresión ya cobrada, y el cobro no se queda con un precio que ya
/// cambió. «Otra caja la cobra» se pone siempre en el mismo lugar, entre lo que lee la operación y lo que escribe (<see cref="AntesDeEscribir"/>):
/// sin depender de tiempos.
/// </summary>
public sealed class CambiosMientrasSeCobraTests : IAsyncLifetime
{
    private BaseDelModulo _base = null!;
    private CajaDelPos _caja = null!;

    private DateTime Ahora => _base.Pos.Hora.Ahora.UtcDateTime;

    public async Task InitializeAsync()
    {
        _base = await BaseDelModulo.CrearAsync();
        _caja = _base.Pos.NuevaCaja("CAJA1");
    }

    public async Task DisposeAsync() => await _base.DisposeAsync();

    private TrabajoMedidoDto Trabajo(string documento, int paginas = 1, int? impresora = null) =>
        new(Guid.NewGuid(), _caja.Id, null, "CAJA1", "WF-6590", 7, documento, "cajero", Ahora, EstadoTrabajo.Impreso,
            new AjustesTrabajoDto("Standard", "Plain", "NorthAmericaLetter", 215.9, 279.4, false, false, 1, 1, true),
            [.. Enumerable.Range(0, paginas).Select(_ => new CoberturaPaginaDto(0, 0, 0, 0.05, 0.05, 93.5, false))], true, null, null, Ahora.AddSeconds(-20),
            Impresora: impresora);

    private async Task<TrabajoImpresion> ImprimirAsync(string documento, int paginas = 1)
    {
        await using var db = _base.Contexto();
        return await _base.Registro(db).RegistrarAsync(Trabajo(documento, paginas));
    }

    private async Task<TrabajoImpresion> LeerAsync(Guid id)
    {
        await using var db = _base.Contexto();
        return await db.Set<TrabajoImpresion>().AsNoTracking().SingleAsync(t => t.Id == id);
    }

    /// <summary>Otra caja la cobra completa, como el cobro: la carga, aparta la base, la marca cobrada con su venta y guarda.</summary>
    private async Task<Guid> CobrarEnOtraCajaAsync(Guid id)
    {
        var venta = Guid.NewGuid();
        await using var db = _base.Contexto();
        var cargadas = await _base.EnLaVenta(db).ParaCobrarAsync(PosDePrueba.Sucursal, [id]);
        await using var tx = await db.Database.BeginTransactionAsync();
        await _base.EnLaVenta(db).CobrarAsync(cargadas, venta, Ahora);
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return venta;
    }

    /// <summary>Que sigue cobrada en esa venta, con el precio con que se cobró y sin servicio.</summary>
    private async Task SigueCobradaAsync(Guid id, Guid venta, long precio)
    {
        var t = await LeerAsync(id);
        Assert.Equal((EstadoCobroImpresion.Cobrada, venta, precio, (Guid?)null, (MotivoNoVendida?)null),
            (t.Cobro, t.VentaId!.Value, t.PrecioCentavos, t.ServicioId, t.MotivoNoVendida));
    }

    // ── Lo que hace F2 en otra caja mientras se cobra ───────────────────────

    [Fact]
    public async Task No_vendida_no_cambia_una_impresion_que_otra_caja_acaba_de_cobrar()
    {
        var trabajo = await ImprimirAsync("Tarea.pdf", 2);
        var venta = Guid.Empty;
        var otraCaja = new AntesDeEscribir(async () => venta = await CobrarEnOtraCajaAsync(trabajo.Id));

        await using (var db = _base.Contexto(otraCaja))
        {
            var ex = await Assert.ThrowsAsync<ImpresionesYaNoPorCobrar>(() =>
                _base.Registro(db).NoVendidaAsync(trabajo.Id, new SolicitudNoVendida(Guid.NewGuid(), MotivoNoVendida.SalioMal, null)));
            Assert.Equal("«Tarea.pdf» ya no está por cobrar (se cobró en otra caja o se marcó no vendida): no se cambió nada.", ex.Message);
        }

        Assert.True(otraCaja.Paso);
        await SigueCobradaAsync(trabajo.Id, venta, trabajo.PrecioCentavos);
    }

    [Fact]
    public async Task Marcarla_como_servicio_no_cambia_una_impresion_que_otra_caja_acaba_de_cobrar()
    {
        var trabajo = await ImprimirAsync("cita.pdf");
        var venta = Guid.Empty;
        var otraCaja = new AntesDeEscribir(async () => venta = await CobrarEnOtraCajaAsync(trabajo.Id));

        await using (var db = _base.Contexto(otraCaja))
            await Assert.ThrowsAsync<ImpresionesYaNoPorCobrar>(() => new RegistroServiciosDeImpresion(db, _base.Pos).MarcarAsync(PosDePrueba.Sucursal,
                new SolicitudServicioImpresion(Guid.NewGuid(), [trabajo.Id], "otro", null, trabajo.PrecioCentavos + 4000)));

        Assert.True(otraCaja.Paso);
        await SigueCobradaAsync(trabajo.Id, venta, trabajo.PrecioCentavos);
        await using var lectura = _base.Contexto();
        Assert.Empty(await lectura.Set<ServicioDeImpresion>().ToListAsync());
    }

    [Fact]
    public async Task Quitar_el_servicio_no_cambia_una_impresion_que_otra_caja_acaba_de_cobrar()
    {
        var trabajo = await ImprimirAsync("cita.pdf");
        var cobrado = trabajo.PrecioCentavos + 4000;
        ServicioDeImpresion servicio;
        await using (var db = _base.Contexto())
        {
            await new RegistroServiciosDeImpresion(db, _base.Pos).MarcarAsync(PosDePrueba.Sucursal,
                new SolicitudServicioImpresion(Guid.NewGuid(), [trabajo.Id], "otro", null, cobrado));
            servicio = await db.Set<ServicioDeImpresion>().SingleAsync();
        }
        var venta = Guid.Empty;
        var otraCaja = new AntesDeEscribir(async () => venta = await CobrarEnOtraCajaAsync(trabajo.Id));

        await using (var db = _base.Contexto(otraCaja))
            await Assert.ThrowsAsync<ImpresionesYaNoPorCobrar>(() =>
                new RegistroServiciosDeImpresion(db, _base.Pos).QuitarAsync(PosDePrueba.Sucursal, servicio.Id));

        Assert.True(otraCaja.Paso);
        var t = await LeerAsync(trabajo.Id);
        Assert.Equal((EstadoCobroImpresion.Cobrada, venta, cobrado, servicio.Id), (t.Cobro, t.VentaId!.Value, t.PrecioCentavos, t.ServicioId!.Value));
        await using var lectura = _base.Contexto();
        Assert.Single(await lectura.Set<ServicioDeImpresion>().ToListAsync());
    }

    [Fact]
    public async Task Solo_lo_que_salio_no_cambia_una_impresion_que_otra_caja_acaba_de_cobrar()
    {
        var trabajo = await ImprimirAsync("Cartel.pdf", 4);
        await using (var db = _base.Contexto())
        {
            // La impresora contó 2 de 4: F2 ofrece cobrar solo lo que salió.
            var t = (await db.Set<TrabajoImpresion>().FindAsync(trabajo.Id))!;
            t.AplicarCarasContadas(2);
            await db.SaveChangesAsync();
        }
        var venta = Guid.Empty;
        var otraCaja = new AntesDeEscribir(async () => venta = await CobrarEnOtraCajaAsync(trabajo.Id));

        await using (var db = _base.Contexto(otraCaja))
            await Assert.ThrowsAsync<ImpresionesYaNoPorCobrar>(() => _base.Registro(db).SoloLoQueSalioAsync(trabajo.Id));

        Assert.True(otraCaja.Paso);
        await SigueCobradaAsync(trabajo.Id, venta, trabajo.PrecioCentavos);
        Assert.Null((await LeerAsync(trabajo.Id)).PrecioCompletoCentavos);
    }

    [Fact]
    public async Task Elegir_lo_cotizado_no_cambia_una_impresion_que_otra_caja_acaba_de_cobrar()
    {
        var trabajo = await ImprimirAsync("Tesis.pdf", 3);
        await using (var db = _base.Contexto())
        {
            var cotizacion = new CotizacionImpresion
            {
                Id = Guid.NewGuid(), SucursalId = PosDePrueba.Sucursal, CreadaUtc = Ahora.AddMinutes(-5), VenceUtc = Ahora.AddDays(15),
                Documento = "Tesis.pdf", Tamano = "Carta", TipoPapel = "Plain", Calidad = "Standard", PrecioCentavos = trabajo.PrecioCentavos + 500,
            };
            db.Set<CotizacionImpresion>().Add(cotizacion);
            var t = (await db.Set<TrabajoImpresion>().FindAsync(trabajo.Id))!;
            t.LigarCotizacion(cotizacion, cobrarLoCotizado: false);
            await db.SaveChangesAsync();
        }
        var venta = Guid.Empty;
        var otraCaja = new AntesDeEscribir(async () => venta = await CobrarEnOtraCajaAsync(trabajo.Id));

        await using (var db = _base.Contexto(otraCaja))
            await Assert.ThrowsAsync<ImpresionesYaNoPorCobrar>(() => new RegistroCotizaciones(db, _base.Pos).CobrarLoCotizadoAsync(trabajo.Id, true));

        Assert.True(otraCaja.Paso);
        await SigueCobradaAsync(trabajo.Id, venta, trabajo.PrecioCentavos);
        Assert.False((await LeerAsync(trabajo.Id)).CobraLoCotizado);
    }

    // ── El cobro, cuando otra caja le cambió algo después de cargarla ───────

    [Fact]
    public async Task El_cobro_no_se_queda_con_el_precio_de_antes_si_otra_caja_le_marco_un_servicio()
    {
        var trabajo = await ImprimirAsync("cita.pdf");
        await using var cobro = _base.Contexto();
        // El cobro la carga (antes de su candado)...
        var cargadas = await _base.EnLaVenta(cobro).ParaCobrarAsync(PosDePrueba.Sucursal, [trabajo.Id]);
        // ...otra caja la marca como servicio y guarda...
        await using (var db = _base.Contexto())
            await new RegistroServiciosDeImpresion(db, _base.Pos).MarcarAsync(PosDePrueba.Sucursal,
                new SolicitudServicioImpresion(Guid.NewGuid(), [trabajo.Id], "otro", null, trabajo.PrecioCentavos + 4000));

        // ...y el cobro, ya con su candado, no la cobra con lo que cargó.
        await using (var tx = await cobro.Database.BeginTransactionAsync())
        {
            var ex = await Assert.ThrowsAsync<ImpresionesYaNoPorCobrar>(() => _base.EnLaVenta(cobro).CobrarAsync(cargadas, Guid.NewGuid(), Ahora));
            Assert.Equal([trabajo.Id], ex.Ids);
            Assert.Equal("«cita.pdf» cambió en otra caja mientras se cobraba (su precio, su papel o su servicio): quítala del ticket y vuelve a "
                + "elegirla en F2. No se cobró nada.", ex.Message);
        }

        var t = await LeerAsync(trabajo.Id);
        Assert.Equal((EstadoCobroImpresion.PorCobrar, trabajo.PrecioCentavos + 4000), (t.Cobro, t.PrecioCentavos));
        Assert.NotNull(t.ServicioId);
    }

    [Fact]
    public async Task El_cobro_no_se_queda_con_el_precio_de_antes_si_otra_caja_le_cambio_el_precio()
    {
        var trabajo = await ImprimirAsync("Tarea.pdf", 2);
        var otro = await ImprimirAsync("Otra.pdf");
        await using var cobro = _base.Contexto();
        var cargadas = await _base.EnLaVenta(cobro).ParaCobrarAsync(PosDePrueba.Sucursal, [trabajo.Id, otro.Id]);
        await using (var db = _base.Contexto())
        {
            var precio = new PrecioDeImpresiones(db, _base.Pos);
            await precio.CambiarAsync(await precio.LeerAsync(PosDePrueba.Sucursal, [trabajo.Id]), trabajo.PrecioCentavos + 300, Guid.NewGuid(), "a mano");
        }

        await using (var tx = await cobro.Database.BeginTransactionAsync())
        {
            var ex = await Assert.ThrowsAsync<ImpresionesYaNoPorCobrar>(() => _base.EnLaVenta(cobro).CobrarAsync(cargadas, Guid.NewGuid(), Ahora));
            // Solo la que cambió.
            Assert.Equal([trabajo.Id], ex.Ids);
        }

        Assert.Equal(EstadoCobroImpresion.PorCobrar, (await LeerAsync(otro.Id)).Cobro);
        var t = await LeerAsync(trabajo.Id);
        Assert.Equal((EstadoCobroImpresion.PorCobrar, trabajo.PrecioCentavos + 300), (t.Cobro, t.PrecioCentavos));
        // Cargada otra vez, con el precio de ahora, se cobra.
        await CobrarEnOtraCajaAsync(trabajo.Id);
        Assert.Equal(EstadoCobroImpresion.Cobrada, (await LeerAsync(trabajo.Id)).Cobro);
    }

    [Fact]
    public async Task El_cobro_no_se_queda_con_el_papel_de_antes_si_otra_caja_lo_cambio()
    {
        var trabajo = await ImprimirAsync("Folleto.pdf", 3);
        var opalina = new PapelDelInventario(Guid.NewGuid(), "Opalina carta 225 g", 350, 180);
        await using var cobro = _base.Contexto();
        var cargadas = await _base.EnLaVenta(cobro).ParaCobrarAsync(PosDePrueba.Sucursal, [trabajo.Id]);
        await using (var db = _base.Contexto())
            await _base.Registro(db).CambiarPapelAsync(trabajo.Id, opalina);

        await using (var tx = await cobro.Database.BeginTransactionAsync())
        {
            var ex = await Assert.ThrowsAsync<ImpresionesYaNoPorCobrar>(() => _base.EnLaVenta(cobro).CobrarAsync(cargadas, Guid.NewGuid(), Ahora));
            Assert.Equal([trabajo.Id], ex.Ids);
        }

        var t = await LeerAsync(trabajo.Id);
        Assert.Equal((EstadoCobroImpresion.PorCobrar, opalina.VarianteId), (t.Cobro, t.PapelVarianteId));
        await CobrarEnOtraCajaAsync(trabajo.Id);
        Assert.Equal(EstadoCobroImpresion.Cobrada, (await LeerAsync(trabajo.Id)).Cobro);
    }

    // ── Las tarjetas «Copias o celular» ─────────────────────────────────────

    private async Task<Impresora> ImpresoraAsync(string nombre = "WF-6590", string host = "192.0.2.10")
    {
        await using var db = _base.Contexto();
        return await _base.Impresora(db).AgregarAsync(PosDePrueba.Sucursal, nombre, PerfilImpresora.WF6590, host);
    }

    /// <summary>Una lectura del contador después de <paramref name="despuesDe"/> segundos y la revisión de sus tarjetas, en un contexto con esos interceptores.</summary>
    private async Task<bool> LeerContadorAsync(Impresora impresora, long contador, int despuesDe = 10, params IInterceptor[] interceptores)
    {
        _base.Pos.Hora.Ahora += TimeSpan.FromSeconds(despuesDe);
        var lectura = new PrinterStatus
        {
            TakenUtc = Ahora, InkK = 80, InkC = 80, InkM = 80, InkY = 80, LifeCount = contador, ColorCount = 400, MonoCount = contador - 400, Serial = "X1",
        };
        await using (var db = _base.Contexto())
        {
            var servicio = _base.Impresora(db);
            await servicio.GuardarLecturaAsync((await servicio.PorIdAsync(impresora.Id))!, lectura);
        }
        await using var otra = _base.Contexto(interceptores);
        return await new TarjetasDelContador(otra, _base.Pos).RevisarAsync(impresora.Id, lectura, false);
    }

    /// <summary>Lecturas sin caras nuevas hasta que pasan la pausa y lo que se espera a las PC.</summary>
    private async Task CerrarAsync(Impresora impresora, long contador, params IInterceptor[] interceptores)
    {
        await LeerContadorAsync(impresora, contador, 70, interceptores);
        await LeerContadorAsync(impresora, contador, 30, interceptores);
    }

    private async Task<List<TrabajoImpresion>> TarjetasAsync()
    {
        await using var db = _base.Contexto();
        return await db.Set<TrabajoImpresion>().AsNoTracking().Where(t => t.Tipo == TipoTrabajoImpresion.Contador).ToListAsync();
    }

    /// <summary>Una tarjeta de <paramref name="caras"/> caras por cobrar en la impresora, y a qué hora empezaron.</summary>
    private async Task<(TrabajoImpresion Tarjeta, DateTime Cuando)> TarjetaAsync(Impresora impresora, int caras)
    {
        await LeerContadorAsync(impresora, 1000);
        await LeerContadorAsync(impresora, 1000 + caras);
        var cuando = Ahora;
        await CerrarAsync(impresora, 1000 + caras);
        return (Assert.Single(await TarjetasAsync()), cuando);
    }

    [Fact]
    public async Task La_vigilancia_no_quita_una_tarjeta_que_otra_caja_acaba_de_cobrar_y_lo_que_llega_tarde_lo_dice()
    {
        var wf = await ImpresoraAsync();
        var (tarjeta, cuando) = await TarjetaAsync(wf, 3);
        // Lo de una PC llega tarde con esas 3 caras: la siguiente revisión quitaría la tarjeta...
        TrabajoImpresion tarde;
        await using (var db = _base.Contexto())
            tarde = await _base.Registro(db).RegistrarAsync(Trabajo("Tarea.pdf", 3, wf.Numero) with { ImpresoUtc = cuando.AddSeconds(-5) });
        // ...pero otra caja la cobra a la mitad de la revisión.
        var venta = Guid.Empty;
        var otraCaja = new AntesDeEscribir(async () => venta = await CobrarEnOtraCajaAsync(tarjeta.Id));

        await Assert.ThrowsAsync<ImpresionesYaNoPorCobrar>(() => CerrarAsync(wf, 1003, otraCaja));

        Assert.True(otraCaja.Paso);
        await SigueCobradaAsync(tarjeta.Id, venta, tarjeta.PrecioCentavos);
        Assert.Equal(3, (await LeerAsync(tarjeta.Id)).Caras);
        // La siguiente lectura ya la ve cobrada: no la toca, y lo que llegó tarde avisa que sus caras ya se cobraron en la tarjeta.
        await CerrarAsync(wf, 1003);
        await SigueCobradaAsync(tarjeta.Id, venta, tarjeta.PrecioCentavos);
        Assert.Contains(TarjetasDelContador.YaContada, (await LeerAsync(tarde.Id)).Nota);
    }

    [Fact]
    public async Task Partir_una_tarjeta_no_la_cambia_si_otra_caja_acaba_de_cobrarla()
    {
        var wf = await ImpresoraAsync();
        var (tarjeta, _) = await TarjetaAsync(wf, 6);
        var venta = Guid.Empty;
        var otraCaja = new AntesDeEscribir(async () => venta = await CobrarEnOtraCajaAsync(tarjeta.Id));

        await using (var db = _base.Contexto(otraCaja))
            await Assert.ThrowsAsync<ImpresionesYaNoPorCobrar>(() =>
                new TarjetasDelContador(db, _base.Pos).PartirAsync(tarjeta.Id, new SolicitudPartirTarjeta(Guid.NewGuid(), _caja.Id, 2, 0, 4, 0)));

        Assert.True(otraCaja.Paso);
        await SigueCobradaAsync(tarjeta.Id, venta, tarjeta.PrecioCentavos);
        Assert.Equal(6, (await LeerAsync(tarjeta.Id)).Caras);
        // Ni salieron las copias.
        await using var lectura = _base.Contexto();
        Assert.False(await lectura.Set<TrabajoImpresion>().AnyAsync(t => t.Tipo == TipoTrabajoImpresion.Copia));
    }

    [Fact]
    public async Task Ligar_una_tarjeta_con_unas_copias_no_la_quita_si_otra_caja_acaba_de_cobrarla()
    {
        var wf = await ImpresoraAsync();
        var otra = await ImpresoraAsync("WF-6590 2", "192.0.2.12");
        var (tarjeta, _) = await TarjetaAsync(wf, 3);
        // Unas copias registradas en la otra impresora (se equivocaron de impresora).
        TrabajoImpresion copias;
        await using (var db = _base.Contexto())
            copias = await _base.Registro(db).RegistrarCopiasAsync(new SolicitudCopias(Guid.NewGuid(), _caja.Id, null, 2, false, "Carta", false, null, null,
                otra.Numero));
        var venta = Guid.Empty;
        var otraCaja = new AntesDeEscribir(async () => venta = await CobrarEnOtraCajaAsync(tarjeta.Id));

        await using (var db = _base.Contexto(otraCaja))
        {
            var ex = await Assert.ThrowsAnyAsync<InvalidOperationException>(() =>
                new TarjetasDelContador(db, _base.Pos).LigarAsync(tarjeta.Id, new SolicitudLigarTarjeta(Guid.NewGuid(), copias.Id)));
            Assert.Contains("ya no está por cobrar", ex.Message);
        }

        Assert.True(otraCaja.Paso);
        await SigueCobradaAsync(tarjeta.Id, venta, tarjeta.PrecioCentavos);
        // Las copias, como estaban: en su impresora y con sus caras.
        var despues = await LeerAsync(copias.Id);
        Assert.Equal((otra.Id, 2), (despues.ImpresoraId!.Value, despues.Caras));
    }
}

/// <summary>
/// Hace algo una sola vez, justo antes de que su contexto empiece a escribir: al abrir su transacción o al guardar, lo que llegue primero. Así
/// una prueba pone lo que pasa en otra caja entre lo que una operación lee y lo que escribe, siempre en el mismo lugar.
/// </summary>
public sealed class AntesDeEscribir(Func<Task> otraCaja) : IDbTransactionInterceptor, ISaveChangesInterceptor
{
    /// <summary>Si ya pasó lo de la otra caja.</summary>
    public bool Paso { get; private set; }

    private async Task UnaVezAsync()
    {
        if (Paso)
            return;
        Paso = true;
        await otraCaja();
    }

    public async ValueTask<InterceptionResult<DbTransaction>> TransactionStartingAsync(DbConnection connection, TransactionStartingEventData eventData,
        InterceptionResult<DbTransaction> result, CancellationToken cancellationToken = default)
    {
        await UnaVezAsync();
        return result;
    }

    public async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        await UnaVezAsync();
        return result;
    }
}
