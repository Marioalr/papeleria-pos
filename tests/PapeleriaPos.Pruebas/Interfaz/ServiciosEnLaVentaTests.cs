using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Pruebas.Servicio;

namespace PapeleriaPos.Pruebas.Interfaz;

/// <summary>
/// «Servicios» en la venta (el dueño, 2026-10-31: «de momento solo la CURP… ejecutar servicios directamente desde el buscador, algo
/// como /servicios, o incluso /curp»), con la pantalla de verdad:
/// <list type="bullet">
/// <item>«/servicios» abre la lista y «/curp» la CURP; «/» las enseña con su comando;</item>
/// <item>lo del lector (el puerto, o su ráfaga de 4 caracteres o más) nunca empieza un comando, y con la lista de «/» abierta entra al
/// ticket;</item>
/// <item>«curp» en la búsqueda trae el trámite arriba de los productos, sin cambiar lo que hace Enter;</item>
/// <item>el rápido «CURP» (Alt+2) abre el trámite, con «Solo cobrar»; con la cantidad antes cobra como siempre;</item>
/// <item>en la ventana de Windows (el panel de mentiras) el documento se atrapa, se imprime como «T-0001 · CURP» en la impresora del
/// agente (en otra, las copias de más se cobran a mano), la CURP entra al ticket una vez (si no entra, se reintenta sin imprimir otra
/// vez y F12 no lo deja), F12 termina y cobra, F12 sirve desde la página y Esc ahí dos veces, otro trámite espera a que se limpie el de
/// antes (hasta un límite), y al terminar se borra todo y se anota sin datos del cliente; si la página no carga, en Edge y con «Elegir
/// el PDF descargado» (se borra de Descargas al entregarlo); en la caja del navegador se abre en otra pestaña y se cobra con «Cobrar
/// CURP», sin prometer que no queda nada.</item>
/// </list>
/// </summary>
public sealed class ServiciosEnLaVentaTests(ServicioDePrueba servicio) : IClassFixture<ServicioDePrueba>, IDisposable
{
    private readonly string _baseLocal = Path.Combine(Path.GetTempPath(), $"servicios-venta-{Guid.NewGuid():N}.db");
    private readonly string _carpeta = Path.Combine(Path.GetTempPath(), $"servicios-tramites-{Guid.NewGuid():N}");

    public void Dispose()
    {
        ArchivosDePrueba.BorrarBase(_baseLocal);
        if (Directory.Exists(_carpeta))
            Directory.Delete(_carpeta, recursive: true);
    }

    private RegistroDiario Registro => new(Path.Combine(_carpeta, "registros"), "caja");

    private Task<VentaConCopia> AbrirAsync(IPanelDeTramites? panel = null, PaginaQueContesta? pagina = null) =>
        VentaConCopia.AbrirAsync(servicio, _baseLocal, fondoAparte: true, pagina: pagina, registro: Registro, tramites: panel,
            archivos: new ArchivosDeTramites(Path.Combine(_carpeta, "tramites")));

    /// <summary>
    /// El producto de la CURP con su código, como en eleventa («CURP», $10). En la base de la prueba es «Trámite CURP», con otro código
    /// o sin él: se le pone (una vez para todas las pruebas de aquí), antes de abrir la venta (así va en su copia).
    /// </summary>
    private async Task ConElProductoCurpAsync()
    {
        await using (var db = servicio.Base())
        {
            if (!await db.CodigosBarras.AnyAsync(c => c.Codigo == "CURP"))
            {
                var variante = await db.Variantes.FirstAsync(v => v.Producto!.Nombre == "Trámite" && v.Descripcion == "CURP");
                var presentacion = await db.Presentaciones.FirstAsync(p => p.VarianteId == variante.Id && p.EsBase);
                db.CodigosBarras.Add(new CodigoBarras { Codigo = "CURP", PresentacionId = presentacion.Id, Origen = OrigenCodigo.Interno });
                await db.SaveChangesAsync();
            }
        }
        await servicio.CatalogoAlDiaAsync();
    }

    /// <summary>
    /// Sin el código CURP (si otra prueba de aquí ya lo puso). Con el contexto, no con ExecuteDelete: así sube la versión del catálogo
    /// y el del servicio (en memoria) tampoco lo tiene.
    /// </summary>
    private async Task SinElProductoCurpAsync()
    {
        await using (var db = servicio.Base())
        {
            db.CodigosBarras.RemoveRange(await db.CodigosBarras.Where(c => c.Codigo == "CURP").ToListAsync());
            await db.SaveChangesAsync();
        }
        await servicio.CatalogoAlDiaAsync();
    }

    /// <summary>Lo que cuesta la CURP en esta caja: su producto (de la copia), una pieza.</summary>
    private static long PrecioDeLaCurp(VentaConCopia v) =>
        v.Contingencia.Foto!.PorCodigo("CURP") is { } curp
            ? PapeleriaPos.Interfaz.Componentes.PantallaVenta.PrecioDelRapido(new PapeleriaPos.Nucleo.Configuracion.Rapido("CURP", curp.VarianteId), curp, v.Caja.SucursalId)
            : throw new Xunit.Sdk.XunitException("La copia no trae el producto CURP.");

    private static Task LugarAsync(VentaConCopia v, double x, double y, double ancho, double alto) =>
        v.Pantalla.Dispatcher.InvokeAsync(() => v.Venta.LugarDelTramite(x, y, ancho, alto));

    private async Task<string> AnotadoAsync(string contiene)
    {
        await VentaConCopia.EsperarAsync(() => File.Exists(Registro.ArchivoDeHoy) && File.ReadAllText(Registro.ArchivoDeHoy).Contains(contiene),
            $"«{contiene}» en el registro");
        return File.ReadAllText(Registro.ArchivoDeHoy);
    }

    private static Task TeclaAsync(VentaConCopia v, string tecla, string? texto = "") => v.Pantalla.Dispatcher.InvokeAsync(() => v.Venta.Tecla(tecla, texto));

    /// <summary>El Enter del cuadro de captura: lo tecleado a mano, o lo del lector (<paramref name="delLector"/>).</summary>
    private static Task EnterAsync(VentaConCopia v, string texto, bool delLector = false) =>
        v.Pantalla.Dispatcher.InvokeAsync(() => v.Venta.Escaneado(texto, null, null, delLector));

    private static Task EscribirAsync(VentaConCopia v, string texto) => v.Pantalla.Dispatcher.InvokeAsync(() => v.Venta.Escribiendo(texto));

    private static async Task<string> TextoAsync(VentaConCopia v) => PantallaSinNavegador.Limpio(await v.Pantalla.TextoAsync());

    private static async Task<bool> TramiteAbiertoAsync(VentaConCopia v) => (await TextoAsync(v)).Contains("CURP · T-");

    private static Task<List<string>> TicketAsync(VentaConCopia v) => VentaConCopia.RenglonesAsync(v.Pantalla);

    /// <summary>Dónde se puso el cursor la última vez.</summary>
    private static string? Enfocado(PaginaQueContesta pagina) =>
        pagina.Llamadas.LastOrDefault(l => l.Funcion == "enfocar").Argumentos?[0] as string;

    // ── Desde el buscador: «/servicios», «/curp» y «/» ──

    [Fact]
    public async Task Servicios_abre_la_lista_con_la_curp_su_precio_y_como_se_abre()
    {
        await ConElProductoCurpAsync();
        await using var v = await AbrirAsync();
        var precio = PrecioDeLaCurp(v);

        await EnterAsync(v, "/servicios");

        await v.Pantalla.EsperarAsync(t => t.Contains("Servicios"), "la lista de servicios");
        var curp = PantallaSinNavegador.Limpio((await v.Pantalla.PorIdAsync("servicio-curp")).Texto);
        Assert.Contains("CURP", curp);
        Assert.Contains("/curp o Alt+2 · gob.mx/curp", curp);
        Assert.Contains(Formato.Dinero(precio), curp);
        // Se abre con un clic (o Enter, con el cursor ahí).
        await v.Pantalla.OprimirAsync(await v.Pantalla.PorIdAsync("servicio-curp"));
        Assert.True(await TramiteAbiertoAsync(v));
        Assert.Contains("CURP · T-0001", await TextoAsync(v));
        Assert.Empty(v.Pantalla.Errores);
    }

    [Fact]
    public async Task La_lista_de_las_acciones_ensena_los_comandos_y_el_exacto_va_primero()
    {
        await using var v = await AbrirAsync();

        await EscribirAsync(v, "/");

        var texto = await TextoAsync(v);
        Assert.Contains("Servicios: trámites en su página oficial /servicios", texto);
        Assert.Contains("CURP: el trámite en gob.mx/curp /curp Alt+2", texto);
        // «/curp»: la de la CURP primero (Enter la hace).
        await EscribirAsync(v, "/curp");
        Assert.StartsWith("CURP: el trámite", PantallaSinNavegador.Limpio((await v.Pantalla.PorIdAsync("acc-0")).Texto));
        await EscribirAsync(v, "/servi");
        Assert.StartsWith("Servicios", PantallaSinNavegador.Limpio((await v.Pantalla.PorIdAsync("acc-0")).Texto));

        await EnterAsync(v, "/curp");

        Assert.True(await TramiteAbiertoAsync(v));
        Assert.Empty(v.Pantalla.Errores);
    }

