using System.Net;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PapeleriaPos.Datos;
using PapeleriaPos.Datos.Central;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Central;
using PapeleriaPos.Nucleo.Turnos;
using PapeleriaPos.Servicio;
using PapeleriaPos.Servicio.Central;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// El día como negocio del lado de la tienda (docs/propuestas/central-cuadre.md, paso 6d), con el central de mentiras: los días van con
/// el resumen y solo en la petición sin tramos; un día que no coincide con las filas iguales solo se avisa (la tienda no tiene qué
/// corregir) y su aviso lo quita un cuadre que sí comparó el día; lo que invente el central de un día no pasa de su nombre; y el aviso
/// de «el reloj está mal» con la hora que contesta el central. Que el corte de la tienda y el de la réplica dan lo mismo, con una
/// semana que tiene de todo y un central de verdad, va en <c>CuadreDelDiaTests</c>.
/// </summary>
public sealed partial class SubidaAlCentralRespuestasTests
{
    /// <summary>Una respuesta que comparó <paramref name="comparados"/> días: «cuadra» si todos coinciden, «distinto» con los que no.</summary>
    private static HttpResponseMessage ConElDia(ResumenDelCuadre r, int? comparados, params DiaDistinto[] distintos) =>
        DelCuadre(new RespuestaDelCuadre(distintos.Length > 0 ? ResultadoDelCuadre.Distinto : ResultadoDelCuadre.Cuadra, r.Epoca, r.Hasta, r.TomadoUtc, [],
            [], distintos, [], comparados));

    /// <summary>«Cuadra», con el reloj del central a esa distancia del de la tienda.</summary>
    private static HttpResponseMessage CuadraConElReloj(ResumenDelCuadre r, TimeSpan aparte) =>
        DelCuadre(new RespuestaDelCuadre(ResultadoDelCuadre.Cuadra, r.Epoca, r.Hasta, r.TomadoUtc + aparte, [], [], [], [], 8));

    private static DateOnly HoyEnLaTienda(RelojDePrueba reloj) => DateOnly.FromDateTime(HoraMexico.ALocal(reloj.AhoraUtc));

    private async Task<PapeleriaPos.Nucleo.Avisos.Aviso?> AvisoDelCuadreAsync(string clave) =>
        (await AvisosAsync()).SingleOrDefault(a => a.Clave == clave);

    /// <summary>
    /// Un turno que se abre ahora mismo en la primera caja de la tienda: con él, el corte de hoy ya tiene algo que depende de la hora y
    /// del piloto. Ahora mismo y no hace un rato, para que sea de hoy a cualquier hora en que corra la prueba, también pasada la medianoche.
    /// </summary>
    private async Task<Turno> AbrirUnTurnoAsync(RelojDePrueba reloj)
    {
        await using var db = _tienda.Base();
        var sucursal = await IdentidadDeLaInstalacion.SucursalRequeridaAsync(db);
        var caja = await db.Cajas.AsNoTracking().Where(c => c.SucursalId == sucursal).OrderBy(c => c.Nombre).FirstAsync();
        var cajero = await db.Usuarios.AsNoTracking().OrderBy(u => u.Nombre).FirstAsync();
        var turno = new Turno { SucursalId = sucursal, CajaId = caja.Id, CajeroId = cajero.Id, AbiertoUtc = reloj.AhoraUtc, FondoCentavos = 50_000 };
        db.Turnos.Add(turno);
        await db.SaveChangesAsync();
        return turno;
    }

