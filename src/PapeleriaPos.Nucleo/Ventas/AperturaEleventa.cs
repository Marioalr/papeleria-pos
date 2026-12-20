using PapeleriaPos.Nucleo.Inventario;

namespace PapeleriaPos.Nucleo.Ventas;

/// <summary>
/// La apertura de un paquete en el POS que va a eleventa (terminar el puente, docs/propuestas/puente-terminacion.md, sección 4; PR 4):
/// sus dos variantes, sus cantidades, sus productos de eleventa (si ya están allá), la marca que no cambia al reintentar y los dos
/// <c>INVENTARIO_AJUSTES.ID</c> que escribió el puente (uno negativo del paquete y otro positivo de las piezas, en una sola transacción).
/// Tabla propia, fuera de <see cref="AperturaPaquete"/>, porque esa viaja al central y esto es la cola del puente y el emparejado con
/// el eleventa de esta sucursal (catálogo único, decisión 6).
/// </summary>
public class AperturaEleventa
{
    public Guid Id { get; set; } = Ids.Nuevo();
    public Guid EnvioId { get; set; }
    public Guid OrigenId { get; set; }
    public Guid DestinoId { get; set; }

    /// <summary><c>PRODUCTOS.ID</c> en eleventa del paquete; vacío mientras espera su alta.</summary>
    public int? ProductoOrigenEleventa { get; set; }

    /// <summary><c>PRODUCTOS.ID</c> en eleventa de la pieza; vacío mientras espera su alta.</summary>
    public int? ProductoDestinoEleventa { get; set; }

    /// <summary>Cuántos paquetes se abrieron (positivo; en eleventa baja con este número).</summary>
    public Cantidad CantidadOrigen { get; set; }

    /// <summary>Cuántas piezas entraron (positivo; en eleventa sube con este número).</summary>
    public Cantidad CantidadDestino { get; set; }

    /// <summary>
    /// La hora al segundo (UTC) que va como <c>CUANDO_FUE</c> en los dos ajustes de eleventa (en hora local): se fija al abrir y se repite
    /// igual en cada reintento.
    /// </summary>
    public DateTime MarcaUtc { get; set; }

    /// <summary><c>INVENTARIO_AJUSTES.ID</c> del ajuste negativo (paquete), una vez enviado.</summary>
    public int? AjusteOrigenEleventa { get; set; }

    /// <summary><c>INVENTARIO_AJUSTES.ID</c> del ajuste positivo (piezas), una vez enviado.</summary>
    public int? AjusteDestinoEleventa { get; set; }
}
