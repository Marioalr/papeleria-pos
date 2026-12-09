using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using PapeleriaPos.Datos;
using PapeleriaPos.Eleventa;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Turnos;
using PapeleriaPos.Nucleo.Ventas;
using PapeleriaPos.Servicio;
using static PapeleriaPos.Pruebas.Servicio.PilotoDePrueba;
using Caja = PapeleriaPos.Pruebas.Servicio.PilotoDePrueba.Caja;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// Auditoría 2, A11-61, con la base del POS y sin eleventa (un servidor que no contesta): de quién es cada turno del puente, por el turno del
/// puente de cada envío (<see cref="EnvioAEleventa.TurnoPropioId"/>) y sin comparar horas; qué lo retiene y cuándo terminó; el fondo del que
/// se abre (R1-a); la migración que anota el que está abierto al actualizar, también en una base vieja restaurada; el cierre de un turno cuya
/// única escritura fue una devolución de eleventa; y el cierre de la vuelta sin red.
/// </summary>
public sealed class QuienCierraElTurnoDelPuenteTests
{
    /// <summary>La migración de antes de la columna: así queda una base de antes de actualizar.</summary>
    private const string MigracionDeAntes = "20261206212244_HistorialDeEleventa";

    private static (string, string)[] ConTurnoPropio() => [.. Ajustes(), ("Eleventa:TurnoPropio", "true")];

    /// <summary>Mientras la prueba lo tiene, el puente no manda ni decide nada: la base queda como la deja la prueba.</summary>
    private static Task<IDisposable> CandadoAsync(ServicioDePrueba servicio) =>
        servicio.Fabrica.Services.GetRequiredService<EnvioVentasEleventa>().CandadoAsync(CancellationToken.None);

    /// <summary>Otra caja del POS en el mismo servicio («Caja 2», serie B), con el turno del encargado.</summary>
    private static async Task<Caja> OtraCajaAsync(ServicioDePrueba servicio, Caja c)
    {
        Guid id;
        await using (var db = servicio.Base())
        {
            var otra = new PapeleriaPos.Nucleo.Turnos.Caja { SucursalId = c.Datos.SucursalId, Nombre = "Caja 2", Serie = "B" };
            db.Cajas.Add(otra);
            await db.SaveChangesAsync();
            id = otra.Id;
        }
        var turno = await Leer<TurnoDto>(await c.Http.PostAsJsonAsync("api/turnos", new SolicitudTurno(id, c.Encargado.UsuarioId, 20000)));
        return c with { Datos = c.Datos with { Id = id }, Sesion = c.Encargado, Turno = turno };
    }

    /// <summary>La devolución aquí de un ticket que se cobró en eleventa, hecha en ese turno, con su renglón en la bandeja.</summary>
    private static async Task<EnvioAEleventa> DevolucionDeEleventaAsync(ServicioDePrueba servicio, Caja c, EstadoEnvioEleventa estado)
    {
        await using var db = servicio.Base();
        var cajera = await db.Turnos.Where(t => t.Id == c.Turno.Id).Select(t => t.CajeroId).SingleAsync();
        var ida = new DevolucionDeEleventa
        {
            SucursalId = c.Datos.SucursalId, CajaId = c.Datos.Id, TurnoId = c.Turno.Id, UsuarioId = cajera, Motivo = "No era", FechaUtc = DateTime.UtcNow,
            TicketEleventa = 500, Folio = 42, CajaEleventa = 1, CajaNombre = "Caja 1", VendidoUtc = DateTime.UtcNow.AddDays(-1),
            TicketTotalCentavos = 1800, TotalCentavos = 900, ReembolsoEfectivoCentavos = 900,
        };
        db.Add(ida);
        var envio = new EnvioAEleventa { Tipo = TipoEnvioEleventa.DevolucionDeEleventa, DevolucionDeEleventaId = ida.Id, Estado = estado, CreadoUtc = ida.FechaUtc };
        db.EnviosAEleventa.Add(envio);
        await db.SaveChangesAsync();
        return envio;
    }