    [Fact]
    public async Task Un_escaneo_nunca_empieza_un_comando_y_con_la_lista_abierta_entra_al_ticket()
    {
        await using var v = await AbrirAsync();
        var producto = v.DeLaCopia()[0];

        // Un código que empieza con «/» (del lector): no abre nada.
        await EnterAsync(v, "/curp", delLector: true);
        Assert.False(await TramiteAbiertoAsync(v));
        Assert.DoesNotContain("Acciones que tienes", await TextoAsync(v));

        // Con «/» escrito a mano (la lista abierta), el lector lee un producto: caja.js manda solo el código, y entra al ticket.
        await EscribirAsync(v, "/");
        Assert.Contains("Acciones que tienes", await TextoAsync(v));
        var antes = (await TicketAsync(v)).Count;
        await EnterAsync(v, producto.Codigo!, delLector: true);
        await v.Pantalla.EsperarAsync(t => !t.Contains("Acciones que tienes"), "que se cierre la lista de las acciones");
        var ticket = await TicketAsync(v);
        Assert.Equal(antes + 1, ticket.Count);
        Assert.Contains(producto.Descripcion, ticket[^1]);
        Assert.False(await TramiteAbiertoAsync(v));
        Assert.Empty(v.Pantalla.Errores);
    }

    [Fact]
    public async Task Curp_en_la_busqueda_trae_el_tramite_arriba_y_Enter_sigue_como_siempre()
    {
        await ConElProductoCurpAsync();
        await using var v = await AbrirAsync();

        await EscribirAsync(v, "curp");

        var renglon = await v.Pantalla.PorIdAsync("res-tramite-curp");
        Assert.Contains("Trámite: CURP en gob.mx/curp", PantallaSinNavegador.Limpio(renglon.Texto));
        // Enter sin elegir nada: lo de siempre, el producto CURP por su código.
        await EnterAsync(v, "curp");
        await v.Pantalla.EsperarAsync(t => !t.Contains("Trámite: CURP en"), "que se cierre la lista");
        Assert.Contains("CURP", Assert.Single(await TicketAsync(v)));
        Assert.False(await TramiteAbiertoAsync(v));

        // Un clic en el renglón del trámite lo abre.
        await EscribirAsync(v, "curp");
        await v.Pantalla.OprimirAsync(await v.Pantalla.PorIdAsync("res-tramite-curp"));
        Assert.True(await TramiteAbiertoAsync(v));
        Assert.Empty(v.Pantalla.Errores);
    }

    // ── El rápido «CURP» (Alt+2) ──

    [Fact]
    public async Task El_rapido_curp_abre_el_tramite_con_solo_cobrar_y_con_la_cantidad_cobra_como_siempre()
    {
        await using var v = await AbrirAsync();

        await TeclaAsync(v, "Alt+2");

        Assert.True(await TramiteAbiertoAsync(v));
        Assert.Empty(await TicketAsync(v));
        // «Solo cobrar»: el cliente trae su archivo; lo del rápido (10 impresiones), y el trámite se termina.
        await v.Pantalla.OprimirAsync(await v.Pantalla.PorIdAsync("tramite-solo-cobrar"));
        await v.Pantalla.EsperarAsync(t => !t.Contains("CURP · T-"), "que se cierre el trámite");
        Assert.StartsWith("10 ", Assert.Single(await TicketAsync(v)));

        // «2» y Alt+2: dos que trajo el cliente, directo, como antes.
        await TeclaAsync(v, "Alt+2", "2");
        Assert.False(await TramiteAbiertoAsync(v));
        Assert.StartsWith("30 ", Assert.Single(await TicketAsync(v)));
        Assert.Contains("Trámite T-0001 · CURP · solo cobrar", await AnotadoAsync("Trámite T-0001"));
        Assert.Empty(v.Pantalla.Errores);
    }

    // ── La caja del navegador: en otra pestaña ──

    [Fact]
    public async Task En_la_caja_del_navegador_se_abre_en_otra_pestana_y_se_cobra_una_vez()
    {
        await ConElProductoCurpAsync();
        await using var v = await AbrirAsync();
        var precio = PrecioDeLaCurp(v);

        await EnterAsync(v, "/curp");

        var enlace = await v.Pantalla.PorIdAsync("tramite-otra-pestana");
        Assert.Equal("https://www.gob.mx/curp/", enlace.Atributos["href"]);
        Assert.Equal("_blank", enlace.Atributos["target"]);
        Assert.Contains("Abrir gob.mx/curp en otra pestaña", PantallaSinNavegador.Limpio(enlace.Texto));
        Assert.Contains("bórralo de Descargas", await TextoAsync(v));
        // Aquí no se promete lo que no se hace: la caja del navegador no ve la otra pestaña.
        Assert.DoesNotContain("Del cliente no se guarda nada", await TextoAsync(v));
        Assert.Contains("Esta caja no ve la otra pestaña", await TextoAsync(v));
        // Sin cobrar, F12 no lo deja: se perdería.
        await TeclaAsync(v, "F12", null);
        Assert.True(await TramiteAbiertoAsync(v));
        Assert.Contains("Primero termina el trámite", await TextoAsync(v));

        var cobrar = await v.Pantalla.PorIdAsync("tramite-cobrar");
        Assert.Equal($"Cobrar CURP {Formato.Dinero(precio)}", PantallaSinNavegador.Limpio(cobrar.Texto));
        await v.Pantalla.OprimirAsync(cobrar);
        await v.Pantalla.EsperarAsync(t => t.Contains("ya está en el ticket"), "la CURP en el ticket");
        Assert.True((await v.Pantalla.PorIdAsync("tramite-cobrar")).Desactivado);
        Assert.Contains("CURP", Assert.Single(await TicketAsync(v)));

        // Ya se cobró: F12 termina el trámite y va al cobro.
        await TeclaAsync(v, "F12", null);
        Assert.False(await TramiteAbiertoAsync(v));
        Assert.Contains("CURP", Assert.Single(await TicketAsync(v)));
        Assert.Empty(v.Pantalla.Errores);
    }

    // ── La ventana de Windows: la página oficial en su panel ──

    [Fact]
    public async Task En_la_ventana_de_windows_atrapa_imprime_con_su_folio_cobra_una_vez_y_al_terminar_borra_todo()
    {
        await ConElProductoCurpAsync();
        var panel = new PanelDeTramitesFalso();
        var pagina = new PaginaQueContesta();
        await using var v = await AbrirAsync(panel, pagina);

        await EnterAsync(v, "/curp");

        Assert.Equal(new Uri("https://www.gob.mx/curp/"), panel.Abierta);
        var texto = await TextoAsync(v);
        Assert.Contains("CURP · T-0001", texto);
        Assert.Contains("gob.mx/curp", texto);
        Assert.Contains("Abriendo la página oficial", texto);
        // El hueco del ticket, donde va la página oficial: caja.js dice dónde está, y la página se pone ahí.
        await v.Pantalla.EsperarElementoAsync("tramite-lugar");
        await VentaConCopia.EsperarAsync(() => pagina.Llamadas.Any(l => l.Funcion == "observarLugar"), "que caja.js observe el lugar del ticket");
        await LugarAsync(v, 16, 118, 930, 560);
        Assert.Equal(new LugarEnPantalla(16, 118, 930, 560), panel.Lugares[^1]);
        // Antes del documento no se deja con otra tecla: la página con lo escrito se perdería.
        await TeclaAsync(v, "F12", null);
        Assert.Contains("Primero termina el trámite", await TextoAsync(v));

        // La página carga y descarga «CURP_…pdf»: se atrapa como T-0001.pdf y se ofrece imprimir.
        await v.Pantalla.Dispatcher.InvokeAsync(() => panel.Atrapa!.Cargo());
        await v.Pantalla.EsperarAsync(t => t.Contains("Esperando el documento"), "la página oficial");
        await v.Pantalla.Dispatcher.InvokeAsync(() => panel.DescargarAsync());
        await v.Pantalla.EsperarAsync(t => t.Contains("Documento listo"), "el documento");
        Assert.Contains("T-0001.pdf · 1 página", await TextoAsync(v));
        Assert.True(File.Exists(Path.Combine(_carpeta, "tramites", "T-0001", "T-0001.pdf")));
        Assert.Empty(await TicketAsync(v));
        // La impresora del agente primero; ni la que guarda PDF ni la compartida desde la caja principal.
        Assert.Equal("EPSON WF-6590 Series", (await v.Pantalla.PorIdAsync("tramite-impresora")).Valor);
        var impresoras = (await v.Pantalla.LeerAsync()).Elementos.Where(e => e.Etiqueta == "option").Select(e => e.Valor).ToList();
        Assert.Equal(["EPSON WF-6590 Series", "Brother HL-L2350DW"], impresoras);
        Assert.Contains("las de más salen en F2", PantallaSinNavegador.Limpio((await v.Pantalla.PorIdAsync("tramite-copias-de-mas")).Texto));
        Assert.Contains("Del cliente no se guarda nada", await TextoAsync(v));

        await v.Pantalla.OprimirAsync(await v.Pantalla.PorIdAsync("tramite-imprimir"));

        await v.Pantalla.EsperarAsync(t => t.Contains("ya está en el ticket"), "la CURP en el ticket");
        Assert.Equal([("T-0001 · CURP", 1, "EPSON WF-6590 Series")], panel.Impresos);
        Assert.Contains("CURP", Assert.Single(await TicketAsync(v)));
        // Otra copia: va como copia de más; la CURP no entra otra vez.
        await v.Pantalla.OprimirAsync(await v.Pantalla.PorIdAsync("tramite-imprimir"));
        await VentaConCopia.EsperarAsync(() => panel.Impresos.Count == 2, "la copia de más");
        Assert.Equal(("T-0001 · CURP · copias extra", 1, "EPSON WF-6590 Series"), panel.Impresos[1]);
        await v.Pantalla.EsperarAsync(t => t.Contains("La copia de más sale en F2"), "el aviso de la copia de más");
        Assert.Single(await TicketAsync(v));

        // Entregado: F12 termina el trámite (se borra todo) y va al cobro.
        await TeclaAsync(v, "F12", null);

        await VentaConCopia.EsperarAsync(() => panel.Cerrado, "que se cierre el panel");
        Assert.False(await TramiteAbiertoAsync(v));
        Assert.False(Directory.Exists(Path.Combine(_carpeta, "tramites", "T-0001")));
        Assert.Contains("CURP", Assert.Single(await TicketAsync(v)));
        var anotado = await AnotadoAsync("Trámite T-0001");
        Assert.Matches(@"Trámite T-0001 · CURP · impreso \(2 copias\) · \d+ s", anotado);
        Assert.DoesNotContain("CURP_", anotado);
        // caja.js deja de observar el lugar del ticket.
        await VentaConCopia.EsperarAsync(() => pagina.Llamadas.Any(l => l.Funcion == "dejarDeObservarLugar"), "que caja.js deje de observar");
        Assert.Empty(v.Pantalla.Errores);
    }

