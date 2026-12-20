using System.Net.Http.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using PapeleriaPos.Datos;
using PapeleriaPos.Impresion;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Interfaz.Componentes;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Importacion;
using PapeleriaPos.Nucleo.Inventario;
using PapeleriaPos.Nucleo.Ventas;
using PapeleriaPos.Pruebas.Datos;
using PapeleriaPos.Pruebas.Servicio;
using PapeleriaPos.Servicio;

namespace PapeleriaPos.Pruebas.Interfaz;

/// <summary>
/// El «Interruptor con eleventa» en la caja, sin navegador (terminar el puente, sección 6; maquetas 1, 6, 7 y 9), solo con el teclado: la
/// franja arriba de «Agregar inventario» con Alt+E (el aviso en la misma franja, Enter lo prende, Esc no; «Leyendo eleventa…» y Esc la
/// cancela), lo que pasa si se apaga a media captura (no se guarda, lo tecleado se queda y se prende otra vez sin el aviso; en la ficha, también
/// qué cambió allá mientras estuvo apagado), el renglón de
/// Configuración › Inventario con «Apagar ahora» y su pregunta si otra caja está capturando, y las tarjetas de Inventario, siempre a la vista
/// con su etiqueta. Los datos son inventados.
/// </summary>
public sealed class InterruptorEnPantallaTests
{
    private sealed class NavegacionDePrueba : NavigationManager
    {
        public NavegacionDePrueba() => Initialize("http://localhost/", "http://localhost/");

        protected override void NavigateToCore(string uri, bool forceLoad)
        {
        }
    }

    private sealed record Tienda(ServicioDePrueba Servicio, LecturaParaPrenderDePrueba Lectura, ClienteCaja Cliente, HttpClient Http, CajaDto Caja,
        ServiceProvider Servicios, PaginaQueContesta Pagina, SesionDto Cajero, SesionDto Encargado, SesionDto Dueno) : IAsyncDisposable
    {
        public ModuloCaja Modulo => Servicios.GetRequiredService<ModuloCaja>();

        public async ValueTask DisposeAsync()
        {
            await Servicios.DisposeAsync();
            await Servicio.DisposeAsync();
        }
    }

