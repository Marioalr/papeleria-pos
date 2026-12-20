using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PapeleriaPos.Datos;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Configuracion;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Control;
using PapeleriaPos.Nucleo.Turnos;
using PapeleriaPos.Nucleo.Usuarios;
using PapeleriaPos.Servicio.Excel;

namespace PapeleriaPos.Servicio;

/// <summary>
/// Errores de negocio para el cajero: 400 con el mensaje, 403 cuando lo detiene una regla, o 409 cuando una solicitud repite su Id
/// con otro contenido.
/// </summary>
public static class ErroresApi
{
    public static RouteGroupBuilder ConErrores(this RouteGroupBuilder grupo) =>
        grupo.AddEndpointFilter(async (contexto, siguiente) =>
        {
            try
            {
                return await siguiente(contexto);
            }
            catch (PermisoRequerido ex)
            {
                var codigo = ex.Nivel == NivelPermiso.RequiereAutorizacion ? "requiere-autorizacion" : "no-permitido";
                return Results.Json(new ErrorDto(ex.Message, codigo), statusCode: StatusCodes.Status403Forbidden);
            }
            catch (SolicitudDistinta ex)
            {
                // El mismo Id con otro contenido: no es un reintento (revisión del PR #138).
                return Results.Json(new ErrorDto(ex.Message, SolicitudDistinta.Codigo), statusCode: StatusCodes.Status409Conflict);
            }
            catch (AutorizacionYaNoSirve ex)
            {
                return Results.BadRequest(new ErrorDto(ex.Message, ex.Codigo));
            }
            catch (RechazoConCodigo ex)
            {
                // Lo que la caja reconoce por su código, sin leer el mensaje (la tienda nueva, «La única caja»; 2026-10-31).
                return Results.Json(new ErrorDto(ex.Message, ex.Codigo), statusCode: ex.Estado);
            }
            catch (InterruptorApagado ex)
            {
                // No se guardó: el interruptor con eleventa ya no está prendido. La pantalla ofrece prenderlo otra vez (terminar el puente, M8).
                return Results.Json(new ErrorDto(ex.Message, TextosDelInterruptor.CodigoApagado), statusCode: StatusCodes.Status409Conflict);
            }
            catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or FormatException)
            {
                return Results.BadRequest(new ErrorDto(ParaLaCaja(ex, contexto.HttpContext.RequestServices.GetService<ILoggerFactory>()?.CreateLogger("PapeleriaPos.Servicio.Errores"))));
            }
        }).AddEndpointFilterFactory(SesionEnLasRutas.Fabrica); // Quien hace la acción es quien entró (auditoría 2, 2G).

    /// <summary>
    /// Lo que la cajera lee de un error. Los nuestros son reglas de la tienda: tal cual, sin el « (Parameter …)» que les agrega
    /// ArgumentException. Los del marco («Sequence contains no elements») son errores de programa: van al registro y ella lee qué hacer.
    /// </summary>
    public static string ParaLaCaja(Exception ex, ILogger? registro)
    {
        if (ex.Source?.StartsWith("PapeleriaPos", StringComparison.Ordinal) == false)
        {
            registro?.LogError(ex, "Error del programa contestado a la caja");
            return "Algo falló al hacer esto y quedó anotado. Vuelve a intentarlo; si sigue igual, avísale al dueño.";
        }
        return ex is ArgumentException { ParamName: { } parametro } ? ex.Message.Replace($" (Parameter '{parametro}')", "", StringComparison.Ordinal) : ex.Message;
    }
}

/// <summary>Un «no» con su código para la caja (<see cref="ErrorDto.Codigo"/>) y su estado HTTP: lo contesta <see cref="ErroresApi.ConErrores"/>.</summary>
public sealed class RechazoConCodigo(string mensaje, string codigo, int estado = StatusCodes.Status400BadRequest) : InvalidOperationException(mensaje)
{
    public string Codigo { get; } = codigo;
    public int Estado { get; } = estado;
}

