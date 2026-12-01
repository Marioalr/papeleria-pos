using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Datos;
using PapeleriaPos.Impresiones;
using PapeleriaPos.Impresiones.Contratos;
using PapeleriaPos.Nucleo.Configuracion;
using PapeleriaPos.Nucleo.Contratos;

namespace PapeleriaPos.Pruebas.Datos;

/// <summary>
/// La bitácora de copias en Reportes › Impresiones por período y en el corte del día (docs/propuestas/cuenta-de-copias.md, paso 1): con «Rastreo
/// de copias» encendido, lo que contó la impresora por hora al lado de lo que se cobró en el POS; apagado (como llega), nada.
/// </summary>
public sealed class BitacoraDeCopiasTests
{
    /// <summary>Hoy en las pruebas: el miércoles 21 de octubre de 2026 a la 1:30 de la tarde.</summary>
    private static readonly DateTime Ahora = new(2026, 10, 21, 13, 30, 0);

    private static readonly DateOnly Hoy = DateOnly.FromDateTime(Ahora);

    private static DateTime A(int hora, int minuto = 0) => TiendaDeReportes.A(2026, 10, 21, hora, minuto);

    /// <summary>
    /// La WF-6590 leída a las 9:00, 9:40 y 10:20 (30 caras cada vez: 20 y luego 5 copias); de una PC, 6 caras a las 9:20; copias de F2 cobradas
    /// (5) a las 9:30; una tarjeta del contador de 3 caras cobrada a las 10:10. A las 9:45 Ana vende 4 plumas (el producto de copias de la prueba),
    /// un engargolado (un servicio) y 2 cuadernos (el de por monto de la prueba).
    /// </summary>
    /// <param name="ahora">La hora de la tienda (otro día: el corte de un día pasado).</param>
    /// <param name="conLecturas">Sin ellas, solo la impresora (cada prueba pone las suyas).</param>
    /// <param name="conTabla">Sin la tabla por función: la impresora no separa las copias.</param>
    private static async Task<TiendaDeReportes> TiendaAsync(bool rastreo = true, bool vender = true, DateTime? ahora = null, bool conLecturas = true,
        bool conTabla = true)
    {
        var t = await TiendaDeReportes.CrearAsync(ahora ?? Ahora);
        await using (var db = t.Contexto())
        {
            var wf = new Impresora { SucursalId = t.Matriz.Id, Numero = 1, Nombre = "WF-6590" };
            db.Set<Impresora>().Add(wf);
            var lecturas = conLecturas ? new[] { (A(9), 1000L, 400L, 0L), (A(9, 40), 1030L, 420L, 2L), (A(10, 20), 1060L, 425L, 2L) } : [];
            foreach (var (cuando, contador, copias, color) in lecturas)
                db.Set<LecturaImpresora>().Add(new LecturaImpresora
                {
                    SucursalId = t.Matriz.Id, ImpresoraId = wf.Id, TomadaUtc = cuando, Contador = contador, ContadorCopias = conTabla ? copias : null,
                    ContadorCopiasColor = conTabla ? color : null, Serie = "X1",
                });
            void Trabajo(DateTime cuando, TipoTrabajoImpresion tipo, int caras, EstadoCobroImpresion cobro) =>
                db.Set<TrabajoImpresion>().Add(new TrabajoImpresion
                {
                    SucursalId = t.Matriz.Id, CajaId = t.Caja.Id, ImpresoraId = wf.Id, Tipo = tipo, Pc = "CAJA1", Cola = "Cola", Documento = "Tarea.pdf",
                    ImpresoUtc = cuando, Paginas = caras, Copias = 1, Caras = caras, Hojas = caras, Tamano = "Carta", TipoPapel = "Bond", Calidad = "Normal",
                    DetalleJson = "{}", CostoCentavos = 100, PrecioCentavos = caras * 200, Cobro = cobro,
                });
            Trabajo(A(9, 20), TipoTrabajoImpresion.Impresion, 6, EstadoCobroImpresion.Cobrada);
            Trabajo(A(9, 30), TipoTrabajoImpresion.Copia, 5, EstadoCobroImpresion.Cobrada);
            Trabajo(A(10, 10), TipoTrabajoImpresion.Contador, 3, EstadoCobroImpresion.Cobrada);
            // Lo de otro día no entra.
            Trabajo(TiendaDeReportes.A(2026, 10, 20, 9), TipoTrabajoImpresion.Copia, 50, EstadoCobroImpresion.Cobrada);
            var configuracion = await db.ConfiguracionesSucursal.SingleOrDefaultAsync(c => c.SucursalId == t.Matriz.Id);
            if (configuracion is null)
                db.ConfiguracionesSucursal.Add(configuracion = new ConfiguracionSucursal { SucursalId = t.Matriz.Id });
            (configuracion.RastreoDeCopias, configuracion.ProductosDeCopias) = (rastreo, [t.Pluma.Variante.Id]);
            await db.SaveChangesAsync();
        }
        if (vender)
        {
            var turno = await t.TurnoAsync(t.Ana, A(8));
            await t.VenderAsync(turno, A(9, 45), [(t.Pluma, 4), (t.Engargolado, 1), (t.Cuaderno, 2)]);
        }
        return t;
    }

