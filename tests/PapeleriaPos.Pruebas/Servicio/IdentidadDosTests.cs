using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Turnos;
using PapeleriaPos.Servicio;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>Las dos formas de la huella de la llave de una caja (auditoría 2, A6-12; docs/propuestas/sesion-y-tls.md, decisión 2).</summary>
public sealed class HuellaDeLaLlaveTests
{
    /// <summary>
    /// Los mismos casos que en la app (Identidad.kt): la caja, el servicio y la app calculan igual la llave del HMAC de la identidad 2.
    /// </summary>
    [Theory]
    [InlineData("llave-de-prueba-1", "5RQ0ktL4w_PDvT8wz8DjXjf_lUr8w33JF04PZasNbXE")]
    [InlineData("otra-llave-de-prueba", "fPzGkbh7kzcP2gWOCjt6uet3c2OaHafM1TMashRcKTY")]
    public void La_huella_sin_tipo_es_la_misma_en_todos_lados(string llave, string esperada) =>
        Assert.Equal(esperada, LlaveCaja.HuellaSinTipo(llave));

    [Fact]
    public void La_forma_dice_si_la_llave_es_de_antes_y_que_equipo_es()
    {
        var llave = LlaveCaja.Nueva();
        var deAntes = LlaveCaja.HuellaDeAntes(llave);
        var deCaja = LlaveCaja.Huella(llave, TipoEquipo.Caja);
        var deCelular = LlaveCaja.Huella(llave, TipoEquipo.Celular);

        Assert.Matches("^[0-9A-F]{64}$", deAntes);
        Assert.True(LlaveCaja.EsDeAntes(deAntes));
        Assert.Null(LlaveCaja.TipoDe(deAntes));
        Assert.Null(LlaveCaja.SinTipo(deAntes));
        foreach (var (huella, tipo) in new[] { (deCaja, TipoEquipo.Caja), (deCelular, TipoEquipo.Celular) })
        {
            // Cabe en la columna de siempre (64), sin migración.
            Assert.InRange(huella.Length, 1, 64);
            Assert.False(LlaveCaja.EsDeAntes(huella));
            Assert.Equal(tipo, LlaveCaja.TipoDe(huella));
            Assert.Equal(LlaveCaja.HuellaSinTipo(llave), LlaveCaja.SinTipo(huella));
        }
        Assert.Equal([deAntes, deCaja, deCelular], LlaveCaja.Guardadas(llave));
        Assert.NotEqual(LlaveCaja.HuellaSinTipo(llave), LlaveCaja.HuellaSinTipo(LlaveCaja.Nueva()));
    }
}

/// <summary>
/// La identidad versión 2 (decisión 1): solo por TLS, solo para una llave de la forma nueva, y atada a la llave del certificado que vio
/// la caja. La versión 1, solo para una llave de la forma de antes. Con Kestrel de verdad.
/// </summary>
public sealed class IdentidadDosTests : IAsyncLifetime
{
    private ServicioDePrueba _servicio = null!;

    public async Task InitializeAsync() => _servicio = await ServicioDePrueba.CrearConKestrelAsync();

    public Task DisposeAsync() => _servicio.DisposeAsync();

    private string LlaveDelServicio => _servicio.Fabrica.Services.GetRequiredService<Lazy<LlaveDelServicio>>().Value.Publica;

    private Uri Direccion(string esquema) => new UriBuilder(_servicio.Direcciones.First(d => d.Scheme == esquema)) { Host = "127.0.0.1" }.Uri;

    /// <summary>La caja 1 con una llave nueva guardada en la forma que se pida; devuelve su id y la llave.</summary>
    private async Task<(Guid Caja, string Llave)> CajaConLlaveAsync(Func<string, string> forma)
    {
        await using var db = _servicio.Base();
        var caja = await db.Cajas.FirstAsync(c => c.Activa);
        var llave = LlaveCaja.Nueva();
        var huella = forma(llave);
        await db.Cajas.Where(c => c.Id == caja.Id).ExecuteUpdateAsync(c => c.SetProperty(x => x.LlaveHuella, huella));
        _servicio.Fabrica.Services.GetRequiredService<LlavesDeCajas>().Olvidar();
        return (caja.Id, llave);
    }

    /// <summary>Un cliente que fija la llave del servicio y anota la llave del certificado que vio en el saludo.</summary>
    private HttpClient Cliente(Action<string> vio) =>
        new(new SocketsHttpHandler
        {
            UseProxy = false,
            AllowAutoRedirect = false,
            SslOptions =
            {
                RemoteCertificateValidationCallback = (_, certificado, _, _) =>
                {
                    if (certificado is null)
                        return false;
                    using var leido = X509CertificateLoader.LoadCertificate(certificado.GetRawCertData());
                    vio(Convert.ToBase64String(leido.PublicKey.ExportSubjectPublicKeyInfo()));
                    return LlaveFijada.EsLaLlave(certificado, LlaveDelServicio);
                },
            },
        }) { Timeout = TimeSpan.FromSeconds(60) };

