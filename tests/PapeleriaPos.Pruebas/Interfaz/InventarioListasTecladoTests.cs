using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Interfaz.Componentes;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Pruebas.Servicio;

namespace PapeleriaPos.Pruebas.Interfaz;

/// <summary>
/// Pruebas solo con teclado de Inventario (F4) y las listas de compras y órdenes (auditoría 2, ola 3 · 3B: A1-04 y A1-05).
/// </summary>
public sealed class InventarioListasTecladoTests(ServicioDePrueba servicio) : IClassFixture<ServicioDePrueba>
{
    private sealed record Caja(ClienteCaja Cliente, CajaDto Datos, SesionDto Dueno, PaginaQueContesta Pagina, ServiceProvider Servicios);

    private async Task<Caja> PrepararAsync()
    {
        var conexion = new ConexionCaja { Servicio = new Uri("http://localhost/") };
        var cliente = new ClienteCaja(new HttpClient(servicio.Fabrica.Server.CreateHandler()), conexion);
        var caja = (await cliente.CajasAsync()).Single();
        conexion.CajaId = caja.Id;
        var pagina = new PaginaQueContesta();
        var servicios = new ServiceCollection()
            .AddSingleton(conexion)
            .AddSingleton(cliente)
            .AddSingleton<IJSRuntime>(pagina)
            .AddScoped<ModuloCaja>()
            .BuildServiceProvider();
        var dueno = await cliente.EntrarAsync("dueno", "3333");
        return new Caja(cliente, caja, dueno, pagina, servicios);
    }

    private static string? UltimoFoco(PaginaQueContesta pagina, int desde = 0) =>
        pagina.Llamadas.Skip(desde).LastOrDefault(l => l.Funcion == "enfocar").Argumentos?.FirstOrDefault()?.ToString();

    private static async Task<ProveedorDto> ProveedorAsync(Caja c, string nombre) =>
        await c.Cliente.GuardarProveedorAsync(new SolicitudGuardarProveedor(c.Dueno.UsuarioId, c.Datos.SucursalId,
            new ProveedorDto(null, nombre, null, null, null, true)));

    [Fact]
    public async Task Inventario_enfoca_la_primera_tarjeta_al_abrir_y_la_tarjeta_usada_al_volver()
    {
        var c = await PrepararAsync();
        await using var p = new PantallaSinNavegador(c.Servicios);
        var instancia = await p.AbrirAsync<Inventario>(new()
        {
            [nameof(Inventario.Caja)] = c.Datos,
            [nameof(Inventario.Sesion)] = c.Dueno,
            [nameof(Inventario.Acceso)] = new PermisosDePagina(c.Dueno, null),
            [nameof(Inventario.EtiquetasPorImprimir)] = new EtiquetasPorImprimir(),
        });

        await p.EsperarAsync(_ => UltimoFoco(c.Pagina) == ".vn-tarea", "el cursor en la primera tarjeta al abrir");

        var antes = c.Pagina.Llamadas.Count;
        await p.DispararAsync(await p.PorIdAsync("tarea-Ordenes"), "onclick", new MouseEventArgs());
        await p.EsperarAsync(t => t.Contains("Nueva orden"), "la pantalla de órdenes");
        await p.EsperarAsync(_ => UltimoFoco(c.Pagina, antes) is "#orden-0" or "#ordenes-nueva", "el cursor en órdenes al abrir");

        antes = c.Pagina.Llamadas.Count;
        Assert.True(await p.Dispatcher.InvokeAsync(instancia.CerrarAsync));
        await p.EsperarAsync(_ => UltimoFoco(c.Pagina, antes) == "#tarea-Ordenes", "el cursor en la tarjeta de órdenes al volver");
        Assert.Empty(p.Errores);
    }

    [Fact]
    public async Task Compras_se_abre_con_cursor_y_se_recorre_y_abre_con_teclado()
    {
        var c = await PrepararAsync();
        var proveedor = await ProveedorAsync(c, $"Prov Compras {Guid.NewGuid():N}"[..24]);
        await c.Cliente.AbrirCompraAsync(new SolicitudAbrirCompra(c.Dueno.UsuarioId, c.Datos.SucursalId, proveedor.Id!.Value, "N-1"));
        await c.Cliente.AbrirCompraAsync(new SolicitudAbrirCompra(c.Dueno.UsuarioId, c.Datos.SucursalId, proveedor.Id!.Value, "N-2"));

        await using var p = new PantallaSinNavegador(c.Servicios);
        await p.AbrirAsync<Compras>(new()
        {
            [nameof(Compras.Caja)] = c.Datos,
            [nameof(Compras.Sesion)] = c.Dueno,
        });

        await p.EsperarAsync(t => t.Contains("Toca una compra"), "la lista de compras");
        await p.EsperarAsync(_ => UltimoFoco(c.Pagina) == "#compra-0", "el cursor en la primera compra");

        await p.DispararAsync(await p.PorIdAsync("compra-0"), "onkeydown", new KeyboardEventArgs { Key = "ArrowDown" });
        await p.EsperarAsync(_ => UltimoFoco(c.Pagina) == "#compra-1", "flecha abajo mueve a la segunda compra");

        await p.DispararAsync(await p.PorIdAsync("compra-1"), "onkeydown", new KeyboardEventArgs { Key = "ArrowUp" });
        await p.EsperarAsync(_ => UltimoFoco(c.Pagina) == "#compra-0", "flecha arriba regresa a la primera compra");

        await p.DispararAsync(await p.PorIdAsync("compra-0"), "onkeydown", new KeyboardEventArgs { Key = "Enter" });
        await p.EsperarAsync(t => t.Contains("Volver a las compras"), "compra abierta con Enter");
        Assert.Empty(p.Errores);
    }

