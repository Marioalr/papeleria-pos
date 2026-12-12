using System.Diagnostics;
using System.Globalization;
using System.Net.Http.Json;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PapeleriaPos.Eleventa;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Avisos;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Ventas;
using PapeleriaPos.Pruebas.Eleventa;
using PapeleriaPos.Servicio;
using Xunit.Abstractions;
using static PapeleriaPos.Pruebas.Servicio.PilotoDePrueba;
using Caja = PapeleriaPos.Pruebas.Servicio.PilotoDePrueba.Caja;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// Auditoría 2, A11-61: con turno propio, quién cierra cada turno del puente. Un turno del puente es de los turnos del POS que escribieron en él
/// (por el turno del puente de cada envío, sin comparar horas); se cierra cuando ninguno sigue abierto aquí y no falta nada por llegar: con el
/// cierre del último, al final de la vuelta, o antes de abrir otro. Lo de un turno del POS nuevo nunca cae en un turno del puente que ya terminó:
/// va en uno suyo, con su fondo. Cada prueba deja en la salida el cuadro de cada turno de eleventa en cada momento (su fondo, qué cayó en cuál y
/// cuándo se cerró).
/// </summary>
public sealed class TurnoDelPuenteSinQuienLoCierreTests(ITestOutputHelper salida)
{
    private const long FondoDelDia2 = 30000;
    private const long FondoDeLaCaja2 = 20000;

    private static (string, string)[] ConTurnoPropio(ServidorEleventa e) => [.. Ajustes(e, leer: true), ("Eleventa:TurnoPropio", "true")];

    /// <summary>Cuándo abre y vende el día 2 respecto de lo que sube tarde del día 1.</summary>
    public enum Dia2
    {
        DespuesDeLoTardio,
        AbreAntesYVendeDespues,
        YaVendio,
    }

    /// <summary>
    /// Lo de un turno que sube después de su corte (una venta y una entrada que la caja hizo sin conexión): la venta va en un turno del puente suyo,
    /// con fondo 0 (el del día 1 ya está en el primero), que se cierra en esa misma vuelta; la entrada queda por revisar y no cae en ningún turno: en
    /// la tienda pueden pasar días sin que nadie la anote. El día 2 va en un turno suyo, con su fondo. Lo que faltó en el corte del día 1 va en el
    /// turno de su venta; lo que sobró en el del día 2, en el suyo.
    /// </summary>
    [FactConFirebird]
    public Task Lo_que_sube_despues_del_corte_va_en_un_turno_del_puente_suyo_que_se_cierra_en_esa_vuelta() => LoTardioAsync(Dia2.DespuesDeLoTardio);

    /// <summary>El día 2 ya abrió su turno (sin vender) cuando sube lo tardío: no es de ese turno del puente, que se cierra igual; su venta abre otro.</summary>
    [FactConFirebird]
    public Task Si_el_dia_2_abre_antes_de_que_suba_lo_tardio_y_vende_despues_lo_tardio_va_igual_en_un_turno_suyo() => LoTardioAsync(Dia2.AbreAntesYVendeDespues);

    /// <summary>
    /// El día 2 ya vendió cuando sube lo tardío: su turno del puente tiene un turno abierto (el del día 2), así que lo tardío entra ahí; no se abre un
    /// tercero. El corte del POS del día 2 no cambia; en eleventa ese turno espera además el efectivo de esa venta.
    /// </summary>
    [FactConFirebird]
    public Task Si_el_dia_2_ya_vendio_cuando_sube_lo_tardio_entra_en_el_turno_del_puente_del_dia_2() => LoTardioAsync(Dia2.YaVendio);

    private async Task LoTardioAsync(Dia2 dia2Abre)
    {
        await using var e = await TiendaAsync();
        await using var servicio = await ServicioDePrueba.CrearAsync(ConTurnoPropio(e.Servidor));
        var cuadro = new Cuadro(e, servicio);
        try
        {
            var dia1 = await AbrirAsync(servicio, await MapearAsync(servicio));
            await EsperarPrimeraLecturaAsync(dia1);

            // Día 1, el único turno abierto: una venta en línea y su corte (le faltaron $25: fondo 500 + 9, contó 484). Su cierre cierra el
            // turno del puente.
            var delDia1 = await CobrarAsync(dia1);
            cuadro.Nombrar(delDia1, "venta en línea del día 1");
            Assert.Equal(0, (await MandarAsync(dia1)).PorRevisar);
            Assert.Equal(-2500, (await Leer<CorteDto>(await CorteZAsync(dia1, 48400))).DiferenciaCentavos);
            Assert.Equal(0, (await MandarAsync(dia1)).PorRevisar);
            await cuadro.TomarAsync("tras el corte del día 1");
            Assert.Equal(0, await cuadro.AbiertosAsync());

            Caja? dia2 = null;
            TicketDto? delDia2 = null;
            if (dia2Abre != Dia2.DespuesDeLoTardio)
            {
                dia2 = await OtroTurnoAsync(dia1);
                if (dia2Abre == Dia2.YaVendio)
                {
                    delDia2 = await CobrarAsync(dia2);
                    cuadro.Nombrar(delDia2, "venta del día 2");
                    Assert.Equal(0, (await MandarAsync(dia2)).PorRevisar);
                    await cuadro.TomarAsync("tras la venta del día 2");
                }
            }

            // Lo de ese turno que sube después de su corte, como lo sube la caja al volver la red: una venta y una entrada de $50.
            var tardia = await VentaSinConexionAsync(dia1);
            cuadro.Nombrar(tardia, "venta del día 1 que subió después del corte");
            await MovimientoSinConexionAsync(dia1, PapeleriaPos.Nucleo.Turnos.TipoMovimientoCaja.Entrada, 5000);
            var trasLoTardio = await VueltaCompletaAsync(servicio.Fabrica.Services, dia1);
            Assert.Equal((0, 1), (trasLoTardio.Pendientes, trasLoTardio.PorRevisar));
            // La entrada no va sola a eleventa: queda por revisar para anotarla allá a mano (VentasParaEleventa.ArmarMovimiento); la venta
            // sí va sola. Nadie la marca: en la tienda puede quedar así días, y los turnos de eleventa tienen que salir bien sin eso.
            await using (var db = servicio.Base())
            {
                var porRevisar = await db.EnviosAEleventa.AsNoTracking().SingleAsync(x => x.Estado == EstadoEnvioEleventa.PorRevisar);
                Assert.Equal(TipoEnvioEleventa.MovimientoDeCaja, porRevisar.Tipo);
                Assert.StartsWith("Llegó cuando su turno ya tenía corte", porRevisar.Error);
            }
            await cuadro.TomarAsync("tras subir lo del día 1 después de su corte");
            var abiertosTrasLoTardio = await cuadro.AbiertosAsync();

            dia2 ??= await OtroTurnoAsync(dia1);
            if (delDia2 is null)
            {
                delDia2 = await CobrarAsync(dia2);
                cuadro.Nombrar(delDia2, "venta del día 2");
                Assert.Equal(1, (await MandarAsync(dia2)).PorRevisar);
                await cuadro.TomarAsync("tras la venta del día 2");
            }
            // Al día 2 le sobraron $5: fondo 300 + 9 de su venta, contó 314 (lo tardío es del día 1: no cuenta en este corte).
            Assert.Equal(500, (await Leer<CorteDto>(await CorteZAsync(dia2, FondoDelDia2 + 900 + 500))).DiferenciaCentavos);
            var envios = await VueltaCompletaAsync(servicio.Fabrica.Services, dia2);
            Assert.Equal((0, 1), (envios.Pendientes, envios.PorRevisar));
            await cuadro.TomarAsync("tras el corte del día 2");
            cuadro.Completo = true;

            var turnos = await cuadro.TurnosAsync();
            var (a, c) = (turnos[0].Id, turnos[^1].Id);
            // Fondos: el del día 1, 0 en el de lo tardío (si tiene uno suyo) y el del día 2.
            Assert.Equal(dia2Abre == Dia2.YaVendio ? new[] { 500m, 300m } : new[] { 500m, 0m, 300m }, turnos.Select(t => t.Fondo));
            Assert.Equal(a, await cuadro.TurnoDeAsync(delDia1.VentaId!.Value));
            Assert.Equal(dia2Abre == Dia2.YaVendio ? c : turnos[1].Id, await cuadro.TurnoDeAsync(tardia));
            Assert.Equal(c, await cuadro.TurnoDeAsync(delDia2.VentaId!.Value));
            // Lo que faltó el día 1, en el turno de su venta; lo que sobró el día 2, en el suyo; la entrada por revisar, en ninguno.
            Assert.Equal([(a, "Salida", 25m), (c, "Entrada", 5m)], await cuadro.MovimientosAsync());
            // Todos cerrados; el de lo tardío, en la vuelta en que subió (antes de que vendiera el día 2).
            Assert.All(turnos, t => Assert.True(t.Cerrado, $"El turno {t.Id} de eleventa quedó abierto."));
            Assert.Equal(dia2Abre == Dia2.YaVendio ? 1 : 0, abiertosTrasLoTardio);
        }
        finally
        {
            await cuadro.EscribirAsync(salida);
        }
    }

