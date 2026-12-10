using System.Net.Http.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.JSInterop;
using PapeleriaPos.Impresion;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Interfaz.Componentes;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Pruebas.Servicio;
using PapeleriaPos.Servicio;

namespace PapeleriaPos.Pruebas.Interfaz;

/// <summary>
/// «Pon tu PIN para seguir» (auditoría 2, 2G; revisión C1 del #365): la caja principal ya no reconoce la sesión de quien está vendiendo (se
/// reinició, se le cambió el PIN). Lo levanta lo que hace la persona, no una lectura de fondo; sale encima del ticket, que sigue como
/// estaba; un PIN malo lo dice y con el bueno se sigue. Que ninguna tecla llegue a lo de abajo, que lo que teclea el lector en el PIN no se
/// mande y que el lector por puerto no escriba en ningún lado es de caja.js (pinAbierto): eso lo prueba CajaJsTests (el apartado del PIN
/// de prueba-caja.mjs), no aquí.
/// </summary>
public sealed class PinParaSeguirTests : IDisposable
{
    private readonly string _baseLocal = Path.Combine(Path.GetTempPath(), $"caja-pin-para-seguir-{Guid.NewGuid():N}.db");

    /// <summary>Los respaldos de «Respaldar ahora», en la prueba que los hace.</summary>
    private readonly string _respaldos = Path.Combine(Path.GetTempPath(), $"respaldos-pin-para-seguir-{Guid.NewGuid():N}");

    public void Dispose()
    {
        ArchivosDePrueba.BorrarBase(_baseLocal);
        ArchivosDePrueba.BorrarCarpeta(_respaldos);
    }

    private sealed class NavegacionDePrueba : NavigationManager
    {
        public NavegacionDePrueba() => Initialize("http://localhost/", "http://localhost/");

        protected override void NavigateToCore(string uri, bool forceLoad)
        {
        }
    }

    private static async Task<Guid> IdAsync(ServicioDePrueba servicio, string usuario)
    {
        await using var db = servicio.Base();
        return await db.Usuarios.Where(u => u.NombreUsuario == usuario).Select(u => u.Id).SingleAsync();
    }

    /// <summary>
    /// La caja principal en su misma PC, dada de alta ahí (su ventana habla con su servicio por localhost, con su llave): con dirección, para
    /// que el servicio revise la sesión (sin ella, en las pruebas, una llamada es del mismo proceso). Es otro servidor sobre la misma base,
    /// con sus sesiones.
    /// </summary>
    private static async Task<(WebApplicationFactory<Program> Red, CajaDto Caja, ConexionCaja Conexion, string Llave)> PrincipalAsync(ServicioDePrueba servicio)
    {
        var red = servicio.ConDirecciones();
        var caja = (await red.DesdeEstaPc().GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.First(c => c.Serie == "");
        var alta = await red.DesdeEstaPc().PostAsJsonAsync("api/alta?tipo=caja",
            new SolicitudAltaCaja("dueno", "3333", caja.SucursalId, caja.Id, null, null, "PC-PRINCIPAL"));
        Assert.True(alta.IsSuccessStatusCode, await alta.Content.ReadAsStringAsync());
        var llave = (await alta.Content.ReadFromJsonAsync<AltaCajaDto>())!.Llave;
        return (red, caja, new ConexionCaja { Servicio = new Uri("http://localhost:5080/"), CajaId = caja.Id, Llave = llave }, llave);
    }

    /// <summary>
    /// El «!» y el recordatorio del corte cada tanto, lo que cuentan los demás en un conteo, cómo va el central: con la sesión cerrada, una
    /// lectura de fondo falla sin pedir el PIN (no lo levanta a media captura) y la sesión se queda para lo siguiente; lo que hace la
    /// persona, sí lo pide.
    /// </summary>
    [Fact]
    public async Task Una_lectura_de_fondo_con_la_sesion_cerrada_no_pide_el_pin_y_lo_que_hace_la_persona_si()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync();
        var (red, caja, conexion, _) = await PrincipalAsync(servicio);
        var cliente = new ClienteCaja(red.DesdeEstaPc(), conexion);
        var cajero = await cliente.EntrarAsync(caja.Id, await IdAsync(servicio, "cajero"), "1111");
        var perdidas = new List<string>();
        cliente.Sesion.SePerdio += perdidas.Add;
        await cliente.AvisosAsync(caja.SucursalId, caja.Id, cajero.UsuarioId);

        // La caja principal la cierra, como cuando a esa persona le cambian el PIN.
        red.Services.GetRequiredService<SesionesDeLaTienda>().CerrarDe(cajero.UsuarioId);

        using (SesionDelCircuito.DeFondo())
        {
            var deFondo = await Assert.ThrowsAsync<ErrorCaja>(() => cliente.AvisosAsync(caja.SucursalId, caja.Id, cajero.UsuarioId));
            Assert.Equal(SesionEnLasRutas.CodigoSesionVencida, deFondo.Codigo);
        }
        Assert.Empty(perdidas);
        Assert.NotNull(cliente.Sesion.Texto);

        // Fuera del bloque ya no es de fondo: lo que hace la persona (abrir el «!»), sí lo pide.
        var suyo = await Assert.ThrowsAsync<ErrorCaja>(() => cliente.AvisosAsync(caja.SucursalId, caja.Id, cajero.UsuarioId));
        Assert.Equal(SesionEnLasRutas.CodigoSesionVencida, suyo.Codigo);
        Assert.Equal([SesionEnLasRutas.CodigoSesionVencida], perdidas);
        Assert.Null(cliente.Sesion.Texto);
    }

