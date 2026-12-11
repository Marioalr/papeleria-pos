using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Impresiones.Medicion;
using PapeleriaPos.Nucleo;

namespace PapeleriaPos.Impresiones.Datos;

/// <summary>
/// Lo que la venta del POS hace con las impresiones, y solo por aquí (la fachada): cargar las que se cobran en un ticket,
/// dejarlas cobradas con la venta, regresarlas a por cobrar si la venta se cancela o se devuelve, y lo que de ellas va en
/// el resumen del día. El cobro, las devoluciones y el resumen no tocan las tablas del módulo: así el módulo puede
/// cambiar sus tablas y su lógica sin tocar la venta, mientras esto siga diciendo lo mismo.
/// <para>
/// Todo va dentro de la transacción de la venta (o de la devolución) y lo guarda quien llama, así las impresiones quedan cobradas, o
/// vuelven a estar por cobrar, junto con la venta o con nada. <see cref="CobrarAsync"/> marca en la base ahí mismo, solo si siguen por
/// cobrar (2026-11-28): si la venta no se guarda, la transacción lo deshace con ella.
/// </para>
/// </summary>
public sealed class ImpresionesEnLaVenta(DbContext db, IPosParaImpresiones pos)
{
    private DbSet<TrabajoImpresion> Trabajos => db.Set<TrabajoImpresion>();
    private DbSet<TrabajoControlPrintCobrado> CobradosDeControlPrint => db.Set<TrabajoControlPrintCobrado>();

    /// <summary>Los trabajos que se van a cobrar en un ticket: todos tienen que existir en la sucursal y seguir por cobrar.</summary>
    public async Task<List<TrabajoImpresion>> ParaCobrarAsync(Guid sucursalId, IReadOnlyCollection<Guid> ids, CancellationToken ct = default)
    {
        var trabajos = await Trabajos.Where(t => ids.Contains(t.Id) && t.SucursalId == sucursalId).ToListAsync(ct);
        if (ids.Distinct().Where(id => trabajos.All(t => t.Id != id)).ToList() is { Count: > 0 } noEstan)
            throw new ImpresionesYaNoPorCobrar("Una de las impresiones ya no existe: quítala del ticket.", noEstan);
        if (trabajos.Where(t => t.Cobro != EstadoCobroImpresion.PorCobrar).ToList() is { Count: > 0 } yaNo)
            throw new ImpresionesYaNoPorCobrar(YaNoTexto(yaNo), [.. yaNo.Select(t => t.Id)]);
        return trabajos;
    }

    /// <summary>
    /// Las impresiones por cobrar de esos servicios que no vienen en el ticket (revisión del PR #310): un servicio con su producto se cobra
    /// completo; a medias se venderían dos RECIBO por uno.
    /// </summary>
    public Task<List<TrabajoImpresion>> DeSusServiciosQueFaltanAsync(IReadOnlyCollection<Guid> servicios, IReadOnlyCollection<Guid> enElTicket,
        CancellationToken ct = default) =>
        servicios.Count == 0
            ? Task.FromResult(new List<TrabajoImpresion>())
            : Trabajos.Where(t => t.ServicioId != null && servicios.Contains(t.ServicioId.Value) && t.Cobro == EstadoCobroImpresion.PorCobrar
                && !enElTicket.Contains(t.Id)).ToListAsync(ct);

    private static string YaNoTexto(IReadOnlyList<TrabajoImpresion> yaNo) => yaNo.Count == 1
        ? $"«{yaNo[0].Documento}» ya no está por cobrar: quítala del ticket."
        : $"{yaNo.Count} impresiones ya no están por cobrar: quítalas del ticket.";

    /// <summary>Lo que dice el cobro si en otra caja le cambiaron algo a una impresión del ticket mientras se cobraba (A8-01). No se cobró nada.</summary>
    public static string CambioTexto(IReadOnlyList<TrabajoImpresion> cambiaron) => cambiaron.Count == 1
        ? $"«{cambiaron[0].Documento}» cambió en otra caja mientras se cobraba (su precio, su papel o su servicio): quítala del ticket y vuelve a "
          + "elegirla en F2. No se cobró nada."
        : $"{cambiaron.Count} impresiones cambiaron en otra caja mientras se cobraba (su precio, su papel o su servicio): quítalas del ticket y "
          + "vuelve a elegirlas en F2. No se cobró nada.";