/// <summary>Permisos, autorizaciones, bitácora y efectivo en caja (entrega 2; los permisos por usuario, entrega 1).</summary>
public static class ApiControl
{
    public static void MapearApiControl(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api").ConErrores().SoloSuCaja();

        api.MapPost("/permisos", async (SolicitudPermiso s, PosDbContext db) =>
        {
            var decision = await new ServicioControl(db).EvaluarAsync(s.UsuarioId, s.SucursalId, s.Accion, s.MontoCentavos);
            return new DecisionDto(decision.Nivel, decision.PideMotivo);
        });

        // Todo lo que puede quien entró, en una sola consulta: la caja pinta sus pestañas, teclas y candados con esto. Al entrar
        // ya viene en la sesión; esto queda para pedirlo otra vez (y para una caja de antes).
        api.MapGet("/usuarios/{usuarioId:guid}/permisos", async (Guid usuarioId, Guid sucursalId, PosDbContext db) =>
        {
            var usuarios = await new ServicioControl(db).UsuariosQueEntranAsync(sucursalId);
            var usuario = usuarios.SingleOrDefault(u => u.Id == usuarioId) ?? throw new ArgumentException("Ese usuario no está activo en esta sucursal.");
            return Permisos.DeLaSesion(usuario.Permisos, usuarios, usuario.Id);
        });

        // Quién puede hacer algo, por su nombre (de quien puede menos a quien puede todo), para decírselo a quien no lo tiene:
        // en Clientes, «Límite de crédito: lo cambia Dueño de prueba», como el corte dice quién lo hace (entrega 8).
        api.MapGet("/sucursales/{sucursalId:guid}/quienes-pueden", async (Guid sucursalId, string accion, PosDbContext db) =>
            Enum.TryParse<AccionControlada>(accion, ignoreCase: true, out var a) && Enum.IsDefined(a)
                ? Results.Ok(await new ServicioControl(db).QuienesPuedenAsync(sucursalId, a))
                : Results.BadRequest(new ErrorDto($"No hay un permiso «{accion}».")));

        api.MapPost("/autorizaciones", async (SolicitudAutorizacion s, PosDbContext db, HttpContext http) =>
        {
            var autorizacion = await new ServicioControl(db).AutorizarAsync(s.Accion, s.SucursalId, s.CajaId, s.SolicitanteId, s.Usuario, s.Pin, s.MontoCentavos, s.Detalle,
                sinPinDeAntes: !SeguridadCajas.SinDireccionDeLasPruebas(http), porElHttpDeLaRed: SeguridadCajas.PorElHttpDeLaRed(http));
            var nombre = await db.Usuarios.Where(u => u.Id == autorizacion.AutorizadorId).Select(u => u.Nombre).SingleAsync();
            return new AutorizacionDto(autorizacion.Id, autorizacion.VenceUtc, nombre);
        });

        // Solo lo que el servicio no puede ver por sí mismo: quitar un producto antes de cobrar.
        api.MapPost("/bitacora", async (SolicitudBitacora s, PosDbContext db) =>
        {
            if (s.Accion != AccionControlada.QuitarProducto)
                throw new ArgumentException("Esa acción la registra el servicio al hacerla.");
            await new ServicioControl(db).RequerirAsync(s.UsuarioId, s.SucursalId, s.CajaId, s.Accion, s.MontoCentavos, s.Detalle);
            await db.SaveChangesAsync();
            return Results.Ok();
        });

        // Si ya hay que hacer un retiro, sin decir cuánto debería haber (auditoría 2, A9-54: el corte es a ciegas). Va lo que una caja de
        // antes necesita para pedir el retiro: el límite si ya se llegó a él, o cero; nunca lo esperado.
        api.MapGet("/turnos/{turnoId:guid}/efectivo", async (Guid turnoId, PosDbContext db) =>
        {
            var (esperado, limite) = await new RegistroCaja(db).EfectivoAsync(turnoId);
            return new EfectivoCajaDto(limite is { } tope && esperado >= tope ? tope : 0, limite);
        });

        // «Para revisar hoy» (auditoría 2, A9-50; D6): lo del día por persona, junto al corte del día y para quien lo ve. Los costos, solo
        // para quien tiene «Ver costos, utilidad y margen» (A0-02).
        api.MapGet("/cajas/{cajaId:guid}/corte-del-dia/para-revisar", async (Guid cajaId, Guid usuarioId, DateOnly? fecha, PosDbContext db) =>
        {
            var caja = await db.Cajas.FindAsync(cajaId) ?? throw new InvalidOperationException("La caja no existe.");
            var control = new ServicioControl(db);
            await control.ExigirAsync(usuarioId, caja.SucursalId, AccionControlada.CorteDelDia, "El corte del día lo ve quien tiene ese permiso.");
            var hoy = new RegistroCorteDelDia(db).Hoy;
            if (fecha > hoy)
                throw new InvalidOperationException(RegistroCorteDelDia.TodaviaNoLlega);
            return await new RegistroParaRevisar(db).ArmarAsync(caja.SucursalId, fecha ?? hoy, await control.PuedeAsync(usuarioId, AccionControlada.VerUtilidad));
        });

        // La bitácora de la sucursal de esa caja, para quien entró con «Consultar la bitácora» (sin volver a escribir su PIN).
        api.MapGet("/cajas/{cajaId:guid}/bitacora", async (
            Guid cajaId, Guid usuarioId, DateOnly desde, DateOnly hasta, PosDbContext db,
            AccionControlada? accion = null, Guid? personaId = null, bool soloSinUsuario = false) =>
            (await ConsultarBitacoraAsync(cajaId, usuarioId, desde, hasta, accion, personaId, soloSinUsuario, db, conPersonasYTotales: false)).Registros);

        // La bitácora con filtros, personas del periodo y totales (auditoría 2, A9-57).
        api.MapGet("/cajas/{cajaId:guid}/bitacora/consulta", async (
            Guid cajaId, Guid usuarioId, DateOnly desde, DateOnly hasta, PosDbContext db,
            AccionControlada? accion = null, Guid? personaId = null, bool soloSinUsuario = false) =>
            await ConsultarBitacoraAsync(cajaId, usuarioId, desde, hasta, accion, personaId, soloSinUsuario, db, conPersonasYTotales: true));

        // Lo completo de un renglón de la bitácora que cambió muchas cosas a la vez (una importación de Excel: cada producto con lo de
        // antes y lo que quedó), en Excel. Para quien entró con «Consultar la bitácora».
        api.MapGet("/cajas/{cajaId:guid}/bitacora/{bitacoraId:guid}/excel", async (Guid cajaId, Guid bitacoraId, Guid usuarioId, PosDbContext db) =>
        {
            var caja = await db.Cajas.AsNoTracking().SingleOrDefaultAsync(c => c.Id == cajaId) ?? throw new InvalidOperationException("La caja no existe.");
            await new ServicioControl(db).ExigirParaVerAsync(usuarioId, caja.SucursalId, AccionControlada.ConsultarBitacora);
            if (await new RegistroProductosEnExcel(db).DetalleAsync(bitacoraId, caja.SucursalId) is not { } hallado)
                return Results.NotFound(new ErrorDto("Ese renglón de la bitácora no trae lo que cambió."));
            var quien = await QuienExporta.DeAsync(db, caja.SucursalId, usuarioId);
            var cuando = HoraMexico.ALocal(hallado.Renglon.FechaUtc);
            return ApiReportes.Excel(ExcelDeImportacion.Armar(hallado.Detalle, quien, hallado.Renglon.Detalle, cuando), ArchivosDeReportes.Importacion(cuando));
        });
    }

