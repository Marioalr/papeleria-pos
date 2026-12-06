using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Eleventa;
using PapeleriaPos.Eleventa.Importacion;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Historico;
using PapeleriaPos.Nucleo.Ventas;
using PapeleriaPos.Pruebas.Eleventa;
using static PapeleriaPos.Pruebas.Servicio.PilotoDePrueba;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// Lo cobrado en eleventa, al historial poco a poco, con la lectura de cada vuelta contra el Firebird de prueba (auditoría 2, D12): la
/// caja 2 vende por el puente y eleventa vende lo suyo, de hoy y de semanas atrás. El historial queda con lo de eleventa, una vez, sin lo
/// del puente (aunque la bandeja no sepa todavía su número); lo devuelto después allá se le baja, y la marca solo se mueve con una
/// lectura que se aplicó.
/// </summary>
public sealed class HistorialPorTramosConEleventaTests
{
    /// <summary>El piloto que lee eleventa, con el historial de 14 días por vuelta (en las pruebas del servicio va apagado).</summary>
    private static (string, string)[] ConHistorial(ServidorEleventa e) => [.. Ajustes(e, leer: true), ("Eleventa:DiasDeHistorialPorVuelta", "14")];

    /// <summary>Una venta de plumas (el producto 10, $9) como la escribe una caja de eleventa al cobrar.</summary>
    private static VentaParaEleventa Plumas(DateTime cobrada, int plumas) =>
        new(cobrada.AddMinutes(-1), cobrada, 100, new TurnoParaEleventa(HoraLocal(90), 500), [new ArticuloParaEleventa(10, "Pluma", plumas, 9m * plumas)]);

    private static readonly CajaEnEleventa Principal = new(1, 7);

    /// <summary>El historial de eleventa: cada ticket (su número en eleventa) con su venta.</summary>
    private static async Task<Dictionary<int, VentaHistorica>> HistorialAsync(ServicioDePrueba servicio)
    {
        await using var db = servicio.Base();
        var mapeos = await db.MapeosImportacion.Where(m => m.Origen == VentasDeEleventa.Origen && m.Entidad == nameof(VentaHistorica)).ToListAsync();
        var ids = mapeos.Select(m => m.IdNuevo).ToList();
        var ventas = await db.VentasHistoricas.Include(v => v.Lineas).Where(v => ids.Contains(v.Id)).ToDictionaryAsync(v => v.Id);
        return mapeos.ToDictionary(m => int.Parse(m.IdOrigen), m => ventas[m.IdNuevo]);
    }

    private static async Task<HistorialDeEleventa?> MarcaAsync(ServicioDePrueba servicio)
    {
        await using var db = servicio.Base();
        return await db.HistorialesDeEleventa.SingleOrDefaultAsync();
    }

    /// <summary>Los tickets cobrados en eleventa (con su total) y, de ellos, los que escribió el puente (los de las ventas de la caja 2).</summary>
    private static async Task<(Dictionary<int, long> Cobrados, HashSet<int> DelPuente)> EleventaAsync(EleventaDePrueba e, ServicioDePrueba servicio)
    {
        var cobrados = (await e.FilasAsync("SELECT ID, TOTAL FROM VENTATICKETS WHERE VENDIDO_EN IS NOT NULL"))
            .ToDictionary(f => Convert.ToInt32(f["ID"]), f => ReglasEleventa.Centavos(Convert.ToDouble(f["TOTAL"] ?? 0.0)));
        await using var db = servicio.Base();
        var delPuente = (await db.EnviosAEleventa.Where(x => x.Tipo == TipoEnvioEleventa.Venta && x.TicketEleventa != null)
            .Select(x => x.TicketEleventa!.Value).ToListAsync()).ToHashSet();
        return (cobrados, delPuente);
    }

    [FactConFirebird]
    public async Task Lo_cobrado_en_eleventa_llega_poco_a_poco_sin_lo_que_mando_el_puente_y_lo_devuelto_despues_se_le_baja()
    {
        var (e, _) = await PilotoDePrueba.EleventaAsync();
        await using var eleventa = e;
        // Eleventa vendió hace 20 y hace 40 días (además del folio 41 de hace tres horas).
        var hace20 = await EnvioEleventa.MandarAsync(e.Conexion, Principal, Plumas(HoraLocal(20 * 24 * 60), 2));
        var hace40 = await EnvioEleventa.MandarAsync(e.Conexion, Principal, Plumas(HoraLocal(40 * 24 * 60), 3));
        await using var servicio = await ServicioDePrueba.CrearAsync(ConHistorial(e.Servidor));
        var c = await AbrirAsync(servicio, await MapearAsync(servicio));
        // La primera vuelta: hoy y dos semanas atrás.
        await EsperarPrimeraLecturaAsync(c);
        Assert.Equal(HoraMexico.AUtc(HoraMexico.ALocal(DateTime.UtcNow).Date.AddDays(-14)), (await MarcaAsync(servicio))!.CompletoDesdeUtc);

        // La caja 2 vende por el puente y eleventa vende lo suyo.
        await CobrarAsync(c, plumas: 1);
        await CobrarAsync(c, plumas: 2);
        await MandarAsync(c);
        var deHoy = await EnvioEleventa.MandarAsync(e.Conexion, Principal, Plumas(HoraLocal(1), 4));
        // Dos vueltas más: lo de hace 20 días y lo de hace 40, donde está el primer ticket.
        await LeerAsync(c);
        await LeerAsync(c);
        var marca = (await MarcaAsync(servicio))!;
        Assert.True(marca.LlegoAlInicio);

        var (cobrados, delPuente) = await EleventaAsync(e, servicio);
        var historial = await HistorialAsync(servicio);
        Assert.Equal(2, delPuente.Count);
        Assert.Equal(cobrados.Keys.Except(delPuente).Order(), historial.Keys.Order());
        Assert.Contains(hace40.TicketId, historial.Keys);
        Assert.Equal(cobrados.Where(x => !delPuente.Contains(x.Key)).Sum(x => x.Value), historial.Values.Sum(v => v.TotalCentavos));

        // En eleventa se devuelve una pluma del de hace 20 días: la siguiente vuelta se la baja, con el mismo Id.
        await EnvioEleventa.DevolverAsync(e.Conexion, Principal, new DevolucionParaEleventa(hace20.TicketId, false, HoraLocal(0),
            new TurnoParaEleventa(HoraLocal(90), 500), [new ArticuloDevuelto(10, "Pluma", 1, 9)]));
        await LeerAsync(c);
        var despues = await HistorialAsync(servicio);
        Assert.Equal((historial[hace20.TicketId].Id, 900L), (despues[hace20.TicketId].Id, despues[hace20.TicketId].TotalCentavos));
        Assert.Equal(historial[deHoy.TicketId].Id, despues[deHoy.TicketId].Id);
        Assert.Equal(historial.Count, despues.Count);
    }

