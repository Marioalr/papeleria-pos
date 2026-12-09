using System.Security.Cryptography;
using System.Text;
using System.Threading.Channels;
using PapeleriaPos.Impresiones.Contratos;
using PapeleriaPos.Impresiones.Medicion;

namespace PapeleriaPos.Impresiones.Windows;

/// <summary>
/// Vigila una cola de impresión de esta PC (la de una WF-6590 o la L5590) y manda cada trabajo impreso, medido, a la caja principal. Es
/// el monitor de Control Print (PrintMonitor) sin su base propia: solo observa, nunca pausa ni altera la impresión, y solo quita de la
/// cola lo que Windows ya imprimió y ya quedó guardado para mandarse. Una caja con varias colas tiene un agente por cola (2026-11-03,
/// <see cref="ColasDeLaCaja"/>).
/// <para>
/// Lo que ya había salido cuando el agente lo vio por primera vez (se imprimió con la caja cerrada) va con la hora en que entró a la cola, y
/// lo de más de un día no se sube y se quita igual (<see cref="TrabajoDeLaCola"/>, 2026-11-09).
/// </para>
/// </summary>
/// <param name="mandar">Guarda el trabajo para subirlo (la bandeja de la caja); si falla, se reintenta en la siguiente revisión.</param>
/// <param name="tramites">
/// Lo que esta caja mandó a imprimir desde el panel de sus trámites (2026-10-31): esos trabajos van marcados como del trámite y sin
/// miniatura. Sin él, todos van como impresiones.
/// </param>
/// <param name="impresora">
/// El número de la impresora de esta cola en la sucursal (caja.json, <c>ColasImpresion</c>): va en cada trabajo. Vacío: la primera.
/// </param>
public sealed class AgenteImpresion(string cola, Func<TrabajoMedidoDto, Task> mandar, bool quitarImpresos = true, TrabajosDeTramites? tramites = null,
    int? impresora = null)
    : IAsyncDisposable
{
    /// <summary>Margen antes de quitar de la cola un trabajo que terminó con error (por si se quiere reiniciar).</summary>
    public static readonly TimeSpan MargenError = TimeSpan.FromMinutes(2);

    private readonly AnalysisOptions _opciones = new();
    private readonly Channel<bool> _senales = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });
    private readonly CancellationTokenSource _alto = new();
    private readonly HashSet<(int Id, DateTime Enviado)> _mandados = [];
    /// <summary>Lo que el agente vio en la cola antes de que saliera: sale con la hora en que lo vio salir.</summary>
    private readonly HashSet<(int Id, DateTime Enviado)> _pendientes = [];
    private readonly Dictionary<(int Id, DateTime Enviado), DateTime> _conErrorDesde = [];
    private PrintQueueClient? _cliente;
    private PrinterChangeWatcher? _vigia;
    private PrintTicketReader? _tickets;
    private bool _conserva;
    private volatile bool _reconectar;
    private Task? _trabajo;

    /// <summary>Avisos para el registro (cola no encontrada, no conserva documentos…).</summary>
    public event Action<string>? Aviso;

    public string Cola => cola;

    /// <summary>El número de la impresora de esta cola (vacío: la primera de la sucursal).</summary>
    public int? Impresora => impresora;

    public void Iniciar() => _trabajo ??= Task.Run(CorrerAsync);

    private void Revisar() => _senales.Writer.TryWrite(true);

    private async Task CorrerAsync()
    {
        var ct = _alto.Token;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                Conectar();
                await ConciliarAsync();
                while (!ct.IsCancellationRequested)
                {
                    // Revisión de respaldo: cada minuto (por si se pierde una notificación o falló un envío).
                    using var espera = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    espera.CancelAfter(TimeSpan.FromMinutes(1));
                    try
                    {
                        await _senales.Reader.ReadAsync(espera.Token);
                    }
                    catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                    {
                    }
                    // Pequeña espera para juntar las ráfagas de cambios de un mismo trabajo.
                    await Task.Delay(300, ct);
                    await ConciliarAsync();
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                Aviso?.Invoke($"La vigilancia de «{cola}» se detuvo ({ex.Message}); se reintenta en 15 s.");
                Desconectar();
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(15), ct);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }
        Desconectar();
    }

    private void Conectar()
    {
        if (_vigia is not null)
            return;
        _cliente = new PrintQueueClient(cola);
        var (driver, puerto, conserva, soloRaw) = _cliente.GetSpoolSettings();
        _conserva = conserva;
        foreach (var aviso in AvisosDeLaCola(cola, conserva, soloRaw))
            Aviso?.Invoke(aviso);
        _tickets = new PrintTicketReader(cola);
        _vigia = new PrinterChangeWatcher(cola, Revisar, _ =>
        {
            _reconectar = true;
            Revisar();
        });
        Aviso?.Invoke($"Vigilando «{cola}» (driver {driver}, puerto {puerto}, conserva impresos: {(conserva ? "sí" : "no")}, EMF: {(soloRaw ? "no" : "sí")}).");
    }

    /// <summary>
    /// Lo que le falta a la cola para medir la tinta (docs/pruebas-en-tienda.md, «Control Print en la caja 2»): conservar los
    /// documentos impresos, guardar los trabajos en EMF (no solo en RAW) y ser de esta PC (no la compartida desde otra). Sin eso, el
    /// costo se estima por páginas. Va al registro de la caja al empezar a vigilarla.
    /// </summary>
    public static IReadOnlyList<string> AvisosDeLaCola(string cola, bool conserva, bool soloRaw)
    {
        var avisos = new List<string>();
        if (!conserva)
            avisos.Add($"La cola «{cola}» no conserva los documentos impresos: el costo se estimará por páginas.");
        if (soloRaw)
            avisos.Add($"La cola «{cola}» tiene apagadas las «Características de impresión avanzadas» (Propiedades de la impresora → Opciones " +
                "avanzadas): Windows guarda los trabajos en RAW y la tinta no se puede medir; el costo se estimará por páginas.");
        if (cola.StartsWith(@"\\", StringComparison.Ordinal))
            avisos.Add($"«{cola}» es una impresora compartida desde otra PC: el agente necesita una cola de esta PC con su puerto TCP/IP a la " +
                "impresora; con la compartida, la tinta no se puede medir.");
        return avisos;
    }

    private void Desconectar()
    {
        _vigia?.Dispose();
        _vigia = null;
        _tickets?.Dispose();
        _tickets = null;
        _cliente?.Dispose();
        _cliente = null;
    }

    private async Task ConciliarAsync()
    {
        if (_reconectar)
        {
            _reconectar = false;
            Desconectar();
        }
        if (_cliente is null)
            Conectar();
        var vistos = new HashSet<(int, DateTime)>();
        foreach (var job in _cliente!.GetJobs())
        {
            var clave = (job.JobId, job.SubmittedUtc);
            vistos.Add(clave);
            var impreso = job.Status.HasFlag(SpoolJobStatus.Printed) && !job.Status.HasFlag(SpoolJobStatus.Printing);
            var conError = _conserva && TerminoConError(job);
            var salio = impreso || conError;
            if (!salio)
                _pendientes.Add(clave);

            // El contenido se lee cuando Windows ya lo imprimió (antes los datos están incompletos). Sin "conservar
            // impresos" ya no habrá datos después, así que se estima por páginas en cuanto termina de encolarse.
            if (!_mandados.Contains(clave) && !job.IsSpooling && !job.IsDeleting && (!_conserva || salio))
            {
                // Lo que ya había salido sin que el agente lo viera en la cola se imprimió con la caja cerrada: con la hora en que entró
                // a la cola, y lo de más de un día no se sube (se cuenta como mandado para quitarlo igual).
                var decision = TrabajoDeLaCola.Decidir(job.SubmittedUtc, DateTime.UtcNow, salioSinVerlo: salio && !_pendientes.Contains(clave));
                if (decision.Subir)
                {
                    var medido = Medir(job, leerContenido: _conserva);
                    await mandar(Trabajo(job, medido, conError, decision.ImpresoUtc));
                }
                else
                    Aviso?.Invoke(TrabajoDeLaCola.NoSeSube(cola, job.JobId, job.SubmittedUtc, Math.Max(job.TotalPages, job.PagesPrinted),
                        seQuita: quitarImpresos && _conserva));
                _mandados.Add(clave);
            }

            var quitable = impreso;
            if (conError)
            {
                if (!_conErrorDesde.TryGetValue(clave, out var desde))
                    _conErrorDesde[clave] = desde = DateTime.UtcNow;
                quitable = DateTime.UtcNow - desde >= MargenError;
            }
            if (quitable && quitarImpresos && _conserva && _mandados.Contains(clave) && _cliente.DeleteJob(job.JobId))
                _conErrorDesde.Remove(clave);
        }
        _mandados.RemoveWhere(c => !vistos.Contains(c));
        _pendientes.RemoveWhere(c => !vistos.Contains(c));
        foreach (var c in _conErrorDesde.Keys.Where(c => !vistos.Contains(c)).ToList())
            _conErrorDesde.Remove(c);
    }

    /// <summary>Windows ya no lo manda pero la impresora reportó un problema (atasco, cancelación en el panel).</summary>
    private static bool TerminoConError(SpoolJob j) =>
        j.Status.HasFlag(SpoolJobStatus.Complete) && j.Status.HasFlag(SpoolJobStatus.Error) &&
        !j.Status.HasFlag(SpoolJobStatus.Printing) && !j.Status.HasFlag(SpoolJobStatus.Printed) && !j.IsDeleting;

    private JobAnalysis Medir(SpoolJob job, bool leerContenido)
    {
        var ajustes = _tickets!.Read(job.DevMode);
        var paginas = DevModeDelDriver.PaginasDelDocumento(job.TotalPages, job.PagesPrinted, ajustes.PosterSheets);
        if (!leerContenido)
            return JobAnalyzer.Estimate(ajustes, paginas, _opciones, "La cola no conserva documentos impresos: costo estimado por páginas.");
        try
        {
            using var datos = _cliente!.OpenJobData(job.JobId);
            return JobAnalyzer.Analyze(datos, ajustes, paginas, _opciones, _tickets.Read);
        }
        catch (Exception ex)
        {
            return JobAnalyzer.Estimate(ajustes, paginas, _opciones, $"No se pudo leer el contenido ({ex.GetType().Name}).");
        }
    }

    /// <summary>
    /// Lo que se manda de un trabajo. El de un trámite que esta caja mandó desde su panel (<see cref="TrabajosDeTramites"/>, por el nombre
    /// exacto y la hora en que entró a la cola; 2026-10-31) va marcado y sin su miniatura: sería el documento de un cliente, y sin conexión
    /// se quedaría en la bandeja de la caja hasta subir. Uno que solo se llame parecido es una impresión como cualquiera; si se llama
    /// exactamente como uno de un trámite (<see cref="TrabajoDeTramite.SeLlamaComoUnTramite"/>), también, pero sin su miniatura (segunda
    /// revisión: la marca se pudo perder). <paramref name="impresoUtc"/>: la de <see cref="TrabajoDeLaCola.Decidir"/>.
    /// </summary>
    private TrabajoMedidoDto Trabajo(SpoolJob job, JobAnalysis a, bool conError, DateTime impresoUtc)
    {
        var s = a.Settings;
        var tramite = tramites?.De(job.Document, job.SubmittedUtc);
        var miniatura = a.Thumbnail is { } png && tramite is null && !TrabajoDeTramite.SeLlamaComoUnTramite(job.Document) ? Convert.ToBase64String(png) : null;
        return new TrabajoMedidoDto(
            IdFijo(Environment.MachineName, cola, job.JobId, job.SubmittedUtc), Guid.Empty, null, Environment.MachineName, cola, job.JobId,
            job.Document, job.UserName, impresoUtc, conError ? EstadoTrabajo.TerminoConError : EstadoTrabajo.Impreso,
            new AjustesTrabajoDto(s.Quality, s.MediaType, s.MediaSizeName, s.MediaWidthMm, s.MediaHeightMm, s.Color, s.Duplex, s.Copies,
                s.PagesPerSheet, s.FromPrintTicket, s.PosterSheets),
            a.Pages.Select(p => new CoberturaPaginaDto(p.C, p.M, p.Y, p.K, p.Gray, p.AreaSqIn, p.HasColor, Hojas: CoberturaPaginaDto.HojasDe(p.Sheets)))
                .ToList(),
            a.Level == AnalysisLevel.Measured,
            conError ? "Terminó con error en la impresora (atasco o cancelación)." : a.Note,
            miniatura, job.SubmittedUtc, tramite, impresora);
    }

    /// <summary>El mismo trabajo siempre tiene el mismo ID: si se manda otra vez (la caja se reinició), no se duplica.</summary>
    public static Guid IdFijo(string pc, string cola, int jobId, DateTime enviadoUtc) =>
        new(SHA256.HashData(Encoding.UTF8.GetBytes($"{pc}|{cola}|{jobId}|{enviadoUtc:O}")).AsSpan(0, 16));

    public async ValueTask DisposeAsync()
    {
        _alto.Cancel();
        _senales.Writer.TryComplete();
        if (_trabajo is not null)
        {
            try
            {
                await _trabajo.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
        }
        Desconectar();
        _alto.Dispose();
    }
}
