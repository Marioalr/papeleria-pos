using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using PapeleriaPos.Datos.Central;
using PapeleriaPos.Servicio;
using PapeleriaPos.Servicio.Central;
using PapeleriaPos.Servicio.Central.Panel;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// El panel mínimo de solo consulta, paso P1b (docs/propuestas/central-panel.md, §3 y §6 «P1b, la entrada»;
/// docs/propuestas/sesion-y-tls.md, «El navegador»): entrada, poner/cambiar contraseña, salida por POST, sesión en central.db
/// (30 min sin uso / 12 h máximo), cookie __Host- Secure/HttpOnly/SameSite=Strict, DataProtection en la carpeta del central,
/// cabeceras de seguridad en toda respuesta, freno 5 intentos / 15 min sin confianza local y cero secretos en los registros.
/// </summary>
public sealed partial class PanelDelCentralTests : IDisposable
{
    private readonly string _carpeta = Path.Combine(Path.GetTempPath(), $"pos-central-panel-{Guid.NewGuid():N}");
    private readonly RelojDePrueba _reloj = RelojDePrueba.AlMediodia();
    private readonly RegistroEnMemoria _registro = new();
    private IPAddress _ipActual = IPAddress.Parse("100.64.0.20");

    public PanelDelCentralTests() => Directory.CreateDirectory(_carpeta);

    public void Dispose() => ArchivosDePrueba.BorrarCarpeta(_carpeta);

    [GeneratedRegex("name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"")]
    private static partial Regex PatronFicha();

    private FabricaDePrueba CrearCentral(Action<IWebHostBuilder>? extra = null, string? urls = null) => new(b =>
    {
        b.UseSetting(ModoCentral.Clave, "Central");
        b.UseSetting(ModoCentral.ClavePanel, "true");
        b.UseSetting("Central:Urls", urls ?? "http://127.0.0.1:5080;https://127.0.0.1:5443");
        b.UseSetting("Datos:Carpeta", _carpeta);
        b.ConfigureTestServices(s =>
        {
            s.RemoveAll<TimeProvider>();
            s.AddSingleton<TimeProvider>(_reloj);
            s.AddSingleton<ILoggerProvider>(_registro);
            s.AddSingleton<IStartupFilter>(new IpDePrueba(() => _ipActual));
        });
        extra?.Invoke(b);
    });

    private static HttpClient CrearClienteHttps(FabricaDePrueba fabrica, CookieContainer? cookies = null)
    {
        var handler = new CookieHttpHandler(fabrica.Server.CreateHandler(), cookies ?? new CookieContainer());
        return new HttpClient(handler) { BaseAddress = new Uri("https://localhost") };
    }

    private static HttpClient CrearClienteHttp(FabricaDePrueba fabrica) =>
        fabrica.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("http://localhost"),
            AllowAutoRedirect = false,
        });

    private async Task<string> CrearCuentaConClavePropiaAsync(string nombre, string clave)
    {
        await CentralDbContext.PrepararAsync(_carpeta);
        var cuentas = new CuentasDelPanel(_carpeta, _reloj);
        var emitida = await cuentas.CrearCuentaAsync(nombre);
        Assert.IsType<ResultadoCambioContrasena.Cambiada>(
            await cuentas.EstablecerContrasenaConTemporalAsync(nombre, emitida.Temporal, clave));
        return emitida.Temporal;
    }

    private static string ExtraerFicha(string html)
    {
        var match = PatronFicha().Match(html);
        Assert.True(match.Success, $"No se encontró la ficha antifalsificación en el HTML:\n{html}");
        return WebUtility.HtmlDecode(match.Groups[1].Value);
    }

