using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using PapeleriaPos.Nucleo.Central;

namespace PapeleriaPos.Datos.Central;

/// <summary>
/// Pone un lote en una réplica (docs/propuestas/central-subida-y-cuadre.md, «Lo que aplica el central»), con la lista de este programa y
/// no con la de la tienda: solo las tablas que viajan (<see cref="LoQueSubeAlCentral.Viaja"/>) y de ellas solo las columnas que suben
/// (<see cref="LoQueSubeAlCentral.Sube"/>). Escribe con SQL, sin el <see cref="PosDbContext"/>: sin versión ni fechas del central, sin
/// historial y sin avisos. Primero los borrados y después cada fila (<c>INSERT … ON CONFLICT (llave) DO UPDATE</c>, nunca
/// <c>INSERT OR REPLACE</c>, que borra y agrega): lo que no sube queda vacío al agregarla y no se toca al cambiarla. Una fila que choca
/// con otra por un valor único la quita (el estado nuevo de esa otra viene en este lote o en uno siguiente), y lo dice
/// (<see cref="FilaQuitada"/>). La conexión va sin referencias (<c>foreign_keys=OFF</c>) y la réplica sin disparadores: un borrado no
/// se lleva a nadie más.
/// </summary>
public static class AplicadorDeLotes
{
    /// <summary>Las tablas del modelo de este programa, por su nombre en la base.</summary>
    private static readonly Lazy<IReadOnlyDictionary<string, TablaDeLaReplica>> Tablas = new(() =>
    {
        using var db = new PosDbContext(BaseDeDatos.Opciones("Data Source=:memory:"));
        return db.Model.GetEntityTypes()
            .Where(e => e.FindOwnership() is null && e.GetTableName() is not null)
            .GroupBy(e => e.GetTableName()!, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => new TablaDeLaReplica(g.Single()), StringComparer.Ordinal);
    });

    /// <summary>Si este programa conoce la tabla (viaje o no). Una que no conoce manda el lote a cuarentena.</summary>
    public static bool Conoce(string tabla) => Tablas.Value.ContainsKey(tabla);

    /// <summary>Si la tabla viaja según este programa.</summary>
    public static bool Viaja(string tabla) => Tablas.Value.TryGetValue(tabla, out var t) && t.Viaja;

