using PapeleriaPos.Eleventa;
using PapeleriaPos.Nucleo.Ventas;

namespace PapeleriaPos.Pruebas.Eleventa;

/// <summary>
/// El turno propio del POS en eleventa (decisión del dueño, 2026-11-28; docs/migracion-eleventa.md, «El turno propio»): eleventa
/// escribe los acumulados de su turno como valores absolutos, así que el POS ya no comparte turno con un eleventa abierto. Con
/// <see cref="CajaEnEleventa.TurnoPropio"/> el puente abre y cierra un turno para todo el POS en una caja de eleventa que nadie más
/// usa, y solo escribe en el turno que él abrió: con un turno ajeno abierto en esa caja no escribe nada. Lo que el puente anota en la
/// base del POS y el servicio completo, en TurnoPropioTests. Corren contra un Firebird de prueba local.
/// </summary>
public class TurnoPropioEnEleventaTests
{
    private const int CajaPropia = 4;

    private static readonly DateTime Abierto = new(2026, 3, 9, 8, 0, 0);

    /// <summary>El turno del puente, como lo anota el servicio antes de abrirlo: su hora de inicio y el fondo; todavía sin número.</summary>
    private static readonly TurnoPropio DelPuente = new(Abierto, DineroInicial: 500);

    /// <summary>El POS con turno propio: la caja 4 de eleventa («Mostrador B»), que ningún eleventa tiene abierta.</summary>
    private static readonly CajaEnEleventa Propia = new(CajaPropia, CajeroId: 7, Ip: "10.0.0.20") { TurnoPropio = DelPuente, SoloTurnoPropio = true };

    /// <summary>El turno de la caja del POS que manda (cada caja tiene el suyo): con turno propio no decide a qué turno de eleventa va.</summary>
    private static readonly TurnoParaEleventa Turno = new(new DateTime(2026, 3, 9, 7, 55, 0), DineroInicial: 500);

    /// <summary>El corte Z de un turno del POS: de Luis, abierto a las 7:55.</summary>
    private static CorteDelPos Corte(bool cierra) => new(cierra, "Luis Pérez", new DateTime(2026, 3, 9, 7, 55, 0));
    private static readonly ArticuloParaEleventa Cuaderno = new(10, "Cuaderno", 1, 30);

    /// <summary>
    /// La principal con su eleventa abierto (su turno, de hoy, con una venta suya de $100) y la caja 4, sin uso: la última vez que
    /// alguien entró a ella fue hace meses.
    /// </summary>
    private static async Task<(EleventaDePrueba Eleventa, int TurnoDeLaPrincipal)> TiendaAsync()
    {
        var e = await EleventaDePrueba.CrearAsync();
        await e.EjecutarAsync("INSERT INTO CAJAS (ID, NOMBRE, ULTIMA_IP) VALUES (1, 'Principal', '10.0.0.10')");
        await e.EjecutarAsync("INSERT INTO CAJAS (ID, NOMBRE, ULTIMA_IP, ULTIMO_INGRESO) VALUES (4, 'Mostrador B', '10.0.0.19', @ingreso)",
            ("ingreso", new DateTime(2025, 6, 11, 6, 41, 52)));
        await e.EjecutarAsync("INSERT INTO USUARIOS (ID, NOMBRE_COMPLETO, USUARIO) VALUES (7, 'Ana Ruiz', 'cajera2')");
        await e.EjecutarAsync("INSERT INTO DEPARTAMENTOS (ID, NOMBRE) VALUES (5, 'Papelería')");
        await e.EjecutarAsync("INSERT INTO DEPARTAMENTOS (ID, NOMBRE) VALUES (9, @nombre)", ("nombre", EnvioEleventa.DepartamentoComunes));
        await e.ProductoAsync(10, "CUAD-PRO", "Cuaderno profesional", depto: 5, costo: 18, precio: 30, existencia: 12);
        var principal = await e.AbrirCajaAsync(1, 7, new DateTime(2026, 3, 9, 7, 30, 0), fondo: 300);
        await EleventaEscribeAsync(e, principal, vendido: 100, ventas: 1);
        return (e, principal);
    }

    /// <summary>Como escribe eleventa sus acumulados: valores absolutos, desde su memoria, en su turno y en el día de su caja.</summary>
    private static async Task EleventaEscribeAsync(EleventaDePrueba e, int turno, decimal vendido, int ventas)
    {
        await e.EjecutarAsync("UPDATE TURNOS SET ACUMULADO_VENTAS = @v, VENTAS_EFECTIVO = @v, ACUMULADO_GANANCIA = @g, NUMERO_VENTAS = @n WHERE ID = @id",
            ("v", vendido), ("g", vendido / 2), ("n", ventas), ("id", turno));
        await e.EjecutarAsync("""
            UPDATE CORTE_OPERACIONES SET ACUMULADO_VENTAS = @v, VENTAS_EFECTIVO = @v, ACUMULADO_GANANCIA = @g, NUMERO_VENTAS = @n
            WHERE ID = (SELECT ID_OPERACION_INICIO FROM TURNOS WHERE ID = @id)
            """, ("v", vendido), ("g", vendido / 2), ("n", ventas), ("id", turno));
    }

    private static VentaParaEleventa Venta(DateTime cobrada, TurnoParaEleventa? turno = null) =>
        new(cobrada.AddMinutes(-1), cobrada, PagoCon: 100, turno ?? Turno, [Cuaderno]);

    private static async Task<int> EnteroAsync(EleventaDePrueba e, string sql, params (string, object?)[] parametros) =>
        Convert.ToInt32(await e.ValorAsync(sql, parametros));

    private static async Task<decimal> DineroAsync(EleventaDePrueba e, string sql, params (string, object?)[] parametros) =>
        Convert.ToDecimal(await e.ValorAsync(sql, parametros));

    /// <summary>Vendido, en efectivo y número de ventas de un turno.</summary>
    private static async Task<(decimal Vendido, decimal Efectivo, int Ventas)> AcumuladosAsync(EleventaDePrueba e, int turno)
    {
        var fila = (await e.FilasAsync("SELECT ACUMULADO_VENTAS, VENTAS_EFECTIVO, NUMERO_VENTAS FROM TURNOS WHERE ID = @id", ("id", turno))).Single();
        return (Convert.ToDecimal(fila["ACUMULADO_VENTAS"]), Convert.ToDecimal(fila["VENTAS_EFECTIVO"]), Convert.ToInt32(fila["NUMERO_VENTAS"]));
    }

