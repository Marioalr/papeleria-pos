using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Impresiones;
using PapeleriaPos.Impresiones.Contratos;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Control;
using PapeleriaPos.Nucleo.Ventas;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// Cambiar el precio de impresiones por cobrar, por la API (2026-11-29, aprobado por el dueño; docs/propuestas/cambiar-precio-de-una-impresion.md):
/// con «Cambiar un precio en la venta» en el nivel de cada quien (el dueño, «Puede»: sin motivo; el cajero, «Con autorización»: con ella y con el
/// motivo), nunca debajo del costo, en la bitácora como un renglón de la venta, y se cobra en «Impresiones» con el precio nuevo.
/// </summary>
public sealed class PrecioDeImpresionesApiTests(ServicioConVariasImpresoras servicio) : IClassFixture<ServicioConVariasImpresoras>
{
    private static string Ruta(CajaDto caja) => $"api/sucursales/{caja.SucursalId}/impresiones";

    [Fact]
    public async Task Quien_puede_lo_cambia_sin_motivo_queda_en_la_bitacora_y_se_cobra_con_el_nuevo()
    {
        var (http, caja, cajero, dueno) = await ApiDeImpresoras.AbrirAsync(servicio.Fabrica);
        var tesis = ApiDeImpresoras.Trabajo(caja, "Tesis de prueba.pdf", 12, DateTime.UtcNow, null);
        await ApiDeImpresoras.Leer<object>(await http.PostAsJsonAsync("api/impresiones", tesis));
        var calculado = (await PorCobrarAsync(http, caja, dueno)).Single(t => t.Id == tesis.Id).PrecioCentavos;

        var cambiada = Assert.Single(await ApiDeImpresoras.Leer<List<ImpresionPorCobrarDto>>(await http.PostAsJsonAsync($"{Ruta(caja)}/precio",
            new SolicitudPrecioImpresiones(dueno.UsuarioId, [tesis.Id], calculado + 2000, CajaId: caja.Id))));
        Assert.Equal(calculado + 2000, cambiada.PrecioCentavos);
        Assert.Equal((calculado, dueno.Nombre, (string?)null), (cambiada.PrecioCambiado!.AntesCentavos, cambiada.PrecioCambiado.Por, cambiada.PrecioCambiado.Nota));
        // F2 (y el celular, que lee lo mismo) ya la ven así, con quién la cambió.
        var enF2 = (await PorCobrarAsync(http, caja, cajero)).Single(t => t.Id == tesis.Id);
        Assert.Equal((calculado + 2000, calculado, dueno.Nombre), (enF2.PrecioCentavos, enF2.PrecioCambiado!.AntesCentavos, enF2.PrecioCambiado.Por));

        await using (var db = servicio.Base())
        {
            // Con su «Impresión N», no con el nombre del documento: la bitácora sube al central y el nombre no (revisión del PR #269).
            var numero = await db.Set<TrabajoImpresion>().Where(t => t.Id == tesis.Id).Select(t => t.NumeroDelDia).SingleAsync();
            Assert.NotNull(numero);
            Assert.Equal(numero, enF2.NumeroDelDia);
            var registro = await db.Bitacora.AsNoTracking()
                .Where(b => b.Accion == AccionControlada.CambiarPrecio && b.Detalle.StartsWith($"Precio de «Impresión {numero}»:")).SingleAsync();
            Assert.Equal($"Precio de «Impresión {numero}»: {Dinero(calculado)} → {Dinero(calculado + 2000)}", registro.Detalle);
            Assert.DoesNotContain(await db.Bitacora.AsNoTracking().Select(b => b.Detalle).ToListAsync(), d => d.Contains("Tesis de prueba"));
            Assert.Equal((dueno.UsuarioId, ResultadoBitacora.Hecho), (registro.UsuarioId!.Value, registro.Resultado));
        }

        // Se cobra como siempre: una línea «Impresiones», con el precio nuevo.
        var turno = await TurnoAsync(http, caja, cajero);
        var ticket = await ApiDeImpresoras.Leer<TicketDto>(await http.PostAsJsonAsync("api/ventas",
            new SolicitudCobro(caja.Id, turno.Id, cajero.UsuarioId, [], [new CobroSolicitado(FormaPago.Efectivo, 100000)], Impresiones: [tesis.Id])));
        Assert.Equal(("Impresiones", calculado + 2000), (Assert.Single(ticket.Lineas).Descripcion, ticket.TotalCentavos));
        // Ya cobrada, no cambia ni vuelve.
        Assert.False((await http.PostAsJsonAsync($"{Ruta(caja)}/precio/volver", new SolicitudVolverAlPrecio(dueno.UsuarioId, [tesis.Id]))).IsSuccessStatusCode);
    }

