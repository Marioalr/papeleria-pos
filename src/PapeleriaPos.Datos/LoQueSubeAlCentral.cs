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
    };

    /// <summary>Las entidades que suben.</summary>
    public static IReadOnlyCollection<Type> Viajan => ViajanTipos;

    /// <summary>Las entidades que no suben.</summary>
    public static IReadOnlyCollection<Type> NoViajan => NoViajanTipos;

    /// <summary>De cada entidad que viaja, lo que no sube nunca (para las pruebas: cada nombre tiene que existir en el modelo).</summary>
    public static IReadOnlyDictionary<Type, HashSet<string>> NoSuben => NoSubenColumnas;

    /// <summary>Si las filas de esta entidad suben.</summary>
    public static bool Viaja(Type entidad) => ViajanTipos.Contains(entidad);

    /// <summary>Si esta propiedad de una entidad que viaja sube con su fila.</summary>
    public static bool Sube(Type entidad, string propiedad) =>
        Viaja(entidad) && !(NoSubenColumnas.TryGetValue(entidad, out var no) && no.Contains(propiedad));
}
