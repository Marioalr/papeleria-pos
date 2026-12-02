using PapeleriaPos.Eleventa;
using PapeleriaPos.Impresiones;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Turnos;
using PapeleriaPos.Nucleo.Ventas;

namespace PapeleriaPos.Pruebas.Nucleo;

/// <summary>
/// Los servicios registrados, con su producto (el dueño, 2026-12-02; docs/propuestas/servicios-en-las-impresiones.md): la CURP, el recibo y el
/// acta van en su propia línea (RECIBO 1), por lo que se cobró; lo demás sigue en «Impresiones». Precios inventados.
/// </summary>
public class ServiciosConSuProductoTests
{
    private static readonly ImpresionesComoProducto Recibo = new(Ids.Nuevo(), Ids.Nuevo(), UnidadBase.Pieza, 2500);
    private static readonly ImpresionesComoProducto Curp = new(Ids.Nuevo(), Ids.Nuevo(), UnidadBase.Pieza, 1800);

    private static ServicioEnLaVenta DeRecibo(int cuantos, long cobrado, long costo = 40) =>
        new("recibo-cfe", "Recibo de luz", Recibo, false, cuantos, cobrado, costo);

    private static Venta Venta() => new() { TurnoId = Guid.NewGuid(), Serie = "A" };

    [Fact]
    public void Con_menos_de_la_lista_la_linea_vale_lo_que_se_cobro_sin_descuento_ni_autorizacion()
    {
        var venta = Venta();

        var linea = Assert.Single(venta.FijarServiciosDeImpresiones([DeRecibo(1, 2000)]));

        Assert.Equal((1000L, 2500L, 2000L, 0L, 40L, 40L), (linea.Cantidad.Milesimas, linea.PrecioCentavos, linea.ImporteCentavos, linea.DescuentoCentavos,
            linea.CostoCentavos, linea.CostoDeLasHojasCentavos));
        Assert.Equal(("recibo-cfe", "Recibo de luz", Recibo.VarianteId), (linea.ServicioDeImpresiones, linea.Descripcion, linea.VarianteId!.Value));
        Assert.True(linea.EsDeImpresiones);
        Assert.False(linea.EsImpresiones);
        Assert.Equal(2000, venta.TotalCentavos);
        Assert.Equal(2000 - Redondeo.Dividir(2000 * 100L, 116), venta.IvaCentavos);
        // No es un descuento: ni pide autorización ni sale en los del cajero.
        Assert.Equal((0, false, 0L), (venta.DescuentoARevisar(null), venta.HayDescuentoSinMotivo, venta.DescuentoCentavos));
    }

    [Fact]
    public void Con_mas_de_la_lista_tambien_vale_lo_que_se_cobro()
    {
        var venta = Venta();

        var linea = Assert.Single(venta.FijarServiciosDeImpresiones([DeRecibo(1, 3150)]));

        Assert.Equal((2500L, 3150L, false), (linea.PrecioCentavos, linea.ImporteCentavos, linea.PrecioCambiado));
        Assert.Equal(3150, venta.TotalCentavos);
    }

    [Fact]
    public void Dos_servicios_van_en_una_linea_de_cantidad_dos_y_no_cambian_en_el_ticket()
    {
        var venta = Venta();

        var linea = Assert.Single(venta.FijarServiciosDeImpresiones(
            [new ServicioEnLaVenta("curp", "CURP impresa", Curp, false, 2, 3300, 70)]));

        Assert.Equal((2000L, 3300L), (linea.Cantidad.Milesimas, linea.ImporteCentavos));
        Assert.Throws<InvalidOperationException>(() => venta.DescontarLinea(linea, 1000, null, "prueba"));
        Assert.Throws<InvalidOperationException>(() => venta.SubirPrecio(linea, 5000, null));
        Assert.Throws<InvalidOperationException>(() => venta.CambiarPrecio(linea, 1000, null));
        Assert.Throws<InvalidOperationException>(() => venta.CambiarCantidad(linea, Cantidad.Piezas(3),
            new Presentacion { Id = Curp.PresentacionId!.Value, VarianteId = Curp.VarianteId, Nombre = "Pieza", EsBase = true }, []));
        // Ni el mayoreo del cliente la toca.
        venta.CambiarMayoreoDeCliente(true, _ => throw new InvalidOperationException("No se busca su precio."));
        Assert.Equal(3300, linea.ImporteCentavos);
    }