    [Fact]
    public async Task Con_autorizacion_pide_el_motivo_y_la_autorizacion_y_nunca_debajo_del_costo()
    {
        var (http, caja, cajero, dueno) = await ApiDeImpresoras.AbrirAsync(servicio.Fabrica);
        var hoja = ApiDeImpresoras.Trabajo(caja, "Una hoja de prueba.pdf", 2, DateTime.UtcNow, null);
        await ApiDeImpresoras.Leer<object>(await http.PostAsJsonAsync("api/impresiones", hoja));
        var antes = (await PorCobrarAsync(http, caja, dueno)).Single(t => t.Id == hoja.Id);
        var nuevo = antes.PrecioCentavos + 500;

        // El cajero lo tiene «Con autorización»: sin motivo no, y con motivo pero sin autorización, tampoco.
        var sinMotivo = await http.PostAsJsonAsync($"{Ruta(caja)}/precio", new SolicitudPrecioImpresiones(cajero.UsuarioId, [hoja.Id], nuevo));
        Assert.False(sinMotivo.IsSuccessStatusCode);
        Assert.Contains(TextosDelPrecio.FaltaElMotivo, await sinMotivo.Content.ReadAsStringAsync());
        var sinAutorizacion = await http.PostAsJsonAsync($"{Ruta(caja)}/precio",
            new SolicitudPrecioImpresiones(cajero.UsuarioId, [hoja.Id], nuevo, "papel opalina"));
        Assert.False(sinAutorizacion.IsSuccessStatusCode);
        Assert.Equal(antes.PrecioCentavos, (await PorCobrarAsync(http, caja, dueno)).Single(t => t.Id == hoja.Id).PrecioCentavos);

        // Con la del dueño y el motivo, sí.
        var autorizacion = await ApiDeImpresoras.Leer<AutorizacionDto>(await http.PostAsJsonAsync("api/autorizaciones",
            new SolicitudAutorizacion(AccionControlada.CambiarPrecio, caja.SucursalId, caja.Id, cajero.UsuarioId, "dueno", "3333", nuevo, "Precio")));
        var cambiada = Assert.Single(await ApiDeImpresoras.Leer<List<ImpresionPorCobrarDto>>(await http.PostAsJsonAsync($"{Ruta(caja)}/precio",
            new SolicitudPrecioImpresiones(cajero.UsuarioId, [hoja.Id], nuevo, "papel opalina", autorizacion.Id, caja.Id))));
        Assert.Equal((nuevo, "papel opalina"), (cambiada.PrecioCentavos, cambiada.PrecioCambiado!.Nota));
        await using (var db = servicio.Base())
        {
            var registro = await db.Bitacora.AsNoTracking()
                .Where(b => b.Accion == AccionControlada.CambiarPrecio && b.Detalle.StartsWith($"Precio de «Impresión {antes.NumeroDelDia}»:")).SingleAsync();
            Assert.Equal(ResultadoBitacora.Autorizado, registro.Resultado);
            Assert.EndsWith("Motivo: papel opalina", registro.Detalle);
        }

        // Debajo del costo, nunca: ni el dueño.
        await using (var db = servicio.Base())
        {
            var costo = (await db.Set<TrabajoImpresion>().AsNoTracking().SingleAsync(t => t.Id == hoja.Id)).CostoCentavos;
            var debajo = await http.PostAsJsonAsync($"{Ruta(caja)}/precio", new SolicitudPrecioImpresiones(dueno.UsuarioId, [hoja.Id], costo - 1));
            Assert.False(debajo.IsSuccessStatusCode);
            Assert.Contains("debajo de lo que cuesta imprimirla", await debajo.Content.ReadAsStringAsync());
        }

        // Vuelve al de antes (el dueño, sin motivo).
        var vuelta = Assert.Single(await ApiDeImpresoras.Leer<List<ImpresionPorCobrarDto>>(await http.PostAsJsonAsync($"{Ruta(caja)}/precio/volver",
            new SolicitudVolverAlPrecio(dueno.UsuarioId, [hoja.Id]))));
        Assert.Equal((antes.PrecioCentavos, (PrecioCambiadoDto?)null), (vuelta.PrecioCentavos, vuelta.PrecioCambiado));
    }

