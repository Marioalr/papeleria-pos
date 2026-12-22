using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using PapeleriaPos.Impresion;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Interfaz.Componentes;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Turnos;
using PapeleriaPos.Nucleo.Ventas;
using PapeleriaPos.Pruebas.Servicio;
using PapeleriaPos.Servicio;

namespace PapeleriaPos.Pruebas.Interfaz;

/// <summary>
/// Una petición de la caja que se cruza con el estreno de su llave (revisión del #365). La petición sale con la llave de antes y el servicio
/// la atiende ya aplicado el segundo paso: contesta 401 <c>caja-sin-alta</c>, aunque la caja sigue dada de alta. Antes, ese 401 llevaba al
/// alta (que al abrir no se puede dejar) o decía «Esta PC no está dada de alta…». Ahora <see cref="Transporte"/> espera a que termine el
/// estreno y, si la llave ya es otra, la manda otra vez, una sola, con la de ahora. Una baja de verdad sigue llevando al alta.
/// </summary>
/// <remarks>
/// La caja principal en su misma PC, con una llave de antes (estrena por <c>localhost</c>), y sin contingencia: aquí nadie estrena la llave
/// más que la prueba (<see cref="Caja.EstrenarAsync"/>), cuando la petición que se cruza ya salió.
/// </remarks>
public sealed class CruceConElEstrenoTests : IDisposable
{
    private readonly string _baseLocal = Path.Combine(Path.GetTempPath(), $"caja-cruce-estreno-{Guid.NewGuid():N}.db");

    public void Dispose() => ArchivosDePrueba.BorrarBase(_baseLocal);

    /// <summary>Lo que contesta la caja principal a una llave que no conoce (SeguridadCajas).</summary>
    private const string SinAltaDelServicio = "Esta PC no está dada de alta como caja: el dueño la da de alta con su PIN.";

    /// <summary>Lo que dice «Pon tu PIN para seguir» cuando la caja principal ya no conoce esta PC (PinDeQuienEntro).</summary>
    private const string SalirAlAlta = "Esta PC ya no está dada de alta como caja: oprime «Salir» y la caja te lleva a darla de alta.";

    /// <summary>La espera de los pasos del estreno: estas pruebas no tratan del plazo (como EstrenoDeLaLlaveTests).</summary>
    private static readonly TimeSpan SinApuro = TimeSpan.FromMinutes(2);

    private static readonly TimeSpan Espera = TimeSpan.FromSeconds(30);

    /// <summary>
    /// La red de la caja, con el servicio detrás. Anota cada petición con la llave que llevaba, y fuerza el cruce que se le pida.
    /// </summary>
    private sealed class RedQueCruza(Guid caja, string vieja) : DelegatingHandler
    {
        private readonly string _primerPaso = RutasDeLaRedCifrada.LlaveNueva(caja);
        private readonly string _segundoPaso = RutasDeLaRedCifrada.ConfirmarLlaveNueva(caja);
        private readonly TaskCompletionSource _confirmado = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _contestada = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _otroPrimerPaso = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _cruzadas;
        private int _primerosPasos;

        public ConcurrentQueue<(string Metodo, string Ruta, string? Llave)> Pedidas { get; } = new();

        /// <summary>Lo que contestó el servicio a cada una (0 si no llegó a la caja).</summary>
        public ConcurrentQueue<(string Ruta, string? Llave, HttpStatusCode Estado)> Contestadas { get; } = new();

        /// <summary>Lo anotado hasta aquí no cuenta: lo que sigue es lo que se cruza.</summary>
        public void Olvidar()
        {
            Pedidas.Clear();
            Contestadas.Clear();
        }

        /// <summary>
        /// La primera petición que cumpla esto y lleve la llave de antes llega al servicio ya aplicado el segundo paso del estreno, y la
        /// respuesta del segundo paso no regresa a la caja hasta que esa petición tenga la suya: el 401 llega con el estreno a medias.
        /// </summary>
        public Func<HttpRequestMessage, bool>? Cruzar { get; set; }

        /// <summary>Llegó la petición que se cruza (y está detenida hasta el segundo paso).</summary>
        public TaskCompletionSource Detenida { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>El servicio ya aplicó el segundo paso: la llave de antes ya no sirve.</summary>
        public Task Confirmado => _confirmado.Task;

        /// <summary>El servicio aplica el segundo paso, pero su respuesta se pierde (un corte): la caja no alcanza a guardar la nueva.</summary>
        public bool PerderLaRespuesta { get; set; }

        /// <summary>El servicio aplica el segundo paso, y su respuesta no regresa hasta que esto termine.</summary>
        public TaskCompletionSource? SoltarLaRespuesta { get; set; }

        /// <summary>El primer paso del primer estreno espera a que llegue el de otro (a lo más 2 s): dos estrenos a la vez.</summary>
        public bool DetenerElPrimerPaso { get; set; }

        /// <summary>Mientras, el primer paso contesta 503 sin llegar al servicio: el latido no estrena mientras la prueba se prepara.</summary>
        public bool SinEstrenar { get; set; }

        /// <summary>Mientras, la pregunta por la llave pendiente no contesta: la red cifrada de la caja principal está cerrada.</summary>
        public bool PendienteSinRespuesta { get; set; }

        public int Cuantas(string ruta, string? llave = null) => Pedidas.Count(p => p.Ruta == ruta && (llave is null || p.Llave == llave));

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage pedido, CancellationToken cancelar)
        {
            var ruta = pedido.RequestUri!.AbsolutePath.TrimStart('/');
            var llaveQueLleva = pedido.Headers.TryGetValues(ClienteCaja.EncabezadoLlave, out var lleva) ? lleva.FirstOrDefault() : null;
            HttpResponseMessage? respuesta = null;
            try
            {
                return respuesta = await PasarAsync(pedido, ruta, cancelar);
            }
            finally
            {
                Contestadas.Enqueue((ruta, llaveQueLleva, respuesta?.StatusCode ?? 0));
            }
        }

