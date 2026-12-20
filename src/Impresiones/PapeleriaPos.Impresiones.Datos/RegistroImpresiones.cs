using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Impresiones.Contratos;
using PapeleriaPos.Impresiones.Medicion;
using PapeleriaPos.Nucleo;

namespace PapeleriaPos.Impresiones.Datos;

/// <summary>
/// Los trabajos de impresión de la sucursal (docs/fase-1-impresion.md): el agente de cada caja los mide y aquí se
/// les pone costo y precio con el modelo de Control Print y los costos de la impresora de donde salieron (los de la sucursal con lo
/// propio de la impresora encima, <see cref="CostosDeImpresora"/>; 2026-11-03). Trabaja sobre la base que tenga el mapeo del módulo
/// (<see cref="ModeloImpresiones"/>); lo que necesita del POS (la hora y las cajas) lo pide por <paramref name="pos"/>.
/// </summary>
public sealed class RegistroImpresiones(DbContext db, IPosParaImpresiones pos)
{
    private DbSet<TrabajoImpresion> Trabajos => db.Set<TrabajoImpresion>();
    private DbSet<ConfiguracionImpresion> Configuraciones => db.Set<ConfiguracionImpresion>();
    private DbSet<HistorialCostosImpresion> Historial => db.Set<HistorialCostosImpresion>();
    private DateTime Ahora => pos.Reloj.GetUtcNow().UtcDateTime;

    /// <summary>
    /// Los costos de la sucursal; sin configurar, los valores por omisión de Control Print (WF-6590). Los papeles ligados a un producto del
    /// inventario toman su costo vivo por hoja (auditoría 2, A8-05). Los de una impresora en particular, <see cref="ServicioImpresora.CostosAsync"/>.
    /// </summary>
    public async Task<CostSettings> CostosAsync(Guid sucursalId, CancellationToken ct = default)
    {
        var costos = await Configuraciones.FindAsync([sucursalId], ct) is { } c
            ? JsonSerializer.Deserialize<CostSettings>(c.CostosJson, CostSettings.Json) ?? new CostSettings()
            : new CostSettings();
        await AplicarCostosDelInventarioAsync(sucursalId, costos, ct);
        return costos;
    }

    /// <summary>
    /// Rellena <see cref="PaperPrice.InventoryCostPerSheet"/> en los papeles ligados a un producto del inventario (auditoría 2, A8-05).
    /// </summary>
    internal async Task AplicarCostosDelInventarioAsync(Guid sucursalId, CostSettings costos, CancellationToken ct = default)
    {
        var variantes = costos.Papers.Select(p => p.VarianteId).OfType<Guid>().Distinct().ToList();
        if (variantes.Count == 0)
            return;
        var porHoja = await pos.CostosPapelPorHojaAsync(sucursalId, variantes, ct);
        if (porHoja.Count == 0)
            return;
        foreach (var p in costos.Papers)
            if (p.VarianteId is { } v && porHoja.TryGetValue(v, out var pesos) && pesos > 0)
                p.InventoryCostPerSheet = pesos;
    }

