namespace PapeleriaPos.Nucleo.Ventas;

/// <summary>
/// Un producto de una recepción que va a eleventa (<see cref="TipoEnvioEleventa.Recepcion"/>; docs/propuestas/recibir-mercancia-con-eleventa.md,
/// R2): lo que llegó de una variante, fijado al recibirlo, con la marca de la recepción y el recibo que le dio eleventa. Es la cola del puente y
/// su emparejado con el eleventa de esta sucursal: no viaja al central. Solo sirve para convivir con eleventa: se quita al dejarlo.
/// </summary>
public class RecepcionEleventaRenglon
{
    public Guid Id { get; set; } = Ids.Nuevo();

    /// <summary>El envío de la bandeja (la recepción): todos sus renglones entran juntos o ninguno.</summary>
    public Guid EnvioId { get; set; }

    public Guid VarianteId { get; set; }

    /// <summary>
    /// El <c>PRODUCTOS.ID</c> de eleventa. Vacío mientras el alta de un producto nuevo espera en la bandeja (el POS manda en el catálogo):
    /// la recepción espera a que entre.
    /// </summary>
    public int? ProductoEleventa { get; set; }

    /// <summary>Lo que llegó, en la unidad base de la variante (la del producto de eleventa).</summary>
    public Cantidad Cantidad { get; set; }

    /// <summary>Lo que vale lo que llegó, como entró al kardex de aquí: el costo de la nota (o el último, si no venía en ella).</summary>
    public long CostoCentavos { get; set; }

    /// <summary>
    /// Si alguien capturó ese costo (la nota, la factura, o quien agregó y ve los costos). Si no (va al costo de ahora del POS), a eleventa no se le
    /// manda: lo recibido entra al costo que eleventa ya tiene y su <c>PCOSTO</c> no cambia (revisión de #305).
    /// </summary>
    public bool CostoCapturado { get; set; } = true;

    /// <summary>
    /// La hora de la recepción en eleventa (<c>RECIBIDO_EN</c>), al segundo: la misma en todos los renglones de la recepción. Se fija una sola vez,
    /// al recibir; ninguna otra recepción del POS lleva la misma (va un segundo después de la última). Con el producto y la cantidad dice si
    /// ya entró.
    /// </summary>
    public DateTime MarcaUtc { get; set; }

    /// <summary>El <c>INVENTARIO_RECIBOS.ID</c> que le dio eleventa (su folio). Vacío hasta que entra.</summary>
    public int? ReciboEleventa { get; set; }

    /// <summary>
    /// Eleventa no lo tomó porque ya no tiene el producto (lo borró, o nunca lo tuvo): solo este renglón se puede quitar de la recepción. Se
    /// anota cuando eleventa la rechaza por eso y se borra si la vuelve a tomar.
    /// </summary>
    public bool NoEstaEnEleventa { get; set; }

    /// <summary>
    /// Se quitó de la recepción (eleventa ya no tiene el producto): no va a eleventa y se queda solo en el POS. Quién y por qué, también en la
    /// bitácora.
    /// </summary>
    public DateTime? QuitadoUtc { get; set; }

    public Guid? QuitoId { get; set; }
}