    /// <summary>
    /// Sin nada que suba tarde: el puente va atrasado (la red o eleventa caídos en la noche, o la bandeja detrás de otra cosa) y el día 2 abre su
    /// turno y vende antes de que llegue a eleventa el cierre del día 1. En orden: la venta del día 1 abre su turno del puente, su cierre lo cierra
    /// con lo que faltó, y la venta del día 2 abre otro, con su fondo.
    /// </summary>
    [FactConFirebird]
    public async Task Si_el_puente_va_atrasado_y_el_dia_2_abre_antes_de_que_llegue_el_cierre_del_dia_1_lo_del_dia_2_va_en_un_turno_suyo()
    {
        await using var e = await TiendaAsync();
        await using var servicio = await ServicioDePrueba.CrearAsync(ConTurnoPropio(e.Servidor));
        var cuadro = new Cuadro(e, servicio);
        try
        {
            var dia1 = await AbrirAsync(servicio, await MapearAsync(servicio));
            await EsperarPrimeraLecturaAsync(dia1);

            // Mientras la prueba tiene el candado de la bandeja, el puente no manda nada: el cobro no espera y el corte solo lo despierta.
            TicketDto delDia1, delDia2;
            Caja dia2;
            using (await CandadoAsync(servicio))
            {
                delDia1 = await CobrarAsync(dia1);
                cuadro.Nombrar(delDia1, "venta del día 1");
                Assert.Equal(-2500, (await Leer<CorteDto>(await CorteZAsync(dia1, 48400))).DiferenciaCentavos);
                dia2 = await OtroTurnoAsync(dia1);
                delDia2 = await CobrarAsync(dia2);
                cuadro.Nombrar(delDia2, "venta del día 2");
                var enEspera = await EnviosAsync(dia1);
                Assert.Equal([TipoEnvioEleventa.Venta, TipoEnvioEleventa.CierreDeTurno, TipoEnvioEleventa.Venta], enEspera.PorAtender.Select(x => x.Tipo));
                Assert.All(enEspera.PorAtender, x => Assert.Equal(EstadoEnvioEleventa.Pendiente, x.Estado));
            }
            await cuadro.TomarAsync("mientras el puente iba atrasado");

            // El puente se pone al día, en orden: la venta del día 1, el cierre del día 1 y la venta del día 2.
            Assert.Equal(0, (await MandarAsync(dia2)).PorRevisar);
            await cuadro.TomarAsync("al ponerse al día");
            Assert.Equal(0, (await Leer<CorteDto>(await CorteZAsync(dia2, FondoDelDia2 + 900))).DiferenciaCentavos);
            var envios = await VueltaCompletaAsync(servicio.Fabrica.Services, dia2);
            Assert.Equal((0, 0), (envios.Pendientes, envios.PorRevisar));
            await cuadro.TomarAsync("tras el corte del día 2");
            cuadro.Completo = true;

            var turnos = await cuadro.TurnosAsync();
            Assert.Equal([500m, 300m], turnos.Select(t => t.Fondo));
            Assert.Equal(turnos[0].Id, await cuadro.TurnoDeAsync(delDia1.VentaId!.Value));
            Assert.Equal(turnos[1].Id, await cuadro.TurnoDeAsync(delDia2.VentaId!.Value));
            Assert.Equal([(turnos[0].Id, "Salida", 25m)], await cuadro.MovimientosAsync());
            Assert.All(turnos, t => Assert.True(t.Cerrado, $"El turno {t.Id} de eleventa quedó abierto."));
        }
        finally
        {
            await cuadro.EscribirAsync(salida);
        }
    }

    /// <summary>
    /// Con el puente caído todo el día (la bandeja no manda nada hasta después del corte): la primera venta abre el turno del puente con el fondo del
    /// turno (nada suyo había llegado a eleventa), entran sus ventas, y su cierre lo cierra con lo que faltó.
    /// </summary>
    [FactConFirebird]
    public async Task Con_el_puente_caido_todo_el_dia_su_turno_del_puente_lleva_su_fondo_y_sus_ventas_y_su_cierre_lo_cierra()
    {
        await using var e = await TiendaAsync();
        await using var servicio = await ServicioDePrueba.CrearAsync(ConTurnoPropio(e.Servidor));
        var cuadro = new Cuadro(e, servicio);
        try
        {
            var dia1 = await AbrirAsync(servicio, await MapearAsync(servicio));
            await EsperarPrimeraLecturaAsync(dia1);
            using (await CandadoAsync(servicio))
            {
                cuadro.Nombrar(await CobrarAsync(dia1), "primera venta");
                cuadro.Nombrar(await CobrarAsync(dia1, plumas: 2), "segunda venta");
                // Fondo 500 + 9 + 18; contó 502.
                Assert.Equal(-2500, (await Leer<CorteDto>(await CorteZAsync(dia1, 50000 + 900 + 1800 - 2500))).DiferenciaCentavos);
            }

            var envios = await VueltaCompletaAsync(servicio.Fabrica.Services, dia1);
            Assert.Equal((0, 0), (envios.Pendientes, envios.PorRevisar));
            await cuadro.TomarAsync("al volver el puente");
            cuadro.Completo = true;

            var turno = Assert.Single(await cuadro.TurnosAsync());
            Assert.Equal((500m, 2, true), (turno.Fondo, turno.Ventas, turno.Cerrado));
            Assert.Equal([(turno.Id, "Salida", 25m)], await cuadro.MovimientosAsync());
        }
        finally
        {
            await cuadro.EscribirAsync(salida);
        }
    }

