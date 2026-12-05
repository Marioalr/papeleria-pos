using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using PapeleriaPos.Datos.Central;
using PapeleriaPos.Nucleo.Central;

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
    /// Ninguno marca mientras exista la fila <see cref="SinMarcar"/> (lo que se aplica del central, sin eco).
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
                $"CREATE TRIGGER \"{Prefijo}{tabla}_alta\" AFTER INSERT ON \"{tabla}\" WHEN {Marcando} BEGIN {Marcar("NEW")}END";
            disparadores[$"{Prefijo}{tabla}_cambio"] =
                $"CREATE TRIGGER \"{Prefijo}{tabla}_cambio\" AFTER UPDATE OF {Lista(columnas)} ON \"{tabla}\" WHEN ({Distinta(columnas)}) AND {Marcando} BEGIN {Marcar("NEW")}END";
            disparadores[$"{Prefijo}{tabla}_baja"] =
                $"CREATE TRIGGER \"{Prefijo}{tabla}_baja\" AFTER DELETE ON \"{tabla}\" WHEN {Marcando} BEGIN {Marcar("OLD")}END";
            disparadores[$"{Prefijo}{tabla}_llave"] =
                $"CREATE TRIGGER \"{Prefijo}{tabla}_llave\" AFTER UPDATE OF {Lista(llave)} ON \"{tabla}\" WHEN ({Distinta(llave)}) AND {Marcando} BEGIN {Marcar("OLD")}END";
        }
        return disparadores;
    }

    /// <summary>La llave de la fila como la guarda <see cref="PorSubir.Llave"/>: un arreglo JSON con sus valores.</summary>
    /// <summary>La tabla de un disparador de la bandeja: su nombre sin el prefijo ni lo que hace («_alta», «_cambio»…).</summary>
    private static string TablaDelDisparador(string nombre) => nombre[Prefijo.Length..nombre.LastIndexOf('_')];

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
    /// <para>
    /// Encendida (paso 5): si un disparador que ya estaba cambió (otras columnas suben), lo que se escribió antes en esas columnas no se
    /// marcó, así que su tabla se marca completa; y las marcas de una tabla que ya no viaja se quitan (no se podrían mandar).
    /// <paramref name="antes"/> son los que había antes de quitarlos para migrar (<see cref="BaseDeDatos.PrepararAsync"/>); sin él, los
    /// que hay ahora.
    /// </para>
    /// </summary>
    public static async Task<(int Puestos, int Quitados)> AplicarAsync(PosDbContext db, bool encendida, CancellationToken ct = default,
        IReadOnlyDictionary<string, string>? antes = null)
    {
        if (!encendida && db.Database.CurrentTransaction is null && (await EnLaBaseAsync(db, ct)).Count == 0)
            return (0, 0);
        var queVan = encendida ? Disparadores(db.Model) : new Dictionary<string, string>();
        await using var transaccion = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(ct) : null;
        var hay = await EnLaBaseAsync(db, ct);
        if (encendida)
        {
            var cambiaron = queVan.Where(d => (antes ?? hay).TryGetValue(d.Key, out var era) && era != d.Value)
                .Select(d => TablaDelDisparador(d.Key)).Distinct(StringComparer.Ordinal).ToList();
            if (cambiaron.Count > 0)
            {
                db.GetService<ILoggerFactory>().CreateLogger(typeof(BandejaDelCentral).FullName!).LogWarning(
                    "Bandeja del central: cambió lo que sube de {Tablas}; se marcan completas para que el central quede igual.", string.Join(", ", cambiaron));
                await MigracionesQueEscriben.MarcarTablasAsync(db, cambiaron, ct);
            }
            // Los nombres salen del modelo, no de afuera.
            var viajan = db.Model.GetEntityTypes().Where(e => LoQueSubeAlCentral.Viaja(e.ClrType)).Select(e => $"'{e.GetTableName()}'").Distinct();
            var quitarLasQueNoViajan = $"DELETE FROM \"{Tabla}\" WHERE \"Tabla\" NOT IN ({string.Join(", ", viajan)})";
            await db.Database.ExecuteSqlRawAsync(quitarLasQueNoViajan, ct);
        }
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

    // ── La subida completa: la marca que dice que el central tiene todo (revisión del #287) ──────────────────────────────

    /// <summary>
    /// La marca de que el central ya tiene todo lo de esta base en una época (en <see cref="Secuencia"/>, que no sube): su nombre lleva
    /// la época (la de <see cref="IdentidadDeLaInstalacion.EpocaAsync"/>, la misma del encabezado de cada lote) y su valor es el
    /// <c>hasta</c> con que el central lo confirmó. Es positiva: sin ella no se manda lo marcado, se empieza por subir todo. Así una
    /// tienda que enciende la bandeja por primera vez, o una base de otra época (un respaldo restaurado), no sube solo lo de después.
    /// </summary>
    public const string SubidaCompleta = "bandeja:subida-completa:";

    /// <summary>
    /// La subida completa que está en camino: <see cref="EmpezarSubidaCompletaAsync"/> marcó todo en una época nueva y su valor es
    /// el último cambio que marcó. Cuando el central contesta un <c>hasta</c> que llega ahí (<see cref="ConfirmadoAsync"/>), pasa a
    /// ser <see cref="SubidaCompleta"/>.
    /// </summary>
    public const string SubiendoTodo = "bandeja:subiendo-todo:";

    /// <summary>
    /// Mientras esta fila existe, los disparadores no marcan (<see cref="SinMarcarAsync"/>): lo que la tienda aplica de lo que le
    /// manda el central no se le regresa (el eco).
    /// </summary>
    public const string SinMarcar = "bandeja:sin-marcar";

    /// <summary>
    /// Enciende la bandeja (pone sus disparadores). Si la base no tenía ninguno, estuvo apagada o nunca se encendió: lo que se
    /// escribió mientras no se marcó, así que se olvida la subida completa y el envío empieza otra vez por subir todo (el hueco al
    /// apagarla y encenderla). Igual si encuentra confirmada la fila <see cref="SinMarcar"/>, que quita. Al migrar no pasa por aquí:
    /// <see cref="BaseDeDatos.PrepararAsync"/> los quita y los repone en el mismo arranque, sin escrituras de la tienda en medio.
    /// </summary>
    public static async Task<(int Puestos, int Quitados)> EncenderAsync(PosDbContext db, CancellationToken ct = default)
    {
        await using var transaccion = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(ct) : null;
        // La fila del eco nunca se confirma; si una se quedó (un error de quien aplica lo del central), nada se marcaba mientras: es un
        // hueco, como apagarla.
        var seQuedo = await db.Database.ExecuteSqlRawAsync(QuitarSinMarcar, ct) > 0;
        if (seQuedo)
            db.GetService<ILoggerFactory>().CreateLogger(typeof(BandejaDelCentral).FullName!).LogWarning(
                "Bandeja del central: se quitó la fila «{Fila}» que se quedó confirmada; mientras estuvo nada se marcaba, así que hay que volver a subir todo.",
                SinMarcar);
        // Si falta cualquiera de los que pide el modelo (no solo todos), lo que se escribió en esas tablas no se marcó: también es un
        // hueco (paso 5). Al migrar no pasa: PrepararAsync los repone en el mismo arranque.
        var hay = await EnLaBaseAsync(db, ct);
        var faltan = Disparadores(db.Model).Keys.Count(n => !hay.ContainsKey(n));
        if (seQuedo || faltan > 0)
        {
            if (hay.Count > 0 && faltan > 0)
                db.GetService<ILoggerFactory>().CreateLogger(typeof(BandejaDelCentral).FullName!).LogWarning(
                    "Bandeja del central: faltaban {Faltan} de sus disparadores; lo que se escribió en esas tablas no se marcó, así que hay que volver a subir todo.",
                    faltan);
            await OlvidarLaSubidaCompletaAsync(db, ct);
        }
        var resultado = await AplicarAsync(db, encendida: true, ct);
        if (transaccion is not null)
            await transaccion.CommitAsync(ct);
        return resultado;
    }

    /// <summary>
    /// Apaga la bandeja (quita sus disparadores). Si estaban puestos, se olvida la subida completa: lo que se escriba mientras no se
    /// marca, así que al encenderla hay que volver a subir todo. Lo ya marcado se queda.
    /// </summary>
    public static async Task<(int Puestos, int Quitados)> ApagarAsync(PosDbContext db, CancellationToken ct = default)
    {
        await using var transaccion = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(ct) : null;
        var resultado = await AplicarAsync(db, encendida: false, ct);
        if (resultado.Quitados > 0)
            await OlvidarLaSubidaCompletaAsync(db, ct);
        if (transaccion is not null)
            await transaccion.CommitAsync(ct);
        return resultado;
    }

    /// <summary>
    /// El central perdió algo que la tienda ya no tiene (contestó un hueco por debajo de lo confirmado: se restauró el central): se olvida
    /// la subida completa y el envío empieza otra vez por subir todo, con época nueva (paso 5).
    /// </summary>
    public static Task<int> VolverASubirTodoAsync(PosDbContext db, CancellationToken ct = default) => OlvidarLaSubidaCompletaAsync(db, ct);

    /// <summary>Quita las marcas de la subida completa y de la que está en camino (y la de «apagada» de antes del #287).</summary>
    private static Task<int> OlvidarLaSubidaCompletaAsync(PosDbContext db, CancellationToken ct) =>
        db.Secuencias.Where(s => s.Nombre.StartsWith(SubidaCompleta) || s.Nombre.StartsWith(SubiendoTodo) || s.Nombre == "bandeja:apagada-en")
            .ExecuteDeleteAsync(ct);

    /// <summary>
    /// Empieza la subida completa (paso 5): en una transacción, una época nueva (el central aparta la réplica de la anterior y
    /// empieza otra desde 0, así que también se van las filas que se borraron mientras no se marcaba), se vacía la bandeja y se
    /// marca cada fila de cada tabla que viaja. Devuelve la época y el último cambio marcado: la subida acaba cuando el central
    /// contesta un <c>hasta</c> que llega ahí. Con la bandeja apagada no se puede: lo de después no se marcaría. Todo con SQL, sin
    /// <c>SaveChanges</c>: no guarda nada que el contexto tenga pendiente (revisión del #296).
    /// </summary>
    public static async Task<(Guid Epoca, long Hasta)> EmpezarSubidaCompletaAsync(PosDbContext db, CancellationToken ct = default)
    {
        await using var transaccion = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(ct) : null;
        if ((await EnLaBaseAsync(db, ct)).Count == 0)
            throw new InvalidOperationException("La bandeja del central está apagada: no se puede subir todo.");
        // No dos veces (paso 5): con una en camino en la época de hoy, esa; otra pediría una época nueva y apartaría otra réplica.
        if (await IdentidadDeLaInstalacion.EpocaAsync(db, ct) is { } deHoy
            && await db.Secuencias.Where(s => s.Nombre == SubiendoTodo + Nombre(deHoy)).Select(s => (long?)s.Valor).SingleOrDefaultAsync(ct) is { } enCamino)
            return (deHoy, enCamino);
        var epoca = Guid.NewGuid();
        var ahora = db.Reloj.GetUtcNow().UtcDateTime;
        if (await db.Instalacion.ExecuteUpdateAsync(u => u.SetProperty(i => i.Epoca, epoca).SetProperty(i => i.EpocaDesdeUtc, ahora), ct) == 0)
            throw new InvalidOperationException("La base todavía no dice de qué sucursal es: no tiene época.");
        await OlvidarLaSubidaCompletaAsync(db, ct);
        await db.PorSubir.ExecuteDeleteAsync(ct);
        foreach (var entidad in db.Model.GetEntityTypes().Where(e => LoQueSubeAlCentral.Viaja(e.ClrType)).OrderBy(e => e.GetTableName(), StringComparer.Ordinal))
        {
            var tabla = entidad.GetTableName()!;
            var llave = entidad.FindPrimaryKey()!.Properties.Select(p => p.GetColumnName());
            // Los nombres salen del modelo, no de afuera.
            var marcar = $"INSERT INTO \"{Tabla}\" (\"Tabla\", \"Llave\") SELECT '{tabla}', {Llave("t", llave)} FROM \"{tabla}\" AS t";
            await db.Database.ExecuteSqlRawAsync(marcar, ct);
        }
        var hasta = await UltimoCambioAsync(db, ct);
        await PonerMarcaAsync(db, SubiendoTodo + Nombre(epoca), hasta, ct);
        if (transaccion is not null)
            await transaccion.CommitAsync(ct);
        return (epoca, hasta);
    }

    /// <summary>
    /// Lo que contestó el central de un lote de esa época, con su <c>hasta</c> (dónde va el central). Si es la subida completa en
    /// camino y ya llegó a su último cambio, queda la marca de <see cref="SubidaCompleta"/>. Devuelve si se completó con esta.
    /// </summary>
    public static async Task<bool> ConfirmadoAsync(PosDbContext db, Guid epoca, long hasta, CancellationToken ct = default)
    {
        var enCamino = SubiendoTodo + Nombre(epoca);
        // Lo común (cada lote, sin subida completa en camino) solo lee: no toma el candado de escribir.
        if (!await db.Secuencias.AnyAsync(s => s.Nombre == enCamino && s.Valor <= hasta, ct))
            return false;
        await using var transaccion = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(ct) : null;
        if (await db.Secuencias.Where(s => s.Nombre == enCamino && s.Valor <= hasta).ExecuteDeleteAsync(ct) == 0)
            return false;
        await PonerMarcaAsync(db, SubidaCompleta + Nombre(epoca), hasta, ct);
        if (transaccion is not null)
            await transaccion.CommitAsync(ct);
        return true;
    }

    /// <summary>Pone una marca en <see cref="Secuencia"/> con SQL (sin <c>SaveChanges</c>), o le cambia el valor si ya estaba.</summary>
    private static Task PonerMarcaAsync(PosDbContext db, string nombre, long valor, CancellationToken ct) =>
        db.Database.ExecuteSqlAsync($"INSERT INTO \"Secuencias\" (\"Nombre\", \"Valor\") VALUES ({nombre}, {valor}) ON CONFLICT (\"Nombre\") DO UPDATE SET \"Valor\" = excluded.\"Valor\"", ct);

    /// <summary>El <c>hasta</c> con que el central confirmó la subida completa de la época de hoy; vacío si no la tiene.</summary>
    public static async Task<long?> SubidaCompletaAsync(PosDbContext db, CancellationToken ct = default) =>
        await IdentidadDeLaInstalacion.EpocaAsync(db, ct) is { } epoca
            ? await db.Secuencias.Where(s => s.Nombre == SubidaCompleta + Nombre(epoca)).Select(s => (long?)s.Valor).SingleOrDefaultAsync(ct)
            : null;

    private static string Nombre(Guid epoca) => epoca.ToString("D");

    /// <summary>
    /// El último cambio que se marcó en la bandeja (el contador de <see cref="PorSubir"/>, aunque ya se hayan subido y quitado). Solo crece:
    /// si algo dice que el central tiene más que esto, la base regresó en el tiempo (paso 5).
    /// </summary>
    public static async Task<long> UltimoCambioAsync(PosDbContext db, CancellationToken ct = default)
    {
        const string ultimo = "SELECT coalesce((SELECT \"seq\" FROM \"sqlite_sequence\" WHERE \"name\" = '" + Tabla + "'), 0) AS \"Value\"";
        return await db.Database.SqlQueryRaw<long>(ultimo).SingleAsync(ct);
    }

    /// <summary>Lo que hace quien envía (paso 5) antes de cada lote.</summary>
    public enum QueSeEnvia
    {
        /// <summary>Nada: el modo de prueba, la bandeja apagada o una base sin sucursal.</summary>
        Nada,
        /// <summary>Primero subir todo (<see cref="EmpezarSubidaCompletaAsync"/>): el central no lo tiene en esta época.</summary>
        SubirTodo,
        /// <summary>Lo marcado en la bandeja: la subida completa ya se hizo o va en camino.</summary>
        LoMarcado,
    }

    /// <summary>
    /// Qué se manda al central y, si no es lo marcado, por qué. Se niega por omisión:
    /// <list type="bullet">
    /// <item>En el modo de prueba nada: su base no es la de la tienda, y una base copiada se lleva lo que tenía en la bandeja.</item>
    /// <item>Con la bandeja apagada nada: lo que se escribe no se marca.</item>
    /// <item>Sin la marca de la subida completa de esta época (ni una en camino), primero se sube todo.</item>
    /// </list>
    /// </summary>
    public static async Task<(QueSeEnvia Que, string? PorQue)> QueSeEnviaAsync(PosDbContext db, bool modoPrueba, CancellationToken ct = default)
    {
        if (modoPrueba)
            return (QueSeEnvia.Nada, "Modo de prueba: su base no es la de la tienda y nada sube al central.");
        if ((await EnLaBaseAsync(db, ct)).Count == 0)
            return (QueSeEnvia.Nada, "La bandeja del central está apagada: lo que se escribe no se marca.");
        if (await IdentidadDeLaInstalacion.EpocaAsync(db, ct) is not { } epoca)
            return (QueSeEnvia.Nada, "La base todavía no dice de qué sucursal es.");
        var (completa, enCamino) = (SubidaCompleta + Nombre(epoca), SubiendoTodo + Nombre(epoca));
        return await db.Secuencias.AnyAsync(s => s.Nombre == completa || s.Nombre == enCamino, ct)
            ? (QueSeEnvia.LoMarcado, null)
            : (QueSeEnvia.SubirTodo, "El central no tiene todo lo de esta época (la bandeja se encendió por primera vez, estuvo apagada o la base es de otra época): primero se sube todo.");
    }

    /// <summary>
    /// Aplica lo que llega del central sin marcarlo (el eco): pone <see cref="SinMarcar"/> dentro de la transacción, corre
    /// <paramref name="aplicar"/> y la quita antes de confirmar. Con SQLite solo escribe una conexión a la vez y la fila no se
    /// confirma nunca, así que solo lo de <paramref name="aplicar"/> deja de marcarse: lo que escriba la tienda espera el candado y
    /// sí se marca. Si algo falla, la transacción se deshace con la fila. Abre la transacción si no hay una.
    /// <para>
    /// La fila no se puede quedar (revisión del #296): si se quedara, nada de la tienda se marcaría. Se quita siempre, aunque
    /// <paramref name="aplicar"/> falle; si <paramref name="aplicar"/> confirmó o cambió la transacción (y con ella la fila), se quita
    /// igual y truena; y <see cref="EncenderAsync"/> la quita si la encuentra.
    /// </para>
    /// </summary>
    public static async Task SinMarcarAsync(PosDbContext db, Func<Task> aplicar, CancellationToken ct = default)
    {
        await using var propia = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(ct) : null;
        var transaccion = db.Database.CurrentTransaction;
        try
        {
            await db.Database.ExecuteSqlRawAsync(PonerSinMarcar, ct);
            await aplicar();
        }
        finally
        {
            await db.Database.ExecuteSqlRawAsync(QuitarSinMarcar, CancellationToken.None);
        }
        if (!ReferenceEquals(db.Database.CurrentTransaction, transaccion))
            throw new InvalidOperationException(
                "Lo que se aplicó del central cambió la transacción: lo de en medio pudo quedar sin marcar. La fila «" + SinMarcar + "» ya se quitó.");
        if (propia is not null)
            await propia.CommitAsync(ct);
    }

    private const string PonerSinMarcar = "INSERT INTO \"Secuencias\" (\"Nombre\", \"Valor\") VALUES ('" + SinMarcar + "', 0)";
    private const string QuitarSinMarcar = "DELETE FROM \"Secuencias\" WHERE \"Nombre\" = '" + SinMarcar + "'";

    /// <summary>La condición de cada disparador: no marca mientras exista <see cref="SinMarcar"/>.</summary>
    private const string Marcando = "NOT EXISTS (SELECT 1 FROM \"Secuencias\" WHERE \"Nombre\" = '" + SinMarcar + "')";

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

    // ── El cuadre: marcar lo que no coincide (docs/propuestas/central-cuadre.md, «Cuando no coincide») ──────────────────

    /// <summary>Cuántas llaves se marcan en cada transacción: entre una y otra pasa el cobro que esperaba el candado.</summary>
    private const int LlavesPorTransaccion = 500;

    /// <summary>
    /// Con más filas de la tienda por marcar que estas, ya no se marcan una por una: la tabla entera, de una sola orden. Es lo más que
    /// trae un detalle; de ahí para arriba, guardar cada llave en memoria y escribirla suelta cuesta más que marcar todo.
    /// </summary>
    public const int LlavesSueltasMaximas = ContratoDelCuadre.LlavesDelDetalleMaximas;

    /// <summary>
    /// Marca en la bandeja las filas de <paramref name="tabla"/> con esas llaves, existan o no: la que existe sube como está y la que no,
    /// como borrada. La que ya estaba marcada se queda con su marca. Es lo único que el cuadre escribe: nunca toca la tabla.
    /// <para>
    /// Las llaves vienen de fuera (del detalle que contesta el central), así que solo se marca la que tiene la forma de una llave de esa
    /// tabla: tantos valores como columnas tiene su llave, ninguno nulo y cada uno del tipo de su columna. Es la misma regla con que se
    /// revisa un lote antes de mandarlo (<see cref="AplicadorDeLotes.Revisar"/>): una marca con otra forma armaría un lote que no pasa, y
    /// la subida se detendría. Las que no la tienen se saltan y se cuentan. Los valores van como parámetros, nunca en el texto de la
    /// consulta.
    /// </para>
    /// </summary>
    /// <returns>Cuántas marcas nuevas puso y cuántas llaves se saltó por su forma.</returns>
    public static async Task<(int Marcadas, int Saltadas)> MarcarLlavesAsync(PosDbContext db, string tabla,
        IEnumerable<IReadOnlyList<ValorDeFila>> llaves, CancellationToken ct = default)
    {
        // El nombre que llega solo se busca entre los del modelo; a la consulta va el del modelo.
        var entidad = db.Model.GetEntityTypes()
                .SingleOrDefault(e => e.FindOwnership() is null && e.GetTableName() == tabla && LoQueSubeAlCentral.Viaja(e.ClrType))
            ?? throw new ArgumentException("No es una tabla que suba al central.", nameof(tabla));
        var regla = new AplicadorDeLotes.TablaDeLaReplica(entidad);
        var tipos = regla.Llave.Select(columna => regla.Tipos[columna].Tipo).ToList();
        var buenas = new List<IReadOnlyList<ValorDeFila>>();
        var saltadas = 0;
        foreach (var llave in llaves)
        {
            // Los bytes no caben en json_array: ninguna tabla que viaja los tiene en su llave.
            if (llave is not null && llave.Count == tipos.Count
                && !llave.Where((valor, i) => valor.Valor is null or byte[] || valor.Valor.GetType() != tipos[i]).Any())
                buenas.Add(llave);
            else
                saltadas++;
        }

        var marcadas = 0;
        var marcar = $"INSERT INTO \"{Tabla}\" (\"Tabla\", \"Llave\") VALUES ('{regla.Nombre}', "
            + $"json_array({string.Join(", ", tipos.Select((_, i) => $"$k{i}"))})) ON CONFLICT (\"Tabla\", \"Llave\") DO NOTHING";
        foreach (var grupo in buenas.Chunk(LlavesPorTransaccion))
        {
            await using var transaccion = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(ct) : null;
            await using var comando = db.Database.GetDbConnection().CreateCommand();
            comando.Transaction = db.Database.CurrentTransaction!.GetDbTransaction();
            comando.CommandText = marcar;
            for (var i = 0; i < tipos.Count; i++)
            {
                var parametro = comando.CreateParameter();
                parametro.ParameterName = $"$k{i}";
                comando.Parameters.Add(parametro);
            }
            foreach (var llave in grupo)
            {
                for (var i = 0; i < tipos.Count; i++)
                    comando.Parameters[i].Value = llave[i].Valor;
                marcadas += await comando.ExecuteNonQueryAsync(ct);
            }
            if (transaccion is not null)
                await transaccion.CommitAsync(ct);
        }
        return (marcadas, saltadas);
    }

    /// <summary>
    /// Con el detalle que contestó el central de una tabla (las llaves que él tiene en los tramos que no coinciden, con la huella de cada
    /// fila), marca lo distinto: la fila que la tienda tiene y el central no, la que los dos tienen con otra huella y la que solo tiene el
    /// central (sube como borrada). Lee la tabla de la tienda una vez, de un mismo momento y sin el candado de escritura; quien llama no
    /// trae una transacción en curso. Las filas se comparan como están ahora, no como estaban en el instante del cuadre: lo que cambió
    /// después ya tiene su marca, y una marca de más no hace daño (sube una fila que el central ya tenía igual).
    /// <para>
    /// Al detalle no se le cree más que eso: una llave que no es de la tabla, o que no cae en el tramo que dice, solo puede acabar en
    /// una marca (<see cref="MarcarLlavesAsync"/> revisa su forma), nunca en un cambio a la tabla.
    /// </para>
    /// <para>
    /// Si las filas de la tienda por marcar pasan de <paramref name="llavesSueltasMaximas"/> (al central le falta casi toda una tabla
    /// grande), se marca la tabla entera de una sola orden, y por llave solo lo que el central tiene de más.
    /// </para>
    /// </summary>
    /// <returns>Cuántas marcas nuevas puso y cuántas llaves se saltó por su forma.</returns>
    public static async Task<(int Marcadas, int Saltadas)> MarcarLoDistintoAsync(PosDbContext db, DetalleDeUnaTabla delCentral,
        CancellationToken ct = default, int llavesSueltasMaximas = LlavesSueltasMaximas)
    {
        // El nombre que llega solo se busca entre los del modelo.
        var tabla = ResumenDeLaBase.Tablas.FirstOrDefault(t => string.Equals(t.Nombre, delCentral.Tabla, StringComparison.Ordinal))
            ?? throw new ArgumentException("No es una tabla que suba al central.", nameof(delCentral));
        // De cada tramo del detalle, lo que el central tiene: por la forma fija de su llave, la llave y la huella de la fila.
        var forma = new FormaFija();
        var suyas = new Dictionary<int, Dictionary<string, FilaDelDetalle>>();
        foreach (var tramo in delCentral.Tramos ?? [])
        {
            if (tramo is not { Tramo: >= 0 and < ContratoDelCuadre.Tramos })
                continue;
            if (!suyas.TryGetValue(tramo.Tramo, out var delTramo))
                suyas[tramo.Tramo] = delTramo = new Dictionary<string, FilaDelDetalle>(StringComparer.Ordinal);
            foreach (var fila in tramo.Llaves ?? [])
            {
                if (fila?.Llave is null)
                    continue;
                forma.Empezar();
                foreach (var valor in fila.Llave)
                    forma.Agregar(valor);
                delTramo[Convert.ToBase64String(forma.Escrito)] = fila;
            }
        }
        if (suyas.Count == 0)
            return (0, 0);

        var porMarcar = new List<IReadOnlyList<ValorDeFila>>();
        var entera = false;
        await ReportesDeVentas.EnUnMismoMomentoAsync(db, () =>
        {
            using var leer = ((SqliteConnection)db.Database.GetDbConnection()).CreateCommand();
            leer.Transaction = (SqliteTransaction)db.Database.CurrentTransaction!.GetDbTransaction();
            leer.CommandText = tabla.Leer;
            using var lector = leer.ExecuteReader();
            var valores = new object[tabla.Columnas.Count];
            var filas = 0L;
            while (lector.Read())
            {
                if ((++filas & 0xFFF) == 0)
                    ct.ThrowIfCancellationRequested();
                lector.GetValues(valores);
                forma.Empezar();
                foreach (var posicion in tabla.PosicionesDeLaLlave)
                    forma.Agregar(valores[posicion]);
                if (!suyas.TryGetValue(forma.Tramo(), out var delTramo))
                    continue;
                var llave = Convert.ToBase64String(forma.Escrito);
                forma.Empezar();
                foreach (var valor in valores)
                    forma.Agregar(valor);
                // El central la tiene igual: es la única que no se marca.
                if (delTramo.Remove(llave, out var suya) && suya.Huella == forma.Huella() || entera)
                    continue;
                if (porMarcar.Count >= llavesSueltasMaximas)
                {
                    // Ya son demasiadas: la tabla entera. Se sigue leyendo solo para saber qué tiene el central de más.
                    entera = true;
                    porMarcar.Clear();
                    continue;
                }
                porMarcar.Add(tabla.PosicionesDeLaLlave.Select(posicion => ValorDeFila.DeSqlite(valores[posicion])).ToList());
            }
            return Task.FromResult(filas);
        }, ct);
        // Lo que quedó solo lo tiene el central: se marca, y como aquí no existe sube «se borró».
        porMarcar.AddRange(suyas.Values.SelectMany(delTramo => delTramo.Values).Select(fila => fila.Llave));
        var deLaTabla = entera ? await MigracionesQueEscriben.MarcarTablasAsync(db, [tabla.Nombre], ct) : 0;
        var (marcadas, saltadas) = await MarcarLlavesAsync(db, tabla.Nombre, porMarcar, ct);
        return (marcadas + deLaTabla, saltadas);
    }

    /// <summary>Los disparadores de la bandeja que tiene la base, por nombre (para las pruebas y el estado).</summary>
    public static async Task<IReadOnlyDictionary<string, string>> EnLaBaseAsync(PosDbContext db, CancellationToken ct = default) =>
        (await db.Database.SqlQueryRaw<DisparadorEnLaBase>(
                "SELECT \"name\" AS \"Nombre\", \"sql\" AS \"Sql\" FROM \"sqlite_master\" WHERE \"type\" = 'trigger' AND \"name\" LIKE 'PorSubir\\_%' ESCAPE '\\'")
            .ToListAsync(ct)).ToDictionary(d => d.Nombre, d => d.Sql, StringComparer.Ordinal);

    private sealed record DisparadorEnLaBase(string Nombre, string Sql);
}
