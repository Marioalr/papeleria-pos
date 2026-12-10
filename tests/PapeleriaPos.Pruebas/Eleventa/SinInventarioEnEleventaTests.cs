using System.Globalization;
using PapeleriaPos.Eleventa;

namespace PapeleriaPos.Pruebas.Eleventa;

/// <summary>
/// Un producto que en eleventa no usa inventario (<c>USA_INVENTARIO</c> en «f»; auditoría 2, A11-01, punto 1): el puente hace con
/// él lo que hace eleventa, sin existencia ni kardex. Vale lo que dice eleventa al escribir. Contra el Firebird de prueba; los datos
/// son inventados.
/// </summary>
public class SinInventarioEnEleventaTests
{
    private static readonly CajaEnEleventa Caja = new(CajaId: 4, CajeroId: 7, AbreTurno: false);
    private static readonly DateTime Apertura = new(2026, 3, 9, 8, 0, 0);
    private static readonly TurnoParaEleventa Turno = new(Apertura, DineroInicial: 500);

    private const int Cuaderno = 10, Tramite = 20, Impresiones = 30;

    /// <summary>
    /// La caja 2 de eleventa con su turno abierto; el cuaderno usa inventario (12), el trámite y la línea de impresiones como se pida.
    /// </summary>
    private static async Task<EleventaDePrueba> TiendaAsync(string? usaElTramite = "f", double? existenciaDelTramite = null, string? usaImpresiones = "t")
    {
        var e = await EleventaDePrueba.CrearAsync();
        await e.EjecutarAsync("INSERT INTO CAJAS (ID, NOMBRE, ULTIMA_IP) VALUES (4, 'Caja 2', '10.0.0.19')");
        await e.EjecutarAsync("INSERT INTO USUARIOS (ID, NOMBRE_COMPLETO, USUARIO) VALUES (7, 'Ana Ruiz', 'cajera2')");
        foreach (var (id, nombre) in new[] { (5, "Papelería"), (9, EnvioEleventa.DepartamentoComunes), (12, "Trámites"), (14, "Impresiones") })
            await e.EjecutarAsync("INSERT INTO DEPARTAMENTOS (ID, NOMBRE) VALUES (@id, @nombre)", ("id", id), ("nombre", nombre));
        await e.ProductoAsync(Cuaderno, "CUAD-PRO", "Cuaderno profesional", depto: 5, costo: 18.3017, precio: 30, existencia: 12);
        await e.ProductoAsync(Tramite, "TRAM-A", "Trámite de prueba", depto: 12, costo: 1.5, precio: 10, existencia: existenciaDelTramite,
            usaInventario: usaElTramite);
        await e.ProductoAsync(Impresiones, "IMP", "Impresiones", depto: 14, costo: 0.4, precio: 2, existencia: null, tipoVenta: 'D',
            usaInventario: usaImpresiones);
        await e.AbrirCajaAsync(4, 7, Apertura, fondo: 500);
        return e;
    }

    private static VentaParaEleventa Venta(DateTime cobrada, params ArticuloParaEleventa[] articulos) =>
        new(cobrada.AddMinutes(-1), cobrada, PagoCon: 100, Turno, articulos);

    private static DevolucionParaEleventa Devolucion(int ticket, bool cancelacion, DateTime cuando, params ArticuloDevuelto[] articulos) =>
        new(ticket, cancelacion, cuando, Turno, articulos);

    private static double Doble(object? valor) => Convert.ToDouble(valor, CultureInfo.InvariantCulture);

    private static async Task<double?> ExistenciaAsync(EleventaDePrueba e, int producto) =>
        await e.ValorAsync("SELECT CANTIDAD_ACTUAL FROM INVENTARIO_BALANCES WHERE PRODUCTO_ID = @p", ("p", producto)) is { } cantidad ? Doble(cantidad) : null;

    private static async Task<List<Dictionary<string, object?>>> KardexAsync(EleventaDePrueba e, int producto) =>
        await e.FilasAsync("SELECT * FROM INVENTARIO_HISTORIAL WHERE PRODUCTO_ID = @p ORDER BY ID", ("p", producto));