    /// <summary>
    /// Dos cajas, y eleventa rechaza una venta de la caja 1 (una restricción de la base que el puente no conoce): lo que sigue de la caja 1, su
    /// cierre incluido, espera detrás. La caja 2 abre después y vende: no espera; comparte el turno del puente de la caja 1, que sigue esperando
    /// lo suyo. Al quitar la restricción entra lo de la caja 1, y lo que le faltó queda en ese turno, que sigue abierto por la caja 2. Lo cierra el
    /// corte de la caja 2, el último de sus turnos.
    /// </summary>
    [FactConFirebird]
    public async Task Con_lo_de_una_caja_detenido_la_otra_comparte_su_turno_del_puente_y_lo_cierra_el_ultimo_corte()
    {
        await using var e = await TiendaAsync();
        await e.EjecutarAsync("ALTER TABLE VENTATICKETS ADD CONSTRAINT CK_DE_LA_PRUEBA CHECK (TOTAL IS NULL OR TOTAL < 20)");
        await using var servicio = await ServicioDePrueba.CrearAsync(ConTurnoPropio(e.Servidor));
        var cuadro = new Cuadro(e, servicio);
        try
        {
            var caja1 = await AbrirAsync(servicio, await MapearAsync(servicio));
            await EsperarPrimeraLecturaAsync(caja1);
            var chica = await CobrarAsync(caja1);
            cuadro.Nombrar(chica, "venta chica de la caja 1");
            Assert.Equal(0, (await MandarAsync(caja1)).PorRevisar);
            var rechazada = await CobrarAsync(caja1, plumas: 3);
            cuadro.Nombrar(rechazada, "venta de la caja 1 que eleventa rechaza");
            await EsperarAsync(() => EnvioDeAsync(servicio, rechazada), x => x.Intentos >= 1 && x.Error is not null);
            // Fondo 500 + 9 + 27; contó 511.
            Assert.Equal(-2500, (await Leer<CorteDto>(await CorteZAsync(caja1, 50000 + 900 + 2700 - 2500))).DiferenciaCentavos);

            var caja2 = await OtraCajaAsync(servicio, caja1);
            var deLaCaja2 = await CobrarAsync(caja2);
            cuadro.Nombrar(deLaCaja2, "venta de la caja 2");
            // Una vuelta que empiece después del cobro: si ya iba una al cobrar, no la trae (y el cobro no despierta otra).
            await VueltaCompletaAsync(servicio.Fabrica.Services, caja2);
            Assert.Equal(EstadoEnvioEleventa.Enviada, (await EnvioDeAsync(servicio, deLaCaja2)).Estado);
            await cuadro.TomarAsync("con lo de la caja 1 detenido");

            // La de la caja 2 fue en la vuelta (compartir un turno del puente que espera lo de otro turno no va al cobrar) y entró en ese turno.
            Assert.Null(deLaCaja2.FolioEleventa);
            Assert.Equal(EstadoEnvioEleventa.Pendiente, (await EnvioDeAsync(servicio, rechazada)).Estado);
            var a = Assert.Single(await cuadro.TurnosAsync());
            Assert.False(a.Cerrado);
            Assert.Equal(a.Id, await cuadro.TurnoDeAsync(chica.VentaId!.Value));
            Assert.Equal(a.Id, await cuadro.TurnoDeAsync(deLaCaja2.VentaId!.Value));

            await e.EjecutarAsync("ALTER TABLE VENTATICKETS DROP CONSTRAINT CK_DE_LA_PRUEBA");
            var envios = await VueltaCompletaAsync(servicio.Fabrica.Services, caja1);
            Assert.Equal((0, 0), (envios.Pendientes, envios.PorRevisar));
            await cuadro.TomarAsync("al quitar la restricción");
            a = Assert.Single(await cuadro.TurnosAsync());
            Assert.False(a.Cerrado, "El cierre de la caja 1 cerró el turno del puente con la caja 2 abierta.");
            Assert.Equal(a.Id, await cuadro.TurnoDeAsync(rechazada.VentaId!.Value));
            Assert.Equal([(a.Id, "Salida", 25m)], await cuadro.MovimientosAsync());

            // La caja 2 cuadra: 200 + 9.
            Assert.Equal(0, (await Leer<CorteDto>(await CorteZAsync(caja2, FondoDeLaCaja2 + 900))).DiferenciaCentavos);
            envios = await VueltaCompletaAsync(servicio.Fabrica.Services, caja2);
            Assert.Equal((0, 0), (envios.Pendientes, envios.PorRevisar));
            await cuadro.TomarAsync("tras el corte de la caja 2");
            cuadro.Completo = true;
            a = Assert.Single(await cuadro.TurnosAsync());
            Assert.Equal((500m, 3, true), (a.Fondo, a.Ventas, a.Cerrado));
            Assert.Equal([(a.Id, "Salida", 25m)], await cuadro.MovimientosAsync());
        }
        finally
        {
            await cuadro.EscribirAsync(salida);
        }
    }

    /// <summary>
    /// La caja 1 vendió en línea y cortó sin conexión en la noche; su corte sube en la mañana, cuando la caja 2 ya abrió. Si la caja 2 vende antes de
    /// que suba ese corte, aquí la caja 1 sigue abierta: lo de la caja 2 entra en ese turno del puente (no se distingue de una caja 1 que de verdad
    /// siguiera abierta), lo que faltó en la caja 1 queda ahí una vez, y lo cierra el corte de la caja 2. En eleventa queda un turno de dos días con el
    /// fondo de quien lo abrió.
    /// </summary>
    [FactConFirebird]
    public Task Si_otra_caja_vende_antes_de_que_suba_un_corte_sin_conexion_comparte_su_turno_del_puente() => CorteSinConexionAsync(vendeAntes: true);

    /// <summary>Si el corte sin conexión de la caja 1 sube antes de que la caja 2 venda, cierra el turno del puente; la caja 2 abre otro con su fondo.</summary>
    [FactConFirebird]
    public Task Si_el_corte_sin_conexion_sube_antes_de_que_otra_caja_venda_cierra_el_turno_del_puente() => CorteSinConexionAsync(vendeAntes: false);

