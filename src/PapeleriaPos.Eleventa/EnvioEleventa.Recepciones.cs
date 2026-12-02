using System.Text;
using FirebirdSql.Data.FirebirdClient;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Ventas;

namespace PapeleriaPos.Eleventa;

/// <summary>Lo que llegó de un producto de eleventa en una recepción del POS.</summary>
/// <param name="ProductoId"><c>PRODUCTOS.ID</c> de eleventa.</param>
/// <param name="Cantidad">Lo que llegó, en la unidad del producto de eleventa (la de la variante). Siempre positiva.</param>
/// <param name="Costo">
/// El costo de cada uno, el de la nota o la factura (<c>COSTO_UNITARIO</c>). Cero es un regalo; nunca negativo. Vacío si nadie lo capturó (quien
/// agregó no ve los costos, o el producto no venía en la nota): entonces va el que eleventa ya tiene y <c>PCOSTO</c> no se toca (revisión de #305).
/// </param>
public sealed record RenglonParaRecibir(int ProductoId, decimal Cantidad, decimal? Costo);

/// <summary>
/// Una recepción del POS (una compra cerrada, una factura recibida o una entrada de «Agregar inventario»), como la entiende el
/// F4 de eleventa: un recibo por producto (docs/propuestas/recibir-mercancia-con-eleventa.md).
/// </summary>
/// <param name="MarcaLocal">
/// La hora de los recibos en eleventa (<c>RECIBIDO_EN</c> y <c>CUANDO_FUE</c>, hora local, al segundo; si llega en UTC se pasa a la hora de
/// México). También es su marca: quien la
/// manda la fija <b>una sola vez</b>, la guarda antes de escribir y la repite igual en cada reintento. Con los productos y sus
/// cantidades dice si ya entró. Dos recepciones del POS con el mismo producto nunca llevan la misma marca.
/// </param>
/// <param name="Renglones">Lo que llegó. Si un producto viene dos veces, se junta (la cantidad se suma y el costo se pondera).</param>
public sealed record RecepcionParaEleventa(DateTime MarcaLocal, IReadOnlyList<RenglonParaRecibir> Renglones);

/// <param name="ProductoId"><c>PRODUCTOS.ID</c> de eleventa.</param>
/// <param name="ReciboId"><c>INVENTARIO_RECIBOS.ID</c>, que también es su folio: el de «Recepción de inventario #folio».</param>
/// <param name="Habia">La existencia de eleventa justo antes (<c>CANTIDAD_ANTERIOR</c> de su renglón del kardex).</param>
/// <param name="Quedo">Lo que había más lo recibido.</param>
/// <param name="CostoDespues">
/// El costo con que quedó el producto en eleventa, el promedio, como lo guarda el kardex (<c>COSTO_DESPUES</c>, a tres decimales; en
/// <c>PCOSTO</c> va a cuatro). Igual si se acaba de escribir o ya estaba.
/// </param>
public sealed record RenglonRecibidoEnEleventa(int ProductoId, int ReciboId, decimal Habia, decimal Quedo, decimal CostoDespues);

/// <param name="YaEstaba">Ya se había escrito (por ejemplo, se cortó la red justo al confirmar): no se escribió otra vez.</param>
/// <param name="Renglones">Uno por producto, en el orden en que llegaron (ya juntos).</param>
public sealed record RecepcionEnEleventa(bool YaEstaba, IReadOnlyList<RenglonRecibidoEnEleventa> Renglones);

public static partial class EnvioEleventa
{
    /// <summary>Con qué empieza la descripción del kardex de una recepción en eleventa: le sigue el folio del recibo.</summary>
    public const string DescripcionDeLaRecepcion = "Recepción de inventario #";

    /// <summary>La opción de eleventa que dice con qué costo queda un producto al recibirlo (<c>CONFIGURACION.PARAMETRO</c>).</summary>
    public const string ParametroMetodoDeCosto = "inventarios.metodo_costo";

    /// <summary>El único método de costo que el puente sabe escribir: el de la tienda (visto en la configuración de las dos sucursales).</summary>
    public const string CostoPromedio = "Costo Promedio";

