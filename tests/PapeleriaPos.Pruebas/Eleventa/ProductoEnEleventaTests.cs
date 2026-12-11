using PapeleriaPos.Eleventa;
using PapeleriaPos.Nucleo.Ventas;

namespace PapeleriaPos.Pruebas.Eleventa;

/// <summary>
/// El producto que el puente pone en eleventa cuando el POS manda en el catálogo (docs/migracion-eleventa.md, «Cómo da de alta,
/// edita y elimina eleventa un producto»): el alta como la de eleventa (con su recibo «Alta inicial de producto»), solo lo que
/// cambió, la baja con su cola, sin repetirse. Los datos son inventados.
/// </summary>
public class ProductoEnEleventaTests
{
    private static readonly CajaEnEleventa Caja = new(CajaId: 4, CajeroId: 7, Ip: "10.0.0.20");
    private static readonly DateTime Cuando = new(2026, 3, 9, 12, 0, 5, 300);

    private static async Task<EleventaDePrueba> TiendaAsync()
    {
        var e = await EleventaDePrueba.CrearAsync();
        await e.EjecutarAsync("INSERT INTO CAJAS (ID, NOMBRE, ULTIMA_IP) VALUES (4, 'Caja 2', '10.0.0.19')");
        await e.EjecutarAsync("INSERT INTO USUARIOS (ID, NOMBRE_COMPLETO, USUARIO) VALUES (7, 'Ana Ruiz', 'cajera2')");
        foreach (var (id, nombre) in new[] { (2, "- Sin Departamento -"), (5, "Papelería"), (6, "Escolar"), (9, EnvioEleventa.DepartamentoComunes) })
            await e.EjecutarAsync("INSERT INTO DEPARTAMENTOS (ID, NOMBRE) VALUES (@id, @nombre)", ("id", id), ("nombre", nombre));
        await e.EjecutarAsync("SET GENERATOR GEN_DEPARTAMENTOS_ID TO 9");
        await e.ProductoAsync(10, "CUAD-PRO", "Cuaderno profesional", depto: 5, costo: 18.4, precio: 30, existencia: 12);
        await e.EjecutarAsync("UPDATE PRODUCTOS SET MAYOREO = 30, PMAYOREOFINAL = 30 WHERE ID = 10");
        // El contador de eleventa no empieza en cero, y un producto ya ocupa el siguiente número.
        await e.EjecutarAsync("SET GENERATOR GEN_PRODUCTOS_ID TO 10");
        await e.ProductoAsync(11, "GOMA-B", "Goma blanca", depto: 5, costo: 2, precio: 5, existencia: 3);
        // UMEDIDA no dice nada en eleventa (un número de la memoria del programa): el alta toma el del producto más reciente.
        await e.EjecutarAsync("UPDATE PRODUCTOS SET UMEDIDA = 987654 WHERE ID = 11");
        // Un departamento borrado allá, como lo deja eleventa: no cuenta.
        await e.EjecutarAsync("INSERT INTO DEPARTAMENTOS (ID, NOMBRE, ACTIVO) VALUES (7, 'Arte', '0')");
        await e.EjecutarAsync("SET GENERATOR GEN_INVENTARIO_RECIBOS_ID TO 4740");
        return e;
    }

    private static ProductoParaEleventa Nuevo(string codigo = "7501234567895", string nombre = "Lápiz HB", string depto = "Papelería") =>
        new(null, [codigo], nombre, new DepartamentoParaEleventa(null, depto), AGranel: false, Medida: 1, Precio: 8.5m, Mayoreo: 7m, Costo: 4.25m,
            CostoAMano: null, UsaInventario: true, DarDeBaja: false, Cuando);

    private static ProductoParaEleventa Cuaderno() =>
        new(10, ["CUAD-PRO"], "Cuaderno profesional", new DepartamentoParaEleventa(5, "Papelería"), false, 1, Precio: 30, Mayoreo: 30, Costo: null,
            CostoAMano: null, UsaInventario: true, DarDeBaja: false, Cuando);

