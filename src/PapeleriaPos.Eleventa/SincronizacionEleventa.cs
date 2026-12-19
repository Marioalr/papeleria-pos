using System.Globalization;
using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Datos;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Importacion;
using PapeleriaPos.Nucleo.Inventario;
using PapeleriaPos.Nucleo.Ventas;

namespace PapeleriaPos.Eleventa;

/// <summary>Lo que cambió en una lectura de eleventa, y lo que no se pudo tomar (para revisarlo).</summary>
public sealed class ResultadoSincronizacion
{
    /// <summary>Productos dados de alta en eleventa desde la lectura anterior.</summary>
    public int Nuevos { get; set; }

    /// <summary>Nombre (o solo su nombre en eleventa), código, reactivados o que pasaron a granel en eleventa.</summary>
    public int Cambiados { get; set; }

    /// <summary>Borrados (o desaparecidos) en eleventa: aquí quedan inactivos.</summary>
    public int Desactivados { get; set; }

    /// <summary>
    /// Precios de menudeo, promociones por cantidad y mayoreos (F11) de lo que ya estaba que cambiaron, se agregaron o se
    /// quitaron (también un mayoreo que quedó por revisar).
    /// </summary>
    public int Precios { get; set; }

    public int Costos { get; set; }

    /// <summary>Existencias ajustadas a lo que dice eleventa (con lo que esta caja movió y allá todavía no está).</summary>
    public int Existencias { get; set; }

    /// <summary>
    /// Departamentos nuevos de eleventa que se crearon aquí para poner un producto nuevo (2026-11-07: los de aquí ya no se
    /// cambian desde eleventa).
    /// </summary>
    public int Departamentos { get; set; }

    /// <summary>
    /// Productos de eleventa con un envío del catálogo pendiente o por revisar aquí: de su catálogo no se tomó nada, solo su existencia
    /// (terminar el puente, sección 5). No es un cambio.
    /// </summary>
    public int SinPisar { get; set; }

    /// <summary>
    /// Productos de eleventa con el código de un alta que va en camino desde aquí: se dejaron a un lado, el envío decide si es la suya
    /// (terminar el puente, sección 3.3, N1 a). No es un cambio.
    /// </summary>
    public int AltasEnCamino { get; set; }

    /// <summary>Los usuarios de eleventa que llegaron, cambiaron de nombre o se dieron de baja (<see cref="UsuariosDeEleventa"/>).</summary>
    public ResultadoUsuarios Usuarios { get; set; } = new();

    /// <summary>Texto del aviso → cuántas veces pasó.</summary>
    public SortedDictionary<string, int> Avisos { get; } = new(StringComparer.Ordinal);

    public bool HuboCambios =>
        Nuevos + Cambiados + Desactivados + Precios + Costos + Existencias + Departamentos > 0 || Usuarios.HuboCambios;

    internal void Avisar(string aviso) => Avisos[aviso] = Avisos.GetValueOrDefault(aviso) + 1;

    public override string ToString() =>
        HuboCambios
            ? string.Join(", ", new[]
              {
                  (Nuevos, "nuevos"), (Cambiados, "cambiados"), (Desactivados, "desactivados"), (Precios, "precios"), (Costos, "costos"),
                  (Existencias, "existencias"), (Departamentos, "departamentos"),
              }.Where(x => x.Item1 > 0).Select(x => $"{x.Item1} {x.Item2}")
                .Concat(Usuarios.HuboCambios ? [$"usuarios: {Usuarios}"] : []))
            : "sin cambios";
}

/// <summary>
/// Pone al día la base de la caja 2 con lo que dice eleventa (docs/plan.md, el piloto, paso 1). Durante el piloto
/// eleventa manda en las altas, los códigos, los precios y las existencias: se hacen allá y llegan aquí con cada lectura; también sus
/// usuarios, solo con su número y su nombre (2026-10-25, <see cref="UsuariosDeEleventa"/>). El nombre de cada producto en eleventa se
/// guarda siempre aparte (<see cref="Variante.NombreEnEleventa"/>), y el de aquí lo sigue mientras aquí no se renombre (terminar el puente,
/// docs/propuestas/puente-terminacion.md, sección 1). Desde el
/// 2026-11-07 la base de aquí manda en el mínimo y el máximo de inventario, en el departamento de cada producto y en los
/// departamentos mismos: la lectura se los pone solo a un producto nuevo (los suyos de eleventa, como al importar) y crea
/// el departamento nuevo de eleventa donde llega. La unidad sigue a eleventa una vez, cuando allá pasa de por pieza a granel. Se lee todo el catálogo cada vez y se compara (eleventa no anota cuándo cambió
/// un producto): lo que cambió solo en una columna también llega. La base ya se armó con importar-eleventa; esto la sigue,
/// con los mismos mapeos (el Id de eleventa de cada producto).
/// Lo que se dio de alta aquí y no viene de eleventa no se toca, ni lo que esta caja vendió o devolvió y todavía no está
/// en eleventa. No lee ni escribe nada en eleventa: recibe las filas.
/// </summary>
public static class SincronizacionEleventa
{
    public const string Origen = "eleventa";

    /// <summary>El documento de los ajustes de existencia en el kardex (lo importado al principio dice «eleventa»).</summary>
    public const string Documento = "lectura-eleventa";

    private const string EntidadPromocion = "Promocion";
    private const string SinDepartamento = "Sin departamento";
    private const string ProveedorGenerico = "Sin proveedor (importado de eleventa)";

    public const string AvisoCodigoOcupado = "Código de eleventa que aquí ya tiene otro producto: se dejó sin cambiar";
    public const string AvisoUnidadCambiada =
        "Pasó a granel en eleventa: aquí también (de pieza a metro, litro o pieza a granel, con los mismos números); si no, se cambia en F3";
    public const string AvisoDepartamentoDesactivado =
        "Producto nuevo de eleventa en un departamento que aquí está desactivado: pasarlo a otro en F3";

    /// <summary>
    /// La marca (un renglón de <c>MapeosImportacion</c> con el ID de eleventa del producto) de que la lectura ya vio ese producto a
    /// granel en eleventa ('D'): la unidad lo sigue una vez, al pasar de 'U' a 'D'. Si allá regresa a 'U', la marca se quita (la
    /// unidad no regresa sola) y un nuevo paso a granel se sigue otra vez.
    /// </summary>
    public const string EntidadAGranel = "AGranelEnEleventa";
    public const string AvisoUnidadCorregida =
        "Unidad corregida: estaba en kilo, que en eleventa no se usa (a granel por pieza, como las impresiones, o con la medida KG desactivada); "
        + "ahora es pieza a granel, sin «kg»: su unidad se decide en la depuración";
    public const string AvisoFraccionEnPieza = "Existencia con fracciones en un producto por pieza: no se ajustó";
    public const string AvisoJuntada = "Producto juntado con otro en la depuración: no se toca";
    public const string AvisoDesaparecido = "Producto que ya no está en eleventa: quedó inactivo";

    /// <summary>
    /// Con el interruptor con eleventa prendido: alguien dio de alta un producto en eleventa (por costumbre) y se tomó aquí como alta normal.
    /// </summary>
    public const string AvisoAdoptado = "Con el interruptor con eleventa prendido: un producto dado de alta en eleventa se tomó aquí. Revísalo en F3";

    /// <summary>Con el interruptor prendido: un alta de eleventa con el código de uno de aquí, pero con otro nombre: ni se empareja ni se toma.</summary>
    public const string AvisoMismoCodigoOtroNombre =
        "Con el interruptor con eleventa prendido: en eleventa dieron de alta un producto con el código de uno de aquí, pero con otro nombre. No se "
        + "tomó: revísalo";

    /// <summary>
    /// Con el interruptor prendido: un producto dado de alta en eleventa con el código de uno de aquí que todavía no llegaba allá: se juntaron.
    /// </summary>
    public const string AvisoEmparejado =
        "Con el interruptor con eleventa prendido: un producto dado de alta en eleventa tenía el código de uno de aquí: se tomaron por el mismo";

    /// <summary>
    /// El interruptor con eleventa cambió entre que la lectura empezó y su guardado (terminar el puente, E2 de la revisora del PR 3): la lectura
    /// se vuelve a aplicar en el modo de ahora.
    /// </summary>
    private sealed class CambioElModo() : Exception("El interruptor con eleventa cambió mientras se aplicaba la lectura.");

    /// <summary>Cuántas veces se vuelve a aplicar una lectura porque el interruptor cambió a media aplicación, antes de dejarla para otra vuelta.</summary>
    private const int VecesPorElModo = 5;
    public const string AvisoPrecioCero = "Producto nuevo de eleventa sin precio";
    public const string AvisoMayoreoNuevo = "Producto nuevo de eleventa con mayoreo (F11): revisar en F3 desde cuántas piezas";
    public const string MotivoMayoreoNuevo = "Nuevo en eleventa: todavía no hay ventas con F11 para saber desde cuántas piezas";
    public const string AvisoMayoreoCambiado = "Mayoreo (F11) nuevo o cambiado en eleventa de un producto sin su escala aquí: revisar en F3 desde cuántas piezas";
    public const string MotivoMayoreoCambiado = "Nuevo o cambiado en eleventa: revisar desde cuántas piezas";
    public const string AvisoMayoreoQuitado = "Eleventa le quitó el mayoreo (F11) a un producto: se quitó su escala aquí";

    /// <summary>
    /// El motivo con que se anota el «sin mayoreo» que eleventa deja al subir el precio de un producto sin mayoreo: su precio de
    /// mayoreo se queda en el menudeo de antes (revisión del PR #139). Así la lectura siguiente no lo toma por un mayoreo nuevo.
    /// </summary>
    public const string MotivoSinMayoreo = "Sin mayoreo en eleventa: su precio de mayoreo es el menudeo de antes";
    public const string AvisoEnCamino = "Existencia sin ajustar: una venta o devolución de esta caja va a eleventa y no se sabe si ya llegó (se ajusta en otra lectura)";

