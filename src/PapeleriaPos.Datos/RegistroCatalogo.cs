using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Control;
using PapeleriaPos.Nucleo.Inventario;
using PapeleriaPos.Nucleo.Usuarios;
using PapeleriaPos.Nucleo.Ventas;

namespace PapeleriaPos.Datos;

/// <summary>
/// F3 Productos (docs/fase-2-inventario.md, entrega 1): buscar, ver y editar un producto con sus variantes,
/// presentaciones, códigos y precios; el código interno para lo que no trae; y el alta rápida desde la caja.
/// Los cambios de precio quedan en el historial (lo escribe la base) y en la bitácora.
/// <para>
/// Con <paramref name="lecturaDeEleventa"/> (el piloto con eleventa, con su lectura prendida), de los productos de eleventa
/// no se cambia lo que pone la lectura (<see cref="TrastiendaEnElPiloto"/>): la ficha lo dice y al guardar se revisa. Ese es el
/// candado del catálogo (<paramref name="catalogoDeEleventa"/>, que sin decirlo es el mismo): se suelta con el «Interruptor con eleventa»
/// prendido (<see cref="TrastiendaEnElPiloto.CatalogoEnEleventaAsync"/>). Si al guardar ya no lo está, no se guarda y la pantalla ofrece
/// prenderlo otra vez (<see cref="InterruptorApagado"/>, M8): quien guarda lo de eleventa con él prendido lo dice (<see cref="PosDbContext.ConElInterruptor"/>).
/// Lo que se escribe en «¿Cuántas hay?» al dar de alta sigue el del inventario, con la lectura: se abre con el interruptor prendido y el
/// puente escribiendo (<paramref name="aEleventa"/>, <see cref="RecibirConEleventa"/>).
/// </para>
/// </summary>
public sealed class RegistroCatalogo(PosDbContext db, bool lecturaDeEleventa = false, bool? catalogoDeEleventa = null, bool aEleventa = false)
{
    /// <summary>El candado del catálogo: lo de eleventa no se cambia aquí.</summary>
    private bool CatalogoDeEleventa => catalogoDeEleventa ?? lecturaDeEleventa;

    /// <summary>
    /// Un producto que se quedó sin variantes al agrupar («Mover a otro producto…», terminar el puente, sección 2): se desactivó y lo suyo
    /// pasó a otro producto. No se lista ni se abre (la ficha no tiene qué enseñar) y no se edita: así no se reactiva vacío.
    /// </summary>
    public const string SeQuedoVacio = "Ese producto se quedó sin variantes al agruparlo: lo suyo pasó a otro producto, y este ya no se edita.";

    private const string SecuenciaCodigoInterno = "codigo-interno";
    private static readonly Cantidad Una = Cantidad.Unidades(1);

    private DateTime Ahora => db.Reloj.GetUtcNow().UtcDateTime;

    // ── Consultar ────────────────────────────────────────────────────────────

    public async Task<List<ProductoCatalogoDto>> BuscarAsync(
        Guid sucursalId, string? texto, Guid? departamentoId, bool soloPorCompletar, bool conInactivos, int maximo = 100, CancellationToken ct = default)
    {
        // Sin los que se quedaron vacíos al agrupar (SeQuedoVacio): no tienen nada que enseñar.
        var consulta = db.Productos.AsNoTracking().Where(p => p.Variantes.Any());
        if (!conInactivos)
            consulta = consulta.Where(p => p.Activo);
        if (departamentoId is { } d)
            consulta = consulta.Where(p => p.DepartamentoId == d);
        if (soloPorCompletar)
            consulta = consulta.Where(p => p.PorCompletar);
        var productos = await consulta
            .Select(p => new
            {
                p.Id, p.Nombre, Marca = p.Marca == null ? null : p.Marca.Nombre, Departamento = p.Departamento!.Nombre, p.Activo, p.PorCompletar,
                Variantes = p.Variantes.Select(v => v.Id).ToList(),
            })
            .ToListAsync(ct);

        var codigos = await db.CodigosBarras.AsNoTracking()
            .Select(c => new { c.Codigo, c.Presentacion!.VarianteId, c.Presentacion.EsBase }).ToListAsync(ct);
        var codigosPorVariante = codigos.ToLookup(c => c.VarianteId);
        if (!string.IsNullOrWhiteSpace(texto))
        {
            var palabras = Texto.Normalizar(texto).Split(' ', StringSplitOptions.RemoveEmptyEntries);
            productos = productos.Where(p =>
            {
                var todo = Texto.Normalizar($"{p.Nombre} {p.Marca} {string.Join(" ", p.Variantes.SelectMany(v => codigosPorVariante[v].Select(c => c.Codigo)))}");
                return palabras.All(todo.Contains);
            }).ToList();
        }
        productos = productos.OrderBy(p => p.Nombre, StringComparer.CurrentCultureIgnoreCase).Take(maximo).ToList();

        var primeras = productos.Where(p => p.Variantes.Count > 0).Select(p => p.Variantes[0]).ToList();
        var precios = await db.Precios.AsNoTracking()
            .Where(x => primeras.Contains(x.VarianteId) && x.PresentacionId == null && x.SucursalId == null).ToListAsync(ct);
        var existencias = await db.Existencias.AsNoTracking()
            .Where(e => e.SucursalId == sucursalId && primeras.Contains(e.VarianteId)).ToDictionaryAsync(e => e.VarianteId, e => e.Cantidad.EnUnidades, ct);
        return productos.Select(p =>
        {
            var primera = p.Variantes.Count > 0 ? p.Variantes[0] : (Guid?)null;
            var menudeo = primera is { } v ? precios.Where(x => x.VarianteId == v).MinBy(x => x.CantidadMinima)?.PrecioCentavos : null;
            var codigo = primera is { } w ? codigosPorVariante[w].OrderByDescending(c => c.EsBase).Select(c => c.Codigo).FirstOrDefault() : null;
            return new ProductoCatalogoDto(p.Id, p.Nombre, p.Marca, p.Departamento, p.Variantes.Count, codigo, menudeo,
                primera is { } x && existencias.TryGetValue(x, out var e) ? e : null, p.Activo, p.PorCompletar);
        }).ToList();
    }

    /// <summary>
    /// Los departamentos que se ofrecen (los activos) y las marcas. Los desactivados van aparte, solo para decir el de un
    /// producto que se quedó en uno (Productos › Departamentos).
    /// </summary>
    /// <summary>
    /// Un departamento de papel: «Papel», «Papeles», «Papel y cartulinas»… (normalizado, empieza con «PAPEL»), sin «Papelería», que es de
    /// todo. Decidido, por revisar (2026-11-16): así se reconoce que los departamentos ya están limpios.
    /// </summary>
    public static bool EsDePapel(string departamento) =>
        Texto.Normalizar(departamento) is var n && n.StartsWith("PAPEL", StringComparison.Ordinal) && !n.StartsWith("PAPELER", StringComparison.Ordinal);

    /// <summary>Lo que se puede elegir como el papel de las impresiones (<see cref="PapelesDelInventarioDto"/>).</summary>
    public async Task<PapelesDelInventarioDto> PapelesAsync(CancellationToken ct = default)
    {
        var departamentos = await DepartamentosDePapelAsync(ct);
        if (departamentos.Count == 0)
            return new([], []);
        var ids = departamentos.Select(d => d.Id).ToList();
        var variantes = await db.Variantes.AsNoTracking().Include(v => v.Producto)
            .Where(v => v.Activa && v.JuntadaEnId == null && v.Producto!.Activo && ids.Contains(v.Producto.DepartamentoId)).ToListAsync(ct);
        return new(departamentos.Select(d => d.Nombre).Order(StringComparer.CurrentCultureIgnoreCase).ToList(), Opciones(variantes),
            await PreciosDeMenudeoAsync(variantes, ct));
    }

    /// <summary>
    /// Para P en F2 sin departamento de papel (el dueño, 2026-12-02: «limitar la tecla P»): solo esos productos (los de los papeles de la
    /// Configuración), los activos, con su precio de menudeo. Nunca todo el catálogo.
    /// </summary>
    public async Task<PapelesDelInventarioDto> PapelesDeLaConfiguracionAsync(IReadOnlyCollection<Guid> productos, CancellationToken ct = default)
    {
        var ids = productos.Distinct().ToList();
        var variantes = ids.Count == 0 ? [] : await db.Variantes.AsNoTracking().Include(v => v.Producto)
            .Where(v => ids.Contains(v.Id) && v.Activa && v.JuntadaEnId == null && v.Producto!.Activo).ToListAsync(ct);
        return new([], Opciones(variantes), await PreciosDeMenudeoAsync(variantes, ct), DeLaConfiguracion: true);
    }

    /// <summary>Si la sucursal ya tiene departamentos de papel (con ellos, P ofrece sus productos; sin ellos, solo los de la Configuración).</summary>
    public async Task<bool> HayDepartamentoDePapelAsync(CancellationToken ct = default) => (await DepartamentosDePapelAsync(ct)).Count > 0;

    private async Task<List<Departamento>> DepartamentosDePapelAsync(CancellationToken ct) =>
        (await db.Departamentos.AsNoTracking().Where(d => d.Activo).ToListAsync(ct)).Where(d => EsDePapel(d.Nombre)).ToList();

    private static List<OpcionCatalogoDto> Opciones(IEnumerable<Variante> variantes) =>
        variantes.Select(v => new OpcionCatalogoDto(v.Id, Nombre(v.Producto!, v))).OrderBy(o => o.Nombre, StringComparer.CurrentCultureIgnoreCase).ToList();

