using System.Globalization;
using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Impresiones;
using PapeleriaPos.Impresiones.Contratos;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Control;
using PapeleriaPos.Nucleo.Reportes;
using PapeleriaPos.Nucleo.Ventas;

namespace PapeleriaPos.Datos;

/// <summary>
/// Reportes › Impresiones por período (2026-11-20): lo que se imprimió en la sucursal de un día a otro y cómo quedó su cobro, por
/// día, por quien atendía, por PC, por impresora y por tipo (de las PC, copias del panel, «Copias o celular» del contador); las no
/// vendidas por motivo y las hojas que faltaron. Es lo que daba el reporte de Control Print (ventas, costo y ganancia por periodo,
/// usuario y PC, y las no vendidas), y era lo que se perdía al quitarlo (docs/impresion.md, «Los hitos, en orden»). Solo lee.
/// <para>
/// Para quien tiene «Ver reportes de ventas» en «Puede», como los reportes de ventas; el costo, la utilidad y la pérdida, solo con
/// «Ver costos, utilidad y margen». Cuenta por el día en que se imprimió (no en el que se cobró): una impresión de ayer cobrada hoy
/// es de ayer, y lo que sigue por cobrar se ve en el día en que salió. La utilidad es lo cobrado menos el costo de lo cobrado; lo
/// que se perdió es el costo de las no vendidas.
/// </para>
/// <para>
/// Una tienda imprime unos 1,800 trabajos al mes (Control Print, 2026-11-20): se leen solo las columnas que hacen falta (nunca la
/// miniatura ni el detalle) y se suman aquí. Hasta tres años a la vez, como las ventas por período.
/// </para>
/// </summary>
public sealed class ReporteImpresionesPorPeriodo(PosDbContext db)
{
    /// <summary>Lo más que lleva la hoja de cada impresión del Excel; los totales siempre van completos.</summary>
    public const int MaximoTrabajosEnExcel = 60_000;

    public const string SinSesion = "Sin sesión";