    private async Task CorteSinConexionAsync(bool vendeAntes)
    {
        await using var e = await TiendaAsync();
        await using var servicio = await ServicioDePrueba.CrearAsync(ConTurnoPropio(e.Servidor));
        var cuadro = new Cuadro(e, servicio);
        try
        {
            var caja1 = await AbrirAsync(servicio, await MapearAsync(servicio));
            await EsperarPrimeraLecturaAsync(caja1);
            var deLaCaja1 = await CobrarAsync(caja1);
            cuadro.Nombrar(deLaCaja1, "venta en línea de la caja 1");
            Assert.Equal(0, (await MandarAsync(caja1)).PorRevisar);
            var caja2 = await OtraCajaAsync(servicio, caja1);

            TicketDto? deLaCaja2 = null;
            if (vendeAntes)
            {
                deLaCaja2 = await CobrarAsync(caja2);
                Assert.Equal(0, (await MandarAsync(caja2)).PorRevisar);
            }
            // El corte que la caja 1 hizo sin conexión en la noche (fondo 500 + 9; contó 484) sube ahora.
            var subida = await caja1.Http.PostAsJsonAsync($"api/bandeja/turnos/{caja1.Turno.Id}/corte-z",
                new CorteContingenciaDto(Ids.Nuevo(), caja1.Encargado.UsuarioId, null, DateTime.UtcNow.AddHours(-8), ContadoCentavos: 48400));
            Assert.True(subida.IsSuccessStatusCode, await subida.Content.ReadAsStringAsync());
            var trasElCorte = await VueltaCompletaAsync(servicio.Fabrica.Services, caja1);
            Assert.Equal((0, 0), (trasElCorte.Pendientes, trasElCorte.PorRevisar));
            await cuadro.TomarAsync("al subir el corte de la caja 1");
            // Con la caja 2 escrita en él, el turno del puente sigue abierto; si no, ese cierre lo cerró.
            Assert.Equal(vendeAntes ? 1 : 0, await cuadro.AbiertosAsync());
            if (deLaCaja2 is null)
            {
                deLaCaja2 = await CobrarAsync(caja2);
                Assert.Equal(0, (await MandarAsync(caja2)).PorRevisar);
            }
            cuadro.Nombrar(deLaCaja2, "venta de la caja 2");

            // La caja 2 cuadra: 200 + 9.
            Assert.Equal(0, (await Leer<CorteDto>(await CorteZAsync(caja2, FondoDeLaCaja2 + 900))).DiferenciaCentavos);
            var envios = await VueltaCompletaAsync(servicio.Fabrica.Services, caja2);
            Assert.Equal((0, 0), (envios.Pendientes, envios.PorRevisar));
            await cuadro.TomarAsync("tras el corte de la caja 2");
            cuadro.Completo = true;

            var turnos = await cuadro.TurnosAsync();
            Assert.Equal(vendeAntes ? new[] { 500m } : new[] { 500m, 200m }, turnos.Select(t => t.Fondo));
            Assert.Equal(turnos[0].Id, await cuadro.TurnoDeAsync(deLaCaja1.VentaId!.Value));
            Assert.Equal(turnos[^1].Id, await cuadro.TurnoDeAsync(deLaCaja2.VentaId!.Value));
            Assert.Equal([(turnos[0].Id, "Salida", 25m)], await cuadro.MovimientosAsync());
            Assert.All(turnos, t => Assert.True(t.Cerrado, $"El turno {t.Id} de eleventa quedó abierto."));
        }
        finally
        {
            await cuadro.EscribirAsync(salida);
        }
    }

    /// <summary>
    /// F2, cortado entre cerrar en eleventa un turno del puente que terminó y anotarlo aquí: aquí sigue abierto. La venta del día 2 ve que terminó y
    /// va en la vuelta (al cobrar solo va lo que es una escritura), que lo cierra (allá ya no está abierto: no escribe nada, ni otra vez la hora del
    /// cierre ni ningún movimiento) y abre otro con el fondo del día 2. Luego, cortado entre abrir ese y anotar su número: tras reiniciar el servicio
    /// se reconoce por su hora y no se abre otro.
    /// </summary>
    [FactConFirebird]
    public async Task Cortado_a_media_vuelta_no_se_cierra_dos_veces_ni_se_abre_otro_de_mas()
    {
        await using var e = await TiendaAsync();
        var ajustes = ConTurnoPropio(e.Servidor);
        await using var servicio = await ServicioDePrueba.CrearAsync(ajustes);
        var cuadro = new Cuadro(e, servicio);
        try
        {
            var dia1 = await AbrirAsync(servicio, await MapearAsync(servicio));
            await EsperarPrimeraLecturaAsync(dia1);
            cuadro.Nombrar(await CobrarAsync(dia1), "venta del día 1");
            Assert.Equal(0, (await MandarAsync(dia1)).PorRevisar);
            Assert.Equal(-2500, (await Leer<CorteDto>(await CorteZAsync(dia1, 48400))).DiferenciaCentavos);
            Assert.Equal(0, (await VueltaCompletaAsync(servicio.Fabrica.Services, dia1)).Pendientes);
            var antes = Assert.Single(await cuadro.TurnosAsync());
            Assert.True(antes.Cerrado);
            var movimientosAntes = await cuadro.MovimientosAsync();
            await using (var db = servicio.Base())
            {
                (await db.Set<TurnoPropioDeEleventa>().SingleAsync()).CerradoUtc = null;
                await db.SaveChangesAsync();
            }

            var dia2 = await OtroTurnoAsync(dia1);
            var delDia2 = await CobrarAsync(dia2);
            cuadro.Nombrar(delDia2, "venta del día 2");
            Assert.Null(delDia2.FolioEleventa);
            Assert.Equal(0, (await VueltaCompletaAsync(servicio.Fabrica.Services, dia2)).Pendientes);
            await cuadro.TomarAsync("tras la venta del día 2");
            var turnos = await cuadro.TurnosAsync();
            Assert.Equal([500m, 300m], turnos.Select(t => t.Fondo));
            Assert.Equal(antes.Termino, turnos[0].Termino);
            Assert.Equal(movimientosAntes, await cuadro.MovimientosAsync());
            Assert.Equal(turnos[1].Id, await cuadro.TurnoDeAsync(delDia2.VentaId!.Value));
            await using (var db = servicio.Base())
            {
                var anotados = await db.Set<TurnoPropioDeEleventa>().OrderBy(t => t.InicioUtc).ToListAsync();
                Assert.Equal(2, anotados.Count);
                Assert.NotNull(anotados[0].CerradoUtc);
                Assert.Equal(turnos[1].Id, anotados[1].TurnoEleventa);
                anotados[1].TurnoEleventa = null;
                await db.SaveChangesAsync();
            }

            await servicio.Fabrica.DisposeAsync();
            await using var reiniciado = new FabricaDePrueba(b =>
            {
                b.UseSetting("ConnectionStrings:Pos", $"Data Source={servicio.Ruta};Pooling=False").UseSetting("Respaldos:Activo", "false").UseSetting("Telegram:Activo", "false");
                foreach (var (clave, valor) in ajustes)
                    b.UseSetting(clave, valor);
            });
            var despues = dia2 with { Http = reiniciado.CreateClient() };
            var otraDelDia2 = await CobrarAsync(despues);
            cuadro.Nombrar(otraDelDia2, "otra venta del día 2, tras reiniciar");
            Assert.Equal(0, (await MandarAsync(despues)).PorRevisar);
            Assert.Equal(0, (await Leer<CorteDto>(await CorteZAsync(despues, FondoDelDia2 + 1800))).DiferenciaCentavos);
            Assert.Equal(0, (await VueltaCompletaAsync(reiniciado.Services, despues)).Pendientes);
            await cuadro.TomarAsync("tras el corte del día 2");
            cuadro.Completo = true;

            turnos = await cuadro.TurnosAsync();
            Assert.Equal([500m, 300m], turnos.Select(t => t.Fondo));
            Assert.Equal(turnos[1].Id, await cuadro.TurnoDeAsync(otraDelDia2.VentaId!.Value));
            Assert.All(turnos, t => Assert.True(t.Cerrado, $"El turno {t.Id} de eleventa quedó abierto."));
            await using (var db = servicio.Base())
                Assert.Equal(turnos[1].Id, (await db.Set<TurnoPropioDeEleventa>().OrderBy(t => t.InicioUtc).LastAsync()).TurnoEleventa);
        }
        finally
        {
            await cuadro.EscribirAsync(salida);
        }
    }

