namespace PapeleriaPos.Nucleo.Catalogo;

/// <summary>
/// El nombre de aquí y el de eleventa de una variante (terminar el puente, docs/propuestas/puente-terminacion.md, sección 1): cada
/// producto tiene su nombre en el POS y eleventa conserva el suyo, que la variante guarda aparte (<see cref="Variante.NombreEnEleventa"/>).
/// </summary>
public static class NombresConEleventa
{
    /// <summary>El nombre de una variante en el POS, como lo manda el puente: el de su producto y, si la tiene, su descripción.</summary>
    public static string DeAqui(string producto, string? descripcion) =>
        string.IsNullOrWhiteSpace(descripcion) ? producto.Trim() : $"{producto.Trim()} {descripcion.Trim()}";

    /// <summary>Sin espacios de más, como se comparan: la lectura deja el de eleventa sin los de los lados, y los de en medio no cuentan.</summary>
    public static string Limpio(string? nombre) => string.Join(' ', (nombre ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>
    /// Si el nombre de aquí ya no es el que tiene en eleventa: alguien lo renombró aquí, y la lectura deja de seguirlo (el del POS gana,
    /// respuesta del dueño del 2026-12-04). Sin el de eleventa guardado (recién migrada, o antes de su primera lectura) no: la lectura lo
    /// llena y sigue como siempre. Las mayúsculas sí cuentan: la lectura deja el nombre tal cual lo escribieron allá.
    /// </summary>
    public static bool RenombradoAqui(string nombreAqui, string? nombreEnEleventa) =>
        !string.IsNullOrWhiteSpace(nombreEnEleventa) && Limpio(nombreAqui) != Limpio(nombreEnEleventa);

    /// <summary>
    /// El de aquí y, si allá se llama distinto, «(en eleventa: …)»: en la bandeja del puente y en lo que se captura a mano en eleventa,
    /// donde se busca por el nombre de allá.
    /// </summary>
    public static string ConElDeEleventa(string nombreAqui, string? nombreEnEleventa) =>
        RenombradoAqui(nombreAqui, nombreEnEleventa) ? $"{nombreAqui} (en eleventa: {Limpio(nombreEnEleventa)})" : nombreAqui;
}
