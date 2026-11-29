using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Datos;
using PapeleriaPos.Impresiones;
using PapeleriaPos.Impresiones.Contratos;
using PapeleriaPos.Impresiones.Datos;
using PapeleriaPos.Impresiones.Servicio;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Ventas;

namespace PapeleriaPos.Servicio;

/// <summary>
/// Las impresiones en el celular (2026-11-28; docs/celular-como-caja.md, paso 13): lo que falta cobrar, como lo ve F2 y sin costos, y llevarlas
/// en su ticket al cotizar, cobrar y mandar. Todo con la llave del celular. El celular nunca ve costos ni margen, nunca marca una como no
/// vendida y nunca escribe en Control Print; los precios los pone el servicio.
/// </summary>
public static class ApiImpresionesDelCelular
{
    /// <summary>Hasta cuántas se preguntan a la vez en <c>…/impresiones/estado</c>.</summary>
    public const int MaximoEstado = 200;

    public static void MapearApiImpresionesDelCelular(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api").ConErrores().SoloSuCaja();

        // Lo que falta cobrar en su sucursal, en una llamada: las del módulo y la cola de Control Print, sin costos, con lo que lleva el
        // ticket de algún celular marcado. Con la misma firma que ya tiene (?firma=), 204: no cambió nada.
        api.MapGet("/cajas/{cajaId:guid}/impresiones", async (Guid cajaId, long? firma, HttpContext http, PosDbContext db,
            ControlPrintEnElServicio controlPrint, ImpresionesEnElCelular enElCelular, CancellationToken ct) =>
        {
            var celular = await ApiCobroDelCelular.ElCelularAsync(http, cajaId, db, ct);
            var resumen = await ApiImpresiones.ResumenAsync(db, celular.SucursalId, controlPrint, enElCelular, ct);
            var suya = Firma(resumen);
            if (firma == suya)
                return Results.NoContent();
            var delModulo = enElCelular.Marcar(await ApiImpresiones.PorCobrarSinCostoAsync(db, celular.SucursalId, ct));
            var cola = enElCelular.Marcar(await controlPrint.ParaLaCajaAsync(db, celular.SucursalId, conCosto: false, ct));
            return Results.Ok(new ImpresionesParaElCelularDto(suya, delModulo, cola));
        });

        // Cuántas son (para el número del botón) y la firma, sin las listas.
        api.MapGet("/cajas/{cajaId:guid}/impresiones/cuantas", async (Guid cajaId, HttpContext http, PosDbContext db, ControlPrintEnElServicio controlPrint,
            ImpresionesEnElCelular enElCelular, CancellationToken ct) =>
        {
            var celular = await ApiCobroDelCelular.ElCelularAsync(http, cajaId, db, ct);
            var resumen = await ApiImpresiones.ResumenAsync(db, celular.SucursalId, controlPrint, enElCelular, ct);
            return new CuantasImpresionesDelCelularDto(resumen.DeLaSucursal, resumen.DeControlPrint, Firma(resumen), resumen.ControlPrintConfigurado,
                resumen.ControlPrintContesta, resumen.ControlPrintAviso);
        });

        // Las miniaturas (PNG; 204 sin miniatura), con la llave del celular.
        api.MapGet("/cajas/{cajaId:guid}/impresiones/{impresionId:guid}/miniatura", async (Guid cajaId, Guid impresionId, HttpContext http, PosDbContext db,
            CancellationToken ct) =>
        {
            var celular = await ApiCobroDelCelular.ElCelularAsync(http, cajaId, db, ct);
            var estado = (await ImpresionesDelPos.EnLaVenta(db).EstadosAsync(celular.SucursalId, [impresionId], ct))[0];
            return estado.Cobro is not null && await ImpresionesDelPos.Registro(db).MiniaturaAsync(impresionId) is { Length: > 0 } png
                ? Results.Bytes(png, "image/png")
                : Results.NoContent();
        });
        api.MapGet("/cajas/{cajaId:guid}/impresiones/control-print/{id:long}/miniatura", async (Guid cajaId, long id, HttpContext http, PosDbContext db,
            ControlPrintEnElServicio controlPrint, CancellationToken ct) =>
        {
            await ApiCobroDelCelular.ElCelularAsync(http, cajaId, db, ct);
            return await controlPrint.Cola.MiniaturaAsync(id) is { } png ? Results.Bytes(png, "image/png") : Results.NoContent();
        });

        // Cómo están las que llevó un ticket (para avisar si ya se había cobrado o se cobró después): ?ids=<guid>,<guid>&controlPrint=2481,2482.
        api.MapGet("/cajas/{cajaId:guid}/impresiones/estado", async (Guid cajaId, string? ids, string? controlPrint, HttpContext http, PosDbContext db,
            ControlPrintEnElServicio cola, CancellationToken ct) =>
        {
            var celular = await ApiCobroDelCelular.ElCelularAsync(http, cajaId, db, ct);
            var delModulo = Lista(ids, s => Guid.TryParse(s, out var g) ? g : (Guid?)null);
            var deControlPrint = Lista(controlPrint, s => long.TryParse(s, out var n) ? n : (long?)null);
            if (delModulo.Count + deControlPrint.Count > MaximoEstado)
                throw new RechazoConCodigo($"Se preguntan hasta {MaximoEstado} a la vez.", "demasiados");
            return await EstadosAsync(db, cola, celular.SucursalId, delModulo, deControlPrint, ct);
        });
    }

