using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using PapeleriaPos.Datos;
using PapeleriaPos.Datos.Central;
using PapeleriaPos.Nucleo.Central;

namespace PapeleriaPos.Pruebas.Datos;

/// <summary>
/// La estructura mínima que el central lee (docs/propuestas/central-subida-y-cuadre.md, «Lo que aplica el central»): una migración que
/// quita o renombra una columna o una tabla que viaja deja a las tiendas de antes subiendo algo que el central descartaría callado; una que
/// le cambia el tipo a una columna, la deja sin nulos o pone un índice único nuevo (paso 5) deja que lo de antes ya no quepa. Una migración
/// así, posterior a <see cref="ContratoDeSubida.EstructuraMinima"/>, no pasa hasta subir la mínima (o decidir otra cosa y dejarla aquí, en
/// <see cref="Decididas"/>, con su porqué).
/// </summary>
public sealed class EstructuraMinimaTests
{
    /// <summary>Migraciones posteriores a la mínima que quitan o renombran algo que viaja y no la suben, con su porqué. Hoy, ninguna.</summary>
    private static readonly Dictionary<string, string> Decididas = new(StringComparer.Ordinal);

    /// <summary>Lo que una lista de operaciones quita o renombra de lo que viaja, en palabras (vacío si nada).</summary>
    internal static IReadOnlyList<string> LoQueQuitaDeLoQueViaja(IEnumerable<MigrationOperation> operaciones)
    {
        var lista = operaciones.ToList();
        // Las tablas que la misma migración crea: ninguna tienda de antes tiene filas en ellas que puedan chocar con un índice único.
        var nuevas = lista.OfType<CreateTableOperation>().Select(t => t.Name).ToHashSet(StringComparer.Ordinal);
        return LoQueQuita(lista, nuevas);
    }

    private static List<string> LoQueQuita(List<MigrationOperation> operaciones, HashSet<string> nuevas) => operaciones.SelectMany<MigrationOperation, string>(o => o switch
    {
        DropColumnOperation c when Viaja(c.Table) => [$"quita la columna {c.Table}.{c.Name}"],
        RenameColumnOperation c when Viaja(c.Table) => [$"renombra la columna {c.Table}.{c.Name} a {c.NewName}"],
        // Otro tipo, o una columna que deja de aceptar nulos: lo de una tienda de antes puede no caber (paso 5).
        AlterColumnOperation c when Viaja(c.Table) && (c.ClrType != c.OldColumn.ClrType || c.ColumnType != c.OldColumn.ColumnType)
            => [$"cambia el tipo de la columna {c.Table}.{c.Name}"],
        AlterColumnOperation c when Viaja(c.Table) && !c.IsNullable && c.OldColumn.IsNullable => [$"deja sin nulos la columna {c.Table}.{c.Name}"],
        // Un índice único nuevo: dos filas de una tienda de antes pueden chocar en el central (paso 5). En una tabla que nace en la misma
        // migración no hay filas de antes.
        CreateIndexOperation i when i.IsUnique && Viaja(i.Table) && !nuevas.Contains(i.Table) => [$"pone el índice único {i.Name} en {i.Table}"],
        // De una tabla que se quita o se renombra no se sabe si viajaba (ya no está en el modelo): cuenta, salvo si se sabe que no viaja.
        DropTableOperation t when !NoViaja(t.Name) => [$"quita la tabla {t.Name}"],
        RenameTableOperation t when !NoViaja(t.Name) => [$"renombra la tabla {t.Name} a {t.NewName ?? t.Name}"],
        _ => [],
    }).ToList();

    private static bool Viaja(string tabla) => AplicadorDeLotes.Viaja(tabla);

    private static bool NoViaja(string tabla) => AplicadorDeLotes.Conoce(tabla) && !AplicadorDeLotes.Viaja(tabla);

