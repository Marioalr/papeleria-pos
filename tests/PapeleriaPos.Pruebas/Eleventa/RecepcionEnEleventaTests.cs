using FirebirdSql.Data.FirebirdClient;
using PapeleriaPos.Eleventa;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Ventas;

namespace PapeleriaPos.Pruebas.Eleventa;

/// <summary>
/// La recepción de mercancía que el puente le escribe a eleventa (docs/propuestas/recibir-mercancia-con-eleventa.md): campo por campo
/// como el F4 de eleventa (visto en la matriz el 2026-11-30 y deducido de la copia), un recibo por producto, el costo promedio, todo o
/// nada y sin repetirse. Los datos son inventados.
/// </summary>
public class RecepcionEnEleventaTests
{
    private static readonly CajaEnEleventa Caja = new(CajaId: 4, CajeroId: 7, Ip: "10.0.0.20");
    private static readonly TurnoParaEleventa Turno = new(new DateTime(2026, 3, 9, 8, 0, 0), DineroInicial: 500);
    private static readonly DateTime Marca = new(2026, 3, 9, 12, 0, 5);

    /// <summary>
    /// Lo que el esquema de prueba compartido no trae y una recepción toca: la configuración de eleventa (de ahí sale el método de costo). Los
    /// recibos y las columnas de precios anteriores y ganancia ya vienen en él (#275).
    /// </summary>
    private static Task CompletarEsquemaAsync(EleventaDePrueba e) =>
        e.EjecutarAsync("CREATE TABLE CONFIGURACION (ID TLLAVE NOT NULL, PARAMETRO TCADENALARGA, CAJA_ID TLLAVE, VALOR BLOB SUB_TYPE 0 SEGMENT SIZE 80, PRIMARY KEY (ID))");

    /// <summary>La opción del método de costo, como la guarda eleventa: texto en un BLOB binario, para toda la tienda (<c>CAJA_ID</c> −1).</summary>
    private static Task MetodoDeCostoAsync(EleventaDePrueba e, string? metodo) => metodo is null
        ? e.EjecutarAsync("DELETE FROM CONFIGURACION WHERE PARAMETRO = 'inventarios.metodo_costo'")
        : e.EjecutarAsync("UPDATE OR INSERT INTO CONFIGURACION (ID, PARAMETRO, CAJA_ID, VALOR) VALUES (31, 'inventarios.metodo_costo', -1, @v) MATCHING (ID)",
            ("v", System.Text.Encoding.Latin1.GetBytes(metodo)));

    private static async Task<EleventaDePrueba> TiendaAsync()
    {
        var e = await EleventaDePrueba.CrearAsync();
        await CompletarEsquemaAsync(e);
        await MetodoDeCostoAsync(e, EnvioEleventa.CostoPromedio);
        // Otra opción de la tienda, por caja, que no se confunde con la del costo.
        await e.EjecutarAsync("INSERT INTO CONFIGURACION (ID, PARAMETRO, CAJA_ID, VALOR) VALUES (2, 'porcentajeganancia.usa', 1, @v)", ("v", new byte[] { 0x30 }));
        await e.EjecutarAsync("INSERT INTO CAJAS (ID, NOMBRE, ULTIMA_IP) VALUES (4, 'Caja 2', '10.0.0.19')");
        await e.EjecutarAsync("INSERT INTO USUARIOS (ID, NOMBRE_COMPLETO, USUARIO) VALUES (7, 'Ana Ruiz', 'cajera2')");
        foreach (var (id, nombre) in new[] { (5, "Papelería"), (9, EnvioEleventa.DepartamentoComunes) })
            await e.EjecutarAsync("INSERT INTO DEPARTAMENTOS (ID, NOMBRE) VALUES (@id, @nombre)", ("id", id), ("nombre", nombre));
        // Un producto inventado sin existencia, con mayoreo y con sus anteriores de un cambio a mano.
        await e.ProductoAsync(10, "PRUEBA", "Producto de prueba", depto: 5, costo: 9, precio: 15, existencia: 0);
        await e.EjecutarAsync("UPDATE PRODUCTOS SET MAYOREO = 13, PMAYOREOFINAL = 13, PCOSTO_ANTERIOR = 6, PVENTA_ANTERIOR = 16, PMAYOREO_ANTERIOR = 11, "
            + "PORCENTAJE_GANANCIA = 30 WHERE ID = 10");
        await e.ProductoAsync(11, "CUAD-PRO", "Cuaderno profesional", depto: 5, costo: 12.5, precio: 20, existencia: 4);
        await e.ProductoAsync(12, "LIST-MT", "Listón por metro", depto: 5, costo: 2.5, precio: 6, existencia: 1.1, tipoVenta: 'D');
        await e.ProductoAsync(13, "LAP-HB", "Lápiz HB", depto: 5, costo: 0, precio: 4, existencia: 3);
        // Lo que ya traía la base: el contador de eleventa no empieza en cero.
        await e.EjecutarAsync("SET GENERATOR GEN_INVENTARIO_RECIBOS_ID TO 830");
        return e;
    }

    private static double Doble(object? valor) => Convert.ToDouble(valor);

    private static async Task<double> ExistenciaAsync(EleventaDePrueba e, int producto) =>
        Doble(await e.ValorAsync("SELECT CANTIDAD_ACTUAL FROM INVENTARIO_BALANCES WHERE PRODUCTO_ID = @p", ("p", producto)));

    private static async Task<(int Recibos, int Detalle, int Kardex)> CuantosAsync(EleventaDePrueba e) =>
        (Convert.ToInt32(await e.ValorAsync("SELECT COUNT(*) FROM INVENTARIO_RECIBOS")),
         Convert.ToInt32(await e.ValorAsync("SELECT COUNT(*) FROM INVENTARIO_RECIBOS_DETALLE")),
         Convert.ToInt32(await e.ValorAsync("SELECT COUNT(*) FROM INVENTARIO_HISTORIAL WHERE RECIBO_INVENTARIO_ID IS NOT NULL")));

    private static async Task<long> ContadorAsync(EleventaDePrueba e) =>
        Convert.ToInt64(await e.ValorAsync("SELECT GEN_ID(GEN_INVENTARIO_RECIBOS_ID, 0) FROM RDB$DATABASE"));

