using PapeleriaPos.Nucleo.Control;
using PapeleriaPos.Nucleo.Inventario;

namespace PapeleriaPos.Nucleo.Contratos;

// ── Las pantallas de atrás con lista y detalle (entrega 8) ───────────────────
// Productos, Inventario y Clientes ya no son ventanas encima de la venta: son páginas, como en el prototipo. Lo que
// necesitan y no había: la lista de Productos que abre llena, los últimos movimientos de un producto y lo pendiente de
// cada tarea del inventario. Solo leen.

/// <summary>Los filtros de la lista de Productos, como en el prototipo.</summary>
public enum FiltroProductos
{
    Todos,

    /// <summary>Lo que un cajero dio de alta desde la caja y falta completar.</summary>
    PorCompletar,

    /// <summary>Lo que lleva inventario y está en su mínimo o debajo (<see cref="PocaExistencia"/>).</summary>
    PocaExistencia,

    /// <summary>Lo que deja menos que el margen mínimo (el de su departamento o el general): solo con «Ver costos, utilidad y margen».</summary>
    MargenBajo,
}

/// <summary>
/// Cuándo queda poca existencia: «Poca existencia» en Productos (F3) y «Bajos en inventario» en Inventario (F4). Con su
/// mínimo de inventario o menos, el que se le pone en su ficha, como en eleventa (2026-10-17); sin él, con
/// <see cref="Hasta"/> o menos, la misma cuenta con que la venta dice «Quedan 2». El sugerido calcula aparte el suyo con lo
/// que se vende (es caro para una lista).
/// </summary>
public static class PocaExistencia
{
    /// <summary>Sin un mínimo propio: con esto o menos.</summary>
    public const int Hasta = 3;

    /// <summary>El mínimo con que se revisa: el propio o, sin él, <see cref="Hasta"/>.</summary>
    public static Cantidad Minimo(Cantidad? propio) => propio ?? Cantidad.Piezas(Hasta);

    /// <summary>Si está en su mínimo o debajo (también lo que quedó en negativo).</summary>
    public static bool Es(Cantidad existencia, Cantidad? minimoPropio) => existencia <= Minimo(minimoPropio);
}

/// <summary>Un renglón de la lista de Productos: lo de su primera variante (las activas primero, por nombre).</summary>
/// <param name="PrecioCentavos">El de menudeo; vacío si no tiene.</param>
/// <param name="Existencia">En la sucursal; vacía en un servicio.</param>
/// <param name="MargenCentesimas">Solo para quien ve la utilidad, y si se sabe su costo (hay existencia).</param>
/// <param name="MargenMinimoCentesimas">El de su departamento o el general, junto con el margen.</param>
/// <param name="Minimo">
/// El mínimo de inventario propio de su primera variante, en unidades; vacío: no tiene (cuenta <see cref="PocaExistencia.Hasta"/>).
/// Vacío también en un servicio de antes.
/// </param>
public sealed record ProductoEnListaDto(
    Guid ProductoId, string Nombre, string? Marca, string Departamento, int Variantes, string? Codigo, long? PrecioCentavos, decimal? Existencia,
    bool Servicio, bool Activo, bool PorCompletar, int? MargenCentesimas = null, int? MargenMinimoCentesimas = null, decimal? Minimo = null);

/// <summary>La lista de Productos: los primeros, con cuántos hay en total.</summary>
/// <param name="Total">Cuántos hay con esa búsqueda y ese filtro.</param>
/// <param name="PorCompletar">Cuántos faltan completar en todo el catálogo (para su filtro).</param>
/// <param name="PorLoMasVendido">Van primero los más vendidos en 90 días; si no hay ventas, por nombre.</param>
public sealed record ListaProductosDto(IReadOnlyList<ProductoEnListaDto> Productos, int Total, int PorCompletar, bool PorLoMasVendido);

/// <summary>Un movimiento del kardex de un producto, como se lee en su detalle: «Venta A-000123», con lo que quedó.</summary>
/// <param name="Cantidad">Con signo, en unidad base: + entra, − sale.</param>
/// <param name="Existencia">Lo que quedó después de ese movimiento.</param>
/// <param name="Documento">El folio o lo que lo distingue («A-000123», «C-000041 · Proveedor», «del día»); vacío si no hay.</param>
public sealed record MovimientoProductoDto(DateTime FechaLocal, TipoMovimiento Tipo, decimal Cantidad, decimal Existencia, string? Documento, string? Motivo);