    /// <param name="mandados">
    /// Lo que la bandeja mandó a eleventa mientras se leía (o se estaba mandando), o se anotó a mano en ese rato: pudo
    /// haber entrado allá sin que aquí se sepa todavía, y la existencia de sus productos se ajusta en otra lectura. También
    /// dice qué rechazó eleventa en su último intento. Sin ella, de lo pendiente que ya se intentó no se sabe si entró.
    /// </param>
    /// <remarks>
    /// El modo (si pisa el catálogo o no) es el del «Interruptor con eleventa» al guardar, no al empezar (E2 de la revisora del PR 3): se revisa
    /// dentro del candado de escritura del guardado del catálogo, y si cambió desde que empezó, nada de eso se guarda y la lectura se vuelve a
    /// aplicar con lo mismo que se leyó, en el modo de ahora. Así una lectura que empezó con el interruptor apagado no pisa lo que se edite
    /// después de prenderlo. Sin el interruptor (la herramienta <c>sincronizar-eleventa</c>), está apagado: no se corre mientras el servicio
    /// lo tiene prendido.
    /// </remarks>
    public static async Task<ResultadoSincronizacion> AplicarAsync(PosDbContext db, DatosEleventa e, DateTime ahoraUtc,
        EnviosEnCurso.Vigilancia? mandados = null, CancellationToken ct = default)
    {
        for (var vez = 1; ; vez++)
        {
            try
            {
                return await AplicarUnaVezAsync(db, e, ahoraUtc, mandados, ct);
            }
            catch (CambioElModo) when (vez < VecesPorElModo)
            {
                // Nada se guardó: lo que se armó en el modo de antes se descarta.
                db.ChangeTracker.Clear();
            }
        }
    }

