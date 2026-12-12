using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Interfaz.Componentes;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Pruebas.Servicio;

namespace PapeleriaPos.Pruebas.Interfaz;

/// <summary>
/// F2 con una impresión que lleva un ticket del celular (2026-11-28, el dueño: «solo simbólicamente»): en gris y con «En el ticket de Celular
/// de Luis», y se puede elegir igual (la marca avisa, no aparta).
/// </summary>
public sealed class MarcaDelCelularEnF2Tests
{
    private static async Task<T> Leer<T>(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        return (await r.Content.ReadFromJsonAsync<T>())!;
    }

    [Fact]
    public async Task Sale_marcada_y_se_elige_igual()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync();
        var http = servicio.Fabrica.CreateClient();
        var caja = (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single();
        var trabajo = ApiDeImpresoras.Trabajo(caja, "Tesis.pdf", 2, DateTime.UtcNow, null);
        await Leer<object>(await http.PostAsJsonAsync("api/impresiones", trabajo));
        var celular = servicio.Fabrica.CreateClient();
        var alta = await Leer<AltaCajaDto>(await celular.PostAsJsonAsync("api/alta?tipo=celular",
            new SolicitudAltaCaja("dueno", "3333", caja.SucursalId, null, "Celular de Luis", "CEL", "Pixel 8")));
        celular.DefaultRequestHeaders.Add(ClienteCaja.EncabezadoLlave, alta.Llave);
        await Leer<CotizacionDelCelularDto>(await celular.PostAsJsonAsync($"api/cajas/{alta.Caja.Id}/cotizar",
            new SolicitudCobroDelCelular(Guid.NewGuid(), [], Impresiones: [trabajo.Id])));

        var conexion = new ConexionCaja { Servicio = new Uri("http://localhost/"), CajaId = caja.Id };
        await using var servicios = new ServiceCollection().AddSingleton(conexion)
            .AddSingleton(new ClienteCaja(servicio.Fabrica.CreateClient(), conexion)).AddSingleton<IJSRuntime>(new PaginaQueContesta()).BuildServiceProvider();
        var sesion = await servicios.GetRequiredService<ClienteCaja>().EntrarAsync("cajero", "1111");
        await using var p = new PantallaSinNavegador(servicios);
        await p.AbrirAsync<ImpresionesPorCobrar>(new() { [nameof(ImpresionesPorCobrar.Caja)] = caja, [nameof(ImpresionesPorCobrar.Sesion)] = sesion });
        await p.EsperarAsync(t => t.Contains("Tesis.pdf"), "la tarjeta");

        var tarjeta = await p.PorIdAsync($"imp-m{trabajo.Id:N}");
        Assert.Contains("en-celular", tarjeta.Clase);
        Assert.Contains("En el ticket de Celular de Luis", PantallaSinNavegador.Limpio(tarjeta.Texto));
        Assert.Contains("va en el ticket de Celular de Luis", tarjeta.Atributos["aria-label"]?.ToString());
        Assert.Equal("false", tarjeta.Atributos["aria-disabled"]?.ToString());
        // Con el mouse se elige con su palomita (2026-12-07: un clic en la tarjeta solo la señala).
        await p.OprimirAsync(await p.PorIdAsync($"imp-marca-m{trabajo.Id:N}"));
        Assert.Equal("true", (await p.PorIdAsync($"imp-m{trabajo.Id:N}")).Atributos["aria-checked"]?.ToString());
        Assert.Empty(p.Errores);
    }
}
