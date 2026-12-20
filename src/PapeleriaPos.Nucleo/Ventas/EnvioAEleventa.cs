namespace PapeleriaPos.Nucleo.Ventas;

public enum EstadoEnvioEleventa
{
    /// <summary>Todavía no entra a eleventa: se vuelve a intentar.</summary>
    Pendiente,
    Enviada,
    /// <summary>Eleventa no la entendería (por ejemplo, no fue en efectivo): no se manda sola, alguien la revisa.</summary>
    PorRevisar,
    /// <summary>Ya no hace falta: la venta se canceló antes de llegar a eleventa (y con ella, lo que dependía de ella).</summary>
    Descartada,
    /// <summary>
    /// Alguien ya lo dejó en eleventa a mano (lo registró allá, o allá ya estaba): no se manda, y la lectura de eleventa ya
    /// no lo descuenta de la existencia.
    /// </summary>
    AMano,
}

/// <summary>
/// Por qué algo de la bandeja quedó por revisar (revisión del 2026-10-17): con eso, la vuelta sabe si una devolución que
/// llega de eleventa puede ser la anotación a mano de una de aquí.
/// </summary>
public enum MotivoPorRevisar
{
    /// <summary>Otra cosa: no fue en efectivo, se dejó una venta que no llegó…</summary>
    Otro,

    /// <summary>
    /// No se puede mandar solo y no está en eleventa: se anota a mano allá (es de otro turno o de otra caja de eleventa, su
    /// turno ya se cortó, hay dos turnos abiertos, se perdió al restaurar un respaldo, o alguien lo dejó para revisarlo a mano).
    /// </summary>
    AnotarAMano,

    /// <summary>Choca con lo que eleventa ya tiene (el ticket ya está cancelado, ya no le queda eso por devolver): no se anota, se revisa.</summary>
    EleventaYaLoTenia,
}

public enum TipoEnvioEleventa
{
    Venta,
    Cancelacion,
    /// <summary>Una devolución de parte del ticket.</summary>
    Devolucion,
    /// <summary>El corte Z de la caja nueva: cierra el turno de eleventa.</summary>
    CierreDeTurno,
    /// <summary>Una entrada (F7) o salida (F8) de efectivo.</summary>
    MovimientoDeCaja,

    /// <summary>
    /// La devolución en la caja nueva de un ticket que se cobró en eleventa (la ida, <see cref="DevolucionDeEleventa"/>).
    /// </summary>
    DevolucionDeEleventa,

    /// <summary>
    /// La diferencia de un producto de un conteo del celular aceptado en el piloto (2026-11-27): va a eleventa como un ajuste de
    /// inventario (<see cref="EnvioAEleventa.ConteoRenglonId"/>). No lleva turno ni depende de nada más de la bandeja.
    /// </summary>
    AjusteDeConteo,

    /// <summary>
    /// Un producto del catálogo hacia eleventa (docs/propuestas/central-catalogo-unico.md, paso A3; terminar el puente, secciones 5 y 6): pone en
    /// eleventa lo que dice aquí la variante (<see cref="EnvioAEleventa.VarianteId"/>) al momento de mandarlo, no lo que decía al
    /// entrar a la bandeja. Si allá no está, la da de alta; si está, le cambia el nombre, el departamento, el precio, el mayoreo y el
    /// costo; si aquí ya no se vende, la da de baja. Por eso no se repite: mandarlo dos veces deja lo mismo. No lleva turno ni
    /// depende de nada más de la bandeja.
    /// </summary>
    Producto,

    /// <summary>
    /// Un departamento ya emparejado con uno de eleventa: su nombre, o el borrado suave si aquí se desactivó (<see cref="EnvioAEleventa.DepartamentoId"/>).
    /// Desde terminar el puente (sección 5, «Solo en altas») ya no se manda: se descarta. Crear uno que falta allá va con el alta que lo necesita.
    /// </summary>
    Departamento,

    /// <summary>
    /// Lo que se recibió en el POS con el «Interruptor con eleventa» prendido (docs/propuestas/recibir-mercancia-con-eleventa.md, R2): una
    /// compra cerrada, una factura recibida o una entrada de «Agregar inventario» (<see cref="EnvioAEleventa.CompraId"/> o
    /// <see cref="EnvioAEleventa.EntradaInventarioId"/>). Va a eleventa como su F4: un recibo por producto, todos o ninguno. Lo que lleva
    /// está en <see cref="RecepcionEleventaRenglon"/>. No lleva turno ni depende de nada más de la bandeja.
    /// </summary>
    Recepcion,