    private static async Task<ResultadoSincronizacion> AplicarUnaVezAsync(PosDbContext db, DatosEleventa e, DateTime ahoraUtc,
        EnviosEnCurso.Vigilancia? mandados, CancellationToken ct)
    {
        var r = new ResultadoSincronizacion();
        // Lo que guarda la lectura viene de eleventa: no entra a la bandeja hacia allá (terminar el puente, G3).
        using var sinEncolar = db.SinEncolarElCatalogo();
        // La de esta instalación (el servidor central, paso 1), no la primera: eleventa es de la tienda de esta PC.
        var sucursalId = await IdentidadDeLaInstalacion.SucursalRequeridaAsync(db, ct);
        var sucursal = await db.Sucursales.SingleAsync(s => s.Id == sucursalId, ct);
        // Con el interruptor con eleventa prendido o terminando de mandar (terminar el puente, secciones 5 y 6; M7), la lectura sigue, pero del
        // catálogo no pisa ni vuelve a mandar nada: lo distinto allá se queda distinto (E1 se fue con el PR 3; A11-03). Lo dado de alta allá se
        // toma como alta normal y los departamentos se emparejan por nombre. Lo que no es catálogo (existencias, folios, turnos, devoluciones,
        // usuarios) sigue igual. El modo se vuelve a revisar al guardar (E2).
        var noPisa = db.ElInterruptor != Nucleo.Contratos.EstadoDelInterruptor.Apagado;
        var aMandar = new HashSet<Guid>();
        // Lo que el POS ya guardó y todavía no llega allá, o quedó por revisar: en los dos modos, la lectura no le pisa nada del catálogo hasta
        // que se resuelva (terminar el puente, sección 5 y sección 7, G2 c). Lo revisa en la base: vale también para sincronizar-eleventa.
        var sinPisar = await CatalogoParaEleventa.SinPisarAsync(db, ct);
        // Los folios de la caja siguen a eleventa (2026-11-27): el siguiente va después del último que usó eleventa, aunque el puente no
        // escriba (lo que vende eleventa en sus cajas también cuenta).
        if (e.UltimoFolio is { } ultimoFolio)
            await new RegistroCaja(db).SeguirAEleventaAsync(sucursal.Id, ultimoFolio, ct);
        // Solo los que se usan aquí: de la importación quedan también uno por producto y uno por ticket del historial (unos 40 mil).
        var mapeos = await db.MapeosImportacion.Where(m => m.Origen == Origen && (m.Entidad == nameof(Departamento) || m.Entidad == nameof(Variante)
            || m.Entidad == EntidadPromocion || m.Entidad == ReglasEleventa.EntidadMinimosTraidos || m.Entidad == EntidadAGranel)).ToListAsync(ct);
        MapeoImportacion Mapear(string entidad, string idOrigen, Guid idNuevo)
        {
            var mapeo = new MapeoImportacion { Origen = Origen, Entidad = entidad, IdOrigen = idOrigen, IdNuevo = idNuevo };
            db.MapeosImportacion.Add(mapeo);
            mapeos.Add(mapeo);
            return mapeo;
        }

        // Departamentos (2026-11-07: la base de aquí manda en ellos). Los que ya están aquí no se cambian desde eleventa (ni el
        // nombre ni si están activos); el nuevo de eleventa se crea aquí cuando llega un producto nuevo en él, o se toma el de
        // aquí que se llama igual (sin acentos ni mayúsculas): los nombres no se repiten.
        var departamentos = await db.Departamentos.ToDictionaryAsync(d => d.Id, ct);
        var deptoDe = mapeos.Where(m => m.Entidad == nameof(Departamento)).GroupBy(m => m.IdOrigen).ToDictionary(g => g.Key, g => g.First().IdNuevo);
        var deptosDeEleventa = e.Departamentos.GroupBy(d => d.Id).ToDictionary(g => g.Key, g => g.First());
        // El de un producto nuevo: el suyo de eleventa.
        Guid DepartamentoDe(int? idEleventa)
        {
            if (idEleventa is { } i && deptoDe.TryGetValue(i.ToString(), out var id) && departamentos.ContainsKey(id))
                return id;
            if (idEleventa is { } nuevo && deptosDeEleventa.TryGetValue(nuevo, out var fila) && fila.Nombre.Trim() is { Length: > 0 } nombre
                && !ReglasEleventa.EsSinDepartamento(nombre))
            {
                if (departamentos.Values.FirstOrDefault(d => Departamento.MismoNombre(d.Nombre, nombre)) is not { } departamento)
                {
                    departamento = new Departamento { Nombre = Departamento.NombreLimpio(nombre) };
                    db.Departamentos.Add(departamento);
                    departamentos[departamento.Id] = departamento;
                    r.Departamentos++;
                }
                deptoDe[nuevo.ToString()] = departamento.Id;
                // Si su mapeo apuntaba a uno que aquí ya no está, se corrige (no se repite: es uno por departamento de eleventa).
                if (mapeos.FirstOrDefault(m => m.Entidad == nameof(Departamento) && m.IdOrigen == nuevo.ToString()) is { } viejo)
                    viejo.IdNuevo = departamento.Id;
                else
                    Mapear(nameof(Departamento), nuevo.ToString(), departamento.Id);
                return departamento.Id;
            }
            // El «- Sin Departamento -» de eleventa o el que se creó sin él (2026-10-24: sin crear otro junto al de eleventa).
            if (departamentos.Values.FirstOrDefault(d => ReglasEleventa.EsSinDepartamento(d.Nombre)) is not { } sin)
            {
                sin = new Departamento { Nombre = SinDepartamento };
                db.Departamentos.Add(sin);
                departamentos[sin.Id] = sin;
            }
            return sin.Id;
        }

        // El catálogo, completo y con seguimiento: se compara todo y se guarda lo que cambió.
        var productos = await db.Productos.ToDictionaryAsync(p => p.Id, ct);
        var variantes = await db.Variantes.ToDictionaryAsync(v => v.Id, ct);
        var porProducto = variantes.Values.GroupBy(v => v.ProductoId).ToDictionary(g => g.Key, g => g.Count());
        var bases = (await db.Presentaciones.Where(p => p.EsBase).ToListAsync(ct)).GroupBy(p => p.VarianteId).ToDictionary(g => g.Key, g => g.First());
        var codigos = await db.CodigosBarras.ToListAsync(ct);
        var porCodigo = codigos.GroupBy(c => c.Codigo, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var codigosDe = codigos.ToLookup(c => c.PresentacionId);
        var precios = await db.Precios.Where(p => p.PresentacionId == null && p.SucursalId == null).ToListAsync(ct);
        var precioDe = precios.ToLookup(p => p.VarianteId);
        var proveedor = await db.Proveedores.FirstOrDefaultAsync(p => p.Nombre == ProveedorGenerico, ct)
            ?? db.Proveedores.Add(new Proveedor { Nombre = ProveedorGenerico, Notas = "Eleventa no tenía proveedores capturados; guarda el último costo." }).Entity;
        var costos = await db.ProveedoresVariantes.Where(pv => pv.ProveedorId == proveedor.Id).ToDictionaryAsync(pv => pv.VarianteId, ct);
        var varianteDe = mapeos.Where(m => m.Entidad == nameof(Variante) && int.TryParse(m.IdOrigen, out _))
            .GroupBy(m => int.Parse(m.IdOrigen)).ToDictionary(g => g.Key, g => g.First().IdNuevo);
        // Las altas en camino (N1 a): las variantes sin producto de eleventa cuyo último envío del catálogo sigue pendiente o quedó por revisar.
        // Si allá aparece uno de sus códigos, la lectura lo deja a un lado, en los dos modos: no lo toma como producto nuevo, no lo empareja y
        // no le mueve la existencia. El emparejado de un alta lo decide una sola parte, el envío (terminar el puente, sección 3.3).
        var conEleventa = varianteDe.Values.ToHashSet();
        var codigosDeAltasEnCamino = CodigosDeAltasEnCamino(sinPisar.Where(v => !conEleventa.Contains(v)).ToHashSet());
        // Con dos productos de eleventa en una variante, su nombre allá es el del de número menor de los que llegaron (como el puente al
        // vender): si no, la lectura le pondría los dos nombres por turnos.
        var nombraA = e.Productos.Where(f => varianteDe.ContainsKey(f.Id)).GroupBy(f => varianteDe[f.Id]).ToDictionary(g => g.Key, g => g.Min(f => f.Id));
        // Lo que se sabe del mayoreo (F11) de eleventa de cada variante, del más viejo al más nuevo (los Id son UUIDv7).
        var mayoreos = (await db.MayoreoPorRevisar.ToListAsync(ct)).GroupBy(m => m.VarianteId).ToDictionary(g => g.Key, g => g.OrderBy(m => m.Id).ToList());

        var existenciaDe = e.Existencias.GroupBy(x => x.ProductoId).ToDictionary(g => g.Key, g => g.Sum(x => x.Cantidad));
        // Un código repetido en eleventa es del primero (los activos antes, luego el más viejo), como al importar.
        var filas = e.Productos.OrderBy(p => p.Eliminado).ThenBy(p => p.Id).ToList();
        var duenoDelCodigo = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var fila in filas)
            duenoDelCodigo.TryAdd(fila.Codigo.Trim(), fila.Id);
        // Las promociones por cantidad que eleventa tiene ahora (su producto y desde cuánto) y los renglones de precio que ya son de
        // una: el mayoreo (F11) no los toca, aunque sean de la misma cantidad que su escala (revisión del PR #139).
        var promocionesDeEleventa = e.Promociones
            .Where(p => duenoDelCodigo.ContainsKey(p.Codigo.Trim()) && ReglasEleventa.CantidadDe(p.Desde) > Cantidad.Unidades(1)
                && ReglasEleventa.Centavos(p.PrecioConImpuestos) > 0)
            .Select(p => (duenoDelCodigo[p.Codigo.Trim()], ReglasEleventa.CantidadDe(p.Desde).Milesimas)).ToHashSet();
        var deUnaPromocion = mapeos.Where(m => m.Entidad == EntidadPromocion).Select(m => m.IdNuevo).ToHashSet();
        // La escala del F11 de cada variante, si eleventa sigue con mayoreo: si su renglón es también el de una promoción de eleventa
        // que se quita, vuelve a ser suyo (Promociones).
        var escalaDelF11 = new Dictionary<Guid, (Cantidad Desde, long Precio)>();
        var activas = new Dictionary<int, Variante>();
        // Las dadas de alta en esta lectura, con su costo: su existencia entra como inventario inicial.
        var nuevas = new Dictionary<Guid, long>();
        // Lo que la lectura ya vio a granel en eleventa (EntidadAGranel), por el ID de eleventa del producto.
        var aGranel = mapeos.Where(m => m.Entidad == EntidadAGranel).GroupBy(m => m.IdOrigen).ToDictionary(g => g.Key, g => g.First());
        // Lo que la depuración ya pasó a otra unidad: eso no se cambia desde eleventa (las conversiones son suyas).
        var depuradas = (await db.DecisionesDepuracion.AsNoTracking().Where(d => d.Tipo == TipoDecisionDepuracion.CambiarUnidad)
            .Select(d => d.VarianteId).ToListAsync(ct)).ToHashSet();

        foreach (var fila in filas)
        {
            var codigo = fila.Codigo.Trim();
            var esDueno = codigo.Length > 0 && duenoDelCodigo[codigo] == fila.Id;
            var unidad = ReglasEleventa.Unidad(fila, existenciaDe.TryGetValue(fila.Id, out var cantidad) && !ReglasEleventa.EsEntero(cantidad), _ => { });
            var activo = !fila.Eliminado;

            if (!varianteDe.TryGetValue(fila.Id, out var varianteId) || !variantes.TryGetValue(varianteId, out var variante)
                || !productos.TryGetValue(variante.ProductoId, out var producto))
            {
                // Lo borrado antes de que existiera aquí no se da de alta.
                if (fila.Eliminado)
                    continue;
                // Un código de un alta que va en camino: lo decide el envío (N1 a).
                if (codigo.Length > 0 && codigosDeAltasEnCamino.Contains(codigo))
                {
                    r.AltasEnCamino++;
                    continue;
                }
                // Con el interruptor prendido, el código de uno de aquí que todavía no está en eleventa: si se llama igual (sin acentos ni mayúsculas),
                // es el mismo (su alta se cruzó con la de allá); con otro nombre, no se empareja ni se toma: queda por revisar (decisión 6).
                if (noPisa && esDueno && porCodigo.TryGetValue(codigo, out var deAqui) && bases.Values.FirstOrDefault(b => b.Id == deAqui.PresentacionId) is { } suBase
                    && variantes.TryGetValue(suBase.VarianteId, out var sinEleventa) && !varianteDe.ContainsValue(sinEleventa.Id)
                    && productos.TryGetValue(sinEleventa.ProductoId, out var suProducto))
                {
                    var suNombre = string.IsNullOrWhiteSpace(sinEleventa.Descripcion) ? suProducto.Nombre : $"{suProducto.Nombre} {sinEleventa.Descripcion}";
                    if (Texto.Normalizar(suNombre) != Texto.Normalizar(fila.Descripcion))
                    {
                        r.Avisar(AvisoMismoCodigoOtroNombre);
                        continue;
                    }
                    Mapear(nameof(Variante), fila.Id.ToString(), sinEleventa.Id);
                    varianteDe[fila.Id] = sinEleventa.Id;
                    sinEleventa.NombreEnEleventa = fila.Descripcion.Trim();
                    activas[fila.Id] = sinEleventa;
                    aMandar.Add(sinEleventa.Id);
                    r.Avisar(AvisoEmparejado);
                    continue;
                }
                variante = Alta(fila, unidad, DepartamentoDe(fila.DepartamentoId), esDueno ? codigo : null);
                if (noPisa)
                    r.Avisar(AvisoAdoptado);
                activas[fila.Id] = variante;
                r.Nuevos++;
                continue;
            }
            if (variante.JuntadaEnId is not null)
            {
                r.Avisar(AvisoJuntada);
                continue;
            }
            activas[fila.Id] = variante;
            // Con un envío del catálogo pendiente o por revisar, de su catálogo no se toca nada (ni su nombre en eleventa: si se guardara sin
            // seguirlo, la lectura siguiente creería que aquí se renombró). Su existencia sí se ajusta.
            if (sinPisar.Contains(variante.Id))
            {
                r.SinPisar++;
                continue;
            }
            // Su nombre en eleventa se guarda siempre, en los dos modos (terminar el puente, sección 1). El de antes de esta lectura dice si aquí
            // se renombró. La primera vez (recién migrada) solo se llena: no es un cambio de allá.
            var nombre = fila.Descripcion.Trim();
            var nombreAntes = variante.NombreEnEleventa;
            var leDaNombre = nombraA.GetValueOrDefault(variante.Id) == fila.Id;
            var cambio = false;
            if (leDaNombre && nombreAntes != nombre)
                (variante.NombreEnEleventa, cambio) = (nombre, nombreAntes is not null);
            // Con el interruptor prendido o terminando de mandar, lo distinto allá no se toma ni se vuelve a mandar: se queda distinto. Lo cambiado
            // aquí ya está en la bandeja desde que se guardó (sinPisar, arriba).
            if (noPisa)
            {
                if (cambio)
                    r.Cambiados++;
                continue;
            }

            // Si la depuración ya juntó varias variantes en un producto, o se agruparon aquí, el producto no es de una sola fila de eleventa: su
            // nombre es de aquí. Con una sola, el de aquí sigue al de eleventa mientras aquí no se haya renombrado (si cambia en los dos lados,
            // gana el del POS: respuesta del dueño, 2026-12-04).
            var unica = porProducto.GetValueOrDefault(producto.Id) == 1;
            if (unica && leDaNombre && producto.Nombre != nombre && !NombresConEleventa.RenombradoAqui(producto.Nombre, nombreAntes))
                (producto.Nombre, cambio) = (nombre, true);
            // El departamento es de aquí (2026-11-07): el de eleventa no lo mueve.
            if (variante.Activa != activo || (unica && producto.Activo != activo))
            {
                variante.Activa = activo;
                if (unica)
                    producto.Activo = activo;
                if (activo)
                    cambio = true;
                else
                    r.Desactivados++;
            }
            if (esDueno && bases.TryGetValue(variante.Id, out var presentacion) && CambiarCodigo(presentacion, codigo))
                cambio = true;
            // Pasó a granel en eleventa (de 'U' a 'D'; 2026-11-07, el listón por metro): aquí toma la unidad de eleventa (metro,
            // litro o la pieza a granel), una vez y con un aviso; las cantidades no cambian. Al revés nunca, por sí sola: lo importado a
            // granel por sus ventas con fracciones dice «por pieza» en eleventa, y eso no es un cambio. Lo que la depuración pasó a
            // otra unidad (con su conversión) tampoco se toca.
            if (SeguirAGranel(fila, variante, unidad))
            {
                cambio = true;
                r.Avisar(AvisoUnidadCambiada);
            }
            // Lo que una importación de antes puso en kilo (las impresiones, o con la medida KG, desactivada en eleventa: «0.2 kg» en el
            // ticket) pasa a la pieza a granel, como se importa ahora (2026-10-24 y revisión del PR #139; decidido, por revisar): en el
            // piloto la unidad no se cambia aquí.
            if (ReglasEleventa.CorregirKilo(variante, fila, bases.GetValueOrDefault(variante.Id)))
            {
                cambio = true;
                r.Avisar(AvisoUnidadCorregida);
            }
            if (cambio)
                r.Cambiados++;

            var menudeo = ReglasEleventa.Centavos(fila.Precio);
            // El de antes de esta lectura: si eleventa dejó ahí el precio de mayoreo al subirlo, es su «sin mayoreo» (Mayoreo).
            var menudeoAntes = precioDe[variante.Id].FirstOrDefault(p => p.CantidadMinima == Cantidad.Unidades(1))?.PrecioCentavos ?? menudeo;
            if (menudeo > 0)
            {
                var actual = precioDe[variante.Id].FirstOrDefault(p => p.CantidadMinima == Cantidad.Unidades(1));
                if (actual is null)
                {
                    db.Precios.Add(new Precio { VarianteId = variante.Id, CantidadMinima = Cantidad.Unidades(1), PrecioCentavos = menudeo });
                    r.Precios++;
                }
                else if (actual.PrecioCentavos != menudeo)
                {
                    actual.PrecioCentavos = menudeo;
                    r.Precios++;
                }
            }
            var costo = ReglasEleventa.Centavos(fila.Costo);
            if (costo > 0)
            {
                if (costos.TryGetValue(variante.Id, out var pv))
                {
                    if (pv.UltimoCostoCentavos != costo)
                        (pv.UltimoCostoCentavos, r.Costos) = (costo, r.Costos + 1);
                }
                else
                {
                    pv = new ProveedorVariante { ProveedorId = proveedor.Id, VarianteId = variante.Id, UltimoCostoCentavos = costo };
                    db.ProveedoresVariantes.Add(pv);
                    costos[variante.Id] = pv;
                    r.Costos++;
                }
            }
            // El mínimo y el máximo de inventario son de aquí (2026-11-07: «para que la lista de compra coincida»): los de
            // eleventa solo los toma un producto nuevo, al darse de alta.
            Mayoreo(variante, fila, menudeo, menudeoAntes);
        }

        // Lo que ya no viene de eleventa (borrado de la base, no solo marcado): inactivo, sin borrar sus ventas.
        var enEleventa = e.Productos.Select(p => p.Id).ToHashSet();
        foreach (var (idEleventa, varianteId) in varianteDe)
        {
            if (enEleventa.Contains(idEleventa) || !variantes.TryGetValue(varianteId, out var variante) || !variante.Activa || variante.JuntadaEnId is not null)
                continue;
            // Con un envío del catálogo pendiente o por revisar, no se toca: lo decide el envío.
            if (sinPisar.Contains(variante.Id))
                continue;
            // Con el interruptor prendido o terminando de mandar no se desactiva: la lectura no pisa nada del catálogo.
            if (noPisa)
                continue;
            variante.Activa = false;
            if (productos.TryGetValue(variante.ProductoId, out var producto) && porProducto.GetValueOrDefault(producto.Id) == 1)
                producto.Activo = false;
            r.Desactivados++;
            r.Avisar(AvisoDesaparecido);
        }

        // Las promociones por cantidad de eleventa son del catálogo: con el interruptor prendido o terminando de mandar, no se toman.
        if (!noPisa)
            Promociones(db, e, r, activas, duenoDelCodigo, precioDe, mapeos, Mapear, escalaDelF11);
        else
        {
            // Los departamentos de aquí que todavía no tienen el suyo allá: el de eleventa que se llama igual (alguien lo dio de alta allá
            // con ese nombre, como pide el aviso). Así el alta siguiente de uno de sus productos va a ese, y el aviso se quita. Sus productos
            // no vuelven a la bandeja: a lo que ya está allá no se le cambia el departamento (terminar el puente, sección 5, «Solo en altas»).
            // Solo los activos aquí, como siempre.
            foreach (var departamento in departamentos.Values.Where(d => d.Activo && !deptoDe.ContainsValue(d.Id)).ToList())
            {
                if (e.Departamentos.Where(d => d.Activo && !deptoDe.ContainsKey(d.Id.ToString()) && Departamento.MismoNombre(d.Nombre, departamento.Nombre))
                        .OrderBy(d => d.Id).FirstOrDefault() is not { } suyo)
                    continue;
                deptoDe[suyo.Id.ToString()] = departamento.Id;
                Mapear(nameof(Departamento), suyo.Id.ToString(), departamento.Id);
                await new RegistroAvisos(db).QuitarAsync(sucursal.Id, Nucleo.Avisos.ModulosDeAvisos.Eleventa.Clave,
                    $"{CatalogoParaEleventa.ClaveDelDepartamento}{departamento.Id}", ct: ct);
            }
            await CatalogoParaEleventa.PonerAsync(db, aMandar, ahoraUtc, ct);
        }
        // Los mínimos y máximos de eleventa ya están aquí: la importación final no los vuelve a poner (revisión del PR #139).
        if (!mapeos.Any(m => m.Entidad == ReglasEleventa.EntidadMinimosTraidos))
            Mapear(ReglasEleventa.EntidadMinimosTraidos, ReglasEleventa.IdMinimosTraidos, Guid.Empty);
        // Los usuarios (el piloto alfa, 2026-10-25): los nuevos llegan sin PIN, los que cambian de nombre o se dan de baja allá,
        // aquí también. Si la lectura no los trajo, no se tocan. Las bajas se deciden al guardar, con el candado de escritura.
        if (e.Usuarios is { } usuarios)
            r.Usuarios = await UsuariosDeEleventa.AplicarAsync(db, usuarios, sucursal.Id, ct);
        // El modo es el de al guardar (E2): con el candado de escritura, si el interruptor cambió desde que empezó, no se guarda nada de esto.
        db.DecidirAlGuardar(_ => db.ElInterruptor != Nucleo.Contratos.EstadoDelInterruptor.Apagado != noPisa ? throw new CambioElModo() : Task.CompletedTask);
        await db.SaveChangesAsync(ct);
        foreach (var aviso in r.Usuarios.Avisos)
            r.Avisar(aviso);

        // Lo de arriba ya se guardó y de aquí en adelante solo se lee: con el catálogo seguido, el guardado de abajo lo compararía todo
        // con la base apartada.
        db.ChangeTracker.Clear();
        // Las existencias, con la base apartada para escribir desde antes de leerlas (SQLite: BEGIN IMMEDIATE): una venta que
        // se cobre en ese momento espera unos milisegundos y no se pierde ni el ajuste ni la venta. La bandeja se lee en el
        // mismo momento que las existencias, y lo que se mandó mientras se leía eleventa, hasta aquí.
        await using (var propia = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(ct) : null)
        {
            // Lo que eleventa devolvió y la vuelta retiene porque puede ser la anotación a mano de una de aquí.
            var retenidas = e.Piloto?.Devoluciones is { Count: > 0 } devoluciones
                ? await DevolucionesConEleventa.RetenidasAsync(db, devoluciones, ct)
                : [];
            var bandeja = await BandejaAsync(db, sucursal.Id, mandados?.Mandados() ?? new HashSet<Guid>(),
                mandados?.Rechazados() ?? new HashSet<Guid>(), retenidas, ct);
            await ExistenciasAsync(db, r, sucursal.Id, activas, nuevas, existenciaDe, productos, bandeja, ahoraUtc, ct);
            await ContadoConAlgoSinLlegarAsync(db, r, e, sucursal.Id, activas, productos, ct);
            await db.SaveChangesAsync(ct);
            if (propia is not null)
                await propia.CommitAsync(ct);
        }
        return r;

        // Si eleventa la tiene a granel ('D') y no se había visto así, se anota; si aquí es por pieza, toma la unidad de eleventa
        // (su presentación base, si se llamaba «Pieza», toma el nombre de la unidad). Si allá es por pieza, se quita la anotación.
        bool SeguirAGranel(FilaProducto fila, Variante variante, UnidadBase unidad)
        {
            var id = fila.Id.ToString();
            if (fila.TipoVenta != 'D')
            {
                if (aGranel.Remove(id, out var visto))
                    db.MapeosImportacion.Remove(visto);
                return false;
            }
            if (aGranel.ContainsKey(id))
                return false;
            aGranel[id] = Mapear(EntidadAGranel, id, variante.Id);
            if (variante.UnidadBase != UnidadBase.Pieza || !unidad.AdmiteFracciones() || depuradas.Contains(variante.Id))
                return false;
            variante.UnidadBase = unidad;
            if (bases.GetValueOrDefault(variante.Id) is { Nombre: nameof(UnidadBase.Pieza) } presentacionBase)
                presentacionBase.Nombre = ReglasEleventa.NombreDeLaPresentacion(unidad);
            return true;
        }

        // Los códigos que puede llevar el alta de esas variantes, como los compara la lectura (sin espacios y sin distinguir mayúsculas): el
        // código fijo de su primer intento (Variante.CodigoDelAlta), aunque aquí ya no lo tenga, y los de su pieza.
        HashSet<string> CodigosDeAltasEnCamino(HashSet<Guid> enCamino)
        {
            var suyos = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (enCamino.Count == 0)
                return suyos;
            foreach (var v in enCamino)
                if (variantes.GetValueOrDefault(v)?.CodigoDelAlta?.Trim() is { Length: > 0 } fijo)
                    suyos.Add(fijo);
            var basesEnCamino = bases.Values.Where(b => enCamino.Contains(b.VarianteId)).Select(b => b.Id).ToHashSet();
            foreach (var c in codigos.Where(c => basesEnCamino.Contains(c.PresentacionId)))
                suyos.Add(c.Codigo.Trim());
            return suyos;
        }

        Variante Alta(FilaProducto fila, UnidadBase unidad, Guid departamentoId, string? codigo)
        {
            var producto = new Producto { Nombre = fila.Descripcion.Trim(), DepartamentoId = departamentoId };
            var variante = new Variante { ProductoId = producto.Id, UnidadBase = unidad, NombreEnEleventa = fila.Descripcion.Trim() };
            var presentacion = new Presentacion
            {
                VarianteId = variante.Id, Nombre = ReglasEleventa.NombreDeLaPresentacion(unidad), Factor = Cantidad.Unidades(1), EsBase = true,
            };
            db.Productos.Add(producto);
            db.Variantes.Add(variante);
            db.Presentaciones.Add(presentacion);
            productos[producto.Id] = producto;
            variantes[variante.Id] = variante;
            porProducto[producto.Id] = 1;
            bases[variante.Id] = presentacion;
            // Con su mínimo y su máximo de eleventa, una vez, como al importar: desde ahí son de aquí.
            ReglasEleventa.PonerMinimoYMaximo(variante, producto.LlevaInventario, fila, r.Avisar);
            if (fila.TipoVenta == 'D')
                aGranel[fila.Id.ToString()] = Mapear(EntidadAGranel, fila.Id.ToString(), variante.Id);
            if (departamentos.TryGetValue(departamentoId, out var departamento) && !departamento.Activo)
                r.Avisar(AvisoDepartamentoDesactivado);
            if (codigo is not null)
            {
                if (porCodigo.ContainsKey(codigo))
                    r.Avisar(AvisoCodigoOcupado);
                else
                {
                    var nuevo = new CodigoBarras { Codigo = codigo, PresentacionId = presentacion.Id, Origen = CodigoBarras.OrigenDe(codigo) };
                    db.CodigosBarras.Add(nuevo);
                    porCodigo[codigo] = nuevo;
                }
            }
            var menudeo = ReglasEleventa.Centavos(fila.Precio);
            if (menudeo > 0)
                db.Precios.Add(new Precio { VarianteId = variante.Id, CantidadMinima = Cantidad.Unidades(1), PrecioCentavos = menudeo });
            else
                r.Avisar(AvisoPrecioCero);
            var costo = ReglasEleventa.Centavos(fila.Costo);
            nuevas[variante.Id] = costo;
            if (costo > 0)
            {
                var pv = new ProveedorVariante { ProveedorId = proveedor.Id, VarianteId = variante.Id, UltimoCostoCentavos = costo };
                db.ProveedoresVariantes.Add(pv);
                costos[variante.Id] = pv;
            }
            var mayoreo = ReglasEleventa.Centavos(fila.Mayoreo);
            if (mayoreo > 0 && mayoreo < menudeo)
            {
                db.MayoreoPorRevisar.Add(new MayoreoPorRevisar
                {
                    VarianteId = variante.Id, PrecioMayoreoCentavos = mayoreo, MenudeoCentavos = menudeo, CostoCentavos = costo, Motivo = MotivoMayoreoNuevo,
                });
                r.Avisar(AvisoMayoreoNuevo);
            }
            Mapear(nameof(Producto), fila.Id.ToString(), producto.Id);
            Mapear(nameof(Variante), fila.Id.ToString(), variante.Id);
            varianteDe[fila.Id] = variante.Id;
            return variante;
        }

        // El mayoreo (F11) de un producto que ya estaba (2026-10-24; decidido, por revisar): en el piloto los precios se ponen en
        // eleventa, así que su cambio también llega. Eleventa deja «sin mayoreo» con el precio de mayoreo en cero o igual al menudeo,
        // y no lo mueve al cambiar el precio. Se compara con lo último que se supo de él (anotado en «Mayoreo por revisar», del más
        // viejo al más nuevo; revisión del PR #139):
        // - el mismo: nada, aunque el menudeo pase por abajo de él un rato (la caja nunca cobra una escala más cara que el menudeo, y
        //   vuelve a contar cuando el menudeo lo pasa);
        // - eleventa se lo quitó: se quita su escala (si esa cantidad es de una promoción de eleventa, la promoción se queda);
        // - otro: su escala toma el precio nuevo, sin que el precio por pieza baje y luego suba con la cantidad (arriba del menudeo
        //   se queda sin cobrarse); si esa cantidad es de una promoción de eleventa, manda la promoción y se anota; sin escala, o si
        //   ya no cuadra, queda por revisar en F3, con un aviso, como el de un producto nuevo;
        // - uno nuevo, abajo del menudeo: por revisar, con un aviso. Si es el menudeo de antes, es el «sin mayoreo» que eleventa
        //   dejó al subir el precio: se anota, sin aviso, para no tomarlo después por nuevo. Arriba del menudeo no es mayoreo (como
        //   al importar).
        void Mayoreo(Variante variante, FilaProducto fila, long menudeo, long menudeoAntes)
        {
            // Lo borrado allá no se vende: su mayoreo se ve si lo reactivan.
            if (fila.Eliminado)
                return;
            if (!mayoreos.TryGetValue(variante.Id, out var suyos))
                mayoreos[variante.Id] = suyos = [];
            var ultimo = suyos.LastOrDefault();
            // El mayoreo que tenía (cero: sin) y desde cuánto va su escala (la última que se decidió desde que lo tiene).
            var tenia = ultimo is null || EsSinMayoreo(ultimo) ? 0 : ultimo.PrecioMayoreoCentavos;
            var desde = suyos.Skip(suyos.FindLastIndex(EsSinMayoreo) + 1).LastOrDefault(m => m.Escala is not null)?.Escala;
            var escala = desde is { } d ? precioDe[variante.Id].FirstOrDefault(p => p.CantidadMinima == d && db.Entry(p).State != EntityState.Deleted) : null;
            var deLaPromocion = escala is not null
                && (deUnaPromocion.Contains(escala.Id) || promocionesDeEleventa.Contains((fila.Id, escala.CantidadMinima.Milesimas)));
            var mayoreo = Math.Max(0, ReglasEleventa.Centavos(fila.Mayoreo));
            var sin = mayoreo == 0 || mayoreo == menudeo;
            if (!sin && tenia > 0 && desde is { } suya)
                escalaDelF11[variante.Id] = (suya, mayoreo);

            if (sin && tenia == 0)
                return;
            if (!sin && mayoreo == tenia)
                return;
            if (!sin && tenia == 0)
            {
                if (ultimo is { Motivo: MotivoSinMayoreo } visto && visto.PrecioMayoreoCentavos == mayoreo)
                    return;
                if (mayoreo == menudeoAntes)
                {
                    Anotar(mayoreo, MotivoSinMayoreo).Resolver("Sin mayoreo en eleventa: es el precio de antes, que eleventa no movió al subirlo", ahoraUtc);
                    return;
                }
                if (mayoreo > menudeo)
                    return;
            }
            foreach (var pendiente in suyos.Where(m => m.ResueltoUtc is null))
                pendiente.Resolver(sin ? "Eleventa ya no tiene mayoreo" : "Lo reemplazó el mayoreo nuevo de eleventa", ahoraUtc);
            r.Precios++;
            if (sin)
            {
                if (escala is not null && !deLaPromocion)
                {
                    db.Precios.Remove(escala);
                    r.Avisar(AvisoMayoreoQuitado);
                }
                Anotar(0, "Eleventa le quitó el mayoreo").Resolver("Sin mayoreo en eleventa", ahoraUtc);
                return;
            }
            if (escala is not null && deLaPromocion)
            {
                Anotar(mayoreo, "Cambió en eleventa").Resolver($"Desde {escala.CantidadMinima} manda la promoción por cantidad de eleventa", ahoraUtc,
                    escala.CantidadMinima);
                return;
            }
            if (escala is not null && (mayoreo >= menudeo || SinSubirConLaCantidad(variante.Id, escala, mayoreo, menudeo)))
            {
                escala.PrecioCentavos = mayoreo;
                Anotar(mayoreo, "Cambió en eleventa").Resolver(mayoreo >= menudeo
                    ? $"Desde {escala.CantidadMinima} a {AlertasTelegram.Dinero(mayoreo)}, como en eleventa (arriba del menudeo: cuenta cuando el menudeo lo pase)"
                    : $"Desde {escala.CantidadMinima} a {AlertasTelegram.Dinero(mayoreo)}, como en eleventa", ahoraUtc, escala.CantidadMinima);
                return;
            }
            Anotar(mayoreo, MotivoMayoreoCambiado);
            r.Avisar(AvisoMayoreoCambiado);

            MayoreoPorRevisar Anotar(long precio, string motivo)
            {
                var registro = new MayoreoPorRevisar
                {
                    VarianteId = variante.Id, PrecioMayoreoCentavos = precio, MenudeoCentavos = menudeo, CostoCentavos = ReglasEleventa.Centavos(fila.Costo),
                    Motivo = motivo, VentasConMayoreo = ultimo?.VentasConMayoreo ?? 0, Cantidades = ultimo?.Cantidades ?? "", Sugerida = ultimo?.Sugerida,
                };
                db.MayoreoPorRevisar.Add(registro);
                suyos.Add(registro);
                return registro;
            }
        }

        // Con la escala a ese precio, sigue más barata que el menudeo (el de eleventa, que ya se puso) y el precio por pieza no sube
        // al subir la cantidad.
        bool SinSubirConLaCantidad(Guid varianteId, Precio escala, long precio, long menudeo)
        {
            var cadena = precioDe[varianteId].Where(p => db.Entry(p).State != EntityState.Deleted)
                .Select(p => (p.CantidadMinima, Precio: p == escala ? precio : p.PrecioCentavos))
                .OrderBy(p => p.CantidadMinima).ToList();
            return precio < menudeo && cadena.Zip(cadena.Skip(1)).All(par => par.Second.Precio <= par.First.Precio);
        }

        // El código de eleventa es el de su presentación base: si cambió allá, cambia aquí (si no lo tiene otro producto).
        bool CambiarCodigo(Presentacion presentacion, string codigo)
        {
            var propios = codigosDe[presentacion.Id].ToList();
            if (propios.Any(c => string.Equals(c.Codigo, codigo, StringComparison.OrdinalIgnoreCase)))
                return false;
            if (porCodigo.ContainsKey(codigo))
            {
                r.Avisar(AvisoCodigoOcupado);
                return false;
            }
            if (propios.Count == 1)
            {
                porCodigo.Remove(propios[0].Codigo);
                (propios[0].Codigo, propios[0].Origen) = (codigo, CodigoBarras.OrigenDe(codigo));
                porCodigo[codigo] = propios[0];
                return true;
            }
            var nuevo = new CodigoBarras { Codigo = codigo, PresentacionId = presentacion.Id, Origen = CodigoBarras.OrigenDe(codigo) };
            db.CodigosBarras.Add(nuevo);
            porCodigo[codigo] = nuevo;
            return true;
        }
    }

