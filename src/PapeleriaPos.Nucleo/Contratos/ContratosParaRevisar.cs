using PapeleriaPos.Nucleo.Control;

namespace PapeleriaPos.Nucleo.Contratos;

// ── «Para revisar hoy» (auditoría 2, A9-50; dueño, 2026-12-03, D6: «lo recomendado») ──
// Lo que antes solo juntaba Telegram, que está en pausa: un bloque en el corte del día, por persona, con lo eliminado, los descuentos,
// los precios cambiados, las devoluciones, las mermas, las impresiones no vendidas, el conteo del día (con quién contó), las compras con
// diferencias y lo que llegó después de su corte. Y su resumen en el «!» de la caja, para quien ve el corte del día. Se calcula con lo
// que ya guarda la tienda (la bitácora y lo que subió tarde): no se guarda nada aparte.

/// <summary>Qué es cada renglón de «Para revisar hoy», en el orden en que se dice.</summary>
public enum QueRevisar
{
    /// <summary>Un ticket cobrado que se canceló.</summary>
    Cancelacion,

    /// <summary>Un producto quitado, o un ticket eliminado, antes de cobrar.</summary>
    Eliminado,

    Descuento,

    /// <summary>
    /// Un precio cambiado en la venta, también el de unas impresiones («Ctrl+E» en F2, y «S» si lo cobrado quedó debajo de su precio de
    /// impresión; ver <see cref="ParaRevisar.EsServicioDeRutina"/>).
    /// </summary>
    Precio,

    /// <summary>Algo que se vendió debajo de su costo.</summary>
    BajoCosto,

    Devolucion,
    Merma,

    /// <summary>Una impresión marcada como «no vendida» en F2.</summary>
    NoVendida,

    /// <summary>Una existencia ajustada a mano.</summary>
    Ajuste,

    /// <summary>Un conteo: un producto del conteo del día, o una lista contada en el celular.</summary>
    Conteo,

    /// <summary>Una compra que llegó con diferencias contra la nota, o con productos debajo del margen mínimo.</summary>
    Compra,

    /// <summary>Lo de una caja sin conexión que llegó cuando su turno ya tenía corte: ese corte no lo incluye.</summary>
    DespuesDelCorte,

    /// <summary>
    /// Lo que subió sin conexión y con los permisos del servicio no habría pasado: la bitácora lo deja «Por revisar»
    /// (<see cref="ResultadoBitacora.PorRevisar"/>; auditoría 2, A9-01 y A9-02), de cualquier acción. Va al final para que lo que ya
    /// manda la caja no cambie de número.
    /// </summary>
    PorRevisar,

    /// <summary>Una salida de efectivo de la caja (auditoría 2, A9-57).</summary>
    SalidaEfectivo,

    /// <summary>Una reimpresión de ticket o abono, sin contar la primera impresión ni «no salió de la impresora» (A9-57).</summary>
    Reimpresion,

    /// <summary>Entrada rápida al inventario («Agregar inventario», A9-57).</summary>
    AgregarInventario,

    /// <summary>Cambio de precio desde el catálogo o «Cambiar varios precios» (A9-57).</summary>
    PrecioCatalogo,
}

/// <summary>Un renglón de «Para revisar hoy».</summary>
/// <param name="HoraLocal">Cuándo pasó (lo que llegó después de su corte: cuándo llegó).</param>
/// <param name="Detalle">Lo que dice la bitácora. Sin «Ver costos, utilidad y margen», sin los costos.</param>
/// <param name="MontoCentavos">El de la bitácora; vacío si no lleva, o si es un costo y quien lo pide no los ve.</param>
/// <param name="SinConexion">Se hizo en una caja sin conexión y llegó después.</param>
public sealed record RenglonParaRevisarDto(
    DateTime HoraLocal, QueRevisar Que, string Detalle, long? MontoCentavos, string? Caja, string? Autorizo, bool SinConexion);

