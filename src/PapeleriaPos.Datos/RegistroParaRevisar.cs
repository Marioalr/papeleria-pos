using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Control;
using PapeleriaPos.Nucleo.Turnos;
using PapeleriaPos.Nucleo.Ventas;

namespace PapeleriaPos.Datos;

/// <summary>Lo que dice el «!» de «Para revisar» de un día: solo cuántos y desde cuándo (<see cref="RegistroParaRevisar.ResumenAsync"/>).</summary>
/// <param name="DelDia">Cuántos de cada cosa de la bitácora, en su orden (sin lo que llegó después de su corte).</param>
/// <param name="DesdeLocal">La hora del primero de <paramref name="DelDia"/>.</param>
/// <param name="DespuesDelCorte">Cuántas cosas llegaron ese día de una caja sin conexión cuando su turno ya tenía corte.</param>
/// <param name="DespuesDesdeLocal">Cuándo llegó la primera de esas.</param>
public sealed record ResumenParaRevisar(
    IReadOnlyList<(QueRevisar Que, int Cuantos)> DelDia, DateTime? DesdeLocal, int DespuesDelCorte, DateTime? DespuesDesdeLocal);

/// <summary>
/// «Para revisar hoy» (auditoría 2, A9-50; dueño, 2026-12-03, D6: «lo recomendado»): lo que antes solo juntaba Telegram, que está en pausa,
/// por persona, para el corte del día y para el «!» de quien lo ve (<see cref="ParaRevisarDto"/>). Sale de lo que la tienda ya guarda: los
/// renglones de la bitácora de ese día que son algo para revisar (<see cref="ParaRevisar.De"/>; lo negado no, porque no se hizo) y lo que
/// llegó ese día de una caja sin conexión cuando su turno ya tenía corte (esos cortes no lo incluyen). No guarda nada.
/// <para>
/// Sin «Ver costos, utilidad y margen» (A0-02), los montos que son costos no vienen y los textos van sin costos
/// (<see cref="CostosEnLaBitacora"/>), como en la bitácora.
/// </para>
/// <para>
/// Lo pide el «!» de cada caja cada 30 segundos (<see cref="ResumenAsync"/>): cada consulta va por un índice y con su cota, para que con meses
/// de historia siga siendo de milisegundos (la bitácora por sucursal y fecha; los turnos por caja y hora de su corte; las ventas, los
/// movimientos y los abonos por turno). Lo mide ParaRevisarConMesesDeHistoriaTests.
/// </para>
/// </summary>
public sealed class RegistroParaRevisar(PosDbContext db)
{
    /// <summary>
    /// Hasta cuántos días después del corte de su turno se busca lo que llegó de una caja sin conexión: un mes. Lo que llegue más tarde (una caja
    /// apagada más de un mes) se guarda con su turno como siempre, y el corte de ese turno no cambia, pero aquí ya no sale.
    /// </summary>
    public const int DiasDespuesDelCorte = 31;

    /// <param name="conCostos">Quien lo pide tiene «Ver costos, utilidad y margen».</param>
    public async Task<ParaRevisarDto> ArmarAsync(Guid sucursalId, DateOnly fecha, bool conCostos, CancellationToken ct = default)
    {
        var (desde, hasta) = Dia(fecha);
        var cajas = await db.Cajas.AsNoTracking().Where(c => c.SucursalId == sucursalId).ToDictionaryAsync(c => c.Id, c => c.Nombre, ct);
        string? Caja(Guid? id) => id is { } c ? cajas.GetValueOrDefault(c) : null;
        var cajaIds = cajas.Keys.ToList();

        var bitacora = await DeLaBitacoraAsync(sucursalId, desde, hasta, ct);
        var despues = await DespuesDelCorteAsync(cajaIds, desde, hasta, ct);
        var ids = bitacora.SelectMany(x => new[] { x.Renglon.UsuarioId, x.Renglon.AutorizoId }).Concat(despues.Select(d => (Guid?)d.Quien))
            .OfType<Guid>().Distinct().ToList();
        var nombres = await db.Usuarios.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Nombre, ct);
        string? Nombre(Guid? id) => id is { } u ? nombres.GetValueOrDefault(u) : null;

        var renglones = new List<(Guid? Quien, RenglonParaRevisarDto Renglon)>();
        foreach (var (b, que) in bitacora)
        {
            var monto = conCostos || !CostosEnLaBitacora.MontoEsCosto(b.Accion) ? b.MontoCentavos : null;
            var detalle = conCostos ? b.Detalle : CostosEnLaBitacora.SinCostos(b.Detalle);
            renglones.Add((b.UsuarioId, new RenglonParaRevisarDto(HoraMexico.ALocal(b.FechaUtc), que, detalle, monto, Caja(b.CajaId), Nombre(b.AutorizoId),
                b.EnContingencia)));
        }
        renglones.AddRange(despues.Select(d => ((Guid?)d.Quien, new RenglonParaRevisarDto(HoraMexico.ALocal(d.LlegoUtc), QueRevisar.DespuesDelCorte, d.Detalle,
            d.MontoCentavos, Caja(d.CajaId), null, SinConexion: true))));

