using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Datos;
using PapeleriaPos.Nucleo.Central;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Control;

namespace PapeleriaPos.Servicio.Central;

/// <summary>
/// Lo de la tarjeta «Central» de Configuración, en la tienda (docs/propuestas/central-subida-y-cuadre.md, «El enlace en la tienda»): cómo va
/// la subida, enlazar con la dirección y el código, desenlazar y reintentar. Todo con «Configuración de la tienda», de quien entró a la caja.
/// La llave nunca sale de aquí: ni a la caja, ni al registro, ni a la bitácora.
/// <para>
/// Enlazar es mandarle toda la tienda a otra máquina (auditoría 2, AD-01). Por eso: estas rutas solo existen con el central encendido en
/// esta PC (<see cref="EnlaceConElCentral.ClaveActivo"/>, apagado de fábrica); se enlaza solo desde la ventana de la caja principal, en la PC
/// del servicio (<see cref="DesdeLaPrincipal"/>), nunca con la llave del celular ni de otra caja; quien enlaza vuelve a escribir su PIN, como
/// al restaurar un respaldo; la dirección es la IP de NetBird del central o una con <c>https://</c> y un certificado válido
/// (<see cref="Direccion"/>); y enlazar o desenlazar deja un aviso en el «!» de todas las cajas. Desenlazar y reintentar, también solo desde la
/// ventana de la caja principal (auditoría 2, la llave del celular sin administración), y desenlazar con el PIN otra vez.
/// </para>
/// </summary>
public static class ApiCentralDeLaTienda
{
    /// <summary>A quien quiere enlazar desde otro lado que la ventana de la caja principal en la PC del servicio.</summary>
    public const string SoloLaPrincipal = "Se enlaza desde la caja principal, en la PC del servicio, con tu PIN: no desde otra caja, el celular ni el navegador.";

    /// <summary>El código de <see cref="SoloLaPrincipal"/> y de <see cref="SoloLaPrincipalLoDemas"/>.</summary>
    public const string CodigoSoloLaPrincipal = RechazosDelEnlace.SoloLaPrincipal;

    /// <summary>A quien quiere desenlazar o reintentar desde otro lado que la ventana de la caja principal en la PC del servicio.</summary>
    public const string SoloLaPrincipalLoDemas =
        "Se desenlaza y se reintenta desde la caja principal, en la PC del servicio: no desde otra caja, el celular ni el navegador.";

    /// <summary>Desenlazar sin el PIN (una caja de antes, que no lo pide): no cuenta como intento.</summary>
    public const string EscribeTuPinParaDesenlazar = "Escribe tu PIN para desenlazar. Si esta caja no te lo pide, actualízala.";

    /// <summary>
    /// La clave de los avisos de enlazar y desenlazar (módulo «central»), aparte de los de la subida (<see cref="SubidaAlCentral.Avisos"/>):
    /// desenlazar no los quita. Cada vez, uno nuevo; nadie los quita a mano, y se van solos a los <see cref="AvisoDelEnlaceDura"/>.
    /// </summary>
    public const string AvisosDelEnlace = "enlace:";

    /// <summary>Lo que dura a la vista el aviso de enlazar o desenlazar: alcanza un fin de semana.</summary>
    public static readonly TimeSpan AvisoDelEnlaceDura = TimeSpan.FromDays(3);

    /// <summary>
    /// Retira los avisos de enlazar o desenlazar que ya cumplieron <see cref="AvisoDelEnlaceDura"/>. No guarda: lo guarda quien llama. Regresa
    /// cuántos retiró.
    /// </summary>
    public static async Task<int> QuitarAvisosViejosDelEnlaceAsync(PosDbContext db, DateTime ahoraUtc, CancellationToken ct = default)
    {
        var limite = ahoraUtc - AvisoDelEnlaceDura;
        var viejos = await db.Avisos.Where(a => a.Modulo == Nucleo.Avisos.ModulosDeAvisos.Central.Clave && a.RetiradoUtc == null
            && a.Clave.StartsWith(AvisosDelEnlace) && a.DesdeUtc <= limite).ToListAsync(ct);
        foreach (var aviso in viejos)
            aviso.RetiradoUtc = ahoraUtc;
        return viejos.Count;
    }

