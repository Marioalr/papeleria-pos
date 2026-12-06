using System.Globalization;
using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Datos;
using PapeleriaPos.Datos.Importacion;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Historico;
using PapeleriaPos.Nucleo.Importacion;
using PapeleriaPos.Nucleo.Ventas;

namespace PapeleriaPos.Eleventa.Importacion;

/// <summary>
/// Una venta de aquí que la bandeja dejó «a mano» (alguien la anotó en eleventa): allá es un ticket sin la marca del puente, y falta
/// saber cuál. Se decide cuando ya pasó su tramo: los tickets que pueden ser ella se cobraron entre su cobro y la marca «a mano», con
/// la holgura de la hora (<see cref="DevolucionesConEleventa.HolguraDeHora"/>).
/// </summary>
/// <param name="AnotadaUtc">Cuándo se marcó «a mano» aquí (la hora del envío).</param>
/// <param name="CobradoCentavos">Lo que pagó el cliente: el total que se anota allá (con la holgura del redondeo).</param>
public sealed record VentaAManoPorDecidir(Guid VentaId, string Folio, DateTime PagadaUtc, DateTime AnotadaUtc, long CobradoCentavos)
{
    /// <summary>Su tramo, en hora de la tienda: desde su cobro hasta la marca «a mano», con la holgura de la hora.</summary>
    public TramoDeTickets Tramo => new(HoraMexico.ALocal(PagadaUtc - DevolucionesConEleventa.HolguraDeHora),
        HoraMexico.ALocal(AnotadaUtc + DevolucionesConEleventa.HolguraDeHora));
}

/// <summary>Lo que una vuelta de la lectura le pide a eleventa para el historial y lo que necesita para aplicarlo.</summary>
public sealed class VueltaDelHistorial
{
    public required Guid SucursalId { get; init; }

    /// <summary>La consulta, en la misma foto que el catálogo.</summary>
    public required ConsultaDelHistorial Consulta { get; init; }

    /// <summary>La marca como estaba; vacía en la primera vuelta.</summary>
    public HistorialDeEleventa? Marca { get; init; }

    /// <summary>
    /// Hacia adelante: desde la orilla de arriba menos un margen (<see cref="HistorialPorTramos.MargenHaciaAdelante"/>). Sin hasta, hasta
    /// la foto; con la lectura parada muchos días, un tramo a la vez.
    /// </summary>
    public required TramoDeTickets Adelante { get; init; }

    /// <summary>Hacia atrás, mientras no se llegue al primer ticket de eleventa: el tramo de días antes de la orilla de abajo.</summary>
    public TramoDeTickets? Atras { get; init; }

    /// <summary>Las ventas «a mano» que ya se pueden decidir.</summary>
    public List<VentaAManoPorDecidir> AMano { get; init; } = [];

    /// <summary>
    /// Si mueve la marca: la de cada lectura sí. La que corrige el tramo de una venta «a mano» que se acaba de revisar
    /// (<see cref="HistorialPorTramos.DecidirAManoAsync"/>) no: solo vuelve a leer ese tramo.
    /// </summary>
    public bool MueveLaMarca { get; init; } = true;
}

/// <summary>Una venta «a mano» por revisar o ya revisada: los tickets de eleventa que podían ser ella y cuál se eligió.</summary>
/// <param name="Revisada">Ya se decidió en la pantalla del puente («Es esta» o «Ninguna es»); se puede volver a decidir.</param>
/// <param name="Candidatos">Los tickets que podían ser ella cuando se leyó su tramo; puede no haber ninguno.</param>
/// <param name="Elegido">El que se eligió («Es esta», <c>VENTATICKETS.ID</c>): no está en el historial. Vacío si ninguno.</param>
public sealed record AManoEnRevision(VentaAManoPorDecidir Venta, bool Revisada, IReadOnlyList<TicketCandidato> Candidatos, int? Elegido);

/// <summary>Un ticket de eleventa que podía ser una venta «a mano»: su número (<c>VENTATICKETS.ID</c>) y su folio, como se leyeron.</summary>
public sealed record TicketCandidato(int Id, int? Folio);

/// <summary>Lo que hizo una vuelta del historial.</summary>
public sealed class ResultadoDelHistorial
{
    public int Nuevos { get; internal set; }

    /// <summary>Ya estaban, pero eleventa les bajó una devolución o los canceló: se volvieron a escribir.</summary>
    public int Actualizados { get; internal set; }

    /// <summary>Ya estaban con las líneas viejas leídas en $0 (antes del 2026-10-24): se volvieron a escribir con su precio.</summary>
    public int Corregidos { get; internal set; }

    public int Iguales { get; internal set; }

    /// <summary>Estaban en el historial y son ventas de aquí (las escribió el puente, o se anotaron a mano allá): se quitaron.</summary>
    public int Quitados { get; internal set; }

    /// <summary>Tickets del tramo que son ventas de aquí: no entran.</summary>
    public int DeAqui { get; internal set; }

    /// <summary>Ventas «a mano» que resultaron ser un solo ticket de eleventa: ese ticket no entra.</summary>
    public int AManoLigadas { get; internal set; }

    /// <summary>Ventas «a mano» con varios tickets que pueden ser ella, o ninguno: los tickets entran y se avisa.</summary>
    public int AManoSinDecidir { get; internal set; }

