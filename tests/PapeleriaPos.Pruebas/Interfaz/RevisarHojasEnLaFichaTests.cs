using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PapeleriaPos.Impresiones;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Interfaz.Componentes;
using PapeleriaPos.Pruebas.Servicio;

namespace PapeleriaPos.Pruebas.Interfaz;

/// <summary>
/// «Revisar hojas» con la flecha (la revisora, 2026-12-09): el chip dice lo que contó la impresora solo al pasar el mouse, y la caja se
/// maneja con el teclado. Con → en la tarjeta, la ficha lo dice en su propio renglón (la regla del dueño del 2026-12-07: lo que se ve al
/// señalar se lee con la flecha). También «Terminó con error». Nombres inventados.
/// </summary>
public sealed class RevisarHojasEnLaFichaTests(ServicioConVariasImpresoras servicio) : IClassFixture<ServicioConVariasImpresoras>
{
    [Fact]
    public async Task Con_la_flecha_la_ficha_dice_lo_que_conto_la_impresora_y_que_hacer()
    {
        var (http, caja, _, _) = await ApiDeImpresoras.AbrirAsync(servicio.Fabrica);
        var foto = ApiDeImpresoras.Trabajo(caja, "Foto lenta de prueba.jpg", 1, DateTime.UtcNow, null);
        var tres = ApiDeImpresoras.Trabajo(caja, "Tres caras de prueba.pdf", 3, DateTime.UtcNow, null);
        var conError = ApiDeImpresoras.Trabajo(caja, "Con error de prueba.pdf", 1, DateTime.UtcNow, null) with { Estado = EstadoTrabajo.TerminoConError };
        foreach (var t in new[] { foto, tres, conError })
            await ApiDeImpresoras.Leer<object>(await http.PostAsJsonAsync("api/impresiones", t));
        await using (var db = servicio.Base())
        {
            (await db.Set<TrabajoImpresion>().SingleAsync(t => t.Id == foto.Id)).AplicarCarasContadas(0);
            (await db.Set<TrabajoImpresion>().SingleAsync(t => t.Id == tres.Id)).AplicarCarasContadas(1);
            await db.SaveChangesAsync();
        }
        await using var servicios = CajaConVariasImpresoras.Servicios(servicio, caja);
        var cliente = servicios.GetRequiredService<ClienteCaja>();
        var sesion = await cliente.EntrarAsync("cajero", "1111");
        await using var p = new PantallaSinNavegador(servicios);
        await p.AbrirAsync<ImpresionesPorCobrar>(new() { [nameof(ImpresionesPorCobrar.Caja)] = caja, [nameof(ImpresionesPorCobrar.Sesion)] = sesion });

        async Task<string> RenglonAsync(Guid id)
        {
            var tarjeta = $"imp-m{id:N}";
            await p.EsperarElementoAsync(tarjeta);
            // La tarjeta solo tiene el chip.
            Assert.DoesNotContain("Si salió completa", PantallaSinNavegador.Limpio((await p.PorIdAsync(tarjeta)).Texto));
            await p.TeclaAsync(tarjeta, "ArrowRight");
            await p.EsperarElementoAsync($"imp-por-hoja-m{id:N}");
            var renglon = PantallaSinNavegador.Limpio((await p.PorIdAsync($"imp-revisar-m{id:N}")).Texto);
            Assert.Contains(renglon, PantallaSinNavegador.Limpio((await p.PorIdAsync($"imp-por-hoja-m{id:N}")).Texto));
            await p.TeclaAsync(tarjeta, "ArrowLeft");
            return renglon;
        }

        Assert.Equal("La impresora contó 0 de 1 caras. Si salió completa, cóbrala como siempre; si no salió nada, márcala como no vendida.",
            await RenglonAsync(foto.Id));
        Assert.Equal("La impresora contó 1 de 3 caras. Si salió completa, cóbrala como siempre; si faltaron caras, cobra lo que salió.",
            await RenglonAsync(tres.Id));
        Assert.Equal("La impresora lo detuvo (atasco o cancelación): revisa cuántas hojas salieron", await RenglonAsync(conError.Id));
        Assert.Empty(p.Errores);
    }
}