        // Quienes atendieron un turno ese día: si también contaron, se dice (A9-53). Los abiertos y los cortados desde ese día, cada uno por su
        // índice (por caja y hora del corte).
        var atendieron = (await db.Turnos.AsNoTracking().Where(t => cajaIds.Contains(t.CajaId) && t.CerradoUtc == null && t.AbiertoUtc < hasta)
                .Select(t => t.CajeroId).ToListAsync(ct))
            .Concat(await db.Turnos.AsNoTracking().Where(t => cajaIds.Contains(t.CajaId) && t.CerradoUtc >= desde && t.AbiertoUtc < hasta)
                .Select(t => t.CajeroId).ToListAsync(ct))
            .ToHashSet();
        var personas = renglones.GroupBy(r => r.Quien)
            .Select(g => new PersonaParaRevisarDto(
                g.Key is not { } quien ? ParaRevisar.SinUsuario : Nombre(quien) ?? ParaRevisar.UsuarioDesconocido(quien),
                g.Key is { } cajero && atendieron.Contains(cajero),
                [.. g.Select(r => r.Renglon).OrderBy(r => r.HoraLocal).ThenBy(r => r.Que)]))
            .OrderBy(p => p.Nombre, StringComparer.CurrentCulture).ToList();
        return new ParaRevisarDto(fecha, personas, conCostos);
    }

    /// <summary>
    /// Lo que dice el «!» de ese día: cuántos de cada cosa y desde cuándo, sin nombres, textos ni costos. Es lo que se pide cada 30 segundos:
    /// lee solo la bitácora del día y las horas de lo que llegó después de su corte.
    /// </summary>
    public async Task<ResumenParaRevisar> ResumenAsync(Guid sucursalId, DateOnly fecha, CancellationToken ct = default)
    {
        var (desde, hasta) = Dia(fecha);
        var delDia = await DeLaBitacoraAsync(sucursalId, desde, hasta, ct);
        var cajaIds = await db.Cajas.AsNoTracking().Where(c => c.SucursalId == sucursalId).Select(c => c.Id).ToListAsync(ct);
        var llegadas = new List<DateTime>();
        if (await TurnosCortadosAsync(cajaIds, desde, hasta, ct) is { Count: > 0 } turnos)
        {
            var ids = turnos.Select(t => t.Id).ToList();
            llegadas.AddRange(await db.Ventas.Where(v => ids.Contains(v.TurnoId) && v.FueraDeCorteUtc >= desde && v.FueraDeCorteUtc < hasta)
                .Select(v => v.FueraDeCorteUtc!.Value).ToListAsync(ct));
            llegadas.AddRange(await db.MovimientosCaja.Where(m => ids.Contains(m.TurnoId) && m.FueraDeCorteUtc >= desde && m.FueraDeCorteUtc < hasta)
                .Select(m => m.FueraDeCorteUtc!.Value).ToListAsync(ct));
            llegadas.AddRange(await db.Abonos.Where(a => ids.Contains(a.TurnoId) && a.FueraDeCorteUtc >= desde && a.FueraDeCorteUtc < hasta)
                .Select(a => a.FueraDeCorteUtc!.Value).ToListAsync(ct));
        }
        return new ResumenParaRevisar(
            [.. delDia.GroupBy(x => x.Que).OrderBy(g => g.Key).Select(g => (g.Key, g.Count()))],
            delDia.Count == 0 ? null : HoraMexico.ALocal(delDia.Min(x => x.Renglon.FechaUtc)),
            llegadas.Count, llegadas.Count == 0 ? null : HoraMexico.ALocal(llegadas.Min()));
    }

    private static (DateTime Desde, DateTime Hasta) Dia(DateOnly fecha) =>
        (HoraMexico.AUtc(fecha.ToDateTime(TimeOnly.MinValue)), HoraMexico.AUtc(fecha.AddDays(1).ToDateTime(TimeOnly.MinValue)));

    /// <summary>
    /// Los renglones de la bitácora de ese día que son algo para revisar, con qué son (por sucursal y fecha: su índice): los de las acciones
    /// que se juntan y lo que quedó «Por revisar», de cualquier acción.
    /// </summary>
    private async Task<List<(Bitacora Renglon, QueRevisar Que)>> DeLaBitacoraAsync(Guid sucursalId, DateTime desde, DateTime hasta, CancellationToken ct)
    {
        var acciones = ParaRevisar.Acciones.ToList();
        var bitacora = await db.Bitacora.AsNoTracking()
            .Where(b => b.SucursalId == sucursalId && b.FechaUtc >= desde && b.FechaUtc < hasta && b.Resultado != ResultadoBitacora.Negado
                && (acciones.Contains(b.Accion) || b.Resultado == ResultadoBitacora.PorRevisar))
            .ToListAsync(ct);
        return [.. bitacora.Select(b => (b, ParaRevisar.De(b.Accion, b.Detalle, b.Resultado))).Where(x => x.Item2 is not null)
            .Select(x => (x.b, x.Item2!.Value))];
    }

    /// <summary>
    /// Los turnos de la sucursal que tenían corte cuando algo pudo llegar ese día: cortados antes de que termine y no más de
    /// <see cref="DiasDespuesDelCorte"/> días antes de que empiece (por caja y hora del corte: su índice). Lo que llega después de su corte es de uno
    /// de estos.
    /// </summary>
    private async Task<List<(Guid Id, Guid CajeroId, Guid CajaId)>> TurnosCortadosAsync(List<Guid> cajaIds, DateTime desde, DateTime hasta, CancellationToken ct)
    {
        var desdeElCorte = desde.AddDays(-DiasDespuesDelCorte);
        var turnos = await db.Turnos.AsNoTracking().Where(t => cajaIds.Contains(t.CajaId) && t.CerradoUtc >= desdeElCorte && t.CerradoUtc < hasta)
            .Select(t => new { t.Id, t.CajeroId, t.CajaId }).ToListAsync(ct);
        return [.. turnos.Select(t => (t.Id, t.CajeroId, t.CajaId))];
    }

    /// <summary>
    /// Lo de una caja sin conexión que llegó ese día cuando su turno ya tenía corte Z (como en el resumen del día): las ventas, las entradas y
    /// salidas de efectivo y los abonos. Va a nombre del cajero de ese turno, que es a quien le cambia la cuenta de su corte.
    /// </summary>
    private async Task<List<(Guid Quien, Guid CajaId, DateTime LlegoUtc, string Detalle, long MontoCentavos)>> DespuesDelCorteAsync(
        List<Guid> cajaIds, DateTime desde, DateTime hasta, CancellationToken ct)
    {
        var turnos = (await TurnosCortadosAsync(cajaIds, desde, hasta, ct)).ToDictionary(t => t.Id);
        if (turnos.Count == 0)
            return [];
        var ids = turnos.Keys.ToList();
        var ventas = await db.Ventas.AsNoTracking().Where(v => ids.Contains(v.TurnoId) && v.FueraDeCorteUtc >= desde && v.FueraDeCorteUtc < hasta)
            .Select(v => new { v.TurnoId, v.Serie, v.Folio, v.TotalCentavos, v.PagadaUtc, Llego = v.FueraDeCorteUtc!.Value }).ToListAsync(ct);
        var movimientos = await db.MovimientosCaja.AsNoTracking().Where(m => ids.Contains(m.TurnoId) && m.FueraDeCorteUtc >= desde && m.FueraDeCorteUtc < hasta)
            .Select(m => new { m.TurnoId, m.Tipo, m.MontoCentavos, m.Motivo, m.FechaUtc, Llego = m.FueraDeCorteUtc!.Value }).ToListAsync(ct);
        var abonos = await db.Abonos.AsNoTracking().Where(a => ids.Contains(a.TurnoId) && a.FueraDeCorteUtc >= desde && a.FueraDeCorteUtc < hasta)
            .Select(a => new { a.TurnoId, a.MontoCentavos, a.FechaUtc, Llego = a.FueraDeCorteUtc!.Value }).ToListAsync(ct);
        static string Hora(DateTime utc) => HoraMexico.ALocal(utc).ToString("HH:mm");
        const string SuCorte = "llegó cuando su turno ya tenía corte, y ese corte no la incluye";

        var lista = new List<(Guid Quien, Guid CajaId, DateTime LlegoUtc, string Detalle, long MontoCentavos)>();
        void Agregar(Guid turnoId, DateTime llego, string detalle, long monto) =>
            lista.Add((turnos[turnoId].CajeroId, turnos[turnoId].CajaId, llego, detalle, monto));
        foreach (var v in ventas)
            Agregar(v.TurnoId, v.Llego, $"La venta {Folios.Texto(v.Serie, v.Folio)}{(v.PagadaUtc is { } cobrada ? $", cobrada a las {Hora(cobrada)}," : "")} {SuCorte}",
                v.TotalCentavos);
        foreach (var m in movimientos)
            Agregar(m.TurnoId, m.Llego,
                $"La {(m.Tipo == TipoMovimientoCaja.Entrada ? "entrada" : "salida")} de efectivo de las {Hora(m.FechaUtc)} ({m.Motivo}) {SuCorte}",
                m.Tipo == TipoMovimientoCaja.Entrada ? m.MontoCentavos : -m.MontoCentavos);
        foreach (var a in abonos)
            Agregar(a.TurnoId, a.Llego, $"El abono de las {Hora(a.FechaUtc)} {SuCorte.Replace("la incluye", "lo incluye", StringComparison.Ordinal)}",
                a.MontoCentavos);
        return lista;
    }
}