    /// <summary>
    /// Movimiento de efectivo: lo valida el control, se guarda y regresa el comprobante para imprimir. En el piloto de la
    /// caja 2 también entra a la bandeja hacia eleventa, junto con el movimiento, y se manda ya.
    /// </summary>
    public static async Task<ComprobanteMovimientoDto> MovimientoAsync(
        Guid turnoId, SolicitudMovimiento s, PosDbContext db, OpcionesTicket opciones, EnvioVentasEleventa eleventa)
    {
        var movimiento = await new RegistroCaja(db).RegistrarMovimientoAsync(turnoId, s.Tipo, s.MontoCentavos, s.Motivo, s.UsuarioId, s.Id,
            aEleventa: eleventa.EntraALaBandeja);
        eleventa.Despertar();
        var turno = await db.Turnos.FindAsync(turnoId);
        var caja = await db.Cajas.FindAsync(turno!.CajaId);
        var usuario = await db.Usuarios.Where(u => u.Id == s.UsuarioId).Select(u => u.Nombre).SingleAsync();
        var encabezado = (await ApiConfiguracion.ConfiguracionAsync(db, turno.SucursalId, opciones)).RenglonesEncabezado;
        return new ComprobanteMovimientoDto(movimiento.Id.ToString()[^6..].ToUpperInvariant(), movimiento.Tipo, movimiento.MontoCentavos,
            movimiento.Motivo, HoraMexico.ALocal(movimiento.FechaUtc), caja!.Nombre, usuario, encabezado);
    }

