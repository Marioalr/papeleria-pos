namespace PapeleriaPos.Nucleo.Control;

public enum ResultadoBitacora
{
    /// <summary>Permitido por la regla y hecho.</summary>
    Hecho,
    /// <summary>Requería autorización, se autorizó y se hizo.</summary>
    Autorizado,
    /// <summary>Alguien intentó autorizar sin poder hacerlo (PIN incorrecto o sin permiso).</summary>
    Negado,
    /// <summary>
    /// Subió sin conexión algo que con los permisos del servicio no habría pasado (auditoría 2, A9-01 y A9-02). Ya pasó (se cobró, salió
    /// el efectivo) y se guardó, pero queda para que alguien lo revise (decisión del dueño D3, 2026-12-03): se ve en el corte del día.
    /// </summary>
    PorRevisar,
}

/// <summary>Registro de lo sensible: quién, qué, cuánto, cuándo y quién lo autorizó. Solo se agregan registros.</summary>
public class Bitacora
{
    public Guid Id { get; init; } = Ids.Nuevo();
    public Guid SucursalId { get; init; }
    public Guid? CajaId { get; init; }
    public Guid? UsuarioId { get; init; }
    public AccionControlada Accion { get; init; }
    public required string Detalle { get; init; }
    public long? MontoCentavos { get; init; }
    public Guid? VentaId { get; init; }
    public Guid? AutorizoId { get; init; }
    public ResultadoBitacora Resultado { get; init; }
    public DateTime FechaUtc { get; init; }

    /// <summary>Pasó en una caja sin conexión (con la copia local de reglas y PIN).</summary>
    public bool EnContingencia { get; init; }
}

/// <summary>
/// Lo completo de un renglón de la bitácora que cambió muchas cosas a la vez (una importación de Excel, 2026-10-23): el renglón
/// solo dice cuántas; aquí va cada una con lo de antes y lo que quedó. Como la bitácora, solo se agrega.
/// </summary>
public class DetalleBitacora
{
    /// <summary>Lo que hay en <see cref="Contenido"/> de una importación de Excel (un <c>DetalleDeImportacionDto</c>).</summary>
    public const string ImportacionDeExcel = "ImportacionDeExcel";

    /// <summary>
    /// La marca de 15 minutos por la bandeja con la caja principal a la vista (auditoría 2, 2G): <see cref="Contenido"/> dice de qué turno es
    /// (<c>{"turnoId": …}</c>), y con eso el corte del día la avisa en ese turno.
    /// </summary>
    public const string MarcaDeLaBandeja = "MarcaDeLaBandeja";

    /// <summary>El renglón de la bitácora del que es (uno por renglón).</summary>
    public Guid BitacoraId { get; init; }

    /// <summary>Qué es, para leer <see cref="Contenido"/>: <see cref="ImportacionDeExcel"/>.</summary>
    public required string Tipo { get; init; }

    /// <summary>En JSON.</summary>
    public required string Contenido { get; init; }
}

/// <summary>
/// Permiso de un encargado (o del dueño) para una acción, una sola vez, por un monto máximo y por poco tiempo: no deja
/// la caja "abierta" para lo que sigue.
/// </summary>
public class Autorizacion
{
    public static readonly TimeSpan Vigencia = TimeSpan.FromMinutes(2);

    /// <summary>El cambio de precio, el descuento y lo que queda debajo del costo se autorizan al capturar y se gastan al cobrar: le da tiempo a terminar la venta.</summary>
    public static readonly TimeSpan VigenciaEnVenta = TimeSpan.FromMinutes(30);

    public static TimeSpan VigenciaDe(AccionControlada accion) =>
        accion is AccionControlada.CambiarPrecio or AccionControlada.Descuento or AccionControlada.VenderBajoCosto ? VigenciaEnVenta : Vigencia;

    /// <summary>Con este código, la de esa acción ya no sirve: el ticket suelta esa, no las otras, y lo siguiente la vuelve a pedir en lugar de repetir el error.</summary>
    public static string CodigoYaNoSirve(AccionControlada accion) => $"autorizacion-ya-no-sirve-{accion}";

