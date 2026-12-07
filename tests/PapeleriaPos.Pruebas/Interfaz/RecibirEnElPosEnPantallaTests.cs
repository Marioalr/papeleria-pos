using System.Net.Http.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using PapeleriaPos.Datos;
using PapeleriaPos.Eleventa;
using PapeleriaPos.Impresion;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Interfaz.Componentes;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Importacion;
using PapeleriaPos.Nucleo.Inventario;
using PapeleriaPos.Nucleo.Ventas;
using PapeleriaPos.Pruebas.Servicio;

namespace PapeleriaPos.Pruebas.Interfaz;

/// <summary>
/// «Recibir mercancía en el POS» en la pantalla, solo con el teclado (docs/propuestas/recibir-mercancia-con-eleventa.md, R2; la regla del dueño):
/// el interruptor en Configuración › Inventario, y en el puente con eleventa las salidas de una recepción por revisar, con sus confirmaciones que
/// toman el cursor y se cancelan con Escape. Solo se ofrece quitar lo que eleventa ya no tiene. Los datos son inventados.
/// </summary>
public sealed class RecibirEnElPosEnPantallaTests
{
    private sealed class NavegacionDePrueba : NavigationManager
    {
        public NavegacionDePrueba() => Initialize("http://localhost/", "http://localhost/");

        protected override void NavigateToCore(string uri, bool forceLoad)
        {
        }
    }

    private static async Task<T> Leer<T>(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        return (await r.Content.ReadFromJsonAsync<T>())!;
    }

    private static ServiceProvider Servicios(ServicioDePrueba servicio, CajaDto caja, PaginaQueContesta pagina, LlamadasAlPuente? puente = null)
    {
        var conexion = new ConexionCaja { Servicio = new Uri("http://localhost/"), CajaId = caja.Id };
        return new ServiceCollection()
            .AddSingleton(conexion)
            .AddSingleton(new ClienteCaja(servicio.Fabrica.CreateClient(), conexion))
            .AddSingleton(sp => new ClientePuente(puente is null ? servicio.Fabrica.CreateClient() : servicio.Fabrica.CreateDefaultClient(new Uri("http://localhost/"), puente), conexion, sp.GetRequiredService<ClienteCaja>().Sesion))
            .AddSingleton<IImpresora>(new SinImpresora())
            .AddSingleton<IJSRuntime>(pagina)
            .AddScoped<ModuloCaja>()
            .AddSingleton(new RendimientoCaja())
            .AddSingleton(new InstalacionDeLaCaja(null))
            .AddSingleton<NavigationManager>(new NavegacionDePrueba())
            .BuildServiceProvider();
    }

    /// <summary>
    /// Cuenta lo que la pantalla le pide al puente para una salida (el final de la ruta), y puede detenerlo hasta <see cref="Soltar"/>: así un
    /// segundo clic llega mientras el primero sigue en camino.
    /// </summary>
    private sealed class LlamadasAlPuente(string salida) : DelegatingHandler
    {
        private readonly TaskCompletionSource _suelta = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _cuantas;

