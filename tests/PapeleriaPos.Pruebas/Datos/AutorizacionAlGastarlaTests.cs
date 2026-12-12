using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Datos;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Control;
using PapeleriaPos.Nucleo.Inventario;
using PapeleriaPos.Nucleo.Turnos;
using PapeleriaPos.Nucleo.Usuarios;
using PapeleriaPos.Nucleo.Ventas;

namespace PapeleriaPos.Pruebas.Datos;

/// <summary>
/// Lo que se revisa al gastar una autorización (auditoría 2): que quien la dio pueda por lo que de verdad se hace, aunque se haya pedido
/// sin monto (A9-04), y que la gaste quien la pidió, en su caja (A9-10).
/// </summary>
public sealed class AutorizacionAlGastarlaTests : IAsyncLifetime
{
    private BaseEnMemoria _base = null!;
    private readonly CatalogoMinimo _catalogo = new();
    private readonly Usuario _cajera = new() { Nombre = "Ana", NombreUsuario = "ana" };
    private readonly Usuario _otraCajera = new() { Nombre = "Beto", NombreUsuario = "beto" };
    private readonly Usuario _encargado = new() { Nombre = "Luis", NombreUsuario = "luis", Rol = Rol.Encargado };
    private readonly Usuario _dueno = new() { Nombre = "Mario", NombreUsuario = "mario", Rol = Rol.Dueno };
    private readonly Caja _caja = new() { Nombre = "Caja 1", Serie = "A" };
    private readonly Caja _otraCaja = new() { Nombre = "Caja 2", Serie = "B" };

    private Guid Matriz => _catalogo.Matriz.Id;

    public async Task InitializeAsync()
    {
        _base = await BaseEnMemoria.CrearAsync();
        (_caja.SucursalId, _otraCaja.SucursalId) = (Matriz, Matriz);
        _cajera.EstablecerPin("1111");
        _otraCajera.EstablecerPin("4444");
        _encargado.EstablecerPin("2222");
        _dueno.EstablecerPin("3333");
        await using var db = _base.Contexto();
        _catalogo.Agregar(db);
        db.AddRange(_caja, _otraCaja, _cajera, _otraCajera, _encargado, _dueno);
        await db.SaveChangesAsync();
        await MigracionPermisos.AplicarAsync(db);
        // El encargado, con «Merma: Puede hasta $10»; la cajera, como de fábrica, hasta $200.
        (await db.PermisosUsuario.SingleAsync(p => p.UsuarioId == _encargado.Id && p.Accion == AccionControlada.Merma)).Poner(
            new Permiso(AccionControlada.Merma, NivelPermiso.Permitido, 1000));
        await db.SaveChangesAsync();
        // 30 piezas a $10.00.
        await new RegistroInventario(db).RegistrarAsync(Kardex.Entrada(Matriz, _catalogo.Azul, TipoMovimiento.InventarioInicial, Cantidad.Piezas(30),
            30_000, _base.Reloj.GetUtcNow().UtcDateTime));
    }

    public async Task DisposeAsync() => await _base.DisposeAsync();

    /// <summary>Una merma de 25 piezas: $250.00 a su costo, más que el límite de la cajera ($200) y mucho más que el del encargado ($10).</summary>
    private SolicitudMerma Merma(Guid? autorizacion = null) =>
        new(_cajera.Id, Matriz, _catalogo.Azul.Id, Cantidad.Piezas(25).Milesimas, CausaMerma.Danado, null, autorizacion);

