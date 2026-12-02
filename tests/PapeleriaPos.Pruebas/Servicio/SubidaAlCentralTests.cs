using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PapeleriaPos.Datos;
using PapeleriaPos.Datos.Central;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Pruebas.Datos;
using PapeleriaPos.Servicio;
using PapeleriaPos.Servicio.Central;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// La tienda manda (docs/propuestas/central-subida-y-cuadre.md, «La tienda manda»), de punta a punta: un central de verdad (en memoria) y
/// una tienda de verdad con la base de 30 días de datos ficticios. El dueño enlaza desde Configuración con la dirección y el código; la
/// bandeja se enciende, la subida completa sube todo y la réplica queda igual que la tienda; lo que cambia después sube solo.
/// </summary>
public sealed class SubidaAlCentralTests : IAsyncLifetime
{
    private readonly string _carpeta = Path.Combine(Path.GetTempPath(), $"pos-subida-{Guid.NewGuid():N}");
    private string CarpetaDelCentral => Path.Combine(_carpeta, "central");
    private string CarpetaDeLaTienda => Path.Combine(_carpeta, "tienda");
    private FabricaDePrueba _central = null!;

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

    /// <summary>El canal hacia el central en memoria, por cualquier dirección.</summary>
    private sealed class CanalDePrueba(Func<HttpMessageHandler> manejador) : CanalAlCentral
    {
        public override HttpClient Cliente(Uri direccion) => new(manejador(), disposeHandler: true) { BaseAddress = direccion };
    }

    private Task<ServicioDePrueba> TiendaAsync(params (string Clave, string Valor)[] ajustes) =>
        ServicioDePrueba.CrearEnCarpetaAsync(CarpetaDeLaTienda, s =>
        {
            s.RemoveAll<CanalAlCentral>();
            s.AddSingleton<CanalAlCentral>(new CanalDePrueba(() => _central.Server.CreateHandler()));
        }, ajustes);

    private async Task<string> CodigoAsync()
    {
        var configuracion = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Datos:Carpeta"] = CarpetaDelCentral }).Build();
        var salida = new StringWriter();
        Assert.Equal(0, await CodigoDeEnlaceDelCentral.CorrerAsync(configuracion, [], salida, new StringWriter()));
        return System.Text.RegularExpressions.Regex.Match(salida.ToString(), "[A-Z2-9]{4}-[A-Z2-9]{4}-[A-Z2-9]{4}").Value;
    }

