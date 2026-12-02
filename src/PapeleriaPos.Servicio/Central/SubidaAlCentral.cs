using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using PapeleriaPos.Datos;
using PapeleriaPos.Datos.Central;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Avisos;
using PapeleriaPos.Nucleo.Central;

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
    /// lotes irían a otra parte) ni el proxy del sistema (saldrían de NetBird).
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
/// </summary>
public sealed class SubidaAlCentral(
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

    private static readonly TimeSpan PausaMinima = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan PausaMaxima = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan EsperaMaxima = TimeSpan.FromHours(1);

    private readonly SemaphoreSlim _despertar = new(0, 1);
    private TimeSpan _pausa = PausaMinima;
    /// <summary>Si ya se anotó en la base que hay algo por subir (<see cref="LotesDeLaTienda.PendienteDesde"/>): para no escribir en cada vuelta.</summary>
    private bool? _pendienteAnotado;
    private volatile EstadoDeLaSubida _estado = new(ComoVaLaSubida.SinEnlace, null, DateTime.UtcNow, null);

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
                espera = SinConexion("Algo falló al armar o mandar el lote; se reintenta solo.");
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

    /// <summary>Una vuelta: hace lo que toca y devuelve cuánto esperar para la siguiente (cero: seguir ya).</summary>
    internal async Task<TimeSpan> VueltaAsync(CancellationToken ct)
    {
        EnlaceGuardado? enlazada;
        try
        {
            enlazada = enlace.Leer();
        }
        catch (EnlaceQueNoSeLeyo)
        {
            // Pasajero: no es «sin enlace» (eso apagaría la bandeja). Se vuelve a intentar.
            return SinConexion("El enlace con el central de esta PC no se pudo abrir ahora: se reintenta solo.");
        }
        await using var alcance = alcances.CreateAsyncScope();
        var db = alcance.ServiceProvider.GetRequiredService<PosDbContext>();
        if (enlazada is null)
        {
            if (!enlace.Danado)
                return Poner(ComoVaLaSubida.SinEnlace, null, SinNadaQueHacer);
            if (_estado.Motivo != EnlaceDanado && await IdentidadDeLaInstalacion.SucursalAsync(db, ct) is { } deLaBase)
                await AvisarAsync(db, deLaBase, "enlace", "La tienda no puede subir al central", EnlaceDanado, ct);
            return Poner(ComoVaLaSubida.SinEnlace, EnlaceDanado, SinNadaQueHacer);
        }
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
        // Antes de mandar nada: si alguien puso encima una copia vieja de la base sin cambiar de época, sus cambios nuevos tomarían números
        // que el central ya tiene, y con su respuesta se borrarían marcas que nunca subieron. Lo de fuera de la base no regresa con la copia.
        if (que == BandejaDelCentral.QueSeEnvia.LoMarcado && await RegresoAsync(db, ct) is { } regreso)
        {
            log.LogWarning("Subida al central: la base regresó en el tiempo ({Regreso}; ¿una copia vieja puesta a mano?). No se borra nada y se sube "
                + "todo con época nueva.", regreso);
            return await SubirTodoOtraVezAsync(db, ct);
        }
        if (que == BandejaDelCentral.QueSeEnvia.SubirTodo)
        {
            log.LogWarning("Subida al central: se empieza una subida completa, con época nueva. El central aparta la réplica de antes. {PorQue}", porQue);
            await AnotarPendienteAsync(db, true, ct);
            var (epoca, hasta) = await BandejaDelCentral.EmpezarSubidaCompletaAsync(db, ct);
            log.LogInformation("Subida al central: la subida completa de la época {Epoca} marcó hasta el cambio {Hasta}.", epoca, hasta);
            return Poner(ComoVaLaSubida.Subiendo, null, TimeSpan.Zero);
        }

        // Lo común: nada nuevo. Una consulta barata, sin abrir una lectura para armar.
        if (!await LotesDeLaTienda.HayQueSubirAsync(db, ct))
            return await AlDiaAsync(db, ct);
        LoteDeSubida? armado;
        try
        {
            armado = await LotesDeLaTienda.ArmarAsync(db, ct: ct);
        }
        catch (LoteQueNoSeArma ex)
        {
            return await DetenerAsync(db, enlazada, NoSeArma, $"un lote no se pudo armar: {ex.Message}", ct);
        }
        if (armado is not { } lote)
            return await AlDiaAsync(db, ct);
        await AnotarPendienteAsync(db, true, ct);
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

    /// <summary>Olvida la subida completa (la siguiente vuelta empieza otra, con época nueva) y sigue ya; la tarjeta dice «subiendo».</summary>
    private async Task<TimeSpan> SubirTodoOtraVezAsync(PosDbContext db, CancellationToken ct)
    {
        await BandejaDelCentral.VolverASubirTodoAsync(db, ct);
        return Poner(ComoVaLaSubida.Subiendo, null, TimeSpan.Zero);
    }

    /// <summary>Si la base regresó en el tiempo sin cambiar de época, por qué; nada si no.</summary>
    private async Task<string?> RegresoAsync(PosDbContext db, CancellationToken ct)
    {
        if (await IdentidadDeLaInstalacion.EpocaAsync(db, ct) is not { } epoca)
            return null;
        if (fuera.Regreso(epoca, await LotesDeLaTienda.ConfirmadoAsync(db, epoca, ct)) is { } porQue)
            return porQue;
        return await LotesDeLaTienda.RegresoAsync(db, ct) ? "lo confirmado pasa del último cambio que la base ha marcado" : null;
    }

    private async Task<TimeSpan> AlDiaAsync(PosDbContext db, CancellationToken ct)
    {
        await AnotarPendienteAsync(db, false, ct);
        _pausa = PausaMinima;
        return Poner(ComoVaLaSubida.AlDia, null, CadaCuanto);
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

        var (resultado, hasta, motivoDelCentral) = contesto.Value;
        switch (resultado)
        {
            case ResultadoDelLote.Aceptado or ResultadoDelLote.Repetido or ResultadoDelLote.Hueco when resultado != ResultadoDelLote.Hueco
                || hasta >= lote.Desde:
                // Aceptado o repetido con menos de lo que se mandó no es del contrato: no se borra nada por eso.
                if (resultado != ResultadoDelLote.Hueco && hasta < lote.Hasta)
                    return SinConexion($"El central contestó {codigo} con menos de lo que se le mandó: se reintenta solo.");
                switch (await LotesDeLaTienda.AlConfirmarAsync(db, lote.Epoca, hasta, ct))
                {
                    case LotesDeLaTienda.RegresoEnElTiempo:
                        log.LogWarning("Subida al central: el central va en el cambio {Hasta}, más de lo que esta base ha marcado (¿una copia vieja puesta "
                            + "a mano?). No se borra nada y se sube todo con época nueva.", hasta);
                        return await SubirTodoOtraVezAsync(db, ct);
                    case LotesDeLaTienda.OtraEpoca:
                        return TimeSpan.Zero;
                }
                // También fuera de la base (después de anotarlo en ella): una copia vieja puesta encima no regresa con esto.
                fuera.Anotar(lote.Epoca, await LotesDeLaTienda.ConfirmadoAsync(db, lote.Epoca, ct));
                _pausa = PausaMinima;
                if (resultado != ResultadoDelLote.Hueco)
                {
                    var ahora = reloj.GetUtcNow().UtcDateTime;
                    await LotesDeLaTienda.AnotarSubidaAsync(db, ahora, ct);
                    if (await new RegistroAvisos(db).QuitarAsync(await IdentidadDeLaInstalacion.SucursalAsync(db, ct) ?? enlazada.Sucursal,
                            ModulosDeAvisos.Central.Clave, Avisos, ct: ct) > 0)
                        await db.SaveChangesAsync(ct);
                    _estado = new EstadoDeLaSubida(ComoVaLaSubida.Subiendo, null, _estado.DesdeUtc, ahora);
                }
                return TimeSpan.Zero;
            case ResultadoDelLote.Hueco:
                log.LogWarning("Subida al central: el central va en el cambio {Hasta} y esta base ya le había confirmado hasta {Desde}: "
                    + "perdió algo que la tienda ya no tiene (¿se restauró el central?). Se sube todo otra vez, con época nueva.", hasta, lote.Desde);
                return await SubirTodoOtraVezAsync(db, ct);
            case ResultadoDelLote.Cuarentena:
                return Poner(ComoVaLaSubida.Esperando, motivoDelCentral ?? "El central espera a actualizarse.", EnCuarentena);
            case ResultadoDelLote.Rechazado when motivoDelCentral == ReceptorDeLotes.DeUnaEpocaApartada:
                // La base regresó a una época que el central ya apartó (una copia vieja puesta encima): no hay nada que reintentar en ella.
                log.LogWarning("Subida al central: el central ya apartó la época {Epoca} de esta base (¿una copia vieja puesta a mano?). Se sube todo "
                    + "con época nueva.", lote.Epoca);
                return await SubirTodoOtraVezAsync(db, ct);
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
    private static async Task<(ResultadoDelLote Resultado, long Hasta, string? Motivo)?> LeerRespuestaAsync(HttpResponseMessage respuesta, CancellationToken ct)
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
            return resultado is ResultadoDelLote.Rechazado or ResultadoDelLote.Cuarentena ? (resultado, 0, leida.Motivo) : null;
        return (resultado, hasta, leida.Motivo);
    }

    /// <summary>La respuesta del lote como llega, sin suponer nada: lo que falta queda vacío.</summary>
    private sealed record RespuestaLeida(ResultadoDelLote? Resultado, long? Hasta, string? Motivo);

    /// <summary>
    /// Con algo por subir desde hace un día sin una subida aceptada (<see cref="Callada"/>; cuenta desde lo más nuevo entre la última subida,
    /// el enlace y desde cuándo hay algo por subir, así que un día cerrado no lo dispara con la primera venta del siguiente), el aviso de
    /// que la tienda no ha subido: la venta sigue, pero va un día sin respaldo fuera. Se quita solo con la siguiente subida aceptada.
    /// </summary>
    private async Task RevisarSiEstaCalladaAsync(PosDbContext db, EnlaceGuardado enlazada, CancellationToken ct)
    {
        var desde = await LotesDeLaTienda.UltimaSubidaAsync(db, ct) ?? enlazada.EnlazadaUtc;
        var ahora = reloj.GetUtcNow().UtcDateTime;
        // Con la bandeja apagada (Central:Bandeja en false, el modo de prueba) no se espera que suba nada.
        if (await LotesDeLaTienda.PendienteDesdeAsync(db, ct) is not { } pendiente)
            return;
        if (pendiente > desde)
            desde = pendiente;
        if (ahora - desde < Callada || prueba.Activo || (await BandejaDelCentral.EnLaBaseAsync(db, ct)).Count == 0
            || !await LotesDeLaTienda.HayQueSubirAsync(db, ct) && await BandejaDelCentral.SubidaCompletaAsync(db, ct) is not null)
            return;
        await AvisarAsync(db, enlazada, "callada", $"La tienda lleva más de un día sin subir al central (desde el {HoraMexico.ALocal(desde):dd/MM HH:mm})",
            "La venta sigue igual, pero lo de la tienda no tiene copia fuera. Revisa que haya internet y que NetBird esté conectado en la caja principal; "
            + "si sigue igual, avísale a quien lleva el sistema.", ct);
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
