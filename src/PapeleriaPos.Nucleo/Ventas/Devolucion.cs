namespace PapeleriaPos.Nucleo.Ventas;

/// <summary>
/// Dinero que regresa al cliente por una venta: una cancelación (todo el ticket, en su mismo turno) o una devolución
/// (algunos artículos, con ticket y hasta 7 días). El reembolso sale en efectivo de la caja donde se hace, exacto como el
/// cobro (2026-12-05). De una venta fiada, lo devuelto baja primero su cuenta (<see cref="AlCreditoCentavos"/>). Lo pagado por
/// transferencia no sale de la caja (decisión D4 del dueño, 2026-12-03): se regresa por transferencia, o nada si la transferencia se
/// rechazó (<see cref="CalculoDevolucion.PorSuMedio"/>).
/// </summary>
public class Devolucion
{
    public const int DiasParaDevolver = 7;

    public Guid Id { get; set; } = Ids.Nuevo();
    public Guid VentaId { get; set; }
    public Guid SucursalId { get; set; }
    public Guid CajaId { get; set; }

    /// <summary>El turno de donde sale el efectivo: cuenta en su corte.</summary>
    public Guid TurnoId { get; set; }

    public Guid UsuarioId { get; set; }
    public Guid? AutorizoId { get; set; }
    public bool EsCancelacion { get; set; }
    public required string Motivo { get; set; }
    public long TotalCentavos { get; set; }

    /// <summary>
    /// Lo que salió de la caja en efectivo. En una cancelación pagada con tarjeta o transferencia, o en una devolución de lo pagado por
    /// transferencia (D4, 2026-12-03), es menos que el total.
    /// </summary>
    public long ReembolsoEfectivoCentavos { get; set; }

    /// <summary>
    /// Lo que salió en efectivo de más (+) o de menos (−) que lo devuelto: en una cancelación, el redondeo de la venta (se regresa lo
    /// cobrado); en una devolución, el reembolso menos lo devuelto en dinero. Desde el 2026-12-05 el efectivo va exacto y es cero; solo
    /// una venta que se cobró al peso antes lo trae, al cancelarla o al devolver lo último de ella. Informativo, como el de la venta.
    /// </summary>
    public long RedondeoCentavos { get; set; }

    /// <summary>
    /// Lo devuelto que bajó la cuenta del cliente en lugar de salir de la caja (fase 3, entrega 2): de una venta fiada,
    /// lo devuelto va primero a lo fiado. No entra al corte.
    /// </summary>
    public long AlCreditoCentavos { get; set; }

    public DateTime FechaUtc { get; set; }

    public List<DevolucionLinea> Lineas { get; set; } = [];
}

public class DevolucionLinea
{
    public Guid Id { get; set; } = Ids.Nuevo();
    public Guid DevolucionId { get; set; }
    public Guid VentaLineaId { get; set; }

    /// <summary>En presentaciones, como se vendió.</summary>
    public Cantidad Cantidad { get; set; }

    public long ImporteCentavos { get; set; }
    public long CostoCentavos { get; set; }

    /// <summary>Si regresa a la venta; si llegó dañado, se registra como merma.</summary>
    public bool RegresaAlInventario { get; set; } = true;
}

/// <summary>Lo que el cajero pide devolver de una línea.</summary>
public sealed record LineaPorDevolver(Guid VentaLineaId, Cantidad Cantidad, bool RegresaAlInventario = true);