        public bool Detener { get; set; }
        public int Cuantas => Volatile.Read(ref _cuantas);
        public void Soltar() => _suelta.TrySetResult();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage solicitud, CancellationToken ct)
        {
            if (solicitud.RequestUri!.AbsolutePath.EndsWith(salida, StringComparison.Ordinal))
            {
                Interlocked.Increment(ref _cuantas);
                if (Detener)
                    await _suelta.Task.WaitAsync(ct);
            }
            return await base.SendAsync(solicitud, ct);
        }
    }

    /// <summary>
    /// Enter en un botón como lo hace el navegador: primero su keydown; si no lo detiene, sube a la confirmación que lo contiene; y luego el
    /// clic del botón.
    /// </summary>
    private static async Task EnterEnUnBotonAsync(PantallaSinNavegador p, string boton, string confirmacion)
    {
        var suyo = await p.PorIdAsync(boton);
        var tecla = new KeyboardEventArgs { Key = "Enter" };
        if (suyo.Eventos.ContainsKey("onkeydown"))
            await p.DispararAsync(suyo, "onkeydown", tecla);
        if (suyo.Atributos.GetValueOrDefault("__internal_stopPropagation_onkeydown") is not true)
            await p.DispararAsync(await p.PorIdAsync(confirmacion), "onkeydown", tecla);
        await p.DispararAsync(suyo, "onclick", new MouseEventArgs());
    }

    /// <summary>Una recepción de dos productos que eleventa no tomó: de uno («borrada»), porque ya no lo tiene.</summary>
    private static async Task<(Guid Envio, Guid Borrada, Guid Sigue)> RecepcionPorRevisarAsync(ServicioDePrueba servicio, CajaDto caja, SesionDto dueno)
    {
        await using var db = servicio.Base();
        var variantes = await db.Variantes.OrderBy(v => v.Id).Take(2).ToListAsync();
        var entrada = new EntradaInventario
        {
            SucursalId = caja.SucursalId, VarianteId = variantes[0].Id, Cantidad = Cantidad.Piezas(3), CostoUnitarioCentavos = 500, CostoCentavos = 1500,
            CostoEscrito = true, UsuarioId = dueno.UsuarioId, FechaUtc = DateTime.UtcNow,
        };
        db.EntradasInventario.Add(entrada);
        db.MapeosImportacion.AddRange(
            new MapeoImportacion { Origen = "eleventa", Entidad = "Variante", IdOrigen = "20", IdNuevo = variantes[0].Id },
            new MapeoImportacion { Origen = "eleventa", Entidad = "Variante", IdOrigen = "21", IdNuevo = variantes[1].Id });
        await db.SaveChangesAsync();
        var e = (await RecibirConEleventa.EncolarAsync(db, null, entrada.Id,
            [new(variantes[0], Cantidad.Piezas(3), 1500), new(variantes[1], Cantidad.Piezas(2), 800)], DateTime.UtcNow))!;
        (e.Estado, e.Error) = (EstadoEnvioEleventa.PorRevisar, "La recepción no se le puede mandar a eleventa: eleventa borró «X» (producto 20).");
        await db.SaveChangesAsync();
        await RecepcionesParaEleventa.SinProductoAsync(db, e, [20]);
        await db.SaveChangesAsync();
        return (e.Id, variantes[0].Id, variantes[1].Id);
    }

    private static async Task<RecibirEnElPosDto> ComoEstaAsync(HttpClient http, CajaDto caja) =>
        (await http.GetFromJsonAsync<RecibirEnElPosDto>($"api/cajas/{caja.Id}/configuracion/recibir-en-el-pos"))!;

    [Fact]
    public async Task El_interruptor_llega_apagado_y_se_prende_y_se_apaga_solo_con_el_teclado()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync(("Eleventa:Activo", "true"), ("Eleventa:Escribir", "true"));
        var http = servicio.Fabrica.CreateClient();
        var caja = (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single();
        var dueno = await Leer<SesionDto>(await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("dueno", "3333")));
        var pagina = new PaginaQueContesta();
        await using var p = new PantallaSinNavegador(Servicios(servicio, caja, pagina));
        await p.AbrirAsync<Configuracion>(new()
        {
            [nameof(Configuracion.Caja)] = caja,
            [nameof(Configuracion.Sesion)] = dueno,
            [nameof(Configuracion.AlCambiar)] = new EventCallback(null, (Action)(() => { })),
            [nameof(Configuracion.AlNoGuardar)] = new EventCallback<string>(null, (Action<string>)(_ => { })),
        });
        await p.EsperarAsync(t => !t.Contains("Cargando…"), "lo guardado");
        await p.OprimirAsync(await p.PorIdAsync("cfg-inventario"));

        var renglon = await p.ElementoAsync(e => e.Clase?.Trim() == "vn-ajuste"
            && PantallaSinNavegador.Limpio(e.Texto).StartsWith("Recibir mercancía en el POS", StringComparison.Ordinal), "el renglón del interruptor");
        Assert.Contains("Lo que recibas aquí no lo captures en eleventa", renglon.Texto);
        foreach (var (opcion, elegida) in new[] { ("apagado", "true"), ("prendido", "false") })
        {
            var boton = await p.PorIdAsync($"aj-recibir-en-el-pos-{opcion}");
            Assert.Equal(("button", "radio", elegida), (boton.Etiqueta, boton.Atributos.GetValueOrDefault("role") as string, boton.Atributos.GetValueOrDefault("aria-checked") as string));
            Assert.True(boton.Eventos.ContainsKey("onkeydown"), $"«{opcion}» sin flechas");
        }

        // → lo prende, con el cursor en «Prendido», y dice que lo recibido aquí no se captura en eleventa; Tab no elige; ← lo apaga.
        await p.TeclaAsync("aj-recibir-en-el-pos-apagado", "ArrowRight");
        Assert.True((await ComoEstaAsync(http, caja)).Recibir);
        Assert.Contains(pagina.Llamadas, l => l.Funcion == "enfocar" && l.Argumentos?[0] as string == "#aj-recibir-en-el-pos-prendido");
        Assert.Contains("se lo escribe el puente", (await p.PorIdAsync("aj-recibir-en-el-pos-aviso")).Texto);
        await p.TeclaAsync("aj-recibir-en-el-pos-prendido", "Tab");
        Assert.True((await ComoEstaAsync(http, caja)).Recibir);
        await p.TeclaAsync("aj-recibir-en-el-pos-prendido", "ArrowLeft");
        Assert.False((await ComoEstaAsync(http, caja)).Recibir);
        Assert.Empty(p.Errores);
    }

    [Fact]
    public async Task Las_salidas_de_una_recepcion_por_revisar_van_con_el_teclado_y_solo_se_quita_lo_que_eleventa_no_tiene()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync(("Eleventa:Activo", "true"), ("Eleventa:Escribir", "true"));
        var http = servicio.Fabrica.CreateClient();
        var caja = (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single();
        var dueno = await Leer<SesionDto>(await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("dueno", "3333")));
        var (envio, borrada, sigue) = await RecepcionPorRevisarAsync(servicio, caja, dueno);
        var pagina = new PaginaQueContesta();
        await using var p = new PantallaSinNavegador(Servicios(servicio, caja, pagina));
        await p.AbrirAsync<PuenteEleventa>(new() { [nameof(PuenteEleventa.Caja)] = caja, [nameof(PuenteEleventa.Sesion)] = dueno });
        await p.EsperarAsync(t => t.Contains("por revisar"), "el aviso del puente");
        await p.OprimirAsync(await p.ElementoAsync(e => e.Clase?.Contains("vn-chip-estado") == true, "el aviso del puente"));
        await p.EsperarElementoAsync($"rec-{envio}-no-va");

        // Solo se ofrece quitar el que eleventa ya no tiene.
        var elementos = (await p.LeerAsync()).Elementos;
        Assert.Contains(elementos, x => x.Id == $"rec-{envio}-quitar-{borrada}");
        Assert.DoesNotContain(elementos, x => x.Id == $"rec-{envio}-quitar-{sigue}");

        // «No va a eleventa» pregunta y le pasa el cursor a la confirmación; el Enter sostenido que la abrió no la confirma; Escape la cancela y
        // regresa el cursor a donde estaba.
        await p.OprimirAsync(await p.PorIdAsync($"rec-{envio}-no-va"));
        Assert.Contains(pagina.Llamadas, l => l.Funcion == "enfocar" && l.Argumentos?[0] as string == $"#rec-{envio}-confirmar");
        await p.DispararAsync(await p.PorIdAsync($"rec-{envio}-confirmar"), "onkeydown", new KeyboardEventArgs { Key = "Enter", Repeat = true });
        await using (var db = servicio.Base())
            Assert.Equal(EstadoEnvioEleventa.PorRevisar, (await db.EnviosAEleventa.AsNoTracking().SingleAsync(x => x.Id == envio)).Estado);
        await p.TeclaAsync($"rec-{envio}-confirmar", "Escape");
        Assert.Contains(pagina.Llamadas, l => l.Funcion == "enfocar" && l.Argumentos?[0] as string == $"#rec-{envio}-no-va");
        Assert.DoesNotContain((await p.LeerAsync()).Elementos, x => x.Id == $"rec-{envio}-si");

        // Quitar el que eleventa no tiene: con Enter (una tecla nueva) en la confirmación, queda solo aquí.
        await p.OprimirAsync(await p.PorIdAsync($"rec-{envio}-quitar-{borrada}"));
        await p.TeclaAsync($"rec-{envio}-confirmar", "Enter");
        await using (var db = servicio.Base())
            Assert.NotNull((await db.RecepcionesEnEleventa.AsNoTracking().SingleAsync(r => r.EnvioId == envio && r.VarianteId == borrada)).QuitadoUtc);

        // «Ya la capturé en eleventa» también pregunta; con «Sí», queda a mano.
        await p.EsperarElementoAsync($"rec-{envio}-a-mano");
        await p.OprimirAsync(await p.PorIdAsync($"rec-{envio}-a-mano"));
        Assert.Contains("¿Ya la capturaste en eleventa", (await p.PorIdAsync($"rec-{envio}-confirmar")).Texto);
        await p.OprimirAsync(await p.PorIdAsync($"rec-{envio}-si"));
        await using (var db = servicio.Base())
            Assert.Equal(EstadoEnvioEleventa.AMano, (await db.EnviosAEleventa.AsNoTracking().SingleAsync(x => x.Id == envio)).Estado);
        Assert.Empty(p.Errores);
    }

    [Fact]
    public async Task Enter_en_un_boton_de_la_confirmacion_es_solo_de_ese_boton_y_el_si_llama_una_vez()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync(("Eleventa:Activo", "true"), ("Eleventa:Escribir", "true"));
        var http = servicio.Fabrica.CreateClient();
        var caja = (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single();
        var dueno = await Leer<SesionDto>(await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("dueno", "3333")));
        var (envio, _, _) = await RecepcionPorRevisarAsync(servicio, caja, dueno);
        var pagina = new PaginaQueContesta();
        var puente = new LlamadasAlPuente("/no-va");
        await using var p = new PantallaSinNavegador(Servicios(servicio, caja, pagina, puente));
        await p.AbrirAsync<PuenteEleventa>(new() { [nameof(PuenteEleventa.Caja)] = caja, [nameof(PuenteEleventa.Sesion)] = dueno });
        await p.EsperarAsync(t => t.Contains("por revisar"), "el aviso del puente");
        await p.OprimirAsync(await p.ElementoAsync(e => e.Clase?.Contains("vn-chip-estado") == true, "el aviso del puente"));
        await p.EsperarElementoAsync($"rec-{envio}-no-va");
        var confirmar = $"rec-{envio}-confirmar";

        async Task<EstadoEnvioEleventa> EstadoAsync()
        {
            await using var db = servicio.Base();
            return (await db.EnviosAEleventa.AsNoTracking().SingleAsync(x => x.Id == envio)).Estado;
        }

        // El Enter sostenido que la abrió no confirma nada.
        await p.OprimirAsync(await p.PorIdAsync($"rec-{envio}-no-va"));
        await p.DispararAsync(await p.PorIdAsync(confirmar), "onkeydown", new KeyboardEventArgs { Key = "Enter", Repeat = true });
        Assert.Equal((0, EstadoEnvioEleventa.PorRevisar), (puente.Cuantas, await EstadoAsync()));

        // Escape en sus botones es de la confirmación, no de la página (caja.js solo lo deja pasar con data-esc).
        foreach (var boton in new[] { $"rec-{envio}-si", $"rec-{envio}-no" })
            Assert.True((await p.PorIdAsync(boton)).Atributos.ContainsKey("data-esc"), $"«{boton}» sin data-esc");

        // Tab a «Cancelar» y Enter: cancela, y nada sale al puente.
        await EnterEnUnBotonAsync(p, $"rec-{envio}-no", confirmar);
        Assert.Equal((0, EstadoEnvioEleventa.PorRevisar), (puente.Cuantas, await EstadoAsync()));
        Assert.DoesNotContain((await p.LeerAsync()).Elementos, x => x.Id == confirmar);
        Assert.Contains(pagina.Llamadas, l => l.Funcion == "enfocar" && l.Argumentos?[0] as string == $"#rec-{envio}-no-va");

        // Tab a «Sí» y Enter, con otro clic que llega antes de dibujar el botón desactivado: una sola llamada, sin error.
        await p.OprimirAsync(await p.PorIdAsync($"rec-{envio}-no-va"));
        puente.Detener = true;
        var primero = EnterEnUnBotonAsync(p, $"rec-{envio}-si", confirmar);
        await p.EsperarAsync(_ => puente.Cuantas > 0, "la llamada al puente");
        await p.DispararAsync(await p.PorIdAsync($"rec-{envio}-si"), "onclick", new MouseEventArgs());
        puente.Soltar();
        await primero;
        Assert.Equal((1, EstadoEnvioEleventa.Descartada), (puente.Cuantas, await EstadoAsync()));
        Assert.DoesNotContain((await p.LeerAsync()).Elementos, x => x.Id == confirmar || x.Clase == "error");
        Assert.Empty(p.Errores);
    }
}
