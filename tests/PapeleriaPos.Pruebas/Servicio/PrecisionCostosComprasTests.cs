using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PapeleriaPos.Datos;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Inventario;
using PapeleriaPos.Pruebas.Datos;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// Precisión de costos en compras y facturas (auditoría 2, A13-52 y A13-57): avisos cuando un renglón por paquete o con
/// salto fuerte de costo se empareja con la pieza, y cargas simultáneas de la misma factura sin error 500.
/// </summary>
public sealed class PrecisionCostosComprasTests
{
    private static async Task<T> Leer<T>(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        return (await r.Content.ReadFromJsonAsync<T>())!;
    }

    [Theory]
    [InlineData("CAJA", true)]
    [InlineData("CJA", true)]
    [InlineData("XBX", true)]
    [InlineData("PAQ", true)]
    [InlineData("PAQUETE", true)]
    [InlineData("DOCENA", true)]
    [InlineData("BOLSA", true)]
    [InlineData("PIEZA", false)]
    [InlineData("PZA", false)]
    [InlineData("H87", false)]
    [InlineData("METRO", false)]
    [InlineData(null, false)]
    public void Reconoce_unidades_de_paquete(string? unidad, bool esperado) =>
        Assert.Equal(esperado, RegistroCompras.EsUnidadDePaquete(unidad));

    [Fact]
    public async Task Emparejar_unidad_de_paquete_con_pieza_avisa()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync();
        var http = servicio.Fabrica.CreateClient();
        var caja = (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single();
        var encargado = await Leer<SesionDto>(await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("encargado", "2222")));
        var departamento = (await http.GetFromJsonAsync<OpcionesCatalogoDto>("api/catalogo/opciones"))!.Departamentos[0].Id;
        var codigo = "7509990001112";
        await Leer<FichaProductoDto>(await http.PostAsJsonAsync("api/catalogo/productos", new SolicitudGuardarProducto(encargado.UsuarioId,
            caja.SucursalId, new FichaProductoDto(null, "Pluma azul prueba", departamento, null, TipoProducto.Mercancia, Impuesto.Iva16, null, true, false,
                [new VarianteFichaDto(null, "", UnidadBase.Pieza, true,
                    [new PresentacionFichaDto(null, "Pieza", 1000, true, [new CodigoFichaDto(codigo)])],
                    [new PrecioFichaDto(null, 1000, 1500)])]))));

        var xml = CfdiDePrueba.Factura(Guid.NewGuid().ToString(),
            [new(codigo, "PLUMA AZUL PRUEBA", 2, 120m, Unidad: "CAJA")]);
        var factura = await Leer<FacturaDto>(await http.PostAsJsonAsync("api/facturas",
            new SolicitudImportarFactura(encargado.UsuarioId, caja.SucursalId, "factura-caja.xml", Convert.ToBase64String(xml), caja.Id)));

        Assert.Contains(factura.Avisos, a => a.Contains("viene por CAJA") && a.Contains("emparejó con la pieza"));
    }

    [Fact]
    public async Task Salto_fuerte_de_costo_en_pieza_avisa_posible_caja()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync();
        var http = servicio.Fabrica.CreateClient();
        var caja = (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single();
        var encargado = await Leer<SesionDto>(await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("encargado", "2222")));
        var departamento = (await http.GetFromJsonAsync<OpcionesCatalogoDto>("api/catalogo/opciones"))!.Departamentos[0].Id;
        var codigo = "7509990002228";
        var ficha = await Leer<FichaProductoDto>(await http.PostAsJsonAsync("api/catalogo/productos", new SolicitudGuardarProducto(encargado.UsuarioId,
            caja.SucursalId, new FichaProductoDto(null, "Borrador blanco prueba", departamento, null, TipoProducto.Mercancia, Impuesto.Iva16, null, true, false,
                [new VarianteFichaDto(null, "", UnidadBase.Pieza, true,
                    [new PresentacionFichaDto(null, "Pieza", 1000, true, [new CodigoFichaDto(codigo)])],
                    [new PrecioFichaDto(null, 1000, 1000)])]))));
        var varianteId = ficha.Variantes[0].Id!.Value;

        // Primera factura: $10 por pieza (con IVA: $11.60). Registra el proveedor y el último costo al recibir.
        var xml1 = CfdiDePrueba.Factura(Guid.NewGuid().ToString(),
            [new(codigo, "BORRADOR BLANCO PRUEBA", 5, 10m, Unidad: "PIEZA")]);
        var f1 = await Leer<FacturaDto>(await http.PostAsJsonAsync("api/facturas",
            new SolicitudImportarFactura(encargado.UsuarioId, caja.SucursalId, "f1.xml", Convert.ToBase64String(xml1), caja.Id)));
        await using (var alcance = servicio.Fabrica.Services.CreateAsyncScope())
        {
            var db = alcance.ServiceProvider.GetRequiredService<PosDbContext>();
            db.ProveedoresVariantes.Add(new ProveedorVariante
            {
                ProveedorId = f1.ProveedorId,
                VarianteId = varianteId,
                UltimoCostoCentavos = 1160,
            });
            await db.SaveChangesAsync();
        }

        // Segunda factura: $100 por unidad (más de 2.5× el último costo de $11.60).
        var xml2 = CfdiDePrueba.Factura(Guid.NewGuid().ToString(),
            [new(codigo, "BORRADOR BLANCO PRUEBA", 1, 100m, Unidad: "PIEZA")]);
        var f2 = await Leer<FacturaDto>(await http.PostAsJsonAsync("api/facturas",
            new SolicitudImportarFactura(encargado.UsuarioId, caja.SucursalId, "f2.xml", Convert.ToBase64String(xml2), caja.Id)));

        Assert.Contains(f2.Avisos, a => a.Contains("puede ser una caja emparejada como pieza"));
    }

    [Fact]
    public async Task Dos_cargas_simultaneas_de_la_misma_factura_no_dan_500()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync();
        var http = servicio.Fabrica.CreateClient();
        var caja = (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single();
        var encargado = await Leer<SesionDto>(await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("encargado", "2222")));
        var uuid = Guid.NewGuid().ToString();
        var xml = CfdiDePrueba.Factura(uuid, [new("SKU-CONC-1", "PRODUCTO CONCURRENCIA", 2, 15m)]);
        var solicitud = new SolicitudImportarFactura(encargado.UsuarioId, caja.SucursalId, "misma.xml", Convert.ToBase64String(xml), caja.Id);

        var respuestas = await Task.WhenAll(
            http.PostAsJsonAsync("api/facturas", solicitud),
            http.PostAsJsonAsync("api/facturas", solicitud));

        var f1 = await Leer<FacturaDto>(respuestas[0]);
        var f2 = await Leer<FacturaDto>(respuestas[1]);
        Assert.Equal(f1.Id, f2.Id);
        Assert.Single([f1, f2], f => f.YaEstaba);
        await using var alcance = servicio.Fabrica.Services.CreateAsyncScope();
        var db = alcance.ServiceProvider.GetRequiredService<PosDbContext>();
        Assert.Equal(1, await db.ComprasDocumentos.CountAsync(d => d.Uuid == uuid.ToUpperInvariant()));
    }
}
