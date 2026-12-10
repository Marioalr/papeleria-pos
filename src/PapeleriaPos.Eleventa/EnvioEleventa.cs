using System.Text.RegularExpressions;
using FirebirdSql.Data.FirebirdClient;
using PapeleriaPos.Nucleo.Ventas;

namespace PapeleriaPos.Eleventa;

/// <summary>
/// La caja de eleventa como la que vende la caja nueva (<c>CAJAS.ID</c>) y su cajero (<c>USUARIOS.ID</c>). Son datos
/// de la tienda: van en la configuración de esa PC, nunca en el repositorio. Desde el piloto alfa (2026-10-25) cada cosa va a
/// nombre de quien la hizo (el <c>Cajero</c> de la venta, la devolución o la entrada o salida); este cajero queda para lo de
/// quien no viene de eleventa.
/// </summary>
/// <param name="Ip">La IP de esta PC, para <c>CAJAS.ULTIMA_IP</c> al abrir el turno, como lo anota eleventa.</param>
/// <param name="AbreTurno">
/// Si eleventa no tiene turno abierto para esa caja, el puente lo abre con el turno de la caja nueva. Falso en el piloto
/// (<see cref="CorteEnElPiloto"/>): el turno lo abre eleventa con su fondo y lo cierra su corte; sin turno, lo que se
/// manda espera (<see cref="CorteEnElPiloto.AbreLaCajaEnEleventa"/>). Solo para convivir con eleventa: se quita al dejarlo.
/// </param>
public sealed record CajaEnEleventa(int CajaId, int CajeroId, string? Ip = null, bool AbreTurno = true)
{
    /// <summary>
    /// El turno propio (<see cref="TurnoPropioEnEleventa"/>, 2026-11-28): esta caja de eleventa es solo del POS, y todas sus cajas escriben
    /// ahí en un mismo turno, el que abre el puente. Solo se escribe en ese turno (el que el puente anotó en la base del POS): con cualquier
    /// otro turno abierto en la caja no se escribe nada y lo que se manda espera. Vacío en las herramientas y en el piloto de un mismo
    /// turno: como antes.
    /// </summary>
    public TurnoPropio? TurnoPropio { get; init; }

    /// <summary>
    /// El servicio escribe con turno propio (<c>Eleventa:TurnoPropio</c>): sin <see cref="TurnoPropio"/> no se escribe nada que lleve
    /// turno. Así, si alguien olvida decir cuál es el turno del puente, no se escribe en el turno que eleventa tenga abierto.
    /// </summary>
    public bool SoloTurnoPropio { get; init; }

    /// <summary>
    /// Lo último que escribió el puente: antes de escribir, en la misma transacción, se revisa que siga en eleventa; si no,
    /// eleventa se restauró a un respaldo anterior y no se escribe (<see cref="EleventaRestaurada"/>). Vacía, no se revisa.
    /// Solo del piloto (<see cref="RestauracionDeEleventa"/>).
    /// </summary>
    public HuellaDelPuente? Huella { get; init; }

    /// <summary>
    /// Las versiones de la base de eleventa en las que se escribe (<see cref="VersionDeEleventa"/>): antes de escribir, en la misma transacción, se
    /// lee la de la base; si no es una de estas, no se escribe nada (<see cref="EleventaDeOtraVersion"/>). Sin lista (<c>null</c>), no se revisa
    /// (las herramientas); con la lista vacía no se escribe en ninguna.
    /// </summary>
    public IReadOnlySet<int>? Versiones { get; init; }

    /// <summary>
    /// Si quien manda todavía espera esta escritura. Se pregunta justo antes de confirmarla en eleventa: si ya la dio por
    /// perdida (tardó más de la cuenta y se dejó de esperar), se deshace en vez de confirmarse, para que no entre tarde,
    /// cuando aquí ya se decidió sin ella (revisión del 2026-10-17). Vacía, se confirma siempre.
    /// </summary>
    public Func<bool>? SigueEsperando { get; init; }
}

/// <summary>Una escritura que quien la mandó ya dejó de esperar: se deshizo en vez de confirmarse (<see cref="CajaEnEleventa.SigueEsperando"/>).</summary>
public sealed class EscrituraDejada() : InvalidOperationException("Se dejó de esperar esta escritura: se deshizo sin confirmarla en eleventa.");

/// <summary>Una venta cobrada en efectivo, como la entiende eleventa.</summary>
/// <param name="CreadaLocal">Cuándo se empezó en la caja nueva (hora local). También es su marca en eleventa: así no se manda dos veces.</param>
/// <param name="CobradaLocal">Cuándo se cobró (hora local).</param>
/// <param name="PagoCon">El efectivo que dio el cliente.</param>
/// <param name="Turno">El turno de la caja nueva, por si en eleventa no hay uno abierto y hay que abrirlo.</param>
/// <param name="Cajero">
/// El <c>USUARIOS.ID</c> de eleventa de quien la cobró (2026-10-25): su <c>CAJERO_ID</c> y el usuario de su salida de
/// inventario. Vacío: el de la caja (<see cref="CajaEnEleventa.CajeroId"/>).
/// </param>
/// <param name="Folio">
/// El folio que ya tiene en la caja (2026-11-27: los folios de la caja siguen a eleventa): eleventa lo toma si va después de su último, y la
/// venta tiene uno solo. Vacío, o ya alcanzado por eleventa: el siguiente (<paramref name="FolioMinimo"/>).
/// </param>
/// <param name="FolioMinimo">
/// El último que la caja ya dio: si eleventa no toma <paramref name="Folio"/>, el suyo va después de este y de su último, así tampoco se
/// repite con uno de la caja.
/// </param>
/// <param name="FolioSigueAEleventaDesde">
/// El último folio de eleventa que vio la caja la primera vez (desde entonces sus folios siguen a eleventa): un <paramref name="Folio"/>
/// después de ese, libre en eleventa, se toma aunque eleventa ya vaya más adelante (salió en el ticket mientras eleventa no contestaba).
/// Vacío: la caja todavía no seguía a eleventa.
/// </param>
public sealed record VentaParaEleventa(
    DateTime CreadaLocal, DateTime CobradaLocal, decimal PagoCon, TurnoParaEleventa Turno, IReadOnlyList<ArticuloParaEleventa> Articulos,
    int? Cajero = null, int? Folio = null, int FolioMinimo = 0, int? FolioSigueAEleventaDesde = null)
{
    public decimal Total => Articulos.Sum(a => a.Importe);
}

public sealed record TurnoParaEleventa(DateTime AbiertoLocal, decimal DineroInicial);

/// <summary>
/// El turno que el puente abre en la caja de eleventa del POS con turno propio (<see cref="TurnoPropioEnEleventa"/>), como está anotado
/// en la base del POS: uno solo para todas las cajas del POS.
/// </summary>
/// <param name="AbiertoLocal">Su <c>INICIO_EN</c>, que el puente decide y anota antes de abrirlo: con él lo reconoce aunque no haya alcanzado a anotar su número.</param>
/// <param name="DineroInicial">El fondo del turno del POS que lo abre.</param>
/// <param name="TurnoId"><c>TURNOS.ID</c>, una vez abierto y anotado; vacío si todavía no.</param>
public sealed record TurnoPropio(DateTime AbiertoLocal, decimal DineroInicial, int? TurnoId = null)
{
    /// <summary>Si ese turno de eleventa es el del puente: por su número o por la hora en que se abrió.</summary>
    public bool Es(int turnoId, DateTime inicioEn) => turnoId == TurnoId || TurnoPropioEnEleventa.EsElMismo(inicioEn, AbiertoLocal);
}

/// <summary>
/// El turno del puente ya está cerrado en eleventa y aquí seguía anotado como abierto (lo cerraron allá): quien manda lo da por cerrado
/// y, en el siguiente intento, el puente abre otro. No se escribió nada.
/// </summary>
public sealed class TurnoPropioCerrado(DateTime cerradoLocal) : InvalidOperationException(TurnoPropioEnEleventa.CerradoAlla(cerradoLocal))
{
    public DateTime CerradoLocal { get; } = cerradoLocal;
}

/// <summary>El corte Z de un turno del POS con turno propio, para el turno del puente en eleventa.</summary>
/// <param name="CierraElTurno">
/// Si con este corte se cierra el turno del puente: solo cuando ya no queda ningún turno del POS abierto. Si no, solo se anota lo que
/// faltó o sobró, y el turno de eleventa sigue abierto para las demás cajas.
/// </param>
/// <param name="Cajero">De quién es el turno del POS que se cortó: lo que dice el movimiento de lo que faltó o sobró.</param>
/// <param name="AbiertoLocal">Cuándo se abrió ese turno del POS.</param>
/// <param name="SoloEse">
/// Sin corte del POS: el puente cierra su turno porque terminó (auditoría 2, A11-61). Solo ese, por su número o su <c>INICIO_EN</c>; si el
/// abierto allá es otro (uno que esta base no recuerda), no hay nada que cerrar: a ese lo adopta lo siguiente que se escriba.
/// </param>
public sealed record CorteDelPos(bool CierraElTurno, string? Cajero = null, DateTime? AbiertoLocal = null, bool SoloEse = false);

