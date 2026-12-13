using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PapeleriaPos.Datos;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Servicio;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// El «Interruptor con eleventa» de una prueba de la base, sin el servicio (terminar el puente, sección 6): el estado que la prueba le pone.
/// Cuenta los guardados que lo recorren.
/// </summary>
internal sealed class InterruptorDePrueba(EstadoDelInterruptor estado = EstadoDelInterruptor.Prendido, bool daDeAlta = true) : IInterruptorConEleventa
{
    public EstadoDelInterruptor Estado { get; set; } = estado;

    public bool DaDeAlta { get; set; } = daDeAlta;

    public int Guardados { get; private set; }

    public string NoSeGuardo() => TextosDelInterruptor.NoSeGuardo(null, Estado);

    public void Guardo() => Guardados++;
}

/// <summary>El interruptor del servicio de una prueba.</summary>
internal static class InterruptorDelServicio
{
    /// <summary>El interruptor del servicio.</summary>
    public static InterruptorConEleventa Interruptor(this ServicioDePrueba servicio) =>
        servicio.Fabrica.Services.GetRequiredService<InterruptorConEleventa>();

    /// <summary>
    /// Lo prende como si alguien lo hubiera prendido en Productos, sin leer eleventa ni pedir permisos (lo de prenderlo de verdad lo prueba
    /// <see cref="InterruptorApiTests"/>). En la primera caja de la sucursal de la instalación.
    /// </summary>
    public static async Task PrenderAsync(this ServicioDePrueba servicio, PantallaDelInterruptor pantalla = PantallaDelInterruptor.Productos)
    {
        await using var db = servicio.Base();
        var sucursal = await IdentidadDeLaInstalacion.SucursalRequeridaAsync(db);
        var caja = await db.Cajas.AsNoTracking().Where(c => c.SucursalId == sucursal).OrderBy(c => c.Serie).Select(c => c.Id).FirstAsync();
        servicio.Interruptor().PrenderParaPruebas(sucursal, caja, pantalla);
    }
}

/// <summary>
/// La lectura de eleventa de antes de prender el interruptor, de mentiras: contesta lo que la prueba dice y, si se pide, espera a que la
/// prueba la suelte (para probar Esc mientras lee, o una lectura que tarda).
/// </summary>
internal sealed class LecturaParaPrenderDePrueba(ComoSeLeyo como = ComoSeLeyo.Leida, string? porque = null) : ILecturaParaPrender
{
    private int _lecturas;

    /// <summary>Si está, la lectura espera a que la prueba lo complete.</summary>
    public TaskCompletionSource? Soltar { get; set; }

    public ComoSeLeyo Como { get; set; } = como;

    public int Lecturas => _lecturas;

    public async Task<(ComoSeLeyo Como, string? Porque)> LeerParaPrenderAsync(CancellationToken ct)
    {
        Interlocked.Increment(ref _lecturas);
        if (Soltar is { } soltar)
            await soltar.Task.WaitAsync(ct);
        return (Como, Como == ComoSeLeyo.Leida ? null : porque ?? "eleventa no contesta");
    }

    public DateTime? UltimaBuenaUtc { get; set; }

    public DateTime? SinLeerDesdeUtc { get; set; }
}
