using PapeleriaPos.Nucleo;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// Para las pruebas que dicen «hoy» por la API: el servicio usa la hora de la máquina, como la prueba. Si faltan menos de 3 minutos para la
/// medianoche de México, espera a que pase: así el día de la prueba y el del servicio no cambian a la mitad. Y si la prueba anota algo «de hace
/// un rato» que después debe salir como de hoy, también espera a que haya pasado ese rato desde la medianoche.
/// </summary>
internal static class LejosDeLaMedianoche
{
    public static readonly TimeSpan Margen = TimeSpan.FromMinutes(3);

    /// <summary>
    /// Lo más que una prueba puede pedir hacia atrás. El CI corta las pruebas si en 10 minutos ninguna empieza ni termina
    /// (<c>--blame-hang-timeout 10m</c> en pruebas.yml): con los 3 minutos antes de la medianoche y estos 5 después, la espera más larga es
    /// de unos 8. Lo que se lee con su hora no debe ir más atrás que esto.
    /// </summary>
    public static readonly TimeSpan AtrasMaximo = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Hoy en México, con por lo menos <see cref="Margen"/> antes de que cambie y, si se pide, por lo menos <paramref name="atras"/> (y 2 s)
    /// después de que empezó: lo anotado hasta <paramref name="atras"/> antes de ahora también es de hoy.
    /// </summary>
    public static async Task<DateOnly> HoyAsync(TimeSpan atras = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(atras, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(atras, AtrasMaximo);
        var ahora = HoraMexico.ALocal(DateTime.UtcNow);
        var falta = ahora.Date.AddDays(1) - ahora;
        if (falta < Margen)
        {
            await Task.Delay(falta + TimeSpan.FromSeconds(2));
            ahora = HoraMexico.ALocal(DateTime.UtcNow);
        }
        var yaPaso = ahora - ahora.Date;
        if (atras > TimeSpan.Zero && yaPaso < atras + TimeSpan.FromSeconds(2))
            await Task.Delay(atras + TimeSpan.FromSeconds(2) - yaPaso);
        return DateOnly.FromDateTime(HoraMexico.ALocal(DateTime.UtcNow));
    }
}
