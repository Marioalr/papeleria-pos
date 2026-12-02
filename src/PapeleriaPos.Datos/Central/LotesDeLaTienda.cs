using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using PapeleriaPos.Nucleo.Central;

namespace PapeleriaPos.Datos.Central;

/// <summary>
/// Lo que la tienda arma y confirma de la bandeja (docs/propuestas/central-subida-y-cuadre.md, «La tienda manda»): cada lote sale de una
/// sola lectura de la base (la época, las marcas después de lo confirmado, en orden, y cada fila como está ahora), y lo que el central
/// confirma se borra de la bandeja solo si la época sigue siendo la del lote. Lo confirmado va en <see cref="Secuencia"/>
/// (<see cref="Confirmado"/>), que no sube y viaja con la base.
/// </summary>
public static class LotesDeLaTienda
{
    /// <summary>Hasta dónde le confirmó el central a esta base en una época: su nombre lleva la época y su valor es ese <c>hasta</c>.</summary>
    public const string Confirmado = "bandeja:confirmado:";

    /// <summary>La última vez que el central aceptó un lote (en segundos desde 1970, UTC): para la tarjeta y el aviso de «un día sin subir».</summary>
    public const string UltimaSubida = "bandeja:ultima-subida";

    /// <summary>Lo que devuelve <see cref="AlConfirmarAsync"/> si la base regresó en el tiempo: no borró nada.</summary>
    public const int RegresoEnElTiempo = -1;

    /// <summary>Lo que devuelve <see cref="AlConfirmarAsync"/> si la época ya es otra que la del lote: no borró ni anotó nada.</summary>
    public const int OtraEpoca = -2;

    /// <summary>
    /// Desde cuándo hay algo por subir sin que haya quedado al día (en segundos desde 1970, UTC): el aviso de «un día sin subir» cuenta
    /// desde aquí, no desde la última subida, así que un día cerrado sin cambios no lo dispara con la primera venta del siguiente.
    /// </summary>
    public const string PendienteDesde = "bandeja:pendiente-desde";

    /// <summary>
    /// Que esta base ya escribió lo confirmado también fuera de ella (<c>central.confirmado</c>, en el servicio). Con la marca, si ese archivo
    /// falta o no se entiende es que alguien lo quitó, y se sube todo con época nueva; sin ella, es la primera vez con esta versión y se crea
    /// desde la base. Se pone después de escribir el archivo: si se corta en medio, falta la marca y el archivo está, que no hace daño.
    /// </summary>
    public const string FueraEscrito = "bandeja:confirmado-fuera";

    /// <summary>Lo que se llevaba aparte para cada valor en el tamaño de un lote (comillas, comas, el número de la columna).</summary>
    private const int BytesPorValor = 4;

    /// <summary>
    /// El siguiente lote, o nada si no hay marcas después de lo confirmado (o la base no dice de qué sucursal es). Hasta
    /// <paramref name="filas"/> filas y borrados, o hasta unos <paramref name="bytes"/>; una fila más grande va sola. Todo en una sola
    /// lectura: la época del lote es la de sus filas.
    /// </summary>
    public static Task<LoteDeSubida?> ArmarAsync(PosDbContext db, int filas = ContratoDeSubida.FilasPorLote,
        int bytes = ContratoDeSubida.BytesPorLote, CancellationToken ct = default) =>
        // Una lectura diferida: no toma el candado de escribir, así que ningún cobro espera a que se arme un lote.
        ReportesDeVentas.EnUnMismoMomentoAsync(db, () => ArmarEnLaLecturaAsync(db, filas, bytes, ct), ct);

