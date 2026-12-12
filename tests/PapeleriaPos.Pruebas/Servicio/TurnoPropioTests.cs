using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PapeleriaPos.Datos;
using PapeleriaPos.Eleventa;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Avisos;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Ventas;
using PapeleriaPos.Pruebas.Eleventa;
using PapeleriaPos.Servicio;
using static PapeleriaPos.Pruebas.Servicio.PilotoDePrueba;
using Caja = PapeleriaPos.Pruebas.Servicio.PilotoDePrueba.Caja;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// El turno propio del POS en eleventa (<c>Eleventa:TurnoPropio</c>, decisión del dueño del 2026-11-28; docs/migracion-eleventa.md,
/// «El turno propio»): eleventa escribe los acumulados de su turno desde su memoria, así que el POS ya no comparte turno con un eleventa
/// abierto. Todas las cajas del POS escriben como una misma caja de eleventa, en un turno que abre y cierra el puente (lo anota en la
/// base del POS); el corte Z se hace aquí, y el del último turno abierto cierra el de eleventa; con un turno ajeno abierto en esa caja,
/// lo que se manda espera. La caja sigue cobrando solo en efectivo, pero ya hace su corte, con o sin conexión. Apagado, nada cambia
/// (CorteEnElPilotoTests, TurnoDelPilotoTests). Lo que se escribe en eleventa, paso a paso, en TurnoPropioEnEleventaTests.
/// </summary>
public sealed class TurnoPropioTests : IDisposable
{
    private readonly string _baseLocal = Path.Combine(Path.GetTempPath(), $"caja-local-{Guid.NewGuid():N}.db");

    public void Dispose()
    {
        ArchivosDePrueba.BorrarBase(_baseLocal);
    }

    private static (string, string)[] ConTurnoPropio(ServidorEleventa? e = null, bool leer = false) => [.. Ajustes(e, leer), ("Eleventa:TurnoPropio", "true")];

    /// <summary>La caja 4 de eleventa sin uso desde hace meses (la del POS), y la principal con su eleventa abierto y una venta suya de $100.</summary>
    private static async Task<(EleventaDePrueba Eleventa, int TurnoDeLaPrincipal)> TiendaAsync()
    {
        var (e, _) = await EleventaAsync(abierta: false);
        await e.EjecutarAsync("UPDATE CAJAS SET ULTIMO_INGRESO = @ingreso WHERE ID = 4", ("ingreso", new DateTime(2025, 6, 11, 6, 41, 52)));
        var principal = await e.AbrirCajaAsync(1, cajero: 7, HoraLocal(180), fondo: 300);
        await e.EjecutarAsync("UPDATE TURNOS SET ACUMULADO_VENTAS = 100, VENTAS_EFECTIVO = 100, NUMERO_VENTAS = 1 WHERE ID = @id", ("id", principal));
        return (e, principal);
    }

    /// <summary>Otra caja del POS en el mismo servicio (la caja 2 como «Otra caja», un celular), con el turno del encargado.</summary>
    private static async Task<Caja> OtraCajaAsync(ServicioDePrueba servicio, Caja c)
    {
        Guid id;
        await using (var db = servicio.Base())
        {
            var otra = new PapeleriaPos.Nucleo.Turnos.Caja { SucursalId = c.Datos.SucursalId, Nombre = "Caja 2", Serie = "B" };
            db.Cajas.Add(otra);
            await db.SaveChangesAsync();
            id = otra.Id;
        }
        var turno = await Leer<TurnoDto>(await c.Http.PostAsJsonAsync("api/turnos", new SolicitudTurno(id, c.Encargado.UsuarioId, 20000)));
        return c with { Datos = c.Datos with { Id = id }, Sesion = c.Encargado, Turno = turno };
    }

    private static Task<HttpResponseMessage> CorteZAsync(Caja c, long contadoCentavos) =>
        c.Http.PostAsJsonAsync($"api/turnos/{c.Turno.Id}/corte-z", new SolicitudCorteZ(c.Encargado.UsuarioId, contadoCentavos, Pin: "2222"));

    private static async Task<Dictionary<string, object?>> TurnoDeEleventaAsync(EleventaDePrueba e, int id) =>
        (await e.FilasAsync("SELECT * FROM TURNOS WHERE ID = @id", ("id", id))).Single();

    private static async Task<List<TurnoPropioDeEleventa>> AnotadosAsync(ServicioDePrueba servicio)
    {
        await using var db = servicio.Base();
        return await db.Set<TurnoPropioDeEleventa>().AsNoTracking().OrderBy(t => t.InicioUtc).ToListAsync();
    }