    private static async Task<List<string>> DescripcionesAsync(EleventaDePrueba e, int producto) =>
        (await KardexAsync(e, producto)).Select(h => (string)h["DESCRIPCION"]!).ToList();

    /// <summary>Cada renglón con todas sus columnas, tal cual (los FLOAT con todas sus cifras): para comparar dos bases columna por columna.</summary>
    private static async Task<List<string>> RenglonesAsync(EleventaDePrueba e, string consulta) =>
        (await e.FilasAsync(consulta)).Select(fila => string.Join(" | ", fila.Select(c => $"{c.Key}={Texto(c.Value)}"))).ToList();

    private static string Texto(object? valor) => valor switch
    {
        null => "∅",
        double d => d.ToString("R", CultureInfo.InvariantCulture),
        float f => f.ToString("R", CultureInfo.InvariantCulture),
        DateTime d => d.ToString("yyyy-MM-dd HH:mm:ss.fffffff", CultureInfo.InvariantCulture),
        IFormattable x => x.ToString(null, CultureInfo.InvariantCulture),
        var x => x.ToString() ?? "",
    };

    [FactConFirebird]
    public async Task Vender_uno_que_no_usa_inventario_no_le_crea_existencia_ni_kardex()
    {
        await using var e = await TiendaAsync();

        var r = await EnvioEleventa.MandarAsync(e.Conexion, Caja, Venta(Apertura.AddHours(1), new ArticuloParaEleventa(Tramite, "Trámite", 1, 10)));

        // Antes, una existencia de −1 que eleventa no lleva y un renglón «Venta #folio» en el kardex.
        Assert.Null(await ExistenciaAsync(e, Tramite));
        Assert.Empty(await KardexAsync(e, Tramite));
        // Lo demás de la venta, como siempre: el ticket y su renglón, con el código y el departamento de eleventa.
        var renglon = (await e.FilasAsync("SELECT * FROM VENTATICKETS_ARTICULOS WHERE TICKET_ID = @t", ("t", r.TicketId))).Single();
        Assert.Equal(("TRAM-A", 12, 1d), (((string)renglon["PRODUCTO_CODIGO"]!).Trim(), Convert.ToInt32(renglon["DEPARTAMENTO_ID"]), Doble(renglon["CANTIDAD"])));
    }

    [FactConFirebird]
    public async Task Con_la_existencia_que_ya_tenia_no_se_mueve()
    {
        // Se cambió a «no usa inventario» cuando ya estaba abajo de cero.
        await using var e = await TiendaAsync(existenciaDelTramite: -3);

        await EnvioEleventa.MandarAsync(e.Conexion, Caja, Venta(Apertura.AddHours(1), new ArticuloParaEleventa(Tramite, "Trámite", 2, 20)));

        Assert.Equal(-3, await ExistenciaAsync(e, Tramite));
        Assert.Empty(await KardexAsync(e, Tramite));
    }

