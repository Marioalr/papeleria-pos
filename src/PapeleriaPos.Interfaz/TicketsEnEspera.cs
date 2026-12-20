using PapeleriaPos.Impresiones;
using PapeleriaPos.Impresiones.Contratos;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Ventas;

namespace PapeleriaPos.Interfaz;

/// <summary>
/// Un ticket en espera como se guarda en la base local de la caja: las mismas líneas que se mandan al cobrar
/// (<see cref="ArmadoSolicitud"/>), los productos como estaban al agregarlos, las impresiones y el cliente. Con el mismo
/// Id de la venta: si se mandó a fiar y no llegó la respuesta, se cobra como la misma venta.
/// </summary>
/// <param name="Nota">La nota del ticket (F4 al cobrar), si ya se escribió.</param>
/// <param name="ImpresionesControlPrint">Las tarjetas de Control Print que lleva (2026-10-25); al cobrar se vuelven a revisar allá.</param>
/// <param name="MandadoPor">El celular que lo mandó («Celular de Luis»), si llegó de uno (la preventa): sale en su ficha.</param>
/// <param name="Nombre">
/// El nombre que se le puso al ponerlo en espera (F6, 2026-11-22: «Señora del uniforme»), hasta <see cref="TicketsEnEspera.MaximoNombre"/>
/// caracteres. Va en el mismo JSON de la espera (la clave «espera» de Ajustes, en la base local): sin migración; lo guardado antes vuelve sin
/// nombre y una caja de antes lo ignora.
/// </param>
public sealed record TicketGuardado(
    Guid VentaId, DateTime CreadaUtc, List<LineaSolicitada> Lineas, List<ProductoVentaDto> Productos, List<ImpresionPorCobrarDto> Impresiones,
    ClienteRegistradoDto? Cliente, CreditoClienteDto? Cuenta, bool MayoreoDeCliente, Guid? AutorizacionDescuentoId, Guid? AutorizacionBajoCostoId,
    bool FiadoSinConfirmar, string? Nota = null, List<TrabajoControlPrintDto>? ImpresionesControlPrint = null, string? MandadoPor = null,
    string? Nombre = null);

/// <summary>
/// Los tickets en espera sobreviven a un apagón o a un reinicio de la caja (docs/propuesta-interfaz.md, «Tickets en
/// espera»): se guardan cada vez que cambian y se vuelven a armar al entrar a la venta.
/// </summary>
public static class TicketsEnEspera
{
    public static TicketGuardado Guardar(Venta venta, IReadOnlyDictionary<Guid, ProductoVentaDto> productos, IReadOnlyList<ImpresionPorCobrarDto> impresiones,
        ClienteRegistradoDto? cliente, CreditoClienteDto? cuenta, bool fiadoSinConfirmar, IReadOnlyList<TrabajoControlPrintDto>? controlPrint = null,
        string? mandadoPor = null, string? nombre = null) =>
        new(venta.Id, venta.CreadaUtc, ArmadoSolicitud.Lineas(venta, conDescuentoEnPausa: true),
            venta.Lineas.Where(l => !l.EsDeImpresiones).Select(l => l.VarianteId).OfType<Guid>().Distinct().Select(productos.GetValueOrDefault)
                .OfType<ProductoVentaDto>().ToList(),
            [.. impresiones], cliente, cuenta, venta.MayoreoDeCliente, venta.AutorizacionDescuentoId, venta.AutorizacionBajoCostoId, fiadoSinConfirmar,
            venta.Nota, controlPrint is { Count: > 0 } ? [.. controlPrint] : null, mandadoPor, NombreRecortado(nombre));

    /// <summary>Lo más que lleva el nombre de un ticket en espera (F6): lo que cabe en el renglón del menú de F5.</summary>
    public const int MaximoNombre = 15;

