using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Impresiones.Contratos;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Clientes;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Control;
using PapeleriaPos.Nucleo.Turnos;
using PapeleriaPos.Nucleo.Ventas;

namespace PapeleriaPos.Datos;

/// <summary>Lo que el servicio sabe de una caja por su latido.</summary>
/// <param name="VistoUtc">La última vez que se supo de ella; vacío si no se ha sabido desde que arrancó el servicio.</param>
/// <param name="PorSubir">Lo que dijo en su último latido que tenía por subir de cuando estuvo sin conexión; vacío si no lo ha dicho (una caja de antes).</param>
/// <param name="ConError">Lo que no pudo subir y se queda en ella para revisarlo.</param>
/// <param name="BandejaUtc">Cuándo dijo <paramref name="PorSubir"/>: si dejó de decirlo (se apagó o perdió la conexión), ya no se sabe.</param>
public sealed record PresenciaDeCaja(DateTime? VistoUtc, int? PorSubir, int? ConError, DateTime? BandejaUtc = null);

/// <summary>Un ticket leído en eleventa para el cuadre del corte del día (auditoría 2, A11-56).</summary>
/// <param name="Id"><c>VENTATICKETS.ID</c>.</param>
/// <param name="Folio"><c>VENTATICKETS.FOLIO</c>.</param>
/// <param name="TotalCentavos">Total en centavos (<c>VENTATICKETS.TOTAL</c>).</param>
/// <param name="Cancelado"><c>ESTA_CANCELADO = 't'</c>.</param>
/// <param name="MarcaLocal"><c>CREADO_EN</c> en hora local de la tienda.</param>
public sealed record TicketEnEleventaParaCuadre(int Id, int? Folio, long TotalCentavos, bool Cancelado, DateTime? MarcaLocal);

/// <summary>Resultado de consultar eleventa para el cuadre del corte del día.</summary>
/// <param name="Tickets">Tickets encontrados por <c>VENTATICKETS.ID</c>; vacío si no se consultó.</param>
/// <param name="Error">Motivo si no se pudo consultar eleventa; vacío si respondió bien.</param>
/// <param name="PuenteEscribiendo">Si esta PC tiene encendido el envío del puente a eleventa.</param>
public sealed record LecturaCuadreEleventa(
    IReadOnlyDictionary<int, TicketEnEleventaParaCuadre> Tickets,
    string? Error = null,
    bool PuenteEscribiendo = false);

/// <summary>
/// Consulta opcional a eleventa para el cuadre de punta a punta del corte del día (auditoría 2, A11-56).
/// Sin ella (en pruebas sin Firebird o desde la réplica del central), el corte arma el cuadre con la base local o lo deja sin consultar.
/// </summary>
public interface IConsultaCuadreEleventa
{
    bool PuenteEscribiendo { get; }
    Task<LecturaCuadreEleventa> LeerTicketsAsync(IReadOnlyCollection<int> ticketIds, CancellationToken ct = default);
}

/// <summary>
/// El corte del día (entrega 6, docs/propuesta-interfaz.md «Corte», 2026-10-14): todas las cajas y turnos de la
/// sucursal en un día, para quien tiene «ver y cerrar el corte del día». Los turnos del día son los que tocan ese día:
/// los que se abrieron, los que se cerraron (uno olvidado de ayer que se corta hoy entra hoy, con su diferencia) y los que
/// siguen abiertos; y el de una venta cobrada ese día que subió tarde (sin conexión, con la hora en que se cobró) después de
/// que su turno se cerró, en otro día: cuenta lo que vendió este día, sin su corte (revisión del PR #131, 2026-10-22). Lo
/// vendido, las formas de pago, las salidas, lo fiado, los abonos y las impresiones son lo de esos turnos que pasó ese día,
/// como en el resumen de Telegram y en los reportes de ventas (lo vendido, por la hora en que se cobró): un turno que viene
/// de otro día cuenta aquí solo lo de hoy (el de la caja 2 en el piloto suma días: si no, «Vendido hoy» diría lo de todo el
/// piloto). Las devoluciones son todas las de la
/// sucursal ese día, como en el resumen: una hecha en eleventa de un ticket de la caja 2 va en el turno de esa venta, que
/// pudo cerrarse antes (2026-10-17). Lo esperado, lo contado y la diferencia de un turno son los de todo el turno, como en
/// su corte, y van en el día en que se cortó: el día en que se abrió no los repite (2026-10-17).
/// <para>
/// «Cerrar el día» se puede cuando no queda ningún turno abierto ni nada por subir de otra caja. Lo que una caja tiene
/// por subir solo se sabe por su latido (<see cref="PresenciaDeCaja"/>), cada 5 segundos: de una caja sin conexión, o que
/// dejó de avisar, no se sabe; el corte lo dice como aviso y no detiene el cierre (si se apagó al terminar el día, no se
/// podría cerrar). El cierre queda en la bitácora (sin tabla nueva) y manda el resumen del día por Telegram, el mismo que
/// sale con el último corte Z: si ya salió con algún corte del día, no se manda dos veces.
/// </para>
/// <para>
/// Como el de eleventa (2026-10-17, docs/paridad-eleventa.md): se ve el de otro día (solo para verlo e imprimirlo; «Cerrar
/// el día» es el de hoy), lleva lo vendido por departamento (<see cref="VentasPorDepartamentoDto"/>) y, para quien tiene «Ver
/// costos, utilidad y margen», la utilidad del día y la de cada departamento (<see cref="UtilidadDelDiaDto"/>); y, a la hora
/// de cierre de la tienda, se le recuerda cerrarlo a quien lo cierra (<see cref="RecordatorioAsync"/>).
/// </para>
/// </summary>
public sealed class RegistroCorteDelDia(PosDbContext db)
{
    /// <summary>
    /// Lo que una caja dijo en su latido que tiene por subir detiene el cierre mientras lo siga diciendo (cada 5 s). Si
    /// dejó de avisar (se apagó justo después, o perdió la conexión), ya no se sabe: solo se avisa.
    /// </summary>
    public static readonly TimeSpan VigenciaBandeja = TimeSpan.FromMinutes(1);

    /// <summary>Al pedir el corte de un día que todavía no llega.</summary>
    public const string TodaviaNoLlega = "Ese día todavía no llega: el corte del día es el de hoy o el de un día que ya pasó.";

    /// <summary>Al querer cerrar otro día: el de un día que ya pasó solo se ve y se imprime.</summary>
    public const string SoloHoySeCierra = "Solo se cierra el día de hoy: el de un día que ya pasó solo se ve y se imprime.";

    private DateTime Ahora => db.Reloj.GetUtcNow().UtcDateTime;

    /// <summary>Hoy en la tienda (hora de México).</summary>
    public DateOnly Hoy => DateOnly.FromDateTime(HoraMexico.ALocal(Ahora));