        private async Task<HttpResponseMessage> PasarAsync(HttpRequestMessage pedido, string ruta, CancellationToken cancelar)
        {
            var llave = pedido.Headers.TryGetValues(ClienteCaja.EncabezadoLlave, out var valores) ? valores.FirstOrDefault() : null;
            Pedidas.Enqueue((pedido.Method.Method, ruta, llave));
            if (PendienteSinRespuesta && ruta == RutasDeLaRedCifrada.Equipos && llave != vieja)
                throw new HttpRequestException(HttpRequestError.ConnectionError, "No contesta.");
            if (ruta == _primerPaso)
            {
                if (SinEstrenar)
                    return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) { Content = new StringContent("") };
                if (Interlocked.Increment(ref _primerosPasos) == 1)
                {
                    if (DetenerElPrimerPaso)
                        await Task.WhenAny(_otroPrimerPaso.Task, Task.Delay(TimeSpan.FromSeconds(2), cancelar));
                }
                else
                    _otroPrimerPaso.TrySetResult();
            }
            if (Cruzar is { } cual && llave == vieja && cual(pedido) && Interlocked.Increment(ref _cruzadas) == 1)
            {
                Detenida.TrySetResult();
                await _confirmado.Task.WaitAsync(Espera, cancelar);
                var suya = await base.SendAsync(pedido, cancelar);
                _contestada.TrySetResult();
                return suya;
            }
            if (ruta != _segundoPaso)
                return await base.SendAsync(pedido, cancelar);
            var respuesta = await base.SendAsync(pedido, cancelar);
            _confirmado.TrySetResult();
            if (PerderLaRespuesta)
            {
                respuesta.Dispose();
                throw new HttpRequestException("Se cortó antes de la respuesta.");
            }
            if (SoltarLaRespuesta is { } soltar)
                await soltar.Task.WaitAsync(Espera);
            if (Cruzar is not null)
                await Task.WhenAny(_contestada.Task, Task.Delay(TimeSpan.FromSeconds(10)));
            return respuesta;
        }
    }

    /// <summary>La caja de esta prueba: la principal en su misma PC, con su llave de antes y la red que cruza.</summary>
    private sealed record Caja(WebApplicationFactory<Program> Red, CajaDto Dto, ConexionCaja Conexion, RedQueCruza Cruce, HttpClient Http, string Vieja)
        : IAsyncDisposable
    {
        /// <summary>El estreno, como lo hace el latido, por la misma red y con la misma conexión que la pantalla.</summary>
        public Task<TipoEquipo?> EstrenarAsync() => EstrenoDeLaLlave.EstrenarAsync(new Transporte(Http, Conexion, sesion: null), Conexion, SinApuro);

        public string Ruta(string deLaCaja) => $"api/cajas/{Dto.Id}/{deLaCaja}";

        public async ValueTask DisposeAsync()
        {
            Http.Dispose();
            await Red.DisposeAsync();
        }
    }

    private static async Task<Caja> CajaConLlaveDeAntesAsync(ServicioDePrueba servicio, bool pideAlta = true)
    {
        var red = servicio.ConDirecciones();
        var caja = (await red.DesdeEstaPc().GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.First(c => c.Serie == "");
        var vieja = LlaveCaja.Nueva();
        await LlaveDeAntes.PonerAsync(red, caja.Id, vieja);
        var cruce = new RedQueCruza(caja.Id, vieja);
        var http = red.CreateDefaultClient(new Uri("http://localhost:5080/"), cruce);
        http.DefaultRequestHeaders.Add(PorDondeLlega.Encabezado, "127.0.0.1");
        var conexion = new ConexionCaja { Servicio = new Uri("http://localhost:5080/"), CajaId = caja.Id, Llave = vieja, PideAlta = pideAlta };
        return new Caja(red, caja, conexion, cruce, http, vieja);
    }

    private static async Task<Guid> IdAsync(ServicioDePrueba servicio, string usuario)
    {
        await using var db = servicio.Base();
        return await db.Usuarios.Where(u => u.NombreUsuario == usuario).Select(u => u.Id).SingleAsync();
    }

    /// <summary>El dueño quita esta PC: su caja sin equipo, y las llaves que el servicio tenía en memoria, olvidadas.</summary>
    private static async Task QuitarEstaPcAsync(ServicioDePrueba servicio, Caja c)
    {
        await using (var db = servicio.Base())
        {
            (await db.Cajas.SingleAsync(x => x.Id == c.Dto.Id)).QuitarEquipo();
            await db.SaveChangesAsync();
        }
        c.Red.Services.GetRequiredService<LlavesDeCajas>().Olvidar();
    }

    private sealed class NavegacionDePrueba : NavigationManager
    {
        public NavegacionDePrueba() => Initialize("http://localhost/", "http://localhost/");

        protected override void NavigateToCore(string uri, bool forceLoad)
        {
        }
    }

    private static ServiceProvider Pantalla(ConexionCaja conexion, ClienteCaja cliente, Contingencia? contingencia = null)
    {
        var servicios = new ServiceCollection()
            .AddSingleton(conexion)
            .AddSingleton(cliente)
            .AddSingleton<IImpresora>(new SinImpresora())
            .AddSingleton<IJSRuntime>(new PaginaQueContesta())
            .AddScoped<ModuloCaja>()
            .AddSingleton(new RendimientoCaja())
            .AddSingleton(new InstalacionDeLaCaja(null))
            .AddSingleton<NavigationManager>(new NavegacionDePrueba());
        if (contingencia is not null)
            servicios.AddSingleton(contingencia);
        return servicios.BuildServiceProvider();
    }

    private static Task EsperarFichasAsync(PantallaSinNavegador p) =>
        VentaConCopia.EsperarAsync(() => p.LeerAsync().Result.Elementos.Any(e => e.Clase?.Contains("ficha-entrada") == true), "las fichas");

    /// <summary>Espera a que la pantalla llegue a lo que se busca o al alta; si fue al alta, falla diciéndolo.</summary>
    private static async Task SinAltaHastaAsync(PantallaSinNavegador p, Func<bool> llego, string que)
    {
        await VentaConCopia.EsperarAsync(() => llego() || p.ComponenteAsync<ConfigurarCaja>().Result is not null, $"{que} o el alta");
        Assert.True(await p.ComponenteAsync<ConfigurarCaja>() is null, $"Fue al alta en lugar de {que}: {await p.TextoAsync()}");
    }

    private static bool HayFichas(PantallaSinNavegador p) => p.LeerAsync().Result.Elementos.Any(e => e.Clase?.Contains("ficha-entrada") == true);

    private static async Task EntrarConFichaAsync(PantallaSinNavegador p, string nombre)
    {
        await p.OprimirAsync(await p.ElementoAsync(e => e.Clase?.Contains("ficha-entrada") == true && e.Texto.Contains(nombre), "su ficha"));
        foreach (var cifra in "1111")
            await p.OprimirAsync(await p.ElementoAsync(e => e.Etiqueta == "button" && PantallaSinNavegador.Limpio(e.Texto) == cifra.ToString(), $"la cifra {cifra}"));
    }

    /// <summary>Lo que el estreno dejó: la llave nueva, y la misma en el servicio.</summary>
    private static async Task EstrenadaAsync(ServicioDePrueba servicio, Caja c)
    {
        Assert.NotEqual(c.Vieja, c.Conexion.Llave);
        Assert.True(c.Conexion.LlaveNueva);
        Assert.Null(c.Conexion.LlavePorEstrenar);
        await using var db = servicio.Base();
        var huella = (await db.Cajas.SingleAsync(x => x.Id == c.Dto.Id)).LlaveHuella;
        Assert.Equal(LlaveCaja.HuellaSinTipo(c.Conexion.Llave!), LlaveCaja.SinTipo(huella!));
    }

    /// <summary>La petición que se cruzó: una vez con la llave de antes (401) y otra, una sola, con la nueva.</summary>
    private static void FueOtraVez(Caja c, string ruta)
    {
        Assert.Equal(1, c.Cruce.Cuantas(ruta, c.Vieja));
        Assert.Equal(1, c.Cruce.Cuantas(ruta, c.Conexion.Llave));
    }

    // ── En la pantalla ──────────────────────────────────────────────────────

    /// <summary>
    /// Al abrir la caja (su primera vez después de actualizar, cuando también estrena): lo que pregunta al abrir se cruza con el estreno.
    /// Antes llevaba al alta, que al abrir no se puede dejar.
    /// </summary>
    [Fact]
    public async Task Al_abrir_lo_que_se_cruza_con_el_estreno_va_otra_vez_con_la_nueva_y_no_lleva_al_alta()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync();
        await using var c = await CajaConLlaveDeAntesAsync(servicio);
        var turno = c.Ruta("turno");
        c.Cruce.Cruzar = p => p.Method == HttpMethod.Get && p.RequestUri!.AbsolutePath.TrimStart('/') == turno;
        await using var servicios = Pantalla(c.Conexion, new ClienteCaja(c.Http, c.Conexion));
        await using var p = new PantallaSinNavegador(servicios);

        var abrir = p.AbrirAsync<PantallaCaja>([]);
        await c.Cruce.Detenida.Task.WaitAsync(Espera);
        await c.EstrenarAsync();
        await abrir;

        await SinAltaHastaAsync(p, () => HayFichas(p), "las fichas");
        Assert.DoesNotContain(SinAltaDelServicio, await p.TextoAsync());
        await EstrenadaAsync(servicio, c);
        FueOtraVez(c, turno);
        Assert.Empty(p.Errores);
    }

    /// <summary>Al entrar con la ficha y el PIN: la entrada se cruza con el estreno. Antes llevaba al alta.</summary>
    [Fact]
    public async Task Al_entrar_con_el_pin_lo_que_se_cruza_con_el_estreno_va_otra_vez_y_se_entra_a_la_venta()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync();
        await using var c = await CajaConLlaveDeAntesAsync(servicio);
        var cajeroId = await IdAsync(servicio, "cajero");
        string nombre;
        await using (var db = servicio.Base())
            nombre = await db.Usuarios.Where(u => u.Id == cajeroId).Select(u => u.Nombre).SingleAsync();
        // Su turno, ya abierto: al entrar va directo a la venta.
        var antes = new ClienteCaja(c.Red.DesdeEstaPc(), c.Conexion);
        var cajero = await antes.EntrarAsync(c.Dto.Id, cajeroId, "1111");
        if (await antes.TurnoAsync(c.Dto.Id) is null)
            await antes.AbrirTurnoAsync(c.Dto.Id, cajero.UsuarioId, 50000);
        await using var servicios = Pantalla(c.Conexion, new ClienteCaja(c.Http, c.Conexion));
        await using var p = new PantallaSinNavegador(servicios);
        await p.AbrirAsync<PantallaCaja>([]);
        await EsperarFichasAsync(p);

        var sesion = c.Ruta("sesion");
        c.Cruce.Olvidar();
        c.Cruce.Cruzar = x => x.Method == HttpMethod.Post && x.RequestUri!.AbsolutePath.TrimStart('/') == sesion;
        var entrar = EntrarConFichaAsync(p, nombre);
        await c.Cruce.Detenida.Task.WaitAsync(Espera);
        await c.EstrenarAsync();
        await entrar;

        await SinAltaHastaAsync(p, () => p.ComponenteAsync<PantallaVenta>().Result is not null, "la venta");
        Assert.DoesNotContain(SinAltaDelServicio, await p.TextoAsync());
        await EstrenadaAsync(servicio, c);
        FueOtraVez(c, sesion);
        Assert.Empty(p.Errores);
    }

    /// <summary>
    /// «Pon tu PIN para seguir», en la venta: el PIN se cruza con el estreno. Antes llevaba al alta y se perdía el ticket; ahora el recuadro
    /// se va y la venta sigue con su ticket.
    /// </summary>
    [Fact]
    public async Task Con_el_pin_para_seguir_lo_que_se_cruza_con_el_estreno_va_otra_vez_y_la_venta_sigue()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync();
        await using var c = await CajaConLlaveDeAntesAsync(servicio);
        var cajeroId = await IdAsync(servicio, "cajero");
        string nombre, codigo;
        await using (var db = servicio.Base())
        {
            nombre = await db.Usuarios.Where(u => u.Id == cajeroId).Select(u => u.Nombre).SingleAsync();
            codigo = await db.CodigosBarras.OrderBy(x => x.Codigo).Select(x => x.Codigo).FirstAsync();
        }
        var antes = new ClienteCaja(c.Red.DesdeEstaPc(), c.Conexion);
        var cajero = await antes.EntrarAsync(c.Dto.Id, cajeroId, "1111");
        if (await antes.TurnoAsync(c.Dto.Id) is null)
            await antes.AbrirTurnoAsync(c.Dto.Id, cajero.UsuarioId, 50000);
        var cliente = new ClienteCaja(c.Http, c.Conexion);
        await using var servicios = Pantalla(c.Conexion, cliente);
        await using var p = new PantallaSinNavegador(servicios);
        await p.AbrirAsync<PantallaCaja>([]);
        await EsperarFichasAsync(p);
        await EntrarConFichaAsync(p, nombre);
        await VentaConCopia.EsperarAsync(() => p.ComponenteAsync<PantallaVenta>().Result is not null, "la venta");
        var venta = (await p.ComponenteAsync<PantallaVenta>())!;
        await p.Dispatcher.InvokeAsync(() => venta.Escaneado(codigo));
        await VentaConCopia.EsperarAsync(() => VentaConCopia.RenglonesAsync(p).Result is [var r] && !r.Contains("buscando", StringComparison.OrdinalIgnoreCase),
            "el renglón del ticket");
        var ticket = await VentaConCopia.RenglonesAsync(p);
        // La caja principal cierra su sesión, y la cajera abre el «!»: sale el PIN para seguir.
        c.Red.Services.GetRequiredService<SesionesDeLaTienda>().CerrarDe(cajeroId);
        await p.OprimirAsync(await p.PorIdAsync("boton-avisos"));
        await p.EsperarAsync(t => t.Contains("Pon tu PIN para seguir"), "el PIN para seguir");

        var sesion = c.Ruta("sesion");
        c.Cruce.Olvidar();
        c.Cruce.Cruzar = x => x.Method == HttpMethod.Post && x.RequestUri!.AbsolutePath.TrimStart('/') == sesion;
        await p.EscribirAsync("pin-quien-1", "1111");
        var poner = p.TeclaAsync("pin-quien-1", "Enter");
        await c.Cruce.Detenida.Task.WaitAsync(Espera);
        await c.EstrenarAsync();
        await poner;

        // En el PIN para seguir, caja-sin-alta no abre el alta: lo dice ahí y deja solo «Salir», que lleva a ella (PinDeQuienEntro).
        await SinAltaHastaAsync(p, () => p.TextoAsync().Result is var t && (!t.Contains("Pon tu PIN para seguir") || t.Contains(SalirAlAlta)),
            "que se quite el PIN para seguir");
        Assert.DoesNotContain(SalirAlAlta, await p.TextoAsync());
        Assert.NotNull(await p.ComponenteAsync<PantallaVenta>());
        Assert.Equal(ticket, await VentaConCopia.RenglonesAsync(p));
        Assert.Null(await p.ComponenteAsync<ConfigurarCaja>());
        Assert.DoesNotContain(SinAltaDelServicio, await p.TextoAsync());
        Assert.NotNull(cliente.Sesion.Texto);
        await EstrenadaAsync(servicio, c);
        FueOtraVez(c, sesion);
        Assert.Empty(p.Errores);
    }

    // ── El cobro y la bandeja ───────────────────────────────────────────────

    private static SolicitudCobro Cobro(Caja c, TurnoDto turno, SesionDto cajero, Guid ventaId) =>
        new(c.Dto.Id, turno.Id, cajero.UsuarioId, [new LineaSolicitada(null, null, 1000, "Mercancía", 5000)], [new CobroSolicitado(FormaPago.Efectivo, 5000)], ventaId);

    private static async Task<int> VentasAsync(ServicioDePrueba servicio, Guid ventaId)
    {
        await using var db = servicio.Base();
        return await db.Ventas.CountAsync(v => v.Id == ventaId);
    }

    /// <summary>
    /// Un cobro se cruza con el estreno: va otra vez con la nueva y no lleva al alta. Antes decía «Esta PC no está dada de alta…». La
    /// sesión es de la llave con que se entró (SesionesDeLaTienda): con la nueva, la caja principal pide el PIN, como a cualquier cosa
    /// después de un estreno. Con el PIN, el mismo cobro queda una vez, con su Id.
    /// </summary>
    [Fact]
    public async Task Un_cobro_que_se_cruza_con_el_estreno_va_otra_vez_y_pide_el_pin_no_el_alta()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync();
        await using var c = await CajaConLlaveDeAntesAsync(servicio);
        var cajeroId = await IdAsync(servicio, "cajero");
        var cliente = new ClienteCaja(c.Http, c.Conexion);
        var cajero = await cliente.EntrarAsync(c.Dto.Id, cajeroId, "1111");
        var turno = await cliente.TurnoAsync(c.Dto.Id) ?? await cliente.AbrirTurnoAsync(c.Dto.Id, cajero.UsuarioId, 50000);
        var ventaId = Guid.NewGuid();
        c.Cruce.Olvidar();
        c.Cruce.Cruzar = x => x.Method == HttpMethod.Post && x.RequestUri!.AbsolutePath.TrimStart('/') == "api/ventas";

        var cobrar = cliente.CobrarAsync(Cobro(c, turno, cajero, ventaId));
        await c.Cruce.Detenida.Task.WaitAsync(Espera);
        await c.EstrenarAsync();
        var error = await Assert.ThrowsAsync<ErrorCaja>(() => cobrar);

        Assert.Equal(Transporte.NoSeHizoPorElPin, error.Message);
        Assert.NotEqual("caja-sin-alta", error.Codigo);
        Assert.Equal(0, await VentasAsync(servicio, ventaId));
        await EstrenadaAsync(servicio, c);
        FueOtraVez(c, "api/ventas");
        Assert.Equal([HttpStatusCode.Unauthorized, HttpStatusCode.Unauthorized],
            c.Cruce.Contestadas.Where(x => x.Ruta == "api/ventas").Select(x => x.Estado));

        // Con el PIN otra vez (ya con la nueva), el mismo cobro: una venta, con su Id.
        await cliente.EntrarAsync(c.Dto.Id, cajeroId, "1111");
        var ticket = await cliente.CobrarAsync(Cobro(c, turno, cajero, ventaId));
        Assert.Equal(ventaId, ticket.VentaId);
        Assert.Equal(1, await VentasAsync(servicio, ventaId));
    }

    /// <summary>
    /// La caja con su copia y su contingencia, sin estrenar todavía: mientras se prepara, el primer paso del estreno contesta 503, así que
    /// el latido lo intenta una vez y no vuelve antes de 5 minutos. El estreno lo hace la prueba.
    /// </summary>
    private async Task<(Contingencia Contingencia, ClienteCaja Cliente, SesionDto Cajero, TurnoDto Turno)> ConLaCopiaAsync(ServicioDePrueba servicio, Caja c)
    {
        c.Cruce.SinEstrenar = true;
        var contingencia = new Contingencia(new AlmacenLocal(_baseLocal), c.Http, c.Conexion);
        var hasta = DateTime.UtcNow.AddSeconds(20);
        do
            await contingencia.LatidoAsync();
        while (contingencia.Foto is null && DateTime.UtcNow < hasta);
        Assert.NotNull(contingencia.Foto);
        var cliente = new ClienteCaja(c.Http, c.Conexion, contingencia);
        var cajero = await cliente.EntrarAsync(c.Dto.Id, await IdAsync(servicio, "cajero"), "1111");
        var turno = await cliente.TurnoAsync(c.Dto.Id) ?? await cliente.AbrirTurnoAsync(c.Dto.Id, cajero.UsuarioId, 50000);
        await contingencia.LatidoAsync();
        Assert.True(contingencia.EnLinea);
        Assert.Equal(c.Vieja, c.Conexion.Llave);
        c.Cruce.SinEstrenar = false;
        return (contingencia, cliente, cajero, turno);
    }

    /// <summary>
    /// El cobro espera al estreno más que su plazo (el de la venta): termina como cualquiera que no contestó a tiempo. Se hace con la copia,
    /// la red queda lenta, y el latido solo sube el cobro una vez, con su Id, y deja la caja en línea. Nunca lleva al alta. Antes decía
    /// «Esta PC no está dada de alta…» y no se cobraba.
    /// </summary>
    [Fact]
    public async Task Un_cobro_que_espera_al_estreno_mas_que_su_plazo_se_hace_con_la_copia_y_el_latido_lo_sube_una_vez()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync();
        await using var c = await CajaConLlaveDeAntesAsync(servicio);
        var (contingencia, cliente, cajero, turno) = await ConLaCopiaAsync(servicio, c);
        try
        {
            var alAlta = new List<string>();
            contingencia.SinAlta += alAlta.Add;
            // El estreno: el servicio aplica el segundo paso y su respuesta no regresa hasta que se suelte.
            c.Cruce.SoltarLaRespuesta = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var estreno = c.EstrenarAsync();
            await c.Cruce.Confirmado.WaitAsync(Espera);

            // El cobro sale con la de antes (la caja todavía no guarda la nueva): 401, y el estreno no termina en su plazo.
            cliente.PlazoEscritura = TimeSpan.FromMilliseconds(300);
            var ventaId = Guid.NewGuid();
            var ticket = await cliente.CobrarAsync(Cobro(c, turno, cajero, ventaId));
            cliente.PlazoEscritura = null;
            Assert.Equal(ventaId, ticket.VentaId);
            Assert.Equal(EstadoRed.Lenta, contingencia.EstadoDeLaRed);
            Assert.Equal(1, contingencia.Pendientes);
            Assert.Equal(1, c.Cruce.Cuantas("api/ventas", c.Vieja));
            Assert.Equal(0, await VentasAsync(servicio, ventaId));

            c.Cruce.SoltarLaRespuesta.SetResult();
            await estreno;
            await EstrenadaAsync(servicio, c);

            // Solo el latido: el primero sube el cobro con la nueva, y los que siguen dejan la caja en línea (de «lenta» vuelve con
            // varios latidos buenos, CalidadDeLaRed).
            await contingencia.LatidoAsync();
            Assert.Equal((0, 0), (contingencia.Pendientes, contingencia.ConError));
            Assert.Equal(1, await VentasAsync(servicio, ventaId));
            Assert.Equal(1, c.Cruce.Cuantas("api/bandeja/ventas", c.Conexion.Llave));
            Assert.Equal(0, c.Cruce.Cuantas("api/bandeja/ventas", c.Vieja));
            for (var latidos = 1; !contingencia.EnLinea && latidos < 10; latidos++)
                await contingencia.LatidoAsync();
            Assert.True(contingencia.EnLinea, $"La red: {contingencia.EstadoDeLaRed}");
            Assert.Equal(1, await VentasAsync(servicio, ventaId));
            Assert.Empty(alAlta);
        }
        finally
        {
            contingencia.Cerrar();
        }
    }

    /// <summary>
    /// La bandeja sube mientras la caja estrena: lo primero se cruza con el estreno. Sube una vez, sin marcarse con error, y lo que sigue
    /// de su turno no se detiene. Antes se marcaba con error y lo demás del turno esperaba detrás.
    /// </summary>
    [Fact]
    public async Task La_bandeja_que_se_cruza_con_el_estreno_sube_una_vez_sin_error_y_no_detiene_su_turno()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync();
        await using var c = await CajaConLlaveDeAntesAsync(servicio);
        var (contingencia, cliente, cajero, turno) = await ConLaCopiaAsync(servicio, c);
        try
        {
            // Dos cobros sin conexión: a la bandeja, del mismo turno.
            c.Conexion.SimularSinConexion = true;
            var primera = Guid.NewGuid();
            var segunda = Guid.NewGuid();
            await cliente.CobrarAsync(Cobro(c, turno, cajero, primera));
            await cliente.CobrarAsync(Cobro(c, turno, cajero, segunda));
            c.Conexion.SimularSinConexion = false;
            Assert.Equal(2, contingencia.Pendientes);

            c.Cruce.Olvidar();
            c.Cruce.Cruzar = x => x.Method == HttpMethod.Post && x.RequestUri!.AbsolutePath.TrimStart('/') == "api/bandeja/ventas";
            var subir = contingencia.SubirAsync();
            await c.Cruce.Detenida.Task.WaitAsync(Espera);
            await c.EstrenarAsync();
            await subir;

            Assert.Equal((0, 0), (contingencia.Pendientes, contingencia.ConError));
            Assert.Equal(1, await VentasAsync(servicio, primera));
            Assert.Equal(1, await VentasAsync(servicio, segunda));
            Assert.Equal(1, c.Cruce.Cuantas("api/bandeja/ventas", c.Vieja));
            Assert.Equal(2, c.Cruce.Cuantas("api/bandeja/ventas", c.Conexion.Llave));
            await EstrenadaAsync(servicio, c);
        }
        finally
        {
            contingencia.Cerrar();
        }
    }

    // ── El estreno ──────────────────────────────────────────────────────────

    /// <summary>
    /// La respuesta del segundo paso se pierde: el servicio ya estrenó la nueva y la caja sigue con la de antes, que ya no sirve (el
    /// siguiente estreno, en 5 minutos). Lo primero que pregunta la caja pregunta por la pendiente, se queda con ella y va otra vez: no
    /// lleva al alta. Antes, cada petición de esos 5 minutos llevaba al alta.
    /// </summary>
    [Fact]
    public async Task Si_se_perdio_la_respuesta_del_estreno_lo_siguiente_se_queda_con_la_pendiente_y_no_lleva_al_alta()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync();
        await using var c = await CajaConLlaveDeAntesAsync(servicio);
        c.Cruce.PerderLaRespuesta = true;
        var error = await Assert.ThrowsAsync<ErrorCaja>(c.EstrenarAsync);
        Assert.Equal("sin-conexion", error.Codigo);
        Assert.Equal(c.Vieja, c.Conexion.Llave);
        var pendiente = Assert.IsType<string>(c.Conexion.LlavePorEstrenar);
        c.Cruce.PerderLaRespuesta = false;

        await using var servicios = Pantalla(c.Conexion, new ClienteCaja(c.Http, c.Conexion));
        await using var p = new PantallaSinNavegador(servicios);
        await p.AbrirAsync<PantallaCaja>([]);

        await SinAltaHastaAsync(p, () => HayFichas(p), "las fichas");
        Assert.DoesNotContain(SinAltaDelServicio, await p.TextoAsync());
        Assert.Equal(pendiente, c.Conexion.Llave);
        await EstrenadaAsync(servicio, c);
        // Una sola pregunta por la pendiente, y ningún primer paso más.
        Assert.Equal(1, c.Cruce.Cuantas(RutasDeLaRedCifrada.Equipos, pendiente));
        Assert.Equal(1, c.Cruce.Cuantas(RutasDeLaRedCifrada.LlaveNueva(c.Dto.Id)));
        // Una sola petición con la de antes recibió el 401 (las rutas que no piden llave contestan igual). Fue otra vez con la pendiente.
        var rechazada = Assert.Single(c.Cruce.Contestadas, x => x.Llave == c.Vieja && x.Estado == HttpStatusCode.Unauthorized);
        Assert.Contains(c.Cruce.Contestadas, x => x.Ruta == rechazada.Ruta && x.Llave == pendiente && (int)x.Estado is >= 200 and < 300);
        Assert.Empty(p.Errores);
    }

    /// <summary>
    /// Dos estrenos a la vez (el latido también lo empiezan LatirYa y la franja): el segundo espera al primero y ya no hace nada. Un solo
    /// primer paso, y la llave que queda es la del servicio. Antes el segundo pedía otra llave mientras el primero iba.
    /// </summary>
    [Fact]
    public async Task Dos_estrenos_a_la_vez_mandan_un_solo_primer_paso_y_queda_la_llave_del_servicio()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync();
        await using var c = await CajaConLlaveDeAntesAsync(servicio);
        c.Cruce.DetenerElPrimerPaso = true;

        var uno = Task.Run(c.EstrenarAsync);
        var dos = Task.Run(c.EstrenarAsync);
        await Task.WhenAll(uno.ContinueWith(_ => { }), dos.ContinueWith(_ => { }));

        Assert.Equal(1, c.Cruce.Cuantas(RutasDeLaRedCifrada.LlaveNueva(c.Dto.Id)));
        Assert.Equal(1, c.Cruce.Cuantas(RutasDeLaRedCifrada.ConfirmarLlaveNueva(c.Dto.Id)));
        await EstrenadaAsync(servicio, c);
        // Uno estrenó; el otro esperó y ya no faltaba.
        Assert.Equal(1, new[] { await uno, await dos }.Count(t => t is not null));
    }

    // ── Una baja de verdad ──────────────────────────────────────────────────

    /// <summary>
    /// El dueño quitó esta PC y no hay llave pendiente: lo que pregunta al abrir va una sola vez, sin preguntar por ninguna pendiente, y
    /// lleva al alta, como siempre.
    /// </summary>
    [Fact]
    public async Task Si_quitaron_esta_pc_y_no_hay_pendiente_lo_que_pregunta_va_una_vez_y_lleva_al_alta()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync();
        await using var c = await CajaConLlaveDeAntesAsync(servicio);
        await QuitarEstaPcAsync(servicio, c);
        await using var servicios = Pantalla(c.Conexion, new ClienteCaja(c.Http, c.Conexion));
        await using var p = new PantallaSinNavegador(servicios);

        await p.AbrirAsync<PantallaCaja>([]);

        await VentaConCopia.EsperarAsync(() => p.ComponenteAsync<ConfigurarCaja>().Result is not null, "el alta");
        await p.EsperarAsync(t => t.Contains(SinAltaDelServicio), "lo que contestó la caja principal");
        Assert.All(c.Cruce.Pedidas.Where(x => x.Llave is not null).GroupBy(x => (x.Metodo, x.Ruta)), g => Assert.Single(g));
        Assert.Equal(0, c.Cruce.Cuantas(RutasDeLaRedCifrada.Equipos));
        Assert.Equal(c.Vieja, c.Conexion.Llave);
        Assert.Empty(p.Errores);
    }

    /// <summary>
    /// El dueño quitó esta PC y quedó una llave pendiente que el servicio no conoce: se pregunta por ella una vez, no se repite nada, la
    /// pendiente se queda como estaba, y lleva al alta, como siempre.
    /// </summary>
    [Fact]
    public async Task Si_quitaron_esta_pc_con_una_pendiente_que_no_conoce_se_pregunta_una_vez_y_lleva_al_alta()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync();
        await using var c = await CajaConLlaveDeAntesAsync(servicio);
        var pendiente = LlaveCaja.Nueva();
        c.Conexion.LlavePorEstrenar = pendiente;
        await QuitarEstaPcAsync(servicio, c);
        await using var servicios = Pantalla(c.Conexion, new ClienteCaja(c.Http, c.Conexion));
        await using var p = new PantallaSinNavegador(servicios);

        await p.AbrirAsync<PantallaCaja>([]);

        await VentaConCopia.EsperarAsync(() => p.ComponenteAsync<ConfigurarCaja>().Result is not null, "el alta");
        await p.EsperarAsync(t => t.Contains(SinAltaDelServicio), "lo que contestó la caja principal");
        Assert.All(c.Cruce.Pedidas.Where(x => x.Llave == c.Vieja).GroupBy(x => (x.Metodo, x.Ruta)), g => Assert.Single(g));
        Assert.Equal(1, c.Cruce.Cuantas(RutasDeLaRedCifrada.Equipos, pendiente));
        Assert.Equal(0, c.Cruce.Cuantas(RutasDeLaRedCifrada.LlaveNueva(c.Dto.Id)));
        Assert.Equal(c.Vieja, c.Conexion.Llave);
        Assert.Equal(pendiente, c.Conexion.LlavePorEstrenar);
        Assert.Empty(p.Errores);
    }

    /// <summary>
    /// El dueño quitó esta PC, quedó una llave pendiente (se guarda antes del primer paso) y la red cifrada de la caja principal no contesta:
    /// la pregunta por la pendiente no tiene respuesta. Es la única baja que no lleva al alta enseguida. Lo que pregunta termina como «no
    /// contestó», la caja sigue con su copia y lo que sube se queda en la bandeja, sin marcarse con error; la llave y la pendiente no se
    /// tocan. Cuando contesta, la pregunta recibe su 401 y lo siguiente lleva al alta, como cualquier baja.
    /// </summary>
    [Fact]
    public async Task Si_quitaron_esta_pc_con_una_pendiente_y_su_pregunta_no_contesta_no_lleva_al_alta_hasta_que_contesta()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync();
        await using var c = await CajaConLlaveDeAntesAsync(servicio);
        var (contingencia, cliente, cajero, turno) = await ConLaCopiaAsync(servicio, c);
        try
        {
            // El latido de antes intentó estrenar: la pendiente quedó guardada antes del primer paso, que no pasó.
            var pendiente = Assert.IsType<string>(c.Conexion.LlavePorEstrenar);
            var primerosPasos = c.Cruce.Cuantas(RutasDeLaRedCifrada.LlaveNueva(c.Dto.Id));
            string nombre;
            await using (var db = servicio.Base())
                nombre = await db.Usuarios.Where(u => u.Id == cajero.UsuarioId).Select(u => u.Nombre).SingleAsync();
            await QuitarEstaPcAsync(servicio, c);
            c.Cruce.PendienteSinRespuesta = true;

            // Al abrir: lo que pregunta recibe 401, la pregunta por la pendiente no contesta, y la caja sigue con su copia.
            Assert.True(contingencia.EnLinea);
            await using var servicios = Pantalla(c.Conexion, cliente, contingencia);
            await using var p = new PantallaSinNavegador(servicios);
            await p.AbrirAsync<PantallaCaja>([]);
            await SinAltaHastaAsync(p, () => HayFichas(p), "las fichas de la copia");
            // Tanto PantallaCaja como Entrada actualizan en segundo plano al abrir con la copia: esperar a que terminen todas las
            // peticiones con la llave de antes y sus preguntas por la pendiente, para que no sigan corriendo al cambiar
            // PendienteSinRespuesta ni cuenten como la subida de la bandeja.
            await VentaConCopia.EsperarAsync(() =>
                !contingencia.EnLinea
                && c.Cruce.Contestadas.Count(x => x.Llave == c.Vieja) == c.Cruce.Pedidas.Count(x => x.Llave == c.Vieja)
                && c.Cruce.Contestadas.Count(x => x.Llave == pendiente && x.Ruta == RutasDeLaRedCifrada.Equipos)
                    == c.Cruce.Contestadas.Count(x => x.Llave == c.Vieja && x.Estado == HttpStatusCode.Unauthorized),
                "las preguntas por la pendiente al abrir");
            // Cada petición que recibió el 401 antes de que la caja pasara a su copia preguntó una vez.
            var alAbrir = c.Cruce.Cuantas(RutasDeLaRedCifrada.Equipos, pendiente);
            Assert.True(alAbrir >= 1, "Al abrir no se preguntó por la pendiente.");
            Assert.False(contingencia.EnLinea);
            // Un cobro: ya sin conexión, con la copia, a la bandeja.
            await cliente.CobrarAsync(Cobro(c, turno, cajero, Guid.NewGuid()));
            Assert.Equal((1, 0), (contingencia.Pendientes, contingencia.ConError));
            // La bandeja: lo que sube recibe 401 y la pregunta no contesta. Se queda, sin error.
            await contingencia.SubirAsync();
            Assert.Equal((1, 0), (contingencia.Pendientes, contingencia.ConError));
            Assert.Null(await p.ComponenteAsync<ConfigurarCaja>());
            Assert.Equal(c.Vieja, c.Conexion.Llave);
            Assert.Equal(pendiente, c.Conexion.LlavePorEstrenar);
            Assert.Equal(alAbrir + 1, c.Cruce.Cuantas(RutasDeLaRedCifrada.Equipos, pendiente));
            Assert.Equal(primerosPasos, c.Cruce.Cuantas(RutasDeLaRedCifrada.LlaveNueva(c.Dto.Id)));

            // La red cifrada contesta: la pregunta recibe su 401. El latido sube, y lo de la bandeja queda con su error, como en cualquier
            // baja; la caja vuelve a estar en línea, y al entrar lleva al alta.
            c.Cruce.PendienteSinRespuesta = false;
            for (var latidos = 0; !contingencia.EnLinea && latidos < 10; latidos++)
                await contingencia.LatidoAsync();
            Assert.True(contingencia.EnLinea, $"La red: {contingencia.EstadoDeLaRed}");
            Assert.Equal((0, 1), (contingencia.Pendientes, contingencia.ConError));
            await EntrarConFichaAsync(p, nombre);
            await VentaConCopia.EsperarAsync(() => p.ComponenteAsync<ConfigurarCaja>().Result is not null, "el alta");
            await p.EsperarAsync(t => t.Contains(SinAltaDelServicio), "lo que contestó la caja principal");
            Assert.Equal(c.Vieja, c.Conexion.Llave);
            Assert.Equal(pendiente, c.Conexion.LlavePorEstrenar);
            Assert.Equal(primerosPasos, c.Cruce.Cuantas(RutasDeLaRedCifrada.LlaveNueva(c.Dto.Id)));
            Assert.Empty(p.Errores);
        }
        finally
        {
            contingencia.Cerrar();
        }
    }
}
