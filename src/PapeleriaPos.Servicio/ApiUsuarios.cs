using PapeleriaPos.Datos;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Control;

namespace PapeleriaPos.Servicio;

/// <summary>
/// «Usuarios y permisos» (entrega 1): los usuarios, sus permisos y los de defecto, para quien entró a esa caja con
/// «Usuarios y permisos» (<see cref="RegistroUsuarios"/>). Cada cambio regresa la lista completa, para pintarla otra vez.
/// <para>
/// Auditoría 2 (A6-10, lo mínimo; D1): cada cambio trae otra vez el PIN de quien entró (<c>PinDeQuienEntro</c>), como restaurar un
/// respaldo o enlazar el central: con una llave de caja y el id de alguien ya no se cambian PIN ni permisos. Ver la lista no lo pide. Y la
/// llave del celular no entra aquí (<see cref="SeguridadCajas.SinLaLlaveDelCelular{TBuilder}"/>).
/// </para>
/// </summary>
public static class ApiUsuarios
{
    /// <summary>Lo que se intentó, para la bitácora del PIN malo: «PIN incorrecto al cambiar usuarios y permisos».</summary>
    private const string Que = "cambiar usuarios y permisos";

    public static void MapearApiUsuarios(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/cajas/{cajaId:guid}/usuarios-y-permisos").ConErrores().SoloSuCaja().SinLaLlaveDelCelular();

        // usuarioId: quien entró a la caja.
        api.MapGet("/", (Guid cajaId, Guid usuarioId, PosDbContext db) => new RegistroUsuarios(db).ListarAsync(cajaId, usuarioId));

        api.MapGet("/defecto", (Guid cajaId, Guid usuarioId, PosDbContext db) => new RegistroUsuarios(db).PermisosAsync(cajaId, usuarioId, null));

        api.MapGet("/{id:guid}", (Guid cajaId, Guid id, Guid usuarioId, PosDbContext db) => new RegistroUsuarios(db).PermisosAsync(cajaId, usuarioId, id));

        api.MapPut("/defecto", async (Guid cajaId, SolicitudPermisoUsuario s, PosDbContext db) =>
        {
            await ConfirmarAsync(db, cajaId, s.UsuarioId, s.PinDeQuienEntro);
            return await new RegistroUsuarios(db).CambiarAsync(cajaId, null, s);
        });

        // Un permiso de quien administra (A6-18) a quien entró con un PIN de cajero le cierra la sesión en la siguiente petición: al entrar
        // otra vez, la caja le pide el de 6 cifras (SesionesDeLaTienda.RevisarLosPinAsync).
        api.MapPut("/{id:guid}", async (Guid cajaId, Guid id, SolicitudPermisoUsuario s, PosDbContext db, SesionesDeLaTienda sesiones) =>
        {
            await ConfirmarAsync(db, cajaId, s.UsuarioId, s.PinDeQuienEntro);
            var lista = await new RegistroUsuarios(db).CambiarAsync(cajaId, id, s);
            sesiones.RevisarEnLaSiguiente();
            return lista;
        });

        api.MapPost("/{id:guid}/copiar", async (Guid cajaId, Guid id, SolicitudCopiarPermisos s, PosDbContext db, SesionesDeLaTienda sesiones) =>
        {
            await ConfirmarAsync(db, cajaId, s.UsuarioId, s.PinDeQuienEntro);
            var lista = await new RegistroUsuarios(db).CopiarAsync(cajaId, id, s);
            sesiones.RevisarEnLaSiguiente();
            return lista;
        });

        api.MapPost("/{id:guid}/todos", async (Guid cajaId, Guid id, SolicitudUsuarios s, PosDbContext db, SesionesDeLaTienda sesiones) =>
        {
            await ConfirmarAsync(db, cajaId, s.UsuarioId, s.PinDeQuienEntro);
            var lista = await new RegistroUsuarios(db).TodosAsync(cajaId, id, s);
            sesiones.RevisarEnLaSiguiente();
            return lista;
        });

        api.MapPost("/{id:guid}/defecto", async (Guid cajaId, Guid id, SolicitudUsuarios s, PosDbContext db, SesionesDeLaTienda sesiones) =>
        {
            await ConfirmarAsync(db, cajaId, s.UsuarioId, s.PinDeQuienEntro);
            var lista = await new RegistroUsuarios(db).DeDefectoAsync(cajaId, id, s);
            sesiones.RevisarEnLaSiguiente();
            return lista;
        });

        api.MapPost("/usuarios", async (Guid cajaId, SolicitudNuevoUsuario s, PosDbContext db) =>
        {
            await ConfirmarAsync(db, cajaId, s.UsuarioId, s.PinDeQuienEntro);
            return await new RegistroUsuarios(db).NuevoAsync(cajaId, s);
        });

        // Cambiarle el PIN a alguien, o darlo de baja, cierra sus sesiones al momento (auditoría 2, 2G); la de quien lo hace, no.
        api.MapPut("/{id:guid}/pin", async (Guid cajaId, Guid id, SolicitudPinUsuario s, PosDbContext db, SesionesDeLaTienda sesiones, HttpContext http) =>
        {
            await ConfirmarAsync(db, cajaId, s.UsuarioId, s.PinDeQuienEntro);
            var lista = await new RegistroUsuarios(db).CambiarPinAsync(cajaId, id, s);
            sesiones.CerrarDe(id, excepto: http.Request.Headers[SesionesDeLaTienda.Encabezado].ToString());
            return lista;
        });

        api.MapPut("/{id:guid}/activo", async (Guid cajaId, Guid id, SolicitudActivarUsuario s, PosDbContext db, SesionesDeLaTienda sesiones) =>
        {
            await ConfirmarAsync(db, cajaId, s.UsuarioId, s.PinDeQuienEntro);
            var lista = await new RegistroUsuarios(db).ActivarAsync(cajaId, id, s);
            if (!s.Activo)
                sesiones.CerrarDe(id);
            return lista;
        });
    }

    /// <summary>
    /// Antes de cada cambio: primero el permiso (sin él, ni se revisa el PIN), luego el PIN de quien entró, con los mismos intentos que al
    /// entrar (<see cref="ServicioControl.ConfirmarPinAsync"/>). Sin PIN no se cuenta un intento: es una caja de antes, que no lo pide.
    /// </summary>
    private static async Task ConfirmarAsync(PosDbContext db, Guid cajaId, Guid usuarioId, string? pin)
    {
        var caja = await new RegistroUsuarios(db).ExigirParaCambiarAsync(cajaId, usuarioId);
        if (string.IsNullOrWhiteSpace(pin))
            throw new RechazoConCodigo(RechazosDeUsuarios.EscribeTuPin, RechazosDeUsuarios.Pin);
        try
        {
            await new ServicioControl(db).ConfirmarPinAsync(usuarioId, pin, caja.SucursalId, caja.Id, AccionControlada.EditarReglas, Que);
        }
        catch (InvalidOperationException ex) when (ex is not (RechazoConCodigo or PermisoRequerido))
        {
            throw new RechazoConCodigo(ex.Message, RechazosDeUsuarios.Pin);
        }
    }
}
