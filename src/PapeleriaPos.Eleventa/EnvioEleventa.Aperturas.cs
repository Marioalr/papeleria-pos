using FirebirdSql.Data.FirebirdClient;
using PapeleriaPos.Nucleo.Ventas;

namespace PapeleriaPos.Eleventa;

/// <summary>
/// La apertura de un paquete como la entiende eleventa (terminar el puente, docs/propuestas/puente-terminacion.md, sección 4; PR 4):
/// dos ajustes de inventario en una sola transacción: baja el paquete (<c>-CantidadOrigen</c>) y suben las piezas
/// (<c>+CantidadDestino</c>). Si uno no entra, no entra ninguno. Si allá el paquete queda en negativo, entra igual.
/// </summary>
public sealed record AperturaParaEleventa(int ProductoOrigenId, decimal CantidadOrigen, int ProductoDestinoId, decimal CantidadDestino, DateTime MarcaLocal);

/// <param name="AjusteOrigenId"><c>INVENTARIO_AJUSTES.ID</c> del ajuste negativo (paquete).</param>
/// <param name="AjusteDestinoId"><c>INVENTARIO_AJUSTES.ID</c> del ajuste positivo (piezas).</param>
/// <param name="YaEstaba">Los dos ajustes ya se habían escrito (se cortó la red justo al confirmar): no se escribieron otra vez.</param>
public sealed record AperturaEnEleventa(int AjusteOrigenId, int AjusteDestinoId, bool YaEstaba);

public static partial class EnvioEleventa
{
    /// <summary>
    /// Escribe los dos ajustes de una apertura de paquete en eleventa en una sola transacción corta (foto fija, sin esperar candados).
    /// Antes de escribir: la huella (<see cref="EleventaRestaurada"/>); la marca (si los dos ya están, regresa sus ID sin escribir;
    /// si solo uno está, lanza <see cref="ChoqueConEleventa"/>); y que los dos productos existan y lleven inventario. Si allá el paquete
    /// queda en negativo, entra igual (la existencia del POS es la referencia).
    /// </summary>
    public static async Task<AperturaEnEleventa> AbrirPaqueteAsync(FbConnection c, CajaEnEleventa caja, AperturaParaEleventa apertura, CancellationToken ct = default)
    {
        if (apertura.ProductoOrigenId == apertura.ProductoDestinoId)
            throw new ArgumentException("El paquete y la pieza son productos distintos.", nameof(apertura));
        if (apertura.CantidadOrigen <= 0 || apertura.CantidadDestino <= 0)
            throw new ArgumentException("Las cantidades de la apertura deben ser positivas.", nameof(apertura));
        return await ConReintentosAsync(() => EscribirAperturaAsync(c, caja, apertura, ct), ct);
    }

    public static async Task<AperturaEnEleventa> AbrirPaqueteAsync(ServidorEleventa servidor, CajaEnEleventa caja, AperturaParaEleventa apertura, CancellationToken ct = default)
    {
        await using var conexion = new FbConnection(servidor.Cadena());
        await conexion.OpenAsync(ct);
        return await AbrirPaqueteAsync(conexion, caja, apertura, ct);
    }

    /// <summary>
    /// Busca si los dos ajustes de una apertura ya quedaron en eleventa por su marca (sin escribir nada).
    /// Regresa sus ID si están los dos; vacío si no está ninguno. Si solo está uno, lanza <see cref="ChoqueConEleventa"/>.
    /// </summary>
    public static async Task<AperturaEnEleventa?> BuscarAperturaAsync(ServidorEleventa servidor, AperturaParaEleventa apertura, CancellationToken ct = default)
    {
        var cuando = AlSegundo(apertura.MarcaLocal);
        var origen = await BuscarAsync(servidor, ConsultaDeLaMarca,
            [("producto", apertura.ProductoOrigenId), ("cuando", cuando), ("diferencia", (float)-apertura.CantidadOrigen)], ct);
        var destino = await BuscarAsync(servidor, ConsultaDeLaMarca,
            [("producto", apertura.ProductoDestinoId), ("cuando", cuando), ("diferencia", (float)apertura.CantidadDestino)], ct);
        if (origen is { } idO && destino is { } idD)
            return new AperturaEnEleventa(idO, idD, YaEstaba: true);
        if (origen is not null || destino is not null)
            throw new ChoqueConEleventa("Solo uno de los dos ajustes de esta apertura aparece en eleventa: revísala a mano.");
        return null;
    }