    /// <summary>La marca como quedó.</summary>
    public required HistorialDeEleventa Marca { get; init; }

    /// <summary>Texto del aviso → cuántas veces pasó (lo de la importación: productos que se crearon inactivos, totales sin desglose…).</summary>
    public SortedDictionary<string, int> Avisos { get; } = new(StringComparer.Ordinal);

    internal void Avisar(string aviso) => Avisos[aviso] = Avisos.GetValueOrDefault(aviso) + 1;

    /// <summary>Para el renglón de la lectura en el registro del servicio.</summary>
    public override string ToString()
    {
        var cambios = new List<string>();
        if (Nuevos > 0)
            cambios.Add($"{Nuevos:N0} {(Nuevos == 1 ? "nuevo" : "nuevos")}");
        if (Actualizados + Corregidos > 0)
            cambios.Add($"{Actualizados + Corregidos:N0} {(Actualizados + Corregidos == 1 ? "actualizado" : "actualizados")}");
        if (Quitados > 0)
            cambios.Add($"{Quitados:N0} {(Quitados == 1 ? "quitado" : "quitados")} por ser de aquí");
        if (AManoSinDecidir > 0)
            cambios.Add($"{AManoSinDecidir:N0} «a mano» sin decidir");
        var desde = Marca.LlegoAlInicio ? "todo" : $"desde el {HoraMexico.ALocal(Marca.CompletoDesdeUtc).ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)}";
        return $"historial de eleventa: {(cambios.Count == 0 ? "sin cambios" : string.Join(", ", cambios))}; completo {desde} hasta las "
            + HoraMexico.ALocal(Marca.HastaUtc).ToString("dd/MM HH:mm", CultureInfo.InvariantCulture);
    }
}

/// <summary>
/// Lo cobrado en eleventa, al historial del POS poco a poco, en cada vuelta de la lectura (auditoría 2, D12; cubre A11-02): mientras la
/// tienda cobra también en eleventa, los reportes, el sugerido y el central tienen lo de allá sin esperar la importación final. Lo mismo
/// que la importación final (<see cref="ImportacionFinal"/>), pero por tramos y sin leer toda la base:
/// <list type="bullet">
/// <item><b>Dos orillas, sin huecos.</b> Hacia adelante, cada vuelta lee desde la orilla de arriba menos un margen (lo cobrado con la hora de
/// la PC de eleventa un poco atrás) y lo que tuvo una devolución o cancelación desde ahí. Hacia atrás, mientras no se llegue al primer
/// ticket de eleventa, un tramo de días más (de fábrica 14). Lo reciente sale primero y la orilla de abajo baja sola.</item>
/// <item><b>Como la importación final, por tramo:</b> lo que ya estaba igual no se toca; lo que cambió se vuelve a escribir con el mismo
/// Id; lo nuevo entra una vez con su mapeo; lo vendido con un producto que la base no tiene se da de alta inactivo.</item>
/// <item><b>Nada dos veces.</b> Los tickets que escribió el puente no entran (<see cref="LoQueMandoElPuente"/>: por su número o por su
/// marca, aunque la bandeja todavía no guarde su número), leyendo de la bandeja solo lo de los tramos; lo que ya estaba y resulta ser
/// del puente se quita. Una venta «a mano» con un solo ticket que puede ser ella: ese ticket no entra; con varios o ninguno, entran y
/// se avisa (decidido, por revisar).</item>
/// <item><b>La marca</b> (<see cref="HistorialDeEleventa"/>): desde qué día y hasta qué hora está completo. Solo avanza con una lectura que se
/// aplicó entera.</item>
/// </list>
/// Todo en una transacción. No lee eleventa: recibe lo que trajo la lectura.
/// </summary>
public static class HistorialPorTramos
{
    private const string Origen = VentasDeEleventa.Origen;

    /// <summary>
    /// Hacia adelante, cuánto antes de la orilla de arriba se vuelve a leer: lo cobrado en una caja de eleventa con la hora un poco atrás
    /// de la del servidor, o que se guardó un momento después de la foto.
    /// </summary>
    public static readonly TimeSpan MargenHaciaAdelante = TimeSpan.FromHours(2);

    /// <summary>
    /// La entidad de los mapeos de una venta «a mano» con el ticket de eleventa que es ella (<c>IdOrigen</c>: el ticket; <c>IdNuevo</c>:
    /// la venta). Ese ticket no entra al historial.
    /// </summary>
    public const string EntidadAMano = "VentaAnotadaAMano";

    /// <summary>
    /// La de una venta «a mano» que no se pudo decidir: varios tickets, o ninguno, pueden ser ella (<c>IdOrigen</c> e <c>IdNuevo</c>: la
    /// venta). Lo de eleventa entra, y el «!» lo dice.
    /// </summary>
    public const string EntidadAManoSinDecidir = "VentaAnotadaAManoSinDecidir";

    /// <summary>
    /// Una venta «a mano» sin decidir que alguien ya revisó en eleventa (en la pantalla del puente, «Es esta» o «Ninguna es»): ya no se
    /// avisa. Mismo mapeo que <see cref="EntidadAManoSinDecidir"/>, con esta entidad y, en <c>IdOrigen</c>, «la venta (N):cuándo se revisó»
    /// (yyyyMMddHHmmss, UTC); si se eligió un ticket, además su <see cref="EntidadAMano"/>. Se puede volver a decidir.
    /// </summary>
    public const string EntidadAManoRevisada = "VentaAnotadaAManoRevisada";