    /// <summary>
    /// Las rutas de la tarjeta, solo con el central encendido en esta PC (<see cref="EnlaceConElCentral.ClaveActivo"/>): una sucursal sin
    /// central no las tiene (contestan 404, o 405 a un POST, y la Configuración no enseña la tarjeta).
    /// </summary>
    public static void MapearApiCentralDeLaTienda(this IEndpointRouteBuilder app)
    {
        if (!EnlaceConElCentral.Activo(app.ServiceProvider.GetRequiredService<IConfiguration>()))
            return;
        var api = app.MapGroup("/api/cajas/{cajaId:guid}/central").ConErrores().SoloSuCaja();

        api.MapGet("", async (Guid cajaId, Guid usuarioId, HttpContext http, PosDbContext db, EnlaceConElCentral enlace, SubidaAlCentral subida,
            CancellationToken ct) =>
        {
            var caja = await ExigirAsync(db, cajaId, usuarioId, ct);
            return await EstadoAsync(db, enlace, subida, ct, DesdeLaPrincipal(http, caja));
        });

        api.MapPost("/enlace", async (Guid cajaId, SolicitudEnlaceDelCentral s, HttpContext http, PosDbContext db, EnlaceConElCentral enlace,
            SubidaAlCentral subida, CanalAlCentral canal, ModoPrueba prueba, IConfiguration configuracion, TimeProvider reloj, CancellationToken ct) =>
        {
            var caja = await ExigirAsync(db, cajaId, s.UsuarioId, ct);
            var control = new ServicioControl(db);
            // Antes que nada más: desde otro lado no se revisa ni la dirección ni el PIN. El intento queda en la bitácora, con la caja de la llave.
            await ExigirLaPrincipalAsync(http, db, caja, s.UsuarioId, "enlazar con el central", SoloLaPrincipal, ct);
            if (prueba.Activo)
                throw new InvalidOperationException("En el modo de prueba no se enlaza con el central: su base no es la de la tienda.");
            // La dirección antes del PIN: escribirla mal no gasta un intento. El PIN antes de hablarle al central: sin él, el código no se gasta.
            Uri direccion;
            try
            {
                direccion = Direccion(s.Direccion);
            }
            catch (ArgumentException ex)
            {
                throw new RechazoConCodigo(ex.Message, RechazosDelEnlace.Direccion);
            }
            try
            {
                await control.ConfirmarPinAsync(s.UsuarioId, s.Pin, caja.SucursalId, caja.Id, AccionControlada.ConfigurarTienda,
                    $"enlazar con el central en {direccion}", ct);
            }
            catch (InvalidOperationException ex) when (ex is not RechazoConCodigo)
            {
                throw new RechazoConCodigo(ex.Message, RechazosDelEnlace.Pin);
            }
            var sucursal = await IdentidadDeLaInstalacion.SucursalAsync(db, ct)
                ?? throw new InvalidOperationException("La base todavía no dice de qué sucursal es: primero se termina de instalar.");
            var nombre = await db.Sucursales.Where(x => x.Id == sucursal).Select(x => x.Nombre).SingleAsync(ct);
            nombre = new string(nombre.Where(c => !char.IsControl(c)).ToArray()).Trim();
            if (nombre.Length > ContratoDeSubida.NombreDeSucursalMaximo)
                nombre = nombre[..ContratoDeSubida.NombreDeSucursalMaximo];
            var respuesta = await PedirLlaveAsync(canal, direccion, new PedidoDeEnlace(ContratoDeSubida.Protocolo, s.Codigo ?? "", sucursal, nombre), ct);
            // Lo que se guarda tiene que servir: con la llave y de esta sucursal.
            if (string.IsNullOrWhiteSpace(respuesta.Llave) || respuesta.Sucursal != sucursal)
                throw new InvalidOperationException($"En {direccion} contestó algo que no es un central de esta tienda: revisa la dirección.");
            var antes = enlace.LeerSinFallar().Enlace?.Direccion;
            enlace.Guardar(new EnlaceGuardado(direccion, respuesta.Llave, sucursal, reloj.GetUtcNow().UtcDateTime));
            // Los avisos de un enlace de antes («dejó de subir», «el enlace no sirve») ya no valen.
            await new RegistroAvisos(db).QuitarAsync(caja.SucursalId, Nucleo.Avisos.ModulosDeAvisos.Central.Clave, SubidaAlCentral.Avisos, ct: ct);
            control.Registrar(caja.SucursalId, caja.Id, s.UsuarioId, AccionControlada.ConfigurarTienda,
                $"Enlazó la sucursal con el central en {direccion}");
            await AvisarAsync(db, caja, s.UsuarioId, reloj, antes is not null && antes != direccion
                ? $"La tienda cambió de central: ahora sube a {direccion}"
                : $"La tienda se enlazó con el central en {direccion}",
                (antes is not null && antes != direccion ? $"Antes subía a {antes}. " : "")
                + "Desde ahora le sube todo lo de la tienda (ventas, clientes, cortes, inventario). Si no lo hizo alguien de la tienda, desenlázala en "
                + "Configuración › Central y avísale al dueño.", ct);
            await db.SaveChangesAsync(ct);
            if (EnlaceConElCentral.BandejaEncendida(configuracion, enlazada: true, prueba.Activo))
                await BandejaDelCentral.EncenderAsync(db, ct);
            // También si estaba detenida: enlazar otra vez es para que siga.
            subida.AlEnlazar();
            return await EstadoAsync(db, enlace, subida, ct, seEnlazaAqui: true);
        });

        api.MapPost("/desenlazar", async (Guid cajaId, SolicitudDelCentral s, HttpContext http, PosDbContext db, EnlaceConElCentral enlace,
            SubidaAlCentral subida, ModoPrueba prueba, IConfiguration configuracion, TimeProvider reloj, CancellationToken ct) =>
        {
            var caja = await ExigirAsync(db, cajaId, s.UsuarioId, ct);
            await ExigirLaPrincipalAsync(http, db, caja, s.UsuarioId, "desenlazar la sucursal del central", SoloLaPrincipalLoDemas, ct);
            // Desenlazar deja de subir y, al enlazar otra vez, se sube todo de nuevo: con el PIN de quien desenlaza, como al enlazar.
            if (string.IsNullOrWhiteSpace(s.Pin))
                throw new RechazoConCodigo(EscribeTuPinParaDesenlazar, RechazosDelEnlace.Pin);
            try
            {
                await new ServicioControl(db).ConfirmarPinAsync(s.UsuarioId, s.Pin, caja.SucursalId, caja.Id, AccionControlada.ConfigurarTienda,
                    "desenlazar la sucursal del central", ct);
            }
            catch (InvalidOperationException ex) when (ex is not RechazoConCodigo)
            {
                throw new RechazoConCodigo(ex.Message, RechazosDelEnlace.Pin);
            }
            var (antes, ilegible) = enlace.LeerSinFallar();
            if (antes is not null || ilegible || enlace.Danado)
            {
                enlace.Borrar();
                // Sus avisos («dejó de subir», «lleva un día sin subir», «el enlace no sirve») ya no valen.
                await new RegistroAvisos(db).QuitarAsync(caja.SucursalId, Nucleo.Avisos.ModulosDeAvisos.Central.Clave, SubidaAlCentral.Avisos, ct: ct);
                new ServicioControl(db).Registrar(caja.SucursalId, caja.Id, s.UsuarioId, AccionControlada.ConfigurarTienda,
                    antes is null ? "Desenlazó la sucursal del central (su enlace no se podía leer)" : $"Desenlazó la sucursal del central en {antes.Direccion}");
                await AvisarAsync(db, caja, s.UsuarioId, reloj,
                    antes is null ? "La tienda se desenlazó del central" : $"La tienda se desenlazó del central en {antes.Direccion}",
                    "Ya no le sube nada hasta que se enlace otra vez. Si no lo hizo alguien de la tienda, avísale al dueño.", ct);
                await db.SaveChangesAsync(ct);
            }
            if (!EnlaceConElCentral.BandejaEncendida(configuracion, enlazada: false, prueba.Activo))
                await BandejaDelCentral.ApagarAsync(db, ct);
            subida.AlDesenlazar();
            return await EstadoAsync(db, enlace, subida, ct, seEnlazaAqui: true);
        });

        api.MapPost("/reintentar", async (Guid cajaId, SolicitudDelCentral s, HttpContext http, PosDbContext db, EnlaceConElCentral enlace,
            SubidaAlCentral subida, CancellationToken ct) =>
        {
            var caja = await ExigirAsync(db, cajaId, s.UsuarioId, ct);
            await ExigirLaPrincipalAsync(http, db, caja, s.UsuarioId, "reintentar la subida al central", SoloLaPrincipalLoDemas, ct);
            subida.Reintentar();
            return await EstadoAsync(db, enlace, subida, ct, seEnlazaAqui: true);
        });
    }

