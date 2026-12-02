using System.Globalization;
using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Datos;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Avisos;
using PapeleriaPos.Nucleo.Ventas;

namespace PapeleriaPos.Eleventa;

/// <summary>Lo que se le manda a eleventa de una recepción del POS, o por qué no va ahora.</summary>
/// <param name="Recepcion">Lo que se escribe: los productos que eleventa tiene, con su marca.</param>
/// <param name="Espera">No va todavía y no es un error: se dice en la bandeja y se reintenta solo (el alta de un producto que espera).</param>
/// <param name="Descartada">Ya no queda nada que mandar (todos sus productos se quitaron, o se quedan solo aquí).</param>
public sealed record RecepcionArmada(RecepcionParaEleventa? Recepcion, string? Espera = null, bool Descartada = false);

/// <summary>
/// Lo recibido en el POS con «Recibir mercancía en el POS» prendido, hacia eleventa (docs/propuestas/recibir-mercancia-con-eleventa.md, R2): la
/// bandeja lo lleva como un envío más (<see cref="TipoEnvioEleventa.Recepcion"/>) y el puente lo escribe como el F4 de eleventa
/// (<see cref="EnvioEleventa.RecibirAsync(FirebirdSql.Data.FirebirdClient.FbConnection, CajaEnEleventa, RecepcionParaEleventa, CancellationToken)"/>).
/// Aquí está lo que une las dos puntas: armarla con lo que se fijó al recibir, dejar sus renglones como quedó el envío y el aviso de la que quedó
/// por revisar. Lo que pone la recepción en la bandeja está en <see cref="RecibirConEleventa"/>. Solo sirve para convivir con eleventa: se
/// quita al dejarlo.
/// <para>
/// A diferencia del ajuste de un conteo, una recepción que queda por revisar <b>no</b> regresa la existencia de aquí: la mercancía ya está en
/// el anaquel, y bajarla a la de eleventa haría que la caja la vendiera «sin existencia» o que alguien la volviera a capturar. La lectura la
/// sigue contando como «lo que esta caja movió y allá no está» hasta que alguien decide (reintentar, «Ya la capturé en eleventa» o «No va a
/// eleventa»), y el aviso no se va solo.
/// </para>
/// </summary>
public static class RecepcionesParaEleventa
{
    /// <summary>Lo que dice en la bandeja una recepción que espera porque el interruptor se apagó después de recibirla.</summary>
    public const string Apagado = "Está apagado «Recibir mercancía en el POS»: esta recepción no se le escribe a eleventa mientras siga así. "
        + "Préndelo en Configuración › Inventario para mandarla, o márcala «Ya la capturé en eleventa» después de capturarla allá.";

    /// <summary>Lo que dice una recepción que se perdió en eleventa al restaurar un respaldo.</summary>
    public const string SePerdio = "Eleventa ya no tiene esta recepción: se perdió al restaurar un respaldo. Reintenta para escribirla otra vez, "
        + "o captúrala a mano en eleventa y márcala «Ya la capturé en eleventa».";

    /// <summary>El módulo y el principio de la clave del aviso de una recepción por revisar (uno por recepción).</summary>
    public const string ClaveDelAviso = "recepcion-eleventa:";

    /// <summary>
    /// Si «Recibir mercancía en el POS» sigue prendido en la sucursal de esta instalación. Se revisa otra vez al mandar cada recepción: apagado,
    /// no se le escribe nada a eleventa, tampoco lo que ya estaba en la bandeja. Sin la identidad de la instalación, tampoco.
    /// </summary>
    public static async Task<bool> SiguePrendidoAsync(PosDbContext db, CancellationToken ct = default) =>
        await IdentidadDeLaInstalacion.SucursalAsync(db, ct) is not null && await RecibirConEleventa.PrendidoAsync(db, ct);