    /// <summary>
    /// Lo que se imprimió de <paramref name="desde"/> a <paramref name="hasta"/> (vacíos: hoy; el último, si pasa de hoy, llega hasta
    /// hoy), visto desde <paramref name="cajaId"/> por <paramref name="usuarioId"/>. Con <paramref name="conTrabajos"/>, también
    /// cada impresión (para el Excel).
    /// </summary>
    /// <param name="piloto">El piloto con eleventa: solo se dice (lo de la principal sigue en Control Print).</param>
    /// <param name="porMonto">
    /// Para la bitácora de copias: los productos con que se cobran las impresiones y las copias por monto (en el piloto, IMP y COP). Solo se piden
    /// si la sucursal tiene el rastreo de copias encendido.
    /// </param>
    public async Task<ImpresionesPorPeriodoDto> ArmarAsync(
        Guid cajaId, Guid usuarioId, DateOnly? desde, DateOnly? hasta, bool piloto = false, bool conTrabajos = false, CancellationToken ct = default,
        Func<CancellationToken, Task<IReadOnlyCollection<Guid>>>? porMonto = null)
    {
        var caja = await db.Cajas.AsNoTracking().SingleOrDefaultAsync(c => c.Id == cajaId, ct) ?? throw new InvalidOperationException("La caja no existe.");
        var sucursal = caja.SucursalId;
        var control = new ServicioControl(db);
        // Consultar no se autoriza: «Puede», o no se ve (también dice si quien entró sigue activo).
        await control.ExigirParaVerAsync(usuarioId, sucursal, AccionControlada.VerReportes, ct);
        var veCosto = await control.PuedeAsync(usuarioId, AccionControlada.VerUtilidad, ct);
        var hoy = DateOnly.FromDateTime(HoraMexico.ALocal(db.Reloj.GetUtcNow().UtcDateTime));
        var (primero, ultimo) = Dias(desde, hasta, hoy);
        var desdeUtc = HoraMexico.AUtc(primero.ToDateTime(TimeOnly.MinValue));
        var hastaUtc = HoraMexico.AUtc(ultimo.AddDays(1).ToDateTime(TimeOnly.MinValue));

        return await ReportesDeVentas.EnUnMismoMomentoAsync(db, async () =>
        {
            var trabajos = await db.Set<TrabajoImpresion>().AsNoTracking()
                .Where(t => t.SucursalId == sucursal && t.ImpresoUtc >= desdeUtc && t.ImpresoUtc < hastaUtc)
                .OrderBy(t => t.ImpresoUtc)
                .Select(t => new Leido(t.Id, t.ImpresoUtc, t.Tipo, t.Documento, t.Pc, t.ImpresoraId, t.AtendioId, t.Paginas, t.Copias, t.Caras,
                    t.CarasColor, t.Hojas, t.CarasContadas, t.Tamano, t.PapelProducto ?? t.TipoPapel, t.Cobro, t.MotivoNoVendida, t.PrecioCentavos, t.PrecioCompletoCentavos,
                    t.CostoCentavos, t.ServicioId, t.PrecioSinServicioCentavos, t.PrecioAntesDelCambioCentavos, t.PrecioCambiadoPorId, t.PrecioCambiadoUtc,
                    t.NotaDelPrecio, t.NumeroDelDia))
                .ToListAsync(ct);
            if (conTrabajos && trabajos.Count > MaximoTrabajosEnExcel)
                throw new ArgumentException(
                    $"Son {trabajos.Count.ToString("N0", CultureInfo.GetCultureInfo("es-MX"))} impresiones, y el Excel lleva hasta "
                    + $"{MaximoTrabajosEnExcel.ToString("N0", CultureInfo.GetCultureInfo("es-MX"))}: elige menos días.");
            var atendio = await NombresAsync(trabajos, ct);
            var impresora = await ImpresorasAsync(sucursal, ct);
            string Quien(Leido t) => t.AtendioId is { } a ? atendio.GetValueOrDefault(a) ?? SinSesion : SinSesion;

            var dias = trabajos.GroupBy(t => DateOnly.FromDateTime(HoraMexico.ALocal(t.ImpresoUtc))).OrderBy(g => g.Key)
                .Select(g => Sumar(null, g.Key, g, veCosto)).ToList();
            var noVendidas = trabajos.Where(t => t.Cobro == EstadoCobroImpresion.NoVendida)
                .GroupBy(t => t.Motivo ?? MotivoNoVendida.Otro).OrderBy(g => g.Key)
                .Select(g => new NoVendidasPorMotivoDto(g.Key, g.Count(), g.Sum(t => t.Caras), g.Sum(t => t.PrecioCentavos),
                    veCosto ? g.Sum(t => t.CostoCentavos) : null))
                .ToList();
            // Solo lo que salió de una PC: en la tarjeta del contador, sus caras contadas son las que se le cuentan, no una falta.
            var faltaron = trabajos.Where(t => t.Tipo == TipoTrabajoImpresion.Impresion && t.CarasContadas is { } c && c < t.Caras)
                .Select(t => new HojasQueFaltaronDto(t.Id, HoraMexico.ALocal(t.ImpresoUtc), t.Documento, t.Pc, impresora(t.ImpresoraId), Quien(t), t.Caras,
                    t.CarasContadas!.Value, t.Cobro, t.PrecioCompletoCentavos is not null, t.PrecioCentavos, t.NumeroDelDia))
                .ToList();
            var detalle = conTrabajos
                ? trabajos.Select(t => new TrabajoDelPeriodoDto(t.Id, HoraMexico.ALocal(t.ImpresoUtc), t.Tipo, t.Documento, t.Pc, impresora(t.ImpresoraId),
                    Quien(t), t.Paginas, t.Copias, t.Caras, t.CarasColor, t.Hojas, t.CarasContadas, t.Tamano, t.TipoPapel, t.Cobro, t.Motivo,
                    t.PrecioCentavos, veCosto ? t.CostoCentavos : null, t.NumeroDelDia)).ToList()
                : [];
            var (servicios, porTipo) = await ServiciosAsync(trabajos, Quien, veCosto, ct);
            var reconocidos = await ReconocidosAsync(sucursal, desdeUtc, hastaUtc, trabajos, veCosto, ct);
            // Los precios cambiados a mano (2026-11-29), con quién los cambió.
            var cambiados = trabajos.Where(t => t.PrecioAntes is not null)
                .Select(t => new PrecioCambiadoDelPeriodoDto(t.Id, HoraMexico.ALocal(t.ImpresoUtc), t.Documento, t.Pc, Quien(t),
                    t.CambioId is { } c ? atendio.GetValueOrDefault(c) : null, t.CambioUtc is { } u ? HoraMexico.ALocal(u) : null, t.PrecioAntes!.Value,
                    t.PrecioCentavos, t.NotaDelPrecio, t.Cobro, t.NumeroDelDia))
                .ToList();
            var bitacora = await new BitacoraDeCopiasDelPeriodo(db).ArmarAsync(sucursal, desdeUtc, hastaUtc, porMonto, ct);
            var totales = Sumar(null, null, trabajos, veCosto);
            var cuadre = await CuadreAsync(sucursal, desdeUtc, hastaUtc, totales, ct);
            return new ImpresionesPorPeriodoDto(primero, ultimo, hoy, veCosto, piloto, totales, dias,
                Grupos(trabajos, Quien, veCosto), Grupos(trabajos, t => t.Pc, veCosto),
                Grupos(trabajos, t => impresora(t.ImpresoraId) ?? "—", veCosto),
                trabajos.GroupBy(t => t.Tipo).OrderBy(g => g.Key).Select(g => Sumar(TextosDeImpresionesPorPeriodo.Tipo(g.Key), null, g, veCosto)).ToList(),
                noVendidas, faltaron, detalle, servicios, porTipo, reconocidos, cambiados, bitacora, cuadre);
        }, ct);
    }

