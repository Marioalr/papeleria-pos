using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using PapeleriaPos.Datos;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// La plantilla que copian las pruebas del servicio (<see cref="BasePlantilla"/>) es la base que deja una migración desde cero,
/// y preparar una base ya al día no escribe (#289).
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

    [Fact]
    public async Task La_plantilla_es_la_base_migrada_desde_cero()
    {
        await BasePlantilla.CopiarAAsync(_copia);
        await using var copia = Abrir(_copia);
        await BaseDeDatos.PrepararAsync(copia);
        await using var nueva = Abrir(_nueva);
        await BaseDeDatos.PrepararAsync(nueva);

        var (esquemaCopia, migracionesCopia) = await DescribirAsync(copia);
        var (esquemaNueva, migracionesNueva) = await DescribirAsync(nueva);

        Assert.Empty(await copia.Database.GetPendingMigrationsAsync());
        Assert.Equal(migracionesNueva, migracionesCopia);
        Assert.Equal(esquemaNueva, esquemaCopia);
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
