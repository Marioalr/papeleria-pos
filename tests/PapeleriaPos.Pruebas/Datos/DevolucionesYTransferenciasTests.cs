using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Datos;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Clientes;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Control;
using PapeleriaPos.Nucleo.Inventario;
using PapeleriaPos.Nucleo.Turnos;
using PapeleriaPos.Nucleo.Usuarios;
using PapeleriaPos.Nucleo.Ventas;

namespace PapeleriaPos.Pruebas.Datos;

/// <summary>
/// Devolver lo que se pagó por transferencia y el tope del cajero por ticket (auditoría 2, ola 2, grupo 2C; decisión D4 del dueño,
/// 2026-12-03: «lo recomendado», con su «Además»), y lo que cuadra con eso: verificar una transferencia una sola vez, el abono sin
/// conexión que llega junto con el corte, el corte del turno y quién devolvió en el reporte por cajero.
/// </summary>
public class DevolucionesYTransferenciasTests : IAsyncLifetime
{
    private BaseEnMemoria _base = null!;
    private readonly CatalogoMinimo _catalogo = new();
    private readonly Usuario _cajera = new() { Nombre = "Ana", NombreUsuario = "ana" };
    private readonly Usuario _encargado = new() { Nombre = "Luis", NombreUsuario = "luis", Rol = Rol.Encargado };
    /// <summary>Encargada que no verifica transferencias: su «Verificar transferencias» está en «No».</summary>
    private readonly Usuario _otraEncargada = new() { Nombre = "Eva", NombreUsuario = "eva", Rol = Rol.Encargado };
    private readonly Usuario _dueno = new() { Nombre = "Mario", NombreUsuario = "mario", Rol = Rol.Dueno };
    private readonly Caja _caja = new() { Nombre = "Caja 1", Serie = "A", EsPrincipal = true };
    private readonly ClienteRegistrado _cliente = new() { Nombre = "Cliente de prueba", LimiteCreditoCentavos = 100000, PlazoCreditoDias = 30 };
    private readonly Precio _precio;
    private Turno _turno = null!;

    public DevolucionesYTransferenciasTests() =>
        _precio = new Precio { VarianteId = _catalogo.Azul.Id, CantidadMinima = Cantidad.Piezas(1), PrecioCentavos = 15000 };

    public async Task InitializeAsync()
    {
        _base = await BaseEnMemoria.CrearAsync();
        _caja.SucursalId = _catalogo.Matriz.Id;
        _cliente.SucursalId = _catalogo.Matriz.Id;
        _cajera.EstablecerPin("1111");
        _encargado.EstablecerPin("2222");
        _dueno.EstablecerPin("3333");
        _otraEncargada.EstablecerPin("4444");
        await using var db = _base.Contexto();
        _catalogo.Agregar(db);
        db.AddRange(_caja, _cajera, _encargado, _otraEncargada, _dueno, _precio, _cliente);
        await db.SaveChangesAsync();
        // Los usuarios de antes (con su rol) reciben sus permisos, como al arrancar el servicio.
        await MigracionPermisos.AplicarAsync(db);
        var noVerifica = await db.PermisosUsuario.SingleAsync(p => p.UsuarioId == _otraEncargada.Id && p.Accion == AccionControlada.VerificarTransferencia);
        noVerifica.Nivel = NivelPermiso.NoPermitido;
        await db.SaveChangesAsync();
        await new RegistroInventario(db).RegistrarAsync(Kardex.Entrada(_catalogo.Matriz.Id, _catalogo.Azul, TipoMovimiento.Compra,
            Cantidad.Piezas(10), 50000, _base.Reloj.Ahora.UtcDateTime));
        _turno = await new RegistroCaja(db).AbrirTurnoAsync(_caja.Id, _cajera.Id, 100000);
    }

    public async Task DisposeAsync() => await _base.DisposeAsync();

    /// <summary>Plumas de $150 cada una, cobradas como digan <paramref name="cobros"/>.</summary>
    private async Task<Venta> VenderAsync(int piezas, params CobroSolicitado[] cobros)
    {
        await using var db = _base.Contexto();
        var venta = new Venta { SucursalId = _caja.SucursalId, CajaId = _caja.Id, TurnoId = _turno.Id, CajeroId = _cajera.Id, Serie = "A" };
        if (cobros.Any(c => c.Forma == FormaPago.Credito))
            venta.ClienteId = _cliente.Id;
        venta.AgregarProducto(new ProductoEnVenta(_catalogo.Azul.Id, "Pluma azul", Impuesto.Iva16, UnidadBase.Pieza, true), _catalogo.Pieza, Cantidad.Piezas(piezas), [_precio]);
        return await new RegistroCaja(db).CobrarAsync(venta, cobros);
    }

