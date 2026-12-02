using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Impresiones;
using PapeleriaPos.Impresiones.Contratos;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Ventas;

namespace PapeleriaPos.Datos;

/// <summary>
/// La bitácora de copias de una sucursal (docs/propuestas/cuenta-de-copias.md, paso 1; el dueño, 2026-12-01): lo que contaron sus impresoras
/// por hora (<see cref="BitacoraDeCopias"/>) al lado de lo que se cobró. Solo lee: no toca el inventario, los costos ni las tarjetas.
/// <list type="bullet">
/// <item>Copias cobradas, en piezas: las ventas de los productos que la sucursal dice que son copias
/// (<see cref="Nucleo.Configuracion.ConfiguracionSucursal.ProductosDeCopias"/>), menos lo devuelto, a la hora del cobro; y las copias de F2
/// cobradas (las registradas y las que contó la impresora), a la hora en que se registraron.</item>
/// <item>Lo cobrado por monto: las ventas a mano de los productos con que se cobran las impresiones y las copias por monto (en el piloto, IMP y
/// COP), sin las líneas que arma F2. No dice cuántas copias fueron.</item>
/// <item>Servicios vendidos: los productos de tipo servicio, sin los de copias ni los de por monto.</item>
/// <item>Solo las ventas del POS: lo cobrado en una caja de eleventa no llega aquí.</item>
/// </list>
/// Para leerla (el dueño, 2026-12-01): «posible sin cobrar» por hora (aproximado), quién cobraba en esa hora y lo usual de las semanas de antes,
/// con lo que pasa de ahí dicho con texto (<see cref="TextosDeLaBitacora"/>).
/// </summary>
public sealed class BitacoraDeCopiasDelPeriodo(PosDbContext db)
{
    /// <summary>Lo usual sale de estos días de antes.</summary>
    public const int DiasDeHistorial = 28;

    /// <summary>Con menos días estimados que esto en el historial, todavía no se dice qué es lo usual.</summary>
    public const int DiasParaLoUsual = TextosDeLaBitacora.DiasParaLoUsual;

    /// <summary>Una hora con cobros en la que no se leyó ninguna impresora: no se sabe lo que se copió en ella.</summary>
    public const string SinLecturaEnLaHora = "Sin lectura de las impresoras en esta hora: no se sabe lo que se copió en ella.";