    private static async Task<ImpresionesPorPeriodoDto> ReporteAsync(TiendaDeReportes t, bool cuadernoPorMonto = true)
    {
        await using var db = t.Contexto();
        return await new ReporteImpresionesPorPeriodo(db).ArmarAsync(t.Caja.Id, t.Luis.Id, Hoy, Hoy,
            porMonto: _ => Task.FromResult<IReadOnlyCollection<Guid>>(cuadernoPorMonto ? [t.Cuaderno.Variante.Id] : []));
    }

    /// <summary>Lecturas de la WF-6590 (hora de la tienda, en UTC): contador, copias y serie.</summary>
    private static async Task LeerAsync(TiendaDeReportes t, params (DateTime Cuando, long Contador, long? Copias, string Serie)[] lecturas)
    {
        await using var db = t.Contexto();
        var wf = await db.Set<Impresora>().SingleAsync();
        foreach (var (cuando, contador, copias, serie) in lecturas)
            db.Set<LecturaImpresora>().Add(new LecturaImpresora
            {
                SucursalId = t.Matriz.Id, ImpresoraId = wf.Id, TomadaUtc = cuando, Contador = contador, ContadorCopias = copias,
                ContadorCopiasColor = copias is null ? null : 0, Serie = serie,
            });
        await db.SaveChangesAsync();
    }

    /// <summary>
    /// <paramref name="dias"/> días antes de hoy (hasta ayer), cada uno con 2 copias sin cobrar a las 9 y una venta a las 12 (para que haya con qué
    /// comparar). Los contadores siguen hasta los de hoy a las 9:00 (1000 y 400): no hay salto en la noche.
    /// </summary>
    private static async Task HistorialAsync(TiendaDeReportes t, int dias)
    {
        var lecturas = new List<(DateTime, long, long?, string)>();
        for (var k = 0; k < dias; k++)
            foreach (var (minuto, mas) in new[] { (0, 0), (30, 2) })
                lecturas.Add((TiendaDeReportes.A(2026, 10, 21 - dias + k, 9, minuto), 1000 - 2 * dias + 2 * k + mas, 400 - 2 * dias + 2 * k + mas, "X1"));
        await LeerAsync(t, [.. lecturas]);
        for (var k = 0; k < dias; k++)
        {
            var dia = 21 - dias + k;
            var turno = await t.TurnoAsync(t.Beto, TiendaDeReportes.A(2026, 10, dia, 8), TiendaDeReportes.A(2026, 10, dia, 20));
            await t.VenderAsync(turno, TiendaDeReportes.A(2026, 10, dia, 12), [(t.Goma, 1)]);
        }
    }

