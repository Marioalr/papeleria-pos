using System.Net.Http.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using PapeleriaPos.Impresiones;
using PapeleriaPos.Impresiones.Contratos;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Interfaz.Componentes;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Pruebas.Servicio;

namespace PapeleriaPos.Pruebas.Interfaz;

/// <summary>
/// F2 abre al instante con lo que ya tenía (el dueño, 2026-11-30): con 105 por cobrar, «Cargando…» duraba casi un segundo en la tienda
/// porque F2 se crea de nuevo cada vez y vuelve a leer y dibujar todo. Ahora abre con la última lista y la confirma por detrás; hasta
/// confirmarla, Enter espera, y si cambió (llegó la del cliente que está enfrente) no agrega la de arriba de antes. Con su propio servicio:
/// solo estas impresiones.
/// </summary>
public sealed class F2AlInstanteTests(ServicioConVariasImpresoras servicio) : IClassFixture<ServicioConVariasImpresoras>
{
    /// <summary>Detiene lo que la caja le pide al servicio mientras está cerrada: una red lenta, a voluntad.</summary>
    private sealed class Compuerta : DelegatingHandler
    {
        private volatile TaskCompletionSource _abierta = Abierta();

        private static TaskCompletionSource Abierta()
        {
            var t = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            t.SetResult();
            return t;
        }

        public void Cerrar() => _abierta = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Abrir() => _abierta.TrySetResult();

        /// <summary>Sin la caja principal: todo lo que se pide falla como sin red.</summary>
        public bool SinRed { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            await _abierta.Task.WaitAsync(cancellationToken);
            if (SinRed)
                throw new HttpRequestException("Sin red (prueba).");
            return await base.SendAsync(request, cancellationToken);
        }
    }

    private (ServiceProvider Servicios, ClienteCaja Cliente, Compuerta Compuerta) Caja(CajaDto caja)
    {
        var compuerta = new Compuerta();
        var conexion = new ConexionCaja { Servicio = new Uri("http://localhost/"), CajaId = caja.Id };
        var servicios = new ServiceCollection().AddSingleton(conexion)
            .AddSingleton(new ClienteCaja(servicio.Fabrica.CreateDefaultClient(new Uri("http://localhost/"), compuerta), conexion))
            .AddSingleton<IJSRuntime>(new PaginaQueContesta()).BuildServiceProvider();
        return (servicios, servicios.GetRequiredService<ClienteCaja>(), compuerta);
    }

    private static Dictionary<string, object?> Parametros(CajaDto caja, SesionDto sesion, Action<ImpresionesPorCobrar.Elegidas> alAgregar,
        IReadOnlyCollection<Guid>? enElTicket = null) => new()
    {
        [nameof(ImpresionesPorCobrar.Caja)] = caja, [nameof(ImpresionesPorCobrar.Sesion)] = sesion,
        [nameof(ImpresionesPorCobrar.AlAgregar)] = EventCallback.Factory.Create(new object(), alAgregar),
        [nameof(ImpresionesPorCobrar.EnElTicket)] = enElTicket ?? [],
    };

    /// <summary>Abre F2 y espera a que la primera tarjeta se vea (sin esperar a que se confirme la lista).</summary>
    private static async Task<PantallaSinNavegador> AbrirAsync(ServiceProvider servicios, Dictionary<string, object?> parametros, string documento)
    {
        var p = new PantallaSinNavegador(servicios);
        _ = p.AbrirAsync<ImpresionesPorCobrar>(parametros);
        await p.EsperarAsync(t => t.Contains(documento), documento);
        return p;
    }

    [Fact]
    public async Task La_segunda_vez_abre_con_lo_que_tenia_y_no_agrega_la_de_antes_si_llego_otra()
    {
        var (http, caja, _, _) = await ApiDeImpresoras.AbrirAsync(servicio.Fabrica);
        var antes = ApiDeImpresoras.Trabajo(caja, "La del cliente de antes.pdf", 1, DateTime.UtcNow.AddMinutes(-10), null);
        await ApiDeImpresoras.Leer<object>(await http.PostAsJsonAsync("api/impresiones", antes));
        var (servicios, cliente, compuerta) = Caja(caja);
        await using var _s = servicios;
        var sesion = await cliente.EntrarAsync("cajero", "1111");
        var agregadas = new List<ImpresionesPorCobrar.Elegidas>();

        // La primera vez, como siempre.
        await using (var primera = await AbrirAsync(servicios, Parametros(caja, sesion, agregadas.Add), "La del cliente de antes.pdf"))
            Assert.Empty(primera.Errores);

        // Imprime el cliente que está enfrente y la red tarda: F2 abre con lo de antes, sin «Cargando…».
        var nueva = ApiDeImpresoras.Trabajo(caja, "La del cliente de enfrente.pdf", 2, DateTime.UtcNow, null);
        await ApiDeImpresoras.Leer<object>(await http.PostAsJsonAsync("api/impresiones", nueva));
        compuerta.Cerrar();
        await using var p = await AbrirAsync(servicios, Parametros(caja, sesion, agregadas.Add), "La del cliente de antes.pdf");
        var texto = PantallaSinNavegador.Limpio(await p.TextoAsync());
        Assert.DoesNotContain("Cargando", texto);
        Assert.DoesNotContain("La del cliente de enfrente.pdf", texto);

        // Enter en la de arriba espera a que se confirme; cambió: no agrega la de antes y lo dice.
        var enter = p.TeclaAsync($"imp-m{antes.Id:N}", "Enter");
        await Task.Delay(100);
        Assert.False(enter.IsCompleted);
        compuerta.Abrir();
        await enter;
        await p.EsperarAsync(t => t.Contains("La del cliente de enfrente.pdf"), "la nueva");
        Assert.Empty(agregadas);
        Assert.Contains(ImpresionesPorCobrar.ListaCambio, PantallaSinNavegador.Limpio(await p.TextoAsync()));

        // Ya confirmada, Enter en la nueva la agrega, sola.
        await p.TeclaAsync($"imp-m{nueva.Id:N}", "Enter");
        Assert.Equal(nueva.Id, Assert.Single(Assert.Single(agregadas).DelModulo).Id);
        Assert.Empty(p.Errores);
    }

