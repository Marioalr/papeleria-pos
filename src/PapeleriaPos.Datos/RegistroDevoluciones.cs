using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Impresiones;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Control;
using PapeleriaPos.Nucleo.Inventario;
using PapeleriaPos.Nucleo.Turnos;
using PapeleriaPos.Nucleo.Ventas;

namespace PapeleriaPos.Datos;

/// <summary>
/// Cancelaciones y devoluciones: pasan por las reglas, sacan el reembolso de la caja (cuenta en el corte) y regresan
/// la mercancía al inventario al mismo costo con que salió, o la registran como merma si llegó dañada.
/// </summary>
public sealed class RegistroDevoluciones(PosDbContext db)
{
    private DateTime Ahora => db.Reloj.GetUtcNow().UtcDateTime;

    /// <summary>
    /// Si la devolución cancela o devuelve completa una línea de impresiones, esos trabajos vuelven a estar por cobrar y su papel regresa
    /// al inventario (2026-11-16): al cobrarlos otra vez, sale de nuevo. Al cancelar (o en una venta sin servicios en su línea), todo lo
    /// que salió con la venta, como siempre; si no, solo el de los liberados. La de aquí y la que se hizo en eleventa (revisión del PR #310,
    /// 2026-12-02: la de eleventa liberaba los trabajos y su papel no regresaba, y al cobrarlos otra vez salía dos veces). Antes de
    /// <see cref="CalculoDevolucion.Aplicar"/>; quien llama guarda.
    /// </summary>
    public static async Task LiberarImpresionesAsync(PosDbContext db, RegistroInventario inventario, Venta venta, Devolucion devolucion, DateTime ahora,
        CancellationToken ct)
    {
        if (CalculoDevolucion.ImpresionesQueLibera(venta, devolucion) is not { Alguna: true } libera)
            return;
        var liberados = await ImpresionesDelPos.EnLaVenta(db).LiberarAsync(venta.Id, libera.Impresiones, libera.Copias, libera.Servicios, libera.ConSuLinea, ct);
        if (devolucion.EsCancelacion || (libera.Impresiones && libera.ConSuLinea.Count == 0))
            await PapelDeImpresiones.RegresarAsync(db, inventario, venta, devolucion.Id, ahora, ct);
        else if (libera.Impresiones || libera.Servicios.Count > 0)
            await PapelDeImpresiones.RegresarAsync(db, inventario, venta, devolucion.Id, ahora, ct,
                [.. liberados.Where(t => t.Tipo != TipoTrabajoImpresion.Copia)]);
    }