    /// <param name="fecha">Hoy o un día que ya pasó: el de otro día solo se ve (no dice qué falta para cerrarlo ni lo detiene).</param>
    /// <param name="presencias">Lo que se sabe del latido de cada caja (por su ID).</param>
    /// <param name="piloto">El piloto con eleventa: el turno de esta caja no se cierra aquí, así que lo esperado de un turno abierto (que suma días) no se enseña.</param>
    /// <param name="porDepartamento">Con lo vendido por departamento (lo ve todo el que ve el corte del día, como en eleventa).</param>
    /// <param name="conUtilidad">
    /// Con la utilidad del día y el costo de cada departamento (y lo vendido por departamento): solo para quien tiene «Ver
    /// costos, utilidad y margen».
    /// </param>
    /// <param name="eleventa">
    /// Consulta opcional a eleventa (auditoría 2, A11-56): vacía sin Firebird o desde la réplica del central.
    /// </param>
    /// <param name="conCuadreEleventa">
    /// Si arma el cuadre local del puente con eleventa (lee <c>EnviosAEleventa</c>, que no sube al central). Se apaga desde
    /// <see cref="Central.DiasDelCuadre"/> y la consola del central, que corren sobre la réplica y no lo usan en las partidas.
    /// </param>
    public async Task<CorteDelDiaDto> ArmarAsync(
        Guid sucursalId, DateOnly fecha, IReadOnlyDictionary<Guid, PresenciaDeCaja> presencias, bool piloto = false, bool porDepartamento = false,
        bool conUtilidad = false, CancellationToken ct = default, IConsultaCuadreEleventa? eleventa = null, bool conCuadreEleventa = true)
    {
        var (desde, hasta) = Rango(fecha);
        var ahora = Ahora;
        var deOtroDia = fecha < Hoy;
        // Los que tocan el día (se abrieron, se cerraron o siguen abiertos en él) y los de lo que se cobró ese día: una venta
        // sin conexión sube con la hora en que se cobró, aunque su turno se haya cerrado antes, en otro día. Así lo vendido del
        // día es lo cobrado ese día en la sucursal, como en los reportes de ventas y en el resumen del día.
        var cobradasEseDia = db.Ventas.Where(v => v.SucursalId == sucursalId && v.Estado == EstadoVenta.Pagada && v.PagadaUtc >= desde && v.PagadaUtc < hasta)
            .Select(v => v.TurnoId);
        var turnos = await db.Turnos.AsNoTracking()
            .Where(t => t.SucursalId == sucursalId
                && ((t.AbiertoUtc < hasta && (t.CerradoUtc == null || t.CerradoUtc >= desde)) || cobradasEseDia.Contains(t.Id)))
            .OrderBy(t => t.AbiertoUtc).ToListAsync(ct);
        var ids = turnos.Select(t => t.Id).ToList();
        var ventas = await db.Ventas.AsNoTracking().Include(v => v.Lineas).Include(v => v.Cobros).Where(v => ids.Contains(v.TurnoId)).AsSplitQuery().ToListAsync(ct);
        // Las canceladas (2026-10-22) no cuentan: eran equivocadas.
        var movimientos = await db.MovimientosCaja.AsNoTracking().Where(m => ids.Contains(m.TurnoId) && m.CanceladoUtc == null).OrderBy(m => m.FechaUtc)
            .ToListAsync(ct);
        // Las de los turnos, para el efectivo que se espera de cada uno (solo lo que salió de su caja).
        var devoluciones = await db.Devoluciones.AsNoTracking().Where(d => ids.Contains(d.TurnoId)).ToListAsync(ct);
        var abonos = await db.Abonos.AsNoTracking().Where(a => ids.Contains(a.TurnoId)).ToListAsync(ct);
        var cortes = (await db.Cortes.AsNoTracking().Where(c => c.Tipo == TipoCorte.Z && ids.Contains(c.TurnoId)).ToListAsync(ct))
            .GroupBy(c => c.TurnoId).ToDictionary(g => g.Key, g => g.MaxBy(c => c.FechaUtc)!);
        var cajas = await db.Cajas.AsNoTracking().Where(c => c.SucursalId == sucursalId).ToListAsync(ct);
        var nombreCaja = cajas.ToDictionary(c => c.Id, c => c.Nombre);
        var nombres = await db.Usuarios.AsNoTracking().ToDictionaryAsync(u => u.Id, u => u.Nombre, ct);

        // Lo que pasó ese día (de un turno que viene de otro día, solo lo de hoy); lo esperado se calcula con todo el turno.
        bool DelDia(DateTime fechaUtc) => fechaUtc >= desde && fechaUtc < hasta;
        var vigentesDelDia = ventas.Where(v => v.Estado == EstadoVenta.Pagada && v.PagadaUtc is { } pagada && DelDia(pagada)).ToList();
        var movimientosDelDia = movimientos.Where(m => DelDia(m.FechaUtc)).ToList();
        // Lo devuelto ese día en la sucursal, sea del turno que sea: una devolución que se hizo en eleventa de un ticket de la
        // caja 2 se guarda en el turno de esa venta, que pudo cerrarse antes (el piloto), y aun así es de este día y se resta de
        // lo vendido de este día. No cambia el efectivo de ningún turno: ese sale de las devoluciones de cada uno.
        var devolucionesDelDia = await db.Devoluciones.AsNoTracking()
            .Where(d => d.SucursalId == sucursalId && d.FechaUtc >= desde && d.FechaUtc < hasta).ToListAsync(ct);
        var abonosDelDia = abonos.Where(a => DelDia(a.FechaUtc)).ToList();

        var filas = turnos.Select(t =>
        {
            var vigentes = vigentesDelDia.Where(v => v.TurnoId == t.Id).ToList();
            var cobros = vigentes.SelectMany(v => v.Cobros).ToList();
            long? esperado = null, contado = null, diferencia = null;
            var enContingencia = t.AbiertoEnContingencia;
            // Su corte va en el día en que se hizo: el de un turno que se cortó otro día (después, o antes y aquí está por una
            // venta que subió tarde) no entra en este (su diferencia se contaría dos veces), y aquí se ve como cerrado ese otro día.
            if (cortes.TryGetValue(t.Id, out var z) && z.FechaUtc >= desde && z.FechaUtc < hasta)
            {
                // Lo que dijo su corte: lo que llegó después de él (sin conexión) no lo cambia.
                (esperado, contado, diferencia) = (z.EsperadoCentavos, z.ContadoCentavos, z.DiferenciaCentavos);
                enContingencia |= z.EnContingencia;
            }
            // Lo esperado de un turno abierto es el de ahora: en el de un día que ya pasó no dice nada de ese día.
            else if (t.Abierto && !piloto && !deOtroDia)
            {
                esperado = CalculoCorte.Calcular(t, ventas, movimientos, TipoCorte.X, t.CajeroId, ahora, devoluciones: devoluciones, abonos: abonos)
                    .EsperadoCentavos;
            }
            return new TurnoDelDiaDto(t.Id, t.CajaId, nombreCaja.GetValueOrDefault(t.CajaId, "Caja"), nombres.GetValueOrDefault(t.CajeroId, "—"),
                HoraMexico.ALocal(t.AbiertoUtc), t.CerradoUtc is { } cerrado ? HoraMexico.ALocal(cerrado) : null, vigentes.Count,
                vigentes.Sum(v => v.TotalCentavos), Forma(cobros, FormaPago.Tarjeta), Forma(cobros, FormaPago.Transferencia), esperado, contado, diferencia,
                enContingencia);
        }).ToList();

        var cobrosDelDia = vigentesDelDia.SelectMany(v => v.Cobros).ToList();
        // Las transferencias rechazadas cuentan el día en que se rechazaron (auditoría 2, A13-05), de ventas y abonos de cualquier día: el día
        // de la venta o del abono ya se cortó y no cambia (un abono rechazado sigue en «Abonos» de su día), y el de hoy dice lo que no llegó.
        var abonosRechazados = await db.Abonos.AsNoTracking()
            .Where(a => a.SucursalId == sucursalId && a.Tipo == TipoAbono.Abono && a.CanceladoUtc == null && a.Forma == FormaPago.Transferencia
                && a.Verificacion == Verificacion.Rechazada && a.VerificadoUtc >= desde && a.VerificadoUtc < hasta)
            .ToListAsync(ct);
        var deClientes = abonosDelDia.Where(a => a.Tipo == TipoAbono.Abono && a.CanceladoUtc == null).ToList();
        var cobrosRechazados = await (from c in db.Cobros.AsNoTracking()
                                      join v in db.Ventas on c.VentaId equals v.Id
                                      where v.SucursalId == sucursalId && v.Estado == EstadoVenta.Pagada && c.Forma == FormaPago.Transferencia
                                          && c.Verificacion == Verificacion.Rechazada && c.VerificadoUtc >= desde && c.VerificadoUtc < hasta
                                      select c).ToListAsync(ct);
        var porVerificar = cobrosDelDia.Count(c => c.Forma == FormaPago.Transferencia && c.Verificacion == Verificacion.PorVerificar)
            + deClientes.Count(a => a.Forma == FormaPago.Transferencia && a.Verificacion == Verificacion.PorVerificar);
        // El motivo de una salida se escribe libre: las que dicen lo mismo (sin importar mayúsculas ni espacios) van juntas.
        var salidas = movimientosDelDia.Where(m => m.Tipo == TipoMovimientoCaja.Salida)
            .GroupBy(m => string.Join(' ', m.Motivo.Split(' ', StringSplitOptions.RemoveEmptyEntries)).ToLowerInvariant())
            .Select(g => new SalidaDelDiaDto(g.First().Motivo.Trim(), g.Count(), g.Sum(m => m.MontoCentavos)))
            .OrderByDescending(s => s.MontoCentavos).ToList();
        var canceladas = devolucionesDelDia.Where(d => d.EsCancelacion).ToList();
        var devueltas = devolucionesDelDia.Where(d => !d.EsCancelacion).ToList();

        // Lo que falta para cerrar y los avisos son de hoy: de un día que ya pasó solo se ve lo que pasó (no se cierra).
        List<string> porQueNo = [], avisos = [];
        bool hayAbiertos;
        if (deOtroDia)
            hayAbiertos = turnos.Any(t => t.Abierto);
        else
        {
            var abiertos = await db.Turnos.AsNoTracking().Where(t => t.SucursalId == sucursalId && t.CerradoUtc == null).OrderBy(t => t.AbiertoUtc).ToListAsync(ct);
            // Las cajas que alguna vez abrieron un turno: de una que nunca lo ha abierto (el celular dado de alta como caja, que solo
            // consulta el catálogo) no importa si se sabe de ella (2026-11-08).
            var conTurnos = (await db.Turnos.AsNoTracking().Where(t => t.SucursalId == sucursalId).Select(t => t.CajaId).Distinct().ToListAsync(ct)).ToHashSet();
            (porQueNo, avisos) = Revisar(abiertos, cajas, conTurnos, presencias, nombres, ahora, AlertasTelegram.Configuracion(db, sucursalId).MinutosSinConexion);
            hayAbiertos = abiertos.Count > 0;
        }
        // Los turnos que trabajaron más de 15 minutos por la bandeja con la caja principal a la vista (auditoría 2, 2G), también en un día que ya
        // pasó: lo dice la marca de cada uno, que ya está en «Para revisar».
        avisos.AddRange(await MarcaDeLaBandeja.AvisosAsync(db, turnos, ct));

        var cierre = await UltimoCierreAsync(sucursalId, desde, hasta, ct);
        var hayCierre = SigueCerrado(cierre, hayAbiertos, turnos.Select(t => t.AbiertoUtc));
        var vendidoCentavos = vigentesDelDia.Sum(v => v.TotalCentavos);
        var efectivoCentavos = Forma(cobrosDelDia, FormaPago.Efectivo);
        var tarjetaCentavos = Forma(cobrosDelDia, FormaPago.Tarjeta);
        var transferenciaCentavos = Forma(cobrosDelDia, FormaPago.Transferencia);
        var fiadoCentavos = Forma(cobrosDelDia, FormaPago.Credito);
        var entradasCentavos = movimientosDelDia.Where(m => m.Tipo == TipoMovimientoCaja.Entrada).Sum(m => m.MontoCentavos);
        var devolucionesCentavos = devueltas.Sum(d => d.TotalCentavos);
        var cancelacionesCentavos = canceladas.Sum(d => d.TotalCentavos);
        var abonosCentavos = deClientes.Sum(a => a.Forma == FormaPago.Efectivo ? a.MontoCentavos + a.RedondeoCentavos : a.MontoCentavos);
        var impresionesCentavos = vigentesDelDia.SelectMany(v => v.Lineas).Where(l => l.EsImpresiones).Sum(l => l.ImporteCentavos);
        var redondeoCentavos = vigentesDelDia.Sum(v => v.RedondeoCentavos);

        string? cambioAlCerrar = null;
        if (hayCierre && cierre is not null)
        {
            var contenido = await db.DetallesBitacora.AsNoTracking()
                .Where(d => d.BitacoraId == cierre.Id && d.Tipo == DetalleBitacora.CierreDelDia)
                .Select(d => d.Contenido)
                .FirstOrDefaultAsync(ct);
            if (contenido is not null)
            {
                var actual = SnapshotDelDia(
                    vigentesDelDia.Count, vendidoCentavos, efectivoCentavos, tarjetaCentavos, transferenciaCentavos, fiadoCentavos,
                    entradasCentavos, salidas.Sum(s => s.Veces), salidas.Sum(s => s.MontoCentavos),
                    devueltas.Count, devolucionesCentavos, canceladas.Count, cancelacionesCentavos,
                    deClientes.Count, abonosCentavos, impresionesCentavos, redondeoCentavos,
                    filas.Count, filas.Sum(t => t.ContadoCentavos ?? 0), filas.Sum(t => t.DiferenciaCentavos ?? 0));
                cambioAlCerrar = CompararAlCerrar(contenido, actual);
            }
        }

        var cerrado = hayCierre
            ? new CierreDelDiaDto(HoraMexico.ALocal(cierre!.FechaUtc), cierre.UsuarioId is { } quien ? nombres.GetValueOrDefault(quien, "—") : "—",
                CambioAlCerrar: cambioAlCerrar)
            : null;
        var integridadBitacora = CadenaBitacora.Verificar(await db.Bitacora.AsNoTracking().ToListAsync(ct)).Mensaje;

        VentasPorDepartamentoDto? ventasPorDepartamento = null;
        UtilidadDelDiaDto? utilidad = null;
        if (porDepartamento || conUtilidad)
            (ventasPorDepartamento, utilidad) = await PorDepartamentoAsync(vigentesDelDia, devueltas, conUtilidad, ct);
        var cobradoEnEleventa = await CobradoEnEleventaAsync(sucursalId, desde, hasta, piloto, ct);
        var cuadreConEleventa = conCuadreEleventa
            ? await CuadreConEleventaAsync(
                sucursalId, desde, hasta, ids, movimientosDelDia, devolucionesDelDia, piloto, deOtroDia, eleventa, ct)
            : null;
        return new CorteDelDiaDto(fecha, filas, vendidoCentavos, vigentesDelDia.Count, efectivoCentavos,
            tarjetaCentavos, transferenciaCentavos, fiadoCentavos, porVerificar, salidas,
            entradasCentavos,
            devueltas.Count, devolucionesCentavos, canceladas.Count, cancelacionesCentavos,
            // Lo que entró por abonos: en efectivo con su redondeo, como en el corte y en el resumen.
            deClientes.Count, abonosCentavos,
            impresionesCentavos,
            porQueNo, avisos, piloto, cerrado, utilidad, deOtroDia, ventasPorDepartamento,
            cobrosRechazados.Count + abonosRechazados.Count, cobrosRechazados.Sum(c => c.MontoCentavos) + abonosRechazados.Sum(a => a.MontoCentavos),
            await CopiasAsync(sucursalId, desde, hasta, deOtroDia, ct),
            redondeoCentavos,
            integridadBitacora,
            cobradoEnEleventa,
            cuadreConEleventa);
    }