/// <summary>
/// Lo que ya pasó con un ticket antes de esta devolución: lo que pagó el cliente y lo que ya se devolvió y se reembolsó. Con esto
/// lo que sale en efectivo nunca pasa de lo que entró (<see cref="CalculoDevolucion.ReembolsoEnEfectivo"/>). De una venta fiada, todo
/// es sin lo fiado: lo fiado se devuelve a la cuenta, no en dinero.
/// </summary>
/// <param name="PagadoCentavos">
/// Lo que pagó en dinero: lo cobrado menos lo fiado. En una venta que se cobró al peso (antes del 2026-12-05), con su redondeo. Sin lo
/// pagado por transferencia (D4, 2026-12-03): eso no sale en efectivo.
/// </param>
/// <param name="DevueltoCentavos">Lo que se devolvió en dinero antes (sin lo que fue a la cuenta ni lo de la transferencia).</param>
/// <param name="ReembolsadoCentavos">Lo que ya salió en efectivo por esas devoluciones.</param>
public sealed record ResumenReembolsos(long PagadoCentavos, long DevueltoCentavos, long ReembolsadoCentavos)
{
    public static ResumenReembolsos De(Venta venta, IEnumerable<Devolucion> anteriores)
    {
        var lista = anteriores.Where(d => d.VentaId == venta.Id).ToList();
        return new ResumenReembolsos(venta.TotalCobradoCentavos - venta.CreditoCentavos - CalculoDevolucion.TransferenciasDe(venta),
            lista.Sum(d => Math.Max(0, d.TotalCentavos - d.AlCreditoCentavos - CalculoDevolucion.DeLaTransferencia(venta, d))),
            lista.Sum(d => d.ReembolsoEfectivoCentavos));
    }
}

/// <summary>
/// Lo de una devolución que no sale de la caja porque se pagó por transferencia (D4, 2026-12-03, que cambia el «en efectivo» del
/// 2026-10-03). En una cancelación, también lo pagado con tarjeta, que se regresa por su medio como siempre.
/// </summary>
/// <param name="PorSuMedioCentavos">Se le regresa al cliente por transferencia (o, al cancelar, por su tarjeta): no sale del cajón.</param>
/// <param name="NoLlegoCentavos">Lo de una transferencia que se rechazó: nunca entró, así que no se regresa.</param>
public sealed record ReembolsoPorMedio(long PorSuMedioCentavos, long NoLlegoCentavos);

/// <summary>
/// Los trabajos que vuelven a estar por cobrar con una devolución (<see cref="CalculoDevolucion.ImpresionesQueLibera"/>).
/// </summary>
/// <param name="Impresiones">Los impresos de la línea «Impresiones» (sin los de <paramref name="ConSuLinea"/>).</param>
/// <param name="Copias">Las copias del panel.</param>
/// <param name="Servicios">Las claves de los servicios registrados cuya línea se devolvió (o todas, al cancelar): sus trabajos.</param>
/// <param name="ConSuLinea">Las claves de los servicios que en esa venta van en su propia línea: no son de «Impresiones».</param>
public sealed record ImpresionesLiberadas(bool Impresiones, bool Copias, IReadOnlyList<string> Servicios, IReadOnlyList<string> ConSuLinea)
{
    public bool Alguna => Impresiones || Copias || Servicios.Count > 0;
}

public static class CalculoDevolucion
{
    /// <summary>
    /// Si con esta devolución (antes de aplicarla) las impresiones del ticket vuelven a estar por cobrar: se cancela el ticket, o su
    /// línea de impresiones queda devuelta completa. Una parte de ella (solo puede llegar de eleventa, la vuelta) no las libera: el
    /// cliente se quedó con las impresiones y se le regresó una parte (2026-10-25, decidido, por revisar).
    /// </summary>
    public static bool LiberaImpresiones(Venta venta, Devolucion devolucion) => ImpresionesQueLibera(venta, devolucion).Alguna;

