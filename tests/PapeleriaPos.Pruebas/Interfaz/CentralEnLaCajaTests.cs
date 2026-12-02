using System.Net.Http.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.JSInterop;
using PapeleriaPos.Datos.Central;
using PapeleriaPos.Impresion;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Interfaz.Componentes;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Pruebas.Datos;
using PapeleriaPos.Pruebas.Servicio;
using PapeleriaPos.Servicio;
using PapeleriaPos.Servicio.Central;

namespace PapeleriaPos.Pruebas.Interfaz;

/// <summary>
/// Configuración › Central (docs/propuestas/central-subida-y-cuadre.md, «La tarjeta «Central»»), solo con el teclado: un código que no sirve
/// lo dice y regresa al código; Enter en el código enlaza y el foco va a «Desenlazar»; «Desenlazar» pide confirmar, Esc cancela, y al
/// desenlazar el foco vuelve a la dirección. Con un central de verdad en memoria.
/// </summary>
public sealed class CentralEnLaCajaTests : IAsyncLifetime
{
    private readonly string _carpeta = Path.Combine(Path.GetTempPath(), $"pos-central-caja-{Guid.NewGuid():N}");
    private FabricaDePrueba _central = null!;

    public Task InitializeAsync()
    {
        var datos = Path.Combine(_carpeta, "central");
        Directory.CreateDirectory(datos);
        _central = new FabricaDePrueba(b =>
        {
            b.UseSetting(ModoCentral.Clave, "Central");
            b.UseSetting("Datos:Carpeta", datos);
            b.ConfigureTestServices(s =>
            {
                s.RemoveAll<ReplicasDelCentral>();
                s.AddSingleton(new ReplicasDelCentral(datos, migrarNueva: CentralDePrueba.CopiarPlantillaAsync));
            });
        });
        _ = _central.Server;
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await _central.DisposeAsync();
        ArchivosDePrueba.BorrarCarpeta(_carpeta);
    }

    private sealed class Canal(FabricaDePrueba central) : CanalAlCentral
    {
        public override HttpClient Cliente(Uri direccion) => new(central.Server.CreateHandler(), disposeHandler: true) { BaseAddress = direccion };
    }

