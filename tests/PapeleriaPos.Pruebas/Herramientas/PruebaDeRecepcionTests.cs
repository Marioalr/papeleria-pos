using PapeleriaPos.Eleventa;
using PapeleriaPos.Herramientas.Eleventa;
using PapeleriaPos.Pruebas.Eleventa;

namespace PapeleriaPos.Pruebas.Herramientas;

/// <summary>
/// <c>probar-envio-eleventa --recepcion</c> (revisión de #288): dice qué escribió y qué cambió en la copia, y solo sale con 0 si la recepción quedó
/// escrita. Si no se escribió (por lo que sea), lo dice y sale con 1. Los datos son inventados.
/// </summary>
public class PruebaDeRecepcionTests
{
    private static readonly CajaEnEleventa Caja = new(CajaId: 4, CajeroId: 7, Ip: "10.0.0.20");
    private static readonly DateTime Marca = new(2026, 3, 9, 12, 0, 5);

    private static async Task<EleventaDePrueba> CopiaAsync()
    {
        var e = await EleventaDePrueba.CrearAsync();
        await e.EjecutarAsync("CREATE TABLE CONFIGURACION (ID TLLAVE NOT NULL, PARAMETRO TCADENALARGA, CAJA_ID TLLAVE, VALOR BLOB SUB_TYPE 0 SEGMENT SIZE 80, PRIMARY KEY (ID))");
        await e.EjecutarAsync("INSERT INTO CONFIGURACION (ID, PARAMETRO, CAJA_ID, VALOR) VALUES (31, 'inventarios.metodo_costo', -1, @v)",
            ("v", System.Text.Encoding.Latin1.GetBytes(EnvioEleventa.CostoPromedio)));
        await e.EjecutarAsync("INSERT INTO DEPARTAMENTOS (ID, NOMBRE) VALUES (5, 'Papelería')");
        await e.ProductoAsync(11, "CUAD-PRO", "Cuaderno profesional", depto: 5, costo: 12.5, precio: 20, existencia: 4);
        await e.EjecutarAsync("SET GENERATOR GEN_INVENTARIO_RECIBOS_ID TO 830");
        return e;
    }

    [FactConFirebird]
    public async Task Escrita_dice_el_recibo_y_lo_que_cambio_y_sale_con_cero()
    {
        await using var e = await CopiaAsync();
        var (salida, errores) = (new StringWriter(), new StringWriter());

        var resultado = await PruebaDeRecepcion.CorrerAsync(e.Servidor, Caja, [new RenglonParaRecibir(11, 10, 13.1m)], Marca, salida, errores);

        Assert.Equal(0, resultado);
        Assert.Contains("producto 11, recibo 831: había 4, quedó en 14", salida.ToString());
        Assert.Contains("GEN_INVENTARIO_RECIBOS_ID 830 → 831 (+1)", salida.ToString());
        Assert.Equal("", errores.ToString());

        // Otra vez, igual: ya estaba, y también sale con 0.
        Assert.Equal(0, await PruebaDeRecepcion.CorrerAsync(e.Servidor, Caja, [new RenglonParaRecibir(11, 10, 13.1m)], Marca, new StringWriter(), errores));
        Assert.Equal("", errores.ToString());
    }

    [FactConFirebird]
    public async Task Sin_escribir_dice_por_que_y_no_sale_con_cero()
    {
        await using var e = await CopiaAsync();
        var (salida, errores) = (new StringWriter(), new StringWriter());

        // Un producto que eleventa no tiene (queda por revisar en el POS) y una cantidad imposible (un error de quien la arma).
        var sinProducto = await PruebaDeRecepcion.CorrerAsync(e.Servidor, Caja, [new RenglonParaRecibir(99, 1, 1)], Marca, salida, errores);
        var sinCantidad = await PruebaDeRecepcion.CorrerAsync(e.Servidor, Caja, [new RenglonParaRecibir(11, 0, 1)], Marca, salida, errores);

        Assert.Equal((1, 1), (sinProducto, sinCantidad));
        Assert.Contains("La recepción no se escribió: La recepción no se le puede mandar a eleventa: eleventa no tiene el producto 99", errores.ToString());
        Assert.Contains("eleventa solo recibe cantidades positivas", errores.ToString());
        Assert.DoesNotContain("GEN_INVENTARIO_RECIBOS_ID", salida.ToString());
    }
}
