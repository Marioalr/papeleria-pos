using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Clientes;
using PapeleriaPos.Nucleo.Control;

namespace PapeleriaPos.Nucleo.Ventas;

public enum EstadoVenta
{
    EnCaptura,
    /// <summary>F6: se deja para después (el cliente que regresa por algo más).</summary>
    Pendiente,
    Pagada,
    Cancelada,
}

/// <summary>Lo que la venta necesita saber de un producto del catálogo.</summary>
public sealed record ProductoEnVenta(Guid VarianteId, string Descripcion, Impuesto Impuesto, UnidadBase Unidad, bool LlevaInventario);

/// <summary>
/// Un ticket. Se arma en la caja (agregar, cambiar cantidad, quitar) y al cobrar recibe su folio. Los precios ya traen
/// IVA; el IVA solo se desglosa.
/// </summary>
public class Venta
{
    public Guid Id { get; set; } = Ids.Nuevo();
    public Guid SucursalId { get; set; }
    public Guid CajaId { get; set; }
    public Guid TurnoId { get; set; }
    public Guid CajeroId { get; set; }

    /// <summary>
    /// La letra del folio: vacía (<see cref="Folios.SinLetra"/>) en lo que registra la caja principal en línea; la de la caja secundaria
    /// en lo que cobró sin conexión; la de antes («A») en lo que ya estaba (<see cref="Folios"/>).
    /// </summary>
    public required string Serie { get; set; }

    /// <summary>Consecutivo de la serie; vacío hasta que se cobra.</summary>
    public int? Folio { get; private set; }

    public EstadoVenta Estado { get; set; } = EstadoVenta.EnCaptura;
    public DateTime CreadaUtc { get; set; }
    public DateTime? PagadaUtc { get; private set; }

    public DateTime? CanceladaUtc { get; private set; }
    public Guid? CanceladaPorId { get; private set; }
    public string? MotivoCancelacion { get; private set; }

    public long TotalCentavos { get; private set; }

    /// <summary>
    /// Lo que se cobró de más (+) o de menos (−) al redondear al peso el efectivo (fase 3, hasta el 2026-12-05). Desde entonces
    /// la mercancía se cobra exacta y es cero (<see cref="Efectivo(long)"/>); lo cobrado antes lo conserva, y su ticket, su corte,
    /// sus devoluciones y el puente lo siguen usando. El total y el IVA siempre fueron exactos: el redondeo iba aparte.
    /// </summary>
    public long RedondeoCentavos { get; private set; }

    /// <summary>Lo que pagó el cliente: el total con el redondeo del efectivo (el de antes del 2026-12-05; desde entonces, cero).</summary>
    public long TotalCobradoCentavos => TotalCentavos + RedondeoCentavos;

    /// <summary>IVA incluido en el total.</summary>
    public long IvaCentavos { get; private set; }

    public List<VentaLinea> Lineas { get; set; } = [];
    public List<Cobro> Cobros { get; set; } = [];

    /// <summary>Cobrada en una caja sin conexión, con su copia del catálogo y su propio folio.</summary>
    public bool EnContingencia { get; set; }

    /// <summary>
    /// Cuándo llegó con la bandeja, si su turno ya tenía corte Z: no entró a ese corte (que no se cambia) y queda para
    /// revisarla. Ya estaba cobrada, así que no se rechaza.
    /// </summary>
    public DateTime? FueraDeCorteUtc { get; set; }

    /// <summary>«004812» sin letra, «B-000123» con ella (<see cref="Folios.Texto(string?, int?)"/>).</summary>
    public string? FolioTexto => Folios.Texto(Serie, Folio);

    /// <summary>
    /// La nota del ticket: F4 al cobrar, como en eleventa (2026-10-22). Sale en el ticket y en sus reimpresiones, y en «Ventas
    /// del día». Vacía si no lleva (<see cref="NotaDelTicket"/>).
    /// </summary>
    public string? Nota { get; private set; }

    /// <summary>
    /// Su ticket no ha salido nunca (2026-10-22): se cobró con «Al cobrar» en «Ofrecerlo» o «No imprimirlo» y no se pidió, o
    /// no salió de la impresora y se dejó con «No imprimirlo». Su primera impresión no es una reimpresión: no pide motivo, y
    /// después de ella las demás sí. Lo de una caja sin conexión llega como impreso: ahí no se sabe si salió después, y
    /// reimprimirlo pide motivo, como siempre.
    /// </summary>
    public bool TicketSinImprimir { get; set; }

    /// <summary>
    /// Cuántas veces salió su ticket después del cobro, según la caja principal: su primera impresión (desde «Ventas del día» o
    /// con Ctrl+I) y cada reimpresión. «No imprimirlo» solo vuelve a marcar <see cref="TicketSinImprimir"/> si no salió otra
    /// después del trabajo que no salió (revisión del PR #133): si mientras tanto se reimprimió, ya salió.
    /// </summary>
    public int TicketImpresiones { get; set; }

    /// <summary>Pone (o quita, vacía) la nota del ticket, de uno o dos renglones (<see cref="NotaDelTicket.Maximo"/>).</summary>
    public void PonerNota(string? nota)
    {
        RequerirEditable();
        Nota = NotaDelTicket.Normalizar(nota);
    }

    /// <summary>
    /// Ya cobrada: su ticket salió con otro folio que el suyo (auditoría 2, A3-50). La caja dejó de esperar la respuesta del cobro en línea,
    /// que sí quedó, y la cobró con su copia y su serie. La nota lo dice al principio (<see cref="NotaDelTicket.FolioImpreso"/>), una vez,
    /// para que el folio del papel la encuentre. Regresa si la cambió.
    /// </summary>
    public bool AnotarFolioImpreso(string serie, int folio)
    {
        var aviso = NotaDelTicket.FolioImpreso(serie, folio);
        if ((Serie == serie && Folio == folio) || Nota?.StartsWith(aviso, StringComparison.Ordinal) == true)
            return false;
        Nota = NotaDelTicket.Recortada($"{aviso} {Nota}".Trim());
        return true;
    }

    /// <summary>Artículos para el ticket: piezas por cantidad; lo que se vende por metro o a granel cuenta uno por línea.</summary>
    public decimal NumeroDeArticulos => Lineas.Sum(l => l.Cantidad.EsEntera ? l.Cantidad.EnUnidades : 1);

    public bool EsEditable => Estado is EstadoVenta.EnCaptura or EstadoVenta.Pendiente;

