namespace PapeleriaPos.Eleventa;

// Las filas tal como vienen de eleventa (esquema 216). Los montos son pesos con IVA incluido y las fechas, hora local.

public sealed record FilaDepartamento(int Id, string Nombre, bool Activo);

/// <param name="TipoVenta">'U' por unidad; 'D' a granel (admite fracciones).</param>
/// <param name="MedidaId">1 pieza, 3 metro, 4 kilo, 5 litro (tabla MEDIDAS).</param>
/// <param name="Precio">Precio final con impuestos (PFINAL).</param>
/// <param name="InventarioMinimo">
/// <c>DINVMINIMO</c>: el inventario mínimo de «Productos bajos en inventario», en la unidad del producto (piezas, metros,
/// kilos). 0 o vacío: no tiene. En la tienda va igual al máximo (base del 2026-10-24).
/// </param>
/// <param name="InventarioMaximo"><c>DINVMAXIMO</c>: el máximo, igual; 0 o vacío: no tiene.</param>
public sealed record FilaProducto(
    int Id, string Codigo, string Descripcion, char TipoVenta, int? MedidaId, double Costo, double Precio, double Mayoreo,
    int? DepartamentoId, bool Eliminado, double InventarioMinimo = 0, double InventarioMaximo = 0);

public sealed record FilaExistencia(int ProductoId, double Cantidad);

/// <summary>Un ajuste de inventario de eleventa (<c>INVENTARIO_AJUSTES</c>), con su hora (la de la tienda).</summary>
public sealed record FilaAjusteDeEleventa(int Id, int ProductoId, DateTime Cuando);

/// <summary>
/// Un usuario de eleventa (<c>USUARIOS</c>; el piloto alfa, 2026-10-25): solo su número, su usuario, su nombre y si sigue
/// activo. Su clave (<c>CLAVE</c>) y sus permisos (<c>PERMISOS</c>) nunca se leen: en el POS cada quien tiene su PIN y sus
/// permisos.
/// </summary>
/// <param name="Usuario"><c>USUARIO</c>: con el que entra a eleventa (también lo anota en sus devoluciones).</param>
/// <param name="Nombre"><c>NOMBRE_COMPLETO</c>; vacío si no tiene.</param>
/// <param name="Activo">
/// <c>ACTIVO</c> no dice que no ('0'): en la tienda hay '1', '0' y vacío, y uno con vacío vendió en 2025 (base del 2026-10-24).
/// </param>
/// <param name="Eliminado"><c>ELIMINADO_EN</c> tiene fecha: se borró en eleventa.</param>
public sealed record FilaUsuario(int Id, string Usuario, string Nombre, bool Activo, bool Eliminado)
{
    /// <summary>Entra a eleventa: activo y sin borrar. Solo estos llegan al POS.</summary>
    public bool Vigente => Activo && !Eliminado;
}

public sealed record FilaPromocion(string Codigo, double Desde, double PrecioConImpuestos);

/// <param name="Total">Lo que queda en el ticket: eleventa le baja lo devuelto (la cancelación no).</param>
/// <param name="CreadoEn">
/// Cuándo se abrió el ticket (hora de la tienda). En los que escribió el puente es su marca: cuándo se empezó la venta en la
/// caja nueva, en diezmilésimas de segundo (la importación final la usa para no traerlos dos veces).
/// </param>
/// <param name="CajaId"><c>CAJA_ID</c>: en qué caja de eleventa se cobró. Solo lo lee el historial por tramos (<see cref="DatosDelHistorial"/>).</param>
public sealed record FilaTicket(int Id, int? Folio, DateTime? VendidoEn, double Total, bool Cancelado, DateTime? CreadoEn = null, int? CajaId = null);

