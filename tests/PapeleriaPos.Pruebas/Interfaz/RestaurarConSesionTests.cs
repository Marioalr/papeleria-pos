using System.Net.Http.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using PapeleriaPos.Impresion;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Interfaz.Componentes;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Pruebas.Servicio;
using PapeleriaPos.Servicio;

namespace PapeleriaPos.Pruebas.Interfaz;

/// <summary>
/// Restaurar un respaldo con la sesión de 2G (revisión del #365, R1 a R5). La caja principal guarda las sesiones en memoria: al reiniciarse
/// para restaurar ya no conoce ninguna, y la primera pregunta de la espera recibe 401. Antes la espera se terminaba ahí, con el mensaje de
/// una persona que no está en el respaldo. Ahora el recuadro del PIN sale y dice cuál sirve, la espera sigue sin preguntar mientras no hay
/// sesión, y con el PIN se ve cómo quedó. Aquí la caja principal se reinicia de verdad (un servidor nuevo sobre la misma base, que nunca vio
/// esa sesión), y las peticiones de la caja llevan la dirección de esta PC, para que el servicio revise la sesión.
/// </summary>
public sealed class RestaurarConSesionTests
{
    /// <summary>Como en RespaldosEnConfiguracionTests: la primera respuesta del servicio recién arrancado tarda con la suite completa.</summary>
    private static readonly TimeSpan PlazoDelReinicio = TimeSpan.FromSeconds(90);

    /// <summary>El PIN de 6 cifras del dueño (administra).</summary>
    private const string PinDeSeis = "482193";

    private sealed class NavegacionDePrueba : NavigationManager
    {
        public NavegacionDePrueba() => Initialize("http://localhost/", "http://localhost/");

        protected override void NavigateToCore(string uri, bool forceLoad)
        {
        }
    }

    /// <summary>
    /// Cuenta las veces que la caja preguntó por los respaldos (la espera) y la caja principal contestó, con lo que fuera. Con
    /// <see cref="Detenidas"/>, esas preguntas esperan a que se suelte, sin contestar.
    /// </summary>
    private sealed class Contador(HttpMessageHandler principal) : DelegatingHandler(principal)
    {
        private int _respaldos;

        public int Respaldos => Volatile.Read(ref _respaldos);

        public TaskCompletionSource? Detenidas { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage pedido, CancellationToken cancelar)
        {
            var deRespaldos = pedido.Method == HttpMethod.Get && pedido.RequestUri!.AbsolutePath.EndsWith("/configuracion/respaldos", StringComparison.Ordinal);
            if (deRespaldos && Detenidas is { } detenidas)
                await detenidas.Task.WaitAsync(cancelar);
            var respuesta = await base.SendAsync(pedido, cancelar);
            if (deRespaldos)
                Interlocked.Increment(ref _respaldos);
            return respuesta;
        }
    }

    private sealed record Caja(ClienteCaja Cliente, ConexionCaja Conexion, Contador Contador, CajaDto Datos, Guid Dueno);

