using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PapeleriaPos.Datos;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Ventas;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// El efectivo exacto de punta a punta (2026-12-05; antes, el redondeo al peso de la fase 3): en línea, al cancelar y sin conexión, y lo que
/// una caja de antes cobró al peso sin conexión, que sube como se cobró.
/// </summary>
public sealed class RedondeoApiTests(ServicioDePrueba servicio) : IClassFixture<ServicioDePrueba>, IDisposable
{
    private readonly string _baseLocal = Path.Combine(Path.GetTempPath(), $"caja-redondeo-{Guid.NewGuid():N}.db");

    public void Dispose()
    {
        ArchivosDePrueba.BorrarBase(_baseLocal);
    }

    private static async Task<T> Leer<T>(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        return (await r.Content.ReadFromJsonAsync<T>())!;
    }

    /// <summary>Un producto por pieza, con código, cuyo menudeo trae 50 centavos ($12.50): en efectivo se cobra $12.50 (antes, $13).</summary>
    private async Task<(string Codigo, long Precio)> ProductoConCincuentaCentavosAsync()
    {
        using var alcance = servicio.Fabrica.Services.CreateScope();
        var db = alcance.ServiceProvider.GetRequiredService<PosDbContext>();
        var candidatos = await (from p in db.Precios
                                join pr in db.Presentaciones on p.VarianteId equals pr.VarianteId
                                join c in db.CodigosBarras on pr.Id equals c.PresentacionId
                                join v in db.Variantes on p.VarianteId equals v.Id
                                where p.PresentacionId == null && p.SucursalId == null && pr.EsBase && v.Activa && v.UnidadBase == UnidadBase.Pieza
                                select new { c.Codigo, p.VarianteId, p.CantidadMinima, p.PrecioCentavos }).ToListAsync();
        return candidatos.GroupBy(x => x.VarianteId)
            .Select(g => g.OrderBy(x => x.CantidadMinima.Milesimas).First())
            .Where(x => x.PrecioCentavos % 100 == 50)
            .Select(x => (x.Codigo, x.PrecioCentavos))
            .First();
    }

