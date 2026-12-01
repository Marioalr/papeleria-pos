using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Datos;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// Una base ya migrada (<see cref="BaseDeDatos.PrepararAsync"/> sobre un archivo nuevo, sin tienda) que cada
/// <see cref="ServicioDePrueba"/> copia en lugar de migrar la suya desde cero: son más de 90 migraciones por prueba, cada una
/// con su escritura en disco, y en el CI de Windows el paso de las pruebas ya no cabía en su límite (#289). Se arma una vez
/// por corrida; <see cref="BasePlantillaTests"/> revisa que quede igual que una migrada en ese momento.
/// </summary>
internal static class BasePlantilla
{
    private static readonly Lazy<Task<string>> Archivo = new(ArmarAsync);

    /// <summary>Copia la plantilla en <paramref name="destino"/> (que no debe existir).</summary>
    public static async Task CopiarAAsync(string destino) => File.Copy(await Archivo.Value, destino);

    private static async Task<string> ArmarAsync()
    {
        var ruta = Path.Combine(Path.GetTempPath(), $"pos-plantilla-{Guid.NewGuid():N}.db");
        var armando = Path.Combine(Path.GetTempPath(), $"pos-plantilla-{Guid.NewGuid():N}-armando.db");
        await using (var db = new PosDbContext(BaseDeDatos.Opciones($"Data Source={armando};Pooling=False")))
        {
            await BaseDeDatos.PrepararAsync(db);
            // Un solo archivo, sin -wal ni -shm que copiar: quien la copia vuelve a pasar por PrepararAsync (que la pone en WAL).
            await db.Database.ExecuteSqlRawAsync($"VACUUM INTO '{ruta.Replace("'", "''")}'");
        }
        ArchivosDePrueba.BorrarBase(armando);
        AppDomain.CurrentDomain.ProcessExit += (_, _) => ArchivosDePrueba.BorrarArchivo(ruta);
        return ruta;
    }
}
