using System.Collections.Concurrent;
using System.Globalization;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace PapeleriaPos.Datos.Central;

/// <summary>
/// Las réplicas de las sucursales en el central (docs/propuestas/central-subida-y-cuadre.md, decisión 1 y «Los archivos del central»):
/// <c>sucursales/&lt;id&gt;/replica.db</c>, un <see cref="PosDbContext"/> migrado con las migraciones de siempre y nada más. Nada de lo
/// que la tienda hace al preparar su base (<see cref="BaseDeDatos.PrepararAsync"/>: numerar impresiones, limpiar nombres, permisos de
/// fábrica, su identidad) corre aquí, y nunca lleva los disparadores de la bandeja. Además tiene <see cref="TablaRecibido"/>: la época y
/// hasta dónde va, que se escribe en la misma transacción que cada lote.
/// </summary>
public sealed class ReplicasDelCentral
{
    /// <summary>La tabla de la réplica con su época y hasta qué número de cambio tiene. Una sola fila.</summary>
    public const string TablaRecibido = "__Recibido";

    /// <summary>La carpeta de las sucursales, dentro de la carpeta de datos.</summary>
    public const string CarpetaSucursales = "sucursales";

    /// <summary>El archivo de la réplica vigente de una sucursal.</summary>
    public const string Archivo = "replica.db";

    /// <summary>La carpeta, junto a la réplica vigente, de las de épocas anteriores (una carpeta por época). No se borran solas.</summary>
    public const string CarpetaApartadas = "apartadas";

    private readonly string _carpeta;
    private readonly Func<string, CancellationToken, Task> _migrarNueva;
    private readonly ConcurrentDictionary<string, bool> _revisadas = new(StringComparer.Ordinal);

    /// <param name="carpeta">La carpeta de datos del central.</param>
    /// <param name="migrarNueva">
    /// Cómo se migra una réplica nueva (un archivo que todavía no existe): con las migraciones del POS. Las pruebas copian una ya migrada.
    /// </param>
    public ReplicasDelCentral(string carpeta, Func<string, CancellationToken, Task>? migrarNueva = null)
    {
        _carpeta = carpeta;
        _migrarNueva = migrarNueva ?? MigrarAsync;
    }

    /// <summary>La carpeta de una sucursal.</summary>
    public string CarpetaDe(Guid sucursal) => Path.Combine(_carpeta, CarpetaSucursales, sucursal.ToString("D"));

    /// <summary>La réplica vigente de una sucursal.</summary>
    public string RutaDe(Guid sucursal) => Path.Combine(CarpetaDe(sucursal), Archivo);

    /// <summary>
    /// La cadena de conexión de una réplica: sin pool (se aparta moviendo el archivo) y sin referencias (<c>Foreign Keys=False</c>, que
    /// pone <c>PRAGMA foreign_keys=OFF</c> al abrir): las referencias no se exigen al aplicar, y un borrado no se lleva a nadie más.
    /// </summary>
    public static string Cadena(string ruta) =>
        new SqliteConnectionStringBuilder { DataSource = ruta, Pooling = false, ForeignKeys = false }.ToString();

    /// <summary>Lo mismo que hace el central con una réplica nueva: las migraciones del POS, en WAL, y nada más.</summary>
    public static async Task MigrarAsync(string ruta, CancellationToken ct)
    {
        await using var db = new PosDbContext(BaseDeDatos.Opciones(Cadena(ruta)));
        await db.Database.MigrateAsync(ct);
        await db.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;", ct);
    }

    /// <summary>
    /// Crea la réplica de una época, vacía: se migra en un archivo aparte y se pone en su lugar ya completa, así un corte a la mitad no
    /// deja una réplica a medias. No debe haber otra en su lugar (<see cref="Apartar"/>).
    /// </summary>
    public async Task CrearAsync(Guid sucursal, Guid epoca, CancellationToken ct)
    {
        var ruta = RutaDe(sucursal);
        if (File.Exists(ruta))
            throw new InvalidOperationException($"Ya hay una réplica en {ruta}: primero se aparta.");
        Directory.CreateDirectory(CarpetaDe(sucursal));
        var nueva = ruta + ".nueva";
        BorrarConCompania(nueva);
        await _migrarNueva(nueva, ct);
        await using (var conexion = new SqliteConnection(Cadena(nueva)))
        {
            await conexion.OpenAsync(ct);
            await using var comando = conexion.CreateCommand();
            comando.CommandText =
                $"CREATE TABLE \"{TablaRecibido}\" (\"Id\" INTEGER NOT NULL PRIMARY KEY CHECK (\"Id\" = 1), \"Sucursal\" TEXT NOT NULL, "
                + "\"Epoca\" TEXT NOT NULL, \"Hasta\" INTEGER NOT NULL, \"RecibidoUtc\" TEXT NULL); "
                + $"INSERT INTO \"{TablaRecibido}\" VALUES (1, $sucursal, $epoca, 0, NULL); PRAGMA wal_checkpoint(TRUNCATE);";
            comando.Parameters.AddWithValue("$sucursal", sucursal.ToString("D"));
            comando.Parameters.AddWithValue("$epoca", epoca.ToString("D"));
            await comando.ExecuteNonQueryAsync(ct);
        }
        foreach (var compania in new[] { "-wal", "-shm" })
            if (File.Exists(nueva + compania))
                File.Delete(nueva + compania);
        File.Move(nueva, ruta);
        _revisadas[ruta] = true;
    }