    /// <summary>
    /// Agrega un producto. Si ya está en el ticket con la misma presentación, suma la cantidad (y puede alcanzar otra
    /// escala de mayoreo).
    /// </summary>
    public VentaLinea AgregarProducto(ProductoEnVenta producto, Presentacion presentacion, Cantidad cantidad, IReadOnlyList<Precio> precios)
    {
        RequerirEditable();
        // La línea de impresiones puede ir como ese mismo producto (IMP, en el piloto): esa no se toca, es aparte. Igual la de un servicio
        // registrado (RECIBO, 2026-12-02): vale lo que se cobró, y lo que se agrega a mano va en su propia línea.
        var existente = Lineas.FirstOrDefault(l => l.VarianteId == producto.VarianteId && l.PresentacionId == presentacion.Id && !l.EsDeImpresiones);
        if (existente is not null)
        {
            CambiarCantidad(existente, existente.Cantidad + cantidad, presentacion, precios);
            return existente;
        }

        var linea = new VentaLinea
        {
            VentaId = Id,
            VarianteId = producto.VarianteId,
            PresentacionId = presentacion.Id,
            Descripcion = producto.Descripcion,
            Impuesto = producto.Impuesto,
            Unidad = producto.Unidad,
            LlevaInventario = producto.LlevaInventario,
        };
        Lineas.Add(linea);
        try
        {
            CambiarCantidad(linea, cantidad, presentacion, precios);
        }
        catch
        {
            Lineas.Remove(linea);
            throw;
        }
        return linea;
    }

    /// <summary>Cambia la cantidad de una línea y vuelve a buscar el precio que le toca.</summary>
    public void CambiarCantidad(VentaLinea linea, Cantidad cantidad, Presentacion presentacion, IReadOnlyList<Precio> precios)
    {
        RequerirEditable();
        if (linea.ServicioDeImpresiones is not null)
            throw new InvalidOperationException(ServicioSeEligeEnF2);
        if (!cantidad.EsPositiva)
            throw new ArgumentException("La cantidad debe ser positiva.");
        var cantidadBase = cantidad.Por(presentacion.Factor);
        if (linea.Unidad == UnidadBase.Pieza && !cantidadBase.EsEntera)
            throw new ArgumentException("Este producto se vende por pieza: no admite fracciones.");

        // El descuento del cliente registrado no se acumula con una promoción (fase 3): compite con ella.
        var aplicado = CalculoPrecio.Calcular(precios, SucursalId, presentacion, cantidad, MayoreoDeCliente,
                linea.VarianteId is { } varianteId ? Promociones?.De(varianteId) : null, Promociones?.Dia,
                linea.DescuentoDeCliente ? linea.DescuentoCentesimas : null)
            ?? throw new InvalidOperationException($"«{linea.Descripcion}» no tiene precio.");

        linea.Cantidad = cantidad;
        linea.CantidadBase = cantidadBase;
        linea.ConQueSeCalculo = (presentacion, precios);
        if (linea.PrecioCambiado)
        {
            // Con precio cambiado (autorizado), la cantidad nueva se cobra a ese precio y ya no es mayoreo ni promoción.
            (linea.MayoreoDesde, linea.AhorroMayoreoCentavos) = (null, 0);
            SinPromocion(linea);
            AplicarDescuento(linea, cantidad.Importe(linea.PrecioCentavos));
        }
        else
        {
            linea.PrecioCentavos = aplicado.PrecioPorPresentacion(presentacion);
            // Queda en la línea desde cuánto aplicó el mayoreo y cuánto se ahorró: el ticket y la reimpresión lo dicen.
            linea.MayoreoDesde = !aplicado.EsMayoreo ? null
                : aplicado.Precio.PresentacionId is null ? aplicado.Precio.CantidadMinima : aplicado.Precio.CantidadMinima.Por(presentacion.Factor);
            linea.AhorroMayoreoCentavos = aplicado.AhorroCentavos;
            // Y la promoción, si fue la que más le convenía (fase 3): cuál, cómo se llamaba y cuánto se ahorró. Con ella, el
            // descuento del cliente se queda en pausa (AplicarDescuento).
            (linea.PromocionId, linea.Promocion, linea.AhorroPromocionCentavos) = aplicado.Promocion is { } promocion
                ? ((Guid?)promocion.PromocionId, promocion.Nombre, aplicado.AhorroPromocionCentavos)
                : (null, null, 0L);
            AplicarDescuento(linea, aplicado.ImporteCentavos);
        }
        Recalcular();
    }

    /// <summary>
    /// Lo que alcanza con un importe («$20 de listón», dueño, 2026-11-29): la cantidad más grande de la línea cuyo importe no pasa
    /// de <paramref name="objetivoCentavos"/>, con su precio, mayoreo y descuento, de pieza en pieza (por pieza) o de milésima en
    /// milésima. Se parte del precio de ahora y se baja si al cambiar la cantidad cambia el precio (sale del mayoreo). La línea
    /// queda como estaba. Null si no alcanza ni para lo mínimo.
    /// </summary>
    public Cantidad? CantidadPorImporte(VentaLinea linea, Presentacion presentacion, IReadOnlyList<Precio> precios, long objetivoCentavos)
    {
        if (objetivoCentavos <= 0 || linea.PrecioCentavos <= 0)
            return null;
        var paso = linea.Unidad == UnidadBase.Pieza ? Cantidad.Escala : 1;
        long Abajo(long milesimas) => milesimas - milesimas % paso;
        long Alcanza(long precio) => Abajo((long)Int128.Min((Int128)objetivoCentavos * Cantidad.Escala / precio, long.MaxValue / 2));
        var antes = linea.Cantidad;
        try
        {
            var milesimas = Alcanza(linea.PrecioCentavos);
            for (var vuelta = 0; vuelta < 8 && milesimas > 0; vuelta++)
            {
                var cantidad = new Cantidad(milesimas);
                CambiarCantidad(linea, cantidad, presentacion, precios);
                if (linea.ImporteCentavos <= objetivoCentavos)
                    return cantidad;
                milesimas = Math.Min(milesimas - paso, Alcanza(Math.Max(1, linea.PrecioCentavos)));
            }
            return null;
        }
        finally
        {
            CambiarCantidad(linea, antes, presentacion, precios);
        }
    }

    /// <summary>
    /// El descuento del cliente registrado entró o salió de un renglón (o cambió): se vuelve a decidir si le conviene más la
    /// promoción (fase 3), con el producto con que se calculó su precio. Falso si no hace falta o no se puede (un precio cambiado,
    /// la promoción con que ya se cobró, una venta sin promociones): entonces el descuento va sobre el importe de antes.
    /// </summary>
    private bool VolverADecidir(VentaLinea linea)
    {
        if (Promociones is null || linea.PrecioCambiado || linea.ConQueSeCalculo is not { } calculo)
            return false;
        CambiarCantidad(linea, linea.Cantidad, calculo.Presentacion, calculo.Precios);
        return true;
    }

