using System.Diagnostics;
using Microsoft.AspNetCore.Hosting.Server;
using PapeleriaPos.Interfaz;

namespace PapeleriaPos.Servicio;

/// <summary>
/// La primera conexión TLS de un programa tarda segundos en Windows (7.7 s en el CI, con la compilación corriendo a la par; luego de 0.07
/// a 0.5 s): el arranque del saludo de Kestrel, el certificado y Schannel, compilados al vuelo. Al arrancar, el servicio se conecta a su
/// propio puerto TLS con un plazo amplio (<see cref="PlazoPrimera"/>), antes de que una caja lo necesite, y anota en su registro cuánto
/// tardaron la primera y la segunda (docs/propuestas/sesion-y-tls.md, decisión 7: los plazos se fijan con lo medido en la tienda).
/// Fija su propia llave, como las cajas (<see cref="LlaveFijada"/>). Si no puede, el primer saludo de una caja tarda como antes.
/// Se apaga con «Red:CalentarElSaludo».
/// </summary>
public sealed class CalentarElSaludo(IServer servidor, IHostApplicationLifetime vida, Lazy<LlaveDelServicio> llave, ILogger<CalentarElSaludo> log)
    : BackgroundService
{
    public static readonly TimeSpan PlazoPrimera = TimeSpan.FromSeconds(60);

    /// <summary>Para las pruebas: cuánto tardaron (null: no se hicieron).</summary>
    public (TimeSpan Primera, TimeSpan Segunda)? Tardo { get; private set; }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        // Kestrel arranca al último (después de preparar la base): hasta entonces no hay puerto.
        var arranco = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using (vida.ApplicationStarted.Register(() => arranco.TrySetResult()))
        using (ct.Register(() => arranco.TrySetCanceled(ct)))
        {
            try
            {
                await arranco.Task;
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
        if (PuertoCifrado.Escuchando(servidor) is not { } puerto)
            return;
        try
        {
            var primera = await SaludarAsync(puerto, ct);
            var segunda = await SaludarAsync(puerto, ct);
            Tardo = (primera, segunda);
            log.LogInformation("La primera conexión cifrada tardó {Primera}; la segunda, {Segunda}.",
                EnvioVentasEleventa.Milisegundos(primera), EnvioVentasEleventa.Milisegundos(segunda));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Se detuvo el servicio.
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Nunca detiene al servicio: lo único que se pierde es que el primer saludo de una caja tarde de más.
            log.LogWarning(ex, "No se pudo calentar la conexión cifrada al arrancar: el primer saludo de una caja tardará un poco más.");
        }
    }

    /// <summary>Un saludo completo en una conexión nueva (el manejador es de una sola conexión) y una lectura que no dice nada.</summary>
    private async Task<TimeSpan> SaludarAsync(int puerto, CancellationToken ct)
    {
        using var manejador = new SocketsHttpHandler
        {
            UseProxy = false,
            AllowAutoRedirect = false,
            ConnectTimeout = PlazoPrimera,
            SslOptions = { RemoteCertificateValidationCallback = LlaveFijada.Revision(() => llave.Value.Publica) },
        };
        using var http = new HttpClient(manejador) { Timeout = PlazoPrimera };
        var inicio = Stopwatch.GetTimestamp();
        using var respuesta = await http.GetAsync($"https://127.0.0.1:{puerto}/api/estado", HttpCompletionOption.ResponseHeadersRead, ct);
        return Stopwatch.GetElapsedTime(inicio);
    }
}
