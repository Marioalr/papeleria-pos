using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using PapeleriaPos.Datos;
using PapeleriaPos.Impresiones.Contratos;
using PapeleriaPos.Impresiones.Datos;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Control;

namespace PapeleriaPos.Impresiones.Servicio;

/// <summary>
/// Cambiar a mano el precio de impresiones por cobrar (2026-11-29, aprobado por el dueño; docs/propuestas/cambiar-precio-de-una-impresion.md).
/// Con el permiso de siempre, «Cambiar un precio en la venta», en el nivel que tenga cada quien: en «Puede», sin motivo ni autorización; en
/// «Con autorización», con ella y con el motivo (el dueño: «para quien puede nunca es obligatorio, con autorización sí»); en «No», no. Nunca
/// debajo de lo que cuesta imprimirla. Queda en la bitácora como el cambio de precio de un renglón, y se guarda junto con el cambio.
/// </summary>
public static class ApiPrecioDeImpresiones
{
    public static RouteGroupBuilder MapearPrecioDeImpresiones(this RouteGroupBuilder api)
    {
        // Lo que se cobra entre todas las elegidas (con una, su precio). Regresa las tarjetas como las ve F2.
        api.MapPost("/sucursales/{sucursalId:guid}/impresiones/precio", async (Guid sucursalId, SolicitudPrecioImpresiones s, PosDbContext db) =>
        {
            var precio = new PrecioDeImpresiones(db, ImpresionesDelPos.Pos(db));
            var trabajos = await precio.LeerAsync(sucursalId, s.Impresiones);
            var antes = trabajos.Sum(t => t.PrecioCentavos);
            // El reparto y el costo antes que el permiso (revisión del PR #257): no se autoriza un precio que luego no se puede.
            PrecioDeImpresiones.Revisar(trabajos, s.PrecioCentavos);
            if (s.SoloRevisar)
            {
                await RevisarElMotivoAsync(db, sucursalId, s.UsuarioId, s.PrecioCentavos, s.Nota);
                return await TarjetasAsync(db, s.UsuarioId, trabajos);
            }
            await RequerirAsync(db, sucursalId, s.UsuarioId, s.CajaId, s.PrecioCentavos, Detalle(trabajos, antes, s.PrecioCentavos), s.Nota,
                s.AutorizacionId);
            return await TarjetasAsync(db, s.UsuarioId, await precio.CambiarAsync(trabajos, s.PrecioCentavos, s.UsuarioId, s.Nota));
        });

        // Que vuelvan al precio que tenían antes del cambio, con el mismo permiso.
        api.MapPost("/sucursales/{sucursalId:guid}/impresiones/precio/volver", async (Guid sucursalId, SolicitudVolverAlPrecio s, PosDbContext db) =>
        {
            var precio = new PrecioDeImpresiones(db, ImpresionesDelPos.Pos(db));
            var trabajos = (await precio.LeerAsync(sucursalId, s.Impresiones)).Where(t => t.PrecioCambiado).ToList();
            if (trabajos.Count == 0)
                throw new InvalidOperationException("Ninguna tiene el precio cambiado.");
            var ahora = trabajos.Sum(t => t.PrecioCentavos);
            var vuelve = trabajos.Sum(t => t.PrecioAntesDelCambioCentavos!.Value);
            await RequerirAsync(db, sucursalId, s.UsuarioId, s.CajaId, vuelve, Detalle(trabajos, ahora, vuelve) + " (vuelve al de antes)", s.Nota,
                s.AutorizacionId);
            return await TarjetasAsync(db, s.UsuarioId, await precio.VolverAsync(trabajos));
        });
        return api;
    }

    /// <summary>
    /// El permiso, en el nivel de quien lo hace, y su renglón en la bitácora (sin guardar: se guarda con el cambio). Con autorización, el
    /// motivo es obligatorio.
    /// </summary>
    private static async Task RequerirAsync(
        PosDbContext db, Guid sucursalId, Guid usuarioId, Guid? cajaId, long monto, string detalle, string? nota, Guid? autorizacionId)
    {
        await RevisarElMotivoAsync(db, sucursalId, usuarioId, monto, nota);
        await new ServicioControl(db).RequerirAsync(usuarioId, sucursalId, cajaId, AccionControlada.CambiarPrecio, monto, detalle, autorizacionId, nota);
    }

    /// <summary>El motivo, si lo lleva: con autorización, o si el permiso lo pide aunque sea «Puede» (revisión del PR #257).</summary>
    private static async Task RevisarElMotivoAsync(PosDbContext db, Guid sucursalId, Guid usuarioId, long monto, string? nota)
    {
        var decision = await new ServicioControl(db).EvaluarAsync(usuarioId, sucursalId, AccionControlada.CambiarPrecio, monto);
        if ((decision.Nivel == NivelPermiso.RequiereAutorizacion || decision.PideMotivo) && string.IsNullOrWhiteSpace(nota))
            throw new ArgumentException(TextosDelPrecio.FaltaElMotivo);
    }

    /// <summary>
    /// «Precio de «Impresión 3»: $145.00 → $85.00», como el de un renglón de la venta; con varias, cuántas y la primera. Con su número
    /// del día y no con el nombre del documento: la bitácora sube al central y el nombre no (revisión del PR #269).
    /// </summary>
    public static string Detalle(IReadOnlyList<TrabajoImpresion> trabajos, long antes, long despues)
    {
        var primera = TrabajoImpresion.NombreEnTexto(trabajos[0].NumeroDelDia);
        var que = trabajos.Count == 1 ? primera : $"{trabajos.Count} impresiones ({primera} y {trabajos.Count - 1} más)";
        return $"Precio de {que}: {AlertasTelegram.Dinero(antes)} → {AlertasTelegram.Dinero(despues)}";
    }

    /// <summary>El cambio de una impresión como lo ve F2; vacío si no tiene.</summary>
    public static PrecioCambiadoDto? Dto(TrabajoImpresion t, IReadOnlyDictionary<Guid, string> nombres) =>
        t.PrecioAntesDelCambioCentavos is { } antes
            ? new PrecioCambiadoDto(antes, t.PrecioCambiadoPorId is { } por ? nombres.GetValueOrDefault(por) : null,
                HoraMexico.ALocal(t.PrecioCambiadoUtc ?? default), t.NotaDelPrecio)
            : null;

    private static async Task<List<ImpresionPorCobrarDto>> TarjetasAsync(PosDbContext db, Guid usuarioId, List<TrabajoImpresion> trabajos) =>
        trabajos.Count == 0 ? [] : await ApiImpresiones.PorCobrarDeAsync(db, trabajos[0].SucursalId, usuarioId, trabajos);
}
