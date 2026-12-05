using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using PapeleriaPos.Datos;
using PapeleriaPos.Datos.Central;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Avisos;
using PapeleriaPos.Nucleo.Central;
using PapeleriaPos.Nucleo.Control;

namespace PapeleriaPos.Servicio.Central;

/// <summary>Cómo va la subida al central, para la tarjeta «Central».</summary>
public enum ComoVaLaSubida
{
    /// <summary>Sin enlace con el central.</summary>
    SinEnlace,
    /// <summary>No se manda nada ahora: el modo de prueba, la bandeja apagada, una base sin sucursal o una restauración pendiente.</summary>
    EnPausa,
    /// <summary>El central tiene todo lo de esta base.</summary>
    AlDia,
    /// <summary>Hay marcas por subir y se están mandando.</summary>
    Subiendo,
    /// <summary>El central no contesta (sin red, NetBird caído): se reintenta solo.</summary>
    SinConexion,
    /// <summary>El central pidió esperar (cuarentena, 429, 503): se reintenta solo.</summary>
    Esperando,
    /// <summary>Se detuvo (rechazado, la llave ya no sirve, un tipo que no cuadra): hasta «Reintentar» o reiniciar el servicio.</summary>
    Detenida,
}

/// <summary>Lo que la tarjeta muestra de la subida, en memoria.</summary>
public sealed record EstadoDeLaSubida(ComoVaLaSubida Como, string? Motivo, DateTime DesdeUtc, DateTime? UltimaSubidaUtc);

/// <summary>Cómo se habla con el central (las pruebas lo cambian por el central de prueba).</summary>
public class CanalAlCentral
{
    /// <summary>Lo más que se espera una respuesta: un lote grande por una red lenta.</summary>
    public static readonly TimeSpan Espera = TimeSpan.FromMinutes(2);

