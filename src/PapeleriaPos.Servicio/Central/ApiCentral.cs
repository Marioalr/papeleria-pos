using System.Globalization;
using System.Text.Json;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using PapeleriaPos.Datos.Central;
using PapeleriaPos.Nucleo.Central;

namespace PapeleriaPos.Servicio.Central;

/// <summary>
/// Las rutas del central para las tiendas (docs/propuestas/central-subida-y-cuadre.md, «El contrato de la subida»): el enlace, con el
/// código de un solo uso, y los lotes, con la llave de su sucursal. No hay confianza local: la llave se pide también desde la misma
/// máquina. Cada una con su tope por minuto y su límite de tamaño.
/// <para>
/// Y el cuadre (docs/propuestas/central-cuadre.md, «El contrato»): el resumen de la base de una tienda, con la misma llave, su tope
/// por hora y por sucursal (<see cref="TopeDeCuadres"/>) y su propio límite de tamaño.
/// </para>
/// </summary>
public static class ApiCentral
{
    private const string PoliticaDelEnlace = "central-enlace";

    /// <summary>Las peticiones sin una llave que sirva que se aceptan por minuto de una misma dirección; con más, 429.</summary>
    public const int FallidosPorMinuto = 20;

    /// <summary>
    /// Los topes por minuto (configurables para las pruebas: «Central:LotesPorMinuto», «Central:EnlacesPorMinuto» y
    /// «Central:FallidosPorMinuto») y el del cuadre, que va por hora y por sucursal («Central:CuadresPorHora»).
    /// </summary>
    public static void AgregarLimites(IServiceCollection servicios, IConfiguration configuracion)
    {
        var lotes = configuracion.GetValue("Central:LotesPorMinuto", ContratoDeSubida.LotesPorMinuto);
        var enlaces = configuracion.GetValue("Central:EnlacesPorMinuto", ContratoDeSubida.EnlacesPorMinuto);
        var fallidos = configuracion.GetValue("Central:FallidosPorMinuto", FallidosPorMinuto);
        var cuadres = configuracion.GetValue("Central:CuadresPorHora", ContratoDelCuadre.PorHora);
        if (lotes < 1)
            throw new InvalidOperationException("«Central:LotesPorMinuto» tiene que ser 1 o más.");
        // Con cero o menos nadie podría cuadrar nunca, y se le diría «demasiados»: mejor no arrancar.
        if (cuadres < 1)
            throw new InvalidOperationException("«Central:CuadresPorHora» tiene que ser 1 o más.");
        // Las llaves que no sirven, por dirección: el tope por llave no alcanza a quien prueba una distinta cada vez.
        servicios.AddSingleton(new LlavesQueNoSirven(PartitionedRateLimiter.Create<string, string>(
            direccion => RateLimitPartition.GetFixedWindowLimiter(direccion, _ => Ventana(fallidos)))));
        // Los lotes, por sucursal: se cuenta con la sucursal de la llave, ya revisada.
        servicios.AddSingleton(p => new TopeDeLotes(lotes, p.GetRequiredService<TimeProvider>()));
        // El cuadre, por sucursal: se cuenta con la sucursal de la llave, ya revisada. Unos cuantos al día bastan, así que va por hora.
        servicios.AddSingleton(p => new TopeDeCuadres(cuadres, p.GetRequiredService<TimeProvider>()));
        servicios.AddRateLimiter(o =>
        {
            o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            o.OnRejected = async (contexto, ct) =>
            {
                contexto.HttpContext.Response.Headers.RetryAfter = "60";
                await contexto.HttpContext.Response.WriteAsJsonAsync(
                    new ErrorDelCentral("Demasiadas peticiones en un minuto: se vuelve a intentar después."), ContratoDeSubida.Json, ct);
            };
            // Por dirección: el enlace todavía no tiene llave.
            o.AddPolicy(PoliticaDelEnlace, contexto => RateLimitPartition.GetFixedWindowLimiter(
                contexto.Connection.RemoteIpAddress?.ToString() ?? "", _ => Ventana(enlaces)));
        });
    }

    private static FixedWindowRateLimiterOptions Ventana(int porMinuto) =>
        new() { PermitLimit = porMinuto, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 };