    /// <summary>
    /// Lo anotado de un mayoreo que dice «sin mayoreo»: eleventa se lo quitó (precio cero), o es el menudeo de antes que eleventa
    /// dejó al subir el precio (<see cref="MotivoSinMayoreo"/>).
    /// </summary>
    private static bool EsSinMayoreo(MayoreoPorRevisar m) => m.PrecioMayoreoCentavos == 0 || m.Motivo == MotivoSinMayoreo;

    /// <summary>
    /// Las promociones por cantidad de eleventa son escalas de mayoreo. Cada una queda anotada (su producto y desde
    /// cuánto) para saber cuál quitar si la quitan allá; las que ya estaban de la importación se adoptan la primera vez.
    /// Las demás escalas (las del F11 deducidas, las capturadas en F3) no se tocan. Si una promoción que se quita compartía su
    /// renglón con la escala del F11 que eleventa sigue teniendo (<paramref name="escalaDelF11"/>), el renglón no se borra:
    /// vuelve a ser esa escala, a su precio (revisión del PR #139).
    /// </summary>
    private static void Promociones(PosDbContext db, DatosEleventa e, ResultadoSincronizacion r, Dictionary<int, Variante> activas,
        Dictionary<string, int> duenoDelCodigo, ILookup<Guid, Precio> precioDe, List<MapeoImportacion> mapeos,
        Func<string, string, Guid, MapeoImportacion> mapear, IReadOnlyDictionary<Guid, (Cantidad Desde, long Precio)> escalaDelF11)
    {
        var anotadas = mapeos.Where(m => m.Entidad == EntidadPromocion).ToDictionary(m => m.IdOrigen);
        var vigentes = new HashSet<string>();
        foreach (var promo in e.Promociones)
        {
            var desde = ReglasEleventa.CantidadDe(promo.Desde);
            var precio = ReglasEleventa.Centavos(promo.PrecioConImpuestos);
            if (!duenoDelCodigo.TryGetValue(promo.Codigo.Trim(), out var idEleventa) || !activas.TryGetValue(idEleventa, out var variante)
                || desde <= Cantidad.Unidades(1) || precio <= 0)
                continue;
            var clave = $"{idEleventa}@{desde.Milesimas}";
            if (!vigentes.Add(clave))
                continue;
            var escala = anotadas.TryGetValue(clave, out var mapeo)
                ? precioDe[variante.Id].FirstOrDefault(p => p.Id == mapeo.IdNuevo)
                : precioDe[variante.Id].FirstOrDefault(p => p.CantidadMinima == desde);
            if (escala is null)
            {
                escala = new Precio { VarianteId = variante.Id, CantidadMinima = desde, PrecioCentavos = precio };
                db.Precios.Add(escala);
                r.Precios++;
            }
            else if (escala.PrecioCentavos != precio)
            {
                escala.PrecioCentavos = precio;
                r.Precios++;
            }
            if (mapeo is null)
                mapear(EntidadPromocion, clave, escala.Id);
            else if (mapeo.IdNuevo != escala.Id)
                mapeo.IdNuevo = escala.Id;
        }
        foreach (var (clave, mapeo) in anotadas)
        {
            if (vigentes.Contains(clave))
                continue;
            if (precioDe.SelectMany(g => g).FirstOrDefault(p => p.Id == mapeo.IdNuevo) is { } quitada)
            {
                if (escalaDelF11.TryGetValue(quitada.VarianteId, out var f11) && f11.Desde == quitada.CantidadMinima)
                {
                    if (quitada.PrecioCentavos != f11.Precio)
                        (quitada.PrecioCentavos, r.Precios) = (f11.Precio, r.Precios + 1);
                }
                else
                {
                    db.Precios.Remove(quitada);
                    r.Precios++;
                }
            }
            db.MapeosImportacion.Remove(mapeo);
        }
    }