    /// <summary>
    /// La apertura de un paquete en el POS con el «Interruptor con eleventa» prendido (docs/propuestas/puente-terminacion.md, sección 4; PR 4):
    /// <see cref="EnvioAEleventa.AperturaPaqueteId"/>. Va a eleventa como dos ajustes en una sola transacción (baja el paquete y suben las
    /// piezas). Lo que lleva está en <see cref="AperturaEleventa"/>. No lleva turno ni depende de nada más de la bandeja.
    /// </summary>
    AperturaDePaquete,

    /// <summary>
    /// La existencia inicial que se le manda a eleventa justo después de un alta que insertó de verdad (docs/propuestas/puente-terminacion.md,
    /// sección 3.4, G1/M1/M2; PR 5): un ajuste relativo guardado como «del POS» para que los conteos del celular no lo descarten. Lo que
    /// lleva está en <see cref="ExistenciaInicialEleventa"/>. No lleva turno ni depende de nada más de la bandeja.
    /// </summary>
    ExistenciaInicial,
}

/// <summary>Lo que se sabe de cada tipo de envío sin abrirlo.</summary>
public static class TiposDeEnvioEleventa
{
    /// <summary>
    /// Lo que no lleva turno ni ticket en eleventa (un ajuste, el catálogo, una recepción, una apertura de paquete): no espera detrás de lo que detiene a su caja ni
    /// la detiene, no abre el turno del puente, no hace esperar al corte para cerrarlo y va a nombre del cajero de la configuración.
    /// </summary>
    public static bool SinTurno(this TipoEnvioEleventa tipo) => Todos.Contains(tipo);

    /// <summary>Los de <see cref="SinTurno"/>, como lista: para las consultas a la base.</summary>
    public static IReadOnlyList<TipoEnvioEleventa> Todos { get; } =
        [TipoEnvioEleventa.AjusteDeConteo, TipoEnvioEleventa.Producto, TipoEnvioEleventa.Departamento, TipoEnvioEleventa.Recepcion, TipoEnvioEleventa.AperturaDePaquete, TipoEnvioEleventa.ExistenciaInicial];
}

/// <summary>
/// La bandeja de salida hacia eleventa durante el piloto en la caja 2 (docs/migracion-eleventa.md, «Mandar cada
/// venta», «Cancelar, devolver y cerrar el turno» y «Entradas y salidas de dinero»): un renglón por venta, cancelación,
/// devolución, entrada o salida de efectivo o cierre de turno, guardado en la misma transacción que la operación, así
/// nada se queda sin mandar aunque se apague la caja justo después. Se mandan en el orden en que pasaron: una devolución
/// nunca llega antes que su venta, ni un turno se cierra antes de que lleguen sus ventas, entradas y salidas.
/// </summary>
public class EnvioAEleventa
{
    public Guid Id { get; set; } = Ids.Nuevo();
    public TipoEnvioEleventa Tipo { get; set; }

    /// <summary>La venta (también la de una cancelación o devolución).</summary>
    public Guid? VentaId { get; set; }

    public Guid? DevolucionId { get; set; }

    /// <summary>El turno de la caja nueva que se cerró (solo el cierre).</summary>
    public Guid? TurnoId { get; set; }

    /// <summary>La entrada o salida de efectivo.</summary>
    public Guid? MovimientoId { get; set; }

    /// <summary>La devolución de un ticket de eleventa (la ida).</summary>
    public Guid? DevolucionDeEleventaId { get; set; }

    /// <summary>El renglón del conteo del celular cuya diferencia va a eleventa como ajuste (<see cref="TipoEnvioEleventa.AjusteDeConteo"/>).</summary>
    public Guid? ConteoRenglonId { get; set; }

    /// <summary>La variante del catálogo que se pone al día en eleventa (<see cref="TipoEnvioEleventa.Producto"/>).</summary>
    public Guid? VarianteId { get; set; }

    /// <summary>El departamento que se pone al día en eleventa (<see cref="TipoEnvioEleventa.Departamento"/>).</summary>
    public Guid? DepartamentoId { get; set; }