/// <summary>Lo pendiente de las tareas del inventario, para sus tarjetas: solo cuentas, que se leen rápido.</summary>
/// <param name="ComprasContando">Compras que alguien está recibiendo (contando a ciegas).</param>
/// <param name="ComprasSinNota">Compras contadas a las que les falta la nota del proveedor.</param>
/// <param name="OrdenesAbiertas">Órdenes de compra abiertas: armándose o pedidas.</param>
/// <param name="OrdenesEnCamino">De esas, las que ya llevan productos: lo que se espera que llegue.</param>
/// <param name="ConteosCompletosAbiertos">Departamentos que se están contando completos.</param>
/// <param name="BajosEnInventario">
/// Lo que está en su mínimo o debajo (<see cref="PocaExistencia"/>): lo de «Bajos en inventario». Cero en un servicio de antes.
/// </param>
public sealed record PendientesInventarioDto(
    int ComprasContando, int ComprasSinNota, int OrdenesAbiertas, int OrdenesEnCamino, int ConteosCompletosAbiertos, int BajosEnInventario = 0,
    int FacturasPorRecibir = 0);

/// <summary>
/// Productos e Inventario en el piloto con eleventa, con su lectura prendida (decisión del dueño, 2026-10-10: las altas y
/// los precios, en eleventa): lo que dicen esas páginas. Vacíos: fuera del piloto, todo se hace aquí.
/// </summary>
/// <param name="Productos">De los productos de eleventa, lo que pone la lectura no se cambia aquí (la ficha dice qué).</param>
/// <param name="Inventario">Las tareas que mueven existencias no se ofrecen: el inventario se lleva en eleventa.</param>
/// <param name="SeRecibeAqui">
/// Con la lectura prendida, si las tres formas de recibir (agregar inventario, a ciegas y con factura) se hacen aquí: «Recibir mercancía en el
/// POS» prendido y el puente escribiendo (docs/propuestas/recibir-mercancia-con-eleventa.md, R2). Lo demás que mueve existencias sigue cerrado.
/// </param>
public sealed record TrastiendaEnElPilotoDto(string? Productos, string? Inventario, bool SeRecibeAqui = false);

/// <summary>
/// «Quién manda en el catálogo» de la sucursal (central-catalogo-unico.md, decisión 2): solo en el piloto con eleventa (su lectura).
/// </summary>
/// <param name="ElPosManda">Prendido: el catálogo se edita aquí y el puente lo escribe en eleventa. Apagado: manda eleventa.</param>
/// <param name="PuenteEscribe">Si esta caja le escribe a eleventa: sin eso, lo de aquí no llegaría allá y no se puede prender.</param>
/// <param name="OpcionDeLaPc">La opción de esta PC (<c>Eleventa:CatalogoDesdeElPos</c>, apagada de fábrica): sin ella el renglón no se ve.</param>
/// <param name="Faltan">Lo que todavía falta para poder prenderlo; vacío, nada.</param>
/// <param name="PorMandar">
/// Los cambios del catálogo que no llegaron a eleventa (en la bandeja, por revisar o sin ponerse todavía): al apagarlo se pierden.
/// </param>
/// <param name="ProductosNuevos">Los productos dados de alta aquí que eleventa no tiene: al apagarlo se quedan solo en el POS.</param>
public sealed record QuienMandaEnElCatalogoDto(bool EnElPiloto, bool ElPosManda, bool PuenteEscribe, bool OpcionDeLaPc = false,
    IReadOnlyList<string>? Faltan = null, int PorMandar = 0, int ProductosNuevos = 0);

