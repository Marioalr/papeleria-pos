namespace PapeleriaPos.Impresiones.Contratos;

// Lo que viaja entre la caja (con el agente de cada PC que imprime) y el servicio de la sucursal para las impresiones.
// Montos en centavos, como en el resto del POS; las fechas que se muestran ya van en hora de México. Antes estaban en
// PapeleriaPos.Nucleo.Contratos: se movieron sin cambiar, y el JSON que viaja es el mismo (no lleva el nombre de las
// clases), así que una caja con lo que tenía en su bandeja lo sigue mandando igual.

// ── Impresiones (entrega 5) ─────────────────────────────────────────────────

/// <summary>Los ajustes con que salió un trabajo (del PrintTicket de Windows).</summary>
/// <param name="HojasDelPoster">
/// Con el «Póster» del driver (2026-11-30), las hojas en que sale cada página (2×2 son 4); 1 sin póster. Una caja de antes no lo manda: 1.
/// </param>
public sealed record AjustesTrabajoDto(
    string Calidad, string TipoPapel, string Tamano, double AnchoMm, double AltoMm, bool Color, bool Duplex, int Copias, int PaginasPorHoja,
    bool DelPrintTicket, int HojasDelPoster = 1);

/// <summary>Cobertura de tinta de una página (fracciones 0..1) y su área en pulgadas cuadradas.</summary>
/// <param name="AnchoPulg">Al cotizar (2026-11-08), el tamaño de la página del PDF: se ajusta a la hoja como al imprimirla. El agente no lo manda.</param>
/// <param name="Hojas">
/// Con póster, la cobertura de cada una de sus hojas, de izquierda a derecha y de arriba abajo (P3-a, 2026-12-07): solo para verla en F2. Vacía
/// sin póster, de un agente de antes o de una página estimada; un servicio de antes la ignora.
/// </param>
public sealed record CoberturaPaginaDto(
    double C, double M, double Y, double K, double Gris, double AreaPulg2, bool ConColor, double? AnchoPulg = null, double? AltoPulg = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    IReadOnlyList<CoberturaHojaDto>? Hojas = null)
{
    /// <summary>Las hojas en los términos del cálculo; vacías si no hay.</summary>
    public IReadOnlyList<Medicion.SheetCoverage>? HojasMedidas() =>
        Hojas is { Count: > 0 } h ? [.. h.Select(x => new Medicion.SheetCoverage(x.C, x.M, x.Y, x.K, x.Gris))] : null;

    /// <summary>Las hojas para mandarlas; vacías si no hay.</summary>
    public static IReadOnlyList<CoberturaHojaDto>? HojasDe(IReadOnlyList<Medicion.SheetCoverage>? hojas) =>
        hojas is { Count: > 0 } h ? [.. h.Select(x => new CoberturaHojaDto(x.C, x.M, x.Y, x.K, x.Gray))] : null;
}

/// <summary>La cobertura de una hoja de un póster (fracciones 0..1 sobre la hoja).</summary>
public sealed record CoberturaHojaDto(double C, double M, double Y, double K, double Gris);

/// <summary>Lo que manda el agente de una caja por cada trabajo impreso; el servicio le pone costo y precio.</summary>
/// <param name="Id">Fijo para ese trabajo (PC, cola, número y hora): si se manda dos veces, se guarda una.</param>
/// <param name="EnviadoUtc">Cuando entró a la cola de Windows: desde ahí se cuentan sus hojas en la impresora.</param>
/// <param name="Tramite">
/// El trámite del que es (2026-10-31): lo pone el agente solo si esta caja lo mandó a imprimir desde el panel de sus trámites
/// (<see cref="TrabajosDeTramites"/>), nunca por el nombre. Sin él, es una impresión como cualquiera.
/// </param>
/// <param name="Impresora">
/// El número de la impresora de esa cola en la sucursal (2026-11-03), como lo dice caja.json (<c>ColasImpresion</c>). Vacío (una caja de
/// antes, o <c>ColaImpresion</c> sola): la primera de la sucursal.
/// </param>
public sealed record TrabajoMedidoDto(
    Guid Id, Guid CajaId, Guid? AtendioId, string Pc, string Cola, long SpoolId, string Documento, string? UsuarioWindows, DateTime ImpresoUtc,
    EstadoTrabajo Estado, AjustesTrabajoDto Ajustes, IReadOnlyList<CoberturaPaginaDto> Paginas, bool Medido, string? Nota, string? MiniaturaBase64,
    DateTime? EnviadoUtc = null, TrabajoDeTramite? Tramite = null, int? Impresora = null);

/// <summary>Solo lo recibe quien tiene «Ver costos, utilidad y margen» (lo revisa la API).</summary>
/// <param name="MargenPorcentaje">El margen del trabajo; con las curvas, el promedio de sus caras.</param>
/// <param name="Margen">
/// De dónde salió el margen si no es uno para todo (2026-11-08): «curva: 12 % de tinta → 210 % × 85 % (40 caras)» o «mayoreo: costo del trabajo
/// 100–500 → 80 %». Vacío en los trabajos de antes.
/// </param>
public sealed record CostoImpresionDto(long TintaCentavos, long PapelCentavos, long OtrosCentavos, long TotalCentavos, decimal MargenPorcentaje,
    string? Margen = null);

/// <param name="CarasContadas">Las que contó la impresora (vacío mientras no se verifica).</param>
/// <param name="PrecioSoloLoQueSalioCentavos">Con un atasco o una cancelación: lo que costaría cobrar solo lo que salió.</param>
/// <param name="PrecioCompletoCentavos">Si ya se cobra solo lo que salió, el precio del trabajo completo.</param>
/// <param name="Impresora">
/// De qué impresora salió (2026-11-03; en las copias, en cuál se hicieron), si la sucursal tiene más de una: con una sola, vacío (no hace
/// falta decirlo).
/// </param>
/// <param name="MiniaturaBase64">Ya no viene en la lista (revisión de #155, 2026-11-08): se pide aparte (<paramref name="ConMiniatura"/>).</param>
/// <param name="Estado">Si la impresora lo detuvo (atasco, cancelación): F2 lo dice aunque no se lea el contador.</param>
/// <param name="Medido">Medido página por página; si no, su costo es estimado por páginas.</param>
/// <param name="CarasColor">Las caras con tinta de color: con el driver en color, una hoja de texto es B/N.</param>
/// <param name="ConMiniatura">Si tiene miniatura: F2 la pide por su Id al mostrarla (GET /impresiones/{id}/miniatura).</param>
/// <param name="NumeroDelDia">Su «Impresión N» (paso 3b): con él la nombra lo que se guarda, como la autorización de un precio.</param>
public sealed record ImpresionPorCobrarDto(
    Guid Id, string Documento, string Pc, DateTime FechaLocal, int Paginas, int Caras, bool Color, string Tamano, long PrecioCentavos,
    string? Atendio, string? MiniaturaBase64, string? Nota, CostoImpresionDto? Costo = null,
    TipoTrabajoImpresion Tipo = TipoTrabajoImpresion.Impresion, int? CarasContadas = null, long? PrecioSoloLoQueSalioCentavos = null,
    long? PrecioCompletoCentavos = null, string? Impresora = null, EstadoTrabajo Estado = EstadoTrabajo.Impreso, bool Medido = true,
    int Copias = 1, int? CarasColor = null, string? TipoPapel = null, bool Duplex = false, bool ConMiniatura = false,
    TarjetaDelContadorDto? Contador = null, long? CotizadoCentavos = null, long? ImpresoCentavos = null, bool CobraLoCotizado = false,
    ServicioDeImpresionDto? Servicio = null, string? EnTicketDe = null, int? Hojas = null,
    PrecioCambiadoDto? PrecioCambiado = null, int? NumeroDelDia = null, string? PapelProducto = null,
    Guid? PapelVarianteId = null);

/// <summary>
/// El desglose de una impresión por cobrar (→ en F2; el dueño, 2026-12-02: «el desglose de una impresión no incluye el mismo que el de
/// Control Print»): lo que mostraba Control Print al elegir un trabajo. F2 lo pide al abrirlo, no viene en la lista.
/// </summary>
/// <param name="Ajustes">Con qué salió: «Calidad Normal · Papel normal · Carta · Dúplex · 3 hojas». Lo ve cualquiera, como en Control Print.</param>
/// <param name="Medicion">«Cobertura medida página por página», «Estimado por número de páginas»…</param>
/// <param name="Costo">
/// Del costo al precio, renglón por renglón (cada tinta, el papel, la caja de mantenimiento, la luz, la depreciación, el costo, la ganancia y
/// el precio). Vacío sin «Ver costos, utilidad y margen» (lo revisa la API).
/// </param>
/// <param name="Avisos">Lo que avisó el cálculo con los costos de hoy; vacío sin el permiso.</param>
/// <param name="ConCostosDeHoy">
/// El reparto dentro de cada grupo, la calibración, el factor de tinta y los avisos salen de volver a calcularla con los costos de hoy (los
/// montos de cada grupo, el costo y el precio son los guardados): F2 lo dice (revisión del PR #311).
/// </param>
/// <param name="Poster">
/// Con póster, cuánta tinta lleva cada una de sus hojas (P3-a, 2026-12-07): «Póster 3×3: 6 hojas con ≈80 % de tinta y 3 con ≈20 %.». Vacío sin
/// póster o sin la cobertura de sus hojas. Solo se ve: el precio sigue saliendo del promedio de la página.
/// </param>
public sealed record DesgloseImpresionDto(string Ajustes, string Medicion, IReadOnlyList<RenglonDesgloseDto> Costo, IReadOnlyList<string> Avisos,
    bool ConCostosDeHoy = false, string? Poster = null);

/// <summary>Un renglón del desglose: «Tinta cian · 1.2 in² · $0.35». <paramref name="Resaltado"/>: el costo y el precio, en negritas.</summary>
public sealed record RenglonDesgloseDto(string Nombre, string Detalle, decimal Pesos, bool Resaltado = false);

/// <summary>
/// El precio cambiado a mano de una impresión (2026-11-29, Ctrl+E en F2; docs/propuestas/cambiar-precio-de-una-impresion.md): el que tenía,
/// quién lo cambió, cuándo y la nota. El de ahora es el <see cref="ImpresionPorCobrarDto.PrecioCentavos"/>.
/// </summary>
public sealed record PrecioCambiadoDto(long AntesCentavos, string? Por, DateTime CuandoLocal, string? Nota);

