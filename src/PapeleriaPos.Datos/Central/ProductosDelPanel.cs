using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Inventario;

namespace PapeleriaPos.Datos.Central;

/// <summary>
/// Consulta de solo lectura del catálogo, existencias y últimos movimientos para el panel del central
/// (docs/propuestas/central-panel.md, §1, §2, §5 y §6, paso P5).
/// <para>
/// Reutiliza <see cref="RegistroCatalogo"/> sin modificarlo, abre la réplica únicamente por <see cref="LecturaDeReplicas"/>
/// con un <see cref="PaseDelPanel"/>, acota los resultados (50 en 50) y nunca escribe en el registro lo que se buscó.
/// Los costos, proveedores y margen se omiten por completo cuando <see cref="PaseDelPanel.VerCostosYGanancia"/> es falso.
/// </para>
/// </summary>
public sealed class ProductosDelPanel
{
    /// <summary>Resultados por página en la búsqueda del panel (listas de 50 en 50).</summary>
    public const int TamanoPagina = LecturaDeReplicas.TamanoPagina;

    /// <summary>Tope máximo de resultados alcanzables en una búsqueda.</summary>
    public const int TopeTotalResultados = 500;

    /// <summary>Cantidad de movimientos recientes mostrados por omisión en la ficha.</summary>
    public const int MaximoMovimientos = 20;

    private readonly LecturaDeReplicas _lectura;
    private readonly ILogger<ProductosDelPanel> _registro;

    public ProductosDelPanel(LecturaDeReplicas lectura, ILogger<ProductosDelPanel>? registro = null)
    {
        ArgumentNullException.ThrowIfNull(lectura);
        _lectura = lectura;
        _registro = registro ?? NullLogger<ProductosDelPanel>.Instance;
    }

    /// <summary>
    /// Busca productos activos por nombre, marca o código en la réplica de la sucursal del <paramref name="pase"/>.
    /// Devuelve <c>null</c> si la réplica aún no existe. Nunca registra el texto buscado.
    /// </summary>
    public async Task<ResultadoBusquedaProductosPanel?> BuscarAsync(
        PaseDelPanel pase,
        string? texto,
        int pagina = 1,
        int porPagina = TamanoPagina,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(pase);

        var limpia = (texto ?? "").Trim();
        var paginaSegura = Math.Max(1, pagina);
        var tamanoSeguro = Math.Clamp(porPagina, 1, TamanoPagina);
        var maxPaginas = Math.Max(1, (int)Math.Ceiling((double)TopeTotalResultados / tamanoSeguro));
        if (paginaSegura > maxPaginas)
            paginaSegura = maxPaginas;

        var saltar = (paginaSegura - 1) * tamanoSeguro;
        var topeLectura = Math.Min(saltar + tamanoSeguro + 1, TopeTotalResultados + 1);

        var resultado = await _lectura.LeerAsync(pase, async (db, topeCt) =>
        {
            var registro = new RegistroCatalogo(db);
            var encontrados = await registro.BuscarAsync(
                pase.SucursalId,
                limpia.Length == 0 ? null : limpia,
                departamentoId: null,
                soloPorCompletar: false,
                conInactivos: false,
                maximo: topeLectura,
                topeCt);

            var hayMas = encontrados.Count > saltar + tamanoSeguro;
            var visibles = encontrados
                .Skip(saltar)
                .Take(tamanoSeguro)
                .ToList();

            var truncado = hayMas && saltar + tamanoSeguro >= TopeTotalResultados;
            return new ResultadoBusquedaProductosPanel(limpia, paginaSegura, tamanoSeguro, hayMas, truncado, visibles);
        }, ct);

        if (resultado is not null)
            _registro.LogDebug("Búsqueda de productos en panel para sucursal {Sucursal}: página {Pagina}, {Cantidad} resultados.",
                pase.SucursalId, resultado.Pagina, resultado.Productos.Count);

        return resultado;
    }

