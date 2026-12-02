using FirebirdSql.Data.FirebirdClient;
using PapeleriaPos.Eleventa;
using PapeleriaPos.Pruebas.Eleventa;
using PapeleriaPos.Servicio;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// Qué cuenta como un rechazo de eleventa para dejar algo del catálogo por revisar (<see cref="EnvioVentasEleventa.RechazosDelCatalogo"/>):
/// solo lo que eleventa contesta que no. La configuración (la clave de Firebird cambiada, la base que se movió), la espera de un turno, la
/// red, el tiempo y un choque de candados no: si contaran, unos minutos así dejarían por revisar cientos de la primera pasada. Las fallas
/// de Firebird son de verdad (con la base de prueba).
/// </summary>
public sealed class RechazosDelCatalogoTests
{
    [Fact]
    public void La_red_el_tiempo_y_la_espera_de_un_turno_no_son_rechazos()
    {
        Assert.False(EnvioVentasEleventa.EsRechazoDelCatalogo(new TimeoutException()));
        Assert.False(EnvioVentasEleventa.EsRechazoDelCatalogo(new IOException("se cortó")));
        Assert.False(EnvioVentasEleventa.EsRechazoDelCatalogo(new System.Net.Sockets.SocketException()));
        Assert.False(EnvioVentasEleventa.EsRechazoDelCatalogo(new InvalidOperationException(CorteEnElPiloto.AbreLaCajaEnEleventa)));
        // Un intento que buscaba lo de antes (por su marca) tampoco.
        Assert.False(EnvioVentasEleventa.EsRechazoDelCatalogo(new InvalidOperationException("otra cosa"), buscando: true));
        Assert.True(EnvioVentasEleventa.EsRechazoDelCatalogo(new InvalidOperationException("otra cosa")));
    }

    [FactConFirebird]
    public async Task La_clave_mala_la_base_que_no_esta_y_un_choque_de_candados_no_son_rechazos()
    {
        await using var e = await EleventaDePrueba.CrearAsync();
        await e.ProductoAsync(10, "CUAD-PRO", "Cuaderno profesional", depto: 5, costo: 18.4, precio: 30, existencia: 12);

        var clave = await Assert.ThrowsAsync<FbException>(() => AbrirAsync(e.Servidor with { Clave = "no-es-la-clave" }));
        Assert.False(EnvioVentasEleventa.EsRechazoDelCatalogo(clave));
        var sinBase = await Assert.ThrowsAsync<FbException>(() => AbrirAsync(e.Servidor with { Base = e.Servidor.Base + ".no-esta" }));
        Assert.False(EnvioVentasEleventa.EsRechazoDelCatalogo(sinBase));

        // Dos escrituras al mismo producto, la segunda sin esperar: choque de candados.
        await using var una = new FbConnection(e.Servidor.Cadena());
        await una.OpenAsync();
        await using var primera = await una.BeginTransactionAsync();
        await using (var cambio = new FbCommand("UPDATE PRODUCTOS SET PVENTA = 31 WHERE ID = 10", una, primera))
            await cambio.ExecuteNonQueryAsync();
        await using var otra = new FbConnection(e.Servidor.Cadena());
        await otra.OpenAsync();
        await using var segunda = await otra.BeginTransactionAsync(new FbTransactionOptions
        {
            TransactionBehavior = FbTransactionBehavior.Write | FbTransactionBehavior.Concurrency | FbTransactionBehavior.NoWait,
        });
        await using var choca = new FbCommand("UPDATE PRODUCTOS SET PVENTA = 32 WHERE ID = 10", otra, segunda);
        var candados = await Assert.ThrowsAsync<FbException>(() => choca.ExecuteNonQueryAsync());
        Assert.False(EnvioVentasEleventa.EsRechazoDelCatalogo(candados));

        // Lo que eleventa sí rechaza (una restricción de su base): sí.
        await primera.RollbackAsync();
        await e.EjecutarAsync("ALTER TABLE PRODUCTOS ADD CONSTRAINT CK_DE_LA_PRUEBA CHECK (CODIGO <> 'RECHAZO-1')");
        var rechazo = await Assert.ThrowsAsync<FbException>(() => e.EjecutarAsync("UPDATE PRODUCTOS SET CODIGO = 'RECHAZO-1' WHERE ID = 10"));
        Assert.True(EnvioVentasEleventa.EsRechazoDelCatalogo(rechazo));
    }

    private static async Task AbrirAsync(ServidorEleventa servidor)
    {
        await using var conexion = new FbConnection(servidor.Cadena());
        await conexion.OpenAsync();
    }

    [FactConFirebird]
    public async Task La_base_en_mantenimiento_no_es_un_rechazo()
    {
        await using var e = await EleventaDePrueba.CrearAsync();
        var cadena = new FbConnectionStringBuilder(e.Servidor.Cadena());
        await e.Conexion.CloseAsync();
        FbConnection.ClearAllPools();
        var servicios = new FirebirdSql.Data.Services.FbConfiguration(new FbConnectionStringBuilder
        {
            DataSource = cadena.DataSource, Port = cadena.Port, Database = cadena.Database, UserID = cadena.UserID, Password = cadena.Password,
        }.ToString());
        // Apagada del todo (ni SYSDBA entra), como al darle mantenimiento con gfix.
        servicios.DatabaseShutdown2(FirebirdSql.Data.Services.FbShutdownOnlineMode.Full, FirebirdSql.Data.Services.FbShutdownType.ForceShutdown, 0);
        try
        {
            var apagada = await Assert.ThrowsAsync<FbException>(() => AbrirAsync(e.Servidor));
            // No es de configuración (usuario, clave o ruta): es la regla de la base no disponible la que la deja fuera.
            Assert.False(LectorEleventa.EsDeConfiguracion(apagada));
            Assert.False(EnvioVentasEleventa.EsRechazoDelCatalogo(apagada));
        }
        finally
        {
            servicios.DatabaseOnline2(FirebirdSql.Data.Services.FbShutdownOnlineMode.Normal);
        }
    }
}
