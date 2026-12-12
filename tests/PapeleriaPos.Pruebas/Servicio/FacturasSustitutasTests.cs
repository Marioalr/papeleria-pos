using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PapeleriaPos.Datos;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Inventario;
using PapeleriaPos.Pruebas.Datos;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// Facturas que sustituyen a otra (<c>CfdiRelacionados</c> con <c>TipoRelacion="04"</c>; auditoría 2, A13-51): ni al cargar ni al
/// recibir entra otra vez una factura sustituida, en ninguno de los dos órdenes; si ambas están cargadas sin recibir, se avisa; y una
/// relación de otro tipo (01 o 07) o una factura descartada no frenan nada. Los datos son inventados.
/// </summary>
public sealed class FacturasSustitutasTests(ServicioDePrueba matriz) : IClassFixture<ServicioDePrueba>
{
    private static async Task<T> Leer<T>(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        return (await r.Content.ReadFromJsonAsync<T>())!;
    }

    private static async Task<string> RechazoAsync(HttpResponseMessage r, HttpStatusCode codigo = HttpStatusCode.BadRequest)
    {
        Assert.Equal(codigo, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<ErrorDto>())!.Mensaje;
    }

    private sealed record Escenario(ServicioDePrueba Servicio, HttpClient Http, CajaDto Caja, SesionDto Encargado, string Codigo)
    {
        public Guid Sucursal => Caja.SucursalId;
    }

    private static async Task<Escenario> PrepararAsync(ServicioDePrueba servicio, HttpClient? http = null)
    {
        http ??= servicio.Fabrica.CreateClient();
        var caja = (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single();
        var encargado = await Leer<SesionDto>(await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("encargado", "2222")));
        var departamento = (await http.GetFromJsonAsync<OpcionesCatalogoDto>("api/catalogo/opciones"))!.Departamentos[0].Id;
        var codigo = $"FS{Guid.NewGuid():N}"[..14];
        await Leer<FichaProductoDto>(await http.PostAsJsonAsync("api/catalogo/productos", new SolicitudGuardarProducto(encargado.UsuarioId, caja.SucursalId,
            new FichaProductoDto(null, "Cuaderno sustitución", departamento, null, TipoProducto.Mercancia, Impuesto.Iva16, null, true, false,
                [new VarianteFichaDto(null, "", UnidadBase.Pieza, true,
                    [new PresentacionFichaDto(null, "Pieza", 1000, true, [new CodigoFichaDto(codigo)])],
                    [new PrecioFichaDto(null, 1000, 2500)])]))));
        return new Escenario(servicio, http, caja, encargado, codigo);
    }

    private static byte[] Xml(string uuid, string folio, string codigo, string rfc = CfdiDePrueba.Rfc, string? sustituyeA = null,
        string tipoRelacion = "04") =>
        CfdiDePrueba.Factura(uuid, [new(codigo, "CUADERNO SUSTITUCION", 5, 10m)], rfc: rfc, serie: "F-", folio: folio,
            relacionadosXml: sustituyeA is null ? null
                : $"""<cfdi:CfdiRelacionados TipoRelacion="{tipoRelacion}"><cfdi:CfdiRelacionado UUID="{sustituyeA}" /></cfdi:CfdiRelacionados>""");

    private static Task<HttpResponseMessage> CargarAsync(Escenario e, byte[] xml, string archivo = "factura.xml") =>
        e.Http.PostAsJsonAsync("api/facturas", new SolicitudImportarFactura(e.Encargado.UsuarioId, e.Sucursal, archivo, Convert.ToBase64String(xml), e.Caja.Id));

    private static Task<HttpResponseMessage> RecibirAsync(Escenario e, FacturaDto f, bool soloElDocumento = false) =>
        e.Http.PostAsJsonAsync($"api/facturas/{f.Id}/recibir", new SolicitudRecibirFactura(e.Encargado.UsuarioId, e.Sucursal,
            f.Renglones.Select(r => new RenglonDeFactura(r.Id, r.VarianteId, r.PresentacionId, (long)(r.Llego * 1000), r.Nota)).ToList(),
            PasoDeRecepcion.Recibir, e.Caja.Id, soloElDocumento));