    /// <summary>
    /// La de <paramref name="sucursal"/> de <paramref name="desdeUtc"/> a <paramref name="hastaUtc"/>; vacía si la sucursal no tiene el rastreo
    /// encendido. <paramref name="porMonto"/>: los productos que se cobran por monto (en el piloto, los de IMP y COP); solo se piden si el rastreo
    /// está encendido. Sin <paramref name="conHistorial"/> (el corte), sin lo usual.
    /// </summary>
    public async Task<BitacoraDeCopiasDto?> ArmarAsync(Guid sucursal, DateTime desdeUtc, DateTime hastaUtc,
        Func<CancellationToken, Task<IReadOnlyCollection<Guid>>>? porMonto, CancellationToken ct = default, bool conHistorial = true)
    {
        var configuracion = await db.ConfiguracionesSucursal.AsNoTracking().SingleOrDefaultAsync(c => c.SucursalId == sucursal, ct);
        if (configuracion is not { RastreoDeCopias: true })
            return null;
        var deCopias = (configuracion.ProductosDeCopias ?? []).Distinct().ToList();
        var deMonto = porMonto is null ? [] : (await porMonto(ct)).Except(deCopias).ToList();

        var (horas, dias, cobradas) = await FilasAsync(sucursal, desdeUtc, hastaUtc, deCopias, deMonto, conNombres: true, ct);

        RangoDeLaBitacoraDto? normalPorHora = null, normalPorDia = null;
        var estimados = 0;
        if (conHistorial)
        {
            var (antes, diasAntes, _) = await FilasAsync(sucursal, desdeUtc.AddDays(-DiasDeHistorial), desdeUtc, deCopias, deMonto, conNombres: false, ct);
            // Solo lo que se pudo estimar (sin huecos, con ventas del POS, sin cobros por monto) y con copias.
            static bool Cuenta(HoraDeLaBitacoraDto h) => h.PosibleSinCobrar is not null && (h.CarasCopiadas > 0 || h.CopiasCobradas > 0);
            var conCopias = diasAntes.Where(Cuenta).ToList();
            estimados = conCopias.Count;
            if (conCopias.Count >= DiasParaLoUsual)
            {
                normalPorDia = Rango(conCopias.Select(d => d.PosibleSinCobrar!.Value), conCopias.Count);
                normalPorHora = Rango(antes.Where(Cuenta).Select(h => h.PosibleSinCobrar!.Value), conCopias.Count);
            }
            HoraDeLaBitacoraDto Marcar(HoraDeLaBitacoraDto h, RangoDeLaBitacoraDto? r, string en) =>
                r is not null && h.PosibleSinCobrar is { } p && p > r.Hasta
                    ? h with { FueraDeLoNormal = $"Fuera de lo normal: {p} caras posibles sin cobrar, y lo usual en {en} es de {r.Desde} a {r.Hasta}." }
                    : h;
            horas = horas.Select(h => Marcar(h, normalPorHora, "una hora")).ToList();
            dias = dias.Select(d => Marcar(d, normalPorDia, "un día")).ToList();
        }

        var productos = cobradas.Where(c => c.Tipo is Cobro.Copias or Cobro.PorMonto)
            .GroupBy(c => c.Tipo == Cobro.PorMonto ? $"{c.Nombre} (por monto)" : c.Nombre)
            .Select(g => new CobradoEnLaBitacoraDto(g.Key, g.Sum(c => c.Cantidad), g.Sum(c => c.ImporteCentavos)))
            .OrderByDescending(c => c.ImporteCentavos).ToList();
        var servicios = cobradas.Where(c => c.Tipo == Cobro.Servicio).GroupBy(c => c.Nombre)
            .Select(g => new CobradoEnLaBitacoraDto(g.Key, g.Sum(c => c.Cantidad), g.Sum(c => c.ImporteCentavos)))
            .OrderByDescending(c => c.Cantidad).ThenBy(c => c.Nombre, StringComparer.CurrentCulture).ToList();
        var nombres = await NombresAsync(cobradas.Select(c => c.CajeroId).OfType<Guid>(), ct);
        var porCajero = cobradas.Where(c => c.Tipo is Cobro.Copias or Cobro.PorMonto)
            .GroupBy(c => Nombre(nombres, c.CajeroId))
            .Select(g => new CobradoEnLaBitacoraDto(g.Key, g.Where(c => c.Tipo == Cobro.Copias).Sum(c => c.Cantidad),
                g.Where(c => c.Tipo == Cobro.PorMonto).Sum(c => c.ImporteCentavos)))
            .OrderBy(c => c.Nombre, StringComparer.CurrentCulture).ToList();
        return new BitacoraDeCopiasDto(horas, dias, productos, servicios, porCajero, deCopias.Count == 0, normalPorHora, normalPorDia,
            SinVentasDelPos: dias.Count > 0 && dias.All(d => d.SinEstimar == TextosDeLaBitacora.SinVentasDelPos), DiasEstimadosDeHistorial: estimados);
    }

    /// <summary>De lo usual: del 10 % más bajo al 10 % más alto (lo raro de cada lado no cuenta).</summary>
    private static RangoDeLaBitacoraDto Rango(IEnumerable<long> valores, int dias)
    {
        var orden = valores.Order().ToList();
        if (orden.Count == 0)
            return new RangoDeLaBitacoraDto(0, 0, dias);
        long En(double p) => orden[(int)Math.Clamp(Math.Round(p * (orden.Count - 1)), 0, orden.Count - 1)];
        return new RangoDeLaBitacoraDto(En(0.1), En(0.9), dias);
    }

