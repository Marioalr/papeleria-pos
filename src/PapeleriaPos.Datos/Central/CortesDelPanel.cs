using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Contratos;

namespace PapeleriaPos.Datos.Central;

/// <summary>
/// Consultas de cortes para el panel mínimo de solo consulta del central (docs/propuestas/central-panel.md, §1, §2 y paso P3):
/// exige un <see cref="PaseDelPanel"/>, lee la réplica en modo de solo lectura mediante <see cref="LecturaDeReplicas"/> (una sola
/// transacción consistente, tope de concurrencia y tiempo), reutiliza las cuentas de la tienda (<see cref="RegistroCorteDelDia"/>
/// y <see cref="HistorialDeCortes.DelDiaSinPermisoAsync"/>) y nunca expone costos ni utilidad cuando el pase no tiene
/// <see cref="PaseDelPanel.VerCostosYGanancia"/>.
/// </summary>
public sealed class CortesDelPanel
{
    private static readonly IReadOnlyDictionary<Guid, PresenciaDeCaja> SinPresencias =
        new Dictionary<Guid, PresenciaDeCaja>();

    private readonly LecturaDeReplicas _lectura;
    private readonly TimeProvider _reloj;

    public CortesDelPanel(LecturaDeReplicas lectura, TimeProvider? reloj = null)
    {
        ArgumentNullException.ThrowIfNull(lectura);
        _lectura = lectura;
        _reloj = reloj ?? TimeProvider.System;
    }

    /// <summary>Hoy en la sucursal según el reloj del central pasado a la hora de México.</summary>
    public DateOnly Hoy => DateOnly.FromDateTime(HoraMexico.ALocal(_reloj.GetUtcNow().UtcDateTime));

    /// <summary>
    /// Arma el corte del día de la sucursal del <paramref name="pase"/> para <paramref name="fecha"/> (vacío: hoy).
    /// Devuelve <c>null</c> si la réplica aún no existe.
    /// </summary>
    public Task<CorteDelDiaDto?> CorteDelDiaAsync(
        PaseDelPanel pase,
        DateOnly? fecha = null,
        bool? cortaEnEleventa = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(pase);
        var hoy = Hoy;
        var dia = fecha ?? hoy;
        if (dia > hoy)
            throw new ArgumentException(RegistroCorteDelDia.TodaviaNoLlega);

        var piloto = cortaEnEleventa ?? false;
        var conUtilidad = pase.VerCostosYGanancia;

        return _lectura.LeerAsync(pase, (db, innerCt) =>
            new RegistroCorteDelDia(db).ArmarAsync(
                pase.SucursalId,
                dia,
                SinPresencias,
                piloto: piloto,
                porDepartamento: true,
                conUtilidad: conUtilidad,
                ct: innerCt),
            ct);
    }

    /// <summary>
    /// Lista los turnos de un día (vacío: hoy) con su corte Z, filtrables por caja y cajero, para la sucursal del
    /// <paramref name="pase"/>. Devuelve <c>null</c> si la réplica aún no existe.
    /// </summary>
    public Task<HistorialCortesDto?> HistorialAsync(
        PaseDelPanel pase,
        DateOnly? fecha = null,
        Guid? cajaId = null,
        Guid? cajeroId = null,
        bool? cortaEnEleventa = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(pase);
        var hoy = Hoy;
        var dia = fecha ?? hoy;
        if (dia > hoy)
            throw new ArgumentException("Ese día todavía no llega: elige hoy o uno de antes.");

        var piloto = cortaEnEleventa ?? false;

        return _lectura.LeerAsync(pase, (db, innerCt) =>
            new HistorialDeCortes(db).DelDiaSinPermisoAsync(
                pase.SucursalId,
                dia,
                cajaId,
                cajeroId,
                piloto: piloto,
                ct: innerCt),
            ct);
    }
}