    [FactConFirebird]
    public async Task La_primera_venta_abre_el_turno_en_su_caja_como_lo_abre_eleventa_y_no_toca_el_de_la_principal()
    {
        var (e, principal) = await TiendaAsync();
        await using var _ = e;

        var r = await EnvioEleventa.MandarAsync(e.Conexion, Propia, Venta(new DateTime(2026, 3, 9, 10, 0, 0)));

        // Su turno: en su caja, con la hora en que se abrió aquí, su fondo y su cajero; su primer ticket abierto; el día de su caja.
        var turno = (await e.FilasAsync("SELECT * FROM TURNOS WHERE ID = @id", ("id", r.Turno!.Id))).Single();
        Assert.NotEqual(principal, r.Turno.Id);
        Assert.Equal((CajaPropia, 7, Abierto, 500m, "F"), (Convert.ToInt32(turno["ID_CAJA"]), Convert.ToInt32(turno["ID_CAJERO"]), (DateTime)turno["INICIO_EN"]!,
            Convert.ToDecimal(turno["DINERO_INICIAL"]), ((string)turno["SOSPECHOSO"]!).Trim()));
        Assert.Null(turno["TERMINO_EN"]);
        Assert.Equal((30m, 30m, 1), await AcumuladosAsync(e, r.Turno.Id));
        Assert.Equal(1, await EnteroAsync(e, "SELECT COUNT(*) FROM VENTATICKETS WHERE TURNO_ID = @t AND ESTA_ABIERTO = 't' AND NOMBRE = 'Ticket 1' AND OPERACION_ID = -1",
            ("t", r.Turno.Id)));
        Assert.Equal(CajaPropia, await EnteroAsync(e, "SELECT ID_CAJA FROM CORTE_OPERACIONES WHERE ID = @id", ("id", turno["ID_OPERACION_INICIO"])));
        Assert.Equal(Abierto, await e.ValorAsync("SELECT ULTIMO_INGRESO FROM CAJAS WHERE ID = 4"));
        Assert.Equal((CajaPropia, r.Turno.Id), (await EnteroAsync(e, "SELECT CAJA_ID FROM VENTATICKETS WHERE ID = @id", ("id", r.TicketId)),
            await EnteroAsync(e, "SELECT TURNO_ID FROM VENTATICKETS WHERE ID = @id", ("id", r.TicketId))));
        // El turno y el día de la principal, como los dejó eleventa.
        Assert.Equal((100m, 100m, 1), await AcumuladosAsync(e, principal));
        Assert.Equal(100m, await DineroAsync(e, "SELECT ACUMULADO_VENTAS FROM CORTE_OPERACIONES WHERE ID_CAJA = 1"));
        Assert.Equal(1, await EnteroAsync(e, "SELECT COUNT(*) FROM TURNOS WHERE ID_CAJA = 1"));
    }

    [FactConFirebird]
    public async Task Lo_que_eleventa_escribe_en_su_turno_no_borra_lo_de_la_caja_nueva_ni_al_reves()
    {
        var (e, principal) = await TiendaAsync();
        await using var _ = e;
        var primera = await EnvioEleventa.MandarAsync(e.Conexion, Propia, Venta(new DateTime(2026, 3, 9, 10, 0, 0)));

        // Eleventa cobra en la principal y escribe sus acumulados desde su memoria (valores absolutos): lo que borraba lo del puente
        // cuando compartían turno.
        await EleventaEscribeAsync(e, principal, vendido: 250, ventas: 3);
        Assert.Equal((30m, 30m, 1), await AcumuladosAsync(e, primera.Turno!.Id));
        Assert.Equal(30m, await DineroAsync(e, "SELECT ACUMULADO_VENTAS FROM CORTE_OPERACIONES WHERE ID_CAJA = 4"));

        // Y la caja nueva vuelve a cobrar: suma en lo suyo y no toca lo de eleventa.
        var segunda = await EnvioEleventa.MandarAsync(e.Conexion, Propia, Venta(new DateTime(2026, 3, 9, 11, 0, 0)));
        await EleventaEscribeAsync(e, principal, vendido: 400, ventas: 4);

        Assert.Equal(primera.Turno.Id, segunda.Turno!.Id);
        Assert.Equal((60m, 60m, 2), await AcumuladosAsync(e, primera.Turno.Id));
        Assert.Equal(60m, await DineroAsync(e, "SELECT ACUMULADO_VENTAS FROM CORTE_OPERACIONES WHERE ID_CAJA = 4"));
        Assert.Equal((400m, 400m, 4), await AcumuladosAsync(e, principal));
        Assert.Equal(400m, await DineroAsync(e, "SELECT ACUMULADO_VENTAS FROM CORTE_OPERACIONES WHERE ID_CAJA = 1"));
        Assert.Equal(60m, await DineroAsync(e, "SELECT COALESCE(SUM(ACUMULADO_VENTAS), 0) FROM CORTE_VENTAS_POR_DEPTO WHERE ID_TURNO = @t", ("t", primera.Turno.Id)));
        Assert.Equal(0, await EnteroAsync(e, "SELECT COUNT(*) FROM CORTE_VENTAS_POR_DEPTO WHERE ID_TURNO = @t", ("t", principal)));
    }

