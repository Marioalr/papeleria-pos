using System.Globalization;
using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Datos;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Avisos;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Importacion;
using PapeleriaPos.Nucleo.Ventas;

namespace PapeleriaPos.Eleventa;

/// <summary>Lo que se le manda a eleventa de un producto, o por qué no se manda.</summary>
/// <param name="Descartada">No hace falta mandarlo (no va a eleventa, o ya no se vende y allá no está).</param>
public sealed record ProductoArmado(ProductoParaEleventa? Producto, string? PorRevisar, bool Descartada = false);

/// <summary>
/// El catálogo hacia eleventa cuando el POS manda en él (docs/propuestas/central-catalogo-unico.md, decisión 3 y paso A3;
/// docs/migracion-eleventa.md, «El catálogo, mandado a eleventa»): cada variante que cambió aquí va en la bandeja
/// (<see cref="TipoEnvioEleventa.Producto"/>) y el puente la pone en eleventa con
/// <see cref="EnvioEleventa.PonerProductoAsync(FirebirdSql.Data.FirebirdClient.FbConnection, CajaEnEleventa, ProductoParaEleventa, CancellationToken)"/>.
/// Aquí está lo que une las dos puntas: qué entra a la bandeja, cómo se arma el producto con lo que dice el POS al mandarlo, y qué
/// se guarda al entrar (su <c>PRODUCTOS.ID</c>, el departamento emparejado). Solo sirve para convivir con eleventa: se quita al dejarlo.
/// </summary>
public static class CatalogoParaEleventa
{
    /// <summary>Hasta qué versión del catálogo ya se puso en la bandeja (<see cref="Secuencia.Catalogo"/>).</summary>
    public const string Hasta = "catalogo-a-eleventa";

    /// <summary>Hasta qué hora (en ticks, UTC) ya se pusieron en la bandeja los costos capturados.</summary>
    public const string CostosHasta = "costos-a-eleventa";

    /// <summary>Lo que dice la bandeja de un producto que espera porque el POS ya no manda en el catálogo.</summary>
    public const string Apagado = "El POS ya no manda en el catálogo: este producto no se le escribe a eleventa mientras siga así.";

    private const string Origen = SincronizacionEleventa.Origen;
    private static readonly Cantidad Una = Cantidad.Unidades(1);

    /// <summary>Si alguna sucursal dice que el POS manda en el catálogo: entonces el catálogo baja a eleventa.</summary>
    public static Task<bool> ElPosMandaAsync(PosDbContext db, CancellationToken ct = default) =>
        db.ConfiguracionesSucursal.AsNoTracking().AnyAsync(c => c.ElPosMandaEnElCatalogo, ct);

    /// <summary>
    /// Pone en la bandeja cada variante de mercancía que cambió desde la última vez: su producto, ella, sus presentaciones y códigos,
    /// sus precios generales (por la versión del catálogo, que sube con cada cambio, venga de donde venga: F3, «Cambiar precios»,
    /// Excel, las temporadas, la depuración) y su costo capturado. La primera vez, todas. Una variante que ya espera en la bandeja no
    /// entra otra vez: lo que se manda es lo que dice el POS al mandarlo. Las marcas avanzan en la misma transacción: nada se queda
    /// fuera aunque se apague la PC. Regresa cuántas entraron.
    /// </summary>
    public static async Task<int> EncolarAsync(PosDbContext db, DateTime ahoraUtc, CancellationToken ct = default)
    {
        await using var transaccion = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(ct) : null;
        var version = await db.Secuencias.AsNoTracking().Where(s => s.Nombre == Secuencia.Catalogo).Select(s => s.Valor).FirstOrDefaultAsync(ct);
        var marca = await MarcaAsync(db, Hasta, ct);
        var costos = await MarcaAsync(db, CostosHasta, ct);
        var desde = marca.Valor;
        var costosDesde = new DateTime(costos.Valor, DateTimeKind.Utc);

        var cambiadas = new HashSet<Guid>();
        if (version > desde)
        {
            cambiadas.UnionWith(await db.Variantes.AsNoTracking().Where(v => v.Version > desde).Select(v => v.Id).ToListAsync(ct));
            cambiadas.UnionWith(await db.Variantes.AsNoTracking().Where(v => db.Productos.Any(p => p.Id == v.ProductoId && p.Version > desde))
                .Select(v => v.Id).ToListAsync(ct));
            cambiadas.UnionWith(await db.Presentaciones.AsNoTracking().Where(p => p.Version > desde).Select(p => p.VarianteId).ToListAsync(ct));
            cambiadas.UnionWith(await db.CodigosBarras.AsNoTracking().Where(c => c.Version > desde).Select(c => c.Presentacion!.VarianteId).ToListAsync(ct));
            cambiadas.UnionWith(await db.Precios.AsNoTracking().Where(p => p.Version > desde && p.SucursalId == null).Select(p => p.VarianteId).ToListAsync(ct));
            cambiadas.UnionWith(await db.Borrados.AsNoTracking().Where(b => b.Version > desde && b.VarianteId != null).Select(b => b.VarianteId!.Value).ToListAsync(ct));
        }
        cambiadas.UnionWith(await db.CostosCapturados.AsNoTracking().Where(c => c.FechaUtc > costosDesde).Select(c => c.VarianteId).ToListAsync(ct));
        var ultimoCosto = await db.CostosCapturados.AsNoTracking().MaxAsync(c => (DateTime?)c.FechaUtc, ct);

        var entraron = await PonerAsync(db, cambiadas, ahoraUtc, ct);
        marca.Valor = Math.Max(desde, version);
        if (ultimoCosto is { } u && u > costosDesde)
            costos.Valor = u.Ticks;
        await db.SaveChangesAsync(ct);
        if (transaccion is not null)
            await transaccion.CommitAsync(ct);
        return entraron;
    }