    /// <summary>De una impresión, lo que arma su cobro: el precio y el costo de la línea, su servicio y el papel que baja del inventario.</summary>
    private sealed record LoQueSeCobra(Guid Id, long PrecioCentavos, long CostoCentavos, Guid? ServicioId, Guid? PapelVarianteId, int Hojas)
    {
        public static LoQueSeCobra De(TrabajoImpresion t) => new(t.Id, t.PrecioCentavos, t.CostoCentavos, t.ServicioId, t.PapelVarianteId, t.Hojas);
    }

    /// <summary>
    /// Los que van en la línea «Impresiones» quedan cobrados con la venta (los que cargó <see cref="ParaCobrarAsync"/>). Va dentro de la
    /// transacción del cobro y revisa ahí mismo, en la base, que sigan por cobrar (2026-11-28, el hueco del cobro doble): se cargaron antes del
    /// candado, y otro cobro (otra caja, el celular) pudo cobrarlas mientras tanto. Si alguna ya no, <see cref="ImpresionesYaNoPorCobrar"/> y
    /// quien llama deshace todo el cobro.
    /// <para>
    /// También revisa que sigan como se cargaron (auditoría 2, A8-01): con lo que se cargó se armaron la línea (su precio y su costo), las de
    /// los servicios con su producto y el papel que baja del inventario. Si en otra caja les cambiaron el precio, el papel o el servicio mientras
    /// tanto, la venta llevaba un precio y la impresión otro. Entonces tampoco se cobra nada (<see cref="ImpresionesYaNoPorCobrar"/>, con el
    /// texto de <see cref="CambioTexto"/>): la caja la quita y la vuelve a elegir en F2, ya con lo de ahora.
    /// </para>
    /// </summary>
    public async Task CobrarAsync(IReadOnlyCollection<TrabajoImpresion> trabajos, Guid ventaId, DateTime ahoraUtc, CancellationToken ct = default)
    {
        if (trabajos.Count == 0)
            return;
        var ids = trabajos.Select(t => t.Id).ToList();
        // Como están ahora (dentro del candado del cobro, nadie más escribe): las que siguen por cobrar, ¿con lo mismo que se cargó?
        var enLaBase = await Trabajos.AsNoTracking().Where(t => ids.Contains(t.Id) && t.Cobro == EstadoCobroImpresion.PorCobrar)
            .Select(t => new LoQueSeCobra(t.Id, t.PrecioCentavos, t.CostoCentavos, t.ServicioId, t.PapelVarianteId, t.Hojas)).ToListAsync(ct);
        if (trabajos.Where(t => enLaBase.FirstOrDefault(a => a.Id == t.Id) is { } a && a != LoQueSeCobra.De(t)).ToList() is { Count: > 0 } cambiaron)
            throw new ImpresionesYaNoPorCobrar(CambioTexto(cambiaron), [.. cambiaron.Select(t => t.Id)]);
        // Se marcan cobradas solo si siguen por cobrar, en un paso (nadie las toma entre leer y escribir). La venta todavía no está en la base:
        // se liga al guardar (abajo, en el contexto), con todo lo demás del cobro.
        var cobradas = await Trabajos.Where(t => ids.Contains(t.Id) && t.Cobro == EstadoCobroImpresion.PorCobrar)
            .ExecuteUpdateAsync(t => t.SetProperty(x => x.Cobro, EstadoCobroImpresion.Cobrada).SetProperty(x => x.CobroUtc, ahoraUtc), ct);
        if (cobradas != ids.Count)
        {
            var yaNo = await Trabajos.AsNoTracking().Where(t => ids.Contains(t.Id) && (t.Cobro != EstadoCobroImpresion.Cobrada || t.CobroUtc != ahoraUtc))
                .Select(t => t.Id).ToListAsync(ct);
            var deEstas = trabajos.Where(t => yaNo.Contains(t.Id)).ToList();
            throw new ImpresionesYaNoPorCobrar(YaNoTexto(deEstas.Count > 0 ? deEstas : [.. trabajos]), [.. (deEstas.Count > 0 ? deEstas : [.. trabajos]).Select(t => t.Id)]);
        }
        // En el contexto, con su venta: se guarda con ella.
        foreach (var trabajo in trabajos)
            trabajo.Cobrar(ventaId, ahoraUtc);
    }