    [Fact]
    public async Task Recibir_mercancia_enfoca_el_proveedor_al_abrir_y_vuelve_a_la_lista_al_cancelar()
    {
        var c = await PrepararAsync();
        await using var p = new PantallaSinNavegador(c.Servicios);
        await p.AbrirAsync<Compras>(new()
        {
            [nameof(Compras.Caja)] = c.Datos,
            [nameof(Compras.Sesion)] = c.Dueno,
            [nameof(Compras.EmpezarARecibir)] = true,
        });

        await p.EsperarAsync(_ => UltimoFoco(c.Pagina) == "#compra-proveedor", "el cursor en el selector de proveedor");
        var antes = c.Pagina.Llamadas.Count;
        await p.OprimirAsync(await p.BotonAsync("Cancelar"));
        await p.EsperarAsync(_ => UltimoFoco(c.Pagina, antes) is "#compra-0" or "#compras-nueva", "el cursor regresa a la lista");
        Assert.Empty(p.Errores);
    }

    [Fact]
    public async Task Ordenes_se_abre_con_cursor_y_se_recorre_y_abre_con_teclado()
    {
        var c = await PrepararAsync();
        var proveedor = await ProveedorAsync(c, $"Prov Ordenes {Guid.NewGuid():N}"[..24]);
        await c.Cliente.AbrirOrdenAsync(new SolicitudAbrirOrden(c.Dueno.UsuarioId, c.Datos.SucursalId, proveedor.Id!.Value, "O-1"));
        await c.Cliente.AbrirOrdenAsync(new SolicitudAbrirOrden(c.Dueno.UsuarioId, c.Datos.SucursalId, proveedor.Id!.Value, "O-2"));

        await using var p = new PantallaSinNavegador(c.Servicios);
        await p.AbrirAsync<Ordenes>(new()
        {
            [nameof(Ordenes.Caja)] = c.Datos,
            [nameof(Ordenes.Sesion)] = c.Dueno,
        });

        await p.EsperarAsync(t => t.Contains("Toca una orden"), "la lista de órdenes");
        await p.EsperarAsync(_ => UltimoFoco(c.Pagina) == "#orden-0", "el cursor en la primera orden");

        await p.DispararAsync(await p.PorIdAsync("orden-0"), "onkeydown", new KeyboardEventArgs { Key = "ArrowDown" });
        await p.EsperarAsync(_ => UltimoFoco(c.Pagina) == "#orden-1", "flecha abajo mueve a la segunda orden");

        await p.DispararAsync(await p.PorIdAsync("orden-1"), "onkeydown", new KeyboardEventArgs { Key = "ArrowUp" });
        await p.EsperarAsync(_ => UltimoFoco(c.Pagina) == "#orden-0", "flecha arriba regresa a la primera orden");

        await p.DispararAsync(await p.PorIdAsync("orden-0"), "onkeydown", new KeyboardEventArgs { Key = "Enter" });
        await p.EsperarAsync(t => t.Contains("Volver a las órdenes"), "orden abierta con Enter");
        Assert.Empty(p.Errores);
    }

    [Fact]
    public async Task Sugerido_enfoca_volver_a_calcular_al_abrir()
    {
        var c = await PrepararAsync();
        await using var p = new PantallaSinNavegador(c.Servicios);
        await p.AbrirAsync<Sugerido>(new()
        {
            [nameof(Sugerido.Caja)] = c.Datos,
            [nameof(Sugerido.Sesion)] = c.Dueno,
        });

        await p.EsperarAsync(_ => UltimoFoco(c.Pagina) == "#sugerido-recalcular", "el cursor en volver a calcular");
        Assert.Empty(p.Errores);
    }

    [Fact]
    public async Task Conteo_completo_enfoca_actualizar_al_abrir()
    {
        var c = await PrepararAsync();
        await using var p = new PantallaSinNavegador(c.Servicios);
        await p.AbrirAsync<ConteoCompleto>(new()
        {
            [nameof(ConteoCompleto.Caja)] = c.Datos,
            [nameof(ConteoCompleto.Sesion)] = c.Dueno,
        });

        await p.EsperarAsync(_ => UltimoFoco(c.Pagina) == "#conteo-actualizar", "el cursor en actualizar");
        Assert.Empty(p.Errores);
    }

    [Fact]
    public async Task Traspasos_enfoca_nuevo_traspaso_al_abrir()
    {
        var c = await PrepararAsync();
        await using var p = new PantallaSinNavegador(c.Servicios);
        await p.AbrirAsync<Traspasos>(new()
        {
            [nameof(Traspasos.Caja)] = c.Datos,
            [nameof(Traspasos.Sesion)] = c.Dueno,
        });

        await p.EsperarAsync(_ => UltimoFoco(c.Pagina) == "#traspaso-nuevo", "el cursor en nuevo traspaso");
        Assert.Empty(p.Errores);
    }
}
