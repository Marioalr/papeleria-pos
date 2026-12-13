using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using PapeleriaPos.Datos;
using PapeleriaPos.Impresiones.Datos;
using PapeleriaPos.Impresiones.Medicion;
using PapeleriaPos.Nucleo;

namespace PapeleriaPos.Impresiones.Servicio;

/// <summary>Lee la impresora por la red (SNMP y su página de estado). Se cambia en las pruebas.</summary>
public interface ILectorImpresora
{
    Task<PrinterStatus> LeerAsync(string host, CancellationToken ct);

    /// <summary>
    /// Solo el contador (con su color, B/N y serie), para leerlo seguido mientras la impresora se mueve (las tarjetas «Copias o celular»,
    /// 2026-11-08). Si el lector no lo tiene aparte, la lectura completa.
    /// </summary>
    Task<PrinterStatus> LeerContadorAsync(string host, CancellationToken ct) => LeerAsync(host, ct);
}

public sealed class LectorImpresora : ILectorImpresora
{
    public Task<PrinterStatus> LeerAsync(string host, CancellationToken ct) => new PrinterStatusReader(host).ReadAsync(ct);

    public Task<PrinterStatus> LeerContadorAsync(string host, CancellationToken ct) => new PrinterStatusReader(host).ReadCounterAsync(ct);
}