    private static async Task<Dictionary<string, object?>> ProductoAsync(EleventaDePrueba e, int id) =>
        (await e.FilasAsync("SELECT * FROM PRODUCTOS WHERE ID = @id", ("id", id))).Single();

    private static RecepcionParaEleventa Recepcion(RenglonParaRecibir primero, params RenglonParaRecibir[] otros) => new(Marca, [primero, .. otros]);

    [FactConFirebird]
    public async Task Una_recepcion_queda_campo_por_campo_como_el_F4_de_eleventa()
    {
        await using var e = await TiendaAsync();
        var historial = Convert.ToInt64(await e.ValorAsync("SELECT GEN_ID(GEN_INVENTARIO_HISTORIAL_ID, 0) FROM RDB$DATABASE"));

        // No había ninguno y llegan 3 a $5. La hora llega con milésimas y se guarda al segundo.
        var r = await EnvioEleventa.RecibirAsync(e.Conexion, Caja, new RecepcionParaEleventa(Marca.AddMilliseconds(430), [new(10, 3, 5)]));

        Assert.Equal(new RecepcionEnEleventa(YaEstaba: false, [new RenglonRecibidoEnEleventa(10, 831, Habia: 0, Quedo: 3, CostoDespues: 5)]), r,
            new RecepcionIgual());
        var recibo = (await e.FilasAsync("SELECT * FROM INVENTARIO_RECIBOS")).Single();
        Assert.Equal((831, 831, Marca, 4, 7, 1), (Convert.ToInt32(recibo["ID"]), Convert.ToInt32(recibo["FOLIO"]), (DateTime)recibo["RECIBIDO_EN"]!,
            Convert.ToInt32(recibo["CAJA_ID"]), Convert.ToInt32(recibo["USUARIO_ID"]), Convert.ToInt32(recibo["ALMACEN_ID"])));
        Assert.Null(recibo["ORDEN_DE_COMPRA_ID"]);

        var d = (await e.FilasAsync("SELECT * FROM INVENTARIO_RECIBOS_DETALLE")).Single();
        Assert.Equal((831, 1, 10, 3d, 5f), (Convert.ToInt32(d["INVENTARIO_RECIBO_ID"]), Convert.ToInt32(d["SECUENCIA"]), Convert.ToInt32(d["PRODUCTO_ID"]),
            Doble(d["CANTIDAD_RECIBIDA"]), Convert.ToSingle(d["COSTO_UNITARIO"])));

        var h = (await e.FilasAsync("SELECT * FROM INVENTARIO_HISTORIAL")).Single();
        Assert.Equal((831, 10, Marca, "Recepción de inventario #831", 4, 7, "f", 1), (Convert.ToInt32(h["RECIBO_INVENTARIO_ID"]),
            Convert.ToInt32(h["PRODUCTO_ID"]), (DateTime)h["CUANDO_FUE"]!, (string)h["DESCRIPCION"]!, Convert.ToInt32(h["CAJA_ID"]),
            Convert.ToInt32(h["USUARIO_ID"]), (string)h["VENTA_POR_KIT"]!, Convert.ToInt32(h["ALMACEN_ID"])));
        Assert.Equal((0, 3), (Doble(h["CANTIDAD_ANTERIOR"]), Doble(h["CANTIDAD"])));
        Assert.Equal((5f, 5f), (Convert.ToSingle(h["COSTO_UNITARIO"]), Convert.ToSingle(h["COSTO_DESPUES"])));
        Assert.Equal((null, null, null), (h["VENTA_ID"], h["AJUSTE_ID"], h["TRANSFERENCIA_ID"]));
        Assert.Equal(3, await ExistenciaAsync(e, 10));

        // En PRODUCTOS, como F4: el costo nuevo y la ganancia recalculada ((15 − 5) / 5 × 100). PCOSTO_ANTERIOR no se toca, ni el
        // precio, ni el mayoreo, ni sus anteriores.
        var p = await ProductoAsync(e, 10);
        Assert.Equal((5f, 200.000m), (Convert.ToSingle(p["PCOSTO"]), (decimal)p["PORCENTAJE_GANANCIA"]!));
        Assert.Equal((6f, 15f, 15f, 16f, 13f, 13f, 11f), (Convert.ToSingle(p["PCOSTO_ANTERIOR"]), Convert.ToSingle(p["PVENTA"]), Convert.ToSingle(p["PFINAL"]),
            Convert.ToSingle(p["PVENTA_ANTERIOR"]), Convert.ToSingle(p["MAYOREO"]), Convert.ToSingle(p["PMAYOREOFINAL"]), Convert.ToSingle(p["PMAYOREO_ANTERIOR"])));
        // Solo avanzan los dos contadores de una recepción, uno cada uno; no toca turnos ni tickets.
        Assert.Equal((831L, historial + 1), (await ContadorAsync(e),
            Convert.ToInt64(await e.ValorAsync("SELECT GEN_ID(GEN_INVENTARIO_HISTORIAL_ID, 0) FROM RDB$DATABASE"))));
        Assert.Equal((0, 0), (Convert.ToInt32(await e.ValorAsync("SELECT COUNT(*) FROM TURNOS")), Convert.ToInt32(await e.ValorAsync("SELECT COUNT(*) FROM VENTATICKETS"))));
    }