    private static string Nombre(Dictionary<Guid, string> nombres, Guid? id) =>
        id is { } i ? nombres.GetValueOrDefault(i) ?? ReporteImpresionesPorPeriodo.SinSesion : ReporteImpresionesPorPeriodo.SinSesion;

    private async Task<Dictionary<Guid, string>> NombresAsync(IEnumerable<Guid> ids, CancellationToken ct)
    {
        var lista = ids.Distinct().ToList();
        return lista.Count == 0 ? [] : await db.Usuarios.AsNoTracking().Where(u => lista.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Nombre, ct);
    }

    private static DateTime HoraDe(DateTime utc)
    {
        var local = HoraMexico.ALocal(utc);
        return new DateTime(local.Year, local.Month, local.Day, local.Hour, 0, 0, local.Kind);
    }

    /// <summary>Cada hora y cada día de esas horas, con lo cobrado al lado; y lo cobrado, para los totales.</summary>
    private async Task<(List<HoraDeLaBitacoraDto> Horas, List<HoraDeLaBitacoraDto> Dias, List<Cobrado> Cobradas)> FilasAsync(Guid sucursal,
        DateTime desdeUtc, DateTime hastaUtc, List<Guid> deCopias, List<Guid> porMonto, bool conNombres, CancellationToken ct)
    {
        var armado = BitacoraDeCopias.ArmarConLeidas(await LecturasAsync(sucursal, desdeUtc, hastaUtc, ct),
            await DeLasPcAsync(sucursal, desdeUtc, hastaUtc, ct), desdeUtc, hastaUtc, HoraMexico.ALocal);

        // Lo cobrado en el POS: las líneas de las ventas pagadas en esas horas, solo de los productos de copias, por monto o servicios (el reporte
        // admite años: no se traen las demás).
        var lineas = await (from l in db.VentasLineas.AsNoTracking()
                            join v in db.Ventas.AsNoTracking() on l.VentaId equals v.Id
                            where v.SucursalId == sucursal && v.Estado == EstadoVenta.Pagada && v.PagadaUtc >= desdeUtc && v.PagadaUtc < hastaUtc
                                  && l.VarianteId != null && !l.EsImpresiones && !l.EsCopias
                                  // La de un servicio registrado (2026-12-02) son impresiones de F2, como antes en «Impresiones»: no son copias del panel.
                                  && l.ServicioDeImpresiones == null
                            join va in db.Variantes.AsNoTracking() on l.VarianteId equals va.Id
                            join p in db.Productos.AsNoTracking() on va.ProductoId equals p.Id
                            where deCopias.Contains(va.Id) || porMonto.Contains(va.Id) || p.Tipo == TipoProducto.Servicio
                            select new { v.PagadaUtc, v.CajeroId, l.VarianteId, l.Descripcion, l.Cantidad, l.CantidadDevuelta, l.ImporteCentavos, p.Tipo })
            .ToListAsync(ct);
        var cobradas = lineas.Select(l =>
        {
            var cantidad = (l.Cantidad - l.CantidadDevuelta).EnUnidades;
            var importe = l.Cantidad.Milesimas == 0 ? 0 : (long)Math.Round(l.ImporteCentavos * (cantidad / l.Cantidad.EnUnidades));
            var tipo = deCopias.Contains(l.VarianteId!.Value) ? Cobro.Copias
                : porMonto.Contains(l.VarianteId!.Value) ? Cobro.PorMonto
                : l.Tipo == TipoProducto.Servicio ? Cobro.Servicio
                : Cobro.Otro;
            // Una pieza de un producto de copias cuenta una cara (no se sabe si fue a doble cara).
            return new Cobrado(l.PagadaUtc!.Value, l.CajeroId, tipo, l.Descripcion, cantidad, importe, tipo == Cobro.Copias ? cantidad : 0);
        }).Where(c => c.Tipo != Cobro.Otro).ToList();
        // Quién vendió algo de cualquier cosa en esa hora (para «quién cobraba»), y los días con ventas del POS.
        var vendieron = await db.Ventas.AsNoTracking()
            .Where(v => v.SucursalId == sucursal && v.Estado == EstadoVenta.Pagada && v.PagadaUtc >= desdeUtc && v.PagadaUtc < hastaUtc)
            .Select(v => new { v.PagadaUtc, v.CajeroId }).ToListAsync(ct);

        // Las copias de F2 cobradas (registradas o contadas por la impresora), con sus caras, y las tarjetas del contador cobradas.
        var deF2 = await db.Set<TrabajoImpresion>().AsNoTracking()
            .Where(t => t.SucursalId == sucursal && t.ImpresoUtc >= desdeUtc && t.ImpresoUtc < hastaUtc && t.Cobro == EstadoCobroImpresion.Cobrada
                        && (t.Tipo == TipoTrabajoImpresion.Copia || t.Tipo == TipoTrabajoImpresion.Contador))
            .Select(t => new { t.ImpresoUtc, t.Tipo, t.Paginas, t.Caras, t.AtendioId, t.PrecioCentavos })
            .ToListAsync(ct);
        cobradas.AddRange(deF2.Where(t => t.Tipo == TipoTrabajoImpresion.Copia)
            .Select(t => new Cobrado(t.ImpresoUtc, t.AtendioId, Cobro.Copias, "Copias de F2", t.Paginas, t.PrecioCentavos, t.Caras)));
        var tarjetas = deF2.Where(t => t.Tipo == TipoTrabajoImpresion.Contador).Select(t => (Utc: t.ImpresoUtc, Caras: (long)t.Caras)).ToList();

        var turnos = conNombres
            ? await db.Turnos.AsNoTracking()
                .Where(t => t.SucursalId == sucursal && t.AbiertoUtc < hastaUtc && (t.CerradoUtc == null || t.CerradoUtc > desdeUtc))
                .Select(t => new { t.AbiertoUtc, t.CerradoUtc, t.CajeroId }).ToListAsync(ct)
            : [];
        var nombres = conNombres ? await NombresAsync(turnos.Select(t => t.CajeroId).Concat(vendieron.Select(v => v.CajeroId)), ct) : [];

        // Cada cosa, agrupada una sola vez por hora y por día.
        var cobradasPorHora = cobradas.ToLookup(c => HoraDe(c.Utc));
        var cobradasPorDia = cobradas.ToLookup(c => HoraMexico.ALocal(c.Utc).Date);
        var tarjetasPorHora = tarjetas.ToLookup(t => HoraDe(t.Utc));
        var tarjetasPorDia = tarjetas.ToLookup(t => HoraMexico.ALocal(t.Utc).Date);
        var vendieronPorHora = vendieron.ToLookup(v => HoraDe(v.PagadaUtc!.Value), v => v.CajeroId);
        var vendieronPorDia = vendieron.ToLookup(v => HoraMexico.ALocal(v.PagadaUtc!.Value).Date, v => v.CajeroId);

        // Una hora con cobros y sin nada contado: si se leyó alguna impresora, no se copió nada; si no, no se sabe (y no se estima).
        var porHora = armado.Horas.ToDictionary(h => h.Inicio);
        foreach (var inicio in cobradasPorHora.Select(g => g.Key).Concat(tarjetasPorHora.Select(g => g.Key)).Distinct())
        {
            if (porHora.ContainsKey(inicio))
                continue;
            var hueco = armado.SinLecturaEn.GetValueOrDefault(inicio) ?? (armado.Leidas.Contains(inicio) ? null : SinLecturaEnLaHora);
            porHora[inicio] = hueco is null
                ? new BitacoraDeCopias.Hora(inicio, 0, 0, 0, 0, 0, 0, [])
                : new BitacoraDeCopias.Hora(inicio, 0, null, null, null, 0, null, [hueco], [hueco]);
        }

        // Los días en que la sucursal no cobró nada en el POS (la sucursal 2 mientras solo lee, o un día que todo fue a eleventa): no hay copias
        // cobradas que comparar, y todo saldría «posible sin cobrar».
        var diasConVentas = vendieronPorDia.Select(g => g.Key).ToHashSet();

        HoraDeLaBitacoraDto Dto(BitacoraDeCopias.Hora h, IEnumerable<Cobrado> suyasDe, IEnumerable<(DateTime Utc, long Caras)> susTarjetas, bool dia,
            IReadOnlyList<string>? cobraban)
        {
            var suyas = suyasDe.ToList();
            var deMonto = suyas.Where(c => c.Tipo == Cobro.PorMonto).ToList();
            var porMontoCentavos = deMonto.Sum(c => c.ImporteCentavos);
            var carasCobradas = suyas.Where(c => c.Tipo == Cobro.Copias).Sum(c => c.Caras);
            var notas = h.Notas.ToList();
            long? posible = null;
            string? sinEstimar = null;
            if (!diasConVentas.Contains(h.Inicio.Date))
                sinEstimar = TextosDeLaBitacora.SinVentasDelPos;
            else if (h.Huecos.Count > 0)
                sinEstimar = TextosDeLaBitacora.NoSeEstimaPorHuecos(dia);
            else if (h.Copiadas is not { } copiadas)
                sinEstimar = "Sin dato: una impresora no separa las copias.";
            else if (porMontoCentavos > 0)
                sinEstimar = $"No se estima: hay {porMontoCentavos / 100m:$#,##0.00} cobrados por monto "
                             + $"({string.Join(", ", deMonto.Select(c => c.Nombre).Distinct().Order(StringComparer.CurrentCulture))}), sin cuántas copias.";
            else
            {
                posible = copiadas - (long)Math.Round(carasCobradas);
                if (posible < 0)
                    notas.Add(TextosDeLaBitacora.CobradoDeMas(-posible.Value, dia));
            }
            return new HoraDeLaBitacoraDto(h.Inicio, h.Contado, h.Copiadas, h.CopiadasColor, h.Impreso, h.DesdePc, h.SinPc,
                suyas.Where(c => c.Tipo == Cobro.Copias).Sum(c => c.Cantidad),
                susTarjetas.Sum(t => t.Caras),
                suyas.Where(c => c.Tipo == Cobro.Servicio).Sum(c => c.Cantidad),
                porMontoCentavos, notas, posible, sinEstimar, cobraban);
        }
        // Quien vendió en esa hora y, aparte, quien solo tenía el turno abierto. Un turno de más de un día (se quedó abierto) no cuenta si no vendió.
        IReadOnlyList<string>? Cobraban(DateTime inicioLocal, DateTime finLocal, IEnumerable<Guid> vendieronAhi)
        {
            if (!conNombres)
                return null;
            var (desde, hasta) = (HoraMexico.AUtc(inicioLocal), HoraMexico.AUtc(finLocal));
            var vendedores = vendieronAhi.Distinct().ToList();
            // Lo largo del turno hasta el fin de esa hora (o hasta que se cerró, si fue antes): no depende de cuándo se pide el reporte.
            var enTurno = turnos.Where(t => t.AbiertoUtc < hasta && (t.CerradoUtc == null || t.CerradoUtc > desde)
                                            && (t.CerradoUtc is { } c && c < hasta ? c : hasta) - t.AbiertoUtc <= TimeSpan.FromDays(1))
                .Select(t => t.CajeroId).Distinct().Where(id => !vendedores.Contains(id)).ToList();
            return vendedores.Select(id => Nombre(nombres, id)).Order(StringComparer.CurrentCulture)
                .Concat(enTurno.Select(id => $"{Nombre(nombres, id)} (en turno)").Order(StringComparer.CurrentCulture)).ToList();
        }

        var lasHoras = porHora.Values.OrderBy(h => h.Inicio).ToList();
        var filas = lasHoras.Select(h => Dto(h, cobradasPorHora[h.Inicio], tarjetasPorHora[h.Inicio], dia: false,
            Cobraban(h.Inicio, h.Inicio.AddHours(1), vendieronPorHora[h.Inicio]))).ToList();
        var dias = lasHoras.GroupBy(h => h.Inicio.Date).OrderBy(g => g.Key)
            .Select(g => Dto(BitacoraDeCopias.Total(g.Key, g.ToList()), cobradasPorDia[g.Key], tarjetasPorDia[g.Key], dia: true,
                Cobraban(g.Key, g.Key.AddDays(1), vendieronPorDia[g.Key])))
            .ToList();
        return (filas, dias, cobradas);
    }

