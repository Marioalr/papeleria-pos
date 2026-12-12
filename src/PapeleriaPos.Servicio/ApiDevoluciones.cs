using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PapeleriaPos.Datos;
using PapeleriaPos.Eleventa;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Control;
using PapeleriaPos.Nucleo.Ventas;

namespace PapeleriaPos.Servicio;

/// <summary>Cancelar y devolver con el folio del ticket y verificar transferencias. La bitácora se consulta en ApiControl.</summary>
public static class ApiDevoluciones
{
    public static void MapearApiDevoluciones(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api").ConErrores().SoloSuCaja();

        // En el piloto con eleventa dice también si el ticket no se devuelve aquí, para que la ventana no lo ofrezca (el de otro
        // turno de eleventa se devuelve allá), y solo ofrece cancelar el del mismo día (CorteEnElPiloto: el turno de esta caja
        // no se cierra aquí). Lo que se le haya devuelto en eleventa entra antes (DevolucionesConEleventa). Con turno propio
        // (2026-11-28) el turno se cierra aquí: se cancela en el mismo turno, como siempre, y lo de las devoluciones sigue igual.
        api.MapGet("/sucursales/{sucursalId:guid}/ventas/folio/{folio}", async (Guid sucursalId, string folio, Guid? cajaId, PosDbContext db, OpcionesEleventa eleventa,
            EnvioVentasEleventa envios) =>
        {
            var venta = await new RegistroDevoluciones(db).PorFolioAsync(sucursalId, folio, cajaId: cajaId);
            if (venta is null)
                return Results.NotFound(new ErrorDto($"No existe el ticket «{folio}»."));
            string? deOtroTurno = null;
            if (eleventa.DevolucionesDeIdaYVuelta)
            {
                // Lo que se le devolvió en eleventa entra antes, y la venta se vuelve a leer: pudo cambiar.
                deOtroTurno = await RevisarEnEleventaAsync(db, venta.Id, eleventa, envios, cajaId, soloRevisar: true);
                venta = await new RegistroDevoluciones(db).PorFolioAsync(sucursalId, folio, cajaId: cajaId) ?? venta;
            }
            var ahora = db.Reloj.GetUtcNow().UtcDateTime;
            var seCancela = await db.Turnos.AnyAsync(t => t.Id == venta.TurnoId && t.CerradoUtc == null)
                && (!eleventa.CorteEnEleventa || CorteEnElPiloto.SeCancela(venta.PagadaUtc!.Value, ahora));
            var dias = Devolucion.DiasParaDevolver - (int)(ahora - venta.PagadaUtc!.Value).TotalDays;
            var cliente = venta.ClienteId is { } clienteId ? (await db.ClientesRegistrados.FindAsync(clienteId))?.Nombre : null;
            var noSeDevuelve = eleventa.SoloEfectivo
                ? await SoloEfectivoEnElPiloto.PorQueNoSeDevuelveAsync(db, venta.Id) ?? await DevolucionesConEleventa.PorQueNoSeDevuelveAsync(db, venta.Id)
                : null;
            // Cancelada o vencida, la ventana ya lo dice.
            if (noSeDevuelve is null && venta.Estado == EstadoVenta.Pagada && dias > 0)
                noSeDevuelve = deOtroTurno;
            // Lo ya devuelto (el tope es por ticket, A9-51) y cómo se regresa lo pagado por transferencia (D4, 2026-12-03).
            var devuelto = await db.Devoluciones.Where(d => d.VentaId == venta.Id).SumAsync(d => (long?)d.TotalCentavos) ?? 0;
            // Lo de un 3×2 o un segundo a mitad (D13, A13-02): la ventana calcula igual que el servicio lo que se regresa.
            var (grupos, _) = await RegistroDevoluciones.PromocionesPorGruposAsync(db, venta);
            var anteriores = !venta.Lineas.Any(l => l.TienePromocion) ? new List<Devolucion>()
                : await db.Devoluciones.AsNoTracking().Include(d => d.Lineas).Where(d => d.VentaId == venta.Id).ToListAsync();
            var transferencias = venta.Cobros.Where(c => c.Forma == FormaPago.Transferencia).ToList();
            var noLlego = transferencias.Where(c => c.Verificacion == Verificacion.Rechazada).Sum(c => c.MontoCentavos);
            var verifican = transferencias.Any(c => c.Verificacion == Verificacion.PorVerificar)
                ? (await new ServicioControl(db).QuienesPuedenAsync(sucursalId, AccionControlada.VerificarTransferencia)).Select(q => q.Usuario).ToList()
                : null;
            return Results.Ok(new VentaParaDevolverDto(venta.Id, venta.FolioTexto!, HoraMexico.ALocal(venta.PagadaUtc.Value), venta.Estado, venta.TotalCentavos,
                venta.Lineas.Select(l => new LineaDevolucionDto(l.Id, l.Descripcion, l.Cantidad.Milesimas, l.CantidadDevuelta.Milesimas, l.ImporteCentavos, l.LlevaInventario,
                    EsImpresiones: l.EsDeImpresiones, Promocion: grupos.GetValueOrDefault(l.Id),
                    YaDevueltoCentavos: l.TienePromocion ? CalculoDevolucion.YaDevuelto(anteriores, l.Id) : null)).ToList(),
                seCancela && venta.Estado == EstadoVenta.Pagada, Math.Max(0, dias), venta.CreditoCentavos, cliente, noSeDevuelve,
                devuelto, transferencias.Sum(c => c.MontoCentavos) - noLlego, noLlego, verifican));
        });

        // Si la venta pasó a eleventa, la cancelación o devolución ya está en la bandeja: que vaya ya. En el piloto con
        // eleventa, lo devuelto sale solo en efectivo (SoloEfectivoEnElPiloto) y solo se cancela lo del mismo día
        // (CorteEnElPiloto).
        api.MapPost("/ventas/{ventaId:guid}/cancelacion", async (Guid ventaId, SolicitudCancelacion s, PosDbContext db, IOptions<OpcionesTicket> opciones,
            EnvioVentasEleventa eleventa, OpcionesEleventa opcionesEleventa) =>
        {
            // Se perdió la respuesta y se repite: la que ya quedó, sin volver a revisar nada.
            if (await new RegistroDevoluciones(db).YaHechaAsync(s.Id, ventaId, lineas: null) is { } yaHecha)
                return await ComprobanteAsync(db, yaHecha, opciones.Value);
            if (opcionesEleventa.SoloEfectivo)
                await SoloEfectivoEnElPiloto.RevisarDevolucionAsync(db, ventaId);
            if (opcionesEleventa.CorteEnEleventa)
                await CorteEnElPiloto.RevisarCancelacionAsync(db, ventaId);
            await RevisarEnEleventaAsync(db, ventaId, opcionesEleventa, eleventa, s.CajaId);
            var devolucion = await new RegistroDevoluciones(db).CancelarAsync(ventaId, s.UsuarioId, s.CajaId, s.Motivo, s.AutorizacionId, s.Id);
            eleventa.Despertar();
            return await ComprobanteAsync(db, devolucion, opciones.Value);
        });

        api.MapPost("/ventas/{ventaId:guid}/devoluciones", async (Guid ventaId, SolicitudDevolucion s, PosDbContext db, IOptions<OpcionesTicket> opciones,
            EnvioVentasEleventa eleventa, OpcionesEleventa opcionesEleventa) =>
        {
            var lineas = s.Lineas.Select(l => new LineaPorDevolver(l.LineaId, new Cantidad(l.CantidadMilesimas), l.RegresaAlInventario)).ToList();
            if (await new RegistroDevoluciones(db).YaHechaAsync(s.Id, ventaId, lineas) is { } yaHecha)
                return await ComprobanteAsync(db, yaHecha, opciones.Value);
            if (opcionesEleventa.SoloEfectivo)
                await SoloEfectivoEnElPiloto.RevisarDevolucionAsync(db, ventaId);
            await RevisarEnEleventaAsync(db, ventaId, opcionesEleventa, eleventa, s.CajaId);
            var devolucion = await new RegistroDevoluciones(db).DevolverAsync(ventaId, lineas, s.UsuarioId, s.CajaId, s.Motivo, s.AutorizacionId, s.Id);
            eleventa.Despertar();
            return await ComprobanteAsync(db, devolucion, opciones.Value);
        });

        // Las por verificar, todas y primero las más viejas: nunca desaparecen de la lista (auditoría 2, A13-01). Las ya revisadas, las de los
        // últimos 30 días.
        api.MapGet("/sucursales/{sucursalId:guid}/transferencias", async (Guid sucursalId, PosDbContext db) =>
        {
            var desde = db.Reloj.GetUtcNow().UtcDateTime.AddDays(-TransferenciasPorVerificar.DiasEnLaLista);
            var transferencias = await (from c in db.Cobros
                                        join v in db.Ventas on c.VentaId equals v.Id
                                        join u in db.Usuarios on v.CajeroId equals u.Id
                                        where v.SucursalId == sucursalId && v.Estado == EstadoVenta.Pagada && c.Forma == FormaPago.Transferencia
                                            && (v.PagadaUtc >= desde || c.Verificacion == Verificacion.PorVerificar)
                                        select new { Cobro = c, Venta = v, Cajero = u.Nombre }).ToListAsync();
            // También las de los abonos de clientes (fase 3): se verifican igual, por su propia ruta.
            var abonos = await (from a in db.Abonos
                                join c in db.ClientesRegistrados on a.ClienteId equals c.Id
                                join u in db.Usuarios on a.UsuarioId equals u.Id
                                where a.SucursalId == sucursalId && a.Forma == FormaPago.Transferencia && a.CanceladoUtc == null
                                    && (a.FechaUtc >= desde || a.Verificacion == Verificacion.PorVerificar)
                                select new { Abono = a, Cliente = c.Nombre, Cajero = u.Nombre }).ToListAsync();
            return transferencias
                .Select(t => (Fecha: t.Venta.PagadaUtc!.Value, Dto: new TransferenciaDto(t.Cobro.Id, t.Venta.FolioTexto!, HoraMexico.ALocal(t.Venta.PagadaUtc!.Value),
                    t.Cobro.MontoCentavos, t.Cobro.Referencia, t.Cajero, t.Cobro.Verificacion)))
                .Concat(abonos.Select(a => (Fecha: a.Abono.FechaUtc, Dto: new TransferenciaDto(a.Abono.Id, a.Abono.Folio, HoraMexico.ALocal(a.Abono.FechaUtc),
                    a.Abono.MontoCentavos, a.Abono.Referencia, a.Cajero, a.Abono.Verificacion, EsAbono: true, Cliente: a.Cliente))))
                .OrderBy(t => t.Dto.Verificacion != Verificacion.PorVerificar)
                .ThenBy(t => t.Dto.Verificacion == Verificacion.PorVerificar ? t.Fecha.Ticks : -t.Fecha.Ticks)
                .Select(t => t.Dto)
                .ToList();
        });

        api.MapPost("/cobros/{cobroId:guid}/verificacion", async (Guid cobroId, SolicitudVerificacion s, PosDbContext db) =>
        {
            var cobro = await new RegistroCaja(db).VerificarTransferenciaAsync(cobroId, s.UsuarioId, s.Llego);
            return new { cobro.Id, cobro.Verificacion };
        });
    }