    private static async Task<LoteDeSubida?> ArmarEnLaLecturaAsync(PosDbContext db, int filas, int bytes, CancellationToken ct)
    {
        var conexion = (SqliteConnection)db.Database.GetDbConnection();
        var transaccion = (SqliteTransaction)db.Database.CurrentTransaction!.GetDbTransaction();

        if (await db.Instalacion.AsNoTracking().Select(i => new { i.SucursalId, i.Epoca }).SingleOrDefaultAsync(ct) is not { } instalacion)
            return null;
        var desde = await ConfirmadoAsync(db, instalacion.Epoca, ct);
        var estructura = await EscalarAsync<string>(conexion, transaccion,
            "SELECT \"MigrationId\" FROM \"__EFMigrationsHistory\" ORDER BY \"MigrationId\" DESC LIMIT 1", ct);

        var marcas = new List<(long Cambio, string Tabla, string Llave)>();
        await using (var leer = conexion.CreateCommand())
        {
            leer.Transaction = transaccion;
            leer.CommandText = $"SELECT \"Cambio\", \"Tabla\", \"Llave\" FROM \"{BandejaDelCentral.Tabla}\" WHERE \"Cambio\" > $desde ORDER BY \"Cambio\" LIMIT $filas";
            leer.Parameters.AddWithValue("$desde", desde);
            leer.Parameters.AddWithValue("$filas", filas);
            await using var lector = await leer.ExecuteReaderAsync(ct);
            while (await lector.ReadAsync(ct))
                marcas.Add((lector.GetInt64(0), lector.GetString(1), lector.GetString(2)));
        }
        if (marcas.Count == 0)
            return null;

        var tablas = new Dictionary<string, (TablaDeLaTienda Tabla, List<IReadOnlyList<ValorDeFila>> Filas)>(StringComparer.Ordinal);
        var borrados = new List<BorradoDelLote>();
        long hasta = desde, tamano = 0;
        foreach (var (cambio, nombre, llaveJson) in marcas)
        {
            var tabla = TablaDeLaTienda.De(db, nombre);
            List<ValorDeFila> llave;
            try
            {
                llave = JsonSerializer.Deserialize<List<ValorDeFila>>(llaveJson, ContratoDeSubida.Json)
                    ?? throw new JsonException("La llave vino vacía.");
            }
            catch (JsonException)
            {
                throw new LoteQueNoSeArma(nombre, null, "la llave de una marca no se entiende");
            }
            var fila = await LeerFilaAsync(conexion, transaccion, tabla, llave, ct);
            var peso = fila is null ? Peso(llave) : Peso(fila);
            // Hasta el límite, sin partir: una fila que no cabe espera al siguiente lote, salvo que sea la primera (va sola).
            if (hasta > desde && tamano + peso > bytes)
                break;
            tamano += peso;
            hasta = cambio;
            if (fila is null)
                borrados.Add(new BorradoDelLote(nombre, llave));
            else
            {
                if (!tablas.TryGetValue(nombre, out var deLaTabla))
                    tablas[nombre] = deLaTabla = (tabla, []);
                deLaTabla.Filas.Add(fila);
            }
        }
        return new LoteDeSubida(ContratoDeSubida.Protocolo, instalacion.SucursalId, instalacion.Epoca, estructura ?? "", desde, hasta,
            tablas.Values.Select(t => new TablaDelLote(t.Tabla.Nombre, t.Tabla.Columnas, t.Filas)).ToList(), borrados);
    }

    /// <summary>
    /// Lo que contestó el central a un lote de <paramref name="epoca"/> con su <c>hasta</c> (aceptado o repetido): si la época sigue siendo la
    /// de la base, borra las marcas hasta ahí y lo anota como confirmado; si era la subida completa y llegó a su último cambio, queda su marca
    /// (<see cref="BandejaDelCentral.ConfirmadoAsync"/>). Una marca que volvió a cambiar mientras tanto tiene un número mayor y se queda.
    /// Devuelve cuántas marcas borró; <see cref="OtraEpoca"/> si la época ya es otra (no borra ni lo anota como confirmado), y
    /// <see cref="RegresoEnElTiempo"/> si <paramref name="hasta"/> pasa del último cambio que esta base ha marcado (alguien puso encima una copia
    /// vieja sin cambiar de época): tampoco borra nada, y quien manda sube todo con época nueva.
    /// </summary>
    public static async Task<int> AlConfirmarAsync(PosDbContext db, Guid epoca, long hasta, CancellationToken ct = default)
    {
        await using var transaccion = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(ct) : null;
        if (await IdentidadDeLaInstalacion.EpocaAsync(db, ct) != epoca)
            return OtraEpoca;
        if (hasta > await BandejaDelCentral.UltimoCambioAsync(db, ct))
            return RegresoEnElTiempo;
        var borradas = await db.PorSubir.Where(p => p.Cambio <= hasta).ExecuteDeleteAsync(ct);
        var nombre = Confirmado + epoca.ToString("D");
        await db.Database.ExecuteSqlAsync(
            $"INSERT INTO \"Secuencias\" (\"Nombre\", \"Valor\") VALUES ({nombre}, {hasta}) ON CONFLICT (\"Nombre\") DO UPDATE SET \"Valor\" = max(\"Valor\", excluded.\"Valor\")", ct);
        await BandejaDelCentral.ConfirmadoAsync(db, epoca, hasta, ct);
        if (transaccion is not null)
            await transaccion.CommitAsync(ct);
        return borradas;
    }