    [FactConFirebird]
    public async Task Con_existencia_el_costo_queda_en_el_promedio_con_los_decimales_de_eleventa()
    {
        await using var e = await TiendaAsync();

        // Había 4 a $12.50 y llegan 10 a $13.10: (4 × 12.5 + 10 × 13.1) / 14 = 12.928571…
        var r = await EnvioEleventa.RecibirAsync(e.Conexion, Caja, Recepcion(new(11, 10, 13.1m)));

        Assert.Equal((4m, 14m, 12.929m), (r.Renglones[0].Habia, r.Renglones[0].Quedo, r.Renglones[0].CostoDespues));
        var p = await ProductoAsync(e, 11);
        // PCOSTO a cuatro decimales, COSTO_DESPUES a tres, y la ganancia con el promedio: (20 − 12.9286) / 12.9286 × 100.
        Assert.Equal((12.9286f, 54.696m), (Convert.ToSingle(p["PCOSTO"]), (decimal)p["PORCENTAJE_GANANCIA"]!));
        var h = (await e.FilasAsync("SELECT * FROM INVENTARIO_HISTORIAL")).Single();
        Assert.Equal((13.1f, 12.929f), (Convert.ToSingle(h["COSTO_UNITARIO"]), Convert.ToSingle(h["COSTO_DESPUES"])));
        Assert.Equal(13.1f, Convert.ToSingle(await e.ValorAsync("SELECT COSTO_UNITARIO FROM INVENTARIO_RECIBOS_DETALLE")));
        Assert.Equal((4, 10), (Doble(h["CANTIDAD_ANTERIOR"]), Doble(h["CANTIDAD"])));
        Assert.Equal(14, await ExistenciaAsync(e, 11));
        // El costo de antes no se guarda en ningún lado: F4 no lo hace.
        Assert.Equal(0f, Convert.ToSingle(p["PCOSTO_ANTERIOR"]));

        // A granel con fracción: había 1.1 m a $2.50 y llegan 0.75 m a $2.40. La existencia, con los números como se ven.
        var granel = await EnvioEleventa.RecibirAsync(e.Conexion, Caja, Recepcion(new(12, 0.75m, 2.4m)) with { MarcaLocal = Marca.AddSeconds(1) });
        Assert.Equal((1.1m, 1.85m, 2.459m), (granel.Renglones[0].Habia, granel.Renglones[0].Quedo, granel.Renglones[0].CostoDespues));
        Assert.Equal(1.85f, Convert.ToSingle(await e.ValorAsync("SELECT CANTIDAD_ACTUAL FROM INVENTARIO_BALANCES WHERE PRODUCTO_ID = 12")));
    }

    [FactConFirebird]
    public async Task Varios_productos_van_en_un_recibo_cada_uno_y_el_mismo_producto_dos_veces_se_junta()
    {
        await using var e = await TiendaAsync();

        // Una factura: el cuaderno en dos renglones (6 a $12.00 y 4 a $13.00), el producto de prueba y el listón.
        var r = await EnvioEleventa.RecibirAsync(e.Conexion, Caja, Recepcion(new(11, 6, 12), new RenglonParaRecibir(10, 2, 5), new RenglonParaRecibir(11, 4, 13), new RenglonParaRecibir(12, 3, 2.6m)));

        Assert.False(r.YaEstaba);
        Assert.Equal([(11, 831), (10, 832), (12, 833)], r.Renglones.Select(x => (x.ProductoId, x.ReciboId)));
        Assert.Equal((3, 3, 3), await CuantosAsync(e));
        // Cada recibo con su único renglón, su folio igual al ID y la misma hora.
        var recibos = await e.FilasAsync("SELECT r.ID, r.FOLIO, r.RECIBIDO_EN, d.PRODUCTO_ID, d.SECUENCIA, d.CANTIDAD_RECIBIDA, d.COSTO_UNITARIO "
            + "FROM INVENTARIO_RECIBOS r JOIN INVENTARIO_RECIBOS_DETALLE d ON d.INVENTARIO_RECIBO_ID = r.ID ORDER BY r.ID");
        Assert.All(recibos, x => Assert.Equal((x["ID"], Marca, 1), (x["FOLIO"], (DateTime)x["RECIBIDO_EN"]!, Convert.ToInt32(x["SECUENCIA"]))));
        // El cuaderno: 10 a $12.40 (lo que vale todo entre cuántos son), y con los 4 que había a $12.50, el promedio.
        Assert.Equal((10d, 12.4f), (Doble(recibos[0]["CANTIDAD_RECIBIDA"]), Convert.ToSingle(recibos[0]["COSTO_UNITARIO"])));
        Assert.Equal(14, await ExistenciaAsync(e, 11));
        Assert.Equal(12.429m, r.Renglones[0].CostoDespues);
        Assert.Equal((2, 4.1), (await ExistenciaAsync(e, 10), Math.Round(await ExistenciaAsync(e, 12), 4)));
        Assert.All(await e.FilasAsync("SELECT RECIBO_INVENTARIO_ID, DESCRIPCION FROM INVENTARIO_HISTORIAL"),
            x => Assert.Equal($"Recepción de inventario #{x["RECIBO_INVENTARIO_ID"]}", (string)x["DESCRIPCION"]!));
    }

    [FactConFirebird]
    public async Task Repetir_la_misma_recepcion_no_la_duplica()
    {
        await using var e = await TiendaAsync();
        var recepcion = Recepcion(new(11, 10, 13.1m), new RenglonParaRecibir(12, 0.3m, 2.4m));

        var primera = await EnvioEleventa.RecibirAsync(e.Conexion, Caja, recepcion);
        // Se cortó la red al confirmar y aquí no se supo: se manda otra vez, igual. También con la hora con milésimas.
        var otraVez = await EnvioEleventa.RecibirAsync(e.Conexion, Caja, recepcion with { MarcaLocal = Marca.AddMilliseconds(900) });

        Assert.True(otraVez.YaEstaba);
        Assert.Equal(primera.Renglones, otraVez.Renglones, new RenglonIgual());
        Assert.Equal((2, 2, 2), await CuantosAsync(e));
        Assert.Equal((14, 1.4), (await ExistenciaAsync(e, 11), Math.Round(await ExistenciaAsync(e, 12), 4)));
        Assert.Equal(832L, await ContadorAsync(e));

        // Buscarla sin escribir: está por su marca; con otra hora u otra cantidad, no.
        Assert.Equal([(11, 831), (12, 832)], (await EnvioEleventa.BuscarRecepcionAsync(e.Servidor, recepcion))!.Select(x => (x.ProductoId, x.ReciboId)));
        Assert.Null(await EnvioEleventa.BuscarRecepcionAsync(e.Servidor, recepcion with { MarcaLocal = Marca.AddSeconds(1) }));
        Assert.Null(await EnvioEleventa.BuscarRecepcionAsync(e.Servidor, Recepcion(new(11, 9, 13.1m))));

        // Otra recepción del mismo producto lleva su propia marca (otra hora): esa sí entra, y promedia con lo que ya hay.
        var otra = await EnvioEleventa.RecibirAsync(e.Conexion, Caja, Recepcion(new(11, 10, 13.1m)) with { MarcaLocal = Marca.AddSeconds(1) });
        Assert.Equal((false, 14m, 24m), (otra.YaEstaba, otra.Renglones[0].Habia, otra.Renglones[0].Quedo));
    }