    /// <summary>La caja, si quien entró tiene «Configuración de la tienda».</summary>
    private static async Task<Nucleo.Turnos.Caja> ExigirAsync(PosDbContext db, Guid cajaId, Guid usuarioId, CancellationToken ct)
    {
        var caja = await db.Cajas.AsNoTracking().SingleOrDefaultAsync(c => c.Id == cajaId, ct)
            ?? throw new InvalidOperationException("Esta caja no está dada de alta.");
        await new ServicioControl(db).ExigirDeLaSesionAsync(usuarioId, caja.SucursalId, caja.Id, AccionControlada.ConfigurarTienda, ct);
        return caja;
    }

    /// <summary>
    /// Si la petición viene de la ventana de la caja principal, en la PC del servicio: con la llave de su caja (no la del celular ni la de
    /// otra caja, ni la de la página del servicio, que se abre desde cualquier PC de la red y le habla al servicio desde esta misma), esa caja
    /// es la principal y la petición llega de esta misma PC. Lo último se apoya en la dirección 127.0.0.1, que la auditoría señala como débil
    /// (A6-17: un proxy o un túnel en esta PC); lo que de verdad protege es el PIN de quien enlaza.
    /// </summary>
    internal static bool DesdeLaPrincipal(HttpContext http, Nucleo.Turnos.Caja caja) =>
        caja is { EsPrincipal: true, Activa: true }
        && http.Items.TryGetValue(SeguridadCajas.CajaDeLaLlave, out var deLaLlave) && deLaLlave is Guid propia && propia == caja.Id
        && SeguridadCajas.EsLaMismaPc(http);

