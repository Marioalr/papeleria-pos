using PapeleriaPos.Nucleo;

namespace PapeleriaPos.Datos;

/// <summary>
/// Cómo se llama en el central una impresión, ya que el nombre del documento del cliente no sube (dueño, 2026-11-30;
/// <see cref="LoQueSubeAlCentral"/>): «Impresión 1», «Impresión 2»… en el orden del día. La misma regla la usan quien lee el
/// lote (paso 5) y el cuadre (paso 6), para que los dos digan el mismo número.
/// <list type="bullet">
/// <item>Se cuenta por sucursal y por día de Ciudad de México (<see cref="HoraMexico"/>).</item>
/// <item>En el orden de su hora (en los trabajos, <c>ImpresoUtc</c>; en lo de Control Print, <c>DetectadoUtc</c>; en las
/// cotizaciones, <c>CreadaUtc</c>) y, a la misma hora, por su llave como la guarda la base (el Guid en mayúsculas, orden
/// ordinal).</item>
/// <item>No es un contador que avanza: sale de las filas del día. Una impresión lleva siempre el mismo número aunque vuelva a
/// subir. Solo una que llegue tarde con hora anterior (el agente de una caja sin red) recorre las que siguen ese día: por eso
/// el número se lee del día ya cerrado (el corte) o se vuelve a calcular con todas las del día, nunca se guarda a medias.</item>
/// </list>
/// </summary>
public static class ImpresionDelDia
{
    /// <summary>El nombre con que se ve en el central: «Impresión 3».</summary>
    public static string Nombre(int numero) => $"Impresión {numero}";

    /// <summary>El número de cada fila (por su llave), según la regla de arriba.</summary>
    public static IReadOnlyDictionary<string, int> Numerar(IEnumerable<(string Llave, Guid SucursalId, DateTime Utc)> filas) =>
        filas.GroupBy(f => (f.SucursalId, HoraMexico.ALocal(f.Utc).Date))
            .SelectMany(dia => dia.OrderBy(f => f.Utc).ThenBy(f => f.Llave, StringComparer.Ordinal).Select((f, i) => (f.Llave, Numero: i + 1)))
            .ToDictionary(f => f.Llave, f => f.Numero, StringComparer.Ordinal);
}
