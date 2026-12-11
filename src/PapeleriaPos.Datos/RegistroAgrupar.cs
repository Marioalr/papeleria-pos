using System.Globalization;
using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Control;

namespace PapeleriaPos.Datos;

/// <summary>
/// «Mover a otro producto…» de la ficha (terminar el puente con eleventa, docs/propuestas/puente-terminacion.md, sección 2): agrupar una
/// variante en otro producto del mismo tipo, o separarla en uno nuevo («A un producto nuevo», solo de un producto con varias). El mismo tipo
/// es el mismo <see cref="TipoProducto"/> (la revisión del PR 1, F2): así los dos llevan inventario o ninguno, como pide el diseño, y un
/// servicio no pasa callado a cobro de terceros (allá el dinero es del proveedor) ni a kit. Solo cambia de qué producto es:
/// <list type="bullet">
/// <item>se lleva su precio, sus códigos, su existencia, sus presentaciones y lo que cuelga de ella: su foto, su lugar en el exhibidor,
/// sus temporadas y sus promociones, que son de la variante y no del producto (2026-12-11, la sesión que fusiona; por revisar);</item>
/// <item>toma la marca, el departamento, el impuesto y la clave SAT de su producto nuevo (al separar, el nuevo los copia del de origen).
/// Si cambia el departamento o la marca, le tocan las promociones de los nuevos y ya no las de antes: la confirmación lo dice;</item>
/// <item>el producto que se queda sin variantes se desactiva, sin nada;</item>
/// <item>en eleventa no cambia nada: allá se sigue llamando como se llama (<see cref="Variante.NombreEnEleventa"/>). Hasta que la bandeja
/// deje de mandar departamentos fuera de un alta (PR 2 del puente), con el POS mandando en el catálogo un departamento nuevo sí baja, como
/// cualquier cambio de departamento, y la confirmación lo dice.</item>
/// </list>
/// La variante y los dos productos suben su versión: la copia de las cajas, la búsqueda y el central se enteran. Lo hace quien tiene
/// «Productos, precios y etiquetas», mande quien mande en el catálogo. La ficha pide guardar antes lo que tenga sin guardar.
/// </summary>
/// <param name="lecturaDeEleventa">El piloto con eleventa: la confirmación dice qué pasa allá.</param>
/// <param name="elPosManda">El POS manda en el catálogo en esta sucursal: un cambio de departamento todavía baja a eleventa.</param>
public sealed class RegistroAgrupar(PosDbContext db, bool lecturaDeEleventa = false, bool elPosManda = false)
{
    /// <summary>La frase fija cuando cambia el departamento o la marca: es un cambio de precio en la caja y no puede pasar callado.</summary>
    public const string PromocionesNuevas =
        "Desde ahora le tocan las promociones de su departamento y su marca nuevos, y ya no las de antes: su precio en la caja puede cambiar.";

    private static readonly CultureInfo Mexico = CultureInfo.GetCultureInfo("es-MX");

    /// <summary>
    /// De lo que encontró la búsqueda de siempre, a dónde se puede mover la variante: los productos activos del mismo tipo (el mismo
    /// <see cref="TipoProducto"/>), sin el suyo. Cualquier variante de un producto lleva a él.
    /// </summary>
    public async Task<List<DestinoParaMoverDto>> DestinosAsync(Guid varianteId, IReadOnlyList<ResultadoBusquedaDto> encontrados, CancellationToken ct = default)
    {
        var origen = await db.Variantes.AsNoTracking().Where(v => v.Id == varianteId).Select(v => new { v.ProductoId, v.Producto!.Tipo }).FirstOrDefaultAsync(ct)
            ?? throw new InvalidOperationException("Ese producto ya no existe.");
        var ids = encontrados.Select(e => e.VarianteId).ToList();
        var de = await db.Variantes.AsNoTracking().Where(v => ids.Contains(v.Id))
            .Select(v => new { v.Id, v.ProductoId, v.Producto!.Tipo, v.Producto.Activo }).ToDictionaryAsync(v => v.Id, ct);
        return encontrados
            .Where(e => de.TryGetValue(e.VarianteId, out var x) && x.ProductoId != origen.ProductoId && x.Activo && x.Tipo == origen.Tipo)
            .Select(e => new DestinoParaMoverDto(e.VarianteId, de[e.VarianteId].ProductoId, e.Descripcion, e.Codigo, e.PrecioCentavos, e.Existencia))
            .ToList();
    }

