using System.Net;
using System.Net.Http.Json;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PapeleriaPos.Instalacion;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Turnos;
using PapeleriaPos.Pruebas.Servicio;
using PapeleriaPos.Servicio;

namespace PapeleriaPos.Pruebas.Interfaz;

/// <summary>
/// La huella larga de la llave del servicio (auditoría 2, A6-12; docs/propuestas/sesion-y-tls.md, decisión 1, «El alta»): la que compara
/// el dueño. Los mismos casos que en la app.
/// </summary>
public sealed class HuellaLargaTests
{
    [Theory]
    [InlineData("AQID", "9TVG-TAZK-H3SR-NSHS-7F3R")]
    [InlineData("bGxhdmUtcHVibGljYS1kZS1wcnVlYmE=", "7TCC-NJFA-NCKS-272X-Q4T2")]
    public void Es_la_misma_en_todos_lados(string llave, string esperada) => Assert.Equal(esperada, HuellaLarga.De(llave));

    [Fact]
    public void Son_veinte_letras_sin_las_que_se_confunden_y_sin_llave_no_hay()
    {
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var huella = HuellaLarga.De(Convert.ToBase64String(ecdsa.ExportSubjectPublicKeyInfo()))!;
        Assert.Matches("^[0-9A-HJKMNP-TV-Z]{4}(-[0-9A-HJKMNP-TV-Z]{4}){4}$", huella);
        Assert.Null(HuellaLarga.De(null));
        Assert.Null(HuellaLarga.De(""));
        Assert.Null(HuellaLarga.De("esto no es base64"));
    }

    /// <summary>El instalador escribe aparte lo de la identidad versión 2 (no usa otros proyectos): da lo mismo que la caja.</summary>
    [Fact]
    public void El_instalador_calcula_la_identidad_dos_como_la_caja()
    {
        const string llave = "llave-de-prueba-1";
        var caja = Guid.NewGuid();
        var reto = Descubrimiento.NuevoReto();
        const string direccion = "192.0.2.10:5082";
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var delCertificado = Convert.ToBase64String(ecdsa.ExportSubjectPublicKeyInfo());

        var sinTipo = IdentidadDeLaPrincipal.HuellaSinTipo(Encoding.UTF8.GetBytes(llave));
        Assert.Equal(LlaveCaja.HuellaSinTipo(llave), sinTipo);
        var prueba = IdentidadDeLaPrincipal.PruebaDos(sinTipo, caja, reto, direccion, delCertificado, 5082);
        Assert.Equal(Descubrimiento.PruebaDos(sinTipo, caja, reto, direccion, delCertificado, 5082), prueba);
        Assert.Equal(Descubrimiento.MensajeFirmadoDos(caja, reto, direccion, delCertificado, 5082, prueba),
            IdentidadDeLaPrincipal.MensajeFirmadoDos(caja, reto, direccion, delCertificado, 5082, prueba));
    }
}

/// <summary>
/// La caja por TLS con su caja principal (auditoría 2, 2G, paso 5), con Kestrel de verdad: la llave del servicio fijada, las conexiones
/// nuevas al cambiarla, y el alta cifrada que aprende la llave del certificado y la compara con la de la respuesta.
/// </summary>
public sealed class RedCifradaDeLaCajaTests : IAsyncLifetime
{
    private ServicioDePrueba _servicio = null!;

    public async Task InitializeAsync() => _servicio = await ServicioDePrueba.CrearConKestrelAsync();

    public Task DisposeAsync() => _servicio.DisposeAsync();

    private string LlaveDelServicio => _servicio.Fabrica.Services.GetRequiredService<Lazy<LlaveDelServicio>>().Value.Publica;

    private Uri Direccion(string esquema) => new UriBuilder(_servicio.Direcciones.First(d => d.Scheme == esquema)) { Host = "127.0.0.1" }.Uri;