    /// <summary>
    /// Cada ticket de eleventa que podía ser una venta «a mano» sin decidir, para revisarla: <c>IdOrigen</c> es «la venta (N):el ticket:su
    /// folio» (un ticket puede serlo de dos ventas; el folio, vacío si no tiene), <c>IdNuevo</c> la venta.
    /// </summary>
    public const string EntidadAManoCandidato = "VentaAnotadaAManoCandidato";

    /// <summary>Cuántos renglones se borran por vuelta, y cuántos números van en un <c>IN</c> de SQLite.</summary>
    private const int Grupo = 500;

    /// <summary>
    /// Qué pedir en esta vuelta, según la marca: vacío si el historial está apagado (<paramref name="diasPorVuelta"/> en 0), si la base no
    /// sabe de qué sucursal es o si no se armó con eleventa (no tiene sus productos: todo entraría como productos nuevos).
    /// </summary>
    public static async Task<VueltaDelHistorial?> VueltaAsync(PosDbContext db, int diasPorVuelta, DateTime ahoraUtc, CancellationToken ct = default)
    {
        if (diasPorVuelta <= 0 || await IdentidadDeLaInstalacion.SucursalAsync(db, ct) is not { } sucursal)
            return null;
        if (!await db.MapeosImportacion.AnyAsync(m => m.Origen == Origen && m.Entidad == nameof(Variante), ct))
            return null;
        var marca = await db.HistorialesDeEleventa.AsNoTracking().FirstOrDefaultAsync(h => h.SucursalId == sucursal, ct);
        var ahora = HoraMexico.ALocal(ahoraUtc);
        var dias = TimeSpan.FromDays(diasPorVuelta);

        // Hacia adelante. La primera vez, desde hoy; con la lectura parada más de un tramo, un tramo por vuelta (no todo de golpe).
        var desde = marca is null ? ahora.Date : HoraMexico.ALocal(marca.HastaUtc) - MargenHaciaAdelante;
        var adelante = ahora - desde > dias ? new TramoDeTickets(desde, desde + dias) : new TramoDeTickets(desde);
        // Hacia atrás, hasta llegar al primer ticket de eleventa.
        var orilla = marca is null ? ahora.Date : HoraMexico.ALocal(marca.CompletoDesdeUtc);
        var atras = marca is { LlegoAlInicio: true } ? null : new TramoDeTickets(orilla - dias, orilla);

        var aMano = await AManoPorDecidirAsync(db, ahoraUtc, ct);
        var tramos = new List<TramoDeTickets> { adelante };
        if (atras is not null)
            tramos.Add(atras);
        tramos.AddRange(aMano.Select(v => v.Tramo));
        return new VueltaDelHistorial
        {
            SucursalId = sucursal,
            Marca = marca,
            Adelante = adelante,
            Atras = atras,
            AMano = aMano,
            // Lo devuelto o cancelado desde la orilla de arriba: eleventa le bajó su total a un ticket que ya estaba.
            Consulta = new ConsultaDelHistorial(tramos, DevolucionesDesde: marca is null ? null : adelante.Desde, PrimerTicket: atras is not null),
        };
    }

    /// <summary>Las ventas «a mano» sin decidir cuyo tramo ya pasó (la marca, más la holgura de la hora).</summary>
    private static async Task<List<VentaAManoPorDecidir>> AManoPorDecidirAsync(PosDbContext db, DateTime ahoraUtc, CancellationToken ct)
    {
        var hasta = ahoraUtc - DevolucionesConEleventa.HolguraDeHora;
        var anotadas = await (from e in db.EnviosAEleventa.AsNoTracking()
                              join v in db.Ventas.AsNoTracking() on e.VentaId equals v.Id
                              where e.Tipo == TipoEnvioEleventa.Venta && e.Estado == EstadoEnvioEleventa.AMano && e.EnviadaUtc != null
                                  && e.EnviadaUtc <= hasta && v.PagadaUtc != null
                              select new { v.Id, v.Serie, v.Folio, v.PagadaUtc, e.EnviadaUtc, v.TotalCentavos, v.RedondeoCentavos })
            .ToListAsync(ct);
        if (anotadas.Count == 0)
            return [];
        // Las ya decididas, por su venta (son pocas: una por venta «a mano»).
        var decididas = (await db.MapeosImportacion.AsNoTracking()
                .Where(m => m.Origen == Origen && (m.Entidad == EntidadAMano || m.Entidad == EntidadAManoSinDecidir || m.Entidad == EntidadAManoRevisada))
                .Select(m => m.IdNuevo).ToListAsync(ct))
            .ToHashSet();
        return anotadas.Where(a => !decididas.Contains(a.Id))
            .Select(a => new VentaAManoPorDecidir(a.Id, Folios.Texto(a.Serie, a.Folio) ?? a.Serie, a.PagadaUtc!.Value, a.EnviadaUtc!.Value,
                a.TotalCentavos + a.RedondeoCentavos))
            .ToList();
    }

