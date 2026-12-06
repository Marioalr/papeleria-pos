using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Eleventa;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Avisos;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Ventas;
using PapeleriaPos.Pruebas.Eleventa;
using PapeleriaPos.Servicio;
using static PapeleriaPos.Pruebas.Servicio.PilotoDePrueba;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// Lo que la lectura de cada pocos minutos dice en el «!» de las cajas, con meses de convivencia (auditoría 2): la hora de la PC de eleventa
/// (A11-57), la caja del puente eliminada allá y eleventa restaurado con el puente solo leyendo (A11-58), lo que quedó negativo allá (A11-01) y lo
/// contado en eleventa con algo de aquí sin llegar (A11-55); y lo devuelto en eleventa de un ticket del POS de más días que la vuelta (A11-04). Los
/// datos son inventados.
/// </summary>
public sealed class LecturaQueAvisaTests
{
    private static readonly DateTime Antes = new(2026, 10, 3, 18, 0, 0, DateTimeKind.Utc);

    /// <summary>Lo que dice el «!» de la caja: los textos de los avisos de la lectura de eleventa.</summary>
    private static async Task<List<string>> SignoAsync(Caja c) =>
        [.. (await c.Http.GetFromJsonAsync<List<AvisoDto>>($"api/sucursales/{c.Datos.SucursalId}/avisos?cajaId={c.Datos.Id}"))!
            .Where(a => a.Clave.StartsWith(LecturaEleventa.ClaveDeLaLectura, StringComparison.Ordinal)).Select(a => a.Texto)];

    private static async Task<PuenteEleventaDto> PantallaAsync(Caja c) => (await c.Http.GetFromJsonAsync<PuenteEleventaDto>("api/eleventa/pantalla"))!;

    [Fact]
    public void La_hora_de_eleventa_se_compara_con_la_de_mientras_se_leia()
    {
        var despues = Antes.AddSeconds(20);
        var local = HoraMexico.ALocal(Antes);
        // Dentro de la lectura, o a menos de los minutos que se aceptan: nada.
        Assert.Null(LecturaEleventa.HoraDistinta(local.AddSeconds(10), Antes, despues, 2));
        Assert.Null(LecturaEleventa.HoraDistinta(local.AddMinutes(-2), Antes, despues, 2));
        // Sin la hora, o con la comparación apagada: nada.
        Assert.Null(LecturaEleventa.HoraDistinta(null, Antes, despues, 2));
        Assert.Null(LecturaEleventa.HoraDistinta(local.AddHours(1), Antes, despues, 0));

        Assert.StartsWith($"{LecturaEleventa.InicioHoraDistinta}5 minutos atrasada", LecturaEleventa.HoraDistinta(local.AddMinutes(-5), Antes, despues, 2));
        Assert.StartsWith($"{LecturaEleventa.InicioHoraDistinta}60 minutos adelantada", LecturaEleventa.HoraDistinta(local.AddHours(1).AddSeconds(20), Antes, despues, 2));
        Assert.StartsWith($"{LecturaEleventa.InicioHoraDistinta}6 horas adelantada", LecturaEleventa.HoraDistinta(local.AddHours(6), Antes, despues, 2));
    }

    [Fact]
    public void Lo_negativo_se_nombra_y_lo_eliminado_no()
    {
        var datos = new DatosEleventa
        {
            Productos =
            [
                new FilaProducto(1, "A", "Lápiz", 'U', 1, 1, 2, 0, null, false), new FilaProducto(2, "B", "Goma", 'U', 1, 1, 2, 0, null, false),
                new FilaProducto(3, "C", "Borrado", 'U', 1, 1, 2, 0, null, true),
            ],
            Existencias = [new FilaExistencia(1, 4), new FilaExistencia(2, -2.5), new FilaExistencia(3, -9)],
        };

        Assert.Equal($"{LecturaEleventa.InicioNegativos}1 producto: Goma (-2.5). Las ventas de aquí restan aunque allá no haya: revisa su existencia con un conteo.",
            LecturaEleventa.Negativos(datos));
        Assert.Null(LecturaEleventa.Negativos(new DatosEleventa { Productos = datos.Productos, Existencias = [new FilaExistencia(1, 0)] }));
    }

    /// <summary>
    /// La PC de eleventa con otra hora: lo que el puente escribe allá lleva la de aquí. El Firebird de las pruebas tiene la suya (UTC): se mide
    /// primero, y el «!» lo dice solo si de verdad pasa de dos minutos.
    /// </summary>
    [FactConFirebird]
    public async Task La_hora_distinta_de_la_pc_de_eleventa_sale_en_el_signo()
    {
        var (e, _) = await EleventaAsync();
        await using var eleventa = e;
        var diferencia = (DateTime)(await e.ValorAsync("SELECT CURRENT_TIMESTAMP FROM RDB$DATABASE"))! - HoraMexico.ALocal(DateTime.UtcNow);
        await using var servicio = await ServicioDePrueba.CrearAsync([.. Ajustes(e.Servidor, leer: true), ("Eleventa:MinutosDeHoraDistinta", "2")]);
        var c = await AbrirAsync(servicio, await MapearAsync(servicio));
        await EsperarPrimeraLecturaAsync(c);

        var avisos = (await SignoAsync(c)).Where(a => a.StartsWith(LecturaEleventa.InicioHoraDistinta, StringComparison.Ordinal)).ToList();
        if (diferencia.Duration() > TimeSpan.FromMinutes(3))
            Assert.Contains(diferencia > TimeSpan.Zero ? "adelantada" : "atrasada", Assert.Single(avisos));
        else if (diferencia.Duration() < TimeSpan.FromMinutes(1))
            Assert.Empty(avisos);
    }

