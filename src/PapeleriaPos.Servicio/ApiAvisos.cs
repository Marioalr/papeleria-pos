using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Datos;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Avisos;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Control;
using PapeleriaPos.Servicio.Telegram;

namespace PapeleriaPos.Servicio;

/// <summary>
/// Los avisos de la caja (el «!» de arriba, 2026-11-28): los que tiene puestos cada módulo (<see cref="RegistroAvisos"/>), para la caja que
/// pregunta. Los pone y los quita cada módulo: aquí solo se leen, salvo el de las transferencias sin verificar, que depende de la hora y se
/// revisa al leer (<see cref="TransferenciasSinVerificar"/>).
/// <para>
/// Y, para quien entró con «Ver y cerrar el corte del día», los de «Para revisar» (<see cref="ModulosDeAvisos.Control"/>; auditoría 2, A9-50,
/// A3-52 y A13-56; D6): lo que antes solo avisaba Telegram, que está en pausa. No se guardan: se calculan al pedirlos con lo que ya guarda la
/// tienda, y se van solos cuando dejan de valer. Una caja de antes no manda quién entró: no los ve.
/// </para>
/// <para>
/// El del «Interruptor con eleventa» tampoco se guarda: lo calcula el interruptor (<see cref="InterruptorConEleventa.Aviso"/>).
/// </para>
/// </summary>
public static class ApiAvisos
{
    public static void MapearApiAvisos(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api").ConErrores().SoloSuCaja();

        api.MapGet("/sucursales/{sucursalId:guid}/avisos", async (Guid sucursalId, Guid? cajaId, Guid? usuarioId, PosDbContext db, PresenciaCajas presencia,
            InterruptorConEleventa interruptor, ILoggerFactory registros) =>
        {
            // Lo que depende solo del paso del tiempo se revisa al leer (auditoría 2, A13-01): las transferencias sin verificar. Leer
            // los avisos no depende de esa escritura: si no se puede guardar (dos cajas ponen el primero a la vez, o la base está
            // ocupada), se anota y la siguiente lectura lo vuelve a revisar.
            try
            {
                await TransferenciasSinVerificar.RevisarAvisoAsync(db, sucursalId);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                db.ChangeTracker.Clear();
                registros.CreateLogger(typeof(ApiAvisos)).LogWarning(ex,
                    "Avisos · no se pudo revisar el de las transferencias sin verificar: {Motivo} Se revisa en la siguiente lectura.", ex.Message);
            }
            var avisos = (await new RegistroAvisos(db).VigentesAsync(sucursalId, cajaId)).Select(AvisoDto.De).ToList();
            // El «Interruptor con eleventa» prendido o terminando de mandar (terminar el puente, sección 6): se calcula al pedirlo, con la hora
            // que el servicio aplicará, en todas las cajas del POS.
            if (interruptor.Aviso(sucursalId) is { } delInterruptor)
                avisos.Add(delInterruptor);
            // Los calculados no tapan a los guardados: si fallan, el «!» sigue con los de los demás módulos (y queda en el registro).
            try
            {
                if (usuarioId is { } quien && await new ServicioControl(db).PuedeAsync(quien, AccionControlada.CorteDelDia))
                    avisos.AddRange(await ParaRevisarAsync(db, sucursalId, presencia.Foto()));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                registros.CreateLogger(typeof(ApiAvisos)).LogError(ex, "No se pudieron calcular los avisos de «Para revisar» de la sucursal {Sucursal}.", sucursalId);
            }
            return avisos.OrderByDescending(a => a.Nivel).ThenBy(a => a.DesdeLocal).ThenBy(a => a.Clave, StringComparer.Ordinal).ToList();
        });
    }

    /// <summary>Dónde se ve lo de cada aviso de «Para revisar».</summary>
    public const string DondeSeVe = "Está en Reportes › Hoy, en «Para revisar hoy», con quién lo hizo.";