    private const int GrupoConsulta = 500;

    /// <summary>
    /// Lo cobrado directo en eleventa ese día (auditoría 2, A9-56), desde el historial de eleventa ya guardado en la base
    /// (que excluye las ventas del POS mandadas por el puente). Reutilizable también sobre la réplica del central.
    /// </summary>
    private async Task<CobradoEnEleventaDto?> CobradoEnEleventaAsync(
        Guid sucursalId, DateTime desde, DateTime hasta, bool piloto, CancellationToken ct)
    {
        var marca = await db.HistorialesDeEleventa.AsNoTracking().FirstOrDefaultAsync(h => h.SucursalId == sucursalId, ct);
        DateTime recDesde, recHasta;
        DateTime? desdeLocal = null, hastaLocal = null;
        if (marca is not null)
        {
            recDesde = !marca.LlegoAlInicio && marca.CompletoDesdeUtc > desde ? marca.CompletoDesdeUtc : desde;
            recHasta = marca.HastaUtc < hasta ? marca.HastaUtc : hasta;
            if (recDesde >= recHasta)
                return null;
            if (!marca.LlegoAlInicio && marca.CompletoDesdeUtc > desde)
                desdeLocal = HoraMexico.ALocal(recDesde);
            if (marca.HastaUtc < hasta)
                hastaLocal = HoraMexico.ALocal(recHasta);
        }
        else if (piloto)
        {
            return null;
        }
        else
        {
            (recDesde, recHasta) = (desde, hasta);
        }

        var historicas = await db.VentasHistoricas.AsNoTracking()
            .Where(h => h.SucursalId == sucursalId && !h.Cancelada && h.FechaUtc >= recDesde && h.FechaUtc < recHasta)
            .Select(h => new { h.Id, h.TotalCentavos })
            .ToListAsync(ct);

        if (historicas.Count > 0)
        {
            // Seguro extra: si algún ticket histórico compartiera origen con una venta del puente o anotada a mano, no se cuenta dos veces.
            var mapeosHistoricos = new List<(string IdOrigen, Guid IdNuevo)>();
            foreach (var grupo in historicas.Select(h => h.Id).Chunk(GrupoConsulta))
            {
                var parte = await db.MapeosImportacion.AsNoTracking()
                    .Where(m => m.Origen == "eleventa" && m.Entidad == nameof(Nucleo.Historico.VentaHistorica) && grupo.Contains(m.IdNuevo))
                    .Select(m => new { m.IdOrigen, m.IdNuevo })
                    .ToListAsync(ct);
                mapeosHistoricos.AddRange(parte.Select(p => (p.IdOrigen, p.IdNuevo)));
            }
            if (mapeosHistoricos.Count > 0)
            {
                var origenesPuente = new HashSet<string>(StringComparer.Ordinal);
                foreach (var grupo in mapeosHistoricos.Select(m => m.IdOrigen).Distinct().Chunk(GrupoConsulta))
                {
                    origenesPuente.UnionWith(await db.MapeosImportacion.AsNoTracking()
                        .Where(m => m.Origen == "eleventa" && (m.Entidad == nameof(Venta) || m.Entidad == "VentaAnotadaAMano") && grupo.Contains(m.IdOrigen))
                        .Select(m => m.IdOrigen)
                        .ToListAsync(ct));
                }
                if (origenesPuente.Count > 0)
                {
                    var excluidas = mapeosHistoricos.Where(m => origenesPuente.Contains(m.IdOrigen)).Select(m => m.IdNuevo).ToHashSet();
                    historicas = historicas.Where(h => !excluidas.Contains(h.Id)).ToList();
                }
            }
        }

        if (marca is null && historicas.Count == 0)
            return null;

        return new CobradoEnEleventaDto(historicas.Count, historicas.Sum(h => h.TotalCentavos), hastaLocal, desdeLocal);
    }

