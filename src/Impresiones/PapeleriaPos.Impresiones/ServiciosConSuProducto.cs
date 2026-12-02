using PapeleriaPos.Nucleo.Ventas;

namespace PapeleriaPos.Impresiones;

/// <summary>Un trabajo del ticket, para repartirlo entre «Impresiones» y los servicios registrados (<see cref="ServiciosConSuProducto"/>).</summary>
/// <param name="EsCopia">Del panel de la impresora: va en «Copias» (no se marca como servicio).</param>
/// <param name="PrecioCentavos">Lo que se cobra por él; con servicio, ya su parte de lo cobrado.</param>
/// <param name="CostoCentavos">Lo que costaba imprimirlo (en la caja, cero: el costo no viaja a ella).</param>
/// <param name="ServicioId">El servicio que tiene marcado, si tiene.</param>
/// <param name="Clave">La clave de ese servicio («recibo-cfe»).</param>
public sealed record TrabajoParaRepartir(Guid Id, bool EsCopia, long PrecioCentavos, long CostoCentavos, Guid? ServicioId, string? Clave);

/// <summary>El producto de un servicio registrado como está en el catálogo (CURP, RECIBO, ACTA): su nombre, su precio de lista y si lleva inventario.</summary>
public sealed record ProductoDelServicio(string Descripcion, ImpresionesComoProducto Producto, bool LlevaInventario);

/// <summary>Cómo se reparten los trabajos de un ticket: los que van en «Impresiones»/«Copias» y una línea por cada servicio registrado.</summary>
/// <param name="EnImpresiones">Los que van en «Impresiones» o «Copias», como siempre.</param>
/// <param name="Servicios">Una por clave, con su producto.</param>
/// <param name="TrabajosDe">Los trabajos de cada servicio de <paramref name="Servicios"/>, por clave.</param>
public sealed record RepartoDeServicios(IReadOnlyList<Guid> EnImpresiones, IReadOnlyList<ServicioEnLaVenta> Servicios,
    IReadOnlyDictionary<string, IReadOnlyList<Guid>> TrabajosDe);

/// <summary>
/// Los servicios registrados, con su producto (el dueño, 2026-12-02; docs/propuestas/servicios-en-las-impresiones.md): una impresión marcada como
/// CURP, recibo o acta se cobra con el producto de su servicio (<see cref="ServicioReconocido.CodigoProducto"/>), en su propia línea, como se
/// cobraba en eleventa; lo demás (la constancia, la cita, «otro servicio», o si su producto no está) sigue en «Impresiones». Es la misma función en
/// el servicio (al cobrar, que decide) y en la caja (lo que se ve en el ticket): el total no cambia, solo cómo se reparte en líneas.
/// </summary>
public static class ServiciosConSuProducto
{
    /// <summary>El código del producto con que se cobra el servicio de esa clave; vacío si no tiene (la constancia, «otro»).</summary>
    public static string? Codigo(string? clave) => ServiciosReconocidos.PorClave(clave)?.CodigoProducto;

    /// <summary>Los códigos de producto que hacen falta para repartir esos trabajos (para buscarlos antes en el catálogo).</summary>
    public static IReadOnlyList<string> CodigosDe(IEnumerable<TrabajoParaRepartir> trabajos) =>
        [.. trabajos.Where(t => !t.EsCopia && t.ServicioId is not null).Select(t => Codigo(t.Clave)).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase)];

    /// <summary>
    /// Reparte los trabajos: los de un servicio registrado cuyo producto da <paramref name="productoDe"/> (por su código) van a la línea de ese
    /// servicio (cantidad = cuántos servicios, importe = la suma de lo que lleva cada trabajo, costo = la suma de su costo); los demás, a
    /// «Impresiones» o «Copias». Las líneas de los servicios van en el orden en que aparece su primer trabajo.
    /// </summary>
    public static RepartoDeServicios Repartir(IEnumerable<TrabajoParaRepartir> trabajos, Func<string, ProductoDelServicio?> productoDe)
    {
        var enImpresiones = new List<Guid>();
        var porClave = new Dictionary<string, (ProductoDelServicio Producto, List<TrabajoParaRepartir> Trabajos)>(StringComparer.Ordinal);
        var orden = new List<string>();
        foreach (var t in trabajos)
        {
            if (t.EsCopia || t.ServicioId is null || t.Clave is not { } clave || Codigo(clave) is not { } codigo)
            {
                enImpresiones.Add(t.Id);
                continue;
            }
            if (!porClave.TryGetValue(clave, out var grupo))
            {
                if (productoDe(codigo) is not { } producto)
                {
                    enImpresiones.Add(t.Id);
                    continue;
                }
                porClave[clave] = grupo = (producto, []);
                orden.Add(clave);
            }
            grupo.Trabajos.Add(t);
        }
        var servicios = orden.Select(clave =>
            {
                var (producto, suyos) = porClave[clave];
                return new ServicioEnLaVenta(clave, producto.Descripcion, producto.Producto, producto.LlevaInventario,
                    suyos.Select(t => t.ServicioId).Distinct().Count(), suyos.Sum(t => t.PrecioCentavos), suyos.Sum(t => t.CostoCentavos));
            })
            .ToList();
        return new RepartoDeServicios(enImpresiones, servicios,
            orden.ToDictionary(c => c, c => (IReadOnlyList<Guid>)[.. porClave[c].Trabajos.Select(t => t.Id)], StringComparer.Ordinal));
    }
}
