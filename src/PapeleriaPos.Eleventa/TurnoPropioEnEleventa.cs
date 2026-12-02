using System.Globalization;
using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Datos;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Ventas;

namespace PapeleriaPos.Eleventa;

/// <summary>
/// El turno propio del POS en eleventa (decisión del dueño, 2026-11-28; docs/migracion-eleventa.md, «El turno propio»).
/// <para>
/// Lo que se vio ese día en la tienda, con la base real: eleventa escribe los acumulados del turno y del día (<c>TURNOS</c>,
/// <c>CORTE_OPERACIONES</c>, <c>CORTE_VENTAS_POR_DEPTO</c>, <c>CORTE_VENTAS_DEPTO_OPERACIONES</c>) como valores absolutos, desde su
/// memoria: cada venta de eleventa borra del turno lo que el puente le sumó. El ticket, sus artículos y la existencia quedan bien; el
/// corte sale corto. Compartiendo el turno con un eleventa abierto (<see cref="CorteEnElPiloto"/>, <see cref="TurnosDelPiloto"/>) no
/// tiene arreglo.
/// </para>
/// <para>
/// Con <c>Eleventa:TurnoPropio</c> el POS tiene en eleventa su propia caja (<c>Eleventa:Caja</c>: una de <c>CAJAS</c> que ningún
/// eleventa tiene abierta) y su propio turno. Las cajas y los celulares del POS le reportan al POS, y es el POS quien le manda a
/// eleventa: lo importante en el piloto es que la base de eleventa quede bien, no a nombre de qué caja queda la venta. Así:
/// </para>
/// <list type="bullet">
/// <item>todas las cajas del POS de este servicio escriben en esa misma caja de eleventa y en un solo turno, el del puente, aunque cada
/// una tenga aquí su propio turno (<c>Eleventa:Cajas</c>, el mapa por serie, no se usa). Cada cosa sigue a nombre de quien la hizo; el
/// turno de eleventa es de quien hizo lo primero;</item>
/// <item>el puente abre ese turno, como lo abre eleventa, con lo primero que haya que mandar, y lo anota aquí
/// (<see cref="TurnoPropioDeEleventa"/>): la hora de inicio antes de escribir, y su número en cuanto lo sabe;</item>
/// <item>la guarda contra el turno ajeno: solo se escribe en el turno que abrió el puente. Si la caja de eleventa tiene abierto otro
/// (eleventa está abierto ahí, o quedó uno viejo), no se escribe nada y lo que se manda espera en la bandeja
/// (<see cref="TurnoAjeno"/>); tampoco se abre un turno en una caja a la que eleventa entró hace poco (<see cref="CajaEnUso"/>). Así,
/// puesto por error sobre la caja que usa un eleventa, no escribe;</item>
/// <item>el corte se hace aquí (el corte Z de cada caja), no en eleventa. El corte Z de una caja anota en el turno del puente lo que le
/// faltó o le sobró, y lo cierra solo si ya no queda ningún turno del POS abierto (<see cref="SeCierraAsync"/>); si un turno del POS
/// se queda abierto días (el del celular), el turno de eleventa también, y la pantalla lo avisa (<see cref="AvisoAsync"/>);</item>
/// <item>el turno de aquí no adopta nada ni toma el corte de eleventa, y el POS sigue cobrando solo en efectivo mientras se escriba
/// en eleventa (<see cref="SoloEfectivoEnElPiloto"/>).</item>
/// </list>
/// Solo sirve para convivir con eleventa: se quita al dejarlo.
/// </summary>
public static class TurnoPropioEnEleventa
{
    /// <summary>
    /// Cuánto lleva una caja de eleventa sin que nadie entre a ella para que el puente abra ahí su primer turno: una a la que eleventa
    /// entró hace menos es de un eleventa en uso (entra todos los días), y al volver a entrar seguiría el turno que abrió el puente.
    /// </summary>
    public const int DiasSinUso = 7;