    /// <summary>
    /// Cuáles se liberan (2026-10-29): las impresiones y las copias del panel van en líneas aparte, y devolver una completa solo
    /// libera lo suyo. Cancelar el ticket libera las dos. Con una sola línea de impresiones (las ventas de antes, cuando las copias
    /// iban en la misma, o un ticket con solo una de las dos), devolverla libera todo lo que se cobró con ella, sea de lo que sea.
    /// <para>
    /// Los servicios registrados van en su propia línea (2026-12-02): devolverla completa libera solo los trabajos de su servicio, y devolver
    /// «Impresiones» no los toca (<see cref="ImpresionesLiberadas.ConSuLinea"/>). Cancelar libera todo.
    /// </para>
    /// </summary>
    public static ImpresionesLiberadas ImpresionesQueLibera(Venta venta, Devolucion devolucion)
    {
        var conSuLinea = venta.Lineas.Select(l => l.ServicioDeImpresiones).OfType<string>().Distinct().ToList();
        if (devolucion.EsCancelacion)
            return new(true, true, conSuLinea, conSuLinea);
        var completas = devolucion.Lineas
            .Select(d => (Devuelta: d, Linea: venta.Lineas.SingleOrDefault(l => l.Id == d.VentaLineaId)))
            .Where(x => x.Linea is { EsDeImpresiones: true } linea && linea.CantidadDevuelta + x.Devuelta.Cantidad >= linea.Cantidad)
            .Select(x => x.Linea!)
            .ToList();
        var servicios = completas.Select(l => l.ServicioDeImpresiones).OfType<string>().Distinct().ToList();
        var deImpresiones = completas.Where(l => l.EsImpresiones).ToList();
        if (deImpresiones.Count > 0 && venta.Lineas.Count(l => l.EsImpresiones) == 1)
            return new(true, true, servicios, conSuLinea);
        return new(deImpresiones.Any(l => !l.EsCopias), deImpresiones.Any(l => l.EsCopias), servicios, conSuLinea);
    }

    /// <summary>
    /// De lo que cuesta lo devuelto de una línea, lo que regresa al inventario de su producto: en la de un servicio registrado (2026-12-02), sin lo
    /// que costaba imprimir sus hojas (<see cref="VentaLinea.CostoDeLasHojasCentavos"/>; el papel regresa aparte, con sus trabajos).
    /// </summary>
    public static long CostoParaElInventario(VentaLinea linea, DevolucionLinea devuelta) =>
        linea.CostoDeLasHojasCentavos <= 0 || !linea.Cantidad.EsPositiva
            ? devuelta.CostoCentavos
            : devuelta.CostoCentavos - Redondeo.Dividir((Int128)linea.CostoDeLasHojasCentavos * devuelta.Cantidad.Milesimas, linea.Cantidad.Milesimas);

