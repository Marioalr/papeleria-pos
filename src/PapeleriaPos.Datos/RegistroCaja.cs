using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Impresiones;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Clientes;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Control;
using PapeleriaPos.Nucleo.Inventario;
using PapeleriaPos.Nucleo.Telegram;
using PapeleriaPos.Nucleo.Turnos;
using PapeleriaPos.Nucleo.Usuarios;
using PapeleriaPos.Nucleo.Historico;
using PapeleriaPos.Nucleo.Ventas;

namespace PapeleriaPos.Datos;

/// <summary>
/// El ticket ya salió (o se canceló o se devolvió algo de él): su impresión es una reimpresión, con su motivo (2026-10-22).
/// </summary>
public sealed class TicketYaSalio(string mensaje) : InvalidOperationException(mensaje);

/// <summary>
/// Lo que pasa en una caja y se guarda: turnos, cobros, entradas y salidas de efectivo y cortes. Cada operación es una
/// sola transacción: o queda todo o no queda nada.
/// </summary>
public sealed class RegistroCaja(PosDbContext db, bool conCajon = false)
{
    private DateTime Ahora => db.Reloj.GetUtcNow().UtcDateTime;

    /// <summary>
    /// El turno abierto de la caja. Si una base ya quedó con dos (antes se podían abrir a la vez), el más viejo: con su corte sale
    /// el otro, y la caja sigue entrando.
    /// </summary>
    public async Task<Turno?> TurnoAbiertoAsync(Guid cajaId, CancellationToken ct = default) =>
        await db.Turnos.Where(t => t.CajaId == cajaId && t.CerradoUtc == null).OrderBy(t => t.AbiertoUtc).FirstOrDefaultAsync(ct);

    /// <summary>
    /// Un turno por cajero, y una caja no puede tener dos turnos abiertos. Con <paramref name="id"/> (lo pone la caja), si la
    /// respuesta se perdió y lo vuelve a pedir, regresa el mismo turno.
    /// </summary>
    public async Task<Turno> AbrirTurnoAsync(Guid cajaId, Guid cajeroId, long fondoCentavos, Guid? id = null, CancellationToken ct = default)
    {
        if (id is { } yaPedido && await db.Turnos.FindAsync([yaPedido], ct) is { } existente)
            return existente;
        if (fondoCentavos < 0)
            throw new ArgumentException("El fondo no puede ser negativo.");
        var caja = await db.Cajas.FindAsync([cajaId], ct) ?? throw new InvalidOperationException("La caja no existe.");

        // Con el candado de escritura desde antes de revisar: dos que abren a la vez no pasan los dos.
        await using var tx = await TransaccionPropiaAsync(ct);
        // Otra petición con el mismo Id pudo guardarlo mientras esta esperaba su turno.
        if (id is { } pedido && await db.Turnos.FirstOrDefaultAsync(t => t.Id == pedido, ct) is { } guardado)
            return guardado;
        if (await TurnoAbiertoAsync(cajaId, ct) is not null)
            throw new InvalidOperationException($"La {caja.Nombre} ya tiene un turno abierto: primero el corte del turno anterior.");

        var turno = new Turno { Id = id ?? Ids.Nuevo(), SucursalId = caja.SucursalId, CajaId = cajaId, CajeroId = cajeroId, FondoCentavos = fondoCentavos, AbiertoUtc = Ahora };
        db.Turnos.Add(turno);
        await db.SaveChangesAsync(ct);
        if (tx is not null)
            await tx.CommitAsync(ct);
        return turno;
    }

    /// <summary>F7 y F8: entrada o salida de efectivo, siempre con motivo.</summary>
    /// <param name="aEleventa">El piloto en la caja 2: esta caja manda a eleventa (ver <see cref="EncolarParaEleventaAsync"/>).</param>
    public async Task<MovimientoCaja> RegistrarMovimientoAsync(
        Guid turnoId, TipoMovimientoCaja tipo, long montoCentavos, string motivo, Guid usuarioId, Guid? id = null, CancellationToken ct = default,
        bool aEleventa = false)
    {
        if (id is { } yaPedido && await db.MovimientosCaja.FindAsync([yaPedido], ct) is { } existente)
            return existente;
        if (montoCentavos <= 0)
            throw new ArgumentException("El monto debe ser mayor a cero.");
        if (string.IsNullOrWhiteSpace(motivo))
            throw new ArgumentException("Toda entrada o salida de efectivo lleva motivo.");
        // Con el candado y el turno como está en la base: si le hacen el corte a la vez, esto no entra a un turno que ya no lo cuenta.
        await using var tx = await TransaccionPropiaAsync(ct);
        var turno = await TurnoAbiertoAlDiaAsync(turnoId, ct);
        var accion = tipo == TipoMovimientoCaja.Entrada ? AccionControlada.EntradaEfectivo : AccionControlada.SalidaEfectivo;
        await new ServicioControl(db).RequerirAsync(usuarioId, turno.SucursalId, turno.CajaId, accion, montoCentavos,
            $"{(tipo == TipoMovimientoCaja.Entrada ? "Entrada" : "Salida")} de efectivo", motivo: motivo);

        var movimiento = new MovimientoCaja { Id = id ?? Ids.Nuevo(), TurnoId = turno.Id, Tipo = tipo, MontoCentavos = montoCentavos, Motivo = motivo.Trim(), UsuarioId = usuarioId, FechaUtc = Ahora };
        db.MovimientosCaja.Add(movimiento);
        db.AperturasCajon.Add(new AperturaCajon { CajaId = turno.CajaId, TurnoId = turno.Id, UsuarioId = usuarioId, Motivo = MotivoApertura.SinVenta, Nota = $"{tipo}: {motivo.Trim()}", FechaUtc = Ahora });
        await EncolarParaEleventaAsync(movimiento, aEleventa, ct);
        await db.SaveChangesAsync(ct);
        if (tx is not null)
            await tx.CommitAsync(ct);
        return movimiento;
    }

    /// <summary>
    /// Lo que dice la caja en el piloto con eleventa al cancelar una entrada o salida (2026-10-22): la misma que dice su pantalla
    /// (PilotoConEleventa, en la interfaz; una prueba lo revisa).
    /// </summary>
    public const string NoSeCancelaEnElPiloto =
        "Mientras dure el piloto con eleventa, las entradas y salidas van a eleventa y aquí no se cancelan: no se sabe cómo anota eleventa "
        + "una cancelada. Si te equivocaste, haz la contraria (F7 o F8).";

    /// <summary>
    /// Las entradas y salidas de efectivo de un turno (F7/F8), las más nuevas primero, y si cada una se puede cancelar (2026-10-22):
    /// la de un turno abierto (antes de su corte) que no se ha cancelado y no va a eleventa. En el piloto, ninguna; fuera de él,
    /// tampoco la que ya fue a eleventa ni la salida de una devolución hecha en eleventa, que va con ella.
    /// </summary>
    public async Task<MovimientosDelTurnoDto> MovimientosDelTurnoAsync(Guid turnoId, bool piloto, CancellationToken ct = default)
    {
        var turno = await TurnoPorIdAsync(turnoId, ct);
        var movimientos = await db.MovimientosCaja.AsNoTracking().Where(m => m.TurnoId == turnoId).OrderByDescending(m => m.FechaUtc).ToListAsync(ct);
        var deEleventa = await DeEleventaAsync(movimientos.Select(m => m.Id).ToList(), ct);
        var personas = movimientos.Select(m => m.UsuarioId).Concat(movimientos.Select(m => m.CanceladoPorId).OfType<Guid>()).Distinct().ToList();
        var nombres = await db.Usuarios.AsNoTracking().Where(u => personas.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Nombre, ct);
        return new MovimientosDelTurnoDto(movimientos.Select(m => new MovimientoDelTurnoDto(m.Id, FolioDe(m), m.Tipo, m.MontoCentavos, m.Motivo,
                HoraMexico.ALocal(m.FechaUtc), nombres.GetValueOrDefault(m.UsuarioId, "—"), !m.Cancelado && turno.Abierto && !piloto && !deEleventa.Contains(m.Id),
                m.CanceladoUtc is { } cancelado ? HoraMexico.ALocal(cancelado) : null, m.CanceladoPorId is { } quien ? nombres.GetValueOrDefault(quien, "—") : null,
                m.MotivoCancelacion)).ToList(),
            piloto);
    }

    /// <summary>El folio de su comprobante: el final de su Id, como lo imprime la salida.</summary>
    public static string FolioDe(MovimientoCaja m) => m.Id.ToString()[^6..].ToUpperInvariant();

    /// <summary>
    /// Cuántas entradas y cuántas salidas de cada turno se cancelaron (2026-10-22): el corte ya no las cuenta y lo dice, al
    /// cerrarlo y en el historial. Como solo se cancelan antes del corte, después no cambia.
    /// </summary>
    public static async Task<Dictionary<Guid, (int Entradas, int Salidas)>> CanceladasAsync(
        PosDbContext db, IReadOnlyCollection<Guid> turnos, CancellationToken ct = default)
    {
        var lista = turnos.ToList();
        var canceladas = await db.MovimientosCaja.AsNoTracking().Where(m => lista.Contains(m.TurnoId) && m.CanceladoUtc != null)
            .Select(m => new { m.TurnoId, m.Tipo }).ToListAsync(ct);
        return canceladas.GroupBy(m => m.TurnoId).ToDictionary(g => g.Key,
            g => (g.Count(m => m.Tipo == TipoMovimientoCaja.Entrada), g.Count(m => m.Tipo == TipoMovimientoCaja.Salida)));
    }