    [Fact]
    public async Task En_otra_pagina_la_pagina_oficial_se_oculta_y_Esc_termina_sin_cobrar()
    {
        var panel = new PanelDeTramitesFalso();
        await using var v = await AbrirAsync(panel);
        await EnterAsync(v, "/curp");
        await v.Pantalla.Dispatcher.InvokeAsync(() => panel.Atrapa!.Cargo());
        await LugarAsync(v, 16, 118, 930, 560);

        // A Clientes (otra página): el panel se queda en la venta, oculto, y la página oficial también.
        await v.Pantalla.OprimirAsync(await v.Pantalla.ElementoAsync(e => e.Etiqueta == "button" && PantallaSinNavegador.Limpio(e.Texto) == "Clientes",
            "la pestaña Clientes"));
        await LugarAsync(v, 16, 118, 930, 560);
        Assert.False(panel.Lugares[^1].SeVe);
        await TeclaAsync(v, "F1", null);
        await LugarAsync(v, 16, 118, 930, 560);
        Assert.True(panel.Lugares[^1].SeVe);

        // Esc: se termina sin documento y sin cobrar.
        await TeclaAsync(v, "Escape", null);

        await VentaConCopia.EsperarAsync(() => panel.Cerrado, "que se cierre el panel");
        Assert.Empty(await TicketAsync(v));
        Assert.Contains("Trámite T-0001 · CURP · sin documento", await AnotadoAsync("Trámite T-0001"));
        Assert.Empty(v.Pantalla.Errores);
    }

    [Fact]
    public async Task En_otra_impresora_dice_que_las_copias_de_mas_se_cobran_a_mano()
    {
        await ConElProductoCurpAsync();
        var panel = new PanelDeTramitesFalso();
        await using var v = await AbrirAsync(panel);
        await EnterAsync(v, "/curp");
        await v.Pantalla.Dispatcher.InvokeAsync(() => panel.Atrapa!.Cargo());
        await v.Pantalla.Dispatcher.InvokeAsync(() => panel.DescargarAsync());
        await v.Pantalla.EsperarAsync(t => t.Contains("Documento listo"), "el documento");

        await v.Pantalla.DispararAsync(await v.Pantalla.PorIdAsync("tramite-impresora"), "onchange",
            new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = "Brother HL-L2350DW" });

