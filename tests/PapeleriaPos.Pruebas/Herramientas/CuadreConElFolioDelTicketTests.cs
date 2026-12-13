using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Herramientas.Simulador;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Ventas;
using PapeleriaPos.Pruebas.Interfaz;
using PapeleriaPos.Pruebas.Servicio;

namespace PapeleriaPos.Pruebas.Herramientas;

/// <summary>
/// El cuadre del simulador con lo que hace de verdad el producto cuando el cobro pasa su plazo (auditoría 2, A3-50): la caja lo cobra
/// con su copia (folio con letra), la caja principal ya lo había guardado (folio sin letra) y, al subir, anota el folio impreso para que
/// ese folio la encuentre. Lo que busca el simulador (<see cref="SimuladorCajas.BuscarSusTicketsAsync"/>) y lo que dice el cuadre
/// (<see cref="Cuadre.Ventas"/>), sin depender de lo que tarde la PC: la respuesta del cobro se retiene, como en
/// <see cref="CobroConPlazoTests"/>.
/// </summary>
public sealed class CuadreConElFolioDelTicketTests : IDisposable
{
    private readonly string _baseLocal = Path.Combine(Path.GetTempPath(), $"caja-cuadre-folio-{Guid.NewGuid():N}.db");

    public void Dispose() => ArchivosDePrueba.BorrarBase(_baseLocal);

    [Fact]
    public async Task La_venta_que_paso_el_plazo_cuadra_con_una_nota_y_sin_el_folio_impreso_no()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync();
        await using var v = await VentaConCopia.AbrirAsync(servicio, _baseLocal);
        var turno = (await v.Cliente.TurnoAsync(v.Caja.Id))!;
        var (producto, _) = v.DosDeLaCopia();
        var ventaId = Guid.NewGuid();

        // El cobro llega a la caja principal y se guarda, pero su respuesta no llega antes del plazo (aquí, 300 ms; en la caja de
        // verdad y en el simulador, 2.5 s): la caja lo cobra con su copia, con el mismo Id.
        v.Cliente.PlazoEscritura = TimeSpan.FromMilliseconds(300);
        v.Red.CobroRetenido = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cobrado = await v.Cliente.CobrarAsync(new SolicitudCobro(v.Caja.Id, turno.Id, v.Cajero.UsuarioId,
            [new LineaSolicitada(producto.VarianteId, producto.Presentacion.Id, 1000)], [new CobroSolicitado(FormaPago.Efectivo, 10_000_000)], ventaId));
        v.Red.CobroRetenido.SetResult();
        v.Cliente.PlazoEscritura = null;
        var impreso = Folios.Leer(cobrado.Folio);
        Assert.NotNull(impreso?.Serie);
        await VentaConCopia.EsperarAsync(() =>
        {
            using var principal = servicio.Base();
            return principal.Ventas.Any(x => x.Id == ventaId);
        }, "la venta en la caja principal");
        // Sube con el mismo Id: ya estaba, y la caja principal anota el folio impreso.
        await v.Contingencia.LatidoAsync();
        Assert.Equal((0, 0), (v.Contingencia.Pendientes, v.Contingencia.ConError));

        // En el libro de la caja, como la anota la caja simulada (CajaSimulada.Registrar): cobrada con su copia, con el folio de su ticket.
        var venta = new VentaSimulada
        {
            Caja = 1, VentaId = ventaId, Folio = cobrado.Folio, Numero = impreso!.Numero, TotalCentavos = cobrado.TotalCentavos,
            EfectivoCentavos = cobrado.Cobros.Where(c => c.Forma == FormaPago.Efectivo).Sum(c => c.MontoCentavos), TarjetaCentavos = 0,
            TransferenciaCentavos = 0, EnLinea = false, YaCobrada = false, Cuando = TimeSpan.Zero, Renglones = [],
        };
        var libro = new LibroDeCaja(1, v.Caja.Nombre, turno.Id, turno.AbiertoLocal, turno.FondoCentavos, [venta], [], [], null, null, 0, 0, null, 0);
        using var http = servicio.Fabrica.CreateClient();
        var dueno = (await (await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("dueno", "3333"))).Content.ReadFromJsonAsync<SesionDto>())!;
        async Task<Revision> CuadrarAsync()
        {
            // Solo esta venta: la base de la prueba trae ventas ficticias del día en la misma caja.
            var alla = (await http.GetFromJsonAsync<VentasDeUnDiaDto>($"api/cajas/{v.Caja.Id}/ventas?usuarioId={dueno.UsuarioId}&caja={v.Caja.Id}"))!.Ventas
                .Where(x => x.Id == ventaId)
                .Select(x => new VentaDelDiaDto(x.Id, x.Folio, x.FechaLocal, x.TotalCentavos, x.Articulos, x.Cajero, x.Cancelada))
                .ToList();
            var tickets = await SimuladorCajas.BuscarSusTicketsAsync(http, null, v.Caja.SucursalId, [venta], alla);
            return Cuadre.Ventas(libro, alla, tickets);
        }

        var cuadra = await CuadrarAsync();

        Assert.True(cuadra.Bien, string.Join(" / ", cuadra.Detalles));
        Assert.Matches($@"^La venta {Regex.Escape(cobrado.Folio)} quedó en la caja principal con el folio \d+; su ticket la encuentra\.$",
            Assert.Single(cuadra.Notas));

        // Como antes de A3-50: la venta sin el folio impreso en su nota (ya pagada, la venta no deja cambiarla: directo en la base). Su
        // ticket ya no la encuentra, y el cuadre lo dice.
        await using (var db = servicio.Base())
            Assert.Equal(1, await db.Ventas.Where(x => x.Id == ventaId).ExecuteUpdateAsync(s => s.SetProperty(x => x.Nota, (string?)null)));
        var sinElFolioImpreso = await CuadrarAsync();

        Assert.False(sinElFolioImpreso.Bien);
        Assert.Empty(sinElFolioImpreso.Notas);
        Assert.EndsWith($", y su ticket {cobrado.Folio} no la encuentra.", Assert.Single(sinElFolioImpreso.Detalles));
    }
}
