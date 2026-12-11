using System.Globalization;
using System.Security.Cryptography;
using FirebirdSql.Data.FirebirdClient;
using PapeleriaPos.Nucleo.Catalogo;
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
/// Los códigos de su pieza aquí: el primero es el que lleva un alta. De uno que ya está, si el de eleventa no es ninguno de estos, no se
/// escribe nada y queda por revisar: allá es la llave del producto y sus ventas lo guardan como texto (docs/migracion-eleventa.md).
/// </param>
/// <param name="Nombre">
/// El nombre con que se da de alta: el que ya tuvo en eleventa si lo tiene guardado (<c>Variante.NombreEnEleventa</c>), o el del POS. A
/// uno que ya está no se le escribe: eleventa conserva el suyo (terminar el puente, docs/propuestas/puente-terminacion.md, sección 1).
/// </param>
/// <param name="Departamento">
/// El departamento de aquí: su <c>DEPARTAMENTOS.ID</c> si ya se emparejó (<see cref="DepartamentoParaEleventa.Id"/>) y su nombre,
/// para emparejarlo con uno activo de allá que se llame igual o, si no hay, crearlo como lo crea eleventa.
/// </param>
/// <param name="Medida">
/// <c>MEDIDA_ID</c> de eleventa: 1 pieza, 3 metro, 4 kilo, 5 litro. Con <paramref name="AGranel"/>, <c>TVENTA</c> «D»; si no, «U».
/// </param>
/// <param name="Mayoreo">
/// El precio de mayoreo (F11); vacío si aquí no se sabe (no se ha emparejado ninguna escala con él): no se toca el de eleventa, y un
/// alta va sin mayoreo (el mismo menudeo, como lo deja eleventa).
/// </param>
/// <param name="Costo">El último costo de aquí, solo para un alta (vacío, en cero).</param>
/// <param name="CostoAMano">
/// De uno que ya está: el costo capturado a mano aquí después de lo último que se le mandó. Solo con él se escribe <c>PCOSTO</c> (y su
/// <c>PCOSTO_ANTERIOR</c>, como lo deja eleventa al cambiar el costo a mano: visto el 30). Vacío, no se toca: el de eleventa lo deja su
/// recepción de mercancía (con «Costo Promedio», el promedio, sin tocar <c>PCOSTO_ANTERIOR</c>).
/// </param>
/// <param name="DarDeBaja">Aquí ya no se vende: si está en eleventa, se elimina como lo hace eleventa.</param>
/// <param name="CuandoLocal">La hora del alta o la baja (la de la PC del servicio, hora de México).</param>
public sealed record ProductoParaEleventa(int? ProductoId, IReadOnlyList<string> Codigos, string Nombre, DepartamentoParaEleventa Departamento,
    bool AGranel, int Medida, decimal Precio, decimal? Mayoreo, decimal? Costo, decimal? CostoAMano, bool UsaInventario, bool DarDeBaja, DateTime CuandoLocal);

/// <param name="Id">El <c>DEPARTAMENTOS.ID</c> con que ya se emparejó (el más bajo); vacío, se busca por su nombre.</param>
/// <param name="Activo">Aquí se usa; desactivado, en eleventa se borra como allá (<see cref="EnvioEleventa.PonerDepartamentoAsync"/>).</param>
/// <param name="Emparejados">
/// Todos los de allá emparejados con él, de menor a mayor: se usa el primero que siga activo allá (como la lectura,
/// <see cref="CatalogoParaEleventa.EmparejadoActivo"/>). Vacío, solo <paramref name="Id"/>.
/// </param>
public sealed record DepartamentoParaEleventa(int? Id, string Nombre, bool Activo = true, IReadOnlyList<int>? Emparejados = null)
{
    /// <summary>Los de allá que pueden ser el suyo, de menor a mayor.</summary>
    public IReadOnlyList<int> Candidatos => Emparejados is { Count: > 0 } todos ? todos : Id is { } id ? [id] : [];

