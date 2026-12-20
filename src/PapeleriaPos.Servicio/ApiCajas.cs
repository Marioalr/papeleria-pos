using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Datos;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Nucleo.Configuracion;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Control;
using PapeleriaPos.Nucleo.Turnos;
using PapeleriaPos.Nucleo.Usuarios;
using PapeleriaPos.Nucleo.Ventas;
using PapeleriaPos.Servicio.Telegram;

namespace PapeleriaPos.Servicio;

/// <summary>Varias cajas (entrega 3): saber si el servicio está vivo, dar de alta un equipo como caja y quitarlo.</summary>
public static partial class ApiCajas
{
    internal static readonly string Version =
        typeof(ApiCajas).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "0";

    internal static readonly string VersionMayor = Version.Split('.', '-')[0] is { Length: > 0 } mayor ? mayor : "0";

    public static void MapearApiCajas(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api").ConErrores();

        // Abierto: la caja lo usa para encontrar el servicio en la red y, después, como latido.
        // Con el piloto con eleventa: la caja solo ofrece el efectivo, y el corte se hace en eleventa.
        api.MapGet("/estado", async (PosDbContext db, ModoPrueba prueba, OpcionesEleventa eleventa, RevisionAlArrancar revision, HttpContext http,
            PresenciaCajas presencia, VersionesDeLaCopia versionesCopia, OpcionesInstalacion instalacion, IEspacioEnDisco disco, ServicioRespaldos respaldos,
            Guid? caja, int? porSubir, int? conError, string? reloj, int? lenta) =>
        {
            // En su latido, la caja dice lo que tiene por subir de cuando estuvo sin conexión (entrega 6): el corte del día
            // espera a que suba. Solo de sí misma (con su llave) o desde la PC del servicio.
            var deSiMisma = caja is { } id
                && (http.Items.TryGetValue(SeguridadCajas.CajaDeLaLlave, out var deLaLlave)
                    ? deLaLlave is Guid propia && propia == id
                    : SeguridadCajas.EsLaMismaPc(http));
            var ahora = db.Reloj.GetUtcNow().UtcDateTime;
            if (deSiMisma && porSubir is { } cuantas)
                presencia.Bandeja(caja!.Value, cuantas, conError ?? 0, ahora);
            // El latido con historia (auditoría 2, 2G: la marca de 15 minutos por la bandeja), con el reloj de la caja. Cuenta solo el de una
            // caja de ahora, de sí misma y no por el HTTP de la red: una caja de antes no tiene sesión que esquivar, y nadie más hace que una
            // caja parezca a la vista. Y solo con la red buena y algo en la bandeja (lo que no ha subido; lo que no pudo subir se queda
            // aparte y no la saca de en línea): ahí trabaja por la bandeja con la caja principal a la vista. Con «lenta» la bandeja se usa
            // con razón, y con la bandeja vacía lo que hace va en línea: no cuenta y corta el tramo (revisión C1 del #369). Un reloj a más
            // de un día del de aquí, tampoco: dejaría tramos en el futuro que harían olvidar los de hoy (nota N1 del #369).
            if (deSiMisma && !SeguridadCajas.PorElHttpDeLaRed(http) && RelojDeLaCaja(reloj) is { } suReloj)
                presencia.Latio(caja!.Value, suReloj, porLaBandeja: lenta != 1 && porSubir > 0 && (suReloj - ahora).Duration() <= PresenciaCajas.RelojLejos);
            // Las versiones, de memoria (entrega 5, parte 2): con ellas la caja sabe si pedir lo que cambió.
            var versiones = await versionesCopia.ActualesAsync();
            // La red vista desde aquí (si hay internet y si contesta el router): la franja de las cajas (la red de la tienda en el POS).
            var red = http.RequestServices.GetService<VigiaDeLaRed>()?.Estado;
            // La versión exacta y los nombres de las sucursales solo se entregan con llave de caja, desde la página interna o desde esta misma PC (auditoría 2, A6-19).
            var autorizado = http.Items.ContainsKey(SeguridadCajas.CajaDeLaLlave) || EsDeLaPagina(http) || SeguridadCajas.DesdeEstaPc(http);
            List<string> sucursales = autorizado ? await db.Sucursales.OrderBy(s => s.Nombre).Select(s => s.Nombre).ToListAsync() : [];
            // La base nueva (2026-10-31), sin sucursal ni usuarios: la caja de esta PC pide la tienda. Con sucursal, sin otra consulta.
            var tiendaNueva = (autorizado ? sucursales.Count == 0 : !await db.Sucursales.AnyAsync()) && !await db.Usuarios.AnyAsync();
            // El puerto TLS en que de verdad escucha (auditoría 2, 2G): solo para la frase de la franja de una caja que no entra por él.
            var cifrado = http.RequestServices.GetService<IServer>() is { } servidor ? PuertoCifrado.Escuchando(servidor) : null;
            return new EstadoServicioDto("Papelería POS", autorizado ? Version : VersionMayor, sucursales, versiones.Catalogo, prueba.Activo, versiones.Credito, eleventa.SoloEfectivo,
                revision.Aviso, versiones.Existencias, versiones.Base, versiones.Formato, red, tiendaNueva, instalacion.UnaSolaCaja,
                revision.AvisoSinRevisar ?? respaldos.Aviso ?? EspacioEnDisco.Aviso(disco.Libre(respaldos.Carpeta)) ?? respaldos.AvisoSegunda,
                eleventa.SinEscribir ? await CajasDelPuente.AvisoSinEscribirAsync(db) : await CajasDelPuente.AvisoSinSuCajaAsync(eleventa, db, caja),
                eleventa.ConTurnoPropio, cifrado);
        });

        // Sin llave desde la red (auditoría 2, A6-19): la mudanza pregunta si esta PC trabaja con la misma tienda sin recibir los nombres de sus sucursales.
        api.MapPost("/estado/tienda", async (SolicitudTiendaEstado s, PosDbContext db) =>
        {
            var sucursales = await db.Sucursales.OrderBy(x => x.Nombre).Select(x => x.Nombre).ToListAsync();
            if (sucursales.Count == 0 || !await db.Usuarios.AnyAsync())
                return new TiendaEstadoDto(false);
            var normal = string.Join(";", string.Join("; ", sucursales).Split(';').Select(p => p.Trim()).Where(p => p.Length > 0)).ToUpperInvariant();
            if (normal.Length == 0)
                return new TiendaEstadoDto(false);
            var esperada = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(normal)));
            var recibida = (s.Huella ?? "").Trim().ToLowerInvariant();
            return new TiendaEstadoDto(CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(recibida), Encoding.UTF8.GetBytes(esperada)));
        });

        // Abierto, pero solo contesta con el PIN del dueño: qué sucursales y cajas hay para elegir. A quien está de baja o no tiene
        // PIN, lo mismo que a un usuario que no existe (IdentificarAsync, revisión del PR #144): sin la llave de una caja, escribiendo
        // usuarios no se sabe quién es de la tienda. Sin tienda todavía, a esperar a que se cree en la caja principal; con «La única
        // caja», solo desde esta PC (2026-10-31).
        api.MapPost("/alta/opciones", async (SolicitudCredenciales s, PosDbContext db, OpcionesInstalacion instalacion, IntentosPorAparato intentos, HttpContext http) =>
        {
            SoloEstaPcSiEsLaUnica(instalacion, http);
            var sucursales = await db.Sucursales.OrderBy(x => x.Nombre).ToListAsync();
            if (sucursales.Count == 0)
                throw new RechazoConCodigo(TiendaNueva.TerminaEnLaPrincipal, TiendaNueva.CodigoTerminaEnLaPrincipal, StatusCodes.Status409Conflict);
            // El permiso y la bitácora, en la sucursal de esta instalación (el servidor central, paso 1), no en la primera. Va primero en
            // la lista: es la que la caja que se da de alta propone. Primero se identifica a quien llama, aunque la base no diga de qué
            // sucursal es (con varias y sin la fila, lo que el arranque avisa): entonces el renglón va a la primera por nombre, y la
            // lista sale sin una primero (revisión del PR #265).
            var propia = await IdentidadDeLaInstalacion.SucursalAsync(db);
            await IdentificarPorAparatoAsync(new ServicioControl(db), intentos, http, s.Usuario, s.Pin, propia ?? sucursales[0].Id);
            var cajas = await db.Cajas.Where(c => c.Activa).OrderBy(c => c.Serie).ToListAsync();
            return sucursales.OrderByDescending(x => x.Id == propia).Select(x => new SucursalAltaDto(x.Id, x.Nombre,
                cajas.Where(c => c.SucursalId == x.Id).Select(c => new CajaAltaDto(c.Id, c.Nombre, c.Serie, c.Equipo)).ToList())).ToList();
        });

        // El tipo de equipo va en la dirección («?tipo=caja» o «?tipo=celular»; auditoría 2, 2G): queda en la huella de su llave. Sin él,
        // el alta se rechaza: nunca se toma uno por omisión (un equipo de antes no lo manda, y se le dice que se actualice).
        api.MapPost("/alta", async (SolicitudAltaCaja s, string? tipo, PosDbContext db, LlavesDeCajas llaves, Lazy<LlaveDelServicio> llaveDelServicio,
            OpcionesInstalacion instalacion, IntentosPorAparato intentos, HttpContext http, PresenciaCajas presencia) =>
        {
            var tipoDeEquipo = TipoDelAlta(tipo);
            SoloEstaPcSiEsLaUnica(instalacion, http);
            if (!await db.Sucursales.AnyAsync())
                throw new RechazoConCodigo(TiendaNueva.TerminaEnLaPrincipal, TiendaNueva.CodigoTerminaEnLaPrincipal, StatusCodes.Status409Conflict);
            // Antes del PIN (auditoría, 2026-11-04): con una sucursal inventada el renglón no se podía guardar y se perdía el intento, y
            // el mensaje decía cuál era el PIN bueno, sin bloqueo.
            var sucursal = await db.Sucursales.FindAsync(s.SucursalId) ?? throw new InvalidOperationException("La sucursal no existe.");
            var control = new ServicioControl(db);
            var dueno = await IdentificarPorAparatoAsync(control, intentos, http, s.Usuario, s.Pin, s.SucursalId);

            Caja caja;
            if (s.CajaId is { } cajaId)
            {
                caja = await db.Cajas.SingleOrDefaultAsync(c => c.Id == cajaId && c.SucursalId == s.SucursalId && c.Activa)
                    ?? throw new InvalidOperationException("La caja no existe.");
                // Otra PC como esta caja: la de antes ya no entra, y lo que tenga por subir se quedaría allá (auditoría 2, A3-54).
                if (caja.TieneEquipo)
                    RevisarLoQueTienePorSubir(presencia, caja, s.Confirmado);
            }
            else if (SeguridadCajas.EsLaMismaPc(http) && !string.IsNullOrWhiteSpace(s.Nombre)
                && !await db.Cajas.AnyAsync(c => c.SucursalId == s.SucursalId && c.Serie == Folios.SinLetra))
            {
                // La caja de la PC del servicio es la principal (la sucursal 2: una sola PC con eleventa, 2026-11-22): no lleva letra, sus
                // folios salen sin ella siempre, así que no se le pide. La que mande una caja de antes no se usa.
                caja = new Caja { SucursalId = s.SucursalId, Nombre = s.Nombre.Trim(), Serie = Folios.SinLetra, EsPrincipal = true };
                db.Cajas.Add(caja);
            }
            else
            {
                var nombre = s.Nombre?.Trim();
                var serie = s.Serie?.Trim().ToUpperInvariant();
                if (string.IsNullOrEmpty(nombre) || serie is null || !SerieValida().IsMatch(serie))
                    throw new ArgumentException("Escribe el nombre de la caja y su letra para cuando cobre sin conexión: de 1 a 3 letras (B, C…).");
                if (await db.Cajas.AnyAsync(c => c.SucursalId == s.SucursalId && c.Serie == serie))
                    throw new InvalidOperationException($"La serie {serie} ya es de otra caja.");
                // La de lo que la caja principal cobra sin conexión (D7, 2026-12-03): sus tickets la llevan.
                if (serie == Folios.PrincipalSinConexion)
                    throw new InvalidOperationException($"La serie {serie} es la de la caja principal cuando cobra sin conexión: usa otra letra.");
                // La de una caja que ya no la tiene (la A de la caja principal, antes de que sus folios salieran sin letra, 2026-11-22): sus
                // tickets de antes la llevan, y los de la caja nueva se confundirían con ellos.
                if (await db.Ventas.AnyAsync(v => v.SucursalId == s.SucursalId && v.Serie == serie))
                    throw new InvalidOperationException($"La serie {serie} ya salió en tickets de antes: usa otra letra.");
                caja = new Caja { SucursalId = s.SucursalId, Nombre = nombre, Serie = serie };
                db.Cajas.Add(caja);
            }

            var anterior = caja.Equipo;
            var llave = caja.DarDeAlta(s.Equipo, db.Reloj.GetUtcNow().UtcDateTime, tipoDeEquipo);
            control.Registrar(s.SucursalId, caja.Id, dueno.Id, AccionControlada.AdministrarCajas,
                $"Dio de alta el equipo «{caja.Equipo}» como {caja.Nombre}" + (anterior is null ? "" : $" (reemplaza a «{anterior}»)"));
            await db.SaveChangesAsync();
            // La llave de antes de esta caja (otra PC) ya no entra.
            llaves.Olvidar();
            // Con la llave pública del servicio: la caja la recuerda y no se cambia sola a otro que no firme con ella.
            return new AltaCajaDto(new CajaDto(caja.Id, caja.Nombre, caja.Serie, sucursal.Id, sucursal.Nombre, caja.Equipo), llave,
                llaveDelServicio.Value.Publica);
        });

        // La tienda que empieza de cero (la instalación desde cero, 2026-10-31): en una base sin sucursal ni usuarios, la caja de esta
        // misma PC crea la sucursal con su ticket, la cuenta del dueño (la primera, con todos los permisos) y se da de alta, todo en una
        // transacción. Desde otra PC no: el PIN no pasa por la red ni por el instalador, y esa PC espera a que se termine aquí. Creada la
        // tienda, ya no se puede otra vez. Contesta lo mismo que el alta, y la sesión del dueño, que acaba de escribir su PIN.
        api.MapPost("/alta/tienda-nueva", async (SolicitudTiendaNueva s, PosDbContext db, LlavesDeCajas llaves, Lazy<LlaveDelServicio> llaveDelServicio,
            HttpContext http, ILoggerFactory registros, LecturaEleventa lectura, SesionesDeLaTienda sesiones) =>
        {
            if (!await RegistroTiendaNueva.EsNuevaAsync(db))
                throw new RechazoConCodigo(TiendaNueva.YaExiste, TiendaNueva.CodigoYaExiste, StatusCodes.Status409Conflict);
            if (!SeguridadCajas.EsLaMismaPc(http))
                throw new RechazoConCodigo(TiendaNueva.TerminaEnLaPrincipal, TiendaNueva.CodigoTerminaEnLaPrincipal, StatusCodes.Status403Forbidden);
            RegistroTiendaNueva.Creada creada;
            try
            {
                creada = await new RegistroTiendaNueva(db).CrearAsync(s);
            }
            catch (TiendaYaCreada)
            {
                // Otra la creó mientras esta esperaba el candado de la base: lo mismo que a una que llega después.
                throw new RechazoConCodigo(TiendaNueva.YaExiste, TiendaNueva.CodigoYaExiste, StatusCodes.Status409Conflict);
            }
            var (sucursal, duenio, caja, llave) = creada;
            // La llave de la caja nueva entra al momento, y con el puente (Eleventa:Activo) eleventa se lee ya: la tienda nueva es la que llena.
            llaves.Olvidar();
            lectura.LeerAhora();
            registros.CreateLogger("TiendaNueva").LogInformation("Tienda nueva: la sucursal «{Sucursal}», la primera cuenta y {Caja} (la caja principal, folios sin letra) en «{Equipo}».",
                sucursal.Nombre, caja.Nombre, caja.Equipo);
            var alta = new AltaCajaDto(new CajaDto(caja.Id, caja.Nombre, caja.Serie, sucursal.Id, sucursal.Nombre, caja.Equipo), llave,
                llaveDelServicio.Value.Publica);
            var sesion = await new ServicioControl(db).SesionAsync(duenio, sucursal.Id);
            // Su sesión en el servicio, como al entrar con su ficha (auditoría 2, 2G): ya puso su PIN nuevo, de 6 cifras.
            ApiSesion.Abrir(http, sesiones, sesion, duenio.PinHash, s.Pin, SesionesDeLaTienda.Uso.Caja, deLaCajaNueva: llave);
            return new TiendaNuevaDto(alta, sesion);
        });

        // Con llave, pero desde cualquier caja: quien entró con «Dar de alta y quitar cajas» quita el equipo de otra (una PC
        // robada o reemplazada; la Configuración nueva, entrega 7), con su PIN otra vez (auditoría 2, A6-10, lo mínimo), y nunca con la
        // llave del celular.
        api.MapPost("/cajas/{id:guid}/quitar-equipo", async (Guid id, SolicitudQuitarEquipo s, PosDbContext db, LlavesDeCajas llaves, PresenciaCajas presencia) =>
        {
            var caja = await db.Cajas.FindAsync(id) ?? throw new InvalidOperationException("La caja no existe.");
            var control = new ServicioControl(db);
            await control.ExigirDeLaSesionAsync(s.UsuarioId, caja.SucursalId, caja.Id, AccionControlada.AdministrarCajas);
            if (!caja.TieneEquipo)
                throw new InvalidOperationException($"{caja.Nombre} no tiene equipo dado de alta.");
            // Lo que tiene por subir, antes del PIN: así el PIN se revisa una sola vez, cuando ya se confirmó (auditoría 2, A3-54).
            RevisarLoQueTienePorSubir(presencia, caja, s.Confirmado);
            // El PIN después de saber que hay qué quitar; sin PIN (una caja de antes) no cuenta como intento.
            if (string.IsNullOrWhiteSpace(s.Pin))
                throw new RechazoConCodigo(RechazosDeQuitarEquipo.EscribeTuPin, RechazosDeQuitarEquipo.Pin);
            try
            {
                await control.ConfirmarPinAsync(s.UsuarioId, s.Pin, caja.SucursalId, caja.Id, AccionControlada.AdministrarCajas,
                    $"quitar el equipo «{caja.Equipo}» de {caja.Nombre}");
            }
            catch (InvalidOperationException ex) when (ex is not (RechazoConCodigo or PermisoRequerido))
            {
                throw new RechazoConCodigo(ex.Message, RechazosDeQuitarEquipo.Pin);
            }
            control.Registrar(caja.SucursalId, caja.Id, s.UsuarioId, AccionControlada.AdministrarCajas, $"Quitó el equipo «{caja.Equipo}» de {caja.Nombre}");
            caja.QuitarEquipo();
            await db.SaveChangesAsync();
            llaves.Olvidar();
            return Results.NoContent();
        }).SinLaLlaveDelCelular();
    }

    /// <summary>Lo que se le dice a un equipo que da de alta sin decir su tipo (uno de antes de 2G).</summary>
    public const string ActualizaEsteEquipo = "Actualiza este equipo para darlo de alta: la caja principal ya solo da de alta cifrado.";

    /// <summary>El código de <see cref="ActualizaEsteEquipo"/>: la caja y la app viejas enseñan el mensaje tal cual.</summary>
    public const string CodigoActualizaEsteEquipo = "actualiza-este-equipo";

    /// <summary>El tipo de equipo que dijo el alta; sin él, o con otro, el alta se rechaza.</summary>
    private static TipoEquipo TipoDelAlta(string? tipo) => tipo?.Trim().ToLowerInvariant() switch
    {
        "caja" => TipoEquipo.Caja,
        "celular" => TipoEquipo.Celular,
        _ => throw new RechazoConCodigo(ActualizaEsteEquipo, CodigoActualizaEsteEquipo),
    };

    /// <summary>
    /// La hora de la caja en su latido (ISO 8601, en UTC: <c>reloj=</c>), para el latido con historia (2G); vacía si no la dice (una caja de
    /// antes) o no se entiende: entonces ese latido no cuenta para la marca de la bandeja.
    /// </summary>
    private static DateTime? RelojDeLaCaja(string? reloj) =>
        DateTime.TryParse(reloj, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var hora)
            ? DateTime.SpecifyKind(hora, DateTimeKind.Utc)
            : null;

    /// <summary>
    /// Quitar o reemplazar la PC de una caja que, en su último latido, dijo que tenía algo por subir de cuando estuvo sin conexión (auditoría 2,
    /// A3-54): eso se quedaría en esa PC sin camino (su llave ya no entra). Se dice, y con <paramref name="confirmado"/> se hace igual: la PC
    /// pudo dañarse o perderse, y lo que tenía ya no va a subir.
    /// </summary>
    private static void RevisarLoQueTienePorSubir(PresenciaCajas presencia, Caja caja, bool confirmado)
    {
        if (confirmado || presencia.Foto().GetValueOrDefault(caja.Id) is not { PorSubir: var porSubir, ConError: var conError, BandejaUtc: { } dicho }
            || (porSubir ?? 0) + (conError ?? 0) == 0)
            return;
        var cuantas = (porSubir ?? 0) + (conError ?? 0);
        throw new RechazoConCodigo(
            $"{caja.Nombre} dijo a las {Nucleo.HoraMexico.ALocal(dicho):HH:mm} que tiene {cuantas} {(cuantas == 1 ? "cosa" : "cosas")} por subir de cuando estuvo "
            + $"sin conexión{(conError is > 0 ? $" ({conError} no pudieron subir)" : "")}. Si se quita su PC, eso se queda allá y ya no sube: primero que "
            + "se conecte y lo suba. Para hacerlo de todos modos, confírmalo otra vez.",
            SolicitudQuitarEquipo.CodigoPorSubir, StatusCodes.Status409Conflict);
    }

    /// <summary>El PIN del alta, con la cuenta de los malos de este aparato (<see cref="IntentosPorAparato"/>).</summary>
    private static async Task<Usuario> IdentificarPorAparatoAsync(ServicioControl control, IntentosPorAparato intentos, HttpContext http, string usuario, string pin, Guid sucursalId)
    {
        var aparato = IntentosPorAparato.DeLaConexion(http);
        if (!intentos.Intentar(aparato))
            throw new InvalidOperationException(FichasEntrada.DemasiadosIntentosDelAparato);
        try
        {
            var quien = await control.IdentificarAsync(usuario, pin, sucursalId, AccionControlada.AdministrarCajas);
            intentos.FueBueno(aparato);
            // Quien da de alta administra: con un PIN de antes de la red cifrada (o de menos cifras), solo desde esta misma PC, que es el
            // arranque de la caja principal (auditoría 2, 2G, decisión 2, b). Desde otro equipo, ese PIN no abre nada.
            if (!SeguridadCajas.DesdeEstaPc(http) && PinDeQuienAdministra.PorCambiar(true, quien.PinHash, pin))
                throw new RechazoConCodigo(PinDeQuienAdministra.PonloEnLaPrincipal, PinDeQuienAdministra.CodigoPonloEnLaPrincipal, StatusCodes.Status403Forbidden);
            return quien;
        }
        catch (InvalidOperationException)
        {
            await intentos.FueMaloAsync(aparato, usuario);
            throw;
        }
    }

    /// <summary>
    /// «La única caja» (servicio.json, 2026-10-31): las cajas solo se dan de alta desde esta PC; a otra se le dice por qué y cómo se
    /// cambia (con el instalador).
    /// </summary>
    private static void SoloEstaPcSiEsLaUnica(OpcionesInstalacion instalacion, HttpContext http)
    {
        if (instalacion.UnaSolaCaja && !SeguridadCajas.EsLaMismaPc(http))
            throw new RechazoConCodigo(TiendaNueva.UnaSolaCaja, TiendaNueva.CodigoUnaSolaCaja, StatusCodes.Status403Forbidden);
    }

    private static bool EsDeLaPagina(HttpContext http) =>
        http.Request.Headers[SeguridadCajas.Encabezado].ToString() is { Length: > 0 } llave
        && http.RequestServices.GetService<ConexionCaja>()?.LlaveDeLaPagina is { } propia
        && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(propia), Encoding.UTF8.GetBytes(llave));

    private sealed record SolicitudTiendaEstado(string? Huella);

    private sealed record TiendaEstadoDto(bool Misma);

    [GeneratedRegex("^[A-Z]{1,3}$")]
    private static partial Regex SerieValida();
}