    /// <summary>Pone en la bandeja esas variantes (solo las de mercancía que no esperan ya); no guarda. Regresa cuántas entraron.</summary>
    private static async Task<int> PonerAsync(PosDbContext db, IReadOnlyCollection<Guid> variantes, DateTime ahoraUtc, CancellationToken ct)
    {
        if (variantes.Count == 0)
            return 0;
        var ids = variantes.ToList();
        var esperan = (await db.EnviosAEleventa.AsNoTracking()
            .Where(e => e.Tipo == TipoEnvioEleventa.Producto && e.Estado == EstadoEnvioEleventa.Pendiente && e.VarianteId != null)
            .Select(e => e.VarianteId!.Value).ToListAsync(ct)).ToHashSet();
        var esperanAqui = db.ChangeTracker.Entries<EnvioAEleventa>().Where(e => e.State == EntityState.Added && e.Entity.Tipo == TipoEnvioEleventa.Producto)
            .Select(e => e.Entity.VarianteId).OfType<Guid>();
        esperan.UnionWith(esperanAqui);
        var deMercancia = new List<Guid>();
        foreach (var grupo in ids.Chunk(500))
            deMercancia.AddRange(await db.Variantes.AsNoTracking()
                .Where(v => grupo.Contains(v.Id) && db.Productos.Any(p => p.Id == v.ProductoId && p.Tipo == TipoProducto.Mercancia))
                .OrderBy(v => v.Id).Select(v => v.Id).ToListAsync(ct));
        var creado = ahoraUtc;
        var entraron = 0;
        foreach (var id in deMercancia.Where(v => !esperan.Contains(v)))
        {
            db.EnviosAEleventa.Add(new EnvioAEleventa { Tipo = TipoEnvioEleventa.Producto, VarianteId = id, CreadoUtc = creado });
            creado = creado.AddTicks(1);
            entraron++;
        }
        return entraron;
    }

    private static async Task<Secuencia> MarcaAsync(PosDbContext db, string nombre, CancellationToken ct)
    {
        if (await db.Secuencias.FindAsync([nombre], ct) is { } ya)
            return ya;
        var nueva = new Secuencia { Nombre = nombre };
        db.Secuencias.Add(nueva);
        return nueva;
    }

    /// <summary>El <c>PRODUCTOS.ID</c> de eleventa de una variante (si la depuración juntó dos, el primero que se dio de alta allá).</summary>
    public static async Task<int?> ProductoDeEleventaAsync(PosDbContext db, Guid varianteId, CancellationToken ct = default) =>
        (await db.MapeosImportacion.AsNoTracking().Where(m => m.Origen == Origen && m.Entidad == nameof(Variante) && m.IdNuevo == varianteId)
            .Select(m => m.IdOrigen).ToListAsync(ct))
        .Select(i => int.TryParse(i, CultureInfo.InvariantCulture, out var n) ? n : (int?)null).OfType<int>().Order().Cast<int?>().FirstOrDefault();