    /// <summary>
    /// Del «Cobrado» de estos días (por el día en que se imprimió, <paramref name="totales"/>) al «Impresiones» del corte de esos días (auditoría 2,
    /// A8-07): las ventas que cuenta el corte (pagadas, no canceladas, por el día en que se cobraron), sus renglones «Impresiones» y «Copias», y
    /// lo que dicen sus impresiones. Cada diferencia por diseño va en su paso; lo que queda, por venta, es para revisar.
    /// </summary>
    private async Task<CuadreConElCorteDto> CuadreAsync(Guid sucursal, DateTime desdeUtc, DateTime hastaUtc, ResumenImpresionesDto totales,
        CancellationToken ct)
    {
        var ventas = db.Ventas.Where(v => v.SucursalId == sucursal && v.Estado == EstadoVenta.Pagada && v.PagadaUtc >= desdeUtc && v.PagadaUtc < hastaUtc)
            .Select(v => v.Id);
        // Los renglones de impresiones (los que suma el corte) y los de los servicios con su producto.
        var lineas = await db.VentasLineas.AsNoTracking().Where(l => ventas.Contains(l.VentaId) && (l.EsImpresiones || l.ServicioDeImpresiones != null))
            .Select(l => new { l.Id, l.VentaId, l.EsImpresiones, l.ServicioDeImpresiones, l.ImporteCentavos }).ToListAsync(ct);
        var deImpresiones = lineas.Where(l => l.EsImpresiones).ToList();
        var idsDeImpresiones = deImpresiones.Select(l => l.Id).ToList();
        // Lo devuelto de esos renglones, cuando sea (sus impresiones volvieron a estar por cobrar).
        var devueltos = idsDeImpresiones.Count == 0 ? []
            : await db.DevolucionesLineas.AsNoTracking().Where(d => idsDeImpresiones.Contains(d.VentaLineaId))
                .Select(d => new { d.VentaLineaId, d.ImporteCentavos }).ToListAsync(ct);
        var ventaDeLaLinea = deImpresiones.ToDictionary(l => l.Id, l => l.VentaId);
        // Las impresiones cobradas en esas ventas, y lo de Control Print que sigue cobrado en ellas.
        var cobradas = await db.Set<TrabajoImpresion>().AsNoTracking()
            .Where(t => t.SucursalId == sucursal && t.Cobro == EstadoCobroImpresion.Cobrada && t.VentaId != null && ventas.Contains(t.VentaId.Value))
            .Select(t => new { t.ImpresoUtc, t.PrecioCentavos, t.ServicioId, VentaId = t.VentaId!.Value }).ToListAsync(ct);
        var deControlPrint = await db.Set<TrabajoControlPrintCobrado>().AsNoTracking()
            .Where(c => c.SucursalId == sucursal && c.LiberadoUtc == null && ventas.Contains(c.VentaId))
            .Select(c => new { c.VentaId, c.PrecioCentavos }).ToListAsync(ct);
        // Una impresión de un servicio va en su propio renglón si su venta lleva el renglón de ese servicio (si su producto no estaba, va en
        // «Impresiones»).
        var idsServicios = cobradas.Select(t => t.ServicioId).OfType<Guid>().Distinct().ToList();
        var claves = idsServicios.Count == 0 ? []
            : await db.Set<ServicioDeImpresion>().AsNoTracking().Where(x => idsServicios.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Clave, ct);
        var conSuRenglon = lineas.Where(l => l.ServicioDeImpresiones != null).Select(l => (l.VentaId, l.ServicioDeImpresiones!)).ToHashSet();
        bool ConSuProducto(Guid? servicio, Guid venta) => servicio is { } id && claves.TryGetValue(id, out var clave) && conSuRenglon.Contains((venta, clave));

        bool EnEstosDias(DateTime utc) => utc >= desdeUtc && utc < hastaUtc;
        var deOtroDia = cobradas.Where(t => !EnEstosDias(t.ImpresoUtc)).ToList();
        var deEstosDias = cobradas.Where(t => EnEstosDias(t.ImpresoUtc)).ToList();

        // Por venta: lo de sus renglones contra lo que dicen sus impresiones. Con todo en orden, iguales.
        var enElRenglon = deImpresiones.GroupBy(l => l.VentaId).ToDictionary(g => g.Key, g => g.Sum(l => l.ImporteCentavos));
        var dicen = new Dictionary<Guid, long>();
        void Anotar(Guid venta, long centavos) => dicen[venta] = dicen.GetValueOrDefault(venta) + centavos;
        foreach (var t in cobradas.Where(t => !ConSuProducto(t.ServicioId, t.VentaId)))
            Anotar(t.VentaId, t.PrecioCentavos);
        foreach (var c in deControlPrint)
            Anotar(c.VentaId, c.PrecioCentavos);
        foreach (var d in devueltos)
            Anotar(ventaDeLaLinea[d.VentaLineaId], d.ImporteCentavos);
        var noCuadran = enElRenglon.Keys.Union(dicen.Keys)
            .Select(v => (Venta: v, Renglon: enElRenglon.GetValueOrDefault(v), Dicen: dicen.GetValueOrDefault(v)))
            .Where(x => x.Renglon != x.Dicen).ToList();
        var porRevisar = new List<VentaQueNoCuadraDto>();
        if (noCuadran.Count > 0)
        {
            var ids = noCuadran.Select(x => x.Venta).ToList();
            var datos = await db.Ventas.AsNoTracking().Where(v => ids.Contains(v.Id)).Select(v => new { v.Id, v.Serie, v.Folio, v.PagadaUtc })
                .ToDictionaryAsync(v => v.Id, ct);
            porRevisar = [.. noCuadran.OrderBy(x => datos[x.Venta].PagadaUtc).Take(CuadreConElCorteDto.MaximoPorRevisar)
                .Select(x => new VentaQueNoCuadraDto(x.Venta, Folios.Texto(datos[x.Venta].Serie, datos[x.Venta].Folio) ?? "",
                    HoraMexico.ALocal(datos[x.Venta].PagadaUtc ?? desdeUtc), x.Renglon, x.Dicen))];
        }

        return new CuadreConElCorteDto(totales.CobradoCentavos,
            totales.CobradoCentavos - deEstosDias.Sum(t => t.PrecioCentavos), totales.Cobradas - deEstosDias.Count,
            deOtroDia.Sum(t => t.PrecioCentavos), deOtroDia.Count,
            cobradas.Sum(t => t.PrecioCentavos), cobradas.Where(t => ConSuProducto(t.ServicioId, t.VentaId)).Sum(t => t.PrecioCentavos),
            deControlPrint.Sum(c => c.PrecioCentavos), devueltos.Sum(d => d.ImporteCentavos), deImpresiones.Sum(l => l.ImporteCentavos), porRevisar);
    }