    /// <summary>
    /// Lo que se va a aplicar de un lote, ya revisado contra el modelo: qué se descarta (tablas que no viajan, columnas que no suben) y si
    /// algo no sirve (llave incompleta, una fila dos veces). Las tablas que no conoce ya se mandaron a cuarentena antes de llegar aquí.
    /// Si algo no sirve, <see cref="LoteInvalido"/>.
    /// </summary>
    public static PlanDelLote Revisar(LoteDeSubida lote)
    {
        var descartadas = new SortedDictionary<string, SortedSet<string>>(StringComparer.Ordinal);
        void Descartar(string tabla, string columna)
        {
            if (!descartadas.TryGetValue(tabla, out var columnas))
                descartadas[tabla] = columnas = new SortedSet<string>(StringComparer.Ordinal);
            columnas.Add(columna);
        }

        var vistas = new HashSet<string>(StringComparer.Ordinal);
        void UnaVez(string tabla, IEnumerable<ValorDeFila> llave)
        {
            if (!vistas.Add(tabla + "\n" + JsonSerializer.Serialize(llave, ContratoDeSubida.Json)))
                throw new LoteInvalido($"Una fila de «{tabla}» viene dos veces en el lote.");
        }

        var borrados = new List<(TablaDeLaReplica Tabla, IReadOnlyList<ValorDeFila> Llave)>();
        foreach (var borrado in lote.Borrados)
        {
            var tabla = Tablas.Value[borrado.Tabla];
            if (!tabla.Viaja)
            {
                Descartar(borrado.Tabla, "(la tabla no viaja)");
                continue;
            }
            if (borrado.Llave.Count != tabla.Llave.Count)
                throw new LoteInvalido($"Un borrado de «{borrado.Tabla}» trae {borrado.Llave.Count} valores de llave; son {tabla.Llave.Count}.");
            for (var i = 0; i < tabla.Llave.Count; i++)
                tabla.RevisarTipo(tabla.Llave[i], borrado.Llave[i]);
            UnaVez(borrado.Tabla, borrado.Llave);
            borrados.Add((tabla, borrado.Llave));
        }

        var filas = new List<FilasDeUnaTabla>();
        foreach (var delLote in lote.Tablas)
        {
            var tabla = Tablas.Value[delLote.Tabla];
            if (!tabla.Viaja)
            {
                Descartar(delLote.Tabla, "(la tabla no viaja)");
                continue;
            }
            var posiciones = new List<(string Columna, int Posicion)>();
            for (var i = 0; i < delLote.Columnas.Count; i++)
            {
                if (tabla.Suben.Contains(delLote.Columnas[i]))
                    posiciones.Add((delLote.Columnas[i], i));
                else
                    Descartar(delLote.Tabla, delLote.Columnas[i]);
            }
            var llave = tabla.Llave.Select(c => posiciones.FindIndex(p => p.Columna == c)).ToList();
            if (llave.Contains(-1))
                throw new LoteInvalido($"Las filas de «{delLote.Tabla}» no traen su llave completa ({string.Join(", ", tabla.Llave)}).");
            foreach (var fila in delLote.Filas)
            {
                foreach (var (columna, posicion) in posiciones)
                    tabla.RevisarTipo(columna, fila[posicion]);
                var valoresDeLlave = llave.Select(i => fila[posiciones[i].Posicion]).ToList();
                if (valoresDeLlave.Any(v => v.EsNulo))
                    throw new LoteInvalido($"Una fila de «{delLote.Tabla}» trae su llave vacía.");
                UnaVez(delLote.Tabla, valoresDeLlave);
            }
            if (delLote.Filas.Count > 0)
                filas.Add(new FilasDeUnaTabla(tabla, posiciones, delLote.Filas));
        }
        return new PlanDelLote(borrados, filas,
            descartadas.ToDictionary(d => d.Key, d => (IReadOnlyList<string>)d.Value.ToList(), StringComparer.Ordinal));
    }

    /// <summary>SQLITE_CONSTRAINT_UNIQUE: la fila choca con otra en un índice único.</summary>
    private const int ChoqueUnico = 2067;

