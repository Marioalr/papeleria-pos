using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Eleventa;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Ventas;
using PapeleriaPos.Pruebas.Datos;

namespace PapeleriaPos.Pruebas.Eleventa;

/// <summary>
/// El alta que se reintenta, contra el Firebird de prueba (terminar el puente, sección 3.1, G4 y N1 b): desde su primer intento lleva fijos
/// su nombre, su código y su hora, que es la de su recibo «Alta inicial». Un reintento cuyo primer intento no insertó escribe el recibo con
/// esa hora; uno después de una inserción de verdad encuentra el producto y no escribe otro recibo, aunque entre los dos intentos se le
/// agregue un código de fábrica y se renombre aquí. Lo arma <see cref="CatalogoParaEleventa.ArmarAsync"/> y lo escribe el puente. Un alta que
/// encuentra allá el producto sin su marca resultó un cambio (sección 3.2, M6): con el «Interruptor con eleventa» apagado solo se empareja, y
/// prendido o terminando de mandar se escribe; el suyo, con su marca, se pone al día en cualquier estado. Los datos son inventados.
/// </summary>
public sealed class AltaFijaEnEleventaTests
{
    private static readonly CajaEnEleventa Caja = new(CajaId: 4, CajeroId: 7, Ip: "10.0.0.20");

    /// <summary>La hora del primer intento; el reintento va horas después.</summary>
    private static readonly DateTime PrimerIntentoUtc = new(2026, 12, 11, 15, 30, 42, DateTimeKind.Utc);

    private static async Task<EleventaDePrueba> EleventaAsync()
    {
        var e = await EleventaDePrueba.CrearAsync();
        await e.EjecutarAsync("INSERT INTO CAJAS (ID, NOMBRE, ULTIMA_IP) VALUES (4, 'Caja 2', '10.0.0.19')");
        await e.EjecutarAsync("INSERT INTO USUARIOS (ID, NOMBRE_COMPLETO, USUARIO) VALUES (7, 'Ana Ruiz', 'cajera2')");
        await e.EjecutarAsync("INSERT INTO DEPARTAMENTOS (ID, NOMBRE) VALUES (2, '- Sin Departamento -')");
        await e.EjecutarAsync("INSERT INTO DEPARTAMENTOS (ID, NOMBRE) VALUES (5, 'Escritura')");
        return e;
    }

    /// <summary>
    /// El POS con la pluma azul solo aquí, con su precio, y su primer intento de alta ya fijado, como lo deja el puente antes de abrir la
    /// transacción de Firebird.
    /// </summary>
    private static async Task<(BaseEnMemoria Pos, CatalogoMinimo Catalogo)> PosAsync()
    {
        var b = await BaseEnMemoria.CrearAsync();
        var c = new CatalogoMinimo();
        await using var db = b.Contexto();
        c.Agregar(db);
        db.Precios.Add(new Precio { VarianteId = c.Azul.Id, PrecioCentavos = 1200 });
        await db.SaveChangesAsync();
        var alta = (await CatalogoParaEleventa.ArmarAsync(db, c.Azul.Id, PrimerIntentoUtc)).Producto!;
        await CatalogoParaEleventa.FijarElAltaAsync(db, c.Azul.Id, alta, PrimerIntentoUtc);
        return (b, c);
    }

    [FactConFirebird]
    public async Task Un_alta_reintentada_cuyo_primer_intento_no_inserto_escribe_su_recibo_con_la_hora_fija()
    {
        await using var e = await EleventaAsync();
        var (b, c) = await PosAsync();
        await using var _ = b;
        await using var db = b.Contexto();

        // El primer intento no llegó a insertar (se cortó la red antes): horas después, el reintento.
        var reintento = (await CatalogoParaEleventa.ArmarAsync(db, c.Azul.Id, PrimerIntentoUtc.AddHours(3))).Producto!;
        var r = await EnvioEleventa.PonerProductoAsync(e.Conexion, Caja, reintento);

        Assert.True(r.Alta);
        var hora = HoraMexico.ALocal(PrimerIntentoUtc);
        var recibo = await e.ValorAsync("""
            SELECT r.RECIBIDO_EN FROM INVENTARIO_RECIBOS r JOIN INVENTARIO_RECIBOS_DETALLE d ON d.INVENTARIO_RECIBO_ID = r.ID WHERE d.PRODUCTO_ID = @p
            """, ("p", r.ProductoId));
        Assert.Equal(hora, Convert.ToDateTime(recibo));
        Assert.Equal(hora, Convert.ToDateTime(await e.ValorAsync("SELECT CUANDO_FUE FROM INVENTARIO_HISTORIAL WHERE PRODUCTO_ID = @p", ("p", r.ProductoId))));
        var producto = (await e.FilasAsync("SELECT CODIGO, DESCRIPCION FROM PRODUCTOS WHERE ID = @p", ("p", r.ProductoId))).Single();
        Assert.Equal(("7501234567890", "Pluma punto fino Azul"), (((string)producto["CODIGO"]!).Trim(), ((string)producto["DESCRIPCION"]!).Trim()));
    }