    [FactConFirebird]
    public async Task El_alta_queda_como_la_de_eleventa_con_su_recibo_en_cero()
    {
        await using var e = await TiendaAsync();

        var r = await EnvioEleventa.PonerProductoAsync(e.Conexion, Caja, Nuevo());

        Assert.True(r.Alta);
        Assert.Equal(12, r.ProductoId);
        Assert.Equal(5, r.Departamento);
        Assert.Null(r.FaltaElDepartamento);
        Assert.False(r.DepartamentoCreado);
        var p = (await e.FilasAsync("SELECT * FROM PRODUCTOS WHERE ID = 12")).Single();
        Assert.Equal(("7501234567895", "Lápiz HB", "U", 1, 5), ((string)p["CODIGO"]!, (string)p["DESCRIPCION"]!, (string)p["TVENTA"]!, Convert.ToInt32(p["MEDIDA_ID"]),
            Convert.ToInt32(p["DEPT"])));
        Assert.Equal([8.5, 8.5, 7, 7, 4.25], new[] { "PVENTA", "PFINAL", "MAYOREO", "PMAYOREOFINAL", "PCOSTO" }.Select(c => Convert.ToDouble(p[c])));
        Assert.Equal([0d, 0, 0, 0, 0], new[] { "PVENTA_ANTERIOR", "PCOSTO_ANTERIOR", "PMAYOREO_ANTERIOR", "DINVMINIMO", "DINVMAXIMO" }.Select(c => Convert.ToDouble(p[c])));
        Assert.Equal(("", -1, "f", "t"), ((string)p["IMPUESTOS"]!, Convert.ToInt32(p["PROVID"]), (string)p["ES_KIT"]!, (string)p["USA_INVENTARIO"]!));
        // Como el alta vista el 30: CHECADO_EN vacío; UMEDIDA el de allá; PORCENTAJE_GANANCIA el que calcula eleventa en F4.
        Assert.Null(p["CHECADO_EN"]);
        Assert.Equal(987654, Convert.ToInt32(p["UMEDIDA"]));
        Assert.Equal(100m, Convert.ToDecimal(p["PORCENTAJE_GANANCIA"]));
        Assert.Null(p["ELIMINADO_EN"]);

        // El recibo «Alta inicial de producto»: folio igual a su número, un renglón y su kardex, todo en cero, a nombre de la caja.
        var recibo = (await e.FilasAsync("SELECT * FROM INVENTARIO_RECIBOS")).Single();
        Assert.Equal((4741, 4741, 4, 7, 1), (Convert.ToInt32(recibo["ID"]), Convert.ToInt32(recibo["FOLIO"]), Convert.ToInt32(recibo["CAJA_ID"]),
            Convert.ToInt32(recibo["USUARIO_ID"]), Convert.ToInt32(recibo["ALMACEN_ID"])));
        Assert.Equal(new DateTime(2026, 3, 9, 12, 0, 5), recibo["RECIBIDO_EN"]);
        Assert.Null(recibo["ORDEN_DE_COMPRA_ID"]);
        var renglon = (await e.FilasAsync("SELECT * FROM INVENTARIO_RECIBOS_DETALLE")).Single();
        Assert.Equal((4741, 1, 12, 0d, 4.25), (Convert.ToInt32(renglon["INVENTARIO_RECIBO_ID"]), Convert.ToInt32(renglon["SECUENCIA"]),
            Convert.ToInt32(renglon["PRODUCTO_ID"]), Convert.ToDouble(renglon["CANTIDAD_RECIBIDA"]), Convert.ToDouble(renglon["COSTO_UNITARIO"])));
        var kardex = (await e.FilasAsync("SELECT * FROM INVENTARIO_HISTORIAL WHERE PRODUCTO_ID = 12")).Single();
        Assert.Equal((EnvioEleventa.AltaInicial, 0d, 0d, 4741, "f"), ((string)kardex["DESCRIPCION"]!, Convert.ToDouble(kardex["CANTIDAD_ANTERIOR"]),
            Convert.ToDouble(kardex["CANTIDAD"]), Convert.ToInt32(kardex["RECIBO_INVENTARIO_ID"]), (string)kardex["VENTA_POR_KIT"]!));
        Assert.Equal(0d, Convert.ToDouble(await e.ValorAsync("SELECT CANTIDAD_ACTUAL FROM INVENTARIO_BALANCES WHERE PRODUCTO_ID = 12")));
    }

