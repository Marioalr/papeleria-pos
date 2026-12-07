using PapeleriaPos.Datos.Importacion;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Historico;
using PapeleriaPos.Nucleo.Importacion;

namespace PapeleriaPos.Eleventa.Importacion;

/// <summary>Lo importado y lo que hubo que interpretar o dejar fuera, para revisarlo.</summary>
public sealed class ResultadoImportacion : LoteDeDatos
{
    /// <summary>Texto del aviso → cuántas veces pasó.</summary>
    public SortedDictionary<string, int> Avisos { get; } = new(StringComparer.Ordinal);

    public void Avisar(string aviso, int veces = 1) => Avisos[aviso] = Avisos.GetValueOrDefault(aviso) + veces;
}

/// <summary>
/// Lo de eleventa que entra al historial de ventas, igual para una base nueva (<c>ImportadorEleventa</c>, en las herramientas) que
/// para la importación final (<see cref="ImportacionFinal"/>): cada ticket cobrado como venta del historial, los artículos comunes,
/// el producto inactivo de lo vendido con algo que la base no tiene y los mapeos. No lee la base: recibe las filas.
/// </summary>
public static class VentasDeEleventa
{
    public const string Origen = "eleventa";

    /// <summary>El Id de origen de lo vendido con un código que ya no está en el catálogo de eleventa: «codigo:» y el código.</summary>
    public const string IdPorCodigo = "codigo:";

    /// <summary>
    /// El Id de origen del producto donde va todo lo vendido en eleventa como artículo común (2026-10-24): uno solo, inactivo. Cada
    /// común de eleventa tiene su propio código (COMUN-…), y antes cada uno se volvía un producto.
    /// </summary>
    public const string IdArticuloComun = "comun";

    /// <summary>El nombre del producto de los artículos comunes de eleventa (<see cref="IdArticuloComun"/>).</summary>
    public const string ArticuloComun = "Artículo común de eleventa";

    public const string AvisoTicketAbierto = "Ticket sin terminar (sin fecha de venta): no se importó";
    public const string AvisoCodigoInexistente = "Vendido con un código que ya no existe en el catálogo: se creó como producto inactivo";
    public const string AvisoLineaSinCantidad = "Línea con cantidad cero o negativa: no se importó";

    /// <summary>
    /// Un ticket cobrado cuyo total no es la suma de sus artículos (una versión vieja de eleventa, o una línea sin cantidad que
    /// no se importó): la venta neta de los reportes lleva su total, y la diferencia sale aparte, «Sin desglose», en las ventas
    /// por departamento (revisión del PR #131, 2026-10-22).
    /// </summary>
    public const string AvisoTotalSinDesglose =
        "Ticket cuyo total no es la suma de sus artículos: en los reportes la diferencia sale como «Sin desglose»";

    /// <summary>Cómo empieza el código con que eleventa guarda un artículo común: «COMUN-», un número al azar y un contador.</summary>
    public const string PrefijoComun = "COMUN-";