    /// <summary>
    /// Aplica el plan en la transacción que se le da (la misma donde va «hasta dónde voy»). Devuelve las filas que se quitaron por chocar
    /// en un valor único con una del lote y que, al terminar el lote, no están (el lote no las volvió a poner). <paramref name="alAplicarFila"/> es para las pruebas (un corte a la mitad): se llama después de
    /// cada borrado y cada fila, con cuántas lleva.
    /// </summary>
    public static async Task<IReadOnlyList<FilaQuitada>> AplicarAsync(SqliteConnection conexion, SqliteTransaction transaccion, PlanDelLote plan,
        Action<int>? alAplicarFila = null, CancellationToken ct = default)
    {
        var aplicadas = 0;
        var quitadas = new List<FilaQuitada>();
        foreach (var grupo in plan.Borrados.GroupBy(b => b.Tabla))
        {
            await using var borrar = conexion.CreateCommand();
            borrar.Transaction = transaccion;
            borrar.CommandText = $"DELETE FROM \"{grupo.Key.Nombre}\" WHERE "
                + string.Join(" AND ", grupo.Key.Llave.Select((c, i) => $"\"{c}\" = $l{i}"));
            var parametros = grupo.Key.Llave.Select((_, i) => borrar.Parameters.Add(new SqliteParameter($"$l{i}", null))).ToList();
            foreach (var (_, llave) in grupo)
            {
                for (var i = 0; i < llave.Count; i++)
                    parametros[i].Value = llave[i].ParaSqlite;
                await borrar.ExecuteNonQueryAsync(ct);
                alAplicarFila?.Invoke(++aplicadas);
            }
        }

        foreach (var (tabla, posiciones, filas) in plan.Filas)
        {
            // Las columnas que no vienen y no pueden quedar nulas llevan su valor vacío: lo que no sube (el PIN, la miniatura) y lo que una
            // tienda más vieja todavía no tiene.
            var vienen = posiciones.Select(p => p.Columna).ToHashSet(StringComparer.Ordinal);
            var vacias = tabla.Vacias.Where(v => !vienen.Contains(v.Key)).ToList();
            var cambian = posiciones.Where(p => !tabla.Llave.Contains(p.Columna)).ToList();
            await using var poner = conexion.CreateCommand();
            poner.Transaction = transaccion;
            poner.CommandText = $"INSERT INTO \"{tabla.Nombre}\" ("
                + string.Join(", ", posiciones.Select(p => $"\"{p.Columna}\"").Concat(vacias.Select(v => $"\"{v.Key}\""))) + ") VALUES ("
                + string.Join(", ", posiciones.Select((_, i) => $"$v{i}").Concat(vacias.Select(v => v.Value))) + ") "
                + $"ON CONFLICT ({string.Join(", ", tabla.Llave.Select(c => $"\"{c}\""))}) "
                + (cambian.Count == 0 ? "DO NOTHING" : "DO UPDATE SET " + string.Join(", ", cambian.Select(p => $"\"{p.Columna}\" = excluded.\"{p.Columna}\"")));
            var parametros = posiciones.Select((_, i) => poner.Parameters.Add(new SqliteParameter($"$v{i}", null))).ToList();
            foreach (var fila in filas)
            {
                for (var i = 0; i < posiciones.Count; i++)
                    parametros[i].Value = fila[posiciones[i].Posicion].ParaSqlite;
                try
                {
                    await poner.ExecuteNonQueryAsync(ct);
                }
                catch (SqliteException ex) when (ex.SqliteExtendedErrorCode == ChoqueUnico)
                {
                    // La sentencia que falla se deshace sola; la transacción sigue. Se quita la que choca y se pone otra vez.
                    var antes = quitadas.Count;
                    await QuitarLasQueChocanAsync(conexion, transaccion, tabla, posiciones, fila, ex.Message, quitadas, ct);
                    if (quitadas.Count == antes)
                        throw;
                    await poner.ExecuteNonQueryAsync(ct);
                }
                alAplicarFila?.Invoke(++aplicadas);
            }
        }
        // Una quitada que el mismo lote volvió a poner (con otro valor, más adelante) no se perdió: solo cuentan las que no están al final.
        var faltan = new List<FilaQuitada>();
        var vistas = new HashSet<string>(StringComparer.Ordinal);
        foreach (var quitada in quitadas)
        {
            if (!vistas.Add(quitada.Tabla + "\n" + System.Text.Json.JsonSerializer.Serialize(quitada.Llave, ContratoDeSubida.Json)))
                continue;
            var tabla = Tablas.Value[quitada.Tabla];
            await using var existe = conexion.CreateCommand();
            existe.Transaction = transaccion;
            existe.CommandText = $"SELECT count(*) FROM \"{tabla.Nombre}\" WHERE " + string.Join(" AND ", tabla.Llave.Select((c, i) => $"\"{c}\" = $k{i}"));
            for (var i = 0; i < quitada.Llave.Count; i++)
                existe.Parameters.AddWithValue($"$k{i}", quitada.Llave[i].ParaSqlite);
            if ((long)(await existe.ExecuteScalarAsync(ct))! == 0)
                faltan.Add(quitada);
        }
        return faltan;
    }

    /// <summary>
    /// Quita las filas que chocan con <paramref name="fila"/> en un índice único: el que dice SQLite que chocó (si se puede leer de su
    /// mensaje) o, si no, cualquiera. Solo por un índice cuyas columnas vienen en el lote (los de columnas que no suben se quedan con nulo:
    /// una prueba lo exige) y, si el índice tiene filtro, solo si la fila que llega lo cumple: una fila que el índice no cubre no choca
    /// con nadie (un permiso de un usuario no quita al permiso por omisión de la misma acción).
    /// </summary>
    private static async Task QuitarLasQueChocanAsync(SqliteConnection conexion, SqliteTransaction transaccion, TablaDeLaReplica tabla,
        IReadOnlyList<(string Columna, int Posicion)> posiciones, IReadOnlyList<ValorDeFila> fila, string mensaje, List<FilaQuitada> quitadas,
        CancellationToken ct)
    {
        ValorDeFila Valor(string columna) => fila[posiciones.First(p => p.Columna == columna).Posicion];
        bool Viene(string columna) => posiciones.Any(p => p.Columna == columna);
        var queChoco = IndiceQueChoco(tabla, mensaje);
        foreach (var unico in tabla.Unicos.Where(u => u.Columnas.All(Viene) && (queChoco is null || ReferenceEquals(u, queChoco))))
        {
            if (unico.Filtro is { } filtro && !await CumpleElFiltroAsync(conexion, transaccion, tabla, posiciones, fila, filtro, ct))
                continue;
            await using var buscar = conexion.CreateCommand();
            buscar.Transaction = transaccion;
            buscar.CommandText = $"SELECT {string.Join(", ", tabla.Llave.Select(c => $"\"{c}\""))} FROM \"{tabla.Nombre}\" WHERE "
                + string.Join(" AND ", unico.Columnas.Select((c, i) => $"\"{c}\" = $u{i}"))
                + " AND NOT (" + string.Join(" AND ", tabla.Llave.Select((c, i) => $"\"{c}\" = $k{i}")) + ")"
                + (unico.Filtro is { } suyo ? $" AND ({suyo})" : "");
            for (var i = 0; i < unico.Columnas.Count; i++)
                buscar.Parameters.AddWithValue($"$u{i}", Valor(unico.Columnas[i]).ParaSqlite);
            for (var i = 0; i < tabla.Llave.Count; i++)
                buscar.Parameters.AddWithValue($"$k{i}", Valor(tabla.Llave[i]).ParaSqlite);
            var llaves = new List<IReadOnlyList<ValorDeFila>>();
            await using (var lector = await buscar.ExecuteReaderAsync(ct))
                while (await lector.ReadAsync(ct))
                    llaves.Add(Enumerable.Range(0, tabla.Llave.Count).Select(i => ValorDeFila.DeSqlite(lector.GetValue(i))).ToList());
            foreach (var llave in llaves)
            {
                await using var quitar = conexion.CreateCommand();
                quitar.Transaction = transaccion;
                quitar.CommandText = $"DELETE FROM \"{tabla.Nombre}\" WHERE " + string.Join(" AND ", tabla.Llave.Select((c, i) => $"\"{c}\" = $k{i}"));
                for (var i = 0; i < llave.Count; i++)
                    quitar.Parameters.AddWithValue($"$k{i}", llave[i].ParaSqlite);
                await quitar.ExecuteNonQueryAsync(ct);
                quitadas.Add(new FilaQuitada(tabla.Nombre, llave, unico.Columnas));
            }
        }
    }

    /// <summary>
    /// El índice que chocó, según el mensaje de SQLite («UNIQUE constraint failed: Tabla.ColA, Tabla.ColB»), o nada si no se puede saber
    /// (otro mensaje, o dos índices con las mismas columnas).
    /// </summary>
    private static IndiceUnico? IndiceQueChoco(TablaDeLaReplica tabla, string mensaje)
    {
        const string Prefijo = "UNIQUE constraint failed: ";
        var inicio = mensaje.IndexOf(Prefijo, StringComparison.Ordinal);
        if (inicio < 0)
            return null;
        var columnas = mensaje[(inicio + Prefijo.Length)..].Split(',', StringSplitOptions.TrimEntries)
            .Select(c => c.StartsWith(tabla.Nombre + ".", StringComparison.Ordinal) ? c[(tabla.Nombre.Length + 1)..] : c.TrimEnd('\'', '.'))
            .ToHashSet(StringComparer.Ordinal);
        var candidatos = tabla.Unicos.Where(u => u.Columnas.ToHashSet(StringComparer.Ordinal).SetEquals(columnas)).ToList();
        return candidatos.Count == 1 ? candidatos[0] : null;
    }

    /// <summary>
    /// Si la fila que llega cumple el filtro de un índice (<c>"UsuarioId" IS NULL</c>): se evalúa sobre sus propios valores. Si el filtro
    /// nombra una columna que no viene en el lote, no se sabe: se toma como que no lo cumple (no se quita nada por él).
    /// </summary>
    private static async Task<bool> CumpleElFiltroAsync(SqliteConnection conexion, SqliteTransaction transaccion, TablaDeLaReplica tabla,
        IReadOnlyList<(string Columna, int Posicion)> posiciones, IReadOnlyList<ValorDeFila> fila, string filtro, CancellationToken ct)
    {
        if (tabla.Tipos.Keys.Any(c => filtro.Contains($"\"{c}\"", StringComparison.Ordinal) && !posiciones.Any(p => p.Columna == c)))
            return false;
        await using var evaluar = conexion.CreateCommand();
        evaluar.Transaction = transaccion;
        evaluar.CommandText = "SELECT count(*) FROM (SELECT "
            + string.Join(", ", posiciones.Select((p, i) => $"$f{i} AS \"{p.Columna}\"")) + $") WHERE ({filtro})";
        for (var i = 0; i < posiciones.Count; i++)
            evaluar.Parameters.AddWithValue($"$f{i}", fila[posiciones[i].Posicion].ParaSqlite);
        return (long)(await evaluar.ExecuteScalarAsync(ct))! > 0;
    }

    /// <summary>Lo que hace falta saber de una tabla del modelo para escribirle sin EF.</summary>
    public sealed class TablaDeLaReplica
    {
        public TablaDeLaReplica(IEntityType entidad)
        {
            Nombre = entidad.GetTableName()!;
            Viaja = LoQueSubeAlCentral.Viaja(entidad.ClrType);
            Llave = entidad.FindPrimaryKey()!.Properties.Select(p => p.GetColumnName()).ToList();
            var propiedades = entidad.GetProperties().ToList();
            Suben = propiedades.Where(p => LoQueSubeAlCentral.Sube(entidad.ClrType, p.Name)).Select(p => p.GetColumnName())
                .ToHashSet(StringComparer.Ordinal);
            // La llave siempre viene (aunque la lista no la nombre: no pasa hoy).
            Suben.UnionWith(Llave);
            Vacias = propiedades.Where(p => !p.IsNullable && !Llave.Contains(p.GetColumnName()))
                .ToDictionary(p => p.GetColumnName(), Vacio, StringComparer.Ordinal);
            Tipos = propiedades.ToDictionary(p => p.GetColumnName(), p => (TipoDe(p), p.IsNullable && !Llave.Contains(p.GetColumnName())),
                StringComparer.Ordinal);
            Unicos = entidad.GetIndexes().Where(i => i.IsUnique)
                .Select(i => new IndiceUnico(i.Properties.Select(p => p.GetColumnName()).ToList(), i.GetFilter()))
                .ToList();
        }

        /// <summary>De cada columna, el tipo con que SQLite guarda sus valores (su afinidad) y si puede ser nula.</summary>
        public IReadOnlyDictionary<string, (Type Tipo, bool Nula)> Tipos { get; }

        /// <summary>
        /// Que un valor sea del tipo de su columna en el modelo de este central: entero, real, texto o bytes, y nulo solo donde se puede. Si
        /// no, <see cref="LoteInvalido"/> y el lote no se aplica.
        /// </summary>
        public void RevisarTipo(string columna, ValorDeFila valor)
        {
            var (tipo, nula) = Tipos[columna];
            if (valor.EsNulo ? !nula : valor.Valor!.GetType() != tipo)
                throw new LoteInvalido($"Un valor de «{Nombre}.{columna}» no es del tipo de su columna "
                    + $"({(tipo == typeof(long) ? "entero" : tipo == typeof(double) ? "real" : tipo == typeof(byte[]) ? "bytes" : "texto")}"
                    + $"{(nula ? "" : ", sin nulos")}): no se aplicó nada.");
        }

        /// <summary>El tipo de .NET con que llega un valor de SQLite para la afinidad de la columna (INTEGER, REAL, TEXT o BLOB).</summary>
        private static Type TipoDe(IProperty propiedad)
        {
            var guardado = propiedad.GetRelationalTypeMapping().StoreType.ToUpperInvariant();
            return guardado.Contains("INT", StringComparison.Ordinal) ? typeof(long)
                : guardado.Contains("REAL", StringComparison.Ordinal) || guardado.Contains("FLOA", StringComparison.Ordinal)
                    || guardado.Contains("DOUB", StringComparison.Ordinal) ? typeof(double)
                : guardado.Contains("BLOB", StringComparison.Ordinal) ? typeof(byte[])
                : typeof(string);
        }

        /// <summary>Los índices únicos de la tabla (sin la llave primaria), con su filtro si lo tienen.</summary>
        public IReadOnlyList<IndiceUnico> Unicos { get; }

        public string Nombre { get; }

        public bool Viaja { get; }

        /// <summary>Las columnas de la llave primaria, en el orden del modelo (el de <c>PorSubir.Llave</c>).</summary>
        public IReadOnlyList<string> Llave { get; }

        /// <summary>Las columnas que este programa deja subir.</summary>
        public HashSet<string> Suben { get; }

        /// <summary>Las columnas que no pueden quedar nulas, con su valor vacío como literal de SQL.</summary>
        public IReadOnlyDictionary<string, string> Vacias { get; }

        /// <summary>
        /// El valor vacío de una columna como literal de SQL: el de su tipo (0, «», sin bytes, el Guid en ceros) pasado por su conversión a
        /// la base. Un tipo guardado como JSON (el formato del ticket) sale con sus valores por omisión, para que EF lo pueda leer.
        /// </summary>
        private static string Vacio(IProperty propiedad)
        {
            var mapeo = propiedad.GetRelationalTypeMapping();
            var tipo = Nullable.GetUnderlyingType(propiedad.ClrType) ?? propiedad.ClrType;
            if (Instancia(tipo) is { } valor)
                return mapeo.GenerateSqlLiteral(valor);
            var proveedor = mapeo.Converter?.ProviderClrType ?? tipo;
            return mapeo.GenerateProviderValueSqlLiteral(Instancia(Nullable.GetUnderlyingType(proveedor) ?? proveedor));
        }

        private static object? Instancia(Type tipo)
        {
            if (tipo == typeof(string))
                return "";
            if (tipo == typeof(byte[]))
                return Array.Empty<byte>();
            if (tipo.IsValueType)
                return Activator.CreateInstance(tipo);
            if (tipo.GetConstructor(Type.EmptyTypes) is { } sinNada)
                return sinNada.Invoke(null);
            return tipo.GetConstructors().FirstOrDefault(c => c.GetParameters().All(p => p.HasDefaultValue)) is { } conOmisiones
                ? conOmisiones.Invoke(conOmisiones.GetParameters().Select(p => p.DefaultValue).ToArray())
                : null;
        }
    }
}