/// <summary>Lo de una persona en «Para revisar hoy».</summary>
/// <param name="Nombre">Quien lo hizo; lo hecho en eleventa (sin usuario del POS) va como <see cref="ParaRevisar.SinUsuario"/>.</param>
/// <param name="AtendioUnTurno">
/// Tuvo un turno ese día: si también contó, lo dice (A9-53: el conteo lo hace alguien distinto de quien atendió, por procedimiento).
/// </param>
/// <param name="Renglones">Del primero al último.</param>
public sealed record PersonaParaRevisarDto(string Nombre, bool AtendioUnTurno, IReadOnlyList<RenglonParaRevisarDto> Renglones);

/// <summary>«Para revisar hoy» de un día, en la sucursal.</summary>
/// <param name="Personas">Por nombre.</param>
/// <param name="ConCostos">Quien lo pidió ve los costos: si no, los montos que son costos no vienen y los textos van sin ellos.</param>
public sealed record ParaRevisarDto(DateOnly Fecha, IReadOnlyList<PersonaParaRevisarDto> Personas, bool ConCostos)
{
    public int Total => Personas.Sum(p => p.Renglones.Count);

    /// <summary>Cuántos de cada cosa, en su orden.</summary>
    public IReadOnlyList<(QueRevisar Que, int Cuantos)> Cuantos() =>
        [.. Personas.SelectMany(p => p.Renglones).GroupBy(r => r.Que).OrderBy(g => g.Key).Select(g => (g.Key, g.Count()))];
}

/// <summary>Cómo se dice y cómo se reconoce cada cosa de «Para revisar hoy» (ver <see cref="ParaRevisarDto"/>).</summary>
public static class ParaRevisar
{
    /// <summary>Quien hizo lo que no tiene usuario del POS (una devolución hecha en eleventa).</summary>
    public const string SinUsuario = "Sin usuario del POS (eleventa)";

    /// <summary>Un usuario que esta caja principal no conoce: aparte de <see cref="SinUsuario"/>, y uno distinto de otro.</summary>
    public static string UsuarioDesconocido(Guid id) => $"Usuario que no está en esta tienda ({id.ToString("N")[..6]})";

    /// <summary>Lo más largo de la nota de una impresión no vendida que va a la bitácora (sube al central): lo demás se corta.</summary>
    public const int LargoNotaNoVendida = 120;

    /// <summary>Lo que dice el renglón de unas impresiones marcadas como servicio con «S» en F2 (A8-02): «… (servicio: CURP)».</summary>
    public const string MarcaServicio = " (servicio: ";

    /// <summary>Lo que se agrega a <see cref="MarcaServicio"/> si lo cobrado quedó debajo de lo que costaba imprimirlas: eso sí es para revisar.</summary>
    public const string DebajoDeSuPrecio = ", cobrado debajo de su precio de impresión";

    /// <summary>El renglón de la bitácora de un servicio marcado con «S»: <paramref name="detalle"/> es el del precio, como Ctrl+E.</summary>
    public static string ServicioMarcado(string detalle, string servicio, bool debajoDeSuPrecio) =>
        $"{detalle}{MarcaServicio}{servicio}{(debajoDeSuPrecio ? DebajoDeSuPrecio : "")})";

    /// <summary>
    /// Un servicio marcado con «S» por lo menos a su precio de impresión (una CURP, un recibo: todo el día): queda en la bitácora, pero no es
    /// para revisar ni se avisa (el revisor de la auditoría 2: si no, ahoga los precios cambiados de verdad).
    /// </summary>
    public static bool EsServicioDeRutina(AccionControlada accion, string detalle) =>
        accion == AccionControlada.CambiarPrecio && detalle.Contains(MarcaServicio, StringComparison.Ordinal)
            && !detalle.Contains(DebajoDeSuPrecio, StringComparison.Ordinal);

    /// <summary>La compra que llegó con diferencias: así lo escribe en la bitácora quien la cierra.</summary>
    public const string MarcaDiferencias = ". Diferencias: ";

    /// <summary>La compra que dejó productos debajo del margen mínimo: cuántos, sin el margen ni el costo (la bitácora la ven más).</summary>
    public const string MarcaMargenBajo = ". Debajo del margen mínimo: ";