    /// <summary>
    /// Guarda la configuración (por ejemplo, la importada de Control Print). Los costos que reemplaza se quedan en su historial
    /// (<see cref="HistorialCostosImpresion"/>, 2026-10-29), con sus fechas y de dónde vienen los nuevos: nada se pierde, ni la
    /// calibración de la tinta.
    /// </summary>
    /// <param name="origen">De dónde vienen los nuevos («Control Print», «Configuración»…), para el historial.</param>
    public async Task GuardarCostosAsync(Guid sucursalId, CostSettings costos, CancellationToken ct = default, string? origen = null)
    {
        var json = JsonSerializer.Serialize(costos, CostSettings.Json);
        if (await Configuraciones.FindAsync([sucursalId], ct) is { } existente)
        {
            if (existente.CostosJson != json)
                Historial.Add(new HistorialCostosImpresion
                {
                    SucursalId = sucursalId, DesdeUtc = existente.ModificadoUtc, HastaUtc = Ahora, PorLosDe = origen, CostosJson = existente.CostosJson,
                });
            existente.CostosJson = json;
            existente.ModificadoUtc = Ahora;
        }
        else
        {
            Configuraciones.Add(new ConfiguracionImpresion { SucursalId = sucursalId, CostosJson = json, ModificadoUtc = Ahora });
        }
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Los costos de antes de la sucursal, lo más nuevo primero (lo propio de cada impresora que se reemplazó tiene otra forma y no va aquí).</summary>
    public async Task<List<HistorialCostosImpresion>> HistorialCostosAsync(Guid sucursalId, CancellationToken ct = default) =>
        (await Historial.AsNoTracking().Where(h => h.SucursalId == sucursalId && h.ImpresoraId == null).ToListAsync(ct))
        .OrderByDescending(h => h.HastaUtc).ToList();

    /// <summary>
    /// Guarda los costos de la sucursal solo si son otros que los guardados (los de Control Print, cada vez que se leen: así, si al
    /// arrancar no contesta, se cobra con los últimos que dio). Verdadero si cambiaron.
    /// </summary>
    public async Task<bool> GuardarCostosSiCambiaronAsync(Guid sucursalId, CostSettings costos, CancellationToken ct = default)
    {
        var json = JsonSerializer.Serialize(costos, CostSettings.Json);
        if (await Configuraciones.FindAsync([sucursalId], ct) is { } existente && existente.CostosJson == json)
            return false;
        await GuardarCostosAsync(sucursalId, costos, ct, "Control Print");
        return true;
    }

    /// <summary>Un trabajo que llegó del agente. Si ya estaba (el agente lo volvió a mandar), no se repite.</summary>
    public Task<TrabajoImpresion> RegistrarAsync(TrabajoMedidoDto t, CancellationToken ct = default) => RegistrarAsync(t, null, ct);

    /// <summary>
    /// Un trabajo que llegó del agente, con su precio puesto con los costos de la impresora de donde salió (la que dice la caja,
    /// <see cref="TrabajoMedidoDto.Impresora"/>, o la primera; 2026-11-03): los de la sucursal, o <paramref name="costos"/> (en la caja 2,
    /// los de Control Print leídos de su servidor, 2026-10-25), con lo propio de la impresora encima. Si ya estaba (el agente lo volvió a
    /// mandar), no se repite.
    /// <para>
    /// El de un trámite (2026-10-31) llega ya marcado por la caja que lo imprimió desde su panel (<see cref="TrabajoMedidoDto.Tramite"/>);
    /// aquí no se adivina por el nombre (revisión de servicios/curp: un archivo de un cliente llamado «T-2026.pdf» salía gratis). Nunca
    /// guarda su miniatura, aunque llegue con una: sería el documento de un cliente. Su copia incluida no queda por cobrar ni lleva precio
    /// (se cobra con el trámite, <see cref="EstadoCobroImpresion.EnTramite"/>), solo su costo; sus copias de más quedan por cobrar como
    /// cualquier impresión. Tampoco guarda la miniatura de uno sin marca que se llame exactamente como uno de un trámite
    /// (<see cref="TrabajoDeTramite.SeLlamaComoUnTramite"/>, segunda revisión): ese sí lleva su precio y sale en F2.
    /// </para>
    /// </summary>
    public async Task<TrabajoImpresion> RegistrarAsync(TrabajoMedidoDto t, CostSettings? costos, CancellationToken ct = default)
    {
        if (await Trabajos.FindAsync([t.Id], ct) is { } existente)
            return existente;
        var caja = await pos.CajaAsync(t.CajaId, ct) ?? throw new InvalidOperationException("La caja no existe.");
        var impresoras = new ServicioImpresora(db, pos);
        var (impresora, nota) = await impresoras.ParaElTrabajoAsync(caja.SucursalId, t.Impresora, ct);
        if (nota is not null && t.Impresora is { } numero)
            // Un caja.json con un número que no es de la sucursal (o de una dada de baja): el trabajo no se pierde, y se avisa una vez por caja y número.
            pos.Avisar(caja.SucursalId, AvisoImpresiones.Impresora,
                $"Impresora que no se usa\nLa {caja.Nombre} manda trabajos de la impresora {numero}, que no existe en la sucursal o está dada de baja: se "
                + $"anotan en la {impresora.Numero} ({impresora.Nombre}). Revísalo en esa caja: Configuración › Impresoras e impresiones › «Colas de esta PC».",
                $"impresora:no-existe:{caja.Id:N}:{numero}");
        var deLaImpresora = await impresoras.CostosAsync(impresora, costos, ct);
        var costo = CostCalculator.Calculate(Analisis(t), deLaImpresora);
        var tramite = t.Tramite;
        var incluido = tramite is { CopiasExtra: false };

        var trabajo = new TrabajoImpresion
        {
            Id = t.Id, SucursalId = caja.SucursalId, ImpresoraId = impresora.Id, CajaId = caja.Id, AtendioId = t.AtendioId, Pc = t.Pc, Cola = t.Cola,
            SpoolId = t.SpoolId,
            Documento = string.IsNullOrWhiteSpace(t.Documento) ? "(sin nombre)" : t.Documento.Trim(), UsuarioWindows = t.UsuarioWindows,
            ImpresoUtc = t.ImpresoUtc, EnviadoUtc = t.EnviadoUtc, Estado = t.Estado, Tipo = TipoTrabajoImpresion.Impresion,
            Paginas = costo.LogicalPages, Copias = costo.Copies, Caras = costo.Sides, CarasColor = costo.ColorSides, Hojas = costo.Sheets,
            Color = t.Ajustes.Color, Duplex = t.Ajustes.Duplex, Tamano = costo.PaperSize.ToString(), TipoPapel = costo.MediaName,
            Calidad = t.Ajustes.Calidad, Medido = t.Medido,
            Nota = Juntar(Juntar(Juntar(NotaDelAgente.SinElMensajeDelError(t.Nota), NotaDelPoster(t.Ajustes)), NotaDelMinimoPorPagina(costo, deLaImpresora)), nota),
            Miniatura = tramite is null && !TrabajoDeTramite.SeLlamaComoUnTramite(t.Documento) && t.MiniaturaBase64 is { Length: > 0 } m
                ? Convert.FromBase64String(m) : null,
            CostoTintaCentavos = Centavos(costo.InkCost), CostoPapelCentavos = Centavos(costo.PaperCost),
            CostoOtrosCentavos = Centavos(costo.MaintenanceCost + costo.PowerCost + costo.ExtrasCost + costo.DepreciationCost),
            CostoCentavos = Centavos(costo.Total), MargenPorcentaje = costo.MarginPercent, PrecioCentavos = incluido ? 0 : Centavos(costo.Price),
            DetalleJson = JsonSerializer.Serialize(new { t.Ajustes, t.Paginas, Margen = costo.MarginTier }, CostSettings.Json),
            TintaC = costo.InkC, TintaM = costo.InkM, TintaY = costo.InkY, TintaK = costo.InkK,
            Cobro = incluido ? EstadoCobroImpresion.EnTramite : EstadoCobroImpresion.PorCobrar,
        };
        Trabajos.Add(trabajo);
        // La impresión de un PDF que se cotizó (2026-11-08): se liga a su cotización y, si salió igual, se cobra lo cotizado. Lo de un
        // trámite no (se cobra con el trámite).
        if (tramite is null)
            await new RegistroCotizaciones(db, pos).LigarAsync(trabajo, costo, ct);
        await db.SaveChangesAsync(ct);
        return trabajo;
    }

    /// <summary>Con póster (2026-11-30), que se vea en F2 por qué son más hojas.</summary>
    public static string? NotaDelPoster(AjustesTrabajoDto a) =>
        DevModeDelDriver.NombreDelPoster(a.HojasDelPoster) is { } poster ? $"Póster {poster}: cada página sale en {a.HojasDelPoster} hojas." : null;

    /// <summary>Con el mínimo de páginas (2026-11-30), que F2 diga por qué cuesta eso: «Mínimo por página: 3 × $2.00».</summary>
    public static string? NotaDelMinimoPorPagina(CostBreakdown costo, CostSettings cfg) =>
        costo.MinimumPerPage ? MinimoPorPagina(costo.Sides, cfg) : null;

    private static string? Juntar(string? a, string? b) => string.IsNullOrWhiteSpace(a) ? b : string.IsNullOrWhiteSpace(b) ? a : $"{a} {b}";

    /// <summary>Lo que midió el agente, en los términos del cálculo de Control Print.</summary>
    public static JobAnalysis Analisis(TrabajoMedidoDto t) => Analisis(t.Ajustes, t.Paginas, t.Medido, t.Nota);

    private static JobAnalysis Analisis(AjustesTrabajoDto a, IEnumerable<CoberturaPaginaDto> paginasMedidas, bool medido, string? nota)
    {
        var ajustes = new JobSettings
        {
            Quality = a.Calidad, MediaType = a.TipoPapel, MediaSizeName = a.Tamano, MediaWidthMm = a.AnchoMm, MediaHeightMm = a.AltoMm,
            Color = a.Color, Duplex = a.Duplex, Copies = a.Copias, PagesPerSheet = a.PaginasPorHoja, FromPrintTicket = a.DelPrintTicket,
            // Solo los que da el driver (revisión del PR #264), como Cotizar.
            PosterSheets = a.HojasDelPoster is 2 or 4 or 9 or 16 ? a.HojasDelPoster : 1,
        };
        var paginas = paginasMedidas.Select(p => new PageCoverage(p.C, p.M, p.Y, p.K, p.Gris, p.AreaPulg2, p.ConColor) { Sheets = p.HojasMedidas() })
            .ToList();
        return new JobAnalysis(ajustes, paginas, medido ? AnalysisLevel.Measured : AnalysisLevel.Estimated, null, nota, TimeSpan.Zero);
    }

    /// <summary>Si ya hay algún trabajo registrado, de cualquier sucursal (la base de la prueba no los repite).</summary>
    public Task<bool> HayTrabajosAsync(CancellationToken ct = default) => Trabajos.AnyAsync(ct);

    /// <summary>Lo más que manda F2 de una vez (como las de Control Print): lo más nuevo; las demás salen al resolver estas.</summary>
    public const int MaximoPorCobrar = 200;

    /// <summary>
    /// Lo que falta cobrar en la sucursal, lo más nuevo primero y hasta <see cref="MaximoPorCobrar"/>, sin las miniaturas (unos 50 KB cada
    /// una: F2 las pide aparte, por su Id, al mostrarlas). La <c>Miniatura</c> de cada uno solo dice si tiene (vacía, de cero bytes). Solo
    /// para leer. Con <paramref name="todas"/> (la vista grande de F2, 2026-11-26), todas las que faltan, sin el tope.
    /// </summary>
    public async Task<List<TrabajoImpresion>> PorCobrarAsync(Guid sucursalId, CancellationToken ct = default, bool todas = false) =>
        await Trabajos.AsNoTracking().Where(t => t.SucursalId == sucursalId && t.Cobro == EstadoCobroImpresion.PorCobrar)
            .OrderByDescending(t => t.ImpresoUtc).Take(todas ? int.MaxValue : MaximoPorCobrar)
            .Select(t => new TrabajoImpresion
                {
                    Id = t.Id, SucursalId = t.SucursalId, ImpresoraId = t.ImpresoraId, Tipo = t.Tipo, CajaId = t.CajaId, AtendioId = t.AtendioId, Pc = t.Pc,
                    Cola = t.Cola, SpoolId = t.SpoolId, Documento = t.Documento, NumeroDelDia = t.NumeroDelDia, UsuarioWindows = t.UsuarioWindows,
                    ImpresoUtc = t.ImpresoUtc, EnviadoUtc = t.EnviadoUtc, Estado = t.Estado, Paginas = t.Paginas, Copias = t.Copias, Caras = t.Caras, CarasColor = t.CarasColor,
                    Hojas = t.Hojas, Color = t.Color, Duplex = t.Duplex, Tamano = t.Tamano, TipoPapel = t.TipoPapel, Calidad = t.Calidad,
                    Medido = t.Medido, Nota = t.Nota, TintaC = t.TintaC, TintaM = t.TintaM, TintaY = t.TintaY, TintaK = t.TintaK,
                    CarasContadas = t.CarasContadas, CostoTintaCentavos = t.CostoTintaCentavos, CostoPapelCentavos = t.CostoPapelCentavos,
                    CostoOtrosCentavos = t.CostoOtrosCentavos, CostoCentavos = t.CostoCentavos, MargenPorcentaje = t.MargenPorcentaje,
                    PrecioCentavos = t.PrecioCentavos, PrecioCompletoCentavos = t.PrecioCompletoCentavos, DetalleJson = t.DetalleJson, Cobro = t.Cobro,
                    VentaId = t.VentaId, CobroUtc = t.CobroUtc, MotivoNoVendida = t.MotivoNoVendida, NotaNoVendida = t.NotaNoVendida, MarcoId = t.MarcoId,
                    CotizacionId = t.CotizacionId, PrecioCotizadoCentavos = t.PrecioCotizadoCentavos, PrecioImpresoCentavos = t.PrecioImpresoCentavos,
                    CobraLoCotizado = t.CobraLoCotizado, ServicioId = t.ServicioId, PrecioSinServicioCentavos = t.PrecioSinServicioCentavos,
                    // El precio cambiado a mano (2026-11-29).
                    PrecioAntesDelCambioCentavos = t.PrecioAntesDelCambioCentavos, PrecioCambiadoPorId = t.PrecioCambiadoPorId,
                    PrecioCambiadoUtc = t.PrecioCambiadoUtc, NotaDelPrecio = t.NotaDelPrecio,
                    // El papel del inventario en que salió (2026-11-30).
                    PapelVarianteId = t.PapelVarianteId, PapelProducto = t.PapelProducto,
                    Miniatura = t.Miniatura != null ? Array.Empty<byte>() : null,
                }).ToListAsync(ct);

    /// <summary>La miniatura de una impresión que falta cobrar (vacía si no tiene, o si ya se cobró).</summary>
    public async Task<byte[]?> MiniaturaAsync(Guid id, CancellationToken ct = default) =>
        await Trabajos.AsNoTracking().Where(t => t.Id == id && t.Cobro == EstadoCobroImpresion.PorCobrar).Select(t => t.Miniatura).FirstOrDefaultAsync(ct);

    /// <summary>
    /// Cuántos faltan por cobrar en la sucursal y una firma que cambia cuando cambian (uno nuevo, uno que se cobró, un precio de
    /// «solo lo que salió», lo que contó la impresora): sin leer los trabajos con sus miniaturas, para el chip de arriba y para que F2
    /// sepa si tiene que volver a leer.
    /// </summary>
    public async Task<(int Cuantos, long Firma)> CuantosPorCobrarAsync(Guid sucursalId, CancellationToken ct = default)
    {
        var porCobrar = await Trabajos.AsNoTracking().Where(t => t.SucursalId == sucursalId && t.Cobro == EstadoCobroImpresion.PorCobrar)
            .Select(t => new { t.Id, t.PrecioCentavos, t.CarasContadas, t.ServicioId, t.PapelVarianteId }).ToListAsync(ct);
        var firma = 17L;
        // Con su servicio (2026-11-28): marcarla o quitarlo cambia la firma aunque el precio quede igual.
        foreach (var t in porCobrar.OrderBy(t => t.Id))
            firma = unchecked(firma * 31 + t.Id.GetHashCode() * 7 + t.PrecioCentavos.GetHashCode() * 3 + (t.CarasContadas ?? -1)
                + (t.ServicioId?.GetHashCode() ?? 0) * 5 + (t.PapelVarianteId?.GetHashCode() ?? 0) * 11);
        return (porCobrar.Count, firma);
    }

    /// <summary>
    /// La marca «no vendida». Se guarda solo si sigue por cobrar (auditoría 2, A8-01): otra caja pudo cobrarla entre leerla y guardar, y la
    /// marca se escribía sobre la impresión ya cobrada. Con ella se guarda lo que quien llama agregó al contexto (su renglón en la bitácora).
    /// </summary>
    public async Task<TrabajoImpresion> NoVendidaAsync(Guid trabajoId, SolicitudNoVendida s, CancellationToken ct = default)
    {
        var trabajo = await Trabajos.FindAsync([trabajoId], ct) ?? throw new InvalidOperationException("La impresión no existe.");
        trabajo.MarcarNoVendida(s.Motivo, s.Nota, s.UsuarioId, Ahora);
        await GuardarSiSiguenPorCobrarAsync(db, [trabajo], ct);
        return trabajo;
    }

    /// <summary>
    /// Con un atasco o una cancelación: se cobra solo lo que contó la impresora, con los costos de la impresora del trabajo (auditoría 2,
    /// A8-06). Se guarda solo si sigue por cobrar (A8-01), como la marca «no vendida».
    /// </summary>
    public async Task<TrabajoImpresion> SoloLoQueSalioAsync(Guid trabajoId, CancellationToken ct = default)
    {
        var trabajo = await Trabajos.FindAsync([trabajoId], ct) ?? throw new InvalidOperationException("La impresión no existe.");
        var costos = await CostosDelTrabajoAsync(trabajo, ct);
        var (precio, minimoPorPagina) = SoloLoQueSalio(trabajo, costos);
        trabajo.CobrarSoloLoQueSalio(precio ?? 0);
        // La nota del mínimo por página, con las páginas que salieron (segunda revisión del #283).
        if (precio is not null)
            trabajo.Nota = ConNotaDelMinimo(trabajo.Nota, minimoPorPagina, costos);
        await GuardarSiSiguenPorCobrarAsync(db, [trabajo], ct);
        return trabajo;
    }

    /// <summary>
    /// Precio de solo lo que salió: el costo ya ajustado a las caras que contó la impresora, con el margen del trabajo,
    /// redondeo y cobro mínimo; nunca más que el trabajo completo. Vacío si no aplica (salió completo o nada).
    /// </summary>
    public static long? PrecioSoloLoQueSalio(TrabajoImpresion t, CostSettings cfg) => SoloLoQueSalio(t, cfg).Precio;

    /// <summary>
    /// <see cref="PrecioSoloLoQueSalio"/> con todos los pisos (el del tramo, el cobro mínimo y el mínimo de páginas con las caras que salieron),
    /// y esas caras si lo que se cobra es el mínimo por página.
    /// </summary>
    private static (long? Precio, int? MinimoPorPagina) SoloLoQueSalio(TrabajoImpresion t, CostSettings cfg)
    {
        if (!t.FaltaronCaras || t.CarasContadas is not ({ } contadas and > 0) || t.PrecioCompletoCentavos is not null || t.CostoCentavos <= 0
            || t.PrecioCambiado)
            return (null, null);
        decimal? margenPapel;
        if (t.PapelElegido is { } papel)
        {
            var costoHoja = papel.CostoHojaCentavos is { } c and > 0 ? c : papel.PrecioHojaCentavos;
            margenPapel = costoHoja > 0 ? (decimal)papel.PrecioHojaCentavos / costoHoja * 100m - 100m : null;
        }
        else
        {
            margenPapel = cfg.PaperOfJob(t.Tamano, t.TipoPapel)?.MarginPercent ?? cfg.PaperMarginPercent;
        }
        var conPisos = CostCalculator.PriceWithFloors(t.CostoCentavos / 100m, t.CostoPapelCentavos / 100m, contadas, t.MargenPorcentaje, cfg,
            margenPapel);
        var precio = Centavos(conPisos.Price);
        return precio < t.PrecioCentavos ? (precio, conPisos.MinimumPerPage ? contadas : null) : (t.PrecioCentavos, null);
    }

    /// <summary>La nota con «Mínimo por página: N × $X.» puesta (con <paramref name="paginas"/>) o quitada (sin ellas).</summary>
    public static string? ConNotaDelMinimo(string? nota, int? paginas, CostSettings cfg)
    {
        var sin = string.IsNullOrWhiteSpace(nota) ? null
            : System.Text.RegularExpressions.Regex.Replace(nota, @"\s*Mínimo por (hoja|página): \d+ × \$[\d,.]+\.", "").Trim() is { Length: > 0 } queda ? queda : null;
        return paginas is { } n ? Juntar(sin, MinimoPorPagina(n, cfg)) : sin;
    }

    private static string MinimoPorPagina(int paginas, CostSettings cfg) =>
        $"Mínimo por página: {paginas} × ${cfg.MinimumPrice.ToString("#,##0.00", System.Globalization.CultureInfo.InvariantCulture)}.";

    // ── El papel de una impresión (2026-11-29) ───────────────────────────────

    /// <summary>Los papeles de la lista de la sucursal, para elegir el de una impresión en F2.</summary>
    public async Task<List<PapelParaElegirDto>> PapelesAsync(Guid sucursalId, CancellationToken ct = default)
    {
        var costos = await CostosAsync(sucursalId, ct);
        var porOmision = costos.DefaultPaperRow;
        long? Cobra(PaperPrice p) => p.PricePerSheet > 0 && costos.PaperMarginFor(p.Size, p.Group) is { } margen
            ? Centavos(p.PricePerSheet * (1 + margen / 100m)) : null;
        return [.. costos.Papers.Select(p => new PapelParaElegirDto(p.Size.ToString(), p.Group, $"{p.Size} · {p.Group}", ReferenceEquals(p, porOmision),
            costos.MediaOfGroup(p.Group)?.Key, Cobra(p)))];
    }

    /// <summary>
    /// El papel del inventario en que de verdad salió una impresión por cobrar (P en F2; el dueño, 2026-11-29: «si detectó cartulina pero no fue
    /// así, rápidamente elijo el papel correcto»; 2026-11-30: «debería poder seleccionarse un papel del inventario»). <b>La tinta no cambia</b>
    /// (el dueño, 2026-11-30: «se debe tomar la tinta medida»): la puso la impresora con el tipo de papel del driver, y ese queda en
    /// <see cref="TrabajoImpresion.TipoPapel"/>. Solo cambia el papel: su costo es el de la hoja de ese producto (o su precio, si no se sabe su
    /// costo) y se cobra a su precio de menudeo por hoja; lo demás, con el margen de la impresión, su redondeo y el cobro mínimo. Al cobrar, baja
    /// ese producto. No se cambia lo cotizado, lo de «solo lo que salió», lo marcado como servicio ni lo que tiene el precio cambiado.
    /// </summary>
    public async Task<TrabajoImpresion> CambiarPapelAsync(Guid trabajoId, PapelDelInventario papel, CancellationToken ct = default)
    {
        var trabajo = await Trabajos.FindAsync([trabajoId], ct) ?? throw new InvalidOperationException("La impresión no existe.");
        if (trabajo.Cobro != EstadoCobroImpresion.PorCobrar)
            throw new InvalidOperationException($"«{trabajo.Documento}» ya no está por cobrar.");
        if (trabajo.CotizacionId is not null)
            throw new InvalidOperationException("Se cotizó antes de imprimirla: se cobra lo cotizado o lo que salió, con su papel.");
        if (trabajo.PrecioCompletoCentavos is not null)
            throw new InvalidOperationException("Ya se cobra solo lo que salió: márcala de nuevo desde el principio si el papel era otro.");
        // Con un servicio marcado, su precio es lo que se cobró por el servicio: cambiar el papel lo borraría.
        if (trabajo.ServicioId is not null)
            throw new InvalidOperationException(TrabajoImpresion.ConServicio);
        // Con el precio cambiado a mano, recalcular lo borraría (2026-11-29).
        if (trabajo.PrecioCambiado)
            throw new InvalidOperationException(TrabajoImpresion.ConPrecioCambiado);
        if (papel.PrecioHojaCentavos <= 0)
            throw new ArgumentException($"«{papel.Nombre}» no tiene precio en el inventario: ponle su precio por hoja antes.");
        // A medias, la tinta y lo demás ya se escalaron a lo que salió, pero el papel sería el de todas las hojas: quedaba más barato (revisión
        // del PR #258). Si salió completa, se cambia el precio (Ctrl+E); si no, «Cobrar lo que salió» o «No vendida» (SalioAMedias lo dice).
        // Una hoja que la impresora cuenta tarde quita el bloqueo sola (A3, CortosPendientes).
        if (trabajo.FaltaronCaras && trabajo.Tipo != TipoTrabajoImpresion.Contador)
            throw new InvalidOperationException(SalioAMedias(trabajo));
        var costos = await CostosDelTrabajoAsync(trabajo, ct);

        var hojas = Math.Max(1, trabajo.Hojas > 0 ? trabajo.Hojas : trabajo.Caras);
        var (costoPapel, costo, precio, minimoPorPagina) = ConPapel(trabajo.CostoTintaCentavos, trabajo.CostoOtrosCentavos, hojas, trabajo.Caras,
            trabajo.MargenPorcentaje, papel, costos);
        trabajo.Nota = ConNotaDelMinimo(trabajo.Nota, minimoPorPagina ? trabajo.Caras : null, costos);

        var antes = trabajo.PapelProducto ?? $"{trabajo.Tamano} · {trabajo.TipoPapel}";
        (trabajo.PapelVarianteId, trabajo.PapelProducto) = (papel.VarianteId, papel.Nombre);
        (trabajo.PapelPrecioHojaCentavos, trabajo.PapelCostoHojaCentavos) = (papel.PrecioHojaCentavos, papel.CostoHojaCentavos);
        (trabajo.CostoPapelCentavos, trabajo.CostoCentavos, trabajo.PrecioCentavos) = (costoPapel, costo, precio);
        var texto = $"Papel cambiado en F2 (antes: {antes}).";
        if (trabajo.Nota?.Contains("Papel cambiado en F2") != true)
            trabajo.Nota = string.IsNullOrWhiteSpace(trabajo.Nota) ? texto : $"{trabajo.Nota} {texto}";
        // Si otra caja la cobró entre leerla y guardar, no se guarda (revisión del PR #258).
        await GuardarSiSiguenPorCobrarAsync(db, [trabajo], ct);
        return trabajo;
    }

    public static string SalioAMedias(TrabajoImpresion t) => t.CarasContadas == 0
        ? $"La impresora contó 0 de {t.Caras} caras, y con esa cuenta el papel no se cambia. Si salió completa y era otro papel, cámbiale el "
            + "precio (Ctrl+E); si no salió nada, márcala como no vendida."
        : $"La impresora contó {t.CarasContadas} de {t.Caras} caras, y con esa cuenta el papel no se cambia. Si salió completa y era otro papel, "
            + "cámbiale el precio (Ctrl+E); si faltaron caras, cobra lo que salió.";

    /// <summary>
    /// Los productos del inventario de los papeles de la Configuración de la impresora de esa impresión (P sin departamento de papel; el dueño,
    /// 2026-12-02: «limitar la tecla P»). Vacío si ningún papel tiene su producto.
    /// </summary>
    public async Task<List<Guid>> ProductosDePapelAsync(Guid trabajoId, CancellationToken ct = default)
    {
        var trabajo = await Trabajos.FindAsync([trabajoId], ct) ?? throw new InvalidOperationException("La impresión no existe.");
        return (await CostosDelTrabajoAsync(trabajo, ct)).Papers.Select(p => p.VarianteId).OfType<Guid>().Distinct().ToList();
    }

    public Task<CostSettings> CostosDelTrabajoAsync(TrabajoImpresion trabajo, CancellationToken ct = default) =>
        CostosDelTrabajoAsync(trabajo.ImpresoraId, trabajo.SucursalId, ct);

    public async Task<CostSettings> CostosDelTrabajoAsync(Guid? impresoraId, Guid sucursalId, CancellationToken ct = default)
    {
        var impresoras = new ServicioImpresora(db, pos);
        var impresora = impresoraId is { } id ? await impresoras.PorIdAsync(id, ct) : null;
        return impresora is null ? await CostosAsync(sucursalId, ct) : await impresoras.CostosAsync(impresora, ct: ct);
    }

    /// <summary>
    /// Los costos con que se calcula cada trabajo en esa sucursal (los de la sucursal con lo propio de su impresora encima), resueltos una sola vez.
    /// </summary>
    public async Task<Func<TrabajoImpresion, CostSettings>> CostosPorImpresoraAsync(Guid sucursalId, CancellationToken ct = default)
    {
        var baseSucursal = await CostosAsync(sucursalId, ct);
        var impresoras = await db.Set<Impresora>().AsNoTracking().Where(i => i.SucursalId == sucursalId).ToListAsync(ct);
        var porImpresora = new Dictionary<Guid, CostSettings>(impresoras.Count);
        foreach (var imp in impresoras)
            porImpresora[imp.Id] = CostosDeImpresora.Aplicar(baseSucursal, ServicioImpresora.Propios(imp));
        return t => t.ImpresoraId is { } id && porImpresora.TryGetValue(id, out var c) ? c : baseSucursal;
    }

    /// <summary>
    /// Que vuelva al papel de la Configuración (revisión del PR #258: no se podía): sin producto del inventario, con el precio por hoja de su
    /// tamaño y tipo en la Configuración y su margen de papel; la tinta y lo demás no cambian. Al cobrar, baja el producto de ese papel de la
    /// Configuración (si tiene). Guarda.
    /// </summary>
    public async Task<TrabajoImpresion> VolverAlPapelDeLaConfiguracionAsync(Guid trabajoId, CancellationToken ct = default)
    {
        var trabajo = await Trabajos.FindAsync([trabajoId], ct) ?? throw new InvalidOperationException("La impresión no existe.");
        if (trabajo.Cobro != EstadoCobroImpresion.PorCobrar)
            throw new InvalidOperationException($"«{trabajo.Documento}» ya no está por cobrar.");
        if (trabajo.PapelVarianteId is null)
            return trabajo;
        if (trabajo.ServicioId is not null)
            throw new InvalidOperationException(TrabajoImpresion.ConServicio);
        if (trabajo.PrecioCambiado)
            throw new InvalidOperationException(TrabajoImpresion.ConPrecioCambiado);
        var costos = await CostosDelTrabajoAsync(trabajo, ct);
        var tamano = Tamano(trabajo.Tamano);
        var grupo = costos.Media.FirstOrDefault(m => string.Equals(m.Name, trabajo.TipoPapel, StringComparison.OrdinalIgnoreCase))?.Group ?? "Normal";
        var porHoja = costos.PaperFor(tamano, grupo)?.PricePerSheet ?? 0;
        var hojas = Math.Max(1, trabajo.Hojas > 0 ? trabajo.Hojas : trabajo.Caras);
        var costoPapel = Centavos(hojas * porHoja);
        var costo = trabajo.CostoTintaCentavos + trabajo.CostoOtrosCentavos + costoPapel;
        // Con todos los pisos: el del tramo, el cobro mínimo y el mínimo de páginas (segunda revisión del #283).
        var conPisos = CostCalculator.PriceWithFloors(costo / 100m, costoPapel / 100m, trabajo.Caras, trabajo.MargenPorcentaje, costos,
            costos.PaperMarginFor(tamano, grupo));
        var precio = conPisos.Price;
        trabajo.Nota = ConNotaDelMinimo(trabajo.Nota, conPisos.MinimumPerPage ? trabajo.Caras : null, costos);
        (trabajo.PapelVarianteId, trabajo.PapelProducto, trabajo.PapelPrecioHojaCentavos, trabajo.PapelCostoHojaCentavos) = (null, null, null, null);
        (trabajo.CostoPapelCentavos, trabajo.CostoCentavos, trabajo.PrecioCentavos) = (costoPapel, costo, Centavos(precio));
        // La nota del cambio ya no aplica.
        if (trabajo.Nota is { } nota && nota.IndexOf("Papel cambiado en F2", StringComparison.Ordinal) is >= 0 and var i
            && nota.IndexOf(").", i, StringComparison.Ordinal) is >= 0 and var fin)
            trabajo.Nota = (nota[..i] + nota[(fin + 2)..]).Trim() is { Length: > 0 } queda ? queda.Replace("  ", " ") : null;
        await GuardarSiSiguenPorCobrarAsync(db, [trabajo], ct);
        return trabajo;
    }

    /// <summary>
    /// Guarda lo cambiado en <paramref name="trabajos"/> solo si todas siguen por cobrar (revisión del PR #257: otra caja pudo cobrarlas entre
    /// leerlas y guardar, y el cambio se escribía igual). Primero las aparta con una escritura condicionada: en SQLite nadie más escribe hasta
    /// terminar, así que el cobro de otra caja espera o ya pasó. Si alguna ya no está por cobrar (o ya no existe), no se guarda nada y lo dice
    /// con <see cref="ImpresionesYaNoPorCobrar"/>. Todo lo que cambia una impresión por cobrar guarda por aquí (auditoría 2, A8-01): F2 (el papel,
    /// el precio, «no vendida», «solo lo que salió», lo cotizado, los servicios, partir una tarjeta) y la vigilancia de las tarjetas.
    /// </summary>
    public static async Task GuardarSiSiguenPorCobrarAsync(DbContext db, IEnumerable<TrabajoImpresion> trabajos, CancellationToken ct = default)
    {
        var ids = trabajos.Select(t => t.Id).Distinct().ToList();
        var propia = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(ct) : null;
        try
        {
            var siguen = await db.Set<TrabajoImpresion>().Where(t => ids.Contains(t.Id) && t.Cobro == EstadoCobroImpresion.PorCobrar)
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.Cobro, t => t.Cobro), ct);
            if (siguen != ids.Count)
            {
                var porCobrar = await db.Set<TrabajoImpresion>().AsNoTracking().Where(t => ids.Contains(t.Id) && t.Cobro == EstadoCobroImpresion.PorCobrar)
                    .Select(t => t.Id).ToListAsync(ct);
                var yaNo = ids.Except(porCobrar).ToList();
                var cual = await db.Set<TrabajoImpresion>().AsNoTracking().Where(t => yaNo.Contains(t.Id)).Select(t => t.Documento).FirstOrDefaultAsync(ct);
                throw new ImpresionesYaNoPorCobrar($"«{(string.IsNullOrEmpty(cual) ? "Una de ellas" : cual)}» ya no está por cobrar (se cobró en otra caja o se "
                    + "marcó no vendida): no se cambió nada.", yaNo);
            }
            await db.SaveChangesAsync(ct);
            if (propia is not null)
                await propia.CommitAsync(ct);
        }
        finally
        {
            if (propia is not null)
                await propia.DisposeAsync();
        }
    }

    /// <summary>
    /// El costo y el precio con un papel del inventario: la tinta y lo demás como estaban, el papel por hoja (su último costo, o su precio si
    /// no se sabe), con el margen del papel que lleva de su costo a su precio de menudeo, y el mínimo. Lo usan P en F2 y las tarjetas del
    /// contador y de copias al rehacerse (<see cref="TarjetasDelContador"/>).
    /// </summary>
    public static (long CostoPapel, long Costo, long Precio, bool MinimoPorPagina) ConPapel(long tinta, long otros, int hojas, int caras, decimal margen,
        PapelDelInventario papel, CostSettings costos)
    {
        var costoHoja = papel.CostoHojaCentavos is { } c and > 0 ? c : papel.PrecioHojaCentavos;
        var costoPapel = hojas * costoHoja;
        // Lo que se cobra de papel es su precio de menudeo: el margen del papel es el que lleva de su costo a ese precio.
        var margenPapel = (decimal)papel.PrecioHojaCentavos / costoHoja * 100m - 100m;
        var costo = tinta + otros + costoPapel;
        // Con todos los pisos: el del tramo, el cobro mínimo y el mínimo de páginas (segunda revisión del #283).
        var conPisos = CostCalculator.PriceWithFloors(costo / 100m, costoPapel / 100m, caras, margen, costos, margenPapel);
        return (costoPapel, costo, Centavos(conPisos.Price), conPisos.MinimumPerPage);
    }

    // ── Cotizar y copias ─────────────────────────────────────────────────────

    /// <summary>Tamaños que se cotizan y se copian (los del papel que se vende).</summary>
    public static readonly IReadOnlyList<string> Tamanos = QuoteCalculator.Sizes.Select(s => s.ToString()).ToList();

    private static readonly IReadOnlyList<OpcionDto> Calidades =
    [
        new("Draft", "Borrador"), new("Standard", "Normal"), new("StandardVivid", "Normal (colores vivos)"), new("HighQuality", "Alta"),
    ];

    public async Task<OpcionesImpresionDto> OpcionesAsync(Guid sucursalId, CancellationToken ct = default)
    {
        var costos = await CostosAsync(sucursalId, ct);
        return new OpcionesImpresionDto(costos.Media.Select(m => new OpcionDto(m.Key, m.Name)).ToList(), Tamanos, Calidades);
    }

    /// <summary>
    /// El precio de un PDF que midió la caja: el mismo cálculo que una impresión real (mínimo, mayoreo y redondeo), con los costos y la
    /// corrección de la impresora donde se imprimiría; con su Id y el documento, se guarda (<see cref="RegistroCotizaciones"/>).
    /// </summary>
    /// <param name="deLaSucursal">Los costos de la sucursal si no son los guardados (en la caja 2, los de Control Print, como al imprimir).</param>
    public Task<CotizacionDto> CotizarAsync(SolicitudCotizacion s, bool conCosto, CancellationToken ct = default, CostSettings? deLaSucursal = null) =>
        new RegistroCotizaciones(db, pos).CotizarAsync(s, conCosto, deLaSucursal, ct);

    /// <summary>
    /// Los costos de la impresora con ese número en la sucursal (2026-11-03); sin número, o si no existe, los de la primera. Sin
    /// impresoras, los de la sucursal.
    /// </summary>
    private async Task<CostSettings> CostosDeAsync(Guid sucursalId, int? numero, CancellationToken ct)
    {
        var impresoras = new ServicioImpresora(db, pos);
        var impresora = numero is { } n ? await impresoras.ImpresoraAsync(sucursalId, n, ct) : null;
        impresora ??= await impresoras.PrimeraAsync(sucursalId, ct: ct);
        return impresora is null ? await CostosAsync(sucursalId, ct) : await impresoras.CostosAsync(impresora, ct: ct);
    }

    /// <summary>
    /// Precio sugerido de copias hechas en el panel de una impresora (su número; vacío, la primera): tinta típica (5 % por canal), el
    /// papel, mínimo y redondeo, con los costos de esa impresora.
    /// </summary>
    public async Task<(CostBreakdown Costo, string Descripcion)> CalcularCopiasAsync(
        Guid sucursalId, int cantidad, bool color, string tamano, bool duplex, int? impresora = null, CancellationToken ct = default)
    {
        if (cantidad is < 1 or > 9999)
            throw new ArgumentException("Escribe cuántas copias (de 1 a 9,999).");
        var tamanoPapel = Tamano(tamano);
        var analisis = AnalisisCopias(cantidad, color, tamanoPapel, duplex);
        var descripcion = $"{cantidad} copia{(cantidad == 1 ? "" : "s")} {(color ? "a color" : "en B/N")}" + (duplex ? " a doble cara" : "")
            + (tamanoPapel == PaperSize.Carta ? "" : $" ({tamanoPapel})");
        return (CostCalculator.Calculate(analisis, await CostosDeAsync(sucursalId, impresora, ct)), descripcion);
    }

    // ── Las curvas del margen: probarlas y compararlas antes de usarlas (2026-11-08) ──

    /// <summary>Lo más que se prueba de una vez en el probador.</summary>
    public const int CarasMaximasDelProbador = 100_000;

    /// <summary>
    /// El probador de las curvas: un trabajo de tantas caras, todas con esa tinta (a color, repartida pareja entre los cuatro canales; en B/N,
    /// toda negra), con los costos de la impresora (vacío: la primera) y las curvas escritas, aunque no estén guardadas ni elegidas. También
    /// da el precio con el margen de hoy. Quién puede lo revisa quien llama.
    /// </summary>
    public async Task<PruebaCurvasDto> ProbarCurvasAsync(Guid sucursalId, SolicitudProbarCurvas s, CancellationToken ct = default)
    {
        var curvas = CostosEnLaConfiguracion.Curvas(s.Curvas ?? throw new ArgumentException("Faltan las curvas."));
        if (s.Caras is < 1 or > CarasMaximasDelProbador)
            throw new ArgumentException($"Escribe cuántas caras (de 1 a {CarasMaximasDelProbador:N0}).");
        var tope = s.Color ? MarginCurves.MaxCoverage : 100m;
        if (s.Tinta < 0 || s.Tinta > tope)
            throw new ArgumentException(s.Color
                ? $"La tinta de cada cara va de 0 a {tope:0} % (los cuatro colores llenos)."
                : "En B/N la tinta de cada cara va de 0 a 100 % (toda negra).");
        var hoy = await CostosDeAsync(sucursalId, s.Impresora, ct);
        var opciones = new QuoteOptions { Size = Tamano(s.Tamano), Color = s.Color, MediaType = string.IsNullOrWhiteSpace(s.TipoPapel) ? "Plain" : s.TipoPapel };
        // El papel que se prueba, con su margen de la tabla para precargarlo en el probador; si ahí se cambió, con ese (sin guardarlo).
        var grupo = hoy.MediaFor(opciones.MediaType).Group;
        var papel = hoy.PaperFor(opciones.Size, grupo);
        var margenDelPapel = hoy.PaperMarginFor(opciones.Size, grupo);
        if (s.MargenPapel is { } margenProbado)
        {
            if (margenProbado is < 0 or > CostosEnLaConfiguracion.MargenMaximo)
                throw new ArgumentException($"El margen del papel va de 0 a {CostosEnLaConfiguracion.MargenMaximo:0} %.");
            hoy = hoy.Clone();
            if (hoy.PaperFor(opciones.Size, grupo) is { } suyo)
                suyo.MarginPercent = margenProbado;
            else
                hoy.PaperMarginPercent = margenProbado;
        }
        var conCurvas = ConCurvas(hoy, curvas);
        var ajustes = QuoteCalculator.SettingsFor(opciones) with { Copies = s.Caras };
        double fraccion = (double)s.Tinta / 100;
        var pagina = s.Color
            ? new PageCoverage(fraccion / 4, fraccion / 4, fraccion / 4, fraccion / 4, fraccion, Area(ajustes.MediaWidthMm, ajustes.MediaHeightMm), true)
            : new PageCoverage(0, 0, 0, fraccion, fraccion, Area(ajustes.MediaWidthMm, ajustes.MediaHeightMm), false);
        var analisis = new JobAnalysis(ajustes, [pagina], AnalysisLevel.Measured, null, null, TimeSpan.Zero);
        var c = CostCalculator.Calculate(analisis, conCurvas);
        var deHoy = CostCalculator.Calculate(analisis, hoy);
        var porPagina = PageCosts.Compute(c, ajustes, [pagina])[0];
        return new PruebaCurvasDto(
            MarginCurves.Evaluate(curvas.ByCoverage, CostCalculator.SideCoverage([pagina], s.Color, 1)) ?? 0, c.SidesFactor ?? 100m,
            c.PageMargins is [var margen, ..] ? Math.Round(margen, 2) : c.MarginPercent, Math.Round(porPagina.Cost * 100, 2),
            Math.Round(porPagina.Price * 100, 2), Centavos(c.Price), c.MinimumApplied, Centavos(c.InkCost), Centavos(c.PaperCost),
            Centavos(c.MaintenanceCost + c.PowerCost + c.ExtrasCost + c.DepreciationCost), Centavos(c.Total), Centavos(deHoy.Price), deHoy.MarginPercent,
            deHoy.MarginTier, grupo == "Normal" ? $"{opciones.Size} normal" : $"{opciones.Size} · {grupo}", margenDelPapel, papel?.MarginPercent is not null,
            papel is { PricePerSheet: > 0 } conPrecio ? Math.Round(conPrecio.PricePerSheet * 100, 4) : null);
    }

    /// <summary>Unos costos con las curvas elegidas: así se cobraría si se eligen.</summary>
    private static CostSettings ConCurvas(CostSettings costos, MarginCurves curvas)
    {
        var c = costos.Clone();
        (c.Scaling, c.Curves) = (ScalingMode.ByCurves, curvas.Clone());
        return c;
    }

    /// <summary>Cuántas de las diferencias más grandes se enseñan.</summary>
    public const int MayoresDiferencias = 10;

    /// <summary>
    /// Lo impreso en los últimos días (impresiones y copias del panel; sin las no vendidas ni las incluidas en un trámite) con las curvas
    /// escritas: cuánto se cobró (o se pide, si falta cobrarlo), cuánto daría hoy con los costos y el margen de hoy, y cuánto con las curvas, con
    /// los costos de la impresora de donde salió cada uno. Con <see cref="SolicitudCompararCurvas.Impresora"/>, solo lo de esa impresora; sin
    /// ella, lo de las que cobran con los márgenes de la sucursal. Quién puede lo revisa quien llama.
    /// </summary>
    public async Task<ComparacionCurvasDto> CompararCurvasAsync(Guid sucursalId, SolicitudCompararCurvas s, CancellationToken ct = default)
    {
        var curvas = CostosEnLaConfiguracion.Curvas(s.Curvas ?? throw new ArgumentException("Faltan las curvas."));
        var dias = s.Dias is >= 1 and <= 90 ? s.Dias : throw new ArgumentException("Se compara con 1 a 90 días.");
        var desde = Ahora.AddDays(-dias);
        var servicio = new ServicioImpresora(db, pos);
        var impresoras = await servicio.ImpresorasAsync(sucursalId, tambienDeBaja: true, ct);
        var primera = await servicio.PrimeraAsync(sucursalId, ct: ct);
        var deLaSucursal = await CostosAsync(sucursalId, ct);
        var costos = new Dictionary<Guid, (CostSettings Hoy, CostSettings Curvas, bool Propios, int Numero, string Nombre)>();
        foreach (var i in impresoras)
        {
            var propios = ServicioImpresora.Propios(i);
            var hoy = CostosDeImpresora.Aplicar(deLaSucursal, propios);
            costos[i.Id] = (hoy, ConCurvas(hoy, curvas), propios?.MargenesPropios == true, i.Numero, i.Nombre);
        }
        var sinImpresora = (Hoy: deLaSucursal, Curvas: ConCurvas(deLaSucursal, curvas), Propios: false, Numero: 1, Nombre: "");
        var trabajos = await Trabajos.AsNoTracking()
            .Where(t => t.SucursalId == sucursalId && t.ImpresoUtc >= desde
                && (t.Cobro == EstadoCobroImpresion.Cobrada || t.Cobro == EstadoCobroImpresion.PorCobrar))
            .Select(t => new { t.Id, t.ImpresoraId, t.Tipo, t.Documento, t.ImpresoUtc, t.Caras, t.PrecioCentavos, t.DetalleJson, t.Medido, t.Paginas, t.Color, t.Duplex, t.Tamano })
            .ToListAsync(ct);
        var nombres = await servicio.NombresAsync(sucursalId, ct);
        var filas = new List<DiferenciaCurvasDto>();
        long cobrado = 0, conHoy = 0, conCurvas = 0;
        foreach (var t in trabajos.OrderBy(t => t.ImpresoUtc))
        {
            var deEsta = (t.ImpresoraId ?? primera?.Id) is { } id && costos.TryGetValue(id, out var suyos) ? suyos : sinImpresora;
            if (s.Impresora is { } numero ? deEsta.Numero != numero || !deEsta.Propios : deEsta.Propios)
                continue;
            if (AnalisisGuardado(t.Tipo, t.DetalleJson, t.Medido, t.Paginas, t.Color, t.Duplex, t.Tamano) is not { } analisis)
                continue;
            var hoy = CostCalculator.Calculate(analisis, deEsta.Hoy);
            var nuevo = CostCalculator.Calculate(analisis, deEsta.Curvas);
            cobrado += t.PrecioCentavos;
            conHoy += Centavos(hoy.Price);
            conCurvas += Centavos(nuevo.Price);
            filas.Add(new DiferenciaCurvasDto(HoraMexico.ALocal(t.ImpresoUtc), t.Documento, nombres(t.ImpresoraId), nuevo.Sides, nuevo.CoveragePercent ?? 0,
                t.PrecioCentavos, Centavos(hoy.Price), Centavos(nuevo.Price), nuevo.MarginTier));
        }
        var mayores = filas.Where(f => f.ConCurvasCentavos != f.HoyCentavos)
            .OrderByDescending(f => Math.Abs(f.ConCurvasCentavos - f.HoyCentavos)).ThenByDescending(f => f.FechaLocal).Take(MayoresDiferencias).ToList();
        return new ComparacionCurvasDto(dias, filas.Count, cobrado, conHoy, conCurvas, mayores);
    }

    /// <summary>Lo que se midió de un trabajo guardado (su detalle), para volver a ponerle precio; vacío si no se puede leer.</summary>
    internal static JobAnalysis? AnalisisGuardado(TipoTrabajoImpresion tipo, string detalleJson, bool medido, int paginas, bool color, bool duplex, string tamano)
    {
        try
        {
            if (tipo == TipoTrabajoImpresion.Copia)
            {
                var copias = JsonSerializer.Deserialize<DetalleCopias>(detalleJson, CostSettings.Json);
                var cantidad = copias?.Cantidad is > 0 and <= 9999 ? copias.Cantidad : paginas;
                return cantidad is < 1 or > 9999 ? null : AnalisisCopias(cantidad, color, Enum.TryParse<PaperSize>(tamano, true, out var t) ? t : PaperSize.Carta, duplex);
            }
            var detalle = JsonSerializer.Deserialize<DetalleImpresion>(detalleJson, CostSettings.Json);
            return detalle?.Ajustes is { } ajustes && detalle.Paginas is { Count: > 0 } medidas ? Analisis(ajustes, medidas, medido, null) : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private sealed record DetalleImpresion(AjustesTrabajoDto? Ajustes, List<CoberturaPaginaDto>? Paginas);

    private sealed record DetalleCopias(int Cantidad);

    /// <summary>Unas copias del panel, como las mide el cálculo: tinta típica (5 % por canal) en cada cara.</summary>
    private static JobAnalysis AnalisisCopias(int cantidad, bool color, PaperSize tamanoPapel, bool duplex)
    {
        var (ancho, alto, nombre) = QuoteCalculator.Dimensions(tamanoPapel);
        var ajustes = new JobSettings { Color = color, Duplex = duplex, MediaWidthMm = ancho, MediaHeightMm = alto, MediaSizeName = nombre };
        var caras = duplex ? cantidad * 2 : cantidad;
        var pagina = PageCoverage.Estimated(Area(ancho, alto), color, new AnalysisOptions().FallbackCoverage);
        return new JobAnalysis(ajustes, Enumerable.Repeat(pagina, caras).ToList(), AnalysisLevel.Estimated, null, null, TimeSpan.Zero);
    }

    /// <summary>El área imprimible (pulgadas²) de un papel, con 3 mm de orilla, como al cotizar.</summary>
    private static double Area(double anchoMm, double altoMm) => Math.Max(0, anchoMm - 6) * Math.Max(0, altoMm - 6) / (25.4 * 25.4);

    /// <summary>
    /// Copias cobradas en el mostrador: quedan como un trabajo más, por cobrar, para la línea "Impresiones", de la impresora en cuyo panel
    /// se hicieron (cuentan contra su contador).
    /// <para>
    /// Si en esa impresora hay una tarjeta «Copias o celular» por cobrar (2026-11-08), sus caras se toman de ella primero (la tarjeta se
    /// encoge o se quita): son las mismas caras, y no se cobran dos veces.
    /// </para>
    /// </summary>
    public async Task<TrabajoImpresion> RegistrarCopiasAsync(SolicitudCopias s, CancellationToken ct = default)
    {
        if (await Trabajos.FindAsync([s.Id], ct) is { } existente)
            return existente;
        var trabajo = await NuevasCopiasAsync(s, ct);
        await db.SaveChangesAsync(ct);
        await new TarjetasDelContador(db, pos).ConsumirAsync(trabajo, ct: ct);
        return trabajo;
    }

    /// <summary>Las copias, en el contexto y sin guardar (también las que salen al partir una tarjeta «Copias o celular»).</summary>
    internal async Task<TrabajoImpresion> NuevasCopiasAsync(SolicitudCopias s, CancellationToken ct = default)
    {
        if (s.CobradoCentavos < 0)
            throw new ArgumentException("Lo cobrado no puede ser negativo.");
        var caja = await pos.CajaAsync(s.CajaId, ct) ?? throw new InvalidOperationException("La caja no existe.");
        var (impresora, _) = await new ServicioImpresora(db, pos).ParaElTrabajoAsync(caja.SucursalId, s.Impresora, ct);
        var (costo, descripcion) = await CalcularCopiasAsync(caja.SucursalId, s.Cantidad, s.Color, s.Tamano, s.Duplex, impresora.Numero, ct);
        var sugerido = Centavos(costo.Price);
        var cobrado = s.CobradoCentavos ?? sugerido;
        var ahora = Ahora;
        var trabajo = new TrabajoImpresion
        {
            Id = s.Id, SucursalId = caja.SucursalId, ImpresoraId = impresora.Id, CajaId = caja.Id, AtendioId = s.AtendioId, Tipo = TipoTrabajoImpresion.Copia,
            Pc = caja.Nombre, Cola = "Copias en la impresora", Documento = descripcion, ImpresoUtc = ahora, EnviadoUtc = ahora,
            Estado = EstadoTrabajo.Impreso,
            Paginas = s.Cantidad, Copias = 1, Caras = costo.Sides, CarasColor = costo.ColorSides, Hojas = costo.Sheets, Color = s.Color, Duplex = s.Duplex,
            Tamano = costo.PaperSize.ToString(), TipoPapel = costo.MediaName, Calidad = "Standard", Medido = false,
            Nota = string.IsNullOrWhiteSpace(s.Nota) ? null : s.Nota.Trim(),
            CostoTintaCentavos = Centavos(costo.InkCost), CostoPapelCentavos = Centavos(costo.PaperCost),
            CostoOtrosCentavos = Centavos(costo.MaintenanceCost + costo.PowerCost + costo.ExtrasCost + costo.DepreciationCost),
            CostoCentavos = Centavos(costo.Total), MargenPorcentaje = costo.MarginPercent, PrecioCentavos = cobrado,
            PrecioCompletoCentavos = cobrado == sugerido ? null : sugerido,
            DetalleJson = JsonSerializer.Serialize(new { s.Cantidad, s.Color, s.Tamano, s.Duplex, Margen = costo.MarginTier }, CostSettings.Json),
            TintaC = costo.InkC, TintaM = costo.InkM, TintaY = costo.InkY, TintaK = costo.InkK,
            Cobro = EstadoCobroImpresion.PorCobrar,
        };
        Trabajos.Add(trabajo);
        return trabajo;
    }

    // ── Lo que pasó en el día y contra el contador ───────────────────────────

    public async Task<List<TrabajoImpresion>> DelDiaAsync(Guid sucursalId, DateOnly fecha, CancellationToken ct = default)
    {
        var desde = HoraMexico.AUtc(fecha.ToDateTime(TimeOnly.MinValue));
        var hasta = HoraMexico.AUtc(fecha.AddDays(1).ToDateTime(TimeOnly.MinValue));
        return await Trabajos.AsNoTracking()
            .Where(t => t.SucursalId == sucursalId && t.ImpresoUtc >= desde && t.ImpresoUtc < hasta)
            .OrderByDescending(t => t.ImpresoUtc).ToListAsync(ct);
    }

    /// <summary>Caras registradas en la sucursal entre dos momentos, de todas sus impresoras.</summary>
    public RegisteredSides CarasRegistradas(Guid sucursalId, DateTime desdeUtc, DateTime hastaUtc) =>
        CarasRegistradas(Trabajos.AsNoTracking().Where(t => t.SucursalId == sucursalId), desdeUtc, hastaUtc);

    /// <summary>
    /// Caras registradas entre dos lecturas del contador de una impresora (<paramref name="deLaImpresora"/>: lo que salió de ella,
    /// <see cref="ServicioImpresora.TrabajosDe"/>): impresiones de las PC (las que salieron) y copias cobradas en su panel.
    /// </summary>
    public RegisteredSides CarasRegistradas(IQueryable<TrabajoImpresion> deLaImpresora, DateTime desdeUtc, DateTime hastaUtc)
    {
        var trabajos = deLaImpresora
            .Where(t => t.ImpresoUtc > desdeUtc && t.ImpresoUtc <= hastaUtc)
            .Select(t => new { t.Tipo, t.Caras, t.CarasColor, t.CarasContadas, t.Estado }).ToList();
        int Salieron(int caras, int? contadas, EstadoTrabajo estado) => contadas ?? (estado == EstadoTrabajo.Impreso ? caras : 0);
        var impresas = trabajos.Where(t => t.Tipo == TipoTrabajoImpresion.Impresion).ToList();
        var copias = trabajos.Where(t => t.Tipo == TipoTrabajoImpresion.Copia).ToList();
        return new RegisteredSides(
            impresas.Sum(t => Salieron(t.Caras, t.CarasContadas, t.Estado)), impresas.Sum(t => Math.Min(t.CarasColor, Salieron(t.Caras, t.CarasContadas, t.Estado))),
            copias.Sum(t => t.Caras), copias.Sum(t => t.CarasColor));
    }

    public static CostoImpresionDto Costo(TrabajoImpresion t) =>
        new(t.CostoTintaCentavos, t.CostoPapelCentavos, t.CostoOtrosCentavos, t.CostoCentavos, t.MargenPorcentaje, Margen(t.DetalleJson));

    internal static CostoImpresionDto Costo(CostBreakdown c) =>
        new(Centavos(c.InkCost), Centavos(c.PaperCost), Centavos(c.MaintenanceCost + c.PowerCost + c.ExtrasCost + c.DepreciationCost),
            Centavos(c.Total), c.MarginPercent, c.MarginTier);

    /// <summary>
    /// El desglose de una impresión (→ en F2, 2026-12-02), como el de Control Print: con qué salió y, con <paramref name="conCosto"/>, del costo
    /// al precio renglón por renglón. Lo guardado manda: cada grupo (tinta, papel, lo demás) suma lo que se guardó al imprimirla (o al cambiarle
    /// el papel, o al cobrar solo lo que salió); el cálculo con los costos de hoy solo lo reparte entre sus renglones (cada tinta; la caja de
    /// mantenimiento, la luz, los extras y la depreciación), en centavos y con lo que sobra del redondeo en el mayor, para que sumen exacto
    /// (revisión del PR #311). Si no se puede volver a calcular (una tarjeta del contador, un detalle que no se lee), van los tres grupos.
    /// Vacío si la impresión no existe. No lee la miniatura.
    /// </summary>
    public async Task<DesgloseImpresionDto?> DesgloseAsync(Guid trabajoId, bool conCosto, CancellationToken ct = default)
    {
        var t = await Trabajos.AsNoTracking().Where(x => x.Id == trabajoId).Select(x => new ParaDesglose(
                x.SucursalId, x.ImpresoraId, x.Tipo, x.DetalleJson, x.Medido, x.Paginas, x.Color, x.Duplex, x.Tamano, x.Hojas, x.Caras, x.CarasContadas,
                x.Calidad, x.PapelProducto, x.TipoPapel, x.TintaC, x.TintaM, x.TintaY, x.TintaK, x.CostoTintaCentavos, x.CostoPapelCentavos,
                x.CostoOtrosCentavos, x.CostoCentavos, x.PrecioCentavos, x.MargenPorcentaje, x.PrecioAntesDelCambioCentavos != null, x.ServicioId != null,
                x.CobraLoCotizado, x.PrecioCompletoCentavos != null))
            .FirstOrDefaultAsync(ct);
        if (t is null)
            return null;
        var hojas = t.Hojas > 0 ? t.Hojas : t.Caras;
        var esContador = t.Tipo == TipoTrabajoImpresion.Contador;
        List<string> ajustes = [];
        if (!esContador && Calidades.FirstOrDefault(c => c.Clave == t.Calidad) is { } calidad)
            ajustes.Add($"Calidad {calidad.Nombre.ToLowerInvariant()}");
        if (!string.IsNullOrWhiteSpace(t.PapelProducto))
            ajustes.Add(t.PapelProducto);
        else if (!string.IsNullOrWhiteSpace(t.TipoPapel))
            ajustes.Add(t.TipoPapel);
        if (!string.IsNullOrWhiteSpace(t.Tamano))
            ajustes.Add(t.Tamano);
        if (t.Duplex)
            ajustes.Add("Dúplex");
        if (hojas > 0)
            ajustes.Add($"{hojas} {(hojas == 1 ? "hoja" : "hojas")}");
        var medicion = t.Tipo switch
        {
            TipoTrabajoImpresion.Copia => "Copias del panel: tinta típica en cada cara",
            TipoTrabajoImpresion.Contador => "Lo contó la impresora: carta, papel normal y tinta estimada",
            _ when t.Medido => "Cobertura medida página por página",
            _ => "Estimado por número de páginas",
        };
        if (!conCosto)
            return new DesgloseImpresionDto(string.Join(" · ", ajustes), medicion, [], []);

        CostBreakdown? c = null;
        string? poster = null;
        if (AnalisisGuardado(t.Tipo, t.DetalleJson, t.Medido, t.Paginas, t.Color, t.Duplex, t.Tamano) is { } analisis)
        {
            c = CostCalculator.Calculate(analisis, await CostosDelTrabajoAsync(t.ImpresoraId, t.SucursalId, ct));
            poster = DelPoster(analisis);
        }
        var renglones = new List<RenglonDesgloseDto>();
        // Reparte lo guardado de un grupo entre sus renglones, en proporción a lo que da el cálculo de hoy: en centavos, y lo que sobra del
        // redondeo va al mayor.
        void Grupo(long guardado, string nombreSolo, params (string Nombre, string Detalle, decimal Hoy)[] partes)
        {
            var conHoy = partes.Where(p => p.Hoy > 0).ToList();
            var hoy = conHoy.Sum(p => p.Hoy);
            if (hoy <= 0)
            {
                if (guardado != 0)
                    renglones.Add(new(nombreSolo, "", guardado / 100m));
                return;
            }
            var centavos = conHoy.Select(p => (long)Math.Round(guardado * p.Hoy / hoy, MidpointRounding.AwayFromZero)).ToArray();
            var mayor = conHoy.FindIndex(p => p.Hoy == conHoy.Max(x => x.Hoy));
            centavos[mayor] += guardado - centavos.Sum();
            // Lo de menos de un centavo (la luz de un trabajo corto) no va: saldría «$0.00» (seguimiento del #311).
            renglones.AddRange(conHoy.Select((p, k) => new RenglonDesgloseDto(p.Nombre, p.Detalle, centavos[k] / 100m)).Where(r => r.Pesos != 0));
        }
        static string In2(double v, double cal) =>
            v <= 0 ? "" : $"{v:0.##} in²" + (Math.Abs(cal - 1) >= 0.005 ? $" · calibración ×{cal:0.00}" : "");
        Grupo(t.CostoTintaCentavos, "Tinta",
            ("Tinta cian", In2(t.TintaC, c?.CalC ?? 1), c?.InkCostC ?? 0), ("Tinta magenta", In2(t.TintaM, c?.CalM ?? 1), c?.InkCostM ?? 0),
            ("Tinta amarilla", In2(t.TintaY, c?.CalY ?? 1), c?.InkCostY ?? 0), ("Tinta negra", In2(t.TintaK, c?.CalK ?? 1), c?.InkCostK ?? 0));
        var papel = $"{hojas} {(hojas == 1 ? "hoja" : "hojas")}" + (t.Tamano is { Length: > 0 } tamano ? $" {tamano.ToLowerInvariant()}" : "")
            + (t.PapelProducto is { Length: > 0 } producto ? $" · {producto}" : "");
        renglones.Add(new("Papel", hojas > 0 ? papel : "", t.CostoPapelCentavos / 100m));
        // Con «solo lo que salió», lo demás va por las caras que contó la impresora (revisión del PR #311).
        var salieron = t.SoloLoQueSalio && t.CarasContadas is { } contadas ? contadas : t.Caras;
        var caras = $"{salieron} {(salieron == 1 ? "cara" : "caras")}";
        Grupo(t.CostoOtrosCentavos, "Lo demás (mantenimiento, luz, depreciación)",
            ("Caja de mantenimiento", caras, c?.MaintenanceCost ?? 0), ("Luz", "", c?.PowerCost ?? 0), ("Extras", "", c?.ExtrasCost ?? 0),
            ("Depreciación de la impresora", caras, c?.DepreciationCost ?? 0));
        // Tinta, papel y lo demás se guardaron redondeados cada uno, y el costo aparte: lo que les falte para el costo (un centavo) va en el
        // renglón mayor, para que sumen exacto (revisión del PR #311).
        if (renglones.Count > 0 && t.CostoCentavos - (long)Math.Round(renglones.Sum(r => r.Pesos) * 100) is var falta and not 0)
        {
            var mayor = renglones.FindIndex(r => r.Pesos == renglones.Max(x => x.Pesos));
            renglones[mayor] = renglones[mayor] with { Pesos = renglones[mayor].Pesos + falta / 100m };
        }
        renglones.Add(new("Costo", c is null ? "" : $"factor de tinta {c.InkFactor:0.00}", t.CostoCentavos / 100m, true));
        var calculado = c is not null && Centavos(c.Price) == t.PrecioCentavos;
        var precio = t switch
        {
            { PrecioCambiado: true } => "cambiado a mano",
            { ConServicio: true } => "su parte del servicio",
            { CobraLoCotizado: true } => "lo cotizado",
            { SoloLoQueSalio: true } => "solo lo que salió",
            _ when calculado => c!.MinimumPerPage ? "mínimo por página" : c.MinimumApplied ? "cobro mínimo" : "redondeado",
            _ => "",
        };
        // El margen solo si el precio salió de él (revisión del PR #311): a mano, por un servicio, lo cotizado o un mínimo, no.
        var conSuMargen = t is { PrecioCambiado: false, ConServicio: false, CobraLoCotizado: false }
            && !(calculado && (c!.MinimumApplied || c.MinimumPerPage));
        renglones.Add(new("Ganancia", conSuMargen ? Margen(t.DetalleJson) ?? $"{t.MargenPorcentaje:0.#} %" : "",
            (t.PrecioCentavos - t.CostoCentavos) / 100m));
        renglones.Add(new("Precio", precio, t.PrecioCentavos / 100m, true));
        return new DesgloseImpresionDto(string.Join(" · ", ajustes), medicion, renglones, c?.Warnings ?? [], ConCostosDeHoy: c is not null, poster);
    }

    /// <summary>
    /// Con póster, cuánta tinta lleva cada hoja (P3-a, 2026-12-07; <see cref="PosterGrid.Texto"/>): solo si todas sus páginas traen sus hojas
    /// (un agente de antes o una página estimada no las traen). Solo se ve; el precio sigue saliendo del promedio de cada página.
    /// </summary>
    internal static string? DelPoster(JobAnalysis analisis)
    {
        int poster = analisis.Settings.PosterSheets;
        if (poster < 2 || analisis.Pages.Any(p => p.Sheets?.Count != poster))
            return null;
        return PosterGrid.Texto(poster, [.. analisis.Pages.SelectMany(p => p.Sheets!)], analisis.Settings.Color);
    }

    /// <summary>Lo que lee el desglose de una impresión (sin su miniatura).</summary>
    private sealed record ParaDesglose(Guid SucursalId, Guid? ImpresoraId, TipoTrabajoImpresion Tipo, string DetalleJson, bool Medido, int Paginas,
        bool Color, bool Duplex, string Tamano, int Hojas, int Caras, int? CarasContadas, string Calidad, string? PapelProducto, string TipoPapel,
        double TintaC, double TintaM, double TintaY, double TintaK, long CostoTintaCentavos, long CostoPapelCentavos, long CostoOtrosCentavos,
        long CostoCentavos, long PrecioCentavos, decimal MargenPorcentaje, bool PrecioCambiado, bool ConServicio, bool CobraLoCotizado,
        bool SoloLoQueSalio);

    /// <summary>De dónde salió el margen de un trabajo («curva: …», «mayoreo: …»; 2026-11-08), guardado con su detalle; vacío en los de antes.</summary>
    internal static string? Margen(string? detalleJson)
    {
        if (detalleJson is null || !detalleJson.Contains("\"Margen\"", StringComparison.Ordinal))
            return null;
        try
        {
            using var detalle = JsonDocument.Parse(detalleJson);
            return detalle.RootElement.TryGetProperty("Margen", out var margen) && margen.ValueKind == JsonValueKind.String ? margen.GetString() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    internal static PaperSize Tamano(string tamano) =>
        Enum.TryParse<PaperSize>(tamano, ignoreCase: true, out var t) && QuoteCalculator.Sizes.Contains(t)
            ? t
            : throw new ArgumentException("Elige el tamaño del papel: carta, oficio o A4.");

    internal static long Centavos(decimal pesos) => (long)Math.Round(pesos * 100, MidpointRounding.AwayFromZero);
}