    public bool Equals(DepartamentoParaEleventa? otro) =>
        otro is not null && Id == otro.Id && Nombre == otro.Nombre && Activo == otro.Activo && Candidatos.SequenceEqual(otro.Candidatos);

    public override int GetHashCode() => HashCode.Combine(Id, Nombre, Activo);
}

/// <summary>Cómo quedó un producto en eleventa.</summary>
/// <param name="ProductoId">Su <c>PRODUCTOS.ID</c> (el nuevo, en un alta).</param>
/// <param name="Alta">Se dio de alta en este intento.</param>
/// <param name="Baja">Quedó eliminado (en este intento o ya lo estaba).</param>
/// <param name="Cambios">Lo que se le cambió, dicho para la tienda («precio $12.00 → $13.50»); vacío si ya estaba igual.</param>
/// <param name="Departamento">
/// El <c>DEPARTAMENTOS.ID</c> que le tocó a su departamento de aquí (para guardarlo emparejado); vacío si no se pudo
/// (<paramref name="FaltaElDepartamento"/>).
/// </param>
/// <param name="FaltaElDepartamento">
/// Por qué su departamento no está allá (su nombre no cabe en las 20 letras de eleventa): el producto se quedó en el que tenía (o, en un
/// alta, sin departamento).
/// </param>
/// <param name="DepartamentoCreado">Su departamento no estaba allá y se creó en este intento.</param>
/// <param name="Nombre">
/// Cómo se llama allá después de escribir (su <c>DESCRIPCION</c>): el nombre con que se dio de alta o el que ya tenía, que el puente
/// no cambia (terminar el puente, sección 1). Vacío en una baja. Aquí queda como su <c>Variante.NombreEnEleventa</c>.
/// </param>
public sealed record ProductoEnEleventa(int ProductoId, bool Alta, bool Baja, IReadOnlyList<string> Cambios, int? Departamento,
    string? FaltaElDepartamento = null, bool DepartamentoCreado = false, string? Nombre = null);

/// <summary>
/// Eleventa no deja eliminar un producto que está en la venta que una caja tiene en pantalla (el dueño, 2026-11-30): no es un
/// error, se espera a que esa caja cobre o lo quite y se vuelve a intentar.
/// </summary>
public sealed class ProductoEnUnaVentaAbierta(string mensaje) : InvalidOperationException(mensaje);

public static partial class EnvioEleventa
{
    /// <summary>Lo que dice el kardex del recibo de un alta (docs/migracion-eleventa.md, «Cómo da de alta…»).</summary>
    public const string AltaInicial = "Alta inicial de producto";

    /// <summary>Lo más largo que eleventa guarda como nombre de un departamento: corta lo demás (visto, 2026-11-30). Aquí no se corta.</summary>
    public const int LargoDelDepartamento = 20;

    /// <summary>
    /// Pone un producto en eleventa como lo dice el POS, como lo haría eleventa en Productos (docs/migracion-eleventa.md, «Cómo da
    /// de alta, edita y elimina eleventa un producto», visto en la tienda), en una sola transacción corta:
    /// <list type="bullet">
    /// <item><b>Alta:</b> la fila de <c>PRODUCTOS</c> y, si lleva inventario, su existencia en cero con el recibo «Alta inicial de
    /// producto» (recibo, su renglón y el kardex). La existencia la sigue llevando eleventa: aquí no se escribe ninguna.</item>
    /// <item><b>Cambios:</b> solo las columnas que cambiaron: el departamento, el precio, el mayoreo y el costo (con lo que tenían
    /// antes en <c>*_ANTERIOR</c>, como eleventa). El nombre no: se escribe una sola vez, en el alta, y eleventa conserva el suyo
    /// (terminar el puente, docs/propuestas/puente-terminacion.md, sección 1). Si el código de allá no es ninguno de los de aquí, no se
    /// escribe nada: queda por revisar (<see cref="ChoqueConEleventa"/>).</item>
    /// <item><b>El departamento:</b> el emparejado si sigue activo allá, o el activo que se llame igual; si no hay, se crea como lo crea
    /// eleventa, en la misma transacción. Un nombre de más de 20 letras no se crea ni se corta: se avisa.</item>
    /// <item><b>Baja:</b> como eleventa: al código se le agrega un guion y una cola al azar, y se llena <c>ELIMINADO_EN</c>. Con
    /// existencia distinta de cero no se elimina (eleventa tampoco): queda por revisar para ajustarla a cero. Si está en la venta en
    /// pantalla de una caja, espera (<see cref="ProductoEnUnaVentaAbierta"/>).</item>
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

