using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Eleventa;
using PapeleriaPos.Nucleo.Ventas;
using PapeleriaPos.Pruebas.Datos;

namespace PapeleriaPos.Pruebas.Eleventa;

/// <summary>
/// Los tickets de la vuelta (<see cref="DevolucionesConEleventa.TicketsDeLaVueltaAsync"/>): los que mandó el puente en los últimos días y los
/// más viejos que esperan su anotación a mano. Con meses de historial en la bandeja la consulta tiene que seguir siendo de milisegundos: corre
/// en cada lectura, con el candado de la bandeja tomado (auditoría 2, A11-50).
/// </summary>
public sealed class TicketsDeLaVueltaTests
{
    private static readonly DateTime Ahora = new(2026, 10, 3, 18, 0, 0, DateTimeKind.Utc);

    /// <summary>Renglones de la bandeja sin sus ventas ni devoluciones (las llaves foráneas apagadas): solo se lee la bandeja.</summary>
    private static async Task PonerAsync(BaseEnMemoria pos, IEnumerable<EnvioAEleventa> envios)
    {
        await using var db = pos.Contexto();
        await db.Database.ExecuteSqlRawAsync("PRAGMA foreign_keys = OFF");
        db.EnviosAEleventa.AddRange(envios);
        await db.SaveChangesAsync();
    }

    private static EnvioAEleventa Enviada(Guid venta, int ticket, DateTime enviadaUtc) => new()
    {
        Tipo = TipoEnvioEleventa.Venta, VentaId = venta, Estado = EstadoEnvioEleventa.Enviada, CreadoUtc = enviadaUtc, EnviadaUtc = enviadaUtc,
        TicketEleventa = ticket, FolioEleventa = ticket,
    };

    private static EnvioAEleventa DevolucionPorRevisar(Guid venta, MotivoPorRevisar motivo, DateTime creadaUtc) => new()
    {
        Tipo = TipoEnvioEleventa.Devolucion, VentaId = venta, DevolucionId = Guid.NewGuid(), Estado = EstadoEnvioEleventa.PorRevisar,
        PorRevisarPorque = motivo, CreadoUtc = creadaUtc, PorRevisarUtc = creadaUtc,
    };

    [Fact]
    public async Task Trae_los_de_los_ultimos_dias_y_los_viejos_que_esperan_su_anotacion()
    {
        await using var pos = await BaseEnMemoria.CrearAsync();
        var (reciente, vieja, esperaAnotacion, otroMotivo) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        await PonerAsync(pos,
        [
            Enviada(reciente, 101, Ahora.AddDays(-3)),
            Enviada(vieja, 102, Ahora.AddDays(-40)),
            Enviada(esperaAnotacion, 103, Ahora.AddDays(-60)),
            Enviada(otroMotivo, 104, Ahora.AddDays(-60)),
            DevolucionPorRevisar(esperaAnotacion, MotivoPorRevisar.AnotarAMano, Ahora.AddDays(-50)),
            DevolucionPorRevisar(otroMotivo, MotivoPorRevisar.EleventaYaLoTenia, Ahora.AddDays(-50)),
        ]);

        await using var db = pos.Contexto();
        Assert.Equal([101, 103], (await DevolucionesConEleventa.TicketsDeLaVueltaAsync(db, Ahora)).Order());
    }

    /// <summary>
    /// Un año de ventas mandadas y cientos por revisar: antes la consulta recorría, por cada venta mandada, todo lo por revisar (segundos, y
    /// creciendo con el cuadrado). Ahora lee primero la lista corta de las que esperan.
    /// </summary>
    [Fact]
    public async Task Con_un_anio_de_historial_y_cientos_por_revisar_sigue_siendo_rapida()
    {
        await using var pos = await BaseEnMemoria.CrearAsync();
        const int ventas = 20_000, porRevisar = 1_500;
        var ids = Enumerable.Range(0, ventas).Select(_ => Guid.NewGuid()).ToList();
        await PonerAsync(pos, ids.Select((venta, i) => Enviada(venta, 1000 + i, Ahora.AddDays(-365).AddMinutes(i * 25))));
        // Por revisar de toda clase: devoluciones que esperan su anotación (de ventas viejas) y otras que no.
        await PonerAsync(pos, ids.Take(porRevisar).Select((venta, i) =>
            DevolucionPorRevisar(venta, i % 2 == 0 ? MotivoPorRevisar.AnotarAMano : MotivoPorRevisar.Otro, Ahora.AddDays(-200).AddMinutes(i))));

        await using var db = pos.Contexto();
        // La primera vez prepara la consulta: no cuenta.
        await DevolucionesConEleventa.TicketsDeLaVueltaAsync(db, Ahora);
        var cronometro = Stopwatch.StartNew();
        var tickets = await DevolucionesConEleventa.TicketsDeLaVueltaAsync(db, Ahora);
        cronometro.Stop();

        // Las de los últimos 31 días y las 750 viejas que esperan su anotación.
        var recientes = ids.Select((_, i) => Ahora.AddDays(-365).AddMinutes(i * 25)).Count(f => f >= Ahora.AddDays(-DevolucionesConEleventa.DiasDeLaVuelta));
        Assert.Equal(recientes + porRevisar / 2, tickets.Count);
        Assert.True(cronometro.Elapsed < TimeSpan.FromSeconds(1.5), $"Tardó {cronometro.Elapsed.TotalMilliseconds:0} ms.");
    }
}