    /// <summary>
    /// El piloto (DevolucionesConEleventa): antes de devolver o cancelar aquí un ticket de la caja 2 que ya está en eleventa,
    /// lo que se le haya devuelto allá entra antes, con el candado de la bandeja y sin esperarla mucho; si eleventa no
    /// contesta, se deja pasar (decisión del dueño, 2026-10-11) y un choque queda por revisar. Si allá ya se le devolvió
    /// algo, lo que queda se devuelve en eleventa; y el de otro turno de eleventa (su turno aquí ya se cerró con el corte de
    /// eleventa), también.
    /// </summary>
    /// <param name="soloRevisar">Al buscar el ticket: la ventana lo enseña con el porqué (<c>NoSeDevuelveEnElPiloto</c>).</param>
    /// <returns>Si es de otro turno de eleventa, por qué (<see cref="DevolucionesConEleventa.DeOtroTurno"/>).</returns>
    /// <param name="cajaDelPos">La caja que devuelve: «el turno de ahora» es el que eleventa tiene abierto para SU caja de allá.</param>
    private static async Task<string?> RevisarEnEleventaAsync(PosDbContext db, Guid ventaId, OpcionesEleventa opciones, EnvioVentasEleventa envios,
        Guid? cajaDelPos, bool soloRevisar = false)
    {
        // También con turno propio (OpcionesEleventa.DevolucionesDeIdaYVuelta): el turno de ahora es el que el puente abrió en su caja de allá.
        if (!opciones.DevolucionesDeIdaYVuelta || await opciones.ParaEscribirAsync(db, cajaDelPos) is not { } destino)
            return null;
        // Con turno propio eleventa no está abierto en esta caja: lo que no se devuelve aquí se devuelve en la caja donde esté abierto.
        string Dicho(string porque) => opciones.ConTurnoPropio ? porque.Replace(DevolucionesConEleventa.AbiertoEnEstaCaja, DevolucionesConEleventa.AbiertoEnOtraCaja) : porque;
        // De otra caja del POS, con otra caja de eleventa: no hace falta preguntarle a eleventa.
        var cajaDeLaVenta = await db.Ventas.AsNoTracking().Where(v => v.Id == ventaId).Select(v => (Guid?)v.CajaId).FirstOrDefaultAsync();
        if (cajaDelPos is not null && cajaDeLaVenta != cajaDelPos
            && (await opciones.ParaEscribirAsync(db, cajaDeLaVenta))?.Caja.CajaId != destino.Caja.CajaId)
            return soloRevisar ? Dicho(DevolucionesConEleventa.DeOtraCaja) : throw new InvalidOperationException(Dicho(DevolucionesConEleventa.DeOtraCaja));
        // Con el puente detenido (eleventa se restauró) sus números ya no dicen qué es de quién: se deja pasar.
        DevolucionesConEleventa.VistaEnVivo? vista = null;
        using (var candado = await RestauracionDeEleventa.DetencionAsync(db) is null ? await envios.IntentarCandadoAsync(DevolucionesConEleventa.EsperaEnVivo) : null)
        {
            if (candado is not null)
                vista = await DevolucionesConEleventa.RevisarEnVivoAsync(db, destino.Servidor, ventaId, db.Reloj.GetUtcNow().UtcDateTime, destino.Caja.CajaId);
        }
        // De otro turno de eleventa: lo dice eleventa en vivo; sin él, el turno de la venta aquí (cuarta revisión).
        var deOtroTurno = vista is { } vistaEnVivo
            ? vistaEnVivo.DelTurno ? null : DevolucionesConEleventa.DeOtroTurno
            : await DevolucionesConEleventa.DeOtroTurnoAsync(db, ventaId);
        if (!soloRevisar && (await DevolucionesConEleventa.PorQueNoSeDevuelveAsync(db, ventaId) ?? deOtroTurno) is { } porque)
            throw new InvalidOperationException(Dicho(porque));
        return deOtroTurno is null ? null : Dicho(deOtroTurno);
    }

