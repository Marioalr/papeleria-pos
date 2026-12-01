using System.Net;
using System.Net.Http.Json;
using PapeleriaPos.Impresiones.Contratos;
using PapeleriaPos.Nucleo.Contratos;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// «Rastreo de copias» por la API (docs/propuestas/cuenta-de-copias.md, paso 1): apagado al llegar; quien tiene «Configuración de la tienda» lo
/// enciende; con él, Impresiones por período trae la bitácora y su Excel la hoja «Bitácora de copias». Un cajero no lo cambia.
/// </summary>
public sealed class BitacoraDeCopiasApiTests(ServicioConVariasImpresoras servicio) : IClassFixture<ServicioConVariasImpresoras>
{
    [Fact]
    public async Task Apagado_al_llegar_el_dueno_lo_enciende_y_el_reporte_y_su_Excel_traen_la_bitacora()
    {
        var (http, caja, cajero, dueno) = await ApiDeImpresoras.AbrirAsync(servicio.Fabrica);
        var ruta = $"api/sucursales/{caja.SucursalId}/rastreo-de-copias";
        Assert.False((await http.GetFromJsonAsync<RastreoDeCopiasDto>(ruta))!.Encendido);
        var reporte = $"api/cajas/{caja.Id}/reportes/impresiones?usuarioId={dueno.UsuarioId}";
        Assert.Null((await ApiDeImpresoras.Leer<ImpresionesPorPeriodoDto>(await http.GetAsync(reporte))).Bitacora);
        // Apagado, el Excel queda como antes: sin las hojas de la bitácora.
        Assert.False(await TieneLaBitacoraAsync(http, caja.Id, dueno.UsuarioId));

        // Un cajero no lo cambia.
        var negado = await http.PutAsJsonAsync($"api/cajas/{caja.Id}/configuracion/rastreo-de-copias", new SolicitudRastreoDeCopias(cajero.UsuarioId, true, []));
        Assert.False(negado.IsSuccessStatusCode);
        Assert.NotEqual(HttpStatusCode.InternalServerError, negado.StatusCode);

        var encendido = await ApiDeImpresoras.Leer<RastreoDeCopiasDto>(await http.PutAsJsonAsync($"api/cajas/{caja.Id}/configuracion/rastreo-de-copias",
            new SolicitudRastreoDeCopias(dueno.UsuarioId, true, [])));
        Assert.True(encendido.Encendido);
        Assert.True((await http.GetFromJsonAsync<RastreoDeCopiasDto>(ruta))!.Encendido);

        var tesis = ApiDeImpresoras.Trabajo(caja, "Bitácora de prueba.pdf", 4, DateTime.UtcNow, null);
        await ApiDeImpresoras.Leer<object>(await http.PostAsJsonAsync("api/impresiones", tesis));
        var bitacora = (await ApiDeImpresoras.Leer<ImpresionesPorPeriodoDto>(await http.GetAsync(reporte))).Bitacora!;
        Assert.True(bitacora.SinProductosDeCopias);
        // El servicio de prueba no ha cobrado nada hoy: no hay con qué comparar.
        Assert.True(bitacora.SinVentasDelPos);
        Assert.True(bitacora.Horas.Sum(h => h.DesdePc) >= 4);

        var excel = await http.GetAsync($"api/cajas/{caja.Id}/reportes/impresiones/excel?usuarioId={dueno.UsuarioId}");
        Assert.True(excel.IsSuccessStatusCode, await excel.Content.ReadAsStringAsync());
        using var libro = new ClosedXML.Excel.XLWorkbook(new MemoryStream(await excel.Content.ReadAsByteArrayAsync()));
        var hoja = libro.Worksheet(PapeleriaPos.Servicio.Excel.ExcelDeImpresiones.HojaBitacora);
        Assert.True(hoja.Table("TablaBitacora").DataRange.Rows().Sum(r => r.Field("Desde las PC").GetDouble()) >= 4);
        var comoLeer = libro.Worksheet(PapeleriaPos.Servicio.Excel.ExcelDeImpresiones.HojaComoLeerLaBitacora);
        Assert.Contains(comoLeer.CellsUsed(), c => c.GetString() == TextosDeLaBitacora.SinHistorial(0));
        Assert.Contains(comoLeer.CellsUsed(), c => c.GetString() == TextosDeLaBitacora.Cobraban);
        Assert.Contains(comoLeer.CellsUsed(), c => c.GetString().StartsWith("Dinero que no llegó al cajón", StringComparison.Ordinal));

        // Se apaga igual.
        await ApiDeImpresoras.Leer<RastreoDeCopiasDto>(await http.PutAsJsonAsync($"api/cajas/{caja.Id}/configuracion/rastreo-de-copias",
            new SolicitudRastreoDeCopias(dueno.UsuarioId, false, [])));
        Assert.Null((await ApiDeImpresoras.Leer<ImpresionesPorPeriodoDto>(await http.GetAsync(reporte))).Bitacora);
        Assert.False(await TieneLaBitacoraAsync(http, caja.Id, dueno.UsuarioId));
    }

    [Fact]
    public async Task Sin_ver_reportes_no_se_ve_la_bitacora_ni_su_Excel()
    {
        var (http, caja, cajero, dueno) = await ApiDeImpresoras.AbrirAsync(servicio.Fabrica);
        await ApiDeImpresoras.Leer<RastreoDeCopiasDto>(await http.PutAsJsonAsync($"api/cajas/{caja.Id}/configuracion/rastreo-de-copias",
            new SolicitudRastreoDeCopias(dueno.UsuarioId, true, [])));
        try
        {
            foreach (var ruta in new[] { "reportes/impresiones", "reportes/impresiones/excel" })
            {
                var negado = await http.GetAsync($"api/cajas/{caja.Id}/{ruta}?usuarioId={cajero.UsuarioId}");
                Assert.False(negado.IsSuccessStatusCode, ruta);
                Assert.NotEqual(HttpStatusCode.InternalServerError, negado.StatusCode);
            }
        }
        finally
        {
            await ApiDeImpresoras.Leer<RastreoDeCopiasDto>(await http.PutAsJsonAsync($"api/cajas/{caja.Id}/configuracion/rastreo-de-copias",
                new SolicitudRastreoDeCopias(dueno.UsuarioId, false, [])));
        }
    }

    private static async Task<bool> TieneLaBitacoraAsync(HttpClient http, Guid cajaId, Guid usuarioId)
    {
        var excel = await http.GetAsync($"api/cajas/{cajaId}/reportes/impresiones/excel?usuarioId={usuarioId}");
        Assert.True(excel.IsSuccessStatusCode, await excel.Content.ReadAsStringAsync());
        using var libro = new ClosedXML.Excel.XLWorkbook(new MemoryStream(await excel.Content.ReadAsByteArrayAsync()));
        var hojas = libro.Worksheets.Select(h => h.Name).ToList();
        Assert.Equal(hojas.Contains(PapeleriaPos.Servicio.Excel.ExcelDeImpresiones.HojaBitacora),
            hojas.Contains(PapeleriaPos.Servicio.Excel.ExcelDeImpresiones.HojaComoLeerLaBitacora));
        return hojas.Contains(PapeleriaPos.Servicio.Excel.ExcelDeImpresiones.HojaBitacora);
    }
}