    /// <summary>
    /// Cómo están esas impresiones del módulo (2026-11-28, para el celular): por cobrar, cobradas (con su venta), no vendidas, en un trámite o
    /// que ya no están. Las de otra sucursal, como que no están.
    /// </summary>
    public async Task<List<(Guid Id, EstadoCobroImpresion? Cobro, Guid? VentaId, DateTime? CobroUtc, string? Documento)>> EstadosAsync(Guid sucursalId,
        IReadOnlyCollection<Guid> ids, CancellationToken ct = default)
    {
        var hay = await Trabajos.AsNoTracking().Where(t => ids.Contains(t.Id) && t.SucursalId == sucursalId)
            .Select(t => new { t.Id, t.Cobro, t.VentaId, t.CobroUtc, t.Documento }).ToListAsync(ct);
        return [.. ids.Distinct().Select(id => hay.FirstOrDefault(h => h.Id == id) is { } h
            ? (h.Id, (EstadoCobroImpresion?)h.Cobro, h.VentaId, h.CobroUtc, (string?)h.Documento)
            : (id, null, null, null, null))];
    }

    /// <summary>Las hojas de un papel que se usaron en lo cobrado, y el producto del inventario que es ese papel.</summary>
    public sealed record PapelUsado(Guid VarianteId, string Papel, int Hojas);

    /// <summary>
    /// El papel de lo que se cobra (el dueño, 2026-11-16: «que la existencia se descuente a la par»): por cada papel de la
    /// Configuración que tiene su producto del inventario, las hojas de esos trabajos. Lo que no tiene tamaño (las copias del
    /// panel sin él) o su papel no tiene producto, no cuenta. La venta lo saca del inventario en la misma transacción.
    /// </summary>
    public async Task<List<PapelUsado>> PapelUsadoAsync(Guid sucursalId, IEnumerable<TrabajoImpresion> trabajos, CancellationToken ct = default)
    {
        var lista = trabajos.Where(t => t.Hojas > 0).ToList();
        if (lista.Count == 0)
            return [];
        var costos = await new RegistroImpresiones(db, pos).CostosAsync(sucursalId, ct);
        // El papel del inventario que se eligió en F2 (2026-11-30); si no, el producto del papel de la Configuración.
        return lista
            .Select(t => t.PapelVarianteId is { } elegido
                ? (VarianteId: (Guid?)elegido, Nombre: t.PapelProducto ?? "Papel elegido", t.Hojas)
                : costos.PaperOfJob(t.Tamano, t.TipoPapel) is { VarianteId: { } suyo } p
                    ? (suyo, p.Producto ?? $"{p.Size} {p.Group}", t.Hojas)
                    : (null, "", t.Hojas))
            .Where(x => x.VarianteId is not null)
            .GroupBy(x => x.VarianteId!.Value)
            .Select(g => new PapelUsado(g.Key, g.First().Nombre, g.Sum(x => x.Hojas)))
            .ToList();
    }

    /// <summary>
    /// Si se cancela la venta o se devuelve su línea «Impresiones», sus trabajos vuelven a estar por cobrar; los de Control Print
    /// dejan de contar como cobrados aquí (si allá siguen por cobrar, su tarjeta vuelve a salir).
    /// </summary>
    public Task LiberarAsync(Guid ventaId, CancellationToken ct = default) => LiberarAsync(ventaId, impresiones: true, copias: true, ct);

