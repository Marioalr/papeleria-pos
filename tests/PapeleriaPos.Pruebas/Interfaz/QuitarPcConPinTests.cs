using System.Net.Http.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using PapeleriaPos.Impresion;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Interfaz.Componentes;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Pruebas.Servicio;

namespace PapeleriaPos.Pruebas.Interfaz;

/// <summary>
/// Configuración › Cajas, solo con el teclado: «Quitar PC» pregunta ahí mismo con el PIN de quien entró (auditoría 2, A6-10) y el foco va al
/// PIN. Esc no la quita (sin cerrar la Configuración: data-esc), borra el PIN y el foco regresa a «Quitar PC». Un PIN que no es lo dice, se
/// borra y el foco se queda en el PIN; Enter con el suyo la quita.
/// </summary>
public sealed class QuitarPcConPinTests(ServicioDePrueba servicio) : IClassFixture<ServicioDePrueba>
{
    [Fact]
    public async Task Quitar_una_pc_pide_el_pin_ahi_mismo_y_se_hace_con_el_teclado()
    {
        var http = servicio.Fabrica.CreateClient();
        var principal = (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single();
        var alta = await http.PostAsJsonAsync("api/alta?tipo=caja",
            new SolicitudAltaCaja("dueno", "3333", principal.SucursalId, null, "Caja de prueba", "Q", "Equipo de prueba"));
        Assert.True(alta.IsSuccessStatusCode, await alta.Content.ReadAsStringAsync());
        var otra = (await alta.Content.ReadFromJsonAsync<AltaCajaDto>())!.Caja;
        var dueno = (await (await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("dueno", "3333"))).Content.ReadFromJsonAsync<SesionDto>())!;
        var conexion = new ConexionCaja { Servicio = new Uri("http://localhost/"), CajaId = principal.Id };
        var pagina = new PaginaQueContesta();
        await using var servicios = new ServiceCollection()
            .AddSingleton(conexion)
            .AddSingleton(new ClienteCaja(servicio.Fabrica.CreateClient(), conexion))
            .AddSingleton<IImpresora>(new SinImpresora())
            .AddSingleton<IJSRuntime>(pagina)
            .AddScoped<ModuloCaja>()
            .BuildServiceProvider();
        await using var p = new PantallaSinNavegador(servicios);
        var guardados = 0;
        await p.AbrirAsync<AdministrarCajas>(new()
        {
            [nameof(AdministrarCajas.Caja)] = principal,
            [nameof(AdministrarCajas.Sesion)] = dueno,
            [nameof(AdministrarCajas.AlGuardar)] = new EventCallback(null, (Action)(() => guardados++)),
        });
        string? Enfocado() => (string?)pagina.Llamadas.LastOrDefault(l => l.Funcion == "enfocar").Argumentos?[0];
        var boton = $"cajas-quitar-{otra.Id:N}";
        async Task<bool> TieneEquipoAsync()
        {
            await using var db = servicio.Base();
            return (await db.Cajas.AsNoTracking().SingleAsync(c => c.Id == otra.Id)).TieneEquipo;
        }

        // «Quitar PC» pregunta ahí mismo, con el PIN (sin que se vea lo escrito) y el foco en él.
        await p.EsperarElementoAsync(boton);
        // Antes, el tipo de cada equipo y si ya habla por la red cifrada (auditoría 2, 2G): la recién dada de alta nació con la llave nueva.
        var tabla = PantallaSinNavegador.Limpio(await p.TextoAsync());
        Assert.Contains("Red cifrada", tabla);
        Assert.Contains("Equipo de prueba Caja Sí, desde el", tabla);
        await p.OprimirAsync(await p.PorIdAsync(boton));
        Assert.Equal("#cajas-pin", Enfocado());
        Assert.Contains("«Equipo de prueba» deja de vender hasta darla de alta otra vez.", PantallaSinNavegador.Limpio(await p.TextoAsync()));
        var pin = await p.PorIdAsync("cajas-pin");
        Assert.Equal("password", pin.Atributos["type"]);
        Assert.True(pin.Atributos.ContainsKey("data-esc"));
        Assert.All((await p.LeerAsync()).Elementos.Where(e => e.Texto.Trim() is "Quitar la PC" or "No"), b => Assert.True(b.Atributos.ContainsKey("data-esc")));
        // Sin PIN, «Quitar la PC» no se puede oprimir.
        Assert.True((await p.BotonAsync("Quitar la PC")).Desactivado);

        // Esc: no la quita, borra el PIN y el foco regresa a «Quitar PC».
        await p.EscribirAsync("cajas-pin", "3333");
        await p.TeclaAsync("cajas-pin", "Escape");
        Assert.Equal($"#{boton}", Enfocado());
        Assert.DoesNotContain((await p.LeerAsync()).Elementos, e => e.Id == "cajas-pin");
        Assert.True(await TieneEquipoAsync());

        // Un PIN que no es el suyo: lo dice, se borra y el foco se queda en el PIN; la PC sigue.
        await p.OprimirAsync(await p.PorIdAsync(boton));
        Assert.Equal("", (await p.PorIdAsync("cajas-pin")).Valor ?? "");
        await p.EscribirAsync("cajas-pin", "1111");
        await p.TeclaAsync("cajas-pin", "Enter");
        await p.EsperarAsync(t => t.Contains("Ese no es tu PIN."), "el PIN equivocado");
        Assert.Equal("#cajas-pin", Enfocado());
        Assert.Equal("", (await p.PorIdAsync("cajas-pin")).Valor ?? "");
        Assert.True(await TieneEquipoAsync());

        // Con el suyo, Enter la quita y lo dice.
        await p.EscribirAsync("cajas-pin", "3333");
        await p.TeclaAsync("cajas-pin", "Enter");
        await p.EsperarAsync(t => t.Contains("«Equipo de prueba» ya no puede usar Caja de prueba."), "la PC quitada");
        Assert.False(await TieneEquipoAsync());
        Assert.Equal(1, guardados);
        Assert.Empty(p.Errores);
    }
}