    /// <summary>
    /// Busca un ticket por el folio que trae impreso (<see cref="Folios.Leer"/>): con letra («A-000123», también «a123»), el de esa serie;
    /// sin letra («4812» o «004812»), el que registró la caja principal sin letra (2026-11-22) o, en el piloto, el de eleventa. Si no es
    /// ninguno, el de la serie de <paramref name="cajaId"/> (la de antes, o lo que cobró sin conexión); sin caja, el más reciente de la
    /// sucursal. «-004812» es solo el sin letra: lo manda la ventana cuando ya se eligió entre ese y el de eleventa.
    /// </summary>
    public async Task<Venta?> PorFolioAsync(Guid sucursalId, string folio, CancellationToken ct = default, Guid? cajaId = null)
    {
        if (Folios.Leer(folio) is not { } leido)
            return null;
        var numero = leido.Numero;
        var ventas = db.Ventas.Include(v => v.Lineas).Include(v => v.Cobros).Where(v => v.SucursalId == sucursalId);
        if (leido.Serie is { } serie)
            return await ventas.SingleOrDefaultAsync(v => v.Serie == serie && v.Folio == numero, ct)
                // El ticket salió con ese folio de la caja, pero la venta ya estaba con otro (auditoría 2, A3-50): su nota lo dice.
                ?? await ventas.Where(RegistroCaja.ConFolioImpreso(serie, numero)).OrderByDescending(v => v.PagadaUtc).FirstOrDefaultAsync(ct);

        // En el piloto, el ticket impreso lleva el folio de eleventa (solo número) si eleventa contestó a tiempo; si no, el de
        // la caja, ahora sin letra. Si eleventa repitió el folio en otra caja, o es a la vez de eleventa y sin letra de aquí, la caja
        // enseña los dos antes de llegar aquí (el puente, FoliosRepetidos); aquí, el más reciente de eleventa y luego el sin letra.
        if (await db.EnviosAEleventa.AnyAsync(ct))
        {
            var ventaId = await db.EnviosAEleventa.Where(e => e.Tipo == TipoEnvioEleventa.Venta && e.FolioEleventa == numero)
                .OrderByDescending(e => e.CreadoUtc).Select(e => e.VentaId).FirstOrDefaultAsync(ct);
            return ventaId is not null
                ? await ventas.SingleOrDefaultAsync(v => v.Id == ventaId, ct)
                : await ventas.SingleOrDefaultAsync(v => v.Serie == Folios.SinLetra && v.Folio == numero, ct);
        }
        if (await ventas.SingleOrDefaultAsync(v => v.Serie == Folios.SinLetra && v.Folio == numero, ct) is { } sinLetra)
            return sinLetra;
        if (cajaId is { } caja && await db.Cajas.Where(c => c.Id == caja).Select(c => c.Serie).FirstOrDefaultAsync(ct) is { Length: > 0 } deLaCaja)
            return await ventas.SingleOrDefaultAsync(v => v.Serie == deLaCaja && v.Folio == numero, ct);
        return await ventas.Where(v => v.Folio == numero).OrderByDescending(v => v.PagadaUtc).FirstOrDefaultAsync(ct);
    }

    /// <summary>
    /// La que ya quedó con ese Id (lo pone la ventana al abrir el ticket): si se perdió la respuesta y se repite, es esta, antes de
    /// revisar nada más, y no se registra otra.
    /// </summary>
    public async Task<Devolucion?> YaHechaAsync(Guid? id, Guid ventaId, CancellationToken ct = default) =>
        id is null ? null : await db.Devoluciones.Include(d => d.Lineas).SingleOrDefaultAsync(d => d.Id == id && d.VentaId == ventaId, ct);

    /// <summary>
    /// La que ya quedó con ese Id, si es lo que se pide ahora (<paramref name="lineas"/>; vacío, cancelar). Si se perdió la respuesta y
    /// se cambió lo escrito sin volver a buscar el ticket, su comprobante diría que se hizo otra cosa: el error dice lo que quedó.
    /// </summary>
    public async Task<Devolucion?> YaHechaAsync(Guid? id, Guid ventaId, IReadOnlyList<LineaPorDevolver>? lineas, CancellationToken ct = default)
    {
        if (await YaHechaAsync(id, ventaId, ct) is not { } hecha)
            return null;
        var esLaMisma = lineas is null
            ? hecha.EsCancelacion
            : !hecha.EsCancelacion && lineas.GroupBy(l => l.VentaLineaId).Select(g => (g.Key, g.Sum(l => l.Cantidad.Milesimas), g.All(l => l.RegresaAlInventario))).ToHashSet()
                .SetEquals(hecha.Lineas.Select(l => (l.VentaLineaId, l.Cantidad.Milesimas, l.RegresaAlInventario)));
        return esLaMisma ? hecha : throw YaQuedoOtra(hecha.EsCancelacion, hecha.TotalCentavos, hecha.ReembolsoEfectivoCentavos);
    }

    public static SolicitudDistinta YaQuedoOtra(bool esCancelacion, long totalCentavos, long efectivoCentavos) => new(
        $"Ya quedó registrada {(esCancelacion ? "la cancelación" : "una devolución")} de este ticket por {AlertasTelegram.Dinero(totalCentavos)}"
        + (efectivoCentavos > 0 ? $": entrega {AlertasTelegram.Dinero(efectivoCentavos)} en efectivo" : "") + ". Vuelve a buscarlo para ver lo que quedó.");