    /// <summary>
    /// Eleventa no deja cerrar el turno del puente de lo tardío (una restricción de la base que el puente no conoce): la vuelta lo dice con un aviso
    /// del módulo Eleventa. La venta del día 2 espera, pendiente y con el porqué, sin contar como intento ni quedar por revisar: no es un rechazo de
    /// ella. Al quitar la restricción, la vuelta cierra ese turno, abre otro con el fondo del día 2, la venta entra y el aviso se quita solo.
    /// </summary>
    [FactConFirebird]
    public async Task Si_eleventa_no_deja_cerrar_el_turno_del_puente_lo_dice_un_aviso_y_lo_del_dia_2_espera_sin_quedar_por_revisar()
    {
        await using var e = await TiendaAsync();
        await using var servicio = await ServicioDePrueba.CrearAsync(ConTurnoPropio(e.Servidor));
        var cuadro = new Cuadro(e, servicio);
        try
        {
            var dia1 = await AbrirAsync(servicio, await MapearAsync(servicio));
            await EsperarPrimeraLecturaAsync(dia1);
            cuadro.Nombrar(await CobrarAsync(dia1), "venta del día 1");
            Assert.Equal(0, (await MandarAsync(dia1)).PorRevisar);
            Assert.Equal(-2500, (await Leer<CorteDto>(await CorteZAsync(dia1, 48400))).DiferenciaCentavos);
            Assert.Equal(0, (await VueltaCompletaAsync(servicio.Fabrica.Services, dia1)).Pendientes);
            var a = Assert.Single(await cuadro.TurnosAsync()).Id;
            await e.EjecutarAsync($"ALTER TABLE TURNOS ADD CONSTRAINT CK_DE_LA_PRUEBA CHECK (TERMINO_EN IS NULL OR ID <= {a})");

            var tardia = await VentaSinConexionAsync(dia1);
            cuadro.Nombrar(tardia, "venta del día 1 que subió después del corte");
            Assert.Equal(0, (await VueltaCompletaAsync(servicio.Fabrica.Services, dia1)).Pendientes);
            await cuadro.TomarAsync("con eleventa sin dejar cerrar");
            Assert.Equal([500m, 0m], (await cuadro.TurnosAsync()).Select(t => t.Fondo));
            Assert.Equal(1, await cuadro.AbiertosAsync());
            var aviso = await AvisoAsync(servicio);
            Assert.NotNull(aviso);
            Assert.Equal((TurnoPropioEnEleventa.SinCerrarTitulo, TurnoPropioEnEleventa.SinCerrar(LectorEleventa.ContestoConError)), (aviso.Titulo, aviso.Texto));

            var dia2 = await OtroTurnoAsync(dia1);
            var delDia2 = await CobrarAsync(dia2);
            cuadro.Nombrar(delDia2, "venta del día 2");
            // Una vuelta que empiece después del cobro: si ya iba una al cobrar, no la trae (y el cobro no despierta otra).
            await VueltaCompletaAsync(servicio.Fabrica.Services, dia2);
            var esperando = await EnvioDeAsync(servicio, delDia2);
            Assert.Equal((EstadoEnvioEleventa.Pendiente, 0, TurnoPropioEnEleventa.AntesCerrar(LectorEleventa.ContestoConError)),
                (esperando.Estado, esperando.Intentos, esperando.Error));
            Assert.Null(delDia2.FolioEleventa);

            await e.EjecutarAsync("ALTER TABLE TURNOS DROP CONSTRAINT CK_DE_LA_PRUEBA");
            var envios = await VueltaCompletaAsync(servicio.Fabrica.Services, dia2);
            Assert.Equal((0, 0), (envios.Pendientes, envios.PorRevisar));
            await cuadro.TomarAsync("al quitar la restricción");
            cuadro.Completo = true;
            var turnos = await cuadro.TurnosAsync();
            Assert.Equal([500m, 0m, 300m], turnos.Select(t => t.Fondo));
            Assert.True(turnos[1].Cerrado);
            Assert.Equal(turnos[1].Id, await cuadro.TurnoDeAsync(tardia));
            Assert.Equal(turnos[2].Id, await cuadro.TurnoDeAsync(delDia2.VentaId!.Value));
            Assert.Null(await AvisoAsync(servicio));
        }
        finally
        {
            await cuadro.EscribirAsync(salida);
        }
    }

