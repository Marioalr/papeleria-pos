using PapeleriaPos.Nucleo.Catalogo;

namespace PapeleriaPos.Nucleo.Contratos;

// Inventario › «Recibir con factura» (dueño, 2026-11-27; docs/recibir-con-factura.md): se carga el XML de la factura del proveedor
// (el CFDI), que dice lo que debe llegar; quien recibe escribe lo que llegó de cada renglón, como al recibir un traspaso, y la
// recibe. Por dentro es una compra (Compra.ConFactura): al recibirla entra al kardex con el costo de la factura.

/// <summary>En qué va una factura que se recibe.</summary>
public enum EstadoFactura
{
    /// <summary>Se cargó: todavía no entra nada.</summary>
    PorRecibir,

    /// <summary>Quien no puede recibirla con cambios los dejó marcados: la recibe quien sí puede.</summary>
    EnRevision,

    /// <summary>Entró (en el piloto con eleventa, solo quedó el documento).</summary>
    Recibida,

    /// <summary>Se descartó sin recibirla: la misma factura se puede cargar otra vez.</summary>
    Descartada,
}

/// <summary>Las facturas de la sucursal, de lo más reciente a lo más viejo, y lo que puede quien pregunta.</summary>
/// <param name="PuedeModificar">Tiene «Recibir con factura: modificar lo que llegó»: la recibe con cambios.</param>
/// <param name="VeCostos">Tiene «Compras: la nota y los costos»: ve los importes de la factura.</param>
/// <param name="Piloto">En el piloto con eleventa: por qué no mueve las existencias aquí. Vacío fuera del piloto.</param>
public sealed record FacturasDto(IReadOnlyList<FacturaResumenDto> Facturas, bool PuedeModificar, bool VeCostos, string? Piloto);

/// <param name="Folio">El de la compra: «C-123».</param>
/// <param name="Documento">La serie y el folio de la factura: «PGF20431».</param>
/// <param name="FechaLocal">Lo último que le pasó: se cargó, se marcó, se recibió o se descartó.</param>
/// <param name="Usuario">Quién hizo eso último.</param>
/// <param name="TotalCentavos">El total de la factura; vacío para quien no ve los costos.</param>
public sealed record FacturaResumenDto(
    Guid Id, string Folio, string Proveedor, string? Documento, EstadoFactura Estado, DateTime FechaLocal, string Usuario, int Renglones, int Cambios,
    long? TotalCentavos);

/// <summary>Una factura con sus renglones.</summary>
/// <param name="Creo">Quién la cargó; <paramref name="Cerro"/>, quién la recibió o la descartó.</param>
/// <param name="Marco">Quién marcó los cambios para revisión.</param>
/// <param name="MovioExistencias">Al recibirla entró al inventario (en el piloto con eleventa, no).</param>
/// <param name="TotalCentavos">El total de la factura; vacío para quien no ve los costos.</param>
/// <param name="Avisos">Lo que conviene revisar de la lectura (un servicio que no se tomó, la suma que no cuadra, otro RFC).</param>
/// <param name="YaEstaba">Al cargarla: esa factura (su folio fiscal) ya estaba; es la que ya estaba, sin cambiarle nada.</param>
/// <param name="Cargo">El cargo del proveedor que se repartió en el costo de los productos al cargarla; vacío si no trae.</param>
public sealed record FacturaDto(
    Guid Id, string Folio, Guid ProveedorId, string Proveedor, string? Rfc, string? Documento, string? Uuid, EstadoFactura Estado, DateTime CreadoLocal,
    string Creo, DateTime? CerradoLocal, string? Cerro, DateTime? MarcadoLocal, string? Marco, bool MovioExistencias, bool PuedeModificar, bool VeCostos,
    string? Piloto, long? TotalCentavos, IReadOnlyList<string> Avisos, IReadOnlyList<FacturaRenglonDto> Renglones, bool YaEstaba = false,
    CargoRepartidoDto? Cargo = null);

