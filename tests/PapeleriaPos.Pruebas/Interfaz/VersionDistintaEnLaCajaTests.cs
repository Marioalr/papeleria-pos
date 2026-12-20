using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using PapeleriaPos.Impresion;
using PapeleriaPos.Impresiones.Contratos;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Interfaz.Componentes;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Usuarios;
using PapeleriaPos.Pruebas.Servicio;

namespace PapeleriaPos.Pruebas.Interfaz;

/// <summary>
/// Aviso cuando una caja secundaria corre con una versión distinta a la de la caja principal (auditoría 2, A12-07):
/// chip ámbar «versión distinta» en la barra superior de la venta, explicación en Configuración › Acerca de › Versión
/// y error claro en el transporte ante un 426.
/// </summary>
public sealed class VersionDistintaEnLaCajaTests : IDisposable
{
    private readonly string _baseLocal = Path.Combine(Path.GetTempPath(), $"version-caja-{Guid.NewGuid():N}.db");

    public void Dispose() => ArchivosDePrueba.BorrarBase(_baseLocal);

    private sealed class NavegacionDePrueba : NavigationManager
    {
        public NavegacionDePrueba() => Initialize("http://localhost/", "http://localhost/");
        protected override void NavigateToCore(string uri, bool forceLoad) { }
    }

    private sealed class ManejadorEstado(Func<EstadoServicioDto> estado, Func<HttpRequestMessage, HttpResponseMessage?>? otro = null) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (otro?.Invoke(request) is { } respuesta)
                return Task.FromResult(respuesta);

