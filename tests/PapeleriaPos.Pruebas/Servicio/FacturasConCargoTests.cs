using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PapeleriaPos.Datos;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Control;
using PapeleriaPos.Nucleo.Importacion;
using PapeleriaPos.Nucleo.Inventario;
using PapeleriaPos.Pruebas.Datos;
using PapeleriaPos.Pruebas.Instalacion;
using PapeleriaPos.Pruebas.Interfaz;
using PapeleriaPos.Servicio;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>El servicio con un cargo que se reparte configurado en la PC, como lo tendría servicio.json en la tienda (con un nombre inventado).</summary>
public sealed class ServicioConCargoDePrueba : IAsyncLifetime
{
    public const string Concepto = "CUOTA DE SURTIDO";

    public ServicioDePrueba Servicio { get; private set; } = null!;

    public async Task InitializeAsync() =>
        Servicio = await ServicioDePrueba.CrearAsync(("Recibir:CargosQueSeReparten:0:Concepto", Concepto), ("Recibir:CargosQueSeReparten:0:Porcentaje", "2"));

    public async Task DisposeAsync() => await ((IAsyncDisposable)Servicio).DisposeAsync();
}

/// <summary>
/// La seya al recibir con la factura (dueño, 2026-12-03), desde el servicio y con CFDI ficticios de la misma forma que los del proveedor:
/// con el cargo, su costo se reparte al cargarla en el importe de cada renglón (no es un renglón ni se empareja) y al recibirla entra al
/// costo y al último costo con el proveedor; sin él (una promoción) o de otro proveedor, todo queda como dice la factura; si no es el 2 %,
/// se avisa y se recibe igual. Lo mismo al cargar el XML en «Compras y notas».
/// </summary>
public sealed class FacturasConCargoTests(ServicioConCargoDePrueba fixture) : IClassFixture<ServicioConCargoDePrueba>
{
    private ServicioDePrueba Servicio => fixture.Servicio;

    private static async Task<T> Leer<T>(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        return (await r.Content.ReadFromJsonAsync<T>())!;
    }

    private sealed record Escenario(HttpClient Http, CajaDto Caja, SesionDto Cajero, SesionDto Encargado)
    {
        public Guid Sucursal => Caja.SucursalId;
    }

    private async Task<Escenario> PrepararAsync()
    {
        var http = Servicio.Fabrica.CreateClient();
        var caja = (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single();
        async Task<SesionDto> Entrar(string usuario, string pin) => await Leer<SesionDto>(await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada(usuario, pin)));
        return new Escenario(http, caja, await Entrar("cajero", "1111"), await Entrar("encargado", "2222"));
    }

    /// <summary>Un producto por pieza (su código es la clave del proveedor: llega emparejado), con 2 piezas a $10. Regresa su variante.</summary>
    private async Task<(Guid Variante, Guid Pieza, string Codigo)> ProductoAsync(Escenario e, string nombre)
    {
        var codigo = $"8{Random.Shared.NextInt64(1_000_000, 9_999_999)}";
        var departamento = (await e.Http.GetFromJsonAsync<OpcionesCatalogoDto>("api/catalogo/opciones"))!.Departamentos[0].Id;
        var ficha = await Leer<FichaProductoDto>(await e.Http.PostAsJsonAsync("api/catalogo/productos", new SolicitudGuardarProducto(e.Encargado.UsuarioId,
            e.Sucursal, new FichaProductoDto(null, nombre, departamento, null, TipoProducto.Mercancia, Impuesto.Iva16, null, true, false,
                [new VarianteFichaDto(null, "", UnidadBase.Pieza, true, [new(null, "Pieza", 1000, true, [new CodigoFichaDto(codigo)])], [new PrecioFichaDto(null, 1000, 9000)])]))));
        var variante = ficha.Variantes[0];
        await using var db = Servicio.Base();
        var v = await db.Variantes.SingleAsync(x => x.Id == variante.Id);
        await new RegistroInventario(db).RegistrarAsync(Kardex.Entrada(e.Sucursal, v, TipoMovimiento.InventarioInicial, Cantidad.Piezas(2), 2000, DateTime.UtcNow,
            documentoTipo: OrigenDelMovimiento.ImportacionEleventa));
        return (variante.Id!.Value, variante.Presentaciones.Single().Id!.Value, codigo);
    }