    /// <summary>Si ese renglón de <c>DEPARTAMENTOS</c> está activo: eleventa guarda <c>ACTIVO</c> como una letra, «1» por omisión.</summary>
    private static bool Activo(object? valor) => valor is DBNull or null || valor.ToString()!.Trim() is "1" or "t" or "T";

    /// <summary>
    /// El <c>DEPARTAMENTOS.ID</c> del departamento de aquí: el emparejado si sigue activo allá, el activo que se llame igual, o uno nuevo
    /// como lo crea eleventa (visto el 27 y el 30: el contador y un renglón con <c>PORCENTAJE_IMPUESTO</c> 0 y <c>ACTIVO</c> 1, nada más).
    /// Un nombre de más de 20 letras no se crea: eleventa lo cortaría, y el corte lo decide el dueño (vacío, con el porqué).
    /// </summary>
    private static async Task<(int? Id, bool Creado, string? Falta)> DepartamentoAsync(Sql sql, DepartamentoParaEleventa d)
    {
        var activos = (await sql.FilasAsync("SELECT ID, NOMBRE, ACTIVO FROM DEPARTAMENTOS ORDER BY ID", [])).Where(f => Activo(f[2])).ToList();
        if (CatalogoParaEleventa.EmparejadoActivo(d.Candidatos, id => activos.Any(f => Convert.ToInt32(f[0]) == id)) is { } emparejado)
            return (emparejado, false, null);
        var nombre = Departamento.NombreLimpio(d.Nombre);
        // El «Sin departamento» de aquí (el que crea la lectura) es el «- Sin Departamento -» de eleventa: no se crea otro junto a él.
        if (ReglasEleventa.EsSinDepartamento(nombre))
            return (await SinDepartamentoDelCatalogoAsync(sql), false, null);
        if (activos.FirstOrDefault(f => f[1] is string n && Departamento.MismoNombre(n, nombre)) is { } igual)
            return (Convert.ToInt32(igual[0]), false, null);
        if (nombre.Length == 0)
            return (null, false, "El departamento no tiene nombre.");
        if (nombre.Length > LargoDelDepartamento)
            return (null, false, $"El departamento «{nombre}» tiene más de {LargoDelDepartamento} letras: eleventa lo cortaría. Ponle un nombre más corto aquí.");
        // El ID del contador, como el disparador, sin pisar uno que ya exista (si alguien escribió uno a mano más alto).
        int nuevo;
        do
            nuevo = await sql.NuevoIdAsync("GEN_DEPARTAMENTOS_ID");
        while (await sql.ValorAsync("SELECT 1 FROM DEPARTAMENTOS WHERE ID = @id", [("id", nuevo)]) is not null);
        await sql.EjecutarAsync("INSERT INTO DEPARTAMENTOS (ID, NOMBRE, PORCENTAJE_IMPUESTO, ACTIVO) VALUES (@id, @nombre, 0, '1')", [("id", nuevo), ("nombre", nombre)]);
        return (nuevo, true, null);
    }