    [Fact]
    public async Task Los_dias_van_con_el_resumen_solo_sin_tramos_y_con_la_hora_y_el_piloto_de_la_tienda()
    {
        var reloj = new RelojDePrueba(DateTime.UtcNow);
        var turno = await AbrirUnTurnoAsync(reloj);
        var esperado = $"turnos.{turno.Id:D}.esperado";
        // Primero no coincide una tabla: la segunda petición lleva sus tramos. Después todo cuadra.
        _central.Cuadres.Enqueue(r => Distinto(r, "Departamentos"));
        _central.CuadreSiNoHayCola = r => r.Tramos is null ? ConElDia(r, 8) : Distinto(r, "Departamentos");
        var subida = Subida(reloj);
        await HastaAlDiaAsync(subida);

        // La primera, sin tramos, lleva hoy y los 7 días anteriores; la de los tramos no lleva días: es para corregir filas.
        Assert.True(_central.Resumenes.Count >= 2);
        var (primera, conTramos) = (_central.Resumenes[0], _central.Resumenes[1]);
        Assert.Null(primera.Tramos);
        Assert.Equal(Enumerable.Range(0, ContratoDelCuadre.DiasMaximos).Select(i => HoyEnLaTienda(reloj).AddDays(-i)), primera.Dias!.Select(d => d.Fecha));
        Assert.NotNull(conTramos.Tramos);
        Assert.Null(conTramos.Dias);
        // Hoy trae el turno abierto con lo que se espera en su caja (su fondo); los días anteriores no lo traen.
        Assert.Equal((1L, 50_000L, 0L), (primera.Dias![0].Partidas["turnos.cuantos"], primera.Dias[0].Partidas[esperado], primera.Dias[0].Partidas["ventas.tickets"]));
        Assert.All(primera.Dias.Skip(1), d => Assert.Equal(0L, d.Partidas["turnos.cuantos"]));

        // Sube lo marcado y, al minuto, cuadra otra vez: ya sin tramos, y otra vez con sus días.
        await HastaAlDiaAsync(subida);
        reloj.Avanzar(SubidaAlCentral.EntreCuadres);
        await VueltaAsync(subida);
        Assert.Equal(ComoVaElCuadre.Coincide, subida.Cuadre.Como);
        Assert.Equal((3, true, true), (_central.Resumenes.Count, _central.Resumenes[^1].Tramos is null, _central.Resumenes[^1].Dias is { Count: 8 }));

        // Con el reloj en mañana, el resumen dice esa hora y «hoy» es mañana: el turno sigue abierto y es de ese día.
        reloj.Avanzar(SubidaAlCentral.CuadreAlMenosCada);
        await VueltaAsync(subida);
        var deManana = _central.Resumenes[^1];
        Assert.Equal((reloj.AhoraUtc, HoyEnLaTienda(reloj)), (deManana.TomadoUtc, deManana.Dias![0].Fecha));
        Assert.True(deManana.Dias[0].Partidas.ContainsKey(esperado));
        Assert.False(deManana.Dias[1].Partidas.ContainsKey(esperado));

        // Si la tienda corta en eleventa, el corte se arma como en el piloto: lo esperado de un turno abierto no se dice.
        var eleventa = _tienda.Fabrica.Services.GetRequiredService<OpcionesEleventa>();
        var (escribir, turnoPropio) = (eleventa.Escribir, eleventa.TurnoPropio);
        try
        {
            (eleventa.Escribir, eleventa.TurnoPropio) = (true, false);
            reloj.Avanzar(SubidaAlCentral.CuadreAlMenosCada);
            await VueltaAsync(subida);
        }
        finally
        {
            (eleventa.Escribir, eleventa.TurnoPropio) = (escribir, turnoPropio);
        }
        var enPiloto = _central.Resumenes[^1];
        Assert.True(enPiloto.Piloto);
        Assert.Equal(1L, enPiloto.Dias![0].Partidas["turnos.cuantos"]);
        Assert.False(enPiloto.Dias[0].Partidas.ContainsKey(esperado));
    }

