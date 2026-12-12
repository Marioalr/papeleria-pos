using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Central;
using PapeleriaPos.Nucleo.Clientes;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Ventas;
using static PapeleriaPos.Pruebas.Datos.TiendaDeReportes;

namespace PapeleriaPos.Pruebas.Datos;

/// <summary>
/// El efectivo del corte del día y su redondeo (A13-55): la suma de las formas de pago menos el redondeo coincide con lo vendido,
/// también en un día con efectivo, tarjeta, fiado, una impresión con redondeo, una venta cancelada y una devolución.
/// </summary>
public sealed class EfectivoDelDiaTests
{
    private static readonly DateTime Ahora = new(2026, 10, 21, 13, 30, 0);
    private static readonly DateOnly Hoy = DateOnly.FromDateTime(Ahora);

    [Fact]
    public async Task El_corte_del_dia_suma_el_redondeo_y_las_formas_de_pago_cuadran_con_lo_vendido()
    {
        await using var t = await CrearAsync(Ahora);
        var cliente = new ClienteRegistrado { Nombre = "Cliente de prueba", SucursalId = t.Matriz.Id, LimiteCreditoCentavos = 100_000 };
        await using (var db = t.Contexto())
        {
            db.Add(cliente);
            await db.SaveChangesAsync();
        }
        var turno = await t.TurnoAsync(t.Ana, A(2026, 10, 21, 8));

        // 1. Venta en efectivo exacto: $10.00 (1000).
        var efectivo = await t.VenderAsync(turno, A(2026, 10, 21, 9), [(t.Pluma, 1)]);
        // 2. Venta con impresión y redondeo: goma ($12.50) + impresión ($7.30) = $19.80, redondeado +$0.50 en efectivo -> $20.30 cobrados.
        var redondeada = new Venta
        {
            SucursalId = t.Matriz.Id, CajaId = t.Caja.Id, TurnoId = turno.Id, CajeroId = turno.CajeroId, Serie = t.Caja.Serie,
            CreadaUtc = A(2026, 10, 21, 9, 30),
        };
        Agregar(redondeada, t.Goma, 1);
        redondeada.FijarImpresiones(730, 210);
        redondeada.Pagar(9001, [new CobroSolicitado(FormaPago.Efectivo, 5000)], A(2026, 10, 21, 9, 30), alPesoDeAntes: true);
        await using (var db = t.Contexto())
        {
            db.Ventas.Add(redondeada);
            await db.SaveChangesAsync();
        }
        // 3. Venta con tarjeta: $35.00 (3500).
        await t.VenderAsync(turno, A(2026, 10, 21, 10), [(t.Engargolado, 1)],
            cobros: new CobroSolicitado(FormaPago.Tarjeta, 3500, "Aut 1"));
        // 4. Venta fiada: 2 cuadernos = $80.00 (8000).
        var fiado = await t.CobrarAsync(turno, A(2026, 10, 21, 10, 30), v =>
        {
            v.ClienteId = cliente.Id;
            Agregar(v, t.Cuaderno, 2);
        }, new CobroSolicitado(FormaPago.Credito, 8000));
        // 5. Venta con redondeo que después se cancela: no debe contar en RedondeoCentavos ni en VendidoCentavos.
        var cancelada = await t.VenderAlPesoDeAntesAsync(turno, A(2026, 10, 21, 11), [(t.Goma, 1)]);
        await t.CancelarAsync(cancelada, A(2026, 10, 21, 11, 5));
        // 6. Devolución en efectivo del día ($10.00) y de un cuaderno fiado ($40.00): no cambian VendidoCentavos ni RedondeoCentavos del corte.
        await t.DevolverAsync(efectivo, t.Pluma, 1, turno, A(2026, 10, 21, 12));
        await t.DevolverAsync(fiado, t.Cuaderno, 1, turno, A(2026, 10, 21, 12, 10));

        var corte = await t.CorteDelDiaAsync(Hoy);
        var reporte = await t.ReporteAsync(PeriodoReporte.Hoy);

        // Vendido: 1000 + 1980 + 3500 + 8000 = 14480. Efectivo cobrado: 1000 + 2030 = 3030. Redondeo: +50.
        Assert.Equal((4, 14480L, 3030L, 3500L, 0L, 8000L, 50L, 5000L),
            (corte.Tickets, corte.VendidoCentavos, corte.EfectivoCentavos, corte.TarjetaCentavos, corte.TransferenciaCentavos,
             corte.FiadoCentavos, corte.RedondeoCentavos, corte.DevolucionesCentavos));
        Assert.Equal(corte.VendidoCentavos,
            corte.EfectivoCentavos - corte.RedondeoCentavos + corte.TarjetaCentavos + corte.TransferenciaCentavos + corte.FiadoCentavos);
        Assert.Equal(50L, PartidasDelCorte.De(corte)["cobros.redondeo"]);

        // Reportes › Hoy › Formas de pago ya resta las devoluciones y el redondeo: efectivo = 3030 - 50 - 1000 = 1980.
        Assert.Equal(1980L, reporte.FormasDePago.Single(f => f.Forma == FormaPago.Efectivo).Centavos);
        Assert.Equal(reporte.Actual.VentaCentavos, reporte.FormasDePago.Sum(f => f.Centavos));
        Assert.Equal(corte.VendidoCentavos - corte.DevolucionesCentavos, reporte.Actual.VentaCentavos);
    }

