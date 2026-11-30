using PapeleriaPos.Interfaz;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Ventas;

namespace PapeleriaPos.Pruebas.Nucleo;

/// <summary>
/// La cantidad para el renglón elegido (dueño, 2026-11-29; docs/propuestas/cantidades-en-la-venta.md): cómo se lee lo escrito
/// («5++», «2--», «40**», «$20**») y lo que alcanza con un importe, con el mayoreo.
/// </summary>
public class CantidadPorImporteTests
{
    private static readonly Guid Matriz = Ids.Nuevo();

    private readonly ProductoEnVenta _pluma = new(Ids.Nuevo(), "Pluma punto fino azul", Impuesto.Iva16, UnidadBase.Pieza, true);
    private readonly ProductoEnVenta _liston = new(Ids.Nuevo(), "Listón rojo", Impuesto.Iva16, UnidadBase.Metro, true);
    private readonly Presentacion _pieza;
    private readonly Presentacion _metro;
    private readonly List<Precio> _precios;

    public CantidadPorImporteTests()
    {
        _pieza = new Presentacion { VarianteId = _pluma.VarianteId, Nombre = "Pieza", EsBase = true };
        _metro = new Presentacion { VarianteId = _liston.VarianteId, Nombre = "Metro", Factor = Cantidad.Unidades(1), EsBase = true };
        _precios =
        [
            // $10 la pieza; $6 desde 3.
            new() { VarianteId = _pluma.VarianteId, CantidadMinima = Cantidad.Piezas(1), PrecioCentavos = 1000 },
            new() { VarianteId = _pluma.VarianteId, CantidadMinima = Cantidad.Piezas(3), PrecioCentavos = 600 },
            new() { VarianteId = _liston.VarianteId, CantidadMinima = Cantidad.Unidades(1), PrecioCentavos = 1050 },
        ];
    }

    private static Venta NuevaVenta() => new() { SucursalId = Matriz, Serie = "A", CreadaUtc = DateTime.UtcNow };

    [Theory]
    [InlineData("5++", OperacionCantidad.Sumar, "5", false, true)]
    [InlineData("5+", OperacionCantidad.Sumar, "5", false, false)]
    [InlineData(".5++", OperacionCantidad.Sumar, ".5", false, true)]
    [InlineData("2--", OperacionCantidad.Quitar, "2", false, true)]
    [InlineData("40**", OperacionCantidad.Poner, "40", false, true)]
    [InlineData("40*", OperacionCantidad.Poner, "40", false, false)]
    [InlineData(" 1,000 ** ", OperacionCantidad.Poner, "1,000", false, true)]
    [InlineData("$20**", OperacionCantidad.Poner, "20", true, true)]
    [InlineData("$ 5++", OperacionCantidad.Sumar, "5", true, true)]
    public void Un_numero_y_su_signo_es_para_el_renglon(string texto, OperacionCantidad operacion, string numero, bool enPesos, bool dobles)
    {
        Assert.Equal(new CantidadAlRenglon(operacion, numero, enPesos, dobles), CantidadAlRenglon.Leer(texto));
    }

    [Theory]
    [InlineData("1")]
    [InlineData("12")]
    [InlineData("7501234567890")]
    [InlineData("++")]
    [InlineData("AB+C12")]
    [InlineData("-118")]
    [InlineData("B-000118")]
    [InlineData("40*7501234567890")]
    [InlineData("3*cuaderno")]
    [InlineData("5+-")]
    [InlineData("5+++")]
    [InlineData("$")]
    public void Lo_demas_no_es_para_el_renglon(string texto)
    {
        Assert.Null(CantidadAlRenglon.Leer(texto));
    }

    [Theory]
    [InlineData("40", "40", false, null)]
    [InlineData("$20", "20", true, null)]
    [InlineData("5+", "5", false, '+')]
    [InlineData("2-", "2", false, '-')]
    [InlineData("40*", "40", false, '*')]
    public void Lo_que_se_va_escribiendo_dice_su_signo(string texto, string numero, bool enPesos, char? signo)
    {
        Assert.Equal((numero, enPesos, signo), CantidadAlRenglon.EnCurso(texto));
    }

    [Fact]
    public void Por_pieza_alcanza_de_pieza_en_pieza_y_con_el_mayoreo_que_le_toca()
    {
        var venta = NuevaVenta();
        var linea = venta.AgregarProducto(_pluma, _pieza, Cantidad.Piezas(1), _precios);

        // A $10: con $25 alcanza para 2 ($20).
        Assert.Equal(Cantidad.Piezas(2), venta.CantidadPorImporte(linea, _pieza, _precios, 2500));
        // La línea se queda como estaba.
        Assert.Equal((Cantidad.Piezas(1), 1000L), (linea.Cantidad, linea.ImporteCentavos));
        // Con menos de $10, ni una.
        Assert.Null(venta.CantidadPorImporte(linea, _pieza, _precios, 999));
    }

    [Fact]
    public void Si_al_bajar_sale_del_mayoreo_baja_hasta_que_alcance()
    {
        var venta = NuevaVenta();
        var linea = venta.AgregarProducto(_pluma, _pieza, Cantidad.Piezas(10), _precios);
        Assert.Equal(600, linea.PrecioCentavos);

        // A $6 serían 2, pero 2 ya no son mayoreo ($20): queda 1, a $10.
        Assert.Equal(Cantidad.Piezas(1), venta.CantidadPorImporte(linea, _pieza, _precios, 1500));
        // Con $20 a $6: 3, que sí son mayoreo ($18).
        Assert.Equal(Cantidad.Piezas(3), venta.CantidadPorImporte(linea, _pieza, _precios, 2000));
        Assert.Equal(Cantidad.Piezas(10), linea.Cantidad);
    }

    [Fact]
    public void A_granel_alcanza_de_milesima_en_milesima()
    {
        var venta = NuevaVenta();
        var linea = venta.AgregarProducto(_liston, _metro, Cantidad.Unidades(1), _precios);

        // $20 a $10.50 el metro: 1.904 m ($19.99).
        var alcanza = venta.CantidadPorImporte(linea, _metro, _precios, 2000);
        Assert.Equal(Cantidad.Unidades(1.904m), alcanza);
        venta.CambiarCantidad(linea, alcanza!.Value, _metro, _precios);
        Assert.True(linea.ImporteCentavos <= 2000);
    }
}