    [FactConFirebird]
    public async Task Otra_vez_el_alta_toma_el_mismo_producto_y_no_lo_repite()
    {
        await using var e = await TiendaAsync();
        var primera = await EnvioEleventa.PonerProductoAsync(e.Conexion, Caja, Nuevo());

        // Se cortó la red al confirmar y aquí no se supo: el reintento llega sin su número.
        var otra = await EnvioEleventa.PonerProductoAsync(e.Conexion, Caja, Nuevo() with { Precio = 9 });

        Assert.Equal(primera.ProductoId, otra.ProductoId);
        Assert.True(otra.Alta);
        Assert.Equal(1, Convert.ToInt32(await e.ValorAsync("SELECT COUNT(*) FROM PRODUCTOS WHERE CODIGO = '7501234567895'")));
        Assert.Equal(1, Convert.ToInt32(await e.ValorAsync("SELECT COUNT(*) FROM INVENTARIO_RECIBOS")));
        Assert.Equal(9d, Convert.ToDouble(await e.ValorAsync("SELECT PFINAL FROM PRODUCTOS WHERE ID = @id", ("id", primera.ProductoId))));
    }

    [FactConFirebird]
    public async Task El_codigo_de_otro_producto_no_se_pisa_y_uno_largo_no_se_da_de_alta()
    {
        await using var e = await TiendaAsync();

        var deOtro = await Assert.ThrowsAsync<ChoqueConEleventa>(() => EnvioEleventa.PonerProductoAsync(e.Conexion, Caja, Nuevo(codigo: "GOMA-B")));
        var largo = await Assert.ThrowsAsync<ChoqueConEleventa>(() => EnvioEleventa.PonerProductoAsync(e.Conexion, Caja, Nuevo(codigo: new string('7', 21))));
        var sinCodigo = await Assert.ThrowsAsync<ChoqueConEleventa>(() => EnvioEleventa.PonerProductoAsync(e.Conexion, Caja, Nuevo() with { Codigos = [] }));

        Assert.Contains("ya es de «Goma blanca»", deOtro.Message);
        Assert.Contains("más de 20", largo.Message);
        Assert.Contains("no tiene código", sinCodigo.Message);
        Assert.Equal(2, Convert.ToInt32(await e.ValorAsync("SELECT COUNT(*) FROM PRODUCTOS")));
        Assert.Equal("Goma blanca", await e.ValorAsync("SELECT DESCRIPCION FROM PRODUCTOS WHERE ID = 11"));
    }

