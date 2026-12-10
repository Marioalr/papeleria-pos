using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Datos;
using PapeleriaPos.Nucleo.Turnos;

namespace PapeleriaPos.Servicio;

/// <summary>
/// Las llaves de las cajas dadas de alta, en memoria (entrega 5, parte 2: nada pesado dentro de una petición): cada llamada de
/// una caja (el latido cada 5 s, el aviso, el cobro) ya no lee la base para saber qué caja es. Dar de alta, quitar un equipo o
/// estrenar llave las olvida al momento (<see cref="Olvidar"/>); lo que cambie otro programa en la base, a lo más en <see cref="Vigencia"/>.
/// Una llave que no es de ninguna caja no se recuerda: se vuelve a buscar cada vez.
/// <para>
/// La huella se busca en sus dos formas (<see cref="LlaveCaja.Guardadas"/>; auditoría 2, A6-12): la de antes y la nueva. Lo que se
/// recuerda dice cuál era (<see cref="Conocida.DeAntes"/>): una llave de antes no da una sesión y, por TLS, solo sirve para estrenar la nueva.
/// </para>
/// </summary>
public sealed class LlavesDeCajas
{
    public static readonly TimeSpan Vigencia = TimeSpan.FromMinutes(2);

    /// <summary>
    /// La caja de una llave, si su huella guardada es de la forma de antes y si es la principal de esta instalación (cerrada la transición,
    /// su llave de antes le sigue sirviendo solo desde esta misma PC, para estrenar la nueva).
    /// </summary>
    public sealed record Conocida(Guid Caja, bool DeAntes, bool EsPrincipal = false);

    /// <summary>Por la huella de antes de la llave: una por llave, sea cual sea la forma en que está guardada.</summary>
    private readonly ConcurrentDictionary<string, (Conocida Caja, long Desde)> _conocidas = new();

    /// <summary>La caja activa de esa llave; vacía si no es de ninguna.</summary>
    public async Task<Conocida?> CajaAsync(PosDbContext db, string llave, CancellationToken ct = default)
    {
        var guardadas = LlaveCaja.Guardadas(llave);
        var clave = guardadas[0];
        if (_conocidas.TryGetValue(clave, out var conocida) && Stopwatch.GetElapsedTime(conocida.Desde) < Vigencia)
            return conocida.Caja;
        var encontrada = await BuscarAsync(db, guardadas, ct);
        if (encontrada is { } caja)
            _conocidas[clave] = (caja, Stopwatch.GetTimestamp());
        else
            _conocidas.TryRemove(clave, out _);
        return encontrada;
    }

    /// <summary>Sin memoria: la caja activa con alguna de esas huellas (las formas de una misma llave).</summary>
    public static async Task<Conocida?> BuscarAsync(PosDbContext db, string[] guardadas, CancellationToken ct = default) =>
        await db.Cajas.AsNoTracking().Where(c => c.LlaveHuella != null && guardadas.Contains(c.LlaveHuella) && c.Activa)
            .Select(c => new { c.Id, c.LlaveHuella, c.EsPrincipal }).SingleOrDefaultAsync(ct) is { } caja
            ? new Conocida(caja.Id, LlaveCaja.EsDeAntes(caja.LlaveHuella!), caja.EsPrincipal)
            : null;

    /// <summary>Cambió el equipo de una caja (alta, quitar, estrenar llave) o la base entera: se vuelven a leer.</summary>
    public void Olvidar() => _conocidas.Clear();
}
