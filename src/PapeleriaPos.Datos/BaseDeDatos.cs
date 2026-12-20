using System.Data.Common;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Diagnostics;
using PapeleriaPos.Nucleo;

namespace PapeleriaPos.Datos;

public static class BaseDeDatos
{
    public static DbContextOptions<PosDbContext> Opciones(string cadenaConexion) =>
        new DbContextOptionsBuilder<PosDbContext>().UseSqlite(cadenaConexion).Options;

    /// <summary>
    /// Aplica las migraciones pendientes, deja la base en modo WAL y pasa a los permisos por usuario lo que falte
    /// (<see cref="MigracionPermisos"/>: la primera vez, los roles de antes; después, nada o casi nada), y le pone su identidad si le
    /// falta y hay una sola sucursal (<see cref="IdentidadDeLaInstalacion.ReponerAsync"/>). Devuelve el aviso si no se supo de qué
    /// sucursal es.
    /// <para>
    /// Pedir que el servicio se detenga (<paramref name="ct"/>) no cancela una migración ya empezada (con los disparadores de la
    /// bandeja que se quitan antes y se reponen después): algunas corren fuera de una
    /// transacción (<c>PRAGMA foreign_keys=0</c>, como <c>RecibirConFactura</c>) y, cortadas a la mitad, dejaban la base sin poder
    /// arrancar («duplicate column name»; el CI del instalador, 2026-11-30, PR #269). Si ya se pidió detenerse, no empieza. Esto no
    /// garantiza que termine: Windows da el servicio por detenido al pasar el plazo de apagado del host y el proceso puede cerrarse
    /// a la fuerza. Por eso instalar-pc.ps1 no lo reinicia mientras no conteste (Reiniciar-Servicio), y el servicio respalda la base
    /// antes de migrar para regresarla si se corta (<paramref name="alMigrar"/>, auditoría 2, A12-02).
    /// </para>
    /// <para>
    /// Una base con migraciones que esta versión no conoce (la migró una más nueva) no se prepara: <see cref="BaseDeOtraVersionException"/>
    /// (auditoría 2, A12-05). Una columna nueva que esta versión no llena haría fallar los cobros sin decir por qué.
    /// </para>
    /// </summary>
    /// <param name="alMigrar">Lo de antes de empezar a migrar (el respaldo; solo si hay pendientes) y lo de al terminar bien.</param>
    public static async Task<string?> PrepararAsync(PosDbContext db, CancellationToken ct = default, IAlMigrar? alMigrar = null)
    {
        ct.ThrowIfCancellationRequested();
        // Los disparadores de la bandeja del central estorban a una migración (SQLite no quita una columna que un disparador
        // nombra): se quitan antes y, si estaban, se reponen justo después, ya como los pide esta versión. Así lo que escribe
        // lo de abajo (MigracionPermisos) y quien prepare la base sin el servicio (las Herramientas) también queda marcado
        // (revisión del PR #269). El servicio después los pone o los quita según el enlace con el central (y Central:Bandeja).
        // Quitarlos, migrar y reponerlos no se cancela (revisión del #285): detenerse entre migrar y reponer dejaba la base sin
        // disparadores con la bandeja encendida, y lo que se cambiara después ya no subía, sin que nada lo dijera.
        // Sin migraciones pendientes no se llama a MigrateAsync: aun sin nada que hacer toma y suelta su candado
        // (__EFMigrationsLock), dos escrituras con synchronous=FULL en cada arranque (#289).
        // Las aplicadas se leen una vez: de ahí salen las pendientes (como las saca EF Core) y las que esta versión no conoce.
        var aplicadas = (await db.Database.GetAppliedMigrationsAsync(CancellationToken.None)).ToList();
        var todas = db.Database.GetMigrations().ToList();
        if (Desconocidas(aplicadas, todas) is { Count: > 0 } desconocidas)
            throw new BaseDeOtraVersionException(desconocidas);
        var yaAplicadas = aplicadas.ToHashSet(StringComparer.Ordinal);
        if (todas.Where(m => !yaAplicadas.Contains(m)).ToList() is { Count: > 0 } pendientes)
        {
            // Antes de tocar nada (también antes de quitar los disparadores): el respaldo es la base tal como estaba.
            if (alMigrar is not null)
                await alMigrar.AntesAsync(db, aplicadas, pendientes);
            var antes = await BandejaDelCentral.EnLaBaseAsync(db, CancellationToken.None);
            var reponer = (await BandejaDelCentral.AplicarAsync(db, encendida: false, CancellationToken.None)).Quitados > 0;
            await db.Database.MigrateAsync(CancellationToken.None);
            if (reponer)
            {
                // Reponerlos y marcar, de un jalón: cortado en medio, quedaban puestos sin las marcas de lo que migró.
                await using var transaccion = await db.Database.BeginTransactionAsync(CancellationToken.None);
                // Si alguno cambió (otras columnas suben), su tabla se marca completa (AplicarAsync, con los de antes de migrar).
                await BandejaDelCentral.AplicarAsync(db, encendida: true, CancellationToken.None, antes);
                // Lo que esas migraciones escribieron no se marcó (los disparadores estaban quitados): sus tablas se marcan completas
                // (MigracionesQueEscriben, paso 5 del central). Con la bandeja apagada no hace falta: encenderla sube todo.
                await MigracionesQueEscriben.MarcarAsync(db, pendientes, CancellationToken.None);
                await transaccion.CommitAsync(CancellationToken.None);
            }
        }
        // Migrada y con sus disparadores (o sin nada que migrar): ya no hay que regresar nada. Lo de abajo es de siempre y no se corta a medias.
        if (alMigrar is not null)
            await alMigrar.TerminadaAsync(db);
        ct.ThrowIfCancellationRequested();
        // Las impresiones de antes de su número del día lo reciben una vez (paso 3b); después, nada que hacer.
        await NumeroDelDia.NumerarLasQueFaltanAsync(db, ct);
        // Lo que una versión de antes guardó con el nombre del documento, una sola vez y ya con los números (revisión del PR #286).
        await SinNombreDeDocumento.LimpiarLoGuardadoAsync(db, ct);
        // Y las notas que guardó un agente de antes con el mensaje del error (revisión del #287).
        await SinNombreDeDocumento.LimpiarLasNotasAsync(db, ct);
        await db.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;", ct);
        await db.Database.ExecuteSqlRawAsync("PRAGMA optimize;", ct);
        await MigracionPermisos.AplicarAsync(db, ct);
        return await IdentidadDeLaInstalacion.ReponerAsync(db, ct);
    }

