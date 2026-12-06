using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Datos;
using PapeleriaPos.Nucleo.Turnos;

namespace PapeleriaPos.Servicio;

/// <summary>
/// Si el equipo dado de alta como una caja es el celular (la app) o una PC: la única función que lo decide (auditoría 2, 2G;
/// docs/propuestas/sesion-y-tls.md, «El celular»). Lo usan la copia (la del celular no lleva ningún hash de PIN ni los clientes: la app no
/// los usa, A6-11), las rutas de administración (la llave del celular no administra, D1), el cobro y la impresión del celular, sus fotos
/// y lo que vigila la red de la tienda.
/// <para>
/// Con una llave de la forma nueva, lo dice su huella: el alta dijo el tipo, o se fijó al estrenar llave (<see cref="LlaveCaja.TipoDe"/>).
/// Con una llave de la forma de antes, la regla de antes de 2G: no es la caja principal, nunca abrió un turno y su ventana nunca dijo qué
/// impresora de tickets tiene. La ventana de una PC lo dice al abrir y cada 2 s
/// (<see cref="ImpresionDelCelular.PreguntaAsync"/>; "" sin impresora), y de ahí ya no vuelve a vacío; el celular nunca lo dice. Una PC
/// recién dada de alta parece celular solo hasta que su ventana pregunta por primera vez: eso sube la versión de la copia
/// (<see cref="LoQueLlevaLaCopia"/>) y su siguiente puesta al día trae los usuarios y los clientes (<see cref="CopiaDeLaCaja.CambiosAsync"/>).
/// </para>
/// <para>
/// De las tres, solo la impresora mueve la versión de la copia; el primer turno no (los turnos no van en la copia). Una caja que abre turno
/// antes de decir su impresora deja de parecer celular, pero su copia sigue sin los PIN ni los clientes hasta que la dice (o cambia un
/// usuario). En la tienda eso dura segundos: la ventana la dice en cuanto conoce su caja y otra vez cada 2 s mientras está abierta, y una
/// ventana siempre tiene impresora, aunque sea ninguna (<c>AgregarInterfazCaja</c>). Solo algo sin ventana se quedaría así; por eso la
/// caja del simulador la dice al abrir (<c>CajaSimulada.AbrirAsync</c>). Lo fija
/// <c>CopiaDelCelularTests.Una_caja_que_abrio_turno_antes_de_decir_su_impresora_recibe_los_pin_al_decirla</c>.
/// </para>
/// <para>
/// No es un candado: quien tenga la llave del celular puede hacer que deje de parecerlo. Lo que protege la administración es el PIN de quien
/// entró (A6-10, lo mínimo); esto quita lo que el celular no necesita, para que no viaje por la red.
/// </para>
/// </summary>
public static class TipoDeEquipo
{
    public static async Task<bool> EsCelularAsync(PosDbContext db, Caja caja, CancellationToken ct = default) =>
        await TipoAsync(db, caja, ct) == TipoEquipo.Celular;

    /// <summary>El tipo de esa caja: el de su huella o, con una llave de antes, el de la regla de antes.</summary>
    public static async Task<TipoEquipo> TipoAsync(PosDbContext db, Caja caja, CancellationToken ct = default) =>
        caja.Tipo ?? (await PareceCelularAsync(db, caja, ct) ? TipoEquipo.Celular : TipoEquipo.Caja);

    /// <summary>La regla de antes de 2G, para una llave que todavía no dice su tipo (y para fijarlo al estrenar llave).</summary>
    private static async Task<bool> PareceCelularAsync(PosDbContext db, Caja caja, CancellationToken ct) =>
        !caja.EsPrincipal && caja.ImpresoraDeTickets is null && !await db.Turnos.AnyAsync(t => t.CajaId == caja.Id, ct);

    /// <summary>La de esa caja; una que no existe, no.</summary>
    public static async Task<bool> EsCelularAsync(PosDbContext db, Guid cajaId, CancellationToken ct = default) =>
        await db.Cajas.AsNoTracking().SingleOrDefaultAsync(c => c.Id == cajaId, ct) is { } caja && await EsCelularAsync(db, caja, ct);
}
