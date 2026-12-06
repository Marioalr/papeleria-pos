using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PapeleriaPos.Datos;
using PapeleriaPos.Nucleo.Turnos;
using PapeleriaPos.Servicio;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// Una caja dada de alta antes de la red cifrada (auditoría 2, 2G): su llave guardada con la huella de antes, sin tipo de equipo. Así se
/// prueba lo que sigue sirviendo a las cajas sin actualizar durante la transición (la identidad versión 1, la regla de antes del celular).
/// </summary>
public static class LlaveDeAntes
{
    /// <summary>Guarda la llave de esa caja en su forma de antes, y el servicio olvida lo que sabía de memoria.</summary>
    public static async Task PonerAsync(WebApplicationFactory<Program> fabrica, Guid cajaId, string llave)
    {
        using (var alcance = fabrica.Services.CreateScope())
        {
            var db = alcance.ServiceProvider.GetRequiredService<PosDbContext>();
            await db.Cajas.Where(c => c.Id == cajaId).ExecuteUpdateAsync(c => c.SetProperty(x => x.LlaveHuella, LlaveCaja.HuellaDeAntes(llave)));
        }
        fabrica.Services.GetService<LlavesDeCajas>()?.Olvidar();
    }
}
