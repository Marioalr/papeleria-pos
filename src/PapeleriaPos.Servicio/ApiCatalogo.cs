using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Datos;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Control;
using PapeleriaPos.Servicio.Excel;

namespace PapeleriaPos.Servicio;

/// <summary>
/// F3 Productos (fase 2, entrega 1): buscar, la ficha, guardar, el código interno y el alta rápida desde la caja; sus
/// departamentos; cambiar precios de varios a la vez; y exportar e importar los productos en Excel.
/// </summary>
public static class ApiCatalogo
{
    /// <summary>Lo más que ocupa la solicitud de importar: el Excel más grande que se acepta, en base64, y lo demás.</summary>
    internal const int CuerpoMaximo = (ProductosEnExcel.BytesMaximos + 2) / 3 * 4 + 64 * 1024;

    /// <summary>El Excel que manda la caja, ya leído; si no llegó completo o no es el de los productos, el error lo dice.</summary>
    private static LibroDeProductos LibroDe(SolicitudImportarProductos s)
    {
        if (string.IsNullOrEmpty(s.ExcelBase64))
            throw new ArgumentException("No llegó el archivo: elígelo otra vez.");
        if (s.ExcelBase64.Length > (ProductosEnExcel.BytesMaximos + 2) / 3 * 4)
            throw new ArgumentException($"El archivo pesa más de {ProductosEnExcel.BytesMaximos / 1024 / 1024} MB: se importan archivos de hasta ese tamaño (unos "
                + "10,000 productos). Pártelo en dos, o exporta un departamento a la vez.");
        byte[] datos;
        try
        {
            datos = Convert.FromBase64String(s.ExcelBase64);
        }
        catch (FormatException)
        {
            throw new ArgumentException("El archivo no llegó completo: elígelo otra vez.");
        }
        return ExcelDeProductos.Leer(datos, s.Archivo);
    }

    /// <summary>Agrupar y separar, con lo que sabe del piloto: si hay lectura de eleventa y si el POS manda en el catálogo de esta sucursal.</summary>
    private static async Task<RegistroAgrupar> AgruparAsync(PosDbContext db, OpcionesEleventa eleventa) =>
        new(db, eleventa.Activo, eleventa.Activo && await TrastiendaEnElPiloto.ElPosMandaAquiAsync(db));

