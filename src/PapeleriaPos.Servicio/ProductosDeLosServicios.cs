using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Datos;
using PapeleriaPos.Eleventa;
using PapeleriaPos.Impresiones;
using PapeleriaPos.Impresiones.Servicio;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Ventas;

namespace PapeleriaPos.Servicio;

/// <summary>
/// El producto de un servicio registrado (CURP, RECIBO, ACTA; el dueño, 2026-12-02): el del catálogo de la sucursal con ese código, activo y con
/// precio de una pieza. En el piloto (<see cref="OpcionesEleventa.Escribir"/>), además ligado a su producto de eleventa (el mapeo de la
/// importación o el que le dio el alta del POS): sin él, a eleventa iría como artículo común (decidido sin el dueño, por revisar). Si no está, el
/// servicio se cobra en «Impresiones», como antes. Lo usan el cobro (<see cref="ApiCaja.FijarImpresionesAsync"/>), las opciones del cuadro
/// del servicio y las tarjetas de F2.
/// </summary>
public sealed class ProductosDeLosServicios(CatalogoEnMemoria catalogo, OpcionesEleventa opciones) : IProductosDeLosServicios
{
    public async Task<bool> EstaAsync(PosDbContext db, Guid sucursalId, string codigo, CancellationToken ct = default) =>
        await ProductoAsync(db, catalogo, opciones, sucursalId, codigo, ct) is not null;

    public static async Task<ProductoDelServicio?> ProductoAsync(PosDbContext db, CatalogoEnMemoria catalogo, OpcionesEleventa opciones, Guid sucursalId,
        string codigo, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(codigo) || await catalogo.PorCodigoAsync(db, codigo.Trim(), sucursalId, ct) is not { } producto)
            return null;
        var presentacion = producto.PresentacionModelo();
        if (CalculoPrecio.Calcular(producto.PreciosModelo(), sucursalId, presentacion, Cantidad.Piezas(1)) is not { } precio)
            return null;
        if (opciones.Escribir && !await db.MapeosImportacion.AsNoTracking().AnyAsync(m => m.Origen == SincronizacionEleventa.Origen
                && m.Entidad == nameof(Variante) && m.IdNuevo == producto.VarianteId, ct))
            return null;
        return new ProductoDelServicio(producto.Descripcion,
            new ImpresionesComoProducto(producto.VarianteId, presentacion.Id, producto.Unidad, precio.PrecioPorPresentacion(presentacion), producto.Impuesto),
            producto.LlevaInventario);
    }
}
