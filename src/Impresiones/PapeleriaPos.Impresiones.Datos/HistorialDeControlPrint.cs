using System.Globalization;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace PapeleriaPos.Impresiones.Datos;

/// <summary>
/// Trae a la base del POS lo que imprimió la tienda en Control Print (2026-11-28), solo para consultar: el concentrado para sumar los servicios
/// de antes con los de ahora. Lee una recopilación (<c>control-print.db</c> de <c>recopilar-control-print</c>, su tabla <c>trabajos</c>) SOLO
/// LEYENDO; Control Print no se toca. Se puede correr otra vez con una recopilación más nueva: lo que ya estaba se pone al día (por su número y
/// la hora en que se detectó) y lo nuevo se agrega. Nunca sale en F2 ni se cobra.
/// </summary>
public static class HistorialDeControlPrint
{
    /// <summary>Lo que trajo: cuántos nuevos, cuántos puestos al día, y de qué día a qué día.</summary>
    public sealed record Resultado(int Nuevos, int AlDia, DateTime? DesdeUtc, DateTime? HastaUtc);

    /// <summary>Los trabajos de la recopilación, como se guardan en el POS (sin la sucursal ni el Id).</summary>
    public static List<TrabajoHistorialControlPrint> Leer(string rutaRecopilacion)
    {
        using var conexion = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = rutaRecopilacion, Mode = SqliteOpenMode.ReadOnly, Pooling = false,
        }.ToString());
        conexion.Open();
        using var comando = conexion.CreateCommand();
        comando.CommandText = """
            SELECT id, detectado_utc, documento, pc_origen, impresora, estado, paginas, copias, caras, caras_color, hojas, tamano_papel,
                   tipo_papel, precio_a_cobrar, costo_total, cobro
            FROM trabajos
            """;
        var lista = new List<TrabajoHistorialControlPrint>();
        try
        {
            using var r = comando.ExecuteReader();
            while (r.Read())
            {
                lista.Add(new TrabajoHistorialControlPrint
                {
                    TrabajoId = r.GetInt64(0),
                    DetectadoUtc = DateTime.Parse(r.GetString(1), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal),
                    Documento = Recortar(Texto(r, 2) ?? "", 300),
                    Pc = Recortar(Texto(r, 3) ?? "", 100),
                    Cola = Texto(r, 4) is { } cola ? Recortar(cola, 200) : null,
                    Estado = Texto(r, 5) ?? "",
                    Paginas = Entero(r, 6), Copias = Entero(r, 7), Caras = Entero(r, 8), CarasColor = Entero(r, 9), Hojas = Entero(r, 10),
                    Tamano = Texto(r, 11), TipoPapel = Texto(r, 12),
                    PrecioCentavos = Centavos(r, 13), CostoCentavos = Centavos(r, 14),
                    Cobro = Texto(r, 15) ?? "",
                });
            }
        }
        catch (SqliteException ex)
        {
            throw new InvalidOperationException("Ese archivo no es una recopilación de Control Print (le falta su tabla «trabajos»).", ex);
        }
        return lista;
    }

    /// <summary>Los guarda en la sucursal: los que ya estaban (su número y su hora) se ponen al día.</summary>
    public static async Task<Resultado> GuardarAsync(DbContext db, Guid sucursalId, IReadOnlyList<TrabajoHistorialControlPrint> trabajos, DateTime ahoraUtc,
        CancellationToken ct = default)
    {
        var historial = db.Set<TrabajoHistorialControlPrint>();
        var antes = await historial.Where(h => h.SucursalId == sucursalId).ToDictionaryAsync(h => (h.TrabajoId, h.DetectadoUtc), ct);
        int nuevos = 0, alDia = 0;
        foreach (var t in trabajos.DistinctBy(t => (t.TrabajoId, t.DetectadoUtc)))
        {
            if (antes.TryGetValue((t.TrabajoId, t.DetectadoUtc), out var ya))
            {
                (ya.Documento, ya.Pc, ya.Cola, ya.Estado, ya.Paginas, ya.Copias, ya.Caras, ya.CarasColor, ya.Hojas) =
                    (t.Documento, t.Pc, t.Cola, t.Estado, t.Paginas, t.Copias, t.Caras, t.CarasColor, t.Hojas);
                (ya.Tamano, ya.TipoPapel, ya.PrecioCentavos, ya.CostoCentavos, ya.Cobro, ya.ImportadoUtc) =
                    (t.Tamano, t.TipoPapel, t.PrecioCentavos, t.CostoCentavos, t.Cobro, ahoraUtc);
                alDia++;
            }
            else
            {
                t.SucursalId = sucursalId;
                t.ImportadoUtc = ahoraUtc;
                historial.Add(t);
                nuevos++;
            }
        }
        await db.SaveChangesAsync(ct);
        return new Resultado(nuevos, alDia, trabajos.Count == 0 ? null : trabajos.Min(t => t.DetectadoUtc),
            trabajos.Count == 0 ? null : trabajos.Max(t => t.DetectadoUtc));
    }

    private static string? Texto(SqliteDataReader r, int i) => r.IsDBNull(i) ? null : r.GetValue(i).ToString();

    private static int Entero(SqliteDataReader r, int i) => r.IsDBNull(i) ? 0 : Convert.ToInt32(r.GetValue(i), CultureInfo.InvariantCulture);

    private static long Centavos(SqliteDataReader r, int i) =>
        r.IsDBNull(i) ? 0 : (long)Math.Round(Convert.ToDecimal(r.GetValue(i), CultureInfo.InvariantCulture) * 100m, MidpointRounding.AwayFromZero);

    private static string Recortar(string s, int largo) => s.Length <= largo ? s : s[..largo];
}