    public const string DelPos = "POS";
    public const string DeControlPrint = "Control Print";

    /// <summary>
    /// Los servicios marcados en F2 cuyas impresiones salieron esos días (2026-11-28), y cuántos de cada tipo. Un servicio con impresiones de
    /// dos días cuenta en el de la primera.
    /// </summary>
    private async Task<(List<ServicioDelPeriodoDto>, List<ServiciosPorTipoDto>)> ServiciosAsync(List<Leido> trabajos, Func<Leido, string> quien, bool veCosto,
        CancellationToken ct)
    {
        var deServicio = trabajos.Where(t => t.ServicioId != null).GroupBy(t => t.ServicioId!.Value).ToDictionary(g => g.Key, g => g.ToList());
        if (deServicio.Count == 0)
            return ([], []);
        var ids = deServicio.Keys.ToList();
        var marcados = await db.Set<ServicioDeImpresion>().AsNoTracking().Where(x => ids.Contains(x.Id)).ToListAsync(ct);
        var lista = marcados.Select(x =>
        {
            var suyas = deServicio[x.Id].OrderBy(t => t.ImpresoUtc).ToList();
            return new ServicioDelPeriodoDto(x.Id, HoraMexico.ALocal(x.MarcadoUtc), HoraMexico.ALocal(suyas[0].ImpresoUtc), x.Nombre, x.Nota,
                x.Sugerido is { } s ? ServiciosReconocidos.PorClave(s)?.Nombre ?? s : null, suyas.Count, suyas.Sum(t => t.Paginas), suyas.Sum(t => t.Caras),
                suyas.Sum(t => t.CarasColor), x.CobradoCentavos, x.PrecioImpresionCentavos, veCosto ? suyas.Sum(t => t.CostoCentavos) : null,
                string.Join(" · ", suyas.Select(t => t.Documento)), string.Join(", ", suyas.Select(t => t.Pc).Distinct()), quien(suyas[0]), suyas[0].Cobro);
        }).OrderBy(x => x.ImpresoLocal).ToList();
        var porTipo = lista.GroupBy(x => x.Servicio)
            .Select(g => new ServiciosPorTipoDto(g.Key, g.Count(), g.Sum(x => x.Impresiones), g.Sum(x => x.Caras), g.Sum(x => x.CobradoCentavos),
                g.Sum(x => x.PrecioImpresionCentavos), veCosto ? g.Sum(x => x.CostoCentavos ?? 0) : null))
            .OrderByDescending(x => x.CobradoCentavos).ThenBy(x => x.Servicio, StringComparer.CurrentCulture).ToList();
        return (lista, porTipo);
    }