    /// <summary>
    /// Arma la devolución de una venta: revisa plazo y cantidades, y calcula importe y costo de cada línea en
    /// proporción a lo vendido. No cambia la venta; eso lo hace <see cref="Aplicar"/>. De una línea cobrada con un 3×2 o un segundo a
    /// mitad (<paramref name="promociones"/>), el importe es lo cobrado menos lo que vale lo que se queda (D13, auditoría 2, A13-02:
    /// <see cref="PromocionPorGrupos"/>); el costo sigue en proporción.
    /// </summary>
    /// <param name="anteriores">Las devoluciones que ya tiene el ticket: con ellas, lo que sale en efectivo no pasa de lo que entró.</param>
    /// <param name="promociones">
    /// Por línea de la venta, la promoción por grupos con que se cobró, si con la de hoy sale el ahorro que guardó
    /// (<see cref="PromocionPorGrupos.De"/>). Las que no están, en proporción.
    /// </param>
    public static Devolucion Armar(
        Venta venta, IReadOnlyList<LineaPorDevolver> lineas, Guid cajaId, Guid turnoId, Guid usuarioId, string motivo, DateTime ahoraUtc,
        IEnumerable<Devolucion>? anteriores = null, IReadOnlyDictionary<Guid, PromocionPorGrupos>? promociones = null)
    {
        if (venta.Estado != EstadoVenta.Pagada)
            throw new InvalidOperationException("Solo se devuelve de un ticket cobrado y no cancelado.");
        if (ahoraUtc - venta.PagadaUtc > TimeSpan.FromDays(Devolucion.DiasParaDevolver))
            throw new InvalidOperationException($"El ticket tiene más de {Devolucion.DiasParaDevolver} días: ya no admite devoluciones.");
        if (string.IsNullOrWhiteSpace(motivo))
            throw new ArgumentException("La devolución lleva motivo.");
        if (lineas.Count == 0 || lineas.Any(l => !l.Cantidad.EsPositiva))
            throw new ArgumentException("Indica qué se devuelve y cuánto.");

        var devolucion = new Devolucion
        {
            VentaId = venta.Id,
            SucursalId = venta.SucursalId,
            CajaId = cajaId,
            TurnoId = turnoId,
            UsuarioId = usuarioId,
            Motivo = motivo.Trim(),
            FechaUtc = ahoraUtc,
        };
        var previas = (anteriores ?? []).Where(d => d.VentaId == venta.Id).ToList();
        foreach (var pedida in lineas.GroupBy(l => l.VentaLineaId))
        {
            var linea = venta.Lineas.SingleOrDefault(l => l.Id == pedida.Key)
                ?? throw new ArgumentException("Esa línea no es de este ticket.");
            var cantidad = new Cantidad(pedida.Sum(p => p.Cantidad.Milesimas));
            if (cantidad > linea.CantidadPorDevolver)
                throw new InvalidOperationException($"De «{linea.Descripcion}» solo quedan {linea.CantidadPorDevolver} por devolver.");
            // Una impresión se devuelve completa (2026-10-25, decidido, por revisar): sus trabajos vuelven a estar por cobrar (los de
            // Control Print, a salir en F2). Una parte no diría cuál: si el cliente se queda con alguno, se vuelve a cobrar desde F2.
            if (linea.EsDeImpresiones && cantidad != linea.CantidadPorDevolver)
                throw new InvalidOperationException($"«{linea.Descripcion}» se devuelve completa: sus impresiones vuelven a estar por cobrar. "
                    + "Si el cliente se queda con alguna, cóbrala otra vez desde F2.");
            devolucion.Lineas.Add(new DevolucionLinea
            {
                DevolucionId = devolucion.Id,
                VentaLineaId = linea.Id,
                Cantidad = cantidad,
                ImporteCentavos = promociones?.GetValueOrDefault(linea.Id) is { } grupos
                    ? grupos.Parte(linea.ImporteCentavos, linea.Cantidad, linea.CantidadDevuelta, cantidad, YaDevuelto(previas, linea.Id))
                    // Con una promoción que ya no dice cuánto valía lo que se queda: en proporción, pero contra lo que de verdad ya salió
                    // (una parte pudo salir con ella), para que la línea siga sumando lo cobrado.
                    : linea.TienePromocion
                        ? ParteDe(linea.ImporteCentavos, linea.CantidadDevuelta, cantidad, linea.Cantidad, YaDevuelto(previas, linea.Id))
                        : ParteDe(linea.ImporteCentavos, linea.CantidadDevuelta, cantidad, linea.Cantidad),
                CostoCentavos = ParteDe(linea.CostoCentavos, linea.CantidadDevuelta, cantidad, linea.Cantidad),
                RegresaAlInventario = pedida.All(p => p.RegresaAlInventario),
            });
        }
        devolucion.TotalCentavos = devolucion.Lineas.Sum(l => l.ImporteCentavos);
        var impresiones = devolucion.Lineas.Where(d => venta.Lineas.Single(l => l.Id == d.VentaLineaId).EsDeImpresiones).Sum(d => d.ImporteCentavos);
        var completa = venta.Lineas.All(l => l.CantidadDevuelta + devolucion.Lineas.Where(d => d.VentaLineaId == l.Id)
            .Aggregate(Cantidad.Cero, (suma, d) => suma + d.Cantidad) >= l.Cantidad);
        // De una venta fiada, lo devuelto baja primero lo que se fió (lo que queda de ello); solo el resto es dinero.
        var alCreditoImpresiones = AlCredito(venta, previas, impresiones, devolucion.TotalCentavos - impresiones, completa, out var alCreditoMercancia);
        devolucion.AlCreditoCentavos = alCreditoImpresiones + alCreditoMercancia;
        var enDinero = Math.Max(0, devolucion.TotalCentavos - devolucion.AlCreditoCentavos);
        // Lo pagado por transferencia no sale de la caja (D4, 2026-12-03) y va antes que el efectivo, como lo fiado: lo que queda de
        // ella cubre primero lo devuelto. El redondeo es solo del efectivo.
        var enEfectivo = enDinero - Math.Min(enDinero, Math.Max(0, TransferenciasDe(venta) - previas.Sum(d => DeLaTransferencia(venta, d))));
        devolucion.ReembolsoEfectivoCentavos = ReembolsoEnEfectivo(ResumenReembolsos.De(venta, previas), enEfectivo, completa);
        devolucion.RedondeoCentavos = devolucion.ReembolsoEfectivoCentavos - enEfectivo;
        return devolucion;
    }

