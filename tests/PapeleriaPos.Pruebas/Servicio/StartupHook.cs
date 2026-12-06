using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// Para <see cref="TrabajosDeFondoCaidosTests"/> (auditoría 2, A3-03): le agrega al programa del servicio de verdad un trabajo de fondo que
/// truena, sin tocar el programa. Solo se carga cuando la prueba arranca el servicio con <c>DOTNET_STARTUP_HOOKS</c> apuntando a este
/// ensamblado (.NET llama a <see cref="Initialize"/> antes de Main); en las demás pruebas no hace nada. Al armarse el host (el aviso
/// «HostBuilding» que da .NET, el mismo que usan las pruebas de la API), agrega <see cref="TrabajosDeFondoCaidosTests.TruenaAlArrancar"/>.
/// </summary>
internal static class StartupHook
{
    public static void Initialize() => DiagnosticListener.AllListeners.Subscribe(new AlArmarElHost());

    private sealed class AlArmarElHost : IObserver<DiagnosticListener>, IObserver<KeyValuePair<string, object?>>
    {
        public void OnNext(DiagnosticListener value)
        {
            if (value.Name == "Microsoft.Extensions.Hosting")
                value.Subscribe(this);
        }

        public void OnNext(KeyValuePair<string, object?> value)
        {
            // Lo que manda .NET al armar el host del programa (también con WebApplication): su IHostBuilder.
            if (value is { Key: "HostBuilding", Value: IHostBuilder builder })
                builder.ConfigureServices(s => s.AddHostedService<TrabajosDeFondoCaidosTests.TruenaAlArrancar>());
        }

        public void OnCompleted()
        {
        }

        public void OnError(Exception error)
        {
        }
    }
}
