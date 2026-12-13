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

    /// <summary>La tienda con el central encendido en su PC (<see cref="EnlaceConElCentral.ClaveActivo"/>), como lo deja quien lo enciende.</summary>
    private Task<ServicioDePrueba> TiendaAsync(params (string Clave, string Valor)[] ajustes) =>
        ServicioDePrueba.CrearEnCarpetaAsync(CarpetaDeLaTienda, s =>
        {
            s.RemoveAll<CanalAlCentral>();
            s.AddSingleton<CanalAlCentral>(new CanalDePrueba(() => _central.Server.CreateHandler()));
        }, [(EnlaceConElCentral.ClaveActivo, "true"), .. ajustes]);

    private async Task<string> CodigoAsync()
    {
        var configuracion = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Datos:Carpeta"] = CarpetaDelCentral }).Build();
        var salida = new StringWriter();
        Assert.Equal(0, await CodigoDeEnlaceDelCentral.CorrerAsync(configuracion, [], salida, new StringWriter()));
        return System.Text.RegularExpressions.Regex.Match(salida.ToString(), "[A-Z2-9]{4}-[A-Z2-9]{4}-[A-Z2-9]{4}").Value;
    }

    /// <summary>La ventana de la caja principal en la PC del servicio (con su llave, como la deja el alta): solo desde ahí se enlaza.</summary>
    private static async Task<(HttpClient Http, CajaDto Caja, SesionDto Cajero, SesionDto Dueno)> EntrarAsync(ServicioDePrueba tienda)
    {
        var sinLlave = tienda.Fabrica.CreateClient();
        var caja = (await sinLlave.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single();
        var alta = await (await sinLlave.PostAsJsonAsync("api/alta?tipo=caja", new SolicitudAltaCaja("dueno", "3333", caja.SucursalId, caja.Id, null, null, "Equipo de prueba")))
            .Content.ReadFromJsonAsync<AltaCajaDto>();
        var http = tienda.Fabrica.CreateClient();
        http.DefaultRequestHeaders.Add(PapeleriaPos.Interfaz.ClienteCaja.EncabezadoLlave, alta!.Llave);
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

    /// <summary>
    /// Lo que tiene cada tabla que viaja, en una base: cuántas filas y una huella de su contenido (la llave y lo que sube, fila por fila en el
    /// orden de la llave, cada valor con su tipo). Dos bases con el mismo resumen tienen lo mismo, no solo el mismo número de filas.
    /// </summary>
    private static async Task<SortedDictionary<string, string>> ContenidoAsync(string ruta)
    {
        var resumen = new SortedDictionary<string, string>(StringComparer.Ordinal);
        using var modelo = new PosDbContext(BaseDeDatos.Opciones("Data Source=:memory:"));
        await using var conexion = new SqliteConnection($"Data Source={ruta};Mode=ReadOnly;Pooling=False");
        await conexion.OpenAsync();
        foreach (var entidad in modelo.Model.GetEntityTypes().Where(e => e.FindOwnership() is null && LoQueSubeAlCentral.Viaja(e.ClrType))
                     .GroupBy(e => e.GetTableName()!).Select(g => g.First()))
        {
            var tabla = entidad.GetTableName()!;
            var llave = entidad.FindPrimaryKey()!.Properties.Select(p => p.GetColumnName()).ToList();
            var columnas = entidad.GetProperties().Where(p => llave.Contains(p.GetColumnName()) || LoQueSubeAlCentral.Sube(entidad.ClrType, p.Name))
                .Select(p => p.GetColumnName()).Distinct().ToList();
            await using var leer = conexion.CreateCommand();
            leer.CommandText = $"SELECT {string.Join(", ", columnas.Select(c => $"\"{c}\""))} FROM \"{tabla}\" ORDER BY {string.Join(", ", llave.Select(c => $"\"{c}\""))}";
            using var huella = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
            var filas = 0;
            await using (var lector = await leer.ExecuteReaderAsync())
                while (await lector.ReadAsync())
                {
                    filas++;
                    for (var i = 0; i < columnas.Count; i++)
                        huella.AppendData(System.Text.Encoding.UTF8.GetBytes(lector.GetValue(i) switch
                        {
                            DBNull => "n|",
                            byte[] b => $"b{Convert.ToBase64String(b)}|",
                            double d => $"r{d.ToString("R", System.Globalization.CultureInfo.InvariantCulture)}|",
                            var v => $"{v.GetType().Name[0]}{Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture)}|",
                        }));
                }
            resumen[tabla] = $"{filas} filas, {Convert.ToHexString(huella.GetHashAndReset())[..16]}";
        }
        return resumen;
    }

    private static int Filas(SortedDictionary<string, string> contenido) => contenido.Values.Sum(v => int.Parse(v[..v.IndexOf(' ')], System.Globalization.CultureInfo.InvariantCulture));

    [Fact]
    public async Task El_dueno_enlaza_desde_Configuracion_y_la_tienda_sube_todo_y_lo_que_cambia_despues()
    {
        await using var tienda = await TiendaAsync();
        var (http, caja, cajero, dueno) = await EntrarAsync(tienda);
        var url = $"api/cajas/{caja.Id}/central";
        var antes = await EstadoAsync(http, caja, dueno);
        Assert.Equal((false, "SinEnlace", false), (antes.Enlazada, antes.Como, antes.BandejaEncendida));

        // Un cajero no enlaza, no ve cómo va, no desenlaza ni reintenta.
        Assert.Equal(HttpStatusCode.Forbidden, (await http.PostAsJsonAsync($"{url}/enlace",
            new SolicitudEnlaceDelCentral(cajero.UsuarioId, "http://100.64.0.10:5080", await CodigoAsync(), "1111"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await http.GetAsync($"{url}?usuarioId={cajero.UsuarioId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await http.PostAsJsonAsync($"{url}/desenlazar", new SolicitudDelCentral(cajero.UsuarioId))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await http.PostAsJsonAsync($"{url}/reintentar", new SolicitudDelCentral(cajero.UsuarioId))).StatusCode);

        var codigo = await CodigoAsync();
        var enlazada = await (await http.PostAsJsonAsync($"{url}/enlace", new SolicitudEnlaceDelCentral(dueno.UsuarioId, " http://100.64.0.10:5080/ ", codigo, "3333")))
            .Content.ReadFromJsonAsync<EstadoDelCentralDto>();
        Assert.Equal((true, "http://100.64.0.10:5080/", true), (enlazada!.Enlazada, enlazada.Direccion, enlazada.BandejaEncendida));

        // Sube todo: la réplica queda con lo mismo que la tienda, tabla por tabla (las filas y lo que tienen).
        await AlDiaAsync(http, caja, dueno);
        var sucursal = await IdentidadDeLaInstalacion.SucursalRequeridaAsync(tienda.Base());
        var replica = Path.Combine(CarpetaDelCentral, ReplicasDelCentral.CarpetaSucursales, sucursal.ToString("D"), ReplicasDelCentral.Archivo);
        var contenido = await ContenidoAsync(replica);
        Assert.Equal(await ContenidoAsync(tienda.Ruta), contenido);
        Assert.True(Filas(contenido) > 1000, string.Join(", ", contenido.Select(c => $"{c.Key}={c.Value}")));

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

        // En la bitácora, la dirección y nada de la llave ni del código; tampoco en los avisos. El archivo del enlace, solo para el usuario
        // del servicio.
        var llave = tienda.Fabrica.Services.GetRequiredService<EnlaceConElCentral>().Leer()!.Llave;
        Assert.True(llave.Length >= 20);
        await using (var db = tienda.Base())
        {
            var detalles = await db.Bitacora.Select(b => b.Detalle).ToListAsync();
            Assert.Contains(detalles, d => d == "Enlazó la sucursal con el central en http://100.64.0.10:5080/");
            Assert.DoesNotContain(detalles, d => d.Contains(codigo, StringComparison.Ordinal) || d.Contains(llave, StringComparison.Ordinal));
            var avisos = await db.Avisos.Select(a => a.Titulo + " " + a.Texto).ToListAsync();
            Assert.DoesNotContain(avisos, a => a.Contains(codigo, StringComparison.Ordinal) || a.Contains(llave, StringComparison.Ordinal));
        }
        var archivo = Path.Combine(CarpetaDeLaTienda, EnlaceConElCentral.NombreDelArchivo);
        Assert.True(File.Exists(archivo));
        if (!OperatingSystem.IsWindows())
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(archivo));
        else
            Assert.DoesNotContain("Llave", System.Text.Encoding.UTF8.GetString(await File.ReadAllBytesAsync(archivo)), StringComparison.Ordinal);

        // Desenlazar: se borra el enlace y se apaga la bandeja.
        var desenlazada = await (await http.PostAsJsonAsync($"{url}/desenlazar", new SolicitudDelCentral(dueno.UsuarioId, "3333"))).Content.ReadFromJsonAsync<EstadoDelCentralDto>();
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
            var respuesta = await http.PostAsJsonAsync($"api/cajas/{caja.Id}/central/enlace", new SolicitudEnlaceDelCentral(dueno.UsuarioId, direccion, codigo, "3333"));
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

    /// <summary>
    /// Una copia vieja de la base puesta encima a mano (la misma época), con más cambios nuevos que lo que el central le llevaba de
    /// ventaja (revisión del #304, B1). Con <paramref name="adelanto"/> 600 y <paramref name="nuevos"/> 700, el primer lote queda entero por
    /// debajo de donde va el central (contestaría «repetido» con su <c>hasta</c>); con 50 y 100, lo cruza (lo aplicaría como si nada). En
    /// los dos, la tienda lo nota antes de mandar nada (lo confirmado fuera de la base no regresa con la copia), sube todo con época nueva y
    /// la réplica queda con lo mismo que la tienda: nada de lo nuevo se pierde.
    /// </summary>
    [Theory]
    [InlineData(600, 700)]
    [InlineData(50, 100)]
    public async Task Una_copia_vieja_puesta_a_mano_no_borra_lo_que_no_subio(int adelanto, int nuevos)
    {
        var carpetaDelCentral = Path.Combine(_carpeta, "central-copia");
        Directory.CreateDirectory(carpetaDelCentral);
        var reloj = new RelojDePrueba(DateTime.UtcNow);
        await using var central = new FabricaDePrueba(b =>
        {
            b.UseSetting(ModoCentral.Clave, "Central");
            b.UseSetting("Datos:Carpeta", carpetaDelCentral);
            b.UseSetting("Central:LotesPorMinuto", "100000");
            b.ConfigureTestServices(s =>
            {
                s.RemoveAll<ReplicasDelCentral>();
                s.AddSingleton(new ReplicasDelCentral(carpetaDelCentral, migrarNueva: CentralDePrueba.CopiarPlantillaAsync));
                s.RemoveAll<TimeProvider>();
                s.AddSingleton<TimeProvider>(reloj);
            });
        });
        // La bandeja encendida sin el enlace de la tienda (su trabajo de fondo no manda); el de la prueba, con su enlace, sí (con el central
        // encendido en la PC).
        await using var tienda = await ServicioDePrueba.CrearEnCarpetaAsync(Path.Combine(_carpeta, "tienda-copia"), null, ("Central:Bandeja", "true"),
            (EnlaceConElCentral.ClaveActivo, "true"));
        _ = tienda.Fabrica.Server;
        var sucursal = await IdentidadDeLaInstalacion.SucursalRequeridaAsync(tienda.Base());

        var configuracion = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Datos:Carpeta"] = carpetaDelCentral }).Build();
        var salida = new StringWriter();
        Assert.Equal(0, await CodigoDeEnlaceDelCentral.CorrerAsync(configuracion, [], salida, new StringWriter()));
        var codigo = System.Text.RegularExpressions.Regex.Match(salida.ToString(), "[A-Z2-9]{4}-[A-Z2-9]{4}-[A-Z2-9]{4}").Value;
        var respuesta = await central.CreateClient().PostAsJsonAsync(PapeleriaPos.Nucleo.Central.ContratoDeSubida.RutaDelEnlace,
            new PapeleriaPos.Nucleo.Central.PedidoDeEnlace(PapeleriaPos.Nucleo.Central.ContratoDeSubida.Protocolo, codigo, sucursal, "Matriz"),
            PapeleriaPos.Nucleo.Central.ContratoDeSubida.Json);
        var llave = (await respuesta.Content.ReadFromJsonAsync<PapeleriaPos.Nucleo.Central.RespuestaDeEnlace>(PapeleriaPos.Nucleo.Central.ContratoDeSubida.Json))!.Llave;
        var enlace = new EnlaceConElCentral(Path.Combine(_carpeta, "copia.enlace"), Microsoft.Extensions.Logging.Abstractions.NullLogger<EnlaceConElCentral>.Instance);
        enlace.Guardar(new EnlaceGuardado(new Uri("http://100.64.0.10:5080"), llave, sucursal, DateTime.UtcNow));
        var subida = new SubidaAlCentral(tienda.Fabrica.Services.GetRequiredService<IServiceScopeFactory>(), enlace,
            new ConfirmadoFueraDeLaBase(Path.Combine(_carpeta, "copia.confirmado"), Microsoft.Extensions.Logging.Abstractions.NullLogger<ConfirmadoFueraDeLaBase>.Instance),
            new CanalDePrueba(() => central.Server.CreateHandler()), tienda.Fabrica.Services.GetRequiredService<ModoPrueba>(),
            tienda.Fabrica.Services.GetRequiredService<RestauracionDeRespaldos>(), TimeProvider.System,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<SubidaAlCentral>.Instance);
        async Task HastaAlDiaAsync()
        {
            var vuelta = 0;
            do
                await subida.VueltaAsync(CancellationToken.None);
            while (++vuelta < 500 && subida.Estado.Como is not (ComoVaLaSubida.AlDia or ComoVaLaSubida.Detenida));
            Assert.Equal(ComoVaLaSubida.AlDia, subida.Estado.Como);
        }
        async Task EscribirAsync(IEnumerable<string> sentencias)
        {
            await using var conexion = new SqliteConnection($"Data Source={tienda.Ruta};Pooling=False");
            await conexion.OpenAsync();
            await using var transaccion = await conexion.BeginTransactionAsync();
            foreach (var sql in sentencias)
            {
                await using var comando = conexion.CreateCommand();
                comando.CommandText = sql;
                await comando.ExecuteNonQueryAsync();
            }
            await transaccion.CommitAsync();
        }
        static void Copiar(string de, string a)
        {
            using var origen = new SqliteConnection($"Data Source={de};Pooling=False");
            using var destino = new SqliteConnection($"Data Source={a};Pooling=False");
            origen.Open();
            destino.Open();
            origen.BackupDatabase(destino);
        }

        await HastaAlDiaAsync();
        Guid epoca;
        await using (var db = tienda.Base())
            epoca = (await IdentidadDeLaInstalacion.EpocaAsync(db))!.Value;
        // La copia de anoche.
        var copia = Path.Combine(_carpeta, "copia.db");
        Copiar(tienda.Ruta, copia);
        // La tienda sigue y sube: el central va adelante de la copia.
        await EscribirAsync(Enumerable.Range(0, adelanto).Select(i =>
            $"UPDATE \"Departamentos\" SET \"Nombre\" = 'Adelanto {i}' WHERE \"Id\" = (SELECT \"Id\" FROM \"Departamentos\" ORDER BY \"Id\" LIMIT 1)"));
        await HastaAlDiaAsync();

        // Con el servicio sin mandar, alguien pone encima la copia de anoche (el enlace y los disparadores siguen; la misma época). La tienda
        // escribe más cambios nuevos que la ventaja del central antes de que suba nada.
        Copiar(copia, tienda.Ruta);
        // La copia es de anoche: su época no empezó hace menos de 10 minutos (la tienda no empieza otra antes, SubidaAlCentral.EntreEpocasPropias).
        await EscribirAsync([$"UPDATE \"Instalacion\" SET \"EpocaDesdeUtc\" = '{DateTime.UtcNow.AddDays(-1):yyyy-MM-dd HH:mm:ss}'"]);
        await EscribirAsync(Enumerable.Range(0, nuevos).Select(i =>
            $"INSERT INTO \"Departamentos\" (\"Id\", \"Nombre\", \"Activo\", \"Version\", \"ModificadoUtc\") "
            + $"VALUES ('{Guid.NewGuid().ToString().ToUpperInvariant()}', 'Nuevo en la copia {i}', 1, 1, '2026-12-02 12:00:00')"));
        // La época nueva no llega antes de los 10 minutos del central.
        reloj.Avanzar(ReceptorDeLotes.EntreEpocas);

        await HastaAlDiaAsync();

        // La réplica con lo mismo que la tienda (lo nuevo de la copia está), en una época nueva.
        var replica = Path.Combine(carpetaDelCentral, ReplicasDelCentral.CarpetaSucursales, sucursal.ToString("D"), ReplicasDelCentral.Archivo);
        Assert.Equal(await ContenidoAsync(tienda.Ruta), await ContenidoAsync(replica));
        await using (var db = tienda.Base())
            Assert.NotEqual(epoca, (await IdentidadDeLaInstalacion.EpocaAsync(db))!.Value);
        await using (var conexion = new SqliteConnection($"Data Source={replica};Mode=ReadOnly;Pooling=False"))
        {
            await conexion.OpenAsync();
            await using var contar = conexion.CreateCommand();
            contar.CommandText = "SELECT count(*) FROM \"Departamentos\" WHERE \"Nombre\" LIKE 'Nuevo en la copia %'";
            Assert.Equal((long)nuevos, await contar.ExecuteScalarAsync());
        }
    }

    /// <summary>
    /// La tienda y un central de verdad (en memoria), ya enlazados y con el mismo reloj, para el cuadre. La bandeja va encendida sin el
    /// enlace de la tienda (su trabajo de fondo no manda); el trabajador de la prueba, con su enlace y el reloj del central, se mueve
    /// vuelta por vuelta.
    /// </summary>
    private sealed class TiendaYCentral(FabricaDePrueba central, ServicioDePrueba tienda, SubidaAlCentral subida, RelojDePrueba reloj, Guid sucursal,
        string carpetaDelCentral) : IAsyncDisposable
    {
        public ServicioDePrueba Tienda => tienda;
        public SubidaAlCentral Subida => subida;
        public RelojDePrueba Reloj => reloj;

        /// <summary>El archivo de la réplica de esta tienda en el central.</summary>
        public string Replica { get; } = Path.Combine(carpetaDelCentral, ReplicasDelCentral.CarpetaSucursales, sucursal.ToString("D"), ReplicasDelCentral.Archivo);

        public async ValueTask DisposeAsync()
        {
            await tienda.DisposeAsync();
            await central.DisposeAsync();
        }

        /// <summary>Da vueltas hasta que la subida queda al día.</summary>
        public async Task HastaAlDiaAsync()
        {
            var vuelta = 0;
            do
                await subida.VueltaAsync(CancellationToken.None);
            while (++vuelta < 500 && subida.Estado.Como is not (ComoVaLaSubida.AlDia or ComoVaLaSubida.Detenida));
            Assert.Equal(ComoVaLaSubida.AlDia, subida.Estado.Como);
        }

        /// <summary>Cómo salió cada cuadre que guardó el central, en orden.</summary>
        public async Task<List<string>> CuadresDelCentralAsync()
        {
            await using var db = new CentralDbContext(CentralDbContext.Opciones(carpetaDelCentral));
            return await db.Cuadres.AsNoTracking().Where(c => c.SucursalId == sucursal).OrderBy(c => c.Id).Select(c => c.Resultado).ToListAsync();
        }

        /// <summary>De cada cuadre que guardó el central, en orden: cuántos días comparó y cuáles no coincidieron (paso 6d).</summary>
        public async Task<List<(int? Comparados, string? Distintos)>> DiasDeLosCuadresDelCentralAsync()
        {
            await using var db = new CentralDbContext(CentralDbContext.Opciones(carpetaDelCentral));
            return (await db.Cuadres.AsNoTracking().Where(c => c.SucursalId == sucursal).OrderBy(c => c.Id).Select(c => new { c.DiasComparados, c.Dias }).ToListAsync())
                .Select(c => (c.DiasComparados, c.Dias)).ToList();
        }

        /// <summary>El motivo de cada aviso que el central tiene sin resolver (uno que se quita queda resuelto, no se borra).</summary>
        public async Task<List<string?>> AvisosDelCentralAsync()
        {
            await using var db = new CentralDbContext(CentralDbContext.Opciones(carpetaDelCentral));
            return await db.Avisos.AsNoTracking().Where(a => a.ResueltoUtc == null).OrderBy(a => a.Id).Select(a => a.Motivo).ToListAsync();
        }

        /// <summary>De qué tabla es cada marca que hay en la bandeja de la tienda.</summary>
        public async Task<List<string>> MarcasAsync()
        {
            await using var db = tienda.Base();
            return await db.PorSubir.AsNoTracking().OrderBy(p => p.Tabla).Select(p => p.Tabla).ToListAsync();
        }

        /// <summary>Las claves de los avisos del cuadre que la caja tiene a la vista (uno quitado queda retirado, no se borra).</summary>
        public async Task<List<string>> AvisosDelCuadreEnLaTiendaAsync()
        {
            await using var db = tienda.Base();
            return (await db.Avisos.AsNoTracking().Where(a => a.RetiradoUtc == null).Select(a => a.Clave).ToListAsync())
                .Where(c => c.StartsWith(SubidaAlCentral.AvisosDelCuadre, StringComparison.Ordinal)).ToList();
        }

        public async Task<Guid> EpocaAsync()
        {
            await using var db = tienda.Base();
            return (await IdentidadDeLaInstalacion.EpocaAsync(db))!.Value;
        }

        /// <summary>Cambia la réplica por fuera de los lotes. Devuelve cuántas filas tocó.</summary>
        public async Task<int> AlterarLaReplicaAsync(string sql)
        {
            await using var conexion = new SqliteConnection($"Data Source={Replica};Pooling=False;Foreign Keys=False");
            await conexion.OpenAsync();
            await using var alterar = conexion.CreateCommand();
            alterar.CommandText = sql;
            return await alterar.ExecuteNonQueryAsync();
        }
    }

    private async Task<TiendaYCentral> EnlazadasParaElCuadreAsync(string nombre)
    {
        var carpetaDelCentral = Path.Combine(_carpeta, $"central-{nombre}");
        Directory.CreateDirectory(carpetaDelCentral);
        var reloj = new RelojDePrueba(DateTime.UtcNow);
        var central = new FabricaDePrueba(b =>
        {
            b.UseSetting(ModoCentral.Clave, "Central");
            b.UseSetting("Datos:Carpeta", carpetaDelCentral);
            b.UseSetting("Central:LotesPorMinuto", "100000");
            b.ConfigureTestServices(s =>
            {
                s.RemoveAll<ReplicasDelCentral>();
                s.AddSingleton(new ReplicasDelCentral(carpetaDelCentral, migrarNueva: CentralDePrueba.CopiarPlantillaAsync));
                s.RemoveAll<TimeProvider>();
                s.AddSingleton<TimeProvider>(reloj);
            });
        });
        ServicioDePrueba? tienda = null;
        try
        {
            tienda = await ServicioDePrueba.CrearEnCarpetaAsync(Path.Combine(_carpeta, $"tienda-{nombre}"), null, ("Central:Bandeja", "true"),
                (EnlaceConElCentral.ClaveActivo, "true"));
            _ = tienda.Fabrica.Server;
            var sucursal = await IdentidadDeLaInstalacion.SucursalRequeridaAsync(tienda.Base());
            var configuracion = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Datos:Carpeta"] = carpetaDelCentral }).Build();
            var salida = new StringWriter();
            Assert.Equal(0, await CodigoDeEnlaceDelCentral.CorrerAsync(configuracion, [], salida, new StringWriter()));
            var codigo = System.Text.RegularExpressions.Regex.Match(salida.ToString(), "[A-Z2-9]{4}-[A-Z2-9]{4}-[A-Z2-9]{4}").Value;
            var respuesta = await central.CreateClient().PostAsJsonAsync(PapeleriaPos.Nucleo.Central.ContratoDeSubida.RutaDelEnlace,
                new PapeleriaPos.Nucleo.Central.PedidoDeEnlace(PapeleriaPos.Nucleo.Central.ContratoDeSubida.Protocolo, codigo, sucursal, "Matriz"),
                PapeleriaPos.Nucleo.Central.ContratoDeSubida.Json);
            var llave = (await respuesta.Content.ReadFromJsonAsync<PapeleriaPos.Nucleo.Central.RespuestaDeEnlace>(PapeleriaPos.Nucleo.Central.ContratoDeSubida.Json))!.Llave;
            var enlace = new EnlaceConElCentral(Path.Combine(_carpeta, $"{nombre}.enlace"), Microsoft.Extensions.Logging.Abstractions.NullLogger<EnlaceConElCentral>.Instance);
            enlace.Guardar(new EnlaceGuardado(new Uri("http://100.64.0.10:5080"), llave, sucursal, DateTime.UtcNow));
            var subida = new SubidaAlCentral(tienda.Fabrica.Services.GetRequiredService<IServiceScopeFactory>(), enlace,
                new ConfirmadoFueraDeLaBase(Path.Combine(_carpeta, $"{nombre}.confirmado"), Microsoft.Extensions.Logging.Abstractions.NullLogger<ConfirmadoFueraDeLaBase>.Instance),
                new CanalDePrueba(() => central.Server.CreateHandler()), tienda.Fabrica.Services.GetRequiredService<ModoPrueba>(),
                tienda.Fabrica.Services.GetRequiredService<RestauracionDeRespaldos>(), reloj,
                Microsoft.Extensions.Logging.Abstractions.NullLogger<SubidaAlCentral>.Instance);
            return new TiendaYCentral(central, tienda, subida, reloj, sucursal, carpetaDelCentral);
        }
        catch
        {
            if (tienda is not null)
                await tienda.DisposeAsync();
            await central.DisposeAsync();
            throw;
        }
    }

    /// <summary>
    /// El cuadre de punta a punta (docs/propuestas/central-cuadre.md, paso 6c): al quedar al día la tienda manda su resumen y el central
    /// contesta que coincide. Después la réplica se daña por fuera de los lotes (le falta una fila, tiene una distinta y le sobra otra, y
    /// en otra tabla una más distinta): al siguiente cuadre la tienda pide el detalle, marca solo esas cuatro filas, las sube por el
    /// camino de siempre y, al minuto, el cuadre vuelve a coincidir. Una sola ronda, sin subir todo otra vez y sin avisar a nadie.
    /// </summary>
    [Fact]
    public async Task Al_quedar_al_dia_cuadra_y_lo_que_no_coincide_en_el_central_se_corrige_solo_en_una_ronda()
    {
        await using var e = await EnlazadasParaElCuadreAsync("cuadre");
        var (tienda, subida, reloj, replica) = (e.Tienda, e.Subida, e.Reloj, e.Replica);

        // Sube todo y, en cuanto queda al día, cuadra: la réplica es igual a la tienda.
        await e.HastaAlDiaAsync();
        Assert.Equal(ComoVaElCuadre.Coincide, subida.Cuadre.Como);
        Assert.Equal(["cuadra"], await e.CuadresDelCentralAsync());
        var deLaTienda = await ContenidoAsync(tienda.Ruta);
        Assert.Equal(deLaTienda, await ContenidoAsync(replica));
        var epoca = await e.EpocaAsync();

        // La réplica se daña por fuera de los lotes.
        Assert.Equal(4, await e.AlterarLaReplicaAsync(
            "DELETE FROM \"Departamentos\" WHERE \"Id\" = (SELECT min(\"Id\") FROM \"Departamentos\"); "
            + "UPDATE \"Departamentos\" SET \"Nombre\" = 'Alterado en el central' WHERE \"Id\" = (SELECT max(\"Id\") FROM \"Departamentos\"); "
            + "INSERT INTO \"Departamentos\" (\"Id\", \"Nombre\", \"Activo\", \"Version\", \"ModificadoUtc\") "
            + $"VALUES ('{Guid.NewGuid().ToString().ToUpperInvariant()}', 'Sobra en el central', 1, 1, '2026-12-02 12:00:00'); "
            + "UPDATE \"Marcas\" SET \"Nombre\" = \"Nombre\" || ' (alterada)' WHERE \"Id\" = (SELECT min(\"Id\") FROM \"Marcas\");"));
        Assert.NotEqual(deLaTienda, await ContenidoAsync(replica));

        // Nada subió desde el último cuadre: el siguiente va al día. No coincide, pide el detalle y marca solo esas cuatro filas.
        await subida.VueltaAsync(CancellationToken.None);
        Assert.Equal(["cuadra"], await e.CuadresDelCentralAsync());
        reloj.Avanzar(SubidaAlCentral.CuadreAlMenosCada);
        await subida.VueltaAsync(CancellationToken.None);
        Assert.Equal(["cuadra", "distinto", "distinto"], await e.CuadresDelCentralAsync());
        Assert.Equal(ComoVaElCuadre.Corrigiendo, subida.Cuadre.Como);
        Assert.Equal(["Departamentos", "Marcas"], subida.Cuadre.Tablas);
        Assert.Equal(["Departamentos", "Departamentos", "Departamentos", "Marcas"], await e.MarcasAsync());
        // El cuadre no escribió en ninguna tabla de la tienda.
        Assert.Equal(deLaTienda, await ContenidoAsync(tienda.Ruta));

        // Suben por el camino de siempre y la réplica vuelve a ser igual; al minuto, el cuadre lo comprueba.
        await e.HastaAlDiaAsync();
        Assert.Empty(await e.MarcasAsync());
        Assert.Equal(deLaTienda, await ContenidoAsync(replica));
        Assert.Equal(["cuadra", "distinto", "distinto"], await e.CuadresDelCentralAsync());
        reloj.Avanzar(SubidaAlCentral.EntreCuadres);
        await subida.VueltaAsync(CancellationToken.None);
        Assert.Equal(["cuadra", "distinto", "distinto", "cuadra"], await e.CuadresDelCentralAsync());
        Assert.Equal(ComoVaElCuadre.Coincide, subida.Cuadre.Como);
        Assert.Empty(subida.Cuadre.Tablas);

        // Sin época nueva, sin aviso en la caja y sin aviso en el central.
        Assert.Equal(epoca, await e.EpocaAsync());
        Assert.Empty(await e.AvisosDelCuadreEnLaTiendaAsync());
        Assert.Empty(await e.AvisosDelCentralAsync());
    }

    /// <summary>
    /// El día como negocio de punta a punta (docs/propuestas/central-cuadre.md, paso 6d), con el trabajador y el central de verdad: los dos
    /// dicen la misma versión del programa, así que el central arma el corte de los 8 días sobre la réplica y coincide. Si la réplica
    /// cambia por fuera en algo que el corte lee, no coinciden ni las filas ni el día: la tienda corrige la fila por el camino de
    /// siempre, el día vuelve a coincidir y en ningún lado quedó un aviso del día.
    /// </summary>
    [Fact]
    public async Task El_dia_se_compara_de_punta_a_punta_y_al_corregirse_la_fila_vuelve_a_coincidir()
    {
        await using var e = await EnlazadasParaElCuadreAsync("dia");
        var (tienda, subida, reloj) = (e.Tienda, e.Subida, e.Reloj);
        // Un turno abierto hace una hora: el corte de hoy ya tiene lo esperado en su caja.
        Guid turno;
        await using (var db = tienda.Base())
        {
            var sucursal = await IdentidadDeLaInstalacion.SucursalRequeridaAsync(db);
            var abierto = new PapeleriaPos.Nucleo.Turnos.Turno
            {
                SucursalId = sucursal, CajaId = (await db.Cajas.AsNoTracking().OrderBy(c => c.Nombre).FirstAsync(c => c.SucursalId == sucursal)).Id,
                CajeroId = (await db.Usuarios.AsNoTracking().OrderBy(u => u.Nombre).FirstAsync()).Id, AbiertoUtc = reloj.AhoraUtc.AddHours(-1), FondoCentavos = 50_000,
            };
            db.Turnos.Add(abierto);
            await db.SaveChangesAsync();
            turno = abierto.Id;
        }

        // Sube todo y cuadra: las filas y los 8 días.
        await e.HastaAlDiaAsync();
        Assert.Equal(ComoVaElCuadre.Coincide, subida.Cuadre.Como);
        Assert.Equal(["cuadra"], await e.CuadresDelCentralAsync());
        Assert.Equal([((int?)8, (string?)"[]")], await e.DiasDeLosCuadresDelCentralAsync());
        Assert.Empty(subida.Cuadre.Dias);

        // En la réplica cambia el fondo de ese turno: ya no coinciden ni la fila ni lo esperado de hoy.
        Assert.Equal(1, await e.AlterarLaReplicaAsync("UPDATE \"Turnos\" SET \"FondoCentavos\" = \"FondoCentavos\" + 100"));
        reloj.Avanzar(SubidaAlCentral.CuadreAlMenosCada);
        await subida.VueltaAsync(CancellationToken.None);
        Assert.Equal(["cuadra", "distinto", "distinto"], await e.CuadresDelCentralAsync());
        var dias = await e.DiasDeLosCuadresDelCentralAsync();
        // El que comparó el día dice el día y la partida, sin importes; el de los tramos no lleva días.
        var hoy = DateOnly.FromDateTime(PapeleriaPos.Nucleo.HoraMexico.ALocal(reloj.AhoraUtc));
        Assert.Equal(((int?)8, (string?)$"[{{\"fecha\":\"{hoy:yyyy-MM-dd}\",\"partidas\":[\"turnos.{turno:D}.esperado\"]}}]"), dias[1]);
        Assert.Equal(((int?)null, (string?)null), dias[2]);
        // Las filas lo explican: se corrige, y nadie avisa del día.
        Assert.Equal((ComoVaElCuadre.Corrigiendo, 0), (subida.Cuadre.Como, subida.Cuadre.Dias.Count));
        Assert.Equal(["Turnos"], await e.MarcasAsync());
        Assert.Empty(await e.AvisosDelCuadreEnLaTiendaAsync());
        Assert.Empty(await e.AvisosDelCentralAsync());

        // Sube la fila y, al minuto, cuadran otra vez las filas y los 8 días.
        await e.HastaAlDiaAsync();
        reloj.Avanzar(SubidaAlCentral.EntreCuadres);
        await subida.VueltaAsync(CancellationToken.None);
        Assert.Equal(["cuadra", "distinto", "distinto", "cuadra"], await e.CuadresDelCentralAsync());
        Assert.Equal(((int?)8, (string?)"[]"), (await e.DiasDeLosCuadresDelCentralAsync())[^1]);
        Assert.Equal(ComoVaElCuadre.Coincide, subida.Cuadre.Como);
        Assert.Empty(await e.AvisosDelCuadreEnLaTiendaAsync());
        Assert.Empty(await e.AvisosDelCentralAsync());
    }

    /// <summary>
    /// Una diferencia que no se corrige sola, con los dos lados de verdad: la réplica se vuelve a dañar después de cada corrección. La
    /// tienda y el central llevan cada uno su cuenta y coinciden: al cuarto cambio con tramos (el que la encontró y tres sin mejorar) los
    /// dos avisan. La tienda deja de corregir esa tabla, no sube todo otra vez y lo demás sigue subiendo. Cuando la réplica vuelve a
    /// coincidir, los dos avisos se quitan solos.
    /// </summary>
    [Fact]
    public async Task Una_diferencia_que_no_se_corrige_sola_avisa_en_la_tienda_y_en_el_central_y_al_coincidir_se_quitan_los_dos()
    {
        await using var e = await EnlazadasParaElCuadreAsync("diferencia");
        await e.HastaAlDiaAsync();
        Assert.Equal(ComoVaElCuadre.Coincide, e.Subida.Cuadre.Como);
        var epoca = await e.EpocaAsync();
        const string Danar = "UPDATE \"Departamentos\" SET \"Nombre\" = \"Nombre\" || ' (alterado)' WHERE \"Id\" = (SELECT max(\"Id\") FROM \"Departamentos\")";
        const string Componer = "UPDATE \"Departamentos\" SET \"Nombre\" = replace(\"Nombre\", ' (alterado)', '') WHERE \"Id\" = (SELECT max(\"Id\") FROM \"Departamentos\")";

        // Tres veces: no coincide, la tienda marca esa fila y la sube, y la réplica se vuelve a dañar. Todavía nadie avisa.
        for (var ronda = 1; ronda <= PapeleriaPos.Nucleo.Central.ContratoDelCuadre.RondasSinMejorar; ronda++)
        {
            Assert.Equal(1, await e.AlterarLaReplicaAsync(Danar));
            // Nada subió desde el primer cuadre: el siguiente va al día. Después, al minuto de cada corrección.
            e.Reloj.Avanzar(ronda == 1 ? SubidaAlCentral.CuadreAlMenosCada : SubidaAlCentral.EntreCuadres);
            await e.Subida.VueltaAsync(CancellationToken.None);
            Assert.Equal(ComoVaElCuadre.Corrigiendo, e.Subida.Cuadre.Como);
            Assert.Equal(["Departamentos"], await e.MarcasAsync());
            await e.HastaAlDiaAsync();
            Assert.Empty(await e.MarcasAsync());
            Assert.Equal(await ContenidoAsync(e.Tienda.Ruta), await ContenidoAsync(e.Replica));
            Assert.Empty(await e.AvisosDelCuadreEnLaTiendaAsync());
            Assert.Empty(await e.AvisosDelCentralAsync());
        }

        // La cuarta vez los dos lados la dan por diferencia, cada uno con su cuenta.
        Assert.Equal(1, await e.AlterarLaReplicaAsync(Danar));
        e.Reloj.Avanzar(SubidaAlCentral.EntreCuadres);
        await e.Subida.VueltaAsync(CancellationToken.None);
        Assert.Equal(ComoVaElCuadre.Diferencia, e.Subida.Cuadre.Como);
        Assert.Equal(["Departamentos"], e.Subida.Cuadre.Tablas);
        Assert.Equal([SubidaAlCentral.AvisosDelCuadre + "diferencia"], await e.AvisosDelCuadreEnLaTiendaAsync());
        Assert.Equal([MotivosDeAviso.CuadreDiferencia], await e.AvisosDelCentralAsync());
        // La tienda ya no la corrige ni sube todo otra vez: sin marcas, con la misma época y la subida al día.
        Assert.Empty(await e.MarcasAsync());
        Assert.Equal(epoca, await e.EpocaAsync());
        Assert.Equal(ComoVaLaSubida.AlDia, e.Subida.Estado.Como);
        // Una petición con el resumen y otra con los tramos cada vez, ni una más.
        var cuadres = await e.CuadresDelCentralAsync();
        Assert.Equal(1 + 2 * (PapeleriaPos.Nucleo.Central.ContratoDelCuadre.RondasSinMejorar + 1), cuadres.Count);
        Assert.All(cuadres.Skip(1), c => Assert.Equal("distinto", c));

        // Lo demás sigue subiendo: un cambio de la tienda llega a la réplica, con la diferencia todavía ahí.
        await using (var db = e.Tienda.Base())
        {
            var marca = await db.Marcas.OrderBy(m => m.Nombre).FirstAsync();
            marca.Nombre += " (cambio)";
            await db.SaveChangesAsync();
        }
        await e.HastaAlDiaAsync();
        var (deLaTienda, deLaReplica) = (await ContenidoAsync(e.Tienda.Ruta), await ContenidoAsync(e.Replica));
        Assert.Equal(deLaTienda["Marcas"], deLaReplica["Marcas"]);
        Assert.NotEqual(deLaTienda["Departamentos"], deLaReplica["Departamentos"]);
        Assert.Equal(cuadres.Count, (await e.CuadresDelCentralAsync()).Count);

        // La réplica vuelve a coincidir (aquí, por fuera; en la tienda es el remedio del dueño). Subió algo, así que a la hora hay
        // cuadre: coincide y los dos avisos se quitan solos.
        Assert.Equal(1, await e.AlterarLaReplicaAsync(Componer));
        e.Reloj.Avanzar(SubidaAlCentral.CuadreCadaHora);
        await e.Subida.VueltaAsync(CancellationToken.None);
        Assert.Equal("cuadra", (await e.CuadresDelCentralAsync())[^1]);
        Assert.Equal(ComoVaElCuadre.Coincide, e.Subida.Cuadre.Como);
        Assert.Empty(e.Subida.Cuadre.Tablas);
        Assert.Empty(await e.AvisosDelCuadreEnLaTiendaAsync());
        Assert.Empty(await e.AvisosDelCentralAsync());
        Assert.Equal(await ContenidoAsync(e.Tienda.Ruta), await ContenidoAsync(e.Replica));
        Assert.Equal(epoca, await e.EpocaAsync());
    }

    [Fact]
    public async Task Con_Central_Bandeja_en_false_no_se_enciende_aunque_se_enlace()
    {
        await using var tienda = await TiendaAsync(("Central:Bandeja", "false"));
        var (http, caja, _, dueno) = await EntrarAsync(tienda);
        var estado = await (await http.PostAsJsonAsync($"api/cajas/{caja.Id}/central/enlace",
            new SolicitudEnlaceDelCentral(dueno.UsuarioId, "http://100.64.0.10:5080", await CodigoAsync(), "3333"))).Content.ReadFromJsonAsync<EstadoDelCentralDto>();
        Assert.Equal((true, false), (estado!.Enlazada, estado.BandejaEncendida));
        // Y el trabajo no manda nada: la bandeja apagada.
        var limite = DateTime.UtcNow.AddMinutes(1);
        while ((await EstadoAsync(http, caja, dueno)).Como != "EnPausa" && DateTime.UtcNow < limite)
            await Task.Delay(200);
        Assert.Equal("EnPausa", (await EstadoAsync(http, caja, dueno)).Como);
    }
}
