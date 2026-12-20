using System.Collections.Concurrent;
using System.Globalization;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.Logging;

namespace PapeleriaPos.Datos.Central;

/// <summary>
/// Las réplicas de las sucursales en el central (docs/propuestas/central-subida-y-cuadre.md, decisión 1 y «Los archivos del central»):
/// <c>sucursales/&lt;id&gt;/replica.db</c>, un <see cref="PosDbContext"/> migrado con las migraciones de siempre y nada más. Nada de lo
/// que la tienda hace al preparar su base (<see cref="BaseDeDatos.PrepararAsync"/>: numerar impresiones, limpiar nombres, permisos de
/// fábrica, su identidad) corre aquí, y nunca lleva los disparadores de la bandeja. Además tiene <see cref="TablaRecibido"/>: la época y
/// hasta dónde va, que se escribe en la misma transacción que cada lote.
/// <para>
/// Se migran al arrancar el central (<see cref="PrepararLasQueHayAsync"/>), antes de atender, y una nueva sale de una plantilla ya
/// migrada (<see cref="ArchivoPlantilla"/>). Migrar no se cancela a la mitad.
/// </para>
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

    /// <summary>Una réplica vacía ya migrada, en la carpeta de datos: de ella sale cada réplica nueva.</summary>
    public const string ArchivoPlantilla = "plantilla-replica.db";

    private readonly string _carpeta;
    private readonly TimeProvider _reloj;
    private readonly Func<string, CancellationToken, Task> _migrarNueva;
    private readonly ILogger? _registro;
    private readonly ConcurrentDictionary<string, bool> _revisadas = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, string> _danadas = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _plantilla = new(1, 1);

    /// <param name="carpeta">La carpeta de datos del central.</param>
    /// <param name="reloj">La hora (para la carpeta de una réplica apartada dos veces).</param>
    /// <param name="migrarNueva">
    /// Cómo se hace una réplica nueva (un archivo que todavía no existe), ya migrada. Por omisión, una copia de la plantilla del central;
    /// las pruebas copian la suya.
    /// </param>
    /// <param name="registro">Registro opcional para avisos al preparar una réplica.</param>
    public ReplicasDelCentral(string carpeta, TimeProvider? reloj = null, Func<string, CancellationToken, Task>? migrarNueva = null,
        ILogger? registro = null)
    {
        _carpeta = carpeta;
        _reloj = reloj ?? TimeProvider.System;
        _migrarNueva = migrarNueva ?? CopiarPlantillaAsync;
        _registro = registro;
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

    /// <summary>
    /// La cadena de conexión de solo lectura de una réplica (panel del central, paso P2): sin pool, sin referencias y con
    /// <see cref="SqliteOpenMode.ReadOnly"/> para que la base nunca se modifique al leerla.
    /// </summary>
    public static string CadenaSoloLectura(string ruta) =>
        new SqliteConnectionStringBuilder
        {
            DataSource = ruta,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false,
            ForeignKeys = false,
        }.ToString();

    /// <summary>Lo mismo que hace el central con una base vacía: las migraciones del POS, en WAL, y nada más. No se cancela a la mitad.</summary>
    public static async Task MigrarAsync(string ruta, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        await using var db = new PosDbContext(BaseDeDatos.Opciones(Cadena(ruta)));
        await db.Database.MigrateAsync(CancellationToken.None);
        await db.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;", CancellationToken.None);
    }

    /// <summary>
    /// Pone una réplica que ya existe al día, como la tienda pone su base (<see cref="BaseDeDatos.PrepararAsync"/>, pero sin nada más): primero
    /// le quita los disparadores de la bandeja si trajera (una copia de la base de una tienda) y vacía las columnas que no suben al central
    /// (<see cref="LoQueSubeAlCentral.NoSuben"/>) con <c>secure_delete</c> antes de cualquier lote o consulta; después quita el candado de una
    /// migración que se cortó, y luego la migra si le falta algo. Una vez empezado no se cancela: una migración cortada a la mitad deja la
    /// base sin poder abrirse. Devuelve las columnas que traían datos y se vaciaron (solo tabla y columna, nunca su contenido).
    /// </summary>
    public static async Task<IReadOnlyList<ColumnaVaciada>> PrepararAsync(string ruta, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        IReadOnlyList<ColumnaVaciada> vaciadas = [];
        await using (var conexion = new SqliteConnection(Cadena(ruta)))
        {
            await conexion.OpenAsync(CancellationToken.None);
            if (await DisparadoresAsync(conexion, CancellationToken.None) > 0)
            {
                await using (var seguro = conexion.CreateCommand())
                {
                    seguro.CommandText = BaseDeDatos.LoBorradoEnCeros;
                    await seguro.ExecuteNonQueryAsync(CancellationToken.None);
                }
                BandejaDelCentral.QuitarDeUnaCopia(conexion);
                vaciadas = await VaciarLoQueNoSubeAsync(conexion, CancellationToken.None);
                await using var wal = conexion.CreateCommand();
                wal.CommandText = "PRAGMA wal_checkpoint(TRUNCATE);";
                await wal.ExecuteNonQueryAsync(CancellationToken.None);
            }
        }
        BaseDeDatos.QuitarCandadoDeMigraciones(Cadena(ruta));
        await using var db = new PosDbContext(BaseDeDatos.Opciones(Cadena(ruta)));
        if ((await db.Database.GetPendingMigrationsAsync(CancellationToken.None)).Any())
            await db.Database.MigrateAsync(CancellationToken.None);
        PermisosDelCentral.Base(ruta);
        return vaciadas;
    }

    /// <summary>
    /// Al arrancar el central, antes de atender: pone al día cada réplica vigente (<see cref="PrepararAsync"/>). Las apartadas no se tocan.
    /// Una que no se puede no detiene a las demás: si no es SQLite, se aparta (la sucursal vuelve a subir); si está dañada, se queda y su
    /// sucursal recibe 503 (<see cref="ReplicaDanada"/>) hasta que alguien la revise. Devuelve lo que no se pudo, por sucursal, en palabras.
    /// </summary>
    public async Task<IReadOnlyList<(Guid Sucursal, string Problema)>> PrepararLasQueHayAsync(CancellationToken ct = default)
    {
        var problemas = new List<(Guid, string)>();
        var sucursales = Path.Combine(_carpeta, CarpetaSucursales);
        if (!Directory.Exists(sucursales))
            return problemas;
        foreach (var carpeta in Directory.GetDirectories(sucursales))
        {
            var ruta = Path.Combine(carpeta, Archivo);
            if (!File.Exists(ruta) || !Guid.TryParse(Path.GetFileName(carpeta), out var sucursal))
                continue;
            if (!EsSqlite(ruta))
            {
                var apartada = Apartar(sucursal, Guid.Empty);
                problemas.Add((sucursal, $"Su réplica no era una base de SQLite: se apartó en {apartada}. La sucursal vuelve a subir todo."));
                continue;
            }
            try
            {
                var vaciadas = await PrepararAsync(ruta, ct);
                _revisadas[ruta] = true;
                if (vaciadas.Count > 0)
                    await AvisarVaciadasAsync(sucursal, vaciadas);
            }
            catch (Exception ex) when (ex is SqliteException or IOException or InvalidOperationException)
            {
                _danadas[ruta] = ex.Message;
                problemas.Add((sucursal, $"Su réplica ({ruta}) no se pudo poner al día: {ex.Message} Sus lotes reciben 503 hasta que se revise."));
            }
        }
        return problemas;
    }

    /// <summary>
    /// Si el archivo empieza como una base de SQLite («SQLite format 3»). Uno vacío o de otra cosa, no. Se abre sin estorbar: la réplica
    /// puede estar abierta en otra conexión (un cuadre, alguien que la lee), y en Windows abrirla solo para leer, sin dejar que otros
    /// escriban, falla mientras SQLite la tenga abierta.
    /// </summary>
    public static bool EsSqlite(string ruta)
    {
        Span<byte> cabecera = stackalloc byte[16];
        using var archivo = new FileStream(ruta, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return archivo.ReadAtLeast(cabecera, 16, throwOnEndOfStream: false) == 16 && cabecera.SequenceEqual("SQLite format 3\0"u8);
    }

    /// <summary>
    /// Crea la réplica de una época, vacía: sale de la plantilla en un archivo aparte y se pone en su lugar ya completa, así un corte a la
    /// mitad no deja una réplica a medias. No debe haber otra en su lugar (<see cref="Apartar"/>).
    /// </summary>
    public async Task CrearAsync(Guid sucursal, Guid epoca, CancellationToken ct)
    {
        var ruta = RutaDe(sucursal);
        if (File.Exists(ruta))
            throw new InvalidOperationException($"Ya hay una réplica en {ruta}: primero se aparta.");
        PermisosDelCentral.Carpeta(Path.Combine(_carpeta, CarpetaSucursales));
        PermisosDelCentral.Carpeta(CarpetaDe(sucursal));
        var nueva = ruta + ".nueva";
        BorrarConCompania(nueva);
        await _migrarNueva(nueva, ct);
        await using (var conexion = new SqliteConnection(Cadena(nueva)))
        {
            await conexion.OpenAsync(CancellationToken.None);
            await using var comando = conexion.CreateCommand();
            comando.CommandText =
                $"CREATE TABLE \"{TablaRecibido}\" (\"Id\" INTEGER NOT NULL PRIMARY KEY CHECK (\"Id\" = 1), \"Sucursal\" TEXT NOT NULL, "
                + "\"Epoca\" TEXT NOT NULL, \"Hasta\" INTEGER NOT NULL, \"RecibidoUtc\" TEXT NULL); "
                + $"INSERT INTO \"{TablaRecibido}\" VALUES (1, $sucursal, $epoca, 0, NULL); PRAGMA wal_checkpoint(TRUNCATE);";
            comando.Parameters.AddWithValue("$sucursal", sucursal.ToString("D"));
            comando.Parameters.AddWithValue("$epoca", epoca.ToString("D"));
            await comando.ExecuteNonQueryAsync(CancellationToken.None);
        }
        foreach (var compania in new[] { "-wal", "-shm" })
            if (File.Exists(nueva + compania))
                File.Delete(nueva + compania);
        File.Move(nueva, ruta);
        PermisosDelCentral.Base(ruta);
        _revisadas[ruta] = true;
    }

    /// <summary>
    /// Copia la plantilla del central en <paramref name="ruta"/>, en WAL. La plantilla se hace la primera vez, y otra vez cuando el programa
    /// trae migraciones nuevas: una réplica nueva no espera las 180 migraciones.
    /// </summary>
    private async Task CopiarPlantillaAsync(string ruta, CancellationToken ct)
    {
        var plantilla = Path.Combine(_carpeta, ArchivoPlantilla);
        await _plantilla.WaitAsync(ct);
        try
        {
            var alDia = false;
            if (File.Exists(plantilla))
            {
                await using var db = new PosDbContext(BaseDeDatos.Opciones(Cadena(plantilla)));
                alDia = !(await db.Database.GetPendingMigrationsAsync(CancellationToken.None)).Any();
            }
            if (!alDia)
            {
                var armando = plantilla + ".armando";
                BorrarConCompania(armando);
                await MigrarAsync(armando, ct);
                // Un solo archivo, sin -wal que copiar.
                await using (var conexion = new SqliteConnection(Cadena(armando)))
                {
                    await conexion.OpenAsync(CancellationToken.None);
                    await using var comando = conexion.CreateCommand();
                    comando.CommandText = "PRAGMA journal_mode=DELETE;";
                    await comando.ExecuteNonQueryAsync(CancellationToken.None);
                }
                BorrarConCompania(plantilla);
                File.Move(armando, plantilla);
                PermisosDelCentral.Base(plantilla);
            }
            File.Copy(plantilla, ruta);
        }
        finally
        {
            _plantilla.Release();
        }
        await using var nueva = new SqliteConnection(Cadena(ruta));
        await nueva.OpenAsync(CancellationToken.None);
        await using var wal = nueva.CreateCommand();
        wal.CommandText = "PRAGMA journal_mode=WAL;";
        await wal.ExecuteNonQueryAsync(CancellationToken.None);
    }

    /// <summary>
    /// La época de la réplica vigente de una sucursal, o nada si no tiene (o <see cref="Guid.Empty"/> si el archivo no es una réplica: se
    /// aparta como cualquier otra).
    /// </summary>
    public async Task<Guid?> EpocaDeAsync(Guid sucursal, CancellationToken ct)
    {
        var ruta = RutaDe(sucursal);
        if (!File.Exists(ruta))
            return null;
        // Un archivo que no es SQLite no es una réplica: se aparta como cualquier otra.
        if (!EsSqlite(ruta))
            return Guid.Empty;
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

    /// <summary>Cuántas réplicas apartadas tiene una sucursal (una carpeta por época).</summary>
    public int Apartadas(Guid sucursal)
    {
        var apartadas = Path.Combine(CarpetaDe(sucursal), CarpetaApartadas);
        return Directory.Exists(apartadas) ? Directory.GetDirectories(apartadas).Length : 0;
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
        PermisosDelCentral.Carpeta(Path.Combine(CarpetaDe(sucursal), CarpetaApartadas));
        var destino = Path.Combine(CarpetaDe(sucursal), CarpetaApartadas, epoca.ToString("D"));
        if (Directory.Exists(destino))
            destino += "-" + _reloj.GetUtcNow().UtcDateTime.ToString("yyyyMMddHHmmssfff", CultureInfo.InvariantCulture);
        PermisosDelCentral.Carpeta(destino);
        foreach (var compania in new[] { "", "-wal", "-shm" })
            if (File.Exists(ruta + compania))
                File.Move(ruta + compania, Path.Combine(destino, Archivo + compania));
        _revisadas.TryRemove(ruta, out _);
        _danadas.TryRemove(ruta, out _);
        return Path.GetRelativePath(_carpeta, destino);
    }

    /// <summary>Las réplicas apartadas de una sucursal: su carpeta (relativa a la carpeta de datos), cuándo se apartó y cuánto pesa.</summary>
    public IReadOnlyList<(string Carpeta, DateTime ApartadaUtc, long Bytes)> ListarApartadas(Guid sucursal)
    {
        var apartadas = Path.Combine(CarpetaDe(sucursal), CarpetaApartadas);
        if (!Directory.Exists(apartadas))
            return [];
        return Directory.GetDirectories(apartadas).Select(d => (Path.GetRelativePath(_carpeta, d), Directory.GetCreationTimeUtc(d),
                Directory.EnumerateFiles(d).Sum(f => new FileInfo(f).Length)))
            .OrderBy(a => a.Item2).ToList();
    }

    /// <summary>
    /// Borra la carpeta de una réplica apartada (a mano, con <c>central-apartadas --borrar</c>; nunca sola). Solo una que esté dentro de
    /// <c>apartadas</c> de esa sucursal. Devuelve si había algo que borrar.
    /// </summary>
    public bool BorrarApartada(Guid sucursal, string nombre)
    {
        var apartadas = Path.GetFullPath(Path.Combine(CarpetaDe(sucursal), CarpetaApartadas));
        var carpeta = Path.GetFullPath(Path.Combine(apartadas, nombre));
        if (Path.GetDirectoryName(carpeta) != apartadas || !Directory.Exists(carpeta))
            return false;
        Directory.Delete(carpeta, recursive: true);
        return true;
    }

    /// <summary>
    /// Abre la réplica vigente de una sucursal para leerla o escribirle. Si en este proceso todavía no se revisó (una que no estaba al
    /// arrancar), la pone al día primero (<see cref="PrepararAsync"/>, que no se cancela a la mitad).
    /// </summary>
    public async Task<SqliteConnection> AbrirAsync(Guid sucursal, CancellationToken ct)
    {
        var ruta = RutaDe(sucursal);
        if (_danadas.TryGetValue(ruta, out var problema))
            throw new ReplicaDanada(sucursal, problema);
        if (!_revisadas.ContainsKey(ruta))
        {
            IReadOnlyList<ColumnaVaciada> vaciadas;
            try
            {
                vaciadas = await PrepararAsync(ruta, ct);
            }
            catch (Exception ex) when (ex is SqliteException or IOException or InvalidOperationException)
            {
                _danadas[ruta] = ex.Message;
                throw new ReplicaDanada(sucursal, ex.Message);
            }
            _revisadas[ruta] = true;
            if (vaciadas.Count > 0)
                await AvisarVaciadasAsync(sucursal, vaciadas);
        }
        var abierta = new SqliteConnection(Cadena(ruta));
        await abierta.OpenAsync(ct);
        BaseDeDatos.Ajustar(abierta);
        return abierta;
    }

    /// <summary>
    /// Abre la réplica vigente de una sucursal estrictamente en modo de solo lectura (panel del central, paso P2): nunca la migra ni
    /// escribe nada en ella, nunca lee una réplica apartada y devuelve <c>null</c> si el archivo aún no existe. Si está marcada como
    /// dañada, no es una base de SQLite o no se deja abrir, lanza <see cref="ReplicaDanada"/>.
    /// </summary>
    public async Task<SqliteConnection?> AbrirSoloLecturaAsync(Guid sucursal, CancellationToken ct = default)
    {
        var ruta = RutaDe(sucursal);
        if (_danadas.TryGetValue(ruta, out var problema))
            throw new ReplicaDanada(sucursal, problema);
        if (!File.Exists(ruta))
            return null;
        if (!EsSqlite(ruta))
            throw new ReplicaDanada(sucursal, "El archivo de la réplica no es una base de SQLite.");

        SqliteConnection? abierta = null;
        try
        {
            abierta = new SqliteConnection(CadenaSoloLectura(ruta));
            await abierta.OpenAsync(ct);
            await using var ajustes = abierta.CreateCommand();
            ajustes.CommandText = "PRAGMA query_only = 1; PRAGMA busy_timeout = 5000;";
            await ajustes.ExecuteNonQueryAsync(ct);
            return abierta;
        }
        catch (Exception ex) when (ex is SqliteException or IOException)
        {
            if (abierta is not null)
                await abierta.DisposeAsync();
            throw new ReplicaDanada(sucursal, ex.Message);
        }
    }

    /// <summary>Cuántos disparadores tiene una base (en una réplica, ninguno).</summary>
    public static async Task<long> DisparadoresAsync(SqliteConnection conexion, CancellationToken ct = default)
    {
        await using var comando = conexion.CreateCommand();
        comando.CommandText = "SELECT count(*) FROM \"sqlite_master\" WHERE \"type\" = 'trigger'";
        return (long)(await comando.ExecuteScalarAsync(ct))!;
    }

    private sealed record ColumnaQueNoSube(string Tabla, string Columna, string VacioSql);

    private static readonly Lazy<IReadOnlyList<ColumnaQueNoSube>> NoSuben = new(() =>
    {
        using var db = new PosDbContext(BaseDeDatos.Opciones("Data Source=:memory:"));
        var lista = new List<ColumnaQueNoSube>();
        foreach (var (tipo, propiedades) in LoQueSubeAlCentral.NoSuben)
        {
            var entidad = db.Model.FindEntityType(tipo)!;
            var tabla = entidad.GetTableName()!;
            foreach (var propiedad in propiedades.Order(StringComparer.Ordinal))
            {
                var p = entidad.FindProperty(propiedad)!;
                var vacio = p.IsNullable ? "NULL" : VacioSql(p);
                lista.Add(new ColumnaQueNoSube(tabla, p.GetColumnName(), vacio));
            }
        }
        return lista.OrderBy(c => c.Tabla, StringComparer.Ordinal).ThenBy(c => c.Columna, StringComparer.Ordinal).ToList();
    });

    private static string VacioSql(IProperty propiedad)
    {
        var mapeo = propiedad.GetRelationalTypeMapping();
        var tipo = Nullable.GetUnderlyingType(propiedad.ClrType) ?? propiedad.ClrType;
        object? valor = tipo == typeof(string) ? ""
            : tipo == typeof(byte[]) ? Array.Empty<byte>()
            : tipo.IsValueType ? Activator.CreateInstance(tipo)
            : null;
        return valor is not null ? mapeo.GenerateSqlLiteral(valor)
            : mapeo.GenerateProviderValueSqlLiteral(null);
    }

    /// <summary>
    /// Revisa que las columnas de <see cref="LoQueSubeAlCentral.NoSuben"/> estén vacías en <paramref name="conexion"/>. Si alguna no lo
    /// está, la vacía con <c>PRAGMA secure_delete = ON</c> y trunca el WAL para no dejar su contenido en las páginas libres del archivo.
    /// Si todas están vacías, solo lee (no escribe nada en la base). Devuelve qué tablas y columnas se vaciaron; nunca su contenido.
    /// </summary>
    public static async Task<IReadOnlyList<ColumnaVaciada>> VaciarLoQueNoSubeAsync(SqliteConnection conexion, CancellationToken ct = default)
    {
        var tablasEnBase = new HashSet<string>(StringComparer.Ordinal);
        await using (var leer = conexion.CreateCommand())
        {
            leer.CommandText = "SELECT \"name\" FROM \"sqlite_master\" WHERE \"type\" = 'table'";
            await using var lector = await leer.ExecuteReaderAsync(ct);
            while (await lector.ReadAsync(ct))
                tablasEnBase.Add(lector.GetString(0));
        }

        var porTabla = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var conDatos = new List<ColumnaQueNoSube>();
        foreach (var columna in NoSuben.Value)
        {
            if (!tablasEnBase.Contains(columna.Tabla))
                continue;
            if (!porTabla.TryGetValue(columna.Tabla, out var cols))
            {
                cols = new HashSet<string>(StringComparer.Ordinal);
                await using var info = conexion.CreateCommand();
                info.CommandText = $"SELECT \"name\" FROM pragma_table_info('{columna.Tabla.Replace("'", "''")}')";
                await using var lector = await info.ExecuteReaderAsync(ct);
                while (await lector.ReadAsync(ct))
                    cols.Add(lector.GetString(0));
                porTabla[columna.Tabla] = cols;
            }
            if (!cols.Contains(columna.Columna))
                continue;
            await using var existe = conexion.CreateCommand();
            existe.CommandText = $"SELECT EXISTS(SELECT 1 FROM \"{columna.Tabla}\" WHERE \"{columna.Columna}\" IS NOT {columna.VacioSql})";
            if (Convert.ToInt64(await existe.ExecuteScalarAsync(ct), CultureInfo.InvariantCulture) > 0)
                conDatos.Add(columna);
        }
        if (conDatos.Count == 0)
            return [];

        await using (var seguro = conexion.CreateCommand())
        {
            seguro.CommandText = BaseDeDatos.LoBorradoEnCeros;
            await seguro.ExecuteNonQueryAsync(CancellationToken.None);
        }
        await using (var transaccion = await conexion.BeginTransactionAsync(CancellationToken.None))
        {
            foreach (var columna in conDatos)
            {
                await using var vaciar = conexion.CreateCommand();
                vaciar.Transaction = (SqliteTransaction)transaccion;
                vaciar.CommandText = $"UPDATE \"{columna.Tabla}\" SET \"{columna.Columna}\" = {columna.VacioSql} "
                    + $"WHERE \"{columna.Columna}\" IS NOT {columna.VacioSql}";
                await vaciar.ExecuteNonQueryAsync(CancellationToken.None);
            }
            await transaccion.CommitAsync(CancellationToken.None);
        }
        await using (var wal = conexion.CreateCommand())
        {
            wal.CommandText = "PRAGMA wal_checkpoint(TRUNCATE);";
            await wal.ExecuteNonQueryAsync(CancellationToken.None);
        }
        return conDatos.Select(c => new ColumnaVaciada(c.Tabla, c.Columna)).ToList();
    }

    private async Task AvisarVaciadasAsync(Guid sucursal, IReadOnlyList<ColumnaVaciada> vaciadas)
    {
        var columnas = string.Join(", ", vaciadas.Select(v => $"{v.Tabla}.{v.Columna}"));
        _registro?.LogWarning("La réplica de la sucursal {Sucursal} traía datos que no suben al central; se vaciaron al prepararla ({Columnas}).",
            sucursal, columnas);
        if (!File.Exists(Path.Combine(_carpeta, CentralDbContext.Archivo)))
            return;
        try
        {
            await using var central = new CentralDbContext(CentralDbContext.Opciones(_carpeta));
            var nombre = await central.Sucursales.AsNoTracking().Where(s => s.Id == sucursal).Select(s => s.Nombre).SingleOrDefaultAsync(CancellationToken.None)
                ?? sucursal.ToString("D");
            var ahora = _reloj.GetUtcNow().UtcDateTime;
            central.Avisos.Add(new AvisoDelCentral
            {
                SucursalId = sucursal,
                FechaUtc = ahora,
                UltimaUtc = ahora,
                Texto = $"La réplica de la sucursal «{nombre}» traía datos que no suben al central (¿una copia de la base de la tienda?); "
                    + $"se vaciaron al prepararla: {columnas}.",
            });
            await central.SaveChangesAsync(CancellationToken.None);
        }
        catch (Exception ex) when (ex is SqliteException or DbUpdateException or InvalidOperationException)
        {
            _registro?.LogError("No se pudo dejar el aviso de columnas vaciadas al preparar la réplica de {Sucursal}: {Detalle}",
                sucursal, (ex.InnerException ?? ex).Message);
        }
    }

    private static void BorrarConCompania(string ruta)
    {
        foreach (var compania in new[] { "", "-wal", "-shm", "-journal" })
            if (File.Exists(ruta + compania))
                File.Delete(ruta + compania);
    }
}

/// <summary>Una columna que no sube al central (<see cref="LoQueSubeAlCentral.NoSuben"/>) y que se encontró con datos y se vació. Nunca lleva su valor.</summary>
public sealed record ColumnaVaciada(string Tabla, string Columna);

/// <summary>Una réplica que no se pudo poner al día (dañada): su sucursal recibe 503 hasta que alguien la revise; las demás siguen.</summary>
public sealed class ReplicaDanada(Guid sucursal, string problema)
    : Exception($"La réplica de la sucursal {sucursal} está dañada: {problema}")
{
    public Guid Sucursal { get; } = sucursal;
}

/// <summary>
/// Fuera de Windows, lo del central queda solo para el usuario del servicio: cada carpeta en 0700 y cada base en 0600 (sus -wal y -shm
/// los crea SQLite con los permisos de la base).
/// </summary>
public static class PermisosDelCentral
{
    private const UnixFileMode SoloCarpeta = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
    private const UnixFileMode SoloArchivo = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    /// <summary>Crea la carpeta si falta y la deja en 0700.</summary>
    public static void Carpeta(string ruta)
    {
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(ruta);
            return;
        }
        Directory.CreateDirectory(ruta, SoloCarpeta);
        if (File.GetUnixFileMode(ruta) != SoloCarpeta)
            File.SetUnixFileMode(ruta, SoloCarpeta);
    }

    /// <summary>Deja una base (y su -wal y -shm, si están) en 0600.</summary>
    public static void Base(string ruta)
    {
        if (OperatingSystem.IsWindows())
            return;
        foreach (var archivo in new[] { ruta, ruta + "-wal", ruta + "-shm" })
            if (File.Exists(archivo) && File.GetUnixFileMode(archivo) != SoloArchivo)
                File.SetUnixFileMode(archivo, SoloArchivo);
    }
}