    /// <summary>
    /// Las ventas «a mano» que quedaron sin decidir (varios tickets de eleventa podían ser cada una, o ninguno): esos tickets entraron al
    /// historial y quizá una de ellas cuenta dos veces. Las dice el «!» (<see cref="AvisoAMano"/>). De la más vieja a la más nueva.
    /// </summary>
    public static async Task<List<VentaAManoPorDecidir>> AManoSinDecidirAsync(PosDbContext db, CancellationToken ct = default)
    {
        var ventas = await db.MapeosImportacion.AsNoTracking()
            .Where(m => m.Origen == Origen && m.Entidad == EntidadAManoSinDecidir).Select(m => m.IdNuevo).ToListAsync(ct);
        return [.. (await VentasAManoAsync(db, ventas, ct)).OrderBy(a => a.PagadaUtc)];
    }

    /// <summary>
    /// Las ventas «a mano» revisadas desde esa hora, de la última revisada a la primera, con lo que se decidió: se pueden volver a decidir.
    /// </summary>
    /// <param name="cuantas">Las últimas, hasta cuántas.</param>
    public static async Task<List<AManoEnRevision>> AManoRevisadasAsync(PosDbContext db, DateTime desdeUtc, int cuantas, CancellationToken ct = default)
    {
        var desde = desdeUtc.ToString(FormatoDeLaRevision, CultureInfo.InvariantCulture);
        var cuando = (await db.MapeosImportacion.AsNoTracking()
                .Where(m => m.Origen == Origen && m.Entidad == EntidadAManoRevisada).Select(m => new { m.IdOrigen, m.IdNuevo }).ToListAsync(ct))
            .Select(m => (m.IdNuevo, Revisada: m.IdOrigen.Split(':') is [_, var fecha] ? fecha : ""))
            .Where(m => string.CompareOrdinal(m.Revisada, desde) >= 0)
            .OrderByDescending(m => m.Revisada).Take(cuantas).ToList();
        var ventas = (await VentasAManoAsync(db, [.. cuando.Select(m => m.IdNuevo)], ct)).ToDictionary(v => v.VentaId);
        var revisadas = new List<AManoEnRevision>();
        foreach (var (venta, _) in cuando)
            if (ventas.TryGetValue(venta, out var suya))
                revisadas.Add(await RevisionAsync(db, suya, true, ct));
        return revisadas;
    }

    private const string FormatoDeLaRevision = "yyyyMMddHHmmss";

    /// <summary>Una venta «a mano» por revisar o ya revisada; vacía si no es ninguna de esas.</summary>
    public static async Task<AManoEnRevision?> AManoEnRevisionAsync(PosDbContext db, Guid ventaId, CancellationToken ct = default)
    {
        var estado = await db.MapeosImportacion.AsNoTracking()
            .Where(m => m.Origen == Origen && m.IdNuevo == ventaId && (m.Entidad == EntidadAManoSinDecidir || m.Entidad == EntidadAManoRevisada))
            .Select(m => m.Entidad).FirstOrDefaultAsync(ct);
        if (estado is null || (await VentasAManoAsync(db, [ventaId], ct)) is not [var venta])
            return null;
        return await RevisionAsync(db, venta, estado == EntidadAManoRevisada, ct);
    }

    private static async Task<AManoEnRevision> RevisionAsync(PosDbContext db, VentaAManoPorDecidir venta, bool revisada, CancellationToken ct)
    {
        var candidatos = (await db.MapeosImportacion.AsNoTracking()
                .Where(m => m.Origen == Origen && m.Entidad == EntidadAManoCandidato && m.IdNuevo == venta.VentaId).Select(m => m.IdOrigen).ToListAsync(ct))
            .Select(id => id.Split(':')).Where(p => p.Length == 3 && ImportacionFinal.Numero(p[1]) is not null)
            .Select(p => new TicketCandidato(ImportacionFinal.Numero(p[1])!.Value, ImportacionFinal.Numero(p[2]))).OrderBy(t => t.Id).ToList();
        var elegido = await db.MapeosImportacion.AsNoTracking()
            .Where(m => m.Origen == Origen && m.Entidad == EntidadAMano && m.IdNuevo == venta.VentaId).Select(m => m.IdOrigen).FirstOrDefaultAsync(ct);
        return new AManoEnRevision(venta, revisada, candidatos, elegido is null ? null : ImportacionFinal.Numero(elegido));
    }

    /// <summary>Las ventas «a mano» con su folio, su cobro, su marca y lo cobrado (de a 500).</summary>
    private static async Task<List<VentaAManoPorDecidir>> VentasAManoAsync(PosDbContext db, IReadOnlyCollection<Guid> ventas, CancellationToken ct)
    {
        var anotadas = new List<VentaAManoPorDecidir>();
        foreach (var grupo in ventas.Distinct().Chunk(Grupo))
            anotadas.AddRange((await (from e in db.EnviosAEleventa.AsNoTracking()
                                      join v in db.Ventas.AsNoTracking() on e.VentaId equals v.Id
                                      where e.Tipo == TipoEnvioEleventa.Venta && grupo.Contains(v.Id) && v.PagadaUtc != null
                                      select new { v.Id, v.Serie, v.Folio, v.PagadaUtc, e.EnviadaUtc, v.TotalCentavos, v.RedondeoCentavos })
                    .ToListAsync(ct))
                .Select(a => new VentaAManoPorDecidir(a.Id, Folios.Texto(a.Serie, a.Folio) ?? a.Serie, a.PagadaUtc!.Value, a.EnviadaUtc ?? a.PagadaUtc!.Value,
                    a.TotalCentavos + a.RedondeoCentavos)));
        return anotadas;
    }