    [Fact]
    public async Task Un_dia_que_no_coincide_con_las_filas_iguales_solo_se_avisa_y_se_quita_cuando_vuelve_a_coincidir()
    {
        var reloj = new RelojDePrueba(DateTime.UtcNow);
        var (hoy, ayer) = (HoyEnLaTienda(reloj), HoyEnLaTienda(reloj).AddDays(-1));
        _central.CuadreSiNoHayCola = r => ConElDia(r, 8, new DiaDistinto(hoy, ["cobros.efectivo", "ventas.vendido"]), new DiaDistinto(ayer, ["abonos.importe"]));
        var subida = Subida(reloj);
        await HastaAlDiaAsync(subida);

        // Es una diferencia sin tablas: la tienda no pide tramos ni marca nada, porque no tiene qué corregir.
        Assert.Equal(ComoVaElCuadre.Diferencia, subida.Cuadre.Como);
        Assert.Empty(subida.Cuadre.Tablas);
        Assert.Equal([(hoy, 2), (ayer, 1)], subida.Cuadre.Dias.Select(d => (d.Fecha, d.Partidas.Count)));
        Assert.Single(_central.Resumenes);
        Assert.Equal(0, await MarcasAsync());
        // Su aviso dice el día y la partida en palabras; no hay aviso de tablas, ni nota de tablas en diferencia.
        var aviso = Assert.Single(await AvisosDelCuadreAsync());
        Assert.Equal((SubidaAlCentral.AvisoDelDia, SubidaAlCentral.DiaNoCoincide, (Guid?)null), (aviso.Clave, aviso.Titulo, aviso.CajaId));
        Assert.Contains($"{hoy:yyyy-MM-dd} (cobros en efectivo, lo vendido); {ayer:yyyy-MM-dd} (abonos)", aviso.Texto);
        var anotado = await AnotadoDelCuadreAsync();
        Assert.Equal([SubidaAlCentral.ComoSalioElCuadre, SubidaAlCentral.UltimoCuadre], anotado.Keys.Order(StringComparer.Ordinal));
        Assert.Equal((long)ComoVaElCuadre.Diferencia, anotado[SubidaAlCentral.ComoSalioElCuadre]);

        // No se repite al minuto: no hay nada que volver a subir. El siguiente es el de mañana; con otro día distinto, el aviso se pone al día.
        reloj.Avanzar(SubidaAlCentral.EntreCuadres);
        await VueltaAsync(subida);
        Assert.Single(_central.Resumenes);
        _central.CuadreSiNoHayCola = r => ConElDia(r, 8, new DiaDistinto(ayer, ["devoluciones.cuantas"]));
        reloj.Avanzar(SubidaAlCentral.CuadreAlMenosCada);
        await VueltaAsync(subida);
        aviso = Assert.Single(await AvisosDelCuadreAsync());
        Assert.Contains($"No coincide en: {ayer:yyyy-MM-dd} (cuántas devoluciones).", aviso.Texto);
        Assert.Equal(ayer, Assert.Single(subida.Cuadre.Dias).Fecha);

        // Cuando el día vuelve a coincidir, el aviso se quita solo y el cuadre queda en «coincide».
        _central.CuadreSiNoHayCola = r => ConElDia(r, 8);
        reloj.Avanzar(SubidaAlCentral.CuadreAlMenosCada);
        await VueltaAsync(subida);
        Assert.Empty(await AvisosDelCuadreAsync());
        Assert.Equal(ComoVaElCuadre.Coincide, subida.Cuadre.Como);
        Assert.Empty(subida.Cuadre.Dias);
        Assert.Equal(0, await MarcasAsync());
    }

    [Fact]
    public async Task Un_cuadre_que_no_comparo_el_dia_no_quita_su_aviso_ni_despues_de_reiniciar()
    {
        var reloj = new RelojDePrueba(DateTime.UtcNow);
        var hoy = HoyEnLaTienda(reloj);
        _central.CuadreSiNoHayCola = r => ConElDia(r, 8, new DiaDistinto(hoy, ["cobros.tarjeta"]));
        var subida = Subida(reloj);
        await HastaAlDiaAsync(subida);
        Assert.Single(await AvisosDelCuadreAsync());

        // El central cuadra las filas y no dice cuántos días comparó (otra versión del programa, o un central de antes): el aviso se queda.
        _central.CuadreSiNoHayCola = Cuadra;
        reloj.Avanzar(SubidaAlCentral.CuadreAlMenosCada);
        await VueltaAsync(subida);
        Assert.Equal(SubidaAlCentral.AvisoDelDia, Assert.Single(await AvisosDelCuadreAsync()).Clave);
        Assert.Equal(ComoVaElCuadre.Diferencia, subida.Cuadre.Como);
        Assert.Equal(hoy, Assert.Single(subida.Cuadre.Dias).Fecha);

        // Un «comparé 99 días» no es del contrato: se lee como «no lo comparó».
        _central.CuadreSiNoHayCola = r => ConElDia(r, 99);
        reloj.Avanzar(SubidaAlCentral.CuadreAlMenosCada);
        await VueltaAsync(subida);
        Assert.Single(await AvisosDelCuadreAsync());

        // El servicio se reinicia (lo que sabía del día iba en memoria) y el primer cuadre tampoco compara el día: el aviso sigue.
        var otra = Subida(reloj);
        _central.CuadreSiNoHayCola = Cuadra;
        await HastaAlDiaAsync(otra);
        Assert.Equal(SubidaAlCentral.AvisoDelDia, Assert.Single(await AvisosDelCuadreAsync()).Clave);

        // Con las tablas distintas, que el día no coincida es lo esperado: tampoco dice nada del día.
        _central.Cuadres.Enqueue(r => DelCuadre(new RespuestaDelCuadre(ResultadoDelCuadre.Distinto, r.Epoca, r.Hasta, r.TomadoUtc, ["Departamentos"], [],
            [new DiaDistinto(hoy, ["ventas.tickets"])], [], 8)));
        _central.CuadreSiNoHayCola = r => r.Tramos is null ? ConElDia(r, 8) : Distinto(r, "Departamentos");
        reloj.Avanzar(SubidaAlCentral.CuadreAlMenosCada);
        await VueltaAsync(otra);
        Assert.Contains("cobros con tarjeta", (await AvisoDelCuadreAsync(SubidaAlCentral.AvisoDelDia))!.Texto);
        Assert.Empty(otra.Cuadre.Dias);

        // Sube lo marcado y el siguiente compara el día y coincide: ahora sí se quita.
        await HastaAlDiaAsync(otra);
        reloj.Avanzar(SubidaAlCentral.EntreCuadres);
        await VueltaAsync(otra);
        Assert.Empty(await AvisosDelCuadreAsync());
        Assert.Equal(ComoVaElCuadre.Coincide, otra.Cuadre.Como);
    }