    private async Task<Devolucion> DevolverAsync(Venta venta, int piezas, Usuario quien, Guid? autorizacion = null)
    {
        await using var db = _base.Contexto();
        return await new RegistroDevoluciones(db).DevolverAsync(venta.Id, [new LineaPorDevolver(venta.Lineas.Single().Id, Cantidad.Piezas(piezas))],
            quien.Id, _caja.Id, "No le sirvió", autorizacion);
    }

    private async Task<Autorizacion> AutorizarAsync(AccionControlada accion, Usuario quien, string pin, long monto)
    {
        await using var db = _base.Contexto();
        return await new ServicioControl(db).AutorizarAsync(accion, _caja.SucursalId, _caja.Id, _cajera.Id, quien.NombreUsuario, pin, monto, "Prueba");
    }

    private async Task RevisarTransferenciaAsync(Venta venta, bool llego)
    {
        await using var db = _base.Contexto();
        await new RegistroCaja(db).VerificarTransferenciaAsync(venta.Cobros.Single(c => c.Forma == FormaPago.Transferencia).Id, _encargado.Id, llego);
    }

    private async Task<long> EsperadoAsync()
    {
        await using var db = _base.Contexto();
        return (await new RegistroCaja(db).EfectivoAsync(_turno.Id)).Esperado;
    }

    // ── A9-51: el tope cuenta lo ya devuelto del ticket ────────────────────────

    /// <summary>
    /// El cajero devuelve hasta $200 sin pedir a nadie: eso es por ticket, no por cada devolución. Una segunda devolución que con la
    /// primera pasa de $200 pide la autorización por lo que suman.
    /// </summary>
    [Fact]
    public async Task El_tope_del_cajero_cuenta_lo_ya_devuelto_del_mismo_ticket()
    {
        var venta = await VenderAsync(2, new CobroSolicitado(FormaPago.Efectivo, 30000));
        await DevolverAsync(venta, 1, _cajera);

        await Assert.ThrowsAsync<PermisoRequerido>(() => DevolverAsync(venta, 1, _cajera));
        var autorizacion = await AutorizarAsync(AccionControlada.Devolucion, _encargado, "2222", 30000);
        var segunda = await DevolverAsync(venta, 1, _cajera, autorizacion.Id);

        Assert.Equal((15000L, _encargado.Id), (segunda.ReembolsoEfectivoCentavos, segunda.AutorizoId));
        await using var db = _base.Contexto();
        // La bitácora dice cuánto salió con cada una, no lo que suman.
        var renglones = await db.Bitacora.Where(b => b.Accion == AccionControlada.Devolucion && b.Resultado != ResultadoBitacora.Negado)
            .Select(b => b.MontoCentavos).ToListAsync();
        Assert.Equal([15000L, 15000L], renglones);
    }

    /// <summary>Una autorización por lo de esta devolución sola ya no alcanza: se autoriza lo que suman.</summary>
    [Fact]
    public async Task La_autorizacion_de_la_segunda_devolucion_es_por_lo_que_suman()
    {
        var venta = await VenderAsync(2, new CobroSolicitado(FormaPago.Efectivo, 30000));
        await DevolverAsync(venta, 1, _cajera);
        var corta = await AutorizarAsync(AccionControlada.Devolucion, _encargado, "2222", 15000);

        await Assert.ThrowsAsync<AutorizacionYaNoSirve>(() => DevolverAsync(venta, 1, _cajera, corta.Id));
    }

    // ── A9-51b y D4: lo pagado por transferencia ────────────────────────────────

