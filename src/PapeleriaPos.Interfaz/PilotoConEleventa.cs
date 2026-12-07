namespace PapeleriaPos.Interfaz;

/// <summary>
/// Lo que la caja dice en el piloto con eleventa (decisión del dueño, 2026-10-12): mientras el servicio manda las ventas a
/// eleventa (<see cref="Nucleo.Contratos.EstadoServicioDto.PilotoEleventa"/>), la caja solo cobra y devuelve en efectivo
/// y su corte se hace en eleventa. Con turno propio (<see cref="Nucleo.Contratos.EstadoServicioDto.TurnoPropioEleventa"/>,
/// 2026-11-28) lo del corte ya no aplica: el corte, el aviso de retiro y cancelar en el mismo turno son los de siempre
/// (<see cref="CascadaTurnoPropio"/>); lo de solo efectivo sigue.
/// La pantalla ya no ofrece la tarjeta, la transferencia, el crédito, el saldo a favor ni el pago mixto, ni los abonos o
/// devolver saldos a favor; el servicio también los rechaza. Tampoco ofrece el corte (el servicio rechaza el de cierre),
/// ni el aviso de retiro (el cajón es de las dos y el turno de esta caja no se cierra aquí), ni cancelar un ticket de otro
/// día (el servicio también lo rechaza). Las pantallas lo reciben como valor en cascada <see cref="Cascada"/>. Los textos son los mismos que los del servicio
/// (SoloEfectivoEnElPiloto y CorteEnElPiloto, en el puente, que la caja no conoce): con o sin conexión, la cajera lee lo
/// mismo; una prueba lo revisa. Solo sirve para convivir con eleventa: se quita al dejarlo.
/// </summary>
public static class PilotoConEleventa
{
    /// <summary>El nombre del valor en cascada que pone la pantalla de venta (y la raíz de la caja, para el corte).</summary>
    public const string Cascada = "PilotoEleventa";

    /// <summary>
    /// El nombre del valor en cascada que dice que, en el piloto, el corte de esta caja se hace aquí y no en eleventa: la caja tiene
    /// allá su propia caja y su propio turno (<c>Eleventa:TurnoPropio</c>, 2026-11-28). Sin él (falso), el corte se hace en eleventa,
    /// como hasta ahora. Lo de solo efectivo sigue con <see cref="Cascada"/>.
    /// </summary>
    public const string CascadaTurnoPropio = "TurnoPropioEleventa";

    /// <summary>Junto a «Pagó con»: en lugar de los botones de las otras formas.</summary>
    public const string SoloEfectivo = "Solo efectivo (piloto con eleventa)";

    public const string NoSeCobra =
        "Mientras dure el piloto con eleventa, esta caja solo cobra en efectivo: sin tarjeta, transferencia, crédito ni saldo a favor. Cóbralo todo en efectivo.";

    public const string NoSeAbona =
        "Mientras dure el piloto con eleventa, esta caja no recibe abonos: eleventa no los tiene y su corte no cuadraría.";

    public const string NoSeDevuelveSaldo =
        "Mientras dure el piloto con eleventa, esta caja no devuelve saldos a favor: eleventa no los tiene y su corte no cuadraría.";

    public const string SoloSeDevuelveEfectivo = "Mientras dure el piloto con eleventa, esta caja solo devuelve en efectivo lo que se cobró en efectivo.";

    /// <summary>
    /// En la ventana de devoluciones, cuando lo marcado es todo lo que le queda al ticket (2026-10-24): el puente lo escribe en
    /// eleventa como cancelación, como lo hace la tienda allá (eleventa nunca deja un ticket vendido en cero). Aquí cuenta como
    /// devolución.
    /// </summary>
    public const string DevolverTodoCancela =
        "Así se devuelve todo lo que le queda al ticket: en eleventa queda cancelado, como cuando la tienda lo cancela allá.";

    /// <summary>
    /// En lugar del corte (el parcial y el de cierre), con o sin conexión; y al salir y al cerrar la ventana de la caja,
    /// para recordarlo: eleventa sigue abierto en la caja 2 y las dos venden en su mismo turno (2026-10-12).
    /// </summary>
    public const string CorteEnEleventa = "Mientras dure el piloto, el corte de esta caja se hace en eleventa.";

