using System.Diagnostics;
using System.Globalization;
using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Datos;
using PapeleriaPos.Eleventa;
using PapeleriaPos.Eleventa.Importacion;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Avisos;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Historico;
using PapeleriaPos.Nucleo.Ventas;

namespace PapeleriaPos.Servicio;

/// <summary>
/// «Eleventa» en la configuración del servicio de la caja 2 durante el piloto: de dónde leer el catálogo y a qué caja
/// de eleventa mandar cada venta. Los datos reales (la PC de la caja principal, la ruta de su base, la clave, los ID)
/// van en la configuración de esa PC, nunca en el repositorio. La clave puede ir en la variable de entorno
/// Eleventa__Clave.
/// </summary>
public sealed class OpcionesEleventa
{
    /// <summary>Leer el catálogo cada pocos minutos (paso 1).</summary>
    public bool Activo { get; set; }

    /// <summary>
    /// Que esta PC deje bajar el catálogo a eleventa (central-catalogo-unico.md, A3; terminar el puente, sección 6): apagada de fábrica. Sin
    /// ella la bandeja no pone nada del catálogo (ni las altas) y el «Interruptor con eleventa» no se prende, así que tampoco se recibe aquí.
    /// </summary>
    public bool CatalogoDesdeElPos { get; set; }

    /// <summary>Mandar cada venta a eleventa (paso 3). Necesita <see cref="Caja"/> y <see cref="Cajero"/>.</summary>
    public bool Escribir { get; set; }

    /// <summary>
    /// El piloto: mientras esta caja manda sus ventas a eleventa, solo cobra y devuelve en efectivo (decisión del dueño,
    /// 2026-10-12; <see cref="SoloEfectivoEnElPiloto"/>). Lo marca <see cref="Escribir"/> y no <see cref="Activo"/>: solo
    /// leer el catálogo no manda nada a eleventa. Basta la bandera, aunque falte algo de la configuración: una caja del
    /// piloto mal configurada tampoco cobra con tarjeta. Solo para convivir con eleventa: se quita al dejarlo.
    /// </summary>
    public bool SoloEfectivo => Escribir;

    /// <summary>
    /// El piloto: mientras esta caja manda sus ventas a eleventa, su corte se hace en eleventa (decisión del dueño,
    /// 2026-10-12; <see cref="CorteEnElPiloto"/>): el servicio no hace el corte Z, el puente no abre ni cierra el turno de
    /// eleventa (lo abre y lo cierra eleventa) y solo se cancela un ticket del mismo día. Lo marca <see cref="Escribir"/>,
    /// como <see cref="SoloEfectivo"/>, salvo con <see cref="TurnoPropio"/>: entonces el corte se hace aquí. Solo para convivir
    /// con eleventa: se quita al dejarlo.
    /// </summary>
    public bool CorteEnEleventa => Escribir && !TurnoPropio;

    /// <summary>
    /// El turno propio (decisión del dueño, 2026-11-28; <see cref="TurnoPropioEnEleventa"/>): <see cref="Caja"/> es una caja de
    /// eleventa que ningún eleventa tiene abierta, y el puente abre y cierra ahí un turno para todo el POS: todas las cajas de este
    /// servicio (la principal, las demás y los celulares) escriben en esa caja y en ese turno, y <see cref="Cajas"/> no se usa. El corte
    /// Z se hace aquí (<see cref="CorteEnEleventa"/> es falso); el del último turno abierto cierra el de eleventa. Compartir el turno
    /// con un eleventa abierto borra del corte lo que suma el puente (eleventa escribe sus acumulados desde su memoria). Apagado, todo
    /// sigue como antes. Sigue <see cref="SoloEfectivo"/>. Solo para convivir con eleventa: se quita al dejarlo.
    /// </summary>
    public bool TurnoPropio { get; set; }

    /// <summary>Si esta caja escribe en eleventa en su propio turno (<see cref="TurnoPropio"/>): lo que la caja necesita saber para hacer aquí su corte.</summary>
    public bool ConTurnoPropio => Escribir && TurnoPropio;

    /// <summary>
    /// Mientras esta caja manda sus ventas a eleventa, con o sin <see cref="TurnoPropio"/>: lo que se devuelve o se cancela en eleventa de
    /// sus tickets entra aquí (con la lectura, y en vivo antes de devolver aquí), y aquí solo se devuelve o se cancela lo que el puente
    /// sabe escribir allá: lo del turno de eleventa que sigue abierto (<see cref="DevolucionesConEleventa"/>). Con turno propio ese turno
    /// es el del puente (lo de cualquier caja del POS desde su último cierre); lo de un turno anterior se devuelve en eleventa, en la caja
    /// donde esté abierto (decidido por lo más seguro, 2026-11-28; por revisar con el dueño).
    /// </summary>
    public bool DevolucionesDeIdaYVuelta => Escribir;

    /// <summary>Lo que dice la franja de la caja con <see cref="SinEscribir"/>.</summary>
    public const string AvisoSinEscribir = "Esta caja no le manda a eleventa: vende en eleventa. Lo que se cobre aquí no llega allá.";

    /// <summary>
    /// Esta PC es una caja de eleventa (<see cref="Caja"/>) y no le manda nada, como después del ensayo o de apagar el puente: lo vendido no
    /// entra a la bandeja y nunca llega allá (auditoría, 2026-11-04). Sin bloquear el cobro. Solo para convivir con eleventa: se quita al dejarlo.
    /// </summary>
    public bool SinEscribir => (Caja is > 0 || Cajas.Count > 0) && !Escribir;

    /// <summary>
    /// El piloto para lo que cuenta las ventas de la tienda (los reportes de ventas; revisión del PR #131, 2026-10-22): con
    /// cualquiera de los dos prendidos, eleventa sigue siendo el punto de venta de la caja principal, así que en esta base solo
    /// está lo de la caja 2 y el historial de eleventa es de toda la tienda. La lectura (<see cref="Activo"/>) es lo que marca el
    /// piloto en la trastienda (productos, inventario, promociones); mandar las ventas (<see cref="Escribir"/>), en el cobro y
    /// el corte. Una caja 2 que solo lee el catálogo también es del piloto. Solo para convivir con eleventa: se quita al dejarlo.
    /// </summary>
    public bool Piloto => Activo || Escribir;

    /// <summary>
    /// El candado del catálogo (docs/propuestas/central-catalogo-unico.md, decisión 2): con la lectura prendida (<see cref="Activo"/>), mientras
    /// el «Interruptor con eleventa» no esté prendido (terminar el puente, sección 6). Los candados del inventario siguen con <see cref="Activo"/>,
    /// y las herramientas de golpe, también (respuesta 7 de la revisora del PR 3). Solo para convivir con eleventa: se quita al dejarlo.
    /// </summary>
    public Task<bool> CatalogoEnEleventaAsync(PosDbContext db) => TrastiendaEnElPiloto.CatalogoEnEleventaAsync(db, Activo);

    /// <summary>La caja de eleventa como la que vende esta caja (<c>CAJAS.ID</c>).</summary>
    public int? Caja { get; set; }

    /// <summary>
    /// El código del producto con que la tienda cobra las impresiones en eleventa (IMP «Impresiones», a granel a $10). Mientras esta
    /// caja manda sus ventas a eleventa (<see cref="Escribir"/>), la línea de impresiones del POS (las de la caja 2 y las de Control
    /// Print) va como él: la cantidad es el monto entre su precio, como las cobra la tienda (2026-10-25). Solo para convivir con
    /// eleventa: se quita al dejarlo.
    /// </summary>
    public string ProductoImpresiones { get; set; } = "IMP";

    /// <summary>
    /// El código del producto de eleventa con que la tienda cobra las copias del panel de la impresora (COP, a granel a $10, en el
    /// departamento de papelería; 2026-10-29): en el piloto, la línea de copias del ticket va como él, aparte de la de impresiones.
    /// </summary>
    public string ProductoCopias { get; set; } = "COP";

    /// <summary>El cajero de eleventa a cuyo nombre van las ventas (<c>USUARIOS.ID</c>).</summary>
    public int? Cajero { get; set; }