    [FactConFirebird]
    public async Task Un_ticket_que_ya_esta_en_eleventa_con_la_marca_del_puente_sin_que_la_bandeja_guarde_su_numero_no_entra_al_historial()
    {
        var (e, _) = await PilotoDePrueba.EleventaAsync();
        await using var eleventa = e;
        await using var servicio = await ServicioDePrueba.CrearAsync(ConHistorial(e.Servidor));
        var c = await AbrirAsync(servicio, await MapearAsync(servicio));
        await EsperarPrimeraLecturaAsync(c);
        var venta = await CobrarAsync(c, plumas: 2);
        await MandarAsync(c);
        int ticket;
        // La orilla: el puente ya la escribió en eleventa (con su marca), pero la bandeja todavía no guarda su número (como si la red se
        // hubiera cortado justo después de escribirla).
        await using (var db = servicio.Base())
        {
            var envio = await db.EnviosAEleventa.SingleAsync(x => x.Tipo == TipoEnvioEleventa.Venta && x.VentaId == venta.VentaId);
            ticket = envio.TicketEleventa!.Value;
            (envio.Estado, envio.TicketEleventa, envio.FolioEleventa, envio.EnviadaUtc) = (EstadoEnvioEleventa.Pendiente, null, null, null);
            await db.SaveChangesAsync();
        }
        var deEleventa = await EnvioEleventa.MandarAsync(e.Conexion, Principal, Plumas(HoraLocal(0), 1));

        await LeerAsync(c);

        // La bandeja seguía sin su número cuando se leyó.
        Assert.Null(await SinIntentoAMediasAsync(servicio.Fabrica.Services, async () =>
        {
            await using var db = servicio.Base();
            return await db.EnviosAEleventa.Where(x => x.Tipo == TipoEnvioEleventa.Venta && x.VentaId == venta.VentaId).Select(x => x.TicketEleventa).SingleAsync();
        }));
        var historial = await HistorialAsync(servicio);
        Assert.DoesNotContain(ticket, historial.Keys);
        Assert.Contains(deEleventa.TicketId, historial.Keys);
    }

    [FactConFirebird]
    public async Task Si_la_lectura_no_se_puede_hacer_la_marca_del_historial_no_se_mueve()
    {
        var (e, _) = await PilotoDePrueba.EleventaAsync();
        await using var eleventa = e;
        await using var servicio = await ServicioDePrueba.CrearAsync(ConHistorial(e.Servidor));
        var c = await AbrirAsync(servicio, await MapearAsync(servicio));
        await EsperarPrimeraLecturaAsync(c);
        var antes = (await MarcaAsync(servicio))!;

        // Algo que hace tronar la lectura (como un cambio en la base): lo cobrado después no llega y la marca se queda.
        await e.EjecutarAsync("ALTER TABLE PRODUCTOS ALTER COLUMN DESCRIPCION TO DESCRIPCION_ANTES");
        var nuevo = await EnvioEleventa.MandarAsync(e.Conexion, Principal, Plumas(HoraLocal(0), 1));
        Assert.Equal(System.Net.HttpStatusCode.Accepted, (await c.Http.PostAsync("api/eleventa/leer", null)).StatusCode);
        await EsperarAsync(async () => (await c.Http.GetFromJsonAsync<EstadoEleventaDto>("api/eleventa"))!, x => x.Error is not null);
        var sinLeer = (await MarcaAsync(servicio))!;
        Assert.Equal((antes.HastaUtc, antes.ActualizadoUtc), (sinLeer.HastaUtc, sinLeer.ActualizadoUtc));
        Assert.DoesNotContain(nuevo.TicketId, (await HistorialAsync(servicio)).Keys);

        // Ya se puede leer: llega y la marca avanza.
        await e.EjecutarAsync("ALTER TABLE PRODUCTOS ALTER COLUMN DESCRIPCION_ANTES TO DESCRIPCION");
        await LeerAsync(c);
        Assert.True((await MarcaAsync(servicio))!.HastaUtc > antes.HastaUtc);
        Assert.Contains(nuevo.TicketId, (await HistorialAsync(servicio)).Keys);
    }
}