    /// <summary>
    /// La existencia de cada producto queda en lo que dice eleventa, más lo que esta caja movió y eleventa todavía no tiene
    /// (<see cref="BandejaAsync"/>), con un ajuste en el kardex (al costo promedio, como la diferencia de un conteo) a
    /// nombre de «eleventa». Lo que eleventa no lleva en inventario cuenta como cero. Un producto nuevo entra como
    /// inventario inicial, al costo de eleventa (como al importar).
    /// </summary>
    private static async Task ExistenciasAsync(PosDbContext db, ResultadoSincronizacion r, Guid sucursalId, Dictionary<int, Variante> activas,
        Dictionary<Guid, long> nuevas, Dictionary<int, double> existenciaDe, Dictionary<Guid, Producto> productos, Bandeja bandeja, DateTime ahoraUtc,
        CancellationToken ct)
    {
        var registro = new RegistroInventario(db);
        var actuales = await db.Existencias.Where(x => x.SucursalId == sucursalId).ToDictionaryAsync(x => x.VarianteId, ct);
        var corrida = Ids.Nuevo();
        foreach (var (idEleventa, variante) in activas)
        {
            if (!productos.TryGetValue(variante.ProductoId, out var producto) || !producto.LlevaInventario)
                continue;
            if (bandeja.EnCamino.Contains(variante.Id))
            {
                r.Avisar(AvisoEnCamino);
                continue;
            }
            var deseada = ReglasEleventa.CantidadDe(existenciaDe.GetValueOrDefault(idEleventa)) + bandeja.SinLlegar.GetValueOrDefault(variante.Id);
            var diferencia = deseada - (actuales.TryGetValue(variante.Id, out var actual) ? actual.Cantidad : Cantidad.Cero);
            if (diferencia.Milesimas == 0)
                continue;
            if (!variante.AdmiteCantidad(diferencia.Abs()))
            {
                r.Avisar(AvisoFraccionEnPieza);
                continue;
            }
            if (nuevas.TryGetValue(variante.Id, out var costo) && diferencia.EsPositiva)
                await registro.AgregarAsync(Kardex.Entrada(sucursalId, variante, TipoMovimiento.InventarioInicial, diferencia, diferencia.Importe(costo),
                    ahoraUtc, documentoTipo: Documento, documentoId: corrida), ct);
            else
                await registro.AgregarDiferenciaDeConteoAsync(sucursalId, variante, diferencia, ahoraUtc, Documento, corrida, ct);
            r.Existencias++;
        }
    }

