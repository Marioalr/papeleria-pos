using System.Globalization;
using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Datos;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Avisos;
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
/// <item>el corte se hace aquí (el corte Z de cada caja), no en eleventa. El turno del puente es de los turnos del POS que escribieron en
/// él (<see cref="TurnosDeAsync"/>, por el turno del puente de cada envío, sin comparar horas). El corte Z de uno de ellos anota ahí lo que
/// le faltó o le sobró, y lo cierra si con eso terminó: ninguno de esos turnos sigue abierto aquí, y no falta por llegar el cierre de uno de
/// ellos ni nada sin confirmar (<see cref="ComoVa"/>). Si termina sin un corte (lo que subió tarde, un puente atrasado), lo cierra la vuelta
/// de la bandeja; lo de un turno que no escribió en él nunca entra en uno que terminó: el puente lo cierra y abre otro
/// (<see cref="DondeVaAsync"/>; auditoría 2, A11-61). Un turno del POS que no ha escrito en él no lo detiene; uno que sí y se queda abierto
/// días (el del celular) lo deja abierto esos días, y la pantalla lo avisa (<see cref="AvisoAsync"/>);</item>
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

    /// <summary>
    /// Lo que dice la pantalla del turno del puente que lleva más de la cuenta abierto, con turnos del POS que escribieron en él y siguen
    /// abiertos aquí (solo esos: uno que no escribió en él no lo detiene).
    /// </summary>
    public static string LlevaAbierto(DateTime inicioLocal, IReadOnlyList<string> turnosAbiertos) =>
        $"{Desde(inicioLocal)}se cierra con el corte del último turno que escribió en él y sigue abierto aquí ({string.Join(", ", turnosAbiertos)}). "
        + "Si ese corte ya se hizo sin conexión, se cierra en cuanto llegue.";

    private static string Desde(DateTime inicioLocal) => $"El turno del POS en eleventa lleva abierto desde el {inicioLocal:dd/MM HH:mm}: ";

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

    // ── Quién cierra el turno del puente (auditoría 2, A11-61) ──

    /// <summary>
    /// Si algo de ese turno del POS está en eleventa (<c>Enviada</c>): una venta, una entrada o salida, una devolución o cancelación, o una
    /// devolución de un ticket de eleventa. Con <paramref name="propioId"/>, solo lo que fue a ese turno del puente
    /// (<see cref="EnvioAEleventa.TurnoPropioId"/>); sin él, a cualquiera. Su cierre no cuenta: sin turno del puente abierto queda enviado sin
    /// escribir nada. Cada pregunta va desde el turno del POS, por los índices de cada tabla y de la bandeja: no recorre la bandeja (con un año
    /// de bandeja, unos milisegundos). La de las ventas dice <c>Tipo = 'Venta'</c>: el índice de <c>VentaId</c> es solo de las ventas (una
    /// cancelación o devolución lleva la venta que devuelve, que puede ser de otro turno).
    /// </summary>
    public static async Task<bool> EscribioAsync(PosDbContext db, Guid turnoDelPos, Guid? propioId = null, CancellationToken ct = default)
    {
        var enviados = db.EnviosAEleventa.AsNoTracking().Where(e => e.Estado == EstadoEnvioEleventa.Enviada);
        if (propioId is { } propio)
            enviados = enviados.Where(e => e.TurnoPropioId == propio);
        return await db.Ventas.AsNoTracking().AnyAsync(v => v.TurnoId == turnoDelPos
                   && enviados.Any(e => e.Tipo == TipoEnvioEleventa.Venta && e.VentaId == v.Id), ct)
            || await db.MovimientosCaja.AsNoTracking().AnyAsync(m => m.TurnoId == turnoDelPos
                   && enviados.Any(e => e.Tipo == TipoEnvioEleventa.MovimientoDeCaja && e.MovimientoId == m.Id), ct)
            || await db.Devoluciones.AsNoTracking().AnyAsync(d => d.TurnoId == turnoDelPos
                   && enviados.Any(e => (e.Tipo == TipoEnvioEleventa.Devolucion || e.Tipo == TipoEnvioEleventa.Cancelacion) && e.DevolucionId == d.Id), ct)
            || await db.Set<DevolucionDeEleventa>().AsNoTracking().AnyAsync(d => d.TurnoId == turnoDelPos
                   && enviados.Any(e => e.Tipo == TipoEnvioEleventa.DevolucionDeEleventa && e.DevolucionDeEleventaId == d.Id), ct);
    }

    /// <summary>
    /// Si ese turno del POS escribió en ese turno del puente: algo suyo está en él (<see cref="EscribioAsync"/>). Si no, su corte no le anota
    /// lo que faltó o sobró: su efectivo no está en él (matriz, 2026-11-29: el faltante de un turno del día anterior quedó como salida en el
    /// turno nuevo de eleventa, que cerró con efectivo negativo). Sin comparar horas: por el turno del puente de cada envío (A11-61).
    /// </summary>
    public static Task<bool> EscribioEnElAsync(PosDbContext db, TurnoPropioDeEleventa propio, Guid turnoDelPos, CancellationToken ct = default) =>
        EscribioAsync(db, turnoDelPos, propio.Id, ct);

    /// <summary>
    /// El fondo del turno del puente que abre algo de ese turno del POS (R1-a): el suyo, si nada suyo ha entrado todavía a eleventa; 0 si ya
    /// entró algo, porque su fondo ya fue con el turno del puente que lo abrió (o nunca debía ir: lo abrió otro turno del POS).
    /// </summary>
    public static async Task<long> FondoParaAbrirAsync(PosDbContext db, Guid turnoDelPos, long fondoCentavos, CancellationToken ct = default) =>
        await EscribioAsync(db, turnoDelPos, ct: ct) ? 0 : fondoCentavos;

    /// <summary>«Los turnos de A»: los turnos del POS con algo <c>Enviada</c> en ese turno del puente, por la columna de cada envío.</summary>
    public static async Task<List<Guid>> TurnosDeAsync(PosDbContext db, Guid propioId, CancellationToken ct = default)
    {
        var enviados = db.EnviosAEleventa.AsNoTracking().Where(e => e.TurnoPropioId == propioId && e.Estado == EstadoEnvioEleventa.Enviada);
        var ventas = from e in enviados
                     where e.Tipo == TipoEnvioEleventa.Venta
                     join v in db.Ventas on e.VentaId equals v.Id
                     select v.TurnoId;
        var movimientos = from e in enviados
                          where e.Tipo == TipoEnvioEleventa.MovimientoDeCaja
                          join m in db.MovimientosCaja on e.MovimientoId equals m.Id
                          select m.TurnoId;
        var devoluciones = from e in enviados
                           where e.Tipo == TipoEnvioEleventa.Devolucion || e.Tipo == TipoEnvioEleventa.Cancelacion
                           join d in db.Devoluciones on e.DevolucionId equals d.Id
                           select d.TurnoId;
        var deEleventa = from e in enviados
                         where e.Tipo == TipoEnvioEleventa.DevolucionDeEleventa
                         join d in db.Set<DevolucionDeEleventa>() on e.DevolucionDeEleventaId equals d.Id
                         select d.TurnoId;
        return await ventas.Union(movimientos).Union(devoluciones).Union(deEleventa).ToListAsync(ct);
    }

    /// <summary>
    /// Cómo va un turno del puente A (A11-61).
    /// <list type="bullet">
    /// <item><b>Huérfano:</b> ninguno de sus turnos (<see cref="TurnosDeAsync"/>) sigue abierto aquí. Un turno del POS que no ha escrito en A
    /// no cuenta, esté abierto o no.</item>
    /// <item><b>Retenido:</b> está pendiente el cierre de uno de sus turnos, o algo que ya se intentó escribir en A sin confirmarse (pudo quedar
    /// allá). Lo por revisar, lo anotado a mano, lo descartado y lo que no lleva turno no cuentan.</item>
    /// <item><b>Terminó:</b> huérfano y no retenido. Entonces ya llegó el cierre de cada uno de sus turnos: cerrar un turno aquí encola su
    /// cierre en la misma transacción (<c>RegistroCaja</c>), así que ninguna diferencia se queda sin su turno del puente.</item>
    /// </list>
    /// </summary>
    /// <param name="Abiertos">Sus turnos que siguen abiertos aquí.</param>
    /// <param name="CierresPendientes">Sus turnos cuyo cierre sigue pendiente.</param>
    /// <param name="SinConfirmar">Cuántos más se intentaron escribir en él y siguen pendientes.</param>
    public sealed record ComoVa(IReadOnlyList<Guid> Turnos, IReadOnlyList<Guid> Abiertos, IReadOnlyList<Guid> CierresPendientes, int SinConfirmar)
    {
        public bool Huerfano => Abiertos.Count == 0;
        public bool Retenido => CierresPendientes.Count > 0 || SinConfirmar > 0;
        public bool Termino => Huerfano && !Retenido;
    }

    /// <param name="sinContar">El cierre que se está mandando (el corte de uno de sus turnos): lo demás es lo que cuenta.</param>
    public static async Task<ComoVa> ComoVaAsync(PosDbContext db, Guid propioId, Guid? sinContar = null, CancellationToken ct = default)
    {
        var turnos = await TurnosDeAsync(db, propioId, ct);
        var abiertos = await db.Turnos.AsNoTracking().Where(t => turnos.Contains(t.Id) && t.CerradoUtc == null).Select(t => t.Id).ToListAsync(ct);
        var otro = sinContar ?? Guid.Empty;
        var pendientes = await db.EnviosAEleventa.AsNoTracking()
            .Where(e => e.Estado == EstadoEnvioEleventa.Pendiente && e.Id != otro
                && (e.TurnoPropioId == propioId || e.Tipo == TipoEnvioEleventa.CierreDeTurno && e.TurnoId != null && turnos.Contains(e.TurnoId.Value)))
            .Select(e => new { e.Tipo, e.TurnoId }).ToListAsync(ct);
        var cierres = pendientes.Where(e => e is { Tipo: TipoEnvioEleventa.CierreDeTurno, TurnoId: { } t } && turnos.Contains(t)).Select(e => e.TurnoId!.Value).ToList();
        return new ComoVa(turnos, abiertos, cierres, pendientes.Count - cierres.Count);
    }

    /// <summary>Dónde va algo de un turno del POS que lleva turno (R-d, A11-61).</summary>
    public enum DondeVa
    {
        /// <summary>No hay turno del puente abierto: se abre uno, con el fondo según <see cref="FondoParaAbrirAsync"/>.</summary>
        AbrirUno,

        /// <summary>En el abierto: su turno ya escribió en él, o el abierto tiene un turno del POS abierto (dos cajas a la vez).</summary>
        EnElAbierto,

        /// <summary>
        /// En el abierto, compartido: está huérfano, pero retenido (el cierre de uno de sus turnos, o algo sin confirmar, todavía puede llegar).
        /// Nada espera: una caja nunca detiene lo de otra (2026-11-09).
        /// </summary>
        CompartidoHuerfano,

        /// <summary>El abierto terminó: el puente lo cierra (sin diferencia) y abre otro, con el fondo según <see cref="FondoParaAbrirAsync"/>.</summary>
        CerrarYAbrir,
    }

    /// <summary>Dónde va algo de ese turno del POS en esa caja de eleventa (R-d). Solo lee la base del POS.</summary>
    public static async Task<(DondeVa Donde, TurnoPropioDeEleventa? Abierto)> DondeVaAsync(PosDbContext db, int cajaEleventa, Guid? turnoDelPos,
        CancellationToken ct = default)
    {
        if (await AbiertoAsync(db, cajaEleventa, ct) is not { } abierto)
            return (DondeVa.AbrirUno, null);
        if (turnoDelPos is not { } turno || await EscribioAsync(db, turno, abierto.Id, ct))
            return (DondeVa.EnElAbierto, abierto);
        var como = await ComoVaAsync(db, abierto.Id, ct: ct);
        return (!como.Huerfano ? DondeVa.EnElAbierto : como.Retenido ? DondeVa.CompartidoHuerfano : DondeVa.CerrarYAbrir, abierto);
    }

    /// <summary>La clave del aviso del módulo Eleventa de un turno del puente que terminó y el puente no pudo cerrar (R-c).</summary>
    public const string ClaveSinCerrar = "turno-del-puente-sin-cerrar";

    /// <summary>El título de ese aviso.</summary>
    public const string SinCerrarTitulo = "El turno del puente no se pudo cerrar";

    private const string SinCerrarInicio = "El turno del POS en eleventa ya no tiene ningún turno abierto aquí y el puente no lo pudo cerrar: ";

    /// <summary>Lo que dice ese aviso: el motivo, y que se vuelve a intentar solo.</summary>
    public static string SinCerrar(string motivo) => $"{SinCerrarInicio}{motivo} Se vuelve a intentar solo en cada vuelta.";

    /// <summary>Lo que dice algo de la bandeja que espera porque antes hay que cerrar el turno del puente anterior y no se pudo (R-d).</summary>
    public static string AntesCerrar(string motivo) =>
        $"No se pudo cerrar en eleventa el turno del puente anterior: {motivo} Esto espera y se vuelve a intentar.";

    /// <summary>
    /// Lo que dice la pantalla si el turno del puente lleva más de <see cref="HorasParaAvisar"/> horas abierto, con lo que de veras lo tiene
    /// abierto (A11-61): sus turnos del POS que siguen abiertos (el del celular puede durar días); o, sin ninguno, el cierre que falta que
    /// llegue o lo que falta confirmar; o que ya terminó y el puente lo cierra en cuanto pueda escribir, o por qué no pudo. Vacío si no.
    /// </summary>
    public static async Task<string?> AvisoAsync(PosDbContext db, DateTime ahoraUtc, CancellationToken ct = default)
    {
        var limite = ahoraUtc.AddHours(-HorasParaAvisar);
        var viejo = await db.Set<TurnoPropioDeEleventa>().AsNoTracking().Where(t => t.CerradoUtc == null && t.TurnoEleventa != null && t.InicioUtc < limite)
            .OrderBy(t => t.InicioUtc).FirstOrDefaultAsync(ct);
        if (viejo is null)
            return null;
        var inicio = HoraMexico.ALocal(viejo.InicioUtc);
        var como = await ComoVaAsync(db, viejo.Id, ct: ct);
        if (!como.Huerfano)
            return LlevaAbierto(inicio, (await QuienesAsync(db, como.Abiertos, ct)).Select(t => $"el de {t.Cajero} en «{t.Caja}»").ToList());
        if (como.CierresPendientes.Count > 0)
        {
            var quienes = (await QuienesAsync(db, como.CierresPendientes, ct)).Select(t => $"{t.Cajero} en «{t.Caja}»").ToList();
            return $"{Desde(inicio)}ya no le queda ningún turno abierto aquí: se cierra solo en cuanto "
                + (quienes.Count == 1 ? $"llegue a eleventa el corte del turno de {quienes[0]}."
                    : $"lleguen a eleventa los cortes de los turnos de {string.Join(", ", quienes[..^1])} y {quienes[^1]}.");
        }
        if (como.SinConfirmar > 0)
            return $"{Desde(inicio)}ya no le queda ningún turno abierto aquí: se cierra solo en cuanto se confirme en eleventa lo que se le intentó mandar "
                + $"({como.SinConfirmar.ToString(CultureInfo.InvariantCulture)} por mandar).";
        var sinCerrar = await db.Avisos.AsNoTracking().Where(a => a.Modulo == ModulosDeAvisos.Eleventa.Clave && a.Clave == ClaveSinCerrar && a.RetiradoUtc == null)
            .Select(a => a.Texto).FirstOrDefaultAsync(ct);
        return sinCerrar is { } texto && texto.StartsWith(SinCerrarInicio, StringComparison.Ordinal)
            ? $"{Desde(inicio)}el puente no lo pudo cerrar: {texto[SinCerrarInicio.Length..]}"
            : $"{Desde(inicio)}ya no le queda ningún turno abierto aquí: el puente lo cierra solo en cuanto pueda escribir en eleventa.";
    }

    /// <summary>De quién y de qué caja es cada uno de esos turnos del POS, en el orden en que se abrieron.</summary>
    private static async Task<List<(string Cajero, string Caja)>> QuienesAsync(PosDbContext db, IReadOnlyList<Guid> turnos, CancellationToken ct) =>
        (await (from t in db.Turnos.AsNoTracking()
                where turnos.Contains(t.Id)
                join c in db.Cajas.AsNoTracking() on t.CajaId equals c.Id
                join u in db.Usuarios.AsNoTracking() on t.CajeroId equals u.Id
                orderby t.AbiertoUtc
                select new { Caja = c.Nombre, Cajero = u.Nombre }).ToListAsync(ct))
        .Select(t => (t.Cajero, t.Caja)).ToList();
}