    /// <summary>
    /// Enlazar, desenlazar y reintentar, solo desde la ventana de la caja principal (<see cref="DesdeLaPrincipal"/>). Desde otro lado, el intento
    /// queda en la bitácora con la caja de la llave y no se revisa nada más (ni la dirección ni el PIN).
    /// </summary>
    /// <param name="que">Lo que se intentó, para la bitácora: «desenlazar la sucursal del central».</param>
    private static async Task ExigirLaPrincipalAsync(HttpContext http, PosDbContext db, Nucleo.Turnos.Caja caja, Guid usuarioId, string que, string mensaje,
        CancellationToken ct)
    {
        if (DesdeLaPrincipal(http, caja))
            return;
        new ServicioControl(db).Registrar(caja.SucursalId, caja.Id, usuarioId, AccionControlada.ConfigurarTienda,
            $"Intentó {que} desde {DeDonde(http, caja)}", resultado: ResultadoBitacora.Negado);
        await db.SaveChangesAsync(ct);
        throw new RechazoConCodigo(mensaje, CodigoSoloLaPrincipal, StatusCodes.Status403Forbidden);
    }

    /// <summary>Para la bitácora: desde dónde se intentó enlazar, desenlazar o reintentar, si no fue desde la ventana de la caja principal.</summary>
    private static string DeDonde(HttpContext http, Nucleo.Turnos.Caja caja)
    {
        if (!http.Items.ContainsKey(SeguridadCajas.CajaDeLaLlave))
            return "sin la llave de una caja (la página del servicio o un programa)";
        if (!caja.EsPrincipal)
            return $"{caja.Nombre}, que no es la caja principal";
        return $"otra PC ({http.Connection.RemoteIpAddress})";
    }

