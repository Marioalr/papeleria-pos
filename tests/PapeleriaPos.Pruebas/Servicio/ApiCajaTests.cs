using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using PapeleriaPos.Datos.Importacion;
using PapeleriaPos.Datos;
using PapeleriaPos.Herramientas;
using PapeleriaPos.Herramientas.Ficticios;
using PapeleriaPos.Nucleo.Configuracion;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Ventas;
using PapeleriaPos.Pruebas.Eleventa;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// El servicio de verdad con la configuración de una prueba. Es una clase propia y no
/// <c>new WebApplicationFactory&lt;Program&gt;().WithWebHostBuilder(…)</c> para que lo que una prueba arma encima con
/// <see cref="WebApplicationFactory{TEntryPoint}.WithWebHostBuilder"/> (el piloto, otro Telegram…) se detenga con este:
/// WebApplicationFactory lleva la cuenta de lo que se deriva de una fábrica así, pero no de lo que se deriva de un derivado.
/// Ese servicio seguía corriendo hasta el final de la corrida, y su vigilancia de la impresora volvía a abrir la base ya
/// borrada (se quedaba vacía en la carpeta temporal).
/// </summary>
/// <param name="sinLaMarca">
/// Sin <see cref="PapeleriaPos.Servicio.SinDireccionEsDeLasPruebas"/>: como el servicio de verdad, una llamada sin dirección (las de dentro del proceso) no se salta
/// nada. Solo para las pruebas de eso.
/// </param>
internal sealed class FabricaDePrueba(Action<IWebHostBuilder> configurar, bool sinLaMarca = false) : WebApplicationFactory<Program>
{
    /// <summary>
    /// Las pruebas no leen la configuración de la PC donde corren (servicio.json, en ProgramData): en una caja de verdad traería el
    /// puente con eleventa. La prueba que la necesita pone la suya con «ConfiguracionDeLaPc».
    /// </summary>
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConfiguracionDeLaPc", "");
        // Ni su registro en archivos (registros\servicio-….log): iría junto a la base, en la carpeta temporal que comparten todas.
        // La prueba que lo revisa lo prende con su propia carpeta (RegistroDelServicioTests).
        builder.UseSetting("Registro:Activo", "false");
        // Ni la transición a la red cifrada al arrancar (auditoría 2, 2G): una base de prueba sin llaves de antes la cerraría, y luego no
        // servirían las que preparan las pruebas. Las de la transición la llaman directo.
        builder.UseSetting("Red:Transicion:Activa", "false");
        // Ni el calentamiento del saludo TLS (2G): el servidor en memoria trae la dirección TLS configurada aunque nadie escuche ahí, y
        // cada servicio de prueba se conectaba a un puerto cerrado. En Linux eso falla al instante; en Windows tarda segundos y el
        // servicio espera a que termine al detenerse (en el CI, casi el doble de tiempo). Con Kestrel de verdad sí escucha, y se prende.
        builder.UseSetting("Red:CalentarElSaludo", "false");
        // Las llamadas de las pruebas, dentro del proceso, no traen dirección: con la marca, como desde esta PC (auditoría 2, 2G).
        if (!sinLaMarca)
            builder.ConfigureTestServices(s => s.AddSingleton<PapeleriaPos.Servicio.SinDireccionEsDeLasPruebas>());
        configurar(builder);
    }

    /// <summary>
    /// Los anfitriones que arrancó, también los de <see cref="WebApplicationFactory{TEntryPoint}.WithWebHostBuilder"/> (los derivados
    /// arman el suyo con este mismo <see cref="CreateHost"/>): al detenerlos, <see cref="ServicioDePrueba"/> espera la vuelta de su bandeja.
    /// </summary>
    public ConcurrentQueue<IHost> Anfitriones { get; } = new();

    protected override IHost CreateHost(IHostBuilder builder)
    {
        var anfitrion = base.CreateHost(builder);
        Anfitriones.Enqueue(anfitrion);
        return anfitrion;
    }
}