    /// <summary>El piloto que puede prender el interruptor (lee y escribe, con la opción de la PC), con la lectura de antes de mentiras.</summary>
    private static async Task<Tienda> TiendaAsync(LecturaParaPrenderDePrueba? lectura = null)
    {
        lectura ??= new LecturaParaPrenderDePrueba();
        var servicio = await ServicioDePrueba.CrearAsync(s => s.AddSingleton<ILecturaParaPrender>(lectura),
            ("Eleventa:Activo", "true"), ("Eleventa:Escribir", "true"), ("Eleventa:CatalogoDesdeElPos", "true"));
        var http = servicio.Fabrica.CreateClient();
        var caja = (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single();
        var conexion = new ConexionCaja { Servicio = new Uri("http://localhost/"), CajaId = caja.Id };
        var cliente = new ClienteCaja(servicio.Fabrica.CreateClient(), conexion);
        var pagina = new PaginaQueContesta();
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
        return new Tienda(servicio, lectura, cliente, http, caja, servicios, pagina, await cliente.EntrarAsync("cajero", "1111"),
            await cliente.EntrarAsync("encargado", "2222"), await cliente.EntrarAsync("dueno", "3333"));
    }

    private static async Task<PantallaSinNavegador> InventarioAsync(Tienda t, SesionDto quien, TareaInventario? inicial = null)
    {
        var p = new PantallaSinNavegador(t.Servicios);
        await p.AbrirAsync<Inventario>(new()
        {
            [nameof(Inventario.Caja)] = t.Caja,
            [nameof(Inventario.Sesion)] = quien,
            [nameof(Inventario.Acceso)] = new PermisosDePagina(quien, null),
            [nameof(Inventario.EtiquetasPorImprimir)] = new EtiquetasPorImprimir(),
            [nameof(Inventario.TareaInicial)] = inicial,
            [nameof(Inventario.AgregarVisto)] = new AgregarInventarioVisto(),
        });
        return p;
    }

    private static async Task<InterruptorDto> ComoEstaAsync(Tienda t) => (await t.Http.GetFromJsonAsync<InterruptorDto>($"api/cajas/{t.Caja.Id}/interruptor"))!;

    /// <summary>Alt+E, como la manda la caja a la franja que está (ModuloCaja.AltE).</summary>
    private static Task AltEAsync(Tienda t, PantallaSinNavegador p) => p.Dispatcher.InvokeAsync(async () =>
    {
        Assert.NotNull(t.Modulo.AltE);
        await t.Modulo.AltE!();
    });

    /// <summary>Un producto de mercancía por pieza con su código, que eleventa ya tiene.</summary>
    private static async Task<(Guid Variante, string Codigo)> ProductoAsync(Tienda t)
    {
        var opciones = await t.Cliente.OpcionesCatalogoAsync();
        var codigo = $"IP{Guid.NewGuid():N}"[..14];
        var ficha = await t.Cliente.GuardarProductoAsync(new SolicitudGuardarProducto(t.Encargado.UsuarioId, t.Caja.SucursalId,
            new FichaProductoDto(null, "Cuaderno del interruptor", opciones.Departamentos[0].Id, null, TipoProducto.Mercancia, Impuesto.Iva16, null, true, false,
            [
                new VarianteFichaDto(null, "", UnidadBase.Pieza, true, [new PresentacionFichaDto(null, "Pieza", 1000, true, [new CodigoFichaDto(codigo)])],
                    [new PrecioFichaDto(null, 1000, 3000)]),
            ])));
        await using (var db = t.Servicio.Base())
        {
            var id = ficha.Variantes[0].Id!.Value;
            db.MapeosImportacion.Add(new MapeoImportacion { Origen = "eleventa", Entidad = nameof(Variante), IdOrigen = "611", IdNuevo = id });
            db.EnviosAEleventa.RemoveRange(await db.EnviosAEleventa.Where(e => e.VarianteId == id).ToListAsync());
            await db.SaveChangesAsync();
        }
        await t.Servicio.CatalogoAlDiaAsync();
        return (ficha.Variantes[0].Id!.Value, codigo);
    }

    [Fact]
    public async Task En_agregar_inventario_alt_e_ensena_el_aviso_en_la_franja_enter_lee_eleventa_y_lo_prende()
    {
        await using var t = await TiendaAsync(new LecturaParaPrenderDePrueba { Soltar = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously) });
        await using var p = await InventarioAsync(t, t.Cajero, TareaInventario.Agregar);

        // Apagado: la franja lo dice, con su tecla, y la pantalla se ve pero no agrega (maqueta 1a).
        await p.EsperarAsync(t => t.Contains("Interruptor con eleventa: apagado. Eleventa manda: lo de esta pantalla se hace allá."), "la franja apagada");
        var franja = await p.PorIdAsync("interruptor");
        Assert.True(franja.Atributos.ContainsKey("data-interruptor"), "caja.js manda Alt+E a la franja que tiene data-interruptor");
        Assert.True(franja.Atributos.ContainsKey("data-esc"), "Esc en la franja es suyo: no cierra la pantalla");
        Assert.Contains("Prenderlo", (await p.PorIdAsync("interruptor-boton")).Texto);
        Assert.Contains("Con el interruptor apagado no se agrega aquí: préndelo arriba (Alt+E), o hazlo en eleventa.", await p.TextoAsync());

        // Alt+E: el aviso de la sección 6, tal cual, en la misma franja y con el cursor en ella. Esc no lo prende.
        var antes = t.Pagina.Llamadas.Count;
        await AltEAsync(t, p);
        var aviso = await p.PorIdAsync("interruptor-aviso");
        foreach (var renglon in TextosDelInterruptor.Aviso)
            Assert.Contains(renglon, PantallaSinNavegador.Limpio(aviso.Texto));
        Assert.Contains("Enter lo prende · Esc no", await p.TextoAsync());
        Assert.Contains(t.Pagina.Llamadas.Skip(antes), l => l.Funcion == "enfocar" && l.Argumentos?[0] as string == "#interruptor");
        await p.TeclaAsync("interruptor", "Escape");
        Assert.DoesNotContain((await p.LeerAsync()).Elementos, e => e.Id == "interruptor-aviso");
        Assert.Equal(0, t.Lectura.Lecturas);
        Assert.Equal(EstadoDelInterruptor.Apagado, (await ComoEstaAsync(t)).Estado);

        // Otra vez, y Enter: «Leyendo eleventa…» mientras lee; en cuanto termina, prendido (el cajero tiene «Agregar inventario»).
        await AltEAsync(t, p);
        await p.TeclaAsync("interruptor", "Enter");
        await p.EsperarAsync(t => t.Contains(TextosDelInterruptor.Leyendo), "la lectura");
        Assert.Contains("Esc cancela", await p.TextoAsync());
        t.Lectura.Soltar!.SetResult();
        await p.EsperarAsync(t => t.Contains("Prendido: no modifiques nada en eleventa. Desde las"), "la franja prendida");
        Assert.Contains("Apagarlo", (await p.PorIdAsync("interruptor-boton")).Texto);
        Assert.DoesNotContain("Con el interruptor apagado no se agrega aquí", await p.TextoAsync());
        Assert.Equal(EstadoDelInterruptor.Prendido, (await ComoEstaAsync(t)).Estado);

        // Alt+E prendido lo apaga sin preguntar (nadie más está capturando).
        await AltEAsync(t, p);
        await p.EsperarAsync(t => t.Contains("Interruptor con eleventa: apagado."), "la franja apagada otra vez");
        Assert.NotEqual(EstadoDelInterruptor.Prendido, (await ComoEstaAsync(t)).Estado);
        Assert.Empty(p.Errores);
    }