    [Fact]
    public async Task Quien_autoriza_sin_monto_tiene_que_poder_por_lo_que_cuesta()
    {
        Guid delEncargado, delDueno;
        await using (var db = _base.Contexto())
        {
            // La pantalla de mermas pide la autorización sin el costo, que la cajera no ve.
            var control = new ServicioControl(db);
            delEncargado = (await control.AutorizarAsync(AccionControlada.Merma, Matriz, null, _cajera.Id, "luis", "2222", null, "Merma de 25 «Azul»")).Id;
            delDueno = (await control.AutorizarAsync(AccionControlada.Merma, Matriz, null, _cajera.Id, "mario", "3333", null, "Merma de 25 «Azul»")).Id;
        }

        PermisoRequerido sinAutorizacion;
        AutorizacionYaNoSirve conLaDelEncargado;
        await using (var db = _base.Contexto())
            sinAutorizacion = await Assert.ThrowsAsync<PermisoRequerido>(() => new RegistroAjustes(db).MermaAsync(Merma()));
        await using (var db = _base.Contexto())
            conLaDelEncargado = await Assert.ThrowsAsync<AutorizacionYaNoSirve>(() => new RegistroAjustes(db).MermaAsync(Merma(delEncargado)));
        await using (var db = _base.Contexto())
        {
            // Nada se guardó, y la del encargado sigue sin gastar.
            Assert.Equal(0, await db.AjustesInventario.CountAsync());
            Assert.Equal(30_000, (await db.Existencias.SingleAsync()).Cantidad.Milesimas);
            Assert.Null((await db.Autorizaciones.SingleAsync(a => a.Id == delEncargado)).UsadaUtc);
        }
        AjusteInventarioDto conLaDelDueno;
        await using (var db = _base.Contexto())
            conLaDelDueno = await new RegistroAjustes(db).MermaAsync(Merma(delDueno));

        Assert.Equal(NivelPermiso.RequiereAutorizacion, sinAutorizacion.Nivel);
        Assert.Equal("Esto lo autoriza Mario.", sinAutorizacion.Message);
        Assert.Equal("Luis no puede autorizar esto por ese monto. Esto lo autoriza Mario.", conLaDelEncargado.Message);
        Assert.Equal(Autorizacion.CodigoYaNoSirve(AccionControlada.Merma), conLaDelEncargado.Codigo);
        Assert.Equal(("Mario", -25m), (conLaDelDueno.Autorizo, conLaDelDueno.Cantidad));
        await using var datos = _base.Contexto();
        var renglon = await datos.Bitacora.SingleAsync(b => b.Accion == AccionControlada.Merma);
        Assert.Equal((ResultadoBitacora.Autorizado, _dueno.Id, 25_000L), (renglon.Resultado, renglon.AutorizoId!.Value, renglon.MontoCentavos!.Value));
    }

    [Fact]
    public async Task Con_monto_el_limite_ya_contaba_y_dentro_de_el_sigue_valiendo()
    {
        await using var db = _base.Contexto();
        var control = new ServicioControl(db);
        // Aquí la cajera solo puede hasta $2: una merma de $5 la autoriza el encargado (hasta $10).
        (await db.PermisosUsuario.SingleAsync(p => p.UsuarioId == _cajera.Id && p.Accion == AccionControlada.Merma)).Poner(
            new Permiso(AccionControlada.Merma, NivelPermiso.Permitido, 200));
        await db.SaveChangesAsync();

        // Con el monto, el encargado no la puede dar por $250 (como antes); por $5, sí, y se gasta.
        var porMas = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            control.AutorizarAsync(AccionControlada.Merma, Matriz, null, _cajera.Id, "luis", "2222", 25_000, "Merma"));
        var porPoco = await control.AutorizarAsync(AccionControlada.Merma, Matriz, null, _cajera.Id, "luis", "2222", 500, "Merma");
        await control.RequerirAsync(_cajera.Id, Matriz, null, AccionControlada.Merma, 500, "Merma de media pieza", porPoco.Id);
        await db.SaveChangesAsync();