    /// <summary>
    /// Un aviso en el «!» de todas las cajas de la sucursal: enlazar o desenlazar, quién y desde qué caja. Uno nuevo cada vez (no reemplaza al
    /// anterior: cambiar de central se ve como dos); se va solo a los <see cref="AvisoDelEnlaceDura"/>. Nunca lleva el código ni la llave.
    /// </summary>
    private static async Task AvisarAsync(PosDbContext db, Nucleo.Turnos.Caja caja, Guid usuarioId, TimeProvider reloj, string titulo, string texto,
        CancellationToken ct)
    {
        var quien = await db.Usuarios.Where(u => u.Id == usuarioId).Select(u => u.Nombre).SingleOrDefaultAsync(ct) ?? "alguien";
        var cuando = Nucleo.HoraMexico.ALocal(reloj.GetUtcNow().UtcDateTime);
        await new RegistroAvisos(db).PonerAsync(new Nucleo.Avisos.AvisoNuevo(caja.SucursalId, Nucleo.Avisos.ModulosDeAvisos.Central.Clave,
            AvisosDelEnlace + Guid.NewGuid().ToString("N"), Nucleo.Avisos.NivelAviso.Atencion, titulo,
            $"Lo hizo {quien} en {caja.Nombre}, el {cuando:dd/MM} a las {cuando:HH:mm}. {texto}"), ct);
    }

    private static async Task<EstadoDelCentralDto> EstadoAsync(PosDbContext db, EnlaceConElCentral enlace, SubidaAlCentral subida, CancellationToken ct,
        bool seEnlazaAqui)
    {
        // Si el archivo está pero ahora no se pudo abrir, sigue enlazada (sin la dirección); el trabajo de subida lo reintenta.
        var (enlazada, ilegible) = enlace.LeerSinFallar();
        var estado = subida.Estado;
        var cuadre = subida.Cuadre;
        IReadOnlyList<string> cuadreTablas = cuadre.Tablas.Count > 0 || cuadre.Dias.Count == 0
            ? cuadre.Tablas
            : [$"el corte del día ({PartidasDelCorte.EnPalabras(cuadre.Dias)})"];
        return new EstadoDelCentralDto(enlazada is not null || ilegible, enlazada?.Direccion.ToString(), estado.Como.ToString(), estado.Motivo, estado.DesdeUtc,
            await Datos.Central.LotesDeLaTienda.UltimaSubidaAsync(db, ct), await Datos.Central.LotesDeLaTienda.PendientesAsync(db, ct),
            (await BandejaDelCentral.EnLaBaseAsync(db, ct)).Count > 0, seEnlazaAqui,
            cuadre.Como.ToString(), cuadre.UltimoUtc, cuadreTablas);
    }

