using System.Security.Cryptography;
using FirebirdSql.Data.FirebirdClient;
using PapeleriaPos.Nucleo.Ventas;

namespace PapeleriaPos.Eleventa;

/// <summary>
/// Un producto como debe quedar en eleventa, armado con lo que dice el POS (<see cref="CatalogoParaEleventa.ArmarAsync"/>).
/// </summary>
/// <param name="ProductoId">
/// Su <c>PRODUCTOS.ID</c> si ya está en eleventa; vacío, se da de alta (y si ya hay uno con su código y su nombre, es él: un intento
/// anterior que se cortó al confirmar).
/// </param>
/// <param name="Codigos">
/// Los códigos de su pieza aquí: el primero es el que lleva un alta. De uno que ya está, si el de eleventa no es ninguno de estos,
/// se avisa y no se cambia (allá es la llave del producto: <see cref="ProductoEnEleventa.CodigoDistinto"/>).
/// </param>
/// <param name="Departamento">
/// El departamento de aquí: su <c>DEPARTAMENTOS.ID</c> si ya se emparejó (<see cref="DepartamentoParaEleventa.Id"/>) y su nombre,
/// para emparejarlo con uno de allá que se llame igual.
/// </param>
/// <param name="Medida">
/// <c>MEDIDA_ID</c> de eleventa: 1 pieza, 3 metro, 4 kilo, 5 litro. Con <paramref name="AGranel"/>, <c>TVENTA</c> «D»; si no, «U».
/// </param>
/// <param name="Mayoreo">El precio de mayoreo (F11); sin mayoreo, el mismo menudeo, como lo deja eleventa.</param>
/// <param name="Costo">El último costo; vacío si aquí no se sabe: no se toca el de eleventa (un alta lo lleva en cero).</param>
/// <param name="UsaInventario">Lleva inventario (mercancía); un alta sin inventario no deja balance, recibo ni kardex.</param>
/// <param name="DarDeBaja">Aquí ya no se vende: si está en eleventa, se elimina como lo hace eleventa.</param>
/// <param name="CuandoLocal">La hora del alta o la baja (la de la PC del servicio, hora de México).</param>
public sealed record ProductoParaEleventa(int? ProductoId, IReadOnlyList<string> Codigos, string Nombre, DepartamentoParaEleventa Departamento,
    bool AGranel, int Medida, decimal Precio, decimal Mayoreo, decimal? Costo, bool UsaInventario, bool DarDeBaja, DateTime CuandoLocal);

/// <param name="Id">El <c>DEPARTAMENTOS.ID</c> con que ya se emparejó; vacío, se busca por su nombre.</param>
public sealed record DepartamentoParaEleventa(int? Id, string Nombre);

/// <summary>Cómo quedó un producto en eleventa.</summary>
/// <param name="ProductoId">Su <c>PRODUCTOS.ID</c> (el nuevo, en un alta).</param>
/// <param name="Alta">Se dio de alta en este intento.</param>
/// <param name="Baja">Quedó eliminado (en este intento o ya lo estaba).</param>
/// <param name="Cambios">Lo que se le cambió, dicho para la tienda («precio $12.00 → $13.50»); vacío si ya estaba igual.</param>
/// <param name="Departamento">
/// El <c>DEPARTAMENTOS.ID</c> que le tocó a su departamento de aquí (para guardarlo emparejado); vacío si allá no hay uno con
/// ese nombre (<paramref name="FaltaElDepartamento"/>).
/// </param>
/// <param name="FaltaElDepartamento">Allá no hay un departamento con ese nombre: el producto se quedó en el que tenía (o, en un alta, sin departamento).</param>
/// <param name="CodigoDistinto">El código que tiene en eleventa, si no es ninguno de los de aquí: no se cambió.</param>
public sealed record ProductoEnEleventa(int ProductoId, bool Alta, bool Baja, IReadOnlyList<string> Cambios, int? Departamento,
    bool FaltaElDepartamento = false, string? CodigoDistinto = null);

/// <summary>
/// Eleventa no deja eliminar un producto que está en la venta que una caja tiene en pantalla (el dueño, 2026-11-30): no es un
/// error, se espera a que esa caja cobre o lo quite y se vuelve a intentar.
/// </summary>
public sealed class ProductoEnUnaVentaAbierta(string mensaje) : InvalidOperationException(mensaje);

