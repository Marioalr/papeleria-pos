using PapeleriaPos.Nucleo;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// Para las pruebas que dicen «hoy» por la API: el servicio usa la hora de la máquina, como la prueba. Si faltan menos de 3 minutos para la
/// medianoche de México, espera a que pase: así el día de la prueba y el del servicio no cambian a la mitad.
/// </summary>
internal static class LejosDeLaMedianoche
{
    public static readonly TimeSpan Margen = TimeSpan.FromMinutes(3);

    /// <summary>Hoy en México, con por lo menos <see cref="Margen"/> antes de que cambie.</summary>
    public static async Task<DateOnly> HoyAsync()
    {
        var ahora = HoraMexico.ALocal(DateTime.UtcNow);
        var falta = ahora.Date.AddDays(1) - ahora;
        if (falta < Margen)
            await Task.Delay(falta + TimeSpan.FromSeconds(2));
        return DateOnly.FromDateTime(HoraMexico.ALocal(DateTime.UtcNow));
    }
}
