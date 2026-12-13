using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PapeleriaPos.Datos;
using PapeleriaPos.Eleventa;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Control;
using PapeleriaPos.Nucleo.Importacion;
using PapeleriaPos.Nucleo.Inventario;
using PapeleriaPos.Nucleo.Ventas;
using PapeleriaPos.Pruebas.Datos;
using PapeleriaPos.Pruebas.Eleventa;
using static PapeleriaPos.Pruebas.Servicio.PilotoDePrueba;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// Inventario › «Solo emparejar» (pedido del dueño, temporal; docs/solo-emparejar.md): lee varios XML sin guardar nada, muestra cada
/// clave una sola vez, omite lo ya reconocido y guarda solo la liga (y un código de barras nuevo si aplica), sin tocar existencias,
/// kardex, costos, compras ni eleventa. Los datos son inventados.
/// </summary>
public sealed class SoloEmparejarApiTests(ServicioDePrueba matriz) : IClassFixture<ServicioDePrueba>
{
    private static async Task<T> Leer<T>(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        return (await r.Content.ReadFromJsonAsync<T>())!;
    }

    private sealed record Escenario(
        ServicioDePrueba Servicio, HttpClient Http, CajaDto Caja, SesionDto Cajero, SesionDto Encargado, Guid Departamento);

