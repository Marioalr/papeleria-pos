using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PapeleriaPos.Datos;
using PapeleriaPos.Eleventa;
using PapeleriaPos.Eleventa.Importacion;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Control;
using PapeleriaPos.Nucleo.Ventas;

namespace PapeleriaPos.Servicio;

/// <summary>
/// Lo que la caja 2 le pide al puente con eleventa (solo del piloto: se quita al dejar eleventa): devolver con el folio
/// de eleventa escrito (también un ticket cobrado en eleventa, la ida), lo que quedó por revisar y si el puente se detuvo
/// o espera al respaldo de eleventa, para su pantalla, y reanudarlo.
/// </summary>
public static class ApiPuenteEleventa
{
    public static void MapearPuente(this RouteGroupBuilder api)
    {
        // Devolver con el folio de eleventa escrito (el ticket ya no lleva QR): los tickets con ese folio, aquí y en eleventa
        // (en vivo), para elegir por la hora y el total si eleventa lo repitió en otra caja.
        api.MapGet("/folio/{folio:int}", async (int folio, PosDbContext db, OpcionesEleventa opciones, HttpContext http) =>
        {
            var destino = await opciones.ParaEscribirAsync(db, http.CajaQueLlama());
            var enEleventa = destino is { } d ? await DevolucionesConEleventa.PorFolioEnVivoAsync(d.Servidor, folio, d.Caja.CajaId) : null;
            return await FoliosRepetidos.BuscarAsync(db, folio,
                enEleventa is var (tickets, puente) ? (tickets, puente with { TurnoPropio = opciones.ConTurnoPropio }) : null, destino is not null,
                db.Reloj.GetUtcNow().UtcDateTime);
        });

        // La ida: un ticket cobrado en eleventa, leído en vivo, como lo enseña la ventana de devoluciones. Solo se devuelve
        // aquí el del turno que eleventa tiene abierto en la caja 2; el de otro turno o de otra caja dice que se devuelva en
        // eleventa (revisión del 2026-10-17, decidido).
        api.MapGet("/tickets/{ticket:int}", async (int ticket, PosDbContext db, OpcionesEleventa opciones, HttpContext http) =>
        {
            var (servidor, caja) = await DestinoAsync(db, opciones, http.CajaQueLlama());
            var (leido, puente) = await DevolucionesConEleventa.TicketEnVivoAsync(servidor, ticket, caja.CajaId);
            await NoEsDeEstaCajaAsync(db, leido);
            return await DevolucionesConEleventa.ParaDevolverAsync(db, leido, puente with { TurnoPropio = opciones.ConTurnoPropio }, db.Reloj.GetUtcNow().UtcDateTime);
        });

        // La ida: se vuelve a leer en vivo (otra caja pudo devolver algo mientras tanto) y se devuelve aquí, con las reglas y
        // los permisos de la caja nueva. La devolución va a eleventa por la bandeja.
        api.MapPost("/tickets/{ticket:int}/devolucion", async (int ticket, SolicitudDevolucion s, PosDbContext db, OpcionesEleventa opciones,
            EnvioVentasEleventa envios, IOptions<OpcionesTicket> ticketOpciones) =>
        {
            // Se perdió la respuesta y se repite: la que ya quedó, sin volver a leer eleventa.
            if (await DevolucionesConEleventa.YaHechaAsync(db, s.Id, ticket, s.Lineas) is { } yaHecha)
                return await ComprobanteAsync(db, yaHecha, ticketOpciones.Value);
            var (servidor, caja) = await DestinoAsync(db, opciones, s.CajaId);
            var (leido, puente) = await DevolucionesConEleventa.TicketEnVivoAsync(servidor, ticket, caja.CajaId);
            await NoEsDeEstaCajaAsync(db, leido);
            await using var tx = await db.Database.BeginTransactionAsync();
            try
            {
                // Otra petición con el mismo Id pudo guardarla mientras esta esperaba su turno.
                if (await DevolucionesConEleventa.YaHechaAsync(db, s.Id, ticket) is { } yaEsta)
                    return await ComprobanteAsync(db, yaEsta, ticketOpciones.Value);
                var (devolucion, _) = await DevolucionesConEleventa.DevolverAsync(db, leido, puente with { TurnoPropio = opciones.ConTurnoPropio }, s,
                    db.Reloj.GetUtcNow().UtcDateTime);
                await db.SaveChangesAsync();
                await tx.CommitAsync();
                envios.Despertar();
                return await ComprobanteAsync(db, devolucion, ticketOpciones.Value);
            }
            catch
            {
                db.ChangeTracker.Clear();
                throw;
            }
        });

        // Lo que la pantalla de la caja 2 enseña del puente: lo que quedó por revisar y lo que conviene saber.
        api.MapGet("/pantalla", async (PosDbContext db, EnvioVentasEleventa envios, LecturaEleventa lectura, HttpContext http) =>
            await PantallaAsync(db, envios, lectura, http.CajaQueLlama()));

        // Una devolución de eleventa que no se pudo pasar a su venta, ya revisada: deja de enseñarse. Con «Configuración de la
        // tienda», como reanudar la escritura; queda en la bitácora.
        api.MapPost("/vuelta/{id:guid}/revisada", async (Guid id, SolicitudRevision s, PosDbContext db) =>
        {
            var vuelta = await db.Set<DevolucionDesdeEleventa>().FindAsync(id) ?? throw new InvalidOperationException("Esa devolución de eleventa no existe.");
            var venta = await db.Ventas.FindAsync(vuelta.VentaId) ?? throw new InvalidOperationException("La venta no existe.");
            var control = new ServicioControl(db);
            await control.ExigirDeLaSesionAsync(s.UsuarioId, venta.SucursalId, null, AccionControlada.ConfigurarTienda);
            vuelta.RevisadaUtc = db.Reloj.GetUtcNow().UtcDateTime;
            control.Registrar(venta.SucursalId, venta.CajaId, s.UsuarioId, AccionControlada.ConfigurarTienda,
                $"Revisó la {(vuelta.EsCancelacion ? "cancelación" : "devolución")} en eleventa del ticket {venta.FolioTexto}"
                + (string.IsNullOrWhiteSpace(s.Nota) ? "" : $": {s.Nota.Trim()}"));
            await db.SaveChangesAsync();
            return Results.NoContent();
        });

        // Una venta «a mano» que el historial no pudo ligar a un solo ticket de eleventa (auditoría 2, D12): los tickets de allá que podían
        // ser ella, leídos en vivo, para revisarla. Con «Configuración de la tienda», como decidirla, antes de abrir la conexión a eleventa
        // (revisión del PR #371).
        api.MapGet("/a-mano/{ventaId:guid}", async (Guid ventaId, Guid usuarioId, PosDbContext db, LecturaEleventa lectura, CancellationToken ct) =>
        {
            var venta = await db.Ventas.FindAsync([ventaId], ct) ?? throw new InvalidOperationException(LecturaEleventa.AManoNoEstaPorRevisar);
            await new ServicioControl(db).ExigirDeLaSesionAsync(usuarioId, venta.SucursalId, null, AccionControlada.ConfigurarTienda, ct);
            return await lectura.RevisionAManoAsync(db, ventaId, ct);
        });

        // Y lo que se decidió: cuál ticket es ella («Es esta»: sale del historial) o ninguno («Ninguna es»). Apaga su «!» y se puede volver a
        // decidir. Con «Configuración de la tienda», como lo devuelto en eleventa que no se pudo pasar; queda en la bitácora.
        api.MapPost("/a-mano/{ventaId:guid}/decision", async (Guid ventaId, SolicitudDecisionAMano s, PosDbContext db, LecturaEleventa lectura) =>
        {
            var venta = await db.Ventas.FindAsync(ventaId) ?? throw new InvalidOperationException("La venta no existe.");
            var control = new ServicioControl(db);
            await control.ExigirDeLaSesionAsync(s.UsuarioId, venta.SucursalId, null, AccionControlada.ConfigurarTienda);
            var decision = await lectura.DecidirAManoAsync(ventaId, s.Ticket, CancellationToken.None);
            control.Registrar(venta.SucursalId, venta.CajaId, s.UsuarioId, AccionControlada.ConfigurarTienda,
                $"Revisó en eleventa la venta {venta.FolioTexto}, anotada a mano allá: {decision}");
            await db.SaveChangesAsync();
            await LecturaEleventa.AvisoAManoAsync(db);
            return Results.NoContent();
        });

        // Los respaldos de eleventa: el puente se detuvo porque eleventa ya no tiene lo que le mandó la caja 2 (se restauró un
        // respaldo). Se reanuda a mano, después de revisar eleventa, con «Configuración de la tienda»; queda en la bitácora.
        // Lo que se perdió allá queda por revisar, para anotarlo a mano.
        api.MapPost("/reanudar", async (SolicitudReanudarPuente s, PosDbContext db, EnvioVentasEleventa envios, LecturaEleventa lectura) =>
        {
            var caja = await db.Cajas.FindAsync(s.CajaId) ?? throw new InvalidOperationException("La caja no existe.");
            await new ServicioControl(db).ExigirDeLaSesionAsync(s.UsuarioId, caja.SucursalId, caja.Id, AccionControlada.ConfigurarTienda);
            await envios.ReanudarAsync(db, caja, s.UsuarioId, s.Nota);
            lectura.LeerAhora();
            return await PantallaAsync(db, envios, lectura, s.CajaId);
        });
    }

