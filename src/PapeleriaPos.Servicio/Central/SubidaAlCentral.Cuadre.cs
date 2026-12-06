using System.Buffers.Binary;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Datos;
using PapeleriaPos.Datos.Central;
using PapeleriaPos.Nucleo.Avisos;
using PapeleriaPos.Nucleo.Central;
using PapeleriaPos.Nucleo.Control;

namespace PapeleriaPos.Servicio.Central;

/// <summary>Cómo va el cuadre con el central: los renglones de la tarjeta «Central» (docs/propuestas/central-cuadre.md, «Lo que se ve»).</summary>
public enum ComoVaElCuadre
{
    /// <summary>Todavía no hay ninguno.</summary>
    TodaviaNo = 0,
    /// <summary>La copia del central es igual a la tienda.</summary>
    Coincide = 1,
    /// <summary>Hay tablas que no coinciden y se están corrigiendo solas.</summary>
    Corrigiendo = 2,
    /// <summary>
    /// Hay tablas que no coinciden y no se corrigieron solas, o el corte de algún día no da lo mismo en el central con las filas
    /// iguales: hay que avisarle al dueño.
    /// </summary>
    Diferencia = 3,
    /// <summary>La tienda y el central tienen versiones distintas: no se compara, y no es una diferencia.</summary>
    VersionesDistintas = 4,
    /// <summary>El central todavía no cuadra (no tiene la ruta).</summary>
    CentralViejo = 5,
}

/// <summary>Lo que se sabe del cuadre, en memoria.</summary>
/// <param name="UltimoUtc">Cuándo fue el último, con el reloj de esta PC.</param>
/// <param name="Tablas">Las tablas que se están corrigiendo o, con una diferencia, las que no se corrigieron solas. Solo nombres.</param>
public sealed record CuadreDeLaTienda(ComoVaElCuadre Como, DateTime? UltimoUtc, IReadOnlyList<string> Tablas)
{
    /// <summary>
    /// Los días cuyo corte no da lo mismo en el central que en la tienda, con las filas iguales (paso 6d): el día y el nombre de
    /// sus partidas distintas, nunca un importe. Va en memoria: tras un reinicio lo repone el primer cuadre.
    /// </summary>
    public IReadOnlyList<DiaDistinto> Dias { get; init; } = [];
}

/// <summary>
/// El cuadre diario, del lado de la tienda (docs/propuestas/central-cuadre.md, «La réplica igual al original» y «Cuando no coincide»): cuando
/// la subida queda al día y toca, el trabajador manda el resumen de su base antes que cualquier lote nuevo. Si el central contesta que
/// alguna tabla no coincide, manda sus tramos, y con el detalle que vuelve marca en la bandeja lo distinto: sube por el camino de siempre y
/// se vuelve a cuadrar. El cuadre nunca escribe en las tablas del negocio: solo marcas en la bandeja, su aviso y sus notas en
/// <see cref="Secuencia"/>, que no sube.
/// <para>
/// Un cuadre que falla nunca detiene la subida: cualquier error es «no hubo cuadre», se anota en el registro y se reintenta con pausas
/// que crecen. Lo que lleva en memoria (qué se está corrigiendo, cuántas rondas) empieza de cero al reiniciar el servicio y al cambiar de
/// época. Lo único que sobrevive a un reinicio es qué tablas quedaron en diferencia (<see cref="DiferenciaDelCuadre"/>): la PC de la
/// tienda se apaga cada noche, y al prenderla la tienda sigue «solo avisa» en lugar de corregir otra vez lo que no se corrigió.
/// </para>
/// <para>
/// El día como negocio («El día cuadra como negocio», paso 6d): con el resumen van las partidas del corte de hoy y de los 7 días
/// anteriores (<see cref="DiasDelCuadre"/>), de la misma lectura. El central arma el mismo corte sobre su réplica y contesta qué
/// partidas no coinciden, por nombre. Si las filas coinciden y el día no, no hay nada que subir otra vez: la tienda solo avisa. Y con
/// la hora que contesta el central, avisa si el reloj de esta PC está mal.
/// </para>
/// </summary>
public sealed partial class SubidaAlCentral
{
    /// <summary>Con algo subido desde el último cuadre, cada cuánto se cuadra. Se confirma con lo que se mida en la tienda (paso 9).</summary>
    public static readonly TimeSpan CuadreCadaHora = TimeSpan.FromHours(1);

    /// <summary>Lo más que pasa entre dos cuadres aunque no haya subido nada. También lo que espera con versiones distintas o un central que no cuadra.</summary>
    public static readonly TimeSpan CuadreAlMenosCada = TimeSpan.FromDays(1);

    /// <summary>Lo menos que pasa entre dos cuadres de esta tienda.</summary>
    public static readonly TimeSpan EntreCuadres = TimeSpan.FromMinutes(1);

    /// <summary>Las rondas de corrección que caben en un día: con más, ya no se corrige hasta que pasen (los cuadres siguen).</summary>
    public const int RondasDelCuadrePorDia = 20;

    /// <summary>
    /// La clave del aviso del cuadre (módulo «central»): aparte de los de la subida (<see cref="Avisos"/>), para que su limpieza no lo
    /// quite. Se quita cuando un cuadre coincide, y al desenlazar.
    /// </summary>
    public const string AvisosDelCuadre = "cuadre:";

    /// <summary>Cuándo fue el último cuadre (segundos desde 1970, UTC), en <see cref="Secuencia"/>: sobrevive a un reinicio, para la tarjeta.</summary>
    public const string UltimoCuadre = "cuadre:ultimo";

    /// <summary>Cómo salió el último cuadre (un <see cref="ComoVaElCuadre"/>, como número), en <see cref="Secuencia"/>.</summary>
    public const string ComoSalioElCuadre = "cuadre:como";

    /// <summary>
    /// Con lo que empieza, en <see cref="Secuencia"/>, la nota de cada tabla que quedó en diferencia: sigue el nombre de la tabla, y el
    /// valor dice de qué época es (<see cref="NumeroDeLaEpoca"/>). Se quita cuando la tabla coincide y al desenlazar; la de otra época no
    /// cuenta, porque al empezar una se sube todo y la cuenta empieza de cero.
    /// </summary>
    public const string DiferenciaDelCuadre = "cuadre:diferencia:";

    /// <summary>Con lo que empieza todo lo que el cuadre anota en <see cref="Secuencia"/>.</summary>
    private const string NotasDelCuadre = "cuadre:";

    /// <summary>El título del aviso de una diferencia que no se corrigió sola.</summary>
    public const string CuadreNoCoincide = "La copia del central no coincide con la tienda";

    /// <summary>La clave del aviso de la diferencia de tablas.</summary>
    private const string AvisoDeLaDiferencia = AvisosDelCuadre + "diferencia";

    /// <summary>La clave del aviso de un día cuyo corte no da lo mismo en el central con las filas iguales.</summary>
    public const string AvisoDelDia = AvisosDelCuadre + "dia";

    /// <summary>El título de ese aviso.</summary>
    public const string DiaNoCoincide = "El corte del día no da lo mismo en el central";

    /// <summary>La clave del aviso del reloj.</summary>
    public const string AvisoDelReloj = AvisosDelCuadre + "reloj";