    private async Task<Dictionary<Guid, long>> PreciosDeMenudeoAsync(IEnumerable<Variante> variantes, CancellationToken ct)
    {
        var ids = variantes.Select(v => v.Id).ToList();
        return ids.Count == 0 ? [] : (await db.Precios.AsNoTracking().Where(x => ids.Contains(x.VarianteId) && x.PresentacionId == null && x.SucursalId == null)
                .ToListAsync(ct))
            .Where(EsMenudeo).GroupBy(x => x.VarianteId).ToDictionary(g => g.Key, g => g.First().PrecioCentavos);
    }

    /// <summary>
    /// Un papel del inventario para una impresión (P en F2, 2026-11-30): su nombre, su precio de menudeo por hoja y su último costo. Con departamentos
    /// de papel, solo uno de ellos; sin ellos (todavía no se limpian), cualquier producto activo: quien llama lo limita a los de la Configuración
    /// (2026-12-02). Vacío si no se puede elegir.
    /// </summary>
    public async Task<Impresiones.PapelDelInventario?> PapelAsync(Guid varianteId, CancellationToken ct = default)
    {
        if (await db.Variantes.AsNoTracking().Include(v => v.Producto).SingleOrDefaultAsync(v => v.Id == varianteId, ct) is not
            { Activa: true, JuntadaEnId: null, Producto.Activo: true } variante)
            return null;
        var dePapel = (await db.Departamentos.AsNoTracking().Where(d => d.Activo).ToListAsync(ct)).Where(d => EsDePapel(d.Nombre)).Select(d => d.Id).ToList();
        if (dePapel.Count > 0 && !dePapel.Contains(variante.Producto!.DepartamentoId))
            return null;
        var precio = (await db.Precios.AsNoTracking().Where(x => x.VarianteId == varianteId).ToListAsync(ct)).Where(EsMenudeo).Select(x => x.PrecioCentavos)
            .FirstOrDefault();
        return new(variante.Id, Nombre(variante.Producto!, variante), precio, await UltimosCostos.DeAsync(db, varianteId, ct));
    }

    /// <summary>
    /// Lo que cuesta una hoja del producto de un papel (2026-11-30): su costo promedio en la sucursal (con existencia) o, si no, el último costo de
    /// compra más reciente con algún proveedor. Quien llama revisa el permiso.
    /// </summary>
    public async Task<CostoDelPapelDto> CostoDelPapelAsync(Guid varianteId, Guid sucursalId, CancellationToken ct = default)
    {
        var existencia = await db.Existencias.AsNoTracking().FirstOrDefaultAsync(e => e.VarianteId == varianteId && e.SucursalId == sucursalId, ct);
        if (existencia?.CostoPromedio is { } promedio and > 0)
            return new CostoDelPapelDto(promedio, "su costo promedio");
        var ultimo = await db.ProveedoresVariantes.AsNoTracking().Include(p => p.Proveedor)
            .Where(p => p.VarianteId == varianteId && p.UltimoCostoCentavos > 0)
            .OrderByDescending(p => p.UltimaCompraUtc).FirstOrDefaultAsync(ct);
        return ultimo is { UltimoCostoCentavos: { } costo }
            ? new CostoDelPapelDto(costo, ultimo.Proveedor is { } p ? $"su último costo con {p.Nombre}" : "su último costo de compra")
            : new CostoDelPapelDto(null, null);
    }

    public async Task<OpcionesCatalogoDto> OpcionesAsync(CancellationToken ct = default)
    {
        var departamentos = (await db.Departamentos.AsNoTracking().ToListAsync(ct)).OrderBy(d => d.Nombre, StringComparer.CurrentCultureIgnoreCase).ToList();
        List<OpcionCatalogoDto> Opciones(bool activos) => departamentos.Where(d => d.Activo == activos).Select(d => new OpcionCatalogoDto(d.Id, d.Nombre)).ToList();
        return new(Opciones(activos: true),
            (await db.Marcas.AsNoTracking().Where(m => m.Activa).Select(m => m.Nombre).ToListAsync(ct)).Order(StringComparer.CurrentCultureIgnoreCase).ToList(),
            Opciones(activos: false));
    }

    /// <summary>
    /// La ficha completa. El costo solo va si <paramref name="conCostos"/> (dueño y encargado). En el piloto con eleventa,
    /// dice qué pone la lectura en los productos de eleventa (eso no se cambia aquí).
    /// </summary>
    public async Task<FichaProductoDto?> FichaAsync(Guid productoId, Guid sucursalId, bool conCostos, CancellationToken ct = default)
    {
        var p = await db.Productos.AsNoTracking().Include(x => x.Marca)
            .Include(x => x.Variantes).ThenInclude(v => v.Presentaciones).ThenInclude(pr => pr.Codigos)
            .AsSplitQuery().SingleOrDefaultAsync(x => x.Id == productoId, ct);
        // Uno que se quedó vacío al agrupar no se abre (SeQuedoVacio): para la caja, ya no existe.
        if (p is null || p.Variantes.Count == 0)
            return null;
        var ids = p.Variantes.Select(v => v.Id).ToList();
        var precios = (await db.Precios.AsNoTracking().Where(x => ids.Contains(x.VarianteId) && x.SucursalId == null).ToListAsync(ct)).ToLookup(x => x.VarianteId);
        var existencias = await db.Existencias.AsNoTracking().Where(e => e.SucursalId == sucursalId && ids.Contains(e.VarianteId)).ToDictionaryAsync(e => e.VarianteId, ct);
        var proveedores = conCostos
            ? (await db.ProveedoresVariantes.AsNoTracking().Include(x => x.Proveedor).Where(x => ids.Contains(x.VarianteId)).ToListAsync(ct)).ToLookup(x => x.VarianteId)
            : null;
        var deEleventa = CatalogoDeEleventa ? await TrastiendaEnElPiloto.DeEleventaAsync(db, ids, ct) : new HashSet<Guid>();
        // Cómo se llama allá cada variante que ya está en eleventa (terminar el puente, sección 1), aunque mande el POS: se enseña de solo lectura.
        var enEleventa = lecturaDeEleventa ? await TrastiendaEnElPiloto.DeEleventaAsync(db, ids, ct) : new HashSet<Guid>();
        var ultimos = conCostos ? await UltimosCostos.DeAsync(db, ids, ct) : [];
        var promociones = await TrastiendaEnElPiloto.PromocionesAsync(db, deEleventa.SelectMany(v => precios[v]).Select(x => x.Id), ct);
        bool PoneLaLectura(Precio x) => deEleventa.Contains(x.VarianteId) && (EsMenudeo(x) || promociones.Contains(x.Id));

        return new FichaProductoDto(p.Id, p.Nombre, p.DepartamentoId, p.Marca?.Nombre, p.Tipo, p.Impuesto, p.ClaveSat, p.Activo, p.PorCompletar,
            p.Variantes.OrderBy(v => v.Descripcion, StringComparer.CurrentCultureIgnoreCase).Select(v =>
            {
                var presentaciones = v.Presentaciones.Where(x => x.Activa).OrderByDescending(x => x.EsBase).ThenBy(x => x.Factor).ToList();
                var existencia = existencias.GetValueOrDefault(v.Id);
                return new VarianteFichaDto(v.Id, v.Descripcion, v.UnidadBase, v.Activa,
                    presentaciones.Select(x => new PresentacionFichaDto(x.Id, x.Nombre, x.Factor.Milesimas, x.EsBase,
                        x.Codigos.OrderBy(c => c.Codigo).Select(c => new CodigoFichaDto(c.Codigo, c.Origen)).ToList())).ToList(),
                    precios[v.Id].OrderBy(x => x.PresentacionId is not null).ThenBy(x => x.CantidadMinima)
                        .Select(x => new PrecioFichaDto(presentaciones.FirstOrDefault(pr => pr.Id == x.PresentacionId)?.Nombre, x.CantidadMinima.Milesimas, x.PrecioCentavos,
                            PoneLaLectura(x)))
                        .ToList(),
                    existencia?.Cantidad.EnUnidades, conCostos ? existencia?.CostoPromedio : null,
                    proveedores?[v.Id].Select(x => new ProveedorFichaDto(x.ProveedorId, x.Proveedor!.Nombre, x.CodigoProveedor, x.UltimoCostoCentavos,
                        x.UltimaCompraUtc is { } u ? HoraMexico.ALocal(u) : null)).ToList(),
                    deEleventa.Contains(v.Id), new MinimoYMaximoDto(v.InventarioMinimo?.Milesimas, v.InventarioMaximo?.Milesimas),
                    ultimos.TryGetValue(v.Id, out var ultimo) ? ultimo : null,
                    NombreEnEleventa: lecturaDeEleventa && !string.IsNullOrWhiteSpace(v.NombreEnEleventa) ? v.NombreEnEleventa : null,
                    EnEleventa: enEleventa.Contains(v.Id),
                    AltaIntentada: v.HoraDelAltaUtc is not null);
            }).ToList(),
            deEleventa.Count > 0 ? TrastiendaEnElPiloto.ProductosEnEleventa : null, DeEleventaCompleto(p.Variantes, deEleventa));
    }

    /// <summary>El precio de menudeo, el que pone la lectura de eleventa: por unidad base, desde una.</summary>
    private static bool EsMenudeo(Precio x) => x.PresentacionId is null && x.SucursalId is null && x.CantidadMinima == Una;

