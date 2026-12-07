using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PapeleriaPos.Eleventa;
using PapeleriaPos.Eleventa.Importacion;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Avisos;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Control;
using PapeleriaPos.Nucleo.Importacion;
using PapeleriaPos.Nucleo.Turnos;
using PapeleriaPos.Nucleo.Ventas;
using PapeleriaPos.Pruebas.Eleventa;
using PapeleriaPos.Servicio;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// El piloto, pasos 3 y 4 (docs/migracion-eleventa.md, «Mandar cada venta» y lo que sigue): cada venta cobrada entra a la
/// bandeja hacia eleventa; al cobrar se intenta ya, y el ticket sale con el folio de eleventa si contestó a tiempo. Detrás
/// van sus cancelaciones y devoluciones y las entradas y salidas de efectivo. El cierre del turno no: mientras dure el
/// piloto, el corte se hace en eleventa (CorteEnElPilotoTests).
/// </summary>
public class EnvioEleventaApiTests
{
    private const int CajaEleventa = 4;

    private static (string, string)[] Ajustes(string servidor, int puerto, string ruta, double segundosAlCobrar = 10) =>
    [
        ("Eleventa:Escribir", "true"), ("Eleventa:Servidor", servidor), ("Eleventa:Puerto", puerto.ToString(CultureInfo.InvariantCulture)),
        ("Eleventa:Base", ruta), ("Eleventa:Usuario", "SYSDBA"),
        ("Eleventa:Clave", Environment.GetEnvironmentVariable("PRUEBAS_FIREBIRD_CLAVE") is { Length: > 0 } clave ? clave : "masterkey"),
        ("Eleventa:Caja", CajaEleventa.ToString(CultureInfo.InvariantCulture)), ("Eleventa:Cajero", "7"),
        ("Eleventa:SegundosAlCobrar", segundosAlCobrar.ToString(CultureInfo.InvariantCulture)),
        // Que en la prueba solo mande el cobro o quien lo pida, no la vuelta de fondo.
        ("Eleventa:SegundosEntreEnvios", "3600"),
        // Sin respaldo propio de eleventa (lo prueban RespaldoDeEleventaTests y RespaldoDelPilotoTests).
        ("Eleventa:RespaldoObligatorio", "false"),
    ];

    private static (string, string)[] Ajustes(ServidorEleventa e) => Ajustes(e.Servidor, e.Puerto, e.Base);

    private static async Task<T> Leer<T>(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        return (await r.Content.ReadFromJsonAsync<T>())!;
    }

    private sealed record Caja(HttpClient Http, CajaDto Datos, SesionDto Sesion, TurnoDto Turno, ResultadoBusquedaDto Producto);

    private static async Task<Caja> AbrirAsync(ServicioDePrueba servicio)
    {
        var http = servicio.Fabrica.CreateClient();
        var caja = (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single();
        var sesion = await Leer<SesionDto>(await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("cajero", "1111")));
        var turno = await Leer<TurnoDto>(await http.PostAsJsonAsync("api/turnos", new SolicitudTurno(caja.Id, sesion.UsuarioId, 50000)));
        var producto = (await http.GetFromJsonAsync<List<ResultadoBusquedaDto>>($"api/productos/buscar?q=pluma%20punto%20fino&sucursalId={caja.SucursalId}"))!
            .First(r => r.Codigo is not null);
        return new Caja(http, caja, sesion, turno, producto);
    }

    /// <summary>Dos del producto y un artículo común de $15, en efectivo.</summary>
    private static async Task<TicketDto> CobrarAsync(Caja c)
    {
        var total = 2 * c.Producto.PrecioCentavos + 1500;
        return await Leer<TicketDto>(await c.Http.PostAsJsonAsync("api/ventas", new SolicitudCobro(c.Datos.Id, c.Turno.Id, c.Sesion.UsuarioId,
            [new LineaSolicitada(c.Producto.VarianteId, null, 2000), new LineaSolicitada(null, null, 1000, "Recuerdo", 1500)],
            [new CobroSolicitado(FormaPago.Efectivo, total + 10000)])));
    }

    private static async Task<EstadoEnviosEleventaDto> EnviosAsync(Caja c) => (await c.Http.GetFromJsonAsync<EstadoEnviosEleventaDto>("api/eleventa/envios"))!;

    /// <param name="abierta">
    /// Si la caja ya está abierta en eleventa: en el piloto el turno lo abre eleventa con su fondo, no el puente
    /// (CorteEnElPiloto).
    /// </param>
    private static async Task<EleventaDePrueba> EleventaAsync(bool conComunes = true, bool abierta = true)
    {
        var e = await EleventaDePrueba.CrearAsync();
        await e.EjecutarAsync("INSERT INTO CAJAS (ID, NOMBRE, ULTIMA_IP) VALUES (4, 'Caja 2', '10.0.0.19')");
        await e.EjecutarAsync("INSERT INTO DEPARTAMENTOS (ID, NOMBRE) VALUES (5, 'Papelería')");
        if (conComunes)
            await e.EjecutarAsync("INSERT INTO DEPARTAMENTOS (ID, NOMBRE) VALUES (9, @nombre)", ("nombre", EnvioEleventa.DepartamentoComunes));
        await e.ProductoAsync(10, "PLU-FINA", "Pluma punto fino", depto: 5, costo: 4, precio: 9, existencia: 50);
        await e.EjecutarAsync("INSERT INTO VENTATICKETS (FOLIO, CAJA_ID, CAJERO_ID, OPERACION_ID, ESTA_ABIERTO, VENDIDO_EN) VALUES (41, 1, 1, -1, 'f', CURRENT_TIMESTAMP)");
        if (abierta)
            await e.AbrirCajaAsync(CajaEleventa, cajero: 7, AperturaEnEleventa(), fondo: 300);
        return e;
    }

    /// <summary>Cuando la cajera abrió la caja en eleventa: un rato antes, en la hora de la tienda.</summary>
    private static DateTime AperturaEnEleventa()
    {
        var hora = HoraMexico.ALocal(DateTime.UtcNow).AddMinutes(-30);
        return new DateTime(hora.Ticks - hora.Ticks % TimeSpan.TicksPerSecond);
    }

    /// <summary>La pluma de la caja vino del producto 10 de eleventa (como lo deja la importación).</summary>
    private static async Task MapearAsync(ServicioDePrueba servicio, Guid varianteId)
    {
        await using var db = servicio.Base();
        db.MapeosImportacion.Add(new MapeoImportacion { Origen = SincronizacionEleventa.Origen, Entidad = nameof(Variante), IdOrigen = "10", IdNuevo = varianteId });
        await db.SaveChangesAsync();
    }

