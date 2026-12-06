using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using PapeleriaPos.Datos;
using PapeleriaPos.Datos.Central;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Nucleo.Avisos;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Control;
using PapeleriaPos.Pruebas.Datos;
using PapeleriaPos.Servicio;
using PapeleriaPos.Servicio.Central;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// Enlazar la tienda con el central (docs/propuestas/central-subida-y-cuadre.md, «El enlace en la tienda», auditoría 2: AD-01 y AD-02): solo
/// con <c>Central:Activo</c> en esta PC (apagado de fábrica: sin él no hay rutas); solo desde la ventana de la caja principal, en la PC del
/// servicio; con el PIN de quien enlaza; solo a la IP de NetBird del central (o la misma máquina) con <c>http://</c>; y con un aviso en el
/// «!» de todas las cajas. Con un central de verdad en memoria.
/// </summary>
public sealed class EnlazarConElCentralTests : IAsyncLifetime
{
    /// <summary>Una dirección de NetBird de ejemplo: la del central de la prueba (el canal llega al de memoria con cualquier dirección).</summary>
    private const string Direccion = "http://100.64.0.10:5080";

    private readonly string _carpeta = Path.Combine(Path.GetTempPath(), $"pos-enlazar-{Guid.NewGuid():N}");
    private string CarpetaDelCentral => Path.Combine(_carpeta, "central");
    private string CarpetaDeLaTienda => Path.Combine(_carpeta, "tienda");
    private FabricaDePrueba _central = null!;
    private int _llamadasAlCentral;

