using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Ventas;
using PapeleriaPos.Servicio;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// La bandeja de eleventa después de meses de convivencia (auditoría 2, A11-58): la lista de la pantalla trae lo más viejo de cada cosa, así lo
/// por revisar no queda fuera cuando se juntan muchos pendientes, y los folios repetidos se cuentan aunque la lista venga cortada.
/// </summary>
public sealed class BandejaAMesesTests
{
    /// <summary>Renglones de la bandeja sin sus ventas (las llaves foráneas apagadas): la pantalla los enseña aunque falte la venta.</summary>
    private static async Task PonerAsync(ServicioDePrueba servicio, IEnumerable<EnvioAEleventa> envios)
    {
        await using var db = servicio.Base();
        await db.Database.OpenConnectionAsync();
        await db.Database.ExecuteSqlRawAsync("PRAGMA foreign_keys = OFF");
        db.EnviosAEleventa.AddRange(envios);
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Con_mas_de_cien_pendientes_lo_por_revisar_y_los_folios_repetidos_siguen_en_la_pantalla()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync();
        var ahora = DateTime.UtcNow;
        var pendientes = Enumerable.Range(0, EnvioVentasEleventa.MasViejosEnLaLista + 50).Select(i => new EnvioAEleventa
        {
            Tipo = TipoEnvioEleventa.Venta, VentaId = Guid.NewGuid(), Estado = EstadoEnvioEleventa.Pendiente, CreadoUtc = ahora.AddDays(-20).AddMinutes(i),
        }).ToList();
        var porRevisar = new EnvioAEleventa
        {
            Tipo = TipoEnvioEleventa.Venta, VentaId = Guid.NewGuid(), Estado = EstadoEnvioEleventa.PorRevisar, CreadoUtc = ahora.AddHours(-2),
            PorRevisarPorque = MotivoPorRevisar.AnotarAMano, PorRevisarUtc = ahora.AddHours(-2), Error = "Eleventa ya cortó ese turno",
        };
        var repetido = new EnvioAEleventa
        {
            Tipo = TipoEnvioEleventa.Venta, VentaId = Guid.NewGuid(), Estado = EstadoEnvioEleventa.Enviada, CreadoUtc = ahora.AddHours(-1),
            EnviadaUtc = ahora.AddHours(-1), TicketEleventa = 900, FolioEleventa = 900, FolioRepetido = true,
        };
        await PonerAsync(servicio, [.. pendientes, porRevisar, repetido]);

        var estado = (await servicio.Fabrica.CreateClient().GetFromJsonAsync<EstadoEnviosEleventaDto>("api/eleventa/envios"))!;

        Assert.Equal((150, 1, 1), (estado.Pendientes, estado.PorRevisar, estado.FoliosRepetidos));
        Assert.Contains(estado.PorAtender, e => e.Id == porRevisar.Id);
        Assert.Contains(estado.PorAtender, e => e.Id == repetido.Id);
        // De los pendientes, los cien más viejos: van en orden y el primero es el que detiene a los demás.
        Assert.Equal(pendientes.Take(EnvioVentasEleventa.MasViejosEnLaLista).Select(p => p.Id),
            estado.PorAtender.Where(e => e.Estado == EstadoEnvioEleventa.Pendiente).Select(e => e.Id));
    }
}