    /// <summary>Una transferencia que se rechazó nunca entró: lo devuelto de ese ticket no sale de la caja.</summary>
    [Fact]
    public async Task Lo_pagado_con_una_transferencia_rechazada_no_sale_de_la_caja()
    {
        var venta = await VenderAsync(1, new CobroSolicitado(FormaPago.Transferencia, 15000, "REF-1"));
        await RevisarTransferenciaAsync(venta, llego: false);

        var devolucion = await DevolverAsync(venta, 1, _cajera);

        Assert.Equal((0L, 0L), (devolucion.ReembolsoEfectivoCentavos, devolucion.RedondeoCentavos));
        Assert.Equal(100000, await EsperadoAsync());
        await using var db = _base.Contexto();
        var leida = await db.Ventas.Include(v => v.Lineas).Include(v => v.Cobros).SingleAsync(v => v.Id == venta.Id);
        Assert.Equal(new ReembolsoPorMedio(0, 15000), CalculoDevolucion.PorSuMedio(leida, devolucion, [devolucion]));
    }

    /// <summary>Lo que sí llegó por transferencia se regresa por transferencia (D4), no del cajón.</summary>
    [Fact]
    public async Task Lo_que_llego_por_transferencia_se_regresa_por_transferencia()
    {
        var venta = await VenderAsync(1, new CobroSolicitado(FormaPago.Transferencia, 15000, "REF-2"));
        await RevisarTransferenciaAsync(venta, llego: true);

        var devolucion = await DevolverAsync(venta, 1, _cajera);

        Assert.Equal((0L, 0L), (devolucion.ReembolsoEfectivoCentavos, devolucion.RedondeoCentavos));
        Assert.Equal(100000, await EsperadoAsync());
        await using var db = _base.Contexto();
        var leida = await db.Ventas.Include(v => v.Lineas).Include(v => v.Cobros).SingleAsync(v => v.Id == venta.Id);
        Assert.Equal(new ReembolsoPorMedio(15000, 0), CalculoDevolucion.PorSuMedio(leida, devolucion, [devolucion]));
    }

    /// <summary>
    /// Con la transferencia por verificar, devolver pide la autorización de quien verifica transferencias, aunque lo devuelto quepa en el
    /// tope del cajero. Quien autoriza devoluciones pero no verifica transferencias no alcanza.
    /// </summary>
    [Fact]
    public async Task Con_la_transferencia_por_verificar_lo_autoriza_quien_verifica_transferencias()
    {
        var venta = await VenderAsync(1, new CobroSolicitado(FormaPago.Transferencia, 15000, "REF-3"));

        await Assert.ThrowsAsync<PermisoRequerido>(() => DevolverAsync(venta, 1, _cajera));
        var deQuienNoVerifica = await AutorizarAsync(AccionControlada.Devolucion, _otraEncargada, "4444", 15000);
        await Assert.ThrowsAsync<PermisoRequerido>(() => DevolverAsync(venta, 1, _cajera, deQuienNoVerifica.Id));
        var autorizacion = await AutorizarAsync(AccionControlada.Devolucion, _encargado, "2222", 15000);
        var devolucion = await DevolverAsync(venta, 1, _cajera, autorizacion.Id);

        Assert.Equal((0L, _encargado.Id), (devolucion.ReembolsoEfectivoCentavos, devolucion.AutorizoId));
        Assert.Equal(100000, await EsperadoAsync());
        await using var db = _base.Contexto();
        var renglon = await db.Bitacora.SingleAsync(b => b.Accion == AccionControlada.Devolucion && b.Resultado != ResultadoBitacora.Negado);
        Assert.Equal((ResultadoBitacora.Autorizado, _encargado.Id), (renglon.Resultado, renglon.AutorizoId));
        Assert.Contains("por transferencia", renglon.Detalle);
    }

    /// <summary>Quien verifica transferencias devuelve una por verificar sin pedirle a nadie más.</summary>
    [Fact]
    public async Task Quien_verifica_transferencias_devuelve_la_por_verificar_sin_otra_autorizacion()
    {
        var venta = await VenderAsync(1, new CobroSolicitado(FormaPago.Transferencia, 15000, "REF-4"));

        var devolucion = await DevolverAsync(venta, 1, _encargado);

        Assert.Equal((0L, (Guid?)null), (devolucion.ReembolsoEfectivoCentavos, devolucion.AutorizoId));
    }