    [Fact]
    public async Task Lo_que_invente_el_central_de_un_dia_no_pasa_de_su_nombre()
    {
        var reloj = new RelojDePrueba(DateTime.UtcNow);
        var hoy = HoyEnLaTienda(reloj);
        // Partidas con nombres que no son de este programa, una repetida, un día sin fecha y más días de los que caben.
        var inventado = new StringBuilder("[{\"fecha\":\"").Append(hoy.ToString("yyyy-MM-dd"))
            .Append("\",\"partidas\":[\"<b>algo que no existe</b>\",\"cobros.efectivo\",\"otra cosa\",\"cobros.efectivo\",null]},{\"partidas\":[\"ventas.tickets\"]}");
        for (var i = 1; i <= 20; i++)
            inventado.Append(",{\"fecha\":\"").Append(hoy.AddDays(-i).ToString("yyyy-MM-dd")).Append("\",\"partidas\":[\"ventas.vendido\"]}");
        inventado.Append(']');
        _central.CuadreSiNoHayCola = r => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(
                $"{{\"resultado\":\"distinto\",\"epoca\":\"{r.Epoca}\",\"hasta\":{r.Hasta},\"distintas\":[],\"sinComparar\":[],\"dias\":{inventado},\"detalle\":[],\"diasComparados\":8}}",
                Encoding.UTF8, "application/json"),
        };
        var log = new RegistroDePrueba();
        var subida = Subida(reloj, log);
        await HastaAlDiaAsync(subida);

        // A lo más 8 días; del primero, la partida que sí es de este programa y «desconocida», una vez.
        Assert.Equal(ContratoDelCuadre.DiasMaximos, subida.Cuadre.Dias.Count);
        Assert.Equal(["cobros.efectivo", PartidasDelCorte.Desconocida], subida.Cuadre.Dias.Single(d => d.Fecha == hoy).Partidas.Order(StringComparer.Ordinal));
        var aviso = Assert.Single(await AvisosDelCuadreAsync());
        Assert.Contains("una partida que este programa no conoce", aviso.Texto);
        // El texto que inventó el central no llega al aviso ni al registro.
        Assert.DoesNotContain("algo que no existe", aviso.Texto);
        Assert.DoesNotContain("otra cosa", aviso.Texto);
        Assert.DoesNotContain(log.Lineas, l => l.Texto.Contains("algo que no existe", StringComparison.Ordinal) || l.Texto.Contains("otra cosa", StringComparison.Ordinal));
        Assert.Equal(0, await MarcasAsync());