    [Fact]
    public async Task Por_hora_lo_que_conto_la_impresora_al_lado_de_lo_que_se_cobro()
    {
        await using var t = await TiendaAsync();

        var b = (await ReporteAsync(t)).Bitacora!;

        var nueve = Assert.Single(b.Horas, h => h.Inicio.Hour == 9);
        Assert.Equal((30L, 20L, 2L, 10L, 6L, 4L), (nueve.Contado, nueve.CarasCopiadas!.Value, nueve.CarasCopiadasColor!.Value, nueve.Impreso!.Value,
            nueve.DesdePc, nueve.SinPc!.Value));
        // Cobrado: 4 plumas y las 5 copias de F2 (piezas), el engargolado, los cuadernos por monto ($80).
        Assert.Equal((9m, 0L, 1m, 8000L), (nueve.CopiasCobradas, nueve.TarjetasCobradas, nueve.ServiciosVendidos, nueve.PorMontoCentavos));
        var diez = Assert.Single(b.Horas, h => h.Inicio.Hour == 10);
        Assert.Equal((30L, 5L, 25L, 0L, 25L, 3L), (diez.Contado, diez.CarasCopiadas!.Value, diez.Impreso!.Value, diez.DesdePc, diez.SinPc!.Value,
            diez.TarjetasCobradas));

        var dia = Assert.Single(b.Dias);
        Assert.Equal((60L, 25L, 29L, 9m, 3L), (dia.Contado, dia.CarasCopiadas!.Value, dia.SinPc!.Value, dia.CopiasCobradas, dia.TarjetasCobradas));
        Assert.Contains(b.Productos, p => p.Nombre == "Pluma punto fino" && p.Cantidad == 4);
        Assert.Contains(b.Productos, p => p.Nombre == "Copias de F2" && p.Cantidad == 5);
        Assert.Contains(b.Productos, p => p.Nombre == "Cuaderno profesional (por monto)" && p.ImporteCentavos == 8000);
        Assert.Equal([("Engargolado", 1m)], b.Servicios.Select(s => (s.Nombre, s.Cantidad)));
        // Por cajero, solo lo cobrado: Ana las plumas y lo de por monto; las copias de F2 sin sesión.
        Assert.Contains(b.PorCajero, c => c.Nombre == "Ana" && c.Cantidad == 4 && c.ImporteCentavos == 8000);
        Assert.Contains(b.PorCajero, c => c.Nombre == ReporteImpresionesPorPeriodo.SinSesion && c.Cantidad == 5);
        Assert.False(b.SinProductosDeCopias);

        // Para leerla: a las 9 no se estima (hay por monto, sin cantidad); a las 10, 5 caras copiadas y nada cobrado. Cobraba Ana (su turno).
        Assert.Null(nueve.PosibleSinCobrar);
        Assert.StartsWith("No se estima: hay $80.00 cobrados por monto", nueve.SinEstimar);
        Assert.Equal((5L, (string?)null), (diez.PosibleSinCobrar, diez.SinEstimar));
        Assert.Equal(["Ana"], nueve.Cobraban!);
        // A las 10 no vendió: solo tenía el turno.
        Assert.Equal(["Ana (en turno)"], diez.Cobraban!);
        Assert.Null(b.NormalPorDia);
        Assert.Null(nueve.FueraDeLoNormal);
    }

    [Fact]
    public async Task Sin_por_monto_estima_las_caras_sin_cobrar_con_las_de_F2_y_una_cara_por_pieza()
    {
        await using var t = await TiendaAsync();

        var nueve = Assert.Single((await ReporteAsync(t, cuadernoPorMonto: false)).Bitacora!.Horas, h => h.Inicio.Hour == 9);

        // 20 caras copiadas − (4 piezas + 5 caras de F2).
        Assert.Equal(11L, nueve.PosibleSinCobrar);
    }

    [Fact]
    public async Task Lo_usual_sale_de_las_semanas_de_antes_y_lo_que_pasa_de_ahi_se_dice_con_texto()
    {
        await using var t = await TiendaAsync();
        // Ocho días de antes, cada uno con 2 copias sin cobrar a las 9 (y algo cobrado en el POS: si no, no hay con qué comparar).
        await HistorialAsync(t, 8);

        var b = (await ReporteAsync(t, cuadernoPorMonto: false)).Bitacora!;

        Assert.Equal(new RangoDeLaBitacoraDto(2, 2, 8), b.NormalPorDia);
        Assert.Equal(new RangoDeLaBitacoraDto(2, 2, 8), b.NormalPorHora);
        var diez = Assert.Single(b.Horas, h => h.Inicio.Hour == 10);
        Assert.Equal("Fuera de lo normal: 5 caras posibles sin cobrar, y lo usual en una hora es de 2 a 2.", diez.FueraDeLoNormal);
        Assert.StartsWith("Fuera de lo normal:", Assert.Single(b.Dias).FueraDeLoNormal);
        Assert.Equal(8, b.DiasEstimadosDeHistorial);
    }