/// <summary>
/// Cambiar el precio de una o varias impresiones por cobrar (2026-11-29): <paramref name="PrecioCentavos"/> es lo que se cobra entre todas
/// (con varias, se reparte en proporción a lo que tenía cada una). Con «Cambiar un precio en la venta» en «Puede», sin nota ni autorización;
/// en «Con autorización», con la autorización y el motivo en <paramref name="Nota"/>.
/// </summary>
/// <param name="SoloRevisar">
/// Solo revisa (revisión del PR #257): que sigan por cobrar, el reparto, el costo y el motivo, sin cambiar nada ni pedir el permiso. F2 lo
/// manda antes de pedir el PIN, para no autorizar un precio que luego no se puede.
/// </param>
public sealed record SolicitudPrecioImpresiones(
    Guid UsuarioId, IReadOnlyList<Guid> Impresiones, long PrecioCentavos, string? Nota = null, Guid? AutorizacionId = null, Guid? CajaId = null,
    bool SoloRevisar = false);

/// <summary>Que vuelvan al precio que tenían antes del cambio (2026-11-29), con el mismo permiso.</summary>
public sealed record SolicitudVolverAlPrecio(
    Guid UsuarioId, IReadOnlyList<Guid> Impresiones, string? Nota = null, Guid? AutorizacionId = null, Guid? CajaId = null);

/// <summary>
/// El servicio en que se marcó una impresión (2026-11-28): solo para medir, se cobra como impresión. <see cref="ImpresionPorCobrarDto.PrecioCentavos"/>
/// ya es su parte de lo cobrado; <paramref name="PrecioImpresionCentavos"/>, lo que costaba imprimirla.
/// </summary>
/// <param name="Impresiones">Cuántas lleva el servicio (con varias, lo cobrado se reparte).</param>
/// <param name="SinSuProducto">
/// Un servicio registrado (CURP, RECIBO, ACTA) cuyo producto ya no está para cobrarlo (2026-12-02): se cobrará en «Impresiones», y la tarjeta lo dice.
/// </param>
public sealed record ServicioDeImpresionDto(Guid Id, string Clave, string Nombre, string? Nota, long CobradoCentavos, long PrecioImpresionCentavos,
    int Impresiones, bool SinSuProducto = false);

/// <summary>Marcar impresiones como un servicio (2026-11-28): cuál (<see cref="ServiciosReconocidos"/> u «otro»), una nota y lo que se cobró en total.</summary>
public sealed record SolicitudServicioImpresion(Guid UsuarioId, IReadOnlyList<Guid> Impresiones, string Clave, string? Nota, long CobradoCentavos);

/// <summary>Un servicio para elegir en F2, con el precio de su producto si lo tiene (CURP, RECIBO, ACTA); «otro», sin precio.</summary>
/// <param name="Codigo">El código de su producto (2026-12-02), si es un servicio registrado: con él se cobra en su propia línea.</param>
/// <param name="SinSuProducto">Tiene código pero su producto no está para cobrarlo: se cobrará en «Impresiones» (F2 lo dice).</param>
public sealed record OpcionServicioDto(string Clave, string Nombre, long? PrecioCentavos, string? Codigo = null, bool SinSuProducto = false)
{
    /// <summary>Lo que dice el cuadro del servicio si su producto no está.</summary>
    public string? Aviso => SinSuProducto ? $"{Codigo} no está en el catálogo: se cobrará en Impresiones." : null;
}

/// <summary>
/// Una impresión que se cotizó (2026-11-08): qué se cobra, lo cotizado o lo que calculó la impresión. Cualquier cajero, como «cobrar lo que
/// salió».
/// </summary>
public sealed record SolicitudCobroCotizado(Guid UsuarioId, bool LoCotizado);

public sealed record SolicitudNoVendida(Guid UsuarioId, MotivoNoVendida Motivo, string? Nota);

public sealed record SolicitudSoloLoQueSalio(Guid UsuarioId);

/// <summary>Una opción para elegir en una lista: la clave que entiende el cálculo y el nombre que se muestra.</summary>
public sealed record OpcionDto(string Clave, string Nombre);

/// <summary>Con qué se puede cotizar o registrar copias en la sucursal (los tipos de papel salen de su configuración).</summary>
/// <param name="Habituales">
/// Con qué se imprime de verdad en cada impresora (2026-11-08): lo más usado en sus últimos trabajos. Cotizar empieza con eso, para cotizar
/// como se va a imprimir (una calidad o un papel distintos cambian el precio).
/// </param>
/// <param name="ImpresoraDeLaCaja">La impresora donde imprime la caja que pregunta (la de su último trabajo): cotizar empieza en ella.</param>
public sealed record OpcionesImpresionDto(
    IReadOnlyList<OpcionDto> TiposPapel, IReadOnlyList<string> Tamanos, IReadOnlyList<OpcionDto> Calidades,
    IReadOnlyList<AjustesHabitualesDto>? Habituales = null, int? ImpresoraDeLaCaja = null);

/// <param name="Impresora">Su número.</param>
/// <param name="Opciones">Lo más usado (las copias y el rango no: esos son de cada cliente).</param>
/// <param name="Trabajos">De cuántos trabajos sale (0: no hay; son los de siempre).</param>
public sealed record AjustesHabitualesDto(int Impresora, OpcionesCotizacionDto Opciones, int Trabajos);

/// <param name="Tamano">Carta, Oficio o A4.</param>
/// <param name="Rango">Páginas a imprimir ("1-3, 5"); vacío, todas.</param>
/// <param name="HojasDelPoster">Con póster (2026-11-30): las hojas de cada página (2, 4, 9 o 16); 1 sin póster.</param>
public sealed record OpcionesCotizacionDto(
    string TipoPapel = "Plain", string Tamano = "Carta", bool Color = true, string Calidad = "Standard", bool Duplex = false, int Copias = 1,
    int PaginasPorHoja = 1, string? Rango = null, int HojasDelPoster = 1);

/// <summary>Cotizar un PDF: la caja lo midió y la caja principal le pone precio, igual que a una impresión.</summary>
/// <param name="UsuarioId">Quien cotiza: si tiene «Ver costos, utilidad y margen», la respuesta trae el costo.</param>
/// <param name="Impresora">En qué impresora se imprimiría (su número, 2026-11-03): con sus costos. Vacío: la primera.</param>
/// <param name="Id">La cotización (2026-11-08): con ella y el documento se guarda (y cada cambio de opciones la vuelve a guardar).</param>
/// <param name="Documento">El nombre del archivo: con él se reconoce al imprimirlo. Del documento no se guarda nada más.</param>
/// <param name="PaginasDocumento">Las páginas del documento completo.</param>
/// <param name="CajaId">La caja donde se cotiza: sin impresora, la de su último trabajo.</param>
/// <param name="Parcial">Lo medido mientras sigue midiendo: se le pone precio, pero no se guarda.</param>
public sealed record SolicitudCotizacion(
    Guid SucursalId, Guid? UsuarioId, IReadOnlyList<CoberturaPaginaDto> Paginas, OpcionesCotizacionDto Opciones, int? Impresora = null,
    Guid? Id = null, string? Documento = null, int PaginasDocumento = 0, Guid? CajaId = null, bool Parcial = false);

/// <param name="Pagina">El número de página del documento.</param>
/// <param name="Tipo">Color, B/N o En blanco.</param>
/// <param name="PrecioCentavos">Lo que le toca a esa página por copia, sin redondear el trabajo.</param>
public sealed record PaginaCotizadaDto(int Pagina, string Tipo, decimal PrecioCentavos, decimal? CostoCentavos);

/// <param name="GuardadaId">La cotización guardada (2026-11-08); vacío si no se guardó (lo medido mientras sigue).</param>
/// <param name="ValeHastaLocal">Hasta cuándo vale el precio.</param>
/// <param name="Impresora">En qué impresora se cotizó (su número y su nombre).</param>
/// <param name="FactorCotizacion">La corrección de la tinta de esa impresora con que se cotizó (1: sin corregir).</param>
public sealed record CotizacionDto(
    long PrecioCentavos, bool CobroMinimo, int Paginas, int Copias, int Caras, int Hojas, int CarasColor, string Tamano, string TipoPapel,
    IReadOnlyList<PaginaCotizadaDto> PorPagina, IReadOnlyList<string> Avisos, CostoImpresionDto? Costo, Guid? GuardadaId = null,
    DateTime? ValeHastaLocal = null, int? Impresora = null, string? NombreImpresora = null, double FactorCotizacion = 1);

/// <summary>Una cotización guardada, para la lista de Cotizar (2026-11-08). Sin costos.</summary>
/// <param name="Usada">Ya se imprimió: está ligada a un trabajo.</param>
/// <param name="ImpresoCentavos">Lo que calculó la impresión de lo cotizado, si ya se imprimió.</param>
public sealed record CotizacionGuardadaDto(
    Guid Id, string Documento, DateTime CreadaLocal, DateTime ValeHastaLocal, int Paginas, int Copias, int Caras, bool Color, bool Duplex,
    string Tamano, string TipoPapel, long PrecioCentavos, string? Impresora, bool Usada, long? ImpresoCentavos);

/// <summary>Copias hechas en el panel de la impresora: el precio sugerido con la tinta típica y el papel.</summary>
/// <param name="Impresora">En el panel de qué impresora (su número, 2026-11-03): con sus costos. Vacío: la primera.</param>
public sealed record SolicitudPrecioCopias(Guid SucursalId, int Cantidad, bool Color, string Tamano, bool Duplex, int? Impresora = null);

public sealed record PrecioCopiasDto(long PrecioCentavos, string Descripcion);

/// <summary>Se registran al cobrarlas: entran a la línea "Impresiones" y cuentan contra el contador de la impresora.</summary>
/// <param name="CobradoCentavos">Lo que se cobra; vacío, el precio sugerido.</param>
/// <param name="Impresora">
/// En el panel de qué impresora se hicieron (su número, 2026-11-03): cuentan contra su contador y con sus costos. Vacío: la primera.
/// </param>
public sealed record SolicitudCopias(
    Guid Id, Guid CajaId, Guid? AtendioId, int Cantidad, bool Color, string Tamano, bool Duplex, long? CobradoCentavos, string? Nota,
    int? Impresora = null);

/// <summary>
/// Lo que hizo cada impresión de un día, con su cobro: el desglose de la línea "Impresiones", para quien tiene «Consultar
/// la bitácora» (el costo, con «Ver costos, utilidad y margen»).
/// </summary>
/// <param name="Impresora">De qué impresora salió, si la sucursal tiene más de una (2026-11-03).</param>
public sealed record ImpresionDelDiaDto(
    Guid Id, TipoTrabajoImpresion Tipo, string Documento, string Pc, DateTime FechaLocal, int Caras, int? CarasContadas, bool Color,
    long PrecioCentavos, EstadoCobroImpresion Cobro, MotivoNoVendida? Motivo, string? Atendio, CostoImpresionDto? Costo, string? Impresora = null);

// ── Control Print, solo leyendo: las tarjetas de su cola en F2 (2026-10-25) ──