    [Fact]
    public async Task En_linea_se_cobra_exacto_y_al_cancelar_se_regresa_lo_cobrado()
    {
        var http = servicio.Fabrica.CreateClient();
        var caja = (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single();
        var cajero = await Leer<SesionDto>(await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("cajero", "1111")));
        var encargado = await Leer<SesionDto>(await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("encargado", "2222")));
        var dueno = await Leer<SesionDto>(await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("dueno", "3333")));
        var respuesta = await http.GetAsync($"api/cajas/{caja.Id}/turno");
        var turno = respuesta.StatusCode == HttpStatusCode.NoContent
            ? await Leer<TurnoDto>(await http.PostAsJsonAsync("api/turnos", new SolicitudTurno(caja.Id, cajero.UsuarioId, 50000)))
            : await Leer<TurnoDto>(respuesta);
        var (codigo, precio) = await ProductoConCincuentaCentavosAsync();
        var producto = await Leer<ProductoVentaDto>(await http.GetAsync($"api/productos/codigo/{codigo}?sucursalId={caja.SucursalId}"));
        var antes = await Leer<CorteDto>(await http.GetAsync($"api/turnos/{turno.Id}/resumen?usuarioId={dueno.UsuarioId}"));
        SolicitudCobro Cobro(long efectivo) => new(caja.Id, turno.Id, cajero.UsuarioId,
            [new LineaSolicitada(producto.VarianteId, producto.Presentacion.Id, 1000, producto.Descripcion)], [new CobroSolicitado(FormaPago.Efectivo, efectivo)]);

        var falta = await http.PostAsJsonAsync("api/ventas", Cobro(precio - 50));
        var ticket = await Leer<TicketDto>(await http.PostAsJsonAsync("api/ventas", Cobro(precio)));
        var conCambio = await Leer<TicketDto>(await http.PostAsJsonAsync("api/ventas", Cobro(precio + 50)));
        var conVenta = await Leer<CorteDto>(await http.GetAsync($"api/turnos/{turno.Id}/resumen?usuarioId={dueno.UsuarioId}"));
        var cancelacion = await Leer<ComprobanteDevolucionDto>(await http.PostAsJsonAsync($"api/ventas/{ticket.VentaId}/cancelacion",
            new SolicitudCancelacion(encargado.UsuarioId, caja.Id, "Se arrepintió", null)));
        var despues = await Leer<CorteDto>(await http.GetAsync($"api/turnos/{turno.Id}/resumen?usuarioId={dueno.UsuarioId}"));

        Assert.Equal(HttpStatusCode.BadRequest, falta.StatusCode);
        Assert.Contains("0.50", (await falta.Content.ReadFromJsonAsync<ErrorDto>())!.Mensaje);
        // $12.50 en efectivo se cobran $12.50 exactos; con $13, el cambio es de 50 centavos.
        Assert.Equal((precio, 0L, precio, 0L), (ticket.TotalCentavos, ticket.RedondeoCentavos, ticket.TotalCobradoCentavos, ticket.CambioCentavos));
        Assert.Equal(precio, ticket.Cobros.Single().MontoCentavos);
        Assert.Equal((0L, precio, 50L), (conCambio.RedondeoCentavos, conCambio.TotalCobradoCentavos, conCambio.CambioCentavos));
        Assert.Equal((antes.RedondeoCentavos, antes.EsperadoCentavos + 2 * precio), (conVenta.RedondeoCentavos, conVenta.EsperadoCentavos));
        // Se regresa lo que se cobró, exacto: el esperado baja lo mismo.
        Assert.Equal((precio, 0L, 0L), (cancelacion.ReembolsoEfectivoCentavos, cancelacion.RedondeoCentavos, cancelacion.CobradoSinEfectivoCentavos));
        Assert.Equal((antes.RedondeoCentavos, antes.EsperadoCentavos + precio), (despues.RedondeoCentavos, despues.EsperadoCentavos));

        using var alcance = servicio.Fabrica.Services.CreateScope();
        var venta = await alcance.ServiceProvider.GetRequiredService<PosDbContext>().Ventas.AsNoTracking().SingleAsync(v => v.Id == ticket.VentaId);
        Assert.Equal((precio, 0L), (venta.TotalCentavos, venta.RedondeoCentavos));
    }

    [Fact]
    public async Task Sin_conexion_tambien_se_cobra_exacto_y_el_corte_cuadra_al_subir()
    {
        var local = servicio.Fabrica.CreateClient();
        var caja = (await local.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single();
        var interruptor = new Interruptor(servicio.Fabrica.Server.CreateHandler());
        var http = new HttpClient(interruptor);
        var conexion = new ConexionCaja { Servicio = new Uri("http://localhost/"), CajaId = caja.Id };
        var contingencia = new Contingencia(new AlmacenLocal(_baseLocal), http, conexion);
        var cliente = new ClienteCaja(http, conexion, contingencia);

        await contingencia.LatidoAsync();
        var cajero = await cliente.EntrarAsync("cajero", "1111");
        var turno = await cliente.TurnoAsync(caja.Id) ?? await cliente.AbrirTurnoAsync(caja.Id, cajero.UsuarioId, 50000);
        var (codigo, precio) = await ProductoConCincuentaCentavosAsync();
        var producto = (await cliente.PorCodigoAsync(codigo, caja.SucursalId))!;

        interruptor.Caido = true;
        await contingencia.LatidoAsync();
        var ticket = await cliente.CobrarAsync(new SolicitudCobro(caja.Id, turno.Id, cajero.UsuarioId,
            [new LineaSolicitada(producto.VarianteId, producto.Presentacion.Id, 1000, producto.Descripcion)], [new CobroSolicitado(FormaPago.Efectivo, 20000)]));
        var dueno = await cliente.EntrarAsync("dueno", "3333");
        var corteLocal = await cliente.CorteXAsync(turno.Id, dueno.UsuarioId);

        interruptor.Caido = false;
        await contingencia.LatidoAsync();
        var resumen = (await local.GetFromJsonAsync<CorteDto>($"api/turnos/{turno.Id}/resumen?usuarioId={dueno.UsuarioId}"))!;

        Assert.Equal((0L, 20000 - precio), (ticket.RedondeoCentavos, ticket.CambioCentavos));
        Assert.True(corteLocal.EnContingencia);
        Assert.Equal((0, 0), (contingencia.Pendientes, contingencia.ConError));
        Assert.Equal((corteLocal.EsperadoCentavos, corteLocal.RedondeoCentavos), (resumen.EsperadoCentavos, resumen.RedondeoCentavos));
        using var alcance = servicio.Fabrica.Services.CreateScope();
        var venta = await alcance.ServiceProvider.GetRequiredService<PosDbContext>().Ventas.AsNoTracking().Include(v => v.Cobros)
            .SingleAsync(v => v.Id == ticket.VentaId);
        Assert.Equal((0L, precio), (venta.RedondeoCentavos, venta.Cobros.Single().MontoCentavos));
    }

    [Fact]
    public async Task Lo_que_una_caja_de_antes_cobro_al_peso_sin_conexion_sube_como_se_cobro_y_se_cancela_con_lo_cobrado()
    {
        // Una caja con el redondeo al peso (hasta el 2026-12-05) cobró sin conexión $12.50 en $13 y lo sube después: se guarda como se cobró,
        // para que su corte cuadre con el cajón; al cancelarla se regresa lo que entró.
        var http = servicio.Fabrica.CreateClient();
        var caja = (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single();
        var cajero = await Leer<SesionDto>(await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("cajero", "1111")));
        var encargado = await Leer<SesionDto>(await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("encargado", "2222")));
        var dueno = await Leer<SesionDto>(await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("dueno", "3333")));
        var respuesta = await http.GetAsync($"api/cajas/{caja.Id}/turno");
        var turno = respuesta.StatusCode == HttpStatusCode.NoContent
            ? await Leer<TurnoDto>(await http.PostAsJsonAsync("api/turnos", new SolicitudTurno(caja.Id, cajero.UsuarioId, 50000)))
            : await Leer<TurnoDto>(respuesta);
        var (codigo, precio) = await ProductoConCincuentaCentavosAsync();
        var producto = await Leer<ProductoVentaDto>(await http.GetAsync($"api/productos/codigo/{codigo}?sucursalId={caja.SucursalId}"));
        var paquete = (await http.GetFromJsonAsync<PaqueteContingenciaDto>($"api/cajas/{caja.Id}/paquete"))!;
        var antes = await Leer<CorteDto>(await http.GetAsync($"api/turnos/{turno.Id}/resumen?usuarioId={dueno.UsuarioId}"));
        VentaContingenciaDto DeLaCaja(int folio, long redondeo) => new(Guid.NewGuid(), caja.Id, turno.Id, cajero.UsuarioId, folio, DateTime.UtcNow,
            [new LineaContingenciaDto(producto.VarianteId, producto.Presentacion.Id, producto.Descripcion, 1000, precio)],
            [new CobroSolicitado(FormaPago.Efectivo, 20000)], RedondeoCentavos: redondeo);
        var deAntes = DeLaCaja(paquete.UltimoFolio + 1, 50);
        var deAhora = DeLaCaja(paquete.UltimoFolio + 2, 0);

        var subio = await http.PostAsJsonAsync("api/bandeja/ventas", deAntes);
        var subioExacta = await http.PostAsJsonAsync("api/bandeja/ventas", deAhora);
        var conVentas = await Leer<CorteDto>(await http.GetAsync($"api/turnos/{turno.Id}/resumen?usuarioId={dueno.UsuarioId}"));
        var cancelacion = await Leer<ComprobanteDevolucionDto>(await http.PostAsJsonAsync($"api/ventas/{deAntes.Id}/cancelacion",
            new SolicitudCancelacion(encargado.UsuarioId, caja.Id, "Se arrepintió", null)));
        var despues = await Leer<CorteDto>(await http.GetAsync($"api/turnos/{turno.Id}/resumen?usuarioId={dueno.UsuarioId}"));

        Assert.True(subio.IsSuccessStatusCode, await subio.Content.ReadAsStringAsync());
        Assert.True(subioExacta.IsSuccessStatusCode, await subioExacta.Content.ReadAsStringAsync());
        using (var alcance = servicio.Fabrica.Services.CreateScope())
        {
            var db = alcance.ServiceProvider.GetRequiredService<PosDbContext>();
            var guardadas = await db.Ventas.AsNoTracking().Include(v => v.Cobros).Where(v => v.Id == deAntes.Id || v.Id == deAhora.Id).ToListAsync();
            var vieja = guardadas.Single(v => v.Id == deAntes.Id);
            var nueva = guardadas.Single(v => v.Id == deAhora.Id);
            Assert.Equal((50L, precio + 50, 20000 - precio - 50), (vieja.RedondeoCentavos, vieja.Cobros.Single().MontoCentavos, vieja.Cobros.Single().CambioCentavos));
            Assert.Equal((0L, precio, 20000 - precio), (nueva.RedondeoCentavos, nueva.Cobros.Single().MontoCentavos, nueva.Cobros.Single().CambioCentavos));
        }
        Assert.Equal((antes.RedondeoCentavos + 50, antes.EsperadoCentavos + 2 * precio + 50), (conVentas.RedondeoCentavos, conVentas.EsperadoCentavos));
        // Se regresa lo que se cobró ($13), no el total ($12.50): en el corte, el redondeo se anula.
        Assert.Equal((precio + 50, 50L), (cancelacion.ReembolsoEfectivoCentavos, cancelacion.RedondeoCentavos));
        Assert.Equal((antes.RedondeoCentavos, antes.EsperadoCentavos + precio), (despues.RedondeoCentavos, despues.EsperadoCentavos));
    }

    [Fact]
    public async Task La_venta_en_la_escala_de_mayoreo_deja_el_ahorro_en_el_ticket_y_en_la_reimpresion()
    {
        var http = servicio.Fabrica.CreateClient();
        var caja = (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single();
        var cajero = await Leer<SesionDto>(await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("cajero", "1111")));
        var respuesta = await http.GetAsync($"api/cajas/{caja.Id}/turno");
        var turno = respuesta.StatusCode == HttpStatusCode.NoContent
            ? await Leer<TurnoDto>(await http.PostAsJsonAsync("api/turnos", new SolicitudTurno(caja.Id, cajero.UsuarioId, 50000)))
            : await Leer<TurnoDto>(respuesta);
        // Un producto por pieza con su escala de mayoreo (los datos ficticios la tienen en hojas, folders y clips).
        Guid variante, presentacion;
        long desde, menudeo, mayoreo;
        using (var alcance = servicio.Fabrica.Services.CreateScope())
        {
            var db = alcance.ServiceProvider.GetRequiredService<PosDbContext>();
            var escalas = await (from p in db.Precios
                                 join v in db.Variantes on p.VarianteId equals v.Id
                                 where p.PresentacionId == null && p.SucursalId == null && v.Activa && v.UnidadBase == UnidadBase.Pieza
                                 select new { p.VarianteId, p.CantidadMinima, p.PrecioCentavos }).ToListAsync();
            var conMayoreo = escalas.GroupBy(e => e.VarianteId).First(g => g.Count() > 1);
            var orden = conMayoreo.OrderBy(e => e.CantidadMinima.Milesimas).ToList();
            (variante, desde, menudeo, mayoreo) = (conMayoreo.Key, orden[1].CantidadMinima.Milesimas, orden[0].PrecioCentavos, orden[1].PrecioCentavos);
            presentacion = await db.Presentaciones.Where(p => p.VarianteId == variante && p.EsBase).Select(p => p.Id).SingleAsync();
        }

        var ticket = await Leer<TicketDto>(await http.PostAsJsonAsync("api/ventas", new SolicitudCobro(caja.Id, turno.Id, cajero.UsuarioId,
            [new LineaSolicitada(variante, presentacion, desde, "x")], [new CobroSolicitado(FormaPago.Efectivo, 10_000_000)])));
        var reimpreso = await Leer<TicketDto>(await http.GetAsync($"api/ventas/{ticket.VentaId}/ticket"));

        var piezas = desde / 1000;
        var linea = ticket.Lineas.Single();
        Assert.Equal(piezas * (menudeo - mayoreo), linea.AhorroMayoreoCentavos);
        Assert.Equal($"Mayoreo desde {piezas}", linea.Mayoreo);
        Assert.Equal(linea, reimpreso.Lineas.Single());
        Assert.Equal(ticket.AhorroCentavos, reimpreso.AhorroCentavos);
    }
}
