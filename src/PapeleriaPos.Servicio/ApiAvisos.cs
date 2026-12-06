using PapeleriaPos.Datos;
using PapeleriaPos.Nucleo.Avisos;

namespace PapeleriaPos.Servicio;

/// <summary>
/// Los avisos de la caja (el «!» de arriba, 2026-11-28): los que tiene puestos cada módulo (<see cref="RegistroAvisos"/>), para la caja que
/// pregunta. Los pone y los quita cada módulo: aquí solo se leen, salvo el de las transferencias sin verificar, que depende de la hora y se
/// revisa al leer (<see cref="TransferenciasSinVerificar"/>).
/// </summary>
public static class ApiAvisos
{
    public static void MapearApiAvisos(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api").ConErrores().SoloSuCaja();

        api.MapGet("/sucursales/{sucursalId:guid}/avisos", async (Guid sucursalId, Guid? cajaId, PosDbContext db) =>
        {
            // Lo que depende solo del paso del tiempo se revisa al leer (auditoría 2, A13-01): las transferencias sin verificar.
            await TransferenciasSinVerificar.RevisarAvisoAsync(db, sucursalId);
            return (await new RegistroAvisos(db).VigentesAsync(sucursalId, cajaId)).Select(AvisoDto.De).ToList();
        });
    }
}