    /// <summary>La confirmación: qué propone el POS, qué cambia y qué se lleva. No guarda nada.</summary>
    public async Task<VistaDeMoverDto> VistaAsync(SolicitudMoverVariante s, CancellationToken ct = default)
    {
        await RequerirAsync(s, ct);
        var (variante, origen, destino) = await CargarAsync(s, ct);
        var nombre = NombresConEleventa.DeAqui(origen.Nombre, variante.Descripcion);
        var propuesto = destino is null ? ProponerProducto(origen.Nombre, variante.Descripcion) : ProponerVariante(origen.Nombre, variante.Descripcion, destino.Nombre);
        var ids = new[] { origen.DepartamentoId, destino?.DepartamentoId ?? origen.DepartamentoId };
        var departamentos = await db.Departamentos.AsNoTracking().Where(d => ids.Contains(d.Id)).ToDictionaryAsync(d => d.Id, d => d.Nombre, ct);
        string Departamento(Guid id) => departamentos.GetValueOrDefault(id) ?? "Sin departamento";
        var toma = destino is null ? Copia(origen, Departamento) : Cambios(origen, destino, Departamento);
        var notas = new List<string> { await LoQueSeLlevaAsync(variante, destino is null ? origen : null, s.SucursalId, ct) };
        if (destino is not null)
        {
            if (Iguales(origen, destino) is { Length: > 0 } iguales)
                notas.Add(iguales);
            if (destino.Variantes.Count(v => v.Activa) == 1 && destino.Variantes.First(v => v.Activa).Descripcion.Trim().Length == 0)
                notas.Add($"«{destino.Nombre}» es de un solo tipo y el que ya está no tiene nombre: después de moverlo, ponle nombre en su ficha "
                    + "(«Colores, tamaños…»).");
        }
        var otras = origen.Variantes.Where(v => v.Id != variante.Id).ToList();
        notas.Add(otras.Count == 0
            ? $"«{origen.Nombre}» se queda sin variantes y se desactiva."
            : $"«{origen.Nombre}» se queda con {Lista(otras.Select(v => (v.Descripcion.Trim().Length > 0 ? $"«{v.Descripcion.Trim()}»" : "la que no tiene nombre")
                + (v.Activa ? "" : " (no se vende)")).ToList())}.");
        if (destino is not null && (destino.DepartamentoId != origen.DepartamentoId || destino.MarcaId != origen.MarcaId))
            notas.Add(PromocionesNuevas);
        if (await EnEleventaAsync(variante, ct) is var (enEleventa, alla) && enEleventa)
        {
            var sigue = alla is null ? "allá sigue con su nombre" : $"allá sigue siendo «{alla}»";
            notas.Add(destino is not null && elPosManda && destino.DepartamentoId != origen.DepartamentoId
                ? $"En eleventa no cambia el nombre: {sigue}. Su departamento nuevo sí baja a eleventa, como cualquier cambio de departamento, porque "
                    + "el POS manda en el catálogo."
                : $"En eleventa no cambia nada: {sigue}.");
        }
        return new VistaDeMoverDto(variante.Id, nombre, origen.Nombre, destino?.Nombre, propuesto, toma, notas);
    }

    /// <summary>Lo mueve (o lo separa) con el nombre escrito; vacío, con el que propone el POS. Todo en una sola vez.</summary>
    public async Task<VarianteMovidaDto> MoverAsync(SolicitudMoverVariante s, CancellationToken ct = default)
    {
        await RequerirAsync(s, ct);
        var (variante, origen, destino) = await CargarAsync(s, ct);
        var escrito = (s.Nombre ?? "").Trim();
        var nombreAntes = NombresConEleventa.DeAqui(origen.Nombre, variante.Descripcion);
        var otras = origen.Variantes.Where(v => v.Id != variante.Id).ToList();

        // Sin su nombre de eleventa guardado (antes de su primera lectura), el de ahora: así la lectura ve que aquí ya se llama distinto y
        // no lo regresa. También al que se queda solo en su producto (con una variante, la lectura lo seguiría).
        var deEleventa = await TrastiendaEnElPiloto.DeEleventaAsync(db, origen.Variantes.Select(v => v.Id), ct);
        foreach (var v in origen.Variantes.Where(v => deEleventa.Contains(v.Id) && string.IsNullOrWhiteSpace(v.NombreEnEleventa)))
            v.NombreEnEleventa = NombresConEleventa.DeAqui(origen.Nombre, v.Descripcion);

        var control = new ServicioControl(db);
        string aviso;
        Guid queda;
        if (destino is null)
        {
            var nombre = escrito.Length > 0 ? escrito : ProponerProducto(origen.Nombre, variante.Descripcion);
            if (nombre.Length == 0)
                throw new ArgumentException("Escribe el nombre del producto nuevo.");
            if (nombre.Length > LargoDelNombre)
                throw new ArgumentException($"El nombre va de hasta {LargoDelNombre} letras.");
            var nuevo = new Producto
            {
                Nombre = Texto.ConMayusculaInicial(nombre), MarcaId = origen.MarcaId, DepartamentoId = origen.DepartamentoId, Tipo = origen.Tipo,
                Impuesto = origen.Impuesto, ClaveSat = origen.ClaveSat, ClaveUnidadSat = origen.ClaveUnidadSat, PorCompletar = origen.PorCompletar,
            };
            db.Productos.Add(nuevo);
            // Con una sola variante, la descripción va vacía: el nombre es el del producto.
            (variante.ProductoId, variante.Descripcion) = (nuevo.Id, "");
            queda = nuevo.Id;
            aviso = $"«{nombreAntes}» se separó de «{origen.Nombre}»: ahora es «{nuevo.Nombre}».";
            control.Registrar(s.SucursalId, null, s.UsuarioId, AccionControlada.EditarCatalogo,
                $"Separó «{nombreAntes}» de «{origen.Nombre}»: ahora es el producto «{nuevo.Nombre}»");
        }
        else
        {
            var nombre = escrito.Length > 0 ? escrito : ProponerVariante(origen.Nombre, variante.Descripcion, destino.Nombre);
            if (nombre.Length == 0)
                throw new ArgumentException($"Escribe cómo se llamará en «{destino.Nombre}» (Azul, Carta…).");
            if (variante.Activa && destino.Variantes.FirstOrDefault(v => v.Activa && string.Equals(v.Descripcion.Trim(), nombre, StringComparison.CurrentCultureIgnoreCase))
                is { } igual)
                throw new ArgumentException($"«{destino.Nombre}» ya tiene «{igual.Descripcion.Trim()}»: escribe otro nombre.");
            (variante.ProductoId, variante.Descripcion) = (destino.Id, Texto.ConMayusculaInicial(nombre, variante.Descripcion));
            // La copia de las cajas, la búsqueda y el central: el de destino sube su versión también.
            db.Entry(destino).Property(p => p.Nombre).IsModified = true;
            queda = destino.Id;
            aviso = $"«{nombreAntes}» pasó a «{destino.Nombre}» como «{variante.Descripcion}».";
            if (destino.Variantes.Count(v => v.Activa) == 1 && destino.Variantes.First(v => v.Activa).Descripcion.Trim().Length == 0)
                aviso += " Ponle nombre al que ya estaba, en «Colores, tamaños…», y guarda.";
            control.Registrar(s.SucursalId, null, s.UsuarioId, AccionControlada.EditarCatalogo,
                $"Movió «{nombreAntes}» a «{destino.Nombre}», como «{variante.Descripcion}»");
        }
        if (otras.Count == 0)
        {
            origen.Activo = false;
            aviso += $" «{origen.Nombre}» se quedó sin variantes y se desactivó.";
            control.Registrar(s.SucursalId, null, s.UsuarioId, AccionControlada.EditarCatalogo, $"«{origen.Nombre}» se quedó sin variantes y se desactivó");
        }
        // El de origen también sube su versión, aunque ya estuviera desactivado: la copia de las cajas, la búsqueda y el central se enteran.
        db.Entry(origen).Property(p => p.Nombre).IsModified = true;
        await db.SaveChangesAsync(ct);
        return new VarianteMovidaDto(queda, aviso);
    }

    /// <summary>Lo más largo que acepta el nombre de un producto, como en la ficha.</summary>
    public const int LargoDelNombre = 150;

    /// <summary>
    /// Cómo se llamaría la variante en su nuevo producto: su descripción si ya la tiene («Raya»), o las palabras de su nombre que no
    /// están en el del destino («Cuaderno ejemplo 100 hojas blanco» en «Cuaderno ejemplo 100 hojas»: «Blanco»). Se puede cambiar.
    /// </summary>
    public static string ProponerVariante(string origen, string descripcion, string destino)
    {
        if (descripcion.Trim().Length > 0)
            return descripcion.Trim();
        var enElDestino = destino.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(Texto.Normalizar).ToHashSet(StringComparer.Ordinal);
        var quedan = origen.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Where(p => !enElDestino.Contains(Texto.Normalizar(p))).ToList();
        return quedan.Count == 0 ? "" : Texto.ConMayusculaInicial(string.Join(' ', quedan));
    }

    /// <summary>
    /// El nombre del producto nuevo al separar: el del producto con la descripción de la variante («Cuaderno ejemplo 100 hojas» y «Raya»:
    /// «Cuaderno ejemplo 100 hojas raya»). Se puede cambiar.
    /// </summary>
    public static string ProponerProducto(string origen, string descripcion)
    {
        var d = descripcion.Trim();
        // «Raya» va en minúscula dentro del nombre; «HB» o «A4» se quedan como están.
        if (d.Length > 1 && char.IsUpper(d[0]) && char.IsLower(d[1]))
            d = char.ToLower(d[0], Mexico) + d[1..];
        return d.Length == 0 ? origen.Trim() : $"{origen.Trim()} {d}";
    }

    private static bool LlevaInventario(TipoProducto tipo) => tipo == TipoProducto.Mercancia;

    /// <summary>«mercancía», «un servicio», «un kit», «un cobro de terceros»: para decir por qué no se mueve.</summary>
    public static string ElTipo(TipoProducto tipo) => tipo switch
    {
        TipoProducto.Servicio => "un servicio",
        TipoProducto.Kit => "un kit",
        TipoProducto.CobroTerceros => "un cobro de terceros",
        _ => "mercancía",
    };

    private async Task RequerirAsync(SolicitudMoverVariante s, CancellationToken ct)
    {
        if ((await new ServicioControl(db).EvaluarAsync(s.UsuarioId, s.SucursalId, AccionControlada.EditarCatalogo, ct: ct)).Nivel != NivelPermiso.Permitido)
            throw new PermisoRequerido(AccionControlada.EditarCatalogo, NivelPermiso.NoPermitido, "Agrupar y separar productos lo hacen el dueño y el encargado.");
    }

    /// <summary>La variante, su producto (con sus variantes) y el de destino (con las suyas), revisados; con seguimiento, para guardarlos.</summary>
    private async Task<(Variante Variante, Producto Origen, Producto? Destino)> CargarAsync(SolicitudMoverVariante s, CancellationToken ct)
    {
        var variante = await db.Variantes.SingleOrDefaultAsync(v => v.Id == s.VarianteId, ct)
            ?? throw new InvalidOperationException("Ese producto ya no existe.");
        if (variante.JuntadaEnId is not null)
            throw new InvalidOperationException("Se juntó con otro en la depuración: ya no se mueve.");
        var origen = await db.Productos.Include(p => p.Marca).Include(p => p.Variantes).SingleAsync(p => p.Id == variante.ProductoId, ct);
        if (s.ProductoDestinoId is not { } destinoId)
        {
            if (origen.Variantes.Count < 2)
                throw new InvalidOperationException("Solo se separa una variante de un producto con varias: este se renombra en su ficha.");
            return (variante, origen, null);
        }
        if (destinoId == origen.Id)
            throw new InvalidOperationException($"Ya es de «{origen.Nombre}»: elige otro producto.");
        var destino = await db.Productos.Include(p => p.Marca).Include(p => p.Variantes).SingleOrDefaultAsync(p => p.Id == destinoId, ct)
            ?? throw new InvalidOperationException("El producto al que se mueve ya no existe.");
        if (!destino.Activo)
            throw new InvalidOperationException($"«{destino.Nombre}» está desactivado: elige otro.");
        if (destino.Tipo != origen.Tipo)
            throw new InvalidOperationException(
                $"«{destino.Nombre}» es {ElTipo(destino.Tipo)} y este es {ElTipo(origen.Tipo)}: se mueve solo a un producto del mismo tipo.");
        return (variante, origen, destino);
    }

    /// <summary>Lo que toma del destino y cambia, con cómo está ahora y cómo queda.</summary>
    private static List<CambioAlMoverDto> Cambios(Producto origen, Producto destino, Func<Guid, string> departamento)
    {
        var cambios = new List<CambioAlMoverDto>();
        if (origen.MarcaId != destino.MarcaId)
            cambios.Add(new("Marca (sale en el nombre)", Marca(origen), Marca(destino)));
        if (origen.DepartamentoId != destino.DepartamentoId)
            cambios.Add(new("Departamento", departamento(origen.DepartamentoId), departamento(destino.DepartamentoId)));
        if (origen.Impuesto != destino.Impuesto)
            cambios.Add(new("Impuesto", Impuesto(origen.Impuesto), Impuesto(destino.Impuesto)));
        if (!string.Equals(origen.ClaveSat ?? "", destino.ClaveSat ?? "", StringComparison.Ordinal))
            cambios.Add(new("Clave SAT", ClaveSat(origen.ClaveSat), ClaveSat(destino.ClaveSat)));
        return cambios;
    }

    /// <summary>Al separar: lo que el producto nuevo copia del de origen.</summary>
    private static List<CambioAlMoverDto> Copia(Producto origen, Func<Guid, string> departamento) =>
    [
        new("Marca (sale en el nombre)", null, Marca(origen)),
        new("Departamento", null, departamento(origen.DepartamentoId)),
        new("Impuesto", null, Impuesto(origen.Impuesto)),
        new("Clave SAT", null, ClaveSat(origen.ClaveSat)),
    ];

    /// <summary>Lo que no cambia al moverlo, en un renglón («El IVA y la clave SAT son iguales: no cambian»); vacío si todo cambia.</summary>
    private static string Iguales(Producto origen, Producto destino)
    {
        var iguales = new List<string>();
        if (origen.MarcaId == destino.MarcaId)
            iguales.Add("la marca");
        if (origen.DepartamentoId == destino.DepartamentoId)
            iguales.Add("el departamento");
        if (origen.Impuesto == destino.Impuesto)
            iguales.Add("el impuesto");
        if (string.Equals(origen.ClaveSat ?? "", destino.ClaveSat ?? "", StringComparison.Ordinal))
            iguales.Add("la clave SAT");
        if (iguales.Count == 0)
            return "";
        var texto = Lista(iguales);
        return $"{char.ToUpper(texto[0], Mexico)}{texto[1..]} {(iguales.Count == 1 ? "es igual: no cambia" : "son iguales: no cambian")}.";
    }

    /// <summary>
    /// «Se lleva su precio ($35.00), sus códigos, su existencia (6) y sus presentaciones», y lo que cuelga de ella cuando lo tiene: su foto,
    /// su lugar en el exhibidor, sus temporadas y sus promociones. Al separar (con <paramref name="origen"/>), si lleva inventario, como el de
    /// origen.
    /// </summary>
    private async Task<string> LoQueSeLlevaAsync(Variante variante, Producto? origen, Guid sucursalId, CancellationToken ct)
    {
        var id = variante.Id;
        var menudeo = await db.Precios.AsNoTracking()
            .Where(p => p.VarianteId == id && p.PresentacionId == null && p.SucursalId == null && p.CantidadMinima == Cantidad.Unidades(1))
            .Select(p => (long?)p.PrecioCentavos).FirstOrDefaultAsync(ct);
        var existencia = await db.Existencias.AsNoTracking().Where(e => e.VarianteId == id && e.SucursalId == sucursalId)
            .Select(e => (Cantidad?)e.Cantidad).FirstOrDefaultAsync(ct);
        var lleva = new List<string>
        {
            menudeo is { } precio ? $"su precio ({AlertasTelegram.Dinero(precio)})" : "su precio",
            "sus códigos",
            existencia is { } hay ? $"su existencia ({hay.EnUnidades.ToString("#,##0.###", Mexico)})" : "su existencia",
            "sus presentaciones",
        };
        var cuelga = new List<string>();
        if (await db.FotosProducto.AsNoTracking().AnyAsync(f => f.VarianteId == id, ct))
            cuelga.Add("su foto");
        if (await db.ProductosExhibidos.AsNoTracking().AnyAsync(x => x.VarianteId == id, ct))
            cuelga.Add("su lugar en el exhibidor");
        if (await db.TemporadasDelAnioRenglones.AsNoTracking().AnyAsync(x => x.VarianteId == id, ct)
            || await db.ContadosDeTemporada.AsNoTracking().AnyAsync(x => x.VarianteId == id, ct))
            cuelga.Add("sus temporadas");
        if (await db.AlcancesPromocion.AsNoTracking().AnyAsync(x => x.VarianteId == id, ct))
            cuelga.Add("sus promociones");
        var texto = $"Se lleva {Lista(lleva)}";
        if (cuelga.Count > 0)
            texto += $", y también {Lista(cuelga)}";
        texto += ".";
        if (origen is not null)
            texto += LlevaInventario(origen.Tipo) ? " Lleva inventario, como el de origen." : " No lleva inventario, como el de origen.";
        return texto;
    }

    /// <summary>En el piloto, si ya está en eleventa y cómo se llama allá (vacío si la lectura todavía no lo trae).</summary>
    private async Task<(bool EnEleventa, string? Nombre)> EnEleventaAsync(Variante variante, CancellationToken ct)
    {
        if (!lecturaDeEleventa || (await TrastiendaEnElPiloto.DeEleventaAsync(db, [variante.Id], ct)).Count == 0)
            return (false, null);
        return (true, string.IsNullOrWhiteSpace(variante.NombreEnEleventa) ? null : variante.NombreEnEleventa.Trim());
    }

    private static string Marca(Producto p) => p.Marca?.Nombre ?? "Sin marca";

    private static string ClaveSat(string? clave) => string.IsNullOrWhiteSpace(clave) ? "Sin clave" : clave.Trim();

    private static string Impuesto(Impuesto impuesto) => impuesto switch
    {
        Nucleo.Catalogo.Impuesto.Iva0 => "IVA 0 %",
        Nucleo.Catalogo.Impuesto.Exento => "Exento",
        _ => "IVA 16 %",
    };

    /// <summary>«a», «a y b», «a, b y c».</summary>
    private static string Lista(IReadOnlyList<string> cosas) => cosas.Count switch
    {
        0 => "",
        1 => cosas[0],
        _ => $"{string.Join(", ", cosas.Take(cosas.Count - 1))} y {cosas[^1]}",
    };
}
