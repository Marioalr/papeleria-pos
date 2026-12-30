using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Interfaz.Componentes;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Pruebas.Servicio;

namespace PapeleriaPos.Pruebas.Interfaz;

/// <summary>
/// 1) El aviso de cuenta de Windows (<see cref="CajaDeLaCuenta.AbrelaDesdeLaVenta"/>) no ocupa una franja fuera de «!»: vive dentro de
/// <see cref="AvisosArriba"/> como informativo (no pinta cuenta ni estorba arriba de la venta).
/// 2) Una PC sin alta o dada de baja puede abrir <see cref="ActualizacionPrueba"/> desde <see cref="ConfigurarCaja"/> sin iniciar sesión ni
/// meter credenciales en el navegador.
/// </summary>
public sealed class AvisoCuentaYActualizacionSinAltaTests : IAsyncLifetime
{
    private readonly ServicioConImpresora _servicio = new();

    public Task InitializeAsync() => _servicio.InitializeAsync();

    public Task DisposeAsync() => _servicio.DisposeAsync();

    [Fact]
    public async Task Aviso_de_la_cuenta_no_sale_en_la_franja_y_vive_dentro_del_signo_de_avisos()
    {
        var http = _servicio.Fabrica.CreateClient();
        var caja = (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single();
        var r = await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("cajero", "1111"));
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        var cajero = (await r.Content.ReadFromJsonAsync<SesionDto>())!;

        var conexion = new ConexionCaja
        {
            Servicio = new Uri("http://localhost/"),
            CajaId = caja.Id,
            AvisoDeLaCuenta = CajaDeLaCuenta.AbrelaDesdeLaVenta,
        };
        var pagina = new PaginaQueContesta();
        await using var servicios = new ServiceCollection()
            .AddSingleton(conexion)
            .AddSingleton(new ClienteCaja(_servicio.Fabrica.CreateClient(), conexion))
            .AddSingleton<IJSRuntime>(pagina)
            .AddScoped<ModuloCaja>()
            .BuildServiceProvider();

        await using var franja = new PantallaSinNavegador(servicios);
        await franja.AbrirAsync<FranjaContingencia>(new());
        Assert.DoesNotContain(CajaDeLaCuenta.AbrelaDesdeLaVenta, PantallaSinNavegador.Limpio(await franja.TextoAsync()));

        await using var avisos = new PantallaSinNavegador(servicios);
        await avisos.AbrirAsync<AvisosArriba>(new() { [nameof(AvisosArriba.Caja)] = caja, [nameof(AvisosArriba.Sesion)] = cajero });

        var boton = await avisos.PorIdAsync("boton-avisos");
        Assert.Contains("tranquilo", boton.Clase);
        Assert.Equal("!", PantallaSinNavegador.Limpio(boton.Texto));

        await avisos.TeclaAsync("boton-avisos", "ArrowDown");
        var textoMenu = PantallaSinNavegador.Limpio(await avisos.TextoAsync());
        Assert.Contains(CajaDeLaCuenta.AbrelaDesdeLaVenta, textoMenu);
    }

    [Fact]
    public async Task Caja_sin_alta_puede_abrir_actualizacion_sin_iniciar_sesion()
    {
        var conexion = new ConexionCaja { Servicio = new Uri("http://localhost/"), PideAlta = true };
        var pagina = new PaginaQueContesta();
        await using var servicios = new ServiceCollection()
            .AddSingleton(conexion)
            .AddSingleton(new ClienteCaja(_servicio.Fabrica.CreateClient(), conexion))
            .AddSingleton<IJSRuntime>(pagina)
            .AddScoped<ModuloCaja>()
            .AgregarActualizacionPrueba(new EquipoDeNavegador(), GitHubPrueba.RepositorioPorOmision)
            .BuildServiceProvider();

        await using var pantalla = new PantallaSinNavegador(servicios);
        await pantalla.AbrirAsync<ConfigurarCaja>(new());

        var boton = await pantalla.PorIdAsync("alta-actualizar");
        Assert.Equal("Actualizar esta PC", PantallaSinNavegador.Limpio(boton.Texto));

        await pantalla.OprimirAsync(boton);
        var texto = PantallaSinNavegador.Limpio(await pantalla.TextoAsync());
        Assert.Contains("Token de GitHub", texto);
        Assert.Contains("Buscar actualización", texto);
    }
}