    [Fact]
    public async Task Si_no_cambio_Enter_agrega_en_cuanto_se_confirma_y_otro_usuario_no_usa_la_lista()
    {
        var (http, caja, _, _) = await ApiDeImpresoras.AbrirAsync(servicio.Fabrica);
        var trabajo = ApiDeImpresoras.Trabajo(caja, "Sin cambios.pdf", 1, DateTime.UtcNow, null);
        await ApiDeImpresoras.Leer<object>(await http.PostAsJsonAsync("api/impresiones", trabajo));
        var (servicios, cliente, compuerta) = Caja(caja);
        await using var _s = servicios;
        var cajero = await cliente.EntrarAsync("cajero", "1111");
        var dueno = await cliente.EntrarAsync("dueno", "3333");
        var agregadas = new List<ImpresionesPorCobrar.Elegidas>();
        await using (var primera = await AbrirAsync(servicios, Parametros(caja, cajero, agregadas.Add), "Sin cambios.pdf"))
            Assert.Empty(primera.Errores);

        compuerta.Cerrar();
        await using (var p = await AbrirAsync(servicios, Parametros(caja, cajero, agregadas.Add), "Sin cambios.pdf"))
        {
            var enter = p.TeclaAsync($"imp-m{trabajo.Id:N}", "Enter");
            await Task.Delay(100);
            Assert.False(enter.IsCompleted);
            compuerta.Abrir();
            await enter;
            Assert.Equal(trabajo.Id, Assert.Single(Assert.Single(agregadas).DelModulo).Id);
            Assert.DoesNotContain(ImpresionesPorCobrar.ListaCambio, PantallaSinNavegador.Limpio(await p.TextoAsync()));
            Assert.Empty(p.Errores);
        }

        // El dueño ve el costo: la lista del cajero no le sirve, se lee la suya («Cargando…» mientras tanto).
        compuerta.Cerrar();
        await using var delDueno = new PantallaSinNavegador(servicios);
        _ = delDueno.AbrirAsync<ImpresionesPorCobrar>(Parametros(caja, dueno, agregadas.Add));
        await delDueno.EsperarAsync(t => t.Contains("Cargando"), "Cargando");
        compuerta.Abrir();
        await delDueno.EsperarAsync(t => t.Contains("Sin cambios.pdf"), "la tarjeta");
        Assert.Equal(dueno.UsuarioId, cliente.UltimaListaDeF2!.UsuarioId);
    }

    /// <summary>
    /// 2G, Q1 (revisión del #365), en la pantalla: la última lista de F2 es de quien la vio y lleva sus costos. Si otra persona entra en la
    /// misma ventana, esa lista se olvida (ClienteCaja.Entro): su F2 no abre al instante con la de antes sino como la primera vez,
    /// «Cargando…» mientras contesta la caja principal; no se traba, y lo que dibuja es lo suyo, sin los costos de la otra persona.
    /// </summary>
    [Fact]
    public async Task Si_entra_otra_persona_en_la_misma_ventana_su_F2_no_abre_con_la_lista_de_la_otra()
    {
        var (http, caja, _, _) = await ApiDeImpresoras.AbrirAsync(servicio.Fabrica);
        var trabajo = ApiDeImpresoras.Trabajo(caja, "La que vio el dueño.pdf", 1, DateTime.UtcNow, null);
        await ApiDeImpresoras.Leer<object>(await http.PostAsJsonAsync("api/impresiones", trabajo));
        var (servicios, cliente, compuerta) = Caja(caja);
        await using var _s = servicios;
        var agregadas = new List<ImpresionesPorCobrar.Elegidas>();

        // El dueño ve los costos: abre F2 y queda su lista.
        var dueno = await cliente.EntrarAsync("dueno", "3333");
        await using (var delDueno = await AbrirAsync(servicios, Parametros(caja, dueno, agregadas.Add), trabajo.Documento))
        {
            Assert.Contains("costo $", PantallaSinNavegador.Limpio(await delDueno.TextoAsync()));
            Assert.Empty(delDueno.Errores);
        }
        Assert.Equal(dueno.UsuarioId, cliente.UltimaListaDeF2!.UsuarioId);

        // Entra el cajero en la misma ventana: la lista del dueño se olvida, y su F2 espera la respuesta.
        var cajero = await cliente.EntrarAsync("cajero", "1111");
        Assert.Null(cliente.UltimaListaDeF2);
        compuerta.Cerrar();
        await using var p = new PantallaSinNavegador(servicios);
        _ = p.AbrirAsync<ImpresionesPorCobrar>(Parametros(caja, cajero, agregadas.Add));
        await p.EsperarAsync(t => t.Contains("Cargando"), "«Cargando…»");
        Assert.DoesNotContain(trabajo.Documento, await p.TextoAsync());
        compuerta.Abrir();
        await p.EsperarAsync(t => t.Contains(trabajo.Documento), "la tarjeta, con la respuesta");
        Assert.DoesNotContain("costo $", PantallaSinNavegador.Limpio(await p.TextoAsync()));
        Assert.Equal(cajero.UsuarioId, cliente.UltimaListaDeF2!.UsuarioId);
        Assert.Empty(p.Errores);
    }

    [Fact]
    public async Task Con_F2_cerrado_el_chip_pone_al_dia_la_lista_si_cambio()
    {
        var (http, caja, _, _) = await ApiDeImpresoras.AbrirAsync(servicio.Fabrica);
        var (servicios, cliente, _) = Caja(caja);
        await using var _s = servicios;
        var sesion = await cliente.EntrarAsync("cajero", "1111");
        var primera = ApiDeImpresoras.Trabajo(caja, "Antes de cerrar.pdf", 1, DateTime.UtcNow, null);
        await ApiDeImpresoras.Leer<object>(await http.PostAsJsonAsync("api/impresiones", primera));

        // Sin lista guardada (F2 no se ha abierto) no lee nada.
        await cliente.PonerAlDiaListaDeF2Async(caja.SucursalId, await cliente.ResumenPorCobrarAsync(caja.SucursalId));
        Assert.Null(cliente.UltimaListaDeF2);

        await using (var p = await AbrirAsync(servicios, Parametros(caja, sesion, _ => { }), "Antes de cerrar.pdf"))
            Assert.Empty(p.Errores);
        var guardada = cliente.UltimaListaDeF2!;

        // Sin cambios, la misma.
        await cliente.PonerAlDiaListaDeF2Async(caja.SucursalId, await cliente.ResumenPorCobrarAsync(caja.SucursalId));
        Assert.Same(guardada, cliente.UltimaListaDeF2);

        var despues = ApiDeImpresoras.Trabajo(caja, "Con F2 cerrado.pdf", 1, DateTime.UtcNow, null);
        await ApiDeImpresoras.Leer<object>(await http.PostAsJsonAsync("api/impresiones", despues));
        var resumen = await cliente.ResumenPorCobrarAsync(caja.SucursalId);
        await cliente.PonerAlDiaListaDeF2Async(caja.SucursalId, resumen);
        var alDia = cliente.UltimaListaDeF2!;
        Assert.Equal(resumen.FirmaDeLaSucursal, alDia.Firma);
        Assert.Contains(alDia.Trabajos, t => t.Id == despues.Id);
        Assert.Equal(sesion.UsuarioId, alDia.UsuarioId);
    }
    // ── La revisión de #282 ──────────────────────────────────────────────────

