using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Datos;
using PapeleriaPos.Nucleo.Contratos;

namespace PapeleriaPos.Servicio;

/// <summary>
/// El «Interruptor con eleventa» (terminar el puente, sección 6; <see cref="InterruptorConEleventa"/>): cómo está, prenderlo desde una de sus
/// pantallas, apagarlo, y el latido de cada pantalla abierta. Verlo es libre. Solo sirve para convivir con eleventa: se quita al dejarlo.
/// </summary>
public static class ApiInterruptor
{
    public static void MapearApiInterruptor(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/cajas/{cajaId:guid}/interruptor").ConErrores().SoloSuCaja();

        api.MapGet("", (InterruptorConEleventa interruptor) => interruptor.Foto());

        // Prender: con el permiso de la pantalla donde se prende, después de leer eleventa. Si la caja corta la petición mientras se lee (Esc),
        // no se prende.
        api.MapPost("/prender", async (Guid cajaId, SolicitudPrenderInterruptor s, PosDbContext db, InterruptorConEleventa interruptor, CancellationToken ct) =>
            await interruptor.PrenderAsync(db, await CajaAsync(db, cajaId, ct), s.UsuarioId, s.Pantalla, s.OtraVez, ct));

        // Apagar: quien puede prenderlo. Si otra caja está en una de sus pantallas, pide confirmarlo (409, «interruptor-en-uso»).
        api.MapPost("/apagar", async (Guid cajaId, SolicitudApagarInterruptor s, PosDbContext db, InterruptorConEleventa interruptor, CancellationToken ct) =>
            await interruptor.ApagarAsync(db, await CajaAsync(db, cajaId, ct), s.UsuarioId, s.AunqueSeUse, ct));

        // El latido de una de sus pantallas, cada 30 segundos mientras está abierta, o su salida: regresa cómo está, para la franja.
        api.MapPost("/latido", async (Guid cajaId, LatidoDelInterruptor s, PosDbContext db, InterruptorConEleventa interruptor, CancellationToken ct) =>
            interruptor.Latir(cajaId, (await CajaAsync(db, cajaId, ct)).Nombre, s.Pantalla, s.Salir));
    }

    private static async Task<Nucleo.Turnos.Caja> CajaAsync(PosDbContext db, Guid cajaId, CancellationToken ct) =>
        await db.Cajas.AsNoTracking().SingleOrDefaultAsync(c => c.Id == cajaId, ct) ?? throw new InvalidOperationException("La caja no existe.");
}

/// <summary>
/// Los guardados de las pantallas del «Interruptor con eleventa» (terminar el puente, sección 6): uno que sale bien recorre los 15 minutos sin
/// guardar. En «Recibir con factura», con él prendido, cada renglón se guarda solo, así que capturar cuenta.
/// </summary>
public static class GuardadosDelInterruptor
{
    public static RouteHandlerBuilder RecorreElInterruptor(this RouteHandlerBuilder ruta) =>
        ruta.AddEndpointFilter(async (contexto, siguiente) =>
        {
            var resultado = await siguiente(contexto);
            if (resultado is not IStatusCodeHttpResult { StatusCode: >= 400 })
                contexto.HttpContext.RequestServices.GetRequiredService<InterruptorConEleventa>().Guardo();
            return resultado;
        });
}
