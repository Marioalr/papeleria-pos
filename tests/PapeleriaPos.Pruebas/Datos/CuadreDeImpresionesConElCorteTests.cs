using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Datos;
using PapeleriaPos.Impresiones;
using PapeleriaPos.Impresiones.Contratos;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Turnos;
using PapeleriaPos.Nucleo.Ventas;

namespace PapeleriaPos.Pruebas.Datos;

/// <summary>
/// Impresiones por período contra el corte (auditoría 2, A8-07): el reporte cuenta por el día en que se imprimió y el corte por el día en que se
/// cobró, y los servicios con su producto van en su propio renglón. El reporte explica cada paso del uno al otro, y lo que no se explica sale
/// con sus ventas. Montos inventados.
/// </summary>
public sealed class CuadreDeImpresionesConElCorteTests
{
    /// <summary>Hoy en las pruebas: el miércoles 21 de octubre de 2026 a la 1:30 de la tarde.</summary>
    private static readonly DateTime Ahora = new(2026, 10, 21, 13, 30, 0);

    private static readonly DateOnly Martes = new(2026, 10, 20);
    private static readonly DateOnly Hoy = new(2026, 10, 21);

    private static DateTime A(int dia, int hora, int minuto = 0) => TiendaDeReportes.A(2026, 10, dia, hora, minuto);

    private static TrabajoImpresion Trabajo(TiendaDeReportes t, DateTime impreso, long precio, EstadoCobroImpresion cobro = EstadoCobroImpresion.PorCobrar,
        Guid? venta = null, DateTime? cobroUtc = null, Guid? servicio = null, string documento = "Tarea.pdf") => new()
    {
        SucursalId = t.Matriz.Id, CajaId = t.Caja.Id, Tipo = TipoTrabajoImpresion.Impresion, AtendioId = t.Ana.Id, Pc = "CAJA1", Cola = "Cola",
        Documento = documento, ImpresoUtc = impreso, Paginas = 1, Copias = 1, Caras = 1, Hojas = 1, Tamano = "Carta", TipoPapel = "Bond",
        Calidad = "Normal", DetalleJson = "{}", CostoCentavos = precio / 4, PrecioCentavos = precio, Cobro = cobro, VentaId = venta, CobroUtc = cobroUtc,
        ServicioId = servicio,
    };

    private static async Task<ImpresionesPorPeriodoDto> ReporteAsync(TiendaDeReportes t, DateOnly dia)
    {
        await using var db = t.Contexto();
        return await new ReporteImpresionesPorPeriodo(db).ArmarAsync(t.Caja.Id, t.Luis.Id, dia, dia);
    }

    /// <summary>Se devuelve el renglón «Impresiones» de la venta: sus impresiones vuelven a estar por cobrar, como al devolverlo en la caja.</summary>
    private static async Task DevolverImpresionesAsync(TiendaDeReportes t, Venta venta, Turno turno, DateTime fechaUtc, params Guid[] trabajos)
    {
        await using var db = t.Contexto();
        var guardada = await db.Ventas.Include(v => v.Lineas).Include(v => v.Cobros).SingleAsync(v => v.Id == venta.Id);
        var linea = guardada.Lineas.Single(l => l.EsImpresiones);
        var devolucion = CalculoDevolucion.Armar(guardada, [new LineaPorDevolver(linea.Id, Cantidad.Piezas(1))], turno.CajaId, turno.Id, turno.CajeroId,
            "No era", fechaUtc);
        CalculoDevolucion.Aplicar(guardada, devolucion);
        db.Devoluciones.Add(devolucion);
        foreach (var id in trabajos)
            (await db.Set<TrabajoImpresion>().FindAsync(id))!.Liberar();
        await db.SaveChangesAsync();
    }

