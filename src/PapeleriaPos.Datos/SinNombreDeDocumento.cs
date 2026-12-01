using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Logging;
using PapeleriaPos.Impresiones;
using PapeleriaPos.Impresiones.Datos;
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
/// el documento de una impresión de esa sucursal: en la autorización que pide la caja, de una por cobrar, que es a la que se le cambia
/// el precio (revisión del #287: una impresión ya cobrada que se llame como un producto no toca la autorización del precio de ese
/// producto); en lo de contingencia y lo ya guardado, de cualquiera. En la bitácora, además, el de un producto lleva su venta.
/// <para>
/// Lo que se escapa, a sabiendas:
/// <list type="bullet">
/// <item>Un nombre con « o » (lo entrecomillado ya no es el nombre completo).</item>
/// <item>En la autorización, una impresión que ya no está por cobrar cuando llega (se cobró o se borró en medio). En lo de
/// contingencia y lo ya guardado, una impresión borrada.</item>
/// </list>
/// Cuando cambia algo, lo dice en el registro (sin el nombre).
/// </para>
/// </summary>
public static partial class SinNombreDeDocumento
{
    /// <summary>La marca de que lo guardado ya se limpió (en <see cref="Secuencia"/>, que no sube).</summary>
    internal const string Limpiado = "limpieza:documento-en-textos";

    /// <summary>La marca de que las notas de las impresiones ya se limpiaron (<see cref="LimpiarLasNotasAsync"/>).</summary>
    internal const string NotasLimpiadas = "limpieza:nota-del-agente";

    [GeneratedRegex("«([^«»]+)»")]
    private static partial Regex Entrecomillado();

    /// <summary>
    /// El detalle de una acción que manda la caja, sin el nombre de ningún documento de la sucursal: «Tesis.pdf» pasa a ser «Impresión N»
    /// si es de una sola impresión con número, o «una impresión». Solo el cambio de precio nombra una impresión. Con
    /// <paramref name="soloPorCobrar"/> (lo que pide la caja ahora: una autorización, por PIN o por Telegram) solo cuentan las impresiones
    /// por cobrar; lo de contingencia llega después, cuando la impresión ya se pudo cobrar sin conexión, y cuentan todas.
    /// </summary>
    public static async Task<string> LimpiarAsync(PosDbContext db, Guid sucursalId, AccionControlada accion, string detalle, CancellationToken ct = default,
        bool soloPorCobrar = true)
    {
        if (accion != AccionControlada.CambiarPrecio)
            return detalle;
        var nombres = Nombres(detalle);
        if (nombres.Count == 0)
            return detalle;
        var limpio = Reemplazar(detalle, await DocumentosAsync(db, [sucursalId], nombres, soloPorCobrar, ct), sucursalId);
        if (limpio != detalle)
            Registro(db).LogInformation("Se quitó el nombre de un documento del detalle de {Accion} que mandó una caja de la sucursal {Sucursal}.",
                accion, sucursalId);
        return limpio;
    }

    private static ILogger Registro(PosDbContext db) =>
        db.GetService<ILoggerFactory>().CreateLogger(typeof(SinNombreDeDocumento).FullName!);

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
            var documentos = await DocumentosAsync(db, bitacora.Concat(autorizaciones).Select(t => t.SucursalId).Distinct().ToList(), nombres,
                soloPorCobrar: false, ct);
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
        if (cambiados > 0)
            Registro(db).LogInformation("Se quitó el nombre del documento de {Cambiados} textos de la bitácora y las autorizaciones que guardó una versión de antes.",
                cambiados);
        return cambiados;
    }

    /// <summary>
    /// Limpia una sola vez las notas de las impresiones que guardó un agente de antes con el mensaje de la excepción
    /// (<see cref="NotaDelAgente"/>, revisión del #287): la tienda tiene el agente de antes, así que ya hay. Como
    /// <see cref="LimpiarLoGuardadoAsync"/>: con SQL directo y la marca en <see cref="Secuencia"/>, que se vuelve a leer ya dentro de
    /// la transacción. Devuelve cuántas cambió.
    /// </summary>
    public static async Task<int> LimpiarLasNotasAsync(PosDbContext db, CancellationToken ct = default)
    {
        if (await db.Secuencias.AnyAsync(s => s.Nombre == NotasLimpiadas, ct))
            return 0;
        await using var transaccion = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(ct) : null;
        if (await db.Secuencias.AnyAsync(s => s.Nombre == NotasLimpiadas, ct))
            return 0;
        var notas = await db.Set<TrabajoImpresion>().AsNoTracking()
            .Where(t => t.Nota != null && (EF.Functions.Like(t.Nota, "Página % estimada: %") || EF.Functions.Like(t.Nota, "No se pudo leer el contenido: %")))
            .Select(t => new { t.Id, t.Nota }).ToListAsync(ct);
        var cambiadas = 0;
        foreach (var t in notas)
            if (NotaDelAgente.SinElMensajeDelError(t.Nota) is var limpia && limpia != t.Nota)
            {
                await db.Set<TrabajoImpresion>().Where(x => x.Id == t.Id).ExecuteUpdateAsync(u => u.SetProperty(x => x.Nota, limpia), ct);
                cambiadas++;
            }
        db.Secuencias.Add(new Secuencia { Nombre = NotasLimpiadas, Valor = cambiadas });
        await db.SaveChangesAsync(ct);
        if (transaccion is not null)
            await transaccion.CommitAsync(ct);
        if (cambiadas > 0)
            Registro(db).LogInformation("Se quitó el mensaje del error de {Cambiadas} notas de impresiones que guardó un agente de antes.", cambiadas);
        return cambiadas;
    }

    private sealed record Texto(Guid Id, Guid SucursalId, string Detalle);

    private static HashSet<string> Nombres(string texto) => Entrecomillado().Matches(texto).Select(m => m.Groups[1].Value).ToHashSet();

    /// <summary>
    /// De cada sucursal, sus documentos con esos nombres y los números del día que llevan (vacío si ninguno tiene). Solo por cobrar: las
    /// impresiones a las que se les puede cambiar el precio, sin cotizaciones.
    /// </summary>
    private static async Task<Dictionary<(Guid Sucursal, string Documento), List<int>>> DocumentosAsync(
        PosDbContext db, IReadOnlyCollection<Guid> sucursales, IReadOnlyCollection<string> nombres, bool soloPorCobrar, CancellationToken ct)
    {
        var documentos = (await db.Set<TrabajoImpresion>().AsNoTracking()
            .Where(t => sucursales.Contains(t.SucursalId) && nombres.Contains(t.Documento))
            .Where(t => !soloPorCobrar || t.Cobro == EstadoCobroImpresion.PorCobrar)
            .Select(t => new { t.SucursalId, t.Documento, t.NumeroDelDia }).ToListAsync(ct))
            .Select(t => (t.SucursalId, t.Documento, t.NumeroDelDia)).ToList();
        if (!soloPorCobrar)
            documentos.AddRange((await db.Set<CotizacionImpresion>().AsNoTracking()
                .Where(c => sucursales.Contains(c.SucursalId) && nombres.Contains(c.Documento))
                .Select(c => new { c.SucursalId, c.Documento }).ToListAsync(ct))
                .Select(c => (c.SucursalId, c.Documento, (int?)null)));
        return documentos.GroupBy(t => (t.SucursalId, t.Documento))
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