    /// <summary>
    /// La regla sola (R1-a, y la de A11-61): un turno del POS escribió en un turno del puente si algo suyo está en él y <c>Enviada</c>: una venta,
    /// una entrada o salida, una cancelación o devolución hecha en ese turno, o una devolución de un ticket de eleventa. Su cierre no cuenta. Lo
    /// de otro turno tampoco, ni una devolución que se hizo en otro turno (lleva la venta, pero no es de ese turno). El fondo del turno del puente
    /// que abre es 0 en cuanto algo suyo entró a cualquiera.
    /// </summary>
    [Fact]
    public async Task Un_turno_escribio_en_el_turno_del_puente_si_algo_suyo_esta_en_el_y_enviado()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync(ConTurnoPropio());
        var c = await AbrirAsync(servicio, await MapearAsync(servicio));
        using var candado = await CandadoAsync(servicio);
        var otra = await OtraCajaAsync(servicio, c);
        var venta = await CobrarAsync(c);
        await Leer<ComprobanteMovimientoDto>(await c.Http.PostAsJsonAsync($"api/turnos/{c.Turno.Id}/movimientos",
            new SolicitudMovimiento(TipoMovimientoCaja.Salida, 2000, "Garrafón de agua", c.Sesion.UsuarioId)));
        var deEleventa = await DevolucionDeEleventaAsync(servicio, c, EstadoEnvioEleventa.Pendiente);
        // La venta de la caja 1 se devuelve en la caja 2: la devolución es del turno de la caja 2, aunque lleve esa venta.
        Guid linea;
        await using (var lineas = servicio.Base())
            linea = await lineas.VentasLineas.Where(l => l.VentaId == venta.VentaId).Select(l => l.Id).SingleAsync();
        await Leer<ComprobanteDevolucionDto>(await c.Http.PostAsJsonAsync($"api/ventas/{venta.VentaId}/devoluciones",
            new SolicitudDevolucion(c.Encargado.UsuarioId, otra.Datos.Id, "No le gustó", [new LineaDevolucionSolicitada(linea, 1000)])));

        await using var db = servicio.Base();
        var a = await TurnoPropioEnEleventa.ParaEscribirAsync(db, 4, 50000, DateTime.UtcNow.AddHours(-1));
        var b = new TurnoPropioDeEleventa { CajaEleventa = 4, InicioUtc = DateTime.UtcNow.AddDays(-2), CerradoUtc = DateTime.UtcNow.AddDays(-1) };
        db.Add(b);
        var cierre = new EnvioAEleventa { Tipo = TipoEnvioEleventa.CierreDeTurno, TurnoId = c.Turno.Id, CreadoUtc = DateTime.UtcNow };
        db.EnviosAEleventa.Add(cierre);
        await db.SaveChangesAsync();
        var envios = await db.EnviosAEleventa.ToListAsync();
        var deLaVenta = envios.Single(e => e.Tipo == TipoEnvioEleventa.Venta);
        var delMovimiento = envios.Single(e => e.Tipo == TipoEnvioEleventa.MovimientoDeCaja);
        var deLaDevolucion = envios.Single(e => e.Tipo == TipoEnvioEleventa.Devolucion);
        var deLaIda = envios.Single(e => e.Id == deEleventa.Id);
        async Task Solo(EnvioAEleventa? enviado, EstadoEnvioEleventa estado = EstadoEnvioEleventa.Enviada, Guid? turnoPropio = null)
        {
            foreach (var e in envios)
                (e.Estado, e.TurnoPropioId) = (EstadoEnvioEleventa.Pendiente, null);
            if (enviado is not null)
                (enviado.Estado, enviado.TurnoPropioId) = (estado, turnoPropio ?? a.Id);
            await db.SaveChangesAsync();
        }
        async Task<(bool EnA, bool EnB, bool EnCualquiera, long Fondo)> DelTurno(Guid turno) =>
            (await TurnoPropioEnEleventa.EscribioAsync(db, turno, a.Id), await TurnoPropioEnEleventa.EscribioAsync(db, turno, b.Id),
             await TurnoPropioEnEleventa.EscribioAsync(db, turno), await TurnoPropioEnEleventa.FondoParaAbrirAsync(db, turno, 50000));