    private static async Task<ProductoEnEleventa> DarDeAltaAsync(Sql sql, CajaEnEleventa caja, ProductoParaEleventa p)
    {
        if (p.Codigos.Count == 0)
            throw new ChoqueConEleventa($"«{p.Nombre}» no tiene código: eleventa no da de alta un producto sin código. Ponle uno en F3.");
        var codigo = p.Codigos[0];
        if (codigo.Length > LargoDelCodigo)
            throw new ChoqueConEleventa($"El código «{codigo}» de «{p.Nombre}» es de más de {LargoDelCodigo} letras: eleventa no lo vendería. Ponle otro en F3.");
        // Un alta a granel solo se observó por metro (el 28): por litro, por pieza a granel o por kilo no se ha visto, y no se adivina.
        if (p.AGranel && p.Medida != 3)
            throw new ChoqueConEleventa($"«{p.Nombre}» se vende a granel {(p.Medida switch { 5 => "por litro", 4 => "por kilo", _ => "por pieza" })}: un alta así "
                + "no se ha observado en eleventa y no se le manda. Dalo de alta allá a mano, o revisa su unidad.");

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

        var (departamento, creado, falta) = await DepartamentoAsync(sql, p.Departamento);
        // El ID se toma del contador, como el disparador, sin pisar uno que ya exista (si alguien escribió uno a mano más alto).
        int id;
        do
            id = await sql.NuevoIdAsync("GEN_PRODUCTOS_ID");
        while (await sql.ValorAsync("SELECT 1 FROM PRODUCTOS WHERE ID = @id", [("id", id)]) is not null);
        var cuando = AlSegundo(p.CuandoLocal);
        var depto = departamento ?? await SinDepartamentoDelCatalogoAsync(sql);
        var costo = p.Costo ?? 0;
        var mayoreo = p.Mayoreo ?? p.Precio;
        // Como el alta de eleventa (vista el 28 y el 30): PFINAL igual a PVENTA, MAYOREO igual a PMAYOREOFINAL, IMPUESTOS vacío, lo de antes
        // en cero, PROVID −1, CHECADO_EN vacío. UMEDIDA no dice nada (un número de la memoria del programa): el del producto más reciente de
        // allá. PORCENTAJE_GANANCIA del alta tampoco es el margen (lo visto el 30 no sigue ninguna fórmula): se escribe, por decisión y no
        // por lo observado, el que calcula eleventa al recibir mercancía (F4).
        var umedida = await sql.ValorAsync("SELECT FIRST 1 UMEDIDA FROM PRODUCTOS WHERE UMEDIDA IS NOT NULL ORDER BY ID DESC", []) ?? 0;
        var ganancia = costo > 0 ? Math.Round((p.Precio - costo) / costo * 100, 3) : 0;
        await sql.EjecutarAsync("""
            INSERT INTO PRODUCTOS (ID, CODIGO, DESCRIPCION, TVENTA, PCOSTO, PVENTA, DEPT, PROVID, UMEDIDA, MAYOREO, DINVMINIMO, DINVMAXIMO,
                PORCENTAJE_GANANCIA, IMPUESTOS, PVENTA_ANTERIOR, PCOSTO_ANTERIOR, PMAYOREO_ANTERIOR, MEDIDA_ID, PFINAL, PMAYOREOFINAL,
                ES_KIT, USA_INVENTARIO)
            VALUES (@id, @codigo, @nombre, @tventa, @costo, @precio, @depto, -1, @umedida, @mayoreo, 0, 0, @ganancia, '', 0, 0, 0, @medida, @precio,
                @mayoreo, 'f', @inventario)
            """,
            [("id", id), ("codigo", codigo), ("nombre", Recortar(p.Nombre, 255)), ("tventa", p.AGranel ? "D" : "U"), ("costo", (double)costo),
             ("precio", (double)p.Precio), ("depto", depto), ("umedida", Convert.ToInt32(umedida)), ("mayoreo", (double)mayoreo), ("ganancia", ganancia),
             ("medida", p.Medida), ("inventario", p.UsaInventario ? "t" : "f")]);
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
                """, [("r", recibo), ("p", id), ("costo", (double)costo)]);
            await sql.EjecutarAsync("""
                INSERT INTO INVENTARIO_HISTORIAL (PRODUCTO_ID, CUANDO_FUE, CANTIDAD_ANTERIOR, CANTIDAD, DESCRIPCION, COSTO_UNITARIO, COSTO_DESPUES,
                    RECIBO_INVENTARIO_ID, CAJA_ID, VENTA_POR_KIT, USUARIO_ID, ALMACEN_ID)
                VALUES (@p, @cuando, 0, 0, @alta, @costo, @costo, @r, @caja, 'f', @usuario, 1)
                """,
                [("p", id), ("cuando", cuando), ("alta", AltaInicial), ("costo", (double)costo), ("r", recibo), ("caja", caja.CajaId), ("usuario", caja.CajeroId)]);
        }
        return new ProductoEnEleventa(id, Alta: true, Baja: false, [$"alta con el código {codigo}"], departamento, falta, creado, Recortar(p.Nombre, 255));
    }

    private static async Task<ProductoEnEleventa> CambiarAsync(Sql sql, ProductoParaEleventa p, FilaDeProducto f)
    {
        // El código de allá ya no es ninguno de los de aquí: es otro producto o se le cambió el código aquí. No se escribe nada.
        if (!p.Codigos.Contains(f.Codigo, StringComparer.Ordinal))
            throw new ChoqueConEleventa($"En eleventa «{f.Nombre}» tiene el código {f.Codigo}, que aquí ya no tiene: no se le escribió nada. El código no se "
                + "cambia desde aquí (allá es la llave del producto y sus ventas lo guardan); regrésalo aquí o cámbialo en eleventa.");
        var (departamento, creado, falta) = await DepartamentoAsync(sql, p.Departamento);
        var columnas = new List<string>();
        var valores = new List<(string, object?)> { ("id", f.Id) };
        var cambios = new List<string>();
        // El nombre no se escribe: eleventa conserva el suyo y aquí cada variante guarda aparte cómo se llama allá (terminar el puente,
        // sección 1). Tampoco en el reintento de un alta que se cortó, que también pasa por aquí.
        if (departamento is { } depto && depto != f.Departamento)
        {
            columnas.Add("DEPT = @depto");
            valores.Add(("depto", depto));
            cambios.Add($"departamento {f.Departamento} → {depto}");
        }
        // PFINAL y PVENTA van juntos (aquí no se desglosa IVA), y lo de antes queda en *_ANTERIOR, como lo deja eleventa (visto el 30).
        if (Distinto(f.Precio, p.Precio) || Distinto(f.PrecioBase, p.Precio))
        {
            columnas.Add("PVENTA = @precio, PFINAL = @precio, PVENTA_ANTERIOR = @precioAntes");
            valores.AddRange([("precio", (double)p.Precio), ("precioAntes", (double)f.PrecioBase)]);
            cambios.Add($"precio {Pesos(f.Precio)} → {Pesos(p.Precio)}");
        }
        // «Sin mayoreo» allá es cero o el mismo menudeo: es lo mismo que un mayoreo de aquí igual al precio.
        if (p.Mayoreo is { } mayoreo && !MismoMayoreo(f.Mayoreo, f.Precio, mayoreo, p.Precio))
        {
            columnas.Add("MAYOREO = @mayoreo, PMAYOREOFINAL = @mayoreo, PMAYOREO_ANTERIOR = @mayoreoAntes");
            valores.AddRange([("mayoreo", (double)mayoreo), ("mayoreoAntes", (double)f.MayoreoBase)]);
            cambios.Add($"mayoreo {Pesos(f.Mayoreo)} → {Pesos(mayoreo)}");
        }
        if (p.CostoAMano is { } costo && Distinto(f.Costo, costo))
        {
            columnas.Add("PCOSTO = @costo, PCOSTO_ANTERIOR = @costoAntes");
            valores.AddRange([("costo", (double)costo), ("costoAntes", (double)f.Costo)]);
            cambios.Add($"costo {Pesos(f.Costo)} → {Pesos(costo)}");
        }
        if (columnas.Count > 0)
            await sql.EjecutarAsync($"UPDATE PRODUCTOS SET {string.Join(", ", columnas)} WHERE ID = @id", [.. valores]);
        return new ProductoEnEleventa(f.Id, Alta: false, Baja: false, cambios, departamento, falta, creado, f.Nombre);
    }

    /// <summary>Si el mayoreo de allá ya es el de aquí: «sin mayoreo» (cero o igual al menudeo) vale lo mismo en los dos lados.</summary>
    private static bool MismoMayoreo(decimal alla, decimal precioAlla, decimal aqui, decimal precioAqui)
    {
        var sinAlla = Math.Round(alla, 2) == 0 || !Distinto(alla, precioAlla);
        var sinAqui = Math.Round(aqui, 2) == 0 || !Distinto(aqui, precioAqui);
        return sinAlla && sinAqui || !Distinto(alla, aqui);
    }

    private static async Task<ProductoEnEleventa> DarDeBajaAsync(Sql sql, ProductoParaEleventa p, FilaDeProducto? f)
    {
        // Ya no está, o ya está eliminado: no hay nada que hacer.
        if (f is null || f.Eliminado)
            return new ProductoEnEleventa(f?.Id ?? p.ProductoId ?? 0, Alta: false, Baja: true, [], f?.Departamento);
        // Con existencia, eleventa no deja eliminar (visto el 30): primero se ajusta a cero. Aquí tampoco se ajusta solo (dueño, 2026-11-30).
        var existencia = Cantidad(await sql.ValorAsync("SELECT CANTIDAD_ACTUAL FROM INVENTARIO_BALANCES WHERE PRODUCTO_ID = @p", [("p", f.Id)]));
        if (existencia != 0)
            throw new ChoqueConEleventa($"«{f.Nombre}» tiene {existencia.ToString("0.###", CultureInfo.InvariantCulture)} en existencia en eleventa: "
                + "eleventa no elimina un producto con existencia. Ajústala a 0 y se da de baja.");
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
    /// Un departamento ya emparejado, como lo dice el POS: su nombre (visto el 27: solo <c>NOMBRE</c>) o, si aquí se desactivó, el borrado
    /// de eleventa (visto el 27 y el 30): <c>NOMBRE</c> «&lt;nombre&gt; Eliminado dd/mm/aaaa hh:mm:ss», <c>ACTIVO</c> 0, y sus productos al
    /// «- Sin Departamento -». Si allá ya no está activo, no hay nada que hacer (el siguiente producto que lo necesite lo vuelve a crear).
    /// Regresa lo que cambió; un nombre de más de 20 letras no se escribe (<see cref="ChoqueConEleventa"/>).
    /// </summary>
    /// <param name="enCual">Con el <c>DEPARTAMENTOS.ID</c> sobre el que se actuó (el emparejado activo más bajo), si hubo uno.</param>
    public static async Task<IReadOnlyList<string>> PonerDepartamentoAsync(FbConnection c, CajaEnEleventa caja, DepartamentoParaEleventa d, DateTime cuandoLocal,
        CancellationToken ct = default, Action<int>? enCual = null) =>
        await ConReintentosAsync(async () =>
        {
            await using var tx = await c.BeginTransactionAsync(new FbTransactionOptions
            {
                TransactionBehavior = FbTransactionBehavior.Write | FbTransactionBehavior.Concurrency | FbTransactionBehavior.NoWait,
            }, ct);
            await using var sql = new Sql(c, tx, ct);
            await RevisarHuellaAsync(c, tx, caja, ct);
            var cambios = new List<string>();
            // El emparejado que sigue activo allá, el de número más bajo (como la lectura).
            var activos = new List<(int Id, string Nombre)>();
            foreach (var candidato in d.Candidatos)
                if (await sql.FilaAsync("SELECT NOMBRE, ACTIVO FROM DEPARTAMENTOS WHERE ID = @id", [("id", candidato)]) is { } f && Activo(f[1]))
                    activos.Add((candidato, f[0] is string n ? n.Trim() : ""));
            if (activos.Count > 0)
            {
                var (id, antes) = activos[0];
                enCual?.Invoke(id);
                // Los especiales de eleventa (de ellos dependen las bajas, las altas sin departamento y las ventas con artículo común) no se
                // renombran ni se borran desde aquí, aunque estén emparejados o aquí se llamen de otro modo.
                if ((CatalogoParaEleventa.EsEspecial(antes) || CatalogoParaEleventa.EsEspecial(d.Nombre))
                    && (!d.Activo || !string.Equals(antes, Departamento.NombreLimpio(d.Nombre), StringComparison.Ordinal)))
                    throw new ChoqueConEleventa($"«{antes}» es un departamento especial de eleventa: desde aquí no se renombra ni se borra (de él dependen "
                        + "las bajas, las altas sin departamento o las ventas con artículo común).");
                if (!d.Activo)
                {
                    var sin = await SinDepartamentoDelCatalogoAsync(sql);
                    await sql.EjecutarAsync("UPDATE DEPARTAMENTOS SET NOMBRE = @nombre, ACTIVO = '0' WHERE ID = @id",
                        [("nombre", Recortar($"{antes} Eliminado {AlSegundo(cuandoLocal).ToString("dd/MM/yyyy HH:mm:ss", CultureInfo.InvariantCulture)}", 255)), ("id", id)]);
                    var movidos = await sql.EjecutarAsync("UPDATE PRODUCTOS SET DEPT = @sin WHERE DEPT = @id", [("sin", sin), ("id", id)]);
                    cambios.Add($"borrado (sus {movidos} productos pasaron al departamento {sin})");
                }
                else
                {
                    var nombre = Departamento.NombreLimpio(d.Nombre);
                    if (nombre.Length > LargoDelDepartamento)
                        throw new ChoqueConEleventa($"El departamento «{nombre}» tiene más de {LargoDelDepartamento} letras: eleventa lo cortaría. Ponle un nombre más corto aquí.");
                    if (!string.Equals(antes, nombre, StringComparison.Ordinal))
                    {
                        await sql.EjecutarAsync("UPDATE DEPARTAMENTOS SET NOMBRE = @nombre WHERE ID = @id", [("nombre", nombre), ("id", id)]);
                        cambios.Add($"nombre «{antes}» → «{nombre}»");
                    }
                }
            }
            SigueEsperando(caja);
            await tx.CommitAsync(ct);
            return (IReadOnlyList<string>)cambios;
        }, ct);

    /// <summary>
    /// El «- Sin Departamento -» de eleventa, activo, buscado por su nombre (no se fija su número). Si no hay, no se escribe: lo del catálogo
    /// no cae en el de los artículos comunes.
    /// </summary>
    private static async Task<int> SinDepartamentoDelCatalogoAsync(Sql sql)
    {
        foreach (var fila in await sql.FilasAsync("SELECT ID, NOMBRE, ACTIVO FROM DEPARTAMENTOS ORDER BY ID", []))
        {
            if (fila[1] is string nombre && ReglasEleventa.EsSinDepartamento(nombre) && Activo(fila[2]))
                return Convert.ToInt32(fila[0]);
        }
        throw new ChoqueConEleventa("En eleventa no hay un «- Sin Departamento -» activo: no se escribió. Revísalo en eleventa.");
    }

    /// <summary>
    /// El código de un producto eliminado, como lo deja eleventa: el de antes, un guion y una cola al azar. En lo observado quedó de 20
    /// letras; aquí la cola completa 20 (con al menos 4: un código largo se recorta), sin contar con ese largo en ningún otro lado.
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

    private static string Pesos(decimal valor) => valor.ToString("$#,##0.00", CultureInfo.InvariantCulture);
}