    [Fact]
    public async Task Si_la_original_ya_entro_la_sustituta_no_se_carga_ni_se_guarda_el_xml()
    {
        var e = await PrepararAsync(matriz);
        var u1 = Guid.NewGuid().ToString().ToUpperInvariant();
        var u2 = Guid.NewGuid().ToString().ToUpperInvariant();
        var f1 = await Leer<FacturaDto>(await CargarAsync(e, Xml(u1, "101", e.Codigo), "F101.xml"));
        await Leer<FacturaDto>(await RecibirAsync(e, f1));

        var error = await RechazoAsync(await CargarAsync(e, Xml(u2, "102", e.Codigo, sustituyeA: u1), "F102.xml"));

        Assert.Contains("sustituye a la F-101", error);
        Assert.Contains($"compra {f1.Folio}", error);
        Assert.Contains("no se carga ni se guarda el XML", error);
        Assert.Contains("ajuste", error);
        await using var db = matriz.Base();
        Assert.False(await db.ComprasDocumentos.AnyAsync(d => d.Uuid == u2));
    }

    [Fact]
    public async Task Si_la_sustituta_ya_entro_la_original_tampoco_se_carga_ni_se_guarda_el_xml()
    {
        var e = await PrepararAsync(matriz);
        var u1 = Guid.NewGuid().ToString().ToUpperInvariant();
        var u2 = Guid.NewGuid().ToString().ToUpperInvariant();
        var f2 = await Leer<FacturaDto>(await CargarAsync(e, Xml(u2, "202", e.Codigo, sustituyeA: u1.ToLowerInvariant()), "F202.xml"));
        await Leer<FacturaDto>(await RecibirAsync(e, f2));

        var error = await RechazoAsync(await CargarAsync(e, Xml(u1, "201", e.Codigo), "F201.xml"));

        Assert.Contains("la sustituyó la F-202", error);
        Assert.Contains($"compra {f2.Folio}", error);
        Assert.Contains("no se carga ni se guarda el XML", error);
        await using var db = matriz.Base();
        Assert.False(await db.ComprasDocumentos.AnyAsync(d => d.Uuid == u1));
    }

    [Fact]
    public async Task Con_ambas_cargadas_sin_recibir_se_avisa_y_al_recibir_una_la_otra_no_se_recibe()
    {
        var e = await PrepararAsync(matriz);
        var u1 = Guid.NewGuid().ToString().ToUpperInvariant();
        var u2 = Guid.NewGuid().ToString().ToUpperInvariant();

        // Orden 1: se carga F1, luego F2 (avisa), se recibe F1 y al recibir F2 manda descartarla.
        var f1 = await Leer<FacturaDto>(await CargarAsync(e, Xml(u1, "301", e.Codigo), "F301.xml"));
        var f2 = await Leer<FacturaDto>(await CargarAsync(e, Xml(u2, "302", e.Codigo, sustituyeA: u1), "F302.xml"));
        Assert.Contains(f2.Avisos, a => a.Contains($"Sustituye a la F-301 (compra {f1.Folio}, sin recibir)") && a.Contains("descarta la otra"));

        await Leer<FacturaDto>(await RecibirAsync(e, f1));
        var rechazoF2 = await RechazoAsync(await RecibirAsync(e, f2));
        Assert.Contains("sustituye a la F-301", rechazoF2);
        Assert.Contains("Descártala", rechazoF2);

        // Orden 2: se carga F4 (sustituta de F3), luego F3 (avisa), se recibe F4 y al recibir F3 manda descartarla.
        var u3 = Guid.NewGuid().ToString().ToUpperInvariant();
        var u4 = Guid.NewGuid().ToString().ToUpperInvariant();
        var f4 = await Leer<FacturaDto>(await CargarAsync(e, Xml(u4, "304", e.Codigo, sustituyeA: u3), "F304.xml"));
        var f3 = await Leer<FacturaDto>(await CargarAsync(e, Xml(u3, "303", e.Codigo), "F303.xml"));
        Assert.Contains(f3.Avisos, a => a.Contains($"La sustituyó la F-304 (compra {f4.Folio}, sin recibir)") && a.Contains("descarta la otra"));

        await Leer<FacturaDto>(await RecibirAsync(e, f4));
        var rechazoF3 = await RechazoAsync(await RecibirAsync(e, f3));
        Assert.Contains("la sustituyó la F-304", rechazoF3);
        Assert.Contains("Descártala", rechazoF3);
    }

