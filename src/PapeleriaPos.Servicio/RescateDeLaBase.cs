using System.Globalization;
using ClosedXML.Excel;
using Microsoft.Data.Sqlite;

namespace PapeleriaPos.Servicio;

/// <summary>
/// La herramienta de rescate (auditoría 2, A12-06; D9, «lo recomendado»): restaurar un respaldo regresa la base a ese momento, y lo que se
/// hizo después (ventas, cobros, abonos, devoluciones, entradas y salidas de efectivo, cortes, movimientos de inventario, altas y cambios) se
/// queda solo en la base de antes, la que se apartó en <c>antes-de-restaurar-…</c>, o en una copia de rescate de la base dañada
/// (<c>respaldos\rescate\</c>). Esto la compara con la base de ahora y deja en un Excel lo que la de antes tiene y la de ahora no: los renglones
/// que faltan y los que cambiaron, tabla por tabla, para que el dueño vea qué se perdió y lo vuelva a capturar.
/// <para>
/// Solo lee: nunca escribe en ninguna de las dos bases. Trabaja sobre copias en una carpeta temporal (la de antes, con su -wal; la de ahora, con
/// la copia en línea de SQLite, aunque el servicio esté vendiendo). Con una base dañada, una tabla que no se puede leer se anota y se sigue con
/// las demás. No pasa nada de vuelta a la base de ahora: meter ventas a mano por la base se saltaría el inventario, los folios, el puente con
/// eleventa y el central.
/// </para>
/// <para>
/// El Excel no lleva secretos (<see cref="ColumnasSecretas"/>: la huella del PIN, la de la llave de cada caja): se puede llevar en una USB.
/// </para>
/// <code>
/// PapeleriaPos.Servicio.exe rescatar "C:\ProgramData\PapeleriaPos\antes-de-restaurar-…"            (o la ruta de un .db)
/// PapeleriaPos.Servicio.exe rescatar "C:\ProgramData\PapeleriaPos\antes-de-restaurar-…" --salida D:\
/// </code>
/// Se corre como administrador en la PC del servicio (la carpeta de datos es solo del sistema y de los administradores). El Excel queda en
/// <c>--salida</c> o, si no se da, junto a la base de antes.
/// </summary>
public static class RescateDeLaBase
{
    public const string Verbo = "rescatar";

    /// <summary>Las tablas que más importan, primero en el resumen; las demás, por nombre.</summary>
    private static readonly string[] Primero =
    [
        "Ventas", "VentasLineas", "Cobros", "Devoluciones", "DevolucionesLineas", "Abonos", "MovimientosCredito", "MovimientosCaja", "Turnos",
        "Cortes", "CortesConteo", "MovimientosInventario", "Existencias", "AjustesInventario", "EntradasInventario", "Compras", "ComprasRenglones",
        "Traspasos", "TraspasosRenglones", "Productos", "Variantes", "Precios", "ClientesRegistrados", "Usuarios", "Cajas", "Bitacora",
    ];

    /// <summary>Lo que no dice nada de lo que se hizo en la tienda.</summary>
    private static readonly HashSet<string> SinInteres = new(StringComparer.OrdinalIgnoreCase) { "__EFMigrationsHistory", "sqlite_sequence", "sqlite_stat1" };

    /// <summary>Lo que se encontró en una tabla.</summary>
    /// <param name="NoSePudo">Por qué no se pudo comparar (sin llave, solo en una de las dos, no se pudo leer); vacío si se comparó.</param>
    public sealed record Tabla(string Nombre, IReadOnlyList<string> Columnas, IReadOnlyList<object?[]> Nuevos, IReadOnlyList<object?[]> Cambiados,
        string? NoSePudo = null);

