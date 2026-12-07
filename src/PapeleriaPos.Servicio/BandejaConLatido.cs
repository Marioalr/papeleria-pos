using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Datos;
using PapeleriaPos.Nucleo.Control;
using PapeleriaPos.Nucleo.Turnos;
using PapeleriaPos.Servicio.Telegram;

namespace PapeleriaPos.Servicio;

/// <summary>
/// La marca de 15 minutos por la bandeja (auditoría 2, 2G; docs/propuestas/sesion-y-tls.md, decisión 4): si una caja manda por la bandeja más de
/// 15 minutos de un turno mientras latía con la caja principal a la vista, el turno queda marcado (<see cref="MarcaDeLaBandeja"/>) y el corte
/// del día lo avisa. Quedarse sin conexión a propósito sería trabajar el turno entero sin sesión.
/// <para>
/// Se revisa cada vez que llega algo del turno por cualquiera de las seis rutas de la bandeja (<see cref="ApiContingencia"/>), con lo que ya
/// está guardado de ese turno y no con una cuenta en memoria: así da lo mismo en qué orden suba, y lo que sube dos veces cuenta una. De lo
/// hecho sin conexión (las ventas por la hora en que se cobraron, las entradas y salidas, los abonos, lo que la caja anotó en la bitácora, la
/// apertura del turno si se abrió sin conexión y su corte si se hizo así), se toma lo que cae en un tramo en que la caja latía con la red
/// buena y algo en la bandeja (<see cref="PresenciaCajas.Tramos"/>), con un minuto de holgura a cada lado. En cada tramo cuenta del primero
/// al último; se suman los tramos, y con más de 15 minutos se marca. Un latido con la bandeja vacía corta el tramo como uno en red lenta: dos
/// tropiezos cortos de red en el mismo turno no se juntan (revisión C1 del #369). Todo con el reloj de la caja: lo que sube y el latido lo
/// traen de ella.
/// </para>
/// <para>
/// Lo que no cubre (va en la propuesta): el latido, «lenta» y lo que tiene por subir los dice la caja, así que una caja alterada puede dejar
/// de latir, decir que está lenta o que su bandeja está vacía; lo del latido vive en memoria y se pierde al reiniciar el servicio (falla
/// hacia no marcar).
/// </para>
/// </summary>
public static class BandejaConLatido
{
    /// <summary>Lo que puede trabajar un turno por la bandeja con la caja principal a la vista sin que se marque (la marca es con más).</summary>
    public static readonly TimeSpan Umbral = TimeSpan.FromMinutes(15);

    /// <summary>La holgura a cada lado de un tramo: lo hecho justo antes del primer latido o justo después del último cuenta en él.</summary>
    public static readonly TimeSpan Holgura = TimeSpan.FromMinutes(1);

    /// <summary>
    /// Revisa el turno con lo que ya llegó de él y, si toca, le pone la marca (una vez). Sin tramos de su caja (no latió con algo en la
    /// bandeja, o el servicio se reinició), no hay nada que revisar.
    /// </summary>
    public static async Task RevisarAsync(PosDbContext db, PresenciaCajas presencia, Guid turnoId, CancellationToken ct = default)
    {
        if (await db.Turnos.AsNoTracking().FirstOrDefaultAsync(t => t.Id == turnoId, ct) is not { } turno)
            return;
        var tramos = presencia.Tramos(turno.CajaId);
        if (tramos.Count == 0 || await MarcaDeLaBandeja.TieneAsync(db, turno.Id, ct))
            return;
        if (ConLatido(await HorasSinConexionAsync(db, turno, ct), tramos) > Umbral)
            await MarcaDeLaBandeja.AnotarAsync(db, turno, ct);
    }

    /// <summary>
    /// Cuánto de lo hecho cae en los tramos en que la caja latió con algo en la bandeja: en cada tramo (con su holgura), del primero al último,
    /// y la suma de todos.
    /// Cada hora cuenta en un solo tramo. Los tramos van en orden y no se enciman (<see cref="PresenciaCajas.Latio"/>).
    /// </summary>
    public static TimeSpan ConLatido(IEnumerable<DateTime> horas, IReadOnlyList<PresenciaCajas.Tramo> tramos)
    {
        var ordenadas = horas.Order().ToList();
        var total = TimeSpan.Zero;
        var i = 0;
        foreach (var tramo in tramos)
        {
            var (desde, hasta) = (tramo.DesdeUtc - Holgura, tramo.HastaUtc + Holgura);
            while (i < ordenadas.Count && ordenadas[i] < desde)
                i++;
            if (i == ordenadas.Count || ordenadas[i] > hasta)
                continue;
            var primera = ordenadas[i];
            var ultima = primera;
            while (i < ordenadas.Count && ordenadas[i] <= hasta)
                ultima = ordenadas[i++];
            total += ultima - primera;
        }
        return total;
    }

    /// <summary>
    /// La hora de cada cosa del turno hecha sin conexión, como está guardada (con el reloj de la caja). De la bitácora, solo lo que anotó la
    /// caja: no lo que el servicio escribió al revisarlo (el renglón del día que llega, lo pasado que queda «Por revisar»), que lleva la hora
    /// de la caja principal. Todo lo «Por revisar» se deja fuera, también el renglón que anotó la caja y el servicio pasó a «Por revisar» al
    /// recibirlo, aunque ese conserva la hora de la caja: falla hacia no marcar (nota N2 del #369).
    /// </summary>
    private static async Task<List<DateTime>> HorasSinConexionAsync(PosDbContext db, Turno turno, CancellationToken ct)
    {
        var horas = new List<DateTime>();
        if (turno.AbiertoEnContingencia)
            horas.Add(turno.AbiertoUtc);
        horas.AddRange(await db.Ventas.AsNoTracking().Where(v => v.TurnoId == turno.Id && v.EnContingencia && v.PagadaUtc != null)
            .Select(v => v.PagadaUtc!.Value).ToListAsync(ct));
        horas.AddRange(await db.MovimientosCaja.AsNoTracking().Where(m => m.TurnoId == turno.Id && m.EnContingencia).Select(m => m.FechaUtc).ToListAsync(ct));
        horas.AddRange(await db.Abonos.AsNoTracking().Where(a => a.TurnoId == turno.Id && a.EnContingencia).Select(a => a.FechaUtc).ToListAsync(ct));
        horas.AddRange(await db.Cortes.AsNoTracking().Where(c => c.TurnoId == turno.Id && c.Tipo == TipoCorte.Z && c.EnContingencia)
            .Select(c => c.FechaUtc).ToListAsync(ct));
        var renglones = db.Bitacora.AsNoTracking().Where(b => b.SucursalId == turno.SucursalId && b.CajaId == turno.CajaId && b.EnContingencia
            && b.Resultado != ResultadoBitacora.PorRevisar && b.FechaUtc >= turno.AbiertoUtc);
        if (turno.CerradoUtc is { } cerrado)
            renglones = renglones.Where(b => b.FechaUtc <= cerrado);
        horas.AddRange((await renglones.Select(b => new { b.FechaUtc, b.Detalle }).ToListAsync(ct))
            .Where(b => !b.Detalle.Contains(RevisionDeLaBandeja.LoAnotoLaCaja, StringComparison.Ordinal)).Select(b => b.FechaUtc));
        return horas;
    }
}