    /// <summary>Desde cuántas horas abierto se avisa del turno del puente: un día de tienda y lo que tarda el corte del siguiente.</summary>
    public const int HorasParaAvisar = 36;

    private const string Inicio = "En eleventa la caja ";

    /// <summary>
    /// Por qué lo que va a eleventa espera en la bandeja: la caja de eleventa tiene abierto un turno que no abrió el POS. Se manda solo
    /// en cuanto ese turno se cierre.
    /// </summary>
    public static string TurnoAjeno(int caja, DateTime abiertoLocal) =>
        $"{Inicio}{Numero(caja)} tiene un turno abierto que no es de esta caja (abierto el {abiertoLocal:dd/MM HH:mm}): eleventa está abierto ahí o quedó un turno "
        + "viejo. No se le escribe nada: lo que se cobre espera y se manda solo en cuanto ese turno se cierre. Avísale al dueño.";

    /// <summary>Por qué tampoco se abre el turno: a esa caja de eleventa entraron hace poco, y no fue el puente.</summary>
    public static string CajaEnUso(int caja, DateTime ultimoIngresoLocal) =>
        $"{Inicio}{Numero(caja)} se usó hace poco (entraron el {ultimoIngresoLocal:dd/MM HH:mm}) y no fue esta caja: parece la caja de un eleventa en uso. Con "
        + "turno propio, el POS necesita una caja de eleventa que nadie más use: revisa el número de caja de eleventa en la configuración. Lo "
        + "que se cobre espera. Avísale al dueño.";

    /// <summary>
    /// Por qué se deja de escribir con el turno del puente abierto: alguien entró a eleventa en esa caja después de que se abrió.
    /// Ese eleventa sigue el turno del puente y pisa sus acumulados con lo que trae en memoria (lo del 2026-11-28).
    /// </summary>
    public static string EleventaEntro(int caja, DateTime ingresoLocal) =>
        $"{Inicio}{Numero(caja)} es la del POS y alguien entró a eleventa ahí (el {ingresoLocal:dd/MM HH:mm}), con el turno del POS abierto: ese eleventa "
        + "borraría del turno lo que se cobra aquí. No se le escribe nada más: lo que se cobre espera. Cierra eleventa en esa caja y avísale al dueño.";

    /// <summary>Si es una de las esperas del turno propio (no un rechazo de eleventa): se manda sola en cuanto se arregle.</summary>
    public static bool EsEspera(string mensaje) => mensaje.StartsWith(Inicio, StringComparison.Ordinal)
        && (mensaje.Contains(" tiene un turno abierto que no es de esta caja ", StringComparison.Ordinal) || mensaje.Contains(" se usó hace poco ", StringComparison.Ordinal)
            || mensaje.Contains(" alguien entró a eleventa ahí ", StringComparison.Ordinal));

    /// <summary>Lo que dice <see cref="TurnoPropioCerrado"/>: se reintenta solo, en otro turno.</summary>
    public static string CerradoAlla(DateTime cerradoLocal) =>
        $"El turno de esta caja en eleventa ya estaba cerrado allá ({cerradoLocal:dd/MM HH:mm}): se abre otro y esto se manda solo.";

    /// <summary>Un error de programación, no de la tienda: se escribe con turno propio sin decir cuál es el turno del puente. No se escribe nada.</summary>
    public const string FaltaElTurnoDelPuente = "Con turno propio hay que decir cuál es el turno del puente en eleventa: no se escribió nada.";

    /// <summary>Lo que dice la pantalla del turno del puente que lleva más de la cuenta abierto.</summary>
    public static string LlevaAbierto(DateTime inicioLocal, IReadOnlyList<string> turnosAbiertos) =>
        $"El turno del POS en eleventa lleva abierto desde el {inicioLocal:dd/MM HH:mm}: se cierra con el corte del último turno que quede abierto aquí"
        + (turnosAbiertos.Count == 0 ? ". Ya no hay ninguno abierto: se cierra con el siguiente corte." : $" ({string.Join(", ", turnosAbiertos)}). Haz ese corte.");

