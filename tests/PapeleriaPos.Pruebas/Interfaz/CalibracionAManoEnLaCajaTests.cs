using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using PapeleriaPos.Impresiones;
using PapeleriaPos.Impresiones.Contratos;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Interfaz.Componentes;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Pruebas.Servicio;

namespace PapeleriaPos.Pruebas.Interfaz;

/// <summary>
/// La calibración escrita a mano en Configuración › Impresoras e impresiones (el dueño, 2026-11-28: «solo a mano»), solo con el teclado:
/// «Escribir a mano» abre los campos con lo que tiene puesto y el cursor en el negro, Enter pasa al siguiente y en el último guarda, Esc lo
/// deja como estaba. Por la API: solo quien tiene «Configurar la impresora», y lo que se puso queda en la bitácora.
/// </summary>
public sealed class CalibracionAManoEnLaCajaTests(ServicioConVariasImpresoras servicio) : IClassFixture<ServicioConVariasImpresoras>
{
    private static string? UltimoFoco(PaginaQueContesta pagina) =>
        pagina.Llamadas.LastOrDefault(l => l.Funcion == "enfocar").Argumentos?[0]?.ToString();

    [Fact]
    public async Task Se_escribe_a_mano_solo_con_el_teclado()
    {
        var (http, caja, cajero, dueno) = await ApiDeImpresoras.AbrirAsync(servicio.Fabrica);
        await ApiDeImpresoras.Leer<EstadoImpresoraDto>(await http.PutAsJsonAsync($"api/sucursales/{caja.SucursalId}/impresora",
            new SolicitudConfiguracionImpresora(dueno.UsuarioId, new ConfiguracionImpresoraDto("wf-de-prueba", 10, 5))));

        // Quien no configura la impresora, no.
        var sinPermiso = await http.PutAsJsonAsync($"api/sucursales/{caja.SucursalId}/impresoras/1/calibracion",
            new SolicitudCalibracionAMano(cajero.UsuarioId, 0.5, 2, 2, 1.5, null));
        Assert.Equal(HttpStatusCode.Forbidden, sinPermiso.StatusCode);

        var pagina = new PaginaQueContesta();
        var conexion = new ConexionCaja { Servicio = new Uri("http://localhost/"), CajaId = caja.Id };
        await using var servicios = new ServiceCollection().AddSingleton(conexion)
            .AddSingleton(new ClienteCaja(servicio.Fabrica.CreateClient(), conexion)).AddSingleton<IJSRuntime>(pagina).BuildServiceProvider();
        var cliente = servicios.GetRequiredService<ClienteCaja>();
        var sesion = await cliente.EntrarAsync("dueno", "3333");
        await using var p = new PantallaSinNavegador(servicios);
        await p.AbrirAsync<ConfiguracionImpresora>(new() { [nameof(ConfiguracionImpresora.Caja)] = caja, [nameof(ConfiguracionImpresora.Sesion)] = sesion });

        // «Escribir a mano»: con lo que tiene puesto y el cursor en el negro.
        await p.OprimirAsync(await p.EsperarElementoAsync("cal-mano-1"));
        Assert.Equal("#cal-mano-k-1", UltimoFoco(pagina));
        Assert.Equal("1", (await p.PorIdAsync("cal-mano-k-1")).Valor);

        // Esc lo deja como estaba, con el cursor en el botón.
        await p.EscribirAsync("cal-mano-k-1", "0.3");
        await p.TeclaAsync("cal-mano-k-1", "Escape");
        Assert.Equal("#cal-mano-1", UltimoFoco(pagina));
        Assert.DoesNotContain((await p.LeerAsync()).Elementos, e => e.Id == "cal-mano-k-1");

        // Otra vez: lo que midió Control Print, con Enter de campo en campo (con coma también); en el último, guarda.
        await p.OprimirAsync(await p.PorIdAsync("cal-mano-1"));
        foreach (var (campo, valor, siguiente) in new[]
                 {
                     ("k", "0.529", "c"), ("c", "3,995", "m"), ("m", "3.108", "y"), ("y", "1.684", "caja"),
                 })
        {
            await p.EscribirAsync($"cal-mano-{campo}-1", valor);
            await p.TeclaAsync($"cal-mano-{campo}-1", "Enter");
            Assert.Equal($"#cal-mano-{siguiente}-1", UltimoFoco(pagina));
        }
        await p.EscribirAsync("cal-mano-caja-1", "35878");
        await p.TeclaAsync("cal-mano-caja-1", "Enter");
        await p.EsperarAsync(t => t.Contains("Calibración guardada", StringComparison.Ordinal), "la calibración guardada");
        Assert.Equal("#cal-mano-1", UltimoFoco(pagina));

        var cal = (await http.GetFromJsonAsync<CalibracionDto>($"api/sucursales/{caja.SucursalId}/impresoras/1/calibracion"))!;
        Assert.Equal([0.529, 3.995, 3.108, 1.684], new[] { "Negro", "Cian", "Magenta", "Amarillo" }.Select(n => cal.Canales.Single(c => c.Canal == n).Actual));
        Assert.Equal(35878, cal.PaginasPorCajaActual);
        var texto = PantallaSinNavegador.Limpio(await p.TextoAsync());
        Assert.Contains("× 3.995", texto);
        using (var alcance = servicio.Fabrica.Services.CreateScope())
            Assert.Contains(alcance.ServiceProvider.GetRequiredService<PapeleriaPos.Datos.PosDbContext>().Bitacora.Select(b => b.Detalle).ToList(),
                d => d == "Puso a mano la calibración de la tinta de «WF-6590»: negro ×0.529, cian ×3.995, magenta ×3.108, amarillo ×1.684, caja de mantenimiento 35878 caras");

        // Lo que no se puede: lo dice y no guarda.
        await p.OprimirAsync(await p.PorIdAsync("cal-mano-1"));
        await p.EscribirAsync("cal-mano-c-1", "9");
        await p.OprimirAsync(await p.PorIdAsync("cal-mano-guardar-1"));
        await p.EsperarAsync(t => t.Contains("La corrección del cian va de 0.2 a 6", StringComparison.Ordinal), "el error");
        await p.EscribirAsync("cal-mano-k-1", "medio");
        await p.OprimirAsync(await p.PorIdAsync("cal-mano-guardar-1"));
        await p.EsperarAsync(t => t.Contains("Escribe la corrección del negro como 0.53", StringComparison.Ordinal), "el error del texto");
        Assert.Equal(3.995, (await http.GetFromJsonAsync<CalibracionDto>($"api/sucursales/{caja.SucursalId}/impresoras/1/calibracion"))!
            .Canales.Single(c => c.Canal == "Cian").Actual);
        Assert.Empty(p.Errores);
    }
    /// <summary>
    /// En la L5590 las caras por caja escritas a mano van a su caja de Costos (revisión de #404, D2), y el renglón de Costos de la misma
    /// pantalla las muestra en cuanto se guardan, sin volver a abrirla (S1): lo que se ve es lo que se cobra.
    /// </summary>
    [Fact]
    public async Task En_la_L5590_las_caras_a_mano_se_ven_en_su_renglon_de_Costos_sin_volver_a_abrir()
    {
        var (http, caja, _, dueno) = await ApiDeImpresoras.AbrirAsync(servicio.Fabrica);
        await ApiDeImpresoras.Leer<EstadoImpresoraDto>(await http.PutAsJsonAsync($"api/sucursales/{caja.SucursalId}/impresora",
            new SolicitudConfiguracionImpresora(dueno.UsuarioId, new ConfiguracionImpresoraDto("ip-1-caras-a-mano", 10, 5))));
        var l5590 = await ApiDeImpresoras.Leer<ImpresoraDto>(await http.PostAsJsonAsync(ApiDeImpresoras.Ruta(caja),
            new SolicitudNuevaImpresora(dueno.UsuarioId, $"L5590 {Guid.NewGuid():N}"[..14], PerfilImpresora.L5590, null)));

        await using var servicios = CajaConVariasImpresoras.Servicios(servicio, caja);
        var cliente = servicios.GetRequiredService<ClienteCaja>();
        var sesion = await cliente.EntrarAsync("dueno", "3333");
        await cliente.GuardarConsumiblesAsync(caja.SucursalId, l5590.Numero, new SolicitudConsumiblesImpresora(sesion.UsuarioId,
            [new("Negro", 300, 4300), new("Cian", 300, 7300), new("Magenta", 300, 7300), new("Amarillo", 300, 7300)], 189, 40_000));
        await using var p = new PantallaSinNavegador(servicios);
        await p.AbrirAsync<ConfiguracionImpresora>(new() { [nameof(ConfiguracionImpresora.Caja)] = caja, [nameof(ConfiguracionImpresora.Sesion)] = sesion });
        var caras = $"costo-impresora-caja-caras-{l5590.Numero}";
        await p.EsperarElementoAsync(caras);
        Assert.Equal("40,000", (await p.PorIdAsync(caras)).Valor);

        await p.OprimirAsync(await p.EsperarElementoAsync($"cal-mano-{l5590.Numero}"));
        await p.EscribirAsync($"cal-mano-caja-{l5590.Numero}", "50000");
        await p.TeclaAsync($"cal-mano-caja-{l5590.Numero}", "Enter");
        await p.EsperarAsync(t => t.Contains("Calibración guardada", StringComparison.Ordinal), "la calibración guardada");

        await CajaConVariasImpresoras.EsperarAsync(async () => (await p.PorIdAsync(caras)).Valor == "50,000", "el renglón de Costos con las caras nuevas");
        Assert.Empty(p.Errores);
    }
}