    /// <summary>
    /// El modo multicaja con el puente (2026-11-09): un solo servicio, en la caja principal, y cada caja del POS escribe en eleventa como
    /// su propia caja de allá, en su turno. Por la serie de la caja del POS («B», «C»; la principal, que no lleva, con
    /// <see cref="ClaveDeLaPrincipal"/>): su <c>CAJAS.ID</c> y, si se quiere otro que
    /// <see cref="Cajero"/>, su cajero. La caja que no está aquí usa <see cref="Caja"/> y <see cref="Cajero"/>; vacío, todas (como el
    /// piloto en la caja 2, con su propio servicio). Solo para convivir con eleventa: se quita al dejarlo.
    /// </summary>
    public Dictionary<string, CajaDelPuente> Cajas { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Cuánto espera el cobro a que eleventa dé el folio antes de imprimir con el de esta caja.</summary>
    public double SegundosAlCobrar { get; set; } = 2;

    /// <summary>Cada cuánto se vuelve a intentar lo que quedó en la bandeja.</summary>
    public int SegundosEntreEnvios { get; set; } = 30;

    /// <summary>La PC de la caja principal de eleventa (nombre o IP).</summary>
    public string? Servidor { get; set; }

    public int Puerto { get; set; } = 3050;

    /// <summary>La ruta de la base en esa PC («C:\…\PDVDATA.FDB»).</summary>
    public string? Base { get; set; }

    public string Usuario { get; set; } = "SYSDBA";

    public string? Clave { get; set; }

    /// <summary>Cada cuánto se lee.</summary>
    public int Minutos { get; set; } = 5;

    /// <summary>
    /// Cuántos días de lo cobrado en eleventa trae al historial cada vuelta hacia atrás, hasta llegar al primer ticket (auditoría 2, D12;
    /// <see cref="HistorialPorTramos"/>): hacia adelante cada vuelta trae lo nuevo, y con 14 un año se completa en unas 26 vueltas. 0 lo
    /// apaga: el historial y su marca se quedan donde iban.
    /// </summary>
    public int DiasDeHistorialPorVuelta { get; set; } = 14;

    /// <summary>
    /// Cuántos minutos puede ir adelantada o atrasada la hora de la PC de eleventa (la del servidor de Firebird) respecto a la de esta PC
    /// antes de avisarlo (auditoría 2, A11-57); 0, no se compara.
    /// </summary>
    public int MinutosDeHoraDistinta { get; set; } = 2;

    /// <summary>
    /// Versiones de la base de eleventa (<c>SCHEMA_INFO.VERSION_DB</c>) que se probaron con una copia, además de las del código
    /// (<see cref="VersionDeEleventa.Probadas"/>): en otra no se escribe (auditoría 2, A11-54).
    /// </summary>
    public List<int> VersionesProbadas { get; set; } = [];

    /// <summary>Las versiones de la base de eleventa en las que se escribe: las del código y las de <see cref="VersionesProbadas"/>.</summary>
    public IReadOnlySet<int> Probadas() => VersionDeEleventa.Probadas.Union(VersionesProbadas).ToHashSet();

    /// <summary>
    /// Lo más que se espera a eleventa en una lectura, un envío de la bandeja o una revisión (revisión del 2026-10-17): una
    /// llamada que se queda colgada (la red se cae a medias) se deja para la siguiente vuelta, como si no hubiera red, y no
    /// detiene ni la lectura ni la bandeja. Firebird por sí solo puede esperar sin fin.
    /// </summary>
    public int SegundosMaximos { get; set; } = 120;

    public TimeSpan EsperaMaxima => TimeSpan.FromSeconds(Math.Max(1, SegundosMaximos));

    /// <summary>
    /// Los respaldos de eleventa (<see cref="RespaldoDeEleventa"/>): la ruta de <c>gbak.exe</c> en esta PC, el de Firebird
    /// 2.0 como el de la tienda (por ejemplo, «C:\Program Files\Firebird\Firebird_2_0\bin\gbak.exe»). Vacía, no hay respaldo
    /// propio, y con <see cref="RespaldoObligatorio"/> no se escribe en eleventa.
    /// </summary>
    public string? Gbak { get; set; }

    /// <summary>Dónde van los respaldos de eleventa: en el disco de esta PC y fuera de OneDrive. Por omisión, junto a la base («respaldos-eleventa»).</summary>
    public string? CarpetaRespaldos { get; set; }

    /// <summary>Cuántos días de respaldos de eleventa se guardan.</summary>
    public int DiasDeRespaldos { get; set; } = 5;

    /// <summary>
    /// Sin el respaldo del día no se escribe en eleventa: lo que va a eleventa espera en la bandeja y la pantalla de la caja
    /// 2 dice por qué (la caja sigue vendiendo). En falso se escribe aunque no se haya podido respaldar.
    /// </summary>
    public bool RespaldoObligatorio { get; set; } = true;

    public ServidorEleventa? Conexion() => Activo ? Destino() : null;

    /// <summary>
    /// A dónde y como qué caja escribir; vacío si no se escribe o falta algo (un 0, como lo trae la plantilla, es que falta). En el piloto
    /// (<see cref="CorteEnEleventa"/>) el puente no abre el turno de eleventa: lo abre eleventa. Con <see cref="TurnoPropio"/> lo abre el
    /// puente y solo escribe en el suyo: quien escribe dice cuál es (<see cref="CajaEnEleventa.TurnoPropio"/>, de lo anotado en la base);
    /// sin decirlo no se escribe nada que lleve turno (<see cref="CajaEnEleventa.SoloTurnoPropio"/>).
    /// </summary>
    public (ServidorEleventa Servidor, CajaEnEleventa Caja)? ParaEscribir() => ParaEscribir(null);

    /// <summary>
    /// A dónde y como qué caja de eleventa escribe la caja del POS con esa serie (<see cref="Cajas"/>); sin serie, o si no está ahí, con
    /// <see cref="Caja"/> y <see cref="Cajero"/>. Vacío si no se escribe o a esa caja le falta algo.
    /// </summary>
    public (ServidorEleventa Servidor, CajaEnEleventa Caja)? ParaEscribir(string? serie) =>
        Escribir && Destino() is { } servidor && DeLaSerie(serie) is var (caja, cajero)
            ? (servidor, new CajaEnEleventa(caja, cajero, IpLocal(), AbreTurno: !CorteEnEleventa) { SoloTurnoPropio = ConTurnoPropio })
            : null;

    /// <summary>A dónde se escribe, si alguna caja puede escribir (<see cref="CajasDeEleventa"/>); vacío si no se escribe o falta algo.</summary>
    public ServidorEleventa? ServidorParaEscribir() => Escribir && CajasDeEleventa().Count > 0 ? Destino() : null;

    /// <summary>
    /// La clave en <see cref="Cajas"/> de la caja principal, que no lleva letra (2026-11-22, <see cref="Folios"/>): «Principal». Una serie
    /// va de 1 a 3 letras, así que no se confunde con ninguna.
    /// </summary>
    public const string ClaveDeLaPrincipal = "Principal";

    /// <summary>La clave en <see cref="Cajas"/> de la caja del POS con esa serie: la serie, o <see cref="ClaveDeLaPrincipal"/> si no lleva.</summary>
    public static string ClaveDe(string serie) => serie.Trim().Length == 0 ? ClaveDeLaPrincipal : serie.Trim();

    /// <summary>
    /// La caja y el cajero de eleventa de la caja del POS con esa serie (la principal, sin letra, con <see cref="ClaveDeLaPrincipal"/>);
    /// vacío si falta alguno (un 0 es que falta). Sin serie (null), los de omisión.
    /// </summary>
    public (int Caja, int Cajero)? DeLaSerie(string? serie)
    {
        // Con turno propio todas las cajas del POS escriben como la de omisión, en el turno del puente: el mapa no se usa.
        var propia = !ConTurnoPropio && serie is not null && Cajas.TryGetValue(ClaveDe(serie), out var suya) ? suya : null;
        return (propia?.Caja ?? Caja, propia?.Cajero is > 0 and var suyo ? suyo : Cajero) is ( > 0 and var caja, > 0 and var cajero) ? (caja, cajero) : null;
    }

    /// <summary>
    /// Las cajas de eleventa como las que escribe este servicio, completas (con su cajero): la de <see cref="Caja"/> y las de
    /// <see cref="Cajas"/>. De ellas se leen los turnos abiertos.
    /// </summary>
    public IReadOnlyList<int> CajasDeEleventa() =>
        Cajas.Keys.Select(DeLaSerie).Append(DeLaSerie(null)).Where(c => c is not null).Select(c => c!.Value.Caja).Distinct().Order().ToList();

    /// <summary>Lo que falta de <see cref="Cajas"/>, dicho para quien configura; vacío si está bien. Dos cajas del POS no comparten una de eleventa.</summary>
    public string? ProblemaDeLasCajas()
    {
        // Con turno propio el mapa no se usa (todas van a Eleventa:Caja, en el turno del puente): se dice, para que se quite.
        if (ConTurnoPropio)
            return Cajas.Count == 0 ? null
                : $"Con Eleventa:TurnoPropio todas las cajas del POS escriben como la caja de eleventa de Eleventa:Caja ({Caja?.ToString(CultureInfo.InvariantCulture) ?? "falta"}): "
                + "Eleventa:Cajas no se usa; quítalo de la configuración.";
        if (Cajas.FirstOrDefault(c => c.Value is not { Caja: > 0 }) is { Key: { } sinCaja })
            return $"En Eleventa:Cajas, a la caja «{sinCaja}» le falta su número de caja de eleventa (Caja).";
        var repetida = Cajas.GroupBy(c => c.Value.Caja).FirstOrDefault(g => g.Count() > 1);
        return repetida is null ? null
            : $"En Eleventa:Cajas, las cajas {string.Join(" y ", repetida.Select(c => $"«{c.Key}»"))} tienen la misma caja de eleventa ({repetida.Key}): cada una lleva la suya.";
    }

    private ServidorEleventa? Destino() =>
        Servidor is { Length: > 0 } servidor && Base is { Length: > 0 } ruta && Clave is { Length: > 0 } clave
            ? new ServidorEleventa(servidor, ruta, Usuario, clave, Puerto)
            : null;

    /// <summary>La IP de esta PC en la red de la tienda, para <c>CAJAS.ULTIMA_IP</c>, como la anota eleventa.</summary>
    private static string? IpLocal()
    {
        try
        {
            return System.Net.Dns.GetHostAddresses(System.Net.Dns.GetHostName())
                .FirstOrDefault(a => a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && !System.Net.IPAddress.IsLoopback(a))?.ToString();
        }
        catch (System.Net.Sockets.SocketException)
        {
            return null;
        }
    }
}

/// <summary>
/// De qué caja de eleventa es cada caja del POS (<see cref="OpcionesEleventa.Cajas"/>, por su serie), con la base a la mano. Solo para
/// convivir con eleventa: se quita al dejarlo.
/// </summary>
public static class CajasDelPuente
{
    /// <summary>Las cajas de eleventa de las cajas del POS, para los turnos del piloto (<see cref="TurnosDelPiloto"/>).</summary>
    public static async Task<CajasDelPiloto> DelPilotoAsync(this OpcionesEleventa opciones, PosDbContext db, CancellationToken ct = default)
    {
        // La caja del POS que está en Cajas a medias (sin su número o sin cajero) no toma la de las demás: no adopta nada hasta que se corrija.
        var (propias, sinLaSuya) = (new Dictionary<Guid, int>(), new HashSet<Guid>());
        if (opciones.Cajas.Count > 0)
            foreach (var caja in await db.Cajas.AsNoTracking().Select(c => new { c.Id, c.Serie }).ToListAsync(ct))
            {
                if (!opciones.Cajas.ContainsKey(OpcionesEleventa.ClaveDe(caja.Serie)))
                    continue;
                if (opciones.DeLaSerie(caja.Serie) is var (deEleventa, _))
                    propias[caja.Id] = deEleventa;
                else
                    sinLaSuya.Add(caja.Id);
            }
        return new CajasDelPiloto(opciones.DeLaSerie(null)?.Caja, propias, sinLaSuya);
    }