    /// <summary>Como qué caja de eleventa devuelve la caja del POS que lo pide (el turno abierto de ESA caja de allá es el suyo).</summary>
    private static async Task<(ServidorEleventa Servidor, CajaEnEleventa Caja)> DestinoAsync(PosDbContext db, OpcionesEleventa opciones, Guid? cajaDelPos) =>
        await opciones.ParaEscribirAsync(db, cajaDelPos) ?? throw new InvalidOperationException("Esta caja no manda a eleventa: los tickets de eleventa se devuelven en eleventa.");

    /// <summary>Un ticket que mandó esta caja se devuelve con su venta de aquí, no como uno de eleventa.</summary>
    private static async Task NoEsDeEstaCajaAsync(PosDbContext db, TicketLeido t)
    {
        if (await db.EnviosAEleventa.AnyAsync(e => e.Tipo == TipoEnvioEleventa.Venta && e.TicketEleventa == t.Id))
            throw new InvalidOperationException("Ese ticket es de esta caja: búscalo con el folio de la caja.");
    }

    private static async Task<ComprobanteDevolucionDto> ComprobanteAsync(PosDbContext db, DevolucionDeEleventa d, OpcionesTicket opciones)
    {
        var caja = await db.Cajas.FindAsync(d.CajaId);
        var nombres = await db.Usuarios.Where(u => u.Id == d.UsuarioId || u.Id == d.AutorizoId).ToDictionaryAsync(u => u.Id, u => u.Nombre);
        var encabezado = (await ApiConfiguracion.ConfiguracionAsync(db, d.SucursalId, opciones)).RenglonesEncabezado;
        var lineas = d.Articulos.Select(a =>
        {
            var leido = d.Ticket.FirstOrDefault(x => x.Id == a.ArticuloEleventa);
            return new LineaTicketDto(a.Cantidad.ToString("0.###", CultureInfo.InvariantCulture), a.Nombre,
                (long)Math.Round((leido?.Precio ?? 0) * 100, MidpointRounding.AwayFromZero), a.ImporteCentavos);
        }).ToList();
        return new ComprobanteDevolucionDto($"{d.Folio} (eleventa, {d.CajaNombre})", false, d.TotalCentavos, d.ReembolsoEfectivoCentavos, d.Motivo,
            HoraMexico.ALocal(d.FechaUtc), caja!.Nombre, nombres[d.UsuarioId], d.AutorizoId is { } a ? nombres.GetValueOrDefault(a) : null, lineas, encabezado,
            d.RedondeoCentavos);
    }

