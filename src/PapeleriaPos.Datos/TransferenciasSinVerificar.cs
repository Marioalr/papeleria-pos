using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Avisos;
using PapeleriaPos.Nucleo.Ventas;

namespace PapeleriaPos.Datos;

/// <summary>
/// Las transferencias que nadie ha verificado (auditoría 2, A13-01; decisión D4 del dueño, 2026-12-03: «avisan a los 2 días y nunca
/// desaparecen de la lista»): las de las ventas y las de los abonos de los clientes. «Verificar transferencias» las enseña todas, sin
/// importar su fecha, y el «!» de la caja avisa cuando alguna lleva más de <see cref="TransferenciasPorVerificar.DiasParaAvisar"/> días así.
/// Sin autorizaciones nuevas.
/// </summary>
public static class TransferenciasSinVerificar
{
    /// <summary>La clave de su aviso en el «!» (uno por sucursal).</summary>
    public const string Clave = "por-verificar";

    /// <summary>
    /// Pone, cambia o quita el aviso del «!» según lo que haya por verificar con más de <see cref="TransferenciasPorVerificar.DiasParaAvisar"/> días en la
    /// sucursal. Se revisa cada vez que una caja lee sus avisos: no hace falta una tarea aparte. Guarda solo si algo cambió.
    /// </summary>
    public static async Task RevisarAvisoAsync(PosDbContext db, Guid sucursalId, CancellationToken ct = default)
    {
        var limite = db.Reloj.GetUtcNow().UtcDateTime.AddDays(-TransferenciasPorVerificar.DiasParaAvisar);
        var fechas = await (from c in db.Cobros.AsNoTracking()
                            join v in db.Ventas on c.VentaId equals v.Id
                            where v.SucursalId == sucursalId && v.Estado == EstadoVenta.Pagada && c.Forma == FormaPago.Transferencia
                                && c.Verificacion == Verificacion.PorVerificar && v.PagadaUtc <= limite
                            select v.PagadaUtc!.Value).ToListAsync(ct);
        fechas.AddRange(await db.Abonos.AsNoTracking()
            .Where(a => a.SucursalId == sucursalId && a.Forma == FormaPago.Transferencia && a.Verificacion == Verificacion.PorVerificar
                && a.CanceladoUtc == null && a.FechaUtc <= limite)
            .Select(a => a.FechaUtc).ToListAsync(ct));

        var avisos = new RegistroAvisos(db);
        if (fechas.Count == 0)
            await avisos.QuitarAsync(sucursalId, ModulosDeAvisos.Transferencias.Clave, Clave, ct: ct);
        else
            await avisos.PonerAsync(new AvisoNuevo(sucursalId, ModulosDeAvisos.Transferencias.Clave, Clave, NivelAviso.Atencion,
                fechas.Count == 1 ? "Una transferencia sin verificar" : $"{fechas.Count} transferencias sin verificar",
                (fechas.Count == 1 ? $"Lleva más de {TransferenciasPorVerificar.DiasParaAvisar} días; es del " : $"Llevan más de {TransferenciasPorVerificar.DiasParaAvisar} días; la más vieja es del ")
                + $"{HoraMexico.ALocal(fechas.Min()):dd/MM}. Quien verifica transferencias revisa en el banco si llegó, en «Verificar transferencias»."), ct);
        if (db.ChangeTracker.HasChanges())
            await db.SaveChangesAsync(ct);
    }
}