    [Fact]
    public async Task Esc_mientras_lee_eleventa_no_lo_prende()
    {
        await using var t = await TiendaAsync(new LecturaParaPrenderDePrueba { Soltar = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously) });
        await using var p = await InventarioAsync(t, t.Cajero, TareaInventario.Agregar);
        await p.EsperarAsync(t => t.Contains("Interruptor con eleventa: apagado."), "la franja apagada");

        await AltEAsync(t, p);
        await p.TeclaAsync("interruptor", "Enter");
        await p.EsperarAsync(t => t.Contains(TextosDelInterruptor.Leyendo), "la lectura");
        await p.TeclaAsync("interruptor", "Escape");
        await p.EsperarAsync(t => t.Contains("Interruptor con eleventa: apagado."), "de regreso, apagado");
        t.Lectura.Soltar!.SetResult();
        await Task.Delay(300);

        Assert.Equal(EstadoDelInterruptor.Apagado, (await ComoEstaAsync(t)).Estado);
        Assert.Empty(p.Errores);
    }

    [Fact]
    public async Task Si_se_apaga_a_media_captura_no_se_guarda_lo_tecleado_se_queda_y_se_prende_otra_vez_sin_el_aviso()
    {
        await using var t = await TiendaAsync();
        var (variante, codigo) = await ProductoAsync(t);
        await using var p = await InventarioAsync(t, t.Encargado, TareaInventario.Agregar);
        await p.EsperarAsync(t => t.Contains("Interruptor con eleventa: apagado."), "la franja apagada");
        await AltEAsync(t, p);
        await p.TeclaAsync("interruptor", "Enter");
        await p.EsperarAsync(t => t.Contains("Prendido: no modifiques nada en eleventa."), "prendido");
        await p.EscribirAsync("codigo-compra", codigo);
        await p.TeclaAsync("codigo-compra", "Enter");
        await p.EsperarElementoAsync("agregar-cantidad");
        await p.EscribirAsync("agregar-cantidad", "5");
        // El encargado ve los costos, y el producto todavía no tiene: lo escribe.
        await p.EscribirAsync("agregar-costo", "20");

        // Mientras se capturaba, el dueño lo apagó desde otra caja.
        Assert.True((await t.Http.PostAsJsonAsync($"api/cajas/{t.Caja.Id}/interruptor/apagar",
            new SolicitudApagarInterruptor(t.Dueno.UsuarioId, AunqueSeUse: true))).IsSuccessStatusCode);
        await p.OprimirAsync(await p.PorIdAsync("agregar-guardar"));

        // No se guardó, lo dice cuándo y por qué, y lo tecleado sigue ahí (maqueta 7a).
        var seApago = await p.EsperarElementoAsync("se-apago");
        Assert.Equal("true", seApago.Atributos.ContainsKey("data-esc") ? "true" : "false");
        Assert.StartsWith("No se guardó: Dueño de prueba apagó el interruptor a las", PantallaSinNavegador.Limpio((await p.PorIdAsync("se-apago-texto")).Texto));
        Assert.Equal("5", (await p.PorIdAsync("agregar-cantidad")).Atributos.GetValueOrDefault("value"));
        await using (var db = t.Servicio.Base())
            Assert.False(await db.EntradasInventario.AnyAsync(e => e.VarianteId == variante));

        // Enter: lo prende otra vez sin repetir el aviso (quien capturaba ya lo vio), y falta guardar.
        var lecturas = t.Lectura.Lecturas;
        await p.TeclaAsync("se-apago", "Enter");
        await p.EsperarAsync(t => t.Contains("Ya está prendido otra vez"), "prendido otra vez");
        Assert.DoesNotContain((await p.LeerAsync()).Elementos, e => e.Id == "interruptor-aviso");
        Assert.Equal(lecturas + 1, t.Lectura.Lecturas);
        Assert.Equal("5", (await p.PorIdAsync("agregar-cantidad")).Atributos.GetValueOrDefault("value"));
        await p.OprimirAsync(await p.PorIdAsync("agregar-guardar"));
        await p.EsperarAsync(t => t.Contains("Listo: +5"), "lo agregado");
        await using var lectura = t.Servicio.Base();
        Assert.True(await lectura.EntradasInventario.AnyAsync(e => e.VarianteId == variante));
        // Lo prendió otra vez el encargado, desde «Agregar inventario».
        Assert.Contains(await lectura.Bitacora.AsNoTracking().Where(b => b.UsuarioId == t.Encargado.UsuarioId).Select(b => b.Detalle).ToListAsync(),
            d => d.StartsWith("Interruptor con eleventa · prendido · en «Agregar inventario», otra vez", StringComparison.Ordinal));
        Assert.Empty(p.Errores);
    }

    [Fact]
    public async Task En_la_ficha_si_se_apaga_a_media_captura_al_prenderlo_otra_vez_dice_que_cambio_alla_y_se_queda_lo_tecleado()
    {
        await using var t = await TiendaAsync();
        var (variante, codigo) = await ProductoAsync(t);
        Assert.True((await t.Http.PostAsJsonAsync($"api/cajas/{t.Caja.Id}/interruptor/prender",
            new SolicitudPrenderInterruptor(t.Encargado.UsuarioId, PantallaDelInterruptor.Productos))).IsSuccessStatusCode);
        await using var p = new PantallaSinNavegador(t.Servicios);
        await p.AbrirAsync<Productos>(new()
        {
            [nameof(Productos.Caja)] = t.Caja,
            [nameof(Productos.Sesion)] = t.Encargado,
            [nameof(Productos.Acceso)] = new PermisosDePagina(t.Encargado, null),
            [nameof(Productos.Estado)] = new ProductosVistos { Texto = codigo },
            [nameof(Productos.Etiquetas)] = new EtiquetasPorImprimir(),
        });
        await p.EsperarAsync(t => t.Contains("Últimos movimientos") && t.Contains("Cuaderno del interruptor"), "el detalle");
        await p.OprimirAsync(await p.BotonAsync("Editar"));
        await p.EsperarElementoAsync("ficha-precio");
        async Task GuardarAsync() =>
            await p.DispararAsync(await p.PorIdAsync("ficha-campos"), "onkeydown", new KeyboardEventArgs { Key = "Enter", CtrlKey = true });

        async Task<long> PrecioGuardadoAsync()
        {
            await using var db = t.Servicio.Base();
            return (await db.Precios.AsNoTracking().SingleAsync(x => x.VarianteId == variante)).PrecioCentavos;
        }

        // Prendido, el precio de lo de eleventa se cambia aquí.
        await p.DispararAsync(await p.PorIdAsync("ficha-precio"), "onchange", new ChangeEventArgs { Value = "32" });

        // Mientras se capturaba, el dueño lo apagó desde otra caja, y la lectura trajo de eleventa otro precio.
        Assert.True((await t.Http.PostAsJsonAsync($"api/cajas/{t.Caja.Id}/interruptor/apagar",
            new SolicitudApagarInterruptor(t.Dueno.UsuarioId, AunqueSeUse: true))).IsSuccessStatusCode);
        await using (var db = t.Servicio.Base())
        {
            (await db.Precios.SingleAsync(x => x.VarianteId == variante)).PrecioCentavos = 3500;
            await db.SaveChangesAsync();
        }
        await t.Servicio.CatalogoAlDiaAsync();
        await GuardarAsync();

        // No se guardó, y lo tecleado sigue ahí (maqueta 7a).
        await p.EsperarElementoAsync("se-apago");
        Assert.Equal("32", (await p.PorIdAsync("ficha-precio")).Valor);
        Assert.Equal(3500, await PrecioGuardadoAsync());

        // Enter lo prende otra vez: dice qué cambió allá mientras estuvo apagado, se queda lo tecleado y falta guardar (maqueta 7b).
        await p.TeclaAsync("se-apago", "Enter");
        var otraVez = PantallaSinNavegador.Limpio((await p.EsperarElementoAsync("ficha-otra-vez")).Texto);
        Assert.Contains("Ya está prendido otra vez.", otraVez);
        Assert.Contains("en eleventa le cambiaron el precio: de $30.00 a $35.00. Se quedó lo que tecleaste, $32", otraVez);
        Assert.Contains("guarda con Ctrl+Enter", otraVez);
        Assert.Equal("32", (await p.PorIdAsync("ficha-precio")).Valor);
        Assert.Equal(3500, await PrecioGuardadoAsync());

        // Ctrl+Enter guarda lo tecleado.
        await GuardarAsync();
        await p.EsperarAsync(t => t.Contains("Guardado: las cajas ya lo venden así."), "el guardado");
        Assert.Equal(3200, await PrecioGuardadoAsync());
        Assert.Empty(p.Errores);
    }

    [Fact]
    public async Task En_configuracion_queda_un_solo_renglon_y_apagar_ahora_pregunta_si_otra_caja_esta_capturando()
    {
        await using var t = await TiendaAsync();
        Guid otra;
        await using (var db = t.Servicio.Base())
        {
            var caja2 = db.Cajas.Add(new PapeleriaPos.Nucleo.Turnos.Caja { SucursalId = t.Caja.SucursalId, Nombre = "Caja de prueba 2", Serie = "IP" }).Entity;
            await db.SaveChangesAsync();
            otra = caja2.Id;
        }
        Assert.True((await t.Http.PostAsJsonAsync($"api/cajas/{t.Caja.Id}/interruptor/prender",
            new SolicitudPrenderInterruptor(t.Encargado.UsuarioId, PantallaDelInterruptor.Productos))).IsSuccessStatusCode);
        Assert.True((await t.Http.PostAsJsonAsync($"api/cajas/{otra}/interruptor/latido", new LatidoDelInterruptor(PantallaDelInterruptor.RecibirConFactura)))
            .IsSuccessStatusCode);
        var p = new PantallaSinNavegador(t.Servicios);
        await using var _ = p;
        await p.AbrirAsync<Configuracion>(new()
        {
            [nameof(Configuracion.Caja)] = t.Caja,
            [nameof(Configuracion.Sesion)] = t.Dueno,
            [nameof(Configuracion.AlCambiar)] = new EventCallback(null, (Action)(() => { })),
            [nameof(Configuracion.AlNoGuardar)] = new EventCallback<string>(null, (Action<string>)(_ => { })),
        });
        await p.EsperarAsync(t => !t.Contains("Cargando…"), "lo guardado");
        await p.OprimirAsync(await p.PorIdAsync("cfg-inventario"));

        // Un solo renglón, de solo lectura, en lugar de los dos de antes (maqueta 9a).
        var texto = PantallaSinNavegador.Limpio(await p.TextoAsync());
        Assert.DoesNotContain("Quién manda en el catálogo", texto);
        Assert.DoesNotContain("Recibir mercancía en el POS", texto);
        Assert.Contains("Mandar los conteos a eleventa", texto);
        var ahora = PantallaSinNavegador.Limpio((await p.PorIdAsync("aj-interruptor-ahora")).Texto);
        Assert.StartsWith("Ahora: prendido desde las", ahora);
        Assert.Contains(", por Encargado de prueba; se apaga solo a las", ahora);
        Assert.Contains("Caja de prueba 2, en «Recibir con factura»", ahora);
        Assert.Contains("lo apaga quien puede prenderlo", texto);

        // «Apagar ahora» con otra caja capturando: lo dice y pregunta (maqueta 9b). Escape cancela.
        await p.OprimirAsync(await p.PorIdAsync("aj-interruptor-apagar"));
        var confirmar = await p.EsperarElementoAsync("aj-interruptor-confirmar");
        Assert.True(confirmar.Atributos.ContainsKey("data-esc"));
        Assert.StartsWith("Caja de prueba 2 está capturando en «Recibir con factura».", PantallaSinNavegador.Limpio((await p.PorIdAsync("aj-interruptor-en-uso")).Texto));
        Assert.Contains("Enter lo apaga de todos modos · Escape cancela", await p.TextoAsync());
        await p.TeclaAsync("aj-interruptor-confirmar", "Escape");
        Assert.Equal(EstadoDelInterruptor.Prendido, (await ComoEstaAsync(t)).Estado);

        // Enter lo apaga de todos modos.
        await p.OprimirAsync(await p.PorIdAsync("aj-interruptor-apagar"));
        await p.EsperarElementoAsync("aj-interruptor-confirmar");
        await p.TeclaAsync("aj-interruptor-confirmar", "Enter");
        await p.EsperarAsync(t => PantallaSinNavegador.Limpio(t).Contains("Lo apagó Dueño de prueba a las"), "apagado");
        Assert.Equal(EstadoDelInterruptor.Apagado, (await ComoEstaAsync(t)).Estado);
        Assert.DoesNotContain((await p.LeerAsync()).Elementos, e => e.Id == "aj-interruptor-apagar");
        Assert.Empty(p.Errores);
    }

    [Fact]
    public async Task En_inventario_las_tarjetas_del_interruptor_se_ven_siempre_con_su_etiqueta()
    {
        await using var t = await TiendaAsync();
        await using (var p = await InventarioAsync(t, t.Encargado))
        {
            await p.EsperarElementoAsync("tarea-Agregar");
            // Las cinco tarjetas de sus pantallas, también apagado (M8); «Abrir un paquete» llegó con el PR 4, y los ajustes siguen en eleventa.
            foreach (var tarea in new[] { "Agregar", "Recibir", "Paquete", "Compras", "Factura" })
                Assert.Contains("interruptor apagado", (await p.PorIdAsync($"tarea-{tarea}")).Texto);
            var elementos = (await p.LeerAsync()).Elementos;
            Assert.DoesNotContain(elementos, e => e.Id is "tarea-Ajustes" or "tarea-Mermas");
            Assert.Contains("cada pantalla lo prende arriba (Alt+E)", await p.TextoAsync());
        }

        var prendido = (await (await t.Http.PostAsJsonAsync($"api/cajas/{t.Caja.Id}/interruptor/prender",
            new SolicitudPrenderInterruptor(t.Encargado.UsuarioId, PantallaDelInterruptor.Productos))).Content.ReadFromJsonAsync<InterruptorDto>())!;
        await using (var p = await InventarioAsync(t, t.Encargado))
        {
            await p.EsperarElementoAsync("tarea-Agregar");
            Assert.Contains($"interruptor prendido hasta las {TextosDelInterruptor.Hora(prendido.SeApagaLocal!.Value)}", (await p.PorIdAsync("tarea-Agregar")).Texto);
        }
    }

    /// <summary>Contesta como la caja principal, pero tarda: como prender mientras eleventa tarda en leerse.</summary>
    private sealed class TardaEnContestar(TimeSpan tarda) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage solicitud, CancellationToken ct)
        {
            await Task.Delay(tarda, ct);
            return new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new InterruptorDto(true, EstadoDelInterruptor.Prendido, null, null, "Prueba", null, true, 0, null, null, [])),
            };
        }
    }

    /// <summary>
    /// Prender lee eleventa completo antes de contestar, hasta su espera (120 s), y si eleventa no contesta se prende con aviso (M7). La caja lo pide
    /// por el cliente de las llamadas largas: con el tope de lo interactivo (15 s) se cortaría antes, con «no contestó a tiempo».
    /// </summary>
    [Fact]
    public async Task Prender_no_se_corta_con_el_tope_de_lo_interactivo()
    {
        var conexion = new ConexionCaja { Servicio = new Uri("http://localhost/"), CajaId = Guid.NewGuid() };
        var tarda = new TardaEnContestar(TimeSpan.FromMilliseconds(600));
        using var interactivo = new HttpClient(tarda, disposeHandler: false) { Timeout = TimeSpan.FromMilliseconds(150) };
        using var largas = new HttpClient(tarda, disposeHandler: false) { Timeout = Timeout.InfiniteTimeSpan };
        var solicitud = new SolicitudPrenderInterruptor(Guid.NewGuid(), PantallaDelInterruptor.Productos);

        // Con el tope de lo interactivo, se corta.
        await Assert.ThrowsAsync<ErrorCaja>(() =>
            new ClienteCaja(interactivo, conexion).PrenderInterruptorAsync(conexion.CajaId!.Value, solicitud, CancellationToken.None));

        // Por el cliente de las llamadas largas (el de fondo, en la caja), espera la lectura y lo prende.
        var prendido = await new ClienteCaja(interactivo, conexion, largas: largas)
            .PrenderInterruptorAsync(conexion.CajaId!.Value, solicitud, CancellationToken.None);
        Assert.Equal((EstadoDelInterruptor.Prendido, true), (prendido.Estado, prendido.SinLeer));
    }

    [Fact]
    public async Task En_productos_alt_e_prende_el_interruptor_y_recarga_los_candados_de_la_ficha_sin_perder_lo_tecleado()
    {
        await using var t = await TiendaAsync();
        var (_, codigo) = await ProductoAsync(t);
        await using var p = new PantallaSinNavegador(t.Servicios);
        await p.AbrirAsync<Productos>(new()
        {
            [nameof(Productos.Caja)] = t.Caja,
            [nameof(Productos.Sesion)] = t.Encargado,
            [nameof(Productos.Acceso)] = new PermisosDePagina(t.Encargado, null),
            [nameof(Productos.Estado)] = new ProductosVistos { Texto = codigo },
            [nameof(Productos.Etiquetas)] = new EtiquetasPorImprimir(),
        });
        await p.EsperarAsync(t => t.Contains("Interruptor con eleventa: apagado.") && t.Contains("Cuaderno del interruptor"), "la franja y el detalle");
        await p.OprimirAsync(await p.BotonAsync("Editar"));
        await p.EsperarElementoAsync("ficha-precio");

        // Apagado: el precio de eleventa tiene su candado; el nombre sí se cambia.
        Assert.True((await p.PorIdAsync("ficha-precio")).Desactivado);
        await p.DispararAsync(await p.PorIdAsync("ficha-nombre"), "onchange", new ChangeEventArgs { Value = "Cuaderno renombrado al editar" });

        // Alt+E + Enter en Productos: lee eleventa, lo prende y recarga los candados sin perder el nombre tecleado.
        await AltEAsync(t, p);
        await p.EsperarElementoAsync("interruptor-aviso");
        await p.TeclaAsync("interruptor", "Enter");
        await p.EsperarAsync(t => t.Contains("Prendido: no modifiques nada en eleventa."), "la franja prendida");
        Assert.False((await p.PorIdAsync("ficha-precio")).Desactivado);
        Assert.Equal("Cuaderno renombrado al editar", (await p.PorIdAsync("ficha-nombre")).Valor);

        // Alt+E otra vez: lo apaga y regresa el candado, conservando lo tecleado.
        await AltEAsync(t, p);
        await p.EsperarAsync(t => t.Contains("Interruptor con eleventa: apagado."), "la franja apagada otra vez");
        Assert.True((await p.PorIdAsync("ficha-precio")).Desactivado);
        Assert.Equal("Cuaderno renombrado al editar", (await p.PorIdAsync("ficha-nombre")).Valor);
        Assert.Empty(p.Errores);
    }

    [Fact]
    public async Task En_recibir_mercancia_apagado_no_empieza_a_contar_y_alt_e_lo_abre()
    {
        await using var t = await TiendaAsync();
        await t.Cliente.GuardarProveedorAsync(new SolicitudGuardarProveedor(t.Encargado.UsuarioId, t.Caja.SucursalId,
            new ProveedorDto(null, "Proveedor de prueba", null, null, null)));
        await using var p = await InventarioAsync(t, t.Encargado, TareaInventario.Recibir);

        await p.EsperarAsync(t => t.Contains("Interruptor con eleventa: apagado.") && t.Contains("Con el interruptor apagado no se recibe aquí"), "la franja y el bloqueo");
        Assert.True((await p.BotonAsync("Empezar a contar")).Desactivado);

        await AltEAsync(t, p);
        await p.EsperarElementoAsync("interruptor-aviso");
        await p.TeclaAsync("interruptor", "Enter");
        await p.EsperarAsync(t => t.Contains("Prendido: no modifiques nada en eleventa."), "la franja prendida");
        Assert.DoesNotContain((await p.LeerAsync()).Elementos, e => e.Id == "recibir-sin-interruptor");
        Assert.False((await p.BotonAsync("Empezar a contar")).Desactivado);
        Assert.Empty(p.Errores);
    }

    [Fact]
    public async Task En_compras_y_notas_cerrar_apagado_pide_prender_el_interruptor_y_luego_confirma()
    {
        await using var t = await TiendaAsync();
        var (variante, _) = await ProductoAsync(t);
        var proveedor = await t.Cliente.GuardarProveedorAsync(new SolicitudGuardarProveedor(t.Encargado.UsuarioId, t.Caja.SucursalId,
            new ProveedorDto(null, "Proveedor notas", null, null, null)));
        // Se cuenta la compra con el interruptor prendido y se termina el conteo; luego se apaga antes de capturar la nota y cerrarla.
        Assert.True((await t.Http.PostAsJsonAsync($"api/cajas/{t.Caja.Id}/interruptor/prender",
            new SolicitudPrenderInterruptor(t.Encargado.UsuarioId, PantallaDelInterruptor.RecibirMercancia))).IsSuccessStatusCode);
        var compra = await t.Cliente.AbrirCompraAsync(new SolicitudAbrirCompra(t.Encargado.UsuarioId, t.Caja.SucursalId, proveedor.Id!.Value, "N-600"));
        Guid pieza;
        await using (var db = t.Servicio.Base())
            pieza = (await db.Presentaciones.AsNoTracking().SingleAsync(p => p.VarianteId == variante && p.EsBase)).Id;
        await t.Cliente.ContarAsync(compra.Id, new SolicitudConteo(t.Encargado.UsuarioId, variante, pieza, 4000));
        await t.Cliente.TerminarConteoAsync(compra.Id, t.Encargado.UsuarioId);
        await t.Cliente.RenglonCompraAsync(compra.Id, new SolicitudRenglonCompra(t.Encargado.UsuarioId, null, variante, pieza, 4000, 8000, null));
        Assert.True((await t.Http.PostAsJsonAsync($"api/cajas/{t.Caja.Id}/interruptor/apagar",
            new SolicitudApagarInterruptor(t.Dueno.UsuarioId, AunqueSeUse: true))).IsSuccessStatusCode);

        await using var p = await InventarioAsync(t, t.Encargado, TareaInventario.Compras);
        await p.EsperarAsync(t => t.Contains("Interruptor con eleventa: apagado.") && t.Contains(compra.Folio), "la lista de compras");
        await p.OprimirAsync(await p.ElementoAsync(e => e.Etiqueta == "tr" && e.Texto.Contains(compra.Folio), "el renglón de la compra"));
        await p.EsperarAsync(t => t.Contains("Cerrar la compra"), "la compra abierta");

        // Apagado, «Cerrar la compra» enseña la pregunta de prender (maqueta 6c); Escape cancela.
        await p.OprimirAsync(await p.BotonAsync("Cerrar la compra"));
        var preguntar = await p.EsperarElementoAsync("cerrar-prender");
        Assert.True(preguntar.Atributos.ContainsKey("data-esc"));
        Assert.True((await p.PorIdAsync("cerrar-prender-si")).Atributos.ContainsKey("data-esc"));
        Assert.True((await p.PorIdAsync("cerrar-prender-no")).Atributos.ContainsKey("data-esc"));
        await p.TeclaAsync("cerrar-prender", "Escape");
        Assert.DoesNotContain((await p.LeerAsync()).Elementos, e => e.Id == "cerrar-prender");

        // Enter abre el aviso en la franja; Enter ahí lee eleventa, prende el interruptor y regresa a la confirmación (sin cerrar sola).
        await p.OprimirAsync(await p.BotonAsync("Cerrar la compra"));
        await p.EsperarElementoAsync("cerrar-prender");
        await p.TeclaAsync("cerrar-prender", "Enter");
        await p.EsperarElementoAsync("interruptor-aviso");
        await p.TeclaAsync("interruptor", "Enter");
        await p.EsperarElementoAsync("cerrar-si");
        Assert.Equal(EstadoDelInterruptor.Prendido, (await ComoEstaAsync(t)).Estado);
        await using (var db = t.Servicio.Base())
            Assert.Equal(EstadoCompra.PorCostear, (await db.Compras.AsNoTracking().SingleAsync(c => c.Id == compra.Id)).Estado);

        // Confirmar «Sí, cerrar la compra» la cierra y encola la recepción para eleventa.
        await p.OprimirAsync(await p.PorIdAsync("cerrar-si"));
        await p.EsperarAsync(t => t.Contains("La compra entró al inventario."), "la compra cerrada");
        await using (var db = t.Servicio.Base())
        {
            Assert.Equal(EstadoCompra.Cerrada, (await db.Compras.AsNoTracking().SingleAsync(c => c.Id == compra.Id)).Estado);
            Assert.True(await db.EnviosAEleventa.AnyAsync(e => e.Tipo == TipoEnvioEleventa.Recepcion && e.CompraId == compra.Id));
        }
        Assert.Empty(p.Errores);
    }

    [Fact]
    public async Task En_recibir_con_factura_apagado_recibir_pregunta_prender_o_solo_el_documento()
    {
        await using var t = await TiendaAsync();
        var (_, codigo) = await ProductoAsync(t);
        var f1 = await t.Cliente.ImportarFacturaAsync(new SolicitudImportarFactura(t.Encargado.UsuarioId, t.Caja.SucursalId, "F1.xml",
            Convert.ToBase64String(CfdiDePrueba.Factura(Guid.NewGuid().ToString(), [new(codigo, "CUADERNO", 5, 20m)], folio: "501")), t.Caja.Id));
        var f2 = await t.Cliente.ImportarFacturaAsync(new SolicitudImportarFactura(t.Encargado.UsuarioId, t.Caja.SucursalId, "F2.xml",
            Convert.ToBase64String(CfdiDePrueba.Factura(Guid.NewGuid().ToString(), [new(codigo, "CUADERNO", 3, 20m)], folio: "502")), t.Caja.Id));

        await using var p = await InventarioAsync(t, t.Encargado, TareaInventario.Factura);
        await p.EsperarAsync(t => t.Contains("Interruptor con eleventa: apagado.") && t.Contains("502"), "las facturas");

        // Factura 1: apagado, «Recibir» pregunta (maqueta 4c); Esc cancela, y Alt+D recibe «Solo el documento» sin mover existencias.
        await p.OprimirAsync(await p.ElementoAsync(e => e.Etiqueta == "button" && e.Texto == "Abrir", "abrir F2"));
        await p.EsperarElementoAsync("factura-recibir");
        await p.OprimirAsync(await p.PorIdAsync("factura-recibir"));
        var como = await p.EsperarElementoAsync("factura-como");
        Assert.True(como.Atributos.ContainsKey("data-esc"));
        Assert.True((await p.PorIdAsync("factura-prender")).Atributos.ContainsKey("data-esc"));
        Assert.True((await p.PorIdAsync("factura-solo-documento")).Atributos.ContainsKey("data-esc"));
        await p.TeclaAsync("factura-como", "Escape");
        Assert.DoesNotContain((await p.LeerAsync()).Elementos, e => e.Id == "factura-como");

        await p.OprimirAsync(await p.PorIdAsync("factura-recibir"));
        await p.EsperarElementoAsync("factura-como");
        await p.DispararAsync(await p.PorIdAsync("factura-como"), "onkeydown", new KeyboardEventArgs { Key = "d", AltKey = true });
        await p.EsperarAsync(t => t.Contains("no se movieron las existencias aquí"), "solo el documento");
        await using (var db = t.Servicio.Base())
            Assert.False(await db.EnviosAEleventa.AnyAsync(e => e.Tipo == TipoEnvioEleventa.Recepcion));

        // Regresa a la lista y abre la factura 2: «Prenderlo y recibir aquí» (Enter), Esc en el aviso cancela sin recibir; luego Enter recibe.
        await p.OprimirAsync(await p.BotonAsync("← Facturas"));
        await p.EsperarAsync(t => t.Contains("501"), "la lista");
        var abrir = (await p.LeerAsync()).Elementos.Where(e => e.Etiqueta == "button" && e.Texto == "Abrir").ToList();
        await p.OprimirAsync(abrir[^1]);
        await p.EsperarElementoAsync("factura-recibir");

        await p.OprimirAsync(await p.PorIdAsync("factura-recibir"));
        await p.EsperarElementoAsync("factura-como");
        await p.TeclaAsync("factura-como", "Enter");
        await p.EsperarElementoAsync("interruptor-aviso");
        await p.TeclaAsync("interruptor", "Escape");
        Assert.DoesNotContain((await p.LeerAsync()).Elementos, e => e.Id == "interruptor-aviso");
        Assert.Equal(EstadoDelInterruptor.Apagado, (await ComoEstaAsync(t)).Estado);

        await p.OprimirAsync(await p.PorIdAsync("factura-recibir"));
        await p.EsperarElementoAsync("factura-como");
        await p.TeclaAsync("factura-como", "Enter");
        await p.EsperarElementoAsync("interruptor-aviso");
        await p.TeclaAsync("interruptor", "Enter");
        await p.EsperarAsync(t => t.Contains("Recibida: la mercancía ya está en la existencia"), "recibida aquí");
        Assert.Equal(EstadoDelInterruptor.Prendido, (await ComoEstaAsync(t)).Estado);
        await using (var db = t.Servicio.Base())
            Assert.True(await db.EnviosAEleventa.AnyAsync(e => e.Tipo == TipoEnvioEleventa.Recepcion && e.CompraId == f1.Id));
        Assert.Empty(p.Errores);
    }
}
