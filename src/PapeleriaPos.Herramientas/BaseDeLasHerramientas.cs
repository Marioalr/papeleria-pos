using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Datos;
using PapeleriaPos.Nucleo.Catalogo;

namespace PapeleriaPos.Herramientas;

/// <summary>
/// Lo que las órdenes de las herramientas hacen igual con la base: prepararla diciendo lo que avise, y elegir la sucursal de
/// <c>--sucursal</c> sin tomar la primera cuando hay varias (revisión del PR #265).
/// </summary>
public static class BaseDeLasHerramientas
{
    public const string VariasSucursales = "Hay varias sucursales: di de cuál con --sucursal <clave> (la de Control Print es la matriz).";

    /// <summary><see cref="BaseDeDatos.PrepararAsync"/>, y su aviso (la base no dice de qué sucursal es) a <paramref name="errores"/>.</summary>
    public static async Task PrepararAsync(PosDbContext db, TextWriter? errores = null, CancellationToken ct = default)
    {
        if (await BaseDeDatos.PrepararAsync(db, ct) is { } aviso)
            (errores ?? Console.Error).WriteLine($"Aviso: {aviso}");
    }

    /// <summary>
    /// La sucursal de <paramref name="clave"/>; sin clave, la única. Con varias y sin clave, o con una clave que no está, nada y el error
    /// que se dice.
    /// </summary>
    public static async Task<(Sucursal? Sucursal, string? Error)> SucursalAsync(PosDbContext db, string? clave, CancellationToken ct = default)
    {
        var sucursales = await db.Sucursales.AsNoTracking().OrderBy(x => x.Clave).ToListAsync(ct);
        if (clave is null)
            return sucursales switch
            {
                [] => (null, "Esa base no tiene sucursales."),
                [var una] => (una, null),
                _ => (null, VariasSucursales),
            };
        return sucursales.FirstOrDefault(x => string.Equals(x.Clave, clave, StringComparison.OrdinalIgnoreCase)) is { } sucursal
            ? (sucursal, null)
            : (null, $"Esa base no tiene la sucursal «{clave}».");
    }
}