    /// <summary>
    /// La época de la réplica vigente de una sucursal, o nada si no tiene (o si el archivo no es una réplica: se aparta como cualquier
    /// otra).
    /// </summary>
    public async Task<Guid?> EpocaDeAsync(Guid sucursal, CancellationToken ct)
    {
        var ruta = RutaDe(sucursal);
        if (!File.Exists(ruta))
            return null;
        await using var conexion = await AbrirAsync(sucursal, ct);
        await using var comando = conexion.CreateCommand();
        comando.CommandText = $"SELECT \"Epoca\" FROM \"{TablaRecibido}\" WHERE \"Id\" = 1";
        try
        {
            return await comando.ExecuteScalarAsync(ct) is string epoca && Guid.TryParse(epoca, out var guid) ? guid : Guid.Empty;
        }
        catch (SqliteException)
        {
            return Guid.Empty;
        }
    }

    /// <summary>
    /// Aparta la réplica vigente de una sucursal en <c>apartadas/&lt;época&gt;</c> (con la hora si ya hay una así): no se mezcla con la
    /// nueva ni se borra. Devuelve la carpeta, relativa a la carpeta de datos, o nada si no había réplica.
    /// </summary>
    public string? Apartar(Guid sucursal, Guid epoca)
    {
        var ruta = RutaDe(sucursal);
        if (!File.Exists(ruta))
            return null;
        var destino = Path.Combine(CarpetaDe(sucursal), CarpetaApartadas, epoca.ToString("D"));
        if (Directory.Exists(destino))
            destino += "-" + DateTime.UtcNow.ToString("yyyyMMddHHmmssfff", CultureInfo.InvariantCulture);
        Directory.CreateDirectory(destino);
        foreach (var compania in new[] { "", "-wal", "-shm" })
            if (File.Exists(ruta + compania))
                File.Move(ruta + compania, Path.Combine(destino, Archivo + compania));
        _revisadas.TryRemove(ruta, out _);
        return Path.GetRelativePath(_carpeta, destino);
    }

    /// <summary>
    /// Abre la réplica vigente de una sucursal para leerla o escribirle. La primera vez en este proceso la pone al día con las migraciones
    /// del central (el central se actualiza antes que las tiendas) y le quita los disparadores de la bandeja si trajera (una copia de la
    /// base de una tienda puesta como réplica): en el central nada se marca para subir.
    /// </summary>
    public async Task<SqliteConnection> AbrirAsync(Guid sucursal, CancellationToken ct)
    {
        var ruta = RutaDe(sucursal);
        if (!_revisadas.ContainsKey(ruta))
        {
            await using (var db = new PosDbContext(BaseDeDatos.Opciones(Cadena(ruta))))
                if ((await db.Database.GetPendingMigrationsAsync(ct)).Any())
                    await db.Database.MigrateAsync(ct);
            await using (var conexion = new SqliteConnection(Cadena(ruta)))
            {
                await conexion.OpenAsync(ct);
                if (await DisparadoresAsync(conexion, ct) > 0)
                    BandejaDelCentral.QuitarDeUnaCopia(conexion);
            }
            _revisadas[ruta] = true;
        }
        var abierta = new SqliteConnection(Cadena(ruta));
        await abierta.OpenAsync(ct);
        BaseDeDatos.Ajustar(abierta);
        return abierta;
    }

    /// <summary>Cuántos disparadores tiene una base (en una réplica, ninguno).</summary>
    public static async Task<long> DisparadoresAsync(SqliteConnection conexion, CancellationToken ct = default)
    {
        await using var comando = conexion.CreateCommand();
        comando.CommandText = "SELECT count(*) FROM \"sqlite_master\" WHERE \"type\" = 'trigger'";
        return (long)(await comando.ExecuteScalarAsync(ct))!;
    }

    private static void BorrarConCompania(string ruta)
    {
        foreach (var compania in new[] { "", "-wal", "-shm", "-journal" })
            if (File.Exists(ruta + compania))
                File.Delete(ruta + compania);
    }
}