/// <param name="TotalArticulo">Vacío en las líneas viejas: entonces el importe es precio × cantidad.</param>
/// <param name="PrecioFinal">
/// <c>PRECIO_FINAL</c>, el precio por pieza con impuestos. Vacío en las líneas viejas (en la tienda, todas las de antes del
/// 2024-10-05, con <c>TOTAL_ARTICULO</c> también vacío): ahí el precio está en <paramref name="PrecioUsado"/>.
/// </param>
/// <param name="Ganancia">Utilidad por pieza (precio menos costo): la de la línea es la cantidad por esta.</param>
/// <param name="PrecioUsado"><c>PRECIO_USADO</c>: el precio de la línea en las viejas, que no tienen <c>PRECIO_FINAL</c>.</param>
public sealed record FilaLinea(
    int TicketId, string Codigo, string Nombre, double Cantidad, double? TotalArticulo, double? PrecioFinal, double Ganancia,
    int? DepartamentoId, bool UsaMayoreo, double? PrecioUsado = null)
{
    /// <summary>
    /// El precio por pieza de la línea: <c>PRECIO_FINAL</c> o, en una línea vieja que no lo tiene, <c>PRECIO_USADO</c> (2026-10-24:
    /// antes esas entraban en $0 y con el costo en negativo).
    /// </summary>
    public double Precio => PrecioFinal ?? PrecioUsado ?? 0;

    /// <summary>Lo que se cobró por la línea: <c>TOTAL_ARTICULO</c> o, en las viejas, el precio por la cantidad.</summary>
    public double Importe => TotalArticulo ?? Precio * Cantidad;
}

public sealed class DatosEleventa
{
    public List<FilaDepartamento> Departamentos { get; init; } = [];
    public List<FilaProducto> Productos { get; init; } = [];
    public List<FilaExistencia> Existencias { get; init; } = [];
    public List<FilaPromocion> Promociones { get; init; } = [];

    /// <summary>
    /// Los usuarios de eleventa (<see cref="FilaUsuario"/>), en la misma foto que el catálogo. Vacía (null) si no se leyeron:
    /// entonces la lectura no toca a los usuarios del POS (nunca los da de baja por no verlos).
    /// </summary>
    public List<FilaUsuario>? Usuarios { get; init; }

    public List<FilaTicket> Tickets { get; init; } = [];

    /// <summary>
    /// El folio más alto de eleventa (<c>MAX(FOLIO)</c> de sus tickets), en la misma foto; vacío si no se leyó. Con él, los folios de la
    /// caja siguen a eleventa (2026-11-27).
    /// </summary>
    public int? UltimoFolio { get; init; }
    public List<FilaLinea> Lineas { get; init; } = [];

    /// <summary>
    /// Las devoluciones y cancelaciones (<c>DEVOLUCIONES</c>, sin sus artículos: eleventa ya se los bajó a sus tickets). Solo
    /// las lee la importación, para saber si las de los tickets de la caja 2 ya están en la base (la importación final).
    /// </summary>
    public List<DevolucionLeida> Devoluciones { get; init; } = [];

    /// <summary>Lo del piloto que la lectura trae en la misma foto (vacío si no se pidió).</summary>
    public DatosDelPiloto? Piloto { get; init; }

    /// <summary>Lo cobrado en eleventa que la lectura trae para el historial, en la misma foto (vacío si no se pidió).</summary>
    public DatosDelHistorial? Historial { get; init; }

    /// <summary>La versión de la base de eleventa (<see cref="VersionDeEleventa"/>), en la misma foto; vacía si no se pudo leer.</summary>
    public int? VersionDeLaBase { get; init; }

    /// <summary>
    /// La hora de la PC de eleventa (el servidor de Firebird), al leer: el puente escribe con la de esta PC, así que se comparan (auditoría 2,
    /// A11-57). Vacía si no se leyó.
    /// </summary>
    public DateTime? HoraDelServidor { get; init; }
}

// ── Solo del piloto (el puente): lo que la lectura de cada pocos minutos trae además del catálogo ──