    /// <summary>
    /// Si se vende lo pone la lectura cuando el producto es una sola variante de eleventa (como allá); si la depuración le juntó otras, o
    /// se le agregaron aquí, ya no. El departamento es de aquí (2026-11-07), y el nombre también: la lectura lo sigue mientras aquí no se
    /// renombre (terminar el puente, sección 1).
    /// </summary>
    private static bool DeEleventaCompleto(IReadOnlyCollection<Variante> variantes, HashSet<Guid> deEleventa) =>
        variantes.Count == 1 && deEleventa.Contains(variantes.First().Id);

    /// <summary>
    /// Los últimos movimientos de una variante en la sucursal, con la existencia que dejó cada uno y quién lo hizo (lo dice su
    /// documento, como en Inventario › Movimientos: <see cref="DocumentosDelKardex"/>).
    /// </summary>
    public async Task<List<MovimientoKardexDto>> KardexAsync(Guid varianteId, Guid sucursalId, int maximo = 200, CancellationToken ct = default)
    {
        var movimientos = await db.MovimientosInventario.AsNoTracking()
            .Where(m => m.VarianteId == varianteId && m.SucursalId == sucursalId).OrderBy(m => m.FechaUtc).ToListAsync(ct);
        var conExistencia = new List<(MovimientoInventario Movimiento, Cantidad Existencia)>();
        var existencia = Cantidad.Cero;
        foreach (var m in movimientos)
        {
            existencia += m.Cantidad;
            conExistencia.Add((m, existencia));
        }
        conExistencia.Reverse();
        var ultimos = conExistencia.Take(maximo).ToList();
        var documentos = await new DocumentosDelKardex(db).DeAsync(ultimos.Select(x => x.Movimiento).ToList(), ct);
        return ultimos.Select(x => new MovimientoKardexDto(HoraMexico.ALocal(x.Movimiento.FechaUtc), x.Movimiento.Tipo, x.Movimiento.Cantidad.EnUnidades,
            x.Existencia.EnUnidades, x.Movimiento.Motivo, x.Movimiento.DocumentoTipo, documentos[x.Movimiento.Id].Quien)).ToList();
    }

    // ── La página de Productos (entrega 8) ───────────────────────────────────

    /// <summary>
    /// La lista de la página de Productos, que abre llena (docs/propuesta-interfaz.md, «F3 Productos abre vacío hasta que se
    /// busca»). Sin texto, primero lo más vendido en 90 días (<paramref name="vendidos"/>, lo mismo con que la búsqueda de la
    /// venta ordena lo que el texto no distingue) y luego por nombre; con texto, antes el código exacto y lo que empieza con lo
    /// escrito. Cada palabra escrita va en el nombre, la marca, el departamento o un código, como en el prototipo. Trae los
    /// primeros <paramref name="maximo"/> y cuántos hay. El margen bajo y el margen de cada uno, solo para quien ve la
    /// utilidad: el servicio lo revisa aquí.
    /// </summary>
    /// <param name="sinPaginas">
    /// Todos, en el mismo orden y con los mismos filtros, sin las páginas: los que lleva el Excel de «Productos en Excel»
    /// (<see cref="RegistroProductosEnExcel"/>).
    /// </param>
    public async Task<ListaProductosDto> ListaAsync(
        Guid sucursalId, Guid usuarioId, string? texto, FiltroProductos filtro, Guid? departamentoId, bool conInactivos,
        IReadOnlyDictionary<Guid, int> vendidos, int maximo = 50, bool sinPaginas = false, CancellationToken ct = default)
    {
        var veUtilidad = await new ServicioControl(db).PuedeAsync(usuarioId, AccionControlada.VerUtilidad, ct);
        if (filtro == FiltroProductos.MargenBajo && !veUtilidad)
            throw new PermisoRequerido(AccionControlada.VerUtilidad, NivelPermiso.NoPermitido,
                "El margen lo ve quien tiene el permiso «Ver costos, utilidad y margen».");
        maximo = sinPaginas ? int.MaxValue : Math.Clamp(maximo, 1, 500);

        // Sin los que se quedaron vacíos al agrupar (SeQuedoVacio), tampoco con los inactivos: ni en la lista ni en su Excel.
        var consulta = db.Productos.AsNoTracking().Where(p => p.Variantes.Any());
        if (!conInactivos)
            consulta = consulta.Where(p => p.Activo);
        var todos = await consulta
            .Select(p => new
            {
                p.Id, p.Nombre, Marca = p.Marca == null ? null : p.Marca.Nombre, p.DepartamentoId, Departamento = p.Departamento!.Nombre,
                p.Activo, p.PorCompletar, p.Tipo,
                Variantes = p.Variantes.Select(v => new { v.Id, v.Descripcion, v.Activa, v.InventarioMinimo }).ToList(),
            })
            .ToListAsync(ct);
        var porCompletar = todos.Count(p => p.PorCompletar);
        var minimosDeInventario = todos.SelectMany(p => p.Variantes).Where(v => v.InventarioMinimo is not null)
            .ToDictionary(v => v.Id, v => v.InventarioMinimo);

        var codigos = (await db.CodigosBarras.AsNoTracking()
                .Select(c => new { c.Codigo, c.Presentacion!.VarianteId, c.Presentacion.EsBase }).ToListAsync(ct))
            .ToLookup(c => c.VarianteId);
        var existencias = await db.Existencias.AsNoTracking().Where(e => e.SucursalId == sucursalId)
            .ToDictionaryAsync(e => e.VarianteId, e => (e.Cantidad, e.CostoPromedio), ct);
        // La primera variante, la que se ve en la lista: las activas primero y por nombre, como en la ficha.
        static Guid? Primera<T>(IEnumerable<T> variantes, Func<T, Guid> id, Func<T, bool> activa, Func<T, string> descripcion) =>
            variantes.OrderByDescending(activa).ThenBy(descripcion, StringComparer.CurrentCultureIgnoreCase).Select(v => (Guid?)id(v)).FirstOrDefault();

        var productos = todos.Select(p => new
            {
                Producto = p,
                Primera = Primera(p.Variantes, v => v.Id, v => v.Activa, v => v.Descripcion),
                Codigos = p.Variantes.SelectMany(v => codigos[v.Id].Select(c => c.Codigo)).ToList(),
                Vendidos = p.Variantes.Sum(v => vendidos.GetValueOrDefault(v.Id)),
            })
            .Where(x => departamentoId is not { } d || x.Producto.DepartamentoId == d)
            .ToList();

        var consultaTexto = Texto.Normalizar(texto ?? "");
        if (consultaTexto.Length > 0)
        {
            var palabras = consultaTexto.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            productos = productos.Where(x =>
            {
                var todo = Texto.Normalizar($"{x.Producto.Nombre} {x.Producto.Marca} {x.Producto.Departamento} {string.Join(" ", x.Codigos)}");
                return palabras.All(todo.Contains);
            }).ToList();
        }

        // El margen de su primera variante, para el filtro y para quien lo ve: precio de menudeo contra costo promedio.
        var primeras = productos.Where(x => x.Primera is not null).Select(x => x.Primera!.Value).ToList();
        var menudeos = (await db.Precios.AsNoTracking()
                .Where(x => x.PresentacionId == null && x.SucursalId == null).Select(x => new { x.VarianteId, x.CantidadMinima, x.PrecioCentavos })
                .ToListAsync(ct))
            .GroupBy(x => x.VarianteId).ToDictionary(g => g.Key, g => g.MinBy(x => x.CantidadMinima)!.PrecioCentavos);
        var general = AlertasTelegram.Configuracion(db, sucursalId).MargenMinimoCentesimas;
        var minimos = await db.Departamentos.AsNoTracking().ToDictionaryAsync(d => d.Id, d => d.MargenMinimoCentesimas, ct);
        (int Margen, int Minimo)? MargenDe(Guid departamento, Guid? variante)
        {
            if (variante is not { } v || !menudeos.TryGetValue(v, out var precio) || precio <= 0
                || !existencias.TryGetValue(v, out var e) || e.CostoPromedio is not { } costo)
                return null;
            return (Margen.Calcular(precio, costo), minimos.GetValueOrDefault(departamento) ?? general);
        }
        Cantidad CantidadDe(Guid? variante) => variante is { } v && existencias.TryGetValue(v, out var e) ? e.Cantidad : Cantidad.Cero;
        decimal ExistenciaDe(Guid? variante) => CantidadDe(variante).EnUnidades;
        Cantidad? MinimoDe(Guid? variante) => variante is { } v ? minimosDeInventario.GetValueOrDefault(v) : null;

        productos = filtro switch
        {
            FiltroProductos.PorCompletar => productos.Where(x => x.Producto.PorCompletar).ToList(),
            // En su mínimo o debajo: el propio de su primera variante o, sin él, 3 o menos (PocaExistencia).
            FiltroProductos.PocaExistencia => productos
                .Where(x => x.Producto.Tipo == TipoProducto.Mercancia && x.Primera is not null
                    && PocaExistencia.Es(CantidadDe(x.Primera), MinimoDe(x.Primera))).ToList(),
            FiltroProductos.MargenBajo => productos
                .Where(x => MargenDe(x.Producto.DepartamentoId, x.Primera) is { } m && m.Margen < m.Minimo).ToList(),
            _ => productos,
        };

        var crudo = (texto ?? "").Trim();
        var ordenados = productos
            .OrderByDescending(x => crudo.Length > 0 && x.Codigos.Any(c => string.Equals(c, crudo, StringComparison.OrdinalIgnoreCase)))
            .ThenByDescending(x => consultaTexto.Length > 0 && Texto.Normalizar(x.Producto.Nombre).StartsWith(consultaTexto, StringComparison.Ordinal))
            .ThenByDescending(x => x.Vendidos)
            .ThenBy(x => x.Producto.Nombre, StringComparer.CurrentCultureIgnoreCase)
            .Take(maximo)
            .ToList();

        return new ListaProductosDto(ordenados.Select(x =>
            {
                var p = x.Producto;
                var servicio = p.Tipo != TipoProducto.Mercancia;
                var margen = veUtilidad ? MargenDe(p.DepartamentoId, x.Primera) : null;
                var codigo = x.Primera is { } v ? codigos[v].OrderByDescending(c => c.EsBase).Select(c => c.Codigo).FirstOrDefault() : null;
                return new ProductoEnListaDto(p.Id, p.Nombre, p.Marca, p.Departamento, p.Variantes.Count, codigo,
                    x.Primera is { } w && menudeos.TryGetValue(w, out var precio) ? precio : null,
                    servicio || x.Primera is null ? null : ExistenciaDe(x.Primera), servicio, p.Activo, p.PorCompletar,
                    margen?.Margen, margen?.Minimo, servicio ? null : MinimoDe(x.Primera)?.EnUnidades);
            }).ToList(),
            productos.Count, porCompletar, vendidos.Count > 0);
    }