    /// <summary>1: una impresa con F2 cerrado (la lista guardada ya la trae, sin miniatura) pide su miniatura al abrir.</summary>
    [Fact]
    public async Task Al_abrir_con_la_lista_guardada_pide_las_miniaturas_que_faltan()
    {
        var (http, caja, _, _) = await ApiDeImpresoras.AbrirAsync(servicio.Fabrica);
        var primera = ApiDeImpresoras.Trabajo(caja, "Miniatura antes.pdf", 1, DateTime.UtcNow.AddMinutes(-5), null);
        await ApiDeImpresoras.Leer<object>(await http.PostAsJsonAsync("api/impresiones", primera));
        var (servicios, cliente, _) = Caja(caja);
        await using var _s = servicios;
        var sesion = await cliente.EntrarAsync("cajero", "1111");
        await using (var p = await AbrirAsync(servicios, Parametros(caja, sesion, _ => { }), "Miniatura antes.pdf"))
            Assert.Empty(p.Errores);

        var png = Convert.ToBase64String([0x89, 0x50, 0x4E, 0x47, 9, 8, 7]);
        var cerrado = ApiDeImpresoras.Trabajo(caja, "Con F2 cerrado y miniatura.pdf", 1, DateTime.UtcNow, null) with { MiniaturaBase64 = png };
        await ApiDeImpresoras.Leer<object>(await http.PostAsJsonAsync("api/impresiones", cerrado));
        await cliente.PonerAlDiaListaDeF2Async(caja.SucursalId, await cliente.ResumenPorCobrarAsync(caja.SucursalId));
        Assert.Contains(cliente.UltimaListaDeF2!.Trabajos, t => t.Id == cerrado.Id);

        await using var otra = await AbrirAsync(servicios, Parametros(caja, sesion, _ => { }), "Con F2 cerrado y miniatura.pdf");
        await CajaConVariasImpresoras.EsperarAsync(async () => (await otra.LeerAsync()).Elementos.Any(e => e.Etiqueta == "img"
            && e.Atributos.GetValueOrDefault("src") is string src && src.EndsWith(png, StringComparison.Ordinal)), "la miniatura");
        Assert.Empty(otra.Errores);
    }

    /// <summary>2: Enter espera la confirmación diciéndolo, un segundo Enter no hace nada y, si F2 se cierra antes (Esc, F12), nada entra.</summary>
    [Fact]
    public async Task Enter_y_Esc_antes_de_confirmar_no_agrega_nada()
    {
        var (http, caja, _, _) = await ApiDeImpresoras.AbrirAsync(servicio.Fabrica);
        var trabajo = ApiDeImpresoras.Trabajo(caja, "Enter y Esc.pdf", 1, DateTime.UtcNow, null);
        await ApiDeImpresoras.Leer<object>(await http.PostAsJsonAsync("api/impresiones", trabajo));
        var (servicios, cliente, compuerta) = Caja(caja);
        await using var _s = servicios;
        var sesion = await cliente.EntrarAsync("cajero", "1111");
        var agregadas = new List<ImpresionesPorCobrar.Elegidas>();
        await using (var primera = await AbrirAsync(servicios, Parametros(caja, sesion, agregadas.Add), "Enter y Esc.pdf"))
            Assert.Empty(primera.Errores);

        // Con la red detenida: Enter espera y lo dice; un segundo Enter regresa sin hacer nada.
        compuerta.Cerrar();
        var p = await AbrirAsync(servicios, Parametros(caja, sesion, agregadas.Add), "Enter y Esc.pdf");
        var enter = p.TeclaAsync($"imp-m{trabajo.Id:N}", "Enter");
        await p.EsperarAsync(t => t.Contains(ImpresionesPorCobrar.Confirmando), "«Confirmando la lista…»");
        await p.TeclaAsync($"imp-m{trabajo.Id:N}", "Enter");
        Assert.False(enter.IsCompleted);

        // Esc: F2 se cierra. Al confirmarse después, nada entra al ticket.
        await p.DisposeAsync();
        compuerta.Abrir();
        await enter.WaitAsync(TimeSpan.FromSeconds(20));
        await Task.Delay(200);
        Assert.Empty(agregadas);
        Assert.Empty(p.Errores);

        // Abierto otra vez, con la red: un solo Enter agrega una sola vez.
        await using var otra = await AbrirAsync(servicios, Parametros(caja, sesion, agregadas.Add), "Enter y Esc.pdf");
        await otra.TeclaAsync($"imp-m{trabajo.Id:N}", "Enter");
        Assert.Equal(trabajo.Id, Assert.Single(Assert.Single(agregadas).DelModulo).Id);
    }

    /// <summary>a: sin la caja principal no se sabe si sigue igual: no se agrega lo guardado y se dice; con la red de vuelta, sí.</summary>
    [Fact]
    public async Task Sin_red_al_confirmar_no_agrega_lo_guardado_y_lo_dice()
    {
        var (http, caja, _, _) = await ApiDeImpresoras.AbrirAsync(servicio.Fabrica);
        var trabajo = ApiDeImpresoras.Trabajo(caja, "Sin red al confirmar.pdf", 1, DateTime.UtcNow, null);
        await ApiDeImpresoras.Leer<object>(await http.PostAsJsonAsync("api/impresiones", trabajo));
        var (servicios, cliente, compuerta) = Caja(caja);
        await using var _s = servicios;
        var sesion = await cliente.EntrarAsync("cajero", "1111");
        var agregadas = new List<ImpresionesPorCobrar.Elegidas>();
        await using (var primera = await AbrirAsync(servicios, Parametros(caja, sesion, agregadas.Add), "Sin red al confirmar.pdf"))
            Assert.Empty(primera.Errores);

        compuerta.SinRed = true;
        await using var p = await AbrirAsync(servicios, Parametros(caja, sesion, agregadas.Add), "Sin red al confirmar.pdf");
        await p.TeclaAsync($"imp-m{trabajo.Id:N}", "Enter");
        Assert.Empty(agregadas);
        Assert.Contains(ImpresionesPorCobrar.SinConfirmar, PantallaSinNavegador.Limpio(await p.TextoAsync()));

        compuerta.SinRed = false;
        await p.TeclaAsync($"imp-m{trabajo.Id:N}", "Enter");
        Assert.Equal(trabajo.Id, Assert.Single(Assert.Single(agregadas).DelModulo).Id);
        Assert.Empty(p.Errores);
    }

