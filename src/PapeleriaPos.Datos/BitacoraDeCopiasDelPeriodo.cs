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
/// </summary>
public sealed class BitacoraDeCopiasDelPeriodo(PosDbContext db)
{
    /// <summary>
    /// La de <paramref name="sucursal"/> de <paramref name="desdeUtc"/> a <paramref name="hastaUtc"/>; vacía si la sucursal no tiene el rastreo
    /// encendido. <paramref name="porMonto"/>: los productos que se cobran por monto (en el piloto, los de IMP y COP).
    /// </summary>
    public async Task<BitacoraDeCopiasDto?> ArmarAsync(Guid sucursal, DateTime desdeUtc, DateTime hastaUtc, IReadOnlyCollection<Guid> porMonto,
        CancellationToken ct = default)
    {
        var configuracion = await db.ConfiguracionesSucursal.AsNoTracking().SingleOrDefaultAsync(c => c.SucursalId == sucursal, ct);
        if (configuracion is not { RastreoDeCopias: true })
            return null;
        var deCopias = (configuracion.ProductosDeCopias ?? []).ToHashSet();

        var horas = BitacoraDeCopias.Armar(await LecturasAsync(sucursal, desdeUtc, hastaUtc, ct), await DeLasPcAsync(sucursal, desdeUtc, hastaUtc, ct),
            desdeUtc, hastaUtc, HoraMexico.ALocal);

        // Lo cobrado en el POS: las líneas de las ventas pagadas en esas horas.
        var lineas = await (from l in db.VentasLineas.AsNoTracking()
                            join v in db.Ventas.AsNoTracking() on l.VentaId equals v.Id
                            where v.SucursalId == sucursal && v.Estado == EstadoVenta.Pagada && v.PagadaUtc >= desdeUtc && v.PagadaUtc < hastaUtc
                                  && l.VarianteId != null && !l.EsImpresiones && !l.EsCopias
                            join va in db.Variantes.AsNoTracking() on l.VarianteId equals va.Id
                            join p in db.Productos.AsNoTracking() on va.ProductoId equals p.Id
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
            return new Cobrado(l.PagadaUtc!.Value, l.CajeroId, tipo, l.Descripcion, cantidad, importe);
        }).Where(c => c.Tipo != Cobro.Otro).ToList();

        // Las copias de F2 cobradas (registradas o contadas por la impresora) y las tarjetas del contador cobradas, a la hora en que salieron.
        var deF2 = await db.Set<TrabajoImpresion>().AsNoTracking()
            .Where(t => t.SucursalId == sucursal && t.ImpresoUtc >= desdeUtc && t.ImpresoUtc < hastaUtc && t.Cobro == EstadoCobroImpresion.Cobrada
                        && (t.Tipo == TipoTrabajoImpresion.Copia || t.Tipo == TipoTrabajoImpresion.Contador))
            .Select(t => new { t.ImpresoUtc, t.Tipo, t.Paginas, t.Caras, t.AtendioId, t.PrecioCentavos })
            .ToListAsync(ct);
        cobradas.AddRange(deF2.Where(t => t.Tipo == TipoTrabajoImpresion.Copia)
            .Select(t => new Cobrado(t.ImpresoUtc, t.AtendioId, Cobro.Copias, "Copias de F2", t.Paginas, t.PrecioCentavos)));
        var tarjetas = deF2.Where(t => t.Tipo == TipoTrabajoImpresion.Contador).Select(t => (t.ImpresoUtc, (long)t.Caras)).ToList();

        DateTime Hora(DateTime utc)
        {
            var local = HoraMexico.ALocal(utc);
            return new DateTime(local.Year, local.Month, local.Day, local.Hour, 0, 0, local.Kind);
        }
        var porHora = horas.ToDictionary(h => h.Inicio);
        foreach (var inicio in cobradas.Select(c => Hora(c.Utc)).Concat(tarjetas.Select(t => Hora(t.ImpresoUtc))).Distinct())
            porHora.TryAdd(inicio, new BitacoraDeCopias.Hora(inicio, 0, 0, 0, 0, 0, 0, []));