        // Nada enviado: no escribió, y su fondo va.
        await Solo(null);
        Assert.Equal((false, false, false, 50000L), await DelTurno(c.Turno.Id));
        // Cada una de las cuatro, sola y enviada en A: escribió en A (no en B), su fondo ya no va, y es uno de los turnos de A.
        foreach (var una in new[] { deLaVenta, delMovimiento, deLaIda })
        {
            await Solo(una);
            var r = await DelTurno(c.Turno.Id);
            Assert.True((true, false, true, 0L) == r, $"{una.Tipo}: {r}");
            Assert.Equal([c.Turno.Id], await TurnoPropioEnEleventa.TurnosDeAsync(db, a.Id));
            Assert.True(await TurnoPropioEnEleventa.EscribioEnElAsync(db, a, c.Turno.Id));
        }
        // En otro turno del puente (B, ya cerrado): no escribió en A, pero su fondo ya fue.
        await Solo(deLaVenta, turnoPropio: b.Id);
        Assert.Equal((false, true, true, 0L), await DelTurno(c.Turno.Id));
        // Pendiente, por revisar, anotada a mano o descartada: no está en eleventa por el puente.
        foreach (var estado in new[] { EstadoEnvioEleventa.Pendiente, EstadoEnvioEleventa.PorRevisar, EstadoEnvioEleventa.AMano, EstadoEnvioEleventa.Descartada })
        {
            await Solo(deLaVenta, estado);
            Assert.True((false, false, false, 50000L) == await DelTurno(c.Turno.Id), estado.ToString());
        }
        // Su cierre enviado (sin turno del puente abierto queda enviado sin escribir nada) no cuenta.
        await Solo(cierre);
        Assert.Equal((false, false, false, 50000L), await DelTurno(c.Turno.Id));
        // La devolución es del turno de la caja 2: la caja 1 no escribió por ella, aunque lleve su venta.
        await Solo(deLaDevolucion);
        Assert.Equal((false, false, false, 50000L), await DelTurno(c.Turno.Id));
        Assert.Equal((true, 0L), (await TurnoPropioEnEleventa.EscribioAsync(db, otra.Turno.Id, a.Id), await TurnoPropioEnEleventa.FondoParaAbrirAsync(db, otra.Turno.Id, 20000)));
        Assert.Equal([otra.Turno.Id], await TurnoPropioEnEleventa.TurnosDeAsync(db, a.Id));
    }

    /// <summary>
    /// Qué retiene un turno del puente y cuándo terminó, y dónde va entonces lo de otro turno (R-d): un turno suyo abierto lo detiene, uno abierto
    /// que no escribió en él no; el cierre pendiente de uno suyo y lo que se intentó escribir en él sin confirmarse lo retienen (se comparte); por
    /// revisar, anotado a mano, descartado o lo que no lleva turno no. Terminado, lo de otro turno lo cierra y abre otro.
    /// </summary>
    [Fact]
    public async Task Un_turno_del_puente_termina_cuando_sus_turnos_cerraron_y_ya_llego_todo_lo_suyo()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync(ConTurnoPropio());
        var c = await AbrirAsync(servicio, await MapearAsync(servicio));
        using var candado = await CandadoAsync(servicio);
        var otra = await OtraCajaAsync(servicio, c);
        var venta = await CobrarAsync(c);
        await using var db = servicio.Base();
        var a = await TurnoPropioEnEleventa.ParaEscribirAsync(db, 4, 50000, DateTime.UtcNow.AddHours(-1));
        var deLaVenta = await db.EnviosAEleventa.SingleAsync(e => e.Tipo == TipoEnvioEleventa.Venta && e.VentaId == venta.VentaId);
        (deLaVenta.Estado, deLaVenta.TurnoPropioId) = (EstadoEnvioEleventa.Enviada, a.Id);
        await db.SaveChangesAsync();
        async Task<(bool Huerfano, bool Retenido, bool Termino, TurnoPropioEnEleventa.DondeVa DeLaOtra)> Como()
        {
            var como = await TurnoPropioEnEleventa.ComoVaAsync(db, a.Id);
            return (como.Huerfano, como.Retenido, como.Termino, (await TurnoPropioEnEleventa.DondeVaAsync(db, 4, otra.Turno.Id)).Donde);
        }

        // Su turno sigue abierto: lo de la otra caja (abierta, sin haber escrito en él) entra ahí, compartido. Y lo de su turno, también.
        Assert.Equal((false, false, false, TurnoPropioEnEleventa.DondeVa.EnElAbierto), await Como());
        Assert.Equal(TurnoPropioEnEleventa.DondeVa.EnElAbierto, (await TurnoPropioEnEleventa.DondeVaAsync(db, 4, c.Turno.Id)).Donde);
        Assert.Equal([c.Turno.Id], (await TurnoPropioEnEleventa.ComoVaAsync(db, a.Id)).Abiertos);

        // Cortado aquí, con su cierre por llegar: huérfano y retenido; lo de la otra caja se comparte (nada espera).
        (await db.Turnos.SingleAsync(t => t.Id == c.Turno.Id)).CerradoUtc = DateTime.UtcNow;
        var cierre = new EnvioAEleventa { Tipo = TipoEnvioEleventa.CierreDeTurno, TurnoId = c.Turno.Id, CreadoUtc = DateTime.UtcNow };
        db.EnviosAEleventa.Add(cierre);
        await db.SaveChangesAsync();
        Assert.Equal((true, true, false, TurnoPropioEnEleventa.DondeVa.CompartidoHuerfano), await Como());
        Assert.Equal([c.Turno.Id], (await TurnoPropioEnEleventa.ComoVaAsync(db, a.Id)).CierresPendientes);
        // Sin contar ese cierre (es el que se manda): terminó.
        Assert.True((await TurnoPropioEnEleventa.ComoVaAsync(db, a.Id, cierre.Id)).Termino);

        // Llegó el cierre: terminó, y lo de la otra caja lo cierra y abre otro.
        cierre.Estado = EstadoEnvioEleventa.Enviada;
        await db.SaveChangesAsync();
        Assert.Equal((true, false, true, TurnoPropioEnEleventa.DondeVa.CerrarYAbrir), await Como());

        // Algo que se intentó escribir en él sin confirmarse (pudo quedar allá) lo retiene; por revisar, anotado a mano o descartado ya no.
        await Leer<ComprobanteMovimientoDto>(await otra.Http.PostAsJsonAsync($"api/turnos/{otra.Turno.Id}/movimientos",
            new SolicitudMovimiento(TipoMovimientoCaja.Entrada, 1000, "Cambio", otra.Sesion.UsuarioId)));
        var intentado = await db.EnviosAEleventa.SingleAsync(e => e.Tipo == TipoEnvioEleventa.MovimientoDeCaja);
        (intentado.Intentos, intentado.TurnoPropioId) = (1, a.Id);
        await db.SaveChangesAsync();
        Assert.Equal((true, true, false, TurnoPropioEnEleventa.DondeVa.CompartidoHuerfano), await Como());
        Assert.Equal(1, (await TurnoPropioEnEleventa.ComoVaAsync(db, a.Id)).SinConfirmar);
        foreach (var estado in new[] { EstadoEnvioEleventa.PorRevisar, EstadoEnvioEleventa.AMano, EstadoEnvioEleventa.Descartada })
        {
            intentado.Estado = estado;
            await db.SaveChangesAsync();
            Assert.True((true, false, true, TurnoPropioEnEleventa.DondeVa.CerrarYAbrir) == await Como(), estado.ToString());
        }
        // Lo que no lleva turno (un producto del catálogo) no queda anotado en él ni lo retiene, aunque esté pendiente.
        db.EnviosAEleventa.Add(new EnvioAEleventa { Tipo = TipoEnvioEleventa.Producto, VarianteId = c.Variante, CreadoUtc = DateTime.UtcNow, Intentos = 1 });
        await db.SaveChangesAsync();
        Assert.True((await TurnoPropioEnEleventa.ComoVaAsync(db, a.Id)).Termino);

        // Cerrado: lo que sigue abre uno.
        a.CerradoUtc = DateTime.UtcNow;
        await db.SaveChangesAsync();
        Assert.Equal((TurnoPropioEnEleventa.DondeVa.AbrirUno, (TurnoPropioDeEleventa?)null), await TurnoPropioEnEleventa.DondeVaAsync(db, 4, otra.Turno.Id));
    }

    /// <summary>
    /// Una base de antes de actualizar (sin la columna), con su turno del puente abierto: una venta suya enviada en él, otra que se intentó
    /// mandar ahí sin confirmarse, una entrada que se mandó antes de que se abriera y un producto del catálogo. Es la base que queda, con su
    /// ruta, al apagar el servicio; la anotación de la migración se le quita al bajarla.
    /// </summary>
    private static async Task<(Guid TurnoDelPos, Guid Abierto, Guid Enviada, Guid SinConfirmar, Guid DeAntes, Guid DelCatalogo)> BaseDeAntesAsync(
        ServicioDePrueba servicio)
    {
        var c = await AbrirAsync(servicio, await MapearAsync(servicio));
        (Guid, Guid, Guid, Guid, Guid, Guid) ids;
        using (await CandadoAsync(servicio))
        {
            var enviada = await CobrarAsync(c);
            var sinConfirmar = await CobrarAsync(c);
            await Leer<ComprobanteMovimientoDto>(await c.Http.PostAsJsonAsync($"api/turnos/{c.Turno.Id}/movimientos",
                new SolicitudMovimiento(TipoMovimientoCaja.Salida, 2000, "Garrafón de agua", c.Sesion.UsuarioId)));
            await using var db = servicio.Base();
            var inicio = DateTime.UtcNow.AddHours(-1);
            db.Add(new TurnoPropioDeEleventa { CajaEleventa = 4, InicioUtc = inicio.AddDays(-1), CerradoUtc = inicio.AddHours(-12), TurnoEleventa = 959 });
            var abierto = new TurnoPropioDeEleventa { CajaEleventa = 4, InicioUtc = inicio, FondoCentavos = 50000, TurnoEleventa = 960 };
            db.Add(abierto);
            var envios = await db.EnviosAEleventa.ToListAsync();
            var deLaEnviada = envios.Single(e => e.VentaId == enviada.VentaId);
            (deLaEnviada.Estado, deLaEnviada.Intentos, deLaEnviada.UltimoIntentoUtc) = (EstadoEnvioEleventa.Enviada, 1, inicio.AddMinutes(1));
            var deLaOtra = envios.Single(e => e.VentaId == sinConfirmar.VentaId);
            (deLaOtra.Intentos, deLaOtra.UltimoIntentoUtc) = (1, inicio.AddMinutes(2));
            var deAntes = envios.Single(e => e.Tipo == TipoEnvioEleventa.MovimientoDeCaja);
            (deAntes.Estado, deAntes.Intentos, deAntes.UltimoIntentoUtc) = (EstadoEnvioEleventa.Enviada, 1, inicio.AddMinutes(-1));
            var delCatalogo = new EnvioAEleventa { Tipo = TipoEnvioEleventa.Producto, VarianteId = c.Variante, CreadoUtc = inicio, Intentos = 1, UltimoIntentoUtc = inicio.AddMinutes(3) };
            db.EnviosAEleventa.Add(delCatalogo);
            await db.SaveChangesAsync();
            ids = (c.Turno.Id, abierto.Id, deLaEnviada.Id, deLaOtra.Id, deAntes.Id, delCatalogo.Id);
        }
        await servicio.Fabrica.DisposeAsync();
        await using (var db = servicio.Base())
        {
            await db.GetService<IMigrator>().MigrateAsync(MigracionDeAntes);
            Assert.DoesNotContain("TurnoPropioId", await db.Database.SqlQueryRaw<string>("SELECT name AS Value FROM pragma_table_info('EnviosAEleventa')").ToListAsync());
        }
        return ids;
    }

    /// <summary>Lo que la migración le anota a esa base: lo de su turno del puente abierto, con la regla por hora de antes, una sola vez.</summary>
    private static async Task RevisarLaAnotacionAsync(PosDbContext db, (Guid TurnoDelPos, Guid Abierto, Guid Enviada, Guid SinConfirmar, Guid DeAntes, Guid DelCatalogo) ids)
    {
        var anotado = await db.EnviosAEleventa.AsNoTracking().ToDictionaryAsync(e => e.Id, e => e.TurnoPropioId);
        Assert.Equal((ids.Abierto, ids.Abierto, (Guid?)null, (Guid?)null),
            (anotado[ids.Enviada], anotado[ids.SinConfirmar], anotado[ids.DeAntes], anotado[ids.DelCatalogo]));
        // Su turno del POS cuenta: abierto, lo tiene abierto; cortado, lo retiene lo que se intentó sin confirmarse. La vuelta no lo cierra.
        var como = await TurnoPropioEnEleventa.ComoVaAsync(db, ids.Abierto);
        Assert.Equal([ids.TurnoDelPos], como.Turnos);
        Assert.Equal([ids.TurnoDelPos], como.Abiertos);
        Assert.False(como.Termino);
        (await db.Turnos.SingleAsync(t => t.Id == ids.TurnoDelPos)).CerradoUtc = DateTime.UtcNow;
        await db.SaveChangesAsync();
        como = await TurnoPropioEnEleventa.ComoVaAsync(db, ids.Abierto);
        Assert.Equal((true, 1, false), (como.Huerfano, como.SinConfirmar, como.Termino));
    }

    /// <summary>
    /// N1: al actualizar con un turno del puente abierto, la migración le anota lo suyo (la regla por hora de antes, esa vez). Si no, la vuelta lo
    /// vería sin turnos del POS y lo cerraría.
    /// </summary>
    [Fact]
    public async Task Al_actualizar_lo_del_turno_del_puente_abierto_queda_anotado_y_la_vuelta_no_lo_cierra()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync(ConTurnoPropio());
        var ids = await BaseDeAntesAsync(servicio);

        await using var db = servicio.Base();
        await db.GetService<IMigrator>().MigrateAsync();

        await RevisarLaAnotacionAsync(db, ids);
    }

    /// <summary>
    /// N1: una base de antes de actualizar puesta en lugar de la del servicio (como queda al restaurar un respaldo viejo): el servicio la migra al
    /// arrancar, antes de su primera vuelta, y le anota lo mismo. En la vuelta, lo que se intentó sin confirmarse vuelve a su turno del puente.
    /// </summary>
    [Fact]
    public async Task Una_base_vieja_restaurada_tambien_queda_anotada_al_arrancar()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync(ConTurnoPropio());
        var ids = await BaseDeAntesAsync(servicio);
        var ajustes = ConTurnoPropio();

        await using var arrancado = new FabricaDePrueba(b =>
        {
            b.UseSetting("ConnectionStrings:Pos", $"Data Source={servicio.Ruta};Pooling=False").UseSetting("Respaldos:Activo", "false").UseSetting("Telegram:Activo", "false");
            foreach (var (clave, valor) in ajustes)
                b.UseSetting(clave, valor);
        });
        var http = arrancado.CreateClient();
        var caja = (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.First();
        await VueltaCompletaAsync(arrancado.Services, new Caja(http, caja, null!, null!, null!, Guid.Empty));

        await using var db = servicio.Base();
        Assert.Null((await db.Set<TurnoPropioDeEleventa>().SingleAsync(t => t.Id == ids.Abierto)).CerradoUtc);
        await RevisarLaAnotacionAsync(db, ids);
    }

    /// <summary>
    /// N5, en los tres modos: el corte de un turno cuya única escritura fue una devolución de un ticket de eleventa ya encola su cierre, como el de un
    /// turno con una venta. Con turno propio, ese cierre anota su diferencia en el turno del puente de esa devolución. En el piloto (el corte se hace en
    /// eleventa), el de un corte sin conexión que sube queda por revisar en la vuelta, como el de cualquier otro. Sin escribir a eleventa, se queda en la
    /// bandeja (nadie lo manda).
    /// </summary>
    [Theory]
    [InlineData("turno propio")]
    [InlineData("piloto")]
    [InlineData("sin escribir")]
    public async Task El_turno_que_solo_devolvio_un_ticket_de_eleventa_tambien_encola_su_cierre(string modo)
    {
        await using var servicio = modo switch
        {
            "turno propio" => await ServicioDePrueba.CrearAsync(ConTurnoPropio()),
            "piloto" => await ServicioDePrueba.CrearAsync(Ajustes()),
            _ => await ServicioDePrueba.CrearAsync(),
        };
        var c = await AbrirAsync(servicio, await MapearAsync(servicio));
        var ida = await DevolucionDeEleventaAsync(servicio, c, EstadoEnvioEleventa.Enviada);

        // En el piloto el servicio no hace el corte Z: el que llega es el de la caja sin conexión.
        var corte = modo == "piloto"
            ? await c.Http.PostAsJsonAsync($"api/bandeja/turnos/{c.Turno.Id}/corte-z",
                new CorteContingenciaDto(Ids.Nuevo(), c.Encargado.UsuarioId, new Dictionary<long, int> { [50000] = 1 }, DateTime.UtcNow))
            : await c.Http.PostAsJsonAsync($"api/turnos/{c.Turno.Id}/corte-z", new SolicitudCorteZ(c.Encargado.UsuarioId, 50000, Pin: "2222"));
        Assert.True(corte.IsSuccessStatusCode, await corte.Content.ReadAsStringAsync());

        await using (var db = servicio.Base())
            Assert.Equal([(TipoEnvioEleventa.DevolucionDeEleventa, (Guid?)null), (TipoEnvioEleventa.CierreDeTurno, c.Turno.Id)],
                (await db.EnviosAEleventa.AsNoTracking().OrderBy(e => e.CreadoUtc).ToListAsync()).Select(e => (e.Tipo, e.TurnoId)));
        if (modo != "piloto")
            return;
        await VueltaCompletaAsync(servicio.Fabrica.Services, c);
        await using var revision = servicio.Base();
        var cierre = await revision.EnviosAEleventa.AsNoTracking().SingleAsync(e => e.Tipo == TipoEnvioEleventa.CierreDeTurno);
        Assert.Equal((EstadoEnvioEleventa.PorRevisar, CorteEnElPiloto.NoSeCierraEleventa, 0), (cierre.Estado, cierre.Error, cierre.Intentos));
        Assert.Equal(ida.Id, (await revision.EnviosAEleventa.AsNoTracking().SingleAsync(e => e.Tipo == TipoEnvioEleventa.DevolucionDeEleventa)).Id);
    }

    /// <summary>
    /// N6: un turno del puente que terminó y eleventa no contesta. La vuelta intenta cerrarlo (R-c) y queda «sin red», como con cualquier envío,
    /// sin aviso: el puente ya dice que eleventa no contesta, y un aviso por cada corte de la red parpadearía. Sigue abierto aquí.
    /// </summary>
    [Fact]
    public async Task Sin_red_la_vuelta_no_cierra_el_turno_del_puente_ni_pone_aviso()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync(ConTurnoPropio());
        var c = await AbrirAsync(servicio, await MapearAsync(servicio));
        Guid abierto;
        await using (var db = servicio.Base())
        {
            // Nadie escribió en él: terminó.
            var anotado = await TurnoPropioEnEleventa.ParaEscribirAsync(db, 4, 50000, DateTime.UtcNow.AddHours(-1));
            anotado.TurnoEleventa = 960;
            await db.SaveChangesAsync();
            abierto = anotado.Id;
            Assert.True((await TurnoPropioEnEleventa.ComoVaAsync(db, abierto)).Termino);
        }
        var envios = servicio.Fabrica.Services.GetRequiredService<EnvioVentasEleventa>();

        await VueltaCompletaAsync(servicio.Fabrica.Services, c);

        await using var revision = servicio.Base();
        Assert.Null((await revision.Set<TurnoPropioDeEleventa>().SingleAsync(t => t.Id == abierto)).CerradoUtc);
        Assert.True(envios.SinRedHastaUtc > DateTime.UtcNow, "La vuelta no dejó al puente «sin red».");
        Assert.False(await revision.Avisos.AnyAsync(a => a.Clave == TurnoPropioEnEleventa.ClaveSinCerrar));
    }
}
