using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Datos;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// Una base con solo las migraciones aplicadas que cada <see cref="ServicioDePrueba"/> copia en lugar de migrar la suya desde
/// cero: son más de 90 migraciones por prueba, cada una con su escritura en disco, y en el CI de Windows el paso de las pruebas
/// ya no cabía en su límite (#289). Se arma una vez por corrida; <see cref="BasePlantillaTests"/> revisa que quede igual que una
/// migrada en ese momento.
/// <para>
/// Solo las migraciones, sin <see cref="BaseDeDatos.PrepararAsync"/>: lo que este agrega (los permisos de defecto, con sus Id;
/// la secuencia de versiones; la identidad de la instalación) es de cada base, y cada copia lo genera al prepararse. Hecho en la
/// plantilla, todas las copias compartían los mismos Id.
/// </para>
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
            await db.Database.MigrateAsync();
            // Un solo archivo, sin -wal ni -shm que copiar: quien la copia pasa por PrepararAsync (que la pone en WAL).
            await db.Database.ExecuteSqlRawAsync($"VACUUM INTO '{ruta.Replace("'", "''")}'");
        }
        ArchivosDePrueba.BorrarBase(armando);
        AppDomain.CurrentDomain.ProcessExit += (_, _) => ArchivosDePrueba.BorrarArchivo(ruta);
        return ruta;
    }
}