/// <summary>
/// Un trabajo «por cobrar» de Control Print como su tarjeta (QueueView): lo que se ve para cobrarlo en esta caja. Control Print
/// solo se lee: cobrarlo aquí no lo marca allá.
/// </summary>
/// <param name="Id">Su número en Control Print («#1234»).</param>
/// <param name="DetectadoUtc">Cuándo lo vio Control Print: con el número, lo identifica.</param>
/// <param name="Titulo">La etiqueta que le pusieron o, si no hay, el documento.</param>
/// <param name="Resumen">«3 págs × 2 copias · Color · Carta · Papel normal · Dúplex», como en Control Print.</param>
/// <param name="HoraLocal">Cuándo lo vio Control Print, en hora de la tienda.</param>
/// <param name="Pc">La PC que imprimió.</param>
/// <param name="Atendio">Quién atendía en Control Print («Sin sesión» si nadie había entrado).</param>
/// <param name="PrecioCentavos">Lo que se cobra: el precio puesto en Control Print o el calculado (pesos cerrados).</param>
/// <param name="Especial">Con precio especial: para quién (vacío si no lo tiene).</param>
/// <param name="RevisarHojas">
/// La impresora contó menos hojas y nadie lo ha resuelto: qué contó (vacío si no hace falta). Así no se cobra aquí (2026-10-29): se
/// resuelve en la caja principal y después se cobra.
/// </param>
/// <param name="CopiasEnImpresora">Copias del panel de la impresora: van en la línea de copias (en el piloto, COP en eleventa; 2026-10-29).</param>
/// <param name="CostoCentavos">Solo para quien tiene «Ver costos, utilidad y margen».</param>
/// <param name="Impresora">
/// La cola de Windows donde se imprimió, como la anotó Control Print, si su cola por cobrar trae trabajos de más de una (2026-11-03):
/// así se sabe de qué impresora sale. Vacío con una sola, y en las copias del panel.
/// </param>
public sealed record TrabajoControlPrintDto(
    long Id, DateTime DetectadoUtc, string Titulo, string Resumen, DateTime HoraLocal, string Pc, string? Atendio, long PrecioCentavos,
    string? Especial = null, bool Cotizado = false, bool CopiasEnImpresora = false, string? RevisarHojas = null, long? CostoCentavos = null,
    string? Impresora = null, string? EnTicketDe = null);

/// <summary>La cola de Control Print en esta caja: sus trabajos por cobrar, sin los que ya se cobraron aquí.</summary>
/// <param name="Configurado">Este servicio tiene la sección «ControlPrint»; sin ella no hay tarjetas (como antes).</param>
/// <param name="Contesta">Si la última vez contestó; vacío mientras se conecta por primera vez.</param>
/// <param name="Aviso">Por qué no contesta o qué falta (para mostrarlo tal cual).</param>
/// <param name="Servidor">Cómo se llama la PC de Control Print («PRINCIPAL»), o su dirección si todavía no contesta.</param>
/// <param name="LeidaLocal">Cuándo se leyó su cola por última vez.</param>
/// <param name="Version">Cambia cuando cambia lo que se ve: con la misma, el servicio contesta sin la lista (204).</param>
/// <param name="SoloInvitado">Control Print está en «cada quien ve sus trabajos»: sin sesión solo se ven los de «Sin sesión».</param>
/// <param name="Mas">Cuántos más hay por cobrar de los que se muestran.</param>
/// <param name="CobradasDosVeces">
/// Lo que se cobró aquí y después también en Control Print, en la caja principal (2026-10-29), de los últimos días y mientras la venta
/// de aquí siga cobrada: qué trabajo, en qué venta y quién lo cobró allá, para revisarlo con el cliente.
/// </param>
public sealed record ColaControlPrintDto(
    bool Configurado, bool? Contesta, string? Aviso, string? Servidor, DateTime? LeidaLocal, long Version, IReadOnlyList<TrabajoControlPrintDto> Trabajos,
    bool SoloInvitado = false, int Mas = 0, IReadOnlyList<string>? CobradasDosVeces = null);

/// <summary>Lo que falta por cobrar, sin las listas: para el chip de arriba y para saber si F2 tiene que volver a leer.</summary>
/// <param name="DeLaSucursal">Las del módulo de la sucursal (las de la caja 2 y las copias del panel registradas aquí).</param>
/// <param name="FirmaDeLaSucursal">Cambia cuando cambian las del módulo.</param>
/// <param name="DeControlPrint">Las tarjetas de Control Print (sin las que ya se cobraron aquí).</param>
/// <param name="VersionControlPrint">La de <see cref="ColaControlPrintDto.Version"/>.</param>
/// <param name="ControlPrintAviso">Por qué Control Print no contesta (vacío si contesta o no está configurado).</param>
/// <param name="CobradasDosVeces">Lo cobrado aquí y también en Control Print (<see cref="ColaControlPrintDto.CobradasDosVeces"/>): para el chip.</param>
public sealed record ResumenPorCobrarDto(
    int DeLaSucursal, long FirmaDeLaSucursal, int DeControlPrint, long VersionControlPrint, bool ControlPrintConfigurado, bool? ControlPrintContesta,
    string? ControlPrintAviso, IReadOnlyList<string>? CobradasDosVeces = null);

/// <summary>
/// Cómo ve este servicio a Control Print (GET /api/controlprint): lo lee <c>poner-codigo-controlprint.ps1</c> después de poner
/// el código. Nunca lleva el código.
/// </summary>
/// <param name="TieneCodigo">El servicio tiene el código (la variable ControlPrint__Codigo).</param>
/// <param name="Huella">La del certificado de Control Print que quedó fijada (configurada o del primer saludo).</param>
/// <param name="HuellaConfigurada">Viene de ControlPrint:Huella (si no, se fijó en el primer saludo y se guardó junto a la base).</param>
/// <param name="PorCobrar">Cuántos trabajos por cobrar leyó (de los días que se ven).</param>
/// <param name="Lecturas">Cuántas veces se ha leído su cola desde que arrancó el servicio.</param>
/// <param name="Avisos">
/// Lo demás que hay que saber: el código en un archivo (se ignora), los costos de fábrica de Control Print (no se usan) y lo cobrado
/// aquí y también allá.
/// </param>
public sealed record EstadoControlPrintDto(
    bool Configurado, string? Servidor, int Puerto, bool TieneCodigo, bool? Contesta, string? Nombre, string? Version, string? Huella,
    bool HuellaConfigurada, DateTime? LeidaLocal, int PorCobrar, int Lecturas, string? Error, bool SoloInvitado, IReadOnlyList<string>? Avisos = null);

// ── Los costos de las impresiones en la Configuración (2026-10-31) ──────────

/// <summary>Un cartucho: lo que cuesta y lo que rinde (las páginas que dice su caja, medidas como en la norma ISO).</summary>
/// <param name="Tinta">Negro, Cian, Magenta o Amarillo.</param>
public sealed record CartuchoCostoDto(string Tinta, decimal Precio, int Rendimiento);

/// <summary>Un papel de un tamaño: lo que cuesta su paquete y cuántas hojas trae (de ahí sale el precio por hoja).</summary>
/// <param name="Tamano">Carta, Oficio o A4.</param>
/// <param name="Grupo">«Normal», «Fotográfico brillante», «Cartulina»…</param>
/// <param name="Margen">El margen propio de ese papel (%); vacío: el del papel general (2026-11-16).</param>
/// <param name="VarianteId">El producto del inventario que es ese papel: al cobrar, su existencia baja con las hojas usadas.</param>
/// <param name="Producto">El nombre de ese producto, como se eligió.</param>
/// <param name="ConLoPropio">
/// Que trae <paramref name="Margen"/> y <paramref name="VarianteId"/>: una caja de antes no los conoce y, sin esto, al guardar los
/// borraría. Sin él, se quedan como estaban.
/// </param>
public sealed record PapelCostoDto(string Tamano, string Grupo, decimal PrecioPaquete, int HojasPaquete, decimal? Margen = null, Guid? VarianteId = null,
    string? Producto = null, bool ConLoPropio = false, bool SigueInventario = false);

/// <summary>Un tramo del margen: desde ese costo (del trabajo o de cada hoja), ese margen.</summary>
public sealed record TramoMargenDto(decimal Desde, decimal Margen);

/// <summary>Cómo se elige el margen de un trabajo (en Control Print, el escalado del mayoreo).</summary>
public enum MargenDeImpresiones
{
    /// <summary>El mismo para todo.</summary>
    Unico,

    /// <summary>Por tramos del costo del trabajo: entre más grande, menos margen.</summary>
    PorCostoDelTrabajo,

    /// <summary>Por tramos del costo de cada hoja.</summary>
    PorCostoDeLaHoja,

    /// <summary>
    /// Por las curvas (2026-11-08): cada cara con el margen de su tinta, por el factor de las caras del trabajo (<see cref="CurvasMargenDto"/>).
    /// </summary>
    PorCurvas,
}

/// <summary>Un punto de una curva del margen, con sus cantidades exactas.</summary>
/// <param name="X">En la curva por tinta, la tinta de la cara (%); en la curva por caras, las caras impresas del trabajo.</param>
/// <param name="Y">En la curva por tinta, el margen (%); en la curva por caras, el factor (%) que multiplica ese margen.</param>
public sealed record PuntoCurvaDto(decimal X, decimal Y);

/// <summary>
/// Las curvas del margen (2026-11-08). Entre dos puntos, recta sobre el logaritmo de x; antes del primero y después del último, el valor del
/// extremo. Cada una con 2 a 12 puntos, x mayor que cero y sin repetir.
/// </summary>
/// <param name="PorTinta">
/// La tinta de cada cara (%: la suma de sus canales sobre el área; texto ≈ 5 %, con fotos ≈ 40 %, toda llena ≈ 100 % o más, hasta 400 %) → su
/// margen (%, de 0 a 1,000).
/// </param>
/// <param name="PorCaras">Las caras impresas del trabajo (páginas × copias entre N por hoja) → el factor del margen (%, de 0 a 200).</param>
public sealed record CurvasMargenDto(IReadOnlyList<PuntoCurvaDto> PorTinta, IReadOnlyList<PuntoCurvaDto> PorCaras);

/// <summary>
/// Los márgenes de una impresora con sus propios consumibles (2026-11-08, el dueño: «el mismo documento se vende al precio que calcula cada
/// impresora con sus costos y su configuración de márgenes»). El cobro mínimo y el redondeo siguen siendo de la sucursal.
/// </summary>
public sealed record MargenesImpresionDto(
    MargenDeImpresiones Margen, decimal MargenUnico, IReadOnlyList<TramoMargenDto> TramosPorTrabajo, IReadOnlyList<TramoMargenDto> TramosPorHoja,
    decimal? MargenPapel, CurvasMargenDto Curvas);

/// <summary>Los márgenes de una impresora como deben quedar; vacíos, vuelve a los de la sucursal.</summary>
public sealed record SolicitudMargenesImpresora(Guid UsuarioId, MargenesImpresionDto? Margenes);