        // Un «cuadra» que trae días distintos no es del contrato: no hubo cuadre, y lo anotado se queda como estaba.
        _central.CuadreSiNoHayCola = r => DelCuadre(new RespuestaDelCuadre(ResultadoDelCuadre.Cuadra, r.Epoca, r.Hasta, r.TomadoUtc, [], [],
            [new DiaDistinto(hoy, ["ventas.tickets"])], [], 8));
        var ultimo = subida.Cuadre.UltimoUtc;
        reloj.Avanzar(SubidaAlCentral.CuadreAlMenosCada);
        await VueltaAsync(subida);
        Assert.Equal((ComoVaElCuadre.Diferencia, ultimo), (subida.Cuadre.Como, subida.Cuadre.UltimoUtc));
        Assert.Single(await AvisosDelCuadreAsync());
        Assert.Equal(ComoVaLaSubida.AlDia, subida.Estado.Como);
    }

    [Fact]
    public async Task El_reloj_a_mas_de_diez_minutos_del_central_pone_su_aviso_y_se_quita_solo()
    {
        var reloj = new RelojDePrueba(DateTime.UtcNow);
        var log = new RegistroDePrueba();
        var subida = Subida(reloj, log);

        // A diez minutos justos todavía no; el cuadre va normal.
        _central.CuadreSiNoHayCola = r => CuadraConElReloj(r, SubidaAlCentral.RelojMalDesde);
        await HastaAlDiaAsync(subida);
        Assert.Empty(await AvisosDelCuadreAsync());
        Assert.Equal(ComoVaElCuadre.Coincide, subida.Cuadre.Como);

        // Pasados, sí: lo mismo si la PC va adelantada que si va atrasada. El cuadre no falla por eso.
        foreach (var aparte in new[] { SubidaAlCentral.RelojMalDesde + TimeSpan.FromSeconds(1), -SubidaAlCentral.RelojMalDesde - TimeSpan.FromSeconds(1), TimeSpan.FromDays(400) })
        {
            _central.CuadreSiNoHayCola = r => CuadraConElReloj(r, aparte);
            reloj.Avanzar(SubidaAlCentral.CuadreAlMenosCada);
            await VueltaAsync(subida);
            var aviso = Assert.Single(await AvisosDelCuadreAsync());
            Assert.Equal((SubidaAlCentral.AvisoDelReloj, SubidaAlCentral.RelojMal, (Guid?)null), (aviso.Clave, aviso.Titulo, aviso.CajaId));
            Assert.Contains("Revisa la fecha y la hora de Windows", aviso.Texto);
            Assert.Equal(ComoVaElCuadre.Coincide, subida.Cuadre.Como);
        }
        // Lo dice una vez en el registro, no en cada cuadre.
        Assert.Single(log.Lineas, l => l.Texto.Contains("el reloj de esta PC y el del central difieren", StringComparison.Ordinal));

        // Una respuesta sin hora no dice nada: el aviso se queda. Y lo revisa con cualquier respuesta, también una que no comparó.
        _central.CuadreSiNoHayCola = r => DelCuadre(new RespuestaDelCuadre(ResultadoDelCuadre.Cuadra, r.Epoca, r.Hasta, default, [], [], [], []));
        reloj.Avanzar(SubidaAlCentral.CuadreAlMenosCada);
        await VueltaAsync(subida);
        Assert.Single(await AvisosDelCuadreAsync());
        _central.CuadreSiNoHayCola = r => DelCuadre(new RespuestaDelCuadre(ResultadoDelCuadre.SinComparar, r.Epoca, r.Hasta, r.TomadoUtc.AddHours(3), [], [], [], []));
        reloj.Avanzar(SubidaAlCentral.CuadreAlMenosCada);
        await VueltaAsync(subida);
        Assert.Equal(SubidaAlCentral.AvisoDelReloj, Assert.Single(await AvisosDelCuadreAsync()).Clave);

        // Cuando vuelven a coincidir, se quita solo: también con una respuesta que no comparó nada.
        _central.CuadreSiNoHayCola = r => DelCuadre(new RespuestaDelCuadre(ResultadoDelCuadre.SinComparar, r.Epoca, r.Hasta, r.TomadoUtc.AddMinutes(2), [], [], [], []));
        reloj.Avanzar(SubidaAlCentral.CuadreAlMenosCada);
        await VueltaAsync(subida);
        Assert.Empty(await AvisosDelCuadreAsync());
    }

    [Fact]
    public async Task Cada_aviso_del_cuadre_se_quita_por_lo_suyo_y_al_desenlazar_se_quitan_todos()
    {
        var reloj = new RelojDePrueba(DateTime.UtcNow);
        var hoy = HoyEnLaTienda(reloj);
        var subida = Subida(reloj);
        // Una tabla que queda en diferencia, con su aviso.
        await HastaLaDiferenciaAsync(subida, reloj);
        Assert.Equal(SubidaAlCentral.AvisosDelCuadre + "diferencia", Assert.Single(await AvisosDelCuadreAsync()).Clave);

        // La tabla coincide, pero el día no y el reloj está mal: se quita el de la tabla y quedan los otros dos.
        _central.CuadreSiNoHayCola = r => DelCuadre(new RespuestaDelCuadre(ResultadoDelCuadre.Distinto, r.Epoca, r.Hasta, r.TomadoUtc.AddHours(1), [], [],
            [new DiaDistinto(hoy, ["abonos.cuantos"])], [], 8));
        reloj.Avanzar(SubidaAlCentral.CuadreAlMenosCada);
        await VueltaAsync(subida);
        Assert.Equal([SubidaAlCentral.AvisoDelDia, SubidaAlCentral.AvisoDelReloj], (await AvisosDelCuadreAsync()).Select(a => a.Clave).Order(StringComparer.Ordinal));
        Assert.Equal(ComoVaElCuadre.Diferencia, subida.Cuadre.Como);
        Assert.DoesNotContain(await AnotadoDelCuadreAsync(), a => a.Key.StartsWith(SubidaAlCentral.DiferenciaDelCuadre, StringComparison.Ordinal));

        // El día coincide y el reloj sigue mal: queda solo el del reloj.
        _central.CuadreSiNoHayCola = r => CuadraConElReloj(r, TimeSpan.FromHours(1));
        reloj.Avanzar(SubidaAlCentral.CuadreAlMenosCada);
        await VueltaAsync(subida);
        Assert.Equal(SubidaAlCentral.AvisoDelReloj, Assert.Single(await AvisosDelCuadreAsync()).Clave);
        Assert.Equal(ComoVaElCuadre.Coincide, subida.Cuadre.Como);

        // Otra vez el día, y se desenlaza: no queda ninguno ni nada en memoria.
        _central.CuadreSiNoHayCola = r => DelCuadre(new RespuestaDelCuadre(ResultadoDelCuadre.Distinto, r.Epoca, r.Hasta, r.TomadoUtc.AddHours(1), [], [],
            [new DiaDistinto(hoy, ["abonos.cuantos"])], [], 8));
        reloj.Avanzar(SubidaAlCentral.CuadreAlMenosCada);
        await VueltaAsync(subida);
        Assert.Equal(2, (await AvisosDelCuadreAsync()).Count);
        _enlace.Borrar();
        await VueltaAsync(subida);
        Assert.Empty(await AvisosDelCuadreAsync());
        Assert.Empty(subida.Cuadre.Dias);
        Assert.Equal(ComoVaElCuadre.TodaviaNo, subida.Cuadre.Como);
    }

    [Fact]
    public async Task Si_la_tienda_no_puede_armar_su_corte_manda_los_dias_vacios_y_las_filas_se_cuadran_igual()
    {
        var reloj = new RelojDePrueba(DateTime.UtcNow);
        await AbrirUnTurnoAsync(reloj);
        // La hora de cierre del turno deja de ser una hora: el corte del día no se puede armar con eso.
        await using (var db = _tienda.Base())
            Assert.Equal(1, await db.Database.ExecuteSqlRawAsync("UPDATE \"Turnos\" SET \"CerradoUtc\" = 'no-es-una-hora'"));
        _central.CuadreSiNoHayCola = r => ConElDia(r, null);
        var log = new RegistroDePrueba();
        var subida = Subida(reloj, log);

        await HastaAlDiaAsync(subida);

        // El cuadre va, con sus tablas; los días van vacíos (no «sin días»): así el central sabe que el día quedó sin comparar.
        var resumen = Assert.Single(_central.Resumenes);
        Assert.NotNull(resumen.Dias);
        Assert.Empty(resumen.Dias);
        Assert.Equal(ResumenDeLaBase.Tablas.Count, resumen.Tablas.Count);
        Assert.Equal(ComoVaElCuadre.Coincide, subida.Cuadre.Como);
        // Queda en el registro, sin el mensaje de la falla, que puede traer un valor de la base.
        var linea = Assert.Single(log.Lineas, l => l.Texto.Contains("no se pudo armar el corte de los últimos días", StringComparison.Ordinal));
        Assert.Equal(LogLevel.Warning, linea.Nivel);
        Assert.DoesNotContain(log.Lineas, l => l.Texto.Contains("no-es-una-hora", StringComparison.Ordinal));
        Assert.Empty(await AvisosDelCuadreAsync());
    }
}