    /// <summary>
    /// d: la lista cambió al abrir (y no se dio Enter); se cambia el precio de una que ya iba en el ticket: el ticket se pone al día (antes la
    /// confirmación vieja lo detenía y el ticket se quedaba con el precio de antes).
    /// </summary>
    [Fact]
    public async Task Despues_de_cambiar_el_precio_el_ticket_se_pone_al_dia_aunque_la_lista_cambiara_al_abrir()
    {
        var (http, caja, _, _) = await ApiDeImpresoras.AbrirAsync(servicio.Fabrica);
        var enTicket = ApiDeImpresoras.Trabajo(caja, "Ya en el ticket.pdf", 2, DateTime.UtcNow.AddMinutes(-5), null);
        await ApiDeImpresoras.Leer<object>(await http.PostAsJsonAsync("api/impresiones", enTicket));
        var (servicios, cliente, _) = Caja(caja);
        await using var _s = servicios;
        var dueno = await cliente.EntrarAsync("dueno", "3333");
        var agregadas = new List<ImpresionesPorCobrar.Elegidas>();
        var parametros = Parametros(caja, dueno, agregadas.Add);
        parametros[nameof(ImpresionesPorCobrar.EnElTicket)] = new List<Guid> { enTicket.Id };
        await using (var primera = await AbrirAsync(servicios, parametros, "Ya en el ticket.pdf"))
            Assert.Empty(primera.Errores);

        // Llega otra con F2 cerrado: al abrir, la lista cambia.
        var nueva = ApiDeImpresoras.Trabajo(caja, "Llegó después.pdf", 1, DateTime.UtcNow, null);
        await ApiDeImpresoras.Leer<object>(await http.PostAsJsonAsync("api/impresiones", nueva));
        await using var p = await AbrirAsync(servicios, parametros, "Ya en el ticket.pdf");
        await p.EsperarAsync(t => t.Contains("Llegó después.pdf"), "la nueva");

        var tarjeta = $"imp-m{enTicket.Id:N}";
        await p.DispararAsync(await p.PorIdAsync(tarjeta), "onkeydown", new KeyboardEventArgs { Key = "e", CtrlKey = true });
        await p.EsperarElementoAsync("imp-precio-valor");
        await p.EscribirAsync("imp-precio-valor", "77");
        await p.TeclaAsync("imp-precio-valor", "Enter");
        await CajaConVariasImpresoras.EsperarAsync(() => Task.FromResult(agregadas.Count == 1), "que el ticket se ponga al día");
        Assert.Equal(7700, Assert.Single(agregadas[0].DelModulo, t => t.Id == enTicket.Id).PrecioCentavos);
        Assert.Empty(p.Errores);
    }

    // ── El doble clic (2026-12-07, el dueño: «recién impresa, el doble clic no la agrega») ──
    // Su revisión: A1 (la tarjeta como se veía al darle el doble clic, contra la lista confirmada), A2 (los dos clics en la misma tarjeta) y
    // A4 (solo esa tarjeta entra; F2 sigue abierto). Como lo manda el navegador: clic, clic y doble clic.

    private static string Tarjeta(TrabajoMedidoDto t) => $"imp-m{t.Id:N}";

    /// <summary>Clic, clic y doble clic sobre lo que hay dibujado ahora: no espera al doble clic (puede quedarse esperando la confirmación).</summary>
    private static async Task<Task> DobleClicAsync(PantallaSinNavegador p, string id)
    {
        var tarjeta = await p.PorIdAsync(id);
        await p.DispararAsync(tarjeta, "onclick", new MouseEventArgs { Detail = 1 });
        await p.DispararAsync(tarjeta, "onclick", new MouseEventArgs { Detail = 2 });
        return p.DispararAsync(tarjeta, "ondblclick", new MouseEventArgs { Detail = 2 });
    }

    private async Task<(HttpClient Http, CajaDto Caja, ServiceProvider Servicios, ClienteCaja Cliente, Compuerta Compuerta, SesionDto Sesion)> PrepararAsync()
    {
        var (http, caja, _, _) = await ApiDeImpresoras.AbrirAsync(servicio.Fabrica);
        var (servicios, cliente, compuerta) = Caja(caja);
        return (http, caja, servicios, cliente, compuerta, await cliente.EntrarAsync("cajero", "1111"));
    }

    /// <summary>Impresiones inventadas de esa caja, por cobrar: hace <paramref name="minutos"/> cada una.</summary>
    private static async Task<TrabajoMedidoDto[]> SubirAsync(HttpClient http, CajaDto caja, params (string Documento, int Minutos)[] trabajos)
    {
        var subidos = trabajos.Select(t => ApiDeImpresoras.Trabajo(caja, t.Documento, 1, DateTime.UtcNow.AddMinutes(-t.Minutos), null)).ToArray();
        foreach (var t in subidos)
            await ApiDeImpresoras.Leer<object>(await http.PostAsJsonAsync("api/impresiones", t));
        return subidos;
    }

    [Fact]
    public async Task Recien_impresa_el_doble_clic_la_agrega_aunque_la_lista_cambiara_al_abrir_y_F2_sigue_abierto()
    {
        var (http, caja, servicios, _, compuerta, sesion) = await PrepararAsync();
        var subidos = await SubirAsync(http, caja, ("La de antes del doble clic.pdf", 10));
        var antes = subidos[0];
        await using var _s = servicios;
        var agregadas = new List<ImpresionesPorCobrar.Elegidas>();
        await using (var primera = await AbrirAsync(servicios, Parametros(caja, sesion, agregadas.Add), antes.Documento))
            Assert.Empty(primera.Errores);

        // Lo del dueño: imprime y abre F2; la recién impresa llega con la confirmación (no estaba en la lista con que abrió).
        var nueva = ApiDeImpresoras.Trabajo(caja, "La recién impresa.pdf", 2, DateTime.UtcNow, null);
        await ApiDeImpresoras.Leer<object>(await http.PostAsJsonAsync("api/impresiones", nueva));
        await using var p = await AbrirAsync(servicios, Parametros(caja, sesion, agregadas.Add), antes.Documento);
        await p.EsperarAsync(t => t.Contains(nueva.Documento), "la recién impresa");

        await await DobleClicAsync(p, Tarjeta(nueva));
        var entro = Assert.Single(agregadas);
        Assert.Equal(nueva.Id, Assert.Single(entro.DelModulo).Id);
        Assert.True(entro.SigueAbierto);
        var texto = PantallaSinNavegador.Limpio(await p.TextoAsync());
        Assert.DoesNotContain(ImpresionesPorCobrar.ListaCambio, texto);
        Assert.Contains($"«{nueva.Documento}» ya está en el ticket.", texto);
        Assert.Equal("true", (await p.PorIdAsync(Tarjeta(nueva))).Atributos["aria-checked"]);
        _ = compuerta;
        Assert.Empty(p.Errores);
    }