    /// <summary>
    /// Si la base regresó en el tiempo sin cambiar de época: lo confirmado de su época pasa del último cambio que ha marcado (el contador
    /// solo crece). Pasa si alguien pone encima, a mano, una copia vieja de la base; restaurar un respaldo desde el POS cambia la época.
    /// </summary>
    public static async Task<bool> RegresoAsync(PosDbContext db, CancellationToken ct = default) =>
        await IdentidadDeLaInstalacion.EpocaAsync(db, ct) is { } epoca
        && await ConfirmadoAsync(db, epoca, ct) > await BandejaDelCentral.UltimoCambioAsync(db, ct);

    /// <summary>Anota que el central aceptó un lote ahora (sobrevive a un reinicio: la tarjeta y el aviso de «un día sin subir»).</summary>
    public static Task AnotarSubidaAsync(PosDbContext db, DateTime ahoraUtc, CancellationToken ct = default)
    {
        var segundos = new DateTimeOffset(ahoraUtc, TimeSpan.Zero).ToUnixTimeSeconds();
        return db.Database.ExecuteSqlAsync(
            $"INSERT INTO \"Secuencias\" (\"Nombre\", \"Valor\") VALUES ({UltimaSubida}, {segundos}) ON CONFLICT (\"Nombre\") DO UPDATE SET \"Valor\" = excluded.\"Valor\"", ct);
    }

    /// <summary>La última vez que el central aceptó un lote de esta base, o nada.</summary>
    public static async Task<DateTime?> UltimaSubidaAsync(PosDbContext db, CancellationToken ct = default) =>
        await db.Secuencias.Where(s => s.Nombre == UltimaSubida).Select(s => (long?)s.Valor).SingleOrDefaultAsync(ct) is { } segundos
            ? DateTimeOffset.FromUnixTimeSeconds(segundos).UtcDateTime
            : null;

    /// <summary>Desde cuándo hay algo por subir sin haber quedado al día (<see cref="PendienteDesde"/>), o nada.</summary>
    public static async Task<DateTime?> PendienteDesdeAsync(PosDbContext db, CancellationToken ct = default) =>
        await db.Secuencias.Where(s => s.Nombre == PendienteDesde).Select(s => (long?)s.Valor).SingleOrDefaultAsync(ct) is { } segundos
            ? DateTimeOffset.FromUnixTimeSeconds(segundos).UtcDateTime
            : null;

    /// <summary>Anota desde cuándo hay algo por subir (si ya estaba, se queda la de antes), o lo quita con <c>null</c> (quedó al día).</summary>
    public static Task AnotarPendienteDesdeAsync(PosDbContext db, DateTime? desdeUtc, CancellationToken ct = default)
    {
        if (desdeUtc is not { } desde)
            return db.Secuencias.Where(s => s.Nombre == PendienteDesde).ExecuteDeleteAsync(ct);
        var segundos = new DateTimeOffset(desde, TimeSpan.Zero).ToUnixTimeSeconds();
        return db.Database.ExecuteSqlAsync(
            $"INSERT INTO \"Secuencias\" (\"Nombre\", \"Valor\") VALUES ({PendienteDesde}, {segundos}) ON CONFLICT (\"Nombre\") DO NOTHING", ct);
    }

    /// <summary>Si esta base ya escribió lo confirmado fuera de ella (<see cref="FueraEscrito"/>).</summary>
    public static Task<bool> FueraEscritoAsync(PosDbContext db, CancellationToken ct = default) =>
        db.Secuencias.AnyAsync(s => s.Nombre == FueraEscrito, ct);

    /// <summary>Anota que esta base ya escribió lo confirmado fuera de ella (<see cref="FueraEscrito"/>); si ya estaba, no cambia nada.</summary>
    public static Task AnotarFueraEscritoAsync(PosDbContext db, CancellationToken ct = default) =>
        db.Database.ExecuteSqlAsync(
            $"INSERT INTO \"Secuencias\" (\"Nombre\", \"Valor\") VALUES ({FueraEscrito}, 1) ON CONFLICT (\"Nombre\") DO NOTHING", ct);

    /// <summary>Hasta dónde le confirmó el central a esta base en esa época (0 si nada: al empezar una época).</summary>
    public static async Task<long> ConfirmadoAsync(PosDbContext db, Guid epoca, CancellationToken ct = default) =>
        await db.Secuencias.Where(s => s.Nombre == Confirmado + epoca.ToString("D")).Select(s => (long?)s.Valor).SingleOrDefaultAsync(ct) ?? 0;

    /// <summary>Si hay algo marcado después de lo confirmado en la época de hoy: la consulta barata con que el trabajador se despierta.</summary>
    public static async Task<bool> HayQueSubirAsync(PosDbContext db, CancellationToken ct = default)
    {
        if (await IdentidadDeLaInstalacion.EpocaAsync(db, ct) is not { } epoca)
            return false;
        var confirmado = await ConfirmadoAsync(db, epoca, ct);
        return await db.PorSubir.AnyAsync(p => p.Cambio > confirmado, ct);
    }