    [Fact]
    public async Task Con_menos_de_7_dias_estimados_dice_cuantos_lleva()
    {
        await using var t = await TiendaAsync();
        await HistorialAsync(t, 3);

        var b = (await ReporteAsync(t, cuadernoPorMonto: false)).Bitacora!;

        Assert.Null(b.NormalPorDia);
        Assert.Null(b.NormalPorHora);
        Assert.Equal(3, b.DiasEstimadosDeHistorial);
        Assert.Equal("Lo normal: todavía sin historial (3 de 7 días que se pudieron estimar en las 4 semanas de antes).", b.LoNormal);
        Assert.All(b.Horas, h => Assert.Null(h.FueraDeLoNormal));
    }

    /// <summary>
    /// Revisión del #300, punto 1: de las 10:20 a las 12:00 no se leyó la impresora. Lo de esas horas cae a las 12; ni las 10, ni las 11 (con
    /// cobros), ni las 12, ni el día se estiman ni salen «Fuera de lo normal», aunque haya lo normal.
    /// </summary>
    [Fact]
    public async Task Una_hora_sin_lectura_no_se_estima_ni_sale_fuera_de_lo_normal_y_el_dia_tampoco()
    {
        await using var t = await TiendaAsync();
        await HistorialAsync(t, 8);
        await LeerAsync(t, (A(12), 1100, 470, "X1"));
        await using (var db = t.Contexto())
        {
            var ana = await db.Turnos.SingleAsync(x => x.CajeroId == t.Ana.Id);
            await t.VenderAsync(ana, A(11, 30), [(t.Pluma, 3)]);
        }

        var b = (await ReporteAsync(t, cuadernoPorMonto: false)).Bitacora!;

        Assert.NotNull(b.NormalPorHora);
        foreach (var hora in new[] { 10, 11, 12 })
        {
            var h = Assert.Single(b.Horas, x => x.Inicio.Hour == hora);
            Assert.Equal(((long?)null, TextosDeLaBitacora.NoSeEstimaPorHuecos(false), (string?)null), (h.PosibleSinCobrar, h.SinEstimar, h.FueraDeLoNormal));
        }
        Assert.Contains("Incluye lo de las 10:20 a las 12:00, sin lectura.", Assert.Single(b.Horas, x => x.Inicio.Hour == 12).Notas);
        var once = Assert.Single(b.Horas, x => x.Inicio.Hour == 11);
        Assert.Null(once.CarasCopiadas);
        Assert.Contains("Lo copiado en esta hora cae en la de las 12:00 (sin lectura de las 10:20 a las 12:00).", once.Notas);
        var dia = Assert.Single(b.Dias);
        Assert.Equal(((long?)null, TextosDeLaBitacora.NoSeEstimaPorHuecos(true), (string?)null), (dia.PosibleSinCobrar, dia.SinEstimar, dia.FueraDeLoNormal));
        Assert.Contains("Incluye lo de las 10:20 a las 12:00, sin lectura.", dia.Notas);
        // Las 9 sí: completas (20 copiadas − 9 cobradas, más de lo usual).
        Assert.StartsWith("Fuera de lo normal: 11 caras", Assert.Single(b.Horas, x => x.Inicio.Hour == 9).FueraDeLoNormal);
    }

    [Fact]
    public async Task Una_hora_con_cobros_en_la_que_no_se_leyo_ninguna_impresora_no_se_estima()
    {
        await using var t = await TiendaAsync();
        await using (var db = t.Contexto())
        {
            var ana = await db.Turnos.SingleAsync(x => x.CajeroId == t.Ana.Id);
            await t.VenderAsync(ana, A(15, 10), [(t.Pluma, 2)]);
        }

        var b = (await ReporteAsync(t, cuadernoPorMonto: false)).Bitacora!;

        var tres = Assert.Single(b.Horas, x => x.Inicio.Hour == 15);
        Assert.Equal(((long?)null, (long?)null, 2m), (tres.CarasCopiadas, tres.PosibleSinCobrar, tres.CopiasCobradas));
        Assert.Equal(TextosDeLaBitacora.NoSeEstimaPorHuecos(false), tres.SinEstimar);
        Assert.Contains(BitacoraDeCopiasDelPeriodo.SinLecturaEnLaHora, tres.Notas);
        Assert.Equal(TextosDeLaBitacora.NoSeEstimaPorHuecos(true), Assert.Single(b.Dias).SinEstimar);
    }

