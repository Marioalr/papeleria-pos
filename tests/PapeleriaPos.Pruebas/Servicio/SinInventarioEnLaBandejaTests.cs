using Microsoft.Extensions.DependencyInjection;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Pruebas.Eleventa;
using PapeleriaPos.Servicio;
using static PapeleriaPos.Pruebas.Servicio.PilotoDePrueba;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// Auditoría 2, A11-01, punto 1: si un producto lleva inventario lo dice eleventa al escribir, no al cobrar. La venta espera en la
/// bandeja (ocupada al cobrar) y mientras tanto quien administra cambia el producto en eleventa.
/// </summary>
public sealed class SinInventarioEnLaBandejaTests
{
    /// <summary>Cobrar con la bandeja ocupada: el cobro no la espera, y la venta se queda en la bandeja hasta que se mande.</summary>
    private static async Task<TicketDto> CobrarConLaBandejaOcupadaAsync(ServicioDePrueba servicio, Caja c, int plumas)
    {
        using (await servicio.Fabrica.Services.GetRequiredService<EnvioVentasEleventa>().CandadoAsync(CancellationToken.None))
            return await CobrarAsync(c, plumas);
    }

    [FactConFirebird]
    public async Task Si_lleva_inventario_lo_dice_eleventa_al_escribir_no_al_cobrar()
    {
        var (e, _) = await EleventaAsync();
        await using var eleventa = e;
        await using var servicio = await ServicioDePrueba.CrearAsync(Ajustes(e.Servidor));
        var c = await AbrirAsync(servicio, await MapearAsync(servicio));

        // Se cobran dos plumas cuando la pluma lleva inventario; antes de mandarlas, en eleventa se cambia a «no usa».
        var primera = await CobrarConLaBandejaOcupadaAsync(servicio, c, plumas: 2);
        await e.EjecutarAsync("UPDATE PRODUCTOS SET USA_INVENTARIO = 'f' WHERE ID = 10");
        await MandarAsync(c);
        // Y al revés: una pluma cobrada cuando no lleva inventario, mandada cuando ya lo lleva.
        var segunda = await CobrarConLaBandejaOcupadaAsync(servicio, c, plumas: 1);
        await e.EjecutarAsync("UPDATE PRODUCTOS SET USA_INVENTARIO = 't' WHERE ID = 10");
        var envios = await MandarAsync(c);

        Assert.Equal((null, null), (primera.FolioEleventa, segunda.FolioEleventa));
        Assert.Equal((0, 0), (envios.Pendientes, envios.PorRevisar));
        var folios = (await e.FilasAsync("SELECT FOLIO FROM VENTATICKETS WHERE CAJA_ID = 4 AND ESTA_ABIERTO = 'f' ORDER BY ID"))
            .Select(t => Convert.ToInt32(t["FOLIO"])).ToList();
        Assert.Equal([42, 43], folios);
        // Solo la segunda movió el inventario: de 50 queda en 49, con su «Venta #43».
        Assert.Equal(49, Convert.ToDouble(await e.ValorAsync("SELECT CANTIDAD_ACTUAL FROM INVENTARIO_BALANCES WHERE PRODUCTO_ID = 10")));
        Assert.Equal(["Venta #43"], (await e.FilasAsync("SELECT DESCRIPCION FROM INVENTARIO_HISTORIAL WHERE PRODUCTO_ID = 10 ORDER BY ID"))
            .Select(h => (string)h["DESCRIPCION"]!));
    }
}