    private static string OtraLlave()
    {
        using var otra = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        return Convert.ToBase64String(otra.ExportSubjectPublicKeyInfo());
    }

    [Fact]
    public async Task Con_la_llave_del_servicio_habla_y_con_otra_o_sin_ella_no()
    {
        var estado = new Uri(Direccion(Uri.UriSchemeHttps), "api/estado");
        using (var buena = new HttpClient(RedCaja.Manejador(TimeSpan.FromSeconds(2), LlaveDelServicio)))
            Assert.NotNull(await buena.GetFromJsonAsync<EstadoServicioDto>(estado));
        using (var mala = new HttpClient(RedCaja.Manejador(TimeSpan.FromSeconds(2), OtraLlave())))
            await Assert.ThrowsAsync<HttpRequestException>(() => mala.GetAsync(estado));
        using (var sinLlave = new HttpClient(RedCaja.Manejador(TimeSpan.FromSeconds(2))))
            await Assert.ThrowsAsync<HttpRequestException>(() => sinLlave.GetAsync(estado));
    }

    /// <summary>
    /// Su estado, por el HTTP de siempre, dice el puerto en que escucha cifrado de verdad (el de Kestrel, no uno configurado): con él la
    /// franja de una caja que no entra por ese puerto sabe que lo que falta es dejarla entrar. Sin el puerto cifrado, no dice ninguno.
    /// </summary>
    [Fact]
    public async Task El_estado_dice_el_puerto_en_que_escucha_cifrado_y_sin_cifrado_ninguno()
    {
        using var http = new HttpClient();
        var estado = await http.GetFromJsonAsync<EstadoServicioDto>(new Uri(Direccion(Uri.UriSchemeHttp), "api/estado"));
        Assert.Equal(Direccion(Uri.UriSchemeHttps).Port, estado!.PuertoCifrado);
        Assert.NotEqual(PuertoCifrado.PuertoPorOmision, estado.PuertoCifrado);

        await using var sinCifrado = await ServicioDePrueba.CrearConKestrelAsync(("Red:Cifrado", "false"));
        var soloHttp = sinCifrado.Direcciones.Single();
        Assert.Equal(Uri.UriSchemeHttp, soloHttp.Scheme);
        var sinPuerto = await http.GetFromJsonAsync<EstadoServicioDto>(new Uri(new UriBuilder(soloHttp) { Host = "127.0.0.1" }.Uri, "api/estado"));
        Assert.Null(sinPuerto!.PuertoCifrado);
    }