    /// <param name="SinLlegar">Lo que esta caja movió de cada variante y eleventa no tiene, con su signo (una venta resta).</param>
    /// <param name="EnCamino">Las variantes de algo que pudo haber entrado a eleventa sin que aquí se sepa todavía.</param>
    private sealed record Bandeja(Dictionary<Guid, Cantidad> SinLlegar, HashSet<Guid> EnCamino);

    /// <summary>Con qué empieza el aviso de <see cref="ContadoConAlgoSinLlegar"/>.</summary>
    public const string InicioContadoConAlgoSinLlegar = "En eleventa se contó ";

    /// <summary>
    /// Cuántos días se sigue diciendo de un conteo en eleventa al que después le llegó algo de aquí, si nadie vuelve a contar ese producto
    /// (<see cref="ContadoConAlgoSinLlegar"/>): el «!» no se queda para siempre con lo que nadie va a revisar.
    /// </summary>
    public const int DiasDelConteoEnEleventa = 7;

    /// <summary>Cuántos productos se nombran en el aviso de <see cref="ContadoConAlgoSinLlegar"/>.</summary>
    private const int ContadosQueSeNombran = 5;

    /// <summary>
    /// Un conteo hecho en eleventa (Inventario › Ajustes) de un producto con algo de aquí que todavía no llegaba allá (auditoría 2, A11-55): el
    /// conteo ya incluye lo de aquí, y al llegar se cuenta otra vez.
    /// </summary>
    public static string ContadoConAlgoSinLlegar(IReadOnlyList<string> nombres) =>
        $"{InicioContadoConAlgoSinLlegar}{string.Join(", ", nombres.Take(ContadosQueSeNombran))}"
        + (nombres.Count > ContadosQueSeNombran ? $" y {nombres.Count - ContadosQueSeNombran} más" : "")
        + " mientras aquí había ventas, conteos o recepciones que no habían llegado allá: al llegar, su existencia puede quedar contada dos veces. "
        + "Cuando la bandeja se vacíe, revísala con otro conteo (aquí o en eleventa): con él se quita este aviso.";

    /// <summary>
    /// Lo contado en eleventa (<see cref="DatosDelPiloto.Ajustes"/>, sin lo que escribió el puente) de un producto con algo de aquí que no había
    /// llegado: <see cref="ContadoConAlgoSinLlegar"/> (auditoría 2, A11-55).
    /// <para>
    /// Vale el último conteo en eleventa de cada producto: uno posterior, con todo ya allá, cubre al anterior. El aviso sigue después de que lo de
    /// aquí llega, que es cuando hay que revisarlo, hasta otro conteo del producto (allá, o aquí cuando ya llegó todo) o hasta que ese conteo
    /// queda fuera de los días que se leen (<see cref="DiasDelConteoEnEleventa"/>). Un recibo (F4) no cuenta: suma lo recibido, y una venta
    /// de aquí que llega después no lo cuenta dos veces.
    /// </para>
    /// </summary>
    private static async Task ContadoConAlgoSinLlegarAsync(PosDbContext db, ResultadoSincronizacion r, DatosEleventa e, Guid sucursalId,
        Dictionary<int, Variante> activas, Dictionary<Guid, Producto> productos, CancellationToken ct)
    {
        if (e.Piloto?.Ajustes is not { Count: > 0 } ajustes)
            return;
        // Los ajustes que escribió el puente son los conteos de aquí: llevan la diferencia de aquí, no son un conteo de eleventa.
        var delPuente = new HashSet<int>();
        foreach (var grupo in ajustes.Select(a => a.Id).Distinct().Chunk(500))
            delPuente.UnionWith(await db.EnviosAEleventa.AsNoTracking()
                .Where(x => x.Tipo == TipoEnvioEleventa.AjusteDeConteo && x.IdEleventa != null && grupo.Contains(x.IdEleventa.Value))
                .Select(x => x.IdEleventa!.Value).ToListAsync(ct));
        var contado = ajustes.Where(a => !delPuente.Contains(a.Id) && activas.ContainsKey(a.ProductoId))
            .GroupBy(a => activas[a.ProductoId].Id).ToDictionary(g => g.Key, g => HoraMexico.AUtc(g.Max(a => a.Cuando)));
        if (contado.Count == 0)
            return;
        var deAqui = await LoQueMovioDeAquiAsync(db, sucursalId, contado, ct);
        var nombres = new List<string>();
        foreach (var (idEleventa, variante) in activas.OrderBy(a => a.Key))
        {
            if (!contado.TryGetValue(variante.Id, out var cuando) || !deAqui.TryGetValue(variante.Id, out var movido))
                continue;
            var tarde = movido.Where(m => m.CreadoUtc < cuando && (m.LlegoUtc is not { } llego || llego > cuando)).ToList();
            if (tarde.Count == 0)
                continue;
            // Contado otra vez aquí cuando ya había llegado todo: la existencia ya se corrigió.
            if (tarde.All(m => m.LlegoUtc is not null) && movido.Any(m => m.EsConteo && m.CreadoUtc > tarde.Max(t => t.LlegoUtc!.Value)))
                continue;
            nombres.Add(productos.TryGetValue(variante.ProductoId, out var producto) ? producto.Nombre : idEleventa.ToString(CultureInfo.InvariantCulture));
        }
        if (nombres.Count > 0)
            r.Avisar(ContadoConAlgoSinLlegar(nombres));
    }

    /// <param name="CreadoUtc">Cuándo se puso en la bandeja.</param>
    /// <param name="LlegoUtc">Cuándo llegó a eleventa (o se marcó como anotado a mano allá); vacío si todavía no llega.</param>
    /// <param name="EsConteo">Un conteo de aquí (su ajuste).</param>
    private sealed record MovidoDeAqui(DateTime CreadoUtc, DateTime? LlegoUtc, bool EsConteo);

