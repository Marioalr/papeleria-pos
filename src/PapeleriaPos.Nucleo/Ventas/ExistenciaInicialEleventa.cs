namespace PapeleriaPos.Nucleo.Ventas;

/// <summary>
/// La existencia inicial que se le manda a eleventa justo después de un alta que insertó de verdad (terminar el puente,
/// docs/propuestas/puente-terminacion.md, sección 3.4, G1/M1/M2; PR 5): el alta deja el producto en 0 allá y en la misma
/// transacción del POS en que se guarda el emparejado se encola este envío (un ajuste relativo, guardado como «del POS» para
/// que los conteos del celular no lo tomen por ajuste a mano).
/// Tabla propia en <c>NoViajan</c>: es la cola del puente y el emparejado con el eleventa de esta sucursal.
/// </summary>
public class ExistenciaInicialEleventa
{
    public Guid Id { get; set; } = Ids.Nuevo();
    public Guid EnvioId { get; set; }
    public Guid VarianteId { get; set; }

    /// <summary><c>PRODUCTOS.ID</c> en eleventa del producto recién dado de alta.</summary>
    public int ProductoEleventa { get; set; }

    /// <summary>Cuánto se le suma a eleventa (siempre positiva; si daba 0 o menos no se encola).</summary>
    public Cantidad Cantidad { get; set; }

    /// <summary>La hora al segundo (UTC) que va como <c>CUANDO_FUE</c> en el ajuste de eleventa (en hora local): fija en cada reintento.</summary>
    public DateTime MarcaUtc { get; set; }

    /// <summary><c>INVENTARIO_AJUSTES.ID</c> del ajuste, una vez enviado.</summary>
    public int? AjusteEleventa { get; set; }
}