    /// <summary>
    /// Los últimos movimientos de una variante en la sucursal, para el detalle de la página de Productos: cada uno con lo
    /// que quedó, contado hacia atrás desde la existencia de hoy (la copia del kardex que se guarda con cada movimiento),
    /// sin leer todo el kardex. El folio de la venta o de la compra va como en sus pantallas.
    /// </summary>
    public async Task<List<MovimientoProductoDto>> UltimosMovimientosAsync(Guid varianteId, Guid sucursalId, int maximo = 8, CancellationToken ct = default)
    {
        maximo = Math.Clamp(maximo, 1, 50);
        var queda = (await db.Existencias.AsNoTracking().SingleOrDefaultAsync(e => e.SucursalId == sucursalId && e.VarianteId == varianteId, ct))?.Cantidad
            ?? Cantidad.Cero;
        var ultimos = await db.MovimientosInventario.AsNoTracking()
            .Where(m => m.VarianteId == varianteId && m.SucursalId == sucursalId)
            .OrderByDescending(m => m.FechaUtc).ThenByDescending(m => m.Id)
            .Take(maximo).ToListAsync(ct);

        List<Guid> De(string tipo) => ultimos.Where(m => m.DocumentoTipo == tipo && m.DocumentoId is not null).Select(m => m.DocumentoId!.Value).Distinct().ToList();
        var ventasIds = De(nameof(Venta));
        var ventas = (await db.Ventas.AsNoTracking().Where(v => ventasIds.Contains(v.Id)).Select(v => new { v.Id, v.Serie, v.Folio }).ToListAsync(ct))
            .ToDictionary(v => v.Id, v => Folios.Texto(v.Serie, v.Folio));
        var comprasIds = De(nameof(Compra));
        var compras = await (from c in db.Compras.AsNoTracking()
                             join p in db.Proveedores.AsNoTracking() on c.ProveedorId equals p.Id
                             where comprasIds.Contains(c.Id)
                             select new { c.Id, c.Folio, Proveedor = p.Nombre }).ToDictionaryAsync(c => c.Id, c => $"C-{c.Folio} · {c.Proveedor}", ct);
        var devolucionesIds = De(nameof(Devolucion));
        var devoluciones = await (from d in db.Devoluciones.AsNoTracking()
                                  join v in db.Ventas.AsNoTracking() on d.VentaId equals v.Id
                                  where devolucionesIds.Contains(d.Id)
                                  select new { d.Id, v.Serie, v.Folio }).ToDictionaryAsync(d => d.Id, d => d.Folio is { } f ? $"de {Folios.Texto(d.Serie, f)}" : null, ct);

        string? Documento(MovimientoInventario m) => m.DocumentoTipo switch
        {
            nameof(Venta) when m.DocumentoId is { } id => ventas.GetValueOrDefault(id),
            nameof(Compra) when m.DocumentoId is { } id => compras.GetValueOrDefault(id),
            nameof(Devolucion) when m.DocumentoId is { } id => devoluciones.GetValueOrDefault(id),
            nameof(ConteoCiclico) => "del día",
            nameof(ConteoDepartamento) => "completo",
            nameof(TemporadaDelAnio) => "de la temporada",
            _ => null,
        };

        var resultado = new List<MovimientoProductoDto>();
        foreach (var m in ultimos)
        {
            resultado.Add(new MovimientoProductoDto(HoraMexico.ALocal(m.FechaUtc), m.Tipo, m.Cantidad.EnUnidades, queda.EnUnidades, Documento(m), m.Motivo));
            queda -= m.Cantidad;
        }
        return resultado;
    }