    /// <summary>
    /// Obtiene la ficha completa de un producto en la sucursal del <paramref name="pase"/> con la existencia y los últimos
    /// movimientos de cada variante. Devuelve <c>null</c> si la réplica o el producto no existen.
    /// Solo incluye costos, proveedores y margen si <see cref="PaseDelPanel.VerCostosYGanancia"/> es verdadero.
    /// </summary>
    public async Task<FichaProductoPanel?> FichaAsync(
        PaseDelPanel pase,
        Guid productoId,
        int maximoMovimientos = MaximoMovimientos,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(pase);
        if (productoId == Guid.Empty)
            return null;

        var limiteMovimientos = Math.Clamp(maximoMovimientos, 1, 50);
        var conCostos = pase.VerCostosYGanancia;

        return await _lectura.LeerAsync(pase, async (db, topeCt) =>
        {
            var registro = new RegistroCatalogo(db);
            var ficha = await registro.FichaAsync(productoId, pase.SucursalId, conCostos, topeCt);
            if (ficha is null)
                return null!;

            var departamento = await db.Departamentos.AsNoTracking()
                .Where(d => d.Id == ficha.DepartamentoId)
                .Select(d => d.Nombre)
                .SingleOrDefaultAsync(topeCt) ?? "";

            var variantes = new List<VarianteProductoPanel>(ficha.Variantes.Count);
            foreach (var v in ficha.Variantes)
            {
                var movimientos = v.Id is { } vid
                    ? await registro.UltimosMovimientosAsync(vid, pase.SucursalId, limiteMovimientos, topeCt)
                    : [];

                long? menudeo = v.Precios
                    .Where(p => p.Presentacion is null)
                    .OrderBy(p => p.CantidadMinimaMilesimas)
                    .Select(p => (long?)p.PrecioCentavos)
                    .FirstOrDefault();

                decimal? costoPromedio = conCostos ? v.CostoPromedioCentavos : null;
                long? ultimoCosto = conCostos ? v.CostoCentavos : null;
                IReadOnlyList<ProveedorFichaDto> proveedores = conCostos && v.Proveedores is not null
                    ? v.Proveedores
                    : [];

                int? margenCentesimas = null;
                if (conCostos && menudeo is > 0)
                {
                    decimal? costoParaMargen = costoPromedio is > 0
                        ? costoPromedio
                        : ultimoCosto is > 0 ? ultimoCosto : null;
                    if (costoParaMargen is { } costo)
                        margenCentesimas = Margen.Calcular(menudeo.Value, costo);
                }

                variantes.Add(new VarianteProductoPanel(
                    v.Id ?? Guid.Empty,
                    v.Descripcion,
                    v.Unidad,
                    v.Activa,
                    v.Existencia,
                    v.Presentaciones,
                    v.Precios,
                    movimientos,
                    costoPromedio,
                    ultimoCosto,
                    margenCentesimas,
                    proveedores));
            }

            return new FichaProductoPanel(
                ficha.Id ?? productoId,
                ficha.Nombre,
                departamento,
                ficha.Marca,
                ficha.Tipo,
                ficha.Impuesto,
                ficha.ClaveSat,
                ficha.Activo,
                ficha.PorCompletar,
                conCostos,
                variantes);
        }, ct);
    }
}

/// <summary>Resultado paginado de una búsqueda de productos en el panel.</summary>
public sealed record ResultadoBusquedaProductosPanel(
    string Consulta,
    int Pagina,
    int PorPagina,
    bool HayMas,
    bool Truncado,
    IReadOnlyList<ProductoCatalogoDto> Productos);

/// <summary>Ficha de solo consulta de un producto en el panel.</summary>
public sealed record FichaProductoPanel(
    Guid ProductoId,
    string Nombre,
    string Departamento,
    string? Marca,
    TipoProducto Tipo,
    Impuesto Impuesto,
    string? ClaveSat,
    bool Activo,
    bool PorCompletar,
    bool ConCostos,
    IReadOnlyList<VarianteProductoPanel> Variantes);

/// <summary>
/// Variante de solo consulta para la ficha del panel. Cuando <see cref="FichaProductoPanel.ConCostos"/> es falso,
/// <see cref="CostoPromedioCentavos"/>, <see cref="UltimoCostoCentavos"/> y <see cref="MargenCentesimas"/> siempre son <c>null</c>
/// y <see cref="Proveedores"/> está vacío.
/// </summary>
public sealed record VarianteProductoPanel(
    Guid VarianteId,
    string Descripcion,
    UnidadBase Unidad,
    bool Activa,
    decimal? Existencia,
    IReadOnlyList<PresentacionFichaDto> Presentaciones,
    IReadOnlyList<PrecioFichaDto> Precios,
    IReadOnlyList<MovimientoProductoDto> Movimientos,
    decimal? CostoPromedioCentavos,
    long? UltimoCostoCentavos,
    int? MargenCentesimas,
    IReadOnlyList<ProveedorFichaDto> Proveedores);