public static partial class EnvioEleventa
{
    /// <summary>Lo que dice el kardex del recibo de un alta (docs/migracion-eleventa.md, «Cómo da de alta…»).</summary>
    public const string AltaInicial = "Alta inicial de producto";

    /// <summary>
    /// Pone un producto en eleventa como lo dice el POS, como lo haría eleventa en Productos (docs/migracion-eleventa.md, «Cómo da
    /// de alta, edita y elimina eleventa un producto»), en una sola transacción corta:
    /// <list type="bullet">
    /// <item><b>Alta:</b> la fila de <c>PRODUCTOS</c> y, si lleva inventario, su existencia en cero con el recibo «Alta inicial de
    /// producto» (recibo, su renglón y el kardex). La existencia la sigue llevando eleventa: aquí no se escribe ninguna.</item>
    /// <item><b>Cambios:</b> solo las columnas que cambiaron: el nombre, el departamento, el precio, el mayoreo y el costo (con lo
    /// que tenían antes en <c>*_ANTERIOR</c>, como los guarda eleventa). El código no: es la llave allá y no se ha observado cómo lo
    /// cambia eleventa; se avisa (<see cref="ProductoEnEleventa.CodigoDistinto"/>).</item>
    /// <item><b>Baja:</b> como eleventa: al código se le agrega un guion y una cola al azar hasta 20 letras, y se llena
    /// <c>ELIMINADO_EN</c>. Si el producto está en la venta en pantalla de una caja, no se puede
    /// (<see cref="ProductoEnUnaVentaAbierta"/>).</item>
    /// </list>
    /// Escribirlo dos veces deja lo mismo: lo que ya está igual no se toca. Antes de escribir, la huella (<see cref="EleventaRestaurada"/>).
    /// </summary>
    public static Task<ProductoEnEleventa> PonerProductoAsync(FbConnection c, CajaEnEleventa caja, ProductoParaEleventa p, CancellationToken ct = default) =>
        ConReintentosAsync(() => EscribirProductoAsync(c, caja, p, ct), ct);

    public static async Task<ProductoEnEleventa> PonerProductoAsync(ServidorEleventa servidor, CajaEnEleventa caja, ProductoParaEleventa p, CancellationToken ct = default)
    {
        await using var conexion = new FbConnection(servidor.Cadena());
        await conexion.OpenAsync(ct);
        return await PonerProductoAsync(conexion, caja, p, ct);
    }

    private static async Task<ProductoEnEleventa> EscribirProductoAsync(FbConnection c, CajaEnEleventa caja, ProductoParaEleventa p, CancellationToken ct)
    {
        await using var tx = await c.BeginTransactionAsync(new FbTransactionOptions
        {
            TransactionBehavior = FbTransactionBehavior.Write | FbTransactionBehavior.Concurrency | FbTransactionBehavior.NoWait,
        }, ct);
        await using var sql = new Sql(c, tx, ct);
        await RevisarHuellaAsync(c, tx, caja, ct);

        var fila = p.ProductoId is { } id ? await LeerProductoAsync(sql, "ID = @id", ("id", id)) : null;
        ProductoEnEleventa resultado;
        if (p.DarDeBaja)
            resultado = await DarDeBajaAsync(sql, p, fila);
        else if (fila is { Eliminado: false })
            resultado = await CambiarAsync(sql, p, fila);
        else
            resultado = await DarDeAltaAsync(sql, caja, p);
        SigueEsperando(caja);
        await tx.CommitAsync(ct);
        return resultado;
    }

    private sealed record FilaDeProducto(int Id, string Codigo, string Nombre, int? Departamento, decimal Precio, decimal PrecioBase, decimal Mayoreo,
        decimal MayoreoBase, decimal Costo, bool Eliminado);

    private static async Task<FilaDeProducto?> LeerProductoAsync(Sql sql, string donde, (string, object?) parametro) =>
        await sql.FilaAsync($"SELECT ID, CODIGO, DESCRIPCION, DEPT, PFINAL, PVENTA, PMAYOREOFINAL, MAYOREO, PCOSTO, ELIMINADO_EN FROM PRODUCTOS WHERE {donde}",
            [parametro]) is { } f
            ? new FilaDeProducto(Convert.ToInt32(f[0]), ((string)f[1]).Trim(), f[2] is string n ? n.Trim() : "", f[3] is DBNull ? null : Convert.ToInt32(f[3]),
                Cantidad(f[4]), Cantidad(f[5]), Cantidad(f[6]), Cantidad(f[7]), Cantidad(f[8]), f[9] is not DBNull)
            : null;