/// <param name="ProductoId"><c>PRODUCTOS.ID</c> de eleventa; vacío si eleventa no lo tiene: entonces va como artículo común.</param>
/// <param name="Nombre">Para el artículo común; los de eleventa llevan su propio nombre.</param>
/// <param name="Cantidad">En la unidad de eleventa (las mismas que se importaron: piezas, metros, piezas sueltas a granel).</param>
/// <param name="Importe">Lo que se cobró por la línea, con IVA.</param>
/// <param name="ConMayoreo">
/// Se cobró con una escala de mayoreo (2026-10-24): en eleventa va como el F11, con <c>USA_MAYOREO</c> y lo ahorrado en el
/// <c>TOTAL_AHORRADO</c> del ticket.
/// </param>
/// <param name="AhorroMayoreo">Lo que se ahorró con el mayoreo contra el menudeo, en pesos: (menudeo − mayoreo) × cantidad.</param>
/// <param name="Descuento">
/// Lo que se rebajó abajo de su precio (el de menudeo o, con mayoreo, el de mayoreo), en pesos: el descuento, una promoción o el
/// precio cambiado a la baja. En eleventa es el <c>PORCENTAJE_DESCUENTO</c> del renglón y cuenta en el <c>TOTAL_AHORRADO</c> del
/// ticket, como lo deja eleventa (revisión del PR #139).
/// </param>
/// <param name="Redondeo">
/// El redondeo del efectivo que va en el importe de esta línea (la más grande), para que el total de eleventa sea lo que entró a
/// la caja. No es descuento: el porcentaje del descuento se saca sin él.
/// </param>
/// <param name="Codigo">
/// Sin <paramref name="ProductoId"/>, el código del producto de eleventa con que va (las impresiones, «IMP», 2026-10-25): se busca
/// allá al escribir. Si eleventa no lo tiene, va como artículo común.
/// </param>
/// <param name="NombrePropio">
/// En eleventa el renglón lleva <paramref name="Nombre"/> aunque sea de un producto suyo: la línea de impresiones dice qué trabajos
/// de Control Print se cobraron («Impresión #1234»), que allá siguen «por cobrar» (2026-10-25).
/// </param>
public sealed record ArticuloParaEleventa(
    int? ProductoId, string Nombre, decimal Cantidad, decimal Importe, bool ConMayoreo = false, decimal AhorroMayoreo = 0, decimal Descuento = 0,
    decimal Redondeo = 0, string? Codigo = null, bool NombrePropio = false);

/// <param name="YaEstaba">Ya se había mandado (por ejemplo, se cortó la red justo al confirmar): no se escribió otra vez.</param>
/// <param name="FolioRepetido">
/// Otra caja de eleventa cobró con el mismo folio en el mismo instante y, después de tomar el siguiente unas veces, sigue
/// chocando. Eleventa también lo permite; queda para revisar.
/// </param>
/// <param name="Turno">El turno de eleventa donde quedó (vacío si ya estaba): el turno de la caja nueva lo adopta.</param>
/// <param name="FolioAnterior">El folio que tenía antes de tomar el siguiente porque otra caja lo usó al mismo tiempo.</param>
public sealed record VentaEnEleventa(int TicketId, int Folio, bool YaEstaba, bool FolioRepetido, TurnoDeEleventa? Turno = null, int? FolioAnterior = null)
{
    /// <summary>
    /// El cajero de ese turno de eleventa (<c>TURNOS.ID_CAJERO</c>; vacío si ya estaba): eleventa nunca le pone a una venta otro
    /// cajero que el de su turno (base del 2026-10-24), así que si es otro, el puente lo dice en su registro.
    /// </summary>
    public int? CajeroDelTurno { get; init; }
}

/// <summary>Un turno de eleventa (<c>TURNOS.ID</c>) y cuándo empezó (hora de la tienda): juntos dicen que es el mismo turno.</summary>
public sealed record TurnoDeEleventa(int Id, DateTime InicioLocal);

/// <summary>
/// Eleventa ya tiene otra cosa: su turno ya se cortó, hay dos abiertos para la caja, el ticket ya está cancelado… No es la
/// red y reintentar no lo arregla: lo que choca queda por revisar y lo demás de la bandeja sigue (docs/migracion-eleventa.md,
/// «Lo que falta para el piloto»). Solo del piloto: se quita al dejar eleventa.
/// </summary>
/// <param name="motivo">
/// Si se anota a mano allá (no está en eleventa) o eleventa ya lo tenía (no se anota: se revisa). Con eso la vuelta sabe si
/// una devolución que llega de eleventa puede ser su anotación a mano.
/// </param>
public sealed class ChoqueConEleventa(string mensaje, MotivoPorRevisar motivo = MotivoPorRevisar.Otro) : InvalidOperationException(mensaje)
{
    public MotivoPorRevisar Motivo { get; } = motivo;

    /// <summary>De una recepción, los <c>PRODUCTOS.ID</c> que eleventa ya no tiene (los borró o nunca los tuvo): solo esos se pueden quitar de ella.</summary>
    public IReadOnlyList<int> SinProducto { get; init; } = [];
}

/// <summary>Cómo quedó el folio de un ticket después de revisar que otra caja no lo usó al mismo tiempo.</summary>
/// <param name="Anterior">El que tenía antes de tomar el siguiente; vacío si no se cambió.</param>
public sealed record FolioRevisado(int Folio, bool Repetido, int? Anterior);

/// <summary>
/// Escribe en eleventa una venta de la caja nueva como la escribe una caja de eleventa al cobrar
/// (docs/migracion-eleventa.md, «Cómo escribe eleventa una venta»): el ticket con su folio, sus artículos, la salida de
/// inventario y los acumulados del turno, del día y del departamento. Todo en una sola transacción: entra completa o
/// no entra. La caja nueva escanea contra su propia base, así que no deja los apartados que eleventa pone al escanear
/// (al cobrar ya no queda ninguno).
/// </summary>
public static partial class EnvioEleventa
{
    /// <summary>El departamento donde eleventa pone sus artículos comunes.</summary>
    public const string DepartamentoComunes = "Productos Comunes";

    /// <summary>
    /// Lo más largo que eleventa guarda como código en sus ventas y devoluciones (<c>TCODIGOPRODUCTO</c>, VARCHAR(20)), aunque el
    /// producto admita 50. En la tienda el más largo tiene 20 (2026-10-24).
    /// </summary>
    public const int LargoDelCodigo = 20;

    // Lo que Firebird dice cuando otra caja tiene apartado el mismo renglón (la misma existencia, por ejemplo).
    private static readonly HashSet<int> Choques = [335544345 /* lock_conflict */, 335544336 /* deadlock */, 335544451 /* update_conflict */];

    public static async Task<VentaEnEleventa> MandarAsync(ServidorEleventa servidor, CajaEnEleventa caja, VentaParaEleventa venta, CancellationToken ct = default)
    {
        await using var conexion = new FbConnection(servidor.Cadena());
        await conexion.OpenAsync(ct);
        return await MandarAsync(conexion, caja, venta, ct);
    }

    /// <summary>
    /// Una venta de la caja nueva que ya está en eleventa, por su marca (la caja y <c>CREADO_EN</c>, como la busca
    /// <see cref="MandarAsync(FbConnection, CajaEnEleventa, VentaParaEleventa, CancellationToken)"/> antes de escribirla),
    /// sin escribir nada: para saber si un intento que se cortó por tiempo o por la red alcanzó a guardarla. Vacía si no está.
    /// </summary>
    /// <param name="creadaLocal">Cuándo se empezó en la caja nueva (hora local): su marca.</param>
    public static async Task<VentaEnEleventa?> BuscarVentaAsync(ServidorEleventa servidor, CajaEnEleventa caja, DateTime creadaLocal,
        CancellationToken ct = default)
    {
        var creada = new DateTime(creadaLocal.Ticks - creadaLocal.Ticks % 1000);
        await using var conexion = new FbConnection(servidor.Cadena());
        await conexion.OpenAsync(ct);
        await using var tx = await conexion.BeginTransactionAsync(new FbTransactionOptions
        {
            TransactionBehavior = FbTransactionBehavior.Read | FbTransactionBehavior.ReadCommitted | FbTransactionBehavior.RecVersion | FbTransactionBehavior.NoWait,
        }, ct);
        await using var sql = new Sql(conexion, tx, ct);
        var ya = await sql.FilaAsync("SELECT ID, FOLIO FROM VENTATICKETS WHERE CAJA_ID = @caja AND CREADO_EN = @creada AND ESTA_ABIERTO = 'f'",
            [("caja", caja.CajaId), ("creada", creada)]);
        await tx.CommitAsync(ct);
        return ya is null ? null : new VentaEnEleventa(Convert.ToInt32(ya[0]), Convert.ToInt32(ya[1]), YaEstaba: true, FolioRepetido: false);
    }