    /// <summary>La compra (cerrada a ciegas o recibida con su factura) que va a eleventa como recepción (<see cref="TipoEnvioEleventa.Recepcion"/>).</summary>
    public Guid? CompraId { get; set; }

    /// <summary>La entrada de «Agregar inventario» (o de «¿Cuántas hay?» al dar de alta) que va a eleventa como recepción.</summary>
    public Guid? EntradaInventarioId { get; set; }

    /// <summary>La apertura de un paquete que va a eleventa como dos ajustes (<see cref="TipoEnvioEleventa.AperturaDePaquete"/>).</summary>
    public Guid? AperturaPaqueteId { get; set; }

    /// <summary>
    /// A nombre de quién va en eleventa (2026-10-25): el <c>USUARIOS.ID</c> de eleventa de quien lo hizo aquí
    /// (<see cref="Usuarios.Usuario.EleventaId"/>), tomado al ponerlo en la bandeja, para que lo que pase después (un cambio de
    /// nombre, otro número) no le cambie el dueño a lo que ya pasó. Vacío si quien lo hizo no viene de eleventa (o es de antes
    /// de esto, o es el cierre de un turno, que allá no lleva usuario): va a nombre del cajero de la configuración
    /// (<c>Eleventa:Cajero</c>) y queda en el registro del servicio.
    /// </summary>
    public int? CajeroEleventa { get; set; }

    public EstadoEnvioEleventa Estado { get; set; }
    public DateTime CreadoUtc { get; set; }

    public int Intentos { get; set; }

    /// <summary>
    /// Lo del catálogo (producto o departamento): cuántas veces eleventa lo rechazó (no la red, el tiempo, la configuración ni un choque de
    /// candados). Guardado aquí, para que reiniciar el servicio no vuelva a contar desde cero: al quinto, queda por revisar.
    /// </summary>
    public int Rechazos { get; set; }
    public DateTime? UltimoIntentoUtc { get; set; }

    /// <summary>Por qué no entró la última vez (o por qué queda por revisar), dicho para la tienda.</summary>
    public string? Error { get; set; }

    /// <summary>Por qué quedó por revisar, si quedó.</summary>
    public MotivoPorRevisar? PorRevisarPorque { get; set; }

    /// <summary>Cuándo quedó por revisar.</summary>
    public DateTime? PorRevisarUtc { get; set; }

    public DateTime? EnviadaUtc { get; set; }

    /// <summary><c>VENTATICKETS.ID</c> en eleventa (la venta).</summary>
    public int? TicketEleventa { get; set; }

    /// <summary>El folio que le dio eleventa a la venta: es el que lleva el ticket impreso si llegó a tiempo.</summary>
    public int? FolioEleventa { get; set; }

    /// <summary>Otra caja de eleventa cobró con el mismo folio en el mismo instante: queda para revisarlo.</summary>
    public bool FolioRepetido { get; set; }

    /// <summary>
    /// Lo que quedó en eleventa: <c>DEVOLUCIONES.ID</c> de una cancelación o devolución (también la de un ticket de
    /// eleventa), <c>CORTE_MOVIMIENTOS.ID</c> de una entrada o salida, <c>TURNOS.ID</c> de un cierre,
    /// <c>INVENTARIO_AJUSTES.ID</c> del ajuste de un conteo, <c>PRODUCTOS.ID</c> de un producto, <c>DEPARTAMENTOS.ID</c> de un departamento. Una
    /// recepción lleva un recibo por producto: van en <see cref="RecepcionEleventaRenglon.ReciboEleventa"/>.
    /// </summary>
    public int? IdEleventa { get; set; }

    /// <summary>
    /// Con turno propio, el turno del puente (<see cref="TurnoPropioDeEleventa.Id"/>) al que fue su último intento: el que escribió o el que
    /// lo encontró allá («ya estaba» deja el del intento que lo escribió). Con esto se sabe qué turnos del POS escribieron en cada turno del
    /// puente y qué pudo quedar allá sin confirmarse, sin comparar horas (auditoría 2, A11-61). Vacío si no se ha intentado, si no lleva
    /// turno (<see cref="TiposDeEnvioEleventa.SinTurno"/>), sin turno propio, o si eleventa lo perdió al restaurarse.
    /// </summary>
    public Guid? TurnoPropioId { get; set; }
}
