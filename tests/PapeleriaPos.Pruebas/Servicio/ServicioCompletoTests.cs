using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Impresiones;
using PapeleriaPos.Datos;
using PapeleriaPos.Impresiones.Contratos;
using PapeleriaPos.Impresiones.Medicion;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Inventario;
using PapeleriaPos.Nucleo.Ventas;
using static PapeleriaPos.Pruebas.Servicio.PilotoDePrueba;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// Revisión del PR #310. Un servicio con su producto se cobra completo: si el ticket trae solo parte de sus impresiones (una caja vieja, el
/// celular), el servicio no lo cobra ni lo cotiza, con un mensaje claro; a medias se vendían dos RECIBO por uno. Su línea dice lo que se cobró por
/// pieza. Y el papel de una devolución parcial regresa al producto en que quedó, aunque se haya juntado con otro o cambiado su papel después de la
/// venta. Precios inventados.
/// </summary>
public sealed class ServicioCompletoTests
{
    private static readonly (string, string) SinVigilar = ("Impresora:Vigilar", "false");

    private static Task<HttpResponseMessage> CobrarAsync(Caja c, params Guid[] impresiones) =>
        c.Http.PostAsJsonAsync("api/ventas", new SolicitudCobro(c.Datos.Id, c.Turno.Id, c.Sesion.UsuarioId, [],
            [new CobroSolicitado(FormaPago.Efectivo, 100000)], VentaId: Guid.NewGuid(), Impresiones: impresiones));