    /// <summary>
    /// Las promociones (fase 3): de dónde salen las de cada producto y en qué día se cobra. No se guarda: la pone quien arma la
    /// venta (la caja con su copia y su fecha, la caja sin conexión, el servicio con la fecha del cobro). Sin ella, sin
    /// promociones: un servicio que recibe una venta de una caja de antes, o el piloto con eleventa.
    /// </summary>
    public PromocionesDeLaVenta? Promociones { get; set; }

    /// <summary>
    /// Una venta que se cobró sin conexión (sube con la bandeja): su línea lleva la promoción con que se cobró, aunque aquí ya
    /// no sea la misma (se cambió o terminó mientras tanto). Lo que se cobró manda: el precio de la línea y lo que se ahorró.
    /// </summary>
    public void FijarPromocionCobrada(VentaLinea linea, long precioCentavos, Guid promocionId, string promocion, long ahorroCentavos)
    {
        RequerirEditable();
        if (linea.VarianteId is null || linea.EsDeImpresiones)
            throw new InvalidOperationException("Solo un producto del catálogo lleva promoción.");
        var importe = linea.Cantidad.Importe(precioCentavos);
        if (precioCentavos <= 0 || ahorroCentavos <= 0 || ahorroCentavos >= importe)
            throw new ArgumentException($"La promoción de «{linea.Descripcion}» no cuadra con su precio.");
        linea.PrecioCentavos = precioCentavos;
        (linea.MayoreoDesde, linea.AhorroMayoreoCentavos) = (null, 0);
        (linea.PromocionId, linea.Promocion, linea.AhorroPromocionCentavos) = (promocionId, promocion, ahorroCentavos);
        // Ya se cobró así: no se vuelve a decidir (ni con el descuento del cliente).
        linea.ConQueSeCalculo = null;
        AplicarDescuento(linea, importe - ahorroCentavos);
        Recalcular();
    }

    private static void SinPromocion(VentaLinea linea) => (linea.PromocionId, linea.Promocion, linea.AhorroPromocionCentavos) = (null, null, 0);

    /// <summary>
    /// El cliente registrado del ticket (fase 3, entrega 2), con descuento o sin él. Su descuento fijo ya lo aprobó quien
    /// le dio el privilegio.
    /// </summary>
    public Guid? ClienteId { get; set; }

    /// <summary>
    /// El cliente del ticket paga mayoreo siempre: cada línea toma al menos la primera escala de mayoreo. No se guarda: lo
    /// pone quien arma la venta (la caja, la caja sin conexión o el servicio), antes de agregar las líneas.
    /// </summary>
    public bool MayoreoDeCliente { get; set; }

    /// <summary>
    /// Cambia si el ticket va con el mayoreo del cliente y vuelve a buscar el precio de cada producto (los de precio
    /// cambiado se quedan como están). <paramref name="catalogo"/> da la presentación y los precios de una línea.
    /// </summary>
    public void CambiarMayoreoDeCliente(bool mayoreo, Func<VentaLinea, (Presentacion Presentacion, IReadOnlyList<Precio> Precios)?> catalogo)
    {
        RequerirEditable();
        MayoreoDeCliente = mayoreo;
        // La línea de un servicio registrado vale lo que se cobró (2026-12-02): ni mayoreo ni promoción.
        foreach (var linea in Lineas.Where(l => l.VarianteId is not null && !l.EsDeImpresiones).ToList())
        {
            if (catalogo(linea) is { } c)
                CambiarCantidad(linea, linea.Cantidad, c.Presentacion, c.Precios);
        }
    }

    /// <summary>La autorización del descuento más alto del ticket (la regla se revisa al cobrar).</summary>
    public Guid? AutorizacionDescuentoId { get; set; }

    /// <summary>La autorización para que un descuento o un precio cambiado deje líneas debajo del costo.</summary>
    public Guid? AutorizacionBajoCostoId { get; set; }

    /// <summary>La autorización para fiar arriba del límite del cliente (la regla se revisa al cobrar).</summary>
    public Guid? AutorizacionCreditoId { get; set; }

    /// <summary>El cobro dijo que una ya no sirve (<see cref="Autorizacion.CodigoYaNoSirve"/>): se suelta esa, y las que siguen vigentes no se vuelven a pedir.</summary>
    public void SoltarAutorizacion(string? codigo)
    {
        if (codigo == Autorizacion.CodigoYaNoSirve(AccionControlada.Descuento))
            AutorizacionDescuentoId = null;
        else if (codigo == Autorizacion.CodigoYaNoSirve(AccionControlada.VenderBajoCosto))
            AutorizacionBajoCostoId = null;
    }

    /// <summary>Lo fiado en este ticket: el cobro a crédito. La venta ya cuenta completa; esto es lo que no entró a la caja.</summary>
    public long CreditoCentavos => Cobros.Where(c => c.Forma == FormaPago.Credito).Sum(c => c.MontoCentavos);

    public long DescuentoCentavos => Lineas.Sum(l => l.DescuentoCentavos);

    /// <summary>
    /// Descuento a una línea, en porcentaje (centésimas: 1000 = 10 %) o en monto, con motivo o sin él: sin motivo solo lo da quien
    /// tiene el permiso del descuento en «Puede» (hasta su límite) y sin que pida motivo (dueño, 2026-11-21); eso lo revisan la
    /// pantalla y el servicio (<see cref="Permisos.DescuentoSinMotivo"/>), no el ticket. El porcentaje se
    /// vuelve a aplicar si cambia la cantidad. Las impresiones no llevan descuento (su precio especial va aparte). El del
    /// cliente registrado no se acumula con una promoción (fase 3): si la promoción le conviene más, el descuento se queda en
    /// pausa en el renglón; si no, el renglón va sin la promoción y con el descuento.
    /// </summary>
    public void DescontarLinea(VentaLinea linea, int? centesimas, long? montoCentavos, string? motivo)
    {
        RequerirEditable();
        if (linea.EsDeImpresiones)
            throw new InvalidOperationException("Las impresiones no llevan descuento: su precio especial va aparte.");
        if ((centesimas is null) == (montoCentavos is null))
            throw new ArgumentException("El descuento va en porcentaje o en monto.");
        if (centesimas is <= 0 or > 10000)
            throw new ArgumentException("El porcentaje va de más de 0 a 100 %.");
        var bruto = linea.ImporteSinDescuentoCentavos;
        if (montoCentavos is { } monto && (monto <= 0 || monto > bruto))
            throw new ArgumentException($"El descuento de «{linea.Descripcion}» va de más de $0 a {bruto / 100m:C2}.");
        var antes = (linea.DescuentoCentesimas, linea.DescuentoCentavos, linea.MotivoDescuento);
        var delCliente = linea.DescuentoDeCliente;
        (linea.DescuentoCentesimas, linea.DescuentoCentavos, linea.MotivoDescuento) =
            (centesimas, montoCentavos ?? 0, string.IsNullOrWhiteSpace(motivo) ? null : motivo.Trim());
        if (!((delCliente || linea.DescuentoDeCliente) && VolverADecidir(linea)))
            AplicarDescuento(linea, bruto);
        else if (montoCentavos is { } aMano && aMano > linea.ImporteSinDescuentoCentavos)
        {
            // Salió el del cliente y volvió la promoción, que deja el renglón en menos que el descuento: queda como estaba.
            var conPromocion = linea.ImporteSinDescuentoCentavos;
            (linea.DescuentoCentesimas, linea.DescuentoCentavos, linea.MotivoDescuento) = antes;
            VolverADecidir(linea);
            throw new ArgumentException($"Con su promoción, el descuento de «{linea.Descripcion}» va de más de $0 a {conPromocion / 100m:C2}.");
        }
        Recalcular();
    }

