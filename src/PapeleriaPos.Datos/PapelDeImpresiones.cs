using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Impresiones;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Inventario;
using PapeleriaPos.Nucleo.Ventas;

namespace PapeleriaPos.Datos;

/// <summary>
/// El papel de las impresiones en el inventario (el dueño, 2026-11-16): cada papel de Configuración › Impresoras e impresiones puede
/// tener su producto del inventario (por hoja). Al cobrar las impresiones, ese producto baja con las hojas usadas, como un consumo
/// del servicio (<see cref="TipoMovimiento.ConsumoServicio"/>, con la venta como documento); si se cancela la venta o se devuelve
/// su línea «Impresiones», las hojas regresan. Va dentro de la transacción de la venta (o de la devolución).
/// </summary>
internal static class PapelDeImpresiones
{
    /// <summary>El documento de esos movimientos del kardex: la venta, con este nombre.</summary>
    public const string Documento = "PapelDeImpresiones";

    public static async Task SacarAsync(PosDbContext db, RegistroInventario inventario, Venta venta, IReadOnlyList<TrabajoImpresion> trabajos, DateTime ahora,
        CancellationToken ct)
    {
        foreach (var papel in await ImpresionesDelPos.EnLaVenta(db).PapelUsadoAsync(venta.SucursalId, trabajos, ct))
        {
            // El producto que se eligió ya no está (o se juntó con otro): a donde quedó; si no hay, no se descuenta nada.
            if (await RegistroInventario.EnLaQueQuedoAsync(db, papel.VarianteId, ct) is not { } variante)
                continue;
            var cantidad = Cantidad.Piezas(papel.Hojas);
            if (!variante.AdmiteCantidad(cantidad))
                continue;
            var existencia = await inventario.ExistenciaAsync(venta.SucursalId, variante.Id, ct);
            var ultimo = await UltimosCostos.DeAsync(db, variante.Id, ct) ?? 0;
            await inventario.AgregarAsync(Kardex.Salida(venta.SucursalId, variante, TipoMovimiento.ConsumoServicio, cantidad, existencia, ultimo, ahora,
                $"Papel de las impresiones ({papel.Hojas} hojas)", Documento, venta.Id), ct);
        }
    }

    /// <summary>
    /// Lo que salió con esa venta (y no ha regresado) vuelve a entrar, con lo que valía al salir. Con <paramref name="trabajos"/> (2026-12-02:
    /// devolver la línea de un servicio registrado, o «Impresiones» sin los servicios que van en la suya), solo las hojas de esos trabajos, al
    /// costo por hoja con que salieron y sin pasar de lo que falta regresar.
    /// </summary>
    /// <para>
    /// Los dos lados se comparan en el producto en que quedó cada papel (revisión del PR #310): si se juntó con otro después de la venta, el
    /// kardex y lo de esos trabajos siguen siendo el mismo. Si el papel de la Configuración cambió desde la venta (lo de hoy ya no es lo que
    /// salió), se regresa la parte de esos trabajos por sus hojas: lo suyo entre las hojas que siguen en la venta.
    /// </para>
    public static async Task RegresarAsync(PosDbContext db, RegistroInventario inventario, Venta venta, Guid devolucionId, DateTime ahora, CancellationToken ct,
        IReadOnlyList<TrabajoImpresion>? trabajos = null)
    {
        var movimientos = await db.MovimientosInventario.AsNoTracking()
            .Where(m => m.DocumentoTipo == Documento && m.DocumentoId == venta.Id && m.SucursalId == venta.SucursalId)
            .ToListAsync(ct);
        var enLaQueQuedo = new Dictionary<Guid, Variante?>();
        async Task<Variante?> QuedoAsync(Guid id) =>
            enLaQueQuedo.TryGetValue(id, out var v) ? v : enLaQueQuedo[id] = await RegistroInventario.EnLaQueQuedoAsync(db, id, ct);
        var porVariante = new Dictionary<Guid, (Variante Variante, List<MovimientoInventario> Movimientos)>();
        foreach (var m in movimientos)
            if (await QuedoAsync(m.VarianteId) is { } variante)
            {
                if (!porVariante.TryGetValue(variante.Id, out var grupo))
                    porVariante[variante.Id] = grupo = (variante, []);
                grupo.Movimientos.Add(m);
            }

        Dictionary<Guid, long>? deEsos = null;
        decimal? parte = null;
        if (trabajos is not null)
        {
            deEsos = [];
            foreach (var papel in await ImpresionesDelPos.EnLaVenta(db).PapelUsadoAsync(venta.SucursalId, trabajos, ct))
                if (await QuedoAsync(papel.VarianteId) is { } variante)
                    deEsos[variante.Id] = deEsos.GetValueOrDefault(variante.Id) + papel.Hojas;
            if (deEsos.Keys.Any(id => !porVariante.ContainsKey(id)) || (deEsos.Count == 0 && trabajos.Any(t => t.Hojas > 0)))
            {
                // El papel de hoy no es el que salió: la parte de esos trabajos por sus hojas, entre las que siguen en la venta (con ellos).
                var ids = trabajos.Select(t => t.Id).ToHashSet();
                var siguen = await db.Set<TrabajoImpresion>().AsNoTracking()
                    .Where(t => t.VentaId == venta.Id && t.Tipo != TipoTrabajoImpresion.Copia && !ids.Contains(t.Id))
                    .SumAsync(t => (long)t.Hojas, ct);
                var suyas = trabajos.Sum(t => (long)Math.Max(0, t.Hojas));
                parte = suyas + siguen <= 0 ? 0 : (decimal)suyas / (suyas + siguen);
            }
        }

        foreach (var (variante, suyos) in porVariante.Values)
        {
            // Lo que salió (negativo) menos lo que ya regresó con otra devolución.
            var cantidad = new Cantidad(-suyos.Sum(m => m.Cantidad.Milesimas));
            var costo = -suyos.Sum(m => m.CostoCentavos);
            if (deEsos is not null)
            {
                var salio = -suyos.Where(m => m.Cantidad.Milesimas < 0).Sum(m => m.Cantidad.Milesimas);
                var costoSalio = -suyos.Where(m => m.Cantidad.Milesimas < 0).Sum(m => m.CostoCentavos);
                var pedidas = parte is { } p
                    ? Cantidad.Piezas((long)Math.Round(p * cantidad.Milesimas / 1000m, MidpointRounding.AwayFromZero)).Milesimas
                    : Cantidad.Piezas(deEsos.GetValueOrDefault(variante.Id)).Milesimas;
                var hojas = Math.Min(pedidas, cantidad.Milesimas);
                costo = salio <= 0 ? 0 : Redondeo.Dividir((Int128)costoSalio * hojas, salio);
                cantidad = new Cantidad(hojas);
            }
            if (!cantidad.EsPositiva)
                continue;
            await inventario.AgregarAsync(Kardex.Entrada(venta.SucursalId, variante, TipoMovimiento.Devolucion, cantidad, Math.Max(0, costo), ahora,
                $"Papel de las impresiones devueltas ({venta.FolioTexto})", Documento, venta.Id), ct);
        }
    }
}