    /// <summary>
    /// Un ticket cobrado de eleventa como venta del historial: su total (eleventa ya le bajó lo devuelto) y, de cada línea, la
    /// cantidad, el precio, el importe, el costo y si es un artículo común. Lo mismo para una base nueva que en la importación
    /// final (<see cref="ImportacionFinal"/>). Si el total de un ticket que no se canceló no es la suma de sus líneas, lo avisa
    /// (<see cref="AvisoTotalSinDesglose"/>).
    /// </summary>
    /// <param name="variante">La variante de cada línea (por su código); no se pide para las líneas sin cantidad.</param>
    /// <param name="esComun">Si una línea es un artículo común de eleventa (<see cref="Comunes"/>).</param>
    /// <param name="id">El de la venta que reemplaza, si ya estaba en el historial; si no, uno nuevo.</param>
    public static VentaHistorica Venta(
        FilaTicket t, IEnumerable<FilaLinea> lineas, Guid sucursalId, Func<FilaLinea, Guid> variante, Func<FilaLinea, bool> esComun, Action<string> avisar,
        Guid? id = null)
    {
        var venta = new VentaHistorica
        {
            SucursalId = sucursalId,
            FechaUtc = HoraMexico.AUtc(t.VendidoEn ?? throw new ArgumentException("El ticket no se ha cobrado.", nameof(t))),
            FolioOrigen = (t.Folio ?? t.Id).ToString(),
            TotalCentavos = Centavos(t.Total),
            Cancelada = t.Cancelado,
        };
        if (id is { } propio)
            venta.Id = propio;

        foreach (var l in lineas)
        {
            var cantidad = CantidadDe(l.Cantidad);
            if (!cantidad.EsPositiva)
            {
                avisar(AvisoLineaSinCantidad);
                continue;
            }

            // En las líneas viejas, el precio de PRECIO_USADO (FilaLinea.Precio).
            var importe = Centavos(l.Importe);
            venta.Lineas.Add(new VentaHistoricaLinea
            {
                VentaHistoricaId = venta.Id,
                VarianteId = variante(l),
                Cantidad = cantidad,
                PrecioCentavos = Centavos(l.Precio),
                ImporteCentavos = importe,
                CostoCentavos = importe - Centavos(l.Ganancia * l.Cantidad),
                EsArticuloComun = esComun(l),
            });
        }
        if (!venta.Cancelada && venta.TotalCentavos != venta.Lineas.Sum(l => l.ImporteCentavos))
            avisar(AvisoTotalSinDesglose);
        return venta;
    }

    /// <summary>
    /// Si una línea de eleventa es un artículo común: su código empieza con <see cref="PrefijoComun"/> o, con un código que no
    /// es de ningún producto de eleventa, va en el departamento de los comunes («Productos Comunes»,
    /// <see cref="EnvioEleventa.DepartamentoComunes"/>). Un producto del catálogo en ese departamento sigue siendo producto.
    /// </summary>
    public static Func<FilaLinea, bool> Comunes(DatosEleventa e)
    {
        var deComunes = e.Departamentos.Where(d => ReglasEleventa.EsDeComunes(d.Nombre)).Select(d => d.Id).ToHashSet();
        var delCatalogo = e.Productos.Select(p => p.Codigo.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return l => l.Codigo.Trim().StartsWith(PrefijoComun, StringComparison.OrdinalIgnoreCase)
            || (l.DepartamentoId is { } departamento && deComunes.Contains(departamento) && !delCatalogo.Contains(l.Codigo.Trim()));
    }

    public static Variante CrearProducto(
        ResultadoImportacion r, string nombre, Departamento departamento, UnidadBase unidad, bool activo, string? codigo, string idOrigen)
    {
        var producto = new Producto { Nombre = nombre, DepartamentoId = departamento.Id, Activo = activo };
        var variante = new Variante { ProductoId = producto.Id, UnidadBase = unidad, Activa = activo };
        var presentacion = new Presentacion
        {
            VarianteId = variante.Id,
            Nombre = ReglasEleventa.NombreDeLaPresentacion(unidad),
            Factor = Cantidad.Unidades(1),
            EsBase = true,
        };
        r.Productos.Add(producto);
        r.Variantes.Add(variante);
        r.Presentaciones.Add(presentacion);
        if (!string.IsNullOrEmpty(codigo))
            r.Codigos.Add(new CodigoBarras { Codigo = codigo, PresentacionId = presentacion.Id, Origen = CodigoBarras.OrigenDe(codigo) });
        Mapear(r, nameof(Producto), idOrigen, producto.Id);
        Mapear(r, nameof(Variante), idOrigen, variante.Id);
        return variante;
    }

    private static long Centavos(double pesos) => ReglasEleventa.Centavos(pesos);

    /// <summary>Toda cantidad de eleventa (la existencia, lo vendido, las promociones, el mínimo) con la misma conversión.</summary>
    private static Cantidad CantidadDe(double cantidad) => ReglasEleventa.CantidadDe(cantidad);

    public static void Mapear(ResultadoImportacion r, string entidad, string idOrigen, Guid idNuevo) =>
        r.Mapeos.Add(new MapeoImportacion { Origen = Origen, Entidad = entidad, IdOrigen = idOrigen, IdNuevo = idNuevo });
}