    /// <summary>
    /// Descuento a todo el ticket (menos las impresiones). En porcentaje, cada línea lleva el mismo; en monto, se reparte
    /// en proporción al importe de cada línea (lo que sobra del redondeo va a la más grande).
    /// </summary>
    public void DescontarTicket(int? centesimas, long? montoCentavos, string? motivo)
    {
        RequerirEditable();
        var lineas = Lineas.Where(l => !l.EsDeImpresiones).ToList();
        if (lineas.Count == 0)
            throw new InvalidOperationException("No hay artículos a los que hacer descuento.");
        if (centesimas is not null)
        {
            foreach (var l in lineas)
                DescontarLinea(l, centesimas, null, motivo);
            return;
        }
        if (montoCentavos is not { } monto)
            throw new ArgumentException("El descuento va en porcentaje o en monto.");
        var total = lineas.Sum(l => l.ImporteSinDescuentoCentavos);
        if (monto <= 0 || monto > total)
            throw new ArgumentException($"El descuento va de más de $0 a {total / 100m:C2}.");
        var partes = lineas.ToDictionary(l => l, l => (long)(Int128.CreateTruncating(monto) * l.ImporteSinDescuentoCentavos / total));
        partes[lineas.MaxBy(l => l.ImporteSinDescuentoCentavos)!] += monto - partes.Values.Sum();
        foreach (var (l, parte) in partes)
        {
            if (parte > 0)
                DescontarLinea(l, null, parte, motivo);
            else
                QuitarDescuento(l);
        }
    }

    /// <summary>Quita el descuento de una línea. Si era el del cliente registrado, la promoción que no le ganó vuelve a competir (fase 3).</summary>
    public void QuitarDescuento(VentaLinea linea)
    {
        RequerirEditable();
        var delCliente = linea.DescuentoDeCliente;
        var bruto = linea.ImporteSinDescuentoCentavos;
        (linea.DescuentoCentesimas, linea.DescuentoCentavos, linea.MotivoDescuento) = (null, 0, null);
        if (!(delCliente && VolverADecidir(linea)))
            linea.ImporteCentavos = bruto;
        Recalcular();
    }

    /// <summary>El descuento que mandó la caja para una línea (porcentaje o monto); sin ninguno, no hace nada.</summary>
    public void AplicarDescuentoSolicitado(VentaLinea linea, int? centesimas, long? montoCentavos, string? motivo)
    {
        if (centesimas is not null)
            DescontarLinea(linea, centesimas, null, motivo);
        else if (montoCentavos is > 0)
            DescontarLinea(linea, null, montoCentavos, motivo);
    }

    /// <summary>Quita los descuentos (todos, o los que no tienen <paramref name="salvoMotivo"/>) y su autorización. El cliente se queda.</summary>
    public void QuitarDescuentos(string? salvoMotivo = null)
    {
        // También el del cliente que está en pausa por una promoción (fase 3).
        foreach (var l in Lineas.Where(l => (l.TieneDescuento || l.DescuentoCentesimas is not null) && (salvoMotivo is null || l.MotivoDescuento != salvoMotivo)).ToList())
            QuitarDescuento(l);
        AutorizacionDescuentoId = null;
    }

    /// <summary>
    /// El descuento más alto del ticket en centésimas de porcentaje, sin contar las líneas que llevan exactamente el del
    /// cliente registrado (<paramref name="preaprobado"/>): ese ya está aprobado. Cero si no hay nada que revisar.
    /// </summary>
    /// <summary>Algún descuento a mano va sin motivo: solo lo da quien puede sin que se lo pidan (<see cref="Permisos.DescuentoSinMotivo"/>).</summary>
    public bool HayDescuentoSinMotivo => Lineas.Any(l => l.TieneDescuento && string.IsNullOrWhiteSpace(l.MotivoDescuento));

    public int DescuentoARevisar(int? preaprobado) =>
        Lineas.Where(l => l.TieneDescuento && (preaprobado is null || l.DescuentoCentesimas != preaprobado))
            .Select(l => l.PorcentajeDescuento).DefaultIfEmpty(0).Max();

    /// <summary>
    /// El importe sale del bruto menos el descuento (el porcentaje se recalcula; el monto no pasa del bruto). El del cliente
    /// registrado, con una promoción, se queda en pausa: no se acumula con ella (fase 3).
    /// </summary>
    private static void AplicarDescuento(VentaLinea linea, long bruto)
    {
        linea.DescuentoCentavos = linea.TienePromocion && linea.DescuentoDeCliente ? 0
            : linea.DescuentoCentesimas is { } c ? Redondeo.Dividir((Int128)bruto * c, 10000)
            : Math.Min(linea.DescuentoCentavos, bruto);
        linea.ImporteCentavos = bruto - linea.DescuentoCentavos;
    }

    /// <summary>
    /// Cambia el precio de una línea (por presentación, con IVA). Requiere autorización según las reglas: la venta solo
    /// guarda cuál; el servicio la revisa y la gasta al cobrar.
    /// </summary>
    public void CambiarPrecio(VentaLinea linea, long precioCentavos, Guid? autorizacionId)
    {
        RequerirEditable();
        if (precioCentavos <= 0)
            throw new ArgumentException("El precio debe ser mayor a cero.");
        if (linea.VarianteId is null)
            throw new InvalidOperationException("El artículo común ya lleva el precio que se escribió: bórralo y agrégalo de nuevo.");
        if (linea.ServicioDeImpresiones is not null)
            throw new InvalidOperationException(ServicioSeEligeEnF2);
        linea.PrecioOriginalCentavos ??= linea.PrecioCentavos;
        linea.PrecioCentavos = precioCentavos;
        linea.AutorizacionPrecioId = autorizacionId;
        (linea.MayoreoDesde, linea.AhorroMayoreoCentavos) = (null, 0);
        SinPromocion(linea);
        AplicarDescuento(linea, linea.Cantidad.Importe(precioCentavos));
        Recalcular();
    }