    [FactConFirebird]
    public async Task Si_en_eleventa_esta_solo_una_parte_de_la_marca_no_se_escribe_y_queda_por_revisar()
    {
        await using var e = await TiendaAsync();
        // Alguien recibió a mano en eleventa el cuaderno, 10, en ese mismo segundo; el POS manda el cuaderno y el listón.
        await EnvioEleventa.RecibirAsync(e.Conexion, Caja, Recepcion(new(11, 10, 13.1m)));

        var choque = await Assert.ThrowsAsync<ChoqueConEleventa>(() => EnvioEleventa.RecibirAsync(e.Conexion, Caja, Recepcion(new(11, 10, 13.1m), new RenglonParaRecibir(12, 1, 2.4m))));
        Assert.Contains("ya está una parte de esta recepción (recibos 831) y faltan los productos 12", choque.Message);
        Assert.Equal((1, 1, 1), await CuantosAsync(e));
        Assert.Equal(1.1, Math.Round(await ExistenciaAsync(e, 12), 4));
        await Assert.ThrowsAsync<ChoqueConEleventa>(() => EnvioEleventa.BuscarRecepcionAsync(e.Servidor, Recepcion(new(11, 10, 13.1m), new RenglonParaRecibir(12, 1, 2.4m))));
    }

    [FactConFirebird]
    public async Task Un_producto_borrado_o_que_eleventa_no_tiene_detiene_toda_la_recepcion()
    {
        await using var e = await TiendaAsync();
        await e.EjecutarAsync("UPDATE PRODUCTOS SET ELIMINADO_EN = @cuando WHERE ID = 12", ("cuando", Marca.AddHours(-1)));

        var choque = await Assert.ThrowsAsync<ChoqueConEleventa>(() => EnvioEleventa.RecibirAsync(e.Conexion, Caja,
            Recepcion(new(11, 10, 13.1m), new RenglonParaRecibir(12, 1, 2.4m), new RenglonParaRecibir(99, 1, 1), new RenglonParaRecibir(13, 5, 1.5m))));
        // Solo esos dos se pueden quitar de la recepción.
        Assert.Equal([12, 99], choque.SinProducto);

        // Dice todo lo que falta de una vez, y no escribió nada: ni lo que sí se podía.
        // El borrado, con su nombre; el que nunca existió, solo con su número.
        Assert.Contains("eleventa borró «Listón por metro» (producto 12)", choque.Message);
        Assert.Contains("eleventa no tiene el producto 99", choque.Message);
        Assert.DoesNotContain("99 (", choque.Message);
        Assert.Equal(((0, 0, 0), 4d, 830L), (await CuantosAsync(e), await ExistenciaAsync(e, 11), await ContadorAsync(e)));
        Assert.Equal(12.5f, Convert.ToSingle((await ProductoAsync(e, 11))["PCOSTO"]));
    }

    [FactConFirebird]
    public async Task Con_existencia_negativa_se_recibe_igual_con_el_costo_de_la_nota()
    {
        await using var e = await TiendaAsync();
        // Se vendieron 2 lápices antes de que llegara la recepción (revisión de #305): eleventa quedó en −2.
        await e.EjecutarAsync("UPDATE INVENTARIO_BALANCES SET CANTIDAD_ACTUAL = -2 WHERE PRODUCTO_ID = 13");

        var r = await EnvioEleventa.RecibirAsync(e.Conexion, Caja, Recepcion(new(13, 5, 1.5m)));

        // Queda como si la recepción hubiera llegado antes que la venta: 3, y el costo de la nota (no hay con qué promediar).
        Assert.Equal(new RenglonRecibidoEnEleventa(13, 831, Habia: -2, Quedo: 3, CostoDespues: 1.5m), r.Renglones.Single());
        Assert.Equal((3d, 1.5f), (await ExistenciaAsync(e, 13), Convert.ToSingle((await ProductoAsync(e, 13))["PCOSTO"])));
        Assert.Equal(-2d, Doble(await e.ValorAsync("SELECT CANTIDAD_ANTERIOR FROM INVENTARIO_HISTORIAL WHERE PRODUCTO_ID = 13")));
    }

    [FactConFirebird]
    public async Task Un_residuo_del_FLOAT_por_debajo_del_milesimo_cuenta_como_cero_y_no_como_negativo()
    {
        await using var e = await TiendaAsync();
        // Lo que deja un granel después de vender todo por pedazos: casi cero, del lado negativo.
        await e.EjecutarAsync("UPDATE INVENTARIO_BALANCES SET CANTIDAD_ACTUAL = -0.00000001 WHERE PRODUCTO_ID = 12");

        var r = await EnvioEleventa.RecibirAsync(e.Conexion, Caja, Recepcion(new(12, 2.5m, 3.2m)));

        // Como si no hubiera nada: el costo es el de la nota, no un promedio con el residuo.
        Assert.Equal(new RenglonRecibidoEnEleventa(12, 831, Habia: 0, Quedo: 2.5m, CostoDespues: 3.2m), r.Renglones.Single());
        Assert.Equal((2.5, 3.2f), (Math.Round(await ExistenciaAsync(e, 12), 4), Convert.ToSingle((await ProductoAsync(e, 12))["PCOSTO"])));
    }

    [FactConFirebird]
    public async Task Sin_el_metodo_de_costo_promedio_no_se_escribe()
    {
        await using var e = await TiendaAsync();

        await MetodoDeCostoAsync(e, "Ultimo Costo");
        var otro = await Assert.ThrowsAsync<ChoqueConEleventa>(() => EnvioEleventa.RecibirAsync(e.Conexion, Caja, Recepcion(new(11, 10, 13.1m))));
        await MetodoDeCostoAsync(e, null);
        var sinMetodo = await Assert.ThrowsAsync<ChoqueConEleventa>(() => EnvioEleventa.RecibirAsync(e.Conexion, Caja, Recepcion(new(11, 10, 13.1m))));

        Assert.Contains("Eleventa calcula el costo con «Ultimo Costo»", otro.Message);
        Assert.Contains("Eleventa no dice con qué método calcula el costo", sinMetodo.Message);
        Assert.Equal(((0, 0, 0), 4d), (await CuantosAsync(e), await ExistenciaAsync(e, 11)));
    }

