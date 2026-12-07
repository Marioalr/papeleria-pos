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

    /// <summary>Cuenta las veces que la caja preguntó por los respaldos (la espera) y la caja principal contestó, con lo que fuera.</summary>
    private sealed class Contador(HttpMessageHandler principal) : DelegatingHandler(principal)
    {
        private int _respaldos;

        public int Respaldos => Volatile.Read(ref _respaldos);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage pedido, CancellationToken cancelar)
        {
            var respuesta = await base.SendAsync(pedido, cancelar);
            if (pedido.Method == HttpMethod.Get && pedido.RequestUri!.AbsolutePath.EndsWith("/configuracion/respaldos", StringComparison.Ordinal))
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

    /// <summary>La pantalla de la caja: el dueño entra con su ficha y su PIN, va a Configuración › Respaldos y restaura el respaldo.</summary>
    private static async Task<PantallaSinNavegador> RestaurarDesdeLaPantallaAsync(PrincipalQueSeRestaura p, Caja caja)
    {
        var servicios = new ServiceCollection()
            .AddSingleton(caja.Conexion)
            .AddSingleton(caja.Cliente)
            .AddSingleton<IImpresora>(new SinImpresora())
            .AddSingleton<IJSRuntime>(new PaginaQueContesta())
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
        foreach (var cifra in PinDeSeis)
            await pantalla.OprimirAsync(await pantalla.ElementoAsync(
                e => e.Etiqueta == "button" && PantallaSinNavegador.Limpio(e.Texto) == cifra.ToString(), $"la cifra {cifra}"));
        await pantalla.EsperarAsync(t => t.Contains("Productos e inventario, sin"), "lo de antes del turno");
        await pantalla.OprimirAsync(await pantalla.BotonAsync("Productos e inventario, sin"));
        await pantalla.OprimirAsync(await pantalla.ElementoAsync(
            e => e.Etiqueta == "button" && PantallaSinNavegador.Limpio(e.Texto) == "Configuración", "el botón «Configuración»"));
        await pantalla.EsperarAsync(t => !t.Contains("Cargando…"), "lo guardado");
        await pantalla.OprimirAsync(await pantalla.ElementoAsync(
            e => e.Atributos.GetValueOrDefault("role") as string == "tab" && PantallaSinNavegador.Limpio(e.Texto) == "Respaldos", "el grupo «Respaldos»"));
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

    private static async Task<string> TextoAsync(PantallaSinNavegador pantalla) => PantallaSinNavegador.Limpio(await pantalla.TextoAsync());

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
}