    [FactConFirebird]
    public async Task El_departamento_que_falta_se_crea_como_en_eleventa_y_uno_largo_no()
    {
        await using var e = await TiendaAsync();

        // «Arte» está emparejado con el 7, que está borrado allá: no cuenta, y «Arte» se crea otra vez (el contador y un renglón, nada más,
        // como lo vio el dueño).
        var arte = await EnvioEleventa.PonerProductoAsync(e.Conexion, Caja, Nuevo() with { Departamento = new DepartamentoParaEleventa(7, "Arte") });
        // Otra vez el mismo nombre (un reintento, otro producto): es el que se creó, no otro.
        var otraVez = await EnvioEleventa.PonerProductoAsync(e.Conexion, Caja, Nuevo(codigo: "LAP-3", nombre: "Lápiz 3B", depto: "  ARTE "));
        // El de aquí se llama casi igual que uno de allá (mayúsculas, espacios): es ese.
        var parecido = await EnvioEleventa.PonerProductoAsync(e.Conexion, Caja, Nuevo(codigo: "LAP-2", nombre: "Lápiz 2B", depto: "  escolar "));
        // Uno de 20 letras cabe; uno de 21 no se crea ni se corta: el producto va sin departamento y se dice por qué.
        var veinte = await EnvioEleventa.PonerProductoAsync(e.Conexion, Caja, Nuevo(codigo: "LAP-4", nombre: "Lápiz 4B", depto: new string('a', 20)));
        var largo = await EnvioEleventa.PonerProductoAsync(e.Conexion, Caja, Nuevo(codigo: "LAP-5", nombre: "Lápiz 5B", depto: new string('b', 21)));

        Assert.Equal(((int?)10, true, (string?)null), (arte.Departamento, arte.DepartamentoCreado, arte.FaltaElDepartamento));
        var creado = (await e.FilasAsync("SELECT * FROM DEPARTAMENTOS WHERE ID = 10")).Single();
        Assert.Equal(("Arte", 0, "1"), ((string)creado["NOMBRE"]!, Convert.ToInt32(creado["PORCENTAJE_IMPUESTO"]), ((string)creado["ACTIVO"]!).Trim()));
        Assert.Equal(((int?)10, false), (otraVez.Departamento, otraVez.DepartamentoCreado));
        Assert.Equal(((int?)6, false), (parecido.Departamento, parecido.DepartamentoCreado));
        Assert.Equal(((int?)11, true), (veinte.Departamento, veinte.DepartamentoCreado));
        Assert.Null(largo.Departamento);
        Assert.Contains("más de 20 letras", largo.FaltaElDepartamento);
        Assert.Equal(2, Convert.ToInt32(await e.ValorAsync("SELECT DEPT FROM PRODUCTOS WHERE ID = @id", ("id", largo.ProductoId))));
        Assert.Equal(7, Convert.ToInt32(await e.ValorAsync("SELECT COUNT(*) FROM DEPARTAMENTOS")));
        Assert.Equal(11L, Convert.ToInt64(await e.ValorAsync("SELECT GEN_ID(GEN_DEPARTAMENTOS_ID, 0) FROM RDB$DATABASE")));
    }

    [FactConFirebird]
    public async Task El_departamento_emparejado_se_renombra_o_se_borra_como_en_eleventa()
    {
        await using var e = await TiendaAsync();
        var cuando = new DateTime(2026, 3, 9, 12, 1, 54);

        var renombrado = await EnvioEleventa.PonerDepartamentoAsync(e.Conexion, Caja, new DepartamentoParaEleventa(6, "Útiles escolares"), cuando);
        var igual = await EnvioEleventa.PonerDepartamentoAsync(e.Conexion, Caja, new DepartamentoParaEleventa(6, "Útiles escolares"), cuando);
        var largo = await Assert.ThrowsAsync<ChoqueConEleventa>(() =>
            EnvioEleventa.PonerDepartamentoAsync(e.Conexion, Caja, new DepartamentoParaEleventa(6, new string('c', 21)), cuando));
        var borrado = await EnvioEleventa.PonerDepartamentoAsync(e.Conexion, Caja, new DepartamentoParaEleventa(5, "Papelería", Activo: false), cuando);

        Assert.Single(renombrado);
        Assert.Empty(igual);
        Assert.Contains("más de 20 letras", largo.Message);
        Assert.Equal("Útiles escolares", await e.ValorAsync("SELECT NOMBRE FROM DEPARTAMENTOS WHERE ID = 6"));
        Assert.Single(borrado);
        var papeleria = (await e.FilasAsync("SELECT NOMBRE, ACTIVO FROM DEPARTAMENTOS WHERE ID = 5")).Single();
        Assert.Equal(("Papelería Eliminado 09/03/2026 12:01:54", "0"), ((string)papeleria["NOMBRE"]!, ((string)papeleria["ACTIVO"]!).Trim()));
        // Sus productos pasan al «- Sin Departamento -», buscado por su nombre.
        Assert.Equal([2, 2], (await e.FilasAsync("SELECT DEPT FROM PRODUCTOS WHERE ID IN (10, 11) ORDER BY ID")).Select(f => Convert.ToInt32(f["DEPT"])));
    }

