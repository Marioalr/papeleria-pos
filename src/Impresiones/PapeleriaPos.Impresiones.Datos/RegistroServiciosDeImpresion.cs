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

    /// <summary>Lo que se dice si lo cobrado deja una impresión debajo de lo que cuesta imprimirla (sin decir el costo: no todos lo ven).</summary>
    public const string DebajoDelCosto = "Con eso, la impresión queda debajo de lo que cuesta imprimirla: no se puede.";

    /// <summary>
    /// Marca esas impresiones (por cobrar, de la sucursal) como un servicio, con lo que se cobró en total. Las que ya estaban en otro servicio lo
    /// dejan, y ese otro se quita completo (sus demás impresiones vuelven a su precio): un servicio no se queda a medias. Ninguna queda debajo
    /// de lo que cuesta imprimirla, como con Ctrl+E (dueño, 2026-12-03, D5; auditoría 2, A8-02).
    /// </summary>
    /// <param name="alMarcar">
    /// Lo que quien llama agrega para guardarse junto con el servicio (su renglón en la bitácora), con las impresiones en orden y lo que se
    /// cobraba por imprimirlas.
    /// </param>
    public async Task<List<TrabajoImpresion>> MarcarAsync(Guid sucursalId, SolicitudServicioImpresion s,
        Action<IReadOnlyList<TrabajoImpresion>, long>? alMarcar = null, CancellationToken ct = default)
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
        var quitadas = new List<TrabajoImpresion>();
        foreach (var anterior in trabajos.Select(t => t.ServicioId).OfType<Guid>().Distinct().ToList())
            quitadas.AddRange(await QuitarDeAsync(anterior, ct));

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
            if (orden[i].DebajoDelCosto(partes[i]))
                throw new InvalidOperationException(orden.Count == 1 ? DebajoDelCosto
                    : $"Repartido entre ellas, «{orden[i].Documento}» queda debajo de lo que cuesta imprimirla: no se puede.");
        for (var i = 0; i < orden.Count; i++)
            orden[i].MarcarServicio(nuevo.Id, partes[i]);
        alMarcar?.Invoke(orden, nuevo.PrecioImpresionCentavos);
        // Solo si todas (también las del servicio que se quitó) siguen por cobrar (auditoría 2, A8-01): otra caja pudo cobrar alguna entre
        // leerlas y guardar, y el servicio quedaba en una impresión ya cobrada, con un precio que nadie cobró.
        await RegistroImpresiones.GuardarSiSiguenPorCobrarAsync(db, [.. orden, .. quitadas], ct);
        return orden;
    }

    /// <summary>
    /// Quita el servicio: sus impresiones que faltan cobrar vuelven a su precio de impresión. Si ya se cobró alguna, no se quita, tampoco si se
    /// cobra en otra caja mientras tanto (A8-01).
    /// </summary>
    public async Task QuitarAsync(Guid sucursalId, Guid servicioId, CancellationToken ct = default)
    {
        var servicio = await Servicios.SingleOrDefaultAsync(x => x.Id == servicioId && x.SucursalId == sucursalId, ct)
            ?? throw new InvalidOperationException("Ese servicio ya no existe.");
        var suyas = await QuitarDeAsync(servicio.Id, ct);
        await RegistroImpresiones.GuardarSiSiguenPorCobrarAsync(db, suyas, ct);
    }

    /// <summary>Quita el servicio de sus impresiones (en el contexto, sin guardar) y regresa cuáles eran.</summary>
    private async Task<List<TrabajoImpresion>> QuitarDeAsync(Guid servicioId, CancellationToken ct)
    {
        // Las que se marcan otra vez ya están en el contexto: se toman de ahí, con sus cambios.
        var suyas = await Trabajos.Where(t => t.ServicioId == servicioId).ToListAsync(ct);
        if (suyas.FirstOrDefault(t => t.Cobro != EstadoCobroImpresion.PorCobrar) is { } cobrada)
            throw new InvalidOperationException($"«{cobrada.Documento}» ya se cobró con ese servicio: ya no se puede cambiar.");
        foreach (var t in suyas)
            t.QuitarServicio();
        if (await Servicios.FindAsync([servicioId], ct) is { } servicio)
            Servicios.Remove(servicio);
        return suyas;
    }

    /// <summary>Los servicios de esas impresiones, para enseñarlos en F2.</summary>
    public async Task<Dictionary<Guid, ServicioDeImpresion>> DeAsync(IEnumerable<TrabajoImpresion> trabajos, CancellationToken ct = default)
    {
        var ids = trabajos.Select(t => t.ServicioId).OfType<Guid>().Distinct().ToList();
        return ids.Count == 0 ? [] : await Servicios.AsNoTracking().Where(x => ids.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);
    }
}
