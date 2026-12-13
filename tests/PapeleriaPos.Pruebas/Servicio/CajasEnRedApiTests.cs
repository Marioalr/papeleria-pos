using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PapeleriaPos.Instalacion;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Nucleo.Contratos;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>Las llamadas de esta fábrica llegan "desde otra PC de la red", como las de la caja 2.</summary>
internal sealed class DesdeLaRed : IStartupFilter
{
    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> siguiente) => app =>
    {
        app.Use((contexto, resto) =>
        {
            contexto.Connection.RemoteIpAddress = IPAddress.Parse("192.168.1.50");
            return resto(contexto);
        });
        siguiente(app);
    };
}

public class CajasEnRedApiTests(ServicioDePrueba servicio) : IClassFixture<ServicioDePrueba>
{
    private HttpClient Local() => servicio.Fabrica.CreateClient();

    /// <summary>Otra PC de la red, por la red cifrada (auditoría 2, 2G: por el HTTP de la red solo habla una caja de antes).</summary>
    private HttpClient DesdeOtraPc(string? llave = null)
    {
        var http = servicio.Fabrica.WithWebHostBuilder(b => b.ConfigureServices(s => s.AddSingleton<IStartupFilter, DesdeLaRed>()))
            .CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://192.168.1.10:5082/") });
        if (llave is not null)
            http.DefaultRequestHeaders.Add(ClienteCaja.EncabezadoLlave, llave);
        return http;
    }

    private async Task<Guid> SucursalAsync() => (await Local().GetFromJsonAsync<List<CajaDto>>("api/cajas"))![0].SucursalId;

    /// <summary>
    /// El alta, como desde la misma PC: el dueño de la base de prueba tiene un PIN de antes, y desde otra PC primero pondría el nuevo en la
    /// caja principal (auditoría 2, 2G; eso lo prueba SesionDeLaTiendaTests).
    /// </summary>
    private async Task<AltaCajaDto> DarDeAltaAsync(string serie, Guid? cajaId = null)
    {
        var respuesta = await Local().PostAsJsonAsync("api/alta?tipo=caja",
            new SolicitudAltaCaja("dueno", "3333", await SucursalAsync(), cajaId, $"Caja {serie}", serie, $"PC-{serie}"));
        Assert.True(respuesta.IsSuccessStatusCode, await respuesta.Content.ReadAsStringAsync());
        return (await respuesta.Content.ReadFromJsonAsync<AltaCajaDto>())!;
    }

    [Fact]
    public async Task Desde_la_red_sin_llave_solo_se_ve_si_el_servicio_esta_vivo()
    {
        var local = await Local().GetFromJsonAsync<EstadoServicioDto>("api/estado");
        var http = DesdeOtraPc();

        var estado = await http.GetFromJsonAsync<EstadoServicioDto>("api/estado");
        var conLlaveInvalida = await DesdeOtraPc("no-es-una-llave").GetFromJsonAsync<EstadoServicioDto>("api/estado");
        var cajas = await http.GetAsync("api/cajas");
        var conLlaveFalsa = await DesdeOtraPc("no-es-una-llave").GetAsync("api/cajas");

        Assert.Equal("Papelería POS", estado!.Servicio);
        Assert.Empty(estado.Sucursales);
        Assert.Equal(local!.Version.Split('.', '-')[0], estado.Version);
        Assert.NotEqual(local.Version, estado.Version);
        Assert.False(estado.TiendaNueva);
        Assert.Empty(conLlaveInvalida!.Sucursales);
        Assert.Equal(estado.Version, conLlaveInvalida.Version);
        Assert.Equal(HttpStatusCode.Unauthorized, cajas.StatusCode);
        Assert.Equal("caja-sin-alta", (await cajas.Content.ReadFromJsonAsync<ErrorDto>())!.Codigo);
        Assert.Equal(HttpStatusCode.Unauthorized, conLlaveFalsa.StatusCode);
    }

