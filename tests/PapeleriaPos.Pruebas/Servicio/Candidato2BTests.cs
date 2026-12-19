using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using PapeleriaPos.Datos;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Turnos;
using PapeleriaPos.Pruebas.Datos;
using PapeleriaPos.Servicio;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// Candidato 2B (auditoría 2, <c>Program.cs</c> / <see cref="ServicioSinBase"/>): cuando la caja principal no arrancó porque la migración
/// se rindió, la base es de una versión más nueva o está demasiado dañada, el servicio contesta en <c>/api/estado</c> con
/// <see cref="EstadoServicioDto.AvisoBase"/> y prueba su identidad si <c>Cajas</c> todavía se lee, para que las cajas secundarias
/// muestren por qué no arrancó en lugar de solo «Sin la principal» y sigan cobrando sin conexión.
/// </summary>
public sealed class Candidato2BTests : IDisposable
{
    private readonly string _carpeta = Directory.CreateTempSubdirectory("pos-candidato-2b-").FullName;

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        ArchivosDePrueba.BorrarCarpeta(_carpeta);
    }

    [Fact]
    public void MotivoDeNoArrancar_distingue_fallas_definitivas_de_errores_pasajeros()
    {
        var revision = new RevisionAlArrancar($"Data Source={Path.Combine(_carpeta, "pos.db")};Pooling=False",
            Path.Combine(_carpeta, "respaldos"), new RevisionRapidaSqlite(), NullLogger<RevisionAlArrancar>.Instance);

        var detenida = new MigracionDetenidaException("La migración ya falló 2 veces con esta base y no se vuelve a intentar.");
        Assert.Equal(detenida.Message, revision.MotivoDeNoArrancar(detenida));

        var otraVersion = new BaseDeOtraVersionException(["29991231235959_Futura"]);
        Assert.Contains("versión más nueva", revision.MotivoDeNoArrancar(otraVersion));
        Assert.Contains("29991231235959_Futura", revision.MotivoDeNoArrancar(otraVersion));

        Assert.Null(revision.MotivoDeNoArrancar(new IOException("Archivo ocupado")));
        Assert.Null(revision.MotivoDeNoArrancar(new InvalidOperationException("Falla transitoria")));
    }

    [Fact]
    public async Task Caja_secundaria_recibe_el_motivo_en_AvisoBase_y_las_ventas_responden_503()
    {
        var baseRuta = Path.Combine(_carpeta, "pos.db");
        var cadena = $"Data Source={baseRuta};Pooling=False";
        await BasePlantilla.CopiarAAsync(baseRuta);
        Guid sucursalId, caja2Id;
        string llaveCaja2;
        await using (var db = new PosDbContext(BaseDeDatos.Opciones(cadena)))
        {
            await BaseDeDatos.PrepararAsync(db);
            new CatalogoMinimo().Agregar(db);
            await db.SaveChangesAsync();
            sucursalId = (await db.Sucursales.SingleAsync()).Id;
            var caja2 = new Caja
            {
                SucursalId = sucursalId,
                Nombre = "Caja 2",
                Serie = "B",
                Activa = true,
                EsPrincipal = false,
            };
            llaveCaja2 = caja2.DarDeAlta("Caja 2", DateTime.UtcNow, TipoEquipo.Caja);
            caja2Id = caja2.Id;
            db.Cajas.Add(caja2);
            await db.SaveChangesAsync();
        }
        SqliteConnection.ClearAllPools();

        const string motivo = "La migración se rindió después de 2 fallas: restaura el respaldo pos-2026-12-10.db.";
        var sinConfiguracion = Path.Combine(_carpeta, "servicio.json");
        await File.WriteAllTextAsync(sinConfiguracion, "{}");
        await using var sinBase = ServicioSinBase.Construir(
            [$"--ConfiguracionDeLaPc={sinConfiguracion}", "--Urls=http://127.0.0.1:0", "--Red:PuertoCifrado=0", "--Red:CalentarElSaludo=false", "--Descubrimiento:Activo=false"],
            cadena, motivo);
        await sinBase.StartAsync();
        try
        {
            var direcciones = sinBase.Services.GetRequiredService<IServer>().Features
                .Get<IServerAddressesFeature>()!.Addresses.Select(a => new Uri(a.Replace("*", "127.0.0.1"))).ToList();
            var httpUri = direcciones.First(u => u.Scheme == "http");
            var httpsUri = direcciones.First(u => u.Scheme == "https");

            // Conectar la caja secundaria (Contingencia + ReencuentroDeLaPrincipal) como en una PC de caja.
            var conexion = new ConexionCaja
            {
                Servicio = httpUri,
                PuertoCifrado = httpsUri.Port,
                CajaId = caja2Id,
                Llave = llaveCaja2,
                SinComprobar = true,
            };
            var carpetaCaja2 = Path.Combine(_carpeta, "caja2");
            Directory.CreateDirectory(carpetaCaja2);
            var almacen = new AlmacenLocal(Path.Combine(carpetaCaja2, "local.db"));
            using var handler = RedCaja.Manejador(TimeSpan.FromSeconds(5));
            using var http = new HttpClient(handler) { BaseAddress = httpUri, Timeout = TimeSpan.FromSeconds(5) };
            var contingencia = new Contingencia(almacen, http, conexion, TimeProvider.System);

            await contingencia.LatidoAsync();

            Assert.True(contingencia.ServidorResponde);
            Assert.Equal(motivo, contingencia.AvisoBase);

            // Cualquier otra llamada de la API (por ejemplo cobrar una venta) responde 503 con el motivo para que la caja siga sin conexión.
            using var ventaResp = await http.PostAsJsonAsync(new Uri(httpUri, "api/ventas"), new { });
            Assert.Equal(HttpStatusCode.ServiceUnavailable, ventaResp.StatusCode);
            var error = await ventaResp.Content.ReadFromJsonAsync<ErrorDto>();
            Assert.Equal("base-no-arranco", error?.Codigo);
            Assert.Equal(motivo, error?.Mensaje);
        }
        finally
        {
            await sinBase.StopAsync();
        }
    }

    [Fact]
    public async Task El_programa_de_verdad_contesta_el_aviso_si_la_base_es_de_una_version_mas_nueva_y_se_cierra_con_la_entrada()
    {
        var baseRuta = Path.Combine(_carpeta, "pos.db");
        await BasePlantilla.CopiarAAsync(baseRuta);
        await using (var con = new SqliteConnection($"Data Source={baseRuta};Pooling=False"))
        {
            await con.OpenAsync();
            await using var cmd = con.CreateCommand();
            cmd.CommandText = "INSERT INTO \"__EFMigrationsHistory\" (\"MigrationId\", \"ProductVersion\") VALUES ('29991231235959_Futura', '10.0.0')";
            await cmd.ExecuteNonQueryAsync();
        }
        SqliteConnection.ClearAllPools();

        var programa = Path.Combine(AppContext.BaseDirectory, "PapeleriaPos.Servicio.dll");
        Assert.True(File.Exists(programa), $"No existe {programa}");
        var escucha = new TcpListener(IPAddress.Loopback, 0);
        escucha.Start();
        var puerto = ((IPEndPoint)escucha.LocalEndpoint).Port;
        escucha.Stop();

        var sinConfiguracion = Path.Combine(_carpeta, "servicio.json");
        await File.WriteAllTextAsync(sinConfiguracion, "{}");
        var info = new ProcessStartInfo("dotnet")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = _carpeta,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        info.ArgumentList.Add(programa);
        foreach (var (k, v) in new[]
                 {
                     ("ASPNETCORE_ENVIRONMENT", "Production"),
                     ("DOTNET_ENVIRONMENT", "Production"),
                     ("ConnectionStrings__Pos", $"Data Source={baseRuta};Pooling=False"),
                     ("ConfiguracionDeLaPc", sinConfiguracion),
                     ("Urls", $"http://127.0.0.1:{puerto.ToString(CultureInfo.InvariantCulture)}"),
                     ("Red__Cifrado", "false"),
                     ("Prueba__DetenerAlCerrarEntrada", "true"),
                     ("Telegram__Activo", "false"),
                     ("Descubrimiento__Activo", "false"),
                     ("Red__Vigilar", "false"),
                     ("Respaldos__Activo", "false"),
                     ("Impresora__Vigilar", "false"),
                     ("Cobro__Calentar", "false"),
                     ("Eleventa__Activo", "false"),
                     ("Eleventa__Escribir", "false"),
                 })
            info.Environment[k] = v;

        using var proceso = Process.Start(info)!;
        var salida = proceso.StandardOutput.ReadToEndAsync();
        var errores = proceso.StandardError.ReadToEndAsync();
        using var cliente = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{puerto}/"), Timeout = TimeSpan.FromSeconds(2) };
        EstadoServicioDto? estado = null;
        var limite = DateTime.UtcNow.AddSeconds(30);
        while (DateTime.UtcNow < limite && !proceso.HasExited)
        {
            try
            {
                estado = await cliente.GetFromJsonAsync<EstadoServicioDto>("api/estado");
                if (estado is not null)
                    break;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                await Task.Delay(200);
            }
        }

        if (estado is null)
        {
            var err = proceso.HasExited ? await errores : "";
            var outp = proceso.HasExited ? await salida : "";
            Assert.Fail($"El servicio no contestó /api/estado (salió={proceso.HasExited}, código={(proceso.HasExited ? proceso.ExitCode : -1)}).\nSTDOUT:\n{outp}\nSTDERR:\n{err}");
        }
        Assert.NotNull(estado);
        Assert.Contains("versión más nueva", estado!.AvisoBase);
        Assert.Contains("29991231235959_Futura", estado.AvisoBase);

        proceso.StandardInput.Close();
        using var paro = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await proceso.WaitForExitAsync(paro.Token);
        Assert.True(proceso.ExitCode == 0, $"Código={proceso.ExitCode}\nSTDOUT:\n{await salida}\nSTDERR:\n{await errores}");
    }
}