    /// <summary>El <c>DEPARTAMENTOS.ID</c> del departamento de aquí: el emparejado si sigue allá, o el que se llame igual.</summary>
    private static async Task<int?> DepartamentoAsync(Sql sql, DepartamentoParaEleventa d)
    {
        var deptos = await sql.FilasAsync("SELECT ID, NOMBRE FROM DEPARTAMENTOS ORDER BY ID", []);
        if (d.Id is { } id && deptos.Any(f => Convert.ToInt32(f[0]) == id))
            return id;
        var nombre = Nucleo.Catalogo.Departamento.NombreLimpio(d.Nombre);
        return deptos.Where(f => f[1] is string n && Nucleo.Catalogo.Departamento.MismoNombre(n, nombre)).Select(f => (int?)Convert.ToInt32(f[0])).FirstOrDefault();
    }

    private static async Task<ProductoEnEleventa> DarDeAltaAsync(Sql sql, CajaEnEleventa caja, ProductoParaEleventa p)
    {
        if (p.Codigos.Count == 0)
            throw new ChoqueConEleventa($"«{p.Nombre}» no tiene código: eleventa no da de alta un producto sin código. Ponle uno en F3.");
        var codigo = p.Codigos[0];
        if (codigo.Length > LargoDelCodigo)
            throw new ChoqueConEleventa($"El código «{codigo}» de «{p.Nombre}» es de más de {LargoDelCodigo} letras: eleventa no lo vendería. Ponle otro en F3.");
        var departamento = await DepartamentoAsync(sql, p.Departamento);

        // La marca: el código es la llave allá. Si ya hay uno con ese código y el mismo nombre, es el que dejó un intento que se cortó
        // al confirmar: se toma y se pone al día. Con otro nombre, es otro producto: no se escribe.
        if (await LeerProductoAsync(sql, "CODIGO = @codigo", ("codigo", codigo)) is { } ya)
        {
            if (ya.Eliminado || !string.Equals(ya.Nombre, Recortar(p.Nombre, 255), StringComparison.OrdinalIgnoreCase))
                throw new ChoqueConEleventa(ya.Eliminado
                    ? $"El código «{codigo}» es de un producto eliminado en eleventa que no se pudo liberar: revísalo allá."
                    : $"El código «{codigo}» ya es de «{ya.Nombre}» en eleventa: «{p.Nombre}» no se dio de alta allá. Revisa cuál es el bueno.");
            var cambiado = await CambiarAsync(sql, p with { ProductoId = ya.Id }, ya);
            return cambiado with { Alta = true };
        }

        // El ID se toma del contador, como el disparador, sin pisar uno que ya exista (si alguien escribió uno a mano más alto).
        int id;
        do
            id = await sql.NuevoIdAsync("GEN_PRODUCTOS_ID");
        while (await sql.ValorAsync("SELECT 1 FROM PRODUCTOS WHERE ID = @id", [("id", id)]) is not null);
        var cuando = AlSegundo(p.CuandoLocal);
        var depto = departamento ?? await SinDepartamentoAsync(sql);
        // Como un alta de eleventa (docs/migracion-eleventa.md): PFINAL igual a PVENTA, MAYOREO igual a PMAYOREOFINAL, IMPUESTOS vacío, lo de
        // antes en cero, PROVID −1. UMEDIDA y PORCENTAJE_GANANCIA no le dicen nada a eleventa: 0 y 1, como en los productos recientes.
        await sql.EjecutarAsync("""
            INSERT INTO PRODUCTOS (ID, CODIGO, DESCRIPCION, TVENTA, PCOSTO, PVENTA, DEPT, PROVID, UMEDIDA, MAYOREO, DINVMINIMO, DINVMAXIMO,
                CHECADO_EN, PORCENTAJE_GANANCIA, IMPUESTOS, PVENTA_ANTERIOR, PCOSTO_ANTERIOR, PMAYOREO_ANTERIOR, MEDIDA_ID, PFINAL, PMAYOREOFINAL,
                ES_KIT, USA_INVENTARIO)
            VALUES (@id, @codigo, @nombre, @tventa, @costo, @precio, @depto, -1, 0, @mayoreo, 0, 0, @hoy, 1, '', 0, 0, 0, @medida, @precio, @mayoreo,
                'f', @inventario)
            """,
            [("id", id), ("codigo", codigo), ("nombre", Recortar(p.Nombre, 255)), ("tventa", p.AGranel ? "D" : "U"), ("costo", (double)(p.Costo ?? 0)),
             ("precio", (double)p.Precio), ("depto", depto), ("mayoreo", (double)p.Mayoreo), ("hoy", cuando.Date), ("medida", p.Medida),
             ("inventario", p.UsaInventario ? "t" : "f")]);
        if (p.UsaInventario)
        {
            await sql.EjecutarAsync("INSERT INTO INVENTARIO_BALANCES (PRODUCTO_ID, CANTIDAD_ACTUAL, ALMACEN_ID) VALUES (@p, 0, 1)", [("p", id)]);
            // El recibo «Alta inicial de producto»: su FOLIO es su ID, con un renglón y su kardex, todo en cero (la existencia es de eleventa).
            var recibo = await sql.NuevoIdAsync("GEN_INVENTARIO_RECIBOS_ID");
            await sql.EjecutarAsync("""
                INSERT INTO INVENTARIO_RECIBOS (ID, FOLIO, RECIBIDO_EN, CAJA_ID, USUARIO_ID, ALMACEN_ID) VALUES (@r, @r, @cuando, @caja, @usuario, 1)
                """, [("r", recibo), ("cuando", cuando), ("caja", caja.CajaId), ("usuario", caja.CajeroId)]);
            await sql.EjecutarAsync("""
                INSERT INTO INVENTARIO_RECIBOS_DETALLE (INVENTARIO_RECIBO_ID, SECUENCIA, PRODUCTO_ID, CANTIDAD_RECIBIDA, COSTO_UNITARIO)
                VALUES (@r, 1, @p, 0, @costo)
                """, [("r", recibo), ("p", id), ("costo", (double)(p.Costo ?? 0))]);
            await sql.EjecutarAsync("""
                INSERT INTO INVENTARIO_HISTORIAL (PRODUCTO_ID, CUANDO_FUE, CANTIDAD_ANTERIOR, CANTIDAD, DESCRIPCION, COSTO_UNITARIO, COSTO_DESPUES,
                    RECIBO_INVENTARIO_ID, CAJA_ID, VENTA_POR_KIT, USUARIO_ID, ALMACEN_ID)
                VALUES (@p, @cuando, 0, 0, @alta, @costo, @costo, @r, @caja, 'f', @usuario, 1)
                """,
                [("p", id), ("cuando", cuando), ("alta", AltaInicial), ("costo", (double)(p.Costo ?? 0)), ("r", recibo), ("caja", caja.CajaId), ("usuario", caja.CajeroId)]);
        }
        return new ProductoEnEleventa(id, Alta: true, Baja: false, [$"alta con el código {codigo}"], departamento, FaltaElDepartamento: departamento is null);
    }

