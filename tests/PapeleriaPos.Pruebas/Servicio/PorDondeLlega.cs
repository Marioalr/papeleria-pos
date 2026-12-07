using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using PapeleriaPos.Interfaz;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// Por dónde llega una petición en las pruebas del servidor en memoria (auditoría 2, 2G): por TLS desde otra PC de la red, por el HTTP de
/// la red, o desde esta misma PC por <c>localhost</c>. El servidor en memoria no tiene dirección: un filtro de arranque pone la que dice
/// el encabezado <see cref="Encabezado"/>, y el esquema de la dirección base dice si es TLS (<c>Request.IsHttps</c>). Lo de Kestrel de
/// verdad (el saludo, el certificado) lo prueban <see cref="PuertoCifradoTests"/> e <see cref="IdentidadDosTests"/>.
/// </summary>
internal static class PorDondeLlega
{
    public const string Encabezado = "X-Ip-De-Prueba";

    /// <summary>Otra PC de la red de la tienda.</summary>
    public const string OtraPc = "192.168.1.50";

    private sealed class DesdeLaIp : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> siguiente) => app =>
        {
            app.Use((contexto, resto) =>
            {
                if (contexto.Request.Headers.TryGetValue(Encabezado, out var ip))
                    contexto.Connection.RemoteIpAddress = IPAddress.Parse(ip.ToString());
                return resto(contexto);
            });
            siguiente(app);
        };
    }

    /// <summary>El filtro que pone la dirección, para un servidor que arma la prueba (el que se reinicia al restaurar un respaldo).</summary>
    public static void PonerDirecciones(this IServiceCollection servicios) => servicios.AddSingleton<IStartupFilter, DesdeLaIp>();

    /// <summary>El mismo servicio (la misma base) con el filtro que pone la dirección. Es otro servidor: su memoria es la suya.</summary>
    public static WebApplicationFactory<Program> ConDirecciones(this ServicioDePrueba servicio) =>
        servicio.Fabrica.WithWebHostBuilder(b => b.ConfigureServices(s => s.AddSingleton<IStartupFilter, DesdeLaIp>()));

    /// <summary>Por TLS, desde otra PC de la red (o la que se diga), con esa llave de caja.</summary>
    public static HttpClient PorTls(this WebApplicationFactory<Program> fabrica, string? llave = null, string ip = OtraPc) =>
        Cliente(fabrica, "https://192.168.1.10:5082/", ip, llave);

    /// <summary>Por el HTTP de la red (el 5080 de siempre), desde otra PC.</summary>
    public static HttpClient PorHttpDeLaRed(this WebApplicationFactory<Program> fabrica, string? llave = null, string ip = OtraPc) =>
        Cliente(fabrica, "http://192.168.1.10:5080/", ip, llave);

    /// <summary>Desde esta misma PC, por localhost (la ventana de la caja principal, los guiones).</summary>
    public static HttpClient DesdeEstaPc(this WebApplicationFactory<Program> fabrica, string? llave = null) =>
        Cliente(fabrica, "http://localhost:5080/", "127.0.0.1", llave);

    private static HttpClient Cliente(WebApplicationFactory<Program> fabrica, string direccion, string ip, string? llave)
    {
        var http = fabrica.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri(direccion), AllowAutoRedirect = false });
        http.DefaultRequestHeaders.Add(Encabezado, ip);
        if (llave is not null)
            http.DefaultRequestHeaders.Add(ClienteCaja.EncabezadoLlave, llave);
        return http;
    }
}