    [Fact]
    public async Task Se_enlaza_y_se_desenlaza_solo_con_el_teclado()
    {
        await using var tienda = await ServicioDePrueba.CrearEnCarpetaAsync(Path.Combine(_carpeta, "tienda"), s =>
        {
            s.RemoveAll<CanalAlCentral>();
            s.AddSingleton<CanalAlCentral>(new Canal(_central));
        });
        var http = tienda.Fabrica.CreateClient();
        var caja = (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single();
        var conexion = new ConexionCaja { Servicio = new Uri("http://localhost/"), CajaId = caja.Id };
        var pagina = new PaginaQueContesta();
        await using var servicios = new ServiceCollection()
            .AddSingleton(conexion)
            .AddSingleton(new ClienteCaja(tienda.Fabrica.CreateClient(), conexion))
            .AddSingleton<IImpresora>(new SinImpresora())
            .AddSingleton<IJSRuntime>(pagina)
            .AddScoped<ModuloCaja>()
            .AddSingleton(new RendimientoCaja())
            .BuildServiceProvider();
        var dueno = await servicios.GetRequiredService<ClienteCaja>().EntrarAsync("dueno", "3333");
        var p = new PantallaSinNavegador(servicios);
        await using var _ = p;
        await p.AbrirAsync<CentralConfiguracion>(new() { [nameof(CentralConfiguracion.Caja)] = caja, [nameof(CentralConfiguracion.Sesion)] = dueno });
        string? Enfocado() => (string?)pagina.Llamadas.LastOrDefault(l => l.Funcion == "enfocar").Argumentos?[0];

        await p.EsperarElementoAsync("central-direccion");
        Assert.Contains("no está enlazada", PantallaSinNavegador.Limpio(await p.TextoAsync()));
        await p.EscribirAsync("central-direccion", "http://100.64.0.10:5080");

        // Un código que no sirve: lo dice y el foco regresa al código.
        await p.EscribirAsync("central-codigo", "AAAA-AAAA-AAAA");
        await p.TeclaAsync("central-codigo", "Enter");
        await p.EsperarAsync(t => t.Contains("El código no sirve"), "que el código no sirve");
        Assert.Equal("#central-codigo", Enfocado());

        var configuracion = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Datos:Carpeta"] = Path.Combine(_carpeta, "central") }).Build();
        var salida = new StringWriter();
        await CodigoDeEnlaceDelCentral.CorrerAsync(configuracion, [], salida, new StringWriter());
        await p.EscribirAsync("central-codigo", System.Text.RegularExpressions.Regex.Match(salida.ToString(), "[A-Z2-9]{4}-[A-Z2-9]{4}-[A-Z2-9]{4}").Value);
        await p.TeclaAsync("central-codigo", "Enter");
        await p.EsperarElementoAsync("central-desenlazar");
        Assert.Contains("Enlazada con http://100.64.0.10:5080/", PantallaSinNavegador.Limpio(await p.TextoAsync()));
        Assert.Equal("#central-desenlazar", Enfocado());

        // Detenida: en el central le cambian la llave a esta sucursal (otro código con --reenlazar). Con el siguiente cambio, la tienda recibe
        // 401: la tarjeta lo dice en palabras del dueño, con qué hacer, y «Reintentar» se oprime con el teclado.
        var sucursal = caja.SucursalId;
        var reenlazar = new StringWriter();
        await CodigoDeEnlaceDelCentral.CorrerAsync(configuracion, [EnlaceDeSucursales.OpcionReenlazar, sucursal.ToString()], reenlazar, new StringWriter());
        var otraLlave = await _central.CreateClient().PostAsJsonAsync(PapeleriaPos.Nucleo.Central.ContratoDeSubida.RutaDelEnlace,
            new PapeleriaPos.Nucleo.Central.PedidoDeEnlace(1, System.Text.RegularExpressions.Regex.Match(reenlazar.ToString(), "[A-Z2-9]{4}-[A-Z2-9]{4}-[A-Z2-9]{4}").Value,
                sucursal, "Matriz"), PapeleriaPos.Nucleo.Central.ContratoDeSubida.Json);
        Assert.True(otraLlave.IsSuccessStatusCode);
        await using (var db = tienda.Base())
            await Microsoft.EntityFrameworkCore.RelationalDatabaseFacadeExtensions.ExecuteSqlRawAsync(db.Database,
                "UPDATE \"Departamentos\" SET \"Nombre\" = 'Para que suba' WHERE \"Id\" = (SELECT \"Id\" FROM \"Departamentos\" LIMIT 1)");
        await p.EsperarAsync(t => t.Contains("hay que enlazarla otra vez"), "la subida detenida", TimeSpan.FromMinutes(2));
        Assert.DoesNotContain("401", PantallaSinNavegador.Limpio(await p.TextoAsync()));
        await p.OprimirAsync(await p.PorIdAsync("central-reintentar"));
        Assert.Equal("#central-desenlazar", Enfocado());

        // «Desenlazar…» pide confirmar; Esc cancela y el foco regresa.
        await p.OprimirAsync(await p.PorIdAsync("central-desenlazar"));
        Assert.Equal("#central-cancelar", Enfocado());
        await p.TeclaAsync("central-confirmacion", "Escape");
        Assert.Equal("#central-desenlazar", Enfocado());
        await p.OprimirAsync(await p.PorIdAsync("central-desenlazar"));
        await p.OprimirAsync(await p.PorIdAsync("central-confirmar"));
        await p.EsperarElementoAsync("central-direccion");
        Assert.Equal("#central-direccion", Enfocado());
        Assert.Empty(p.Errores);
    }

    [Fact]
    public void Cada_estado_se_dice_en_palabras()
    {
        var hora = new DateTime(2026, 12, 2, 18, 30, 0, DateTimeKind.Utc);
        EstadoDelCentralDto Estado(string como, string? motivo = null, int pendientes = 0) => new(true, "http://central:5080/", como, motivo, hora, hora, pendientes, true);
        Assert.StartsWith("Al día", CentralConfiguracion.Describir(Estado("AlDia")));
        Assert.Contains("Faltan 1,234 por subir", CentralConfiguracion.Describir(Estado("Subiendo", pendientes: 1234)));
        Assert.Contains("Sin conexión con el central desde las 12:30", CentralConfiguracion.Describir(Estado("SinConexion")));
        Assert.Equal("Detenida: El central rechazó el lote. Última subida: 12:30.", CentralConfiguracion.Describir(Estado("Detenida", "El central rechazó el lote.")));
        Assert.StartsWith("En pausa: Modo de prueba", CentralConfiguracion.Describir(Estado("EnPausa", "Modo de prueba.")));
    }
}