    [FactConFirebird]
    public async Task La_entrada_la_salida_y_la_cancelacion_caen_en_el_turno_propio()
    {
        var (e, principal) = await TiendaAsync();
        await using var _ = e;
        // Lo primero del turno es una entrada: también abre el turno, como en eleventa.
        var entrada = await EnvioEleventa.MoverEfectivoAsync(e.Conexion, Propia,
            new MovimientoParaEleventa(true, 200, "Cambio del banco", new DateTime(2026, 3, 9, 8, 30, 0), Turno));
        var venta = await EnvioEleventa.MandarAsync(e.Conexion, Propia, Venta(new DateTime(2026, 3, 9, 10, 0, 0)));
        var salida = await EnvioEleventa.MoverEfectivoAsync(e.Conexion, Propia,
            new MovimientoParaEleventa(false, 50, "Garrafón", new DateTime(2026, 3, 9, 11, 0, 0), Turno));
        var cancelacion = await EnvioEleventa.DevolverAsync(e.Conexion, Propia,
            new DevolucionParaEleventa(venta.TicketId, true, new DateTime(2026, 3, 9, 11, 30, 0), Turno, [new ArticuloDevuelto(10, "Cuaderno", 1, 30)]));

        var turno = entrada.Turno!.Id;
        Assert.Equal((turno, turno, turno), (venta.Turno!.Id, salida.Turno!.Id, cancelacion.Turno!.Id));
        Assert.Equal(1, await EnteroAsync(e, "SELECT COUNT(*) FROM TURNOS WHERE ID_CAJA = 4"));
        var fila = (await e.FilasAsync("SELECT ACUMULADO_ENTRADAS, ACUMULADO_SALIDAS, ACUMULADO_VENTAS, DEVOLUCIONES_VENTAS_EFECTIVO, NUMERO_VENTAS FROM TURNOS WHERE ID = @id",
            ("id", turno))).Single();
        Assert.Equal((200m, 50m, 0m, 30m, 0), (Convert.ToDecimal(fila["ACUMULADO_ENTRADAS"]), Convert.ToDecimal(fila["ACUMULADO_SALIDAS"]),
            Convert.ToDecimal(fila["ACUMULADO_VENTAS"]), Convert.ToDecimal(fila["DEVOLUCIONES_VENTAS_EFECTIVO"]), Convert.ToInt32(fila["NUMERO_VENTAS"])));
        Assert.Equal(3, await EnteroAsync(e, "SELECT COUNT(*) FROM CORTE_MOVIMIENTOS WHERE ID_TURNO = @t AND ID_CAJA = 4", ("t", turno)));
        Assert.Equal(turno, await EnteroAsync(e, "SELECT TURNO_ID FROM DEVOLUCIONES WHERE ID = @id", ("id", cancelacion.DevolucionId)));
        // En la principal, nada: ni movimientos ni devoluciones, y su turno como estaba.
        Assert.Equal(0, await EnteroAsync(e, "SELECT COUNT(*) FROM CORTE_MOVIMIENTOS WHERE ID_TURNO = @t OR ID_CAJA = 1", ("t", principal)));
        Assert.Equal((100m, 100m, 1), await AcumuladosAsync(e, principal));
    }

    [FactConFirebird]
    public async Task Dos_cajas_del_pos_venden_a_la_vez_en_el_mismo_turno_de_eleventa_y_los_acumulados_suman()
    {
        var (e, principal) = await TiendaAsync();
        await using var _ = e;
        // Cada caja del POS con su turno de aquí (y el celular, abierto desde hace días): en eleventa, un solo turno, el del puente.
        var deLaCaja2 = new TurnoParaEleventa(new DateTime(2026, 3, 9, 9, 15, 0), DineroInicial: 200);
        var delCelular = new TurnoParaEleventa(new DateTime(2026, 3, 5, 10, 0, 0), DineroInicial: 0);

        var a = await EnvioEleventa.MandarAsync(e.Conexion, Propia, Venta(new DateTime(2026, 3, 9, 10, 0, 0)));
        var b = await EnvioEleventa.MandarAsync(e.Conexion, Propia, Venta(new DateTime(2026, 3, 9, 10, 0, 30), deLaCaja2));
        var c = await EnvioEleventa.MandarAsync(e.Conexion, Propia, Venta(new DateTime(2026, 3, 9, 10, 1, 0), delCelular));
        var otra = await EnvioEleventa.MandarAsync(e.Conexion, Propia, Venta(new DateTime(2026, 3, 9, 10, 2, 0)));
        // Ya anotado su número, el puente lo reconoce por él (aunque la hora anotada fuera otra).
        var porNumero = Propia with { TurnoPropio = new TurnoPropio(Abierto.AddHours(3), 500, a.Turno!.Id) };
        var d = await EnvioEleventa.MandarAsync(e.Conexion, porNumero, Venta(new DateTime(2026, 3, 9, 10, 3, 0), deLaCaja2));

        Assert.Equal([a.Turno.Id, a.Turno.Id, a.Turno.Id, a.Turno.Id], new[] { b.Turno!.Id, c.Turno!.Id, otra.Turno!.Id, d.Turno!.Id });
        Assert.Equal(1, await EnteroAsync(e, "SELECT COUNT(*) FROM TURNOS WHERE ID_CAJA = 4"));
        Assert.Equal((150m, 150m, 5), await AcumuladosAsync(e, a.Turno.Id));
        Assert.Equal(150m, await DineroAsync(e, "SELECT ACUMULADO_VENTAS FROM CORTE_OPERACIONES WHERE ID_CAJA = 4"));
        Assert.Equal(5, await EnteroAsync(e, "SELECT COUNT(*) FROM VENTATICKETS WHERE CAJA_ID = 4 AND TURNO_ID = @t AND ESTA_ABIERTO = 'f'", ("t", a.Turno.Id)));
        Assert.Equal(7d, Convert.ToDouble(await e.ValorAsync("SELECT CANTIDAD_ACTUAL FROM INVENTARIO_BALANCES WHERE PRODUCTO_ID = 10")));
        // El fondo y la hora del turno de eleventa son los que anotó el puente al abrirlo, no los de cada caja.
        Assert.Equal((Abierto, 500m), ((DateTime)(await e.ValorAsync("SELECT INICIO_EN FROM TURNOS WHERE ID = @id", ("id", a.Turno.Id)))!,
            await DineroAsync(e, "SELECT DINERO_INICIAL FROM TURNOS WHERE ID = @id", ("id", a.Turno.Id))));
        Assert.Equal((100m, 100m, 1), await AcumuladosAsync(e, principal));
    }

