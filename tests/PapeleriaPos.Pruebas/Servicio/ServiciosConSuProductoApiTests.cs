using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Eleventa;
using PapeleriaPos.Impresiones;
using PapeleriaPos.Impresiones.Contratos;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Importacion;
using PapeleriaPos.Nucleo.Inventario;
using PapeleriaPos.Nucleo.Ventas;
using static PapeleriaPos.Pruebas.Servicio.PilotoDePrueba;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// Los servicios registrados, con su producto, por la API (el dueño, 2026-12-02; docs/propuestas/servicios-en-las-impresiones.md): un recibo
/// marcado como servicio y unas impresiones sueltas son dos líneas, RECIBO por lo que se cobró y «Impresiones» con lo demás; «otro servicio» o
/// sin el producto, todo en «Impresiones». Devolver cada línea regresa por cobrar solo lo suyo. Precios inventados.
/// </summary>
public sealed class ServiciosConSuProductoApiTests
{
    private static readonly (string, string) SinVigilar = ("Impresora:Vigilar", "false");

    /// <summary>
    /// El producto de un servicio (RECIBO, CURP), dado de alta en el catálogo de prueba con su código y su precio; con <paramref name="mayoreoDesde2"/>,
    /// una escala de mayoreo desde 2 piezas; en el piloto, ligado a su producto de eleventa si se pide.
    /// </summary>
    internal static async Task<Guid> ProductoAsync(ServicioDePrueba servicio, string nombre, string codigo, long precio, long? mayoreoDesde2 = null,
        int? idEleventa = null, bool mercancia = false)
    {
        await using var db = servicio.Base();
        var departamento = await db.Departamentos.OrderBy(d => d.Id).FirstAsync();
        var producto = new Producto { Nombre = nombre, DepartamentoId = departamento.Id, Tipo = mercancia ? TipoProducto.Mercancia : TipoProducto.Servicio };
        var variante = new Variante { ProductoId = producto.Id };
        var presentacion = new Presentacion { VarianteId = variante.Id, Nombre = "Pieza", EsBase = true };
        db.AddRange(producto, variante, presentacion);
        db.CodigosBarras.Add(new CodigoBarras { Codigo = codigo, PresentacionId = presentacion.Id, Origen = OrigenCodigo.Interno });
        db.Precios.Add(new Precio { VarianteId = variante.Id, PrecioCentavos = precio, CantidadMinima = Cantidad.Piezas(1) });
        if (mayoreoDesde2 is { } mayoreo)
            db.Precios.Add(new Precio { VarianteId = variante.Id, PrecioCentavos = mayoreo, CantidadMinima = Cantidad.Piezas(2) });
        if (idEleventa is { } id)
            db.MapeosImportacion.Add(new MapeoImportacion
            {
                Origen = SincronizacionEleventa.Origen, Entidad = nameof(Variante), IdOrigen = id.ToString(System.Globalization.CultureInfo.InvariantCulture),
                IdNuevo = variante.Id,
            });
        await db.SaveChangesAsync();
        await servicio.CatalogoAlDiaAsync();
        return variante.Id;
    }

    private static string Ruta(Caja c) => $"api/sucursales/{c.Datos.SucursalId}/impresiones";

    /// <summary>Lo que imprimió la caja (una o dos hojas carta en B/N).</summary>
    internal static async Task<TrabajoMedidoDto> ImprimirAsync(Caja c, string documento, int paginas = 1)
    {
        var trabajo = ApiDeImpresoras.Trabajo(c.Datos, documento, paginas, DateTime.UtcNow.AddMinutes(-1), null);
        await Leer<object>(await c.Http.PostAsJsonAsync("api/impresiones", trabajo));
        return trabajo;
    }

    internal static async Task<List<ImpresionPorCobrarDto>> MarcarAsync(Caja c, string clave, long cobrado, params Guid[] impresiones) =>
        await Leer<List<ImpresionPorCobrarDto>>(await c.Http.PostAsJsonAsync($"{Ruta(c)}/servicio",
            new SolicitudServicioImpresion(c.Sesion.UsuarioId, impresiones, clave, null, cobrado)));