        var nota = PantallaSinNavegador.Limpio((await v.Pantalla.PorIdAsync("tramite-copias-de-mas")).Texto);
        Assert.Contains("En esta impresora las de más no se cuentan solas: cóbralas a mano", nota);
        Assert.DoesNotContain("F2", nota);
        await v.Pantalla.EscribirAsync("tramite-copias", "3");
        await v.Pantalla.OprimirAsync(await v.Pantalla.PorIdAsync("tramite-imprimir"));
        await v.Pantalla.EsperarAsync(t => t.Contains("cóbralas a mano"), "el aviso de las copias de más");
        Assert.Equal([("T-0001 · CURP", 1, "Brother HL-L2350DW"), ("T-0001 · CURP · copias extra", 2, "Brother HL-L2350DW")], panel.Impresos);
        Assert.Empty(v.Pantalla.Errores);
    }

    [Fact]
    public async Task Impresa_sin_que_la_curp_entrara_al_ticket_F12_no_la_deja_y_se_agrega_sin_volver_a_imprimir()
    {
        // Sin el producto CURP y sin el rápido CURP: imprimir no la puede cobrar.
        await SinElProductoCurpAsync();
        var rapidos = new Dictionary<Guid, List<PapeleriaPos.Nucleo.Configuracion.Rapido>>();
        await using (var db = servicio.Base())
        {
            foreach (var configuracion in (await db.ConfiguracionesSucursal.ToListAsync()).Where(c => c.Rapidos?.Any(r => r.Nombre == "CURP") == true))
            {
                rapidos[configuracion.SucursalId] = configuracion.Rapidos!;
                configuracion.Rapidos = configuracion.Rapidos!.Where(r => r.Nombre != "CURP").ToList();
            }
            await db.SaveChangesAsync();
        }
        Assert.NotEmpty(rapidos);
        try
        {
            var panel = new PanelDeTramitesFalso();
            var pagina = new PaginaQueContesta();
            await using var v = await AbrirAsync(panel, pagina);
            await EnterAsync(v, "/curp");
            await v.Pantalla.Dispatcher.InvokeAsync(() => panel.Atrapa!.Cargo());
            await v.Pantalla.Dispatcher.InvokeAsync(() => panel.DescargarAsync());
            await v.Pantalla.EsperarAsync(t => t.Contains("Documento listo"), "el documento");
            await v.Pantalla.OprimirAsync(await v.Pantalla.PorIdAsync("tramite-imprimir"));
            await v.Pantalla.EsperarAsync(t => t.Contains("No se agregó la CURP al ticket"), "que no entró al ticket");
            Assert.Empty(await TicketAsync(v));
            // El cursor, en «Agregar la CURP al ticket»: otro Enter lo vuelve a intentar, no imprime otra vez.
            await VentaConCopia.EsperarAsync(() => Enfocado(pagina) == "#tramite-cobrar-de-nuevo", "el cursor en «Agregar la CURP al ticket»");

            // F12 no lo deja ir sin cobrarla, y dice cómo.
            await TeclaAsync(v, "F12", null);
            Assert.True(await TramiteAbiertoAsync(v));
            Assert.Contains("La CURP no entró al ticket: «Agregar la CURP al ticket», o Esc para cerrar sin cobrarla.", await TextoAsync(v));

            // Ya hay producto: «Agregar la CURP al ticket» la cobra sin imprimir otra vez.
            await ConElProductoCurpAsync();
            await v.Pantalla.OprimirAsync(await v.Pantalla.PorIdAsync("tramite-cobrar-de-nuevo"));
            await v.Pantalla.EsperarAsync(t => t.Contains("ya está en el ticket"), "la CURP en el ticket");
            Assert.Contains("CURP", Assert.Single(await TicketAsync(v)));
            Assert.Single(panel.Impresos);
            await TeclaAsync(v, "F12", null);
            Assert.False(await TramiteAbiertoAsync(v));
            Assert.Empty(v.Pantalla.Errores);
        }
        finally
        {
            await using var db = servicio.Base();
            foreach (var configuracion in await db.ConfiguracionesSucursal.ToListAsync())
                if (rapidos.TryGetValue(configuracion.SucursalId, out var antes))
                    configuracion.Rapidos = antes;
            await db.SaveChangesAsync();
        }
    }

    [Fact]
    public async Task Esc_dos_veces_con_el_cursor_en_la_pagina_oficial_cierra_el_tramite()
    {
        var panel = new PanelDeTramitesFalso();
        await using var v = await AbrirAsync(panel);
        await EnterAsync(v, "/curp");
        await v.Pantalla.Dispatcher.InvokeAsync(() => panel.Atrapa!.Cargo());

        // F12 desde la página, sin documento: la caja dice que primero se termine; el trámite sigue.
        await v.Pantalla.Dispatcher.InvokeAsync(() => panel.Atrapa!.Tecla("F12"));
        await v.Pantalla.EsperarAsync(t => t.Contains("Primero termina el trámite"), "el aviso de F12");
        Assert.True(await TramiteAbiertoAsync(v));

        // La primera Esc es de la página (cierra sus listas): la caja dice cómo terminar y el trámite sigue.
        var atrapa = panel.Atrapa!;
        Assert.False(await v.Pantalla.Dispatcher.InvokeAsync(() => atrapa.Tecla("Escape")));
        await v.Pantalla.EsperarAsync(t => t.Contains("Esc otra vez para terminar el trámite"), "el aviso de la primera Esc");
        Assert.True(await TramiteAbiertoAsync(v));
        Assert.False(panel.Cerrado);

        // Dos seguidas (la caja no dependa de lo que tardó en pintarse lo de arriba): se cierra.
        var tomadas = await v.Pantalla.Dispatcher.InvokeAsync(() => (atrapa.Tecla("Escape"), atrapa.Tecla("Escape")));
        Assert.True(tomadas.Item1 || tomadas.Item2);

        await VentaConCopia.EsperarAsync(() => panel.Cerrado, "que se cierre el panel");
        Assert.False(await TramiteAbiertoAsync(v));
        Assert.Empty(v.Pantalla.Errores);
    }

    // ── La CURP escaneada o tecleada en la caja (2026-12-08; inventadas, con su dígito bien calculado) ──

    private const string CurpInventada = "XXXX800101HDFBCD05";

    /// <summary>El QR de la CURP impresa de RENAPO, inventado: la CURP y luego los datos de la persona.</summary>
    private const string QrInventado = CurpInventada + "||INVENTADO|INVENTADA|NOMBRE INVENTADO|HOMBRE|01/01/1980|CIUDAD DE MEXICO|09|";

    [Fact]
    public async Task Escanear_la_curp_en_la_venta_abre_su_tramite_y_la_copia_sin_buscarla_ni_ensenarla()
    {
        var panel = new PanelDeTramitesFalso();
        await using var v = await AbrirAsync(panel);

        await EnterAsync(v, QrInventado, delLector: true);

        Assert.True(await TramiteAbiertoAsync(v));
        Assert.Equal(new Uri("https://www.gob.mx/curp/"), panel.Abierta);
        Assert.Equal(CurpInventada, panel.TextoCopiado);
        var texto = await TextoAsync(v);
        Assert.Contains("La CURP está copiada: pégala con Ctrl+V en la página oficial y da Enter. Se borra del portapapeles al terminar.", texto);
        Assert.Contains("Ctrl+K la copia otra vez", texto);
        // Ni la CURP ni lo demás del QR se ven, ni van al ticket.
        Assert.DoesNotContain("XXXX", texto);
        Assert.DoesNotContain("INVENTAD", texto);
        Assert.Empty(await TicketAsync(v));

        // Otra vez con el trámite abierto (el cliente trae otra): va a ese, no abre otro.
        await EnterAsync(v, "XXXX050615MPLRNTA4", delLector: true);
        Assert.Equal("XXXX050615MPLRNTA4", panel.TextoCopiado);
        Assert.Contains("CURP · T-0001", await TextoAsync(v));
        // Se copió otra cosa encima: Ctrl+K, desde la caja y desde la página, la vuelve a copiar.
        panel.TextoCopiado = "otra cosa";
        await TeclaAsync(v, "Ctrl+K", null);
        Assert.Equal("XXXX050615MPLRNTA4", panel.TextoCopiado);
        panel.TextoCopiado = "otra cosa";
        await v.Pantalla.Dispatcher.InvokeAsync(() => panel.Atrapa!.Tecla("Ctrl+K"));
        await VentaConCopia.EsperarAsync(() => panel.TextoCopiado == "XXXX050615MPLRNTA4", "la CURP otra vez en el portapapeles");

        // Al terminar se quita del portapapeles, y el registro no la tiene.
        await TeclaAsync(v, "Escape", null);
        await VentaConCopia.EsperarAsync(() => panel.Cerrado, "que se cierre el panel");
        Assert.Null(panel.TextoCopiado);
        var anotado = await AnotadoAsync("Trámite T-0001");
        Assert.DoesNotContain("XXXX", anotado);
        Assert.DoesNotContain("INVENTAD", anotado);
        Assert.Empty(v.Pantalla.Errores);
    }

    [Fact]
    public async Task Teclear_la_curp_en_el_cuadro_y_Enter_abre_su_tramite_y_lo_que_no_cuadra_se_dice()
    {
        var panel = new PanelDeTramitesFalso();
        await using var v = await AbrirAsync(panel);

        // En minúsculas, como se teclea, y con el último dígito mal.
        await EnterAsync(v, "xxxx800101hdfbcd06");

        Assert.True(await TramiteAbiertoAsync(v));
        Assert.Equal("XXXX800101HDFBCD06", panel.TextoCopiado);
        Assert.Contains("El último dígito no cuadra: revisa la CURP. Está copiada por si de todos modos quieres buscarla.", await TextoAsync(v));
        Assert.DoesNotContain("XXXX", await TextoAsync(v));
        Assert.Empty(await TicketAsync(v));
        Assert.Empty(v.Pantalla.Errores);
    }

    /// <summary>
    /// Sugerencia de la revisión de #387: con «Servicios» abierto (un panel que se deja), una CURP leída (caja.js la manda a la venta con el
    /// cursor en su botón) cierra ese panel y abre el trámite con ella, copiada. Con un panel que no se deja (F2), la prueba de abajo.
    /// </summary>
    [Fact]
    public async Task Con_servicios_abierto_la_curp_lo_cierra_y_abre_su_tramite_copiada()
    {
        await ConElProductoCurpAsync();
        var panel = new PanelDeTramitesFalso();
        await using var v = await AbrirAsync(panel);
        await EnterAsync(v, "/servicios");
        await v.Pantalla.PorIdAsync("servicio-curp");

        await EnterAsync(v, CurpInventada, delLector: true);

        await v.Pantalla.EsperarAsync(t => t.Contains("CURP · T-0001"), "el trámite");
        Assert.Equal(CurpInventada, panel.TextoCopiado);
        var texto = await TextoAsync(v);
        Assert.Contains("La CURP está copiada", texto);
        Assert.DoesNotContain("XXXX", texto);
        Assert.Empty(v.Pantalla.Errores);
    }

    /// <summary>
    /// La CURP por el puerto con «Servicios» abierto (revisión de #387, K1): caja.js contesta «curp» (la manda a la venta por Escaneado
    /// y luego dice que la recibió). Configuración › Acerca de › Lector la cuenta como usada, la venta es la que dice que la recibió, y
    /// el registro no anota «no se usó» (antes caía en «la página no contestó»: cada CURP de la hora pico, como un código perdido).
    /// </summary>
    [Fact]
    public async Task Por_el_puerto_con_servicios_abierto_la_curp_se_cuenta_como_usada_y_el_registro_no_dice_que_no_se_uso()
    {
        await ConElProductoCurpAsync();
        var panel = new PanelDeTramitesFalso();
        var puertos = new PuertosDeMentira();
        await using var lector = new LectorPorPuerto(new AjustesLector("COM3"), null, puertos, reintento: TimeSpan.FromMilliseconds(30));
        await using var v = await VentaConCopia.AbrirAsync(servicio, _baseLocal, fondoAparte: true, registro: Registro, tramites: panel,
            archivos: new ArchivosDeTramites(Path.Combine(_carpeta, "tramites")), lector: lector);
        long? suNumero = null;
        await using var entrega = new EntregaDelLector(lector, async (codigo, id) =>
        {
            // Como caja.js con un panel abierto y una CURP (entregarDelPuerto): a la venta por Escaneado. El acuse de la venta
            // (LectorRecibido) lo da la prueba después, para ver que la entrega no la dio por recibida antes.
            await v.Pantalla.Dispatcher.InvokeAsync(() => v.Venta.Escaneado(codigo, null, null, true));
            suNumero = id;
            return "curp";
        }, Registro);
        entrega.Iniciar();
        lector.Iniciar();
        await VentaConCopia.EsperarAsync(() => lector.Estado.Situacion == SituacionLector.Listo, "el puerto abierto");
        await EnterAsync(v, "/servicios");
        await v.Pantalla.PorIdAsync("servicio-curp");

        puertos.Abierto!.Mandar(CurpInventada + "\r");

        await v.Pantalla.EsperarAsync(t => t.Contains("CURP · T-0001"), "el trámite");
        await VentaConCopia.EsperarAsync(() => lector.Ultimas.FirstOrDefault()?.Entrega is not null, "la entrega anotada");
        var lectura = lector.Ultimas[0];
        Assert.True(lectura.Usada);
        Assert.StartsWith("a la venta, como una CURP", lectura.Entrega);
        Assert.Equal(0, lector.SinUsar);
        // La recibe cuando la venta lo dice, no la entrega.
        Assert.True(lector.HayEnCamino, "La entrega dio por recibida la CURP antes que la venta.");
        await v.Pantalla.Dispatcher.InvokeAsync(() => v.Venta.LectorRecibido(suNumero!.Value));
        Assert.False(lector.HayEnCamino);
        Assert.Equal(CurpInventada, panel.TextoCopiado);
        var anotado = File.Exists(Registro.ArchivoDeHoy) ? File.ReadAllText(Registro.ArchivoDeHoy) : "";
        Assert.DoesNotContain("no se usó", anotado);
        Assert.DoesNotContain("la página no contestó", anotado);
        Assert.DoesNotContain("XXXX", anotado);
        Assert.Empty(v.Pantalla.Errores);
    }

    [Fact]
    public async Task Con_F2_abierto_la_curp_no_abre_su_tramite_lo_dice_y_no_se_recuerda()
    {
        var panel = new PanelDeTramitesFalso();
        await using var v = await AbrirAsync(panel);
        await TeclaAsync(v, "F2", null);
        await v.Pantalla.EsperarAsync(t => t.Contains("Impresiones por cobrar") || t.Contains("impresiones"), "F2");

        await EnterAsync(v, CurpInventada, delLector: true);

        Assert.False(await TramiteAbiertoAsync(v));
        Assert.Null(panel.Abierta);
        Assert.Null(panel.TextoCopiado);
        var texto = await TextoAsync(v);
        Assert.Contains("Primero termina aquí", texto);
        Assert.DoesNotContain("XXXX", texto);
        Assert.Empty(v.Pantalla.Errores);
    }

    [Fact]
    public async Task Un_producto_con_el_mismo_codigo_que_una_curp_gana_el_producto()
    {
        // Nadie da de alta un producto con un código de CURP, pero si existe, manda (se revisa en la copia, sin la red).
        const string codigo = "XXXX720229HPLSTR06";
        await using (var db = servicio.Base())
        {
            if (!await db.CodigosBarras.AnyAsync(c => c.Codigo == codigo))
            {
                var variante = await db.Variantes.FirstAsync(v => v.Producto!.Nombre == "Trámite" && v.Descripcion == "CURP");
                var presentacion = await db.Presentaciones.FirstAsync(p => p.VarianteId == variante.Id && p.EsBase);
                db.CodigosBarras.Add(new CodigoBarras { Codigo = codigo, PresentacionId = presentacion.Id, Origen = OrigenCodigo.Interno });
                await db.SaveChangesAsync();
            }
        }
        await servicio.CatalogoAlDiaAsync();
        var panel = new PanelDeTramitesFalso();
        await using var v = await AbrirAsync(panel);

        await EnterAsync(v, codigo, delLector: true);

        await VentaConCopia.EsperarAsync(() => VentaConCopia.RenglonesAsync(v.Pantalla).Result.Count == 1, "el producto en el ticket");
        Assert.False(await TramiteAbiertoAsync(v));
        Assert.Null(panel.TextoCopiado);
        Assert.Empty(v.Pantalla.Errores);
    }

    // ── C1 (revisión de #387): una CURP escaneada con un trámite ya abierto, según cómo va ──

    /// <summary>Abre «/curp» con el panel de mentiras y deja la página cargada.</summary>
    private static async Task AbrirLaCurpAsync(VentaConCopia v, PanelDeTramitesFalso panel)
    {
        await EnterAsync(v, "/curp");
        await v.Pantalla.Dispatcher.InvokeAsync(() => panel.Atrapa!.Cargo());
    }

    [Fact]
    public async Task Con_la_curp_de_antes_entregada_otra_curp_la_termina_como_F1_y_abre_la_nueva_con_ella()
    {
        await ConElProductoCurpAsync();
        var panel = new PanelDeTramitesFalso();
        await using var v = await AbrirAsync(panel);
        await AbrirLaCurpAsync(v, panel);
        await v.Pantalla.Dispatcher.InvokeAsync(() => panel.DescargarAsync());
        await v.Pantalla.EsperarAsync(t => t.Contains("Documento listo"), "el documento");
        await v.Pantalla.OprimirAsync(await v.Pantalla.PorIdAsync("tramite-imprimir"));
        await v.Pantalla.EsperarAsync(t => t.Contains("ya está en el ticket"), "la CURP en el ticket");

        await EnterAsync(v, CurpInventada, delLector: true);

        await v.Pantalla.EsperarAsync(t => t.Contains("CURP · T-0002"), "el trámite nuevo");
        Assert.Equal(CurpInventada, panel.TextoCopiado);
        Assert.Contains("La CURP está copiada", await TextoAsync(v));
        // El de antes se terminó como con F1: su renglón se queda sin cobrar.
        Assert.Contains("CURP", Assert.Single(await TicketAsync(v)));
        Assert.Contains("Trámite T-0001 · CURP · impreso", await AnotadoAsync("Trámite T-0001"));
        Assert.Empty(v.Pantalla.Errores);
    }

    // ── Una sola apertura a la vez (propuesta (b), 2026-12-09). Mientras el trámite de antes se cierra (su perfil se limpia, hasta
    //    EsperaDelCierre), AbrirTramiteAsync espera; una segunda llamada en ese rato abría otro trámite más, y el primero quedaba
    //    huérfano: su folio sin línea en el registro y su CURP sin quitar. Aquí el cierre es lento hasta que la prueba lo suelta. ──

    /// <summary>Otra inventada, con su dígito bien (nacida en 2005 en Puebla).</summary>
    private const string OtraCurpInventada = "XXXX050615MPLRNTA4";

    private static int Aperturas(PanelDeTramitesFalso panel) => panel.Pedido.Count(p => p.StartsWith("abrir ", StringComparison.Ordinal));

    /// <summary>El folio del trámite que se ve («CURP · T-0003» → 3); 0 si no hay.</summary>
    private static async Task<int> FolioALaVistaAsync(VentaConCopia v) =>
        System.Text.RegularExpressions.Regex.Match(await TextoAsync(v), @"CURP · T-(\d{4})") is { Success: true } m ? int.Parse(m.Groups[1].Value) : 0;

    /// <summary>
    /// Lo que se pide al final de cada secuencia: una sola apertura nueva, el trámite que se ve se termina (Esc), cada folio usado tiene su
    /// línea en el registro, ninguna CURP en el registro ni en lo pedido al panel, y el portapapeles queda vacío.
    /// </summary>
    private async Task RevisarAlFinalAsync(VentaConCopia v, PanelDeTramitesFalso panel, int aperturasAntes)
    {
        Assert.Equal(1, Aperturas(panel) - aperturasAntes);
        var folio = await FolioALaVistaAsync(v);
        Assert.True(folio > 0, "No quedó ningún trámite a la vista.");
        await TeclaAsync(v, "Escape", null);
        await VentaConCopia.EsperarAsync(() => File.Exists(Registro.ArchivoDeHoy) && File.ReadAllText(Registro.ArchivoDeHoy).Contains($"Trámite T-{folio:0000} ·"),
            $"la línea de T-{folio:0000}");
        var anotado = File.ReadAllText(Registro.ArchivoDeHoy);
        for (var n = 1; n <= folio; n++)
            Assert.True(anotado.Contains($"Trámite T-{n:0000} ·"), $"El folio T-{n:0000} se usó sin su línea en el registro.");
        Assert.DoesNotContain("XXXX", anotado);
        Assert.DoesNotContain(panel.Pedido, p => p.Contains("XXXX", StringComparison.Ordinal));
        Assert.Null(panel.TextoCopiado);
        Assert.Empty(v.Pantalla.Errores);
    }

    /// <summary>Un trámite de la CURP abierto y en su página; desde aquí, el cierre del panel es lento hasta que se suelte.</summary>
    private static async Task<int> UnoAbiertoConCierreLentoAsync(VentaConCopia v, PanelDeTramitesFalso panel)
    {
        await AbrirLaCurpAsync(v, panel);
        panel.CierreLento = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        return Aperturas(panel);
    }

    /// <summary>El de la CURP entregado (impreso y en el ticket); desde aquí, el cierre del panel es lento hasta que se suelte.</summary>
    private static async Task<int> UnoEntregadoConCierreLentoAsync(VentaConCopia v, PanelDeTramitesFalso panel)
    {
        await AbrirLaCurpAsync(v, panel);
        await v.Pantalla.Dispatcher.InvokeAsync(() => panel.DescargarAsync());
        await v.Pantalla.EsperarAsync(t => t.Contains("Documento listo"), "el documento");
        await v.Pantalla.OprimirAsync(await v.Pantalla.PorIdAsync("tramite-imprimir"));
        await v.Pantalla.EsperarAsync(t => t.Contains("ya está en el ticket"), "la CURP en el ticket");
        panel.CierreLento = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        return Aperturas(panel);
    }

    /// <summary>Suelta el cierre lento, espera lo que se pidió y un momento más (lo que la venta siga haciendo).</summary>
    private static async Task SoltarYEsperarAsync(PanelDeTramitesFalso panel, params Task[] pedidas)
    {
        await Task.Delay(200);
        panel.CierreLento!.SetResult();
        foreach (var pedida in pedidas)
            await pedida;
        await Task.Delay(200);
    }

    [Theory]
    [InlineData("Alt+2")]
    [InlineData("/curp")]
    public async Task Esc_y_la_tecla_del_tramite_dos_veces_mientras_se_cierra_el_de_antes_abren_uno_solo(string tecla)
    {
        await ConElProductoCurpAsync();
        var panel = new PanelDeTramitesFalso();
        await using var v = await AbrirAsync(panel);
        var antes = await UnoAbiertoConCierreLentoAsync(v, panel);

        await TeclaAsync(v, "Escape", null);
        Task Oprimir() => tecla.StartsWith('/') ? EnterAsync(v, tecla) : TeclaAsync(v, tecla);
        await SoltarYEsperarAsync(panel, Oprimir(), Oprimir());

        await RevisarAlFinalAsync(v, panel, antes);
    }

    [Fact]
    public async Task Esc_la_tecla_y_una_curp_mientras_se_cierra_el_de_antes_abren_uno_con_esa_curp()
    {
        await ConElProductoCurpAsync();
        var panel = new PanelDeTramitesFalso();
        await using var v = await AbrirAsync(panel);
        var antes = await UnoAbiertoConCierreLentoAsync(v, panel);

        await TeclaAsync(v, "Escape", null);
        await SoltarYEsperarAsync(panel, TeclaAsync(v, "Alt+2"), EnterAsync(v, CurpInventada, delLector: true));

        Assert.Equal(CurpInventada, panel.TextoCopiado);
        await RevisarAlFinalAsync(v, panel, antes);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Entregado_y_dos_curp_mientras_se_cierra_abren_uno_con_la_ultima_sin_aviso(bool laMisma)
    {
        await ConElProductoCurpAsync();
        var panel = new PanelDeTramitesFalso();
        await using var v = await AbrirAsync(panel);
        var antes = await UnoEntregadoConCierreLentoAsync(v, panel);
        var segunda = laMisma ? CurpInventada : OtraCurpInventada;

        await SoltarYEsperarAsync(panel, EnterAsync(v, CurpInventada, delLector: true), EnterAsync(v, segunda, delLector: true));

        // La última que se escaneó (como con el trámite ya en su página), y nada que diga que una no se usó.
        Assert.Equal(segunda, panel.TextoCopiado);
        Assert.DoesNotContain("no se usó", await TextoAsync(v));
        await RevisarAlFinalAsync(v, panel, antes);
    }

    [Fact]
    public async Task Una_curp_y_la_tecla_mientras_se_cierra_el_de_antes_abren_uno_con_esa_curp()
    {
        await ConElProductoCurpAsync();
        var panel = new PanelDeTramitesFalso();
        await using var v = await AbrirAsync(panel);
        var antes = await UnoAbiertoConCierreLentoAsync(v, panel);

        await TeclaAsync(v, "Escape", null);
        await SoltarYEsperarAsync(panel, EnterAsync(v, CurpInventada, delLector: true), TeclaAsync(v, "Alt+2"));

        Assert.Equal(CurpInventada, panel.TextoCopiado);
        await RevisarAlFinalAsync(v, panel, antes);
    }

    [Fact]
    public async Task Otra_curp_con_el_tramite_ya_creado_y_el_panel_abriendo_es_la_que_se_queda_copiada()
    {
        await ConElProductoCurpAsync();
        var panel = new PanelDeTramitesFalso { AperturaLenta = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously) };
        await using var v = await AbrirAsync(panel);

        var primera = EnterAsync(v, CurpInventada, delLector: true);
        await v.Pantalla.EsperarAsync(t => t.Contains("CURP · T-0001"), "el trámite");
        await EnterAsync(v, OtraCurpInventada, delLector: true);
        panel.AperturaLenta.SetResult();
        await primera;
        await Task.Delay(200);

        Assert.Equal(OtraCurpInventada, panel.TextoCopiado);
        await RevisarAlFinalAsync(v, panel, 0);
    }

    [Fact]
    public async Task Con_el_panel_que_nunca_termina_de_abrir_Esc_y_la_tecla_abren_otro()
    {
        // Lo que ordena las aperturas se suelta en cuanto el trámite está a la vista, no cuando el panel abre.
        await ConElProductoCurpAsync();
        var panel = new PanelDeTramitesFalso { AperturaLenta = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously) };
        await using var v = await AbrirAsync(panel);
        _ = TeclaAsync(v, "Alt+2");
        await v.Pantalla.EsperarAsync(t => t.Contains("CURP · T-0001"), "el trámite");

        await TeclaAsync(v, "Escape", null);
        _ = TeclaAsync(v, "Alt+2");

        await v.Pantalla.EsperarAsync(t => t.Contains("CURP · T-0002"), "el siguiente");
        Assert.Equal(2, Aperturas(panel));
        panel.AperturaLenta.SetResult();
    }

    [Fact]
    public async Task Si_la_venta_se_va_mientras_se_cierra_el_de_antes_no_abre_otro_ni_toma_folio()
    {
        // P2: la apertura que esperaba el cierre no sigue sobre la pantalla que venga después.
        await ConElProductoCurpAsync();
        var panel = new PanelDeTramitesFalso();
        var v = await AbrirAsync(panel);
        var antes = await UnoAbiertoConCierreLentoAsync(v, panel);

        await TeclaAsync(v, "Escape", null);
        var otra = TeclaAsync(v, "Alt+2");
        await Task.Delay(200);
        var yendose = v.Pantalla.Dispatcher.InvokeAsync(async () => await v.Venta.DisposeAsync());
        await Task.Delay(200);
        panel.CierreLento!.SetResult();
        await otra;
        await yendose;
        await Task.Delay(300);

        Assert.Equal(antes, Aperturas(panel));
        var anotado = File.Exists(Registro.ArchivoDeHoy) ? File.ReadAllText(Registro.ArchivoDeHoy) : "";
        Assert.DoesNotContain("T-0002", anotado);
        // Ni un folio tomado en silencio: el siguiente de esta caja sigue siendo el 2 (el 1 fue el de antes).
        Assert.Equal(2, await v.Contingencia.SiguienteTramiteAsync());
        await v.DisposeAsync();
    }

    // ── P1 (2026-12-09): el aviso de la CURP que no cuadra se queda aunque cargue la página ──

    [Fact]
    public async Task La_curp_que_no_cuadra_sigue_avisando_despues_de_que_carga_la_pagina()
    {
        // P1 desde la venta: el aviso se queda aunque la página cargue (antes, Cargo() lo borraba).
        await ConElProductoCurpAsync();
        var panel = new PanelDeTramitesFalso();
        await using var v = await AbrirAsync(panel);

        await EnterAsync(v, "XXXX800101HDFBCD06", delLector: true);
        await v.Pantalla.EsperarAsync(t => t.Contains("CURP · T-0001"), "el trámite");
        await v.Pantalla.Dispatcher.InvokeAsync(() => panel.Atrapa!.Cargo());

        var texto = await TextoAsync(v);
        Assert.Contains("El último dígito no cuadra", texto);
        Assert.Contains("La CURP está copiada", texto);
        Assert.DoesNotContain("XXXX", texto);
    }

    [Fact]
    public async Task Con_el_documento_aqui_sin_entregar_o_imprimiendose_la_curp_no_se_usa_ni_se_recuerda_y_se_dice_por_que()
    {
        await ConElProductoCurpAsync();
        var panel = new PanelDeTramitesFalso();
        await using var v = await AbrirAsync(panel);
        await AbrirLaCurpAsync(v, panel);
        await v.Pantalla.Dispatcher.InvokeAsync(() => panel.DescargarAsync());
        await v.Pantalla.EsperarAsync(t => t.Contains("Documento listo"), "el documento");

        // Listo, sin entregar.
        await EnterAsync(v, CurpInventada, delLector: true);

        Assert.Null(panel.TextoCopiado);
        Assert.Contains("Primero termina el trámite: imprime o comparte el documento", await TextoAsync(v));
        Assert.Contains("CURP · T-0001", await TextoAsync(v));

        // Imprimiéndose.
        panel.ImpresionLenta = new TaskCompletionSource();
        // Sin esperar el clic: la hoja se queda en camino hasta soltarla.
        var imprimiendo = v.Pantalla.OprimirAsync(await v.Pantalla.PorIdAsync("tramite-imprimir"));
        await EnterAsync(v, CurpInventada, delLector: true);
        Assert.Null(panel.TextoCopiado);
        await v.Pantalla.EsperarAsync(t => t.Contains("se está imprimiendo: espera a que salga"), "el aviso de que imprime");
        panel.ImpresionLenta.SetResult();
        await imprimiendo;
        await v.Pantalla.EsperarAsync(t => t.Contains("ya está en el ticket"), "la CURP en el ticket");
        Assert.DoesNotContain("XXXX", await TextoAsync(v));
        Assert.Empty(v.Pantalla.Errores);
    }

    [Fact]
    public async Task Todavia_en_la_pagina_la_curp_se_copia_para_ese_tramite_y_la_barra_lo_dice_en_cada_estado()
    {
        var panel = new PanelDeTramitesFalso();
        await using var v = await AbrirAsync(panel);
        var estados = new (string Nombre, Func<Task> Llevar)[]
        {
            ("en la página", () => Task.CompletedTask),
            ("no contestó", () => v.Pantalla.Dispatcher.InvokeAsync(() => panel.Atrapa!.NoCargo(FallaDeLaPagina.NoContesta, "ConnectionAborted, HTTP 0"))),
            ("sin internet", () => v.Pantalla.Dispatcher.InvokeAsync(() => panel.Atrapa!.NoCargo(FallaDeLaPagina.SinInternet))),
            ("tras una caída del panel", () => v.Pantalla.Dispatcher.InvokeAsync(() => panel.SeCae())),
            ("no abrió el PDF", async () =>
            {
                panel.PaginasDelPdf = null;
                await v.Pantalla.Dispatcher.InvokeAsync(() => panel.DescargarAsync());
                panel.PaginasDelPdf = 1;
            }),
            ("en Edge", async () => await v.Pantalla.OprimirAsync(await v.Pantalla.BotonAsync("Abrir en el navegador"))),
        };
        foreach (var (nombre, llevar) in estados)
        {
            await AbrirLaCurpAsync(v, panel);
            await llevar();
            Assert.Contains("CURP · T-", await TextoAsync(v));
            panel.TextoCopiado = null;

            await EnterAsync(v, CurpInventada, delLector: true);

            Assert.True(CurpInventada == panel.TextoCopiado, $"{nombre}: no se copió");
            var texto = await TextoAsync(v);
            Assert.True(texto.Contains("La CURP está copiada"), $"{nombre}: la barra no lo dice");
            Assert.DoesNotContain("XXXX", texto);
            await TeclaAsync(v, "Escape", null);
            await VentaConCopia.EsperarAsync(() => panel.Cerrado, $"{nombre}: que se cierre");
        }
        Assert.Empty(v.Pantalla.Errores);
    }

    /// <summary>
    /// Revisión de #387: ya entregado, otra descarga se rechaza y la barra dice qué hacer si el cliente lo necesita otra vez; después F1
    /// (desde la página), Esc (desde la caja) y F12 (desde la página) siguen sirviendo como siempre.
    /// </summary>
    [Fact]
    public async Task Ya_entregado_la_otra_descarga_se_rechaza_dice_que_hacer_y_F1_Esc_y_F12_siguen_sirviendo()
    {
        await ConElProductoCurpAsync();
        var panel = new PanelDeTramitesFalso();
        await using var v = await AbrirAsync(panel);
        foreach (var tecla in new[] { "F1", "Escape", "F12" })
        {
            await EnterAsync(v, "/curp");
            await v.Pantalla.Dispatcher.InvokeAsync(() => panel.Atrapa!.Cargo());
            await v.Pantalla.Dispatcher.InvokeAsync(() => panel.DescargarAsync());
            await v.Pantalla.EsperarAsync(t => t.Contains("Documento listo"), $"{tecla}: el documento");
            await v.Pantalla.OprimirAsync(await v.Pantalla.PorIdAsync("tramite-imprimir"));
            await v.Pantalla.EsperarAsync(t => t.Contains("ya está en el ticket"), $"{tecla}: la CURP en el ticket");

            Assert.Null(await v.Pantalla.Dispatcher.InvokeAsync(() => panel.Atrapa!.DondeGuardar(".pdf", "application/pdf")));
            await v.Pantalla.EsperarAsync(t => t.Contains("Para otra copia, «Imprimir» otra vez; para bajarlo de nuevo, F1 (o Esc) y abre otro trámite."),
                $"{tecla}: qué hacer");

            if (tecla == "Escape")
                await TeclaAsync(v, "Escape", null);
            else
                Assert.True(await v.Pantalla.Dispatcher.InvokeAsync(() => panel.Atrapa!.Tecla(tecla)));
            await VentaConCopia.EsperarAsync(() => panel.Cerrado, $"{tecla}: que se cierre el panel");
            Assert.False(await TramiteAbiertoAsync(v));
            if (tecla == "F12")
                await v.Pantalla.EsperarAsync(t => t.Contains("Pagó con") || t.Contains("Cobrar"), "F12: el cobro");
        }
        Assert.Empty(v.Pantalla.Errores);
    }

    [Fact]
    public async Task F1_con_la_curp_entregada_termina_el_tramite_y_deja_la_venta_y_sin_entregar_dice_por_que()
    {
        // El dueño (2026-12-08): en la hora pico, CURP tras CURP, «F1» y la siguiente. Desde la caja y desde la página oficial.
        await ConElProductoCurpAsync();
        var panel = new PanelDeTramitesFalso();
        await using var v = await AbrirAsync(panel);
        await EnterAsync(v, "/curp");
        await v.Pantalla.Dispatcher.InvokeAsync(() => panel.Atrapa!.Cargo());
        var atrapa = panel.Atrapa!;

        // Sin entregar: F1 no lo termina y dice lo que ya dice el guardia; ni desde la caja ni desde la página.
        await TeclaAsync(v, "F1", null);
        await v.Pantalla.EsperarAsync(t => t.Contains("Primero termina el trámite"), "el aviso de F1 desde la caja");
        Assert.True(await TramiteAbiertoAsync(v));
        await v.Pantalla.Dispatcher.InvokeAsync(() => v.Venta.Tecla("Escape", null));
        await EnterAsync(v, "/curp");
        await v.Pantalla.Dispatcher.InvokeAsync(() => panel.Atrapa!.Cargo());
        atrapa = panel.Atrapa!;
        Assert.True(await v.Pantalla.Dispatcher.InvokeAsync(() => atrapa.Tecla("F1")));
        await v.Pantalla.EsperarAsync(t => t.Contains("Primero termina el trámite"), "el aviso de F1 desde la página");
        Assert.True(await TramiteAbiertoAsync(v));
        Assert.False(panel.Cerrado);
        // La barra todavía no nombra F1: no serviría.
        Assert.DoesNotContain("F1 o Esc termina el trámite", await TextoAsync(v));

        // Entregada (impresa y en el ticket): la barra lo dice, y F1 desde la página lo termina y deja la venta, sin cobrar.
        await v.Pantalla.Dispatcher.InvokeAsync(() => panel.DescargarAsync());
        await v.Pantalla.EsperarAsync(t => t.Contains("Documento listo"), "el documento");
        await v.Pantalla.OprimirAsync(await v.Pantalla.PorIdAsync("tramite-imprimir"));
        await v.Pantalla.EsperarAsync(t => t.Contains("ya está en el ticket"), "la CURP en el ticket");
        Assert.Contains("F1 o Esc termina el trámite; F12 cobra.", await TextoAsync(v));
        Assert.True(await v.Pantalla.Dispatcher.InvokeAsync(() => panel.Atrapa!.Tecla("F1")));

        await VentaConCopia.EsperarAsync(() => panel.Cerrado, "que se cierre el panel");
        Assert.False(await TramiteAbiertoAsync(v));
        Assert.Contains("CURP", Assert.Single(await TicketAsync(v)));

        // La siguiente, desde la caja: F1 la termina igual, y su renglón se suma al ticket sin cobrar.
        await EnterAsync(v, "/curp");
        await v.Pantalla.Dispatcher.InvokeAsync(() => panel.Atrapa!.Cargo());
        await v.Pantalla.Dispatcher.InvokeAsync(() => panel.DescargarAsync());
        await v.Pantalla.EsperarAsync(t => t.Contains("Documento listo"), "el segundo documento");
        await v.Pantalla.OprimirAsync(await v.Pantalla.PorIdAsync("tramite-imprimir"));
        await v.Pantalla.EsperarAsync(t => t.Contains("ya está en el ticket"), "la segunda CURP en el ticket");
        await TeclaAsync(v, "F1", null);

        await VentaConCopia.EsperarAsync(() => panel.Cerrado, "que se cierre el segundo panel");
        Assert.False(await TramiteAbiertoAsync(v));
        Assert.Contains("CURP", Assert.Single(await TicketAsync(v)));
        Assert.Contains("2", (await TicketAsync(v))[0]);
        Assert.Empty(v.Pantalla.Errores);
    }

    /// <summary>
    /// Revisión de la rama junta (2026-11-06): cambiar de usuario con un trámite abierto y volver a entrar antes de que se limpie su perfil.
    /// La pantalla que se iba soltaba las teclas al terminar de limpiarse, ya con la nueva encima: el escaneo y F12 dejaban de hacer
    /// algo, sin ningún aviso, hasta volver a cargar.
    /// </summary>
    [Fact]
    public async Task La_venta_que_se_va_con_un_tramite_suelta_las_teclas_antes_de_esperar_su_limpieza()
    {
        var panel = new PanelDeTramitesFalso();
        var pagina = new PaginaQueContesta();
        await using var v = await AbrirAsync(panel, pagina);
        await EnterAsync(v, "/curp");
        panel.CierreLento = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var yendose = v.Pantalla.Dispatcher.InvokeAsync(async () => await v.Venta.DisposeAsync());
        await Task.Delay(500);

        Assert.Contains(pagina.Llamadas, l => l.Funcion == "quitar");
        Assert.False(panel.Cerrado);
        panel.CierreLento.SetResult();
        await yendose;
    }

    [Fact]
    public async Task Otro_tramite_enseguida_espera_a_que_se_limpie_el_perfil_del_de_antes()
    {
        var panel = new PanelDeTramitesFalso();
        await using var v = await AbrirAsync(panel);
        await EnterAsync(v, "/curp");
        panel.CierreLento = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await TeclaAsync(v, "Escape", null);

        // Esc y /curp enseguida: el nuevo no abre mientras se limpia el de antes.
        var otro = EnterAsync(v, "/curp");
        await Task.Delay(200);
        Assert.Single(panel.Pedido, p => p.StartsWith("abrir ", StringComparison.Ordinal));
        panel.CierreLento.SetResult();
        await otro;

        var pedido = panel.Pedido.ToList();
        Assert.Equal(2, pedido.Count(p => p.StartsWith("abrir ", StringComparison.Ordinal)));
        Assert.True(pedido.IndexOf("cerrado") < pedido.LastIndexOf("abrir https://www.gob.mx/curp/"), string.Join(" | ", pedido));
        Assert.Contains("CURP · T-0002", await TextoAsync(v));
        Assert.Empty(v.Pantalla.Errores);
    }

    [Fact]
    public async Task Si_el_de_antes_no_termina_de_cerrarse_el_nuevo_abre_igual_y_se_anota()
    {
        var espera = TramiteEnCurso.EsperaDelCierre;
        TramiteEnCurso.EsperaDelCierre = TimeSpan.FromMilliseconds(300);
        var panel = new PanelDeTramitesFalso();
        try
        {
            await using var v = await AbrirAsync(panel);
            await EnterAsync(v, "/curp");
            // Limpiar el perfil del de antes no termina nunca (un WebView2 trabado).
            panel.CierreLento = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            await TeclaAsync(v, "Escape", null);

            // /curp otra vez: espera hasta el límite y abre el nuevo; no se queda sin poder abrir trámites hasta reiniciar la caja.
            await EnterAsync(v, "/curp").WaitAsync(TimeSpan.FromSeconds(10));

            Assert.Equal(2, panel.Pedido.Count(p => p.StartsWith("abrir ", StringComparison.Ordinal)));
            Assert.Contains("CURP · T-0002", await TextoAsync(v));
            // Lo anota el trámite de antes (su carpeta se borró igual, tercera revisión), o la venta si ni eso terminó.
            Assert.Contains("no terminó de cerrarse", await AnotadoAsync("no terminó de cerrarse"));
            panel.CierreLento.SetResult();
            Assert.Empty(v.Pantalla.Errores);
        }
        finally
        {
            panel.CierreLento?.TrySetResult();
            TramiteEnCurso.EsperaDelCierre = espera;
        }
    }

    /// <summary>
    /// Tercera revisión: la copia terminó de imprimirse después de cerrar el trámite (Esc mientras la hoja iba a la cola). No entra al ticket
    /// que esté abierto (sería el de otro cliente): la caja dice que no se cobró y cómo cobrarla. Cuarta: el aviso se queda hasta
    /// «Entendido» (otro mensaje o Esc no lo quitan), y después no vuelve, ni al abrir otra vez la venta.
    /// </summary>
    [Fact]
    public async Task Si_termina_de_imprimirse_despues_de_cerrar_el_tramite_no_se_cobra_y_se_dice_como_cobrarla()
    {
        await ConElProductoCurpAsync();
        var panel = new PanelDeTramitesFalso();
        await using var v = await AbrirAsync(panel);
        await EnterAsync(v, "/curp");
        await v.Pantalla.Dispatcher.InvokeAsync(() => panel.Atrapa!.Cargo());
        await v.Pantalla.Dispatcher.InvokeAsync(() => panel.DescargarAsync());
        await v.Pantalla.EsperarAsync(t => t.Contains("Documento listo"), "el documento");
        panel.ImpresionLenta = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var imprimiendo = v.Pantalla.OprimirAsync(await v.Pantalla.PorIdAsync("tramite-imprimir"));
        await TeclaAsync(v, "Escape", null);
        await VentaConCopia.EsperarAsync(() => panel.Cerrado, "que se cierre el panel");
        panel.ImpresionLenta.SetResult();
        await imprimiendo;

        await v.Pantalla.EsperarElementoAsync("copia-tardia-T-0001");
        var aviso = PantallaSinNavegador.Limpio((await v.Pantalla.PorIdAsync("copia-tardia-T-0001")).Texto);
        Assert.StartsWith("La CURP T-0001 terminó de imprimirse a las ", aviso);
        Assert.Contains("después de cerrar el trámite: no se cobró. Si se entregó, cóbrala con Alt+2 › Solo cobrar.", aviso);
        Assert.Empty(await TicketAsync(v));
        Assert.Contains("Trámite T-0001 · CURP: terminó de imprimirse después de cerrar el trámite; no se cobró.",
            await AnotadoAsync("terminó de imprimirse después de cerrar"));

        // Otro mensaje de arriba y Esc no lo quitan.
        await EnterAsync(v, "NOEXISTE-9999");
        await v.Pantalla.EsperarAsync(t => t.Contains("NOEXISTE-9999"), "el mensaje del código que no existe");
        await TeclaAsync(v, "Escape", "");
        Assert.NotNull((await v.Pantalla.LeerAsync()).Elementos.FirstOrDefault(e => e.Id == "copia-tardia-T-0001"));

        // «Entendido»: se va, y no vuelve al abrir la venta otra vez.
        await v.Pantalla.OprimirAsync(await v.Pantalla.PorIdAsync("entendido-T-0001"));
        Assert.Null((await v.Pantalla.LeerAsync()).Elementos.FirstOrDefault(e => e.Id == "copia-tardia-T-0001"));
        Assert.Empty(v.Contingencia.CopiasTardias());
        Assert.Empty(v.Pantalla.Errores);
    }

    /// <summary>
    /// Cuarta revisión: la pantalla ya no estaba cuando la copia terminó de imprimirse (se volvió a cargar, o la caja se cerró a medias): el
    /// aviso se guardó en la base de la caja y sale al abrir la venta, hasta «Entendido»; después ya no.
    /// </summary>
    [Fact]
    public async Task Si_la_pantalla_ya_no_estaba_el_aviso_de_la_copia_tardia_sale_al_abrir_la_venta_hasta_entendido()
    {
        await ConElProductoCurpAsync();
        var panel = new PanelDeTramitesFalso();
        await using (var v = await AbrirAsync(panel))
        {
            await EnterAsync(v, "/curp");
            await v.Pantalla.Dispatcher.InvokeAsync(() => panel.Atrapa!.Cargo());
            await v.Pantalla.Dispatcher.InvokeAsync(() => panel.DescargarAsync());
            await v.Pantalla.EsperarAsync(t => t.Contains("Documento listo"), "el documento");
            panel.ImpresionLenta = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var imprimiendo = v.Pantalla.OprimirAsync(await v.Pantalla.PorIdAsync("tramite-imprimir"));

            // La pantalla se va (se vuelve a cargar) mientras la hoja va a la cola: el trámite se termina sin cobrarla.
            await v.Pantalla.Dispatcher.InvokeAsync(() => v.Venta.DisposeAsync().AsTask());
            panel.ImpresionLenta.SetResult();
            await imprimiendo;

            await VentaConCopia.EsperarAsync(() => v.Contingencia.CopiasTardias().Count == 1, "el aviso guardado en la base de la caja");
            var guardada = Assert.Single(v.Contingencia.CopiasTardias());
            Assert.Equal(("T-0001", "CURP"), (guardada.Folio, guardada.Tramite));
        }

        // La venta otra vez: el aviso, hasta «Entendido».
        await using (var v = await AbrirAsync(new PanelDeTramitesFalso()))
        {
            await v.Pantalla.EsperarElementoAsync("copia-tardia-T-0001");
            Assert.Contains("La CURP T-0001 terminó de imprimirse a las ", await TextoAsync(v));
            Assert.Empty(await TicketAsync(v));
            await v.Pantalla.OprimirAsync(await v.Pantalla.PorIdAsync("entendido-T-0001"));
            Assert.Null((await v.Pantalla.LeerAsync()).Elementos.FirstOrDefault(e => e.Id == "copia-tardia-T-0001"));
            Assert.Empty(v.Pantalla.Errores);
        }

        // Y ya no sale.
        await using (var v = await AbrirAsync(new PanelDeTramitesFalso()))
            Assert.DoesNotContain("terminó de imprimirse", await TextoAsync(v));
    }

    /// <summary>
    /// Cuarta revisión: Ctrl+U (cambiar de usuario) mientras la CURP se imprime no deja el trámite: lo dice, como F12, y la CURP entra al
    /// ticket al salir la hoja. Abrir otro trámite (Alt+2) tampoco.
    /// </summary>
    [Fact]
    public async Task Ctrl_U_mientras_se_imprime_la_curp_no_la_deja_sin_cobrar()
    {
        await ConElProductoCurpAsync();
        var panel = new PanelDeTramitesFalso();
        await using var v = await AbrirAsync(panel);
        await EnterAsync(v, "/curp");
        await v.Pantalla.Dispatcher.InvokeAsync(() => panel.Atrapa!.Cargo());
        await v.Pantalla.Dispatcher.InvokeAsync(() => panel.DescargarAsync());
        await v.Pantalla.EsperarAsync(t => t.Contains("Documento listo"), "el documento");
        panel.ImpresionLenta = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var imprimiendo = v.Pantalla.OprimirAsync(await v.Pantalla.PorIdAsync("tramite-imprimir"));
        await TeclaAsync(v, "Ctrl+U", null);
        await TeclaAsync(v, "Alt+2", null);

        Assert.True(await TramiteAbiertoAsync(v));
        Assert.False(panel.Cerrado);
        Assert.Contains("La CURP se está imprimiendo: espera a que salga y entre al ticket; luego F12 cobra.", await TextoAsync(v));
        Assert.Contains("CURP · T-0001", await TextoAsync(v));
        panel.ImpresionLenta.SetResult();
        await imprimiendo;
        await v.Pantalla.EsperarAsync(t => t.Contains("ya está en el ticket"), "la CURP en el ticket");
        Assert.Contains("CURP", Assert.Single(await TicketAsync(v)));
        Assert.Empty(v.Contingencia.CopiasTardias());
        Assert.Empty(v.Pantalla.Errores);
    }

    [Fact]
    public async Task En_Edge_el_pdf_descargado_se_elige_en_la_caja()
    {
        await ConElProductoCurpAsync();
        var panel = new PanelDeTramitesFalso();
        var pagina = new PaginaQueContesta();
        await using var v = await AbrirAsync(panel, pagina);
        await EnterAsync(v, "/curp");
        await v.Pantalla.Dispatcher.InvokeAsync(() => panel.Atrapa!.NoCargo(FallaDeLaPagina.NoContesta));
        await v.Pantalla.EsperarAsync(t => t.Contains("La página no contesta"), "que la página no contestó");
        // Enter es «Reintentar».
        await VentaConCopia.EsperarAsync(() => Enfocado(pagina) == "#tramite-reintentar", "el cursor en «Reintentar»");

        await v.Pantalla.OprimirAsync(await v.Pantalla.BotonAsync("Abrir en el navegador"));

        await v.Pantalla.EsperarElementoAsync("tramite-elegir-pdf");
        await VentaConCopia.EsperarAsync(() => Enfocado(pagina) == "#tramite-elegir-pdf", "el cursor en «Elegir el PDF descargado»");
        Assert.Contains("al imprimirlo o compartirlo, lo borra de Descargas", await TextoAsync(v));
        Assert.Null((await v.Pantalla.LeerAsync()).Elementos.FirstOrDefault(e => e.Id == "tramite-cobrar"));
        var descargas = Path.Combine(_carpeta, "Descargas");
        Directory.CreateDirectory(descargas);
        panel.CarpetaDeDescargas = descargas;
        panel.Descargado = Path.Combine(descargas, "CURP_PEPJ800101HPLRRN09.pdf");
        await File.WriteAllBytesAsync(panel.Descargado, PanelDeTramitesFalso.Pdf);
        await v.Pantalla.OprimirAsync(await v.Pantalla.PorIdAsync("tramite-elegir-pdf"));
        await v.Pantalla.EsperarAsync(t => t.Contains("Documento listo"), "el documento elegido");
        // Se ve antes de entregarlo: todavía no se borra, y la caja dice cuál va a borrar.
        Assert.True(File.Exists(panel.Descargado));
        Assert.Contains("la caja borra de Descargas «CURP_PEPJ800101HPLRRN09.pdf»", await TextoAsync(v));
        await v.Pantalla.OprimirAsync(await v.Pantalla.PorIdAsync("tramite-imprimir"));
        await v.Pantalla.EsperarAsync(t => t.Contains("ya está en el ticket"), "la CURP en el ticket");
        Assert.Equal([("T-0001 · CURP", 1, "EPSON WF-6590 Series")], panel.Impresos);
        Assert.False(File.Exists(panel.Descargado));
        Assert.Contains("Se borró de Descargas: «CURP_PEPJ800101HPLRRN09.pdf».", await TextoAsync(v));
        Assert.Empty(v.Pantalla.Errores);
    }

    /// <summary>Los tickets en espera que no se pudieron leer: a pantalla qué hacer, y el texto de .NET al registro (auditoría 2026-11-04).</summary>
    [Fact]
    public async Task Los_tickets_en_espera_que_no_se_leen_no_ensenan_el_error_crudo()
    {
        var almacen = new AlmacenLocal(_baseLocal);
        await almacen.EscribirAsync(l => l.GuardarJson("espera", "\"no es una lista\""));

        await using var v = await AbrirAsync();

        await v.Pantalla.EsperarAsync(t => t.Contains("No se pudieron leer los tickets en espera de esta caja: avisa al dueño."), "el aviso");
        Assert.DoesNotContain("LineNumber", await TextoAsync(v));
        Assert.Contains("LineNumber", File.ReadAllText(Registro.ArchivoDeHoy));
    }

    [Fact]
    public async Task Sin_el_producto_curp_cobra_lo_de_su_rapido()
    {
        // En una base sin el código CURP (aquí se quita si ya se puso): lo del rápido «CURP», 10 impresiones.
        await SinElProductoCurpAsync();
        var panel = new PanelDeTramitesFalso();
        await using var v = await AbrirAsync(panel);
        await EnterAsync(v, "/curp");
        await v.Pantalla.Dispatcher.InvokeAsync(() => panel.Atrapa!.Cargo());
        await v.Pantalla.Dispatcher.InvokeAsync(() => panel.DescargarAsync());
        await v.Pantalla.EsperarAsync(t => t.Contains("Documento listo"), "el documento");

        await v.Pantalla.OprimirAsync(await v.Pantalla.PorIdAsync("tramite-whatsapp"));

        await v.Pantalla.EsperarAsync(t => t.Contains("ya está en el ticket"), "lo del rápido en el ticket");
        Assert.StartsWith("10 ", Assert.Single(await TicketAsync(v)));
        Assert.EndsWith(Path.Combine("T-0001", "CURP.pdf"), panel.Copiado);
        Assert.Empty(v.Pantalla.Errores);
    }
}