    /// <summary>
    /// Decide, o vuelve a decidir, una venta «a mano» en la pantalla del puente: <paramref name="ticket"/> es el de eleventa que es ella («Es
    /// esta»: sale del historial, como cuando solo uno podía serlo), o vacío si ninguno lo es («Ninguna es»: el historial los tiene todos). La
    /// deja revisada: el «!» ya no la dice. Sin guardar y sin tocar el historial: si el historial cambia (sale un ticket o vuelve el que se
    /// había elegido antes), regresa la vuelta de su tramo, para aplicarla (<see cref="AplicarAsync"/>) con lo que se lea de eleventa.
    /// </summary>
    public static async Task<VueltaDelHistorial?> DecidirAManoAsync(PosDbContext db, AManoEnRevision revision, int? ticket, DateTime ahoraUtc,
        CancellationToken ct = default)
    {
        var ventaId = revision.Venta.VentaId;
        if (ticket is { } elegido)
        {
            if (!revision.Candidatos.Any(c => c.Id == elegido))
                throw new InvalidOperationException("Ese ticket de eleventa no es de los que podían ser esta venta.");
            if (await db.MapeosImportacion.AnyAsync(m => m.Origen == Origen && m.Entidad == EntidadAMano && m.IdOrigen == Texto(elegido) && m.IdNuevo != ventaId, ct))
                throw new InvalidOperationException($"El ticket {Texto(elegido)} de eleventa ya es otra venta anotada a mano.");
        }
        var estado = await db.MapeosImportacion.FirstAsync(m => m.Origen == Origen && m.IdNuevo == ventaId
            && (m.Entidad == EntidadAManoSinDecidir || m.Entidad == EntidadAManoRevisada), ct);
        (estado.Entidad, estado.IdOrigen) = (EntidadAManoRevisada, $"{ventaId:N}:{ahoraUtc.ToString(FormatoDeLaRevision, CultureInfo.InvariantCulture)}");
        if (revision.Elegido == ticket)
            return null;
        db.MapeosImportacion.RemoveRange(await db.MapeosImportacion
            .Where(m => m.Origen == Origen && m.Entidad == EntidadAMano && m.IdNuevo == ventaId).ToListAsync(ct));
        if (ticket is { } suyo)
            db.MapeosImportacion.Add(new MapeoImportacion { Origen = Origen, Entidad = EntidadAMano, IdOrigen = Texto(suyo), IdNuevo = ventaId });
        var tramo = revision.Venta.Tramo;
        return new VueltaDelHistorial
        {
            SucursalId = await IdentidadDeLaInstalacion.SucursalRequeridaAsync(db, ct),
            Consulta = new ConsultaDelHistorial([tramo]),
            Adelante = tramo,
            MueveLaMarca = false,
        };
    }

    /// <summary>Por qué una venta «a mano» sin decidir está en «Por revisar» de la pantalla del puente, y qué hacer.</summary>
    public const string PorRevisarAMano = "Se anotó a mano en eleventa y la lectura no supo cuál ticket de allá es ella (había varios con ese total a esa "
        + "hora, o ninguno): los de esa hora entraron al historial de ventas, y si uno es ella cuenta dos veces en los reportes. Búscala en "
        + "eleventa: «Es esta» saca ese ticket del historial; «Ninguna es» lo deja como está. Se puede volver a decidir.";

    /// <summary>Cuántas ventas «a mano» sin decidir se nombran en el «!» (las demás se cuentan).</summary>
    private const int EnElAviso = 3;

    private const string DondeSeRevisa = "Se revisan en la pantalla del puente, en «Por revisar»: ahí se dice cuál ticket es cada una, o que "
        + "ninguna.";

    /// <summary>El «!» de las ventas «a mano» sin decidir (auditoría 2, D12): cuáles son y qué buscar en eleventa.</summary>
    public static string AvisoAMano(IReadOnlyList<VentaAManoPorDecidir> sinDecidir)
    {
        var mexico = CultureInfo.GetCultureInfo("es-MX");
        var cuales = string.Join("; ", sinDecidir.Take(EnElAviso).Select(v =>
            $"{v.Folio} del {HoraMexico.ALocal(v.PagadaUtc).ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture)}, "
            + (v.CobradoCentavos / 100m).ToString("$#,##0.00", mexico)));
        var mas = sinDecidir.Count > EnElAviso ? $" y {sinDecidir.Count - EnElAviso:N0} más" : "";
        return sinDecidir.Count == 1
            ? $"Una venta de la caja 2 se anotó a mano en eleventa y la lectura no supo cuál ticket de allá es ella (había varios con ese total "
              + $"a esa hora, o ninguno): {cuales}. Los tickets de eleventa de esa hora entraron al historial y, si uno es ella, cuenta dos veces "
              + $"en los reportes. {DondeSeRevisa}"
            : $"{sinDecidir.Count:N0} ventas de la caja 2 se anotaron a mano en eleventa y la lectura no supo cuál ticket de allá es cada una "
              + $"(había varios con ese total a esa hora, o ninguno): {cuales}{mas}. Los tickets de eleventa de esas horas entraron al historial "
              + $"y, si uno es una de ellas, cuenta dos veces en los reportes. {DondeSeRevisa}";
    }