    [FactConFirebird]
    public async Task Si_falla_a_media_escritura_no_queda_nada_a_medias()
    {
        await using var e = await TiendaAsync();
        var recepcion = Recepcion(new(11, 10, 13.1m), new RenglonParaRecibir(10, 1, 4));

        // Ya escribió los dos productos y justo antes de confirmar se deja de esperar: se deshace todo.
        await Assert.ThrowsAsync<EscrituraDejada>(() => EnvioEleventa.RecibirAsync(e.Conexion, Caja with { SigueEsperando = () => false }, recepcion));
        Assert.Equal(((0, 0, 0), 4d, 0d), (await CuantosAsync(e), await ExistenciaAsync(e, 11), await ExistenciaAsync(e, 10)));

        // Una caja de eleventa tiene apartada la existencia del segundo producto (cobra en ese instante y no ha confirmado): el primero ya
        // se había escrito. Se reintenta y, si sigue, sale el error y no queda nada, tampoco el primero.
        var contador = await ContadorAsync(e);
        await using (var otra = new FbConnection(e.Servidor.Cadena()))
        {
            await otra.OpenAsync();
            await using var cobrando = await otra.BeginTransactionAsync();
            await using (var resta = new FbCommand("UPDATE INVENTARIO_BALANCES SET CANTIDAD_ACTUAL = CANTIDAD_ACTUAL - 1 WHERE PRODUCTO_ID = 10", otra, cobrando))
                await resta.ExecuteNonQueryAsync();
            var choque = await Assert.ThrowsAsync<FbException>(() => EnvioEleventa.RecibirAsync(e.Conexion, Caja, recepcion));
            Assert.Contains(choque.Errors, error => error.Number is 335544345 or 335544336 or 335544451);
            await cobrando.RollbackAsync();
        }
        Assert.Equal(((0, 0, 0), 4d), (await CuantosAsync(e), await ExistenciaAsync(e, 11)));
        Assert.Equal(12.5f, Convert.ToSingle((await ProductoAsync(e, 11))["PCOSTO"]));
        // Los cinco intentos chocaron antes de tomar un folio: el contador no avanzó (no regresa aunque se deshaga la transacción; el
        // intento que se dejó de esperar sí tomó los suyos, porque ya había escrito todo).
        Assert.Equal(contador, await ContadorAsync(e));

        // Al siguiente intento, con la misma marca, entra una sola vez.
        var r = await EnvioEleventa.RecibirAsync(e.Conexion, Caja, recepcion);
        Assert.Equal((false, (2, 2, 2), 14d, 1d), (r.YaEstaba, await CuantosAsync(e), await ExistenciaAsync(e, 11), await ExistenciaAsync(e, 10)));
    }

    [FactConFirebird]
    public async Task Si_eleventa_vende_mientras_se_escribe_se_vuelve_a_leer_y_no_pisa_la_venta()
    {
        await using var e = await TiendaAsync();
        // Como en la tienda (Firebird 2.0.1, protocolo 10). El intermediario retiene lo que contesta Firebird a media escritura.
        using var proxy = new ProxyFirebird(e.Servidor.Servidor, e.Servidor.Puerto) { SoloProtocolo10 = true, Retener = true };
        await using var lenta = new FbConnection((e.Servidor with { Servidor = "127.0.0.1", Puerto = proxy.Puerto }).Cadena());
        await lenta.OpenAsync();

        // La recepción ya leyó que había 4 cuadernos y va a escribir; en eso, eleventa cobra 2 y lo confirma.
        proxy.Disparador = "UPDATE INVENTARIO_BALANCES ";
        var recibiendo = EnvioEleventa.RecibirAsync(lenta, Caja, Recepcion(new(11, 10, 13.1m)));
        for (var i = 0; i < 300 && proxy.Disparador is not null; i++)
            await Task.Delay(100);
        Assert.Null(proxy.Disparador);
        await EnvioEleventa.MandarAsync(e.Conexion, Caja, new VentaParaEleventa(Marca.AddMinutes(-1), Marca, 100, Turno, [new(11, "Cuaderno", 2, 40)]));
        proxy.Soltar();
        Assert.Same(recibiendo, await Task.WhenAny(recibiendo, Task.Delay(TimeSpan.FromSeconds(60))));
        var r = await recibiendo;

        // Firebird rechazó la primera escritura y la segunda partió de 2: quedan 12, no 14, y el promedio es con 2 a $12.50.
        Assert.Equal((false, 2m, 12m, 13m), (r.YaEstaba, r.Renglones[0].Habia, r.Renglones[0].Quedo, r.Renglones[0].CostoDespues));
        Assert.Equal(((1, 1, 1), 12d), (await CuantosAsync(e), await ExistenciaAsync(e, 11)));
    }

    [FactConFirebird]
    public async Task Con_eleventa_restaurada_a_un_respaldo_anterior_no_se_escribe()
    {
        await using var e = await TiendaAsync();
        var primera = await EnvioEleventa.RecibirAsync(e.Conexion, Caja, Recepcion(new(11, 10, 13.1m)));
        var huella = new HuellaDelPuente([], [], new Dictionary<string, int> { ["GEN_INVENTARIO_RECIBOS_ID"] = primera.Renglones[0].ReciboId });
        var conHuella = Caja with { Huella = huella };

        // Todo sigue ahí: escribe.
        Assert.False((await EnvioEleventa.RecibirAsync(e.Conexion, conHuella, Recepcion(new(12, 1, 2.4m)) with { MarcaLocal = Marca.AddSeconds(1) })).YaEstaba);

        // Eleventa regresa a un respaldo de antes de las dos: ya no están y su contador regresó.
        await e.EjecutarAsync("DELETE FROM INVENTARIO_HISTORIAL");
        await e.EjecutarAsync("DELETE FROM INVENTARIO_RECIBOS_DETALLE");
        await e.EjecutarAsync("DELETE FROM INVENTARIO_RECIBOS");
        await e.EjecutarAsync("SET GENERATOR GEN_INVENTARIO_RECIBOS_ID TO 830");

        var restaurada = await Assert.ThrowsAsync<EleventaRestaurada>(
            () => EnvioEleventa.RecibirAsync(e.Conexion, conHuella, Recepcion(new(10, 1, 4)) with { MarcaLocal = Marca.AddMinutes(1) }));

        Assert.Equal(["los números de las recepciones de inventario regresaron: eleventa va en el 830 y ya le había dado el 831 a la caja 2"],
            restaurada.Restauracion.Pruebas);
        Assert.Equal((0, 0, 0), await CuantosAsync(e));
    }