    [FactConFirebird]
    public async Task Los_cambios_tocan_solo_lo_que_cambio_y_guardan_lo_de_antes()
    {
        await using var e = await TiendaAsync();

        var igual = await EnvioEleventa.PonerProductoAsync(e.Conexion, Caja, Cuaderno());
        var r = await EnvioEleventa.PonerProductoAsync(e.Conexion, Caja, Cuaderno() with
        {
            Nombre = "Cuaderno profesional raya", Departamento = new DepartamentoParaEleventa(null, "Escolar"), Precio = 32.5m, Mayoreo = 28,
        });
        // Sin costo capturado a mano ni mayoreo decidido aquí, los de eleventa no se tocan (aunque el último costo de aquí sea otro: el de
        // eleventa lo deja su recepción de mercancía).
        var sinCosto = await EnvioEleventa.PonerProductoAsync(e.Conexion, Caja, Cuaderno() with
        {
            Nombre = "Cuaderno profesional raya", Departamento = new DepartamentoParaEleventa(6, "Escolar"), Precio = 32.5m, Mayoreo = null, Costo = 25,
        });

        Assert.Empty(igual.Cambios);
        Assert.False(r.Alta);
        // El nombre no se escribe: eleventa conserva el suyo y lo dice, para guardarlo aquí (terminar el puente, sección 1).
        Assert.Equal(3, r.Cambios.Count);
        Assert.DoesNotContain(r.Cambios, c => c.StartsWith("nombre", StringComparison.Ordinal));
        Assert.Equal("Cuaderno profesional", r.Nombre);
        Assert.Empty(sinCosto.Cambios);
        var p = (await e.FilasAsync("SELECT * FROM PRODUCTOS WHERE ID = 10")).Single();
        Assert.Equal(("CUAD-PRO", "Cuaderno profesional", 6), ((string)p["CODIGO"]!, (string)p["DESCRIPCION"]!, Convert.ToInt32(p["DEPT"])));
        Assert.Equal([32.5, 32.5, 30, 28, 28, 30, 18.4],
            new[] { "PVENTA", "PFINAL", "PVENTA_ANTERIOR", "MAYOREO", "PMAYOREOFINAL", "PMAYOREO_ANTERIOR", "PCOSTO" }.Select(c => Math.Round(Convert.ToDouble(p[c]), 2)));
        Assert.Equal(0d, Convert.ToDouble(p["PCOSTO_ANTERIOR"]));

        var costo = await EnvioEleventa.PonerProductoAsync(e.Conexion, Caja, Cuaderno() with
        {
            Nombre = "Cuaderno profesional raya", Departamento = new DepartamentoParaEleventa(6, "Escolar"), Precio = 32.5m, Mayoreo = 28, CostoAMano = 19,
        });
        Assert.Single(costo.Cambios);
        Assert.Equal((19d, 18.4), (Math.Round(Convert.ToDouble(await e.ValorAsync("SELECT PCOSTO FROM PRODUCTOS WHERE ID = 10")), 2),
            Math.Round(Convert.ToDouble(await e.ValorAsync("SELECT PCOSTO_ANTERIOR FROM PRODUCTOS WHERE ID = 10")), 2)));
        // Ni el inventario ni el kardex se tocan al cambiar.
        Assert.Equal(12d, Convert.ToDouble(await e.ValorAsync("SELECT CANTIDAD_ACTUAL FROM INVENTARIO_BALANCES WHERE PRODUCTO_ID = 10")));
        Assert.Equal(0, Convert.ToInt32(await e.ValorAsync("SELECT COUNT(*) FROM INVENTARIO_HISTORIAL")));
    }

    [FactConFirebird]
    public async Task Con_un_codigo_que_aqui_ya_no_tiene_no_se_escribe_nada()
    {
        await using var e = await TiendaAsync();

        var otro = await Assert.ThrowsAsync<ChoqueConEleventa>(() =>
            EnvioEleventa.PonerProductoAsync(e.Conexion, Caja, Cuaderno() with { Codigos = ["CUAD-NUEVO"], Nombre = "Otro nombre", Precio = 31 }));
        var conElDeAlla = await EnvioEleventa.PonerProductoAsync(e.Conexion, Caja, Cuaderno() with { Codigos = ["CUAD-NUEVO", "CUAD-PRO"], Precio = 31 });

        Assert.Contains("CUAD-PRO", otro.Message);
        Assert.Single(conElDeAlla.Cambios);
        Assert.Equal(("CUAD-PRO", "Cuaderno profesional"), ((string)(await e.ValorAsync("SELECT CODIGO FROM PRODUCTOS WHERE ID = 10"))!,
            (string)(await e.ValorAsync("SELECT DESCRIPCION FROM PRODUCTOS WHERE ID = 10"))!));
    }