    /// <summary>
    /// El nombre como se guarda: sin espacios de más y a lo más <see cref="MaximoNombre"/> caracteres (sin partir una letra compuesta);
    /// vacío es sin nombre (null), como antes de F6 con nombre.
    /// </summary>
    public static string? NombreRecortado(string? nombre)
    {
        var limpio = string.Join(' ', (nombre ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (limpio.Length == 0)
            return null;
        var letras = new System.Globalization.StringInfo(limpio);
        return letras.LengthInTextElements <= MaximoNombre ? limpio : letras.SubstringByTextElements(0, MaximoNombre).TrimEnd();
    }

    /// <summary>
    /// Cuántos productos distintos lleva (el menú de F5): un producto en dos presentaciones es uno; cada artículo común y cada línea de
    /// impresiones, uno.
    /// </summary>
    public static int ProductosDistintos(Venta venta) =>
        venta.Lineas.Select(l => l.VarianteId is { } id ? id.ToString() : $"{(l.EsImpresiones ? "impresiones" : "comun")}:{l.Descripcion}").Distinct().Count();

    /// <summary>
    /// Un ticket que mandó un celular, como si se hubiera guardado en esta caja: sus líneas sin precio y los productos como los dio
    /// el servicio; al armarlo, la caja pone los precios (<see cref="Rearmar"/>). Con el Id que le puso el celular: llegar dos
    /// veces no lo duplica.
    /// </summary>
    public static TicketGuardado DelCelular(TicketRecibidoDto t) =>
        new(t.Id, t.MandadoUtc, [.. t.Lineas], [.. t.Productos], [], null, null, false, null, null, false, MandadoPor: t.De);

    /// <summary>
    /// Vuelve a armar la venta sobre <paramref name="venta"/> (vacía, con la caja, el turno y el cajero de ahora), con los
    /// mismos pasos que la caja y los precios de cuando se agregó cada producto. Lo que ya no se puede armar se deja fuera
    /// y se cuenta. Los servicios registrados van en su línea con el producto de <paramref name="productoDeUnServicio"/> (2026-12-02): el de la
    /// copia del catálogo de ahora; si ya no está, en «Impresiones».
    /// </summary>
    public static int Rearmar(TicketGuardado t, Venta venta, Func<string, ProductoDelServicio?>? productoDeUnServicio = null)
    {
        venta.Id = t.VentaId;
        venta.CreadaUtc = t.CreadaUtc;
        // El cliente va antes que las líneas: con mayoreo siempre, sus precios son otros.
        venta.ClienteId = t.Cliente?.Id;
        venta.MayoreoDeCliente = t.Cliente is not null && t.MayoreoDeCliente;
        var productos = t.Productos.ToDictionary(p => p.VarianteId);
        var perdidas = 0;
        foreach (var l in t.Lineas)
        {
            try
            {
                var cantidad = new Cantidad(l.CantidadMilesimas);
                if (l.VarianteId is not { } varianteId)
                {
                    var comun = venta.AgregarArticuloComun(l.Descripcion ?? "", l.PrecioCentavos ?? 0, cantidad);
                    venta.AplicarDescuentoSolicitado(comun, l.DescuentoCentesimas, l.DescuentoCentavos, l.MotivoDescuento);
                    continue;
                }
                if (productos.GetValueOrDefault(varianteId) is not { } producto)
                {
                    perdidas++;
                    continue;
                }
                var agregada = venta.AgregarProducto(producto.ParaVenta(), producto.PresentacionModelo(l.PresentacionId), cantidad, producto.PreciosModelo());
                // Solo lo cambiado con Ctrl+E se guarda con su precio: vuelve cambiado aunque sea el de la lista, sin promoción.
                if (l.PrecioCentavos is { } precio)
                    venta.CambiarPrecio(agregada, precio, l.AutorizacionId);
                venta.AplicarDescuentoSolicitado(agregada, l.DescuentoCentesimas, l.DescuentoCentavos, l.MotivoDescuento);
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            {
                perdidas++;
            }
        }
        ImpresionesDelTicket.Fijar(venta, t.Impresiones, t.ImpresionesControlPrint ?? [], productoDeUnServicio);
        venta.AutorizacionDescuentoId = t.AutorizacionDescuentoId;
        venta.AutorizacionBajoCostoId = t.AutorizacionBajoCostoId;
        venta.PonerNota(NotaDelTicket.Recortada(t.Nota));
        return perdidas;
    }
}

/// <summary>
/// La línea «Impresiones» del ticket como la arma la caja: las del módulo y las tarjetas de Control Print (2026-10-25), juntas. El
/// costo no viaja a la caja: el servicio pone el de cada trabajo al cobrar (y en el piloto, la línea como IMP).
/// </summary>
public static class ImpresionesDelTicket
{
    /// <summary>
    /// Las dos líneas de impresiones del ticket (2026-10-29): las impresiones y, aparte, las copias del panel de la impresora (las
    /// registradas en F2 y las de Control Print de ese tipo), como las arma el servicio al cobrar. Regresa la primera que quedó.
    /// </summary>
    /// <param name="productoDeUnServicio">
    /// El producto de un servicio registrado (RECIBO) por su código, de la copia del catálogo (2026-12-02): sus impresiones van en su propia línea,
    /// como las pondrá el servicio al cobrar (<see cref="ServiciosConSuProducto"/>). Si no está aquí, se ven en «Impresiones»: el servicio decide
    /// al cobrar, con el mismo total. Sin él, todo en «Impresiones».
    /// </param>
    public static VentaLinea? Fijar(Venta venta, IReadOnlyCollection<ImpresionPorCobrarDto> delModulo, IReadOnlyCollection<TrabajoControlPrintDto> deControlPrint,
        Func<string, ProductoDelServicio?>? productoDeUnServicio = null)
    {
        var reparto = ServiciosConSuProducto.Repartir(
            delModulo.Select(i => new TrabajoParaRepartir(i.Id, i.Tipo == TipoTrabajoImpresion.Copia, i.PrecioCentavos, 0, i.Servicio?.Id, i.Servicio?.Clave)),
            productoDeUnServicio ?? (_ => null));
        var enImpresiones = reparto.EnImpresiones.ToHashSet();
        delModulo = [.. delModulo.Where(i => enImpresiones.Contains(i.Id))];
        var servicios = venta.FijarServiciosDeImpresiones(reparto.Servicios);
        VentaLinea? primera = null;
        foreach (var copias in new[] { false, true })
        {
            var (modulo, controlPrint) = DeLaLinea(delModulo, deControlPrint, copias);
            var linea = venta.FijarImpresiones(modulo.Sum(i => i.PrecioCentavos) + controlPrint.Sum(t => t.PrecioCentavos), 0,
                LineaDeImpresiones.Descripcion(controlPrint.Select(t => t.Id), modulo.Select(i => i.Pc), copias), copias: copias);
            primera ??= linea;
        }
        return primera ?? servicios.FirstOrDefault();
    }

    /// <summary>
    /// El producto de un servicio registrado como lo da la copia del catálogo (2026-12-02): con su nombre, su precio de lista de una pieza en la
    /// sucursal y si lleva inventario; vacío si no está o no tiene precio.
    /// </summary>
    public static ProductoDelServicio? ProductoDelServicio(ProductoVentaDto? producto, Guid sucursalId)
    {
        if (producto is null)
            return null;
        var presentacion = producto.PresentacionModelo();
        return CalculoPrecio.Calcular(producto.PreciosModelo(), sucursalId, presentacion, Cantidad.Piezas(1)) is { } precio
            ? new ProductoDelServicio(producto.Descripcion,
                new ImpresionesComoProducto(producto.VarianteId, presentacion.Id, producto.Unidad, precio.PrecioPorPresentacion(presentacion), producto.Impuesto),
                producto.LlevaInventario)
            : null;
    }

    /// <summary>Lo de una de las dos líneas: las copias del panel o lo demás.</summary>
    public static (List<ImpresionPorCobrarDto> DelModulo, List<TrabajoControlPrintDto> DeControlPrint) DeLaLinea(
        IEnumerable<ImpresionPorCobrarDto> delModulo, IEnumerable<TrabajoControlPrintDto> deControlPrint, bool copias) =>
        (delModulo.Where(i => (i.Tipo == TipoTrabajoImpresion.Copia) == copias).ToList(), deControlPrint.Where(t => t.CopiasEnImpresora == copias).ToList());

    /// <summary>
    /// Lo que dice el renglón: con los números de Control Print, la línea; si no, «Impresiones (3)» o «Copias (2)», como siempre. Sin las de los
    /// servicios de <paramref name="conSuLinea"/>, que van en la suya (2026-12-02).
    /// </summary>
    public static string Renglon(VentaLinea linea, IReadOnlyCollection<ImpresionPorCobrarDto> delModulo, IReadOnlyCollection<TrabajoControlPrintDto> deControlPrint,
        IReadOnlyCollection<string>? conSuLinea = null)
    {
        var (modulo, controlPrint) = DeLaLinea(delModulo.Where(i => i.Servicio?.Clave is not { } clave || conSuLinea?.Contains(clave) != true
            || i.Tipo == TipoTrabajoImpresion.Copia), deControlPrint, linea.EsCopias);
        return linea.Descripcion is LineaDeImpresiones.Nombre or LineaDeImpresiones.NombreCopias
            ? $"{linea.Descripcion} ({modulo.Count + controlPrint.Count})"
            : linea.Descripcion;
    }

    /// <summary>
    /// Nombres cortos de los trabajos dentro de «Impresiones (N)» o «Copias (N)», para que el cajero sepa cuáles están en el ticket (A2-06).
    /// </summary>
    public static string? NombresCortos(VentaLinea linea, IReadOnlyCollection<ImpresionPorCobrarDto> delModulo,
        IReadOnlyCollection<TrabajoControlPrintDto> deControlPrint, IReadOnlyCollection<string>? conSuLinea = null)
    {
        if (linea.Descripcion is not (LineaDeImpresiones.Nombre or LineaDeImpresiones.NombreCopias))
            return null;
        var (modulo, controlPrint) = DeLaLinea(delModulo.Where(i => i.Servicio?.Clave is not { } clave || conSuLinea?.Contains(clave) != true
            || i.Tipo == TipoTrabajoImpresion.Copia), deControlPrint, linea.EsCopias);
        var nombres = modulo.Select(i => Corto(i.Documento))
            .Concat(controlPrint.Select(t => Corto(t.Titulo)))
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .ToList();
        if (nombres.Count == 0)
            return null;
        const int maxMostrados = 3;
        return nombres.Count <= maxMostrados
            ? string.Join(", ", nombres)
            : $"{string.Join(", ", nombres.Take(maxMostrados))} y {nombres.Count - maxMostrados} más";
    }

    private static string Corto(string? documento)
    {
        if (string.IsNullOrWhiteSpace(documento))
            return "";
        var limpio = Path.GetFileNameWithoutExtension(documento.Trim().Replace('\\', '/'));
        if (string.IsNullOrWhiteSpace(limpio))
            limpio = documento.Trim();
        const int maxLargo = 22;
        return limpio.Length <= maxLargo ? limpio : limpio[..(maxLargo - 1)].TrimEnd() + "…";
    }
}
