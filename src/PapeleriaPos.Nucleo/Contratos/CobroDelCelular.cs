using PapeleriaPos.Nucleo.Ventas;

namespace PapeleriaPos.Nucleo.Contratos;

// El celular cobra (dueño, 2026-11-22; docs/celular-como-caja.md, «Cobrar en el celular»): el ticket armado en el celular se cobra en
// una sola llamada, en el turno abierto de una caja de su sucursal. Como al mandarlo, el celular solo dice qué y cuánto: los precios y
// las promociones los pone el servicio con su catálogo, nunca el celular. Cotizar es el mismo cálculo sin cobrar.

/// <summary>Lo que manda el celular para cobrar un ticket (<c>POST /api/cajas/{id}/cobrar</c>) o cotizarlo (<c>…/cotizar</c>).</summary>
/// <param name="Id">
/// Lo pone el celular, uno por ticket: es el Id de la venta. Si la respuesta no llega y lo manda otra vez, no se cobra dos veces: contesta
/// la venta que ya quedó (<see cref="CobroDelCelularDto.YaCobrada"/>). Al cotizar puede ir vacío.
/// </param>
/// <param name="Renglones">Como al mandarlo a una caja: productos por variante o código, o artículos comunes con su precio.</param>
/// <param name="Cobros">
/// Cómo paga: efectivo (el monto es lo que entregó el cliente), tarjeta (exacta, con su referencia si se quiere) o transferencia
/// (exacta; queda por verificar). Al cotizar es opcional: con él, dice cuánto falta o cuánto es el cambio.
/// </param>
/// <param name="Caja">
/// La caja en cuyo turno entra el cobro (de <c>para-mandar</c>, las de <c>turnoAbierto</c>). Vacía: la única de la sucursal con turno
/// abierto. No se llama <c>CajaId</c>: ese nombre, en el cuerpo, es el de quien llama.
/// </param>
/// <param name="CajeroId">
/// Quién cobra: el usuario que entró en el celular (<c>POST /api/sesion</c>). Vacío: el cajero del turno donde entra el cobro.
/// </param>
/// <param name="TotalVisto">
/// El total que el celular le enseñó al cliente (sin redondeo). Si viene y el del servicio es otro (cambió un precio o una promoción
/// después de su copia), no se cobra: 409 <c>total-distinto</c>, para revisarlo con el cliente.
/// </param>
/// <param name="Imprimir">
/// Si su ticket sale en la impresora de la caja donde entra (paso 11): <c>true</c>, sí; <c>false</c>, no; vacío (una app de antes), lo
/// que diga «Imprimir lo que cobra el celular» de Configuración › Ticket. Al cotizar no se usa.
/// </param>
/// <param name="Impresiones">
/// Las impresiones del módulo que lleva el ticket (2026-11-28; de <c>GET /api/cajas/{id}/impresiones</c>): van en su línea «Impresiones» (las
/// copias del panel en «Copias»), al precio del servicio, sin redondear. Al cobrar, si alguna ya no está por cobrar, 409 <c>impresiones</c>.
/// </param>
/// <param name="ImpresionesControlPrint">
/// Las tarjetas de Control Print, con el precio que vio el celular (como <c>SolicitudCobro</c>): al cobrar se revisan allá; si cambió algo,
/// 409 <c>control-print</c>.
/// </param>
public sealed record SolicitudCobroDelCelular(
    Guid Id, IReadOnlyList<RenglonMandado> Renglones, IReadOnlyList<CobroSolicitado>? Cobros = null, Guid? Caja = null, Guid? CajeroId = null,
    long? TotalVisto = null, bool? Imprimir = null, IReadOnlyList<Guid>? Impresiones = null,
    IReadOnlyList<ImpresionDeControlPrintSolicitada>? ImpresionesControlPrint = null);

/// <summary>Un renglón del ticket como lo cobra el servicio: con su precio, su importe y su promoción o su mayoreo.</summary>
/// <param name="ArticuloComun">Sin variante: descripción y precio a mano, sin inventario.</param>
/// <param name="Impresiones">
/// La línea «Impresiones» o «Copias» (2026-11-28), o la de un servicio registrado con su producto (2026-12-02): no es artículo común ni se
/// redondea, y sale de los trabajos.
/// </param>
public sealed record RenglonCotizadoDto(
    Guid? VarianteId, Guid? PresentacionId, string Descripcion, long CantidadMilesimas, long PrecioCentavos, long ImporteCentavos,
    long AhorroMayoreoCentavos, long AhorroPromocionCentavos, string? Promocion, bool ArticuloComun, bool Impresiones = false);

/// <summary>Con los cobros que se mandaron: lo que se cobra en efectivo (exacto), lo que falta o el cambio.</summary>
/// <param name="SinEfectivoCentavos">Lo de tarjeta y transferencia: exacto.</param>
/// <param name="EfectivoCentavos">Lo que se cobra en efectivo, exacto (0 si tarjeta y transferencia cubren todo).</param>
/// <param name="RedondeoCentavos">
/// Cero: el efectivo va exacto desde el 2026-12-05. Se queda para la app de antes, que enseña el redondeo solo si no es cero.
/// </param>
/// <param name="RecibidoCentavos">El efectivo que entregó el cliente.</param>
public sealed record PagoCotizadoDto(
    long SinEfectivoCentavos, long EfectivoCentavos, long RedondeoCentavos, long RecibidoCentavos, long FaltanCentavos, long CambioCentavos);