    /// <summary>
    /// El mismo ticket en dos bases iguales, salvo el trámite: en una usa inventario (así escribe hoy el puente todo) y en la otra no.
    /// Del cuaderno, que sí usa, el kardex y la existencia salen idénticos, columna por columna; también el ticket, sus renglones, el
    /// turno, el día y lo de cada departamento. Lo único distinto es lo del trámite en el inventario.
    /// </summary>
    [FactConFirebird]
    public async Task En_un_ticket_con_uno_que_si_y_uno_que_no_solo_cambia_el_inventario_del_que_no()
    {
        await using var conInventario = await TiendaAsync(usaElTramite: "t", existenciaDelTramite: 5);
        await using var sinInventario = await TiendaAsync(usaElTramite: "f", existenciaDelTramite: 5);
        var venta = Venta(Apertura.AddHours(1), new ArticuloParaEleventa(Cuaderno, "Cuaderno", 2, 60), new ArticuloParaEleventa(Tramite, "Trámite", 1, 10));

        var conIt = await EnvioEleventa.MandarAsync(conInventario.Conexion, Caja, venta);
        var sinIt = await EnvioEleventa.MandarAsync(sinInventario.Conexion, Caja, venta);

        // El cuaderno: lo que escribe hoy el puente (sale 2 de 12, «Venta #folio», con el costo de eleventa), igual en las dos.
        var kardex = (await KardexAsync(sinInventario, Cuaderno)).Single();
        Assert.Equal((12d, 2d, $"Venta #{sinIt.Folio}", sinIt.TicketId, 4, 7), (Doble(kardex["CANTIDAD_ANTERIOR"]), Doble(kardex["CANTIDAD"]),
            (string)kardex["DESCRIPCION"]!, Convert.ToInt32(kardex["VENTA_ID"]), Convert.ToInt32(kardex["CAJA_ID"]), Convert.ToInt32(kardex["USUARIO_ID"])));
        Assert.Equal(10, await ExistenciaAsync(sinInventario, Cuaderno));
        Assert.Equal((conIt.TicketId, conIt.Folio), (sinIt.TicketId, sinIt.Folio));
        foreach (var consulta in new[]
        {
            $"SELECT * FROM INVENTARIO_HISTORIAL WHERE PRODUCTO_ID = {Cuaderno}", $"SELECT * FROM INVENTARIO_BALANCES WHERE PRODUCTO_ID = {Cuaderno}",
            "SELECT * FROM VENTATICKETS ORDER BY ID", "SELECT * FROM VENTATICKETS_ARTICULOS ORDER BY ID", "SELECT * FROM TURNOS ORDER BY ID",
            "SELECT * FROM CORTE_OPERACIONES ORDER BY ID", "SELECT * FROM CORTE_VENTAS_POR_DEPTO ORDER BY ID",
            "SELECT * FROM CORTE_VENTAS_DEPTO_OPERACIONES ORDER BY ID", "SELECT * FROM CAJAS ORDER BY ID",
        })
            Assert.Equal(await RenglonesAsync(conInventario, consulta), await RenglonesAsync(sinInventario, consulta));

        // El trámite: con inventario sale como siempre; sin inventario, nada.
        Assert.Equal(4, await ExistenciaAsync(conInventario, Tramite));
        Assert.Equal([$"Venta #{conIt.Folio}"], await DescripcionesAsync(conInventario, Tramite));
        Assert.Equal(5, await ExistenciaAsync(sinInventario, Tramite));
        Assert.Empty(await KardexAsync(sinInventario, Tramite));
    }

    /// <summary>
    /// La línea de impresiones va por su código («IMP»: <c>ArmarAsync</c> busca el producto de eleventa al escribir). Si eleventa no la
    /// lleva en inventario, tampoco se mueve.
    /// </summary>
    [FactConFirebird]
    public async Task Lo_que_va_por_su_codigo_sin_inventario_tampoco_mueve_existencia_ni_kardex()
    {
        await using var e = await TiendaAsync(usaImpresiones: "f");

        var r = await EnvioEleventa.MandarAsync(e.Conexion, Caja, Venta(Apertura.AddHours(1),
            new ArticuloParaEleventa(null, "Impresión #1234", 3, 6, Codigo: "IMP", NombrePropio: true)));

        Assert.Null(await ExistenciaAsync(e, Impresiones));
        Assert.Empty(await KardexAsync(e, Impresiones));
        var renglon = (await e.FilasAsync("SELECT * FROM VENTATICKETS_ARTICULOS WHERE TICKET_ID = @t", ("t", r.TicketId))).Single();
        Assert.Equal(("IMP", "Impresión #1234", 14), (((string)renglon["PRODUCTO_CODIGO"]!).Trim(), (string)renglon["PRODUCTO_NOMBRE"]!,
            Convert.ToInt32(renglon["DEPARTAMENTO_ID"])));
    }