    [Fact]
    public async Task Con_solo_el_documento_en_el_piloto_tampoco_se_recibe_la_sustituta()
    {
        await using var propio = await ServicioDePrueba.CrearAsync();
        using var piloto = propio.Fabrica.WithWebHostBuilder(x =>
        {
            x.UseSetting("Eleventa:Activo", "true");
            x.UseSetting("Eleventa:Escribir", "true");
            x.UseSetting("Eleventa:CatalogoDesdeElPos", "true");
        });
        var e = await PrepararAsync(propio, piloto.CreateClient());
        var u1 = Guid.NewGuid().ToString().ToUpperInvariant();
        var u2 = Guid.NewGuid().ToString().ToUpperInvariant();
        var f1 = await Leer<FacturaDto>(await CargarAsync(e, Xml(u1, "401", e.Codigo)));
        var f2 = await Leer<FacturaDto>(await CargarAsync(e, Xml(u2, "402", e.Codigo, sustituyeA: u1)));

        await Leer<FacturaDto>(await RecibirAsync(e, f1, soloElDocumento: true));
        var rechazo = await RechazoAsync(await RecibirAsync(e, f2, soloElDocumento: true));

        Assert.Contains("sustituye a la F-401", rechazo);
        Assert.Contains("Descártala", rechazo);
    }

    [Fact]
    public async Task Una_descartada_y_una_relacion_de_otro_tipo_no_frenan_nada()
    {
        var e = await PrepararAsync(matriz);
        var uDescartada = Guid.NewGuid().ToString().ToUpperInvariant();
        var uNueva = Guid.NewGuid().ToString().ToUpperInvariant();
        var descartada = await Leer<FacturaDto>(await CargarAsync(e, Xml(uDescartada, "501", e.Codigo)));
        Assert.True((await e.Http.PostAsJsonAsync($"api/facturas/{descartada.Id}/descartar",
            new SolicitudDeFactura(e.Encargado.UsuarioId, e.Sucursal, e.Caja.Id))).IsSuccessStatusCode);

        // Sustituye a una descartada: entra sin avisos ni bloqueo.
        var nueva = await Leer<FacturaDto>(await CargarAsync(e, Xml(uNueva, "502", e.Codigo, sustituyeA: uDescartada)));
        Assert.DoesNotContain(nueva.Avisos, a => a.Contains("Sustituye", StringComparison.OrdinalIgnoreCase));
        await Leer<FacturaDto>(await RecibirAsync(e, nueva));

        // Relación 01 (nota de crédito) y 07 (anticipo) hacia una ya recibida: tampoco frenan ni avisan, en ambos sentidos.
        var u01 = Guid.NewGuid().ToString().ToUpperInvariant();
        var u07 = Guid.NewGuid().ToString().ToUpperInvariant();
        var uBase = Guid.NewGuid().ToString().ToUpperInvariant();
        var con01 = await Leer<FacturaDto>(await CargarAsync(e, Xml(u01, "503", e.Codigo, sustituyeA: uNueva, tipoRelacion: "01")));
        var con07 = await Leer<FacturaDto>(await CargarAsync(e, Xml(u07, "504", e.Codigo, sustituyeA: uBase, tipoRelacion: "07")));
        await Leer<FacturaDto>(await RecibirAsync(e, con01));
        await Leer<FacturaDto>(await RecibirAsync(e, con07));
        var facturaBase = await Leer<FacturaDto>(await CargarAsync(e, Xml(uBase, "505", e.Codigo)));
        Assert.Empty(con01.Avisos);
        Assert.Empty(con07.Avisos);
        Assert.Empty(facturaBase.Avisos);
        await Leer<FacturaDto>(await RecibirAsync(e, facturaBase));
    }