    /// <summary>
    /// Cuadre de punta a punta del día entre lo cobrado/enviado por el POS y lo registrado en eleventa (auditoría 2, A11-56).
    /// Nunca bloquea el corte del día ni falla cuando no hay conexión a Firebird (o al correr sobre la réplica del central).
    /// </summary>
    private async Task<CuadreConEleventaDto?> CuadreConEleventaAsync(
        Guid sucursalId, DateTime desde, DateTime hasta, List<Guid> turnoIds,
        List<MovimientoCaja> movimientosDelDia, List<Devolucion> devolucionesDelDia,
        bool piloto, bool deOtroDia, IConsultaCuadreEleventa? eleventa, CancellationToken ct)
    {
        var ventasDia = await db.Ventas.AsNoTracking()
            .Where(v => v.SucursalId == sucursalId && v.PagadaUtc >= desde && v.PagadaUtc < hasta
                && (v.Estado == EstadoVenta.Pagada || v.Estado == EstadoVenta.Cancelada))
            .Select(v => new { v.Id, v.Estado, v.CreadaUtc, v.TotalCentavos, v.RedondeoCentavos })
            .ToListAsync(ct);

        var enviosVenta = new Dictionary<Guid, EnvioAEleventa>();
        foreach (var grupo in ventasDia.Select(v => v.Id).Chunk(GrupoConsulta))
        {
            foreach (var e in await db.EnviosAEleventa.AsNoTracking()
                .Where(e => e.Tipo == TipoEnvioEleventa.Venta && e.VentaId != null && grupo.Contains(e.VentaId.Value))
                .ToListAsync(ct))
                enviosVenta.TryAdd(e.VentaId!.Value, e);
        }

        // Otras operaciones del día que también van por la bandeja (devoluciones, cancelaciones, movimientos).
        var otrosEnviosDia = new List<EnvioAEleventa>();
        foreach (var grupo in devolucionesDelDia.Select(d => d.Id).Chunk(GrupoConsulta))
        {
            otrosEnviosDia.AddRange(await db.EnviosAEleventa.AsNoTracking()
                .Where(e => (e.Tipo == TipoEnvioEleventa.Devolucion || e.Tipo == TipoEnvioEleventa.Cancelacion)
                    && e.DevolucionId != null && grupo.Contains(e.DevolucionId.Value))
                .ToListAsync(ct));
        }
        foreach (var grupo in movimientosDelDia.Select(m => m.Id).Chunk(GrupoConsulta))
        {
            otrosEnviosDia.AddRange(await db.EnviosAEleventa.AsNoTracking()
                .Where(e => e.Tipo == TipoEnvioEleventa.MovimientoDeCaja && e.MovimientoId != null && grupo.Contains(e.MovimientoId.Value))
                .ToListAsync(ct));
        }
        var idaIds = await db.Set<DevolucionDeEleventa>().AsNoTracking()
            .Where(d => d.SucursalId == sucursalId && d.FechaUtc >= desde && d.FechaUtc < hasta)
            .Select(d => d.Id)
            .ToListAsync(ct);
        foreach (var grupo in idaIds.Chunk(GrupoConsulta))
        {
            otrosEnviosDia.AddRange(await db.EnviosAEleventa.AsNoTracking()
                .Where(e => e.Tipo == TipoEnvioEleventa.DevolucionDeEleventa && e.DevolucionDeEleventaId != null && grupo.Contains(e.DevolucionDeEleventaId.Value))
                .ToListAsync(ct));
        }

        var hayTurnoEleventa = turnoIds.Count > 0 && await db.Set<TurnoEnEleventa>().AsNoTracking().AnyAsync(t => turnoIds.Contains(t.TurnoId), ct);
        var puenteEnElDia = piloto || eleventa?.PuenteEscribiendo == true || enviosVenta.Count > 0 || otrosEnviosDia.Count > 0 || hayTurnoEleventa;
        if (!puenteEnElDia)
            return null;

        // Devoluciones y cancelaciones de las ventas del día (incluso hechas después), para saber lo esperado en eleventa.
        var devolucionesDeVentas = new List<Devolucion>();
        foreach (var grupo in ventasDia.Select(v => v.Id).Chunk(GrupoConsulta))
        {
            devolucionesDeVentas.AddRange(await db.Devoluciones.AsNoTracking()
                .Where(d => grupo.Contains(d.VentaId))
                .ToListAsync(ct));
        }
        var enviosPorDevolucion = new Dictionary<Guid, EnvioAEleventa>();
        foreach (var grupo in devolucionesDeVentas.Select(d => d.Id).Chunk(GrupoConsulta))
        {
            foreach (var e in await db.EnviosAEleventa.AsNoTracking()
                .Where(e => (e.Tipo == TipoEnvioEleventa.Devolucion || e.Tipo == TipoEnvioEleventa.Cancelacion)
                    && e.DevolucionId != null && grupo.Contains(e.DevolucionId.Value))
                .ToListAsync(ct))
                enviosPorDevolucion.TryAdd(e.DevolucionId!.Value, e);
        }
        var vueltasPorDevolucion = new HashSet<Guid>();
        foreach (var grupo in devolucionesDeVentas.Select(d => d.Id).Chunk(GrupoConsulta))
        {
            vueltasPorDevolucion.UnionWith(await db.Set<DevolucionDesdeEleventa>().AsNoTracking()
                .Where(v => v.DevolucionId != null && grupo.Contains(v.DevolucionId.Value))
                .Select(v => v.DevolucionId!.Value)
                .ToListAsync(ct));
        }
        var vueltasPorRevisar = await db.Set<DevolucionDesdeEleventa>().AsNoTracking()
            .Where(v => v.PorRevisar != null && v.RevisadaUtc == null && v.DevueltaUtc >= desde && v.DevueltaUtc < hasta
                && db.Ventas.Any(vn => vn.Id == v.VentaId && vn.SucursalId == sucursalId))
            .CountAsync(ct);

        var aManoSinDecidir = new HashSet<Guid>();
        foreach (var grupo in ventasDia.Select(v => v.Id).Chunk(GrupoConsulta))
        {
            aManoSinDecidir.UnionWith(await db.MapeosImportacion.AsNoTracking()
                .Where(m => m.Origen == "eleventa" && m.Entidad == "VentaAnotadaAManoSinDecidir" && grupo.Contains(m.IdNuevo))
                .Select(m => m.IdNuevo)
                .ToListAsync(ct));
        }

        var devsPorVenta = devolucionesDeVentas.ToLookup(d => d.VentaId);
        var enviadas = 0;
        var pendientes = otrosEnviosDia.Count(e => e.Estado == EstadoEnvioEleventa.Pendiente);
        var porRevisar = otrosEnviosDia.Count(e => e.Estado == EstadoEnvioEleventa.PorRevisar) + vueltasPorRevisar;
        var conDiferencia = 0;
        long totalEnviadoPosCentavos = 0;
        var porVerificar = new List<(DateTime CreadaUtc, int TicketEleventa, bool EsperadoCancelado, long EsperadoCentavos)>();

        foreach (var v in ventasDia)
        {
            if (!enviosVenta.TryGetValue(v.Id, out var envio))
            {
                if (v.Estado == EstadoVenta.Pagada && ((!deOtroDia && eleventa?.PuenteEscribiendo == true) || enviosVenta.Count > 0))
                    conDiferencia++;
                continue;
            }
            switch (envio.Estado)
            {
                case EstadoEnvioEleventa.Pendiente:
                    pendientes++;
                    break;
                case EstadoEnvioEleventa.PorRevisar:
                    porRevisar++;
                    break;
                case EstadoEnvioEleventa.AMano:
                    if (aManoSinDecidir.Contains(v.Id))
                        porRevisar++;
                    break;
                case EstadoEnvioEleventa.Descartada:
                    if (v.Estado == EstadoVenta.Pagada)
                        conDiferencia++;
                    break;
                case EstadoEnvioEleventa.Enviada:
                    enviadas++;
                    bool esperadoCancelado;
                    long esperadoNeto;
                    var devs = devsPorVenta[v.Id];
                    if (v.Estado == EstadoVenta.Cancelada)
                    {
                        var cancelPendiente = devs.Any(d => d.EsCancelacion
                            && enviosPorDevolucion.TryGetValue(d.Id, out var ed)
                            && ed.Estado is EstadoEnvioEleventa.Pendiente or EstadoEnvioEleventa.PorRevisar);
                        esperadoCancelado = !cancelPendiente;
                        esperadoNeto = cancelPendiente ? v.TotalCentavos + v.RedondeoCentavos : 0;
                    }
                    else
                    {
                        esperadoCancelado = false;
                        long devueltoEnEleventa = 0;
                        foreach (var d in devs.Where(d => !d.EsCancelacion))
                        {
                            var enEleventa = vueltasPorDevolucion.Contains(d.Id)
                                || (enviosPorDevolucion.TryGetValue(d.Id, out var ed)
                                    && ed.Estado is EstadoEnvioEleventa.Enviada or EstadoEnvioEleventa.AMano);
                            if (enEleventa)
                                devueltoEnEleventa += d.TotalCentavos + d.RedondeoCentavos;
                        }
                        esperadoNeto = Math.Max(0, v.TotalCentavos + v.RedondeoCentavos - devueltoEnEleventa);
                    }
                    totalEnviadoPosCentavos += esperadoNeto;
                    if (envio.TicketEleventa is not { } ticketId)
                        conDiferencia++;
                    else
                        porVerificar.Add((v.CreadaUtc, ticketId, esperadoCancelado, esperadoNeto));
                    break;
            }
        }

        long? totalEnEleventaCentavos = null;
        string? errorConsulta = null;
        var consultado = false;
        if (eleventa is not null)
        {
            if (porVerificar.Count == 0)
            {
                consultado = true;
                totalEnEleventaCentavos = 0;
            }
            else
            {
                var lectura = await eleventa.LeerTicketsAsync(porVerificar.Select(x => x.TicketEleventa).Distinct().ToList(), ct);
                if (lectura.Error is not null)
                {
                    errorConsulta = lectura.Error;
                }
                else
                {
                    consultado = true;
                    long sumaEleventa = 0;
                    foreach (var item in porVerificar)
                    {
                        if (!lectura.Tickets.TryGetValue(item.TicketEleventa, out var t))
                        {
                            conDiferencia++;
                            continue;
                        }
                        var marcaEsperada = MarcaEleventa(item.CreadaUtc);
                        if (t.MarcaLocal is not { } marca || marca != marcaEsperada)
                        {
                            conDiferencia++;
                            continue;
                        }
                        var enEleventa = t.Cancelado ? 0 : t.TotalCentavos;
                        sumaEleventa += enEleventa;
                        if (t.Cancelado != item.EsperadoCancelado || (!item.EsperadoCancelado && enEleventa != item.EsperadoCentavos))
                            conDiferencia++;
                    }
                    totalEnEleventaCentavos = sumaEleventa;
                }
            }
        }

        var estado = conDiferencia > 0 ? EstadoCuadreEleventa.Diferencias
            : !consultado ? (pendientes > 0 || porRevisar > 0 ? EstadoCuadreEleventa.Pendientes : EstadoCuadreEleventa.SinConsulta)
            : (pendientes > 0 || porRevisar > 0) ? EstadoCuadreEleventa.Pendientes
            : EstadoCuadreEleventa.Cuadrado;

        var detalle = ArmarDetalleCuadre(estado, enviadas, totalEnviadoPosCentavos, totalEnEleventaCentavos, pendientes, porRevisar, conDiferencia, errorConsulta);
        return new CuadreConEleventaDto(estado, enviadas, totalEnviadoPosCentavos, totalEnEleventaCentavos, pendientes, porRevisar, conDiferencia, detalle);
    }