    /// <summary>
    /// Lo que se reconoce por el nombre esos días, marcado o no (2026-11-28): lo del POS y lo del historial de Control Print, cada uno aparte (en
    /// los días en que los dos miraban la misma cola, una impresión puede estar en los dos).
    /// </summary>
    private async Task<List<ReconocidosPorTipoDto>> ReconocidosAsync(Guid sucursal, DateTime desdeUtc, DateTime hastaUtc, List<Leido> trabajos, bool veCosto,
        CancellationToken ct)
    {
        var delPos = trabajos.Where(t => t.Tipo == TipoTrabajoImpresion.Impresion)
            .Select(t => (Servicio: ServiciosReconocidos.De(t.Documento, t.Caras), t.Caras, Precio: t.PrecioSinServicioCentavos ?? t.PrecioCentavos,
                Costo: t.CostoCentavos, Marcado: t.ServicioId != null))
            .Where(x => x.Servicio is not null).ToList();
        var historial = await db.Set<TrabajoHistorialControlPrint>().AsNoTracking()
            .Where(h => h.SucursalId == sucursal && h.DetectadoUtc >= desdeUtc && h.DetectadoUtc < hastaUtc && h.Estado != "Cancelado")
            .Select(h => new { h.Documento, h.Caras, h.PrecioCentavos, h.CostoCentavos }).ToListAsync(ct);
        var deControlPrint = historial.Select(h => (Servicio: ServiciosReconocidos.De(h.Documento, h.Caras), h.Caras, Precio: h.PrecioCentavos,
                Costo: h.CostoCentavos, Marcado: false))
            .Where(x => x.Servicio is not null).ToList();
        return
        [
            .. new[] { (Origen: DelPos, Lista: delPos), (Origen: DeControlPrint, Lista: deControlPrint) }
                .SelectMany(o => o.Lista.GroupBy(x => x.Servicio!).Select(g => new ReconocidosPorTipoDto(g.Key.Nombre, o.Origen, g.Count(), g.Sum(x => x.Caras),
                    g.Sum(x => x.Precio), veCosto ? g.Sum(x => x.Costo) : null, g.Count(x => x.Marcado))))
                .OrderBy(r => r.Origen == DelPos ? 0 : 1).ThenByDescending(r => r.Trabajos),
        ];
    }

    /// <summary>Los días que se piden, revisados como en las ventas por período (los mismos avisos).</summary>
    private static (DateOnly Primero, DateOnly Ultimo) Dias(DateOnly? desde, DateOnly? hasta, DateOnly hoy)
    {
        var primero = desde ?? hasta ?? hoy;
        var ultimo = hasta ?? (desde is null ? hoy : primero);
        if (primero > hoy)
            throw new ArgumentException(ReporteVentasPorPeriodo.TodaviaNoLlega);
        if (ultimo < primero)
            throw new ArgumentException(ReporteVentasPorPeriodo.AlReves);
        if (ultimo > hoy)
            ultimo = hoy;
        if (primero < DiasDeVentas.PrimerDia)
            throw new ArgumentException(ReporteVentasPorPeriodo.AntesDelPrimerDia);
        if (ultimo > DiasDeVentas.UltimoQueCabe(primero))
            throw new ArgumentException(ReporteVentasPorPeriodo.MasDeTresAnios);
        return (primero, ultimo);
    }