    /// <summary>
    /// Lo de una de las dos líneas (2026-10-29): <paramref name="impresiones"/>, los trabajos impresos; <paramref name="copias"/>, las
    /// copias del panel (las del módulo y las de Control Print). Así, devolver la línea de copias no vuelve a ofrecer las impresiones.
    /// </summary>
    public Task<List<TrabajoImpresion>> LiberarAsync(Guid ventaId, bool impresiones, bool copias, CancellationToken ct = default) =>
        LiberarAsync(ventaId, impresiones, copias, [], [], ct);

    /// <summary>
    /// Como la de arriba, con los servicios registrados que van en su propia línea (2026-12-02): <paramref name="servicios"/>, las claves de los
    /// servicios cuyos trabajos se liberan; <paramref name="conSuLinea"/>, las que en esa venta no iban en «Impresiones» (devolver «Impresiones»
    /// no las libera). Regresa los trabajos del módulo que se liberaron (su papel regresa al inventario).
    /// </summary>
    public async Task<List<TrabajoImpresion>> LiberarAsync(Guid ventaId, bool impresiones, bool copias, IReadOnlyCollection<string> servicios,
        IReadOnlyCollection<string> conSuLinea, CancellationToken ct = default)
    {
        var trabajos = await Trabajos.Where(t => t.VentaId == ventaId).ToListAsync(ct);
        var ids = trabajos.Select(t => t.ServicioId).OfType<Guid>().Distinct().ToList();
        var claves = ids.Count == 0 ? [] : await db.Set<ServicioDeImpresion>().AsNoTracking().Where(s => ids.Contains(s.Id))
            .ToDictionaryAsync(s => s.Id, s => s.Clave, ct);
        var liberados = new List<TrabajoImpresion>();
        foreach (var trabajo in trabajos)
        {
            var clave = trabajo.Tipo != TipoTrabajoImpresion.Copia && trabajo.ServicioId is { } id ? claves.GetValueOrDefault(id) : null;
            var libera = trabajo.Tipo == TipoTrabajoImpresion.Copia ? copias
                : clave is not null && conSuLinea.Contains(clave) ? servicios.Contains(clave)
                : impresiones;
            if (!libera)
                continue;
            trabajo.Liberar();
            liberados.Add(trabajo);
        }
        var ahora = pos.Reloj.GetUtcNow().UtcDateTime;
        foreach (var cobrado in await CobradosDeControlPrint.Where(c => c.VentaId == ventaId && c.LiberadoUtc == null).ToListAsync(ct))
        {
            if (cobrado.EsCopia ? copias : impresiones)
                cobrado.LiberadoUtc = ahora;
        }
        return liberados;
    }

    // ── Control Print (solo se lee: 2026-10-25) ──────────────────────────────

    /// <summary>
    /// De esos trabajos de Control Print, los que esta caja ya cobró y siguen cobrados (sin liberar): sus tarjetas ya no se
    /// muestran, aunque allá sigan «por cobrar».
    /// </summary>
    public async Task<List<TrabajoControlPrintCobrado>> CobradosAsync(Guid sucursalId, IReadOnlyCollection<long> ids, CancellationToken ct = default) =>
        ids.Count == 0
            ? []
            : await CobradosDeControlPrint.AsNoTracking()
                .Where(c => c.SucursalId == sucursalId && ids.Contains(c.TrabajoId) && c.LiberadoUtc == null)
                .ToListAsync(ct);

    /// <summary>
    /// Los de Control Print que esta caja (de cualquier sucursal del servicio, si <paramref name="sucursalId"/> va vacía) cobró y siguen
    /// cobrados, vistos por Control Print desde <paramref name="desdeUtc"/>: los de los días que se ven en la cola.
    /// </summary>
    public async Task<List<TrabajoControlPrintCobrado>> CobradosDesdeAsync(Guid? sucursalId, DateTime desdeUtc, CancellationToken ct = default) =>
        await CobradosDeControlPrint.AsNoTracking()
            .Where(c => (sucursalId == null || c.SucursalId == sucursalId) && c.LiberadoUtc == null && c.DetectadoUtc >= desdeUtc)
            .ToListAsync(ct);