    private static DateTime MarcaEleventa(DateTime fechaUtc)
    {
        var local = HoraMexico.ALocal(fechaUtc);
        return new DateTime(local.Ticks - local.Ticks % 1000);
    }

    private static string ArmarDetalleCuadre(
        EstadoCuadreEleventa estado, int enviadas, long totalPos, long? totalEleventa,
        int pendientes, int porRevisar, int conDiferencia, string? errorConsulta)
    {
        var partesPendientes = new List<string>();
        if (pendientes > 0)
            partesPendientes.Add($"{pendientes} {(pendientes == 1 ? "pendiente en bandeja" : "pendientes en bandeja")}");
        if (porRevisar > 0)
            partesPendientes.Add($"{porRevisar} por revisar");
        var cola = partesPendientes.Count > 0 ? string.Join(" y ", partesPendientes) : null;

        return estado switch
        {
            EstadoCuadreEleventa.Cuadrado when enviadas == 0 => "Sin ventas del POS en la bandeja este día.",
            EstadoCuadreEleventa.Cuadrado => $"Cuadra con eleventa · {enviadas} {(enviadas == 1 ? "venta" : "ventas")} ({AlertasTelegram.Dinero(totalPos)}).",
            EstadoCuadreEleventa.Pendientes when totalEleventa is not null =>
                $"{cola}; lo enviado ({enviadas}, {AlertasTelegram.Dinero(totalPos)}) cuadra con eleventa.",
            EstadoCuadreEleventa.Pendientes =>
                $"{cola}; sin consultar eleventa{(enviadas > 0 ? $" ({enviadas} enviadas por {AlertasTelegram.Dinero(totalPos)})" : "")}.",
            EstadoCuadreEleventa.Diferencias when totalEleventa is { } enEl =>
                $"{conDiferencia} {(conDiferencia == 1 ? "diferencia" : "diferencias")} con eleventa: POS enviado {AlertasTelegram.Dinero(totalPos)} vs eleventa {AlertasTelegram.Dinero(enEl)}"
                + (cola is null ? "." : $" ({cola})."),
            EstadoCuadreEleventa.Diferencias =>
                $"{conDiferencia} {(conDiferencia == 1 ? "diferencia" : "diferencias")} en la bandeja del POS"
                + (cola is null ? "." : $" ({cola})."),
            _ => (errorConsulta ?? "Sin consultar eleventa.")
                + (enviadas > 0 ? $" {enviadas} {(enviadas == 1 ? "enviada" : "enviadas")} ({AlertasTelegram.Dinero(totalPos)})." : ""),
        };
    }