        HoraDeLaBitacoraDto Dto(BitacoraDeCopias.Hora h, Func<DateTime, bool> deEsta) => new(h.Inicio, h.Contado, h.Copiadas, h.CopiadasColor, h.Impreso,
            h.DesdePc, h.SinPc,
            cobradas.Where(c => c.Tipo == Cobro.Copias && deEsta(c.Utc)).Sum(c => c.Cantidad),
            tarjetas.Where(t => deEsta(t.ImpresoUtc)).Sum(t => t.Item2),
            cobradas.Where(c => c.Tipo == Cobro.Servicio && deEsta(c.Utc)).Sum(c => c.Cantidad),
            cobradas.Where(c => c.Tipo == Cobro.PorMonto && deEsta(c.Utc)).Sum(c => c.ImporteCentavos),
            h.Notas);

        var lasHoras = porHora.Values.OrderBy(h => h.Inicio).ToList();
        var listaHoras = lasHoras.Select(h => Dto(h, utc => Hora(utc) == h.Inicio)).ToList();
        var dias = lasHoras.GroupBy(h => h.Inicio.Date).OrderBy(g => g.Key)
            .Select(g => Dto(BitacoraDeCopias.Total(g.Key, g.ToList()), utc => HoraMexico.ALocal(utc).Date == g.Key)).ToList();

        var productos = cobradas.Where(c => c.Tipo is Cobro.Copias or Cobro.PorMonto)
            .GroupBy(c => c.Tipo == Cobro.PorMonto ? $"{c.Nombre} (por monto)" : c.Nombre)
            .Select(g => new CobradoEnLaBitacoraDto(g.Key, g.Sum(c => c.Cantidad), g.Sum(c => c.ImporteCentavos)))
            .OrderByDescending(c => c.ImporteCentavos).ToList();
        var servicios = cobradas.Where(c => c.Tipo == Cobro.Servicio).GroupBy(c => c.Nombre)
            .Select(g => new CobradoEnLaBitacoraDto(g.Key, g.Sum(c => c.Cantidad), g.Sum(c => c.ImporteCentavos)))
            .OrderByDescending(c => c.Cantidad).ThenBy(c => c.Nombre, StringComparer.CurrentCulture).ToList();
        var ids = cobradas.Where(c => c.Tipo is Cobro.Copias or Cobro.PorMonto).Select(c => c.CajeroId).OfType<Guid>().Distinct().ToList();
        var nombres = ids.Count == 0 ? [] : await db.Usuarios.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Nombre, ct);
        var porCajero = cobradas.Where(c => c.Tipo is Cobro.Copias or Cobro.PorMonto)
            .GroupBy(c => c.CajeroId is { } id ? nombres.GetValueOrDefault(id) ?? ReporteImpresionesPorPeriodo.SinSesion : ReporteImpresionesPorPeriodo.SinSesion)
            .Select(g => new CobradoEnLaBitacoraDto(g.Key, g.Where(c => c.Tipo == Cobro.Copias).Sum(c => c.Cantidad),
                g.Where(c => c.Tipo == Cobro.PorMonto).Sum(c => c.ImporteCentavos)))
            .OrderBy(c => c.Nombre, StringComparer.CurrentCulture).ToList();
        return new BitacoraDeCopiasDto(listaHoras, dias, productos, servicios, porCajero, deCopias.Count == 0);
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

    /// <summary>Lo que mandaron las PC: las impresiones (no las copias ni las tarjetas), con lo que contó la impresora si se sabe.</summary>
    private async Task<List<BitacoraDeCopias.DeUnaPc>> DeLasPcAsync(Guid sucursal, DateTime desdeUtc, DateTime hastaUtc, CancellationToken ct) =>
        await db.Set<TrabajoImpresion>().AsNoTracking()
            .Where(t => t.SucursalId == sucursal && t.Tipo == TipoTrabajoImpresion.Impresion && t.ImpresoUtc >= desdeUtc && t.ImpresoUtc < hastaUtc)
            .Select(t => new BitacoraDeCopias.DeUnaPc(t.ImpresoUtc, t.CarasContadas ?? t.Caras))
            .ToListAsync(ct);

    private enum Cobro { Copias, PorMonto, Servicio, Otro }

    private sealed record Cobrado(DateTime Utc, Guid? CajeroId, Cobro Tipo, string Nombre, decimal Cantidad, long ImporteCentavos);
}