    /// <summary>Lo que ya salió de una línea con las devoluciones de antes: su importe, no lo reembolsado en efectivo.</summary>
    public static long YaDevuelto(IEnumerable<Devolucion> anteriores, Guid ventaLineaId) =>
        anteriores.SelectMany(d => d.Lineas).Where(l => l.VentaLineaId == ventaLineaId).Sum(l => l.ImporteCentavos);

    /// <summary>Lo que se cobró por transferencia en la venta, haya llegado o no.</summary>
    public static long TransferenciasDe(Venta venta) => venta.Cobros.Where(c => c.Forma == FormaPago.Transferencia).Sum(c => c.MontoCentavos);

    /// <summary>
    /// De una devolución (no de una cancelación), lo que tomó de lo pagado por transferencia: lo devuelto en dinero que no salió en
    /// efectivo (sin su redondeo). No se guarda aparte; como lo que una cancelación regresa por su medio, sale de lo guardado. Las de
    /// antes del 2026-12-05 regresaban la transferencia en efectivo: dan cero. De una venta sin transferencia, cero (la que se hizo en
    /// eleventa no sale de esta caja, y no por eso es de una transferencia).
    /// </summary>
    public static long DeLaTransferencia(Venta venta, Devolucion d) =>
        d.EsCancelacion || TransferenciasDe(venta) == 0
            ? 0 : Math.Max(0, d.TotalCentavos - d.AlCreditoCentavos - (d.ReembolsoEfectivoCentavos - d.RedondeoCentavos));

    /// <summary>
    /// Lo que no salió de la caja por cómo se pagó (D4, 2026-12-03): qué se le regresa al cliente por su medio y qué no se regresa
    /// porque la transferencia se rechazó. De una devolución, lo que tomó de la transferencia, primero lo rechazado (nunca entró), con
    /// las devoluciones de antes del ticket ya tomadas; de una cancelación, todo lo pagado con tarjeta o transferencia.
    /// </summary>
    /// <param name="todas">Las devoluciones del ticket (esta incluida o no): cuentan las de antes de esta.</param>
    public static ReembolsoPorMedio PorSuMedio(Venta venta, Devolucion devolucion, IEnumerable<Devolucion> todas)
    {
        var transferencias = venta.Cobros.Where(c => c.Forma == FormaPago.Transferencia).ToList();
        var rechazado = transferencias.Where(c => c.Verificacion == Verificacion.Rechazada).Sum(c => c.MontoCentavos);
        if (devolucion.EsCancelacion)
            return new(venta.Cobros.Where(c => c.Forma is FormaPago.Tarjeta or FormaPago.Transferencia).Sum(c => c.MontoCentavos) - rechazado, rechazado);
        var parte = DeLaTransferencia(venta, devolucion);
        var antes = todas.Where(d => d.VentaId == venta.Id && d.Id != devolucion.Id
                && (d.FechaUtc < devolucion.FechaUtc || d.FechaUtc == devolucion.FechaUtc && d.Id.CompareTo(devolucion.Id) < 0))
            .Sum(d => DeLaTransferencia(venta, d));
        var noLlego = Math.Clamp(rechazado - antes, 0, parte);
        return new(parte - noLlego, noLlego);
    }

    /// <summary>
    /// Si con esta devolución (o cancelación) se regresa por transferencia algo de una que sigue por verificar: entonces lo autoriza
    /// quien verifica transferencias (D4, 2026-12-03).
    /// </summary>
    public static bool RegresaUnaPorVerificar(Venta venta, Devolucion devolucion, IEnumerable<Devolucion> todas) =>
        venta.Cobros.Any(c => c.Forma == FormaPago.Transferencia && c.Verificacion == Verificacion.PorVerificar)
        && PorSuMedio(venta, devolucion, todas).PorSuMedioCentavos > 0;