    /// <summary>Lo que dice el ticket del artículo común que se quiere cobrar más caro: ya lleva el precio que se escribió.</summary>
    public const string ComunNoSube = "El artículo común ya lleva el precio que se escribió: para cobrar más, bórralo y agrégalo de nuevo.";

    /// <summary>El precio (por presentación, con IVA) con el que el renglón queda en <paramref name="importeCentavos"/>, al centavo.</summary>
    public static long PrecioParaQueQuede(VentaLinea linea, long importeCentavos) =>
        Redondeo.Dividir((Int128)importeCentavos * Cantidad.Escala, linea.Cantidad.Milesimas);

    /// <summary>
    /// «Precio final» más alto que lo que se cobra (Ctrl+D o Ctrl+E, 2026-11-22): el precio del artículo sube para que el renglón quede
    /// en <paramref name="importeCentavos"/> (con varias piezas, el de cada una al centavo). Es un cambio de precio, no un descuento:
    /// queda como <see cref="VentaLinea.PrecioCambiado"/>, con su autorización, y el servicio (o la contingencia) lo revisa con el
    /// permiso de «Cambiar precio» y lo anota en la bitácora al cobrar; los márgenes y los reportes lo ven como precio. El descuento
    /// que llevaba el renglón se va: queda justo en lo escrito. El artículo común y las impresiones no suben así. Devuelve el precio.
    /// </summary>
    public long SubirPrecio(VentaLinea linea, long importeCentavos, Guid? autorizacionId)
    {
        RequerirEditable();
        if (linea.VarianteId is null)
            throw new InvalidOperationException(ComunNoSube);
        if (linea.EsDeImpresiones)
            throw new InvalidOperationException("Las impresiones llevan su precio aparte: no se suben aquí.");
        if (importeCentavos <= linea.ImporteSinDescuentoCentavos)
            throw new ArgumentException($"Para subir el precio de «{linea.Descripcion}», el precio final tiene que pasar de {linea.ImporteSinDescuentoCentavos / 100m:C2}.");
        var precio = PrecioParaQueQuede(linea, importeCentavos);
        if (linea.TieneDescuento || linea.DescuentoCentesimas is not null)
            QuitarDescuento(linea);
        CambiarPrecio(linea, precio, autorizacionId);
        return precio;
    }

    /// <summary>Cancela un ticket cobrado. El reembolso y el inventario los mueve quien lo guarda.</summary>
    public void Cancelar(Guid usuarioId, string motivo, DateTime ahoraUtc)
    {
        if (Estado != EstadoVenta.Pagada)
            throw new InvalidOperationException("Solo se cancela un ticket cobrado.");
        if (string.IsNullOrWhiteSpace(motivo))
            throw new ArgumentException("La cancelación lleva motivo.");
        Estado = EstadoVenta.Cancelada;
        CanceladaUtc = ahoraUtc;
        CanceladaPorId = usuarioId;
        MotivoCancelacion = motivo.Trim();
    }

    /// <summary>
    /// Las impresiones que se cobran en el ticket, en una sola línea (docs/fase-1-impresion.md), y las copias del panel de la
    /// impresora en otra (<paramref name="copias"/>, 2026-10-29). Si ya había, se reemplaza en su mismo lugar: la caja la vuelve a armar
    /// cada vez que se agregan o quitan trabajos. Sin trabajos, se quita.
    /// </summary>
    /// <param name="descripcion">Lo que dice la línea (con los números de Control Print, 2026-10-25); vacío, «Impresiones» o «Copias».</param>
    /// <param name="comoProducto">
    /// En el piloto con eleventa (2026-10-25): la línea va como el producto con que la tienda cobra las impresiones en eleventa (IMP,
    /// a granel a $10; las copias, COP): la cantidad es el monto entre su precio (0.2 = $2, 1.5 = $15) y el importe, el monto exacto.
    /// Así pasa a eleventa como las cobra la tienda, y su devolución también. Sin él (o si el monto no cabe en su unidad), como siempre:
    /// una pieza por el monto.
    /// </param>
    /// <param name="copias">La línea de las copias del panel, no la de las impresiones.</param>
    public VentaLinea? FijarImpresiones(long precioCentavos, long costoCentavos, string? descripcion = null, ImpresionesComoProducto? comoProducto = null,
        bool copias = false)
    {
        RequerirEditable();
        // Al volver a armarla se queda en su lugar (dueño, 2026-11-26): sumarle un trabajo no la manda al final, como sumarle una
        // pieza a un producto. Si se quita (sin trabajos) y luego vuelve, entra al final, como cualquiera que se agrega de nuevo.
        var lugar = Lineas.FindIndex(l => l.EsImpresiones && l.EsCopias == copias);
        if (lugar >= 0)
            Lineas.RemoveAt(lugar);
        if (precioCentavos <= 0)
        {
            Recalcular();
            return null;
        }
        var (cantidad, precio, unidad) = (Cantidad.Piezas(1), precioCentavos, UnidadBase.Pieza);
        if (comoProducto is { PrecioUnitarioCentavos: > 0 } producto
            && Redondeo.Dividir((Int128)precioCentavos * Cantidad.Escala, producto.PrecioUnitarioCentavos) is var milesimas and > 0
            && (producto.Unidad != UnidadBase.Pieza || milesimas % Cantidad.Escala == 0))
            (cantidad, precio, unidad) = (new Cantidad(milesimas), producto.PrecioUnitarioCentavos, producto.Unidad);
        else
            comoProducto = null;
        var linea = new VentaLinea
        {
            VentaId = Id,
            VarianteId = comoProducto?.VarianteId,
            PresentacionId = comoProducto?.PresentacionId,
            Descripcion = string.IsNullOrWhiteSpace(descripcion) ? copias ? LineaDeImpresiones.NombreCopias : LineaDeImpresiones.Nombre : descripcion.Trim(),
            Impuesto = comoProducto?.Impuesto ?? Impuesto.Iva16,
            Unidad = unidad,
            Cantidad = cantidad,
            CantidadBase = cantidad,
            PrecioCentavos = precio,
            ImporteCentavos = precioCentavos,
            CostoCentavos = costoCentavos,
            EsImpresiones = true,
            EsCopias = copias,
        };
        Lineas.Insert(lugar >= 0 ? lugar : Lineas.Count, linea);
        Recalcular();
        return linea;
    }

    /// <summary>Lo que dice el ticket si se quiere cambiar la cantidad o el precio de la línea de un servicio registrado.</summary>
    public const string ServicioSeEligeEnF2 = "El servicio vale lo que se cobró al marcarlo: se cambia en F2.";