    public Task InitializeAsync()
    {
        Directory.CreateDirectory(CarpetaDelCentral);
        _central = new FabricaDePrueba(b =>
        {
            b.UseSetting(ModoCentral.Clave, "Central");
            b.UseSetting("Datos:Carpeta", CarpetaDelCentral);
            b.ConfigureTestServices(s =>
            {
                s.RemoveAll<ReplicasDelCentral>();
                s.AddSingleton(new ReplicasDelCentral(CarpetaDelCentral, migrarNueva: CentralDePrueba.CopiarPlantillaAsync));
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

    /// <summary>El canal hacia el central en memoria, por cualquier dirección; cuenta cuántas veces se le habla.</summary>
    private sealed class CanalDePrueba(EnlazarConElCentralTests prueba) : CanalAlCentral
    {
        public override HttpClient Cliente(Uri direccion)
        {
            Interlocked.Increment(ref prueba._llamadasAlCentral);
            return new(prueba._central.Server.CreateHandler(), disposeHandler: true) { BaseAddress = direccion };
        }
    }

    /// <summary>
    /// Como Kestrel con otra PC de la red: si la petición trae <c>X-Ip-De-Prueba</c>, llega desde esa dirección. Sin ella, como las demás
    /// pruebas (sin dirección: la misma PC).
    /// </summary>
    private sealed class DesdeLaIp : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> siguiente) => app =>
        {
            app.Use((contexto, resto) =>
            {
                if (contexto.Request.Headers.TryGetValue("X-Ip-De-Prueba", out var ip))
                    contexto.Connection.RemoteIpAddress = IPAddress.Parse(ip.ToString());
                return resto(contexto);
            });
            siguiente(app);
        };
    }

    private Task<ServicioDePrueba> TiendaAsync(params (string Clave, string Valor)[] ajustes) =>
        ServicioDePrueba.CrearEnCarpetaAsync(CarpetaDeLaTienda, s =>
        {
            s.RemoveAll<CanalAlCentral>();
            s.AddSingleton<CanalAlCentral>(new CanalDePrueba(this));
            s.AddSingleton<IStartupFilter, DesdeLaIp>();
        }, ajustes);

    /// <summary>Con el central encendido en esta PC, como lo deja quien lo enciende.</summary>
    private Task<ServicioDePrueba> TiendaConCentralAsync(params (string Clave, string Valor)[] ajustes) =>
        TiendaAsync([(EnlaceConElCentral.ClaveActivo, "true"), .. ajustes]);

    private async Task<string> CodigoAsync()
    {
        var configuracion = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Datos:Carpeta"] = CarpetaDelCentral }).Build();
        var salida = new StringWriter();
        Assert.Equal(0, await CodigoDeEnlaceDelCentral.CorrerAsync(configuracion, [], salida, new StringWriter()));
        return System.Text.RegularExpressions.Regex.Match(salida.ToString(), "[A-Z2-9]{4}-[A-Z2-9]{4}-[A-Z2-9]{4}").Value;
    }

    /// <summary>Una caja con su llave, como la deja el alta (con el PIN del dueño); con <paramref name="cajaId"/>, esa (la principal).</summary>
    private static async Task<(HttpClient Http, CajaDto Caja)> ConLlaveAsync(ServicioDePrueba tienda, Guid? cajaId, string? nombre = null, string? serie = null)
    {
        var sinLlave = tienda.Fabrica.CreateClient();
        var sucursal = (await sinLlave.GetFromJsonAsync<List<CajaDto>>("api/cajas"))![0].SucursalId;
        var respuesta = await sinLlave.PostAsJsonAsync("api/alta?tipo=caja", new SolicitudAltaCaja("dueno", "3333", sucursal, cajaId, nombre, serie, "Equipo de prueba"));
        Assert.True(respuesta.IsSuccessStatusCode, await respuesta.Content.ReadAsStringAsync());
        var alta = (await respuesta.Content.ReadFromJsonAsync<AltaCajaDto>())!;
        var http = tienda.Fabrica.CreateClient();
        http.DefaultRequestHeaders.Add(ClienteCaja.EncabezadoLlave, alta.Llave);
        return (http, alta.Caja);
    }

    /// <summary>La ventana de la caja principal, en la PC del servicio, con la sesión del dueño y la del cajero.</summary>
    private static async Task<(HttpClient Http, CajaDto Caja, SesionDto Dueno, SesionDto Cajero)> PrincipalAsync(ServicioDePrueba tienda)
    {
        var principal = (await tienda.Fabrica.CreateClient().GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single();
        var (http, caja) = await ConLlaveAsync(tienda, principal.Id);
        return (http, caja, await EntrarAsync(http, "dueno", "3333"), await EntrarAsync(http, "cajero", "1111"));
    }

    private static async Task<SesionDto> EntrarAsync(HttpClient http, string usuario, string pin) =>
        (await (await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada(usuario, pin))).Content.ReadFromJsonAsync<SesionDto>())!;

    private static Task<HttpResponseMessage> EnlazarAsync(HttpClient http, CajaDto caja, SesionDto quien, string codigo, string pin,
        string direccion = Direccion, string? desdeLaIp = null)
    {
        var pedido = new HttpRequestMessage(HttpMethod.Post, $"api/cajas/{caja.Id}/central/enlace")
        {
            Content = JsonContent.Create(new SolicitudEnlaceDelCentral(quien.UsuarioId, direccion, codigo, pin)),
        };
        if (desdeLaIp is not null)
            pedido.Headers.Add("X-Ip-De-Prueba", desdeLaIp);
        return http.SendAsync(pedido);
    }

    private static async Task<ErrorDto> RechazoAsync(HttpResponseMessage respuesta, HttpStatusCode estado)
    {
        Assert.Equal(estado, respuesta.StatusCode);
        return (await respuesta.Content.ReadFromJsonAsync<ErrorDto>())!;
    }

    private bool HayEnlace => File.Exists(Path.Combine(CarpetaDeLaTienda, EnlaceConElCentral.NombreDelArchivo));

    [Fact]
    public async Task Sin_el_central_encendido_en_la_PC_no_existen_sus_rutas()
    {
        // De fábrica: una sucursal sin central. Ni ver cómo va, ni enlazar (con todo en regla), ni desenlazar, ni reintentar.
        await using var tienda = await TiendaAsync();
        var (http, caja, dueno, _) = await PrincipalAsync(tienda);
        var url = $"api/cajas/{caja.Id}/central";

        // Sin la ruta, un GET contesta 404; un POST, 405 (la única ruta que se le parece es la de los archivos de la página, que solo es GET).
        HttpStatusCode[] sinRuta = [HttpStatusCode.NotFound, HttpStatusCode.MethodNotAllowed];
        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync($"{url}?usuarioId={dueno.UsuarioId}")).StatusCode);
        Assert.Contains((await EnlazarAsync(http, caja, dueno, await CodigoAsync(), "3333")).StatusCode, sinRuta);
        Assert.Contains((await http.PostAsJsonAsync($"{url}/desenlazar", new SolicitudDelCentral(dueno.UsuarioId))).StatusCode, sinRuta);
        Assert.Contains((await http.PostAsJsonAsync($"{url}/reintentar", new SolicitudDelCentral(dueno.UsuarioId))).StatusCode, sinRuta);
        Assert.False(HayEnlace);
        Assert.Equal(0, _llamadasAlCentral);
        await using var db = tienda.Base();
        Assert.Empty(await BandejaDelCentral.EnLaBaseAsync(db));
    }

    [Fact]
    public async Task Enlazar_pide_el_PIN_de_quien_enlaza()
    {
        await using var tienda = await TiendaConCentralAsync();
        var (http, caja, dueno, cajero) = await PrincipalAsync(tienda);
        var codigo = await CodigoAsync();

        // Sin PIN, o con uno que no es el suyo (el del cajero): no se enlaza, no se le habla al central (el código sigue sirviendo) y el
        // intento queda en la bitácora como negado.
        Assert.Equal("Ese no es tu PIN.", (await RechazoAsync(await EnlazarAsync(http, caja, dueno, codigo, ""), HttpStatusCode.BadRequest)).Mensaje);
        Assert.Equal("Ese no es tu PIN.", (await RechazoAsync(await EnlazarAsync(http, caja, dueno, codigo, "1111"), HttpStatusCode.BadRequest)).Mensaje);
        Assert.False(HayEnlace);
        Assert.Equal(0, _llamadasAlCentral);
        await using (var db = tienda.Base())
        {
            var negados = await db.Bitacora.Where(b => b.Accion == AccionControlada.ConfigurarTienda && b.Resultado == ResultadoBitacora.Negado)
                .Select(b => new { b.Detalle, b.UsuarioId, b.CajaId }).ToListAsync();
            Assert.Equal(2, negados.Count(n => n.Detalle == $"PIN incorrecto al enlazar con el central en {Direccion}/"
                && n.UsuarioId == dueno.UsuarioId && n.CajaId == caja.Id));
        }

        // Un cajero no llega ni a eso, aunque escriba su PIN bien.
        Assert.Equal(HttpStatusCode.Forbidden, (await EnlazarAsync(http, caja, cajero, codigo, "1111")).StatusCode);

        // Con su PIN, el mismo código enlaza.
        var enlazada = await (await EnlazarAsync(http, caja, dueno, codigo, "3333")).Content.ReadFromJsonAsync<EstadoDelCentralDto>();
        Assert.Equal((true, $"{Direccion}/"), (enlazada!.Enlazada, enlazada.Direccion));
        Assert.True(HayEnlace);
    }

    [Fact]
    public async Task Solo_se_enlaza_desde_la_ventana_de_la_caja_principal_en_la_PC_del_servicio()
    {
        await using var tienda = await TiendaConCentralAsync();
        var (principal, caja, dueno, _) = await PrincipalAsync(tienda);

        // Con la llave del celular, la de otra caja, la de la principal desde otra PC, la de la página del servicio (que se abre desde
        // cualquier PC de la red) o sin llave: no, aunque traiga el PIN y el código buenos. Cada intento queda en la bitácora, con la caja
        // de la llave.
        var (celular, delCelular) = await ConLlaveAsync(tienda, null, "Celular de prueba", "CEL");
        var (otra, deOtra) = await ConLlaveAsync(tienda, null, "Caja de prueba", "B");
        var deLaPagina = tienda.Fabrica.CreateClient();
        deLaPagina.DefaultRequestHeaders.Add(ClienteCaja.EncabezadoLlave, tienda.Fabrica.Services.GetRequiredService<ConexionCaja>().LlaveDeLaPagina!);
        var codigo = await CodigoAsync();
        foreach (var (http, deLaCaja, ip) in new (HttpClient, CajaDto, string?)[]
                 {
                     (celular, delCelular, null), (celular, delCelular, "192.168.1.60"), (otra, deOtra, null), (principal, caja, "192.168.1.50"),
                     (principal, caja, "100.64.0.20"), (deLaPagina, caja, null), (tienda.Fabrica.CreateClient(), caja, null),
                 })
        {
            var sesion = await EntrarAsync(http, "dueno", "3333");
            var respuesta = await EnlazarAsync(http, deLaCaja, sesion, codigo, "3333", desdeLaIp: ip);
            // Una llave de la forma nueva por el HTTP de la red ni llega a la ruta (auditoría 2, 2G): ese equipo ya habla cifrado.
            if (ip is not null)
            {
                Assert.Equal(ApiLlavesDeLosEquipos.SoloCifrado, (await RechazoAsync(respuesta, HttpStatusCode.Unauthorized)).Codigo);
                continue;
            }
            var rechazo = await RechazoAsync(respuesta, HttpStatusCode.Forbidden);
            Assert.Equal((ApiCentralDeLaTienda.CodigoSoloLaPrincipal, ApiCentralDeLaTienda.SoloLaPrincipal), (rechazo.Codigo, rechazo.Mensaje));
        }
        Assert.False(HayEnlace);
        Assert.Equal(0, _llamadasAlCentral);
        await using (var db = tienda.Base())
        {
            var negados = await db.Bitacora.Where(b => b.Accion == AccionControlada.ConfigurarTienda && b.Resultado == ResultadoBitacora.Negado
                && b.Detalle.StartsWith("Intentó enlazar con el central desde ")).Select(b => b.CajaId).ToListAsync();
            Assert.Equal(4, negados.Count);
            Assert.Contains(delCelular.Id, negados);
            Assert.Contains(deOtra.Id, negados);
        }

        // La tarjeta lo sabe: desde otra caja o desde otra PC dice que no se enlaza ahí; desde la ventana de la principal, sí.
        async Task<bool> SeEnlazaAquiAsync(HttpClient http, CajaDto deLaCaja, string? ip = null)
        {
            var pedido = new HttpRequestMessage(HttpMethod.Get, $"api/cajas/{deLaCaja.Id}/central?usuarioId={dueno.UsuarioId}");
            if (ip is not null)
                pedido.Headers.Add("X-Ip-De-Prueba", ip);
            var respuesta = await http.SendAsync(pedido);
            Assert.True(respuesta.IsSuccessStatusCode, await respuesta.Content.ReadAsStringAsync());
            return (await respuesta.Content.ReadFromJsonAsync<EstadoDelCentralDto>())!.SeEnlazaAqui;
        }
        Assert.False(await SeEnlazaAquiAsync(otra, deOtra));
        Assert.Equal(HttpStatusCode.Unauthorized, (await principal.SendAsync(new HttpRequestMessage(HttpMethod.Get,
            $"api/cajas/{caja.Id}/central?usuarioId={dueno.UsuarioId}") { Headers = { { "X-Ip-De-Prueba", "192.168.1.50" } } })).StatusCode);
        Assert.True(await SeEnlazaAquiAsync(principal, caja));

        // Desde la ventana de la principal, con el PIN, sí.
        Assert.True((await EnlazarAsync(principal, caja, dueno, codigo, "3333")).IsSuccessStatusCode);
        Assert.True(HayEnlace);
    }

    /// <summary>
    /// Desenlazar y reintentar, como enlazar, solo desde la ventana de la caja principal en la PC del servicio (auditoría 2, la llave del
    /// celular sin administración): desde otro lado, no, aunque traiga el PIN, y el intento queda en la bitácora. Desenlazar pide el PIN de
    /// quien desenlaza: sin él no cuenta como intento; con uno que no es, sí.
    /// </summary>
    [Fact]
    public async Task Desenlazar_y_reintentar_solo_desde_la_principal_y_desenlazar_con_el_PIN()
    {
        await using var tienda = await TiendaConCentralAsync();
        var (principal, caja, dueno, _) = await PrincipalAsync(tienda);
        Assert.True((await EnlazarAsync(principal, caja, dueno, await CodigoAsync(), "3333")).IsSuccessStatusCode);
        var (celular, delCelular) = await ConLlaveAsync(tienda, null, "Celular de prueba", "CEL");
        var (otra, deOtra) = await ConLlaveAsync(tienda, null, "Caja de prueba", "B");
        var deLaPagina = tienda.Fabrica.CreateClient();
        deLaPagina.DefaultRequestHeaders.Add(ClienteCaja.EncabezadoLlave, tienda.Fabrica.Services.GetRequiredService<ConexionCaja>().LlaveDeLaPagina!);
        async Task<int> IntentosAsync()
        {
            await using var db = tienda.Base();
            return (await db.Usuarios.AsNoTracking().SingleAsync(u => u.Id == dueno.UsuarioId)).IntentosFallidos;
        }
        Task<HttpResponseMessage> PedirAsync(HttpClient http, CajaDto deLaCaja, string que, string? pin, string? ip = null)
        {
            var pedido = new HttpRequestMessage(HttpMethod.Post, $"api/cajas/{deLaCaja.Id}/central/{que}")
            {
                Content = JsonContent.Create(new SolicitudDelCentral(dueno.UsuarioId, pin ?? "")),
            };
            if (ip is not null)
                pedido.Headers.Add("X-Ip-De-Prueba", ip);
            return http.SendAsync(pedido);
        }

        foreach (var que in new[] { "desenlazar", "reintentar" })
            foreach (var (http, deLaCaja, ip) in new (HttpClient, CajaDto, string?)[]
                     {
                         (celular, delCelular, null), (otra, deOtra, null), (principal, caja, "192.168.1.50"), (deLaPagina, caja, null),
                         (tienda.Fabrica.CreateClient(), caja, null),
                     })
            {
                var respuesta = await PedirAsync(http, deLaCaja, que, "3333", ip);
                // Por el HTTP de la red, una llave nueva ni llega a la ruta (auditoría 2, 2G).
                if (ip is not null)
                {
                    Assert.Equal(ApiLlavesDeLosEquipos.SoloCifrado, (await RechazoAsync(respuesta, HttpStatusCode.Unauthorized)).Codigo);
                    continue;
                }
                var rechazo = await RechazoAsync(respuesta, HttpStatusCode.Forbidden);
                Assert.Equal((ApiCentralDeLaTienda.CodigoSoloLaPrincipal, ApiCentralDeLaTienda.SoloLaPrincipalLoDemas), (rechazo.Codigo, rechazo.Mensaje));
            }
        Assert.True(HayEnlace);
        Assert.Equal(0, await IntentosAsync());
        await using (var db = tienda.Base())
        {
            var negados = await db.Bitacora.Where(b => b.Accion == AccionControlada.ConfigurarTienda && b.Resultado == ResultadoBitacora.Negado)
                .Select(b => new { b.Detalle, b.CajaId }).ToListAsync();
            Assert.Equal(4, negados.Count(n => n.Detalle.StartsWith("Intentó desenlazar la sucursal del central desde ", StringComparison.Ordinal)));
            Assert.Equal(4, negados.Count(n => n.Detalle.StartsWith("Intentó reintentar la subida al central desde ", StringComparison.Ordinal)));
            Assert.Contains(negados, n => n.CajaId == delCelular.Id);
        }

        // Desde la ventana de la principal: reintentar, sí; desenlazar sin el PIN, no (y no cuenta); con uno que no es, no (y cuenta).
        Assert.True((await PedirAsync(principal, caja, "reintentar", null)).IsSuccessStatusCode);
        var sinPin = await RechazoAsync(await PedirAsync(principal, caja, "desenlazar", null), HttpStatusCode.BadRequest);
        Assert.Equal((RechazosDelEnlace.Pin, ApiCentralDeLaTienda.EscribeTuPinParaDesenlazar), (sinPin.Codigo, sinPin.Mensaje));
        Assert.Equal(0, await IntentosAsync());
        var malo = await RechazoAsync(await PedirAsync(principal, caja, "desenlazar", "1111"), HttpStatusCode.BadRequest);
        Assert.Equal((RechazosDelEnlace.Pin, "Ese no es tu PIN."), (malo.Codigo, malo.Mensaje));
        Assert.Equal(1, await IntentosAsync());
        Assert.True(HayEnlace);

        // Con el suyo, se desenlaza.
        var desenlazada = await (await PedirAsync(principal, caja, "desenlazar", "3333")).Content.ReadFromJsonAsync<EstadoDelCentralDto>();
        Assert.False(desenlazada!.Enlazada);
        Assert.False(HayEnlace);
        Assert.Equal(0, await IntentosAsync());
    }

    [Fact]
    public async Task Enlazar_cambiar_de_central_y_desenlazar_avisan_en_todas_las_cajas_y_el_aviso_se_va_solo_a_los_tres_dias()
    {
        await using var tienda = await TiendaConCentralAsync();
        var (http, caja, dueno, _) = await PrincipalAsync(tienda);
        var (otra, deOtra) = await ConLlaveAsync(tienda, null, "Caja de prueba", "B");
        async Task<List<AvisoDto>> DelEnlaceAsync() =>
            (await otra.GetFromJsonAsync<List<AvisoDto>>($"api/sucursales/{caja.SucursalId}/avisos?cajaId={deOtra.Id}"))!
                .Where(a => a.Modulo == ModulosDeAvisos.Central.Clave && a.Clave.StartsWith(ApiCentralDeLaTienda.AvisosDelEnlace, StringComparison.Ordinal))
                .ToList();
        Assert.Empty(await DelEnlaceAsync());

        var codigo = await CodigoAsync();
        Assert.True((await EnlazarAsync(http, caja, dueno, codigo, "3333")).IsSuccessStatusCode);
        var alEnlazar = Assert.Single(await DelEnlaceAsync());
        Assert.Equal(NivelAviso.Atencion, alEnlazar.Nivel);
        Assert.Contains($"{Direccion}/", alEnlazar.Titulo, StringComparison.Ordinal);
        Assert.Contains(dueno.Nombre, alEnlazar.Texto, StringComparison.Ordinal);
        Assert.Contains(caja.Nombre, alEnlazar.Texto, StringComparison.Ordinal);
        var llave = tienda.Fabrica.Services.GetRequiredService<EnlaceConElCentral>().Leer()!.Llave;
        Assert.DoesNotContain(codigo, alEnlazar.Titulo + alEnlazar.Texto, StringComparison.Ordinal);
        Assert.DoesNotContain(llave, alEnlazar.Titulo + alEnlazar.Texto, StringComparison.Ordinal);

        // Enlazar encima, con otra dirección (con un código de --reenlazar): el aviso dice que cambió de central y a dónde subía antes.
        const string Otra = "http://100.64.0.11:5080";
        var configuracion = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Datos:Carpeta"] = CarpetaDelCentral }).Build();
        var reenlazar = new StringWriter();
        Assert.Equal(0, await CodigoDeEnlaceDelCentral.CorrerAsync(configuracion, [EnlaceDeSucursales.OpcionReenlazar, caja.SucursalId.ToString()], reenlazar,
            new StringWriter()));
        var otroCodigo = System.Text.RegularExpressions.Regex.Match(reenlazar.ToString(), "[A-Z2-9]{4}-[A-Z2-9]{4}-[A-Z2-9]{4}").Value;
        var respuesta = await EnlazarAsync(http, caja, dueno, otroCodigo, "3333", Otra);
        Assert.True(respuesta.IsSuccessStatusCode, await respuesta.Content.ReadAsStringAsync());
        var alCambiar = Assert.Single((await DelEnlaceAsync()).Where(a => a.Titulo.Contains("cambió de central", StringComparison.Ordinal)));
        Assert.Contains($"{Otra}/", alCambiar.Titulo, StringComparison.Ordinal);
        Assert.Contains($"Antes subía a {Direccion}/", alCambiar.Texto, StringComparison.Ordinal);

        // Desenlazar también avisa: los tres se quedan a la vista.
        Assert.True((await http.PostAsJsonAsync($"api/cajas/{caja.Id}/central/desenlazar", new SolicitudDelCentral(dueno.UsuarioId, "3333"))).IsSuccessStatusCode);
        var avisos = await DelEnlaceAsync();
        Assert.Equal(3, avisos.Count);
        Assert.Contains(avisos, a => a.Titulo.Contains("desenlazó", StringComparison.Ordinal) && a.Titulo.Contains($"{Otra}/", StringComparison.Ordinal));

        // Nadie los quita a mano: el trabajo de la subida los retira a los tres días, haya o no enlace.
        await using (var db = tienda.Base())
        {
            Assert.Equal(0, await ApiCentralDeLaTienda.QuitarAvisosViejosDelEnlaceAsync(db, DateTime.UtcNow.AddDays(3).AddMinutes(-5)));
            await db.SaveChangesAsync();
        }
        Assert.Equal(3, (await DelEnlaceAsync()).Count);
        await using (var db = tienda.Base())
        {
            Assert.Equal(3, await ApiCentralDeLaTienda.QuitarAvisosViejosDelEnlaceAsync(db, DateTime.UtcNow.AddDays(3).AddMinutes(5)));
            await db.SaveChangesAsync();
        }
        Assert.Empty(await DelEnlaceAsync());
    }

    [Fact]
    public async Task Con_el_central_apagado_un_enlace_que_quedo_no_sube_nada()
    {
        // La bandeja encendida (Central:Bandeja, para que haya qué mandar) y un enlace guardado, pero el central apagado en esta PC (alguien
        // lo apagó después de enlazar): no se le habla al central y la tarjeta (si se encendiera) diría «sin enlace».
        await using var tienda = await TiendaAsync(("Central:Bandeja", "true"));
        _ = tienda.Fabrica.Server;
        Guid sucursal;
        await using (var db = tienda.Base())
            sucursal = await IdentidadDeLaInstalacion.SucursalRequeridaAsync(db);
        var enlace = new EnlaceConElCentral(Path.Combine(_carpeta, "apagado.enlace"), NullLogger<EnlaceConElCentral>.Instance);
        enlace.Guardar(new EnlaceGuardado(new Uri($"{Direccion}/"), "llave-de-prueba", sucursal, DateTime.UtcNow));
        var subida = new SubidaAlCentral(tienda.Fabrica.Services.GetRequiredService<IServiceScopeFactory>(), enlace,
            new ConfirmadoFueraDeLaBase(Path.Combine(_carpeta, "apagado.confirmado"), NullLogger<ConfirmadoFueraDeLaBase>.Instance),
            new CanalDePrueba(this), tienda.Fabrica.Services.GetRequiredService<ModoPrueba>(),
            tienda.Fabrica.Services.GetRequiredService<RestauracionDeRespaldos>(), TimeProvider.System, NullLogger<SubidaAlCentral>.Instance);

        Assert.Equal(SubidaAlCentral.SinNadaQueHacer, await subida.VueltaAsync(CancellationToken.None));
        Assert.Equal(ComoVaLaSubida.SinEnlace, subida.Estado.Como);
        Assert.Equal(0, _llamadasAlCentral);
    }

    [Theory]
    [InlineData(null, null, true, false)]
    [InlineData(null, null, false, false)]
    [InlineData("true", null, true, true)]
    [InlineData("true", null, false, false)]
    [InlineData("false", null, true, false)]
    [InlineData("true", "false", true, false)]
    // El simulador y las pruebas: encendida sin enlace, aunque el central no esté encendido en la PC.
    [InlineData(null, "true", false, true)]
    public void La_bandeja_sigue_al_enlace_solo_con_el_central_encendido(string? activo, string? bandeja, bool enlazada, bool encendida)
    {
        var configuracion = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            [EnlaceConElCentral.ClaveActivo] = activo,
            ["Central:Bandeja"] = bandeja,
        }).Build();
        Assert.Equal(encendida, EnlaceConElCentral.BandejaEncendida(configuracion, enlazada, modoPrueba: false));
        Assert.False(EnlaceConElCentral.BandejaEncendida(configuracion, enlazada, modoPrueba: true));
    }

    [Theory]
    [InlineData("http://100.64.0.10:5080", "http://100.64.0.10:5080/")]
    [InlineData(" http://100.64.0.10:5080/ ", "http://100.64.0.10:5080/")]
    [InlineData("http://100.127.255.254:5080/", "http://100.127.255.254:5080/")]
    [InlineData("http://127.0.0.1:5080", "http://127.0.0.1:5080/")]
    [InlineData("http://[::1]:5080", "http://[::1]:5080/")]
    // Formas raras de la misma IP: se guarda (y se conecta) a la que entiende Uri, que es la que se revisó.
    [InlineData("http://0x64.0x40.0.1:5080", "http://100.64.0.1:5080/")]
    [InlineData("http://1681915905:5080", "http://100.64.0.1:5080/")]
    [InlineData("http://[::ffff:100.64.0.10]:5080", "http://[::ffff:100.64.0.10]:5080/")]
    // Con https://, cualquier nombre o IP: el certificado se valida al conectar.
    [InlineData("https://central.ejemplo.mx", "https://central.ejemplo.mx/")]
    [InlineData("https://central.ejemplo.mx:8443/", "https://central.ejemplo.mx:8443/")]
    [InlineData("https://100.64.0.10:5080", "https://100.64.0.10:5080/")]
    public void La_direccion_del_central_es_su_IP_de_NetBird_la_misma_maquina_o_https(string escrita, string guardada) =>
        Assert.Equal(guardada, ApiCentralDeLaTienda.Direccion(escrita).ToString());

    [Theory]
    // Las demás redes privadas: la del Wi-Fi de la tienda no es NetBird.
    [InlineData("http://10.0.0.5:5080")]
    [InlineData("http://172.20.1.1:5080")]
    [InlineData("http://192.168.1.10:5080")]
    [InlineData("http://[fd7a:115c:a1e0::1]:5080")]
    [InlineData("http://[::ffff:192.168.1.10]:5080")]
    [InlineData("http://100.63.255.255:5080")]
    [InlineData("http://100.128.0.1:5080")]
    // Públicas, nombres y disfrazadas.
    [InlineData("http://0x08080808:5080")]
    [InlineData("http://134744072:5080")]
    [InlineData("http://[::ffff:8.8.8.8]:5080")]
    [InlineData("http://[fe80::1]:5080")]
    [InlineData("http://[2001:db8::1]:5080")]
    [InlineData("http://100.64.0.10.nip.io:5080")]
    [InlineData("http://central.local:5080")]
    // Lo que no es una dirección sola, también con https://.
    [InlineData("central")]
    [InlineData("ftp://100.64.0.10")]
    [InlineData("http://100.64.0.10:5080/api")]
    [InlineData("http://usuario:clave@100.64.0.10:5080")]
    [InlineData("http://100.64.0.10:5080/?a=1")]
    [InlineData("https://central.ejemplo.mx/api")]
    [InlineData("https://usuario:clave@central.ejemplo.mx")]
    public void Con_http_otra_red_o_lo_que_no_es_una_direccion_no_se_acepta(string escrita)
    {
        var rechazo = Assert.Throws<ArgumentException>(() => ApiCentralDeLaTienda.Direccion(escrita));
        Assert.Contains("NetBird", rechazo.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Una_direccion_que_no_es_de_NetBird_se_dice_sin_pedir_el_PIN_ni_hablarle_a_nadie()
    {
        await using var tienda = await TiendaConCentralAsync();
        var (http, caja, dueno, _) = await PrincipalAsync(tienda);
        foreach (var direccion in new[] { "http://192.168.1.10:5080", "http://10.0.0.5:5080" })
        {
            var rechazo = await RechazoAsync(await EnlazarAsync(http, caja, dueno, await CodigoAsync(), "0000", direccion), HttpStatusCode.BadRequest);
            Assert.Contains("NetBird", rechazo.Mensaje, StringComparison.Ordinal);
        }
        Assert.False(HayEnlace);
        Assert.Equal(0, _llamadasAlCentral);
        await using var db = tienda.Base();
        Assert.False(await db.Bitacora.AnyAsync(b => b.Detalle.StartsWith("PIN incorrecto")));
    }
    /// <summary>
    /// Un «central» con https:// cuyo certificado no es válido (hecho aquí y firmado por él mismo), que si se le hablara contestaría como
    /// un central de verdad: no se enlaza, no se le manda nada (tampoco el código) y se dice por qué. El canal hacia el central no lleva
    /// nada que se salte la validación.
    /// </summary>
    [Fact]
    public async Task Con_https_un_certificado_que_no_es_valido_no_enlaza_ni_le_manda_el_codigo()
    {
        Assert.Null(CanalAlCentral.Compartido.SslOptions.RemoteCertificateValidationCallback);

        using var rsa = System.Security.Cryptography.RSA.Create(2048);
        var pedido = new System.Security.Cryptography.X509Certificates.CertificateRequest("CN=localhost", rsa,
            System.Security.Cryptography.HashAlgorithmName.SHA256, System.Security.Cryptography.RSASignaturePadding.Pkcs1);
        var nombres = new System.Security.Cryptography.X509Certificates.SubjectAlternativeNameBuilder();
        nombres.AddIpAddress(IPAddress.Loopback);
        nombres.AddDnsName("localhost");
        pedido.CertificateExtensions.Add(nombres.Build());
        using var efimero = pedido.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        // En Windows, Kestrel necesita la llave en un almacén: se carga otra vez desde un PFX.
        using var certificado = System.Security.Cryptography.X509Certificates.X509CertificateLoader.LoadPkcs12(
            efimero.Export(System.Security.Cryptography.X509Certificates.X509ContentType.Pfx), null);

        var llegaron = 0;
        var constructor = WebApplication.CreateSlimBuilder();
        constructor.WebHost.ConfigureKestrel(k => k.Listen(IPAddress.Loopback, 0, o => o.UseHttps(certificado)));
        await using var falso = constructor.Build();
        falso.MapPost(PapeleriaPos.Nucleo.Central.ContratoDeSubida.RutaDelEnlace, async (HttpRequest peticion) =>
        {
            Interlocked.Increment(ref llegaron);
            var enlace = await peticion.ReadFromJsonAsync<PapeleriaPos.Nucleo.Central.PedidoDeEnlace>(PapeleriaPos.Nucleo.Central.ContratoDeSubida.Json);
            return Results.Json(new PapeleriaPos.Nucleo.Central.RespuestaDeEnlace(enlace!.Sucursal, "llave-del-falso-de-32-caracteres-o-mas"),
                PapeleriaPos.Nucleo.Central.ContratoDeSubida.Json);
        });
        await falso.StartAsync();
        var direccion = falso.Services.GetRequiredService<Microsoft.AspNetCore.Hosting.Server.IServer>().Features
            .Get<Microsoft.AspNetCore.Hosting.Server.Features.IServerAddressesFeature>()!.Addresses.Single();
        var puerto = new Uri(direccion).Port;

        // Quien confía en ese certificado sí llega: el falso contesta como un central (así, lo de abajo es solo por el certificado).
        using (var confiado = new HttpClient(new SocketsHttpHandler
               {
                   SslOptions = { RemoteCertificateValidationCallback = (_, recibido, _, _) => recibido?.GetCertHashString() == certificado.GetCertHashString() },
               }))
        {
            var prueba = await confiado.PostAsJsonAsync($"https://127.0.0.1:{puerto}{PapeleriaPos.Nucleo.Central.ContratoDeSubida.RutaDelEnlace}",
                new PapeleriaPos.Nucleo.Central.PedidoDeEnlace(1, "AAAA-AAAA-AAAA", Guid.NewGuid(), "Prueba"), PapeleriaPos.Nucleo.Central.ContratoDeSubida.Json);
            Assert.True(prueba.IsSuccessStatusCode);
        }
        Assert.Equal(1, llegaron);

        // La tienda, con el canal de verdad (sin el de la prueba): no enlaza.
        await using var tienda = await ServicioDePrueba.CrearEnCarpetaAsync(CarpetaDeLaTienda, null, (EnlaceConElCentral.ClaveActivo, "true"));
        var (http, caja, dueno, _) = await PrincipalAsync(tienda);
        var rechazo = await RechazoAsync(await EnlazarAsync(http, caja, dueno, "AAAA-AAAA-AAAA", "3333", $"https://127.0.0.1:{puerto}"),
            HttpStatusCode.BadRequest);
        Assert.Contains("no tiene un certificado válido", rechazo.Mensaje, StringComparison.Ordinal);
        Assert.DoesNotContain("AAAA-AAAA-AAAA", rechazo.Mensaje, StringComparison.Ordinal);
        Assert.Equal(1, llegaron);
        Assert.False(HayEnlace);
        await using var db = tienda.Base();
        Assert.Empty(await BandejaDelCentral.EnLaBaseAsync(db));
        Assert.DoesNotContain(await db.Bitacora.Select(b => b.Detalle).ToListAsync(), d => d.StartsWith("Enlazó", StringComparison.Ordinal));
    }
}
