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
    /// <remarks>
    /// El orden no importa (revisión del #344): un Visor que se agregue después (UseWindowsService, si alguien lo pone debajo de esto, lo
    /// vuelve a agregar: el de aquí ya no lo reconoce como suyo) no llega suelto a la fábrica de registros, y tampoco repetido: si ya está
    /// el envuelto, ese se queda fuera (con los dos, cada aviso se escribiría dos veces en el Visor). Fuera de un servicio de Windows,
    /// UseWindowsService no agrega nada: una prueba con el arranque de verdad no vería ese cambio de orden, y por eso se resuelve aquí y no
    /// solo con una prueba.
    /// </remarks>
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
        for (var i = servicios.Count - 1; i >= 0; i--)
        {
            if (servicios[i].ServiceType != typeof(ILoggerFactory) || servicios[i].ImplementationType != typeof(LoggerFactory))
                continue;
            // La misma fábrica que arma AddLogging, con los mismos proveedores, solo que el Visor llega una vez y envuelto.
            servicios[i] = ServiceDescriptor.Singleton<ILoggerFactory>(proveedor => new LoggerFactory(
                UnSoloVisor(proveedor.GetServices<ILoggerProvider>(), suelto => new VisorSinFallas(suelto, falla => AnotarEnArchivos(proveedor, falla))),
                proveedor.GetRequiredService<IOptionsMonitor<LoggerFilterOptions>>(),
                proveedor.GetService<IOptions<LoggerFactoryOptions>>(),
                proveedor.GetService<IExternalScopeProvider>()));
            break;
        }
        var delVisor = typeof(EventLogLoggerProvider).FullName;
        servicios.PostConfigure<LoggerFilterOptions>(opciones =>
        {
            foreach (var regla in opciones.Rules.Where(r => r.ProviderName == delVisor).ToList())
                opciones.Rules.Add(new LoggerFilterRule(typeof(VisorSinFallas).FullName, regla.CategoryName, regla.LogLevel, regla.Filter));
        });
    }

    // Los proveedores para la fábrica de registros, con el Visor una sola vez y envuelto. Uno suelto se envuelve, salvo que ya esté el
    // envuelto: entonces se queda fuera (con los dos, cada aviso se escribiría dos veces en el Visor). El que se queda fuera lo desecha el
    // contenedor, como a todos.
    private static List<ILoggerProvider> UnSoloVisor(IEnumerable<ILoggerProvider> proveedores, Func<ILoggerProvider, ILoggerProvider> envolver)
    {
        var todos = proveedores.ToList();
        var hayVisor = todos.Any(p => p is VisorSinFallas);
        var quedan = new List<ILoggerProvider>(todos.Count);
        foreach (var p in todos)
        {
            if (p.GetType() != typeof(EventLogLoggerProvider))
            {
                quedan.Add(p);
            }
            else if (!hayVisor)
            {
                quedan.Add(envolver(p));
                hayVisor = true;
            }
        }
        return quedan;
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