    [Fact]
    public void Al_volver_a_armarlas_cada_una_se_queda_en_su_lugar()
    {
        var venta = Venta();
        var pluma = new ProductoEnVenta(Ids.Nuevo(), "Pluma", Impuesto.Iva16, UnidadBase.Pieza, true);
        venta.FijarServiciosDeImpresiones([DeRecibo(1, 2000)]);
        venta.AgregarProducto(pluma, new Presentacion { VarianteId = pluma.VarianteId, Nombre = "Pieza", EsBase = true }, Cantidad.Piezas(1),
            [new Precio { VarianteId = pluma.VarianteId, CantidadMinima = Cantidad.Piezas(1), PrecioCentavos = 900 }]);
        venta.FijarImpresiones(700, 100);

        venta.FijarServiciosDeImpresiones([new ServicioEnLaVenta("curp", "CURP impresa", Curp, false, 1, 1800, 30), DeRecibo(2, 4500)]);

        Assert.Equal(["Recibo de luz", "Pluma", "Impresiones", "CURP impresa"], venta.Lineas.Select(l => l.Descripcion));
        Assert.Equal(4500, venta.Lineas[0].ImporteCentavos);
        venta.FijarServiciosDeImpresiones([]);
        Assert.Equal(["Pluma", "Impresiones"], venta.Lineas.Select(l => l.Descripcion));
    }

    [Fact]
    public void El_efectivo_no_redondea_la_linea_del_servicio()
    {
        var venta = Venta();
        venta.FijarServiciosDeImpresiones([DeRecibo(1, 2050)]);

        Assert.Equal(2050, venta.Efectivo(0).ACobrarCentavos);
    }

    [Fact]
    public void Reparte_los_servicios_con_producto_y_deja_lo_demas_en_impresiones()
    {
        var servicioRecibo = Guid.NewGuid();
        var (curpUno, curpDos) = (Guid.NewGuid(), Guid.NewGuid());
        TrabajoParaRepartir[] trabajos =
        [
            new(Guid.NewGuid(), false, 500, 20, null, null),
            new(Guid.NewGuid(), false, 1200, 30, servicioRecibo, "recibo-cfe"),
            new(Guid.NewGuid(), false, 800, 25, servicioRecibo, "recibo-cfe"),
            new(Guid.NewGuid(), false, 1700, 30, curpUno, "curp"),
            new(Guid.NewGuid(), false, 1600, 30, curpDos, "curp"),
            new(Guid.NewGuid(), false, 3000, 30, Guid.NewGuid(), "otro"),
            new(Guid.NewGuid(), false, 900, 30, Guid.NewGuid(), "constancia-sat"),
            new(Guid.NewGuid(), true, 400, 10, null, null),
        ];
        var productos = new Dictionary<string, ProductoDelServicio>
        {
            ["RECIBO"] = new("Recibo de luz", Recibo, false),
            ["CURP"] = new("CURP impresa", Curp, true),
        };

        var reparto = ServiciosConSuProducto.Repartir(trabajos, c => productos.GetValueOrDefault(c));

        Assert.Equal([("recibo-cfe", 1, 2000L, 55L), ("curp", 2, 3300L, 60L)],
            reparto.Servicios.Select(s => (s.Clave, s.Cantidad, s.ImporteCentavos, s.CostoCentavos)));
        Assert.Equal([trabajos[0].Id, trabajos[5].Id, trabajos[6].Id, trabajos[7].Id], reparto.EnImpresiones);
        Assert.Equal([trabajos[1].Id, trabajos[2].Id], reparto.TrabajosDe["recibo-cfe"]);
        Assert.True(reparto.Servicios.Single(s => s.Clave == "curp").LlevaInventario);

        // Sin su producto, todo en «Impresiones».
        Assert.Empty(ServiciosConSuProducto.Repartir(trabajos, _ => null).Servicios);
    }

    /// <summary>A eleventa como su producto: RECIBO 1 por lo que se cobró; de menos, como su descuento; de más, en su precio usado.</summary>
    [Fact]
    public void A_eleventa_va_como_su_producto_con_su_codigo()
    {
        var turno = new Turno { FondoCentavos = 50000, AbiertoUtc = new DateTime(2026, 3, 9, 14, 0, 0, DateTimeKind.Utc) };
        var venta = new Venta { TurnoId = turno.Id, Serie = "B", CreadaUtc = turno.AbiertoUtc.AddHours(1) };
        venta.FijarServiciosDeImpresiones([DeRecibo(1, 2000), new ServicioEnLaVenta("curp", "CURP impresa", Curp, false, 2, 4000, 60)]);
        venta.FijarImpresiones(600, 100);
        venta.Pagar(7, [new CobroSolicitado(FormaPago.Efectivo, 10000)], turno.AbiertoUtc.AddHours(1), redondear: false);

        var armada = VentasParaEleventa.Armar(venta, turno, new Dictionary<Guid, int> { [Curp.VarianteId] = 33 }, codigoImpresiones: "IMP").Venta!;

        // La de «Impresiones» sin números de Control Print lleva el nombre de IMP en eleventa (#306), no el suyo.
        Assert.Equal([(null, "RECIBO", 1m, 20m, 5m, false), (33, "CURP", 2m, 40m, 0m, false), (null, null, 1m, 6m, 0m, false)],
            armada.Articulos.Select(a => (a.ProductoId, a.Codigo, a.Cantidad, a.Importe, a.Descuento, a.NombrePropio)));
    }
}