    /// <summary>
    /// En la venta, con un ticket a medias: la caja principal cierra la sesión y la cajera abre el «!». Sale «Pon tu PIN para seguir»
    /// encima, caja.js se entera (le da las teclas) y el ticket sigue igual. Esc no hace nada; un PIN malo lo dice y el recuadro se queda;
    /// con el bueno se va, la venta sigue con su ticket como estaba y caja.js lo suelta.
    /// </summary>
    [Fact]
    public async Task Con_la_sesion_cerrada_el_pin_sale_encima_del_ticket_uno_malo_lo_dice_y_con_el_bueno_sigue_como_estaba()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync();
        var (red, caja, conexion, _) = await PrincipalAsync(servicio);
        var cajeroId = await IdAsync(servicio, "cajero");
        string nombre, codigo;
        await using (var db = servicio.Base())
        {
            nombre = await db.Usuarios.Where(u => u.Id == cajeroId).Select(u => u.Nombre).SingleAsync();
            codigo = await db.CodigosBarras.OrderBy(c => c.Codigo).Select(c => c.Codigo).FirstAsync();
        }
        // Su turno, ya abierto: al entrar va directo a la venta.
        var antes = new ClienteCaja(red.DesdeEstaPc(), conexion);
        var cajero = await antes.EntrarAsync(caja.Id, cajeroId, "1111");
        if (await antes.TurnoAsync(caja.Id) is null)
            await antes.AbrirTurnoAsync(caja.Id, cajero.UsuarioId, 50000);

        var pagina = new PaginaQueContesta();
        var cliente = new ClienteCaja(red.DesdeEstaPc(), conexion);
        var servicios = new ServiceCollection()
            .AddSingleton(conexion)
            .AddSingleton(cliente)
            .AddSingleton<IImpresora>(new SinImpresora())
            .AddSingleton<IJSRuntime>(pagina)
            .AddScoped<ModuloCaja>()
            .AddSingleton(new RendimientoCaja())
            .AddSingleton(new InstalacionDeLaCaja(null))
            .AddSingleton<NavigationManager>(new NavegacionDePrueba())
            .BuildServiceProvider();
        await using var p = new PantallaSinNavegador(servicios);
        await p.AbrirAsync<PantallaCaja>([]);

        // Entra con su ficha y su PIN, con los botones de la entrada.
        await VentaConCopia.EsperarAsync(() => p.LeerAsync().Result.Elementos.Any(e => e.Clase?.Contains("ficha-entrada") == true), "las fichas");
        await p.OprimirAsync(await p.ElementoAsync(e => e.Clase?.Contains("ficha-entrada") == true && e.Texto.Contains(nombre), "su ficha"));
        foreach (var cifra in "1111")
            await p.OprimirAsync(await p.ElementoAsync(e => e.Etiqueta == "button" && PantallaSinNavegador.Limpio(e.Texto) == cifra.ToString(), $"la cifra {cifra}"));
        await VentaConCopia.EsperarAsync(() => p.ComponenteAsync<PantallaVenta>().Result is not null, "la venta");
        var venta = (await p.ComponenteAsync<PantallaVenta>())!;
        await p.Dispatcher.InvokeAsync(() => venta.Escaneado(codigo));
        await VentaConCopia.EsperarAsync(() => VentaConCopia.RenglonesAsync(p).Result is [var r] && !r.Contains("buscando", StringComparison.OrdinalIgnoreCase),
            "el renglón del ticket");
        var ticket = await VentaConCopia.RenglonesAsync(p);
        Assert.DoesNotContain("Pon tu PIN para seguir", await p.TextoAsync());