/// <summary>Un índice único de una tabla: sus columnas y su filtro (<c>WHERE</c> de SQL), si tiene.</summary>
public sealed record IndiceUnico(IReadOnlyList<string> Columnas, string? Filtro);

/// <summary>Una fila que se quitó de la réplica por chocar en un valor único con una del lote: su tabla, su llave y el índice.</summary>
public sealed record FilaQuitada(string Tabla, IReadOnlyList<ValorDeFila> Llave, IReadOnlyList<string> Columnas)
{
    /// <summary>Para el registro: la tabla, la llave y las columnas del índice; nunca los valores de la fila.</summary>
    public override string ToString() =>
        $"«{Tabla}» {System.Text.Json.JsonSerializer.Serialize(Llave, ContratoDeSubida.Json)} (por {string.Join(", ", Columnas)})";
}

/// <summary>Las filas de una tabla que se ponen: qué columnas del lote van (con su posición en cada fila) y las filas.</summary>
public sealed record FilasDeUnaTabla(
    AplicadorDeLotes.TablaDeLaReplica Tabla, IReadOnlyList<(string Columna, int Posicion)> Posiciones,
    IReadOnlyList<IReadOnlyList<ValorDeFila>> Filas);

/// <summary>Lo que se aplica de un lote y lo que se descarta, por tabla (las columnas por nombre; nunca un valor).</summary>
public sealed record PlanDelLote(
    IReadOnlyList<(AplicadorDeLotes.TablaDeLaReplica Tabla, IReadOnlyList<ValorDeFila> Llave)> Borrados,
    IReadOnlyList<FilasDeUnaTabla> Filas,
    IReadOnlyDictionary<string, IReadOnlyList<string>> Descartadas)
{
    public int CuantasFilas => Borrados.Count + Filas.Sum(f => f.Filas.Count);
}
