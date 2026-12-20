using PapeleriaPos.Impresiones;
using PapeleriaPos.Nucleo.Avisos;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Clientes;
using PapeleriaPos.Nucleo.Configuracion;
using PapeleriaPos.Nucleo.Control;
using PapeleriaPos.Nucleo.Historico;
using PapeleriaPos.Nucleo.Importacion;
using PapeleriaPos.Nucleo.Inventario;
using PapeleriaPos.Nucleo.Telegram;
using PapeleriaPos.Nucleo.Turnos;
using PapeleriaPos.Nucleo.Usuarios;
using PapeleriaPos.Nucleo.Ventas;

namespace PapeleriaPos.Datos;

/// <summary>
/// Qué sube al central (docs/propuestas/central-subida-y-cuadre.md, decisión 2): cada entidad del modelo está aquí, en
/// <see cref="Viajan"/> o en <see cref="NoViajan"/>. Una prueba lo exige, como con <see cref="LoQueLlevaLaCopia"/>: quien agregue
/// una tabla decide si viaja o la suite no pasa. Lo que viaja sube fila por fila, tal cual, con su llave de siempre (los Guid
/// que nacen en la tienda): así el central puede después juntar los catálogos de las sucursales (la 6.2) sin volver a
/// pedirle nada a cada una.
/// <para>
/// De lo que viaja, unas columnas no suben nunca, por seguridad o privacidad (<see cref="NoSuben"/>, aprobado por el dueño el
/// 2026-11-30): ni el PIN, ni la llave de cada caja, ni la miniatura ni el nombre del documento de un cliente. Las fotos de los productos sí.
/// </para>
/// </summary>
public static class LoQueSubeAlCentral
{
    /// <summary>Lo que sube, fila por fila: el catálogo, lo que se vende, se cobra, se cuenta, se compra y se imprime.</summary>
    private static readonly HashSet<Type> ViajanTipos =
    [
        // El catálogo, con sus fotos (dueño, 2026-11-30: JPEG de unos 15 KB dentro de la base) y lo que dice de dónde vino
        // cada producto (el mapeo de la importación y lo decidido al depurar): con eso se emparejan después las sucursales.
        typeof(Sucursal), typeof(Departamento), typeof(Marca), typeof(Producto), typeof(Variante), typeof(Presentacion),
        typeof(CodigoBarras), typeof(Precio), typeof(PrecioHistorial), typeof(Proveedor), typeof(ProveedorVariante),
        typeof(Sinonimo), typeof(FotoProducto), typeof(Promocion), typeof(AlcancePromocion), typeof(MapeoImportacion),
        typeof(DecisionDepuracion), typeof(MayoreoPorRevisar), typeof(RenglonHojaCodigos),
        typeof(Exhibidor), typeof(LugarExhibidor), typeof(ProductoExhibido),
        typeof(TemporadaDelAnio), typeof(RenglonTemporadaDelAnio), typeof(ContadoDeTemporada),
        typeof(TarjetaDePrecio), typeof(ConsultaDePrecio),

        // La configuración de la sucursal.
        typeof(ConfiguracionSucursal), typeof(ConfiguracionTicket),

        // Quién entra y qué puede (sin su PIN), las cajas (sin su llave), los turnos y los cortes.
        typeof(Usuario), typeof(PermisoUsuario), typeof(Caja), typeof(Turno), typeof(MovimientoCaja), typeof(AperturaCajon),
        typeof(Corte), typeof(CorteConteo), typeof(Autorizacion), typeof(Bitacora), typeof(DetalleBitacora),

        // La venta y lo que la acompaña.
        typeof(Venta), typeof(VentaLinea), typeof(Cobro), typeof(Devolucion), typeof(DevolucionLinea),
        typeof(ClienteRegistrado), typeof(MovimientoCredito), typeof(Abono), typeof(RevisionCredito),
        typeof(VentaHistorica), typeof(VentaHistoricaLinea),
        // Hasta dónde está completo el historial de eleventa (la marca del panel): con ella el central suma sin contar dos veces.
        typeof(HistorialDeEleventa),

        // Lo del piloto con eleventa que entra al corte del día: los turnos que se juntaron con los suyos y las devoluciones
        // de ida y vuelta (mueven efectivo y existencias). La bandeja del puente no (abajo).
        typeof(TurnoEnEleventa), typeof(TurnoPropioDeEleventa), typeof(DevolucionDeEleventa), typeof(DevolucionDesdeEleventa),

        // El inventario: existencias, kardex y cada documento que lo mueve.
        typeof(Existencia), typeof(MovimientoInventario), typeof(Compra), typeof(CompraConteo), typeof(CompraRenglon),
        typeof(CompraDocumento), typeof(LigaProveedor), typeof(OrdenCompra), typeof(OrdenRenglon), typeof(AperturaPaquete),
        typeof(AjusteInventario), typeof(EntradaInventario), typeof(CostoCapturado), typeof(Traspaso), typeof(TraspasoRenglon),
        typeof(ConteoCiclico), typeof(ConteoCiclicoRenglon), typeof(ConteoDepartamento), typeof(CapturaConteo),
        typeof(ConteoDepartamentoRenglon), typeof(ConteoDelCelular), typeof(ConteoDelCelularRenglon),

        // Las impresiones: lo impreso, lo cobrado, las impresoras, sus lecturas, el papel y los costos.
        typeof(TrabajoImpresion), typeof(CotizacionImpresion), typeof(ServicioDeImpresion), typeof(ConfiguracionImpresion),
        typeof(Impresora), typeof(LecturaImpresora), typeof(LlenadoPapel), typeof(HistorialCostosImpresion),
        typeof(TrabajoHistorialControlPrint), typeof(TrabajoControlPrintCobrado),
    ];