    [FactConFirebird]
    public async Task La_devolucion_y_la_cancelacion_de_uno_que_no_usa_inventario_no_le_regresan_nada()
    {
        await using var e = await TiendaAsync();
        var venta = await EnvioEleventa.MandarAsync(e.Conexion, Caja, Venta(Apertura.AddHours(1),
            new ArticuloParaEleventa(Cuaderno, "Cuaderno", 2, 60), new ArticuloParaEleventa(Tramite, "Trámite", 2, 20)));

        await EnvioEleventa.DevolverAsync(e.Conexion, Caja, Devolucion(venta.TicketId, false, Apertura.AddHours(2),
            new ArticuloDevuelto(Cuaderno, "Cuaderno", 1, 30), new ArticuloDevuelto(Tramite, "Trámite", 1, 10)));
        await EnvioEleventa.DevolverAsync(e.Conexion, Caja, Devolucion(venta.TicketId, true, Apertura.AddHours(3)));

        // El trámite: nada en el inventario, ni al venderlo, ni al devolverlo, ni al cancelar lo que quedaba.
        Assert.Null(await ExistenciaAsync(e, Tramite));
        Assert.Empty(await KardexAsync(e, Tramite));
        // El cuaderno, como siempre: salen 2, regresa 1 con la devolución y el otro con la cancelación.
        Assert.Equal(12, await ExistenciaAsync(e, Cuaderno));
        Assert.Equal([$"Venta #{venta.Folio}", $"Devolución de venta #{venta.Folio}", $"Devolución de venta #{venta.Folio}"], await DescripcionesAsync(e, Cuaderno));
        Assert.Equal(2, Convert.ToInt32(await e.ValorAsync("SELECT COUNT(*) FROM DEVOLUCIONES")));
    }

    /// <summary>
    /// Vale lo que dice eleventa al escribir, también al devolver: el cuaderno se vendió cuando usaba inventario (salieron 2), después se
    /// cambió a «no usa» y entonces se devuelve uno. No regresa nada, aunque al venderlo sí salió: así lo haría eleventa en ese momento
    /// con un producto que no usa inventario.
    /// </summary>
    [FactConFirebird]
    public async Task Vendido_con_inventario_y_devuelto_ya_sin_inventario_no_regresa_nada()
    {
        await using var e = await TiendaAsync();
        var venta = await EnvioEleventa.MandarAsync(e.Conexion, Caja, Venta(Apertura.AddHours(1), new ArticuloParaEleventa(Cuaderno, "Cuaderno", 2, 60)));
        await e.EjecutarAsync("UPDATE PRODUCTOS SET USA_INVENTARIO = 'f' WHERE ID = @id", ("id", Cuaderno));

        await EnvioEleventa.DevolverAsync(e.Conexion, Caja, Devolucion(venta.TicketId, false, Apertura.AddHours(2), new ArticuloDevuelto(Cuaderno, "Cuaderno", 1, 30)));

        Assert.Equal(10, await ExistenciaAsync(e, Cuaderno));
        Assert.Equal([$"Venta #{venta.Folio}"], await DescripcionesAsync(e, Cuaderno));
        Assert.Equal(1, Convert.ToInt32(await e.ValorAsync("SELECT COUNT(*) FROM DEVOLUCIONES")));
    }

    /// <summary>
    /// Al revés: el trámite se vendió cuando no usaba inventario (no salió nada), después se cambió a «sí usa» y entonces se devuelve.
    /// Regresa una pieza que nunca salió: es lo que haría eleventa al devolverlo en ese momento.
    /// </summary>
    [FactConFirebird]
    public async Task Vendido_sin_inventario_y_devuelto_ya_con_inventario_regresa_una_pieza_que_nunca_salio()
    {
        await using var e = await TiendaAsync();
        var venta = await EnvioEleventa.MandarAsync(e.Conexion, Caja, Venta(Apertura.AddHours(1), new ArticuloParaEleventa(Tramite, "Trámite", 1, 10)));
        await e.EjecutarAsync("UPDATE PRODUCTOS SET USA_INVENTARIO = 't' WHERE ID = @id", ("id", Tramite));

        await EnvioEleventa.DevolverAsync(e.Conexion, Caja, Devolucion(venta.TicketId, false, Apertura.AddHours(2), new ArticuloDevuelto(Tramite, "Trámite", 1, 10)));

        Assert.Equal(1, await ExistenciaAsync(e, Tramite));
        var entrada = (await KardexAsync(e, Tramite)).Single();
        Assert.Equal(($"Devolución de venta #{venta.Folio}", 0d, -1d), ((string)entrada["DESCRIPCION"]!, Doble(entrada["CANTIDAD_ANTERIOR"]), Doble(entrada["CANTIDAD"])));
    }

