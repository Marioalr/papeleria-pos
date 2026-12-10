using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Datos;
using PapeleriaPos.Nucleo.Avisos;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Control;
using PapeleriaPos.Nucleo.Turnos;

namespace PapeleriaPos.Servicio;

/// <summary>
/// El primer paso del cambio de llave de cada equipo, en memoria (docs/propuestas/sesion-y-tls.md, decisión 2): la huella sin tipo de la
/// llave nueva, pendiente hasta que el equipo confirme con ella. Si el servicio se reinicia entre los dos pasos, se olvida y el equipo
/// vuelve a empezar; si pasa <see cref="Vigencia"/>, también.
/// </summary>
public sealed class LlavesPorEstrenar(TimeProvider reloj)
{
    public static readonly TimeSpan Vigencia = TimeSpan.FromMinutes(10);

    /// <summary>Lo pendiente de una caja: la huella sin tipo de la nueva y la que tenía guardada cuando lo pidió.</summary>
    public sealed record Pendiente(string HuellaSinTipo, string HuellaDeAhora, DateTime DesdeUtc);

    private readonly ConcurrentDictionary<Guid, Pendiente> _pendientes = new();

    public void Anotar(Guid cajaId, string huellaSinTipo, string huellaDeAhora) =>
        _pendientes[cajaId] = new Pendiente(huellaSinTipo, huellaDeAhora, reloj.GetUtcNow().UtcDateTime);

    /// <summary>Lo pendiente de esa caja si es de esa llave nueva y no ha vencido; se quita al tomarlo.</summary>
    public Pendiente? Tomar(Guid cajaId, string huellaSinTipo)
    {
        if (!_pendientes.TryGetValue(cajaId, out var pendiente) || pendiente.HuellaSinTipo != huellaSinTipo
            || reloj.GetUtcNow().UtcDateTime - pendiente.DesdeUtc > Vigencia)
            return null;
        return _pendientes.TryRemove(new KeyValuePair<Guid, Pendiente>(cajaId, pendiente)) ? pendiente : null;
    }
}

/// <summary>
/// Lo que ya viajó en claro (auditoría 2, A6-12; docs/propuestas/sesion-y-tls.md, decisión 2): cada equipo estrena llave en su primera
/// conexión TLS (la ventana de la caja principal, por <c>localhost</c>), en dos pasos que aguantan un corte, y Configuración › Cajas dice
/// el tipo de cada equipo y si ya estrenó.
/// </summary>
public static class ApiLlavesDeLosEquipos
{
    /// <summary>El código de lo que solo se hace cifrado (o desde la misma PC).</summary>
    public const string SoloCifrado = "solo-cifrado";