    /// <summary>Lo que no sube: colas y marcas de esta base, lo que solo vale en el momento y lo de Telegram.</summary>
    private static readonly HashSet<Type> NoViajanTipos =
    [
        // Contadores de esta base: los folios y las versiones de la copia de las cajas. Lo quitado de esa copia (Borrados) es
        // para las cajas de la sucursal; al central el borrado le llega por la bandeja. Y la bandeja misma.
        typeof(Secuencia), typeof(Borrado), typeof(PorSubir),
        // La identidad de esta instalación (paso 1): es de esta base, no de la tienda. Su época va en el encabezado de cada lote.
        typeof(EstaInstalacion),
        // La bandeja del puente con eleventa y sus marcas: el estado del puente en esta PC, no lo que pasó en la tienda.
        typeof(EnvioAEleventa), typeof(BaseDeLaBandeja), typeof(DetencionDelPuente), typeof(FolioRepetidoEnEleventa),
        // Las recepciones y aperturas de paquete que van a eleventa: la cola y el emparejado con el eleventa de esta sucursal.
        typeof(RecepcionEleventaRenglon), typeof(AperturaEleventa), typeof(ExistenciaInicialEleventa),
        // Telegram (en pausa): sus chats, sus códigos de vinculación, sus mensajes y lo que se pidió por él.
        typeof(ChatTelegram), typeof(CodigoVinculacion), typeof(MensajeTelegram), typeof(SolicitudRemota),
        // Los avisos de la caja (el «!»): el estado del momento, que cada módulo pone y quita.
        typeof(Aviso),
        // Lo que se buscó por nombre en cada caja: solo ordena la búsqueda de esa caja.
        typeof(Busqueda),
        // Los permisos de antes de la entrega 1: ya nada decide con ellos (solo los leyó una vez la migración).
        typeof(ReglaPermiso),
    ];

    /// <summary>De lo que viaja, las columnas que no suben nunca (por su propiedad del modelo).</summary>
    private static readonly Dictionary<Type, HashSet<string>> NoSubenColumnas = new()
    {
        // El PIN (su huella) y los intentos fallidos: un secreto no sale de la tienda mientras el central no lo necesite. Cómo
        // bajan los usuarios se decide en la 6.2.
        [typeof(Usuario)] = [nameof(Usuario.PinHash), nameof(Usuario.IntentosFallidos), nameof(Usuario.BloqueadoHastaUtc)],
        // La huella de la llave de cada caja.
        [typeof(Caja)] = [nameof(Caja.LlaveHuella)],
        // La miniatura de un trabajo de impresión es la imagen del documento de un cliente, y el nombre del documento es el
        // del archivo del cliente (dueño, 2026-11-30): no suben. En su lugar el central lo llamará «Impresión N», con el
        // consecutivo del día en la sucursal que se fija al registrarla y ya no cambia (paso 3b). Todo lo demás sí: el cobro, las horas, las hojas, las caras, la tinta de cada color, el costo y el
        // precio. Los *Json de estas tablas guardan ajustes, cobertura y costos, no nombres (revisado el 2026-11-30).
        [typeof(TrabajoImpresion)] = [nameof(TrabajoImpresion.Miniatura), nameof(TrabajoImpresion.Documento)],
        [typeof(TrabajoHistorialControlPrint)] = [nameof(TrabajoHistorialControlPrint.Documento)],
        [typeof(TrabajoControlPrintCobrado)] = [nameof(TrabajoControlPrintCobrado.Documento)],
        [typeof(CotizacionImpresion)] = [nameof(CotizacionImpresion.Documento)],
        // El archivo de una factura de compra (el XML o el PDF, hasta 10 MB) se queda en la tienda al principio (el dueño, 2026-12-02: «si
        // solo catálogo al principio»): la fila sube sin él. Si después hace falta, irá por un camino aparte.
        [typeof(CompraDocumento)] = [nameof(CompraDocumento.Contenido)],
    };