    /// <summary>
    /// Los de Control Print que van en la línea «Impresiones» quedan cobrados aquí, con la venta (ya revisados allá: siguen por
    /// cobrar y con ese precio). En Control Print siguen «por cobrar»: el POS nunca le escribe.
    /// </summary>
    public void CobrarControlPrint(Guid sucursalId, IEnumerable<TrabajoControlPrintParaCobrar> trabajos, Guid ventaId, DateTime ahoraUtc)
    {
        foreach (var t in trabajos)
            CobradosDeControlPrint.Add(new TrabajoControlPrintCobrado
            {
                SucursalId = sucursalId, TrabajoId = t.Id, DetectadoUtc = t.DetectadoUtc, VentaId = ventaId, Documento = Recortar(t.Documento, 200),
                Pc = Recortar(t.Pc, 100), PrecioCentavos = t.PrecioCentavos, CostoCentavos = t.CostoCentavos, CobradoUtc = ahoraUtc,
                EsCopia = t.EsCopia, SinRevisar = t.SinRevisar,
            });
    }

    /// <summary>Lo que se cobró de Control Print en una venta (los vigentes y los ya liberados).</summary>
    public async Task<List<TrabajoControlPrintCobrado>> DeControlPrintEnLaVentaAsync(Guid ventaId, CancellationToken ct = default) =>
        await CobradosDeControlPrint.AsNoTracking().Where(c => c.VentaId == ventaId).OrderBy(c => c.TrabajoId).ToListAsync(ct);

    private static string Recortar(string texto, int largo) => texto.Length <= largo ? texto : texto[..largo];

    /// <summary>
    /// Lo de las impresiones en el resumen del día (hora de México): las que se marcaron no vendidas, con su costo (es
    /// pérdida), y lo que contaron las impresoras contra lo registrado. Lo cobrado ya va en las ventas (la línea «Impresiones»).
    /// </summary>
    public async Task<ImpresionesDelDia> ResumenDelDiaAsync(Guid sucursalId, DateOnly fecha, CancellationToken ct = default)
    {
        var desde = HoraMexico.AUtc(fecha.ToDateTime(TimeOnly.MinValue));
        var hasta = HoraMexico.AUtc(fecha.AddDays(1).ToDateTime(TimeOnly.MinValue));
        var noVendidas = await Trabajos.AsNoTracking()
            .Where(i => i.SucursalId == sucursalId && i.Cobro == EstadoCobroImpresion.NoVendida && i.CobroUtc >= desde && i.CobroUtc < hasta)
            .Select(i => i.CostoCentavos).ToListAsync(ct);
        // Cada impresora contra lo registrado en ella, sumadas (2026-11-03).
        var contador = await new ServicioImpresora(db, pos).ComparacionDeLaSucursalAsync(sucursalId, fecha, ct);
        return new ImpresionesDelDia(noVendidas.Count, noVendidas.Sum(), contador);
    }
}

/// <summary>Las impresiones en el resumen del día.</summary>
/// <param name="NoVendidas">Las que se marcaron no vendidas ese día.</param>
/// <param name="CostoNoVendidasCentavos">Lo que costaron: es pérdida.</param>
/// <param name="Contador">Lo que contó la impresora contra lo registrado; vacío sin dos lecturas del contador para ese día.</param>
public sealed record ImpresionesDelDia(int NoVendidas, long CostoNoVendidasCentavos, CounterCheck? Contador);

/// <summary>
/// Una o más impresiones del ticket ya no están por cobrar (se cobraron en otro ticket, se marcaron no vendidas, ya no existen): no se cobra
/// nada (2026-11-28). En la caja se dice el mensaje; el celular recibe un 409 con <see cref="Ids"/> para quitarlas.
/// </summary>
public sealed class ImpresionesYaNoPorCobrar(string mensaje, IReadOnlyList<Guid> ids) : InvalidOperationException(mensaje)
{
    public IReadOnlyList<Guid> Ids { get; } = ids;
}
