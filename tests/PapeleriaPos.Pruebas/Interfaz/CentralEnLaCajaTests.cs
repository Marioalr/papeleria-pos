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
/// Configuración › Central (docs/propuestas/central-subida-y-cuadre.md, «La tarjeta «Central»»), solo con el teclado: Enter en el código pasa
/// al PIN; un código que no sirve lo dice y regresa al código; un PIN equivocado lo dice, se borra y regresa al PIN; Enter en el PIN enlaza y
/// el foco va a «Desenlazar»; «Desenlazar» pide confirmar con el PIN (el foco va a él), Esc cancela, y al desenlazar el foco vuelve a la
/// dirección. Solo se enlaza, se reintenta y se desenlaza desde la ventana de la caja principal, y la tarjeta solo sale con el central encendido en la PC del servicio. Con un central de verdad en memoria.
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

    /// <summary>La tienda, con el central encendido en su PC salvo que se diga otra cosa.</summary>
    private Task<ServicioDePrueba> TiendaAsync(bool conCentral = true) =>
        ServicioDePrueba.CrearEnCarpetaAsync(Path.Combine(_carpeta, "tienda"), s =>
        {
            s.RemoveAll<CanalAlCentral>();
            s.AddSingleton<CanalAlCentral>(new Canal(_central));
        }, conCentral ? [(EnlaceConElCentral.ClaveActivo, "true")] : []);

    /// <summary>Da de alta una caja (con el PIN del dueño) y regresa su llave: con <paramref name="cajaId"/>, esa; si no, una nueva.</summary>
    private static async Task<AltaCajaDto> AltaAsync(ServicioDePrueba tienda, Guid sucursal, Guid? cajaId, string? nombre = null, string? serie = null)
    {
        var respuesta = await tienda.Fabrica.CreateClient().PostAsJsonAsync("api/alta?tipo=caja",
            new SolicitudAltaCaja("dueno", "3333", sucursal, cajaId, nombre, serie, "Equipo de prueba"));
        Assert.True(respuesta.IsSuccessStatusCode, await respuesta.Content.ReadAsStringAsync());
        return (await respuesta.Content.ReadFromJsonAsync<AltaCajaDto>())!;
    }

    /// <summary>Lo que necesita una pantalla de la caja, con su conexión (y su llave, si la tiene).</summary>
    private static ServiceProvider Servicios(ServicioDePrueba tienda, ConexionCaja conexion, PaginaQueContesta pagina) =>
        new ServiceCollection()
            .AddSingleton(conexion)
            .AddSingleton(new ClienteCaja(tienda.Fabrica.CreateClient(), conexion))
            .AddSingleton<IImpresora>(new SinImpresora())
            .AddSingleton<IJSRuntime>(pagina)
            .AddScoped<ModuloCaja>()
            .AddSingleton(new RendimientoCaja())
            .AddSingleton(new InstalacionDeLaCaja(null))
            .AddSingleton<NavigationManager>(new NavegacionDePrueba())
            .BuildServiceProvider();

    private sealed class NavegacionDePrueba : NavigationManager
    {
        public NavegacionDePrueba() => Initialize("http://localhost/", "http://localhost/");

        protected override void NavigateToCore(string uri, bool forceLoad)
        {
        }
    }

    [Fact]
    public async Task Se_enlaza_y_se_desenlaza_solo_con_el_teclado()
    {
        await using var tienda = await TiendaAsync();
        var http = tienda.Fabrica.CreateClient();
        var caja = (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single();
        // La ventana de la caja principal, en la PC del servicio, con su llave: solo desde ahí se enlaza.
        var conexion = new ConexionCaja { Servicio = new Uri("http://localhost/"), CajaId = caja.Id, Llave = (await AltaAsync(tienda, caja.SucursalId, caja.Id)).Llave };
        var pagina = new PaginaQueContesta();
        await using var servicios = Servicios(tienda, conexion, pagina);
        var dueno = await servicios.GetRequiredService<ClienteCaja>().EntrarAsync("dueno", "3333");
        var p = new PantallaSinNavegador(servicios);
        await using var _ = p;
        await p.AbrirAsync<CentralConfiguracion>(new() { [nameof(CentralConfiguracion.Caja)] = caja, [nameof(CentralConfiguracion.Sesion)] = dueno });
        string? Enfocado() => (string?)pagina.Llamadas.LastOrDefault(l => l.Funcion == "enfocar").Argumentos?[0];

        await p.EsperarElementoAsync("central-direccion");
        Assert.Contains("no está enlazada", PantallaSinNavegador.Limpio(await p.TextoAsync()));

        // Una dirección que no es la de NetBird (la red de la tienda): lo dice, sin gastar el PIN, y el foco regresa a la dirección.
        await p.EscribirAsync("central-direccion", "http://192.168.1.10:5080");
        await p.EscribirAsync("central-codigo", "AAAA-AAAA-AAAA");
        await p.EscribirAsync("central-pin", "3333");
        await p.TeclaAsync("central-pin", "Enter");
        await p.EsperarAsync(t => t.Contains("solo la IP de NetBird del central"), "que la dirección no es de NetBird");
        Assert.Equal("#central-direccion", Enfocado());
        Assert.Equal("", (await p.PorIdAsync("central-pin")).Valor);
        await p.EscribirAsync("central-direccion", "http://100.64.0.10:5080");

        // El PIN de quien enlaza, como al restaurar: con su etiqueta, sin que se vea lo que se escribe.
        var campoPin = await p.PorIdAsync("central-pin");
        Assert.Equal("password", campoPin.Atributos["type"]);
        Assert.Contains("Tu PIN", PantallaSinNavegador.Limpio(await p.TextoAsync()));

        // Enter en el código sin PIN pasa al PIN. Un código que no sirve: lo dice, el PIN se borra y el foco regresa al código.
        await p.EscribirAsync("central-codigo", "AAAA-AAAA-AAAA");
        await p.TeclaAsync("central-codigo", "Enter");
        Assert.Equal("#central-pin", Enfocado());
        await p.EscribirAsync("central-pin", "3333");
        await p.TeclaAsync("central-pin", "Enter");
        await p.EsperarAsync(t => t.Contains("El código no sirve"), "que el código no sirve");
        Assert.Equal("#central-codigo", Enfocado());
        Assert.Equal("", (await p.PorIdAsync("central-pin")).Valor);

        var configuracion = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Datos:Carpeta"] = Path.Combine(_carpeta, "central") }).Build();
        var salida = new StringWriter();
        await CodigoDeEnlaceDelCentral.CorrerAsync(configuracion, [], salida, new StringWriter());
        await p.EscribirAsync("central-codigo", System.Text.RegularExpressions.Regex.Match(salida.ToString(), "[A-Z2-9]{4}-[A-Z2-9]{4}-[A-Z2-9]{4}").Value);
        await p.TeclaAsync("central-codigo", "Enter");
        Assert.Equal("#central-pin", Enfocado());

        // Un PIN que no es el suyo: lo dice, se borra y el foco se queda en el PIN.
        await p.EscribirAsync("central-pin", "1111");
        await p.TeclaAsync("central-pin", "Enter");
        await p.EsperarAsync(t => t.Contains("Ese no es tu PIN."), "el PIN equivocado");
        Assert.Equal("#central-pin", Enfocado());
        Assert.Equal("", (await p.PorIdAsync("central-pin")).Valor);

        // Con el suyo, Enter en el PIN enlaza.
        await p.EscribirAsync("central-pin", "3333");
        await p.TeclaAsync("central-pin", "Enter");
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

        // «Desenlazar…» pide confirmar con el PIN, con lo que cuesta enlazar otra vez: el foco va al PIN. Esc es de la confirmación (data-esc
        // en ella, en el PIN y en sus botones: la caja no cierra la Configuración), la cancela, borra el PIN y el foco regresa, esté donde esté
        // el foco adentro.
        await p.OprimirAsync(await p.PorIdAsync("central-desenlazar"));
        Assert.Equal("#central-pin-desenlazar", Enfocado());
        var confirmacion = PantallaSinNavegador.Limpio((await p.PorIdAsync("central-confirmacion")).Texto);
        Assert.Contains($"central-codigo --reenlazar {sucursal}", confirmacion);
        Assert.Contains("10 minutos", confirmacion);
        Assert.Contains("Tu PIN", confirmacion);
        Assert.Equal("password", (await p.PorIdAsync("central-pin-desenlazar")).Atributos["type"]);
        // En el navegador, el Esc de un botón sube a la confirmación (aquí no sube solo: se manda a ella).
        foreach (var id in new[] { "central-confirmacion", "central-pin-desenlazar", "central-cancelar", "central-confirmar" })
            Assert.True((await p.PorIdAsync(id)).Atributos.ContainsKey("data-esc"), id);
        Assert.True((await p.PorIdAsync("central-confirmacion")).Eventos.ContainsKey("onkeydown"));
        await p.EscribirAsync("central-pin-desenlazar", "3333");
        await p.TeclaAsync("central-confirmacion", "Escape");
        Assert.Equal("#central-desenlazar", Enfocado());
        Assert.DoesNotContain((await p.LeerAsync()).Elementos, e => e.Id == "central-confirmacion");

        // Al volver, el PIN está vacío. Un PIN que no es el suyo: lo dice, se borra, el foco regresa al PIN y sigue enlazada.
        await p.OprimirAsync(await p.PorIdAsync("central-desenlazar"));
        Assert.Equal("", (await p.PorIdAsync("central-pin-desenlazar")).Valor);
        await p.EscribirAsync("central-pin-desenlazar", "1111");
        await p.TeclaAsync("central-pin-desenlazar", "Enter");
        await p.EsperarAsync(t => t.Contains("Ese no es tu PIN."), "el PIN equivocado al desenlazar");
        Assert.Equal("#central-pin-desenlazar", Enfocado());
        Assert.Equal("", (await p.PorIdAsync("central-pin-desenlazar")).Valor);
        Assert.Contains("Enlazada con", PantallaSinNavegador.Limpio(await p.TextoAsync()));

        // Con el suyo, Enter en el PIN desenlaza y el foco vuelve a la dirección.
        await p.EscribirAsync("central-pin-desenlazar", "3333");
        await p.TeclaAsync("central-pin-desenlazar", "Enter");
        await p.EsperarElementoAsync("central-direccion");
        Assert.Equal("#central-direccion", Enfocado());
        Assert.Empty(p.Errores);
    }

    [Fact]
    public async Task Desde_otra_caja_la_tarjeta_dice_donde_se_enlaza_y_no_ofrece_enlazar()
    {
        await using var tienda = await TiendaAsync();
        var principal = (await tienda.Fabrica.CreateClient().GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single();
        var otra = await AltaAsync(tienda, principal.SucursalId, null, "Caja de prueba", "B");
        var conexion = new ConexionCaja { Servicio = new Uri("http://localhost/"), CajaId = otra.Caja.Id, Llave = otra.Llave };
        await using var servicios = Servicios(tienda, conexion, new PaginaQueContesta());
        var dueno = await servicios.GetRequiredService<ClienteCaja>().EntrarAsync("dueno", "3333");
        await using var p = new PantallaSinNavegador(servicios);
        await p.AbrirAsync<CentralConfiguracion>(new() { [nameof(CentralConfiguracion.Caja)] = otra.Caja, [nameof(CentralConfiguracion.Sesion)] = dueno });

        await p.EsperarAsync(t => t.Contains("no está enlazada"), "la tarjeta");
        var texto = PantallaSinNavegador.Limpio(await p.TextoAsync());
        Assert.Contains("Se enlaza desde la caja principal", texto);
        var (_, elementos) = await p.LeerAsync();
        foreach (var id in new[] { "central-direccion", "central-codigo", "central-pin", "central-enlazar" })
            Assert.DoesNotContain(elementos, e => e.Id == id);
        Assert.Empty(p.Errores);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task La_tarjeta_Central_solo_sale_con_el_central_encendido_en_la_PC_del_servicio(bool conCentral)
    {
        await using var tienda = await TiendaAsync(conCentral);
        var caja = (await tienda.Fabrica.CreateClient().GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single();
        var conexion = new ConexionCaja { Servicio = new Uri("http://localhost/"), CajaId = caja.Id, Llave = (await AltaAsync(tienda, caja.SucursalId, caja.Id)).Llave };
        await using var servicios = Servicios(tienda, conexion, new PaginaQueContesta());
        var dueno = await servicios.GetRequiredService<ClienteCaja>().EntrarAsync("dueno", "3333");
        await using var p = new PantallaSinNavegador(servicios);
        await p.AbrirAsync<Configuracion>(new()
        {
            [nameof(Configuracion.Caja)] = caja,
            [nameof(Configuracion.Sesion)] = dueno,
            [nameof(Configuracion.AlCambiar)] = new EventCallback(null, (Action)(() => { })),
            [nameof(Configuracion.AlNoGuardar)] = new EventCallback<string>(null, (Action<string>)(_ => { })),
        });
        await p.EsperarAsync(t => !t.Contains("Cargando…"), "lo guardado");
        // Los demás grupos de quien configura la tienda sí están (Respaldos, por ejemplo); el del central, solo si está encendido.
        await p.PorIdAsync("cfg-respaldos");
        Assert.Equal(conCentral, (await p.LeerAsync()).Elementos.Any(e => e.Id == "cfg-central"));
        // Tampoco sale al buscar.
        await p.EscribirAsync("cfg-busca", "netbird");
        Assert.Equal(conCentral, PantallaSinNavegador.Limpio(await p.TextoAsync()).Contains("Enlace con el central", StringComparison.Ordinal));
        Assert.Empty(p.Errores);
    }

    [Fact]
    public void Cada_estado_se_dice_en_palabras()
    {
        var hora = new DateTime(2026, 12, 2, 18, 30, 0, DateTimeKind.Utc);
        EstadoDelCentralDto Estado(string como, string? motivo = null, int pendientes = 0, bool enlazada = true) =>
            new(enlazada, "http://central:5080/", como, motivo, hora, hora, pendientes, true);
        Assert.StartsWith("Al día", CentralConfiguracion.Describir(Estado("AlDia"), hora));
        Assert.Contains("Faltan 1,234 por subir", CentralConfiguracion.Describir(Estado("Subiendo", pendientes: 1234), hora));
        Assert.Contains("Sin conexión con el central desde las 12:30", CentralConfiguracion.Describir(Estado("SinConexion"), hora));
        Assert.Equal("Detenida: El central rechazó el lote. Última subida: 12:30.",
            CentralConfiguracion.Describir(Estado("Detenida", "El central rechazó el lote."), hora));
        Assert.StartsWith("En pausa: Modo de prueba", CentralConfiguracion.Describir(Estado("EnPausa", "Modo de prueba."), hora));
        // Lo que hace ahora, sin «en pausa»; recién enlazada, antes de la primera vuelta, no dice «sin enlazar».
        Assert.Equal("Revisando…", CentralConfiguracion.Describir(Estado("EnPausa", "Revisando…"), hora));
        Assert.Equal("Revisando…", CentralConfiguracion.Describir(Estado("SinEnlace"), hora));
        Assert.Equal("Sin enlazar.", CentralConfiguracion.Describir(Estado("SinEnlace", enlazada: false), hora));
        // Otro día: con su fecha.
        var despues = hora.AddDays(2);
        Assert.Contains("Sin conexión con el central desde el 02/12 12:30", CentralConfiguracion.Describir(Estado("SinConexion"), despues));
        Assert.EndsWith("Última subida: 02/12 12:30.", CentralConfiguracion.Describir(Estado("AlDia"), despues));
    }

    [Fact]
    public void Cada_estado_del_cuadre_se_dice_en_palabras_en_la_tarjeta()
    {
        var hora = new DateTime(2026, 12, 2, 16, 42, 0, DateTimeKind.Utc); // 10:42 hora del centro de México
        EstadoDelCentralDto Cuadre(string? cuadreComo, DateTime? ultimoUtc = null, params string[] tablas) =>
            new(true, "http://central:5080/", "AlDia", null, hora, hora, 0, true, false, cuadreComo, ultimoUtc, tablas);

        Assert.Equal("Cuadre: todavía no hay.", CentralConfiguracion.DescribirCuadre(Cuadre(null), hora));
        Assert.Equal("Cuadre: todavía no hay.", CentralConfiguracion.DescribirCuadre(Cuadre("TodaviaNo"), hora));
        Assert.Equal("Cuadre: hoy 10:42. La copia del central es igual a la tienda.",
            CentralConfiguracion.DescribirCuadre(Cuadre("Coincide", hora), hora));
        Assert.Equal("Cuadre: hoy 10:42. Se están corrigiendo 2 tablas; se arregla solo.",
            CentralConfiguracion.DescribirCuadre(Cuadre("Corrigiendo", hora, "Ventas", "Cobros"), hora));
        Assert.Equal("Cuadre: hoy 10:42. Se está corrigiendo 1 tabla; se arregla solo.",
            CentralConfiguracion.DescribirCuadre(Cuadre("Corrigiendo", hora, "Ventas"), hora));
        Assert.Equal("Cuadre: hoy 10:42. No coincide y no se corrigió solo en: Ventas, Cobros. Avísale al dueño.",
            CentralConfiguracion.DescribirCuadre(Cuadre("Diferencia", hora, "Ventas", "Cobros"), hora));
        Assert.Equal("Cuadre: en espera. La tienda y el central tienen versiones distintas.",
            CentralConfiguracion.DescribirCuadre(Cuadre("VersionesDistintas", hora), hora));
        Assert.Equal("Cuadre: el central todavía no cuadra.",
            CentralConfiguracion.DescribirCuadre(Cuadre("CentralViejo", hora), hora));
        // Otro día: lleva su fecha.
        Assert.Equal("Cuadre: 02/12 10:42. La copia del central es igual a la tienda.",
            CentralConfiguracion.DescribirCuadre(Cuadre("Coincide", hora), hora.AddDays(2)));
    }

    [Fact]
    public async Task La_tarjeta_ensena_el_renglon_del_cuadre_sin_agregar_botones()
    {
        await using var tienda = await TiendaAsync();
        var http = tienda.Fabrica.CreateClient();
        var caja = (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single();
        var conexion = new ConexionCaja { Servicio = new Uri("http://localhost/"), CajaId = caja.Id, Llave = (await AltaAsync(tienda, caja.SucursalId, caja.Id)).Llave };
        await using var servicios = Servicios(tienda, conexion, new PaginaQueContesta());
        var dueno = await servicios.GetRequiredService<ClienteCaja>().EntrarAsync("dueno", "3333");
        await using var p = new PantallaSinNavegador(servicios);
        await p.AbrirAsync<CentralConfiguracion>(new() { [nameof(CentralConfiguracion.Caja)] = caja, [nameof(CentralConfiguracion.Sesion)] = dueno });

        await p.EsperarElementoAsync("central-direccion");
        var configuracion = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Datos:Carpeta"] = Path.Combine(_carpeta, "central") }).Build();
        var salida = new StringWriter();
        await CodigoDeEnlaceDelCentral.CorrerAsync(configuracion, [], salida, new StringWriter());
        await p.EscribirAsync("central-direccion", "http://100.64.0.10:5080");
        await p.EscribirAsync("central-codigo", System.Text.RegularExpressions.Regex.Match(salida.ToString(), "[A-Z2-9]{4}-[A-Z2-9]{4}-[A-Z2-9]{4}").Value);
        await p.EscribirAsync("central-pin", "3333");
        await p.TeclaAsync("central-pin", "Enter");

        await p.EsperarAsync(t => t.Contains("La copia del central es igual a la tienda."), "el cuadre en la tarjeta", TimeSpan.FromMinutes(2));
        var cuadre = await p.PorIdAsync("central-cuadre");
        Assert.Contains("Cuadre:", PantallaSinNavegador.Limpio(cuadre.Texto), StringComparison.Ordinal);
        // Ningún botón nuevo: solo «Desenlazar…».
        var botones = (await p.LeerAsync()).Elementos.Where(e => e.Etiqueta == "button").Select(e => e.Id).ToList();
        Assert.Equal(["central-desenlazar"], botones);
        Assert.Empty(p.Errores);
    }
}
