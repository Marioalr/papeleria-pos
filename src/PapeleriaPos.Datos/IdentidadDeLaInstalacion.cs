using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Nucleo.Configuracion;

namespace PapeleriaPos.Datos;

/// <summary>
/// La sucursal de esta instalación y su época (<see cref="EstaInstalacion"/>), en lugar de «la primera sucursal» (el servidor central,
/// paso 1, 2026-11-30). La fila la pone la tienda nueva, la importación de eleventa o de datos ficticios, y la migración en las bases
/// que ya tenían tienda.
/// </summary>
public static class IdentidadDeLaInstalacion
{
    public const string SinSucursal =
        "Esta base no dice de qué sucursal es (la fila de «Instalacion»): con más de una sucursal no se adivina.";

    /// <summary>
    /// La sucursal de esta base. Sin la fila, solo si hay una sola sucursal (no hay a cuál confundir); con varias, o sin ninguna
    /// (la tienda nueva todavía sin crear), nada.
    /// </summary>
    public static async Task<Guid?> SucursalAsync(PosDbContext db, CancellationToken ct = default)
    {
        if (await db.Instalacion.AsNoTracking().Select(i => (Guid?)i.SucursalId).SingleOrDefaultAsync(ct) is { } suya)
            return suya;
        var unas = await db.Sucursales.AsNoTracking().Select(s => s.Id).Take(2).ToListAsync(ct);
        return unas.Count == 1 ? unas[0] : null;
    }

    /// <summary>La de <see cref="SucursalAsync"/>; si no se sabe, el error con <see cref="SinSucursal"/>.</summary>
    public static async Task<Guid> SucursalRequeridaAsync(PosDbContext db, CancellationToken ct = default) =>
        await SucursalAsync(db, ct) ?? throw new InvalidOperationException(SinSucursal);

    /// <summary>
    /// Dice que esta base es de <paramref name="sucursalId"/> si todavía no lo decía (la tienda nueva, la importación); si ya lo
    /// decía, no la cambia. Quien llama guarda.
    /// </summary>
    public static async Task FijarAsync(PosDbContext db, Guid sucursalId, CancellationToken ct = default)
    {
        if (db.Instalacion.Local.Count > 0 || await db.Instalacion.AnyAsync(ct))
            return;
        db.Instalacion.Add(new EstaInstalacion { SucursalId = sucursalId, EpocaDesdeUtc = db.Reloj.GetUtcNow().UtcDateTime });
    }

    /// <summary>
    /// Al preparar la base (<see cref="BaseDeDatos.PrepararAsync"/>): si tiene sucursal y le falta la fila (un respaldo o una base de antes
    /// que nadie le puso), se la pone si hay una sola sucursal, y la guarda. Con varias no se adivina: devuelve el aviso
    /// (<see cref="SinSucursal"/>). Sin sucursales (la tienda nueva) o con la fila, nada (revisión del PR #265).
    /// </summary>
    public static async Task<string?> ReponerAsync(PosDbContext db, CancellationToken ct = default)
    {
        if (await db.Instalacion.AnyAsync(ct))
            return null;
        var unas = await db.Sucursales.AsNoTracking().Select(s => s.Id).Take(2).ToListAsync(ct);
        switch (unas.Count)
        {
            case 0:
                return null;
            case 1:
                await FijarAsync(db, unas[0], ct);
                try
                {
                    await db.SaveChangesAsync(ct);
                }
                catch (DbUpdateException)
                {
                    // Otro proceso la puso entre la revisión y el guardado (el servicio y una herramienta a la vez): ya está, con la suya.
                    // Si no es eso (el disco lleno), el error sigue.
                    foreach (var puesta in db.ChangeTracker.Entries<EstaInstalacion>().ToList())
                        puesta.State = EntityState.Detached;
                    if (!await db.Instalacion.AsNoTracking().AnyAsync(ct))
                        throw;
                }
                return null;
            default:
                return SinSucursal;
        }
    }

    /// <summary>La época de esta base; nada si la base todavía no dice de qué sucursal es.</summary>
    public static async Task<Guid?> EpocaAsync(PosDbContext db, CancellationToken ct = default) =>
        await db.Instalacion.AsNoTracking().Select(i => (Guid?)i.Epoca).SingleOrDefaultAsync(ct);

    /// <summary>
    /// Desde cuándo va la época de esta base (la subida completa, una restauración o el alta); nada si la base todavía no dice de qué
    /// sucursal es. Vive en la base: sobrevive a reiniciar el servicio.
    /// </summary>
    public static async Task<DateTime?> EpocaDesdeAsync(PosDbContext db, CancellationToken ct = default) =>
        await db.Instalacion.AsNoTracking().Select(i => (DateTime?)i.EpocaDesdeUtc).SingleOrDefaultAsync(ct);

    /// <summary>
    /// Otra época, al restaurar un respaldo (no al mudar la base de PC). Sin la fila, nada. Quien llama guarda. La subida completa al
    /// central también cambia la época (<see cref="BandejaDelCentral.EmpezarSubidaCompletaAsync"/>).
    /// </summary>
    public static async Task NuevaEpocaAsync(PosDbContext db, CancellationToken ct = default)
    {
        if (await db.Instalacion.SingleOrDefaultAsync(ct) is { } fila)
            fila.NuevaEpoca(db.Reloj.GetUtcNow().UtcDateTime);
    }
}