    private static async Task<ComprobanteDevolucionDto> ComprobanteAsync(PosDbContext db, Devolucion d, OpcionesTicket opciones)
    {
        var venta = await db.Ventas.Include(v => v.Lineas).Include(v => v.Cobros).SingleAsync(v => v.Id == d.VentaId);
        var caja = await db.Cajas.FindAsync(d.CajaId);
        var nombres = await db.Usuarios.Where(u => u.Id == d.UsuarioId || u.Id == d.AutorizoId).ToDictionaryAsync(u => u.Id, u => u.Nombre);
        var encabezado = (await ApiConfiguracion.ConfiguracionAsync(db, d.SucursalId, opciones)).RenglonesEncabezado;
        var lineas = d.Lineas.Select(l =>
        {
            var linea = venta.Lineas.Single(x => x.Id == l.VentaLineaId);
            var cantidad = new VentaLinea { Descripcion = linea.Descripcion, Unidad = linea.Unidad, Cantidad = l.Cantidad };
            return new LineaTicketDto(ArmadoTicket.CantidadTexto(cantidad, esBase: true), linea.Descripcion, linea.PrecioEnElTicketCentavos, l.ImporteCentavos);
        }).ToList();
        // Lo que se regresa por su medio de pago: al cancelar, la tarjeta y la transferencia; al devolver, la transferencia (D4). Lo de una
        // transferencia rechazada no se regresa. Lo fiado baja la cuenta del cliente.
        var cliente = venta.ClienteId is { } clienteId ? (await db.ClientesRegistrados.FindAsync(clienteId))?.Nombre : null;
        var porSuMedio = CalculoDevolucion.PorSuMedio(venta, d, await db.Devoluciones.AsNoTracking().Where(x => x.VentaId == venta.Id).ToListAsync());
        return new ComprobanteDevolucionDto(venta.FolioTexto!, d.EsCancelacion, d.TotalCentavos, d.ReembolsoEfectivoCentavos, d.Motivo,
            HoraMexico.ALocal(d.FechaUtc), caja!.Nombre, nombres[d.UsuarioId], d.AutorizoId is { } a ? nombres.GetValueOrDefault(a) : null, lineas, encabezado,
            d.RedondeoCentavos, porSuMedio.PorSuMedioCentavos,
            d.AlCreditoCentavos, cliente, d.AlCreditoCentavos > 0 ? await new RegistroCredito(db).SaldoDespuesDeAsync(d.Id) : null,
            // Lo que una cancelación deja de contar en el corte (la caja lleva su propia cuenta del turno); la transferencia rechazada ya no
            // contaba (A13-05).
            d.EsCancelacion ? venta.Cobros.Where(c => c.Forma == FormaPago.Tarjeta).Sum(c => c.MontoCentavos) : 0,
            d.EsCancelacion
                ? venta.Cobros.Where(c => c.Forma == FormaPago.Transferencia && c.Verificacion != Verificacion.Rechazada).Sum(c => c.MontoCentavos) : 0,
            porSuMedio.NoLlegoCentavos);
    }
}