    [Fact]
    public async Task En_compras_y_notas_al_cargar_el_xml_tambien_se_revisa_la_sustitucion()
    {
        var e = await PrepararAsync(matriz);
        var proveedor = await Leer<ProveedorDto>(await e.Http.PostAsJsonAsync("api/proveedores",
            new SolicitudGuardarProveedor(e.Encargado.UsuarioId, e.Sucursal, new ProveedorDto(null, "Proveedor compras XML", null, CfdiDePrueba.Rfc, null))));
        Guid varianteId, piezaId;
        await using (var db = matriz.Base())
        {
            var cb = await db.CodigosBarras.AsNoTracking().Include(c => c.Presentacion).SingleAsync(c => c.Codigo == e.Codigo);
            (varianteId, piezaId) = (cb.Presentacion!.VarianteId, cb.PresentacionId);
        }

        async Task<CompraDto> CompraPorCostearAsync()
        {
            var c = await Leer<CompraDto>(await e.Http.PostAsJsonAsync("api/compras",
                new SolicitudAbrirCompra(e.Encargado.UsuarioId, e.Sucursal, proveedor.Id!.Value, null)));
            await Leer<CompraDto>(await e.Http.PostAsJsonAsync($"api/compras/{c.Id}/conteo", new SolicitudConteo(e.Encargado.UsuarioId, varianteId, piezaId, 5000)));
            return await Leer<CompraDto>(await e.Http.PostAsJsonAsync($"api/compras/{c.Id}/terminar-conteo", new SolicitudCompra(e.Encargado.UsuarioId)));
        }

        var u1 = Guid.NewGuid().ToString().ToUpperInvariant();
        var u2 = Guid.NewGuid().ToString().ToUpperInvariant();
        var abierta = await CompraPorCostearAsync();
        await Leer<CompraDto>(await e.Http.PostAsJsonAsync($"api/compras/{abierta.Id}/documentos",
            new SolicitudDocumentoCompra(e.Encargado.UsuarioId, "F601.xml", Convert.ToBase64String(Xml(u1, "601", e.Codigo)))));

        // Con la primera sin cerrar, la segunda carga con el aviso en el documento de la compra a ciegas.
        var otra = await CompraPorCostearAsync();
        var conAviso = await Leer<CompraDto>(await e.Http.PostAsJsonAsync($"api/compras/{otra.Id}/documentos",
            new SolicitudDocumentoCompra(e.Encargado.UsuarioId, "F602.xml", Convert.ToBase64String(Xml(u2, "602", e.Codigo, sustituyeA: u1)))));
        Assert.Contains(Assert.Single(conAviso.Documentos!).Avisos, a => a.Contains($"Sustituye a la F-601 (compra {abierta.Folio}, sin recibir)"));

        // Al cerrar una, una tercera que la sustituye ya no se carga en una compra a ciegas.
        await Leer<CompraDto>(await e.Http.PostAsJsonAsync($"api/compras/{abierta.Id}/cerrar", new SolicitudCompra(e.Encargado.UsuarioId)));
        var u3 = Guid.NewGuid().ToString().ToUpperInvariant();
        var tercera = await CompraPorCostearAsync();
        var rechazada = await RechazoAsync(await e.Http.PostAsJsonAsync($"api/compras/{tercera.Id}/documentos",
            new SolicitudDocumentoCompra(e.Encargado.UsuarioId, "F603.xml", Convert.ToBase64String(Xml(u3, "603", e.Codigo, sustituyeA: u1)))));
        Assert.Contains("sustituye a la F-601", rechazada);
        Assert.Contains("no se carga ni se guarda el XML", rechazada);
    }
}
