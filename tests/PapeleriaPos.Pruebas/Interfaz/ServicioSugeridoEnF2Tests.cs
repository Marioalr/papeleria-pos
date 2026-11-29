using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using PapeleriaPos.Impresiones.Contratos;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Interfaz.Componentes;
using PapeleriaPos.Pruebas.Servicio;

namespace PapeleriaPos.Pruebas.Interfaz;

/// <summary>
/// F2 sugiere el servicio por el nombre (2026-11-28): una CURP sale con «¿CURP?»; nada se marca ni se elige solo (el dueño: «importante no
/// marcarlas en automático»), y se encuentra buscando el nombre del servicio.
/// </summary>
public sealed class ServicioSugeridoEnF2Tests(ServicioConVariasImpresoras servicio) : IClassFixture<ServicioConVariasImpresoras>
{
    [Fact]
    public async Task La_CURP_sale_con_su_sugerencia_y_no_se_elige_sola()
    {
        var (http, caja, _, _) = await ApiDeImpresoras.AbrirAsync(servicio.Fabrica);
        var ahora = DateTime.UtcNow;
        await ApiDeImpresoras.Leer<object>(await http.PostAsJsonAsync("api/impresiones", ApiDeImpresoras.Trabajo(caja, "curp_GOMA800101HPLRRN09.pdf", 1, ahora, null)));
        await ApiDeImpresoras.Leer<object>(await http.PostAsJsonAsync("api/impresiones", ApiDeImpresoras.Trabajo(caja, "Tarea de español.pdf", 1, ahora, null)));
        await using var servicios = CajaConVariasImpresoras.Servicios(servicio, caja);
        var sesion = await servicios.GetRequiredService<ClienteCaja>().EntrarAsync("cajero", "1111");
        await using var p = new PantallaSinNavegador(servicios);
        await p.AbrirAsync<ImpresionesPorCobrar>(new() { [nameof(ImpresionesPorCobrar.Caja)] = caja, [nameof(ImpresionesPorCobrar.Sesion)] = sesion });

        await p.EsperarAsync(t => t.Contains("Tarea de español.pdf") && t.Contains("curp_GOMA"), "las tarjetas");
        var curp = await p.ElementoAsync(e => e.Atributos.GetValueOrDefault("aria-label") is string l && l.StartsWith("curp_GOMA"), "la de la CURP");
        var tarea = await p.ElementoAsync(e => e.Atributos.GetValueOrDefault("aria-label") is string l && l.StartsWith("Tarea de español"), "la tarea");
        Assert.Contains("¿CURP?", curp.Texto);
        Assert.DoesNotContain("¿", tarea.Texto);
        // Solo sugiere: no queda elegida.
        Assert.Equal("false", curp.Atributos["aria-checked"]);
        Assert.Empty(p.Errores);
    }
}