    /// <summary>
    /// Una recepción de mercancía como la guarda eleventa en su F4 («Agregar existencia»; docs/migracion-eleventa.md y
    /// docs/propuestas/recibir-mercancia-con-eleventa.md), toda en una sola transacción: entran todos sus productos o ninguno.
    /// De cada producto:
    /// <list type="bullet">
    /// <item>el recibo (<c>INVENTARIO_RECIBOS</c>, su <c>ID</c> del contador y el folio igual al <c>ID</c>) con su único renglón
    /// (<c>INVENTARIO_RECIBOS_DETALLE</c>: la cantidad y el costo de la nota);</item>
    /// <item>su renglón del kardex («Recepción de inventario #folio»): lo que había, lo recibido en positivo, el costo de la nota y
    /// el costo con que queda;</item>
    /// <item>la existencia: lo que había <b>más</b> lo recibido;</item>
    /// <item>en <c>PRODUCTOS</c>, el costo nuevo (<c>PCOSTO</c>) y el porcentaje de ganancia recalculado con él. Con «Costo
    /// Promedio», el costo nuevo es el promedio de lo que había a su costo y lo recibido al de la nota; si no había nada, el de la
    /// nota. No toca <c>PCOSTO_ANTERIOR</c> (F4 no lo toca), ni el precio, ni el mayoreo.</item>
    /// </list>
    /// A nombre de la caja y del cajero de <paramref name="caja"/>, como los ajustes: en eleventa no queda quién recibió. No lleva turno.
    /// <para>
    /// Antes de escribir, en la misma transacción: la huella (<see cref="EleventaRestaurada"/>); la marca (si ya están todos sus
    /// recibos, regresa los mismos sin escribir); que eleventa siga en «Costo Promedio»; y que tenga todos los productos, sin
    /// borrar, que lleven inventario y que no sean kits. Si algo de eso falla, no se escribe nada
    /// (<see cref="ChoqueConEleventa"/>: queda por revisar). Si una caja de eleventa mueve alguna de esas existencias en ese instante, o
    /// crea el renglón de existencia de uno que no lo tenía, se vuelve a leer y a intentar unas veces. Los cambios a lo que ya existe van
    /// primero y los recibos al final: un choque sale antes de tomar folios del contador, que no regresa aunque se deshaga la transacción.
    /// </para>
    /// </summary>
    /// <exception cref="ArgumentException">La recepción no trae productos, o trae una cantidad que no es positiva o un costo negativo: es
    /// un error de quien la armó, no de eleventa.</exception>
    public static async Task<RecepcionEnEleventa> RecibirAsync(FbConnection c, CajaEnEleventa caja, RecepcionParaEleventa recepcion, CancellationToken ct = default)
    {
        var renglones = Juntar(recepcion.Renglones);
        var marca = MarcaLocal(recepcion);
        return await ConReintentosAsync(() => EscribirRecepcionAsync(c, caja, marca, renglones, ct), ct);
    }

    /// <summary>
    /// Además de los choques de siempre: dos transacciones crean a la vez el renglón de existencia de un producto que no lo tenía (el
    /// <c>UNIQUE (PRODUCTO_ID)</c> de <c>INVENTARIO_BALANCES</c>). Solo ese: el de otra tabla (un recibo con un ID que ya existe) no se arregla
    /// reintentando y gastaría folios (revisión de #305).
    /// </summary>
    private static bool ExistenciaCreadaALaVez(FbException ex) =>
        ex.Errors.Any(e => e.Number == 335544665 /* unique_key_violation */) && ex.Message.Contains("INVENTARIO_BALANCES", StringComparison.OrdinalIgnoreCase);

    /// <summary>La marca en hora local: si quien la arma la manda en UTC, se pasa a la hora de México.</summary>
    private static DateTime MarcaLocal(RecepcionParaEleventa recepcion) =>
        recepcion.MarcaLocal.Kind == DateTimeKind.Utc ? HoraMexico.ALocal(recepcion.MarcaLocal) : recepcion.MarcaLocal;

    public static async Task<RecepcionEnEleventa> RecibirAsync(ServidorEleventa servidor, CajaEnEleventa caja, RecepcionParaEleventa recepcion, CancellationToken ct = default)
    {
        await using var conexion = new FbConnection(servidor.Cadena());
        await conexion.OpenAsync(ct);
        return await RecibirAsync(conexion, caja, recepcion, ct);
    }