    [FactConFirebird]
    public async Task El_corte_de_una_caja_no_cierra_el_turno_mientras_otra_sigue_y_el_de_la_ultima_si()
    {
        var (e, principal) = await TiendaAsync();
        await using var _ = e;
        var venta = await EnvioEleventa.MandarAsync(e.Conexion, Propia, Venta(new DateTime(2026, 3, 9, 10, 0, 0)));
        var turno = venta.Turno!.Id;
        var (primerCorte, ultimoCorte) = (new DateTime(2026, 3, 9, 15, 0, 0), new DateTime(2026, 3, 9, 20, 0, 0));

        // El corte Z de una caja (le faltaron $25) con otra todavía abierta: lo que faltó queda anotado y el turno sigue abierto.
        var parcial = await EnvioEleventa.CerrarTurnoAsync(e.Conexion, Propia, primerCorte, -25, corte: Corte(cierra: false));
        // Se perdió la respuesta y se repite: no lo anota dos veces.
        var repetido = await EnvioEleventa.CerrarTurnoAsync(e.Conexion, Propia, primerCorte, -25, corte: Corte(cierra: false));

        Assert.Equal((turno, false, true), (parcial.TurnoId, parcial.YaEstaba, parcial.SigueAbierto));
        Assert.Equal((turno, true), (repetido.TurnoId, repetido.SigueAbierto));
        Assert.Null(await e.ValorAsync("SELECT TERMINO_EN FROM TURNOS WHERE ID = @id", ("id", turno)));
        Assert.Equal(1, await EnteroAsync(e, "SELECT COUNT(*) FROM VENTATICKETS WHERE TURNO_ID = @t AND ESTA_ABIERTO = 't'", ("t", turno)));
        var faltante = (await e.FilasAsync("SELECT TIPO, MONTO, DESCRIPCION, CUANDO_FUE FROM CORTE_MOVIMIENTOS WHERE ID_TURNO = @t", ("t", turno))).Single();
        Assert.Equal(("Salida", 25m, "Efectivo faltante al cerrar turno de Luis Pérez del 09/03/2026", primerCorte),
            (((string)faltante["TIPO"]!).Trim(), Convert.ToDecimal(faltante["MONTO"]), ((string)faltante["DESCRIPCION"]!).Trim(), (DateTime)faltante["CUANDO_FUE"]!));
        // La otra caja sigue vendiendo en el mismo turno.
        var despues = await EnvioEleventa.MandarAsync(e.Conexion, Propia, Venta(new DateTime(2026, 3, 9, 16, 0, 0)));
        Assert.Equal(turno, despues.Turno!.Id);

        // El corte de la última (le sobraron $10): ahora sí se cierra, como lo cierra eleventa.
        var cierre = await EnvioEleventa.CerrarTurnoAsync(e.Conexion, Propia, ultimoCorte, 10, corte: Corte(cierra: true));
        var otraVez = await EnvioEleventa.CerrarTurnoAsync(e.Conexion, Propia, ultimoCorte, 10, corte: Corte(cierra: true));

        Assert.Equal((turno, false, false), (cierre.TurnoId, cierre.YaEstaba, cierre.SigueAbierto));
        Assert.Equal(((int?)null, true), (otraVez.TurnoId, otraVez.YaEstaba));
        // El efectivo al cierre: el fondo, lo vendido y lo que faltó y sobró en los cortes (lo que se contó entre las dos).
        var fila = (await e.FilasAsync("SELECT TERMINO_EN, EFECTIVO_AL_CIERRE, ACUMULADO_ENTRADAS, ACUMULADO_SALIDAS FROM TURNOS WHERE ID = @id", ("id", turno))).Single();
        Assert.Equal((ultimoCorte, 500m + 60m - 25m + 10m, 10m, 25m), ((DateTime)fila["TERMINO_EN"]!, Convert.ToDecimal(fila["EFECTIVO_AL_CIERRE"]),
            Convert.ToDecimal(fila["ACUMULADO_ENTRADAS"]), Convert.ToDecimal(fila["ACUMULADO_SALIDAS"])));
        Assert.Equal(0, await EnteroAsync(e, "SELECT COUNT(*) FROM VENTATICKETS WHERE TURNO_ID = @t AND ESTA_ABIERTO = 't'", ("t", turno)));
        Assert.Equal(2, await EnteroAsync(e, "SELECT COUNT(*) FROM CORTE_MOVIMIENTOS WHERE ID_TURNO = @t", ("t", turno)));
        Assert.Equal(1, await EnteroAsync(e, "SELECT COUNT(*) FROM CORTE_MOVIMIENTOS WHERE DESCRIPCION = 'Efectivo sobrante al cerrar turno de Luis Pérez del 09/03/2026'"));
        // El de la principal sigue abierto, con su ticket abierto y lo suyo.
        Assert.Null(await e.ValorAsync("SELECT TERMINO_EN FROM TURNOS WHERE ID = @id", ("id", principal)));
        Assert.Equal(1, await EnteroAsync(e, "SELECT COUNT(*) FROM VENTATICKETS WHERE TURNO_ID = @t AND ESTA_ABIERTO = 't'", ("t", principal)));
        Assert.Equal((100m, 100m, 1), await AcumuladosAsync(e, principal));

        // Al día siguiente el puente anota otro turno (otra hora) y lo abre; el de ayer no cambia.
        var manana = Propia with { TurnoPropio = new TurnoPropio(new DateTime(2026, 3, 10, 8, 5, 0), DineroInicial: 300) };
        var siguiente = await EnvioEleventa.MandarAsync(e.Conexion, manana, Venta(new DateTime(2026, 3, 10, 9, 0, 0)));

        Assert.NotEqual(turno, siguiente.Turno!.Id);
        Assert.Equal(new DateTime(2026, 3, 10, 8, 5, 0), siguiente.Turno.InicioLocal);
        Assert.Equal((30m, 30m, 1), await AcumuladosAsync(e, siguiente.Turno.Id));
        Assert.Equal((60m, 60m, 2), await AcumuladosAsync(e, turno));
        Assert.Equal(new DateTime(2026, 3, 10, 8, 5, 0), await e.ValorAsync("SELECT ULTIMO_INGRESO FROM CAJAS WHERE ID = 4"));
    }

    [FactConFirebird]
    public async Task Si_cerraron_en_eleventa_el_turno_del_puente_lo_dice_sin_escribir_y_con_otro_anotado_abre_otro()
    {
        var (e, _) = await TiendaAsync();
        await using var __ = e;
        var venta = await EnvioEleventa.MandarAsync(e.Conexion, Propia, Venta(new DateTime(2026, 3, 9, 10, 0, 0)));
        var cerrado = new DateTime(2026, 3, 9, 20, 0, 0);
        await e.CortarAsync(venta.Turno!.Id, cerrado);

        // Aquí seguía anotado como abierto: no se escribe en un turno cerrado ni se abre otro con la misma hora. Quien manda lo da por
        // cerrado y anota otro (lo prueba TurnoPropioTests con el servicio).
        var porHora = await Assert.ThrowsAsync<TurnoPropioCerrado>(() => EnvioEleventa.MandarAsync(e.Conexion, Propia, Venta(new DateTime(2026, 3, 9, 21, 0, 0))));
        var porNumero = await Assert.ThrowsAsync<TurnoPropioCerrado>(() => EnvioEleventa.MandarAsync(e.Conexion,
            Propia with { TurnoPropio = new TurnoPropio(Abierto.AddHours(5), 500, venta.Turno.Id) }, Venta(new DateTime(2026, 3, 9, 21, 0, 0))));

        Assert.Equal((cerrado, cerrado), (porHora.CerradoLocal, porNumero.CerradoLocal));
        Assert.Equal(TurnoPropioEnEleventa.CerradoAlla(cerrado), porHora.Message);
        Assert.Equal(1, await EnteroAsync(e, "SELECT COUNT(*) FROM TURNOS WHERE ID_CAJA = 4"));
        Assert.Equal(1, await EnteroAsync(e, "SELECT COUNT(*) FROM VENTATICKETS WHERE CAJA_ID = 4"));
        var otro = await EnvioEleventa.MandarAsync(e.Conexion, Propia with { TurnoPropio = new TurnoPropio(new DateTime(2026, 3, 9, 21, 0, 5), 500) },
            Venta(new DateTime(2026, 3, 9, 21, 0, 0)));
        Assert.NotEqual(venta.Turno.Id, otro.Turno!.Id);
    }