    [Fact]
    public async Task El_doble_clic_antes_de_que_se_confirme_espera_y_entra_si_la_tarjeta_sigue_igual()
    {
        var (http, caja, servicios, _, compuerta, sesion) = await PrepararAsync();
        var subidos = await SubirAsync(http, caja, ("La que no cambió.pdf", 10));
        var antes = subidos[0];
        await using var _s = servicios;
        var agregadas = new List<ImpresionesPorCobrar.Elegidas>();
        await using (var primera = await AbrirAsync(servicios, Parametros(caja, sesion, agregadas.Add), antes.Documento))
            Assert.Empty(primera.Errores);

        // Llegó otra (la lista cambió), pero la del doble clic se veía igual que en la confirmada: entra. Enter, ahí, no agregaría.
        await ApiDeImpresoras.Leer<object>(await http.PostAsJsonAsync("api/impresiones",
            ApiDeImpresoras.Trabajo(caja, "Otra que llegó.pdf", 1, DateTime.UtcNow, null)));
        compuerta.Cerrar();
        await using var p = await AbrirAsync(servicios, Parametros(caja, sesion, agregadas.Add), antes.Documento);
        var doble = await DobleClicAsync(p, Tarjeta(antes));
        await Task.Delay(100);
        Assert.False(doble.IsCompleted);
        compuerta.Abrir();
        await doble;
        Assert.Equal(antes.Id, Assert.Single(Assert.Single(agregadas).DelModulo).Id);
        Assert.Empty(p.Errores);
    }

    [Fact]
    public async Task Si_su_precio_cambio_el_doble_clic_dice_el_de_ahora_y_el_siguiente_la_agrega()
    {
        var (http, caja, servicios, cliente, compuerta, sesion) = await PrepararAsync();
        var subidos = await SubirAsync(http, caja, ("La que cambió de precio.pdf", 10));
        var antes = subidos[0];
        await using var _s = servicios;
        var agregadas = new List<ImpresionesPorCobrar.Elegidas>();
        await using (var primera = await AbrirAsync(servicios, Parametros(caja, sesion, agregadas.Add), antes.Documento))
            Assert.Empty(primera.Errores);

        // Otro le cambió el precio: F2 abre con el de antes y el doble clic cae en ese dibujo. El dueño lo cambia desde otra ventana, y en esta
        // sigue el cajero: si el dueño entrara en esta, la última lista de F2, que es del cajero, se olvidaría (2G, Q1) y F2 ya no abriría al
        // instante, que es lo que esta prueba necesita.
        var (otraVentana, otra, _) = Caja(caja);
        await using var _o = otraVentana;
        var dueno = await otra.EntrarAsync("dueno", "3333");
        await otra.CambiarPrecioImpresionesAsync(caja.SucursalId, new SolicitudPrecioImpresiones(dueno.UsuarioId, [antes.Id], 4300, CajaId: caja.Id));
        compuerta.Cerrar();
        await using var p = await AbrirAsync(servicios, Parametros(caja, sesion, agregadas.Add), antes.Documento);
        var doble = await DobleClicAsync(p, Tarjeta(antes));
        compuerta.Abrir();
        await doble;
        Assert.Empty(agregadas);
        var texto = PantallaSinNavegador.Limpio(await p.TextoAsync());
        Assert.Contains($"«{antes.Documento}» cambió de precio: ahora {Formato.Dinero(4300)}", texto);
        Assert.DoesNotContain("Enter", texto.Split("cambió de precio")[1].Split('.')[0]);

        // Ya con el precio de ahora a la vista, el siguiente doble clic la agrega, y lo de antes ya no se dice (revisión C2).
        await await DobleClicAsync(p, Tarjeta(antes));
        Assert.Equal(4300, Assert.Single(Assert.Single(agregadas).DelModulo).PrecioCentavos);
        texto = PantallaSinNavegador.Limpio(await p.TextoAsync());
        Assert.Contains("ya está en el ticket", texto);
        Assert.DoesNotContain("Dale doble clic otra vez", texto);
        Assert.Empty(p.Errores);
    }

    [Fact]
    public async Task Si_ya_no_esta_por_cobrar_el_doble_clic_no_la_agrega_y_lo_dice()
    {
        var (http, caja, servicios, cliente, compuerta, sesion) = await PrepararAsync();
        var subidos = await SubirAsync(http, caja, ("La que ya no está.pdf", 10));
        var antes = subidos[0];
        await using var _s = servicios;
        var agregadas = new List<ImpresionesPorCobrar.Elegidas>();
        await using (var primera = await AbrirAsync(servicios, Parametros(caja, sesion, agregadas.Add), antes.Documento))
            Assert.Empty(primera.Errores);

        await cliente.NoVendidaAsync(antes.Id, new SolicitudNoVendida(sesion.UsuarioId, MotivoNoVendida.SalioMal, null));
        compuerta.Cerrar();
        await using var p = await AbrirAsync(servicios, Parametros(caja, sesion, agregadas.Add), antes.Documento);
        var doble = await DobleClicAsync(p, Tarjeta(antes));
        compuerta.Abrir();
        await doble;
        Assert.Empty(agregadas);
        Assert.Contains(ImpresionesPorCobrar.YaNoEstaPorCobrar, PantallaSinNavegador.Limpio(await p.TextoAsync()));
        Assert.Empty(p.Errores);
    }

    [Fact]
    public async Task Sin_la_caja_principal_el_doble_clic_no_la_agrega_y_no_habla_de_Enter()
    {
        var (http, caja, servicios, _, compuerta, sesion) = await PrepararAsync();
        var subidos = await SubirAsync(http, caja, ("Sin confirmar.pdf", 10));
        var antes = subidos[0];
        await using var _s = servicios;
        var agregadas = new List<ImpresionesPorCobrar.Elegidas>();
        await using (var primera = await AbrirAsync(servicios, Parametros(caja, sesion, agregadas.Add), antes.Documento))
            Assert.Empty(primera.Errores);

        compuerta.SinRed = true;
        await using var p = await AbrirAsync(servicios, Parametros(caja, sesion, agregadas.Add), antes.Documento);
        await await DobleClicAsync(p, Tarjeta(antes));
        Assert.Empty(agregadas);
        Assert.Contains(ImpresionesPorCobrar.SinConfirmarConElMouse, PantallaSinNavegador.Limpio(await p.TextoAsync()));
        Assert.DoesNotContain("Enter", ImpresionesPorCobrar.SinConfirmarConElMouse);
        Assert.DoesNotContain("Enter", ImpresionesPorCobrar.YaNoEstaPorCobrar);

        // Con la red de vuelta, el siguiente doble clic vuelve a preguntar y la agrega.
        compuerta.SinRed = false;
        await await DobleClicAsync(p, Tarjeta(antes));
        Assert.Equal(antes.Id, Assert.Single(Assert.Single(agregadas).DelModulo).Id);
        var texto = PantallaSinNavegador.Limpio(await p.TextoAsync());
        Assert.Contains("ya está en el ticket", texto);
        Assert.DoesNotContain(ImpresionesPorCobrar.SinConfirmarConElMouse, texto);
        Assert.Empty(p.Errores);
    }

