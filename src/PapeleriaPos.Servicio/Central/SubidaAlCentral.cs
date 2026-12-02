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

    private static readonly SocketsHttpHandler Compartido = new() { PooledConnectionLifetime = TimeSpan.FromMinutes(5) };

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
    IServiceScopeFactory alcances, EnlaceConElCentral enlace, CanalAlCentral canal, ModoPrueba prueba, RestauracionDeRespaldos restauracion,
    TimeProvider reloj, ILogger<SubidaAlCentral> log) : BackgroundService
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

    private static readonly TimeSpan PausaMinima = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan PausaMaxima = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan EsperaMaxima = TimeSpan.FromHours(1);

    private readonly SemaphoreSlim _despertar = new(0, 1);
    private TimeSpan _pausa = PausaMinima;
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
        if (enlace.Leer() is not { } enlazada)
            return Poner(ComoVaLaSubida.SinEnlace, null, SinNadaQueHacer);
        await using var alcance = alcances.CreateAsyncScope();
        var db = alcance.ServiceProvider.GetRequiredService<PosDbContext>();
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
        // Alguien puso encima una copia vieja de la base sin cambiar de época: sus cambios nuevos tomarían números que el central ya tiene.
        if (que == BandejaDelCentral.QueSeEnvia.LoMarcado && await LotesDeLaTienda.RegresoAsync(db, ct))
        {
            log.LogWarning("Subida al central: lo confirmado pasa del último cambio de esta base (¿una copia vieja puesta a mano?). Se sube todo con época nueva.");
            await BandejaDelCentral.VolverASubirTodoAsync(db, ct);
            return TimeSpan.Zero;
        }
        if (que == BandejaDelCentral.QueSeEnvia.SubirTodo)
        {
            log.LogWarning("Subida al central: se empieza una subida completa, con época nueva. El central aparta la réplica de antes. {PorQue}", porQue);
            var (epoca, hasta) = await BandejaDelCentral.EmpezarSubidaCompletaAsync(db, ct);
            log.LogInformation("Subida al central: la subida completa de la época {Epoca} marcó hasta el cambio {Hasta}.", epoca, hasta);
            return Poner(ComoVaLaSubida.Subiendo, null, TimeSpan.Zero);
        }

        if (await LotesDeLaTienda.ArmarAsync(db, ct: ct) is not { } lote)
            return Poner(ComoVaLaSubida.AlDia, null, CadaCuanto);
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

    private async Task<TimeSpan> AtenderAsync(PosDbContext db, EnlaceGuardado enlazada, LoteDeSubida lote, HttpResponseMessage respuesta, CancellationToken ct)
    {
        _pausa = PausaMinima;
        var codigo = (int)respuesta.StatusCode;
        if (respuesta.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            return await DetenerAsync(db, enlazada, EnlazarOtraVez, $"el central contestó {codigo}", ct);
        if (respuesta.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable)
        {
            var espera = respuesta.Headers.RetryAfter?.Delta ?? TimeSpan.FromMinutes(1);
            var motivo = await MotivoAsync(respuesta, ct);
            return Poner(ComoVaLaSubida.Esperando, motivo ?? "El central pidió esperar.", espera > EsperaMaxima ? EsperaMaxima : espera);
        }
        RespuestaDelLote? contesto = null;
        if (codigo is 200 or 202 or 400 or 409 or 413 or 422)
        {
            try
            {
                contesto = await respuesta.Content.ReadFromJsonAsync<RespuestaDelLote>(ContratoDeSubida.Json, ct);
            }
            catch (System.Text.Json.JsonException)
            {
                contesto = null;
            }
        }
        if (contesto is null)
            return SinConexion($"El central contestó {codigo} sin una respuesta que se entienda: se reintenta solo.");

        switch (contesto.Resultado)
        {
            case ResultadoDelLote.Aceptado or ResultadoDelLote.Repetido or ResultadoDelLote.Hueco when contesto.Resultado != ResultadoDelLote.Hueco
                || contesto.Hasta >= lote.Desde:
                if (await LotesDeLaTienda.AlConfirmarAsync(db, lote.Epoca, contesto.Hasta, ct) == LotesDeLaTienda.RegresoEnElTiempo)
                {
                    log.LogWarning("Subida al central: el central va en el cambio {Hasta}, más de lo que esta base ha marcado (¿una copia vieja puesta "
                        + "a mano?). No se borra nada y se sube todo con época nueva.", contesto.Hasta);
                    await BandejaDelCentral.VolverASubirTodoAsync(db, ct);
                    return TimeSpan.Zero;
                }
                if (contesto.Resultado != ResultadoDelLote.Hueco)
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
                    + "perdió algo que la tienda ya no tiene (¿se restauró el central?). Se sube todo otra vez, con época nueva.", contesto.Hasta, lote.Desde);
                await BandejaDelCentral.VolverASubirTodoAsync(db, ct);
                return TimeSpan.Zero;
            case ResultadoDelLote.Cuarentena:
                return Poner(ComoVaLaSubida.Esperando, contesto.Motivo ?? "El central espera a actualizarse.", EnCuarentena);
            default:
                return await DetenerAsync(db, enlazada, NoAcepto, $"el central rechazó el lote ({codigo}): {contesto.Motivo}", ct);
        }
    }

    /// <summary>
    /// Con algo por subir y sin una subida aceptada en un día (<see cref="Callada"/>; desde el enlace si nunca ha subido), el aviso de que la
    /// tienda no ha subido: la venta sigue, pero va un día sin respaldo fuera. Se quita solo con la siguiente subida aceptada.
    /// </summary>
    private async Task RevisarSiEstaCalladaAsync(PosDbContext db, EnlaceGuardado enlazada, CancellationToken ct)
    {
        var desde = await LotesDeLaTienda.UltimaSubidaAsync(db, ct) ?? enlazada.EnlazadaUtc;
        var ahora = reloj.GetUtcNow().UtcDateTime;
        // Con la bandeja apagada (Central:Bandeja en false, el modo de prueba) no se espera que suba nada.
        if (ahora - desde < Callada || prueba.Activo || (await BandejaDelCentral.EnLaBaseAsync(db, ct)).Count == 0
            || !await LotesDeLaTienda.HayQueSubirAsync(db, ct) && await BandejaDelCentral.SubidaCompletaAsync(db, ct) is not null)
            return;
        await AvisarAsync(db, enlazada, "callada", $"La tienda lleva más de un día sin subir al central (desde el {HoraMexico.ALocal(desde):dd/MM HH:mm})",
            "La venta sigue igual, pero lo de la tienda no tiene copia fuera. Revisa que haya internet y que NetBird esté conectado en la caja principal; "
            + "si sigue igual, avísale a quien lleva el sistema.", ct);
    }

    /// <summary>Un aviso en el «!» de la caja, de la sucursal de esta base (la del enlace puede ser otra: una base de otra sucursal).</summary>
    private async Task AvisarAsync(PosDbContext db, EnlaceGuardado enlazada, string clave, string titulo, string texto, CancellationToken ct)
    {
        var sucursal = await IdentidadDeLaInstalacion.SucursalAsync(db, ct) ?? enlazada.Sucursal;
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