    /// <summary>
    /// El martes 20 y hoy:
    /// <list type="bullet">
    /// <item>Martes, 10:00, una impresión de $15 cobrada a las 10:05 (venta 1).</item>
    /// <item>Martes, 23:50, una de $20 cobrada hoy a las 9:30 (venta 2): cuenta el martes en el reporte y hoy en el corte.</item>
    /// <item>Hoy, 9:00, una de $10 en la venta 2, con una de Control Print de $5: el renglón «Impresiones» de la venta 2 lleva $35.</item>
    /// <item>Hoy, 9:10, un recibo de luz marcado como servicio por $25 en la venta 2: va en su propio renglón, con su producto.</item>
    /// <item>Hoy, 9:20, una de $8 cobrada a las 11:00 (venta 3), que a las 12:00 se devuelve: vuelve a estar por cobrar.</item>
    /// <item>Hoy, 10:00, una de $12 por cobrar.</item>
    /// </list>
    /// </summary>
    private static async Task<TiendaDeReportes> TiendaAsync()
    {
        var t = await TiendaDeReportes.CrearAsync(Ahora);
        var turno = await t.TurnoAsync(t.Ana, A(20, 8));
        var recibo = new ServicioDeImpresion
        {
            SucursalId = t.Matriz.Id, Clave = "recibo-cfe", Nombre = "Recibo de luz", CobradoCentavos = 2500, PrecioImpresionCentavos = 500,
            UsuarioId = t.Ana.Id, MarcadoUtc = A(21, 9, 15),
        };
        var v1 = await t.CobrarAsync(turno, A(20, 10, 5), v => v.FijarImpresiones(1500, 375));
        var v2 = await t.CobrarAsync(turno, A(21, 9, 30), v =>
        {
            v.FijarImpresiones(2000 + 1000 + 500, 875);
            var producto = new ImpresionesComoProducto(t.Engargolado.Variante.Id, t.Engargolado.Pieza.Id, UnidadBase.Pieza, 2500);
            v.FijarServiciosDeImpresiones([new ServicioEnLaVenta("recibo-cfe", "Recibo de luz", producto, false, 1, 2500, 125)]);
        });
        var v3 = await t.CobrarAsync(turno, A(21, 11), v => v.FijarImpresiones(800, 200));
        var devuelta = Trabajo(t, A(21, 9, 20), 800, EstadoCobroImpresion.Cobrada, v3.Id, A(21, 11));
        await using (var db = t.Contexto())
        {
            db.Set<ServicioDeImpresion>().Add(recibo);
            db.Set<TrabajoImpresion>().AddRange(
                Trabajo(t, A(20, 10), 1500, EstadoCobroImpresion.Cobrada, v1.Id, A(20, 10, 5)),
                Trabajo(t, A(20, 23, 50), 2000, EstadoCobroImpresion.Cobrada, v2.Id, A(21, 9, 30)),
                Trabajo(t, A(21, 9), 1000, EstadoCobroImpresion.Cobrada, v2.Id, A(21, 9, 30)),
                Trabajo(t, A(21, 9, 10), 2500, EstadoCobroImpresion.Cobrada, v2.Id, A(21, 9, 30), recibo.Id, "recibo_cfe.pdf"),
                devuelta,
                Trabajo(t, A(21, 10), 1200));
            db.Set<TrabajoControlPrintCobrado>().Add(new TrabajoControlPrintCobrado
            {
                SucursalId = t.Matriz.Id, TrabajoId = 1234, DetectadoUtc = A(21, 8, 50), VentaId = v2.Id, Documento = "Copia.pdf", Pc = "CAJA2",
                PrecioCentavos = 500, CostoCentavos = 100, CobradoUtc = A(21, 9, 30),
            });
            await db.SaveChangesAsync();
        }
        await DevolverImpresionesAsync(t, v3, turno, A(21, 12), devuelta.Id);
        return t;
    }