/// <summary>
/// Lo que la lectura le pregunta a eleventa para el piloto, en la misma foto que el catálogo y las existencias
/// (docs/migracion-eleventa.md, «Lo que falta para el piloto»).
/// </summary>
/// <param name="Cajas">Las cajas de eleventa de las cajas del POS (<c>CAJAS.ID</c>): sus turnos abiertos.</param>
/// <param name="Turnos">Los turnos que adoptó la caja nueva y siguen sin su corte: si eleventa ya los cerró.</param>
/// <param name="Tickets">Los tickets que mandó la caja 2 en los últimos días: lo que se les devolvió o canceló en eleventa (la vuelta).</param>
/// <param name="Huella">Lo que escribió el puente: si eleventa ya no lo tiene, se restauró un respaldo (<see cref="RestauracionDeEleventa"/>).</param>
public sealed record ConsultaDelPiloto(IReadOnlyCollection<int> Cajas, IReadOnlyCollection<int> Turnos, IReadOnlyCollection<int>? Tickets = null, HuellaDelPuente? Huella = null)
{
    /// <summary>
    /// Desde cuándo (hora de la tienda) se traen también las devoluciones hechas en eleventa a cualquier ticket de <see cref="Cajas"/>, por su
    /// fecha: así llega la de un ticket del POS de más días que <see cref="Tickets"/> (auditoría 2, A11-04). Vacío, solo las de esos tickets.
    /// </summary>
    public DateTime? DevolucionesDesde { get; init; }

    /// <summary>
    /// Desde cuándo (hora de la tienda) se traen los ajustes de inventario hechos en eleventa (<see cref="DatosDelPiloto.Ajustes"/>): los de
    /// unos días, o desde lo más viejo que sigue sin llegar allá (auditoría 2, A11-55). Vacío, no se traen.
    /// </summary>
    public DateTime? AjustesDesde { get; init; }

    /// <summary>Con una sola caja de eleventa, como el piloto en la caja 2.</summary>
    public ConsultaDelPiloto(int cajaId, IReadOnlyCollection<int> turnos, IReadOnlyCollection<int>? tickets = null, HuellaDelPuente? huella = null)
        : this([cajaId], turnos, tickets, huella)
    {
    }
}

/// <summary>
/// De qué caja de eleventa (<c>CAJAS.ID</c>) es cada caja del POS, en el modo multicaja con el puente (2026-11-09): un solo servicio y
/// cada caja del POS con su caja y su turno de eleventa. Solo para convivir con eleventa: se quita al dejarlo.
/// </summary>
/// <param name="PorOmision">La de las cajas del POS que no tienen la suya; vacía si esas no escriben.</param>
/// <param name="Propias">Por el id de la caja del POS.</param>
/// <param name="SinLaSuya">Las cajas del POS a las que les falta algo de la suya: no toman la de las demás.</param>
public sealed record CajasDelPiloto(int? PorOmision, IReadOnlyDictionary<Guid, int> Propias, IReadOnlySet<Guid>? SinLaSuya = null)
{
    /// <summary>Todas las cajas del POS como una sola de eleventa (el piloto en la caja 2).</summary>
    public CajasDelPiloto(int cajaEleventa) : this(cajaEleventa, new Dictionary<Guid, int>())
    {
    }

    /// <summary>La caja de eleventa de esa caja del POS; vacía si no tiene.</summary>
    public int? De(Guid cajaDelPos) =>
        Propias.TryGetValue(cajaDelPos, out var propia) ? propia : SinLaSuya?.Contains(cajaDelPos) == true ? null : PorOmision;

    /// <summary>Las cajas de eleventa de las que hay que saber sus turnos.</summary>
    public IReadOnlyCollection<int> Todas => Propias.Values.Concat(PorOmision is { } una ? [una] : []).Distinct().Order().ToList();
}

/// <param name="Inicio">Hora de la tienda, como todo en eleventa.</param>
public sealed record FilaTurno(int Id, int CajaId, DateTime Inicio, DateTime? Termino, decimal? EfectivoAlCierre);

/// <summary>Lo que faltó (salida) o sobró (entrada) al cerrar un turno en eleventa: el movimiento del corte que lo anota.</summary>
public sealed record FilaCierreDeTurno(int TurnoId, bool Falto, decimal Monto);