    /// <summary>Lo más que se espera a conectar: sin NetBird no tarda en decir que no.</summary>
    public static readonly TimeSpan EsperaAlConectar = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Solo a la dirección validada (<see cref="ApiCentralDeLaTienda.Direccion"/>): sin seguir redirecciones (con un 307 el código o los
    /// lotes irían a otra parte) ni el proxy del sistema (saldrían de NetBird). Con <c>https://</c>, el certificado se valida como siempre:
    /// aquí nunca va un <c>RemoteCertificateValidationCallback</c> que se lo salte (lo cuida <c>EnlazarConElCentralTests</c>).
    /// </summary>
    internal static readonly SocketsHttpHandler Compartido = new()
    {
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        AllowAutoRedirect = false,
        UseProxy = false,
        ConnectTimeout = EsperaAlConectar,
    };

    /// <summary>Un cliente hacia <paramref name="direccion"/>; quien lo pide lo suelta.</summary>
    public virtual HttpClient Cliente(Uri direccion) => new(Compartido, disposeHandler: false) { BaseAddress = direccion, Timeout = Espera };
}

/// <summary>
/// La tienda manda (docs/propuestas/central-subida-y-cuadre.md, «La tienda manda»): un trabajo de fondo de la caja principal, calcado del
/// que manda a eleventa. Cada pocos segundos revisa si hay algo después de lo confirmado; si el central no tiene todo, empieza por la subida
/// completa. Cada lote sale de una lectura de la base (<see cref="LotesDeLaTienda.ArmarAsync"/>), se revisa con la regla de tipos del
/// central y, con la respuesta, se borran las marcas confirmadas. Sin red, reintenta solo y nunca avisa en la caja.
/// <para>Cuando queda al día y toca, cuadra con el central antes que cualquier lote nuevo: eso va en <c>SubidaAlCentral.Cuadre.cs</c>.</para>
/// </summary>
public sealed partial class SubidaAlCentral(
    IServiceScopeFactory alcances, EnlaceConElCentral enlace, ConfirmadoFueraDeLaBase fuera, CanalAlCentral canal, ModoPrueba prueba,
    RestauracionDeRespaldos restauracion, TimeProvider reloj, ILogger<SubidaAlCentral> log) : BackgroundService
{
    /// <summary>Cada cuánto se revisa si hay algo nuevo.</summary>
    public static readonly TimeSpan CadaCuanto = TimeSpan.FromSeconds(2);

    /// <summary>Lo que se espera sin enlace, en pausa o detenida (enlazar y «Reintentar» la despiertan antes).</summary>
    public static readonly TimeSpan SinNadaQueHacer = TimeSpan.FromSeconds(30);

    /// <summary>Lo que se espera con un lote en cuarentena (el central se actualiza y el mismo lote entra).</summary>
    public static readonly TimeSpan EnCuarentena = TimeSpan.FromMinutes(15);

    /// <summary>Con algo por subir y sin una subida aceptada en este tiempo, el aviso de «la tienda no ha subido» (sin red, central apagado).</summary>
    public static readonly TimeSpan Callada = TimeSpan.FromDays(1);

    /// <summary>La clave de los avisos de la subida (módulo «central»): «subida:detenida» y «subida:callada».</summary>
    public const string Avisos = "subida:";

    /// <summary>Lo que dice la tarjeta (y el aviso) cuando el central no acepta lo que se mandó: en palabras del dueño, con qué hacer.</summary>
    public const string NoAcepto = "El central no aceptó lo que mandó esta tienda. Avísale a quien lleva el sistema; mientras, lo de la tienda se guarda aquí y no se pierde.";

    /// <summary>Cuando la llave ya no sirve.</summary>
    public const string EnlazarOtraVez = "El central ya no reconoce a esta tienda: hay que enlazarla otra vez, con un código nuevo del central (central-codigo --reenlazar).";

    /// <summary>Cuando un lote no se puede armar (una marca de una tabla que ya no viaja, un valor que no se puede mandar).</summary>
    public const string NoSeArma = "Algo de lo que guarda esta tienda no se puede mandar al central. Avísale a quien lleva el sistema; mientras, lo de la tienda se guarda aquí y no se pierde.";

    /// <summary>Cuando el archivo del enlace está pero no sirve (de otra PC, dañado).</summary>
    public const string EnlaceDanado = "El enlace con el central de esta PC no sirve (¿se copió de otra PC?): hay que enlazarla otra vez, con un código nuevo del central (central-codigo --reenlazar).";

    /// <summary>Cuando la tienda tuvo que empezar sola demasiadas épocas en un día (<see cref="EpocasPropiasPorDia"/>).</summary>
    public const string MuchasEpocas = "La tienda tuvo que volver a subir todo al central varias veces hoy: algo no cuadra entre la tienda y el central. "
        + "Avísale a quien lleva el sistema; mientras, lo de la tienda se guarda aquí y no se pierde.";

    /// <summary>
    /// Cuántas épocas puede empezar la tienda por su cuenta en un día (una copia vieja de la base, un central restaurado, una época que el
    /// central ya apartó): con una más se detiene, y así un central que contesta mal no la pone a marcar todo una y otra vez en la base de
    /// la caja. Se cuenta en memoria: reiniciar el servicio empieza de cero, pero no antes de <see cref="EntreEpocasPropias"/>.
    /// </summary>
    public const int EpocasPropiasPorDia = 3;

    /// <summary>
    /// Lo menos entre dos épocas que empieza la tienda por su cuenta: lo mismo que pide el central (<see cref="ReceptorDeLotes.EntreEpocas"/>).
    /// Cuenta desde que empezó la época de la base (<see cref="IdentidadDeLaInstalacion.EpocaDesdeAsync"/>), así que un servicio que se
    /// reinicia una y otra vez tampoco marca todo en cada arranque.
    /// </summary>
    public static readonly TimeSpan EntreEpocasPropias = ReceptorDeLotes.EntreEpocas;

    /// <summary>Cuando no se puede escribir lo confirmado fuera de la base (<see cref="ConfirmadoFueraDeLaBase"/>).</summary>
    public const string NoSeEscribeConfirmado = $"No se puede escribir {ConfirmadoFueraDeLaBase.NombreDelArchivo} junto a la base (¿un permiso, el "
        + "antivirus, el disco?). Lo de la tienda sube y no se pierde, pero sin la protección contra una copia vieja de la base puesta a mano. "
        + "Avísale a quien lleva el sistema.";

    /// <summary>
    /// Con tantas vueltas seguidas que fallan igual (el archivo del enlace o el de lo confirmado que no se abren, algo que truena), el aviso
    /// en la caja; si es al armar un lote, se detiene. Con las pausas que crecen, son unos 25 minutos.
    /// </summary>
    public const int FallasParaAvisar = 10;

    private static readonly TimeSpan PausaMinima = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan PausaMaxima = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan EsperaMaxima = TimeSpan.FromHours(1);

    private readonly SemaphoreSlim _despertar = new(0, 1);
    private TimeSpan _pausa = PausaMinima;
    /// <summary>Si ya se anotó en la base que hay algo por subir (<see cref="LotesDeLaTienda.PendienteDesde"/>): para no escribir en cada vuelta.</summary>
    private bool? _pendienteAnotado;
    /// <summary>Cuándo empezó la tienda por su cuenta cada época de las últimas 24 horas (<see cref="EpocasPropiasPorDia"/>).</summary>
    private readonly List<DateTime> _epocasPropias = [];
    /// <summary>Las vueltas seguidas que fallaron con el mismo tipo de error, y si ya se avisó.</summary>
    private string? _tipoDeFalla;
    private int _fallas;
    /// <summary>Si hay aviso de «falla» (nulo: no se sabe, al arrancar; la primera vuelta buena lo quita).</summary>
    private bool? _avisoDeFalla;
    /// <summary>Las veces seguidas que no se pudo armar un lote por algo que no es <see cref="LoteQueNoSeArma"/>.</summary>
    private int _fallasAlArmar;
    /// <summary>Las veces seguidas que no se pudo escribir <see cref="ConfirmadoFueraDeLaBase"/>, y si ya se avisó.</summary>
    private int _fallasAlAnotarFuera;
    private bool _avisoDeFuera;
    /// <summary>El último error al escribir <see cref="ConfirmadoFueraDeLaBase"/>: el registro lo dice una vez, no en cada vuelta.</summary>
    private string? _errorAlAnotarFuera;
    /// <summary>
    /// La época que esta tienda empezó y cuyo archivo de lo confirmado no se pudo escribir: que falte no es una copia vieja de la base sino
    /// eso, y no cuenta como regreso.
    /// </summary>
    private Guid? _epocaSinArchivo;
    /// <summary>Si hay aviso de «subiendo todo otra vez» (nulo: no se sabe, al arrancar).</summary>
    private bool? _avisoDeEpoca;
    /// <summary>Si en esta vuelta ya se revisó lo de «un día sin subir».</summary>
    private bool _calladaRevisada;
    /// <summary>Si ya se vio en esta corrida que la base tiene <see cref="LotesDeLaTienda.FueraEscrito"/>.</summary>
    private bool _fueraEscritoVisto;
    private volatile EstadoDeLaSubida _estado = new(ComoVaLaSubida.SinEnlace, null, DateTime.UtcNow, null);
    /// <summary>Si ya se dijo en el registro que hay un enlace guardado con el central apagado en esta PC (una vez por corrida).</summary>
    private bool _enlaceApagadoDicho;
    /// <summary>La próxima vez que se revisan los avisos de enlazar o desenlazar que ya cumplieron su plazo.</summary>
    private DateTime _revisarAvisosDelEnlace = DateTime.MinValue;

    /// <summary>Cada cuánto se revisa si hay avisos de enlazar o desenlazar que ya se van (<see cref="ApiCentralDeLaTienda.AvisoDelEnlaceDura"/>).</summary>
    private static readonly TimeSpan CadaCuantoLosAvisosDelEnlace = TimeSpan.FromMinutes(10);

    /// <summary>Cómo va, para la tarjeta.</summary>
    public EstadoDeLaSubida Estado => _estado;

    /// <summary>Que revise ya (al enlazar, al pedir «Reintentar»).</summary>
    public void Despertar()
    {
        try
        {
            _despertar.Release();
        }
        catch (SemaphoreFullException)
        {
            // Ya estaba por despertar.
        }
    }

    /// <summary>Sale de «detenida» y revisa ya («Reintentar» en la tarjeta).</summary>
    public void Reintentar()
    {
        if (_estado.Como == ComoVaLaSubida.Detenida)
            Poner(ComoVaLaSubida.EnPausa, "Reintentando…");
        Despertar();
    }

    /// <summary>Recién enlazada: sale de «detenida» o «sin enlace» y revisa ya (la tarjeta no dice «sin enlazar» mientras).</summary>
    public void AlEnlazar()
    {
        Poner(ComoVaLaSubida.EnPausa, "Revisando…");
        _pausa = PausaMinima;
        Despertar();
    }

    /// <summary>Recién desenlazada: la tarjeta lo dice ya, sin esperar a la siguiente vuelta.</summary>
    public void AlDesenlazar()
    {
        Poner(ComoVaLaSubida.SinEnlace, null);
        Despertar();
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TimeSpan espera;
            try
            {
                espera = await VueltaAsync(ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                log.LogError(ex, "Subida al central: algo falló al armar o mandar un lote; se reintenta.");
                espera = TrasUnaFalla("Algo falló al armar o mandar el lote; se reintenta solo.");
            }
            try
            {
                if (espera > TimeSpan.Zero)
                    await _despertar.WaitAsync(espera, ct);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    /// <summary>
    /// Una vuelta: hace lo que toca y devuelve cuánto esperar para la siguiente (cero: seguir ya). Si algo truena, nunca se queda callada:
    /// revisa lo de «un día sin subir» y, con <see cref="FallasParaAvisar"/> vueltas seguidas que fallan igual, avisa en la caja.
    /// </summary>
    internal async Task<TimeSpan> VueltaAsync(CancellationToken ct)
    {
        _calladaRevisada = false;
        TimeSpan espera;
        try
        {
            espera = await HacerLaVueltaAsync(ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return await TrasFallarAsync(ex, ct);
        }
        (_tipoDeFalla, _fallas, _fallasAlArmar) = (null, 0, 0);
        if (_avisoDeFalla != false)
        {
            await using var alcance = alcances.CreateAsyncScope();
            await QuitarAvisoAsync(alcance.ServiceProvider.GetRequiredService<PosDbContext>(), "falla", ct);
            _avisoDeFalla = false;
        }
        return espera;
    }

    /// <summary>
    /// Una vuelta que falló: se reintenta solo, con pausas que crecen. Antes, lo que haría una vuelta normal para no quedarse callada:
    /// anota desde cuándo hay algo por subir, revisa lo de «un día sin subir» y, si ya van <see cref="FallasParaAvisar"/> seguidas del mismo
    /// tipo, avisa en la caja (el archivo del enlace o el de lo confirmado que no se abren, o algo que truena siempre igual).
    /// </summary>
    private async Task<TimeSpan> TrasFallarAsync(Exception ex, CancellationToken ct)
    {
        var tipo = ex.GetType().FullName;
        _fallas = tipo == _tipoDeFalla ? _fallas + 1 : 1;
        _tipoDeFalla = tipo;
        var (motivo, paraElDueno) = ex switch
        {
            // Pasajero: no es «sin enlace» (eso apagaría la bandeja).
            EnlaceQueNoSeLeyo => ("El enlace con el central de esta PC no se pudo abrir ahora: se reintenta solo.",
                $"El archivo del enlace con el central ({EnlaceConElCentral.NombreDelArchivo}, junto a la base) no se puede abrir (¿un permiso, el antivirus?): "
                + "mientras, no se sube nada. Lo de la tienda se guarda aquí y no se pierde; avísale a quien lleva el sistema."),
            ConfirmadoQueNoSeLeyo => ("Lo que el central ya confirmó no se pudo leer ahora: se reintenta solo.",
                $"El archivo {ConfirmadoFueraDeLaBase.NombreDelArchivo} (junto a la base) no se puede abrir (¿un permiso, el antivirus?): mientras, no se "
                + "sube nada. Lo de la tienda se guarda aquí y no se pierde; avísale a quien lleva el sistema."),
            _ => ("Algo falló al armar o mandar el lote; se reintenta solo.",
                "Algo en esta PC impide subir al central y se reintenta solo sin lograrlo. Lo de la tienda se guarda aquí y no se pierde; avísale a "
                + "quien lleva el sistema."),
        };
        if (ex is EnlaceQueNoSeLeyo or ConfirmadoQueNoSeLeyo)
            log.LogWarning("Subida al central: {Motivo} ({Veces} seguidas)", motivo, _fallas);
        else
            log.LogError(ex, "Subida al central: algo falló al armar o mandar un lote; se reintenta ({Veces} seguidas).", _fallas);
        try
        {
            await using var alcance = alcances.CreateAsyncScope();
            var db = alcance.ServiceProvider.GetRequiredService<PosDbContext>();
            var (enlazada, ilegible) = enlace.LeerSinFallar();
            if (enlazada is not null || ilegible)
            {
                if (await LotesDeLaTienda.HayQueSubirAsync(db, ct))
                    await AnotarPendienteAsync(db, true, ct);
                if (!_calladaRevisada)
                    await RevisarSiEstaCalladaAsync(db, enlazada, ct);
                if (_fallas >= FallasParaAvisar && _avisoDeFalla != true
                    && (await IdentidadDeLaInstalacion.SucursalAsync(db, ct) ?? enlazada?.Sucursal) is { } sucursal)
                {
                    log.LogWarning("Subida al central: {Veces} vueltas seguidas fallan igual ({Tipo}): se avisa en la caja.", _fallas, tipo);
                    await AvisarAsync(db, sucursal, "falla", "La tienda no puede subir al central", paraElDueno, ct);
                    _avisoDeFalla = true;
                }
            }
        }
        catch (Exception otra) when (otra is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            log.LogWarning(otra, "Subida al central: después de fallar, tampoco se pudo revisar si avisar.");
        }
        return TrasUnaFalla(motivo);
    }

    /// <summary>
    /// Después de una vuelta que falló: «sin conexión», con pausas que crecen. Pero si estaba detenida, se queda así: una falla de paso no
    /// la saca de «detenida» (se volvería a mandar el lote rechazado sin «Reintentar»). «Sin enlace» sí cambia: es también el estado al
    /// arrancar, y desenlazar quita el archivo (sin él no hay falla).
    /// </summary>
    private TimeSpan TrasUnaFalla(string motivo) => _estado.Como == ComoVaLaSubida.Detenida ? SinNadaQueHacer : SinConexion(motivo);

    private async Task<TimeSpan> HacerLaVueltaAsync(CancellationToken ct)
    {
        await using var alcance = alcances.CreateAsyncScope();
        var db = alcance.ServiceProvider.GetRequiredService<PosDbContext>();
        // Haya o no enlace, y aunque el central esté apagado: los avisos de enlazar o desenlazar se van solos.
        await QuitarAvisosViejosDelEnlaceAsync(db, ct);
        // Con el central apagado en esta PC (Central:Activo, de fábrica), no hay enlace aunque quede el archivo de cuando estaba encendido
        // (auditoría 2, AD-01): no se sube nada y la bandeja se apagó al arrancar.
        if (!EnlaceConElCentral.Activo(alcance.ServiceProvider.GetRequiredService<IConfiguration>()))
        {
            if (!_enlaceApagadoDicho && enlace.LeerSinFallar() is var (guardado, ilegible) && (guardado is not null || ilegible || enlace.Danado))
            {
                log.LogWarning("Subida al central: hay un enlace guardado, pero el central está apagado en esta PC ({Clave}): no se sube nada.",
                    EnlaceConElCentral.ClaveActivo);
                _enlaceApagadoDicho = true;
            }
            await SinEnlaceNoHayCuadreAsync(db, ct);
            return Poner(ComoVaLaSubida.SinEnlace, null, SinNadaQueHacer);
        }
        // Si el archivo está pero no se abre, lanza EnlaceQueNoSeLeyo: lo atiende TrasFallarAsync.
        var enlazada = enlace.Leer();
        if (enlazada is null)
        {
            await SinEnlaceNoHayCuadreAsync(db, ct);
            if (!enlace.Danado)
                return Poner(ComoVaLaSubida.SinEnlace, null, SinNadaQueHacer);
            if (_estado.Motivo != EnlaceDanado && await IdentidadDeLaInstalacion.SucursalAsync(db, ct) is { } deLaBase)
                await AvisarAsync(db, deLaBase, "enlace", "La tienda no puede subir al central", EnlaceDanado, ct);
            return Poner(ComoVaLaSubida.SinEnlace, EnlaceDanado, SinNadaQueHacer);
        }
        await LeerElCuadreAnotadoAsync(db, ct);
        await RevisarSiEstaCalladaAsync(db, enlazada, ct);
        if (_estado.Como == ComoVaLaSubida.Detenida)
            return SinNadaQueHacer;
        if (restauracion.Pedido is { } pedido && File.Exists(pedido))
            return Poner(ComoVaLaSubida.EnPausa, "Hay una restauración pendiente: se sube después de restaurar.", SinNadaQueHacer);

        var (que, porQue) = await BandejaDelCentral.QueSeEnviaAsync(db, prueba.Activo, ct);
        if (que == BandejaDelCentral.QueSeEnvia.Nada)
            return Poner(ComoVaLaSubida.EnPausa, porQue, SinNadaQueHacer);
        if (await IdentidadDeLaInstalacion.SucursalAsync(db, ct) is { } sucursal && sucursal != enlazada.Sucursal)
            return await DetenerAsync(db, enlazada, "Esta base es de otra sucursal que la del enlace: hay que enlazarla otra vez desde esta base.",
                $"la base es de la sucursal {sucursal} y el enlace, de {enlazada.Sucursal}", ct);
        // Lo común: nada nuevo. Una consulta barata, sin abrir una lectura para armar. Si hay algo, se anota desde cuándo ya (lo de «un día
        // sin subir» cuenta desde ahí, aunque lo que sigue falle).
        var hay = que == BandejaDelCentral.QueSeEnvia.LoMarcado && await LotesDeLaTienda.HayQueSubirAsync(db, ct);
        if (hay)
            await AnotarPendienteAsync(db, true, ct);
        // Antes de mandar nada: si alguien puso encima una copia vieja de la base sin cambiar de época, sus cambios nuevos tomarían números
        // que el central ya tiene, y con su respuesta se borrarían marcas que nunca subieron. Lo de fuera de la base no regresa con la copia.
        if (que == BandejaDelCentral.QueSeEnvia.LoMarcado && await RegresoAsync(db, enlazada, ct) is { } regreso)
            return await SubirTodoOtraVezAsync(db, enlazada, $"la base regresó en el tiempo ({regreso}; ¿una copia vieja puesta a mano?)", ct);
        if (que == BandejaDelCentral.QueSeEnvia.SubirTodo)
        {
            log.LogWarning("Subida al central: se empieza una subida completa, con época nueva. El central aparta la réplica de antes. {PorQue}", porQue);
            await AnotarPendienteAsync(db, true, ct);
            var anterior = await IdentidadDeLaInstalacion.EpocaAsync(db, ct);
            var (epoca, hasta) = await BandejaDelCentral.EmpezarSubidaCompletaAsync(db, ct);
            log.LogInformation("Subida al central: la subida completa de la época {Epoca} marcó hasta el cambio {Hasta}.", epoca, hasta);
            // Lo que el cuadre estaba corrigiendo era de la época de antes.
            OlvidarLoPendienteDelCuadre();
            // La época nueva, también fuera de la base: la de antes pasa a las que ya pasaron, y una copia vieja con ella se reconoce desde ya.
            // Si no se puede escribir, se dice ya en la caja (no a las 10): que falte el archivo de esta época no es una copia vieja.
            if (!await AnotarFueraAsync(db, enlazada, epoca, 0, ct, anterior, avisarYa: true))
                _epocaSinArchivo = epoca;
            return Poner(ComoVaLaSubida.Subiendo, null, TimeSpan.Zero);
        }
        if (!hay)
            return await AlDiaAsync(db, enlazada, alcance.ServiceProvider, ct);

        LoteDeSubida? armado;
        try
        {
            armado = await LotesDeLaTienda.ArmarAsync(db, ct: ct);
        }
        catch (LoteQueNoSeArma ex)
        {
            return await DetenerAsync(db, enlazada, NoSeArma, $"un lote no se pudo armar: {ex.Message}", ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Algo que no se esperaba al armar: se reintenta, pero si sigue igual no se queda dando vueltas.
            if (++_fallasAlArmar < FallasParaAvisar)
                throw;
            _fallasAlArmar = 0;
            return await DetenerAsync(db, enlazada, NoSeArma,
                $"un lote no se pudo armar {FallasParaAvisar} veces seguidas ({ex.GetType().Name}: {ex.Message})", ct);
        }
        _fallasAlArmar = 0;
        if (armado is not { } lote)
            return await AlDiaAsync(db, enlazada, alcance.ServiceProvider, ct);
        try
        {
            AplicadorDeLotes.Revisar(lote);
        }
        catch (LoteInvalido ex)
        {
            return await DetenerAsync(db, enlazada, NoAcepto, $"un lote no cuadra con lo que acepta el central y no se mandó: {ex.Message}", ct);
        }

        if (_estado.Como != ComoVaLaSubida.SinConexion && _estado.Como != ComoVaLaSubida.Esperando)
            Poner(ComoVaLaSubida.Subiendo, null);
        HttpResponseMessage respuesta;
        try
        {
            using var cliente = canal.Cliente(enlazada.Direccion);
            using var peticion = new HttpRequestMessage(HttpMethod.Post, ContratoDeSubida.RutaDeLotes)
            {
                Content = new ByteArrayContent(ContratoDeSubida.Comprimir(lote)),
            };
            peticion.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
            peticion.Content.Headers.ContentEncoding.Add(ContratoDeSubida.Compresion);
            peticion.Headers.Authorization = new AuthenticationHeaderValue(ContratoDeSubida.EsquemaDeLaLlave, enlazada.Llave);
            respuesta = await cliente.SendAsync(peticion, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            return SinConexion("El central no contesta (¿sin internet o NetBird?): se reintenta solo.");
        }
        using (respuesta)
            return await AtenderAsync(db, enlazada, lote, respuesta, ct);
    }

    /// <summary>
    /// La tienda empieza por su cuenta una época nueva (<paramref name="porQue"/>, para el registro y la bitácora): olvida la subida completa
    /// (la siguiente vuelta empieza otra) y sigue ya; la tarjeta dice «subiendo», queda un renglón en la bitácora y un aviso en la caja hasta
    /// que termine. Nunca dos a menos de <see cref="EntreEpocasPropias"/>, y con más de <see cref="EpocasPropiasPorDia"/> en un día se detiene.
    /// </summary>
    private async Task<TimeSpan> SubirTodoOtraVezAsync(PosDbContext db, EnlaceGuardado enlazada, string porQue, CancellationToken ct)
    {
        var ahora = reloj.GetUtcNow().UtcDateTime;
        _epocasPropias.RemoveAll(t => ahora - t >= TimeSpan.FromDays(1));
        if (_epocasPropias.Count >= EpocasPropiasPorDia)
            // Si lo de fuera de la base no se puede escribir, eso es lo que hay que arreglar, y es lo que se dice.
            return await DetenerAsync(db, enlazada, _fallasAlAnotarFuera > 0 ? NoSeEscribeConfirmado : MuchasEpocas,
                $"la tienda ya empezó {_epocasPropias.Count} épocas por su cuenta en un día, y ahora {porQue}", ct);
        // Desde la última que empezó esta corrida; recién arrancado, desde que empezó la época de la base (sobrevive a reiniciar, y el
        // central tampoco acepta otra antes).
        var ultima = _epocasPropias.Count > 0 ? _epocasPropias[^1] : await IdentidadDeLaInstalacion.EpocaDesdeAsync(db, ct);
        if (ultima is { } antes && ahora - antes is var paso && paso < EntreEpocasPropias)
        {
            log.LogWarning("Subida al central: {PorQue}. Hace menos de {Minutos:0} minutos que se subió todo otra vez: se espera.", porQue,
                EntreEpocasPropias.TotalMinutes);
            return Poner(ComoVaLaSubida.Esperando, "La tienda vuelve a subir todo en unos minutos.", EntreEpocasPropias - paso);
        }
        _epocasPropias.Add(ahora);
        log.LogWarning("Subida al central: {PorQue}. No se borra nada y se sube todo con época nueva.", porQue);
        await BandejaDelCentral.VolverASubirTodoAsync(db, ct);
        if (enlace.LeerSinFallar().Enlace == enlazada)
        {
            var sucursal = await IdentidadDeLaInstalacion.SucursalAsync(db, ct) ?? enlazada.Sucursal;
            new ServicioControl(db).Registrar(sucursal, null, null, AccionControlada.ConfigurarTienda,
                $"Central: la tienda sube todo otra vez, con época nueva: {porQue}.");
            await AvisarAsync(db, sucursal, "epoca", "La tienda está subiendo todo otra vez al central",
                "Lo de esta PC no cuadraba con lo que ya tenía el central (¿se puso encima una copia vieja de la base, o se restauró el central?). "
                + "No se perdió nada: la tienda vuelve a mandar todo y el central guarda aparte lo que tenía. El aviso se quita solo al terminar.", ct);
            _avisoDeEpoca = true;
        }
        return Poner(ComoVaLaSubida.Subiendo, null, TimeSpan.Zero);
    }

    /// <summary>
    /// Si la base regresó en el tiempo sin cambiar de época, por qué; nada si no. Compara con lo confirmado fuera de la base
    /// (<see cref="ConfirmadoFueraDeLaBase"/>), y nunca sigue a ciegas: si ese archivo falta o no se entiende y la base ya lo había escrito
    /// (<see cref="LotesDeLaTienda.FueraEscrito"/>), alguien lo quitó y cuenta como regreso; si no se puede abrir, lanza y no se manda nada.
    /// Sin la marca, es la primera vez con esta versión y se crea desde la base. Si el archivo se quedó atrás (se cortó entre la base y él),
    /// se pone al día.
    /// </summary>
    private async Task<string?> RegresoAsync(PosDbContext db, EnlaceGuardado enlazada, CancellationToken ct)
    {
        if (await IdentidadDeLaInstalacion.EpocaAsync(db, ct) is not { } epoca)
            return null;
        var confirmado = await LotesDeLaTienda.ConfirmadoAsync(db, epoca, ct);
        if (fuera.Leer() is not { } leido)
        {
            // Falta porque esta corrida empezó la época y no lo pudo escribir: no es una copia vieja; se intenta otra vez.
            if (epoca != _epocaSinArchivo && await LotesDeLaTienda.FueraEscritoAsync(db, ct))
                return $"falta {ConfirmadoFueraDeLaBase.NombreDelArchivo} (o no se entiende) y esta base ya lo había escrito";
            await AnotarFueraAsync(db, enlazada, epoca, confirmado, ct);
        }
        else if (fuera.Regreso(epoca, confirmado) is { } porQue)
            return porQue;
        else if (leido.Epoca != epoca || confirmado > leido.Hasta)
            await AnotarFueraAsync(db, enlazada, epoca, confirmado, ct);
        else if (!_fueraEscritoVisto)
        {
            // Se cortó entre escribir el archivo y anotar la marca: se anota ahora.
            if (!await LotesDeLaTienda.FueraEscritoAsync(db, ct))
                await LotesDeLaTienda.AnotarFueraEscritoAsync(db, ct);
            _fueraEscritoVisto = true;
        }
        return await LotesDeLaTienda.RegresoAsync(db, ct) ? "lo confirmado pasa del último cambio que la base ha marcado" : null;
    }

    /// <summary>
    /// Anota lo confirmado fuera de la base y, después, la marca de que la base ya lo escribió; devuelve si se pudo. Si no, lo dice en el
    /// registro (una vez por error distinto, no en cada vuelta) y sigue: lo de la base ya quedó y el archivo se pone al día en la siguiente
    /// revisión. Con <see cref="FallasParaAvisar"/> seguidas (o ya, con <paramref name="avisarYa"/>), avisa en la caja.
    /// </summary>
    private async Task<bool> AnotarFueraAsync(PosDbContext db, EnlaceGuardado enlazada, Guid epoca, long hasta, CancellationToken ct,
        Guid? anterior = null, bool avisarYa = false)
    {
        try
        {
            fuera.Anotar(epoca, hasta, anterior);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _fallasAlAnotarFuera++;
            var error = $"{ex.GetType().Name}: {ex.Message}";
            if (error != _errorAlAnotarFuera)
                log.LogWarning(ex, "Subida al central: no se pudo escribir lo confirmado fuera de la base. La subida sigue, sin la protección contra "
                    + "una copia vieja de la base puesta a mano; no se vuelve a decir mientras falle igual.");
            else
                log.LogDebug("Subida al central: sigue sin poderse escribir lo confirmado fuera de la base ({Veces} seguidas).", _fallasAlAnotarFuera);
            _errorAlAnotarFuera = error;
            if ((avisarYa || _fallasAlAnotarFuera >= FallasParaAvisar) && !_avisoDeFuera)
            {
                await AvisarAsync(db, enlazada, "confirmado", "La tienda sube al central, pero con un problema en esta PC", NoSeEscribeConfirmado, ct);
                _avisoDeFuera = true;
            }
            return false;
        }
        if (_errorAlAnotarFuera is not null)
            log.LogInformation("Subida al central: ya se pudo escribir lo confirmado fuera de la base.");
        (_fallasAlAnotarFuera, _errorAlAnotarFuera, _epocaSinArchivo) = (0, null, null);
        if (_avisoDeFuera)
        {
            await QuitarAvisoAsync(db, "confirmado", ct);
            _avisoDeFuera = false;
        }
        if (!await LotesDeLaTienda.FueraEscritoAsync(db, ct))
            await LotesDeLaTienda.AnotarFueraEscritoAsync(db, ct);
        _fueraEscritoVisto = true;
        return true;
    }

    /// <summary>
    /// Nada por subir: la tarjeta dice «al día» y, si toca, se cuadra con el central antes que cualquier lote nuevo. Si el cuadre marcó
    /// algo para corregirlo (o pidió subir todo), lo que sigue lo dice él; si no, se espera lo de siempre.
    /// </summary>
    private async Task<TimeSpan> AlDiaAsync(PosDbContext db, EnlaceGuardado enlazada, IServiceProvider servicios, CancellationToken ct)
    {
        await AnotarPendienteAsync(db, false, ct);
        _pausa = PausaMinima;
        // Al día: si se estaba subiendo todo otra vez, ya terminó.
        if (_avisoDeEpoca != false)
        {
            await QuitarAvisoAsync(db, "epoca", ct);
            _avisoDeEpoca = false;
        }
        var espera = Poner(ComoVaLaSubida.AlDia, null, CadaCuanto);
        return await CuadrarSiTocaAsync(db, enlazada, servicios, ct) ?? espera;
    }

    /// <summary>
    /// Retira los avisos de enlazar o desenlazar que ya cumplieron su plazo (<see cref="ApiCentralDeLaTienda.AvisoDelEnlaceDura"/>), cada
    /// <see cref="CadaCuantoLosAvisosDelEnlace"/>. Si falla, solo lo dice en el registro: no es una falla de la subida.
    /// </summary>
    private async Task QuitarAvisosViejosDelEnlaceAsync(PosDbContext db, CancellationToken ct)
    {
        var ahora = reloj.GetUtcNow().UtcDateTime;
        if (ahora < _revisarAvisosDelEnlace)
            return;
        _revisarAvisosDelEnlace = ahora + CadaCuantoLosAvisosDelEnlace;
        try
        {
            if (await ApiCentralDeLaTienda.QuitarAvisosViejosDelEnlaceAsync(db, ahora, ct) > 0)
                await db.SaveChangesAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            log.LogWarning(ex, "Subida al central: no se pudieron quitar los avisos viejos de enlazar o desenlazar; se reintenta más tarde.");
            db.ChangeTracker.Clear();
        }
    }

    /// <summary>Quita un aviso de la subida (<see cref="Avisos"/> más <paramref name="clave"/>) de la sucursal de esta base, si lo hay.</summary>
    private async Task QuitarAvisoAsync(PosDbContext db, string clave, CancellationToken ct)
    {
        if ((await IdentidadDeLaInstalacion.SucursalAsync(db, ct) ?? enlace.LeerSinFallar().Enlace?.Sucursal) is not { } sucursal)
            return;
        if (await new RegistroAvisos(db).QuitarAsync(sucursal, ModulosDeAvisos.Central.Clave, Avisos + clave, ct: ct) > 0)
            await db.SaveChangesAsync(ct);
    }

    /// <summary>Anota (o quita) en la base desde cuándo hay algo por subir, solo cuando cambia: no escribe en cada vuelta.</summary>
    private async Task AnotarPendienteAsync(PosDbContext db, bool hay, CancellationToken ct)
    {
        if (_pendienteAnotado == hay)
            return;
        await LotesDeLaTienda.AnotarPendienteDesdeAsync(db, hay ? reloj.GetUtcNow().UtcDateTime : null, ct);
        _pendienteAnotado = hay;
    }

    /// <summary>
    /// Lo que contestó el central, sin dar por buena una respuesta que no es del contrato: «{}», un 200 vacío, HTML de otro servidor o un
    /// JSON cortado no borran nada (se toman como sin conexión, con pausas que crecen).
    /// </summary>
    private async Task<TimeSpan> AtenderAsync(PosDbContext db, EnlaceGuardado enlazada, LoteDeSubida lote, HttpResponseMessage respuesta, CancellationToken ct)
    {
        var codigo = (int)respuesta.StatusCode;
        if (respuesta.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            return await DetenerAsync(db, enlazada, EnlazarOtraVez, $"el central contestó {codigo}", ct);
        if (respuesta.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable)
        {
            var motivo = await MotivoAsync(respuesta, ct);
            return Poner(ComoVaLaSubida.Esperando, motivo ?? "El central pidió esperar.", CuantoEsperar(respuesta.Headers.RetryAfter));
        }
        var contesto = codigo is 200 or 202 or 400 or 409 or 413 or 422 ? await LeerRespuestaAsync(respuesta, ct) : null;
        if (contesto is null)
            return SinConexion($"El central contestó {codigo} sin una respuesta que se entienda: se reintenta solo.");

        var (resultado, hasta, motivoDelCentral, codigoDelCentral) = contesto.Value;
        switch (resultado)
        {
            case ResultadoDelLote.Aceptado or ResultadoDelLote.Repetido:
                // Aceptado o repetido con menos de lo que se mandó, o aceptado con más, no es del contrato: no se borra nada por eso.
                if (hasta < lote.Hasta || resultado == ResultadoDelLote.Aceptado && hasta > lote.Hasta)
                    return SinConexion($"El central contestó {codigo} con un «hasta» que no cuadra con lo que se le mandó: se reintenta solo.");
                switch (await LotesDeLaTienda.AlConfirmarAsync(db, lote.Epoca, hasta, ct))
                {
                    case LotesDeLaTienda.RegresoEnElTiempo:
                        return await SubirTodoOtraVezAsync(db, enlazada,
                            $"el central va en el cambio {hasta}, más de lo que esta base ha marcado (¿una copia vieja puesta a mano?)", ct);
                    case LotesDeLaTienda.OtraEpoca:
                        return TimeSpan.Zero;
                }
                // También fuera de la base (después de anotarlo en ella): una copia vieja puesta encima no regresa con esto. Si no se puede
                // escribir, la subida sigue (AnotarFueraAsync lo dice y, si sigue así, avisa).
                await AnotarFueraAsync(db, enlazada, lote.Epoca, await LotesDeLaTienda.ConfirmadoAsync(db, lote.Epoca, ct), ct);
                _pausa = PausaMinima;
                var ahora = reloj.GetUtcNow().UtcDateTime;
                await LotesDeLaTienda.AnotarSubidaAsync(db, ahora, ct);
                AlSubirParaElCuadre();
                // Los avisos de la subida se van con la primera aceptada; menos el de «subiendo todo otra vez» (hasta que termine) y el de
                // lo confirmado fuera de la base mientras no se pueda escribir.
                string[] seQuedan = _avisoDeFuera ? [Avisos + "epoca", Avisos + "confirmado"] : [Avisos + "epoca"];
                if (await new RegistroAvisos(db).QuitarAsync(await IdentidadDeLaInstalacion.SucursalAsync(db, ct) ?? enlazada.Sucursal,
                        ModulosDeAvisos.Central.Clave, Avisos, seQuedan, ct) > 0)
                    await db.SaveChangesAsync(ct);
                _estado = new EstadoDeLaSubida(ComoVaLaSubida.Subiendo, null, _estado.DesdeUtc, ahora);
                return TimeSpan.Zero;
            case ResultadoDelLote.Hueco when hasta >= lote.Desde:
                // El central contesta «hueco» solo cuando le falta algo antes de este lote: uno que no le falta no es del contrato.
                return SinConexion($"El central contestó {codigo} con un hueco que no cuadra con lo que se le mandó: se reintenta solo.");
            case ResultadoDelLote.Hueco:
                return await SubirTodoOtraVezAsync(db, enlazada, $"el central va en el cambio {hasta} y esta base ya le había confirmado hasta "
                    + $"{lote.Desde}: perdió algo que la tienda ya no tiene (¿se restauró el central?)", ct);
            case ResultadoDelLote.Cuarentena:
                return Poner(ComoVaLaSubida.Esperando, motivoDelCentral ?? "El central espera a actualizarse.", EnCuarentena);
            case ResultadoDelLote.Rechazado when codigoDelCentral == ContratoDeSubida.CodigoEpocaApartada:
                // La base regresó a una época que el central ya apartó (una copia vieja puesta encima): no hay nada que reintentar en ella.
                return await SubirTodoOtraVezAsync(db, enlazada,
                    $"el central ya apartó la época {lote.Epoca} de esta base (¿una copia vieja puesta a mano?)", ct);
            default:
                return await DetenerAsync(db, enlazada, NoAcepto, $"el central rechazó el lote ({codigo}): {motivoDelCentral}", ct);
        }
    }

    /// <summary>Lo que dice <c>Retry-After</c> (segundos o fecha), sin bajar de la pausa mínima ni pasar de una hora; sin él, un minuto.</summary>
    private TimeSpan CuantoEsperar(RetryConditionHeaderValue? retryAfter)
    {
        var espera = retryAfter switch
        {
            { Delta: { } delta } => delta,
            { Date: { } fecha } => fecha - reloj.GetUtcNow(),
            _ => TimeSpan.FromMinutes(1),
        };
        return espera < PausaMinima ? PausaMinima : espera > EsperaMaxima ? EsperaMaxima : espera;
    }

    /// <summary>Lo que el central dice de un lote, solo si trae lo que pide el contrato (el resultado, y el <c>hasta</c> si no es «rechazado»).</summary>
    private static async Task<(ResultadoDelLote Resultado, long Hasta, string? Motivo, string? Codigo)?> LeerRespuestaAsync(HttpResponseMessage respuesta, CancellationToken ct)
    {
        RespuestaLeida? leida;
        try
        {
            leida = await respuesta.Content.ReadFromJsonAsync<RespuestaLeida>(ContratoDeSubida.Json, ct);
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or NotSupportedException or InvalidOperationException)
        {
            return null;
        }
        if (leida is not { Resultado: { } resultado } || !Enum.IsDefined(resultado))
            return null;
        if (leida.Hasta is not { } hasta)
            return resultado is ResultadoDelLote.Rechazado or ResultadoDelLote.Cuarentena ? (resultado, 0, leida.Motivo, leida.Codigo) : null;
        return (resultado, hasta, leida.Motivo, leida.Codigo);
    }

    /// <summary>La respuesta del lote como llega, sin suponer nada: lo que falta queda vacío.</summary>
    private sealed record RespuestaLeida(ResultadoDelLote? Resultado, long? Hasta, string? Motivo, string? Codigo);

    /// <summary>
    /// Con algo por subir desde hace un día sin una subida aceptada (<see cref="Callada"/>; cuenta desde lo más nuevo entre la última subida,
    /// el enlace y desde cuándo hay algo por subir, así que un día cerrado no lo dispara con la primera venta del siguiente), el aviso de
    /// que la tienda no ha subido: la venta sigue, pero va un día sin respaldo fuera. Se quita solo con la siguiente subida aceptada.
    /// </summary>
    private async Task RevisarSiEstaCalladaAsync(PosDbContext db, EnlaceGuardado? enlazada, CancellationToken ct)
    {
        _calladaRevisada = true;
        // Con la bandeja apagada (Central:Bandeja en false, el modo de prueba) no se espera que suba nada.
        if (await LotesDeLaTienda.PendienteDesdeAsync(db, ct) is not { } pendiente)
            return;
        var desde = await LotesDeLaTienda.UltimaSubidaAsync(db, ct) ?? enlazada?.EnlazadaUtc ?? pendiente;
        var ahora = reloj.GetUtcNow().UtcDateTime;
        if (pendiente > desde)
            desde = pendiente;
        if (ahora - desde < Callada || prueba.Activo || (await BandejaDelCentral.EnLaBaseAsync(db, ct)).Count == 0
            || !await LotesDeLaTienda.HayQueSubirAsync(db, ct) && await BandejaDelCentral.SubidaCompletaAsync(db, ct) is not null)
            return;
        var titulo = $"La tienda lleva más de un día sin subir al central (desde el {HoraMexico.ALocal(desde):dd/MM HH:mm})";
        const string texto = "La venta sigue igual, pero lo de la tienda no tiene copia fuera. Revisa que haya internet y que NetBird esté conectado "
            + "en la caja principal; si sigue igual, avísale a quien lleva el sistema.";
        // Con el archivo del enlace que no se abre no se sabe cuál es: se avisa a la sucursal de la base.
        if (enlazada is not null)
            await AvisarAsync(db, enlazada, "callada", titulo, texto, ct);
        else if (await IdentidadDeLaInstalacion.SucursalAsync(db, ct) is { } sucursal)
            await AvisarAsync(db, sucursal, "callada", titulo, texto, ct);
    }

    /// <summary>
    /// Un aviso en el «!» de la caja, de la sucursal de esta base (la del enlace puede ser otra: una base de otra sucursal). Si mientras
    /// tanto se desenlazó (o se enlazó otra vez), ya no vale y no se pone.
    /// </summary>
    private async Task AvisarAsync(PosDbContext db, EnlaceGuardado enlazada, string clave, string titulo, string texto, CancellationToken ct)
    {
        if (enlace.LeerSinFallar().Enlace != enlazada)
            return;
        await AvisarAsync(db, await IdentidadDeLaInstalacion.SucursalAsync(db, ct) ?? enlazada.Sucursal, clave, titulo, texto, ct);
    }

    private static async Task AvisarAsync(PosDbContext db, Guid sucursal, string clave, string titulo, string texto, CancellationToken ct)
    {
        await new RegistroAvisos(db).PonerAsync(new AvisoNuevo(sucursal, ModulosDeAvisos.Central.Clave, Avisos + clave, NivelAviso.Atencion,
            titulo, texto), ct);
        await db.SaveChangesAsync(ct);
    }

    private static async Task<string?> MotivoAsync(HttpResponseMessage respuesta, CancellationToken ct)
    {
        try
        {
            return (await respuesta.Content.ReadFromJsonAsync<ErrorDelCentral>(ContratoDeSubida.Json, ct))?.Motivo;
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or NotSupportedException)
        {
            return null;
        }
    }

    private TimeSpan SinConexion(string motivo)
    {
        var espera = _pausa;
        _pausa = _pausa * 2 > PausaMaxima ? PausaMaxima : _pausa * 2;
        return Poner(ComoVaLaSubida.SinConexion, motivo, espera);
    }

    /// <summary>
    /// Se detiene: la tarjeta y el aviso dicen <paramref name="paraElDueno"/> (qué hacer, en palabras del dueño); el detalle técnico va solo al
    /// registro. Al reiniciar el servicio se reintenta solo (la detenida vive en memoria); «Reintentar» en la tarjeta, también.
    /// </summary>
    private async Task<TimeSpan> DetenerAsync(PosDbContext db, EnlaceGuardado enlazada, string paraElDueno, string detalle, CancellationToken ct)
    {
        log.LogWarning("Subida al central detenida: {Detalle}", detalle);
        await AvisarAsync(db, enlazada, "detenida", "La tienda dejó de subir al central", paraElDueno, ct);
        // Si se desenlazó con el lote en camino, ya no está detenida: sin enlace.
        if (enlace.LeerSinFallar().Enlace != enlazada)
            return Poner(ComoVaLaSubida.SinEnlace, null, TimeSpan.Zero);
        return Poner(ComoVaLaSubida.Detenida, paraElDueno, SinNadaQueHacer);
    }

    /// <summary>Pone el estado (la hora «desde» cambia solo si cambia el cómo) y devuelve <paramref name="espera"/>.</summary>
    private TimeSpan Poner(ComoVaLaSubida como, string? motivo, TimeSpan espera = default)
    {
        var antes = _estado;
        _estado = new EstadoDeLaSubida(como, motivo, antes.Como == como ? antes.DesdeUtc : reloj.GetUtcNow().UtcDateTime, antes.UltimaSubidaUtc);
        return espera;
    }
}