/// <summary>
/// Las impresoras de cada sucursal, vistas desde la caja principal (cada una por su cuenta desde el 2026-11-03): las lee cada pocos
/// minutos y poco después de cada impresión (los contadores se actualizan al terminar), guarda sus lecturas y verifica con el contador
/// de cada una las hojas que de verdad salieron de ella (<see cref="PageAuditor"/>): un trabajo de la L5590 nunca se cuenta con el
/// contador de una WF-6590. La verificación vive en memoria: si el servicio se reinicia a media impresión, ese lote simplemente no se
/// verifica.
/// <para>
/// Con cada lectura revisa también sus tarjetas «Copias o celular» (<see cref="TarjetasDelContador"/>, 2026-11-08): mientras haya caras
/// que acomodar (la impresora se mueve, o se acaba de registrar algo), la lee cada <see cref="AjustesDelContador.MientrasSeMueve"/> solo
/// el contador; si no, a su paso de siempre. Con Control Print en la caja principal (<paramref name="controlPrint"/>), no en las que comparte
/// con él.
/// </para>
/// </summary>
public sealed class VigilanciaImpresora(IServiceScopeFactory alcances, ILectorImpresora lector, TimeProvider reloj, ILogger<VigilanciaImpresora> log,
    ControlPrintEnElServicio? controlPrint = null)
    : BackgroundService
{
    /// <summary>Margen por si el reloj de la PC que imprimió no coincide con el de la caja principal.</summary>
    public static readonly TimeSpan MargenDeReloj = TimeSpan.FromMinutes(2);

    /// <summary>Después de una impresión se lee a los 90 s; mientras el lote no se asienta, cada 30 s.</summary>
    public static readonly TimeSpan TrasImprimir = TimeSpan.FromSeconds(90);
    public static readonly TimeSpan MientrasSeVerifica = TimeSpan.FromSeconds(30);

    /// <summary>Sin respuesta durante este tiempo (en horario de la tienda), se avisa.</summary>
    public static readonly TimeSpan SinRespuesta = TimeSpan.FromMinutes(30);

    private sealed class Estado
    {
        public readonly SemaphoreSlim Candado = new(1, 1);
        public PageAuditor Auditor = new();
        public DateTime? BaseUtc;

        /// <summary>El contador de copias del panel en la lectura base del lote (si la impresora lo da).</summary>
        public long? BaseCopias;

        /// <summary>Los trabajos que quedaron cortos y lo ya repartido del contador (A3, 2026-12-09): lo que se cuenta tarde se les acredita.</summary>
        public CortosPendientes Cortos = new();
        public DateTime SiguientePeriodica = DateTime.MinValue;
        public DateTime? SiguientePronto;

        /// <summary>La siguiente lectura de solo el contador, mientras sus tarjetas tienen caras que acomodar.</summary>
        public DateTime? SiguienteRapida;
        public DateTime? UltimaRespuesta;
        public DateTime FallandoDesde = DateTime.MaxValue;
        public string? Error;
        public string? OtraSerie;

        /// <summary>Lo que dijo del papel en su última lectura completa (2026-11-28); vacío si no lo dijo.</summary>
        public bool? SinPapel;
        public IReadOnlyList<InputTray>? Bandejas;
    }

    /// <summary>Lo de cada impresora, por su Id.</summary>
    private readonly ConcurrentDictionary<Guid, Estado> _impresoras = new();
    private readonly SemaphoreSlim _despertar = new(0, 1);

    /// <summary>La lectura que va de cada impresora: cada una por su cuenta, para que una apagada (unos 12 s sin respuesta) no atrase a las demás.</summary>
    private readonly ConcurrentDictionary<Guid, Task> _leyendo = new();
    private DateOnly? _podadoElDia;

    private DateTime Ahora => reloj.GetUtcNow().UtcDateTime;
    private Estado De(Guid impresoraId) => _impresoras.GetOrAdd(impresoraId, _ => new Estado());

    /// <summary>Por qué falló la última lectura de esa impresora (vacío si respondió o no se ha leído).</summary>
    public string? Error(Guid impresoraId) => _impresoras.TryGetValue(impresoraId, out var e) ? e.Error : null;

    /// <summary>Si en la dirección de esa impresora contesta otra serie: qué pasa y qué hacer (vacío si no, o si no se ha leído).</summary>
    public string? OtraSerie(Guid impresoraId) => _impresoras.TryGetValue(impresoraId, out var e) ? e.OtraSerie : null;

    /// <summary>
    /// Llegó un trabajo del agente: entra al lote que se verifica con el contador. La base es la última lectura tomada
    /// antes de que se mandara a la cola; sin ella (o si el trabajo se mandó antes de la base del lote abierto), el lote no
    /// se puede verificar y se descarta: con el contador se puede no ver un faltante, pero nunca inventarlo.
    /// </summary>
    public async Task TrabajoRegistradoAsync(TrabajoImpresion t, CancellationToken ct = default)
    {
        if (t.Tipo != TipoTrabajoImpresion.Impresion || t.EnviadoUtc is not { } enviado)
            return;
        using var alcance = alcances.CreateScope();
        var servicio = ImpresionesDelPos.Impresora(alcance.ServiceProvider.GetRequiredService<PosDbContext>());
        // El lote de la impresora de donde salió: cada una con su contador.
        var impresora = t.ImpresoraId is { } id ? await servicio.PorIdAsync(id, ct) : await servicio.PrimeraAsync(t.SucursalId, ct: ct);
        if (impresora is null)
            return;
        var e = De(impresora.Id);
        var antes = await servicio.AntesDeAsync(impresora, enviado - MargenDeReloj, ct);
        await e.Candado.WaitAsync(ct);
        try
        {
            // Lo que salió se resta de su charola: el aviso del papel, al momento (con el candado, como el de cada lectura).
            await PapelAsync(alcance.ServiceProvider.GetRequiredService<PosDbContext>(), impresora, e, ct);
            if (e.Auditor.IsOpen && (e.BaseUtc is not { } baseUtc || enviado - MargenDeReloj < baseUtc))
            {
                // Sin el nombre del documento: es de un cliente, y el registro sale de la tienda en la copia del piloto.
                log.LogInformation("Lote de impresión sin verificar: el trabajo {Id} se mandó antes de la lectura base.", t.Id);
                e.Auditor = new PageAuditor();
                e.Cortos.Olvidar();
                e.BaseUtc = null;
                return;
            }
            if (!e.Auditor.IsOpen)
            {
                (e.BaseUtc, e.BaseCopias) = (antes?.TomadaUtc, antes?.ContadorCopias);
                // Un lote nuevo tiene sus 90 s (revisión del #401, R3): la lectura que pidieron los cortos se olvida; lo de ellos se acredita
                // al cerrar este lote.
                if (e.Cortos.HayPendientes)
                    e.SiguientePronto = null;
            }
            // Lo que ya se repartió no vuelve a contar para el lote nuevo (A3).
            e.Auditor.JobDetected(t.Id, antes?.Contador is { } base0 ? e.Cortos.BaseMinima(base0, enviado - MargenDeReloj) : null, Ahora);
            e.Auditor.JobFinished(Ahora);
            Pronto(e, TrasImprimir);
            // Con sus tarjetas puestas, el contador de cerca: lo que se mandó se acomoda contra lo que cuenta.
            if (AjustesDelContador.De(impresora).Activas)
                Rapida(e);
        }
        finally
        {
            e.Candado.Release();
        }
    }

    /// <summary>Lee ya una impresora (botón "Leer ahora" o al cambiar cómo se lee). Devuelve el error si no respondió.</summary>
    public async Task<string?> LeerAhoraAsync(Guid impresoraId, CancellationToken ct = default)
    {
        using var alcance = alcances.CreateScope();
        var impresora = await ImpresionesDelPos.Impresora(alcance.ServiceProvider.GetRequiredService<PosDbContext>()).PorIdAsync(impresoraId, ct);
        if (impresora is null)
            return "Esa impresora no existe.";
        if (string.IsNullOrWhiteSpace(impresora.Host))
            return "Escribe la IP de la impresora.";
        await LeerAsync(impresora, ct);
        return Error(impresoraId);
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using (var alcance = alcances.CreateScope())
                {
                    var db = alcance.ServiceProvider.GetRequiredService<PosDbContext>();
                    await PodarSiTocaAsync(db, ct);
                    foreach (var impresora in await ImpresionesDelPos.Impresora(db).ConImpresoraAsync(ct))
                    {
                        var e = De(impresora.Id);
                        var completa = Ahora >= e.SiguientePeriodica || e.SiguientePronto <= Ahora;
                        if ((completa || e.SiguienteRapida <= Ahora) && (!_leyendo.TryGetValue(impresora.Id, out var va) || va.IsCompleted))
                            _leyendo[impresora.Id] = EnSuVueltaAsync(impresora, !completa, ct);
                    }
                }
                await _despertar.WaitAsync(TimeSpan.FromSeconds(5), ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                // La base ocupada o un error inesperado no detienen la vigilancia.
                log.LogError(ex, "Error al vigilar la impresora.");
                await Task.Delay(TimeSpan.FromSeconds(30), ct).ContinueWith(_ => { }, CancellationToken.None);
            }
        }
        await Task.WhenAll(_leyendo.Values).ContinueWith(_ => { }, CancellationToken.None);
    }

    /// <summary>Una vez al día: poda las lecturas de la impresora con más de <see cref="ServicioImpresora.DiasDeLecturas"/> días (A8-06).</summary>
    private async Task PodarSiTocaAsync(PosDbContext db, CancellationToken ct)
    {
        var hoy = DateOnly.FromDateTime(HoraMexico.ALocal(Ahora));
        if (_podadoElDia == hoy)
            return;
        _podadoElDia = hoy;
        try
        {
            var podadas = await ImpresionesDelPos.Impresora(db).PodarLecturasAsync(Ahora.AddDays(-ServicioImpresora.DiasDeLecturas), ct);
            if (podadas > 0)
                log.LogInformation("Se podaron {Podadas} lecturas de impresora de hace más de {Dias} días.", podadas, ServicioImpresora.DiasDeLecturas);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not OperationCanceledException)
        {
            log.LogWarning(ex, "No se pudieron podar las lecturas viejas de la impresora.");
        }
    }

    /// <summary>La lectura de una impresora en la vuelta de la vigilancia: lo que falle se registra y la vigilancia sigue.</summary>
    private async Task EnSuVueltaAsync(Impresora impresora, bool soloElContador, CancellationToken ct)
    {
        try
        {
            await LeerAsync(impresora, ct, soloElContador);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            // La base ocupada o un error inesperado no detienen la vigilancia: a la siguiente vuelta se intenta otra vez.
            log.LogError(ex, "Error al leer la impresora {Numero}.", impresora.Numero);
        }
    }

    private async Task LeerAsync(Impresora impresora, CancellationToken ct, bool soloElContador = false)
    {
        var e = De(impresora.Id);
        await e.Candado.WaitAsync(ct);
        try
        {
            e.SiguienteRapida = null;
            if (soloElContador)
            {
                await LeerElContadorAsync(impresora, e, ct);
                return;
            }
            e.SiguientePeriodica = Ahora + TimeSpan.FromMinutes(Math.Max(1, impresora.MinutosEntreLecturas));
            e.SiguientePronto = null;
            PrinterStatus lectura;
            try
            {
                lectura = await lector.LeerAsync(impresora.Host!, ct) with { TakenUtc = Ahora };
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                lectura = new PrinterStatus { TakenUtc = Ahora, Errors = [ex.Message] };
            }

            using var alcance = alcances.CreateScope();
            var db = alcance.ServiceProvider.GetRequiredService<PosDbContext>();
            var servicio = ImpresionesDelPos.Impresora(db);
            if (lectura.InkK is null && lectura.LifeCount is null)
            {
                // Lo técnico (SNMP, la página, en inglés) va al registro; en la pantalla, qué revisar.
                log.LogWarning("La impresora {Numero} no respondió en {Host}: {Detalle}", impresora.Numero, impresora.Host, string.Join("; ", lectura.Errors));
                e.OtraSerie = null;
                e.Error = $"No contesta en {impresora.Host}: revisa que esté prendida y conectada, y que su IP siga siendo esa. Se vuelve a intentar sola.";
                await SinRespuestaAsync(db, impresora, e, ct);
                // Sin respuesta, el papel se sigue calculando (sin lo que diga ella).
                (e.SinPapel, e.Bandejas) = (null, null);
                await PapelAsync(db, impresora, e, ct);
                return;
            }
            if (lectura.Serial is null && e.OtraSerie is not null)
            {
                // Sin su serie no se sabe si ya se corrigió la IP: mientras contestaba otra, tampoco se guarda.
                e.Auditor = new PageAuditor();
                e.Cortos.Olvidar();
                e.BaseUtc = null;
                return;
            }
            if (lectura.Errors.Count > 0)
                log.LogInformation("La impresora {Numero} contestó a medias: {Detalle}", impresora.Numero, string.Join("; ", lectura.Errors));
            (e.Error, e.UltimaRespuesta, e.FallandoDesde) = (null, lectura.TakenUtc, DateTime.MaxValue);
            (_, e.OtraSerie) = await servicio.GuardarLecturaAsync(impresora, lectura, ct);
            if (e.OtraSerie is not null)
            {
                // Su contador es de otra impresora: el lote abierto no se puede verificar (nunca se inventa un faltante).
                if (e.Auditor.IsOpen)
                    log.LogInformation("Lote de impresión sin verificar: en la IP de la impresora {Numero} contesta otra serie.", impresora.Numero);
                e.Auditor = new PageAuditor();
                e.Cortos.Olvidar();
                e.BaseUtc = null;
                return;
            }

            await DespuesDeLeerAsync(db, impresora, e, lectura, ct);
            (e.SinPapel, e.Bandejas) = (lectura.PaperOut, lectura.Inputs.Count > 0 ? lectura.Inputs : null);
            await PapelAsync(db, impresora, e, ct);
        }
        finally
        {
            e.Candado.Release();
        }
    }

    /// <summary>
    /// Las hojas que le quedan a cada charola y su aviso en el «!» de la caja (2026-11-28), con lo que dijo la impresora en su última lectura.
    /// Lo que falle se registra y la vigilancia sigue.
    /// </summary>
    private async Task PapelAsync(PosDbContext db, Impresora impresora, Estado e, CancellationToken ct)
    {
        try
        {
            await ImpresionesDelPos.Papel(db).RevisarAvisosAsync(impresora, e.SinPapel, e.Bandejas, ct);
            await db.SaveChangesAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            log.LogError(ex, "Error al revisar el papel de la impresora {Numero}.", impresora.Numero);
        }
    }

    /// <summary>Se anotó un llenado: su «sin papel» de la última lectura ya no vale (la siguiente lectura dirá cómo está).</summary>
    public void Llenada(Guid impresoraId)
    {
        if (_impresoras.TryGetValue(impresoraId, out var e) && e.SinPapel == true)
            e.SinPapel = false;
    }

    /// <summary>Lo que dijo del papel la impresora en su última lectura completa: si se quedó sin papel y sus bandejas (vacío si no se sabe).</summary>
    public (bool? SinPapel, IReadOnlyList<InputTray>? Bandejas) Papel(Guid impresoraId) =>
        _impresoras.TryGetValue(impresoraId, out var e) ? (e.SinPapel, e.Bandejas) : (null, null);

    /// <summary>
    /// Solo el contador, mientras sus tarjetas tienen caras que acomodar (2026-11-08). Se guarda si el contador se movió (con los niveles de
    /// la última lectura completa: esta no los lee); si no contesta, se espera a la lectura de siempre.
    /// </summary>
    private async Task LeerElContadorAsync(Impresora impresora, Estado e, CancellationToken ct)
    {
        PrinterStatus lectura;
        try
        {
            lectura = await lector.LeerContadorAsync(impresora.Host!, ct) with { TakenUtc = Ahora };
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            log.LogInformation("La impresora {Numero} no dio su contador: {Detalle}", impresora.Numero, ex.Message);
            return;
        }
        if (lectura.LifeCount is null || e.OtraSerie is not null)
            return;
        using var alcance = alcances.CreateScope();
        var db = alcance.ServiceProvider.GetRequiredService<PosDbContext>();
        var servicio = ImpresionesDelPos.Impresora(db);
        var ultima = await servicio.UltimaAsync(impresora, ct);
        if (ultima is null || ultima.Contador != lectura.LifeCount || ultima.ContadorColor != lectura.ColorCount)
        {
            lectura = lectura with
            {
                InkK = ultima?.TintaK, InkC = ultima?.TintaC, InkM = ultima?.TintaM, InkY = ultima?.TintaY, Maintenance = ultima?.Mantenimiento,
            };
            (_, e.OtraSerie) = await servicio.GuardarLecturaAsync(impresora, lectura, ct);
            if (e.OtraSerie is not null)
            {
                e.Auditor = new PageAuditor();
                e.Cortos.Olvidar();
                e.BaseUtc = null;
                return;
            }
        }
        await DespuesDeLeerAsync(db, impresora, e, lectura, ct);
    }

    /// <summary>Con una lectura de su contador: el lote que se verifica y sus tarjetas «Copias o celular».</summary>
    private async Task DespuesDeLeerAsync(PosDbContext db, Impresora impresora, Estado e, PrinterStatus lectura, CancellationToken ct)
    {
        var servicio = ImpresionesDelPos.Impresora(db);
        IReadOnlyList<CortosPendientes.Credito> creditos = [];
        e.Cortos.Vencer(Ahora);
        // Las copias del panel desde un punto (revisión del #401, R2): con el contador de copias de la impresora en las dos lecturas, lo que
        // subió; sin él en ninguna, las registradas en el POS. Si solo una lo trae (una lectura cuyas filas no cuadraron), no se sabe: no se
        // acredita nada.
        async Task<long> CopiasDesdeAsync(DateTime? desdeUtc, long? desdeCopias) => (lectura.CopyCount, desdeCopias) switch
        {
            ({ } copias, { } d) => Math.Max(0, copias - d),
            (null, null) => desdeUtc is { } utc ? await servicio.CopiasRegistradasDesdeAsync(impresora, utc, ct) : 0,
            _ => NoSeSabe,
        };
        if (lectura.LifeCount is { } contador && e.Auditor.IsOpen)
        {
            var info = await servicio.InfoAsync(e.Auditor.Jobs, ct);
            PageAuditor.JobInfo Info(Guid id) => info.GetValueOrDefault(id, new PageAuditor.JobInfo(0, false, Finished: true));
            var (baseDelLote, baseUtc, baseCopias) = (e.Auditor.Baseline!.Value, e.BaseUtc, e.BaseCopias);
            if (e.Auditor.OnCounter(contador, Ahora, Info) is { } conteo)
            {
                (e.BaseUtc, e.BaseCopias) = (null, null);
                await servicio.AplicarVerificacionAsync(conteo, impresora, ct);
                await SinLosResueltosAsync(servicio, e, ct);
                var (desdeUtc, desdeCopias) = e.Cortos.DesdeDondeSobra(baseDelLote, baseUtc, baseCopias);
                var explicadas = e.Cortos.HayPendientes ? await CopiasDesdeAsync(desdeUtc, desdeCopias) : 0;
                creditos = e.Cortos.AlCerrar(conteo, baseDelLote, contador, Ahora, explicadas, lectura.CopyCount);
            }
            else if (e.Auditor.WantsReading(Info))
            {
                Pronto(e, MientrasSeVerifica);
            }
        }
        else if (lectura.LifeCount is { } sinLote && e.Cortos.HayPendientes)
        {
            await SinLosResueltosAsync(servicio, e, ct);
            var explicadas = await CopiasDesdeAsync(e.Cortos.RepartidoUtc, e.Cortos.RepartidoCopias);
            creditos = e.Cortos.AlLeerSinLote(sinLote, Ahora, explicadas, lectura.CopyCount);
        }
        // Lo que la impresora contó tarde (A3): antes de las tarjetas «Copias o celular», para que no salga como copia.
        if (creditos.Count > 0)
            foreach (var c in await servicio.AcreditarCarasTardiasAsync(creditos, ct))
                // Solo al registro del servicio, sin el nombre del documento; a la bitácora no (no es algo que alguien hizo).
                log.LogInformation("{Renglon}", c.Renglon(impresora.Numero));
        // Mientras haya cortos pendientes y ningún lote abierto, se lee como con un lote abierto, con tarjetas o sin ellas. Con un lote
        // abierto, manda el lote (revisión del #401, R3): no se adelanta su lectura, y los cortos se acreditan al cerrarlo.
        if (e.Cortos.HayPendientes && !e.Auditor.IsOpen)
        {
            Pronto(e, MientrasSeVerifica);
            if (AjustesDelContador.De(impresora).Activas)
                Rapida(e);
        }
        if (lectura.LifeCount is null)
            return;
        try
        {
            if (await new TarjetasDelContador(db, ImpresionesDelPos.Pos(db)).RevisarAsync(impresora.Id, lectura, controlPrint?.Cola.Configurado == true, ct))
                Rapida(e);
        }
        catch (ImpresionesYaNoPorCobrar)
        {
            // Otra caja cobró una tarjeta mientras se revisaba (auditoría 2, A8-01): no se guardó nada. La siguiente lectura, pronto, revisa
            // con la tarjeta cobrada, que ya no se toca. No es un error.
            log.LogInformation("Una tarjeta del contador de la impresora {Numero} se cobró mientras se revisaba: se revisa con la siguiente lectura.",
                impresora.Numero);
            Rapida(e);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            // Lo de las tarjetas no detiene la vigilancia: se vuelve a revisar con la siguiente lectura.
            log.LogError(ex, "Error al revisar las tarjetas del contador de la impresora {Numero}.", impresora.Numero);
        }
    }

    /// <summary>Tantas copias que nada se acredita.</summary>
    private const long NoSeSabe = long.MaxValue / 4;

    /// <summary>Los cortos que una persona ya resolvió («No vendida», «Cobrar lo que salió»), o que ya no esperan, salen de los pendientes.</summary>
    private static async Task SinLosResueltosAsync(ServicioImpresora servicio, Estado e, CancellationToken ct)
    {
        if (!e.Cortos.HayPendientes)
            return;
        foreach (var id in await servicio.YaNoEsperanAsync(e.Cortos.Pendientes, ct))
            e.Cortos.Quitar(id);
    }

    private void Rapida(Estado e)
    {
        var cuando = Ahora + AjustesDelContador.MientrasSeMueve;
        if (e.SiguienteRapida is not { } antes || cuando < antes)
            e.SiguienteRapida = cuando;
    }

    /// <summary>
    /// Un aviso por cada vez que una impresora deja de responder, si pasa en horario de la tienda (con más de una, dice cuál). El horario
    /// y el aviso son del POS: se piden por el puerto, sobre la misma base, y el aviso se guarda aquí.
    /// </summary>
    private async Task SinRespuestaAsync(PosDbContext db, Impresora impresora, Estado e, CancellationToken ct)
    {
        if (e.FallandoDesde == DateTime.MaxValue)
            e.FallandoDesde = Ahora;
        var pos = ImpresionesDelPos.Pos(db);
        if (Ahora - e.FallandoDesde < SinRespuesta || pos.FueraDeHorario(impresora.SucursalId, Ahora))
            return;
        var desde = e.UltimaRespuesta is { } u ? $"desde las {HoraMexico.ALocal(u):HH:mm}" : $"desde que arrancó el servicio";
        var varias = (await ImpresionesDelPos.Impresora(db).ImpresorasAsync(impresora.SucursalId, ct: ct)).Count > 1;
        if (pos.Avisar(impresora.SucursalId, AvisoImpresiones.Impresora,
                $"Impresora {(varias ? $"{impresora.Nombre} " : "")}sin responder\nNo contesta en {impresora.Host} {desde}: ¿está apagada o cambió de IP?",
                $"impresora:sin-respuesta:{impresora.Id:N}:{e.FallandoDesde:yyyyMMddHHmm}"))
            await db.SaveChangesAsync(ct);
    }

    private void Pronto(Estado e, TimeSpan espera)
    {
        var cuando = Ahora + espera;
        if (e.SiguientePronto is not { } antes || cuando < antes)
            e.SiguientePronto = cuando;
        // Dos impresoras pueden llegar juntas (cada una con su candado): mirar y soltar no es atómico.
        if (_despertar.CurrentCount == 0)
        {
            try
            {
                _despertar.Release();
            }
            catch (SemaphoreFullException)
            {
                // La otra ya la despertó.
            }
        }
    }
}