    /// <summary>
    /// Las lecturas con contador de cada impresora en esas horas, más la última de antes (desde donde se cuenta). Lo de antes de varias
    /// impresoras que no se ligó es de la primera, como en el contador.
    /// </summary>
    private async Task<List<BitacoraDeCopias.Lectura>> LecturasAsync(Guid sucursal, DateTime desdeUtc, DateTime hastaUtc, CancellationToken ct)
    {
        var primera = await db.Set<Impresora>().AsNoTracking().Where(i => i.SucursalId == sucursal).OrderBy(i => i.Numero).Select(i => (Guid?)i.Id)
            .FirstOrDefaultAsync(ct) ?? Guid.Empty;
        var leidas = await db.Set<LecturaImpresora>().AsNoTracking()
            .Where(l => l.SucursalId == sucursal && l.Contador != null && l.TomadaUtc >= desdeUtc && l.TomadaUtc < hastaUtc)
            .Select(l => new BitacoraDeCopias.Lectura(l.ImpresoraId ?? primera, l.TomadaUtc, l.Contador!.Value, l.ContadorCopias, l.ContadorCopiasColor, l.Serie))
            .ToListAsync(ct);
        foreach (var impresora in leidas.Select(l => l.ImpresoraId).Distinct().ToList())
        {
            var antes = await db.Set<LecturaImpresora>().AsNoTracking()
                .Where(l => l.SucursalId == sucursal && l.Contador != null && l.TomadaUtc < desdeUtc
                            && (l.ImpresoraId == impresora || impresora == primera && l.ImpresoraId == null))
                .OrderByDescending(l => l.TomadaUtc)
                .Select(l => new BitacoraDeCopias.Lectura(impresora, l.TomadaUtc, l.Contador!.Value, l.ContadorCopias, l.ContadorCopiasColor, l.Serie))
                .FirstOrDefaultAsync(ct);
            if (antes is not null)
                leidas.Add(antes);
        }
        return leidas;
    }