    /// <summary>
    /// Mantiene la base en forma fuera de las peticiones críticas: actualiza estadísticas del optimizador (<c>PRAGMA optimize</c>)
    /// y recorta el archivo WAL cuando es seguro hacerlo (<c>PRAGMA wal_checkpoint(TRUNCATE)</c>).
    /// </summary>
    public static async Task MantenerAsync(PosDbContext db, CancellationToken ct = default)
    {
        await db.Database.ExecuteSqlRawAsync("PRAGMA optimize;", ct);
        await db.Database.ExecuteSqlRawAsync("PRAGMA wal_checkpoint(TRUNCATE);", ct);
    }

    /// <summary>
    /// Lo que se borra o se reemplaza queda en ceros en el archivo (auditoría 2, A6-14): sin esto, SQLite solo marca la página como libre
    /// y lo de antes sigue ahí, y pasa a cada respaldo (que copia la base página por página, también las libres). Así la miniatura que se
    /// quita a los 7 días se va de verdad, y también la copia de antes que deja cualquier cambio a esa impresión (cobrarla la reescribe).
    /// Solo escribe de más al soltar páginas completas, lo que casi no pasa en la venta.
    /// </summary>
    public const string LoBorradoEnCeros = "PRAGMA secure_delete=ON;";

    /// <summary>
    /// Tope de tamaño para el archivo WAL de SQLite (16 MB): si una operación grande o un lector abierto lo hizo crecer,
    /// SQLite lo recorta al siguiente checkpoint en lugar de dejar cientos de MB acumulados.
    /// </summary>
    public const string TopeDelWal = "PRAGMA journal_size_limit=16777216;";

    /// <summary>Lo que se ejecuta en cada conexión a la base al abrirla: los ajustes contra apagones, <see cref="TopeDelWal"/> y <see cref="LoBorradoEnCeros"/>.</summary>
    internal static readonly string AlAbrir = $"{AjustesContraApagones.Pragmas} {TopeDelWal} {LoBorradoEnCeros}";

    /// <summary>
    /// Pone los ajustes contra apagones (<see cref="AjustesContraApagones"/>: <c>synchronous=FULL</c> y <c>busy_timeout</c>) y
    /// <see cref="LoBorradoEnCeros"/> en una conexión ya abierta, las que no pasan por EF Core (<see cref="PosDbContext"/> lo hace solo en las
    /// suyas).
    /// </summary>
    public static void Ajustar(DbConnection conexion)
    {
        using var comando = conexion.CreateCommand();
        comando.CommandText = AlAbrir;
        comando.ExecuteNonQuery();
    }

