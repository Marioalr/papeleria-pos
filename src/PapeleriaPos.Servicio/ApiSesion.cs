using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Datos;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Control;
using PapeleriaPos.Nucleo.Usuarios;

namespace PapeleriaPos.Servicio;

/// <summary>
/// La sesión en el servicio (auditoría 2, R4 y A6-17; docs/propuestas/sesion-y-tls.md, decisión 4): abrirla al entrar con el PIN, salir, y
/// el PIN de quien entró. Quien administra con un PIN de antes de la red cifrada (o de menos de 6 cifras, A6-18) solo entra en la caja
/// principal, desde esta misma PC, y lo primero que hace ahí es poner el nuevo.
/// </summary>
public static class ApiSesion
{
    /// <summary>Quien entró pone su PIN (después de <c>/api</c>).</summary>
    public const string RutaMiPin = "/cajas/{cajaId:guid}/sesion/pin";

    /// <summary>El código de lo que solo se hace desde esta misma PC.</summary>
    public const string CodigoSoloEnEstaPc = "solo-en-esta-pc";

    public static void MapearApiSesion(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api").ConErrores().SoloSuCaja();

        // Salir: cierra la sesión que trae la petición. No trae persona: el filtro no la pide.
        api.MapPost("/sesion/salir", (HttpContext http, SesionesDeLaTienda sesiones) =>
        {
            sesiones.Cerrar(http.Request.Headers[SesionesDeLaTienda.Encabezado].ToString());
            return Results.NoContent();
        });

        // El PIN de quien entró, con su sesión: quien administra, el nuevo de 6 cifras antes de cualquier otra cosa (distinto del de antes);
        // un cajero, cuando quiera. Cierra sus otras sesiones; la de esta caja sigue.
        api.MapPost(RutaMiPin, async (Guid cajaId, SolicitudMiPin s, HttpContext http, PosDbContext db, SesionesDeLaTienda sesiones) =>
        {
            var sesion = http.Request.Headers[SesionesDeLaTienda.Encabezado].ToString();
            // Por el HTTP de la red no: ahí el filtro no revisa la sesión (las cajas de antes), y esto no pide más que el id.
            if (!SeguridadCajas.SinDireccionDeLasPruebas(http) && !http.Items.ContainsKey(SesionEnLasRutas.SesionDeLaPeticion))
                throw new RechazoConCodigo("Esto se hace con tu sesión, por la red cifrada o en la caja principal.", ApiLlavesDeLosEquipos.SoloCifrado,
                    StatusCodes.Status403Forbidden);
            var caja = await db.Cajas.AsNoTracking().SingleOrDefaultAsync(c => c.Id == cajaId) ?? throw new InvalidOperationException("La caja no existe.");
            var usuario = await db.Usuarios.SingleOrDefaultAsync(u => u.Id == s.UsuarioId && u.Activo)
                ?? throw new InvalidOperationException("El usuario no existe o está dado de baja.");
            var control = new ServicioControl(db);
            var administra = Administra(await control.SesionAsync(usuario, caja.SucursalId));
            if (PinDeQuienAdministra.Revisar(s.Pin, s.PinOtraVez, administra, usuario.PinHash) is { } mal)
                throw new ArgumentException(mal);
            usuario.EstablecerPin(s.Pin);
            control.Registrar(caja.SucursalId, caja.Id, usuario.Id, AccionControlada.EditarReglas, $"{usuario.Nombre} cambió su PIN");
            await db.SaveChangesAsync();
            sesiones.CerrarDe(usuario.Id, excepto: sesion);
            sesiones.PinPuesto(sesion, usuario.PinHash, administra && !PinDeQuienAdministra.PorCambiar(true, usuario.PinHash, s.Pin));
            return Results.NoContent();
        });
    }