    /// <summary>
    /// El título del aviso del reloj. El aviso se ve en todas las cajas, así que dice de qué PC habla: la del servicio, que es la
    /// que le pone la hora a las ventas.
    /// </summary>
    public const string RelojMal = "El reloj de la PC del servicio está mal";

    /// <summary>Lo más que puede diferir el reloj de esta PC del que contesta el central sin que se avise.</summary>
    public static readonly TimeSpan RelojMalDesde = TimeSpan.FromMinutes(10);

    /// <summary>Lo más que crece la pausa entre dos intentos de un cuadre que no se pudo hacer.</summary>
    private static readonly TimeSpan PausaMaximaDelCuadre = TimeSpan.FromHours(1);

    /// <summary>La medida de una ronda de la que no se sabe en cuántos tramos no coincide (el detalle no cupo o no llegó): más que todos.</summary>
    private const int TodosLosTramos = ContratoDelCuadre.Tramos + 1;

    /// <summary>La versión de este programa, como la pide el contrato (<see cref="ContratoDelCuadre.ProgramaDe"/>); si no la tiene, «0».</summary>
    private static readonly string Programa = ContratoDelCuadre.ProgramaDe(typeof(SubidaAlCentral).Assembly);

    /// <summary>Una tabla que el central dijo que no coincide, mientras no vuelva a coincidir.</summary>
    private sealed class TablaEnCorreccion
    {
        /// <summary>Falta pedir su detalle (mandar sus tramos).</summary>
        public bool PorDetallar = true;
        /// <summary>En cuántos tramos no coincidía en su última ronda; nada si todavía no lleva ninguna.</summary>
        public int? Tramos;
        /// <summary>El cambio de su última ronda: dos peticiones en el mismo cambio son una sola ronda, como las cuenta el central.</summary>
        public long Hasta = -1;
        /// <summary>Las rondas seguidas sin mejorar.</summary>
        public int SinMejorar;
        /// <summary>Ya no se corrige sola: solo se avisa.</summary>
        public bool EnDiferencia;
    }

    /// <summary>La época de lo que sigue: en otra, todo lo pendiente se olvida.</summary>
    private Guid? _epocaDelCuadre;
    /// <summary>El último cuadre que el central contestó en esta corrida y en esta época (nada: toca el primero).</summary>
    private DateTime? _ultimoCuadreUtc;
    /// <summary>Hasta cuándo no se intenta otro (las pausas de «otro instante», «espera», versiones distintas y de lo que falla).</summary>
    private DateTime _noCuadrarAntesDe = DateTime.MinValue;
    /// <summary>La pausa del siguiente intento que falle: empieza en <see cref="EntreCuadres"/> y crece hasta <see cref="PausaMaximaDelCuadre"/>.</summary>
    private TimeSpan _pausaDelCuadre = EntreCuadres;
    /// <summary>El último intento no llegó a compararse: se repite al pasar <see cref="_noCuadrarAntesDe"/>, sin esperar la hora.</summary>
    private bool _reintentarElCuadre;
    /// <summary>El central aceptó algún lote desde el último cuadre.</summary>
    private bool _subioDesdeElCuadre;
    /// <summary>Falta mirar si lo que subió traía el cierre del día.</summary>
    private bool _revisarElCierreDelDia;
    /// <summary>Se marcó algo por el cuadre y falta el cuadre que lo compruebe.</summary>
    private bool _corrigiendo;
    private readonly SortedDictionary<string, TablaEnCorreccion> _enCorreccion = new(StringComparer.Ordinal);
    /// <summary>
    /// Los tramos que se mandaron en un cambio sin que llegara la respuesta. El central guarda el cuadre antes de contestar, así que pudo
    /// contar esa ronda: se repite en el mismo cambio (para él es la misma) o, si el cambio ya es otro, se corrige sin el detalle.
    /// </summary>
    private (long Hasta, IReadOnlyList<string> Tablas)? _tramosSinRespuesta;
    /// <summary>Cuándo fue cada ronda de corrección de las últimas 24 horas (<see cref="RondasDelCuadrePorDia"/>).</summary>
    private readonly List<DateTime> _rondasDelCuadre = [];
    private bool _topeDeRondasDicho;
    /// <summary>Si hay aviso de la diferencia (nulo: no se sabe, al arrancar).</summary>
    private bool? _avisoDelCuadre;
    /// <summary>Los días cuyo corte no da lo mismo en el central, con las filas iguales, según el último cuadre que los comparó.</summary>
    private IReadOnlyList<DiaDistinto> _diasDistintos = [];
    /// <summary>Si hay aviso de un día que no coincide (nulo: no se sabe, al arrancar).</summary>
    private bool? _avisoDelDia;
    /// <summary>Si hay aviso del reloj (nulo: no se sabe, al arrancar).</summary>
    private bool? _avisoDelReloj;
    /// <summary>Si ya se leyó lo que la base tenía anotado del último cuadre.</summary>
    private bool _cuadreLeido;
    /// <summary>
    /// Las tablas que la base tenía anotadas en diferencia al arrancar, cada una con su época: esperan al primer cuadre, que es el que
    /// sabe en qué época va la base.
    /// </summary>
    private Dictionary<string, long>? _diferenciasLeidas;
    /// <summary>Las tablas que la base tiene anotadas en diferencia, de esta época (nulo: no se sabe, y la siguiente vez se escriben).</summary>
    private HashSet<string>? _diferenciasAnotadas;
    /// <summary>Sin enlace, si ya se quitó todo lo del cuadre.</summary>
    private bool _sinCuadre;
    /// <summary>Si no se pudo quitar, cuándo se intenta otra vez: no en cada vuelta.</summary>
    private DateTime _quitarLoDelCuadreDesde = DateTime.MinValue;
    private volatile CuadreDeLaTienda _cuadre = new(ComoVaElCuadre.TodaviaNo, null, []);

    /// <summary>Cómo va el cuadre, para la tarjeta.</summary>
    public CuadreDeLaTienda Cuadre => _cuadre;

    private bool PuedeCorregir => _rondasDelCuadre.Count < RondasDelCuadrePorDia;

    private bool HayPorCorregir => _corrigiendo || _tramosSinRespuesta is not null || _enCorreccion.Values.Any(t => t.PorDetallar && !t.EnDiferencia);

    /// <summary>Las tablas cuyo detalle falta pedir, a lo más las que caben en una petición; sin <paramref name="yaPedidas"/>.</summary>
    private List<string> PorDetallar(IReadOnlySet<string>? yaPedidas = null) =>
        _enCorreccion.Where(t => t.Value is { PorDetallar: true, EnDiferencia: false } && yaPedidas?.Contains(t.Key) != true)
            .Select(t => t.Key).Take(ContratoDelCuadre.TablasConTramosMaximas).ToList();

    /// <summary>El central aceptó un lote: hubo algo que subir desde el último cuadre.</summary>
    private void AlSubirParaElCuadre() => (_subioDesdeElCuadre, _revisarElCierreDelDia) = (true, true);