    [Fact]
    public async Task Estado_entrega_version_y_sucursales_con_llave_o_desde_esta_pc_y_no_con_otro_host()
    {
        var alta = await DarDeAltaAsync("S");
        var local = (await Local().GetFromJsonAsync<EstadoServicioDto>("api/estado"))!;
        var conLlave = (await DesdeOtraPc(alta.Llave).GetFromJsonAsync<EstadoServicioDto>("api/estado"))!;

        await using var fabricaRed = servicio.Fabrica.WithWebHostBuilder(b => b.ConfigureServices(s => s.AddSingleton<IStartupFilter, DesdeLaRed>()));
        var paginaRed = fabricaRed.Services.GetRequiredService<ConexionCaja>().LlaveDeLaPagina;
        var desdePagina = fabricaRed.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://192.168.1.10:5082/") });
        desdePagina.DefaultRequestHeaders.Add(ClienteCaja.EncabezadoLlave, paginaRed);
        var conPagina = (await desdePagina.GetFromJsonAsync<EstadoServicioDto>("api/estado"))!;

        await using var fabricaMismaPc = servicio.Fabrica.WithWebHostBuilder(b => b.ConfigureServices(s => s.AddSingleton<IStartupFilter, DesdeLaMismaPcConIp>()));
        var clienteConHostAjeno = fabricaMismaPc.CreateClient();
        clienteConHostAjeno.DefaultRequestHeaders.Host = "malo.example";
        var desdeHostAjeno = (await clienteConHostAjeno.GetFromJsonAsync<EstadoServicioDto>("api/estado"))!;

        var clienteMismaPc = fabricaMismaPc.CreateClient();
        clienteMismaPc.DefaultRequestHeaders.Host = "localhost:5080";
        var desdeLocalhost = (await clienteMismaPc.GetFromJsonAsync<EstadoServicioDto>("api/estado"))!;

        Assert.NotEmpty(local.Sucursales);
        Assert.Equal(local.Version, conLlave.Version);
        Assert.Equal(local.Sucursales, conLlave.Sucursales);
        Assert.Equal(local.Version, conPagina.Version);
        Assert.Equal(local.Sucursales, conPagina.Sucursales);
        Assert.Equal(local.Version, desdeLocalhost.Version);
        Assert.Equal(local.Sucursales, desdeLocalhost.Sucursales);
        Assert.Equal(local.Version.Split('.', '-')[0], desdeHostAjeno.Version);
        Assert.Empty(desdeHostAjeno.Sucursales);
    }

    [Fact]
    public async Task Desde_la_red_sin_llave_tienda_nueva_sigue_siendo_exacto()
    {
        await using var sinTienda = await ServicioDePrueba.CrearSinTiendaAsync();
        await using var fabricaRed = sinTienda.Fabrica.WithWebHostBuilder(b => b.ConfigureServices(s => s.AddSingleton<IStartupFilter, DesdeLaRed>()));
        var desdeRed = fabricaRed.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://192.168.1.10:5082/") });

        var estadoNueva = (await desdeRed.GetFromJsonAsync<EstadoServicioDto>("api/estado"))!;
        var localNueva = (await sinTienda.Fabrica.CreateClient().GetFromJsonAsync<EstadoServicioDto>("api/estado"))!;

        Assert.True(estadoNueva.TiendaNueva);
        Assert.Empty(estadoNueva.Sucursales);
        Assert.Equal(localNueva.Version.Split('.', '-')[0], estadoNueva.Version);
    }

    [Fact]
    public async Task Estado_tienda_comprueba_la_huella_desde_la_red_sin_entregar_sucursales()
    {
        var local = (await Local().GetFromJsonAsync<EstadoServicioDto>("api/estado"))!;
        var tienda = string.Join("; ", local.Sucursales);
        var huella = NombreDeLaTienda.Huella(tienda)!;
        var conEspacios = NombreDeLaTienda.Huella($"  {tienda.ToLowerInvariant()} ; ")!;
        var otra = NombreDeLaTienda.Huella("Otra tienda distinta")!;
        var desdeRed = DesdeOtraPc();

        static async Task<bool> MismaAsync(HttpClient http, string? valor)
        {
            var respuesta = await http.PostAsJsonAsync("api/estado/tienda", new { huella = valor });
            Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
            var json = JsonNode.Parse(await respuesta.Content.ReadAsStringAsync())!.AsObject();
            return (bool)json["misma"]!;
        }

        Assert.True(await MismaAsync(desdeRed, huella));
        Assert.True(await MismaAsync(desdeRed, conEspacios.ToUpperInvariant()));
        Assert.False(await MismaAsync(desdeRed, otra));
        Assert.False(await MismaAsync(desdeRed, ""));
        Assert.False(await MismaAsync(desdeRed, null));

        await using var sinTienda = await ServicioDePrueba.CrearSinTiendaAsync();
        await using var fabricaSinTienda = sinTienda.Fabrica.WithWebHostBuilder(b => b.ConfigureServices(s => s.AddSingleton<IStartupFilter, DesdeLaRed>()));
        var redSinTienda = fabricaSinTienda.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://192.168.1.10:5082/") });
        Assert.False(await MismaAsync(redSinTienda, huella));
    }