        Assert.Equal("Luis no puede autorizar esto.", porMas.Message);
        Assert.NotNull((await db.Autorizaciones.SingleAsync(a => a.Id == porPoco.Id)).UsadaUtc);
    }

    [Fact]
    public async Task Al_que_le_bajan_el_limite_ya_no_le_vale_la_que_dio()
    {
        Guid autorizacion;
        await using (var db = _base.Contexto())
            autorizacion = (await new ServicioControl(db).AutorizarAsync(AccionControlada.CancelarTicket, Matriz, _caja.Id, _cajera.Id, "luis", "2222", 3000,
                "Cancelar A-000001")).Id;
        await using (var db = _base.Contexto())
        {
            (await db.PermisosUsuario.SingleAsync(p => p.UsuarioId == _encargado.Id && p.Accion == AccionControlada.CancelarTicket)).Poner(
                new Permiso(AccionControlada.CancelarTicket, NivelPermiso.NoPermitido));
            await db.SaveChangesAsync();
        }

        await using var otra = _base.Contexto();
        var error = await Assert.ThrowsAsync<AutorizacionYaNoSirve>(() =>
            new ServicioControl(otra).RequerirAsync(_cajera.Id, Matriz, _caja.Id, AccionControlada.CancelarTicket, 3000, "Cancelar A-000001", autorizacion));

        Assert.StartsWith("Luis no puede autorizar esto por ese monto.", error.Message);
    }

    [Fact]
    public async Task La_autorizacion_la_gasta_quien_la_pidio_y_en_su_caja()
    {
        Guid autorizacion;
        await using (var db = _base.Contexto())
            autorizacion = (await new ServicioControl(db).AutorizarAsync(AccionControlada.CancelarTicket, Matriz, _caja.Id, _cajera.Id, "luis", "2222", 3000,
                "Cancelar A-000001")).Id;

        async Task<Exception?> GastarAsync(Guid quien, Guid caja)
        {
            await using var db = _base.Contexto();
            var control = new ServicioControl(db);
            var error = await Record.ExceptionAsync(() =>
                control.RequerirAsync(quien, Matriz, caja, AccionControlada.CancelarTicket, 3000, "Cancelar A-000001", autorizacion));
            if (error is null)
                await db.SaveChangesAsync();
            return error;
        }

        var deOtraPersona = await GastarAsync(_otraCajera.Id, _caja.Id);
        var deOtraCaja = await GastarAsync(_cajera.Id, _otraCaja.Id);
        var suya = await GastarAsync(_cajera.Id, _caja.Id);

        Assert.Equal("La autorización la pidió otra persona: pídela de nuevo.", Assert.IsType<AutorizacionYaNoSirve>(deOtraPersona).Message);
        Assert.Equal("La autorización es de otra caja: pídela de nuevo.", Assert.IsType<AutorizacionYaNoSirve>(deOtraCaja).Message);
        Assert.Null(suya);
        await using var datos = _base.Contexto();
        var renglon = await datos.Bitacora.SingleAsync(b => b.Accion == AccionControlada.CancelarTicket && b.Resultado == ResultadoBitacora.Autorizado);
        Assert.Equal((_cajera.Id, _encargado.Id), (renglon.UsuarioId, renglon.AutorizoId));
    }

    private async Task<Venta> VentaPorTransferenciaAsync(string referencia, long precioCentavos = 15_000)
    {
        await using var db = _base.Contexto();
        var precio = new Precio { VarianteId = _catalogo.Azul.Id, CantidadMinima = Cantidad.Piezas(1), PrecioCentavos = precioCentavos };
        db.Precios.Add(precio);
        await db.SaveChangesAsync();
        var turno = await new RegistroCaja(db).AbrirTurnoAsync(_caja.Id, _cajera.Id, 100_000);
        var venta = new Venta { SucursalId = _caja.SucursalId, CajaId = _caja.Id, TurnoId = turno.Id, CajeroId = _cajera.Id, Serie = "A" };
        venta.AgregarProducto(new ProductoEnVenta(_catalogo.Azul.Id, "Pluma azul", Impuesto.Iva16, UnidadBase.Pieza, true),
            _catalogo.Pieza, Cantidad.Piezas(1), [precio]);
        return await new RegistroCaja(db).CobrarAsync(venta, [new CobroSolicitado(FormaPago.Transferencia, precioCentavos, referencia)]);
    }

    [Fact]
    public async Task Devolucion_con_transferencia_por_verificar_revisa_el_limite_real_si_llego_sin_monto()
    {
        var venta = await VentaPorTransferenciaAsync("REF-SIN-MONTO");
        await using (var db = _base.Contexto())
        {
            (await db.PermisosUsuario.SingleAsync(p => p.UsuarioId == _encargado.Id && p.Accion == AccionControlada.Devolucion)).Poner(
                new Permiso(AccionControlada.Devolucion, NivelPermiso.Permitido, 10_000));
            await db.SaveChangesAsync();
        }
        Guid delEncargado, delDueno;
        await using (var db = _base.Contexto())
        {
            var control = new ServicioControl(db);
            delEncargado = (await control.AutorizarAsync(AccionControlada.Devolucion, Matriz, _caja.Id, _cajera.Id, "luis", "2222", null, "Devolver A-000001")).Id;
            delDueno = (await control.AutorizarAsync(AccionControlada.Devolucion, Matriz, _caja.Id, _cajera.Id, "mario", "3333", null, "Devolver A-000001")).Id;
        }

        AutorizacionYaNoSirve conLaDelEncargado;
        await using (var db = _base.Contexto())
            conLaDelEncargado = await Assert.ThrowsAsync<AutorizacionYaNoSirve>(() => new RegistroDevoluciones(db).DevolverAsync(
                venta.Id, [new LineaPorDevolver(venta.Lineas.Single().Id, Cantidad.Piezas(1))], _cajera.Id, _caja.Id, "No sirvió", delEncargado));
        await using (var db = _base.Contexto())
        {
            Assert.Equal(0, await db.Devoluciones.CountAsync());
            Assert.Null((await db.Autorizaciones.SingleAsync(a => a.Id == delEncargado)).UsadaUtc);
        }

        Devolucion conLaDelDueno;
        await using (var db = _base.Contexto())
            conLaDelDueno = await new RegistroDevoluciones(db).DevolverAsync(
                venta.Id, [new LineaPorDevolver(venta.Lineas.Single().Id, Cantidad.Piezas(1))], _cajera.Id, _caja.Id, "No sirvió", delDueno);

        Assert.StartsWith("Luis no puede autorizar esto por ese monto.", conLaDelEncargado.Message);
        Assert.Equal(_dueno.Id, conLaDelDueno.AutorizoId);
    }

    [Fact]
    public async Task Devolucion_con_transferencia_por_verificar_rechaza_si_bajan_el_limite_de_quien_autorizo()
    {
        var venta = await VentaPorTransferenciaAsync("REF-LIMITE-BAJO");
        await using (var db = _base.Contexto())
            await new RegistroCaja(db).AbrirTurnoAsync(_otraCaja.Id, _otraCajera.Id, 0);
        Guid autorizacion;
        await using (var db = _base.Contexto())
            autorizacion = (await new ServicioControl(db).AutorizarAsync(AccionControlada.Devolucion, Matriz, _caja.Id, _cajera.Id, "luis", "2222", 15_000,
                "Devolver A-000001")).Id;
        await using (var db = _base.Contexto())
        {
            (await db.PermisosUsuario.SingleAsync(p => p.UsuarioId == _encargado.Id && p.Accion == AccionControlada.Devolucion)).Poner(
                new Permiso(AccionControlada.Devolucion, NivelPermiso.Permitido, 10_000));
            await db.SaveChangesAsync();
        }

        AutorizacionYaNoSirve deOtraPersona, deOtraCaja, porLimite;
        await using (var db = _base.Contexto())
            deOtraPersona = await Assert.ThrowsAsync<AutorizacionYaNoSirve>(() => new RegistroDevoluciones(db).DevolverAsync(
                venta.Id, [new LineaPorDevolver(venta.Lineas.Single().Id, Cantidad.Piezas(1))], _otraCajera.Id, _caja.Id, "No sirvió", autorizacion));
        await using (var db = _base.Contexto())
            deOtraCaja = await Assert.ThrowsAsync<AutorizacionYaNoSirve>(() => new RegistroDevoluciones(db).DevolverAsync(
                venta.Id, [new LineaPorDevolver(venta.Lineas.Single().Id, Cantidad.Piezas(1))], _cajera.Id, _otraCaja.Id, "No sirvió", autorizacion));
        await using (var db = _base.Contexto())
            porLimite = await Assert.ThrowsAsync<AutorizacionYaNoSirve>(() => new RegistroDevoluciones(db).DevolverAsync(
                venta.Id, [new LineaPorDevolver(venta.Lineas.Single().Id, Cantidad.Piezas(1))], _cajera.Id, _caja.Id, "No sirvió", autorizacion));

        Assert.Equal("La autorización la pidió otra persona: pídela de nuevo.", deOtraPersona.Message);
        Assert.Equal("La autorización es de otra caja: pídela de nuevo.", deOtraCaja.Message);
        Assert.StartsWith("Luis no puede autorizar esto por ese monto.", porLimite.Message);
        await using var datos = _base.Contexto();
        Assert.Equal(0, await datos.Devoluciones.CountAsync());
        Assert.Null((await datos.Autorizaciones.SingleAsync(a => a.Id == autorizacion)).UsadaUtc);
    }
}