    /// <summary>La serie de una caja del POS; vacía si no se dice cuál o ya no está.</summary>
    public static async Task<string?> SerieAsync(PosDbContext db, Guid? cajaId, CancellationToken ct = default) =>
        cajaId is { } id ? await db.Cajas.AsNoTracking().Where(c => c.Id == id).Select(c => c.Serie).FirstOrDefaultAsync(ct) : null;

    /// <summary>A dónde y como qué caja de eleventa escribe esa caja del POS (<see cref="OpcionesEleventa.ParaEscribir(string?)"/>).</summary>
    public static async Task<(ServidorEleventa Servidor, CajaEnEleventa Caja)?> ParaEscribirAsync(this OpcionesEleventa opciones, PosDbContext db, Guid? cajaId,
        CancellationToken ct = default) =>
        opciones.ParaEscribir(opciones.Cajas.Count > 0 ? await SerieAsync(db, cajaId, ct) : null);

    /// <summary>Lo que dice la franja de una caja que vende (ya abrió algún turno) sin su caja de eleventa: lo que cobra espera en la bandeja.</summary>
    public const string AvisoSinSuCaja = "A esta caja le falta su caja de eleventa en la configuración: lo que se cobre aquí espera y no llega a eleventa hasta que se corrija. Avísale al dueño.";

    /// <summary>
    /// <see cref="AvisoSinSuCaja"/>, si aplica a esa caja del POS. Un celular (una caja que nunca ha abierto un turno) no vende: no se le dice nada.
    /// </summary>
    public static async Task<string?> AvisoSinSuCajaAsync(OpcionesEleventa opciones, PosDbContext db, Guid? cajaId, CancellationToken ct = default) =>
        opciones.Escribir && cajaId is { } id && opciones.DeLaSerie(await SerieAsync(db, id, ct)) is null && await db.Turnos.AnyAsync(t => t.CajaId == id, ct)
            ? AvisoSinSuCaja
            : null;

    /// <summary>
    /// Lo que dice la franja con <see cref="OpcionesEleventa.SinEscribir"/>: si se apagó con algo en la bandeja, eso ya no se manda solo y
    /// nada lo decía (auditoría 2, A11-52).
    /// </summary>
    public static async Task<string> AvisoSinEscribirAsync(PosDbContext db, CancellationToken ct = default) =>
        await db.EnviosAEleventa.CountAsync(e => e.Estado == EstadoEnvioEleventa.Pendiente, ct) is var pendientes and > 0
            ? $"{OpcionesEleventa.AvisoSinEscribir} {QuedaronEnLaBandeja(pendientes)}"
            : OpcionesEleventa.AvisoSinEscribir;

    /// <summary>Lo que quedó en la bandeja con <c>Escribir</c> apagado: no se va a mandar solo.</summary>
    public static string QuedaronEnLaBandeja(int pendientes) => pendientes == 1
        ? "Quedó 1 por mandar a eleventa en la bandeja: con «Escribir» apagado no se manda solo hasta que se vuelva a prender. Avísale al dueño."
        : $"Quedaron {pendientes.ToString(CultureInfo.InvariantCulture)} por mandar a eleventa en la bandeja: con «Escribir» apagado no se mandan solos "
          + "hasta que se vuelva a prender. Avísale al dueño.";

    /// <summary>La caja del POS que llama, por su llave; vacía desde el navegador de la PC del servicio (la de desarrollo).</summary>
    public static Guid? CajaQueLlama(this HttpContext http) =>
        http.Items.TryGetValue(SeguridadCajas.CajaDeLaLlave, out var valor) && valor is Guid caja ? caja : null;
}

/// <summary>La caja de eleventa de una caja del POS (<see cref="OpcionesEleventa.Cajas"/>).</summary>
public sealed class CajaDelPuente
{
    /// <summary>Su caja de eleventa (<c>CAJAS.ID</c>).</summary>
    public int Caja { get; set; }

    /// <summary>El cajero de eleventa de quien no viene de eleventa (<c>USUARIOS.ID</c>); vacío, <see cref="OpcionesEleventa.Cajero"/>.</summary>
    public int? Cajero { get; set; }
}

/// <summary>
/// La lectura de eleventa pedida en el momento y esperada (2026-11-27, el conteo del celular en el piloto): para comparar lo contado
/// contra la existencia de eleventa de ahora, no la de hace unos minutos. La de verdad es <see cref="LecturaEleventa"/>; las pruebas
/// del servicio ponen una de mentiras.
/// </summary>
public interface ILecturaFresca
{
    /// <summary>Lee y aplica ya. Vacío si salió bien; si no, por qué no se leyó (eleventa no contesta, la bandeja ocupada, el puente detenido).</summary>
    Task<string?> LeerAsync(CancellationToken ct);

    /// <summary>Que lea en cuanto pueda, sin esperarla.</summary>
    void LeerAhora();
}

/// <summary>
/// El piloto, paso 1 (docs/plan.md): cada pocos minutos lee el catálogo, los precios, las promociones y las existencias
/// del eleventa de la caja principal, solo leyendo, y pone al día la base de esta caja. Si eleventa no contesta, se
/// sigue vendiendo con lo último que se leyó y se vuelve a intentar en la siguiente vuelta. Mientras esta caja manda a
/// eleventa, en la misma foto trae los turnos de la caja 2 (la caja nueva adopta el abierto y toma su corte,
/// <see cref="TurnosDelPiloto"/>) y revisa que siga ahí lo que escribió el puente (si no, eleventa se restauró: no se
/// aplica nada y el puente se detiene, <see cref="RestauracionDeEleventa"/>), y lee y aplica con el candado de la bandeja.
/// </summary>
/// <summary>
/// La lectura de eleventa que necesita el «Interruptor con eleventa» (terminar el puente, sección 6): la de antes de prenderlo, y si eleventa
/// se está leyendo. La da <see cref="LecturaEleventa"/>; las pruebas ponen una de mentiras.
/// </summary>
public interface ILecturaParaPrender
{
    /// <summary>La lectura de antes de prenderlo (<see cref="LecturaEleventa.LeerParaPrenderAsync"/>).</summary>
    Task<(ComoSeLeyo Como, string? Porque)> LeerParaPrenderAsync(CancellationToken ct);

    /// <summary>Cuándo salió bien la última lectura.</summary>
    DateTime? UltimaBuenaUtc { get; }

    /// <summary>Desde cuándo no se puede leer eleventa; vacío si la última salió bien.</summary>
    DateTime? SinLeerDesdeUtc { get; }
}

/// <summary>Cómo salió una lectura de eleventa: lo que necesita saber quien prende el interruptor (M7).</summary>
public enum ComoSeLeyo
{
    Leida,

    /// <summary>Eleventa no contestó (la red, la PC apagada, el tiempo, una llamada colgada): el interruptor se prende con aviso.</summary>
    NoContesto,

