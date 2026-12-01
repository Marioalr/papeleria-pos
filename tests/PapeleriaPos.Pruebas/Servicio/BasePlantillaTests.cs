using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using PapeleriaPos.Datos;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// La plantilla que copian las pruebas del servicio (<see cref="BasePlantilla"/>) es la base que deja una migración desde cero,
/// sin nada que sea de cada base, y preparar una base ya al día no toma el candado de las migraciones (#289).
/// </summary>
public sealed class BasePlantillaTests : IDisposable
{
    private readonly string _copia = Path.Combine(Path.GetTempPath(), $"pos-plantilla-prueba-{Guid.NewGuid():N}.db");
    private readonly string _nueva = Path.Combine(Path.GetTempPath(), $"pos-plantilla-nueva-{Guid.NewGuid():N}.db");

    public void Dispose()
    {
        ArchivosDePrueba.BorrarBase(_copia);
        ArchivosDePrueba.BorrarBase(_nueva);
    }

    private static PosDbContext Abrir(string ruta, params IInterceptor[] interceptores) =>
        new(new DbContextOptionsBuilder<PosDbContext>().UseSqlite($"Data Source={ruta};Pooling=False").AddInterceptors(interceptores).Options);

    /// <summary>Todo lo que define la base (tablas, índices, disparadores) y las migraciones que se anotó.</summary>
    private static async Task<(List<string> Esquema, List<string> Migraciones)> DescribirAsync(PosDbContext db) =>
        (await db.Database.SqlQueryRaw<string>(
                "SELECT \"type\" || ' ' || \"name\" || ': ' || IFNULL(\"sql\", '') AS \"Value\" FROM \"sqlite_master\" ORDER BY \"type\", \"name\"")
            .ToListAsync(),
         (await db.Database.GetAppliedMigrationsAsync()).ToList());

    /// <summary>Cada fila de cada tabla (con todas sus columnas, como texto), en orden: para comparar dos bases.</summary>
    private static async Task<List<string>> FilasAsync(PosDbContext db)
    {
        var conexion = db.Database.GetDbConnection();
        await db.Database.OpenConnectionAsync();
        var tablas = new List<string>();
        await using (var comando = conexion.CreateCommand())
        {
            comando.CommandText = "SELECT \"name\" FROM \"sqlite_master\" WHERE \"type\" = 'table' ORDER BY \"name\"";
            await using var lector = await comando.ExecuteReaderAsync();
            while (await lector.ReadAsync())
                tablas.Add(lector.GetString(0));
        }
        var filas = new List<string>();
        foreach (var tabla in tablas)
        {
            await using var comando = conexion.CreateCommand();
            comando.CommandText = $"SELECT * FROM \"{tabla.Replace("\"", "\"\"")}\"";
            await using var lector = await comando.ExecuteReaderAsync();
            var deLaTabla = new List<string>();
            while (await lector.ReadAsync())
                deLaTabla.Add(tabla + ": " + string.Join(" | ", Enumerable.Range(0, lector.FieldCount).Select(i => Convert.ToString(lector.GetValue(i)))));
            filas.AddRange(deLaTabla.Order(StringComparer.Ordinal));
        }
        return filas;
    }

    [Fact]
    public async Task La_plantilla_es_la_base_migrada_desde_cero()
    {
        await BasePlantilla.CopiarAAsync(_copia);
        await using var copia = Abrir(_copia);
        await using var nueva = Abrir(_nueva);
        await nueva.Database.MigrateAsync();

        // Tal como sale de la plantilla: lo mismo que solo migrar, fila por fila.
        Assert.Equal(await FilasAsync(nueva), await FilasAsync(copia));

        await BaseDeDatos.PrepararAsync(copia);
        await BaseDeDatos.PrepararAsync(nueva);
        var (esquemaCopia, migracionesCopia) = await DescribirAsync(copia);
        var (esquemaNueva, migracionesNueva) = await DescribirAsync(nueva);

        Assert.Empty(await copia.Database.GetPendingMigrationsAsync());
        Assert.Equal(migracionesNueva, migracionesCopia);
        Assert.Equal(esquemaNueva, esquemaCopia);
    }

    /// <summary>
    /// La plantilla no trae nada que sea de cada base (revisión del #289): sin identidad de la instalación, sin secuencias, sin
    /// permisos ni marcas. Cada copia los genera al prepararse, y dos copias no comparten los Id de sus permisos.
    /// </summary>
    [Fact]
    public async Task La_plantilla_no_trae_lo_que_es_de_cada_base()
    {
        await BasePlantilla.CopiarAAsync(_copia);
        await BasePlantilla.CopiarAAsync(_nueva);
        await using var una = Abrir(_copia);
        await using var otra = Abrir(_nueva);

        Assert.False(await una.Instalacion.AnyAsync());
        Assert.False(await una.Secuencias.AnyAsync());
        Assert.False(await una.PermisosUsuario.AnyAsync());
        Assert.False(await una.PorSubir.AnyAsync());

        await BaseDeDatos.PrepararAsync(una);
        await BaseDeDatos.PrepararAsync(otra);
        var deUna = await una.PermisosUsuario.Select(p => p.Id).ToListAsync();
        var deOtra = await otra.PermisosUsuario.Select(p => p.Id).ToListAsync();
        Assert.NotEmpty(deUna);
        Assert.Empty(deUna.Intersect(deOtra));
    }

    /// <summary>Todo lo que manda a la base: EF toma su candado con un INSERT que lee «changes()» (lector) y lo suelta con DELETE.</summary>
    private sealed class Comandos : DbCommandInterceptor
    {
        public List<string> Enviados { get; } = [];

        public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
        {
            Enviados.Add(command.CommandText);
            return result;
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            Enviados.Add(command.CommandText);
            return ValueTask.FromResult(result);
        }

        public override InterceptionResult<int> NonQueryExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<int> result)
        {
            Enviados.Add(command.CommandText);
            return result;
        }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            Enviados.Add(command.CommandText);
            return ValueTask.FromResult(result);
        }

        public override InterceptionResult<object> ScalarExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<object> result)
        {
            Enviados.Add(command.CommandText);
            return result;
        }

        public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<object> result, CancellationToken cancellationToken = default)
        {
            Enviados.Add(command.CommandText);
            return ValueTask.FromResult(result);
        }
    }

    [Fact]
    public async Task Preparar_una_base_al_dia_no_toma_el_candado_de_las_migraciones()
    {
        await BasePlantilla.CopiarAAsync(_copia);
        await using (var primera = Abrir(_copia))
            await BaseDeDatos.PrepararAsync(primera);
        var comandos = new Comandos();
        await using var db = Abrir(_copia, comandos);

        await BaseDeDatos.PrepararAsync(db);

        Assert.NotEmpty(comandos.Enviados);
        Assert.DoesNotContain(comandos.Enviados, c => c.Contains("__EFMigrationsLock", StringComparison.Ordinal));
    }
}
