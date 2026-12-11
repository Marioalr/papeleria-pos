using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PapeleriaPos.Servicio;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// Lo que se escribió como usuario al llegar al tope de PIN malos de un aparato se anota en el registro y en la bitácora solo si es un usuario
/// de la tienda (auditoría 2, A6-19): quien escribe su PIN en el lugar del usuario lo dejaba anotado en los dos.
/// </summary>
public class UsuarioEscritoAlFallarElPinTests
{
    /// <summary>Gasta los intentos de ese aparato: llega al tope.</summary>
    private static void Gastar(IntentosPorAparato intentos, string aparato)
    {
        while (intentos.Intentar(aparato))
        {
        }
    }

    [Fact]
    public async Task Lo_escrito_como_usuario_solo_se_anota_si_es_un_usuario_de_la_tienda()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync();
        var registro = new RegistroDePrueba<IntentosPorAparato>();
        var intentos = new IntentosPorAparato(servicio.Fabrica.Services.GetRequiredService<IServiceScopeFactory>(), registro, TimeProvider.System);

        // Escribió su PIN donde va el usuario.
        Gastar(intentos, "10.0.0.5");
        await intentos.FueMaloAsync("10.0.0.5", "482913");
        // Y en otro aparato, un usuario de la tienda (como lo busca la entrada: sin espacios ni mayúsculas).
        Gastar(intentos, "10.0.0.6");
        await intentos.FueMaloAsync("10.0.0.6", " Dueno ");

        await using var db = servicio.Base();
        var detalles = await db.Bitacora.AsNoTracking().Where(b => b.Detalle.StartsWith("Demasiados PIN malos")).Select(b => b.Detalle).ToListAsync();
        Assert.Equal(2, detalles.Count);
        Assert.DoesNotContain(detalles, d => d.Contains("482913"));
        Assert.Contains(detalles, d => d.Contains("aparato 10.0.0.5 (el último, con un usuario que no es de la tienda)"));
        Assert.Contains(detalles, d => d.Contains("aparato 10.0.0.6 (el último, con el usuario «dueno»)"));
        Assert.DoesNotContain(registro.Entradas, e => e.Mensaje.Contains("482913"));
        Assert.Contains(registro.Entradas, e => e.Mensaje.Contains("10.0.0.5 (el último, con un usuario que no es de la tienda)"));
        Assert.Contains(registro.Entradas, e => e.Mensaje.Contains("10.0.0.6 (el último, con el usuario «dueno»)"));
    }
}