    private sealed class DesdeLaMismaPcConIp : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> siguiente) => app =>
        {
            app.Use((contexto, resto) =>
            {
                contexto.Connection.RemoteIpAddress = IPAddress.Loopback;
                return resto(contexto);
            });
            siguiente(app);
        };
    }

    [Fact]
    public async Task Solo_el_dueno_da_de_alta_una_caja()
    {
        var sucursal = await SucursalAsync();

        var encargado = await DesdeOtraPc().PostAsJsonAsync("api/alta/opciones", new SolicitudCredenciales("encargado", "2222"));
        var alta = await DesdeOtraPc().PostAsJsonAsync("api/alta?tipo=caja", new SolicitudAltaCaja("encargado", "2222", sucursal, null, "Caja X", "X", "PC-X"));
        var opciones = await Local().PostAsJsonAsync("api/alta/opciones", new SolicitudCredenciales("dueno", "3333"));

        Assert.Equal(HttpStatusCode.BadRequest, encargado.StatusCode);
        Assert.Equal("Esto lo hace quien tiene el permiso «Dar de alta y quitar cajas»: Dueño de prueba.",
            (await alta.Content.ReadFromJsonAsync<ErrorDto>())!.Mensaje);
        Assert.Contains((await opciones.Content.ReadFromJsonAsync<List<SucursalAltaDto>>())!.Single().Cajas, c => c.Serie == "");
    }

    [Fact]
    public async Task Con_su_llave_la_caja_nueva_vende_pero_solo_como_ella_misma()
    {
        var alta = await DarDeAltaAsync("B");
        var http = DesdeOtraPc(alta.Llave);
        var cajaA = (await Local().GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single(c => c.Serie == "");
        // El cajero entra con su ficha, y la sesión va en cada petición (auditoría 2, 2G).
        var cajeroId = (await (await Local().PostAsJsonAsync("api/sesion", new SolicitudEntrada("cajero", "1111"))).Content.ReadFromJsonAsync<SesionDto>())!.UsuarioId;
        var entrada = await http.PostAsJsonAsync($"api/cajas/{alta.Caja.Id}/sesion", new SolicitudEntradaFicha(cajeroId, "1111"));
        Assert.True(entrada.IsSuccessStatusCode, await entrada.Content.ReadAsStringAsync());
        http.DefaultRequestHeaders.Add(PapeleriaPos.Servicio.SesionesDeLaTienda.Encabezado, entrada.Headers.GetValues(PapeleriaPos.Servicio.SesionesDeLaTienda.Encabezado).Single());
        var cajero = (await entrada.Content.ReadFromJsonAsync<SesionDto>())!;

        var cajas = await http.GetFromJsonAsync<List<CajaDto>>("api/cajas");
        var turnoPropio = await http.PostAsJsonAsync("api/turnos", new SolicitudTurno(alta.Caja.Id, cajero.UsuarioId, 50000));
        var turnoAjeno = await http.PostAsJsonAsync("api/turnos", new SolicitudTurno(cajaA.Id, cajero.UsuarioId, 50000));
        var turnoDeA = await http.GetAsync($"api/cajas/{cajaA.Id}/turno");

        Assert.Equal("PC-B", cajas!.Single(c => c.Serie == "B").Equipo);
        Assert.True(turnoPropio.IsSuccessStatusCode, await turnoPropio.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Forbidden, turnoAjeno.StatusCode);
        Assert.Equal("otra-caja", (await turnoAjeno.Content.ReadFromJsonAsync<ErrorDto>())!.Codigo);
        Assert.Equal(HttpStatusCode.Forbidden, turnoDeA.StatusCode);
    }

    [Fact]
    public async Task Al_quitar_la_pc_o_darla_de_alta_en_otra_su_llave_deja_de_servir()
    {
        var primera = await DarDeAltaAsync("C");
        var reemplazo = await DarDeAltaAsync("C", primera.Caja.Id);

        var vieja = await DesdeOtraPc(primera.Llave).GetAsync("api/cajas");
        var nueva = await DesdeOtraPc(reemplazo.Llave).GetAsync("api/cajas");
        // Quien entró con «Dar de alta y quitar cajas», sin volver a escribir su PIN (entrega 7); el cajero no.
        var dueno = (await (await Local().PostAsJsonAsync("api/sesion", new SolicitudEntrada("dueno", "3333"))).Content.ReadFromJsonAsync<SesionDto>())!;
        var cajero = (await (await Local().PostAsJsonAsync("api/sesion", new SolicitudEntrada("cajero", "1111"))).Content.ReadFromJsonAsync<SesionDto>())!;
        var sinPermiso = await Local().PostAsJsonAsync($"api/cajas/{primera.Caja.Id}/quitar-equipo", new SolicitudQuitarEquipo(cajero.UsuarioId));
        var quitar = await Local().PostAsJsonAsync($"api/cajas/{primera.Caja.Id}/quitar-equipo", new SolicitudQuitarEquipo(dueno.UsuarioId, "3333"));
        var despues = await DesdeOtraPc(reemplazo.Llave).GetAsync("api/cajas");

        Assert.Equal(primera.Caja.Id, reemplazo.Caja.Id);
        Assert.Equal(HttpStatusCode.Unauthorized, vieja.StatusCode);
        Assert.Equal(HttpStatusCode.OK, nueva.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, sinPermiso.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, quitar.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, despues.StatusCode);
    }

    [Fact]
    public async Task La_serie_de_folios_no_se_repite()
    {
        await DarDeAltaAsync("R");
        var respuesta = await Local().PostAsJsonAsync("api/alta?tipo=caja",
            new SolicitudAltaCaja("dueno", "3333", await SucursalAsync(), null, "Otra caja R", "R", "PC-Z"));

        Assert.Equal(HttpStatusCode.BadRequest, respuesta.StatusCode);
        Assert.Equal("La serie R ya es de otra caja.", (await respuesta.Content.ReadFromJsonAsync<ErrorDto>())!.Mensaje);
    }

    /// <summary>
    /// La letra que ya salió en tickets de antes (la A de la caja principal, antes de los folios sin letra, 2026-11-22) no se le da a una caja
    /// nueva: sus tickets se confundirían con los de antes.
    /// </summary>
    [Fact]
    public async Task La_letra_de_tickets_de_antes_no_se_le_da_a_una_caja_nueva()
    {
        await using (var db = servicio.Base())
        {
            // Un ticket de antes con la letra H (solo cuenta su serie).
            var caja = await db.Cajas.FirstAsync();
            var cajero = await db.Usuarios.Select(u => u.Id).FirstAsync();
            var turno = new PapeleriaPos.Nucleo.Turnos.Turno { SucursalId = caja.SucursalId, CajaId = caja.Id, CajeroId = cajero, AbiertoUtc = DateTime.UtcNow };
            db.Turnos.Add(turno);
            db.Ventas.Add(new PapeleriaPos.Nucleo.Ventas.Venta
            {
                SucursalId = caja.SucursalId, CajaId = caja.Id, TurnoId = turno.Id, CajeroId = cajero, Serie = "H", CreadaUtc = DateTime.UtcNow,
            });
            await db.SaveChangesAsync();
        }
        var respuesta = await Local().PostAsJsonAsync("api/alta?tipo=caja",
            new SolicitudAltaCaja("dueno", "3333", await SucursalAsync(), null, "Caja H", "H", "PC-H"));

        Assert.Equal(HttpStatusCode.BadRequest, respuesta.StatusCode);
        Assert.Equal("La serie H ya salió en tickets de antes: usa otra letra.", (await respuesta.Content.ReadFromJsonAsync<ErrorDto>())!.Mensaje);
    }
}