    /// <summary>
    /// Con «Rastreo de copias» encendido (docs/propuestas/cuenta-de-copias.md): el renglón de la bitácora del día, de toda la tienda (la
    /// impresora no sabe de cajas). Vacío si está apagado. No se guarda al cerrar: el de un día pasado se calcula al verlo (y lo dice), con lo que la
    /// base tiene hoy de ese día. Hereda el aviso de «no cobra en el POS» y las notas del día (lo que no se pudo contar).
    /// </summary>
    private async Task<string?> CopiasAsync(Guid sucursalId, DateTime desde, DateTime hasta, bool deOtroDia, CancellationToken ct)
    {
        if (await new BitacoraDeCopiasDelPeriodo(db).ArmarAsync(sucursalId, desde, hasta, null, ct, conHistorial: false) is not { } bitacora)
            return null;
        return RenglonDeCopias(bitacora, deOtroDia);
    }

    /// <summary>El renglón del corte con la bitácora del día (ver <see cref="CopiasAsync"/>).</summary>
    internal static string RenglonDeCopias(BitacoraDeCopiasDto bitacora, bool deOtroDia)
    {
        var dia = bitacora.Dias.Count == 0 ? null : bitacora.Dias[^1];
        string Caras(long? n) => n is { } x ? $"{x.ToString("N0", Formato)} caras" : "sin dato";
        var renglon = $"{(deOtroDia ? "En toda la tienda ese día (calculado ahora)" : "En toda la tienda hoy, hasta ahora")}: "
                      + $"caras copiadas {(dia is null ? "0" : dia.CarasCopiadas is { } c ? c.ToString("N0", Formato) : "sin dato")} · "
                      + $"copias cobradas {(dia?.CopiasCobradas ?? 0).ToString("#,##0.###", Formato)} · impreso sin PC {Caras(dia is null ? 0 : dia.SinPc)}";
        var notas = new List<string>();
        if (bitacora.SinVentasDelPos)
            notas.Add(TextosDeLaBitacora.SinVentasDelPos);
        if (dia is not null)
            notas.AddRange(dia.Notas);
        return notas.Count == 0 ? renglon : $"{renglon}. {string.Join(" ", notas)}";
    }

    private static readonly System.Globalization.CultureInfo Formato = System.Globalization.CultureInfo.GetCultureInfo("es-MX");

    /// <summary>
    /// El recordatorio de cerrar el día (2026-10-17, docs/propuesta-interfaz.md «Corte»): desde la hora de cierre de la
    /// tienda (Configuración › Tienda) y hasta que se cierre el día de hoy, a quien tiene «Ver y cerrar el corte del día».
    /// Vacío si no toca: antes de esa hora, ya cerrado, sin el permiso, sin hora de cierre o en el piloto con eleventa (el
    /// día se cierra con el corte de eleventa, no aquí). Lo cerrado se decide como en el corte del día: si se abre otro
    /// turno después de cerrarlo, se recuerda otra vez.
    /// </summary>
    /// <param name="ahoraUtc">La hora de la caja principal.</param>
    public async Task<RecordatorioCierreDto?> RecordatorioAsync(Guid sucursalId, Guid usuarioId, DateTime ahoraUtc, bool piloto = false, CancellationToken ct = default)
    {
        if (piloto)
            return null;
        var horaCierre = (await new RegistroConfiguracion(db).LeerAsync(sucursalId, ct)).HoraCierre;
        // La hora de cierre va después de la de apertura: las 00:00 solo pueden ser una que no se tiene (una caja principal de
        // antes, una configuración que no la trae). Sin hora, no hay recordatorio.
        if (horaCierre == TimeOnly.MinValue)
            return null;
        var local = HoraMexico.ALocal(ahoraUtc);
        if (TimeOnly.FromDateTime(local) < horaCierre)
            return null;
        if (!await new ServicioControl(db).PuedeAsync(usuarioId, AccionControlada.CorteDelDia, ct))
            return null;
        var hoy = DateOnly.FromDateTime(local);
        return await CerradoAsync(sucursalId, hoy, ct) ? null : new RecordatorioCierreDto(hoy, horaCierre);
    }

    /// <summary>
    /// Si el día ya se cerró y sigue cerrado (como en el corte del día: no quedó turno abierto ni se abrió otro después). Para que «Para
    /// revisar hoy» deje de avisar en el «!» cuando ya se revisó al cerrarlo (auditoría 2, A9-50).
    /// </summary>
    public async Task<bool> CerradoAsync(Guid sucursalId, DateOnly fecha, CancellationToken ct = default)
    {
        var (desde, hasta) = Rango(fecha);
        if (await UltimoCierreAsync(sucursalId, desde, hasta, ct) is not { } cierre)
            return false;
        var hayAbiertos = await db.Turnos.AnyAsync(t => t.SucursalId == sucursalId && t.CerradoUtc == null, ct);
        var abiertosDespues = await db.Turnos.AsNoTracking()
            .Where(t => t.SucursalId == sucursalId && t.AbiertoUtc > cierre.FechaUtc && t.AbiertoUtc < hasta).Select(t => t.AbiertoUtc).ToListAsync(ct);
        return SigueCerrado(cierre, hayAbiertos, abiertosDespues);
    }

    /// <summary>De la medianoche a la medianoche del día, en hora de México, como UTC.</summary>
    private static (DateTime Desde, DateTime Hasta) Rango(DateOnly fecha) =>
        (HoraMexico.AUtc(fecha.ToDateTime(TimeOnly.MinValue)), HoraMexico.AUtc(fecha.AddDays(1).ToDateTime(TimeOnly.MinValue)));

    private Task<Bitacora?> UltimoCierreAsync(Guid sucursalId, DateTime desde, DateTime hasta, CancellationToken ct) =>
        db.Bitacora.AsNoTracking()
            .Where(b => b.SucursalId == sucursalId && b.Accion == AccionControlada.CorteDelDia && b.Resultado == ResultadoBitacora.Hecho
                && b.FechaUtc >= desde && b.FechaUtc < hasta)
            .OrderByDescending(b => b.FechaUtc).FirstOrDefaultAsync(ct);

    /// <summary>
    /// El último cierre del día cuenta mientras no haya turno abierto ni se haya abierto otro después: uno nuevo, o uno que
    /// subió tarde de una caja que estaba sin conexión (se abrió antes del cierre, pero no se sabía). Hay que cerrar otra vez.
    /// De hoy, cualquier turno abierto de la sucursal; de un día que ya pasó, los de ese día (uno de hoy no lo vuelve a abrir).
    /// </summary>
    /// <param name="aperturas">Cuándo se abrieron los turnos del día (basta con los que se abrieron después del cierre).</param>
    private static bool SigueCerrado(Bitacora? cierre, bool hayAbiertos, IEnumerable<DateTime> aperturas) =>
        cierre is not null && !hayAbiertos && !aperturas.Any(abierto => abierto > cierre.FechaUtc);