        // La caja principal cierra su sesión, y la cajera abre el «!»: lo que hace ella sí lo pide.
        red.Services.GetRequiredService<SesionesDeLaTienda>().CerrarDe(cajeroId);
        await p.OprimirAsync(await p.PorIdAsync("boton-avisos"));
        await p.EsperarAsync(t => t.Contains("Pon tu PIN para seguir"), "el PIN para seguir");
        Assert.Equal("dialog", (await p.PorIdAsync("pin-quien")).Atributos.GetValueOrDefault("role"));
        Assert.Equal("true", (await p.PorIdAsync("pin-quien")).Atributos.GetValueOrDefault("aria-modal"));
        await VentaConCopia.EsperarAsync(() => pagina.Llamadas.Any(l => l.Funcion == "pinAbierto" && l.Argumentos?[0] as string == "#pin-quien"),
            "que caja.js se entere del recuadro");
        Assert.Equal(ticket, await VentaConCopia.RenglonesAsync(p));
        Assert.Null(cliente.Sesion.Texto);

        // Esc no hace nada: el recuadro se queda (para salir, «Salir»).
        await p.TeclaAsync("pin-quien-1", "Escape");
        Assert.Contains("Pon tu PIN para seguir", await p.TextoAsync());

        // Un PIN malo lo dice, y el recuadro se queda con el campo vacío.
        await p.EscribirAsync("pin-quien-1", "9999");
        await p.TeclaAsync("pin-quien-1", "Enter");
        await VentaConCopia.EsperarAsync(() => p.LeerAsync().Result.Elementos.Any(e => e.Clase == "error" && e.Atributos.GetValueOrDefault("role") as string == "alert"),
            "el aviso del PIN malo");
        Assert.Contains("Pon tu PIN para seguir", await p.TextoAsync());
        Assert.Equal("", (await p.PorIdAsync("pin-quien-1")).Valor ?? "");
        Assert.Null(cliente.Sesion.Texto);

