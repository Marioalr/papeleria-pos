using System.Text.RegularExpressions;

namespace PapeleriaPos.Nucleo.Control;

/// <summary>
/// La bitácora sin los costos, para quien no tiene «Ver costos, utilidad y margen» (auditoría 2, A0-02; el dueño lo pidió en la compuerta, P4):
/// el monto que es un costo no se manda, y los textos que dicen un costo lo dicen sin él. Lo usan la consulta de la bitácora y «Para revisar
/// hoy». Se calcula al leer: los renglones guardados no cambian, y quien ve los costos los ve completos.
/// <para>
/// Los textos son los que escribe el servicio (cada uno en su prueba). El margen mínimo que se configura y el porcentaje de un cargo repartido
/// no son costos: se quedan, como en la pantalla de la compra.
/// </para>
/// </summary>
public static partial class CostosEnLaBitacora
{
    /// <summary>Las acciones cuyo monto en la bitácora es un costo (o sale de él): lo que costó una merma, un conteo, una compra, un traspaso…</summary>
    public static bool MontoEsCosto(AccionControlada accion) =>
        accion is AccionControlada.Merma or AccionControlada.AjustarInventario or AccionControlada.ContarInventario or AccionControlada.ConteoCompleto
            or AccionControlada.AbrirPaquete or AccionControlada.AgregarInventario or AccionControlada.Traspaso or AccionControlada.ModificarTraspaso
            or AccionControlada.CostearCompra or AccionControlada.RecibirConFactura or AccionControlada.ModificarRecepcionConFactura
            // Lo que faltó para llegar al costo: con el precio, dice el costo.
            or AccionControlada.VenderBajoCosto;

    /// <summary>Lo que dice un costo que no se enseña.</summary>
    public const string Oculto = "lo ve quien ve los costos";

    /// <summary>El texto de un renglón sin los costos que dice.</summary>
    public static string SinCostos(string detalle)
    {
        // «Costo de «Lápiz»: $3.00 → $3.50» (el catálogo).
        var texto = CostoDeUnProducto().Replace(detalle, m => $"Costo de «{m.Groups["que"].Value}»: {Oculto}");
        // «Agregó 5 «Lápiz» (había 2, quedan 7). Costo: $3.00 → $3.20» (agregar inventario).
        texto = CostoQueCambio().Replace(texto, ". Cambió su costo");
        // «Cerró la compra C-3 de «Proveedor»: 12 productos por $1,234.00» (lo que costó la compra).
        texto = TotalDeLaCompra().Replace(texto, m => m.Groups["cuantos"].Value);
        // «Flete»: se repartieron $30.46 entre 3 productos (1.5 % de su costo); ya está…» → como lo ve en la compra quien no ve los costos.
        texto = CargoRepartido().Replace(texto, m => $"» se repartió {m.Groups["entre"].Value} ({m.Groups["por"].Value} % de su costo).");
        return texto;
    }

    private const string Dinero = @"-?\$[\d,]+\.\d{2}";

    [GeneratedRegex(@"Costo de «(?<que>.*?)»: " + Dinero + "(?: → " + Dinero + ")?", RegexOptions.CultureInvariant)]
    private static partial Regex CostoDeUnProducto();

    [GeneratedRegex(@"\. Costo: (?:sin costo|" + Dinero + ") → " + Dinero, RegexOptions.CultureInvariant)]
    private static partial Regex CostoQueCambio();

    [GeneratedRegex(@"(?<cuantos>\b\d+ productos?) por " + Dinero, RegexOptions.CultureInvariant)]
    private static partial Regex TotalDeLaCompra();

    [GeneratedRegex(@"»: se repartieron " + Dinero + @" (?<entre>en 1 producto|entre \d+ productos) \((?<por>[\d.]+) % de su costo\); ya está en el importe de cada renglón\.",
        RegexOptions.CultureInvariant)]
    private static partial Regex CargoRepartido();
}