    /// <summary>El renglón de una impresión que se marcó como «no vendida» (A9-52), sin el nombre del documento: la bitácora sube al central.</summary>
    public static string NoVendida(string impresion, string motivo, long precioCentavos, string? nota) =>
        $"{impresion} no vendida ({motivo}): no se cobraron {Dinero(precioCentavos)}" + (string.IsNullOrWhiteSpace(nota) ? "" : $". Nota: {Corta(nota.Trim())}");

    private static string Corta(string nota) => nota.Length <= LargoNotaNoVendida ? nota : $"{nota[..(LargoNotaNoVendida - 1)].TrimEnd()}…";

    /// <summary>
    /// Lo que se reconoce como cosa para revisar en la bitácora; vacío si no es de las que se juntan. Lo que quedó «Por revisar» va como
    /// tal, sea cual sea su acción.
    /// </summary>
    public static QueRevisar? De(AccionControlada accion, string detalle, ResultadoBitacora resultado = ResultadoBitacora.Hecho) =>
        resultado == ResultadoBitacora.PorRevisar ? QueRevisar.PorRevisar : accion switch
    {
        AccionControlada.CancelarTicket => QueRevisar.Cancelacion,
        AccionControlada.QuitarProducto => QueRevisar.Eliminado,
        AccionControlada.Descuento => QueRevisar.Descuento,
        AccionControlada.CambiarPrecio when EsServicioDeRutina(accion, detalle) => null,
        AccionControlada.CambiarPrecio => QueRevisar.Precio,
        AccionControlada.VenderBajoCosto => QueRevisar.BajoCosto,
        AccionControlada.Devolucion => QueRevisar.Devolucion,
        AccionControlada.SalidaEfectivo => QueRevisar.SalidaEfectivo,
        AccionControlada.Reimprimir when !detalle.StartsWith("Primera impresión", StringComparison.Ordinal)
            && !detalle.Contains("no salió de la impresora", StringComparison.Ordinal) => QueRevisar.Reimpresion,
        AccionControlada.AgregarInventario => QueRevisar.AgregarInventario,
        AccionControlada.EditarCatalogo when detalle.StartsWith("Precio de", StringComparison.Ordinal)
            || detalle.StartsWith("Cambió el precio de ", StringComparison.Ordinal) => QueRevisar.PrecioCatalogo,
        AccionControlada.Merma when detalle.Contains(" no vendida (", StringComparison.Ordinal) => QueRevisar.NoVendida,
        AccionControlada.Merma => QueRevisar.Merma,
        AccionControlada.AjustarInventario => QueRevisar.Ajuste,
        AccionControlada.ContarInventario => QueRevisar.Conteo,
        // Al cerrar la compra: a ciegas (costeada) o con su factura.
        AccionControlada.CostearCompra or AccionControlada.RecibirMercancia or AccionControlada.RecibirConFactura
            or AccionControlada.ModificarRecepcionConFactura when detalle.Contains(MarcaDiferencias, StringComparison.Ordinal) || detalle.Contains(MarcaMargenBajo, StringComparison.Ordinal)
            => QueRevisar.Compra,
        _ => null,
    };

    /// <summary>Las acciones de la bitácora que pueden ser algo para revisar (para leer solo esas).</summary>
    public static IReadOnlyList<AccionControlada> Acciones { get; } =
    [
        AccionControlada.CancelarTicket, AccionControlada.QuitarProducto, AccionControlada.Descuento, AccionControlada.CambiarPrecio,
        AccionControlada.VenderBajoCosto, AccionControlada.Devolucion, AccionControlada.SalidaEfectivo, AccionControlada.Reimprimir,
        AccionControlada.AgregarInventario, AccionControlada.EditarCatalogo, AccionControlada.Merma, AccionControlada.AjustarInventario,
        AccionControlada.ContarInventario, AccionControlada.CostearCompra, AccionControlada.RecibirMercancia, AccionControlada.RecibirConFactura,
        AccionControlada.ModificarRecepcionConFactura,
    ];

