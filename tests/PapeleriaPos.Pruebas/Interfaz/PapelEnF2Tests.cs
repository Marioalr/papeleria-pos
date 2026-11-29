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
}
