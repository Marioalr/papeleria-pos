using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace PapeleriaPos.Datos;

/// <summary>
/// La bandeja de lo que sube al central (docs/propuestas/central-subida-y-cuadre.md, decisión 3): disparadores de SQLite que,
/// en cada tabla que viaja (<see cref="LoQueSubeAlCentral"/>), anotan en <see cref="PorSubir"/> la fila que se agregó, cambió o
/// borró. Ven también lo que se escribe con SQL directo (el cobro de impresiones, los folios, las existencias) y escriben en la
/// misma transacción que el dato: no hay venta cobrada sin su marca. Ningún <c>Registro*</c> tiene que acordarse.
/// <para>
/// Se generan del modelo y se ponen al arrancar, después de migrar (<see cref="AplicarAsync"/>): una migración que rehace una
/// tabla se lleva sus disparadores, y una tabla nueva que viaja tiene los suyos sin que nadie los escriba. Apagada (sin central
/// configurado, como viene) no hay ninguno.
/// </para>
/// </summary>
public static class BandejaDelCentral
{
    /// <summary>La tabla de la bandeja.</summary>
    public const string Tabla = "PorSubir";

    /// <summary>Cómo empieza el nombre de cada disparador de la bandeja: los que lo llevan y no salen del modelo se quitan.</summary>
    public const string Prefijo = "PorSubir_";