    /// <summary>Al cerrar o al salir: lo de siempre y, si algo no ha subido, que el corte de eleventa todavía no lo va a contar.</summary>
    public static string CorteAlCerrar(int porSubir) => porSubir > 0
        ? $"{CorteEnEleventa} Hay {porSubir} {(porSubir == 1 ? "operación que todavía no llega" : "operaciones que todavía no llegan")} a eleventa: si haces el corte ahora, no las va a contar; avisa al dueño."
        : CorteEnEleventa;

    /// <summary>En el corte del día (2026-10-14): se ve, pero el día no se cierra aquí.</summary>
    public const string CorteDelDiaEnEleventa =
        "Mientras dure el piloto, el día se cierra con el corte de eleventa: aquí solo se ve lo de esta caja.";

    /// <summary>
    /// En las entradas y salidas del turno (F7/F8, 2026-10-22): van a eleventa, y no se sabe cómo anota eleventa una cancelada.
    /// La misma del servicio (RegistroCaja.NoSeCancelaEnElPiloto).
    /// </summary>
    public const string NoSeCancelaMovimiento =
        "Mientras dure el piloto con eleventa, las entradas y salidas van a eleventa y aquí no se cancelan: no se sabe cómo anota eleventa "
        + "una cancelada. Si te equivocaste, haz la contraria (F7 o F8).";

    /// <summary>
    /// En los reportes de ventas (entrega 9, 2026-10-22): la base de la caja 2 solo tiene lo suyo, y el historial de eleventa
    /// que trae es de toda la tienda, así que no se mezclan ni se comparan.
    /// </summary>
    public const string ReportesDeLaCaja2 =
        "Solo lo que vendió la caja 2: lo de la caja principal está en los reportes de eleventa. Mientras dure el piloto no se compara "
        + "contra el año pasado: el historial de eleventa es de toda la tienda.";

    /// <summary>
    /// En «Ventas por período» (entrega 9, parte 2, 2026-10-22): como en los reportes, la base de la caja 2 solo tiene lo suyo; el
    /// historial de eleventa no se cuenta (es de toda la tienda).
    /// </summary>
    public const string VentasPorPeriodoDeLaCaja2 =
        "Solo lo que vendió la caja 2: los tickets de la caja principal están en eleventa (F3 › Ventas por período).";

    /// <summary>
    /// En los reportes de ventas, con la marca del historial de eleventa (auditoría 2, D12): lo cobrado allá ya cuenta, hasta dónde llega,
    /// y por qué no se compara contra el año pasado si no se compara. Sin marca, <see cref="ReportesDeLaCaja2"/>.
    /// </summary>
    public static string Reportes(Nucleo.Contratos.ReporteVentasDto r) => r.Historial is not { } h ? ReportesDeLaCaja2
        : $"Con lo cobrado en eleventa hasta {Cuando(h.HastaLocal, r.Hoy)}: es de toda la tienda. De lo de eleventa no se sabe quién cobró ni cómo se "
          + "pagó."
          + (h.DesdeLocal is { } desde && r.Desde < DateOnly.FromDateTime(desde)
              ? $" Lo de eleventa de antes del {desde:dd/MM/yyyy} todavía no llega: la caja lo va trayendo."
              : "")
          + (h.Compara ? "" : " No se compara contra el año pasado: lo de eleventa de entonces todavía no llega.");

    /// <summary>En «Ventas por período», con la marca del historial: los tickets son de la caja 2, y lo de eleventa se dice aparte.</summary>
    public static string VentasPorPeriodo(Nucleo.Contratos.VentasPorPeriodoDto d) => d.Historial is not { } h ? VentasPorPeriodoDeLaCaja2
        : $"Se listan los tickets de la caja 2: los de la caja principal están en eleventa (F3 › Ventas por período). Lo cobrado en eleventa, "
          + $"hasta {Cuando(h.HastaLocal, d.Hoy)}, se dice abajo"
          + (h.DesdeLocal is { } desde && d.Desde < DateOnly.FromDateTime(desde) ? $" (desde el {desde:dd/MM/yyyy}; lo de antes todavía no llega)." : ".");

    /// <summary>«hoy 10:35», o con la fecha si no es de hoy.</summary>
    private static string Cuando(DateTime local, DateOnly hoy) =>
        DateOnly.FromDateTime(local) == hoy ? $"hoy {local:HH:mm}" : $"el {local:dd/MM/yyyy HH:mm}";

    /// <summary>En la ventana de devoluciones: el turno de esta caja no se cierra aquí y duraría días.</summary>
    public const string SoloSeCancelaElMismoDia =
        "Mientras dure el piloto, el corte de esta caja se hace en eleventa: solo se cancela un ticket del mismo día; después, es devolución.";
}
