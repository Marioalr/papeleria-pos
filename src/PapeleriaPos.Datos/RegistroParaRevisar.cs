using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Control;
using PapeleriaPos.Nucleo.Turnos;
using PapeleriaPos.Nucleo.Ventas;

namespace PapeleriaPos.Datos;

/// <summary>
/// «Para revisar hoy» (auditoría 2, A9-50; dueño, 2026-12-03, D6: «lo recomendado»): lo que antes solo juntaba Telegram, que está en pausa,
/// por persona, para el corte del día y para el «!» de quien lo ve (<see cref="ParaRevisarDto"/>). Sale de lo que la tienda ya guarda: los
/// renglones de la bitácora de ese día que son algo para revisar (<see cref="ParaRevisar.De"/>; lo negado no, porque no se hizo) y lo que
/// llegó ese día de una caja sin conexión cuando su turno ya tenía corte (esos cortes no lo incluyen). No guarda nada.
/// <para>
/// Sin «Ver costos, utilidad y margen» (A0-02), los montos que son costos no vienen y los textos van sin costos
/// (<see cref="CostosEnLaBitacora"/>), como en la bitácora.
/// </para>
/// </summary>
public sealed class RegistroParaRevisar(PosDbContext db)
{
    /// <param name="conCostos">Quien lo pide tiene «Ver costos, utilidad y margen».</param>
    public async Task<ParaRevisarDto> ArmarAsync(Guid sucursalId, DateOnly fecha, bool conCostos, CancellationToken ct = default)
    {
        var desde = HoraMexico.AUtc(fecha.ToDateTime(TimeOnly.MinValue));
        var hasta = HoraMexico.AUtc(fecha.AddDays(1).ToDateTime(TimeOnly.MinValue));
        var nombres = await db.Usuarios.AsNoTracking().ToDictionaryAsync(u => u.Id, u => u.Nombre, ct);
        var cajas = await db.Cajas.AsNoTracking().Where(c => c.SucursalId == sucursalId).ToDictionaryAsync(c => c.Id, c => c.Nombre, ct);
        string? Caja(Guid? id) => id is { } c ? cajas.GetValueOrDefault(c) : null;
        string? Nombre(Guid? id) => id is { } u ? nombres.GetValueOrDefault(u) : null;

        var renglones = new List<(Guid? Quien, RenglonParaRevisarDto Renglon)>();
        var acciones = ParaRevisar.Acciones.ToList();
        var bitacora = await db.Bitacora.AsNoTracking()
            .Where(b => b.SucursalId == sucursalId && b.FechaUtc >= desde && b.FechaUtc < hasta && b.Resultado != ResultadoBitacora.Negado
                && acciones.Contains(b.Accion))
            .ToListAsync(ct);
        foreach (var b in bitacora)
        {
            if (ParaRevisar.De(b.Accion, b.Detalle) is not { } que)
                continue;
            var monto = conCostos || !CostosEnLaBitacora.MontoEsCosto(b.Accion) ? b.MontoCentavos : null;
            var detalle = conCostos ? b.Detalle : CostosEnLaBitacora.SinCostos(b.Detalle);
            renglones.Add((b.UsuarioId, new RenglonParaRevisarDto(HoraMexico.ALocal(b.FechaUtc), que, detalle, monto, Caja(b.CajaId), Nombre(b.AutorizoId),
                b.EnContingencia)));
        }
        renglones.AddRange(await DespuesDelCorteAsync(sucursalId, desde, hasta, Caja, ct));

        // Quienes atendieron un turno ese día: si también contaron, se dice (A9-53).
        var atendieron = (await db.Turnos.AsNoTracking()
            .Where(t => t.SucursalId == sucursalId && t.AbiertoUtc < hasta && (t.CerradoUtc == null || t.CerradoUtc >= desde))
            .Select(t => t.CajeroId).Distinct().ToListAsync(ct)).ToHashSet();
        var personas = renglones.GroupBy(r => r.Quien)
            .Select(g => new PersonaParaRevisarDto(Nombre(g.Key) ?? ParaRevisar.SinUsuario, g.Key is { } quien && atendieron.Contains(quien),
                [.. g.Select(r => r.Renglon).OrderBy(r => r.HoraLocal).ThenBy(r => r.Que)]))
            .OrderBy(p => p.Nombre, StringComparer.CurrentCulture).ToList();
        return new ParaRevisarDto(fecha, personas, conCostos);
    }

    /// <summary>
    /// Lo de una caja sin conexión que llegó ese día cuando su turno ya tenía corte Z (como en el resumen del día): las ventas, las entradas y
    /// salidas de efectivo y los abonos. Va a nombre del cajero de ese turno, que es a quien le cambia la cuenta de su corte.
    /// </summary>
    private async Task<List<(Guid? Quien, RenglonParaRevisarDto Renglon)>> DespuesDelCorteAsync(
        Guid sucursalId, DateTime desde, DateTime hasta, Func<Guid?, string?> caja, CancellationToken ct)
    {
        var turnos = db.Turnos.Where(t => t.SucursalId == sucursalId);
        var ventas = await db.Ventas.AsNoTracking().Where(v => v.SucursalId == sucursalId && v.FueraDeCorteUtc >= desde && v.FueraDeCorteUtc < hasta)
            .Select(v => new { v.TurnoId, v.CajaId, v.Serie, v.Folio, v.TotalCentavos, v.PagadaUtc, Llego = v.FueraDeCorteUtc!.Value }).ToListAsync(ct);
        var movimientos = await db.MovimientosCaja.AsNoTracking()
            .Where(m => m.FueraDeCorteUtc >= desde && m.FueraDeCorteUtc < hasta && turnos.Any(t => t.Id == m.TurnoId))
            .Select(m => new { m.TurnoId, m.Tipo, m.MontoCentavos, m.Motivo, m.FechaUtc, Llego = m.FueraDeCorteUtc!.Value }).ToListAsync(ct);
        var abonos = await db.Abonos.AsNoTracking().Where(a => a.SucursalId == sucursalId && a.FueraDeCorteUtc >= desde && a.FueraDeCorteUtc < hasta)
            .Select(a => new { a.TurnoId, a.CajaId, a.MontoCentavos, a.FechaUtc, Llego = a.FueraDeCorteUtc!.Value }).ToListAsync(ct);
        var ids = ventas.Select(v => v.TurnoId).Concat(movimientos.Select(m => m.TurnoId)).Concat(abonos.Select(a => a.TurnoId)).Distinct().ToList();
        if (ids.Count == 0)
            return [];
        var deTurno = await db.Turnos.AsNoTracking().Where(t => ids.Contains(t.Id)).ToDictionaryAsync(t => t.Id, t => (t.CajeroId, t.CajaId), ct);
        static string Hora(DateTime utc) => HoraMexico.ALocal(utc).ToString("HH:mm");
        const string SuCorte = "llegó cuando su turno ya tenía corte, y ese corte no la incluye";

        var lista = new List<(Guid? Quien, RenglonParaRevisarDto Renglon)>();
        void Agregar(Guid turnoId, DateTime llego, string detalle, long monto) =>
            lista.Add((deTurno[turnoId].CajeroId, new RenglonParaRevisarDto(HoraMexico.ALocal(llego), QueRevisar.DespuesDelCorte, detalle, monto,
                caja(deTurno[turnoId].CajaId), null, SinConexion: true)));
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
