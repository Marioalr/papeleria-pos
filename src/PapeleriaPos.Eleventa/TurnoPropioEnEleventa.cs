using System.Globalization;

namespace PapeleriaPos.Eleventa;

/// <summary>
/// El turno propio de la caja nueva en eleventa (decisión del dueño, 2026-11-28; docs/migracion-eleventa.md, «El turno propio»).
/// <para>
/// Lo que se vio ese día en la tienda, con la base real: eleventa escribe los acumulados del turno y del día (<c>TURNOS</c>,
/// <c>CORTE_OPERACIONES</c>, <c>CORTE_VENTAS_POR_DEPTO</c>, <c>CORTE_VENTAS_DEPTO_OPERACIONES</c>) como valores absolutos, desde su
/// memoria: cada venta de eleventa borra del turno lo que el puente le sumó. El ticket, sus artículos y la existencia quedan bien; el
/// corte sale corto. Compartiendo el turno con un eleventa abierto (<see cref="CorteEnElPiloto"/>, <see cref="TurnosDelPiloto"/>) no
/// tiene arreglo.
/// </para>
/// <para>
/// Con <c>Eleventa:TurnoPropio</c> la caja nueva tiene en eleventa su propia caja (una de <c>CAJAS</c> que ningún eleventa tiene
/// abierta) y su propio turno:
/// </para>
/// <list type="bullet">
/// <item>el puente abre el turno, como lo abre eleventa, con lo primero que manda cada turno de la caja nueva, con la hora en que se
/// abrió aquí (<c>INICIO_EN</c>), y lo cierra con el corte Z de la caja nueva (<c>EnvioEleventa.CerrarTurnoAsync</c>):
/// el corte de esa caja se hace aquí, no en eleventa;</item>
/// <item>la guarda contra el turno ajeno: solo se escribe en el turno que el puente abrió para el turno de aquí que manda. Si la caja
/// de eleventa tiene abierto otro (eleventa está abierto ahí, quedó uno viejo, u otra caja del POS usa la misma), no se escribe nada y
/// lo que se manda espera en la bandeja (<see cref="TurnoAjeno"/>); tampoco se abre un turno en una caja a la que eleventa entró hace
/// poco (<see cref="CajaEnUso"/>). Así, puesto por error sobre la caja que usa un eleventa, no escribe;</item>
/// <item>el turno de aquí no adopta nada ni toma el corte de eleventa, y sigue cobrando solo en efectivo mientras se escriba en
/// eleventa (<see cref="SoloEfectivoEnElPiloto"/>).</item>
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

    private const string Inicio = "En eleventa la caja ";

    /// <summary>
    /// Por qué lo que va a eleventa espera en la bandeja: la caja de eleventa tiene abierto un turno que no es el de esta caja. Se manda
    /// solo en cuanto ese turno se cierre.
    /// </summary>
    public static string TurnoAjeno(int caja, DateTime abiertoLocal) =>
        $"{Inicio}{Numero(caja)} tiene un turno abierto que no es de esta caja (abierto el {abiertoLocal:dd/MM HH:mm}): eleventa está abierto ahí, quedó un turno "
        + "viejo, u otra caja usa esa misma caja de eleventa. No se le escribe nada: lo que se cobre espera y se manda solo en cuanto ese turno se "
        + "cierre. Avísale al dueño.";

    /// <summary>Por qué tampoco se abre el turno: a esa caja de eleventa entraron hace poco, y no fue el puente.</summary>
    public static string CajaEnUso(int caja, DateTime ultimoIngresoLocal) =>
        $"{Inicio}{Numero(caja)} se usó hace poco (entraron el {ultimoIngresoLocal:dd/MM HH:mm}) y no fue esta caja: parece la caja de un eleventa en uso. Con "
        + "turno propio, esta caja necesita una caja de eleventa que nadie más use: revisa el número de caja de eleventa en la configuración. Lo "
        + "que se cobre espera. Avísale al dueño.";

    /// <summary>Si es una de las esperas del turno propio (no un rechazo de eleventa): se manda sola en cuanto se arregle.</summary>
    public static bool EsEspera(string mensaje) => mensaje.StartsWith(Inicio, StringComparison.Ordinal)
        && (mensaje.Contains(" tiene un turno abierto que no es de esta caja ", StringComparison.Ordinal) || mensaje.Contains(" se usó hace poco ", StringComparison.Ordinal));

    /// <summary>
    /// Por qué algo que llega después del cierre de su turno queda por revisar: su turno de eleventa ya se cerró con el corte de esta
    /// caja, que sí lo contó; allá ya no entra.
    /// </summary>
    public static string YaSeCerro(DateTime cerradoLocal) =>
        $"Su turno ya se cerró en eleventa ({cerradoLocal:dd/MM HH:mm}) con el corte de esta caja, y esto no alcanzó a llegar antes: el corte de aquí sí "
        + "lo contó. Si hace falta, anótalo a mano en eleventa.";

    /// <summary>
    /// Si un turno de eleventa (su <c>INICIO_EN</c>) es el que el puente abrió para el turno de la caja nueva que se abrió a esa hora:
    /// la misma hora, con un segundo de margen (Firebird guarda diezmilésimas, y el puente la escribe al milisegundo).
    /// </summary>
    public static bool EsElMismo(DateTime inicioEnEleventa, DateTime abiertoLocal) => (inicioEnEleventa - abiertoLocal).Duration() <= UnSegundo;

    /// <summary>Entre qué horas está el <c>INICIO_EN</c> del turno que el puente abrió para el de esa hora (<see cref="EsElMismo"/>).</summary>
    public static (DateTime Desde, DateTime Hasta) Margen(DateTime abiertoLocal) => (abiertoLocal - UnSegundo, abiertoLocal + UnSegundo);

    private static readonly TimeSpan UnSegundo = TimeSpan.FromSeconds(1);

    private static string Numero(int caja) => caja.ToString(CultureInfo.InvariantCulture);
}
