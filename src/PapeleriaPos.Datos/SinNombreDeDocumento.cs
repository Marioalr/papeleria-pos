using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Impresiones;
using PapeleriaPos.Nucleo.Control;

namespace PapeleriaPos.Datos;

/// <summary>
/// El nombre del documento del cliente no se guarda en un texto que sube al central (revisión del PR #286): la bitácora y las
/// autorizaciones de un cambio de precio dicen «Impresión N». Aquí se cuida lo que no arma el servicio:
/// <list type="bullet">
/// <item>Lo que manda la caja (<see cref="LimpiarAsync"/>): el detalle de una autorización, o de un renglón de la bitácora hecho sin
/// conexión, lo arma la caja, y una caja con un instalador de antes todavía manda «Precio de «Tesis.pdf»: …».</item>
/// <item>Lo que ya estaba guardado (<see cref="LimpiarLoGuardadoAsync"/>): una versión entre el #257 y esta guardaba el nombre. Se
/// limpia una sola vez, al preparar la base.</item>
/// </list>
/// Se distingue del cambio de precio de un producto (con el mismo formato, «Precio de «Pluma azul»: …») porque lo entrecomillado es
/// el documento de una impresión de esa sucursal. En la bitácora, además, el de un producto lleva su venta.
/// </summary>
public static partial class SinNombreDeDocumento
{
    /// <summary>La marca de que lo guardado ya se limpió (en <see cref="Secuencia"/>, que no sube).</summary>
    internal const string Limpiado = "limpieza:documento-en-textos";

    [GeneratedRegex("«([^«»]+)»")]
    private static partial Regex Entrecomillado();

    /// <summary>
    /// El detalle de una acción que manda la caja, sin el nombre de ningún documento de la sucursal: «Tesis.pdf» pasa a ser «Impresión N»
    /// si es de una sola impresión con número, o «una impresión». Solo el cambio de precio nombra una impresión.
    /// </summary>
    public static async Task<string> LimpiarAsync(PosDbContext db, Guid sucursalId, AccionControlada accion, string detalle, CancellationToken ct = default)
    {
        if (accion != AccionControlada.CambiarPrecio)
            return detalle;
        var nombres = Nombres(detalle);
        if (nombres.Count == 0)
            return detalle;
        return Reemplazar(detalle, await DocumentosAsync(db, [sucursalId], nombres, ct), sucursalId);
    }

    /// <summary>
    /// Limpia una sola vez lo que ya estaba guardado: la bitácora (sin venta) y las autorizaciones de un cambio de precio que nombran el
    /// documento de una impresión. Con SQL directo: la bitácora solo se agrega por EF. Si la bandeja está encendida, lo cambiado se
    /// vuelve a marcar y sube ya limpio. Devuelve cuántos textos cambió.
    /// </summary>
    public static async Task<int> LimpiarLoGuardadoAsync(PosDbContext db, CancellationToken ct = default)
    {
        if (await db.Secuencias.AnyAsync(s => s.Nombre == Limpiado, ct))
            return 0;
        await using var transaccion = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(ct) : null;
        // Otra vez ya dentro (BEGIN IMMEDIATE): el servicio y las Herramientas pueden preparar la base a la vez, y el segundo
        // chocaría al agregar la marca (revisión del #287, como en NumeroDelDia.NumerarLasQueFaltanAsync).
        if (await db.Secuencias.AnyAsync(s => s.Nombre == Limpiado, ct))
            return 0;
        var bitacora = await db.Bitacora.AsNoTracking()
            .Where(b => b.Accion == AccionControlada.CambiarPrecio && b.VentaId == null && b.Detalle.Contains("«"))
            .Select(b => new Texto(b.Id, b.SucursalId, b.Detalle)).ToListAsync(ct);
        var autorizaciones = await db.Autorizaciones.AsNoTracking()
            .Where(a => a.Accion == AccionControlada.CambiarPrecio && a.Detalle.Contains("«"))
            .Select(a => new Texto(a.Id, a.SucursalId, a.Detalle)).ToListAsync(ct);
        var cambiados = 0;
        var nombres = bitacora.Concat(autorizaciones).SelectMany(t => Nombres(t.Detalle)).ToHashSet();
        if (nombres.Count > 0)
        {
            var documentos = await DocumentosAsync(db, bitacora.Concat(autorizaciones).Select(t => t.SucursalId).Distinct().ToList(), nombres, ct);
            foreach (var t in bitacora)
                if (Reemplazar(t.Detalle, documentos, t.SucursalId) is var limpio && limpio != t.Detalle)
                {
                    await db.Bitacora.Where(b => b.Id == t.Id).ExecuteUpdateAsync(u => u.SetProperty(b => b.Detalle, limpio), ct);
                    cambiados++;
                }
            foreach (var t in autorizaciones)
                if (Reemplazar(t.Detalle, documentos, t.SucursalId) is var limpio && limpio != t.Detalle)
                {
                    await db.Autorizaciones.Where(a => a.Id == t.Id).ExecuteUpdateAsync(u => u.SetProperty(a => a.Detalle, limpio), ct);
                    cambiados++;
                }
        }
        db.Secuencias.Add(new Secuencia { Nombre = Limpiado, Valor = cambiados });
        await db.SaveChangesAsync(ct);
        if (transaccion is not null)
            await transaccion.CommitAsync(ct);
        return cambiados;
    }

    private sealed record Texto(Guid Id, Guid SucursalId, string Detalle);

    private static HashSet<string> Nombres(string texto) => Entrecomillado().Matches(texto).Select(m => m.Groups[1].Value).ToHashSet();

    /// <summary>De cada sucursal, sus documentos con esos nombres y los números del día que llevan (vacío si ninguno tiene).</summary>
    private static async Task<Dictionary<(Guid Sucursal, string Documento), List<int>>> DocumentosAsync(
        PosDbContext db, IReadOnlyCollection<Guid> sucursales, IReadOnlyCollection<string> nombres, CancellationToken ct)
    {
        var trabajos = await db.Set<TrabajoImpresion>().AsNoTracking()
            .Where(t => sucursales.Contains(t.SucursalId) && nombres.Contains(t.Documento))
            .Select(t => new { t.SucursalId, t.Documento, t.NumeroDelDia }).ToListAsync(ct);
        var cotizaciones = await db.Set<CotizacionImpresion>().AsNoTracking()
            .Where(c => sucursales.Contains(c.SucursalId) && nombres.Contains(c.Documento))
            .Select(c => new { c.SucursalId, c.Documento, NumeroDelDia = (int?)null }).ToListAsync(ct);
        return trabajos.Concat(cotizaciones).GroupBy(t => (t.SucursalId, t.Documento))
            .ToDictionary(g => g.Key, g => g.Where(t => t.NumeroDelDia is not null).Select(t => t.NumeroDelDia!.Value).Distinct().ToList());
    }

    /// <summary>
    /// Cada «documento» de la sucursal pasa a «Impresión N» si una sola impresión lleva ese nombre y tiene número (o varias, con el
    /// mismo), y si no a «una impresión»: el mismo documento impreso varias veces no dice cuál fue.
    /// </summary>
    private static string Reemplazar(string texto, IReadOnlyDictionary<(Guid, string), List<int>> documentos, Guid sucursalId) =>
        Entrecomillado().Replace(texto, m => documentos.TryGetValue((sucursalId, m.Groups[1].Value), out var numeros)
            ? TrabajoImpresion.NombreEnTexto(numeros.Count == 1 ? numeros[0] : null)
            : m.Value);
}