public sealed class DatosDelPiloto
{
    /// <summary>Los turnos abiertos de la caja y los adoptados (abiertos o ya cerrados).</summary>
    public List<FilaTurno> Turnos { get; init; } = [];

    public List<FilaCierreDeTurno> Cierres { get; init; } = [];

    /// <summary>Las cajas de la consulta que no están en <c>CAJAS</c> de eleventa: el número de la configuración está mal.</summary>
    public List<int> CajasQueNoExisten { get; init; } = [];

    /// <summary>
    /// Los ajustes de inventario de eleventa (Inventario › Ajustes, un conteo) desde <see cref="ConsultaDelPiloto.AjustesDesde"/>, con los que
    /// escribió el puente: la lectura deja fuera los suyos (auditoría 2, A11-55).
    /// </summary>
    public List<FilaAjusteDeEleventa> Ajustes { get; init; } = [];

    /// <summary>
    /// Las cajas de la consulta que están eliminadas en eleventa («Administrar cajas», <c>CAJAS.ELIMINADA_EN</c>): lo que el puente escribe ahí
    /// puede no salir en sus reportes (auditoría 2, A11-58).
    /// </summary>
    public List<int> CajasEliminadas { get; init; } = [];

    /// <summary>Las devoluciones y cancelaciones de los tickets que mandó la caja 2 (las suyas también: la vuelta las reconoce).</summary>
    public List<DevolucionLeida> Devoluciones { get; init; } = [];

    /// <summary>
    /// Eleventa ya no tiene lo que escribió el puente (se restauró un respaldo): entonces no se aplica nada de esta lectura
    /// y el puente se detiene. Vacío si todo sigue ahí (o no se pidió revisarlo).
    /// </summary>
    public Restauracion? Restauracion { get; init; }
}

// ── El historial poco a poco: lo cobrado en eleventa, por tramos (auditoría 2, D12) ──

/// <summary>
/// Los tickets cobrados en un tramo, por su hora de cobro (<c>VENDIDO_EN</c>, hora de la tienda): desde <paramref name="Desde"/> (incluido)
/// hasta <paramref name="Hasta"/> (sin incluirlo); sin hasta, todo lo de después.
/// </summary>
public sealed record TramoDeTickets(DateTime Desde, DateTime? Hasta = null);

/// <summary>
/// Lo que la lectura pide para el historial, en la misma foto que el catálogo: los tickets cobrados en esos tramos (por el índice de
/// <c>VENDIDO_EN</c>), los que tuvieron una devolución o cancelación desde <paramref name="DevolucionesDesde"/> (eleventa les bajó su
/// total) y sus renglones; y, si se pide, cuándo se cobró el primer ticket de eleventa.
/// </summary>
public sealed record ConsultaDelHistorial(IReadOnlyList<TramoDeTickets> Tramos, DateTime? DevolucionesDesde = null, bool PrimerTicket = false);

/// <summary>Lo que trajo la consulta del historial (<see cref="ConsultaDelHistorial"/>).</summary>
public sealed class DatosDelHistorial
{
    /// <summary>Los tickets de los tramos y los que tuvieron una devolución, cada uno una vez, con su caja.</summary>
    public List<FilaTicket> Tickets { get; init; } = [];

    /// <summary>Los renglones de esos tickets.</summary>
    public List<FilaLinea> Lineas { get; init; } = [];

    /// <summary>Cuándo se cobró el primer ticket de eleventa (hora de la tienda); vacío si no se pidió o si no hay ninguno.</summary>
    public DateTime? PrimerTicket { get; init; }
}

/// <summary>
/// Las listas <c>IN</c> de Firebird 2.0 admiten menos de 1500 elementos: se mandan de a 1000. Son números, así que van en
/// el texto de la consulta.
/// </summary>
internal static class ListasIn
{
    public const int Tamano = 1000;

    public static IEnumerable<string> Grupos(IEnumerable<int> numeros) =>
        numeros.Distinct().Chunk(Tamano).Select(g => string.Join(", ", g.Select(n => n.ToString(System.Globalization.CultureInfo.InvariantCulture))));
}
