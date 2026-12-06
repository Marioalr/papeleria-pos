using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using PapeleriaPos.Servicio;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// Auditoría 2, A3-03: un trabajo de fondo que truena detenía el servicio entero y el programa salía con 0. Como servicio de Windows eso es
/// «se detuvo», no «falló», y Windows no lo volvía a arrancar. Ahora sale con 1 (y, como servicio de Windows, igual que al restaurar).
/// </summary>
public sealed class TrabajosDeFondoCaidosTests : IDisposable
{
    private readonly string _carpeta = Directory.CreateTempSubdirectory("pos-trabajos-caidos-").FullName;

    public void Dispose() => ArchivosDePrueba.BorrarCarpeta(_carpeta);

    /// <summary>Un trabajo de fondo con un error que nadie atrapa, poco después de arrancar.</summary>
    internal sealed class TruenaAlArrancar : BackgroundService
    {
        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(300), stoppingToken);
            throw new InvalidOperationException("Un error que nadie atrapa (prueba).");
        }
    }

    /// <summary>Un trabajo de fondo que solo truena cuando ya le pidieron detenerse.</summary>
    private sealed class TruenaAlDetenerse : BackgroundService
    {
        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            try
            {
                await Task.Delay(Timeout.Infinite, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                throw new ObjectDisposedException("algo", "Truena al detenerse (prueba).");
            }
        }
    }

    private sealed class Tranquilo : BackgroundService
    {
        protected override Task ExecuteAsync(CancellationToken stoppingToken) => Task.Delay(Timeout.Infinite, stoppingToken);
    }

    private static IHost Host<T>() where T : class, IHostedService
    {
        var builder = Microsoft.Extensions.Hosting.Host.CreateApplicationBuilder();
        builder.Logging.ClearProviders();
        builder.Services.AddHostedService<Tranquilo>();
        builder.Services.AddHostedService<T>();
        return builder.Build();
    }

    [Fact]
    public async Task Si_un_trabajo_de_fondo_truena_el_servicio_se_detiene_y_sale_con_1_diciendo_cual()
    {
        using var host = Host<TruenaAlArrancar>();
        var caidos = TrabajosDeFondoCaidos.Vigilar(host);

        await host.RunAsync().WaitAsync(TimeSpan.FromSeconds(30));

        Assert.Equal(1, caidos.Codigo);
        Assert.Equal(nameof(TruenaAlArrancar), caidos.Cual);
    }

    [Fact]
    public async Task Si_lo_detienen_sale_con_0_aunque_un_trabajo_truene_al_detenerse()
    {
        using var host = Host<TruenaAlDetenerse>();
        var caidos = TrabajosDeFondoCaidos.Vigilar(host);
        await host.StartAsync();

        await host.StopAsync();

        Assert.Equal(0, caidos.Codigo);
        Assert.Null(caidos.Cual);
    }

    // ── Con el programa de verdad ──

    /// <summary>
    /// Lo que depende de Program.cs, con el programa del servicio de verdad en otro proceso: se le agrega un trabajo de fondo que truena
    /// (<see cref="global::StartupHook"/>, sin tocar el programa) y el proceso termina con 1. Antes terminaba con 0.
    /// </summary>
    [Fact]
    public async Task El_programa_de_verdad_sale_con_1_si_un_trabajo_de_fondo_truena()
    {
        var corrida = await ProgramaDelServicioAsync(("DOTNET_STARTUP_HOOKS", typeof(global::StartupHook).Assembly.Location));

        Assert.True(corrida.Codigo == 1, corrida.Todo);
        Assert.Contains(nameof(TruenaAlArrancar), corrida.Todo + LoQueDijoElRegistro());
    }

    private sealed record Corrida(int Codigo, string Salida, string Errores)
    {
        public string Todo => $"Terminó con {Codigo}.\n{Salida}\n{Errores}";
    }

    private string LoQueDijoElRegistro()
    {
        var registros = Path.Combine(_carpeta, "registros");
        return Directory.Exists(registros)
            ? string.Join("\n", Directory.EnumerateFiles(registros, "*.log").Select(archivo =>
            {
                using var leer = new FileStream(archivo, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                return new StreamReader(leer).ReadToEnd();
            }))
            : "";
    }

    /// <summary>El <c>dotnet</c> con que corren estas pruebas: con ese mismo se corre el programa del servicio.</summary>
    private static string Dotnet() =>
        Environment.ProcessPath is { } proceso && Path.GetFileNameWithoutExtension(proceso).Equals("dotnet", StringComparison.OrdinalIgnoreCase) ? proceso
        : Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") is { Length: > 0 } anfitrion && File.Exists(anfitrion) ? anfitrion
        : "dotnet";

    private static int PuertoLibre()
    {
        var escucha = new TcpListener(IPAddress.Loopback, 0);
        escucha.Start();
        try
        {
            return ((IPEndPoint)escucha.LocalEndpoint).Port;
        }
        finally
        {
            escucha.Stop();
        }
    }

    /// <summary>
    /// El programa del servicio ya compilado (el que queda junto a las pruebas), sin orden, como lo arranca Windows: con su base en la
    /// carpeta de la prueba, sin nada hacia afuera y solo para esta PC. Si no termina solo, se le cierra y la prueba falla.
    /// </summary>
    private async Task<Corrida> ProgramaDelServicioAsync(params (string Variable, string Valor)[] ademas)
    {
        var programa = Path.Combine(AppContext.BaseDirectory, "PapeleriaPos.Servicio.dll");
        Assert.True(File.Exists(programa), $"No está el programa del servicio junto a las pruebas ({programa}).");
        var sinConfiguracion = Path.Combine(_carpeta, "servicio-de-la-prueba.json");
        await File.WriteAllTextAsync(sinConfiguracion, "{}");
        var info = new ProcessStartInfo(Dotnet())
        {
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = _carpeta,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
        };
        info.ArgumentList.Add(programa);
        foreach (var (variable, valor) in new[]
                 {
                     ("ASPNETCORE_ENVIRONMENT", "Production"), ("DOTNET_ENVIRONMENT", "Production"),
                     ("ConnectionStrings__Pos", $"Data Source={Path.Combine(_carpeta, "pos.db")}"), ("ConfiguracionDeLaPc", sinConfiguracion),
                     ("Urls", $"http://127.0.0.1:{PuertoLibre().ToString(CultureInfo.InvariantCulture)}"),
                     ("Telegram__Activo", "false"), ("Descubrimiento__Activo", "false"), ("Red__Vigilar", "false"), ("Respaldos__Activo", "false"),
                     ("Impresora__Vigilar", "false"), ("Cobro__Calentar", "false"), ("Eleventa__Activo", "false"), ("Eleventa__Escribir", "false"),
                 }.Concat(ademas))
            info.Environment[variable] = valor;
        using var proceso = Process.Start(info)!;
        proceso.StandardInput.Close();
        var (salida, errores) = (proceso.StandardOutput.ReadToEndAsync(), proceso.StandardError.ReadToEndAsync());
        using var limite = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        try
        {
            await proceso.WaitForExitAsync(limite.Token);
        }
        catch (OperationCanceledException)
        {
            proceso.Kill(entireProcessTree: true);
            Assert.Fail("El programa del servicio no terminó: el trabajo que truena no lo detuvo.");
        }
        return new Corrida(proceso.ExitCode, await salida, await errores);
    }
}