    /// <summary>
    /// Un turno del puente que terminó y aquí sigue abierto (se cortó tras cerrarlo allá), y alguien abrió eleventa en esa caja: la vuelta no lo cierra
    /// (allá hay un turno que no es del puente) y lo dice el aviso. Cuando ese turno se corta en eleventa, la vuelta ve que el del puente ya no está
    /// abierto allá, lo da por cerrado sin escribir nada y quita el aviso.
    /// </summary>
    [FactConFirebird]
    public async Task Con_un_turno_ajeno_abierto_en_la_caja_la_vuelta_no_cierra_el_turno_del_puente_y_lo_dice_hasta_que_se_cierra()
    {
        await using var e = await TiendaAsync();
        await using var servicio = await ServicioDePrueba.CrearAsync(ConTurnoPropio(e.Servidor));
        var cuadro = new Cuadro(e, servicio);
        try
        {
            var dia1 = await AbrirAsync(servicio, await MapearAsync(servicio));
            await EsperarPrimeraLecturaAsync(dia1);
            cuadro.Nombrar(await CobrarAsync(dia1), "venta del día 1");
            Assert.Equal(0, (await MandarAsync(dia1)).PorRevisar);
            Assert.Equal(-2500, (await Leer<CorteDto>(await CorteZAsync(dia1, 48400))).DiferenciaCentavos);
            Assert.Equal(0, (await VueltaCompletaAsync(servicio.Fabrica.Services, dia1)).Pendientes);
            var delPuente = Assert.Single(await cuadro.TurnosAsync());
            await using (var db = servicio.Base())
            {
                (await db.Set<TurnoPropioDeEleventa>().SingleAsync()).CerradoUtc = null;
                await db.SaveChangesAsync();
            }
            // Como lo abre eleventa: se entra a la caja y el turno empieza minutos después, al capturar el fondo (con la misma hora de entrada y
            // desde esta PC sería uno que abrió el puente y la base del POS olvidó, y se adoptaría: A11-51). Y minutos después del turno del
            // puente: en la tienda, horas; uno que empieza en el mismo segundo se toma por él.
            var inicio = HoraLocal(0).AddMinutes(2);
            var ajeno = await e.AbrirCajaAsync(4, cajero: 7, inicio, fondo: 0);
            await e.EjecutarAsync("UPDATE CAJAS SET ULTIMO_INGRESO = @ingreso WHERE ID = 4", ("ingreso", inicio.AddMinutes(-3)));

            await VueltaCompletaAsync(servicio.Fabrica.Services, dia1);
            await cuadro.TomarAsync("con el turno ajeno abierto");
            var aviso = await AvisoAsync(servicio);
            Assert.NotNull(aviso);
            Assert.Equal(TurnoPropioEnEleventa.SinCerrar(TurnoPropioEnEleventa.TurnoAjeno(4, inicio)), aviso.Texto);
            await using (var db = servicio.Base())
                Assert.Null((await db.Set<TurnoPropioDeEleventa>().SingleAsync()).CerradoUtc);

            await e.CortarAsync(ajeno, inicio.AddMinutes(5));
            await VueltaCompletaAsync(servicio.Fabrica.Services, dia1);
            await cuadro.TomarAsync("tras cortar el turno ajeno");
            cuadro.Completo = true;
            Assert.Null(await AvisoAsync(servicio));
            await using (var db = servicio.Base())
                Assert.NotNull((await db.Set<TurnoPropioDeEleventa>().SingleAsync()).CerradoUtc);
            Assert.Equal(delPuente.Termino, (await cuadro.TurnosAsync())[0].Termino);
        }
        finally
        {
            await cuadro.EscribirAsync(salida);
        }
    }

    /// <summary>
    /// Q1: con el reloj del servicio casi quieto (la vigésima parte de la hora de verdad), lo tardío abre un turno del puente y, en la misma vuelta,
    /// la venta del día 2 lo cierra y abre otro que empieza 3 s después, más adelante que el reloj. Nada depende de esas horas: la vuelta no cierra el
    /// del día 2, su otra venta entra en él (no se abre un cuarto) y su corte anota lo que sobró ahí y lo cierra.
    /// </summary>
    [FactConFirebird]
    public async Task Con_el_reloj_casi_quieto_lo_del_dia_2_va_en_su_turno_del_puente_aunque_empiece_despues_de_la_hora()
    {
        await using var e = await TiendaAsync();
        var reloj = new RelojLento();
        await using var servicio = await ServicioDePrueba.CrearAsync(s =>
        {
            s.RemoveAll<TimeProvider>();
            s.AddSingleton<TimeProvider>(reloj);
        }, ConTurnoPropio(e.Servidor));
        var cuadro = new Cuadro(e, servicio);
        try
        {
            var dia1 = await AbrirAsync(servicio, await MapearAsync(servicio));
            await EsperarPrimeraLecturaAsync(dia1);
            cuadro.Nombrar(await CobrarAsync(dia1), "venta del día 1");
            Assert.Equal(0, (await MandarAsync(dia1)).PorRevisar);
            Assert.Equal(-2500, (await Leer<CorteDto>(await CorteZAsync(dia1, 48400))).DiferenciaCentavos);
            Assert.Equal(0, (await VueltaCompletaAsync(servicio.Fabrica.Services, dia1)).Pendientes);
            var dia2 = await OtroTurnoAsync(dia1);

            Guid tardia;
            TicketDto delDia2;
            using (await CandadoAsync(servicio))
            {
                tardia = await VentaSinConexionAsync(dia1, reloj.GetUtcNow().UtcDateTime);
                cuadro.Nombrar(tardia, "venta del día 1 que subió después del corte");
                delDia2 = await CobrarAsync(dia2);
                cuadro.Nombrar(delDia2, "venta del día 2");
            }
            Assert.Equal(0, (await VueltaCompletaAsync(servicio.Fabrica.Services, dia2)).Pendientes);
            await cuadro.TomarAsync("tras la vuelta de lo tardío y el día 2");
            await using (var db = servicio.Base())
            {
                var delDia2EnElPuente = await TurnoPropioEnEleventa.AbiertoAsync(db, CajaEleventa);
                Assert.NotNull(delDia2EnElPuente);
                Assert.True(delDia2EnElPuente.InicioUtc > reloj.GetUtcNow().UtcDateTime, "El turno del puente del día 2 no quedó adelante del reloj.");
            }

            var otraDelDia2 = await CobrarAsync(dia2);
            cuadro.Nombrar(otraDelDia2, "otra venta del día 2");
            Assert.Equal(0, (await VueltaCompletaAsync(servicio.Fabrica.Services, dia2)).Pendientes);
            // Le sobraron $5: 300 + 9 + 9, contó 323.
            Assert.Equal(500, (await Leer<CorteDto>(await CorteZAsync(dia2, FondoDelDia2 + 1800 + 500))).DiferenciaCentavos);
            Assert.Equal(0, (await VueltaCompletaAsync(servicio.Fabrica.Services, dia2)).Pendientes);
            await cuadro.TomarAsync("tras el corte del día 2");
            cuadro.Completo = true;

            var turnos = await cuadro.TurnosAsync();
            Assert.Equal([500m, 0m, 300m], turnos.Select(t => t.Fondo));
            Assert.Equal(turnos[1].Id, await cuadro.TurnoDeAsync(tardia));
            Assert.Equal(turnos[2].Id, await cuadro.TurnoDeAsync(delDia2.VentaId!.Value));
            Assert.Equal(turnos[2].Id, await cuadro.TurnoDeAsync(otraDelDia2.VentaId!.Value));
            Assert.Equal([(turnos[0].Id, "Salida", 25m), (turnos[2].Id, "Entrada", 5m)], await cuadro.MovimientosAsync());
            Assert.All(turnos, t => Assert.True(t.Cerrado, $"El turno {t.Id} de eleventa quedó abierto."));
        }
        finally
        {
            await cuadro.EscribirAsync(salida);
        }
    }