    private static List<T> Lista<T>(string? texto, Func<string, T?> leer) where T : struct =>
        [.. (texto ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(leer).OfType<T>().Distinct()];

    /// <summary>Una firma para las dos listas: cambia si cambia cualquiera (o una marca de un ticket del celular).</summary>
    private static long Firma(ResumenPorCobrarDto r) => unchecked(r.FirmaDeLaSucursal * 1_000_003 + r.VersionControlPrint);

    private static async Task<List<EstadoDeImpresionDto>> EstadosAsync(PosDbContext db, ControlPrintEnElServicio cola, Guid sucursalId,
        IReadOnlyCollection<Guid> ids, IReadOnlyCollection<long> deControlPrint, CancellationToken ct)
    {
        var enLaVenta = ImpresionesDelPos.EnLaVenta(db);
        var modulo = await enLaVenta.EstadosAsync(sucursalId, ids, ct);
        var cobradosCp = await enLaVenta.CobradosAsync(sucursalId, deControlPrint, ct);
        var ventas = modulo.Select(m => m.VentaId).Concat(cobradosCp.Select(c => (Guid?)c.VentaId)).OfType<Guid>().Distinct().ToList();
        var folios = await (from v in db.Ventas
                            join c in db.Cajas on v.CajaId equals c.Id
                            where ventas.Contains(v.Id)
                            select new { v.Id, v.Serie, v.Folio, Caja = c.Nombre }).ToDictionaryAsync(v => v.Id, ct);
        string? Folio(Guid? venta) => venta is { } v && folios.TryGetValue(v, out var f) ? Folios.Texto(f.Serie, f.Folio) : null;
        string? Caja(Guid? venta) => venta is { } v && folios.TryGetValue(v, out var f) ? f.Caja : null;
        var lista = modulo.Select(m => new EstadoDeImpresionDto(m.Id, null, m.Cobro switch
        {
            null => "no-esta",
            EstadoCobroImpresion.PorCobrar => "por-cobrar",
            EstadoCobroImpresion.Cobrada => "cobrada",
            EstadoCobroImpresion.NoVendida => "no-vendida",
            _ => "en-tramite",
        }, m.VentaId, Folio(m.VentaId), Caja(m.VentaId), m.CobroUtc is { } u ? HoraMexico.ALocal(u) : null, m.Documento)).ToList();
        var porCobrar = cola.Cola.Estado.PorCobrar;
        foreach (var id in deControlPrint)
        {
            if (cobradosCp.FirstOrDefault(c => c.TrabajoId == id) is { } c)
                lista.Add(new EstadoDeImpresionDto(null, id, "cobrada", c.VentaId, Folio(c.VentaId), Caja(c.VentaId), HoraMexico.ALocal(c.CobradoUtc), c.Documento));
            else
                // Control Print solo se lee: si sigue en su cola, por cobrar; si no (se cobró allá, se marcó no vendida), ya no está.
                lista.Add(new EstadoDeImpresionDto(null, id, porCobrar.Any(t => t.Id == id) ? "por-cobrar" : "no-esta"));
        }
        return lista;
    }

    /// <summary>
    /// Las impresiones que lleva el ticket del celular. Para cotizar (<paramref name="paraCobrar"/> falso), las de Control Print con lo que ya se
    /// leyó de su cola (rápido); para cobrar, revisadas allá como en la caja. Si alguna ya no está, <see cref="ImpresionesYaNoPorCobrar"/> o
    /// <see cref="ControlPrintCambio"/> (los contesta <see cref="ConCambiosDeImpresiones"/> con un 409).
    /// </summary>
    internal static async Task<(List<TrabajoImpresion> DelModulo, List<TrabajoControlPrintParaCobrar> DeControlPrint)> CargarAsync(PosDbContext db,
        ControlPrintEnElServicio controlPrint, Guid sucursalId, IReadOnlyList<Guid>? ids, IReadOnlyList<ImpresionDeControlPrintSolicitada>? deControlPrint,
        bool paraCobrar, CancellationToken ct)
    {
        var delModulo = ids is { Count: > 0 } ? await ImpresionesDelPos.EnLaVenta(db).ParaCobrarAsync(sucursalId, [.. ids.Distinct()], ct) : [];
        if (deControlPrint is not { Count: > 0 } pedidas)
            return (delModulo, []);
        if (paraCobrar)
            return (delModulo, await controlPrint.ParaCobrarAsync(db, sucursalId, pedidas, ct));
        var (siguen, faltan) = await controlPrint.DeLaColaAsync(db, sucursalId, [.. pedidas.Select(p => p.Id)], ct);
        if (faltan.Count > 0)
            throw new ControlPrintCambio(new ControlPrintAlCobrarDto(
                faltan.Count == 1 ? $"#{faltan[0]} de Control Print ya no está por cobrar (o tiene hojas por revisar): quítala del ticket."
                    : $"{faltan.Count} de Control Print ya no están por cobrar (o tienen hojas por revisar): quítalas del ticket.", faltan, []));
        return (delModulo, siguen);
    }

    /// <summary>
    /// Lo que cambió en las impresiones del ticket, como 409 (2026-11-28): las del módulo, <see cref="ImpresionesAlCobrarDto"/> (<c>impresiones</c>);
    /// las de Control Print, <see cref="ControlPrintAlCobrarDto"/> (<c>control-print</c>), como en la caja. No se cobró nada: el celular las quita
    /// (o pone el precio de ahora) y vuelve con el mismo Id.
    /// </summary>
    public static RouteHandlerBuilder ConCambiosDeImpresiones(this RouteHandlerBuilder ruta) =>
        ruta.AddEndpointFilter(async (contexto, siguiente) =>
        {
            try
            {
                return await siguiente(contexto);
            }
            catch (ImpresionesYaNoPorCobrar ex)
            {
                return Results.Json(new ImpresionesAlCobrarDto(ex.Message, ex.Ids), statusCode: StatusCodes.Status409Conflict);
            }
            catch (ControlPrintCambio cambio)
            {
                return Results.Json(cambio.Cambio, statusCode: StatusCodes.Status409Conflict);
            }
        });
}

/// <summary>Cuántas faltan por cobrar, para el botón del celular, y la firma de la lista (2026-11-28).</summary>
public sealed record CuantasImpresionesDelCelularDto(
    int DeLaSucursal, int DeControlPrint, long Firma, bool ControlPrintConfigurado, bool? ControlPrintContesta, string? ControlPrintAviso);