    public async Task<Devolucion> CancelarAsync(
        Guid ventaId, Guid usuarioId, Guid cajaId, string motivo, Guid? autorizacionId, Guid? id = null, CancellationToken ct = default)
    {
        var venta = await VentaAsync(ventaId, ct);
        var turno = await TurnoAbiertoAsync(cajaId, ct);
        var devolucion = ConId(CalculoDevolucion.ArmarCancelacion(venta, turno.Id, usuarioId, motivo, Ahora), id);
        return await GuardarAsync(venta, devolucion, AccionControlada.CancelarTicket, $"Canceló el ticket {venta.FolioTexto}", autorizacionId, ct);
    }

    public async Task<Devolucion> DevolverAsync(
        Guid ventaId, IReadOnlyList<LineaPorDevolver> lineas, Guid usuarioId, Guid cajaId, string motivo, Guid? autorizacionId, Guid? id = null, CancellationToken ct = default)
    {
        var venta = await VentaAsync(ventaId, ct);
        var turno = await TurnoAbiertoAsync(cajaId, ct);
        var anteriores = await db.Devoluciones.Include(d => d.Lineas).Where(d => d.VentaId == venta.Id).ToListAsync(ct);
        var (grupos, cambiaron) = await PromocionesPorGruposAsync(db, venta, ct);
        var devolucion = ConId(CalculoDevolucion.Armar(venta, lineas, cajaId, turno.Id, usuarioId, motivo, Ahora, anteriores, grupos), id);
        var detalle = $"Devolución del ticket {venta.FolioTexto}";
        // Una promoción que se cambió después del cobro ya no dice cuánto valía lo que se queda: esa línea va en proporción, como antes.
        if (cambiaron.Where(l => devolucion.Lineas.Any(d => d.VentaLineaId == l.Id)).Select(l => l.Promocion).Distinct().ToList() is { Count: > 0 } nombres)
            detalle += $" (en proporción: {string.Join(", ", nombres.Select(n => $"«{n}»"))} cambió después del cobro)";
        return await GuardarAsync(venta, devolucion, AccionControlada.Devolucion, detalle, autorizacionId, ct);
    }

    /// <summary>
    /// De cada línea de la venta cobrada con un 3×2 o un segundo a mitad, esa promoción como la necesita una devolución parcial (D13,
    /// auditoría 2, A13-02): solo si la de hoy da el ahorro que guardó la línea (<see cref="PromocionPorGrupos.De"/>). En
    /// <c>Cambiaron</c>, las líneas cuya promoción es de grupos pero ya no da ese ahorro (se cambió después): van en proporción.
    /// </summary>
    public static async Task<(Dictionary<Guid, PromocionPorGrupos> Grupos, List<VentaLinea> Cambiaron)> PromocionesPorGruposAsync(
        PosDbContext db, Venta venta, CancellationToken ct = default)
    {
        var (grupos, cambiaron) = (new Dictionary<Guid, PromocionPorGrupos>(), new List<VentaLinea>());
        var ids = venta.Lineas.Where(l => l.AhorroPromocionCentavos > 0).Select(l => l.PromocionId).OfType<Guid>().Distinct().ToList();
        if (ids.Count == 0)
            return (grupos, cambiaron);
        var promociones = await db.Promociones.AsNoTracking().Where(p => ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct);
        foreach (var linea in venta.Lineas)
        {
            if (linea.PromocionId is not { } promocionId || !promociones.TryGetValue(promocionId, out var promocion)
                || promocion.Tipo is not (TipoPromocion.LlevaNPagaM or TipoPromocion.SegundoAMitad) || linea.AhorroPromocionCentavos <= 0)
                continue;
            if (PromocionPorGrupos.De(linea, promocion.Tipo, promocion.Lleva, promocion.Paga) is { } deLaLinea)
                grupos[linea.Id] = deLaLinea;
            else
                cambiaron.Add(linea);
        }
        return (grupos, cambiaron);
    }

