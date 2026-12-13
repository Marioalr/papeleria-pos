using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Turnos;
using PapeleriaPos.Pruebas.Interfaz;
using PapeleriaPos.Servicio;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// El cambio de llave del servicio, planeado (auditoría 2, 2G, paso 8): la de ahora pasa a <c>pos.llave.anterior</c>, se hace una nueva, y
/// el servicio firma la nueva con la de antes. En disco y con la orden <c>cambiar-llave</c>.
/// </summary>
public sealed class CambioDeLaLlaveTests : IDisposable
{
    private readonly CarpetaDePrueba _carpeta = new();
    private readonly RelojDePrueba _reloj = new(new DateTime(2026, 12, 6, 18, 0, 0, DateTimeKind.Utc));
    private readonly StringWriter _salida = new(), _errores = new();

    public void Dispose() => _carpeta.Dispose();

    private string LaBase => Path.Combine(_carpeta.Ruta, "pos.db");

    private string Archivo => LlaveDelServicio.Archivo(LaBase);

    private string Cadena => $"Data Source={LaBase}";

    private int Correr(params string[] args) => CambioDeLaLlave.Correr(Cadena, args, _reloj, _salida, _errores);

    /// <summary>La transición, como la dejó el servicio al arrancar.</summary>
    private void ConLaTransicion(TransicionDeLaRed.Etapa etapa)
    {
        var transicion = new TransicionDeLaRed(TransicionDeLaRed.Archivo(LaBase));
        var ahora = _reloj.GetUtcNow().UtcDateTime;
        if (etapa != TransicionDeLaRed.Etapa.SinEmpezar)
            transicion.Empezar(ahora.AddDays(-1));
        if (etapa == TransicionDeLaRed.Etapa.Cerrada)
            transicion.Cerrar(ahora.AddHours(-1));
    }

    private string Publica()
    {
        using var llave = LlaveDelServicio.CargarOCrear(Archivo);
        return llave.Publica;
    }

    [Fact]
    public void Despues_del_cambio_el_servicio_firma_la_nueva_con_la_de_antes()
    {
        var deAntes = Publica();
        var guardadaAntes = File.ReadAllBytes(Archivo);

        LlaveDelServicio.Cambiar(Archivo);

        Assert.Equal(guardadaAntes, File.ReadAllBytes(LlaveDelServicio.ArchivoAnterior(Archivo)));
        using var nueva = LlaveDelServicio.CargarOCrear(Archivo);
        Assert.False(nueva.Nueva);
        Assert.NotEqual(deAntes, nueva.Publica);
        Assert.Equal(deAntes, nueva.Anterior);
        Assert.True(Descubrimiento.CambioDeLlaveValido(deAntes, nueva.Publica, nueva.FirmaDelCambio));
        // La firma es de esas dos llaves: con otra de antes, u otra nueva, no cuadra.
        using var otra = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var deOtra = Convert.ToBase64String(otra.ExportSubjectPublicKeyInfo());
        Assert.False(Descubrimiento.CambioDeLlaveValido(deOtra, nueva.Publica, nueva.FirmaDelCambio));
        Assert.False(Descubrimiento.CambioDeLlaveValido(deAntes, deOtra, nueva.FirmaDelCambio));
        Assert.False(Descubrimiento.CambioDeLlaveValido(deAntes, deAntes, nueva.FirmaDelCambio));
        // Y al volver a arrancar, lo mismo.
        using var otraVez = LlaveDelServicio.CargarOCrear(Archivo);
        Assert.Equal((nueva.Publica, deAntes), (otraVez.Publica, otraVez.Anterior));
    }

    [Fact]
    public void Sin_cambio_no_hay_llave_de_antes_y_una_de_antes_que_no_se_lee_no_detiene_al_servicio()
    {
        using (var sinCambio = LlaveDelServicio.CargarOCrear(Archivo))
            Assert.Null(sinCambio.Anterior ?? sinCambio.FirmaDelCambio);

        File.WriteAllBytes(LlaveDelServicio.ArchivoAnterior(Archivo), [1, 2, 3]);
        var avisos = new List<Exception>();
        using var conUnaQueNoSirve = LlaveDelServicio.CargarOCrear(Archivo, avisos.Add);
        Assert.Null(conUnaQueNoSirve.Anterior ?? conUnaQueNoSirve.FirmaDelCambio);
        Assert.False(conUnaQueNoSirve.Nueva);
        Assert.Single(avisos);
    }

