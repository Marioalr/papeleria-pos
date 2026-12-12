using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Printing;
using PapeleriaPos.Impresiones;
using PapeleriaPos.Impresiones.Windows;
using PapeleriaPos.Interfaz;

namespace PapeleriaPos.Caja;

/// <summary>
/// «Colas de esta PC» en la ventana de Windows (2026-12-09): lee las colas de esta PC como lo hacía Get-Printer (driver, puerto, «conservar»,
/// EMF o RAW, documentos impresos guardados), cambia «Conservar documentos impresos» con los derechos de la caja o, si Windows no deja, con
/// su ventana de administrador (la caja se vuelve a lanzar con <see cref="ModoConservar"/>), borra solo lo ya impreso y conservado, y guarda
/// cuáles vigila. Nunca lee ni guarda nombres de documentos: solo cuenta.
/// </summary>
/// <param name="guardar">Escribe las colas en caja.json (lo hace la ventana, que tiene la configuración); nunca en la caja de prueba.</param>
/// <param name="impresoraDeTickets">La de los tickets no se enseña: no es de inyección (como en el panel de los trámites).</param>
internal sealed class ColasDeEstaPcDeWindows(
    ColasDeEstaCaja vigiladas, AgentesDeLasColas agentes, Action<IReadOnlyList<ColaVigilada>> guardar, bool esPrueba, bool quitarImpresos,
    string? impresoraDeTickets) : IColasDeEstaPc
{
    /// <summary>Cuánto se espera al proceso elevado ya aceptado: solo cambia un atributo.</summary>
    private static readonly TimeSpan EsperaDelProceso = TimeSpan.FromSeconds(30);

    public bool EsPrueba => esPrueba;

    public bool QuitarImpresos => quitarImpresos;

    public ColasDeEstaCaja Vigiladas => vigiladas;

    /// <summary>Las colas locales de esta PC (sin las conexiones a otra PC): las únicas que acepta el lado elevado.</summary>
    public static IReadOnlyList<string> NombresLocales()
    {
        using var servidor = new LocalPrintServer();
        var nombres = new List<string>();
        foreach (var cola in servidor.GetPrintQueues([EnumeratedPrintQueueTypes.Local]))
            using (cola)
                nombres.Add(cola.FullName);
        return nombres;
    }

    /// <summary>C3: solo lo ya impreso y conservado; nunca lo que espera, se imprime o se está borrando. Lo cuenta la fila y lo borra «Borrar».</summary>
    internal static bool EsImpresoConservado(SpoolJob trabajo) =>
        trabajo.IsPrinted && !trabajo.Status.HasFlag(SpoolJobStatus.Printing) && !trabajo.IsDeleting && !trabajo.IsSpooling;

    public IReadOnlyList<ColaDeWindows> Leer()
    {
        var puertos = new PuertosDeImpresorasWindows();
        var colas = new List<ColaDeWindows>();
        IReadOnlyList<string> nombres;
        try
        {
            nombres = NombresLocales();
        }
        catch (Exception ex) when (ex is PrintSystemException or Win32Exception or InvalidOperationException)
        {
            return [];
        }
        var desde = DateTime.UtcNow - TrabajoDeLaCola.Vigencia;
        foreach (var nombre in nombres.Where(n => !string.Equals(n, impresoraDeTickets?.Trim(), StringComparison.OrdinalIgnoreCase)))
        {
            try
            {
                using var cliente = new PrintQueueClient(nombre);
                var (driver, puerto, conserva, soloRaw) = cliente.GetSpoolSettings();
                var impresos = cliente.GetJobs().Where(EsImpresoConservado).ToList();
                var (tipo, direccion) = Puerto(puertos, nombre);
                colas.Add(new ColaDeWindows(nombre, driver, puerto, tipo, direccion, conserva, soloRaw, impresos.Count,
                    impresos.Count(t => t.SubmittedUtc >= desde)));
            }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
            {
                colas.Add(new ColaDeWindows(nombre, "(no se pudo leer)", "", PuertoDeLaCola.Otro, null, false, false, 0, 0));
            }
        }
        return colas;
    }

    /// <summary>C7: el mismo lector del puerto que el estado de la red (del registro de Windows, sin administrador).</summary>
    private static (PuertoDeLaCola Tipo, string? Direccion) Puerto(PuertosDeImpresorasWindows puertos, string nombre)
    {
        try
        {
            return puertos.DeLaImpresora(nombre) is { } puerto
                ? (puerto.Tipo switch
                {
                    TipoDePuerto.TcpIp => PuertoDeLaCola.TcpIp,
                    TipoDePuerto.Wsd => PuertoDeLaCola.Wsd,
                    TipoDePuerto.Compartida => PuertoDeLaCola.Compartida,
                    TipoDePuerto.Local => PuertoDeLaCola.Local,
                    _ => PuertoDeLaCola.Otro,
                }, puerto.Tipo == TipoDePuerto.TcpIp ? puerto.Host : null)
                : (PuertoDeLaCola.Otro, null);
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return (PuertoDeLaCola.Otro, null);
        }
    }

    public string? DelAgente(string cola) => agentes.Ultimo(cola);

    public Task<ResultadoConservar> ConservarAsync(string cola, bool conservar) => Task.Run(() =>
    {
        if (!EsDeEstaPc(cola))
            return ResultadoConservar.NoEsDeEstaPc;
        try
        {
            PrintQueueClient.SetKeepPrintedJobs(cola, conservar);
            return ResultadoConservar.Quedo;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 5)
        {
            return ResultadoConservar.Denegado;
        }
        catch (Win32Exception)
        {
            return ResultadoConservar.NoSeSabe;
        }
    });

    public async Task<ResultadoConservar> ConservarComoAdministradorAsync(string cola, bool conservar, CancellationToken dejarDeEsperar)
    {
        if (!EsDeEstaPc(cola) || Environment.ProcessPath is not { } programa)
            return ResultadoConservar.NoEsDeEstaPc;
        // B2: la cola en Base64 (sin comillas, «;», «$» ni espacios) y sin intérprete: la caja misma, elevada, solo para eso.
        var inicio = new ProcessStartInfo(programa, string.Join(' ', ModoConservar.Argumentos(cola, conservar)))
        {
            UseShellExecute = true,
            Verb = "runas",
            // Como todo lo que abre la caja: en la carpeta del programa (Program Files), no en la de quien la abrió.
            WorkingDirectory = Path.GetDirectoryName(programa) ?? AppContext.BaseDirectory,
        };
        // Lanzarlo espera la ventana de Windows: fuera del hilo de la pantalla, y se puede dejar de esperar.
        var lanzado = Task.Run(() => Process.Start(inicio), CancellationToken.None);
        try
        {
            using var proceso = await lanzado.WaitAsync(dejarDeEsperar);
            if (proceso is null)
                return ResultadoConservar.NoSeSabe;
            using var tope = CancellationTokenSource.CreateLinkedTokenSource(dejarDeEsperar);
            tope.CancelAfter(EsperaDelProceso);
            await proceso.WaitForExitAsync(tope.Token);
            return proceso.ExitCode switch
            {
                ModoConservar.Quedo => ResultadoConservar.Quedo,
                ModoConservar.NoEsDeEstaPc => ResultadoConservar.NoEsDeEstaPc,
                _ => ResultadoConservar.NoSeSabe,
            };
        }
        catch (OperationCanceledException)
        {
            return ResultadoConservar.NoSeSabe;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            // ERROR_CANCELLED: se canceló la ventana (o la política la niega sin preguntar).
            return ResultadoConservar.Cancelado;
        }
        catch (Win32Exception)
        {
            return ResultadoConservar.SinPermisoDePedir;
        }
    }

    public Task<(int Borrados, int Quedaron)> BorrarImpresosAsync(string cola) => Task.Run(() =>
    {
        // Lo guardado, no lo que se está eligiendo: lo que vigila el agente ahora.
        if (TextosDeColas.SeVigila(vigiladas, cola))
            throw new InvalidOperationException(TextosDeColas.NoSeBorraVigilada(cola));
        if (!EsDeEstaPc(cola))
            return (0, 0);
        using var cliente = new PrintQueueClient(cola);
        int borrados = 0, quedaron = 0;
        foreach (var trabajo in cliente.GetJobs().Where(EsImpresoConservado))
        {
            if (cliente.DeleteJob(trabajo.JobId))
                borrados++;
            else
                quedaron++;
        }
        return (borrados, quedaron);
    });

    public async Task<IReadOnlyList<string>> GuardarAsync(IReadOnlyList<ColaVigilada> colas)
    {
        if (esPrueba)
            throw new InvalidOperationException("En la caja de prueba las colas no se cambian desde aquí.");
        guardar(colas);
        vigiladas.Poner(colas);
        return await agentes.AjustarAsync();
    }

    private static bool EsDeEstaPc(string cola)
    {
        if (AvisosDeUnaCola.EsCompartida(cola))
            return false;
        try
        {
            return NombresLocales().Contains(cola, StringComparer.Ordinal);
        }
        catch (Exception ex) when (ex is PrintSystemException or Win32Exception or InvalidOperationException)
        {
            return false;
        }
    }
}