    private static Devolucion ConId(Devolucion devolucion, Guid? id)
    {
        if (id is { } suyo)
        {
            devolucion.Id = suyo;
            foreach (var linea in devolucion.Lineas)
                linea.DevolucionId = suyo;
        }
        return devolucion;
    }

    private async Task<Devolucion> GuardarAsync(Venta venta, Devolucion devolucion, AccionControlada accion, string detalle, Guid? autorizacionId, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        try
        {
            // Otra petición con el mismo Id pudo guardarla mientras esta esperaba su turno.
            if (await YaHechaAsync(devolucion.Id, venta.Id, ct) is { } yaEsta)
                return yaEsta;

            // El turno se buscó antes del candado: si le hicieron el corte a la vez, este reembolso ya no entra a él.
            if (!await db.Turnos.AsNoTracking().AnyAsync(t => t.Id == devolucion.TurnoId && t.CerradoUtc == null, ct))
                throw new InvalidOperationException("El turno ya está cerrado: cambia de usuario (Ctrl+U) para abrir otro.");

            // Lo devuelto se calculó con el ticket leído antes: si otra caja lo canceló o devolvió algo mientras tanto, no
            // se reembolsa (ni se baja de la cuenta del cliente) dos veces.
            var actual = await db.Ventas.AsNoTracking().Include(v => v.Lineas).SingleAsync(v => v.Id == venta.Id, ct);
            if (actual.Estado != venta.Estado || actual.Lineas.Any(l => l.CantidadDevuelta != venta.Lineas.Single(x => x.Id == l.Id).CantidadDevuelta))
                throw new InvalidOperationException("El ticket cambió mientras tanto (se canceló o se devolvió algo en otra caja): vuelve a buscarlo.");

            var control = new ServicioControl(db);
            // El tope del permiso es por ticket (auditoría 2, A9-51): cuenta lo que ya se devolvió de él. La bitácora guarda lo de esta.
            var anteriores = await db.Devoluciones.AsNoTracking().Where(d => d.VentaId == venta.Id).ToListAsync(ct);
            var monto = anteriores.Sum(d => d.TotalCentavos) + devolucion.TotalCentavos;
            detalle += Desglose(venta, devolucion, anteriores, monto);
            // Lo de una transferencia que sigue por verificar se regresa con la autorización de quien las verifica (D4, 2026-12-03).
            if (CalculoDevolucion.RegresaUnaPorVerificar(venta, devolucion, anteriores)
                && !await control.PuedeAsync(devolucion.UsuarioId, AccionControlada.VerificarTransferencia, ct))
                await ConQuienVerificaAsync(control, venta, devolucion, accion, monto, detalle, autorizacionId, ct);
            else
                await control.RequerirAsync(devolucion.UsuarioId, venta.SucursalId, devolucion.CajaId, accion, monto, detalle,
                    autorizacionId, devolucion.Motivo, venta.Id, ct, montoBitacora: devolucion.TotalCentavos);
            devolucion.AutorizoId = autorizacionId is { } id ? (await db.Autorizaciones.FindAsync([id], ct))?.AutorizadorId : null;

            var inventario = new RegistroInventario(db);
            foreach (var d in devolucion.Lineas)
            {
                var linea = venta.Lineas.Single(l => l.Id == d.VentaLineaId);
                if (!linea.LlevaInventario || linea.VarianteId is not { } varianteId)
                    continue;
                // Si después se juntó con otro, regresa al que quedó: la existencia del inactivo ya no se vende.
                var variante = await RegistroInventario.EnLaQueQuedoAsync(db, varianteId, ct) ?? throw new InvalidOperationException($"«{linea.Descripcion}» ya no está en el catálogo.");
                var cantidadBase = new Cantidad(Redondeo.Dividir((Int128)linea.CantidadBase.Milesimas * d.Cantidad.Milesimas, linea.Cantidad.Milesimas));
                if (!variante.AdmiteCantidad(cantidadBase))
                    throw new ArgumentException($"De «{linea.Descripcion}» se devuelven piezas enteras.");
                // Un ticket de antes puede traer un costo negativo (el promedio de una existencia con su valor en negativo): entra sin valor.
                // La de un servicio registrado regresa su producto sin lo que costaban sus hojas (2026-12-02): el papel regresa con sus trabajos.
                await inventario.AgregarAsync(Kardex.Entrada(venta.SucursalId, variante, TipoMovimiento.Devolucion, cantidadBase,
                    Math.Max(0, CalculoDevolucion.CostoParaElInventario(linea, d)), Ahora,
                    documentoTipo: nameof(Devolucion), documentoId: devolucion.Id), ct);
                if (!d.RegresaAlInventario)
                {
                    var existencia = await inventario.ExistenciaAsync(venta.SucursalId, variante.Id, ct);
                    await inventario.AgregarAsync(Kardex.Salida(venta.SucursalId, variante, TipoMovimiento.Merma, cantidadBase, existencia, 0, Ahora,
                        $"Devuelto dañado ({venta.FolioTexto})", nameof(Devolucion), devolucion.Id), ct);
                }
            }

            // Si se cancela o se devuelve la línea "Impresiones" (siempre completa), esos trabajos vuelven a estar por cobrar; los de
            // Control Print dejan de contar como cobrados aquí y, si allá siguen por cobrar, vuelven a salir en F2.
            // Las copias del panel van en su propia línea (2026-10-29): devolver una completa solo libera lo suyo.
            // Los servicios registrados van en su propia línea (2026-12-02): devolverla libera solo sus trabajos, y «Impresiones», solo los suyos.
            await LiberarImpresionesAsync(db, inventario, venta, devolucion, Ahora, ct);

            CalculoDevolucion.Aplicar(venta, devolucion);
            db.Devoluciones.Add(devolucion);
            // El piloto en la caja 2: si la venta va a eleventa, su cancelación o devolución también, después de ella, a nombre de
            // quien la hizo.
            if (await db.EnviosAEleventa.AnyAsync(e => e.Tipo == TipoEnvioEleventa.Venta && e.VentaId == venta.Id, ct))
                db.EnviosAEleventa.Add(new EnvioAEleventa
                {
                    Tipo = devolucion.EsCancelacion ? TipoEnvioEleventa.Cancelacion : TipoEnvioEleventa.Devolucion,
                    VentaId = venta.Id, DevolucionId = devolucion.Id, CreadoUtc = Ahora,
                    CajeroEleventa = await CajeroDeEleventa.DeAsync(db, devolucion.UsuarioId, ct),
                });
            // De una venta fiada, lo devuelto baja primero la cuenta del cliente.
            await new RegistroCredito(db).RevertirAsync(venta, devolucion, ct);
            if (devolucion.ReembolsoEfectivoCentavos > 0)
                db.AperturasCajon.Add(new AperturaCajon
                {
                    CajaId = devolucion.CajaId, TurnoId = devolucion.TurnoId, UsuarioId = devolucion.UsuarioId, Motivo = MotivoApertura.SinVenta,
                    Nota = $"{(devolucion.EsCancelacion ? "Cancelación" : "Devolución")} {venta.FolioTexto}", FechaUtc = Ahora,
                });
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return devolucion;
        }
        catch
        {
            db.ChangeTracker.Clear();
            throw;
        }
    }

