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
/// </summary>
public static class ApiCentralDeLaTienda
{
    public static void MapearApiCentralDeLaTienda(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/cajas/{cajaId:guid}/central").ConErrores().SoloSuCaja();

        api.MapGet("", async (Guid cajaId, Guid usuarioId, PosDbContext db, EnlaceConElCentral enlace, SubidaAlCentral subida, CancellationToken ct) =>
        {
            await ExigirAsync(db, cajaId, usuarioId, ct);
            return await EstadoAsync(db, enlace, subida, ct);
        });

        api.MapPost("/enlace", async (Guid cajaId, SolicitudEnlaceDelCentral s, PosDbContext db, EnlaceConElCentral enlace, SubidaAlCentral subida,
            CanalAlCentral canal, ModoPrueba prueba, IConfiguration configuracion, TimeProvider reloj, CancellationToken ct) =>
        {
            var caja = await ExigirAsync(db, cajaId, s.UsuarioId, ct);
            var direccion = Direccion(s.Direccion);
            var sucursal = await IdentidadDeLaInstalacion.SucursalAsync(db, ct)
                ?? throw new InvalidOperationException("La base todavía no dice de qué sucursal es: primero se termina de instalar.");
            var nombre = await db.Sucursales.Where(x => x.Id == sucursal).Select(x => x.Nombre).SingleAsync(ct);
            nombre = new string(nombre.Where(c => !char.IsControl(c)).ToArray()).Trim();
            if (nombre.Length > ContratoDeSubida.NombreDeSucursalMaximo)
                nombre = nombre[..ContratoDeSubida.NombreDeSucursalMaximo];
            var respuesta = await PedirLlaveAsync(canal, direccion, new PedidoDeEnlace(ContratoDeSubida.Protocolo, s.Codigo ?? "", sucursal, nombre), ct);
            enlace.Guardar(new EnlaceGuardado(direccion, respuesta.Llave, sucursal, reloj.GetUtcNow().UtcDateTime));
            new ServicioControl(db).Registrar(caja.SucursalId, caja.Id, s.UsuarioId, AccionControlada.ConfigurarTienda,
                $"Enlazó la sucursal con el central en {direccion}");
            await db.SaveChangesAsync(ct);
            if (EnlaceConElCentral.BandejaEncendida(configuracion, enlazada: true, prueba.Activo))
                await BandejaDelCentral.EncenderAsync(db, ct);
            subida.Despertar();
            return await EstadoAsync(db, enlace, subida, ct);
        });

        api.MapPost("/desenlazar", async (Guid cajaId, SolicitudDelCentral s, PosDbContext db, EnlaceConElCentral enlace, SubidaAlCentral subida,
            ModoPrueba prueba, IConfiguration configuracion, CancellationToken ct) =>
        {
            var caja = await ExigirAsync(db, cajaId, s.UsuarioId, ct);
            if (enlace.Leer() is { } antes)
            {
                enlace.Borrar();
                // Sus avisos («dejó de subir», «lleva un día sin subir») ya no valen.
                await new RegistroAvisos(db).QuitarAsync(caja.SucursalId, Nucleo.Avisos.ModulosDeAvisos.Central.Clave, SubidaAlCentral.Avisos, ct: ct);
                new ServicioControl(db).Registrar(caja.SucursalId, caja.Id, s.UsuarioId, AccionControlada.ConfigurarTienda,
                    $"Desenlazó la sucursal del central en {antes.Direccion}");
                await db.SaveChangesAsync(ct);
            }
            if (!EnlaceConElCentral.BandejaEncendida(configuracion, enlazada: false, prueba.Activo))
                await BandejaDelCentral.ApagarAsync(db, ct);
            subida.Despertar();
            return await EstadoAsync(db, enlace, subida, ct);
        });

        api.MapPost("/reintentar", async (Guid cajaId, SolicitudDelCentral s, PosDbContext db, EnlaceConElCentral enlace, SubidaAlCentral subida,
            CancellationToken ct) =>
        {
            await ExigirAsync(db, cajaId, s.UsuarioId, ct);
            subida.Reintentar();
            return await EstadoAsync(db, enlace, subida, ct);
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

    private static async Task<EstadoDelCentralDto> EstadoAsync(PosDbContext db, EnlaceConElCentral enlace, SubidaAlCentral subida, CancellationToken ct)
    {
        var enlazada = enlace.Leer();
        var estado = subida.Estado;
        return new EstadoDelCentralDto(enlazada is not null, enlazada?.Direccion.ToString(), estado.Como.ToString(), estado.Motivo, estado.DesdeUtc,
            await Datos.Central.LotesDeLaTienda.UltimaSubidaAsync(db, ct), await Datos.Central.LotesDeLaTienda.PendientesAsync(db, ct),
            (await BandejaDelCentral.EnLaBaseAsync(db, ct)).Count > 0);
    }

    /// <summary>
    /// La dirección del central, con su puerto y sin ruta ni nada más. Con <c>http://</c> solo una IP de la red privada: la de NetBird
    /// (<c>100.64.0.0/10</c>), una de las privadas de siempre (<c>10/8</c>, <c>172.16/12</c>, <c>192.168/16</c>, <c>fd00::/8</c>) o la de la
    /// misma máquina; NetBird cifra el tramo, y por esa petición viajan el código y la llave (el dueño decidió que el central se use solo por
    /// NetBird). Un nombre o una IP pública van con <c>https://</c>. Se guarda sin la diagonal final.
    /// </summary>
    public static Uri Direccion(string? texto)
    {
        const string Como = "La dirección del central es su IP de NetBird con su puerto, sin nada más: http://100.64.0.10:5080.";
        if (!Uri.TryCreate(texto?.Trim(), UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https") || uri.AbsolutePath != "/"
            || uri.Query.Length > 0 || uri.Fragment.Length > 0 || uri.UserInfo.Length > 0)
            throw new ArgumentException(Como);
        if (uri.Scheme == "http" && !(IPAddress.TryParse(uri.Host.Trim('[', ']'), out var ip) && EsPrivada(ip)))
            throw new ArgumentException($"Con http:// solo una IP de la red privada (la de NetBird), porque por ahí viajan el código y la llave. {Como}");
        return new Uri(uri.GetLeftPart(UriPartial.Authority));
    }

    /// <summary>La de NetBird (100.64.0.0/10), las privadas de siempre o la de la misma máquina.</summary>
    public static bool EsPrivada(IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6)
            ip = ip.MapToIPv4();
        if (IPAddress.IsLoopback(ip))
            return true;
        if (ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6)
            return (ip.GetAddressBytes()[0] & 0xFE) == 0xFC;
        var b = ip.GetAddressBytes();
        return b[0] == 10 || (b[0] == 172 && b[1] is >= 16 and <= 31) || (b[0] == 192 && b[1] == 168) || (b[0] == 100 && b[1] is >= 64 and <= 127);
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
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            throw new InvalidOperationException($"El central no contesta en {direccion}: revisa la dirección y que NetBird esté conectado en esta PC.");
        }
        using (respuesta)
        {
            if (respuesta.IsSuccessStatusCode)
                return await respuesta.Content.ReadFromJsonAsync<RespuestaDeEnlace>(ContratoDeSubida.Json, ct)
                    ?? throw new InvalidOperationException("El central contestó sin la llave: vuelve a intentarlo con otro código.");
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