    /// <summary>
    /// El producto como debe quedar en eleventa, con lo que dice el POS ahora: el nombre (con la variante, si la tiene), los códigos de
    /// la pieza (los de fábrica primero), el departamento, la unidad, el menudeo general, el mayoreo del F11 (la escala que se
    /// emparejó con el de eleventa; sin ella, sin mayoreo) y el último costo. Si ya no se vende (el producto o la variante
    /// desactivados, o juntada con otra en la depuración), la baja; si además allá no está, nada.
    /// </summary>
    public static async Task<ProductoArmado> ArmarAsync(PosDbContext db, Guid varianteId, DateTime ahoraUtc, CancellationToken ct = default)
    {
        var v = await db.Variantes.AsNoTracking().Include(x => x.Producto).Include(x => x.Presentaciones).ThenInclude(p => p.Codigos)
            .AsSplitQuery().SingleOrDefaultAsync(x => x.Id == varianteId, ct);
        if (v?.Producto is not { } producto)
            return new(null, "El producto ya no existe aquí.", Descartada: true);
        if (producto.Tipo != TipoProducto.Mercancia)
            return new(null, "No es mercancía: no va a eleventa.", Descartada: true);
        var enEleventa = await ProductoDeEleventaAsync(db, varianteId, ct);
        var nombre = string.IsNullOrWhiteSpace(v.Descripcion) ? producto.Nombre.Trim() : $"{producto.Nombre.Trim()} {v.Descripcion.Trim()}";
        var departamento = await db.Departamentos.AsNoTracking().Where(d => d.Id == producto.DepartamentoId).Select(d => d.Nombre).FirstOrDefaultAsync(ct) ?? "";
        var deptoEleventa = (await db.MapeosImportacion.AsNoTracking()
                .Where(m => m.Origen == Origen && m.Entidad == nameof(Departamento) && m.IdNuevo == producto.DepartamentoId).Select(m => m.IdOrigen).ToListAsync(ct))
            .Select(i => int.TryParse(i, CultureInfo.InvariantCulture, out var n) ? n : (int?)null).OfType<int>().Order().Cast<int?>().FirstOrDefault();
        var codigos = v.Presentaciones.Where(p => p.EsBase).SelectMany(p => p.Codigos)
            .OrderBy(c => c.Origen != OrigenCodigo.Fabrica).ThenBy(c => c.Codigo, StringComparer.Ordinal).Select(c => c.Codigo).ToList();
        var cuando = HoraMexico.ALocal(ahoraUtc);
        var (aGranel, medida) = v.UnidadBase switch
        {
            UnidadBase.Metro => (true, 3),
            UnidadBase.Kilogramo => (true, 4),
            UnidadBase.Litro => (true, 5),
            UnidadBase.PiezaAGranel => (true, 1),
            _ => (false, 1),
        };
        var depto = new DepartamentoParaEleventa(deptoEleventa, departamento);

        if (!producto.Activo || !v.Activa || v.JuntadaEnId is not null)
            return enEleventa is { } aBorrar
                ? new(new ProductoParaEleventa(aBorrar, codigos, nombre, depto, aGranel, medida, 0, 0, null, true, DarDeBaja: true, cuando), null)
                : new(null, "Ya no se vende y eleventa no lo tiene.", Descartada: true);

        var precios = await db.Precios.AsNoTracking().Where(p => p.VarianteId == varianteId && p.SucursalId == null && p.PresentacionId == null).ToListAsync(ct);
        if (precios.FirstOrDefault(p => p.CantidadMinima == Una) is not { } menudeo)
            return new(null, $"«{nombre}» no tiene precio por pieza: ponle uno en F3 y se manda solo.");
        var mayoreo = await MayoreoAsync(db, varianteId, precios, ct) ?? menudeo.PrecioCentavos;
        var costo = await UltimosCostos.DeAsync(db, varianteId, ct);
        return new(new ProductoParaEleventa(enEleventa, codigos, nombre, depto, aGranel, medida, menudeo.PrecioCentavos / 100m, mayoreo / 100m,
            costo is { } c ? c / 100m : null, UsaInventario: true, DarDeBaja: false, cuando), null);
    }

    /// <summary>
    /// El precio de la escala que hace de mayoreo (F11) en eleventa: la última que se emparejó con él desde que lo tiene (como la
    /// lectura, «Mayoreo por revisar»). Sin ella, vacío: sin mayoreo.
    /// </summary>
    private static async Task<long?> MayoreoAsync(PosDbContext db, Guid varianteId, IReadOnlyList<Precio> precios, CancellationToken ct)
    {
        var suyos = (await db.MayoreoPorRevisar.AsNoTracking().Where(m => m.VarianteId == varianteId).ToListAsync(ct)).OrderBy(m => m.Id).ToList();
        var desde = suyos.Skip(suyos.FindLastIndex(m => m.PrecioMayoreoCentavos == 0 || m.Motivo == SincronizacionEleventa.MotivoSinMayoreo) + 1)
            .LastOrDefault(m => m.Escala is not null)?.Escala;
        return desde is { } d && precios.FirstOrDefault(p => p.CantidadMinima == d && p.CantidadMinima != Una) is { } escala ? escala.PrecioCentavos : null;
    }

