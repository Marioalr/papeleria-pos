using System.Net;
using System.Net.Http.Json;
using PapeleriaPos.Impresiones.Contratos;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Ventas;
using PapeleriaPos.Servicio;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// Las impresiones en el celular (2026-11-28; docs/celular-como-caja.md, paso 13), con su llave: leer lo que falta cobrar sin costos, llevarlas
/// al cotizar, cobrar y mandar, con las mismas revisiones que la caja (409 si ya no están por cobrar), la marca en F2 («en el ticket de») que
/// solo avisa, y el estado de cada una para que la app avise lo que ya se había cobrado o se cobró después.
/// </summary>
public sealed class ImpresionesDelCelularTests
{
    private static async Task<T> Leer<T>(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        return (await r.Content.ReadFromJsonAsync<T>())!;
    }

    private sealed record Tienda(ServicioDePrueba Servicio, HttpClient Principal, CajaDto Caja, SesionDto Encargado, HttpClient Celular, Guid CelularId)
        : IAsyncDisposable
    {
        public async ValueTask DisposeAsync() => await Servicio.DisposeAsync();

        public string Ruta(string resto) => $"api/cajas/{CelularId}/{resto}";

        /// <summary>Una impresión por cobrar, como la manda el agente de la caja.</summary>
        public async Task<ImpresionPorCobrarDto> ImpresionAsync(string documento, int paginas = 2)
        {
            var trabajo = ApiDeImpresoras.Trabajo(Caja, documento, paginas, DateTime.UtcNow, null);
            await Leer<object>(await Principal.PostAsJsonAsync("api/impresiones", trabajo));
            return (await Principal.GetFromJsonAsync<List<ImpresionPorCobrarDto>>(
                $"api/sucursales/{Caja.SucursalId}/impresiones/por-cobrar?usuarioId={Encargado.UsuarioId}"))!.Single(i => i.Id == trabajo.Id);
        }
    }