    [FactConFirebird]
    public async Task Los_costos_en_cero_y_el_producto_sin_renglon_de_existencia()
    {
        await using var e = await TiendaAsync();

        // Un regalo: llega a costo 0 y se promedia con 0, como F4. Había 4 a $12.50 → 4 × 12.5 / 6.
        var regalo = await EnvioEleventa.RecibirAsync(e.Conexion, Caja, Recepcion(new(11, 2, 0)));
        Assert.Equal(8.333m, regalo.Renglones[0].CostoDespues);
        Assert.Equal(0f, Convert.ToSingle(await e.ValorAsync("SELECT COSTO_UNITARIO FROM INVENTARIO_RECIBOS_DETALLE")));

        // El lápiz no tenía costo (0) y había 3: llegan 5 a $2 → (3 × 0 + 5 × 2) / 8 = 1.25, y la ganancia (4 − 1.25) / 1.25 × 100.
        var sinCosto = await EnvioEleventa.RecibirAsync(e.Conexion, Caja, Recepcion(new(13, 5, 2)) with { MarcaLocal = Marca.AddSeconds(1) });
        Assert.Equal(1.25m, sinCosto.Renglones[0].CostoDespues);
        Assert.Equal(220.000m, (decimal)(await ProductoAsync(e, 13))["PORCENTAJE_GANANCIA"]!);

        // Sin precio (0) la ganancia no se puede calcular: se deja como estaba; el costo sí se escribe.
        await e.EjecutarAsync("UPDATE PRODUCTOS SET PVENTA = 0, PFINAL = 0, PORCENTAJE_GANANCIA = 33 WHERE ID = 10");
        await EnvioEleventa.RecibirAsync(e.Conexion, Caja, Recepcion(new(10, 1, 4)) with { MarcaLocal = Marca.AddSeconds(2) });
        var p = await ProductoAsync(e, 10);
        Assert.Equal((4f, 33.000m), (Convert.ToSingle(p["PCOSTO"]), (decimal)p["PORCENTAJE_GANANCIA"]!));

        // Todo a costo 0 sin nada antes: el costo queda en 0 y la ganancia, como estaba.
        await e.EjecutarAsync("UPDATE INVENTARIO_BALANCES SET CANTIDAD_ACTUAL = 0 WHERE PRODUCTO_ID = 12");
        await e.EjecutarAsync("UPDATE PRODUCTOS SET PORCENTAJE_GANANCIA = 140 WHERE ID = 12");
        await EnvioEleventa.RecibirAsync(e.Conexion, Caja, Recepcion(new(12, 1, 0)) with { MarcaLocal = Marca.AddSeconds(3) });
        var liston = await ProductoAsync(e, 12);
        Assert.Equal((0f, 140.000m), (Convert.ToSingle(liston["PCOSTO"]), (decimal)liston["PORCENTAJE_GANANCIA"]!));

        // Un producto sin renglón en INVENTARIO_BALANCES parte de cero y se le crea.
        await e.EjecutarAsync("DELETE FROM INVENTARIO_BALANCES WHERE PRODUCTO_ID = 13");
        var nuevo = await EnvioEleventa.RecibirAsync(e.Servidor, Caja, Recepcion(new(13, 2.5m, 2)) with { MarcaLocal = Marca.AddSeconds(4) });
        Assert.Equal((0m, 2.5m, 2.5d, 2m), (nuevo.Renglones[0].Habia, nuevo.Renglones[0].Quedo, await ExistenciaAsync(e, 13), nuevo.Renglones[0].CostoDespues));
        Assert.Equal(1, Convert.ToInt32(await e.ValorAsync("SELECT ALMACEN_ID FROM INVENTARIO_BALANCES WHERE PRODUCTO_ID = 13")));
    }

    // Sin Firebird: lo que se revisa antes de escribir y las cuentas.

    [FactConFirebird]
    public async Task La_marca_en_UTC_se_pasa_a_la_hora_de_Mexico()
    {
        await using var e = await TiendaAsync();
        var enUtc = DateTime.SpecifyKind(HoraMexico.AUtc(Marca), DateTimeKind.Utc);

        var r = await EnvioEleventa.RecibirAsync(e.Conexion, Caja, Recepcion(new(11, 2, 12.5m)) with { MarcaLocal = enUtc });

        Assert.Equal(Marca, (DateTime)(await e.ValorAsync("SELECT RECIBIDO_EN FROM INVENTARIO_RECIBOS WHERE ID = @id", ("id", r.Renglones[0].ReciboId)))!);
        // La misma recepción con la marca en hora local es la misma: ya estaba.
        Assert.True((await EnvioEleventa.RecibirAsync(e.Conexion, Caja, Recepcion(new(11, 2, 12.5m)))).YaEstaba);
        Assert.NotNull(await EnvioEleventa.BuscarRecepcionAsync(e.Servidor, Recepcion(new(11, 2, 12.5m)) with { MarcaLocal = enUtc }));
    }

    [FactConFirebird]
    public async Task Un_kit_o_un_producto_que_no_lleva_inventario_en_eleventa_queda_por_revisar()
    {
        await using var e = await TiendaAsync();
        await e.EjecutarAsync("UPDATE PRODUCTOS SET ES_KIT = 't' WHERE ID = 12");
        await e.EjecutarAsync("UPDATE PRODUCTOS SET USA_INVENTARIO = 'f' WHERE ID = 13");

        var choque = await Assert.ThrowsAsync<ChoqueConEleventa>(() => EnvioEleventa.RecibirAsync(e.Conexion, Caja,
            Recepcion(new(11, 10, 13.1m), new RenglonParaRecibir(12, 1, 2.4m), new RenglonParaRecibir(13, 5, 1.5m))));

        // No se sabe qué hace F4 con ellos (se observa): no se escribe nada, tampoco el cuaderno.
        Assert.Contains("«Listón por metro» es un kit en eleventa", choque.Message);
        Assert.Contains("«Lápiz HB» no lleva inventario en eleventa", choque.Message);
        Assert.Equal(((0, 0, 0), 830L), (await CuantosAsync(e), await ContadorAsync(e)));
    }