    [FactConFirebird]
    public async Task El_conteo_de_uno_que_no_usa_inventario_queda_por_revisar_y_no_se_escribe_nada()
    {
        await using var e = await TiendaAsync(existenciaDelTramite: -3);

        var choque = await Assert.ThrowsAsync<ChoqueConEleventa>(() => EnvioEleventa.AjustarInventarioAsync(e.Conexion, Caja,
            new AjusteParaEleventa(Tramite, 3, Apertura.AddHours(1))));

        Assert.Equal("«Trámite de prueba» no lleva inventario en eleventa: su conteo no se manda.", choque.Message);
        Assert.Equal(0, Convert.ToInt32(await e.ValorAsync("SELECT COUNT(*) FROM INVENTARIO_AJUSTES")));
        Assert.Empty(await KardexAsync(e, Tramite));
        Assert.Equal(-3, await ExistenciaAsync(e, Tramite));
    }

    /// <summary>
    /// Solo «f» (sin espacios, mayúscula o minúscula) es «no usa». Cualquier otro valor, vacío incluido, resta como hoy: así un valor
    /// raro no deja de restar sin que nadie lo vea.
    /// </summary>
    [FactConFirebird]
    public async Task Solo_la_f_es_no_usa_y_cualquier_otro_valor_resta_como_hoy()
    {
        await using var e = await TiendaAsync();
        (int Id, string? Usa, bool Resta)[] productos = [(21, "f", false), (22, "F", false), (23, "t", true), (24, "T", true), (25, null, true), (26, " ", true), (27, "x", true)];
        foreach (var (id, usa, _) in productos)
            await e.ProductoAsync(id, $"PRUEBA-{id}", $"Prueba {id}", depto: 5, costo: 1, precio: 2, existencia: 5, usaInventario: usa);

        await EnvioEleventa.MandarAsync(e.Conexion, Caja, Venta(Apertura.AddHours(1),
            productos.Select(p => new ArticuloParaEleventa(p.Id, $"Prueba {p.Id}", 1, 2)).ToArray()));

        var quedaron = new List<(string?, double?, int)>();
        foreach (var (id, usa, _) in productos)
            quedaron.Add((usa, await ExistenciaAsync(e, id), (await KardexAsync(e, id)).Count));
        Assert.Equal(productos.Select(p => (p.Usa, (double?)(p.Resta ? 4 : 5), p.Resta ? 1 : 0)), quedaron);
    }

    /// <summary>
    /// <c>observar-eleventa</c> compara una devolución con lo que escribe la caja 2: si todo lo devuelto no usa inventario, no espera la
    /// entrada «Devolución de venta #folio» (eleventa tampoco la escribe), ni en la devolución ni en la cancelación.
    /// </summary>
    [FactConFirebird]
    public async Task Observar_eleventa_no_espera_entrada_al_inventario_si_lo_devuelto_no_usa_inventario()
    {
        await using var e = await TiendaAsync();
        var venta = await EnvioEleventa.MandarAsync(e.Conexion, Caja, Venta(Apertura.AddHours(1), new ArticuloParaEleventa(Tramite, "Trámite", 2, 20)));

        var antes = await FotoEleventa.TomarAsync(e.Conexion);
        await EnvioEleventa.DevolverAsync(e.Conexion, Caja, Devolucion(venta.TicketId, false, Apertura.AddHours(2), new ArticuloDevuelto(Tramite, "Trámite", 1, 10)));
        var devuelta = await FotoEleventa.TomarAsync(e.Conexion);
        await EnvioEleventa.DevolverAsync(e.Conexion, Caja, Devolucion(venta.TicketId, true, Apertura.AddHours(3)));
        var cancelada = await FotoEleventa.TomarAsync(e.Conexion);

        foreach (var revision in new[] { RevisionEnVivo.Revisar(antes, devuelta), RevisionEnVivo.Revisar(devuelta, cancelada) })
        {
            Assert.Contains("  ✓ sin entrada al inventario: lo devuelto no usa inventario en eleventa", revision);
            Assert.DoesNotContain(revision, l => l.StartsWith("  ✗", StringComparison.Ordinal));
        }
    }
}
