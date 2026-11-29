using Microsoft.EntityFrameworkCore;

namespace PapeleriaPos.Impresiones.Datos;

/// <summary>
/// Cambiar a mano el precio de una impresión por cobrar, o el de varias a la vez (2026-11-29, aprobado por el dueño;
/// docs/propuestas/cambiar-precio-de-una-impresion.md). El precio vive en la impresión (no en la línea del ticket), así lo ven igual F2, el
/// ticket, el celular y la otra caja. El permiso («Cambiar un precio en la venta») y la bitácora los pone quien llama, con la misma base: se
/// guardan junto con el cambio.
/// </summary>
public sealed class PrecioDeImpresiones(DbContext db, IPosParaImpresiones pos)
{
    private DbSet<TrabajoImpresion> Trabajos => db.Set<TrabajoImpresion>();
    private DateTime Ahora => pos.Reloj.GetUtcNow().UtcDateTime;

    /// <summary>Lo que se dice si el precio queda debajo de lo que cuesta imprimirla (sin decir el costo: no todos lo ven).</summary>
    public const string DebajoDelCosto = "Ese precio queda debajo de lo que cuesta imprimirla: no se puede.";

    /// <summary>Las impresiones por cobrar de la sucursal, en el orden en que se pidieron. Si alguna no está, un error para el cajero.</summary>
    public async Task<List<TrabajoImpresion>> LeerAsync(Guid sucursalId, IReadOnlyCollection<Guid> ids, CancellationToken ct = default)
    {
        if (ids.Count == 0)
            throw new ArgumentException("Elige las impresiones.");
        var distintas = ids.Distinct().ToList();
        var trabajos = await Trabajos.Where(t => distintas.Contains(t.Id)).ToListAsync(ct);
        if (trabajos.Count != distintas.Count || trabajos.Any(t => t.SucursalId != sucursalId))
            throw new InvalidOperationException("Una de las impresiones ya no está.");
        if (trabajos.FirstOrDefault(t => t.Cobro != EstadoCobroImpresion.PorCobrar) is { } cobrada)
            throw new InvalidOperationException($"«{cobrada.Documento}» ya no está por cobrar.");
        return [.. distintas.Select(id => trabajos.Single(t => t.Id == id))];
    }

    /// <summary>
    /// Que se cobren <paramref name="totalCentavos"/> entre todas: con una, su precio; con varias (el lote), repartido en proporción a lo que
    /// tenía cada una, y la suma es siempre lo escrito. Ninguna queda debajo de su costo (el dueño: «se revisa y nunca se permite»). Guarda.
    /// </summary>
    public async Task<List<TrabajoImpresion>> CambiarAsync(
        IReadOnlyList<TrabajoImpresion> trabajos, long totalCentavos, Guid usuarioId, string? nota, CancellationToken ct = default)
    {
        if (totalCentavos <= 0)
            throw new ArgumentException("El precio tiene que ser más de $0: para no cobrarla, márcala como no vendida.");
        var partes = Repartir([.. trabajos.Select(t => t.PrecioCentavos)], totalCentavos);
        if (trabajos.Where((t, i) => t.DebajoDelCosto(partes[i])).Any())
            throw new InvalidOperationException(trabajos.Count == 1 ? DebajoDelCosto
                : "Repartido entre ellas, alguna queda debajo de lo que cuesta imprimirla: no se puede.");
        var ahora = Ahora;
        for (var i = 0; i < trabajos.Count; i++)
            trabajos[i].CambiarPrecio(partes[i], usuarioId, ahora, nota);
        await db.SaveChangesAsync(ct);
        return [.. trabajos];
    }

    /// <summary>Vuelven al precio que tenían antes del cambio. Guarda.</summary>
    public async Task<List<TrabajoImpresion>> VolverAsync(IReadOnlyList<TrabajoImpresion> trabajos, CancellationToken ct = default)
    {
        foreach (var t in trabajos)
            t.VolverAlPrecioDeAntes();
        await db.SaveChangesAsync(ct);
        return [.. trabajos];
    }

    /// <summary>
    /// <paramref name="total"/> repartido en proporción a <paramref name="pesos"/>, en centavos: los que sobran van a las de mayor fracción
    /// (y, si empatan, a las primeras). La suma es siempre <paramref name="total"/>. Sin pesos (todo en cero), en partes iguales.
    /// </summary>
    public static long[] Repartir(IReadOnlyList<long> pesos, long total)
    {
        if (pesos.Count == 0)
            return [];
        var suma = pesos.Sum(p => Math.Max(0, p));
        var base_ = suma <= 0 ? [.. pesos.Select(_ => 1L)] : pesos.Select(p => Math.Max(0, p)).ToArray();
        var sumaBase = base_.Sum();
        var partes = new long[pesos.Count];
        var restos = new (Int128 Resto, int Indice)[pesos.Count];
        for (var i = 0; i < pesos.Count; i++)
        {
            var producto = (Int128)total * base_[i];
            partes[i] = (long)(producto / sumaBase);
            restos[i] = (producto % sumaBase, i);
        }
        var faltan = total - partes.Sum();
        foreach (var (_, i) in restos.OrderByDescending(r => r.Resto).ThenBy(r => r.Indice).Take((int)faltan))
            partes[i]++;
        return partes;
    }
}