    [FactConFirebird]
    public async Task Sin_decir_cual_es_el_turno_del_puente_no_se_escribe_en_el_que_este_abierto()
    {
        var (e, _) = await TiendaAsync();
        await using var __ = e;
        var ajeno = await e.AbrirCajaAsync(CajaPropia, 7, new DateTime(2026, 3, 9, 7, 45, 0), fondo: 300);
        var sinDecirlo = Propia with { TurnoPropio = null };

        var venta = await Assert.ThrowsAsync<InvalidOperationException>(() => EnvioEleventa.MandarAsync(e.Conexion, sinDecirlo, Venta(new DateTime(2026, 3, 9, 10, 0, 0))));
        var cierre = await Assert.ThrowsAsync<InvalidOperationException>(() => EnvioEleventa.CerrarTurnoAsync(e.Conexion, sinDecirlo, new DateTime(2026, 3, 9, 20, 0, 0)));
        // Con el turno, pero sin decir de qué corte del POS es: tampoco.
        await Assert.ThrowsAsync<InvalidOperationException>(() => EnvioEleventa.CerrarTurnoAsync(e.Conexion, Propia, new DateTime(2026, 3, 9, 20, 0, 0)));

        Assert.Equal((TurnoPropioEnEleventa.FaltaElTurnoDelPuente, TurnoPropioEnEleventa.FaltaElTurnoDelPuente), (venta.Message, cierre.Message));
        Assert.Null(await e.ValorAsync("SELECT TERMINO_EN FROM TURNOS WHERE ID = @id", ("id", ajeno)));
        Assert.Equal(0, await EnteroAsync(e, "SELECT COUNT(*) FROM VENTATICKETS WHERE CAJA_ID = 4 AND ESTA_ABIERTO = 'f'"));
    }

