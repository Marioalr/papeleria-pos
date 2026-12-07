using PapeleriaPos.Datos;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Control;

namespace PapeleriaPos.Pruebas.Nucleo;

/// <summary>
/// La bitácora sin los costos, para quien no tiene «Ver costos, utilidad y margen» (auditoría 2, A0-02): cada texto que el servicio escribe con
/// un costo se dice sin él, y lo demás se queda igual.
/// </summary>
public sealed class CostosEnLaBitacoraTests
{
    private static string D(long centavos) => AlertasTelegram.Dinero(centavos);

    [Fact]
    public void Cada_texto_con_un_costo_se_dice_sin_el()
    {
        // El catálogo: el costo de un producto, nuevo o cambiado.
        Assert.Equal("Costo de «Lápiz de prueba»: lo ve quien ve los costos",
            CostosEnLaBitacora.SinCostos($"Costo de «Lápiz de prueba»: {D(300)} → {D(350)}"));
        Assert.Equal("Costo de «Lápiz de prueba»: lo ve quien ve los costos", CostosEnLaBitacora.SinCostos($"Costo de «Lápiz de prueba»: {D(123456)}"));
        // Agregar inventario: el costo que cambió.
        Assert.Equal("Agregó 5 «Lápiz de prueba» (había 2, quedan 7). Cambió su costo",
            CostosEnLaBitacora.SinCostos($"Agregó 5 «Lápiz de prueba» (había 2, quedan 7). Costo: sin costo → {D(320)}"));
        Assert.Equal("Agregó 5 «Lápiz de prueba». Cambió su costo", CostosEnLaBitacora.SinCostos($"Agregó 5 «Lápiz de prueba». Costo: {D(300)} → {D(320)}"));
        // Cerrar una compra: lo que costó, con lo demás del renglón.
        Assert.Equal("Cerró la compra C-3 de «Proveedor de prueba»: 12 productos. Diferencias: no llegó «Folder de prueba»",
            CostosEnLaBitacora.SinCostos($"Cerró la compra C-3 de «Proveedor de prueba»: 12 productos por {D(123400)}. Diferencias: no llegó «Folder de prueba»"));
        Assert.Equal("Cerró la compra C-4 de «Proveedor de prueba»: 1 producto", CostosEnLaBitacora.SinCostos($"Cerró la compra C-4 de «Proveedor de prueba»: 1 producto por {D(500)}"));
        // Un cargo repartido: como lo ve en la compra quien no ve los costos.
        Assert.Equal(new CargoRepartidoDto("Flete", null, 3, 1.5m, null).Linea(), CostosEnLaBitacora.SinCostos(new CargoRepartidoDto("Flete", 3046, 3, 1.5m, null).Linea()));
        Assert.Equal(new CargoRepartidoDto("Envío", null, 1, 12.25m, null).Linea(), CostosEnLaBitacora.SinCostos(new CargoRepartidoDto("Envío", 125000, 1, 12.25m, null).Linea()));
    }

    [Fact]
    public void Lo_que_no_es_un_costo_se_queda()
    {
        foreach (var texto in new[]
        {
            $"Precio de «Lápiz de prueba»: {D(500)} → {D(600)}",
            $"Descuento de {D(1000)} en la venta A-12",
            "Margen mínimo: 30 % → 25 %",
            $"La venta A-12 de las 10:00 por {D(30000)}",
        })
            Assert.Equal(texto, CostosEnLaBitacora.SinCostos(texto));
        // El monto de esas acciones no es un costo; el de una merma, un conteo o una compra, sí.
        Assert.False(CostosEnLaBitacora.MontoEsCosto(AccionControlada.Descuento));
        Assert.False(CostosEnLaBitacora.MontoEsCosto(AccionControlada.CambiarPrecio));
        Assert.True(CostosEnLaBitacora.MontoEsCosto(AccionControlada.Merma));
        Assert.True(CostosEnLaBitacora.MontoEsCosto(AccionControlada.ContarInventario));
        Assert.True(CostosEnLaBitacora.MontoEsCosto(AccionControlada.RecibirConFactura));
    }
}