    [FactConFirebird]
    public async Task Sin_mayoreo_alla_y_sin_mayoreo_aqui_es_lo_mismo()
    {
        await using var e = await TiendaAsync();
        // El cuaderno no tiene mayoreo allá (el mismo menudeo); la goma tampoco (cero).

        var cuaderno = await EnvioEleventa.PonerProductoAsync(e.Conexion, Caja, Cuaderno() with { Mayoreo = 30 });
        var goma = await EnvioEleventa.PonerProductoAsync(e.Conexion, Caja,
            new ProductoParaEleventa(11, ["GOMA-B"], "Goma blanca", new DepartamentoParaEleventa(5, "Papelería"), false, 1, 5, Mayoreo: 5, Costo: null, CostoAMano: null, true, false, Cuando));

        Assert.Empty(cuaderno.Cambios);
        Assert.Empty(goma.Cambios);
        Assert.Equal(0d, Convert.ToDouble(await e.ValorAsync("SELECT PMAYOREOFINAL FROM PRODUCTOS WHERE ID = 11")));
    }

    [FactConFirebird]
    public async Task La_baja_es_como_la_de_eleventa_y_espera_a_la_venta_en_pantalla()
    {
        await using var e = await TiendaAsync();
        // La caja 4 de eleventa tiene el cuaderno en su venta en pantalla.
        await e.EjecutarAsync("INSERT INTO VENTATICKETS (ID, CAJA_ID, CAJERO_ID, NOMBRE, OPERACION_ID, ESTA_ABIERTO) VALUES (500, 4, 7, 'Ticket 1', -1, 't')");
        await e.EjecutarAsync("""
            INSERT INTO VENTATICKETS_ARTICULOS (ID, TICKET_ID, PRODUCTO_CODIGO, PRODUCTO_NOMBRE, CANTIDAD) VALUES (1, 500, 'CUAD-PRO', 'Cuaderno profesional', 1)
            """);
        var baja = Cuaderno() with { DarDeBaja = true };

        // Con existencia, eleventa no deja eliminar: queda por revisar, y no se ajusta solo.
        var conExistencia = await Assert.ThrowsAsync<ChoqueConEleventa>(() => EnvioEleventa.PonerProductoAsync(e.Conexion, Caja, baja));
        Assert.Contains("Ajústala a 0", conExistencia.Message);
        Assert.Equal(12d, Convert.ToDouble(await e.ValorAsync("SELECT CANTIDAD_ACTUAL FROM INVENTARIO_BALANCES WHERE PRODUCTO_ID = 10")));
        Assert.Equal(0, Convert.ToInt32(await e.ValorAsync("SELECT COUNT(*) FROM INVENTARIO_AJUSTES")));
        // Ya en cero (un ajuste en eleventa).
        await e.EjecutarAsync("UPDATE INVENTARIO_BALANCES SET CANTIDAD_ACTUAL = 0 WHERE PRODUCTO_ID = 10");

        var enPantalla = await Assert.ThrowsAsync<ProductoEnUnaVentaAbierta>(() => EnvioEleventa.PonerProductoAsync(e.Conexion, Caja, baja));
        Assert.Contains("caja 4", enPantalla.Message);
        Assert.Null(await e.ValorAsync("SELECT ELIMINADO_EN FROM PRODUCTOS WHERE ID = 10"));

        // La caja cobró: su ticket ya no está abierto.
        await e.EjecutarAsync("UPDATE VENTATICKETS SET ESTA_ABIERTO = 'f' WHERE ID = 500");
        var r = await EnvioEleventa.PonerProductoAsync(e.Conexion, Caja, baja);
        var otra = await EnvioEleventa.PonerProductoAsync(e.Conexion, Caja, baja);

        Assert.True(r.Baja);
        Assert.True(otra.Baja);
        Assert.Empty(otra.Cambios);
        var p = (await e.FilasAsync("SELECT CODIGO, ELIMINADO_EN FROM PRODUCTOS WHERE ID = 10")).Single();
        var codigo = (string)p["CODIGO"]!;
        Assert.Equal(20, codigo.Length);
        Assert.StartsWith("CUAD-PRO-", codigo);
        Assert.Equal(new DateTime(2026, 3, 9, 12, 0, 5), p["ELIMINADO_EN"]);
        // El código quedó libre: otro producto lo puede tomar.
        var nuevo = await EnvioEleventa.PonerProductoAsync(e.Conexion, Caja, Nuevo(codigo: "CUAD-PRO", nombre: "Cuaderno profesional"));
        Assert.NotEqual(10, nuevo.ProductoId);
    }