    [Fact]
    public void Con_turno_propio_el_corte_es_aqui_el_puente_abre_el_turno_y_todas_las_cajas_van_a_la_misma()
    {
        OpcionesEleventa Opciones(bool escribir, bool turnoPropio) => new()
        {
            Escribir = escribir, TurnoPropio = turnoPropio, Servidor = "127.0.0.1", Base = @"C:\eleventa\PDVDATA.FDB", Clave = "masterkey", Caja = 4, Cajero = 7,
            Cajas = { ["B"] = new CajaDelPuente { Caja = 3 } },
        };
        var (propio, piloto, apagado) = (Opciones(true, true), Opciones(true, false), Opciones(false, true));

        // El corte se hace aquí; solo efectivo sigue; lo devuelto en eleventa se sigue leyendo.
        Assert.Equal((false, true, true, true), (propio.CorteEnEleventa, propio.SoloEfectivo, propio.ConTurnoPropio, propio.DevolucionesDeIdaYVuelta));
        // El puente abre el turno, y solo escribe en el suyo: quien escribe dice cuál es (lo anotado en la base).
        var caja = propio.ParaEscribir()!.Value.Caja;
        Assert.Equal((4, true, true, (TurnoPropio?)null), (caja.CajaId, caja.AbreTurno, caja.SoloTurnoPropio, caja.TurnoPropio));
        // Todas las cajas del POS, a la misma caja de eleventa: el mapa por serie no se usa, y se dice.
        Assert.Equal(4, propio.ParaEscribir("B")!.Value.Caja.CajaId);
        Assert.Equal([4], propio.CajasDeEleventa());
        Assert.StartsWith("Con Eleventa:TurnoPropio todas las cajas del POS escriben como la caja de eleventa de Eleventa:Caja (4)", propio.ProblemaDeLasCajas());
        // Apagado, todo como antes: el corte en eleventa, el turno lo abre eleventa, y cada caja con la suya.
        var deAntes = piloto.ParaEscribir()!.Value.Caja;
        Assert.Equal((true, true, false), (piloto.CorteEnEleventa, piloto.SoloEfectivo, piloto.ConTurnoPropio));
        Assert.Equal((4, false, false), (deAntes.CajaId, deAntes.AbreTurno, deAntes.SoloTurnoPropio));
        Assert.Equal(3, piloto.ParaEscribir("B")!.Value.Caja.CajaId);
        Assert.Null(piloto.ProblemaDeLasCajas());
        // Sin escribir en eleventa no es nada.
        Assert.Equal((false, false, false), (apagado.CorteEnEleventa, apagado.SoloEfectivo, apagado.ConTurnoPropio));
        Assert.Null(apagado.ParaEscribir());
    }

    [Fact]
    public async Task El_servicio_hace_el_corte_z_y_encola_el_cierre_pero_sigue_cobrando_solo_en_efectivo()
    {
        // Eleventa no contesta (nadie escucha en ese puerto): lo que va allá espera en la bandeja.
        await using var servicio = await ServicioDePrueba.CrearAsync(ConTurnoPropio());
        var c = await AbrirAsync(servicio, await MapearAsync(servicio));
        var ayer = await CobrarAsync(c, comun: true);
        // El turno viene de ayer, con ese ticket: con turno propio se cancela en el mismo turno, como siempre (no «solo lo del día»).
        await using (var db = servicio.Base())
        {
            var pagada = db.Entry((await db.Ventas.FindAsync(ayer.VentaId))!).Property(v => v.PagadaUtc);
            pagada.CurrentValue = pagada.CurrentValue!.Value.AddDays(-1);
            await db.SaveChangesAsync();
        }

        var estado = (await c.Http.GetFromJsonAsync<EstadoServicioDto>("api/estado"))!;
        var conTarjeta = await c.Http.PostAsJsonAsync("api/ventas", new SolicitudCobro(c.Datos.Id, c.Turno.Id, c.Sesion.UsuarioId,
            [new LineaSolicitada(null, null, 1000, "Recuerdo", 1500)], [new CobroSolicitado(FormaPago.Tarjeta, 1500)]));
        var paraDevolver = await c.Http.GetFromJsonAsync<VentaParaDevolverDto>($"api/sucursales/{c.Datos.SucursalId}/ventas/folio/{ayer.Folio}");
        var dueno = await Leer<SesionDto>(await c.Http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("dueno", "3333")));
        var dia = await Leer<CorteDelDiaDto>(await c.Http.GetAsync($"api/cajas/{c.Datos.Id}/corte-del-dia?usuarioId={dueno.UsuarioId}"));
        var corte = await Leer<CorteDto>(await CorteZAsync(c, 50000));

