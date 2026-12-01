using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Impresiones;
using PapeleriaPos.Impresiones.Contratos;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Control;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// Lo que dejó para después la revisión del PR #257 (2026-11-30, reporte-revision-pr-257-260.md), por la API: «solo revisar» antes del PIN
/// (el costo se revisaba después de autorizar) y el motivo cuando el permiso lo pide aunque sea «Puede». Con su propio servicio: cambia los
/// permisos del dueño.
/// </summary>
public sealed class PendientesDelPrecioApiTests(ServicioConVariasImpresoras servicio) : IClassFixture<ServicioConVariasImpresoras>
{
    private static string Ruta(CajaDto caja) => $"api/sucursales/{caja.SucursalId}/impresiones";

    private static async Task<long> PrecioAsync(HttpClient http, CajaDto caja, SesionDto quien, Guid id) =>
        (await http.GetFromJsonAsync<List<ImpresionPorCobrarDto>>($"{Ruta(caja)}/por-cobrar?usuarioId={quien.UsuarioId}"))!.Single(t => t.Id == id)
        .PrecioCentavos;

    [Fact]
    public async Task Solo_revisar_dice_si_se_puede_antes_del_PIN_sin_cambiar_nada()
    {
        var (http, caja, cajero, dueno) = await ApiDeImpresoras.AbrirAsync(servicio.Fabrica);
        var hoja = ApiDeImpresoras.Trabajo(caja, "Revisar antes de prueba.pdf", 2, DateTime.UtcNow, null);
        await ApiDeImpresoras.Leer<object>(await http.PostAsJsonAsync("api/impresiones", hoja));
        var antes = await PrecioAsync(http, caja, dueno, hoja.Id);
        long costo;
        await using (var db = servicio.Base())
            costo = (await db.Set<TrabajoImpresion>().AsNoTracking().SingleAsync(t => t.Id == hoja.Id)).CostoCentavos;

        // El cajero («Con autorización»): debajo del costo se dice ya, sin PIN; sin motivo, que falta.
        var debajo = await http.PostAsJsonAsync($"{Ruta(caja)}/precio",
            new SolicitudPrecioImpresiones(cajero.UsuarioId, [hoja.Id], costo - 1, "le hago precio", SoloRevisar: true));
        Assert.False(debajo.IsSuccessStatusCode);
        Assert.Contains("debajo de lo que cuesta imprimirla", await debajo.Content.ReadAsStringAsync());
        var sinMotivo = await http.PostAsJsonAsync($"{Ruta(caja)}/precio",
            new SolicitudPrecioImpresiones(cajero.UsuarioId, [hoja.Id], antes + 500, SoloRevisar: true));
        Assert.Contains(TextosDelPrecio.FaltaElMotivo, await sinMotivo.Content.ReadAsStringAsync());

        // Con motivo y un precio que sí: contesta bien, y nada cambia ni queda en la bitácora.
        var bien = await http.PostAsJsonAsync($"{Ruta(caja)}/precio",
            new SolicitudPrecioImpresiones(cajero.UsuarioId, [hoja.Id], antes + 500, "papel opalina", SoloRevisar: true));
        Assert.True(bien.IsSuccessStatusCode, await bien.Content.ReadAsStringAsync());
        Assert.Equal(antes, await PrecioAsync(http, caja, dueno, hoja.Id));
        await using (var db = servicio.Base())
            Assert.False(await db.Bitacora.AnyAsync(b => b.Accion == AccionControlada.CambiarPrecio && b.Detalle.Contains("Revisar antes de prueba.pdf")));
    }

    [Fact]
    public async Task Si_el_permiso_pide_motivo_se_pide_aunque_sea_Puede()
    {
        var (http, caja, _, dueno) = await ApiDeImpresoras.AbrirAsync(servicio.Fabrica);
        await using (var db = servicio.Base())
        {
            var permiso = await db.PermisosUsuario.SingleAsync(p => p.UsuarioId == dueno.UsuarioId && p.Accion == AccionControlada.CambiarPrecio);
            permiso.PideMotivo = true;
            await db.SaveChangesAsync();
        }
        var decision = await ApiDeImpresoras.Leer<DecisionDto>(await http.PostAsJsonAsync("api/permisos",
            new SolicitudPermiso(dueno.UsuarioId, caja.SucursalId, AccionControlada.CambiarPrecio, 100)));
        Assert.Equal((NivelPermiso.Permitido, true), (decision.Nivel, decision.PideMotivo));

        var hoja = ApiDeImpresoras.Trabajo(caja, "Motivo del dueño de prueba.pdf", 2, DateTime.UtcNow, null);
        await ApiDeImpresoras.Leer<object>(await http.PostAsJsonAsync("api/impresiones", hoja));
        var antes = await PrecioAsync(http, caja, dueno, hoja.Id);
        var sinMotivo = await http.PostAsJsonAsync($"{Ruta(caja)}/precio", new SolicitudPrecioImpresiones(dueno.UsuarioId, [hoja.Id], antes + 300));
        Assert.Contains(TextosDelPrecio.FaltaElMotivo, await sinMotivo.Content.ReadAsStringAsync());
        var conMotivo = await ApiDeImpresoras.Leer<List<ImpresionPorCobrarDto>>(await http.PostAsJsonAsync($"{Ruta(caja)}/precio",
            new SolicitudPrecioImpresiones(dueno.UsuarioId, [hoja.Id], antes + 300, "engargolado")));
        Assert.Equal(antes + 300, Assert.Single(conMotivo).PrecioCentavos);
    }
}