    private static async Task<ProductoEnEleventa> CambiarAsync(Sql sql, ProductoParaEleventa p, FilaDeProducto f)
    {
        var departamento = await DepartamentoAsync(sql, p.Departamento);
        var columnas = new List<string>();
        var valores = new List<(string, object?)> { ("id", f.Id) };
        var cambios = new List<string>();
        var nombre = Recortar(p.Nombre, 255);
        if (!string.Equals(f.Nombre, nombre, StringComparison.Ordinal))
        {
            columnas.Add("DESCRIPCION = @nombre");
            valores.Add(("nombre", nombre));
            cambios.Add($"nombre «{f.Nombre}» → «{nombre}»");
        }
        if (departamento is { } depto && depto != f.Departamento)
        {
            columnas.Add("DEPT = @depto");
            valores.Add(("depto", depto));
            cambios.Add($"departamento {f.Departamento} → {depto}");
        }
        // PFINAL y PVENTA van juntos (aquí no se desglosa IVA), y lo de antes queda en *_ANTERIOR, como lo deja eleventa.
        if (Distinto(f.Precio, p.Precio) || Distinto(f.PrecioBase, p.Precio))
        {
            columnas.Add("PVENTA = @precio, PFINAL = @precio, PVENTA_ANTERIOR = @precioAntes");
            valores.AddRange([("precio", (double)p.Precio), ("precioAntes", (double)f.PrecioBase)]);
            cambios.Add($"precio {Pesos(f.Precio)} → {Pesos(p.Precio)}");
        }
        if (Distinto(f.Mayoreo, p.Mayoreo) || Distinto(f.MayoreoBase, p.Mayoreo))
        {
            columnas.Add("MAYOREO = @mayoreo, PMAYOREOFINAL = @mayoreo, PMAYOREO_ANTERIOR = @mayoreoAntes");
            valores.AddRange([("mayoreo", (double)p.Mayoreo), ("mayoreoAntes", (double)f.MayoreoBase)]);
            cambios.Add($"mayoreo {Pesos(f.Mayoreo)} → {Pesos(p.Mayoreo)}");
        }
        if (p.Costo is { } costo && Distinto(f.Costo, costo))
        {
            columnas.Add("PCOSTO = @costo, PCOSTO_ANTERIOR = @costoAntes");
            valores.AddRange([("costo", (double)costo), ("costoAntes", (double)f.Costo)]);
            cambios.Add($"costo {Pesos(f.Costo)} → {Pesos(costo)}");
        }
        if (columnas.Count > 0)
            await sql.EjecutarAsync($"UPDATE PRODUCTOS SET {string.Join(", ", columnas)} WHERE ID = @id", [.. valores]);
        var codigoDistinto = p.Codigos.Contains(f.Codigo, StringComparer.Ordinal) ? null : f.Codigo;
        return new ProductoEnEleventa(f.Id, Alta: false, Baja: false, cambios, departamento, FaltaElDepartamento: departamento is null, codigoDistinto);
    }