        // Con el bueno se va, y la venta sigue con su ticket como estaba.
        await p.EscribirAsync("pin-quien-1", "1111");
        await p.TeclaAsync("pin-quien-1", "Enter");
        await p.EsperarAsync(t => !t.Contains("Pon tu PIN para seguir"), "que se quite el recuadro");
        Assert.NotNull(cliente.Sesion.Texto);
        Assert.Equal(ticket, await VentaConCopia.RenglonesAsync(p));
        Assert.Same(venta, await p.ComponenteAsync<PantallaVenta>());
        await VentaConCopia.EsperarAsync(() => pagina.Llamadas.Any(l => l.Funcion == "pinCerrado" && l.Argumentos?[0] as string == "#pin-quien"),
            "que caja.js suelte las teclas");
        Assert.Empty(p.Errores);
    }

    /// <summary>
    /// Quien entró sin conexión (la caja 2 revisó el PIN con su copia) no tiene sesión. Al volver la caja principal, lo que se hizo sin
    /// conexión sube sin ella (la bandeja no la pide) y la caja vuelve a estar en línea; lo siguiente que va a la principal pide el PIN. Aquí,
    /// el cobro: F12 saca «Pon tu PIN para seguir», el ticket se queda y nada va a la bandeja (un 401 no es «sin conexión»); el panel dice
    /// que no se hizo y que primero va el PIN. Con el PIN, el segundo F12 cobra, una sola vez. El diseño decía que la caja seguía vendiendo
    /// sin conexión hasta que se pusiera (revisión N4 del #365).
    /// </summary>
    [Fact]
    public async Task Quien_entro_sin_conexion_al_volver_la_principal_pone_su_pin_al_cobrar_y_se_cobra_una_vez()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync();
        var fabrica = servicio.ConDirecciones();
        var principal = (await servicio.Fabrica.CreateClient().GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single(c => c.Serie == "");
        var respuesta = await servicio.Fabrica.CreateClient().PostAsJsonAsync("api/alta?tipo=caja",
            new SolicitudAltaCaja("dueno", "3333", principal.SucursalId, null, "Caja N", "N", "PC-N"));
        Assert.True(respuesta.IsSuccessStatusCode, await respuesta.Content.ReadAsStringAsync());
        var alta = (await respuesta.Content.ReadFromJsonAsync<AltaCajaDto>())!;
        var cajeroId = await IdAsync(servicio, "cajero");
        string nombre;
        await using (var db = servicio.Base())
            nombre = await db.Usuarios.Where(u => u.Id == cajeroId).Select(u => u.Nombre).SingleAsync();

        // La caja 2, por TLS desde otra PC de la red, con su llave y su copia; la red se puede cortar.
        var red = new RedDePrueba(fabrica.Server.CreateHandler());
        var http = new HttpClient(red) { BaseAddress = new Uri("https://192.168.1.10:5082/") };
        http.DefaultRequestHeaders.Add(PorDondeLlega.Encabezado, PorDondeLlega.OtraPc);
        var conexion = new ConexionCaja { Servicio = http.BaseAddress, CajaId = alta.Caja.Id, Llave = alta.Llave };
        var contingencia = new Contingencia(new AlmacenLocal(_baseLocal), http, conexion);
        var cliente = new ClienteCaja(http, conexion, contingencia);
        // Su turno, ya abierto en línea; luego baja la copia.
        var antes = await cliente.EntrarAsync(alta.Caja.Id, cajeroId, "1111");
        Assert.NotNull(cliente.Sesion.Texto);
        if (await cliente.TurnoAsync(alta.Caja.Id) is null)
            await cliente.AbrirTurnoAsync(alta.Caja.Id, antes.UsuarioId, 50000);
        cliente.Sesion.Olvidar();
        var hasta = DateTime.UtcNow.AddSeconds(20);
        do
            await contingencia.LatidoAsync();
        while (contingencia.Foto is null && DateTime.UtcNow < hasta);
        Assert.NotNull(contingencia.Foto);
        // Un producto de la copia que se vende por pieza, con su precio (como VentaConCopia.DeLaCopia).
        var paquete = contingencia.Paquete!;
        var codigo = paquete.Codigos
            .Where(c => paquete.Productos.FirstOrDefault(x => x.VarianteId == c.VarianteId) is { Unidad: UnidadBase.Pieza } x
                        && x.Presentacion.Id == c.PresentacionId && x.Precios.Any(precio => precio.PresentacionId is null) && x.Codigo == c.Codigo)
            .OrderBy(c => c.VarianteId)
            .First().Codigo;

        // La caja principal se apaga, y la cajera entra con su ficha y su PIN: la caja lo revisa con su copia, sin sesión.
        red.Caida = true;
        var pagina = new PaginaQueContesta();
        var servicios = new ServiceCollection()
            .AddSingleton(conexion)
            .AddSingleton(cliente)
            .AddSingleton(contingencia)
            .AddSingleton<IImpresora>(new SinImpresora())
            .AddSingleton<IJSRuntime>(pagina)
            .AddScoped<ModuloCaja>()
            .AddSingleton(new RendimientoCaja())
            .AddSingleton(new InstalacionDeLaCaja(null))
            .AddSingleton<NavigationManager>(new NavegacionDePrueba())
            .BuildServiceProvider();
        try
        {
            await using var p = new PantallaSinNavegador(servicios);
            await p.AbrirAsync<PantallaCaja>([]);
            await VentaConCopia.EsperarAsync(() => p.LeerAsync().Result.Elementos.Any(e => e.Clase?.Contains("ficha-entrada") == true && e.Texto.Contains(nombre)),
                "su ficha");
            await p.OprimirAsync(await p.ElementoAsync(e => e.Clase?.Contains("ficha-entrada") == true && e.Texto.Contains(nombre), "su ficha"));
            foreach (var cifra in "1111")
                await p.OprimirAsync(await p.ElementoAsync(e => e.Etiqueta == "button" && PantallaSinNavegador.Limpio(e.Texto) == cifra.ToString(), $"la cifra {cifra}"));
            await VentaConCopia.EsperarAsync(() => p.ComponenteAsync<PantallaVenta>().Result is not null, "la venta");
            Assert.Null(cliente.Sesion.Texto);
            Assert.False(contingencia.EnLinea);
            var venta = (await p.ComponenteAsync<PantallaVenta>())!;
            await p.Dispatcher.InvokeAsync(() => venta.Escaneado(codigo));
            await VentaConCopia.EsperarAsync(() => VentaConCopia.RenglonesAsync(p).Result is [var r] && !r.Contains("buscando", StringComparison.OrdinalIgnoreCase),
                "el renglón del ticket");
            var ticket = await VentaConCopia.RenglonesAsync(p);

            // Vuelve la caja principal: lo que se hizo sin conexión sube sin sesión, y la caja vuelve a estar en línea.
            red.Caida = false;
            for (var i = 0; i < 5 && !contingencia.EnLinea; i++)
                await contingencia.LatidoAsync();
            Assert.True(contingencia.EnLinea);
            Assert.Equal((0, 0), (contingencia.Pendientes, contingencia.ConError));
            Assert.DoesNotContain("Pon tu PIN para seguir", await p.TextoAsync());

            // F12 lleva al cobro y el segundo cobra: va a la principal, que pide la sesión. Sale el PIN encima del ticket, que se queda; el
            // cobro no se hizo ni fue a la bandeja, y el panel lo dice de modo que siga valiendo ya puesto el PIN.
            await p.Dispatcher.InvokeAsync(() => venta.Tecla("F12", ""));
            await p.DispararAsync(await p.EsperarElementoAsync("pago-nuevo"), "onfocus", new FocusEventArgs { Type = "focus" });
            await p.Dispatcher.InvokeAsync(() => venta.Tecla("F12", ""));
            await p.EsperarAsync(t => t.Contains("Pon tu PIN para seguir"), "el PIN para seguir");
            Assert.Contains(Transporte.NoSeHizoPorElPin, PantallaSinNavegador.Limpio(await p.TextoAsync()));
            Assert.Equal(ticket, await VentaConCopia.RenglonesAsync(p));
            Assert.Same(venta, await p.ComponenteAsync<PantallaVenta>());
            Assert.Equal((0, 0), (contingencia.Pendientes, contingencia.ConError));
            await using (var db = servicio.Base())
                Assert.Equal(0, await db.Ventas.CountAsync(v => v.CajaId == alta.Caja.Id));

            // Con su PIN se va; el cursor regresa a «Pagó con» y el segundo F12 cobra, una sola vez.
            await p.EscribirAsync("pin-quien-1", "1111");
            await p.TeclaAsync("pin-quien-1", "Enter");
            await p.EsperarAsync(t => !t.Contains("Pon tu PIN para seguir"), "que se quite el recuadro");
            Assert.NotNull(cliente.Sesion.Texto);
            Assert.Equal(ticket, await VentaConCopia.RenglonesAsync(p));
            Assert.Contains(Transporte.NoSeHizoPorElPin, PantallaSinNavegador.Limpio(await p.TextoAsync()));
            await p.DispararAsync(await p.EsperarElementoAsync("pago-nuevo"), "onfocus", new FocusEventArgs { Type = "focus" });
            await p.Dispatcher.InvokeAsync(() => venta.Tecla("F12", ""));
            await p.EsperarAsync(t => t.Contains("Cobrado"), "el cobro");
            Assert.Equal((0, 0), (contingencia.Pendientes, contingencia.ConError));
            await using (var db = servicio.Base())
                Assert.Equal(1, await db.Ventas.CountAsync(v => v.CajaId == alta.Caja.Id));
            Assert.Empty(p.Errores);
        }
        finally
        {
            contingencia.Detener();
            contingencia.Cerrar(TimeSpan.FromSeconds(20));
            await servicios.DisposeAsync();
        }
    }

    /// <summary>
    /// Revisión del #365, N1: un PIN equivocado de la misma persona, al ponerlo otra vez, no quita quién entró (la lista de F2 se compara con
    /// eso). Por los dos caminos de entrar, la ficha y el usuario. Con el bueno sigue siendo ella, y salir sí lo quita.
    /// </summary>
    [Fact]
    public async Task Un_pin_equivocado_de_la_misma_persona_no_quita_quien_entro()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync();
        var (red, caja, conexion, _) = await PrincipalAsync(servicio);
        var cliente = new ClienteCaja(red.DesdeEstaPc(), conexion);
        var cajero = await cliente.EntrarAsync(caja.Id, await IdAsync(servicio, "cajero"), "1111");
        Assert.Equal(cajero.UsuarioId, cliente.QuienEntro);

        await Assert.ThrowsAsync<ErrorCaja>(() => cliente.EntrarAsync(caja.Id, cajero.UsuarioId, "9999"));
        Assert.Equal(cajero.UsuarioId, cliente.QuienEntro);
        await Assert.ThrowsAsync<ErrorCaja>(() => cliente.EntrarAsync("cajero", "9999"));
        Assert.Equal(cajero.UsuarioId, cliente.QuienEntro);

        await cliente.EntrarAsync(caja.Id, cajero.UsuarioId, "1111");
        Assert.Equal(cajero.UsuarioId, cliente.QuienEntro);
        await cliente.SalirAsync();
        Assert.Null(cliente.QuienEntro);
    }

    /// <summary>
    /// Revisión del #365, N3: la espera de «Respaldar ahora» pregunta de fondo. Si la sesión se cierra mientras (aquí, con el respaldo detenido
    /// en la caja principal), su línea no se lee como un respaldo fallido: dice que sigue y dónde se ve cómo terminó, sin error. No pide el
    /// PIN (es de fondo): lo pide lo siguiente que haga la persona.
    /// </summary>
    [Fact]
    public async Task Si_la_sesion_se_cierra_mientras_se_respalda_la_linea_dice_que_el_respaldo_sigue()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync(
            s => s.Remove(s.Single(d => d.ServiceType == typeof(IHostedService) && d.ImplementationType == typeof(RespaldoDiario))),
            ("Respaldos:Activo", "true"), ("Respaldos:Carpeta", _respaldos));
        var (red, caja, conexion, _) = await PrincipalAsync(servicio);
        var duenoId = await IdAsync(servicio, "dueno");
        await using (var db = servicio.Base())
        {
            (await db.Usuarios.SingleAsync(u => u.Id == duenoId)).EstablecerPin("482193");
            await db.SaveChangesAsync();
        }
        var cliente = new ClienteCaja(red.DesdeEstaPc(), conexion);
        var dueno = await cliente.EntrarAsync(caja.Id, duenoId, "482193");
        var perdidas = new List<string>();
        cliente.Sesion.SePerdio += perdidas.Add;
        // La caja principal empieza el respaldo (ya contestó a quien lo pidió, con su sesión) y se detiene ahí, «haciéndose».
        var empezado = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var detenido = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        red.Services.GetRequiredService<ServicioRespaldos>().AntesDeCopiarAhora = () =>
        {
            empezado.TrySetResult();
            return detenido.Task;
        };
        await using var servicios = new ServiceCollection()
            .AddSingleton(conexion)
            .AddSingleton(cliente)
            .AddSingleton<IImpresora>(new SinImpresora())
            .AddSingleton<IJSRuntime>(new PaginaQueContesta())
            .AddScoped<ModuloCaja>()
            .AddSingleton(new RendimientoCaja())
            .BuildServiceProvider();
        await using var p = new PantallaSinNavegador(servicios);
        Task? oprimir = null;
        try
        {
            await p.AbrirAsync<Configuracion>(new()
            {
                [nameof(Configuracion.Caja)] = caja,
                [nameof(Configuracion.Sesion)] = dueno,
                [nameof(Configuracion.GrupoInicial)] = Configuracion.GrupoRespaldos,
                [nameof(Configuracion.AlCambiar)] = new EventCallback(null, (Action)(() => { })),
                [nameof(Configuracion.AlNoGuardar)] = new EventCallback<string>(null, (Action<string>)(_ => { })),
            });
            await p.EsperarAsync(t => t.Contains("Elegir respaldo…"), "Respaldos");

            // «Respaldar ahora» espera mientras se hace: no se espera aquí.
            oprimir = p.OprimirAsync(await p.PorIdAsync("aj-respaldar"));
            await empezado.Task.WaitAsync(TimeSpan.FromSeconds(20));
            await p.EsperarAsync(t => t.Contains("Respaldando…"), "el respaldo en camino");
            red.Services.GetRequiredService<SesionesDeLaTienda>().CerrarDe(duenoId);
            await p.EsperarAsync(t => t.Contains(Configuracion.RespaldoSinLaSesion), "la línea del respaldo");
            await oprimir.WaitAsync(TimeSpan.FromSeconds(20));
            Assert.DoesNotContain((await p.LeerAsync()).Elementos, e => e.Clase?.Contains("vn-ajuste-error") == true);
            Assert.Empty(perdidas);
            Assert.NotNull(cliente.Sesion.Texto);
            Assert.Empty(p.Errores);
        }
        finally
        {
            detenido.TrySetResult();
            if (oprimir is not null)
                await oprimir.WaitAsync(TimeSpan.FromSeconds(20));
        }
    }
}