/// <summary>El servicio de verdad, sobre una base temporal con 30 días de datos ficticios, la Caja 1 y los usuarios de prueba.</summary>
public sealed class ServicioDePrueba : IAsyncLifetime, IAsyncDisposable
{
    private readonly string _ruta;
    private readonly (string Clave, string Valor)[] _ajustes;
    private readonly Action<IServiceCollection>? _servicios;
    public WebApplicationFactory<Program> Fabrica { get; private set; } = null!;

    public ServicioDePrueba() : this([])
    {
    }

    private ServicioDePrueba((string Clave, string Valor)[] ajustes, Action<IServiceCollection>? servicios = null, string? ruta = null) =>
        (_ajustes, _servicios, _ruta) = (ajustes, servicios, ruta ?? Path.Combine(Path.GetTempPath(), $"pos-prueba-{Guid.NewGuid():N}.db"));

    /// <summary>La base como la deja el servicio la primera vez en una PC nueva: sin sucursal, sin usuarios y sin cajas (2026-10-31).</summary>
    private bool _sinTienda;

    private bool _sinLaMarca;

    /// <summary>Uno propio sin <see cref="PapeleriaPos.Servicio.SinDireccionEsDeLasPruebas"/>: como el servicio de verdad, sin dirección no se salta nada.</summary>
    public static async Task<ServicioDePrueba> CrearSinLaMarcaAsync()
    {
        var servicio = new ServicioDePrueba([]) { _sinLaMarca = true };
        await servicio.InitializeAsync();
        return servicio;
    }

    /// <summary>Uno propio con una base nueva, sin tienda: la instalación desde cero (la tienda se crea con «Tienda nueva»).</summary>
    public static async Task<ServicioDePrueba> CrearSinTiendaAsync(params (string Clave, string Valor)[] ajustes)
    {
        var servicio = new ServicioDePrueba(ajustes) { _sinTienda = true };
        await servicio.InitializeAsync();
        return servicio;
    }

    /// <summary>
    /// Uno propio con su base en una carpeta suya (<c>pos.db</c>), como en la tienda: para lo que deja cosas junto a la base
    /// (restaurar un respaldo aparta la de antes en una carpeta a su lado). La carpeta la borra quien la da.
    /// </summary>
    public static async Task<ServicioDePrueba> CrearEnCarpetaAsync(string carpeta, Action<IServiceCollection>? servicios, params (string Clave, string Valor)[] ajustes)
    {
        Directory.CreateDirectory(carpeta);
        var servicio = new ServicioDePrueba(ajustes, servicios, Path.Combine(carpeta, "pos.db"));
        await servicio.InitializeAsync();
        return servicio;
    }

    /// <summary>
    /// Uno propio con Kestrel de verdad (no el servidor de pruebas en memoria): escucha en esta PC, en puertos libres, el HTTP y el TLS
    /// (auditoría 2, A6-12). Lo que trae <see cref="Direcciones"/> es a donde se conecta la prueba.
    /// </summary>
    public static async Task<ServicioDePrueba> CrearConKestrelAsync(params (string Clave, string Valor)[] ajustes)
    {
        var servicio = new ServicioDePrueba([("Urls", "http://127.0.0.1:0"), ("Red:PuertoCifrado", "0"), ("Red:CalentarElSaludo", "true"), .. ajustes]);
        await servicio.InitializeAsync();
        servicio.Fabrica.UseKestrel();
        servicio.Fabrica.StartServer();
        return servicio;
    }

    /// <summary>Como <see cref="CrearConKestrelAsync"/>, con su base en una carpeta suya (<c>pos.db</c>) para poner algo junto a ella antes.</summary>
    public static async Task<ServicioDePrueba> CrearConKestrelEnCarpetaAsync(string carpeta, params (string Clave, string Valor)[] ajustes)
    {
        Directory.CreateDirectory(carpeta);
        var servicio = new ServicioDePrueba([("Urls", "http://127.0.0.1:0"), ("Red:PuertoCifrado", "0"), ("Red:CalentarElSaludo", "true"), .. ajustes], null,
            Path.Combine(carpeta, "pos.db"));
        await servicio.InitializeAsync();
        servicio.Fabrica.UseKestrel();
        servicio.Fabrica.StartServer();
        return servicio;
    }