    /// <summary>Al cambiar la llave del servicio guardada, las conexiones de antes no se reúsan: la que ya no es, ya no habla.</summary>
    [Fact]
    public async Task Al_cambiar_la_llave_guardada_se_tiran_las_conexiones_de_antes()
    {
        var conexion = new ConexionCaja { Servicio = Direccion(Uri.UriSchemeHttps), LlaveDelServicio = LlaveDelServicio };
        var estado = new Uri(Direccion(Uri.UriSchemeHttps), "api/estado");
        using var red = RedCaja.Crear(conexion);

        (await red.Interactivo.GetAsync(estado)).EnsureSuccessStatusCode();
        conexion.LlaveDelServicio = OtraLlave();
        await Assert.ThrowsAsync<HttpRequestException>(() => red.Interactivo.GetAsync(estado));
        conexion.LlaveDelServicio = LlaveDelServicio;
        (await red.Interactivo.GetAsync(estado)).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task El_alta_cifrada_aprende_la_llave_del_certificado_y_da_de_alta_con_ella()
    {
        using var alta = await AltaCifrada.AbrirAsync(Direccion(Uri.UriSchemeHttp), Direccion(Uri.UriSchemeHttps).Port);
        Assert.Equal(LlaveDelServicio, alta.LlaveDelServicio);
        Assert.Equal(HuellaLarga.De(LlaveDelServicio), alta.Huella);
        Assert.False((await alta.EstadoAsync())!.TiendaNueva);

        var sucursales = await alta.OpcionesAsync(new SolicitudCredenciales("dueno", "3333"));
        var dada = await alta.AltaAsync(new SolicitudAltaCaja("dueno", "3333", sucursales[0].Id, null, "Caja cifrada", "ZQ", "PC de prueba"));

        Assert.Equal(LlaveDelServicio, dada.LlaveDelServicio);
        await using (var db = _servicio.Base())
            Assert.Equal(LlaveCaja.Huella(dada.Llave, TipoEquipo.Caja), (await db.Cajas.SingleAsync(c => c.Id == dada.Caja.Id)).LlaveHuella);
        // Configuración › Cajas enseña la misma huella que vio el equipo nuevo.
        using var cifrado = new HttpClient(RedCaja.Manejador(TimeSpan.FromSeconds(2), LlaveDelServicio));
        cifrado.DefaultRequestHeaders.Add(ClienteCaja.EncabezadoLlave, dada.Llave);
        var huella = await cifrado.GetFromJsonAsync<HuellaDelServicioDto>(new Uri(Direccion(Uri.UriSchemeHttps), RutasDeLaRedCifrada.HuellaDelServicio));
        Assert.Equal(alta.Huella, huella!.Huella);
    }

    [Fact]
    public async Task Sin_la_red_cifrada_el_alta_no_baja_a_http()
    {
        var error = await Assert.ThrowsAsync<ErrorCaja>(() => AltaCifrada.AbrirAsync(Direccion(Uri.UriSchemeHttp), Direccion(Uri.UriSchemeHttp).Port));
        Assert.Equal("sin-red-cifrada", error.Codigo);
        Assert.Equal(AltaCifrada.SinCifrar, error.Message);
    }

    /// <summary>La caja con la llave nueva prueba a su caja principal con la identidad versión 2, por TLS (y no baja a la de antes).</summary>
    [Fact]
    public async Task La_caja_con_la_llave_nueva_comprueba_a_su_principal_por_tls()
    {
        await using var db = _servicio.Base();
        var caja = await db.Cajas.FirstAsync(c => c.Activa);
        var llave = LlaveCaja.Nueva();
        await db.Cajas.Where(c => c.Id == caja.Id).ExecuteUpdateAsync(c => c.SetProperty(x => x.LlaveHuella, LlaveCaja.Huella(llave, TipoEquipo.Caja)));
        _servicio.Fabrica.Services.GetRequiredService<LlavesDeCajas>().Olvidar();
        var conexion = new ConexionCaja
        {
            Servicio = Direccion(Uri.UriSchemeHttp), CajaId = caja.Id, Llave = llave, LlaveNueva = true, LlaveDelServicio = LlaveDelServicio,
            PuertoCifrado = Direccion(Uri.UriSchemeHttps).Port,
        };
        using var http = new HttpClient();
        var reencuentro = new ReencuentroDeLaPrincipal(conexion, new BuscadorSinNadie(), http);

        Assert.Equal(Comprobacion.Es, await reencuentro.ComprobarGuardadaAsync());
        conexion.LlaveDelServicio = OtraLlave();
        Assert.Equal(Comprobacion.NoEs, await reencuentro.ComprobarGuardadaAsync());
    }

    /// <summary>
    /// Con Kestrel de verdad cada petición trae su dirección: el filtro de la sesión se aplica siempre, por TLS y desde esta PC, aunque el
    /// anfitrión de las pruebas tenga su marca (que solo cuenta sin dirección).
    /// </summary>
    [Fact]
    public async Task Con_kestrel_de_verdad_la_ruta_de_quien_hace_la_accion_pide_la_sesion()
    {
        await using var db = _servicio.Base();
        var caja = await db.Cajas.FirstAsync(c => c.Activa);
        var llave = LlaveCaja.Nueva();
        await db.Cajas.Where(c => c.Id == caja.Id).ExecuteUpdateAsync(c => c.SetProperty(x => x.LlaveHuella, LlaveCaja.Huella(llave, TipoEquipo.Caja)));
        _servicio.Fabrica.Services.GetRequiredService<LlavesDeCajas>().Olvidar();
        var cajero = await db.Usuarios.Where(u => u.NombreUsuario == "cajero").Select(u => u.Id).SingleAsync();
        var ruta = $"api/usuarios/{cajero}/permisos?sucursalId={caja.SucursalId}";

        using var cifrado = new HttpClient(RedCaja.Manejador(TimeSpan.FromSeconds(2), LlaveDelServicio)) { BaseAddress = Direccion(Uri.UriSchemeHttps) };
        cifrado.DefaultRequestHeaders.Add(ClienteCaja.EncabezadoLlave, llave);
        using var estaPc = new HttpClient { BaseAddress = Direccion(Uri.UriSchemeHttp) };
        estaPc.DefaultRequestHeaders.Add(ClienteCaja.EncabezadoLlave, llave);

        foreach (var http in new[] { cifrado, estaPc })
        {
            var respuesta = await http.GetAsync(ruta);
            Assert.Equal(HttpStatusCode.Unauthorized, respuesta.StatusCode);
            Assert.Equal(SesionEnLasRutas.CodigoSesionRequerida, (await respuesta.Content.ReadFromJsonAsync<ErrorDto>())?.Codigo);
        }
    }

    /// <summary>Nadie más en la red.</summary>
    private sealed class BuscadorSinNadie : IBuscadorDeLaPrincipal
    {
        public Task<IReadOnlyList<Uri>> BuscarAsync(TimeSpan espera, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<Uri>>([]);
    }
}

/// <summary>
/// Conectar y saludar van aparte (decisión 1, «La primera conexión»): el plazo de conectar es solo para TCP, y el saludo TLS tiene el suyo.
/// Con un servidor que acepta en seguida y tarda en saludar.
/// </summary>
public sealed class ConectarYSaludarTests
{
    [Fact]
    public async Task Un_saludo_lento_no_es_sin_conexion_pero_tiene_su_tope()
    {
        using var llave = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var solicitud = new CertificateRequest("CN=prueba", llave, HashAlgorithmName.SHA256);
        using var efimero = solicitud.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        using var certificado = X509CertificateLoader.LoadPkcs12(efimero.Export(X509ContentType.Pkcs12), null);
        var publica = Convert.ToBase64String(llave.ExportSubjectPublicKeyInfo());
        var tarda = TimeSpan.FromSeconds(1.5);

        using var escucha = new TcpListener(IPAddress.Loopback, 0);
        escucha.Start();
        var puerto = ((IPEndPoint)escucha.LocalEndpoint).Port;
        using var fin = new CancellationTokenSource();
        var servidor = Task.Run(async () =>
        {
            while (!fin.IsCancellationRequested)
            {
                TcpClient cliente;
                try
                {
                    cliente = await escucha.AcceptTcpClientAsync(fin.Token);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                _ = Task.Run(async () =>
                {
                    using (cliente)
                    {
                        try
                        {
                            await Task.Delay(tarda, fin.Token);
                            await using var tls = new SslStream(cliente.GetStream());
                            await tls.AuthenticateAsServerAsync(certificado);
                            var leido = new byte[4096];
                            _ = await tls.ReadAsync(leido, fin.Token);
                            await tls.WriteAsync("HTTP/1.1 200 OK\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"u8.ToArray(), fin.Token);
                        }
                        catch (Exception ex) when (ex is IOException or OperationCanceledException or System.Security.Authentication.AuthenticationException)
                        {
                            // El cliente se fue antes.
                        }
                    }
                });
            }
        });
        var direccion = new Uri($"https://127.0.0.1:{puerto}/");
        try
        {
            // Conectar tiene medio segundo, pero el saludo llega al segundo y medio: no es «sin conexión».
            using (var conSaludoAmplio = new HttpClient(RedCaja.Manejador(TimeSpan.FromMilliseconds(500), publica, saludo: TimeSpan.FromSeconds(10))))
                (await conSaludoAmplio.GetAsync(direccion)).EnsureSuccessStatusCode();
            // Con un saludo de medio segundo, sí se acaba.
            using var conSaludoCorto = new HttpClient(RedCaja.Manejador(TimeSpan.FromMilliseconds(500), publica, saludo: TimeSpan.FromMilliseconds(500)));
            var error = await Record.ExceptionAsync(() => conSaludoCorto.GetAsync(direccion));
            Assert.True(error is HttpRequestException or OperationCanceledException, $"Se esperaba que no conectara; fue {error?.GetType().Name ?? "nada"}.");
        }
        finally
        {
            await fin.CancelAsync();
            escucha.Stop();
            await servidor;
        }
    }
}

/// <summary>
/// El estreno de la llave de una caja (decisión 2, a), desde la misma PC como la ventana de la caja principal: en dos pasos, la de antes
/// muere; y si algo se cortó, al volver se ve cuál de las dos sirve. Las peticiones llevan la dirección de esta PC (no la de dentro del
/// proceso, que pasa sin llave), para que una llave que el servicio no conoce no entre.
/// </summary>
public sealed class EstrenoDeLaLlaveTests(ServicioDePrueba servicio) : IClassFixture<ServicioDePrueba>, IDisposable
{
    private readonly WebApplicationFactory<Program> _red = servicio.ConDirecciones();

    public void Dispose() => _red.Dispose();

    /// <summary>
    /// La espera de los pasos en las pruebas que no tratan del plazo. Con la de la caja (<see cref="EstrenoDeLaLlave.Espera"/>, 18 s), un
    /// runner lento las tiraba con «no contestó a tiempo» sin que nada fallara: en un CI de Windows que iba 1.75 veces más lento, dos casos
    /// de la sonda, en 39 y 46 s. Las que tratan del plazo, al final, usan una corta o la de la caja.
    /// </summary>
    private static readonly TimeSpan SinApuro = TimeSpan.FromMinutes(2);

    private async Task<(ConexionCaja Conexion, Transporte Http, List<string?> Guardadas)> CajaConLlaveDeAntesAsync(string vieja)
    {
        await using var db = servicio.Base();
        var caja = await db.Cajas.OrderBy(c => c.Serie).FirstAsync(c => c.Activa);
        await LlaveDeAntes.PonerAsync(_red, caja.Id, vieja);
        var guardadas = new List<string?>();
        var conexion = new ConexionCaja
        {
            Servicio = new Uri("http://localhost/"), CajaId = caja.Id, Llave = vieja, PideAlta = true,
            AlGuardar = c =>
            {
                guardadas.Add(c.LlavePorEstrenar ?? c.Llave);
                return Task.CompletedTask;
            },
        };
        return (conexion, new Transporte(_red.DesdeEstaPc(), conexion, sesion: null), guardadas);
    }

    private async Task<string?> HuellaAsync(Guid caja)
    {
        await using var db = servicio.Base();
        return (await db.Cajas.SingleAsync(c => c.Id == caja)).LlaveHuella;
    }

    [Fact]
    public async Task En_dos_pasos_la_de_antes_muere_y_la_nueva_queda_guardada()
    {
        var vieja = LlaveCaja.Nueva();
        var (conexion, http, guardadas) = await CajaConLlaveDeAntesAsync(vieja);
        Assert.True(EstrenoDeLaLlave.Falta(conexion));

        var tipo = await EstrenoDeLaLlave.EstrenarAsync(http, conexion, SinApuro);

        Assert.NotNull(tipo);
        Assert.NotEqual(vieja, conexion.Llave);
        Assert.True(conexion.LlaveNueva);
        Assert.Null(conexion.LlavePorEstrenar);
        Assert.Equal(tipo == TipoEquipo.Celular, conexion.ComoCelular);
        Assert.Equal(LlaveCaja.Huella(conexion.Llave!, tipo!.Value), await HuellaAsync(conexion.CajaId!.Value));
        // Se guardó la nueva junto a la vieja antes de pedirla, y luego ya como la de la caja.
        Assert.Equal([conexion.Llave, conexion.Llave], guardadas);
        Assert.False(EstrenoDeLaLlave.Falta(conexion));
        // La de antes ya no entra.
        using var conLaVieja = _red.DesdeEstaPc(vieja);
        Assert.Equal(HttpStatusCode.Unauthorized, (await conLaVieja.GetAsync($"api/cajas/{conexion.CajaId}/turno")).StatusCode);
    }

    [Fact]
    public async Task Si_se_corto_despues_del_segundo_paso_al_volver_se_queda_con_la_nueva()
    {
        var vieja = LlaveCaja.Nueva();
        var (conexion, http, _) = await CajaConLlaveDeAntesAsync(vieja);
        // El servicio ya la estrenó, pero aquí no se alcanzó a guardar como la de la caja.
        var nueva = LlaveCaja.Nueva();
        await using (var db = servicio.Base())
            await db.Cajas.Where(c => c.Id == conexion.CajaId).ExecuteUpdateAsync(c => c.SetProperty(x => x.LlaveHuella, LlaveCaja.Huella(nueva, TipoEquipo.Caja)));
        _red.Services.GetRequiredService<LlavesDeCajas>().Olvidar();
        conexion.LlavePorEstrenar = nueva;

        Assert.Equal(TipoEquipo.Caja, await EstrenoDeLaLlave.EstrenarAsync(http, conexion, SinApuro));

        Assert.Equal(nueva, conexion.Llave);
        Assert.True(conexion.LlaveNueva);
        Assert.Null(conexion.LlavePorEstrenar);
    }

    /// <summary>
    /// Revisión de la app #47 (C1), también aquí: la confirmación llegó y la pendiente ya es la única que sirve, pero la respuesta se perdió;
    /// en el siguiente latido el servicio está arrancando u ocupado. Antes cualquier error de la sonda tiraba la pendiente, y el primer paso
    /// con la de antes (que ya murió) dejaba la caja fuera para siempre. Solo «no la conozco» (401 <c>caja-sin-alta</c>) la tira.
    /// </summary>
    [Theory]
    [InlineData(500, null)]
    [InlineData(503, null)]
    [InlineData(403, "no-permitido")]
    [InlineData(409, "otra-cosa")]
    [InlineData(401, "otra-cosa")]
    public async Task Si_la_sonda_no_dice_que_no_la_conoce_se_queda_con_la_pendiente_y_no_pide_otra(int estado, string? codigo)
    {
        var vieja = LlaveCaja.Nueva();
        var (conexion, _, _) = await CajaConLlaveDeAntesAsync(vieja);
        // El servicio ya la estrenó (la de antes ya no sirve), y aquí no se alcanzó a guardar.
        var nueva = LlaveCaja.Nueva();
        await using (var db = servicio.Base())
            await db.Cajas.Where(c => c.Id == conexion.CajaId).ExecuteUpdateAsync(c => c.SetProperty(x => x.LlaveHuella, LlaveCaja.Huella(nueva, TipoEquipo.Caja)));
        _red.Services.GetRequiredService<LlavesDeCajas>().Olvidar();
        conexion.LlavePorEstrenar = nueva;
        var sonda = new SondaQueFallaUnaVez(estado, codigo);
        var cliente = _red.CreateDefaultClient(new Uri("http://localhost:5080/"), sonda);
        cliente.DefaultRequestHeaders.Add(PorDondeLlega.Encabezado, "127.0.0.1");
        var http = new Transporte(cliente, conexion, sesion: null);

        // Este latido: la sonda contesta mal. No se pide otra llave y la pendiente sigue guardada.
        await Assert.ThrowsAsync<ErrorCaja>(() => EstrenoDeLaLlave.EstrenarAsync(http, conexion, SinApuro));
        Assert.Equal(nueva, conexion.LlavePorEstrenar);
        Assert.Equal(vieja, conexion.Llave);
        Assert.False(conexion.LlaveNueva);
        Assert.DoesNotContain(sonda.Pedidas, p => p.Contains("llave-nueva"));
        Assert.Equal(LlaveCaja.Huella(nueva, TipoEquipo.Caja), await HuellaAsync(conexion.CajaId!.Value));

        // El siguiente: contesta, y termina con esa misma.
        Assert.Equal(TipoEquipo.Caja, await EstrenoDeLaLlave.EstrenarAsync(http, conexion, SinApuro));
        Assert.Equal(nueva, conexion.Llave);
        Assert.True(conexion.LlaveNueva);
        Assert.Null(conexion.LlavePorEstrenar);
        Assert.DoesNotContain(sonda.Pedidas, p => p.Contains("llave-nueva"));
        Assert.Equal(2, sonda.Pedidas.Count(p => p.EndsWith(RutasDeLaRedCifrada.Equipos)));
    }

    /// <summary>La primera vez que se pregunta por los equipos contesta <c>estado</c> (con su código, si trae), sin pasar al servicio.</summary>
    private sealed class SondaQueFallaUnaVez(int estado, string? codigo) : DelegatingHandler
    {
        public List<string> Pedidas { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage pedido, CancellationToken cancelar)
        {
            var ruta = pedido.RequestUri!.AbsolutePath.Trim('/');
            Pedidas.Add(ruta);
            if (ruta.EndsWith(RutasDeLaRedCifrada.Equipos) && Pedidas.Count(p => p.EndsWith(RutasDeLaRedCifrada.Equipos)) == 1)
                return Task.FromResult(new HttpResponseMessage((HttpStatusCode)estado)
                {
                    Content = codigo is null ? new StringContent("") : JsonContent.Create(new ErrorDto("No ahora.", codigo)),
                });
            return base.SendAsync(pedido, cancelar);
        }
    }

    [Fact]
    public async Task Si_se_corto_antes_del_segundo_paso_empieza_otra_vez_con_otra()
    {
        var vieja = LlaveCaja.Nueva();
        var (conexion, http, _) = await CajaConLlaveDeAntesAsync(vieja);
        var aMedias = LlaveCaja.Nueva();
        conexion.LlavePorEstrenar = aMedias;

        await EstrenoDeLaLlave.EstrenarAsync(http, conexion, SinApuro);

        Assert.NotEqual(vieja, conexion.Llave);
        Assert.NotEqual(aMedias, conexion.Llave);
        Assert.True(conexion.LlaveNueva);
        Assert.Equal(LlaveCaja.HuellaSinTipo(conexion.Llave!), LlaveCaja.SinTipo((await HuellaAsync(conexion.CajaId!.Value))!));
    }

    /// <summary>
    /// El plazo de cada uno de los tres pasos: si uno no contesta, el estreno termina en «no contestó a tiempo» y la pendiente se queda para
    /// el siguiente latido. Con una espera corta, para no esperar los 18 s de la caja; que termine antes de esos 18 s dice que la espera que
    /// se dio llegó a ese paso.
    /// </summary>
    [Theory]
    [InlineData("equipos")]
    [InlineData("llave-nueva")]
    [InlineData("confirmar")]
    public async Task Si_un_paso_no_contesta_en_su_espera_dice_que_no_contesto_y_la_pendiente_se_queda(string paso)
    {
        var vieja = LlaveCaja.Nueva();
        var (conexion, _, guardadas) = await CajaConLlaveDeAntesAsync(vieja);
        // La pregunta por los equipos solo va cuando quedó una pendiente de antes.
        var deAntes = paso == "equipos" ? LlaveCaja.Nueva() : null;
        conexion.LlavePorEstrenar = deAntes;
        using var cliente = new HttpClient(new SondaQueNoContesta(conexion.CajaId!.Value, paso));

        var reloj = System.Diagnostics.Stopwatch.StartNew();
        var error = await Assert.ThrowsAsync<ErrorCaja>(
            () => EstrenoDeLaLlave.EstrenarAsync(new Transporte(cliente, conexion, sesion: null), conexion, TimeSpan.FromSeconds(1)));
        reloj.Stop();

        Assert.Contains("no contestó a tiempo", error.Message);
        Assert.True(error.PorPlazo);
        Assert.True(reloj.Elapsed < EstrenoDeLaLlave.Espera, $"Tardó {reloj.Elapsed}: ese paso no usó la espera que se le dio.");
        Assert.Equal(vieja, conexion.Llave);
        Assert.False(conexion.LlaveNueva);
        var pendiente = Assert.IsType<string>(conexion.LlavePorEstrenar);
        Assert.NotEqual(vieja, pendiente);
        if (deAntes is not null)
            Assert.Equal(deAntes, pendiente);
        else
            Assert.Equal(pendiente, guardadas.Last());
    }

    /// <summary>
    /// Lo mismo con la espera de la caja, la que no se da: al pasar el plazo, el estreno hace lo mismo. Para no esperar 18 s, lo corta antes
    /// el tope del cliente, que <see cref="Transporte"/> trata igual.
    /// </summary>
    [Fact]
    public async Task Con_la_espera_de_la_caja_si_un_paso_no_contesta_dice_que_no_contesto_y_la_pendiente_se_queda()
    {
        var vieja = LlaveCaja.Nueva();
        var (conexion, _, _) = await CajaConLlaveDeAntesAsync(vieja);
        var pendiente = LlaveCaja.Nueva();
        conexion.LlavePorEstrenar = pendiente;
        using var cliente = new HttpClient(new SondaQueNoContesta(conexion.CajaId!.Value, "equipos")) { Timeout = TimeSpan.FromSeconds(1) };

        var error = await Assert.ThrowsAsync<ErrorCaja>(() => EstrenoDeLaLlave.EstrenarAsync(new Transporte(cliente, conexion, sesion: null), conexion));

        Assert.Contains("no contestó a tiempo", error.Message);
        Assert.Equal(pendiente, conexion.LlavePorEstrenar);
        Assert.Equal(vieja, conexion.Llave);
        Assert.False(conexion.LlaveNueva);
    }

    /// <summary>
    /// Sin servicio: el paso <c>paso</c> no contesta hasta que lo cancelan. Si ese paso es la confirmación, el de antes (la llave nueva)
    /// contesta 202 como el servicio. Cualquier otra pregunta es un error de la prueba.
    /// </summary>
    private sealed class SondaQueNoContesta(Guid caja, string paso) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage pedido, CancellationToken cancelar)
        {
            var ruta = pedido.RequestUri!.AbsolutePath.Trim('/');
            var este = paso switch
            {
                "equipos" => RutasDeLaRedCifrada.Equipos,
                "llave-nueva" => RutasDeLaRedCifrada.LlaveNueva(caja),
                _ => RutasDeLaRedCifrada.ConfirmarLlaveNueva(caja),
            };
            if (ruta == este)
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, cancelar);
                throw new InvalidOperationException("Task.Delay sin fin terminó sin cancelarse.");
            }
            if (paso == "confirmar" && ruta == RutasDeLaRedCifrada.LlaveNueva(caja))
                return new HttpResponseMessage(HttpStatusCode.Accepted);
            throw new InvalidOperationException($"La prueba no esperaba la pregunta {ruta}.");
        }
    }
}
