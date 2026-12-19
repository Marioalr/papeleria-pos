using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Datos;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Ventas;

namespace PapeleriaPos.Eleventa;

/// <summary>Lo que se le manda a eleventa de una existencia inicial, o por qué no va.</summary>
public sealed record ExistenciaInicialArmada(AjusteParaEleventa? Ajuste, bool Descartada = false, string? PorRevisar = null);

/// <summary>
/// La existencia inicial en eleventa justo después de un alta que insertó de verdad (terminar el puente,
/// docs/propuestas/puente-terminacion.md, sección 3.4, G1/M1/M2; PR 5): el alta deja el producto en 0 allá y en la misma
/// transacción del POS en que se guarda el emparejado se encola este envío (<see cref="TipoEnvioEleventa.ExistenciaInicial"/>).
/// Va como un ajuste relativo guardado como «del POS» para que los conteos del celular no lo descarten.
/// </summary>
public static class ExistenciasInicialesParaEleventa
{
    /// <summary>
    /// Encola el envío de existencia inicial para una variante recién dada de alta en eleventa si su existencia actual
    /// menos lo que todavía no llega allá es positiva. No guarda cambios (se guarda con el emparejado).
    /// </summary>
    public static async Task<ExistenciaInicialEleventa?> EncolarSiHaceFaltaAsync(
        PosDbContext db, Guid varianteId, int productoEleventa, DateTime ahoraUtc, CancellationToken ct = default)
    {
        if (await IdentidadDeLaInstalacion.SucursalAsync(db, ct) is not { } sucursalId)
            return null;
        var enPos = await db.Existencias.AsNoTracking()
            .Where(e => e.SucursalId == sucursalId && e.VarianteId == varianteId)
            .Select(e => e.Cantidad).FirstOrDefaultAsync(ct);
        var sinLlegar = await SincronizacionEleventa.SinLlegarDeAsync(db, varianteId, ct);
        var inicial = enPos - sinLlegar;
        if (!inicial.EsPositiva)
            return null;

        var marca = AlSegundo(ahoraUtc);
        var ultima = await db.ExistenciasInicialesEnEleventa.AsNoTracking()
            .Where(e => e.ProductoEleventa == productoEleventa)
            .MaxAsync(e => (DateTime?)e.MarcaUtc, ct);
        if (ultima is { } ya && ya >= marca)
            marca = AlSegundo(ya).AddSeconds(1);

        var envio = new EnvioAEleventa
        {
            Tipo = TipoEnvioEleventa.ExistenciaInicial,
            VarianteId = varianteId,
            CreadoUtc = ahoraUtc,
        };
        var registro = new ExistenciaInicialEleventa
        {
            EnvioId = envio.Id,
            VarianteId = varianteId,
            ProductoEleventa = productoEleventa,
            Cantidad = inicial,
            MarcaUtc = marca,
        };
        db.EnviosAEleventa.Add(envio);
        db.ExistenciasInicialesEnEleventa.Add(registro);
        return registro;
    }

    public static async Task<ExistenciaInicialArmada> ArmarAsync(PosDbContext db, EnvioAEleventa envio, CancellationToken ct = default)
    {
        var e = await db.ExistenciasInicialesEnEleventa.AsNoTracking().SingleOrDefaultAsync(x => x.EnvioId == envio.Id, ct);
        if (e is null || !e.Cantidad.EsPositiva)
            return new(null, Descartada: true);
        return new(new AjusteParaEleventa(e.ProductoEleventa, e.Cantidad.EnUnidades, HoraMexico.ALocal(e.MarcaUtc)));
    }

    public static async Task<string> QueEsAsync(PosDbContext db, EnvioAEleventa envio, CancellationToken ct = default)
    {
        var e = await db.ExistenciasInicialesEnEleventa.AsNoTracking().FirstOrDefaultAsync(x => x.EnvioId == envio.Id, ct);
        if (e is null)
            return "Existencia inicial";
        var v = await db.Variantes.AsNoTracking().Where(x => x.Id == e.VarianteId)
            .Select(x => new { x.Descripcion, x.Producto!.Nombre, x.NombreEnEleventa }).FirstOrDefaultAsync(ct);
        var nombre = v is null
            ? "producto"
            : NombresConEleventa.ConElDeEleventa(NombresConEleventa.DeAqui(v.Nombre, v.Descripcion), v.NombreEnEleventa);
        return $"Existencia inicial: {e.Cantidad} «{nombre}»";
    }

    private static DateTime AlSegundo(DateTime hora) => new(hora.Ticks - hora.Ticks % TimeSpan.TicksPerSecond, DateTimeKind.Utc);
}