    [Fact]
    public async Task El_lote_se_cambia_con_el_total_y_sale_en_el_Excel()
    {
        var (http, caja, _, dueno) = await ApiDeImpresoras.AbrirAsync(servicio.Fabrica);
        var ahora = DateTime.UtcNow;
        var a = ApiDeImpresoras.Trabajo(caja, "Lote A de prueba.pdf", 3, ahora, null);
        var b = ApiDeImpresoras.Trabajo(caja, "Lote B de prueba.pdf", 5, ahora, null);
        await ApiDeImpresoras.Leer<object>(await http.PostAsJsonAsync("api/impresiones", a));
        await ApiDeImpresoras.Leer<object>(await http.PostAsJsonAsync("api/impresiones", b));
        var antes = (await PorCobrarAsync(http, caja, dueno)).Where(t => t.Id == a.Id || t.Id == b.Id).Sum(t => t.PrecioCentavos);

        var cambiadas = await ApiDeImpresoras.Leer<List<ImpresionPorCobrarDto>>(await http.PostAsJsonAsync($"{Ruta(caja)}/precio",
            new SolicitudPrecioImpresiones(dueno.UsuarioId, [a.Id, b.Id], 5000, "todo en $50")));
        Assert.Equal(5000, cambiadas.Sum(t => t.PrecioCentavos));
        Assert.Equal(antes, cambiadas.Sum(t => t.PrecioCambiado!.AntesCentavos));
        await using (var db = servicio.Base())
            Assert.Contains(await db.Bitacora.AsNoTracking().Where(b => b.Accion == AccionControlada.CambiarPrecio).Select(b => b.Detalle).ToListAsync(),
                d => d.StartsWith("Precio de 2 impresiones («Impresión ", StringComparison.Ordinal) && d.Contains("» y 1 más)", StringComparison.Ordinal)
                    && !d.Contains("Lote", StringComparison.Ordinal));

        // «Impresiones por período»: cada una, con el de antes y quién lo cambió.
        var reporte = await ApiDeImpresoras.Leer<ImpresionesPorPeriodoDto>(
            await http.GetAsync($"api/cajas/{caja.Id}/reportes/impresiones?usuarioId={dueno.UsuarioId}"));
        var enElReporte = reporte.PreciosCambiados!.Where(c => c.Id == a.Id || c.Id == b.Id).ToList();
        Assert.Equal(2, enElReporte.Count);
        Assert.All(enElReporte, c => Assert.Equal((dueno.Nombre, "todo en $50"), (c.Cambio, c.Nota)));
        Assert.Equal(5000 - antes, enElReporte.Sum(c => c.DiferenciaCentavos));

        // Y en el Excel, en su hoja (revisión del PR #257: la prueba decía «el Excel» y solo revisaba el reporte).
        var excel = await http.GetAsync($"api/cajas/{caja.Id}/reportes/impresiones/excel?usuarioId={dueno.UsuarioId}");
        Assert.True(excel.IsSuccessStatusCode, await excel.Content.ReadAsStringAsync());
        using var libro = new ClosedXML.Excel.XLWorkbook(new MemoryStream(await excel.Content.ReadAsByteArrayAsync()));
        var renglones = libro.Worksheet(PapeleriaPos.Servicio.Excel.ExcelDeImpresiones.HojaPreciosCambiados).Table("TablaPreciosCambiados").DataRange.Rows()
            .Where(r => r.Field("Documento").GetString().StartsWith("Lote ", StringComparison.Ordinal) && r.Field("Nota").GetString() == "todo en $50")
            .ToList();
        Assert.Equal(2, renglones.Count);
        Assert.All(renglones, r => Assert.Equal(dueno.Nombre, r.Field("Lo cambió").GetString()));
        Assert.Equal((5000 - antes) / 100m, renglones.Sum(r => r.Field("Diferencia").GetValue<decimal>()));
    }

    private static async Task<List<ImpresionPorCobrarDto>> PorCobrarAsync(HttpClient http, CajaDto caja, SesionDto quien) =>
        (await http.GetFromJsonAsync<List<ImpresionPorCobrarDto>>($"{Ruta(caja)}/por-cobrar?usuarioId={quien.UsuarioId}"))!;

    private static async Task<TurnoDto> TurnoAsync(HttpClient http, CajaDto caja, SesionDto cajero) =>
        (await http.GetAsync($"api/cajas/{caja.Id}/turno")) is { StatusCode: HttpStatusCode.NoContent }
            ? await ApiDeImpresoras.Leer<TurnoDto>(await http.PostAsJsonAsync("api/turnos", new SolicitudTurno(caja.Id, cajero.UsuarioId, 50000)))
            : (await http.GetFromJsonAsync<TurnoDto>($"api/cajas/{caja.Id}/turno"))!;

    private static string Dinero(long centavos) => PapeleriaPos.Datos.AlertasTelegram.Dinero(centavos);
}