    /// <summary>
    /// De lo que viaja, las columnas que suben, una por una (revisión del PR #269): una columna nueva en una tabla que viaja no sube
    /// sola. Hasta que alguien la ponga aquí o en <see cref="NoSubenColumnas"/>, la prueba de la clasificación no pasa (y mientras,
    /// no sube). La llave siempre va.
    /// </summary>
    private static readonly Dictionary<Type, HashSet<string>> SubenColumnas = new()
    {
        [typeof(Abono)] = ["Id", "AutorizoCancelacionId", "CajaId", "CambioCentavos", "CanceladoPorId", "CanceladoUtc", "ClienteId",
            "EnContingencia", "FechaUtc", "Forma", "FueraDeCorteUtc", "MontoCentavos", "MotivoCancelacion", "RecibidoCentavos",
            "RedondeoCentavos", "Referencia", "SaldoAnteriorCentavos", "SaldoCentavos", "SucursalId", "Tipo", "TurnoId", "UsuarioId",
            "Vence", "Verificacion", "VerificadoPorId", "VerificadoUtc"],
        [typeof(AjusteInventario)] = ["Id", "AutorizoId", "Cantidad", "Causa", "CostoCentavos", "FechaUtc", "Motivo", "SucursalId", "Tipo",
            "UsuarioId", "VarianteId"],
        [typeof(AlcancePromocion)] = ["Id", "DepartamentoId", "MarcaId", "ModificadoUtc", "PrecioCentavos", "PromocionId", "VarianteId",
            "Version"],
        [typeof(AperturaCajon)] = ["Id", "CajaId", "FechaUtc", "Motivo", "Nota", "TurnoId", "UsuarioId", "VentaId"],
        [typeof(AperturaPaquete)] = ["Id", "Cantidad", "CantidadDestino", "CostoCentavos", "DestinoId", "FechaUtc", "OrigenId",
            "SucursalId", "UsuarioId"],
        [typeof(Autorizacion)] = ["Id", "Accion", "AutorizadorId", "CajaId", "CreadaUtc", "Detalle", "MontoCentavos", "PorTelegram",
            "SolicitanteId", "SucursalId", "UsadaUtc", "VenceUtc"],
        [typeof(Bitacora)] = ["Id", "Accion", "AutorizoId", "CajaId", "Detalle", "EnContingencia", "FechaUtc", "Huella",
            "MontoCentavos", "Resultado", "SucursalId", "UsuarioId", "VentaId"],
        [typeof(Caja)] = ["Id", "Activa", "AltaUtc", "Equipo", "EsPrincipal", "ImpresoraDeTickets", "ModificadoUtc", "Nombre", "Serie",
            "SucursalId", "Version"],
        [typeof(ClienteRegistrado)] = ["Id", "Activo", "ApartarSinPagar", "DescuentoCentesimas", "LimiteCreditoCentavos", "MayoreoSiempre",
            "ModificadoUtc", "Nombre", "Nota", "PedidoSinAnticipo", "PlazoCreditoDias", "PorRevisar", "SucursalId", "Telefono", "Version"],
        [typeof(Cobro)] = ["Id", "CambioCentavos", "Forma", "MontoCentavos", "RecibidoCentavos", "Referencia", "VentaId", "Verificacion",
            "VerificadoPorId", "VerificadoUtc"],
        [typeof(CodigoBarras)] = ["Id", "Codigo", "ModificadoUtc", "Origen", "PresentacionId", "Version"],
        [typeof(Compra)] = ["Id", "AbiertaUtc", "CerradaUtc", "ConFactura", "ContadaUtc", "CosteoId", "Documento", "Estado", "Folio",
            "MarcadoUtc", "MarcoId", "Motivo", "MovioExistencias", "OrdenId", "ProveedorId", "RecibioId", "SucursalId"],
        [typeof(CompraConteo)] = ["Id", "Cantidad", "CantidadBase", "Codigo", "CompraId", "DelEncargado", "Descripcion", "PresentacionId",
            "VarianteId"],
        [typeof(CompraDocumento)] = ["Id", "Avisos", "CargadoUtc", "CompraId", "Folio", "Nombre", "RfcEmisor", "Tipo",
            "TotalCentavos", "UsuarioId", "Uuid"],
        [typeof(CompraRenglon)] = ["Id", "Agregado", "Cantidad", "CantidadBase", "CodigoProveedor", "CompraId", "DelDocumento",
            "Descripcion", "ImporteCentavos", "Llego", "Nota", "Nuevo", "Orden", "PresentacionId", "PresentacionReconocidaId",
            "SugerenciaId", "Unidad", "VarianteId"],
        [typeof(ConfiguracionImpresion)] = ["SucursalId", "CostosJson", "ModificadoUtc"],
        [typeof(ConfiguracionSucursal)] = ["SucursalId", "AdministrarMinimos", "AlertasApagadas", "Direccion", "ElPosMandaEnElCatalogo",
            "EtiquetasAjusteXDecimas", "EtiquetasAjusteYDecimas", "EtiquetasFormato", "EtiquetasPropio", "FichasEnEspera",
            "FondoSugeridoCentavos", "HoraApertura", "HoraCierre", "LimiteEfectivoCentavos", "MandarConteosAEleventa",
            "MargenMinimoCentesimas", "MinutosSinConexion", "ModificadoUtc", "NombreTienda", "ProductosDeCopias", "Rapidos", "RastreoDeCopias",
            "RecibirEnElPos",
            "SugeridoCoberturaDias",
            "SugeridoColchonDias", "Telefono", "UmbralAjusteCentavos", "UmbralCorteCentavos", "UmbralDevolucionCentavos",
            "UmbralSalidaCentavos", "VariantesCompactas", "Version"],
        [typeof(ConfiguracionTicket)] = ["SucursalId", "AlCobrar", "Encabezado", "Formato", "ImprimirLoDelCelular", "LogoAlto",
            "LogoAncho", "LogoBits", "ModificadoUtc", "Pie", "Version"],
        [typeof(ConsultaDePrecio)] = ["Id", "CajaId", "FechaUtc", "SucursalId", "VarianteId"],
        [typeof(ConteoCiclico)] = ["Id", "CreadoUtc", "Fecha", "SucursalId"],
        [typeof(ConteoCiclicoRenglon)] = ["Id", "Contado", "ContadoPorId", "ContadoUtc", "ConteoId", "CostoDiferenciaCentavos", "Esperado",
            "Orden", "VarianteId"],
        [typeof(ConteoDelCelular)] = ["Id", "CajaId", "CapturadoUtc", "CapturoId", "CelularId", "ContadoUtc", "ContoId", "Estado",
            "Motivo", "RecibidoUtc", "ResolvioId", "ResueltoUtc", "SucursalId"],
        [typeof(ConteoDelCelularRenglon)] = ["Id", "Aceptado", "AjusteEleventa", "Contado", "ContadoUtc", "ConteoId",
            "CostoDiferenciaCentavos", "Descripcion", "Desde", "Detalle", "Eleventa", "EleventaMotivo", "MarcaUtc", "Orden", "Sistema",
            "Superado", "VarianteId"],
        [typeof(ConteoDepartamento)] = ["Id", "AbiertoPorId", "AbiertoUtc", "DepartamentoId", "Estado", "SucursalId", "TerminadoPorId",
            "TerminadoUtc"],
        [typeof(CapturaConteo)] = ["Id", "Cantidad", "CapturadoUtc", "ConteoId", "Esperado", "QuitadaPorId", "QuitadaUtc", "UsuarioId",
            "VarianteId"],
        [typeof(ConteoDepartamentoRenglon)] = ["Id", "Contado", "ConteoId", "CostoDiferenciaCentavos", "Esperado", "VarianteId"],
        [typeof(Corte)] = ["Id", "Abonos", "AbonosEfectivoCentavos", "AbonosTarjetaCentavos", "AbonosTransferenciaCentavos",
            "Cancelaciones", "ContadoCentavos", "CreditoCentavos", "DevolucionesCentavos", "DiferenciaCentavos", "EfectivoVentasCentavos",
            "EnContingencia", "EntradasCentavos", "EsperadoCentavos", "FechaUtc", "FondoCentavos", "RealizadoPorId", "RedondeoCentavos",
            "SaldoDevueltoCentavos", "SalidasCentavos", "TarjetaCentavos", "Tipo", "TransferenciaCentavos", "TurnoId", "Ventas"],
        [typeof(CorteConteo)] = ["Id", "Cantidad", "CorteId", "DenominacionCentavos"],
        [typeof(CostoCapturado)] = ["Id", "CostoUnitarioCentavos", "FechaUtc", "UsuarioId", "VarianteId"],
        [typeof(CotizacionImpresion)] = ["Id", "CajaId", "Calidad", "Caras", "CarasColor", "Color", "Copias", "CostoCentavos", "CreadaUtc",
            "Duplex", "FactorCotizacion", "Hojas", "ImpresoraId", "LigadaUtc", "MismosAjustes", "ModificadaUtc", "DiaDelNumero", "NumeroDelDia", "Paginas",
            "PaginasDocumento", "PaginasPorHoja", "PrecioCentavos", "PrecioImpresoCentavos", "Rango", "SucursalId", "Tamano",
            "TintaImpresa", "TintaSinCorregir", "TipoPapel", "TrabajoId", "UsuarioId", "VenceUtc"],
        [typeof(DecisionDepuracion)] = ["Id", "Descripcion", "DestinoEleventa", "DestinoId", "FactorMilesimas", "FechaUtc",
            "OrigenEleventa", "PrecioCentavos", "Tipo", "Unidad", "UsuarioId", "VarianteId"],
        [typeof(Departamento)] = ["Id", "Activo", "MargenMinimoCentesimas", "ModificadoUtc", "Nombre", "Version"],
        [typeof(DetalleBitacora)] = ["BitacoraId", "Contenido", "Tipo"],
        [typeof(Devolucion)] = ["Id", "AlCreditoCentavos", "AutorizoId", "CajaId", "EsCancelacion", "FechaUtc", "Motivo",
            "RedondeoCentavos", "ReembolsoEfectivoCentavos", "SucursalId", "TotalCentavos", "TurnoId", "UsuarioId", "VentaId"],
        [typeof(DevolucionDeEleventa)] = ["Id", "Articulos", "AutorizoId", "CajaEleventa", "CajaId", "CajaNombre", "FechaUtc", "Folio",
            "Motivo", "MovimientoId", "RedondeoCentavos", "ReembolsoEfectivoCentavos", "SucursalId", "Ticket", "TicketEleventa",
            "TicketTotalCentavos", "TotalCentavos", "TurnoId", "TurnoTicketEleventa", "UsuarioId", "VendidoUtc"],
        [typeof(DevolucionDesdeEleventa)] = ["Id", "Articulos", "Caja", "Cajero", "DevolucionEleventa", "DevolucionId", "DevueltaUtc",
            "EsCancelacion", "PorRevisar", "Propia", "RevisadaUtc", "TicketEleventa", "TotalCentavos", "VentaId", "VistaUtc"],
        [typeof(DevolucionLinea)] = ["Id", "Cantidad", "CostoCentavos", "DevolucionId", "ImporteCentavos", "RegresaAlInventario",
            "VentaLineaId"],
        [typeof(EntradaInventario)] = ["Id", "Cantidad", "CostoCentavos", "CostoEscrito", "CostoUnitarioCentavos", "FechaUtc",
            "SucursalId", "UsuarioId", "VarianteId"],
        [typeof(Exhibidor)] = ["Id", "Activo", "DesdeDia", "DesdeMes", "HastaDia", "HastaMes", "ModificadoUtc", "Nombre", "Orden", "Tipo",
            "Version"],
        [typeof(Existencia)] = ["SucursalId", "VarianteId", "Cantidad", "CostoCentavos", "Version"],
        [typeof(FotoProducto)] = ["VarianteId", "Alto", "Ancho", "Datos", "Huella", "ModificadoUtc", "Version"],
        [typeof(TrabajoHistorialControlPrint)] = ["Id", "Caras", "CarasColor", "Cobro", "Cola", "Copias", "CostoCentavos", "DetectadoUtc",
            "Estado", "Hojas", "ImportadoUtc", "DiaDelNumero", "NumeroDelDia", "Paginas", "Pc", "PrecioCentavos", "SucursalId", "Tamano", "TipoPapel",
            "TrabajoId"],
        [typeof(HistorialCostosImpresion)] = ["Id", "CostosJson", "DesdeUtc", "HastaUtc", "ImpresoraId", "PorLosDe", "SucursalId"],
        [typeof(HistorialDeEleventa)] = ["Id", "ActualizadoUtc", "CompletoDesdeUtc", "HastaUtc", "LlegoAlInicio", "SucursalId"],
        [typeof(RenglonHojaCodigos)] = ["Id", "Orden", "SucursalId", "VarianteId"],
        [typeof(Impresora)] = ["Id", "Activa", "AvisoTintaPorcentaje", "ContadorJson", "CostosJson", "CreadaUtc", "FactorCotizacion",
            "Host", "MinutosEntreLecturas", "Nombre", "Numero", "Perfil", "SucursalId"],
        [typeof(LecturaImpresora)] = ["Id", "Contador", "ContadorBN", "ContadorColor", "ContadorCopias", "ContadorCopiasColor", "Hojas",
            "ImpresoraId", "Mantenimiento", "Serie", "SucursalId", "TintaC", "TintaK", "TintaM", "TintaY", "TomadaUtc"],
        [typeof(LigaProveedor)] = ["Id", "Clave", "ModificadaUtc", "PresentacionId", "ProveedorId"],
        [typeof(LlenadoPapel)] = ["Id", "AnotadoUtc", "Charola", "ImpresoraId", "Puestas", "Quedaron", "SucursalId", "Tamano", "UsuarioId"],
        [typeof(LugarExhibidor)] = ["Id", "ExhibidorId", "ModificadoUtc", "Nombre", "Orden", "Version"],
        [typeof(MapeoImportacion)] = ["Id", "Entidad", "IdNuevo", "IdOrigen", "Origen"],
        [typeof(Marca)] = ["Id", "Activa", "ModificadoUtc", "Nombre", "NombreNormalizado", "Version"],
        [typeof(MayoreoPorRevisar)] = ["Id", "Cantidades", "CostoCentavos", "Escala", "MenudeoCentavos", "Motivo", "PrecioMayoreoCentavos",
            "Resolucion", "ResueltoUtc", "Sugerida", "VarianteId", "VentasConMayoreo"],
        [typeof(MovimientoCaja)] = ["Id", "CancelacionId", "CanceladoPorId", "CanceladoUtc", "EnContingencia", "FechaUtc",
            "FueraDeCorteUtc", "MontoCentavos", "Motivo", "MotivoCancelacion", "Tipo", "TurnoId", "UsuarioId"],
        [typeof(MovimientoCredito)] = ["Id", "AbonoId", "CajaId", "ClienteId", "DevolucionId", "EnContingencia", "FechaUtc",
            "MontoCentavos", "Motivo", "SaldoCentavos", "SucursalId", "Tipo", "TurnoId", "UsuarioId", "Vence", "VentaId"],
        [typeof(MovimientoInventario)] = ["Id", "Cantidad", "CostoCentavos", "DocumentoId", "DocumentoTipo", "FechaUtc", "Motivo",
            "SucursalId", "Tipo", "VarianteId"],
        [typeof(OrdenCompra)] = ["Id", "CompraId", "CreadaUtc", "Estado", "Folio", "Notas", "ProveedorId", "SucursalId", "UsuarioId"],
        [typeof(OrdenRenglon)] = ["Id", "Cantidad", "CantidadBase", "OrdenId", "PresentacionId", "VarianteId"],
        [typeof(PermisoUsuario)] = ["Id", "Accion", "ModificadoUtc", "Nivel", "PideMotivo", "UmbralCentavos", "UsuarioId", "Version"],
        [typeof(Precio)] = ["Id", "CantidadMinima", "ModificadoUtc", "PrecioCentavos", "PresentacionId", "SucursalId", "VarianteId",
            "Version"],
        [typeof(PrecioHistorial)] = ["Id", "CantidadMinima", "FechaUtc", "PrecioAnteriorCentavos", "PrecioId", "PrecioNuevoCentavos",
            "PresentacionId", "SucursalId", "VarianteId", "VersionCatalogo"],
        [typeof(Presentacion)] = ["Id", "Activa", "EsBase", "Factor", "ModificadoUtc", "Nombre", "VarianteId", "Version"],
        [typeof(Producto)] = ["Id", "Activo", "ClaveSat", "ClaveUnidadSat", "DepartamentoId", "Impuesto", "MarcaId", "ModificadoUtc",
            "Nombre", "PorCompletar", "Tipo", "Version"],
        [typeof(ProductoExhibido)] = ["Id", "LugarId", "ModificadoUtc", "Posicion", "VarianteId", "Version"],
        [typeof(Promocion)] = ["Id", "Activa", "BajoCostoAutorizado", "Centesimas", "CreadaPorId", "CreadaUtc", "Desde", "Dias", "Hasta",
            "Lleva", "ModificadoUtc", "Nombre", "Paga", "SucursalId", "TerminadaPorId", "TerminadaUtc", "Tipo", "Version"],
        [typeof(Proveedor)] = ["Id", "Activo", "ModificadoUtc", "Nombre", "Notas", "Rfc", "Telefono", "Version"],
        [typeof(ProveedorVariante)] = ["Id", "CodigoProveedor", "ModificadoUtc", "ProveedorId", "UltimaCompraUtc", "UltimoCostoCentavos",
            "VarianteId", "Version"],
        [typeof(RevisionCredito)] = ["Id", "ClienteId", "CreadaUtc", "Detalle", "MontoCentavos", "Motivo", "MovimientoId", "Nota",
            "RevisadaUtc", "RevisoId", "SucursalId"],
        [typeof(ServicioDeImpresion)] = ["Id", "Clave", "CobradoCentavos", "MarcadoUtc", "Nombre", "Nota", "PrecioImpresionCentavos",
            "SucursalId", "Sugerido", "UsuarioId"],
        [typeof(Sinonimo)] = ["Id", "Activo", "Equivale", "ModificadoUtc", "Palabra", "Version"],
        [typeof(Sucursal)] = ["Id", "Activa", "Clave", "ModificadoUtc", "Nombre", "Version"],
        [typeof(TarjetaDePrecio)] = ["Id", "Codigo", "ImpresaPorId", "ImpresaUtc", "PrecioCentavos", "SucursalId", "VarianteId"],
        [typeof(TemporadaDelAnio)] = ["Id", "Contada", "ExhibidorId", "Fin", "Inicio", "PreciosConfirmadosPorId", "PreciosConfirmadosUtc",
            "SucursalId", "TerminadaPorId", "TerminadaUtc"],
        [typeof(ContadoDeTemporada)] = ["Id", "Contado", "ContadoUtc", "Esperado", "TemporadaId", "UsuarioId", "VarianteId"],
        [typeof(RenglonTemporadaDelAnio)] = ["Id", "Inicial", "Posicion", "Quedo", "TemporadaId", "VarianteId", "Vendido"],
        [typeof(TrabajoControlPrintCobrado)] = ["Id", "CobradoEnControlPrintPor", "CobradoEnControlPrintUtc", "CobradoUtc",
            "CostoCentavos", "DetectadoUtc", "EsCopia", "LiberadoUtc", "DiaDelNumero", "NumeroDelDia", "Pc", "PrecioCentavos", "RevisadoUtc", "SinRevisar",
            "SucursalId", "TrabajoId", "VentaId"],
        [typeof(TrabajoImpresion)] = ["Id", "AtendioId", "CajaId", "Calidad", "Caras", "CarasColor", "CarasContadas", "CobraLoCotizado",
            "Cobro", "CobroUtc", "Cola", "Color", "Copias", "CostoCentavos", "CostoOtrosCentavos", "CostoPapelCentavos",
            "CostoTintaCentavos", "CotizacionId", "DetalleJson", "Duplex", "EnviadoUtc", "Estado", "Hojas", "ImpresoUtc", "ImpresoraId",
            "MarcoId", "MargenPorcentaje", "Medido", "MotivoNoVendida", "Nota", "NotaDelPrecio", "NotaNoVendida", "DiaDelNumero", "NumeroDelDia",
            "Paginas", "PapelCostoHojaCentavos", "PapelPrecioHojaCentavos", "PapelProducto", "PapelVarianteId", "Pc",
            "PrecioAntesDelCambioCentavos", "PrecioCambiadoPorId", "PrecioCambiadoUtc", "PrecioCentavos",
            "PrecioCompletoCentavos", "PrecioCotizadoCentavos", "PrecioImpresoCentavos", "PrecioSinServicioCentavos", "ServicioId",
            "SpoolId", "SucursalId", "Tamano", "TintaC", "TintaK", "TintaM", "TintaY", "Tipo", "TipoPapel", "UsuarioWindows", "VentaId"],
        [typeof(Traspaso)] = ["Id", "Archivo", "CerradoUtc", "CerroId", "CreadoUtc", "Estado", "Huella", "MarcadoUtc", "MarcoId",
            "MovioExistencias", "Nota", "OtraSucursal", "Sentido", "SucursalId", "UsuarioId"],
        [typeof(TraspasoRenglon)] = ["Id", "Agregado", "Codigo", "Enviada", "Nombre", "Nota", "Orden", "Recibida", "TraspasoId", "Unidad",
            "VarianteDelArchivoId", "VarianteId"],
        [typeof(Turno)] = ["Id", "AbiertoEnContingencia", "AbiertoUtc", "CajaId", "CajeroId", "CerradoUtc", "FondoCentavos", "SucursalId"],
        [typeof(TurnoEnEleventa)] = ["TurnoId", "AdoptadoUtc", "ContadoCentavos", "CortadoUtc", "DiferenciaCentavos", "InicioUtc",
            "TomadoUtc", "TurnoEleventa"],
        [typeof(TurnoPropioDeEleventa)] = ["Id", "CajaEleventa", "CerradoUtc", "FondoCentavos", "InicioUtc", "TurnoEleventa"],
        [typeof(Usuario)] = ["Id", "Activo", "EleventaId", "ModificadoUtc", "Nombre", "NombreUsuario", "PrimeraCuenta", "Rol",
            "SucursalId", "Version"],
        // NombreEnEleventa (terminar el puente, «Para quien programe»): sube, como el mapeo de eleventa; a la 6.2 le sirve para emparejar los
        // catálogos de las tiendas. El código y la hora del alta suben igual: son del puente, como Usuario.EleventaId.
        [typeof(Variante)] = ["Id", "Activa", "CodigoDelAlta", "Descripcion", "HoraDelAltaUtc", "InventarioMaximo", "InventarioMinimo", "JuntadaEnId",
            "ManejaCaducidad", "ModificadoUtc", "NombreEnEleventa", "ProductoId", "UnidadBase", "Version"],
        [typeof(Venta)] = ["Id", "AutorizacionBajoCostoId", "AutorizacionCreditoId", "AutorizacionDescuentoId", "CajaId", "CajeroId",
            "CanceladaPorId", "CanceladaUtc", "ClienteId", "CreadaUtc", "EnContingencia", "Estado", "Folio", "FueraDeCorteUtc",
            "IvaCentavos", "MotivoCancelacion", "Nota", "PagadaUtc", "RedondeoCentavos", "Serie", "SucursalId", "TicketImpresiones",
            "TicketSinImprimir", "TotalCentavos", "TurnoId"],
        [typeof(VentaHistorica)] = ["Id", "Cancelada", "FechaUtc", "FolioOrigen", "SucursalId", "TotalCentavos"],
        [typeof(VentaHistoricaLinea)] = ["Id", "Cantidad", "CostoCentavos", "EsArticuloComun", "ImporteCentavos", "PrecioCentavos",
            "VarianteId", "VentaHistoricaId"],
        [typeof(VentaLinea)] = ["Id", "AhorroMayoreoCentavos", "AhorroPromocionCentavos", "AutorizacionPrecioId", "Cantidad",
            "CantidadBase", "CantidadDevuelta", "CostoCentavos", "CostoDeLasHojasCentavos", "Descripcion", "DescuentoCentavos", "DescuentoCentesimas", "EsCopias",
            "EsImpresiones", "ImporteCentavos", "Impuesto", "IvaCentavos", "LlevaInventario", "MayoreoDesde", "MotivoDescuento",
            "PrecioCentavos", "PrecioOriginalCentavos", "PresentacionId", "Promocion", "PromocionId", "ServicioDeImpresiones", "Unidad", "VarianteId",
            "VentaId"],
    };