    /// <summary>
    /// Cuánto de esta devolución baja la cuenta del cliente, con la misma regla con que se cobró: lo fiado cubrió primero
    /// las impresiones (como todo lo que no es efectivo) y el resto, la mercancía. Cada parte toma de lo suyo que quede, y
    /// la que completa el ticket toma todo lo que falta (los importes repartidos en proporción pueden sumar un centavo
    /// menos). Así lo devuelto a la cuenta suma lo fiado.
    /// </summary>
    /// <returns>Lo que va a la cuenta por las impresiones; en <paramref name="alCreditoMercancia"/>, lo de la mercancía.</returns>
    private static long AlCredito(Venta venta, List<Devolucion> previas, long impresiones, long mercancia, bool completa, out long alCreditoMercancia)
    {
        var fiado = venta.CreditoCentavos;
        var lineasImpresiones = venta.Lineas.Where(l => l.EsDeImpresiones).Select(l => l.Id).ToHashSet();
        var reservaImpresiones = Math.Min(fiado, venta.Lineas.Where(l => l.EsDeImpresiones).Sum(l => l.ImporteCentavos));
        long usadoImpresiones = 0, usadoMercancia = 0;
        foreach (var d in previas)
        {
            var deImpresiones = Math.Min(d.Lineas.Where(l => lineasImpresiones.Contains(l.VentaLineaId)).Sum(l => l.ImporteCentavos), d.AlCreditoCentavos);
            usadoImpresiones += deImpresiones;
            usadoMercancia += d.AlCreditoCentavos - deImpresiones;
        }
        var quedaImpresiones = Math.Max(0, reservaImpresiones - usadoImpresiones);
        var quedaMercancia = Math.Max(0, fiado - reservaImpresiones - usadoMercancia);
        alCreditoMercancia = completa ? quedaMercancia : Math.Min(mercancia, quedaMercancia);
        return completa ? quedaImpresiones : Math.Min(impresiones, quedaImpresiones);
    }

    /// <summary>
    /// Lo que sale en efectivo, exacto y acumulado por ticket (2026-12-05: sin el redondeo al peso): lo devuelto en dinero hasta
    /// ahora, con esto, sin pasar de lo que pagó el cliente, menos lo que ya se reembolsó. Al devolver lo último sale todo lo que
    /// falta de lo que pagó. Así la suma de los reembolsos es lo que entró, también de una venta que se cobró al peso antes del
    /// 2026-12-05: sus parciales salen exactas sin pasar de lo que entró, y la que completa el ticket lleva el redondeo (+ o −). Lo
    /// que se pagó con tarjeta también sale en efectivo, exacto; lo pagado por transferencia no (D4, 2026-12-03).
    /// </summary>
    /// <param name="totalCentavos">Lo que se devuelve ahora en efectivo (sin lo que va a la cuenta ni lo de la transferencia).</param>
    public static long ReembolsoEnEfectivo(ResumenReembolsos antes, long totalCentavos, bool completaElTicket)
    {
        var objetivo = completaElTicket ? antes.PagadoCentavos : Math.Min(antes.DevueltoCentavos + totalCentavos, antes.PagadoCentavos);
        return Math.Max(0, objetivo - antes.ReembolsadoCentavos);
    }