    [Fact]
    public async Task Si_los_dos_clics_caen_en_tarjetas_distintas_el_doble_clic_no_agrega_nada()
    {
        var (http, caja, servicios, _, _, sesion) = await PrepararAsync();
        var subidos = await SubirAsync(http, caja, ("Donde cayó el primer clic.pdf", 10), ("Donde cayó el segundo.pdf", 5));
        var una = subidos[0];
        var otra = subidos[1];
        await using var _s = servicios;
        var agregadas = new List<ImpresionesPorCobrar.Elegidas>();
        await using var p = await AbrirAsync(servicios, Parametros(caja, sesion, agregadas.Add), una.Documento);
        await p.EsperarAsync(t => t.Contains(otra.Documento), "las dos");

        // Una nueva empujó la lista entre los dos clics: el segundo y el doble clic caen en la otra tarjeta.
        await p.DispararAsync(await p.PorIdAsync(Tarjeta(una)), "onclick", new MouseEventArgs { Detail = 1 });
        await p.DispararAsync(await p.PorIdAsync(Tarjeta(otra)), "onclick", new MouseEventArgs { Detail = 2 });
        await p.DispararAsync(await p.PorIdAsync(Tarjeta(otra)), "ondblclick", new MouseEventArgs { Detail = 2 });
        Assert.Empty(agregadas);
        Assert.Empty(p.Errores);
    }

    [Fact]
    public async Task El_doble_clic_agrega_solo_esa_las_elegidas_con_Espacio_se_quedan_y_la_que_ya_esta_en_el_ticket_no_se_mueve()
    {
        var (http, caja, servicios, _, _, sesion) = await PrepararAsync();
        var subidos = await SubirAsync(http, caja, ("Elegida con Espacio.pdf", 20), ("La del doble clic.pdf", 15), ("Ya en el ticket.pdf", 10));
        var conEspacio = subidos[0];
        var doble = subidos[1];
        var enTicket = subidos[2];
        await using var _s = servicios;
        var agregadas = new List<ImpresionesPorCobrar.Elegidas>();
        await using var p = await AbrirAsync(servicios, Parametros(caja, sesion, agregadas.Add, [enTicket.Id]), conEspacio.Documento);
        await p.EsperarAsync(t => t.Contains(doble.Documento) && t.Contains(enTicket.Documento), "las tres");

        await p.TeclaAsync(Tarjeta(conEspacio), " ");
        Assert.Contains("2 elegidas", PantallaSinNavegador.Limpio(await p.TextoAsync()));
        await await DobleClicAsync(p, Tarjeta(doble));
        // Entra la del doble clic con lo que ya iba en el ticket; la elegida con Espacio no.
        Assert.Equal(new[] { doble.Id, enTicket.Id }.Order(), Assert.Single(agregadas).DelModulo.Select(t => t.Id).Order());
        Assert.Equal("true", (await p.PorIdAsync(Tarjeta(conEspacio))).Atributos["aria-checked"]);
        Assert.Contains("3 elegidas", PantallaSinNavegador.Limpio(await p.TextoAsync()));

        // En la que ya está en el ticket, el doble clic no hace nada (ni la quita).
        agregadas.Clear();
        await await DobleClicAsync(p, Tarjeta(enTicket));
        Assert.Empty(agregadas);
        Assert.Equal("true", (await p.PorIdAsync(Tarjeta(enTicket))).Atributos["aria-checked"]);

        // Enter, después, agrega lo demás que está elegido y cierra (como siempre).
        await p.TeclaAsync(Tarjeta(conEspacio), "Enter");
        var todas = Assert.Single(agregadas);
        Assert.False(todas.SigueAbierto);
        Assert.Equal(new[] { conEspacio.Id, doble.Id, enTicket.Id }.Order(), todas.DelModulo.Select(t => t.Id).Order());
        Assert.Empty(p.Errores);
    }

    // ── Un clic señala, no elige (2026-12-07, el dueño: «asegúrate que señalar signifique que pueda usar flecha al lado para ver la info») ──

    private static async Task ClicAsync(PantallaSinNavegador p, string id, long cuantos = 1) =>
        await p.DispararAsync(await p.PorIdAsync(id), "onclick", new MouseEventArgs { Detail = cuantos });

    private static async Task<bool> DesglosadaAsync(PantallaSinNavegador p, string id) => (await p.PorIdAsync(id)).Clase?.Contains("desglosada") == true;

    [Fact]
    public async Task Un_clic_senala_la_tarjeta_y_la_flecha_abre_su_desglose_sin_elegirla()
    {
        var (http, caja, servicios, _, _, sesion) = await PrepararAsync();
        var subidos = await SubirAsync(http, caja, ("La señalada.pdf", 10), ("Otra cualquiera.pdf", 5));
        var senalada = subidos[0];
        await using var _s = servicios;
        var agregadas = new List<ImpresionesPorCobrar.Elegidas>();
        await using var p = await AbrirAsync(servicios, Parametros(caja, sesion, agregadas.Add), senalada.Documento);
        var id = Tarjeta(senalada);

        // El clic la señala: no la elige.
        await ClicAsync(p, id);
        Assert.Equal("false", (await p.PorIdAsync(id)).Atributos["aria-checked"]);
        Assert.Contains("0 elegidas", PantallaSinNavegador.Limpio(await p.TextoAsync()));
        // → abre su desglose y ← lo regresa, sin otro clic.
        await p.TeclaAsync(id, "ArrowRight");
        Assert.True(await DesglosadaAsync(p, id));
        await p.TeclaAsync(id, "ArrowLeft");
        Assert.False(await DesglosadaAsync(p, id));

        // La flecha de la tarjeta lo abre y lo regresa; no la elige ni agrega nada, y dos clics seguidos en ella no son un doble clic.
        var flecha = $"imp-desglose-m{senalada.Id:N}";
        await ClicAsync(p, flecha);
        Assert.True(await DesglosadaAsync(p, id));
        await ClicAsync(p, flecha, 2);
        // En el navegador el doble clic de la flecha no sube a la tarjeta (stopPropagation); aunque subiera, sus clics no fueron en la tarjeta.
        Assert.DoesNotContain("ondblclick", (await p.PorIdAsync(flecha)).Eventos.Keys);
        await p.DispararAsync(await p.PorIdAsync(id), "ondblclick", new MouseEventArgs { Detail = 2 });
        Assert.False(await DesglosadaAsync(p, id));
        Assert.Equal("false", (await p.PorIdAsync(id)).Atributos["aria-checked"]);
        Assert.Empty(agregadas);

        // Espacio y la palomita la eligen; Enter la agrega a ella.
        await p.TeclaAsync(id, " ");
        Assert.Equal("true", (await p.PorIdAsync(id)).Atributos["aria-checked"]);
        await p.OprimirAsync(await p.PorIdAsync($"imp-marca-m{senalada.Id:N}"));
        Assert.Equal("false", (await p.PorIdAsync(id)).Atributos["aria-checked"]);
        await p.TeclaAsync(id, "Enter");
        Assert.Equal(senalada.Id, Assert.Single(Assert.Single(agregadas).DelModulo).Id);
        Assert.Empty(p.Errores);
    }