    /// <summary>
    /// Los servicios registrados del ticket (el dueño, 2026-12-02; docs/propuestas/servicios-en-las-impresiones.md): cada uno con su producto
    /// (CURP, RECIBO, ACTA), en su propia línea, como se cobraban en eleventa. Se arman como la de impresiones, cada vez que cambian los trabajos:
    /// la de un servicio que ya estaba se queda en su lugar, la que ya no viene se quita y la nueva entra al final.
    /// <para>
    /// La línea vale lo que se cobró: cantidad = cuántos servicios, precio = el de lista y el importe = la suma de lo cobrado, más o menos que la
    /// lista, sin descuento (no pide autorización ni sale en los descuentos del cajero) y sin mayoreo, promoción ni descuento del cliente. Su
    /// costo empieza con lo que costaba imprimir sus hojas (<see cref="VentaLinea.CostoDeLasHojasCentavos"/>); al cobrar se le suma el del
    /// kardex si su producto lleva inventario.
    /// </para>
    /// </summary>
    public IReadOnlyList<VentaLinea> FijarServiciosDeImpresiones(IReadOnlyList<ServicioEnLaVenta> servicios)
    {
        RequerirEditable();
        var nuevas = new Dictionary<string, VentaLinea>(StringComparer.Ordinal);
        foreach (var s in servicios.Where(s => s.Cantidad > 0 && s.ImporteCentavos > 0))
        {
            if (nuevas.ContainsKey(s.Clave))
                throw new ArgumentException($"El servicio «{s.Clave}» va en una sola línea.");
            var cantidad = Cantidad.Piezas(s.Cantidad);
            nuevas[s.Clave] = new VentaLinea
            {
                VentaId = Id,
                VarianteId = s.Producto.VarianteId,
                PresentacionId = s.Producto.PresentacionId,
                Descripcion = s.Descripcion.Trim(),
                Impuesto = s.Producto.Impuesto,
                Unidad = s.Producto.Unidad,
                LlevaInventario = s.LlevaInventario,
                Cantidad = cantidad,
                CantidadBase = cantidad,
                PrecioCentavos = s.Producto.PrecioUnitarioCentavos,
                ImporteCentavos = s.ImporteCentavos,
                CostoCentavos = s.CostoCentavos,
                CostoDeLasHojasCentavos = s.CostoCentavos,
                ServicioDeImpresiones = s.Clave,
            };
        }
        var fijadas = new List<VentaLinea>();
        for (var i = Lineas.Count - 1; i >= 0; i--)
        {
            if (Lineas[i].ServicioDeImpresiones is not { } clave)
                continue;
            if (nuevas.Remove(clave, out var nueva))
                fijadas.Add(Lineas[i] = nueva);
            else
                Lineas.RemoveAt(i);
        }
        foreach (var s in servicios)
        {
            if (nuevas.Remove(s.Clave, out var nueva))
            {
                Lineas.Add(nueva);
                fijadas.Add(nueva);
            }
        }
        Recalcular();
        return fijadas;
    }

    /// <summary>Ctrl+P: artículo común, con descripción y precio a mano. No descuenta inventario.</summary>
    public VentaLinea AgregarArticuloComun(string descripcion, long precioCentavos, Cantidad cantidad)
    {
        RequerirEditable();
        if (string.IsNullOrWhiteSpace(descripcion))
            throw new ArgumentException("El artículo común necesita una descripción.");
        if (precioCentavos <= 0 || !cantidad.EsPositiva)
            throw new ArgumentException("Precio y cantidad deben ser positivos.");

        var linea = new VentaLinea
        {
            VentaId = Id,
            Descripcion = descripcion.Trim(),
            Impuesto = Impuesto.Iva16,
            Unidad = UnidadBase.Pieza,
            Cantidad = cantidad,
            CantidadBase = cantidad,
            PrecioCentavos = precioCentavos,
            ImporteCentavos = cantidad.Importe(precioCentavos),
        };
        Lineas.Add(linea);
        Recalcular();
        return linea;
    }

    public void QuitarLinea(VentaLinea linea)
    {
        RequerirEditable();
        Lineas.Remove(linea);
        Recalcular();
    }

    /// <summary>
    /// F12: aplica los cobros y deja la venta pagada con su folio. Tarjeta y transferencia no pueden pasar del total;
    /// el efectivo cubre lo que falta, exacto (<see cref="Efectivo(long)"/>), y da el cambio.
    /// </summary>
    /// <param name="alPesoDeAntes">
    /// Solo para una venta que una caja de antes cobró sin conexión con el redondeo al peso y que sube después: se guarda como se
    /// cobró (<see cref="EfectivoDeAntes"/>). Lo demás, exacto.
    /// </param>
    public void Pagar(int folio, IReadOnlyList<CobroSolicitado> cobros, DateTime ahoraUtc, bool alPesoDeAntes = false)
    {
        if (ahoraUtc.Kind != DateTimeKind.Utc)
            throw new ArgumentException("La fecha debe estar en UTC.", nameof(ahoraUtc));
        var (efectivo, recibido) = Revisar(cobros, alPesoDeAntes);

        Cobros = cobros.Where(c => c.Forma != FormaPago.Efectivo).Select(c => new Cobro
        {
            VentaId = Id,
            Forma = c.Forma,
            MontoCentavos = c.MontoCentavos,
            Referencia = c.Referencia,
            Verificacion = c.Forma == FormaPago.Transferencia ? Verificacion.PorVerificar : Verificacion.NoAplica,
        }).ToList();
        if (efectivo.ACobrarCentavos > 0)
            Cobros.Insert(0, new Cobro
            {
                VentaId = Id,
                Forma = FormaPago.Efectivo,
                MontoCentavos = efectivo.ACobrarCentavos,
                RecibidoCentavos = recibido,
                CambioCentavos = recibido - efectivo.ACobrarCentavos,
            });

        RedondeoCentavos = efectivo.RedondeoCentavos;
        Folio = folio;
        PagadaUtc = ahoraUtc;
        Estado = EstadoVenta.Pagada;
    }

    /// <summary>
    /// En el piloto con eleventa, recién cobrada y antes de imprimir su ticket: el folio que le dio eleventa, si no es el que traía (eleventa
    /// ya lo había usado). Así la venta tiene un solo folio (2026-11-27).
    /// </summary>
    public void TomarFolioDeEleventa(int folio) => Folio = folio;

    /// <summary>
    /// Revisa que los cobros alcancen sin cambiar nada. Devuelve lo que falta cubrir en efectivo y lo recibido.
    /// </summary>
    /// <param name="alPesoDeAntes">Como en <see cref="Pagar"/>: solo lo que una caja de antes cobró al peso sin conexión.</param>
    public (long Faltante, long Recibido) ValidarCobros(IReadOnlyList<CobroSolicitado> cobros, bool alPesoDeAntes = false)
    {
        var (efectivo, recibido) = Revisar(cobros, alPesoDeAntes);
        return (efectivo.ACobrarCentavos, recibido);
    }