    /// <summary>El cargo como lo trae la factura: un servicio (E48) con su IVA.</summary>
    private static ConceptoDePrueba Cargo(decimal importe, string descripcion = ServicioConCargoDePrueba.Concepto) =>
        new("00000000", descripcion, 1, importe, Unidad: "Unidad de servicio", ClaveUnidad: "E48", ClaveProdServ: "80141600");

    private static Task<HttpResponseMessage> CargarAsync(Escenario e, SesionDto quien, byte[] xml) =>
        e.Http.PostAsJsonAsync("api/facturas", new SolicitudImportarFactura(quien.UsuarioId, e.Sucursal, "factura.xml", Convert.ToBase64String(xml), e.Caja.Id));

    private static Task<HttpResponseMessage> RecibirAsync(Escenario e, SesionDto quien, FacturaDto f) =>
        e.Http.PostAsJsonAsync($"api/facturas/{f.Id}/recibir", new SolicitudRecibirFactura(quien.UsuarioId, e.Sucursal,
            [.. f.Renglones.Select(r => new RenglonDeFactura(r.Id, r.VarianteId, r.PresentacionId, (long)(r.Llego * 1000), r.Nota))], PasoDeRecepcion.Recibir, e.Caja.Id));

    private static string Rfc() => $"CSR{Random.Shared.Next(100000, 999999)}AB1";