    /// <summary>
    /// La recepción como la entiende eleventa: de cada renglón que no se quitó, su producto de allá, lo que llegó y el costo de cada uno (lo que
    /// vale entre cuántos son, a cuatro decimales), con la marca que se fijó al recibir. Un producto cuya alta todavía espera en la bandeja (el
    /// POS manda en el catálogo) hace esperar a toda la recepción; si ya no se manda el catálogo, ese producto se queda solo aquí. Llena el
    /// producto de eleventa del renglón que ya lo tiene (sin guardar: lo guarda quien llama).
    /// </summary>
    public static async Task<RecepcionArmada> ArmarAsync(PosDbContext db, EnvioAEleventa envio, CancellationToken ct = default)
    {
        var renglones = await db.RecepcionesEnEleventa.Where(r => r.EnvioId == envio.Id && r.QuitadoUtc == null).ToListAsync(ct);
        if (renglones.Count == 0)
            return new(null, Descartada: true);
        var sinProducto = renglones.Where(r => r.ProductoEleventa is null).ToList();
        if (sinProducto.Count > 0)
        {
            var ya = await RecibirConEleventa.ProductosDeEleventaAsync(db, sinProducto.Select(r => r.VarianteId), ct);
            foreach (var r in sinProducto.Where(r => ya.ContainsKey(r.VarianteId)))
                r.ProductoEleventa = ya[r.VarianteId];
            if (sinProducto.Any(r => r.ProductoEleventa is null) && await TrastiendaEnElPiloto.ElPosMandaAquiAsync(db, ct))
            {
                var faltan = await NombresAsync(db, sinProducto.Where(r => r.ProductoEleventa is null).Select(r => r.VarianteId), ct);
                return new(null, Espera: $"Espera a que eleventa tenga {Lista(faltan)}: su alta va en la bandeja y la recepción va detrás.");
            }
        }
        var van = renglones.Where(r => r.ProductoEleventa is not null).ToList();
        if (van.Count == 0)
            return new(null, Descartada: true);
        return new(new RecepcionParaEleventa(HoraMexico.ALocal(van[0].MarcaUtc),
            van.Select(r => new RenglonParaRecibir(r.ProductoEleventa!.Value, r.Cantidad.EnUnidades, CostoUnitario(r))).ToList()));
    }

    /// <summary>El costo de cada uno, en pesos a cuatro decimales: lo que vale lo que llegó entre cuántos son.</summary>
    public static decimal CostoUnitario(RecepcionEleventaRenglon r) =>
        r.Cantidad.EsPositiva ? Math.Round(r.CostoCentavos / 100m / r.Cantidad.EnUnidades, 4, MidpointRounding.AwayFromZero) : 0;

    /// <summary>
    /// Deja los renglones y el aviso como quedó el envío (sin guardar: lo guarda quien llama, junto con el envío):
    /// <list type="bullet">
    /// <item>enviado: cada renglón con su recibo de eleventa (<paramref name="recibos"/>, el de su producto), y sin aviso;</item>
    /// <item>por revisar: el aviso de Inventario, que no se va solo (qué recepción, qué productos y por qué). La existencia de aquí no se toca;</item>
    /// <item>a mano o descartado: sin aviso. Desde ahí la existencia sigue a eleventa.</item>
    /// </list>
    /// </summary>
    public static async Task AlQuedarAsync(PosDbContext db, EnvioAEleventa envio, IReadOnlyList<RenglonRecibidoEnEleventa>? recibos, CancellationToken ct = default)
    {
        if (envio.Tipo != TipoEnvioEleventa.Recepcion || await SucursalAsync(db, envio, ct) is not { } sucursal)
            return;
        var avisos = new RegistroAvisos(db);
        switch (envio.Estado)
        {
            case EstadoEnvioEleventa.Enviada:
                if (recibos is not null)
                {
                    var porProducto = recibos.ToDictionary(r => r.ProductoId, r => r.ReciboId);
                    foreach (var r in await db.RecepcionesEnEleventa.Where(r => r.EnvioId == envio.Id && r.QuitadoUtc == null).ToListAsync(ct))
                        if (r.ProductoEleventa is { } p && porProducto.TryGetValue(p, out var recibo))
                            r.ReciboEleventa = recibo;
                }
                await avisos.QuitarAsync(sucursal, ModulosDeAvisos.Inventario.Clave, ClaveDelAviso + envio.Id, ct: ct);
                break;
            case EstadoEnvioEleventa.PorRevisar:
                await avisos.PonerAsync(new AvisoNuevo(sucursal, ModulosDeAvisos.Inventario.Clave, ClaveDelAviso + envio.Id, NivelAviso.Atencion,
                    $"{await QueEsAsync(db, envio, ct)} no entró a eleventa",
                    $"{Lista(await NombresAsync(db, await VariantesAsync(db, envio.Id, ct), ct))}. {envio.Error ?? "Eleventa no la tomó."} "
                    + "La existencia de aquí se queda con lo recibido. En el puente con eleventa: reintentar, «Ya la capturé en eleventa» o «No va a eleventa»."), ct);
                break;
            default:
                await avisos.QuitarAsync(sucursal, ModulosDeAvisos.Inventario.Clave, ClaveDelAviso + envio.Id, ct: ct);
                break;
        }
    }

    /// <summary>
    /// Quita un producto de una recepción que no entró (eleventa ya no lo tiene: reintentar no lo arregla): no va a eleventa y se queda solo
    /// aquí. Lo demás se manda al reintentar. Regresa su nombre, para la bitácora (que anota quien llama, con el permiso y su nota).
    /// </summary>
    public static async Task<string> QuitarAsync(PosDbContext db, EnvioAEleventa envio, Guid varianteId, Guid usuarioId, DateTime ahoraUtc, CancellationToken ct = default)
    {
        var renglon = await db.RecepcionesEnEleventa.SingleOrDefaultAsync(r => r.EnvioId == envio.Id && r.VarianteId == varianteId && r.QuitadoUtc == null, ct)
            ?? throw new InvalidOperationException("Ese producto ya no está en la recepción.");
        (renglon.QuitadoUtc, renglon.QuitoId) = (ahoraUtc, usuarioId);
        return (await NombresAsync(db, [varianteId], ct)).Single();
    }

