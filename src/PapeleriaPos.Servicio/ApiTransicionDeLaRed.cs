using PapeleriaPos.Datos;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Control;

namespace PapeleriaPos.Servicio;

/// <summary>
/// La transición a la red cifrada en Configuración › Cajas (auditoría 2, 2G; docs/propuestas/sesion-y-tls.md, decisión 6): quién falta, y
/// «Cerrar el HTTP de la red» antes del plazo, con el PIN de quien tiene «Dar de alta y quitar cajas».
/// </summary>
public static class ApiTransicionDeLaRed
{
    public static void MapearApiTransicionDeLaRed(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api").ConErrores();

        api.MapGet("/red-cifrada/transicion", async (PosDbContext db, TransicionDeLaRed transicion) =>
        {
            var sinCifrar = (await CierreDeLaRed.DeAntesAsync(db)).OrderBy(c => c.Serie)
                .Select(c => new EquipoSinCifrarDto(c.Id, c.Nombre, c.Equipo, c.EsPrincipal)).ToList();
            var etapa = transicion.EtapaA(db.Reloj.GetUtcNow().UtcDateTime) switch
            {
                TransicionDeLaRed.Etapa.Abierta => "abierta",
                TransicionDeLaRed.Etapa.Cerrada => "cerrada",
                _ => "sin-empezar",
            };
            return new TransicionDeLaRedDto(etapa, transicion.InicioUtc, transicion.SeCierraUtc, transicion.CerradaUtc, sinCifrar);
        });

        // Lo cierra quien tiene «Dar de alta y quitar cajas», con su PIN otra vez (como «Quitar el equipo»), y nunca con la llave del celular.
        api.MapPost("/red-cifrada/cerrar", async (SolicitudCerrarLaRed s, HttpContext http, PosDbContext db, CierreDeLaRed cierre) =>
        {
            if (!http.Items.TryGetValue(SeguridadCajas.CajaDeLaLlave, out var deLaLlave) || deLaLlave is not Guid cajaId
                || await db.Cajas.FindAsync(cajaId) is not { } caja)
                throw new RechazoConCodigo("Esto se hace desde una caja dada de alta.", "caja-sin-alta", StatusCodes.Status401Unauthorized);
            var control = new ServicioControl(db);
            await control.ExigirDeLaSesionAsync(s.UsuarioId, caja.SucursalId, caja.Id, AccionControlada.AdministrarCajas);
            if (string.IsNullOrWhiteSpace(s.Pin))
                throw new RechazoConCodigo("Escribe tu PIN para cerrar el HTTP de la red.", RechazosDeQuitarEquipo.Pin);
            try
            {
                await control.ConfirmarPinAsync(s.UsuarioId, s.Pin, caja.SucursalId, caja.Id, AccionControlada.AdministrarCajas,
                    "cerrar el HTTP de la red");
            }
            catch (InvalidOperationException ex) when (ex is not (RechazoConCodigo or PermisoRequerido))
            {
                throw new RechazoConCodigo(ex.Message, RechazosDeQuitarEquipo.Pin);
            }
            control.Registrar(caja.SucursalId, caja.Id, s.UsuarioId, AccionControlada.AdministrarCajas, "Cerró el HTTP de la red");
            var quitados = await cierre.CerrarAsync(db, conLaPrincipal: false, "se cerró el HTTP de la red desde Configuración", s.UsuarioId);
            return new LaRedCerradaDto(quitados);
        }).SinLaLlaveDelCelular();
    }
}