    /// <summary>
    /// Lo que falta pagar en efectivo después de la tarjeta, la transferencia y el crédito: exacto, al centavo, como en eleventa
    /// (dueño, 2026-12-05: lo único que se redondea son las impresiones, y eso ya viene en su
    /// precio, con el «Redondear el precio a» de su impresora). La ventana de cobro usa esto mismo para mostrar cuánto pedir.
    /// </summary>
    public EfectivoACobrar Efectivo(long sinEfectivoCentavos)
    {
        var exacto = Math.Max(0, TotalCentavos - sinEfectivoCentavos);
        return new EfectivoACobrar(exacto, exacto);
    }

    /// <summary>
    /// Como cobraba el efectivo la caja de antes (fase 3, hasta el 2026-12-05): la mercancía al peso más cercano y, si faltaba algo,
    /// al menos $1; las impresiones y los servicios registrados, exactos. Ya no se cobra así: solo sirve para guardar tal como se cobró
    /// lo que una caja de antes vendió sin conexión y sube después (<see cref="Pagar"/>), para que su corte cuadre con el cajón.
    /// </summary>
    private EfectivoACobrar EfectivoDeAntes(long sinEfectivoCentavos)
    {
        var exacto = Efectivo(sinEfectivoCentavos).ExactoCentavos;
        if (exacto == 0)
            return new EfectivoACobrar(0, 0);
        var mercancia = Math.Min(exacto, Lineas.Where(l => !l.EsDeImpresiones).Sum(l => l.ImporteCentavos));
        var aCobrar = exacto - mercancia + Redondeo.AlPeso(mercancia);
        return new EfectivoACobrar(exacto, aCobrar == 0 ? 100 : aCobrar);
    }

    private (EfectivoACobrar Efectivo, long Recibido) Revisar(IReadOnlyList<CobroSolicitado> cobros, bool alPesoDeAntes)
    {
        RequerirEditable();
        if (Lineas.Count == 0)
            throw new InvalidOperationException("No hay nada que cobrar.");
        if (cobros.Any(c => c.MontoCentavos <= 0))
            throw new ArgumentException("Cada cobro debe ser mayor a cero.");
        if (cobros.Count(c => c.Forma == FormaPago.Efectivo) > 1)
            throw new ArgumentException("El efectivo va en un solo cobro.");
        if (cobros.Count(c => c.Forma == FormaPago.Credito) > 1)
            throw new ArgumentException("El crédito va en un solo cobro.");
        if (cobros.Any(c => c.Forma == FormaPago.Credito) && ClienteId is null)
            throw new InvalidOperationException("El crédito es para un cliente registrado: elígelo con Ctrl+L.");

        // El crédito, como la tarjeta, no da cambio.
        var sinEfectivo = cobros.Where(c => c.Forma != FormaPago.Efectivo).Sum(c => c.MontoCentavos);
        if (sinEfectivo > TotalCentavos)
            throw new InvalidOperationException("Tarjeta, transferencia y crédito no pueden pasar del total: no dan cambio.");

        var efectivo = alPesoDeAntes ? EfectivoDeAntes(sinEfectivo) : Efectivo(sinEfectivo);
        var recibido = cobros.SingleOrDefault(c => c.Forma == FormaPago.Efectivo)?.MontoCentavos ?? 0;
        if (recibido < efectivo.ACobrarCentavos)
            throw new InvalidOperationException($"Faltan {(efectivo.ACobrarCentavos - recibido) / 100m:C2} por cobrar.");
        return (efectivo, recibido);
    }

    public long CambioCentavos => Cobros.Sum(c => c.CambioCentavos);

    public bool LlevaEfectivo => Cobros.Any(c => c.Forma == FormaPago.Efectivo);

    private void Recalcular()
    {
        foreach (var l in Lineas)
            l.IvaCentavos = l.Impuesto == Impuesto.Iva16 ? l.ImporteCentavos - Redondeo.Dividir(l.ImporteCentavos * 100L, 116) : 0;
        TotalCentavos = Lineas.Sum(l => l.ImporteCentavos);
        IvaCentavos = Lineas.Sum(l => l.IvaCentavos);
    }

    private void RequerirEditable()
    {
        if (!EsEditable)
            throw new InvalidOperationException($"La venta ya está {Estado.ToString().ToLowerInvariant()}: no se puede cambiar.");
    }
}

/// <summary>
/// El producto con que la tienda cobra las impresiones en eleventa (IMP «Impresiones», a granel a $10; 2026-10-25): en el piloto la
/// línea de impresiones va como él (<see cref="Venta.FijarImpresiones"/>).
/// </summary>
/// <param name="PrecioUnitarioCentavos">Su precio por unidad ($10): la cantidad de la línea es el monto entre esto.</param>
public sealed record ImpresionesComoProducto(Guid VarianteId, Guid? PresentacionId, UnidadBase Unidad, long PrecioUnitarioCentavos,
    Impuesto Impuesto = Impuesto.Iva16);

/// <summary>
/// Los servicios registrados de una clave en el ticket (2026-12-02): una línea con su producto (<see cref="Venta.FijarServiciosDeImpresiones"/>).
/// </summary>
/// <param name="Clave">La del servicio reconocido («recibo-cfe»).</param>
/// <param name="Descripcion">El nombre del producto («Recibo de luz»).</param>
/// <param name="Producto">El producto, con su precio de lista de una pieza.</param>
/// <param name="LlevaInventario">El del producto: la línea sale del inventario como cualquier venta de él.</param>
/// <param name="Cantidad">Cuántos servicios (dos CURP, 2).</param>
/// <param name="ImporteCentavos">Lo que se cobró por ellos (la suma de lo que llevan sus trabajos).</param>
/// <param name="CostoCentavos">Lo que costaba imprimir sus hojas (la suma del costo de sus trabajos).</param>
public sealed record ServicioEnLaVenta(string Clave, string Descripcion, ImpresionesComoProducto Producto, bool LlevaInventario, int Cantidad,
    long ImporteCentavos, long CostoCentavos);

public class VentaLinea
{
    public Guid Id { get; set; } = Ids.Nuevo();
    public Guid VentaId { get; set; }

    /// <summary>Vacía en el artículo varios o común.</summary>
    public Guid? VarianteId { get; set; }

    public Guid? PresentacionId { get; set; }

    /// <summary>Como se vendió: si después cambia el nombre en el catálogo, el ticket no cambia.</summary>
    public required string Descripcion { get; set; }

    public Impuesto Impuesto { get; set; }
    public UnidadBase Unidad { get; set; }
    public bool LlevaInventario { get; set; }

    /// <summary>En presentaciones (2 paquetes, 1.5 metros).</summary>
    public Cantidad Cantidad { get; set; }

    /// <summary>En unidad base (24 piezas): lo que sale del inventario.</summary>
    public Cantidad CantidadBase { get; set; }

