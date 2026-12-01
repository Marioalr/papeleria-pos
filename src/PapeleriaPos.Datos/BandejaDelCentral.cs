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
    /// La marca de que la bandeja se apagó (en <see cref="Secuencia"/>, que no sube): su valor es el último cambio marcado antes de
    /// apagarla. Mientras estuvo apagada no se marcó nada, así que lo de después de ese cambio no se sabe: hay que volver a subir
    /// todo (paso 5). Solo quien hace esa subida completa la quita (<see cref="QuitarLaMarcaDeApagadaAsync"/>).
    /// </summary>
    public const string ApagadaEn = "bandeja:apagada-en";

    /// <summary>
    /// Apaga la bandeja (quita sus disparadores) y, si estaba puesta, deja la marca persistente de que se apagó en el cambio N
    /// (revisión del PR #286, punto 9): un aviso en el registro se pierde, la marca no. Si ya había una, se queda la primera. Al
    /// migrar no se usa esto: ahí se quitan y se ponen en el mismo arranque, sin escrituras de la tienda en medio.
    /// </summary>
    public static async Task<(int Puestos, int Quitados)> ApagarAsync(PosDbContext db, CancellationToken ct = default)
    {
        await using var transaccion = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(ct) : null;
        var resultado = await AplicarAsync(db, encendida: false, ct);
        if (resultado.Quitados > 0 && !await db.Secuencias.AnyAsync(s => s.Nombre == ApagadaEn, ct))
        {
            db.Secuencias.Add(new Secuencia { Nombre = ApagadaEn, Valor = await UltimoCambioAsync(db, ct) });
            await db.SaveChangesAsync(ct);
        }
        if (transaccion is not null)
            await transaccion.CommitAsync(ct);
        return resultado;
    }

    /// <summary>El último cambio que se marcó en la bandeja (el contador de <see cref="PorSubir"/>, aunque ya se hayan subido y quitado).</summary>
    private static async Task<long> UltimoCambioAsync(PosDbContext db, CancellationToken ct)
    {
        const string ultimo = "SELECT coalesce((SELECT \"seq\" FROM \"sqlite_sequence\" WHERE \"name\" = '" + Tabla + "'), 0) AS \"Value\"";
        return await db.Database.SqlQueryRaw<long>(ultimo).SingleAsync(ct);
    }

    /// <summary>Si se apagó, el cambio en que se apagó (<see cref="ApagadaEn"/>); vacío si nunca, o si ya se volvió a subir todo.</summary>
    public static async Task<long?> ApagadaEnAsync(PosDbContext db, CancellationToken ct = default) =>
        await db.Secuencias.Where(s => s.Nombre == ApagadaEn).Select(s => (long?)s.Valor).SingleOrDefaultAsync(ct);

    /// <summary>Quita la marca de apagada: solo después de volver a subir todo al central (paso 5).</summary>
    public static Task QuitarLaMarcaDeApagadaAsync(PosDbContext db, CancellationToken ct = default) =>
        db.Secuencias.Where(s => s.Nombre == ApagadaEn).ExecuteDeleteAsync(ct);

    /// <summary>
    /// Por qué no se manda nada al central, o vacío si se puede. Quien envía (paso 5) lo pregunta antes de cada lote:
    /// <list type="bullet">
    /// <item>En el modo de prueba nunca: su base no es la de la tienda, y una base copiada se lleva lo que tenía en la bandeja.</item>
    /// <item>Si se apagó (<see cref="ApagadaEn"/>), el envío normal no: primero se vuelve a subir todo.</item>
    /// </list>
    /// </summary>
    public static async Task<string?> PorQueNoSeEnviaAsync(PosDbContext db, bool modoPrueba, CancellationToken ct = default) =>
        modoPrueba ? "Modo de prueba: su base no es la de la tienda y nada sube al central."
        : await ApagadaEnAsync(db, ct) is { } cambio
            ? $"La bandeja se apagó después del cambio {cambio}: lo que se escribió mientras no se marcó. Hay que volver a subir todo."
            : null;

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