    // ── Guardar ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Da de alta o actualiza un producto con todo lo suyo. Lo hacen el dueño y el encargado (regla "Editar el
    /// catálogo"). Las variantes no se borran (se desactivan: tienen historia); una presentación solo se quita si nunca
    /// se vendió. Cada precio que cambia queda en la bitácora y avisa por Telegram, salvo los del dueño.
    /// </summary>
    public async Task<Guid> GuardarAsync(SolicitudGuardarProducto s, CancellationToken ct = default)
    {
        var control = new ServicioControl(db);
        var decision = await control.EvaluarAsync(s.UsuarioId, s.SucursalId, AccionControlada.EditarCatalogo, ct: ct);
        if (decision.Nivel != NivelPermiso.Permitido)
            throw new PermisoRequerido(AccionControlada.EditarCatalogo, NivelPermiso.NoPermitido, "El catálogo lo editan el dueño y el encargado.");
        var f = s.Producto;
        Validar(f);
        // «¿Cuántas hay?» del nuevo (2026-11-21, como «Hay» en eleventa): entra como un «Agregar inventario», con su permiso y sin el
        // piloto, en la misma transacción que el alta (se guardan los dos o ninguno). Se revisa antes de guardar nada.
        var conHay = f.Variantes.Where(v => v.HayMilesimas is { } h && h != 0).ToList();
        var agregar = conHay.Count > 0 ? new RegistroAgregarInventario(db, lecturaDeEleventa, aEleventa) : null;
        if (agregar is not null)
        {
            if (conHay.Any(v => v.Id is not null))
                throw new ArgumentException("Lo que ya hay se escribe al darlo de alta; después, en Inventario › Agregar inventario.");
            if (f.Tipo != TipoProducto.Mercancia)
                throw new ArgumentException("Un servicio no lleva inventario: quita lo que escribiste en «¿Cuántas hay?».");
            // Terminar el puente, sección 3.4 (PR 5): «¿Cuántas hay?» al dar de alta sale como ExistenciaInicial (no como recepción),
            // así que solo exige el permiso y se permite aunque el «Interruptor con eleventa» esté apagado.
            await agregar.ExigirAsync(s.UsuarioId, s.SucursalId, ct);
        }
        var departamento = await db.Departamentos.AsNoTracking().SingleOrDefaultAsync(d => d.Id == f.DepartamentoId, ct)
            ?? throw new ArgumentException("Elige el departamento.");
        await RevisarCodigosAsync(f, ct);

        var producto = f.Id is { } id
            ? await db.Productos.Include(p => p.Variantes).ThenInclude(v => v.Presentaciones).ThenInclude(p => p.Codigos).AsSplitQuery()
                .SingleOrDefaultAsync(p => p.Id == id, ct) ?? throw new InvalidOperationException("El producto ya no existe.")
            : null;
        // Uno que se quedó vacío al agrupar no se edita: ni se reactiva vacío ni se le agregan variantes (SeQuedoVacio).
        if (producto is { Variantes.Count: 0 })
            throw new InvalidOperationException(SeQuedoVacio);
        var nuevo = producto is null;
        // Un departamento desactivado (Productos › Departamentos) ya no se ofrece: no le llega un producto activo, ni nuevo, ni
        // que se cambie a él o se reactive en él. El que ya estaba ahí se sigue guardando mientras no cambie de departamento.
        if (!departamento.Activo && f.Activo && (producto is null || producto.DepartamentoId != departamento.Id || !producto.Activo))
            throw new InvalidOperationException($"El departamento «{departamento.Nombre}» está desactivado: elige otro.");
        // Lo de eleventa: con el candado, no; con el interruptor prendido, sí, y si al guardar ya no está prendido no se guarda (M8).
        if (lecturaDeEleventa && producto is not null && await CambiaLoDeEleventaAsync(producto, f, ct))
        {
            if (CatalogoDeEleventa)
                throw TrastiendaEnElPiloto.CandadoDelCatalogo(db);
            db.ConElInterruptor = true;
        }
        // El código de la pieza de lo que ya está en eleventa no cambia desde aquí, ni con el interruptor prendido: allá es la llave del producto
        // y la lectura lo regresaría (terminar el puente, sección 7). Se le pueden agregar otros.
        if (lecturaDeEleventa && !CatalogoDeEleventa && producto is not null && await QuitaElCodigoDeEleventaAsync(producto, f, ct) is { } sinCodigo)
            throw new InvalidOperationException($"El código de la pieza de «{sinCodigo}» ya está en eleventa: no se cambia desde aquí, porque allá es la "
                + "llave del producto. Puedes agregarle otros.");
        // Con el interruptor prendido (central-catalogo-unico.md, A3): como eleventa, lo que tiene existencia no se da de baja; primero se ajusta
        // a 0 (dueño, 2026-11-30). Nada se ajusta solo.
        if (lecturaDeEleventa && !CatalogoDeEleventa && producto is not null)
            await RevisarBajaConExistenciaAsync(producto, f, s.SucursalId, ct);
        if (producto is null)
        {
            producto = new Producto { Nombre = "" };
            db.Productos.Add(producto);
        }
        else if (f.Variantes.Where(v => v.Id is not null).Select(v => v.Id!.Value).ToHashSet() is var enviadas
                 && producto.Variantes.FirstOrDefault(v => !enviadas.Contains(v.Id)) is { } quitada)
            throw new InvalidOperationException($"La variante «{quitada.Descripcion}» no se puede quitar (tiene historia): desactívala.");

        if (!nuevo)
            await GuardarNombreEnEleventaAsync(producto, f, ct);
        // Con mayúscula al inicio si es nuevo o se cambió (2026-11-26): el que ya estaba así se queda (Texto.ConMayusculaInicial).
        (producto.Nombre, producto.DepartamentoId, producto.Tipo, producto.Impuesto, producto.Activo, producto.PorCompletar) =
            (Texto.ConMayusculaInicial(f.Nombre.Trim(), nuevo ? null : producto.Nombre), f.DepartamentoId, f.Tipo, f.Impuesto, f.Activo, false);
        producto.ClaveSat = string.IsNullOrWhiteSpace(f.ClaveSat) ? null : f.ClaveSat.Trim();
        producto.MarcaId = await MarcaAsync(f.Marca, ct);

        var cambios = new List<string>();
        var costosDeAhora = await UltimosCostos.DeAsync(db, f.Variantes.Where(v => v.Id is not null).Select(v => v.Id!.Value).ToList(), ct);
        var deEleventaAhora = lecturaDeEleventa && producto.Variantes.Count > 0
            ? await TrastiendaEnElPiloto.DeEleventaAsync(db, producto.Variantes.Select(v => v.Id).ToList(), ct) : [];
        bool? veCostos = null;
        var guardadas = new List<(VarianteFichaDto Ficha, Variante Variante)>();
        foreach (var fv in f.Variantes)
        {
            var variante = fv.Id is { } vid
                ? producto.Variantes.FirstOrDefault(v => v.Id == vid) ?? throw new InvalidOperationException("Una variante ya no existe.")
                : null;
            if (variante is null)
            {
                variante = new Variante { ProductoId = producto.Id };
                producto.Variantes.Add(variante);
                db.Variantes.Add(variante);
            }
            else if (variante.UnidadBase != fv.Unidad && await TieneHistoriaAsync(variante.Id, ct))
                cambios.Add(await CambioDeUnidadAsync(producto, variante, fv, f.Tipo, ct));
            guardadas.Add((fv, variante));
            (variante.Descripcion, variante.UnidadBase, variante.Activa) =
                (Texto.ConMayusculaInicial(fv.Descripcion.Trim(), fv.Id is null ? null : variante.Descripcion), fv.Unidad, fv.Activa);
            // Terminar el puente, sección 3.1 (PR 5): «Nombre en eleventa» se puede cambiar hasta el primer intento de alta.
            if (!deEleventaAhora.Contains(variante.Id) && variante.HoraDelAltaUtc is null && fv.NombreEnEleventa is { } nombreEleventa)
            {
                var limpio = nombreEleventa.Trim();
                if (limpio.Length > 255)
                    throw new ArgumentException($"El nombre en eleventa de «{Nombre(producto, variante)}» es de más de 255 letras.");
                if (limpio.Any(char.IsControl))
                    throw new ArgumentException($"El nombre en eleventa de «{Nombre(producto, variante)}» tiene caracteres que eleventa no guarda.");
                variante.NombreEnEleventa = limpio.Length > 0 ? limpio : null;
            }
            if (MinimoYMaximo(producto, variante, f.Tipo, fv.MinimoYMaximo, nueva: fv.Id is null) is { } cambioMinimo)
                cambios.Add(cambioMinimo);
            await PresentacionesAsync(variante, fv, ct);
            cambios.AddRange(await PreciosAsync(producto, variante, fv, nuevo, ct));
            // El costo escrito en la ficha (2026-11-16): solo si cambió, y solo quien ve los costos.
            if (fv.CostoCentavos is { } costo && costo != costosDeAhora.GetValueOrDefault(variante.Id, -1))
            {
                var quien = Nombre(producto, variante);
                if (costo is < 0 or > EntradaInventario.CostoMaximoCentavos)
                    throw new ArgumentException($"Revisa el costo de «{quien}»: va de $0.00 a {AlertasTelegram.Dinero(EntradaInventario.CostoMaximoCentavos)}.");
                veCostos ??= await VeCostosAsync(s.UsuarioId, ct);
                if (veCostos != true)
                    throw new PermisoRequerido(AccionControlada.VerUtilidad, NivelPermiso.NoPermitido, RegistroAgregarInventario.SinPermisoDelCosto);
                if (deEleventaAhora.Contains(variante.Id))
                {
                    if (CatalogoDeEleventa)
                        throw TrastiendaEnElPiloto.CandadoDelCatalogo(db);
                    db.ConElInterruptor = true;
                }
                db.CostosCapturados.Add(new CostoCapturado { VarianteId = variante.Id, CostoUnitarioCentavos = costo, UsuarioId = s.UsuarioId, FechaUtc = db.Reloj.GetUtcNow().UtcDateTime });
                cambios.Add(costosDeAhora.TryGetValue(variante.Id, out var antes)
                    ? $"Costo de «{quien}»: {AlertasTelegram.Dinero(antes)} → {AlertasTelegram.Dinero(costo)}"
                    : $"Costo de «{quien}»: {AlertasTelegram.Dinero(costo)}");
            }
        }

        var nombre = producto.Nombre;
        control.Registrar(s.SucursalId, null, s.UsuarioId, AccionControlada.EditarCatalogo, nuevo ? $"Alta de «{nombre}»" : $"Editó «{nombre}»");
        foreach (var cambio in cambios)
            control.Registrar(s.SucursalId, null, s.UsuarioId, AccionControlada.EditarCatalogo, cambio);
        if (agregar is null)
        {
            await db.SaveChangesAsync(ct);
            return producto.Id;
        }

        // Con lo que ya hay: el alta y sus entradas, juntos. Dentro de la transacción de quien llama, en esa.
        await using var transaccion = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(ct) : null;
        try
        {
            await db.SaveChangesAsync(ct);
            foreach (var (fv, variante) in guardadas.Where(g => g.Ficha.HayMilesimas is { } h && h != 0))
                await agregar.AlDarDeAltaAsync(new SolicitudAgregarInventario(Ids.Nuevo(), s.UsuarioId, s.SucursalId, variante.Id, fv.HayMilesimas!.Value,
                    fv.CostoCentavos), ct);
            await db.SaveChangesAsync(ct);
            if (transaccion is not null)
                await transaccion.CommitAsync(ct);
        }
        catch
        {
            // Sin el inventario no queda el alta: nada a medias en el contexto.
            db.ChangeTracker.Clear();
            throw;
        }
        return producto.Id;
    }

