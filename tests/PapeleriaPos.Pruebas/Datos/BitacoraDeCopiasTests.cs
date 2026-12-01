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
    private static async Task<TiendaDeReportes> TiendaAsync(bool rastreo = true, bool vender = true)
    {
        var t = await TiendaDeReportes.CrearAsync(Ahora);
        await using (var db = t.Contexto())
        {
            var wf = new Impresora { SucursalId = t.Matriz.Id, Numero = 1, Nombre = "WF-6590" };
            db.Set<Impresora>().Add(wf);
            foreach (var (cuando, contador, copias, color) in new[] { (A(9), 1000L, 400L, 0L), (A(9, 40), 1030L, 420L, 2L), (A(10, 20), 1060L, 425L, 2L) })
                db.Set<LecturaImpresora>().Add(new LecturaImpresora
                {
                    SucursalId = t.Matriz.Id, ImpresoraId = wf.Id, TomadaUtc = cuando, Contador = contador, ContadorCopias = copias, ContadorCopiasColor = color,
                    Serie = "X1",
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
        return await new ReporteImpresionesPorPeriodo(db).ArmarAsync(t.Caja.Id, t.Luis.Id, Hoy, Hoy, porMonto: cuadernoPorMonto ? [t.Cuaderno.Variante.Id] : []);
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
        await using (var db = t.Contexto())
        {
            // Ocho días de antes, cada uno con 2 copias sin cobrar a las 9.
            var wf = await db.Set<Impresora>().SingleAsync();
            for (var k = 0; k < 8; k++)
            {
                var dia = 13 + k;
                foreach (var (minuto, mas) in new[] { (0, 0), (30, 2) })
                    db.Set<LecturaImpresora>().Add(new LecturaImpresora
                    {
                        SucursalId = t.Matriz.Id, ImpresoraId = wf.Id, TomadaUtc = TiendaDeReportes.A(2026, 10, dia, 9, minuto), Contador = 500 + 2 * k + mas,
                        ContadorCopias = 200 + 2 * k + mas, ContadorCopiasColor = 0, Serie = "X1",
                    });
            }
            await db.SaveChangesAsync();
        }
        // Esos días se cobró algo en el POS (si no, no hay con qué comparar).
        for (var k = 0; k < 8; k++)
        {
            var turno = await t.TurnoAsync(t.Beto, TiendaDeReportes.A(2026, 10, 13 + k, 8), TiendaDeReportes.A(2026, 10, 13 + k, 20));
            await t.VenderAsync(turno, TiendaDeReportes.A(2026, 10, 13 + k, 12), [(t.Goma, 1)]);
        }

        var b = (await ReporteAsync(t, cuadernoPorMonto: false)).Bitacora!;

        Assert.Equal(new RangoDeLaBitacoraDto(2, 2, 8), b.NormalPorDia);
        Assert.Equal(new RangoDeLaBitacoraDto(2, 2, 8), b.NormalPorHora);
        var diez = Assert.Single(b.Horas, h => h.Inicio.Hour == 10);
        Assert.Equal("Fuera de lo normal: 5 caras posibles sin cobrar, y lo usual en una hora es de 2 a 2.", diez.FueraDeLoNormal);
        Assert.StartsWith("Fuera de lo normal:", Assert.Single(b.Dias).FueraDeLoNormal);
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
