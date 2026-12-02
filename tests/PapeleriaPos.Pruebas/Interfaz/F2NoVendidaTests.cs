using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using PapeleriaPos.Impresiones;
using PapeleriaPos.Impresiones.Contratos;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Interfaz.Componentes;
using PapeleriaPos.Pruebas.Servicio;

namespace PapeleriaPos.Pruebas.Interfaz;

/// <summary>
/// «No vendida» en F2 con el teclado (revisión de #306): la tarjeta sale al momento y el cursor pasa a la de al lado (la siguiente; si era
/// la última, la de antes; si ya no hay, a «Cotizar»), sin quedarse en nada. Si estaba elegida deja el total. Si la caja principal no la
/// acepta, se queda y lo dice. Con su propio servicio: solo estas impresiones.
/// </summary>
public sealed class F2NoVendidaTests(ServicioConVariasImpresoras servicio) : IClassFixture<ServicioConVariasImpresoras>
{
    [Fact]
    public async Task El_cursor_pasa_a_la_de_al_lado_y_la_elegida_deja_el_total()
    {
        var (http, caja, _, _) = await ApiDeImpresoras.AbrirAsync(servicio.Fabrica);
        // Tres en su propio lote (a 5 minutos una de la otra): la más nueva arriba.
        var ahora = DateTime.UtcNow;
        var nueva = ApiDeImpresoras.Trabajo(caja, "Nueva.pdf", 1, ahora, null);
        var enMedio = ApiDeImpresoras.Trabajo(caja, "En medio.pdf", 1, ahora.AddMinutes(-5), null);
        var vieja = ApiDeImpresoras.Trabajo(caja, "Vieja.pdf", 1, ahora.AddMinutes(-10), null);
        foreach (var t in new[] { nueva, enMedio, vieja })
            await ApiDeImpresoras.Leer<object>(await http.PostAsJsonAsync("api/impresiones", t));

        var pagina = new PaginaQueContesta();
        var conexion = new ConexionCaja { Servicio = new Uri("http://localhost/"), CajaId = caja.Id };
        await using var servicios = new ServiceCollection().AddSingleton(conexion)
            .AddSingleton(new ClienteCaja(servicio.Fabrica.CreateClient(), conexion)).AddSingleton<IJSRuntime>(pagina).BuildServiceProvider();
        var cliente = servicios.GetRequiredService<ClienteCaja>();
        var sesion = await cliente.EntrarAsync("cajero", "1111");
        await using var p = new PantallaSinNavegador(servicios);
        await p.AbrirAsync<ImpresionesPorCobrar>(new() { [nameof(ImpresionesPorCobrar.Caja)] = caja, [nameof(ImpresionesPorCobrar.Sesion)] = sesion });
        string Tarjeta(TrabajoMedidoDto t) => $"imp-m{t.Id:N}";
        await p.EsperarElementoAsync(Tarjeta(vieja));
        var ids = (await p.LeerAsync()).Elementos.Where(e => e.Atributos.ContainsKey("data-tarjeta")).Select(e => e.Id).ToList();
        Assert.Equal([Tarjeta(nueva), Tarjeta(enMedio), Tarjeta(vieja)], ids);

        async Task NoVendidaAsync(TrabajoMedidoDto t, string cursor)
        {
            var antes = pagina.Llamadas.Count;
            await p.OprimirAsync(await p.PorIdAsync($"no-vendida-{t.Id:N}"));
            await p.OprimirAsync(await p.BotonAsync("Marcar no vendida"));
            await CajaConVariasImpresoras.EsperarAsync(async () => (await p.LeerAsync()).Elementos.All(e => e.Id != Tarjeta(t)), "que salga");
            await CajaConVariasImpresoras.EsperarAsync(() => Task.FromResult(pagina.Llamadas.Skip(antes).Any(l => l.Funcion == "enfocar"
                && Equals(l.Argumentos?[0], cursor))), $"el cursor en {cursor}");
        }

        // La de en medio, elegida con Espacio: al marcarla deja el total y el cursor va a la siguiente (la vieja).
        await p.TeclaAsync(Tarjeta(enMedio), " ");
        Assert.Contains("1 elegidas", PantallaSinNavegador.Limpio(await p.TextoAsync()));
        await NoVendidaAsync(enMedio, $"#{Tarjeta(vieja)}");
        Assert.Contains("0 elegidas · $0.00", PantallaSinNavegador.Limpio(await p.TextoAsync()));
        // La última: a la de antes.
        await NoVendidaAsync(vieja, $"#{Tarjeta(nueva)}");
        // La única: a «Cotizar» (la vista de siempre no tiene barra para buscar).
        await NoVendidaAsync(nueva, "#imp-cotizar");
        Assert.Contains("No hay impresiones por cobrar.", await p.TextoAsync());
        Assert.Empty(p.Errores);
    }

    [Fact]
    public async Task Si_la_caja_principal_no_la_acepta_se_queda_y_lo_dice()
    {
        var (http, caja, _, _) = await ApiDeImpresoras.AbrirAsync(servicio.Fabrica);
        var trabajo = ApiDeImpresoras.Trabajo(caja, "Ya resuelta.pdf", 1, DateTime.UtcNow, null);
        await ApiDeImpresoras.Leer<object>(await http.PostAsJsonAsync("api/impresiones", trabajo));

        var conexion = new ConexionCaja { Servicio = new Uri("http://localhost/"), CajaId = caja.Id };
        await using var servicios = new ServiceCollection().AddSingleton(conexion)
            .AddSingleton(new ClienteCaja(servicio.Fabrica.CreateClient(), conexion)).AddSingleton<IJSRuntime>(new PaginaQueContesta()).BuildServiceProvider();
        var cliente = servicios.GetRequiredService<ClienteCaja>();
        var sesion = await cliente.EntrarAsync("cajero", "1111");
        await using var p = new PantallaSinNavegador(servicios);
        await p.AbrirAsync<ImpresionesPorCobrar>(new() { [nameof(ImpresionesPorCobrar.Caja)] = caja, [nameof(ImpresionesPorCobrar.Sesion)] = sesion });
        await p.EsperarElementoAsync($"imp-m{trabajo.Id:N}");
        await p.OprimirAsync(await p.PorIdAsync($"no-vendida-{trabajo.Id:N}"));
        // Mientras tanto, otra caja ya la marcó: la caja principal no la acepta.
        await cliente.NoVendidaAsync(trabajo.Id, new SolicitudNoVendida(sesion.UsuarioId, MotivoNoVendida.NoEraLoQueQueria, ""));

        await p.OprimirAsync(await p.BotonAsync("Marcar no vendida"));

        var texto = PantallaSinNavegador.Limpio(await p.TextoAsync());
        Assert.Contains("ya no está por cobrar", texto);
        Assert.Contains("Marcar como no vendida", texto);
        Assert.Empty(p.Errores);
    }
}