    /// <summary>
    /// Los recibos de una recepción que escribió el POS, por su marca, sin escribir nada: para saber si un intento que se cortó
    /// alcanzó a guardarla. De cada producto, su recibo. Vacío si no está; si están unos productos sí y otros no, <see cref="ChoqueConEleventa"/>.
    /// </summary>
    public static async Task<IReadOnlyList<RenglonRecibidoEnEleventa>?> BuscarRecepcionAsync(ServidorEleventa servidor, RecepcionParaEleventa recepcion, CancellationToken ct = default)
    {
        await using var c = new FbConnection(servidor.Cadena());
        await c.OpenAsync(ct);
        await using var tx = await c.BeginTransactionAsync(new FbTransactionOptions { TransactionBehavior = FbTransactionBehavior.Read | FbTransactionBehavior.Concurrency }, ct);
        await using var sql = new Sql(c, tx, ct);
        var recibos = await RecibosDeLaMarcaAsync(sql, AlSegundo(MarcaLocal(recepcion)), Juntar(recepcion.Renglones));
        await tx.CommitAsync(ct);
        return recibos;
    }

    /// <summary>
    /// El mismo producto dos veces (dos presentaciones de la misma pieza, o dos renglones de la nota) va en un solo recibo, como en
    /// eleventa (un recibo por producto, con su renglón único): la cantidad se suma y el costo es lo que vale todo entre cuántos son.
    /// </summary>
    public static List<RenglonParaRecibir> Juntar(IReadOnlyList<RenglonParaRecibir> renglones)
    {
        if (renglones.Count == 0)
            throw new ArgumentException("La recepción no trae ningún producto.", nameof(renglones));
        foreach (var r in renglones)
        {
            if (r.Cantidad <= 0)
                throw new ArgumentException($"Lo recibido del producto {r.ProductoId} es {r.Cantidad}: eleventa solo recibe cantidades positivas.", nameof(renglones));
            if (r.Costo is < 0)
                throw new ArgumentException($"El costo del producto {r.ProductoId} es negativo.", nameof(renglones));
        }
        // Si alguno del mismo producto no trae costo capturado, el producto va sin costo: no se promedia lo que no se sabe.
        return renglones.GroupBy(r => r.ProductoId).Select(g =>
        {
            var cantidad = g.Sum(r => r.Cantidad);
            return g.Count() == 1 ? g.First()
                : new RenglonParaRecibir(g.Key, cantidad, g.Any(r => r.Costo is null) ? null
                    : Math.Round(g.Sum(r => r.Cantidad * r.Costo!.Value) / cantidad, 4, MidpointRounding.AwayFromZero));
        }).ToList();
    }

    /// <summary>
    /// El costo con que queda el producto después de recibir, como lo deja eleventa con «Costo Promedio» (deducido de la copia: el
    /// kardex y <c>PCOSTO</c> lo cuadran en todos los casos): lo que había a su costo más lo recibido al de la nota, entre todo; si
    /// no había nada, el de la nota. <c>PCOSTO</c> lo guarda a cuatro decimales.
    /// </summary>
    public static decimal CostoAlRecibir(decimal habia, decimal costoAntes, decimal cantidad, decimal costo, int decimales = 4) =>
        Math.Round(habia > 0 ? (habia * costoAntes + cantidad * costo) / (habia + cantidad) : costo, decimales, MidpointRounding.AwayFromZero);

    /// <summary>
    /// <c>PORCENTAJE_GANANCIA</c> como lo recalcula F4: (precio − costo) / costo × 100, a tres decimales, con el costo ya promediado.
    /// Con el costo o el precio en cero no se sabe qué escribe eleventa (se observa): vacío, y se deja como estaba.
    /// </summary>
    public static decimal? PorcentajeDeGanancia(decimal precio, decimal costo) =>
        costo > 0 && precio > 0 ? Math.Round((precio - costo) / costo * 100, 3, MidpointRounding.AwayFromZero) : null;

    // CANTIDAD_RECIBIDA es FLOAT: la cantidad se compara como tal (0.3 guardado no es el 0.3 de doble precisión).
    private const string ConsultaDelRecibo = """
        SELECT FIRST 1 r.ID FROM INVENTARIO_RECIBOS r JOIN INVENTARIO_RECIBOS_DETALLE d ON d.INVENTARIO_RECIBO_ID = r.ID
        WHERE r.RECIBIDO_EN = @cuando AND d.PRODUCTO_ID = @p AND d.CANTIDAD_RECIBIDA = @cantidad ORDER BY r.ID
        """;