    /// <summary>
    /// Lo que mandaron las PC: las impresiones (no las copias ni las tarjetas), con lo que contó la impresora si se sabe; si no, sus caras solo si
    /// salió.
    /// </summary>
    private async Task<List<BitacoraDeCopias.DeUnaPc>> DeLasPcAsync(Guid sucursal, DateTime desdeUtc, DateTime hastaUtc, CancellationToken ct) =>
        await db.Set<TrabajoImpresion>().AsNoTracking()
            .Where(t => t.SucursalId == sucursal && t.Tipo == TipoTrabajoImpresion.Impresion && t.ImpresoUtc >= desdeUtc && t.ImpresoUtc < hastaUtc)
            // Lo que no salió (cancelado, con error) no cuenta: como en las tarjetas del contador.
            .Select(t => new BitacoraDeCopias.DeUnaPc(t.ImpresoUtc, t.CarasContadas ?? (t.Estado == EstadoTrabajo.Impreso ? t.Caras : 0)))
            .ToListAsync(ct);

    private enum Cobro { Copias, PorMonto, Servicio, Otro }

    /// <param name="Caras">Para «posible sin cobrar»: las caras de lo cobrado de copias (una por pieza de un producto; las suyas en F2).</param>
    private sealed record Cobrado(DateTime Utc, Guid? CajeroId, Cobro Tipo, string Nombre, decimal Cantidad, long ImporteCentavos, decimal Caras);
}