    /// <summary>
    /// Pagado mitad en efectivo y mitad por transferencia: como lo fiado, lo de la transferencia se devuelve primero. Lo último sale en
    /// efectivo, y en total sale del cajón lo que entró en efectivo.
    /// </summary>
    [Fact]
    public async Task Pagado_en_parte_por_transferencia_lo_de_la_transferencia_se_devuelve_primero()
    {
        var venta = await VenderAsync(2, new CobroSolicitado(FormaPago.Efectivo, 15000), new CobroSolicitado(FormaPago.Transferencia, 15000, "REF-5"));
        await RevisarTransferenciaAsync(venta, llego: true);

        var primera = await DevolverAsync(venta, 1, _cajera);
        var autorizacion = await AutorizarAsync(AccionControlada.Devolucion, _encargado, "2222", 30000);
        var segunda = await DevolverAsync(venta, 1, _cajera, autorizacion.Id);

        Assert.Equal((0L, 15000L), (primera.ReembolsoEfectivoCentavos, segunda.ReembolsoEfectivoCentavos));
        Assert.Equal(100000, await EsperadoAsync());
        await using var db = _base.Contexto();
        var leida = await db.Ventas.Include(v => v.Lineas).Include(v => v.Cobros).SingleAsync(v => v.Id == venta.Id);
        Assert.Equal(new ReembolsoPorMedio(15000, 0), CalculoDevolucion.PorSuMedio(leida, primera, [primera, segunda]));
        Assert.Equal(new ReembolsoPorMedio(0, 0), CalculoDevolucion.PorSuMedio(leida, segunda, [primera, segunda]));
    }

    /// <summary>
    /// Al cancelar, lo de una transferencia rechazada no se regresa por su medio: nunca llegó. Lo que sí entró en efectivo, sí sale.
    /// </summary>
    [Fact]
    public async Task Cancelar_no_regresa_una_transferencia_rechazada()
    {
        var venta = await VenderAsync(2, new CobroSolicitado(FormaPago.Efectivo, 15000), new CobroSolicitado(FormaPago.Transferencia, 15000, "REF-6"));
        await RevisarTransferenciaAsync(venta, llego: false);

        await using var db = _base.Contexto();
        var cancelacion = await new RegistroDevoluciones(db).CancelarAsync(venta.Id, _encargado.Id, _caja.Id, "Se equivocó", null);

        Assert.Equal(15000, cancelacion.ReembolsoEfectivoCentavos);
        var leida = await db.Ventas.Include(v => v.Lineas).Include(v => v.Cobros).SingleAsync(v => v.Id == venta.Id);
        Assert.Equal(new ReembolsoPorMedio(0, 15000), CalculoDevolucion.PorSuMedio(leida, cancelacion, [cancelacion]));
    }

    /// <summary>Cancelar un ticket con la transferencia por verificar también lo autoriza quien verifica transferencias.</summary>
    [Fact]
    public async Task Cancelar_con_la_transferencia_por_verificar_lo_autoriza_quien_las_verifica()
    {
        var venta = await VenderAsync(1, new CobroSolicitado(FormaPago.Transferencia, 15000, "REF-7"));
        var deQuienNoVerifica = await AutorizarAsync(AccionControlada.CancelarTicket, _otraEncargada, "4444", 15000);

        await using var db = _base.Contexto();
        await Assert.ThrowsAsync<PermisoRequerido>(() => new RegistroDevoluciones(db).CancelarAsync(venta.Id, _otraEncargada.Id, _caja.Id, "Se equivocó", null));
        await Assert.ThrowsAsync<PermisoRequerido>(() => new RegistroDevoluciones(db).CancelarAsync(venta.Id, _cajera.Id, _caja.Id, "Se equivocó", deQuienNoVerifica.Id));
        var cancelacion = await new RegistroDevoluciones(db).CancelarAsync(venta.Id, _encargado.Id, _caja.Id, "Se equivocó", null);

        Assert.True(cancelacion.EsCancelacion);
    }

    // ── A13-03: una transferencia se revisa una vez ────────────────────────────

    /// <summary>
    /// Dos cajas con la misma transferencia en su lista: una oprime «Llegó» y la otra, que la leyó antes, «Rechazar». La segunda ya no
    /// pasa: queda lo primero, y la bitácora dice una sola cosa.
    /// </summary>
    [Fact]
    public async Task Una_transferencia_no_se_verifica_y_se_rechaza_a_la_vez()
    {
        var venta = await VenderAsync(1, new CobroSolicitado(FormaPago.Transferencia, 15000, "REF-8"));
        var cobroId = venta.Cobros.Single().Id;
        await using var otraCaja = _base.Contexto();
        Assert.Equal(Verificacion.PorVerificar, (await otraCaja.Cobros.FindAsync(cobroId))!.Verificacion);

        await RevisarTransferenciaAsync(venta, llego: true);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => new RegistroCaja(otraCaja).VerificarTransferenciaAsync(cobroId, _dueno.Id, llego: false));