    [Fact]
    public async Task El_redondeo_negativo_y_las_transferencias_tambien_cuadran_con_lo_vendido()
    {
        await using var t = await CrearAsync(Ahora);
        var turno = await t.TurnoAsync(t.Ana, A(2026, 10, 21, 8));

        // 1. Venta redondeada hacia abajo: pluma ($10.00) + artículo común ($7.20) = $17.20 -> al peso de antes cobra $17.00 (redondeo -20).
        var haciaAbajo = new Venta
        {
            SucursalId = t.Matriz.Id, CajaId = t.Caja.Id, TurnoId = turno.Id, CajeroId = turno.CajeroId, Serie = t.Caja.Serie,
            CreadaUtc = A(2026, 10, 21, 9),
        };
        Agregar(haciaAbajo, t.Pluma, 1);
        haciaAbajo.AgregarArticuloComun("Recuerdo", 720, Cantidad.Piezas(1));
        haciaAbajo.Pagar(9101, [new CobroSolicitado(FormaPago.Efectivo, 2000)], A(2026, 10, 21, 9), alPesoDeAntes: true);
        await using (var db = t.Contexto())
        {
            db.Ventas.Add(haciaAbajo);
            await db.SaveChangesAsync();
        }
        // 2. Venta por transferencia: $40.00 (4000).
        await t.VenderAsync(turno, A(2026, 10, 21, 10), [(t.Cuaderno, 1)],
            cobros: new CobroSolicitado(FormaPago.Transferencia, 4000, "Ref 1"));
        // 3. Devolución parcial sobre la venta redondeada (pluma = $10.00): no altera RedondeoCentavos ni VendidoCentavos del corte.
        await t.DevolverAsync(haciaAbajo, t.Pluma, 1, turno, A(2026, 10, 21, 11));

        var corte = await t.CorteDelDiaAsync(Hoy);

        Assert.Equal((2, 5720L, 1700L, 0L, 4000L, 0L, -20L, 1000L),
            (corte.Tickets, corte.VendidoCentavos, corte.EfectivoCentavos, corte.TarjetaCentavos, corte.TransferenciaCentavos,
             corte.FiadoCentavos, corte.RedondeoCentavos, corte.DevolucionesCentavos));
        Assert.Equal(corte.VendidoCentavos,
            corte.EfectivoCentavos - corte.RedondeoCentavos + corte.TarjetaCentavos + corte.TransferenciaCentavos + corte.FiadoCentavos);
        Assert.Equal(-20L, PartidasDelCorte.De(corte)["cobros.redondeo"]);
    }
}