    /// <summary>Si se quita la de ahora (pudo filtrarse), la que se hace al arrancar no la avala la de antes de un cambio anterior.</summary>
    [Fact]
    public void Una_llave_nueva_sin_cambio_planeado_no_la_avala_la_de_antes()
    {
        Publica();
        LlaveDelServicio.Cambiar(Archivo);
        File.Delete(Archivo);

        using (var nueva = LlaveDelServicio.CargarOCrear(Archivo))
            Assert.True(nueva.Nueva);
        using var otraVez = LlaveDelServicio.CargarOCrear(Archivo);
        Assert.Null(otraVez.Anterior ?? otraVez.FirmaDelCambio);
        Assert.False(File.Exists(LlaveDelServicio.ArchivoAnterior(Archivo)));
    }

    [Fact]
    public void Una_llave_que_no_se_lee_no_se_cambia_y_no_se_toca_nada()
    {
        File.WriteAllBytes(Archivo, [1, 2, 3]);

        Assert.ThrowsAny<CryptographicException>(() => LlaveDelServicio.Cambiar(Archivo));

        Assert.Equal([1, 2, 3], File.ReadAllBytes(Archivo));
        Assert.False(File.Exists(LlaveDelServicio.ArchivoAnterior(Archivo)));
    }

    // ── La orden cambiar-llave ──

    [Fact]
    public void Con_la_transicion_cerrada_cambia_la_llave()
    {
        var deAntes = Publica();
        ConLaTransicion(TransicionDeLaRed.Etapa.Cerrada);

        Assert.Equal(0, Correr());

        using var nueva = LlaveDelServicio.CargarOCrear(Archivo);
        Assert.Equal(deAntes, nueva.Anterior);
        Assert.StartsWith("Listo: la llave nueva del servicio se usa al arrancarlo otra vez", _salida.ToString());
        Assert.Equal("", _errores.ToString());
    }

    [Theory]
    [InlineData(TransicionDeLaRed.Etapa.SinEmpezar, "El servicio todavía no arranca con esta versión")]
    [InlineData(TransicionDeLaRed.Etapa.Abierta, "Todavía hay equipos que pueden hablar por HTTP con la llave de antes")]
    public void Sin_la_transicion_cerrada_no_cambia_nada(TransicionDeLaRed.Etapa etapa, string dice)
    {
        Publica();
        var antes = File.ReadAllBytes(Archivo);
        ConLaTransicion(etapa);

        Assert.Equal(1, Correr());

        Assert.StartsWith(dice, _errores.ToString());
        Assert.Equal(antes, File.ReadAllBytes(Archivo));
        Assert.False(File.Exists(LlaveDelServicio.ArchivoAnterior(Archivo)));
    }

    [Fact]
    public void Un_segundo_cambio_espera_lo_que_tarda_cada_equipo_en_conectarse()
    {
        Publica();
        ConLaTransicion(TransicionDeLaRed.Etapa.Cerrada);
        Assert.Equal(0, Correr());
        var despuesDelPrimero = File.ReadAllBytes(Archivo);
        File.SetLastWriteTimeUtc(LlaveDelServicio.ArchivoAnterior(Archivo), _reloj.GetUtcNow().UtcDateTime);

        _reloj.Avanzar(CambioDeLaLlave.EntreCambios - TimeSpan.FromMinutes(1));
        Assert.Equal(1, Correr());
        Assert.StartsWith("La llave ya se cambió el ", _errores.ToString());
        Assert.Equal(despuesDelPrimero, File.ReadAllBytes(Archivo));

        _reloj.Avanzar(TimeSpan.FromMinutes(2));
        Assert.Equal(0, Correr());
        Assert.NotEqual(despuesDelPrimero, File.ReadAllBytes(Archivo));
    }