    /// <summary>
    /// Los disparadores que van con el modelo de hoy, por nombre, con su <c>CREATE TRIGGER</c> tal como queda en
    /// <c>sqlite_master</c>. Por cada tabla que viaja, cuatro:
    /// <list type="bullet">
    /// <item><c>_alta</c>: la fila nueva.</item>
    /// <item><c>_cambio</c>: solo si cambió algo que sube (un PIN mal tecleado no marca al usuario, y reescribir lo mismo
    /// tampoco).</item>
    /// <item><c>_baja</c>: la fila borrada (sube «se borró»).</item>
    /// <item><c>_llave</c>: si le cambiaran la llave (nada lo hace hoy), la de antes sube como borrada.</item>
    /// </list>
    /// Cada marca quita la que hubiera de esa fila y pone una nueva con el siguiente número: así una fila que cambia cinco
    /// veces espera una sola vez. Es un borrar y agregar, no un <c>INSERT OR REPLACE</c>: un <c>INSERT OR IGNORE</c> de quien
    /// escribe cambiaría el REPLACE de adentro por IGNORE y la marca se quedaría con el número viejo.
    /// </summary>
    public static IReadOnlyDictionary<string, string> Disparadores(IModel modelo)
    {
        var disparadores = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var entidad in modelo.GetEntityTypes().Where(e => LoQueSubeAlCentral.Viaja(e.ClrType)))
        {
            var tabla = entidad.GetTableName()!;
            var llave = entidad.FindPrimaryKey()!.Properties.Select(p => p.GetColumnName()).ToList();
            var columnas = entidad.GetProperties().Where(p => LoQueSubeAlCentral.Sube(entidad.ClrType, p.Name))
                .Select(p => p.GetColumnName()).Order(StringComparer.Ordinal).ToList();

            string Marcar(string fila) =>
                $"DELETE FROM \"{Tabla}\" WHERE \"Tabla\" = '{tabla}' AND \"Llave\" = {Llave(fila, llave)}; "
                + $"INSERT INTO \"{Tabla}\" (\"Tabla\", \"Llave\") VALUES ('{tabla}', {Llave(fila, llave)}); ";
            string Distinta(IEnumerable<string> cuales) => string.Join(" OR ", cuales.Select(c => $"NEW.\"{c}\" IS NOT OLD.\"{c}\""));
            string Lista(IEnumerable<string> cuales) => string.Join(", ", cuales.Select(c => $"\"{c}\""));

            disparadores[$"{Prefijo}{tabla}_alta"] =
                $"CREATE TRIGGER \"{Prefijo}{tabla}_alta\" AFTER INSERT ON \"{tabla}\" BEGIN {Marcar("NEW")}END";
            disparadores[$"{Prefijo}{tabla}_cambio"] =
                $"CREATE TRIGGER \"{Prefijo}{tabla}_cambio\" AFTER UPDATE OF {Lista(columnas)} ON \"{tabla}\" WHEN {Distinta(columnas)} BEGIN {Marcar("NEW")}END";
            disparadores[$"{Prefijo}{tabla}_baja"] =
                $"CREATE TRIGGER \"{Prefijo}{tabla}_baja\" AFTER DELETE ON \"{tabla}\" BEGIN {Marcar("OLD")}END";
            disparadores[$"{Prefijo}{tabla}_llave"] =
                $"CREATE TRIGGER \"{Prefijo}{tabla}_llave\" AFTER UPDATE OF {Lista(llave)} ON \"{tabla}\" WHEN {Distinta(llave)} BEGIN {Marcar("OLD")}END";
        }
        return disparadores;
    }

    /// <summary>La llave de la fila como la guarda <see cref="PorSubir.Llave"/>: un arreglo JSON con sus valores.</summary>
    private static string Llave(string fila, IEnumerable<string> columnas) => $"json_array({string.Join(", ", columnas.Select(c => $"{fila}.\"{c}\""))})";

    /// <summary>
    /// Deja los disparadores de la bandeja como dice el modelo: encendida, pone los que falten o hayan cambiado y quita los que
    /// sobren; apagada, quita todos. Va al arrancar, después de migrar, en una sola transacción. Lo ya marcado se queda: apagarla
    /// no pierde lo que faltaba subir. Devuelve cuántos puso y cuántos quitó.
    /// <para>
    /// Apagada (como viene) y sin ninguno en la base, que es lo común, no abre transacción: solo lee <c>sqlite_master</c>. Va en cada
    /// arranque del servicio y antes de cada migración, y en el CI de Windows el paso de las pruebas pasó de 55-65 a 95-105 minutos
    /// con la bandeja (#269), solo en Windows y sin pruebas nuevas que tarden.
    /// </para>
    /// </summary>
    public static async Task<(int Puestos, int Quitados)> AplicarAsync(PosDbContext db, bool encendida, CancellationToken ct = default)
    {
        if (!encendida && db.Database.CurrentTransaction is null && (await EnLaBaseAsync(db, ct)).Count == 0)
            return (0, 0);
        var queVan = encendida ? Disparadores(db.Model) : new Dictionary<string, string>();
        await using var transaccion = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(ct) : null;
        var hay = await EnLaBaseAsync(db, ct);
        var quitados = 0;
        foreach (var nombre in hay.Where(d => !queVan.TryGetValue(d.Key, out var sql) || sql != d.Value).Select(d => d.Key))
        {
            // El nombre sale de sqlite_master (con el prefijo de la bandeja); se escapa igual, como cualquier identificador.
            var quitar = $"DROP TRIGGER \"{nombre.Replace("\"", "\"\"")}\"";
            await db.Database.ExecuteSqlRawAsync(quitar, ct);
            quitados++;
        }
        var puestos = 0;
        foreach (var sql in queVan.Where(d => !(hay.TryGetValue(d.Key, out var esta) && esta == d.Value)).Select(d => d.Value))
        {
            await db.Database.ExecuteSqlRawAsync(sql, ct);
            puestos++;
        }
        if (transaccion is not null)
            await transaccion.CommitAsync(ct);
        return (puestos, quitados);
    }

    /// <summary>
    /// Quita la bandeja de una copia de la base que no es la de la tienda (la del simulador): sin sus disparadores y sin lo
    /// pendiente, para que nada de esa copia suba aunque alguien la encienda ahí. El respaldo no: restaurarlo es volver a ese punto.
    /// </summary>
    public static void QuitarDeUnaCopia(System.Data.Common.DbConnection copia)
    {
        var nombres = new List<string>();
        using (var lee = copia.CreateCommand())
        {
            lee.CommandText = "SELECT \"name\" FROM \"sqlite_master\" WHERE \"type\" = 'trigger' AND \"name\" LIKE 'PorSubir\\_%' ESCAPE '\\'";
            using var lector = lee.ExecuteReader();
            while (lector.Read())
                nombres.Add(lector.GetString(0));
        }
        using var comando = copia.CreateCommand();
        foreach (var nombre in nombres)
        {
            comando.CommandText = $"DROP TRIGGER \"{nombre.Replace("\"", "\"\"")}\"";
            comando.ExecuteNonQuery();
        }
        comando.CommandText = $"SELECT count(*) FROM \"sqlite_master\" WHERE \"type\" = 'table' AND \"name\" = '{Tabla}'";
        if (Convert.ToInt64(comando.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture) > 0)
        {
            comando.CommandText = $"DELETE FROM \"{Tabla}\"";
            comando.ExecuteNonQuery();
        }
    }

    /// <summary>Los disparadores de la bandeja que tiene la base, por nombre (para las pruebas y el estado).</summary>
    public static async Task<IReadOnlyDictionary<string, string>> EnLaBaseAsync(PosDbContext db, CancellationToken ct = default) =>
        (await db.Database.SqlQueryRaw<DisparadorEnLaBase>(
                "SELECT \"name\" AS \"Nombre\", \"sql\" AS \"Sql\" FROM \"sqlite_master\" WHERE \"type\" = 'trigger' AND \"name\" LIKE 'PorSubir\\_%' ESCAPE '\\'")
            .ToListAsync(ct)).ToDictionary(d => d.Nombre, d => d.Sql, StringComparer.Ordinal);

    private sealed record DisparadorEnLaBase(string Nombre, string Sql);
}