    /// <summary>
    /// Aplica lo que trajo la lectura (<see cref="DatosEleventa.Historial"/>, con el catálogo de la misma foto) y mueve la marca. Si no
    /// hay una transacción abierta, abre la suya (SQLite: la base queda apartada para escribir desde antes de leerla).
    /// </summary>
    /// <param name="cajasDelPuente">Las cajas de eleventa del puente (en ellas se anota a mano una venta de aquí); vacías, cualquiera.</param>
    /// <param name="fotoUtc">
    /// La hora de esta PC justo antes de leer: la orilla de arriba. Lo cobrado allá antes de esa hora ya estaba en la foto (con la hora de
    /// eleventa distinta, la lectura lo avisa; <see cref="MargenHaciaAdelante"/> cubre lo demás).
    /// </param>
    public static async Task<ResultadoDelHistorial> AplicarAsync(PosDbContext db, VueltaDelHistorial vuelta, DatosEleventa e,
        IReadOnlyCollection<int>? cajasDelPuente, DateTime fotoUtc, DateTime ahoraUtc, CancellationToken ct = default)
    {
        var leido = e.Historial ?? throw new ArgumentException("La lectura no trajo el historial.", nameof(e));
        await using var propia = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(ct) : null;

        var cobrados = leido.Tickets.Where(t => t.VendidoEn is not null).ToList();
        var numeros = cobrados.Select(t => Texto(t.Id)).ToList();
        // Lo que ya se sabe de esos tickets: si están en el historial, si son ventas de aquí que reconoció la importación final o una venta
        // «a mano».
        var mapeos = await MapeosAsync(db, [nameof(VentaHistorica), LoQueMandoElPuente.EntidadMapeo, EntidadAMano], numeros, ct);

        // Lo que escribió el puente: por su número o por su marca (aunque aquí todavía no se sepa su número).
        var puente = await PuenteAsync(db, vuelta.Consulta.Tramos, cobrados, mapeos, ct);
        var deAqui = LoQueMandoElPuente.Reconocer(puente, new DatosEleventa { Tickets = cobrados }).Tickets.Keys.ToHashSet();
        foreach (var m in mapeos.Where(m => m.Entidad == EntidadAMano))
            if (ImportacionFinal.Numero(m.IdOrigen) is { } ticket)
                deAqui.Add(ticket);

        var marca = await db.HistorialesDeEleventa.FirstOrDefaultAsync(h => h.SucursalId == vuelta.SucursalId, ct);
        if (marca is null && !vuelta.MueveLaMarca)
            throw new InvalidOperationException("El historial de eleventa todavía no tiene su marca.");
        if (marca is null)
        {
            marca = new HistorialDeEleventa { SucursalId = vuelta.SucursalId };
            db.HistorialesDeEleventa.Add(marca);
        }
        var r = new ResultadoDelHistorial { Marca = marca };
        var lote = new ResultadoImportacion();

        // Las ventas «a mano»: con un solo ticket que puede ser ella, ese no entra; con varios o ninguno, lo dice el «!».
        foreach (var venta in vuelta.AMano)
        {
            var quiza = Candidatos(venta, cobrados, deAqui, cajasDelPuente);
            if (quiza is [var suyo])
            {
                VentasDeEleventa.Mapear(lote, EntidadAMano, Texto(suyo.Id), venta.VentaId);
                deAqui.Add(suyo.Id);
                r.AManoLigadas++;
            }
            else
            {
                VentasDeEleventa.Mapear(lote, EntidadAManoSinDecidir, venta.VentaId.ToString("N", CultureInfo.InvariantCulture), venta.VentaId);
                foreach (var candidato in quiza)
                    VentasDeEleventa.Mapear(lote, EntidadAManoCandidato,
                        $"{venta.VentaId:N}:{Texto(candidato.Id)}:{(candidato.Folio is { } folio ? Texto(folio) : "")}", venta.VentaId);
                r.AManoSinDecidir++;
            }
        }

        // Lo que ya está en el historial, de esos tickets.
        var historial = new Dictionary<int, MapeoImportacion>();
        foreach (var m in mapeos.Where(m => m.Entidad == nameof(VentaHistorica)))
            if (ImportacionFinal.Numero(m.IdOrigen) is { } ticket)
                historial.TryAdd(ticket, m);
        var guardadas = new Dictionary<Guid, ImportacionFinal.Guardada>();
        var renglones = new List<(Guid Venta, (long, long, long, long, bool) Renglon)>();
        foreach (var grupo in historial.Values.Select(m => m.IdNuevo).Distinct().Chunk(Grupo))
        {
            foreach (var g in await db.VentasHistoricas.AsNoTracking().Where(v => grupo.Contains(v.Id))
                         .Select(v => new ImportacionFinal.Guardada(v.Id, v.SucursalId, v.FechaUtc, v.FolioOrigen, v.TotalCentavos, v.Cancelada))
                         .ToListAsync(ct))
                guardadas[g.Id] = g;
            renglones.AddRange((await db.VentasHistoricasLineas.AsNoTracking().Where(l => grupo.Contains(l.VentaHistoricaId))
                    .Select(l => new { l.VentaHistoricaId, l.Cantidad, l.PrecioCentavos, l.ImporteCentavos, l.CostoCentavos, l.EsArticuloComun })
                    .ToListAsync(ct))
                .Select(l => (l.VentaHistoricaId, (l.Cantidad.Milesimas, l.PrecioCentavos, l.ImporteCentavos, l.CostoCentavos, l.EsArticuloComun))));
        }
        var renglonesDe = renglones.ToLookup(x => x.Venta, x => x.Renglon);

        // De qué variante es cada línea: solo si algo se escribe (lo común es que casi todo ya esté igual).
        Func<FilaLinea, Guid>? variante = null;
        async Task<Func<FilaLinea, Guid>> VarianteAsync()
        {
            if (variante is null)
            {
                var delCatalogo = await db.MapeosImportacion.AsNoTracking()
                    .Where(m => m.Origen == Origen && (m.Entidad == nameof(Variante) || m.Entidad == nameof(Departamento))).ToListAsync(ct);
                var catalogo = new DatosEleventa
                {
                    Departamentos = e.Departamentos, Productos = e.Productos, Existencias = e.Existencias, Tickets = cobrados, Lineas = leido.Lineas,
                };
                variante = await ImportacionFinal.VariantesAsync(db, catalogo, delCatalogo, lote, r.Avisar, ct);
            }
            return variante;
        }

        var esComun = VentasDeEleventa.Comunes(e);
        var lineasPorTicket = leido.Lineas.ToLookup(l => l.TicketId);
        var aBorrar = new List<Guid>();
        var mapeosABorrar = new List<Guid>();
        foreach (var t in cobrados.OrderBy(t => t.Id))
        {
            var mapeo = historial.GetValueOrDefault(t.Id);
            var guardada = mapeo is not null && guardadas.TryGetValue(mapeo.IdNuevo, out var g) ? g : null;
            // Una venta de aquí: ya está como venta. Si estaba en el historial, se quita.
            if (deAqui.Contains(t.Id))
            {
                r.DeAqui++;
                if (guardada is not null)
                {
                    aBorrar.Add(guardada.Id);
                    r.Quitados++;
                }
                if (mapeo is not null)
                    mapeosABorrar.Add(mapeo.Id);
                continue;
            }

            // Para comparar con lo guardado no hace falta saber de qué producto es cada línea (ni darlo de alta).
            var como = VentasDeEleventa.Venta(t, lineasPorTicket[t.Id], vuelta.SucursalId, _ => Guid.Empty, esComun, _ => { });
            if (guardada is not null)
            {
                if (ImportacionFinal.Igual(guardada, renglonesDe[guardada.Id], como))
                {
                    r.Iguales++;
                    continue;
                }
                // Eleventa le bajó una devolución o lo canceló, o se había leído mal (las líneas viejas en $0): como está, con el mismo Id.
                if (ImportacionFinal.SeLeiaMal(t, lineasPorTicket[t.Id], guardada.SucursalId, esComun) is { } comoAntes
                    && ImportacionFinal.Igual(guardada, renglonesDe[guardada.Id], comoAntes))
                    r.Corregidos++;
                else
                    r.Actualizados++;
                aBorrar.Add(guardada.Id);
                lote.Ventas.Add(VentasDeEleventa.Venta(t, lineasPorTicket[t.Id], guardada.SucursalId, await VarianteAsync(), esComun, r.Avisar, guardada.Id));
                continue;
            }

            if (mapeo is not null)
                mapeosABorrar.Add(mapeo.Id);
            r.Nuevos++;
            var nueva = VentasDeEleventa.Venta(t, lineasPorTicket[t.Id], vuelta.SucursalId, await VarianteAsync(), esComun, r.Avisar);
            lote.Ventas.Add(nueva);
            VentasDeEleventa.Mapear(lote, nameof(VentaHistorica), Texto(t.Id), nueva.Id);
        }

        // La marca: hasta la foto (o el final del tramo, si la lectura venía atrasada) y, hacia atrás, hasta donde se llegó.
        if (vuelta.MueveLaMarca)
        {
            marca.HastaUtc = vuelta.Adelante.Hasta is { } hasta ? HoraMexico.AUtc(hasta) : fotoUtc;
            if (vuelta.Atras is { } atras)
            {
                marca.CompletoDesdeUtc = HoraMexico.AUtc(atras.Desde);
                marca.LlegoAlInicio = leido.PrimerTicket is not { } primero || primero >= atras.Desde;
            }
            else if (vuelta.Marca is null)
                marca.CompletoDesdeUtc = HoraMexico.AUtc(vuelta.Adelante.Desde);
            marca.ActualizadoUtc = ahoraUtc;
        }

        foreach (var grupo in aBorrar.Chunk(Grupo))
        {
            await db.VentasHistoricasLineas.Where(l => grupo.Contains(l.VentaHistoricaId)).ExecuteDeleteAsync(ct);
            await db.VentasHistoricas.Where(v => grupo.Contains(v.Id)).ExecuteDeleteAsync(ct);
        }
        foreach (var grupo in mapeosABorrar.Chunk(Grupo))
            await db.MapeosImportacion.Where(m => grupo.Contains(m.Id)).ExecuteDeleteAsync(ct);
        await db.SaveChangesAsync(ct);
        await GuardadoLote.GuardarAsync(lote, db, ct);
        if (propia is not null)
            await propia.CommitAsync(ct);
        return r;
    }