    [Fact]
    public async Task Un_tramo_que_no_se_conto_queda_sin_dato_y_no_se_estima()
    {
        await using var t = await TiendaAsync();
        await using (var db = t.Contexto())
        {
            // A las 10:20 contestó otra impresora (otra serie).
            var lectura = await db.Set<LecturaImpresora>().SingleAsync(l => l.TomadaUtc == A(10, 20));
            lectura.Serie = "Y2";
            await db.SaveChangesAsync();
        }

        var b = (await ReporteAsync(t, cuadernoPorMonto: false)).Bitacora!;

        var diez = Assert.Single(b.Horas, x => x.Inicio.Hour == 10);
        Assert.Equal(((long?)null, (long?)null, TextosDeLaBitacora.NoSeEstimaPorHuecos(false)), (diez.CarasCopiadas, diez.PosibleSinCobrar, diez.SinEstimar));
        Assert.Contains(diez.Notas, n => n.StartsWith("No se contó de las 9:40 a las 10:20: contestó otra serie", StringComparison.Ordinal));
        var dia = Assert.Single(b.Dias);
        Assert.Null(dia.CarasCopiadas);
        Assert.Contains(dia.Notas, n => n.StartsWith("No se contó de las 9:40 a las 10:20", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Lo_cobrado_de_mas_que_lo_contado_lo_dice()
    {
        await using var t = await TiendaAsync();
        await using (var db = t.Contexto())
        {
            var ana = await db.Turnos.SingleAsync(x => x.CajeroId == t.Ana.Id);
            await t.VenderAsync(ana, A(10, 5), [(t.Pluma, 30)]);
        }

        var diez = Assert.Single((await ReporteAsync(t, cuadernoPorMonto: false)).Bitacora!.Horas, x => x.Inicio.Hour == 10);

        Assert.Equal(-25L, diez.PosibleSinCobrar);
        Assert.Contains(TextosDeLaBitacora.CobradoDeMas(25, dia: false), diez.Notas);
    }

    [Fact]
    public async Task Lo_que_no_salio_de_una_PC_no_cuenta_como_mandado()
    {
        await using var t = await TiendaAsync();
        await using (var db = t.Contexto())
        {
            var wf = await db.Set<Impresora>().SingleAsync();
            foreach (var (caras, contadas) in new[] { (8, (int?)null), (4, 2) })
                db.Set<TrabajoImpresion>().Add(new TrabajoImpresion
                {
                    SucursalId = t.Matriz.Id, CajaId = t.Caja.Id, ImpresoraId = wf.Id, Tipo = TipoTrabajoImpresion.Impresion, Pc = "CAJA1", Cola = "Cola",
                    Documento = "Atorado.pdf", ImpresoUtc = A(9, 25), Paginas = caras, Copias = 1, Caras = caras, Hojas = caras, Tamano = "Carta",
                    TipoPapel = "Bond", Calidad = "Normal", DetalleJson = "{}", CostoCentavos = 100, PrecioCentavos = 0, Cobro = EstadoCobroImpresion.PorCobrar,
                    Estado = EstadoTrabajo.TerminoConError, CarasContadas = contadas,
                });
            await db.SaveChangesAsync();
        }

        var nueve = Assert.Single((await ReporteAsync(t)).Bitacora!.Horas, h => h.Inicio.Hour == 9);

        // 6 de la que salió, nada de la que se detuvo sin contar y 2 de la que contó la impresora.
        Assert.Equal(8L, nueve.DesdePc);
    }

    /// <summary>
    /// Revisión del #300, punto 3: Ana (caja 1) vendió a las 9:45; Beto (caja 2) abrió a las 9 y vendió a las 10:05; Carmen dejó abierto un
    /// turno desde hace dos días y vendió a las 10:30. «Cobraban» dice quién vendió y, aparte, quién solo tenía el turno; el de Carmen no cuenta
    /// donde no vendió.
    /// </summary>
    [Fact]
    public async Task Cobraban_dice_quien_vendio_y_aparte_quien_solo_tenia_el_turno()
    {
        await using var t = await TiendaAsync();
        var caja2 = await t.OtraCajaAsync();
        var beto = await t.TurnoAsync(t.Beto, A(9), caja: caja2);
        await t.VenderAsync(beto, A(10, 5), [(t.Goma, 1)]);
        var carmen = await t.TurnoAsync(t.Carmen, TiendaDeReportes.A(2026, 10, 19, 8));
        await t.VenderAsync(carmen, A(10, 30), [(t.Goma, 1)]);

        var b = (await ReporteAsync(t)).Bitacora!;

        Assert.Equal(["Ana", "Beto (en turno)"], Assert.Single(b.Horas, h => h.Inicio.Hour == 9).Cobraban!);
        Assert.Equal(["Beto", "Carmen", "Ana (en turno)"], Assert.Single(b.Horas, h => h.Inicio.Hour == 10).Cobraban!);
        Assert.Equal(["Ana", "Beto", "Carmen"], Assert.Single(b.Dias).Cobraban!);
    }

    [Fact]
    public async Task La_medianoche_es_la_de_la_tienda()
    {
        await using var t = await TiendaAsync(vender: false, conLecturas: false);
        // 23:40 y 23:55 de ayer y 0:05 y 0:20 de hoy, hora de la tienda (en UTC, todas son del 21).
        await LeerAsync(t, (TiendaDeReportes.A(2026, 10, 20, 23, 40), 500, 100, "X1"), (TiendaDeReportes.A(2026, 10, 20, 23, 55), 510, 105, "X1"),
            (A(0, 5), 510, 105, "X1"), (A(0, 20), 520, 112, "X1"));

        var b = (await ReporteAsync(t)).Bitacora!;

        // Lo de las 23:40 a las 23:55 de ayer no entra; lo de las 0:05 a las 0:20, en la hora de las 0 de hoy.
        var hora = Assert.Single(b.Horas, h => h.Inicio.Hour == 0);
        Assert.Equal((new DateTime(2026, 10, 21, 0, 0, 0), 10L, 7L), (hora.Inicio, hora.Contado, hora.CarasCopiadas!.Value));
        Assert.All(b.Horas, h => Assert.Equal(new DateTime(2026, 10, 21), h.Inicio.Date));
        Assert.Equal(new DateTime(2026, 10, 21), Assert.Single(b.Dias).Inicio);
    }

    [Fact]
    public async Task Lo_devuelto_no_cuenta_como_cobrado()
    {
        await using var t = await TiendaAsync();
        await using (var db = t.Contexto())
        {
            var linea = await db.VentasLineas.SingleAsync(l => l.VarianteId == t.Pluma.Variante.Id);
            linea.CantidadDevuelta = PapeleriaPos.Nucleo.Cantidad.Piezas(1);
            await db.SaveChangesAsync();
        }
        var nueve = Assert.Single((await ReporteAsync(t)).Bitacora!.Horas, h => h.Inicio.Hour == 9);
        Assert.Equal(8m, nueve.CopiasCobradas);
    }

    [Fact]
    public async Task Apagado_como_llega_no_hay_bitacora_ni_renglon_en_el_corte()
    {
        await using var t = await TiendaAsync(rastreo: false);

        Assert.Null((await ReporteAsync(t)).Bitacora);
        Assert.Null((await t.CorteDelDiaAsync(Hoy)).Copias);
    }

    [Fact]
    public async Task El_corte_del_dia_trae_el_renglon_de_toda_la_tienda()
    {
        await using var t = await TiendaAsync();

        Assert.Equal("En toda la tienda hoy, hasta ahora: caras copiadas 25 · copias cobradas 9 · impreso sin PC 29 caras",
            (await t.CorteDelDiaAsync(Hoy)).Copias);
    }

    [Fact]
    public async Task El_corte_de_un_dia_pasado_dice_que_se_calculo_ahora_y_sin_dato_sin_caras()
    {
        await using var t = await TiendaAsync(ahora: Ahora.AddDays(1), conTabla: false);

        Assert.Equal("En toda la tienda ese día (calculado ahora): caras copiadas sin dato · copias cobradas 9 · impreso sin PC sin dato",
            (await t.CorteDelDiaAsync(Hoy)).Copias);
    }

    [Fact]
    public async Task El_corte_hereda_el_aviso_de_que_no_cobra_en_el_POS_y_las_notas_del_dia()
    {
        await using var t = await TiendaAsync(vender: false);
        await using (var db = t.Contexto())
        {
            db.Set<TrabajoImpresion>().RemoveRange(db.Set<TrabajoImpresion>().Where(x => x.Tipo != TipoTrabajoImpresion.Impresion));
            (await db.Set<LecturaImpresora>().SingleAsync(l => l.TomadaUtc == A(10, 20))).Serie = "Y2";
            await db.SaveChangesAsync();
        }

        var copias = (await t.CorteDelDiaAsync(Hoy)).Copias!;

        Assert.Contains(TextosDeLaBitacora.SinVentasDelPos, copias);
        Assert.Contains("No se contó de las 9:40 a las 10:20: contestó otra serie.", copias);
    }

    [Fact]
    public async Task Se_enciende_con_sus_productos_y_queda_en_la_bitacora()
    {
        await using var t = await TiendaAsync(rastreo: false);
        await using var db = t.Contexto();
        var registro = new RegistroConfiguracion(db);

        var guardado = await registro.GuardarRastreoDeCopiasAsync(t.Caja.Id, new SolicitudRastreoDeCopias(t.Luis.Id, true, [t.Goma.Variante.Id, t.Goma.Variante.Id]));

        Assert.True(guardado.Encendido);
        Assert.Equal([t.Goma.Variante.Id], guardado.Productos);
        Assert.Equal(guardado.Productos, (await registro.RastreoDeCopiasAsync(t.Matriz.Id)).Productos);
        Assert.Contains(await db.Bitacora.Select(b => b.Detalle).ToListAsync(), d => d == "Rastreo de copias: encendido; productos de copias: Goma blanca");
        await Assert.ThrowsAsync<ArgumentException>(() =>
            registro.GuardarRastreoDeCopiasAsync(t.Caja.Id, new SolicitudRastreoDeCopias(t.Luis.Id, true, [Guid.NewGuid()])));
        // Un Guid vacío no pasa (tronaba al escribir la bitácora).
        await Assert.ThrowsAsync<ArgumentException>(() =>
            registro.GuardarRastreoDeCopiasAsync(t.Caja.Id, new SolicitudRastreoDeCopias(t.Luis.Id, true, [Guid.Empty])));
        // Hasta 10.
        var once = await Assert.ThrowsAsync<ArgumentException>(() => registro.GuardarRastreoDeCopiasAsync(t.Caja.Id,
            new SolicitudRastreoDeCopias(t.Luis.Id, true, [.. Enumerable.Range(0, 11).Select(_ => Guid.NewGuid())])));
        Assert.Equal("Van hasta 10 productos de copias.", once.Message);
        // Uno inactivo, no.
        await using (var otra = t.Contexto())
        {
            (await otra.Variantes.SingleAsync(v => v.Id == t.Pluma.Variante.Id)).Activa = false;
            await otra.SaveChangesAsync();
        }
        await Assert.ThrowsAsync<ArgumentException>(() =>
            registro.GuardarRastreoDeCopiasAsync(t.Caja.Id, new SolicitudRastreoDeCopias(t.Luis.Id, true, [t.Pluma.Variante.Id])));
        Assert.Equal([t.Goma.Variante.Id], (await registro.RastreoDeCopiasAsync(t.Matriz.Id)).Productos);
    }

    /// <summary>
    /// Una sucursal que no cobra en el POS (la sucursal 2 mientras solo lee y cobra en eleventa): no hay copias cobradas que comparar. Lo dice, en
    /// vez de enseñar todo lo copiado como «posible sin cobrar».
    /// </summary>
    [Fact]
    public async Task Sin_ventas_del_POS_no_hay_con_que_comparar_y_lo_dice()
    {
        await using var t = await TiendaAsync(vender: false);
        await using (var db = t.Contexto())
        {
            // Sin las copias de F2 tampoco (en esa sucursal no se cobra nada en el POS).
            db.Set<TrabajoImpresion>().RemoveRange(db.Set<TrabajoImpresion>().Where(x => x.Tipo != TipoTrabajoImpresion.Impresion));
            await db.SaveChangesAsync();
        }

        var b = (await ReporteAsync(t)).Bitacora!;

        Assert.True(b.SinVentasDelPos);
        Assert.All(b.Horas.Concat(b.Dias), h => Assert.Equal((null, TextosDeLaBitacora.SinVentasDelPos), (h.PosibleSinCobrar, h.SinEstimar)));
        // Lo contado sí se ve.
        Assert.Equal(25L, Assert.Single(b.Dias).CarasCopiadas);
    }
}