    /// <summary>
    /// Lo de aquí que mueve existencias de esas variantes y que, al contarlas en eleventa (<paramref name="contado"/>), no había llegado allá: lo
    /// pendiente y lo por revisar, y lo que llegó después de alguno de esos conteos (también lo anotado a mano allá, a la hora en que se marcó);
    /// también los conteos de aquí desde entonces. Lo descartado nunca llega. Lo marcado a mano antes de que se guardara esa hora no cuenta.
    /// </summary>
    private static async Task<Dictionary<Guid, List<MovidoDeAqui>>> LoQueMovioDeAquiAsync(PosDbContext db, Guid sucursalId, Dictionary<Guid, DateTime> contado,
        CancellationToken ct)
    {
        var horas = contado.Values.Distinct().Order().ToArray();
        TipoEnvioEleventa[] tipos = [TipoEnvioEleventa.Venta, TipoEnvioEleventa.Cancelacion, TipoEnvioEleventa.Devolucion, TipoEnvioEleventa.DevolucionDeEleventa,
            TipoEnvioEleventa.AjusteDeConteo, TipoEnvioEleventa.Recepcion, TipoEnvioEleventa.AperturaDePaquete, TipoEnvioEleventa.ExistenciaInicial];
        var desde = horas[0];
        var envios = (await db.EnviosAEleventa.AsNoTracking()
                .Where(x => tipos.Contains(x.Tipo) && (x.Estado == EstadoEnvioEleventa.Pendiente || x.Estado == EstadoEnvioEleventa.PorRevisar
                    || (x.Estado == EstadoEnvioEleventa.Enviada || x.Estado == EstadoEnvioEleventa.AMano) && x.EnviadaUtc > desde))
                .Select(x => new
                {
                    x.Id, x.Tipo, x.Estado, x.CreadoUtc, x.EnviadaUtc, x.ConteoRenglonId,
                    Documento = x.Tipo == TipoEnvioEleventa.Venta ? x.VentaId : x.Tipo == TipoEnvioEleventa.DevolucionDeEleventa ? x.DevolucionDeEleventaId : x.DevolucionId,
                })
                .ToListAsync(ct))
            // Un conteo de aquí que quedó por revisar ya regresó su diferencia aquí: no va a llegar.
            .Where(x => !(x.Tipo == TipoEnvioEleventa.AjusteDeConteo && x.Estado == EstadoEnvioEleventa.PorRevisar))
            .Select(x => (x.Id, x.Tipo, x.Documento, x.ConteoRenglonId,
                Movido: new MovidoDeAqui(x.CreadoUtc, x.Estado is EstadoEnvioEleventa.Enviada or EstadoEnvioEleventa.AMano ? x.EnviadaUtc : null,
                    x.Tipo == TipoEnvioEleventa.AjusteDeConteo)))
            // Lo que llegó al momento (casi todo) no estaba en camino al contar: solo lo que esperó mientras se contaba, y los conteos de aquí.
            .Where(x => x.Movido.EsConteo || x.Movido.LlegoUtc is not { } llego || EnCaminoAlContar(x.Movido.CreadoUtc, llego))
            .ToList();
        var variantes = contado.Keys.ToList();
        var porVariante = new Dictionary<Guid, List<MovidoDeAqui>>();
        void Agregar(Guid variante, MovidoDeAqui movido)
        {
            if (!porVariante.TryGetValue(variante, out var lista))
                porVariante[variante] = lista = [];
            lista.Add(movido);
        }

        var porDocumento = envios.Where(x => x.Tipo is not (TipoEnvioEleventa.AjusteDeConteo or TipoEnvioEleventa.Recepcion or TipoEnvioEleventa.AperturaDePaquete or TipoEnvioEleventa.ExistenciaInicial) && x.Documento is not null)
            .ToLookup(x => x.Documento!.Value, x => x.Movido);
        foreach (var grupo in porDocumento.Select(g => g.Key).Chunk(500))
            foreach (var m in await db.MovimientosInventario.AsNoTracking()
                         .Where(m => m.SucursalId == sucursalId
                             && (m.DocumentoTipo == nameof(Venta) || m.DocumentoTipo == nameof(Devolucion) || m.DocumentoTipo == nameof(DevolucionDeEleventa))
                             && m.DocumentoId != null && grupo.Contains(m.DocumentoId.Value) && variantes.Contains(m.VarianteId))
                         .Select(m => new { m.DocumentoId, m.VarianteId }).Distinct().ToListAsync(ct))
                foreach (var movido in porDocumento[m.DocumentoId!.Value])
                    Agregar(m.VarianteId, movido);

        var porRenglon = envios.Where(x => x.Tipo == TipoEnvioEleventa.AjusteDeConteo && x.ConteoRenglonId is not null).ToLookup(x => x.ConteoRenglonId!.Value, x => x.Movido);
        foreach (var grupo in porRenglon.Select(g => g.Key).Chunk(500))
            foreach (var renglon in await db.ConteosDelCelularRenglones.AsNoTracking().Where(x => grupo.Contains(x.Id) && variantes.Contains(x.VarianteId))
                         .Select(x => new { x.Id, x.VarianteId }).ToListAsync(ct))
                foreach (var movido in porRenglon[renglon.Id])
                    Agregar(renglon.VarianteId, movido);

        var porRecepcion = envios.Where(x => x.Tipo == TipoEnvioEleventa.Recepcion).ToLookup(x => x.Id, x => x.Movido);
        foreach (var grupo in porRecepcion.Select(g => g.Key).Chunk(500))
            foreach (var renglon in await db.RecepcionesEnEleventa.AsNoTracking()
                         .Where(x => x.QuitadoUtc == null && grupo.Contains(x.EnvioId) && variantes.Contains(x.VarianteId))
                         .Select(x => new { x.EnvioId, x.VarianteId }).Distinct().ToListAsync(ct))
                foreach (var movido in porRecepcion[renglon.EnvioId])
                    Agregar(renglon.VarianteId, movido);

        var porApertura = envios.Where(x => x.Tipo == TipoEnvioEleventa.AperturaDePaquete).ToLookup(x => x.Id, x => x.Movido);
        foreach (var grupo in porApertura.Select(g => g.Key).Chunk(500))
            foreach (var a in await db.AperturasEnEleventa.AsNoTracking()
                         .Where(x => grupo.Contains(x.EnvioId) && (variantes.Contains(x.OrigenId) || variantes.Contains(x.DestinoId)))
                         .Select(x => new { x.EnvioId, x.OrigenId, x.DestinoId }).ToListAsync(ct))
                foreach (var movido in porApertura[a.EnvioId])
                {
                    if (contado.ContainsKey(a.OrigenId))
                        Agregar(a.OrigenId, movido);
                    if (contado.ContainsKey(a.DestinoId))
                        Agregar(a.DestinoId, movido);
                }

        var porInicial = envios.Where(x => x.Tipo == TipoEnvioEleventa.ExistenciaInicial).ToLookup(x => x.Id, x => x.Movido);
        foreach (var grupo in porInicial.Select(g => g.Key).Chunk(500))
            foreach (var i in await db.ExistenciasInicialesEnEleventa.AsNoTracking()
                         .Where(x => grupo.Contains(x.EnvioId) && variantes.Contains(x.VarianteId))
                         .Select(x => new { x.EnvioId, x.VarianteId }).ToListAsync(ct))
                foreach (var movido in porInicial[i.EnvioId])
                    Agregar(i.VarianteId, movido);
        return porVariante;

        // Si alguno de los conteos fue entre que se puso en la bandeja y que llegó.
        bool EnCaminoAlContar(DateTime creado, DateTime llego)
        {
            var i = Array.BinarySearch(horas, creado);
            var siguiente = i >= 0 ? i + 1 : ~i;
            return siguiente < horas.Length && horas[siguiente] < llego;
        }
    }

    /// <summary>
    /// Lo que eleventa no tiene de esta caja, para que la lectura no lo deshaga: las ventas, cancelaciones y devoluciones
    /// de la bandeja que siguen pendientes (todavía no llegan), las que quedaron por revisar (no van solas: hasta que
    /// alguien las anote a mano allá) y las descartadas (una venta que se canceló antes de llegar, y su cancelación: allá
    /// nunca existieron). Lo que movieron es lo de su kardex: lo vendido y lo devuelto, también lo que volvió dañado.
    /// Lo enviado y lo anotado a mano ya está en eleventa.
    /// <para>
    /// No se sabe si ya está allá lo que se mandó o se anotó a mano mientras se leía eleventa (<paramref name="mandados"/>),
    /// ni lo pendiente cuyo último intento falló por la red (se pudo cortar justo después de que eleventa lo guardó; el
    /// siguiente intento lo encuentra por su marca), o del que no se sabe cómo falló (al arrancar el servicio, hasta que
    /// se vuelve a intentar): sus variantes se ajustan en otra lectura. Lo que eleventa rechazó (<paramref name="rechazados"/>)
    /// no está allá, aunque la bandeja siga detenida en eso.
    /// </para>
    /// <para>
    /// Una devolución de aquí que espera su anotación a mano y ya tiene en eleventa una de su ticket que puede serlo
    /// (<paramref name="retenidas"/>): si lo es, eleventa ya la tiene, y sumarla otra vez la contaría dos veces. Se suma solo
    /// lo que no cubre lo de eleventa (lo menos entre las dos, por variante; una cancelación allá cubre todo). Así la
    /// existencia sigue a eleventa en todo lo demás mientras se decide (cuarta revisión, 2026-10-17: antes se dejaba de
    /// ajustar, y si tardaba en decidirse se quedaba atrás de eleventa).
    /// </para>
    /// </summary>
    private static async Task<Bandeja> BandejaAsync(PosDbContext db, Guid sucursalId, IReadOnlySet<Guid> mandados, IReadOnlySet<Guid> rechazados,
        IReadOnlyList<AnotacionRetenida> retenidas, CancellationToken ct)
    {
        var vistos = mandados.ToList();
        var envios = await db.EnviosAEleventa.AsNoTracking()
            .Where(x => x.Tipo == TipoEnvioEleventa.Venta || x.Tipo == TipoEnvioEleventa.Cancelacion || x.Tipo == TipoEnvioEleventa.Devolucion
                || x.Tipo == TipoEnvioEleventa.DevolucionDeEleventa)
            .Where(x => x.Estado == EstadoEnvioEleventa.Pendiente || x.Estado == EstadoEnvioEleventa.PorRevisar || x.Estado == EstadoEnvioEleventa.Descartada
                || vistos.Contains(x.Id))
            .Select(x => new
            {
                x.Id, x.Estado, x.Intentos,
                // La devolución de un ticket de eleventa (la ida) movió el kardex con su propio documento.
                Documento = x.Tipo == TipoEnvioEleventa.Venta ? x.VentaId : x.Tipo == TipoEnvioEleventa.DevolucionDeEleventa ? x.DevolucionDeEleventaId : x.DevolucionId,
            })
            .ToListAsync(ct);
        var bandeja = new Bandeja([], []);
        await AjustesDeConteosAsync(db, bandeja, mandados, rechazados, ct);
        await RecepcionesAsync(db, bandeja, mandados, rechazados, ct);
        await AperturasDePaqueteAsync(db, bandeja, mandados, rechazados, ct);
        await ExistenciasInicialesAsync(db, bandeja, mandados, rechazados, ct);
        if (envios.Count == 0)
            return bandeja;

        var enCamino = envios.Where(x => mandados.Contains(x.Id)
                || x.Estado == EstadoEnvioEleventa.Pendiente && x.Intentos > 0 && !rechazados.Contains(x.Id))
            .Select(x => x.Documento).ToHashSet();
        var documentos = envios.Where(x => x.Documento is not null).Select(x => x.Documento!.Value).Distinct().ToList();
        var movimientos = await db.MovimientosInventario.AsNoTracking()
            .Where(m => m.SucursalId == sucursalId
                && (m.DocumentoTipo == nameof(Venta) || m.DocumentoTipo == nameof(Devolucion) || m.DocumentoTipo == nameof(DevolucionDeEleventa))
                && m.DocumentoId != null && documentos.Contains(m.DocumentoId.Value))
            .Select(m => new { m.DocumentoId, m.VarianteId, m.Cantidad })
            .ToListAsync(ct);
        foreach (var m in movimientos)
        {
            if (enCamino.Contains(m.DocumentoId))
                bandeja.EnCamino.Add(m.VarianteId);
            else
                bandeja.SinLlegar[m.VarianteId] = bandeja.SinLlegar.GetValueOrDefault(m.VarianteId) + m.Cantidad;
        }
        foreach (var retenida in retenidas)
        {
            var deAqui = movimientos.Where(m => m.DocumentoId is { } documento && retenida.Esperan.Contains(documento) && !enCamino.Contains(documento))
                .GroupBy(m => m.VarianteId).Select(g => (Variante: g.Key, Cantidad: g.Aggregate(Cantidad.Cero, (suma, m) => suma + m.Cantidad)));
            foreach (var (variante, aqui) in deAqui.Where(x => x.Cantidad.EsPositiva))
            {
                var alla = retenida.Todo ? aqui : retenida.Retenido.GetValueOrDefault(variante, Cantidad.Cero);
                var cubierto = alla < aqui ? alla : aqui;
                if (cubierto.EsPositiva)
                    bandeja.SinLlegar[variante] = bandeja.SinLlegar.GetValueOrDefault(variante) - cubierto;
            }
        }
        return bandeja;
    }