    [Fact]
    public void Sin_llave_o_con_algo_de_mas_no_hace_nada()
    {
        Assert.Equal(1, Correr());
        Assert.StartsWith("Esta PC todavía no tiene la llave del servicio", _errores.ToString());
        Assert.False(File.Exists(Archivo));

        Assert.Equal(1, Correr("--ya"));
        Assert.Contains(CambioDeLaLlave.Uso, _errores.ToString());
    }
}

/// <summary>
/// Una caja que conoce la llave de antes de su caja principal aprende la nueva, firmada con la de antes, y vuelve a conectar; con Kestrel
/// y TLS de verdad. Una que conoce otra llave no la aprende.
/// </summary>
public sealed class CambioDeLaLlaveEnLaCajaTests : IAsyncLifetime
{
    private readonly CarpetaDePrueba _carpeta = new();
    private ServicioDePrueba _servicio = null!;
    private string _deAntes = null!;

    public async Task InitializeAsync()
    {
        var archivo = LlaveDelServicio.Archivo(Path.Combine(_carpeta.Ruta, "pos.db"));
        using (var antes = LlaveDelServicio.CargarOCrear(archivo))
            _deAntes = antes.Publica;
        LlaveDelServicio.Cambiar(archivo);
        _servicio = await ServicioDePrueba.CrearConKestrelEnCarpetaAsync(_carpeta.Ruta);
        // Un saludo a su puerto cifrado antes de lo que se prueba, como el que hace el servicio solo al arrancar (CalentarElSaludo): el
        // primero de un anfitrión nuevo hace su certificado (en Windows, con la llave en el almacén de llaves), y en un CI de Windows
        // lento pasó de los 17 s de la prueba de identidad (no contestó). Fija la llave nueva, como el servicio; lo que cada prueba
        // revisa no cambia.
        using var manejador = new SocketsHttpHandler
        {
            UseProxy = false,
            SslOptions = { RemoteCertificateValidationCallback = LlaveFijada.Revision(() => LaNueva) },
        };
        using var calentar = new HttpClient(manejador) { Timeout = CalentarElSaludo.PlazoPrimera };
        Assert.True((await calentar.GetAsync(new Uri(Direccion(Uri.UriSchemeHttps), "api/estado"))).IsSuccessStatusCode);
    }

    public async Task DisposeAsync()
    {
        await _servicio.DisposeAsync();
        _carpeta.Dispose();
    }

    private string LaNueva => _servicio.Fabrica.Services.GetRequiredService<Lazy<LlaveDelServicio>>().Value.Publica;

    private Uri Direccion(string esquema, string host = "127.0.0.1") => new UriBuilder(_servicio.Direcciones.First(d => d.Scheme == esquema)) { Host = host }.Uri;

    /// <summary>Una caja con la llave nueva (de la forma de 2G), dada de alta en este servicio, que conoce <paramref name="llaveDelServicio"/>.</summary>
    private async Task<(ConexionCaja Conexion, List<string?> Guardadas)> CajaAsync(string llaveDelServicio, string host = "127.0.0.1")
    {
        await using var db = _servicio.Base();
        var caja = await db.Cajas.FirstAsync(c => c.Activa);
        var llave = LlaveCaja.Nueva();
        await db.Cajas.Where(c => c.Id == caja.Id).ExecuteUpdateAsync(c => c.SetProperty(x => x.LlaveHuella, LlaveCaja.Huella(llave, TipoEquipo.Caja)));
        _servicio.Fabrica.Services.GetRequiredService<LlavesDeCajas>().Olvidar();
        var guardadas = new List<string?>();
        var conexion = new ConexionCaja
        {
            Servicio = Direccion(Uri.UriSchemeHttp, host), CajaId = caja.Id, Llave = llave, LlaveNueva = true, LlaveDelServicio = llaveDelServicio,
            PuertoCifrado = Direccion(Uri.UriSchemeHttps).Port,
            AlGuardar = c =>
            {
                guardadas.Add(c.LlaveDelServicio);
                return Task.CompletedTask;
            },
        };
        return (conexion, guardadas);
    }

