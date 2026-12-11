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
/// docs/migracion-eleventa.md, «El catálogo, mandado a eleventa»; terminar el puente, docs/propuestas/puente-terminacion.md, sección 5):
/// cada variante que se guarda aquí entra a la bandeja en el mismo guardado (<see cref="BandejaDelCatalogo"/>,
/// <see cref="TipoEnvioEleventa.Producto"/>), y el puente la pone en eleventa con
/// <see cref="EnvioEleventa.PonerProductoAsync(FirebirdSql.Data.FirebirdClient.FbConnection, CajaEnEleventa, ProductoParaEleventa, CancellationToken)"/>.
/// Lo que está en la bandeja se manda siempre, aunque se apague. Los departamentos solo se crean allá dentro de un alta. Aquí está lo que
/// une las dos puntas: cómo se arma con lo que dice el POS al mandarlo, y qué se guarda al entrar (su <c>PRODUCTOS.ID</c>, el departamento
/// emparejado). Todo es de la sucursal de esta instalación (<see cref="IdentidadDeLaInstalacion"/>), que es la de su eleventa. Solo sirve
/// para convivir con eleventa: se quita al dejarlo.
/// </summary>
public static class CatalogoParaEleventa
{
    /// <summary>
    /// Cuándo (en ticks, UTC) mandó el POS en el catálogo por primera vez. Del costo de lo que ya está en eleventa solo cuenta uno capturado a
    /// mano después (el de eleventa lo deja su recepción de mercancía, que con «Costo Promedio» lo recalcula). Se pone al prender «El POS
    /// manda» si no estaba, y ya no se quita: lo que se guardó con el POS mandando llega aunque se apague (terminar el puente, sección 5).
    /// </summary>
    public const string Encendido = "catalogo-encendido";

    /// <summary>
    /// Lo que dice la bandeja de un envío de departamento de antes de terminar el puente que ya no se manda: los departamentos solo se crean
    /// allá dentro de un alta, y desde aquí nunca se renombran ni se borran (sección 5, «Solo en altas»).
    /// </summary>
    public const string DepartamentoYaNoVa = "Los departamentos ya no se cambian desde aquí: solo se crean en eleventa dentro del alta de un producto.";

    /// <summary>
    /// Lo que dice la bandeja (y el aviso) cuando esta PC ya no tiene la opción del catálogo (<c>Eleventa:CatalogoDesdeElPos</c>) o vuelve a
    /// faltar algo para encender: lo del catálogo espera en la bandeja hasta que se arregle.
    /// </summary>
    public const string SinLaOpcion = "Esta PC ya no tiene la opción del catálogo desde el POS (Eleventa:CatalogoDesdeElPos) "
        + "o falta algo para encender: nada del catálogo se le escribe a eleventa hasta que se arregle, y lo que se cambie aquí espera.";

    /// <summary>La clave del aviso de <see cref="SinLaOpcion"/>.</summary>
    public const string ClaveSinLaOpcion = "catalogo-sin-la-opcion";

    /// <summary>
    /// Lo que todavía falta para poder prender «el POS manda en el catálogo»: mientras haya algo, la bandeja no pone nada del catálogo
    /// (aunque alguien prenda el interruptor a mano en la base). Además hace falta la opción de la PC (<c>Eleventa:CatalogoDesdeElPos</c>,
    /// apagada de fábrica). Cada paso que lo resuelve lo quita (central-catalogo-unico.md, «Para poder encender»).
    /// </summary>
    /// <remarks>
    /// Vacía desde R2 (docs/propuestas/recibir-mercancia-con-eleventa.md): con «Recibir mercancía en el POS» la mercancía ya se recibe aquí, así que
    /// la advertencia de no recibir en eleventa ya no deja la tienda sin dónde recibir. Lo que pedía la segunda revisión del #278 para quitarlo
    /// (los especiales de eleventa protegidos, la configuración que no cuenta como rechazo y el departamento desactivado que se empareja sin
    /// borrarse) entró con #302.
    /// </remarks>
    public static IReadOnlyList<string> FaltaParaEncender { get; } = [];

    private const string Origen = SincronizacionEleventa.Origen;
    private static readonly Cantidad Una = Cantidad.Unidades(1);

    /// <summary>
    /// Los departamentos especiales de eleventa («- Sin Departamento -» y «Productos Comunes»): de ellos dependen las bajas, las altas sin
    /// departamento y las ventas con artículo común. Desde aquí no se renombran ni se borran, aunque estén emparejados.
    /// </summary>
    public static bool EsEspecial(string nombre) => ReglasEleventa.EsSinDepartamento(nombre) || ReglasEleventa.EsDeComunes(nombre);

    /// <summary>Si en la sucursal de esta instalación el POS manda en el catálogo: entonces el catálogo baja a eleventa.</summary>
    public static Task<bool> ElPosMandaAsync(PosDbContext db, CancellationToken ct = default) => TrastiendaEnElPiloto.ElPosMandaAquiAsync(db, ct);