    /// <summary>
    /// Una devolución o cancelación que escribió la caja 2 (la de una venta suya o la de un ticket de eleventa), por su marca
    /// (<c>TICKET_ID</c> + <c>DEVUELTO_EN</c>, la hora en que se hizo aquí), sin escribir nada. Vacía si no está.
    /// </summary>
    public static async Task<int?> BuscarDevolucionAsync(ServidorEleventa servidor, int ticket, DateTime devueltaLocal, CancellationToken ct = default)
    {
        var devuelta = new DateTime(devueltaLocal.Ticks - devueltaLocal.Ticks % 1000);
        return await BuscarAsync(servidor, "SELECT ID FROM DEVOLUCIONES WHERE TICKET_ID = @ticket AND DEVUELTO_EN = @devuelta",
            [("ticket", ticket), ("devuelta", devuelta)], ct);
    }

    /// <summary>Una entrada o salida de efectivo que escribió la caja 2, por su marca (la caja, el tipo y la hora), sin escribir nada. Vacía si no está.</summary>
    public static async Task<int?> BuscarMovimientoAsync(ServidorEleventa servidor, CajaEnEleventa caja, bool esEntrada, DateTime hechaLocal,
        CancellationToken ct = default)
    {
        var cuando = new DateTime(hechaLocal.Ticks - hechaLocal.Ticks % 1000);
        return await BuscarAsync(servidor, "SELECT ID FROM CORTE_MOVIMIENTOS WHERE ID_CAJA = @caja AND TIPO = @tipo AND CUANDO_FUE = @cuando",
            [("caja", caja.CajaId), ("tipo", esEntrada ? "Entrada" : "Salida"), ("cuando", cuando)], ct);
    }

    private static async Task<int?> BuscarAsync(ServidorEleventa servidor, string consulta, (string Nombre, object? Valor)[] parametros, CancellationToken ct)
    {
        await using var conexion = new FbConnection(servidor.Cadena());
        await conexion.OpenAsync(ct);
        await using var tx = await conexion.BeginTransactionAsync(new FbTransactionOptions
        {
            TransactionBehavior = FbTransactionBehavior.Read | FbTransactionBehavior.ReadCommitted | FbTransactionBehavior.RecVersion | FbTransactionBehavior.NoWait,
        }, ct);
        await using var sql = new Sql(conexion, tx, ct);
        var id = await sql.ValorAsync(consulta, parametros);
        await tx.CommitAsync(ct);
        return id is null ? null : Convert.ToInt32(id);
    }

    /// <summary>
    /// Si choca con otra caja que escribe lo mismo en ese instante, lo vuelve a intentar desde el principio unas
    /// veces; si sigue chocando, el error sale y la venta se queda en la bandeja para la siguiente vuelta.
    /// </summary>
    public static async Task<VentaEnEleventa> MandarAsync(FbConnection c, CajaEnEleventa caja, VentaParaEleventa venta, CancellationToken ct = default)
    {
        if (venta.Articulos.Count == 0)
            throw new ArgumentException("La venta no tiene artículos.", nameof(venta));

        for (var intento = 1; ; intento++)
        {
            try
            {
                return await EscribirAsync(c, caja, venta, ct);
            }
            catch (FbException ex) when (intento < 5 && ex.Errors.Any(e => Choques.Contains(e.Number)))
            {
                await Task.Delay(200 * intento, ct);
            }
        }
    }

