using FirebirdSql.Data.FirebirdClient;
using PapeleriaPos.Eleventa;

namespace PapeleriaPos.Herramientas.Eleventa;

/// <summary>
/// <c>probar-envio-eleventa --recepcion</c>: escribe en una copia de eleventa una recepción como la mandará el POS, toda en una transacción,
/// y al final dice qué cambió en la copia. Regresa 0 si quedó escrita (o ya estaba); 1 si no se escribió, por lo que sea.
/// </summary>
public static class PruebaDeRecepcion
{
    public static async Task<int> CorrerAsync(ServidorEleventa servidor, CajaEnEleventa caja, IReadOnlyList<RenglonParaRecibir> renglones, DateTime? hora,
        TextWriter salida, TextWriter errores)
    {
        var antes = await FotoEleventa.TomarAsync(servidor);
        var reloj = System.Diagnostics.Stopwatch.StartNew();
        var resultado = 0;
        try
        {
            var r = await EnvioEleventa.RecibirAsync(servidor, caja, new RecepcionParaEleventa(hora ?? DateTime.Now, renglones));
            salida.WriteLine(r.YaEstaba
                ? $"La recepción ya estaba (recibos {string.Join(", ", r.Renglones.Select(x => x.ReciboId))}, misma hora y mismas cantidades): no se escribió otra vez."
                : $"Recibida en {reloj.Elapsed.TotalMilliseconds:N0} ms:");
            foreach (var x in r.Renglones.Where(_ => !r.YaEstaba))
                salida.WriteLine($"  producto {x.ProductoId}, recibo {x.ReciboId}: había {x.Habia:0.####}, quedó en {x.Quedo:0.####}, costo {x.CostoDespues:0.####}");
        }
        catch (Exception ex) when (ex is ChoqueConEleventa or EleventaRestaurada or ArgumentException or FbException or EscrituraDejada)
        {
            // Lo que el POS dejaría por revisar o reintentaría: aquí solo se dice, y la salida no es 0.
            errores.WriteLine($"La recepción no se escribió: {ex.Message}");
            resultado = 1;
        }
        salida.WriteLine();
        salida.WriteLine(ComparacionEleventa.Comparar(antes, await FotoEleventa.TomarAsync(servidor)));
        return resultado;
    }
}