    /// <summary>
    /// Las variantes a las que la lectura no les pisa nada del catálogo, en los dos modos (terminar el puente, secciones 5 y 7, G2 c): las que
    /// tienen un envío del catálogo pendiente (lo que el POS ya guardó y todavía no llega allá) o cuyo último envío del catálogo quedó por
    /// revisar, hasta que se resuelva. Lo revisa en la base: vale también para la herramienta <c>sincronizar-eleventa</c>.
    /// </summary>
    public static async Task<HashSet<Guid>> SinPisarAsync(PosDbContext db, CancellationToken ct = default)
    {
        var sinPisar = (await db.EnviosAEleventa.AsNoTracking()
            .Where(e => e.Tipo == TipoEnvioEleventa.Producto && e.Estado == EstadoEnvioEleventa.Pendiente && e.VarianteId != null)
            .Select(e => e.VarianteId!.Value).ToListAsync(ct)).ToHashSet();
        sinPisar.UnionWith(await PorRevisarAsync(db, ct));
        return sinPisar;
    }

    /// <summary>
    /// Las variantes cuyo último envío del catálogo quedó por revisar: la lectura no las vuelve a poner en la bandeja ni avisa por ellas (si
    /// aquí cambian, entran como cualquier cambio). Sin esto, cada lectura crearía otro «por revisar» igual.
    /// </summary>
    public static async Task<HashSet<Guid>> PorRevisarAsync(PosDbContext db, CancellationToken ct = default)
    {
        var ultimos = await db.EnviosAEleventa.AsNoTracking().Where(e => e.Tipo == TipoEnvioEleventa.Producto && e.VarianteId != null)
            .GroupBy(e => e.VarianteId!.Value).Select(g => new { Variante = g.Key, Ultimo = g.Max(e => e.CreadoUtc) }).ToListAsync(ct);
        var porRevisar = await db.EnviosAEleventa.AsNoTracking()
            .Where(e => e.Tipo == TipoEnvioEleventa.Producto && e.VarianteId != null && e.Estado == EstadoEnvioEleventa.PorRevisar)
            .Select(e => new { Variante = e.VarianteId!.Value, e.CreadoUtc }).ToListAsync(ct);
        var ultimoDe = ultimos.ToDictionary(u => u.Variante, u => u.Ultimo);
        return porRevisar.Where(p => ultimoDe.GetValueOrDefault(p.Variante) == p.CreadoUtc).Select(p => p.Variante).ToHashSet();
    }