    public static void MapearApiCatalogo(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/catalogo").ConErrores().SoloSuCaja();

        api.MapGet("/productos", (Guid sucursalId, string? q, Guid? departamentoId, bool? porCompletar, bool? inactivos, PosDbContext db) =>
            new RegistroCatalogo(db).BuscarAsync(sucursalId, q, departamentoId, porCompletar ?? false, inactivos ?? false));

        api.MapGet("/opciones", (PosDbContext db) => new RegistroCatalogo(db).OpcionesAsync());

        // El papel de las impresiones (2026-11-16): con departamentos de papel, solo sus productos.
        api.MapGet("/papeles", (PosDbContext db) => new RegistroCatalogo(db).PapelesAsync());

        // Lo que cuesta el producto de un papel (2026-11-30), para precargar el precio del paquete al elegirlo: solo con «Ver costos, utilidad y
        // margen», como los costos de las impresiones.
        api.MapGet("/papeles/{varianteId:guid}/costo", async (Guid varianteId, Guid sucursalId, Guid usuarioId, PosDbContext db) =>
        {
            await new ServicioControl(db).ExigirParaVerAsync(usuarioId, sucursalId, AccionControlada.VerUtilidad);
            return await new RegistroCatalogo(db).CostoDelPapelAsync(varianteId, sucursalId);
        });

        // El piloto con eleventa (su lectura prendida): lo que dicen Productos e Inventario; vacíos, fuera del piloto.
        // Lo de Productos depende de la sucursal (central-catalogo-unico.md, decisión 2): sin candado cuando el POS manda en el
        // catálogo. Sin decir la sucursal (una caja de antes), como siempre.
        // Recibir (recibir-mercancia-con-eleventa.md, R2) se abre con «Recibir mercancía en el POS» y el puente escribiendo.
        api.MapGet("/piloto", async (Guid? sucursalId, PosDbContext db, OpcionesEleventa eleventa) => eleventa.Activo
            ? new TrastiendaEnElPilotoDto(
                sucursalId is { } id && !await eleventa.CatalogoEnEleventaAsync(db, id) ? null : TrastiendaEnElPiloto.ProductosEnEleventa,
                TrastiendaEnElPiloto.InventarioEnEleventa, await RecibirConEleventa.PorQueNoAsync(db, lecturaDeEleventa: true, eleventa.Escribir) is null)
            : new TrastiendaEnElPilotoDto(null, null));

        // Productos › Departamentos: todos, con cuántos productos activos tiene cada uno. Los da de alta, les cambia el nombre,
        // los desactiva y los reactiva quien entró a la caja con «Productos, precios y etiquetas»; nada se borra. También en el
        // piloto con eleventa (2026-11-07: los departamentos son de aquí); ahí la lista lo dice.
        api.MapGet("/departamentos", (PosDbContext db, OpcionesEleventa eleventa) => new RegistroDepartamentos(db, eleventa.Activo).ListarAsync());

        api.MapPost("/departamentos", (SolicitudDepartamento s, PosDbContext db, OpcionesEleventa eleventa) =>
            new RegistroDepartamentos(db, eleventa.Activo).DarDeAltaAsync(s));

        api.MapPut("/departamentos/{id:guid}/nombre", (Guid id, SolicitudDepartamento s, PosDbContext db, OpcionesEleventa eleventa) =>
            new RegistroDepartamentos(db, eleventa.Activo).CambiarNombreAsync(id, s));

        // Si tiene productos activos, pasan antes a otro departamento (PasarA): sin él no se desactiva.
        api.MapPost("/departamentos/{id:guid}/desactivar", (Guid id, SolicitudDesactivarDepartamento s, PosDbContext db, OpcionesEleventa eleventa) =>
            new RegistroDepartamentos(db, eleventa.Activo).DesactivarAsync(id, s));

        api.MapPost("/departamentos/{id:guid}/reactivar", (Guid id, SolicitudReactivarDepartamento s, PosDbContext db, OpcionesEleventa eleventa) =>
            new RegistroDepartamentos(db, eleventa.Activo).ReactivarAsync(id, s));

        // Los sinónimos de la tienda para la búsqueda: los dan de alta el dueño y el encargado.
        api.MapGet("/sinonimos", (PosDbContext db) => new RegistroSinonimos(db).ListarAsync());
        api.MapPost("/sinonimos", (SolicitudSinonimo s, PosDbContext db) => new RegistroSinonimos(db).AgregarAsync(s));
        api.MapPost("/sinonimos/{id:guid}/quitar", (Guid id, SolicitudQuitarSinonimo s, PosDbContext db) => new RegistroSinonimos(db).QuitarAsync(id, s));

        // El costo y los proveedores solo van para el dueño y el encargado. En el piloto con eleventa, la ficha dice qué pone
        // la lectura en los productos de eleventa: eso no se cambia aquí (TrastiendaEnElPiloto).
        api.MapGet("/productos/{productoId:guid}", async (Guid productoId, Guid sucursalId, Guid usuarioId, PosDbContext db, OpcionesEleventa eleventa) =>
        {
            var registro = new RegistroCatalogo(db, eleventa.Activo, await eleventa.CatalogoEnEleventaAsync(db, sucursalId), eleventa.Escribir);
            return await registro.FichaAsync(productoId, sucursalId, await registro.VeCostosAsync(usuarioId)) is { } ficha
                ? Results.Ok(ficha)
                : Results.NotFound(new ErrorDto("El producto ya no existe."));
        });

        // De qué producto es una variante (recibir con factura, 2026-11-28: «Variante de…» abre la ficha del producto escaneado).
        api.MapGet("/variantes/{varianteId:guid}/producto", async (Guid varianteId, PosDbContext db) =>
            await db.Variantes.AsNoTracking().Where(v => v.Id == varianteId).Select(v => (Guid?)v.ProductoId).FirstOrDefaultAsync() is { } productoId
                ? Results.Ok(new ProductoDeVarianteDto(productoId))
                : Results.NotFound(new ErrorDto("El producto ya no existe.")));

        api.MapGet("/variantes/{varianteId:guid}/kardex", (Guid varianteId, Guid sucursalId, PosDbContext db) =>
            new RegistroCatalogo(db).KardexAsync(varianteId, sucursalId));

        // La página de Productos (entrega 8): la lista que abre llena, con lo más vendido primero, y los últimos movimientos
        // del producto elegido.
        api.MapGet("/lista", async (Guid sucursalId, Guid usuarioId, string? q, string? filtro, Guid? departamentoId, bool? inactivos, int? maximo,
            PosDbContext db, CatalogoEnMemoria catalogo) =>
            await new RegistroCatalogo(db).ListaAsync(sucursalId, usuarioId, q,
                Enum.TryParse<FiltroProductos>(filtro, ignoreCase: true, out var f) ? f : FiltroProductos.Todos, departamentoId, inactivos ?? false,
                await catalogo.VecesVendidoAsync(db), maximo ?? 50));

        api.MapGet("/variantes/{varianteId:guid}/movimientos", (Guid varianteId, Guid sucursalId, int? maximo, PosDbContext db) =>
            new RegistroCatalogo(db).UltimosMovimientosAsync(varianteId, sucursalId, maximo ?? 8));

        api.MapPost("/productos", async (SolicitudGuardarProducto s, PosDbContext db, OpcionesEleventa eleventa, EnvioVentasEleventa envios) =>
        {
            var registro = new RegistroCatalogo(db, eleventa.Activo, await eleventa.CatalogoEnEleventaAsync(db, s.SucursalId), eleventa.Escribir);
            var id = await registro.GuardarAsync(s);
            // «¿Cuántas hay?» con «Recibir mercancía en el POS»: su recepción va a eleventa; la vuelta, ya.
            if (s.Producto.Variantes.Any(v => v.HayMilesimas is { } h && h != 0))
                envios.Despertar();
            return await registro.FichaAsync(id, s.SucursalId, await registro.VeCostosAsync(s.UsuarioId));
        });

        api.MapPost("/codigo-interno", async (PosDbContext db) => new { Codigo = await new RegistroCatalogo(db).CodigoInternoAsync() });

        // La caja lo agrega al ticket enseguida: regresa el producto como lo vende.
        api.MapPost("/alta-rapida", async (SolicitudAltaRapida s, PosDbContext db, CatalogoEnMemoria catalogo) =>
        {
            var varianteId = await new RegistroCatalogo(db).AltaRapidaAsync(s);
            return await catalogo.PorVarianteAsync(db, varianteId, s.SucursalId);
        });

        // ── Cambiar precios de varios a la vez (como «Actualizar varios» de eleventa) ──

        // Cómo quedan, sin cambiar nada, y aplicarlo: lo hace quien entró con «Productos, precios y etiquetas»; el margen solo
        // va para quien ve la utilidad. Al aplicar se vuelve a calcular: si algo cambió desde la vista, no se aplica. En el
        // piloto con eleventa, el menudeo y las promociones de los productos de eleventa no cambian aquí.
        api.MapPost("/precios-de-varios/vista", async (SolicitudPreciosDeVarios s, PosDbContext db, OpcionesEleventa eleventa) =>
            await new RegistroPreciosDeVarios(db, await eleventa.CatalogoEnEleventaAsync(db, s.SucursalId)).VistaAsync(s));

        api.MapPost("/precios-de-varios", async (SolicitudPreciosDeVarios s, PosDbContext db, OpcionesEleventa eleventa) =>
            await new RegistroPreciosDeVarios(db, await eleventa.CatalogoEnEleventaAsync(db, s.SucursalId)).AplicarAsync(s));

        // ── Productos en Excel (2026-10-22): exportar la lista con sus filtros, e importarla ya cambiada ──

        // La lista como se ve (los mismos filtros y el mismo orden, sin las páginas), en Excel: una fila por variante y sus
        // presentaciones en otra hoja. La exporta quien ve Productos; el costo y el margen van solo para quien tiene «Ver costos,
        // utilidad y margen».
        api.MapGet("/lista/excel", async (Guid sucursalId, Guid usuarioId, string? q, string? filtro, Guid? departamentoId, bool? inactivos,
            PosDbContext db, CatalogoEnMemoria catalogo) =>
        {
            var productos = await new RegistroProductosEnExcel(db).ExportarAsync(sucursalId, usuarioId, q,
                Enum.TryParse<FiltroProductos>(filtro, ignoreCase: true, out var f) ? f : FiltroProductos.Todos, departamentoId, inactivos ?? false,
                await catalogo.VecesVendidoAsync(db));
            var quien = await QuienExporta.DeAsync(db, sucursalId, usuarioId);
            return ApiReportes.Excel(ExcelDeProductos.Armar(productos, quien),
                ArchivosDeReportes.Productos(DateOnly.FromDateTime(quien.CuandoLocal), productos.Departamento));
        });

        // Qué cambia con ese Excel, sin cambiar nada, y aplicarlo: lo hace quien entró con «Productos, precios y etiquetas». Al
        // aplicar se vuelve a calcular con el mismo archivo: si algo cambió desde la vista, no se aplica. En el piloto con eleventa
        // no se importa (las altas y los precios se hacen allá).
        // El cuerpo no pasa de lo que ocupa en base64 el Excel más grande que se acepta (como las fotos).
        api.MapPost("/importar/vista", async (SolicitudImportarProductos s, PosDbContext db, OpcionesEleventa eleventa) =>
            await new RegistroProductosEnExcel(db, await eleventa.CatalogoEnEleventaAsync(db, s.SucursalId)).VistaAsync(s, () => LibroDe(s)))
            .WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(CuerpoMaximo));