            var ruta = request.RequestUri?.AbsolutePath ?? "";
            if (ruta.StartsWith("/api/estado", StringComparison.Ordinal))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(estado()),
                });
            }
            if (ruta.Contains("/impresiones/por-cobrar/cuantas", StringComparison.Ordinal))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(new ResumenPorCobrarDto(0, 0, 0, 0, false, null, null)),
                });
            }
            if (ruta.EndsWith("/configuracion/sucursal", StringComparison.Ordinal))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(new ConfiguracionSucursalDto(
                        null, null, null, new TimeOnly(8, 0), new TimeOnly(20, 0), null, null, 0)),
                });
            }
            if (ruta.EndsWith("/configuracion/ticket", StringComparison.Ordinal))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(new ConfiguracionTicketDto([], [], null, null)),
                });
            }
            if (ruta.Contains("/interruptor", StringComparison.Ordinal))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(new InterruptorDto(false, EstadoDelInterruptor.Apagado, null, null, null, null, false, 0, null, null, [])),
                });
            }
            if (ruta.EndsWith("/copia", StringComparison.Ordinal) || ruta.Contains("/copia/", StringComparison.Ordinal))
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("[]", System.Text.Encoding.UTF8, "application/json") });
        }
    }

    private static EstadoServicioDto EstadoConVersion(string version) =>
        new("Papelería POS", version, ["Matriz"], UnaSolaCaja: false, VersionDatos: 1, Prueba: false,
            VersionExistencias: 1, Base: Guid.Empty, FormatoCopia: 1, Red: new RedDeLaPrincipalDto(true, true));

    [Fact]
    public async Task En_caja_secundaria_muestra_chip_ambar_y_nota_en_acerca_de_cuando_la_version_difiere()
    {
        var versionPrincipal = "9.9.9";
        var sucursalId = Guid.NewGuid();
        var cajaId = Guid.NewGuid();
        var caja = new CajaDto(cajaId, "Caja 2", "B", sucursalId, "Matriz", "PC-2");
        var sesion = new SesionDto(Guid.NewGuid(), "Cajera", Rol.Cajero);

        var manejador = new ManejadorEstado(() => EstadoConVersion(versionPrincipal));
        using var http = new HttpClient(manejador) { BaseAddress = new Uri("http://caja1:5080/") };
        var conexion = new ConexionCaja { Servicio = new Uri("http://caja1:5080/"), CajaId = cajaId, Llave = "llave" };
        var almacen = new AlmacenLocal(_baseLocal);
        var contingencia = new Contingencia(almacen, http, conexion);
        try
        {

        // El latido de fondo actualiza VersionDeLaPrincipal desde /api/estado.
        await contingencia.LatidoAsync();
        Assert.Equal(versionPrincipal, contingencia.VersionDeLaPrincipal);

        await using var servicios = new ServiceCollection()
            .AddSingleton(conexion)
            .AddSingleton(new ClienteCaja(http, conexion))
            .AddSingleton(contingencia)
            .AddSingleton<IImpresora>(new SinImpresora())
            .AddSingleton<IJSRuntime>(new PaginaQueContesta())
            .AddScoped<ModuloCaja>()
            .AddSingleton(new RendimientoCaja())
            .AddSingleton<NavigationManager>(new NavegacionDePrueba())
            .BuildServiceProvider();

        await using (var estado = new PantallaSinNavegador(servicios))
        {
            await estado.AbrirAsync<EstadoCaja>(new() { [nameof(EstadoCaja.Caja)] = caja, [nameof(EstadoCaja.Sesion)] = sesion });
            var chip = await estado.PorIdAsync("chip-version-distinta");
            Assert.Equal("vn-chip-estado aviso", chip.Clase);
            Assert.Equal("versión distinta", PantallaSinNavegador.Limpio(chip.Texto));
            Assert.Contains(versionPrincipal, chip.Atributos["title"]?.ToString());
        }

        // Configuración › Acerca de › Versión (abierta con teclado): menciona la versión de la caja principal.
        await using (var config = new PantallaSinNavegador(servicios))
        {
            await config.AbrirAsync<Configuracion>(new()
            {
                [nameof(Configuracion.Caja)] = caja,
                [nameof(Configuracion.Sesion)] = sesion,
                [nameof(Configuracion.AlCambiar)] = new EventCallback(null, (Action)(() => { })),
                [nameof(Configuracion.AlNoGuardar)] = new EventCallback<string>(null, (Action<string>)(_ => { })),
            });
            await config.EsperarAsync(t => !t.Contains("Cargando…"), "carga de configuración");
            await config.OprimirAsync(await config.PorIdAsync("cfg-acerca"));
            var texto = PantallaSinNavegador.Limpio(await config.TextoAsync());
            Assert.Contains($"versión distinta: la caja principal tiene la {versionPrincipal}", texto);
        }

        // Si las versiones coinciden, el chip y la nota desaparecen.
        versionPrincipal = Transporte.VersionActual;
        await contingencia.LatidoAsync();
        Assert.Null(EstadoCaja.VersionDistinta(contingencia, conexion));
        await using (var estadoIgual = new PantallaSinNavegador(servicios))
        {
            await estadoIgual.AbrirAsync<EstadoCaja>(new() { [nameof(EstadoCaja.Caja)] = caja, [nameof(EstadoCaja.Sesion)] = sesion });
            Assert.DoesNotContain((await estadoIgual.LeerAsync()).Elementos, e => e.Id == "chip-version-distinta");
        }

        // En la caja principal (loopback), nunca muestra el chip de versión distinta.
        var conexionLocal = new ConexionCaja { Servicio = new Uri("http://127.0.0.1:5080/"), CajaId = cajaId };
        Assert.Null(EstadoCaja.VersionDistinta(contingencia, conexionLocal));
        }
        finally
        {
            contingencia.Cerrar();
        }
    }

    [Fact]
    public async Task El_transporte_da_un_mensaje_claro_si_recibe_426_sin_cuerpo()
    {
        var manejador = new ManejadorEstado(
            () => EstadoConVersion("1.0.0"),
            _ => new HttpResponseMessage(HttpStatusCode.UpgradeRequired));
        using var http = new HttpClient(manejador) { BaseAddress = new Uri("http://caja1:5080/") };
        var transporte = new Transporte(http, new ConexionCaja { Servicio = new Uri("http://caja1:5080/") }, null);

        var ex = await Assert.ThrowsAsync<ErrorCaja>(() => transporte.GetAsync<EstadoServicioDto>("api/estado"));
        Assert.Equal((int)HttpStatusCode.UpgradeRequired, ex.Estado);
        Assert.Contains("versiones distintas", ex.Message);
    }
}