    /// <summary>
    /// Lo vendido por departamento (<see cref="VentasPorDepartamentoDto"/>) y, con <paramref name="conUtilidad"/>, su costo y la
    /// utilidad del día (<see cref="UtilidadDelDiaDto"/>): cada renglón vendido ese día suma su importe y su costo (el que
    /// guardó al cobrar), y cada renglón devuelto ese día los resta, en el departamento de su producto. El artículo común y las
    /// impresiones van aparte. Sin <paramref name="conUtilidad"/>, ningún costo sale de aquí. Se cuenta como en los reportes de
    /// ventas (<see cref="VendidoPorDepartamento"/>).
    /// </summary>
    /// <param name="devueltas">Las devoluciones del día (sin las cancelaciones: un ticket cancelado ya no está en lo vendido).</param>
    private async Task<(VentasPorDepartamentoDto PorDepartamento, UtilidadDelDiaDto? Utilidad)> PorDepartamentoAsync(
        IReadOnlyList<Venta> vigentes, IReadOnlyList<Devolucion> devueltas, bool conUtilidad, CancellationToken ct)
    {
        var idsDevueltas = devueltas.Select(d => d.Id).ToList();
        var lineasDevueltas = await db.DevolucionesLineas.AsNoTracking().Where(l => idsDevueltas.Contains(l.DevolucionId)).ToListAsync(ct);
        // Lo devuelto puede ser de un ticket de otro día: sus renglones se leen aparte.
        var idsVendidas = lineasDevueltas.Select(l => l.VentaLineaId).Distinct().ToList();
        var deLoDevuelto = await db.VentasLineas.AsNoTracking().Where(l => idsVendidas.Contains(l.Id)).ToDictionaryAsync(l => l.Id, ct);
        var renglones = vigentes.SelectMany(v => v.Lineas).Select(l => RenglonVendido.De(l, l.ImporteCentavos, l.CostoCentavos))
            .Concat(lineasDevueltas.Where(d => deLoDevuelto.ContainsKey(d.VentaLineaId))
                .Select(d => RenglonVendido.De(deLoDevuelto[d.VentaLineaId], -d.ImporteCentavos, -d.CostoCentavos)))
            .ToList();

        var variantes = renglones.Select(r => r.VarianteId).OfType<Guid>().Distinct().ToList();
        var departamentoDe = await db.Variantes.AsNoTracking().Where(v => variantes.Contains(v.Id))
            .Select(v => new { v.Id, v.Producto!.DepartamentoId }).ToDictionaryAsync(v => v.Id, v => v.DepartamentoId, ct);
        var nombres = await db.Departamentos.AsNoTracking().ToDictionaryAsync(d => d.Id, d => d.Nombre, ct);
        var (porDepartamento, utilidad) = VendidoPorDepartamento.Armar(renglones, departamentoDe, nombres, conUtilidad);
        return (porDepartamento, conUtilidad ? utilidad : null);
    }

    /// <summary>
    /// Cierra el día: queda en la bitácora (con la suma de las diferencias de corte) y manda el resumen por Telegram, si no
    /// salió ya con algún corte Z del día. Solo con el permiso, sin turnos abiertos ni nada por subir de otra caja, y solo el
    /// de hoy: el de un día que ya pasó solo se ve. En el piloto con eleventa no se llama: el corte del día se hace allá (lo
    /// detiene el servicio).
    /// </summary>
    /// <param name="cajaId">La caja desde la que se cerró, para la bitácora.</param>
    public async Task<CierreDelDiaDto> CerrarAsync(
        Guid sucursalId, Guid? cajaId, Guid usuarioId, DateOnly fecha, IReadOnlyDictionary<Guid, PresenciaDeCaja> presencias, CancellationToken ct = default)
    {
        var control = new ServicioControl(db);
        await control.ExigirAsync(usuarioId, sucursalId, AccionControlada.CorteDelDia, "El corte del día lo cierra quien tiene ese permiso.", ct);
        if (fecha != Hoy)
            throw new InvalidOperationException(SoloHoySeCierra);
        var dia = await ArmarAsync(sucursalId, fecha, presencias, ct: ct);
        if (dia.Cierre is { } ya)
            throw new InvalidOperationException($"El día ya se cerró a las {ya.CerradoLocal:HH:mm} ({ya.CerradoPor}).");
        if (dia.PorQueNoSeCierra.Count > 0)
            throw new InvalidOperationException(dia.PorQueNoSeCierra[0]);

        var diferencias = dia.Turnos.Sum(t => t.DiferenciaCentavos ?? 0);
        var renglonCierre = control.Registrar(sucursalId, cajaId, usuarioId, AccionControlada.CorteDelDia,
            $"Cerró el día {fecha:dd/MM/yyyy}: {dia.Turnos.Count} {(dia.Turnos.Count == 1 ? "turno" : "turnos")}, vendido {AlertasTelegram.Dinero(dia.VendidoCentavos)}, "
            + $"diferencias de corte {AlertasTelegram.Dinero(diferencias)}",
            diferencias);
        var snapshot = SnapshotDelDia(
            dia.Tickets, dia.VendidoCentavos, dia.EfectivoCentavos, dia.TarjetaCentavos, dia.TransferenciaCentavos, dia.FiadoCentavos,
            dia.EntradasCentavos, dia.Salidas.Sum(s => s.Veces), dia.Salidas.Sum(s => s.MontoCentavos),
            dia.Devoluciones, dia.DevolucionesCentavos, dia.Cancelaciones, dia.CancelacionesCentavos,
            dia.Abonos, dia.AbonosCentavos, dia.ImpresionesCentavos, dia.RedondeoCentavos,
            dia.Turnos.Count, dia.Turnos.Sum(t => t.ContadoCentavos ?? 0), diferencias);
        db.DetallesBitacora.Add(new DetalleBitacora
        {
            BitacoraId = renglonCierre.Id,
            Tipo = DetalleBitacora.CierreDelDia,
            Contenido = JsonSerializer.Serialize(snapshot),
        });
        // Los cortes Z del día: el de un turno que está aquí por una venta que subió tarde se hizo otro día.
        var ids = dia.Turnos.Select(t => t.Id).ToList();
        var (desde, hasta) = Rango(fecha);
        var cortesZ = await db.Cortes.AsNoTracking().Where(c => c.Tipo == TipoCorte.Z && ids.Contains(c.TurnoId) && c.FechaUtc >= desde && c.FechaUtc < hasta)
            .OrderBy(c => c.FechaUtc).Select(c => c.Id).ToListAsync(ct);
        var resumen = await AlertasTelegram.ResumenAlCerrarElDiaAsync(db, sucursalId, fecha, cortesZ, ct);
        await db.SaveChangesAsync(ct);
        var nombre = await db.Usuarios.Where(u => u.Id == usuarioId).Select(u => u.Nombre).SingleAsync(ct);
        return new CierreDelDiaDto(HoraMexico.ALocal(Ahora), nombre, resumen);
    }

    /// <summary>
    /// Lo que detiene el cierre (los turnos abiertos, lo que una caja sigue diciendo que tiene por subir) y lo que solo se
    /// avisa (lo que no pudo subir y se queda en su caja para revisarlo; lo que tenía por subir una caja que dejó de avisar;
    /// una caja de la que no se sabe hace rato, si alguna vez abrió un turno: una que nunca lo ha abierto, como el celular dado
    /// de alta como caja, no pudo vender sin conexión y no se avisa).
    /// </summary>
    private static (List<string> PorQueNo, List<string> Avisos) Revisar(
        List<Turno> abiertos, List<Caja> cajas, HashSet<Guid> conTurnos, IReadOnlyDictionary<Guid, PresenciaDeCaja> presencias, Dictionary<Guid, string> nombres, DateTime ahora,
        int minutosSinConexion)
    {
        var porQueNo = new List<string>();
        var avisos = new List<string>();
        string NombreCaja(Guid id) => cajas.FirstOrDefault(c => c.Id == id)?.Nombre ?? "Caja";
        string Cuando(DateTime utc)
        {
            var local = HoraMexico.ALocal(utc);
            return local.Date == HoraMexico.ALocal(ahora).Date ? $"las {local:HH:mm}" : $"el {local:dd/MM} a las {local:HH:mm}";
        }
        if (abiertos.Count > 0)
            porQueNo.Add($"Falta cerrar el turno de {string.Join(", ", abiertos.Select(t => $"{nombres.GetValueOrDefault(t.CajeroId, "—")} ({NombreCaja(t.CajaId)})"))}.");
        foreach (var caja in cajas.Where(c => c.Activa).OrderBy(c => c.Serie))
        {
            if (!presencias.TryGetValue(caja.Id, out var p))
                continue;
            if (p.PorSubir is > 0 and var porSubir)
            {
                // Mientras lo siga diciendo en su latido, espera; si dejó de avisar (se apagó justo después de reconectarse),
                // ya no se sabe: detenerlo dejaría el día sin cerrar hasta que esa caja vuelva.
                if (p.BandejaUtc is { } dicho && ahora - dicho <= VigenciaBandeja)
                    porQueNo.Add($"La {caja.Nombre} todavía sube lo que hizo sin conexión ({porSubir} por subir): el cierre espera a que termine.");
                else
                    avisos.Add($"La {caja.Nombre} tenía {porSubir} por subir de cuando estuvo sin conexión y no avisa desde "
                        + $"{Cuando(p.BandejaUtc ?? p.VistoUtc ?? ahora)}: lo suyo sube cuando se conecte, y este corte no lo incluye.");
            }
            if (p.ConError is > 0 and var conError)
                avisos.Add($"La {caja.Nombre} tiene {conError} {(conError == 1 ? "cosa" : "cosas")} de cuando estuvo sin conexión que no "
                    + $"{(conError == 1 ? "pudo" : "pudieron")} subir: se queda en esa caja para revisarlo y este corte no lo incluye.");
            if (caja.TieneEquipo && conTurnos.Contains(caja.Id) && p.VistoUtc is { } visto && ahora - visto > TimeSpan.FromMinutes(minutosSinConexion))
                avisos.Add($"No se sabe de la {caja.Nombre} desde {Cuando(visto)}: si vendió sin conexión, lo suyo sube cuando se conecte.");
        }
        return (porQueNo, avisos);
    }