    [FactConFirebird]
    public async Task Si_alguien_entra_a_eleventa_en_la_caja_del_pos_con_su_turno_abierto_deja_de_escribir()
    {
        var (e, _) = await TiendaAsync();
        await using var __ = e;
        var primera = await EnvioEleventa.MandarAsync(e.Conexion, Propia, Venta(new DateTime(2026, 3, 9, 9, 0, 0)));
        var turno = primera.Turno!.Id;
        var conSuNumero = Propia with { TurnoPropio = DelPuente with { TurnoId = turno } };
        // Al abrirlo, el puente deja en la caja la hora de inicio de su turno: con eso sigue escribiendo.
        await EnvioEleventa.MandarAsync(e.Conexion, conSuNumero, Venta(new DateTime(2026, 3, 9, 9, 30, 0)));
        Assert.Equal((60m, 60m, 2), await AcumuladosAsync(e, turno));

        // Alguien abre eleventa como esa caja: cada entrada cambia ULTIMO_INGRESO, aunque el turno siga abierto (matriz, 2026-11-28).
        var entro = new DateTime(2026, 3, 9, 10, 15, 0);
        await e.EjecutarAsync("UPDATE CAJAS SET ULTIMO_INGRESO = @cuando WHERE ID = 4", ("cuando", entro));
        var foto = (await e.FilasAsync("SELECT * FROM TURNOS WHERE ID = @id", ("id", turno))).Single();

        var espera = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            EnvioEleventa.MandarAsync(e.Conexion, conSuNumero, Venta(new DateTime(2026, 3, 9, 10, 30, 0))));
        var cierre = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            EnvioEleventa.CerrarTurnoAsync(e.Conexion, conSuNumero, new DateTime(2026, 3, 9, 20, 0, 0), 0, corte: Corte(cierra: true)));

        Assert.Equal(TurnoPropioEnEleventa.EleventaEntro(CajaPropia, entro), espera.Message);
        Assert.Equal(espera.Message, cierre.Message);
        Assert.StartsWith("En eleventa la caja 4 es la del POS y alguien entró a eleventa ahí (el 09/03 10:15)", espera.Message);
        Assert.IsNotType<ChoqueConEleventa>(espera);
        Assert.True(CorteEnElPiloto.EsEspera(espera.Message));
        // Nada más escrito, y el turno sigue abierto, como estaba.
        Assert.Equal(foto, (await e.FilasAsync("SELECT * FROM TURNOS WHERE ID = @id", ("id", turno))).Single());
        Assert.Equal(2, await EnteroAsync(e, "SELECT COUNT(*) FROM VENTATICKETS WHERE CAJA_ID = 4 AND ESTA_ABIERTO = 'f'"));
    }

    /// <summary>
    /// La base del POS se restauró a un respaldo de antes de abrir su turno en eleventa (el del corte Z de la noche): ya no lo tiene anotado y el
    /// siguiente cobro anota uno nuevo, con otra hora. El puente reconoce el suyo por lo que dejó en la caja al abrirlo (su hora y la IP de esta
    /// PC, y nadie entró después) y sigue en él; el corte Z lo cierra (auditoría 2, A11-51).
    /// </summary>
    [FactConFirebird]
    public async Task Su_turno_que_la_base_del_pos_ya_no_recuerda_se_reconoce_y_se_sigue_usando()
    {
        var (e, _) = await TiendaAsync();
        await using var __ = e;
        var turno = (await EnvioEleventa.MandarAsync(e.Conexion, Propia, Venta(new DateTime(2026, 3, 9, 9, 0, 0)))).Turno!.Id;
        var olvidado = Propia with { TurnoPropio = new TurnoPropio(new DateTime(2026, 3, 9, 11, 0, 0), DineroInicial: 500) };

        var despues = await EnvioEleventa.MandarAsync(e.Conexion, olvidado, Venta(new DateTime(2026, 3, 9, 11, 0, 5)));
        await EnvioEleventa.MoverEfectivoAsync(e.Conexion, olvidado, new MovimientoParaEleventa(true, 200, "Cambio del banco", new DateTime(2026, 3, 9, 11, 30, 0), Turno));

        Assert.Equal((turno, Abierto), (despues.Turno!.Id, despues.Turno.InicioLocal));
        Assert.Equal((60m, 60m, 2), await AcumuladosAsync(e, turno));
        Assert.Equal(1, await EnteroAsync(e, "SELECT COUNT(*) FROM TURNOS WHERE ID_CAJA = 4"));
        Assert.Equal(1, await EnteroAsync(e, "SELECT COUNT(*) FROM CORTE_MOVIMIENTOS WHERE ID_TURNO = @t", ("t", turno)));
        // El corte Z (de después de abrirlo) lo cierra también sin su número: por la caja y la hora, como lo de arriba.
        var cierre = await EnvioEleventa.CerrarTurnoAsync(e.Conexion, olvidado, new DateTime(2026, 3, 9, 20, 0, 0), 0, corte: Corte(cierra: true));
        Assert.Equal((turno, false), (cierre.TurnoId, cierre.YaEstaba));
        Assert.Equal(new DateTime(2026, 3, 9, 20, 0, 0), await e.ValorAsync("SELECT TERMINO_EN FROM TURNOS WHERE ID = @id", ("id", turno)));
    }

    /// <summary>
    /// Un cierre de antes del turno que el puente reconoce por la caja y la hora no lo cierra ni le anota nada: es el corte de un turno anterior
    /// (la base del POS restaurada lo traía pendiente) y ese turno ya se cerró. El de ahora sigue abierto, con su ticket abierto, y lo que se
    /// cobre sigue entrando ahí (auditoría 2, A11-51).
    /// </summary>
    [FactConFirebird]
    public async Task Un_cierre_de_antes_del_turno_que_se_reconoce_por_la_caja_no_lo_cierra()
    {
        var (e, _) = await TiendaAsync();
        await using var __ = e;
        var ayer = (await EnvioEleventa.MandarAsync(e.Conexion, Propia, Venta(new DateTime(2026, 3, 9, 9, 0, 0)))).Turno!.Id;
        var noche = new DateTime(2026, 3, 9, 20, 0, 0);
        var conElDeAyer = Propia with { TurnoPropio = DelPuente with { TurnoId = ayer } };
        await EnvioEleventa.CerrarTurnoAsync(e.Conexion, conElDeAyer, noche, 0, corte: Corte(cierra: true));
        var hoy = Propia with { TurnoPropio = new TurnoPropio(new DateTime(2026, 3, 10, 8, 5, 0), DineroInicial: 300) };
        var deHoy = (await EnvioEleventa.MandarAsync(e.Conexion, hoy, Venta(new DateTime(2026, 3, 10, 9, 0, 0)))).Turno!.Id;

        // La base del POS vuelve a la de anoche: recuerda el turno de ayer, y su corte y el de otra caja de esa noche, todavía por mandar,
        // se mandan otra vez.
        var repetido = await EnvioEleventa.CerrarTurnoAsync(e.Conexion, conElDeAyer, noche, -25, corte: Corte(cierra: true));
        var deOtraCaja = await EnvioEleventa.CerrarTurnoAsync(e.Conexion, conElDeAyer, noche.AddMinutes(-30), 10, corte: Corte(cierra: true));

        Assert.Equal(((int?)null, true), (repetido.TurnoId, repetido.YaEstaba));
        Assert.Equal(((int?)null, true), (deOtraCaja.TurnoId, deOtraCaja.YaEstaba));
        Assert.Null(await e.ValorAsync("SELECT TERMINO_EN FROM TURNOS WHERE ID = @id", ("id", deHoy)));
        Assert.Equal(1, await EnteroAsync(e, "SELECT COUNT(*) FROM VENTATICKETS WHERE TURNO_ID = @t AND ESTA_ABIERTO = 't'", ("t", deHoy)));
        Assert.Equal(0, await EnteroAsync(e, "SELECT COUNT(*) FROM CORTE_MOVIMIENTOS WHERE ID_TURNO = @t", ("t", deHoy)));
        Assert.Equal(noche, await e.ValorAsync("SELECT TERMINO_EN FROM TURNOS WHERE ID = @id", ("id", ayer)));
        var despues = await EnvioEleventa.MandarAsync(e.Conexion, conElDeAyer, Venta(new DateTime(2026, 3, 10, 12, 0, 0)));
        Assert.Equal(deHoy, despues.Turno!.Id);
    }

    /// <summary>Un turno con la misma hora en la caja, pero desde otra PC, no se toma por el del puente: espera, como cualquier turno ajeno.</summary>
    [FactConFirebird]
    public async Task Un_turno_con_la_hora_de_la_caja_pero_de_otra_pc_no_se_toma_por_el_del_puente()
    {
        var (e, _) = await TiendaAsync();
        await using var __ = e;
        var turno = (await EnvioEleventa.MandarAsync(e.Conexion, Propia, Venta(new DateTime(2026, 3, 9, 9, 0, 0)))).Turno!.Id;
        await e.EjecutarAsync("UPDATE CAJAS SET ULTIMA_IP = '10.0.0.99' WHERE ID = 4");
        var olvidado = Propia with { TurnoPropio = new TurnoPropio(new DateTime(2026, 3, 9, 11, 0, 0), DineroInicial: 500) };

        var espera = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            EnvioEleventa.MandarAsync(e.Conexion, olvidado, Venta(new DateTime(2026, 3, 9, 11, 0, 5))));

        Assert.Equal(TurnoPropioEnEleventa.TurnoAjeno(CajaPropia, Abierto), espera.Message);
        Assert.Equal((30m, 30m, 1), await AcumuladosAsync(e, turno));
    }

    [FactConFirebird]
    public async Task Con_un_turno_ajeno_abierto_en_su_caja_no_escribe_nada_y_entra_solo_cuando_se_cierra()
    {
        var (e, _) = await TiendaAsync();
        await using var __ = e;
        // La caja que se le dio trae un turno que quedó abierto desde hace meses (o eleventa está abierto ahí).
        var viejo = await e.AbrirCajaAsync(CajaPropia, 7, new DateTime(2025, 6, 11, 6, 49, 3), fondo: 0);
        var venta = Venta(new DateTime(2026, 3, 9, 10, 0, 0));
        var fotoDelViejo = (await e.FilasAsync("SELECT * FROM TURNOS WHERE ID = @id", ("id", viejo))).Single();

        var espera = await Assert.ThrowsAsync<InvalidOperationException>(() => EnvioEleventa.MandarAsync(e.Conexion, Propia, venta));
        var entrada = await Assert.ThrowsAsync<InvalidOperationException>(() => EnvioEleventa.MoverEfectivoAsync(e.Conexion, Propia,
            new MovimientoParaEleventa(true, 200, "Cambio del banco", new DateTime(2026, 3, 9, 8, 30, 0), Turno)));
        // Tampoco lo cierra el corte de una caja del POS, ni le anota lo que faltó: no es su turno. También espera.
        var cierre = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            EnvioEleventa.CerrarTurnoAsync(e.Conexion, Propia, new DateTime(2026, 3, 9, 20, 0, 0), -25, corte: Corte(cierra: true)));

        // Es una espera, dicha para la cajera y el dueño; no un choque: no queda por revisar.
        Assert.Equal(TurnoPropioEnEleventa.TurnoAjeno(CajaPropia, new DateTime(2025, 6, 11, 6, 49, 3)), espera.Message);
        Assert.StartsWith("En eleventa la caja 4 tiene un turno abierto que no es de esta caja (abierto el 11/06 06:49): eleventa está abierto ahí o quedó un turno viejo.",
            espera.Message);
        Assert.Equal((espera.Message, espera.Message), (entrada.Message, cierre.Message));
        Assert.IsNotType<ChoqueConEleventa>(espera);
        Assert.True(CorteEnElPiloto.EsEspera(espera.Message));
        // Nada escrito: ni ticket, ni movimiento, ni otro turno, y el turno ajeno intacto, con su ticket abierto. La existencia, igual.
        Assert.Equal(0, await EnteroAsync(e, "SELECT COUNT(*) FROM VENTATICKETS WHERE CAJA_ID = 4 AND ESTA_ABIERTO = 'f'"));
        Assert.Equal(1, await EnteroAsync(e, "SELECT COUNT(*) FROM VENTATICKETS WHERE TURNO_ID = @t AND ESTA_ABIERTO = 't'", ("t", viejo)));
        Assert.Equal(0, await EnteroAsync(e, "SELECT COUNT(*) FROM CORTE_MOVIMIENTOS"));
        Assert.Equal(1, await EnteroAsync(e, "SELECT COUNT(*) FROM TURNOS WHERE ID_CAJA = 4"));
        Assert.Equal(fotoDelViejo, (await e.FilasAsync("SELECT * FROM TURNOS WHERE ID = @id", ("id", viejo))).Single());
        Assert.Equal(12d, Convert.ToDouble(await e.ValorAsync("SELECT CANTIDAD_ACTUAL FROM INVENTARIO_BALANCES WHERE PRODUCTO_ID = 10")));

        // Se cierra el turno ajeno (con la herramienta, hoy: después de la hora de la venta que espera). Lo que esperaba entra solo, a su turno.
        var visto = await TurnoViejoDeEleventa.VerAsync(e.Conexion, CajaPropia);
        await TurnoViejoDeEleventa.CerrarAsync(e.Conexion, visto!, new DateTime(2026, 3, 9, 12, 0, 0));
        var r = await EnvioEleventa.MandarAsync(e.Conexion, Propia, venta);

        Assert.NotEqual(viejo, r.Turno!.Id);
        Assert.Equal(Abierto, r.Turno.InicioLocal);
        Assert.Equal((30m, 30m, 1), await AcumuladosAsync(e, r.Turno.Id));
        Assert.Equal((0m, 0m, 0), await AcumuladosAsync(e, viejo));
    }

    [FactConFirebird]
    public async Task Puesto_sobre_la_caja_de_un_eleventa_en_uso_no_escribe_ni_con_su_turno_abierto_ni_despues_de_su_corte()
    {
        var (e, principal) = await TiendaAsync();
        await using var _ = e;
        // Mal configurado: el turno propio sobre la caja 1, la que usa eleventa. Eleventa entró a las 7:29 y abrió su turno a las 7:30.
        await e.EjecutarAsync("UPDATE CAJAS SET ULTIMO_INGRESO = @ingreso WHERE ID = 1", ("ingreso", new DateTime(2026, 3, 9, 7, 29, 40)));
        var sobreLaPrincipal = Propia with { CajaId = 1 };
        var venta = Venta(new DateTime(2026, 3, 9, 21, 0, 0));

        var conSuTurno = await Assert.ThrowsAsync<InvalidOperationException>(() => EnvioEleventa.MandarAsync(e.Conexion, sobreLaPrincipal, venta));
        // Eleventa hace su corte: ya no hay turno abierto, pero mañana vuelve a entrar y seguiría el turno que abriera el puente.
        await e.CortarAsync(principal, new DateTime(2026, 3, 9, 20, 30, 0));
        var sinTurno = await Assert.ThrowsAsync<InvalidOperationException>(() => EnvioEleventa.MandarAsync(e.Conexion, sobreLaPrincipal, venta));

        Assert.Equal(TurnoPropioEnEleventa.TurnoAjeno(1, new DateTime(2026, 3, 9, 7, 30, 0)), conSuTurno.Message);
        Assert.Equal(TurnoPropioEnEleventa.CajaEnUso(1, new DateTime(2026, 3, 9, 7, 29, 40)), sinTurno.Message);
        Assert.StartsWith("En eleventa la caja 1 se usó hace poco (entraron el 09/03 07:29) y no fue esta caja", sinTurno.Message);
        Assert.True(CorteEnElPiloto.EsEspera(sinTurno.Message));
        Assert.Equal(1, await EnteroAsync(e, "SELECT COUNT(*) FROM TURNOS WHERE ID_CAJA = 1"));
        Assert.Equal(0, await EnteroAsync(e, "SELECT COUNT(*) FROM VENTATICKETS WHERE ESTA_ABIERTO = 'f'"));
        Assert.Equal((100m, 100m, 1), await AcumuladosAsync(e, principal));
    }

    [FactConFirebird]
    public async Task Sin_turno_propio_nada_cambia()
    {
        var (e, _) = await TiendaAsync();
        await using var __ = e;
        var ajeno = await e.AbrirCajaAsync(CajaPropia, 7, new DateTime(2026, 3, 9, 7, 45, 0), fondo: 300);
        var piloto = new CajaEnEleventa(CajaPropia, 7, AbreTurno: false);
        Assert.Null(piloto.TurnoPropio);
        Assert.False(new CajaEnEleventa(CajaPropia, 7).SoloTurnoPropio);

        // El piloto de un mismo turno: va al turno que eleventa tiene abierto, sea de quien sea; y las herramientas lo cierran sin decir cuál.
        var r = await EnvioEleventa.MandarAsync(e.Conexion, piloto, Venta(new DateTime(2026, 3, 9, 10, 0, 0)));
        var cierre = await EnvioEleventa.CerrarTurnoAsync(e.Conexion, new CajaEnEleventa(CajaPropia, 7), new DateTime(2026, 3, 9, 20, 0, 0));
        // Y sin turno abierto, el piloto sigue esperando a que eleventa abra la caja.
        var espera = await Assert.ThrowsAsync<InvalidOperationException>(() => EnvioEleventa.MandarAsync(e.Conexion, piloto, Venta(new DateTime(2026, 3, 9, 21, 0, 0))));

        Assert.Equal((ajeno, ajeno), (r.Turno!.Id, cierre.TurnoId));
        Assert.Equal(CorteEnElPiloto.AbreLaCajaEnEleventa, espera.Message);
    }

    [FactConFirebird]
    public async Task La_herramienta_ensena_el_turno_viejo_y_no_cierra_el_de_una_caja_a_la_que_entraron_hoy()
    {
        var (e, principal) = await TiendaAsync();
        await using var _ = e;
        var viejo = await e.AbrirCajaAsync(CajaPropia, 7, new DateTime(2025, 6, 11, 6, 49, 3), fondo: 0);
        await e.EjecutarAsync("UPDATE CAJAS SET ULTIMO_INGRESO = @ingreso WHERE ID = 4", ("ingreso", new DateTime(2025, 6, 11, 6, 41, 52)));
        var hoy = new DateTime(2026, 3, 9, 12, 0, 0);

        var deLaPrincipal = await TurnoViejoDeEleventa.VerAsync(e.Conexion, 1);
        var visto = await TurnoViejoDeEleventa.VerAsync(e.Conexion, CajaPropia);

        // La de un eleventa en uso (entraron hoy): no se cierra. La que no existe y la que no tiene turno, tampoco.
        Assert.Equal((principal, "Principal"), (deLaPrincipal!.TurnoId, deLaPrincipal.Caja));
        Assert.StartsWith("A la caja 1 («Principal») entraron hoy en eleventa (09/03 07:30)", TurnoViejoDeEleventa.PorQueNo(deLaPrincipal, 1, hoy));
        await Assert.ThrowsAsync<InvalidOperationException>(() => TurnoViejoDeEleventa.CerrarAsync(e.Conexion, deLaPrincipal, hoy));
        Assert.Null(await e.ValorAsync("SELECT TERMINO_EN FROM TURNOS WHERE ID = @id", ("id", principal)));
        Assert.Equal("Eleventa no tiene la caja 9.", TurnoViejoDeEleventa.PorQueNo(await TurnoViejoDeEleventa.VerAsync(e.Conexion, 9), 9, hoy));
        // La elegida: cuándo se abrió, de quién y cuántas ventas tiene; se confirma escribiendo «CERRAR 4».
        Assert.Equal((viejo, new DateTime(2025, 6, 11, 6, 49, 3), "Ana Ruiz", 0, 0m, new DateTime(2025, 6, 11, 6, 41, 52)),
            (visto!.TurnoId, visto.Inicio, visto.Cajero, visto.Ventas, visto.Vendido, visto.UltimoIngreso));
        Assert.Null(TurnoViejoDeEleventa.PorQueNo(visto, CajaPropia, hoy));
        Assert.Equal("CERRAR 4", TurnoViejoDeEleventa.Confirmacion(CajaPropia));

        var cierre = await TurnoViejoDeEleventa.CerrarAsync(e.Conexion, visto, hoy);

        Assert.Equal((viejo, false), (cierre.TurnoId, cierre.YaEstaba));
        var fila = (await e.FilasAsync("SELECT TERMINO_EN, EFECTIVO_AL_CIERRE FROM TURNOS WHERE ID = @id", ("id", viejo))).Single();
        Assert.Equal((hoy, 0m), ((DateTime)fila["TERMINO_EN"]!, Convert.ToDecimal(fila["EFECTIVO_AL_CIERRE"])));
        Assert.Equal(0, await EnteroAsync(e, "SELECT COUNT(*) FROM VENTATICKETS WHERE TURNO_ID = @t", ("t", viejo)));
        Assert.Equal(0, await EnteroAsync(e, "SELECT COUNT(*) FROM CORTE_MOVIMIENTOS"));
        // No tocó la hora en que entraron a la caja: el puente todavía la ve sin uso y abre ahí su turno.
        Assert.Equal(new DateTime(2025, 6, 11, 6, 41, 52), await e.ValorAsync("SELECT ULTIMO_INGRESO FROM CAJAS WHERE ID = 4"));
        Assert.StartsWith("La caja 4 («Mostrador B») no tiene ningún turno abierto", TurnoViejoDeEleventa.PorQueNo(await TurnoViejoDeEleventa.VerAsync(e.Conexion, CajaPropia), 4, hoy));
        var r = await EnvioEleventa.MandarAsync(e.Conexion, Propia, Venta(new DateTime(2026, 3, 9, 13, 0, 0)));
        Assert.Equal(Abierto, r.Turno!.InicioLocal);
    }

    [Fact]
    public void El_turno_del_puente_se_reconoce_por_la_hora_en_que_se_abrio_aqui_con_un_segundo_de_margen()
    {
        Assert.True(TurnoPropioEnEleventa.EsElMismo(Abierto, Abierto.AddMilliseconds(400)));
        Assert.True(TurnoPropioEnEleventa.EsElMismo(Abierto.AddSeconds(1), Abierto));
        Assert.False(TurnoPropioEnEleventa.EsElMismo(Abierto.AddSeconds(2), Abierto));
        Assert.False(TurnoPropioEnEleventa.EsElMismo(Abierto.AddDays(1), Abierto));
        // Las esperas del turno propio no son rechazos; lo que llega tarde sí queda por revisar.
        Assert.True(TurnoPropioEnEleventa.EsEspera(TurnoPropioEnEleventa.TurnoAjeno(4, Abierto)));
        Assert.True(TurnoPropioEnEleventa.EsEspera(TurnoPropioEnEleventa.CajaEnUso(4, Abierto)));
        Assert.False(TurnoPropioEnEleventa.EsEspera(TurnoPropioEnEleventa.CerradoAlla(Abierto)));
        // El turno del puente, por su número o por su hora.
        Assert.True(new TurnoPropio(Abierto, 0, 12).Es(12, Abierto.AddHours(2)));
        Assert.True(new TurnoPropio(Abierto, 0).Es(12, Abierto));
        Assert.False(new TurnoPropio(Abierto, 0, 12).Es(13, Abierto.AddHours(2)));
        Assert.False(TurnoPropioEnEleventa.EsEspera(CorteEnElPiloto.DosTurnosAbiertos));
    }
}