    private static async Task<Tienda> TiendaAsync()
    {
        var servicio = await ServicioDePrueba.CrearAsync();
        var principal = servicio.Fabrica.CreateClient();
        var caja = (await principal.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single();
        var encargado = await Leer<SesionDto>(await principal.PostAsJsonAsync("api/sesion", new SolicitudEntrada("encargado", "2222")));
        await Leer<TurnoDto>(await principal.PostAsJsonAsync("api/turnos", new SolicitudTurno(caja.Id, encargado.UsuarioId, 50000)));
        var celular = servicio.Fabrica.CreateClient();
        var alta = await Leer<AltaCajaDto>(await celular.PostAsJsonAsync("api/alta?tipo=celular",
            new SolicitudAltaCaja("dueno", "3333", caja.SucursalId, null, "Celular de Luis", "CEL", "Pixel 8")));
        celular.DefaultRequestHeaders.Add(ClienteCaja.EncabezadoLlave, alta.Llave);
        return new Tienda(servicio, principal, caja, encargado, celular, alta.Caja.Id);
    }

    private static SolicitudCobroDelCelular Cobro(Guid id, IReadOnlyList<Guid> impresiones, long recibido, long? visto = null) =>
        new(id, [], [new CobroSolicitado(FormaPago.Efectivo, recibido)], TotalVisto: visto, Imprimir: false, Impresiones: impresiones);

    [Fact]
    public async Task Las_lee_sin_costos_las_cotiza_las_cobra_y_la_segunda_vez_no_pasa()
    {
        await using var t = await TiendaAsync();
        var tesis = await t.ImpresionAsync("Tesis.pdf");
        var otra = await t.ImpresionAsync("Constancia.pdf", 1);

        // Sin la llave del celular, no.
        Assert.Equal(HttpStatusCode.Unauthorized, (await t.Servicio.Fabrica.CreateClient().GetAsync(t.Ruta("impresiones"))).StatusCode);

        // Lo que falta cobrar, como F2, sin costos; con la misma firma, 204.
        var lista = await Leer<ImpresionesParaElCelularDto>(await t.Celular.GetAsync(t.Ruta("impresiones")));
        Assert.Equal(["Constancia.pdf", "Tesis.pdf"], lista.DeLaSucursal.Select(i => i.Documento).Order());
        Assert.All(lista.DeLaSucursal, i => Assert.Null(i.Costo));
        Assert.False(lista.ControlPrint.Configurado);
        Assert.Equal(HttpStatusCode.NoContent, (await t.Celular.GetAsync(t.Ruta($"impresiones?firma={lista.Firma}"))).StatusCode);
        var cuantas = await Leer<CuantasImpresionesDelCelularDto>(await t.Celular.GetAsync(t.Ruta("impresiones/cuantas")));
        Assert.Equal((2, lista.Firma), (cuantas.DeLaSucursal, cuantas.Firma));

        // Cotizar solo con impresiones: su línea, al precio del servicio, sin redondear; con el Id del ticket, F2 la marca.
        var ticket = Guid.NewGuid();
        var cotizada = await Leer<CotizacionDelCelularDto>(await t.Celular.PostAsJsonAsync(t.Ruta("cotizar"),
            new SolicitudCobroDelCelular(ticket, [], Impresiones: [tesis.Id])));
        var linea = Assert.Single(cotizada.Lineas);
        Assert.True(linea.Impresiones);
        Assert.False(linea.ArticuloComun);
        Assert.Equal((tesis.PrecioCentavos, tesis.PrecioCentavos), (cotizada.TotalCentavos, cotizada.ImpresionesCentavos));
        var enF2 = (await t.Principal.GetFromJsonAsync<List<ImpresionPorCobrarDto>>(
            $"api/sucursales/{t.Caja.SucursalId}/impresiones/por-cobrar?usuarioId={t.Encargado.UsuarioId}"))!;
        Assert.Equal("Celular de Luis", enF2.Single(i => i.Id == tesis.Id).EnTicketDe);
        Assert.Null(enF2.Single(i => i.Id == otra.Id).EnTicketDe);
        // La marca cambia la firma: el celular (y F2) vuelven a leer.
        Assert.NotEqual(lista.Firma, (await Leer<ImpresionesParaElCelularDto>(await t.Celular.GetAsync(t.Ruta("impresiones")))).Firma);

        // Cobrarla: en el turno de la caja, con su línea; se quita la marca.
        var cobrada = await Leer<CobroDelCelularDto>(await t.Celular.PostAsJsonAsync(t.Ruta("cobrar"), Cobro(ticket, [tesis.Id], 10000, cotizada.TotalCentavos)));
        Assert.Equal(tesis.PrecioCentavos, cobrada.TotalCentavos);
        Assert.Contains(cobrada.Ticket!.Lineas, l => l.Descripcion.StartsWith("Impresiones", StringComparison.Ordinal));
        enF2 = (await t.Principal.GetFromJsonAsync<List<ImpresionPorCobrarDto>>(
            $"api/sucursales/{t.Caja.SucursalId}/impresiones/por-cobrar?usuarioId={t.Encargado.UsuarioId}"))!;
        Assert.DoesNotContain(enF2, i => i.Id == tesis.Id);

        // Otro ticket con la misma: 409 «impresiones» con qué quitar, y nada se cobra.
        var segunda = await t.Celular.PostAsJsonAsync(t.Ruta("cobrar"), Cobro(Guid.NewGuid(), [tesis.Id, otra.Id], 10000));
        Assert.Equal(HttpStatusCode.Conflict, segunda.StatusCode);
        var cambio = (await segunda.Content.ReadFromJsonAsync<ImpresionesAlCobrarDto>())!;
        Assert.Equal("impresiones", cambio.Codigo);
        Assert.Equal([tesis.Id], cambio.Quitar);
        Assert.Equal("«Tesis.pdf» ya no está por cobrar: quítala del ticket.", cambio.Mensaje);
        // Cotizar también lo dice.
        Assert.Equal(HttpStatusCode.Conflict, (await t.Celular.PostAsJsonAsync(t.Ruta("cotizar"),
            new SolicitudCobroDelCelular(Guid.Empty, [], Impresiones: [tesis.Id]))).StatusCode);

        // El estado de cada una, para que la app avise: la cobrada con su folio y su caja; la otra, por cobrar; una que no existe, «no-esta».
        var estados = await Leer<List<EstadoDeImpresionDto>>(await t.Celular.GetAsync(t.Ruta($"impresiones/estado?ids={tesis.Id},{otra.Id},{Guid.NewGuid()}")));
        Assert.Equal(["cobrada", "por-cobrar", "no-esta"], estados.Select(e => e.Estado));
        Assert.Equal((cobrada.Id, cobrada.Folio, cobrada.Caja), (estados[0].VentaId, estados[0].Folio, estados[0].Caja));
    }

    [Fact]
    public async Task Al_mandarla_la_caja_la_recibe_con_su_ticket()
    {
        await using var t = await TiendaAsync();
        var tesis = await t.ImpresionAsync("Tesis.pdf");
        // La caja con la venta abierta escucha.
        await Leer<List<TicketRecibidoDto>>(await t.Principal.GetAsync($"api/cajas/{t.Caja.Id}/recibidos?esperan=0&atiende={t.Encargado.UsuarioId}"));
        var id = Guid.NewGuid();
        var mandando = t.Celular.PostAsJsonAsync(t.Ruta("mandar"), new SolicitudMandarTicket(id, t.Caja.Id, [], Impresiones: [tesis.Id]));

        TicketRecibidoDto? llego = null;
        for (var i = 0; i < 200 && llego is null; i++)
        {
            var pendientes = await Leer<List<TicketRecibidoDto>>(await t.Principal.GetAsync($"api/cajas/{t.Caja.Id}/recibidos?esperan=0&atiende={t.Encargado.UsuarioId}"));
            llego = pendientes.FirstOrDefault(p => p.Id == id);
            if (llego is null)
                await Task.Delay(25);
        }
        Assert.NotNull(llego);
        Assert.Equal([tesis.Id], llego!.Impresiones!);
        Assert.Equal(tesis.PrecioCentavos, llego.TotalCentavos);
        Assert.Empty(llego.Lineas);
        Assert.True((await t.Principal.PostAsJsonAsync($"api/cajas/{t.Caja.Id}/recibidos", new SolicitudRecibidos([id]))).IsSuccessStatusCode);
        var mandado = await Leer<TicketMandadoDto>(await mandando);
        Assert.Equal((tesis.PrecioCentavos, true), (mandado.TotalCentavos, mandado.Recibido));
        // Va marcada en F2.
        var enF2 = (await t.Principal.GetFromJsonAsync<List<ImpresionPorCobrarDto>>(
            $"api/sucursales/{t.Caja.SucursalId}/impresiones/por-cobrar?usuarioId={t.Encargado.UsuarioId}"))!;
        Assert.Equal("Celular de Luis", enF2.Single(i => i.Id == tesis.Id).EnTicketDe);
    }
}