    /// <summary>Lo que lleva una recepción, para la bandeja: cada producto (sin los quitados), con su variante para poder quitarlo.</summary>
    public static async Task<List<(Guid Variante, string Nombre)>> ProductosAsync(PosDbContext db, Guid envioId, CancellationToken ct = default)
    {
        var variantes = await VariantesAsync(db, envioId, ct);
        var nombres = await NombresAsync(db, variantes, ct);
        return variantes.Zip(nombres).Select(x => (x.First, x.Second)).ToList();
    }

    private static Task<List<Guid>> VariantesAsync(PosDbContext db, Guid envioId, CancellationToken ct) =>
        db.RecepcionesEnEleventa.AsNoTracking().Where(r => r.EnvioId == envioId && r.QuitadoUtc == null).OrderBy(r => r.Id).Select(r => r.VarianteId).ToListAsync(ct);

    /// <summary>Los nombres de esas variantes, en el mismo orden: el producto y, si la lleva, su descripción.</summary>
    private static async Task<List<string>> NombresAsync(PosDbContext db, IEnumerable<Guid> variantes, CancellationToken ct)
    {
        var ids = variantes.ToList();
        var nombres = await db.Variantes.AsNoTracking().Where(v => ids.Contains(v.Id))
            .Select(v => new { v.Id, v.Descripcion, v.Producto!.Nombre }).ToDictionaryAsync(v => v.Id, ct);
        return ids.Select(id => nombres.TryGetValue(id, out var v) ? (string.IsNullOrWhiteSpace(v.Descripcion) ? v.Nombre : $"{v.Nombre} {v.Descripcion}") : "?").ToList();
    }

    /// <summary>«Lápiz HB», «Lápiz HB y Cuaderno», «Lápiz HB, Cuaderno y 3 más».</summary>
    private static string Lista(IReadOnlyList<string> nombres) => nombres.Count switch
    {
        0 => "ningún producto",
        1 => $"«{nombres[0]}»",
        2 => $"«{nombres[0]}» y «{nombres[1]}»",
        3 => $"«{nombres[0]}», «{nombres[1]}» y «{nombres[2]}»",
        _ => $"«{nombres[0]}», «{nombres[1]}» y {nombres.Count - 2} más",
    };

    /// <summary>La sucursal de la recepción (la de su compra o su entrada): ahí va su aviso, su permiso y su bitácora.</summary>
    public static async Task<Guid?> SucursalAsync(PosDbContext db, EnvioAEleventa envio, CancellationToken ct = default) =>
        envio.CompraId is { } compra
            ? await db.Compras.AsNoTracking().Where(c => c.Id == compra).Select(c => (Guid?)c.SucursalId).FirstOrDefaultAsync(ct)
            : envio.EntradaInventarioId is { } entrada
                ? await db.EntradasInventario.AsNoTracking().Where(e => e.Id == entrada).Select(e => (Guid?)e.SucursalId).FirstOrDefaultAsync(ct)
                : null;

    /// <summary>«Recepción de la compra C-42 de «Proveedor»» o «Recepción de «Lápiz HB» (agregar inventario)», para la bandeja y el registro.</summary>
    public static async Task<string> QueEsAsync(PosDbContext db, EnvioAEleventa envio, CancellationToken ct = default)
    {
        if (envio.CompraId is { } compraId
            && await db.Compras.AsNoTracking().Where(c => c.Id == compraId).Select(c => new { c.Folio, c.ProveedorId, c.ConFactura, c.Documento }).FirstOrDefaultAsync(ct)
                is { } compra)
        {
            var proveedor = await db.Proveedores.AsNoTracking().Where(p => p.Id == compra.ProveedorId).Select(p => p.Nombre).FirstOrDefaultAsync(ct) ?? "?";
            return compra.ConFactura
                ? $"Recepción de la factura {compra.Documento ?? $"C-{compra.Folio}"} de «{proveedor}»"
                : $"Recepción de la compra C-{compra.Folio} de «{proveedor}»";
        }
        if (envio.EntradaInventarioId is { } entradaId
            && await db.EntradasInventario.AsNoTracking().Where(e => e.Id == entradaId).Select(e => new { e.VarianteId, e.Cantidad }).FirstOrDefaultAsync(ct) is { } entrada)
        {
            var nombre = (await NombresAsync(db, [entrada.VarianteId], ct)).Single();
            return $"Recepción de «{nombre}»: +{entrada.Cantidad.EnUnidades.ToString("#,##0.###", CultureInfo.InvariantCulture)} (agregar inventario)";
        }
        return "Recepción de mercancía";
    }
}