    /// <summary>
    /// Los avisos de «Para revisar» de hoy:
    /// <list type="bullet">
    /// <item>lo que llegó de una caja sin conexión cuando su turno ya tenía corte (A3-52): ese corte no lo incluye y puede explicar un sobrante o
    /// un faltante. En «Atención»;</item>
    /// <item>lo que una caja dice en su latido que no pudo subir (A3-52): se queda en ella para revisarlo. En «Atención», mientras lo diga;</item>
    /// <item>lo demás del día, en un solo aviso informativo (cancelaciones, eliminados, descuentos, mermas…), hasta que se cierra el día.</item>
    /// </list>
    /// </summary>
    /// <remarks>Se pide cada 30 segundos desde cada caja: solo lee cuántos (<see cref="RegistroParaRevisar.ResumenAsync"/>), sin nombres ni costos.</remarks>
    internal static async Task<List<AvisoDto>> ParaRevisarAsync(
        PosDbContext db, Guid sucursalId, IReadOnlyDictionary<Guid, PresenciaDeCaja> presencias, CancellationToken ct = default)
    {
        var corte = new RegistroCorteDelDia(db);
        var hoy = corte.Hoy;
        var dia = await new RegistroParaRevisar(db).ResumenAsync(sucursalId, hoy, ct);
        var avisos = new List<AvisoDto>();
        AvisoDto Aviso(string clave, NivelAviso nivel, string titulo, string texto, DateTime desdeLocal) =>
            new(Id(sucursalId, clave), ModulosDeAvisos.Control.Clave, ModulosDeAvisos.Control.Nombre, ModulosDeAvisos.Control.Icono, clave, nivel, titulo,
                texto, null, null, null, desdeLocal);

        if (dia is { DespuesDelCorte: > 0 and var despues, DespuesDesdeLocal: { } desdeQueLlego })
            avisos.Add(Aviso($"despues-del-corte:{hoy:yyyyMMdd}", NivelAviso.Atencion, ParaRevisar.Resumen([(QueRevisar.DespuesDelCorte, despues)]),
                $"De una caja que estuvo sin conexión, cuando su turno ya tenía corte: ese corte no lo incluye, y puede explicar un sobrante o un faltante. {DondeSeVe}",
                desdeQueLlego));

        var cajas = await db.Cajas.AsNoTracking().Where(c => c.SucursalId == sucursalId && c.Activa).ToListAsync(ct);
        foreach (var caja in cajas.OrderBy(c => c.Serie))
            if (presencias.TryGetValue(caja.Id, out var p) && p.ConError is > 0 and var conError)
                avisos.Add(Aviso($"no-subio:{caja.Id:N}", NivelAviso.Atencion,
                    $"{caja.Nombre}: {conError} {(conError == 1 ? "cosa no pudo subir" : "cosas no pudieron subir")}",
                    "Es de cuando estuvo sin conexión: se queda en esa caja para revisarlo, y el corte del día no lo incluye.",
                    HoraMexico.ALocal(p.BandejaUtc ?? p.VistoUtc ?? db.Reloj.GetUtcNow().UtcDateTime)));

        // Con algo «Por revisar» (lo que subió sin conexión y en línea no habría pasado), en Atención, como lo que llegó después del corte.
        if (dia is { DelDia.Count: > 0, DesdeLocal: { } desde } && !await corte.CerradoAsync(sucursalId, hoy, ct))
            avisos.Add(Aviso($"hoy:{hoy:yyyyMMdd}", dia.DelDia.Any(d => d.Que == QueRevisar.PorRevisar) ? NivelAviso.Atencion : NivelAviso.Informativo,
                $"Hoy: {ParaRevisar.Resumen(dia.DelDia)}", DondeSeVe, desde));
        return avisos;
    }

    /// <summary>El mismo Id para el mismo aviso calculado, en cada consulta.</summary>
    private static Guid Id(Guid sucursalId, string clave) =>
        new(SHA256.HashData(Encoding.UTF8.GetBytes($"{sucursalId:N}:{ModulosDeAvisos.Control.Clave}:{clave}")).AsSpan(0, 16));
}