    [FactConFirebird]
    public async Task La_caja_del_puente_eliminada_en_eleventa_sale_en_el_signo_y_se_quita_al_activarla()
    {
        var (e, _) = await EleventaAsync();
        await using var eleventa = e;
        await using var servicio = await ServicioDePrueba.CrearAsync(Ajustes(e.Servidor, leer: true));
        var c = await AbrirAsync(servicio, await MapearAsync(servicio));
        await EsperarPrimeraLecturaAsync(c);
        Assert.Empty(await SignoAsync(c));

        await e.EjecutarAsync("UPDATE CAJAS SET ELIMINADA_EN = @cuando WHERE ID = @caja", ("cuando", HoraLocal(5)), ("caja", CajaEleventa));
        await LeerAsync(c);
        Assert.Equal([LecturaEleventa.CajaEliminada(CajaEleventa)], await SignoAsync(c));

        await e.EjecutarAsync("UPDATE CAJAS SET ELIMINADA_EN = NULL WHERE ID = @caja", ("caja", CajaEleventa));
        await LeerAsync(c);
        Assert.Empty(await SignoAsync(c));
    }

    [FactConFirebird]
    public async Task Lo_que_el_puente_dejo_negativo_en_eleventa_sale_en_el_signo()
    {
        var (e, _) = await EleventaAsync();
        await using var eleventa = e;
        await e.EjecutarAsync("UPDATE INVENTARIO_BALANCES SET CANTIDAD_ACTUAL = 1 WHERE PRODUCTO_ID = 10");
        await using var servicio = await ServicioDePrueba.CrearAsync(Ajustes(e.Servidor, leer: true));
        var c = await AbrirAsync(servicio, await MapearAsync(servicio));
        await EsperarPrimeraLecturaAsync(c);
        Assert.Empty(await SignoAsync(c));

        await CobrarAsync(c, plumas: 3);
        await MandarAsync(c);
        await LeerAsync(c);

        Assert.StartsWith($"{LecturaEleventa.InicioNegativos}1 producto: Pluma punto fino (-2)", Assert.Single(await SignoAsync(c)));
    }

    /// <summary>
    /// Un ajuste hecho en eleventa (Inventario › Ajustes) de la pluma mientras una venta de aquí espera en la bandeja: al llegar, esa venta se
    /// resta otra vez. Antes nada lo decía; ahora el «!» lo dice. Un ajuste de otro producto, o de antes de la venta, no.
    /// </summary>
    [FactConFirebird]
    public async Task Un_ajuste_en_eleventa_con_una_venta_de_aqui_sin_llegar_sale_en_el_signo()
    {
        var (e, _) = await EleventaAsync(abierta: false);
        await using var eleventa = e;
        await e.ProductoAsync(11, "CUAD-PRO", "Cuaderno profesional", depto: 5, costo: 18.5, precio: 30, existencia: 12);
        await using var servicio = await ServicioDePrueba.CrearAsync(Ajustes(e.Servidor, leer: true));
        var c = await AbrirAsync(servicio, await MapearAsync(servicio));
        await EsperarPrimeraLecturaAsync(c);
        await Ajustar(11, HoraLocal(0));
        await Ajustar(10, HoraLocal(30));
        // Sin turno de la caja en eleventa: la venta espera en la bandeja.
        await CobrarAsync(c, plumas: 2);
        Assert.Equal(1, (await EnviosAsync(c)).Pendientes);
        await LeerAsync(c);
        Assert.Empty(await SignoAsync(c));

        await Ajustar(10, HoraLocal(0).AddSeconds(30));
        await LeerAsync(c);

        Assert.StartsWith($"{SincronizacionEleventa.InicioContadoConAlgoSinLlegar}Pluma punto fino mientras", Assert.Single(await SignoAsync(c)));

        Task Ajustar(int producto, DateTime cuando) => e.EjecutarAsync("""
            INSERT INTO INVENTARIO_AJUSTES (ID, FOLIO, CUANDO_FUE, PRODUCTO_ID, CANTIDAD, COSTO_UNITARIO, DESCRIPCION, MOTIVO, CAJA_ID, USUARIO_ID, ALMACEN_ID)
            VALUES (GEN_ID(GEN_INVENTARIO_AJUSTES_ID, 1), 0, @cuando, @producto, -1, 4, 'Ajuste', 'Conteo', 1, 1, 1)
            """, ("cuando", cuando), ("producto", producto));
    }