/// <summary>
/// El probador de las curvas: un trabajo de <paramref name="Caras"/> caras, todas con <paramref name="Tinta"/> % de tinta, con los costos de la
/// impresora (vacío: la primera) y las curvas que se están escribiendo (aunque no estén guardadas ni elegidas).
/// </summary>
/// <param name="Tamano">Carta, Oficio o A4.</param>
/// <param name="TipoPapel">El tipo de papel del driver (Plain…), como al cotizar.</param>
/// <param name="MargenPapel">
/// El margen del papel para esta prueba (%), si se cambió en el probador (2026-11-22); vacío: el del papel en la tabla de papeles. No se
/// guarda.
/// </param>
public sealed record SolicitudProbarCurvas(
    Guid UsuarioId, int? Impresora, CurvasMargenDto Curvas, decimal Tinta, int Caras, bool Color, string Tamano, string TipoPapel,
    decimal? MargenPapel = null);

/// <summary>Lo que daría el probador: el margen de cada cara, el factor, el precio y su desglose; y el precio con el margen de hoy.</summary>
/// <param name="MargenPorTinta">El de la curva por tinta para esa tinta (%).</param>
/// <param name="Factor">El de la curva por caras para esas caras (%).</param>
/// <param name="Margen">El de cada cara: margen por tinta × factor (%).</param>
/// <param name="PrecioCaraCentavos">Lo que le toca a cada cara, antes de redondear el trabajo.</param>
/// <param name="PrecioHoyCentavos">El mismo trabajo con el margen como está hoy (el modo elegido).</param>
/// <param name="MargenHoy">De dónde sale el de hoy («mayoreo: …»); vacío con uno para todo.</param>
/// <param name="Papel">El papel de la tabla de papeles que se probó («Carta normal»); vacío en un servicio de antes (2026-11-22).</param>
/// <param name="MargenDelPapel">
/// El margen de ese papel en la tabla (el suyo o, sin él, el del papel general), para precargarlo en el probador; vacío: el mismo que lo
/// demás.
/// </param>
/// <param name="MargenDelPapelPropio">Si <paramref name="MargenDelPapel"/> es el suyo (si no, el del papel general).</param>
/// <param name="HojaCentavos">Lo que cuesta cada hoja de ese papel (su paquete entre sus hojas); vacío si no tiene precio.</param>
public sealed record PruebaCurvasDto(
    decimal MargenPorTinta, decimal Factor, decimal Margen, decimal CostoCaraCentavos, decimal PrecioCaraCentavos, long PrecioCentavos, bool CobroMinimo,
    long TintaCentavos, long PapelCentavos, long OtrosCentavos, long CostoCentavos, long PrecioHoyCentavos, decimal MargenHoyPorcentaje, string? MargenHoy,
    string? Papel = null, decimal? MargenDelPapel = null, bool MargenDelPapelPropio = false, decimal? HojaCentavos = null);

/// <summary>Comparar las curvas con lo que se imprimió de verdad (los últimos <paramref name="Dias"/> días).</summary>
public sealed record SolicitudCompararCurvas(Guid UsuarioId, int? Impresora, CurvasMargenDto Curvas, int Dias = 30);

/// <summary>Lo impreso en esos días: lo que se cobró (o se pidió), lo que daría hoy con sus costos de hoy, y con las curvas.</summary>
/// <param name="Trabajos">Los que se compararon: impresiones y copias del panel; sin las no vendidas ni las incluidas en un trámite.</param>
/// <param name="HoyCentavos">Con los costos y el margen de hoy (sin las curvas): la diferencia contra esto es solo de las curvas.</param>
/// <param name="Mayores">Las diferencias más grandes entre hoy y con las curvas, primero las mayores.</param>
public sealed record ComparacionCurvasDto(
    int Dias, int Trabajos, long CobradoCentavos, long HoyCentavos, long ConCurvasCentavos, IReadOnlyList<DiferenciaCurvasDto> Mayores);

/// <param name="Tinta">La tinta promedio de sus caras (%).</param>
/// <param name="Margen">Cómo salió con las curvas («curva: …»).</param>
public sealed record DiferenciaCurvasDto(
    DateTime FechaLocal, string Documento, string? Impresora, int Caras, decimal Tinta, long CobradoCentavos, long HoyCentavos, long ConCurvasCentavos,
    string? Margen);

/// <summary>
/// Lo principal de los costos de impresión de la sucursal (<c>Medicion.CostSettings</c>), dicho en español: cada cartucho, el papel de
/// cada tamaño, la caja de mantenimiento, el margen (con sus tramos), el cobro mínimo y el redondeo. Lo demás (la calibración, la luz,
/// la depreciación, los tipos de papel…) se queda como está.
/// </summary>
/// <param name="MargenUnico">El de <see cref="MargenDeImpresiones.Unico"/>, en porcentaje: precio = costo × (1 + margen).</param>
/// <param name="MinimoATodos">Sin efecto desde el #283 (el cobro mínimo vale para todo trabajo); ya no está en la Configuración.</param>
/// <param name="RedondeoA">El precio se redondea hacia arriba a este múltiplo (1: pesos cerrados); 0, al centavo.</param>
/// <param name="MargenPapel">
/// El margen propio del papel, en porcentaje (el papel suele llevar menos que la tinta); vacío, el mismo margen que lo demás
/// (revisión del 2026-10-31: se usaba al calcular, pero no se veía).
/// </param>
/// <param name="Curvas">Las curvas del margen (2026-11-08); vacías al pedir un cambio (una caja de antes), se quedan como están.</param>
/// <param name="MinimoDePaginas">
/// Con menos páginas (caras impresas), ninguna página debajo del cobro mínimo (2026-11-30; por páginas desde el 2026-12-01); 0, sin él. Vacío al pedir un cambio (una caja de
/// antes): se queda como está.
/// </param>
public sealed record CostosImpresionDto(
    IReadOnlyList<CartuchoCostoDto> Cartuchos, IReadOnlyList<PapelCostoDto> Papeles, decimal CajaMantenimiento, MargenDeImpresiones Margen,
    decimal MargenUnico, IReadOnlyList<TramoMargenDto> TramosPorTrabajo, IReadOnlyList<TramoMargenDto> TramosPorHoja, decimal CobroMinimo,
    bool MinimoATodos, decimal RedondeoA, decimal? MargenPapel = null, CurvasMargenDto? Curvas = null, PapelPorOmisionDto? PapelPorOmision = null,
    int? MinimoDePaginas = null);

/// <summary>
/// El papel por omisión (2026-11-29): un renglón de los papeles (su tamaño y su grupo). Con él se cobra lo que no dice su papel o trae uno que no
/// está en la lista.
/// </summary>
public sealed record PapelPorOmisionDto(string Tamano, string Grupo);

/// <summary>Un papel de la lista, para cambiar el de una impresión en F2 (2026-11-29): sin costos, para cualquier cajero.</summary>
/// <param name="TipoPapel">El tipo de papel (de Windows) con que se cotiza este papel: el primero de su grupo («Cartulina» → ThickPaper).</param>
/// <param name="CobraPorHojaCentavos">
/// Lo que se cobra por la hoja de ese papel (2026-11-29): su precio por hoja con el margen del papel (el suyo o el del papel general), como el
/// «Cobra por hoja» de la Configuración. Vacío si no tiene precio o su margen es el de todo el trabajo (entonces depende de cada impresión).
/// </param>
public sealed record PapelParaElegirDto(string Tamano, string Grupo, string Nombre, bool PorOmision, string? TipoPapel = null,
    long? CobraPorHojaCentavos = null);

/// <summary>
/// El papel del inventario en que de verdad salió una impresión (P en F2, 2026-11-30): su variante. La tinta no cambia; cambia lo que se cobra de
/// papel (su precio de menudeo por hoja) y lo que baja del inventario al cobrar.
/// </summary>
/// <param name="VarianteId">El producto del papel; <see cref="Guid.Empty"/>: que vuelva al papel de la Configuración (revisión del PR #258).</param>
public sealed record SolicitudPapelImpresion(Guid UsuarioId, Guid VarianteId);

/// <summary>
/// Los costos de la sucursal para Configuración › Impresoras e impresiones: solo para quien tiene «Ver costos, utilidad y margen» (lo
/// revisa el servicio).
/// </summary>
/// <param name="DeControlPrint">
/// Este servicio lee la cola de Control Print (la caja 2): los costos vienen de allá, se guardan solos y aquí solo se ven.
/// </param>
/// <param name="LeidosLocal">Con Control Print: cuándo se leyeron de allá por última vez desde que arrancó el servicio.</param>
/// <param name="GuardadosLocal">Cuándo cambiaron por última vez los de la sucursal (de Control Print o de aquí).</param>
/// <param name="Aviso">Lo que hay que saber de ellos (los de fábrica de Control Print, que no se usan); vacío si nada.</param>
/// <param name="Faltan">Los precios que faltan (en cero): sin ellos, el precio sale de menos. También los de las impresoras con sus propios consumibles.</param>
/// <param name="PuedeCambiar">Quien pregunta los cambia aquí: con «Configurar la impresora» y sin Control Print.</param>
/// <param name="Impresoras">
/// Las impresoras activas con sus propios consumibles (2026-11-03: la L5590, con sus botellas): las demás usan los de arriba. Esos se
/// cambian aquí aunque haya Control Print (allá no están), con «Configurar la impresora».
/// </param>
/// <param name="HojasLlenas">
/// Por cada impresora activa, lo que cuesta de tinta una hoja carta llena de negro según el modelo (2026-12-07): solo se muestra. Vacío en un
/// servicio de antes.
/// </param>
public sealed record EstadoCostosImpresionDto(
    CostosImpresionDto Costos, bool DeControlPrint, DateTime? LeidosLocal, DateTime? GuardadosLocal, string? Aviso, IReadOnlyList<string> Faltan,
    bool PuedeCambiar, IReadOnlyList<ConsumiblesImpresoraDto>? Impresoras = null, IReadOnlyList<HojaLlenaDto>? HojasLlenas = null);

/// <summary>
/// Lo que cuesta de tinta, según el modelo, una hoja carta llena de negro en esa impresora, a calidad normal en papel normal, con sus cartuchos
/// (o botellas) y su calibración (<see cref="Medicion.CostCalculator.FullBlackLetterSheetInk"/>).
/// </summary>
public sealed record HojaLlenaDto(int Numero, string Nombre, long TintaCentavos);

