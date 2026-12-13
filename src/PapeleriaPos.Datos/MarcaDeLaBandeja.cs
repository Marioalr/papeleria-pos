using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Control;
using PapeleriaPos.Nucleo.Turnos;

namespace PapeleriaPos.Datos;

/// <summary>
/// La marca de 15 minutos por la bandeja (auditoría 2, 2G; docs/propuestas/sesion-y-tls.md, decisión 4): un turno en que la caja trabajó más de
/// 15 minutos sin conexión mientras latía con la caja principal a la vista. Quedarse sin conexión a propósito sería trabajar sin sesión; la
/// marca lo deja «Por revisar» (lo que se hace con ella es de 2B) y el corte del día lo avisa en ese turno. Quien decide si toca es el servicio,
/// con el latido de la caja (<c>BandejaConLatido</c>); aquí se escribe y se lee.
/// <para>
/// Es un renglón de la bitácora, una vez por turno: su llave sale del turno (<see cref="Id"/>), con lo que dos subidas a la vez no dejan dos
/// (<see cref="MarcaDeUnaVez"/>). Va con <see cref="AccionControlada.CorteZ"/>, que ya va con el turno y no pide un permiso nuevo, sin monto
/// (no es un corte, y lo dice al empezar), a nombre del cajero del turno, y con un <see cref="DetalleBitacora"/>
/// (<see cref="DetalleBitacora.MarcaDeLaBandeja"/>) que dice de qué turno es: de ahí lo lee el corte del día. Sin minutos ni cuentas: la
/// bitácora solo se agrega, y el renglón no cambia con lo que llegue después.
/// </para>
/// </summary>
public static class MarcaDeLaBandeja
{
    /// <summary>Así empieza el renglón: en la bitácora se ve como «Hacer el corte del turno de otro», y no lo es.</summary>
    public const string Inicio = "Marca de la bandeja (no es un corte): ";

    /// <summary>De qué turno es la marca (<see cref="DetalleBitacora.Contenido"/>).</summary>
    public sealed record Contenido(Guid TurnoId);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>La llave de la marca de ese turno: siempre la misma.</summary>
    public static Guid Id(Guid turnoId) => MarcaDeUnaVez.Id($"bandeja-con-latido:{turnoId:N}");

    /// <summary>Si ese turno ya tiene su marca.</summary>
    public static Task<bool> TieneAsync(PosDbContext db, Guid turnoId, CancellationToken ct = default)
    {
        var id = Id(turnoId);
        return db.Bitacora.AsNoTracking().AnyAsync(b => b.Id == id, ct);
    }

    /// <summary>
    /// La marca de ese turno, si no la tiene. Si otra subida la escribió a la vez, la encuentra y sigue. Dice si la escribió esta vez. Quien
    /// llama no tiene nada más pendiente de guardar.
    /// </summary>
    public static async Task<bool> AnotarAsync(PosDbContext db, Turno turno, CancellationToken ct = default)
    {
        var id = Id(turno.Id);
        var caja = await db.Cajas.AsNoTracking().Where(c => c.Id == turno.CajaId).Select(c => c.Nombre).FirstOrDefaultAsync(ct) ?? "caja";
        var cajero = await db.Usuarios.AsNoTracking().Where(u => u.Id == turno.CajeroId).Select(u => u.Nombre).FirstOrDefaultAsync(ct) ?? "—";
        var renglon = new Bitacora
        {
            Id = id, SucursalId = turno.SucursalId, CajaId = turno.CajaId, UsuarioId = turno.CajeroId, Accion = AccionControlada.CorteZ,
            Detalle = $"{Inicio}la {caja} trabajó más de 15 min del turno de {cajero} (abierto el "
                + $"{HoraMexico.ALocal(turno.AbiertoUtc).ToString("dd/MM 'a las' HH:mm", CultureInfo.InvariantCulture)}) sin conexión mientras latía con la "
                + $"caja principal a la vista.{RevisionDeLaBandeja.SubioSinConexion}",
            Resultado = ResultadoBitacora.PorRevisar, FechaUtc = db.Reloj.GetUtcNow().UtcDateTime, EnContingencia = true,
        };
        var detalle = new DetalleBitacora
        {
            BitacoraId = id, Tipo = DetalleBitacora.MarcaDeLaBandeja, Contenido = JsonSerializer.Serialize(new Contenido(turno.Id), Json),
        };
        return await MarcaDeUnaVez.GuardarAsync(db, renglon, detalle, ct);
    }

    /// <summary>
    /// Lo que dice el corte del día de los turnos que tienen su marca: se lee de su renglón, por su detalle (que dice de qué turno es). Sin el
    /// «no es un corte» del principio: en el corte del día se entiende solo.
    /// </summary>
    public static async Task<List<string>> AvisosAsync(PosDbContext db, IReadOnlyList<Turno> turnos, CancellationToken ct = default)
    {
        if (turnos.Count == 0)
            return [];
        var porId = turnos.ToDictionary(t => Id(t.Id), t => t.Id);
        var ids = porId.Keys.ToList();
        var marcas = await (from d in db.DetallesBitacora.AsNoTracking()
                            join b in db.Bitacora.AsNoTracking() on d.BitacoraId equals b.Id
                            where d.Tipo == DetalleBitacora.MarcaDeLaBandeja && ids.Contains(d.BitacoraId)
                            orderby b.FechaUtc
                            select new { d.BitacoraId, d.Contenido, b.Detalle }).ToListAsync(ct);
        var avisos = new List<string>();
        foreach (var marca in marcas)
        {
            if (JsonSerializer.Deserialize<Contenido>(marca.Contenido, Json)?.TurnoId != porId[marca.BitacoraId])
                continue;
            var texto = marca.Detalle.StartsWith(Inicio, StringComparison.Ordinal) ? marca.Detalle[Inicio.Length..] : marca.Detalle;
            if (texto.EndsWith(RevisionDeLaBandeja.SubioSinConexion, StringComparison.Ordinal))
                texto = texto[..^RevisionDeLaBandeja.SubioSinConexion.Length];
            avisos.Add($"{char.ToUpperInvariant(texto[0])}{texto[1..]} Quedó «Por revisar».");
        }
        return avisos;
    }
}
