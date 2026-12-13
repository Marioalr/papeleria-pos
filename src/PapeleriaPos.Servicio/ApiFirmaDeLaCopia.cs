using PapeleriaPos.Datos;
using PapeleriaPos.Nucleo.Contratos;

namespace PapeleriaPos.Servicio;

/// <summary>
/// La copia firmada (auditoría 2, A9-06; docs/propuestas/sesion-y-tls.md, decisión 4): cada caja pide la firma de lo que decide sin
/// conexión (sus usuarios con el hash de su PIN y sus permisos, como van en su copia) y la revisa con la llave del servicio que guardó
/// al darse de alta. Si alguien cambia la copia en esa PC, no cuadra, y sin conexión no entra nadie.
/// </summary>
public static class ApiFirmaDeLaCopia
{
    public static void MapearApiFirmaDeLaCopia(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api").ConErrores().SoloSuCaja();

        api.MapGet("/cajas/{cajaId:guid}/copia/firma", async (Guid cajaId, PosDbContext db, VersionesDeLaCopia versiones, Lazy<LlaveDelServicio> llave,
            CancellationToken ct) =>
        {
            var caja = await db.Cajas.FindAsync([cajaId], ct) ?? throw new InvalidOperationException("La caja no existe.");
            var (usuarios, permisos) = await CopiaDeLaCaja.UsuariosDeLaCopiaAsync(db, caja, ct);
            var fecha = db.Reloj.GetUtcNow().UtcDateTime;
            fecha = new DateTime(fecha.Ticks - fecha.Ticks % TimeSpan.TicksPerSecond, DateTimeKind.Utc);
            var huella = FirmaDeLaCopia.Huella(usuarios, permisos);
            return new FirmaDeLaCopiaDto(caja.Id, versiones.Base, fecha, huella,
                llave.Value.Firmar(FirmaDeLaCopia.Mensaje(caja.Id, versiones.Base, fecha, huella)));
        });
    }
}