    /// <summary>Las direcciones en que escucha (con Kestrel de verdad), en su orden: primero el HTTP.</summary>
    public IReadOnlyList<Uri> Direcciones => Fabrica.Services.GetRequiredService<Microsoft.AspNetCore.Hosting.Server.IServer>().Features
        .Get<Microsoft.AspNetCore.Hosting.Server.Features.IServerAddressesFeature>()!.Addresses.Select(a => new Uri(a)).ToList();

    /// <summary>Uno propio para una prueba, con su configuración (por ejemplo, la de eleventa).</summary>
    public static async Task<ServicioDePrueba> CrearAsync(params (string Clave, string Valor)[] ajustes)
    {
        var servicio = new ServicioDePrueba(ajustes);
        await servicio.InitializeAsync();
        return servicio;
    }

    /// <summary>Uno propio con su configuración y algo de mentiras en lugar de lo de verdad (por ejemplo, el gbak de las pruebas).</summary>
    public static async Task<ServicioDePrueba> CrearAsync(Action<IServiceCollection> servicios, params (string Clave, string Valor)[] ajustes)
    {
        var servicio = new ServicioDePrueba(ajustes, servicios);
        await servicio.InitializeAsync();
        return servicio;
    }

    /// <summary>La base del servicio, para preparar o revisar lo que la API no muestra.</summary>
    public PosDbContext Base() => new(BaseDeDatos.Opciones($"Data Source={_ruta};Pooling=False"));

    /// <summary>
    /// La base con el «Interruptor con eleventa» del servicio (terminar el puente, sección 6): lo que se guarde con ella entra a la bandeja
    /// hacia eleventa como lo que se guarda desde la caja. <see cref="Base"/> no lo lleva, como las herramientas: no encola nada.
    /// </summary>
    public PosDbContext BaseConInterruptor() =>
        new(BaseDeDatos.Opciones($"Data Source={_ruta};Pooling=False"))
        {
            Interruptor = Fabrica.Services.GetRequiredService<PapeleriaPos.Datos.IInterruptorConEleventa>(),
        };

    /// <summary>El archivo de la base (junto a él quedan sus marcas, como la de un apagón).</summary>
    public string Ruta => _ruta;

    /// <summary>
    /// Espera a que el catálogo en memoria del servicio tenga lo último que se guardó: se recarga en segundo plano y mientras
    /// contesta con el vigente (entrega 5, parte 2). Para lo que se revisa justo después de cambiar el catálogo.
    /// </summary>
    public async Task CatalogoAlDiaAsync()
    {
        await using var db = Base();
        await Fabrica.Services.GetRequiredService<PapeleriaPos.Servicio.CatalogoEnMemoria>().AlDiaAsync(db);
    }

    /// <summary>
    /// La base se prepara con el pool, a propósito: la conexión que se queda guardada la mantiene abierta mientras corre la
    /// prueba. El servicio la abre sin pool, y sin esa conexión cada petición la cerraría del todo (vaciando el -wal en la base
    /// y volviéndolo a crear en la siguiente): la corrida tardaba casi el doble. Al final se suelta solo esa
    /// (<see cref="DisposeAsync"/>).
    /// </summary>
    public async Task InitializeAsync()
    {
        // Una base nueva sale de la plantilla ya migrada (BasePlantilla, #289); una que la prueba ya dejó en su carpeta se queda.
        if (!File.Exists(_ruta))
            await BasePlantilla.CopiarAAsync(_ruta);
        await using (var db = new PosDbContext(BaseDeDatos.Opciones(ArchivosDePrueba.Cadena(_ruta))))
        {
            await BaseDeDatos.PrepararAsync(db);
            if (!_sinTienda)
            {
                await GuardadoLote.GuardarAsync(GeneradorFicticios.Generar(new OpcionesFicticios { Dias = 30 }), db);
                await PapeleriaFicticiaReciente.RecorrerAsync(db);
                await PreparacionCaja.PrepararAsync(db);
            }
        }
        Fabrica = new FabricaDePrueba(b =>
        {
            b.UseSetting("ConnectionStrings:Pos", $"Data Source={_ruta};Pooling=False").UseSetting("Respaldos:Activo", "false").UseSetting("Telegram:Activo", "false");
            // El Firebird de las pruebas tiene la hora UTC: la de eleventa se compara solo en la prueba que lo pide (LecturaQueAvisaTests).
            b.UseSetting("Eleventa:MinutosDeHoraDistinta", "0");
            // Sin el historial poco a poco en la lectura (traería al historial lo cobrado en eleventa de cada prueba): lo prueban las que
            // lo piden (HistorialPorTramosTests).
            b.UseSetting("Eleventa:DiasDeHistorialPorVuelta", "0");
            foreach (var (clave, valor) in _ajustes)
                b.UseSetting(clave, valor);
            if (_servicios is { } servicios)
                b.ConfigureTestServices(servicios);
        }, _sinLaMarca);
    }