    private static async Task<VentaEnEleventa> EscribirAsync(FbConnection c, CajaEnEleventa caja, VentaParaEleventa venta, CancellationToken ct)
    {
        // Firebird guarda la hora en diezmilésimas de segundo; eleventa, la del cobro en segundos.
        var creada = new DateTime(venta.CreadaLocal.Ticks - venta.CreadaLocal.Ticks % 1000);
        var cobrada = new DateTime(venta.CobradaLocal.Ticks - venta.CobradaLocal.Ticks % TimeSpan.TicksPerSecond);

        await using var tx = await c.BeginTransactionAsync(new FbTransactionOptions
        {
            TransactionBehavior = FbTransactionBehavior.Write | FbTransactionBehavior.Concurrency | FbTransactionBehavior.NoWait,
        }, ct);
        await using var sql = new Sql(c, tx, ct);
        await RevisarHuellaAsync(c, tx, caja, ct);

        if (await sql.FilaAsync("SELECT ID, FOLIO FROM VENTATICKETS WHERE CAJA_ID = @caja AND CREADO_EN = @creada AND ESTA_ABIERTO = 'f'",
                [("caja", caja.CajaId), ("creada", creada)]) is { } ya)
        {
            await tx.CommitAsync(ct);
            // Ya estaba: lo escribió un intento anterior que aquí no se supo (se cortó la red al confirmar) o, después de restaurar
            // un respaldo del POS, uno que ya se había confirmado y cuyo folio pudo salir impreso (revisión del PR #136). Su folio no
            // se cambia: si otra caja tiene el mismo, queda como repetido, como en la revisión tardía (FoliosRepetidos).
            var (ticketYa, folioYa) = (Convert.ToInt32(ya[0]), Convert.ToInt32(ya[1]));
            return new VentaEnEleventa(ticketYa, folioYa, YaEstaba: true, await FolioDeOtroAsync(c, ticketYa, folioYa, ct));
        }

        // A nombre de quien la cobró (2026-10-25); si no viene de eleventa, del cajero de la caja.
        var cajero = venta.Cajero ?? caja.CajeroId;
        var (deEleventa, cajeroDelTurno) = await TurnoParaAsync(sql, caja, cobrada, venta.Turno, cajero);
        var turno = deEleventa.Id;
        var dia = await DiaAsync(sql, caja.CajaId, cobrada.Date);
        var articulos = await ArmarAsync(sql, venta.Articulos);

        var total = articulos.Sum(a => a.Importe);
        var ganancia = articulos.Sum(a => a.Ganancia);
        // Como eleventa: lo que se ahorró contra el precio de lista (el menudeo), con el mayoreo y con el descuento (revisión del PR #139).
        var ahorrado = articulos.Sum(a => a.AhorroMayoreo + a.Descuento);
        // El de la caja si va después del último de eleventa; o si eleventa no lo ha usado y la caja ya seguía a eleventa cuando lo dio
        // (va después de desde dónde la sigue) (un
        // ticket que salió con él mientras eleventa no contestaba, aunque otra caja haya cobrado después). Si no, el siguiente de los dos
        // (2026-11-27). Uno de una caja que todavía no seguía a eleventa no se mete en un hueco viejo de eleventa.
        var ultimo = Convert.ToInt32(await sql.ValorAsync("SELECT MAX(FOLIO) FROM VENTATICKETS") ?? 0);
        var folio = venta.Folio is { } propio && (propio > ultimo || propio > venta.FolioSigueAEleventaDesde
                && Convert.ToInt32(await sql.ValorAsync("SELECT COUNT(*) FROM VENTATICKETS WHERE FOLIO = @folio", [("folio", propio)])) == 0)
            ? propio
            : Math.Max(ultimo, venta.FolioMinimo) + 1;
        // Como los numera eleventa: los cobrados del turno, sin contar el que tiene abierto.
        var nombre = $"Ticket {Convert.ToInt32(await sql.ValorAsync("SELECT COUNT(*) FROM VENTATICKETS WHERE TURNO_ID = @turno AND ESTA_ABIERTO = 'f'",
            [("turno", turno)])) + 1}";
        var ticket = await sql.NuevoIdAsync("GEN_VENTATICKETS_ID");

        await sql.EjecutarAsync("""
            INSERT INTO VENTATICKETS (ID, FOLIO, CAJA_ID, CAJERO_ID, NOMBRE, CREADO_EN, SUBTOTAL, IMPUESTOS, TOTAL, GANANCIA,
                ESTA_ABIERTO, VENDIDO_EN, PAGO_CON, NUMERO_ARTICULOS, PAGADO_EN, OPERACION_ID, NOTAS, FORMA_PAGO, REFERENCIA,
                TURNO_ID, NOTAS_AL_PIE, TOTAL_FACTURABLE, IMPRIMIR_DATOS_CLIENTE, TOTAL_AHORRADO)
            VALUES (@id, @folio, @caja, @cajero, @nombre, @creada, @total, 0, @total, @ganancia,
                'f', @cobrada, @pagoCon, @numero, @cobrada, -1, @vacio, 'e', '',
                @turno, @vacio, @total, 'f', @ahorrado)
            """,
            [("id", ticket), ("folio", folio), ("caja", caja.CajaId), ("cajero", cajero), ("nombre", nombre), ("creada", creada),
             ("total", (double)total), ("ganancia", (double)ganancia), ("cobrada", cobrada), ("pagoCon", (double)venta.PagoCon),
             ("numero", articulos.Sum(a => a.Piezas)), ("vacio", Array.Empty<byte>()), ("turno", turno), ("ahorrado", (double)ahorrado)]);

        foreach (var a in articulos)
        {
            var id = await sql.NuevoIdAsync("GEN_VENTATICKETS_ARTICULOS_ID");
            // Así arma eleventa el código de un artículo común: un número al azar y el contador antes de este renglón.
            var codigo = a.Codigo ?? $"COMUN-{Random.Shared.Next(1, 10000)}-{id - 1}";
            await sql.EjecutarAsync("""
                INSERT INTO VENTATICKETS_ARTICULOS (ID, TICKET_ID, PRODUCTO_CODIGO, PRODUCTO_NOMBRE, CANTIDAD, GANANCIA, DEPARTAMENTO_ID,
                    PAGADO_EN, USA_MAYOREO, PORCENTAJE_DESCUENTO, IMPUESTOS_USADOS, IMPUESTO_UNITARIO, PRECIO_USADO, CANTIDAD_DEVUELTA,
                    FUE_DEVUELTO, PORCENTAJE_PAGADO, PRECIO_FINAL, AGREGADO_EN, TOTAL_ARTICULO)
                VALUES (@id, @ticket, @codigo, @nombre, @cantidad, @ganancia, @depto,
                    @cobrada, @mayoreo, @descuento, ',', 0, @precio, 0,
                    'f', 1000000, @precio, @cobrada, @importe)
                """,
                [("id", id), ("ticket", ticket), ("codigo", codigo), ("nombre", Recortar(a.Nombre, 255)), ("cantidad", (double)a.Cantidad),
                 ("ganancia", (double)a.GananciaPorPieza), ("depto", a.DepartamentoId), ("cobrada", cobrada), ("precio", (double)a.Precio),
                 ("importe", (double)a.Importe), ("mayoreo", a.ConMayoreo ? "t" : "f"), ("descuento", (double)a.PorcentajeDescuento)]);
        }

        // Lo que eleventa no lleva en inventario no se resta ni va al kardex, como cuando lo vende eleventa (A11-01).
        foreach (var a in articulos.Where(a => a.ProductoId is not null && a.UsaInventario))
            await SacarDeInventarioAsync(sql, a, folio, ticket, cobrada, caja, cajero);

        await SumarAsync(sql, "TURNOS", "ID = @id", turno, total, ganancia);
        await SumarAsync(sql, "CORTE_OPERACIONES", "ID = @id", dia, total, ganancia);
        foreach (var depto in articulos.GroupBy(a => a.DepartamentoId))
        {
            var (ventas, ganancias) = (depto.Sum(a => a.Importe), depto.Sum(a => a.Ganancia));
            await SumarPorDepartamentoAsync(sql, "CORTE_VENTAS_POR_DEPTO", "ID_TURNO", turno, depto.Key, ventas, ganancias);
            await SumarPorDepartamentoAsync(sql, "CORTE_VENTAS_DEPTO_OPERACIONES", "ID_OPERACION", dia, depto.Key, ventas, ganancias);
        }

        SigueEsperando(caja);
        await tx.CommitAsync(ct);

        // Eleventa toma el folio como el último más uno, sin candado: si otra caja cobró en el mismo instante, se repite. Este
        // ticket todavía no se entrega, así que es él quien toma el siguiente.
        var revisado = await RevisarFolioAsync(c, ticket, folio, ct, venta.FolioMinimo);
        return new VentaEnEleventa(ticket, revisado.Folio, YaEstaba: false, revisado.Repetido, deEleventa, revisado.Anterior) { CajeroDelTurno = cajeroDelTurno };
    }

    /// <summary>
    /// Justo después de guardar (docs/migracion-eleventa.md, «Folios repetidos»): si otro ticket ya tiene ese folio (otra
    /// caja cobró casi al mismo tiempo y eleventa no lo impide), este todavía no se entregó con él (el cobro lo imprime
    /// después; si la venta va en la vuelta, salió con el folio de la caja). Toma el siguiente y corrige solo lo suyo: el
    /// folio del ticket y su kardex («Venta #folio»). El otro ticket no se toca. Si después de unas vueltas sigue chocando,
    /// se queda como está y se avisa.
    /// </summary>
    /// <param name="minimo">El último folio que ya dio la caja: el siguiente va después de él también.</param>
    public static async Task<FolioRevisado> RevisarFolioAsync(FbConnection c, int ticket, int folio, CancellationToken ct = default, int minimo = 0)
    {
        int? anterior = null;
        for (var vuelta = 0; ; vuelta++)
        {
            if (!await FolioDeOtroAsync(c, ticket, folio, ct))
                return new FolioRevisado(folio, Repetido: false, anterior);
            if (vuelta == 3)
                return new FolioRevisado(folio, Repetido: true, anterior);
            var deAntes = folio;
            try
            {
                folio = await ConReintentosAsync(() => CambiarFolioAsync(c, ticket, deAntes, minimo, ct), ct);
            }
            catch (FbException ex) when (ex.Errors.Any(e => Choques.Contains(e.Number)))
            {
                // Otra caja escribe lo mismo una y otra vez: la venta ya está en eleventa; se queda con su folio y se avisa.
                return new FolioRevisado(folio, Repetido: true, anterior);
            }
            anterior ??= deAntes;
        }
    }

    /// <summary>Si otro ticket de eleventa tiene ese folio (solo lee, con lo ya confirmado).</summary>
    private static async Task<bool> FolioDeOtroAsync(FbConnection c, int ticket, int folio, CancellationToken ct)
    {
        await using var revision = await c.BeginTransactionAsync(new FbTransactionOptions
        {
            TransactionBehavior = FbTransactionBehavior.Read | FbTransactionBehavior.ReadCommitted | FbTransactionBehavior.RecVersion | FbTransactionBehavior.NoWait,
        }, ct);
        await using var sql = new Sql(c, revision, ct);
        var otros = Convert.ToInt32(await sql.ValorAsync(
            "SELECT COUNT(*) FROM VENTATICKETS WHERE FOLIO = @folio AND ID <> @ticket", [("folio", folio), ("ticket", ticket)]));
        await revision.CommitAsync(ct);
        return otros > 0;
    }

    /// <summary>
    /// El siguiente folio para el ticket, solo si todavía tiene el que se revisó: la misma revisión pudo correr dos veces (un
    /// intento que se cortó por tiempo y siguió, y el que lo reintentó) y la segunda no lo mueve otra vez (revisión del
    /// 2026-10-17). Regresa el folio que quedó.
    /// </summary>
    private static async Task<int> CambiarFolioAsync(FbConnection c, int ticket, int folio, int minimo, CancellationToken ct)
    {
        await using var tx = await c.BeginTransactionAsync(new FbTransactionOptions
        {
            TransactionBehavior = FbTransactionBehavior.Write | FbTransactionBehavior.Concurrency | FbTransactionBehavior.NoWait,
        }, ct);
        await using var sql = new Sql(c, tx, ct);
        var nuevo = Math.Max(Convert.ToInt32(await sql.ValorAsync("SELECT MAX(FOLIO) FROM VENTATICKETS") ?? 0), minimo) + 1;
        if (await sql.EjecutarAsync("UPDATE VENTATICKETS SET FOLIO = @nuevo WHERE ID = @ticket AND FOLIO = @folio",
                [("nuevo", nuevo), ("ticket", ticket), ("folio", folio)]) == 0)
        {
            // Ya lo movió la otra: se queda con el que tiene.
            var actual = Convert.ToInt32(await sql.ValorAsync("SELECT FOLIO FROM VENTATICKETS WHERE ID = @ticket", [("ticket", ticket)]) ?? folio);
            await tx.CommitAsync(ct);
            return actual;
        }
        await sql.EjecutarAsync("UPDATE INVENTARIO_HISTORIAL SET DESCRIPCION = @nueva WHERE VENTA_ID = @ticket AND DESCRIPCION = @vieja",
            [("nueva", $"Venta #{nuevo}"), ("vieja", $"Venta #{folio}"), ("ticket", ticket)]);
        await tx.CommitAsync(ct);
        return nuevo;
    }

    /// <summary>
    /// El turno de eleventa al que va lo que pasó a esa hora en la caja nueva (docs/migracion-eleventa.md, «Eleventa
    /// abierto en la caja 2»): el de la caja que estaba abierto entonces o, si no había ninguno, el siguiente que se abrió.
    /// Es el primero que terminó después (o sigue abierto), y su corte es el que cuenta ese efectivo:
    /// <list type="bullet">
    /// <item>si ya se cortó, lo que pasó antes del corte ya se contó allá y no se manda: queda por revisar
    /// (<see cref="ChoqueConEleventa"/>);</item>
    /// <item>si hay dos turnos abiertos para la caja, no se sabe cuál: también queda por revisar. La base de eleventa no lo
    /// deja (<c>UNQ_TURNO_ABIERTO_CAJA</c>), pero por si una no lo trae. El puente nunca abre un segundo turno;</item>
    /// <item>si no hay ninguno, en el piloto (<see cref="CajaEnEleventa.AbreTurno"/>) no se escribe nada y lo que se manda
    /// espera a que eleventa lo abra; fuera del piloto (las herramientas que escriben en una copia) se abre como lo abre
    /// eleventa.</item>
    /// </list>
    /// Así, lo que se cobró después del corte de eleventa y antes de que la caja nueva lo viera entra al turno siguiente.
    /// <para>
    /// También dice de qué cajero es ese turno (<c>ID_CAJERO</c>): en eleventa cada turno es de un solo cajero (al entrar otro, se
    /// cierra y se abre otro; base del 2026-10-24), así que quien manda puede decir si lo de otro cajero cae en ese turno. El
    /// turno que abre el puente (fuera del piloto) es de <paramref name="cajero"/>: el de quien hizo lo primero, como en eleventa.
    /// </para>
    /// </summary>
    private static async Task<(TurnoDeEleventa Turno, int? Cajero)> TurnoParaAsync(Sql sql, CajaEnEleventa caja, DateTime cuando, TurnoParaEleventa nuevo, int cajero)
    {
        if (caja.TurnoPropio is { } propio)
            return await TurnoPropioAsync(sql, caja, propio, cajero);
        if (caja.SoloTurnoPropio)
            throw new InvalidOperationException(TurnoPropioEnEleventa.FaltaElTurnoDelPuente);
        var turnos = await sql.FilasAsync(
            "SELECT ID, INICIO_EN, TERMINO_EN, ID_CAJERO FROM TURNOS WHERE ID_CAJA = @caja AND (TERMINO_EN IS NULL OR TERMINO_EN > @cuando) ORDER BY ID",
            [("caja", caja.CajaId), ("cuando", cuando)]);
        if (turnos.Count == 0)
        {
            if (caja.AbreTurno)
                return (await AbrirTurnoAsync(sql, caja, nuevo, cajero), cajero);
            // Sin turno: o no la han abierto en eleventa, o ese número de caja no existe allá (y entonces nunca lo habrá).
            throw new InvalidOperationException(await sql.ValorAsync("SELECT FIRST 1 ID FROM CAJAS WHERE ID = @caja", [("caja", caja.CajaId)]) is null
                ? CorteEnElPiloto.LaCajaNoExiste(caja.CajaId)
                : CorteEnElPiloto.AbreLaCajaEnEleventa);
        }
        if (turnos[0][2] is DateTime cortado)
            throw new ChoqueConEleventa(CorteEnElPiloto.YaSeContoEnEleventa(cortado), MotivoPorRevisar.AnotarAMano);
        if (turnos.Count(t => t[2] is DBNull) > 1)
            throw new ChoqueConEleventa(CorteEnElPiloto.DosTurnosAbiertos, MotivoPorRevisar.AnotarAMano);
        return (new TurnoDeEleventa(Convert.ToInt32(turnos[0][0]), (DateTime)turnos[0][1]), turnos[0][3] is DBNull ? null : Convert.ToInt32(turnos[0][3]));
    }

    /// <summary>
    /// El turno de eleventa de lo que manda el POS con turno propio (<see cref="TurnoPropioEnEleventa"/>): el que abrió el puente, sea
    /// cual sea la caja del POS que manda y la hora de lo que manda. Se reconoce por su <c>TURNOS.ID</c> o, si el puente no alcanzó a
    /// anotarlo (se cortó entre escribir allá y anotar aquí), por su <c>INICIO_EN</c>, que se anota antes de escribir.
    /// <list type="bullet">
    /// <item>si la caja tiene abierto ese turno, ahí va, salvo que alguien haya entrado a eleventa en esa caja desde que se abrió
    /// (<see cref="NadieEntroAsync"/>): entonces espera;</item>
    /// <item>si tiene abierto otro (eleventa está abierto en esa caja, o quedó uno viejo), no se escribe nada: espera
    /// (<see cref="TurnoPropioEnEleventa.TurnoAjeno"/>) y entra solo cuando ese turno se cierre;</item>
    /// <item>si no tiene ninguno abierto y el del puente ya está cerrado allá (lo cerraron en eleventa), quien manda lo da por cerrado
    /// y abre otro (<see cref="TurnoPropioCerrado"/>);</item>
    /// <item>si no tiene ninguno y eleventa entró a esa caja hace poco sin que fuera el puente, tampoco se abre: parece la caja de un
    /// eleventa en uso, que al entrar seguiría el turno del puente (<see cref="TurnoPropioEnEleventa.CajaEnUso"/>);</item>
    /// <item>si no, el puente abre el turno, como lo abre eleventa (<see cref="AbrirTurnoAsync"/>). Un turno ajeno ya cerrado no cuenta,
    /// aunque se haya cerrado después de la hora de lo que se manda: lo que esperó a que se cerrara entra entonces.</item>
    /// </list>
    /// </summary>
    private static async Task<(TurnoDeEleventa Turno, int? Cajero)> TurnoPropioAsync(Sql sql, CajaEnEleventa caja, TurnoPropio propio, int cajero)
    {
        var abiertos = await sql.FilasAsync("SELECT ID, INICIO_EN, ID_CAJERO FROM TURNOS WHERE ID_CAJA = @caja AND TERMINO_EN IS NULL ORDER BY ID", [("caja", caja.CajaId)]);
        var suyo = await DelPuenteAsync(sql, caja, propio);
        if (abiertos.FirstOrDefault(t => !suyo(Convert.ToInt32(t[0]), (DateTime)t[1])) is { } ajeno)
            throw new InvalidOperationException(TurnoPropioEnEleventa.TurnoAjeno(caja.CajaId, (DateTime)ajeno[1]));
        if (abiertos is [var abierto, ..])
        {
            await NadieEntroAsync(sql, caja.CajaId, (DateTime)abierto[1]);
            return (new TurnoDeEleventa(Convert.ToInt32(abierto[0]), (DateTime)abierto[1]), abierto[2] is DBNull ? null : Convert.ToInt32(abierto[2]));
        }

        var (desde, hasta) = TurnoPropioEnEleventa.Margen(propio.AbiertoLocal);
        if (await sql.ValorAsync(
                "SELECT FIRST 1 TERMINO_EN FROM TURNOS WHERE ID_CAJA = @caja AND TERMINO_EN IS NOT NULL AND (ID = @id OR INICIO_EN BETWEEN @desde AND @hasta) ORDER BY ID DESC",
                [("caja", caja.CajaId), ("id", propio.TurnoId ?? -1), ("desde", desde), ("hasta", hasta)]) is DateTime cerrado)
            throw new TurnoPropioCerrado(cerrado);

        if (await sql.FilaAsync("SELECT ID, ULTIMO_INGRESO FROM CAJAS WHERE ID = @caja", [("caja", caja.CajaId)]) is not { } deLaCaja)
            throw new InvalidOperationException(CorteEnElPiloto.LaCajaNoExiste(caja.CajaId));
        if (deLaCaja[1] is DateTime ingreso && ingreso > propio.AbiertoLocal.AddDays(-TurnoPropioEnEleventa.DiasSinUso))
        {
            // El último turno de la caja lo abrió el puente (al abrirlo deja esa misma hora en ULTIMO_INGRESO; eleventa entra antes de
            // abrir el suyo) y nadie ha entrado a eleventa ahí desde entonces: la caja sigue siendo solo del POS.
            var ultimo = await sql.ValorAsync("SELECT FIRST 1 INICIO_EN FROM TURNOS WHERE ID_CAJA = @caja ORDER BY ID DESC", [("caja", caja.CajaId)]);
            if (ultimo is not DateTime inicio || !TurnoPropioEnEleventa.EsElMismo(inicio, ingreso))
                throw new InvalidOperationException(TurnoPropioEnEleventa.CajaEnUso(caja.CajaId, ingreso));
        }
        return (await AbrirTurnoAsync(sql, caja, new TurnoParaEleventa(propio.AbiertoLocal, propio.DineroInicial), cajero), cajero);
    }

    /// <summary>
    /// Si un turno abierto de la caja del POS en eleventa es el del puente: el que está anotado en la base del POS (<see cref="TurnoPropio.Es"/>),
    /// o uno que abrió el puente y que la base del POS ya no recuerda. Ese se reconoce porque al abrirlo el puente deja en la caja su misma hora
    /// de inicio (<c>CAJAS.ULTIMO_INGRESO</c>; eleventa entra antes de abrir el suyo) y la IP de esta PC (<c>CAJAS.ULTIMA_IP</c>), y nadie ha
    /// entrado a eleventa ahí desde entonces. Pasa al restaurar un respaldo del POS de antes de ese turno (el del corte Z de la noche anterior):
    /// sin esto, el puente tomaba su propio turno por ajeno y lo del día esperaba hasta cerrarlo a mano (auditoría 2, A11-51). Quien manda lo
    /// adopta: anota su número y su hora. Sin la IP de esta PC no se adopta nada.
    /// </summary>
    private static async Task<Func<int, DateTime, bool>> DelPuenteAsync(Sql sql, CajaEnEleventa caja, TurnoPropio propio)
    {
        var fila = caja.Ip is null ? null : await sql.FilaAsync("SELECT ULTIMO_INGRESO, ULTIMA_IP FROM CAJAS WHERE ID = @caja", [("caja", caja.CajaId)]);
        var ingreso = fila?[0] as DateTime?;
        var deEstaPc = fila?[1] is string ip && string.Equals(ip.Trim(), caja.Ip, StringComparison.OrdinalIgnoreCase);
        return (id, inicio) => propio.Es(id, inicio) || deEstaPc && ingreso is { } i && TurnoPropioEnEleventa.EsElMismo(inicio, i);
    }

    /// <summary>
    /// Con el turno del puente abierto, que nadie haya entrado a eleventa en esa caja: cada entrada a eleventa cambia
    /// <c>CAJAS.ULTIMO_INGRESO</c> aunque el turno siga abierto (visto en la matriz el 2026-11-28, caja 2), y el puente deja ahí la
    /// hora de inicio de su turno al abrirlo. Si es posterior, un eleventa entró a la caja del POS: seguiría ese turno y volvería a
    /// pisar sus acumulados con lo que trae en memoria. No se escribe nada: espera (<see cref="TurnoPropioEnEleventa.EleventaEntro"/>).
    /// </summary>
    private static async Task NadieEntroAsync(Sql sql, int caja, DateTime inicioDelTurno)
    {
        if (await sql.ValorAsync("SELECT ULTIMO_INGRESO FROM CAJAS WHERE ID = @caja", [("caja", caja)]) is DateTime ingreso
            && ingreso > inicioDelTurno && !TurnoPropioEnEleventa.EsElMismo(inicioDelTurno, ingreso))
            throw new InvalidOperationException(TurnoPropioEnEleventa.EleventaEntro(caja, ingreso));
    }

    /// <summary>
    /// Sin turno abierto para la caja (y fuera del piloto), se abre como lo abre eleventa: la hora en <c>CAJAS</c>, el
    /// renglón del día, el turno en ceros y su primer ticket abierto, que eleventa siempre tiene mientras hay turno. De
    /// <paramref name="cajero"/>: en eleventa lo abre quien entra a la caja.
    /// </summary>
    private static async Task<TurnoDeEleventa> AbrirTurnoAsync(Sql sql, CajaEnEleventa caja, TurnoParaEleventa nuevo, int cajero)
    {
        var inicio = new DateTime(nuevo.AbiertoLocal.Ticks - nuevo.AbiertoLocal.Ticks % 10000);
        await sql.EjecutarAsync(caja.Ip is null
                ? "UPDATE CAJAS SET ULTIMO_INGRESO = @ahora WHERE ID = @caja"
                : "UPDATE CAJAS SET ULTIMO_INGRESO = @ahora, ULTIMA_IP = @ip WHERE ID = @caja",
            [("ahora", inicio), ("caja", caja.CajaId), ("ip", caja.Ip)]);
        var dia = await DiaAsync(sql, caja.CajaId, inicio.Date);
        var turno = await sql.NuevoIdAsync("GEN_TURNOS_ID");
        await sql.EjecutarAsync($"""
            INSERT INTO TURNOS (ID, ID_CAJA, ID_OPERACION_INICIO, ID_CAJERO, INICIO_EN, DINERO_INICIAL, SOSPECHOSO, {string.Join(", ", ColumnasTurno)})
            VALUES (@id, @caja, @dia, @cajero, @inicio, @dinero, 'F', {string.Join(", ", ColumnasTurno.Select(_ => "0"))})
            """,
            [("id", turno), ("caja", caja.CajaId), ("dia", dia), ("cajero", cajero), ("inicio", inicio), ("dinero", nuevo.DineroInicial)]);
        await sql.EjecutarAsync("""
            INSERT INTO VENTATICKETS (CAJA_ID, CAJERO_ID, NOMBRE, CREADO_EN, OPERACION_ID, TURNO_ID)
            VALUES (@caja, @cajero, 'Ticket 1', @inicio, -1, @turno)
            """,
            [("caja", caja.CajaId), ("cajero", cajero), ("inicio", inicio), ("turno", turno)]);
        return new TurnoDeEleventa(turno, inicio);
    }

    /// <summary>
    /// El turno abierto de la caja (la base no deja dos: <c>UNQ_TURNO_ABIERTO_CAJA</c>); si una base no lo trajera, el más
    /// reciente. Solo para cerrarlo fuera del piloto.
    /// </summary>
    private static async Task<int?> TurnoDeLaCajaAsync(Sql sql, int caja) =>
        await sql.ValorAsync("SELECT FIRST 1 ID FROM TURNOS WHERE ID_CAJA = @caja AND TERMINO_EN IS NULL ORDER BY ID DESC", [("caja", caja)]) is { } id
            ? Convert.ToInt32(id)
            : null;

    /// <summary>El renglón del día y la caja en <c>CORTE_OPERACIONES</c>: lo vendido se suma al día en que se cobró.</summary>
    private static async Task<int> DiaAsync(Sql sql, int caja, DateTime dia)
    {
        if (await sql.ValorAsync("SELECT ID FROM CORTE_OPERACIONES WHERE DIA = @dia AND ID_CAJA = @caja", [("dia", dia), ("caja", caja)]) is { } id)
            return Convert.ToInt32(id);

        var nuevo = await sql.NuevoIdAsync("GEN_CORTE_OPERACIONES_ID");
        await sql.EjecutarAsync($"""
            INSERT INTO CORTE_OPERACIONES (ID, DIA, ID_CAJA, {string.Join(", ", ColumnasDia)})
            VALUES (@id, @dia, @caja, {string.Join(", ", ColumnasDia.Select(_ => "0"))})
            """,
            [("id", nuevo), ("dia", dia), ("caja", caja)]);
        return nuevo;
    }

    /// <param name="ConMayoreo">Se cobró con el mayoreo: <c>USA_MAYOREO</c>, como el F11 de eleventa.</param>
    /// <param name="AhorroMayoreo">Lo que se ahorró con el mayoreo, para el <c>TOTAL_AHORRADO</c> del ticket.</param>
    /// <param name="Descuento">Lo que se rebajó abajo de su precio (<see cref="ArticuloParaEleventa.Descuento"/>).</param>
    /// <param name="Redondeo">El redondeo del efectivo que va en su importe (<see cref="ArticuloParaEleventa.Redondeo"/>).</param>
    /// <param name="UsaInventario">Su producto de eleventa lleva inventario (<see cref="NoUsaInventario"/>), leído al escribir.</param>
    private sealed record Articulo(
        int? ProductoId, string? Codigo, string Nombre, int DepartamentoId, decimal Cantidad, decimal Importe, decimal Costo, bool AGranel,
        bool ConMayoreo = false, decimal AhorroMayoreo = 0, decimal Descuento = 0, decimal Redondeo = 0, bool UsaInventario = true)
    {
        public decimal Precio => Importe / Cantidad;

        /// <summary>
        /// <c>PORCENTAJE_DESCUENTO</c>, como lo deja eleventa: cuánto bajó el precio contra el de antes del descuento (el de menudeo
        /// o, con F11, el de mayoreo), en por ciento con cuatro decimales (12 es el 12 %); cero sin descuento. Sin el redondeo del
        /// efectivo, que no es descuento.
        /// </summary>
        public decimal PorcentajeDescuento => Descuento > 0 && Importe - Redondeo + Descuento > 0
            ? Math.Round(Descuento / (Importe - Redondeo + Descuento) * 100, 4, MidpointRounding.AwayFromZero)
            : 0;
        public decimal GananciaPorPieza => Precio - Costo;
        /// <summary>A diezmilésimas, como los acumulados del corte (NUMERIC(18,4)), que si no la truncan.</summary>
        public decimal Ganancia => Math.Round(Importe - Cantidad * Costo, 4, MidpointRounding.AwayFromZero);

        /// <summary>Lo que eleventa cuenta como artículos del ticket: las piezas, y uno por lo vendido a granel.</summary>
        public int Piezas => AGranel || !ReglasEleventa.EsEntero((double)Cantidad) ? 1 : (int)Math.Round(Cantidad);
    }

    /// <summary>
    /// Lo que eleventa necesita de cada producto lo toma de eleventa mismo (su código, nombre, departamento y costo de
    /// hoy). Eleventa no repite un producto en el ticket: si la caja nueva lo tiene en dos líneas, se juntan. Lo que
    /// eleventa no tiene (o ya borró) va como artículo común, sin costo ni inventario, como lo hace eleventa.
    /// </summary>
    private static async Task<List<Articulo>> ArmarAsync(Sql sql, IReadOnlyList<ArticuloParaEleventa> articulos)
    {
        int? comunes = null, sinDepartamento = null;
        var armados = new List<Articulo>();
        // Lo que va por su código (las impresiones, 2026-10-25): su producto de eleventa, si lo tiene; si no, va como común.
        var porCodigo = new Dictionary<string, int?>(StringComparer.OrdinalIgnoreCase);
        foreach (var codigo in articulos.Where(a => a.ProductoId is null && !string.IsNullOrWhiteSpace(a.Codigo)).Select(a => a.Codigo!.Trim()).Distinct(StringComparer.OrdinalIgnoreCase))
            porCodigo[codigo] = await sql.ValorAsync("SELECT FIRST 1 ID FROM PRODUCTOS WHERE CODIGO = @codigo AND ELIMINADO_EN IS NULL ORDER BY ID",
                [("codigo", codigo)]) is { } id ? Convert.ToInt32(id) : null;
        articulos = articulos.Select(a => a.ProductoId is null && !string.IsNullOrWhiteSpace(a.Codigo) && porCodigo[a.Codigo.Trim()] is { } encontrado
            ? a with { ProductoId = encontrado }
            : a).ToList();
        // Los comunes no se juntan entre sí: cada uno es su propia línea.
        foreach (var grupo in articulos.Select((a, i) => (Articulo: a, Llave: a.ProductoId ?? -1 - i)).GroupBy(x => x.Llave, x => x.Articulo))
        {
            var (cantidad, importe) = (grupo.Sum(a => a.Cantidad), grupo.Sum(a => a.Importe));
            // El renglón de eleventa es uno por producto: va con el F11 si alguna de sus líneas de aquí llevó mayoreo.
            var (conMayoreo, ahorro, descuento, redondeo) =
                (grupo.Any(a => a.ConMayoreo), grupo.Sum(a => a.AhorroMayoreo), grupo.Sum(a => a.Descuento), grupo.Sum(a => a.Redondeo));
            if (cantidad <= 0)
                throw new ArgumentException($"«{grupo.First().Nombre}» no tiene cantidad.", nameof(articulos));

            var producto = grupo.First().ProductoId is { } id
                ? await sql.FilaAsync("SELECT CODIGO, DESCRIPCION, DEPT, PCOSTO, TVENTA, USA_INVENTARIO FROM PRODUCTOS WHERE ID = @id AND ELIMINADO_EN IS NULL", [("id", id)])
                : null;
            if (producto is not null)
            {
                var codigo = ((string)producto[0]).Trim();
                // Un código más largo de lo que eleventa guarda en sus ventas no se escribe recortado: sería otro producto. Queda por
                // revisar, para anotarla a mano, y la bandeja sigue (Firebird la rechazaría a medias y se quedaría ahí).
                if (codigo.Length > LargoDelCodigo)
                    throw new ChoqueConEleventa($"El código «{codigo}» de «{grupo.First().Nombre}» tiene más de {LargoDelCodigo} letras: eleventa no lo "
                        + "guarda en sus ventas. Anótala a mano en eleventa.", MotivoPorRevisar.AnotarAMano);
                armados.Add(new Articulo((int)grupo.First().ProductoId!, codigo,
                    // Sin descripción o sin departamento allá, el nombre de aquí y el «- Sin Departamento -» de eleventa. La línea de
                    // impresiones lleva el suyo (qué trabajos son), con el de eleventa si se junta con lo que se vendió a mano.
                    NombreDelRenglon(grupo.ToList(), producto[1] is string descripcion && descripcion.Trim().Length > 0 ? descripcion.Trim() : grupo.First().Nombre),
                    producto[2] is DBNull ? sinDepartamento ??= await SinDepartamentoAsync(sql) : Convert.ToInt32(producto[2]), cantidad, importe,
                    // PCOSTO es FLOAT: leído como tal da 3.6984 y no 3.69840002059937.
                    (decimal)Convert.ToSingle(producto[3] is DBNull ? 0 : producto[3]), producto[4] is string tv && tv.Trim() == "D", conMayoreo, ahorro,
                    descuento, redondeo, UsaInventario: !NoUsaInventario(producto[5])));
                continue;
            }

            comunes ??= await ComunesAsync(sql);
            armados.Add(new Articulo(null, null, grupo.First().Nombre, comunes.Value, cantidad, importe, 0, AGranel: false));
        }
        return armados;
    }

    /// <summary>
    /// El nombre del renglón de un producto de eleventa: el suyo, salvo lo que lleva el propio (la línea de impresiones, con qué trabajos
    /// son). Si se junta con lo mismo vendido a mano, van los dos: «Impresión #1234 + Impresiones». Hasta 255, lo que guarda eleventa.
    /// </summary>
    private static string NombreDelRenglon(IReadOnlyList<ArticuloParaEleventa> grupo, string deEleventa)
    {
        var propios = grupo.Where(a => a.NombrePropio && !string.IsNullOrWhiteSpace(a.Nombre)).Select(a => a.Nombre.Trim()).Distinct().ToList();
        if (propios.Count == 0)
            return deEleventa;
        if (grupo.Any(a => !a.NombrePropio))
            propios.Add(deEleventa);
        return Recortar(string.Join(" + ", propios), 255);
    }

    /// <summary>El departamento de los artículos comunes de eleventa.</summary>
    private static async Task<int> ComunesAsync(Sql sql) =>
        Convert.ToInt32(await sql.ValorAsync("SELECT FIRST 1 ID FROM DEPARTAMENTOS WHERE NOMBRE = @nombre ORDER BY ID", [("nombre", DepartamentoComunes)])
            ?? throw new InvalidOperationException($"En eleventa no está el departamento «{DepartamentoComunes}»."));

    /// <summary>El departamento de lo que no tiene: el «- Sin Departamento -» de eleventa o, si no lo tiene, el de los comunes.</summary>
    private static async Task<int> SinDepartamentoAsync(Sql sql)
    {
        foreach (var fila in await sql.FilasAsync("SELECT ID, NOMBRE FROM DEPARTAMENTOS ORDER BY ID", []))
        {
            if (fila[1] is string nombre && ReglasEleventa.EsSinDepartamento(nombre))
                return Convert.ToInt32(fila[0]);
        }
        return await ComunesAsync(sql);
    }

    /// <summary>
    /// El producto no lleva inventario en eleventa (<c>USA_INVENTARIO</c>; auditoría 2, A11-01): solo «f», sin espacios y sin importar
    /// mayúsculas. Vacío o cualquier otra cosa cuenta como que sí lo lleva, como antes: un valor raro no deja de restar sin que nadie lo
    /// vea. Se lee al escribir, en la misma transacción: si el dueño lo cambia mientras la venta espera en la bandeja, vale lo de ese
    /// momento, como si eleventa lo vendiera entonces. Con «f», eleventa no le deja existencia ni kardex al darlo de alta
    /// (docs/migracion-eleventa.md, «Cómo da de alta, edita y elimina eleventa un producto»), y el puente tampoco se los escribe al
    /// vender, devolver ni cancelar; su conteo queda por revisar.
    /// </summary>
    public static bool NoUsaInventario(object? valor) => valor is string texto && texto.Trim().Equals("f", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// La salida de inventario: un renglón en el kardex («Venta #folio», a nombre de quien la cobró, como el ticket) y la
    /// existencia que baja.
    /// </summary>
    private static async Task SacarDeInventarioAsync(Sql sql, Articulo a, int folio, int ticket, DateTime cobrada, CajaEnEleventa caja, int cajero)
    {
        var antes = await sql.ValorAsync("SELECT CANTIDAD_ACTUAL FROM INVENTARIO_BALANCES WHERE PRODUCTO_ID = @p", [("p", a.ProductoId)]);
        if (antes is null)
            await sql.EjecutarAsync("INSERT INTO INVENTARIO_BALANCES (PRODUCTO_ID, CANTIDAD_ACTUAL, ALMACEN_ID) VALUES (@p, @c, 1)",
                [("p", a.ProductoId), ("c", -(double)a.Cantidad)]);
        else
            await sql.EjecutarAsync("UPDATE INVENTARIO_BALANCES SET CANTIDAD_ACTUAL = CANTIDAD_ACTUAL - @c WHERE PRODUCTO_ID = @p",
                [("p", a.ProductoId), ("c", (double)a.Cantidad)]);

        await sql.EjecutarAsync("""
            INSERT INTO INVENTARIO_HISTORIAL (PRODUCTO_ID, CUANDO_FUE, CANTIDAD_ANTERIOR, CANTIDAD, DESCRIPCION, COSTO_UNITARIO, COSTO_DESPUES,
                VENTA_ID, CAJA_ID, VENTA_POR_KIT, USUARIO_ID, ALMACEN_ID)
            VALUES (@p, @cuando, @antes, @cantidad, @descripcion, @costo, @costo, @ticket, @caja, 'f', @cajero, 1)
            """,
            [("p", a.ProductoId), ("cuando", cobrada), ("antes", antes is DBNull or null ? 0 : Convert.ToDouble(antes)), ("cantidad", (double)a.Cantidad),
             ("descripcion", $"Venta #{folio}"), ("costo", (double)a.Costo), ("ticket", ticket), ("caja", caja.CajaId), ("cajero", cajero)]);
    }

    /// <summary>Eleventa suma cada venta al turno y al día en cuanto se cobra, no al cerrar.</summary>
    private static Task SumarAsync(Sql sql, string tabla, string donde, int id, decimal total, decimal ganancia) =>
        sql.EjecutarAsync($"""
            UPDATE {tabla} SET ACUMULADO_VENTAS = ACUMULADO_VENTAS + @total, ACUMULADO_GANANCIA = ACUMULADO_GANANCIA + @ganancia,
                VENTAS_EFECTIVO = VENTAS_EFECTIVO + @total, NUMERO_VENTAS = NUMERO_VENTAS + 1
            WHERE {donde}
            """,
            [("id", id), ("total", total), ("ganancia", ganancia)]);

    /// <summary>Lo de cada departamento, por turno y por día; el renglón se crea con la primera venta de ese departamento.</summary>
    private static async Task SumarPorDepartamentoAsync(Sql sql, string tabla, string columna, int id, int depto, decimal ventas, decimal ganancias)
    {
        var cambiados = await sql.EjecutarAsync($"""
            UPDATE {tabla} SET ACUMULADO_VENTAS = ACUMULADO_VENTAS + @ventas, ACUMULADO_GANANCIAS = ACUMULADO_GANANCIAS + @ganancias
            WHERE {columna} = @id AND ID_DEPARTAMENTO = @depto
            """,
            [("id", id), ("depto", depto), ("ventas", (double)ventas), ("ganancias", ganancias)]);
        if (cambiados == 0)
            await sql.EjecutarAsync($"INSERT INTO {tabla} (ID_DEPARTAMENTO, ACUMULADO_VENTAS, {columna}, ACUMULADO_GANANCIAS) VALUES (@depto, @ventas, @id, @ganancias)",
                [("id", id), ("depto", depto), ("ventas", (double)ventas), ("ganancias", ganancias)]);
    }

    private static string Recortar(string texto, int largo) => texto.Length <= largo ? texto : texto[..largo];

    /// <summary>Los acumulados que eleventa deja en cero al abrir un turno (los de tarjeta, vales, crédito y devoluciones no se usan en la tienda).</summary>
    private static readonly string[] ColumnasTurno =
    [
        "ACUMULADO_VENTAS", "ACUMULADO_ENTRADAS", "ACUMULADO_SALIDAS", "ACUMULADO_GANANCIA", "VENTAS_EFECTIVO", "VENTAS_TARJETA",
        "VENTAS_VALES", "VENTAS_CREDITO", "EFECTIVO_AL_CIERRE", "ABONOS_EFECTIVO", "DEVOLUCIONES_VENTAS_EFECTIVO",
        "DEVOLUCIONES_VENTAS_CREDITO", "DEVOLUCIONES_ABONOS_EFECTIVO", "NUMERO_VENTAS", "DEVOLUCIONES_VENTAS_VALES", "ABONOS_TARJETA",
        "ABONOS_VALES", "COMISIONES_TARJETA", "DEVOLUCIONES_VENTAS_TARJETA", "VENTAS_TRANSFERENCIA", "ABONOS_TRANSFERENCIA",
        "VENTAS_CHEQUE", "ABONOS_CHEQUE", "DEVOLUCIONES_VENTAS_TRANS", "DEVOLUCIONES_VENTAS_CHEQUE",
    ];

    /// <summary>Los del día y la caja: los mismos, menos el efectivo al cierre.</summary>
    private static readonly string[] ColumnasDia = [.. ColumnasTurno.Where(c => c != "EFECTIVO_AL_CIERRE")];

    /// <summary>
    /// Antes de escribir, en la misma transacción: si eleventa ya no tiene lo último que escribió el puente (se restauró un
    /// respaldo), no se escribe nada (<see cref="EleventaRestaurada"/>).
    /// </summary>
    /// <summary>Justo antes de confirmar: si quien la manda ya no la espera, se deshace (<see cref="CajaEnEleventa.SigueEsperando"/>).</summary>
    private static void SigueEsperando(CajaEnEleventa caja)
    {
        if (caja.SigueEsperando?.Invoke() == false)
            throw new EscrituraDejada();
    }

    private static async Task RevisarHuellaAsync(FbConnection c, FbTransaction tx, CajaEnEleventa caja, CancellationToken ct)
    {
        // La versión de la base, antes que nada: en una que no se probó, ni la huella se sabe leer.
        if (caja.Versiones is { } versiones && await VersionDeEleventa.LeerAsync(c, tx, ct) is var version && (version is null || !versiones.Contains(version.Value)))
            throw new EleventaDeOtraVersion(version, versiones);
        if (caja.Huella is { } huella && await RestauracionDeEleventa.RevisarAsync(c, tx, huella, ct) is { } restauracion)
            throw new EleventaRestaurada(restauracion);
    }

    /// <summary>
    /// Las instrucciones de una transacción. Cada una se prepara una sola vez: con Firebird 2.0 (protocolo 10), preparar y soltar son
    /// de 4 a 5 viajes por la red, y cada renglón de la venta repite las mismas (auditoría, 2026-11-04).
    /// </summary>
    private sealed class Sql(FbConnection c, FbTransaction tx, CancellationToken ct) : IAsyncDisposable
    {
        private readonly Dictionary<string, FbCommand> _preparadas = [];

        public async Task<int> EjecutarAsync(string texto, (string Nombre, object? Valor)[]? parametros = null)
        {
            return await Comando(texto, parametros).ExecuteNonQueryAsync(ct);
        }

        public async Task<object?> ValorAsync(string texto, (string Nombre, object? Valor)[]? parametros = null)
        {
            return await Comando(texto, parametros).ExecuteScalarAsync(ct) is { } valor and not DBNull ? valor : null;
        }

        public async Task<object[]?> FilaAsync(string texto, (string Nombre, object? Valor)[] parametros)
        {
            await using var lector = await Comando(texto, parametros).ExecuteReaderAsync(ct);
            if (!await lector.ReadAsync(ct))
                return null;
            var fila = new object[lector.FieldCount];
            lector.GetValues(fila);
            return fila;
        }

        public async Task<List<object[]>> FilasAsync(string texto, (string Nombre, object? Valor)[] parametros)
        {
            await using var lector = await Comando(texto, parametros).ExecuteReaderAsync(ct);
            var filas = new List<object[]>();
            while (await lector.ReadAsync(ct))
            {
                var fila = new object[lector.FieldCount];
                lector.GetValues(fila);
                filas.Add(fila);
            }
            return filas;
        }

        /// <summary>El ID se toma del contador antes de insertar, como lo haría el trigger: así se sabe sin RETURNING.</summary>
        public async Task<int> NuevoIdAsync(string contador) =>
            Convert.ToInt32(await ValorAsync($"SELECT GEN_ID({contador}, 1) FROM RDB$DATABASE"));

        private FbCommand Comando(string texto, (string Nombre, object? Valor)[]? parametros)
        {
            if (_preparadas.TryGetValue(texto, out var preparada))
            {
                foreach (var (nombre, valor) in parametros ?? [])
                {
                    if (preparada.Parameters.Contains(nombre))
                        preparada.Parameters[nombre].Value = valor ?? DBNull.Value;
                }
                return preparada;
            }
            var comando = new FbCommand(texto, c, tx);
            foreach (var (nombre, valor) in parametros ?? [])
            {
                if (Regex.IsMatch(texto, $@"@{nombre}\b"))
                    comando.Parameters.AddWithValue(nombre, valor ?? DBNull.Value);
            }
            _preparadas[texto] = comando;
            return comando;
        }

        public async ValueTask DisposeAsync()
        {
            foreach (var comando in _preparadas.Values)
                await comando.DisposeAsync();
        }
    }
}