    public Guid Id { get; init; } = Ids.Nuevo();
    public AccionControlada Accion { get; init; }
    public Guid SucursalId { get; init; }
    public Guid? CajaId { get; init; }
    public Guid SolicitanteId { get; init; }
    public Guid AutorizadorId { get; init; }
    public long? MontoCentavos { get; init; }
    public required string Detalle { get; init; }
    public DateTime CreadaUtc { get; init; }
    public DateTime VenceUtc { get; init; }
    public DateTime? UsadaUtc { get; private set; }

    /// <summary>La dio el dueño desde Telegram (no con su PIN en la caja).</summary>
    public bool PorTelegram { get; init; }

    /// <summary>La gasta en esta acción; falla si es de otra acción o sucursal, ya se usó, venció o el monto es mayor.</summary>
    /// <param name="solicitanteId">
    /// Quien la gasta: tiene que ser quien la pidió (auditoría 2, A9-10). Vacío solo en lo de antes que no lo sabe.
    /// </param>
    /// <param name="cajaId">La caja donde se gasta: si la autorización dice su caja y esta también, tienen que ser la misma (A9-10).</param>
    public void Usar(AccionControlada accion, Guid sucursalId, long? montoCentavos, DateTime ahoraUtc, Guid? solicitanteId = null, Guid? cajaId = null)
    {
        Revisar(accion, sucursalId, montoCentavos, ahoraUtc, solicitanteId, cajaId);
        UsadaUtc = ahoraUtc;
    }

    /// <summary>
    /// Lo que revisa <see cref="Usar"/>, sin gastarla: para revisar otra cosa antes de gastarla (que quien la dio pueda por el monto de
    /// verdad, A9-04) sin dejarla gastada si eso falla.
    /// </summary>
    public void Revisar(AccionControlada accion, Guid sucursalId, long? montoCentavos, DateTime ahoraUtc, Guid? solicitanteId = null, Guid? cajaId = null)
    {
        if (accion != Accion || sucursalId != SucursalId)
            throw new InvalidOperationException("La autorización es para otra cosa.");
        if (UsadaUtc is not null)
            throw new InvalidOperationException("La autorización ya se usó.");
        // Ligada a quien la pidió y a su caja (auditoría 2, A9-10): otra sesión de la sucursal ya no la gasta en sus minutos. Con el código
        // de «ya no sirve», el ticket la suelta y la vuelve a pedir (si cambió quien cobra, con Ctrl+U).
        if (solicitanteId is { } quien && quien != SolicitanteId)
            throw new AutorizacionYaNoSirve(Accion, "La autorización la pidió otra persona: pídela de nuevo.");
        if (cajaId is { } caja && CajaId is { } suya && caja != suya)
            throw new AutorizacionYaNoSirve(Accion, "La autorización es de otra caja: pídela de nuevo.");
        if (ahoraUtc > VenceUtc)
            throw new AutorizacionYaNoSirve(Accion, "La autorización venció: pídela de nuevo.");
        if (montoCentavos > MontoCentavos)
            throw new AutorizacionYaNoSirve(Accion, "El monto es mayor al que se autorizó.");
    }
}

/// <summary>La autorización venció o ya no alcanza: la caja reconoce de cuál es por el código, sin leer el mensaje.</summary>
public sealed class AutorizacionYaNoSirve(AccionControlada accion, string mensaje) : InvalidOperationException(mensaje)
{
    public string Codigo { get; } = Autorizacion.CodigoYaNoSirve(accion);
}

/// <summary>La acción necesita una autorización (o no se puede hacer). Se le muestra al cajero tal cual.</summary>
public sealed class PermisoRequerido(AccionControlada accion, NivelPermiso nivel, string mensaje) : InvalidOperationException(mensaje)
{
    public AccionControlada Accion { get; } = accion;
    public NivelPermiso Nivel { get; } = nivel;

    /// <summary>
    /// Lo que dice el cobro con un artículo común de quien no lo tiene en «Puede» (auditoría 2, A9-03): en línea, sin conexión y en el
    /// celular. No tiene ventana para autorizarlo.
    /// </summary>
    public const string SinArticuloComun = "Quien cobra no tiene permiso para el artículo común: quítalo del ticket o que cobre quien sí puede (Ctrl+U).";
}