    private static async Task<Escenario> PrepararAsync(ServicioDePrueba servicio, HttpClient? http = null)
    {
        http ??= servicio.Fabrica.CreateClient();
        var caja = (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single();
        var cajero = await Leer<SesionDto>(await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("cajero", "1111")));
        var encargado = await Leer<SesionDto>(await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("encargado", "2222")));
        var departamento = (await http.GetFromJsonAsync<OpcionesCatalogoDto>("api/catalogo/opciones"))!.Departamentos[0].Id;
        return new Escenario(servicio, http, caja, cajero, encargado, departamento);
    }

    private static async Task<(Guid Variante, Guid Pieza, Guid? Caja)> ProductoAsync(
        Escenario e, string nombre, string codigo, string? codigoCaja = null)
    {
        List<PresentacionFichaDto> presentaciones = [new(null, "Pieza", 1000, true, [new CodigoFichaDto(codigo)])];
        if (codigoCaja is not null)
            presentaciones.Add(new(null, "Caja 12", 12_000, false, [new CodigoFichaDto(codigoCaja)]));
        var ficha = await Leer<FichaProductoDto>(await e.Http.PostAsJsonAsync("api/catalogo/productos", new SolicitudGuardarProducto(
            e.Encargado.UsuarioId, e.Caja.SucursalId,
            new FichaProductoDto(null, nombre, e.Departamento, null, TipoProducto.Mercancia, Impuesto.Iva16, null, true, false,
                [new VarianteFichaDto(null, "", UnidadBase.Pieza, true, presentaciones, [new PrecioFichaDto(null, 1000, 2000)])]))));
        var v = ficha.Variantes[0];
        return (v.Id!.Value, v.Presentaciones.Single(p => p.EsBase).Id!.Value, v.Presentaciones.SingleOrDefault(p => !p.EsBase)?.Id);
    }

    private static string CodigoNuevo() => $"SE{Guid.NewGuid():N}"[..14];

    private static string Ean13Nuevo() => Ean13.Completar("759" + Random.Shared.NextInt64(100_000_000, 999_999_999));

    [Fact]
    public async Task Lee_tres_facturas_de_dos_proveedores_junta_claves_repetidas_guarda_solo_ligas_y_prepara_la_siguiente_factura()
    {
        await using var propio = await ServicioDePrueba.CrearAsync();
        var e = await PrepararAsync(propio);
        var codYaReconocido = CodigoNuevo();
        var codPluma = CodigoNuevo();
        var codCuaderno = CodigoNuevo();
        var eanNuevo = Ean13Nuevo();

        var (varReconocido, _, _) = await ProductoAsync(e, "Goma ya reconocida", codYaReconocido);
        var (varPluma, plumaPieza, plumaCaja) = await ProductoAsync(e, "Pluma azul", codPluma, CodigoNuevo());
        var (varCuaderno, cuadernoPieza, _) = await ProductoAsync(e, "Cuaderno profesional", codCuaderno);

        // Dos proveedores ficticios (uno nuevo; el otro ya existía con otro código de barras reconocido).
        var rfc1 = "PA101010AAA";
        var rfc2 = "PB202020BBB";
        var f1 = CfdiDePrueba.Factura(Guid.NewGuid().ToString(),
        [
            new(codYaReconocido, "GOMA MIGAJON", 4, 5m),
            new("CLV-PLUMA", "PLUMA AZUL CAJA 12", 2, 60m, Unidad: "CAJA"),
            new("FLETE-1", "FLETE", 1, 50m, ClaveUnidad: "E48", ClaveProdServ: "78101802"),
        ], rfc: rfc1, nombre: "PROVEEDOR UNO", folio: "1001");
        var f2 = CfdiDePrueba.Factura(Guid.NewGuid().ToString(),
        [
            new("CLV-PLUMA", "PLUMA AZUL CAJA 12", 1, 62m, Unidad: "CAJA"),
            new(eanNuevo, "CUADERNO PROFESIONAL RAYA", 10, 15m),
        ], rfc: rfc1, nombre: "PROVEEDOR UNO", folio: "1002");
        var f3 = CfdiDePrueba.Factura(Guid.NewGuid().ToString(),
        [
            new("PB-99", "GOMA YA RECONOCIDA PARECIDA", 3, 8m),
        ], rfc: rfc2, nombre: "PROVEEDOR DOS", folio: "2001");
        var pdf = DocumentoProveedorTests.Pdf((700, [(50, "Nota PDF")]));
        var notaCredito = CfdiDePrueba.Factura(Guid.NewGuid().ToString(), [new("NC", "DESCUENTO", 1, 10m)], tipo: "E");

        // Leer no guarda nada en la base; los archivos inválidos se reportan aparte y los demás siguen.
        var lectura = await Leer<LecturaSoloEmparejarDto>(await e.Http.PostAsJsonAsync("api/solo-emparejar/leer",
            new SolicitudLeerSoloEmparejar(e.Encargado.UsuarioId, e.Caja.SucursalId,
            [
                new("f1.xml", Convert.ToBase64String(f1)),
                new("f2.xml", Convert.ToBase64String(f2)),
                new("f3.xml", Convert.ToBase64String(f3)),
                new("nota.pdf", Convert.ToBase64String(pdf)),
                new("nc.xml", Convert.ToBase64String(notaCredito)),
            ])));

        Assert.Equal(2, lectura.Errores.Count);
        Assert.Contains(lectura.Errores, x => x.Archivo == "nota.pdf");
        Assert.Contains(lectura.Errores, x => x.Archivo == "nc.xml" && x.Motivo.Contains("nota de crédito"));
        Assert.Equal(2, lectura.Proveedores.Count);

        var p1 = lectura.Proveedores.Single(p => p.Rfc == rfc1);
        Assert.True(p1.EsNuevo);
        Assert.Single(p1.ClavesYaEmparejadas);
        Assert.Equal(2, p1.Pendientes.Count);
        var pendPluma = p1.Pendientes.Single(x => x.CodigoProveedor == "CLV-PLUMA");
        Assert.Equal(2, pendPluma.Facturas);
        var pendCuaderno = p1.Pendientes.Single(x => x.CodigoProveedor == eanNuevo);
        Assert.Equal(1, pendCuaderno.Facturas);
        var p2 = lectura.Proveedores.Single(p => p.Rfc == rfc2);
        Assert.Equal(varReconocido, Assert.Single(p2.Pendientes).SugerenciaVarianteId);

        int comprasAntes, docsAntes, movimientosAntes, provVarAntes;
        await using (var db = propio.Base())
        {
            Assert.Empty(await db.LigasProveedor.ToListAsync());
            Assert.False(await db.Proveedores.AnyAsync(p => p.Rfc == rfc1 || p.Rfc == rfc2));
            comprasAntes = await db.Compras.CountAsync();
            docsAntes = await db.ComprasDocumentos.CountAsync();
            movimientosAntes = await db.MovimientosInventario.CountAsync();
            provVarAntes = await db.ProveedoresVariantes.CountAsync();
        }

        // Guardar: deja ligas, código de barras nuevo, proveedores y bitácora sin montos; cero kardex, compras, documentos o costos.
        var guardado = await Leer<ResultadoSoloEmparejarDto>(await e.Http.PostAsJsonAsync("api/solo-emparejar/guardar",
            new SolicitudGuardarSoloEmparejar(e.Encargado.UsuarioId, e.Caja.SucursalId,
            [
                new(rfc1, "PROVEEDOR UNO", "CLV-PLUMA", "PLUMA AZUL CAJA 12", varPluma, plumaCaja!.Value),
                new(rfc1, "PROVEEDOR UNO", eanNuevo, "CUADERNO PROFESIONAL RAYA", varCuaderno, cuadernoPieza),
                new(rfc2, "PROVEEDOR DOS", "PB-99", "GOMA YA RECONOCIDA PARECIDA", varReconocido, (await Leer<FichaProductoDto>(
                    await e.Http.GetAsync($"api/catalogo/productos/{(await propio.Base().Variantes.Where(v => v.Id == varReconocido).Select(v => v.ProductoId).SingleAsync())}?sucursalId={e.Caja.SucursalId}&usuarioId={e.Encargado.UsuarioId}"))).Variantes[0].Presentaciones.Single(x => x.EsBase).Id!.Value),
            ], e.Caja.Id)));

        Assert.Equal((3, 1, 2), (guardado.Guardados, guardado.CodigosAgregados, guardado.ProveedoresNuevos));

        await using (var db = propio.Base())
        {
            Assert.Equal(3, await db.LigasProveedor.CountAsync());
            Assert.True(await db.CodigosBarras.AnyAsync(c => c.Codigo == eanNuevo && c.PresentacionId == cuadernoPieza));
            Assert.Equal(comprasAntes, await db.Compras.CountAsync());
            Assert.Equal(docsAntes, await db.ComprasDocumentos.CountAsync());
            Assert.Equal(movimientosAntes, await db.MovimientosInventario.CountAsync());
            Assert.Equal(provVarAntes, await db.ProveedoresVariantes.CountAsync());
            var bitacora = await db.Bitacora.AsNoTracking()
                .Where(b => b.Accion == AccionControlada.ModificarRecepcionConFactura && b.Detalle.StartsWith("Solo emparejar (facturas viejas):"))
                .ToListAsync();
            Assert.Equal(2, bitacora.Count);
            Assert.Contains(bitacora, b => b.Detalle == "Solo emparejar (facturas viejas): 2 claves de «PROVEEDOR UNO»" && b.MontoCentavos == null);
            Assert.Contains(bitacora, b => b.Detalle == "Solo emparejar (facturas viejas): 1 clave de «PROVEEDOR DOS»" && b.MontoCentavos == null);
        }

        // Volver a leer f2: ahora todo sale reconocido y 0 pendientes.
        var relectura = await Leer<LecturaSoloEmparejarDto>(await e.Http.PostAsJsonAsync("api/solo-emparejar/leer",
            new SolicitudLeerSoloEmparejar(e.Encargado.UsuarioId, e.Caja.SucursalId, [new("f2.xml", Convert.ToBase64String(f2))])));
        var p1OtraVez = Assert.Single(relectura.Proveedores);
        Assert.False(p1OtraVez.EsNuevo);
        Assert.Empty(p1OtraVez.Pendientes);
        Assert.Equal(2, p1OtraVez.ClavesYaEmparejadas.Count);

        // Cargar y recibir f2 en «Recibir con factura»: ya llega emparejada y se puede recibir.
        var factura = await Leer<FacturaDto>(await e.Http.PostAsJsonAsync("api/facturas",
            new SolicitudImportarFactura(e.Encargado.UsuarioId, e.Caja.SucursalId, "f2.xml", Convert.ToBase64String(f2), e.Caja.Id)));
        Assert.All(factura.Renglones, r => Assert.True(r.Reconocido));
        Assert.Equal((varPluma, plumaCaja), (factura.Renglones[0].VarianteId, factura.Renglones[0].PresentacionId));
        var recibida = await Leer<FacturaDto>(await e.Http.PostAsJsonAsync($"api/facturas/{factura.Id}/recibir",
            new SolicitudRecibirFactura(e.Encargado.UsuarioId, e.Caja.SucursalId,
                factura.Renglones.Select(r => new RenglonDeFactura(r.Id, r.VarianteId, r.PresentacionId, (long)(r.Llego * 1000), r.Nota)).ToList(),
                PasoDeRecepcion.Recibir, e.Caja.Id)));
        Assert.Equal(EstadoFactura.Recibida, recibida.Estado);
    }

    [Fact]
    public async Task Sin_permiso_de_modificar_factura_no_pasa_y_en_el_piloto_no_se_frena()
    {
        await using var propio = await ServicioDePrueba.CrearAsync();
        using var piloto = propio.Fabrica.WithWebHostBuilder(x => x.UseSetting("Eleventa:Activo", "true"));
        var e = await PrepararAsync(propio, piloto.CreateClient());
        var xml = CfdiDePrueba.Factura(Guid.NewGuid().ToString(), [new("X-1", "LAPIZ", 1, 5m)]);

        var leerCajero = await e.Http.PostAsJsonAsync("api/solo-emparejar/leer",
            new SolicitudLeerSoloEmparejar(e.Cajero.UsuarioId, e.Caja.SucursalId, [new("x.xml", Convert.ToBase64String(xml))]));
        var guardarCajero = await e.Http.PostAsJsonAsync("api/solo-emparejar/guardar",
            new SolicitudGuardarSoloEmparejar(e.Cajero.UsuarioId, e.Caja.SucursalId, []));
        var leerEncargado = await e.Http.PostAsJsonAsync("api/solo-emparejar/leer",
            new SolicitudLeerSoloEmparejar(e.Encargado.UsuarioId, e.Caja.SucursalId, [new("x.xml", Convert.ToBase64String(xml))]));

        Assert.Equal(HttpStatusCode.Forbidden, leerCajero.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, guardarCajero.StatusCode);
        Assert.True(leerEncargado.IsSuccessStatusCode);
    }

    [Fact]
    public async Task No_sobrescribe_una_liga_que_ya_existia()
    {
        var e = await PrepararAsync(matriz);
        var (v1, p1, _) = await ProductoAsync(e, "Producto uno liga fija", CodigoNuevo());
        var (v2, p2, _) = await ProductoAsync(e, "Producto dos liga fija", CodigoNuevo());
        var rfc = $"FIX{Guid.NewGuid():N}"[..12].ToUpperInvariant();

        await Leer<ResultadoSoloEmparejarDto>(await e.Http.PostAsJsonAsync("api/solo-emparejar/guardar",
            new SolicitudGuardarSoloEmparejar(e.Encargado.UsuarioId, e.Caja.SucursalId,
                [new(rfc, "PROV FIJO", "CLV-1", "PRODUCTO", v1, p1)])));
        var segundo = await Leer<ResultadoSoloEmparejarDto>(await e.Http.PostAsJsonAsync("api/solo-emparejar/guardar",
            new SolicitudGuardarSoloEmparejar(e.Encargado.UsuarioId, e.Caja.SucursalId,
                [new(rfc, "PROV FIJO", "CLV-1", "PRODUCTO", v2, p2)])));

        Assert.Equal(0, segundo.Guardados);
        await using var db = matriz.Base();
        var proveedor = await db.Proveedores.AsNoTracking().SingleAsync(p => p.Rfc == rfc);
        var liga = await db.LigasProveedor.AsNoTracking().SingleAsync(l => l.ProveedorId == proveedor.Id && l.Clave == LigaProveedor.ClaveDe("CLV-1", "PRODUCTO"));
        Assert.Equal(p1, liga.PresentacionId);
    }

    [Fact]
    public async Task Limpia_carpetas_del_nombre_de_archivo_y_rechaza_base64_invalido()
    {
        var e = await PrepararAsync(matriz);

        var lectura = await Leer<LecturaSoloEmparejarDto>(await e.Http.PostAsJsonAsync("api/solo-emparejar/leer",
            new SolicitudLeerSoloEmparejar(e.Encargado.UsuarioId, e.Caja.SucursalId,
            [
                new(@"C:\carpetas\privadas\rota.xml", "no-es-base64!!!"),
                new("../../otra/carpeta/vacia.xml", ""),
            ])));

        Assert.Equal(2, lectura.Errores.Count);
        Assert.Equal("rota.xml", lectura.Errores[0].Archivo);
        Assert.Equal("vacia.xml", lectura.Errores[1].Archivo);
    }

    [FactConFirebird]
    public async Task En_el_piloto_con_codigo_de_barras_nuevo_no_escribe_nada_en_eleventa()
    {
        var (e, _) = await EleventaAsync();
        try
        {
            await e.ProductoAsync(11, "CUAD-SE", "Cuaderno en eleventa", depto: 5, costo: 10, precio: 20, existencia: 7);
            var ajustes = Ajustes(e.Servidor, leer: true).Append(("Eleventa:CatalogoDesdeElPos", "true")).ToArray();
            await using var servicio = await ServicioDePrueba.CrearAsync(ajustes);
            await MapearAsync(servicio);
            var http = servicio.Fabrica.CreateClient();
            var caja = (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single();
            var dueno = await Leer<SesionDto>(await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("dueno", "3333")));
            await EsperarAsync(async () => (await http.GetFromJsonAsync<EstadoEleventaDto>("api/eleventa"))!, x => x.Lecturas >= 1 && x.Bien);
            // Prendemos el interruptor: el código de barras nuevo puede encolar la variante en la bandeja, pero en eleventa no cambia nada (C2).
            Assert.True((await http.PostAsJsonAsync($"api/cajas/{caja.Id}/interruptor/prender",
                new SolicitudPrenderInterruptor(dueno.UsuarioId, PantallaDelInterruptor.Productos))).IsSuccessStatusCode);

            Guid varianteId, piezaId;
            await using (var db = servicio.Base())
            {
                varianteId = (await db.MapeosImportacion.AsNoTracking()
                    .SingleAsync(m => m.Origen == SincronizacionEleventa.Origen && m.Entidad == nameof(Variante) && m.IdOrigen == "11")).IdNuevo;
                piezaId = (await db.Presentaciones.AsNoTracking().SingleAsync(p => p.VarianteId == varianteId && p.EsBase)).Id;
            }
            var eanExtra = Ean13Nuevo();
            var antesDescripcion = Convert.ToString(await e.ValorAsync("SELECT DESCRIPCION FROM PRODUCTOS WHERE ID = 11"));
            var antesProductos = Convert.ToInt32(await e.ValorAsync("SELECT COUNT(*) FROM PRODUCTOS"));

            var resultado = await Leer<ResultadoSoloEmparejarDto>(await http.PostAsJsonAsync("api/solo-emparejar/guardar",
                new SolicitudGuardarSoloEmparejar(dueno.UsuarioId, caja.SucursalId,
                    [new("PSE010101AAA", "PROV PILOTO", eanExtra, "CUADERNO EN ELEVENTA", varianteId, piezaId)], caja.Id)));

            Assert.Equal((1, 1, 1), (resultado.Guardados, resultado.CodigosAgregados, resultado.ProveedoresNuevos));
            // Si el catálogo se manda a eleventa, los códigos extra son solo del POS y allá nada cambia (C2).
            Assert.Equal(HttpStatusCode.Accepted, (await http.PostAsync("api/eleventa/enviar", null)).StatusCode);
            await EsperarAsync(async () =>
            {
                await using var db = servicio.Base();
                return await db.EnviosAEleventa.AsNoTracking()
                    .Where(x => x.Tipo == TipoEnvioEleventa.Producto && x.VarianteId == varianteId)
                    .AllAsync(x => x.Estado != EstadoEnvioEleventa.Pendiente);
            }, listo => listo);

            Assert.Equal(antesProductos, Convert.ToInt32(await e.ValorAsync("SELECT COUNT(*) FROM PRODUCTOS")));
            Assert.Equal(antesDescripcion, Convert.ToString(await e.ValorAsync("SELECT DESCRIPCION FROM PRODUCTOS WHERE ID = 11")));
            Assert.Equal(7d, Convert.ToDouble(await e.ValorAsync("SELECT CANTIDAD_ACTUAL FROM INVENTARIO_BALANCES WHERE PRODUCTO_ID = 11")));
            Assert.Equal(0, Convert.ToInt32(await e.ValorAsync("SELECT COUNT(*) FROM INVENTARIO_RECIBOS")));
            await using (var db = servicio.Base())
                Assert.False(await db.EnviosAEleventa.AnyAsync(x => x.Tipo == TipoEnvioEleventa.Recepcion));
        }
        finally
        {
            await e.DisposeAsync();
        }
    }
}
