using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// El programa del servicio ya compilado (el que queda junto a las pruebas), en otro proceso, como lo arrancan Windows o el instalador: con su
/// base en la carpeta de la prueba, sin servicio.json de la PC, sin nada hacia afuera y solo para esta PC. Si no termina solo, se le cierra y
/// la prueba falla.
/// </summary>
internal static class ProgramaDelServicio
{
    public sealed record Corrida(int Codigo, string Salida, string Errores)
    {
        public string Todo => $"Terminó con {Codigo}.\n{Salida}\n{Errores}";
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

    /// <param name="carpeta">La de la prueba: ahí va la base (<c>pos.db</c>) y ahí corre.</param>
    /// <param name="orden">Lo que se le pasa al programa (vacío: arranca el servicio, como Windows).</param>
    public static Task<Corrida> CorrerAsync(string carpeta, string[] orden, params (string Variable, string Valor)[] ademas) =>
        CorrerAsync(carpeta, orden, null, ademas);

    /// <param name="entrada">Lo que se teclea (va a la entrada del programa, y luego se cierra); vacío, nada.</param>
    public static async Task<Corrida> CorrerAsync(string carpeta, string[] orden, string? entrada, (string Variable, string Valor)[] ademas)
    {
        var programa = Path.Combine(AppContext.BaseDirectory, "PapeleriaPos.Servicio.dll");
        Assert.True(File.Exists(programa), $"No está el programa del servicio junto a las pruebas ({programa}).");
        var sinConfiguracion = Path.Combine(carpeta, "servicio-de-la-prueba.json");
        await File.WriteAllTextAsync(sinConfiguracion, "{}");
        var info = new ProcessStartInfo(Dotnet())
        {
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = carpeta,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
        };
        info.ArgumentList.Add(programa);
        foreach (var argumento in orden)
            info.ArgumentList.Add(argumento);
        foreach (var (variable, valor) in new[]
                 {
                     ("ASPNETCORE_ENVIRONMENT", "Production"), ("DOTNET_ENVIRONMENT", "Production"),
                     ("ConnectionStrings__Pos", $"Data Source={Path.Combine(carpeta, "pos.db")}"), ("ConfiguracionDeLaPc", sinConfiguracion),
                     ("Urls", $"http://127.0.0.1:{PuertoLibre().ToString(CultureInfo.InvariantCulture)}"),
                     ("Telegram__Activo", "false"), ("Descubrimiento__Activo", "false"), ("Red__Vigilar", "false"), ("Respaldos__Activo", "false"),
                     ("Impresora__Vigilar", "false"), ("Cobro__Calentar", "false"), ("Eleventa__Activo", "false"), ("Eleventa__Escribir", "false"),
                 }.Concat(ademas))
            info.Environment[variable] = valor;
        using var proceso = Process.Start(info)!;
        if (entrada is not null)
            await proceso.StandardInput.WriteAsync(entrada);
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
            Assert.Fail($"El programa del servicio no terminó con «{string.Join(' ', orden)}».");
        }
        return new Corrida(proceso.ExitCode, await salida, await errores);
    }
}