/// <summary>Los consumibles propios de una impresora (2026-11-03): la tinta de la L5590 va en botellas y no usa los cartuchos de la sucursal.</summary>
/// <param name="Numero">El de la impresora.</param>
/// <param name="Tintas">Negro, Cian, Magenta y Amarillo: el precio de cada botella (o cartucho) y lo que rinde.</param>
/// <param name="CajaMantenimiento">El precio de su caja de mantenimiento; vacío: no está en sus costos (no se cobra).</param>
/// <param name="Faltan">Los precios que le faltan (en cero).</param>
/// <param name="PaginasPorCaja">Las caras que dura su caja de mantenimiento; vacío: no está en sus costos (no se cobra).</param>
/// <param name="Margenes">Sus propios márgenes (2026-11-08); vacío: los de la sucursal.</param>
public sealed record ConsumiblesImpresoraDto(
    int Numero, string Nombre, PerfilImpresora Perfil, IReadOnlyList<CartuchoCostoDto> Tintas, decimal? CajaMantenimiento, IReadOnlyList<string> Faltan,
    int? PaginasPorCaja = null, MargenesImpresionDto? Margenes = null);

/// <summary>Los consumibles propios de una impresora como deben quedar: quien entró con «Configurar la impresora» y «Ver costos, utilidad y margen».</summary>
/// <param name="CajaMantenimiento">El precio de su caja; vacío, como está. Si no tenía, se le pone solo con <paramref name="PaginasPorCaja"/>.</param>
/// <param name="PaginasPorCaja">Las caras que dura su caja (para ponérsela si no tenía, o cambiarlas; después la calibración las corrige).</param>
public sealed record SolicitudConsumiblesImpresora(
    Guid UsuarioId, IReadOnlyList<CartuchoCostoDto> Tintas, decimal? CajaMantenimiento = null, int? PaginasPorCaja = null);

/// <summary>Los costos como deben quedar: quien entró a la caja con «Configurar la impresora» y «Ver costos, utilidad y margen».</summary>
/// <param name="UsuarioId">Quien entró a la caja.</param>
public sealed record SolicitudCostosImpresion(Guid UsuarioId, CostosImpresionDto Costos);

// ── La impresora (entrega 5, parte 2) ───────────────────────────────────────

/// <param name="Host">IP o nombre de la impresora en la red; vacío, no se lee.</param>
public sealed record ConfiguracionImpresoraDto(string? Host, int AvisoTintaPorcentaje, int MinutosEntreLecturas);

/// <summary>Cómo se lee la impresora: lo cambia quien entró a la caja con «Configurar la impresora» (la Configuración nueva, entrega 7).</summary>
/// <param name="UsuarioId">Quien entró a la caja.</param>
public sealed record SolicitudConfiguracionImpresora(Guid UsuarioId, ConfiguracionImpresoraDto Configuracion);

/// <summary>Aplicar la calibración de la tinta: quien entró a la caja con «Configurar la impresora».</summary>
/// <param name="UsuarioId">Quien entró a la caja.</param>
public sealed record SolicitudCalibracion(Guid UsuarioId);

/// <summary>
/// La calibración escrita a mano (2026-11-28): la corrección de cada tinta (1 es sin corregir; de 0.2 a 6) y, si se sabe, las caras que dura
/// una caja de mantenimiento.
/// </summary>
public sealed record SolicitudCalibracionAMano(Guid UsuarioId, double K, double C, double M, double Y, int? PaginasPorCaja);

/// <summary>Niveles en porcentaje restante (vacío: la impresora no lo dijo) y contadores de caras.</summary>
public sealed record LecturaImpresoraDto(
    DateTime TomadaLocal, int? TintaK, int? TintaC, int? TintaM, int? TintaY, int? Mantenimiento, long? Contador, long? ContadorColor,
    long? ContadorBN, string? Serie);

/// <summary>Lo que contó la impresora contra lo registrado (impresiones de las PC y copias cobradas) en un periodo.</summary>
/// <param name="SinRegistrar">Caras que contó y nadie registró: copias sin cobrar, impresiones desde el celular, páginas de prueba.</param>
public sealed record ComparacionContadorDto(
    DateTime DesdeLocal, DateTime HastaLocal, long Contadas, long? ContadasColor, int CarasImpresas, int CarasCopias, long SinRegistrar,
    long? SinRegistrarColor);

/// <param name="Error">Por qué falló la última lectura (vacío si respondió).</param>
/// <param name="OtraSerie">
/// En su IP contesta otra impresora (otra serie; 2026-11-08): qué pasa y qué hacer. Mientras, sus lecturas no se guardan ni verifican sus hojas.
/// </param>
public sealed record EstadoImpresoraDto(
    ConfiguracionImpresoraDto Configuracion, LecturaImpresoraDto? Ultima, string? Error, ComparacionContadorDto? Hoy, string? OtraSerie = null);

// ── Varias impresoras por sucursal (2026-11-03) ─────────────────────────────

/// <summary>Una impresora de la sucursal y cómo está: sus niveles, su contador contra lo registrado y cómo se lee.</summary>
/// <param name="Numero">Su número en la sucursal: el que va en caja.json (<c>ColasImpresion</c>).</param>
/// <param name="ConsumiblesPropios">Su tinta no es la de la sucursal (la L5590): sus precios van aparte en los costos.</param>
/// <param name="Contador">Sus tarjetas «Copias o celular» (2026-11-08): cómo están y lo del día. Vacío de un servicio de antes.</param>
/// <param name="FactorCotizacion">La corrección de la tinta al cotizar en ella (2026-11-08; 1: sin corregir).</param>
/// <param name="PrecisionCotizar">Qué tan preciso es cotizar en ella, con lo cotizado que se imprimió igual.</param>
public sealed record ImpresoraDto(
    int Numero, string Nombre, PerfilImpresora Perfil, bool Activa, EstadoImpresoraDto Estado, bool ConsumiblesPropios,
    ContadorDeImpresoraDto? Contador = null, double FactorCotizacion = 1, PrecisionCotizarDto? PrecisionCotizar = null);

/// <summary>Lo cotizado contra lo impreso en una impresora (2026-11-08), de los últimos <see cref="Dias"/> días.</summary>
/// <param name="Pares">Cotizaciones que se imprimieron igual (mismas páginas y ajustes).</param>
/// <param name="DiferenciaPorcentaje">Cuánto salió lo impreso contra lo cotizado, en promedio (positivo: cotizar dio menos).</param>
/// <param name="FactorSugerido">La corrección que los igualaría (con menos de 5 pares, vacío).</param>
public sealed record PrecisionCotizarDto(int Pares, double? DiferenciaPorcentaje, double? FactorSugerido, int Dias = 90);

/// <summary>Una impresora nueva en la sucursal: quien entró a la caja con «Configurar la impresora».</summary>
/// <param name="Host">Su IP o nombre en la red; vacío, no se lee (se escribe después).</param>
public sealed record SolicitudNuevaImpresora(Guid UsuarioId, string Nombre, PerfilImpresora Perfil, string? Host = null);

/// <summary>
/// Cambiar una impresora: cómo se lee, su nombre o darla de baja (o de alta otra vez). Lo vacío se queda como está. Quien entró a la caja
/// con «Configurar la impresora».
/// </summary>
/// <param name="Contador">Sus tarjetas «Copias o celular» (2026-11-08): si se ponen, la tinta con que se estiman y la pausa que cierra una.</param>
/// <param name="FactorCotizacion">La corrección de la tinta al cotizar en ella (2026-11-08), de 0.5 a 2.</param>
public sealed record SolicitudCambioImpresora(
    Guid UsuarioId, ConfiguracionImpresoraDto? Configuracion = null, string? Nombre = null, bool? Activa = null, AjustesContadorDto? Contador = null,
    double? FactorCotizacion = null);

/// <summary>Qué se hizo en «Colas de esta PC» (2026-12-09), para la bitácora.</summary>
public enum AccionColaDeCaja
{
    /// <summary>Cambió de qué impresora es la cola (o si se vigila).</summary>
    Vigilar,

    /// <summary>Se activó «Conservar documentos impresos».</summary>
    Conservar,

    /// <summary>Se quitó «Conservar documentos impresos».</summary>
    QuitarConservar,

    /// <summary>Se borraron los documentos ya impresos que la cola guardaba.</summary>
    BorrarImpresos,
}

/// <summary>
/// Lo que se hizo en «Colas de esta PC» de una caja (2026-12-09), solo para anotarlo en la bitácora: la configuración vive en el caja.json
/// de esa PC. El texto lo arma el servicio con estos campos; nunca lleva nombres de documentos, solo cuentas.
/// </summary>
/// <param name="Antes">El número de impresora de antes; vacío: no se vigilaba.</param>
/// <param name="Despues">El de después; vacío: ya no se vigila.</param>
/// <param name="Quedo">Si quedó (con «Conservar» o al borrar: si Windows lo dejó).</param>
/// <param name="Borrados">Al borrar: cuántos se quitaron.</param>
/// <param name="Quedaron">Al borrar: cuántos no dejó quitar Windows.</param>
public sealed record SolicitudColaDeCaja(
    Guid UsuarioId, Guid CajaId, string Cola, AccionColaDeCaja Accion, int? Antes = null, int? Despues = null, bool Quedo = true, int Borrados = 0,
    int Quedaron = 0);

/// <param name="Canal">Negro, Cian, Magenta o Amarillo.</param>
/// <param name="Observado">Puntos de nivel que bajó el cartucho en la impresora.</param>
/// <param name="Estimado">Puntos que estimó el modelo para los mismos periodos.</param>
/// <param name="Factor">La corrección que se aplicaría al costo de esa tinta.</param>
/// <param name="Actual">La corrección que se usa hoy.</param>
/// <param name="Limpieza">Puntos que bajó en intervalos sin impresiones (limpiezas de cabezal), separados de la calibración.</param>
public sealed record CanalCalibradoDto(string Canal, double Observado, double Estimado, double? Proporcion, double Factor, double Actual, string Calidad,
    double Limpieza = 0);

/// <summary>La tinta real (niveles de la impresora) contra la estimada por el modelo: con esto se corrigen los costos.</summary>
public sealed record CalibracionDto(
    DateTime? DesdeLocal, DateTime? HastaLocal, IReadOnlyList<CanalCalibradoDto> Canales, long CarasImpresora, long CarasRegistradas,
    int? PaginasPorCaja, int PaginasPorCajaActual, IReadOnlyList<string> Cambios, DateTime? AplicadaLocal,
    int VentanaDias = Medicion.CalibrationSettings.DefaultWindowDays, DateTime? ReiniciadaLocal = null);

// ── Las caras que nadie registró: las tarjetas «Copias o celular» (2026-11-08) ──

/// <summary>
/// Lo que la tarjeta «Copias o celular» dice de su contador: las caras que contó la impresora y nadie registró (copias del panel o lo
/// impreso desde un celular), entre qué horas, y con qué tinta se estimó su precio (Carta, papel normal).
/// </summary>
/// <param name="Contadas">Las que contó la impresora para esta tarjeta.</param>
/// <param name="ContadasColor">De ellas, a color; vacío si la impresora no lo dice: el cajero elige.</param>
/// <param name="DesdeLocal">La lectura de antes de la primera cara.</param>
/// <param name="HastaLocal">La lectura de la última cara.</param>
public sealed record TarjetaDelContadorDto(int Contadas, int? ContadasColor, DateTime DesdeLocal, DateTime HastaLocal, double CoberturaBN, double CoberturaColor);