    private static async Task<AperturaEnEleventa> EscribirAperturaAsync(FbConnection c, CajaEnEleventa caja, AperturaParaEleventa a, CancellationToken ct)
    {
        var cuando = AlSegundo(a.MarcaLocal);

        await using var tx = await c.BeginTransactionAsync(new FbTransactionOptions
        {
            TransactionBehavior = FbTransactionBehavior.Write | FbTransactionBehavior.Concurrency | FbTransactionBehavior.NoWait,
        }, ct);
        await using var sql = new Sql(c, tx, ct);
        await RevisarHuellaAsync(c, tx, caja, ct);

        // La marca: si los dos ajustes ya están, ya entró.
        var yaOrigen = await sql.ValorAsync(ConsultaDeLaMarca,
            [("producto", a.ProductoOrigenId), ("cuando", cuando), ("diferencia", (float)-a.CantidadOrigen)]);
        var yaDestino = await sql.ValorAsync(ConsultaDeLaMarca,
            [("producto", a.ProductoDestinoId), ("cuando", cuando), ("diferencia", (float)a.CantidadDestino)]);
        if (yaOrigen is not null && yaDestino is not null)
        {
            await tx.CommitAsync(ct);
            return new AperturaEnEleventa(Convert.ToInt32(yaOrigen), Convert.ToInt32(yaDestino), YaEstaba: true);
        }
        if (yaOrigen is not null || yaDestino is not null)
            throw new ChoqueConEleventa("Solo uno de los dos ajustes de esta apertura aparece en eleventa: revísala a mano.");

        // Validar que los dos productos existan y lleven inventario antes de tocar nada.
        var prodOrigen = await sql.FilaAsync("SELECT DESCRIPCION, PCOSTO, USA_INVENTARIO FROM PRODUCTOS WHERE ID = @id AND ELIMINADO_EN IS NULL",
            [("id", a.ProductoOrigenId)])
            ?? throw new ChoqueConEleventa($"Eleventa ya no tiene el paquete (producto {a.ProductoOrigenId}): la apertura no se mandó.");
        var nombreOrigen = prodOrigen[0] is string dO ? dO.Trim() : "";
        if (NoUsaInventario(prodOrigen[2]))
            throw new ChoqueConEleventa($"«{nombreOrigen}» no lleva inventario en eleventa: la apertura no se manda.");
        var costoOrigen = (double)Cantidad(prodOrigen[1]);

        var prodDestino = await sql.FilaAsync("SELECT DESCRIPCION, PCOSTO, USA_INVENTARIO FROM PRODUCTOS WHERE ID = @id AND ELIMINADO_EN IS NULL",
            [("id", a.ProductoDestinoId)])
            ?? throw new ChoqueConEleventa($"Eleventa ya no tiene la pieza (producto {a.ProductoDestinoId}): la apertura no se mandó.");
        var nombreDestino = prodDestino[0] is string dD ? dD.Trim() : "";
        if (NoUsaInventario(prodDestino[2]))
            throw new ChoqueConEleventa($"«{nombreDestino}» no lleva inventario en eleventa: la apertura no se manda.");
        var costoDestino = (double)Cantidad(prodDestino[1]);

        // Leer existencias actuales en la misma foto. El paquete sí puede quedar en negativo.
        var balOrigen = await sql.FilaAsync("SELECT CANTIDAD_ACTUAL FROM INVENTARIO_BALANCES WHERE PRODUCTO_ID = @p", [("p", a.ProductoOrigenId)]);
        var habiaOrigen = Cantidad(balOrigen?[0]);
        var quedaOrigen = habiaOrigen - a.CantidadOrigen;

        var balDestino = await sql.FilaAsync("SELECT CANTIDAD_ACTUAL FROM INVENTARIO_BALANCES WHERE PRODUCTO_ID = @p", [("p", a.ProductoDestinoId)]);
        var habiaDestino = Cantidad(balDestino?[0]);
        var quedaDestino = habiaDestino + a.CantidadDestino;

        // Actualizar balances primero, antes de tomar folios del generador (si hay conflicto de candados, no se queman folios).
        if (balOrigen is null)
            await sql.EjecutarAsync("INSERT INTO INVENTARIO_BALANCES (PRODUCTO_ID, CANTIDAD_ACTUAL, ALMACEN_ID) VALUES (@p, @queda, 1)",
                [("p", a.ProductoOrigenId), ("queda", (double)quedaOrigen)]);
        else
            await sql.EjecutarAsync("UPDATE INVENTARIO_BALANCES SET CANTIDAD_ACTUAL = @queda WHERE PRODUCTO_ID = @p",
                [("p", a.ProductoOrigenId), ("queda", (double)quedaOrigen)]);

        if (balDestino is null)
            await sql.EjecutarAsync("INSERT INTO INVENTARIO_BALANCES (PRODUCTO_ID, CANTIDAD_ACTUAL, ALMACEN_ID) VALUES (@p, @queda, 1)",
                [("p", a.ProductoDestinoId), ("queda", (double)quedaDestino)]);
        else
            await sql.EjecutarAsync("UPDATE INVENTARIO_BALANCES SET CANTIDAD_ACTUAL = @queda WHERE PRODUCTO_ID = @p",
                [("p", a.ProductoDestinoId), ("queda", (double)quedaDestino)]);

        var idOrigen = await EscribirRenglonDeAjusteAsync(sql, caja, a.ProductoOrigenId, cuando, -a.CantidadOrigen, habiaOrigen, costoOrigen, nombreOrigen);
        var idDestino = await EscribirRenglonDeAjusteAsync(sql, caja, a.ProductoDestinoId, cuando, a.CantidadDestino, habiaDestino, costoDestino, nombreDestino);

        SigueEsperando(caja);
        await tx.CommitAsync(ct);
        return new AperturaEnEleventa(idOrigen, idDestino, YaEstaba: false);
    }