    ValueTask IAsyncDisposable.DisposeAsync() => new(DisposeAsync());

    /// <summary>
    /// Detiene el servicio (y los que las pruebas armaron encima), suelta la conexión guardada de su base y la borra con sus
    /// marcas. Un trabajo de fondo que terminaba puede tener el archivo abierto un instante: se reintenta, y si no, se queda en
    /// la carpeta temporal.
    /// <para>
    /// Con un eleventa de prueba de verdad (<see cref="EleventaDePrueba"/>), antes de detenerlo espera a que termine la vuelta de
    /// su bandeja: toma su candado, como <see cref="PilotoDePrueba.SinIntentoAMediasAsync"/>, y no lo suelta hasta que el servicio
    /// se detuvo, para que tampoco empiece otra. Si no, al detenerse la bandeja deja de esperar a Firebird sin cancelar la llamada
    /// que iba (<see cref="PapeleriaPos.Eleventa.FirebirdSinCancelar"/>), esa llamada sigue con la base de eleventa abierta, y la
    /// prueba ya no puede borrarla (en el CI, con la revisión tardía de los folios). Solo con esa base: con las demás, la bandeja
    /// no habla con nadie.
    /// </para>
    /// </summary>
    public async Task DisposeAsync()
    {
        var candados = await BandejasQuietasAsync();
        try
        {
            await Fabrica.DisposeAsync();
        }
        finally
        {
            foreach (var candado in candados)
                candado.Dispose();
        }
        ArchivosDePrueba.BorrarBase(_ruta, ".en-uso", ".danada");
        // También la llave propia del servicio, que se hace junto a la base la primera vez que se usa, y la huella de Control Print
        // que se fija en su primer saludo.
        ArchivosDePrueba.BorrarArchivo(Path.ChangeExtension(_ruta, ".llave"));
        ArchivosDePrueba.BorrarArchivo(Path.ChangeExtension(_ruta, ".controlprint"));
        // Y lo de la transición a la red cifrada (auditoría 2, 2G): las llaves reemplazadas y si ya se cerró.
        ArchivosDePrueba.BorrarArchivo(Path.ChangeExtension(_ruta, ".transicion"));
    }

    /// <summary>
    /// Lo más que se espera la vuelta de una bandeja. Pasado eso se dice en la salida de la prueba y se detiene igual: si la base
    /// de eleventa sigue abierta, lo decide <see cref="EleventaDePrueba.DisposeAsync"/>.
    /// </summary>
    private static readonly TimeSpan EsperaDeLaVuelta = TimeSpan.FromSeconds(30);