    [FactConFirebird]
    public async Task Al_cobrar_el_ticket_sale_con_el_folio_de_eleventa_y_la_devolucion_lo_encuentra()
    {
        await using var e = await EleventaAsync();
        await using var servicio = await ServicioDePrueba.CrearAsync(Ajustes(e.Servidor));
        var c = await AbrirAsync(servicio);
        await MapearAsync(servicio, c.Producto.VarianteId);

        var ticket = await CobrarAsync(c);

        Assert.Equal((42, "42"), (ticket.FolioEleventa, ticket.FolioImpreso));
        // El de la caja, sin letra (2026-11-22).
        Assert.Matches(@"^[1-9]\d*$", ticket.Folio);
        var enEleventa = (await e.FilasAsync("SELECT * FROM VENTATICKETS WHERE FOLIO = 42")).Single();
        Assert.Equal(CajaEleventa, Convert.ToInt32(enEleventa["CAJA_ID"]));
        Assert.Equal(ticket.TotalCobradoCentavos / 100.0, Convert.ToDouble(enEleventa["TOTAL"]), 2);
        // Las líneas de la venta no guardan su orden: se buscan por su código.
        var articulos = await e.FilasAsync("SELECT PRODUCTO_CODIGO, CANTIDAD FROM VENTATICKETS_ARTICULOS WHERE TICKET_ID = @t", ("t", enEleventa["ID"]));
        Assert.Equal(2, articulos.Count);
        var pluma = Assert.Single(articulos, a => (string)a["PRODUCTO_CODIGO"]! == "PLU-FINA");
        Assert.Equal(2, Convert.ToDouble(pluma["CANTIDAD"]), 3);
        Assert.Single(articulos, a => ((string)a["PRODUCTO_CODIGO"]!).StartsWith("COMUN-", StringComparison.Ordinal));
        Assert.Equal(48, Convert.ToDouble(await e.ValorAsync("SELECT CANTIDAD_ACTUAL FROM INVENTARIO_BALANCES WHERE PRODUCTO_ID = 10")), 3);

        // El folio de eleventa abre la devolución en la caja nueva, y la reimpresión también lo lleva.
        var porFolio = await Leer<VentaParaDevolverDto>(await c.Http.GetAsync($"api/sucursales/{c.Datos.SucursalId}/ventas/folio/42"));
        Assert.Equal(ticket.Folio, porFolio.Folio);
        Assert.Equal(42, (await Leer<TicketDto>(await c.Http.GetAsync($"api/ventas/{ticket.VentaId}/ticket"))).FolioEleventa);
        var envios = await EnviosAsync(c);
        Assert.Equal((true, 0, 0), (envios.Activo, envios.Pendientes, envios.PorRevisar));
    }

    [FactConFirebird]
    public async Task Si_no_entra_queda_en_la_bandeja_y_se_manda_despues_sin_duplicarse()
    {
        // Sin el departamento de los comunes, eleventa no puede recibir el artículo común: no es la red.
        await using var e = await EleventaAsync(conComunes: false);
        await using var servicio = await ServicioDePrueba.CrearAsync(Ajustes(e.Servidor));
        var c = await AbrirAsync(servicio);

        var ticket = await CobrarAsync(c);

        Assert.Null(ticket.FolioEleventa);
        Assert.Equal(ticket.Folio, ticket.FolioImpreso);
        var antes = await EnviosAsync(c);
        Assert.Equal(1, antes.Pendientes);
        Assert.Contains(EnvioEleventa.DepartamentoComunes, antes.PorAtender.Single().Error);
        // Eleventa la rechazó: allá no está, y la lectura la descuenta como lo pendiente.
        var enCurso = servicio.Fabrica.Services.GetRequiredService<EnvioVentasEleventa>().EnCurso;
        using (var vigilancia = enCurso.Vigilar())
            Assert.Equal([antes.PorAtender.Single().Id], vigilancia.Rechazados());

        await e.EjecutarAsync("INSERT INTO DEPARTAMENTOS (ID, NOMBRE) VALUES (9, @nombre)", ("nombre", EnvioEleventa.DepartamentoComunes));
        Assert.Equal(HttpStatusCode.Accepted, (await c.Http.PostAsync("api/eleventa/enviar", null)).StatusCode);
        var despues = await EsperarAsync(c, x => x.Pendientes == 0);

        Assert.Empty(despues.PorAtender);
        using (var vigilancia = enCurso.Vigilar())
            Assert.Empty(vigilancia.Rechazados());
        Assert.Equal(42, (await Leer<TicketDto>(await c.Http.GetAsync($"api/ventas/{ticket.VentaId}/ticket"))).FolioEleventa);
        Assert.Equal(1, Convert.ToInt32(await e.ValorAsync("SELECT COUNT(*) FROM VENTATICKETS WHERE CAJA_ID = 4 AND ESTA_ABIERTO = 'f'")));
    }

    [FactConFirebird]
    public async Task Sin_la_caja_abierta_en_eleventa_la_venta_espera_y_entra_al_turno_que_abre_eleventa()
    {
        // Después del corte en eleventa y antes de volver a abrir la caja allá: el puente no abre el turno (CorteEnElPiloto).
        await using var e = await EleventaAsync(abierta: false);
        await using var servicio = await ServicioDePrueba.CrearAsync(Ajustes(e.Servidor));
        var c = await AbrirAsync(servicio);
        await MapearAsync(servicio, c.Producto.VarianteId);

        var ticket = await CobrarAsync(c);

        Assert.Null(ticket.FolioEleventa);
        var antes = await EnviosAsync(c);
        Assert.Equal((1, CorteEnElPiloto.AbreLaCajaEnEleventa), (antes.Pendientes, antes.PorAtender.Single().Error));
        Assert.Empty(await e.FilasAsync("SELECT ID FROM TURNOS"));

        var turno = await e.AbrirCajaAsync(CajaEleventa, cajero: 7, AperturaEnEleventa(), fondo: 300);
        Assert.Equal(HttpStatusCode.Accepted, (await c.Http.PostAsync("api/eleventa/enviar", null)).StatusCode);
        var despues = await EsperarAsync(c, x => x.Pendientes == 0);

        Assert.Empty(despues.PorAtender);
        var enEleventa = (await e.FilasAsync("SELECT T.ID, T.DINERO_INICIAL FROM TURNOS T")).Single();
        Assert.Equal((turno, 300m), (Convert.ToInt32(enEleventa["ID"]), (decimal)enEleventa["DINERO_INICIAL"]!));
        Assert.Equal(turno, Convert.ToInt32(await e.ValorAsync("SELECT TURNO_ID FROM VENTATICKETS WHERE CAJA_ID = 4 AND ESTA_ABIERTO = 'f'")));
    }

    [Fact]
    public async Task Si_eleventa_no_contesta_el_ticket_sale_con_el_folio_de_la_caja_y_el_siguiente_cobro_ya_no_espera()
    {
        // Nadie escucha en ese puerto: como la caja principal apagada.
        await using var servicio = await ServicioDePrueba.CrearAsync(Ajustes("127.0.0.1", 1, @"C:\eleventa\PDVDATA.FDB", segundosAlCobrar: 20));
        var c = await AbrirAsync(servicio);

        var primero = await CobrarAsync(c);
        var reloj = Stopwatch.StartNew();
        var segundo = await CobrarAsync(c);
        reloj.Stop();

        Assert.Equal((primero.Folio, segundo.Folio), (primero.FolioImpreso, segundo.FolioImpreso));
        Assert.Null(primero.FolioEleventa);
        // Después de la falla de red, el cobro no espera a eleventa: la venta se manda en la vuelta.
        // Lejos de los 20 s del plazo: con el CI cargado, un cobro normal ya llegó a tardar casi 6 s.
        Assert.True(reloj.Elapsed < TimeSpan.FromSeconds(15), $"El segundo cobro tardó {reloj.Elapsed}.");
        var envios = await EnviosAsync(c);
        Assert.Equal(2, envios.Pendientes);
        Assert.StartsWith("No contesta el eleventa de 127.0.0.1", envios.UltimoError);
        Assert.True(envios.PorAtender[0].Intentos >= 1);
    }

    [Fact]
    public async Task Lo_cobrado_con_tarjeta_queda_por_revisar()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync(Ajustes("127.0.0.1", 1, @"C:\eleventa\PDVDATA.FDB"));
        var c = await AbrirAsync(servicio);

