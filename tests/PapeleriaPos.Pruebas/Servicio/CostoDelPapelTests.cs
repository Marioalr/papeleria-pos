using System.Net;
using System.Net.Http.Json;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Contratos;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// Lo que cuesta el producto de un papel (el dueño, 2026-11-30: al elegirlo en la Configuración, que se precarguen sus costos): su costo promedio
/// en la sucursal o, sin existencia, su último costo de compra; solo con «Ver costos, utilidad y margen».
/// </summary>
public sealed class CostoDelPapelTests
{
    [Fact]
    public async Task Da_el_ultimo_costo_de_compra_sin_existencia_y_no_sin_el_permiso()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync();
        var http = servicio.Fabrica.CreateClient();
        var caja = (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single();
        var dueno = (await (await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("dueno", "3333"))).Content.ReadFromJsonAsync<SesionDto>())!;
        var cajero = (await (await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("cajero", "1111"))).Content.ReadFromJsonAsync<SesionDto>())!;
        Guid variante;
        await using (var db = servicio.Base())
        {
            variante = db.Variantes.Where(v => v.Activa).Select(v => v.Id).First();
            db.Existencias.RemoveRange(db.Existencias.Where(e => e.VarianteId == variante));
            var proveedor = new Proveedor { Nombre = "Papelera de prueba" };
            db.Proveedores.Add(proveedor);
            db.ProveedoresVariantes.Add(new ProveedorVariante { ProveedorId = proveedor.Id, VarianteId = variante, UltimoCostoCentavos = 18, UltimaCompraUtc = DateTime.UtcNow });
            await db.SaveChangesAsync();
        }
        string Ruta(SesionDto quien) => $"api/catalogo/papeles/{variante}/costo?sucursalId={caja.SucursalId}&usuarioId={quien.UsuarioId}";

        var costo = (await http.GetFromJsonAsync<CostoDelPapelDto>(Ruta(dueno)))!;
        Assert.Equal((18m, "su último costo con Papelera de prueba"), (costo.CostoPorUnidadCentavos, costo.DeDonde));
        Assert.Equal(HttpStatusCode.Forbidden, (await http.GetAsync(Ruta(cajero))).StatusCode);
    }
}