        api.MapPost("/importar", async (SolicitudImportarProductos s, PosDbContext db, OpcionesEleventa eleventa) =>
            await new RegistroProductosEnExcel(db, await eleventa.CatalogoEnEleventaAsync(db, s.SucursalId)).AplicarAsync(s, () => LibroDe(s)))
            .WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(CuerpoMaximo));

        // ── Depuración ───────────────────────────────────────────────────────

        // En el piloto con eleventa, lo de eleventa no se da de baja, no se junta ni se le cambia la unidad aquí, mande quien mande en el
        // catálogo: los tres mueven existencias (la baja las deja en cero, juntar las pasa a otro, la unidad las convierte), y eso es de eleventa.
        api.MapPost("/depuracion/baja", async (SolicitudBaja s, PosDbContext db, OpcionesEleventa eleventa) =>
        {
            await new RegistroDepuracion(db, eleventa.Activo).DarDeBajaAsync(s.UsuarioId, s.SucursalId, s.VarianteId);
            return Results.NoContent();
        });

        api.MapPost("/depuracion/juntar", async (SolicitudJuntar s, PosDbContext db, OpcionesEleventa eleventa) =>
        {
            await new RegistroDepuracion(db, eleventa.Activo).JuntarAsync(s.UsuarioId, s.SucursalId, s.OrigenId, s.DestinoId);
            return Results.NoContent();
        });

        api.MapPost("/depuracion/unidad", async (SolicitudCambiarUnidad s, PosDbContext db, OpcionesEleventa eleventa) =>
        {
            await new RegistroDepuracion(db, eleventa.Activo).CambiarUnidadAsync(s.UsuarioId, s.SucursalId, s.VarianteId, s.Unidad, s.FactorMilesimas, s.PrecioCentavos);
            return Results.NoContent();
        });

        // «Mover a otro producto…» de la ficha (terminar el puente, docs/propuestas/puente-terminacion.md, sección 2): a qué producto (con la
        // búsqueda de siempre, solo los del mismo tipo), la confirmación y moverlo o separarlo. En el piloto la confirmación dice qué pasa en
        // eleventa; con el POS mandando en el catálogo, que un departamento nuevo todavía baja allá.
        api.MapGet("/mover/destinos", async (Guid varianteId, string q, Guid sucursalId, PosDbContext db, CatalogoEnMemoria catalogo) =>
            await new RegistroAgrupar(db).DestinosAsync(varianteId, await catalogo.BuscarAsync(db, q, sucursalId, 30)));

        api.MapPost("/mover/vista", async (SolicitudMoverVariante s, PosDbContext db, OpcionesEleventa eleventa) =>
            await (await AgruparAsync(db, eleventa)).VistaAsync(s));

        api.MapPost("/mover", async (SolicitudMoverVariante s, PosDbContext db, OpcionesEleventa eleventa) =>
            await (await AgruparAsync(db, eleventa)).MoverAsync(s));

        // El mayoreo de eleventa que la importación no pudo pasar a escala (fase 3): se captura o se descarta.
        api.MapGet("/depuracion/mayoreo", (PosDbContext db) => new RegistroDepuracion(db).MayoreoPorRevisarAsync());

        api.MapPost("/depuracion/mayoreo", async (SolicitudMayoreo s, PosDbContext db) =>
        {
            await new RegistroDepuracion(db).MayoreoAsync(s.UsuarioId, s.SucursalId, s.VarianteId, s.DesdeMilesimas, s.PrecioCentavos);
            return Results.NoContent();
        });

        api.MapGet("/depuracion", async (PosDbContext db) =>
            (await new RegistroDepuracion(db).DecisionesAsync())
            .Select(d => new DecisionDepuracionDto(HoraMexico.ALocal(d.FechaUtc), d.Tipo, d.Descripcion, d.OrigenEleventa is not null)).ToList());

        // Para elegir con cuál juntar: las variantes activas que se parecen al texto (por nombre o código).
        api.MapGet("/variantes", async (string q, Guid sucursalId, PosDbContext db, CatalogoEnMemoria catalogo) =>
        {
            var encontrados = await catalogo.BuscarAsync(db, q, sucursalId, 20);
            var ids = encontrados.Select(e => e.VarianteId).ToList();
            var unidades = await db.Variantes.Where(v => ids.Contains(v.Id)).ToDictionaryAsync(v => v.Id, v => v.UnidadBase);
            return encontrados.Select(e => new VarianteParaJuntarDto(e.VarianteId, e.Descripcion, e.Codigo, e.PrecioCentavos, unidades.GetValueOrDefault(e.VarianteId)))
                .ToList();
        });
    }
}