        Assert.Contains("ya se revisó", error.Message);
        await using var db = _base.Contexto();
        Assert.Equal(Verificacion.Verificada, (await db.Cobros.SingleAsync(c => c.Id == cobroId)).Verificacion);
        Assert.Equal(1, await db.Bitacora.CountAsync(b => b.Accion == AccionControlada.VerificarTransferencia && b.Resultado == ResultadoBitacora.Hecho));
    }

    // ── A3-51, la parte de los abonos ──────────────────────────────────────────

    /// <summary>
    /// Un abono sin conexión sube a la vez que el corte Z de su turno: si el corte ya se guardó cuando el abono entra, el abono queda
    /// «fuera de corte», aunque al empezar el turno todavía se viera abierto.
    /// </summary>
    [Fact]
    public async Task Un_abono_sin_conexion_que_llega_con_el_corte_Z_queda_fuera_de_corte()
    {
        await using (var db = _base.Contexto())
            await new RegistroCredito(db).AjustarAsync(_cliente.Id,
                new SolicitudAjusteCredito(Ids.Nuevo(), _dueno.Id, _catalogo.Matriz.Id, 20000, "Saldo inicial de la libreta"));
        await using var bandeja = _base.Contexto();
        Assert.True((await bandeja.Turnos.FindAsync(_turno.Id))!.Abierto);

        await using (var db = _base.Contexto())
            await new RegistroCaja(db).CorteZAsync(_turno.Id, _dueno.Id, 100000);
        var ahora = _base.Reloj.Ahora.UtcDateTime;
        var abono = await new RegistroCredito(bandeja).AbonoDeContingenciaAsync(new AbonoContingenciaDto(Ids.Nuevo(), _caja.Id, _turno.Id, _cajera.Id,
            _cliente.Id, FormaPago.Efectivo, 5000, 0, 5000, 0, null, ahora.AddMinutes(-5), 20000));

        Assert.NotNull(abono.FueraDeCorteUtc);
    }

    /// <summary>
    /// Devolver el saldo a favor en efectivo a la vez que el corte Z del turno: si el corte ya se guardó, ese efectivo ya no sale de un turno
    /// cerrado (no lo vería ningún corte). Como el abono en línea.
    /// </summary>
    [Fact]
    public async Task El_saldo_a_favor_no_sale_de_un_turno_que_se_corto_mientras_tanto()
    {
        await using (var db = _base.Contexto())
            await new RegistroCredito(db).AjustarAsync(_cliente.Id,
                new SolicitudAjusteCredito(Ids.Nuevo(), _dueno.Id, _catalogo.Matriz.Id, -5000, "Pagó de más en la libreta"));
        await using var caja = _base.Contexto();
        Assert.True((await caja.Turnos.FindAsync(_turno.Id))!.Abierto);

        await using (var db = _base.Contexto())
            await new RegistroCaja(db).CorteZAsync(_turno.Id, _dueno.Id, 100000);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => new RegistroCredito(caja).DevolverSaldoAsync(_cliente.Id,
            new SolicitudDevolverSaldo(Ids.Nuevo(), _caja.Id, _turno.Id, _dueno.Id, null, -5000)));

        Assert.Contains("ya está cerrado", error.Message);
        await using var lectura = _base.Contexto();
        Assert.False(await lectura.Abonos.AnyAsync(a => a.Tipo == TipoAbono.SaldoDevuelto));
    }

    // ── A13-05: el corte del turno ─────────────────────────────────────────────

    /// <summary>
    /// Lo rechazado no cuenta en el corte del turno, como en el del día: ni la transferencia de una venta ni la de un abono (el cliente
    /// volvió a deberlo).
    /// </summary>
    [Fact]
    public async Task El_corte_del_turno_no_cuenta_las_transferencias_rechazadas()
    {
        await using (var db = _base.Contexto())
            await new RegistroCredito(db).AjustarAsync(_cliente.Id,
                new SolicitudAjusteCredito(Ids.Nuevo(), _dueno.Id, _catalogo.Matriz.Id, 20000, "Saldo inicial de la libreta"));
        var venta = await VenderAsync(1, new CobroSolicitado(FormaPago.Transferencia, 15000, "REF-9"));
        await RevisarTransferenciaAsync(venta, llego: false);
        Abono abono;
        await using (var db = _base.Contexto())
        {
            abono = await new RegistroCredito(db).AbonarAsync(new SolicitudAbono(Ids.Nuevo(), _caja.Id, _turno.Id, _cajera.Id, _cliente.Id,
                FormaPago.Transferencia, 5000, 0, "REF-10", 20000));
            await new RegistroCredito(db).VerificarAbonoAsync(abono.Id, _encargado.Id, llego: false);
        }

        await using var lectura = _base.Contexto();
        var corte = await new RegistroCaja(lectura).ResumenAsync(_turno.Id);

        Assert.Equal((0L, 0L), (corte.TransferenciaCentavos, corte.AbonosTransferenciaCentavos));
    }

    /// <summary>Lo fiado del turno baja con lo que se devolvió a la cuenta del cliente, no solo al cancelar.</summary>
    [Fact]
    public async Task Lo_fiado_del_turno_baja_con_lo_devuelto_a_la_cuenta()
    {
        var venta = await VenderAsync(1, new CobroSolicitado(FormaPago.Credito, 15000));
        await DevolverAsync(venta, 1, _cajera);

        await using var db = _base.Contexto();
        var corte = await new RegistroCaja(db).ResumenAsync(_turno.Id);

        Assert.Equal(0, corte.CreditoCentavos);
    }

    // ── Reportes, «Por forma de pago»: lo devuelto de una transferencia ─────────

    private async Task<List<(FormaPago, long)>> FormasDePagoAsync()
    {
        await using var db = _base.Contexto();
        return (await new ReportesDeVentas(db).ArmarAsync(_caja.Id, _dueno.Id, PeriodoReporte.Hoy)).FormasDePago.Select(f => (f.Forma, f.Centavos)).ToList();
    }

    /// <summary>
    /// Lo que una devolución tomó de lo pagado por transferencia (D4) se resta de «Transferencia», no de «Efectivo»: llegue o se
    /// rechace, el ticket devuelto completo no deja una línea de efectivo negativa.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Por_forma_de_pago_lo_devuelto_de_una_transferencia_se_resta_de_la_transferencia(bool llego)
    {
        var venta = await VenderAsync(1, new CobroSolicitado(FormaPago.Transferencia, 15000, "REF-11"));
        await RevisarTransferenciaAsync(venta, llego);

        await DevolverAsync(venta, 1, _cajera);

        Assert.Empty(await FormasDePagoAsync());
    }

    /// <summary>
    /// Mitad en efectivo y mitad por transferencia: lo devuelto va primero de la transferencia, y así se resta en el reporte. Las
    /// líneas siguen sumando la venta neta.
    /// </summary>
    [Fact]
    public async Task Por_forma_de_pago_mitad_y_mitad_resta_primero_la_transferencia()
    {
        var venta = await VenderAsync(2, new CobroSolicitado(FormaPago.Efectivo, 15000), new CobroSolicitado(FormaPago.Transferencia, 15000, "REF-12"));
        await RevisarTransferenciaAsync(venta, llego: true);

        await DevolverAsync(venta, 1, _cajera);
        Assert.Equal([(FormaPago.Efectivo, 15000L)], await FormasDePagoAsync());

        await DevolverAsync(venta, 1, _dueno);
        Assert.Empty(await FormasDePagoAsync());
    }

    /// <summary>
    /// Una devolución guardada antes de D4 (la transferencia salía en efectivo) se sigue restando del efectivo: el reporte de esos
    /// días da lo mismo que antes.
    /// </summary>
    [Fact]
    public async Task Por_forma_de_pago_una_devolucion_de_antes_de_D4_da_lo_mismo_que_antes()
    {
        var venta = await VenderAsync(1, new CobroSolicitado(FormaPago.Transferencia, 15000, "REF-13"));
        await RevisarTransferenciaAsync(venta, llego: true);
        var devolucion = await DevolverAsync(venta, 1, _cajera);
        await using (var db = _base.Contexto())
            // Como se guardaba antes de D4: lo devuelto salía todo en efectivo. Las devoluciones solo se agregan; aquí se escribe directo.
            await db.Database.ExecuteSqlRawAsync(
                """UPDATE "Devoluciones" SET "ReembolsoEfectivoCentavos" = "TotalCentavos" WHERE "Id" = {0}""", devolucion.Id);

        Assert.Equal([(FormaPago.Efectivo, -15000L), (FormaPago.Transferencia, 15000L)], await FormasDePagoAsync());
    }

    // ── A9-55: quién devolvió, en el reporte por cajero ────────────────────────

    /// <summary>
    /// El encargado devuelve una pieza de un ticket de la cajera: el reporte se lo sigue restando a lo vendido de ella y además dice que
    /// él devolvió. Antes él ni aparecía.
    /// </summary>
    [Fact]
    public async Task El_reporte_por_cajero_dice_quien_devolvio()
    {
        var venta = await VenderAsync(2, new CobroSolicitado(FormaPago.Efectivo, 30000));
        await DevolverAsync(venta, 1, _encargado);

        await using var db = _base.Contexto();
        var reporte = await new ReportesDeVentas(db).ArmarAsync(_caja.Id, _dueno.Id, PeriodoReporte.Hoy);

        Assert.Equal(15000, reporte.Cajeros.Single(c => c.Id == _cajera.Id).VentaCentavos);
        var encargado = Assert.Single(reporte.Cajeros, c => c.Id == _encargado.Id);
        Assert.Equal((0, 0L, 15000L), (encargado.Tickets, encargado.VentaCentavos, encargado.DevolvioCentavos));
        Assert.Equal(0, reporte.Cajeros.Single(c => c.Id == _cajera.Id).DevolvioCentavos);
    }
}