    private static async Task<List<ImpresionPorCobrarDto>> PorCobrarAsync(Caja c) =>
        (await c.Http.GetFromJsonAsync<List<ImpresionPorCobrarDto>>($"{Ruta(c)}/por-cobrar?usuarioId={c.Sesion.UsuarioId}"))!;

    private static async Task<TicketDto> CobrarAsync(Caja c, params Guid[] impresiones) =>
        await Leer<TicketDto>(await c.Http.PostAsJsonAsync("api/ventas", new SolicitudCobro(c.Datos.Id, c.Turno.Id, c.Sesion.UsuarioId, [],
            [new CobroSolicitado(FormaPago.Efectivo, 100000)], VentaId: Guid.NewGuid(), Impresiones: impresiones)));

    private static async Task<(EstadoCobroImpresion Cobro, long Costo)> TrabajoAsync(ServicioDePrueba servicio, Guid id)
    {
        await using var db = servicio.Base();
        var t = await db.Set<TrabajoImpresion>().AsNoTracking().SingleAsync(x => x.Id == id);
        return (t.Cobro, t.CostoCentavos);
    }

    [Fact]
    public async Task En_el_piloto_el_recibo_va_en_su_linea_como_RECIBO_y_lo_demas_en_IMP()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync([.. Ajustes(), SinVigilar]);
        var recibo = await ProductoAsync(servicio, "Recibo de luz", "RECIBO", 2500, idEleventa: 77);
        var imp = await ImpresionesEnEleventaTests.ProductoImpAsync(servicio, idEleventa: 11);
        await servicio.CatalogoAlDiaAsync();
        var c = await AbrirAsync(servicio, Guid.Empty);
        var delRecibo = await ImprimirAsync(c, "recibo_cfe.pdf");
        var suelta = await ImprimirAsync(c, "tarea.docx", 2);
        await MarcarAsync(c, "recibo-cfe", 2000, delRecibo.Id);
        var precioSuelta = (await PorCobrarAsync(c)).Single(t => t.Id == suelta.Id).PrecioCentavos;

        var ticket = await CobrarAsync(c, delRecibo.Id, suelta.Id);

        Assert.Equal(2000 + precioSuelta, ticket.TotalCentavos);
        await using var db = servicio.Base();
        var lineas = await db.VentasLineas.AsNoTracking().Where(l => l.VentaId == ticket.VentaId).ToListAsync();
        Assert.Equal(2, lineas.Count);
        var delServicio = Assert.Single(lineas, l => l.ServicioDeImpresiones == "recibo-cfe");
        var costoDelRecibo = (await TrabajoAsync(servicio, delRecibo.Id)).Costo;
        Assert.Equal((recibo, "Recibo de luz", 1000L, 2500L, 2000L, costoDelRecibo, false, false),
            (delServicio.VarianteId!.Value, delServicio.Descripcion, delServicio.Cantidad.Milesimas, delServicio.PrecioCentavos, delServicio.ImporteCentavos,
             delServicio.CostoCentavos, delServicio.EsImpresiones, delServicio.LlevaInventario));
        var impresiones = Assert.Single(lineas, l => l.EsImpresiones);
        Assert.Equal((imp, precioSuelta), (impresiones.VarianteId!.Value, impresiones.ImporteCentavos));