    /// <summary>Las entidades que suben.</summary>
    public static IReadOnlyCollection<Type> Viajan => ViajanTipos;

    /// <summary>Las entidades que no suben.</summary>
    public static IReadOnlyCollection<Type> NoViajan => NoViajanTipos;

    /// <summary>De cada entidad que viaja, lo que no sube nunca (para las pruebas: cada nombre tiene que existir en el modelo).</summary>
    public static IReadOnlyDictionary<Type, HashSet<string>> NoSuben => NoSubenColumnas;

    /// <summary>De cada entidad que viaja, lo que sube (para las pruebas: cada propiedad está aquí o en <see cref="NoSuben"/>).</summary>
    public static IReadOnlyDictionary<Type, HashSet<string>> SubenLasColumnas => SubenColumnas;

    /// <summary>Si las filas de esta entidad suben.</summary>
    public static bool Viaja(Type entidad) => ViajanTipos.Contains(entidad);

    /// <summary>Si esta propiedad de una entidad que viaja sube con su fila: solo si está en la lista de las que suben.</summary>
    public static bool Sube(Type entidad, string propiedad) =>
        Viaja(entidad) && SubenColumnas.TryGetValue(entidad, out var si) && si.Contains(propiedad)
        && !(NoSubenColumnas.TryGetValue(entidad, out var no) && no.Contains(propiedad));
}