    [Fact]
    public async Task Sin_elegidas_Agregar_al_ticket_y_Servicio_son_para_la_senalada()
    {
        var (http, caja, servicios, _, _, sesion) = await PrepararAsync();
        var subidos = await SubirAsync(http, caja, ("Primera de la lista.pdf", 10), ("La del botón.pdf", 5));
        var delBoton = subidos[1];
        await using var _s = servicios;
        var agregadas = new List<ImpresionesPorCobrar.Elegidas>();
        await using var p = await AbrirAsync(servicios, Parametros(caja, sesion, agregadas.Add), delBoton.Documento);

        await ClicAsync(p, Tarjeta(delBoton));
        await p.OprimirAsync(await p.PorIdAsync("imp-servicio"));
        Assert.Contains($"Marcar como servicio: «{delBoton.Documento}»", PantallaSinNavegador.Limpio((await p.EsperarElementoAsync("imp-servicio-titulo")).Texto));
        Assert.DoesNotContain("más", PantallaSinNavegador.Limpio((await p.EsperarElementoAsync("imp-servicio-titulo")).Texto).Split('(')[0]);
        await p.OprimirAsync(await p.PorIdAsync("imp-servicio-volver"));

        await ClicAsync(p, Tarjeta(delBoton));
        await p.OprimirAsync(await p.PorIdAsync("imp-agregar"));
        Assert.Equal(delBoton.Id, Assert.Single(Assert.Single(agregadas).DelModulo).Id);
        Assert.Empty(p.Errores);
    }

    [Fact]
    public async Task Lo_del_dueno_clic_en_una_clic_en_otra_y_S_marca_solo_la_segunda()
    {
        var (http, caja, servicios, cliente, _, sesion) = await PrepararAsync();
        var subidos = await SubirAsync(http, caja, ("La que se cobra normal.pdf", 10), ("La del servicio.pdf", 5));
        var (normal, delServicio) = (subidos[0], subidos[1]);
        await using var _s = servicios;
        var agregadas = new List<ImpresionesPorCobrar.Elegidas>();
        await using var p = await AbrirAsync(servicios, Parametros(caja, sesion, agregadas.Add), normal.Documento);

        // Antes, los dos clics elegían las dos y S las marcaba juntas, con el mismo precio.
        await ClicAsync(p, Tarjeta(normal));
        await ClicAsync(p, Tarjeta(delServicio));
        await p.TeclaAsync(Tarjeta(delServicio), "s");
        var titulo = PantallaSinNavegador.Limpio((await p.EsperarElementoAsync("imp-servicio-titulo")).Texto);
        Assert.Contains($"«{delServicio.Documento}»", titulo);
        Assert.DoesNotContain(normal.Documento, titulo);
        Assert.DoesNotContain(" y 1 más", titulo);
        await p.EscribirAsync("imp-servicio-cobrado", "35");
        await p.TeclaAsync("imp-servicio-cobrado", "Enter");
        await CajaConVariasImpresoras.EsperarAsync(async () => (await cliente.ImpresionesPorCobrarAsync(caja.SucursalId, sesion.UsuarioId))
            .Single(t => t.Id == delServicio.Id).Servicio is { CobradoCentavos: 3500 }, "la del servicio marcada");
        Assert.Null((await cliente.ImpresionesPorCobrarAsync(caja.SucursalId, sesion.UsuarioId)).Single(t => t.Id == normal.Id).Servicio);
        Assert.Empty(agregadas);
        Assert.Empty(p.Errores);
    }

    [Fact]
    public async Task Con_otra_ya_en_el_ticket_Enter_y_Agregar_al_ticket_agregan_la_senalada()
    {
        // Tras el doble clic F2 sigue abierto y la que entró sigue elegida: Enter (o el botón) en otra señalada la agrega a ella también.
        var (http, caja, servicios, _, _, sesion) = await PrepararAsync();
        var subidos = await SubirAsync(http, caja, ("La que ya entró.pdf", 10), ("La señalada después.pdf", 5), ("La del botón después.pdf", 3));
        var (yaEntro, conEnter, conBoton) = (subidos[0], subidos[1], subidos[2]);
        await using var _s = servicios;
        var agregadas = new List<ImpresionesPorCobrar.Elegidas>();
        await using (var p = await AbrirAsync(servicios, Parametros(caja, sesion, agregadas.Add, [yaEntro.Id]), conEnter.Documento))
        {
            await ClicAsync(p, Tarjeta(conEnter));
            await p.TeclaAsync(Tarjeta(conEnter), "Enter");
            Assert.Equal(new[] { yaEntro.Id, conEnter.Id }.Order(), Assert.Single(agregadas).DelModulo.Select(t => t.Id).Order());
            Assert.Empty(p.Errores);
        }
        agregadas.Clear();
        await using (var p = await AbrirAsync(servicios, Parametros(caja, sesion, agregadas.Add, [yaEntro.Id]), conBoton.Documento))
        {
            await ClicAsync(p, Tarjeta(conBoton));
            await p.OprimirAsync(await p.PorIdAsync("imp-agregar"));
            Assert.Equal(new[] { yaEntro.Id, conBoton.Id }.Order(), Assert.Single(agregadas).DelModulo.Select(t => t.Id).Order());
            Assert.Empty(p.Errores);
        }
    }

    // ── Revisión C1: abierto desde un ticket, quitarle la palomita a una del ticket la saca, y Enter o los botones sin tocar nada no agregan la
    // que F2 enfocó solo. Solo toman la que el cajero señaló en esta vez (clic, ↑ ↓ o su flecha). ──

    private static async Task<List<Guid>> AgregadasAsync(List<ImpresionesPorCobrar.Elegidas> agregadas) =>
        Assert.Single(agregadas).DelModulo.Select(t => t.Id).Order().ToList();

    private async Task<(CajaDto Caja, ServiceProvider Servicios, SesionDto Sesion, TrabajoMedidoDto A, TrabajoMedidoDto B, TrabajoMedidoDto Y, TrabajoMedidoDto C)>
        CuatroAsync()
    {
        var (http, caja, servicios, _, _, sesion) = await PrepararAsync();
        // C es la más nueva: en ella pone F2 el cursor al abrir.
        var t = await SubirAsync(http, caja, ("A del ticket.pdf", 20), ("B del ticket.pdf", 15), ("Y otra.pdf", 10), ("C la más nueva.pdf", 1));
        return (caja, servicios, sesion, t[0], t[1], t[2], t[3]);
    }

