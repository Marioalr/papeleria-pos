using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Impresiones;
using PapeleriaPos.Impresiones.Contratos;
using PapeleriaPos.Impresiones.Pruebas.ControlPrint;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Ventas;
using static PapeleriaPos.Impresiones.Pruebas.ControlPrint.PorCobrarDePrueba;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// El canario con lo de Control Print (revisión del #287): un trabajo de su cola con un nombre que no se repite se cobra en la caja y se
/// devuelve, y el nombre no queda en nada de lo que sube al central (<see cref="CanarioDelDocumentoTests"/>). Con el Control Print falso,
/// que hace fallar la prueba si el POS le escribe.
/// </summary>
public sealed class CanarioDelDocumentoEnControlPrintTests : IAsyncLifetime
{
    private ServidorControlPrintFalso _controlPrint = null!;
    private ServicioDePrueba _servicio = null!;

    public async Task InitializeAsync()
    {
        _controlPrint = await ServidorControlPrintFalso.IniciarAsync(Codigo);
        _servicio = await ServicioDePrueba.CrearAsync(ControlPrintEnLaCajaTests.Ajustes(_controlPrint));
        ControlPrintEnLaCajaTests.SinPrisaAlCobrar(_servicio);
    }

    public async Task DisposeAsync()
    {
        await _servicio.DisposeAsync();
        await _controlPrint.DisposeAsync();
    }

    [Fact]
    public async Task El_nombre_de_un_trabajo_de_Control_Print_no_queda_en_nada_de_lo_que_sube()
    {
        var canario = Canario.Nuevo();
        _controlPrint.CambiarTrabajos(t => t.Add(Trabajo(7, Hace(5), precio: 4, documento: $"{canario} de Control Print.pdf")));
        var (http, caja, cajero, dueno) = await ApiDeImpresoras.AbrirAsync(_servicio.Fabrica);
        var turno = await ApiDeImpresoras.Leer<TurnoDto>(await http.PostAsJsonAsync("api/turnos", new SolicitudTurno(caja.Id, cajero.UsuarioId, 50000)));
        var limite = DateTime.UtcNow.AddSeconds(30);
        while ((await ApiDeImpresoras.Leer<ColaControlPrintDto>(await http.GetAsync(
            $"api/sucursales/{caja.SucursalId}/impresiones/control-print?usuarioId={cajero.UsuarioId}"))).Trabajos.All(t => t.Id != 7))
        {
            Assert.True(DateTime.UtcNow < limite, "La cola de Control Print no trajo el trabajo.");
            await Task.Delay(50);
        }

        var ticket = await ApiDeImpresoras.Leer<TicketDto>(await http.PostAsJsonAsync("api/ventas", new SolicitudCobro(caja.Id, turno.Id, cajero.UsuarioId, [],
            [new CobroSolicitado(FormaPago.Efectivo, 100000)], VentaId: Guid.NewGuid(), ImpresionesControlPrint: [new ImpresionDeControlPrintSolicitada(7, 400)])));
        await using (var db = _servicio.Base())
        {
            var linea = await db.VentasLineas.SingleAsync(l => l.VentaId == ticket.VentaId && l.EsImpresiones);
            await ApiDeImpresoras.Leer<object>(await http.PostAsJsonAsync($"api/ventas/{ticket.VentaId}/devoluciones",
                new SolicitudDevolucion(dueno.UsuarioId, caja.Id, "No eran", [new LineaDevolucionSolicitada(linea.Id, linea.Cantidad.Milesimas)])));
        }

        await using (var db = _servicio.Base())
        {
            Assert.True(await db.Set<TrabajoControlPrintCobrado>().AnyAsync(t => t.TrabajoId == 7));
            var (fugas, _) = await CanarioDelDocumentoTests.BuscarAsync(db, canario);
            Assert.True(fugas.Count == 0, "El nombre del documento de Control Print quedó en lo que sube al central: " + string.Join(", ", fugas));
        }
        Assert.Empty(_controlPrint.Escrituras);
    }
}
