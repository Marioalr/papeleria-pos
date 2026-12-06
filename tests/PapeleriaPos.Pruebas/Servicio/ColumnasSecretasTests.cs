using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Datos;
using PapeleriaPos.Servicio;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// Revisión del #356, C1: las columnas secretas de la base están en un solo lugar (<see cref="ColumnasSecretas"/>). Sobre la base que
/// dejan las migraciones: toda columna que se llama como un secreto está anotada (secreta o no), y lo anotado existe.
/// </summary>
public sealed class ColumnasSecretasTests : IDisposable
{
    private readonly string _carpeta = Directory.CreateTempSubdirectory("pos-columnas-secretas-").FullName;

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        ArchivosDePrueba.BorrarCarpeta(_carpeta);
    }

    /// <summary>Cada «Tabla.Columna» de la base que dejan las migraciones.</summary>
    internal static async Task<List<(string Tabla, string Columna)>> ColumnasDeLaBaseAsync(string carpeta)
    {
        var ruta = Path.Combine(carpeta, "migrada.db");
        await using (var db = new PosDbContext(new DbContextOptionsBuilder<PosDbContext>().UseSqlite($"Data Source={ruta};Pooling=False").Options))
            await BaseDeDatos.PrepararAsync(db);
        using var conexion = new SqliteConnection($"Data Source={ruta};Pooling=False");
        conexion.Open();
        var tablas = new List<string>();
        using (var comando = conexion.CreateCommand())
        {
            comando.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%'";
            using var lector = comando.ExecuteReader();
            while (lector.Read())
                tablas.Add(lector.GetString(0));
        }
        var columnas = new List<(string, string)>();
        foreach (var tabla in tablas)
        {
            using var comando = conexion.CreateCommand();
            comando.CommandText = $"PRAGMA table_info(\"{tabla.Replace("\"", "\"\"", StringComparison.Ordinal)}\")";
            using var lector = comando.ExecuteReader();
            while (lector.Read())
                columnas.Add((tabla, lector.GetString(1)));
        }
        return columnas;
    }

    [Fact]
    public async Task Toda_columna_que_se_llama_como_un_secreto_esta_anotada_y_lo_anotado_existe()
    {
        var columnas = await ColumnasDeLaBaseAsync(_carpeta);

        Assert.True(columnas.Count > 300, $"{columnas.Count} columnas");
        var sinAnotar = columnas.Where(c => LoQueEsSecreto.PorSuNombre(c.Columna) && !ColumnasSecretas.Anotada(c.Tabla, c.Columna))
            .Select(c => $"{c.Tabla}.{c.Columna}").ToList();
        Assert.True(sinAnotar.Count == 0,
            $"Se llaman como un secreto y no están en ColumnasSecretas (anotarlas como secretas o decir por qué no lo son): {string.Join(", ", sinAnotar)}");
        var existen = columnas.Select(c => $"{c.Tabla}.{c.Columna}").ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain(ColumnasSecretas.Anotadas, a => !existen.Contains(a));
        // Las tres que sí lo son.
        Assert.True(ColumnasSecretas.EsSecreta("Usuarios", "PinHash"));
        Assert.True(ColumnasSecretas.EsSecreta("Cajas", "LlaveHuella"));
        Assert.True(ColumnasSecretas.EsSecreta("CodigosVinculacion", "Codigo"));
        Assert.False(ColumnasSecretas.EsSecreta("CodigosBarras", "Codigo"));
        // Una que no se ha anotado y se llama como un secreto se trata como secreta mientras tanto.
        Assert.True(ColumnasSecretas.EsSecreta("TablaNueva", "TokenDeAcceso"));
        Assert.False(ColumnasSecretas.EsSecreta("TablaNueva", "Nombre"));
    }
}