    [Theory]
    [InlineData("CUAD-PRO", "CUAD-PRO-")]
    [InlineData("750123456789012345", "750123456789012-")]
    public void La_cola_de_la_baja_completa_20(string codigo, string empieza)
    {
        var conCola = EnvioEleventa.ConCola(codigo);

        Assert.Equal(20, conCola.Length);
        Assert.StartsWith(empieza, conCola);
        Assert.NotEqual(conCola, EnvioEleventa.ConCola(codigo));
    }

    [FactConFirebird]
    public async Task Lo_emparejado_que_se_elimino_alla_se_vuelve_a_dar_de_alta_con_su_costo()
    {
        await using var e = await TiendaAsync();
        // Emparejado con el 10, que se eliminó allá: el alta nueva lleva el último costo de aquí, no cero.
        await e.EjecutarAsync("UPDATE PRODUCTOS SET CODIGO = 'CUAD-PRO-X1Y2', ELIMINADO_EN = '2026-03-01 10:00:00' WHERE ID = 10");

        var r = await EnvioEleventa.PonerProductoAsync(e.Conexion, Caja, Cuaderno() with { Costo = 19.5m });

        Assert.True(r.Alta);
        var p = (await e.FilasAsync("SELECT PCOSTO, PORCENTAJE_GANANCIA FROM PRODUCTOS WHERE ID = @id", ("id", r.ProductoId))).Single();
        Assert.Equal(19.5, Convert.ToDouble(p["PCOSTO"]));
        Assert.NotEqual(0m, Convert.ToDecimal(p["PORCENTAJE_GANANCIA"]));
        Assert.Equal(19.5, Convert.ToDouble((await e.FilasAsync("SELECT COSTO_UNITARIO FROM INVENTARIO_RECIBOS_DETALLE WHERE PRODUCTO_ID = @id", ("id", r.ProductoId)))
            .Single()["COSTO_UNITARIO"]));
    }

    [FactConFirebird]
    public async Task El_sin_departamento_de_aqui_es_el_de_eleventa_y_no_se_crea_otro()
    {
        await using var e = await TiendaAsync();
        var deptos = (await e.FilasAsync("SELECT ID FROM DEPARTAMENTOS")).Count;

        var r = await EnvioEleventa.PonerProductoAsync(e.Conexion, Caja, Nuevo(depto: "Sin departamento"));

        Assert.Equal((2, false), (r.Departamento, r.DepartamentoCreado));
        Assert.Equal(deptos, (await e.FilasAsync("SELECT ID FROM DEPARTAMENTOS")).Count);
        Assert.Equal(2, Convert.ToInt32((await e.FilasAsync("SELECT DEPT FROM PRODUCTOS WHERE ID = @id", ("id", r.ProductoId))).Single()["DEPT"]));
    }

    [FactConFirebird]
    public async Task Un_alta_a_granel_que_no_es_por_metro_no_se_manda()
    {
        await using var e = await TiendaAsync();
        var productos = (await e.FilasAsync("SELECT ID FROM PRODUCTOS")).Count;

        foreach (var medida in new[] { 5, 1 })
        {
            var choque = await Assert.ThrowsAsync<ChoqueConEleventa>(() => EnvioEleventa.PonerProductoAsync(e.Conexion, Caja, Nuevo() with { AGranel = true, Medida = medida }));
            Assert.Contains("no se ha observado", choque.Message);
        }
        // Por metro sí (visto el 28).
        Assert.True((await EnvioEleventa.PonerProductoAsync(e.Conexion, Caja, Nuevo() with { AGranel = true, Medida = 3 })).Alta);
        Assert.Equal(productos + 1, (await e.FilasAsync("SELECT ID FROM PRODUCTOS")).Count);
    }