    /// <summary>Un grupo por cada nombre, del que más cobró al que menos (y por nombre si empatan).</summary>
    private static List<ResumenImpresionesDto> Grupos(List<Leido> trabajos, Func<Leido, string> nombre, bool veCosto) =>
        trabajos.GroupBy(nombre).Select(g => Sumar(g.Key, null, g, veCosto))
            .OrderByDescending(r => r.CobradoCentavos).ThenByDescending(r => r.Trabajos).ThenBy(r => r.Nombre, StringComparer.CurrentCulture).ToList();

    private static ResumenImpresionesDto Sumar(string? nombre, DateOnly? fecha, IEnumerable<Leido> grupo, bool veCosto)
    {
        int trabajos = 0, caras = 0, color = 0, hojas = 0, cobradas = 0, porCobrar = 0, noVendidas = 0, enTramite = 0;
        long cobrado = 0, pendiente = 0, dejado = 0, costo = 0, costoCobrado = 0, perdida = 0;
        foreach (var t in grupo)
        {
            (trabajos, caras, color, hojas, costo) = (trabajos + 1, caras + t.Caras, color + t.CarasColor, hojas + t.Hojas, costo + t.CostoCentavos);
            switch (t.Cobro)
            {
                case EstadoCobroImpresion.Cobrada:
                    (cobradas, cobrado, costoCobrado) = (cobradas + 1, cobrado + t.PrecioCentavos, costoCobrado + t.CostoCentavos);
                    break;
                case EstadoCobroImpresion.PorCobrar:
                    (porCobrar, pendiente) = (porCobrar + 1, pendiente + t.PrecioCentavos);
                    break;
                case EstadoCobroImpresion.NoVendida:
                    (noVendidas, dejado, perdida) = (noVendidas + 1, dejado + t.PrecioCentavos, perdida + t.CostoCentavos);
                    break;
                case EstadoCobroImpresion.EnTramite:
                    enTramite++;
                    break;
            }
        }
        return new ResumenImpresionesDto(nombre, fecha, trabajos, caras, color, hojas, cobradas, cobrado, porCobrar, pendiente, noVendidas, dejado,
            enTramite, veCosto ? costo : null, veCosto ? costoCobrado : null, veCosto ? perdida : null);
    }

    private async Task<Dictionary<Guid, string>> NombresAsync(List<Leido> trabajos, CancellationToken ct)
    {
        var ids = trabajos.SelectMany(t => new[] { t.AtendioId, t.CambioId }).OfType<Guid>().Distinct().ToList();
        return ids.Count == 0 ? [] : await db.Usuarios.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Nombre, ct);
    }

    /// <summary>
    /// El nombre de cada impresora de la sucursal, también las dadas de baja (lo que imprimieron sigue siendo suyo); lo de antes de varias
    /// impresoras que no se ligó es de la primera, como en el contador.
    /// </summary>
    private async Task<Func<Guid?, string?>> ImpresorasAsync(Guid sucursal, CancellationToken ct)
    {
        var impresoras = await db.Set<Impresora>().AsNoTracking().Where(i => i.SucursalId == sucursal).OrderBy(i => i.Numero)
            .Select(i => new { i.Id, i.Nombre }).ToListAsync(ct);
        var nombres = impresoras.ToDictionary(i => i.Id, i => i.Nombre);
        var primera = impresoras.FirstOrDefault()?.Nombre;
        return id => id is { } i ? nombres.GetValueOrDefault(i) ?? primera : primera;
    }

    /// <summary>Lo que se lee de cada impresión: sin la miniatura ni el detalle.</summary>
    private sealed record Leido(
        Guid Id, DateTime ImpresoUtc, TipoTrabajoImpresion Tipo, string Documento, string Pc, Guid? ImpresoraId, Guid? AtendioId, int Paginas, int Copias,
        int Caras, int CarasColor, int Hojas, int? CarasContadas, string Tamano, string TipoPapel, EstadoCobroImpresion Cobro, MotivoNoVendida? Motivo,
        long PrecioCentavos, long? PrecioCompletoCentavos, long CostoCentavos, Guid? ServicioId, long? PrecioSinServicioCentavos, long? PrecioAntes,
        Guid? CambioId, DateTime? CambioUtc, string? NotaDelPrecio, int? NumeroDelDia);
}