    /// <summary>
    /// Q2, al cobrar: va ya lo que es una sola escritura (abrir el turno del puente con la venta, escribir en el del turno, o en uno que tiene abierto un
    /// turno de otra caja). Lo que comparte un turno del puente cuyos turnos ya cortaron pero que espera el cierre de uno (eleventa no lo deja anotar)
    /// va en la vuelta, sin contar como intento, y entra ahí.
    /// </summary>
    [FactConFirebird]
    public async Task Al_cobrar_va_lo_que_es_una_escritura_y_lo_que_comparte_un_turno_del_puente_que_espera_va_en_la_vuelta()
    {
        await using var e = await TiendaAsync();
        await using var servicio = await ServicioDePrueba.CrearAsync(ConTurnoPropio(e.Servidor));
        var cuadro = new Cuadro(e, servicio);
        try
        {
            var caja1 = await AbrirAsync(servicio, await MapearAsync(servicio));
            await EsperarPrimeraLecturaAsync(caja1);
            var caja2 = await OtraCajaAsync(servicio, caja1);
            async Task<TicketDto> AlCobrarAsync(Caja c, string nombre)
            {
                // Que no vaya ninguna vuelta: el cobro no espera si la bandeja está ocupada.
                await VueltaCompletaAsync(servicio.Fabrica.Services, c);
                var ticket = await CobrarAsync(c);
                cuadro.Nombrar(ticket, nombre);
                return ticket;
            }

            Assert.NotNull((await AlCobrarAsync(caja1, "primera venta de la caja 1: abre el turno del puente")).FolioEleventa);
            Assert.NotNull((await AlCobrarAsync(caja1, "otra venta de la caja 1")).FolioEleventa);
            Assert.NotNull((await AlCobrarAsync(caja2, "venta de la caja 2, con la caja 1 abierta")).FolioEleventa);

            // Eleventa no deja anotar lo que le faltó a la caja 1 (fondo 500 + 18; contó 493); la caja 2 cuadra (200 + 9).
            await e.EjecutarAsync("ALTER TABLE CORTE_MOVIMIENTOS ADD CONSTRAINT CK_DE_LA_PRUEBA CHECK (MONTO <> 25)");
            Assert.Equal(-2500, (await Leer<CorteDto>(await CorteZAsync(caja1, 50000 + 1800 - 2500))).DiferenciaCentavos);
            Assert.Equal(0, (await Leer<CorteDto>(await CorteZAsync(caja2, FondoDeLaCaja2 + 900))).DiferenciaCentavos);
            await VueltaCompletaAsync(servicio.Fabrica.Services, caja2);
            var otraVezLaCaja2 = await OtroTurnoAsync(caja2);
            var queEspera = await AlCobrarAsync(otraVezLaCaja2, "venta del turno siguiente de la caja 2");
            Assert.Null(queEspera.FolioEleventa);
            await EsperarAsync(() => EnvioDeAsync(servicio, queEspera), x => x.Estado == EstadoEnvioEleventa.Enviada);
            await cuadro.TomarAsync("con el cierre de la caja 1 detenido");
            Assert.Equal(1, (await EnvioDeAsync(servicio, queEspera)).Intentos);
            var a = Assert.Single(await cuadro.TurnosAsync());
            Assert.Equal(a.Id, await cuadro.TurnoDeAsync(queEspera.VentaId!.Value));

            await e.EjecutarAsync("ALTER TABLE CORTE_MOVIMIENTOS DROP CONSTRAINT CK_DE_LA_PRUEBA");
            Assert.Equal(0, (await VueltaCompletaAsync(servicio.Fabrica.Services, caja1)).Pendientes);
            Assert.Equal(0, (await Leer<CorteDto>(await CorteZAsync(otraVezLaCaja2, FondoDelDia2 + 900))).DiferenciaCentavos);
            Assert.Equal(0, (await VueltaCompletaAsync(servicio.Fabrica.Services, caja2)).Pendientes);
            await cuadro.TomarAsync("al final");
            cuadro.Completo = true;
            a = Assert.Single(await cuadro.TurnosAsync());
            Assert.Equal((500m, 4, true), (a.Fondo, a.Ventas, a.Cerrado));
            Assert.Equal([(a.Id, "Salida", 25m)], await cuadro.MovimientosAsync());
        }
        finally
        {
            await cuadro.EscribirAsync(salida);
        }
    }

    /// <summary>La caja 4 de eleventa sin uso desde hace meses: la del POS.</summary>
    private static async Task<EleventaDePrueba> TiendaAsync()
    {
        var (e, _) = await EleventaAsync(abierta: false);
        await e.EjecutarAsync("UPDATE CAJAS SET ULTIMO_INGRESO = @ingreso WHERE ID = 4", ("ingreso", new DateTime(2025, 6, 11, 6, 41, 52)));
        return e;
    }

    /// <summary>Mientras la prueba lo tiene, el puente no manda nada: el cobro no espera y el corte solo lo despierta.</summary>
    private static Task<IDisposable> CandadoAsync(ServicioDePrueba servicio) =>
        servicio.Fabrica.Services.GetRequiredService<EnvioVentasEleventa>().CandadoAsync(CancellationToken.None);

    private static Task<HttpResponseMessage> CorteZAsync(Caja c, long contadoCentavos) =>
        c.Http.PostAsJsonAsync($"api/turnos/{c.Turno.Id}/corte-z", new SolicitudCorteZ(c.Encargado.UsuarioId, contadoCentavos, Pin: "2222"));

    private static async Task<Caja> OtroTurnoAsync(Caja c) =>
        c with { Turno = await Leer<TurnoDto>(await c.Http.PostAsJsonAsync("api/turnos", new SolicitudTurno(c.Datos.Id, c.Sesion.UsuarioId, FondoDelDia2))) };

    /// <summary>Otra caja del POS en el mismo servicio («Caja 2», serie B), con un turno del encargado y su fondo: escribe en la misma caja de eleventa.</summary>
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
        var datos = (await c.Http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single(x => x.Id == id);
        var turno = await Leer<TurnoDto>(await c.Http.PostAsJsonAsync("api/turnos", new SolicitudTurno(id, c.Encargado.UsuarioId, FondoDeLaCaja2)));
        return c with { Datos = datos, Sesion = c.Encargado, Turno = turno };
    }

    private static async Task<EnvioAEleventa> EnvioDeAsync(ServicioDePrueba servicio, TicketDto ticket)
    {
        await using var db = servicio.Base();
        return await db.EnviosAEleventa.AsNoTracking().SingleAsync(x => x.Tipo == TipoEnvioEleventa.Venta && x.VentaId == ticket.VentaId);
    }

    /// <summary>El aviso de que el puente no pudo cerrar su turno, si está puesto.</summary>
    private static async Task<Aviso?> AvisoAsync(ServicioDePrueba servicio)
    {
        await using var db = servicio.Base();
        return await db.Avisos.AsNoTracking().SingleOrDefaultAsync(a => a.Clave == TurnoPropioEnEleventa.ClaveSinCerrar && a.RetiradoUtc == null);
    }