/// <summary>
/// Una venta de antes del 2026-12-05, que se cobró al peso, pagada en parte por transferencia (auditoría 2, ola 2, 2C): al devolverla,
/// en una vez o en partes, lo de la transferencia va primero, del cajón sale en total lo que entró en efectivo y el redondeo de las
/// devoluciones anula el de la venta.
/// </summary>
public class DevolucionesAlPesoConTransferenciaTests
{
    private static readonly DateTime Ahora = new(2026, 11, 20, 18, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData(new[] { 5 })]
    [InlineData(new[] { 2, 3 })]
    [InlineData(new[] { 4, 1 })]
    [InlineData(new[] { 1, 1, 1, 1, 1 })]
    public void Lo_de_la_transferencia_va_primero_y_del_cajon_sale_lo_que_entro_en_efectivo(int[] partes)
    {
        // 5 piezas de $24.69 ($123.45): $43.00 por transferencia y $80.45 en efectivo, que se cobraron como $80 (redondeo −$0.45).
        var venta = new Venta { TurnoId = Ids.Nuevo(), Serie = "A" };
        var linea = venta.AgregarArticuloComun("Mercancía", 2469, Cantidad.Piezas(5));
        venta.Pagar(1, [new CobroSolicitado(FormaPago.Transferencia, 4300, "REF-14"), new CobroSolicitado(FormaPago.Efectivo, 8000)], Ahora,
            alPesoDeAntes: true);
        Assert.Equal(-45, venta.RedondeoCentavos);

        var hechas = new List<Devolucion>();
        foreach (var piezas in partes)
        {
            var d = CalculoDevolucion.Armar(venta, [new LineaPorDevolver(linea.Id, Cantidad.Piezas(piezas))], Ids.Nuevo(), Ids.Nuevo(), Ids.Nuevo(),
                "No le sirvió", Ahora, hechas);
            CalculoDevolucion.Aplicar(venta, d);
            hechas.Add(d);
        }

        Assert.All(hechas, d => Assert.True(d.ReembolsoEfectivoCentavos >= 0 && CalculoDevolucion.DeLaTransferencia(venta, d) >= 0));
        // Primero la transferencia: hasta cada devolución, lo tomado de ella es lo devuelto, hasta que se acaba.
        for (var i = 0; i < hechas.Count; i++)
            Assert.Equal(Math.Min(4300, hechas.Take(i + 1).Sum(d => d.TotalCentavos)), hechas.Take(i + 1).Sum(d => CalculoDevolucion.DeLaTransferencia(venta, d)));
        Assert.Equal(4300, hechas.Sum(d => CalculoDevolucion.PorSuMedio(venta, d, hechas).PorSuMedioCentavos));
        Assert.Equal(8000, hechas.Sum(d => d.ReembolsoEfectivoCentavos));
        Assert.Equal(venta.RedondeoCentavos, hechas.Sum(d => d.RedondeoCentavos));
    }
}