    /// <summary>
    /// Empieza una época (la subida completa): lo pendiente del cuadre se olvida, y el primero de la época nueva va en cuanto termine de
    /// subir, porque es la prueba de que esa subida dejó la réplica igual. El aviso de una diferencia se queda hasta que un cuadre coincida.
    /// </summary>
    private void OlvidarLoPendienteDelCuadre()
    {
        _enCorreccion.Clear();
        _rondasDelCuadre.Clear();
        (_epocaDelCuadre, _ultimoCuadreUtc, _tramosSinRespuesta) = (null, null, null);
        (_corrigiendo, _reintentarElCuadre, _subioDesdeElCuadre, _revisarElCierreDelDia, _topeDeRondasDicho) = (false, false, false, false, false);
        (_noCuadrarAntesDe, _pausaDelCuadre) = (DateTime.MinValue, EntreCuadres);
        // Lo que la base tenga anotado en diferencia puede ser de la época de antes: el siguiente cuadre lo deja como esté.
        _diferenciasAnotadas = null;
    }

    /// <summary>
    /// Sin enlace no hay cuadre: se quita su aviso, lo anotado y lo que llevaba en memoria. Una vez, no en cada vuelta; con el central
    /// apagado (como viene) no hay nada que quitar y solo lee. Si falla, lo dice en el registro y lo intenta más tarde.
    /// </summary>
    private async Task SinEnlaceNoHayCuadreAsync(PosDbContext db, CancellationToken ct)
    {
        var ahora = reloj.GetUtcNow().UtcDateTime;
        // Si el reloj de la PC se atrasó, no se espera a una hora que quedó lejos.
        if (_quitarLoDelCuadreDesde > ahora + CadaCuantoLosAvisosDelEnlace)
            _quitarLoDelCuadreDesde = ahora;
        if (_sinCuadre || ahora < _quitarLoDelCuadreDesde)
            return;
        try
        {
            if (await IdentidadDeLaInstalacion.SucursalAsync(db, ct) is { } sucursal
                && await new RegistroAvisos(db).QuitarAsync(sucursal, ModulosDeAvisos.Central.Clave, AvisosDelCuadre, ct: ct) > 0)
                await db.SaveChangesAsync(ct);
            // Lo común es que no haya nada (el central apagado, como viene): entonces solo se lee.
            if (await db.Secuencias.AnyAsync(s => s.Nombre.StartsWith(NotasDelCuadre), ct))
                await db.Secuencias.Where(s => s.Nombre.StartsWith(NotasDelCuadre)).ExecuteDeleteAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            log.LogWarning(ex, "Cuadre con el central: sin enlace, no se pudo quitar lo que quedaba del cuadre; se reintenta más tarde.");
            db.ChangeTracker.Clear();
            _quitarLoDelCuadreDesde = ahora + CadaCuantoLosAvisosDelEnlace;
            return;
        }
        OlvidarLoPendienteDelCuadre();
        (_avisoDelCuadre, _cuadreLeido, _sinCuadre) = (false, true, true);
        (_diferenciasLeidas, _diferenciasAnotadas) = (null, []);
        (_diasDistintos, _avisoDelDia, _avisoDelReloj) = ([], false, false);
        _cuadre = new CuadreDeLaTienda(ComoVaElCuadre.TodaviaNo, null, []);
    }

    /// <summary>
    /// Lo que la base tenía anotado del último cuadre, una vez por corrida: la tarjeta lo dice desde que arranca el servicio, con las
    /// tablas que estaban en diferencia. Si lo siguen estando lo decide el primer cuadre (<see cref="ReponerLasDiferencias"/>).
    /// </summary>
    private async Task LeerElCuadreAnotadoAsync(PosDbContext db, CancellationToken ct)
    {
        // Con enlace puede volver a haber algo del cuadre: si se desenlaza, se quita otra vez.
        _sinCuadre = false;
        if (_cuadreLeido)
            return;
        var anotado = await db.Secuencias.AsNoTracking().Where(s => s.Nombre.StartsWith(NotasDelCuadre)).ToDictionaryAsync(s => s.Nombre, s => s.Valor, ct);
        var diferencias = anotado.Where(a => a.Key.StartsWith(DiferenciaDelCuadre, StringComparison.Ordinal))
            .ToDictionary(a => a.Key[DiferenciaDelCuadre.Length..], a => a.Value, StringComparer.Ordinal);
        if (anotado.TryGetValue(UltimoCuadre, out var segundos) && anotado.TryGetValue(ComoSalioElCuadre, out var como)
            && Enum.IsDefined((ComoVaElCuadre)como) && _cuadre.Como == ComoVaElCuadre.TodaviaNo)
        {
            // Solo nombres de tablas de este programa, aunque la nota diga otra cosa.
            var tablas = (ComoVaElCuadre)como == ComoVaElCuadre.Diferencia
                ? ResumenDeLaBase.Tablas.Select(t => t.Nombre).Where(diferencias.ContainsKey).Order(StringComparer.Ordinal).ToList() : [];
            _cuadre = new CuadreDeLaTienda((ComoVaElCuadre)como, DateTimeOffset.FromUnixTimeSeconds(segundos).UtcDateTime, tablas);
        }
        (_diferenciasLeidas, _diferenciasAnotadas, _cuadreLeido) = (diferencias, [.. diferencias.Keys], true);
    }

