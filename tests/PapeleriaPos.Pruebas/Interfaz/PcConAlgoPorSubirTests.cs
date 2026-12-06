using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using PapeleriaPos.Impresion;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Interfaz.Componentes;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Pruebas.Servicio;

namespace PapeleriaPos.Pruebas.Interfaz;

/// <summary>
/// Quitar la PC de una caja, o dar de alta otra PC como esa caja, cuando en su latido dijo que tiene algo por subir de cuando estuvo sin
/// conexión (auditoría 2, A3-54), en las pantallas de verdad contra el servicio de verdad y solo con el teclado: la primera vez se dice, y
/// el mismo botón, ya con «de todos modos», lo hace. Quitarla va con el PIN de quien entró (A6-10): Enter en el PIN la quita; si tiene
/// algo por subir, se dice, el PIN se borra y el foco se queda en él, y Enter con el PIN otra vez la quita de todos modos. Al dar de alta,
/// son botones de la página (Enter los oprime y el foco se queda en el mismo botón).
/// </summary>
public sealed class PcConAlgoPorSubirTests(ServicioDePrueba servicio) : IClassFixture<ServicioDePrueba>
{
    /// <summary>
    /// Una caja nueva que en su latido dice que tiene 2 por subir. Su alta, como desde la misma PC: el dueño de la base de prueba tiene un
    /// PIN de antes, y desde otra PC primero pondría el nuevo en la caja principal (auditoría 2, 2G; eso lo prueba SesionDeLaTiendaTests).
    /// </summary>
    private async Task<AltaCajaDto> CajaConAlgoPorSubirAsync(string serie)
    {
        var principal = (await servicio.Fabrica.CreateClient().GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single(c => c.Serie == "");
        var respuesta = await servicio.Fabrica.CreateClient().PostAsJsonAsync("api/alta?tipo=caja",
            new SolicitudAltaCaja("dueno", "3333", principal.SucursalId, null, $"Caja {serie}", serie, $"PC-{serie}"));
        Assert.True(respuesta.IsSuccessStatusCode, await respuesta.Content.ReadAsStringAsync());
        var alta = (await respuesta.Content.ReadFromJsonAsync<AltaCajaDto>())!;
        var suya = servicio.Fabrica.CreateClient();
        suya.DefaultRequestHeaders.Add(ClienteCaja.EncabezadoLlave, alta.Llave);
        (await suya.GetAsync($"api/estado?caja={alta.Caja.Id}&porSubir=2&conError=0")).EnsureSuccessStatusCode();
        return alta;
    }

    [Fact]
    public async Task Quitar_la_pc_con_algo_por_subir_se_confirma_con_el_mismo_boton()
    {
        var alta = await CajaConAlgoPorSubirAsync("T");
        var http = servicio.Fabrica.CreateClient();
        var principal = (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single(c => c.Serie == "");
        var conexion = new ConexionCaja { Servicio = new Uri("http://localhost/"), CajaId = principal.Id };
        var pagina = new PaginaQueContesta();
        await using var servicios = new ServiceCollection().AddSingleton(conexion).AddSingleton(new ClienteCaja(http, conexion))
            .AddSingleton<IImpresora>(new SinImpresora()).AddSingleton<IJSRuntime>(pagina).AddScoped<ModuloCaja>().BuildServiceProvider();
        var dueno = await servicios.GetRequiredService<ClienteCaja>().EntrarAsync("dueno", "3333");
        var p = new PantallaSinNavegador(servicios);
        await using var _ = p;
        await p.AbrirAsync<AdministrarCajas>(new() { [nameof(AdministrarCajas.Caja)] = principal, [nameof(AdministrarCajas.Sesion)] = dueno });
        await p.EsperarAsync(t => t.Contains("PC-T"), "la caja con su PC");
        string? Enfocado() => (string?)pagina.Llamadas.LastOrDefault(l => l.Funcion == "enfocar").Argumentos?[0];

        await p.OprimirAsync(await p.PorIdAsync($"cajas-quitar-{alta.Caja.Id:N}"));
        Assert.Equal("#cajas-pin", Enfocado());
        await p.EscribirAsync("cajas-pin", "3333");
        await p.TeclaAsync("cajas-pin", "Enter");
        await p.EsperarAsync(t => t.Contains("2 cosas por subir"), "que tiene algo por subir");
        // El PIN se borra y el foco se queda en él; el botón ya dice «de todos modos» (sin PIN, no se puede oprimir).
        Assert.Equal("#cajas-pin", Enfocado());
        Assert.Equal("", (await p.PorIdAsync("cajas-pin")).Valor ?? "");
        Assert.True((await p.BotonAsync("Quitar la PC de todos modos")).Desactivado);
        Assert.Equal("PC-T", (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single(c => c.Id == alta.Caja.Id).Equipo);

        await p.EscribirAsync("cajas-pin", "3333");
        Assert.False((await p.BotonAsync("Quitar la PC de todos modos")).Desactivado);
        await p.TeclaAsync("cajas-pin", "Enter");
        await p.EsperarAsync(t => t.Contains("ya no puede usar"), "que se quitó");

        Assert.Null((await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single(c => c.Id == alta.Caja.Id).Equipo);
        Assert.Empty(p.Errores);
    }

    [Fact]
    public async Task Dar_de_alta_otra_pc_como_una_caja_con_algo_por_subir_se_confirma_con_el_mismo_boton()
    {
        var alta = await CajaConAlgoPorSubirAsync("U");
        var conexion = new ConexionCaja { Servicio = new Uri("http://localhost:5080/"), PideAlta = true };
        await using var servicios = new ServiceCollection().AddSingleton(conexion)
            .AddSingleton(new ClienteCaja(servicio.Fabrica.CreateClient(), conexion)).BuildServiceProvider();
        var p = new PantallaSinNavegador(servicios);
        await using var _ = p;
        await p.AbrirAsync<ConfigurarCaja>([]);
        await p.EsperarAsync(t => t.Contains("Lo autoriza quien tiene"), "el usuario y el PIN");
        await p.EscribirAsync("alta-usuario", "dueno");
        await p.EscribirAsync("alta-pin", "3333");
        await p.TeclaAsync("alta-pin", "Enter");
        await p.EsperarAsync(t => t.Contains("¿Qué caja es esta PC"), "la lista de cajas");
        // Con las flechas se elige «Caja U» (su opción dispara el cambio).
        var elementos = (await p.LeerAsync()).Elementos;
        var etiqueta = elementos.FindIndex(e => e.Etiqueta == "label" && PantallaSinNavegador.Limpio(e.Texto).StartsWith("Caja U"));
        await p.DispararAsync(elementos.Skip(etiqueta).First(e => e.Etiqueta == "input"), "onchange", new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = "on" });

        await p.OprimirAsync(await p.BotonAsync("Dar de alta"));
        await p.EsperarAsync(t => t.Contains("2 cosas por subir"), "que tiene algo por subir");
        Assert.Null(conexion.CajaId);
        await p.OprimirAsync(await p.BotonAsync("Dar de alta de todos modos"));
        await VentaConCopia.EsperarAsync(() => conexion.CajaId is not null, "el alta como esa caja");

        Assert.Equal(alta.Caja.Id, conexion.CajaId);
        Assert.Empty(p.Errores);
    }
}