    /// <summary>
    /// Lo que se guarda aquí cuando el producto entró: su <c>PRODUCTOS.ID</c> si se dio de alta (desde ahí sus ventas y sus conteos
    /// ya no van como artículo común) y el departamento emparejado; si es la primera vez que se empareja ese departamento, sus demás
    /// productos van a la bandeja (los que se mandaron antes se quedaron en el que tenían). Regresa lo que hay que revisar, si algo.
    /// </summary>
    public static async Task<string?> AlEntrarAsync(PosDbContext db, EnvioAEleventa envio, ProductoEnEleventa r, DateTime ahoraUtc, CancellationToken ct = default)
    {
        var varianteId = envio.VarianteId!.Value;
        envio.IdEleventa = r.ProductoId;
        if (r.Alta)
        {
            // Lo que tenía antes (un producto que se eliminó allá) ya no es suyo: las ventas usarían el más viejo.
            var viejos = await db.MapeosImportacion.Where(m => m.Origen == Origen && m.Entidad == nameof(Variante) && m.IdNuevo == varianteId).ToListAsync(ct);
            db.MapeosImportacion.RemoveRange(viejos.Where(m => m.IdOrigen != r.ProductoId.ToString(CultureInfo.InvariantCulture)));
            if (!viejos.Any(m => m.IdOrigen == r.ProductoId.ToString(CultureInfo.InvariantCulture)))
                db.MapeosImportacion.Add(new MapeoImportacion
                {
                    Origen = Origen, Entidad = nameof(Variante), IdOrigen = r.ProductoId.ToString(CultureInfo.InvariantCulture), IdNuevo = varianteId,
                });
        }
        var departamentoId = await db.Variantes.AsNoTracking().Where(v => v.Id == varianteId).Select(v => v.Producto!.DepartamentoId).FirstOrDefaultAsync(ct);
        if (r.Departamento is { } depto && departamentoId != Guid.Empty
            && !await db.MapeosImportacion.AnyAsync(m => m.Origen == Origen && m.Entidad == nameof(Departamento) && m.IdNuevo == departamentoId, ct))
        {
            db.MapeosImportacion.Add(new MapeoImportacion
            {
                Origen = Origen, Entidad = nameof(Departamento), IdOrigen = depto.ToString(CultureInfo.InvariantCulture), IdNuevo = departamentoId,
            });
            await PonerAsync(db, await db.Variantes.AsNoTracking().Where(v => v.Producto!.DepartamentoId == departamentoId && v.Id != varianteId)
                .Select(v => v.Id).ToListAsync(ct), ahoraUtc, ct);
        }
        // Allá no hay ese departamento: un aviso por departamento (no uno por producto), que se quita cuando se empareja.
        var avisos = new RegistroAvisos(db);
        var sucursales = await db.ConfiguracionesSucursal.AsNoTracking().Where(c => c.ElPosMandaEnElCatalogo).Select(c => c.SucursalId).ToListAsync(ct);
        var clave = $"{ClaveDelDepartamento}{departamentoId}";
        foreach (var sucursal in sucursales)
        {
            if (r.FaltaElDepartamento)
            {
                var nombre = await db.Departamentos.AsNoTracking().Where(d => d.Id == departamentoId).Select(d => d.Nombre).FirstOrDefaultAsync(ct);
                await avisos.PonerAsync(new AvisoNuevo(sucursal, ModulosDeAvisos.Eleventa.Clave, clave, NivelAviso.Atencion,
                    $"Falta en eleventa el departamento «{nombre}»",
                    "El POS manda en el catálogo y sus productos van a eleventa, pero allá no hay un departamento con ese nombre: se quedan en el que tenían "
                    + "(los nuevos, sin departamento). Dalo de alta en eleventa con el mismo nombre."), ct);
            }
            else if (r.Departamento is not null)
                await avisos.QuitarAsync(sucursal, ModulosDeAvisos.Eleventa.Clave, clave, ct: ct);
        }
        return r.CodigoDistinto is { } codigo
            ? $"En eleventa sigue con el código {codigo}, que aquí ya no tiene: el código no se cambia desde aquí (allá es la llave del producto). "
                + "Cámbialo en eleventa o regrésalo aquí."
            : null;
    }

    /// <summary>La clave de los avisos de un departamento que falta en eleventa: le sigue el ID del departamento de aquí.</summary>
    public const string ClaveDelDepartamento = "catalogo-departamento:";

    /// <summary>Cómo se lee en la bandeja y en el registro: «Producto «Lápiz HB»».</summary>
    public static async Task<string> QueEsAsync(PosDbContext db, Guid? varianteId, CancellationToken ct = default)
    {
        var v = await db.Variantes.AsNoTracking().Where(x => x.Id == varianteId).Select(x => new { x.Descripcion, x.Producto!.Nombre }).FirstOrDefaultAsync(ct);
        return v is null ? "Producto del catálogo" : $"Producto «{(string.IsNullOrWhiteSpace(v.Descripcion) ? v.Nombre : $"{v.Nombre} {v.Descripcion}")}»";
    }
}