    /// <summary>
    /// Si un turno de eleventa (su <c>INICIO_EN</c>) es el que el puente abrió con esa hora: la misma, con un segundo de margen
    /// (Firebird guarda diezmilésimas, y el puente la escribe al milisegundo).
    /// </summary>
    public static bool EsElMismo(DateTime inicioEnEleventa, DateTime abiertoLocal) => (inicioEnEleventa - abiertoLocal).Duration() <= UnSegundo;

    /// <summary>Entre qué horas está el <c>INICIO_EN</c> del turno que el puente abrió con esa hora (<see cref="EsElMismo"/>).</summary>
    public static (DateTime Desde, DateTime Hasta) Margen(DateTime abiertoLocal) => (abiertoLocal - UnSegundo, abiertoLocal + UnSegundo);

    private static readonly TimeSpan UnSegundo = TimeSpan.FromSeconds(1);

    private static string Numero(int caja) => caja.ToString(CultureInfo.InvariantCulture);

    // ── Lo que el puente anota en la base del POS ──

    /// <summary>El turno del puente que sigue abierto en esa caja de eleventa, según lo anotado aquí; vacío si no hay.</summary>
    public static async Task<TurnoPropioDeEleventa?> AbiertoAsync(PosDbContext db, int cajaEleventa, CancellationToken ct = default) =>
        db.ChangeTracker.Entries<TurnoPropioDeEleventa>().Select(e => e.Entity).FirstOrDefault(t => t.CajaEleventa == cajaEleventa && t.CerradoUtc == null)
        ?? await db.Set<TurnoPropioDeEleventa>().Where(t => t.CajaEleventa == cajaEleventa && t.CerradoUtc == null).OrderBy(t => t.InicioUtc).FirstOrDefaultAsync(ct);

    /// <summary>
    /// El turno del puente para escribir algo que lleva turno: el que sigue abierto o, si no hay, uno nuevo, con la hora de ahora como
    /// inicio y el fondo del turno del POS que manda. Quien llama guarda antes de escribir en eleventa: si se corta entre abrirlo allá
    /// y anotar su número aquí, el puente lo reconoce por esa hora.
    /// </summary>
    public static async Task<TurnoPropioDeEleventa> ParaEscribirAsync(PosDbContext db, int cajaEleventa, long fondoCentavos, DateTime ahoraUtc, CancellationToken ct = default)
    {
        if (await AbiertoAsync(db, cajaEleventa, ct) is { } abierto)
            return abierto;
        // Al milisegundo, como lo escribe el puente; y nunca la misma hora que uno anterior de la caja (se confundiría con él).
        var inicio = new DateTime(ahoraUtc.Ticks - ahoraUtc.Ticks % TimeSpan.TicksPerMillisecond, DateTimeKind.Utc);
        var ultimo = await db.Set<TurnoPropioDeEleventa>().Where(t => t.CajaEleventa == cajaEleventa).MaxAsync(t => (DateTime?)t.InicioUtc, ct);
        if (ultimo is { } anterior && inicio < anterior.AddSeconds(3))
            inicio = anterior.AddSeconds(3);
        var nuevo = new TurnoPropioDeEleventa { CajaEleventa = cajaEleventa, InicioUtc = inicio, FondoCentavos = fondoCentavos };
        db.Set<TurnoPropioDeEleventa>().Add(nuevo);
        return nuevo;
    }

    /// <summary>Como lo necesita la escritura en eleventa (<see cref="CajaEnEleventa.TurnoPropio"/>).</summary>
    public static TurnoPropio ParaEleventa(TurnoPropioDeEleventa turno) =>
        new(HoraMexico.ALocal(turno.InicioUtc), turno.FondoCentavos / 100m, turno.TurnoEleventa);