    private static async Task<(HttpClient Http, CajaDto Caja, SesionDto Cajero, SesionDto Dueno)> EntrarAsync(ServicioDePrueba tienda)
    {
        var http = tienda.Fabrica.CreateClient();
        var caja = (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single();
        var cajero = (await (await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("cajero", "1111"))).Content.ReadFromJsonAsync<SesionDto>())!;
        var dueno = (await (await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("dueno", "3333"))).Content.ReadFromJsonAsync<SesionDto>())!;
        return (http, caja, cajero, dueno);
    }

    private static async Task<EstadoDelCentralDto> EstadoAsync(HttpClient http, CajaDto caja, SesionDto quien) =>
        (await http.GetFromJsonAsync<EstadoDelCentralDto>($"api/cajas/{caja.Id}/central?usuarioId={quien.UsuarioId}"))!;

    /// <summary>Espera a que la subida quede al día (el trabajo de fondo manda cada 2 s), con plazo amplio: la suite va cargada.</summary>
    private static async Task<EstadoDelCentralDto> AlDiaAsync(HttpClient http, CajaDto caja, SesionDto quien)
    {
        var limite = DateTime.UtcNow.AddMinutes(3);
        while (true)
        {
            var estado = await EstadoAsync(http, caja, quien);
            if (estado is { Como: "AlDia", Pendientes: 0 })
                return estado;
            if (estado.Como == "Detenida" || DateTime.UtcNow > limite)
                Assert.Fail($"La subida no quedó al día: {estado}");
            await Task.Delay(200);
        }
    }

    /// <summary>Cuántas filas tiene cada tabla que viaja, en una base.</summary>
    private static async Task<SortedDictionary<string, long>> ConteosAsync(string ruta)
    {
        var conteos = new SortedDictionary<string, long>(StringComparer.Ordinal);
        using var modelo = new PosDbContext(BaseDeDatos.Opciones("Data Source=:memory:"));
        await using var conexion = new SqliteConnection($"Data Source={ruta};Mode=ReadOnly;Pooling=False");
        await conexion.OpenAsync();
        foreach (var tabla in modelo.Model.GetEntityTypes().Where(e => LoQueSubeAlCentral.Viaja(e.ClrType)).Select(e => e.GetTableName()!).Distinct())
        {
            await using var contar = conexion.CreateCommand();
            contar.CommandText = $"SELECT count(*) FROM \"{tabla}\"";
            conteos[tabla] = (long)(await contar.ExecuteScalarAsync())!;
        }
        return conteos;
    }

    [Fact]
    public async Task El_dueno_enlaza_desde_Configuracion_y_la_tienda_sube_todo_y_lo_que_cambia_despues()
    {
        await using var tienda = await TiendaAsync();
        var (http, caja, cajero, dueno) = await EntrarAsync(tienda);
        var url = $"api/cajas/{caja.Id}/central";
        var antes = await EstadoAsync(http, caja, dueno);
        Assert.Equal((false, "SinEnlace", false), (antes.Enlazada, antes.Como, antes.BandejaEncendida));

        // Un cajero no enlaza ni ve cómo va.
        Assert.Equal(HttpStatusCode.Forbidden, (await http.PostAsJsonAsync($"{url}/enlace",
            new SolicitudEnlaceDelCentral(cajero.UsuarioId, "http://100.64.0.10:5080", await CodigoAsync()))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await http.GetAsync($"{url}?usuarioId={cajero.UsuarioId}")).StatusCode);

        var codigo = await CodigoAsync();
        var enlazada = await (await http.PostAsJsonAsync($"{url}/enlace", new SolicitudEnlaceDelCentral(dueno.UsuarioId, " http://100.64.0.10:5080/ ", codigo)))
            .Content.ReadFromJsonAsync<EstadoDelCentralDto>();
        Assert.Equal((true, "http://100.64.0.10:5080/", true), (enlazada!.Enlazada, enlazada.Direccion, enlazada.BandejaEncendida));

        // Sube todo: la réplica queda con las mismas filas que la tienda, tabla por tabla.
        await AlDiaAsync(http, caja, dueno);
        var sucursal = await IdentidadDeLaInstalacion.SucursalRequeridaAsync(tienda.Base());
        var replica = Path.Combine(CarpetaDelCentral, ReplicasDelCentral.CarpetaSucursales, sucursal.ToString("D"), ReplicasDelCentral.Archivo);
        Assert.Equal(await ConteosAsync(tienda.Ruta), await ConteosAsync(replica));
        var conteos = await ConteosAsync(replica);
        Assert.True(conteos.Values.Sum() > 1000, string.Join(", ", conteos.Where(c => c.Value > 0).Select(c => $"{c.Key}={c.Value}")));

        // Lo que cambia después sube solo.
        await using (var db = tienda.Base())
            await db.Database.ExecuteSqlRawAsync("UPDATE \"Departamentos\" SET \"Nombre\" = 'Cambiado en la tienda' WHERE \"Id\" = (SELECT \"Id\" FROM \"Departamentos\" LIMIT 1)");
        await AlDiaAsync(http, caja, dueno);
        await using (var conexion = new SqliteConnection($"Data Source={replica};Mode=ReadOnly;Pooling=False"))
        {
            await conexion.OpenAsync();
            await using var leer = conexion.CreateCommand();
            leer.CommandText = "SELECT count(*) FROM \"Departamentos\" WHERE \"Nombre\" = 'Cambiado en la tienda'";
            Assert.Equal(1L, await leer.ExecuteScalarAsync());
        }

        // En la bitácora, la dirección y nada de la llave ni del código; el archivo del enlace, solo para el usuario del servicio.
        await using (var db = tienda.Base())
        {
            var detalles = await db.Bitacora.Select(b => b.Detalle).ToListAsync();
            Assert.Contains(detalles, d => d == "Enlazó la sucursal con el central en http://100.64.0.10:5080/");
            Assert.DoesNotContain(detalles, d => d.Contains(codigo, StringComparison.Ordinal));
        }
        var archivo = Path.Combine(CarpetaDeLaTienda, EnlaceConElCentral.NombreDelArchivo);
        Assert.True(File.Exists(archivo));
        if (!OperatingSystem.IsWindows())
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(archivo));
        else
            Assert.DoesNotContain("Llave", System.Text.Encoding.UTF8.GetString(await File.ReadAllBytesAsync(archivo)), StringComparison.Ordinal);

        // Desenlazar: se borra el enlace y se apaga la bandeja.
        var desenlazada = await (await http.PostAsJsonAsync($"{url}/desenlazar", new SolicitudDelCentral(dueno.UsuarioId))).Content.ReadFromJsonAsync<EstadoDelCentralDto>();
        Assert.Equal((false, false), (desenlazada!.Enlazada, desenlazada.BandejaEncendida));
        Assert.False(File.Exists(archivo));
    }

    [Fact]
    public async Task Lo_que_no_sirve_al_enlazar_se_dice_sin_guardar_nada()
    {
        await using var tienda = await TiendaAsync();
        var (http, caja, _, dueno) = await EntrarAsync(tienda);
        async Task<string> MotivoAsync(string direccion, string codigo)
        {
            var respuesta = await http.PostAsJsonAsync($"api/cajas/{caja.Id}/central/enlace", new SolicitudEnlaceDelCentral(dueno.UsuarioId, direccion, codigo));
            Assert.Equal(HttpStatusCode.BadRequest, respuesta.StatusCode);
            return (await respuesta.Content.ReadFromJsonAsync<ErrorDto>())!.Mensaje;
        }

        // Ni otra cosa que una dirección, ni con http:// un nombre o una IP pública: por ahí viajarían el código y la llave sin NetBird.
        foreach (var direccion in new[] { "central", "ftp://100.64.0.10", "http://100.64.0.10:5080/api", "http://usuario:clave@100.64.0.10:5080",
                     "http://central:5080", "http://8.8.8.8:5080", "http://100.128.0.1:5080" })
            Assert.Contains("http://", await MotivoAsync(direccion, await CodigoAsync()), StringComparison.Ordinal);
        Assert.Contains("El código no sirve", await MotivoAsync("http://100.64.0.10:5080", "AAAA-AAAA-AAAA"), StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(CarpetaDeLaTienda, EnlaceConElCentral.NombreDelArchivo)));
        Assert.False((await EstadoAsync(http, caja, dueno)).BandejaEncendida);
    }

    [Theory]
    [InlineData("http://100.64.0.10:5080", "http://100.64.0.10:5080/")]
    [InlineData("http://100.127.255.254:5080/", "http://100.127.255.254:5080/")]
    [InlineData("http://10.0.0.5:5080", "http://10.0.0.5:5080/")]
    [InlineData("http://172.20.1.1:5080", "http://172.20.1.1:5080/")]
    [InlineData("http://192.168.1.10:5080", "http://192.168.1.10:5080/")]
    [InlineData("http://127.0.0.1:5080", "http://127.0.0.1:5080/")]
    [InlineData("http://[fd7a:115c:a1e0::1]:5080", "http://[fd7a:115c:a1e0::1]:5080/")]
    [InlineData("https://central.ejemplo.mx", "https://central.ejemplo.mx/")]
    public void La_direccion_del_central_es_de_la_red_privada_o_con_https(string escrita, string guardada) =>
        Assert.Equal(guardada, ApiCentralDeLaTienda.Direccion(escrita).ToString());

    [Fact]
    public async Task Con_Central_Bandeja_en_false_no_se_enciende_aunque_se_enlace()
    {
        await using var tienda = await TiendaAsync(("Central:Bandeja", "false"));
        var (http, caja, _, dueno) = await EntrarAsync(tienda);
        var estado = await (await http.PostAsJsonAsync($"api/cajas/{caja.Id}/central/enlace",
            new SolicitudEnlaceDelCentral(dueno.UsuarioId, "http://100.64.0.10:5080", await CodigoAsync()))).Content.ReadFromJsonAsync<EstadoDelCentralDto>();
        Assert.Equal((true, false), (estado!.Enlazada, estado.BandejaEncendida));
        // Y el trabajo no manda nada: la bandeja apagada.
        var limite = DateTime.UtcNow.AddMinutes(1);
        while ((await EstadoAsync(http, caja, dueno)).Como != "EnPausa" && DateTime.UtcNow < limite)
            await Task.Delay(200);
        Assert.Equal("EnPausa", (await EstadoAsync(http, caja, dueno)).Como);
    }
}
