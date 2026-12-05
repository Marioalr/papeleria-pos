using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Datos;
using PapeleriaPos.Herramientas.Ficticios;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// La papelería ficticia de las bases de prueba (<see cref="GeneradorFicticios"/>: 30 días de ventas que terminan el 2026-09-30),
/// recorrida en semanas completas para que su último día sea de hace dos a ocho días. Lo vendido en 90 días se cuenta desde la
/// hora de la PC (la lista de productos y la búsqueda con lo más vendido primero, el sugerido de compra, la copia de las cajas y el
/// día del simulador), y esas ventas se iban saliendo de la ventana: desde el 2026-12-01, hora tras hora, y del todo hacia el
/// 2026-12-30. Corrida «como si fuera» el 2027-01-15, fallaban seis pruebas. Con esto la base es siempre la misma, como cuando se
/// escribieron las pruebas, a cualquier fecha.
/// <para>
/// Se recorre junto lo que trae fecha (las ventas, el inventario inicial del cierre y la última compra a cada proveedor), para que
/// lo de antes siga antes; en semanas completas, para que cada venta caiga en el mismo día de la semana. Va antes de que el
/// servicio arranque: lo vendido lo cuenta una vez al día.
/// </para>
/// </summary>
public static class PapeleriaFicticiaReciente
{
    public static async Task RecorrerAsync(PosDbContext db)
    {
        var ultima = await db.VentasHistoricas.MaxAsync(v => (DateTime?)v.FechaUtc);
        if (ultima is null)
            return;
        var dias = (int)Math.Floor((DateTime.UtcNow.AddDays(-2) - ultima.Value).TotalDays / 7) * 7;
        if (dias <= 0)
            return;
        await db.VentasHistoricas.ExecuteUpdateAsync(s => s.SetProperty(v => v.FechaUtc, v => v.FechaUtc.AddDays(dias)));
        await db.MovimientosInventario.Where(m => m.DocumentoTipo == GeneradorFicticios.Origen)
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.FechaUtc, m => m.FechaUtc.AddDays(dias)));
        await db.ProveedoresVariantes.Where(p => p.UltimaCompraUtc != null)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.UltimaCompraUtc, p => p.UltimaCompraUtc!.Value.AddDays(dias)));
    }
}