/// <summary>
/// Partir o corregir una tarjeta «Copias o celular»: cuántas de sus caras fueron copias del panel (salen como copias, en su línea) y
/// cuántas se cobran como del celular (lo demás que se le cuenta no se cobra). Lo que se escribe no puede pasar de lo que contó la impresora.
/// </summary>
/// <param name="CajaId">La caja que la parte: las copias quedan registradas en ella.</param>
public sealed record SolicitudPartirTarjeta(Guid UsuarioId, Guid CajaId, int CopiasBN, int CopiasColor, int CelularBN, int CelularColor);

/// <summary>«Ya se cobró como copias»: la tarjeta se junta con unas copias del panel ya registradas.</summary>
public sealed record SolicitudLigarTarjeta(Guid UsuarioId, Guid CopiasId);

/// <summary>Unas copias del panel registradas hoy, para ligar con una tarjeta «Copias o celular».</summary>
/// <param name="Impresora">En cuál se registraron, si la sucursal tiene más de una.</param>
public sealed record CopiasParaLigarDto(Guid Id, string Documento, DateTime FechaLocal, int Caras, int CarasColor, long PrecioCentavos,
    EstadoCobroImpresion Cobro, string? Impresora);

/// <summary>Las tarjetas «Copias o celular» de una impresora, como deben quedar (Configuración › Impresoras e impresiones).</summary>
/// <param name="CoberturaBN">Tinta negra por cara en B/N (%).</param>
/// <param name="CoberturaColor">Cada tinta por cara a color (%).</param>
/// <param name="PausaSegundos">Sin caras nuevas durante esto, se cierra la tarjeta.</param>
public sealed record AjustesContadorDto(bool Activas, double CoberturaBN, double CoberturaColor, int PausaSegundos);

/// <summary>
/// Lo del día de una impresora: lo que contó, lo registrado y lo que fue a tarjetas, cobradas o no.
/// </summary>
/// <param name="Contadas">Caras que contó la impresora.</param>
/// <param name="Impresas">Las registradas desde las PC (lo que salió).</param>
/// <param name="Copias">Las copias del panel registradas (a mano o al partir una tarjeta).</param>
/// <param name="EnTarjetas">Las que fueron a tarjetas «Copias o celular».</param>
/// <param name="Cobradas">De ellas, en tarjetas cobradas.</param>
/// <param name="PorCobrar">En tarjetas que siguen por cobrar.</param>
/// <param name="NoVendidas">En tarjetas marcadas como no vendidas.</param>
/// <param name="SinTarjeta">Las que nadie registró y todavía no están en una tarjeta (la que va a salir, o lo de antes de ponerlas).</param>
public sealed record ConciliacionDelDiaDto(long Contadas, int Impresas, int Copias, int EnTarjetas, int Cobradas, int PorCobrar, int NoVendidas,
    long SinTarjeta);

/// <summary>Las tarjetas «Copias o celular» de una impresora y lo del día.</summary>
/// <param name="Hoy">Vacío sin dos lecturas del contador hoy.</param>
public sealed record ContadorDeImpresoraDto(AjustesContadorDto Ajustes, ConciliacionDelDiaDto? Hoy);

// ── Reportes › Impresiones por período (2026-11-20) ──────────────────────

/// <summary>
/// Lo de un grupo de impresiones de unos días (un día, quien atendió, una PC, una impresora o un tipo): cuántas, cuántas caras y
/// cómo quedó su cobro. El costo, solo para quien tiene «Ver costos, utilidad y margen» (vacío si no).
/// </summary>
/// <param name="Nombre">El grupo como se lee («Ana», «CAJA2», «WF-6590 1», «Copias del panel»); en los días, vacío (va la fecha).</param>
/// <param name="Fecha">El día, en la tabla de cada día.</param>
/// <param name="Caras">Las que se registraron (en las de la impresora con atasco, las que se mandaron).</param>
/// <param name="CobradoCentavos">Lo cobrado de las que se cobraron (o el precio con que se cobraron).</param>
/// <param name="PorCobrarCentavos">El precio de las que siguen por cobrar.</param>
/// <param name="NoVendidasCentavos">El precio de las no vendidas: lo que se dejó de cobrar.</param>
/// <param name="EnTramite">Copias de un trámite: se cobran con su producto, no llevan precio.</param>
/// <param name="CostoCentavos">El costo de todo lo que se imprimió.</param>
/// <param name="CostoCobradoCentavos">El costo de lo que se cobró: lo cobrado menos esto es la utilidad.</param>
/// <param name="PerdidaCentavos">El costo de las no vendidas.</param>
public sealed record ResumenImpresionesDto(
    string? Nombre, DateOnly? Fecha, int Trabajos, int Caras, int CarasColor, int Hojas,
    int Cobradas, long CobradoCentavos, int PorCobrar, long PorCobrarCentavos, int NoVendidas, long NoVendidasCentavos, int EnTramite,
    long? CostoCentavos, long? CostoCobradoCentavos, long? PerdidaCentavos)
{
    /// <summary>Lo cobrado menos su costo (vacío sin el permiso).</summary>
    public long? UtilidadCentavos => CostoCobradoCentavos is { } costo ? CobradoCentavos - costo : null;
}

/// <summary>Las no vendidas de unos días con un motivo: cuántas, su precio y (con el permiso) su costo.</summary>
public sealed record NoVendidasPorMotivoDto(MotivoNoVendida Motivo, int Cuantas, int Caras, long PrecioCentavos, long? CostoCentavos);

/// <summary>
/// Un trabajo de esos días en que la impresora contó menos caras de las que se mandaron (un atasco o una cancelación en el panel).
/// </summary>
/// <param name="SoloLoQueSalio">Se decidió cobrar solo lo que salió (su precio ya es ese).</param>
public sealed record HojasQueFaltaronDto(
    Guid Id, DateTime FechaLocal, string Documento, string Pc, string? Impresora, string? Atendio, int Caras, int CarasContadas,
    EstadoCobroImpresion Cobro, bool SoloLoQueSalio, long PrecioCentavos, int? NumeroDelDia = null);

/// <summary>
/// Cada impresión de esos días, para el Excel (sin la miniatura): el detalle de los totales, como el reporte de Control Print.
/// </summary>
public sealed record TrabajoDelPeriodoDto(
    Guid Id, DateTime FechaLocal, TipoTrabajoImpresion Tipo, string Documento, string Pc, string? Impresora, string? Atendio, int Paginas,
    int Copias, int Caras, int CarasColor, int Hojas, int? CarasContadas, string Tamano, string TipoPapel, EstadoCobroImpresion Cobro,
    MotivoNoVendida? Motivo, long PrecioCentavos, long? CostoCentavos, int? NumeroDelDia = null);

/// <summary>
/// Reportes › Impresiones por período (2026-11-20): lo que se imprimió de un día a otro, en la sucursal, con su cobro; por día,
/// por quien atendió, por PC, por impresora y por tipo; las no vendidas por motivo y las hojas que faltaron. Es lo que daba el
/// reporte de Control Print, para que nada se pierda al quitarlo. Para quien tiene «Ver reportes de ventas»; el costo, la utilidad
/// y la pérdida, con «Ver costos, utilidad y margen» (<see cref="VeCosto"/>).
/// </summary>
/// <param name="Trabajos">Cada impresión (solo en el Excel; en la pantalla, vacío).</param>
/// <param name="Piloto">El piloto con eleventa: mientras se cobra en eleventa.</param>
public sealed record ImpresionesPorPeriodoDto(
    DateOnly Desde, DateOnly Hasta, DateOnly Hoy, bool VeCosto, bool Piloto, ResumenImpresionesDto Totales,
    IReadOnlyList<ResumenImpresionesDto> Dias, IReadOnlyList<ResumenImpresionesDto> PorAtendio, IReadOnlyList<ResumenImpresionesDto> PorPc,
    IReadOnlyList<ResumenImpresionesDto> PorImpresora, IReadOnlyList<ResumenImpresionesDto> PorTipo,
    IReadOnlyList<NoVendidasPorMotivoDto> NoVendidas, IReadOnlyList<HojasQueFaltaronDto> Faltaron, IReadOnlyList<TrabajoDelPeriodoDto> Trabajos,
    IReadOnlyList<ServicioDelPeriodoDto>? Servicios = null, IReadOnlyList<ServiciosPorTipoDto>? ServiciosPorTipo = null,
    IReadOnlyList<ReconocidosPorTipoDto>? Reconocidos = null,
    IReadOnlyList<PrecioCambiadoDelPeriodoDto>? PreciosCambiados = null, BitacoraDeCopiasDto? Bitacora = null, CuadreConElCorteDto? Cuadre = null);

/// <summary>
/// Cómo se llega del «Cobrado» de Impresiones por período al «Impresiones» del corte de esos días (auditoría 2, A8-07). El reporte cuenta por el
/// día en que se imprimió; el corte suma, por el día en que se cobró, los renglones «Impresiones» y «Copias» de las ventas (las pagadas, no las
/// canceladas), y los servicios con su producto (CURP, RECIBO, ACTA) van en su propio renglón. Cada paso se explica; lo que no, queda en
/// <see cref="PorRevisar"/>. Son precios, no costos: lo ve todo el que ve el reporte.
/// </summary>
/// <param name="CobradoDeLoImpreso">El «Cobrado» del reporte: lo impreso en estos días que ya se cobró.</param>
/// <param name="CobradoOtroDia">De eso, lo que se cobró en una venta de otro día (después).</param>
/// <param name="CuantasCobradasOtroDia">Cuántas impresiones son.</param>
/// <param name="ImpresoOtroDia">Lo impreso otro día que se cobró en una venta de estos días.</param>
/// <param name="CuantasImpresasOtroDia">Cuántas impresiones son.</param>
/// <param name="CobradoEnEstosDias">Las impresiones cobradas en las ventas de estos días: el «Cobrado» contado por el día en que se cobró.</param>
/// <param name="ConSuProducto">De eso, lo de los servicios que se cobraron con su producto (CURP, RECIBO, ACTA), en su propio renglón.</param>
/// <param name="DeControlPrint">Lo de la cola de Control Print cobrado en esas ventas, que va en los mismos renglones.</param>
/// <param name="Devuelto">
/// Renglones «Impresiones» y «Copias» de esas ventas que después se devolvieron: el corte los cuenta en la venta (y los resta en las
/// devoluciones), y sus impresiones volvieron a estar por cobrar.
/// </param>
/// <param name="EnElCorte">Los renglones «Impresiones» y «Copias» de las ventas de estos días: lo que suma el corte de esos días.</param>
/// <param name="VentasPorRevisar">
/// Las ventas en que no cuadra (hasta <see cref="CuadreConElCorteDto.MaximoPorRevisar"/>, de la más vieja a la más nueva): con todo en orden, ninguna.
/// </param>
public sealed record CuadreConElCorteDto(
    long CobradoDeLoImpreso, long CobradoOtroDia, int CuantasCobradasOtroDia, long ImpresoOtroDia, int CuantasImpresasOtroDia, long CobradoEnEstosDias,
    long ConSuProducto, long DeControlPrint, long Devuelto, long EnElCorte, IReadOnlyList<VentaQueNoCuadraDto> VentasPorRevisar)
{
    /// <summary>Cuántas ventas que no cuadran se enseñan.</summary>
    public const int MaximoPorRevisar = 20;

    /// <summary>
    /// Lo que ninguno de los pasos explica: el corte menos lo que las impresiones dicen que se cobró. Con todo en orden es cero. Si no, es para
    /// revisar: un renglón que no lleva lo que dicen sus impresiones (una impresión que se cambió después de cobrarse, por ejemplo).
    /// </summary>
    public long PorRevisar => EnElCorte - (CobradoEnEstosDias - ConSuProducto + DeControlPrint + Devuelto);
}

