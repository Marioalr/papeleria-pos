using Microsoft.Extensions.Hosting.WindowsServices;

namespace PapeleriaPos.Servicio;

/// <summary>
/// El servicio no se muere callado (auditoría 2, A3-03). Si un trabajo de fondo (los respaldos, el puente con eleventa, la subida al
/// central…) truena con un error que nadie atrapó, .NET detiene el servicio entero y el programa terminaba con 0: para Windows era
/// «se detuvo», no «falló», y no lo volvía a arrancar. Las cajas pasaban a vender sin conexión y el celular dejaba de cobrar hasta que
/// alguien reiniciara la PC.
/// <para>
/// Al empezar a detenerse se mira si fue por eso: un trabajo de fondo que ya terminó con error en ese momento. Una detención que pide
/// Windows (o la de la prueba) no lo es, aunque al detenerse algún trabajo truene. Si fue por eso, el programa sale con 1:
/// <list type="bullet">
/// <item>como servicio de Windows, igual que al restaurar un respaldo (<see cref="ReinicioComoServicioDeWindows.AlDetenerse"/>): sale
/// antes de decirle a Windows que se detuvo, y Windows lo vuelve a arrancar con sus acciones de recuperación. Además, el código de salida
/// del servicio queda en 1: con «las detenciones con errores» marcadas (<c>sc.exe failureflag</c>, instalar-servicio.ps1), también
/// cuenta como falla si Windows alcanza a darlo por detenido;</item>
/// <item>en la consola (y el central, que en Linux reinicia systemd), el programa regresa 1 (<see cref="Codigo"/>).</item>
/// </list>
/// </para>
/// <para>
/// Y no se reinicia callado (revisión del #356, C3): en la caja principal lo anota junto a la base, y el arranque siguiente lo dice en el «!»
/// de las cajas (<see cref="AvisoDeTrabajoCaido"/>): qué trabajo, cuándo y cuántas veces hoy.
/// </para>
/// </summary>
public sealed class TrabajosDeFondoCaidos
{
    private readonly IServiceProvider _servicios;
    private readonly ILogger _log;
    private volatile string? _cual;

    private TrabajosDeFondoCaidos(IServiceProvider servicios, ILogger log)
    {
        _servicios = servicios;
        _log = log;
    }

    /// <summary>Lo deja vigilando, antes de arrancar: lo que haya pasado se mira al empezar a detenerse.</summary>
    public static TrabajosDeFondoCaidos Vigilar(IHost host)
    {
        var vida = host.Services.GetRequiredService<IHostApplicationLifetime>();
        var caidos = new TrabajosDeFondoCaidos(host.Services, host.Services.GetRequiredService<ILoggerFactory>().CreateLogger<TrabajosDeFondoCaidos>());
        vida.ApplicationStopping.Register(caidos.AlEmpezarADetenerse);
        return caidos;
    }

    /// <summary>El trabajo de fondo que tronó y detuvo el servicio; vacío si se detuvo porque se lo pidieron.</summary>
    public string? Cual => _cual;

    /// <summary>Lo que regresa el programa: 1 si un trabajo de fondo tronó y detuvo el servicio, 0 si no.</summary>
    public int Codigo => _cual is null ? 0 : 1;

    private void AlEmpezarADetenerse()
    {
        try
        {
            // Los mismos que arrancó el host (son únicos): el que tronó ya terminó con error justo antes de que el host pidiera detenerse.
            var caido = _servicios.GetServices<IHostedService>().OfType<BackgroundService>().FirstOrDefault(t => t.ExecuteTask is { IsFaulted: true });
            if (caido is null)
                return;
            _cual = caido.GetType().Name;
            _log.LogCritical(caido.ExecuteTask!.Exception?.GetBaseException(),
                "El trabajo de fondo {Trabajo} tronó y detuvo el servicio: sale con 1 para que se vuelva a arrancar (Windows, con sus acciones de "
                + "recuperación).", _cual);
            if (OperatingSystem.IsWindows() && _servicios.GetService<IHostLifetime>() is WindowsServiceLifetime windows)
                windows.ExitCode = 1;
            // Para que el arranque siguiente lo diga en las cajas: qué trabajo, cuándo y cuántas veces hoy (revisión del #356, C3).
            _servicios.GetService<AvisoDeTrabajoCaido>()?.Anotar(_cual, caido.ExecuteTask.Exception?.GetBaseException());
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Mirarlo no debe impedir que se detenga: sale como siempre.
            _log.LogWarning(ex, "No se pudo revisar si un trabajo de fondo detuvo el servicio.");
        }
    }
}