    /// <summary>
    /// Con la subida al día: si toca cuadrar, cuadra. Devuelve cuánto esperar para la siguiente vuelta, o nada si la subida sigue al día
    /// como estaba. Nunca lanza por algo del cuadre: lo que falle es «no hubo cuadre».
    /// </summary>
    private async Task<TimeSpan?> CuadrarSiTocaAsync(PosDbContext db, EnlaceGuardado enlazada, IServiceProvider servicios, CancellationToken ct)
    {
        var ahora = reloj.GetUtcNow().UtcDateTime;
        try
        {
            if (!await TocaCuadrarAsync(db, ahora, ct))
                return null;
            return await CuadrarAsync(db, enlazada, servicios.GetService<OpcionesEleventa>() ?? new OpcionesEleventa(), ahora, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Cuadre con el central: algo falló en esta PC y no hubo cuadre; se reintenta solo. La subida sigue.");
            db.ChangeTracker.Clear();
            DespuesDeNoCuadrar(ahora, null);
            return null;
        }
    }

    /// <summary>
    /// Si toca cuadrar ahora (docs/propuestas/central-cuadre.md, «Cada cuánto»). Lo común, que no toque, se decide con lo que hay en
    /// memoria: va en cada vuelta de la subida.
    /// </summary>
    private async Task<bool> TocaCuadrarAsync(PosDbContext db, DateTime ahora, CancellationToken ct)
    {
        // Si el reloj de la PC se atrasó (estaba adelantado y se corrigió), lo anotado quedó en el futuro: se cuenta desde ahora, para
        // no quedarse sin cuadrar hasta el siguiente reinicio. Ninguna pausa del cuadre pasa de un día.
        if (_ultimoCuadreUtc > ahora)
            _ultimoCuadreUtc = ahora;
        if (_noCuadrarAntesDe > ahora + CuadreAlMenosCada)
            _noCuadrarAntesDe = ahora + CuadreAlMenosCada;
        if (ahora < _noCuadrarAntesDe)
            return false;
        // Las rondas de hace más de un día ya no cuentan para el tope: si se había llegado a él, se vuelve a corregir.
        _rondasDelCuadre.RemoveAll(t => t > ahora || ahora - t >= TimeSpan.FromDays(1));
        // El primero desde que arrancó el servicio o desde que empezó la época; o uno que no llegó a compararse.
        if (_reintentarElCuadre || _ultimoCuadreUtc is not { } ultimo)
            return true;
        var paso = ahora - ultimo;
        if (paso < EntreCuadres)
            return false;
        // Una corrección pendiente: en cuanto sube, sin esperar la hora.
        if (HayPorCorregir && PuedeCorregir)
            return true;
        if (paso >= CuadreAlMenosCada)
            return true;
        if (!_subioDesdeElCuadre)
            return false;
        if (paso >= CuadreCadaHora)
            return true;
        // El cierre del día sube como cualquier otra cosa: se mira una vez por cada vez que sube algo.
        if (!_revisarElCierreDelDia)
            return false;
        _revisarElCierreDelDia = false;
        return await db.Bitacora.AsNoTracking().AnyAsync(
            b => b.Accion == AccionControlada.CorteDelDia && b.Resultado == ResultadoBitacora.Hecho && b.FechaUtc > ultimo, ct);
    }

    private async Task<TimeSpan?> CuadrarAsync(PosDbContext db, EnlaceGuardado enlazada, OpcionesEleventa eleventa, DateTime ahora, CancellationToken ct)
    {
        // Mientras se sube todo otra vez no hay cuadre.
        if (await BandejaDelCentral.SubidaCompletaAsync(db, ct) is null)
            return null;
        if (PuedeCorregir)
            _topeDeRondasDicho = false;
        else if (HayPorCorregir && !_topeDeRondasDicho)
        {
            log.LogWarning("Cuadre con el central: ya van {Rondas} rondas de corrección en un día; no se corrige más hasta que pasen. Los cuadres siguen.",
                RondasDelCuadrePorDia);
            _topeDeRondasDicho = true;
        }

        var pedidas = new HashSet<string>(StringComparer.Ordinal);
        var conTramos = PuedeCorregir ? PorDetallar() : [];
        // El corte se arma con el reloj fijo en la hora que va en el resumen: el central lo repite con esa misma.
        var delDia = new CorteQueSeCuadra(ahora, eleventa.CorteEnEleventa);
        while (true)
        {
            // Otra lectura de la base, con su propio instante. Si ya hay algo por subir, no hay cuadre: primero se sube. Los días
            // van solo en la petición sin tramos, que es la primera de casi todos los cuadres: la de los tramos es para corregir filas.
            if (await ResumenDeLaBase.DeLaTiendaAsync(db, conTramos, ct,
                    losDias: conTramos.Count > 0 ? null : (conexion, enLectura, sucursal) => LosDiasDelCuadre(conexion, enLectura, sucursal, delDia, ct))
                is not { } lectura)
                return null;
            if (lectura.Epoca != _epocaDelCuadre)
            {
                OlvidarLoPendienteDelCuadre();
                _epocaDelCuadre = lectura.Epoca;
                conTramos = [];
                ReponerLasDiferencias(lectura);
            }
            if (_tramosSinRespuesta is { } sinRespuesta && sinRespuesta.Hasta != lectura.Hasta)
            {
                if (PuedeCorregir)
                    return await CorregirSinElDetalleAsync(db, sinRespuesta.Tablas, sinRespuesta.Hasta, ahora, ct);
                // Con el tope de rondas del día no se corrige nada: esa ronda se deja pasar.
                _tramosSinRespuesta = null;
            }
            pedidas.UnionWith(conTramos);

            var resumen = new ResumenDelCuadre(ContratoDelCuadre.Cuadre, lectura.Sucursal, lectura.Epoca, lectura.Estructura, Programa, lectura.Hasta,
                ahora, eleventa.CorteEnEleventa, lectura.Tablas, lectura.Dias,
                conTramos.Count > 0 ? lectura.Tramos : null, eleventa.Piloto);
            var contestado = await PedirElCuadreAsync(enlazada, resumen, ct);
            if (contestado.SinRuta)
            {
                log.LogInformation("Cuadre con el central: el central todavía no cuadra (no tiene la ruta). Se pregunta otra vez mañana; la subida sigue.");
                (_ultimoCuadreUtc, _reintentarElCuadre, _noCuadrarAntesDe) = (ahora, false, ahora + CuadreAlMenosCada);
                await AnotarElCuadreAsync(db, ahora, ComoVaElCuadre.CentralViejo, [], ct);
                return null;
            }
            if (contestado.Respuesta is not { } respuesta)
            {
                if (conTramos.Count > 0 && contestado.PudoContarse)
                    _tramosSinRespuesta = (lectura.Hasta, conTramos);
                log.LogWarning("Cuadre con el central: no hubo cuadre ({PorQue}); se reintenta solo. La subida sigue.", contestado.PorQue);
                DespuesDeNoCuadrar(ahora, contestado.Esperar);
                return null;
            }
            // El central contestó con su hora, sea cual sea el resultado.
            await RevisarElRelojAsync(db, respuesta.AhoraUtc, ct);
            switch (respuesta.Resultado)
            {
                case ResultadoDelCuadre.OtroInstante:
                    return await ConOtroInstanteAsync(db, enlazada, lectura, respuesta, ahora, ct);
                case ResultadoDelCuadre.SinComparar:
                    log.LogInformation("Cuadre con el central: sin comparar, la tienda y el central tienen versiones distintas. Se intenta otra vez mañana.");
                    (_ultimoCuadreUtc, _reintentarElCuadre, _noCuadrarAntesDe) = (ahora, false, ahora + CuadreAlMenosCada);
                    await AnotarElCuadreAsync(db, ahora, ComoVaElCuadre.VersionesDistintas, [], ct);
                    return null;
                case ResultadoDelCuadre.Espera:
                    log.LogInformation("Cuadre con el central: el central no conoce todavía esta versión; espera a que se actualice.");
                    (_ultimoCuadreUtc, _reintentarElCuadre, _noCuadrarAntesDe) = (ahora, true, ahora + EnCuarentena);
                    await AnotarElCuadreAsync(db, ahora, ComoVaElCuadre.VersionesDistintas, [], ct);
                    return null;
            }

            // Se comparó en este cambio: lo que el central haya contado de una petición sin respuesta ya viene en esta.
            _tramosSinRespuesta = null;
            var marcadas = await ConLoComparadoAsync(db, lectura, conTramos, respuesta, ahora, ct);
            if (marcadas > 0)
                return TimeSpan.Zero;
            // Sin nada marcado la tienda sigue al día: de lo que falta detallar, lo que quepa en otra petición.
            conTramos = PuedeCorregir ? PorDetallar(pedidas) : [];
            if (conTramos.Count == 0)
                return null;
        }
    }

    /// <summary>
    /// Las partidas de cada día, de la misma lectura que el resumen; corre en su hilo de prioridad baja. Si el corte no se puede
    /// armar, los días van vacíos (así el central sabe que el día quedó sin comparar) y las filas se cuadran igual: queda en el
    /// registro, sin el mensaje de la falla, que puede traer un valor de la base.
    /// </summary>
    private IReadOnlyList<DiaDelCuadre> LosDiasDelCuadre(Microsoft.Data.Sqlite.SqliteConnection conexion, Microsoft.Data.Sqlite.SqliteTransaction lectura,
        Guid sucursal, CorteQueSeCuadra delDia, CancellationToken ct)
    {
        try
        {
            return DiasDelCuadre.DeUnaLecturaAsync(conexion, lectura, sucursal, delDia, ct).GetAwaiter().GetResult();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning("Cuadre con el central: no se pudo armar el corte de los últimos días ({Falla}); este cuadre va sin el día. Las filas se cuadran igual.",
                ex.GetType().Name);
            return [];
        }
    }

    /// <summary>
    /// El reloj de esta PC contra el del central, con cada respuesta suya: si difieren más de <see cref="RelojMalDesde"/>, pone un
    /// aviso en el «!» de las cajas, y lo quita solo cuando vuelven a coincidir. El cuadre no falla por esto (compara con la hora que
    /// dice la tienda), pero con el reloj mal las ventas quedan en el día equivocado. Una respuesta sin hora no dice nada.
    /// </summary>
    private async Task RevisarElRelojAsync(PosDbContext db, DateTime delCentralUtc, CancellationToken ct)
    {
        if (delCentralUtc.Year < 2000)
            return;
        if (delCentralUtc.Kind == DateTimeKind.Local)
            delCentralUtc = delCentralUtc.ToUniversalTime();
        var mal = (reloj.GetUtcNow().UtcDateTime - delCentralUtc).Duration() > RelojMalDesde;
        if (_avisoDelReloj == mal || await IdentidadDeLaInstalacion.SucursalAsync(db, ct) is not { } sucursal)
            return;
        var avisos = new RegistroAvisos(db);
        if (mal)
        {
            await avisos.PonerAsync(new AvisoNuevo(sucursal, ModulosDeAvisos.Central.Clave, AvisoDelReloj, NivelAviso.Atencion, RelojMal,
                "Revisa la fecha y la hora de Windows en la PC del servicio (la caja principal). Con la hora mal, las ventas quedan en el día equivocado."), ct);
            await db.SaveChangesAsync(ct);
            log.LogWarning("Cuadre con el central: el reloj de esta PC y el del central difieren más de {Minutos} minutos; se puso el aviso.",
                (int)RelojMalDesde.TotalMinutes);
        }
        else if (await avisos.QuitarAsync(sucursal, ModulosDeAvisos.Central.Clave, AvisoDelReloj, ct: ct) > 0)
            await db.SaveChangesAsync(ct);
        _avisoDelReloj = mal;
    }

    /// <summary>
    /// Al arrancar, con la época que dice la primera lectura: las tablas que la base tenía anotadas en diferencia en esta época lo siguen
    /// estando. La tienda no vuelve a pedir su detalle ni a marcarlas: solo avisa, hasta que un cuadre las compare y coincidan. Las
    /// anotadas en otra época, o de una tabla que este programa ya no sube, no cuentan y se quitan en la siguiente anotación.
    /// </summary>
    private void ReponerLasDiferencias(LecturaDelCuadre lectura)
    {
        if (_diferenciasLeidas is not { } leidas)
            return;
        _diferenciasLeidas = null;
        var deEstaEpoca = NumeroDeLaEpoca(lectura.Epoca);
        var mias = lectura.Tablas.Select(t => t.Tabla).ToHashSet(StringComparer.Ordinal);
        var siguen = leidas.Where(d => d.Value == deEstaEpoca && mias.Contains(d.Key)).Select(d => d.Key).ToList();
        foreach (var tabla in siguen)
            _enCorreccion[tabla] = new TablaEnCorreccion { PorDetallar = false, SinMejorar = ContratoDelCuadre.RondasSinMejorar, EnDiferencia = true };
        // Si había alguna que no sigue, lo anotado ya no es lo que hay: se escribe otra vez.
        _diferenciasAnotadas = siguen.Count == leidas.Count ? [.. siguen] : null;
    }

    /// <summary>La época como un número, que es lo que guarda <see cref="Secuencia"/>: sus 16 bytes en 8.</summary>
    private static long NumeroDeLaEpoca(Guid epoca)
    {
        Span<byte> bytes = stackalloc byte[16];
        epoca.TryWriteBytes(bytes);
        return BinaryPrimitives.ReadInt64LittleEndian(bytes) ^ BinaryPrimitives.ReadInt64LittleEndian(bytes[8..]);
    }

    /// <summary>
    /// «Otro instante» no es una diferencia. Si el central va atrás de lo que ya le había confirmado a esta base, o su réplica es de otra
    /// época, perdió algo que la tienda ya no tiene marcado: se sube todo con época nueva, como con un «hueco», sin esperar a la siguiente
    /// venta. Si va adelante, se reintenta con pausas que crecen (la copia vieja puesta a mano la detecta la subida antes de mandar nada).
    /// </summary>
    private async Task<TimeSpan?> ConOtroInstanteAsync(PosDbContext db, EnlaceGuardado enlazada, LecturaDelCuadre lectura, RespuestaDelCuadre respuesta,
        DateTime ahora, CancellationToken ct)
    {
        (_ultimoCuadreUtc, _reintentarElCuadre) = (ahora, true);
        if (respuesta.Epoca == lectura.Epoca && respuesta.Hasta >= lectura.Hasta)
        {
            _noCuadrarAntesDe = ahora + _pausaDelCuadre;
            _pausaDelCuadre = _pausaDelCuadre * 2 > PausaMaximaDelCuadre ? PausaMaximaDelCuadre : _pausaDelCuadre * 2;
            log.LogInformation("Cuadre con el central: otro instante (la tienda en el cambio {Tienda} y el central en el {Central}); se reintenta.",
                lectura.Hasta, respuesta.Hasta);
            return null;
        }
        _noCuadrarAntesDe = ahora + EntreCuadres;
        return await SubirTodoOtraVezAsync(db, enlazada, respuesta.Epoca == lectura.Epoca
            ? $"al cuadrar, el central va en el cambio {respuesta.Hasta} y esta base ya le había confirmado hasta {lectura.Hasta}: perdió algo "
                + "que la tienda ya no tiene marcado (¿se restauró el central?)"
            : $"al cuadrar, el central no tiene la réplica de la época {lectura.Epoca} que esta base ya le había subido (¿se restauró el central?)", ct);
    }

    /// <summary>
    /// Lo que se hace con un cuadre que sí se comparó («cuadra» o «distinto»): lo que ya coincide sale de la corrección, de las tablas
    /// que llegaron con sus tramos se marca lo distinto, y se anota cómo va. Devuelve cuántas filas marcó.
    /// </summary>
    private async Task<int> ConLoComparadoAsync(PosDbContext db, LecturaDelCuadre lectura, IReadOnlyList<string> conTramos, RespuestaDelCuadre respuesta,
        DateTime ahora, CancellationToken ct)
    {
        (_ultimoCuadreUtc, _reintentarElCuadre, _noCuadrarAntesDe, _pausaDelCuadre) = (ahora, false, DateTime.MinValue, EntreCuadres);
        (_subioDesdeElCuadre, _revisarElCierreDelDia, _corrigiendo) = (false, false, false);
        // Los nombres que contesta el central solo se buscan entre los de este programa: nunca van a una consulta.
        var mias = lectura.Tablas.Select(t => t.Tabla).ToHashSet(StringComparer.Ordinal);
        var distintas = respuesta.Distintas.Where(mias.Contains).ToHashSet(StringComparer.Ordinal);
        var sinComparar = respuesta.SinComparar.Where(mias.Contains).ToHashSet(StringComparer.Ordinal);
        // La que se comparó y coincide ya se corrigió. La que no se comparó no dice nada: se queda como venía.
        foreach (var tabla in _enCorreccion.Keys.Where(t => !distintas.Contains(t) && !sinComparar.Contains(t)).ToList())
            _enCorreccion.Remove(tabla);
        foreach (var tabla in distintas)
        {
            if (!_enCorreccion.TryGetValue(tabla, out var en))
                _enCorreccion[tabla] = en = new TablaEnCorreccion();
            // Sigue distinta y esta vez no llegó con sus tramos: hay que pedir su detalle (otra vez, si lo corregido no bastó).
            if (!conTramos.Contains(tabla))
                en.PorDetallar = true;
        }
        // De la que no se comparó no hay detalle que pedir: si se pidiera, se cuadraría cada minuto sin poder corregir nada.
        foreach (var tabla in sinComparar)
            if (_enCorreccion.TryGetValue(tabla, out var en))
                en.PorDetallar = false;

        var marcadas = 0;
        var huboRonda = false;
        foreach (var tabla in conTramos.Where(distintas.Contains))
        {
            var en = _enCorreccion[tabla];
            var detalle = respuesta.Detalle.FirstOrDefault(d => d.Tabla == tabla);
            en.PorDetallar = false;
            huboRonda = true;
            if (Ronda(en, lectura.Hasta, detalle is { Completo: true } ? detalle.Tramos.Count : TodosLosTramos))
                continue;
            var (marcadasPorLlave, saltadas) = detalle is { Tramos.Count: > 0 } ? await BandejaDelCentral.MarcarLoDistintoAsync(db, detalle, ct) : (0, 0);
            // Si el detalle no cupo (o no llegó ningún tramo), además la tabla entera: más barato que pedir el resto por partes.
            var porTabla = detalle is { Completo: true } ? 0 : await MigracionesQueEscriben.MarcarTablasAsync(db, [tabla], ct);
            marcadas += marcadasPorLlave + porTabla;
            log.LogInformation("Cuadre con el central: «{Tabla}» no coincide; se marcaron {Marcadas} filas para subirlas otra vez{Entera}.",
                tabla, marcadasPorLlave + porTabla, detalle is { Completo: true } ? "" : " (la tabla entera: el detalle no cupo)");
            if (saltadas > 0)
                log.LogWarning("Cuadre con el central: {Saltadas} llaves del detalle de «{Tabla}» no tienen la forma de una llave de esa tabla y no se marcaron.",
                    saltadas, tabla);
        }
        if (huboRonda)
            _rondasDelCuadre.Add(ahora);
        _corrigiendo = marcadas > 0;
        // El día como negocio, solo si el central lo comparó. Con tablas distintas, que el día no coincida es lo esperado y se
        // arregla al corregirlas: no dice nada todavía. Con las filas iguales, es una diferencia que la tienda no puede corregir.
        // Un cuadre que no comparó el día no dice nada de él: su aviso se queda como estaba, también el de antes de un reinicio.
        var diaComparado = respuesta.DiasComparados > 0;
        var elDiaDice = diaComparado && (respuesta.Dias.Count == 0 || distintas.Count == 0);
        if (elDiaDice)
            _diasDistintos = respuesta.Dias;
        await AnotarComoVaAsync(db, ahora, ct);
        if (elDiaDice)
            await AnotarElDiaAsync(db, ct);
        // Días y nombres de partidas, nunca un importe.
        log.LogInformation("Cuadre con el central en el cambio {Hasta}: {Resultado}. Tablas distintas: {Distintas}. Días: {Dias}.", lectura.Hasta,
            respuesta.Resultado == ResultadoDelCuadre.Cuadra ? "cuadra" : "distinto", distintas.Count == 0 ? "ninguna" : string.Join(", ", distintas.Order(StringComparer.Ordinal)),
            !diaComparado ? "sin comparar" : respuesta.Dias.Count == 0 ? "coinciden" : $"no coinciden {PartidasDelCorte.EnPalabras(respuesta.Dias)}");
        return marcadas;
    }

    /// <summary>
    /// El aviso de los días cuyo corte no da lo mismo en el central con las filas iguales: se pone, se pone al día si cambian los
    /// días o las partidas, y se quita cuando un cuadre compara el día y coincide. Solo días y nombres de partidas.
    /// </summary>
    private async Task AnotarElDiaAsync(PosDbContext db, CancellationToken ct)
    {
        if (_diasDistintos.Count == 0 && _avisoDelDia == false || await IdentidadDeLaInstalacion.SucursalAsync(db, ct) is not { } sucursal)
            return;
        var avisos = new RegistroAvisos(db);
        if (_diasDistintos.Count > 0)
        {
            await avisos.PonerAsync(new AvisoNuevo(sucursal, ModulosDeAvisos.Central.Clave, AvisoDelDia, NivelAviso.Atencion, DiaNoCoincide,
                $"No coincide en: {PartidasDelCorte.EnPalabras(_diasDistintos)}. Lo de la tienda está completo y se sigue vendiendo normal; "
                + "la copia del central tiene las mismas filas, pero su cuenta del día sale distinta. Avísale al dueño."), ct);
            await db.SaveChangesAsync(ct);
        }
        else if (await avisos.QuitarAsync(sucursal, ModulosDeAvisos.Central.Clave, AvisoDelDia, ct: ct) > 0)
            await db.SaveChangesAsync(ct);
        _avisoDelDia = _diasDistintos.Count > 0;
    }

    /// <summary>
    /// Cuenta una ronda de una tabla: si quedó en menos tramos distintos que en la anterior, mejoró y la cuenta empieza de nuevo. Si el
    /// detalle vuelve en el mismo cambio que su ronda anterior, lo que se marcó entonces no subió nada (si no, el cambio sería otro): no
    /// mejoró. Devuelve si ya es una diferencia: con <see cref="ContratoDelCuadre.RondasSinMejorar"/> seguidas sin mejorar la tienda deja
    /// de corregirla y solo avisa (nunca sube todo otra vez por su cuenta: decidido, por revisar).
    /// </summary>
    private static bool Ronda(TablaEnCorreccion en, long hasta, int tramos)
    {
        if (en.Hasta == hasta)
            en.SinMejorar++;
        else
        {
            en.SinMejorar = en.Tramos is { } antes && tramos >= antes ? en.SinMejorar + 1 : 0;
            (en.Tramos, en.Hasta) = (tramos, hasta);
        }
        if (en.SinMejorar >= ContratoDelCuadre.RondasSinMejorar)
            en.EnDiferencia = true;
        return en.EnDiferencia;
    }

    /// <summary>
    /// Los tramos de <paramref name="tablas"/> se mandaron en el cambio <paramref name="hasta"/>, no llegó la respuesta y la base ya va en
    /// otro cambio. El central guarda el cuadre antes de contestar, así que pudo contar esa ronda sin que la tienda corrigiera nada; si se
    /// repitiera, a la cuarta daría una diferencia que nadie intentó corregir. Por eso esa ronda se corrige aquí sin el detalle: las
    /// tablas se marcan completas, como cuando el detalle no cabe.
    /// </summary>
    private async Task<TimeSpan?> CorregirSinElDetalleAsync(PosDbContext db, IReadOnlyList<string> tablas, long hasta, DateTime ahora, CancellationToken ct)
    {
        _tramosSinRespuesta = null;
        var (marcadas, huboRonda) = (0, false);
        foreach (var tabla in tablas)
        {
            if (!_enCorreccion.TryGetValue(tabla, out var en) || en.EnDiferencia)
                continue;
            (en.PorDetallar, huboRonda) = (false, true);
            if (Ronda(en, hasta, TodosLosTramos))
                continue;
            marcadas += await MigracionesQueEscriben.MarcarTablasAsync(db, [tabla], ct);
        }
        log.LogWarning("Cuadre con el central: no llegó el detalle de {Tablas} y la base ya cambió; se marcaron completas ({Marcadas} filas) para subirlas otra vez.",
            string.Join(", ", tablas), marcadas);
        if (huboRonda)
            _rondasDelCuadre.Add(ahora);
        _corrigiendo |= marcadas > 0;
        await AnotarComoVaAsync(db, _cuadre.UltimoUtc ?? ahora, ct);
        return marcadas > 0 ? TimeSpan.Zero : null;
    }

    /// <summary>Después de un intento que no llegó a nada: se repite, con lo que pidió esperar el central o con pausas que crecen.</summary>
    private void DespuesDeNoCuadrar(DateTime ahora, TimeSpan? esperar)
    {
        _reintentarElCuadre = true;
        if (esperar is { } loQuePidio)
        {
            _noCuadrarAntesDe = ahora + loQuePidio;
            return;
        }
        _noCuadrarAntesDe = ahora + _pausaDelCuadre;
        _pausaDelCuadre = _pausaDelCuadre * 2 > PausaMaximaDelCuadre ? PausaMaximaDelCuadre : _pausaDelCuadre * 2;
    }

    /// <summary>Anota cómo va según lo que sigue en corrección: una diferencia, corrigiendo o coincide.</summary>
    private async Task AnotarComoVaAsync(PosDbContext db, DateTime cuando, CancellationToken ct)
    {
        var enDiferencia = _enCorreccion.Where(t => t.Value.EnDiferencia).Select(t => t.Key).ToList();
        await AnotarLasDiferenciasAsync(db, enDiferencia, ct);
        // Un día que no coincide con las filas iguales también es una diferencia, sin tablas que nombrar.
        await (enDiferencia.Count > 0 || _diasDistintos.Count > 0 && _enCorreccion.Count == 0
                ? AnotarElCuadreAsync(db, cuando, ComoVaElCuadre.Diferencia, enDiferencia, ct)
            : _enCorreccion.Count > 0 ? AnotarElCuadreAsync(db, cuando, ComoVaElCuadre.Corrigiendo, [.. _enCorreccion.Keys], ct)
            : AnotarElCuadreAsync(db, cuando, ComoVaElCuadre.Coincide, [], ct));
    }

    /// <summary>
    /// Deja anotado en la base qué tablas están en diferencia, con su época: es lo único de la corrección que sobrevive a un reinicio.
    /// Solo escribe cuando cambian (una entra o una sale), todas juntas. Va en <see cref="Secuencia"/>, que no sube: no crea marcas.
    /// </summary>
    private async Task AnotarLasDiferenciasAsync(PosDbContext db, IReadOnlyCollection<string> enDiferencia, CancellationToken ct)
    {
        if (_epocaDelCuadre is not { } epoca || _diferenciasAnotadas is { } anotadas && anotadas.SetEquals(enDiferencia))
            return;
        var deEstaEpoca = NumeroDeLaEpoca(epoca);
        await using (var transaccion = await db.Database.BeginTransactionAsync(ct))
        {
            await db.Secuencias.Where(s => s.Nombre.StartsWith(DiferenciaDelCuadre)).ExecuteDeleteAsync(ct);
            foreach (var tabla in enDiferencia)
            {
                var nombre = DiferenciaDelCuadre + tabla;
                await db.Database.ExecuteSqlAsync($"INSERT INTO \"Secuencias\" (\"Nombre\", \"Valor\") VALUES ({nombre}, {deEstaEpoca})", ct);
            }
            await transaccion.CommitAsync(ct);
        }
        _diferenciasAnotadas = [.. enDiferencia];
    }

    /// <summary>
    /// Deja dicho cómo salió: en memoria para la tarjeta, dos números en <see cref="Secuencia"/> (que no sube: anotarlo no crea marcas ni
    /// pide otro cuadre) y el aviso en el «!» de la caja, que se pone con una diferencia y se quita cuando un cuadre coincide. Mientras no
    /// se compare (versiones distintas, un central que no cuadra), el aviso se queda como estaba. Solo nombres de tablas.
    /// </summary>
    private async Task AnotarElCuadreAsync(PosDbContext db, DateTime cuando, ComoVaElCuadre como, IReadOnlyList<string> tablas, CancellationToken ct)
    {
        _cuadre = new CuadreDeLaTienda(como, cuando, tablas) { Dias = _diasDistintos };
        var segundos = new DateTimeOffset(cuando, TimeSpan.Zero).ToUnixTimeSeconds();
        await db.Database.ExecuteSqlAsync(
            $"INSERT INTO \"Secuencias\" (\"Nombre\", \"Valor\") VALUES ({UltimoCuadre}, {segundos}), ({ComoSalioElCuadre}, {(long)como}) ON CONFLICT (\"Nombre\") DO UPDATE SET \"Valor\" = excluded.\"Valor\"", ct);
        if (como is ComoVaElCuadre.VersionesDistintas or ComoVaElCuadre.CentralViejo
            || await IdentidadDeLaInstalacion.SucursalAsync(db, ct) is not { } sucursal)
            return;
        // El aviso de las tablas, con las tablas que hay. El del día y el del reloj van aparte: cada uno se quita por lo suyo.
        if (como == ComoVaElCuadre.Diferencia && tablas.Count > 0)
        {
            await new RegistroAvisos(db).PonerAsync(new AvisoNuevo(sucursal, ModulosDeAvisos.Central.Clave, AvisoDeLaDiferencia,
                NivelAviso.Atencion, CuadreNoCoincide, "Lo de la tienda está completo y se sigue vendiendo normal. No se pudo corregir solo en: "
                    + $"{string.Join(", ", tablas)}. Avísale al dueño."), ct);
            await db.SaveChangesAsync(ct);
            _avisoDelCuadre = true;
        }
        // Todas las tablas coinciden (también cuando lo único que no coincide es el día).
        else if (como is ComoVaElCuadre.Coincide or ComoVaElCuadre.Diferencia && _avisoDelCuadre != false)
        {
            if (await new RegistroAvisos(db).QuitarAsync(sucursal, ModulosDeAvisos.Central.Clave, AvisoDeLaDiferencia, ct: ct) > 0)
                await db.SaveChangesAsync(ct);
            _avisoDelCuadre = false;
        }
    }

    /// <summary>Lo que volvió de una petición del cuadre: la respuesta, si es del contrato; si no, por qué no hubo cuadre.</summary>
    /// <param name="SinRuta">El central no tiene la ruta (404): todavía no cuadra.</param>
    /// <param name="Esperar">Lo que pidió esperar el central (<c>Retry-After</c>), si lo dijo.</param>
    /// <param name="PudoContarse">No se sabe si el central alcanzó a guardar este cuadre (se cortó, tardó de más, contestó algo que no se entiende).</param>
    private sealed record ContestadoDelCuadre(RespuestaDelCuadre? Respuesta, bool SinRuta = false, string? PorQue = null, TimeSpan? Esperar = null,
        bool PudoContarse = false);

    /// <summary>
    /// Manda un resumen y lee lo que vuelve, sin dar por buena una respuesta que no es del contrato: una página de otro servidor, un 200
    /// vacío, un JSON cortado o algo que pesa más de <see cref="ContratoDelCuadre.BytesDeLaRespuestaMaximos"/> no es un «cuadra», es «no
    /// hubo cuadre». Tampoco lo es un «cuadra» o un «distinto» de otro instante que el del resumen: el central solo compara en el mismo.
    /// </summary>
    private async Task<ContestadoDelCuadre> PedirElCuadreAsync(EnlaceGuardado enlazada, ResumenDelCuadre resumen, CancellationToken ct)
    {
        // El plazo es de toda la petición, también de leer la respuesta.
        using var plazo = CancellationTokenSource.CreateLinkedTokenSource(ct);
        plazo.CancelAfter(CanalAlCentral.Espera);
        try
        {
            using var cliente = canal.Cliente(enlazada.Direccion);
            using var peticion = new HttpRequestMessage(HttpMethod.Post, ContratoDelCuadre.Ruta)
            {
                Content = new ByteArrayContent(ContratoDelCuadre.Comprimir(resumen)),
            };
            peticion.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
            peticion.Content.Headers.ContentEncoding.Add(ContratoDeSubida.Compresion);
            peticion.Headers.Authorization = new AuthenticationHeaderValue(ContratoDeSubida.EsquemaDeLaLlave, enlazada.Llave);
            using var respuesta = await cliente.SendAsync(peticion, HttpCompletionOption.ResponseHeadersRead, plazo.Token);
            var codigo = (int)respuesta.StatusCode;
            if (respuesta.StatusCode == HttpStatusCode.NotFound)
                return new ContestadoDelCuadre(null, SinRuta: true);
            // Lo que el central contesta sin haber guardado nada: que espere (antes de leer el resumen, o sin poder leer la réplica) o un
            // resumen que no acepta. De ahí en fuera, sin una respuesta que se entienda no se sabe si lo guardó.
            if (respuesta.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable)
                return new ContestadoDelCuadre(null, PorQue: $"el central pidió esperar ({codigo})", Esperar: CuantoEsperar(respuesta.Headers.RetryAfter));
            if (respuesta.StatusCode != HttpStatusCode.OK)
                return new ContestadoDelCuadre(null, PorQue: $"el central contestó {codigo}", PudoContarse: codigo is < 400 or >= 500);
            return await LeerElCuadreAsync(respuesta.Content, plazo.Token) is { } leida && (leida.Resultado
                    is not (ResultadoDelCuadre.Cuadra or ResultadoDelCuadre.Distinto) || (leida.Epoca, leida.Hasta) == (resumen.Epoca, resumen.Hasta))
                ? new ContestadoDelCuadre(leida)
                : new ContestadoDelCuadre(null, PorQue: "el central contestó 200 con algo que no es del contrato del cuadre", PudoContarse: true);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException && !ct.IsCancellationRequested)
        {
            return new ContestadoDelCuadre(null, PorQue: "el central no contesta (¿sin internet o NetBird?)", PudoContarse: true);
        }
    }

    /// <summary>La respuesta del cuadre como llega, sin suponer nada: lo que falta queda vacío.</summary>
    private sealed record RespuestaLeidaDelCuadre(ResultadoDelCuadre? Resultado, Guid? Epoca, long? Hasta, DateTime? AhoraUtc,
        List<string?>? Distintas, List<string?>? SinComparar, List<DetalleDeUnaTabla?>? Detalle, List<DiaLeidoDelCuadre?>? Dias = null,
        int? DiasComparados = null);

    /// <summary>Un día que no coincide, como llega.</summary>
    private sealed record DiaLeidoDelCuadre(DateOnly? Fecha, List<string?>? Partidas);

    /// <summary>
    /// La respuesta, solo si trae lo que pide el contrato: el resultado, la época y el cambio. Lo que sobra o falta de sus listas se
    /// limpia aquí (un nombre vacío, una tabla del detalle sin tramos), para que nadie más tenga que desconfiar de su forma.
    /// </summary>
    private static async Task<RespuestaDelCuadre?> LeerElCuadreAsync(HttpContent contenido, CancellationToken ct)
    {
        if (contenido.Headers.ContentLength > ContratoDelCuadre.BytesDeLaRespuestaMaximos)
            return null;
        using var cuerpo = new MemoryStream();
        await using (var flujo = await contenido.ReadAsStreamAsync(ct))
        {
            var bufer = new byte[81920];
            int leidos;
            while ((leidos = await flujo.ReadAsync(bufer, ct)) > 0)
            {
                if (cuerpo.Length + leidos > ContratoDelCuadre.BytesDeLaRespuestaMaximos)
                    return null;
                cuerpo.Write(bufer, 0, leidos);
            }
        }
        RespuestaLeidaDelCuadre? leida;
        try
        {
            leida = JsonSerializer.Deserialize<RespuestaLeidaDelCuadre>(cuerpo.GetBuffer().AsSpan(0, (int)cuerpo.Length), ContratoDelCuadre.Json);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or InvalidOperationException or ArgumentException)
        {
            return null;
        }
        if (leida is not { Resultado: { } resultado, Epoca: { } epoca, Hasta: { } hasta } || !Enum.IsDefined(resultado) || hasta < 0)
            return null;
        var distintas = Nombres(leida.Distintas);
        // De los días, solo la fecha y nombres de partidas de este programa: lo que invente el central se dice «desconocida». A lo
        // más los días y las partidas que caben en una petición.
        var dias = (leida.Dias ?? []).Where(d => d?.Fecha is not null).Take(ContratoDelCuadre.DiasMaximos)
            .Select(d => new DiaDistinto(d!.Fecha!.Value, (d.Partidas ?? []).Take(ContratoDelCuadre.PartidasMaximas)
                .Select(n => PartidasDelCorte.EsDeEstePrograma(n) ? n! : PartidasDelCorte.Desconocida).Distinct(StringComparer.Ordinal).ToList()))
            .ToList();
        // Un «cuadra» con tablas o días distintos no es del contrato.
        if (resultado == ResultadoDelCuadre.Cuadra && (distintas.Count > 0 || dias.Count > 0))
            return null;
        var detalle = (leida.Detalle ?? []).Where(d => d?.Tabla is not null).Select(d => new DetalleDeUnaTabla(d!.Tabla, d.Completo,
            (d.Tramos ?? []).Where(t => t is not null).Select(t => new DetalleDeUnTramo(t.Tramo, (t.Llaves ?? []).Where(f => f?.Llave is not null).ToList()))
                .ToList())).ToList();
        return new RespuestaDelCuadre(resultado, epoca, hasta, leida.AhoraUtc ?? default, distintas, Nombres(leida.SinComparar), dias, detalle,
            leida.DiasComparados is > 0 and <= ContratoDelCuadre.DiasMaximos ? leida.DiasComparados : null);

        static List<string> Nombres(List<string?>? lista) => (lista ?? []).Where(n => !string.IsNullOrEmpty(n)).Select(n => n!).ToList();
    }
}
