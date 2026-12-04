using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging.EventLog;
using Microsoft.Extensions.Options;

namespace PapeleriaPos.Servicio;

/// <summary>
/// El Visor de eventos de Windows nunca tumba lo que se estaba registrando. Microsoft.Extensions.Logging le devuelve a quien registra, como
/// excepción, lo que falló al escribir en cualquiera de sus proveedores. En el CI (la prueba de la migración con actualizar.ps1, 2026-12-04)
/// el primer aviso del servicio recién instalado no se pudo escribir en el Visor («Cannot open log for source 'PapeleriaPos.Servicio'…
/// Access is denied»), y la excepción salió en medio de la primera migración de la base nueva, que falló: Windows lo volvió a arrancar y se
/// recuperó solo, pero dejó migracion-cortada junto a la base. Igual con el Visor lleno o sin permiso en cualquier aviso: una venta, un
/// envío a eleventa. Con esto, lo que no se puede escribir en el Visor solo falta en el Visor: el registro en archivos
/// (<see cref="RegistroDelServicio"/>) lo tiene, y ahí se anota, una vez por arranque, que el Visor no se pudo escribir.
/// </summary>
/// <remarks>
/// Lleva el alias del proveedor del Visor («EventLog»): los filtros de la configuración (<c>Logging:EventLog</c>) le llegan igual. Los que se
/// le pusieron por su tipo los copia <see cref="Envolver"/>.
/// </remarks>
[ProviderAlias("EventLog")]
internal sealed class VisorSinFallas(ILoggerProvider visor, Action<Exception> alFallar) : ILoggerProvider, ISupportExternalScope
{
    private int _anotado;

    /// <summary>
    /// Pone este en lugar del proveedor del Visor (el que agregan en Windows el arranque de ASP.NET Core y UseWindowsService), con sus
    /// mismos filtros: los que tenía por su tipo (el de «solo avisos y errores» de ASP.NET Core) se copian a este tipo. Sin el Visor (fuera
    /// de Windows) no hace nada. <paramref name="otroVisor"/> es para las pruebas: el proveedor que se envuelve, en lugar del del Visor.
    /// </summary>
    public static void Envolver(IServiceCollection servicios, Func<IServiceProvider, ILoggerProvider>? otroVisor = null)
    {
        var envolvio = false;
        for (var i = 0; i < servicios.Count; i++)
        {
            if (servicios[i].ServiceType != typeof(ILoggerProvider) || servicios[i].ImplementationType != typeof(EventLogLoggerProvider))
                continue;
            servicios[i] = ServiceDescriptor.Singleton<ILoggerProvider>(proveedor => new VisorSinFallas(
                otroVisor?.Invoke(proveedor) ?? DelVisor(proveedor), falla => AnotarEnArchivos(proveedor, falla)));
            envolvio = true;
        }
        if (!envolvio)
            return;
        var delVisor = typeof(EventLogLoggerProvider).FullName;
        servicios.PostConfigure<LoggerFilterOptions>(opciones =>
        {
            foreach (var regla in opciones.Rules.Where(r => r.ProviderName == delVisor).ToList())
                opciones.Rules.Add(new LoggerFilterRule(typeof(VisorSinFallas).FullName, regla.CategoryName, regla.LogLevel, regla.Filter));
        });
    }

    private static ILoggerProvider DelVisor(IServiceProvider proveedor) =>
        OperatingSystem.IsWindows()
            ? new EventLogLoggerProvider(proveedor.GetRequiredService<IOptions<EventLogSettings>>())
            : NullLoggerProvider.Instance;

    // Directo al registro en archivos, sin pasar por la fábrica de registros (que volvería a intentar el Visor). Si no está (apagado en la
    // configuración) o tampoco se puede, no se anota en ningún lado: nunca truena.
    private static void AnotarEnArchivos(IServiceProvider proveedor, Exception falla)
    {
        try
        {
            if (proveedor.GetServices<ILoggerProvider>().OfType<RegistroDelServicio>().FirstOrDefault() is { } archivos)
                archivos.CreateLogger(typeof(VisorSinFallas).FullName!).LogWarning(falla, "No se pudo escribir en el Visor de eventos de Windows: lo "
                    + "que iba ahí sigue en este registro, y el servicio sigue igual. (Se dice una vez por arranque.)");
        }
        catch (Exception)
        {
        }
    }

    private void Fallo(Exception falla)
    {
        if (Interlocked.Exchange(ref _anotado, 1) != 0)
            return;
        try
        {
            alFallar(falla);
        }
        catch (Exception)
        {
        }
    }

    public ILogger CreateLogger(string categoryName)
    {
        try
        {
            return new Registrador(visor.CreateLogger(categoryName), this);
        }
        catch (Exception ex)
        {
            Fallo(ex);
            return NullLogger.Instance;
        }
    }

    public void SetScopeProvider(IExternalScopeProvider scopeProvider)
    {
        if (visor is not ISupportExternalScope conAmbitos)
            return;
        try
        {
            conAmbitos.SetScopeProvider(scopeProvider);
        }
        catch (Exception ex)
        {
            Fallo(ex);
        }
    }

    public void Dispose()
    {
        try
        {
            visor.Dispose();
        }
        catch (Exception)
        {
        }
    }

    private sealed class Registrador(ILogger visor, VisorSinFallas dueno) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull
        {
            try
            {
                return visor.BeginScope(state);
            }
            catch (Exception ex)
            {
                dueno.Fallo(ex);
                return null;
            }
        }

        public bool IsEnabled(LogLevel logLevel)
        {
            try
            {
                return visor.IsEnabled(logLevel);
            }
            catch (Exception ex)
            {
                dueno.Fallo(ex);
                return false;
            }
        }

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            try
            {
                visor.Log(logLevel, eventId, state, exception, formatter);
            }
            catch (Exception ex)
            {
                dueno.Fallo(ex);
            }
        }
    }
}
