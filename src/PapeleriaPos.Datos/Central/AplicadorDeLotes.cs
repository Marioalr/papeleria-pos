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
/// historial y sin avisos. Primero los borrados y después cada fila completa (<c>INSERT OR REPLACE</c>): lo que no sube queda vacío, y
/// una fila que choca con otra por un valor único la quita (el estado nuevo de esa otra viene en este lote o en uno siguiente).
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

    /// <summary>
    /// Aplica el plan en la transacción que se le da (la misma donde va «hasta dónde voy»). <paramref name="alAplicarFila"/> es para las
    /// pruebas (un corte a la mitad): se llama después de cada borrado y cada fila, con cuántas lleva.
    /// </summary>
    public static async Task AplicarAsync(SqliteConnection conexion, SqliteTransaction transaccion, PlanDelLote plan,
        Action<int>? alAplicarFila = null, CancellationToken ct = default)
    {
        var aplicadas = 0;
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
            await using var poner = conexion.CreateCommand();
            poner.Transaction = transaccion;
            poner.CommandText = $"INSERT OR REPLACE INTO \"{tabla.Nombre}\" ("
                + string.Join(", ", posiciones.Select(p => $"\"{p.Columna}\"").Concat(vacias.Select(v => $"\"{v.Key}\""))) + ") VALUES ("
                + string.Join(", ", posiciones.Select((_, i) => $"$v{i}").Concat(vacias.Select(v => v.Value))) + ")";
            var parametros = posiciones.Select((_, i) => poner.Parameters.Add(new SqliteParameter($"$v{i}", null))).ToList();
            foreach (var fila in filas)
            {
                for (var i = 0; i < posiciones.Count; i++)
                    parametros[i].Value = fila[posiciones[i].Posicion].ParaSqlite;
                await poner.ExecuteNonQueryAsync(ct);
                alAplicarFila?.Invoke(++aplicadas);
            }
        }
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
        }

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