    private static async Task<int> EscribirRenglonDeAjusteAsync(Sql sql, CajaEnEleventa caja, int productoId, DateTime cuando,
        decimal diferencia, decimal habia, double costo, string nombre)
    {
        var id = await sql.NuevoIdAsync("GEN_INVENTARIO_AJUSTES_ID");
        var motivo = $"{MotivoDelAjuste}{id}";
        await sql.EjecutarAsync("""
            INSERT INTO INVENTARIO_AJUSTES (ID, FOLIO, CUANDO_FUE, PRODUCTO_ID, CANTIDAD, COSTO_UNITARIO, DESCRIPCION, MOTIVO, CAJA_ID, USUARIO_ID, ALMACEN_ID)
            VALUES (@id, @id, @cuando, @p, @diferencia, @costo, @nombre, @motivo, @caja, @usuario, 1)
            """,
            [("id", id), ("cuando", cuando), ("p", productoId), ("diferencia", (double)diferencia), ("costo", costo), ("nombre", Recortar(nombre, 255)),
             ("motivo", motivo), ("caja", caja.CajaId), ("usuario", caja.CajeroId)]);
        await sql.EjecutarAsync("""
            INSERT INTO INVENTARIO_HISTORIAL (PRODUCTO_ID, CUANDO_FUE, CANTIDAD_ANTERIOR, CANTIDAD, DESCRIPCION, COSTO_UNITARIO, COSTO_DESPUES,
                AJUSTE_ID, CAJA_ID, VENTA_POR_KIT, USUARIO_ID, ALMACEN_ID)
            VALUES (@p, @cuando, @antes, @diferencia, @motivo, @costo, @costo, @id, @caja, 'f', @usuario, 1)
            """,
            [("p", productoId), ("cuando", cuando), ("antes", (double)habia), ("diferencia", (double)diferencia), ("motivo", motivo), ("costo", costo),
             ("id", id), ("caja", caja.CajaId), ("usuario", caja.CajeroId)]);
        return id;
    }
}