    private static async Task<ProductoEnEleventa> DarDeBajaAsync(Sql sql, ProductoParaEleventa p, FilaDeProducto? f)
    {
        // Ya no está, o ya está eliminado: no hay nada que hacer.
        if (f is null || f.Eliminado)
            return new ProductoEnEleventa(f?.Id ?? p.ProductoId ?? 0, Alta: false, Baja: true, [], f?.Departamento);
        // La venta en pantalla de cada caja de eleventa es su ticket abierto, y sus artículos guardan el código.
        if (await sql.ValorAsync("""
                SELECT FIRST 1 t.CAJA_ID FROM VENTATICKETS t JOIN VENTATICKETS_ARTICULOS a ON a.TICKET_ID = t.ID
                WHERE t.ESTA_ABIERTO = 't' AND a.PRODUCTO_CODIGO = @codigo
                """, [("codigo", f.Codigo)]) is { } cajaAbierta)
            throw new ProductoEnUnaVentaAbierta($"«{f.Nombre}» está en la venta que la caja {cajaAbierta} de eleventa tiene en pantalla: se da de baja en "
                + "cuanto esa caja cobre o lo quite.");
        string eliminado;
        do
            eliminado = ConCola(f.Codigo);
        while (await sql.ValorAsync("SELECT 1 FROM PRODUCTOS WHERE CODIGO = @c", [("c", eliminado)]) is not null);
        await sql.EjecutarAsync("UPDATE PRODUCTOS SET CODIGO = @eliminado, ELIMINADO_EN = @cuando WHERE ID = @id",
            [("eliminado", eliminado), ("cuando", AlSegundo(p.CuandoLocal)), ("id", f.Id)]);
        return new ProductoEnEleventa(f.Id, Alta: false, Baja: true, [$"baja (su código {f.Codigo} quedó libre)"], f.Departamento);
    }

    /// <summary>
    /// El código de un producto eliminado, como lo deja eleventa: el de antes, un guion y una cola al azar hasta completar 20 letras
    /// (con al menos 4 de cola: un código largo se recorta).
    /// </summary>
    public static string ConCola(string codigo)
    {
        const string letras = "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";
        var antes = codigo.Length > LargoDelCodigo - 5 ? codigo[..(LargoDelCodigo - 5)] : codigo;
        var cola = LargoDelCodigo - antes.Length - 1;
        return $"{antes}-{RandomNumberGenerator.GetString(letras, cola)}";
    }

    /// <summary>Dos precios de eleventa (FLOAT) distintos al centavo.</summary>
    private static bool Distinto(decimal a, decimal b) => Math.Round(a, 2) != Math.Round(b, 2);

    private static string Pesos(decimal valor) => valor.ToString("$#,##0.00", System.Globalization.CultureInfo.InvariantCulture);
}