    /// <summary>
    /// Lo que quedó por revisar (de la bandeja y lo de eleventa que no se pudo pasar a su venta) y lo que conviene saber:
    /// lo que espera para irse a eleventa y por qué, los folios repetidos y lo que vio la lectura de cada pocos minutos.
    /// </summary>
    /// <param name="cajaDelPos">La caja que la pide: el aviso del turno de otro cajero es solo el de su eleventa.</param>
    /// <summary>
    /// Cuántas ventas «a mano» ya revisadas enseña la pantalla (las últimas revisadas), y hasta cuándo: una semana después de revisarla se
    /// puede volver a decidir ahí.
    /// </summary>
    internal const int AManoRevisadasEnLaPantalla = 10;

    internal static readonly TimeSpan AManoRevisadasPorDias = TimeSpan.FromDays(7);

    internal static async Task<PuenteEleventaDto> PantallaAsync(PosDbContext db, EnvioVentasEleventa envios, LecturaEleventa lectura, Guid? cajaDelPos = null)
    {
        var estado = await envios.EstadoAsync(db);
        var porRevisar = new List<PorRevisarEleventaDto>();
        foreach (var e in estado.PorAtender.Where(e => e.Estado == EstadoEnvioEleventa.PorRevisar))
        {
            // Una devolución de aquí de un ticket que está en eleventa: al marcarla se elige cuál es su anotación allá.
            var eligeAnotacion = e.Tipo is TipoEnvioEleventa.Devolucion or TipoEnvioEleventa.Cancelacion
                && await db.EnviosAEleventa.FindAsync(e.Id) is { } envio && await DevolucionesConEleventa.PorAnotarAsync(db, envio) is not null;
            // Una recepción: sus productos, para quitar el que eleventa ya no tiene.
            var recepcion = e.Tipo == TipoEnvioEleventa.Recepcion
                ? (await RecepcionesParaEleventa.ProductosAsync(db, e.Id)).Select(p => new ProductoDeRecepcionDto(p.Variante, p.Nombre, p.SeQuita)).ToList()
                : null;
            porRevisar.Add(new PorRevisarEleventaDto(e.Id, null, e.Descripcion, e.FechaLocal, e.TotalCentavos, e.Error ?? "", eligeAnotacion, recepcion));
        }
        // Las recepciones que siguen en la bandeja esperando algo que no se arregla solo (el interruptor apagado, el alta de un producto): con sus
        // salidas, para no tener que prenderlo para capturarlas a mano (revisión de #305).
        // Sin el puente escribiendo, la bandeja no corre y nada lo dice: también salen (revisión de #305).
        foreach (var e in estado.PorAtender.Where(e => e is { Tipo: TipoEnvioEleventa.Recepcion, Estado: EstadoEnvioEleventa.Pendiente }
                     && (!envios.EntraALaBandeja || e.Error is { } porque
                         && (porque.StartsWith(RecepcionesParaEleventa.Apagado, StringComparison.Ordinal) || porque.StartsWith(RecepcionesParaEleventa.EsperaElAlta, StringComparison.Ordinal)))))
            porRevisar.Add(new PorRevisarEleventaDto(e.Id, null, e.Descripcion, e.FechaLocal, e.TotalCentavos,
                e.Error ?? "El puente no le está escribiendo a eleventa: esta recepción espera en la bandeja.", false,
                (await RecepcionesParaEleventa.ProductosAsync(db, e.Id)).Select(p => new ProductoDeRecepcionDto(p.Variante, p.Nombre)).ToList(), Pendiente: true));
        var vueltas = await (from v in db.Set<DevolucionDesdeEleventa>().AsNoTracking()
                             join venta in db.Ventas.AsNoTracking() on v.VentaId equals venta.Id
                             where v.PorRevisar != null && v.RevisadaUtc == null
                             orderby v.DevueltaUtc
                             select new { v.Id, v.EsCancelacion, v.DevueltaUtc, v.TotalCentavos, v.PorRevisar, venta.Serie, venta.Folio }).ToListAsync();
        porRevisar.AddRange(vueltas.Select(v => new PorRevisarEleventaDto(null, v.Id,
            $"{(v.EsCancelacion ? "Cancelación" : "Devolución")} en eleventa de {Folios.Texto(v.Serie, v.Folio)}", HoraMexico.ALocal(v.DevueltaUtc), v.TotalCentavos,
            v.PorRevisar!)));
        // Las ventas «a mano» que el historial no pudo ligar a un solo ticket de eleventa (auditoría 2, D12).
        porRevisar.AddRange((await HistorialPorTramos.AManoSinDecidirAsync(db)).Select(v => new PorRevisarEleventaDto(null, null,
            $"Venta {v.Folio} anotada a mano", HoraMexico.ALocal(v.PagadaUtc), v.CobradoCentavos, HistorialPorTramos.PorRevisarAMano, AManoId: v.VentaId)));
        // Y las ya revisadas (las más nuevas), para volver a decidir si hace falta.
        var revisadas = (await HistorialPorTramos.AManoRevisadasAsync(db, db.Reloj.GetUtcNow().UtcDateTime - AManoRevisadasPorDias, AManoRevisadasEnLaPantalla)).Select(r => new AManoRevisadaDto(r.Venta.VentaId,
            $"Venta {r.Venta.Folio} anotada a mano", HoraMexico.ALocal(r.Venta.PagadaUtc), r.Venta.CobradoCentavos,
            r.Elegido is { } elegido ? $"Es el ticket #{r.Candidatos.FirstOrDefault(c => c.Id == elegido)?.Folio ?? elegido} de eleventa" : "Ninguna es")).ToList();

        var avisos = new List<string>();
        if (estado.Problema is { } problema)
            avisos.Add(problema);
        var porMandar = 0;
        // Con «Escribir» apagado lo que quedó en la bandeja no se manda solo, y sin un error nada lo decía (auditoría 2, A11-52).
        if (estado.Pendientes > 0 && !envios.EntraALaBandeja)
        {
            avisos.Add(CajasDelPuente.QuedaronEnLaBandeja(estado.Pendientes));
            porMandar = estado.Pendientes;
        }
        else if (estado.Pendientes > 0 && (estado.PorAtender.FirstOrDefault(e => e.Estado == EstadoEnvioEleventa.Pendiente)?.Error ?? estado.UltimoError) is { } espera)
        {
            avisos.Add($"{estado.Pendientes} por mandar a eleventa: {espera}");
            porMandar = estado.Pendientes;
        }
        if (estado.FoliosRepetidos > 0)
            avisos.Add($"{estado.FoliosRepetidos} {(estado.FoliosRepetidos == 1 ? "ticket tiene" : "tickets tienen")} un folio que otra caja de eleventa "
                + "repitió: se reimprimen con el folio de la caja.");
        foreach (var aviso in lectura.Estado.Avisos.Keys.Where(a => a is TurnosDelPiloto.AvisoDosTurnos or TurnosDelPiloto.AvisoTurnoNoEsta))
            avisos.Add(aviso);
        // El turno propio: el turno del POS en eleventa lleva más de la cuenta abierto (algún turno de aquí sigue sin su corte).
        if (await TurnoPropioEnEleventa.AvisoAsync(db, db.Reloj.GetUtcNow().UtcDateTime) is { } turnoPropio)
            avisos.Add(turnoPropio);
        // Eleventa se actualizó a una versión de su base en la que el puente no se probó: no se le escribe (auditoría 2, A11-54).
        if (envios.VersionSinProbarTexto() is { } version)
            avisos.Add(version);
        // Si lo último que fue a eleventa quedó en el turno de otro cajero (revisión del PR #144).
        if (envios.AvisoDelTurno(cajaDelPos) is { } turnoDeOtro)
            avisos.Add(turnoDeOtro);
        // Los respaldos de eleventa: si el puente se detuvo, y si espera al respaldo del día.
        var detenido = await RestauracionDeEleventa.DetencionAsync(db) is { } detencion
            ? detencion.Pruebas.StartsWith(RestauracionDeEleventa.CambioLaBase, StringComparison.Ordinal)
                ? $"Detenido desde el {HoraMexico.ALocal(detencion.DetectadaUtc):dd/MM HH:mm}: {detencion.Pruebas} La caja sigue vendiendo."
                : $"Detenido desde el {HoraMexico.ALocal(detencion.DetectadaUtc):dd/MM HH:mm}: eleventa ya no tiene lo que le mandó la caja 2 (¿se restauró un "
                + $"respaldo?): {detencion.Pruebas.Replace("\n", "; ")}. No se le manda nada ni se aplica su lectura; la caja sigue vendiendo. Revisa eleventa "
                + "y reanuda: lo que se perdió allá queda por revisar, para anotarlo a mano."
            : null;
        // La lectura lleva varias vueltas sin poder leer: se vende con lo último que se leyó. Detenido ya lo dice.
        if (detenido is null && lectura.AvisoSinLeer() is { } sinLeer)
            avisos.Add(sinLeer);
        var atorado = envios.Atorado(estado) is { } a ? new AtoradoEnEleventaDto(a.Id, a.Descripcion, a.FechaLocal, a.TotalCentavos, a.Intentos) : null;
        return new PuenteEleventaDto(porRevisar.OrderBy(p => p.FechaLocal).ToList(), avisos, detenido, envios.EstadoDelRespaldo(), envios.DetalleDelRespaldo(), atorado, porMandar,
            revisadas);
    }
}