    /// <summary>
    /// El ensayo en seco de prender «el POS manda»: con lo que eleventa tiene ahora (<paramref name="e"/>, leído en vivo) y lo que dice el
    /// POS, qué cambiaría la primera vez, sin escribir nada. Cuenta altas, cambios (nombre, precio, departamento), bajas, lo que quedaría por
    /// revisar (código distinto, kilo, sin precio) y los departamentos que se crearían; con unos ejemplos para verlos.
    /// </summary>
    public static async Task<EnsayoDelCatalogo> EnsayoAsync(PosDbContext db, DatosEleventa e, int ejemplos = 40, CancellationToken ct = default)
    {
        var productos = await db.Productos.AsNoTracking().Where(p => p.Tipo == TipoProducto.Mercancia).ToDictionaryAsync(p => p.Id, ct);
        var variantes = await db.Variantes.AsNoTracking().Where(v => v.JuntadaEnId == null && productos.Keys.Contains(v.ProductoId)).ToListAsync(ct);
        // Como el puente (ArmarAsync): los de fábrica primero, que es el que lleva un alta.
        var codigos = (await db.CodigosBarras.AsNoTracking().Where(c => c.Presentacion!.EsBase).Select(c => new { c.Presentacion!.VarianteId, c.Codigo, c.Origen })
                .ToListAsync(ct))
            .OrderBy(c => c.Origen != OrigenCodigo.Fabrica).ThenBy(c => c.Codigo, StringComparer.Ordinal).ToLookup(c => c.VarianteId, c => c.Codigo);
        var menudeos = (await db.Precios.AsNoTracking().Where(p => p.SucursalId == null && p.PresentacionId == null).ToListAsync(ct))
            .Where(p => p.CantidadMinima == Una).GroupBy(p => p.VarianteId).ToDictionary(g => g.Key, g => g.First().PrecioCentavos);
        var mapeos = await db.MapeosImportacion.AsNoTracking().Where(m => m.Origen == Origen && (m.Entidad == nameof(Variante) || m.Entidad == nameof(Departamento)))
            .ToListAsync(ct);
        var deEleventa = mapeos.Where(m => m.Entidad == nameof(Variante)).GroupBy(m => m.IdNuevo).ToDictionary(g => g.Key, g => Primero(g.Select(m => m.IdOrigen)));
        var departamentos = await db.Departamentos.AsNoTracking().ToDictionaryAsync(d => d.Id, ct);
        var filas = e.Productos.GroupBy(f => f.Id).ToDictionary(g => g.Key, g => g.First());
        var activosAlla = e.Departamentos.Where(d => d.Activo).ToList();
        // El emparejado que usa el puente: de los de allá, el activo de número más bajo (EmparejadoActivo).
        var deptoDe = mapeos.Where(m => m.Entidad == nameof(Departamento)).GroupBy(m => m.IdNuevo)
            .ToDictionary(g => g.Key, g => EmparejadoActivo(Todos(g.Select(m => m.IdOrigen)), id => activosAlla.Any(a => a.Id == id)));
        var sinAlla = activosAlla.Any(a => ReglasEleventa.EsSinDepartamento(a.Nombre));
        var r = new EnsayoDelCatalogo();
        var nuevos = new HashSet<Guid>();
        void Ejemplo(string texto)
        {
            if (r.Ejemplos.Count < ejemplos)
                r.Ejemplos.Add(texto);
        }
        // Como el puente (EnvioEleventa.DepartamentoAsync): el emparejado si sigue activo allá, el «- Sin Departamento -» para el de aquí sin
        // departamento, o el activo que se llame igual.
        int? DeptoAlla(Guid id)
        {
            if (deptoDe.GetValueOrDefault(id) is { } suyo)
                return suyo;
            if (!departamentos.TryGetValue(id, out var d))
                return null;
            if (ReglasEleventa.EsSinDepartamento(d.Nombre))
                return activosAlla.Where(a => ReglasEleventa.EsSinDepartamento(a.Nombre)).OrderBy(a => a.Id).FirstOrDefault()?.Id;
            return activosAlla.FirstOrDefault(a => Departamento.MismoNombre(a.Nombre, d.Nombre)) is { } igual ? igual.Id : null;
        }
        // Los departamentos de allá no se renombran ni se borran desde aquí (terminar el puente, sección 5, «Solo en altas»): solo se crean
        // dentro de un alta.
        foreach (var v in variantes.OrderBy(v => productos[v.ProductoId].Nombre, StringComparer.CurrentCulture))
        {
            var producto = productos[v.ProductoId];
            var nombre = string.IsNullOrWhiteSpace(v.Descripcion) ? producto.Nombre.Trim() : $"{producto.Nombre.Trim()} {v.Descripcion.Trim()}";
            var activo = producto.Activo && v.Activa;
            var fila = deEleventa.GetValueOrDefault(v.Id) is { } id ? filas.GetValueOrDefault(id) : null;
            if (!activo)
            {
                if (fila is { Eliminado: false })
                {
                    r.Bajas++;
                    Ejemplo($"Baja: {nombre}");
                }
                continue;
            }
            if (v.UnidadBase == UnidadBase.Kilogramo || !menudeos.ContainsKey(v.Id))
            {
                r.PorRevisar++;
                Ejemplo($"Por revisar: {nombre} ({(v.UnidadBase == UnidadBase.Kilogramo ? "por kilo" : "sin precio por pieza")})");
                continue;
            }
            var depto = DeptoAlla(producto.DepartamentoId);
            // Como el puente: lo de aquí sin departamento necesita el «- Sin Departamento -» activo de allá, y sin él no se escribe.
            if (depto is null && !sinAlla && departamentos.TryGetValue(producto.DepartamentoId, out var suyoAqui) && ReglasEleventa.EsSinDepartamento(suyoAqui.Nombre))
            {
                r.PorRevisar++;
                Ejemplo($"Por revisar: {nombre} (sin «- Sin Departamento -» activo en eleventa)");
                continue;
            }
            if (depto is null && departamentos.TryGetValue(producto.DepartamentoId, out var dep) && nuevos.Add(dep.Id))
            {
                if (ReglasEleventa.EsSinDepartamento(dep.Nombre))
                    Ejemplo("Sin «- Sin Departamento -» activo en eleventa: lo que no tiene departamento no se escribe");
                else if (Departamento.NombreLimpio(dep.Nombre).Length > EnvioEleventa.LargoDelDepartamento)
                {
                    r.PorRevisar++;
                    Ejemplo($"Departamento que no cabe en {EnvioEleventa.LargoDelDepartamento} letras (no se crea): {dep.Nombre}");
                }
                else
                {
                    r.DepartamentosNuevos++;
                    Ejemplo($"Departamento nuevo: {dep.Nombre}");
                }
            }
            if (fila is null || fila.Eliminado)
            {
                if (v.UnidadBase is UnidadBase.Litro or UnidadBase.PiezaAGranel)
                {
                    r.PorRevisar++;
                    Ejemplo($"Por revisar: {nombre} (alta a granel por {(v.UnidadBase == UnidadBase.Litro ? "litro" : "pieza")}, sin observar en eleventa)");
                    continue;
                }
                // Como el puente: sin código, o con uno que eleventa no vende, no se da de alta; y uno que se queda sin departamento allá
                // (no cabe, o no hay) va al «- Sin Departamento -».
                var codigo = codigos[v.Id].FirstOrDefault();
                if (codigo is null || codigo.Length > EnvioEleventa.LargoDelCodigo || depto is null && !sinAlla)
                {
                    r.PorRevisar++;
                    Ejemplo($"Por revisar: {nombre} ({(codigo is null ? "sin código" : codigo.Length > EnvioEleventa.LargoDelCodigo
                        ? $"el código {codigo} es de más de {EnvioEleventa.LargoDelCodigo} letras" : "sin «- Sin Departamento -» activo en eleventa")})");
                    continue;
                }
                r.Altas++;
                Ejemplo($"Alta: {nombre} ({codigo})");
                continue;
            }
            if (!codigos[v.Id].Contains(fila.Codigo.Trim(), StringComparer.Ordinal))
            {
                r.PorRevisar++;
                Ejemplo($"Por revisar: {nombre} (en eleventa tiene el código {fila.Codigo.Trim()})");
                continue;
            }
            // El nombre no cuenta: el puente ya no lo escribe en lo que está allá (terminar el puente, sección 1).
            var que = new List<string>();
            if (ReglasEleventa.Centavos(fila.Precio) != menudeos[v.Id])
                que.Add($"precio {ReglasEleventa.Centavos(fila.Precio) / 100m:$#,##0.00} → {menudeos[v.Id] / 100m:$#,##0.00}");
            // El departamento tampoco: a lo que ya está allá no se le cambia (sección 5, «Solo en altas»).
            if (que.Count == 0)
                continue;
            r.Cambios++;
            Ejemplo($"Cambio: {nombre}: {string.Join(", ", que)}");
        }
        return r;
    }

    /// <summary>Pone en la bandeja esas variantes (solo las de mercancía que no esperan ya); no guarda. Regresa cuántas entraron.</summary>
    public static Task<int> PonerAsync(PosDbContext db, IReadOnlyCollection<Guid> variantes, DateTime ahoraUtc, CancellationToken ct) =>
        BandejaDelCatalogo.PonerAsync(db, variantes, ahoraUtc, ct);

    /// <summary>
    /// Lo del catálogo que todavía va en camino a eleventa: lo que espera en la bandeja. Apagar «El POS manda» ya no lo descarta: llega igual
    /// (terminar el puente, sección 5, G2 a). De eso, los productos que eleventa todavía no tiene: van como alta.
    /// </summary>
    public static async Task<CatalogoSinMandar> PendientesAsync(PosDbContext db, CancellationToken ct = default)
    {
        var variantes = (await db.EnviosAEleventa.AsNoTracking()
            .Where(e => e.Tipo == TipoEnvioEleventa.Producto && e.Estado == EstadoEnvioEleventa.Pendiente && e.VarianteId != null)
            .Select(e => e.VarianteId!.Value).ToListAsync(ct)).ToHashSet();
        var conEleventa = (await db.MapeosImportacion.AsNoTracking().Where(m => m.Origen == Origen && m.Entidad == nameof(Variante))
            .Select(m => m.IdNuevo).Distinct().ToListAsync(ct)).ToHashSet();
        var nuevos = variantes.Count(v => !conEleventa.Contains(v));
        return new CatalogoSinMandar(variantes.Count - nuevos, nuevos);
    }

    /// <summary>El <c>PRODUCTOS.ID</c> de eleventa de una variante (si la depuración juntó dos, el primero que se dio de alta allá).</summary>
    public static async Task<int?> ProductoDeEleventaAsync(PosDbContext db, Guid varianteId, CancellationToken ct = default) =>
        Primero(await db.MapeosImportacion.AsNoTracking().Where(m => m.Origen == Origen && m.Entidad == nameof(Variante) && m.IdNuevo == varianteId)
            .Select(m => m.IdOrigen).ToListAsync(ct));

    /// <summary>El <c>DEPARTAMENTOS.ID</c> de eleventa con que se emparejó un departamento de aquí.</summary>
    public static async Task<int?> DepartamentoDeEleventaAsync(PosDbContext db, Guid departamentoId, CancellationToken ct = default) =>
        Primero(await db.MapeosImportacion.AsNoTracking().Where(m => m.Origen == Origen && m.Entidad == nameof(Departamento) && m.IdNuevo == departamentoId)
            .Select(m => m.IdOrigen).ToListAsync(ct));

    /// <summary>Los números de allá, de menor a mayor.</summary>
    private static List<int> Todos(IEnumerable<string> ids) =>
        ids.Select(i => int.TryParse(i, CultureInfo.InvariantCulture, out var n) ? n : (int?)null).OfType<int>().Order().ToList();

    /// <summary>
    /// De los departamentos de allá emparejados con uno de aquí, el que usan el puente y la lectura: el activo de número más bajo. Si el más
    /// bajo se borró allá, el siguiente activo; sin ninguno activo, vacío (el puente lo busca por nombre o lo crea).
    /// </summary>
    public static int? EmparejadoActivo(IEnumerable<int> emparejados, Func<int, bool> activoAlla) =>
        emparejados.Order().Cast<int?>().FirstOrDefault(id => activoAlla(id!.Value));

    private static int? Primero(IEnumerable<string> ids) =>
        ids.Select(i => int.TryParse(i, CultureInfo.InvariantCulture, out var n) ? n : (int?)null).OfType<int>().Order().Cast<int?>().FirstOrDefault();

    /// <summary>
    /// El producto como debe quedar en eleventa, con lo que dice el POS ahora: el nombre (con la variante, si la tiene), los códigos de
    /// la pieza (los de fábrica primero), el departamento, la unidad, el menudeo general, el mayoreo del F11 (la escala que se
    /// emparejó con el de eleventa; sin ella, vacío: no se toca) y el último costo. Si ya no se vende (el producto o la variante
    /// desactivados), la baja; si además allá no está, nada. Lo juntado en la depuración no se toca en eleventa: juntar mueve existencias,
    /// y eso sigue siendo de eleventa. Un alta que ya se intentó va con el nombre, el código y la hora que se fijaron en su primer intento
    /// (<see cref="FijarElAltaAsync"/>).
    /// </summary>
    public static async Task<ProductoArmado> ArmarAsync(PosDbContext db, Guid varianteId, DateTime ahoraUtc, CancellationToken ct = default)
    {
        var v = await db.Variantes.AsNoTracking().Include(x => x.Producto).Include(x => x.Presentaciones).ThenInclude(p => p.Codigos)
            .AsSplitQuery().SingleOrDefaultAsync(x => x.Id == varianteId, ct);
        if (v?.Producto is not { } producto)
            return new(null, "El producto ya no existe aquí.", Descartada: true);
        if (producto.Tipo != TipoProducto.Mercancia)
            return new(null, "No es mercancía: no va a eleventa.", Descartada: true);
        if (v.JuntadaEnId is not null)
            return new(null, "Se juntó con otro en la depuración: en eleventa no se toca.", Descartada: true);
        var enEleventa = await ProductoDeEleventaAsync(db, varianteId, ct);
        // El nombre solo se escribe en un alta (terminar el puente, sección 1): el que ya tuvo allá si se sabe (uno que se eliminó allá y se
        // vuelve a dar de alta), o el de aquí. A uno que ya está no se le escribe.
        var nombre = string.IsNullOrWhiteSpace(v.NombreEnEleventa) ? NombresConEleventa.DeAqui(producto.Nombre, v.Descripcion) : v.NombreEnEleventa.Trim();
        var depto = await DepartamentoAsync(db, producto.DepartamentoId, ct);
        var codigos = v.Presentaciones.Where(p => p.EsBase).SelectMany(p => p.Codigos)
            .OrderBy(c => c.Origen != OrigenCodigo.Fabrica).ThenBy(c => c.Codigo, StringComparer.Ordinal).Select(c => c.Codigo).ToList();
        var cuando = HoraMexico.ALocal(ahoraUtc);
        // Un alta que ya se intentó va con lo que se fijó en su primer intento: su código primero (aunque después se le haya agregado otro
        // de fábrica, o se le haya quitado), su nombre en eleventa y la hora de su recibo «Alta inicial» (terminar el puente, sección 3.1, G4).
        if (enEleventa is null && v.HoraDelAltaUtc is { } intento)
        {
            if (v.CodigoDelAlta is { Length: > 0 } fijo)
                codigos = [fijo, .. codigos.Where(c => !string.Equals(c, fijo, StringComparison.Ordinal))];
            cuando = HoraMexico.ALocal(intento);
        }
        var (aGranel, medida) = v.UnidadBase switch
        {
            UnidadBase.Metro => (true, 3),
            UnidadBase.Litro => (true, 5),
            UnidadBase.PiezaAGranel => (true, 1),
            UnidadBase.Kilogramo => (true, 4),
            _ => (false, 1),
        };

        // La baja primero: la de eleventa no depende de la unidad (también lo que se vende por kilo se elimina).
        if (!producto.Activo || !v.Activa)
            return enEleventa is { } aBorrar
                ? new(new ProductoParaEleventa(aBorrar, codigos, nombre, depto, aGranel, medida, 0, null, null, null, true, DarDeBaja: true, cuando), null)
                : new(null, "Ya no se vende y eleventa no lo tiene.", Descartada: true);
        // El kilo (MEDIDA_ID 4) está desactivado en eleventa y no se ha observado un alta con él: no se manda.
        if (v.UnidadBase == UnidadBase.Kilogramo)
            return new(null, $"«{nombre}» se vende por kilo, que en eleventa está desactivado: no se le manda. Revisa su unidad (la depuración).");

        var precios = await db.Precios.AsNoTracking().Where(p => p.VarianteId == varianteId && p.SucursalId == null && p.PresentacionId == null).ToListAsync(ct);
        if (precios.FirstOrDefault(p => p.CantidadMinima == Una) is not { } menudeo)
            return new(null, $"«{nombre}» no tiene precio por pieza: ponle uno en F3 y se manda solo.");
        var mayoreo = await MayoreoAsync(db, varianteId, precios, ct);
        // El costo: el último de aquí, siempre (el puente solo lo escribe en un alta: también si lo emparejado se eliminó allá y se vuelve a
        // dar de alta). De lo que ya está allá, solo uno capturado a mano después de lo último que se le mandó y de encender: el de eleventa lo
        // deja su recepción de mercancía (con «Costo Promedio», el promedio) y no se pisa.
        var costo = await UltimosCostos.DeAsync(db, varianteId, ct);
        var aMano = enEleventa is null ? null : await CostoAManoAsync(db, varianteId, ct);
        return new(new ProductoParaEleventa(enEleventa, codigos, nombre, depto, aGranel, medida, menudeo.PrecioCentavos / 100m, mayoreo / 100m,
            costo is { } c ? c / 100m : null, aMano is { } m ? m / 100m : null, UsaInventario: true, DarDeBaja: false, cuando), null);
    }

    /// <summary>
    /// El primer intento de un alta (<paramref name="alta"/>, armada con <paramref name="ahoraUtc"/>): fija su nombre en eleventa (si no lo
    /// tenía), su código y su hora, y lo guarda. Lo llama el puente antes de abrir la transacción de Firebird (terminar el puente, sección
    /// 3.1, G4 y N1): así un alta que se reintenta se reconoce a sí misma, aunque entre un intento y otro se le agregue un código de
    /// fábrica, y la hora es la de su recibo «Alta inicial». Si ya se había intentado, no cambia nada. No sube la versión del catálogo.
    /// </summary>
    public static async Task FijarElAltaAsync(PosDbContext db, Guid varianteId, ProductoParaEleventa alta, DateTime ahoraUtc, CancellationToken ct = default)
    {
        if (alta.ProductoId is not null || alta.DarDeBaja || await db.Variantes.FirstOrDefaultAsync(v => v.Id == varianteId, ct) is not { HoraDelAltaUtc: null } v)
            return;
        if (string.IsNullOrWhiteSpace(v.NombreEnEleventa))
            v.NombreEnEleventa = alta.Nombre;
        // Al segundo, como el recibo de eleventa.
        (v.CodigoDelAlta, v.HoraDelAltaUtc) = (alta.Codigos.FirstOrDefault(), ahoraUtc.AddTicks(-(ahoraUtc.Ticks % TimeSpan.TicksPerSecond)));
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// El último costo capturado a mano de la variante (F3) después de lo último que se le mandó a eleventa y de encender; vacío si no hay,
    /// y sin la marca de encender (todavía no se enciende, o se apagó): nada del historial cuenta.
    /// </summary>
    private static async Task<long?> CostoAManoAsync(PosDbContext db, Guid varianteId, CancellationToken ct)
    {
        var encendido = await db.Secuencias.AsNoTracking().Where(s => s.Nombre == Encendido).Select(s => s.Valor).FirstOrDefaultAsync(ct);
        if (encendido == 0)
            return null;
        var ultimoEnvio = await db.EnviosAEleventa.AsNoTracking()
            .Where(e => e.Tipo == TipoEnvioEleventa.Producto && e.VarianteId == varianteId && e.Estado == EstadoEnvioEleventa.Enviada)
            .MaxAsync(e => e.EnviadaUtc, ct);
        var desde = new DateTime(Math.Max(encendido, ultimoEnvio?.Ticks ?? 0), DateTimeKind.Utc);
        return await db.CostosCapturados.AsNoTracking().Where(c => c.VarianteId == varianteId && c.FechaUtc > desde)
            .OrderByDescending(c => c.FechaUtc).Select(c => (long?)c.CostoUnitarioCentavos).FirstOrDefaultAsync(ct);
    }

    /// <summary>Un departamento de aquí como lo necesita el alta de un producto: su emparejado allá y su nombre.</summary>
    public static async Task<DepartamentoParaEleventa> DepartamentoAsync(PosDbContext db, Guid departamentoId, CancellationToken ct = default)
    {
        var nombre = await db.Departamentos.AsNoTracking().Where(x => x.Id == departamentoId).Select(x => x.Nombre).FirstOrDefaultAsync(ct);
        var emparejados = Todos(await db.MapeosImportacion.AsNoTracking().Where(m => m.Origen == Origen && m.Entidad == nameof(Departamento)
            && m.IdNuevo == departamentoId).Select(m => m.IdOrigen).ToListAsync(ct));
        return new DepartamentoParaEleventa(emparejados.Count > 0 ? emparejados[0] : null, nombre ?? "", emparejados);
    }

    /// <summary>
    /// El precio de la escala que hace de mayoreo (F11) en eleventa: la última que se emparejó con él desde que lo tiene (como la
    /// lectura, «Mayoreo por revisar»). Sin ella, vacío: no se sabe, y el de eleventa no se toca.
    /// </summary>
    private static async Task<long?> MayoreoAsync(PosDbContext db, Guid varianteId, IReadOnlyList<Precio> precios, CancellationToken ct)
    {
        var suyos = (await db.MayoreoPorRevisar.AsNoTracking().Where(m => m.VarianteId == varianteId).ToListAsync(ct)).OrderBy(m => m.Id).ToList();
        var desde = suyos.Skip(suyos.FindLastIndex(m => m.PrecioMayoreoCentavos == 0 || m.Motivo == SincronizacionEleventa.MotivoSinMayoreo) + 1)
            .LastOrDefault(m => m.Escala is not null)?.Escala;
        return desde is { } d && precios.FirstOrDefault(p => p.CantidadMinima == d && p.CantidadMinima != Una) is { } escala ? escala.PrecioCentavos : null;
    }

    /// <summary>
    /// Lo que se guarda aquí cuando el producto entró: su <c>PRODUCTOS.ID</c> si se dio de alta (desde ahí sus ventas y sus conteos ya no
    /// van como artículo común), cómo se llama allá (<see cref="Variante.NombreEnEleventa"/>) y, en un alta, el departamento emparejado. Sus
    /// demás productos no van a la bandeja: a lo que ya está allá no se le cambia el departamento (terminar el puente, sección 5, «Solo en
    /// altas»). Un número de allá que ya está emparejado con otra cosa de aquí no se empareja dos veces: queda por revisar. Regresa lo que hay
    /// que revisar, si algo.
    /// </summary>
    public static async Task<string?> AlEntrarAsync(PosDbContext db, EnvioAEleventa envio, ProductoEnEleventa r, DateTime ahoraUtc, CancellationToken ct = default)
    {
        var varianteId = envio.VarianteId!.Value;
        envio.IdEleventa = r.ProductoId;
        string? porRevisar = null;
        if (r.Alta)
        {
            var idOrigen = r.ProductoId.ToString(CultureInfo.InvariantCulture);
            var deOtro = await db.MapeosImportacion.FirstOrDefaultAsync(m => m.Origen == Origen && m.Entidad == nameof(Variante) && m.IdOrigen == idOrigen, ct);
            if (deOtro is not null && deOtro.IdNuevo != varianteId)
                porRevisar = $"El producto {r.ProductoId} de eleventa ya está emparejado con otro producto de aquí: no se emparejó dos veces. Revisa cuál es.";
            else
            {
                // Lo que tenía antes (un producto que se eliminó allá) ya no es suyo: las ventas usarían el más viejo.
                db.MapeosImportacion.RemoveRange(await db.MapeosImportacion
                    .Where(m => m.Origen == Origen && m.Entidad == nameof(Variante) && m.IdNuevo == varianteId && m.IdOrigen != idOrigen).ToListAsync(ct));
                if (deOtro is null)
                    db.MapeosImportacion.Add(new MapeoImportacion { Origen = Origen, Entidad = nameof(Variante), IdOrigen = idOrigen, IdNuevo = varianteId });
            }
        }
        // Cómo se llama allá: el nombre del alta, o en un cambio el que ya tenía (el puente no lo cambia), solo si aquí todavía no estaba
        // guardado. Uno ya guardado solo lo mueve la lectura (terminar el puente, sección 7, 2026-12-11): si el envío lo moviera al entrar, la
        // lectura siguiente tomaría la variante como renombrada aquí. No va en la copia de las cajas: no sube la versión.
        if (porRevisar is null && r.Nombre?.Trim() is { Length: > 0 } nombreAlla
            && await db.Variantes.FirstOrDefaultAsync(v => v.Id == varianteId, ct) is { } variante && variante.NombreEnEleventa != nombreAlla
            && (r.Alta || string.IsNullOrWhiteSpace(variante.NombreEnEleventa)))
            variante.NombreEnEleventa = nombreAlla;
        var departamentoId = await db.Variantes.AsNoTracking().Where(v => v.Id == varianteId).Select(v => v.Producto!.DepartamentoId).FirstOrDefaultAsync(ct);
        if (r.Departamento is { } depto && departamentoId != Guid.Empty
            && await DepartamentoDeEleventaAsync(db, departamentoId, ct) != depto)
        {
            // Uno de aquí con uno de allá: el índice no deja dos de aquí con el mismo de allá, y el de antes (borrado allá) se reemplaza.
            var idOrigen = depto.ToString(CultureInfo.InvariantCulture);
            if (!await db.MapeosImportacion.AnyAsync(m => m.Origen == Origen && m.Entidad == nameof(Departamento) && m.IdOrigen == idOrigen, ct))
            {
                db.MapeosImportacion.RemoveRange(await db.MapeosImportacion
                    .Where(m => m.Origen == Origen && m.Entidad == nameof(Departamento) && m.IdNuevo == departamentoId).ToListAsync(ct));
                db.MapeosImportacion.Add(new MapeoImportacion { Origen = Origen, Entidad = nameof(Departamento), IdOrigen = idOrigen, IdNuevo = departamentoId });
            }
        }
        // Allá no se pudo poner su departamento: un aviso por departamento (no uno por producto), que se quita cuando ya está.
        if (await IdentidadDeLaInstalacion.SucursalAsync(db, ct) is { } sucursal)
        {
            var avisos = new RegistroAvisos(db);
            var clave = $"{ClaveDelDepartamento}{departamentoId}";
            if (r.FaltaElDepartamento is { } porque)
                await avisos.PonerAsync(new AvisoNuevo(sucursal, ModulosDeAvisos.Eleventa.Clave, clave, NivelAviso.Atencion,
                    "Un departamento no se pudo poner en eleventa",
                    $"{porque} Mientras, sus productos se quedan en eleventa en el departamento que tenían (los nuevos, sin departamento)."), ct);
            else if (r.Departamento is not null && await DepartamentoBienAllaAsync(db, departamentoId, ct))
                await avisos.QuitarAsync(sucursal, ModulosDeAvisos.Eleventa.Clave, clave, ct: ct);
        }
        return porRevisar;
    }

    /// <summary>
    /// Si el departamento ya quedó allá como aquí: su nombre cabe en eleventa. Que un producto suyo entre en el emparejado no basta: ese
    /// puede ser uno que allá se quedó en otro departamento.
    /// </summary>
    private static async Task<bool> DepartamentoBienAllaAsync(PosDbContext db, Guid departamentoId, CancellationToken ct)
    {
        var nombre = await db.Departamentos.AsNoTracking().Where(d => d.Id == departamentoId).Select(d => d.Nombre).FirstOrDefaultAsync(ct);
        return nombre is not null && (EsEspecial(nombre) || Departamento.NombreLimpio(nombre).Length <= EnvioEleventa.LargoDelDepartamento);
    }

    /// <summary>La clave de los avisos de un departamento que no se pudo poner en eleventa: le sigue el ID del departamento de aquí.</summary>
    public const string ClaveDelDepartamento = "catalogo-departamento:";

    /// <summary>Cómo se lee en la bandeja y en el registro: «Producto «Lápiz HB»», «Departamento «Escolar»».</summary>
    public static async Task<string> QueEsAsync(PosDbContext db, EnvioAEleventa envio, CancellationToken ct = default)
    {
        if (envio.Tipo == TipoEnvioEleventa.Departamento)
            return $"Departamento «{await db.Departamentos.AsNoTracking().Where(d => d.Id == envio.DepartamentoId).Select(d => d.Nombre).FirstOrDefaultAsync(ct)}»";
        var v = await db.Variantes.AsNoTracking().Where(x => x.Id == envio.VarianteId)
            .Select(x => new { x.Descripcion, x.Producto!.Nombre, x.NombreEnEleventa }).FirstOrDefaultAsync(ct);
        return v is null
            ? "Producto del catálogo"
            : $"Producto «{NombresConEleventa.ConElDeEleventa(NombresConEleventa.DeAqui(v.Nombre, v.Descripcion), v.NombreEnEleventa)}»";
    }
}