    /// <summary>
    /// Lee de vuelta, en una conexión de la base, <c>synchronous</c> y <c>busy_timeout</c>. Devuelve qué está mal, o nada
    /// si quedaron como en <see cref="AjustesContraApagones.Pragmas"/>. El servicio lo revisa al arrancar.
    /// </summary>
    public static async Task<string?> RevisarAjustesAsync(PosDbContext db, CancellationToken ct = default)
    {
        await db.Database.OpenConnectionAsync(ct);
        try
        {
            var conexion = db.Database.GetDbConnection();
            return AjustesContraApagones.Problema(Convert.ToInt32(await EscalarAsync(conexion, "PRAGMA synchronous", ct)),
                Convert.ToInt32(await EscalarAsync(conexion, "PRAGMA busy_timeout", ct)));
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }

    /// <summary>
    /// La revisión rápida de SQLite (<c>PRAGMA quick_check</c>): que cada página y cada renglón estén sanos, sin comparar
    /// los índices contra las tablas (por eso es rápida). Devuelve <c>["ok"]</c> si está bien; si no, lo que encontró (los
    /// primeros 20), o el error si la base ni siquiera se puede leer.
    /// </summary>
    public static IReadOnlyList<string> RevisionRapida(string cadenaConexion) => Revision(cadenaConexion, "quick_check");

    /// <summary>
    /// La revisión completa (<c>PRAGMA integrity_check</c>): lo de <see cref="RevisionRapida"/> y además que cada índice tenga lo
    /// mismo que su tabla. Tarda más (con la base de un año de la tienda, un par de segundos); se usa con un respaldo antes de
    /// restaurarlo (2026-10-23, revisión del PR #136): un índice que no cuadra con su tabla da búsquedas y cuentas equivocadas
    /// sin que nada truene.
    /// </summary>
    public static IReadOnlyList<string> RevisionCompleta(string cadenaConexion) => Revision(cadenaConexion, "integrity_check");

    private static IReadOnlyList<string> Revision(string cadenaConexion, string pragma)
    {
        try
        {
            using var conexion = new SqliteConnection(cadenaConexion);
            conexion.Open();
            Ajustar(conexion);
            using var comando = conexion.CreateCommand();
            comando.CommandText = $"PRAGMA {pragma}(20)";
            using var lector = comando.ExecuteReader();
            var renglones = new List<string>();
            while (lector.Read())
                renglones.Add(lector.GetString(0));
            return renglones;
        }
        catch (SqliteException ex) when ((ex.SqliteErrorCode & 0xFF) is not (SqliteCorrupto or SqliteNoEsBase))
        {
            return [SinPoderRevisar + ex.Message];
        }
        catch (SqliteException ex)
        {
            return [ex.Message];
        }
    }

    private const int SqliteCorrupto = 11;
    private const int SqliteNoEsBase = 26;

    /// <summary>
    /// Cómo empieza lo que dice la revisión si no se pudo leer la base: disco lleno, otro programa con la base, el antivirus (auditoría,
    /// 2026-11-04). No dice que esté dañada: solo un archivo que SQLite lee y no cuadra (sus códigos 11 y 26).
    /// </summary>
    public const string SinPoderRevisar = "No se pudo revisar: ";

    /// <summary>Si la revisión no se pudo hacer (<see cref="SinPoderRevisar"/>): <see cref="EstaSana"/> dice que no, pero no es que esté dañada.</summary>
    public static bool NoSePudoRevisar(IReadOnlyList<string> revision) => revision is [{ } renglon] && renglon.StartsWith(SinPoderRevisar, StringComparison.Ordinal);

    /// <summary>
    /// Las migraciones que tiene una base (un respaldo) y esta versión del programa no conoce: la dejó así una versión más nueva
    /// (revisión del PR #136). Restaurarla con esta la dejaría con tablas o columnas que esta no sabe llenar. Vacía si las conoce
    /// todas (o si la base todavía no tiene migraciones).
    /// </summary>
    public static IReadOnlyList<string> MigracionesDesconocidas(string cadenaConexion)
    {
        List<string> aplicadas = [];
        using (var conexion = new SqliteConnection(cadenaConexion))
        {
            conexion.Open();
            using var existe = conexion.CreateCommand();
            existe.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = '__EFMigrationsHistory'";
            if (Convert.ToInt64(existe.ExecuteScalar()) > 0)
            {
                using var comando = conexion.CreateCommand();
                comando.CommandText = "SELECT \"MigrationId\" FROM \"__EFMigrationsHistory\"";
                using var lector = comando.ExecuteReader();
                while (lector.Read())
                    aplicadas.Add(lector.GetString(0));
            }
        }
        // Las de esta versión salen del programa, sin abrir ninguna base.
        using var db = new PosDbContext(Opciones("Data Source=:memory:"));
        return Desconocidas(aplicadas, db.Database.GetMigrations());
    }

    private static List<string> Desconocidas(IEnumerable<string> aplicadas, IEnumerable<string> conocidas)
    {
        var deEsta = conocidas.ToHashSet(StringComparer.Ordinal);
        return aplicadas.Where(m => !deEsta.Contains(m)).Order(StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// La ficha de una migración en curso (<c>PRAGMA user_version</c>, que EF Core no usa): la pone el servicio en la base antes de migrar
    /// y la quita (0) al terminar. Así su marca de fuera (<c>pos.db.migrando</c>) solo vale para esa base: una que alguien puso después no
    /// la lleva (auditoría 2, A12-02).
    /// </summary>
    public static async Task<long> FichaAsync(DbConnection conexion)
    {
        await using var comando = conexion.CreateCommand();
        comando.CommandText = "PRAGMA user_version";
        return Convert.ToInt64(await comando.ExecuteScalarAsync());
    }

    /// <summary>Pone la ficha de <see cref="FichaAsync"/> (0 la quita). Es un número de 32 bits de la cabecera: se escribe en el disco de una vez.</summary>
    public static async Task PonerFichaAsync(DbConnection conexion, int ficha)
    {
        await using var comando = conexion.CreateCommand();
        comando.CommandText = $"PRAGMA user_version = {ficha.ToString(System.Globalization.CultureInfo.InvariantCulture)}";
        await comando.ExecuteNonQueryAsync();
    }

    /// <summary>
    /// EF Core pone un renglón en <c>__EFMigrationsLock</c> mientras migra y lo quita al terminar. Si el servicio se cortó a
    /// media migración (un apagón, o una base tan dañada que la migración falló), el renglón se queda y la siguiente
    /// espera para siempre. Solo el servicio migra su base, así que al arrancar después de un corte se quita. Devuelve si
    /// había uno.
    /// </summary>
    public static bool QuitarCandadoDeMigraciones(string cadenaConexion)
    {
        using var conexion = new SqliteConnection(cadenaConexion);
        conexion.Open();
        Ajustar(conexion);
        using var existe = conexion.CreateCommand();
        existe.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = '__EFMigrationsLock'";
        if (Convert.ToInt64(existe.ExecuteScalar()) == 0)
            return false;
        using var quitar = conexion.CreateCommand();
        quitar.CommandText = "DELETE FROM \"__EFMigrationsLock\"";
        return quitar.ExecuteNonQuery() > 0;
    }

    /// <summary>Si <see cref="RevisionRapida"/> no encontró nada.</summary>
    public static bool EstaSana(IReadOnlyList<string> revision) => revision is ["ok"];

    private static async Task<object?> EscalarAsync(DbConnection conexion, string sql, CancellationToken ct)
    {
        await using var comando = conexion.CreateCommand();
        comando.CommandText = sql;
        return await comando.ExecuteScalarAsync(ct);
    }
}

/// <summary>
/// Lo que hace quien prepara la base cuando hay migraciones pendientes (<see cref="BaseDeDatos.PrepararAsync"/>): el servicio respalda la
/// base antes de empezar y deja su marca, y la quita al terminar bien (auditoría 2, A12-02). Las herramientas no lo usan.
/// </summary>
public interface IAlMigrar
{
    /// <summary>Antes de tocar la base. Si lanza, no se migra.</summary>
    Task AntesAsync(PosDbContext db, IReadOnlyList<string> aplicadas, IReadOnlyList<string> pendientes);

    /// <summary>Ya migrada, con sus disparadores puestos otra vez; o no había nada que migrar.</summary>
    Task TerminadaAsync(PosDbContext db);
}

/// <summary>
/// La base tiene migraciones que esta versión del programa no conoce: la migró una más nueva (auditoría 2, A12-05). No se prepara ni se
/// abre: una columna nueva que esta versión no llena haría fallar los cobros.
/// </summary>
public sealed class BaseDeOtraVersionException(IReadOnlyList<string> desconocidas)
    : InvalidOperationException($"La base la migró una versión más nueva del programa: tiene {string.Join(", ", desconocidas)}, que esta no conoce.")
{
    public IReadOnlyList<string> Desconocidas { get; } = desconocidas;
}

/// <summary>
/// Pone los ajustes contra apagones (<see cref="AjustesContraApagones"/>) y <see cref="BaseDeDatos.LoBorradoEnCeros"/> en cada conexión que
/// abre EF Core.
/// </summary>
internal sealed class AjustesAlAbrir : DbConnectionInterceptor
{
    public static readonly AjustesAlAbrir Instancia = new();

    public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData) => BaseDeDatos.Ajustar(connection);

    public override async Task ConnectionOpenedAsync(DbConnection connection, ConnectionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        await using var comando = connection.CreateCommand();
        comando.CommandText = BaseDeDatos.AlAbrir;
        await comando.ExecuteNonQueryAsync(cancellationToken);
    }
}

/// <summary>Para <c>dotnet ef migrations add</c>: no se conecta a ninguna base real.</summary>
internal sealed class PosDbContextFactory : IDesignTimeDbContextFactory<PosDbContext>
{
    public PosDbContext CreateDbContext(string[] args) => new(BaseDeDatos.Opciones("Data Source=diseno.db"));
}