    /// <summary>
    /// Con el puente solo leyendo, eleventa restaurado a un respaldo que ya no tiene lo que el puente le escribió en estos días: antes, la existencia
    /// de aquí regresaba con la de allá sin que nada lo dijera. Ahora se dice; la lectura se aplica igual y no se detiene nada.
    /// </summary>
    [FactConFirebird]
    public async Task Con_el_puente_solo_leyendo_eleventa_restaurado_se_avisa_y_la_lectura_sigue()
    {
        var (e, _) = await EleventaAsync();
        await using var eleventa = e;
        var ajustes = Ajustes(e.Servidor, leer: true).Select(a => a.Item1 == "Eleventa:Escribir" ? (a.Item1, "false") : a).ToArray();
        await using var servicio = await ServicioDePrueba.CrearAsync(ajustes);
        var c = await AbrirAsync(servicio, await MapearAsync(servicio));
        await EsperarPrimeraLecturaAsync(c);
        var ticket = await CobrarAsync(c);
        // Lo que el puente le mandó hace un rato, cuando todavía escribía: un ticket que este eleventa ya no tiene.
        await using (var db = servicio.Base())
        {
            var ahora = DateTime.UtcNow;
            db.EnviosAEleventa.Add(new EnvioAEleventa
            {
                Tipo = TipoEnvioEleventa.Venta, VentaId = ticket.VentaId, Estado = EstadoEnvioEleventa.Enviada, CreadoUtc = ahora.AddHours(-3),
                EnviadaUtc = ahora.AddHours(-3), TicketEleventa = 900, FolioEleventa = 900,
            });
            await db.SaveChangesAsync();
        }

        await LeerAsync(c);

        var aviso = Assert.Single(await SignoAsync(c));
        Assert.EndsWith(LecturaEleventa.FinRestauradaSoloLeyendo, aviso);
        Assert.StartsWith("Eleventa ya no tiene lo que le mandó la caja 2", aviso);
        Assert.Null((await PantallaAsync(c)).Detenido);
        await using (var db = servicio.Base())
            Assert.False(await db.Set<DetencionDelPuente>().AnyAsync());
    }

    /// <summary>
    /// Lo devuelto hoy en eleventa de un ticket del POS de hace más días que la vuelta (31): antes no llegaba nunca. Ahora la lectura trae también
    /// lo devuelto en esos días a los tickets de su caja de eleventa, y llega como cualquier otra devolución.
    /// </summary>
    [FactConFirebird]
    public async Task Lo_devuelto_en_eleventa_de_un_ticket_viejo_del_pos_tambien_llega()
    {
        var (e, turno) = await EleventaAsync();
        await using var eleventa = e;
        await using var servicio = await ServicioDePrueba.CrearAsync(Ajustes(e.Servidor, leer: true));
        var c = await AbrirAsync(servicio, await MapearAsync(servicio));
        await EsperarPrimeraLecturaAsync(c);
        var ticket = await CobrarAsync(c, plumas: 2);
        await MandarAsync(c);
        int ticketEleventa;
        await using (var db = servicio.Base())
        {
            // Como si se hubiera mandado hace 40 días: fuera de la vuelta de los últimos días.
            var envio = await db.EnviosAEleventa.SingleAsync(x => x.VentaId == ticket.VentaId && x.Tipo == TipoEnvioEleventa.Venta);
            envio.EnviadaUtc = envio.EnviadaUtc!.Value.AddDays(-40);
            ticketEleventa = envio.TicketEleventa!.Value;
            await db.SaveChangesAsync();
        }

        await e.EjecutarAsync("""
            INSERT INTO DEVOLUCIONES (TURNO_ID, TICKET_ID, TIPO_DEVOLUCION, PAGADO_EN, DEVUELTO_EN, CAJERO, CAJA, TOTAL_DEVUELTO)
            VALUES (@turno, @ticket, 'P', @pagado, @devuelto, 'cajera2', 'Caja 2', 9)
            """, ("turno", turno), ("ticket", ticketEleventa), ("pagado", HoraLocal(5)), ("devuelto", HoraLocal(0)));
        await e.EjecutarAsync("""
            INSERT INTO DEVOLUCIONES_ARTICULOS (DEVOLUCION_ID, TICKET_ID, CODIGO_PRODUCTO, DESCRIPCION_PRODUCTO, CANTIDAD_DEVUELTA, DINERO_DEVUELTO, INVENTARIO_POST_DEVOLUCION)
            VALUES (@dev, @ticket, 'PLU-FINA', 'Pluma punto fino', 1, 9, 0)
            """, ("dev", Convert.ToInt32(await e.ValorAsync("SELECT MAX(ID) FROM DEVOLUCIONES"))), ("ticket", ticketEleventa));
        await LeerAsync(c);

        await using (var db = servicio.Base())
        {
            var venta = await db.Ventas.Include(v => v.Lineas).SingleAsync(v => v.Id == ticket.VentaId);
            Assert.Equal(1000L, venta.Lineas.Single().CantidadDevuelta.Milesimas);
        }
    }
}