    [FactConFirebird]
    public async Task Un_reintento_despues_de_una_insercion_de_verdad_encuentra_el_producto_y_no_escribe_otro_recibo()
    {
        await using var e = await EleventaAsync();
        var (b, c) = await PosAsync();
        await using var _ = b;
        await using var db = b.Contexto();
        // El primer intento sí insertó, pero la respuesta no llegó: aquí sigue sin su número de eleventa.
        var primero = (await CatalogoParaEleventa.ArmarAsync(db, c.Azul.Id, PrimerIntentoUtc)).Producto!;
        var insertado = await EnvioEleventa.PonerProductoAsync(e.Conexion, Caja, primero);
        // Entre los dos intentos le agregan un código de fábrica que va antes por orden, y la renombran aquí.
        db.CodigosBarras.Add(new CodigoBarras { Codigo = "7500000000017", Origen = OrigenCodigo.Fabrica, PresentacionId = c.Pieza.Id });
        (await db.Productos.SingleAsync(p => p.Id == c.Pluma.Id)).Nombre = "Pluma fina";
        await db.SaveChangesAsync();

        // Y le suben el precio aquí. El interruptor está apagado: aun así es su alta, y se pone al día (M6 no la toca).
        (await db.Precios.SingleAsync(p => p.VarianteId == c.Azul.Id)).PrecioCentavos = 1300;
        await db.SaveChangesAsync();

        var reintento = (await CatalogoParaEleventa.ArmarAsync(db, c.Azul.Id, PrimerIntentoUtc.AddHours(3))).Producto! with { SoloEmparejar = true };
        var r = await EnvioEleventa.PonerProductoAsync(e.Conexion, Caja, reintento);

        // Lo encuentra por su código y su nombre fijos, con su marca (su «Alta inicial» con la hora fija y la caja): es el suyo, y no se escribe
        // otro producto ni otro recibo.
        Assert.Equal((insertado.ProductoId, true), (r.ProductoId, r.Alta));
        Assert.Equal(13d, Convert.ToDouble(await e.ValorAsync("SELECT PFINAL FROM PRODUCTOS WHERE ID = @p", ("p", r.ProductoId))));
        Assert.Equal(1, Convert.ToInt32(await e.ValorAsync("SELECT COUNT(*) FROM PRODUCTOS WHERE DESCRIPCION = 'Pluma punto fino Azul'")));
        Assert.Equal(0, Convert.ToInt32(await e.ValorAsync("SELECT COUNT(*) FROM PRODUCTOS WHERE CODIGO = '7500000000017'")));
        Assert.Equal(1, Convert.ToInt32(await e.ValorAsync("SELECT COUNT(*) FROM INVENTARIO_RECIBOS_DETALLE WHERE PRODUCTO_ID = @p", ("p", r.ProductoId))));
        Assert.Equal(1, Convert.ToInt32(await e.ValorAsync("SELECT COUNT(*) FROM INVENTARIO_HISTORIAL WHERE PRODUCTO_ID = @p", ("p", r.ProductoId))));
    }

    [FactConFirebird]
    public Task Un_alta_que_encuentra_alla_el_producto_sin_su_marca_con_el_interruptor_apagado_solo_se_empareja() => YaEstabaAllaAsync(apagado: true);

    [FactConFirebird]
    public Task Un_alta_que_encuentra_alla_el_producto_sin_su_marca_con_el_interruptor_prendido_se_escribe_como_un_cambio() =>
        YaEstabaAllaAsync(apagado: false);

    private static async Task YaEstabaAllaAsync(bool apagado)
    {
        await using var e = await EleventaAsync();
        var (b, c) = await PosAsync();
        await using var _ = b;
        await using var db = b.Contexto();
        // Alguien lo dio de alta en eleventa a mano, con el mismo código y el mismo nombre, a $15 y en «Escritura»: sin el recibo de esta alta.
        await e.ProductoAsync(77, "7501234567890", "Pluma punto fino Azul", depto: 5, costo: 6, precio: 15, existencia: 4);

        var reintento = (await CatalogoParaEleventa.ArmarAsync(db, c.Azul.Id, PrimerIntentoUtc.AddHours(3))).Producto! with { SoloEmparejar = apagado };
        var r = await EnvioEleventa.PonerProductoAsync(e.Conexion, Caja, reintento);

        // Se empareja con el de allá, sin otro producto ni recibo, y no es un alta.
        Assert.Equal((77, false), (r.ProductoId, r.Alta));
        Assert.Equal(1, Convert.ToInt32(await e.ValorAsync("SELECT COUNT(*) FROM PRODUCTOS WHERE CODIGO = '7501234567890'")));
        Assert.Equal(0, Convert.ToInt32(await e.ValorAsync("SELECT COUNT(*) FROM INVENTARIO_RECIBOS_DETALLE WHERE PRODUCTO_ID = 77")));
        var fila = (await e.FilasAsync("SELECT PFINAL, DEPT FROM PRODUCTOS WHERE ID = 77")).Single();
        // Apagado, allá no se cambia nada; prendido (o terminando de mandar), se escribe como cualquier cambio: el precio, no el departamento.
        Assert.Equal(apagado ? (15d, 5) : (12d, 5), (Convert.ToDouble(fila["PFINAL"]), Convert.ToInt32(fila["DEPT"])));
        Assert.Equal(apagado, r.Cambios.Count == 0);
    }
}
