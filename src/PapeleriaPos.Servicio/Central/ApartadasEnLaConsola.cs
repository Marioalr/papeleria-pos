using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Datos.Central;
using PapeleriaPos.Nucleo;

namespace PapeleriaPos.Servicio.Central;

/// <summary>
/// El verbo <c>central-apartadas</c> (docs/propuestas/central-subida-y-cuadre.md, «Lo que contesta el central»): en la máquina del central,
/// las réplicas apartadas de cada sucursal, y borrar una a mano. Nunca se borra nada solo: con el tope de apartadas, la sucursal espera
/// (503) hasta que alguien borre las que ya no sirven.
/// <code>
/// PapeleriaPos.Servicio central-apartadas                                        las lista
/// PapeleriaPos.Servicio central-apartadas --borrar &lt;sucursal&gt; &lt;carpeta&gt;      borra una (pide escribir la carpeta otra vez)
/// </code>
/// La época sigue en <c>EpocasApartadas</c> (un lote tarde de ella se sigue rechazando); solo se le quita la carpeta y se anota cuándo se
/// borró.
/// </summary>
public static class ApartadasEnLaConsola
{
    public const string Verbo = "central-apartadas";
    public const string OpcionBorrar = "--borrar";

    public static async Task<int> CorrerAsync(IConfiguration configuracion, string[] argumentos, TextReader entrada, TextWriter salida, TextWriter errores)
    {
        var carpeta = RutasServicio.CarpetaDeDatos(configuracion);
        ModoCentral.PrepararCarpeta(carpeta);
        await CentralDbContext.PrepararAsync(carpeta);
        var replicas = new ReplicasDelCentral(carpeta);
        await using var db = new CentralDbContext(CentralDbContext.Opciones(carpeta));
        static string Hora(DateTime utc) => $"{HoraMexico.ALocal(utc):yyyy-MM-dd HH:mm}";

        switch (argumentos)
        {
            case []:
                var sucursales = await db.Sucursales.OrderBy(s => s.Nombre).ToListAsync();
                var alguna = false;
                foreach (var s in sucursales)
                    foreach (var (relativa, apartadaUtc, bytes) in replicas.ListarApartadas(s.Id))
                    {
                        alguna = true;
                        await salida.WriteLineAsync($"- {s.Nombre} ({s.Id}): {Path.GetFileName(relativa)}, apartada {Hora(apartadaUtc)}, "
                            + $"{bytes / 1024 / 1024} MB, en {relativa}");
                    }
                await salida.WriteLineAsync(alguna
                    ? $"Para borrar una: {Verbo} {OpcionBorrar} <sucursal> <carpeta>. Nunca se borran solas."
                    : "No hay réplicas apartadas.");
                return 0;
            case [OpcionBorrar, var sucursalTexto, var nombre] when Guid.TryParse(sucursalTexto, out var sucursal):
                if (!replicas.ListarApartadas(sucursal).Any(a => Path.GetFileName(a.Carpeta) == nombre))
                {
                    await errores.WriteLineAsync($"La sucursal {sucursal} no tiene una réplica apartada «{nombre}». No se borró nada.");
                    return 1;
                }
                await salida.WriteLineAsync($"Se va a borrar la réplica apartada «{nombre}» de la sucursal {sucursal}, sin forma de recuperarla. "
                    + "Para confirmar, escribe otra vez el nombre de la carpeta:");
                if (await entrada.ReadLineAsync() is not { } confirmacion || confirmacion.Trim() != nombre)
                {
                    await errores.WriteLineAsync("No coincide. No se borró nada.");
                    return 1;
                }
                replicas.BorrarApartada(sucursal, nombre);
                foreach (var epoca in await db.EpocasApartadas.Where(e => e.SucursalId == sucursal).ToListAsync())
                    if (epoca.Carpeta is { } guardada && Path.GetFileName(guardada) == nombre)
                    {
                        epoca.Carpeta = null;
                        epoca.BorradaUtc = DateTime.UtcNow;
                    }
                await db.SaveChangesAsync();
                await salida.WriteLineAsync($"Se borró la réplica apartada «{nombre}».");
                return 0;
            default:
                await errores.WriteLineAsync($"Uso: {Verbo} [{OpcionBorrar} <sucursal> <carpeta>]. No se hizo nada.");
                return 2;
        }
    }
}
