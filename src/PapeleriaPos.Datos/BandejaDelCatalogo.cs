using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Inventario;
using PapeleriaPos.Nucleo.Ventas;

namespace PapeleriaPos.Datos;

/// <summary>
/// Lo que el POS guarda del catálogo entra a la bandeja hacia eleventa en el mismo guardado, en la misma transacción (terminar el puente,
/// docs/propuestas/puente-terminacion.md, sección 5, G3). Antes una vuelta lo descubría por versión cada 30 segundos, y un reinicio en ese
/// rato lo dejaba solo en el POS. Solo con el POS mandando en el catálogo en la sucursal de esta instalación. Lo mandan el puente y
/// <c>CatalogoParaEleventa.ArmarAsync</c>, con lo que diga el POS al mandarlo. Solo sirve para convivir con eleventa: se quita al dejarlo.
/// </summary>
/// <remarks>
/// <para>
/// Entra cada variante de mercancía que el guardado toca: su producto, ella, sus presentaciones, sus códigos, sus precios generales, lo que
/// se le quita y su costo capturado. Es lo mismo que la vuelta descubría por versión. Lo hace <see cref="PosDbContext"/> al guardar, así
/// cubre todos los caminos (la ficha, agrupar, el menudeo al recibir, los códigos de una factura, el mayoreo, la depuración) sin que cada
/// uno se acuerde.
/// </para>
/// <para>
/// No encola lo que guarda la lectura de eleventa ni la importación (<see cref="PosDbContext.SinEncolarElCatalogo"/>): eso viene de
/// eleventa y no se le regresa.
/// </para>
/// </remarks>
public static class BandejaDelCatalogo
{
    /// <summary>
    /// Pone en la bandeja esas variantes, solo las de mercancía que no esperan ya. Una variante que ya espera no entra otra vez: lo que se
    /// manda es lo que dice el POS al mandarlo. No guarda. Regresa cuántas entraron.
    /// </summary>
    public static async Task<int> PonerAsync(PosDbContext db, IReadOnlyCollection<Guid> variantes, DateTime ahoraUtc, CancellationToken ct = default)
    {
        if (variantes.Count == 0)
            return 0;
        var esperan = (await db.EnviosAEleventa.AsNoTracking()
            .Where(e => e.Tipo == TipoEnvioEleventa.Producto && e.Estado == EstadoEnvioEleventa.Pendiente && e.VarianteId != null)
            .Select(e => e.VarianteId!.Value).ToListAsync(ct)).ToHashSet();
        esperan.UnionWith(db.ChangeTracker.Entries<EnvioAEleventa>()
            .Where(e => e.State == EntityState.Added && e.Entity.Tipo == TipoEnvioEleventa.Producto).Select(e => e.Entity.VarianteId).OfType<Guid>());
        var deMercancia = await DeMercanciaAsync(db, variantes.Where(v => !esperan.Contains(v)).ToList(), ct);
        var creado = ahoraUtc;
        foreach (var id in deMercancia.Order())
        {
            db.EnviosAEleventa.Add(new EnvioAEleventa { Tipo = TipoEnvioEleventa.Producto, VarianteId = id, CreadoUtc = creado });
            creado = creado.AddTicks(1);
        }
        return deMercancia.Count;
    }

