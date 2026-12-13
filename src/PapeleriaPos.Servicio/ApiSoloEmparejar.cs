using PapeleriaPos.Datos;
using PapeleriaPos.Nucleo.Contratos;

namespace PapeleriaPos.Servicio;

/// <summary>
/// Inventario › «Solo emparejar» (pedido del dueño, temporal): sus dos rutas (leer varios XML sin guardar nada, y guardar lo
/// emparejado). Se mapea desde <see cref="ApiFacturas"/> para aislarlo del resto del servicio.
/// </summary>
public static class ApiSoloEmparejar
{
    /// <summary>Varios XML de hasta 10 MB cada uno.</summary>
    internal const int CuerpoMaximo = 64 * 1024 * 1024;

    public static void MapearApiSoloEmparejar(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api").ConErrores().SoloSuCaja();

        api.MapPost("/solo-emparejar/leer", (SolicitudLeerSoloEmparejar s, PosDbContext db) =>
                new RegistroSoloEmparejar(db).LeerAsync(s))
            .WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(CuerpoMaximo));

        api.MapPost("/solo-emparejar/guardar", (SolicitudGuardarSoloEmparejar s, PosDbContext db) =>
            new RegistroSoloEmparejar(db).GuardarAsync(s));
    }
}
