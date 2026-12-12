using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using PapeleriaPos.Eleventa;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Interfaz.Componentes;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Control;
using PapeleriaPos.Nucleo.Ventas;
using PapeleriaPos.Pruebas.Eleventa;
using PapeleriaPos.Pruebas.Interfaz;
using static PapeleriaPos.Pruebas.Servicio.PilotoDePrueba;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// Los respaldos de eleventa en la caja 2 (docs/migracion-eleventa.md, «Los respaldos de eleventa»), contra un eleventa que
/// no contesta y con un gbak de mentiras: el respaldo del día antes de lo primero que se manda (sin él, por omisión, no se
/// manda nada y la pantalla dice por qué), y el puente detenido, que solo se reanuda a mano.
/// </summary>
public sealed class RespaldoDelPilotoTests
{
    private static (string, string)[] ConRespaldo(GbakDePrueba gbak, bool obligatorio = true, ServidorEleventa? e = null, bool leer = false) =>
    [
        .. Ajustes(e, leer), ("Eleventa:Gbak", gbak.Ruta), ("Eleventa:CarpetaRespaldos", gbak.Respaldos),
        ("Eleventa:RespaldoObligatorio", obligatorio ? "true" : "false"),
    ];

    private static Task<ServicioDePrueba> ServicioAsync(GbakDePrueba gbak, (string, string)[] ajustes) =>
        ServicioDePrueba.CrearAsync(s => s.AddSingleton<IEjecutorGbak>(gbak), ajustes);

    private static async Task<PuenteEleventaDto> PantallaAsync(Caja c) => await Leer<PuenteEleventaDto>(await c.Http.GetAsync("api/eleventa/pantalla"));

    [Fact]
    public async Task El_respaldo_del_dia_va_antes_de_lo_primero_que_se_manda_y_una_sola_vez()
    {
        using var gbak = new GbakDePrueba();
        await using var servicio = await ServicioAsync(gbak, ConRespaldo(gbak));
        var c = await AbrirAsync(servicio, await MapearAsync(servicio));
        int? intentosAlRespaldar = null;
        gbak.AlRespaldar = async () =>
        {
            await using var db = servicio.Base();
            intentosAlRespaldar = await db.EnviosAEleventa.SumAsync(e => e.Intentos);
        };

        // El cobro no espera a gbak: el ticket sale con el folio de la caja, y la bandeja respalda y después manda.
        var ticket = await CobrarAsync(c);
        var envios = await EsperarElIntentoCompletoAsync(servicio, () => EnviosAsync(c), x => x.PorAtender.Any(e => e.Intentos > 0));

        Assert.Null(ticket.FolioEleventa);
        Assert.Equal(0, intentosAlRespaldar);
        Assert.Single(gbak.Llamadas);
        Assert.True(File.Exists(Path.Combine(gbak.Respaldos, $"eleventa-{HoraLocal(0):yyyy-MM-dd}-PDVDATA.fbk")));
        // Lo que sigue en el día ya no respalda otra vez.
        Assert.Equal(System.Net.HttpStatusCode.Accepted, (await c.Http.PostAsync("api/eleventa/enviar", null)).StatusCode);
        await EsperarAsync(() => EnviosAsync(c), x => x.PorAtender.Single().Intentos >= 2);
        Assert.Single(gbak.Llamadas);
        Assert.Null((await PantallaAsync(c)).Respaldo);
        Assert.Equal(EstadoEnvioEleventa.Pendiente, envios.PorAtender.Single().Estado);
    }

    [Fact]
    public async Task Sin_el_respaldo_del_dia_no_se_manda_nada_a_eleventa_y_la_caja_dice_por_que()
    {
        using var gbak = new GbakDePrueba { Bien = false };
        await using var servicio = await ServicioAsync(gbak, ConRespaldo(gbak));
        var c = await AbrirAsync(servicio, await MapearAsync(servicio));

        var ticket = await CobrarAsync(c);
        var pantalla = await EsperarAsync(() => PantallaAsync(c), p => p.Respaldo?.StartsWith("No se manda nada a eleventa hasta respaldarla") == true);

        Assert.Null(ticket.FolioEleventa);
        // Para quien atiende, sin gbak; lo técnico, para quien tiene «Configuración de la tienda».
        Assert.Equal("No se manda nada a eleventa hasta respaldarla. La venta sigue y se vuelve a intentar sola; si sigue igual, avísale al dueño.", pantalla.Respaldo);
        Assert.Equal("gbak no pudo respaldar eleventa (código 1): gbak: ERROR:Unable to complete network request to host \"10.0.0.10\". Se vuelve a intentar cada 5 minutos.",
            pantalla.RespaldoDetalle);
        // La venta espera en la bandeja sin que se haya intentado escribir.
        Assert.Equal((EstadoEnvioEleventa.Pendiente, 0), (await EnviosAsync(c)).PorAtender.Select(e => (e.Estado, e.Intentos)).Single());
        var delCajero = await TextoDelPanelAsync(servicio, c, c.Sesion);
        Assert.Contains("No se manda nada a eleventa hasta respaldarla", delCajero);
        Assert.DoesNotContain("gbak", delCajero);
    }