        // En el piloto la caja solo cobra en efectivo (SoloEfectivoEnElPilotoTests); con tarjeta solo llega lo que se cobró
        // sin conexión antes de saberlo, y eso ya pasó: se guarda y va a la bandeja.
        var paquete = (await c.Http.GetFromJsonAsync<PaqueteContingenciaDto>($"api/cajas/{c.Datos.Id}/paquete"))!;
        var venta = new VentaContingenciaDto(Guid.NewGuid(), c.Datos.Id, c.Turno.Id, c.Sesion.UsuarioId, paquete.UltimoFolio + 1, DateTime.UtcNow,
            [new LineaContingenciaDto(null, null, "Recuerdo", 1000, 1500)], [new CobroSolicitado(FormaPago.Tarjeta, 1500, "4821")]);
        Assert.True((await c.Http.PostAsJsonAsync("api/bandeja/ventas", venta)).IsSuccessStatusCode);
        // La vuelta de fondo la revisa (el estado se lee en dos consultas: se espera a que las dos lo digan).
        var envios = await EsperarAsync(c, x => x.PorRevisar == 1 && x.PorAtender.All(e => e.Estado == EstadoEnvioEleventa.PorRevisar));

        Assert.Equal((0, 1), (envios.Pendientes, envios.PorRevisar));
        Assert.Equal((EstadoEnvioEleventa.PorRevisar, 0), (envios.PorAtender.Single().Estado, envios.PorAtender.Single().Intentos));
        Assert.Contains("tarjeta", envios.PorAtender.Single().Error);
    }

    [Fact]
    public async Task Sin_escribir_a_eleventa_no_hay_bandeja()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync();
        var c = await AbrirAsync(servicio);

        var ticket = await CobrarAsync(c);
        await MovimientoAsync(c, TipoMovimientoCaja.Salida, 10000, "Garrafón de agua");

        Assert.Null(ticket.FolioEleventa);
        var envios = await EnviosAsync(c);
        Assert.Equal((false, 0, null), (envios.Activo, envios.Pendientes, envios.Problema));
        await using var db = servicio.Base();
        Assert.Empty(db.EnviosAEleventa);
    }

    private static async Task<ComprobanteMovimientoDto> MovimientoAsync(Caja c, TipoMovimientoCaja tipo, long montoCentavos, string motivo) =>
        await Leer<ComprobanteMovimientoDto>(await c.Http.PostAsJsonAsync($"api/turnos/{c.Turno.Id}/movimientos",
            new SolicitudMovimiento(tipo, montoCentavos, motivo, c.Sesion.UsuarioId)));

    [Fact]
    public async Task Las_entradas_y_salidas_entran_a_la_bandeja_con_el_movimiento_tambien_las_de_contingencia()
    {
        // Nadie escucha en ese puerto: como la caja principal apagada.
        await using var servicio = await ServicioDePrueba.CrearAsync(Ajustes("127.0.0.1", 1, @"C:\eleventa\PDVDATA.FDB", segundosAlCobrar: 20));
        var c = await AbrirAsync(servicio);

        // Antes de la primera venta: eleventa también abre el turno para una entrada.
        await MovimientoAsync(c, TipoMovimientoCaja.Entrada, 20000, "Cambio del banco");
        var sinConexion = await c.Http.PostAsJsonAsync($"api/bandeja/turnos/{c.Turno.Id}/movimientos",
            new MovimientoContingenciaDto(Guid.NewGuid(), TipoMovimientoCaja.Salida, 10000, "Garrafón de agua", c.Sesion.UsuarioId, DateTime.UtcNow));
        // Se intentó ya, sin esperar la vuelta de fondo. El intento se ve desde que empieza y su error, hasta que termina: en Windows, unos 2 s con el puerto cerrado.
        var envios = await EsperarAsync(c, x => x.PorAtender.Count > 0 && x.PorAtender[0].Intentos >= 1 && x.UltimoError is not null);

        Assert.True(sinConexion.IsSuccessStatusCode, await sinConexion.Content.ReadAsStringAsync());
        Assert.Equal(2, envios.Pendientes);
        Assert.Equal([TipoEnvioEleventa.MovimientoDeCaja, TipoEnvioEleventa.MovimientoDeCaja], envios.PorAtender.Select(x => x.Tipo));
        Assert.Equal(["Entrada de efectivo: Cambio del banco", "Salida de efectivo: Garrafón de agua"], envios.PorAtender.Select(x => x.Descripcion));
        Assert.Equal([20000L, 10000], envios.PorAtender.Select(x => x.TotalCentavos));
        Assert.StartsWith("No contesta el eleventa de 127.0.0.1", envios.UltimoError);
    }

    [FactConFirebird]
    public async Task Las_entradas_y_salidas_llegan_a_eleventa_y_su_turno_sigue_abierto_para_su_corte()
    {
        await using var e = await EleventaAsync();
        await e.EjecutarAsync("INSERT INTO USUARIOS (ID, USUARIO) VALUES (7, 'cajera2')");
        await using var servicio = await ServicioDePrueba.CrearAsync(Ajustes(e.Servidor));
        var c = await AbrirAsync(servicio);
        await MapearAsync(servicio, c.Producto.VarianteId);

        // La entrada, antes de la primera venta, va al turno que abrió eleventa y se manda ya, sin esperar la vuelta.
        await MovimientoAsync(c, TipoMovimientoCaja.Entrada, 20000, "Cambio del banco");
        var trasLaEntrada = await EsperarAsync(c, x => x.Pendientes == 0);
        var ticket = await CobrarAsync(c);
        await MovimientoAsync(c, TipoMovimientoCaja.Salida, 10000, "Garrafón de agua");
        var envios = await EsperarAsync(c, x => x.Pendientes == 0);
        // Mientras dure el piloto, el corte se hace en eleventa: el de la caja nueva no se hace ni cierra el turno de allá.
        var corte = await c.Http.PostAsJsonAsync($"api/turnos/{c.Turno.Id}/corte-z", new SolicitudCorteZ((await EncargadoAsync(c)).UsuarioId, 70000, Pin: "2222"));

        Assert.Equal(0, trasLaEntrada.Pendientes);
        Assert.Equal((0, 0), (envios.Pendientes, envios.PorRevisar));
        Assert.Equal(HttpStatusCode.BadRequest, corte.StatusCode);
        // Un solo turno en eleventa: el que abrió eleventa, con la entrada, la venta y la salida, y sigue abierto para su corte.
        var turno = (await e.FilasAsync("SELECT * FROM TURNOS")).Single();
        Assert.Null(turno["TERMINO_EN"]);
        var venta = (await e.FilasAsync("SELECT TOTAL, TURNO_ID FROM VENTATICKETS WHERE CAJA_ID = 4 AND ESTA_ABIERTO = 'f'")).Single();
        Assert.Equal((ticket.TotalCobradoCentavos / 100.0, turno["ID"]), (Math.Round(Convert.ToDouble(venta["TOTAL"]), 2), venta["TURNO_ID"]));
        var manuales = await e.FilasAsync("SELECT TIPO, MONTO, DESCRIPCION, ID_TURNO FROM CORTE_MOVIMIENTOS WHERE DESCRIPCION NOT STARTING WITH 'Efectivo ' ORDER BY ID");
        Assert.Equal([("Entrada", 200m, "Cambio del banco"), ("Salida", 100m, "Garrafón de agua")],
            manuales.Select(m => ((string)m["TIPO"]!, (decimal)m["MONTO"]!, (string)m["DESCRIPCION"]!)));
        Assert.All(manuales, m => Assert.Equal(turno["ID"], m["ID_TURNO"]));
        Assert.Equal((200m, 100m), ((decimal)turno["ACUMULADO_ENTRADAS"]!, (decimal)turno["ACUMULADO_SALIDAS"]!));
        Assert.Empty(await e.FilasAsync("SELECT TIPO FROM CORTE_MOVIMIENTOS WHERE DESCRIPCION STARTING WITH 'Efectivo '"));
    }

    private static async Task<SesionDto> EncargadoAsync(Caja c) =>
        await Leer<SesionDto>(await c.Http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("encargado", "2222")));

    /// <summary>El dueño: tiene «Configuración de la tienda».</summary>
    private static async Task<SesionDto> DuenoAsync(Caja c) =>
        await Leer<SesionDto>(await c.Http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("dueno", "3333")));

    /// <summary>Anotar que ya quedó en eleventa a mano, como quien entró.</summary>
    private static async Task<HttpResponseMessage> AManoAsync(Caja c, Guid envio, SesionDto quien, string? nota = null) =>
        await c.Http.PostAsJsonAsync($"api/eleventa/envios/{envio}/a-mano", new SolicitudRevision(quien.UsuarioId, nota));

    /// <summary>
    /// Cobrar con la bandeja ocupada: el cobro no la espera ni la intenta mandar. Lo que nunca se intentó mandar se deja por
    /// revisar (o se descarta) sin buscarlo en eleventa.
    /// </summary>
    private static async Task<TicketDto> CobrarSinIntentarAsync(ServicioDePrueba servicio, Caja c)
    {
        TicketDto ticket;
        using (await servicio.Fabrica.Services.GetRequiredService<EnvioVentasEleventa>().CandadoAsync(CancellationToken.None))
            ticket = await CobrarAsync(c);
        Assert.Equal(0, (await EnviosAsync(c)).PorAtender.Single().Intentos);
        return ticket;
    }

    /// <summary>Dejar por revisar lo que no entra, como quien entró.</summary>
    private static async Task<HttpResponseMessage> PorRevisarAsync(Caja c, Guid envio, SesionDto quien, string? nota = null) =>
        await c.Http.PostAsJsonAsync($"api/eleventa/envios/{envio}/revisar", new SolicitudRevision(quien.UsuarioId, nota));

    [FactConFirebird]
    public async Task La_cancelacion_y_la_devolucion_llegan_a_eleventa_en_orden_y_su_turno_sigue_abierto()
    {
        await using var e = await EleventaAsync();
        await e.EjecutarAsync("INSERT INTO USUARIOS (ID, USUARIO) VALUES (7, 'cajera2')");
        await using var servicio = await ServicioDePrueba.CrearAsync(Ajustes(e.Servidor));
        var c = await AbrirAsync(servicio);
        await MapearAsync(servicio, c.Producto.VarianteId);
        var encargado = await EncargadoAsync(c);

        var primero = await CobrarAsync(c);
        var segundo = await CobrarAsync(c);
        await Leer<ComprobanteDevolucionDto>(await c.Http.PostAsJsonAsync($"api/ventas/{primero.VentaId}/cancelacion",
            new SolicitudCancelacion(encargado.UsuarioId, c.Datos.Id, "Se arrepintió")));
        var paraDevolver = await Leer<VentaParaDevolverDto>(await c.Http.GetAsync($"api/sucursales/{c.Datos.SucursalId}/ventas/folio/{segundo.FolioEleventa}"));
        var pluma = paraDevolver.Lineas.Single(l => l.LlevaInventario);
        await Leer<ComprobanteDevolucionDto>(await c.Http.PostAsJsonAsync($"api/ventas/{segundo.VentaId}/devoluciones",
            new SolicitudDevolucion(encargado.UsuarioId, c.Datos.Id, "No era la que buscaba", [new LineaDevolucionSolicitada(pluma.LineaId, 1000)])));
        var envios = await EsperarAsync(c, x => x.Pendientes == 0);

        Assert.Equal((0, 0), (envios.Pendientes, envios.PorRevisar));
        Assert.Equal((42, 43), (primero.FolioEleventa, segundo.FolioEleventa));
        Assert.Equal("t", (string)(await e.ValorAsync("SELECT ESTA_CANCELADO FROM VENTATICKETS WHERE FOLIO = 42"))!);
        Assert.Equal(["C", "P"], (await e.FilasAsync("SELECT TIPO_DEVOLUCION FROM DEVOLUCIONES ORDER BY ID")).Select(d => (string)d["TIPO_DEVOLUCION"]!));
        // 50 − 2 − 2 + 2 de la cancelación + 1 de la devolución.
        Assert.Equal(49, Convert.ToDouble(await e.ValorAsync("SELECT CANTIDAD_ACTUAL FROM INVENTARIO_BALANCES WHERE PRODUCTO_ID = 10")), 3);
        // Mientras dure el piloto, el corte se hace en eleventa: el turno de allá sigue abierto.
        Assert.Null((await e.FilasAsync("SELECT * FROM TURNOS")).Single()["TERMINO_EN"]);
    }

    /// <summary>
    /// Eleventa se actualizó a una versión de su base en la que el puente no se probó (auditoría 2, A11-54): el cobro no escribe nada, lo vendido
    /// espera en la bandeja (no queda por revisar) y la pantalla de la caja lo dice. Con la versión probada, se manda solo.
    /// </summary>
    [FactConFirebird]
    public async Task Con_una_version_de_eleventa_sin_probar_lo_vendido_espera_y_la_caja_lo_dice()
    {
        await using var e = await EleventaAsync();
        await e.EjecutarAsync("UPDATE SCHEMA_INFO SET VERSION_DB = 217");
        await using var servicio = await ServicioDePrueba.CrearAsync(Ajustes(e.Servidor));
        var c = await AbrirAsync(servicio);
        await MapearAsync(servicio, c.Producto.VarianteId);

        var ticket = await CobrarAsync(c);

        Assert.Null(ticket.FolioEleventa);
        var envios = await EnviosAsync(c);
        Assert.Equal((1, 0), (envios.Pendientes, envios.PorRevisar));
        Assert.StartsWith("Eleventa tiene la versión 217 de su base", envios.PorAtender.Single().Error);
        Assert.Equal(0, Convert.ToInt32(await e.ValorAsync("SELECT COUNT(*) FROM VENTATICKETS WHERE CAJA_ID = @c AND ESTA_ABIERTO = 'f'", ("c", CajaEleventa))));
        var pantalla = await Leer<PuenteEleventaDto>(await c.Http.GetAsync("api/eleventa/pantalla"));
        Assert.Contains(pantalla.Avisos, a => a.StartsWith("Eleventa tiene la versión 217 de su base", StringComparison.Ordinal));
        // El siguiente cobro ni lo intenta: espera detrás.
        Assert.Null((await CobrarAsync(c)).FolioEleventa);
        Assert.Equal(2, (await EnviosAsync(c)).Pendientes);

        // Se probó esa versión (o eleventa volvió a la de antes): la lectura la ve y la bandeja vuelve a escribir.
        await e.EjecutarAsync("UPDATE SCHEMA_INFO SET VERSION_DB = 216");
        servicio.Fabrica.Services.GetRequiredService<EnvioVentasEleventa>().VersionLeida(216);
        var despues = await EsperarAsync(c, x => x.Pendientes == 0);
        Assert.Equal((0, 0), (despues.Pendientes, despues.PorRevisar));
        Assert.Equal(2, Convert.ToInt32(await e.ValorAsync("SELECT COUNT(*) FROM VENTATICKETS WHERE CAJA_ID = @c AND ESTA_ABIERTO = 'f'", ("c", CajaEleventa))));
        Assert.DoesNotContain((await Leer<PuenteEleventaDto>(await c.Http.GetAsync("api/eleventa/pantalla"))).Avisos,
            a => a.StartsWith("Eleventa tiene la versión", StringComparison.Ordinal));
    }

    /// <summary>Una versión probada después se agrega en la configuración de la PC (<c>Eleventa:VersionesProbadas</c>): con ella, se escribe.</summary>
    [FactConFirebird]
    public async Task Una_version_agregada_en_la_configuracion_se_escribe()
    {
        await using var e = await EleventaAsync();
        await e.EjecutarAsync("UPDATE SCHEMA_INFO SET VERSION_DB = 217");
        await using var servicio = await ServicioDePrueba.CrearAsync([.. Ajustes(e.Servidor), ("Eleventa:VersionesProbadas:0", "217")]);
        var c = await AbrirAsync(servicio);
        await MapearAsync(servicio, c.Producto.VarianteId);

        var ticket = await CobrarAsync(c);

        Assert.NotNull(ticket.FolioEleventa);
        Assert.Equal((0, 0), ((await EnviosAsync(c)).Pendientes, (await EnviosAsync(c)).PorRevisar));
    }

    [Fact]
    public async Task Lo_cancelado_antes_de_intentar_mandarlo_ya_no_se_manda()
    {
        // Sin eleventa al cobrar (nunca se intentó mandar), la venta y su cancelación se descartan sin buscarla allá: nunca
        // salió.
        await using var servicio = await ServicioDePrueba.CrearAsync(Ajustes("127.0.0.1", 1, @"C:\eleventa\PDVDATA.FDB", segundosAlCobrar: 20));
        var c = await AbrirAsync(servicio);
        var encargado = await EncargadoAsync(c);
        // La bandeja está ocupada al cobrar: el cobro no la espera ni la intenta.
        TicketDto ticket;
        using (await servicio.Fabrica.Services.GetRequiredService<EnvioVentasEleventa>().CandadoAsync(CancellationToken.None))
            ticket = await CobrarAsync(c);
        Assert.Equal(0, (await EnviosAsync(c)).PorAtender.Single().Intentos);

        await Leer<ComprobanteDevolucionDto>(await c.Http.PostAsJsonAsync($"api/ventas/{ticket.VentaId}/cancelacion",
            new SolicitudCancelacion(encargado.UsuarioId, c.Datos.Id, "Se arrepintió")));
        var envios = await EsperarAsync(c, x => x.Pendientes == 0);

        Assert.Equal((0, 0), (envios.Pendientes, envios.PorRevisar));
        await using var revision = servicio.Base();
        Assert.All(revision.EnviosAEleventa.ToList(), x => Assert.Equal(EstadoEnvioEleventa.Descartada, x.Estado));
        Assert.Equal([TipoEnvioEleventa.Venta, TipoEnvioEleventa.Cancelacion], revision.EnviosAEleventa.Select(x => x.Tipo).AsEnumerable().Order());
    }

    [Fact]
    public async Task Lo_cancelado_despues_de_intentar_mandarlo_no_se_descarta_mientras_eleventa_no_conteste()
    {
        // Ya se intentó mandar: cualquier intento pudo dejarla allá (aunque el último ni se haya conectado). Sin eleventa no se
        // sabe, y no se descarta: se queda pendiente, y su cancelación detrás.
        await using var servicio = await ServicioDePrueba.CrearAsync(Ajustes("127.0.0.1", 1, @"C:\eleventa\PDVDATA.FDB", segundosAlCobrar: 20));
        var c = await AbrirAsync(servicio);
        var encargado = await EncargadoAsync(c);
        var ticket = await CobrarAsync(c);
        Assert.Equal(1, (await EnviosAsync(c)).PorAtender.Single().Intentos);

        await Leer<ComprobanteDevolucionDto>(await c.Http.PostAsJsonAsync($"api/ventas/{ticket.VentaId}/cancelacion",
            new SolicitudCancelacion(encargado.UsuarioId, c.Datos.Id, "Se arrepintió")));
        Assert.Equal(HttpStatusCode.Accepted, (await c.Http.PostAsync("api/eleventa/enviar", null)).StatusCode);
        var envios = await PilotoDePrueba.EsperarElIntentoCompletoAsync(servicio, () => EnviosAsync(c),
            x => Cuadra(x) && x.PorAtender.Any(p => p.Tipo == TipoEnvioEleventa.Venta && p.Intentos >= 3));

        Assert.Equal([(TipoEnvioEleventa.Venta, EstadoEnvioEleventa.Pendiente), (TipoEnvioEleventa.Cancelacion, EstadoEnvioEleventa.Pendiente)],
            envios.PorAtender.Select(p => (p.Tipo, p.Estado)));
    }

    [Fact]
    public async Task Lo_que_no_entra_se_puede_dejar_por_revisar_para_que_lo_demas_pase()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync(Ajustes("127.0.0.1", 1, @"C:\eleventa\PDVDATA.FDB", segundosAlCobrar: 20));
        var c = await AbrirAsync(servicio);
        await CobrarSinIntentarAsync(servicio, c);
        var pendiente = (await EnviosAsync(c)).PorAtender.Single();
        var dueno = await DuenoAsync(c);

        var dejado = await Leer<EstadoEnviosEleventaDto>(await PorRevisarAsync(c, pendiente.Id, dueno));
        var otraVez = await PorRevisarAsync(c, pendiente.Id, dueno);

        Assert.Equal((0, 1), (dejado.Pendientes, dejado.PorRevisar));
        Assert.StartsWith("Se dejó para revisar a mano.", dejado.PorAtender.Single().Error);
        Assert.Equal(HttpStatusCode.BadRequest, otraVez.StatusCode);
    }

    [Fact]
    public async Task Sin_eleventa_no_se_deja_por_revisar_lo_que_ya_se_intento_mandar()
    {
        // Un intento pudo dejarla en eleventa aunque aquí no se supo: si se anotara a mano quedaría dos veces. Sin eleventa no
        // se sabe, y no se deja por revisar.
        await using var servicio = await ServicioDePrueba.CrearAsync(Ajustes("127.0.0.1", 1, @"C:\eleventa\PDVDATA.FDB", segundosAlCobrar: 20));
        var c = await AbrirAsync(servicio);
        await CobrarAsync(c);
        var pendiente = (await EnviosAsync(c)).PorAtender.Single();
        Assert.True(pendiente.Intentos > 0);

        var rechazo = await PilotoDePrueba.RechazoAsync(await PorRevisarAsync(c, pendiente.Id, await DuenoAsync(c)));

        Assert.EndsWith(EnvioVentasEleventa.SinEleventaNoSeDeja, rechazo);
        Assert.Equal(EstadoEnvioEleventa.Pendiente, (await EnviosAsync(c)).PorAtender.Single().Estado);
    }

    [Fact]
    public async Task Lo_que_ya_quedo_en_eleventa_a_mano_ya_no_se_manda_y_su_devolucion_tambien_va_a_mano()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync(Ajustes("127.0.0.1", 1, @"C:\eleventa\PDVDATA.FDB", segundosAlCobrar: 20));
        var c = await AbrirAsync(servicio);
        var encargado = await EncargadoAsync(c);
        var dueno = await DuenoAsync(c);
        var ticket = await CobrarAsync(c);
        var pendiente = (await EnviosAsync(c)).PorAtender.Single();

        var aMano = await Leer<EstadoEnviosEleventaDto>(await AManoAsync(c, pendiente.Id, dueno));
        var otraVez = await AManoAsync(c, pendiente.Id, dueno);
        var paraDevolver = await Leer<VentaParaDevolverDto>(await c.Http.GetAsync($"api/sucursales/{c.Datos.SucursalId}/ventas/folio/{ticket.Folio}"));
        await Leer<ComprobanteDevolucionDto>(await c.Http.PostAsJsonAsync($"api/ventas/{ticket.VentaId}/devoluciones",
            new SolicitudDevolucion(encargado.UsuarioId, c.Datos.Id, "No era la que buscaba",
                [new LineaDevolucionSolicitada(paraDevolver.Lineas.Single(l => l.LlevaInventario).LineaId, 1000)])));

        Assert.Equal((0, 0), (aMano.Pendientes, aMano.PorRevisar));
        Assert.Empty(aMano.PorAtender);
        Assert.Equal(HttpStatusCode.BadRequest, otraVez.StatusCode);
        await using var db = servicio.Base();
        Assert.Equal(EstadoEnvioEleventa.AMano, db.EnviosAEleventa.Single(x => x.Id == pendiente.Id).Estado);
        // Su ticket en eleventa no se conoce aquí: la devolución no va sola, también se anota a mano.
        var devolucion = await VentasParaEleventa.ArmarDevolucionAsync(db, db.EnviosAEleventa.Single(x => x.Tipo == TipoEnvioEleventa.Devolucion).DevolucionId!.Value);
        Assert.Equal((null, false), (devolucion.Devolucion, devolucion.Descartada));
        Assert.Contains("a mano", devolucion.PorRevisar);
    }


    /// <summary>
    /// Las ventas «a mano» que el historial no pudo ligar a un solo ticket de eleventa (auditoría 2, D12; cómo se decide lo prueba
    /// HistorialPorTramosTests, y «Es esta» contra eleventa, HistorialPorTramosConEleventaTests), sin eleventa: salen en «Por revisar» de la
    /// pantalla del puente; sin poder leer sus tickets, o sin ninguno, solo se puede decir «Ninguna es»; eso las deja revisadas (el «!» se queda
    /// con las que faltan y se quita con la última), queda en la bitácora, se puede volver a decidir y el historial no cambia. El cajero no puede.
    /// </summary>
    [Fact]
    public async Task Una_venta_a_mano_sin_decidir_se_revisa_en_la_pantalla_del_puente_y_ya_revisada_no_avisa()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync(Ajustes("127.0.0.1", 1, @"C:\eleventa\PDVDATA.FDB", segundosAlCobrar: 20));
        var c = await AbrirAsync(servicio);
        var dueno = await DuenoAsync(c);
        var conUno = (await CobrarAsync(c)).VentaId!.Value;
        var sinNinguno = (await CobrarAsync(c)).VentaId!.Value;
        foreach (var envio in (await EnviosAsync(c)).PorAtender)
            await Leer<EstadoEnviosEleventaDto>(await AManoAsync(c, envio.Id, dueno));
        // Como las deja la vuelta del historial: la primera con un ticket de eleventa que podía ser ella (de dos ventas con ese total, por
        // ejemplo), la otra sin ninguno.
        int historial;
        await using (var db = servicio.Base())
        {
            foreach (var venta in new[] { conUno, sinNinguno })
                db.MapeosImportacion.Add(new MapeoImportacion
                {
                    Origen = SincronizacionEleventa.Origen, Entidad = HistorialPorTramos.EntidadAManoSinDecidir,
                    IdOrigen = venta.ToString("N", CultureInfo.InvariantCulture), IdNuevo = venta,
                });
            db.MapeosImportacion.Add(new MapeoImportacion
            {
                Origen = SincronizacionEleventa.Origen, Entidad = HistorialPorTramos.EntidadAManoCandidato,
                IdOrigen = $"{conUno:N}:900:77", IdNuevo = conUno,
            });
            await db.SaveChangesAsync();
            historial = await db.VentasHistoricas.CountAsync();
        }
        async Task<PuenteEleventaDto> PantallaAsync() => (await c.Http.GetFromJsonAsync<PuenteEleventaDto>("api/eleventa/pantalla"))!;
        async Task<List<AvisoDto>> SignoAsync() =>
            [.. (await c.Http.GetFromJsonAsync<List<AvisoDto>>($"api/sucursales/{c.Datos.SucursalId}/avisos?cajaId={c.Datos.Id}"))!
                .Where(a => a.Clave == LecturaEleventa.ClaveDeLaLectura + "a-mano")];
        Task<HttpResponseMessage> DecidirAsync(Guid venta, SesionDto quien, int? ticket = null) =>
            c.Http.PostAsJsonAsync($"api/eleventa/a-mano/{venta}/decision", new SolicitudDecisionAMano(quien.UsuarioId, ticket));
        Task<HttpResponseMessage> RevisarAsync(Guid venta, SesionDto quien) => c.Http.GetAsync($"api/eleventa/a-mano/{venta}?usuarioId={quien.UsuarioId}");

        var antes = await PantallaAsync();
        Assert.Equal([conUno, sinNinguno], antes.PorRevisar.Where(p => p.AManoId is not null).Select(p => p.AManoId!.Value));
        Assert.All(antes.PorRevisar.Where(p => p.AManoId is not null), p => Assert.Equal(HistorialPorTramos.PorRevisarAMano, p.Motivo));
        // El cajero no la puede ver (solo quien tiene «Configuración de la tienda»), y sin decir quién tampoco.
        Assert.Equal((HttpStatusCode.Forbidden, HttpStatusCode.BadRequest),
            ((await RevisarAsync(conUno, c.Sesion)).StatusCode, (await c.Http.GetAsync($"api/eleventa/a-mano/{conUno}")).StatusCode));
        // Sin poder leer eleventa (aquí no hay), o sin ningún ticket, solo «Ninguna es».
        var conUnoEnVivo = await Leer<RevisionAManoDto>(await RevisarAsync(conUno, dueno));
        Assert.Equal((true, 900, (int?)77, false), (conUnoEnVivo.SoloNingunaEs, Assert.Single(conUnoEnVivo.Candidatos).Ticket, conUnoEnVivo.Candidatos[0].Folio,
            conUnoEnVivo.Candidatos[0].YaNoEsta));
        Assert.StartsWith("No se pudo leer eleventa", conUnoEnVivo.Nota);
        var sinNingunoEnVivo = await Leer<RevisionAManoDto>(await RevisarAsync(sinNinguno, dueno));
        Assert.Equal((true, 0), (sinNingunoEnVivo.SoloNingunaEs, sinNingunoEnVivo.Candidatos.Count));
        Assert.StartsWith("En eleventa no había un ticket con ese total", sinNingunoEnVivo.Nota);

        var delCajero = await DecidirAsync(conUno, c.Sesion);
        var esEsta = await DecidirAsync(conUno, dueno, 900);
        var otroTicket = await DecidirAsync(conUno, dueno, 901);
        var ningunaEs = await DecidirAsync(conUno, dueno);

        Assert.Equal((HttpStatusCode.Forbidden, HttpStatusCode.BadRequest, HttpStatusCode.BadRequest, HttpStatusCode.NoContent),
            (delCajero.StatusCode, esEsta.StatusCode, otroTicket.StatusCode, ningunaEs.StatusCode));
        Assert.StartsWith("No se pudo leer eleventa", (await esEsta.Content.ReadFromJsonAsync<ErrorDto>())!.Mensaje);
        var despues = await PantallaAsync();
        Assert.Equal([sinNinguno], despues.PorRevisar.Where(p => p.AManoId is not null).Select(p => p.AManoId!.Value));
        Assert.Equal((conUno, "Ninguna es"), (Assert.Single(despues.AManoRevisadas!).VentaId, despues.AManoRevisadas![0].Decision));
        var folios = antes.PorRevisar.Where(p => p.AManoId is not null).Select(p => p.Descripcion.Replace("Venta ", "").Replace(" anotada a mano", "")).ToList();
        var aviso = Assert.Single(await SignoAsync());
        Assert.Contains($"o ninguno): {folios[1]} del ", aviso.Texto);
        Assert.DoesNotContain($" {folios[0]} del ", aviso.Texto);
        // Ya revisada, se puede volver a decidir; la que se revisó dice lo decidido.
        Assert.True((await Leer<RevisionAManoDto>(await RevisarAsync(conUno, dueno))).NingunaElegida);
        Assert.Equal(HttpStatusCode.NoContent, (await DecidirAsync(conUno, dueno)).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await DecidirAsync(sinNinguno, dueno)).StatusCode);
        Assert.Empty((await PantallaAsync()).PorRevisar.Where(p => p.AManoId is not null));
        Assert.Equal(2, (await PantallaAsync()).AManoRevisadas!.Count);
        Assert.Empty(await SignoAsync());
        Assert.Equal(HttpStatusCode.BadRequest, (await c.Http.GetAsync($"api/eleventa/a-mano/{Guid.NewGuid()}?usuarioId={dueno.UsuarioId}")).StatusCode);
        await using var revision = servicio.Base();
        Assert.Equal(2, await revision.MapeosImportacion.CountAsync(m => m.Entidad == HistorialPorTramos.EntidadAManoRevisada));
        Assert.Equal(historial, await revision.VentasHistoricas.CountAsync());
        Assert.Equal(3, await revision.Bitacora.CountAsync(b => b.Accion == AccionControlada.ConfigurarTienda && b.Resultado == ResultadoBitacora.Hecho
            && b.Detalle!.StartsWith("Revisó en eleventa la venta") && b.Detalle.EndsWith("ninguno de eleventa es ella; el historial de ventas se queda con todos")));
    }

    [Fact]
    public async Task La_lectura_de_eleventa_ve_lo_que_la_bandeja_manda_mientras_lee()
    {
        // Nadie escucha en ese puerto: el intento al cobrar falla enseguida, pero sí se intentó.
        await using var servicio = await ServicioDePrueba.CrearAsync(Ajustes("127.0.0.1", 1, @"C:\eleventa\PDVDATA.FDB", segundosAlCobrar: 20));
        var c = await AbrirAsync(servicio);
        var envios = servicio.Fabrica.Services.GetRequiredService<EnvioVentasEleventa>();

        using var vigilancia = envios.EnCurso.Vigilar();
        await CobrarAsync(c);

        Assert.Equal([(await EnviosAsync(c)).PorAtender.Single().Id], vigilancia.Mandados());
        // Fue la red: no se sabe si entró, no es que eleventa la rechazara.
        Assert.Empty(vigilancia.Rechazados());
    }

    [Fact]
    public async Task Lo_que_quedo_por_revisar_se_anota_a_mano_y_la_lectura_en_curso_lo_ve()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync(Ajustes("127.0.0.1", 1, @"C:\eleventa\PDVDATA.FDB", segundosAlCobrar: 20));
        var c = await AbrirAsync(servicio);
        await CobrarSinIntentarAsync(servicio, c);
        var pendiente = (await EnviosAsync(c)).PorAtender.Single();
        // Se dejó por revisar; después alguien la registra en eleventa a mano mientras se lee eleventa.
        var dueno = await DuenoAsync(c);
        await Leer<EstadoEnviosEleventaDto>(await PorRevisarAsync(c, pendiente.Id, dueno));
        var envios = servicio.Fabrica.Services.GetRequiredService<EnvioVentasEleventa>();

        using var vigilancia = envios.EnCurso.Vigilar();
        var aMano = await Leer<EstadoEnviosEleventaDto>(await AManoAsync(c, pendiente.Id, dueno));

        Assert.Equal((0, 0), (aMano.Pendientes, aMano.PorRevisar));
        Assert.Equal([pendiente.Id], vigilancia.Mandados());
        await using var db = servicio.Base();
        var envio = db.EnviosAEleventa.Single(x => x.Id == pendiente.Id);
        Assert.Equal(EstadoEnvioEleventa.AMano, envio.Estado);
        Assert.StartsWith("Se anotó a mano en eleventa. Se dejó para revisar a mano.", envio.Error);
    }

    [Fact]
    public async Task Solo_quien_tiene_configuracion_de_la_tienda_anota_a_mano_y_queda_en_la_bitacora()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync(Ajustes("127.0.0.1", 1, @"C:\eleventa\PDVDATA.FDB", segundosAlCobrar: 20));
        var c = await AbrirAsync(servicio);
        var ticket = await CobrarAsync(c);
        var pendiente = (await EnviosAsync(c)).PorAtender.Single();
        var desde = DateTime.UtcNow.AddSeconds(-1);

        // El cajero y el encargado no: queda como intento sin permiso y la venta sigue pendiente. El dueño sí.
        var delCajero = await AManoAsync(c, pendiente.Id, c.Sesion);
        var delEncargado = await AManoAsync(c, pendiente.Id, await EncargadoAsync(c));
        var sigue = (await EnviosAsync(c)).PorAtender.Single();
        var delDueno = await Leer<EstadoEnviosEleventaDto>(await AManoAsync(c, pendiente.Id, await DuenoAsync(c), "La capturé en eleventa"));

        Assert.Equal((HttpStatusCode.Forbidden, HttpStatusCode.Forbidden), (delCajero.StatusCode, delEncargado.StatusCode));
        Assert.Equal("no-permitido", (await delCajero.Content.ReadFromJsonAsync<ErrorDto>())!.Codigo);
        Assert.Equal((pendiente.Id, EstadoEnvioEleventa.Pendiente), (sigue.Id, sigue.Estado));
        Assert.Empty(delDueno.PorAtender);
        await using var db = servicio.Base();
        var bitacora = await db.Bitacora.AsNoTracking().Where(b => b.Accion == AccionControlada.ConfigurarTienda && b.FechaUtc >= desde)
            .OrderBy(b => b.FechaUtc).ToListAsync();
        Assert.Equal([ResultadoBitacora.Negado, ResultadoBitacora.Negado, ResultadoBitacora.Hecho], bitacora.Select(b => b.Resultado));
        Assert.Equal(($"Anotó a mano en eleventa: {pendiente.Descripcion}. La capturé en eleventa", ticket.VentaId, (long?)pendiente.TotalCentavos),
            (bitacora[2].Detalle, bitacora[2].VentaId, bitacora[2].MontoCentavos));
        Assert.Equal(EstadoEnvioEleventa.AMano, (await db.EnviosAEleventa.SingleAsync(x => x.Id == pendiente.Id)).Estado);
    }

    [Fact]
    public async Task Solo_quien_tiene_configuracion_de_la_tienda_deja_por_revisar_y_queda_en_la_bitacora()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync(Ajustes("127.0.0.1", 1, @"C:\eleventa\PDVDATA.FDB", segundosAlCobrar: 20));
        var c = await AbrirAsync(servicio);
        var ticket = await CobrarSinIntentarAsync(servicio, c);
        var pendiente = (await EnviosAsync(c)).PorAtender.Single();
        var desde = DateTime.UtcNow.AddSeconds(-1);

        // El cajero y el encargado no: queda como intento sin permiso y la venta sigue pendiente. El dueño sí.
        var delCajero = await PorRevisarAsync(c, pendiente.Id, c.Sesion);
        var delEncargado = await PorRevisarAsync(c, pendiente.Id, await EncargadoAsync(c));
        var sigue = (await EnviosAsync(c)).PorAtender.Single();
        var delDueno = await Leer<EstadoEnviosEleventaDto>(await PorRevisarAsync(c, pendiente.Id, await DuenoAsync(c), "Eleventa no tiene el producto"));

        Assert.Equal((HttpStatusCode.Forbidden, HttpStatusCode.Forbidden), (delCajero.StatusCode, delEncargado.StatusCode));
        Assert.Equal("no-permitido", (await delCajero.Content.ReadFromJsonAsync<ErrorDto>())!.Codigo);
        Assert.Equal((pendiente.Id, EstadoEnvioEleventa.Pendiente), (sigue.Id, sigue.Estado));
        Assert.Equal((0, 1), (delDueno.Pendientes, delDueno.PorRevisar));
        await using var db = servicio.Base();
        var bitacora = await db.Bitacora.AsNoTracking().Where(b => b.Accion == AccionControlada.ConfigurarTienda && b.FechaUtc >= desde)
            .OrderBy(b => b.FechaUtc).ToListAsync();
        Assert.Equal([ResultadoBitacora.Negado, ResultadoBitacora.Negado, ResultadoBitacora.Hecho], bitacora.Select(b => b.Resultado));
        Assert.Equal(($"Dejó por revisar lo que no pasa solo a eleventa: {pendiente.Descripcion}. Eleventa no tiene el producto", ticket.VentaId,
            (long?)pendiente.TotalCentavos), (bitacora[2].Detalle, bitacora[2].VentaId, bitacora[2].MontoCentavos));
    }

    [FactConFirebird]
    public async Task Si_otra_escritura_tiene_los_mismos_renglones_no_se_da_por_rechazada_y_se_manda_despues()
    {
        await using var e = await EleventaAsync();
        await using var servicio = await ServicioDePrueba.CrearAsync(Ajustes(e.Servidor));
        var c = await AbrirAsync(servicio);
        await MapearAsync(servicio, c.Producto.VarianteId);
        var envios = servicio.Fabrica.Services.GetRequiredService<EnvioVentasEleventa>();
        // Otra escritura tiene la existencia de la pluma: como un intento anterior que se cortó por tiempo y sigue abierto.
        await using var otra = new FirebirdSql.Data.FirebirdClient.FbConnection(e.Servidor.Cadena());
        await otra.OpenAsync();
        await using var abierta = await otra.BeginTransactionAsync(new FirebirdSql.Data.FirebirdClient.FbTransactionOptions
        {
            TransactionBehavior = FirebirdSql.Data.FirebirdClient.FbTransactionBehavior.Write | FirebirdSql.Data.FirebirdClient.FbTransactionBehavior.Concurrency
                | FirebirdSql.Data.FirebirdClient.FbTransactionBehavior.NoWait,
        });
        await using (var tomar = new FirebirdSql.Data.FirebirdClient.FbCommand("UPDATE INVENTARIO_BALANCES SET CANTIDAD_ACTUAL = CANTIDAD_ACTUAL WHERE PRODUCTO_ID = 10",
            otra, abierta))
            await tomar.ExecuteNonQueryAsync();
        using var vigilancia = envios.EnCurso.Vigilar();

        var ticket = await CobrarAsync(c);
        var estado = await EsperarAsync(c, x => x.PorAtender.Any(p => p.Intentos >= 1 && p.Error is not null));

        // No se sabe si entró: no se da por rechazada (la lectura no la descuenta como si no estuviera) y espera en la bandeja.
        Assert.Null(ticket.FolioEleventa);
        Assert.Empty(vigilancia.Rechazados());
        Assert.Equal(EstadoEnvioEleventa.Pendiente, estado.PorAtender.Single().Estado);
        // Ya sin la otra escritura, entra.
        await abierta.RollbackAsync();
        Assert.Equal(HttpStatusCode.Accepted, (await c.Http.PostAsync("api/eleventa/enviar", null)).StatusCode);
        Assert.Equal(0, (await EsperarAsync(c, x => x.Pendientes == 0)).Pendientes);
    }

    /// <summary>Un «eleventa» que acepta la conexión y ya no contesta, como la red que se cae a media llamada.</summary>
    private sealed class EleventaCallado : IDisposable
    {
        private readonly TcpListener _oyente = new(IPAddress.Loopback, 0);
        private readonly List<TcpClient> _aceptados = [];
        private readonly Lock _candado = new();

        public EleventaCallado()
        {
            _oyente.Start();
            Puerto = ((IPEndPoint)_oyente.LocalEndpoint).Port;
            _ = AceptarAsync();
        }

        public int Puerto { get; }

        private async Task AceptarAsync()
        {
            while (true)
            {
                try
                {
                    var conexion = await _oyente.AcceptTcpClientAsync();
                    lock (_candado)
                        _aceptados.Add(conexion);
                }
                catch (Exception ex) when (ex is SocketException or ObjectDisposedException or InvalidOperationException)
                {
                    return;
                }
            }
        }

        public void Dispose()
        {
            _oyente.Stop();
            lock (_candado)
                foreach (var conexion in _aceptados)
                    conexion.Dispose();
        }
    }

    [Fact]
    public async Task Si_eleventa_se_queda_callado_a_media_llamada_la_bandeja_no_se_detiene()
    {
        // Firebird por sí solo esperaría sin fin a que conteste; la bandeja espera lo más dos segundos y lo toma como sin red.
        using var callado = new EleventaCallado();
        await using var servicio = await ServicioDePrueba.CrearAsync(
            [.. Ajustes("127.0.0.1", callado.Puerto, @"C:\eleventa\PDVDATA.FDB", segundosAlCobrar: 1), ("Eleventa:SegundosMaximos", "2")]);
        var c = await AbrirAsync(servicio);

        var ticket = await CobrarAsync(c);
        var primero = await EsperarAsync(c, x => x.PorAtender.Any(e => e.Intentos >= 1 && e.Error is not null));
        Assert.Equal(HttpStatusCode.Accepted, (await c.Http.PostAsync("api/eleventa/enviar", null)).StatusCode);
        var segundo = await PilotoDePrueba.EsperarElIntentoCompletoAsync(servicio, () => EnviosAsync(c), x => Cuadra(x) && x.PorAtender.Any(e => e.Intentos >= 2));

        Assert.Null(ticket.FolioEleventa);
        Assert.Equal("El eleventa de 127.0.0.1 no terminó de contestar a tiempo: se vuelve a intentar.", primero.PorAtender.Single().Error);
        Assert.Equal((EstadoEnvioEleventa.Pendiente, 2), segundo.PorAtender.Select(e => (e.Estado, e.Intentos)).Single());
    }

    [Fact]
    public async Task Si_la_bandeja_no_suelta_el_candado_la_lectura_no_espera_sin_fin()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync(
            [.. Ajustes("127.0.0.1", 1, @"C:\eleventa\PDVDATA.FDB"), ("Eleventa:Activo", "true"), ("Eleventa:Minutos", "600"), ("Eleventa:SegundosMaximos", "1")]);
        var http = servicio.Fabrica.CreateClient();
        var envios = servicio.Fabrica.Services.GetRequiredService<EnvioVentasEleventa>();

        // La bandeja se quedó con el candado (una llamada colgada): la lectura espera un rato y la deja para la siguiente vuelta.
        using var candado = await envios.CandadoAsync(CancellationToken.None);
        Assert.Equal(HttpStatusCode.Accepted, (await http.PostAsync("api/eleventa/leer", null)).StatusCode);
        var estado = await PilotoDePrueba.EsperarAsync(async () => (await http.GetFromJsonAsync<EstadoEleventaDto>("api/eleventa"))!,
            x => x.Error == LecturaEleventa.BandejaOcupada);

        Assert.Equal((false, LecturaEleventa.BandejaOcupada), (estado.Bien, estado.Error));
    }

    /// <summary>
    /// Espera a que la bandeja llegue a algo, hasta un minuto. El estado se lee en dos consultas (lo que está por atender y
    /// cuántos hay de cada uno): solo vale uno en que las dos dicen lo mismo, no uno leído a la mitad de un envío.
    /// </summary>
    private static async Task<EstadoEnviosEleventaDto> EsperarAsync(Caja c, Func<EstadoEnviosEleventaDto, bool> listo)
    {
        var limite = DateTime.UtcNow.AddMinutes(1);
        while (true)
        {
            var estado = await EnviosAsync(c);
            if (listo(estado) && Cuadra(estado) || DateTime.UtcNow > limite)
                return estado;
            await Task.Delay(100);
        }
    }

    private static bool Cuadra(EstadoEnviosEleventaDto e) =>
        e.PorAtender.Count(x => x.Estado == EstadoEnvioEleventa.Pendiente) == e.Pendientes
        && e.PorAtender.Count(x => x.Estado == EstadoEnvioEleventa.PorRevisar) == e.PorRevisar;
}