    /// <summary>Una pluma que la caja cobró sin conexión en ese turno, y que sube ahora (como la sube la bandeja de la caja).</summary>
    private static async Task<Guid> VentaSinConexionAsync(Caja c, DateTime? cobradaUtc = null)
    {
        var paquete = (await c.Http.GetFromJsonAsync<PaqueteContingenciaDto>($"api/cajas/{c.Datos.Id}/paquete"))!;
        var pluma = paquete.Productos.First(p => p.VarianteId == c.Variante && p.Precios.Any(x => x.PresentacionId == null));
        var precio = pluma.Precios.Where(x => x.PresentacionId == null).MinBy(x => x.CantidadMinimaMilesimas)!.PrecioCentavos;
        var venta = new VentaContingenciaDto(Guid.NewGuid(), c.Datos.Id, c.Turno.Id, c.Sesion.UsuarioId, paquete.UltimoFolio + 1, cobradaUtc ?? DateTime.UtcNow,
            [new LineaContingenciaDto(pluma.VarianteId, pluma.Presentacion.Id, pluma.Descripcion, 1000, precio)],
            [new CobroSolicitado(FormaPago.Efectivo, precio)], Serie: Folios.SinConexion(c.Datos.Serie));
        var r = await c.Http.PostAsJsonAsync("api/bandeja/ventas", venta);
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        return venta.Id;
    }

    private static async Task MovimientoSinConexionAsync(Caja c, PapeleriaPos.Nucleo.Turnos.TipoMovimientoCaja tipo, long centavos)
    {
        var r = await c.Http.PostAsJsonAsync($"api/bandeja/turnos/{c.Turno.Id}/movimientos",
            new MovimientoContingenciaDto(Guid.NewGuid(), tipo, centavos, "Cambio para el cajón", c.Sesion.UsuarioId, DateTime.UtcNow));
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
    }

    /// <summary>La hora de verdad a la vigésima parte de su paso: casi quieta, sin repetir la marca de dos ventas seguidas.</summary>
    private sealed class RelojLento : TimeProvider
    {
        private readonly DateTimeOffset _inicio = DateTimeOffset.UtcNow;
        private readonly long _desde = Stopwatch.GetTimestamp();

        public override DateTimeOffset GetUtcNow() => _inicio + Stopwatch.GetElapsedTime(_desde) / 20;
    }

    /// <summary>
    /// Lo que hay en eleventa en cada momento: cada turno de la caja 4 (fondo, ventas, entradas, salidas, si sigue abierto), en cuál cayó
    /// cada venta del POS, y los movimientos de cada turno (las diferencias de los cortes y las entradas).
    /// </summary>
    private sealed class Cuadro(EleventaDePrueba e, ServicioDePrueba servicio)
    {
        private readonly StringBuilder _texto = new();
        private readonly Dictionary<Guid, string> _ventas = [];

        public sealed record Turno(int Id, decimal Fondo, int Ventas, bool Cerrado, DateTime? Termino);

        public void Nombrar(TicketDto ticket, string nombre) => _ventas[ticket.VentaId!.Value] = nombre;

        public void Nombrar(Guid venta, string nombre) => _ventas[venta] = nombre;

        public async Task<int> AbiertosAsync() =>
            Convert.ToInt32(await e.ValorAsync("SELECT COUNT(*) FROM TURNOS WHERE ID_CAJA = 4 AND TERMINO_EN IS NULL"));

        public async Task<List<Turno>> TurnosAsync() =>
            (await e.FilasAsync("SELECT ID, DINERO_INICIAL, NUMERO_VENTAS, TERMINO_EN FROM TURNOS WHERE ID_CAJA = 4 ORDER BY ID"))
            .Select(t => new Turno(Convert.ToInt32(t["ID"]), Convert.ToDecimal(t["DINERO_INICIAL"]), Convert.ToInt32(t["NUMERO_VENTAS"]), t["TERMINO_EN"] is not null,
                t["TERMINO_EN"] as DateTime?))
            .ToList();

        public async Task<List<(int Turno, string Tipo, decimal Monto)>> MovimientosAsync() =>
            (await e.FilasAsync("SELECT M.ID_TURNO, M.TIPO, M.MONTO FROM CORTE_MOVIMIENTOS M JOIN TURNOS T ON T.ID = M.ID_TURNO WHERE T.ID_CAJA = 4 ORDER BY M.ID"))
            .Select(m => (Convert.ToInt32(m["ID_TURNO"]), ((string?)m["TIPO"])?.Trim() ?? "", Convert.ToDecimal(m["MONTO"])))
            .ToList();

        public async Task TomarAsync(string cuando)
        {
            _texto.AppendLine(CultureInfo.InvariantCulture, $"— {cuando}:");
            foreach (var t in await e.FilasAsync("SELECT ID, DINERO_INICIAL, TERMINO_EN, NUMERO_VENTAS, ACUMULADO_VENTAS, ACUMULADO_ENTRADAS, ACUMULADO_SALIDAS "
                         + "FROM TURNOS WHERE ID_CAJA = 4 ORDER BY ID"))
                _texto.AppendLine(CultureInfo.InvariantCulture,
                    $"  turno {t["ID"]}: fondo {Convert.ToDecimal(t["DINERO_INICIAL"]):0.##}, {(t["TERMINO_EN"] is null ? "ABIERTO" : "cerrado")}, "
                    + $"{t["NUMERO_VENTAS"]} ventas por {Convert.ToDecimal(t["ACUMULADO_VENTAS"]):0.##}, entradas {Convert.ToDecimal(t["ACUMULADO_ENTRADAS"]):0.##}, "
                    + $"salidas {Convert.ToDecimal(t["ACUMULADO_SALIDAS"]):0.##}");
            foreach (var (venta, nombre) in _ventas)
                _texto.AppendLine(CultureInfo.InvariantCulture, $"  {nombre}: {(await TurnoDeAsync(venta) is { } turno ? $"en el turno {turno}" : "todavía no está en eleventa")}");
            foreach (var (turno, tipo, monto) in await MovimientosAsync())
                _texto.AppendLine(CultureInfo.InvariantCulture, $"  movimiento en el turno {turno}: {tipo} de {monto:0.##}");
        }

        /// <summary>El turno de eleventa en el que cayó esa venta del POS (por el ticket que anotó la bandeja); vacío si todavía no está.</summary>
        public async Task<int?> TurnoDeAsync(Guid venta)
        {
            await using var db = servicio.Base();
            if (await db.EnviosAEleventa.AsNoTracking().Where(x => x.Tipo == TipoEnvioEleventa.Venta && x.VentaId == venta).Select(x => x.TicketEleventa)
                    .SingleOrDefaultAsync() is not { } ticket)
                return null;
            return Convert.ToInt32(await e.ValorAsync("SELECT TURNO_ID FROM VENTATICKETS WHERE ID = @id", ("id", ticket)));
        }

        /// <summary>Si la prueba llegó hasta el final (si no, al escribir el cuadro se toma uno más, de donde se quedó).</summary>
        public bool Completo { get; set; }

        /// <summary>El cuadro a la salida de la prueba, pase lo que pase; si no llegó al final, con uno más de donde se quedó.</summary>
        public async Task EscribirAsync(ITestOutputHelper salida)
        {
            if (!Completo)
            {
                try
                {
                    await TomarAsync("donde se quedó la prueba");
                }
                catch (Exception ex)
                {
                    _texto.AppendLine(CultureInfo.InvariantCulture, $"— no se pudo leer eleventa donde se quedó la prueba: {ex.Message}");
                }
            }
            salida.WriteLine(_texto.ToString());
        }
    }
}