    private static async Task<string> MensajeAsync(HttpResponseMessage r)
    {
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<ErrorDto>())!.Mensaje;
    }

    private static async Task<EstadoCobroImpresion> CobroAsync(ServicioDePrueba servicio, Guid id)
    {
        await using var db = servicio.Base();
        return (await db.Set<TrabajoImpresion>().AsNoTracking().SingleAsync(t => t.Id == id)).Cobro;
    }

    [Fact]
    public async Task En_la_caja_un_recibo_a_medias_no_se_cobra_y_completo_es_un_RECIBO()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync(SinVigilar);
        await ServiciosConSuProductoApiTests.ProductoAsync(servicio, "Recibo de luz", "RECIBO", 2500);
        var c = await AbrirAsync(servicio, Guid.Empty);
        var frente = await ServiciosConSuProductoApiTests.ImprimirAsync(c, "recibo_cfe frente.pdf");
        var vuelta = await ServiciosConSuProductoApiTests.ImprimirAsync(c, "recibo_cfe vuelta.pdf");
        await ServiciosConSuProductoApiTests.MarcarAsync(c, "recibo-cfe", 2000, frente.Id, vuelta.Id);

        var aMedias = await MensajeAsync(await CobrarAsync(c, frente.Id));

        Assert.Equal("Recibo de CFE se cobra completo: falta «recibo_cfe vuelta.pdf» en el ticket. Elígelo en F2 con las demás.", aMedias);
        Assert.Equal(EstadoCobroImpresion.PorCobrar, await CobroAsync(servicio, frente.Id));

        var ticket = await Leer<TicketDto>(await CobrarAsync(c, frente.Id, vuelta.Id));
        var linea = Assert.Single(ticket.Lineas);
        // Una pieza, y en el ticket lo que se cobró por ella (no su lista).
        Assert.Equal(("Recibo de luz", "1", 2000L, 2000L), (linea.Descripcion, linea.Cantidad, linea.PrecioCentavos, linea.ImporteCentavos));
        await using var db = servicio.Base();
        var guardada = await db.VentasLineas.AsNoTracking().SingleAsync(l => l.VentaId == ticket.VentaId);
        Assert.Equal((1000L, 2500L), (guardada.Cantidad.Milesimas, guardada.PrecioCentavos));
        Assert.Equal(EstadoCobroImpresion.Cobrada, await CobroAsync(servicio, vuelta.Id));
    }

    private sealed record Celular(HttpClient Http, Guid Id, CajaDto Caja, SesionDto Encargado)
    {
        public string Ruta(string resto) => $"api/cajas/{Id}/{resto}";
    }

    private static async Task<Celular> CelularAsync(ServicioDePrueba servicio, Caja c)
    {
        var http = servicio.Fabrica.CreateClient();
        var alta = await Leer<AltaCajaDto>(await http.PostAsJsonAsync("api/alta?tipo=celular",
            new SolicitudAltaCaja("dueno", "3333", c.Datos.SucursalId, null, "Celular de prueba", "CEL", "Pixel 8")));
        http.DefaultRequestHeaders.Add(ClienteCaja.EncabezadoLlave, alta.Llave);
        return new Celular(http, alta.Caja.Id, c.Datos, c.Encargado);
    }

    [Fact]
    public async Task En_el_celular_cotizar_cobrar_y_mandar_a_medias_no_y_completo_es_un_RECIBO()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync(SinVigilar);
        await ServiciosConSuProductoApiTests.ProductoAsync(servicio, "Recibo de luz", "RECIBO", 2500);
        var c = await AbrirAsync(servicio, Guid.Empty);
        var cel = await CelularAsync(servicio, c);
        var frente = await ServiciosConSuProductoApiTests.ImprimirAsync(c, "recibo_cfe frente.pdf");
        var vuelta = await ServiciosConSuProductoApiTests.ImprimirAsync(c, "recibo_cfe vuelta.pdf");
        var suelta = await ServiciosConSuProductoApiTests.ImprimirAsync(c, "tarea.docx");
        await ServiciosConSuProductoApiTests.MarcarAsync(c, "recibo-cfe", 2000, frente.Id, vuelta.Id);

        // A medias: ni cotizar, ni cobrar, ni mandar a la caja.
        const string falta = "Recibo de CFE se cobra completo: falta «recibo_cfe vuelta.pdf» en el ticket. Elígelo en F2 con las demás.";
        Assert.Equal(falta, await MensajeAsync(await cel.Http.PostAsJsonAsync(cel.Ruta("cotizar"),
            new SolicitudCobroDelCelular(Guid.NewGuid(), [], Impresiones: [frente.Id, suelta.Id]))));
        Assert.Equal(falta, await MensajeAsync(await cel.Http.PostAsJsonAsync(cel.Ruta("cobrar"),
            new SolicitudCobroDelCelular(Guid.NewGuid(), [], [new CobroSolicitado(FormaPago.Efectivo, 100000)], Imprimir: false, Impresiones: [frente.Id]))));
        Assert.Equal(falta, await MensajeAsync(await cel.Http.PostAsJsonAsync(cel.Ruta("mandar"),
            new SolicitudMandarTicket(Guid.NewGuid(), c.Datos.Id, [], Impresiones: [frente.Id]))));
        Assert.Equal(EstadoCobroImpresion.PorCobrar, await CobroAsync(servicio, frente.Id));

        // Completo: su línea, una pieza a lo que se cobró, e «Impresiones» con lo demás.
        var id = Guid.NewGuid();
        var cotizada = await Leer<CotizacionDelCelularDto>(await cel.Http.PostAsJsonAsync(cel.Ruta("cotizar"),
            new SolicitudCobroDelCelular(id, [], Impresiones: [frente.Id, vuelta.Id, suelta.Id])));
        var delRecibo = Assert.Single(cotizada.Lineas, l => l.Descripcion == "Recibo de luz");
        Assert.Equal((1000L, 2000L, 2000L, true), (delRecibo.CantidadMilesimas, delRecibo.PrecioCentavos, delRecibo.ImporteCentavos, delRecibo.Impresiones));
        Assert.Contains(cotizada.Lineas, l => l.Descripcion.StartsWith("Impresiones", StringComparison.Ordinal));
        Assert.Equal(cotizada.TotalCentavos, cotizada.ImpresionesCentavos);

        var cobrada = await Leer<CobroDelCelularDto>(await cel.Http.PostAsJsonAsync(cel.Ruta("cobrar"),
            new SolicitudCobroDelCelular(id, [], [new CobroSolicitado(FormaPago.Efectivo, 100000)], TotalVisto: cotizada.TotalCentavos, Imprimir: false,
                Impresiones: [frente.Id, vuelta.Id, suelta.Id])));
        Assert.Equal(cotizada.TotalCentavos, cobrada.TotalCentavos);
        Assert.Contains(cobrada.Ticket.Lineas, l => (l.Descripcion, l.Cantidad, l.PrecioCentavos) == ("Recibo de luz", "1", 2000L));
        Assert.Equal(EstadoCobroImpresion.Cobrada, await CobroAsync(servicio, vuelta.Id));
    }

    [Fact]
    public async Task Del_celular_a_la_caja_el_recibo_completo_llega_con_su_total()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync(SinVigilar);
        await ServiciosConSuProductoApiTests.ProductoAsync(servicio, "Recibo de luz", "RECIBO", 2500);
        var c = await AbrirAsync(servicio, Guid.Empty);
        var cel = await CelularAsync(servicio, c);
        var frente = await ServiciosConSuProductoApiTests.ImprimirAsync(c, "recibo_cfe frente.pdf");
        var vuelta = await ServiciosConSuProductoApiTests.ImprimirAsync(c, "recibo_cfe vuelta.pdf");
        await ServiciosConSuProductoApiTests.MarcarAsync(c, "recibo-cfe", 2000, frente.Id, vuelta.Id);
        var recibidos = $"api/cajas/{c.Datos.Id}/recibidos?esperan=0&atiende={c.Sesion.UsuarioId}";
        await Leer<List<TicketRecibidoDto>>(await c.Http.GetAsync(recibidos));

        var id = Guid.NewGuid();
        var mandando = cel.Http.PostAsJsonAsync(cel.Ruta("mandar"), new SolicitudMandarTicket(id, c.Datos.Id, [], Impresiones: [frente.Id, vuelta.Id]));
        TicketRecibidoDto? llego = null;
        for (var i = 0; i < 200 && llego is null; i++)
        {
            llego = (await Leer<List<TicketRecibidoDto>>(await c.Http.GetAsync(recibidos))).FirstOrDefault(p => p.Id == id);
            if (llego is null)
                await Task.Delay(25);
        }

        Assert.NotNull(llego);
        Assert.Equal(new[] { frente.Id, vuelta.Id }.Order(), llego!.Impresiones!.Order());
        Assert.Equal(2000, llego.TotalCentavos);
        Assert.True((await c.Http.PostAsJsonAsync($"api/cajas/{c.Datos.Id}/recibidos", new SolicitudRecibidos([id]))).IsSuccessStatusCode);
        Assert.Equal(2000, (await Leer<TicketMandadoDto>(await mandando)).TotalCentavos);
        // Y la caja lo cobra completo.
        var ticket = await Leer<TicketDto>(await CobrarAsync(c, [.. llego.Impresiones!]));
        Assert.Equal(("Recibo de luz", 2000L), (Assert.Single(ticket.Lineas).Descripcion, ticket.TotalCentavos));
    }

    /// <summary>
    /// Devolver solo la línea del servicio regresa las hojas de su impresión al papel en que quedaron, aunque el papel de la Configuración se haya
    /// juntado con otro producto antes de la venta (el kardex está en el que quedó) o se haya cambiado de papel después de ella.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task El_papel_de_la_linea_del_servicio_regresa_aunque_se_junto_o_cambio_el_papel(bool cambiaDespues)
    {
        await using var servicio = await ServicioDePrueba.CrearAsync(SinVigilar);
        await ServiciosConSuProductoApiTests.ProductoAsync(servicio, "Recibo de luz", "RECIBO", 2500);
        var juntada = await ServiciosConSuProductoApiTests.ProductoAsync(servicio, "Hoja carta vieja", "HOJA-VIEJA", 100, mercancia: true);
        var hoja = await ServiciosConSuProductoApiTests.ProductoAsync(servicio, "Hoja carta", "HOJA", 100, mercancia: true);
        var otra = await ServiciosConSuProductoApiTests.ProductoAsync(servicio, "Hoja carta otra", "HOJA-OTRA", 100, mercancia: true);
        var c = await AbrirAsync(servicio, Guid.Empty);
        async Task PapelAsync(Guid variante)
        {
            await using var db = servicio.Base();
            var registro = ImpresionesDelPos.Registro(db);
            var costos = await registro.CostosAsync(c.Datos.SucursalId);
            var carta = costos.PaperFor(PaperSize.Carta, "Normal")!;
            (carta.VarianteId, carta.Producto) = (variante, "Hoja carta de prueba");
            await registro.GuardarCostosAsync(c.Datos.SucursalId, costos);
        }
        async Task<decimal> ExistenciaAsync(Guid variante)
        {
            await using var db = servicio.Base();
            return (await new PapeleriaPos.Datos.RegistroInventario(db).ExistenciaAsync(c.Datos.SucursalId, variante)).Cantidad.EnUnidades;
        }
        await using (var db = servicio.Base())
        {
            // La hoja de la Configuración se juntó con otra antes de vender: lo que sale va a la que quedó.
            (await db.Variantes.SingleAsync(v => v.Id == juntada)).JuntadaEnId = hoja;
            var variante = await db.Variantes.SingleAsync(v => v.Id == hoja);
            await new PapeleriaPos.Datos.RegistroInventario(db).AgregarAsync(Kardex.Entrada(c.Datos.SucursalId, variante, TipoMovimiento.Compra,
                Cantidad.Piezas(100), 100 * 50, DateTime.UtcNow));
            await db.SaveChangesAsync();
        }
        await PapelAsync(juntada);
        var delRecibo = await ServiciosConSuProductoApiTests.ImprimirAsync(c, "recibo_cfe.pdf", 2);
        var suelta = await ServiciosConSuProductoApiTests.ImprimirAsync(c, "tarea.docx", 3);
        await ServiciosConSuProductoApiTests.MarcarAsync(c, "recibo-cfe", 2000, delRecibo.Id);
        var ticket = await Leer<TicketDto>(await CobrarAsync(c, delRecibo.Id, suelta.Id));
        Assert.Equal(95, await ExistenciaAsync(hoja));
        if (cambiaDespues)
            await PapelAsync(otra);

        VentaLinea delServicio;
        await using (var db = servicio.Base())
            delServicio = await db.VentasLineas.AsNoTracking().SingleAsync(l => l.VentaId == ticket.VentaId && l.ServicioDeImpresiones != null);
        await Leer<object>(await c.Http.PostAsJsonAsync($"api/ventas/{ticket.VentaId}/devoluciones",
            new SolicitudDevolucion(c.Sesion.UsuarioId, c.Datos.Id, "No era", [new LineaDevolucionSolicitada(delServicio.Id, 1000)])));

        // Regresan las 2 hojas del recibo, a la hoja en que quedó; nada a la otra.
        Assert.Equal(97, await ExistenciaAsync(hoja));
        Assert.Equal(0, await ExistenciaAsync(otra));
    }
}
