using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Central;

namespace PapeleriaPos.Datos.Central;

/// <summary>Con qué se arma el corte que se cuadra, igual en los dos lados.</summary>
/// <param name="TomadoUtc">La hora de la tienda al tomar su resumen: el corte se arma con el reloj fijo en ella.</param>
/// <param name="Piloto">Si la tienda corta en eleventa: lo dice ella.</param>
public sealed record CorteQueSeCuadra(DateTime TomadoUtc, bool Piloto);

/// <summary>
/// El día como negocio, para el cuadre (docs/propuestas/central-cuadre.md, «El día cuadra como negocio»): el corte del día de hoy y de
/// los 7 anteriores, cada uno como partidas (<see cref="PartidasDelCorte"/>). Es un solo código para los dos lados: la tienda lo corre
/// sobre su base, en la misma lectura que su resumen, y el central sobre la réplica. No hay una segunda cuenta: es el corte de siempre
/// (<see cref="RegistroCorteDelDia.ArmarAsync"/>), con lo mismo en los dos lados.
/// <list type="bullet">
/// <item>La hora es la de la tienda (<see cref="CorteQueSeCuadra.TomadoUtc"/>), fija: «hoy», «de otro día» y lo esperado de un turno
/// abierto dan lo mismo en los dos lados, aunque el reloj de la tienda esté mal.</item>
/// <item>Sin cajas conectadas: lo que dicen los latidos no está en la base.</item>
/// <item>Con departamentos y con utilidad.</item>
/// </list>
/// Un día con más partidas de las que el contrato deja mandar (<see cref="ContratoDelCuadre.PartidasMaximas"/>: harían falta más de cien
/// turnos en un día) no entra en la lista, en ninguno de los dos lados: ese día no se compara y los demás sí. Si se mandara, el central
/// rechazaría el resumen entero, con todo y sus filas.
/// Solo lee.
/// </summary>
public static class DiasDelCuadre
{
    /// <summary>Hoy y los 7 anteriores.</summary>
    public const int Cuantos = ContratoDelCuadre.DiasMaximos;

    private static readonly IReadOnlyDictionary<Guid, PresenciaDeCaja> SinCajas = new Dictionary<Guid, PresenciaDeCaja>();

    /// <summary>
    /// Los días que se cuadran con esa hora, de hoy hacia atrás, en la hora de la tienda. Nada si la hora no es una fecha con la que
    /// se pueda armar un corte (un reloj en el año 1 o en el 9999).
    /// </summary>
    public static IReadOnlyList<DateOnly>? Fechas(DateTime tomadoUtc)
    {
        if (tomadoUtc.Year is < 2000 or > 9000)
            return null;
        var hoy = DateOnly.FromDateTime(HoraMexico.ALocal(EnUtc(tomadoUtc)));
        return Enumerable.Range(0, Cuantos).Select(i => hoy.AddDays(-i)).ToList();
    }

    /// <summary>
    /// Las partidas de cada día, leídas en una lectura que ya está abierta: la del resumen en la tienda, o una de la réplica en el
    /// central con el candado de su sucursal. Vacío si la hora no sirve (<see cref="Fechas"/>).
    /// </summary>
    /// <param name="conexion">La conexión de esa base, abierta.</param>
    /// <param name="lectura">La lectura en curso en esa conexión.</param>
    public static async Task<IReadOnlyList<DiaDelCuadre>> DeUnaLecturaAsync(SqliteConnection conexion, SqliteTransaction lectura, Guid sucursal,
        CorteQueSeCuadra corte, CancellationToken ct = default)
    {
        if (Fechas(corte.TomadoUtc) is not { } fechas)
            return [];
        // Un contexto propio sobre la misma conexión, con el reloj fijo: el de quien llama trae su propio reloj y no se puede cambiar.
        await using var db = new PosDbContext(new DbContextOptionsBuilder<PosDbContext>().UseSqlite(conexion).Options)
        {
            Reloj = new RelojFijo(EnUtc(corte.TomadoUtc)),
        };
        await db.Database.UseTransactionAsync(lectura, ct);
        try
        {
            var registro = new RegistroCorteDelDia(db);
            var dias = new List<DiaDelCuadre>(fechas.Count);
            foreach (var fecha in fechas)
            {
                ct.ThrowIfCancellationRequested();
                var delDia = await registro.ArmarAsync(sucursal, fecha, SinCajas, corte.Piloto, porDepartamento: true, conUtilidad: true, ct, conCuadreEleventa: false);
                if (PartidasDelCorte.De(delDia) is { Count: <= ContratoDelCuadre.PartidasMaximas } partidas)
                    dias.Add(new DiaDelCuadre(fecha, partidas));
                db.ChangeTracker.Clear();
                // Entre un día y otro se suelta el procesador: si algo más quiere correr, va primero.
                Thread.Yield();
            }
            return dias;
        }
        finally
        {
            await db.Database.UseTransactionAsync(null, CancellationToken.None);
        }
    }

    /// <summary>
    /// Compara los días de la tienda con los del central: de cada día que mandó la tienda y el central también armó, las partidas
    /// que no coinciden, por nombre. Devuelve los días distintos y cuántos se compararon. Un día que solo está en un lado no se
    /// compara: con la misma versión y la misma hora los dos arman los mismos.
    /// </summary>
    public static (IReadOnlyList<DiaDistinto> Distintos, int Comparados) Comparar(IReadOnlyList<DiaDelCuadre> deLaTienda, IReadOnlyList<DiaDelCuadre> delCentral)
    {
        var mios = delCentral.ToDictionary(d => d.Fecha, d => d.Partidas);
        var distintos = new List<DiaDistinto>();
        var comparados = 0;
        foreach (var suyo in deLaTienda.OrderByDescending(d => d.Fecha))
        {
            if (!mios.TryGetValue(suyo.Fecha, out var mio))
                continue;
            comparados++;
            if (PartidasDelCorte.Distintas(suyo.Partidas, mio) is { Count: > 0 } partidas)
                distintos.Add(new DiaDistinto(suyo.Fecha, partidas));
        }
        return (distintos, comparados);
    }

    /// <summary>Una hora que llegó en un JSON es UTC, diga lo que diga su tipo.</summary>
    private static DateTime EnUtc(DateTime hora) =>
        hora.Kind == DateTimeKind.Local ? hora.ToUniversalTime() : DateTime.SpecifyKind(hora, DateTimeKind.Utc);

    private sealed class RelojFijo(DateTime ahoraUtc) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(ahoraUtc, TimeSpan.Zero);
    }
}
