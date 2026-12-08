using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PapeleriaPos.Eleventa;
using PapeleriaPos.Eleventa.Importacion;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Avisos;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Historico;
using PapeleriaPos.Nucleo.Ventas;
using PapeleriaPos.Pruebas.Eleventa;
using PapeleriaPos.Servicio;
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

    /// <summary>Lo que dice la pantalla del puente con el respaldo de eleventa obligatorio y sin la ruta de gbak: no se le manda nada.</summary>
    private const string SinRespaldo = "No se manda nada a eleventa: falta configurar su respaldo. La venta sigue; avísale al dueño.";

    /// <summary>
    /// La orilla: el puente ya escribió la venta en eleventa (con su marca), pero la bandeja no guarda su número (como si la red se hubiera
    /// cortado justo después de escribirla). La lectura no la mete al historial.
    /// <para>
    /// Dos vidas del servicio sobre la misma base. En la primera se cobra y el puente la escribe. Al desecharla se detienen su bandeja y su
    /// lectura, y ya nada de ella corre. Entonces la prueba le quita a la bandeja el número. La segunda vida lee con el respaldo de eleventa
    /// obligatorio y sin la ruta de gbak: así no escribe en eleventa (<see cref="OpcionesEleventa.RespaldoObligatorio"/>; lo dice la
    /// pantalla del puente). Su bandeja corre, pero no busca la venta por su marca ni le vuelve a poner su número antes de la lectura. Con un
    /// solo servicio, la vuelta que despertó «mandar» podía leer la bandeja después de que la prueba le quitó el número y ponérselo otra vez
    /// (la carrera que salió en el CI, siempre en el guardia de abajo).
    /// </para>
    /// </summary>
    [FactConFirebird]
    public async Task Un_ticket_que_ya_esta_en_eleventa_con_la_marca_del_puente_sin_que_la_bandeja_guarde_su_numero_no_entra_al_historial()
    {
        var (e, _) = await PilotoDePrueba.EleventaAsync();
        await using var eleventa = e;
        await using var servicio = await ServicioDePrueba.CrearAsync(ConHistorial(e.Servidor));
        var variante = await MapearAsync(servicio);
        async Task<EnvioAEleventa> EnvioAsync(Guid venta)
        {
            await using var db = servicio.Base();
            return await db.EnviosAEleventa.AsNoTracking().SingleAsync(x => x.Tipo == TipoEnvioEleventa.Venta && x.VentaId == venta);
        }

        // La primera vida: el puente la escribe en eleventa y la bandeja guarda su número.
        Caja c;
        Guid venta;
        int ticket;
        await using (var primera = servicio.Fabrica.WithWebHostBuilder(_ => { }))
        {
            c = await AbrirAsync(primera.CreateClient(), variante);
            await EsperarPrimeraLecturaAsync(c);
            venta = (await CobrarAsync(c, plumas: 2)).VentaId!.Value;
            await MandarAsync(c);
            ticket = Assert.IsType<int>((await EnvioAsync(venta)).TicketEleventa);
        }

        // Ya sin la primera vida, la orilla: la bandeja no guarda su número.
        await using (var db = servicio.Base())
        {
            var envio = await db.EnviosAEleventa.SingleAsync(x => x.Tipo == TipoEnvioEleventa.Venta && x.VentaId == venta);
            (envio.Estado, envio.TicketEleventa, envio.FolioEleventa, envio.EnviadaUtc) = (EstadoEnvioEleventa.Pendiente, null, null, null);
            await db.SaveChangesAsync();
        }
        var deEleventa = await EnvioEleventa.MandarAsync(e.Conexion, Principal, Plumas(HoraLocal(0), 1));

        // La segunda vida no escribe en eleventa. Si algún día su bandeja la buscara por su marca aun sin respaldo, la prueba falla aquí y
        // no en el guardia de abajo.
        await using var segunda = servicio.Fabrica.WithWebHostBuilder(b => b.UseSetting("Eleventa:RespaldoObligatorio", "true").UseSetting("Eleventa:Gbak", ""));
        c = c with { Http = segunda.CreateClient() };
        var pantalla = await Leer<PuenteEleventaDto>(await c.Http.GetAsync("api/eleventa/pantalla"));
        Assert.True(pantalla.Respaldo == SinRespaldo,
            $"La segunda vida tenía que quedarse sin escribir en eleventa (respaldo obligatorio y sin gbak); la pantalla dice: «{pantalla.Respaldo}».");
        await EsperarPrimeraLecturaAsync(c);
        var antes = await EnvioAsync(venta);
        Assert.True(antes is { Estado: EstadoEnvioEleventa.Pendiente, TicketEleventa: null },
            $"La bandeja de la segunda vida no debía tocar la venta: quedó {antes.Estado}, con el ticket {antes.TicketEleventa}.");

        await LeerAsync(c);

        // La bandeja seguía sin su número cuando se leyó.
        Assert.Null(await SinIntentoAMediasAsync(segunda.Services, async () => (await EnvioAsync(venta)).TicketEleventa));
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

        // Algo que hace tronar la lectura (como un cambio en la base): lo cobrado después no llega y la marca se queda. El ticket se escribe
        // antes del cambio: escribirlo también lee esa columna, y cuándo la ve cambiada esa misma conexión lo decide Firebird.
        var nuevo = await EnvioEleventa.MandarAsync(e.Conexion, Principal, Plumas(HoraLocal(0), 1));
        await e.EjecutarAsync("ALTER TABLE PRODUCTOS ALTER COLUMN DESCRIPCION TO DESCRIPCION_ANTES");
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

    /// <summary>
    /// La lectura se aplica pero el historial no (revisión del PR #371): la marca no se mueve, lo cobrado no entra y el «!» lo dice, con hasta
    /// cuándo cuentan lo de eleventa los reportes y el sugerido. Una lectura sin el historial (la de quien acepta un conteo) no lo quita, porque
    /// no lo probó; la primera que sí lo aplica, sí.
    /// </summary>
    [FactConFirebird]
    public async Task Si_el_historial_no_se_puede_aplicar_la_marca_no_se_mueve_y_el_signo_lo_dice_hasta_que_se_aplica()
    {
        var (e, _) = await PilotoDePrueba.EleventaAsync();
        await using var eleventa = e;
        await using var servicio = await ServicioDePrueba.CrearAsync(ConHistorial(e.Servidor));
        var c = await AbrirAsync(servicio, await MapearAsync(servicio));
        await EsperarPrimeraLecturaAsync(c);
        var antes = (await MarcaAsync(servicio))!;
        async Task<List<AvisoDto>> SignoAsync() =>
            [.. (await c.Http.GetFromJsonAsync<List<AvisoDto>>($"api/sucursales/{c.Datos.SucursalId}/avisos?cajaId={c.Datos.Id}"))!
                .Where(a => a.Clave == LecturaEleventa.ClaveDeLaLectura + "historial")];
        async Task MarcaQueTruenaAsync(bool truena)
        {
            await using var db = servicio.Base();
            await db.Database.ExecuteSqlRawAsync(truena
                ? "CREATE TRIGGER prueba_la_marca_truena BEFORE UPDATE ON HistorialesDeEleventa BEGIN SELECT RAISE(ABORT, 'la marca no se puede guardar'); END"
                : "DROP TRIGGER prueba_la_marca_truena");
        }

        // Algo que hace tronar el guardado del historial y nada más (la marca va en la misma transacción que lo cobrado).
        await MarcaQueTruenaAsync(true);
        var nuevo = await EnvioEleventa.MandarAsync(e.Conexion, Principal, Plumas(HoraLocal(0), 1));
        await LeerAsync(c);

        var sinAplicar = (await MarcaAsync(servicio))!;
        Assert.Equal((antes.HastaUtc, antes.ActualizadoUtc), (sinAplicar.HastaUtc, sinAplicar.ActualizadoUtc));
        Assert.DoesNotContain(nuevo.TicketId, (await HistorialAsync(servicio)).Keys);
        var aviso = Assert.Single(await SignoAsync());
        Assert.Equal(NivelAviso.Atencion, aviso.Nivel);
        Assert.Contains($"solo hasta el {HoraMexico.ALocal(antes.HastaUtc):dd/MM/yyyy HH:mm}", aviso.Texto);

        // Una lectura sin el historial no lo quita.
        Assert.Null(await ((ILecturaFresca)servicio.Fabrica.Services.GetRequiredService<LecturaEleventa>()).LeerAsync(CancellationToken.None));
        Assert.Single(await SignoAsync());

        // Ya se puede guardar: la siguiente lectura lo aplica, la marca avanza y el «!» se quita.
        await MarcaQueTruenaAsync(false);
        await LeerAsync(c);
        Assert.True((await MarcaAsync(servicio))!.HastaUtc > antes.HastaUtc);
        Assert.Contains(nuevo.TicketId, (await HistorialAsync(servicio)).Keys);
        Assert.Empty(await SignoAsync());
    }

    /// <summary>
    /// Una venta de la caja 2 que alguien anotó a mano en eleventa, y dos tickets de allá (de la caja del puente, con su total, a esa hora) que
    /// pueden ser ella (auditoría 2, D12): los dos entran al historial y el «!» lo dice. En la pantalla del puente se leen en vivo: «Es esta» saca
    /// ese del historial y apaga el «!»; volver a decidir regresa el de antes; si uno ya no está en eleventa, solo queda «Ninguna es», que trae de
    /// vuelta el que se había elegido.
    /// </summary>
    [FactConFirebird]
    public async Task Una_venta_a_mano_con_dos_tickets_que_pueden_ser_ella_se_decide_en_la_pantalla_del_puente()
    {
        var (e, _) = await PilotoDePrueba.EleventaAsync();
        await using var eleventa = e;
        await using var servicio = await ServicioDePrueba.CrearAsync(ConHistorial(e.Servidor));
        var c = await AbrirAsync(servicio, await MapearAsync(servicio));
        await EsperarPrimeraLecturaAsync(c);
        var dueno = await Leer<SesionDto>(await c.Http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("dueno", "3333")));
        // Se cobró aquí hace 20 minutos sin llegar a eleventa (la bandeja estaba ocupada) y se marcó «a mano» 5 minutos después.
        Guid venta;
        using (await servicio.Fabrica.Services.GetRequiredService<EnvioVentasEleventa>().CandadoAsync(CancellationToken.None))
        {
            venta = (await CobrarAsync(c, plumas: 1)).VentaId!.Value;
            await using var db = servicio.Base();
            await db.Ventas.Where(v => v.Id == venta).ExecuteUpdateAsync(u => u.SetProperty(v => v.PagadaUtc, DateTime.UtcNow.AddMinutes(-20)));
            await db.EnviosAEleventa.Where(x => x.Tipo == TipoEnvioEleventa.Venta && x.VentaId == venta)
                .ExecuteUpdateAsync(u => u.SetProperty(x => x.Estado, EstadoEnvioEleventa.AMano).SetProperty(x => x.EnviadaUtc, DateTime.UtcNow.AddMinutes(-15)));
        }
        var caja2 = new CajaEnEleventa(CajaEleventa, 7, AbreTurno: false);
        var uno = (await EnvioEleventa.MandarAsync(e.Conexion, caja2, Plumas(HoraLocal(19), 1))).TicketId;
        var otro = (await EnvioEleventa.MandarAsync(e.Conexion, caja2, Plumas(HoraLocal(18), 1))).TicketId;
        async Task<List<AvisoDto>> SignoAsync() =>
            [.. (await c.Http.GetFromJsonAsync<List<AvisoDto>>($"api/sucursales/{c.Datos.SucursalId}/avisos?cajaId={c.Datos.Id}"))!
                .Where(a => a.Clave == LecturaEleventa.ClaveDeLaLectura + "a-mano")];
        async Task<RevisionAManoDto> RevisionAsync() => await Leer<RevisionAManoDto>(await c.Http.GetAsync($"api/eleventa/a-mano/{venta}?usuarioId={dueno.UsuarioId}"));
        Task<HttpResponseMessage> DecidirAsync(int? ticket) =>
            c.Http.PostAsJsonAsync($"api/eleventa/a-mano/{venta}/decision", new SolicitudDecisionAMano(dueno.UsuarioId, ticket));

        await LeerAsync(c);

        Assert.Contains(uno, (await HistorialAsync(servicio)).Keys);
        Assert.Contains(otro, (await HistorialAsync(servicio)).Keys);
        Assert.Single(await SignoAsync());
        var pantalla = (await c.Http.GetFromJsonAsync<PuenteEleventaDto>("api/eleventa/pantalla"))!;
        Assert.Equal(venta, Assert.Single(pantalla.PorRevisar, p => p.AManoId is not null).AManoId);
        var enVivo = await RevisionAsync();
        Assert.Equal((false, (string?)null), (enVivo.SoloNingunaEs, enVivo.Nota));
        Assert.Equal([uno, otro], enVivo.Candidatos.Select(x => x.Ticket));
        Assert.All(enVivo.Candidatos, x => Assert.Equal((900L, false), (x.TotalCentavos, x.YaNoEsta)));

        // «Es esta» el primero: sale del historial y el «!» se apaga.
        Assert.Equal(HttpStatusCode.NoContent, (await DecidirAsync(uno)).StatusCode);
        var historial = await HistorialAsync(servicio);
        Assert.DoesNotContain(uno, historial.Keys);
        Assert.Contains(otro, historial.Keys);
        Assert.Empty(await SignoAsync());
        Assert.StartsWith("Es el ticket #", Assert.Single((await c.Http.GetFromJsonAsync<PuenteEleventaDto>("api/eleventa/pantalla"))!.AManoRevisadas!).Decision);
        // La siguiente lectura no lo regresa.
        await LeerAsync(c);
        Assert.DoesNotContain(uno, (await HistorialAsync(servicio)).Keys);

        // Se vuelve a decidir: era el otro. El primero regresa.
        Assert.Equal(HttpStatusCode.NoContent, (await DecidirAsync(otro)).StatusCode);
        historial = await HistorialAsync(servicio);
        Assert.Contains(uno, historial.Keys);
        Assert.DoesNotContain(otro, historial.Keys);

        // En eleventa se borra el primero: solo queda «Ninguna es», y el otro regresa al historial.
        await e.EjecutarAsync("DELETE FROM VENTATICKETS_ARTICULOS WHERE TICKET_ID = @id", ("id", uno));
        await e.EjecutarAsync("DELETE FROM VENTATICKETS WHERE ID = @id", ("id", uno));
        var sinUno = await RevisionAsync();
        Assert.True(sinUno.SoloNingunaEs);
        Assert.Contains("ya no está en eleventa", sinUno.Nota);
        Assert.Equal((true, false), (sinUno.Candidatos.Single(x => x.Ticket == uno).YaNoEsta, sinUno.Candidatos.Single(x => x.Ticket == otro).YaNoEsta));
        Assert.Equal(HttpStatusCode.BadRequest, (await DecidirAsync(uno)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await DecidirAsync(null)).StatusCode);
        Assert.Contains(otro, (await HistorialAsync(servicio)).Keys);
        Assert.True((await RevisionAsync()).NingunaElegida);
    }
}