    /// <summary>
    /// La dirección del central, con su puerto y sin ruta ni nada más. Con <c>http://</c>, solo la IP de NetBird del central
    /// (<c>100.64.0.0/10</c>) o la de la misma máquina (las pruebas y los ensayos con el central en la misma PC): por esa petición viajan el
    /// código y la llave, y solo NetBird cifra el tramo. Las demás redes privadas (la del Wi-Fi de la tienda: <c>10/8</c>, <c>172.16/12</c>,
    /// <c>192.168/16</c>, <c>fc00::/7</c>), las públicas y los nombres no se aceptan con <c>http://</c>. Con <c>https://</c> (el dueño lo
    /// aprobó el 2026-12-03), cualquier nombre o IP: el certificado se valida como siempre (<see cref="CanalAlCentral"/>, sin nada que se lo
    /// salte), y si no es válido no se le manda el código. La IP se lee como la lee <see cref="Uri"/> (que normaliza <c>0x64.0x40.0.1</c>,
    /// <c>1681915905</c> o <c>[::ffff:100.64.0.1]</c>), y esa misma forma es la que se usa para conectar.
    /// </summary>
    public static Uri Direccion(string? texto)
    {
        const string Como = "La dirección del central es su IP de NetBird con su puerto, sin nada más (http://100.64.0.10:5080), o su dirección con "
            + "https:// y un certificado válido.";
        if (!Uri.TryCreate(texto?.Trim(), UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https") || uri.AbsolutePath != "/"
            || uri.Query.Length > 0 || uri.Fragment.Length > 0 || uri.UserInfo.Length > 0)
            throw new ArgumentException(Como);
        if (uri.Scheme == "http" && !(IPAddress.TryParse(uri.Host.Trim('[', ']'), out var ip) && EsDeNetBirdOLaMismaMaquina(ip)))
            throw new ArgumentException("Con http:// solo la IP de NetBird del central (de 100.64.0.0 a 100.127.255.255), porque por ahí viajan el código y "
                + $"la llave; la red de la tienda no sirve. {Como}");
        return new Uri(uri.GetLeftPart(UriPartial.Authority));
    }

    /// <summary>La de NetBird (100.64.0.0/10) o la de la misma máquina; nada más.</summary>
    public static bool EsDeNetBirdOLaMismaMaquina(IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6)
            ip = ip.MapToIPv4();
        if (IPAddress.IsLoopback(ip))
            return true;
        if (ip.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork)
            return false;
        var b = ip.GetAddressBytes();
        return b[0] == 100 && b[1] is >= 64 and <= 127;
    }

    /// <summary>Le pide la llave al central con el código. Lo que no sirve se le dice a quien enlaza, sin el código.</summary>
    private static async Task<RespuestaDeEnlace> PedirLlaveAsync(CanalAlCentral canal, Uri direccion, PedidoDeEnlace pedido, CancellationToken ct)
    {
        HttpResponseMessage respuesta;
        try
        {
            using var cliente = canal.Cliente(direccion);
            respuesta = await cliente.PostAsJsonAsync(ContratoDeSubida.RutaDelEnlace, pedido, ContratoDeSubida.Json, ct);
        }
        catch (HttpRequestException ex) when (ex.HttpRequestError == HttpRequestError.SecureConnectionError)
        {
            // El certificado no es válido (o no es de ese nombre): no se le mandó nada, tampoco el código.
            throw new InvalidOperationException($"El central en {direccion} no tiene un certificado válido: no se le mandó el código. Revisa la "
                + "dirección, o que su certificado esté al día y sea de ese nombre.");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            throw new InvalidOperationException($"El central no contesta en {direccion}: revisa la dirección y que NetBird esté conectado en esta PC.");
        }
        using (respuesta)
        {
            if (respuesta.IsSuccessStatusCode)
            {
                try
                {
                    return await respuesta.Content.ReadFromJsonAsync<RespuestaDeEnlace>(ContratoDeSubida.Json, ct)
                        ?? throw new System.Text.Json.JsonException("Vacío.");
                }
                catch (Exception ex) when (ex is System.Text.Json.JsonException or NotSupportedException or InvalidOperationException)
                {
                    // Contestó otra cosa (una página, otro servicio): no es el central.
                    throw new InvalidOperationException($"En {direccion} no hay un central: revisa la dirección.");
                }
            }
            string? motivo = null;
            try
            {
                motivo = (await respuesta.Content.ReadFromJsonAsync<ErrorDelCentral>(ContratoDeSubida.Json, ct))?.Motivo;
            }
            catch (Exception ex) when (ex is System.Text.Json.JsonException or NotSupportedException)
            {
                // Sin un motivo que se entienda: lo de abajo.
            }
            throw new InvalidOperationException(respuesta.StatusCode == HttpStatusCode.NotFound
                ? $"En {direccion} no hay un central (contestó 404): revisa la dirección."
                : motivo ?? $"El central contestó {(int)respuesta.StatusCode}: vuelve a intentarlo.");
        }
    }
}
