using System.Net.Http.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using PapeleriaPos.Datos;
using PapeleriaPos.Impresiones.Contratos;
using PapeleriaPos.Impresiones.Medicion;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Interfaz.Componentes;
using PapeleriaPos.Pruebas.Servicio;

namespace PapeleriaPos.Pruebas.Interfaz;

/// <summary>
/// El papel de cada impresión en F2 (el dueño, 2026-11-29: «si detectó cartulina pero no fue así, rápidamente elijo el papel correcto»): P en la
/// tarjeta (o su botón «Papel») abre la lista de papeles, Enter cambia el papel y su precio se vuelve a calcular; Esc regresa sin cambiar nada.
/// </summary>
public sealed class PapelEnF2Tests(ServicioConVariasImpresoras servicio) : IClassFixture<ServicioConVariasImpresoras>
{
    [Fact]
    public async Task Con_P_se_elige_el_papel_correcto_y_cambia_su_precio()
    {
        var (http, caja, _, _) = await ApiDeImpresoras.AbrirAsync(servicio.Fabrica);
        await using (var db = servicio.Base())
        {
            var registro = ImpresionesDelPos.Registro(db);
            var costos = await registro.CostosAsync(caja.SucursalId);
            costos.PaperFor(PaperSize.Carta, "Normal")!.PackPrice = 100;
            costos.PaperFor(PaperSize.Carta, "Cartulina")!.PackPrice = 1500;
            await registro.GuardarCostosAsync(caja.SucursalId, costos);
        }
        var trabajo = ApiDeImpresoras.Trabajo(caja, "Invitaciones.pdf", 3, DateTime.UtcNow, null);
        await ApiDeImpresoras.Leer<object>(await http.PostAsJsonAsync("api/impresiones", trabajo));
        await using var servicios = CajaConVariasImpresoras.Servicios(servicio, caja);
        var cliente = servicios.GetRequiredService<ClienteCaja>();
        var sesion = await cliente.EntrarAsync("cajero", "1111");
        await using var p = new PantallaSinNavegador(servicios);
        await p.AbrirAsync<ImpresionesPorCobrar>(new() { [nameof(ImpresionesPorCobrar.Caja)] = caja, [nameof(ImpresionesPorCobrar.Sesion)] = sesion });
        var tarjeta = $"imp-m{trabajo.Id:N}";
        await p.EsperarElementoAsync(tarjeta);
        async Task<ImpresionPorCobrarDto> Leida() => (await cliente.ImpresionesPorCobrarAsync(caja.SucursalId, sesion.UsuarioId)).Single(t => t.Id == trabajo.Id);
        var antes = await Leida();

        // P: la lista de papeles, empezando en uno de su tamaño. Esc regresa sin cambiar nada.
        await p.TeclaAsync(tarjeta, "p");
        var lista = await p.EsperarElementoAsync("imp-papel-elegir");
        Assert.True(lista.Atributos.ContainsKey("data-solo-flechas"));
        await p.TeclaAsync("imp-papel-elegir", "Escape");
        await p.EsperarElementoAsync(tarjeta);
        Assert.Equal(antes.PrecioCentavos, (await Leida()).PrecioCentavos);

        // Otra vez, ahora cartulina: Enter la cambia y su precio sube.
        await p.TeclaAsync(tarjeta, "P");
        lista = await p.EsperarElementoAsync("imp-papel-elegir");
        await p.DispararAsync(lista, "onchange", new ChangeEventArgs { Value = "Carta|Cartulina" });
        await p.TeclaAsync("imp-papel-elegir", "Enter");
        await CajaConVariasImpresoras.EsperarAsync(async () => (await Leida()).TipoPapel == "Cartulina", "el papel cambiado");
        Assert.True((await Leida()).PrecioCentavos > antes.PrecioCentavos);
        await p.EsperarElementoAsync(tarjeta);
        Assert.Empty(p.Errores);
    }

    /// <summary>
    /// Su precio por hoja (el dueño, 2026-11-29: «al lateral, similar a como ahora puedes ver variantes de productos con flecha al lado»): → en la
    /// tarjeta lo despliega abajo (el total entre sus hojas) y ← lo cierra; la flecha de la tarjeta hace lo mismo.
    /// </summary>
    [Fact]
    public async Task Con_la_flecha_se_ve_su_precio_por_hoja()
    {
        var (http, caja, _, _) = await ApiDeImpresoras.AbrirAsync(servicio.Fabrica);
        var trabajo = ApiDeImpresoras.Trabajo(caja, "Constancia de prueba.pdf", 3, DateTime.UtcNow, null);
        await ApiDeImpresoras.Leer<object>(await http.PostAsJsonAsync("api/impresiones", trabajo));
        await using var servicios = CajaConVariasImpresoras.Servicios(servicio, caja);
        var cliente = servicios.GetRequiredService<ClienteCaja>();
        var sesion = await cliente.EntrarAsync("cajero", "1111");
        await using var p = new PantallaSinNavegador(servicios);
        await p.AbrirAsync<ImpresionesPorCobrar>(new() { [nameof(ImpresionesPorCobrar.Caja)] = caja, [nameof(ImpresionesPorCobrar.Sesion)] = sesion });
        var tarjeta = $"imp-m{trabajo.Id:N}";
        await p.EsperarElementoAsync(tarjeta);
        var leida = (await cliente.ImpresionesPorCobrarAsync(caja.SucursalId, sesion.UsuarioId)).Single(t => t.Id == trabajo.Id);
        Assert.Equal(3, leida.Hojas);

        await p.TeclaAsync(tarjeta, "ArrowRight");
        var desglose = await p.EsperarElementoAsync($"imp-por-hoja-m{trabajo.Id:N}");
        Assert.Contains($"{Formato.Dinero(leida.PrecioCentavos / 3)} por hoja (3 hojas)", PantallaSinNavegador.Limpio(desglose.Texto));
        Assert.Equal("false", (await p.PorIdAsync(tarjeta)).Atributos["aria-checked"]);
        await p.TeclaAsync(tarjeta, "ArrowLeft");
        await CajaConVariasImpresoras.EsperarAsync(async () => (await p.LeerAsync()).Elementos.All(e => e.Id != $"imp-por-hoja-m{trabajo.Id:N}"),
            "que se cierre");
        // La flecha de la tarjeta, con el mouse.
        await p.OprimirAsync(await p.PorIdAsync($"imp-desglose-m{trabajo.Id:N}"));
        await p.EsperarElementoAsync($"imp-por-hoja-m{trabajo.Id:N}");
        Assert.Empty(p.Errores);
    }
}