/// <summary>Una venta de esos días en que el renglón «Impresiones» (o «Copias») no lleva lo que dicen sus impresiones (A8-07).</summary>
/// <param name="EnElRenglon">Lo que llevan sus renglones «Impresiones» y «Copias»: lo que cuenta el corte.</param>
/// <param name="DeSusImpresiones">Lo que dicen sus impresiones (sin las de un servicio con su producto, con lo de Control Print y lo devuelto).</param>
public sealed record VentaQueNoCuadraDto(Guid VentaId, string Folio, DateTime CobradaLocal, long EnElRenglon, long DeSusImpresiones);

/// <summary>
/// La bitácora de copias y de lo impreso sin PC (docs/propuestas/cuenta-de-copias.md, paso 1): solo con «Rastreo de copias» encendido en la
/// sucursal. Por hora y por día, lo que contaron las impresoras de toda la sucursal al lado de lo que se cobró. Solo muestra.
/// </summary>
/// <param name="Horas">Cada hora con algo, en orden.</param>
/// <param name="Dias">El total de cada día.</param>
/// <param name="Productos">Lo cobrado de cada producto de copias y lo cobrado por monto (los productos que se cobran por importe), en el período.</param>
/// <param name="Servicios">Los servicios vendidos en el período, cuántos de cada uno.</param>
/// <param name="PorCajero">Lo cobrado por cada cajero (lo contado no tiene cajero: la impresora no sabe quién la usó).</param>
/// <param name="SinProductosDeCopias">La sucursal no ha dicho qué productos son copias: solo cuentan las copias de F2.</param>
/// <param name="NormalPorHora">
/// Lo usual de «posible sin cobrar» en una hora, de las semanas de antes en esta sucursal; vacío: «todavía sin historial».
/// </param>
/// <param name="NormalPorDia">Lo usual en un día, igual.</param>
/// <param name="SinVentasDelPos">
/// Ningún día del período se cobró en el POS (la sucursal solo lee y cobra en eleventa): no hay copias cobradas que comparar.
/// </param>
/// <param name="DiasEstimadosDeHistorial">
/// Cuántos días de las semanas de antes se pudieron estimar (con copias, sin huecos ni cobros por monto): con menos de
/// <see cref="TextosDeLaBitacora.DiasParaLoUsual"/>, todavía no hay «lo normal».
/// </param>
public sealed record BitacoraDeCopiasDto(IReadOnlyList<HoraDeLaBitacoraDto> Horas, IReadOnlyList<HoraDeLaBitacoraDto> Dias,
    IReadOnlyList<CobradoEnLaBitacoraDto> Productos, IReadOnlyList<CobradoEnLaBitacoraDto> Servicios, IReadOnlyList<CobradoEnLaBitacoraDto> PorCajero,
    bool SinProductosDeCopias, RangoDeLaBitacoraDto? NormalPorHora = null, RangoDeLaBitacoraDto? NormalPorDia = null, bool SinVentasDelPos = false,
    int DiasEstimadosDeHistorial = 0)
{
    /// <summary>La línea de «lo normal»: el rango por día y por hora, o lo que falta para tenerlo.</summary>
    public string LoNormal => NormalPorDia is { } nd
        ? $"{TextosDeLaBitacora.Normal(nd, "un día")}{(NormalPorHora is { } nh ? " " + TextosDeLaBitacora.Normal(nh, "una hora") : "")}"
        : TextosDeLaBitacora.SinHistorial(DiasEstimadosDeHistorial);
}

/// <summary>Lo usual de «posible sin cobrar» (de <paramref name="Desde"/> a <paramref name="Hasta"/> caras), de <paramref name="Dias"/> días de historial.</summary>
public sealed record RangoDeLaBitacoraDto(long Desde, long Hasta, int Dias);

/// <summary>
/// Una hora (o un día) de la bitácora. Lo contado son <b>caras</b> (una copia a doble cara cuenta 2); lo cobrado, <b>piezas</b> (se cobra 1).
/// Vacíos: «sin dato» (una impresora que no separa las copias, o no dice cuáles a color).
/// </summary>
/// <param name="Inicio">La hora (o el día, a las 0:00), hora de la tienda.</param>
/// <param name="Contado">Lo que contaron las impresoras.</param>
/// <param name="CarasCopiadas">De eso, las copias del panel.</param>
/// <param name="CarasCopiadasColor">De las copias, a color.</param>
/// <param name="Impreso">Lo contado menos las copias.</param>
/// <param name="DesdePc">Lo que mandaron las PC (lo que contó la impresora de cada trabajo, si se sabe).</param>
/// <param name="SinPc">Lo impreso menos lo de las PC (nunca negativo: lo dice en sus notas).</param>
/// <param name="CopiasCobradas">Piezas: las ventas de los productos de copias de la sucursal y las copias cobradas de F2.</param>
/// <param name="TarjetasCobradas">Caras de las tarjetas «Copias o celular» o «Celular o sin registrar» cobradas (mientras haya tarjetas).</param>
/// <param name="ServiciosVendidos">Cuántos servicios se vendieron.</param>
/// <param name="PorMontoCentavos">Lo cobrado por monto (los productos que se cobran por importe): no dice cuántas copias fueron.</param>
/// <param name="PosibleSinCobrar">
/// Aproximado: caras copiadas menos las caras de las copias cobradas (las de F2 con sus caras, a doble cara o no; las de un producto, una cara cada
/// pieza). Vacío si no se puede estimar (<paramref name="SinEstimar"/> dice por qué): sin ventas del POS, con lo que no se pudo contar (una hora
/// sin lectura, un tramo que no se contó), sin la tabla de copias o con cobros por monto. Negativo: se cobró más de lo que se contó, y la fila lo
/// dice en sus notas.
/// </param>
/// <param name="Cobraban">
/// Quién vendió en esa hora y, con «(en turno)», quien solo tenía el turno abierto (un turno de más de un día, solo si vendió). No dice quién sacó
/// las copias (<see cref="TextosDeLaBitacora.Cobraban"/>).
/// </param>
/// <param name="FueraDeLoNormal">Si «posible sin cobrar» pasa de lo usual, dicho con texto.</param>
public sealed record HoraDeLaBitacoraDto(DateTime Inicio, long Contado, long? CarasCopiadas, long? CarasCopiadasColor, long? Impreso, long DesdePc,
    long? SinPc, decimal CopiasCobradas, long TarjetasCobradas, decimal ServiciosVendidos, long PorMontoCentavos, IReadOnlyList<string> Notas,
    long? PosibleSinCobrar = null, string? SinEstimar = null, IReadOnlyList<string>? Cobraban = null, string? FueraDeLoNormal = null);

/// <summary>
/// Cómo leer la bitácora de copias (el dueño, 2026-12-01): en el reporte y en una hoja del Excel. Distingue tres casos y dice lo que la tabla no
/// sabe.
/// </summary>
public static class TextosDeLaBitacora
{
    public const string Titulo = "Cómo leer esta tabla";

    public static readonly IReadOnlyList<(string Caso, string Donde)> Casos =
    [
        ("Copias que se sacaron y no se registraron (se olvidaron, o se cobraron y no se anotaron)",
            "Aquí: más caras copiadas que copias cobradas. La columna «Posible sin cobrar» lo estima por hora."),
        ("Dinero que no llegó al cajón", "No aquí: en el corte de caja (lo cobrado contra lo contado del efectivo)."),
        ("Un descuido o algo a propósito",
            "En cómo se repite con los días. Un descuido es poco, suelto y se va. Algo a propósito se repite, en el mismo turno y en cantidades parecidas."),
    ];

    public static readonly IReadOnlyList<string> Cuidados =
    [
        "Caras contra piezas: una copia a doble cara son 2 caras y se cobra 1 pieza. Las copias de F2 llevan sus caras; las de un producto cuentan una cara cada una.",
        "Lo cobrado por monto (un producto que se cobra por importe) no dice cuántas copias fueron: en esa hora no se estima «Posible sin cobrar».",
        "Solo las ventas del POS: lo cobrado en otra caja que no es del POS (eleventa) no está aquí.",
        "«Impreso sin PC» incluye lo que la impresora imprime sola (la hoja de prueba de inyectores, un reporte) y lo que llega tarde de una PC sin red.",
        "Horas sin lectura: lo contado cae en la hora de la siguiente lectura, y la fila lo dice. Esas horas, y el día que las tiene, no se estiman ni se comparan con lo normal.",
        "Un tramo que no se contó (otra serie, el contador bajó o saltó): sus copias quedan «sin dato», no en cero, y la hora no se estima.",
        "Por hora es aproximado: una copia se cobra antes o después de sacarla. El total del día es más seguro. Un número negativo es eso: se cobró más de lo que se contó en esa hora.",
        Cobraban,
    ];

    /// <summary>Junto a la columna «Cobraban» (revisión del PR #300): no señala a quien sacó las copias.</summary>
    public const string Cobraban = "«Cobraban»: quién tenía turno o vendió en esa hora; no dice quién sacó las copias. «(en turno)»: tenía el turno abierto y no vendió en esa hora.";

    /// <summary>Con menos días estimados que esto en las semanas de antes, todavía no se dice qué es lo normal.</summary>
    public const int DiasParaLoUsual = 7;

    /// <summary>Una hora (o un día) con lo que no se pudo contar: no se estima.</summary>
    public static string NoSeEstimaPorHuecos(bool dia) =>
        $"No se estima: {(dia ? "ese día" : "en esta hora")} hay lo que no se pudo contar (ver las notas).";