    /// <summary>
    /// Lo que la bitácora dice además de qué ticket: lo que suman las devoluciones del ticket si ya tenía alguna (con eso se revisó el
    /// permiso), y lo que no sale de la caja por cómo se pagó (D4).
    /// </summary>
    private static string Desglose(Venta venta, Devolucion devolucion, IReadOnlyList<Devolucion> anteriores, long monto)
    {
        var partes = new List<string>();
        if (anteriores.Count > 0)
            partes.Add($"con lo ya devuelto del ticket, {AlertasTelegram.Dinero(monto)}");
        var porSuMedio = CalculoDevolucion.PorSuMedio(venta, devolucion, anteriores);
        if (!devolucion.EsCancelacion && porSuMedio.PorSuMedioCentavos > 0)
            partes.Add($"se regresan {AlertasTelegram.Dinero(porSuMedio.PorSuMedioCentavos)} por transferencia");
        if (porSuMedio.NoLlegoCentavos > 0)
            partes.Add($"la transferencia se rechazó: no se regresan {AlertasTelegram.Dinero(porSuMedio.NoLlegoCentavos)}");
        return partes.Count == 0 ? "" : $" ({string.Join("; ", partes)})";
    }

    /// <summary>
    /// Se regresa por transferencia algo de una que sigue por verificar y quien lo hace no verifica transferencias (D4, 2026-12-03): la
    /// autorización tiene que ser de quien sí las verifica, aunque lo devuelto quepa en su tope. Antes de gastarla vuelve a revisar que
    /// sea de quien la pidió, de su caja, vigente y que quien autorizó siga pudiendo por el monto real (auditoría 2, A9-04 y A9-10).
    /// </summary>
    private async Task ConQuienVerificaAsync(ServicioControl control, Venta venta, Devolucion devolucion, AccionControlada accion, long monto, string detalle,
        Guid? autorizacionId, CancellationToken ct)
    {
        if ((await control.EvaluarAsync(devolucion.UsuarioId, venta.SucursalId, accion, monto, ct)).Nivel == NivelPermiso.NoPermitido)
            throw new PermisoRequerido(accion, NivelPermiso.NoPermitido, Permisos.SinPermiso(accion));
        var verifican = (await control.QuienesPuedenAsync(venta.SucursalId, AccionControlada.VerificarTransferencia, ct)).ToList();
        var porque = $"La transferencia de este ticket sigue por verificar: lo autoriza quien verifica transferencias ({Permisos.Nombres(verifican)}).";
        if (autorizacionId is not { } id || await db.Autorizaciones.FindAsync([id], ct) is not { } autorizacion)
            throw new PermisoRequerido(accion, NivelPermiso.RequiereAutorizacion, porque);
        if (!await control.PuedeAsync(autorizacion.AutorizadorId, AccionControlada.VerificarTransferencia, ct))
        {
            var quien = (await db.Usuarios.FindAsync([autorizacion.AutorizadorId], ct))?.Nombre ?? "Quien autorizó";
            throw new PermisoRequerido(accion, NivelPermiso.RequiereAutorizacion, $"{quien} no verifica transferencias. {porque}");
        }
        autorizacion.Revisar(accion, venta.SucursalId, monto, Ahora, devolucion.UsuarioId, devolucion.CajaId);
        await control.QuienAutorizoPuedeAsync(autorizacion, devolucion.UsuarioId, venta.SucursalId, accion, monto, ct);
        autorizacion.Usar(accion, venta.SucursalId, monto, Ahora, devolucion.UsuarioId, devolucion.CajaId);
        control.Registrar(venta.SucursalId, devolucion.CajaId, devolucion.UsuarioId, accion, $"{detalle}. Motivo: {devolucion.Motivo}",
            devolucion.TotalCentavos, venta.Id, autorizacion.AutorizadorId, ResultadoBitacora.Autorizado);
    }

    private async Task<Venta> VentaAsync(Guid ventaId, CancellationToken ct) =>
        await db.Ventas.Include(v => v.Lineas).Include(v => v.Cobros).SingleOrDefaultAsync(v => v.Id == ventaId, ct)
            ?? throw new InvalidOperationException("La venta no existe.");

    private async Task<Turno> TurnoAbiertoAsync(Guid cajaId, CancellationToken ct) =>
        await new RegistroCaja(db).TurnoAbiertoAsync(cajaId, ct) ?? throw new InvalidOperationException("Abre un turno en esta caja para reembolsar.");
}