        // La caja sabe las dos cosas por separado: solo efectivo (el piloto) y que el corte se hace aquí.
        Assert.Equal((true, true), (estado.PilotoEleventa, estado.TurnoPropioEleventa));
        Assert.Equal(SoloEfectivoEnElPiloto.NoSeCobra, await RechazoAsync(conTarjeta));
        Assert.True(paraDevolver!.PuedeCancelar);
        Assert.False(dia.Piloto);
        Assert.Equal(PapeleriaPos.Nucleo.Turnos.TipoCorte.Z, corte.Tipo);
        Assert.Equal(HttpStatusCode.NoContent, (await c.Http.GetAsync($"api/cajas/{c.Datos.Id}/turno")).StatusCode);
        // El cierre va a la bandeja detrás de su venta, y no queda «por revisar» como en el piloto de un mismo turno: espera a eleventa.
        var envios = await EsperarAsync(() => EnviosAsync(c), x => x.PorAtender.Count == 2);
        Assert.Equal(0, envios.PorRevisar);
        Assert.Equal([TipoEnvioEleventa.Venta, TipoEnvioEleventa.CierreDeTurno], envios.PorAtender.Select(x => x.Tipo));
        Assert.All(envios.PorAtender, x => Assert.Equal(EstadoEnvioEleventa.Pendiente, x.Estado));
    }

    [Fact]
    public async Task Sin_turno_propio_el_estado_no_lo_dice_y_un_servicio_de_antes_tampoco()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync(Ajustes());
        var http = servicio.Fabrica.CreateClient();

        var estado = (await http.GetFromJsonAsync<EstadoServicioDto>("api/estado"))!;

        Assert.Equal((true, false), (estado.PilotoEleventa, estado.TurnoPropioEleventa));
        // Un servicio de antes no manda el dato: la caja lo toma como falso (el corte, en eleventa, como hasta ahora).
        var deAntes = System.Text.Json.JsonSerializer.Deserialize<EstadoServicioDto>("""{"servicio":"Papelería POS","version":"1.0.84","sucursales":[],"pilotoEleventa":true}""",
            new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web))!;
        Assert.Equal((true, false), (deAntes.PilotoEleventa, deAntes.TurnoPropioEleventa));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task La_caja_hace_el_corte_con_turno_propio_tambien_sin_conexion_y_sin_el_no(bool turnoPropio)
    {
        await using var servicio = await ServicioDePrueba.CrearAsync(turnoPropio ? ConTurnoPropio() : Ajustes());
        var c = await AbrirAsync(servicio, await MapearAsync(servicio));
        var interruptor = new Interruptor(servicio.Fabrica.Server.CreateHandler());
        var http = new HttpClient(interruptor);
        var conexion = new ConexionCaja { Servicio = new Uri("http://localhost/"), CajaId = c.Datos.Id };
        var contingencia = new Contingencia(new AlmacenLocal(_baseLocal), http, conexion);
        var cliente = new ClienteCaja(http, conexion, contingencia);
        await contingencia.LatidoAsync();
        Assert.Equal(c.Turno.Id, (await cliente.TurnoAsync(c.Datos.Id))!.Id);
        var solicitud = new SolicitudCorteZ(c.Encargado.UsuarioId, 50000, Pin: "2222");

        // Lo que la caja sabe del servicio, y lo que recuerda si se apaga la caja principal o arranca sin ella.
        Assert.Equal((true, turnoPropio, !turnoPropio), (contingencia.PilotoEleventa, contingencia.TurnoPropioEleventa, contingencia.CorteEnEleventa));
        Assert.Equal((true, !turnoPropio), await cliente.PilotoYCorteAsync());
        interruptor.Caido = true;
        await contingencia.LatidoAsync();
        var otraVez = new Contingencia(new AlmacenLocal(_baseLocal), http, conexion);
        Assert.Equal((true, turnoPropio, !turnoPropio), (otraVez.PilotoEleventa, otraVez.TurnoPropioEleventa, otraVez.CorteEnEleventa));
        Assert.Equal((true, !turnoPropio), await cliente.PilotoYCorteAsync());

        if (!turnoPropio)
        {
            // El piloto de un mismo turno: el corte se hace en eleventa, con o sin conexión.
            var sinConexion = await Assert.ThrowsAsync<ErrorCaja>(() => cliente.CorteZAsync(c.Turno.Id, solicitud));
            Assert.Equal(PilotoConEleventa.CorteEnEleventa, sinConexion.Message);
            Assert.Equal(PilotoConEleventa.CorteEnEleventa, Assert.Throws<InvalidOperationException>(() => otraVez.CorteZ(c.Turno.Id, solicitud)).Message);
            return;
        }
        // Con turno propio la caja cierra su turno sin conexión, con su copia; solo efectivo sigue, también sin conexión.
        var tarjeta = Assert.Throws<InvalidOperationException>(() => contingencia.Cobrar(new SolicitudCobro(c.Datos.Id, c.Turno.Id, c.Sesion.UsuarioId,
            [new LineaSolicitada(null, null, 1000, "Recuerdo", 1500)], [new CobroSolicitado(FormaPago.Tarjeta, 1500)])));
        Assert.Equal(PilotoConEleventa.NoSeCobra, tarjeta.Message);
        var corte = await cliente.CorteZAsync(c.Turno.Id, solicitud);
        Assert.Equal((PapeleriaPos.Nucleo.Turnos.TipoCorte.Z, true), (corte.Tipo, corte.EnContingencia));
        // Al volver la conexión sube, el servicio lo guarda y el turno queda cerrado allá.
        interruptor.Caido = false;
        await contingencia.LatidoAsync();
        await EsperarAsync(async () => (await c.Http.GetAsync($"api/cajas/{c.Datos.Id}/turno")).StatusCode, x => x == HttpStatusCode.NoContent);
        Assert.Equal(HttpStatusCode.NoContent, (await c.Http.GetAsync($"api/cajas/{c.Datos.Id}/turno")).StatusCode);
    }

    [FactConFirebird]
    public async Task Dos_cajas_del_pos_venden_en_el_mismo_turno_de_eleventa_y_el_corte_de_la_ultima_lo_cierra()
    {
        var (e, principal) = await TiendaAsync();
        await using var _ = e;
        await using var servicio = await ServicioDePrueba.CrearAsync(ConTurnoPropio(e.Servidor, leer: true));
        var a = await AbrirAsync(servicio, await MapearAsync(servicio));
        var b = await OtraCajaAsync(servicio, a);
        await EsperarPrimeraLecturaAsync(a);

        // Cada caja con su turno de aquí; en eleventa, las dos en la caja 4 y en un solo turno, el que abrió el puente.
        await CobrarAsync(a);
        await CobrarAsync(b, plumas: 2);
        await Leer<ComprobanteMovimientoDto>(await a.Http.PostAsJsonAsync($"api/turnos/{a.Turno.Id}/movimientos",
            new SolicitudMovimiento(PapeleriaPos.Nucleo.Turnos.TipoMovimientoCaja.Salida, 2000, "Garrafón de agua", a.Sesion.UsuarioId)));
        await CobrarAsync(a);
        Assert.Equal(0, (await MandarAsync(a)).PorRevisar);

        var anotado = Assert.Single(await AnotadosAsync(servicio));
        var turno = anotado.TurnoEleventa!.Value;
        var abierto = await TurnoDeEleventaAsync(e, turno);
        Assert.Equal((4, HoraMexico.ALocal(anotado.InicioUtc), 500m, (object?)null),
            (Convert.ToInt32(abierto["ID_CAJA"]), (DateTime)abierto["INICIO_EN"]!, Convert.ToDecimal(abierto["DINERO_INICIAL"]), abierto["TERMINO_EN"]));
        Assert.Equal((36m, 36m, 3, 20m), (Convert.ToDecimal(abierto["ACUMULADO_VENTAS"]), Convert.ToDecimal(abierto["VENTAS_EFECTIVO"]),
            Convert.ToInt32(abierto["NUMERO_VENTAS"]), Convert.ToDecimal(abierto["ACUMULADO_SALIDAS"])));
        Assert.Equal([turno, turno, turno], (await e.FilasAsync("SELECT TURNO_ID FROM VENTATICKETS WHERE CAJA_ID = 4 AND ESTA_ABIERTO = 'f'"))
            .Select(t => Convert.ToInt32(t["TURNO_ID"])));
        Assert.Equal(1, Convert.ToInt32(await e.ValorAsync("SELECT COUNT(*) FROM TURNOS WHERE ID_CAJA = 4")));
        // Ningún turno de aquí adoptó nada, y la lectura no les toma ningún corte: siguen abiertos.
        await LeerAsync(a);
        await using (var db = servicio.Base())
        {
            Assert.Empty(await db.Set<TurnoEnEleventa>().ToListAsync());
            Assert.Equal(2, await db.Turnos.CountAsync(t => t.CerradoUtc == null));
        }

        // El corte Z de la caja 1 (le faltaron $25: fondo 500 + 18 − 20 = 498, contó 473) con la caja 2 todavía abierta: lo que faltó
        // queda anotado en el turno de eleventa, que sigue abierto.
        var corteA = await Leer<CorteDto>(await CorteZAsync(a, 47300));
        Assert.Equal(-2500, corteA.DiferenciaCentavos);
        Assert.Equal(0, (await MandarAsync(a)).PorRevisar);
        Assert.Null((await TurnoDeEleventaAsync(e, turno))["TERMINO_EN"]);
        Assert.Equal("Efectivo faltante al cerrar turno de Cajero de prueba del " + HoraMexico.ALocal(DateTime.UtcNow).ToString("dd/MM/yyyy"),
            ((string)(await e.ValorAsync("SELECT DESCRIPCION FROM CORTE_MOVIMIENTOS WHERE ID_TURNO = @t AND MONTO = 25 AND TIPO = 'Salida'", ("t", turno)))!).Trim());
        Assert.Null(Assert.Single(await AnotadosAsync(servicio)).CerradoUtc);
        // La caja 2 sigue vendiendo en el mismo turno.
        await CobrarAsync(b);
        await MandarAsync(b);
        Assert.Equal(4, Convert.ToInt32((await TurnoDeEleventaAsync(e, turno))["NUMERO_VENTAS"]));

        // El corte de la caja 2, la última abierta (cuadró: fondo 200 + 27): ahora sí se cierra el turno de eleventa, con lo que se contó
        // entre las dos (el fondo del que lo abrió, lo vendido, la salida y lo que faltó).
        var corteB = await Leer<CorteDto>(await CorteZAsync(b, 22700));
        Assert.Equal(0, corteB.DiferenciaCentavos);
        var envios = await MandarAsync(b);
        Assert.Equal((0, 0), (envios.Pendientes, envios.PorRevisar));
        var cerrado = await TurnoDeEleventaAsync(e, turno);
        Assert.NotNull(cerrado["TERMINO_EN"]);
        Assert.Equal(500m + 45m - 20m - 25m, Convert.ToDecimal(cerrado["EFECTIVO_AL_CIERRE"]));
        Assert.Equal(0, Convert.ToInt32(await e.ValorAsync("SELECT COUNT(*) FROM VENTATICKETS WHERE TURNO_ID = @t AND ESTA_ABIERTO = 't'", ("t", turno))));
        Assert.NotNull(Assert.Single(await AnotadosAsync(servicio)).CerradoUtc);
        // El turno de la principal, el de eleventa, como estaba: abierto, con lo suyo.
        var deEleventa = await TurnoDeEleventaAsync(e, principal);
        Assert.Equal(((object?)null, 100m, 1), (deEleventa["TERMINO_EN"], Convert.ToDecimal(deEleventa["ACUMULADO_VENTAS"]), Convert.ToInt32(deEleventa["NUMERO_VENTAS"])));

        // Otro turno en la caja 1: el puente anota y abre otro turno de eleventa.
        var siguiente = a with { Turno = await Leer<TurnoDto>(await a.Http.PostAsJsonAsync("api/turnos", new SolicitudTurno(a.Datos.Id, a.Sesion.UsuarioId, 30000))) };
        await CobrarAsync(siguiente);
        Assert.Equal(0, (await MandarAsync(siguiente)).PorRevisar);
        var anotados = await AnotadosAsync(servicio);
        Assert.Equal(2, anotados.Count);
        Assert.Equal((turno, true, false), (anotados[0].TurnoEleventa, anotados[1].TurnoEleventa is { } otro && otro != turno, anotados[1].CerradoUtc is not null));
        Assert.Equal(300m, Convert.ToDecimal((await TurnoDeEleventaAsync(e, anotados[1].TurnoEleventa!.Value))["DINERO_INICIAL"]));
    }

    [FactConFirebird]
    public async Task El_corte_de_un_turno_que_no_escribio_en_el_turno_del_puente_no_le_anota_lo_que_le_falto()
    {
        var (e, _) = await TiendaAsync();
        await using var __ = e;
        await using var servicio = await ServicioDePrueba.CrearAsync(ConTurnoPropio(e.Servidor, leer: true));
        var a = await AbrirAsync(servicio, await MapearAsync(servicio));
        // Otro turno de aquí que no llega a cobrar nada (como el que venía de antes de prender el turno propio; matriz, 2026-11-29).
        var b = await OtraCajaAsync(servicio, a);
        await EsperarPrimeraLecturaAsync(a);
        await CobrarAsync(a);
        Assert.Equal(0, (await MandarAsync(a)).PorRevisar);
        var turno = Assert.Single(await AnotadosAsync(servicio)).TurnoEleventa!.Value;

        // Su corte, con $200 de menos (fondo 200, contó 0): aquí queda su diferencia; en eleventa no se anota nada ni se cierra el turno.
        var corteB = await Leer<CorteDto>(await CorteZAsync(b, 0));
        Assert.Equal(-20000, corteB.DiferenciaCentavos);
        var envios = await MandarAsync(a);
        Assert.Equal((0, 0), (envios.Pendientes, envios.PorRevisar));
        Assert.Equal(0, Convert.ToInt32(await e.ValorAsync("SELECT COUNT(*) FROM CORTE_MOVIMIENTOS WHERE ID_TURNO = @t", ("t", turno))));
        var abierto = await TurnoDeEleventaAsync(e, turno);
        Assert.Equal(((object?)null, 0m), (abierto["TERMINO_EN"], Convert.ToDecimal(abierto["ACUMULADO_SALIDAS"])));

        // El del turno que sí vendió (le faltaron $25: fondo 500 + 9, contó 484) sí se anota, y como es el último, cierra el de eleventa.
        var corteA = await Leer<CorteDto>(await CorteZAsync(a, 48400));
        Assert.Equal(-2500, corteA.DiferenciaCentavos);
        Assert.Equal(0, (await MandarAsync(a)).PorRevisar);
        var cerrado = await TurnoDeEleventaAsync(e, turno);
        Assert.NotNull(cerrado["TERMINO_EN"]);
        Assert.Equal((25m, 500m + 9m - 25m), (Convert.ToDecimal(cerrado["ACUMULADO_SALIDAS"]), Convert.ToDecimal(cerrado["EFECTIVO_AL_CIERRE"])));
    }

    [FactConFirebird]
    public async Task Lo_que_cobra_el_celular_va_al_mismo_turno_y_no_lo_retiene_y_despues_del_corte_le_dice_que_no_hay_turno()
    {
        var (e, _) = await TiendaAsync();
        await using var __ = e;
        await using var servicio = await ServicioDePrueba.CrearAsync(ConTurnoPropio(e.Servidor));
        var c = await AbrirAsync(servicio, await MapearAsync(servicio));
        // Un celular dado de alta: no abre turno; lo que cobra entra en el turno abierto de la caja (docs/celular-como-caja.md).
        var celular = servicio.Fabrica.CreateClient();
        var alta = await Leer<AltaCajaDto>(await celular.PostAsJsonAsync("api/alta?tipo=celular",
            new SolicitudAltaCaja("dueno", "3333", c.Datos.SucursalId, null, "Celular de Luis", "CEL", "Pixel 8")));
        celular.DefaultRequestHeaders.Add(ClienteCaja.EncabezadoLlave, alta.Llave);
        Task<HttpResponseMessage> CobrarEnElCelular() => celular.PostAsJsonAsync($"api/cajas/{alta.Caja.Id}/cobrar",
            new SolicitudCobroDelCelular(Ids.Nuevo(), [new RenglonMandado(c.Variante, null, null, 1000)], [new CobroSolicitado(FormaPago.Efectivo, 10000)]));

        await CobrarAsync(c);
        Assert.True((await CobrarEnElCelular()).IsSuccessStatusCode);
        Assert.Equal(0, (await MandarAsync(c)).PorRevisar);
        var turno = Assert.Single(await AnotadosAsync(servicio)).TurnoEleventa!.Value;
        Assert.Equal(2, Convert.ToInt32((await TurnoDeEleventaAsync(e, turno))["NUMERO_VENTAS"]));
        Assert.Equal([turno, turno], (await e.FilasAsync("SELECT TURNO_ID FROM VENTATICKETS WHERE CAJA_ID = 4 AND ESTA_ABIERTO = 'f'")).Select(t => Convert.ToInt32(t["TURNO_ID"])));

        // El corte Z de la caja: el celular no tiene turno que lo retenga, así que el de eleventa se cierra.
        await Leer<CorteDto>(await CorteZAsync(c, 50000));
        var envios = await MandarAsync(c);
        Assert.Equal((0, 0), (envios.Pendientes, envios.PorRevisar));
        Assert.NotNull((await TurnoDeEleventaAsync(e, turno))["TERMINO_EN"]);
        Assert.NotNull(Assert.Single(await AnotadosAsync(servicio)).CerradoUtc);

        // Después, el celular no cobra: el servicio le dice que no hay turno (409, «sin-turno»), y nada va a eleventa.
        var sinTurno = await CobrarEnElCelular();
        var error = (await sinTurno.Content.ReadFromJsonAsync<ErrorDto>())!;
        Assert.Equal((HttpStatusCode.Conflict, "sin-turno", "Ninguna caja tiene un turno abierto: abre el turno en la caja principal y vuelve a cobrar."),
            (sinTurno.StatusCode, error.Codigo, error.Mensaje));
        Assert.Equal(0, (await EnviosAsync(c)).Pendientes);
        Assert.Equal(1, Convert.ToInt32(await e.ValorAsync("SELECT COUNT(*) FROM TURNOS WHERE ID_CAJA = 4")));
    }

    [FactConFirebird]
    public async Task Con_un_turno_ajeno_abierto_en_la_caja_lo_que_se_cobra_espera_y_entra_cuando_se_cierra()
    {
        var (e, _) = await TiendaAsync();
        await using var __ = e;
        // La caja 4 trae un turno que quedó abierto desde hace meses.
        var viejo = await e.AbrirCajaAsync(4, cajero: 7, new DateTime(2025, 6, 11, 6, 49, 3), fondo: 0);
        await using var servicio = await ServicioDePrueba.CrearAsync(ConTurnoPropio(e.Servidor));
        var c = await AbrirAsync(servicio, await MapearAsync(servicio));

        var ticket = await CobrarAsync(c);
        var esperando = await EsperarAsync(() => EnviosAsync(c), x => x.PorAtender.Any(p => p.Error is not null));

        // Se cobró (con el folio de la caja) y espera en la bandeja, dicho para la cajera y el dueño; no queda por revisar.
        Assert.NotNull(ticket.Folio);
        var envio = Assert.Single(esperando.PorAtender);
        Assert.Equal((1, 0, EstadoEnvioEleventa.Pendiente), (esperando.Pendientes, esperando.PorRevisar, envio.Estado));
        Assert.Equal(TurnoPropioEnEleventa.TurnoAjeno(4, new DateTime(2025, 6, 11, 6, 49, 3)), envio.Error);
        Assert.Equal(0, Convert.ToInt32(await e.ValorAsync("SELECT COUNT(*) FROM VENTATICKETS WHERE CAJA_ID = 4 AND ESTA_ABIERTO = 'f'")));
        Assert.Equal(1, Convert.ToInt32(await e.ValorAsync("SELECT COUNT(*) FROM TURNOS WHERE ID_CAJA = 4")));
        Assert.Equal(50d, Convert.ToDouble(await e.ValorAsync("SELECT CANTIDAD_ACTUAL FROM INVENTARIO_BALANCES WHERE PRODUCTO_ID = 10")));

        // Se cierra el turno viejo con la herramienta: lo que esperaba entra solo, al turno que abre el puente.
        await TurnoViejoDeEleventa.CerrarAsync(e.Conexion, (await TurnoViejoDeEleventa.VerAsync(e.Conexion, 4))!, HoraLocal(0));
        var envios = await MandarAsync(c);

        Assert.Equal((0, 0), (envios.Pendientes, envios.PorRevisar));
        var anotado = Assert.Single(await AnotadosAsync(servicio));
        Assert.NotEqual(viejo, anotado.TurnoEleventa);
        Assert.Equal(anotado.TurnoEleventa, Convert.ToInt32(await e.ValorAsync("SELECT TURNO_ID FROM VENTATICKETS WHERE CAJA_ID = 4 AND ESTA_ABIERTO = 'f'")));
        Assert.Equal(0m, Convert.ToDecimal((await TurnoDeEleventaAsync(e, viejo))["ACUMULADO_VENTAS"]));
    }

    [FactConFirebird]
    public async Task Al_reiniciar_el_servicio_a_media_jornada_el_puente_reconoce_su_turno_aunque_no_haya_anotado_su_numero()
    {
        var (e, _) = await TiendaAsync();
        await using var __ = e;
        var ajustes = ConTurnoPropio(e.Servidor);
        await using var servicio = await ServicioDePrueba.CrearAsync(ajustes);
        var c = await AbrirAsync(servicio, await MapearAsync(servicio));
        await CobrarAsync(c);
        await MandarAsync(c);
        var turno = Assert.Single(await AnotadosAsync(servicio)).TurnoEleventa!.Value;
        // Como si se hubiera cortado entre abrir el turno allá y anotar aquí su número: solo quedó la hora, anotada antes de escribir.
        await using (var db = servicio.Base())
        {
            (await db.Set<TurnoPropioDeEleventa>().SingleAsync()).TurnoEleventa = null;
            await db.SaveChangesAsync();
        }

        // Se reinicia el servicio (la misma base), y la caja sigue vendiendo en su turno de aquí.
        await servicio.Fabrica.DisposeAsync();
        await using var reiniciado = new FabricaDePrueba(b =>
        {
            b.UseSetting("ConnectionStrings:Pos", $"Data Source={servicio.Ruta};Pooling=False").UseSetting("Respaldos:Activo", "false").UseSetting("Telegram:Activo", "false");
            foreach (var (clave, valor) in ajustes)
                b.UseSetting(clave, valor);
        });
        var despues = c with { Http = reiniciado.CreateClient() };
        await CobrarAsync(despues);
        var envios = await MandarAsync(despues);

        // Mismo turno de eleventa, reconocido por su hora, y su número otra vez anotado; no abrió otro.
        Assert.Equal((0, 0), (envios.Pendientes, envios.PorRevisar));
        Assert.Equal(turno, Assert.Single(await AnotadosAsync(servicio)).TurnoEleventa);
        Assert.Equal(1, Convert.ToInt32(await e.ValorAsync("SELECT COUNT(*) FROM TURNOS WHERE ID_CAJA = 4")));
        Assert.Equal(2, Convert.ToInt32((await TurnoDeEleventaAsync(e, turno))["NUMERO_VENTAS"]));
    }

    [FactConFirebird]
    public async Task Si_cierran_en_eleventa_el_turno_del_puente_lo_que_sigue_abre_otro_solo()
    {
        var (e, _) = await TiendaAsync();
        await using var __ = e;
        await using var servicio = await ServicioDePrueba.CrearAsync(ConTurnoPropio(e.Servidor));
        var c = await AbrirAsync(servicio, await MapearAsync(servicio));
        await CobrarAsync(c);
        await MandarAsync(c);
        var primero = Assert.Single(await AnotadosAsync(servicio)).TurnoEleventa!.Value;
        // Alguien cerró allá el turno del puente (con la herramienta, por ejemplo); aquí el turno de la caja sigue abierto.
        await e.CortarAsync(primero, HoraLocal(0));

        await CobrarAsync(c);
        var envios = await MandarAsync(c);

        // Sin quedar por revisar: el puente lo dio por cerrado, anotó otro y lo abrió; la venta quedó en él.
        Assert.Equal((0, 0), (envios.Pendientes, envios.PorRevisar));
        var anotados = await AnotadosAsync(servicio);
        Assert.Equal(2, anotados.Count);
        Assert.Equal((primero, true, true), (anotados[0].TurnoEleventa, anotados[0].CerradoUtc is not null, anotados[1].CerradoUtc is null));
        Assert.Equal(1, Convert.ToInt32((await TurnoDeEleventaAsync(e, anotados[1].TurnoEleventa!.Value))["NUMERO_VENTAS"]));
        Assert.Equal(1, Convert.ToInt32((await TurnoDeEleventaAsync(e, primero))["NUMERO_VENTAS"]));
    }

    /// <summary>
    /// El aviso de 36 h dice lo que de veras tiene abierto el turno del puente (auditoría 2, A11-61): solo los turnos de aquí que escribieron en él
    /// y siguen abiertos; sin ninguno, el corte que falta que llegue o lo que falta confirmar; y si ya terminó, que el puente lo cierra en cuanto
    /// pueda escribir, o por qué no pudo.
    /// </summary>
    [Fact]
    public async Task El_turno_de_eleventa_que_lleva_dias_abierto_dice_que_lo_tiene_abierto()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync(ConTurnoPropio());
        var c = await AbrirAsync(servicio, await MapearAsync(servicio));
        // Mientras la prueba tiene el candado de la bandeja, el puente no manda ni decide nada: la base queda como la deja la prueba.
        using var candado = await servicio.Fabrica.Services.GetRequiredService<EnvioVentasEleventa>().CandadoAsync(CancellationToken.None);
        var ahora = DateTime.UtcNow;
        await using var db = servicio.Base();
        var anotado = await TurnoPropioEnEleventa.ParaEscribirAsync(db, 4, 50000, ahora.AddHours(-40));
        anotado.TurnoEleventa = 960;
        await db.SaveChangesAsync();
        const string Termino = ": ya no le queda ningún turno abierto aquí: el puente lo cierra solo en cuanto pueda escribir en eleventa.";

        // El mismo mientras siga abierto (no se anota otro), y antes de 36 h no se avisa.
        Assert.Same(anotado, await TurnoPropioEnEleventa.ParaEscribirAsync(db, 4, 30000, ahora));
        Assert.Null(await TurnoPropioEnEleventa.AvisoAsync(db, ahora.AddHours(-10)));
        // El turno de aquí está abierto pero no escribió en él: no lo detiene ni se nombra. Ya terminó.
        Assert.StartsWith("El turno del POS en eleventa lleva abierto desde el ", await TurnoPropioEnEleventa.AvisoAsync(db, ahora));
        Assert.EndsWith(Termino, await TurnoPropioEnEleventa.AvisoAsync(db, ahora));

        // Una venta suya que entró en él: ya es uno de sus turnos y, abierto, se nombra.
        var venta = await CobrarAsync(c);
        var deLaVenta = await db.EnviosAEleventa.SingleAsync(e => e.Tipo == TipoEnvioEleventa.Venta && e.VentaId == venta.VentaId);
        (deLaVenta.Estado, deLaVenta.TurnoPropioId) = (EstadoEnvioEleventa.Enviada, anotado.Id);
        await db.SaveChangesAsync();
        Assert.EndsWith(": se cierra con el corte del último turno que escribió en él y sigue abierto aquí (el de Cajero de prueba en «Caja 1»). "
            + "Si ese corte ya se hizo sin conexión, se cierra en cuanto llegue.", await TurnoPropioEnEleventa.AvisoAsync(db, ahora));
        Assert.False((await TurnoPropioEnEleventa.ComoVaAsync(db, anotado.Id)).Huerfano);

        // Cortado aquí, con su cierre por llegar: lo retiene, y se dice cuál.
        (await db.Turnos.SingleAsync(t => t.Id == c.Turno.Id)).CerradoUtc = ahora;
        var cierre = new EnvioAEleventa { Tipo = TipoEnvioEleventa.CierreDeTurno, TurnoId = c.Turno.Id, CreadoUtc = ahora };
        db.EnviosAEleventa.Add(cierre);
        await db.SaveChangesAsync();
        Assert.EndsWith(": ya no le queda ningún turno abierto aquí: se cierra solo en cuanto llegue a eleventa el corte del turno de Cajero de prueba en «Caja 1».",
            await TurnoPropioEnEleventa.AvisoAsync(db, ahora));
        // Sin contar ese cierre (es el que se manda), terminó.
        Assert.True((await TurnoPropioEnEleventa.ComoVaAsync(db, anotado.Id, cierre.Id)).Termino);

        // Llegó el cierre; algo que se intentó escribir en él sin confirmarse también lo retiene. Por revisar ya no.
        cierre.Estado = EstadoEnvioEleventa.Enviada;
        var sinConfirmar = new EnvioAEleventa { Tipo = TipoEnvioEleventa.MovimientoDeCaja, CreadoUtc = ahora, Intentos = 1, TurnoPropioId = anotado.Id };
        db.EnviosAEleventa.Add(sinConfirmar);
        await db.SaveChangesAsync();
        Assert.EndsWith(": ya no le queda ningún turno abierto aquí: se cierra solo en cuanto se confirme en eleventa lo que se le intentó mandar (1 por mandar).",
            await TurnoPropioEnEleventa.AvisoAsync(db, ahora));
        sinConfirmar.Estado = EstadoEnvioEleventa.PorRevisar;
        await db.SaveChangesAsync();
        Assert.EndsWith(Termino, await TurnoPropioEnEleventa.AvisoAsync(db, ahora));

        // El puente lo intentó cerrar y eleventa no lo dejó: lo dice, con el motivo de su aviso.
        await new RegistroAvisos(db).PonerAsync(new AvisoNuevo(c.Datos.SucursalId, ModulosDeAvisos.Eleventa.Clave, TurnoPropioEnEleventa.ClaveSinCerrar,
            NivelAviso.Atencion, TurnoPropioEnEleventa.SinCerrarTitulo, TurnoPropioEnEleventa.SinCerrar("Eleventa no dejó cerrar el turno.")));
        await db.SaveChangesAsync();
        Assert.EndsWith(": el puente no lo pudo cerrar: Eleventa no dejó cerrar el turno. Se vuelve a intentar solo en cada vuelta.",
            await TurnoPropioEnEleventa.AvisoAsync(db, ahora));

        // Cerrado, no se avisa, y el siguiente es otro, con otra hora.
        anotado.CerradoUtc = ahora;
        await db.SaveChangesAsync();
        Assert.Null(await TurnoPropioEnEleventa.AvisoAsync(db, ahora));
        var otro = await TurnoPropioEnEleventa.ParaEscribirAsync(db, 4, 30000, ahora);
        Assert.NotEqual((anotado.Id, anotado.InicioUtc), (otro.Id, otro.InicioUtc));
    }
}