    /// <summary>Lo cobrado de más que lo contado, dicho.</summary>
    public static string CobradoDeMas(long caras, bool dia) =>
        $"Se cobraron {caras} caras más de las que contaron las impresoras {(dia ? "ese día" : "en esta hora")}: copias cobradas antes de sacarlas o sacadas en otra hora.";

    /// <summary>Un día sin ventas del POS en la sucursal (solo lee y cobra en eleventa).</summary>
    public const string SinVentasDelPos = "Esta sucursal no cobró en el POS ese día: no hay copias cobradas que comparar.";

    /// <summary>Todo el período sin ventas del POS.</summary>
    public const string SinVentasDelPosEnElPeriodo =
        "Esta sucursal no cobra en el POS (solo lee y cobra en eleventa): no hay copias cobradas que comparar. La bitácora sirve cuando el POS cobra.";

    /// <summary>Sin «lo normal» todavía: cuántos días se pudieron estimar de los que hacen falta.</summary>
    public static string SinHistorial(int estimados) =>
        $"Lo normal: todavía sin historial ({estimados} de {DiasParaLoUsual} días que se pudieron estimar en las 4 semanas de antes).";

    public static string Normal(RangoDeLaBitacoraDto r, string en) =>
        $"Lo normal en {en}: de {r.Desde} a {r.Hasta} caras ({r.Dias} días de historial)."
        + (r.Desde < 0 ? " Un número negativo: se cobró más de lo que contaron las impresoras (copias cobradas antes de sacarlas o en otra hora)." : "");
}

/// <summary>Un renglón de lo cobrado en la bitácora: un producto, un servicio o un cajero, con cuánto (piezas) y su importe.</summary>
public sealed record CobradoEnLaBitacoraDto(string Nombre, decimal Cantidad, long ImporteCentavos);

/// <summary>
/// Un servicio marcado en F2 (2026-11-28), con lo que se cobró y cómo eran sus documentos: para ver en unos meses cuántos se hicieron, cuánto se
/// cobraron y qué características tenían. Se cobra como impresión: lo cobrado ya va en las impresiones del reporte.
/// </summary>
/// <param name="Sugerido">Lo que sugería F2 por el nombre (vacío si nada): para ver qué tanto acierta.</param>
/// <param name="Cobro">Cómo está su primera impresión: cobrada, por cobrar, no vendida.</param>
public sealed record ServicioDelPeriodoDto(
    Guid Id, DateTime MarcadoLocal, DateTime ImpresoLocal, string Servicio, string? Nota, string? Sugerido, int Impresiones, int Paginas, int Caras,
    int CarasColor, long CobradoCentavos, long PrecioImpresionCentavos, long? CostoCentavos, string Documentos, string Pc, string Atendio,
    EstadoCobroImpresion Cobro);

/// <summary>Los servicios marcados, por tipo (2026-11-28).</summary>
public sealed record ServiciosPorTipoDto(string Servicio, int Servicios, int Impresiones, int Caras, long CobradoCentavos, long PrecioImpresionCentavos,
    long? CostoCentavos);

/// <summary>
/// Lo que se reconoce por el nombre (la CURP, el recibo de CFE…), marcado o no (2026-11-28): del POS y del historial de Control Print (traído con
/// <c>importar-historial-control-print</c>), cada origen aparte.
/// </summary>
/// <param name="PrecioCentavos">Lo que costaba imprimirlas (sin el servicio).</param>
/// <param name="Marcados">De esas, cuántas se marcaron como servicio (solo las del POS).</param>
public sealed record ReconocidosPorTipoDto(string Servicio, string Origen, int Trabajos, int Caras, long PrecioCentavos, long? CostoCentavos, int Marcados);

/// <summary>
/// Una impresión con el precio cambiado a mano (2026-11-29, Ctrl+E en F2): lo que tenía, lo que se cobra, quién lo cambió y cuándo. Es lo que
/// el reporte de Control Print tenía «por tipo de precio».
/// </summary>
public sealed record PrecioCambiadoDelPeriodoDto(
    Guid Id, DateTime FechaLocal, string Documento, string Pc, string? Atendio, string? Cambio, DateTime? CuandoLocal, long AntesCentavos,
    long PrecioCentavos, string? Nota, EstadoCobroImpresion Cobro, int? NumeroDelDia = null)
{
    public long DiferenciaCentavos => PrecioCentavos - AntesCentavos;
}

/// <summary>Las palabras de «Impresiones por período»: las mismas en la pantalla y en el Excel.</summary>
public static class TextosDeImpresionesPorPeriodo
{
    /// <summary>Lo que hay que saber de los servicios (2026-11-28).</summary>
    public const string ComoCuentanLosServicios = "Los servicios se cobran como impresiones (en el ticket, el corte y eleventa): lo que se cobró ya "
        + "está en las demás hojas. «Imprimirlo» es su precio de impresión; «Por el servicio», lo que se cobró de más.";

    public const string ComoSeReconocen = "Por el nombre del documento (la CURP, el recibo de CFE, el acta, la constancia del SAT, la vigencia del IMSS, "
        + "las citas), de 5 caras o menos, marcado o no. Lo de Control Print viene de su historial; en los días en que los dos miraban la misma "
        + "cola, una impresión puede estar en los dos.";

    public static string Motivo(MotivoNoVendida motivo) => motivo switch
    {
        MotivoNoVendida.NoEraLoQueQueria => "No era lo que quería",
        MotivoNoVendida.SalioMal => "Salió mal",
        MotivoNoVendida.Atasco => "Atasco",
        _ => "Otro",
    };

    public static string Tipo(TipoTrabajoImpresion tipo) => tipo switch
    {
        TipoTrabajoImpresion.Impresion => "Desde las PC",
        TipoTrabajoImpresion.Copia => "Copias del panel",
        TipoTrabajoImpresion.Contador => "Copias o celular (por el contador)",
        _ => tipo.ToString(),
    };

    public static string Cobro(EstadoCobroImpresion cobro) => cobro switch
    {
        EstadoCobroImpresion.Cobrada => "Cobrada",
        EstadoCobroImpresion.PorCobrar => "Por cobrar",
        EstadoCobroImpresion.NoVendida => "No vendida",
        EstadoCobroImpresion.EnTramite => "En un trámite",
        _ => cobro.ToString(),
    };

    public const string ComoCuenta =
        "Cuenta por el día en que se imprimió, aunque se haya cobrado otro día. Las copias de un trámite se cobran con su producto y no llevan precio.";

    public const string ComoCuentaElCosto =
        "La utilidad es lo cobrado menos el costo de lo cobrado; la pérdida, el costo de las no vendidas.";

    public const string Piloto =
        "En el piloto con eleventa, aquí sale lo impreso desde las cajas del POS; si algo se cobró directo en eleventa sin pasarlo por F2, sigue «Por cobrar».";

    /// <summary>Por qué el «Cobrado» de este reporte no es el «Impresiones» del corte (A8-07).</summary>
    public const string ComoCuadra =
        "El corte suma, por el día en que se cobró, los renglones «Impresiones» y «Copias» de las ventas. Este reporte cuenta por el día en que se "
        + "imprimió, y los servicios con su producto (CURP, RECIBO, ACTA) van en su propio renglón del ticket: por eso los dos números no son iguales.";

    /// <summary>Lo que dice el reporte si al cuadrar con el corte queda algo sin explicar (A8-07).</summary>
    public static string PorRevisar(string monto) =>
        $"Quedan {monto} sin explicar entre las impresiones y el corte: en estas ventas, el renglón no lleva lo que dicen sus impresiones (una que "
        + "se cambió después de cobrarse, por ejemplo). Revísalas.";
}

// ── Las hojas en las charolas (2026-11-28) ──────────────────────────────────

/// <summary>Cómo está una charola de una impresora: lo que se calcula que le queda y su último llenado (horas de México).</summary>
/// <param name="Quedan">Vacío si nunca se anotó un llenado (y la impresora no lo dice).</param>
/// <param name="Tamano">El papel de su último llenado, o el que suele llevar.</param>
/// <param name="Nivel">«Informativo», «Atencion» o «Urgente» si tiene aviso; vacío si no.</param>
public sealed record CharolaPapelDto(
    int Numero, string Nombre, int Capacidad, string Tamano, int? Quedan, int Esperadas, DateTime HastaLocal, bool Pico, bool SinPapel,
    DateTime? LlenadoLocal, int? Puestas, string? Nivel);

/// <summary>El papel de una impresora, charola por charola.</summary>
public sealed record PapelImpresoraDto(int Numero, string Nombre, IReadOnlyList<CharolaPapelDto> Charolas);

/// <summary>Un llenado: cuántas hojas se pusieron, o «la llené» (lo que le cabe), y de qué tamaño (Carta, Oficio o A4).</summary>
public sealed record SolicitudLlenadoPapel(Guid UsuarioId, int Charola, int Hojas, bool Llena, string? Tamano);


// ── Las impresiones en el celular (2026-11-28) ─────────────────────────────

/// <summary>
/// Lo que falta cobrar en la sucursal, como lo ve F2, para el celular (<c>GET /api/cajas/{id}/impresiones</c>): sin costos ni margen.
/// </summary>
/// <param name="Firma">Cambia cuando cambia algo de la lista (también lo que lleva un ticket de un celular): con la misma, no hay que volver a bajarla.</param>
public sealed record ImpresionesParaElCelularDto(long Firma, IReadOnlyList<ImpresionPorCobrarDto> DeLaSucursal, ColaControlPrintDto ControlPrint);

/// <summary>Cómo está una impresión que llevó un ticket del celular (para que la app avise si ya se había cobrado o se cobró después).</summary>
/// <param name="Id">La del módulo; vacío si es de Control Print.</param>
/// <param name="ControlPrint">El número de Control Print; vacío si es del módulo.</param>
/// <param name="Estado">«por-cobrar», «cobrada», «no-vendida», «en-tramite» o «no-esta».</param>
/// <param name="VentaId">La venta en que se cobró (si se cobró).</param>
public sealed record EstadoDeImpresionDto(Guid? Id, long? ControlPrint, string Estado, Guid? VentaId = null, string? Folio = null, string? Caja = null,
    DateTime? CobradaLocal = null, string? Documento = null);

/// <summary>
/// <c>409 impresiones</c> (2026-11-28): una impresión del módulo que iba en el ticket ya no está por cobrar (se cobró en otro ticket, se marcó
/// no vendida…): no se cobró nada. Se quitan las de <see cref="Quitar"/> y se cobra otra vez con el mismo Id.
/// </summary>
public sealed record ImpresionesAlCobrarDto(string Mensaje, IReadOnlyList<Guid> Quitar, string Codigo = ImpresionesAlCobrarDto.CodigoDelError)
{
    public const string CodigoDelError = "impresiones";
}