    private static async Task<HttpResponseMessage> EntrarPorFormularioAsync(HttpClient cliente, string nombre, string contrasena)
    {
        var get = await cliente.GetAsync("/entrar");
        Assert.Equal(HttpStatusCode.OK, get.StatusCode);
        var ficha = ExtraerFicha(await get.Content.ReadAsStringAsync());
        return await cliente.PostAsync("/entrar", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = ficha,
            ["nombre"] = nombre,
            ["contrasena"] = contrasena,
        }));
    }

    private static void AfirmarCabeceras(HttpResponseMessage respuesta)
    {
        Assert.True(respuesta.Headers.TryGetValues("Content-Security-Policy", out var csp));
        Assert.Equal("default-src 'self'; frame-ancestors 'none'", Assert.Single(csp));

        Assert.True(respuesta.Headers.TryGetValues("Referrer-Policy", out var refPolicy));
        Assert.Equal("no-referrer", Assert.Single(refPolicy));

        Assert.True(respuesta.Headers.TryGetValues("X-Content-Type-Options", out var nosniff));
        Assert.Equal("nosniff", Assert.Single(nosniff));

        Assert.NotNull(respuesta.Headers.CacheControl);
        Assert.True(respuesta.Headers.CacheControl!.NoStore);
    }

    [Fact]
    public async Task Por_el_puerto_http_de_los_lotes_el_panel_contesta_404_y_por_https_si_atiende()
    {
        Directory.CreateDirectory(_carpeta);
        var rutaCert = Path.Combine(_carpeta, "panel-prueba.pfx");
        using (var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256))
        {
            var req = new CertificateRequest("CN=127.0.0.1", ecdsa, HashAlgorithmName.SHA256);
            var san = new SubjectAlternativeNameBuilder();
            san.AddIpAddress(IPAddress.Loopback);
            req.CertificateExtensions.Add(san.Build());
            using var cert = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(7));
            await File.WriteAllBytesAsync(rutaCert, cert.Export(X509ContentType.Pfx, "clave-pfx-prueba"));
        }

        await using var fabrica = CrearCentral(b =>
        {
            b.UseSetting(ModoCentral.ClaveCertificado, rutaCert);
            b.UseSetting(ModoCentral.ClaveCertificadoClave, "clave-pfx-prueba");
        }, urls: "http://127.0.0.1:0;https://127.0.0.1:0");
        fabrica.UseKestrel();
        fabrica.StartServer();

        var direcciones = fabrica.Services.GetRequiredService<IServer>().Features
            .Get<IServerAddressesFeature>()!.Addresses
            .Select(a => new Uri(a))
            .ToList();
        var puertoHttp = direcciones.Single(d => d.Scheme == Uri.UriSchemeHttp);
        var puertoHttps = direcciones.Single(d => d.Scheme == Uri.UriSchemeHttps);

        using var clienteHttp = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false }) { BaseAddress = puertoHttp };
        using var clienteHttps = new HttpClient(new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            SslOptions = { RemoteCertificateValidationCallback = (_, _, _, _) => true },
        })
        { BaseAddress = puertoHttps };

        // Por el puerto HTTP de los lotes, la API del central sigue contestando, pero el panel no existe (404).
        Assert.Equal(HttpStatusCode.OK, (await clienteHttp.GetAsync("/api/central/estado")).StatusCode);
        foreach (var ruta in new[] { "/", "/entrar", "/contrasena", "/panel.css" })
            Assert.Equal(HttpStatusCode.NotFound, (await clienteHttp.GetAsync(ruta)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await clienteHttp.PostAsync("/entrar", new FormUrlEncodedContent([]))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await clienteHttp.PostAsync("/salir", new FormUrlEncodedContent([]))).StatusCode);

        // Por el puerto HTTPS del panel sí atiende.
        var entrada = await clienteHttps.GetAsync("/entrar");
        Assert.Equal(HttpStatusCode.OK, entrada.StatusCode);
        AfirmarCabeceras(entrada);
        var css = await clienteHttps.GetAsync("/panel.css");
        Assert.Equal(HttpStatusCode.OK, css.StatusCode);
        AfirmarCabeceras(css);
    }

    [Fact]
    public async Task Sin_sesion_toda_pagina_manda_a_la_entrada_tambien_desde_127_0_0_1()
    {
        _ipActual = IPAddress.Loopback;
        await using var fabrica = CrearCentral();
        using var cliente = CrearClienteHttps(fabrica);
        using var clienteHttp = CrearClienteHttp(fabrica);

        // Sin confianza local: incluso 127.0.0.1 sin sesión va a /entrar.
        var raiz = await cliente.GetAsync("/");
        Assert.Equal(HttpStatusCode.Redirect, raiz.StatusCode);
        Assert.Equal("/entrar", RutaDe(raiz.Headers.Location));
        AfirmarCabeceras(raiz);

        // En TestServer por http:// también contesta 404.
        Assert.Equal(HttpStatusCode.NotFound, (await clienteHttp.GetAsync("/entrar")).StatusCode);
    }

    [Fact]
    public async Task Una_cuenta_que_no_existe_y_una_contrasena_mala_reciben_la_misma_respuesta()
    {
        await CrearCuentaConClavePropiaAsync("encargado", "ClaveBuenaSegura#1");
        await using var fabrica = CrearCentral();

        _ipActual = IPAddress.Parse("100.64.0.31");
        using var c1 = CrearClienteHttps(fabrica);
        var rMala = await EntrarPorFormularioAsync(c1, "encargado", "ClaveEquivocada#1");
        var htmlMala = await rMala.Content.ReadAsStringAsync();

        _ipActual = IPAddress.Parse("100.64.0.32");
        using var c2 = CrearClienteHttps(fabrica);
        var rInexistente = await EntrarPorFormularioAsync(c2, "cuenta-que-no-existe", "ClaveEquivocada#1");
        var htmlInexistente = await rInexistente.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.Unauthorized, rMala.StatusCode);
        Assert.Equal(rMala.StatusCode, rInexistente.StatusCode);
        Assert.Contains(CuentasDelPanel.MensajeAccesoRechazado, WebUtility.HtmlDecode(htmlMala), StringComparison.Ordinal);
        Assert.Contains(CuentasDelPanel.MensajeAccesoRechazado, WebUtility.HtmlDecode(htmlInexistente), StringComparison.Ordinal);
        Assert.Equal(PatronFicha().Replace(htmlMala, "TOKEN"), PatronFicha().Replace(htmlInexistente, "TOKEN"));
    }

    [Fact]
    public async Task Cinco_contrasenas_malas_bloquean_15_minutos_por_cuenta_y_por_direccion_y_dejan_aviso_sin_lo_tecleado()
    {
        const string ClaveBuena = "ClaveBuenaSegura#2";
        const string ClaveMala = "ClaveMalaNoDebeSalir#99";
        const string NombreSecretoInexistente = "ContrasenaTecleadaEnNombre#88";

        await CrearCuentaConClavePropiaAsync("encargado", ClaveBuena);
        await CrearCuentaConClavePropiaAsync("otra", ClaveBuena);
        await using var fabrica = CrearCentral();

        // 1. Desde 127.0.0.1 (sin confianza local): 5 intentos fallidos contra cuenta inexistente bloquean la IP 15 min.
        _ipActual = IPAddress.Loopback;
        using var clienteLoopback = CrearClienteHttps(fabrica);
        for (var i = 0; i < 4; i++)
            Assert.Equal(HttpStatusCode.Unauthorized, (await EntrarPorFormularioAsync(clienteLoopback, NombreSecretoInexistente, ClaveMala)).StatusCode);

        var quinto = await EntrarPorFormularioAsync(clienteLoopback, NombreSecretoInexistente, ClaveMala);
        Assert.Equal(HttpStatusCode.TooManyRequests, quinto.StatusCode);
        Assert.Contains(IntentosDelPanel.MensajeBloqueado, await quinto.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        // Ni siquiera otra cuenta válida puede entrar desde esa IP mientras dura el bloqueo.
        var bloqueadaOtra = await EntrarPorFormularioAsync(clienteLoopback, "otra", ClaveBuena);
        Assert.Equal(HttpStatusCode.TooManyRequests, bloqueadaOtra.StatusCode);

        // 2. Cinco intentos desde 5 IPs distintas contra "encargado": bloquean la cuenta aunque se pruebe desde una 6a IP con la clave buena.
        for (var i = 0; i < 5; i++)
        {
            _ipActual = IPAddress.Parse($"100.64.1.{10 + i}");
            using var clienteDistinto = CrearClienteHttps(fabrica);
            var intento = await EntrarPorFormularioAsync(clienteDistinto, "encargado", ClaveMala);
            Assert.Equal(i < 4 ? HttpStatusCode.Unauthorized : HttpStatusCode.TooManyRequests, intento.StatusCode);
        }
        _ipActual = IPAddress.Parse("100.64.1.99");
        using var sextaIp = CrearClienteHttps(fabrica);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await EntrarPorFormularioAsync(sextaIp, "encargado", ClaveBuena)).StatusCode);

        // Revisar avisos en central.db y central-avisos: dice cuántos, dirección y cuenta si existe, sin repetir lo tecleado.
        var salidaAvisos = new StringWriter();
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Datos:Carpeta"] = _carpeta }).Build();
        Assert.Equal(0, await AvisosDelCentralEnLaConsola.CorrerAsync(config, salidaAvisos));
        var textoAvisos = salidaAvisos.ToString();
        Assert.Contains("5 intentos fallidos", textoAvisos, StringComparison.Ordinal);
        Assert.Contains("127.0.0.1", textoAvisos, StringComparison.Ordinal);
        Assert.Contains("encargado", textoAvisos, StringComparison.Ordinal);
        Assert.DoesNotContain(NombreSecretoInexistente, textoAvisos, StringComparison.Ordinal);
        Assert.DoesNotContain(ClaveMala, textoAvisos, StringComparison.Ordinal);
        Assert.DoesNotContain(ClaveBuena, textoAvisos, StringComparison.Ordinal);

        // 3. Al pasar 15 minutos, se levanta el bloqueo y la cuenta buena entra.
        _reloj.Avanzar(TimeSpan.FromMinutes(15));
        var trasEspera = await EntrarPorFormularioAsync(sextaIp, "encargado", ClaveBuena);
        Assert.Equal(HttpStatusCode.Redirect, trasEspera.StatusCode);
        Assert.Equal("/", trasEspera.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task La_sesion_vence_a_los_30_minutos_sin_uso_y_a_las_12_horas_con_el_reloj_fijo()
    {
        await CrearCuentaConClavePropiaAsync("encargado", "ClaveRelojSegura#1");
        await using var fabrica = CrearCentral();

        // 1. Vencimiento a los 30 minutos sin uso.
        using var cliente1 = CrearClienteHttps(fabrica);
        var entrar1 = await EntrarPorFormularioAsync(cliente1, "encargado", "ClaveRelojSegura#1");
        Assert.Equal(HttpStatusCode.Redirect, entrar1.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await cliente1.GetAsync("/")).StatusCode);

        _reloj.Avanzar(TimeSpan.FromMinutes(29));
        Assert.Equal(HttpStatusCode.OK, (await cliente1.GetAsync("/")).StatusCode);

        _reloj.Avanzar(TimeSpan.FromMinutes(30));
        var vencidaInactiva = await cliente1.GetAsync("/");
        Assert.Equal(HttpStatusCode.Redirect, vencidaInactiva.StatusCode);
        Assert.Equal("/entrar", RutaDe(vencidaInactiva.Headers.Location));

        // 2. Vencimiento absoluto a las 12 horas aunque se use seguido.
        using var cliente2 = CrearClienteHttps(fabrica);
        var entrar2 = await EntrarPorFormularioAsync(cliente2, "encargado", "ClaveRelojSegura#1");
        Assert.Equal(HttpStatusCode.Redirect, entrar2.StatusCode);

        for (var i = 0; i < 35; i++)
        {
            _reloj.Avanzar(TimeSpan.FromMinutes(20));
            Assert.Equal(HttpStatusCode.OK, (await cliente2.GetAsync("/")).StatusCode);
        }
        _reloj.Avanzar(TimeSpan.FromMinutes(19));
        Assert.Equal(HttpStatusCode.OK, (await cliente2.GetAsync("/")).StatusCode);

        _reloj.Avanzar(TimeSpan.FromMinutes(1));
        var vencidaDoceHoras = await cliente2.GetAsync("/");
        Assert.Equal(HttpStatusCode.Redirect, vencidaDoceHoras.StatusCode);
        Assert.Equal("/entrar", RutaDe(vencidaDoceHoras.Headers.Location));
    }

    [Fact]
    public async Task Una_cuenta_apagada_o_una_sesion_cerrada_desde_el_central_dejan_de_entrar_en_la_siguiente_pagina()
    {
        await CrearCuentaConClavePropiaAsync("encargado", "ClaveRevocarSegura#1");
        await using var fabrica = CrearCentral();
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Datos:Carpeta"] = _carpeta }).Build();

        // 1. Apagar la cuenta con central-cuenta: en la siguiente página ya no entra.
        using var c1 = CrearClienteHttps(fabrica);
        Assert.Equal(HttpStatusCode.Redirect, (await EntrarPorFormularioAsync(c1, "encargado", "ClaveRevocarSegura#1")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await c1.GetAsync("/")).StatusCode);

        Assert.Equal(0, await CuentasEnLaConsola.CorrerAsync(config, ["--apagar", "encargado"], TextWriter.Null, TextWriter.Null, _reloj));
        var trasApagar = await c1.GetAsync("/");
        Assert.Equal(HttpStatusCode.Redirect, trasApagar.StatusCode);
        Assert.Equal("/entrar", RutaDe(trasApagar.Headers.Location));

        // 2. Volver a encender, entrar y cerrar la sesión desde central-cuenta --cerrar-sesion: en la siguiente página ya no entra.
        Assert.Equal(0, await CuentasEnLaConsola.CorrerAsync(config, ["--encender", "encargado"], TextWriter.Null, TextWriter.Null, _reloj));
        using var c2 = CrearClienteHttps(fabrica);
        Assert.Equal(HttpStatusCode.Redirect, (await EntrarPorFormularioAsync(c2, "encargado", "ClaveRevocarSegura#1")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await c2.GetAsync("/")).StatusCode);

        Assert.Equal(0, await CuentasEnLaConsola.CorrerAsync(config, ["--cerrar-sesion", "encargado"], TextWriter.Null, TextWriter.Null, _reloj));
        var trasCerrar = await c2.GetAsync("/");
        Assert.Equal(HttpStatusCode.Redirect, trasCerrar.StatusCode);
        Assert.Equal("/entrar", RutaDe(trasCerrar.Headers.Location));
    }

    [Fact]
    public async Task Primera_entrada_con_temporal_pide_poner_contrasena_propia_y_cambiarla_cierra_las_otras_sesiones()
    {
        await CentralDbContext.PrepararAsync(_carpeta);
        var cuentas = new CuentasDelPanel(_carpeta, _reloj);
        var emitida = await cuentas.CrearCuentaAsync("encargado");
        await using var fabrica = CrearCentral();

        // 1. Entrar con la temporal manda a /contrasena sin dar sesión ni cookie de sesión.
        var cookies1 = new CookieContainer();
        using var c1 = CrearClienteHttps(fabrica, cookies1);
        var entrarTemporal = await EntrarPorFormularioAsync(c1, "encargado", emitida.Temporal);
        Assert.Equal(HttpStatusCode.Redirect, entrarTemporal.StatusCode);
        Assert.StartsWith("/contrasena", entrarTemporal.Headers.Location?.OriginalString, StringComparison.Ordinal);
        Assert.Null(cookies1.GetCookies(new Uri("https://localhost"))[PanelDelCentral.NombreCookie]);
        Assert.Equal(HttpStatusCode.Redirect, (await c1.GetAsync("/")).StatusCode);

        // 2. Poner la contraseña propia en /contrasena crea sesión, registra entrada y manda a /.
        var getContrasena1 = await c1.GetAsync(entrarTemporal.Headers.Location!);
        Assert.Equal(HttpStatusCode.OK, getContrasena1.StatusCode);
        var ficha1 = ExtraerFicha(await getContrasena1.Content.ReadAsStringAsync());
        const string ClavePropia1 = "PropiaInicialSegura#1";
        var postPoner = await c1.PostAsync("/contrasena", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = ficha1,
            ["nombre"] = "encargado",
            ["actual"] = emitida.Temporal,
            ["nueva"] = ClavePropia1,
            ["confirmar"] = ClavePropia1,
        }));
        Assert.Equal(HttpStatusCode.Redirect, postPoner.StatusCode);
        Assert.Equal("/", postPoner.Headers.Location?.OriginalString);
        Assert.Equal(HttpStatusCode.OK, (await c1.GetAsync("/")).StatusCode);

        // 3. Abrir una segunda sesión (c2); cambiar la contraseña desde c1 mantiene c1 viva y cierra c2.
        using var c2 = CrearClienteHttps(fabrica);
        Assert.Equal(HttpStatusCode.Redirect, (await EntrarPorFormularioAsync(c2, "encargado", ClavePropia1)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await c2.GetAsync("/")).StatusCode);

        var getContrasenaAuth = await c1.GetAsync("/contrasena");
        Assert.Equal(HttpStatusCode.OK, getContrasenaAuth.StatusCode);
        var fichaCambio = ExtraerFicha(await getContrasenaAuth.Content.ReadAsStringAsync());
        const string ClavePropia2 = "PropiaCambiadaSegura#2";
        var postCambio = await c1.PostAsync("/contrasena", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = fichaCambio,
            ["actual"] = ClavePropia1,
            ["nueva"] = ClavePropia2,
            ["confirmar"] = ClavePropia2,
        }));
        Assert.Equal(HttpStatusCode.OK, postCambio.StatusCode);
        Assert.Contains("cerraron tus demás sesiones", WebUtility.HtmlDecode(await postCambio.Content.ReadAsStringAsync()), StringComparison.Ordinal);

        Assert.Equal(HttpStatusCode.OK, (await c1.GetAsync("/")).StatusCode);
        var c2Rechazada = await c2.GetAsync("/");
        Assert.Equal(HttpStatusCode.Redirect, c2Rechazada.StatusCode);
        Assert.Equal("/entrar", RutaDe(c2Rechazada.Headers.Location));
    }

    [Fact]
    public async Task Envios_sin_ficha_se_rechazan_y_salir_por_get_no_cierra_nada()
    {
        await CrearCuentaConClavePropiaAsync("encargado", "ClaveCsrfSegura#1");
        await using var fabrica = CrearCentral();
        using var cliente = CrearClienteHttps(fabrica);

        // 1. POST /entrar y POST /contrasena sin ficha -> 400 Bad Request.
        var entrarSinFicha = await cliente.PostAsync("/entrar", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["nombre"] = "encargado",
            ["contrasena"] = "ClaveCsrfSegura#1",
        }));
        Assert.Equal(HttpStatusCode.BadRequest, entrarSinFicha.StatusCode);
        AfirmarCabeceras(entrarSinFicha);

        var contraSinFicha = await cliente.PostAsync("/contrasena", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["nombre"] = "encargado",
            ["actual"] = "ClaveCsrfSegura#1",
            ["nueva"] = "OtraClaveSegura#2",
            ["confirmar"] = "OtraClaveSegura#2",
        }));
        Assert.Equal(HttpStatusCode.BadRequest, contraSinFicha.StatusCode);
        AfirmarCabeceras(contraSinFicha);

        // 2. Ya dentro, GET /salir NO cierra la sesión y POST /salir sin ficha se rechaza sin cerrar la sesión.
        Assert.Equal(HttpStatusCode.Redirect, (await EntrarPorFormularioAsync(cliente, "encargado", "ClaveCsrfSegura#1")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await cliente.GetAsync("/")).StatusCode);

        var salirGet = await cliente.GetAsync("/salir");
        Assert.Equal(HttpStatusCode.MethodNotAllowed, salirGet.StatusCode);
        AfirmarCabeceras(salirGet);
        Assert.Equal(HttpStatusCode.OK, (await cliente.GetAsync("/")).StatusCode);

        var salirPostSinFicha = await cliente.PostAsync("/salir", new FormUrlEncodedContent([]));
        Assert.Equal(HttpStatusCode.BadRequest, salirPostSinFicha.StatusCode);
        AfirmarCabeceras(salirPostSinFicha);
        Assert.Equal(HttpStatusCode.OK, (await cliente.GetAsync("/")).StatusCode);

        var contraAuthSinFicha = await cliente.PostAsync("/contrasena", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["actual"] = "ClaveCsrfSegura#1",
            ["nueva"] = "OtraClaveSegura#2",
            ["confirmar"] = "OtraClaveSegura#2",
        }));
        Assert.Equal(HttpStatusCode.BadRequest, contraAuthSinFicha.StatusCode);

        // 3. POST /salir con ficha sí cierra la sesión en central.db y borra la cookie.
        var inicioHtml = await (await cliente.GetAsync("/")).Content.ReadAsStringAsync();
        var fichaSalir = ExtraerFicha(inicioHtml);
        var salirOk = await cliente.PostAsync("/salir", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = fichaSalir,
        }));
        Assert.Equal(HttpStatusCode.Redirect, salirOk.StatusCode);
        Assert.StartsWith("/entrar", salirOk.Headers.Location?.OriginalString, StringComparison.Ordinal);

        Assert.Equal(HttpStatusCode.Redirect, (await cliente.GetAsync("/")).StatusCode);
        var cuentas = new CuentasDelPanel(_carpeta, _reloj);
        Assert.Equal(0, await cuentas.ContarSesionesActivasAsync("encargado"));
    }

    [Fact]
    public async Task La_cookie_sale_con_Secure_HttpOnly_SameSiteStrict_y_llaves_persistidas_en_carpeta_del_central()
    {
        await CrearCuentaConClavePropiaAsync("encargado", "ClaveCookieSegura#1");
        var cookies = new CookieContainer();

        await using (var fabrica1 = CrearCentral())
        {
            using var c1 = CrearClienteHttps(fabrica1, cookies);
            var getEntrada = await c1.GetAsync("/entrar");
            Assert.Equal(HttpStatusCode.OK, getEntrada.StatusCode);
            var antiforgeryCookie = Assert.Single(getEntrada.Headers.GetValues("Set-Cookie"),
                c => c.StartsWith(PanelDelCentral.NombreCookieAntiforgery + "=", StringComparison.Ordinal));
            Assert.Contains("secure", antiforgeryCookie, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("httponly", antiforgeryCookie, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("samesite=strict", antiforgeryCookie, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("path=/", antiforgeryCookie, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("domain=", antiforgeryCookie, StringComparison.OrdinalIgnoreCase);

            var ficha = ExtraerFicha(await getEntrada.Content.ReadAsStringAsync());
            var entrar = await c1.PostAsync("/entrar", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = ficha,
                ["nombre"] = "encargado",
                ["contrasena"] = "ClaveCookieSegura#1",
            }));
            Assert.Equal(HttpStatusCode.Redirect, entrar.StatusCode);

            var setCookies = entrar.Headers.GetValues("Set-Cookie").ToList();
            var sesionCookie = Assert.Single(setCookies, c => c.StartsWith(PanelDelCentral.NombreCookie + "=", StringComparison.Ordinal));
            Assert.Contains("secure", sesionCookie, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("httponly", sesionCookie, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("samesite=strict", sesionCookie, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("path=/", sesionCookie, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("domain=", sesionCookie, StringComparison.OrdinalIgnoreCase);
        }

        var carpetaLlaves = Path.Combine(_carpeta, PanelDelCentral.CarpetaLlaves);
        Assert.True(Directory.Exists(carpetaLlaves));
        Assert.NotEmpty(Directory.GetFiles(carpetaLlaves, "key-*.xml"));
        if (!OperatingSystem.IsWindows())
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(carpetaLlaves));

        // Al reiniciar el central sobre la misma carpeta, la cookie sigue siendo válida (llaves persistidas en disco).
        await using (var fabrica2 = CrearCentral())
        {
            using var c2 = CrearClienteHttps(fabrica2, cookies);
            Assert.Equal(HttpStatusCode.OK, (await c2.GetAsync("/")).StatusCode);
        }
    }

    [Fact]
    public async Task Toda_respuesta_del_panel_lleva_cabeceras_de_seguridad_y_sin_scripts_ni_estilos_inline()
    {
        await CrearCuentaConClavePropiaAsync("encargado", "ClaveCabeceras#1");
        await using var fabrica = CrearCentral();
        using var cliente = CrearClienteHttps(fabrica);

        var respuestas = new List<HttpResponseMessage>
        {
            await cliente.GetAsync("/"),
            await cliente.GetAsync("/entrar"),
            await cliente.GetAsync("/contrasena"),
            await cliente.GetAsync("/panel.css"),
            await cliente.GetAsync("/salir"),
            await cliente.GetAsync("/no-existe-en-el-panel"),
            await cliente.PostAsync("/entrar", new FormUrlEncodedContent([])),
        };
        var entrar = await EntrarPorFormularioAsync(cliente, "encargado", "ClaveCabeceras#1");
        respuestas.Add(entrar);
        var inicio = await cliente.GetAsync("/");
        var fichaSalir = ExtraerFicha(await inicio.Content.ReadAsStringAsync());
        respuestas.Add(inicio);
        var contrasenaAuth = await cliente.GetAsync("/contrasena");
        var fichaCambio = ExtraerFicha(await contrasenaAuth.Content.ReadAsStringAsync());
        respuestas.Add(contrasenaAuth);
        respuestas.Add(await cliente.PostAsync("/contrasena", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = fichaCambio,
            ["actual"] = "ClaveCabeceras#1",
            ["nueva"] = "ClaveCabeceras#2",
            ["confirmar"] = "ClaveCabeceras#2",
        })));
        respuestas.Add(await cliente.PostAsync("/salir", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = fichaSalir,
        })));

        foreach (var r in respuestas)
        {
            AfirmarCabeceras(r);
            if (r.Content.Headers.ContentType?.MediaType == "text/html")
            {
                var html = await r.Content.ReadAsStringAsync();
                Assert.DoesNotContain("<script", html, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("<style", html, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("style=", html, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("onclick=", html, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("javascript:", html, StringComparison.OrdinalIgnoreCase);
            }
        }
    }

    [Fact]
    public async Task Queda_rastro_en_central_db_y_ni_la_contrasena_ni_la_sesion_aparecen_en_registros()
    {
        const string Clave1 = "ClaveRastroUno#2026";
        const string Clave2 = "ClaveRastroDos#2026";
        const string ClaveMala = "IntentoMaloSecreto#99";
        const string NombreFalso = "ClaveEnLugarDeCuenta#77";

        var temporal = await CrearCuentaConClavePropiaAsync("encargado", Clave1);
        var cookies = new CookieContainer();
        await using var fabrica = CrearCentral(b => b.ConfigureLogging(l => l.SetMinimumLevel(LogLevel.Trace)));

        _ipActual = IPAddress.Parse("100.64.0.55");
        using var cliente = CrearClienteHttps(fabrica, cookies);

        Assert.Equal(HttpStatusCode.Unauthorized, (await EntrarPorFormularioAsync(cliente, NombreFalso, ClaveMala)).StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await EntrarPorFormularioAsync(cliente, "encargado", Clave1)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await cliente.GetAsync("/")).StatusCode);

        var fichaCambio = ExtraerFicha(await (await cliente.GetAsync("/contrasena")).Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, (await cliente.PostAsync("/contrasena", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = fichaCambio,
            ["actual"] = Clave1,
            ["nueva"] = Clave2,
            ["confirmar"] = Clave2,
        }))).StatusCode);

        string sesionIdTexto;
        await using (var db = new CentralDbContext(CentralDbContext.Opciones(_carpeta)))
        {
            var rastro = await db.RastroDelPanel.AsNoTracking().SingleAsync();
            Assert.Equal(("encargado", "100.64.0.55", _reloj.AhoraUtc), (rastro.Cuenta, rastro.Direccion, rastro.FechaUtc));
            sesionIdTexto = (await db.SesionesDelPanel.AsNoTracking().SingleAsync()).Id.ToString("D");
        }

        var valorCookie = cookies.GetCookies(new Uri("https://localhost"))[PanelDelCentral.NombreCookie]!.Value;
        var logs = string.Join('\n', _registro.Textos);
        Assert.NotEmpty(logs);
        foreach (var secreto in new[] { temporal, Clave1, Clave2, ClaveMala, NombreFalso, "pbkdf2", valorCookie, sesionIdTexto })
            Assert.DoesNotContain(secreto, logs, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Inicio_muestra_solo_sucursales_permitidas_y_otra_contesta_no_encontrado()
    {
        const string Clave = "ClaveInicioPermisos#1";
        await CrearCuentaConClavePropiaAsync("encargado", Clave);

        var enlace = new EnlaceDeSucursales(_carpeta, _reloj);
        var permitidaId = Guid.NewGuid();
        var ajenaId = Guid.NewGuid();
        Assert.IsType<ResultadoDelEnlace.Enlazada>(
            await enlace.EnlazarAsync((await enlace.GenerarCodigoAsync()).Codigo, permitidaId, "Sucursal Permitida"));
        Assert.IsType<ResultadoDelEnlace.Enlazada>(
            await enlace.EnlazarAsync((await enlace.GenerarCodigoAsync()).Codigo, ajenaId, "Sucursal Ajena"));

        var cuentas = new CuentasDelPanel(_carpeta, _reloj);
        await cuentas.EstablecerPermisosAsync("encargado", permitidaId, verSucursal: true, verCostosYGanancia: false);

        await using var fabrica = CrearCentral();
        using var anonimo = CrearClienteHttps(fabrica);
        var sinSesion = await anonimo.GetAsync($"/sucursal/{permitidaId:D}");
        Assert.Equal(HttpStatusCode.Redirect, sinSesion.StatusCode);
        Assert.Equal("/entrar", RutaDe(sinSesion.Headers.Location));

        using var cliente = CrearClienteHttps(fabrica);
        Assert.Equal(HttpStatusCode.Redirect, (await EntrarPorFormularioAsync(cliente, "encargado", Clave)).StatusCode);

        var inicioResp = await cliente.GetAsync("/");
        Assert.Equal(HttpStatusCode.OK, inicioResp.StatusCode);
        var inicioHtml = System.Net.WebUtility.HtmlDecode(await inicioResp.Content.ReadAsStringAsync());
        Assert.Contains("Sucursal Permitida", inicioHtml);
        Assert.DoesNotContain("Sucursal Ajena", inicioHtml);
        Assert.Contains("Todavía no ha subido nada", inicioHtml);

        var ajenaResp = await cliente.GetAsync($"/sucursal/{ajenaId:D}");
        Assert.Equal(HttpStatusCode.NotFound, ajenaResp.StatusCode);
        AfirmarCabeceras(ajenaResp);

        var propiaResp = await cliente.GetAsync($"/sucursal/{permitidaId:D}");
        Assert.Equal(HttpStatusCode.OK, propiaResp.StatusCode);
        AfirmarCabeceras(propiaResp);
        var propiaHtml = System.Net.WebUtility.HtmlDecode(await propiaResp.Content.ReadAsStringAsync());
        Assert.Contains("Sucursal Permitida", propiaHtml);
        Assert.Contains("Todavía no ha subido nada", propiaHtml);
    }

    private static string RutaDe(Uri? location) =>
        location is null ? "" : location.IsAbsoluteUri ? location.AbsolutePath : location.OriginalString.Split('?', 2)[0];

    private sealed class IpDePrueba(Func<IPAddress> obtener) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> siguiente) => app =>
        {
            app.Use((contexto, despues) =>
            {
                contexto.Connection.RemoteIpAddress = obtener();
                return despues(contexto);
            });
            siguiente(app);
        };
    }

    /// <summary>Envía solicitudes al <see cref="TestServer"/> manejando cookies reales (__Host- + Secure) sin seguir redirecciones.</summary>
    private sealed class CookieHttpHandler(HttpMessageHandler interno, CookieContainer cookies) : DelegatingHandler(interno)
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var cabecera = cookies.GetCookieHeader(request.RequestUri!);
            if (!string.IsNullOrEmpty(cabecera))
                request.Headers.TryAddWithoutValidation("Cookie", cabecera);

            var respuesta = await base.SendAsync(request, cancellationToken);
            if (respuesta.Headers.TryGetValues("Set-Cookie", out var valores))
            {
                foreach (var valor in valores)
                    cookies.SetCookies(request.RequestUri!, valor);
            }
            return respuesta;
        }
    }
}