/// <summary>
/// <c>POST /api/cajas/{id}/cotizar</c>: el ticket con los precios y las promociones de hoy del servicio, sin cobrar. Es el mismo cálculo que
/// el cobro (la misma función), así que no se separan.
/// </summary>
/// <param name="TotalCentavos">Exacto: la suma de los renglones, con IVA. Es el que se paga con tarjeta o transferencia.</param>
/// <param name="EfectivoCentavos">Lo que se cobra si todo es en efectivo: el total, exacto (2026-12-05; antes, al peso).</param>
/// <param name="RedondeoCentavos"><paramref name="EfectivoCentavos"/> menos <paramref name="TotalCentavos"/>: cero desde el 2026-12-05.</param>
/// <param name="Pago">Solo si se mandaron cobros.</param>
/// <param name="ImpresionesCentavos">Lo de las impresiones y las copias (2026-11-28) y lo de los servicios registrados (2026-12-02), ya dentro del total.</param>
public sealed record CotizacionDelCelularDto(
    IReadOnlyList<RenglonCotizadoDto> Lineas, int Renglones, decimal Articulos, long TotalCentavos, long EfectivoCentavos, long RedondeoCentavos,
    PagoCotizadoDto? Pago, long ImpresionesCentavos = 0);

/// <summary><c>POST /api/cajas/{id}/cobrar</c>: la venta cobrada, con su folio y el cambio.</summary>
/// <param name="Folio">El del POS, de la serie de la caja donde entró (como cualquier venta en línea de esa caja).</param>
/// <param name="FolioEleventa">En el piloto, el que le dio eleventa si contestó a tiempo; si no, se le manda después y aquí va vacío.</param>
/// <param name="CajaId">La caja en cuyo turno entró (su corte cuenta el efectivo).</param>
/// <param name="TotalCentavos">Exacto, con IVA.</param>
/// <param name="RedondeoCentavos">
/// El del efectivo al peso: lo que pagó el cliente es el total más esto. Cero desde el 2026-12-05; una venta de antes que ya estaba
/// (<paramref name="YaCobrada"/>) lo trae como se cobró.
/// </param>
/// <param name="CobradoCentavos">El total más el redondeo.</param>
/// <param name="RecibidoCentavos">El efectivo que entregó el cliente (0 sin efectivo).</param>
/// <param name="YaCobrada">El Id ya era una venta (se perdió la respuesta, o ya se cobró en una caja): es esa, como se cobró, y no se cobró otra vez.</param>
/// <param name="Ticket">El ticket como lo imprime la caja (para enseñarlo o compartirlo); el celular nunca le habla a la impresora.</param>
/// <param name="Impresion">Qué pasó con su ticket en la impresora de la caja (paso 11): salió, va en camino o por qué no.</param>
/// <param name="Cancelada">
/// Con <paramref name="YaCobrada"/>: esa venta se cobró y después la cancelaron en una caja. El celular no la vuelve a cobrar (el mismo Id
/// siempre contesta esta) y dice lo que pasó (auditoría 2, revisión del #325). Una app de antes no lo lee: la ve como cobrada.
/// </param>
public sealed record CobroDelCelularDto(
    Guid Id, string Folio, int? FolioEleventa, Guid CajaId, string Caja, string Cajero, int Renglones, decimal Articulos, long TotalCentavos,
    long RedondeoCentavos, long CobradoCentavos, long RecibidoCentavos, long CambioCentavos, IReadOnlyList<CobroTicketDto> Cobros, bool YaCobrada,
    TicketDto Ticket, ImpresionDelCelularDto? Impresion = null, bool Cancelada = false);

/// <summary>
/// <c>GET /api/cajas/{id}/cobrar/{ticketId}</c> (auditoría 2, A5-01): si el ticket con ese Id ya es una venta. El celular pregunta cuando un
/// cobro suyo se quedó sin respuesta, antes de cobrar el ticket de otra forma. No cobra ni imprime nada.
/// </summary>
/// <param name="Id">El Id por el que se preguntó.</param>
/// <param name="Cobrado">
/// <c>true</c>: ya es una venta (se cobró en el celular o en una caja), y <paramref name="Venta"/> es como la contesta el cobro repetido. <c>false</c>:
/// no hay ninguna venta con ese Id en esta base ahora. La app solo concluye «no se cobró» con un <c>false</c> que llegó en esta respuesta.
/// </param>
/// <param name="Venta">La venta como la contesta el cobro con <see cref="CobroDelCelularDto.YaCobrada"/>; vacía si no se cobró.</param>
public sealed record EstadoDelCobroDto(Guid Id, bool Cobrado, CobroDelCelularDto? Venta);