    /// <summary>Precio de una presentación, con IVA.</summary>
    public long PrecioCentavos { get; set; }

    public long ImporteCentavos { get; set; }
    public long IvaCentavos { get; set; }

    /// <summary>Costo de lo vendido, del kardex al momento de cobrar.</summary>
    public long CostoCentavos { get; set; }

    /// <summary>El precio del catálogo, si se cambió en la venta.</summary>
    public long? PrecioOriginalCentavos { get; set; }

    public Guid? AutorizacionPrecioId { get; set; }

    /// <summary>Lo que ya se devolvió de esta línea, en presentaciones: no se puede devolver dos veces.</summary>
    public Cantidad CantidadDevuelta { get; set; }

    public bool PrecioCambiado => PrecioOriginalCentavos is not null;

    public Cantidad CantidadPorDevolver => Cantidad - CantidadDevuelta;

    /// <summary>La línea "Impresiones": junta los trabajos de impresión que se cobran en este ticket (sin inventario).</summary>
    public bool EsImpresiones { get; set; }

    /// <summary>
    /// De las impresiones, la de las copias del panel de la impresora («Copias», 2026-10-29): va aparte de la de impresiones. En el
    /// piloto, a eleventa como COP (las impresiones, como IMP), como las separa la tienda.
    /// </summary>
    public bool EsCopias { get; set; }

    /// <summary>
    /// La línea de unos servicios registrados (el dueño, 2026-12-02): la clave de su servicio reconocido («recibo-cfe»). Va con su producto
    /// (RECIBO), como se cobraban en eleventa, y no en «Impresiones»; vacía en las demás (<see cref="Venta.FijarServiciosDeImpresiones"/>).
    /// </summary>
    public string? ServicioDeImpresiones { get; set; }

    /// <summary>
    /// De <see cref="CostoCentavos"/>, lo que costaba imprimir las hojas de la línea de un servicio registrado (2026-12-02); el resto es el del
    /// kardex de su producto. Así su devolución regresa al inventario solo lo del producto. Cero en las demás.
    /// </summary>
    public long CostoDeLasHojasCentavos { get; set; }

    /// <summary>
    /// La de impresiones o la de un servicio registrado: se arman desde los trabajos (F2), no cambian de cantidad ni de precio, no llevan
    /// descuento ni mayoreo, el efectivo no las redondea y se devuelven completas.
    /// </summary>
    public bool EsDeImpresiones => EsImpresiones || ServicioDeImpresiones is not null;

    /// <summary>
    /// El precio por pieza que se ve en el ticket (en la pantalla y en el impreso): el de la línea, y en la de un servicio registrado, lo que se
    /// cobró por pieza (revisión del PR #310: «1 Recibo $25.00 … $20.00» no se entendía). Su precio de lista sigue en <see cref="PrecioCentavos"/>,
    /// para eleventa.
    /// </summary>
    public long PrecioEnElTicketCentavos => ServicioDeImpresiones is not null && Cantidad.Milesimas > 0
        ? Redondeo.Dividir((Int128)ImporteCentavos * Cantidad.Piezas(1).Milesimas, Cantidad.Milesimas)
        : PrecioCentavos;

    /// <summary>Lo que se descontó del importe (ya restado de <see cref="ImporteCentavos"/>).</summary>
    public long DescuentoCentavos { get; set; }

    /// <summary>Si el descuento es en porcentaje: centésimas (1000 = 10 %). Vacío si es un monto.</summary>
    public int? DescuentoCentesimas { get; set; }

    public string? MotivoDescuento { get; set; }

    public bool TieneDescuento => DescuentoCentavos > 0;

    /// <summary>
    /// Desde qué cantidad aplicó la escala de mayoreo (fase 3), en unidades base (piezas, metros, kilos). Vacío si se
    /// cobró a menudeo o a un precio cambiado.
    /// </summary>
    public Cantidad? MayoreoDesde { get; set; }

    /// <summary>Lo que se ahorró por el mayoreo contra el menudeo, antes del descuento. No es un descuento: no pide autorización.</summary>
    public long AhorroMayoreoCentavos { get; set; }

    public bool TieneMayoreo => MayoreoDesde is not null;

    /// <summary>El mayoreo se aplicó antes de llegar a la cantidad: es el «mayoreo siempre» del cliente registrado.</summary>
    public bool MayoreoDeCliente => MayoreoDesde is { } desde && CantidadBase < desde;

    /// <summary>
    /// La promoción que se aplicó (fase 3): la que más le convenía al cliente, también contra el mayoreo; vacía si no hubo. No
    /// se borra una promoción (se termina), pero la línea no depende de ella: lleva su nombre y lo que se ahorró.
    /// </summary>
    public Guid? PromocionId { get; set; }

    /// <summary>El nombre de la promoción al cobrar: el ticket y la reimpresión lo dicen.</summary>
    public string? Promocion { get; set; }

    /// <summary>
    /// Lo que se ahorró por la promoción: el precio de la línea por la cantidad, menos esto, es su importe antes del descuento.
    /// No es un descuento: no pide autorización (la pidió quien la dio de alta, si dejaba algo debajo del costo).
    /// </summary>
    public long AhorroPromocionCentavos { get; set; }

    public bool TienePromocion => PromocionId is not null;

    /// <summary>
    /// Su descuento es el fijo del cliente registrado (el motivo empieza con <see cref="ClienteRegistrado.PrefijoMotivo"/>): no se
    /// acumula con una promoción (fase 3). Si la promoción le conviene más, se queda en pausa (sin descontar nada) y vuelve si
    /// deja de convenirle, por ejemplo con otra cantidad.
    /// </summary>
    public bool DescuentoDeCliente => DescuentoCentesimas is not null && MotivoDescuento?.StartsWith(ClienteRegistrado.PrefijoMotivo, StringComparison.Ordinal) == true;

    /// <summary>
    /// Con qué presentación y precios se calculó su precio la última vez (no se guarda): con eso se vuelve a decidir entre la
    /// promoción y el descuento del cliente cuando ese descuento entra o sale. Vacío en lo que no se calcula aquí (lo cobrado
    /// sin conexión que sube como se cobró, lo leído de la base).
    /// </summary>
    internal (Presentacion Presentacion, IReadOnlyList<Precio> Precios)? ConQueSeCalculo;

    public long ImporteSinDescuentoCentavos => ImporteCentavos + DescuentoCentavos;

    /// <summary>El descuento como porcentaje del importe, en centésimas (redondeado hacia arriba: 10.001 % cuenta como más de 10 %).</summary>
    public int PorcentajeDescuento =>
        DescuentoCentesimas ?? (ImporteSinDescuentoCentavos == 0 ? 0 : (int)Math.Ceiling(DescuentoCentavos * 10000m / ImporteSinDescuentoCentavos));
}