    /// <summary>Si la petición es la de poner el PIN de quien entró (lo único que puede hacer quien administra con un PIN de antes).</summary>
    public static bool EsPonerMiPin(HttpContext http) =>
        HttpMethods.IsPost(http.Request.Method) && http.GetEndpoint() is RouteEndpoint ruta
        && string.Equals(ruta.RoutePattern.RawText, "/api" + RutaMiPin, StringComparison.OrdinalIgnoreCase);

    /// <summary>Si con esa sesión administra (A6-18): tiene «Usuarios y permisos», «Dar de alta y quitar cajas» o «Configuración de la tienda».</summary>
    public static bool Administra(SesionDto sesion) => PinDeQuienAdministra.Acciones.Any(sesion.Puede);

    /// <summary>
    /// Al entrar con el PIN bueno: abre la sesión y la pone en la cabecera de la respuesta, solo por TLS o desde esta misma PC (nunca por el
    /// HTTP de la red: por ahí entra una caja de antes, y le basta lo de hoy). Quien administra con un PIN de antes solo entra desde esta
    /// misma PC, y su sesión solo sirve para poner el nuevo. Regresa el rechazo, o null si entra.
    /// </summary>
    /// <param name="deLaCajaNueva">
    /// La llave de la caja que se acaba de dar de alta en esta misma petición (la tienda nueva): la sesión va con ella, que es con la que la
    /// caja hace lo demás, y no con la de la petición, que todavía no tenía.
    /// </param>
    public static IResult? Abrir(HttpContext http, SesionesDeLaTienda sesiones, SesionDto quien, string pinHash, string pinTecleado,
        SesionesDeLaTienda.Uso uso, string? deLaCajaNueva = null)
    {
        var estaPc = SeguridadCajas.DesdeEstaPc(http);
        // Sin dirección en el anfitrión de las pruebas (del mismo proceso): como desde esta PC, pero sin pedir el PIN nuevo. Tampoco en el
        // modo de prueba, cuya base es de prueba.
        // Por el HTTP de la red solo entran los cajeros: quien administra, en una caja actualizada (decisión 2, b).
        if (SeguridadCajas.PorElHttpDeLaRed(http) && Administra(quien))
            return Results.Json(new ErrorDto(PinDeQuienAdministra.ActualizaEstaCaja, PinDeQuienAdministra.CodigoActualizaEstaCaja),
                statusCode: StatusCodes.Status403Forbidden);
        var exenta = SeguridadCajas.SinDireccionDeLasPruebas(http) || http.RequestServices.GetService<ModoPrueba>()?.Activo == true;
        var porCambiar = !exenta && PinDeQuienAdministra.PorCambiar(Administra(quien), pinHash, pinTecleado);
        if (porCambiar && !estaPc)
            return Results.Json(new ErrorDto(PinDeQuienAdministra.PonloEnLaPrincipal, PinDeQuienAdministra.CodigoPonloEnLaPrincipal),
                statusCode: StatusCodes.Status403Forbidden);
        if (!http.Request.IsHttps && !estaPc)
            return null;
        var llave = deLaCajaNueva ?? http.Request.Headers[SeguridadCajas.Encabezado].ToString();
        // Con la llave de una caja, una sola sesión; con la de la página (la caja en el navegador y el conteo), una por circuito.
        var deUnaCaja = deLaCajaNueva is not null || http.Items.ContainsKey(SeguridadCajas.CajaDeLaLlave);
        var sesion = sesiones.Abrir(quien.UsuarioId, SesionesDeLaTienda.HuellaDeLaLlave(llave), uso, unaPorLlave: deUnaCaja, pinHash, porCambiar,
            pinDeQuienAdministra: exenta || !PinDeQuienAdministra.PorCambiar(true, pinHash, pinTecleado));
        http.Response.Headers[SesionesDeLaTienda.Encabezado] = sesion;
        if (porCambiar)
            http.Response.Headers[SesionesDeLaTienda.EncabezadoPinNuevo] = "1";
        return null;
    }
}
