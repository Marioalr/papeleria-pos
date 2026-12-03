using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Impresiones.Contratos;

namespace PapeleriaPos.Impresiones.Datos;

/// <summary>
/// Marcar impresiones como servicio y quitarlo (2026-11-28; docs/propuestas/servicios-en-las-impresiones.md): cada impresión lleva su parte de lo
/// que se cobró por el servicio (<see cref="ServicioDeImpresion.Repartir"/>). Las de un servicio registrado (CURP, RECIBO, ACTA) se cobran con su
/// producto, en su propia línea (el dueño, 2026-12-02; <see cref="ServiciosConSuProducto"/>); las demás, en la línea «Impresiones». Nada se
/// marca solo: F2 sugiere y el cajero decide. Cualquier cajero (como «no vendida»), sin autorización.
/// </summary>
public sealed class RegistroServiciosDeImpresion(DbContext db, IPosParaImpresiones pos)
{
    private DbSet<TrabajoImpresion> Trabajos => db.Set<TrabajoImpresion>();
    private DbSet<ServicioDeImpresion> Servicios => db.Set<ServicioDeImpresion>();

    /// <summary>
    /// Marca esas impresiones (por cobrar, de la sucursal) como un servicio, con lo que se cobró en total. Las que ya estaban en otro servicio lo
    /// dejan, y ese otro se quita completo (sus demás impresiones vuelven a su precio): un servicio no se queda a medias.
    /// </summary>
    public async Task<List<TrabajoImpresion>> MarcarAsync(Guid sucursalId, SolicitudServicioImpresion s, CancellationToken ct = default)
    {
        var ids = (s.Impresiones ?? []).Distinct().ToList();
        if (ids.Count == 0)
            throw new ArgumentException("Elige las impresiones del servicio.");
        if (ids.Count > ServicioDeImpresion.MaximoImpresiones)
            throw new ArgumentException($"Un servicio lleva hasta {ServicioDeImpresion.MaximoImpresiones} impresiones.");
        var servicio = ServiciosReconocidos.PorClave(s.Clave) ?? throw new ArgumentException("Elige qué servicio fue.");
        if (s.CobradoCentavos is <= 0 or > ServicioDeImpresion.MaximoCentavos)
            throw new ArgumentException(s.CobradoCentavos <= 0 ? "Escribe cuánto se cobró." : "Eso es demasiado para un servicio: revisa la cantidad.");
        var nota = string.IsNullOrWhiteSpace(s.Nota) ? null : s.Nota.Trim();
        if (nota?.Length > ServicioDeImpresion.LargoNota)
            throw new ArgumentException($"La nota lleva hasta {ServicioDeImpresion.LargoNota} letras.");

        var trabajos = await Trabajos.Where(t => ids.Contains(t.Id) && t.SucursalId == sucursalId).ToListAsync(ct);
        if (trabajos.Count != ids.Count)
            throw new InvalidOperationException("Una de las impresiones ya no existe: vuelve a abrir F2.");
        if (trabajos.FirstOrDefault(t => t.Cobro != EstadoCobroImpresion.PorCobrar) is { } yaNo)
            throw new InvalidOperationException($"«{yaNo.Documento}» ya no está por cobrar.");

        // Las que ya estaban en otro servicio: ese se quita completo.
        foreach (var anterior in trabajos.Select(t => t.ServicioId).OfType<Guid>().Distinct().ToList())
            await QuitarDeAsync(anterior, ct);

        var orden = trabajos.OrderBy(t => t.ImpresoUtc).ThenBy(t => t.Id).ToList();
        var nuevo = new ServicioDeImpresion
        {
            SucursalId = sucursalId, Clave = servicio.Clave, Nombre = servicio.Nombre, Nota = nota, CobradoCentavos = s.CobradoCentavos,
            PrecioImpresionCentavos = orden.Sum(t => t.PrecioDeLaImpresionCentavos), UsuarioId = s.UsuarioId, MarcadoUtc = pos.Reloj.GetUtcNow().UtcDateTime,
            Sugerido = orden.Select(t => t.Tipo == TipoTrabajoImpresion.Impresion ? ServiciosReconocidos.De(t.Documento, t.Caras) : null).OfType<ServicioReconocido>()
                .FirstOrDefault()?.Clave,
        };
        Servicios.Add(nuevo);
        var partes = ServicioDeImpresion.Repartir(s.CobradoCentavos, [.. orden.Select(t => t.PrecioDeLaImpresionCentavos)]);
        for (var i = 0; i < orden.Count; i++)
            orden[i].MarcarServicio(nuevo.Id, partes[i]);
        await db.SaveChangesAsync(ct);
        return orden;
    }

    /// <summary>Quita el servicio: sus impresiones que faltan cobrar vuelven a su precio de impresión. Si ya se cobró alguna, no se quita.</summary>
    public async Task QuitarAsync(Guid sucursalId, Guid servicioId, CancellationToken ct = default)
    {
        var servicio = await Servicios.SingleOrDefaultAsync(x => x.Id == servicioId && x.SucursalId == sucursalId, ct)
            ?? throw new InvalidOperationException("Ese servicio ya no existe.");
        await QuitarDeAsync(servicio.Id, ct);
        await db.SaveChangesAsync(ct);
    }

    private async Task QuitarDeAsync(Guid servicioId, CancellationToken ct)
    {
        // Las que se marcan otra vez ya están en el contexto: se toman de ahí, con sus cambios.
        var suyas = await Trabajos.Where(t => t.ServicioId == servicioId).ToListAsync(ct);
        if (suyas.FirstOrDefault(t => t.Cobro != EstadoCobroImpresion.PorCobrar) is { } cobrada)
            throw new InvalidOperationException($"«{cobrada.Documento}» ya se cobró con ese servicio: ya no se puede cambiar.");
        foreach (var t in suyas)
            t.QuitarServicio();
        if (await Servicios.FindAsync([servicioId], ct) is { } servicio)
            Servicios.Remove(servicio);
    }

    /// <summary>Los servicios de esas impresiones, para enseñarlos en F2.</summary>
    public async Task<Dictionary<Guid, ServicioDeImpresion>> DeAsync(IEnumerable<TrabajoImpresion> trabajos, CancellationToken ct = default)
    {
        var ids = trabajos.Select(t => t.ServicioId).OfType<Guid>().Distinct().ToList();
        return ids.Count == 0 ? [] : await Servicios.AsNoTracking().Where(x => ids.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);
    }
}