    /// <summary>
    /// Las diferencias de los conteos del celular que van a eleventa como ajuste (<see cref="ConteosParaEleventa"/>, 2026-11-27): al
    /// aceptar el conteo la existencia de aquí ya tomó la diferencia, así que mientras su ajuste siga pendiente cuenta como «lo que
    /// esta caja movió y allá todavía no está», igual que una venta. Cuando llega, eleventa ya trae la existencia nueva y no hay
    /// diferencia; mientras va en camino y no se sabe si entró, esa existencia no se ajusta. El que quedó por revisar no cuenta: su
    /// diferencia ya se regresó aquí (<see cref="ConteosParaEleventa.AlQuedarAsync"/>) y la existencia vuelve a seguir a eleventa.
    /// </summary>
    private static async Task AjustesDeConteosAsync(PosDbContext db, Bandeja bandeja, IReadOnlySet<Guid> mandados, IReadOnlySet<Guid> rechazados,
        CancellationToken ct)
    {
        var vistos = mandados.ToList();
        var ajustes = await (from x in db.EnviosAEleventa.AsNoTracking()
                             join r in db.ConteosDelCelularRenglones.AsNoTracking() on x.ConteoRenglonId equals r.Id
                             where x.Tipo == TipoEnvioEleventa.AjusteDeConteo && (x.Estado == EstadoEnvioEleventa.Pendiente || vistos.Contains(x.Id))
                             select new { x.Id, x.Estado, x.Intentos, r.VarianteId, r.Aceptado, r.Desde, r.Sistema }).ToListAsync(ct);
        foreach (var a in ajustes)
        {
            if (mandados.Contains(a.Id) || a.Intentos > 0 && !rechazados.Contains(a.Id))
                bandeja.EnCamino.Add(a.VarianteId);
            else if (a.Aceptado + a.Desde - a.Sistema is { } diferencia)
                bandeja.SinLlegar[a.VarianteId] = bandeja.SinLlegar.GetValueOrDefault(a.VarianteId) + diferencia;
        }
    }

    /// <summary>
    /// Lo recibido aquí con el interruptor con eleventa prendido (<see cref="RecepcionesParaEleventa"/>, recibir-mercancia-con-eleventa.md, R2): al
    /// recibir, la existencia de aquí ya subió, así que mientras su recepción siga pendiente cuenta como «lo que esta caja movió y allá todavía no
    /// está», igual que una venta (con el signo contrario). Cuando llega, eleventa ya trae la existencia nueva y no hay diferencia; mientras va en
    /// camino y no se sabe si entró, esa existencia no se ajusta. A diferencia de un conteo, la que quedó por revisar <b>sigue contando</b>: la
    /// mercancía ya está en el anaquel y la existencia de aquí no regresa, hasta que alguien decide («Ya la capturé en eleventa» o «No va a
    /// eleventa»: entonces sigue a eleventa). Lo que se quitó de la recepción se queda solo aquí.
    /// </summary>
    private static async Task RecepcionesAsync(PosDbContext db, Bandeja bandeja, IReadOnlySet<Guid> mandados, IReadOnlySet<Guid> rechazados,
        CancellationToken ct)
    {
        var vistos = mandados.ToList();
        var recibidos = await (from x in db.EnviosAEleventa.AsNoTracking()
                               join r in db.RecepcionesEnEleventa.AsNoTracking() on x.Id equals r.EnvioId
                               where x.Tipo == TipoEnvioEleventa.Recepcion && r.QuitadoUtc == null
                                   && (x.Estado == EstadoEnvioEleventa.Pendiente || x.Estado == EstadoEnvioEleventa.PorRevisar || vistos.Contains(x.Id))
                               select new { x.Id, x.Estado, x.Intentos, r.VarianteId, r.Cantidad }).ToListAsync(ct);
        foreach (var r in recibidos)
        {
            if (mandados.Contains(r.Id) || r.Estado == EstadoEnvioEleventa.Pendiente && r.Intentos > 0 && !rechazados.Contains(r.Id))
                bandeja.EnCamino.Add(r.VarianteId);
            else
                bandeja.SinLlegar[r.VarianteId] = bandeja.SinLlegar.GetValueOrDefault(r.VarianteId) + r.Cantidad;
        }
    }

    /// <summary>
    /// Las aperturas de paquete hechas en el POS con el interruptor con eleventa prendido (<see cref="AperturasParaEleventa"/>,
    /// terminar el puente, sección 4; M3): mientras está pendiente o por revisar, la lectura la cuenta en las dos variantes
    /// (baja el paquete y suben las piezas). Si no lo contara, regresaría el paquete y quitaría las piezas.
    /// </summary>
    private static async Task AperturasDePaqueteAsync(PosDbContext db, Bandeja bandeja, IReadOnlySet<Guid> mandados, IReadOnlySet<Guid> rechazados,
        CancellationToken ct)
    {
        var vistos = mandados.ToList();
        var aperturas = await (from x in db.EnviosAEleventa.AsNoTracking()
                               join a in db.AperturasEnEleventa.AsNoTracking() on x.Id equals a.EnvioId
                               where x.Tipo == TipoEnvioEleventa.AperturaDePaquete
                                   && (x.Estado == EstadoEnvioEleventa.Pendiente || x.Estado == EstadoEnvioEleventa.PorRevisar || vistos.Contains(x.Id))
                               select new { x.Id, x.Estado, x.Intentos, a.OrigenId, a.DestinoId, a.CantidadOrigen, a.CantidadDestino }).ToListAsync(ct);
        foreach (var a in aperturas)
        {
            if (mandados.Contains(a.Id) || a.Estado == EstadoEnvioEleventa.Pendiente && a.Intentos > 0 && !rechazados.Contains(a.Id))
            {
                bandeja.EnCamino.Add(a.OrigenId);
                bandeja.EnCamino.Add(a.DestinoId);
            }
            else
            {
                bandeja.SinLlegar[a.OrigenId] = bandeja.SinLlegar.GetValueOrDefault(a.OrigenId) - a.CantidadOrigen;
                bandeja.SinLlegar[a.DestinoId] = bandeja.SinLlegar.GetValueOrDefault(a.DestinoId) + a.CantidadDestino;
            }
        }
    }

    /// <summary>
    /// Lo que todavía no llega a eleventa de una variante (con signo): usa la misma <see cref="BandejaAsync"/> que la lectura, para que
    /// la existencia inicial de un alta deje a la lectura siguiente sin nada que mover (terminar el puente, sección 3.4, M1).
    /// </summary>
    public static async Task<Cantidad> SinLlegarDeAsync(PosDbContext db, Guid varianteId, CancellationToken ct = default)
    {
        if (await IdentidadDeLaInstalacion.SucursalAsync(db, ct) is not { } sucursalId)
            return Cantidad.Cero;
        var bandeja = await BandejaAsync(db, sucursalId, new HashSet<Guid>(), new HashSet<Guid>(), [], ct);
        return bandeja.SinLlegar.GetValueOrDefault(varianteId);
    }

    /// <summary>
    /// Las existencias iniciales encoladas tras un alta que insertó de verdad (<see cref="ExistenciasInicialesParaEleventa"/>,
    /// terminar el puente, sección 3.4): mientras está pendiente o por revisar, la lectura la cuenta como cualquier envío que no ha llegado.
    /// </summary>
    private static async Task ExistenciasInicialesAsync(PosDbContext db, Bandeja bandeja, IReadOnlySet<Guid> mandados, IReadOnlySet<Guid> rechazados,
        CancellationToken ct)
    {
        var vistos = mandados.ToList();
        var iniciales = await (from x in db.EnviosAEleventa.AsNoTracking()
                               join i in db.ExistenciasInicialesEnEleventa.AsNoTracking() on x.Id equals i.EnvioId
                               where x.Tipo == TipoEnvioEleventa.ExistenciaInicial
                                   && (x.Estado == EstadoEnvioEleventa.Pendiente || x.Estado == EstadoEnvioEleventa.PorRevisar || vistos.Contains(x.Id))
                               select new { x.Id, x.Estado, x.Intentos, i.VarianteId, i.Cantidad }).ToListAsync(ct);
        foreach (var i in iniciales)
        {
            if (mandados.Contains(i.Id) || i.Estado == EstadoEnvioEleventa.Pendiente && i.Intentos > 0 && !rechazados.Contains(i.Id))
                bandeja.EnCamino.Add(i.VarianteId);
            else
                bandeja.SinLlegar[i.VarianteId] = bandeja.SinLlegar.GetValueOrDefault(i.VarianteId) + i.Cantidad;
        }
    }
}