    [FactConFirebird]
    public async Task El_costo_queda_guardado_con_los_decimales_de_eleventa()
    {
        await using var e = await TiendaAsync();

        // Había 4 a $12.50 y llegan 3 a $12.37: (50 + 37.11) / 7 = 12.444285…
        var r = await EnvioEleventa.RecibirAsync(e.Conexion, Caja, Recepcion(new(11, 3, 12.37m)));

        // Lo guardado, no solo lo que regresa: PCOSTO a cuatro decimales y COSTO_DESPUES a tres.
        Assert.Equal(12.444m, r.Renglones[0].CostoDespues);
        Assert.Equal(12.4443f, Convert.ToSingle((await ProductoAsync(e, 11))["PCOSTO"]));
        Assert.Equal(12.444f, Convert.ToSingle(await e.ValorAsync("SELECT COSTO_DESPUES FROM INVENTARIO_HISTORIAL WHERE PRODUCTO_ID = 11")));
        // (20 − 12.4443) / 12.4443 × 100.
        Assert.Equal(60.716m, (decimal)(await ProductoAsync(e, 11))["PORCENTAJE_GANANCIA"]!);
    }

    [FactConFirebird]
    public async Task Repetida_con_un_producto_juntado_se_encuentra_por_su_marca()
    {
        await using var e = await TiendaAsync();
        // El cuaderno en dos renglones de la nota (6 y 4): en eleventa es un recibo de 10.
        var recepcion = Recepcion(new(11, 6, 12), new RenglonParaRecibir(12, 1, 2.4m), new RenglonParaRecibir(11, 4, 13));

        var primera = await EnvioEleventa.RecibirAsync(e.Conexion, Caja, recepcion);
        var otraVez = await EnvioEleventa.RecibirAsync(e.Conexion, Caja, recepcion);

        Assert.True(otraVez.YaEstaba);
        Assert.Equal(primera.Renglones, otraVez.Renglones, new RenglonIgual());
        Assert.Equal((2, 2, 2), await CuantosAsync(e));
        Assert.Equal([(11, 831), (12, 832)], (await EnvioEleventa.BuscarRecepcionAsync(e.Servidor, recepcion))!.Select(x => (x.ProductoId, x.ReciboId)));
    }

    [FactConFirebird]
    public async Task Repetida_despues_de_que_cambio_el_costo_en_eleventa_no_lo_pisa()
    {
        await using var e = await TiendaAsync();
        var recepcion = Recepcion(new(11, 10, 13.1m));
        var primera = await EnvioEleventa.RecibirAsync(e.Conexion, Caja, recepcion);
        // Alguien cambió el costo a mano en eleventa después de que entró, y aquí no se supo que había entrado.
        await e.EjecutarAsync("UPDATE PRODUCTOS SET PCOSTO = 15 WHERE ID = 11");

        var otraVez = await EnvioEleventa.RecibirAsync(e.Conexion, Caja, recepcion);

        // Ya estaba: no se escribe nada, y lo que regresa es lo que dejó la primera (el kardex), no el costo de ahora.
        Assert.True(otraVez.YaEstaba);
        Assert.Equal(primera.Renglones[0].CostoDespues, otraVez.Renglones[0].CostoDespues);
        Assert.Equal(15f, Convert.ToSingle((await ProductoAsync(e, 11))["PCOSTO"]));
        Assert.Equal(((1, 1, 1), 14d), (await CuantosAsync(e), await ExistenciaAsync(e, 11)));
    }

    [FactConFirebird]
    public async Task Cancelada_mientras_espera_a_una_caja_de_eleventa_no_deja_nada()
    {
        await using var e = await TiendaAsync();
        // Una caja de eleventa tiene apartada la existencia del listón: la recepción choca y espera para reintentar. Dónde la alcanza la
        // cancelación depende de la carga de la PC: en esa espera, al abrir su transacción o en una instrucción. En los tres casos no
        // debe quedar nada.
        await using var otra = new FbConnection(e.Servidor.Cadena());
        await otra.OpenAsync();
        await using var cobrando = await otra.BeginTransactionAsync();
        await using (var resta = new FbCommand("UPDATE INVENTARIO_BALANCES SET CANTIDAD_ACTUAL = CANTIDAD_ACTUAL - 1 WHERE PRODUCTO_ID = 12", otra, cobrando))
            await resta.ExecuteNonQueryAsync();

        // La recepción cancelada escribe por su propia conexión, como el producto (una por escritura), y esa conexión se cierra en cuanto
        // falla, antes de soltar la caja y de leer. Con FirebirdClient 10.3.4, si la cancelación cae al abrir la transacción, la conexión
        // se queda con una transacción a medias que nadie cierra, y toda lectura sin transacción en ella falla («… is in a pending local
        // transaction»). Cerrarla la descarta y, como la cadena va sin pool, cierra el socket: termina también la que el servidor haya
        // alcanzado a abrir. Al cambiar de versión del cliente, revisarlo otra vez.
        await using (var escribe = new FbConnection(e.Servidor.Cadena()))
        {
            await escribe.OpenAsync();
            using var cancelada = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                EnvioEleventa.RecibirAsync(escribe, Caja, Recepcion(new(11, 10, 13.1m), new RenglonParaRecibir(12, 1, 2.4m)), cancelada.Token));
        }
        await cobrando.RollbackAsync();