/// <summary>
/// Un cargo que el proveedor agrega a su factura como un concepto aparte y que es parte del costo de la mercancía (dueño, 2026-12-03:
/// se reparte por igual entre los productos, y en las promociones no se cobra). Qué concepto es, y su porcentaje de siempre, se
/// configuran en la PC (<c>Recibir:CargosQueSeReparten</c> en servicio.json), no en el código. Al cargar la factura lo que cobra (con
/// su IVA, como el costo de los productos) se reparte entre los renglones en proporción a lo que cobra cada uno sin impuestos: a cada
/// costo le sube el mismo porcentaje. Ya va en el importe de cada renglón; no es un renglón ni entra al inventario.
/// </summary>
/// <param name="Concepto">Como lo dice la factura.</param>
/// <param name="ImporteCentavos">Lo que cobra, con su IVA; vacío para quien no ve los costos.</param>
/// <param name="Productos">Entre cuántos renglones se repartió. Cero: no se sumó nada (viene sin importe, como en una promoción).</param>
/// <param name="Porcentaje">Lo que es del costo de los productos, los dos sin impuestos, en por ciento (1.5 = 1.5 %).</param>
/// <param name="Esperado">Lo que suele ser, si se configuró: si la factura trae otro, se avisa (no detiene nada).</param>
public sealed record CargoRepartidoDto(string Concepto, long? ImporteCentavos, int Productos, decimal Porcentaje, decimal? Esperado)
{
    private static readonly System.Globalization.CultureInfo Mexico = System.Globalization.CultureInfo.GetCultureInfo("es-MX");

    /// <summary>«1.5»: el porcentaje como se muestra, a una décima.</summary>
    public static string Por(decimal porcentaje) =>
        Math.Round(porcentaje, 1, MidpointRounding.AwayFromZero).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>La línea de la pantalla: «NOMBRE DEL CARGO»: se repartieron $30.46 entre 3 productos (1.5 % de su costo)….</summary>
    public string Linea()
    {
        if (Productos == 0)
            return ImporteCentavos switch
            {
                > 0 => $"«{Concepto}» no se repartió: la factura no trae productos con importe.",
                0 => $"«{Concepto}» viene sin importe: no se sumó nada al costo de los productos.",
                _ => $"«{Concepto}»: no se sumó nada al costo de los productos.",
            };
        var entre = Productos == 1 ? "en 1 producto" : $"entre {Productos} productos";
        return ImporteCentavos is { } importe
            ? $"«{Concepto}»: se repartieron {(importe / 100m).ToString("$#,##0.00", Mexico)} {entre} ({Por(Porcentaje)} % de su costo); ya está en el importe de cada renglón."
            : $"«{Concepto}» se repartió {entre} ({Por(Porcentaje)} % de su costo).";
    }

    /// <summary>La línea y, si lo hay, el aviso del porcentaje: para la bitácora.</summary>
    public string Completo() => Aviso() is { } aviso ? $"{Linea()} {aviso}" : Linea();

    /// <summary>Si el porcentaje (a una décima) no es el que suele ser: un aviso que no detiene la recepción. Vacío si es el de siempre.</summary>
    public string? Aviso() =>
        Productos > 0 && Esperado is { } esperado && Por(Porcentaje) != Por(esperado)
            ? $"«{Concepto}» es el {Por(Porcentaje)} % del costo de los productos y suele ser el {Por(esperado)} %: revísalo con el proveedor. Ya se repartió lo que "
              + "cobra la factura; puedes recibirla."
            : null;
}