    [Fact]
    public async Task Si_el_respaldo_no_es_obligatorio_se_manda_aunque_no_se_haya_podido_y_la_caja_lo_avisa()
    {
        using var gbak = new GbakDePrueba { Bien = false };
        await using var servicio = await ServicioAsync(gbak, ConRespaldo(gbak, obligatorio: false));
        var c = await AbrirAsync(servicio, await MapearAsync(servicio));

        await CobrarAsync(c);
        await EsperarAsync(() => EnviosAsync(c), x => x.PorAtender.Any(e => e.Intentos > 0));

        Assert.Single(gbak.Llamadas);
        Assert.StartsWith("Hoy no se pudo respaldar eleventa y se le manda sin respaldo.", (await PantallaAsync(c)).Respaldo);
        Assert.StartsWith("gbak no pudo respaldar eleventa (código 1)", (await PantallaAsync(c)).RespaldoDetalle);
    }

    [Fact]
    public async Task Sin_la_ruta_de_gbak_y_con_el_respaldo_obligatorio_no_se_manda_nada()
    {
        using var gbak = new GbakDePrueba();
        await using var servicio = await ServicioAsync(gbak, [.. Ajustes(), ("Eleventa:RespaldoObligatorio", "true")]);
        var c = await AbrirAsync(servicio, await MapearAsync(servicio));

        var ticket = await CobrarAsync(c);

        Assert.Null(ticket.FolioEleventa);
        Assert.Equal("No se manda nada a eleventa: falta configurar su respaldo. La venta sigue; avísale al dueño.", (await PantallaAsync(c)).Respaldo);
        Assert.Equal("Falta la ruta de gbak.exe para respaldarla antes (Eleventa:Gbak).", (await PantallaAsync(c)).RespaldoDetalle);
        Assert.Empty(gbak.Llamadas);
    }

    [Fact]
    public async Task Con_el_puente_detenido_no_se_manda_nada_y_solo_se_reanuda_a_mano_con_eleventa_contestando()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync(Ajustes());
        var c = await AbrirAsync(servicio, await MapearAsync(servicio));
        await using (var db = servicio.Base())
        {
            db.Set<DetencionDelPuente>().Add(new DetencionDelPuente
            {
                DetectadaUtc = DateTime.UtcNow.AddMinutes(-5), Pruebas = "ya no está el ticket #4521 que mandó el 16/10 10:05",
            });
            await db.SaveChangesAsync();
        }

        var ticket = await CobrarAsync(c);
        var pantalla = await PantallaAsync(c);

