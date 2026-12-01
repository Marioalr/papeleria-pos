using System.Net.Http.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using PapeleriaPos.Impresion;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Interfaz.Componentes;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Pruebas.Servicio;

namespace PapeleriaPos.Pruebas.Interfaz;

/// <summary>
/// Configuración › Venta y cobro › Rastreo de copias (docs/propuestas/cuenta-de-copias.md, paso 1): la casilla se guarda al momento (con el
/// teclado, Espacio sobre la casilla, como en el navegador) y el botón para agregar un producto de copias abre la búsqueda.
/// </summary>
public sealed class RastreoDeCopiasEnLaCajaTests
{
    private sealed class NavegacionDePrueba : NavigationManager
    {
        public NavegacionDePrueba() => Initialize("http://localhost/", "http://localhost/");

        protected override void NavigateToCore(string uri, bool forceLoad)
        {
        }
    }

    private static ServiceProvider Servicios(ConexionCaja conexion, HttpClient http, PaginaQueContesta? pagina = null) =>
        new ServiceCollection()
            .AddSingleton(conexion)
            .AddSingleton(new ClienteCaja(http, conexion))
            .AddSingleton<IImpresora>(new SinImpresora())
            .AddSingleton<IJSRuntime>(pagina ?? new PaginaQueContesta())
            .AddScoped<ModuloCaja>()
            .AddSingleton(new RendimientoCaja())
            .AddSingleton(new InstalacionDeLaCaja(null))
            .AddSingleton<NavigationManager>(new NavegacionDePrueba())
            .BuildServiceProvider();

    [Fact]
    public async Task La_casilla_lo_enciende_y_lo_apaga_al_momento()
    {
        await using var propio = await ServicioDePrueba.CrearAsync();
        var http = propio.Fabrica.CreateClient();
        var caja = (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single();
        var conexion = new ConexionCaja { Servicio = new Uri("http://localhost/"), CajaId = caja.Id };
        await using var servicios = Servicios(conexion, propio.Fabrica.CreateClient());
        var cliente = servicios.GetRequiredService<ClienteCaja>();
        var dueno = await cliente.EntrarAsync("dueno", "3333");
        var p = new PantallaSinNavegador(servicios);
        await using var _ = p;
        await p.AbrirAsync<RastreoDeCopiasConfiguracion>(new() { [nameof(RastreoDeCopiasConfiguracion.Caja)] = caja,
            [nameof(RastreoDeCopiasConfiguracion.Sesion)] = dueno });

        var casilla = await p.EsperarElementoAsync("rastreo-copias");
        Assert.Contains("Ninguno: solo cuentan las copias cobradas en F2.", PantallaSinNavegador.Limpio(await p.TextoAsync()));
        await p.DispararAsync(casilla, "onchange", new ChangeEventArgs { Value = true });
        Assert.True((await cliente.RastreoDeCopiasAsync(caja.SucursalId)).Encendido);
        await p.DispararAsync(await p.PorIdAsync("rastreo-copias"), "onchange", new ChangeEventArgs { Value = false });
        Assert.False((await cliente.RastreoDeCopiasAsync(caja.SucursalId)).Encendido);

        await p.OprimirAsync(await p.PorIdAsync("rastreo-agregar"));
        Assert.Contains("Busca el producto de copias", PantallaSinNavegador.Limpio(await p.TextoAsync()));
        Assert.Empty(p.Errores);
    }

    /// <summary>Solo teclado (revisión del #300): el foco no se pierde al quitar ni al agregar, y Esc cierra la búsqueda.</summary>
    [Fact]
    public async Task Con_el_teclado_el_foco_no_se_pierde_y_Esc_cierra_la_busqueda()
    {
        await using var propio = await ServicioDePrueba.CrearAsync();
        var http = propio.Fabrica.CreateClient();
        var caja = (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single();
        var conexion = new ConexionCaja { Servicio = new Uri("http://localhost/"), CajaId = caja.Id };
        var pagina = new PaginaQueContesta();
        await using var servicios = Servicios(conexion, propio.Fabrica.CreateClient(), pagina);
        var cliente = servicios.GetRequiredService<ClienteCaja>();
        var dueno = await cliente.EntrarAsync("dueno", "3333");
        var productos = new List<Guid>();
        foreach (var codigo in (await cliente.CatalogoAsync(caja.SucursalId, null, null, false, false)).Select(c => c.Codigo).OfType<string>().Take(2))
            productos.Add((await cliente.PorCodigoAsync(codigo, caja.SucursalId))!.VarianteId);
        Assert.Equal(2, productos.Count);
        await cliente.GuardarRastreoDeCopiasAsync(caja.Id, new SolicitudRastreoDeCopias(dueno.UsuarioId, true, productos));
        var p = new PantallaSinNavegador(servicios);
        await using var _ = p;
        await p.AbrirAsync<RastreoDeCopiasConfiguracion>(new() { [nameof(RastreoDeCopiasConfiguracion.Caja)] = caja,
            [nameof(RastreoDeCopiasConfiguracion.Sesion)] = dueno });
        string? Enfocado() => (string?)pagina.Llamadas.LastOrDefault(l => l.Funcion == "enfocar").Argumentos?[0];

        // «Agregar»: el cursor al cuadro de búsqueda; Esc la cierra y el cursor vuelve a «Agregar».
        await p.OprimirAsync(await p.EsperarElementoAsync("rastreo-agregar"));
        Assert.Equal("#buscar", Enfocado());
        await p.TeclaAsync("rastreo-buscar", "Escape");
        Assert.DoesNotContain("Busca el producto de copias", PantallaSinNavegador.Limpio(await p.TextoAsync()));
        Assert.Equal("#rastreo-agregar", Enfocado());

        // Quitar el primero: el cursor al siguiente «Quitar»; quitar el último: a «Agregar».
        await p.OprimirAsync(await p.PorIdAsync("rastreo-quitar-0"));
        Assert.Single((await cliente.RastreoDeCopiasAsync(caja.SucursalId)).Productos);
        Assert.Equal("#rastreo-quitar-0", Enfocado());
        await p.OprimirAsync(await p.PorIdAsync("rastreo-quitar-0"));
        Assert.Empty((await cliente.RastreoDeCopiasAsync(caja.SucursalId)).Productos);
        Assert.Equal("#rastreo-agregar", Enfocado());
        Assert.Empty(p.Errores);
    }
}