/// <summary>Lo que se dice al prender «el POS manda en el catálogo» (la advertencia del dueño, 2026-11-30: el riesgo es de quien lo prende).</summary>
public static class AdvertenciaDelCatalogo
{
    /// <summary>
    /// La advertencia del dueño al prenderlo. Desde terminar el puente (PR 2) dice lo que de verdad pasa: el precio y la baja el POS los vuelve
    /// a poner (la lectura los regresa a la bandeja), y un nombre o un departamento cambiado allá ya no se pisa: se queda distinto.
    /// </summary>
    public const string Texto =
        "Mientras esté encendido, en eleventa no se modifican productos, precios ni departamentos ni se recibe mercancía. Si allá se cambia el "
        + "precio o la baja, el POS le vuelve a poner lo suyo; un nombre o un departamento cambiado allá se queda distinto. "
        + "Si alguien lo hace en eleventa, el riesgo es de quien lo enciende.";

    /// <summary>
    /// Lo que pasa al prenderlo, en lugar de las cuentas de «la primera vez» del ensayo en seco: desde terminar el puente (PR 2) prenderlo ya no
    /// da de alta lo que solo está aquí ni manda todo; la lectura regresa el precio y si se vende de lo que allá esté distinto (lo eliminado
    /// allá se vuelve a dar de alta), y lo que se guarde aquí baja.
    /// </summary>
    public const string AlPrender =
        "Prenderlo no da de alta en eleventa lo que solo está aquí. La lectura le regresa a eleventa el precio y si se vende de lo que allá "
        + "esté distinto (lo eliminado allá se vuelve a dar de alta), y desde ahí cada cambio que se guarde aquí baja a eleventa.";

    /// <summary>Con lo que termina el rechazo de apagarlo sin confirmar: la pantalla abre la confirmación con lo que dice el servicio.</summary>
    public const string Confirmalo = "Confírmalo para apagarlo.";

    /// <summary>
    /// Lo que pasa con lo que espera en la bandeja al apagarlo: nada se pierde, llega igual a eleventa (terminar el puente, sección 5, G2 a).
    /// «No se pierde nada: 3 cambios y 2 productos nuevos siguen en la bandeja y llegan igual a eleventa.»
    /// </summary>
    public static string AlApagar(int cambios, int nuevos)
    {
        var partes = new List<string>();
        if (cambios > 0)
            partes.Add(cambios == 1 ? "1 cambio" : $"{cambios} cambios");
        if (nuevos > 0)
            partes.Add(nuevos == 1 ? "1 producto nuevo" : $"{nuevos} productos nuevos");
        return partes.Count == 0
            ? "No se pierde nada del catálogo."
            : $"No se pierde nada: {string.Join(" y ", partes)} {(cambios + nuevos == 1 ? "sigue" : "siguen")} en la bandeja y "
              + $"{(cambios + nuevos == 1 ? "llega" : "llegan")} igual a eleventa.";
    }
}

/// <param name="AunqueSePierdan">
/// Lo manda la pantalla al confirmar que lo apaga. Ya no cambia nada: apagarlo no descarta lo que espera en la bandeja (terminar el
/// puente, G2 a). Se va con el interruptor de hoy, en el PR del interruptor temporal.
/// </param>
/// <param name="CambiosVistos">Como <paramref name="AunqueSePierdan"/>: ya no cambia nada.</param>
public sealed record SolicitudQuienMandaEnElCatalogo(Guid UsuarioId, bool ElPosManda, bool AunqueSePierdan = false, int? CambiosVistos = null,
    int? NuevosVistos = null);

/// <summary>
/// El ensayo en seco de prender «el POS manda en el catálogo»: lo que cambiaría en eleventa la primera vez, leído en vivo y sin escribir.
/// </summary>
/// <param name="Ejemplos">Unos renglones, para verlos: «Alta: Lápiz HB (7501234567895)», «Cambio: Goma blanca: precio $5.00 → $6.00».</param>
/// <param name="Error">Si no se pudo leer eleventa: entonces no se puede prender.</param>
/// <param name="DepartamentosBorrados">Los departamentos emparejados que se borrarían allá (sus productos, al «- Sin Departamento -»).</param>
/// <param name="DepartamentosRenombrados">Los departamentos emparejados que la primera pasada renombra allá.</param>
public sealed record EnsayoDelCatalogoDto(int Altas, int Cambios, int Bajas, int PorRevisar, int DepartamentosNuevos, IReadOnlyList<string> Ejemplos,
    string? Error = null, int DepartamentosBorrados = 0, int DepartamentosRenombrados = 0);
