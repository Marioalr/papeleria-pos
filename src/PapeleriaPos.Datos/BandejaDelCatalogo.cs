using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Importacion;
using PapeleriaPos.Nucleo.Inventario;
using PapeleriaPos.Nucleo.Ventas;

namespace PapeleriaPos.Datos;

/// <summary>
/// Lo que el POS guarda del catálogo entra a la bandeja hacia eleventa en el mismo guardado, en la misma transacción (terminar el puente,
/// docs/propuestas/puente-terminacion.md, sección 5, G3). Antes una vuelta lo descubría por versión cada 30 segundos, y un reinicio en ese
/// rato lo dejaba solo en el POS. Solo si esta PC le escribe a eleventa lo del catálogo (<see cref="IInterruptorConEleventa.DaDeAlta"/>). Lo
/// mandan el puente y <c>CatalogoParaEleventa.ArmarAsync</c>, con lo que diga el POS al mandarlo. Solo sirve para convivir con eleventa: se
/// quita al dejarlo.
/// </summary>
/// <remarks>
/// <para>
/// Entra cada variante de mercancía que el guardado toca: su producto, ella, sus presentaciones, sus códigos, sus precios generales, lo que
/// se le quita y su costo capturado. Es lo mismo que la vuelta descubría por versión. Lo hace <see cref="PosDbContext"/> al guardar, así
/// cubre todos los caminos (la ficha, agrupar, el menudeo al recibir, los códigos de una factura, el mayoreo, la depuración) sin que cada
/// uno se acuerde.
/// </para>
/// <para>
/// Lo que eleventa ya tiene entra solo con el «Interruptor con eleventa» prendido (sección 6; respuesta 1 de la revisora del PR 3,
/// 2026-12-11): apagado, eleventa manda en eso, y cambiarlo aquí (el nombre, agrupar) no lo toca allá. Si quien guarda lo revisó con el
/// interruptor prendido (<see cref="PosDbContext.ConElInterruptor"/>), entra aunque el interruptor se apague mientras espera el candado de
/// escritura: lo encolado se manda siempre (G2 a).
/// </para>
/// <para>
/// De lo que eleventa todavía no tiene, entra en cualquier estado del interruptor el alta de una variante que se crea en ese guardado, o la
/// de una cuya alta ya va en camino (pendiente o por revisar: un cambio la vuelve a intentar, como antes). Lo que ya existía solo aquí no se
/// da de alta ni al editarlo ni al recibirlo: su alta, con su existencia inicial, llega con el PR 5 del puente (secciones 3.2 y 3.4;
/// respuesta 2 de la revisora del PR 2, 2026-12-11). Si no, el alta entraría allá en cero y la lectura siguiente borraría la existencia que
/// solo estaba aquí.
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
    public static Task<int> PonerAsync(PosDbContext db, IReadOnlyCollection<Guid> variantes, DateTime ahoraUtc, CancellationToken ct = default) =>
        PonerInternoAsync(db, variantes, ahoraUtc, escalonar: true, ct);

    private static async Task<int> PonerInternoAsync(PosDbContext db, IReadOnlyCollection<Guid> variantes, DateTime ahoraUtc, bool escalonar,
        CancellationToken ct)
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
            if (escalonar)
                creado = creado.AddTicks(1);
        }
        return deMercancia.Count;
    }

    /// <summary>
    /// Al guardar (lo llama <see cref="PosDbContext"/>, ya en la transacción y antes de mandar los cambios): las variantes que toca este
    /// guardado, a la bandeja, si esta PC le escribe a eleventa lo del catálogo y quien guarda no lo apagó.
    /// </summary>
    /// <param name="deLaCopia">Lo que cambió de lo que lleva la copia de las cajas: lo mismo que sube la versión del catálogo.</param>
    /// <param name="quitadas">Las variantes de lo que se quitó o pasó a otra (su variante de antes).</param>
    /// <remarks>Corre con la detección de cambios apagada (lo seguido ya se comparó al entrar al guardado): no compara todo otra vez.</remarks>
    internal static async Task AlGuardarAsync(PosDbContext db, IReadOnlyList<EntityEntry> deLaCopia, IEnumerable<Guid> quitadas, CancellationToken ct)
    {
        // Lo que viene de eleventa (la lectura, con decenas de miles de registros seguidos) ni se revisa.
        if (!db.EncolarElCatalogo)
            return;
        var costos = db.ChangeTracker.Entries<CostoCapturado>().Where(e => e.State == EntityState.Added).Select(e => e.Entity.VarianteId).ToList();
        if (deLaCopia.Count == 0 && costos.Count == 0)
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
        // Fuera del piloto, o con esta PC sin escribirle a eleventa lo del catálogo, nada entra (respuesta 8 de la revisora del PR 3).
        if (db.Interruptor is not { DaDeAlta: true })
            return;
        // Lo que eleventa ya tiene, con el interruptor prendido: el que revisó quien guarda, o el de ahora.
        var prendido = db.GuardaConElInterruptor || db.ElInterruptor == Nucleo.Contratos.EstadoDelInterruptor.Prendido;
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
        // La hora de la edición que acaba de anotar PrepararCambios, sin escalonar ticks: así VueltaAsync sabe que este envío viene de una edición real.
        var ahora = deLaCopia.Select(e => (e.Entity as IVersionado)?.ModificadoUtc).FirstOrDefault(t => t is not null)
            ?? db.ChangeTracker.Entries<CostoCapturado>().Where(e => e.State == EntityState.Added).Select(e => (DateTime?)e.Entity.FechaUtc).FirstOrDefault()
            ?? db.Reloj.GetUtcNow().UtcDateTime;
        await PonerInternoAsync(db, await LasQueEntranAsync(db, variantes, prendido, ct), ahora, escalonar: false, ct);
    }

    /// <summary>
    /// De esas variantes, las que pueden ir a la bandeja al guardar: las que se crean en este guardado y las que tienen su alta en camino
    /// (<see cref="AltasEnCaminoAsync"/>), en cualquier estado del interruptor, y las que eleventa ya tiene, solo con él prendido
    /// (<paramref name="prendido"/>). Lo que ya existía solo aquí, no.
    /// </summary>
    private static async Task<List<Guid>> LasQueEntranAsync(PosDbContext db, HashSet<Guid> variantes, bool prendido, CancellationToken ct)
    {
        var creadas = db.ChangeTracker.Entries<Variante>().Where(e => e.State == EntityState.Added).Select(e => e.Entity.Id).ToHashSet();
        var conEleventa = await TrastiendaEnElPiloto.DeEleventaAsync(db, variantes, ct);
        conEleventa.UnionWith(db.ChangeTracker.Entries<MapeoImportacion>()
            .Where(e => e.State == EntityState.Added && e.Entity.Origen == TrastiendaEnElPiloto.Eleventa && e.Entity.Entidad == nameof(Variante))
            .Select(e => e.Entity.IdNuevo));
        var porVer = variantes.Where(v => !conEleventa.Contains(v) && !creadas.Contains(v)).ToList();
        var enCamino = porVer.Count == 0 ? [] : await AltasEnCaminoAsync(db, porVer, conPorRevisar: true, ct);
        return variantes.Where(v => conEleventa.Contains(v) ? prendido : creadas.Contains(v) || enCamino.Contains(v)).ToList();
    }

    /// <summary>
    /// De esas variantes (que eleventa no tiene), las que tienen su alta en camino: su último envío del catálogo sigue pendiente (también uno
    /// que se intentó y no se sabe si entró) o, con <paramref name="conPorRevisar"/>, quedó por revisar.
    /// </summary>
    public static async Task<HashSet<Guid>> AltasEnCaminoAsync(PosDbContext db, IReadOnlyCollection<Guid> variantes, bool conPorRevisar, CancellationToken ct = default)
    {
        var enCamino = new HashSet<Guid>();
        foreach (var grupo in variantes.Distinct().Chunk(500))
        {
            var envios = await db.EnviosAEleventa.AsNoTracking()
                .Where(e => e.Tipo == TipoEnvioEleventa.Producto && e.VarianteId != null && grupo.Contains(e.VarianteId.Value))
                .Select(e => new { Variante = e.VarianteId!.Value, e.CreadoUtc, e.Estado }).ToListAsync(ct);
            foreach (var ultimo in envios.GroupBy(e => e.Variante).Select(g => g.MaxBy(e => e.CreadoUtc)!))
                if (ultimo.Estado == EstadoEnvioEleventa.Pendiente || conPorRevisar && ultimo.Estado == EstadoEnvioEleventa.PorRevisar)
                    enCamino.Add(ultimo.Variante);
        }
        return enCamino;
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