    /// <summary>Por otra cosa (sin tienda, el puente detenido, un error de eleventa): el interruptor no se prende.</summary>
    NoSePudo,
}

public sealed class LecturaEleventa(
    IServiceScopeFactory alcances, OpcionesEleventa opciones, EnvioVentasEleventa envios, ServicioRespaldos respaldos, TimeProvider reloj, ILogger<LecturaEleventa> log)
    : BackgroundService, ILecturaFresca, ILecturaParaPrender
{
    /// <summary>La bandeja no soltó el candado a tiempo: esta lectura se deja para la siguiente vuelta.</summary>
    public const string BandejaOcupada = "La bandeja de eleventa sigue ocupada con eleventa: esta lectura se deja para la siguiente vuelta.";

    /// <summary>
    /// Una base nueva (2026-10-31): sin tienda no hay a dónde traer lo de eleventa. No se le pregunta nada a eleventa; al crearse la
    /// tienda se lee al momento.
    /// </summary>
    public const string SinTienda = "Todavía no hay tienda en esta base: eleventa se lee en cuanto se cree, en la caja principal («Tienda nueva»).";

    /// <summary>Con qué empieza el aviso de <see cref="CajaEliminada"/>.</summary>
    public const string InicioCajaEliminada = "Eleventa tiene eliminada su caja ";

    /// <summary>
    /// La caja de eleventa del puente está eliminada allá («Administrar cajas»): se le sigue escribiendo, pero los reportes de eleventa
    /// pueden no enseñarlo (auditoría 2, A11-58).
    /// </summary>
    public static string CajaEliminada(int caja) =>
        $"{InicioCajaEliminada}{caja.ToString(CultureInfo.InvariantCulture)} («Administrar cajas»): el puente le sigue escribiendo, pero sus reportes pueden "
        + "no enseñarlo. Que la vuelvan a activar en eleventa, o cambia la caja de eleventa en la configuración. Avísale al dueño.";

    /// <summary>Con qué termina el aviso de <see cref="RestauradaSoloLeyendo"/>.</summary>
    public const string FinRestauradaSoloLeyendo = "Esta caja solo lee eleventa: no se detiene nada y la existencia de aquí sigue a la de allá. Avísale al dueño.";

    /// <summary>
    /// Eleventa ya no tiene lo que el puente le escribió en estos días, con el puente solo leyendo (<c>Escribir</c> apagado): no se detiene
    /// (eleventa manda), pero se dice (auditoría 2, A11-58).
    /// </summary>
    public static string RestauradaSoloLeyendo(Restauracion r) => $"{RestauracionDeEleventa.Texto(r)} {FinRestauradaSoloLeyendo}";

    /// <summary>Con qué empieza el aviso de <see cref="HoraDistinta"/>.</summary>
    public const string InicioHoraDistinta = "La hora de la PC de eleventa va ";

    /// <summary>
    /// La hora de la PC de eleventa (la del servidor de Firebird, <paramref name="deEleventa"/>) comparada con la de esta PC mientras se
    /// leía (de <paramref name="antesUtc"/> a <paramref name="despuesUtc"/>): lo que el puente escribe allá lleva la hora de aquí, y con más
    /// de <paramref name="minutos"/> minutos de diferencia cae en otro turno u otro día de sus reportes (auditoría 2, A11-57). Vacío si
    /// cuadra, si no se leyó o si no se compara (<paramref name="minutos"/> en 0).
    /// </summary>
    public static string? HoraDistinta(DateTime? deEleventa, DateTime antesUtc, DateTime despuesUtc, int minutos)
    {
        if (minutos <= 0 || deEleventa is not { } hora)
            return null;
        var (antes, despues) = (HoraMexico.ALocal(antesUtc), HoraMexico.ALocal(despuesUtc));
        var diferencia = hora < antes ? hora - antes : hora > despues ? hora - despues : TimeSpan.Zero;
        if (diferencia.Duration() <= TimeSpan.FromMinutes(minutos))
            return null;
        var cuanto = diferencia.Duration() < TimeSpan.FromHours(2)
            ? $"{(int)Math.Round(diferencia.Duration().TotalMinutes)} minutos"
            : $"{(int)Math.Round(diferencia.Duration().TotalHours)} horas";
        return $"{InicioHoraDistinta}{cuanto} {(diferencia > TimeSpan.Zero ? "adelantada" : "atrasada")} de la de esta caja: lo que el puente escribe allá "
            + "lleva la hora de aquí y puede caer en otro turno o en otro día de sus reportes. Corrige la hora de la PC que esté mal. Avísale al dueño.";
    }

    /// <summary>Con qué empieza el aviso de <see cref="Negativos"/>.</summary>
    public const string InicioNegativos = "En eleventa quedaron con existencia negativa ";

    /// <summary>Cuántos productos con existencia negativa se nombran en el aviso.</summary>
    private const int NegativosQueSeNombran = 5;

    /// <summary>
    /// Desde cuánto abajo de cero es negativa una existencia de eleventa: la guarda como número de punto flotante, y sumar y restar fracciones
    /// deja residuos (una existencia de cero queda en algo como -0.00000000000001). Eleventa maneja hasta milésimas: media milésima basta.
    /// </summary>
    private const double MargenDeNegativo = 0.0005;

    /// <summary>
    /// Lo que quedó con existencia negativa en eleventa (auditoría 2, A11-01): eleventa no la deja quedar así, pero las ventas de aquí
    /// restan aunque allá no haya. Vacío si no hay.
    /// </summary>
    public static string? Negativos(DatosEleventa datos)
    {
        var nombres = datos.Productos.Where(p => !p.Eliminado).ToDictionary(p => p.Id, p => p.Descripcion);
        var negativos = datos.Existencias.Where(x => x.Cantidad < -MargenDeNegativo && nombres.ContainsKey(x.ProductoId)).OrderBy(x => x.Cantidad).ToList();
        if (negativos.Count == 0)
            return null;
        var lista = string.Join(", ", negativos.Take(NegativosQueSeNombran)
            .Select(x => $"{nombres[x.ProductoId].Trim()} ({x.Cantidad.ToString("0.###", CultureInfo.InvariantCulture)})"));
        var mas = negativos.Count > NegativosQueSeNombran ? $" y {negativos.Count - NegativosQueSeNombran} más" : "";
        return $"{InicioNegativos}{(negativos.Count == 1 ? "1 producto" : $"{negativos.Count} productos")}: {lista}{mas}. Las ventas de aquí restan "
            + "aunque allá no haya: revisa su existencia con un conteo.";
    }

    /// <summary>
    /// Desde cuándo (UTC) espera en la bandeja lo más viejo que mueve existencias y no ha llegado a eleventa (pendiente o por revisar); vacío si
    /// no hay nada.
    /// </summary>
    private static Task<DateTime?> LoMasViejoSinLlegarAsync(PosDbContext db, CancellationToken ct) =>
        db.EnviosAEleventa.AsNoTracking()
            .Where(x => (x.Estado == EstadoEnvioEleventa.Pendiente || x.Estado == EstadoEnvioEleventa.PorRevisar)
                && (x.Tipo == TipoEnvioEleventa.Venta || x.Tipo == TipoEnvioEleventa.Cancelacion || x.Tipo == TipoEnvioEleventa.Devolucion
                    || x.Tipo == TipoEnvioEleventa.DevolucionDeEleventa || x.Tipo == TipoEnvioEleventa.AjusteDeConteo || x.Tipo == TipoEnvioEleventa.Recepcion
                    || x.Tipo == TipoEnvioEleventa.AperturaDePaquete || x.Tipo == TipoEnvioEleventa.ExistenciaInicial))
            .MinAsync(x => (DateTime?)x.CreadoUtc, ct);

    /// <summary>Si la base que se lee es a la que escribió la bandeja (<see cref="BaseDeLaBandeja"/>): si la ruta cambió, lo que le escribió está en la otra.</summary>
    private static async Task<bool> MismaBaseQueLaBandejaAsync(PosDbContext db, ServidorEleventa servidor, CancellationToken ct) =>
        await db.Set<BaseDeLaBandeja>().AsNoTracking().Select(b => b.Ruta).FirstOrDefaultAsync(ct) is { } ruta
        && string.Equals(ruta, servidor.RutaDeLaBase, StringComparison.OrdinalIgnoreCase);

    /// <summary>Con qué empiezan las claves de los avisos de la lectura en el «!» (módulo de eleventa).</summary>
    public const string ClaveDeLaLectura = "lectura:";

    private const string ClaveAMano = "a-mano";
    private const string TituloAMano = "Ventas anotadas a mano en eleventa sin saber cuál ticket es cada una";

    /// <summary>
    /// El «!» de las ventas «a mano» sin decidir, al momento (al revisar una en la pantalla del puente): con las que quedan, o se quita. Lo
    /// demás lo pone cada lectura.
    /// </summary>
    internal static async Task AvisoAManoAsync(PosDbContext db, CancellationToken ct = default)
    {
        if (await IdentidadDeLaInstalacion.SucursalAsync(db, ct) is not { } sucursal)
            return;
        var registro = new RegistroAvisos(db);
        if (await HistorialPorTramos.AManoSinDecidirAsync(db, ct) is { Count: > 0 } sinDecidir)
            await registro.PonerAsync(new AvisoNuevo(sucursal, ModulosDeAvisos.Eleventa.Clave, ClaveDeLaLectura + ClaveAMano, NivelAviso.Atencion, TituloAMano,
                HistorialPorTramos.AvisoAMano(sinDecidir)), ct);
        else
            await registro.QuitarAsync(sucursal, ModulosDeAvisos.Eleventa.Clave, ClaveDeLaLectura + ClaveAMano, null, ct);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Lo que dice la pantalla del puente de una venta que ya no está por revisar (o nunca lo estuvo).</summary>
    public const string AManoNoEstaPorRevisar = "Esa venta no es de las anotadas a mano por revisar.";

    /// <summary>
    /// Para revisar una venta «a mano» en la pantalla del puente: los tickets de eleventa que podían ser ella, leídos ahora en eleventa (si
    /// alguno ya no está, o no se puede leer, solo queda «Ninguna es»), y lo que ya se había decidido.
    /// </summary>
    internal async Task<RevisionAManoDto> RevisionAManoAsync(PosDbContext db, Guid ventaId, CancellationToken ct)
    {
        var revision = await HistorialPorTramos.AManoEnRevisionAsync(db, ventaId, ct) ?? throw new InvalidOperationException(AManoNoEstaPorRevisar);
        List<FilaTicket>? enVivo = null;
        string? sinLeer = null;
        if (revision.Candidatos.Count > 0)
        {
            if (_servidor is not { } servidor)
                sinLeer = "esta caja no lee eleventa";
            else
                try
                {
                    // Sin cancelarla: con Firebird 2.0 cancelar truena el servicio (FirebirdSinCancelar).
                    enVivo = await LectorEleventa.LeerTicketsAsync(servidor, [.. revision.Candidatos.Select(c => c.Id)], FirebirdSinCancelar.Nunca)
                        .WaitAsync(opciones.EsperaMaxima, ct);
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
                {
                    sinLeer = LectorEleventa.Explicar(ex, servidor);
                    log.LogWarning("Lectura de eleventa · no se pudieron leer los tickets de una venta «a mano»: {Error}{Detalle}", sinLeer,
                        LectorEleventa.DetalleParaElRegistro(ex, servidor));
                }
        }
        var candidatos = revision.Candidatos.Select(c =>
        {
            var vivo = enVivo?.FirstOrDefault(t => t.Id == c.Id);
            var yaNoEsta = enVivo is not null && vivo is not { VendidoEn: not null, Cancelado: false };
            return new CandidatoAManoDto(c.Id, vivo?.Folio ?? c.Folio, vivo?.VendidoEn, vivo is null ? null : ReglasEleventa.Centavos(vivo.Total), yaNoEsta,
                revision.Elegido == c.Id);
        }).ToList();
        var noEstan = candidatos.Where(c => c.YaNoEsta).Select(c => $"#{c.Folio ?? c.Ticket}").ToList();
        var nota = sinLeer is not null ? $"No se pudo leer eleventa ({sinLeer.TrimEnd('.')}): sin ver cómo están allá, solo se puede decir «Ninguna es»."
            : noEstan.Count > 0 ? $"{(noEstan.Count == 1 ? $"El ticket {noEstan[0]} ya no está" : $"Los tickets {string.Join(", ", noEstan)} ya no están")} "
                + "en eleventa (se borró o se canceló después de leerse): solo se puede decir «Ninguna es»."
            : candidatos.Count == 0 ? "En eleventa no había un ticket con ese total a esa hora: solo se puede decir «Ninguna es»."
            : null;
        return new RevisionAManoDto(ventaId, $"Venta {revision.Venta.Folio} anotada a mano", candidatos, nota is not null, nota,
            revision is { Revisada: true, Elegido: null });
    }

    /// <summary>
    /// Decide, o vuelve a decidir, una venta «a mano» (<see cref="HistorialPorTramos.DecidirAManoAsync"/>) y corrige el historial al momento:
    /// si cambia, vuelve a leer su tramo en eleventa (con el ticket elegido, que tiene que seguir allá). Una a la vez con la lectura de cada
    /// vuelta. Regresa lo que se decidió, para la bitácora.
    /// </summary>
    internal async Task<string> DecidirAManoAsync(Guid ventaId, int? ticket, CancellationToken ct)
    {
        await _unaALaVez.WaitAsync(ct);
        try
        {
            using var alcance = alcances.CreateScope();
            var db = alcance.ServiceProvider.GetRequiredService<PosDbContext>();
            var revision = await HistorialPorTramos.AManoEnRevisionAsync(db, ventaId, ct) ?? throw new InvalidOperationException(AManoNoEstaPorRevisar);
            var antesDeLeer = reloj.GetUtcNow().UtcDateTime;
            DatosEleventa? datos = null;
            if (revision.Elegido != ticket)
            {
                if (_servidor is not { } servidor)
                    throw new InvalidOperationException("No se pudo leer eleventa: esta caja no la lee.");
                try
                {
                    datos = await LectorEleventa.LeerCatalogoAsync(servidor, null, new ConsultaDelHistorial([revision.Venta.Tramo]), FirebirdSinCancelar.Nunca)
                        .WaitAsync(opciones.EsperaMaxima, ct);
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
                {
                    log.LogWarning("Lectura de eleventa · no se pudo leer el tramo de una venta «a mano»: {Error}{Detalle}", LectorEleventa.Explicar(ex, servidor),
                        LectorEleventa.DetalleParaElRegistro(ex, servidor));
                    throw new InvalidOperationException($"No se pudo leer eleventa: {LectorEleventa.Explicar(ex, servidor)}");
                }
                if (ticket is { } elegido && datos.Historial!.Tickets.FirstOrDefault(t => t.Id == elegido) is not { VendidoEn: not null, Cancelado: false })
                    throw new InvalidOperationException("Ese ticket ya no está en eleventa (se borró o se canceló): ya no se puede elegir.");
            }
            await using (var tx = await db.Database.BeginTransactionAsync(ct))
            {
                var vuelta = await HistorialPorTramos.DecidirAManoAsync(db, revision, ticket, reloj.GetUtcNow().UtcDateTime, ct);
                await db.SaveChangesAsync(ct);
                if (vuelta is not null)
                    await HistorialPorTramos.AplicarAsync(db, vuelta, datos!, null, antesDeLeer, reloj.GetUtcNow().UtcDateTime, ct);
                await tx.CommitAsync(ct);
            }
            return ticket is { } suyo
                ? $"es el ticket #{revision.Candidatos.First(c => c.Id == suyo).Folio ?? suyo} de eleventa, que sale del historial de ventas"
                : "ninguno de eleventa es ella; el historial de ventas se queda con todos";
        }
        finally
        {
            _unaALaVez.Release();
        }
    }

    /// <summary>Pone en el «!» lo que vio esta lectura y quita lo que ya no se ve, salvo lo de <paramref name="sinRevisar"/>.</summary>
    /// <param name="sinRevisar">Claves que esta lectura no revisó (el historial, en una lectura sin él): se quedan como estaban.</param>
    private static async Task AvisarAsync(PosDbContext db, IReadOnlyList<(string Clave, string Titulo, string Texto, NivelAviso Nivel)> avisos,
        IReadOnlyList<string> sinRevisar, CancellationToken ct)
    {
        if (await IdentidadDeLaInstalacion.SucursalAsync(db, ct) is not { } sucursal)
            return;
        var registro = new RegistroAvisos(db);
        foreach (var (clave, titulo, texto, nivel) in avisos)
            await registro.PonerAsync(new AvisoNuevo(sucursal, ModulosDeAvisos.Eleventa.Clave, ClaveDeLaLectura + clave, nivel, titulo, texto), ct);
        await registro.QuitarAsync(sucursal, ModulosDeAvisos.Eleventa.Clave, ClaveDeLaLectura,
            [.. avisos.Select(a => ClaveDeLaLectura + a.Clave), .. sinRevisar.Select(c => ClaveDeLaLectura + c)], ct);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Lo cobrado en eleventa que trajo esta lectura, al historial (<see cref="HistorialPorTramos"/>), en su propio alcance (la importación
    /// guarda por lotes y limpia lo que sigue el contexto). Si falla, se dice en el registro y la marca del historial no se mueve: la
    /// siguiente vuelta lo vuelve a intentar, y mientras tanto lo dice el «!» (<see cref="SinAplicarElHistorial"/>).
    /// </summary>
    /// <returns>Lo que hizo, o por qué no se pudo aplicar.</returns>
    private async Task<(ResultadoDelHistorial? Resultado, string? Error)> HistorialAsync(VueltaDelHistorial vuelta, DatosEleventa datos,
        IReadOnlyCollection<int>? cajas, DateTime fotoUtc, DateTime ahora, CancellationToken ct)
    {
        try
        {
            using var alcance = alcances.CreateScope();
            var db = alcance.ServiceProvider.GetRequiredService<PosDbContext>();
            return (await HistorialPorTramos.AplicarAsync(db, vuelta, datos, cajas, fotoUtc, ahora, ct), null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            log.LogWarning(ex, "Lectura de eleventa · el historial no se pudo aplicar (la lectura sí; la marca del historial no se movió): {Error}", ex.Message);
            return (null, ex.Message);
        }
    }

    private const string ClaveHistorial = "historial";
    private const string TituloHistorial = "Lo cobrado en eleventa no se pudo pasar al historial";

    /// <summary>
    /// El texto del «!» cuando la lectura se aplicó y el historial no (auditoría 2, D12; revisión del PR #371): la marca se detiene, y los
    /// reportes y el sugerido dejan de contar lo nuevo de eleventa. Se quita con la primera lectura que lo aplica.
    /// </summary>
    public static string SinAplicarElHistorial(HistorialDeEleventa? marca) =>
        (marca is { } m
            ? $"Los reportes y el sugerido cuentan lo cobrado en eleventa solo hasta el {HoraMexico.ALocal(m.HastaUtc):dd/MM/yyyy HH:mm}: "
            : "Los reportes y el sugerido todavía no cuentan lo cobrado en eleventa: ")
        + "la lectura trae precios y existencias, pero lo cobrado allá no se pudo pasar al historial de esta caja. Se vuelve a intentar en cada "
        + "lectura; el motivo está en el registro del servicio.";

    private readonly SemaphoreSlim _ahora = new(0, 1);
    // Una lectura a la vez: la de cada vuelta y la que pide quien acepta un conteo (ILecturaFresca) no se enciman.
    private readonly SemaphoreSlim _unaALaVez = new(1, 1);
    private readonly ServidorEleventa? _servidor = opciones.Conexion();
    private EstadoEleventaDto? _estado;
    private int _lecturas;
    // Cuándo salió bien la última lectura de este arranque, y si después ya no se pudo leer.
    private DateTime? _ultimaBuenaUtc;
    private volatile SinLeer? _sinLeer;

    public EstadoEleventaDto Estado => _estado ?? new EstadoEleventaDto(_servidor is not null, _servidor?.ToString(), null, false, null,
        opciones.Activo && _servidor is null ? "Falta el servidor, la base o la clave de eleventa en la configuración." : null, null, 0,
        new Dictionary<string, int>());

    /// <summary>Que lea ya, sin esperar la vuelta (después de cambiar algo en eleventa).</summary>
    public void LeerAhora()
    {
        try
        {
            _ahora.Release();
        }
        catch (SemaphoreFullException)
        {
            // Ya estaba pedida.
        }
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        if (_servidor is not { } servidor)
        {
            if (opciones.Activo)
                log.LogWarning("La lectura de eleventa está activa pero falta el servidor, la base o la clave.");
            return;
        }
        var espera = TimeSpan.FromMinutes(Math.Max(1, opciones.Minutos));
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await UnaAsync(servidor, espera, conHistorial: true, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            try
            {
                await _ahora.WaitAsync(espera, ct);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private async Task<ComoSeLeyo> UnaAsync(ServidorEleventa servidor, TimeSpan espera, bool conHistorial, CancellationToken ct)
    {
        await _unaALaVez.WaitAsync(ct);
        try
        {
            return await LeerAsync(servidor, espera, conHistorial, ct);
        }
        finally
        {
            _unaALaVez.Release();
        }
    }

    /// <summary>
    /// Una lectura ya, esperándola (<see cref="ILecturaFresca"/>): quien acepta un conteo del celular en el piloto necesita la
    /// existencia de eleventa de este momento. Es la misma lectura de cada vuelta, con sus mismas reglas (el candado de la bandeja, el
    /// puente detenido, el límite de espera); si en ese momento corre la de la vuelta, espera a que termine y lee otra vez.
    /// </summary>
    async Task<string?> ILecturaFresca.LeerAsync(CancellationToken ct)
    {
        if (_servidor is not { } servidor)
            return Estado.Error ?? "La lectura de eleventa no está configurada.";
        // Sin el historial: quien espera solo necesita la existencia, y el historial lo trae la vuelta siguiente.
        return await UnaAsync(servidor, TimeSpan.FromMinutes(Math.Max(1, opciones.Minutos)), conHistorial: false, ct) == ComoSeLeyo.Leida
            ? null
            : _estado?.Error ?? "Eleventa no se pudo leer.";
    }

    /// <summary>
    /// La lectura de antes de prender el «Interruptor con eleventa» (terminar el puente, sección 6; respuesta 4 de la revisora): la de siempre,
    /// completa, pedida en ese momento con el candado de la bandeja y todavía con eleventa mandando, así lo de aquí queda al día antes de
    /// editar. Sin el historial, que lo trae la vuelta siguiente. Si en ese momento corre la de la vuelta, espera a que termine y lee otra vez.
    /// Si eleventa no contesta en <see cref="OpcionesEleventa.EsperaMaxima"/>, regresa <see cref="ComoSeLeyo.NoContesto"/> y la lectura
    /// sigue sola: lo que aplique lo decide el interruptor al guardar (E2). Si quien la pidió la cancela (Esc), no se espera más.
    /// </summary>
    public async Task<(ComoSeLeyo Como, string? Porque)> LeerParaPrenderAsync(CancellationToken ct)
    {
        if (_servidor is not { } servidor)
            return (ComoSeLeyo.NoSePudo, Estado.Error ?? "La lectura de eleventa no está configurada.");
        var lectura = UnaAsync(servidor, TimeSpan.FromMinutes(Math.Max(1, opciones.Minutos)), conHistorial: false, ct);
        try
        {
            var como = await lectura.WaitAsync(opciones.EsperaMaxima, ct);
            return (como, como == ComoSeLeyo.Leida ? null : _estado?.Error);
        }
        catch (TimeoutException)
        {
            // Sigue sola; lo que falle después ya lo dice su registro.
            _ = lectura.ContinueWith(t => _ = t.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
            return (ComoSeLeyo.NoContesto, $"no contestó en {opciones.SegundosMaximos} segundos");
        }
        catch (OperationCanceledException)
        {
            _ = lectura.ContinueWith(t => _ = t.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
            throw;
        }
    }

    /// <summary>Cuándo salió bien la última lectura de este arranque.</summary>
    public DateTime? UltimaBuenaUtc => _ultimaBuenaUtc;

    /// <summary>Desde cuándo no se puede leer eleventa (desde la primera vuelta que falló); vacío si la última salió bien.</summary>
    public DateTime? SinLeerDesdeUtc => _sinLeer?.DesdeUtc;

    /// <summary>Cuántas vueltas seguidas sin leer para decirlo en la pantalla (con una cada 5 minutos, unos 15).</summary>
    public const int VueltasParaAvisar = 3;

    private sealed record SinLeer(int Vueltas, DateTime DesdeUtc, string Motivo);

    private void NoSeLeyo(DateTime inicio, string motivo) =>
        _sinLeer = new SinLeer((_sinLeer?.Vueltas ?? 0) + 1, _sinLeer?.DesdeUtc ?? inicio, motivo);

    /// <summary>
    /// Si la lectura lleva varias vueltas sin poder leer: lo que dice la pantalla de la caja 2. La caja sigue vendiendo con lo último
    /// que se leyó (la decisión), pero que se sepa. En memoria: al reiniciar el servicio cuenta desde ahí.
    /// </summary>
    public string? AvisoSinLeer()
    {
        if (_sinLeer is not { Vueltas: >= VueltasParaAvisar } sinLeer)
            return null;
        return _ultimaBuenaUtc is { } buena
            ? $"Los precios de esta caja son de las {Hora(buena)}: eleventa no se ha podido leer. {sinLeer.Motivo} La caja sigue vendiendo."
            : $"Los precios de esta caja pueden estar viejos: eleventa no se ha podido leer desde las {Hora(sinLeer.DesdeUtc)}. {sinLeer.Motivo} La caja sigue vendiendo.";
    }

    /// <summary>«10:42», y con la fecha si no es de hoy.</summary>
    private string Hora(DateTime utc)
    {
        var (local, hoy) = (HoraMexico.ALocal(utc), HoraMexico.ALocal(reloj.GetUtcNow().UtcDateTime));
        return local.ToString(local.Date == hoy.Date ? "HH:mm" : "HH:mm 'del' dd/MM", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Una lectura. Cada una deja su renglón en el registro del servicio (el piloto alfa, 2026-10-25: juntar datos), siempre igual
    /// para poder juntarlos después: «Lectura de eleventa · 830 ms · 1,950 productos · 3 precios, 12 existencias · avisos: …», o
    /// por qué no se leyó o no se aplicó. Lo que pasa con los turnos del piloto (adoptar el de eleventa, tomar su corte) va aparte.
    /// </summary>
    /// <param name="conHistorial">Si trae también lo cobrado en eleventa al historial (<see cref="HistorialPorTramos"/>).</param>
    private async Task<ComoSeLeyo> LeerAsync(ServidorEleventa servidor, TimeSpan espera, bool conHistorial, CancellationToken ct)
    {
        var inicio = reloj.GetUtcNow().UtcDateTime;
        var cronometro = Stopwatch.StartNew();
        try
        {
            using var alcance = alcances.CreateScope();
            var db = alcance.ServiceProvider.GetRequiredService<PosDbContext>();
            if (!await db.Sucursales.AnyAsync(ct))
            {
                _estado = new EstadoEleventaDto(true, servidor.ToString(), HoraMexico.ALocal(inicio), false, _estado?.Resultado, SinTienda,
                    HoraMexico.ALocal(inicio + espera), _lecturas, _estado?.Avisos ?? new Dictionary<string, int>());
                log.LogInformation("Lectura de eleventa · no se leyó: {Motivo}", SinTienda);
                return ComoSeLeyo.NoSePudo;
            }
            // El piloto: la lectura y la bandeja usan el mismo candado (mientras se lee y se aplica, no se manda nada). Si la
            // bandeja lleva demasiado con eleventa (una llamada colgada), esta lectura se deja para la siguiente vuelta en lugar
            // de esperar sin fin (revisión del 2026-10-17).
            using var candado = envios.Activo ? await envios.IntentarCandadoAsync(opciones.EsperaMaxima * 2, ct) : null;
            if (envios.Activo && candado is null)
            {
                _estado = new EstadoEleventaDto(true, servidor.ToString(), HoraMexico.ALocal(inicio), false, _estado?.Resultado, BandejaOcupada,
                    HoraMexico.ALocal(inicio + espera), _lecturas, _estado?.Avisos ?? new Dictionary<string, int>());
                NoSeLeyo(inicio, BandejaOcupada);
                log.LogWarning("Lectura de eleventa · no se leyó (esperó {Tardo}): {Motivo}", EnvioVentasEleventa.Segundos(cronometro.Elapsed), BandejaOcupada);
                // Una llamada colgada con eleventa: como si no contestara.
                return ComoSeLeyo.NoContesto;
            }
            // Antes de leer: si cambió la base con algo pendiente, faltarían los tickets de la otra y parecería una restauración, cuyo aviso
            // dice que se reanude (revisión de la auditoría, 2026-11-04).
            if (envios.Activo)
                await envios.RevisarBaseAsync(db, ct);
            // El puente detenido (eleventa se restauró): lo de eleventa ya no cuadra con lo que mandó la caja 2 (sus
            // existencias, sus turnos, sus números), así que no se aplica nada hasta reanudarlo.
            if (envios.Activo && await RestauracionDeEleventa.DetencionAsync(db, ct) is { } detenido)
            {
                _estado = new EstadoEleventaDto(true, servidor.ToString(), HoraMexico.ALocal(inicio), false, _estado?.Resultado,
                    $"El puente con eleventa está detenido desde el {HoraMexico.ALocal(detenido.DetectadaUtc):dd/MM HH:mm}: no se aplica la lectura hasta reanudarlo.",
                    HoraMexico.ALocal(inicio + espera), ++_lecturas, _estado?.Avisos ?? new Dictionary<string, int>());
                log.LogInformation("Lectura de eleventa · no se leyó: {Motivo}", _estado.Error);
                return ComoSeLeyo.NoSePudo;
            }
            // Lo que la bandeja mande mientras se lee pudo entrar a eleventa sin que aquí se sepa todavía.
            using var mandados = envios.EnCurso.Vigilar();
            // En el piloto, en la misma foto: los turnos de la caja 2 en eleventa, lo que se devolvió allá de sus tickets y si
            // sigue ahí lo que escribió el puente.
            var ahora = reloj.GetUtcNow().UtcDateTime;
            // Con turno propio también: lo devuelto allá y la huella del puente se siguen leyendo; lo que no hay es turno que adoptar.
            var cajas = opciones.Escribir ? await opciones.DelPilotoAsync(db, ct) : null;
            var consulta = cajas is { Todas.Count: > 0 }
                ? await TurnosDelPiloto.ConsultaAsync(db, cajas, ct) with
                {
                    Tickets = await DevolucionesConEleventa.TicketsDeLaVueltaAsync(db, ahora, ct),
                    Huella = envios.Activo ? await RestauracionDeEleventa.HuellaAsync(db, ahora, RestauracionDeEleventa.AlLeer, ct) : null,
                    // Lo devuelto en eleventa en esos días a cualquier ticket de sus cajas: también el de un ticket del POS más viejo (A11-04).
                    DevolucionesDesde = HoraMexico.ALocal(ahora).AddDays(-DevolucionesConEleventa.DiasDeLaVuelta),
                    // Lo contado en eleventa en unos días, o desde lo más viejo que sigue sin llegar allá si es de antes (A11-55).
                    AjustesDesde = HoraMexico.ALocal(await LoMasViejoSinLlegarAsync(db, ct) is { } masViejo
                        && masViejo < ahora.AddDays(-SincronizacionEleventa.DiasDelConteoEnEleventa)
                            ? masViejo
                            : ahora.AddDays(-SincronizacionEleventa.DiasDelConteoEnEleventa)),
                }
                // Solo leyendo, con algo que el puente escribió en esos días: si eleventa se restauró, se dice (auditoría 2, A11-58). No se
                // detiene nada: sin escribir, eleventa manda y la existencia de aquí lo sigue. Solo en la base a la que escribió: si la ruta
                // cambió, lo que le escribió está en la otra.
                : !envios.Activo && await MismaBaseQueLaBandejaAsync(db, servidor, ct)
                    && await RestauracionDeEleventa.HuellaAsync(db, ahora, RestauracionDeEleventa.AlLeer, ct) is { } huella
                    && (huella.Tickets.Count > 0 || huella.Mayores.Count > 0)
                    ? new ConsultaDelPiloto([], [], Huella: huella)
                    : null;
            // Lo cobrado en eleventa que va al historial, en la misma foto (auditoría 2, D12): con la lectura prendida, escriba o no (la
            // sucursal 2 solo lee).
            var historial = conHistorial ? await HistorialPorTramos.VueltaAsync(db, opciones.DiasDeHistorialPorVuelta, ahora, ct) : null;
            // Con un límite: si eleventa se queda callado a media lectura, se deja de esperar y se vuelve a intentar en la siguiente
            // vuelta. Sin cancelarla: con Firebird 2.0 cancelar truena el servicio (FirebirdSinCancelar).
            var antesDeLeer = reloj.GetUtcNow().UtcDateTime;
            var datos = await LectorEleventa.LeerCatalogoAsync(servidor, consulta, historial?.Consulta, FirebirdSinCancelar.Nunca)
                .WaitAsync(opciones.EsperaMaxima, ct);
            ahora = reloj.GetUtcNow().UtcDateTime;
            // La versión de la base: en una que no se probó la bandeja no escribe; la lectura sigue (auditoría 2, A11-54).
            if (envios.Activo)
                envios.VersionLeida(datos.VersionDeLaBase);
            var restauradaSoloLeyendo = !envios.Activo ? datos.Piloto?.Restauracion : null;
            if (envios.Activo && datos.Piloto?.Restauracion is { } restauracion)
            {
                await envios.DetenerAsync(db, restauracion, ct);
                _estado = new EstadoEleventaDto(true, servidor.ToString(), HoraMexico.ALocal(inicio), false, _estado?.Resultado,
                    $"{RestauracionDeEleventa.Texto(restauracion)} No se aplicó la lectura y el puente se detuvo.", HoraMexico.ALocal(inicio + espera),
                    ++_lecturas, _estado?.Avisos ?? new Dictionary<string, int>());
                // El renglón de la detención («Puente con eleventa · se detuvo») ya lo dejó DetenerAsync.
                log.LogWarning("Lectura de eleventa · {Tardo} · no se aplicó: {Motivo}", EnvioVentasEleventa.Milisegundos(cronometro.Elapsed), _estado.Error);
                return ComoSeLeyo.NoSePudo;
            }
            // Con turno propio (TurnoPropioEnEleventa) el turno de aquí no adopta el de eleventa ni toma su corte: lo abre y lo cierra el puente.
            var turnos = cajas is { Todas.Count: > 0 } && datos.Piloto is { } piloto && opciones.CorteEnEleventa
                ? await TurnosDelPiloto.AplicarAsync(db, cajas, piloto, ahora, ct) : null;
            // La vuelta, antes de las existencias: lo devuelto en eleventa entra con su devolución, no como un ajuste. En su propia
            // transacción: una devolución de la caja que no esperó el candado no se pierde.
            var vuelta = datos.Piloto is { } conDevoluciones ? await DevolucionesConEleventa.PasarVueltaAsync(db, conDevoluciones.Devoluciones, ahora, ct) : null;
            var resultado = await SincronizacionEleventa.AplicarAsync(db, datos, ahora, mandados, ct);
            // El historial, ya sin el candado de la bandeja: lo que escribió el puente se reconoce por su marca, esté quieta o no. Aparte: si
            // no se puede aplicar, la lectura ya se aplicó y la marca del historial no se mueve.
            candado?.Dispose();
            var (delHistorial, sinHistorial) = historial is not null && datos.Historial is not null
                ? await HistorialAsync(historial, datos, cajas?.Todas, antesDeLeer, ahora, ct) : (null, null);
            var avisos = new Dictionary<string, int>(resultado.Avisos);
            foreach (var (aviso, veces) in delHistorial?.Avisos ?? [])
                avisos[aviso] = avisos.GetValueOrDefault(aviso) + veces;
            foreach (var aviso in turnos?.Avisos ?? [])
                avisos[aviso] = avisos.GetValueOrDefault(aviso) + 1;
            foreach (var caja in datos.Piloto?.CajasQueNoExisten ?? [])
                avisos[CorteEnElPiloto.LaCajaNoExiste(caja)] = 1;
            // Lo que la lectura ve después de meses de convivencia va al «!» de todas las cajas (y al puerto de avisos), no solo a la pantalla
            // del puente, que con el puente solo leyendo ni se ve: se quita solo en cuanto deja de verse (auditoría 2, A11-58, A11-57, A11-01 y
            // A11-55).
            var delSigno = new List<(string Clave, string Titulo, string Texto, NivelAviso Nivel)>();
            // Una versión de eleventa sin probar detiene todo lo que va allá: urgente (A11-54).
            if (envios.Activo && envios.VersionSinProbarTexto() is { } sinProbar)
                delSigno.Add(("version", "No se le escribe a eleventa: tiene una versión que el puente no conoce", sinProbar, NivelAviso.Urgente));
            foreach (var caja in datos.Piloto?.CajasEliminadas ?? [])
                delSigno.Add(($"caja-eliminada:{caja.ToString(CultureInfo.InvariantCulture)}", "La caja del puente está eliminada en eleventa", CajaEliminada(caja),
                    NivelAviso.Atencion));
            if (restauradaSoloLeyendo is { } soloLeyendo)
                delSigno.Add(("restaurada", "Eleventa ya no tiene lo que le mandó esta caja", RestauradaSoloLeyendo(soloLeyendo), NivelAviso.Atencion));
            if (HoraDistinta(datos.HoraDelServidor, antesDeLeer, ahora, opciones.MinutosDeHoraDistinta) is { } horaDistinta)
                delSigno.Add(("hora", "La hora de la PC de eleventa no es la de esta caja", horaDistinta, NivelAviso.Atencion));
            if (opciones.Escribir && Negativos(datos) is { } negativos)
                delSigno.Add(("negativos", "Quedó existencia negativa en eleventa", negativos, NivelAviso.Atencion));
            if (resultado.Avisos.Keys.FirstOrDefault(a => a.StartsWith(SincronizacionEleventa.InicioContadoConAlgoSinLlegar, StringComparison.Ordinal)) is { } contado)
                delSigno.Add(("contado", "Se contó en eleventa algo con lo de aquí sin llegar", contado, NivelAviso.Atencion));
            // Las ventas «a mano» que el historial no pudo ligar a un solo ticket: quizá cuentan dos veces (auditoría 2, D12).
            if (await HistorialPorTramos.AManoSinDecidirAsync(db, ct) is { Count: > 0 } sinDecidir)
                delSigno.Add((ClaveAMano, TituloAMano, HistorialPorTramos.AvisoAMano(sinDecidir), NivelAviso.Atencion));
            // El historial se pidió y no se pudo aplicar: la marca no se mueve, y los reportes y el sugerido dejan de contar lo nuevo de eleventa
            // (auditoría 2, D12; revisión del PR #371). Una lectura sin el historial (la que pide quien acepta un conteo) no lo quita: no lo probó.
            if (sinHistorial is not null)
                delSigno.Add((ClaveHistorial, TituloHistorial, SinAplicarElHistorial(historial!.Marca), NivelAviso.Atencion));
            foreach (var deLaLectura in delSigno)
                avisos[deLaLectura.Texto] = 1;
            // La lectura ya se aplicó: si no se pueden guardar los avisos, se dice en el registro y se intenta en la siguiente; no la tumba.
            try
            {
                await AvisarAsync(db, delSigno, conHistorial ? [] : [ClaveHistorial], ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                foreach (var pendiente in db.ChangeTracker.Entries<Aviso>().ToList())
                    pendiente.State = EntityState.Detached;
                log.LogWarning(ex, "Lectura de eleventa · no se pudieron poner sus avisos en el «!» (la lectura sí se aplicó): {Error}", ex.Message);
            }
            if (vuelta is { PorRevisar: > 0 } choques)
                avisos[DevolucionesConEleventa.VueltaPorRevisar] = avisos.GetValueOrDefault(DevolucionesConEleventa.VueltaPorRevisar) + choques.PorRevisar;
            if (vuelta is { Retenidas: > 0 } retenidas)
                avisos[DevolucionesConEleventa.VueltaRetenida] = avisos.GetValueOrDefault(DevolucionesConEleventa.VueltaRetenida) + retenidas.Retenidas;
            var texto = resultado.ToString();
            if (delHistorial is not null)
                texto += $"; {delHistorial}";
            if (turnos is { Cortes: > 0 } conCorte)
                texto += $"; {conCorte.Cortes} {(conCorte.Cortes == 1 ? "turno cerrado" : "turnos cerrados")} con el corte de eleventa";
            if (vuelta is { Pasadas: > 0 } pasadas)
                texto += $"; {pasadas.Pasadas} {(pasadas.Pasadas == 1 ? "devolución" : "devoluciones")} de eleventa";
            _estado = new EstadoEleventaDto(true, servidor.ToString(), HoraMexico.ALocal(inicio), true, texto, null,
                HoraMexico.ALocal(inicio + espera), ++_lecturas, avisos);
            (_ultimaBuenaUtc, _sinLeer) = (ahora, null);
            // Cada lectura, con lo que tardó: en el piloto dice cómo contesta eleventa por la red a lo largo del día.
            log.LogInformation("Lectura de eleventa · {Tardo} · {Productos} · {Resultado}{Avisos}", EnvioVentasEleventa.Milisegundos(cronometro.Elapsed),
                $"{datos.Productos.Count.ToString("#,##0", CultureInfo.InvariantCulture)} {(datos.Productos.Count == 1 ? "producto" : "productos")}", texto,
                avisos.Count == 0 ? "" : " · avisos: " + string.Join(" | ", avisos.Select(a => $"{a.Key} ({a.Value})")));
            foreach (var hecho in turnos?.Hechos ?? [])
                log.LogInformation("Turno del piloto · {Hecho}", hecho);
            // Lo que seguía en la bandeja de un turno que eleventa cortó: su hora dice si va al turno siguiente o queda por revisar.
            if (turnos is { Cortes: > 0 })
            {
                envios.Despertar();
                // Con cada corte, una copia de la base, como el corte Z del POS: en el piloto ese no corre (auditoría, 2026-11-04).
                var hora = HoraMexico.ALocal(ahora);
                _ = Task.Run(() => respaldos.Hacer($"z-{hora:HHmm}"), CancellationToken.None);
            }
            // Eleventa contesta: si falta su respaldo del día, que se haga antes de que haya algo que mandarle.
            envios.RespaldarSiFalta();
            return ComoSeLeyo.Leida;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            // Si eleventa no contesta (la PC apagada, la red caída), se sigue vendiendo con lo último que se leyó.
            _estado = new EstadoEleventaDto(true, servidor.ToString(), HoraMexico.ALocal(inicio), false, _estado?.Resultado, LectorEleventa.Explicar(ex, servidor),
                HoraMexico.ALocal(inicio + espera), _lecturas, _estado?.Avisos ?? new Dictionary<string, int>());
            NoSeLeyo(inicio, _estado.Error!);
            // El detalle completo solo de lo inesperado: la red caída, el tiempo o lo que contestó eleventa ya lo dice el texto.
            log.LogWarning(EnvioVentasEleventa.EsDeRed(ex) || ex is FirebirdSql.Data.FirebirdClient.FbException ? null : ex,
                "Lectura de eleventa · no se pudo ({Tardo}): {Motivo}{Detalle}", EnvioVentasEleventa.Milisegundos(cronometro.Elapsed), _estado.Error,
                LectorEleventa.DetalleParaElRegistro(ex, servidor));
            return EnvioVentasEleventa.EsDeRed(ex) ? ComoSeLeyo.NoContesto : ComoSeLeyo.NoSePudo;
        }
    }
}

public static class ApiEleventa
{
    public static void MapearApiEleventa(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/eleventa").ConErrores().SoloSuCaja();

        api.MapGet("", (LecturaEleventa lectura) => lectura.Estado);

        api.MapPost("/leer", (LecturaEleventa lectura) =>
        {
            lectura.LeerAhora();
            return Results.Accepted();
        });

        // La bandeja de salida: lo pendiente, lo que hay que revisar y el último error.
        api.MapGet("/envios", (EnvioVentasEleventa envios, PosDbContext db) => envios.EstadoAsync(db));

        api.MapPost("/enviar", (EnvioVentasEleventa envios) =>
        {
            envios.Despertar();
            return Results.Accepted();
        });

        // Lo que no entra: se deja por revisar para que lo demás pase. Hasta anotarlo a mano, la lectura lo sigue descontando.
        // Lo deja quien entró con «Configuración de la tienda», como anotarlo a mano; queda en la bitácora.
        api.MapPost("/envios/{id:guid}/revisar", async (Guid id, SolicitudRevision s, EnvioVentasEleventa envios, PosDbContext db) =>
            await envios.DejarPorRevisarAsync(db, id, s)
                ? Results.Ok(await envios.EstadoAsync(db))
                : Results.BadRequest(new ErrorDto("Solo se deja por revisar lo que está pendiente.")));

        // Lo que ya quedó en eleventa a mano (pendiente o por revisar): ya no se manda ni se descuenta al leer eleventa. Lo
        // anota quien entró con «Configuración de la tienda», como «Ya lo revisé» y reanudar el puente; queda en la bitácora.
        // Una devolución de aquí de un ticket que está en eleventa dice además cuál es su anotación allá (se ligan): lo que la
        // lectura retenía de ese ticket y no se eligió se pasa en la siguiente lectura, que se pide ya.
        api.MapPost("/envios/{id:guid}/a-mano", async (Guid id, SolicitudAnotadoAMano s, EnvioVentasEleventa envios, PosDbContext db, LecturaEleventa lectura) =>
        {
            if (!await envios.AnotarAManoAsync(db, id, s))
                return Results.BadRequest(new ErrorDto("Solo se anota a mano lo que está pendiente o por revisar."));
            if (s.Anotaciones is { Count: > 0 })
                lectura.LeerAhora();
            return Results.Ok(await envios.EstadoAsync(db));
        });

        // La salida cuando la anotación a mano de una devolución de aquí no cuadra con nada que se pueda elegir: ya se resolvió
        // a mano en eleventa. Lo que eleventa devolvió de ese ticket se pasa a la venta en la siguiente lectura, que se pide ya.
        // Con «Configuración de la tienda»; queda en la bitácora.
        api.MapPost("/envios/{id:guid}/resuelta", async (Guid id, SolicitudRevision s, EnvioVentasEleventa envios, PosDbContext db, LecturaEleventa lectura) =>
        {
            if (!await envios.ResolverAManoAsync(db, id, s))
                return Results.BadRequest(new ErrorDto("Solo se resuelve a mano una devolución de aquí que espera su anotación en eleventa."));
            lectura.LeerAhora();
            return Results.Ok(await envios.EstadoAsync(db));
        });

        // Una recepción por revisar (recibir-mercancia-con-eleventa.md, R2): reintentarla, decir que no va a eleventa (la existencia de aquí baja
        // a la de eleventa) o quitarle un producto que eleventa ya no tiene. Con «Recibir con factura: modificar lo que llegó»; a la bitácora.
        api.MapPost("/envios/{id:guid}/reintentar", async (Guid id, SolicitudRevision s, EnvioVentasEleventa envios, PosDbContext db) =>
            await envios.ReintentarRecepcionAsync(db, id, s)
                ? Results.Ok(await envios.EstadoAsync(db))
                : Results.BadRequest(new ErrorDto("Solo se reintenta una recepción que quedó por revisar.")));

        api.MapPost("/envios/{id:guid}/no-va", async (Guid id, SolicitudRevision s, EnvioVentasEleventa envios, PosDbContext db, LecturaEleventa lectura) =>
        {
            if (!await envios.NoVaAEleventaAsync(db, id, s))
                return Results.BadRequest(new ErrorDto("Solo se deja sin mandar una recepción pendiente o por revisar."));
            lectura.LeerAhora();
            return Results.Ok(await envios.EstadoAsync(db));
        });

        api.MapPost("/envios/{id:guid}/quitar/{varianteId:guid}", async (Guid id, Guid varianteId, SolicitudRevision s, EnvioVentasEleventa envios, PosDbContext db) =>
            await envios.QuitarDeLaRecepcionAsync(db, id, varianteId, s)
                ? Results.Ok(await envios.EstadoAsync(db))
                : Results.BadRequest(new ErrorDto("Solo se le quita un producto a una recepción que quedó por revisar.")));

        // Las devoluciones de eleventa que pueden ser la anotación a mano de una devolución de aquí, leídas en vivo: para elegir
        // la suya al marcarla «Ya lo anoté en eleventa».
        api.MapGet("/envios/{id:guid}/anotaciones", async (Guid id, EnvioVentasEleventa envios, PosDbContext db) => await envios.AnotacionesAsync(db, id));

        // Devolver con el folio de eleventa (también un ticket cobrado en eleventa) y lo que quedó por revisar (ApiPuenteEleventa).
        api.MapearPuente();
    }
}

/// <summary>
/// Lo que todavía falta para poder prender el «Interruptor con eleventa» (<see cref="PapeleriaPos.Eleventa.CatalogoParaEleventa.FaltaParaEncender"/>):
/// un servicio, para que las pruebas del camino de la bandeja puedan dar la lista por resuelta.
/// </summary>
public sealed record RequisitosDelCatalogo(IReadOnlyList<string> Faltan)
{
    public static RequisitosDelCatalogo DelCodigo { get; } = new(PapeleriaPos.Eleventa.CatalogoParaEleventa.FaltaParaEncender);
}
