using PapeleriaPos.Nucleo.Catalogo;

namespace PapeleriaPos.Nucleo.Ventas;

/// <summary>
/// La promoción por grupos (lleva N y paga M, el segundo a mitad) con que se cobró una línea, para devolver una parte de ella (D13 del
/// dueño, auditoría 2, A13-02). Lo que se regresa es lo cobrado de la línea menos lo que vale lo que el cliente se queda con la misma
/// promoción: si ya no completa un grupo, se queda a su precio de lista. Nunca menos de cero. Con un 3×2 de $10, devolver una de tres
/// regresa $0.00 (se devolvió la que iba gratis); otra, $10.00; la última, $10.00.
/// <list type="bullet">
/// <item>El precio de lista es el que guardó la línea al cobrar, no el de hoy. Un descuento a mano en la línea se reparte en la misma
/// proporción en que bajó.</item>
/// <item>Se calcula sobre lo acumulado: lo que vale lo devuelto hasta ahora menos lo que ya salió de la línea en dinero. Así la suma de
/// todas sus devoluciones es lo cobrado, también si una parte se devolvió antes con la regla de antes (en proporción).</item>
/// <item>El porcentaje y el precio especial son por pieza, y el mayoreo va como eleventa mientras convivan (D13): esos siguen en
/// proporción (<see cref="CalculoDevolucion.ParteDe(long, Cantidad, Cantidad, Cantidad)"/>).</item>
/// <item>La línea guarda el Id de la promoción y lo que se ahorró, no su tipo. Como una promoción se puede cambiar después, solo vale
/// la de hoy si da exactamente ese ahorro (<see cref="De"/>); si no, la devolución sale en proporción, como antes.</item>
/// </list>
/// La usan igual quien hace la devolución (<see cref="CalculoDevolucion.Armar"/>) y la ventana de devoluciones, para que el monto
/// que se autoriza cuadre.
/// </summary>
/// <param name="PrecioPorUnidadCentavos">El menudeo por cada unidad con que cuenta la promoción, como se cobró.</param>
/// <param name="UnidadesPorPresentacionMilesimas">
/// Cuántas de esas unidades trae una presentación de la línea, en milésimas: las piezas de un paquete (un paquete de 12 son 12 para el
/// 3×2, como para el mayoreo), o una si cuenta presentaciones con precio propio.
/// </param>
/// <param name="PrecioDeLaLineaCentavos">El precio de una presentación en la línea (<see cref="VentaLinea.PrecioCentavos"/>).</param>
/// <param name="ImporteSinDescuentoCentavos">Lo de la línea con la promoción y antes del descuento a mano.</param>
public sealed record PromocionPorGrupos(
    TipoPromocion Tipo, int Lleva, int Paga, long PrecioPorUnidadCentavos, long UnidadesPorPresentacionMilesimas, long PrecioDeLaLineaCentavos,
    long ImporteSinDescuentoCentavos)
{
    /// <summary>
    /// La de una línea, con lo que hoy dice su promoción (<paramref name="tipo"/>, <paramref name="lleva"/>, <paramref name="paga"/>):
    /// vacía si no es de grupos, si la línea no tiene ahorro, o si con ella no sale el ahorro que guardó la línea (la cambiaron). Prueba
    /// las dos maneras de contar del cobro (<see cref="CalculoPrecio"/>): por presentación con precio propio y por unidad base (las
    /// piezas de cada paquete). En una pieza son la misma. Si en un paquete las dos dan el ahorro guardado, no se sabe con cuál se
    /// cobró: también vacía.
    /// </summary>
    public static PromocionPorGrupos? De(VentaLinea linea, TipoPromocion tipo, int lleva, int paga)
    {
        if (tipo is not (TipoPromocion.LlevaNPagaM or TipoPromocion.SegundoAMitad) || linea.AhorroPromocionCentavos <= 0 || !linea.Cantidad.EsPositiva
            || linea.PrecioCentavos <= 0)
            return null;
        var sinDescuento = linea.ImporteSinDescuentoCentavos;
        var maneras = new List<PromocionPorGrupos>
        {
            // Por presentación: cuenta lo que dice la línea, a su precio.
            new(tipo, lleva, paga, linea.PrecioCentavos, Cantidad.Escala, linea.PrecioCentavos, sinDescuento),
        };
        // Por unidad base: cuenta las piezas que trae cada presentación, al menudeo de una pieza (si se divide exacto).
        var piezasPorMil = (Int128)linea.CantidadBase.Milesimas * Cantidad.Escala;
        if (linea.CantidadBase.EsPositiva && piezasPorMil % linea.Cantidad.Milesimas == 0
            && (long)(piezasPorMil / linea.Cantidad.Milesimas) is var unidades and > 0
            && (Int128)linea.PrecioCentavos * Cantidad.Escala % unidades == 0)
            maneras.Add(new(tipo, lleva, paga, (long)((Int128)linea.PrecioCentavos * Cantidad.Escala / unidades), unidades, linea.PrecioCentavos, sinDescuento));
        var reproducen = maneras.Where(m => m.Reproduce(linea)).Distinct().ToList();
        return reproducen.Count == 1 ? reproducen[0] : null;
    }

    /// <summary>Si con ella sale lo que guardó la línea: su ahorro y su importe antes del descuento.</summary>
    private bool Reproduce(VentaLinea linea) =>
        AhorroEn(linea.Cantidad) == linea.AhorroPromocionCentavos
        && linea.Cantidad.Importe(PrecioDeLaLineaCentavos) - linea.AhorroPromocionCentavos == ImporteSinDescuentoCentavos;

    /// <summary>Lo que ahorra en esa cantidad de presentaciones, como al cobrar: cero si no completa un grupo.</summary>
    public long AhorroEn(Cantidad cantidad)
    {
        if (!cantidad.EsPositiva)
            return 0;
        var deLaLinea = cantidad.Importe(PrecioDeLaLineaCentavos);
        var unidades = cantidad.Por(new Cantidad(UnidadesPorPresentacionMilesimas));
        var conPromocion = unidades.Importe(PrecioPorUnidadCentavos)
            - (CalculoPrecio.AhorroPorGrupos(Tipo, Lleva, Paga, PrecioPorUnidadCentavos, unidades) ?? 0);
        // Como al cobrar: solo se aplica si deja menos que la línea a su precio.
        return conPromocion > 0 && conPromocion < deLaLinea ? deLaLinea - conPromocion : 0;
    }

    /// <summary>Si en esa cantidad todavía completa al menos un grupo.</summary>
    public bool Alcanza(Cantidad cantidad) => AhorroEn(cantidad) > 0;

    /// <summary>Lo que vale esa cantidad con la promoción (o a su precio de lista, si no alcanza), con el descuento de la línea repartido.</summary>
    /// <param name="cobradoCentavos">Lo cobrado de la línea completa (<see cref="VentaLinea.ImporteCentavos"/>).</param>
    public long LoQueVale(Cantidad cantidad, long cobradoCentavos)
    {
        if (!cantidad.EsPositiva || ImporteSinDescuentoCentavos <= 0)
            return 0;
        var sinDescuento = cantidad.Importe(PrecioDeLaLineaCentavos) - AhorroEn(cantidad);
        return Redondeo.Dividir((Int128)sinDescuento * cobradoCentavos, ImporteSinDescuentoCentavos);
    }

    /// <summary>
    /// Lo que se regresa por devolver <paramref name="parte"/> de la línea, con <paramref name="antes"/> ya devuelto y
    /// <paramref name="yaDevueltoCentavos"/> ya salido de ella: lo cobrado menos lo que vale lo que se queda, menos lo que ya salió, sin pasar
    /// de lo que le queda. Lo que completa la línea es justo lo que le falta.
    /// </summary>
    public long Parte(long cobradoCentavos, Cantidad vendido, Cantidad antes, Cantidad parte, long yaDevueltoCentavos)
    {
        var queda = vendido - antes - parte;
        var acumulado = queda.EsPositiva ? Math.Clamp(cobradoCentavos - LoQueVale(queda, cobradoCentavos), 0, cobradoCentavos) : cobradoCentavos;
        return Math.Clamp(acumulado - yaDevueltoCentavos, 0, Math.Max(0, cobradoCentavos - yaDevueltoCentavos));
    }

    /// <summary>«el 3×2» o «el segundo a mitad»: la ventana de devoluciones lo dice cuando ya no alcanza.</summary>
    public string Texto => Tipo == TipoPromocion.LlevaNPagaM ? $"el {Lleva}×{Paga}" : "el segundo a mitad";
}