    /// <summary>
    /// Cancelar una entrada o salida equivocada (F7/F8, como en eleventa; 2026-10-22; antes se compensaba con la contraria): solo
    /// en su caja y en su mismo turno, antes de su corte, con motivo y con «Cancelar una entrada o salida» (el monto es el del
    /// movimiento; si pide autorización, se gasta la que se mande). Queda en la bitácora y el corte ya no la cuenta. En el
    /// piloto con eleventa no (<see cref="NoSeCancelaEnElPiloto"/>), ni la que ya va a eleventa.
    /// </summary>
    /// <param name="piloto">El piloto: esta caja manda sus entradas y salidas a eleventa.</param>
    /// <remarks>
    /// La misma solicitud (<see cref="SolicitudCancelarMovimiento.Id"/>) otra vez, porque se perdió la respuesta, ya está hecha:
    /// regresa la misma, sin otra bitácora ni otra apertura del cajón (revisión del PR #133).
    /// </remarks>
    public async Task<MovimientoCaja> CancelarMovimientoAsync(Guid movimientoId, SolicitudCancelarMovimiento s, bool piloto = false, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(s.Motivo))
            throw new ArgumentException("La cancelación lleva motivo.");
        // Lo que decide se lee dentro de la transacción: una cancelación y un corte a la vez no pasan los dos (el corte Z también
        // lee dentro de la suya).
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        try
        {
            var movimiento = await db.MovimientosCaja.FindAsync([movimientoId], ct) ?? throw new InvalidOperationException("Esa entrada o salida no existe.");
            await db.Entry(movimiento).ReloadAsync(ct);
            if (movimiento.Cancelado && movimiento.CancelacionId == s.Id)
                return movimiento;
            var turno = await TurnoPorIdAsync(movimiento.TurnoId, ct);
            await db.Entry(turno).ReloadAsync(ct);
            if (!turno.Abierto || turno.CajaId != s.CajaId)
                throw new InvalidOperationException("Una entrada o salida se cancela en su caja y en su mismo turno, antes de su corte.");
            if (piloto || (await DeEleventaAsync([movimiento.Id], ct)).Count > 0)
                throw new InvalidOperationException(NoSeCancelaEnElPiloto);
            var entrada = movimiento.Tipo == TipoMovimientoCaja.Entrada;
            // Antes del permiso: una ya cancelada no pide autorización para luego decir que ya se canceló.
            if (movimiento.Cancelado)
                throw new InvalidOperationException($"Esa {(entrada ? "entrada" : "salida")} ya se canceló.");
            await new ServicioControl(db).RequerirAsync(s.UsuarioId, turno.SucursalId, s.CajaId, AccionControlada.CancelarMovimiento, movimiento.MontoCentavos,
                $"Canceló la {(entrada ? "entrada" : "salida")} de efectivo {FolioDe(movimiento)} de las {HoraMexico.ALocal(movimiento.FechaUtc):HH:mm} "
                + $"({movimiento.Motivo})", s.AutorizacionId, s.Motivo.Trim(), ct: ct);
            var ahora = Ahora;
            movimiento.Cancelar(s.UsuarioId, s.Motivo, ahora, s.Id);
            // El efectivo regresa (o sale otra vez) del cajón.
            db.AperturasCajon.Add(new AperturaCajon
            {
                CajaId = turno.CajaId, TurnoId = turno.Id, UsuarioId = s.UsuarioId, Motivo = MotivoApertura.SinVenta,
                Nota = $"Cancelación de la {(entrada ? "entrada" : "salida")} {FolioDe(movimiento)}: {movimiento.MotivoCancelacion}", FechaUtc = ahora,
            });
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return movimiento;
        }
        catch
        {
            db.ChangeTracker.Clear();
            throw;
        }
    }

    /// <summary>De esas, las que van (o ya fueron) a eleventa: por su bandeja, o la salida de una devolución hecha en eleventa.</summary>
    private async Task<HashSet<Guid>> DeEleventaAsync(List<Guid> ids, CancellationToken ct)
    {
        var conIds = ids.Select(id => (Guid?)id).ToList();
        var enLaBandeja = await db.EnviosAEleventa.AsNoTracking().Where(e => conIds.Contains(e.MovimientoId)).Select(e => e.MovimientoId!.Value).ToListAsync(ct);
        var deDevoluciones = await db.Set<DevolucionDeEleventa>().AsNoTracking().Where(d => conIds.Contains(d.MovimientoId))
            .Select(d => d.MovimientoId!.Value).ToListAsync(ct);
        return [.. enLaBandeja, .. deDevoluciones];
    }

    /// <summary>
    /// El piloto en la caja 2 (docs/migracion-eleventa.md, «Entradas y salidas de dinero»): la entrada o salida también
    /// va a eleventa, en la misma transacción, si esta caja manda a eleventa o si su turno ya mandó algo. También la que
    /// se hace antes de la primera venta: eleventa abre el turno para una entrada, igual que para una venta. Va a nombre de
    /// quien la hizo (<see cref="CajeroDeEleventa"/>). Quien llama guarda.
    /// </summary>
    private async Task EncolarParaEleventaAsync(MovimientoCaja movimiento, bool aEleventa, CancellationToken ct)
    {
        if (aEleventa || await TurnoVaAEleventaAsync(movimiento.TurnoId, ct))
            db.EnviosAEleventa.Add(new EnvioAEleventa
            {
                Tipo = TipoEnvioEleventa.MovimientoDeCaja, MovimientoId = movimiento.Id, CreadoUtc = Ahora,
                CajeroEleventa = await CajeroDeEleventa.DeAsync(db, movimiento.UsuarioId, ct),
            });
    }

    /// <summary>
    /// F12: asigna el folio de la serie, aplica los cobros, descuenta del inventario lo vendido (guardando su costo en
    /// cada línea) y registra la apertura del cajón si hubo efectivo.
    /// </summary>
    /// <param name="impresiones">Los trabajos que van en la línea "Impresiones": quedan cobrados con la venta.</param>
    /// <param name="deControlPrint">
    /// Los de la cola de Control Print que van en la misma línea, ya revisados allá: quedan cobrados aquí con la venta (allá siguen
    /// «por cobrar»: el POS nunca le escribe a Control Print).
    /// </param>
    public Task<Venta> CobrarAsync(
        Venta venta, IReadOnlyList<CobroSolicitado> cobros, CancellationToken ct = default, IReadOnlyList<TrabajoImpresion>? impresiones = null,
        IReadOnlyList<TrabajoControlPrintParaCobrar>? deControlPrint = null) =>
        GuardarCobroAsync(venta, cobros, null, Ahora, ct, impresiones, deControlPrint: deControlPrint);

    /// <summary>
    /// Una venta que cobró una caja sin conexión y llega con la bandeja: trae su folio y su hora. Las reglas ya se
    /// revisaron en la caja (su bitácora sube aparte), así que aquí no se vuelven a pedir autorizaciones. Ya está cobrada:
    /// si su turno ya tiene corte Z (la primera vez no subió y el corte sí), se guarda igual, fuera de ese corte. Con
    /// <paramref name="revision"/>, lo que con los permisos del servicio no habría pasado queda «Por revisar» (auditoría 2, A9-01:
    /// <see cref="RevisionDeLaBandeja.VentaAsync"/>).
    /// </summary>
    /// <param name="alPesoDeAntes">Lo cobró una caja de antes con el redondeo al peso (hasta el 2026-12-05): se guarda como se cobró.</param>
    /// <param name="fiado">Si fió: lo que sabía la caja (el cargo guarda lo que se imprimió y lo que no cuadre queda por revisar).</param>
    public Task<Venta> CobroDeContingenciaAsync(
        Venta venta, IReadOnlyList<CobroSolicitado> cobros, int folio, DateTime pagadaUtc, CancellationToken ct = default, bool alPesoDeAntes = false,
        FiadoSinConexion? fiado = null, RevisionDeLaVenta? revision = null) =>
        GuardarCobroAsync(venta, cobros, folio, pagadaUtc, ct, alPesoDeAntes: alPesoDeAntes, fiado: fiado, revision: revision);

    private async Task<Venta> GuardarCobroAsync(
        Venta venta, IReadOnlyList<CobroSolicitado> cobros, int? folioDeLaCaja, DateTime ahora, CancellationToken ct, IReadOnlyList<TrabajoImpresion>? impresiones = null,
        bool alPesoDeAntes = false, FiadoSinConexion? fiado = null, IReadOnlyList<TrabajoControlPrintParaCobrar>? deControlPrint = null,
        RevisionDeLaVenta? revision = null)
    {
        var turno = folioDeLaCaja is null ? await TurnoAbiertoPorIdAsync(venta.TurnoId, ct) : await TurnoPorIdAsync(venta.TurnoId, ct);
        if (turno.CajaId != venta.CajaId || turno.SucursalId != venta.SucursalId)
            throw new InvalidOperationException("La venta no es del turno abierto de esta caja.");

        venta.ValidarCobros(cobros, alPesoDeAntes);

        // Lo que el cobro solo lee va antes de tomar el candado de escritura (entrega 5, parte 2): dos cobros a la vez ya no se
        // esperan mientras se leen los productos y sus costos. Dentro queda lo que se lee para escribir: el folio y la existencia.
        var conInventario = venta.Lineas.Where(l => l.LlevaInventario && l.VarianteId is not null).Select(l => l.VarianteId!.Value).Distinct().ToList();
        var variantes = await db.Variantes.Where(v => conInventario.Contains(v.Id)).ToDictionaryAsync(v => v.Id, ct);
        var ultimosCostos = await UltimosCostosAsync(conInventario, ct);

        // La suya, salvo que quien llama ya tenga una: solo calentar el cobro al arrancar, que la deshace (ApiCaja.CalentarCobroAsync).
        await using var tx = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(ct) : null;
        try
        {
            // Lo de arriba se leyó sin el candado: si mientras tanto le hicieron el corte (o lo tomó el de eleventa), en línea ya no entra a
            // ese turno, que no lo contó. Lo de una caja sin conexión sí entra: ya se cobró, y se marca fuera de corte abajo, con el turno
            // como está ahora en la base (auditoría 2, A3-51: con el de antes del candado, lo que subía a la vez que el corte Z no entraba
            // al corte ni quedaba fuera de él).
            if (folioDeLaCaja is null)
                await TurnoAbiertoAlDiaAsync(turno.Id, ct);
            else
                await db.Entry(turno).ReloadAsync(ct);
            var control = new ServicioControl(db);
            int folio;
            if (folioDeLaCaja is { } dado)
            {
                // Ese folio ya es de otra venta (se fue la luz antes de que la caja anotara uno que salió en línea): ya se cobró, no se
                // rechaza. Toma uno más adelante, con un salto: con el siguiente, las que suben después chocarían una tras otra, y cada folio
                // impreso abriría la venta de otro ticket (revisión de la rama junta, 2026-11-06). Su nota dice con cuál salió el ticket.
                // La serie es la de la caja (ArmarVentaAsync): la letra de una secundaria o, en la caja principal, sin letra.
                if (await db.Ventas.AnyAsync(v => v.SucursalId == venta.SucursalId && v.Serie == venta.Serie && v.Folio == dado, ct))
                {
                    folio = await SiguienteFolioAsync(venta.SucursalId, venta.Serie, ct, SaltoPorFolioOcupado);
                    venta.PonerNota(NotaDelTicket.Recortada($"{NotaDelTicket.FolioImpreso(venta.Serie, dado)} {venta.Nota}".Trim()));
                }
                else
                {
                    await AlcanzarFolioAsync(venta.SucursalId, venta.Serie, dado, ct);
                    folio = dado;
                }
                venta.EnContingencia = true;
                if (revision is not null)
                    await new RevisionDeLaBandeja(db).VentaAsync(venta, folio, ahora, fiado, revision, ct);
            }
            else
            {
                // Precio cambiado en la caja: la regla se revisa aquí y se gasta la autorización que se mandó.
                foreach (var cambiada in venta.Lineas.Where(l => l.PrecioCambiado))
                    await control.RequerirAsync(venta.CajeroId, venta.SucursalId, venta.CajaId, AccionControlada.CambiarPrecio, cambiada.ImporteCentavos,
                        $"Precio de «{cambiada.Descripcion}»: {AlertasTelegram.Dinero(cambiada.PrecioOriginalCentavos.GetValueOrDefault())} → {AlertasTelegram.Dinero(cambiada.PrecioCentavos)}",
                        cambiada.AutorizacionPrecioId, ventaId: venta.Id, ct: ct);
                await RevisarDescuentosAsync(venta, control, ct);
                // El artículo común (Ctrl+P), como en el celular: solo quien lo tiene en «Puede» (auditoría 2, A9-03). Antes solo lo
                // revisaba la pantalla, y «Con autorización» pasaba como «Puede» (no tiene ventana para autorizarlo).
                if (venta.Lineas.Any(l => l.VarianteId is null && !l.EsImpresiones)
                    && (await control.EvaluarAsync(venta.CajeroId, venta.SucursalId, AccionControlada.ArticuloComun, ct: ct)).Nivel != NivelPermiso.Permitido)
                    throw new PermisoRequerido(AccionControlada.ArticuloComun, NivelPermiso.NoPermitido, PermisoRequerido.SinArticuloComun);
                // Lo fiado: el límite se revisa con el saldo de dentro de esta transacción.
                if (cobros.Where(c => c.Forma == FormaPago.Credito).Sum(c => c.MontoCentavos) is var aCredito and > 0)
                    await new RegistroCredito(db).RevisarFiadoAsync(venta, aCredito, control, ct);
                // En línea, sin letra (2026-11-22): un solo consecutivo de la sucursal, cobre la caja que cobre (Folios).
                venta.Serie = Folios.SinLetra;
                folio = await SiguienteFolioAsync(venta.SucursalId, Folios.SinLetra, ct);
            }

            var inventario = new RegistroInventario(db);
            foreach (var linea in venta.Lineas.Where(l => l.LlevaInventario && l.VarianteId is not null))
            {
                var variante = variantes.GetValueOrDefault(linea.VarianteId!.Value)
                    ?? throw new InvalidOperationException($"«{linea.Descripcion}» ya no está en el catálogo.");
                var existencia = await inventario.ExistenciaAsync(venta.SucursalId, variante.Id, ct);
                var salida = Kardex.Salida(venta.SucursalId, variante, TipoMovimiento.Venta, linea.CantidadBase, existencia,
                    ultimosCostos.GetValueOrDefault(variante.Id), ahora, documentoTipo: nameof(Venta), documentoId: venta.Id);
                // La de un servicio registrado (2026-12-02) cuesta lo de su producto más lo que costaba imprimir sus hojas. El reporte de impresiones
                // por período no lo cuenta dos veces: suma el costo de los trabajos, no el de las líneas; la venta y el corte, el de la línea.
                linea.CostoCentavos = linea.CostoDeLasHojasCentavos - salida.CostoCentavos;
                await inventario.AgregarAsync(salida, ct);
            }

            // El papel de las impresiones (2026-11-16): el producto de cada papel baja con las hojas usadas, como un consumo.
            if (impresiones is { Count: > 0 })
                await PapelDeImpresiones.SacarAsync(db, inventario, venta, impresiones, ahora, ct);

            venta.Pagar(folio, cobros, ahora, alPesoDeAntes);
            await new RegistroCredito(db).CargarAsync(venta, turno, fiado, ct);
            // Dentro del candado: si otro cobro se las llevó mientras tanto, no se cobra nada (2026-11-28, el cobro doble).
            await ImpresionesDelPos.EnLaVenta(db).CobrarAsync(impresiones ?? [], venta.Id, ahora, ct);
            ImpresionesDelPos.EnLaVenta(db).CobrarControlPrint(venta.SucursalId, deControlPrint ?? [], venta.Id, ahora);
            foreach (var comun in venta.Lineas.Where(l => l.VarianteId is null && !l.EsImpresiones))
                control.Registrar(venta.SucursalId, venta.CajaId, venta.CajeroId, AccionControlada.ArticuloComun,
                    $"{comun.Descripcion} × {comun.Cantidad}", comun.ImporteCentavos, venta.Id);
            db.Ventas.Add(venta);
            if (conCajon && venta.LlevaEfectivo)
                db.AperturasCajon.Add(new AperturaCajon { CajaId = venta.CajaId, TurnoId = turno.Id, UsuarioId = venta.CajeroId, Motivo = MotivoApertura.Venta, VentaId = venta.Id, FechaUtc = ahora });
            if (!turno.Abierto)
            {
                venta.FueraDeCorteUtc = Ahora;
                await AvisarFueraDeCorteAsync(turno, venta.Id,
                    $"La venta {venta.FolioTexto} de las {HoraMexico.ALocal(ahora):HH:mm} por {AlertasTelegram.Dinero(venta.TotalCobradoCentavos)}",
                    venta.Cobros.Where(c => c.Forma == FormaPago.Efectivo).Sum(c => c.MontoCentavos), ct);
            }
            await db.SaveChangesAsync(ct);
            if (tx is not null)
                await tx.CommitAsync(ct);
            return venta;
        }
        catch
        {
            // Que no queden en memoria el folio, las existencias ni la venta a medias.
            db.ChangeTracker.Clear();
            throw;
        }
    }

    /// <summary>
    /// El cliente y los descuentos del ticket (docs/fase-1-impresion.md): el cliente registrado tiene que seguir activo;
    /// el descuento más alto se revisa con la regla (el cajero da hasta 10 % solo; más, con autorización) salvo el del
    /// cliente, que ya está aprobado. Y ningún descuento deja una línea debajo del costo sin autorización. Todo queda en
    /// la bitácora.
    /// </summary>
    private async Task RevisarDescuentosAsync(Venta venta, ServicioControl control, CancellationToken ct)
    {
        ClienteRegistrado? cliente = null;
        if (venta.ClienteId is { } id && (cliente = await db.ClientesRegistrados.FindAsync([id], ct)) is not { Activo: true })
            throw new InvalidOperationException("Ese cliente ya no está activo: quítalo del ticket (Ctrl+L).");
        // Su descuento cambió mientras el ticket estaba abierto: mejor decirlo que pedir una autorización sin explicar por qué.
        if (cliente is not null && venta.Lineas.Any(l => l.MotivoDescuento == ClienteRegistrado.MotivoDescuento(cliente.Nombre) && l.DescuentoCentesimas != cliente.DescuentoCentesimas))
            throw new InvalidOperationException("El descuento del cliente cambió: vuelve a elegirlo con Ctrl+L.");
        if (venta.DescuentoCentavos > 0)
        {
            var revisar = venta.DescuentoARevisar(cliente?.DescuentoCentesimas is > 0 and var d ? d : null);
            // Sin motivo, solo quien lo puede dar solo (dueño, 2026-11-21): con autorización, el motivo se escribe, como siempre.
            if (venta.HayDescuentoSinMotivo
                && !Permisos.DescuentoSinMotivo(await control.EvaluarAsync(venta.CajeroId, venta.SucursalId, AccionControlada.Descuento, revisar, ct)))
                throw new ArgumentException(Permisos.MotivoDelDescuento);
            var detalle = DetalleDescuento(venta, cliente?.Nombre);
            if (revisar > 0)
                await control.RequerirAsync(venta.CajeroId, venta.SucursalId, venta.CajaId, AccionControlada.Descuento, revisar, detalle,
                    venta.AutorizacionDescuentoId, ventaId: venta.Id, ct: ct, montoBitacora: venta.DescuentoCentavos);
            else
                control.Registrar(venta.SucursalId, venta.CajaId, venta.CajeroId, AccionControlada.Descuento, detalle, venta.DescuentoCentavos, venta.Id);
        }

        var bajoCosto = await BajoCostoAsync(venta, ct);
        if (bajoCosto.Count > 0)
            await control.RequerirAsync(venta.CajeroId, venta.SucursalId, venta.CajaId, AccionControlada.VenderBajoCosto,
                bajoCosto.Sum(b => b.Costo - b.Linea.ImporteCentavos),
                $"Con descuento quedan debajo del costo: {string.Join(", ", bajoCosto.Select(b => b.Linea.Descripcion))}",
                venta.AutorizacionBajoCostoId, ventaId: venta.Id, ct: ct);
    }

    /// <summary>"Descuento de $25.00 (hasta 15 %): motivo" (o a qué cliente registrado), para la bitácora y Telegram.</summary>
    public static string DetalleDescuento(Venta venta, string? cliente)
    {
        var maximo = venta.Lineas.Where(l => l.TieneDescuento).Max(l => l.PorcentajeDescuento);
        var motivos = string.Join("; ", venta.Lineas.Where(l => l.TieneDescuento).Select(l => l.MotivoDescuento ?? "sin motivo").Distinct());
        return $"Descuento de {AlertasTelegram.Dinero(venta.DescuentoCentavos)} (hasta {Permisos.TextoMonto(AccionControlada.Descuento, maximo)})"
            + (cliente is null ? "" : $" a {cliente}, cliente registrado") + $": {motivos}";
    }

    /// <summary>
    /// Las líneas con descuento que quedan debajo de lo que cuesta sacarlas del inventario (el mismo cálculo que al
    /// cobrar). El costo no sale de aquí hacia la caja: solo cuáles y cuánto falta en total.
    /// </summary>
    public async Task<List<(VentaLinea Linea, long Costo)>> BajoCostoAsync(Venta venta, CancellationToken ct = default)
    {
        var resultado = new List<(VentaLinea, long)>();
        var inventario = new RegistroInventario(db);
        foreach (var linea in venta.Lineas.Where(l => l.TieneDescuento && l.LlevaInventario && l.VarianteId is not null))
        {
            if (await db.Variantes.FindAsync([linea.VarianteId!.Value], ct) is not { } variante)
                continue;
            var existencia = await inventario.ExistenciaAsync(venta.SucursalId, variante.Id, ct);
            var costo = -Kardex.Salida(venta.SucursalId, variante, TipoMovimiento.Venta, linea.CantidadBase, existencia,
                await UltimoCostoAsync(variante.Id, ct), Ahora).CostoCentavos;
            if (costo > 0 && linea.ImporteCentavos < costo)
                resultado.Add((linea, costo));
        }
        return resultado;
    }

    /// <summary>
    /// Corte parcial: guarda la cuenta del turno, que sigue abierto. La pantalla ya no lo enseña (2026-10-14): antes de
    /// cerrar, el corte es a ciegas (<see cref="InformativoAsync"/>). Trae lo esperado, así que solo para quien ve el corte del
    /// día (2026-11-20): con el cajero cerrando su propio turno a ciegas, el servicio no le dice cuánto debería haber.
    /// </summary>
    public async Task<Corte> CorteXAsync(Guid turnoId, Guid usuarioId, CancellationToken ct = default)
    {
        var turno = await TurnoAbiertoPorIdAsync(turnoId, ct);
        await new ServicioControl(db).ExigirAsync(usuarioId, turno.SucursalId, AccionControlada.CorteDelDia,
            "Lo que debería haber en el cajón antes del corte solo lo ve quien tiene «Ver y cerrar el corte del día».", ct);
        var corte = CalculoCorte.Calcular(turno, await VentasAsync(turno.Id, ct), await MovimientosAsync(turno.Id, ct), TipoCorte.X, usuarioId, Ahora,
            devoluciones: await DevolucionesAsync(turno.Id, ct), abonos: await AbonosAsync(turno.Id, ct));
        db.Cortes.Add(corte);
        await db.SaveChangesAsync(ct);
        return corte;
    }

    /// <summary>
    /// El corte X (entrega 6, 2026-10-14): lo que se ve del turno antes de cerrarlo, sin el efectivo (salvo a quien ve el corte
    /// del día: a él, lo esperado, 2026-11-16); y si
    /// <paramref name="usuarioId"/> puede hacer el corte o ver el del día, y quién puede hacerlo. No guarda nada. El cajero del
    /// turno siempre puede cerrarlo, a ciegas (2026-11-20); el de otro, quien tiene «Hacer el corte del turno de otro».
    /// </summary>
    public async Task<CorteInformativoDto> InformativoAsync(Guid turnoId, Guid usuarioId, CancellationToken ct = default)
    {
        var turno = await TurnoAbiertoPorIdAsync(turnoId, ct);
        var ventas = await VentasAsync(turno.Id, ct);
        var corte = CalculoCorte.Calcular(turno, ventas, await MovimientosAsync(turno.Id, ct), TipoCorte.X, usuarioId, Ahora,
            devoluciones: await DevolucionesAsync(turno.Id, ct), abonos: await AbonosAsync(turno.Id, ct));
        var porVerificar = ventas.Where(v => v.Estado == EstadoVenta.Pagada).SelectMany(v => v.Cobros)
            .Count(c => c.Forma == FormaPago.Transferencia && c.Verificacion == Verificacion.PorVerificar)
            + await db.Abonos.CountAsync(a => a.TurnoId == turno.Id && a.Forma == FormaPago.Transferencia && a.Verificacion == Verificacion.PorVerificar
                && a.CanceladoUtc == null, ct);
        var control = new ServicioControl(db);
        var cajero = await db.Usuarios.Where(u => u.Id == turno.CajeroId).Select(u => u.Nombre).SingleAsync(ct);
        // Quien ve el corte del día ya ve lo esperado de cada turno: a él se le dice al contar (el dueño, 2026-11-16). A los demás, a ciegas.
        var veElDia = (await control.EvaluarAsync(usuarioId, turno.SucursalId, AccionControlada.CorteDelDia, ct: ct)).Nivel == NivelPermiso.Permitido;
        return new CorteInformativoDto(cajero, HoraMexico.ALocal(turno.AbiertoUtc), corte.Ventas, corte.Cancelaciones, corte.TarjetaCentavos,
            corte.TransferenciaCentavos, porVerificar, corte.CreditoCentavos, corte.Abonos, corte.AbonosTarjetaCentavos, corte.AbonosTransferenciaCentavos,
            await PuedeCortarAsync(control, turno, usuarioId, ct),
            await control.QuienesPuedenAsync(turno.SucursalId, AccionControlada.CorteZ, ct),
            veElDia, EsperadoCentavos: veElDia ? corte.EsperadoCentavos : null);
    }

    /// <summary>
    /// Quien puede cerrar el turno (2026-11-20, docs/propuestas/corte-y-salir.md): su cajero, el suyo, siempre (a ciegas); el de
    /// otro cajero, quien tiene «Hacer el corte del turno de otro» en «Puede».
    /// </summary>
    public static async Task<bool> PuedeCortarAsync(ServicioControl control, Turno turno, Guid usuarioId, CancellationToken ct = default) =>
        usuarioId == turno.CajeroId
        || (await control.EvaluarAsync(usuarioId, turno.SucursalId, AccionControlada.CorteZ, ct: ct)).Nivel == NivelPermiso.Permitido;

    /// <summary>
    /// El corte del turno con el PIN de quien lo cierra (el dueño, 2026-11-20; provisional, se revisa en el piloto): primero el PIN,
    /// con los mismos intentos y esperas que la entrada (<see cref="ServicioControl.VerificarPinAsync"/>), fuera de la transacción
    /// del corte para que un PIN equivocado sí cuente; luego <see cref="CorteZAsync"/>. Un PIN que no es no cierra nada. Si el corte
    /// ya está (la caja lo mandó otra vez porque no le llegó la respuesta), es ese, sin volver a revisar el PIN.
    /// </summary>
    public async Task<Corte> CorteZConPinAsync(Guid turnoId, Guid usuarioId, string? pin, long contadoCentavos, Guid? id = null, CancellationToken ct = default)
    {
        if (id is { } dado && await db.Cortes.FindAsync([dado], ct) is { } existente)
            return existente;
        if (string.IsNullOrWhiteSpace(pin))
            throw new InvalidOperationException(FichasEntrada.EscribeTuPin);
        var turno = await TurnoPorIdAsync(turnoId, ct);
        var (usuario, resultado) = await new ServicioControl(db).VerificarPinAsync(u => u.Id == usuarioId && u.Activo, pin, turno.SucursalId, ct);
        if (usuario is null)
            throw new InvalidOperationException("Ese usuario no entra en esta caja.");
        return resultado switch
        {
            ResultadoPin.Correcto => await CorteZAsync(turnoId, usuarioId, contadoCentavos, id, ct),
            ResultadoPin.Bloqueado => throw new InvalidOperationException(FichasEntrada.DemasiadosIntentos),
            ResultadoPin.SinPin => throw new InvalidOperationException(FichasEntrada.SinPin),
            _ => throw new InvalidOperationException(FichasEntrada.PinIncorrecto(Usuario.IntentosPermitidos - usuario.IntentosFallidos)),
        };
    }

    /// <summary>
    /// El corte del turno (entrega 6, 2026-10-14): quien ya entró con su PIN escribe el total que contó, a ciegas. Lo puede
    /// el cajero del turno, el suyo (2026-11-20), y, el de otro, quien tiene «Hacer el corte del turno de otro». El permiso se revisa
    /// aquí, no en la caja; si no lo tiene, queda en la bitácora como negado. El PIN lo revisa <see cref="CorteZConPinAsync"/>. La diferencia queda a nombre del cajero del turno y, si pasa del umbral, el aviso sale de la
    /// bitácora (AlertasTelegram). El turno se cierra.
    /// </summary>
    /// <param name="id">
    /// El que le dio la caja (entrega 5, parte 2): si ya está (la caja lo mandó otra vez, o subió el que hizo sin conexión porque
    /// no le llegó la respuesta), es ese; no se cierra otra vez.
    /// </param>
    /// <remarks>
    /// Todo dentro de una transacción, desde antes de leer el turno (revisión del PR #133): lo que entra al corte (las ventas,
    /// las entradas y salidas, las devoluciones, los abonos) se lee con el candado de escritura ya tomado, así que una
    /// cancelación de una entrada o salida (o un cobro) que llega a la vez espera a que el corte termine, y ya no lo encuentra
    /// abierto. Antes el corte leía fuera de ella y una cancelación podía entrar entre sus lecturas y su guardado: el corte
    /// contaba la entrada cancelada y le marcaba al cajero un faltante que no era.
    /// </remarks>
    public async Task<Corte> CorteZAsync(Guid turnoId, Guid usuarioId, long contadoCentavos, Guid? id = null, CancellationToken ct = default)
    {
        await using var tx = await TransaccionPropiaAsync(ct);
        try
        {
            if (id is { } dado && await db.Cortes.FindAsync([dado], ct) is { } existente)
                return existente;
            var turno = await TurnoAbiertoAlDiaAsync(turnoId, ct);
            var control = new ServicioControl(db);
            if (!await PuedeCortarAsync(control, turno, usuarioId, ct))
            {
                control.Registrar(turno.SucursalId, turno.CajaId, usuarioId, AccionControlada.CorteZ, "Intento sin permiso", resultado: ResultadoBitacora.Negado);
                await db.SaveChangesAsync(ct);
                if (tx is not null)
                    await tx.CommitAsync(ct);
                throw new PermisoRequerido(AccionControlada.CorteZ, NivelPermiso.NoPermitido,
                    $"El corte del turno de otro cajero lo hace quien tiene ese permiso: {Permisos.Nombres(await control.QuienesPuedenAsync(turno.SucursalId, AccionControlada.CorteZ, ct))}.");
            }

            var ahora = Ahora;
            var corte = CalculoCorte.Calcular(turno, await VentasAsync(turno.Id, ct), await MovimientosAsync(turno.Id, ct), TipoCorte.Z, usuarioId, ahora,
                contadoCentavos, await DevolucionesAsync(turno.Id, ct), await AbonosAsync(turno.Id, ct));
            if (id is { } suyo)
                corte.Id = suyo;
            turno.CerradoUtc = ahora;
            control.Registrar(turno.SucursalId, turno.CajaId, usuarioId, AccionControlada.CorteZ,
                $"Corte del turno de {await NombreAsync(turno.CajeroId, ct)}: esperado {AlertasTelegram.Dinero(corte.EsperadoCentavos)}, contado {AlertasTelegram.Dinero(corte.ContadoCentavos.GetValueOrDefault())}",
                corte.DiferenciaCentavos);
            db.Cortes.Add(corte);
            await CerrarEnEleventaAsync(turno, ct);
            await db.SaveChangesAsync(ct);
            // Si era el último turno abierto de la sucursal y Telegram está configurado, sale el resumen del día.
            if (await AlertasTelegram.ResumenSiEsElUltimoAsync(db, corte, turno.SucursalId, ct))
                await db.SaveChangesAsync(ct);
            if (tx is not null)
                await tx.CommitAsync(ct);
            return corte;
        }
        catch (Exception ex) when (ex is not PermisoRequerido)
        {
            // Lo que se quedó a medias en el contexto no se guarda después por otro camino.
            db.ChangeTracker.Clear();
            throw;
        }
    }

    /// <summary>
    /// La transacción de una operación que decide con lo que lee (el corte Z): la abre si quien llama no trae una. Con
    /// Microsoft.Data.Sqlite empieza con el candado de escritura (BEGIN IMMEDIATE): otra que también escribe espera a que
    /// termine. Vacía si ya había una: entonces es de quien llama, y él la confirma.
    /// </summary>
    private async Task<Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction?> TransaccionPropiaAsync(CancellationToken ct) =>
        db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(ct) : null;

    /// <summary>El turno como está en la base (no como lo trae el contexto) y abierto; si no, el error de siempre.</summary>
    private async Task<Turno> TurnoAbiertoAlDiaAsync(Guid turnoId, CancellationToken ct)
    {
        var turno = await TurnoPorIdAsync(turnoId, ct);
        await db.Entry(turno).ReloadAsync(ct);
        return turno.Abierto ? turno : throw new InvalidOperationException("El turno ya está cerrado: cambia de usuario (Ctrl+U) para abrir otro.");
    }

    /// <summary>
    /// El piloto en la caja 2: si algo del turno fue a eleventa (una venta, una devolución que salió de esta caja o una
    /// entrada o salida de efectivo), el corte también cierra el turno de eleventa, después de que lleguen. Mientras dure
    /// el piloto (2026-10-12) el corte de la caja 2 se hace en eleventa: el servicio no hace el corte Z, y el cierre que
    /// encola un corte Z de la contingencia no se manda (CorteEnElPiloto). Con el turno propio (Eleventa:TurnoPropio, 2026-11-28) el
    /// corte sí se hace aquí, y este cierre anota en el turno del POS en eleventa lo que faltó o sobró y lo cierra si ya no queda ningún
    /// otro turno abierto (TurnoPropioEnEleventa).
    /// </summary>
    private async Task CerrarEnEleventaAsync(Turno turno, CancellationToken ct)
    {
        if (await TurnoVaAEleventaAsync(turno.Id, ct))
            db.EnviosAEleventa.Add(new EnvioAEleventa { Tipo = TipoEnvioEleventa.CierreDeTurno, TurnoId = turno.Id, CreadoUtc = Ahora });
    }

    /// <summary>
    /// Si algo del turno está en la bandeja hacia eleventa: una venta, una devolución, una entrada o salida, o la devolución de un ticket de
    /// eleventa (auditoría 2, A11-61: también esa mueve el efectivo del turno de eleventa; sin ella, el turno cuya única escritura fue una no
    /// tenía cierre y su diferencia nunca llegaba).
    /// </summary>
    private async Task<bool> TurnoVaAEleventaAsync(Guid turnoId, CancellationToken ct)
    {
        var ventas = from e in db.EnviosAEleventa
                     join v in db.Ventas on e.VentaId equals v.Id
                     where e.Tipo == TipoEnvioEleventa.Venta && v.TurnoId == turnoId
                     select e.Id;
        var devoluciones = from e in db.EnviosAEleventa
                           join d in db.Devoluciones on e.DevolucionId equals d.Id
                           where d.TurnoId == turnoId
                           select e.Id;
        var movimientos = from e in db.EnviosAEleventa
                          join m in db.MovimientosCaja on e.MovimientoId equals m.Id
                          where m.TurnoId == turnoId
                          select e.Id;
        var deEleventa = from e in db.EnviosAEleventa
                         join d in db.Set<DevolucionDeEleventa>() on e.DevolucionDeEleventaId equals d.Id
                         where e.Tipo == TipoEnvioEleventa.DevolucionDeEleventa && d.TurnoId == turnoId
                         select e.Id;
        return await ventas.AnyAsync(ct) || await devoluciones.AnyAsync(ct) || await movimientos.AnyAsync(ct) || await deEleventa.AnyAsync(ct);
    }

    /// <summary>Lo que debería haber en efectivo en la caja ahora, y si ya pasó del límite de la sucursal.</summary>
    public async Task<(long Esperado, long? Limite)> EfectivoAsync(Guid turnoId, CancellationToken ct = default)
    {
        var turno = await TurnoAbiertoPorIdAsync(turnoId, ct);
        var corte = CalculoCorte.Calcular(turno, await VentasAsync(turno.Id, ct), await MovimientosAsync(turno.Id, ct), TipoCorte.X, turno.CajeroId, Ahora,
            devoluciones: await DevolucionesAsync(turno.Id, ct), abonos: await AbonosAsync(turno.Id, ct));
        var limite = await db.ConfiguracionesSucursal.Where(c => c.SucursalId == turno.SucursalId).Select(c => c.LimiteEfectivoCentavos).FirstOrDefaultAsync(ct);
        return (corte.EsperadoCentavos, limite);
    }

    /// <summary>
    /// La primera impresión del ticket de una venta que no salió al cobrar (2026-10-22): «Al cobrar» en «Ofrecerlo» o «No
    /// imprimirlo», o la impresora no lo sacó y se dejó con «No imprimirlo». No es una reimpresión, así que no pide motivo ni el
    /// permiso de reimprimir, y queda en la bitácora como primera impresión. Una sola vez, aunque dos cajas la pidan a la vez:
    /// si ya salió (o se canceló o se devolvió algo de ella, y saldría completo), <see cref="TicketYaSalio"/>: se reimprime con
    /// su motivo.
    /// </summary>
    public async Task<Venta> PrimeraImpresionAsync(Guid ventaId, Guid usuarioId, Guid cajaId, CancellationToken ct = default)
    {
        if (!await db.Usuarios.AnyAsync(u => u.Id == usuarioId && u.Activo, ct))
            throw new InvalidOperationException("El usuario no existe o está inactivo.");
        // Lo que decide se lee dentro de la transacción: dos cajas a la vez no la imprimen las dos.
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        try
        {
            var venta = await db.Ventas.Include(v => v.Lineas).Include(v => v.Cobros).SingleOrDefaultAsync(v => v.Id == ventaId, ct)
                ?? throw new InvalidOperationException("La venta no existe.");
            if (venta.Estado != EstadoVenta.Pagada || venta.Lineas.Any(l => l.CantidadDevuelta.EsPositiva))
                throw new TicketYaSalio($"El ticket {venta.FolioTexto} se canceló o se devolvió algo de él: se reimprime, con su motivo.");
            if (!venta.TicketSinImprimir)
                throw new TicketYaSalio($"El ticket {venta.FolioTexto} ya salió: si lo vuelven a pedir, se reimprime con su motivo.");
            venta.TicketSinImprimir = false;
            venta.TicketImpresiones++;
            new ServicioControl(db).Registrar(venta.SucursalId, cajaId, usuarioId, AccionControlada.Reimprimir,
                $"Primera impresión del ticket {venta.FolioTexto}: no salió al cobrar (no es una reimpresión)", venta.TotalCentavos, venta.Id);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return venta;
        }
        catch
        {
            db.ChangeTracker.Clear();
            throw;
        }
    }

    /// <summary>
    /// El ticket de una venta salió de la impresora sin que nadie lo pidiera en la pantalla de una caja: lo pidió el celular
    /// (docs/celular-como-caja.md, paso 11) y lo mandó el servicio o lo imprimió la ventana de la caja. Deja de estar «sin imprimir» y
    /// cuenta como una impresión: lo que se pida después es una reimpresión. Con <paramref name="detalle"/>, queda en la bitácora (la
    /// primera impresión que no salió al cobrar); sin él no se anota, como el ticket que la caja imprime al cobrar.
    /// </summary>
    public async Task TicketSalioAsync(Guid ventaId, Guid cajaId, Guid usuarioId, string? detalle, CancellationToken ct = default)
    {
        if (await db.Ventas.SingleOrDefaultAsync(v => v.Id == ventaId, ct) is not { } venta)
            return;
        venta.TicketSinImprimir = false;
        venta.TicketImpresiones++;
        if (detalle is not null)
            new ServicioControl(db).Registrar(venta.SucursalId, cajaId, usuarioId, AccionControlada.Reimprimir, detalle, venta.TotalCentavos, venta.Id);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Plazo tras imprimir un ticket para marcar «No salió de la impresora» (auditoría 2, A9-08).</summary>
    public static readonly TimeSpan PlazoSinImprimir = TimeSpan.FromMinutes(10);

    /// <summary>
    /// El ticket de una venta no salió y se dejó así («No imprimirlo» en la cola de la impresora de la caja): sigue sin salir y
    /// su primera impresión no pedirá motivo (<see cref="PrimeraImpresionAsync"/>). Solo si de verdad no salió otro (revisión
    /// del PR #133) y desde la caja que lo imprimió en los 10 minutos siguientes a esa impresión (auditoría 2, A9-08): si después de
    /// ese trabajo se registró otra impresión (se reimprimió, u otra caja la imprimió), si ya está marcada, si viene de otra caja o
    /// ya pasó el plazo, o si se canceló o se devolvió algo, no cambia nada. Cuando la pone, queda en la bitácora.
    /// </summary>
    /// <returns>Si la puso.</returns>
    public async Task<bool> TicketSinImprimirAsync(Guid ventaId, SolicitudTicketSinImprimir s, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        try
        {
            var venta = await db.Ventas.Include(v => v.Lineas).SingleOrDefaultAsync(v => v.Id == ventaId, ct)
                ?? throw new InvalidOperationException("La venta no existe.");
            if (venta.TicketSinImprimir || venta.TicketImpresiones > s.ImpresionesAntes || venta.Estado != EstadoVenta.Pagada
                || venta.Lineas.Any(l => l.CantidadDevuelta.EsPositiva))
                return false;
            var impresion = await UltimaImpresionDeTicketAsync(venta, ct);
            if (impresion is not { } ultima || ultima.CajaId != s.CajaId || Ahora - ultima.FechaUtc > PlazoSinImprimir)
                return false;
            venta.TicketSinImprimir = true;
            new ServicioControl(db).Registrar(venta.SucursalId, s.CajaId, s.UsuarioId, AccionControlada.Reimprimir,
                $"El ticket {venta.FolioTexto} no salió de la impresora y se dejó sin imprimir: su primera impresión no pedirá motivo", ventaId: venta.Id);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return true;
        }
        catch
        {
            db.ChangeTracker.Clear();
            throw;
        }
    }

    /// <summary>Cuál caja imprimió por última vez el ticket de esta venta (al cobrar, primera impresión o reimpresión) y cuándo.</summary>
    private async Task<(Guid? CajaId, DateTime FechaUtc)?> UltimaImpresionDeTicketAsync(Venta venta, CancellationToken ct)
    {
        if (venta.TicketImpresiones == 0)
            return venta.PagadaUtc is { } pagada ? (venta.CajaId, pagada) : null;
        var ultima = await db.Bitacora.AsNoTracking()
            .Where(b => b.VentaId == venta.Id && b.Accion == AccionControlada.Reimprimir
                && (b.Resultado == ResultadoBitacora.Hecho || b.Resultado == ResultadoBitacora.Autorizado)
                && (b.Detalle.StartsWith("Primera impresión") || b.Detalle.StartsWith("Reimpresión")))
            .OrderByDescending(b => b.FechaUtc)
            .ThenByDescending(b => b.Id)
            .Select(b => new { b.CajaId, b.FechaUtc })
            .FirstOrDefaultAsync(ct);
        return ultima is null ? null : (ultima.CajaId, ultima.FechaUtc);
    }

    /// <summary>Quien entró a la caja, con «Verificar transferencias», confirma que una llegó a la cuenta o la rechaza. Queda en la bitácora.</summary>
    public async Task<Cobro> VerificarTransferenciaAsync(Guid cobroId, Guid usuarioId, bool llego, CancellationToken ct = default)
    {
        var cobro = await db.Cobros.FindAsync([cobroId], ct) ?? throw new InvalidOperationException("El cobro no existe.");
        if (cobro.Forma != FormaPago.Transferencia)
            throw new InvalidOperationException("Solo se verifican transferencias.");
        if (cobro.Verificacion != Verificacion.PorVerificar)
            throw new InvalidOperationException("Esa transferencia ya se revisó.");
        var venta = await db.Ventas.FindAsync([cobro.VentaId], ct) ?? throw new InvalidOperationException("La venta no existe.");

        var control = new ServicioControl(db);
        await control.ExigirDeLaSesionAsync(usuarioId, venta.SucursalId, null, AccionControlada.VerificarTransferencia, ct);

        // Se vuelve a revisar dentro de la transacción, como la de un abono (auditoría 2, A13-03): otra caja pudo revisarla mientras tanto,
        // y entonces la segunda no pasa en lugar de dejar la bitácora con las dos cosas.
        await using var tx = await TransaccionPropiaAsync(ct);
        await db.Entry(cobro).ReloadAsync(ct);
        if (cobro.Verificacion != Verificacion.PorVerificar)
            throw new InvalidOperationException("Esa transferencia ya se revisó.");
        cobro.Verificacion = llego ? Verificacion.Verificada : Verificacion.Rechazada;
        cobro.VerificadoPorId = usuarioId;
        cobro.VerificadoUtc = Ahora;
        control.Registrar(venta.SucursalId, null, usuarioId, AccionControlada.VerificarTransferencia,
            $"{(llego ? "Verificó" : "Rechazó")} la transferencia del ticket {venta.FolioTexto}" + (cobro.Referencia is { } r ? $" (ref. {r})" : ""),
            cobro.MontoCentavos, venta.Id);
        await db.SaveChangesAsync(ct);
        if (tx is not null)
            await tx.CommitAsync(ct);
        return cobro;
    }

    /// <summary>Lo que lleva el turno hasta ahora, sin guardar un corte: la caja lo usa de base para su cuenta local.</summary>
    public async Task<Corte> ResumenAsync(Guid turnoId, CancellationToken ct = default)
    {
        var turno = await db.Turnos.FindAsync([turnoId], ct) ?? throw new InvalidOperationException("El turno no existe.");
        return CalculoCorte.Calcular(turno, await VentasAsync(turno.Id, ct), await MovimientosAsync(turno.Id, ct), TipoCorte.X, turno.CajeroId, Ahora,
            devoluciones: await DevolucionesAsync(turno.Id, ct), abonos: await AbonosAsync(turno.Id, ct));
    }

    /// <summary>
    /// El último folio usado en la serie de una caja (0 si todavía no vende), con el que sigue sin conexión: el de su letra en una secundaria;
    /// en la caja principal, el sin letra (si todavía no se usa, desde donde va a empezar: <see cref="SecuenciaDelFolioAsync"/>).
    /// </summary>
    public async Task<int> UltimoFolioAsync(Guid sucursalId, string serie, CancellationToken ct = default)
    {
        var nombre = NombreDeLaSecuencia(sucursalId, serie);
        var valor = await db.Secuencias.Where(s => s.Nombre == nombre).Select(s => (long?)s.Valor).FirstOrDefaultAsync(ct);
        return (int)(valor ?? (serie == Folios.SinLetra ? await InicioSinLetraAsync(sucursalId, ct) : 0));
    }

    // ── Lo que sube con la bandeja de una caja que estuvo sin conexión ──────────
    // Cada cosa trae el ID que le dio la caja: si ya está, no se vuelve a guardar.

    public async Task<Turno> TurnoDeContingenciaAsync(TurnoContingenciaDto t, CancellationToken ct = default)
    {
        if (await db.Turnos.FindAsync([t.Id], ct) is { } existente)
            return existente;
        var caja = await db.Cajas.FindAsync([t.CajaId], ct) ?? throw new InvalidOperationException("La caja no existe.");
        // Si es un celular, la ruta de la bandeja ya lo rechazó antes (ApiContingencia, con TipoDeEquipo).
        await using var tx = await TransaccionPropiaAsync(ct);
        if (await db.Turnos.FirstOrDefaultAsync(x => x.Id == t.Id, ct) is { } guardado)
            return guardado;
        if (await TurnoAbiertoAsync(t.CajaId, ct) is not null)
            throw new InvalidOperationException($"La {caja.Nombre} ya tiene otro turno abierto: hay que revisarlo.");
        var turno = new Turno
        {
            Id = t.Id, SucursalId = caja.SucursalId, CajaId = caja.Id, CajeroId = t.CajeroId, FondoCentavos = t.FondoCentavos,
            AbiertoUtc = t.AbiertoUtc, AbiertoEnContingencia = true,
        };
        db.Turnos.Add(turno);
        await db.SaveChangesAsync(ct);
        if (tx is not null)
            await tx.CommitAsync(ct);
        return turno;
    }

    /// <summary>Lo que se dice cuando la bandeja de un celular quiere abrir un turno.</summary>
    public static string UnCelularNoAbreTurnos(string caja) =>
        $"{caja} nunca ha abierto un turno ni ha dicho su impresora de tickets: un celular no abre turnos, tampoco sin conexión. Si es una caja de "
        + "Windows, que abra su turno con la caja principal a la vista.";

    /// <summary>
    /// Un F7 o F8 de la caja sin conexión. Como la venta, si su turno ya tiene corte Z se guarda fuera de ese corte. En
    /// el piloto también va a eleventa, como la que se hace en línea. Lo que con los permisos del servicio no habría pasado queda «Por
    /// revisar» (auditoría 2, A9-01: <see cref="RevisionDeLaBandeja.MovimientoAsync"/>).
    /// </summary>
    /// <remarks>
    /// Con el candado de escritura, y el turno y el Id como están en la base (auditoría 2, A3-51 y A3-54): si le hacen el corte Z a la vez
    /// entra al corte o queda fuera de él, nunca en ninguno de los dos; y si sube dos veces a la vez, se guarda una y la otra la encuentra.
    /// </remarks>
    public async Task<MovimientoCaja> MovimientoDeContingenciaAsync(Guid turnoId, MovimientoContingenciaDto m, CancellationToken ct = default, bool aEleventa = false)
    {
        if (await db.MovimientosCaja.FindAsync([m.Id], ct) is { } existente)
            return existente;
        await using var tx = await TransaccionPropiaAsync(ct);
        try
        {
            if (await db.MovimientosCaja.AsNoTracking().FirstOrDefaultAsync(x => x.Id == m.Id, ct) is { } guardado)
                return guardado;
            var turno = await TurnoPorIdAsync(turnoId, ct);
            await db.Entry(turno).ReloadAsync(ct);
            var movimiento = new MovimientoCaja
            {
                Id = m.Id, TurnoId = turno.Id, Tipo = m.Tipo, MontoCentavos = m.MontoCentavos, Motivo = m.Motivo.Trim(), UsuarioId = m.UsuarioId,
                FechaUtc = m.FechaUtc, EnContingencia = true, FueraDeCorteUtc = turno.Abierto ? null : Ahora,
            };
            db.MovimientosCaja.Add(movimiento);
            db.AperturasCajon.Add(new AperturaCajon { CajaId = turno.CajaId, TurnoId = turno.Id, UsuarioId = m.UsuarioId, Motivo = MotivoApertura.SinVenta, Nota = $"{m.Tipo}: {movimiento.Motivo}", FechaUtc = m.FechaUtc });
            if (!turno.Abierto)
            {
                var entrada = m.Tipo == TipoMovimientoCaja.Entrada;
                await AvisarFueraDeCorteAsync(turno, movimiento.Id,
                    $"La {(entrada ? "entrada" : "salida")} de efectivo de las {HoraMexico.ALocal(m.FechaUtc):HH:mm} por {AlertasTelegram.Dinero(m.MontoCentavos)} ({movimiento.Motivo})",
                    entrada ? m.MontoCentavos : -m.MontoCentavos, ct);
            }
            await new RevisionDeLaBandeja(db).MovimientoAsync(movimiento, turno, ct);
            await EncolarParaEleventaAsync(movimiento, aEleventa, ct);
            await db.SaveChangesAsync(ct);
            if (tx is not null)
                await tx.CommitAsync(ct);
            return movimiento;
        }
        catch
        {
            db.ChangeTracker.Clear();
            throw;
        }
    }

    /// <summary>
    /// Lo de una caja sin conexión que llegó cuando su turno ya tenía corte Z: se le avisa al dueño qué fue y cuánto
    /// efectivo movió que ese corte no tomó en cuenta. Quien llama guarda.
    /// </summary>
    /// <param name="efectivoCentavos">Lo que entró al cajón (negativo, lo que salió).</param>
    internal async Task AvisarFueraDeCorteAsync(Turno turno, Guid id, string que, long efectivoCentavos, CancellationToken ct)
    {
        var caja = await db.Cajas.FindAsync([turno.CajaId], ct);
        var cajero = await db.Usuarios.FindAsync([turno.CajeroId], ct);
        var efectivo = efectivoCentavos switch
        {
            > 0 => $"Al cajón entraron {AlertasTelegram.Dinero(efectivoCentavos)} que ese corte no esperaba: pueden explicar un sobrante.",
            < 0 => $"Del cajón salieron {AlertasTelegram.Dinero(-efectivoCentavos)} que ese corte no restó: pueden explicar un faltante.",
            _ => "No movió efectivo: el conteo de ese corte no cambia.",
        };
        AlertasTelegram.Avisar(db, turno.SucursalId, TipoAlerta.FueraDeCorte,
            $"{AlertasTelegram.Titulo(TipoAlerta.FueraDeCorte)} · {caja?.Nombre}\n"
            + $"{que} se hizo sin conexión en el turno de {cajero?.Nombre} y llegó cuando ese turno ya tenía su corte Z "
            + $"(de las {HoraMexico.ALocal(turno.CerradoUtc!.Value):HH:mm}). Se guardó con su turno; el corte no se cambió.\n{efectivo}",
            $"fuera-de-corte:{id}");
    }

    /// <summary>
    /// El corte Z que hizo la caja sin conexión. Se recalcula con lo que ya llegó (sus ventas suben antes que el corte)
    /// y con lo que se contó; si no cuadra con el ticket que imprimió la caja, aquí se ve. Una caja de antes del
    /// 2026-10-14 manda el conteo billete por billete: se acepta (nada se atora en la bandeja) y se guarda su total.
    /// </summary>
    /// <remarks>Como el corte Z en línea, dentro de una transacción desde antes de leer el turno (<see cref="CorteZAsync"/>).</remarks>
    public async Task<Corte> CorteZDeContingenciaAsync(Guid turnoId, CorteContingenciaDto c, CancellationToken ct = default)
    {
        await using var tx = await TransaccionPropiaAsync(ct);
        try
        {
            if (await db.Cortes.FindAsync([c.Id], ct) is { } existente)
                return existente;
            var turno = await TurnoAbiertoAlDiaAsync(turnoId, ct);
            var contado = c.ContadoCentavos
                ?? (c.Conteo is { } conteo ? Denominaciones.Total(conteo) : throw new ArgumentException("El corte sin conexión no trae lo que se contó."));
            // Su hora, entre la apertura del turno y ahora, y quien lo hizo, con los permisos del servicio (auditoría 2, A9-01): si no, «Por revisar».
            var cajero = await NombreAsync(turno.CajeroId, ct);
            var fecha = await new RevisionDeLaBandeja(db).CorteAsync(turno, c, cajero, ct);
            var corte = CalculoCorte.Calcular(turno, await VentasAsync(turno.Id, ct), await MovimientosAsync(turno.Id, ct), TipoCorte.Z, c.RealizadoPorId,
                fecha, contado, await DevolucionesAsync(turno.Id, ct), await AbonosAsync(turno.Id, ct));
            corte.Id = c.Id;
            corte.EnContingencia = true;
            turno.CerradoUtc = fecha;
            db.Bitacora.Add(new Bitacora
            {
                SucursalId = turno.SucursalId, CajaId = turno.CajaId, UsuarioId = c.RealizadoPorId, Accion = AccionControlada.CorteZ,
                Detalle = $"Corte del turno de {cajero} sin conexión: esperado {AlertasTelegram.Dinero(corte.EsperadoCentavos)}, "
                    + $"contado {AlertasTelegram.Dinero(corte.ContadoCentavos.GetValueOrDefault())}",
                MontoCentavos = corte.DiferenciaCentavos, Resultado = ResultadoBitacora.Hecho, FechaUtc = fecha, EnContingencia = true,
            });
            db.Cortes.Add(corte);
            await CerrarEnEleventaAsync(turno, ct);
            await db.SaveChangesAsync(ct);
            // Si era el último turno abierto de la sucursal y Telegram está configurado, sale el resumen del día.
            if (await AlertasTelegram.ResumenSiEsElUltimoAsync(db, corte, turno.SucursalId, ct))
                await db.SaveChangesAsync(ct);
            if (tx is not null)
                await tx.CommitAsync(ct);
            return corte;
        }
        catch
        {
            db.ChangeTracker.Clear();
            throw;
        }
    }

    /// <summary>
    /// La caja avisa el último folio que usó sin conexión: aunque una venta no haya subido, ese folio no se repite. Con
    /// <paramref name="serie"/>, la de ese folio, si es de esa caja (<see cref="SerieSinConexion"/>); sin ella (una caja de antes), la de la caja.
    /// </summary>
    public async Task FolioUsadoAsync(Guid cajaId, int folio, CancellationToken ct = default, string? serie = null)
    {
        var caja = await db.Cajas.FindAsync([cajaId], ct) ?? throw new InvalidOperationException("La caja no existe.");
        await AlcanzarFolioAsync(caja.SucursalId, SerieSinConexion(caja, serie), folio, ct);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// La serie de lo que <paramref name="caja"/> cobró sin conexión, según lo que dice la caja (<paramref name="dice"/>): la suya o, en la
    /// principal, <see cref="Folios.PrincipalSinConexion"/> (D7, 2026-12-03). Sin nada (una caja de antes), la de la caja: la principal de
    /// antes seguía el consecutivo sin letra. Otra que no es de la caja no se acepta.
    /// </summary>
    public static string SerieSinConexion(Caja caja, string? dice)
    {
        if (dice is null || dice == caja.Serie)
            return caja.Serie;
        if (dice == Folios.SinConexion(caja.Serie))
            return dice;
        throw new ArgumentException($"La serie {dice} no es la de {caja.Nombre}.");
    }

    /// <summary>
    /// La venta ya estaba (se cobró en línea y la caja no supo) y su ticket salió con el folio <paramref name="serie"/>-<paramref name="folio"/>
    /// de la caja (auditoría 2, A3-50): su nota lo dice, para que ese folio la encuentre (<see cref="ConFolioImpreso"/>), y la serie de la caja
    /// sigue después de él. Si ya lo decía, nada.
    /// </summary>
    public async Task FolioImpresoAsync(Guid ventaId, string serie, int folio, CancellationToken ct = default)
    {
        if (await db.Ventas.SingleOrDefaultAsync(v => v.Id == ventaId, ct) is not { } venta || !venta.AnotarFolioImpreso(serie, folio))
            return;
        await AlcanzarFolioAsync(venta.SucursalId, serie, folio, ct);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>La venta cuyo ticket salió con ese folio, otro que el suyo (<see cref="FolioImpresoAsync"/>): su nota empieza con él.</summary>
    public static System.Linq.Expressions.Expression<Func<Venta, bool>> ConFolioImpreso(string serie, int folio)
    {
        var aviso = NotaDelTicket.FolioImpreso(serie, folio);
        return v => v.Nota != null && v.Nota.StartsWith(aviso);
    }

    /// <summary>Si la caja usó folios sin conexión, la serie sigue después del más alto.</summary>
    private async Task AlcanzarFolioAsync(Guid sucursalId, string serie, int folio, CancellationToken ct)
    {
        var secuencia = await SecuenciaDelFolioAsync(sucursalId, serie, ct);
        secuencia.Valor = Math.Max(secuencia.Valor, folio);
    }

    private static string NombreDeLaSecuencia(Guid sucursalId, string serie) => $"folio:{sucursalId}:{serie}";

    /// <summary>
    /// La secuencia de los folios de esa serie. La de sin letra, la primera vez (al llegar los folios sin letra, 2026-11-22), empieza
    /// después del folio más alto que ya hubo en la sucursal, de cualquier serie, y del que una caja avisó que usó sin conexión: así
    /// «4812» nunca es a la vez un folio sin letra y uno de antes con letra, y buscarlo solo con el número da con uno.
    /// </summary>
    private async Task<Secuencia> SecuenciaDelFolioAsync(Guid sucursalId, string serie, CancellationToken ct)
    {
        var nombre = NombreDeLaSecuencia(sucursalId, serie);
        if (await db.Secuencias.FindAsync([nombre], ct) is { } secuencia)
            return secuencia;
        secuencia = new Secuencia { Nombre = nombre, Valor = serie == Folios.SinLetra ? await InicioSinLetraAsync(sucursalId, ct) : 0 };
        db.Secuencias.Add(secuencia);
        return secuencia;
    }

    /// <summary>
    /// Después de lo más alto que ya se usó en la sucursal (<see cref="SecuenciaDelFolioAsync"/>), también en eleventa: el último folio
    /// del historial que se importó (<see cref="UltimoFolioDelHistorialAsync"/>).
    /// </summary>
    private async Task<long> InicioSinLetraAsync(Guid sucursalId, CancellationToken ct)
    {
        var deVentas = await db.Ventas.Where(v => v.SucursalId == sucursalId && v.Folio != null).MaxAsync(v => v.Folio, ct) ?? 0;
        var prefijo = $"folio:{sucursalId}:";
        var avisados = await db.Secuencias.Where(s => s.Nombre.StartsWith(prefijo)).Select(s => (long?)s.Valor).MaxAsync(ct) ?? 0;
        return Math.Max(Math.Max(deVentas, avisados), await UltimoFolioDelHistorialAsync(sucursalId, ct) ?? 0);
    }

    // ── Los folios siguen a eleventa (2026-11-27, el ensayo de la matriz) ──────────
    // «El POS no puede generar el folio 2 porque actualmente ninguna sucursal empieza en 0» (el dueño): el consecutivo sin letra
    // sigue donde va eleventa (al importar, al arrancar, con cada lectura y con cada venta que llega allá) y nunca vuelve a dar un
    // número que eleventa ya usó. El puente escribe en eleventa la venta con ese mismo folio si está libre (EnvioEleventa).

    /// <summary>El origen de lo importado de eleventa (el de sus mapeos de importación).</summary>
    public const string DeEleventa = "eleventa";

    /// <summary>
    /// El folio más alto del historial que se importó de eleventa en la sucursal (los tickets traen su folio como texto); vacío si no
    /// hay historial.
    /// </summary>
    public async Task<int?> UltimoFolioDelHistorialAsync(Guid sucursalId, CancellationToken ct = default)
    {
        // Solo números: el más largo y, entre los del mismo largo, el mayor como texto, es el mayor.
        // Solo lo que vino de eleventa (su mapeo de importación), no un historial de otro lado (los datos ficticios de prueba). Desde los
        // mapeos, que se buscan por su origen; cada ticket, por su Id.
        var texto = await (from m in db.MapeosImportacion
                           join v in db.VentasHistoricas on m.IdNuevo equals v.Id
                           where m.Origen == DeEleventa && m.Entidad == nameof(VentaHistorica) && v.SucursalId == sucursalId
                               && v.FolioOrigen != "" && v.FolioOrigen.Length <= 9 && !EF.Functions.Glob(v.FolioOrigen, "*[^0-9]*")
                               && !v.FolioOrigen.StartsWith("0")
                           orderby v.FolioOrigen.Length descending, v.FolioOrigen descending
                           select v.FolioOrigen).FirstOrDefaultAsync(ct);
        return texto is null ? null : int.Parse(texto, System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// El consecutivo sin letra de la sucursal llega por lo menos a <paramref name="folio"/> (el último que usó eleventa); nunca baja.
    /// Guarda en el momento, sin pisar lo que un cobro haya avanzado a la par.
    /// </summary>
    public async Task SeguirAEleventaAsync(Guid sucursalId, int folio, CancellationToken ct = default)
    {
        // Directo en la base, sin pasar por lo que este contexto ya tiene cargado: no guarda nada más de quien llama.
        var nombre = NombreDeLaSecuencia(sucursalId, Folios.SinLetra);
        if (!await db.Secuencias.AnyAsync(s => s.Nombre == nombre, ct))
        {
            long inicio = Math.Max(await InicioSinLetraAsync(sucursalId, ct), folio);
            await db.Database.ExecuteSqlInterpolatedAsync($"INSERT OR IGNORE INTO Secuencias (Nombre, Valor) VALUES ({nombre}, {inicio})", ct);
        }
        await db.Secuencias.Where(s => s.Nombre == nombre && s.Valor < folio).ExecuteUpdateAsync(x => x.SetProperty(s => s.Valor, (long)folio), ct);
        // La primera vez: desde aquí la caja sigue a eleventa (<see cref="SigueAEleventaDesdeAsync"/>). No se mueve después.
        var desde = NombreDeDesdeQueSigue(sucursalId);
        await db.Database.ExecuteSqlInterpolatedAsync($"INSERT OR IGNORE INTO Secuencias (Nombre, Valor) VALUES ({desde}, {(long)folio})", ct);
    }

    /// <summary>
    /// El último folio de eleventa que vio la sucursal la primera vez que lo vio (la importación, una lectura o una venta que llegó); vacío
    /// si nunca. Lo que la caja dio después de ese momento va después de lo que eleventa tenía; lo de antes, no se sabe.
    /// </summary>
    public async Task<int?> SigueAEleventaDesdeAsync(Guid sucursalId, CancellationToken ct = default)
    {
        var desde = NombreDeDesdeQueSigue(sucursalId);
        return (int?)await db.Secuencias.Where(s => s.Nombre == desde).Select(s => (long?)s.Valor).FirstOrDefaultAsync(ct);
    }

    private static string NombreDeDesdeQueSigue(Guid sucursalId) => $"eleventa-desde:{sucursalId}";

    /// <summary>
    /// Al arrancar: cada sucursal sigue por lo menos después del historial de eleventa que se importó. Una base instalada antes de esto,
    /// con el consecutivo desde 1 (la principal de la matriz, 2026-11-27), se corrige sola.
    /// </summary>
    public async Task SeguirAlHistorialAsync(CancellationToken ct = default)
    {
        foreach (var sucursal in await db.Sucursales.Select(s => s.Id).ToListAsync(ct))
            if (await UltimoFolioDelHistorialAsync(sucursal, ct) is { } ultimo)
                await SeguirAEleventaAsync(sucursal, ultimo, ct);
    }

    /// <summary>
    /// Eleventa le dio a la venta otro folio que el suyo (el suyo ya lo había usado eleventa: otra caja cobró mientras tanto) y su ticket
    /// todavía no se imprime: toma el de eleventa, para que tenga uno solo. Si otra venta de aquí ya lo tiene, se queda con el suyo.
    /// </summary>
    public async Task<bool> TomarElFolioDeEleventaAsync(Venta venta, int folio, CancellationToken ct = default)
    {
        await SeguirAEleventaAsync(venta.SucursalId, folio, ct);
        if (venta.Serie != Folios.SinLetra || venta.Folio == folio
            || await db.Ventas.AnyAsync(v => v.SucursalId == venta.SucursalId && v.Serie == Folios.SinLetra && v.Folio == folio && v.Id != venta.Id, ct))
            return false;
        venta.TomarFolioDeEleventa(folio);
        await db.SaveChangesAsync(ct);
        return true;
    }

    private async Task<string> NombreAsync(Guid usuarioId, CancellationToken ct) =>
        await db.Usuarios.Where(u => u.Id == usuarioId).Select(u => u.Nombre).FirstOrDefaultAsync(ct) ?? "—";

    private async Task<Turno> TurnoPorIdAsync(Guid turnoId, CancellationToken ct) =>
        await db.Turnos.FindAsync([turnoId], ct) ?? throw new InvalidOperationException("El turno no existe.");

    private async Task<Turno> TurnoAbiertoPorIdAsync(Guid turnoId, CancellationToken ct)
    {
        var turno = await TurnoPorIdAsync(turnoId, ct);
        // Lo pudo cerrar otra caja o, en el piloto con eleventa, el corte de eleventa: se entra otra vez y se abre otro.
        return turno.Abierto ? turno : throw new InvalidOperationException("El turno ya está cerrado: cambia de usuario (Ctrl+U) para abrir otro.");
    }

    /// <summary>Lo que brinca la serie cuando un folio de una venta sin conexión ya está ocupado: más de lo que una caja vende en un apagón.</summary>
    private const int SaltoPorFolioOcupado = 1000;

    private async Task<int> SiguienteFolioAsync(Guid sucursalId, string serie, CancellationToken ct, int salto = 1)
    {
        var secuencia = await SecuenciaDelFolioAsync(sucursalId, serie, ct);
        secuencia.Valor += salto;
        return checked((int)secuencia.Valor);
    }

    /// <summary>El último costo de cada variante (el de <see cref="UltimoCostoAsync"/>), en una sola lectura.</summary>
    private Task<Dictionary<Guid, long>> UltimosCostosAsync(IReadOnlyCollection<Guid> variantes, CancellationToken ct) =>
        UltimosCostos.DeAsync(db, variantes, ct);

    /// <summary>
    /// El último costo de la variante (<see cref="UltimosCostos"/>: el de un proveedor o el de lo último agregado con «Agregar
    /// inventario», el más reciente); 0 si no tiene ninguno. Con él sale lo que no tiene existencia.
    /// </summary>
    internal async Task<long> UltimoCostoAsync(Guid varianteId, CancellationToken ct) => await UltimosCostos.DeAsync(db, varianteId, ct) ?? 0;

    private async Task<List<Venta>> VentasAsync(Guid turnoId, CancellationToken ct) =>
        await db.Ventas.Include(v => v.Cobros).Where(v => v.TurnoId == turnoId).ToListAsync(ct);

    private async Task<List<Devolucion>> DevolucionesAsync(Guid turnoId, CancellationToken ct) =>
        await db.Devoluciones.Where(d => d.TurnoId == turnoId).ToListAsync(ct);

    private async Task<List<MovimientoCaja>> MovimientosAsync(Guid turnoId, CancellationToken ct) =>
        await db.MovimientosCaja.Where(m => m.TurnoId == turnoId).ToListAsync(ct);

    /// <summary>Los abonos de clientes recibidos en el turno (el corte deja fuera los cancelados).</summary>
    private async Task<List<Abono>> AbonosAsync(Guid turnoId, CancellationToken ct) =>
        await db.Abonos.Where(a => a.TurnoId == turnoId).ToListAsync(ct);
}