    [Fact]
    public async Task Al_abrir_la_caja_aprende_la_nueva_firmada_con_la_de_antes_y_vuelve_a_conectar()
    {
        var (conexion, guardadas) = await CajaAsync(_deAntes);
        var estado = new Uri(conexion.Cifrada(conexion.Servicio), "api/estado");
        using var red = RedCaja.Crear(conexion);
        // Con la de antes, el saludo no pasa: la caja principal ya presenta la nueva.
        await Assert.ThrowsAsync<HttpRequestException>(() => red.Interactivo.GetAsync(estado));
        using var http = new HttpClient();
        var reencuentro = new ReencuentroDeLaPrincipal(conexion, new Encuentra([]), http, bitacora: new BitacoraDeRed(_carpeta.Ruta, "red-caja"));

        Assert.Equal(Comprobacion.Es, await reencuentro.ComprobarGuardadaAsync());

        Assert.Equal(LaNueva, conexion.LlaveDelServicio);
        Assert.Equal([LaNueva], guardadas);
        Assert.Contains(_carpeta.Lineas(), l => l.StartsWith("La caja principal cambió su llave", StringComparison.Ordinal));
        (await red.Interactivo.GetAsync(estado)).EnsureSuccessStatusCode();
        // La siguiente vez ya es la de siempre: no se guarda otra vez.
        Assert.Equal(Comprobacion.Es, await reencuentro.ComprobarGuardadaAsync());
        Assert.Single(guardadas);
    }

    [Fact]
    public async Task Una_caja_que_conoce_otra_llave_no_aprende_la_nueva()
    {
        using var otra = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var deOtra = Convert.ToBase64String(otra.ExportSubjectPublicKeyInfo());
        var (conexion, guardadas) = await CajaAsync(deOtra);
        using var http = new HttpClient();
        var reencuentro = new ReencuentroDeLaPrincipal(conexion, new Encuentra([]), http);

        Assert.Equal(Comprobacion.NoEs, await reencuentro.ComprobarGuardadaAsync());

        Assert.Equal(deOtra, conexion.LlaveDelServicio);
        Assert.Empty(guardadas);
        Assert.Equal(ReencuentroDeLaPrincipal.OtraCajaPrincipal, reencuentro.AltaPorque);
    }

    /// <summary>
    /// A media venta: el latido deja de pasar (la caja principal ya presenta la nueva) y la caja la busca en la red; la encuentra en su
    /// misma dirección, aprende la nueva y vuelve a conectar sin cambiar de dirección. Con la IP de esta PC en su red (la caja no busca a
    /// una principal en esta misma PC); sin red, no se puede probar aquí.
    /// </summary>
    [Fact]
    public async Task Al_buscarla_en_la_red_la_encuentra_en_su_misma_direccion_y_aprende_la_nueva()
    {
        if (IpDeEstaPc() is not { } ip)
            return;
        var (conexion, guardadas) = await CajaAsync(_deAntes, ip.ToString());
        using var http = new HttpClient();
        var reencuentro = new ReencuentroDeLaPrincipal(conexion, new Encuentra([conexion.Servicio]), http, redes: () => []);
        var direccion = conexion.Servicio;

        Assert.True(await reencuentro.BuscarAhoraAsync());

        Assert.Equal(direccion, conexion.Servicio);
        Assert.Equal(LaNueva, conexion.LlaveDelServicio);
        Assert.Equal([LaNueva], guardadas);
        Assert.Null(reencuentro.AltaPorque);
        using var red = RedCaja.Crear(conexion);
        (await red.Interactivo.GetAsync(new Uri(conexion.Cifrada(conexion.Servicio), "api/estado"))).EnsureSuccessStatusCode();
    }

    private static IPAddress? IpDeEstaPc() =>
        NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .SelectMany(n => n.GetIPProperties().UnicastAddresses)
            .Select(u => u.Address)
            .FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a));

    /// <summary>Lo que contesta en la red: siempre lo mismo.</summary>
    private sealed class Encuentra(IReadOnlyList<Uri> encontrados) : IBuscadorDeLaPrincipal
    {
        public Task<IReadOnlyList<Uri>> BuscarAsync(TimeSpan espera, CancellationToken ct = default) => Task.FromResult(encontrados);
    }
}