        // No quedó nada, ni el cuaderno que ya se había escrito en el intento, ni folios gastados.
        Assert.Equal(((0, 0, 0), 4d, 830L), (await CuantosAsync(e), await ExistenciaAsync(e, 11), await ContadorAsync(e)));
    }

    [FactConFirebird]
    public async Task Una_factura_de_treinta_productos_entra_completa_en_una_transaccion()
    {
        await using var e = await TiendaAsync();
        for (var id = 100; id < 130; id++)
            await e.ProductoAsync(id, $"P{id}", $"Producto {id}", depto: 5, costo: 2, precio: 5, existencia: id % 3);
        var renglones = Enumerable.Range(100, 30).Select(id => new RenglonParaRecibir(id, 1 + id % 4, 2 + id % 5 / 10m)).ToList();

        var r = await EnvioEleventa.RecibirAsync(e.Conexion, Caja, new RecepcionParaEleventa(Marca, renglones));

        Assert.Equal(30, r.Renglones.Count);
        Assert.Equal((30, 30, 30), await CuantosAsync(e));
        Assert.Equal(Enumerable.Range(831, 30), r.Renglones.Select(x => x.ReciboId));
        Assert.All(r.Renglones, x => Assert.Equal(x.ProductoId % 3 + 1 + x.ProductoId % 4, x.Quedo));
        // Repetida, ya estaba toda.
        Assert.True((await EnvioEleventa.RecibirAsync(e.Conexion, Caja, new RecepcionParaEleventa(Marca, renglones))).YaEstaba);
    }

    [FactConFirebird]
    public async Task Sin_costo_capturado_entra_al_costo_que_eleventa_ya_tiene_y_no_toca_PCOSTO()
    {
        await using var e = await TiendaAsync();
        await e.EjecutarAsync("UPDATE PRODUCTOS SET PORCENTAJE_GANANCIA = 61 WHERE ID = 11");

        // Quien agregó no ve los costos (revisión de #305): el cuaderno (4 a $12.50) y el producto de prueba (sin existencia, a $9).
        var r = await EnvioEleventa.RecibirAsync(e.Conexion, Caja, Recepcion(new(11, 6, null), new RenglonParaRecibir(10, 2, null)));

        // El recibo y el kardex llevan el costo de eleventa; PCOSTO y la ganancia no cambian, tampoco sin existencia (no se reemplaza).
        Assert.Equal([12.5m, 9m], r.Renglones.Select(x => x.CostoDespues));
        Assert.Equal((12.5f, 61.000m), (Convert.ToSingle((await ProductoAsync(e, 11))["PCOSTO"]), (decimal)(await ProductoAsync(e, 11))["PORCENTAJE_GANANCIA"]!));
        Assert.Equal(9f, Convert.ToSingle((await ProductoAsync(e, 10))["PCOSTO"]));
        Assert.Equal(12.5f, Convert.ToSingle(await e.ValorAsync("SELECT COSTO_UNITARIO FROM INVENTARIO_RECIBOS_DETALLE WHERE PRODUCTO_ID = 11")));
        Assert.Equal((10d, 2d), (await ExistenciaAsync(e, 11), await ExistenciaAsync(e, 10)));
        // Repetida, la encuentra igual.
        Assert.True((await EnvioEleventa.RecibirAsync(e.Conexion, Caja, Recepcion(new(11, 6, null), new RenglonParaRecibir(10, 2, null)))).YaEstaba);
    }

    [Fact]
    public void Una_recepcion_vacia_o_con_cantidades_o_costos_imposibles_no_se_manda()
    {
        Assert.Throws<ArgumentException>(() => EnvioEleventa.Juntar([]));
        Assert.Throws<ArgumentException>(() => EnvioEleventa.Juntar([new(10, 0, 4)]));
        Assert.Throws<ArgumentException>(() => EnvioEleventa.Juntar([new(10, -1, 4)]));
        Assert.Throws<ArgumentException>(() => EnvioEleventa.Juntar([new(10, 1, -4)]));
    }

    [Fact]
    public void El_mismo_producto_se_junta_con_su_costo_ponderado_y_los_demas_quedan_en_su_orden()
    {
        var juntos = EnvioEleventa.Juntar([new(11, 6, 2.5m), new(10, 1, 4), new(11, 4, 3)]);

        Assert.Equal([new RenglonParaRecibir(11, 10, 2.7m), new RenglonParaRecibir(10, 1, 4)], juntos);
        // Si uno del mismo producto no trae costo capturado, el producto va sin costo.
        Assert.Equal([new RenglonParaRecibir(11, 10, null)], EnvioEleventa.Juntar([new(11, 6, 2.5m), new(11, 4, null)]));
    }

    [Theory]
    [InlineData(0, 8, 1, 4, 4)]          // Sin nada antes: el de la nota.
    [InlineData(2, 10, 3, 11, 10.6)]     // (2 × 10 + 3 × 11) / 5.
    [InlineData(4, 12.5, 10, 13.1, 12.9286)]
    [InlineData(-2, 10, 5, 3, 3)]        // Con existencia negativa no se llama (queda por revisar); si se llamara, el de la nota.
    public void El_costo_al_recibir_es_el_promedio_a_cuatro_decimales(double habia, double antes, double cantidad, double costo, double esperado) =>
        Assert.Equal((decimal)esperado, EnvioEleventa.CostoAlRecibir((decimal)habia, (decimal)antes, (decimal)cantidad, (decimal)costo));

    [Fact]
    public void La_ganancia_es_la_de_F4_a_tres_decimales_y_sin_costo_o_sin_precio_no_se_calcula()
    {
        Assert.Equal(200.000m, EnvioEleventa.PorcentajeDeGanancia(15, 5));
        Assert.Equal(54.696m, EnvioEleventa.PorcentajeDeGanancia(20, 12.9286m));
        Assert.Null(EnvioEleventa.PorcentajeDeGanancia(12, 0));
        Assert.Null(EnvioEleventa.PorcentajeDeGanancia(0, 4));
    }

    /// <summary>Los renglones se comparan por valor (la lista de un record no).</summary>
    private sealed class RenglonIgual : IEqualityComparer<RenglonRecibidoEnEleventa>
    {
        public bool Equals(RenglonRecibidoEnEleventa? x, RenglonRecibidoEnEleventa? y) => x == y;
        public int GetHashCode(RenglonRecibidoEnEleventa obj) => obj.GetHashCode();
    }

    private sealed class RecepcionIgual : IEqualityComparer<RecepcionEnEleventa>
    {
        public bool Equals(RecepcionEnEleventa? x, RecepcionEnEleventa? y) =>
            x is not null && y is not null && x.YaEstaba == y.YaEstaba && x.Renglones.SequenceEqual(y.Renglones);
        public int GetHashCode(RecepcionEnEleventa obj) => obj.YaEstaba.GetHashCode();
    }
}