    public static void Mapear(WebApplication app)
    {
        app.MapPost(ContratoDeSubida.RutaDelEnlace, async (HttpContext contexto, EnlaceDeSucursales enlace) =>
        {
            PedidoDeEnlace? pedido;
            try
            {
                var cuerpo = await LeerAsync(contexto.Request, ContratoDeSubida.BytesDelEnlaceMaximos, contexto.RequestAborted);
                if (cuerpo is null)
                    return Error(StatusCodes.Status413PayloadTooLarge, "El pedido de enlace es demasiado grande.");
                pedido = JsonSerializer.Deserialize<PedidoDeEnlace>(cuerpo, ContratoDeSubida.Json);
            }
            catch (JsonException)
            {
                pedido = null;
            }
            if (pedido is null || pedido.Codigo is null)
                return Error(StatusCodes.Status400BadRequest, "El pedido de enlace no se lee: van el protocolo, el código, la sucursal y su nombre.");
            if (pedido.Protocolo != ContratoDeSubida.Protocolo)
                return Error(StatusCodes.Status400BadRequest,
                    $"El protocolo {pedido.Protocolo} no es el del central ({ContratoDeSubida.Protocolo}): se actualiza primero el central.");
            return await enlace.EnlazarAsync(pedido.Codigo, pedido.Sucursal, pedido.Nombre, contexto.RequestAborted) switch
            {
                ResultadoDelEnlace.Enlazada enlazada => Results.Json(new RespuestaDeEnlace(enlazada.Sucursal, enlazada.Llave), ContratoDeSubida.Json),
                ResultadoDelEnlace.CodigoQueNoSirve no => Error(StatusCodes.Status401Unauthorized, no.Motivo),
                ResultadoDelEnlace.YaEnlazada ya => Error(StatusCodes.Status409Conflict, ya.Motivo),
                ResultadoDelEnlace.Invalido invalido => Error(StatusCodes.Status400BadRequest, invalido.Motivo),
                var otro => throw new InvalidOperationException($"Resultado del enlace sin respuesta: {otro}"),
            };
        }).RequireRateLimiting(PoliticaDelEnlace);

        app.MapPost(ContratoDeSubida.RutaDeLotes, async (HttpContext contexto, EnlaceDeSucursales enlace, ReceptorDeLotes receptor,
            LlavesQueNoSirven fallidas, TopeDeLotes tope) =>
        {
            // Quien no trae una llave que sirva tiene su tope por dirección. Con llave, el tope es de la sucursal: se cuenta aquí,
            // antes de leer nada más.
            var (sucursal, sinLlave) = await ConLlaveAsync(contexto, enlace, fallidas);
            if (sinLlave is not null)
                return sinLlave;
            if (tope.Contar(sucursal) is { } falta)
            {
                contexto.Response.Headers.RetryAfter = Math.Max(60, (int)Math.Ceiling(falta.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
                return Error(StatusCodes.Status429TooManyRequests, "Demasiadas peticiones en un minuto: se vuelve a intentar después.");
            }
            // De cada sucursal, un lote a la vez desde antes de leer el cuerpo: la tienda manda uno y espera. Otro a la par no ocupa memoria.
            var enCurso = fallidas.EnCurso.GetOrAdd(sucursal, _ => new SemaphoreSlim(1, 1));
            if (!await enCurso.WaitAsync(0))
            {
                contexto.Response.Headers.RetryAfter = "5";
                return Error(StatusCodes.Status429TooManyRequests, "Ya hay un lote de esta sucursal a medias: se manda el siguiente al terminar.");
            }
            RecepcionDelLote recepcion;
            try
            {
                if (!string.Equals(contexto.Request.Headers.ContentEncoding.ToString().Trim(), ContratoDeSubida.Compresion, StringComparison.OrdinalIgnoreCase))
                    return Results.Json(new RespuestaDelLote(ResultadoDelLote.Rechazado, 0, "El lote va comprimido con gzip («Content-Encoding: gzip»)."),
                        ContratoDeSubida.Json, statusCode: StatusCodes.Status400BadRequest);
                var cuerpo = await LeerAsync(contexto.Request, ContratoDeSubida.BytesComprimidosMaximos, contexto.RequestAborted);
                if (cuerpo is null)
                    return Results.Json(new RespuestaDelLote(ResultadoDelLote.Rechazado, 0,
                            $"El lote comprimido pasa de {ContratoDeSubida.BytesComprimidosMaximos / 1024 / 1024} MB: se manda en lotes más chicos."),
                        ContratoDeSubida.Json, statusCode: StatusCodes.Status413PayloadTooLarge);
                recepcion = await receptor.RecibirAsync(sucursal, cuerpo, contexto.RequestAborted);
            }
            finally
            {
                enCurso.Release();
            }
            if (recepcion.ReintentarEn is { } despues)
                contexto.Response.Headers.RetryAfter = ((int)despues.TotalSeconds).ToString(CultureInfo.InvariantCulture);
            return recepcion.Respuesta switch
            {
                RespuestaDelLote respuesta => Results.Json(respuesta, ContratoDeSubida.Json, statusCode: recepcion.Http),
                ErrorDelCentral error => Results.Json(error, ContratoDeSubida.Json, statusCode: recepcion.Http),
                var otra => throw new InvalidOperationException($"Respuesta sin forma: {otra}"),
            };
        });

        app.MapPost(ContratoDelCuadre.Ruta, async (HttpContext contexto, EnlaceDeSucursales enlace, CuadreDelCentral cuadre,
            LlavesQueNoSirven fallidas, TopeDeCuadres tope) =>
        {
            // Quien no trae una llave que sirva tiene su tope por dirección. Con llave, el tope es de la sucursal: se cuenta aquí,
            // antes de leer nada más.
            var (sucursal, sinLlave) = await ConLlaveAsync(contexto, enlace, fallidas);
            if (sinLlave is not null)
                return sinLlave;
            if (tope.Contar(sucursal) is { } falta)
            {
                contexto.Response.Headers.RetryAfter = Math.Max(60, (int)Math.Ceiling(falta.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
                return Error(StatusCodes.Status429TooManyRequests, "Demasiados cuadres de esta sucursal en una hora: se vuelve a intentar después.");
            }
            // De cada sucursal, un cuadre a la vez desde antes de leer el cuerpo: otro a la par no ocupa memoria ni hace cola. El pase
            // es del cuadre, no el de los lotes: un lote no recibe «ya hay un lote a medias» por culpa de un cuadre.
            using var pase = cuadre.TomarElPase(sucursal);
            if (pase is null)
                return DelCuadre(contexto, CuadreDelCentral.ConOtroEnCurso);
            if (!string.Equals(contexto.Request.Headers.ContentEncoding.ToString().Trim(), ContratoDeSubida.Compresion, StringComparison.OrdinalIgnoreCase))
                return Error(StatusCodes.Status400BadRequest, "El resumen va comprimido con gzip («Content-Encoding: gzip»).");
            // El resumen es chico: su límite es mucho menor que el de un lote, y se corta al leer. Al descomprimirlo se revisa el otro.
            var cuerpo = await LeerAsync(contexto.Request, ContratoDelCuadre.BytesComprimidosMaximos, contexto.RequestAborted);
            if (cuerpo is null)
                return Error(StatusCodes.Status413PayloadTooLarge, $"El resumen comprimido pasa de {ContratoDelCuadre.BytesComprimidosMaximos / 1024} KB.");
            return DelCuadre(contexto, await cuadre.RecibirAsync(pase, cuerpo, contexto.RequestAborted));
        });
    }

    /// <summary>Lo que decidió el cuadre, como respuesta: su código, cuándo reintentar y el cuerpo con los nombres de su contrato.</summary>
    private static IResult DelCuadre(HttpContext contexto, RecepcionDelCuadre recepcion)
    {
        if (recepcion.ReintentarEn is { } despues)
            contexto.Response.Headers.RetryAfter = ((int)despues.TotalSeconds).ToString(CultureInfo.InvariantCulture);
        return recepcion.Respuesta switch
        {
            RespuestaDelCuadre respuesta => Results.Json(respuesta, ContratoDelCuadre.Json, statusCode: recepcion.Http),
            ErrorDelCentral error => Results.Json(error, ContratoDeSubida.Json, statusCode: recepcion.Http),
            var otra => throw new InvalidOperationException($"Respuesta sin forma: {otra}"),
        };
    }

    /// <summary>
    /// La sucursal de la llave de la petición; o, si no trae una que sirva, lo que se contesta: 401, o 429 cuando desde esa dirección
    /// ya llegaron demasiadas sin llave.
    /// </summary>
    private static async Task<(Guid Sucursal, IResult? SinLlave)> ConLlaveAsync(HttpContext contexto, EnlaceDeSucursales enlace,
        LlavesQueNoSirven fallidas)
    {
        var direccion = contexto.Connection.RemoteIpAddress?.ToString() ?? "";
        if (fallidas.Limitador.GetStatistics(direccion) is { CurrentAvailablePermits: 0 })
            return (default, Demasiadas(contexto));
        if (await SucursalDeLaPeticionAsync(contexto, enlace) is { } sucursal)
            return (sucursal, null);
        using var intento = fallidas.Limitador.AttemptAcquire(direccion);
        return (default, intento.IsAcquired
            ? Error(StatusCodes.Status401Unauthorized,
                $"Falta la llave de la sucursal («Authorization: {ContratoDeSubida.EsquemaDeLaLlave} …») o no es la de ninguna.")
            : Demasiadas(contexto));
    }

    /// <summary>La sucursal de la llave que trae la petición, o nada. Da igual de dónde venga: también desde la misma máquina se pide.</summary>
    private static async Task<Guid?> SucursalDeLaPeticionAsync(HttpContext contexto, EnlaceDeSucursales enlace)
    {
        var encabezado = contexto.Request.Headers.Authorization.ToString();
        var prefijo = ContratoDeSubida.EsquemaDeLaLlave + " ";
        if (!encabezado.StartsWith(prefijo, StringComparison.OrdinalIgnoreCase))
            return null;
        return await enlace.SucursalDeLaLlaveAsync(encabezado[prefijo.Length..].Trim(), contexto.RequestAborted);
    }

    /// <summary>El cuerpo completo, o nada si pasa de <paramref name="maximo"/> (sin leer más de eso).</summary>
    private static async Task<byte[]?> LeerAsync(HttpRequest peticion, int maximo, CancellationToken ct)
    {
        if (peticion.ContentLength > maximo)
            return null;
        using var destino = new MemoryStream();
        var bufer = new byte[81920];
        int leidos;
        while ((leidos = await peticion.Body.ReadAsync(bufer, ct)) > 0)
        {
            if (destino.Length + leidos > maximo)
                return null;
            destino.Write(bufer, 0, leidos);
        }
        return destino.ToArray();
    }

    private static IResult Error(int http, string motivo) => Results.Json(new ErrorDelCentral(motivo), ContratoDeSubida.Json, statusCode: http);

    private static IResult Demasiadas(HttpContext contexto)
    {
        contexto.Response.Headers.RetryAfter = "60";
        return Error(StatusCodes.Status429TooManyRequests, "Demasiadas peticiones sin una llave que sirva desde esta dirección: se vuelve a intentar después.");
    }
}

/// <summary>El tope de peticiones sin una llave que sirva, por dirección; y qué sucursales tienen un lote a medias.</summary>
public sealed class LlavesQueNoSirven(PartitionedRateLimiter<string> limitador)
{
    public PartitionedRateLimiter<string> Limitador { get; } = limitador;

    /// <summary>Un lote a la vez por sucursal, desde antes de leer su cuerpo.</summary>
    public System.Collections.Concurrent.ConcurrentDictionary<Guid, SemaphoreSlim> EnCurso { get; } = new();
}

/// <summary>
/// El tope de lotes de cada sucursal en un minuto (<see cref="ContratoDeSubida.LotesPorMinuto"/>). Se cuenta con la sucursal de la
/// llave, después de revisarla: cada sucursal tiene una sola cuenta. El minuto empieza con el primero que se cuenta y al terminar
/// empieza otro.
/// </summary>
public sealed class TopeDeLotes(int porMinuto, TimeProvider reloj)
{
    private static readonly TimeSpan Ventana = TimeSpan.FromMinutes(1);
    private readonly Dictionary<Guid, (DateTimeOffset Desde, int Van)> _cuentas = [];

    /// <summary>
    /// Cuenta un lote de la sucursal. Nulo si cabe; si ya no cabe, cuánto falta para que vuelva a haber sitio (y ese no se cuenta).
    /// </summary>
    public TimeSpan? Contar(Guid sucursal)
    {
        var ahora = reloj.GetUtcNow();
        lock (_cuentas)
        {
            if (!_cuentas.TryGetValue(sucursal, out var cuenta) || ahora < cuenta.Desde || ahora - cuenta.Desde >= Ventana)
                cuenta = (ahora, 0);
            if (cuenta.Van >= porMinuto)
                return cuenta.Desde + Ventana - ahora;
            _cuentas[sucursal] = (cuenta.Desde, cuenta.Van + 1);
            return null;
        }
    }
}

/// <summary>
/// El tope de cuadres de cada sucursal en una hora (<see cref="ContratoDelCuadre.PorHora"/>). Se cuenta con la sucursal de la llave,
/// después de revisarla: cada sucursal tiene una sola cuenta. La hora empieza con el primero que se cuenta y al terminar empieza
/// otra.
/// </summary>
public sealed class TopeDeCuadres(int porHora, TimeProvider reloj)
{
    private static readonly TimeSpan Ventana = TimeSpan.FromHours(1);
    private readonly Dictionary<Guid, (DateTimeOffset Desde, int Van)> _cuentas = [];

    /// <summary>
    /// Cuenta un cuadre de la sucursal. Nulo si cabe; si ya no cabe, cuánto falta para que vuelva a haber sitio (y ese no se
    /// cuenta).
    /// </summary>
    public TimeSpan? Contar(Guid sucursal)
    {
        var ahora = reloj.GetUtcNow();
        lock (_cuentas)
        {
            // Un reloj que se atrasó empieza otra hora: nadie se queda esperando de más.
            if (!_cuentas.TryGetValue(sucursal, out var cuenta) || ahora < cuenta.Desde || ahora - cuenta.Desde >= Ventana)
                cuenta = (ahora, 0);
            if (cuenta.Van >= porHora)
                return cuenta.Desde + Ventana - ahora;
            _cuentas[sucursal] = (cuenta.Desde, cuenta.Van + 1);
            return null;
        }
    }
}