        // A eleventa: RECIBO 1 con su producto de allá, IMP con lo demás.
        var armada = (await VentasParaEleventa.ArmarAsync(db, ticket.VentaId!.Value, codigoImpresiones: "IMP")).Venta!;
        Assert.Contains(armada.Articulos, a => (a.ProductoId, a.Codigo, a.Cantidad, a.Importe, a.Descuento) == (77, "RECIBO", 1m, 20m, 5m));
        Assert.Contains(armada.Articulos, a => (a.ProductoId, a.Codigo) == (11, "IMP"));
    }

    [Fact]
    public async Task Otro_servicio_o_sin_su_producto_ligado_a_eleventa_todo_va_en_impresiones()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync([.. Ajustes(), SinVigilar]);
        // RECIBO está en el catálogo, pero en el piloto no está ligado a eleventa: no va como él.
        await ProductoAsync(servicio, "Recibo de luz", "RECIBO", 2500);
        var c = await AbrirAsync(servicio, Guid.Empty);
        var delRecibo = await ImprimirAsync(c, "recibo_cfe.pdf");
        var cita = await ImprimirAsync(c, "cita.pdf");
        await MarcarAsync(c, "recibo-cfe", 2000, delRecibo.Id);
        await MarcarAsync(c, "otro", 3500, cita.Id);

        // F2 lo dice en el cuadro del servicio y en su tarjeta.
        var opciones = (await c.Http.GetFromJsonAsync<List<OpcionServicioDto>>($"{Ruta(c)}/servicios"))!;
        Assert.Equal("RECIBO no está en el catálogo: se cobrará en Impresiones.", opciones.Single(o => o.Clave == "recibo-cfe").Aviso);
        Assert.Null(opciones.Single(o => o.Clave == "otro").Aviso);
        Assert.True((await PorCobrarAsync(c)).Single(t => t.Id == delRecibo.Id).Servicio!.SinSuProducto);

        var ticket = await CobrarAsync(c, delRecibo.Id, cita.Id);

        var linea = Assert.Single(ticket.Lineas);
        Assert.StartsWith("Impresiones", linea.Descripcion, StringComparison.Ordinal);
        Assert.Equal(5500, ticket.TotalCentavos);
    }

    /// <summary>
    /// Un ticket en espera con un recibo marcado, y su producto se apaga antes de cobrarlo: se cobra en «Impresiones». Lo decide el cobro.
    /// </summary>
    [Fact]
    public async Task Si_su_producto_se_apaga_antes_de_cobrar_se_cobra_en_impresiones()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync(SinVigilar);
        var recibo = await ProductoAsync(servicio, "Recibo de luz", "RECIBO", 2500);
        var c = await AbrirAsync(servicio, Guid.Empty);
        var delRecibo = await ImprimirAsync(c, "recibo_cfe.pdf");
        await MarcarAsync(c, "recibo-cfe", 2000, delRecibo.Id);
        Assert.False((await PorCobrarAsync(c)).Single().Servicio!.SinSuProducto);

        await using (var db = servicio.Base())
        {
            (await db.Variantes.SingleAsync(v => v.Id == recibo)).Activa = false;
            await db.SaveChangesAsync();
        }
        await servicio.CatalogoAlDiaAsync();
        Assert.True((await PorCobrarAsync(c)).Single().Servicio!.SinSuProducto);
        var ticket = await CobrarAsync(c, delRecibo.Id);

        var linea = Assert.Single(ticket.Lineas);
        Assert.Equal(("Impresiones", 2000L), (linea.Descripcion, linea.ImporteCentavos));
    }

    /// <summary>
    /// Dos CURP: una línea de cantidad 2 que vale lo que se cobró, aunque el producto tenga mayoreo desde 2 piezas. Sale del inventario como
    /// cualquier venta de él y su costo es el del kardex más el de sus hojas; devolverla lo regresa sin el costo de las hojas.
    /// </summary>
    [Fact]
    public async Task Dos_CURP_van_en_una_linea_sin_mayoreo_y_salen_del_inventario()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync(SinVigilar);
        var curp = await ProductoAsync(servicio, "CURP impresa", "CURP", 2000, mayoreoDesde2: 1500, mercancia: true);
        var c = await AbrirAsync(servicio, Guid.Empty);
        await using (var db = servicio.Base())
        {
            var variante = await db.Variantes.SingleAsync(v => v.Id == curp);
            var sucursal = c.Datos.SucursalId;
            await new PapeleriaPos.Datos.RegistroInventario(db).AgregarAsync(Kardex.Entrada(sucursal, variante, TipoMovimiento.Compra, Cantidad.Piezas(10),
                10 * 300, DateTime.UtcNow));
            await db.SaveChangesAsync();
        }
        var una = await ImprimirAsync(c, "curp_GOMA800101HPLRRN09.pdf");
        var otra = await ImprimirAsync(c, "curp_LOPE900202MPLRRN01.pdf");
        await MarcarAsync(c, "curp", 1900, una.Id);
        await MarcarAsync(c, "curp", 2100, otra.Id);

        var ticket = await CobrarAsync(c, una.Id, otra.Id);

        var hojas = (await TrabajoAsync(servicio, una.Id)).Costo + (await TrabajoAsync(servicio, otra.Id)).Costo;
        VentaLinea linea;
        await using (var db = servicio.Base())
        {
            linea = await db.VentasLineas.AsNoTracking().SingleAsync(l => l.VentaId == ticket.VentaId);
            Assert.Equal(("curp", 2000L, 4000L, 0L, true, hojas), (linea.ServicioDeImpresiones, linea.Cantidad.Milesimas, linea.ImporteCentavos,
                linea.AhorroMayoreoCentavos, linea.LlevaInventario, linea.CostoDeLasHojasCentavos));
            Assert.Equal(hojas + 2 * 300, linea.CostoCentavos);
            Assert.Equal(8, (await new PapeleriaPos.Datos.RegistroInventario(db).ExistenciaAsync(c.Datos.SucursalId, curp)).Cantidad.EnUnidades);
        }

        await Leer<object>(await c.Http.PostAsJsonAsync($"api/ventas/{ticket.VentaId}/devoluciones",
            new SolicitudDevolucion(c.Sesion.UsuarioId, c.Datos.Id, "No era", [new LineaDevolucionSolicitada(linea.Id, 2000)])));
        await using (var db = servicio.Base())
        {
            Assert.Equal(10, (await new PapeleriaPos.Datos.RegistroInventario(db).ExistenciaAsync(c.Datos.SucursalId, curp)).Cantidad.EnUnidades);
            var entrada = await db.MovimientosInventario.AsNoTracking().SingleAsync(m => m.VarianteId == curp && m.Tipo == TipoMovimiento.Devolucion);
            Assert.Equal(2 * 300, entrada.CostoCentavos);
        }
        Assert.Equal(EstadoCobroImpresion.PorCobrar, (await TrabajoAsync(servicio, una.Id)).Cobro);
    }

    [Fact]
    public async Task Devolver_cada_linea_regresa_por_cobrar_solo_lo_suyo()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync(SinVigilar);
        await ProductoAsync(servicio, "Recibo de luz", "RECIBO", 2500);
        var c = await AbrirAsync(servicio, Guid.Empty);
        var delRecibo = await ImprimirAsync(c, "recibo_cfe.pdf");
        var suelta = await ImprimirAsync(c, "tarea.docx");
        await MarcarAsync(c, "recibo-cfe", 2700, delRecibo.Id);
        var ticket = await CobrarAsync(c, delRecibo.Id, suelta.Id);
        List<VentaLinea> lineas;
        await using (var db = servicio.Base())
            lineas = await db.VentasLineas.AsNoTracking().Where(l => l.VentaId == ticket.VentaId).ToListAsync();
        Assert.Equal(2, lineas.Count);

        // La del recibo: se devuelve completa y solo su trabajo vuelve a estar por cobrar.
        var delServicio = lineas.Single(l => l.ServicioDeImpresiones is not null);
        var aMedias = await c.Http.PostAsJsonAsync($"api/ventas/{ticket.VentaId}/devoluciones",
            new SolicitudDevolucion(c.Sesion.UsuarioId, c.Datos.Id, "No era", [new LineaDevolucionSolicitada(delServicio.Id, 500)]));
        Assert.False(aMedias.IsSuccessStatusCode);
        await Leer<object>(await c.Http.PostAsJsonAsync($"api/ventas/{ticket.VentaId}/devoluciones",
            new SolicitudDevolucion(c.Sesion.UsuarioId, c.Datos.Id, "No era", [new LineaDevolucionSolicitada(delServicio.Id, 1000)])));
        Assert.Equal(EstadoCobroImpresion.PorCobrar, (await TrabajoAsync(servicio, delRecibo.Id)).Cobro);
        Assert.Equal(EstadoCobroImpresion.Cobrada, (await TrabajoAsync(servicio, suelta.Id)).Cobro);

        // La de «Impresiones»: solo la suelta.
        var deImpresiones = lineas.Single(l => l.EsImpresiones);
        await Leer<object>(await c.Http.PostAsJsonAsync($"api/ventas/{ticket.VentaId}/devoluciones",
            new SolicitudDevolucion(c.Sesion.UsuarioId, c.Datos.Id, "No era", [new LineaDevolucionSolicitada(deImpresiones.Id, deImpresiones.Cantidad.Milesimas)])));
        Assert.Equal(EstadoCobroImpresion.PorCobrar, (await TrabajoAsync(servicio, suelta.Id)).Cobro);
    }

    [Fact]
    public async Task Devolver_impresiones_no_regresa_los_del_servicio_y_cancelar_regresa_todos()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync(SinVigilar);
        await ProductoAsync(servicio, "Recibo de luz", "RECIBO", 2500);
        var c = await AbrirAsync(servicio, Guid.Empty);
        var delRecibo = await ImprimirAsync(c, "recibo_cfe.pdf");
        var suelta = await ImprimirAsync(c, "tarea.docx");
        await MarcarAsync(c, "recibo-cfe", 2500, delRecibo.Id);
        var ticket = await CobrarAsync(c, delRecibo.Id, suelta.Id);
        VentaLinea deImpresiones;
        await using (var db = servicio.Base())
            deImpresiones = await db.VentasLineas.AsNoTracking().SingleAsync(l => l.VentaId == ticket.VentaId && l.EsImpresiones);

        await Leer<object>(await c.Http.PostAsJsonAsync($"api/ventas/{ticket.VentaId}/devoluciones",
            new SolicitudDevolucion(c.Sesion.UsuarioId, c.Datos.Id, "No era", [new LineaDevolucionSolicitada(deImpresiones.Id, deImpresiones.Cantidad.Milesimas)])));
        Assert.Equal((EstadoCobroImpresion.PorCobrar, EstadoCobroImpresion.Cobrada),
            ((await TrabajoAsync(servicio, suelta.Id)).Cobro, (await TrabajoAsync(servicio, delRecibo.Id)).Cobro));

        // Otro ticket con un recibo y una suelta, y se cancela: todos vuelven a estar por cobrar.
        var otroRecibo = await ImprimirAsync(c, "recibo_cfe (2).pdf");
        var otra = await ImprimirAsync(c, "otra tarea.docx");
        await MarcarAsync(c, "recibo-cfe", 2500, otroRecibo.Id);
        var ticket2 = await CobrarAsync(c, otroRecibo.Id, otra.Id);
        Assert.Equal(2, ticket2.Lineas.Count);
        await Leer<object>(await c.Http.PostAsJsonAsync($"api/ventas/{ticket2.VentaId}/cancelacion",
            new SolicitudCancelacion(c.Encargado.UsuarioId, c.Datos.Id, "Se equivocó", null)));
        Assert.Equal((EstadoCobroImpresion.PorCobrar, EstadoCobroImpresion.PorCobrar),
            ((await TrabajoAsync(servicio, otroRecibo.Id)).Cobro, (await TrabajoAsync(servicio, otra.Id)).Cobro));
    }
}