    [Fact]
    public async Task Abierto_desde_el_ticket_quitarle_la_palomita_a_una_la_saca_con_Enter_o_con_el_boton()
    {
        var (caja, servicios, sesion, a, b, _, c) = await CuatroAsync();
        await using var _s = servicios;
        var agregadas = new List<ImpresionesPorCobrar.Elegidas>();

        // Ticket {A, B}: Espacio en A y Enter en A → {B}.
        await using (var p = await AbrirAsync(servicios, Parametros(caja, sesion, agregadas.Add, [a.Id, b.Id]), c.Documento))
        {
            await p.TeclaAsync(Tarjeta(a), " ");
            await p.TeclaAsync(Tarjeta(a), "Enter");
            Assert.Equal([b.Id], await AgregadasAsync(agregadas));
            Assert.Empty(p.Errores);
        }
        // Ticket {A, B}: la palomita de A y «Agregar al ticket» → {B}.
        agregadas.Clear();
        await using (var p = await AbrirAsync(servicios, Parametros(caja, sesion, agregadas.Add, [a.Id, b.Id]), c.Documento))
        {
            await p.OprimirAsync(await p.PorIdAsync($"imp-marca-m{a.Id:N}"));
            await p.OprimirAsync(await p.PorIdAsync("imp-agregar"));
            Assert.Equal([b.Id], await AgregadasAsync(agregadas));
            Assert.Empty(p.Errores);
        }
        // Ticket {A}: la palomita de A y el botón → no queda ninguna.
        agregadas.Clear();
        await using (var p = await AbrirAsync(servicios, Parametros(caja, sesion, agregadas.Add, [a.Id]), c.Documento))
        {
            await p.OprimirAsync(await p.PorIdAsync($"imp-marca-m{a.Id:N}"));
            await p.OprimirAsync(await p.PorIdAsync("imp-agregar"));
            Assert.Empty(await AgregadasAsync(agregadas));
            Assert.Empty(p.Errores);
        }
    }

    [Fact]
    public async Task Abierto_desde_el_ticket_sin_tocar_nada_Enter_y_los_botones_no_toman_la_que_F2_enfoco_solo()
    {
        var (caja, servicios, sesion, a, _, _, c) = await CuatroAsync();
        await using var _s = servicios;
        var agregadas = new List<ImpresionesPorCobrar.Elegidas>();

        // Ticket {A}; el cursor quedó solo en C. Enter → {A}.
        await using (var p = await AbrirAsync(servicios, Parametros(caja, sesion, agregadas.Add, [a.Id]), c.Documento))
        {
            await p.TeclaAsync(Tarjeta(c), "Enter");
            Assert.Equal([a.Id], await AgregadasAsync(agregadas));
        }
        // «Agregar al ticket» → {A}.
        agregadas.Clear();
        await using (var p = await AbrirAsync(servicios, Parametros(caja, sesion, agregadas.Add, [a.Id]), c.Documento))
        {
            await p.DispararAsync(await p.PorIdAsync(Tarjeta(c)), "onfocus", new FocusEventArgs());
            await p.OprimirAsync(await p.PorIdAsync("imp-agregar"));
            Assert.Equal([a.Id], await AgregadasAsync(agregadas));
        }
        // «Servicio» → el cuadro de A.
        agregadas.Clear();
        await using (var p = await AbrirAsync(servicios, Parametros(caja, sesion, agregadas.Add, [a.Id]), c.Documento))
        {
            await p.DispararAsync(await p.PorIdAsync(Tarjeta(c)), "onfocus", new FocusEventArgs());
            await p.OprimirAsync(await p.PorIdAsync("imp-servicio"));
            var titulo = PantallaSinNavegador.Limpio((await p.EsperarElementoAsync("imp-servicio-titulo")).Texto);
            Assert.Contains($"«{a.Documento}»", titulo);
            Assert.DoesNotContain(c.Documento, titulo);
            Assert.Empty(agregadas);
            Assert.Empty(p.Errores);
        }
    }

    [Fact]
    public async Task Abierto_desde_el_ticket_la_que_el_cajero_senala_si_la_toman_Enter_y_los_botones()
    {
        var (caja, servicios, sesion, a, _, y, c) = await CuatroAsync();
        await using var _s = servicios;
        var agregadas = new List<ImpresionesPorCobrar.Elegidas>();

        // Ticket {A}; ↓ hasta Y (como en el navegador, el foco llega a Y) y Enter → {A, Y}.
        async Task BajarHastaYAsync(PantallaSinNavegador p)
        {
            var orden = (await p.LeerAsync()).Elementos.Where(e => e.Atributos.GetValueOrDefault("data-tarjeta") is not null)
                .Select(e => e.Atributos["id"]?.ToString()).ToList();
            for (var i = orden.IndexOf(Tarjeta(c)); i < orden.IndexOf(Tarjeta(y)); i++)
            {
                await p.TeclaAsync(orden[i]!, "ArrowDown");
                await p.DispararAsync(await p.PorIdAsync(orden[i + 1]!), "onfocus", new FocusEventArgs());
            }
        }
        await using (var p = await AbrirAsync(servicios, Parametros(caja, sesion, agregadas.Add, [a.Id]), c.Documento))
        {
            await BajarHastaYAsync(p);
            await p.TeclaAsync(Tarjeta(y), "Enter");
            Assert.Equal(new[] { a.Id, y.Id }.Order(), await AgregadasAsync(agregadas));
        }
        // Con un clic en Y y «Agregar al ticket» → {A, Y}.
        agregadas.Clear();
        await using (var p = await AbrirAsync(servicios, Parametros(caja, sesion, agregadas.Add, [a.Id]), c.Documento))
        {
            await ClicAsync(p, Tarjeta(y));
            await p.OprimirAsync(await p.PorIdAsync("imp-agregar"));
            Assert.Equal(new[] { a.Id, y.Id }.Order(), await AgregadasAsync(agregadas));
        }
        // ↓ hasta Y y «Servicio» → el cuadro de Y.
        agregadas.Clear();
        await using (var p = await AbrirAsync(servicios, Parametros(caja, sesion, agregadas.Add, [a.Id]), c.Documento))
        {
            await BajarHastaYAsync(p);
            await p.OprimirAsync(await p.PorIdAsync("imp-servicio"));
            var titulo = PantallaSinNavegador.Limpio((await p.EsperarElementoAsync("imp-servicio-titulo")).Texto);
            Assert.Contains($"«{y.Documento}»", titulo);
            Assert.DoesNotContain(a.Documento, titulo);
            Assert.Empty(p.Errores);
        }
    }
}