    private static async Task<ConsultaBitacoraDto> ConsultarBitacoraAsync(
        Guid cajaId, Guid usuarioId, DateOnly desde, DateOnly hasta, AccionControlada? accion, Guid? personaId, bool soloSinUsuario,
        PosDbContext db, bool conPersonasYTotales)
    {
        var caja = await db.Cajas.AsNoTracking().SingleOrDefaultAsync(c => c.Id == cajaId) ?? throw new InvalidOperationException("La caja no existe.");
        if (hasta < desde)
            throw new ArgumentException("La fecha «hasta» va después de «desde».");
        var control = new ServicioControl(db);
        await control.ExigirParaVerAsync(usuarioId, caja.SucursalId, AccionControlada.ConsultarBitacora);
        var desdeUtc = HoraMexico.AUtc(desde.ToDateTime(TimeOnly.MinValue));
        var hastaUtc = HoraMexico.AUtc(hasta.AddDays(1).ToDateTime(TimeOnly.MinValue));
        var registros = await control.ConsultarAsync(caja.SucursalId, desdeUtc, hastaUtc, accion, personaId, soloSinUsuario);
        // Los que traen lo completo de lo que cambiaron (las importaciones de Excel): son pocos, se leen todos. La marca de la bandeja (2G)
        // también lleva su detalle (de qué turno es), pero no un Excel.
        var conDetalle = (await db.DetallesBitacora.AsNoTracking().Where(d => d.Tipo == DetalleBitacora.ImportacionDeExcel).Select(d => d.BitacoraId)
            .ToListAsync()).ToHashSet();
        // Sin «Ver costos, utilidad y margen», sin los costos: ni el monto que es un costo ni los que dice el texto (auditoría 2, A0-02).
        var conCostos = await control.PuedeAsync(usuarioId, AccionControlada.VerUtilidad);
        var dtos = registros.Select(r => new BitacoraDto(HoraMexico.ALocal(r.Registro.FechaUtc), r.Usuario, r.Registro.Accion,
            conCostos ? r.Registro.Detalle : CostosEnLaBitacora.SinCostos(r.Registro.Detalle),
            conCostos || !CostosEnLaBitacora.MontoEsCosto(r.Registro.Accion) ? r.Registro.MontoCentavos : null,
            r.Autorizo, r.Registro.Resultado, r.Registro.Id, conDetalle.Contains(r.Registro.Id))).ToList();
        if (!conPersonasYTotales)
            return new ConsultaBitacoraDto(dtos, [], dtos.Count, 0);

        var personas = await control.PersonasEnBitacoraAsync(caja.SucursalId, desdeUtc, hastaUtc);
        int totalRegistros;
        long totalMontoCentavos;
        if (dtos.Count < BitacoraDto.Tope)
        {
            totalRegistros = dtos.Count;
            totalMontoCentavos = dtos.Sum(r => r.MontoCentavos ?? 0);
        }
        else
        {
            var todos = await db.Bitacora.AsNoTracking()
                .Where(b => b.SucursalId == caja.SucursalId && b.FechaUtc >= desdeUtc && b.FechaUtc < hastaUtc)
                .Where(b => accion == null || b.Accion == accion)
                .Where(b => soloSinUsuario ? (b.UsuarioId == null && b.AutorizoId == null)
                    : (personaId == null || b.UsuarioId == personaId || b.AutorizoId == personaId))
                .Select(b => new { b.Accion, b.MontoCentavos })
                .ToListAsync();
            totalRegistros = todos.Count;
            totalMontoCentavos = todos.Sum(b => conCostos || !CostosEnLaBitacora.MontoEsCosto(b.Accion) ? b.MontoCentavos ?? 0 : 0);
        }
        return new ConsultaBitacoraDto(dtos, personas, totalRegistros, totalMontoCentavos);
    }
}