    /// <summary>Cancelación: todo lo que queda por devolver; se reembolsa en efectivo solo lo que se pagó en efectivo.</summary>
    public static Devolucion ArmarCancelacion(Venta venta, Guid turnoId, Guid usuarioId, string motivo, DateTime ahoraUtc)
    {
        if (venta.Estado != EstadoVenta.Pagada)
            throw new InvalidOperationException("Solo se cancela un ticket cobrado.");
        if (venta.TurnoId != turnoId)
            throw new InvalidOperationException("Solo se cancela en el mismo turno en que se cobró; después, es devolución.");
        if (venta.Lineas.Any(l => l.CantidadDevuelta.EsPositiva))
            throw new InvalidOperationException("El ticket ya tiene devoluciones: devuelve lo que falta en lugar de cancelar.");

        var devolucion = Armar(venta, venta.Lineas.Select(l => new LineaPorDevolver(l.Id, l.Cantidad)).ToList(), venta.CajaId, turnoId, usuarioId, motivo, ahoraUtc);
        devolucion.EsCancelacion = true;
        // Sale lo que entró en efectivo (con su redondeo, si se cobró al peso antes del 2026-12-05: se revierte completo). Lo fiado
        // se quita completo de la cuenta.
        devolucion.ReembolsoEfectivoCentavos = venta.Cobros.Where(c => c.Forma == FormaPago.Efectivo).Sum(c => c.MontoCentavos);
        devolucion.RedondeoCentavos = venta.RedondeoCentavos;
        devolucion.AlCreditoCentavos = venta.CreditoCentavos;
        return devolucion;
    }

    /// <summary>Anota en la venta lo devuelto (y la cancela si es cancelación).</summary>
    public static void Aplicar(Venta venta, Devolucion devolucion)
    {
        foreach (var d in devolucion.Lineas)
        {
            var linea = venta.Lineas.Single(l => l.Id == d.VentaLineaId);
            linea.CantidadDevuelta += d.Cantidad;
        }
        if (devolucion.EsCancelacion)
            venta.Cancelar(devolucion.UsuarioId, devolucion.Motivo, devolucion.FechaUtc);
    }

    /// <summary>
    /// Lo que le toca a lo que se devuelve ahora, en proporción a lo vendido y redondeado sobre lo acumulado: lo de lo devuelto
    /// hasta ahora con esto, menos lo de lo devuelto antes. Así, devolver de una en una las tres piezas de un 3×2 de $20.00 da
    /// $6.67, $6.66 y $6.67 (suman lo cobrado; antes, $20.01), y lo que completa la línea toma justo lo que le falta. Devolver
    /// la línea completa de una vez da su importe, como siempre. La ventana de devoluciones calcula igual el monto que autoriza,
    /// y el puente, lo que se devuelve en eleventa de una venta de la caja 2 (la vuelta, 2026-10-24).
    /// </summary>
    /// <param name="total">El importe (o el costo) de la línea.</param>
    /// <param name="antes">Lo que ya se devolvió de la línea, en sus presentaciones.</param>
    /// <param name="parte">Lo que se devuelve ahora.</param>
    /// <param name="todo">Lo que se vendió.</param>
    public static long ParteDe(long total, Cantidad antes, Cantidad parte, Cantidad todo) =>
        Acumulado(total, antes + parte, todo) - Acumulado(total, antes, todo);

    /// <summary>
    /// La misma regla cuando lo que ya salió de la línea se sabe en dinero y pudo no salir con ella (un ticket de eleventa: lo que
    /// eleventa devolvió allá, con su redondeo): lo de lo devuelto hasta ahora con esto, menos lo que de verdad ya salió, sin
    /// pasarse de lo que le queda. Así lo devuelto suma siempre lo que le toca a lo devuelto, y lo que completa la línea es
    /// justo lo que le queda. Es la del puente con los tickets de eleventa (la ida), también en la ventana que pide la
    /// autorización (2026-10-24: antes redondeaba cada parte por su lado y dos de tres salían un centavo arriba).
    /// </summary>
    /// <param name="yaDevuelto">Lo que ya salió de la línea: lo que no le queda de <paramref name="total"/>.</param>
    public static long ParteDe(long total, Cantidad antes, Cantidad parte, Cantidad todo, long yaDevuelto) =>
        Math.Clamp(Acumulado(total, antes + parte, todo) - yaDevuelto, 0, Math.Max(0, total - yaDevuelto));

    private static long Acumulado(long total, Cantidad devuelto, Cantidad todo) =>
        devuelto >= todo ? total : Redondeo.Dividir((Int128)total * devuelto.Milesimas, todo.Milesimas);
}