    /// <summary>
    /// Los tickets de eleventa que pueden ser una venta «a mano»: cobrados en su tramo, sin la marca del puente ni ligados ya a otra, sin
    /// cancelar, en una caja del puente (si se sabe) y con su total (con la holgura del redondeo).
    /// </summary>
    private static List<FilaTicket> Candidatos(VentaAManoPorDecidir venta, List<FilaTicket> cobrados, HashSet<int> deAqui, IReadOnlyCollection<int>? cajas)
    {
        var tramo = venta.Tramo;
        return cobrados.Where(t => !deAqui.Contains(t.Id) && !t.Cancelado && t.VendidoEn >= tramo.Desde && t.VendidoEn <= tramo.Hasta
                && (cajas is not { Count: > 0 } || t.CajaId is not { } caja || cajas.Contains(caja))
                && Math.Abs(ReglasEleventa.Centavos(t.Total) - venta.CobradoCentavos) <= LoQueMandoElPuente.HolguraDeTotal)
            .ToList();
    }

    /// <summary>Los mapeos de eleventa de esas entidades y esos tickets (por el índice de origen, entidad y número; de a 500).</summary>
    private static async Task<List<MapeoImportacion>> MapeosAsync(PosDbContext db, string[] entidades, List<string> numeros, CancellationToken ct)
    {
        var mapeos = new List<MapeoImportacion>();
        foreach (var entidad in entidades)
            foreach (var grupo in numeros.Chunk(Grupo))
                mapeos.AddRange(await db.MapeosImportacion.AsNoTracking()
                    .Where(m => m.Origen == Origen && m.Entidad == entidad && grupo.Contains(m.IdOrigen)).ToListAsync(ct));
        return mapeos;
    }