/// <summary>Lo del catálogo que se pierde al apagar «el POS manda» (<see cref="CatalogoParaEleventa.PendientesAsync"/>).</summary>
/// <param name="Cambios">Cambios (de productos que eleventa ya tiene y de departamentos) que no llegaron a eleventa.</param>
/// <param name="Nuevos">Productos dados de alta aquí que eleventa no tiene: se quedan solo en el POS.</param>
public sealed record CatalogoSinMandar(int Cambios, int Nuevos)
{
    public int Total => Cambios + Nuevos;
}

/// <summary>Lo que cambiaría en eleventa al prender «el POS manda» (<see cref="CatalogoParaEleventa.EnsayoAsync"/>).</summary>
public sealed class EnsayoDelCatalogo
{
    public int Altas { get; set; }
    public int Cambios { get; set; }
    public int Bajas { get; set; }
    public int PorRevisar { get; set; }

    /// <summary>Los que se crearían allá (sin los de más de 20 letras, que no se crean: van en <see cref="PorRevisar"/>).</summary>
    public int DepartamentosNuevos { get; set; }

    /// <summary>Los emparejados que la primera pasada renombra allá.</summary>
    public int DepartamentosRenombrados { get; set; }

    /// <summary>Los emparejados que se borrarían allá (con sus productos al «- Sin Departamento -»).</summary>
    public int DepartamentosBorrados { get; set; }

    public List<string> Ejemplos { get; } = [];
}
