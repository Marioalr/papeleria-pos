using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Pruebas.Servicio;
using PapeleriaPos.Servicio;

namespace PapeleriaPos.Pruebas.Interfaz;

/// <summary>
/// Un 401 de sesión borra la sesión de la caja y vuelve a pedir el PIN solo si es de la sesión en uso (auditoría 2, 2G). Una petición que
/// salió con la sesión de antes, o sin sesión, y cuya respuesta llega después de poner el PIN bueno, no borra la nueva ni vuelve a abrir
/// «Pon tu PIN para seguir» con el campo vacío. La respuesta se detiene en el camino hasta que se pone el PIN, y luego se suelta.
/// </summary>
public sealed class RespuestaTardeDeLaSesionTests
{
    /// <summary>Detiene la respuesta de la petición que sale mientras <see cref="Retener"/> está puesto, hasta <see cref="Soltar"/>.</summary>
    private sealed class RetieneLaRespuesta(HttpMessageHandler servidor) : DelegatingHandler(servidor)
    {
        private readonly TaskCompletionSource _llego = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _soltar = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public volatile bool Retener;
        public Task Llego => _llego.Task;
        public void Soltar() => _soltar.TrySetResult();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage peticion, CancellationToken ct)
        {
            var retener = Retener;
            var respuesta = await base.SendAsync(peticion, ct);
            if (retener)
            {
                _llego.TrySetResult();
                await _soltar.Task;
            }
            return respuesta;
        }
    }

    private sealed record Caja(ServicioDePrueba Servicio, WebApplicationFactory<Program> Red, CajaDto Dto, Guid CajeroId, RetieneLaRespuesta Retiene,
        ClienteCaja Cliente, List<string> Perdidas) : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => new(Servicio.DisposeAsync());

        public Task<SesionDto> EntrarAsync() => Cliente.EntrarAsync(Dto.Id, CajeroId, "1111");

        /// <summary>El «!» de quien está vendiendo: lleva su id, así que la caja principal revisa su sesión.</summary>
        public Task<List<PapeleriaPos.Nucleo.Avisos.AvisoDto>> AvisosAsync() => Cliente.AvisosAsync(Dto.SucursalId, Dto.Id, CajeroId);

        public void CerrarLaSesionEnLaPrincipal() => Red.Services.GetRequiredService<SesionesDeLaTienda>().CerrarDe(CajeroId);
    }

    private static async Task<Caja> CajaDadaDeAltaAsync()
    {
        var servicio = await ServicioDePrueba.CrearAsync();
        try
        {
            var red = servicio.ConDirecciones();
            var caja = (await red.DesdeEstaPc().GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.First(c => c.Serie == "");
            var alta = await red.DesdeEstaPc().PostAsJsonAsync("api/alta?tipo=caja",
                new SolicitudAltaCaja("dueno", "3333", caja.SucursalId, caja.Id, null, null, "PC-PRINCIPAL"));
            Assert.True(alta.IsSuccessStatusCode, await alta.Content.ReadAsStringAsync());
            var llave = (await alta.Content.ReadFromJsonAsync<AltaCajaDto>())!.Llave;
            Guid cajeroId;
            await using (var db = servicio.Base())
                cajeroId = await db.Usuarios.Where(u => u.NombreUsuario == "cajero").Select(u => u.Id).SingleAsync();
            var retiene = new RetieneLaRespuesta(red.Server.CreateHandler());
            var http = new HttpClient(retiene) { BaseAddress = new Uri("http://localhost:5080/") };
            http.DefaultRequestHeaders.Add(PorDondeLlega.Encabezado, "127.0.0.1");
            var cliente = new ClienteCaja(http, new ConexionCaja { Servicio = new Uri("http://localhost:5080/"), CajaId = caja.Id, Llave = llave });
            var perdidas = new List<string>();
            cliente.Sesion.SePerdio += perdidas.Add;
            return new Caja(servicio, red, caja, cajeroId, retiene, cliente, perdidas);
        }
        catch
        {
            await servicio.DisposeAsync();
            throw;
        }
    }

    /// <summary>Sale la petición y su respuesta se queda en el camino.</summary>
    private static async Task<Task<List<PapeleriaPos.Nucleo.Avisos.AvisoDto>>> AvisosQueLleganTardeAsync(Caja caja)
    {
        caja.Retiene.Retener = true;
        var tarde = caja.AvisosAsync();
        await caja.Retiene.Llego.WaitAsync(TimeSpan.FromSeconds(30));
        caja.Retiene.Retener = false;
        return tarde;
    }

    [Fact]
    public async Task El_401_de_la_sesion_de_antes_que_llega_despues_del_pin_bueno_no_borra_la_nueva_ni_pide_el_pin()
    {
        await using var caja = await CajaDadaDeAltaAsync();
        await caja.EntrarAsync();
        var deAntes = caja.Cliente.Sesion.Texto;
        Assert.NotNull(deAntes);
        // La caja principal cierra la sesión; el «!» sale con la de antes y su 401 se queda en el camino.
        caja.CerrarLaSesionEnLaPrincipal();
        var tarde = await AvisosQueLleganTardeAsync(caja);

        // El PIN bueno: otra sesión.
        await caja.EntrarAsync();
        var nueva = caja.Cliente.Sesion.Texto;
        Assert.NotNull(nueva);
        Assert.NotEqual(deAntes, nueva);

        // Llega el 401 de antes: lo que se hacía dice que no se hizo, y la sesión nueva sigue sin pedir otra vez el PIN.
        caja.Retiene.Soltar();
        var ex = await Assert.ThrowsAsync<ErrorCaja>(() => tarde);
        Assert.Equal(401, ex.Estado);
        Assert.Equal(SesionEnLasRutas.CodigoSesionVencida, ex.Codigo);
        Assert.Equal(nueva, caja.Cliente.Sesion.Texto);
        Assert.Empty(caja.Perdidas);
        Assert.NotNull(await caja.AvisosAsync());
    }

    [Fact]
    public async Task El_401_de_una_peticion_que_salio_sin_sesion_y_llega_despues_del_pin_bueno_no_borra_la_nueva()
    {
        await using var caja = await CajaDadaDeAltaAsync();
        Assert.Null(caja.Cliente.Sesion.Texto);
        var tarde = await AvisosQueLleganTardeAsync(caja);

        await caja.EntrarAsync();
        var nueva = caja.Cliente.Sesion.Texto;
        Assert.NotNull(nueva);

        caja.Retiene.Soltar();
        var ex = await Assert.ThrowsAsync<ErrorCaja>(() => tarde);
        Assert.Equal(401, ex.Estado);
        Assert.True(SesionDelCircuito.EsDeSesion(ex.Codigo), $"Contestó {ex.Codigo}.");
        Assert.Equal(nueva, caja.Cliente.Sesion.Texto);
        Assert.Empty(caja.Perdidas);
    }

    [Fact]
    public async Task El_401_de_la_sesion_en_uso_la_borra_y_pide_el_pin_como_siempre()
    {
        await using var caja = await CajaDadaDeAltaAsync();
        await caja.EntrarAsync();
        Assert.NotNull(caja.Cliente.Sesion.Texto);
        caja.CerrarLaSesionEnLaPrincipal();

        var ex = await Assert.ThrowsAsync<ErrorCaja>(caja.AvisosAsync);
        Assert.Equal(Transporte.NoSeHizoPorElPin, ex.Message);
        Assert.Equal(SesionEnLasRutas.CodigoSesionVencida, ex.Codigo);
        Assert.Null(caja.Cliente.Sesion.Texto);
        Assert.Equal([SesionEnLasRutas.CodigoSesionVencida], caja.Perdidas);
    }
}