    private static long Forma(IEnumerable<Cobro> cobros, FormaPago forma) => cobros.Where(c => c.Forma == forma).Sum(c => c.MontoCentavos);

    private sealed record SnapshotCierreDia(
        int Tickets, long VendidoCentavos, long EfectivoCentavos, long TarjetaCentavos, long TransferenciaCentavos, long FiadoCentavos,
        long EntradasCentavos, int Salidas, long SalidasCentavos, int Devoluciones, long DevolucionesCentavos,
        int Cancelaciones, long CancelacionesCentavos, int Abonos, long AbonosCentavos, long ImpresionesCentavos, long RedondeoCentavos,
        int Turnos, long ContadoCentavos, long DiferenciasCentavos);

    private static SnapshotCierreDia SnapshotDelDia(
        int tickets, long vendidoCentavos, long efectivoCentavos, long tarjetaCentavos, long transferenciaCentavos, long fiadoCentavos,
        long entradasCentavos, int salidas, long salidasCentavos, int devoluciones, long devolucionesCentavos,
        int cancelaciones, long cancelacionesCentavos, int abonos, long abonosCentavos, long impresionesCentavos, long redondeoCentavos,
        int turnos, long contadoCentavos, long diferenciasCentavos) =>
        new(tickets, vendidoCentavos, efectivoCentavos, tarjetaCentavos, transferenciaCentavos, fiadoCentavos,
            entradasCentavos, salidas, salidasCentavos, devoluciones, devolucionesCentavos,
            cancelaciones, cancelacionesCentavos, abonos, abonosCentavos, impresionesCentavos, redondeoCentavos,
            turnos, contadoCentavos, diferenciasCentavos);

    private static string? CompararAlCerrar(string json, SnapshotCierreDia actual)
    {
        SnapshotCierreDia? cerrado;
        try
        {
            cerrado = JsonSerializer.Deserialize<SnapshotCierreDia>(json);
        }
        catch (JsonException)
        {
            return null;
        }
        if (cerrado is null || cerrado == actual)
            return null;

        var cambios = new List<string>();
        if (cerrado.VendidoCentavos != actual.VendidoCentavos || cerrado.Tickets != actual.Tickets)
            cambios.Add($"lo vendido era {AlertasTelegram.Dinero(cerrado.VendidoCentavos)} en {cerrado.Tickets} {(cerrado.Tickets == 1 ? "ticket" : "tickets")} (ahora {AlertasTelegram.Dinero(actual.VendidoCentavos)} en {actual.Tickets})");
        if (cerrado.EfectivoCentavos != actual.EfectivoCentavos)
            cambios.Add($"efectivo era {AlertasTelegram.Dinero(cerrado.EfectivoCentavos)} (ahora {AlertasTelegram.Dinero(actual.EfectivoCentavos)})");
        if (cerrado.TarjetaCentavos != actual.TarjetaCentavos)
            cambios.Add($"tarjeta era {AlertasTelegram.Dinero(cerrado.TarjetaCentavos)} (ahora {AlertasTelegram.Dinero(actual.TarjetaCentavos)})");
        if (cerrado.TransferenciaCentavos != actual.TransferenciaCentavos)
            cambios.Add($"transferencia era {AlertasTelegram.Dinero(cerrado.TransferenciaCentavos)} (ahora {AlertasTelegram.Dinero(actual.TransferenciaCentavos)})");
        if (cerrado.FiadoCentavos != actual.FiadoCentavos)
            cambios.Add($"fiado era {AlertasTelegram.Dinero(cerrado.FiadoCentavos)} (ahora {AlertasTelegram.Dinero(actual.FiadoCentavos)})");
        if (cerrado.EntradasCentavos != actual.EntradasCentavos)
            cambios.Add($"entradas de efectivo eran {AlertasTelegram.Dinero(cerrado.EntradasCentavos)} (ahora {AlertasTelegram.Dinero(actual.EntradasCentavos)})");
        if (cerrado.Salidas != actual.Salidas || cerrado.SalidasCentavos != actual.SalidasCentavos)
            cambios.Add($"salidas de efectivo eran {AlertasTelegram.Dinero(cerrado.SalidasCentavos)} (ahora {AlertasTelegram.Dinero(actual.SalidasCentavos)})");
        if (cerrado.Devoluciones != actual.Devoluciones || cerrado.DevolucionesCentavos != actual.DevolucionesCentavos)
            cambios.Add($"devoluciones eran {cerrado.Devoluciones} por {AlertasTelegram.Dinero(cerrado.DevolucionesCentavos)} (ahora {actual.Devoluciones} por {AlertasTelegram.Dinero(actual.DevolucionesCentavos)})");
        if (cerrado.Cancelaciones != actual.Cancelaciones || cerrado.CancelacionesCentavos != actual.CancelacionesCentavos)
            cambios.Add($"cancelaciones eran {cerrado.Cancelaciones} por {AlertasTelegram.Dinero(cerrado.CancelacionesCentavos)} (ahora {actual.Cancelaciones} por {AlertasTelegram.Dinero(actual.CancelacionesCentavos)})");
        if (cerrado.Abonos != actual.Abonos || cerrado.AbonosCentavos != actual.AbonosCentavos)
            cambios.Add($"abonos eran {cerrado.Abonos} por {AlertasTelegram.Dinero(cerrado.AbonosCentavos)} (ahora {actual.Abonos} por {AlertasTelegram.Dinero(actual.AbonosCentavos)})");
        if (cerrado.ImpresionesCentavos != actual.ImpresionesCentavos)
            cambios.Add($"impresiones eran {AlertasTelegram.Dinero(cerrado.ImpresionesCentavos)} (ahora {AlertasTelegram.Dinero(actual.ImpresionesCentavos)})");
        if (cerrado.RedondeoCentavos != actual.RedondeoCentavos)
            cambios.Add($"redondeo era {AlertasTelegram.Dinero(cerrado.RedondeoCentavos)} (ahora {AlertasTelegram.Dinero(actual.RedondeoCentavos)})");
        if (cerrado.Turnos != actual.Turnos || cerrado.ContadoCentavos != actual.ContadoCentavos || cerrado.DiferenciasCentavos != actual.DiferenciasCentavos)
            cambios.Add($"cortes ({cerrado.Turnos}): contado {AlertasTelegram.Dinero(cerrado.ContadoCentavos)}, diferencias {AlertasTelegram.Dinero(cerrado.DiferenciasCentavos)} (ahora {actual.Turnos}: contado {AlertasTelegram.Dinero(actual.ContadoCentavos)}, diferencias {AlertasTelegram.Dinero(actual.DiferenciasCentavos)})");
        return cambios.Count == 0
            ? null
            : $"Ya no cuadra con lo que decía al cerrarlo: {string.Join("; ", cambios)}.";
    }
}
