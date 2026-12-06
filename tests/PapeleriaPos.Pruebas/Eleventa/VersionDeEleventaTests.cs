using PapeleriaPos.Eleventa;

namespace PapeleriaPos.Pruebas.Eleventa;

/// <summary>
/// El puente solo escribe en una versión de la base de eleventa en la que se probó (auditoría 2, A11-54), contra el Firebird de prueba: con
/// otra versión no escribe nada (ni el ticket, ni la existencia, ni el turno) y la lectura la ve.
/// </summary>
public sealed class VersionDeEleventaTests
{
    private static readonly CajaEnEleventa Caja = new(CajaId: 4, CajeroId: 7) { Versiones = VersionDeEleventa.Probadas };

    private static async Task<EleventaDePrueba> TiendaAsync()
    {
        var e = await EleventaDePrueba.CrearAsync();
        await e.EjecutarAsync("INSERT INTO CAJAS (ID, NOMBRE, ULTIMA_IP) VALUES (4, 'Caja 2', '10.0.0.19')");
        await e.EjecutarAsync("INSERT INTO USUARIOS (ID, NOMBRE_COMPLETO, USUARIO) VALUES (7, 'Ana Ruiz', 'cajera2')");
        await e.EjecutarAsync("INSERT INTO DEPARTAMENTOS (ID, NOMBRE) VALUES (5, 'Papelería')");
        await e.ProductoAsync(10, "CUAD-PRO", "Cuaderno profesional", depto: 5, costo: 18, precio: 30, existencia: 12);
        return e;
    }

    private static VentaParaEleventa Venta(DateTime cobrada) =>
        new(cobrada.AddMinutes(-1), cobrada, PagoCon: 100, new TurnoParaEleventa(cobrada.Date.AddHours(8), 500), [new ArticuloParaEleventa(10, "Cuaderno", 1, 30)]);

    [FactConFirebird]
    public async Task En_una_version_que_no_se_probo_no_escribe_nada_y_en_la_probada_si()
    {
        await using var e = await TiendaAsync();
        await e.EjecutarAsync("UPDATE SCHEMA_INFO SET VERSION_DB = 217");

        var otra = await Assert.ThrowsAsync<EleventaDeOtraVersion>(() => EnvioEleventa.MandarAsync(e.Conexion, Caja, Venta(new DateTime(2026, 3, 9, 10, 0, 0))));

        Assert.Equal(217, otra.Version);
        Assert.StartsWith("Eleventa tiene la versión 217 de su base y el puente solo se probó con la 216: no se le manda nada", otra.Message);
        Assert.Equal(0, Convert.ToInt32(await e.ValorAsync("SELECT COUNT(*) FROM VENTATICKETS")));
        Assert.Equal(0, Convert.ToInt32(await e.ValorAsync("SELECT COUNT(*) FROM TURNOS")));
        Assert.Equal(12, Convert.ToDouble(await e.ValorAsync("SELECT CANTIDAD_ACTUAL FROM INVENTARIO_BALANCES WHERE PRODUCTO_ID = 10")), 3);
        // Las herramientas (sin versiones que revisar) escriben como siempre; el servicio, en cuanto la versión se prueba.
        await e.EjecutarAsync("UPDATE SCHEMA_INFO SET VERSION_DB = 216");
        Assert.False((await EnvioEleventa.MandarAsync(e.Conexion, Caja, Venta(new DateTime(2026, 3, 9, 10, 5, 0)))).YaEstaba);
        Assert.Equal(11, Convert.ToDouble(await e.ValorAsync("SELECT CANTIDAD_ACTUAL FROM INVENTARIO_BALANCES WHERE PRODUCTO_ID = 10")), 3);
    }

    [FactConFirebird]
    public async Task Sin_la_tabla_de_la_version_tampoco_escribe_y_la_lectura_sigue()
    {
        await using var e = await TiendaAsync();
        await e.EjecutarAsync("DROP TABLE SCHEMA_INFO");

        var sinVersion = await Assert.ThrowsAsync<EleventaDeOtraVersion>(() => EnvioEleventa.MandarAsync(e.Conexion, Caja, Venta(new DateTime(2026, 3, 9, 10, 0, 0))));
        var leido = await LectorEleventa.LeerCatalogoAsync(e.Conexion);

        Assert.Null(sinVersion.Version);
        Assert.StartsWith("No se pudo leer la versión de la base de eleventa", sinVersion.Message);
        Assert.Null(leido.VersionDeLaBase);
        Assert.Single(leido.Productos);
    }

    [FactConFirebird]
    public async Task La_lectura_trae_la_version_de_la_base()
    {
        await using var e = await TiendaAsync();
        Assert.Equal(VersionDeEleventa.DeLaTienda, (await LectorEleventa.LeerCatalogoAsync(e.Conexion)).VersionDeLaBase);
        await e.EjecutarAsync("UPDATE SCHEMA_INFO SET VERSION_DB = 230");
        Assert.Equal(230, (await LectorEleventa.LeerCatalogoAsync(e.Conexion)).VersionDeLaBase);
    }
}