    public static void MapearApiLlavesDeLosEquipos(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api").ConErrores();

        // Primer paso: con la llave de ahora (de cualquier forma), la huella sin tipo de la nueva. La nueva todavía no sirve y la de ahora
        // sigue sirviendo: si algo se corta, el equipo vuelve a empezar.
        api.MapPost("/cajas/{cajaId:guid}/llave-nueva", async (Guid cajaId, SolicitudLlaveNueva s, HttpContext http, PosDbContext db, LlavesPorEstrenar porEstrenar) =>
        {
            ExigirCifradoOEstaPc(http);
            if (!http.Items.TryGetValue(SeguridadCajas.CajaDeLaLlave, out var deLaLlave) || deLaLlave is not Guid propia || propia != cajaId)
                throw new RechazoConCodigo("Esta llave no es de esa caja.", "otra-caja", StatusCodes.Status403Forbidden);
            if (s.HuellaSinTipo is not { Length: 43 } huella || !huella.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
                throw new ArgumentException("La huella de la llave nueva no se entiende.");
            var deAhora = await db.Cajas.AsNoTracking().Where(c => c.Id == cajaId && c.Activa).Select(c => c.LlaveHuella).SingleOrDefaultAsync()
                ?? throw new RechazoConCodigo("Esta caja ya no está dada de alta.", "caja-sin-alta", StatusCodes.Status401Unauthorized);
            porEstrenar.Anotar(cajaId, huella, deAhora);
            return Results.Accepted();
        });

        // Segundo paso, ya con la llave nueva (que el servicio todavía no conoce: SeguridadCajas la deja pasar solo hasta aquí). Entonces se
        // guarda su huella en lugar de la de antes, que muere; el tipo de equipo se fija con la regla de antes si la de antes no lo decía.
        api.MapPost("/cajas/{cajaId:guid}/llave-nueva/confirmar", async (Guid cajaId, HttpContext http, PosDbContext db, LlavesPorEstrenar porEstrenar,
            LlavesDeCajas llaves, TransicionDeLaRed transicion, ILoggerFactory registros) =>
        {
            ExigirCifradoOEstaPc(http);
            var llave = http.Request.Headers[SeguridadCajas.Encabezado].ToString();
            if (llave.Length == 0 || porEstrenar.Tomar(cajaId, LlaveCaja.HuellaSinTipo(llave)) is not { } pendiente)
                throw new RechazoConCodigo("No había una llave nueva por estrenar para esta caja: vuelve a empezar.", "sin-llave-por-estrenar", StatusCodes.Status409Conflict);
            var caja = await db.Cajas.SingleOrDefaultAsync(c => c.Id == cajaId && c.Activa);
            // Mientras tanto la dieron de alta otra vez o le quitaron el equipo: la nueva no se estrena.
            if (caja?.LlaveHuella != pendiente.HuellaDeAhora)
                throw new RechazoConCodigo("La caja cambió de equipo mientras estrenaba su llave.", "caja-sin-alta", StatusCodes.Status401Unauthorized);
            var tipo = await TipoDeEquipo.TipoAsync(db, caja);
            var anterior = caja.EstrenarLlave(llave, tipo);
            var equipo = caja.Equipo ?? caja.Nombre;
            new ServicioControl(db).Registrar(caja.SucursalId, caja.Id, null, AccionControlada.AdministrarCajas,
                $"«{equipo}» ({caja.Nombre}) estrenó su llave por la red cifrada, como {(tipo == TipoEquipo.Celular ? "celular" : "caja")}");
            await db.SaveChangesAsync();
            llaves.Olvidar();
            transicion.Anotar(new TransicionDeLaRed.Reemplazada(anterior, caja.Id, caja.Nombre, db.Reloj.GetUtcNow().UtcDateTime));
            registros.CreateLogger(nameof(ApiLlavesDeLosEquipos)).LogInformation("«{Equipo}» ({Caja}) estrenó su llave por la red cifrada.", equipo, caja.Nombre);
            return new LlaveEstrenadaDto(tipo);
        });

        // Configuración › Cajas: la huella larga que el dueño compara con la del equipo nuevo al darlo de alta (decisión 1).
        api.MapGet("/red-cifrada/huella", (Lazy<LlaveDelServicio> llave) =>
            new HuellaDelServicioDto(HuellaLarga.De(llave.Value.Publica)!, llave.Value.Publica));

        // Configuración › Cajas: el tipo de cada equipo y si su llave ya es nueva.
        api.MapGet("/cajas/equipos", async (PosDbContext db, TransicionDeLaRed transicion) =>
        {
            var cajas = await db.Cajas.AsNoTracking().Where(c => c.Activa && c.LlaveHuella != null).OrderBy(c => c.Serie).ToListAsync();
            var equipos = new List<EquipoDeCajaDto>(cajas.Count);
            foreach (var caja in cajas)
            {
                var deAntes = LlaveCaja.EsDeAntes(caja.LlaveHuella!);
                equipos.Add(new EquipoDeCajaDto(caja.Id, await TipoDeEquipo.TipoAsync(db, caja), deAntes,
                    deAntes ? null : transicion.EstrenoUtc(caja.Id) ?? caja.AltaUtc));
            }
            return equipos;
        });
    }

    /// <summary>Estrenar llave va cifrado, o desde la misma PC (la ventana de la caja principal habla con su servicio por localhost).</summary>
    private static void ExigirCifradoOEstaPc(HttpContext http)
    {
        if (!http.Request.IsHttps && !SeguridadCajas.DesdeEstaPc(http))
            throw new RechazoConCodigo("Esto solo se hace por la red cifrada: actualiza este equipo.", SoloCifrado, StatusCodes.Status403Forbidden);
    }

    /// <summary>Clave del aviso de una llave reemplazada que volvió a llegar (una por caja).</summary>
    internal static string ClaveDelAviso(Guid cajaId) => $"llave-reemplazada:{cajaId:N}";

    /// <summary>
    /// Una llave que ya se reemplazó volvió a llegar: alguien más tiene esa llave (la vio en la red antes de TLS), o el equipo de verdad
    /// se quedó con ella porque otro estrenó antes. Se pone en el «!» de todas las cajas con el nombre de la caja.
    /// </summary>
    internal static async Task AvisarLlaveReemplazadaAsync(PosDbContext db, TransicionDeLaRed.Reemplazada reemplazada)
    {
        var sucursal = await db.Cajas.AsNoTracking().Where(c => c.Id == reemplazada.CajaId).Select(c => (Guid?)c.SucursalId).SingleOrDefaultAsync();
        if (sucursal is not { } sucursalId)
            return;
        await new RegistroAvisos(db).PonerAsync(new AvisoNuevo(sucursalId, ModulosDeAvisos.Red.Clave, ClaveDelAviso(reemplazada.CajaId), NivelAviso.Urgente,
            $"Llegó la llave de antes de «{reemplazada.Caja}»",
            $"Esa llave ya se había cambiado: otro equipo la tiene, o el de verdad se quedó sin la nueva. Da de alta otra vez «{reemplazada.Caja}» "
            + "desde su PC (o su celular) sobre la misma caja: eso deja sin servir la llave del otro."));
        await db.SaveChangesAsync();
    }
}
