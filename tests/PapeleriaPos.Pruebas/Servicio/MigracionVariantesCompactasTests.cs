using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using PapeleriaPos.Datos;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Configuracion;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Servicio;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// La migración de «Modo compacto de las variantes» (docs/propuestas/variantes-compactas.md): una columna en la configuración de la
/// tienda, que llega apagada. Una tienda que actualiza pasa por el respaldo de antes de migrar (auditoría 2, A12-02) y no pierde nada de
/// su configuración; regresar a la versión de antes (su <c>Down</c>, un <c>DROP COLUMN</c> de SQLite) tampoco.
/// </summary>
public sealed class MigracionVariantesCompactasTests : IDisposable
{
    private readonly string _carpeta = Directory.CreateTempSubdirectory("pos-migrar-compactas-").FullName;

    private string Cadena => $"Data Source={Path.Combine(_carpeta, "pos.db")};Pooling=False";
    private string CarpetaRespaldos => Path.Combine(_carpeta, "respaldos");

    public void Dispose() => ArchivosDePrueba.BorrarCarpeta(_carpeta);

    private const string LaMigracion = "_VariantesCompactas";

    private async Task<bool> TieneLaColumnaAsync(PosDbContext db) =>
        (await db.Database.SqlQueryRaw<long>("SELECT COUNT(*) AS \"Value\" FROM pragma_table_info('ConfiguracionesSucursal') WHERE name = 'VariantesCompactas'")
            .ToListAsync()).Single() > 0;

    [Fact]
    public async Task Actualizar_pasa_por_el_respaldo_y_la_configuracion_de_la_tienda_se_queda_con_el_modo_apagado()
    {
        // Una tienda con su configuración (5 fichas, su nombre), en la versión de antes: sin la columna.
        var sucursal = new Sucursal { Clave = "PRU", Nombre = "Sucursal de prueba" };
        await using (var db = new PosDbContext(BaseDeDatos.Opciones(Cadena)))
        {
            await db.Database.MigrateAsync();
            db.Add(sucursal);
            db.Add(new ConfiguracionSucursal { SucursalId = sucursal.Id, FichasEnEspera = 5, NombreTienda = "Papelería de prueba", VariantesCompactas = true });
            await db.SaveChangesAsync();
            var migraciones = db.Database.GetMigrations().ToList();
            var anterior = migraciones[migraciones.FindIndex(m => m.EndsWith(LaMigracion, StringComparison.Ordinal)) - 1];
            await db.GetService<IMigrator>().MigrateAsync(anterior);
            Assert.False(await TieneLaColumnaAsync(db));
            Assert.Equal([5L], await db.Database.SqlQueryRaw<long>("SELECT \"FichasEnEspera\" AS \"Value\" FROM \"ConfiguracionesSucursal\"").ToListAsync());
        }

        // El arranque de la versión nueva: respaldo de antes de migrar y la migración.
        var revision = new RevisionAlArrancar(Cadena, CarpetaRespaldos, new RevisionRapidaSqlite(), new RegistroDePrueba<RevisionAlArrancar>());
        revision.Revisar();
        await using (var db = new PosDbContext(BaseDeDatos.Opciones(Cadena)))
            await revision.PrepararAsync(db);

        var respaldo = Assert.Single(Respaldos.Listar(CarpetaRespaldos));
        Assert.Equal(TipoRespaldo.AntesDeMigrar, respaldo.Tipo);
        await using (var copia = new PosDbContext(BaseDeDatos.Opciones($"Data Source={Path.Combine(CarpetaRespaldos, respaldo.Archivo)};Pooling=False")))
        {
            Assert.Contains(await copia.Database.GetPendingMigrationsAsync(), m => m.EndsWith(LaMigracion, StringComparison.Ordinal));
            Assert.False(await TieneLaColumnaAsync(copia));
        }
        await using (var db = new PosDbContext(BaseDeDatos.Opciones(Cadena)))
        {
            Assert.Empty(await db.Database.GetPendingMigrationsAsync());
            var configuracion = await db.ConfiguracionesSucursal.AsNoTracking().SingleAsync();
            Assert.Equal((5, "Papelería de prueba", false), (configuracion.FichasEnEspera, configuracion.NombreTienda, configuracion.VariantesCompactas));
        }
    }
}
