using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Datos;
using PapeleriaPos.Eleventa;
using PapeleriaPos.Herramientas.Eleventa;
using PapeleriaPos.Herramientas.Importacion;
using PapeleriaPos.Nucleo.Catalogo;

namespace PapeleriaPos.Pruebas.Datos;

/// <summary>
/// Las herramientas con la bandeja encendida (revisión del PR #269): importar de eleventa y la lectura del puente escriben en
/// bloque y con SQL directo, y cada fila que dejan queda marcada. La copia que arma el simulador no se lleva la bandeja.
/// </summary>
public partial class BandejaDelCentralTests
{
    private static FilaProducto ProductoDeEleventa(int id, string codigo, string nombre, double precio) =>
        new(id, codigo, nombre, 'U', 1, precio / 2, precio, 0, 2, false);

    private static DatosEleventa DeEleventa(double precioDelLapiz) => new()
    {
        Departamentos = [new(2, "Papelería", true)],
        Productos = [ProductoDeEleventa(1, "A1", "Goma de prueba", 15), ProductoDeEleventa(2, "B2", "Lápiz de prueba", precioDelLapiz)],
        Existencias = [new(1, 50), new(2, 80)],
    };

    [Fact]
    public async Task Con_la_bandeja_encendida_importar_de_eleventa_y_la_lectura_del_puente_marcan_cada_fila()
    {
        // Lo que la base ya traía al crearla (los permisos, los exhibidores) se escribió con la bandeja apagada: sin marca.
        await using var importada = await BaseEnMemoria.CrearAsync();
        List<string> deAntes;
        await using (var db = importada.Contexto())
        {
            deAntes = await SinMarcaAsync(db);
            await BandejaDelCentral.AplicarAsync(db, encendida: true);
            await GuardadoLote.GuardarAsync(ImportadorEleventa.Importar(DeEleventa(6)), db);
        }
        await using (var db = importada.Contexto())
        {
            Assert.Equal(deAntes, await SinMarcaAsync(db));
            Assert.Contains(await db.PorSubir.Select(p => p.Tabla).Distinct().ToListAsync(), t => t == "Variantes");
        }
        long antes;
        await using (var db = importada.Contexto())
            antes = await db.PorSubir.MaxAsync(p => p.Cambio);

        // La lectura del puente cambia el precio del lápiz: su precio vuelve a marcarse, con un número mayor.
        await using (var db = importada.Contexto())
            Assert.True((await SincronizacionEleventa.AplicarAsync(db, DeEleventa(7), importada.Reloj.GetUtcNow().UtcDateTime)).HuboCambios);
        await using (var db = importada.Contexto())
        {
            Assert.Equal(deAntes, await SinMarcaAsync(db));
            Assert.Contains(await db.PorSubir.Where(p => p.Cambio > antes).Select(p => p.Tabla).ToListAsync(), t => t == "Precios");
        }
    }

    /// <summary>Las filas de las tablas que viajan que no tienen su marca en la bandeja (<c>Tabla.llave</c>).</summary>
    private static async Task<List<string>> SinMarcaAsync(PosDbContext db)
    {
        var sinMarca = new List<string>();
        foreach (var entidad in db.Model.GetEntityTypes().Where(e => LoQueSubeAlCentral.Viaja(e.ClrType)))
        {
            var tabla = entidad.GetTableName()!;
            var llave = string.Join(", ", entidad.FindPrimaryKey()!.Properties.Select(p => $"\"{p.GetColumnName()}\""));
            var sql = $"SELECT count(*) AS \"Value\" FROM \"{tabla}\" WHERE json_array({llave}) NOT IN (SELECT \"Llave\" FROM \"PorSubir\" WHERE \"Tabla\" = '{tabla}')";
            var cuantas = await db.Database.SqlQueryRaw<long>(sql).SingleAsync();
            if (cuantas > 0)
                sinMarca.Add($"{tabla} ({cuantas})");
        }
        return sinMarca;
    }

    [Fact]
    public async Task La_copia_del_simulador_no_se_lleva_la_bandeja()
    {
        await EncenderAsync();
        await using (var db = _base.Contexto())
        {
            db.Marcas.Add(new Marca { Nombre = "Pelikan" });
            await db.SaveChangesAsync();
        }
        await using var copia = new SqliteConnection("Data Source=:memory:");
        copia.Open();
        await using (var db = _base.Contexto())
            ((SqliteConnection)db.Database.GetDbConnection()).BackupDatabase(copia);

        BandejaDelCentral.QuitarDeUnaCopia(copia);

        await using var cuenta = copia.CreateCommand();
        cuenta.CommandText = "SELECT (SELECT count(*) FROM sqlite_master WHERE type = 'trigger' AND name LIKE 'PorSubir%') + (SELECT count(*) FROM PorSubir)";
        Assert.Equal(0L, (long)(await cuenta.ExecuteScalarAsync())!);
        // La de la tienda sigue igual.
        await using (var db = _base.Contexto())
        {
            Assert.Equal(BandejaDelCentral.Disparadores(db.Model), await BandejaDelCentral.EnLaBaseAsync(db));
            Assert.NotEmpty(await db.PorSubir.ToListAsync());
        }
    }
}
