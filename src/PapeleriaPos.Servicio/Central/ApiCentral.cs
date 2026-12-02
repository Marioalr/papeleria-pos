using System.Globalization;
using System.Security.Cryptography;
using System.Text;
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
/// </summary>
public static class ApiCentral
{
    private const string PoliticaDeLotes = "central-lotes";
    private const string PoliticaDelEnlace = "central-enlace";

    /// <summary>Las peticiones sin una llave que sirva que se aceptan por minuto de una misma dirección; con más, 429.</summary>
    public const int FallidosPorMinuto = 20;

    /// <summary>
    /// Los topes por minuto (configurables para las pruebas: «Central:LotesPorMinuto», «Central:EnlacesPorMinuto» y
    /// «Central:FallidosPorMinuto»).
    /// </summary>
    public static void AgregarLimites(IServiceCollection servicios, IConfiguration configuracion)
    {
        var lotes = configuracion.GetValue("Central:LotesPorMinuto", ContratoDeSubida.LotesPorMinuto);
        var enlaces = configuracion.GetValue("Central:EnlacesPorMinuto", ContratoDeSubida.EnlacesPorMinuto);
        var fallidos = configuracion.GetValue("Central:FallidosPorMinuto", FallidosPorMinuto);
        // Las llaves que no sirven, por dirección: el tope por llave no alcanza a quien prueba una distinta cada vez.
        servicios.AddSingleton(new LlavesQueNoSirven(PartitionedRateLimiter.Create<string, string>(
            direccion => RateLimitPartition.GetFixedWindowLimiter(direccion, _ => Ventana(fallidos)))));
        servicios.AddRateLimiter(o =>
        {
            o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            o.OnRejected = async (contexto, ct) =>
            {
                contexto.HttpContext.Response.Headers.RetryAfter = "60";
                await contexto.HttpContext.Response.WriteAsJsonAsync(
                    new ErrorDelCentral("Demasiadas peticiones en un minuto: se vuelve a intentar después."), ContratoDeSubida.Json, ct);
            };
            // Por llave (su huella, sin buscarla en la base): cada sucursal tiene su tope.
            o.AddPolicy(PoliticaDeLotes, contexto => RateLimitPartition.GetFixedWindowLimiter(
                Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(contexto.Request.Headers.Authorization.ToString()))),
                _ => Ventana(lotes)));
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
            LlavesQueNoSirven fallidas) =>
        {
            var direccion = contexto.Connection.RemoteIpAddress?.ToString() ?? "";
            if (fallidas.Limitador.GetStatistics(direccion) is { CurrentAvailablePermits: 0 })
                return Demasiadas(contexto);
            if (await SucursalDeLaPeticionAsync(contexto, enlace) is not { } sucursal)
            {
                using var intento = fallidas.Limitador.AttemptAcquire(direccion);
                return intento.IsAcquired
                    ? Error(StatusCodes.Status401Unauthorized,
                        $"Falta la llave de la sucursal («Authorization: {ContratoDeSubida.EsquemaDeLaLlave} …») o no es la de ninguna.")
                    : Demasiadas(contexto);
            }
            // De cada llave, un lote a la vez desde antes de leer el cuerpo: la tienda manda uno y espera. Otro a la par no ocupa memoria.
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
        }).RequireRateLimiting(PoliticaDeLotes);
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