    /// <summary>
    /// La caja principal en su misma PC, dada de alta ahí, con la dirección de esta PC (como PinParaSeguirTests). El dueño ya tiene su PIN de
    /// 6 cifras; el respaldo se hace después del alta, y antes o después de ponerle ese PIN.
    /// </summary>
    private static async Task<Caja> PrepararAsync(PrincipalQueSeRestaura p, bool respaldoConPinDeSeis = true)
    {
        var http = p.Arrancar(s => s.PonerDirecciones());
        var caja = (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single();
        var contador = new Contador(p.ParaLasCajas);
        var local = new HttpClient(contador, disposeHandler: false) { BaseAddress = new Uri("http://localhost:5080/") };
        local.DefaultRequestHeaders.Add(PorDondeLlega.Encabezado, "127.0.0.1");
        Guid dueno;
        await using (var db = p.Servicio.Base())
            dueno = await db.Usuarios.Where(u => u.NombreUsuario == "dueno").Select(u => u.Id).SingleAsync();

        async Task PonerElPinDeSeisAsync()
        {
            await using var db = p.Servicio.Base();
            (await db.Usuarios.SingleAsync(u => u.Id == dueno)).EstablecerPin(PinDeSeis);
            await db.SaveChangesAsync();
        }
        async Task<string> AltaAsync()
        {
            var alta = await local.PostAsJsonAsync("api/alta?tipo=caja",
                new SolicitudAltaCaja("dueno", respaldoConPinDeSeis ? PinDeSeis : "3333", caja.SucursalId, caja.Id, null, null, "PC-PRINCIPAL"));
            Assert.True(alta.IsSuccessStatusCode, await alta.Content.ReadAsStringAsync());
            return (await alta.Content.ReadFromJsonAsync<AltaCajaDto>())!.Llave;
        }

        if (respaldoConPinDeSeis)
            await PonerElPinDeSeisAsync();
        var llave = await AltaAsync();
        p.Respaldar(RestaurarRespaldoTests.Hace(30), "ahora-1010");
        if (!respaldoConPinDeSeis)
            await PonerElPinDeSeisAsync();
        var conexion = new ConexionCaja { Servicio = new Uri("http://localhost:5080/"), CajaId = caja.Id, Llave = llave };
        return new Caja(new ClienteCaja(local, conexion), conexion, contador, caja, dueno);
    }

    /// <summary>
    /// Revisión del #365, P1: el respaldo es de antes del cambio de llaves. Al arrancar con él, con la transición ya cerrada, la caja principal
    /// quita las llaves de antes, también la de su propia caja (CierreDeLaRed; lo prueba TransicionDeLaRedTests): su ventana ya no está dada
    /// de alta. Aquí el respaldo ya trae la caja principal sin equipo, como la deja ese arranque, y el PIN de 4 cifras de ese día; la ventana
    /// tiene la llave de después, y la base de ahora, el PIN de 6.
    /// </summary>
    private static async Task<Caja> PrepararSinLaPrincipalAsync(PrincipalQueSeRestaura p, bool pideAlta)
    {
        var http = p.Arrancar(s => s.PonerDirecciones());
        var datos = (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single();
        var contador = new Contador(p.ParaLasCajas);
        var local = new HttpClient(contador, disposeHandler: false) { BaseAddress = new Uri("http://localhost:5080/") };
        local.DefaultRequestHeaders.Add(PorDondeLlega.Encabezado, "127.0.0.1");
        Guid dueno;
        await using (var db = p.Servicio.Base())
            dueno = await db.Usuarios.Where(u => u.NombreUsuario == "dueno").Select(u => u.Id).SingleAsync();
        var alta = await local.PostAsJsonAsync("api/alta?tipo=caja", new SolicitudAltaCaja("dueno", "3333", datos.SucursalId, datos.Id, null, null, "PC-PRINCIPAL"));
        Assert.True(alta.IsSuccessStatusCode, await alta.Content.ReadAsStringAsync());
        var llave = (await alta.Content.ReadFromJsonAsync<AltaCajaDto>())!.Llave;
        string? huella, equipo;
        DateTime? altaUtc;
        await using (var db = p.Servicio.Base())
        {
            var principal = await db.Cajas.SingleAsync(c => c.Id == datos.Id);
            (huella, equipo, altaUtc) = (principal.LlaveHuella, principal.Equipo, principal.AltaUtc);
            principal.QuitarEquipo();
            await db.SaveChangesAsync();
        }
        p.Respaldar(RestaurarRespaldoTests.Hace(30), "ahora-1010");
        await using (var db = p.Servicio.Base())
        {
            await db.Cajas.Where(c => c.Id == datos.Id).ExecuteUpdateAsync(u => u
                .SetProperty(c => c.LlaveHuella, huella).SetProperty(c => c.Equipo, equipo).SetProperty(c => c.AltaUtc, altaUtc));
            (await db.Usuarios.SingleAsync(u => u.Id == dueno)).EstablecerPin(PinDeSeis);
            await db.SaveChangesAsync();
        }
        var conexion = new ConexionCaja { Servicio = new Uri("http://localhost:5080/"), CajaId = datos.Id, Llave = llave, PideAlta = pideAlta };
        return new Caja(new ClienteCaja(local, conexion), conexion, contador, datos, dueno);
    }

    /// <summary>Las cifras del PIN en el teclado de las fichas, una por una.</summary>
    private static async Task TeclearEnLasFichasAsync(PantallaSinNavegador pantalla, string pin)
    {
        foreach (var cifra in pin)
            await pantalla.OprimirAsync(await pantalla.ElementoAsync(
                e => e.Etiqueta == "button" && PantallaSinNavegador.Limpio(e.Texto) == cifra.ToString(), $"la cifra {cifra}"));
    }

    /// <summary>La pantalla de la caja: el dueño entra con su ficha y su PIN, va a Configuración › Respaldos y restaura el respaldo.</summary>
    private static async Task<PantallaSinNavegador> RestaurarDesdeLaPantallaAsync(PrincipalQueSeRestaura p, Caja caja, PaginaQueContesta? pagina = null)
    {
        var servicios = new ServiceCollection()
            .AddSingleton(caja.Conexion)
            .AddSingleton(caja.Cliente)
            .AddSingleton<IImpresora>(new SinImpresora())
            .AddSingleton<IJSRuntime>(pagina ?? new PaginaQueContesta())
            .AddScoped<ModuloCaja>()
            .AddSingleton(new RendimientoCaja())
            .AddSingleton(new InstalacionDeLaCaja(null))
            .AddSingleton<NavigationManager>(new NavegacionDePrueba())
            .BuildServiceProvider();
        var pantalla = new PantallaSinNavegador(servicios);
        await pantalla.AbrirAsync<PantallaCaja>([]);
        string nombre;
        await using (var db = p.Servicio.Base())
            nombre = await db.Usuarios.Where(u => u.Id == caja.Dueno).Select(u => u.Nombre).SingleAsync();
        await VentaConCopia.EsperarAsync(() => pantalla.LeerAsync().Result.Elementos.Any(e => e.Clase?.Contains("ficha-entrada") == true), "las fichas");
        await pantalla.OprimirAsync(await pantalla.ElementoAsync(e => e.Clase?.Contains("ficha-entrada") == true && e.Texto.Contains(nombre), "su ficha"));
        await TeclearEnLasFichasAsync(pantalla, PinDeSeis);
        await IrARespaldosAsync(pantalla);
        await pantalla.OprimirAsync(await pantalla.PorIdAsync("aj-restaurar"));
        await pantalla.EsperarAsync(t => t.Contains("Restaurar este"), "la lista de los respaldos");
        await pantalla.OprimirAsync(await pantalla.PorIdAsync("restaurar-0"));
        await pantalla.EsperarAsync(t => t.Contains("Tu PIN"), "la advertencia");
        await pantalla.EscribirAsync("restaurar-pin", PinDeSeis);
        await pantalla.OprimirAsync(await pantalla.PorIdAsync("restaurar-si"));
        await pantalla.EsperarAsync(t => t.Contains("La caja principal se está reiniciando"), "el reinicio");
        await p.Reinicio.Pedido.WaitAsync(PlazoDelReinicio);
        return pantalla;
    }

    /// <summary>Desde lo de antes del turno: «Productos e inventario, sin vender», Configuración y su grupo «Respaldos».</summary>
    private static async Task IrARespaldosAsync(PantallaSinNavegador pantalla)
    {
        await pantalla.EsperarAsync(t => t.Contains("Productos e inventario, sin"), "lo de antes del turno");
        await pantalla.OprimirAsync(await pantalla.BotonAsync("Productos e inventario, sin"));
        await pantalla.OprimirAsync(await pantalla.ElementoAsync(
            e => e.Etiqueta == "button" && PantallaSinNavegador.Limpio(e.Texto) == "Configuración", "el botón «Configuración»"));
        await pantalla.EsperarAsync(t => !t.Contains("Cargando…"), "lo guardado");
        await pantalla.OprimirAsync(await pantalla.ElementoAsync(
            e => e.Atributos.GetValueOrDefault("role") as string == "tab" && PantallaSinNavegador.Limpio(e.Texto) == "Respaldos", "el grupo «Respaldos»"));
    }

    private static async Task<string> TextoAsync(PantallaSinNavegador pantalla) => PantallaSinNavegador.Limpio(await pantalla.TextoAsync());

    /// <summary>La línea del recuadro después de restaurar, la de siempre (R1).</summary>
    private const string LineaDeRestaurar = "Se restauró un respaldo: tu PIN es el que tenías el día de ese respaldo. Si no lo acepta, o tu usuario se dio de alta "
        + "después, oprime «Salir» y entra con otra persona. Cómo quedó la restauración se ve en Configuración › Respaldos al volver.";

    /// <summary>Lo que contesta la caja principal a una llave que no conoce (SeguridadCajas), y lo que dicen las fichas en el navegador.</summary>
    private const string SinAltaDelServicio = "Esta PC no está dada de alta como caja: el dueño la da de alta con su PIN.";

    private static async Task<bool> HayAsync(PantallaSinNavegador pantalla, string id) => (await pantalla.LeerAsync()).Elementos.Any(e => e.Id == id);

    /// <summary>
    /// R5 (a), R1 y R4: la caja principal vuelve sin la sesión. Sale el recuadro del PIN, que dice cuál PIN sirve y qué hacer si no; la
    /// espera sigue, sin «tarda demasiado» ni «no contestó», y no vuelve a preguntar mientras no hay sesión. Con el PIN, la siguiente
    /// pregunta trae cómo quedó.
    /// </summary>
    [Fact]
    public async Task Al_volver_sin_la_sesion_la_espera_sigue_y_con_el_pin_se_ve_como_quedo()
    {
        await using var p = await PrincipalQueSeRestaura.CrearAsync();
        var caja = await PrepararAsync(p);
        await using var pantalla = await RestaurarDesdeLaPantallaAsync(p, caja);
        var restaurar = (await pantalla.ComponenteAsync<RestaurarRespaldo>())!;
        await pantalla.Dispatcher.InvokeAsync(() => restaurar.TardaDemasiado = TimeSpan.Zero);

        // Mientras no vuelve, con el plazo en cero, ya «tarda demasiado»: lo que sigue no es porque no haya pasado el plazo.
        await p.DetenerAsync();
        await pantalla.EsperarAsync(t => t.Contains("No ha vuelto en"), "que tarda demasiado");
        var antes = caja.Contador.Respaldos;
        p.Arrancar(s => s.PonerDirecciones());

        await pantalla.EsperarAsync(t => t.Contains("Pon tu PIN para seguir"), "el PIN para seguir", PlazoDelReinicio);
        // En el recuadro mismo, que tapa lo de abajo.
        Assert.Contains("Se restauró un respaldo: tu PIN es el que tenías el día de ese respaldo. Si no lo acepta, o tu usuario se dio de alta "
            + "después, oprime «Salir» y entra con otra persona. Cómo quedó la restauración se ve en Configuración › Respaldos al volver.",
            PantallaSinNavegador.Limpio((await pantalla.PorIdAsync("pin-quien")).Texto));
        var texto = await TextoAsync(pantalla);
        Assert.Contains("La caja principal ya volvió y pide tu PIN: con él, aquí se ve cómo quedó.", texto);
        Assert.DoesNotContain("no contestó cómo quedó", texto);
        Assert.DoesNotContain("No ha vuelto en", texto);
        Assert.Equal(antes + 1, caja.Contador.Respaldos);
        Assert.True(caja.Cliente.EsperandoRestauracion);

        // Sin sesión no vuelve a preguntar, y la espera no se termina.
        await Task.Delay(RestaurarRespaldo.EntrePreguntas * 3);
        Assert.Equal(antes + 1, caja.Contador.Respaldos);
        texto = await TextoAsync(pantalla);
        Assert.Contains("La caja principal ya volvió y pide tu PIN", texto);
        Assert.DoesNotContain("no contestó cómo quedó", texto);

        // Con el PIN (el del respaldo), el recuadro se va y la siguiente pregunta trae cómo quedó.
        await pantalla.EscribirAsync("pin-quien-1", PinDeSeis);
        await pantalla.TeclaAsync("pin-quien-1", "Enter");
        await pantalla.EsperarAsync(t => t.Contains("Se restauró el respaldo del"), "la restauración hecha", PlazoDelReinicio);
        texto = await TextoAsync(pantalla);
        Assert.DoesNotContain("Pon tu PIN para seguir", texto);
        Assert.DoesNotContain("no contestó cómo quedó", texto);
        Assert.False(caja.Cliente.EsperandoRestauracion);
        Assert.Empty(pantalla.Errores);
    }

    /// <summary>
    /// R3: el respaldo es de cuando el dueño tenía su PIN corto. Con él entra, y «Pon tu PIN nuevo» reemplaza la Administración (y su
    /// espera). Al guardarlo, la caja vuelve a Configuración › Respaldos, donde se ve cómo quedó.
    /// </summary>
    [Fact]
    public async Task Con_el_pin_corto_del_respaldo_pone_el_nuevo_y_vuelve_a_respaldos_donde_se_ve_como_quedo()
    {
        await using var p = await PrincipalQueSeRestaura.CrearAsync();
        var caja = await PrepararAsync(p, respaldoConPinDeSeis: false);
        await using var pantalla = await RestaurarDesdeLaPantallaAsync(p, caja);
        await p.DetenerAsync();
        p.Arrancar(s => s.PonerDirecciones());
        await pantalla.EsperarAsync(t => t.Contains("Pon tu PIN para seguir"), "el PIN para seguir", PlazoDelReinicio);
        Assert.Contains("Se restauró un respaldo: tu PIN es el que tenías el día de ese respaldo.",
            PantallaSinNavegador.Limpio((await pantalla.PorIdAsync("pin-quien")).Texto));

        // El del respaldo es el de 4 cifras: entra, y le pide el nuevo antes de nada.
        await pantalla.EscribirAsync("pin-quien-1", "3333");
        await pantalla.TeclaAsync("pin-quien-1", "Enter");
        await pantalla.EsperarAsync(t => t.Contains("Pon tu PIN nuevo"), "el PIN nuevo");
        Assert.Null(await pantalla.ComponenteAsync<RestaurarRespaldo>());
        Assert.Contains("Al guardarlo vuelves a Configuración › Respaldos, donde se ve cómo quedó la restauración.",
            PantallaSinNavegador.Limpio((await pantalla.PorIdAsync("pin-quien")).Texto));

        await pantalla.EscribirAsync("pin-quien-1", PinDeSeis);
        await pantalla.EscribirAsync("pin-quien-2", PinDeSeis);
        await pantalla.TeclaAsync("pin-quien-2", "Enter");
        await pantalla.EsperarAsync(t => t.Contains("Se restauró el respaldo del"), "la restauración hecha en Respaldos", PlazoDelReinicio);
        var texto = await TextoAsync(pantalla);
        Assert.DoesNotContain("Pon tu PIN", texto);
        Assert.Contains("Último respaldo", texto);
        Assert.Equal("true", (await pantalla.ElementoAsync(
            e => e.Atributos.GetValueOrDefault("role") as string == "tab" && PantallaSinNavegador.Limpio(e.Texto) == "Respaldos", "el grupo «Respaldos»"))
            .Atributos.GetValueOrDefault("aria-selected")?.ToString());
        Assert.False(caja.Cliente.EsperandoRestauracion);
        Assert.Empty(pantalla.Errores);
    }

    /// <summary>R4: «Salir» en el recuadro termina la espera limpio: a las fichas, sin la espera ni la marca, y sin más preguntas.</summary>
    [Fact]
    public async Task Salir_en_el_recuadro_termina_la_espera()
    {
        await using var p = await PrincipalQueSeRestaura.CrearAsync();
        var caja = await PrepararAsync(p);
        await using var pantalla = await RestaurarDesdeLaPantallaAsync(p, caja);
        await p.DetenerAsync();
        p.Arrancar(s => s.PonerDirecciones());
        await pantalla.EsperarAsync(t => t.Contains("Pon tu PIN para seguir"), "el PIN para seguir", PlazoDelReinicio);

        await pantalla.OprimirAsync(await pantalla.PorIdAsync("pin-quien-salir"));
        await VentaConCopia.EsperarAsync(() => pantalla.LeerAsync().Result.Elementos.Any(e => e.Clase?.Contains("ficha-entrada") == true), "las fichas");
        Assert.Null(await pantalla.ComponenteAsync<RestaurarRespaldo>());
        Assert.False(caja.Cliente.EsperandoRestauracion);
        var preguntas = caja.Contador.Respaldos;
        await Task.Delay(RestaurarRespaldo.EntrePreguntas * 3);
        Assert.Equal(preguntas, caja.Contador.Respaldos);
        Assert.DoesNotContain("Pon tu PIN para seguir", await TextoAsync(pantalla));
        Assert.Empty(pantalla.Errores);
    }

    /// <summary>
    /// Revisión del #365, N2: con el PIN ya aceptado, la marca de restaurar no se queda aunque la siguiente pregunta de la espera no haya
    /// contestado. Aquí esa pregunta se detiene y, en ese momento, se cierra la Configuración (Esc): la marca se va con ella, y un «Pon tu PIN
    /// para seguir» de después ya no hablaría de restaurar.
    /// </summary>
    [Fact]
    public async Task Con_el_pin_aceptado_cerrar_la_configuracion_quita_la_marca_de_restaurar()
    {
        await using var p = await PrincipalQueSeRestaura.CrearAsync();
        var caja = await PrepararAsync(p);
        await using var pantalla = await RestaurarDesdeLaPantallaAsync(p, caja);
        await p.DetenerAsync();
        p.Arrancar(s => s.PonerDirecciones());
        await pantalla.EsperarAsync(t => t.Contains("Pon tu PIN para seguir"), "el PIN para seguir", PlazoDelReinicio);

        var detenidas = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        caja.Contador.Detenidas = detenidas;
        var contestadas = caja.Contador.Respaldos;
        try
        {
            await pantalla.EscribirAsync("pin-quien-1", PinDeSeis);
            await pantalla.TeclaAsync("pin-quien-1", "Enter");
            await pantalla.EsperarAsync(t => !t.Contains("Pon tu PIN para seguir"), "que se quite el recuadro");
            Assert.True(caja.Cliente.EsperandoRestauracion);

            var administracion = (await pantalla.ComponenteAsync<Administracion>())!;
            await pantalla.Dispatcher.InvokeAsync(() => administracion.Tecla("Escape", null));
            Assert.Null(await pantalla.ComponenteAsync<RestaurarRespaldo>());
            Assert.Equal(contestadas, caja.Contador.Respaldos);
            Assert.False(caja.Cliente.EsperandoRestauracion);
            Assert.Empty(pantalla.Errores);
        }
        finally
        {
            caja.Contador.Detenidas = null;
            detenidas.TrySetResult();
        }
    }

    /// <summary>
    /// R5 (b): una caja de otra PC, por TLS, dada de alta después del respaldo. Al volver, la caja principal no conoce su llave (401
    /// <c>caja-sin-alta</c>, antes de revisar la sesión): la espera termina como antes, con lo que hay que hacer, y no pide el PIN. En la
    /// ventana de la caja principal no pasa: desde esta PC, la ruta de los respaldos no pide la llave (la usa juntar-datos-piloto.ps1), y lo
    /// que contesta es el 401 de la sesión.
    /// </summary>
    [Fact]
    public async Task Si_el_respaldo_no_conoce_esta_caja_la_espera_termina_como_antes()
    {
        await using var p = await PrincipalQueSeRestaura.CrearAsync();
        var http = p.Arrancar(s => s.PonerDirecciones());
        var principal = (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single();
        Guid dueno;
        await using (var db = p.Servicio.Base())
        {
            var usuario = await db.Usuarios.SingleAsync(u => u.NombreUsuario == "dueno");
            usuario.EstablecerPin(PinDeSeis);
            await db.SaveChangesAsync();
            dueno = usuario.Id;
        }
        p.Respaldar(RestaurarRespaldoTests.Hace(30), "ahora-1010");
        var respuesta = await http.PostAsJsonAsync("api/alta?tipo=caja",
            new SolicitudAltaCaja("dueno", PinDeSeis, principal.SucursalId, null, "Caja N", "N", "PC-N"));
        Assert.True(respuesta.IsSuccessStatusCode, await respuesta.Content.ReadAsStringAsync());
        var alta = (await respuesta.Content.ReadFromJsonAsync<AltaCajaDto>())!;
        var red = new HttpClient(new Contador(p.ParaLasCajas), disposeHandler: false) { BaseAddress = new Uri("https://192.168.1.10:5082/") };
        red.DefaultRequestHeaders.Add(PorDondeLlega.Encabezado, PorDondeLlega.OtraPc);
        var conexion = new ConexionCaja { Servicio = red.BaseAddress, CajaId = alta.Caja.Id, Llave = alta.Llave };
        var cliente = new ClienteCaja(red, conexion);
        var sesion = await cliente.EntrarAsync(alta.Caja.Id, dueno, PinDeSeis);
        var perdidas = new List<string>();
        cliente.Sesion.SePerdio += perdidas.Add;
        await using var servicios = new ServiceCollection()
            .AddSingleton(conexion)
            .AddSingleton(cliente)
            .AddSingleton<IImpresora>(new SinImpresora())
            .AddSingleton<IJSRuntime>(new PaginaQueContesta())
            .AddScoped<ModuloCaja>()
            .AddSingleton(new RendimientoCaja())
            .BuildServiceProvider();
        await using var pantalla = new PantallaSinNavegador(servicios);
        await pantalla.AbrirAsync<Configuracion>(new()
        {
            [nameof(Configuracion.Caja)] = alta.Caja,
            [nameof(Configuracion.Sesion)] = sesion,
            [nameof(Configuracion.GrupoInicial)] = Configuracion.GrupoRespaldos,
            [nameof(Configuracion.AlCambiar)] = new EventCallback(null, (Action)(() => { })),
            [nameof(Configuracion.AlNoGuardar)] = new EventCallback<string>(null, (Action<string>)(_ => { })),
        });
        await pantalla.EsperarAsync(t => t.Contains("Elegir respaldo…"), "Respaldos");
        await pantalla.OprimirAsync(await pantalla.PorIdAsync("aj-restaurar"));
        await pantalla.EsperarAsync(t => t.Contains("Restaurar este"), "la lista de los respaldos");
        await pantalla.OprimirAsync(await pantalla.PorIdAsync("restaurar-0"));
        await pantalla.EsperarAsync(t => t.Contains("Tu PIN"), "la advertencia");
        await pantalla.EscribirAsync("restaurar-pin", PinDeSeis);
        await pantalla.OprimirAsync(await pantalla.PorIdAsync("restaurar-si"));
        await pantalla.EsperarAsync(t => t.Contains("La caja principal se está reiniciando"), "el reinicio");
        await p.Reinicio.Pedido.WaitAsync(PlazoDelReinicio);

        await p.DetenerAsync();
        p.Arrancar(s => s.PonerDirecciones());
        await pantalla.EsperarAsync(t => t.Contains("La caja principal ya volvió, pero no contestó cómo quedó la restauración:"), "que ya volvió",
            PlazoDelReinicio);
        Assert.Contains("no reconoce esta caja. Si el respaldo es de antes de que se diera de alta esta caja, hay que darla de alta otra vez",
            await TextoAsync(pantalla));
        Assert.Empty(perdidas);
        Assert.False(cliente.EsperandoRestauracion);
        Assert.Empty(pantalla.Errores);
    }

    /// <summary>Lo que dice el recuadro cuando la caja principal no conoce esta PC, después de restaurar (revisión del #365, P1).</summary>
    private const string SinAltaTrasRestaurar = "Esta PC no está en ese respaldo: oprime «Salir» y la caja te lleva a darla de alta, con el PIN que "
        + "tenías ese día. Después, cómo quedó la restauración se ve en Configuración › Respaldos.";

    /// <summary>
    /// P1, de punta a punta: el respaldo no tiene esta PC (<see cref="PrepararSinLaPrincipalAsync"/>). La caja principal se reinicia con él y
    /// sale el recuadro, como en cualquier restauración. Con el PIN de ese día, la caja principal contesta <c>caja-sin-alta</c>: el recuadro
    /// no salta solo (hay alguien en la caja), dice qué pasó y deja solo «Salir», con el cursor ahí. «Salir» hace lo de siempre (la sesión,
    /// la espera y su marca) y las fichas, sin nadie, llevan solas a «Dar de alta esta PC como caja». El alta se hace desde esta misma PC con
    /// el usuario y el PIN de ese día; luego las fichas, el mismo PIN, «Pon tu PIN nuevo» y la caja sirve otra vez. Cómo quedó la
    /// restauración se ve en Configuración › Respaldos.
    /// </summary>
    [Fact]
    public async Task Si_el_respaldo_no_tiene_esta_pc_salir_lleva_al_alta_y_con_el_pin_de_ese_dia_la_caja_vuelve_a_servir()
    {
        await using var p = await PrincipalQueSeRestaura.CrearAsync();
        var caja = await PrepararSinLaPrincipalAsync(p, pideAlta: true);
        var llaveDeAntes = caja.Conexion.Llave;
        var pagina = new PaginaQueContesta();
        await using var pantalla = await RestaurarDesdeLaPantallaAsync(p, caja, pagina);
        await p.DetenerAsync();
        p.Arrancar(s => s.PonerDirecciones());
        await pantalla.EsperarAsync(t => t.Contains("Pon tu PIN para seguir"), "el PIN para seguir", PlazoDelReinicio);
        Assert.Contains(LineaDeRestaurar, PantallaSinNavegador.Limpio((await pantalla.PorIdAsync("pin-quien")).Texto));

        // El PIN de ese día: la caja principal no conoce esta PC. El recuadro se queda encima de lo que había, con lo que pasó y «Salir».
        await pantalla.EscribirAsync("pin-quien-1", "3333");
        await pantalla.TeclaAsync("pin-quien-1", "Enter");
        await pantalla.EsperarAsync(t => t.Contains("Esta PC no está en ese respaldo"), "lo que pasó, en el recuadro");
        var recuadro = PantallaSinNavegador.Limpio((await pantalla.PorIdAsync("pin-quien")).Texto);
        Assert.Contains(SinAltaTrasRestaurar, recuadro);
        Assert.DoesNotContain("Si no lo acepta", recuadro);
        Assert.DoesNotContain(SinAltaDelServicio, recuadro);
        // Sin el PIN ni «Seguir», que ya no servirían: solo «Salir».
        Assert.False(await HayAsync(pantalla, "pin-quien-1"));
        Assert.EndsWith(SinAltaTrasRestaurar + " Salir", recuadro);
        Assert.DoesNotContain((await pantalla.LeerAsync()).Elementos, e => e.Etiqueta == "button" && PantallaSinNavegador.Limpio(e.Texto) == "Seguir");
        Assert.Equal("#pin-quien-salir", pagina.Llamadas.LastOrDefault(l => l.Funcion == "enfocar").Argumentos?.FirstOrDefault()?.ToString());
        Assert.Contains("La caja principal ya volvió y pide tu PIN", await TextoAsync(pantalla));
        Assert.True(caja.Cliente.EsperandoRestauracion);
        Assert.DoesNotContain("Dar de alta esta PC como caja", await TextoAsync(pantalla));

        // «Salir»: lo de siempre, y las fichas, sin nadie en la caja, llevan solas al alta. No se puede volver sin darla de alta.
        await pantalla.OprimirAsync(await pantalla.PorIdAsync("pin-quien-salir"));
        await pantalla.EsperarAsync(t => t.Contains("Dar de alta esta PC como caja"), "el alta");
        var texto = await TextoAsync(pantalla);
        Assert.Contains(SinAltaDelServicio, texto);
        Assert.Contains("¿Dónde está la caja principal? En esta misma PC es «localhost»", texto);
        Assert.DoesNotContain("Volver sin dar de alta", texto);
        Assert.DoesNotContain("Pon tu PIN", texto);
        Assert.Null(await pantalla.ComponenteAsync<RestaurarRespaldo>());
        Assert.False(caja.Cliente.EsperandoRestauracion);
        Assert.Null(caja.Cliente.QuienEntro);
        Assert.Null(caja.Cliente.Sesion.Texto);

        // El alta, desde esta misma PC, con el usuario y el PIN de ese día: vuelve a ser la caja principal.
        Assert.Equal("localhost", (await pantalla.PorIdAsync("direccion")).Valor);
        await pantalla.OprimirAsync(await pantalla.BotonAsync("Conectar"));
        await pantalla.EsperarAsync(t => t.Contains("Lo autoriza quien tiene"), "el usuario y el PIN");
        await pantalla.EscribirAsync("alta-usuario", "dueno");
        await pantalla.EscribirAsync("alta-pin", "3333");
        await pantalla.TeclaAsync("alta-pin", "Enter");
        await pantalla.EsperarAsync(t => t.Contains("¿Qué caja es esta PC"), "la lista de cajas");
        Assert.Contains($"{caja.Datos.Nombre} (la principal, sin letra)", await TextoAsync(pantalla));
        await pantalla.OprimirAsync(await pantalla.BotonAsync("Dar de alta"));
        await VentaConCopia.EsperarAsync(() => pantalla.LeerAsync().Result.Elementos.Any(e => e.Clase?.Contains("ficha-entrada") == true), "las fichas");
        Assert.Equal(caja.Datos.Id, caja.Conexion.CajaId);
        Assert.NotEqual(llaveDeAntes, caja.Conexion.Llave);
        await using (var db = p.Servicio.Base())
            Assert.True((await db.Cajas.AsNoTracking().SingleAsync(c => c.Id == caja.Datos.Id)).TieneEquipo);

        // Las fichas, el PIN de ese día y «Pon tu PIN nuevo»: la caja sirve otra vez.
        string nombre;
        await using (var db = p.Servicio.Base())
            nombre = await db.Usuarios.Where(u => u.Id == caja.Dueno).Select(u => u.Nombre).SingleAsync();
        await pantalla.OprimirAsync(await pantalla.ElementoAsync(e => e.Clase?.Contains("ficha-entrada") == true && e.Texto.Contains(nombre), "su ficha"));
        await TeclearEnLasFichasAsync(pantalla, "3333");
        await pantalla.OprimirAsync(await pantalla.ElementoAsync(e => e.Etiqueta == "button" && PantallaSinNavegador.Limpio(e.Texto) == "Entrar", "«Entrar»"));
        await pantalla.EsperarAsync(t => t.Contains("Pon tu PIN nuevo"), "el PIN nuevo");
        await pantalla.EscribirAsync("pin-quien-1", PinDeSeis);
        await pantalla.EscribirAsync("pin-quien-2", PinDeSeis);
        await pantalla.TeclaAsync("pin-quien-2", "Enter");

        // Y cómo quedó la restauración, en Configuración › Respaldos.
        await IrARespaldosAsync(pantalla);
        await pantalla.EsperarAsync(t => t.Contains("Se restauró el respaldo del"), "cómo quedó la restauración");
        Assert.Equal(caja.Dueno, caja.Cliente.QuienEntro);
        Assert.Empty(pantalla.Errores);
    }

    /// <summary>
    /// P1 (G2): en una ventana que no se da de alta (el navegador), lo de hoy: el recuadro dice lo que contesta la caja principal y deja el
    /// PIN; las fichas, el mismo mensaje con «Reintentar», y no lleva al alta.
    /// </summary>
    [Fact]
    public async Task Si_la_ventana_no_da_de_alta_se_quedan_el_mensaje_y_reintentar()
    {
        await using var p = await PrincipalQueSeRestaura.CrearAsync();
        var caja = await PrepararSinLaPrincipalAsync(p, pideAlta: false);
        await using var pantalla = await RestaurarDesdeLaPantallaAsync(p, caja);
        await p.DetenerAsync();
        p.Arrancar(s => s.PonerDirecciones());
        await pantalla.EsperarAsync(t => t.Contains("Pon tu PIN para seguir"), "el PIN para seguir", PlazoDelReinicio);

        await pantalla.EscribirAsync("pin-quien-1", "3333");
        await pantalla.TeclaAsync("pin-quien-1", "Enter");
        await pantalla.EsperarAsync(t => t.Contains(SinAltaDelServicio), "lo que contestó");
        var recuadro = PantallaSinNavegador.Limpio((await pantalla.PorIdAsync("pin-quien")).Texto);
        Assert.Contains(LineaDeRestaurar, recuadro);
        Assert.DoesNotContain("Esta PC no está en ese respaldo", recuadro);
        Assert.True(await HayAsync(pantalla, "pin-quien-1"));

        await pantalla.OprimirAsync(await pantalla.PorIdAsync("pin-quien-salir"));
        await pantalla.EsperarAsync(t => t.Contains("Reintentar"), "las fichas con «Reintentar»");
        Assert.Contains(SinAltaDelServicio, await TextoAsync(pantalla));
        await pantalla.OprimirAsync(await pantalla.BotonAsync("Reintentar"));
        var texto = await TextoAsync(pantalla);
        Assert.Contains($"{SinAltaDelServicio} Reintentar", texto);
        Assert.DoesNotContain("Dar de alta esta PC como caja", texto);
        Assert.Empty(pantalla.Errores);
    }
}