        // No se intentó mandar: el ticket sale con el folio de la caja y la venta espera.
        Assert.Null(ticket.FolioEleventa);
        Assert.Equal(0, (await EnviosAsync(c)).PorAtender.Single().Intentos);
        Assert.Contains("eleventa ya no tiene lo que le mandó la caja 2 (¿se restauró un respaldo?): ya no está el ticket #4521 que mandó el 16/10 10:05",
            pantalla.Detenido);
        // El cajero no lo reanuda; el dueño sí puede, pero sin eleventa no se sabe qué se perdió.
        var dueno = await Leer<SesionDto>(await c.Http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("dueno", "3333")));
        Assert.False((await c.Http.PostAsJsonAsync("api/eleventa/reanudar", new SolicitudReanudarPuente(c.Sesion.UsuarioId, c.Datos.Id, null))).IsSuccessStatusCode);
        var sinEleventa = await RechazoAsync(await c.Http.PostAsJsonAsync("api/eleventa/reanudar", new SolicitudReanudarPuente(dueno.UsuarioId, c.Datos.Id, null)));
        Assert.EndsWith("Sin eleventa no se sabe qué se perdió: reanuda cuando conteste.", sinEleventa);
        Assert.NotNull((await PantallaAsync(c)).Detenido);
        await using (var db = servicio.Base())
            Assert.True(await db.Bitacora.AnyAsync(b => b.Accion == AccionControlada.ConfigurarTienda && b.Resultado == ResultadoBitacora.Negado));

        // En la pantalla de la caja 2: el cajero lo ve; quien tiene «Configuración de la tienda», también el botón.
        var delCajero = await TextoDelPanelAsync(servicio, c, c.Sesion);
        var delDueno = await TextoDelPanelAsync(servicio, c, dueno);
        Assert.Contains("Eleventa · detenido", delCajero);
        Assert.Contains("ya no está el ticket #4521", delCajero);
        Assert.DoesNotContain("Ya revisé eleventa: reanudar", delCajero);
        Assert.Contains("Ya revisé eleventa: reanudar", delDueno);
    }

    /// <summary>Lo que dice el aviso de eleventa (<see cref="PanelAsync"/>), ya cerrado.</summary>
    private static async Task<string> TextoDelPanelAsync(ServicioDePrueba servicio, Caja c, SesionDto sesion)
    {
        await using var panel = await PanelAsync(servicio, c, sesion);
        return PantallaSinNavegador.Limpio(await panel.TextoAsync());
    }

    /// <summary>El aviso de eleventa en el estado de arriba de la caja 2, abierto. Quien lo abre lo cierra: su ciclo sigue vivo.</summary>
    internal static async Task<PantallaSinNavegador> PanelAsync(ServicioDePrueba servicio, Caja c, SesionDto sesion)
    {
        var conexion = new ConexionCaja { Servicio = new Uri("http://localhost/"), CajaId = c.Datos.Id };
        var servicios = new ServiceCollection()
            .AddSingleton(new ClienteCaja(new HttpClient(servicio.Fabrica.Server.CreateHandler()), conexion))
            .AddSingleton(sp => new ClientePuente(new HttpClient(servicio.Fabrica.Server.CreateHandler()), conexion, sp.GetRequiredService<ClienteCaja>().Sesion))
            .AddSingleton<IJSRuntime>(new PaginaQueContesta())
            .BuildServiceProvider();
        var pantalla = new PantallaSinNavegador(servicios);
        await pantalla.AbrirAsync<PuenteEleventa>(new() { [nameof(PuenteEleventa.Caja)] = c.Datos, [nameof(PuenteEleventa.Sesion)] = sesion });
        await pantalla.EsperarAsync(t => t.Contains("Eleventa"), "el aviso de eleventa");
        await pantalla.OprimirAsync(await pantalla.BotonAsync("Eleventa"));
        Assert.Empty(pantalla.Errores);
        return pantalla;
    }

    /// <summary>
    /// Segunda revisión del PR #145. «Base» con un espacio al final en servicio.json: el respaldo del día sale bien y cuenta (la
    /// misma base, la misma identidad), así que la bandeja intenta mandar la venta en la siguiente vuelta, sin otro gbak. Antes no
    /// contaba y, como «salió bien», no esperaba los 5 minutos: gbak de toda la base una vez tras otra, sin escribir nunca.
    /// </summary>
    [Fact]
    public async Task Con_un_espacio_al_final_de_Base_la_bandeja_no_corre_gbak_otra_vez_en_cada_vuelta()
    {
        using var gbak = new GbakDePrueba();
        var conEspacio = new ServidorEleventa("127.0.0.1", @"C:\eleventa\PDVDATA.FDB ", "SYSDBA", "x", 1);
        await using var servicio = await ServicioAsync(gbak, ConRespaldo(gbak, e: conEspacio));
        var c = await AbrirAsync(servicio, await MapearAsync(servicio));

        await CobrarAsync(c);
        await EsperarAsync(() => Task.FromResult(gbak.Llamadas.Count), n => n >= 1);
        // Otra vuelta de la bandeja (como la de cada 30 s, o el siguiente cobro): intenta mandar la venta (y no entra: eleventa no
        // contesta), sin otro gbak.
        await c.Http.PostAsync("api/eleventa/enviar", null);
        await EsperarAsync(async () => (gbak.Llamadas.Count, (await EnviosAsync(c)).PorAtender.Single().Intentos), x => x.Item1 >= 2 || x.Item2 >= 1);
        await c.Http.PostAsync("api/eleventa/enviar", null);
        var (llamadas, intentos) = await EsperarAsync(async () => (gbak.Llamadas.Count, (await EnviosAsync(c)).PorAtender.Single().Intentos),
            x => x.Item1 >= 3 || x.Item2 >= 2);

        Assert.True(llamadas == 1 && intentos >= 1,
            $"Con «Base» terminada en un espacio, gbak corrió {llamadas} veces y la venta lleva {intentos} intentos de mandarse. Lo que dice "
            + $"la caja del puente: {await (await c.Http.GetAsync("api/eleventa/pantalla")).Content.ReadAsStringAsync()}");
        Assert.Null((await PantallaAsync(c)).Respaldo);
    }

    /// <summary>
    /// Auditoría del 2026-11-04: en el piloto el corte Z no corre, y era el que hacía la segunda copia del día: la de antes de un apagón en la
    /// tarde era la de la mañana. Al tomar el corte de eleventa, la caja hace la copia como con el corte Z.
    /// </summary>
    [FactConFirebird]
    public async Task Al_tomar_el_corte_de_eleventa_se_hace_una_copia_de_la_base()
    {
        var carpeta = Directory.CreateTempSubdirectory("respaldos-corte-").FullName;
        try
        {
            var (e, turno) = await EleventaAsync();
            await using var eleventa = e;
            await using var servicio = await ServicioDePrueba.CrearAsync([.. Ajustes(e.Servidor, leer: true), ("Respaldos:Activo", "true"), ("Respaldos:Carpeta", carpeta)]);
            var c = await AbrirAsync(servicio, await MapearAsync(servicio));
            await EsperarPrimeraLecturaAsync(c);
            await CobrarAsync(c);
            await LeerAsync(c);

            await e.CortarAsync(turno!.Value, HoraLocal(0));
            await LeerAsync(c);

            var copia = await EsperarAsync(() => Task.FromResult(Directory.GetFiles(carpeta, "pos-*-z-*.db")), a => a.Length > 0);
            Assert.Single(copia);
        }
        finally
        {
            Directory.Delete(carpeta, recursive: true);
        }
    }
}