/// <param name="CodigoProveedor">La clave del proveedor (el NoIdentificacion del concepto).</param>
/// <param name="Descripcion">Como la dice la factura; en uno que no venía, el producto de aquí.</param>
/// <param name="Unidad">La unidad como la escribe la factura (Pieza, CAJA, H87).</param>
/// <param name="Cantidad">Lo que dice la factura, en su unidad; cero en uno que no venía.</param>
/// <param name="Llego">Lo que llegó, en la unidad de la factura.</param>
/// <param name="Agregado">Llegó y no venía en la factura.</param>
/// <param name="Cambio">Cambió contra la factura (otra cantidad, no venía, otro producto, emparejado a mano).</param>
/// <param name="VarianteId">Con qué producto de aquí va; vacío: sin emparejar.</param>
/// <param name="PresentacionId">En qué presentación: lo que es cada unidad de la factura (la pieza, la caja de 12).</param>
/// <param name="Producto">Como se llama aquí; vacío sin emparejar.</param>
/// <param name="Presentacion">El nombre de la presentación («Pieza», «Caja 12»).</param>
/// <param name="Factor">Cuántas de la unidad base trae cada unidad de la factura (12 en la caja de 12).</param>
/// <param name="UnidadBase">La unidad en que se cuenta el producto de aquí (piezas, metros…); pieza sin emparejar.</param>
/// <param name="Reconocido">El POS lo emparejó solo al cargarla (por la clave del proveedor, o el código de barras).</param>
/// <param name="SugerenciaVarianteId">Sin emparejar: el producto de aquí que se parece a la descripción (se ofrece, no se empareja solo).</param>
/// <param name="ImporteCentavos">Lo que cobra la factura por el renglón, con descuento e IVA; vacío para quien no ve los costos.</param>
/// <param name="Existencia">Lo que hay ahora en esta sucursal; vacío sin emparejar.</param>
/// <param name="PresentacionReconocidaId">Con qué presentación lo emparejó el POS al cargarla; vacía si no lo reconoció.</param>
public sealed record FacturaRenglonDto(
    Guid Id, string? CodigoProveedor, string Descripcion, string? Unidad, decimal Cantidad, decimal Llego, string? Nota, bool Agregado, bool Cambio,
    Guid? VarianteId, Guid? PresentacionId, string? Producto, string? Presentacion, decimal Factor, UnidadBase UnidadBase, bool Reconocido,
    Guid? SugerenciaVarianteId, Guid? SugerenciaPresentacionId, string? Sugerencia, long? ImporteCentavos, decimal? Existencia,
    Guid? PresentacionReconocidaId = null);

/// <summary>El XML de la factura que llegó con la mercancía.</summary>
/// <param name="Archivo">Cómo se llama (para la bitácora).</param>
/// <param name="ContenidoBase64">Sus bytes.</param>
public sealed record SolicitudImportarFactura(Guid UsuarioId, Guid SucursalId, string Archivo, string ContenidoBase64, Guid? CajaId = null);

/// <summary>Lo que quien recibe dice de un renglón.</summary>
/// <param name="Id">El renglón; vacío: uno que se agrega (llegó y no venía).</param>
/// <param name="VarianteId">Con qué producto de aquí va; vacío: sin emparejar.</param>
/// <param name="PresentacionId">La presentación de ese producto que es cada unidad de la factura.</param>
/// <param name="LlegoMilesimas">Lo que llegó, en la unidad de la factura; cero: no llegó (o se quita uno agregado).</param>
public sealed record RenglonDeFactura(Guid? Id, Guid? VarianteId, Guid? PresentacionId, long LlegoMilesimas, string? Nota);

/// <summary>Lo que se revisó de una factura: todos sus renglones, como quedan, y qué se hace (como en los traspasos).</summary>
/// <param name="SoloElDocumento">
/// En el piloto con eleventa y el «Interruptor con eleventa» apagado: quien recibe eligió «Solo el documento: la mercancía se captura en
/// eleventa con su F4» (terminar el puente, sección 6, respuesta 9 del dueño). Sin elegirlo, con el interruptor apagado no se recibe: la
/// pantalla pregunta.
/// </param>
public sealed record SolicitudRecibirFactura(
    Guid UsuarioId, Guid SucursalId, IReadOnlyList<RenglonDeFactura> Renglones, PasoDeRecepcion Paso, Guid? CajaId = null, bool SoloElDocumento = false);

/// <summary>De qué producto es una variante.</summary>
public sealed record ProductoDeVarianteDto(Guid ProductoId);

/// <summary>Descartar una factura que no se recibió.</summary>
public sealed record SolicitudDeFactura(Guid UsuarioId, Guid SucursalId, Guid? CajaId = null);
