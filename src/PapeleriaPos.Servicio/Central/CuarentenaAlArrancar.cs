using PapeleriaPos.Datos.Central;

namespace PapeleriaPos.Servicio.Central;

/// <summary>
/// Al arrancar el central (ya actualizado), los lotes en cuarentena se vuelven a intentar antes de atender (docs/propuestas/
/// central-subida-y-cuadre.md, «Lo que aplica el central»): los que ahora conoce se aplican. Si algo falla aquí el central arranca igual:
/// lo que no se pudo sigue esperando, y la tienda lo vuelve a mandar.
/// </summary>
public sealed class CuarentenaAlArrancar(ReceptorDeLotes receptor, ILogger<CuarentenaAlArrancar> registro) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            if (await receptor.AplicarCuarentenaAsync(cancellationToken) is var resueltos and > 0)
                registro.LogInformation("Al arrancar se resolvieron {Resueltos} lotes que esperaban en cuarentena.", resueltos);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            registro.LogError(ex, "No se pudo revisar la cuarentena al arrancar: lo que esperaba sigue esperando.");
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