    /// <summary>El candado de la bandeja de cada anfitrión que escribe en un <see cref="EleventaDePrueba"/>, ya sin vuelta a medias.</summary>
    private async Task<List<IDisposable>> BandejasQuietasAsync()
    {
        var candados = new List<IDisposable>();
        if (Fabrica is not FabricaDePrueba fabrica)
            return candados;
        var numero = 0;
        foreach (var anfitrion in fabrica.Anfitriones)
        {
            numero++;
            string? baseDeEleventa;
            PapeleriaPos.Servicio.EnvioVentasEleventa? bandeja;
            try
            {
                baseDeEleventa = anfitrion.Services.GetRequiredService<IConfiguration>()["Eleventa:Base"];
                bandeja = anfitrion.Services.GetService<PapeleriaPos.Servicio.EnvioVentasEleventa>();
            }
            catch (ObjectDisposedException)
            {
                // Uno que la prueba ya detuvo a media prueba (para arrancar otro con otros ajustes): su bandeja ya no corre.
                continue;
            }
            if (bandeja is not { Activo: true } || !EleventaDePrueba.EsDePrueba(baseDeEleventa))
                continue;
            if (await bandeja.IntentarCandadoAsync(EsperaDeLaVuelta) is { } candado)
                candados.Add(candado);
            else
                // Con la consola, como los reintentos de EleventaDePrueba: el runner la guarda en la salida de la prueba (el .trx).
                Console.WriteLine($"La bandeja del servicio {numero} de la prueba (eleventa de prueba {Path.GetFileName(baseDeEleventa)}) " +
                    $"no soltó su candado en {EsperaDeLaVuelta.TotalSeconds.ToString(CultureInfo.InvariantCulture)} s: se detiene a media vuelta.");
        }
        return candados;
    }
}

public class ApiCajaTests(ServicioDePrueba servicio) : IClassFixture<ServicioDePrueba>
{
    private HttpClient Cliente() => servicio.Fabrica.CreateClient();

    private static async Task<T> Leer<T>(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        return (await r.Content.ReadFromJsonAsync<T>())!;
    }

    /// <summary>Entra como cajero, abre turno si hace falta y devuelve todo lo necesario para vender.</summary>
    private async Task<(HttpClient Http, CajaDto Caja, SesionDto Sesion, TurnoDto Turno)> PrepararVentaAsync()
    {
        var http = Cliente();
        var caja = (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single();
        var sesion = await Leer<SesionDto>(await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("cajero", "1111")));
        var respuesta = await http.GetAsync($"api/cajas/{caja.Id}/turno");
        var turno = respuesta.StatusCode == HttpStatusCode.NoContent
            ? await Leer<TurnoDto>(await http.PostAsJsonAsync("api/turnos", new SolicitudTurno(caja.Id, sesion.UsuarioId, 50000)))
            : await Leer<TurnoDto>(respuesta);
        return (http, caja, sesion, turno);
    }

    private static async Task<ResultadoBusquedaDto> UnProductoConCodigoAsync(HttpClient http, Guid sucursalId) =>
        (await http.GetFromJsonAsync<List<ResultadoBusquedaDto>>($"api/productos/buscar?q=pluma%20punto%20fino&sucursalId={sucursalId}"))!
            .First(r => r.Codigo is not null);

