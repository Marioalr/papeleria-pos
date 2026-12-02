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

    [Fact]
    public async Task Con_S_se_marca_como_servicio_con_lo_cobrado_y_se_puede_quitar()
    {
        var (http, caja, _, _) = await ApiDeImpresoras.AbrirAsync(servicio.Fabrica);
        var curp = ApiDeImpresoras.Trabajo(caja, "curp_GOMA800101HPLRRN10.pdf", 1, DateTime.UtcNow, null);
        await ApiDeImpresoras.Leer<object>(await http.PostAsJsonAsync("api/impresiones", curp));
        await using var servicios = CajaConVariasImpresoras.Servicios(servicio, caja);
        var cliente = servicios.GetRequiredService<ClienteCaja>();
        var sesion = await cliente.EntrarAsync("cajero", "1111");
        await using var p = new PantallaSinNavegador(servicios);
        await p.AbrirAsync<ImpresionesPorCobrar>(new() { [nameof(ImpresionesPorCobrar.Caja)] = caja, [nameof(ImpresionesPorCobrar.Sesion)] = sesion });
        var tarjeta = $"imp-m{curp.Id:N}";
        await p.EsperarElementoAsync(tarjeta);

        // S en la tarjeta: el cuadro, con la CURP ya elegida (la sugerencia).
        await p.TeclaAsync(tarjeta, "s");
        Assert.Equal("curp", (await p.EsperarElementoAsync("imp-servicio-tipo")).Valor);
        // La CURP tiene producto (CURP), pero en esta base no está: se cobrará en «Impresiones», y lo dice (2026-12-02).
        Assert.Contains("CURP no está en el catálogo: se cobrará en Impresiones.", PantallaSinNavegador.Limpio(await p.TextoAsync()));
        // Sin lo cobrado no se guarda.
        await p.EscribirAsync("imp-servicio-cobrado", "");
        await p.TeclaAsync("imp-servicio-cobrado", "Enter");
        await p.EsperarAsync(t => t.Contains("Escribe cuánto se cobró"), "que falta lo cobrado");
        await p.EscribirAsync("imp-servicio-cobrado", "10");
        await p.TeclaAsync("imp-servicio-cobrado", "Enter");

        // De vuelta en las tarjetas, con el cursor en la suya (revisión del PR #242: se perdía): marcada, elegida y a $10.
        var pagina = (PaginaQueContesta)servicios.GetRequiredService<Microsoft.JSInterop.IJSRuntime>();
        await CajaConVariasImpresoras.EsperarAsync(() => Task.FromResult(pagina.Llamadas.Any(l => l.Funcion == "enfocar" && Equals(l.Argumentos?[0], $"#{tarjeta}"))),
            "el cursor en su tarjeta");
        await CajaConVariasImpresoras.EsperarAsync(async () => (await cliente.ImpresionesPorCobrarAsync(caja.SucursalId, sesion.UsuarioId))
            .Single(t => t.Id == curp.Id).Servicio is { CobradoCentavos: 1000 }, "la CURP marcada");
        await p.EsperarAsync(t => !t.Contains("Qué servicio"), "las tarjetas otra vez");
        var marcada = await p.EsperarElementoAsync(tarjeta);
        Assert.Equal("true", marcada.Atributos["aria-checked"]);
        Assert.DoesNotContain("¿CURP?", marcada.Texto);
        Assert.Contains("$10", marcada.Texto);

        // Otra vez S: el cuadro con lo de antes y «Quitar el servicio».
        await p.TeclaAsync(tarjeta, "S");
        await p.EsperarElementoAsync("imp-servicio-quitar");
        Assert.Equal("10", (await p.PorIdAsync("imp-servicio-cobrado")).Valor);
        var antesDeQuitar = pagina.Llamadas.Count;
        await p.OprimirAsync(await p.PorIdAsync("imp-servicio-quitar"));
        await CajaConVariasImpresoras.EsperarAsync(async () => (await cliente.ImpresionesPorCobrarAsync(caja.SucursalId, sesion.UsuarioId))
            .Single(t => t.Id == curp.Id).Servicio is null, "el servicio quitado");
        await CajaConVariasImpresoras.EsperarAsync(() => Task.FromResult(pagina.Llamadas.Skip(antesDeQuitar)
            .Any(l => l.Funcion == "enfocar" && Equals(l.Argumentos?[0], $"#{tarjeta}"))), "el cursor en su tarjeta al quitarlo");
        // Esc en el cuadro regresa sin guardar.
        await p.EsperarElementoAsync(tarjeta);
        await p.TeclaAsync(tarjeta, "s");
        await p.EsperarElementoAsync("imp-servicio-tipo");
        await p.TeclaAsync("imp-servicio-nota", "Escape");
        await p.EsperarElementoAsync(tarjeta);
        Assert.Empty(p.Errores);
    }
}
