using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Servicio;

namespace PapeleriaPos.Pruebas.Interfaz;

/// <summary>
/// El alta cifrada (auditoría 2, 2G) contra el servicio de prueba en memoria, que no tiene TLS de verdad: la dirección va con https
/// (así la ve el servicio) y la llave es la del servicio. Para las pantallas del alta con la caja principal «en otra PC».
/// </summary>
internal sealed class AperturaEnMemoria(HttpClient http, string llaveDelServicio) : AperturaCifrada
{
    public AperturaEnMemoria(HttpClient http, WebApplicationFactory<Program> fabrica)
        : this(http, fabrica.Services.GetRequiredService<Lazy<LlaveDelServicio>>().Value.Publica)
    {
    }

    public override Task<AltaCifrada> AbrirAsync(Uri servicio, int puerto, CancellationToken ct = default) =>
        Task.FromResult(AltaCifrada.SobreCliente(servicio, puerto, llaveDelServicio, http));
}