    /// <summary>
    /// Los recibos de esta marca, uno por producto, con lo que dejaron en el kardex. Vacío si no hay ninguno; si hay de unos productos
    /// y de otros no, no fue el POS (lo escribe todo junto): queda por revisar.
    /// </summary>
    private static async Task<List<RenglonRecibidoEnEleventa>?> RecibosDeLaMarcaAsync(Sql sql, DateTime cuando, List<RenglonParaRecibir> renglones)
    {
        var encontrados = new List<RenglonRecibidoEnEleventa>();
        var faltan = new List<int>();
        foreach (var r in renglones)
        {
            if (await sql.ValorAsync(ConsultaDelRecibo, [("cuando", cuando), ("p", r.ProductoId), ("cantidad", (float)r.Cantidad)]) is not { } id)
            {
                faltan.Add(r.ProductoId);
                continue;
            }
            var recibo = Convert.ToInt32(id);
            var k = await sql.FilaAsync("SELECT FIRST 1 CANTIDAD_ANTERIOR, COSTO_DESPUES FROM INVENTARIO_HISTORIAL WHERE RECIBO_INVENTARIO_ID = @r AND PRODUCTO_ID = @p ORDER BY ID",
                [("r", recibo), ("p", r.ProductoId)]);
            var habia = k is null ? 0 : Cantidad(k[0]);
            encontrados.Add(new RenglonRecibidoEnEleventa(r.ProductoId, recibo, habia, habia + r.Cantidad, k is null ? r.Costo ?? 0 : Cantidad(k[1])));
        }
        if (encontrados.Count == 0)
            return null;
        if (faltan.Count > 0)
            throw new ChoqueConEleventa($"En eleventa ya está una parte de esta recepción (recibos {string.Join(", ", encontrados.Select(e => e.ReciboId))}) y faltan "
                + $"los productos {string.Join(", ", faltan)}: el POS la escribe toda junta, así que no fue él. Revísala en eleventa antes de anotarla.");
        return encontrados;
    }

    /// <summary>
    /// El método de costo de eleventa (<see cref="ParametroMetodoDeCosto"/>, el de toda la tienda: <c>CAJA_ID</c> −1). El valor es un
    /// texto guardado en un BLOB binario; vacío si no está.
    /// </summary>
    private static async Task<string?> MetodoDeCostoAsync(Sql sql)
    {
        var valor = await sql.ValorAsync("SELECT FIRST 1 VALOR FROM CONFIGURACION WHERE PARAMETRO = @p ORDER BY CASE WHEN CAJA_ID = -1 THEN 0 ELSE 1 END, ID",
            [("p", ParametroMetodoDeCosto)]);
        return valor switch
        {
            byte[] bytes => Encoding.Latin1.GetString(bytes).Trim('\0', ' '),
            string texto => texto.Trim(),
            _ => null,
        };
    }

    private sealed record ProductoAlRecibir(RenglonParaRecibir Renglon, string Nombre, decimal Costo, decimal Precio, decimal Habia, bool ConBalance)
    {
        public decimal Queda => Habia + Renglon.Cantidad;

        /// <summary>El costo nuevo, a cuatro decimales (<c>PCOSTO</c>).</summary>
        /// <summary>El costo de cada uno que va en el recibo: el de la nota, o, sin costo capturado, el que eleventa ya tiene.</summary>
        public decimal DeLaNota => Renglon.Costo ?? Costo;

        public decimal Costo4 => Renglon.Costo is null ? Costo : CostoAlRecibir(Habia, Costo, Renglon.Cantidad, DeLaNota);

        /// <summary>
        /// <c>COSTO_DESPUES</c> lo guarda eleventa a tres decimales, del promedio sin redondear: redondear dos veces llevaría 2.45945… a 2.460
        /// en lugar de 2.459 (por revisar hasta observarlo).
        /// </summary>
        public decimal Costo3 => Renglon.Costo is null
            ? Math.Round(Costo, 3, MidpointRounding.AwayFromZero)
            : CostoAlRecibir(Habia, Costo, Renglon.Cantidad, DeLaNota, decimales: 3);
    }