    [Fact]
    public async Task Por_tls_la_prueba_cuadra_con_la_llave_que_vio_la_caja_y_va_firmada_con_el_puerto()
    {
        var (caja, llave) = await CajaConLlaveAsync(l => LlaveCaja.Huella(l, TipoEquipo.Caja));
        string? vista = null;
        using var http = Cliente(v => vista = v);
        var reto = Descubrimiento.NuevoReto();
        var cifrada = Direccion(Uri.UriSchemeHttps);

        var identidad = (await http.GetFromJsonAsync<IdentidadServicioDosDto>(new Uri(cifrada, $"{Descubrimiento.RutaIdentidadDos}?caja={caja}&reto={reto}")))!;

        var direccion = Descubrimiento.Direccion(cifrada)!;
        Assert.Equal(cifrada.Port, identidad.PuertoCifrado);
        Assert.Equal(LlaveDelServicio, identidad.LlaveDelServicio);
        Assert.True(Descubrimiento.EsLaPrueba(identidad.Prueba,
            Descubrimiento.PruebaDos(LlaveCaja.HuellaSinTipo(llave), caja, reto, direccion, vista!, cifrada.Port)));
        Assert.True(Descubrimiento.FirmaValida(LlaveDelServicio,
            Descubrimiento.MensajeFirmadoDos(caja, reto, direccion, vista!, identidad.PuertoCifrado, identidad.Prueba), identidad.Firma));
    }

    /// <summary>
    /// Alguien en medio con su propio certificado le pasa la pregunta al servicio de verdad: el servicio calcula con la llave de su
    /// certificado, la caja con la que vio (la del de en medio), y no cuadra. Sin la huella de la llave de la caja no la puede rehacer.
    /// </summary>
    [Fact]
    public async Task Alguien_en_medio_con_otro_certificado_no_pasa_la_prueba()
    {
        var (caja, llave) = await CajaConLlaveAsync(l => LlaveCaja.Huella(l, TipoEquipo.Caja));
        using var http = Cliente(_ => { });
        var reto = Descubrimiento.NuevoReto();
        var cifrada = Direccion(Uri.UriSchemeHttps);
        var identidad = (await http.GetFromJsonAsync<IdentidadServicioDosDto>(new Uri(cifrada, $"{Descubrimiento.RutaIdentidadDos}?caja={caja}&reto={reto}")))!;

        using var deEnMedio = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var vistaPorLaCaja = Convert.ToBase64String(deEnMedio.ExportSubjectPublicKeyInfo());

        Assert.False(Descubrimiento.EsLaPrueba(identidad.Prueba,
            Descubrimiento.PruebaDos(LlaveCaja.HuellaSinTipo(llave), caja, reto, Descubrimiento.Direccion(cifrada)!, vistaPorLaCaja, cifrada.Port)));
    }

    [Fact]
    public async Task La_version_2_no_se_contesta_por_http_ni_para_una_llave_de_antes()
    {
        var (caja, _) = await CajaConLlaveAsync(l => LlaveCaja.Huella(l, TipoEquipo.Caja));
        var reto = Descubrimiento.NuevoReto();
        using var enClaro = new HttpClient();

        var porHttp = await enClaro.GetAsync(new Uri(Direccion(Uri.UriSchemeHttp), $"{Descubrimiento.RutaIdentidadDos}?caja={caja}&reto={reto}"));
        Assert.Equal(HttpStatusCode.BadRequest, porHttp.StatusCode);
        Assert.Equal("solo-cifrado", (await porHttp.Content.ReadFromJsonAsync<ErrorDto>())!.Codigo);

        var (deAntes, _) = await CajaConLlaveAsync(LlaveCaja.HuellaDeAntes);
        using var http = Cliente(_ => { });
        var paraUnaDeAntes = await http.GetAsync(new Uri(Direccion(Uri.UriSchemeHttps), $"{Descubrimiento.RutaIdentidadDos}?caja={deAntes}&reto={reto}"));
        Assert.Equal(HttpStatusCode.NotFound, paraUnaDeAntes.StatusCode);
    }

    [Fact]
    public async Task La_version_1_solo_se_firma_para_una_llave_de_la_forma_de_antes()
    {
        var reto = Descubrimiento.NuevoReto();
        using var enClaro = new HttpClient();
        var http = Direccion(Uri.UriSchemeHttp);

        var (deAntes, llave) = await CajaConLlaveAsync(LlaveCaja.HuellaDeAntes);
        var identidad = (await enClaro.GetFromJsonAsync<IdentidadServicioDto>(new Uri(http, $"{Descubrimiento.RutaIdentidad}?caja={deAntes}&reto={reto}")))!;
        Assert.True(Descubrimiento.EsLaPrueba(identidad.Prueba, Descubrimiento.Prueba(LlaveCaja.HuellaDeAntes(llave), deAntes, reto, Descubrimiento.Direccion(http)!)));

        var (nueva, _) = await CajaConLlaveAsync(l => LlaveCaja.Huella(l, TipoEquipo.Caja));
        var paraUnaNueva = await enClaro.GetAsync(new Uri(http, $"{Descubrimiento.RutaIdentidad}?caja={nueva}&reto={reto}"));
        Assert.Equal(HttpStatusCode.NotFound, paraUnaNueva.StatusCode);
    }
}
