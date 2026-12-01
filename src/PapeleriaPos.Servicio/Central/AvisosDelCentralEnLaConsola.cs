using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Datos.Central;
using PapeleriaPos.Nucleo;

namespace PapeleriaPos.Servicio.Central;

/// <summary>
/// El verbo <c>central-avisos</c> (docs/propuestas/central-subida-y-cuadre.md, «Lo que contesta el central»): en la máquina del central,
/// cómo va cada sucursal (su época, su último lote, si espera a que se actualice el central y cuántas filas se le quitaron por chocar) y
/// los avisos para el dueño, los más nuevos primero. Hasta que exista el panel (6.3), así se ven. Sin llaves ni códigos.
/// </summary>
public static class AvisosDelCentralEnLaConsola
{
    public const string Verbo = "central-avisos";

    /// <summary>Cuántos avisos muestra.</summary>
    public const int Cuantos = 50;

    public static async Task<int> CorrerAsync(IConfiguration configuracion, TextWriter salida)
    {
        var carpeta = RutasServicio.CarpetaDeDatos(configuracion);
        ModoCentral.PrepararCarpeta(carpeta);
        await CentralDbContext.PrepararAsync(carpeta);
        await using var db = new CentralDbContext(CentralDbContext.Opciones(carpeta));
        static string Hora(DateTime? utc) => utc is { } u ? $"{HoraMexico.ALocal(u):yyyy-MM-dd HH:mm}" : "nunca";

        var sucursales = await db.Sucursales.OrderBy(s => s.Nombre).ToListAsync();
        await salida.WriteLineAsync(sucursales.Count == 0 ? "Ninguna sucursal enlazada." : "Sucursales:");
        foreach (var s in sucursales)
        {
            var quitadas = await db.FilasQuitadas.CountAsync(f => f.SucursalId == s.Id);
            await salida.WriteLineAsync($"- {s.Nombre} ({s.Id}): época {s.Epoca?.ToString() ?? "ninguna"} desde {Hora(s.EpocaDesdeUtc)}, "
                + $"último lote {Hora(s.UltimoLoteUtc)}, {quitadas} filas quitadas por chocar.");
            if (s.EsperaDesdeUtc is { } desde)
                await salida.WriteLineAsync($"  Espera a que se actualice el central desde {Hora(desde)} ({s.EsperaLote}): {s.EsperaMotivo}");
        }
        var avisos = await db.Avisos.OrderByDescending(a => a.UltimaUtc).ThenByDescending(a => a.Id).Take(Cuantos).ToListAsync();
        await salida.WriteLineAsync(avisos.Count == 0 ? "Sin avisos." : $"Avisos (los {Cuantos} más nuevos, en hora del centro de México):");
        foreach (var a in avisos)
            await salida.WriteLineAsync($"- {Hora(a.FechaUtc)}"
                + (a.Veces > 1 ? $" (y {a.Veces - 1} veces más, la última {Hora(a.UltimaUtc)})" : "")
                + (a.ResueltoUtc is { } resuelto ? $" [ya no pasa desde {Hora(resuelto)}]" : "") + $": {a.Texto}");
        return 0;
    }
}
