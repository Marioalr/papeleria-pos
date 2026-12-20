using System.Data.Common;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using FirebirdSql.Data.FirebirdClient;
using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Datos;
using PapeleriaPos.Eleventa;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Avisos;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Control;
using PapeleriaPos.Nucleo.Ventas;

namespace PapeleriaPos.Servicio;

/// <summary>
/// El piloto, pasos 3 y 4 (docs/migracion-eleventa.md, «Mandar cada venta», «Cancelar, devolver y cerrar el turno» y
/// «Entradas y salidas de dinero»): manda a eleventa la bandeja de salida (ventas, cancelaciones, devoluciones, entradas
/// y salidas de efectivo y cierres de turno), en el orden en que pasaron. Si algo no entra, lo que sigue espera: una
/// devolución nunca llega antes que su venta ni un turno se cierra antes de que lleguen sus ventas, entradas y salidas.
/// Al cobrar se intenta la venta enseguida, para que el ticket salga con el folio de eleventa; si no contesta a tiempo, o
/// hay algo antes en la bandeja, el ticket sale con el folio de esta caja. Uno a la vez: la marca que evita duplicar en
/// eleventa no aguanta dos envíos de lo mismo al mismo tiempo.
/// <para>
/// Lo que falta del piloto (docs/migracion-eleventa.md, «Lo que falta para el piloto»): cada cosa va al turno de eleventa
/// de su hora y lo primero de un turno de la caja nueva le da su turno de eleventa (<see cref="TurnosDelPiloto"/>); lo que
/// choca con eleventa (<see cref="ChoqueConEleventa"/>) queda por revisar sin detener lo demás, y solo la falla de red se
/// reintenta; la revisión tardía de los folios va en su propio paso (<see cref="FoliosRepetidos"/>); y la lectura de
/// eleventa usa el mismo candado (<see cref="CandadoAsync"/>).
/// </para>
/// <para>
/// Los respaldos de eleventa: antes de lo primero que escribe cada día, el respaldo propio con gbak
/// (<see cref="RespaldoDeEleventa"/>); sin él, por omisión, no se escribe. Y si eleventa ya no tiene lo que le mandó la caja
/// 2 (se restauró un respaldo, <see cref="RestauracionDeEleventa"/>), el puente se detiene hasta que se reanude a mano
/// (<see cref="ReanudarAsync"/>).
/// </para>
/// </summary>
public sealed class EnvioVentasEleventa(
    IServiceScopeFactory alcances, OpcionesEleventa opciones, RespaldoDeEleventa respaldo, TimeProvider reloj, IHostApplicationLifetime vida,
    ILogger<EnvioVentasEleventa> log, RequisitosDelCatalogo requisitos)
    : BackgroundService
{
    /// <summary>Después de una falla de red, cuánto tiempo el cobro ya no espera a eleventa (para no tardar en cada venta).</summary>
    public static readonly TimeSpan SinRedPor = TimeSpan.FromMinutes(1);

    /// <summary>Cuántos intentos seguidos rechazados por eleventa (no la red) para decir que algo detiene la bandeja y dar la salida.</summary>
    public const int IntentosParaAtorado = 3;

    /// <summary>Cuántos envíos del catálogo se mandan en una vuelta: la primera vez son miles y no deben detener las ventas.</summary>
    public const int CatalogoPorVuelta = 50;

    /// <summary>
    /// Cuántas veces rechazado por eleventa para dejar por revisar algo del catálogo, en vez de reintentarlo siempre. Solo los rechazos: las
    /// fallas de red, el tiempo o un choque de candados no cuentan.
    /// </summary>
    public const int RechazosDelCatalogo = 5;

    /// <summary>
    /// Si esta PC deja que el catálogo baje a eleventa: la opción de la PC (<see cref="OpcionesEleventa.CatalogoDesdeElPos"/>, apagada de
    /// fábrica) y que no falte nada para encender (<see cref="RequisitosDelCatalogo"/>). Aparte del interruptor de la sucursal.
    /// </summary>
    public bool CatalogoPermitido => opciones.CatalogoDesdeElPos && requisitos.Faltan.Count == 0;

    /// <summary>Después de un respaldo de eleventa que no se pudo hacer, cuánto se espera para volver a intentarlo.</summary>
    public static readonly TimeSpan ReintentarRespaldo = TimeSpan.FromMinutes(5);

    // A dónde se escribe. Como qué caja de eleventa lo dice cada cosa de la bandeja, por la caja del POS que la hizo (DestinoAsync).
    private readonly ServidorEleventa? _servidor = opciones.ServidorParaEscribir();
    private readonly SemaphoreSlim _uno = new(1, 1);
    private readonly SemaphoreSlim _ahora = new(0, 1);
    private DateTime _sinRedHastaUtc;
    // Lo del catálogo lleva su propia espera sin red: que se le vaya la red a un producto no hace que el cobro deje de esperar a eleventa.
    private DateTime _catalogoSinRedHastaUtc;
    private DateTime? _ultimoEnvioUtc;
    private string? _ultimoError;
    // Por caja del POS: lo último que mandó quedó en el turno de otro cajero.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, string> _turnoDeOtro = new();
    // Lo último que eleventa rechazó y cuántas veces seguidas (vacío si lo último no fue un rechazo): reintentarlo no lo arregla.
    private volatile Rechazo? _rechazado;
    // Si ya se comparó, en este arranque, la base a la que se escribe con la de la bandeja.
    private volatile bool _baseRevisada;
    // Eleventa tiene una versión de su base en la que el puente no se probó (VersionDeEleventa): no se le escribe. Vacío si la última vista sí.
    private volatile VersionSinProbar? _versionSinProbar;

    private sealed record VersionSinProbar(int? Version, DateTime RevisarDespuesUtc);

    /// <summary>Cada cuánto vuelve a intentar la bandeja con una versión de eleventa sin probar (la lectura la vuelve a ver en cada vuelta).</summary>
    public static readonly TimeSpan RevisarLaVersion = TimeSpan.FromMinutes(5);

    /// <summary>
    /// La versión de la base de eleventa que vio la lectura (o un intento de escribir): si no es una probada, la bandeja deja de escribir (lo que va
    /// a eleventa espera) y la caja lo dice; si es una probada, vuelve a escribir (auditoría 2, A11-54).
    /// </summary>
    public void VersionLeida(int? version)
    {
        var probadas = opciones.Probadas();
        if (version is { } v && probadas.Contains(v))
        {
            if (_versionSinProbar is not null)
            {
                _versionSinProbar = null;
                log.LogInformation("Puente con eleventa · eleventa tiene la versión {Version} de su base, probada: se le vuelve a escribir", v);
                Despertar();
            }
            return;
        }
        if (_versionSinProbar is null)
            log.LogError("Puente con eleventa · {Motivo}", VersionDeEleventa.NoProbada(version, probadas));
        _versionSinProbar = new VersionSinProbar(version, reloj.GetUtcNow().UtcDateTime + RevisarLaVersion);
    }

    /// <summary>Lo que dice la pantalla si eleventa tiene una versión de su base que el puente no conoce; vacío si no.</summary>
    public string? VersionSinProbarTexto() => _versionSinProbar is { } sin ? VersionDeEleventa.NoProbada(sin.Version, opciones.Probadas()) : null;

    // El respaldo de eleventa del día: cuándo se intentó, por qué no se pudo y cuándo se vuelve a intentar.
    private DateOnly? _respaldoIntentado;
    private string? _respaldoError;
    private DateTime _respaldoDespuesUtc;
    private volatile bool _respaldando;
    private volatile bool _respaldarPronto;

    public bool Activo => _servidor is not null;

    /// <summary>
    /// Si lo de esta caja entra a la bandeja: con <c>Escribir</c> prendido, aunque falte algo de la configuración. La caja ya se
    /// porta como piloto y cobra, así que lo vendido espera aquí y se manda en cuanto se corrija (auditoría, 2026-11-04); la
    /// pantalla dice qué falta.
    /// </summary>
    public bool EntraALaBandeja => opciones.Escribir;

    /// <summary>
    /// Solo del piloto: lo que se está mandando (o se anota a mano) y lo que eleventa rechazó, para que la lectura de
    /// eleventa no ajuste la existencia de lo que va y sí descuente lo que no entró.
    /// </summary>
    public EnviosEnCurso EnCurso { get; } = new();

    /// <summary>
    /// Pone la venta en la bandeja antes de cobrarla: se guarda en la misma transacción que la venta, así no hay venta
    /// cobrada que se quede sin mandar. Sus cancelaciones, devoluciones y el cierre de su turno se encolan solos, y las
    /// entradas y salidas, en <c>RegistroCaja</c> si esta caja manda a eleventa (<see cref="EntraALaBandeja"/>). Va a nombre de quien la
    /// cobra (<see cref="CajeroDeEleventa"/>), tomado ahora: lo que cambie después no le cambia el cajero en eleventa.
    /// </summary>
    public async Task EncolarAsync(PosDbContext db, Venta venta)
    {
        if (EntraALaBandeja)
            db.EnviosAEleventa.Add(new EnvioAEleventa
            {
                Tipo = TipoEnvioEleventa.Venta, VentaId = venta.Id, CreadoUtc = reloj.GetUtcNow().UtcDateTime,
                CajeroEleventa = await CajeroDeEleventa.DeAsync(db, venta.CajeroId),
            });
    }

    /// <summary>
    /// Pone en la bandeja las diferencias de un conteo del celular recién aceptado (<see cref="ConteosParaEleventa.EncolarAsync"/>), en la
    /// misma transacción que aceptarlo. Solo si esta caja manda a eleventa (<see cref="EntraALaBandeja"/>): quien llama ya revisó además
    /// el interruptor «Mandar los conteos a eleventa». Falso si no entraron (no se le escribe nada a eleventa).
    /// </summary>
    public async Task<bool> EncolarConteoAsync(PosDbContext db, IReadOnlyList<Nucleo.Inventario.ConteoDelCelularRenglon> renglones, CancellationToken ct = default)
    {
        if (!EntraALaBandeja)
            return false;
        await ConteosParaEleventa.EncolarAsync(db, renglones, reloj.GetUtcNow().UtcDateTime, ct);
        return true;
    }

    /// <summary>
    /// Si de alguna de esas variantes hay algo en la bandeja que pudo haber entrado a eleventa sin que aquí se sepa todavía (un intento que
    /// se cortó por la red o por tiempo; lo pendiente de antes de arrancar el servicio, hasta que se reintenta): la lectura no ajusta su
    /// existencia mientras tanto, así que un conteo de ese producto se compararía contra una existencia que puede estar vieja. Lo que
    /// eleventa rechazó (sin turno abierto allá, por ejemplo) no cuenta: se sabe que no está.
    /// </summary>
    public async Task<bool> HayEnCaminoAsync(PosDbContext db, Guid sucursalId, IReadOnlyCollection<Guid> variantes, CancellationToken ct = default)
    {
        var rechazados = EnCurso.RechazadosAhora();
        var dudosos = (await db.EnviosAEleventa.AsNoTracking().Where(e => e.Estado == EstadoEnvioEleventa.Pendiente && e.Intentos > 0)
                .Select(e => new { e.Id, e.Tipo, e.VentaId, e.DevolucionId, e.DevolucionDeEleventaId, e.ConteoRenglonId }).ToListAsync(ct))
            .Where(e => !rechazados.Contains(e.Id)).ToList();
        if (dudosos.Count == 0)
            return false;
        var renglones = dudosos.Where(e => e.ConteoRenglonId is not null).Select(e => e.ConteoRenglonId!.Value).ToList();
        if (renglones.Count > 0 && await db.ConteosDelCelularRenglones.AnyAsync(r => renglones.Contains(r.Id) && variantes.Contains(r.VarianteId), ct))
            return true;
        var documentos = dudosos.Select(e => e.Tipo == TipoEnvioEleventa.Venta ? e.VentaId : e.DevolucionDeEleventaId ?? e.DevolucionId)
            .Where(d => d is not null).Select(d => d!.Value).ToList();
        return documentos.Count > 0 && await db.MovimientosInventario.AnyAsync(m => m.SucursalId == sucursalId && m.DocumentoId != null
            && documentos.Contains(m.DocumentoId.Value) && variantes.Contains(m.VarianteId), ct);
    }

    /// <summary>
    /// Lo que esperó el cobro a eleventa: el folio de eleventa si llegó a tiempo (el que sale en el ticket), cuánto esperó el
    /// cajero y, si el ticket sale con el folio de la caja, por qué.
    /// </summary>
    public sealed record EsperaAlCobrar(int? Folio, TimeSpan Espero, string? SinFolioPorque);

    /// <summary>
    /// Recién cobrada: el folio de eleventa si contestó a tiempo; si no, vacío, y se manda en la vuelta. Queda en el registro del
    /// servicio cuánto esperó el cajero y con qué folio salió el ticket (el piloto alfa, 2026-10-25), y en el mismo renglón lo que
    /// tardó antes la revisión de Control Print. Vacío si esta caja no manda a eleventa.
    /// </summary>
    /// <param name="folioCaja">El de la caja (B-000123), para el registro.</param>
    /// <param name="yaSeEspero">
    /// Lo que el cobro ya esperó antes, revisando en Control Print sus tarjetas (2026-10-29): se le quita a esta espera, así el cobro no
    /// pasa del plazo de la caja por eso. Si con eso no alcanza, la vuelta de fondo la manda, sin dar a eleventa por lenta.
    /// </param>
    public async Task<EsperaAlCobrar?> MandarAlCobrarAsync(Guid ventaId, string? folioCaja = null, TimeSpan yaSeEspero = default)
    {
        if (!Activo)
            return null;
        var inicio = Stopwatch.GetTimestamp();
        var (folio, porque) = await EsperarAlCobrarAsync(ventaId, yaSeEspero);
        var espera = new EsperaAlCobrar(folio, Stopwatch.GetElapsedTime(inicio), porque);
        log.LogInformation("Cobro con eleventa · Venta {Venta} · el cajero esperó {Espero}{ControlPrint} · {Folio}", folioCaja ?? ventaId.ToString(),
            Segundos(espera.Espero), yaSeEspero > TimeSpan.Zero ? $" (antes, {Segundos(yaSeEspero)} la revisión en Control Print)" : "",
            folio is { } f ? $"salió con el folio {f} de eleventa" : $"salió con el folio de la caja: {porque}");
        return espera;
    }

    private async Task<(int? Folio, string? Porque)> EsperarAlCobrarAsync(Guid ventaId, TimeSpan yaSeEspero)
    {
        // Sin red hace poco, o todavía va un envío (la red lenta, lo que quedó pendiente): no se espera en cada cobro; la
        // vuelta de fondo la manda.
        if (reloj.GetUtcNow().UtcDateTime < _sinRedHastaUtc)
            return (null, "eleventa no contestó hace poco: no se esperó y se manda en la vuelta");
        if (_uno.CurrentCount == 0)
            return (null, "iba otro envío o la lectura de eleventa: no se esperó y se manda en la vuelta");
        // Lo que ya tardó la revisión en Control Print se le quita a esta espera (2026-10-29).
        var completa = TimeSpan.FromSeconds(opciones.SegundosAlCobrar);
        var espera = completa - (yaSeEspero > TimeSpan.Zero ? yaSeEspero : TimeSpan.Zero);
        if (espera <= TimeSpan.Zero)
            return (null, "la revisión en Control Print usó el tiempo del folio: se manda en la vuelta");
        try
        {
            // Si no alcanza, el envío sigue por su lado y deja su resultado en la bandeja (y su renglón en el registro).
            return await VentaAlCobrarAsync(ventaId, vida.ApplicationStopping).WaitAsync(espera);
        }
        catch (TimeoutException)
        {
            // Tan lenta como si no hubiera red: los siguientes cobros no esperan hasta que algo entre. Solo si se le dio todo su tiempo.
            if (espera >= completa)
                _sinRedHastaUtc = reloj.GetUtcNow().UtcDateTime + SinRedPor;
            return (null, $"eleventa no lo dio en {espera.TotalSeconds.ToString("0.#", CultureInfo.InvariantCulture)} s; el envío sigue por su lado");
        }
    }

    /// <summary>«0.41 s», con punto (como se lee en cualquier PC).</summary>
    internal static string Segundos(TimeSpan tiempo) => $"{tiempo.TotalSeconds.ToString("0.00", CultureInfo.InvariantCulture)} s";

    /// <summary>
    /// Solo del piloto: la lectura de eleventa usa el mismo candado que la bandeja (docs/migracion-eleventa.md, «Lo que falta
    /// para el piloto»): mientras lee y aplica lo que trajo (el corte de eleventa, las existencias), la bandeja no manda nada;
    /// así lo que la bandeja escribe no se cruza con lo que la lectura acaba de ver. El cobro no espera: si la lectura va, el
    /// ticket sale con el folio de la caja y la venta se manda en la vuelta.
    /// </summary>
    public async Task<IDisposable> CandadoAsync(CancellationToken ct)
    {
        await _uno.WaitAsync(ct);
        return new Soltar(_uno);
    }

    /// <summary>
    /// El candado, si se libera pronto; vacío si no. Para revisar en vivo un ticket antes de devolverlo: la cajera tiene al
    /// cliente enfrente, y si la bandeja o la lectura van, se deja pasar.
    /// </summary>
    /// <summary>
    /// Cuánto espera a la bandeja lo que pide la pantalla (dejar algo por revisar): menos que lo que ella espera la
    /// respuesta (15 s), para que vea «la bandeja está mandando» y no un corte de red con el cambio hecho después.
    /// </summary>
    public static readonly TimeSpan EsperaDesdeLaPantalla = TimeSpan.FromSeconds(8);

    public async Task<IDisposable?> IntentarCandadoAsync(TimeSpan espera, CancellationToken ct = default) =>
        await _uno.WaitAsync(espera, ct) ? new Soltar(_uno) : null;

    private sealed class Soltar(SemaphoreSlim candado) : IDisposable
    {
        private int _soltado;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _soltado, 1) == 0)
                candado.Release();
        }
    }

    /// <summary>Que la siguiente vuelta sea ya.</summary>
    public void Despertar()
    {
        try
        {
            _ahora.Release();
        }
        catch (SemaphoreFullException)
        {
            // Ya estaba pedida.
        }
    }

    /// <summary>
    /// Lo que no entra y no se puede arreglar desde aquí se deja por revisar, para que lo que sigue en la bandeja pueda
    /// pasar. Si ya se corrigió a mano en eleventa, va <see cref="AnotarAManoAsync"/>: mientras quede por revisar, la
    /// lectura de eleventa lo sigue descontando de la existencia. Lo deja quien entró con «Configuración de la tienda»,
    /// como anotarlo a mano, y queda en la bitácora.
    /// <para>
    /// Con el candado de la bandeja (que no se esté mandando en ese momento) y, si ya se intentó mandar, buscándolo antes en
    /// eleventa por su marca (cuarta revisión, 2026-10-17): un intento que se cortó pudo dejarlo allá aunque aquí no se
    /// supo, y si se anotara a mano quedaría dos veces. Si está, queda como enviado; sin eleventa no se sabe, y no se deja.
    /// </para>
    /// </summary>
    public async Task<bool> DejarPorRevisarAsync(PosDbContext db, Guid id, SolicitudRevision s)
    {
        if (await db.EnviosAEleventa.FindAsync(id) is not { Estado: EstadoEnvioEleventa.Pendiente } envio)
            return false;
        var control = await ConPermisoAsync(db, envio, s);
        // Lo que pide la pantalla espera poco: ella deja de esperar a los 15 s (RedCaja.TopeInteractivo), y después ya no sabría qué pasó.
        using var candado = await IntentarCandadoAsync(EsperaDesdeLaPantalla) ?? throw new InvalidOperationException(BandejaMandando);
        await db.Entry(envio).ReloadAsync();
        if (envio.Estado != EstadoEnvioEleventa.Pendiente)
            return false;
        var dejado = (await EstadoAsync(db)).PorAtender.FirstOrDefault(e => e.Id == id);
        YaEnEleventa? yaEstaba = null;
        if (envio.Intentos > 0)
        {
            try
            {
                yaEstaba = await YaEstaEnEleventaAsync(db, envio);
            }
            catch (Exception ex) when (EsDeRed(ex) || ex is FbException)
            {
                throw new InvalidOperationException($"{LectorEleventa.Explicar(ex, _servidor!)} {SinEleventaNoSeDeja}");
            }
        }
        if (yaEstaba is { } ya)
        {
            (envio.Estado, envio.EnviadaUtc, envio.Error) = (EstadoEnvioEleventa.Enviada, reloj.GetUtcNow().UtcDateTime, null);
            (envio.TicketEleventa, envio.FolioEleventa, envio.IdEleventa) =
                (envio.TicketEleventa ?? ya.TicketEleventa, envio.FolioEleventa ?? ya.FolioEleventa, envio.IdEleventa ?? ya.IdEleventa);
            control.Anotar($"Iba a dejar por revisar {dejado?.Descripcion ?? envio.Tipo.ToString()}, pero ya estaba en eleventa: quedó como enviado",
                dejado?.TotalCentavos);
        }
        else
        {
            envio.Estado = EstadoEnvioEleventa.PorRevisar;
            envio.Error = Recortar($"Se dejó para revisar a mano. {envio.Error}".Trim());
            (envio.PorRevisarPorque, envio.PorRevisarUtc) = (MotivoPorRevisar.AnotarAMano, reloj.GetUtcNow().UtcDateTime);
            control.Anotar($"Dejó por revisar lo que no pasa solo a eleventa: {dejado?.Descripcion ?? envio.Tipo.ToString()}", dejado?.TotalCentavos);
        }
        await ConteosParaEleventa.AlQuedarAsync(db, envio, reloj.GetUtcNow().UtcDateTime);
        await RecepcionesParaEleventa.AlQuedarAsync(db, envio, yaEstaba?.Recibos);
        await AperturasParaEleventa.AlQuedarAsync(db, envio, null);
        await db.SaveChangesAsync();
        AnotarAMano(dejado?.Descripcion ?? envio.Tipo.ToString(), envio, yaEstaba is null ? "se dejó por revisar" : "iba a dejarse por revisar, pero ya estaba en eleventa: quedó como enviado");
        Despertar();
        return true;
    }

    /// <summary>
    /// Lo que eleventa rechazó en sus últimos intentos, seguidos (ni la red, ni un choque de candados, ni la clave o la ruta de la base,
    /// que le pasan a todo y no se arreglan dejando esto por revisar): lo que sigue en la bandeja espera detrás y reintentarlo no lo
    /// arregla. En memoria: al reiniciar el servicio se vuelve a contar.
    /// </summary>
    public EnvioEleventaDto? Atorado(EstadoEnviosEleventaDto estado) =>
        _rechazado is { Veces: >= IntentosParaAtorado } rechazo ? estado.PorAtender.FirstOrDefault(e => e.Id == rechazo.Id && e.Estado == EstadoEnvioEleventa.Pendiente) : null;

    private sealed record Rechazo(Guid Id, int Veces);

    /// <summary>Lo que se hizo a mano con algo de la bandeja, también en el registro del servicio (en la bitácora va con quién y su nota).</summary>
    private void AnotarAMano(string que, EnvioAEleventa envio, string resultado) =>
        log.LogInformation("Envío a eleventa · {Que} · a mano · {Resultado} · envío {Envio}", que, resultado, envio.Id);

    public const string BandejaMandando = "La bandeja está mandando a eleventa en este momento: vuelve a intentarlo en un momento.";

    public const string SinEleventaNoSeDeja = "Sin eleventa no se sabe si ya llegó (un intento pudo dejarlo allá): déjalo por revisar cuando conteste.";

    /// <summary>Lo que ya dejó en eleventa un intento de algo de la bandeja: su ticket y folio (una venta) o su número (lo demás).</summary>
    /// <param name="Recibos">De una recepción, el recibo de cada producto.</param>
    private sealed record YaEnEleventa(int? TicketEleventa, int? FolioEleventa, int? IdEleventa, IReadOnlyList<RenglonRecibidoEnEleventa>? Recibos = null);

    /// <summary>
    /// Si algo de la bandeja ya está en eleventa aunque aquí no se supo (un intento que se cortó después de que eleventa lo
    /// guardó), por su marca, en vivo y sin escribir nada. Vacío si no está; error si eleventa no contesta a tiempo.
    /// </summary>
    private async Task<YaEnEleventa?> YaEstaEnEleventaAsync(PosDbContext db, EnvioAEleventa envio)
    {
        var (servidor, caja) = await DestinoAsync(db, envio) ?? throw new InvalidOperationException(await FaltaLaCajaAsync(db, envio));
        var nunca = FirebirdSinCancelar.Nunca;
        switch (envio.Tipo)
        {
            case TipoEnvioEleventa.Venta:
                var creada = await db.Ventas.AsNoTracking().Where(v => v.Id == envio.VentaId).Select(v => v.CreadaUtc).SingleAsync();
                return await EnvioEleventa.BuscarVentaAsync(servidor, caja, HoraMexico.ALocal(creada), nunca).WaitAsync(opciones.EsperaMaxima) is { } venta
                    ? new YaEnEleventa(venta.TicketId, venta.Folio, null)
                    : null;
            case TipoEnvioEleventa.Devolucion or TipoEnvioEleventa.Cancelacion:
                // Si su venta no está allá, tampoco su devolución. Después de restaurar un respaldo del POS, la venta pudo regresar
                // pendiente aunque ya esté allá: hasta que el puente la vuelva a mandar (y la encuentre por su marca), su devolución no
                // se busca, y «dejar por revisar» la pide anotar a mano. Del lado seguro: la advertencia al restaurar en el piloto dice
                // que se revise en eleventa antes de anotarla. Revisión del PR #136: se deja así, dicho.
                if (await db.EnviosAEleventa.AsNoTracking()
                        .Where(e => e.Tipo == TipoEnvioEleventa.Venta && e.VentaId == envio.VentaId && e.Estado == EstadoEnvioEleventa.Enviada && e.TicketEleventa != null)
                        .Select(e => e.TicketEleventa).FirstOrDefaultAsync() is not { } ticket)
                    return null;
                var hecha = await db.Devoluciones.AsNoTracking().Where(d => d.Id == envio.DevolucionId).Select(d => d.FechaUtc).SingleAsync();
                return await EnvioEleventa.BuscarDevolucionAsync(servidor, ticket, HoraMexico.ALocal(hecha), nunca).WaitAsync(opciones.EsperaMaxima) is { } devolucion
                    ? new YaEnEleventa(null, null, devolucion)
                    : null;
            case TipoEnvioEleventa.DevolucionDeEleventa:
                var ida = await db.Set<DevolucionDeEleventa>().AsNoTracking().Where(d => d.Id == envio.DevolucionDeEleventaId)
                    .Select(d => new { d.TicketEleventa, d.FechaUtc }).SingleAsync();
                return await EnvioEleventa.BuscarDevolucionAsync(servidor, ida.TicketEleventa, HoraMexico.ALocal(ida.FechaUtc), nunca).WaitAsync(opciones.EsperaMaxima)
                    is { } deLaIda
                    ? new YaEnEleventa(null, null, deLaIda)
                    : null;
            case TipoEnvioEleventa.MovimientoDeCaja:
                var movimiento = await db.MovimientosCaja.AsNoTracking().Where(m => m.Id == envio.MovimientoId)
                    .Select(m => new { m.Tipo, m.FechaUtc }).SingleAsync();
                return await EnvioEleventa.BuscarMovimientoAsync(servidor, caja, movimiento.Tipo == Nucleo.Turnos.TipoMovimientoCaja.Entrada,
                    HoraMexico.ALocal(movimiento.FechaUtc), nunca).WaitAsync(opciones.EsperaMaxima) is { } enCaja
                    ? new YaEnEleventa(null, null, enCaja)
                    : null;
            case TipoEnvioEleventa.Recepcion:
                return (await RecepcionesParaEleventa.ArmarAsync(db, envio)).Recepcion is { } recepcion
                    && await EnvioEleventa.BuscarRecepcionAsync(servidor, recepcion, nunca).WaitAsync(opciones.EsperaMaxima) is { Count: > 0 } recibos
                    ? new YaEnEleventa(null, null, recibos[0].ReciboId, recibos)
                    : null;
            case TipoEnvioEleventa.AperturaDePaquete:
                return (await AperturasParaEleventa.ArmarAsync(db, envio)).Apertura is { } apertura
                    && await EnvioEleventa.BuscarAperturaAsync(servidor, apertura, nunca).WaitAsync(opciones.EsperaMaxima) is { } yaAbierta
                    ? new YaEnEleventa(null, null, yaAbierta.AjusteOrigenId)
                    : null;
            case TipoEnvioEleventa.ExistenciaInicial:
                return (await ExistenciasInicialesParaEleventa.ArmarAsync(db, envio)).Ajuste is { } inicial
                    && await EnvioEleventa.BuscarAjusteAsync(servidor, inicial.ProductoId, inicial.MarcaLocal, inicial.Diferencia, nunca).WaitAsync(opciones.EsperaMaxima)
                        is { } yaInicial
                    ? new YaEnEleventa(null, null, yaInicial)
                    : null;
            case TipoEnvioEleventa.AjusteDeConteo:
                return (await ConteosParaEleventa.ArmarAsync(db, envio.ConteoRenglonId!.Value)).Ajuste is { } ajuste
                    && await EnvioEleventa.BuscarAjusteAsync(servidor, ajuste.ProductoId, ajuste.MarcaLocal, ajuste.Diferencia, nunca).WaitAsync(opciones.EsperaMaxima)
                        is { } enInventario
                    ? new YaEnEleventa(null, null, enInventario)
                    : null;
            default:
                return null;
        }
    }

    /// <summary>
    /// Lo que ya quedó en eleventa a mano (alguien lo registró allá, o allá ya estaba), pendiente o por revisar: ya no se
    /// manda, lo que sigue en la bandeja puede pasar, y la lectura de eleventa ya no lo descuenta de la existencia. Lo anota
    /// quien entró con «Configuración de la tienda» (como «Ya lo revisé» y reanudar el puente), y queda en la bitácora.
    /// <para>
    /// Una devolución de aquí de un ticket que está en eleventa dice además cuál es su anotación allá (revisión del 2026-10-17,
    /// decidido): una o varias de las devoluciones de eleventa de ese ticket, leídas en vivo, que juntas devuelven lo mismo.
    /// Se ligan y no se pasan a la venta; si ninguna es, todavía no se puede marcar. Sin eleventa, tampoco.
    /// </para>
    /// </summary>
    public async Task<bool> AnotarAManoAsync(PosDbContext db, Guid id, SolicitudAnotadoAMano s)
    {
        if (await db.EnviosAEleventa.FindAsync(id) is not { Estado: EstadoEnvioEleventa.Pendiente or EstadoEnvioEleventa.PorRevisar } envio)
            return false;
        var control = await ConPermisoAsync(db, envio, new SolicitudRevision(s.UsuarioId, s.Nota));
        // Cómo se ve en la bandeja («Venta B-000123», «Salida de efectivo: …»), para la bitácora.
        var anotado = (await EstadoAsync(db)).PorAtender.FirstOrDefault(e => e.Id == id);
        var anotacion = "";
        if (await DevolucionesConEleventa.SeMandaSolaAsync(db, envio))
            throw new InvalidOperationException(DevolucionesConEleventa.PrimeroPorRevisar);
        // Una recepción: con el candado de la bandeja y, si ya se intentó, buscándola antes en eleventa por su marca (revisión de #305). Si un intento
        // la dejó allá, quedó como enviada: marcada a mano, alguien la capturaría otra vez.
        using var candado = envio.Tipo == TipoEnvioEleventa.Recepcion
            ? await IntentarCandadoAsync(opciones.EsperaMaxima * 2) ?? throw new InvalidOperationException(BandejaMandando)
            : null;
        if (envio.Tipo == TipoEnvioEleventa.Recepcion)
        {
            await db.Entry(envio).ReloadAsync();
            if (envio.Estado is not (EstadoEnvioEleventa.Pendiente or EstadoEnvioEleventa.PorRevisar))
                return false;
            if (envio.Intentos > 0)
            {
                YaEnEleventa? ya;
                try
                {
                    ya = await YaEstaEnEleventaAsync(db, envio);
                }
                catch (Exception ex) when (EsDeRed(ex) || ex is FbException)
                {
                    throw new InvalidOperationException($"{LectorEleventa.Explicar(ex, _servidor!)} {SinEleventaNoSeDeja}");
                }
                if (ya is { Recibos: { } recibos })
                {
                    (envio.Estado, envio.EnviadaUtc, envio.Error, envio.IdEleventa) = (EstadoEnvioEleventa.Enviada, reloj.GetUtcNow().UtcDateTime, null, recibos[0].ReciboId);
                    control.Anotar($"Iba a marcar como capturada a mano en eleventa {anotado?.Descripcion ?? envio.Tipo.ToString()}, pero ya estaba allá: quedó como enviada", null);
                    await RecepcionesParaEleventa.AlQuedarAsync(db, envio, recibos);
                    await db.SaveChangesAsync();
                    AnotarAMano(anotado?.Descripcion ?? envio.Tipo.ToString(), envio, "iba a marcarse a mano, pero ya estaba en eleventa: quedó como enviada");
                    return true;
                }
            }
        }
        if (await DevolucionesConEleventa.PorAnotarAsync(db, envio) is { } porAnotar)
        {
            var leidas = await DevolucionesConEleventa.AnotacionesEnVivoAsync(db, Servidor(), porAnotar)
                ?? throw new InvalidOperationException(DevolucionesConEleventa.NoContestaParaElegir);
            // Llegó sola a eleventa (allá está con su marca): queda como enviada, no hay nada que anotar.
            if (leidas.Suya is { } suya)
            {
                await DevolucionesConEleventa.DarPorEnviadaAsync(db, envio.DevolucionId!.Value, suya.Id, reloj.GetUtcNow().UtcDateTime);
                control.Anotar($"Iba a marcar como anotado a mano {anotado?.Descripcion ?? envio.Tipo.ToString()}, pero llegó sola a eleventa: quedó como enviado",
                    anotado?.TotalCentavos);
                await db.SaveChangesAsync();
                AnotarAMano(anotado?.Descripcion ?? envio.Tipo.ToString(), envio, "iba a marcarse como anotado a mano, pero llegó sola a eleventa: quedó como enviado");
                Despertar();
                return true;
            }
            if (s.Anotaciones is not { Count: > 0 } elegidas)
                throw new InvalidOperationException(DevolucionesConEleventa.DiCualEs);
            var tomadas = leidas.Candidatas.Where(l => elegidas.Contains(l.Id)).ToList();
            if (tomadas.Count != elegidas.Distinct().Count())
                throw new InvalidOperationException(DevolucionesConEleventa.YaNoSeElige);
            if (await DevolucionesConEleventa.PorQueNoEsAsync(db, porAnotar, tomadas) is { } porque)
                throw new InvalidOperationException(porque);
            DevolucionesConEleventa.Ligar(db, porAnotar, tomadas, reloj.GetUtcNow().UtcDateTime);
            anotacion = $" (en eleventa: {string.Join(", ", tomadas.Select(t => $"{(t.EsCancelacion ? "cancelación" : "devolución")} #{t.Id} del {t.DevueltoEn:dd/MM HH:mm}"))})";
        }
        // Con la hora en que se marca, como la de lo que llega solo: quien la capturó en eleventa lo hizo antes. Así el aviso de lo contado allá
        // con esto sin llegar sigue al marcarla, que es cuando la existencia queda contada dos veces (auditoría 2, A11-55).
        (envio.Estado, envio.EnviadaUtc) = (EstadoEnvioEleventa.AMano, reloj.GetUtcNow().UtcDateTime);
        envio.Error = Recortar($"Se anotó a mano en eleventa{anotacion}. {envio.Error}".Trim());
        control.Anotar($"Anotó a mano en eleventa: {anotado?.Descripcion ?? envio.Tipo.ToString()}{anotacion}", anotado?.TotalCentavos);
        // Antes de guardarlo: una lectura de eleventa a medias no sabe si lo leyó antes o después de que se registrara allá.
        EnCurso.AnotadoAMano(envio.Id);
        await ConteosParaEleventa.AlQuedarAsync(db, envio, reloj.GetUtcNow().UtcDateTime);
        await RecepcionesParaEleventa.AlQuedarAsync(db, envio, null);
        await AperturasParaEleventa.AlQuedarAsync(db, envio, null);
        await db.SaveChangesAsync();
        AnotarAMano(anotado?.Descripcion ?? envio.Tipo.ToString(), envio, $"se anotó a mano en eleventa{anotacion}");
        if (anotacion.Length > 0)
            await PasarLoRetenidoAsync(db, envio.VentaId!.Value);
        Despertar();
        return true;
    }

    /// <summary>
    /// Ya no espera nada de ese ticket (se eligió su anotación o se resolvió a mano): lo que eleventa le devolvió y la vuelta
    /// retenía se pasa ya a la venta, leído en vivo y con el candado de la bandeja, sin esperar la siguiente lectura (que,
    /// en un ticket de hace más de 31 días, ya no lo leería). Si eleventa no contesta o la bandeja está ocupada, lo pasa la
    /// siguiente lectura.
    /// </summary>
    private async Task PasarLoRetenidoAsync(PosDbContext db, Guid ventaId)
    {
        if (_servidor is not { } servidor)
            return;
        using var candado = await IntentarCandadoAsync(DevolucionesConEleventa.EsperaEnVivo);
        if (candado is null)
            return;
        try
        {
            await DevolucionesConEleventa.RevisarEnVivoAsync(db, servidor, ventaId, reloj.GetUtcNow().UtcDateTime);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning(ex, "No se pudo pasar lo que eleventa devolvió de la venta {Venta}: lo pasa la siguiente lectura.", ventaId);
        }
    }

    /// <summary>
    /// «Resolverlo a mano»: la salida cuando la anotación a mano de una devolución de aquí no cuadra con nada que se pueda
    /// elegir (dos de aquí anotadas en una sola allá, más o menos artículos, una cancelación anotada como devolución…; cuarta
    /// revisión, 2026-10-17). Quien tiene «Configuración de la tienda» dice que ya lo resolvió en eleventa: la de aquí queda
    /// anotada a mano sin ligarse con nada, y lo que eleventa devolvió de ese ticket deja de esperar y se pasa a la venta como
    /// cualquier otra devolución de allá (o queda por revisar, si aquí ya no alcanza). Desde ahí la existencia sigue a
    /// eleventa. Queda en la bitácora, con su nota.
    /// </summary>
    public async Task<bool> ResolverAManoAsync(PosDbContext db, Guid id, SolicitudRevision s)
    {
        if (await db.EnviosAEleventa.FindAsync(id) is not { } envio || await DevolucionesConEleventa.PorAnotarAsync(db, envio) is null)
            return false;
        var control = await ConPermisoAsync(db, envio, s);
        var resuelto = (await EstadoAsync(db)).PorAtender.FirstOrDefault(e => e.Id == id);
        // Con la hora en que se marca, como al anotarla a mano (AnotarAManoAsync).
        (envio.Estado, envio.EnviadaUtc) = (EstadoEnvioEleventa.AMano, reloj.GetUtcNow().UtcDateTime);
        envio.Error = Recortar($"{DevolucionesConEleventa.ResueltaAMano} {envio.Error}".Trim());
        control.Anotar($"Resolvió a mano en eleventa, sin elegir su anotación: {resuelto?.Descripcion ?? envio.Tipo.ToString()}", resuelto?.TotalCentavos);
        EnCurso.AnotadoAMano(envio.Id);
        await db.SaveChangesAsync();
        AnotarAMano(resuelto?.Descripcion ?? envio.Tipo.ToString(), envio, "se resolvió a mano en eleventa, sin elegir su anotación");
        await PasarLoRetenidoAsync(db, envio.VentaId!.Value);
        Despertar();
        return true;
    }

    /// <summary>
    /// «Reintentar» una recepción que quedó por revisar (recibir-mercancia-con-eleventa.md, R2): lo normal tras un choque, un producto que ya
    /// se arregló en eleventa o uno que se quitó. Vuelve a la bandeja con la misma marca (si un intento anterior sí entró, la marca lo encuentra y
    /// no se duplica) y su aviso se quita (vuelve si no entra). Con «Recibir con factura: modificar lo que llegó»; queda en la bitácora.
    /// </summary>
    public async Task<bool> ReintentarRecepcionAsync(PosDbContext db, Guid id, SolicitudRevision s)
    {
        if (await db.EnviosAEleventa.FindAsync(id) is not { Tipo: TipoEnvioEleventa.Recepcion, Estado: EstadoEnvioEleventa.PorRevisar } envio)
            return false;
        var control = await ConPermisoAsync(db, envio, s);
        using var candado = await IntentarCandadoAsync(opciones.EsperaMaxima * 2) ?? throw new InvalidOperationException(BandejaMandando);
        await db.Entry(envio).ReloadAsync();
        if (envio.Estado != EstadoEnvioEleventa.PorRevisar)
            return false;
        // Que de veras se vaya a mandar: con el puente detenido, el aviso se quedaría sin decir nada (revisión de #305). El interruptor apagado
        // ya no la detiene (terminar el puente, G2 a).
        if (await RestauracionDeEleventa.DetencionAsync(db) is not null)
            throw new InvalidOperationException("El puente con eleventa está detenido (eleventa se restauró): reanúdalo antes de reintentar.");
        var que = await RecepcionesParaEleventa.QueEsAsync(db, envio);
        (envio.Estado, envio.Error, envio.PorRevisarPorque, envio.PorRevisarUtc, envio.Rechazos) = (EstadoEnvioEleventa.Pendiente, null, null, null, 0);
        // Lo que eleventa no tenía se vuelve a saber en el intento (si sigue sin tenerlo, se anota otra vez).
        await RecepcionesParaEleventa.SinProductoAsync(db, envio, []);
        control.Anotar($"Reintentó mandar a eleventa: {que}", null);
        await RecepcionesParaEleventa.AlQuedarAsync(db, envio, null);
        await db.SaveChangesAsync();
        AnotarAMano(que, envio, "vuelve a la bandeja");
        Despertar();
        return true;
    }

    /// <summary>
    /// «No va a eleventa»: una recepción pendiente o por revisar deja de esperar a eleventa, y la existencia de aquí baja a la de eleventa en la
    /// siguiente lectura (recibir-mercancia-con-eleventa.md, R2). La pantalla pide confirmarlo. Si ya se intentó mandar, antes se busca en eleventa
    /// por su marca (con el candado de la bandeja): si está, queda como enviada; sin eleventa no se sabe, y no se deja. Con «Recibir con factura:
    /// modificar lo que llegó»; queda en la bitácora.
    /// </summary>
    public async Task<bool> NoVaAEleventaAsync(PosDbContext db, Guid id, SolicitudRevision s)
    {
        if (await db.EnviosAEleventa.FindAsync(id) is not { Tipo: TipoEnvioEleventa.Recepcion, Estado: EstadoEnvioEleventa.Pendiente or EstadoEnvioEleventa.PorRevisar } envio)
            return false;
        var control = await ConPermisoAsync(db, envio, s);
        using var candado = await IntentarCandadoAsync(opciones.EsperaMaxima * 2) ?? throw new InvalidOperationException(BandejaMandando);
        await db.Entry(envio).ReloadAsync();
        if (envio.Estado is not (EstadoEnvioEleventa.Pendiente or EstadoEnvioEleventa.PorRevisar))
            return false;
        var que = await RecepcionesParaEleventa.QueEsAsync(db, envio);
        YaEnEleventa? yaEstaba = null;
        if (envio.Intentos > 0)
        {
            try
            {
                yaEstaba = await YaEstaEnEleventaAsync(db, envio);
            }
            catch (Exception ex) when (EsDeRed(ex) || ex is FbException)
            {
                throw new InvalidOperationException($"{LectorEleventa.Explicar(ex, _servidor!)} {SinEleventaNoSeDeja}");
            }
        }
        if (yaEstaba is { } ya)
        {
            (envio.Estado, envio.EnviadaUtc, envio.Error, envio.IdEleventa) = (EstadoEnvioEleventa.Enviada, reloj.GetUtcNow().UtcDateTime, null, ya.IdEleventa);
            control.Anotar($"Iba a decir que no va a eleventa {que}, pero ya estaba allá: quedó como enviada", null);
            await RecepcionesParaEleventa.AlQuedarAsync(db, envio, ya.Recibos);
        }
        else
        {
            envio.Estado = EstadoEnvioEleventa.Descartada;
            envio.Error = Recortar($"No va a eleventa (se decidió a mano): la existencia de aquí sigue a la de eleventa desde la siguiente lectura. {envio.Error}".Trim());
            control.Anotar($"Decidió que no va a eleventa: {que}. La existencia de aquí baja a la de eleventa en la siguiente lectura", null);
            // Una lectura a medias no sabe si leyó antes o después: esa vez no ajusta sus productos.
            EnCurso.AnotadoAMano(envio.Id);
            await RecepcionesParaEleventa.AlQuedarAsync(db, envio, null);
        }
        await db.SaveChangesAsync();
        AnotarAMano(que, envio, yaEstaba is null ? "no va a eleventa" : "iba a quedarse sin mandar, pero ya estaba en eleventa: quedó como enviada");
        Despertar();
        return true;
    }

    /// <summary>
    /// Quita un producto de una recepción por revisar (eleventa ya no lo tiene: reintentar no lo arregla). Ese producto se queda solo aquí y lo
    /// demás se manda al reintentar. Queda en la bitácora: qué producto, de qué recepción, quién y por qué (la nota). Con «Recibir con factura:
    /// modificar lo que llegó».
    /// </summary>
    public async Task<bool> QuitarDeLaRecepcionAsync(PosDbContext db, Guid id, Guid varianteId, SolicitudRevision s)
    {
        if (await db.EnviosAEleventa.FindAsync(id) is not { Tipo: TipoEnvioEleventa.Recepcion, Estado: EstadoEnvioEleventa.PorRevisar } envio)
            return false;
        var control = await ConPermisoAsync(db, envio, s);
        // Con el candado de la bandeja, como reintentar: que no se esté mandando en ese momento.
        using var candado = await IntentarCandadoAsync(opciones.EsperaMaxima * 2) ?? throw new InvalidOperationException(BandejaMandando);
        await db.Entry(envio).ReloadAsync();
        if (envio.Estado != EstadoEnvioEleventa.PorRevisar)
            return false;
        var que = await RecepcionesParaEleventa.QueEsAsync(db, envio);
        var nombre = await RecepcionesParaEleventa.QuitarAsync(db, envio, varianteId, s.UsuarioId, reloj.GetUtcNow().UtcDateTime);
        control.Anotar($"Quitó «{nombre}» de {que}: no va a eleventa y se queda solo en el POS"
            + (string.IsNullOrWhiteSpace(s.Nota) ? " (eleventa ya no lo tiene)" : ""), null);
        await RecepcionesParaEleventa.AlQuedarAsync(db, envio, null);
        await db.SaveChangesAsync();
        AnotarAMano(que, envio, $"se quitó «{nombre}»");
        return true;
    }

    /// <summary>
    /// Las devoluciones de eleventa que pueden ser la anotación a mano de una devolución de aquí, leídas en vivo, para elegir
    /// la suya al marcarla «Ya lo anoté en eleventa». Vacía si todavía no hay ninguna; error si eso no se marca eligiendo o si
    /// eleventa no contesta.
    /// </summary>
    public async Task<List<AnotacionEnEleventaDto>> AnotacionesAsync(PosDbContext db, Guid id)
    {
        var envio = await db.EnviosAEleventa.FindAsync(id) ?? throw new InvalidOperationException("Eso ya no está en la bandeja.");
        var porAnotar = await DevolucionesConEleventa.PorAnotarAsync(db, envio) ?? throw new InvalidOperationException(DevolucionesConEleventa.NoSeElige);
        var leidas = await DevolucionesConEleventa.AnotacionesEnVivoAsync(db, Servidor(), porAnotar)
            ?? throw new InvalidOperationException(DevolucionesConEleventa.NoContestaParaElegir);
        // Llegó sola a eleventa (allá está con su marca): se corrige aquí (queda como enviada) y no hay nada que elegir.
        if (leidas.Suya is { } suya)
        {
            await DevolucionesConEleventa.DarPorEnviadaAsync(db, porAnotar.Envio.DevolucionId!.Value, suya.Id, reloj.GetUtcNow().UtcDateTime);
            await db.SaveChangesAsync();
            throw new InvalidOperationException(DevolucionesConEleventa.LlegoSola);
        }
        return leidas.Candidatas.Select(DevolucionesConEleventa.ComoAnotacion).ToList();
    }

    private ServidorEleventa Servidor() => _servidor ?? throw new InvalidOperationException("Esta caja no manda a eleventa.");

    /// <summary>
    /// La caja del POS que hizo lo que va en la bandeja: la que cobró la venta, la que devolvió o canceló (el efectivo salió de su cajón,
    /// aunque la venta sea de otra), la de la entrada o salida, o la del turno. De ella sale como qué caja de eleventa se escribe.
    /// </summary>
    private static async Task<Guid?> CajaDelPosAsync(PosDbContext db, EnvioAEleventa envio, CancellationToken ct = default) => envio.Tipo switch
    {
        // Un producto del catálogo no es de ninguna caja: va como la principal (su recibo de alta lleva su caja y su cajero de eleventa).
        // Una recepción o una apertura de paquete tampoco: van como la principal, a nombre de la caja y del cajero de la configuración (como los ajustes).
        TipoEnvioEleventa.Producto or TipoEnvioEleventa.Departamento or TipoEnvioEleventa.Recepcion or TipoEnvioEleventa.AperturaDePaquete or TipoEnvioEleventa.ExistenciaInicial => null,
        TipoEnvioEleventa.Cancelacion or TipoEnvioEleventa.Devolucion when envio.DevolucionId is { } devolucion =>
            await db.Devoluciones.AsNoTracking().Where(d => d.Id == devolucion).Select(d => (Guid?)d.CajaId).FirstOrDefaultAsync(ct),
        _ => (await DondeAsync(db, envio)).Caja,
    };

    /// <summary>A dónde y como qué caja de eleventa va eso (<see cref="OpcionesEleventa.Cajas"/>); vacío si a su caja le falta la suya.</summary>
    private async Task<(ServidorEleventa Servidor, CajaEnEleventa Caja)?> DestinoAsync(PosDbContext db, EnvioAEleventa envio, CancellationToken ct = default) =>
        _servidor is null ? null : await opciones.ParaEscribirAsync(db, await CajaDelPosAsync(db, envio, ct), ct);

    /// <summary>Lo que dice la bandeja de lo que hizo una caja del POS sin su caja de eleventa: espera hasta que se corrija la configuración.</summary>
    private static async Task<string> FaltaLaCajaAsync(PosDbContext db, EnvioAEleventa envio, CancellationToken ct = default)
    {
        var caja = await CajaDelPosAsync(db, envio, ct);
        var deCual = await db.Cajas.AsNoTracking().Where(c => c.Id == caja).Select(c => new { c.Nombre, c.Serie }).FirstOrDefaultAsync(ct);
        return $"Falta la caja o el cajero de eleventa de {(deCual is null ? "esa caja" : (deCual.Serie.Length == 0 ? $"«{deCual.Nombre}» (la principal, sin letra)" : $"«{deCual.Nombre}» (serie {deCual.Serie})"))} en la configuración "
            + "(Eleventa:Cajas). Lo que vende espera en la bandeja y se manda solo en cuanto se corrija; avísale al dueño.";
    }

    /// <summary>
    /// Lo que se hace a mano con algo de la bandeja (dejarlo por revisar, anotarlo a mano) lo hace quien entró con
    /// «Configuración de la tienda», en la sucursal y la caja de eso: si no lo tiene, queda en la bitácora como intento
    /// sin permiso y no se hace. Regresa con qué anotar en la bitácora lo que sí se hizo.
    /// </summary>
    private static async Task<HechoAMano> ConPermisoAsync(PosDbContext db, EnvioAEleventa envio, SolicitudRevision s)
    {
        var (sucursalId, cajaId) = await DondeAsync(db, envio);
        var control = new ServicioControl(db);
        var accion = PermisoDe(envio);
        await control.ExigirDeLaSesionAsync(s.UsuarioId, sucursalId, cajaId, accion);
        return new HechoAMano(control, sucursalId, cajaId, envio.VentaId, s, accion);
    }

    /// <summary>
    /// Con qué permiso se decide a mano algo de la bandeja: «Configuración de la tienda»; una recepción, con «Recibir con factura: modificar lo
    /// que llegó» (recibir-mercancia-con-eleventa.md, R2; Puede/No, por revisar): no hay uno exacto, y es el de inventario más cercano, porque
    /// decide qué pasa con lo que llegó.
    /// </summary>
    public static AccionControlada PermisoDe(EnvioAEleventa envio) =>
        envio.Tipo == TipoEnvioEleventa.Recepcion ? AccionControlada.ModificarRecepcionConFactura
        : envio.Tipo == TipoEnvioEleventa.AperturaDePaquete ? AccionControlada.AbrirPaquete
        : AccionControlada.ConfigurarTienda;

    /// <summary>Lo que se hizo a mano con algo de la bandeja, en la bitácora: quién, dónde, de qué venta, cuánto, con qué permiso y su nota.</summary>
    private sealed class HechoAMano(ServicioControl control, Guid sucursalId, Guid? cajaId, Guid? ventaId, SolicitudRevision s,
        AccionControlada accion = AccionControlada.ConfigurarTienda)
    {
        public void Anotar(string que, long? monto) =>
            control.Registrar(sucursalId, cajaId, s.UsuarioId, accion,
                que + (string.IsNullOrWhiteSpace(s.Nota) ? "" : $". {s.Nota.Trim()}"), monto, ventaId);
    }

    /// <summary>
    /// La sucursal y la caja de lo que va en la bandeja (las de su venta, su devolución de un ticket de eleventa, su entrada
    /// o salida, o su turno): ahí se revisa el permiso y ahí va la bitácora.
    /// </summary>
    private static async Task<(Guid Sucursal, Guid? Caja)> DondeAsync(PosDbContext db, EnvioAEleventa envio)
    {
        if (envio.VentaId is { } ventaId
            && await db.Ventas.AsNoTracking().Where(v => v.Id == ventaId).Select(v => new { v.SucursalId, v.CajaId }).FirstOrDefaultAsync() is { } venta)
            return (venta.SucursalId, venta.CajaId);
        if (envio.DevolucionDeEleventaId is { } idaId
            && await db.Set<DevolucionDeEleventa>().AsNoTracking().Where(d => d.Id == idaId).Select(d => new { d.SucursalId, d.CajaId }).FirstOrDefaultAsync() is { } ida)
            return (ida.SucursalId, ida.CajaId);
        // Un producto, un departamento del catálogo o una existencia inicial: la sucursal de esta instalación (la de su eleventa), sin caja.
        if (envio.Tipo is TipoEnvioEleventa.Producto or TipoEnvioEleventa.Departamento or TipoEnvioEleventa.ExistenciaInicial)
            return (await IdentidadDeLaInstalacion.SucursalRequeridaAsync(db), null);
        // Una recepción: la sucursal de su compra o su entrada (la de esta instalación), sin caja.
        if (envio.Tipo == TipoEnvioEleventa.Recepcion)
            return (await RecepcionesParaEleventa.SucursalAsync(db, envio) ?? await IdentidadDeLaInstalacion.SucursalRequeridaAsync(db), null);
        // Una apertura de paquete: la sucursal de la apertura, sin caja.
        if (envio.Tipo == TipoEnvioEleventa.AperturaDePaquete)
            return (await AperturasParaEleventa.SucursalAsync(db, envio) ?? await IdentidadDeLaInstalacion.SucursalRequeridaAsync(db), null);
        // El ajuste de un conteo del celular: la caja donde se aceptó.
        if (envio.ConteoRenglonId is { } renglonId && await ConteosParaEleventa.DondeAsync(db, renglonId) is var (sucursalDelConteo, cajaDelConteo))
            return (sucursalDelConteo, cajaDelConteo);
        var turnoId = envio.TurnoId ?? (envio.MovimientoId is { } movimientoId
            ? await db.MovimientosCaja.AsNoTracking().Where(m => m.Id == movimientoId).Select(m => (Guid?)m.TurnoId).FirstOrDefaultAsync()
            : null);
        return turnoId is { } t && await db.Turnos.AsNoTracking().Where(x => x.Id == t).Select(x => new { x.SucursalId, x.CajaId }).FirstOrDefaultAsync() is { } turno
            ? (turno.SucursalId, turno.CajaId)
            : throw new InvalidOperationException("No se sabe de qué caja es eso.");
    }

    /// <summary>Lo que se puede devolver un ticket (<see cref="DevolucionesConEleventa.Vencido"/>).</summary>
    private const int DiasDelFolioRepetido = 7;

    public const string FaltaConfiguracion = "Falta el servidor, la base, la clave, la caja o el cajero de eleventa en la configuración. "
        + "Lo que se vende espera en la bandeja y se manda solo en cuanto se corrija; si sigue igual, avísale al dueño.";

    /// <summary>Cuántos de cada cosa (por revisar, pendientes, folios repetidos) trae la lista de la bandeja, los más viejos.</summary>
    public const int MasViejosEnLaLista = 100;

    /// <summary>
    /// Lo que hay en la bandeja, leído de un mismo momento de la base (auditoría 2, A11-59): las listas, sus cuentas y lo relacionado salen de
    /// varias consultas, y sin una foto un envío que cambiaba entre una y otra faltaba en la lista o salía dos veces, y las cuentas no cuadraban
    /// con ella. Es una lectura diferida (<see cref="ReportesDeVentas.EnUnMismoMomentoAsync"/>): sin el candado de escritura y, con la base en WAL
    /// (<see cref="BaseDeDatos.PrepararAsync"/>, al arrancar), sin detener el cobro ni la bandeja. Todo lo que lee es de la base del POS: nada de
    /// eleventa ni de la red. Si <paramref name="db"/> ya va dentro de una transacción, se lee en ella (SQLite no las anida).
    /// <para>
    /// Al regresar, la lectura ya quitó su transacción y cerró la conexión: quien guarda después con el mismo <paramref name="db"/> (anotarlo o
    /// resolverlo a mano) guarda como siempre.
    /// </para>
    /// </summary>
    public Task<EstadoEnviosEleventaDto> EstadoAsync(PosDbContext db) =>
        db.Database.CurrentTransaction is not null
            ? EstadoEnLaFotoAsync(db)
            : ReportesDeVentas.EnUnMismoMomentoAsync(db, () => EstadoEnLaFotoAsync(db), CancellationToken.None);

    private async Task<EstadoEnviosEleventaDto> EstadoEnLaFotoAsync(PosDbContext db)
    {
        // Un folio repetido se avisa lo que dura poder devolver ese ticket; sus reimpresiones siguen con la marca.
        var repetidosDesde = reloj.GetUtcNow().UtcDateTime.AddDays(-DiasDelFolioRepetido);
        // Hasta 100 de cada cosa, los más viejos: con meses de uso pueden juntarse más de 100 pendientes, y lo por revisar o un folio repetido
        // no debe quedar fuera de la lista por eso (auditoría 2, A11-58).
        var porAtender = (await db.EnviosAEleventa.AsNoTracking().Where(e => e.Estado == EstadoEnvioEleventa.PorRevisar)
                .OrderBy(e => e.CreadoUtc).Take(MasViejosEnLaLista).ToListAsync())
            .Concat(await db.EnviosAEleventa.AsNoTracking().Where(e => e.Estado == EstadoEnvioEleventa.Pendiente)
                .OrderBy(e => e.CreadoUtc).Take(MasViejosEnLaLista).ToListAsync())
            .Concat(await db.EnviosAEleventa.AsNoTracking().Where(e => e.Estado != EstadoEnvioEleventa.PorRevisar && e.Estado != EstadoEnvioEleventa.Pendiente
                    && e.FolioRepetido && e.EnviadaUtc >= repetidosDesde)
                .OrderBy(e => e.CreadoUtc).Take(MasViejosEnLaLista).ToListAsync())
            .OrderBy(e => e.CreadoUtc).ToList();
        // Los folios repetidos se cuentan aparte: la lista puede venir cortada.
        var foliosRepetidos = await db.EnviosAEleventa.AsNoTracking()
            .CountAsync(e => e.FolioRepetido && (e.EnviadaUtc >= repetidosDesde || e.Estado == EstadoEnvioEleventa.Pendiente || e.Estado == EstadoEnvioEleventa.PorRevisar));
        var ventaIds = porAtender.Where(e => e.VentaId is not null).Select(e => e.VentaId!.Value).Distinct().ToList();
        var ventas = await db.Ventas.AsNoTracking().Where(v => ventaIds.Contains(v.Id))
            .Select(v => new { v.Id, v.Serie, v.Folio, v.PagadaUtc, Total = v.TotalCentavos + v.RedondeoCentavos }).ToDictionaryAsync(v => v.Id);
        var devolucionIds = porAtender.Where(e => e.DevolucionId is not null).Select(e => e.DevolucionId!.Value).ToList();
        var devoluciones = await db.Devoluciones.AsNoTracking().Where(d => devolucionIds.Contains(d.Id))
            .Select(d => new { d.Id, d.FechaUtc, d.ReembolsoEfectivoCentavos }).ToDictionaryAsync(d => d.Id);
        var movimientoIds = porAtender.Where(e => e.MovimientoId is not null).Select(e => e.MovimientoId!.Value).ToList();
        var movimientos = await db.MovimientosCaja.AsNoTracking().Where(m => movimientoIds.Contains(m.Id))
            .Select(m => new { m.Id, m.Tipo, m.MontoCentavos, m.Motivo, m.FechaUtc }).ToDictionaryAsync(m => m.Id);
        var deEleventaIds = porAtender.Where(e => e.DevolucionDeEleventaId is not null).Select(e => e.DevolucionDeEleventaId!.Value).ToList();
        var deEleventa = await db.Set<DevolucionDeEleventa>().AsNoTracking().Where(d => deEleventaIds.Contains(d.Id))
            .Select(d => new { d.Id, d.Folio, d.CajaNombre, d.FechaUtc, d.ReembolsoEfectivoCentavos }).ToDictionaryAsync(d => d.Id);
        var productoIds = porAtender.Where(e => e.VarianteId is not null).Select(e => e.VarianteId!.Value).ToList();
        // El nombre de aquí y, si allá se llama distinto, el de eleventa (terminar el puente, sección 1): allá se busca por el suyo.
        var productos = await db.Variantes.AsNoTracking().Where(v => productoIds.Contains(v.Id))
            .Select(v => new { v.Id, v.Descripcion, v.Producto!.Nombre, v.NombreEnEleventa }).ToDictionaryAsync(v => v.Id,
                v => NombresConEleventa.ConElDeEleventa(NombresConEleventa.DeAqui(v.Nombre, v.Descripcion), v.NombreEnEleventa));
        var renglonIds = porAtender.Where(e => e.ConteoRenglonId is not null).Select(e => e.ConteoRenglonId!.Value).ToList();
        var renglones = await db.ConteosDelCelularRenglones.AsNoTracking().Where(r => renglonIds.Contains(r.Id))
            .Select(r => new { r.Id, r.Descripcion, r.Aceptado, r.Desde, r.Sistema }).ToDictionaryAsync(r => r.Id);
        var conteo = await db.EnviosAEleventa.AsNoTracking().GroupBy(e => e.Estado).Select(g => new { g.Key, Cuantos = g.Count() }).ToListAsync();
        var recepciones = new Dictionary<Guid, string>();
        foreach (var e in porAtender.Where(e => e.Tipo == TipoEnvioEleventa.Recepcion))
            recepciones[e.Id] = await RecepcionesParaEleventa.QueEsAsync(db, e);
        var aperturas = new Dictionary<Guid, string>();
        foreach (var e in porAtender.Where(e => e.Tipo == TipoEnvioEleventa.AperturaDePaquete))
            aperturas[e.Id] = await AperturasParaEleventa.QueEsAsync(db, e);
        var iniciales = new Dictionary<Guid, string>();
        foreach (var e in porAtender.Where(e => e.Tipo == TipoEnvioEleventa.ExistenciaInicial))
            iniciales[e.Id] = await ExistenciasInicialesParaEleventa.QueEsAsync(db, e);

        EnvioEleventaDto Dto(EnvioAEleventa e)
        {
            var venta = e.VentaId is { } v && ventas.TryGetValue(v, out var x) ? x : null;
            var devolucion = e.DevolucionId is { } d && devoluciones.TryGetValue(d, out var y) ? y : null;
            var movimiento = e.MovimientoId is { } m && movimientos.TryGetValue(m, out var z) ? z : null;
            var ida = e.DevolucionDeEleventaId is { } i && deEleventa.TryGetValue(i, out var w) ? w : null;
            var folio = venta is null ? "" : Folios.Texto(venta.Serie, venta.Folio) ?? "";
            var (descripcion, fecha, total) = e.Tipo switch
            {
                TipoEnvioEleventa.Venta => ($"Venta {folio}", venta?.PagadaUtc ?? e.CreadoUtc, venta?.Total ?? 0),
                TipoEnvioEleventa.Cancelacion => ($"Cancelación de {folio}", devolucion?.FechaUtc ?? e.CreadoUtc, devolucion?.ReembolsoEfectivoCentavos ?? 0),
                TipoEnvioEleventa.Devolucion => ($"Devolución de {folio}", devolucion?.FechaUtc ?? e.CreadoUtc, devolucion?.ReembolsoEfectivoCentavos ?? 0),
                TipoEnvioEleventa.MovimientoDeCaja => (
                    $"{(movimiento?.Tipo == Nucleo.Turnos.TipoMovimientoCaja.Salida ? "Salida" : "Entrada")} de efectivo: {movimiento?.Motivo}",
                    movimiento?.FechaUtc ?? e.CreadoUtc, movimiento?.MontoCentavos ?? 0),
                TipoEnvioEleventa.DevolucionDeEleventa => (
                    $"Devolución del ticket #{ida?.Folio} de eleventa ({ida?.CajaNombre})", ida?.FechaUtc ?? e.CreadoUtc, ida?.ReembolsoEfectivoCentavos ?? 0),
                TipoEnvioEleventa.AjusteDeConteo => (
                    e.ConteoRenglonId is { } r && renglones.TryGetValue(r, out var renglon)
                        ? ConteosParaEleventa.Texto(renglon.Descripcion, renglon.Aceptado + renglon.Desde - renglon.Sistema)
                        : "Ajuste de inventario de un conteo del celular", e.CreadoUtc, 0L),
                TipoEnvioEleventa.Producto => (e.VarianteId is { } pv && productos.TryGetValue(pv, out var nombreDelProducto)
                    ? $"Producto «{nombreDelProducto}»" : "Producto del catálogo", e.CreadoUtc, 0L),
                TipoEnvioEleventa.Departamento => ("Departamento del catálogo", e.CreadoUtc, 0L),
                TipoEnvioEleventa.Recepcion => (recepciones.GetValueOrDefault(e.Id, "Recepción de mercancía"), e.CreadoUtc, 0L),
                TipoEnvioEleventa.AperturaDePaquete => (aperturas.GetValueOrDefault(e.Id, "Apertura de paquete"), e.CreadoUtc, 0L),
                TipoEnvioEleventa.ExistenciaInicial => (iniciales.GetValueOrDefault(e.Id, "Existencia inicial"), e.CreadoUtc, 0L),
                _ => ("Cierre del turno", e.CreadoUtc, 0L),
            };
            return new EnvioEleventaDto(e.Id, e.Tipo, descripcion, HoraMexico.ALocal(fecha), total, e.Estado, e.Intentos, e.Error, e.FolioEleventa);
        }

        var cajasDeEleventa = opciones.CajasDeEleventa();
        return new EstadoEnviosEleventaDto(Activo,
            _servidor is { } servidor ? $"{servidor}, {(cajasDeEleventa.Count == 1 ? "caja" : "cajas")} {string.Join(", ", cajasDeEleventa)}" : null,
            opciones.Escribir && _servidor is null ? FaltaConfiguracion : opciones.Escribir ? opciones.ProblemaDeLasCajas() : null,
            conteo.Where(c => c.Key == EstadoEnvioEleventa.Pendiente).Sum(c => c.Cuantos),
            conteo.Where(c => c.Key == EstadoEnvioEleventa.PorRevisar).Sum(c => c.Cuantos),
            foliosRepetidos,
            _ultimoEnvioUtc is { } u ? HoraMexico.ALocal(u) : null, _ultimoError,
            porAtender.Select(Dto).ToList(),
            conteo.Where(c => c.Key == EstadoEnvioEleventa.Enviada).Sum(c => c.Cuantos));
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        if (_servidor is null)
        {
            if (opciones.Escribir)
            {
                log.LogWarning("Mandar a eleventa está activo, pero falta el servidor, la base, la clave, la caja o el cajero.");
                await AnotarLaBaseAMediasAsync(ct);
            }
            return;
        }
        if (opciones.ProblemaDeLasCajas() is { } problema)
            log.LogWarning("Puente con eleventa · {Problema}", problema);
        if (opciones.Cajas.Count > 0)
            log.LogInformation("Puente con eleventa · cada caja del POS escribe como su caja de eleventa: {Cajas}; las demás, {PorOmision}",
                string.Join(", ", opciones.Cajas.OrderBy(c => c.Key).Select(c => $"{c.Key} → {c.Value.Caja}")),
                opciones.DeLaSerie(null) is var (caja, _) ? $"como la {caja}" : "no escriben (falta Eleventa:Caja)");
        var espera = TimeSpan.FromSeconds(Math.Max(5, opciones.SegundosEntreEnvios));
        while (!ct.IsCancellationRequested)
        {
            // La revisión tardía de los folios va en su propio paso: aunque la bandeja esté atorada en otra cosa.
            await RevisarFoliosAsync(ct);
            var vuelta = Interlocked.Increment(ref _vueltasIniciadas);
            try
            {
                await VueltaAsync(ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogError(ex, "No se pudo recorrer la bandeja de eleventa.");
            }
            Volatile.Write(ref _vueltaTerminada, vuelta);
            try
            {
                await _ahora.WaitAsync(espera, ct);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    /// <summary>
    /// La revisión tardía de los folios (<see cref="FoliosRepetidos"/>): otra caja pudo guardar el mismo folio un instante
    /// después de la revisión al guardar. Si eleventa no contesta, se revisa en la siguiente vuelta.
    /// </summary>
    private async Task RevisarFoliosAsync(CancellationToken ct)
    {
        var servidor = _servidor!;
        await UnoAsync(async db =>
        {
            var ahora = reloj.GetUtcNow().UtcDateTime;
            // Sin red hace poco: la vuelta lo vuelve a intentar; aquí no se espera otra vez a que no conteste. Con el puente
            // detenido (eleventa se restauró), sus números ya no dicen qué es de quién.
            if (ahora < _sinRedHastaUtc || _versionSinProbar is not null || await RestauracionDeEleventa.DetencionAsync(db, ct) is not null
                || await FoliosRepetidos.PorRevisarAsync(db, ahora, ct) is not { Count: > 0 } enviadas)
                return true;
            // Con un límite: una llamada colgada no detiene la bandeja (es como si no hubiera red). Se deja de esperar, sin
            // cancelarla: con Firebird 2.0 cancelar truena el servicio (FirebirdSinCancelar).
            try
            {
                if (await RevisarConEleventaAsync().WaitAsync(opciones.EsperaMaxima, ct) is > 0 and var repetidos)
                    log.LogWarning("{Repetidos} ventas de esta caja tienen en eleventa el mismo folio que otra caja: sus reimpresiones salen con el folio de la caja.",
                        repetidos);
                await db.SaveChangesAsync(ct);
            }
            catch (Exception ex) when ((ex is not OperationCanceledException || !ct.IsCancellationRequested) && EsDeRed(ex))
            {
                // Sin red: se revisa en otra vuelta, y el cobro tampoco espera a eleventa un rato.
                _sinRedHastaUtc = ahora + SinRedPor;
            }
            return true;

            async Task<int> RevisarConEleventaAsync()
            {
                await using var conexion = new FbConnection(servidor.Cadena());
                await conexion.OpenAsync(FirebirdSinCancelar.Nunca);
                return await FoliosRepetidos.RevisarAsync(db, conexion, enviadas, ahora, FirebirdSinCancelar.Nunca);
            }
        }, ct);
    }

    /// <summary>
    /// En el orden en que pasaron; en cuanto algo no entra, lo demás espera a la siguiente vuelta. Antes de lo primero del
    /// día, el respaldo de eleventa; con el puente detenido (eleventa se restauró), nada.
    /// </summary>
    private async Task VueltaAsync(CancellationToken ct)
    {
        if (!_baseRevisada)
            await UnoAsync(async db =>
            {
                await RevisarBaseAsync(db, ct);
                return true;
            }, ct);
        // Lo del catálogo ya entró a la bandeja al guardarse (BandejaDelCatalogo, terminar el puente, G3). Aquí solo el aviso de que esta PC
        // ya no lo deja bajar a eleventa, con algo del catálogo esperando (sin la opción, el interruptor con eleventa no se prende).
        await UnoAsync(async db =>
        {
            await AvisoSinLaOpcionAsync(db, !CatalogoPermitido
                && await db.EnviosAEleventa.AsNoTracking().AnyAsync(e => e.Tipo == TipoEnvioEleventa.Producto && e.Estado == EstadoEnvioEleventa.Pendiente, ct), ct);
            return true;
        }, ct, delCatalogo: true);
        List<EnPendiente> pendientes;
        var hayQueCerrar = false;
        using (var alcance = alcances.CreateScope())
        {
            var db = alcance.ServiceProvider.GetRequiredService<PosDbContext>();
            if (await RestauracionDeEleventa.DetencionAsync(db, ct) is not null)
                return;
            pendientes = [];
            foreach (var e in await OrdenarPendientesAsync(db, ct))
                pendientes.Add(new EnPendiente(e.Id, e.Tipo, e.VentaId, await CajaDeLaFilaAsync(db, e, ct)));
            // Un turno del puente que terminó se cierra al final de la vuelta (R-c, A11-61): aun con la bandeja vacía, antes va el respaldo del día.
            hayQueCerrar = pendientes.Count == 0 && await TerminoElDelPuenteAsync(db, ct);
        }
        var hoy = Hoy();
        // El respaldo del día: antes de escribir (o en cuanto la lectura ve que eleventa contesta), y después de una falla,
        // cada pocos minutos. Sin la ruta de gbak no hay con qué: si es obligatorio, no se escribe (la pantalla lo dice).
        if ((pendientes.Count > 0 || hayQueCerrar || _respaldarPronto) && respaldo.Configurado && !HayRespaldoDelDia(hoy)
            && reloj.GetUtcNow().UtcDateTime >= _respaldoDespuesUtc)
            await RespaldarAsync(hoy, ct);
        _respaldarPronto = false;
        if (!PuedeEscribir(hoy))
            return;
        // Eleventa tiene una versión de su base que no se probó: lo de la bandeja espera; cada tanto se vuelve a intentar (lo primero revisa la versión).
        if (_versionSinProbar is { } sinProbar && reloj.GetUtcNow().UtcDateTime < sinProbar.RevisarDespuesUtc)
            return;
        // Cada caja del POS con su fila (el modo multicaja con el puente, 2026-11-09): si lo de una no entra (su eleventa no tiene turno
        // abierto, le falta su caja de allá), lo suyo espera y lo de las demás sigue. La devolución de una venta que no entró también
        // espera, sea de la caja que sea. Sin red no entra lo de nadie: no se le insiste a eleventa con lo de cada caja.
        var porId = pendientes.ToDictionary(e => e.Id);
        var (detenidas, ventasQueEsperan) = (new HashSet<Guid>(), new HashSet<Guid>());
        var delCatalogo = 0;
        foreach (var id in VentaAntesQueSuDevolucion(pendientes))
        {
            var e = porId[id];
            // Un tope por vuelta para el catálogo: lo demás de la bandeja sigue, y lo que falta va en la siguiente.
            if (e.Tipo is TipoEnvioEleventa.Producto or TipoEnvioEleventa.Departamento
                && (++delCatalogo > CatalogoPorVuelta || reloj.GetUtcNow().UtcDateTime < _catalogoSinRedHastaUtc))
                continue;
            // El ajuste de un conteo, el catálogo y una recepción no dependen de nada de la bandeja (no llevan turno ni ticket): no esperan
            // detrás de lo que detiene a su caja, ni la detienen si no entran (2026-11-27). Sin red, sí: no entra lo de nadie.
            var esAjuste = e.Tipo.SinTurno();
            var espera = !esAjuste && (detenidas.Contains(e.Caja)
                || e.Tipo is TipoEnvioEleventa.Cancelacion or TipoEnvioEleventa.Devolucion && e.VentaId is { } suVenta && ventasQueEsperan.Contains(suVenta));
            if (!espera && await UnoAsync(async db => await db.EnviosAEleventa.FindAsync([id], ct) is not { Estado: EstadoEnvioEleventa.Pendiente } envio
                    || await MandarAsync(db, envio, ct), ct, delCatalogo: e.Tipo.SinTurno()))
                continue;
            if (!espera && reloj.GetUtcNow().UtcDateTime < _sinRedHastaUtc)
                return;
            // Eleventa tiene una versión de su base que no se probó (lo acaba de ver este intento, o la lectura): no se intenta lo que sigue,
            // tampoco lo que no lleva turno; espera a la siguiente revisión (A11-54).
            if (_versionSinProbar is { } sinProbarAhora && reloj.GetUtcNow().UtcDateTime < sinProbarAhora.RevisarDespuesUtc)
                return;
            // Eleventa se restauró a medio recorrido: el puente ya se detuvo, no se le insiste con lo que sigue.
            if (esAjuste && await UnoAsync(async db => await RestauracionDeEleventa.DetencionAsync(db, ct) is not null, ct))
                return;
            if (esAjuste)
                continue;
            detenidas.Add(e.Caja);
            if (e is { Tipo: TipoEnvioEleventa.Venta, VentaId: { } venta })
                ventasQueEsperan.Add(venta);
        }
        // El turno del puente que terminó (ninguno de sus turnos sigue abierto aquí y no falta nada por llegar) se cierra aquí (R-c, A11-61).
        await UnoAsync(async db => await CerrarSiTerminoAsync(db, ct), ct);
    }

    /// <summary>
    /// Por qué lo del catálogo no se escribe ahora: a esta PC le falta la opción. Vacío, va. Que se haya apagado el interruptor con eleventa no lo
    /// detiene: lo que está en la bandeja se manda siempre (terminar el puente, sección 5, G2 a).
    /// </summary>
    private string? PorQueNoVaElCatalogo() => CatalogoPermitido ? null : CatalogoParaEleventa.SinLaOpcion;

    /// <summary>
    /// El aviso de que lo del catálogo no baja a eleventa porque esta PC ya no lo deja (le quitaron la opción): se pone o se quita.
    /// </summary>
    private static async Task AvisoSinLaOpcionAsync(PosDbContext db, bool falta, CancellationToken ct)
    {
        if (await IdentidadDeLaInstalacion.SucursalAsync(db, ct) is not { } sucursal)
            return;
        var avisos = new RegistroAvisos(db);
        if (falta)
            await avisos.PonerAsync(new AvisoNuevo(sucursal, ModulosDeAvisos.Eleventa.Clave, CatalogoParaEleventa.ClaveSinLaOpcion, NivelAviso.Atencion,
                "El catálogo no llega a eleventa", CatalogoParaEleventa.SinLaOpcion), ct);
        else
            await avisos.QuitarAsync(sucursal, ModulosDeAvisos.Eleventa.Clave, CatalogoParaEleventa.ClaveSinLaOpcion, ct: ct);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Si esa falla cuenta como un rechazo de eleventa para lo del catálogo (<see cref="RechazosDelCatalogo"/>): no la red ni el tiempo,
    /// no un choque de candados, no un intento que buscaba lo de antes, no la configuración (usuario, clave o ruta de la base) ni la espera
    /// de un turno. Lo mismo que cuenta para dar algo por atorado.
    /// </summary>
    internal static bool EsRechazoDelCatalogo(Exception ex, bool buscando = false) =>
        !EsDeRed(ex) && !EsChoqueDeCandados(ex) && !buscando && !CorteEnElPiloto.EsEspera(ex.Message) && !LectorEleventa.EsDeConfiguracion(ex)
        && !BaseNoDisponible(ex);

    /// <summary>La base de eleventa en mantenimiento (apagada con gfix, o no disponible): no es que rechace lo que se le manda.</summary>
    private static bool BaseNoDisponible(Exception ex) =>
        ex is FbException f && f.Errors.Any(e => e.Number is 335544528 /* shutdown */ or 335544506 /* shutinprog */ or 335544375 /* unavailable */)
        || ex.InnerException is { } interna && BaseNoDisponible(interna);

    /// <summary>Hasta cuándo el cobro no espera a eleventa (después de una falla de red de una venta). Para las pruebas.</summary>
    internal DateTime SinRedHastaUtc => _sinRedHastaUtc;

    private int _vueltasIniciadas;
    private int _vueltaTerminada;

    /// <summary>
    /// Cuántas vueltas de la bandeja se han empezado, y cuál fue la última que terminó (con lo de después de recorrerla: el cierre del turno del
    /// puente que terminó). Para las pruebas: lo de una vuelta que empezó después de pedirla ya pasó.
    /// </summary>
    internal (int Iniciadas, int Terminada) Vueltas => (Volatile.Read(ref _vueltasIniciadas), Volatile.Read(ref _vueltaTerminada));

    private static bool DelCatalogo(EnvioAEleventa envio) => envio.Tipo is TipoEnvioEleventa.Producto or TipoEnvioEleventa.Departamento;

    /// <summary>
    /// Lo que no lleva turno (<see cref="TiposDeEnvioEleventa.SinTurno"/>): lo que le pase no cuenta como lo atorado ni como el último error de las
    /// ventas, así una venta atorada sigue llegando a <see cref="IntentosParaAtorado"/> (revisión de #305).
    /// </summary>
    private static bool DeFondo(EnvioAEleventa envio) => envio.Tipo.SinTurno();

    /// <summary>
    /// Una recepción que no se manda ahora (el interruptor apagado, el alta de un producto que espera): se dice en la bandeja y espera. Si ya se
    /// había intentado, antes se busca en eleventa por su marca: un intento que se cortó pudo dejarla allá, y entonces ya quedó (revisión de
    /// #305; si no, la lectura la tendría «en camino» para siempre).
    /// </summary>
    private async Task<bool> EsperaLaRecepcionAsync(PosDbContext db, EnvioAEleventa envio, string porque, CancellationToken ct)
    {
        // Solo la primera vez que espera por eso: si ya se buscó y no estaba, no se le pregunta a eleventa en cada vuelta (revisión de #305).
        if (envio.Intentos > 0 && envio.Error != porque)
        {
            try
            {
                if (await YaEstaEnEleventaAsync(db, envio) is { Recibos: { } recibos })
                {
                    (envio.Estado, envio.EnviadaUtc, envio.Error, envio.IdEleventa) =
                        (EstadoEnvioEleventa.Enviada, reloj.GetUtcNow().UtcDateTime, null, recibos[0].ReciboId);
                    await RecepcionesParaEleventa.AlQuedarAsync(db, envio, recibos, ct);
                    await db.SaveChangesAsync(ct);
                    Anotar(LogLevel.Information, await QueEsAsync(db, envio, ct), envio, "sin mandarla", null, "ya estaba en eleventa (de un intento anterior)");
                    return true;
                }
                // Ya se sabe que no está: la lectura deja de tenerla «en camino».
                EnCurso.Rechazado(envio.Id);
            }
            catch (Exception ex) when (ex is not OperationCanceledException && (EsDeRed(ex) || ex is FbException or ChoqueConEleventa or TimeoutException))
            {
                // Sin eleventa no se sabe: se busca en la siguiente vuelta.
                envio.Error = Recortar($"{porque} (No se pudo revisar en eleventa si un intento anterior ya la dejó allá: se revisa en la siguiente vuelta.)");
                await db.SaveChangesAsync(ct);
                return false;
            }
        }
        envio.Error = Recortar(porque);
        await db.SaveChangesAsync(ct);
        return false;
    }

    /// <summary>
    /// El orden de la bandeja (central-catalogo-unico.md, paso A3 y nota baja #362): primero los productos nuevos (para que sus ventas
    /// no salgan como artículo común), después las ventas y demás operaciones con turno, luego los cambios de catálogo de ediciones reales
    /// en el POS, y al final los renglones de la primera pasada que nadie tocó.
    /// </summary>
    internal static async Task<List<EnvioAEleventa>> OrdenarPendientesAsync(PosDbContext db, CancellationToken ct = default)
    {
        var todos = await db.EnviosAEleventa.AsNoTracking().Where(e => e.Estado == EstadoEnvioEleventa.Pendiente).OrderBy(e => e.CreadoUtc).ToListAsync(ct);
        var yaEstan = await ConEleventaAsync(db, todos, ct);
        var editadas = await EditadasEnElPosAsync(db, todos, yaEstan, ct);
        return todos.OrderBy(e => e.Tipo == TipoEnvioEleventa.Departamento ? 0
            : e.Tipo != TipoEnvioEleventa.Producto ? 1
            : !yaEstan.Contains(e.VarianteId!.Value) ? 0
            : editadas.Contains(e.Id) ? 2 : 3).ToList();
    }

    /// <summary>De los productos del catálogo en la bandeja, los que eleventa ya tiene (su mapeo): sus cambios no detienen nada.</summary>
    private static async Task<HashSet<Guid>> ConEleventaAsync(PosDbContext db, IEnumerable<EnvioAEleventa> envios, CancellationToken ct)
    {
        var variantes = envios.Where(e => e.Tipo == TipoEnvioEleventa.Producto && e.VarianteId is not null).Select(e => e.VarianteId!.Value).ToHashSet();
        if (variantes.Count == 0)
            return [];
        var mapeadas = await db.MapeosImportacion.AsNoTracking().Where(m => m.Origen == SincronizacionEleventa.Origen && m.Entidad == nameof(Nucleo.Catalogo.Variante))
            .Select(m => m.IdNuevo).Distinct().ToListAsync(ct);
        return mapeadas.Where(variantes.Contains).ToHashSet();
    }

    /// <summary>
    /// De los cambios de producto que eleventa ya tiene, los envíos cuya variante (su producto, presentaciones, precios generales, códigos o
    /// costo capturado) se guardó en el POS desde que entró a la bandeja (nota baja #362): se adelantan a los renglones de la primera pasada
    /// que nadie tocó.
    /// </summary>
    private static async Task<HashSet<Guid>> EditadasEnElPosAsync(PosDbContext db, IEnumerable<EnvioAEleventa> envios, HashSet<Guid> yaEstan, CancellationToken ct)
    {
        var cambios = envios.Where(e => e.Tipo == TipoEnvioEleventa.Producto && e.VarianteId is { } v && yaEstan.Contains(v)).ToList();
        if (cambios.Count == 0)
            return [];
        var variantesIds = cambios.Select(e => e.VarianteId!.Value).Distinct().ToList();
        var ultimaPorVariante = new Dictionary<Guid, DateTime>();
        void Anotar(Guid varianteId, DateTime fecha)
        {
            if (!ultimaPorVariante.TryGetValue(varianteId, out var previa) || fecha > previa)
                ultimaPorVariante[varianteId] = fecha;
        }
        var productoDe = new Dictionary<Guid, Guid>();
        foreach (var grupo in variantesIds.Chunk(500))
        {
            foreach (var v in await db.Variantes.AsNoTracking().Where(x => grupo.Contains(x.Id))
                         .Select(x => new { x.Id, x.ProductoId, x.ModificadoUtc }).ToListAsync(ct))
            {
                productoDe[v.Id] = v.ProductoId;
                Anotar(v.Id, v.ModificadoUtc);
            }
            foreach (var p in await db.Presentaciones.AsNoTracking().Where(x => grupo.Contains(x.VarianteId))
                         .Select(x => new { x.VarianteId, x.ModificadoUtc }).ToListAsync(ct))
                Anotar(p.VarianteId, p.ModificadoUtc);
            foreach (var p in await db.Precios.AsNoTracking().Where(x => grupo.Contains(x.VarianteId) && x.SucursalId == null)
                         .Select(x => new { x.VarianteId, x.ModificadoUtc }).ToListAsync(ct))
                Anotar(p.VarianteId, p.ModificadoUtc);
            foreach (var c in await (from cb in db.CodigosBarras.AsNoTracking()
                                     join pr in db.Presentaciones.AsNoTracking() on cb.PresentacionId equals pr.Id
                                     where grupo.Contains(pr.VarianteId)
                                     select new { pr.VarianteId, cb.ModificadoUtc }).ToListAsync(ct))
                Anotar(c.VarianteId, c.ModificadoUtc);
            foreach (var c in await db.CostosCapturados.AsNoTracking().Where(x => grupo.Contains(x.VarianteId))
                         .Select(x => new { x.VarianteId, x.FechaUtc }).ToListAsync(ct))
                Anotar(c.VarianteId, c.FechaUtc);
        }
        var porProducto = productoDe.GroupBy(p => p.Value).ToDictionary(g => g.Key, g => g.Select(x => x.Key).ToList());
        foreach (var grupo in porProducto.Keys.Chunk(500))
            foreach (var p in await db.Productos.AsNoTracking().Where(x => grupo.Contains(x.Id))
                         .Select(x => new { x.Id, x.ModificadoUtc }).ToListAsync(ct))
                foreach (var vId in porProducto[p.Id])
                    Anotar(vId, p.ModificadoUtc);

        return cambios.Where(e => ultimaPorVariante.TryGetValue(e.VarianteId!.Value, out var ultima) && ultima >= e.CreadoUtc)
            .Select(e => e.Id).ToHashSet();
    }

    /// <param name="Caja">La caja del POS en cuya fila va (<see cref="CajaDeLaFilaAsync"/>).</param>
    private sealed record EnPendiente(Guid Id, TipoEnvioEleventa Tipo, Guid? VentaId, Guid Caja);

    /// <summary>La caja del POS en cuya fila va algo de la bandeja; si ya no se sabe (no debería), todas en una misma.</summary>
    private static async Task<Guid> CajaDeLaFilaAsync(PosDbContext db, EnvioAEleventa envio, CancellationToken ct)
    {
        try
        {
            return await CajaDelPosAsync(db, envio, ct) ?? Guid.Empty;
        }
        catch (InvalidOperationException)
        {
            return Guid.Empty;
        }
    }

    /// <summary>Si en la bandeja hay algo pendiente de esa misma caja del POS de antes que eso: va primero.</summary>
    private static async Task<bool> HayAlgoAntesAsync(PosDbContext db, EnvioAEleventa envio, CancellationToken ct)
    {
        // Un producto de la venta que todavía no está en eleventa (su alta espera en la bandeja): va primero, en la
        // vuelta, para que la venta no vaya como artículo común. Un cambio a uno que eleventa ya tiene no la detiene.
        if (envio is { Tipo: TipoEnvioEleventa.Venta, VentaId: { } ventaId }
            && await db.EnviosAEleventa.AsNoTracking().AnyAsync(e => e.Tipo == TipoEnvioEleventa.Producto && e.Estado == EstadoEnvioEleventa.Pendiente
                && db.VentasLineas.Any(l => l.VentaId == ventaId && l.VarianteId == e.VarianteId)
                && !db.MapeosImportacion.Any(m => m.Origen == SincronizacionEleventa.Origen && m.Entidad == "Variante" && m.IdNuevo == e.VarianteId), ct))
            return true;
        // Una recepción de antes con productos de la venta (recibir-mercancia-con-eleventa.md, R2; revisión de #305): va primero, en la vuelta, para
        // que eleventa no venda lo que todavía no recibió. Si espera por otra cosa (el interruptor apagado, un alta) o ya falló, no detiene la venta.
        if (envio is { Tipo: TipoEnvioEleventa.Venta, VentaId: { } deLaVenta }
            && await db.EnviosAEleventa.AsNoTracking().AnyAsync(e => e.Tipo == TipoEnvioEleventa.Recepcion && e.Estado == EstadoEnvioEleventa.Pendiente
                && e.Error == null && e.CreadoUtc < envio.CreadoUtc
                && db.RecepcionesEnEleventa.Any(r => r.EnvioId == e.Id && r.QuitadoUtc == null
                    && db.VentasLineas.Any(l => l.VentaId == deLaVenta && l.VarianteId == r.VarianteId)), ct))
            return true;
        var caja = await CajaDeLaFilaAsync(db, envio, ct);
        foreach (var antes in await db.EnviosAEleventa.AsNoTracking()
                     .Where(e => e.Estado == EstadoEnvioEleventa.Pendiente && e.CreadoUtc < envio.CreadoUtc && !TiposDeEnvioEleventa.Todos.Contains(e.Tipo))
                     .OrderBy(e => e.CreadoUtc).ToListAsync(ct))
            if (await CajaDeLaFilaAsync(db, antes, ct) == caja)
                return true;
        return false;
    }

    /// <summary>
    /// El orden de la bandeja, salvo que la venta siempre va antes que su cancelación o devolución: si la hora de la PC regresó, la
    /// devolución pudo quedar antes, y sin su venta no se puede armar (se atoraría ahí para siempre).
    /// </summary>
    private static List<Guid> VentaAntesQueSuDevolucion(List<EnPendiente> pendientes)
    {
        var orden = new List<Guid>(pendientes.Count);
        var ventas = pendientes.Where(e => e.Tipo == TipoEnvioEleventa.Venta && e.VentaId is not null).ToDictionary(e => e.VentaId!.Value, e => e.Id);
        foreach (var e in pendientes)
        {
            if (e.Tipo is TipoEnvioEleventa.Cancelacion or TipoEnvioEleventa.Devolucion && e.VentaId is { } venta && ventas.Remove(venta, out var suVenta))
                orden.Add(suVenta);
            if (e.Tipo != TipoEnvioEleventa.Venta || e.VentaId is { } propia && ventas.Remove(propia))
                orden.Add(e.Id);
        }
        return orden;
    }

    /// <summary>La venta recién cobrada, ya: su folio de eleventa (el que sale en el ticket) o por qué sale con el de la caja.</summary>
    private async Task<(int? Folio, string? Porque)> VentaAlCobrarAsync(Guid ventaId, CancellationToken ct)
    {
        (int? Folio, string? Porque) resultado = (null, "no se pudo preparar el envío (el error está en este registro); se manda en la vuelta");
        await UnoAsync(async db =>
        {
            if (await db.EnviosAEleventa.SingleOrDefaultAsync(e => e.Tipo == TipoEnvioEleventa.Venta && e.VentaId == ventaId, ct) is not { } envio)
            {
                resultado = (null, "no estaba en la bandeja");
                return true;
            }
            await RevisarBaseAsync(db, ct);
            // Eleventa se restauró (no se escribe hasta reanudar) o falta el respaldo del día (lo hace la vuelta, que después
            // la manda): el ticket sale con el folio de la caja.
            if (await RestauracionDeEleventa.DetencionAsync(db, ct) is not null)
            {
                resultado = (null, "el puente con eleventa está detenido (eleventa se restauró): espera en la bandeja");
                return true;
            }
            if (!PuedeEscribir(Hoy()))
            {
                Despertar();
                resultado = (null, "falta el respaldo de eleventa del día: se manda en cuanto esté");
                return true;
            }
            if (_versionSinProbar is not null)
            {
                resultado = (null, "eleventa tiene una versión de su base en la que el puente no se probó: espera en la bandeja");
                return true;
            }
            // Lo que estaba antes en la bandeja va primero: se pide la vuelta y el ticket sale con el folio de la caja.
            if (await HayAlgoAntesAsync(db, envio, ct))
            {
                Despertar();
                resultado = (null, "había algo antes en la bandeja: va primero y esta se manda en la vuelta");
                return true;
            }
            // Con turno propio, lo que cierra el turno del puente que terminó (o lo comparte, huérfano) va en la vuelta (A11-61): al cobrar solo va lo
            // que es una sola escritura, y la vuelta decide igual.
            if (await AlCobrarVaEnLaVueltaAsync(db, envio, ct) is { } enLaVuelta)
            {
                Despertar();
                resultado = (null, enLaVuelta);
                return true;
            }
            var entro = await MandarAsync(db, envio, ct, alCobrar: true);
            // Con un folio que otra caja repitió, el ticket sale con el de la caja (ApiCaja.TicketAsync).
            resultado = envio switch
            {
                { Estado: EstadoEnvioEleventa.Enviada, FolioEleventa: { } folio, FolioRepetido: false } => (folio, null),
                { Estado: EstadoEnvioEleventa.Enviada, FolioEleventa: { } repetido } => (null, $"eleventa le dio el folio {repetido}, que otra caja usó al mismo tiempo"),
                { Estado: EstadoEnvioEleventa.PorRevisar } => (null, $"quedó por revisar: {envio.Error}"),
                { Estado: EstadoEnvioEleventa.Pendiente } => (null, $"no entró ({envio.Error}): se manda en la vuelta"),
                _ => (null, $"quedó {envio.Estado}"),
            };
            return entro;
        }, ct);
        return resultado;
    }

    /// <summary>
    /// Al cobrar, con turno propio: si la venta cierra el turno del puente que terminó o lo comparte huérfano (A11-61), va en la vuelta, con por qué
    /// (el renglón del registro lo dice). Así el cajero nunca espera dos escrituras; al cobrar solo va lo que es una (abrir un turno del puente va
    /// en la misma transacción que la venta). Vacío si va ya. Solo lee la base del POS.
    /// </summary>
    private async Task<string?> AlCobrarVaEnLaVueltaAsync(PosDbContext db, EnvioAEleventa envio, CancellationToken ct)
    {
        if (await DestinoAsync(db, envio, ct) is not var (_, caja) || !caja.SoloTurnoPropio)
            return null;
        return (await TurnoPropioEnEleventa.DondeVaAsync(db, caja.CajaId, await TurnoAquiSinFallarAsync(db, envio, ct), ct)).Donde switch
        {
            TurnoPropioEnEleventa.DondeVa.CerrarYAbrir => "el turno del puente anterior ya terminó: se cierra en la vuelta y esta va detrás",
            TurnoPropioEnEleventa.DondeVa.CompartidoHuerfano =>
                "el turno del puente sigue esperando el cierre de uno de sus turnos (o algo sin confirmar): esta va en la vuelta",
            _ => null,
        };
    }

    /// <summary>Por qué el puente no pudo cerrar su turno, si es un rechazo de eleventa (cuenta para lo atorado) y si lo dice el aviso de R-c.</summary>
    private sealed record NoSeCerro(string Motivo, bool Rechazo, bool ConAviso);

    /// <summary>
    /// Cierra en eleventa el turno del puente que terminó (A11-61): antes de abrir otro (R-d) o al final de la vuelta (R-c). Solo ese, por su número
    /// o su <c>INICIO_EN</c> (<see cref="CorteDelPos.SoloEse"/>), y sin diferencia: no escribe ninguna entrada ni salida, así que repetirlo no anota
    /// nada dos veces, y si allá ya no está abierto no escribe nada. Con las guardas de cualquier escritura: la huella de lo último que escribió el
    /// puente, la versión de la base de eleventa, que nadie haya entrado a esa caja y que no haya un turno ajeno. Sin cancelar a media escritura: si
    /// no contesta a tiempo se deja de esperar, y lo que confirme tarde se deshace. Se anota cerrado aquí, y se guarda, antes de abrir otro. Vacío si
    /// se cerró; si no, por qué. Sin red, deja al puente «sin red» como un envío cualquiera.
    /// </summary>
    private async Task<NoSeCerro?> CerrarElDelPuenteAsync(PosDbContext db, ServidorEleventa servidor, CajaEnEleventa caja, TurnoPropioDeEleventa propio,
        string porque, CancellationToken ct)
    {
        var dejado = new StrongBox<int>();
        var paraCerrar = caja with
        {
            Huella = await RestauracionDeEleventa.HuellaAsync(db, reloj.GetUtcNow().UtcDateTime, RestauracionDeEleventa.AlEscribir, ct),
            SigueEsperando = () => Volatile.Read(ref dejado.Value) == 0,
            Versiones = opciones.Probadas(),
            TurnoPropio = TurnoPropioEnEleventa.ParaEleventa(propio),
        };
        var ahora = reloj.GetUtcNow().UtcDateTime;
        var numero = propio.TurnoEleventa?.ToString(CultureInfo.InvariantCulture) ?? "—";
        try
        {
            var cierre = await EnvioEleventa.CerrarTurnoAsync(servidor, paraCerrar, HoraMexico.ALocal(ahora), 0m, FirebirdSinCancelar.Nunca,
                new CorteDelPos(CierraElTurno: true, SoloEse: true)).WaitAsync(opciones.EsperaMaxima, ct);
            propio.CerradoUtc = reloj.GetUtcNow().UtcDateTime;
            await db.SaveChangesAsync(CancellationToken.None);
            log.LogInformation("Turno propio · el puente cerró el turno {Turno} del POS en eleventa, {Porque}{YaEstaba}", numero, porque,
                cierre.YaEstaba ? " (allá ya no estaba abierto)" : "");
            return null;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            Volatile.Write(ref dejado.Value, 1);
            throw;
        }
        catch (EleventaDeOtraVersion ex)
        {
            _sinRedHastaUtc = default;
            VersionLeida(ex.Version);
            log.LogError("Turno propio · no se cerró el turno {Turno} del POS en eleventa: {Motivo}", numero, ex.Message);
            return new NoSeCerro(ex.Message, Rechazo: false, ConAviso: false);
        }
        catch (EleventaRestaurada ex)
        {
            _sinRedHastaUtc = default;
            await DetenerAsync(db, ex.Restauracion, CancellationToken.None);
            return new NoSeCerro(ex.Message, Rechazo: false, ConAviso: false);
        }
        catch (Exception ex)
        {
            Volatile.Write(ref dejado.Value, 1);
            var motivo = LectorEleventa.Explicar(ex, servidor);
            if (EsDeRed(ex))
            {
                _sinRedHastaUtc = ahora + SinRedPor;
                log.LogWarning("Turno propio · no se cerró el turno {Turno} del POS en eleventa ({Porque}): {Motivo} Se vuelve a intentar.", numero, porque, motivo);
                return new NoSeCerro(motivo, Rechazo: false, ConAviso: false);
            }
            _sinRedHastaUtc = default;
            // Alguien entró a eleventa en esa caja, o tiene abierto un turno ajeno: espera, no es un rechazo. Un choque de candados, la configuración o la
            // base en mantenimiento tampoco lo son.
            var espera = TurnoPropioEnEleventa.EsEspera(ex.Message);
            var rechazo = !espera && !EsChoqueDeCandados(ex) && !LectorEleventa.EsDeConfiguracion(ex) && !BaseNoDisponible(ex);
            log.LogWarning(ex is FbException ? null : ex, "Turno propio · no se cerró el turno {Turno} del POS en eleventa ({Porque}): {Motivo} Se vuelve a intentar.",
                numero, porque, motivo);
            return new NoSeCerro(motivo, rechazo, ConAviso: espera || rechazo);
        }
    }

    /// <summary>
    /// R-d sin poder cerrar el turno del puente anterior: lo que se iba a mandar espera, pendiente y con el porqué. No se intentó, así que no cuenta
    /// como intento; si eleventa lo rechaza (no la red, no una espera), cuenta para lo atorado como cualquier rechazo.
    /// </summary>
    private async Task<bool> NoSeCerroAntesAsync(PosDbContext db, EnvioAEleventa envio, NoSeCerro noSeCerro, bool alCobrar, CancellationToken ct)
    {
        envio.Error = Recortar(TurnoPropioEnEleventa.AntesCerrar(noSeCerro.Motivo));
        if (!DeFondo(envio))
        {
            _ultimoError = envio.Error;
            _rechazado = noSeCerro.Rechazo ? new Rechazo(envio.Id, _rechazado is { } antes && antes.Id == envio.Id ? antes.Veces + 1 : 1) : null;
        }
        await db.SaveChangesAsync(CancellationToken.None);
        Anotar(LogLevel.Warning, await QueEsAsync(db, envio, ct), envio, alCobrar ? "al cobrar, sin mandarla" : "sin mandarla", null, $"espera: {envio.Error}");
        return false;
    }

    /// <summary>Si con turno propio el turno del puente abierto terminó: la vuelta lo cierra al final (R-c), y antes pide el respaldo del día.</summary>
    private async Task<bool> TerminoElDelPuenteAsync(PosDbContext db, CancellationToken ct) =>
        opciones.ParaEscribir() is { Caja.SoloTurnoPropio: true } destino
        && await TurnoPropioEnEleventa.AbiertoAsync(db, destino.Caja.CajaId, ct) is { } abierto
        && (await TurnoPropioEnEleventa.ComoVaAsync(db, abierto.Id, ct: ct)).Termino;

    /// <summary>
    /// R-c (A11-61), al final de la vuelta, si llegó hasta ahí (si se cortó antes, por la red, la versión o una restauración, no corre): si el turno
    /// del puente abierto terminó (ninguno de sus turnos sigue abierto aquí y no falta nada por llegar), el puente lo cierra, sin diferencia. Detrás de
    /// lo mismo que cualquier escritura: la vuelta ya pasó el respaldo del día, la detención y la versión, y <see cref="CerrarElDelPuenteAsync"/> revisa
    /// la huella, la versión, quién entró a esa caja y el turno ajeno. Sin red hace poco, espera a la siguiente vuelta (como la revisión de los
    /// folios). Si eleventa no lo deja (alguien entró, un turno ajeno, un rechazo), lo dice un aviso del módulo Eleventa, que se quita cuando el turno
    /// se cierra; sin red no hay aviso: el puente ya dice que eleventa no contesta, y un aviso por cada corte de la red parpadearía.
    /// </summary>
    private async Task<bool> CerrarSiTerminoAsync(PosDbContext db, CancellationToken ct)
    {
        if (opciones.ParaEscribir() is not var (servidor, caja) || !caja.SoloTurnoPropio)
            return true;
        if (await TurnoPropioEnEleventa.AbiertoAsync(db, caja.CajaId, ct) is not { } abierto
            || !(await TurnoPropioEnEleventa.ComoVaAsync(db, abierto.Id, ct: ct)).Termino)
        {
            await AvisoSinCerrarAsync(db, null, ct);
            return true;
        }
        var ahora = reloj.GetUtcNow().UtcDateTime;
        if (ahora < _sinRedHastaUtc || _versionSinProbar is { } sinProbar && ahora < sinProbar.RevisarDespuesUtc
            || await RestauracionDeEleventa.DetencionAsync(db, ct) is not null)
            return true;
        var noSeCerro = await CerrarElDelPuenteAsync(db, servidor, caja, abierto, "que ya no tenía turnos abiertos aquí ni nada por llegar", ct);
        if (noSeCerro is null || noSeCerro.ConAviso)
            await AvisoSinCerrarAsync(db, noSeCerro?.Motivo, ct);
        return true;
    }

    /// <summary>El aviso de R-c: con el motivo se pone (o se actualiza); sin él se quita.</summary>
    private static async Task AvisoSinCerrarAsync(PosDbContext db, string? motivo, CancellationToken ct)
    {
        if (await IdentidadDeLaInstalacion.SucursalAsync(db, ct) is not { } sucursal)
            return;
        var avisos = new RegistroAvisos(db);
        if (motivo is null)
            await avisos.QuitarAsync(sucursal, ModulosDeAvisos.Eleventa.Clave, TurnoPropioEnEleventa.ClaveSinCerrar, ct: ct);
        else
            await avisos.PonerAsync(new AvisoNuevo(sucursal, ModulosDeAvisos.Eleventa.Clave, TurnoPropioEnEleventa.ClaveSinCerrar, NivelAviso.Atencion,
                TurnoPropioEnEleventa.SinCerrarTitulo, TurnoPropioEnEleventa.SinCerrar(motivo)), ct);
        if (db.ChangeTracker.HasChanges())
            await db.SaveChangesAsync(ct);
    }

    public const string LoQueNoSePudoPreparar = "No se pudo preparar lo que sigue en la bandeja: se vuelve a intentar solo; si sigue igual, avísale al dueño.";

    /// <summary>Uno a la vez, cada uno con su propia base. Falso si no entró (lo que sigue tiene que esperar).</summary>
    /// <param name="delCatalogo">Lo del catálogo: si no se pudo preparar, no lo dice la pantalla de la bandeja de las ventas.</param>
    private async Task<bool> UnoAsync(Func<PosDbContext, Task<bool>> trabajo, CancellationToken ct, bool delCatalogo = false)
    {
        await _uno.WaitAsync(ct);
        try
        {
            using var alcance = alcances.CreateScope();
            return await trabajo(alcance.ServiceProvider.GetRequiredService<PosDbContext>());
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // De esta base, no de eleventa: se queda en la bandeja y se intenta en la siguiente vuelta.
            log.LogError(ex, "No se pudo preparar un envío a eleventa.");
            // También en la pantalla: si no, lo que sigue en la bandeja esperaría sin decir por qué. Lo del catálogo no detiene nada.
            if (!delCatalogo)
                _ultimoError = LoQueNoSePudoPreparar;
            return false;
        }
        finally
        {
            _uno.Release();
        }
    }

    /// <summary>
    /// Arma y manda uno de la bandeja. Verdadero si ya no está pendiente (entró, se descartó o queda por revisar). Cada intento
    /// deja su renglón en el registro del servicio (<see cref="Anotar"/>): qué, cuánto tardó y cómo quedó, con el error de la vez
    /// que no entró (en la bandeja solo queda el último, y se borra en cuanto entra).
    /// </summary>
    /// <param name="alCobrar">El intento de cuando se cobró, que el cajero esperó; si no, el de la vuelta de fondo.</param>
    private async Task<bool> MandarAsync(PosDbContext db, EnvioAEleventa envio, CancellationToken ct, bool alCobrar = false)
    {
        if (await DestinoAsync(db, envio, ct) is not var (servidor, caja))
        {
            // A su caja del POS le falta su caja de eleventa: espera aquí, dicho en la pantalla, y lo de las demás cajas sigue.
            envio.Error = Recortar(await FaltaLaCajaAsync(db, envio, ct));
            if (!DeFondo(envio))
                _ultimoError = envio.Error;
            await db.SaveChangesAsync(ct);
            return false;
        }
        // La escritura va sin cancelación: con Firebird 2.0 cancelar truena el servicio (FirebirdSinCancelar). Si tarda más de
        // la cuenta se deja de esperar, y lo que alcance a guardar lo encuentra la marca en el siguiente intento.
        var escritura = FirebirdSinCancelar.Nunca;
        // Si este intento ya se dio por perdido: lo que se dejó de esperar no empieza a escribir si conecta tarde, y lo que
        // llega a confirmar tarde se deshace (revisión del 2026-10-17): si no, entraría cuando aquí ya se decidió sin ella.
        var perdido = 0;
        // Lo último que escribió el puente: si eleventa ya no lo tiene (se restauró un respaldo), no se escribe nada.
        caja = caja with
        {
            Huella = await RestauracionDeEleventa.HuellaAsync(db, reloj.GetUtcNow().UtcDateTime, RestauracionDeEleventa.AlEscribir, ct),
            SigueEsperando = () => Volatile.Read(ref perdido) == 0,
            // Y solo en una versión de su base en la que el puente se probó (auditoría 2, A11-54).
            Versiones = opciones.Probadas(),
        };
        // El turno propio (TurnoPropioEnEleventa): todas las cajas del POS escriben en el turno que abrió el puente, anotado en esta base.
        // Lo que lleva turno lo toma de ahí (o lo anota, con su hora de inicio, antes de abrirlo allá: se guarda abajo, antes de escribir);
        // el cierre y el ajuste de un conteo no abren uno.
        TurnoPropioDeEleventa? propio = null;
        if (caja.SoloTurnoPropio)
        {
            if (envio.Tipo == TipoEnvioEleventa.CierreDeTurno || envio.Tipo.SinTurno())
                propio = await TurnoPropioEnEleventa.AbiertoAsync(db, caja.CajaId, ct);
            else
            {
                // Lo de un turno del POS que no escribió en el turno del puente abierto nunca entra en uno que terminó (ya no tiene turnos abiertos
                // aquí ni nada por llegar): el puente lo cierra, sin diferencia, y abre otro con el fondo que toca (auditoría 2, A11-61). Si ese
                // turno sigue esperando el cierre de uno de los suyos, o algo sin confirmar, se comparte: una caja no detiene lo de otra.
                var (donde, abierto) = await TurnoPropioEnEleventa.DondeVaAsync(db, caja.CajaId, await TurnoAquiSinFallarAsync(db, envio, ct), ct);
                if (donde == TurnoPropioEnEleventa.DondeVa.CerrarYAbrir && abierto is not null
                    && await CerrarElDelPuenteAsync(db, servidor, caja, abierto, "antes de abrir otro para lo que sigue", ct) is { } noSeCerro)
                    return await NoSeCerroAntesAsync(db, envio, noSeCerro, alCobrar, ct);
                propio = await TurnoPropioEnEleventa.ParaEscribirAsync(db, caja.CajaId, await FondoDelTurnoAsync(db, envio, ct), reloj.GetUtcNow().UtcDateTime, ct);
                if (donde == TurnoPropioEnEleventa.DondeVa.CompartidoHuerfano)
                    log.LogInformation("Turno propio · {Que} entra en el turno {Turno} del POS en eleventa, que ya no tiene turnos abiertos aquí pero espera el "
                        + "cierre de uno de ellos (o algo sin confirmar): se comparte", envio.Tipo, propio.TurnoEleventa?.ToString(CultureInfo.InvariantCulture) ?? "—");
            }
            if (propio is not null)
                caja = caja with { TurnoPropio = TurnoPropioEnEleventa.ParaEleventa(propio) };
        }
        // Con el corte de un turno del POS, si se cierra el turno del puente (ya no queda ningún otro abierto).
        var cierraElPropio = false;
        // Escribe en eleventa y dice en qué turno de eleventa quedó (vacío si ya estaba): el turno de la caja nueva lo adopta.
        Func<Task<TurnoDeEleventa?>>? escribir = null;
        string? porRevisar = null;
        var descartada = false;
        // A nombre de quien lo hizo, tomado al ponerlo en la bandeja (2026-10-25); vacío: el cajero de la configuración. Lo que
        // escribe este intento (no si ya estaba) y de quién es su turno de eleventa, para decirlo en el registro.
        var cajero = envio.CajeroEleventa;
        var escrito = false;
        int? cajeroDelTurno = null;
        // Una venta cancelada aquí que, al buscarla en eleventa, no estaba: se descarta.
        var noLlego = false;
        // Si este intento solo busca en eleventa la venta que se canceló aquí: lo que le pase no dice nada del intento anterior.
        var buscando = false;
        // Otra caja de eleventa cobró con el mismo folio en ese instante y esta tomó el siguiente: el que tenía antes.
        int? folioAnterior = null;
        // Cómo quedó un producto del catálogo en eleventa.
        ProductoEnEleventa? productoPuesto = null;
        // Los recibos de una recepción.
        RecepcionEnEleventa? recibida = null;
        AperturaEnEleventa? abierta = null;
        AjusteEnEleventa? inicialHecha = null;
        switch (envio.Tipo)
        {
            case TipoEnvioEleventa.Venta:
                var venta = await VentasParaEleventa.ArmarAsync(db, envio.VentaId!.Value, ct, opciones.ProductoImpresiones, opciones.ProductoCopias);
                (porRevisar, descartada) = (venta.PorRevisar, venta.Descartada);
                if (venta.Descartada && envio.Intentos > 0)
                {
                    // Se canceló aquí después de algún intento de mandarla: cualquiera pudo dejarla en eleventa (se cortó por
                    // tiempo o por la red después de que eleventa la guardó), aunque el último ni se haya conectado (revisiones
                    // del 2026-10-17). Antes de descartarla se busca allá por su marca; si eleventa no contesta, no se sabe y
                    // espera. Si está, queda como enviada y su cancelación va detrás, como la de cualquier venta que ya llegó;
                    // descartada, eleventa la seguiría teniendo como vendida y la lectura no lo sabría.
                    var creada = HoraMexico.ALocal(await db.Ventas.AsNoTracking().Where(v => v.Id == envio.VentaId).Select(v => v.CreadaUtc).SingleAsync(ct));
                    buscando = true;
                    escribir = async () =>
                    {
                        if (await EnvioEleventa.BuscarVentaAsync(servidor, caja, creada, escritura) is { } yaEstaba)
                            (envio.TicketEleventa, envio.FolioEleventa) = (yaEstaba.TicketId, yaEstaba.Folio);
                        else
                            noLlego = true;
                        return null;
                    };
                }
                else if (venta.Venta is { } paraEleventa)
                {
                    // Si eleventa no toma su folio, el que le dé va también después del último de la caja (2026-11-27).
                    var sucursal = await db.Ventas.AsNoTracking().Where(v => v.Id == envio.VentaId).Select(v => v.SucursalId).SingleAsync(ct);
                    var minimo = await new RegistroCaja(db).UltimoFolioAsync(sucursal, Folios.SinLetra, ct);
                    var desde = await new RegistroCaja(db).SigueAEleventaDesdeAsync(sucursal, ct);
                    escribir = async () =>
                    {
                        await using var conexion = new FbConnection(servidor.Cadena());
                        await conexion.OpenAsync(escritura);
                        if (Volatile.Read(ref perdido) == 1)
                            return null;
                        var r = await EnvioEleventa.MandarAsync(conexion, caja, paraEleventa with { Cajero = cajero, FolioMinimo = minimo, FolioSigueAEleventaDesde = desde }, escritura);
                        (escrito, cajeroDelTurno) = (!r.YaEstaba, r.CajeroDelTurno);
                        (envio.TicketEleventa, envio.FolioEleventa, envio.FolioRepetido) = (r.TicketId, r.Folio, r.FolioRepetido);
                        folioAnterior = r.FolioAnterior;
                        return r.Turno;
                    };
                }
                break;
            case TipoEnvioEleventa.Cancelacion or TipoEnvioEleventa.Devolucion:
                var devolucion = await VentasParaEleventa.ArmarDevolucionAsync(db, envio.DevolucionId!.Value, ct, opciones.ProductoImpresiones,
                    opciones.ProductoCopias);
                (porRevisar, descartada) = (devolucion.PorRevisar, devolucion.Descartada);
                if (devolucion.Devolucion is { } paraDevolver)
                    escribir = async () =>
                    {
                        var r = await EnvioEleventa.DevolverAsync(servidor, caja, paraDevolver with { Cajero = cajero }, escritura);
                        (escrito, cajeroDelTurno) = (!r.YaEstaba, r.CajeroDelTurno);
                        envio.IdEleventa = r.DevolucionId;
                        return r.Turno;
                    };
                break;
            case TipoEnvioEleventa.DevolucionDeEleventa:
                // La ida: la devolución aquí de un ticket que se cobró en eleventa, escrita como la escribe eleventa.
                var ida = await VentasParaEleventa.ArmarDevolucionDeEleventaAsync(db, envio.DevolucionDeEleventaId!.Value, ct);
                if (ida.Devolucion is { } paraDevolverAlla)
                    escribir = async () =>
                    {
                        var r = await EnvioEleventa.DevolverAsync(servidor, caja, paraDevolverAlla with { Cajero = cajero }, escritura);
                        (escrito, cajeroDelTurno) = (!r.YaEstaba, r.CajeroDelTurno);
                        envio.IdEleventa = r.DevolucionId;
                        return r.Turno;
                    };
                break;
            case TipoEnvioEleventa.MovimientoDeCaja:
                var movimiento = await VentasParaEleventa.ArmarMovimientoAsync(db, envio.MovimientoId!.Value, ct);
                porRevisar = movimiento.PorRevisar;
                if (movimiento.Movimiento is { } paraMover)
                    escribir = async () =>
                    {
                        var r = await EnvioEleventa.MoverEfectivoAsync(servidor, caja, paraMover with { Cajero = cajero }, escritura);
                        (escrito, cajeroDelTurno) = (!r.YaEstaba, r.CajeroDelTurno);
                        envio.IdEleventa = r.MovimientoId;
                        return r.Turno;
                    };
                break;
            case TipoEnvioEleventa.AjusteDeConteo:
                // La diferencia de un producto de un conteo del celular: un ajuste de inventario como el que eleventa hace a mano, a nombre
                // de la caja y del cajero de la configuración (allá no se anota quién contó ni quién aceptó). Uno por transacción.
                cajero = null;
                // El interruptor se revisa también aquí: si lo apagaron después de aceptar el conteo, lo que quedó en la bandeja espera.
                if (!await ConteosParaEleventa.SiguePrendidoAsync(db, envio.ConteoRenglonId!.Value, ct))
                {
                    envio.Error = ConteosParaEleventa.Apagado;
                    await db.SaveChangesAsync(ct);
                    return false;
                }
                var ajuste = await ConteosParaEleventa.ArmarAsync(db, envio.ConteoRenglonId!.Value, ct);
                (porRevisar, descartada) = (ajuste.PorRevisar, ajuste.Descartada);
                if (ajuste.Ajuste is { } paraAjustar)
                    escribir = async () =>
                    {
                        await using var conexion = new FbConnection(servidor.Cadena());
                        await conexion.OpenAsync(escritura);
                        if (Volatile.Read(ref perdido) == 1)
                            return null;
                        var r = await EnvioEleventa.AjustarInventarioAsync(conexion, caja, paraAjustar, escritura);
                        escrito = !r.YaEstaba;
                        envio.IdEleventa = r.AjusteId;
                        return null;
                    };
                break;
            case TipoEnvioEleventa.Recepcion:
                // Lo recibido aquí con el interruptor con eleventa: como el F4 de eleventa, un recibo por producto, todos o ninguno, a nombre de la
                // caja y del cajero de la configuración (allá no se anota quién recibió). Va aunque después se haya apagado el interruptor: lo que
                // está en la bandeja se manda siempre (terminar el puente, sección 5, G2 a).
                cajero = null;
                RecepcionArmada armada;
                try
                {
                    armada = await RecepcionesParaEleventa.ArmarAsync(db, envio, ct);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // Que se sepa que no se pudo preparar: así una venta de sus productos no la espera para siempre (revisión de #305). Se anota
                    // en el registro una vez por cada error distinto, no en cada vuelta.
                    db.ChangeTracker.Clear();
                    var error = Recortar($"{LoQueNoSePudoPreparar} ({ex.Message})");
                    var deNuevo = await db.EnviosAEleventa.FindAsync([envio.Id], ct);
                    if (deNuevo?.Error != error)
                        log.LogError(ex, "No se pudo preparar la recepción {Envio} para eleventa.", envio.Id);
                    if (deNuevo is not null && deNuevo.Error != error)
                    {
                        deNuevo.Error = error;
                        await db.SaveChangesAsync(ct);
                    }
                    return false;
                }
                if (armada.Espera is { } esperaElAlta)
                    return await EsperaLaRecepcionAsync(db, envio, esperaElAlta, ct);
                (porRevisar, descartada) = (armada.PorRevisar ?? (armada.Descartada ? "Ya no queda nada de la recepción que vaya a eleventa." : null), armada.Descartada);
                if (armada.Recepcion is { } paraRecibir)
                    escribir = async () =>
                    {
                        await using var conexion = new FbConnection(servidor.Cadena());
                        await conexion.OpenAsync(escritura);
                        if (Volatile.Read(ref perdido) == 1)
                            return null;
                        recibida = await EnvioEleventa.RecibirAsync(conexion, caja, paraRecibir, escritura);
                        escrito = !recibida.YaEstaba;
                        envio.IdEleventa = recibida.Renglones[0].ReciboId;
                        return null;
                    };
                break;
            case TipoEnvioEleventa.AperturaDePaquete:
                // Una apertura de paquete hecha aquí con el interruptor prendido: dos ajustes en una sola transacción (baja el paquete y suben las piezas).
                // Va aunque después se haya apagado el interruptor: lo que está en la bandeja se manda siempre (G2 a).
                cajero = null;
                AperturaArmada aperturaArmada;
                try
                {
                    aperturaArmada = await AperturasParaEleventa.ArmarAsync(db, envio, ct);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    db.ChangeTracker.Clear();
                    var error = Recortar($"{LoQueNoSePudoPreparar} ({ex.Message})");
                    var deNuevo = await db.EnviosAEleventa.FindAsync([envio.Id], ct);
                    if (deNuevo?.Error != error)
                        log.LogError(ex, "No se pudo preparar la apertura de paquete {Envio} para eleventa.", envio.Id);
                    if (deNuevo is not null && deNuevo.Error != error)
                    {
                        deNuevo.Error = error;
                        await db.SaveChangesAsync(ct);
                    }
                    return false;
                }
                if (aperturaArmada.Espera is { } esperaAltaApertura)
                    return await EsperaLaRecepcionAsync(db, envio, esperaAltaApertura, ct);
                (porRevisar, descartada) = (aperturaArmada.PorRevisar ?? (aperturaArmada.Descartada ? "Ya no queda la apertura que iba a eleventa." : null), aperturaArmada.Descartada);
                if (aperturaArmada.Apertura is { } paraAbrir)
                    escribir = async () =>
                    {
                        await using var conexion = new FbConnection(servidor.Cadena());
                        await conexion.OpenAsync(escritura);
                        if (Volatile.Read(ref perdido) == 1)
                            return null;
                        abierta = await EnvioEleventa.AbrirPaqueteAsync(conexion, caja, paraAbrir, escritura);
                        escrito = !abierta.YaEstaba;
                        envio.IdEleventa = abierta.AjusteOrigenId;
                        return null;
                    };
                break;
            case TipoEnvioEleventa.ExistenciaInicial:
                // La existencia inicial de un alta que insertó de verdad (terminar el puente, sección 3.4, PR 5): ajuste relativo «del POS».
                cajero = null;
                var inicialArmada = await ExistenciasInicialesParaEleventa.ArmarAsync(db, envio, ct);
                (porRevisar, descartada) = (inicialArmada.PorRevisar ?? (inicialArmada.Descartada ? "Ya no queda la existencia inicial que iba a eleventa." : null), inicialArmada.Descartada);
                if (inicialArmada.Ajuste is { } paraInicial)
                    escribir = async () =>
                    {
                        await using var conexion = new FbConnection(servidor.Cadena());
                        await conexion.OpenAsync(escritura);
                        if (Volatile.Read(ref perdido) == 1)
                            return null;
                        inicialHecha = await EnvioEleventa.AjustarInventarioAsync(conexion, caja, paraInicial, escritura);
                        escrito = !inicialHecha.YaEstaba;
                        envio.IdEleventa = inicialHecha.AjusteId;
                        return null;
                    };
                break;
            case TipoEnvioEleventa.Producto:
                // Un producto del catálogo que entró a la bandeja al guardarse (BandejaDelCatalogo): lo que dice aquí al mandarlo, a nombre de la
                // caja y del cajero de la configuración (su recibo de alta). Va con el interruptor con eleventa como esté (G2 a); solo un alta que
                // resulta cambio, con el interruptor apagado, se empareja sin escribir nada (M6).
                cajero = null;
                if (PorQueNoVaElCatalogo() is { } noVa)
                {
                    envio.Error = noVa;
                    await db.SaveChangesAsync(ct);
                    return false;
                }
                var armadoUtc = reloj.GetUtcNow().UtcDateTime;
                var armado = await CatalogoParaEleventa.ArmarAsync(db, envio.VarianteId!.Value, armadoUtc, ct);
                (porRevisar, descartada) = (armado.PorRevisar, armado.Descartada);
                // El primer intento de un alta fija su nombre, su código y su hora aquí, antes de abrir la transacción de Firebird (terminar el
                // puente, sección 3.1, G4): desde ahí la lectura deja a un lado su código (N1 a) y el reintento se reconoce a sí mismo.
                if (armado.Producto is { } alta)
                    await CatalogoParaEleventa.FijarElAltaAsync(db, envio.VarianteId!.Value, alta, armadoUtc, ct);
                if (armado.Producto is { } armadoParaPoner)
                {
                    var paraPoner = armadoParaPoner with { SoloEmparejar = db.ElInterruptor == EstadoDelInterruptor.Apagado };
                    escribir = async () =>
                    {
                        await using var conexion = new FbConnection(servidor.Cadena());
                        await conexion.OpenAsync(escritura);
                        if (Volatile.Read(ref perdido) == 1)
                            return null;
                        productoPuesto = await EnvioEleventa.PonerProductoAsync(conexion, caja, paraPoner, escritura);
                        escrito = productoPuesto.Alta || productoPuesto.Baja || productoPuesto.Cambios.Count > 0;
                        return null;
                    };
                }
                break;
            case TipoEnvioEleventa.Departamento:
                // El nombre o el borrado de un departamento, de antes de terminar el puente: ya no se manda. Allá los departamentos solo se
                // crean dentro del alta de un producto, y desde aquí nunca se renombran ni se borran (sección 5, «Solo en altas»).
                cajero = null;
                (porRevisar, descartada) = (CatalogoParaEleventa.DepartamentoYaNoVa, true);
                break;
            case TipoEnvioEleventa.CierreDeTurno when opciones.CorteEnEleventa:
                // El piloto: el corte se hace en eleventa y el puente no cierra su turno (la caja nueva toma ese corte,
                // TurnosDelPiloto). Un cierre en la bandeja (de antes del piloto, o de un corte Z que subió de la
                // contingencia) no se manda: queda por revisar, y lo que sigue pasa al turno de eleventa, que sigue abierto.
                // El caso de abajo corre con turno propio (Eleventa:TurnoPropio, 2026-11-28): el corte se hace aquí y el puente
                // cierra el turno que él abrió.
                porRevisar = CorteEnElPiloto.NoSeCierraEleventa;
                break;
            case TipoEnvioEleventa.CierreDeTurno:
                var turno = await db.Turnos.AsNoTracking().SingleAsync(t => t.Id == envio.TurnoId, ct);
                var cerrado = HoraMexico.ALocal(turno.CerradoUtc ?? envio.CreadoUtc);
                // Lo que faltó o sobró al contar en el corte de la caja nueva.
                var diferencia = await db.Cortes.AsNoTracking().Where(x => x.TurnoId == turno.Id && x.Tipo == Nucleo.Turnos.TipoCorte.Z)
                    .Select(x => x.DiferenciaCentavos).FirstOrDefaultAsync(ct) ?? 0;
                // Con turno propio (TurnoPropioEnEleventa) el turno de eleventa es de todas las cajas del POS: este corte anota ahí lo que
                // faltó o sobró, y lo cierra solo si ya no queda ningún turno del POS abierto ni nada más por mandar. Nunca uno ajeno.
                CorteDelPos? corte = null;
                if (caja.SoloTurnoPropio)
                {
                    if (propio is null)
                    {
                        // El puente no tiene turno abierto allá (nada de este turno llegó a abrirlo, o ya se cerró): no hay nada que cerrar.
                        escribir = () => Task.FromResult<TurnoDeEleventa?>(null);
                        break;
                    }
                    // Lo cierra si, con este corte, terminó: ninguno de los turnos que escribieron en él sigue abierto aquí, y no falta que
                    // llegue el cierre de otro de ellos ni nada sin confirmar (A11-61). Un turno abierto que no escribió en él no lo detiene.
                    cierraElPropio = (await TurnoPropioEnEleventa.ComoVaAsync(db, propio.Id, envio.Id, ct)).Termino;
                    // Un turno de aquí que no escribió nada en el turno del puente (venía de antes de prender el turno propio): lo que le
                    // faltó o le sobró no es de ese turno de eleventa. No se le anota; el corte de aquí lo conserva.
                    if (diferencia != 0 && !await TurnoPropioEnEleventa.EscribioEnElAsync(db, propio, turno.Id, ct))
                    {
                        log.LogInformation("Turno propio · el corte del turno {Turno} no anota en eleventa su diferencia ({Centavos} centavos): no escribió nada en el turno del puente",
                            turno.Id, diferencia);
                        diferencia = 0;
                    }
                    corte = new CorteDelPos(cierraElPropio, await db.Usuarios.AsNoTracking().Where(u => u.Id == turno.CajeroId).Select(u => u.Nombre).FirstOrDefaultAsync(ct),
                        HoraMexico.ALocal(turno.AbiertoUtc));
                }
                escribir = async () =>
                {
                    envio.IdEleventa = (await EnvioEleventa.CerrarTurnoAsync(servidor, caja, cerrado, diferencia / 100m, escritura, corte)).TurnoId;
                    return null;
                };
                break;
        }

        // Cómo se lee en el registro: «Venta B-000123», «Devolución de B-000123»…
        var que = await QueEsAsync(db, envio, ct);
        if (escribir is null)
        {
            (envio.Estado, envio.Error) = (descartada ? EstadoEnvioEleventa.Descartada : EstadoEnvioEleventa.PorRevisar, porRevisar);
            if (!descartada)
                (envio.PorRevisarPorque, envio.PorRevisarUtc) = (MotivoPorRevisar.Otro, reloj.GetUtcNow().UtcDateTime);
            await ConteosParaEleventa.AlQuedarAsync(db, envio, reloj.GetUtcNow().UtcDateTime, ct);
            await RecepcionesParaEleventa.AlQuedarAsync(db, envio, null, ct);
            await db.SaveChangesAsync(ct);
            Anotar(descartada ? LogLevel.Information : LogLevel.Warning, que, envio, alCobrar ? "al cobrar, sin mandarla" : "sin mandarla", null,
                descartada ? $"descartada: {porRevisar ?? "ya no hace falta mandarla"}" : $"por revisar: {porRevisar}");
            return true;
        }

        var ahora = reloj.GetUtcNow().UtcDateTime;
        envio.Intentos++;
        envio.UltimoIntentoUtc = ahora;
        // El turno del puente al que va este intento, guardado antes de escribir (A11-61): con eso se sabe quién escribió en cada uno y qué pudo
        // quedar allá sin confirmarse. Si eleventa dice que ya lo tenía, o este intento de seguro no escribió, se queda el de antes.
        var turnoPropioAntes = envio.TurnoPropioId;
        envio.TurnoPropioId = envio.Tipo.SinTurno() ? null : propio?.Id;
        // Hasta que quede anotado aquí lo que pasó, la lectura de eleventa no sabe si ya está allá.
        using var mandando = EnCurso.Mandando(envio.Id);
        // Guardado antes de escribir: tras un apagón a media escritura, lo que evita el duplicado (buscarlo allá por su marca antes de
        // cancelar o de dejarlo por revisar) mira si ya se intentó (auditoría, 2026-11-04).
        await db.SaveChangesAsync(CancellationToken.None);
        TurnoDeEleventa? deEleventa = null;
        var intento = $"intento {envio.Intentos} {(alCobrar ? "al cobrar" : "en la vuelta")}";
        var inicio = Stopwatch.GetTimestamp();
        var nivel = LogLevel.Information;
        string resultado;
        Exception? detalle = null;
        try
        {
            // Con un límite: una llamada que se queda colgada se deja de esperar y se toma como falla de red (se reintenta y no
            // detiene la bandeja). Si sigue y llega a confirmar, se deshace (SigueEsperando); si ya había confirmado, la marca la
            // encuentra en el siguiente intento.
            deEleventa = await escribir().WaitAsync(opciones.EsperaMaxima, ct);
            if (noLlego)
            {
                (envio.Estado, envio.Error) = (EstadoEnvioEleventa.Descartada, porRevisar);
                resultado = "descartada: se canceló aquí y no había llegado a eleventa";
            }
            else
            {
                (envio.Estado, envio.EnviadaUtc, envio.Error) = (EstadoEnvioEleventa.Enviada, reloj.GetUtcNow().UtcDateTime, null);
                _ultimoEnvioUtc = envio.EnviadaUtc;
                // Ya estaba allá (de un intento anterior cuya respuesta se perdió): es del turno del puente de ese intento.
                if (!escrito && turnoPropioAntes is not null && LlevaTurnoDelPos(envio.Tipo))
                    envio.TurnoPropioId = turnoPropioAntes;
                resultado = ComoEntro(envio, folioAnterior, yaEstaba: descartada);
                // Los folios de la caja siguen a eleventa (2026-11-27): el siguiente va después del que quedó allá.
                // Si no se puede ahora, lo hace la siguiente lectura o venta: el envío ya entró.
                if (envio is { Tipo: TipoEnvioEleventa.Venta, FolioEleventa: { } folioDado, VentaId: { } ventaEnviada })
                    try
                    {
                        await new RegistroCaja(db).SeguirAEleventaAsync(
                            await db.Ventas.AsNoTracking().Where(v => v.Id == ventaEnviada).Select(v => v.SucursalId).SingleAsync(ct), folioDado, ct);
                    }
                    catch (Exception ex) when (ex is DbException or DbUpdateException or InvalidOperationException)
                    {
                        log.LogWarning(ex, "Puente con eleventa · no se pudo llevar el folio de la caja después del {Folio}", folioDado);
                    }
                // Lo que conviene revisar también va al Visor de eventos: un folio que otra caja repitió, o una venta cancelada aquí
                // que sí había llegado (se manda su cancelación).
                if (envio.FolioRepetido || descartada)
                    nivel = LogLevel.Warning;
            }
            // Lo que no lleva turno (el catálogo, un ajuste, una recepción) no toca lo que dice la bandeja de las ventas (lo atorado, el último error).
            if (!DeFondo(envio))
                (_ultimoError, _rechazado) = (null, null);
            // Eleventa contestó, y a tiempo: el cobro puede volver a esperarlo. Si entró después de lo que el cobro espera (un Wi-Fi lento)
            // no: costaría esa espera en cada venta y no una vez por minuto (auditoría, 2026-11-04).
            if (Stopwatch.GetElapsedTime(inicio) < TimeSpan.FromSeconds(opciones.SegundosAlCobrar))
                _sinRedHastaUtc = default;
        }
        catch (TurnoPropioCerrado ex)
        {
            // El turno del puente ya está cerrado allá (lo cerraron en eleventa) y aquí seguía como abierto: se da por cerrado y, en la
            // siguiente vuelta (ya), el puente abre otro. No se escribió nada.
            if (propio is not null)
                propio.CerradoUtc = reloj.GetUtcNow().UtcDateTime;
            // De seguro no se escribió: se queda el turno del puente del intento anterior, donde pudo quedar (A11-61).
            envio.TurnoPropioId = turnoPropioAntes;
            envio.Error = Recortar(ex.Message);
            EnCurso.Rechazado(envio.Id);
            _sinRedHastaUtc = default;
            Despertar();
            (nivel, resultado) = (LogLevel.Warning, $"pendiente, se vuelve a intentar: {ex.Message}");
        }
        catch (ProductoEnUnaVentaAbierta ex)
        {
            // Eleventa no deja eliminar lo que está en la venta en pantalla de una caja: no es un error, se reintenta en la siguiente vuelta.
            envio.Error = Recortar(ex.Message);
            EnCurso.Rechazado(envio.Id);
            _sinRedHastaUtc = default;
            resultado = $"pendiente, se vuelve a intentar: {ex.Message}";
        }
        catch (ArgumentException ex) when (envio.Tipo is TipoEnvioEleventa.Recepcion or TipoEnvioEleventa.AperturaDePaquete)
        {
            // No se puede armar (una cantidad que no es positiva, un costo negativo, productos iguales): es un error de aquí, no de eleventa, y
            // reintentar no lo arregla. Queda por revisar con el porqué; no se escribió nada.
            Volatile.Write(ref perdido, 1);
            var queNo = envio.Tipo == TipoEnvioEleventa.AperturaDePaquete ? "la apertura de paquete" : "la recepción";
            (envio.Estado, envio.Error) = (EstadoEnvioEleventa.PorRevisar, Recortar($"El POS no pudo armar {queNo}: {ex.Message}"));
            (envio.PorRevisarPorque, envio.PorRevisarUtc) = (MotivoPorRevisar.Otro, reloj.GetUtcNow().UtcDateTime);
            EnCurso.Rechazado(envio.Id);
            (nivel, resultado) = (LogLevel.Warning, $"por revisar: {envio.Error}");
        }
        catch (ChoqueConEleventa ex)
        {
            // Eleventa ya tiene otra cosa (su turno se cortó, hay dos abiertos, el ticket ya está cancelado…): no es la red y
            // reintentar no lo arregla. Queda por revisar, con el porqué, y lo demás de la bandeja sigue. No está allá.
            (envio.Estado, envio.Error) = (EstadoEnvioEleventa.PorRevisar, Recortar(ex.Message));
            // De una recepción, los productos que eleventa ya no tiene: solo esos se pueden quitar de ella.
            if (envio.Tipo == TipoEnvioEleventa.Recepcion)
                await RecepcionesParaEleventa.SinProductoAsync(db, envio, ex.SinProducto, CancellationToken.None);
            // Si se anota a mano allá o si eleventa ya lo tenía: la vuelta no toma lo de eleventa por su anotación a mano.
            (envio.PorRevisarPorque, envio.PorRevisarUtc) = (ex.Motivo, reloj.GetUtcNow().UtcDateTime);
            EnCurso.Rechazado(envio.Id);
            // Eleventa sí contestó: el cobro puede volver a esperarlo.
            _sinRedHastaUtc = default;
            (nivel, resultado) = (LogLevel.Warning, $"por revisar ({ex.Motivo}): {ex.Message}");
        }
        catch (EleventaDeOtraVersion ex)
        {
            // Eleventa se actualizó a una versión de su base en la que el puente no se probó: no se escribió nada. No es un rechazo (nada queda
            // por revisar) ni cuenta como lo atorado: esto y lo demás espera hasta que se pruebe esa versión.
            envio.Error = Recortar(ex.Message);
            EnCurso.Rechazado(envio.Id);
            _sinRedHastaUtc = default;
            VersionLeida(ex.Version);
            (nivel, resultado) = (LogLevel.Error, $"no se escribió: {ex.Message}");
        }
        catch (EleventaRestaurada ex)
        {
            // Eleventa ya no tiene lo que le mandó la caja 2: no se escribió nada. El puente se detiene (no escribe ni aplica la
            // lectura) hasta que se reanude a mano; esto se queda pendiente.
            envio.Error = Recortar(ex.Message);
            EnCurso.Rechazado(envio.Id);
            _sinRedHastaUtc = default;
            await DetenerAsync(db, ex.Restauracion, CancellationToken.None);
            (nivel, resultado) = (LogLevel.Error, $"no se escribió: {ex.Message} El puente se detuvo; esto espera en la bandeja");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Se apaga el servicio: lo que siga en camino ya no se confirma.
            Volatile.Write(ref perdido, 1);
            Anotar(LogLevel.Information, que, envio, intento, Stopwatch.GetElapsedTime(inicio),
                "se detuvo el servicio a medio envío: al volver se busca en eleventa por su marca", deQuien: DeQuien(envio, cajero, caja.CajeroId));
            throw;
        }
        catch (Exception ex)
        {
            Volatile.Write(ref perdido, 1);
            envio.Error = Recortar(LectorEleventa.Explicar(ex, servidor));
            if (!DeFondo(envio))
                _ultimoError = envio.Error;
            // Si no fue la red, eleventa contestó que no y deshizo lo que llevaba: no está allá, y la lectura ya lo puede
            // descontar. De lo que se cortó por la red o por tiempo (o a medias) no se sabe. Tampoco de un choque de candados:
            // otra escritura tenía esos renglones, quizá la de un intento anterior que se cortó por tiempo y sigue abierta
            // (revisión del 2026-10-17); se reintenta sin darlo por rechazado.
            var rechazado = !EsDeRed(ex) && !EsChoqueDeCandados(ex) && !buscando;
            // Sin turno abierto en eleventa no se rechaza: se manda en cuanto lo abran, y dejarla por revisar sería de más.
            // Lo del catálogo no es lo que detiene la bandeja (no se da por atorado) ni hace que el cobro deje de esperar a eleventa: sin
            // red, solo lo del catálogo espera un rato.
            if (!DeFondo(envio))
                _rechazado = rechazado && !CorteEnElPiloto.EsEspera(ex.Message) && !LectorEleventa.EsDeConfiguracion(ex)
                    ? new Rechazo(envio.Id, _rechazado is { } antes && antes.Id == envio.Id ? antes.Veces + 1 : 1) : null;
            if (EsDeRed(ex))
            {
                if (DelCatalogo(envio))
                    _catalogoSinRedHastaUtc = ahora + SinRedPor;
                else
                    _sinRedHastaUtc = ahora + SinRedPor;
            }
            else if (rechazado)
                EnCurso.Rechazado(envio.Id);
            (nivel, resultado) = (LogLevel.Warning, $"pendiente, se vuelve a intentar: {envio.Error}{LectorEleventa.DetalleParaElRegistro(ex, servidor)}");
            // Lo que no lleva turno (el catálogo, una recepción, el ajuste de un conteo) que eleventa rechaza una y otra vez (no la red, no un choque
            // de candados): por revisar, no para siempre. Fuera de lo atorado de las ventas, esta es su salida (revisión de #305): el ajuste de un
            // conteo que queda por revisar regresa su existencia (ConteosParaEleventa.AlQuedarAsync, abajo).
            // Solo lo que eleventa rechaza: ni la configuración (la clave de Firebird, la base que se movió) ni la espera de un turno; si no,
            // unos minutos así dejarían por revisar cientos del catálogo (la primera pasada).
            // Se cuentan en el renglón de la bandeja: un reinicio del servicio no los pierde.
            if (EsRechazoDelCatalogo(ex, buscando) && DeFondo(envio) && ++envio.Rechazos >= RechazosDelCatalogo)
            {
                (envio.Estado, envio.PorRevisarPorque, envio.PorRevisarUtc) = (EstadoEnvioEleventa.PorRevisar, MotivoPorRevisar.Otro, reloj.GetUtcNow().UtcDateTime);
                resultado = $"por revisar después de {envio.Rechazos} rechazos de eleventa: {envio.Error}";
            }
            // El detalle completo solo de lo inesperado: la red caída, el tiempo o lo que contestó eleventa ya lo dice el renglón.
            detalle = EsDeRed(ex) || ex is FbException ? null : ex;
        }
        Anotar(nivel, que, envio, intento, Stopwatch.GetElapsedTime(inicio), resultado, detalle, DeQuien(envio, cajero, caja.CajeroId));
        // El renglón del conteo queda como quedó su ajuste («ya quedó en eleventa», o «eleventa no lo tomó» y su existencia regresa).
        // Se guarda abajo, junto con el envío.
        await ConteosParaEleventa.AlQuedarAsync(db, envio, reloj.GetUtcNow().UtcDateTime, CancellationToken.None);
        // Una recepción: sus recibos, o el aviso de Inventario si quedó por revisar.
        await RecepcionesParaEleventa.AlQuedarAsync(db, envio, recibida?.Renglones, CancellationToken.None);
        // Una apertura de paquete: sus dos ajustes, o el aviso de Inventario si quedó por revisar.
        await AperturasParaEleventa.AlQuedarAsync(db, envio, abierta, CancellationToken.None);
        // Una existencia inicial: guardar su INVENTARIO_AJUSTES.ID para que los conteos del celular la reconozcan como «del POS».
        if (envio is { Tipo: TipoEnvioEleventa.ExistenciaInicial, Estado: EstadoEnvioEleventa.Enviada } && inicialHecha is not null
            && await db.ExistenciasInicialesEnEleventa.SingleOrDefaultAsync(x => x.EnvioId == envio.Id, CancellationToken.None) is { } ei)
            ei.AjusteEleventa = inicialHecha.AjusteId;
        // Un departamento: su aviso (un nombre de más de 20 letras no se escribe) se pone o se quita.
        // Un producto que entró: su PRODUCTOS.ID (desde ahí sus ventas ya no van como artículo común) y su departamento emparejado. Si allá
        // sigue con un código que aquí ya no tiene, queda por revisar (lo demás sí se escribió).
        if (envio is { Tipo: TipoEnvioEleventa.Producto, Estado: EstadoEnvioEleventa.Enviada } && productoPuesto is { } puesto
            && await CatalogoParaEleventa.AlEntrarAsync(db, envio, puesto, reloj.GetUtcNow().UtcDateTime, CancellationToken.None) is { } aRevisar)
        {
            (envio.Estado, envio.Error) = (EstadoEnvioEleventa.PorRevisar, Recortar(aRevisar));
            (envio.PorRevisarPorque, envio.PorRevisarUtc) = (MotivoPorRevisar.Otro, reloj.GetUtcNow().UtcDateTime);
        }
        // Lo primero que manda un turno de la caja nueva le da su turno de eleventa (si la lectura no se lo dio antes). Si
        // falla, la lectura lo adopta después: lo que se mandó ya quedó.
        // Con turno propio no se adopta nada: ese turno de eleventa lo abrió el puente y lo cierra el corte de aquí; adoptado, la lectura
        // cerraría el turno de aquí «con el corte de eleventa» al ver el cierre que mandó el propio puente.
        var adoptado = false;
        if (envio.Estado == EstadoEnvioEleventa.Enviada && propio is not null)
        {
            // El número del turno que abrió el puente (o el que dio eleventa, si se restauró y hubo que abrirlo otra vez con la misma hora).
            if (deEleventa is not null && propio.TurnoEleventa != deEleventa.Id)
            {
                propio.TurnoEleventa = deEleventa.Id;
                log.LogInformation("Turno propio · el turno del POS en eleventa es el {Turno} de la caja {Caja} (abierto el {Abierto})", deEleventa.Id, caja.CajaId,
                    deEleventa.InicioLocal.ToString("dd/MM HH:mm", CultureInfo.InvariantCulture));
                // Uno que abrió el puente y esta base ya no recordaba (se restauró un respaldo del POS de antes de abrirlo): se adoptó, con su hora
                // de inicio, que es con la que se reconoce y la que dice cuánto lleva abierto (auditoría 2, A11-51).
                if (!TurnoPropioEnEleventa.EsElMismo(deEleventa.InicioLocal, HoraMexico.ALocal(propio.InicioUtc)))
                {
                    propio.InicioUtc = HoraMexico.AUtc(deEleventa.InicioLocal);
                    log.LogWarning("Turno propio · esta base no recordaba el turno {Turno} que el puente abrió en eleventa el {Abierto} (¿se restauró un respaldo del POS?): "
                        + "se siguió en él", deEleventa.Id, deEleventa.InicioLocal.ToString("dd/MM HH:mm", CultureInfo.InvariantCulture));
                }
            }
            if (envio.Tipo == TipoEnvioEleventa.CierreDeTurno)
            {
                if (cierraElPropio)
                    propio.CerradoUtc = reloj.GetUtcNow().UtcDateTime;
                log.LogInformation("Turno propio · {Que}", cierraElPropio
                    ? $"el corte cerró el turno {envio.IdEleventa?.ToString(CultureInfo.InvariantCulture) ?? "—"} del POS en eleventa"
                    : "el corte no cerró el turno del POS en eleventa: otro turno que escribió en él sigue abierto aquí (o falta que llegue el cierre de uno de "
                      + "ellos, o algo sin confirmar)");
            }
        }
        if (envio.Estado == EstadoEnvioEleventa.Enviada && deEleventa is not null && !caja.SoloTurnoPropio)
        {
            try
            {
                if (await TurnoAquiAsync(db, envio, CancellationToken.None) is { } turnoAqui)
                    adoptado = await TurnosDelPiloto.AdoptarAsync(db, turnoAqui, deEleventa, envio.EnviadaUtc!.Value, CancellationToken.None);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogWarning(ex, "No se pudo anotar el turno de eleventa de {Tipo} {Id}.", envio.Tipo, envio.Id);
            }
        }
        if (envio.Estado == EstadoEnvioEleventa.Enviada && escrito)
        {
            try
            {
                await DecirAQuienAsync(db, envio, caja.CajeroId, cajeroDelTurno);
            }
            catch (Exception ex)
            {
                // Solo es lo que se dice en el registro: no detiene que quede anotado lo que se mandó.
                log.LogWarning(ex, "No se pudo decir a nombre de quién quedó {Tipo} {Id} en eleventa.", envio.Tipo, envio.Id);
            }
        }
        // Aunque se esté apagando el servicio: si ya entró a eleventa, que quede anotado (si no, al volver lo encuentra la marca).
        await db.SaveChangesAsync(CancellationToken.None);
        if (adoptado)
            log.LogInformation("Turno del piloto · el turno de la caja nueva adoptó el turno {Turno} de eleventa (abierto el {Abierto}) al mandar {Que}",
                deEleventa!.Id, deEleventa.InicioLocal.ToString("dd/MM HH:mm", CultureInfo.InvariantCulture), que);
        return envio.Estado != EstadoEnvioEleventa.Pendiente;
    }

    /// <summary>
    /// El renglón de un intento en el registro del servicio, siempre igual para poder juntarlos después: «Envío a eleventa · Venta
    /// B-000123 · intento 2 en la vuelta · 412 ms · cajero 7 · enviada con el folio 4521 · envío 3f2a…».
    /// </summary>
    /// <param name="deQuien">« · cajero 7»: a nombre de quién se escribió en eleventa (<see cref="DeQuien"/>); vacío si no se escribió.</param>
    private void Anotar(LogLevel nivel, string que, EnvioAEleventa envio, string intento, TimeSpan? tardo, string resultado, Exception? detalle = null,
        string deQuien = "") =>
        log.Log(nivel, detalle, "Envío a eleventa · {Que} · {Intento}{Tardo}{DeQuien} · {Resultado} · envío {Envio}", que, intento,
            tardo is { } t ? $" · {Milisegundos(t)}" : "", deQuien, resultado, envio.Id);

    /// <summary>
    /// « · cajero 7» (el <c>USUARIOS.ID</c> de eleventa de quien lo hizo) o « · cajero 1 (el de la configuración)» si quien lo hizo no
    /// viene de eleventa: para revisar con los datos del piloto a nombre de quién quedó cada cosa. Vacío en una entrada o salida y
    /// en el cierre del turno, que allá no llevan cajero.
    /// </summary>
    private static string DeQuien(EnvioAEleventa envio, int? cajero, int cajeroDeLaCaja) =>
        envio.Tipo is TipoEnvioEleventa.MovimientoDeCaja or TipoEnvioEleventa.CierreDeTurno ? ""
        : envio.Tipo.SinTurno()
            ? $" · cajero {cajeroDeLaCaja} (el de la configuración: {envio.Tipo switch { TipoEnvioEleventa.AjusteDeConteo => "un conteo", TipoEnvioEleventa.Recepcion => "una recepción", TipoEnvioEleventa.AperturaDePaquete => "una apertura de paquete", TipoEnvioEleventa.ExistenciaInicial => "una existencia inicial", _ => "el catálogo" }} no lleva el nombre de quien lo hizo)"
        : $" · cajero {cajero ?? cajeroDeLaCaja}{(cajero is null ? " (el de la configuración)" : "")}";

    /// <summary>«412 ms», «1,250 ms».</summary>
    internal static string Milisegundos(TimeSpan tiempo) => $"{tiempo.TotalMilliseconds.ToString("#,##0", CultureInfo.InvariantCulture)} ms";

    /// <summary>Cómo quedó lo que sí entró: con su folio (una venta) o su número en eleventa (lo demás).</summary>
    private static string ComoEntro(EnvioAEleventa envio, int? folioAnterior, bool yaEstaba)
    {
        if (envio.Tipo != TipoEnvioEleventa.Venta || envio.FolioEleventa is not { } folio)
            return envio.IdEleventa is { } id ? $"enviada (número {id} en eleventa)" : "enviada";
        var texto = yaEstaba ? $"ya estaba en eleventa con el folio {folio} (se canceló aquí después): se manda su cancelación" : $"enviada con el folio {folio}";
        if (folioAnterior is { } anterior)
            texto += $"; otra caja de eleventa cobró con el {anterior} al mismo tiempo y esta tomó el siguiente";
        if (envio.FolioRepetido)
            texto += "; folio repetido: otra caja lo usó al mismo tiempo (sus reimpresiones salen con el de la caja)";
        return texto;
    }

    /// <summary>
    /// Cómo se lee en el registro lo que va a eleventa: «Venta B-000123», «Devolución de B-000123», «Salida de efectivo de $50.00»,
    /// «Devolución del ticket #4521 de eleventa», «Cierre del turno».
    /// </summary>
    private static async Task<string> QueEsAsync(PosDbContext db, EnvioAEleventa envio, CancellationToken ct)
    {
        switch (envio.Tipo)
        {
            case TipoEnvioEleventa.Venta or TipoEnvioEleventa.Cancelacion or TipoEnvioEleventa.Devolucion:
                var venta = await db.Ventas.AsNoTracking().Where(v => v.Id == envio.VentaId).Select(v => new { v.Serie, v.Folio }).FirstOrDefaultAsync(ct);
                var folio = venta?.Folio is { } f ? Folios.Texto(venta.Serie, f) : $"(venta {envio.VentaId})";
                return envio.Tipo switch
                {
                    TipoEnvioEleventa.Venta => $"Venta {folio}",
                    TipoEnvioEleventa.Cancelacion => $"Cancelación de {folio}",
                    _ => $"Devolución de {folio}",
                };
            case TipoEnvioEleventa.MovimientoDeCaja:
                var movimiento = await db.MovimientosCaja.AsNoTracking().Where(m => m.Id == envio.MovimientoId)
                    .Select(m => new { m.Tipo, m.MontoCentavos }).FirstOrDefaultAsync(ct);
                return movimiento is null ? "Entrada o salida de efectivo"
                    : $"{(movimiento.Tipo == Nucleo.Turnos.TipoMovimientoCaja.Salida ? "Salida" : "Entrada")} de efectivo de {Dinero(movimiento.MontoCentavos)}";
            case TipoEnvioEleventa.DevolucionDeEleventa:
                var deEleventa = await db.Set<DevolucionDeEleventa>().AsNoTracking().Where(d => d.Id == envio.DevolucionDeEleventaId)
                    .Select(d => (int?)d.Folio).FirstOrDefaultAsync(ct);
                return $"Devolución del ticket #{deEleventa} de eleventa";
            case TipoEnvioEleventa.AjusteDeConteo:
                return await ConteosParaEleventa.QueEsAsync(db, envio.ConteoRenglonId, ct);
            case TipoEnvioEleventa.Producto or TipoEnvioEleventa.Departamento:
                return await CatalogoParaEleventa.QueEsAsync(db, envio, ct);
            case TipoEnvioEleventa.Recepcion:
                return await RecepcionesParaEleventa.QueEsAsync(db, envio, ct);
            case TipoEnvioEleventa.AperturaDePaquete:
                return await AperturasParaEleventa.QueEsAsync(db, envio, ct);
            case TipoEnvioEleventa.ExistenciaInicial:
                return await ExistenciasInicialesParaEleventa.QueEsAsync(db, envio, ct);
            default:
                return "Cierre del turno";
        }
    }

    private static string Dinero(long centavos) => (centavos / 100m).ToString("$#,##0.00", CultureInfo.InvariantCulture);

    /// <summary>
    /// A nombre de quién quedó en eleventa lo que se acaba de escribir (el piloto alfa, 2026-10-25), en el registro del servicio,
    /// cuando hay algo que decir: si quien lo hizo no viene de eleventa, quedó a nombre del cajero de la configuración; y si el
    /// turno de eleventa donde quedó es de otro cajero. Eleventa nunca lo hace (base del 2026-10-24: al entrar otro cajero cierra
    /// el turno y abre otro): pasa si eleventa está abierto en la caja 2 con otro usuario que el de quien vende aquí. Se escribe
    /// de todos modos a nombre de quien lo hizo (decidido, por revisar), y queda dicho para revisarlo.
    /// </summary>
    private async Task DecirAQuienAsync(PosDbContext db, EnvioAEleventa envio, int cajeroDeLaCaja, int? cajeroDelTurno)
    {
        // Eleventa no anota quién hizo una entrada o salida (CORTE_MOVIMIENTOS no tiene usuario: va con el cajero de su turno).
        // El ajuste de un conteo va siempre a nombre del cajero de la configuración (decisión del dueño, 2026-11-27) y no lleva turno.
        if (envio.Tipo == TipoEnvioEleventa.MovimientoDeCaja || envio.Tipo.SinTurno())
            return;
        var usado = envio.CajeroEleventa ?? cajeroDeLaCaja;
        // Con turno propio el turno de allá lo abrió el puente a nombre de quien hizo lo primero, y eleventa no está abierto en esa caja:
        // lo que haga otro en el mismo turno de aquí (quien cierra el de otro, una devolución) no es un eleventa abierto con otro usuario.
        var deOtroTurno = cajeroDelTurno is { } delTurno && delTurno != usado && !opciones.ConTurnoPropio;
        // Lo último de esa caja quedó en el turno de quien lo hizo: ya no hay nada que decir en su pantalla.
        var cajaDelPos = await CajaDelPosAsync(db, envio) ?? Guid.Empty;
        if (cajeroDelTurno is not null && !deOtroTurno)
            _turnoDeOtro.TryRemove(cajaDelPos, out _);
        if (envio.CajeroEleventa is not null && !deOtroTurno)
            return;
        var quien = await QuienLoHizoAsync(db, envio) ?? "—";
        if (envio.CajeroEleventa is null)
            log.LogWarning("{Tipo} {Id} quedó en eleventa a nombre del cajero de la configuración (Eleventa:Cajero, USUARIOS.ID {Cajero}): {Quien} no viene de eleventa.",
                envio.Tipo, envio.Id, usado, quien);
        if (deOtroTurno)
        {
            // «la caja 2», como se llama aquí: con un solo servicio para todas, cada caja tiene su eleventa y su aviso.
            var enCual = await db.Cajas.AsNoTracking().Where(c => c.Id == cajaDelPos).Select(c => c.Nombre).FirstOrDefaultAsync() is { Length: > 0 } nombreDeLaCaja
                ? $"«{nombreDeLaCaja}»" : "esa caja";
            log.LogWarning("{Tipo} {Id} de {Quien} quedó en eleventa a nombre del cajero {Cajero} en un turno del cajero {DelTurno}: eleventa no lo hace "
                + "(al entrar otro cajero cierra el turno y abre otro). Revisa con qué usuario está abierto eleventa en {Caja}.",
                envio.Tipo, envio.Id, quien, usado, cajeroDelTurno, enCual);
            // También en la pantalla de la caja 2 (el chip «Eleventa»), que es lo que se ve en la tienda: el registro nadie lo lee ahí.
            var delTurnoAqui = await db.Usuarios.Where(u => u.EleventaId == cajeroDelTurno).Select(u => u.Nombre).FirstOrDefaultAsync();
            var deQuien = delTurnoAqui is { } nombre ? $"de {nombre}" : $"del usuario {cajeroDelTurno} de eleventa";
            _turnoDeOtro[cajaDelPos] = $"{HoraMexico.ALocal(reloj.GetUtcNow().UtcDateTime):HH:mm}: lo que hizo {quien} en {enCual} quedó en eleventa a su nombre, pero en "
                + $"el turno {deQuien}: eleventa está abierto en {enCual} con ese usuario. Para que el corte de cada quien cuadre en eleventa, que "
                + "cierren ese turno allá y que entre con su usuario quien está vendiendo.";
        }
    }

    /// <summary>
    /// Si lo último que se escribió en eleventa quedó en el turno de otro cajero (revisión del PR #144): lo que dice la pantalla de la
    /// caja 2. Vacío si no, o si después algo ya quedó en el turno de quien lo hizo. En memoria: al reiniciar el servicio se olvida
    /// (queda en el registro).
    /// </summary>
    /// <param name="cajaDelPos">La caja que pregunta: solo lo suyo. Vacía (el navegador de la PC del servicio), lo de todas.</param>
    public string? AvisoDelTurno(Guid? cajaDelPos = null) =>
        cajaDelPos is { } caja ? _turnoDeOtro.GetValueOrDefault(caja)
        : _turnoDeOtro.IsEmpty ? null : string.Join(" ", _turnoDeOtro.OrderBy(a => a.Key).Select(a => a.Value));

    /// <summary>El nombre de quien hizo aquí lo que va en la bandeja: quien cobró, devolvió o hizo la entrada o salida.</summary>
    private static async Task<string?> QuienLoHizoAsync(PosDbContext db, EnvioAEleventa envio)
    {
        var usuarioId = envio.Tipo switch
        {
            TipoEnvioEleventa.Venta => await db.Ventas.Where(v => v.Id == envio.VentaId).Select(v => (Guid?)v.CajeroId).FirstOrDefaultAsync(),
            TipoEnvioEleventa.Cancelacion or TipoEnvioEleventa.Devolucion =>
                await db.Devoluciones.Where(d => d.Id == envio.DevolucionId).Select(d => (Guid?)d.UsuarioId).FirstOrDefaultAsync(),
            TipoEnvioEleventa.MovimientoDeCaja => await db.MovimientosCaja.Where(m => m.Id == envio.MovimientoId).Select(m => (Guid?)m.UsuarioId).FirstOrDefaultAsync(),
            TipoEnvioEleventa.DevolucionDeEleventa =>
                await db.Set<DevolucionDeEleventa>().Where(d => d.Id == envio.DevolucionDeEleventaId).Select(d => (Guid?)d.UsuarioId).FirstOrDefaultAsync(),
            _ => null,
        };
        return usuarioId is { } id ? await db.Usuarios.Where(u => u.Id == id).Select(u => u.Nombre).FirstOrDefaultAsync() : null;
    }

    // ── Los respaldos de eleventa ──

    private DateOnly Hoy() => DateOnly.FromDateTime(HoraMexico.ALocal(reloj.GetUtcNow().UtcDateTime));

    /// <summary>
    /// Si hoy ya se puede escribir en eleventa: con el respaldo del día, sí. Sin él, solo si no es obligatorio
    /// (<see cref="OpcionesEleventa.RespaldoObligatorio"/>) y no hay con qué respaldar, o ya se intentó hoy y no se pudo.
    /// </summary>
    private bool PuedeEscribir(DateOnly hoy) =>
        HayRespaldoDelDia(hoy) || !opciones.RespaldoObligatorio && (!respaldo.Configurado || _respaldoIntentado == hoy);

    /// <summary>El respaldo del día de la base a la que se escribe (el de la copia del ensayo no cuenta para la real).</summary>
    private bool HayRespaldoDelDia(DateOnly hoy) => respaldo.HayDelDia(hoy, _servidor);

    /// <summary>
    /// El respaldo del día con gbak. Si no se pudo, se vuelve a intentar en unos minutos. En el registro del servicio, cuándo
    /// empezó y cuándo terminó, cuánto tardó y cuánto mide (o por qué no se pudo).
    /// </summary>
    private async Task RespaldarAsync(DateOnly hoy, CancellationToken ct)
    {
        _respaldando = true;
        var servidor = _servidor!;
        log.LogInformation("Respaldo de eleventa del día · empieza: gbak de {Servidor} a {Carpeta}", servidor, respaldo.Opciones.Carpeta);
        var inicio = Stopwatch.GetTimestamp();
        try
        {
            var hecho = await respaldo.HacerAsync(servidor, hoy, ct);
            var tardo = Stopwatch.GetElapsedTime(inicio);
            _respaldoIntentado = hoy;
            // Uno que salió bien pero no cuenta como el de la base a la que se escribe no se vuelve a hacer enseguida, en cada vuelta:
            // espera como uno que falló, y la caja dice por qué no se escribe (segunda revisión del PR #145).
            if (hecho.Listo && !HayRespaldoDelDia(hoy))
                hecho = new RespaldoHecho(null, $"El respaldo se hizo ({Path.GetFileName(hecho.Archivo)}), pero no cuenta como el de {servidor}: "
                    + "revisa «Servidor» y «Base» en servicio.json.");
            if (hecho.Listo)
            {
                _respaldoError = null;
                log.LogInformation("Respaldo de eleventa del día · listo en {Tardo} · {Tamano} · {Archivo}", Segundos(tardo), Tamano(hecho.Archivo!), hecho.Archivo);
            }
            else
            {
                _respaldoError = hecho.Error;
                _respaldoDespuesUtc = reloj.GetUtcNow().UtcDateTime + ReintentarRespaldo;
                log.LogWarning("Respaldo de eleventa del día · no se pudo (tardó {Tardo}): {Motivo} Se vuelve a intentar a las {Hora}.", Segundos(tardo), hecho.Error,
                    HoraMexico.ALocal(_respaldoDespuesUtc).ToString("HH:mm", CultureInfo.InvariantCulture));
            }
        }
        finally
        {
            _respaldando = false;
        }
    }

    /// <summary>«92.4 MB», «640.0 KB», «20 B».</summary>
    internal static string Tamano(string archivo)
    {
        long bytes;
        try
        {
            bytes = new FileInfo(archivo).Length;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return "tamaño desconocido";
        }
        return bytes switch
        {
            < 1024 => $"{bytes} B",
            < 1024 * 1024 => $"{(bytes / 1024.0).ToString("0.0", CultureInfo.InvariantCulture)} KB",
            _ => $"{(bytes / (1024.0 * 1024)).ToString("0.0", CultureInfo.InvariantCulture)} MB",
        };
    }

    /// <summary>
    /// La lectura vio que eleventa contesta: si falta el respaldo del día, que la bandeja lo haga ya, aunque no haya nada que
    /// mandar (así lo primero que se cobre en el día no espera a gbak).
    /// </summary>
    public void RespaldarSiFalta()
    {
        if (Activo && respaldo.Configurado && !HayRespaldoDelDia(Hoy()) && reloj.GetUtcNow().UtcDateTime >= _respaldoDespuesUtc)
        {
            _respaldarPronto = true;
            Despertar();
        }
    }

    /// <summary>
    /// Lo que la pantalla de la caja 2 dice del respaldo de eleventa; vacío si no hay nada que decir. Dicho para quien atiende: lo
    /// técnico va en <see cref="DetalleDelRespaldo"/> y en el registro del servicio.
    /// </summary>
    public string? EstadoDelRespaldo()
    {
        var hoy = Hoy();
        if (!Activo || HayRespaldoDelDia(hoy))
            return null;
        if (_respaldando)
            return "Respaldando eleventa antes de mandarle lo del día…";
        var error = _respaldoIntentado == hoy ? _respaldoError : null;
        if (opciones.RespaldoObligatorio)
            return !respaldo.Configurado
                ? "No se manda nada a eleventa: falta configurar su respaldo. La venta sigue; avísale al dueño."
                : error is null ? null
                : "No se manda nada a eleventa hasta respaldarla. La venta sigue y se vuelve a intentar sola; si sigue igual, avísale al dueño.";
        return error is null ? null : "Hoy no se pudo respaldar eleventa y se le manda sin respaldo. Si sigue igual, avísale al dueño.";
    }

    /// <summary>Por qué no se respaldó, con lo técnico (gbak, la configuración), para quien tiene «Configuración de la tienda»; vacío si no hay qué decir.</summary>
    public string? DetalleDelRespaldo()
    {
        var hoy = Hoy();
        if (!Activo || HayRespaldoDelDia(hoy) || _respaldando)
            return null;
        if (!respaldo.Configurado)
            return opciones.RespaldoObligatorio ? "Falta la ruta de gbak.exe para respaldarla antes (Eleventa:Gbak)." : null;
        return _respaldoIntentado == hoy && _respaldoError is { } error ? $"{error} Se vuelve a intentar cada {ReintentarRespaldo.TotalMinutes:0} minutos." : null;
    }

    // ── Eleventa se restauró, o cambió de base ──

    /// <summary>
    /// Una vez por arranque (auditoría, 2026-11-04): si <c>Base</c> ya no es la ruta de la última vez y hay algo pendiente, eso se hizo
    /// para la otra base: las ventas de prueba de un ensayo que no llegaron a la copia irían al eleventa real, si alguien cambia
    /// <c>Base</c> sin apagar <c>Escribir</c> y restaurar el respaldo (el paso 7 del ensayo). El puente se detiene y reanudarlo a mano
    /// es decir que sí van a esta base. Otra IP u otro puerto no cuenta: es la misma base, y lo pendiente sigue siendo suyo. Quien llama
    /// trae el candado; la lectura también pasa por aquí, antes de leer.
    /// </summary>
    public async Task RevisarBaseAsync(PosDbContext db, CancellationToken ct)
    {
        if (_baseRevisada || _servidor is not { } destino)
            return;
        var ruta = destino.RutaDeLaBase;
        var anotada = await db.Set<BaseDeLaBandeja>().FirstOrDefaultAsync(ct);
        if (anotada is null)
            db.Set<BaseDeLaBandeja>().Add(new BaseDeLaBandeja { Ruta = ruta });
        else if (!string.Equals(anotada.Ruta, ruta, StringComparison.OrdinalIgnoreCase))
        {
            var pendientes = await db.EnviosAEleventa.CountAsync(e => e.Estado == EstadoEnvioEleventa.Pendiente, ct);
            if (pendientes > 0)
            {
                await DetenerAsync(db, new Restauracion([$"{RestauracionDeEleventa.CambioLaBase} ({anotada.Ruta} a {ruta}) con {pendientes} "
                    + $"{(pendientes == 1 ? "cosa" : "cosas")} en la bandeja, hechas para la otra: no se manda nada. Si son del ensayo, no reanudes: "
                    + "regresa como dice el instructivo (restaurar el respaldo anotado). Si sí van a esta base, reanuda y se mandan."], null), ct);
                _baseRevisada = true;
                return;
            }
            anotada.Ruta = ruta;
        }
        await db.SaveChangesAsync(ct);
        _baseRevisada = true;
    }

    /// <summary>
    /// Con <c>Escribir</c> prendido y algo que falta, lo vendido entra a la bandeja sin destino: se anota para qué base es, para que
    /// <see cref="RevisarBaseAsync"/> detenga el puente si al completar la configuración es otra (revisión de la rama junta, 2026-11-06). Si ya hay
    /// una anotada se queda: lo pendiente puede ser de esa.
    /// </summary>
    private async Task AnotarLaBaseAMediasAsync(CancellationToken ct)
    {
        if (opciones.Base is not { Length: > 0 } ruta)
            return;
        try
        {
            using var alcance = alcances.CreateScope();
            var db = alcance.ServiceProvider.GetRequiredService<PosDbContext>();
            if (await db.Set<BaseDeLaBandeja>().AnyAsync(ct))
                return;
            db.Set<BaseDeLaBandeja>().Add(new BaseDeLaBandeja { Ruta = ServidorEleventa.RutaDe(ruta) });
            await db.SaveChangesAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning(ex, "No se pudo anotar para qué base es lo que entra a la bandeja de eleventa.");
        }
    }

    /// <summary>
    /// Eleventa ya no tiene lo que le mandó la caja 2 (se restauró un respaldo): el puente deja de escribir y de aplicar la
    /// lectura hasta que alguien con «Configuración de la tienda» lo reanude (<see cref="ReanudarAsync"/>). La caja sigue
    /// vendiendo y lo que va a eleventa espera en la bandeja. Una detención a la vez.
    /// </summary>
    public async Task<DetencionDelPuente> DetenerAsync(PosDbContext db, Restauracion restauracion, CancellationToken ct)
    {
        if (await RestauracionDeEleventa.DetencionAsync(db, ct) is { } ya)
            return ya;
        var pruebas = string.Join("\n", restauracion.Pruebas);
        var detencion = new DetencionDelPuente
        {
            DetectadaUtc = reloj.GetUtcNow().UtcDateTime, Pruebas = pruebas.Length > 2000 ? pruebas[..2000] : pruebas, DesdeUtc = restauracion.DesdeUtc,
        };
        db.Set<DetencionDelPuente>().Add(detencion);
        await db.SaveChangesAsync(ct);
        log.LogError("Puente con eleventa · se detuvo: {Motivo} No escribe en eleventa ni aplica su lectura hasta que se reanude a mano.",
            RestauracionDeEleventa.Texto(restauracion));
        return detencion;
    }

    /// <summary>
    /// Reanudar a mano, después de revisar eleventa (quien llama revisa el permiso): lo que el puente había mandado y ya no
    /// está allá queda por revisar, para anotarlo a mano (la lectura lo sigue descontando de las existencias); los turnos
    /// adoptados que ya no están se sueltan (la caja vuelve a tomar el que eleventa tenga abierto); y el puente vuelve a
    /// escribir y a leer. Queda en la bitácora. Sin eleventa no se puede: no se sabría qué se perdió. Regresa cuántos
    /// envíos quedaron por revisar.
    /// </summary>
    public async Task<int> ReanudarAsync(PosDbContext db, Nucleo.Turnos.Caja caja, Guid usuarioId, string? nota, CancellationToken ct = default)
    {
        var detencion = await db.Set<DetencionDelPuente>().Where(d => d.ReanudadoUtc == null).OrderBy(d => d.DetectadaUtc).FirstOrDefaultAsync(ct)
            ?? throw new InvalidOperationException("El puente con eleventa no está detenido.");
        var servidor = Servidor();
        int perdidos;
        int soltados;
        // Con el candado: ni la bandeja ni la lectura van mientras tanto (si no se suelta pronto, se intenta después).
        using (await IntentarCandadoAsync(opciones.EsperaMaxima * 2, ct)
            ?? throw new InvalidOperationException("La bandeja de eleventa sigue ocupada con eleventa: vuelve a intentarlo en un momento."))
        {
            var ahora = reloj.GetUtcNow().UtcDateTime;
            List<EnvioAEleventa> sinEleventa;
            List<TurnoEnEleventa> sueltos;
            try
            {
                (sinEleventa, sueltos) = await RevisarConEleventaAsync().WaitAsync(opciones.EsperaMaxima, ct);
                async Task<(List<EnvioAEleventa>, List<TurnoEnEleventa>)> RevisarConEleventaAsync()
                {
                    await using var conexion = new FbConnection(servidor.Cadena());
                    await conexion.OpenAsync(FirebirdSinCancelar.Nunca);
                    return (await RestauracionDeEleventa.PerdidosAsync(db, conexion, ahora, FirebirdSinCancelar.Nunca),
                        await TurnosQueYaNoEstanAsync(db, conexion, FirebirdSinCancelar.Nunca));
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException && (EsDeRed(ex) || ex is FbException))
            {
                throw new InvalidOperationException($"{LectorEleventa.Explicar(ex, servidor)} Sin eleventa no se sabe qué se perdió: reanuda cuando conteste.");
            }
            foreach (var envio in sinEleventa)
            {
                envio.Error = Recortar($"Eleventa ya no lo tiene: se perdió al restaurar un respaldo (se había mandado el "
                    + $"{HoraMexico.ALocal(envio.EnviadaUtc!.Value):dd/MM HH:mm}). Anótalo a mano en eleventa.");
                envio.Estado = EstadoEnvioEleventa.PorRevisar;
                (envio.PorRevisarPorque, envio.PorRevisarUtc) = (MotivoPorRevisar.AnotarAMano, ahora);
                // Su número en eleventa ya es de otra cosa (o de nada); el folio de la venta se queda: es el que salió impreso.
                (envio.TicketEleventa, envio.IdEleventa) = (null, null);
                // Tampoco está ya en su turno del puente: no cuenta para quién escribió en él (A11-61).
                envio.TurnoPropioId = null;
                // El ajuste de un conteo que se perdió: su renglón queda «eleventa no lo tomó» y su existencia de aquí regresa a la de eleventa.
                if (envio.Tipo == TipoEnvioEleventa.AjusteDeConteo)
                {
                    envio.Error = ConteosParaEleventa.SePerdio;
                    await ConteosParaEleventa.AlQuedarAsync(db, envio, ahora, ct);
                }
                // Una recepción que se perdió: sus recibos ya no son suyos, queda por revisar con su aviso y la existencia de aquí no se toca
                // (se reintenta con la misma marca, o se captura a mano allá).
                if (envio.Tipo == TipoEnvioEleventa.Recepcion)
                {
                    envio.Error = RecepcionesParaEleventa.SePerdio;
                    foreach (var r in await db.RecepcionesEnEleventa.Where(r => r.EnvioId == envio.Id).ToListAsync(ct))
                        r.ReciboEleventa = null;
                    await RecepcionesParaEleventa.AlQuedarAsync(db, envio, null, ct);
                }
                if (envio.Tipo == TipoEnvioEleventa.AperturaDePaquete)
                {
                    envio.Error = AperturasParaEleventa.SePerdio;
                    if (await db.AperturasEnEleventa.SingleOrDefaultAsync(a => a.EnvioId == envio.Id, ct) is { } ap)
                        (ap.AjusteOrigenEleventa, ap.AjusteDestinoEleventa) = (null, null);
                    await AperturasParaEleventa.AlQuedarAsync(db, envio, null, ct);
                }
            }
            db.Set<TurnoEnEleventa>().RemoveRange(sueltos);
            soltados = sueltos.Count;
            // Reanudar es decir que lo pendiente sí va a esta base.
            if (await db.Set<BaseDeLaBandeja>().FirstOrDefaultAsync(ct) is { } anotada)
                anotada.Ruta = servidor.RutaDeLaBase;
            detencion.ReanudadoUtc = ahora;
            detencion.ReanudoId = usuarioId;
            detencion.Nota = nota?.Trim() is { Length: > 0 } texto ? (texto.Length > 500 ? texto[..500] : texto) : null;
            detencion.Perdidos = perdidos = sinEleventa.Count;
            new ServicioControl(db).Registrar(caja.SucursalId, caja.Id, usuarioId, AccionControlada.ConfigurarTienda,
                Recortar($"Reanudó el puente con eleventa (detenido el {HoraMexico.ALocal(detencion.DetectadaUtc):dd/MM HH:mm}: "
                    + $"{detencion.Pruebas.Replace("\n", "; ")}). {(perdidos == 0 ? "No se perdió nada de lo que mandó la caja 2"
                        : $"{perdidos} {(perdidos == 1 ? "cosa que había mandado la caja 2 quedó" : "cosas que había mandado la caja 2 quedaron")} por revisar")}"
                    + (sueltos.Count > 0 ? $"; se soltaron {sueltos.Count} turnos de eleventa que ya no están" : "")
                    + (detencion.Nota is { } n ? $". {n}" : "")));
            await db.SaveChangesAsync(ct);
        }
        log.LogWarning("Puente con eleventa · se reanudó a mano (estaba detenido desde el {Detenido}): {Perdidos} envíos quedaron por revisar y se soltaron {Soltados} turnos de eleventa que ya no están.",
            HoraMexico.ALocal(detencion.DetectadaUtc).ToString("dd/MM HH:mm", CultureInfo.InvariantCulture), perdidos, soltados);
        Despertar();
        return perdidos;
    }

    /// <summary>Los turnos de eleventa que adoptó la caja nueva, sin su corte todavía, que ya no están en eleventa como estaban.</summary>
    private static async Task<List<TurnoEnEleventa>> TurnosQueYaNoEstanAsync(PosDbContext db, FbConnection conexion, CancellationToken ct)
    {
        var adoptados = await db.Set<TurnoEnEleventa>().Where(t => t.TomadoUtc == null).ToListAsync(ct);
        if (adoptados.Count == 0)
            return [];
        await using var tx = await conexion.BeginTransactionAsync(new FbTransactionOptions
        {
            TransactionBehavior = FbTransactionBehavior.Read | FbTransactionBehavior.Concurrency | FbTransactionBehavior.NoWait,
        }, ct);
        var sueltos = new List<TurnoEnEleventa>();
        foreach (var adoptado in adoptados)
        {
            var uno = new HuellaDelPuente([], [new TurnoDeEleventa(adoptado.TurnoEleventa, HoraMexico.ALocal(adoptado.InicioUtc))], new Dictionary<string, int>());
            if (await RestauracionDeEleventa.RevisarAsync(conexion, tx, uno, ct) is not null)
                sueltos.Add(adoptado);
        }
        await tx.CommitAsync(ct);
        return sueltos;
    }

    /// <summary>
    /// El fondo del turno del puente que abre lo que se manda, con turno propio: el del turno de aquí que lo abre, salvo que algo de ese turno ya
    /// haya entrado a eleventa (<see cref="TurnoPropioEnEleventa.FondoParaAbrirAsync"/>).
    /// </summary>
    private static async Task<long> FondoDelTurnoAsync(PosDbContext db, EnvioAEleventa envio, CancellationToken ct)
    {
        try
        {
            // El de ese turno, si nada suyo ha entrado a eleventa; si ya entró algo, 0: su fondo ya fue (R1-a).
            return await TurnoAquiAsync(db, envio, ct) is { } turno
                ? await TurnoPropioEnEleventa.FondoParaAbrirAsync(db, turno,
                    await db.Turnos.AsNoTracking().Where(t => t.Id == turno).Select(t => t.FondoCentavos).FirstOrDefaultAsync(ct), ct)
                : 0;
        }
        catch (InvalidOperationException)
        {
            return 0;
        }
    }

    /// <summary>El turno de aquí de lo que se manda, o vacío si ya no se sabe (no debería): entonces va en el turno del puente abierto, como antes.</summary>
    private static async Task<Guid?> TurnoAquiSinFallarAsync(PosDbContext db, EnvioAEleventa envio, CancellationToken ct)
    {
        try
        {
            return await TurnoAquiAsync(db, envio, ct);
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>Lo que lleva turno del POS y cuenta como escrito por ese turno en el turno del puente (A11-61): no el cierre, ni lo que no lleva turno.</summary>
    private static bool LlevaTurnoDelPos(TipoEnvioEleventa tipo) => tipo is TipoEnvioEleventa.Venta or TipoEnvioEleventa.Cancelacion
        or TipoEnvioEleventa.Devolucion or TipoEnvioEleventa.MovimientoDeCaja or TipoEnvioEleventa.DevolucionDeEleventa;

    /// <summary>El turno de la caja nueva de lo que se mandó: el de la venta, el de donde salió lo devuelto o el del movimiento.</summary>
    private static async Task<Guid?> TurnoAquiAsync(PosDbContext db, EnvioAEleventa envio, CancellationToken ct) => envio.Tipo switch
    {
        TipoEnvioEleventa.Venta => await db.Ventas.Where(v => v.Id == envio.VentaId).Select(v => (Guid?)v.TurnoId).FirstOrDefaultAsync(ct),
        TipoEnvioEleventa.Cancelacion or TipoEnvioEleventa.Devolucion =>
            await db.Devoluciones.Where(d => d.Id == envio.DevolucionId).Select(d => (Guid?)d.TurnoId).FirstOrDefaultAsync(ct),
        TipoEnvioEleventa.MovimientoDeCaja => await db.MovimientosCaja.Where(m => m.Id == envio.MovimientoId).Select(m => (Guid?)m.TurnoId).FirstOrDefaultAsync(ct),
        TipoEnvioEleventa.DevolucionDeEleventa =>
            await db.Set<DevolucionDeEleventa>().Where(d => d.Id == envio.DevolucionDeEleventaId).Select(d => (Guid?)d.TurnoId).FirstOrDefaultAsync(ct),
        _ => null,
    };

    private static string Recortar(string texto) => texto.Length > 500 ? texto[..500] : texto;

    /// <summary>
    /// La PC apagada, la red caída o lenta, o eleventa que no terminó de contestar a tiempo (la llamada se canceló): no es de
    /// lo que se manda, es de la red. Quien llama ya descartó que se esté apagando el servicio.
    /// </summary>
    internal static bool EsDeRed(Exception ex) =>
        ex is FbException { ErrorCode: 335544721 /* network_error */ or 335544726 /* net_read_err */ or 335544727 /* net_write_err */ }
            or TimeoutException or OperationCanceledException or System.Net.Sockets.SocketException or IOException
        || ex.InnerException is { } interna && EsDeRed(interna);

    /// <summary>Otra escritura tenía los mismos renglones de eleventa (el mismo producto, el mismo turno…).</summary>
    private static bool EsChoqueDeCandados(Exception ex) =>
        ex is FbException f && f.Errors.Any(e => e.Number is 335544345 /* lock_conflict */ or 335544336 /* deadlock */ or 335544451 /* update_conflict */);
}