    [FactConFirebird]
    public async Task Los_especiales_de_eleventa_no_se_renombran_ni_se_borran_desde_aqui()
    {
        await using var e = await TiendaAsync();

        // «Productos Comunes» renombrado aquí: allá se queda (las ventas con artículo común lo buscan por su nombre).
        var comunes = await Assert.ThrowsAsync<ChoqueConEleventa>(() => EnvioEleventa.PonerDepartamentoAsync(e.Conexion, Caja, new DepartamentoParaEleventa(9, "Varios"), Cuando));
        Assert.Contains("especial", comunes.Message);
        Assert.Equal(EnvioEleventa.DepartamentoComunes, ((string)(await e.ValorAsync("SELECT NOMBRE FROM DEPARTAMENTOS WHERE ID = 9"))!).Trim());
        // El «Sin departamento» desactivado aquí: el de eleventa sigue activo (de él dependen las bajas y las altas sin departamento).
        await Assert.ThrowsAsync<ChoqueConEleventa>(() => EnvioEleventa.PonerDepartamentoAsync(e.Conexion, Caja,
            new DepartamentoParaEleventa(2, "Sin departamento", Activo: false), Cuando));
        Assert.Equal("1", ((string)(await e.ValorAsync("SELECT ACTIVO FROM DEPARTAMENTOS WHERE ID = 2"))!).Trim());
        // Sin cambio, nada que decir.
        Assert.Empty(await EnvioEleventa.PonerDepartamentoAsync(e.Conexion, Caja, new DepartamentoParaEleventa(9, EnvioEleventa.DepartamentoComunes), Cuando));
    }

    [FactConFirebird]
    public async Task Con_dos_emparejados_usa_el_mas_bajo_que_siga_activo_alla()
    {
        await using var e = await TiendaAsync();

        // El 7 (Arte) se borró allá: el siguiente emparejado, el 6.
        var r = await EnvioEleventa.PonerProductoAsync(e.Conexion, Caja, Nuevo() with { Departamento = new DepartamentoParaEleventa(7, "Escolar", Emparejados: [7, 6]) });

        Assert.Equal((6, false), (r.Departamento, r.DepartamentoCreado));
    }

    [FactConFirebird]
    public async Task Un_departamento_con_activo_vacio_es_activo_para_la_lectura_y_para_el_puente()
    {
        await using var e = await TiendaAsync();
        await e.EjecutarAsync("INSERT INTO DEPARTAMENTOS (ID, NOMBRE, ACTIVO) VALUES (12, 'Regalos', NULL)");

        var leido = await LectorEleventa.LeerCatalogoAsync(e.Conexion);
        var r = await EnvioEleventa.PonerProductoAsync(e.Conexion, Caja, Nuevo(depto: "Regalos"));

        Assert.True(leido.Departamentos.Single(d => d.Id == 12).Activo);
        Assert.Equal((12, false), (r.Departamento, r.DepartamentoCreado));
    }

    [FactConFirebird]
    public async Task Dice_en_cual_departamento_de_alla_actuo()
    {
        await using var e = await TiendaAsync();
        int? enCual = null;

        // El 7 (Arte) se borró allá: se renombra el 6, y eso es lo que se guarda en la bandeja.
        await EnvioEleventa.PonerDepartamentoAsync(e.Conexion, Caja, new DepartamentoParaEleventa(7, "Útiles", Emparejados: [7, 6]), Cuando, enCual: id => enCual = id);

        Assert.Equal(6, enCual);
        Assert.Equal("Útiles", ((string)(await e.ValorAsync("SELECT NOMBRE FROM DEPARTAMENTOS WHERE ID = 6"))!).Trim());
    }
}