    /// <summary>
    /// Lo que la bandeja mandó en esos tramos: las ventas cobradas ahí (el puente escribe en <c>VENDIDO_EN</c> la hora del cobro de aquí),
    /// por el índice de la hora del cobro; también las de los tickets que se leyeron por una devolución. Y lo que reconoció una importación
    /// final de esos tickets (si ya no está la bandeja).
    /// </summary>
    private static async Task<PuenteEnLaBase> PuenteAsync(PosDbContext db, IReadOnlyList<TramoDeTickets> tramos, List<FilaTicket> cobrados,
        List<MapeoImportacion> mapeos, CancellationToken ct)
    {
        var holgura = TimeSpan.FromMinutes(1);
        var rangos = tramos.Select(t => (Desde: HoraMexico.AUtc(t.Desde) - holgura, Hasta: t.Hasta is { } h ? HoraMexico.AUtc(h) + holgura : DateTime.MaxValue))
            .ToList();
        foreach (var t in cobrados)
        {
            var cobro = HoraMexico.AUtc(t.VendidoEn!.Value);
            if (!rangos.Any(x => cobro >= x.Desde && cobro <= x.Hasta))
                rangos.Add((cobro - holgura, cobro + holgura));
        }
        var ventas = new Dictionary<Guid, VentaMandada>();
        foreach (var (desde, hasta) in Juntar(rangos))
        {
            var deEse = await (from e in db.EnviosAEleventa.AsNoTracking()
                               join v in db.Ventas.AsNoTracking() on e.VentaId equals v.Id
                               where e.Tipo == TipoEnvioEleventa.Venta && v.PagadaUtc >= desde && v.PagadaUtc <= hasta
                               select new
                               {
                                   v.Id, v.Serie, v.Folio, v.CreadaUtc, v.PagadaUtc, v.TotalCentavos, v.RedondeoCentavos, e.Estado, e.TicketEleventa,
                                   e.FolioEleventa, e.PorRevisarPorque,
                               })
                .ToListAsync(ct);
            foreach (var v in deEse)
                ventas.TryAdd(v.Id, new VentaMandada(v.Id, Folios.Texto(v.Serie, v.Folio) ?? v.Serie, v.CreadaUtc, v.PagadaUtc, v.TotalCentavos + v.RedondeoCentavos,
                    v.Estado, v.TicketEleventa, v.FolioEleventa, v.PorRevisarPorque));
        }
        return new PuenteEnLaBase
        {
            Ventas = [.. ventas.Values],
            Reconocidos = mapeos.Where(m => m.Entidad == LoQueMandoElPuente.EntidadMapeo && ImportacionFinal.Numero(m.IdOrigen) is not null)
                .GroupBy(m => ImportacionFinal.Numero(m.IdOrigen)!.Value).ToDictionary(g => g.Key, g => g.First().IdNuevo),
        };
    }

    /// <summary>Los rangos que se enciman, juntos.</summary>
    private static IEnumerable<(DateTime Desde, DateTime Hasta)> Juntar(List<(DateTime Desde, DateTime Hasta)> rangos)
    {
        (DateTime Desde, DateTime Hasta)? actual = null;
        foreach (var r in rangos.OrderBy(r => r.Desde))
        {
            if (actual is { } a && r.Desde <= a.Hasta)
                actual = (a.Desde, r.Hasta > a.Hasta ? r.Hasta : a.Hasta);
            else
            {
                if (actual is { } listo)
                    yield return listo;
                actual = r;
            }
        }
        if (actual is { } ultimo)
            yield return ultimo;
    }

    private static string Texto(int numero) => numero.ToString(CultureInfo.InvariantCulture);
}