    [Fact]
    public async Task Con_el_cargo_su_costo_se_reparte_al_cargarla_y_entra_al_recibirla()
    {
        var e = await PrepararAsync();
        var (lapiz, _, codigoLapiz) = await ProductoAsync(e, "Lápiz amarillo de prueba del cargo");
        var (goma, _, codigoGoma) = await ProductoAsync(e, "Goma blanca de prueba del cargo");
        // $1,000 y $500 sin IVA; el cargo, el 2 % de $1,500 = $30.00, más su IVA: $34.80.
        var xml = CfdiDePrueba.Factura(Guid.NewGuid().ToString(), [new(codigoLapiz, "LAPIZ AMARILLO", 20, 50m), new(codigoGoma, "GOMA BLANCA", 10, 50m), Cargo(30m)],
            rfc: Rfc());

        // ── El cajero la carga: el cargo no es un renglón ni se empareja; ve que se repartió, sin el importe ──
        var cargada = await Leer<FacturaDto>(await CargarAsync(e, e.Cajero, xml));
        Assert.Equal([codigoLapiz, codigoGoma], cargada.Renglones.Select(r => r.CodigoProveedor));
        Assert.All(cargada.Renglones, r => Assert.True(r.Reconocido));
        Assert.Equal(new CargoRepartidoDto(ServicioConCargoDePrueba.Concepto, null, 2, 2m, 2), cargada.Cargo);
        Assert.DoesNotContain(cargada.Avisos, a => a.Contains(ServicioConCargoDePrueba.Concepto, StringComparison.Ordinal));

        // ── El encargado la ve con los importes: cada renglón con su parte, y la suma es el total de la factura ──
        var vista = await Leer<FacturaDto>(await e.Http.GetAsync($"api/sucursales/{e.Sucursal}/facturas/{cargada.Id}?usuarioId={e.Encargado.UsuarioId}"));
        Assert.Equal(new CargoRepartidoDto(ServicioConCargoDePrueba.Concepto, 3480, 2, 2m, 2), vista.Cargo);
        Assert.Equal([116000L + 2320, 58000L + 1160], vista.Renglones.Select(r => r.ImporteCentavos!.Value));
        Assert.Equal(vista.TotalCentavos, vista.Renglones.Sum(r => r.ImporteCentavos));
        Assert.Null(vista.Cargo!.Aviso());

        // ── La recibe como dice: entra con el costo que ya lleva el cargo (el 2 % más) ──
        var recibida = await Leer<FacturaDto>(await RecibirAsync(e, e.Cajero, vista));
        Assert.Equal(EstadoFactura.Recibida, recibida.Estado);
        Assert.Equal(new CargoRepartidoDto(ServicioConCargoDePrueba.Concepto, null, 2, 2m, 2), recibida.Cargo);
        await using var db = Servicio.Base();
        var existencias = await db.Existencias.AsNoTracking().Where(x => x.VarianteId == lapiz || x.VarianteId == goma).ToDictionaryAsync(x => x.VarianteId);
        Assert.Equal((22m, 2000L + 118320), (existencias[lapiz].Cantidad.EnUnidades, existencias[lapiz].CostoCentavos));
        Assert.Equal((12m, 2000L + 59160), (existencias[goma].Cantidad.EnUnidades, existencias[goma].CostoCentavos));
        // El último costo con el proveedor, por pieza: $58.00 + 2 % = $59.16.
        var compra = await db.Compras.AsNoTracking().SingleAsync(c => c.Id == cargada.Id);
        var costos = await db.ProveedoresVariantes.AsNoTracking().Where(p => p.ProveedorId == compra.ProveedorId).ToDictionaryAsync(p => p.VarianteId, p => p.UltimoCostoCentavos);
        Assert.Equal((5916L, 5916L), (costos[lapiz]!.Value, costos[goma]!.Value));
        // La bitácora de la carga lo dice.
        Assert.Contains(await db.Bitacora.AsNoTracking().Where(b => b.Accion == AccionControlada.RecibirConFactura).Select(b => b.Detalle).ToListAsync(),
            d => d.Contains("«CUOTA DE SURTIDO»: se repartieron $34.80 entre 2 productos (2.0 % de su costo)", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Sin_el_cargo_como_en_una_promocion_o_de_otro_proveedor_queda_como_dice_la_factura()
    {
        var e = await PrepararAsync();
        var (_, _, codigoLapiz) = await ProductoAsync(e, "Lápiz amarillo de prueba de la promoción");
        var (_, _, codigoGoma) = await ProductoAsync(e, "Goma blanca de prueba de la promoción");
        ConceptoDePrueba[] productos = [new(codigoLapiz, "LAPIZ AMARILLO", 20, 50m), new(codigoGoma, "GOMA BLANCA", 10, 50m)];

        // La promoción: el mismo proveedor, sin el cargo.
        var promocion = await Leer<FacturaDto>(await CargarAsync(e, e.Encargado, CfdiDePrueba.Factura(Guid.NewGuid().ToString(), productos, rfc: Rfc())));
        Assert.Null(promocion.Cargo);
        Assert.Equal([116000L, 58000L], promocion.Renglones.Select(r => r.ImporteCentavos!.Value));

        // Otro proveedor con su flete: no es el cargo; no se toma, como siempre.
        var otro = await Leer<FacturaDto>(await CargarAsync(e, e.Encargado, CfdiDePrueba.Factura(Guid.NewGuid().ToString(),
            [.. productos, new("40000001", "FLETE", 1, 87.50m, Unidad: "Unidad de servicio", ClaveUnidad: "E48", ClaveProdServ: "78101800")], rfc: Rfc(), nombre: "OTRO PROVEEDOR")));
        Assert.Null(otro.Cargo);
        Assert.Equal([116000L, 58000L], otro.Renglones.Select(r => r.ImporteCentavos!.Value));
        Assert.Contains(otro.Avisos, a => a.StartsWith("«FLETE» es un servicio, no mercancía ($101.50)", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Si_no_es_el_2_por_ciento_avisa_y_se_recibe_igual()
    {
        var e = await PrepararAsync();
        var (lapiz, _, codigoLapiz) = await ProductoAsync(e, "Lápiz amarillo de prueba del 3 por ciento");
        // El 3 % de $1,000 = $30.00, más su IVA: $34.80.
        var cargada = await Leer<FacturaDto>(await CargarAsync(e, e.Encargado,
            CfdiDePrueba.Factura(Guid.NewGuid().ToString(), [new(codigoLapiz, "LAPIZ AMARILLO", 20, 50m), Cargo(30m)], rfc: Rfc())));

        Assert.Equal(new CargoRepartidoDto(ServicioConCargoDePrueba.Concepto, 3480, 1, 3m, 2), cargada.Cargo);
        Assert.StartsWith("«CUOTA DE SURTIDO» es el 3.0 % del costo de los productos y suele ser el 2.0 %", cargada.Cargo!.Aviso());
        Assert.Equal(116000L + 3480, cargada.Renglones.Single().ImporteCentavos);

        var recibida = await Leer<FacturaDto>(await RecibirAsync(e, e.Encargado, cargada));
        Assert.Equal(EstadoFactura.Recibida, recibida.Estado);
        await using var db = Servicio.Base();
        Assert.Equal(2000L + 119480, (await db.Existencias.AsNoTracking().SingleAsync(x => x.VarianteId == lapiz)).CostoCentavos);
        // La bitácora de la carga guarda también el aviso.
        Assert.Contains(await db.Bitacora.AsNoTracking().Where(b => b.Accion == AccionControlada.RecibirConFactura).Select(b => b.Detalle).ToListAsync(),
            d => d.Contains("se repartieron $34.80 en 1 producto (3.0 % de su costo); ya está en el importe de cada renglón. «CUOTA DE SURTIDO» es el 3.0 %",
                StringComparison.Ordinal));
    }

    [Fact]
    public async Task En_compras_y_notas_el_mismo_xml_da_el_mismo_costo()
    {
        var e = await PrepararAsync();
        var (lapiz, pieza, codigoLapiz) = await ProductoAsync(e, "Lápiz amarillo de prueba en compras");
        var proveedor = await Leer<ProveedorDto>(await e.Http.PostAsJsonAsync("api/proveedores", new SolicitudGuardarProveedor(e.Encargado.UsuarioId, e.Sucursal,
            new ProveedorDto(null, $"Mayorista {Guid.NewGuid():N}"[..24], null, null, null))));
        var compra = await Leer<CompraDto>(await e.Http.PostAsJsonAsync("api/compras", new SolicitudAbrirCompra(e.Cajero.UsuarioId, e.Sucursal, proveedor.Id!.Value, null)));
        await Leer<CompraDto>(await e.Http.PostAsJsonAsync($"api/compras/{compra.Id}/conteo", new SolicitudConteo(e.Cajero.UsuarioId, lapiz, pieza, 20_000)));
        await Leer<CompraDto>(await e.Http.PostAsJsonAsync($"api/compras/{compra.Id}/terminar-conteo", new SolicitudCompra(e.Cajero.UsuarioId)));
        var xml = CfdiDePrueba.Factura(Guid.NewGuid().ToString(), [new(codigoLapiz, "LAPIZ AMARILLO", 20, 50m), Cargo(20m)], rfc: Rfc());

        var cargada = await Leer<CompraDto>(await e.Http.PostAsJsonAsync($"api/compras/{compra.Id}/documentos",
            new SolicitudDocumentoCompra(e.Encargado.UsuarioId, "factura.xml", Convert.ToBase64String(xml))));

        // El cargo no es un renglón: su parte va en el del lápiz, y los avisos del documento lo dicen primero.
        var renglon = Assert.Single(cargada.Renglones!);
        Assert.Equal((lapiz, 116000L + 2320), (renglon.VarianteId!.Value, renglon.ImporteCentavos));
        Assert.Equal("«CUOTA DE SURTIDO»: se repartieron $23.20 en 1 producto (2.0 % de su costo); ya está en el importe de cada renglón.",
            cargada.Documentos!.Single().Avisos[0]);
    }

    /// <summary>
    /// La plantilla de servicio.json (instalacion/plantilla-servicio.json) trae la sección comentada, con un nombre de ejemplo: tal cual
    /// viene no se reparte nada, y quitándole las // el servicio la lee.
    /// </summary>
    [Fact]
    public async Task La_plantilla_de_servicio_json_lo_trae_comentado_y_sin_las_diagonales_el_servicio_lo_lee()
    {
        var plantilla = File.ReadAllLines(Path.Combine(ServicioJsonTests.RaizDelRepositorio(), "instalacion", "plantilla-servicio.json"));
        var desde = Array.IndexOf(plantilla, """  // "Recibir": {""");
        Assert.True(desde > 0, "la plantilla trae la sección comentada");
        Assert.Equal("  // }", plantilla[desde + 2]);
        using var carpeta = new CarpetaDePrueba();
        var ruta = Path.Combine(carpeta.Ruta, "servicio.json");

        File.WriteAllLines(ruta, plantilla);
        await using (var tal = await ServicioDePrueba.CrearAsync(("ConfiguracionDeLaPc", ruta)))
            Assert.Empty(ApiFacturas.CargosDeLaPc(tal.Fabrica.Services.GetRequiredService<IConfiguration>()));

        File.WriteAllLines(ruta, plantilla.Select((linea, i) => i >= desde && i <= desde + 2 ? "  " + linea[5..] : linea));
        await using var servicio = await ServicioDePrueba.CrearAsync(("ConfiguracionDeLaPc", ruta));
        var cargo = Assert.Single(ApiFacturas.CargosDeLaPc(servicio.Fabrica.Services.GetRequiredService<IConfiguration>()));
        Assert.Equal(("NOMBRE DEL CARGO", (decimal?)2), (cargo.Concepto, cargo.Porcentaje));
    }
}