    /// <summary>
    /// Si el corte Z de un turno del POS cierra el turno del puente: solo cuando ya no queda ningún turno del POS abierto ni nada más
    /// en la bandeja por mandar (iría a un turno ya cerrado, o abriría otro). Si no, lo cierra el corte del último.
    /// </summary>
    /// <param name="envioId">El cierre que se manda: lo demás de la bandeja es lo que cuenta.</param>
    public static async Task<bool> SeCierraAsync(PosDbContext db, Guid envioId, CancellationToken ct = default) =>
        !await db.Turnos.AnyAsync(t => t.CerradoUtc == null, ct)
        // Lo que no lleva turno (un ajuste, el catálogo, una recepción: TiposDeEnvioEleventa.SinTurno) no detiene el corte. Va escrito aquí
        // porque la consulta va a la base.
        && !await db.EnviosAEleventa.AnyAsync(e => e.Id != envioId && e.Estado == EstadoEnvioEleventa.Pendiente && e.Tipo != TipoEnvioEleventa.AjusteDeConteo
            && e.Tipo != TipoEnvioEleventa.Producto && e.Tipo != TipoEnvioEleventa.Departamento && e.Tipo != TipoEnvioEleventa.Recepcion, ct);

    /// <summary>
    /// Si ese turno del POS escribió algo en el turno del puente: alguna venta, movimiento o devolución suya llegó a eleventa desde que
    /// el puente lo anotó. Si no, su corte no le anota a ese turno lo que faltó o sobró: su efectivo no está en él. Es el turno del POS
    /// que venía de antes de prender el turno propio y se corta ya prendido (matriz, 2026-11-29: el faltante de $375 de un turno del
    /// día anterior quedó como salida en el turno nuevo de eleventa, que cerró con efectivo negativo).
    /// </summary>
    public static async Task<bool> EscribioEnElAsync(PosDbContext db, TurnoPropioDeEleventa propio, Guid turnoDelPos, CancellationToken ct = default)
    {
        var llegaron = db.EnviosAEleventa.AsNoTracking().Where(e => e.Estado == EstadoEnvioEleventa.Enviada && e.UltimoIntentoUtc >= propio.InicioUtc);
        return await llegaron.AnyAsync(e => e.VentaId != null && db.Ventas.Any(v => v.Id == e.VentaId && v.TurnoId == turnoDelPos), ct)
            || await llegaron.AnyAsync(e => e.MovimientoId != null && db.MovimientosCaja.Any(m => m.Id == e.MovimientoId && m.TurnoId == turnoDelPos), ct)
            || await llegaron.AnyAsync(e => e.DevolucionId != null && db.Devoluciones.Any(d => d.Id == e.DevolucionId && d.TurnoId == turnoDelPos), ct);
    }

    /// <summary>
    /// Lo que dice la pantalla si el turno del puente lleva más de <see cref="HorasParaAvisar"/> horas abierto: algún turno del POS
    /// sigue abierto (el del celular puede durar días) y el de eleventa no se cierra hasta su corte. Vacío si no.
    /// </summary>
    public static async Task<string?> AvisoAsync(PosDbContext db, DateTime ahoraUtc, CancellationToken ct = default)
    {
        var limite = ahoraUtc.AddHours(-HorasParaAvisar);
        var viejo = await db.Set<TurnoPropioDeEleventa>().AsNoTracking().Where(t => t.CerradoUtc == null && t.TurnoEleventa != null && t.InicioUtc < limite)
            .OrderBy(t => t.InicioUtc).FirstOrDefaultAsync(ct);
        if (viejo is null)
            return null;
        var abiertos = await (from t in db.Turnos.AsNoTracking()
                              where t.CerradoUtc == null
                              join c in db.Cajas.AsNoTracking() on t.CajaId equals c.Id
                              join u in db.Usuarios.AsNoTracking() on t.CajeroId equals u.Id
                              orderby t.AbiertoUtc
                              select new { Caja = c.Nombre, Cajero = u.Nombre }).ToListAsync(ct);
        return LlevaAbierto(HoraMexico.ALocal(viejo.InicioUtc), abiertos.Select(t => $"el de {t.Cajero} en «{t.Caja}»").ToList());
    }
}