    /// <summary>Cuántas filas faltan por subir (las marcas de la bandeja): para la tarjeta «Central».</summary>
    public static Task<int> PendientesAsync(PosDbContext db, CancellationToken ct = default) => db.PorSubir.CountAsync(ct);

    private static async Task<IReadOnlyList<ValorDeFila>?> LeerFilaAsync(SqliteConnection conexion, SqliteTransaction transaccion, TablaDeLaTienda tabla,
        IReadOnlyList<ValorDeFila> llave, CancellationToken ct)
    {
        await using var leer = conexion.CreateCommand();
        leer.Transaction = transaccion;
        leer.CommandText = tabla.Leer;
        for (var i = 0; i < llave.Count; i++)
            leer.Parameters.AddWithValue($"$k{i}", llave[i].ParaSqlite);
        await using var lector = await leer.ExecuteReaderAsync(ct);
        if (!await lector.ReadAsync(ct))
            return null;
        var valores = new ValorDeFila[tabla.Columnas.Count];
        for (var i = 0; i < valores.Length; i++)
        {
            try
            {
                valores[i] = ValorDeFila.DeSqlite(lector.GetValue(i));
            }
            catch (ArgumentException)
            {
                // Un real infinito, o algo que SQLite no da: la tabla y la columna, nunca el valor.
                throw new LoteQueNoSeArma(tabla.Nombre, tabla.Columnas[i], "un valor no se puede mandar (por ejemplo, un real infinito)");
            }
        }
        return valores;
    }

    /// <summary>Lo que ocupa una fila en el JSON, más o menos (los bytes, en Base64).</summary>
    private static long Peso(IEnumerable<ValorDeFila> valores) => valores.Sum(v => BytesPorValor + v.Valor switch
    {
        null => 4,
        byte[] b => (b.Length + 2) / 3 * 4,
        string s => Encoding.UTF8.GetByteCount(s),
        _ => 20,
    });

    private static async Task<T?> EscalarAsync<T>(SqliteConnection conexion, SqliteTransaction transaccion, string sql, CancellationToken ct)
    {
        await using var comando = conexion.CreateCommand();
        comando.Transaction = transaccion;
        comando.CommandText = sql;
        return await comando.ExecuteScalarAsync(ct) is T valor ? valor : default;
    }

    /// <summary>De una tabla que viaja: sus columnas que suben (en el orden del modelo) y cómo leer una fila por su llave.</summary>
    private sealed record TablaDeLaTienda(string Nombre, IReadOnlyList<string> Columnas, string Leer)
    {
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, TablaDeLaTienda> Hechas = new(StringComparer.Ordinal);

        public static TablaDeLaTienda De(PosDbContext db, string nombre) => Hechas.GetOrAdd(nombre, _ =>
        {
            var entidad = db.Model.GetEntityTypes().SingleOrDefault(e => e.FindOwnership() is null && e.GetTableName() == nombre);
            if (entidad is null || !LoQueSubeAlCentral.Viaja(entidad.ClrType))
                throw new LoteQueNoSeArma(nombre, null, "la bandeja tiene una marca de una tabla que no viaja");
            var llave = entidad.FindPrimaryKey()!.Properties.Select(p => p.GetColumnName()).ToList();
            // La llave siempre, y lo que sube, en el orden del modelo.
            var columnas = entidad.GetProperties()
                .Where(p => llave.Contains(p.GetColumnName()) || LoQueSubeAlCentral.Sube(entidad.ClrType, p.Name))
                .Select(p => p.GetColumnName()).ToList();
            var leer = $"SELECT {string.Join(", ", columnas.Select(c => $"\"{c}\""))} FROM \"{nombre}\" WHERE "
                + string.Join(" AND ", llave.Select((c, i) => $"\"{c}\" = $k{i}"));
            return new TablaDeLaTienda(nombre, columnas, leer);
        });
    }
}

/// <summary>
/// Un lote que no se puede armar: una marca de una tabla que ya no viaja, una llave que no se entiende o un valor que no se puede mandar. Lleva
/// la tabla y la columna (nunca el valor): quien manda se detiene y lo dice.
/// </summary>
public sealed class LoteQueNoSeArma(string tabla, string? columna, string que)
    : Exception($"{que}: tabla «{tabla}»" + (columna is null ? "" : $", columna «{columna}»") + ".")
{
    public string Tabla { get; } = tabla;
    public string? Columna { get; } = columna;
}