    [Fact]
    public void Ninguna_migracion_posterior_a_la_minima_quita_o_renombra_lo_que_viaja()
    {
        using var db = new PosDbContext(BaseDeDatos.Opciones("Data Source=:memory:"));
        var migraciones = db.GetService<IMigrationsAssembly>();
        Assert.Contains(ContratoDeSubida.EstructuraMinima, migraciones.Migrations.Keys);

        var malas = migraciones.Migrations
            .Where(m => string.CompareOrdinal(m.Key, ContratoDeSubida.EstructuraMinima) > 0 && !Decididas.ContainsKey(m.Key))
            .SelectMany(m => LoQueQuitaDeLoQueViaja(migraciones.CreateMigration(m.Value, db.Database.ProviderName!).UpOperations)
                .Select(que => $"{m.Key} {que}"))
            .ToList();

        Assert.True(malas.Count == 0, "Una migración quita o renombra algo que viaja: sube ContratoDeSubida.EstructuraMinima a ella (las tiendas "
            + "de antes tendrán que actualizarse para subir) o decide otra cosa en EstructuraMinimaTests.Decididas: " + string.Join("; ", malas));
    }

    [Fact]
    public void Reconoce_lo_que_quita_o_renombra_lo_que_viaja()
    {
        // Que la revisión de arriba sí vea cada caso, con operaciones como las que arma EF.
        Assert.Equal(
            [
                "quita la columna Ventas.Nota",
                "renombra la columna Productos.Nombre a Titulo",
                "quita la tabla Marcas",
                "renombra la tabla Ventas a VentasNuevas",
                "quita la tabla TablaQueYaNoExiste",
                "cambia el tipo de la columna Ventas.TotalCentavos",
                "deja sin nulos la columna Ventas.Nota",
                "pone el índice único IX_Ventas_Nota en Ventas",
            ],
            LoQueQuitaDeLoQueViaja(
            [
                new DropColumnOperation { Table = "Ventas", Name = "Nota" },
                new RenameColumnOperation { Table = "Productos", Name = "Nombre", NewName = "Titulo" },
                new DropTableOperation { Name = "Marcas" },
                new RenameTableOperation { Name = "Ventas", NewName = "VentasNuevas" },
                new DropTableOperation { Name = "TablaQueYaNoExiste" },
                new AlterColumnOperation
                {
                    Table = "Ventas", Name = "TotalCentavos", ClrType = typeof(string), ColumnType = "TEXT",
                    OldColumn = new AddColumnOperation { Table = "Ventas", Name = "TotalCentavos", ClrType = typeof(long), ColumnType = "INTEGER" },
                },
                new AlterColumnOperation
                {
                    Table = "Ventas", Name = "Nota", ClrType = typeof(string), ColumnType = "TEXT", IsNullable = false,
                    OldColumn = new AddColumnOperation { Table = "Ventas", Name = "Nota", ClrType = typeof(string), ColumnType = "TEXT", IsNullable = true },
                },
                new CreateIndexOperation { Name = "IX_Ventas_Nota", Table = "Ventas", Columns = ["Nota"], IsUnique = true },
                // Lo que no viaja, o agregar, no cuenta.
                new DropColumnOperation { Table = "Avisos", Name = "Texto" },
                new DropTableOperation { Name = "Busquedas" },
                new AddColumnOperation { Table = "Ventas", Name = "Nueva", ClrType = typeof(int) },
                // Un índice que no es único, o un cambio que no cambia el tipo ni quita los nulos, tampoco.
                new CreateIndexOperation { Name = "IX_Ventas_Otra", Table = "Ventas", Columns = ["Nota"] },
                // Ni un índice único en una tabla que viaja y que nace en la misma migración (no hay filas de antes).
                new CreateTableOperation { Name = "HistorialesDeEleventa" },
                new CreateIndexOperation { Name = "IX_HistorialesDeEleventa_SucursalId", Table = "HistorialesDeEleventa", Columns = ["SucursalId"], IsUnique = true },
                new AlterColumnOperation
                {
                    Table = "Ventas", Name = "Nota", ClrType = typeof(string), ColumnType = "TEXT", IsNullable = true,
                    OldColumn = new AddColumnOperation { Table = "Ventas", Name = "Nota", ClrType = typeof(string), ColumnType = "TEXT", IsNullable = false },
                },
            ]));
    }
}