    [Fact]
    public async Task Los_rapidos_de_la_base_de_prueba_son_la_copia_y_la_curp_que_vende_diez_impresiones()
    {
        var http = Cliente();
        var caja = (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single();

        var rapidos = (await http.GetFromJsonAsync<List<Rapido>>($"api/sucursales/{caja.SucursalId}/rapidos"))!;

        Assert.Equal(["Copia B/N", "CURP"], rapidos.Select(r => r.Nombre));
        Assert.Equal([1m, 10m], rapidos.Select(r => r.Cantidad));
        var impresion = (await http.GetFromJsonAsync<ProductoVentaDto>($"api/productos/{rapidos[1].VarianteId}?sucursalId={caja.SucursalId}"))!;
        Assert.StartsWith("Impresión blanco y negro", impresion.Descripcion);
        // Una sucursal sin rápidos configurados: la fila queda vacía.
        Assert.Empty((await http.GetFromJsonAsync<List<Rapido>>($"api/sucursales/{Guid.NewGuid()}/rapidos"))!);
    }

    [Fact]
    public async Task Un_pin_incorrecto_no_entra()
    {
        var respuesta = await Cliente().PostAsJsonAsync("api/sesion", new SolicitudEntrada("cajero", "9999"));

        Assert.Equal(HttpStatusCode.BadRequest, respuesta.StatusCode);
        Assert.Equal("Usuario o PIN incorrecto.", (await respuesta.Content.ReadFromJsonAsync<ErrorDto>())!.Mensaje);
    }

    [Fact]
    public async Task Busca_sin_importar_acentos_ni_el_orden_de_las_palabras()
    {
        var http = Cliente();
        var caja = (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single();

        var resultados = await http.GetFromJsonAsync<List<ResultadoBusquedaDto>>($"api/productos/buscar?q=liston%20ROJO&sucursalId={caja.SucursalId}");

        Assert.NotEmpty(resultados!);
        Assert.All(resultados!, r => Assert.Contains("Listón", r.Descripcion));
    }

    [Fact]
    public async Task El_servicio_cobra_con_los_precios_del_catalogo_y_devuelve_el_ticket()
    {
        var (http, caja, sesion, turno) = await PrepararVentaAsync();
        var buscado = await UnProductoConCodigoAsync(http, caja.SucursalId);
        var producto = await Leer<ProductoVentaDto>(await http.GetAsync($"api/productos/codigo/{buscado.Codigo}?sucursalId={caja.SucursalId}"));
        var esperado = 2 * buscado.PrecioCentavos + 1500;

        var ticket = await Leer<TicketDto>(await http.PostAsJsonAsync("api/ventas", new SolicitudCobro(caja.Id, turno.Id, sesion.UsuarioId,
            [new LineaSolicitada(producto.VarianteId, producto.Presentacion.Id, 2000), new LineaSolicitada(null, null, 1000, "Recuerdo", 1500)],
            [new CobroSolicitado(FormaPago.Efectivo, 100000)])));

        Assert.Matches(@"^[1-9]\d*$", ticket.Folio);
        Assert.Equal(esperado, ticket.TotalCentavos);
        Assert.Equal(100000 - esperado, ticket.CambioCentavos);
        Assert.Contains(ticket.Lineas, l => l.Descripcion == "Recuerdo");

        var delDia = (await http.GetFromJsonAsync<VentasDeUnDiaDto>($"api/cajas/{caja.Id}/ventas?usuarioId={sesion.UsuarioId}&caja={caja.Id}"))!.Ventas;
        Assert.Contains(delDia, v => v.Folio == ticket.Folio);
        var reimpreso = await Leer<TicketDto>(await http.GetAsync($"api/ventas/{delDia.First(v => v.Folio == ticket.Folio).Id}/ticket"));
        Assert.Equal(ticket.TotalCentavos, reimpreso.TotalCentavos);
        // La ruta vieja sin permisos ya no existe (auditoría 2, A9-09).
        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync($"api/cajas/{caja.Id}/ventas-del-dia")).StatusCode);
    }

    [Fact]
    public async Task Un_cobro_que_no_alcanza_regresa_el_motivo()
    {
        var (http, caja, sesion, turno) = await PrepararVentaAsync();
        var buscado = await UnProductoConCodigoAsync(http, caja.SucursalId);

        var respuesta = await http.PostAsJsonAsync("api/ventas", new SolicitudCobro(caja.Id, turno.Id, sesion.UsuarioId,
            [new LineaSolicitada(buscado.VarianteId, null, 1000)], [new CobroSolicitado(FormaPago.Efectivo, 1)]));

        Assert.Equal(HttpStatusCode.BadRequest, respuesta.StatusCode);
        Assert.StartsWith("Faltan", (await respuesta.Content.ReadFromJsonAsync<ErrorDto>())!.Mensaje);
    }

    [Fact]
    public async Task Un_codigo_que_no_existe_da_404()
    {
        var http = Cliente();
        var caja = (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single();

        var respuesta = await http.GetAsync($"api/productos/codigo/NOEXISTE?sucursalId={caja.SucursalId}");

        Assert.Equal(HttpStatusCode.NotFound, respuesta.StatusCode);
    }
}
