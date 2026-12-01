using System.Net.Http.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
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

    private static Dictionary<string, object?> Parametros(CajaDto caja, SesionDto sesion, Action<ImpresionesPorCobrar.Elegidas> alAgregar) => new()
    {
        [nameof(ImpresionesPorCobrar.Caja)] = caja, [nameof(ImpresionesPorCobrar.Sesion)] = sesion,
        [nameof(ImpresionesPorCobrar.AlAgregar)] = EventCallback.Factory.Create(new object(), alAgregar),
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
}