    [Fact]
    public async Task El_reporte_explica_paso_por_paso_como_se_llega_al_corte_de_cada_dia()
    {
        await using var t = await TiendaAsync();

        // Hoy: el reporte dice $35 (lo impreso hoy que se cobró) y el corte $43; no son iguales, y cada paso lo explica.
        var hoy = await ReporteAsync(t, Hoy);
        var cuadre = hoy.Cuadre!;
        Assert.Equal(3500, hoy.Totales.CobradoCentavos);
        Assert.Equal((await t.CorteDelDiaAsync(Hoy)).ImpresionesCentavos, cuadre.EnElCorte);
        Assert.Equal(
            (3500L, 0L, 0, 2000L, 1, 5500L, 2500L, 500L, 800L, 4300L, 0L),
            (cuadre.CobradoDeLoImpreso, cuadre.CobradoOtroDia, cuadre.CuantasCobradasOtroDia, cuadre.ImpresoOtroDia, cuadre.CuantasImpresasOtroDia,
             cuadre.CobradoEnEstosDias, cuadre.ConSuProducto, cuadre.DeControlPrint, cuadre.Devuelto, cuadre.EnElCorte, cuadre.PorRevisar));
        Assert.Empty(cuadre.VentasPorRevisar);

        // El martes: lo de las 23:50 se cobró hoy.
        var martes = await ReporteAsync(t, Martes);
        Assert.Equal((await t.CorteDelDiaAsync(Martes)).ImpresionesCentavos, martes.Cuadre!.EnElCorte);
        Assert.Equal((3500L, 2000L, 1, 0L, 1500L, 1500L, 0L),
            (martes.Cuadre.CobradoDeLoImpreso, martes.Cuadre.CobradoOtroDia, martes.Cuadre.CuantasCobradasOtroDia, martes.Cuadre.ImpresoOtroDia,
             martes.Cuadre.CobradoEnEstosDias, martes.Cuadre.EnElCorte, martes.Cuadre.PorRevisar));

        // Los dos días juntos: lo de las 23:50 ya no es de otro día.
        await using var db = t.Contexto();
        var dos = (await new ReporteImpresionesPorPeriodo(db).ArmarAsync(t.Caja.Id, t.Luis.Id, Martes, Hoy)).Cuadre!;
        Assert.Equal((0L, 0L, 7000L, 5800L, 0L), (dos.CobradoOtroDia, dos.ImpresoOtroDia, dos.CobradoEnEstosDias, dos.EnElCorte, dos.PorRevisar));
    }

    [Fact]
    public async Task Lo_que_no_se_explica_sale_con_sus_ventas()
    {
        await using var t = await TiendaAsync();
        var turno = await t.TurnoAsync(t.Beto, A(21, 8));
        // Dos ventas en que el renglón no lleva lo que dicen sus impresiones: una que cambió de precio después de cobrarse ($30 en el renglón, $42 en
        // la impresión) y otra marcada «no vendida» después de cobrarse ($10 en el renglón, nada en sus impresiones).
        var cambiada = await t.CobrarAsync(turno, A(21, 12, 10), v => v.FijarImpresiones(3000, 750));
        var noVendida = await t.CobrarAsync(turno, A(21, 12, 20), v => v.FijarImpresiones(1000, 250));
        await using (var db = t.Contexto())
        {
            db.Set<TrabajoImpresion>().AddRange(
                Trabajo(t, A(21, 12), 4200, EstadoCobroImpresion.Cobrada, cambiada.Id, A(21, 12, 10)),
                Trabajo(t, A(21, 12, 5), 1000, EstadoCobroImpresion.NoVendida, noVendida.Id, A(21, 12, 20)));
            await db.SaveChangesAsync();
        }

        var cuadre = (await ReporteAsync(t, Hoy)).Cuadre!;

        Assert.Equal((await t.CorteDelDiaAsync(Hoy)).ImpresionesCentavos, cuadre.EnElCorte);
        Assert.Equal(3000 + 1000 - 4200, cuadre.PorRevisar);
        Assert.Equal(
            [(cambiada.FolioTexto!, 3000L, 4200L), (noVendida.FolioTexto!, 1000L, 0L)],
            cuadre.VentasPorRevisar.Select(v => (v.Folio, v.EnElRenglon, v.DeSusImpresiones)));
        Assert.Equal(HoraMexico.ALocal(A(21, 12, 10)), cuadre.VentasPorRevisar[0].CobradaLocal);
        Assert.StartsWith("Quedan $2.00 sin explicar entre las impresiones y el corte",
            TextosDeImpresionesPorPeriodo.PorRevisar(PapeleriaPos.Interfaz.Formato.Dinero(Math.Abs(cuadre.PorRevisar))));
    }
}