    /// <param name="args">La base de antes (un .db, o la carpeta que la tiene como pos.db) y, si se quiere, <c>--salida &lt;carpeta&gt;</c>.</param>
    /// <returns>0 si dejó el Excel; 1 si no (mal dicho, o no se pudo abrir alguna de las dos bases).</returns>
    public static async Task<int> CorrerAsync(string cadenaDeAhora, IReadOnlyList<string> args, TextWriter salida, TextWriter errores, CancellationToken ct = default)
    {
        string? deAntes = null, carpetaDeSalida = null;
        for (var i = 0; i < args.Count; i++)
        {
            if (args[i] == "--salida" && i + 1 < args.Count)
                carpetaDeSalida = args[++i];
            else if (deAntes is null && !args[i].StartsWith("--", StringComparison.Ordinal))
                deAntes = args[i];
            else
            {
                deAntes = null;
                break;
            }
        }
        if (deAntes is null)
        {
            await errores.WriteLineAsync($"Uso: PapeleriaPos.Servicio.exe {Verbo} <base de antes (.db o su carpeta antes-de-restaurar-...)> [--salida <carpeta>]");
            return 1;
        }
        var archivoDeAntes = Directory.Exists(deAntes) ? Path.Combine(deAntes, "pos.db") : deAntes;
        var deAhora = new SqliteConnectionStringBuilder(cadenaDeAhora).DataSource;
        if (!File.Exists(archivoDeAntes))
        {
            await errores.WriteLineAsync($"No esta la base de antes: {archivoDeAntes}");
            return 1;
        }
        if (string.IsNullOrEmpty(deAhora) || !File.Exists(deAhora))
        {
            await errores.WriteLineAsync($"No esta la base de ahora: {deAhora}");
            return 1;
        }
        if (string.Equals(Path.GetFullPath(archivoDeAntes), Path.GetFullPath(deAhora), StringComparison.OrdinalIgnoreCase))
        {
            await errores.WriteLineAsync("La base de antes es la misma que la de ahora: se da la que se aparto (antes-de-restaurar-...) o una copia de rescate.");
            return 1;
        }
        var excel = Path.Combine(Path.GetFullPath(carpetaDeSalida ?? Path.GetDirectoryName(Path.GetFullPath(archivoDeAntes))!),
            $"rescate-{DateTime.Now.ToString("yyyy-MM-dd-HHmmss", CultureInfo.InvariantCulture)}.xlsx");
        var trabajo = Directory.CreateTempSubdirectory("pos-rescate-").FullName;
        try
        {
            IReadOnlyList<Tabla> tablas;
            try
            {
                tablas = Comparar(archivoDeAntes, cadenaDeAhora, trabajo, ct);
            }
            catch (SqliteException ex)
            {
                await errores.WriteLineAsync($"No se pudo abrir una de las dos bases: {ex.Message}");
                return 1;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(excel)!);
            Escribir(tablas, archivoDeAntes, deAhora, excel);
            var conAlgo = tablas.Where(t => t.Nuevos.Count + t.Cambiados.Count > 0).ToList();
            await salida.WriteLineAsync($"Listo: {excel}");
            await salida.WriteLineAsync(conAlgo.Count == 0
                ? "La base de antes no tiene nada que no este en la de ahora."
                : "Lo que tiene la base de antes y la de ahora no: " + string.Join(", ", conAlgo.Select(t => $"{t.Nombre} {t.Nuevos.Count} nuevos y {t.Cambiados.Count} cambiados")));
            if (tablas.Where(t => t.NoSePudo is not null && !t.NoSePudo.StartsWith("Solo", StringComparison.Ordinal)).ToList() is { Count: > 0 } sinLeer)
                await salida.WriteLineAsync("No se pudieron comparar: " + string.Join(", ", sinLeer.Select(t => t.Nombre)) + " (el porque, en el Excel).");
            return 0;
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            try
            {
                Directory.Delete(trabajo, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Es la carpeta temporal: la limpia Windows.
            }
        }
    }

    /// <summary>
    /// Compara, sobre copias en <paramref name="trabajo"/>: lo que la base de antes tiene y la de ahora no, por la llave de cada tabla, con las
    /// columnas que tienen las dos.
    /// </summary>
    public static IReadOnlyList<Tabla> Comparar(string archivoDeAntes, string cadenaDeAhora, string trabajo, CancellationToken ct = default)
    {
        // La de antes, con su -wal (lo último que se le escribió puede estar ahí); el -shm lo rehace SQLite.
        var antes = Path.Combine(trabajo, "antes.db");
        File.Copy(archivoDeAntes, antes);
        if (File.Exists(archivoDeAntes + "-wal"))
            File.Copy(archivoDeAntes + "-wal", antes + "-wal");
        // La de ahora, con la copia en línea: el servicio puede estar vendiendo.
        var ahora = Path.Combine(trabajo, "ahora.db");
        using (var origen = new SqliteConnection(new SqliteConnectionStringBuilder(cadenaDeAhora) { Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString()))
        using (var copia = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = ahora, Pooling = false }.ToString()))
        {
            origen.Open();
            copia.Open();
            origen.BackupDatabase(copia);
        }
        using var conexion = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = ahora, Pooling = false }.ToString());
        conexion.Open();
        using (var adjuntar = conexion.CreateCommand())
        {
            adjuntar.CommandText = "ATTACH DATABASE $antes AS antes;";
            adjuntar.Parameters.AddWithValue("$antes", antes);
            adjuntar.ExecuteNonQuery();
        }
        var deAntes = Tablas(conexion, "antes");
        var deAhora = Tablas(conexion, "main").ToHashSet(StringComparer.OrdinalIgnoreCase);
        var resultado = new List<Tabla>();
        foreach (var nombre in deAntes.Where(t => !SinInteres.Contains(t)).OrderBy(Orden).ThenBy(t => t, StringComparer.Ordinal))
        {
            ct.ThrowIfCancellationRequested();
            if (!deAhora.Contains(nombre))
            {
                resultado.Add(new Tabla(nombre, [], [], [], "Solo está en la base de antes (otra versión del programa)."));
                continue;
            }
            try
            {
                resultado.Add(CompararTabla(conexion, nombre));
            }
            catch (SqliteException ex)
            {
                // Con una base dañada, una tabla puede no leerse: las demás sí.
                resultado.Add(new Tabla(nombre, [], [], [], $"No se pudo leer: {ex.Message}"));
            }
        }
        return resultado;
    }

    private static int Orden(string tabla) => Array.IndexOf(Primero, tabla) is >= 0 and var i ? i : Primero.Length;

    private static List<string> Tablas(SqliteConnection conexion, string esquema)
    {
        using var comando = conexion.CreateCommand();
        comando.CommandText = $"SELECT name FROM {esquema}.sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%'";
        using var lector = comando.ExecuteReader();
        var tablas = new List<string>();
        while (lector.Read())
            tablas.Add(lector.GetString(0));
        return tablas;
    }

    /// <summary>Las columnas de una tabla, con su lugar en la llave (0 si no es de la llave).</summary>
    private static List<(string Nombre, int Llave)> Columnas(SqliteConnection conexion, string esquema, string tabla)
    {
        using var comando = conexion.CreateCommand();
        comando.CommandText = $"PRAGMA {esquema}.table_info({Nombre(tabla)})";
        using var lector = comando.ExecuteReader();
        var columnas = new List<(string, int)>();
        while (lector.Read())
            columnas.Add((lector.GetString(1), lector.GetInt32(5)));
        return columnas;
    }

    private static Tabla CompararTabla(SqliteConnection conexion, string tabla)
    {
        var deAntes = Columnas(conexion, "antes", tabla);
        var deAhora = Columnas(conexion, "main", tabla).Select(c => c.Nombre).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var comunes = deAntes.Where(c => deAhora.Contains(c.Nombre)).ToList();
        var llave = comunes.Where(c => c.Llave > 0).OrderBy(c => c.Llave).Select(c => c.Nombre).ToList();
        var columnas = comunes.Select(c => c.Nombre).ToList();
        if (llave.Count == 0 || llave.Count != deAntes.Count(c => c.Llave > 0))
            return new Tabla(tabla, columnas, [], [], "Sin llave para comparar renglón por renglón.");
        var t = Nombre(tabla);
        // Un secreto (el PIN, la llave de una caja: ColumnasSecretas) no sale de SQLite: en su lugar va «(no se muestra)», o, si el
        // renglón cambió y el secreto también, «(cambió; no se muestra)». Vacío si no tiene.
        string Columna(string c, bool cambiado) => !ColumnasSecretas.EsSecreta(tabla, c)
            ? "a." + Nombre(c)
            : cambiado
                ? $"CASE WHEN a.{Nombre(c)} IS m.{Nombre(c)} THEN (CASE WHEN a.{Nombre(c)} IS NULL THEN NULL ELSE $oculto END) ELSE $cambio END"
                : $"CASE WHEN a.{Nombre(c)} IS NULL THEN NULL ELSE $oculto END";
        var mismaLlave = string.Join(" AND ", llave.Select(c => $"m.{Nombre(c)} = a.{Nombre(c)}"));
        var resto = columnas.Except(llave, StringComparer.OrdinalIgnoreCase).ToList();
        var nuevos = Leer(conexion, $"SELECT {string.Join(", ", columnas.Select(c => Columna(c, cambiado: false)))} FROM antes.{t} a "
            + $"WHERE NOT EXISTS (SELECT 1 FROM main.{t} m WHERE {mismaLlave})", columnas.Count);
        var cambiados = resto.Count == 0
            ? []
            : Leer(conexion, $"SELECT {string.Join(", ", columnas.Select(c => Columna(c, cambiado: true)))} FROM antes.{t} a JOIN main.{t} m ON {mismaLlave} WHERE NOT ("
                + string.Join(" AND ", resto.Select(c => $"a.{Nombre(c)} IS m.{Nombre(c)}")) + ")", columnas.Count);
        return new Tabla(tabla, columnas, nuevos, cambiados);
    }

    private static List<object?[]> Leer(SqliteConnection conexion, string sql, int columnas)
    {
        using var comando = conexion.CreateCommand();
        comando.CommandText = sql;
        if (sql.Contains("$oculto", StringComparison.Ordinal))
            comando.Parameters.AddWithValue("$oculto", ColumnasSecretas.NoSeMuestra);
        if (sql.Contains("$cambio", StringComparison.Ordinal))
            comando.Parameters.AddWithValue("$cambio", ColumnasSecretas.CambioNoSeMuestra);
        using var lector = comando.ExecuteReader();
        var renglones = new List<object?[]>();
        while (lector.Read())
        {
            var renglon = new object?[columnas];
            for (var i = 0; i < columnas; i++)
                renglon[i] = lector.IsDBNull(i) ? null : lector.GetValue(i);
            renglones.Add(renglon);
        }
        return renglones;
    }

    private static string Nombre(string identificador) => "\"" + identificador.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";

    private static void Escribir(IReadOnlyList<Tabla> tablas, string deAntes, string deAhora, string excel)
    {
        using var libro = new XLWorkbook();
        var resumen = libro.AddWorksheet("Resumen");
        resumen.Cell(1, 1).Value = "Lo que tiene la base de antes y la de ahora no";
        resumen.Cell(2, 1).Value = "Base de antes";
        resumen.Cell(2, 2).Value = deAntes;
        resumen.Cell(3, 1).Value = "Base de ahora";
        resumen.Cell(3, 2).Value = deAhora;
        resumen.Cell(4, 1).Value = "Nuevos: renglones que no están en la de ahora. Cambiados: están en las dos, y aquí van como estaban en la de antes.";
        resumen.Cell(6, 1).Value = "Tabla";
        resumen.Cell(6, 2).Value = "Nuevos";
        resumen.Cell(6, 3).Value = "Cambiados";
        resumen.Cell(6, 4).Value = "Nota";
        var fila = 7;
        var nombres = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Resumen" };
        foreach (var tabla in tablas)
        {
            resumen.Cell(fila, 1).Value = tabla.Nombre;
            resumen.Cell(fila, 2).Value = tabla.Nuevos.Count;
            resumen.Cell(fila, 3).Value = tabla.Cambiados.Count;
            if (tabla.NoSePudo is not null)
                resumen.Cell(fila, 4).Value = tabla.NoSePudo;
            fila++;
            if (tabla.Nuevos.Count + tabla.Cambiados.Count == 0)
                continue;
            var hoja = libro.AddWorksheet(NombreDeHoja(tabla.Nombre, nombres));
            hoja.Cell(1, 1).Value = "Qué";
            for (var c = 0; c < tabla.Columnas.Count; c++)
                hoja.Cell(1, c + 2).Value = tabla.Columnas[c];
            var r = 2;
            foreach (var (que, renglones) in new[] { ("Nuevo", tabla.Nuevos), ("Cambiado", tabla.Cambiados) })
            {
                foreach (var renglon in renglones)
                {
                    hoja.Cell(r, 1).Value = que;
                    for (var c = 0; c < renglon.Length; c++)
                        hoja.Cell(r, c + 2).Value = Valor(renglon[c]);
                    r++;
                }
            }
            hoja.SheetView.FreezeRows(1);
        }
        resumen.Columns(1, 4).AdjustToContents();
        libro.SaveAs(excel);
    }

    /// <summary>El nombre de la hoja: Excel admite hasta 31 letras, sin repetir.</summary>
    private static string NombreDeHoja(string tabla, HashSet<string> usados)
    {
        var limpio = new string(tabla.Select(c => "[]:*?/\\".Contains(c, StringComparison.Ordinal) ? '-' : c).ToArray());
        var nombre = limpio[..Math.Min(limpio.Length, 31)];
        for (var n = 2; !usados.Add(nombre); n++)
            nombre = $"{limpio[..Math.Min(limpio.Length, 31 - (n.ToString(CultureInfo.InvariantCulture).Length + 1))]}-{n}";
        return nombre;
    }

    private static XLCellValue Valor(object? valor) => valor switch
    {
        null => Blank.Value,
        long entero => entero,
        double real => real,
        // Lo más que cabe en una celda de Excel.
        string texto => texto.Length > 32000 ? texto[..32000] + "…" : texto,
        byte[] bytes => $"(binario, {bytes.Length} bytes)",
        _ => Convert.ToString(valor, CultureInfo.InvariantCulture) ?? "",
    };
}
