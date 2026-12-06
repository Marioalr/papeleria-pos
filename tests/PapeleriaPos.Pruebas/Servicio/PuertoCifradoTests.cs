using System.Net;
using System.Net.Http.Json;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Servicio;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// TLS en la red de la tienda (auditoría 2, A6-12; docs/propuestas/sesion-y-tls.md, decisión 1): el certificado sale de la llave del
/// servicio, las cajas fijan esa llave y por TLS solo sale /api. Con Kestrel de verdad, en puertos libres de esta PC.
/// </summary>
public sealed class PuertoCifradoTests(Xunit.Abstractions.ITestOutputHelper salida) : IAsyncLifetime
{
    private ServicioDePrueba _servicio = null!;

    public async Task InitializeAsync() => _servicio = await ServicioDePrueba.CrearConKestrelAsync();

    public Task DisposeAsync() => _servicio.DisposeAsync();

    private string LlaveDelServicio => _servicio.Fabrica.Services.GetRequiredService<Lazy<LlaveDelServicio>>().Value.Publica;

    /// <summary>Escucha en todas las redes («*»): la prueba se conecta por esta misma PC.</summary>
    private Uri Cifrada => new UriBuilder(_servicio.Direcciones.Single(d => d.Scheme == Uri.UriSchemeHttps)) { Host = "127.0.0.1" }.Uri;

    private static HttpClient Cliente(Func<string?> llave)
    {
        var manejador = new SocketsHttpHandler
        {
            UseProxy = false,
            AllowAutoRedirect = false,
            SslOptions = { RemoteCertificateValidationCallback = LlaveFijada.Revision(llave) },
        };
        return new HttpClient(manejador) { Timeout = TimeSpan.FromSeconds(60) };
    }

    [Fact]
    public async Task El_http_sigue_primero_y_por_tls_contesta_con_la_llave_del_servicio()
    {
        var direcciones = _servicio.Direcciones;
        Assert.Equal(Uri.UriSchemeHttp, direcciones[0].Scheme);
        Assert.Contains(direcciones, d => d.Scheme == Uri.UriSchemeHttps);

        using var http = Cliente(() => LlaveDelServicio);
        var estado = await http.GetFromJsonAsync<EstadoServicioDto>(new Uri(Cifrada, "api/estado"));

        Assert.NotNull(estado);
    }

    [Fact]
    public async Task Con_otra_llave_guardada_el_saludo_no_pasa()
    {
        using var otra = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var ajena = Convert.ToBase64String(otra.ExportSubjectPublicKeyInfo());
        using var http = Cliente(() => ajena);

        var error = await Assert.ThrowsAsync<HttpRequestException>(() => http.GetAsync(new Uri(Cifrada, "api/estado")));

        Assert.IsAssignableFrom<AuthenticationException>(error.InnerException);
    }

    [Fact]
    public async Task Por_tls_solo_sale_la_api()
    {
        using var http = Cliente(() => LlaveDelServicio);

        foreach (var pagina in new[] { "conteo", "", "_blazor", "_framework/blazor.web.js", "app.css" })
            Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync(new Uri(Cifrada, pagina))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync(new Uri(Cifrada, "api/estado"))).StatusCode);
    }

    [Fact]
    public async Task Al_arrancar_el_servicio_calienta_su_propio_saludo()
    {
        var calentar = _servicio.Fabrica.Services.GetServices<IHostedService>().OfType<CalentarElSaludo>().Single();
        await calentar.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(90));

        Assert.NotNull(calentar.Tardo);
        // Lo medido queda en el .trx del CI (en Windows, la primera tarda segundos): con eso se fijan los plazos (decisión 7).
        salida.WriteLine($"Servicio: la primera conexión cifrada tardó {calentar.Tardo.Value.Primera.TotalMilliseconds:0} ms; la segunda, {calentar.Tardo.Value.Segunda.TotalMilliseconds:0} ms.");
    }

    [Fact]
    public void El_certificado_es_de_la_llave_del_servicio_con_un_nombre_neutro_y_diez_anios()
    {
        var certificado = _servicio.Fabrica.Services.GetRequiredService<CertificadoDelServicio>().Certificado;

        Assert.Equal(LlaveDelServicio, Convert.ToBase64String(certificado.PublicKey.ExportSubjectPublicKeyInfo()));
        Assert.Equal(CertificadoDelServicio.Nombre, certificado.Subject);
        Assert.Equal(certificado.Subject, certificado.Issuer);
        Assert.InRange(certificado.NotBefore.ToUniversalTime(), DateTime.UtcNow.AddDays(-1).AddMinutes(-5), DateTime.UtcNow.AddDays(-1).AddMinutes(5));
        Assert.InRange(certificado.NotAfter.ToUniversalTime(), DateTime.UtcNow.AddYears(10).AddDays(-1), DateTime.UtcNow.AddYears(10).AddDays(1));
        Assert.False(certificado.Extensions.OfType<X509BasicConstraintsExtension>().Single().CertificateAuthority);
        Assert.True(certificado.HasPrivateKey);
    }
}

/// <summary>Lo que cuenta al fijar la llave: la llave, y nada más (ni el nombre, ni las fechas, ni la cadena).</summary>
public sealed class LlaveFijadaTests
{
    private static X509Certificate2 Certificado(ECDsa llave, string nombre, DateTimeOffset desde, DateTimeOffset hasta) =>
        new CertificateRequest(nombre, llave, HashAlgorithmName.SHA256).CreateSelfSigned(desde, hasta);

    [Fact]
    public void Con_la_llave_guardada_pasa_aunque_el_nombre_y_las_fechas_no_sirvan()
    {
        using var llave = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var guardada = Convert.ToBase64String(llave.ExportSubjectPublicKeyInfo());
        using var vencido = Certificado(llave, "CN=otro nombre", DateTimeOffset.UtcNow.AddYears(-3), DateTimeOffset.UtcNow.AddYears(-2));

        Assert.True(LlaveFijada.EsLaLlave(vencido, guardada));
    }

    [Fact]
    public void Con_otra_llave_no_pasa_aunque_el_nombre_y_las_fechas_sean_los_buenos()
    {
        using var buena = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var otra = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var guardada = Convert.ToBase64String(buena.ExportSubjectPublicKeyInfo());
        using var impostor = Certificado(otra, CertificadoDelServicio.Nombre, DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(10));

        Assert.False(LlaveFijada.EsLaLlave(impostor, guardada));
        Assert.False(LlaveFijada.EsLaLlave(impostor, null));
        Assert.False(LlaveFijada.EsLaLlave(impostor, "no es base64"));
        Assert.False(LlaveFijada.EsLaLlave(null, guardada));
    }
}