    /// <summary>
    /// Al guardar (lo llama <see cref="PosDbContext"/>, ya en la transacción y antes de mandar los cambios): las variantes que toca este
    /// guardado, a la bandeja, si el POS manda en el catálogo y quien guarda no lo apagó.
    /// </summary>
    /// <param name="deLaCopia">Lo que cambió de lo que lleva la copia de las cajas: lo mismo que sube la versión del catálogo.</param>
    /// <param name="quitadas">Las variantes de lo que se quitó o pasó a otra (su variante de antes).</param>
    internal static async Task AlGuardarAsync(PosDbContext db, IReadOnlyList<EntityEntry> deLaCopia, IEnumerable<Guid> quitadas, CancellationToken ct)
    {
        var costos = db.ChangeTracker.Entries<CostoCapturado>().Where(e => e.State == EntityState.Added).Select(e => e.Entity.VarianteId).ToList();
        if (!db.EncolarElCatalogo || deLaCopia.Count == 0 && costos.Count == 0)
            return;
        var variantes = new HashSet<Guid>(costos);
        variantes.UnionWith(quitadas);
        var productos = new HashSet<Guid>();
        var presentaciones = new HashSet<Guid>();
        foreach (var entrada in deLaCopia)
        {
            switch (entrada.Entity)
            {
                case Variante v:
                    variantes.Add(v.Id);
                    break;
                case Producto p:
                    productos.Add(p.Id);
                    break;
                case Presentacion p:
                    variantes.Add(p.VarianteId);
                    break;
                case Precio p when p.SucursalId is null:
                    variantes.Add(p.VarianteId);
                    break;
                case CodigoBarras c:
                    presentaciones.Add(c.PresentacionId);
                    break;
            }
        }
        if (variantes.Count == 0 && productos.Count == 0 && presentaciones.Count == 0)
            return;
        if (!await TrastiendaEnElPiloto.ElPosMandaAquiAsync(db, ct))
            return;
        // Las de un producto que cambió, y las de la presentación de un código: lo que está en memoria y lo de la base.
        if (productos.Count > 0)
        {
            variantes.UnionWith(db.ChangeTracker.Entries<Variante>().Where(e => productos.Contains(e.Entity.ProductoId)).Select(e => e.Entity.Id));
            variantes.UnionWith(await db.Variantes.AsNoTracking().Where(v => productos.Contains(v.ProductoId)).Select(v => v.Id).ToListAsync(ct));
        }
        if (presentaciones.Count > 0)
        {
            var enMemoria = db.ChangeTracker.Entries<Presentacion>().Where(e => presentaciones.Contains(e.Entity.Id)).ToList();
            variantes.UnionWith(enMemoria.Select(e => e.Entity.VarianteId));
            var faltan = presentaciones.Except(enMemoria.Select(e => e.Entity.Id)).ToList();
            if (faltan.Count > 0)
                variantes.UnionWith(await db.Presentaciones.AsNoTracking().Where(p => faltan.Contains(p.Id)).Select(p => p.VarianteId).ToListAsync(ct));
        }
        await PonerAsync(db, variantes, db.Reloj.GetUtcNow().UtcDateTime, ct);
    }

    /// <summary>De esas variantes, las de mercancía (lo demás no va a eleventa): con lo que este guardado agrega o cambia, y lo de la base.</summary>
    private static async Task<List<Guid>> DeMercanciaAsync(PosDbContext db, List<Guid> variantes, CancellationToken ct)
    {
        if (variantes.Count == 0)
            return [];
        var productoDe = new Dictionary<Guid, Guid>();
        foreach (var e in db.ChangeTracker.Entries<Variante>().Where(e => e.State != EntityState.Deleted))
            productoDe.TryAdd(e.Entity.Id, e.Entity.ProductoId);
        var faltan = variantes.Where(v => !productoDe.ContainsKey(v)).ToList();
        foreach (var grupo in faltan.Chunk(500))
            foreach (var v in await db.Variantes.AsNoTracking().Where(v => grupo.Contains(v.Id)).Select(v => new { v.Id, v.ProductoId }).ToListAsync(ct))
                productoDe.TryAdd(v.Id, v.ProductoId);
        var tipoDe = new Dictionary<Guid, TipoProducto>();
        foreach (var e in db.ChangeTracker.Entries<Producto>().Where(e => e.State != EntityState.Deleted))
            tipoDe.TryAdd(e.Entity.Id, e.Entity.Tipo);
        var productos = productoDe.Values.Where(p => !tipoDe.ContainsKey(p)).Distinct().ToList();
        foreach (var grupo in productos.Chunk(500))
            foreach (var p in await db.Productos.AsNoTracking().Where(p => grupo.Contains(p.Id)).Select(p => new { p.Id, p.Tipo }).ToListAsync(ct))
                tipoDe.TryAdd(p.Id, p.Tipo);
        // Mercancía es el primer valor de TipoProducto: sin el producto, no se da por mercancía.
        return variantes.Where(v => productoDe.TryGetValue(v, out var p) && tipoDe.TryGetValue(p, out var tipo) && tipo == TipoProducto.Mercancia).ToList();
    }
}