    /// <summary>
    /// Solo el precio de menudeo de una variante: el sugerido después de una compra con margen bajo, u otro. Queda en la
    /// bitácora y avisa por Telegram como cualquier cambio de precio del catálogo.
    /// </summary>
    public async Task CambiarMenudeoAsync(SolicitudPrecioMenudeo s, CancellationToken ct = default)
    {
        var control = new ServicioControl(db);
        if ((await control.EvaluarAsync(s.UsuarioId, s.SucursalId, AccionControlada.EditarCatalogo, ct: ct)).Nivel != NivelPermiso.Permitido)
            throw new PermisoRequerido(AccionControlada.EditarCatalogo, NivelPermiso.NoPermitido, "Los precios los cambian el dueño y el encargado.");
        if (lecturaDeEleventa && (await TrastiendaEnElPiloto.DeEleventaAsync(db, [s.VarianteId], ct)).Count > 0)
        {
            if (CatalogoDeEleventa)
                throw TrastiendaEnElPiloto.CandadoDelCatalogo(db);
            db.ConElInterruptor = true;
        }
        if (s.PrecioCentavos <= 0)
            throw new ArgumentException("Escribe el precio.");
        var variante = await db.Variantes.Include(v => v.Producto).SingleOrDefaultAsync(v => v.Id == s.VarianteId, ct)
            ?? throw new InvalidOperationException("El producto ya no existe.");
        var menudeo = (await db.Precios.Where(p => p.VarianteId == variante.Id && p.PresentacionId == null && p.SucursalId == null).ToListAsync(ct))
            .MinBy(p => p.CantidadMinima);
        if (menudeo is null)
        {
            db.Precios.Add(new Precio { VarianteId = variante.Id, PrecioCentavos = s.PrecioCentavos });
            control.Registrar(s.SucursalId, null, s.UsuarioId, AccionControlada.EditarCatalogo,
                $"Precio de «{Nombre(variante.Producto!, variante)}»: nuevo {AlertasTelegram.Dinero(s.PrecioCentavos)}");
        }
        else if (menudeo.PrecioCentavos != s.PrecioCentavos)
        {
            control.Registrar(s.SucursalId, null, s.UsuarioId, AccionControlada.EditarCatalogo,
                $"Precio de «{Nombre(variante.Producto!, variante)}»: {AlertasTelegram.Dinero(menudeo.PrecioCentavos)} → {AlertasTelegram.Dinero(s.PrecioCentavos)}");
            menudeo.PrecioCentavos = s.PrecioCentavos;
        }
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Las unidades entre las que se cambia lo que ya tiene movimientos, con los mismos números (2026-11-07: el listón que en
    /// eleventa es por pieza y se vende por metro): la pieza, la pieza a granel, el metro y el litro. El kilo y lo que lleva
    /// una conversión se quedan en la depuración.
    /// </summary>
    private static bool SinConversion(UnidadBase unidad) => unidad is UnidadBase.Pieza or UnidadBase.PiezaAGranel or UnidadBase.Metro or UnidadBase.Litro;

    /// <summary>
    /// Cambiar la unidad de una variante que ya tiene movimientos (ventas, compras, conteos): solo entre las que no cambian las
    /// cantidades (<see cref="SinConversion"/>), sin convertir nada. A la pieza no pasa con una existencia (en cualquier
    /// sucursal), un mínimo o un máximo con fracciones: primero se arreglan. Devuelve el cambio, para la bitácora.
    /// </summary>
    private async Task<string> CambioDeUnidadAsync(Producto producto, Variante variante, VarianteFichaDto fv, TipoProducto tipo, CancellationToken ct)
    {
        var nombre = Nombre(producto, variante);
        if (!SinConversion(variante.UnidadBase) || !SinConversion(fv.Unidad))
            throw new InvalidOperationException($"«{nombre}» ya tiene movimientos: aquí su unidad se cambia entre pieza, pieza a granel, metro y litro, con los "
                + "mismos números; el kilo y lo que lleva una conversión se cambian en la depuración.");
        if (!fv.Unidad.AdmiteFracciones())
        {
            var existencias = await db.Existencias.AsNoTracking().Where(e => e.VarianteId == variante.Id).Select(e => e.Cantidad).ToListAsync(ct);
            if (existencias.Any(c => !c.EsEntera))
                throw new InvalidOperationException($"«{nombre}» tiene existencia con fracciones: así no se vende por pieza. Déjalo a granel o ajusta antes su existencia.");
            // Los que se quedan: los que manda la ficha (ya revisados en su unidad nueva) o, sin ellos, los que tiene.
            var (minimo, maximo) = tipo != TipoProducto.Mercancia ? (null, null)
                : fv.MinimoYMaximo is { } mm ? (mm.MinimoMilesimas is { } a ? new Cantidad(a) : (Cantidad?)null, mm.MaximoMilesimas is { } b ? new Cantidad(b) : (Cantidad?)null)
                : (variante.InventarioMinimo, variante.InventarioMaximo);
            if (minimo is { EsEntera: false } || maximo is { EsEntera: false })
                throw new InvalidOperationException($"«{nombre}» tiene mínimo o máximo con fracciones: así no se vende por pieza. Cámbialos a piezas enteras.");
        }
        return $"Unidad de «{nombre}»: {UnidadEnTexto(variante.UnidadBase)} → {UnidadEnTexto(fv.Unidad)}";
    }

    private static string UnidadEnTexto(UnidadBase unidad) => unidad switch
    {
        UnidadBase.Metro => "metro",
        UnidadBase.Kilogramo => "kilo",
        UnidadBase.Litro => "litro",
        UnidadBase.PiezaAGranel => "pieza a granel",
        _ => "pieza",
    };

    /// <summary>Lo que el POS manda dar de baja en eleventa con existencia distinta de cero.</summary>
    public const string BajaConExistencia = "tiene existencia: eleventa no da de baja un producto con existencia. Primero ajústala a 0 "
        + "(en eleventa, Inventario › Ajustes, o con un conteo del celular) y después desactívalo.";

    private async Task RevisarBajaConExistenciaAsync(Producto producto, FichaProductoDto f, Guid sucursalId, CancellationToken ct)
    {
        var desactivadas = f.Activo
            ? f.Variantes.Where(v => v.Id is not null && !v.Activa && producto.Variantes.Any(x => x.Id == v.Id && x.Activa)).Select(v => v.Id!.Value).ToList()
            : producto.Activo ? producto.Variantes.Where(v => v.Activa).Select(v => v.Id).ToList() : [];
        if (desactivadas.Count == 0)
            return;
        var suya = await IdentidadDeLaInstalacion.SucursalAsync(db, ct) ?? sucursalId;
        var conExistencia = await db.Existencias.AsNoTracking().Where(e => e.SucursalId == suya && desactivadas.Contains(e.VarianteId)).ToListAsync(ct);
        if (conExistencia.FirstOrDefault(e => e.Cantidad != Cantidad.Cero) is { } una)
        {
            var variante = producto.Variantes.First(v => v.Id == una.VarianteId);
            throw new InvalidOperationException($"«{Nombre(producto, variante)}» {BajaConExistencia}");
        }
    }

    /// <summary>
    /// En el piloto con eleventa, si la ficha cambia algo que pone la lectura en un producto de eleventa: el nombre y si se vende
    /// (si es una sola variante de eleventa); de cada variante de eleventa, si está activa, cuál es su presentación base y los
    /// códigos que ya tiene (se pueden agregar otros) y sus precios de eleventa (el de menudeo y las promociones). Lo demás sí:
    /// el departamento, el mínimo y el máximo de inventario y la unidad (2026-11-07: la base de aquí manda en ellos), las escalas
    /// del F11 o de F3, las otras presentaciones, la marca, el tipo y las variantes nuevas.
    /// </summary>
    /// <summary>
    /// Antes de renombrar un producto de eleventa: a sus variantes que todavía no tienen guardado cómo se llaman allá (recién migradas,
    /// antes de su primera lectura) se les guarda el nombre de ahora, que es el que la lectura les dejó. Así la lectura siguiente ve que
    /// aquí se renombró y no lo regresa (terminar el puente, sección 1): nada depende de que ya haya pasado.
    /// </summary>
    private async Task GuardarNombreEnEleventaAsync(Producto producto, FichaProductoDto f, CancellationToken ct)
    {
        var renombradas = producto.Variantes.Where(v => string.IsNullOrWhiteSpace(v.NombreEnEleventa)
            && (f.Nombre.Trim() != producto.Nombre || f.Variantes.FirstOrDefault(x => x.Id == v.Id) is { } fv && fv.Descripcion.Trim() != v.Descripcion)).ToList();
        if (renombradas.Count == 0)
            return;
        var deEleventa = await TrastiendaEnElPiloto.DeEleventaAsync(db, renombradas.Select(v => v.Id), ct);
        foreach (var variante in renombradas.Where(v => deEleventa.Contains(v.Id)))
            variante.NombreEnEleventa = NombresConEleventa.DeAqui(producto.Nombre, variante.Descripcion);
    }

    /// <summary>
    /// Si la ficha le quita a una variante que ya está en eleventa un código de su pieza: regresa su nombre; vacío, a ninguna. Allá el código es
    /// la llave del producto (terminar el puente, sección 7).
    /// </summary>
    private async Task<string?> QuitaElCodigoDeEleventaAsync(Producto producto, FichaProductoDto f, CancellationToken ct)
    {
        var deEleventa = await TrastiendaEnElPiloto.DeEleventaAsync(db, producto.Variantes.Select(v => v.Id), ct);
        foreach (var variante in producto.Variantes.Where(v => deEleventa.Contains(v.Id)))
        {
            if (f.Variantes.FirstOrDefault(x => x.Id == variante.Id) is not { } fv || variante.Presentaciones.FirstOrDefault(x => x.EsBase) is not { } pieza)
                continue;
            var enviada = fv.Presentaciones.FirstOrDefault(x => x.Id == pieza.Id);
            var codigos = (enviada?.Codigos ?? []).Select(c => c.Codigo.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (enviada is not { EsBase: true } || pieza.Codigos.Any(c => !codigos.Contains(c.Codigo)))
                return Nombre(producto, variante);
        }
        return null;
    }

    private async Task<bool> CambiaLoDeEleventaAsync(Producto producto, FichaProductoDto f, CancellationToken ct)
    {
        var deEleventa = await TrastiendaEnElPiloto.DeEleventaAsync(db, producto.Variantes.Select(v => v.Id), ct);
        if (deEleventa.Count == 0)
            return false;
        // El nombre ya no: se cambia aquí y eleventa conserva el suyo (terminar el puente, sección 1).
        if (DeEleventaCompleto(producto.Variantes, deEleventa) && f.Activo != producto.Activo)
            return true;
        var ids = deEleventa.ToList();
        var precios = (await db.Precios.AsNoTracking().Where(x => ids.Contains(x.VarianteId) && x.PresentacionId == null && x.SucursalId == null).ToListAsync(ct))
            .ToLookup(x => x.VarianteId);
        var promociones = await TrastiendaEnElPiloto.PromocionesAsync(db, precios.SelectMany(g => g).Select(x => x.Id), ct);
        foreach (var variante in producto.Variantes.Where(v => deEleventa.Contains(v.Id)))
        {
            // Si no viene, se quería quitar: eso lo rechaza la revisión de siempre (tiene historia).
            if (f.Variantes.FirstOrDefault(x => x.Id == variante.Id) is not { } fv)
                continue;
            if (fv.Activa != variante.Activa)
                return true;
            if (variante.Presentaciones.FirstOrDefault(x => x.EsBase) is { } pieza)
            {
                var enviada = fv.Presentaciones.FirstOrDefault(x => x.Id == pieza.Id);
                var codigos = (enviada?.Codigos ?? []).Select(c => c.Codigo.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
                if (enviada is not { EsBase: true } || pieza.Codigos.Any(c => !codigos.Contains(c.Codigo)))
                    return true;
            }
            foreach (var suyo in precios[variante.Id].Where(x => EsMenudeo(x) || promociones.Contains(x.Id)))
            {
                if (!fv.Precios.Any(x => x.Presentacion is null && x.CantidadMinimaMilesimas == suyo.CantidadMinima.Milesimas && x.PrecioCentavos == suyo.PrecioCentavos))
                    return true;
            }
        }
        return false;
    }

    /// <summary>
    /// El mínimo y el máximo de inventario de la variante, como vienen en la ficha (ya revisados en <see cref="Validar"/>). Sin
    /// ellos (una caja de antes) se quedan como estaban; un servicio no lleva inventario, así que no los tiene. En el piloto
    /// con eleventa también se cambian los de un producto de eleventa (2026-11-07: la base de aquí manda en ellos; la lectura
    /// ya no los pone). Devuelve el cambio, para la bitácora.
    /// </summary>
    private static string? MinimoYMaximo(Producto producto, Variante variante, TipoProducto tipo, MinimoYMaximoDto? enviados, bool nueva)
    {
        if (enviados is null && tipo == TipoProducto.Mercancia)
            return null;
        var (minimo, maximo) = tipo == TipoProducto.Mercancia && enviados is not null
            ? (Leer(enviados.MinimoMilesimas), Leer(enviados.MaximoMilesimas))
            : (null, null);
        if (minimo == variante.InventarioMinimo && maximo == variante.InventarioMaximo)
            return null;
        var antes = TextoMinimoYMaximo(variante.InventarioMinimo, variante.InventarioMaximo);
        (variante.InventarioMinimo, variante.InventarioMaximo) = (minimo, maximo);
        return nueva ? null : $"Mínimo y máximo de «{Nombre(producto, variante)}»: {antes} → {TextoMinimoYMaximo(minimo, maximo)}";

        static Cantidad? Leer(long? milesimas) => milesimas is { } m ? new Cantidad(m) : null;
    }

    /// <summary>«mínimo 5, máximo 20», «mínimo 5, sin máximo» o «sin mínimo ni máximo»: como queda en la bitácora.</summary>
    private static string TextoMinimoYMaximo(Cantidad? minimo, Cantidad? maximo) => (minimo, maximo) switch
    {
        (null, null) => "sin mínimo ni máximo",
        ({ } min, null) => $"mínimo {min}, sin máximo",
        (null, { } max) => $"sin mínimo, máximo {max}",
        ({ } min, { } max) => $"mínimo {min}, máximo {max}",
    };

    private static void Validar(FichaProductoDto f)
    {
        if (string.IsNullOrWhiteSpace(f.Nombre))
            throw new ArgumentException("El producto lleva nombre.");
        if (f.Variantes.Count == 0)
            throw new ArgumentException("El producto lleva al menos una variante.");
        if (f.Variantes.Count > 1 && f.Variantes.Any(v => string.IsNullOrWhiteSpace(v.Descripcion)))
            throw new ArgumentException("Con varias variantes, cada una lleva su descripción (Azul, Rojo…).");
        foreach (var v in f.Variantes)
        {
            var quien = string.IsNullOrWhiteSpace(v.Descripcion) ? f.Nombre.Trim() : $"{f.Nombre.Trim()} {v.Descripcion.Trim()}";
            if (v.Presentaciones.Count(p => p.EsBase) != 1)
                throw new ArgumentException($"«{quien}» lleva una sola presentación base (la pieza, el metro…).");
            if (v.Presentaciones.Single(p => p.EsBase).FactorMilesimas != Una.Milesimas)
                throw new ArgumentException($"La presentación base de «{quien}» contiene una unidad.");
            foreach (var p in v.Presentaciones)
            {
                if (string.IsNullOrWhiteSpace(p.Nombre))
                    throw new ArgumentException($"Cada presentación de «{quien}» lleva nombre.");
                if (p.FactorMilesimas <= 0)
                    throw new ArgumentException($"«{p.Nombre}» de «{quien}» debe contener más de cero unidades.");
                if (v.Unidad == UnidadBase.Pieza && p.FactorMilesimas % Cantidad.Escala != 0)
                    throw new ArgumentException($"«{p.Nombre}» de «{quien}» se cuenta en piezas enteras.");
            }
            if (v.Presentaciones.GroupBy(p => p.Nombre.Trim(), StringComparer.CurrentCultureIgnoreCase).FirstOrDefault(g => g.Count() > 1) is { } repetida)
                throw new ArgumentException($"«{quien}» tiene dos presentaciones «{repetida.Key}».");
            if (v.Precios.Any(p => p.PrecioCentavos <= 0 || p.CantidadMinimaMilesimas <= 0))
                throw new ArgumentException($"Los precios y las cantidades de «{quien}» van mayores a cero.");
            if (v.Precios.Any(p => p.Presentacion is { } n && v.Presentaciones.All(x => !string.Equals(x.Nombre.Trim(), n.Trim(), StringComparison.CurrentCultureIgnoreCase))))
                throw new ArgumentException($"Un precio de «{quien}» es de una presentación que no existe.");
            if (!v.Precios.Any(p => p.Presentacion is null && p.CantidadMinimaMilesimas == Una.Milesimas))
                throw new ArgumentException($"«{quien}» necesita su precio de menudeo (desde una unidad).");
            if (v.Precios.GroupBy(p => (p.Presentacion?.Trim().ToLowerInvariant(), p.CantidadMinimaMilesimas)).Any(g => g.Count() > 1))
                throw new ArgumentException($"«{quien}» tiene dos precios desde la misma cantidad.");
            if (f.Tipo == TipoProducto.Mercancia && v.MinimoYMaximo is { } mm)
                Variante.RevisarMinimoYMaximo(v.Unidad, mm.MinimoMilesimas is { } min ? new Cantidad(min) : null,
                    mm.MaximoMilesimas is { } max ? new Cantidad(max) : null, quien);
        }
        var codigos = f.Variantes.SelectMany(v => v.Presentaciones).SelectMany(p => p.Codigos).Select(c => c.Codigo.Trim()).ToList();
        if (codigos.Any(c => c.Length == 0))
            throw new ArgumentException("Hay un código vacío.");
        if (codigos.GroupBy(c => c, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1) is { } doble)
            throw new ArgumentException($"El código «{doble.Key}» está dos veces.");
    }

    /// <summary>Un código es único en todo el catálogo: si ya lo tiene otro producto, se dice cuál.</summary>
    private async Task RevisarCodigosAsync(FichaProductoDto f, CancellationToken ct)
    {
        var codigos = f.Variantes.SelectMany(v => v.Presentaciones).SelectMany(p => p.Codigos).Select(c => c.Codigo.Trim()).ToList();
        var propias = f.Variantes.SelectMany(v => v.Presentaciones).Where(p => p.Id is not null).Select(p => p.Id!.Value).ToList();
        var ocupado = await db.CodigosBarras.AsNoTracking()
            .Where(c => codigos.Contains(c.Codigo) && !propias.Contains(c.PresentacionId))
            .Select(c => new { c.Codigo, Producto = c.Presentacion!.Variante!.Producto!.Nombre })
            .FirstOrDefaultAsync(ct);
        if (ocupado is not null)
            throw new InvalidOperationException($"El código «{ocupado.Codigo}» ya es de «{ocupado.Producto}».");
    }

    private async Task<Guid?> MarcaAsync(string? nombre, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(nombre))
            return null;
        var normalizado = Texto.Normalizar(nombre);
        if (await db.Marcas.FirstOrDefaultAsync(m => m.NombreNormalizado == normalizado, ct) is { } marca)
            return marca.Id;
        // Una nueva, con mayúscula al inicio (2026-11-26); la que ya existe se usa como está («bic» sigue siendo la misma que «Bic»).
        var nueva = new Marca { Nombre = Texto.ConMayusculaInicial(nombre.Trim()) };
        db.Marcas.Add(nueva);
        return nueva.Id;
    }

    private async Task<bool> TieneHistoriaAsync(Guid varianteId, CancellationToken ct) =>
        await db.MovimientosInventario.AnyAsync(m => m.VarianteId == varianteId, ct)
        || await db.Set<VentaLinea>().AnyAsync(l => l.VarianteId == varianteId, ct);

    private async Task PresentacionesAsync(Variante variante, VarianteFichaDto fv, CancellationToken ct)
    {
        var enviadas = fv.Presentaciones.Where(p => p.Id is not null).Select(p => p.Id!.Value).ToHashSet();
        foreach (var quitada in variante.Presentaciones.Where(p => p.Activa && !enviadas.Contains(p.Id)).ToList())
        {
            if (await db.Set<VentaLinea>().AnyAsync(l => l.PresentacionId == quitada.Id, ct) || await db.Precios.AnyAsync(p => p.PresentacionId == quitada.Id && p.SucursalId != null, ct))
                throw new InvalidOperationException($"La presentación «{quitada.Nombre}» ya se vendió: no se puede quitar.");
            if (await db.ComprasConteo.AnyAsync(c => c.PresentacionId == quitada.Id, ct) || await db.ComprasRenglones.AnyAsync(r => r.PresentacionId == quitada.Id, ct)
                || await db.OrdenesRenglones.AnyAsync(r => r.PresentacionId == quitada.Id, ct))
                throw new InvalidOperationException($"La presentación «{quitada.Nombre}» ya se usó en una compra: no se puede quitar.");
            db.CodigosBarras.RemoveRange(quitada.Codigos);
            db.LigasProveedor.RemoveRange(db.LigasProveedor.Where(l => l.PresentacionId == quitada.Id));
            db.Precios.RemoveRange(db.Precios.Where(p => p.PresentacionId == quitada.Id));
            variante.Presentaciones.Remove(quitada);
            db.Presentaciones.Remove(quitada);
        }
        foreach (var fp in fv.Presentaciones)
        {
            var presentacion = fp.Id is { } pid ? variante.Presentaciones.FirstOrDefault(p => p.Id == pid) : null;
            if (presentacion is null)
            {
                presentacion = new Presentacion { VarianteId = variante.Id, Nombre = "" };
                variante.Presentaciones.Add(presentacion);
                db.Presentaciones.Add(presentacion);
            }
            // Los precios la encuentran por su nombre sin importar mayúsculas (PreciosAsync): «caja» y «Caja» son la misma.
            (presentacion.Nombre, presentacion.Factor, presentacion.EsBase) =
                (Texto.ConMayusculaInicial(fp.Nombre.Trim(), fp.Id is null ? null : presentacion.Nombre), new Cantidad(fp.FactorMilesimas), fp.EsBase);
            var codigos = fp.Codigos.Select(c => c.Codigo.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var quitado in presentacion.Codigos.Where(c => !codigos.Contains(c.Codigo)).ToList())
            {
                presentacion.Codigos.Remove(quitado);
                db.CodigosBarras.Remove(quitado);
            }
            foreach (var fc in fp.Codigos.Where(c => presentacion.Codigos.All(x => !string.Equals(x.Codigo, c.Codigo.Trim(), StringComparison.OrdinalIgnoreCase))))
            {
                var codigo = new CodigoBarras { Codigo = fc.Codigo.Trim(), PresentacionId = presentacion.Id, Origen = Origen(fc.Codigo.Trim(), fc.Origen) };
                presentacion.Codigos.Add(codigo);
                db.CodigosBarras.Add(codigo);
            }
        }
    }

    /// <summary>Los precios base (los de una sucursal no se tocan aquí). Devuelve lo que cambió, para la bitácora.</summary>
    private async Task<List<string>> PreciosAsync(Producto producto, Variante variante, VarianteFichaDto fv, bool nuevo, CancellationToken ct)
    {
        var actuales = await db.Precios.Where(p => p.VarianteId == variante.Id && p.SucursalId == null).ToListAsync(ct);
        var cambios = new List<string>();
        Guid? Presentacion(string? nombre) => nombre is null ? null
            : variante.Presentaciones.First(p => string.Equals(p.Nombre, nombre.Trim(), StringComparison.CurrentCultureIgnoreCase)).Id;
        string Cual(Guid? presentacionId, Cantidad minima)
        {
            var texto = Nombre(producto, variante);
            if (presentacionId is { } pid && variante.Presentaciones.FirstOrDefault(p => p.Id == pid) is { } p)
                texto += $" ({p.Nombre})";
            return minima > Una ? $"{texto} desde {minima}" : texto;
        }

        var deseados = fv.Precios.Select(p => (Presentacion: Presentacion(p.Presentacion), Minima: new Cantidad(p.CantidadMinimaMilesimas), p.PrecioCentavos)).ToList();
        foreach (var actual in actuales)
        {
            var deseado = deseados.FirstOrDefault(d => d.Presentacion == actual.PresentacionId && d.Minima == actual.CantidadMinima);
            if (deseado == default)
            {
                db.Precios.Remove(actual);
                if (!nuevo)
                    cambios.Add($"Precio de «{Cual(actual.PresentacionId, actual.CantidadMinima)}»: {AlertasTelegram.Dinero(actual.PrecioCentavos)} → se quitó");
            }
            else if (deseado.PrecioCentavos != actual.PrecioCentavos)
            {
                if (!nuevo)
                    cambios.Add($"Precio de «{Cual(actual.PresentacionId, actual.CantidadMinima)}»: {AlertasTelegram.Dinero(actual.PrecioCentavos)} → {AlertasTelegram.Dinero(deseado.PrecioCentavos)}");
                actual.PrecioCentavos = deseado.PrecioCentavos;
            }
        }
        foreach (var d in deseados.Where(d => actuales.All(a => a.PresentacionId != d.Presentacion || a.CantidadMinima != d.Minima)))
        {
            db.Precios.Add(new Precio { VarianteId = variante.Id, PresentacionId = d.Presentacion, CantidadMinima = d.Minima, PrecioCentavos = d.PrecioCentavos });
            if (!nuevo && actuales.Count > 0)
                cambios.Add($"Precio de «{Cual(d.Presentacion, d.Minima)}»: nuevo {AlertasTelegram.Dinero(d.PrecioCentavos)}");
        }
        return cambios;
    }

    private static string Nombre(Producto p, Variante v) => string.IsNullOrWhiteSpace(v.Descripcion) ? p.Nombre : $"{p.Nombre} {v.Descripcion}";

    /// <summary>El que llega como interno (el que dio «Código interno») lo es; los demás, según el código (<see cref="CodigoBarras.OrigenDe"/>).</summary>
    private static OrigenCodigo Origen(string codigo, OrigenCodigo indicado) =>
        indicado == OrigenCodigo.Interno ? OrigenCodigo.Interno : CodigoBarras.OrigenDe(codigo);

    // ── Código interno y alta rápida ─────────────────────────────────────────

    /// <summary>
    /// Un código para lo que no trae: EAN-13 que empieza con 2 (el rango de uso interno de las tiendas), con su dígito
    /// verificador. Se imprime como Code 128 o EAN en las etiquetas.
    /// </summary>
    public async Task<string> CodigoInternoAsync(CancellationToken ct = default)
    {
        var codigo = await SiguienteCodigoInternoAsync(ct);
        await db.SaveChangesAsync(ct);
        return codigo;
    }

    /// <summary>El siguiente código interno libre, sin guardar: sirve para dar varios de una vez.</summary>
    internal async Task<string> SiguienteCodigoInternoAsync(CancellationToken ct = default)
    {
        var secuencia = await db.Secuencias.FindAsync([SecuenciaCodigoInterno], ct);
        if (secuencia is null)
        {
            secuencia = new Secuencia { Nombre = SecuenciaCodigoInterno };
            db.Secuencias.Add(secuencia);
        }
        string codigo;
        do
        {
            secuencia.Valor++;
            codigo = Ean13.Completar($"20{secuencia.Valor:D10}");
        }
        while (await db.CodigosBarras.AnyAsync(c => c.Codigo == codigo, ct));
        return codigo;
    }

    /// <summary>
    /// Desde la caja: un código que se escaneó y no existe. Queda con una variante, la pieza y su precio de menudeo, y
    /// "por completar" para que el encargado lo termine en F3.
    /// </summary>
    public async Task<Guid> AltaRapidaAsync(SolicitudAltaRapida s, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(s.Codigo) || string.IsNullOrWhiteSpace(s.Nombre))
            throw new ArgumentException("Escribe el nombre del producto.");
        if (s.PrecioCentavos <= 0)
            throw new ArgumentException("Escribe el precio.");
        var departamento = await db.Departamentos.AsNoTracking().SingleOrDefaultAsync(d => d.Id == s.DepartamentoId, ct)
            ?? throw new ArgumentException("Elige el departamento.");
        if (!departamento.Activo)
            throw new InvalidOperationException($"El departamento «{departamento.Nombre}» está desactivado: elige otro.");
        var codigo = s.Codigo.Trim();
        if (await db.CodigosBarras.AnyAsync(c => c.Codigo == codigo, ct))
            throw new InvalidOperationException($"El código «{codigo}» ya existe.");
        await new ServicioControl(db).RequerirAsync(s.UsuarioId, s.SucursalId, null, AccionControlada.AltaRapida, null,
            $"Alta rápida de «{s.Nombre.Trim()}» ({codigo}) a {AlertasTelegram.Dinero(s.PrecioCentavos)}", ct: ct);

        var producto = new Producto { Nombre = Texto.ConMayusculaInicial(s.Nombre.Trim()), DepartamentoId = s.DepartamentoId, PorCompletar = true };
        var variante = new Variante { ProductoId = producto.Id };
        var pieza = new Presentacion { VarianteId = variante.Id, Nombre = "Pieza", EsBase = true };
        db.Productos.Add(producto);
        db.Variantes.Add(variante);
        db.Presentaciones.Add(pieza);
        db.CodigosBarras.Add(new CodigoBarras { Codigo = codigo, PresentacionId = pieza.Id, Origen = Origen(codigo, OrigenCodigo.Fabrica) });
        db.Precios.Add(new Precio { VarianteId = variante.Id, PrecioCentavos = s.PrecioCentavos });
        await db.SaveChangesAsync(ct);
        return variante.Id;
    }

    /// <summary>
    /// ¿Ve los costos (el del producto, el de lo que se cuenta o se ajusta)? Quien captura las compras («Compras: la nota y
    /// los costos») o quien ve la utilidad («Ver costos, utilidad y margen»), como en el prototipo. Al migrar, con las
    /// reglas como venían de inicio, los mismos que con los roles: el dueño y el encargado (si a un rol se le había dado o
    /// quitado «Compras», ahora sigue a ese permiso).
    /// </summary>
    public async Task<bool> VeCostosAsync(Guid usuarioId, CancellationToken ct = default)
    {
        var control = new ServicioControl(db);
        return await control.PuedeAsync(usuarioId, AccionControlada.CostearCompra, ct) || await control.PuedeAsync(usuarioId, AccionControlada.VerUtilidad, ct);
    }
}
