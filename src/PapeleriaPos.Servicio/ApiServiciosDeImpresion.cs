using PapeleriaPos.Datos;
using PapeleriaPos.Impresiones;
using PapeleriaPos.Impresiones.Contratos;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Catalogo;

namespace PapeleriaPos.Servicio;

/// <summary>
/// Los servicios para marcar una impresión en F2 (2026-11-28; docs/propuestas/servicios-en-las-impresiones.md): los que se reconocen por el
/// nombre, con el precio de su producto si está en el catálogo (CURP, RECIBO, ACTA, como en eleventa), y «otro servicio» al final, sin precio.
/// El precio solo llena «¿Cuánto se cobró?»: lo que se cobra lo escribe el cajero. Aquí y no en el módulo porque el catálogo es del POS.
/// </summary>
public static class ApiServiciosDeImpresion
{
    public static void MapearApiServiciosDeImpresion(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api").ConErrores().SoloSuCaja();
        api.MapGet("/sucursales/{sucursalId:guid}/impresiones/servicios", async (Guid sucursalId, PosDbContext db, CatalogoEnMemoria catalogo,
            OpcionesEleventa eleventa) =>
        {
            var opciones = new List<OpcionServicioDto>();
            foreach (var s in ServiciosReconocidos.Todos)
            {
                // Con su producto, se cobra en su propia línea (2026-12-02); si no está (o en el piloto no está ligado a eleventa), en «Impresiones».
                var conProducto = s.CodigoProducto is { } codigo && await ProductosDeLosServicios.ProductoAsync(db, catalogo, eleventa, sucursalId, codigo) is not null;
                opciones.Add(new(s.Clave, s.Nombre, s.CodigoProducto is { } c ? await PrecioAsync(db, catalogo, sucursalId, c) : null, s.CodigoProducto,
                    s.CodigoProducto is not null && !conProducto));
            }
            opciones.Add(new(ServiciosReconocidos.Otro.Clave, ServiciosReconocidos.Otro.Nombre, null));
            return opciones;
        });
    }

    /// <summary>El precio de una pieza del producto con ese código en la sucursal; vacío si no está.</summary>
    private static async Task<long?> PrecioAsync(PosDbContext db, CatalogoEnMemoria catalogo, Guid sucursalId, string codigo)
    {
        if (await catalogo.PorCodigoAsync(db, codigo, sucursalId) is not { } producto)
            return null;
        var presentacion = producto.PresentacionModelo();
        return CalculoPrecio.Calcular(producto.PreciosModelo(), sucursalId, presentacion, Cantidad.Piezas(1)) is { } precio
            ? precio.PrecioPorPresentacion(presentacion)
            : null;
    }
}