    /// <summary>«2 cancelaciones», «1 descuento».</summary>
    public static string Cuantos(QueRevisar que, int cuantos) => $"{cuantos} " + (que, cuantos == 1) switch
    {
        (QueRevisar.Cancelacion, true) => "ticket cancelado",
        (QueRevisar.Cancelacion, false) => "tickets cancelados",
        (QueRevisar.Eliminado, true) => "eliminado antes de cobrar",
        (QueRevisar.Eliminado, false) => "eliminados antes de cobrar",
        (QueRevisar.Descuento, true) => "descuento",
        (QueRevisar.Descuento, false) => "descuentos",
        (QueRevisar.Precio, true) => "precio cambiado",
        (QueRevisar.Precio, false) => "precios cambiados",
        (QueRevisar.BajoCosto, true) => "venta debajo del costo",
        (QueRevisar.BajoCosto, false) => "ventas debajo del costo",
        (QueRevisar.Devolucion, true) => "devolución",
        (QueRevisar.Devolucion, false) => "devoluciones",
        (QueRevisar.SalidaEfectivo, true) => "salida de efectivo",
        (QueRevisar.SalidaEfectivo, false) => "salidas de efectivo",
        (QueRevisar.Reimpresion, true) => "reimpresión",
        (QueRevisar.Reimpresion, false) => "reimpresiones",
        (QueRevisar.AgregarInventario, true) => "entrada al inventario",
        (QueRevisar.AgregarInventario, false) => "entradas al inventario",
        (QueRevisar.PrecioCatalogo, true) => "precio cambiado en catálogo",
        (QueRevisar.PrecioCatalogo, false) => "precios cambiados en catálogo",
        (QueRevisar.Merma, true) => "merma",
        (QueRevisar.Merma, false) => "mermas",
        (QueRevisar.NoVendida, true) => "impresión no vendida",
        (QueRevisar.NoVendida, false) => "impresiones no vendidas",
        (QueRevisar.Ajuste, true) => "ajuste de existencia",
        (QueRevisar.Ajuste, false) => "ajustes de existencia",
        (QueRevisar.Conteo, true) => "conteo",
        (QueRevisar.Conteo, false) => "conteos",
        (QueRevisar.Compra, true) => "compra para revisar",
        (QueRevisar.Compra, false) => "compras para revisar",
        (QueRevisar.DespuesDelCorte, true) => "llegó después de su corte",
        (QueRevisar.DespuesDelCorte, false) => "llegaron después de su corte",
        _ => "por revisar",
    };

    /// <summary>«2 tickets cancelados, 1 descuento y 1 merma»; vacío sin nada.</summary>
    public static string Resumen(IReadOnlyList<(QueRevisar Que, int Cuantos)> cuantos)
    {
        var partes = cuantos.Where(c => c.Cuantos > 0).Select(c => Cuantos(c.Que, c.Cuantos)).ToList();
        return partes.Count switch
        {
            0 => "",
            1 => partes[0],
            _ => $"{string.Join(", ", partes.Take(partes.Count - 1))} y {partes[^1]}",
        };
    }

    /// <summary>Cómo se dice el nombre de cada cosa como título de su grupo («Cancelaciones»).</summary>
    public static string Titulo(QueRevisar que) => que switch
    {
        QueRevisar.Cancelacion => "Cancelación",
        QueRevisar.Eliminado => "Eliminado",
        QueRevisar.Descuento => "Descuento",
        QueRevisar.Precio => "Precio",
        QueRevisar.BajoCosto => "Debajo del costo",
        QueRevisar.Devolucion => "Devolución",
        QueRevisar.SalidaEfectivo => "Salida de efectivo",
        QueRevisar.Reimpresion => "Reimpresión",
        QueRevisar.AgregarInventario => "Agregar inventario",
        QueRevisar.PrecioCatalogo => "Precio en catálogo",
        QueRevisar.Merma => "Merma",
        QueRevisar.NoVendida => "No vendida",
        QueRevisar.Ajuste => "Ajuste",
        QueRevisar.Conteo => "Conteo",
        QueRevisar.Compra => "Compra",
        QueRevisar.DespuesDelCorte => "Después del corte",
        _ => "Por revisar",
    };

    private static string Dinero(long centavos) =>
        (centavos / 100m).ToString("$#,##0.00", System.Globalization.CultureInfo.GetCultureInfo("es-MX"));
}
