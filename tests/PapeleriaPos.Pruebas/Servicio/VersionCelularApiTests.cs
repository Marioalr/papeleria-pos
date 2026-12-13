using System.Net;
using System.Net.Http.Json;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Servicio;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// Acuerdo de versiones entre la app del celular y el servicio del POS (auditoría 2, A5-05): toda respuesta de la API anuncia el
/// protocolo y la versión mínima de la app en los encabezados, y una app más vieja recibe 426 con un mensaje en español.
/// </summary>
public sealed class VersionCelularApiTests(ServicioDePrueba servicio) : IClassFixture<ServicioDePrueba>
{
    [Fact]
    public async Task La_api_anuncia_su_protocolo_y_version_minima_de_la_app()
    {
        var http = servicio.Fabrica.CreateClient();
        var r = await http.GetAsync("api/estado");

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal(SeguridadCajas.ProtocoloActual.ToString(), Assert.Single(r.Headers.GetValues(SeguridadCajas.EncabezadoPosProtocolo)));
        Assert.Equal(SeguridadCajas.VersionMinimaApp, Assert.Single(r.Headers.GetValues(SeguridadCajas.EncabezadoPosMinApp)));
    }

    [Theory]
    [InlineData("1", "0.5.12")]
    [InlineData("0", "0.5.12")]
    [InlineData("2", "0.5.11")]
    [InlineData("2", "0.4.99")]
    public async Task Una_app_incompatible_recibe_426_en_espanol_con_el_codigo_actualiza_app(string protocolo, string version)
    {
        var http = servicio.Fabrica.CreateClient();
        using var req = new HttpRequestMessage(HttpMethod.Get, "api/estado");
        req.Headers.Add(SeguridadCajas.EncabezadoAppProtocolo, protocolo);
        req.Headers.Add(SeguridadCajas.EncabezadoAppVersion, version);

        var r = await http.SendAsync(req);

        Assert.Equal(HttpStatusCode.UpgradeRequired, r.StatusCode);
        Assert.Equal(SeguridadCajas.ProtocoloActual.ToString(), Assert.Single(r.Headers.GetValues(SeguridadCajas.EncabezadoPosProtocolo)));
        var error = await r.Content.ReadFromJsonAsync<ErrorDto>();
        Assert.NotNull(error);
        Assert.Equal(SeguridadCajas.CodigoActualizaApp, error.Codigo);
        Assert.Contains("Actualiza la app del celular", error.Mensaje);
    }

    [Theory]
    [InlineData("2", "0.5.12")]
    [InlineData("2", "0.6.0")]
    [InlineData("3", "0.5.12-beta.1")]
    public async Task Una_app_compatible_o_sin_encabezados_pasa_sin_bloqueo(string protocolo, string version)
    {
        var http = servicio.Fabrica.CreateClient();
        using var req = new HttpRequestMessage(HttpMethod.Get, "api/estado");
        req.Headers.Add(SeguridadCajas.EncabezadoAppProtocolo, protocolo);
        req.Headers.Add(SeguridadCajas.EncabezadoAppVersion, version);

        var r = await http.SendAsync(req);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
    }
}