    private static async Task<RecepcionEnEleventa> EscribirRecepcionAsync(FbConnection c, CajaEnEleventa caja, DateTime marca, List<RenglonParaRecibir> renglones,
        CancellationToken ct)
    {
        var cuando = AlSegundo(marca);

        await using var tx = await c.BeginTransactionAsync(new FbTransactionOptions
        {
            TransactionBehavior = FbTransactionBehavior.Write | FbTransactionBehavior.Concurrency | FbTransactionBehavior.NoWait,
        }, ct);
        await using var sql = new Sql(c, tx, ct);
        await RevisarHuellaAsync(c, tx, caja, ct);

        // La marca: ya entró (un intento anterior que aquí no se supo). No se escribe otra vez.
        if (await RecibosDeLaMarcaAsync(sql, cuando, renglones) is { } ya)
        {
            await tx.CommitAsync(ct);
            return new RecepcionEnEleventa(YaEstaba: true, ya);
        }

        if (await MetodoDeCostoAsync(sql) is var metodo && metodo != CostoPromedio)
            throw new ChoqueConEleventa(metodo is null
                ? $"Eleventa no dice con qué método calcula el costo ({ParametroMetodoDeCosto}): la recepción no se le puede mandar sin saberlo."
                : $"Eleventa calcula el costo con «{metodo}» y el POS solo sabe escribirlo con «{CostoPromedio}»: la recepción no se le manda.");

        // Todo lo que se va a escribir, leído en la misma foto. Si falta algo, no se escribe nada: se dice todo lo que falta de una vez.
        var productos = new List<ProductoAlRecibir>();
        var problemas = new List<string>();
        var sinProducto = new List<int>();
        foreach (var r in renglones)
        {
            if (await sql.FilaAsync("SELECT DESCRIPCION, PCOSTO, PVENTA, ELIMINADO_EN, USA_INVENTARIO, ES_KIT FROM PRODUCTOS WHERE ID = @id", [("id", r.ProductoId)])
                is not { } p)
            {
                problemas.Add($"eleventa no tiene el producto {r.ProductoId}");
                sinProducto.Add(r.ProductoId);
                continue;
            }
            var nombre = p[0] is string descripcion ? descripcion.Trim() : "";
            if (p[3] is not DBNull)
            {
                problemas.Add($"eleventa borró «{nombre}» (producto {r.ProductoId})");
                sinProducto.Add(r.ProductoId);
                continue;
            }
            // F4 de un kit o de un producto que no lleva inventario: no se sabe qué escribe eleventa (se observa). Hasta verlo, por revisar.
            if (Booleano(p[5]))
            {
                problemas.Add($"«{nombre}» es un kit en eleventa");
                continue;
            }
            if (!Booleano(p[4]))
            {
                problemas.Add($"«{nombre}» no lleva inventario en eleventa");
                continue;
            }
            var balance = await sql.FilaAsync("SELECT CANTIDAD_ACTUAL FROM INVENTARIO_BALANCES WHERE PRODUCTO_ID = @p", [("p", r.ProductoId)]);
            // Al milésimo, como la lectura: un granel que eleventa deja en −0.00000001 por el FLOAT es 0, no una existencia negativa.
            var habia = Math.Round(Cantidad(balance?[0]), 3, MidpointRounding.AwayFromZero);
            // Con existencia negativa (se vendió antes de que llegara la recepción) se recibe igual: la existencia queda en lo que había más lo
            // recibido, y el costo es el de la nota, como sin existencia (no hay con qué promediar). Así queda como si la recepción hubiera
            // llegado antes que la venta. Lo decidí yo (revisión de #305), por revisar hasta observar F4 con existencia negativa (punto 3).
            productos.Add(new ProductoAlRecibir(r, nombre, Cantidad(p[1]), Cantidad(p[2]), habia, balance is not null));
        }
        if (problemas.Count > 0)
            throw new ChoqueConEleventa($"La recepción no se le puede mandar a eleventa: {string.Join("; ", problemas)}. No se escribió nada.")
            {
                SinProducto = sinProducto,
            };

        // Primero lo que ya existe, que es donde puede chocar con una caja de eleventa (la existencia y el producto): así el choque sale
        // antes de tomar folios. El contador no regresa aunque la transacción se deshaga, y cada reintento quemaría unos.
        foreach (var p in productos)
        {
            var r = p.Renglon;
            // La existencia nueva, con lo leído en esta misma transacción: «lo que hay ahora más lo recibido».
            if (p.ConBalance)
                await sql.EjecutarAsync("UPDATE INVENTARIO_BALANCES SET CANTIDAD_ACTUAL = @queda WHERE PRODUCTO_ID = @p", [("p", r.ProductoId), ("queda", (double)p.Queda)]);
            else
                await sql.EjecutarAsync("INSERT INTO INVENTARIO_BALANCES (PRODUCTO_ID, CANTIDAD_ACTUAL, ALMACEN_ID) VALUES (@p, @queda, 1)",
                    [("p", r.ProductoId), ("queda", (double)p.Queda)]);
            // F4 no toca PCOSTO_ANTERIOR (visto el 30 y en la copia), ni el precio ni el mayoreo si no se cambian. Sin costo capturado, PCOSTO
            // tampoco: lo recibido entra al costo que eleventa ya tiene, y el promedio no cambia.
            if (r.Costo is null)
                continue;
            if (PorcentajeDeGanancia(p.Precio, p.Costo4) is { } ganancia)
                await sql.EjecutarAsync("UPDATE PRODUCTOS SET PCOSTO = @costo, PORCENTAJE_GANANCIA = @ganancia WHERE ID = @p",
                    [("p", r.ProductoId), ("costo", (double)p.Costo4), ("ganancia", ganancia)]);
            else
                await sql.EjecutarAsync("UPDATE PRODUCTOS SET PCOSTO = @costo WHERE ID = @p", [("p", r.ProductoId), ("costo", (double)p.Costo4)]);
        }

        // Después, los recibos: lo nuevo, que ninguna caja de eleventa tiene apartado.
        var escritos = new List<RenglonRecibidoEnEleventa>();
        foreach (var p in productos)
        {
            var r = p.Renglon;
            // El folio es el ID, y la descripción del kardex lleva el folio: el ID se toma del contador antes de armar el texto.
            var id = await sql.NuevoIdAsync("GEN_INVENTARIO_RECIBOS_ID");
            var descripcion = $"{DescripcionDeLaRecepcion}{id}";
            await sql.EjecutarAsync("""
                INSERT INTO INVENTARIO_RECIBOS (ID, FOLIO, RECIBIDO_EN, CAJA_ID, USUARIO_ID, ALMACEN_ID) VALUES (@id, @id, @cuando, @caja, @usuario, 1)
                """,
                [("id", id), ("cuando", cuando), ("caja", caja.CajaId), ("usuario", caja.CajeroId)]);
            await sql.EjecutarAsync("""
                INSERT INTO INVENTARIO_RECIBOS_DETALLE (INVENTARIO_RECIBO_ID, SECUENCIA, PRODUCTO_ID, CANTIDAD_RECIBIDA, COSTO_UNITARIO)
                VALUES (@id, 1, @p, @cantidad, @costo)
                """,
                [("id", id), ("p", r.ProductoId), ("cantidad", (double)r.Cantidad), ("costo", (double)p.DeLaNota)]);
            await sql.EjecutarAsync("""
                INSERT INTO INVENTARIO_HISTORIAL (PRODUCTO_ID, CUANDO_FUE, CANTIDAD_ANTERIOR, CANTIDAD, DESCRIPCION, COSTO_UNITARIO, COSTO_DESPUES,
                    RECIBO_INVENTARIO_ID, CAJA_ID, VENTA_POR_KIT, USUARIO_ID, ALMACEN_ID)
                VALUES (@p, @cuando, @antes, @cantidad, @descripcion, @costo, @despues, @id, @caja, 'f', @usuario, 1)
                """,
                [("p", r.ProductoId), ("cuando", cuando), ("antes", (double)p.Habia), ("cantidad", (double)r.Cantidad), ("descripcion", descripcion),
                 ("costo", (double)p.DeLaNota), ("despues", (double)p.Costo3), ("id", id), ("caja", caja.CajaId),
                 ("usuario", caja.CajeroId)]);
            escritos.Add(new RenglonRecibidoEnEleventa(r.ProductoId, id, p.Habia, p.Queda, p.Costo3));
        }

        SigueEsperando(caja);
        await tx.CommitAsync(ct);
        return new RecepcionEnEleventa(YaEstaba: false, escritos);
    }

    /// <summary>Un TBOOLEANO de eleventa: «t» o «f».</summary>
    private static bool Booleano(object? valor) => valor is string texto && texto.Trim().Equals("t", StringComparison.OrdinalIgnoreCase);
}
