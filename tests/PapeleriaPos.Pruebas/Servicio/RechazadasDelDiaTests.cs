using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Ventas;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// Las transferencias rechazadas en el corte del día (auditoría 2, A13-05): cuentan el día en que se rechazaron, de ventas y de abonos de
/// cualquier día. El día de la venta o del abono ya se cortó y no cambia: el abono rechazado sigue en sus «Abonos».
/// </summary>
public sealed class RechazadasDelDiaTests
{
    private static async Task<T> Leer<T>(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        return (await r.Content.ReadFromJsonAsync<T>())!;
    }

    [Fact]
    public async Task La_rechazada_cuenta_el_dia_del_rechazo_y_el_dia_de_la_venta_no_cambia()
    {
        var hoy = await LejosDeLaMedianoche.HoyAsync();
        await using var servicio = await ServicioDePrueba.CrearAsync();
        var http = servicio.Fabrica.CreateClient();
        var caja = (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single();
        async Task<SesionDto> Entrar(string usuario, string pin) => await Leer<SesionDto>(await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada(usuario, pin)));
        var (cajero, encargado, dueno) = (await Entrar("cajero", "1111"), await Entrar("encargado", "2222"), await Entrar("dueno", "3333"));
        var turno = await Leer<TurnoDto>(await http.PostAsJsonAsync("api/turnos", new SolicitudTurno(caja.Id, cajero.UsuarioId, 50000)));

        // Una venta de $300 por transferencia y un abono de $500 por transferencia de un cliente que debía $800.
        var venta = await Leer<TicketDto>(await http.PostAsJsonAsync("api/ventas", new SolicitudCobro(caja.Id, turno.Id, cajero.UsuarioId,
            [new LineaSolicitada(null, null, 1000, "Recuerdo", 30000)], [new CobroSolicitado(FormaPago.Transferencia, 30000, "REF-1")])));
        var cliente = await Leer<ClienteRegistradoDto>(await http.PostAsJsonAsync("api/clientes",
            new SolicitudGuardarCliente(encargado.UsuarioId, caja.SucursalId, new ClienteRegistradoDto(Guid.Empty, "Cliente de prueba", 0, null, true))));
        await Leer<ClienteRegistradoDto>(await http.PutAsJsonAsync($"api/clientes/{cliente.Id}/credito",
            new SolicitudCreditoCliente(dueno.UsuarioId, caja.SucursalId, 100000, 30)));
        await Leer<CuentaClienteDto>(await http.PostAsJsonAsync($"api/clientes/{cliente.Id}/ajustes",
            new SolicitudAjusteCredito(Ids.Nuevo(), dueno.UsuarioId, caja.SucursalId, 80000, "Saldo inicial de la libreta", null)));
        var abono = await Leer<ComprobanteAbonoDto>(await http.PostAsJsonAsync("api/abonos", new SolicitudAbono(Ids.Nuevo(), caja.Id, turno.Id,
            cajero.UsuarioId, cliente.Id, FormaPago.Transferencia, 50000, 0, "REF-2")));

        // Todo eso fue ayer, a horas fijas: la prueba no depende de la hora en que corre.
        var ayer = hoy.AddDays(-1);
        DateTime A(int hora) => HoraMexico.AUtc(ayer.ToDateTime(new TimeOnly(hora, 0)));
        await using (var db = servicio.Base())
        {
            (await db.Turnos.SingleAsync(t => t.Id == turno.Id)).AbiertoUtc = A(10);
            var deAyer = await db.Ventas.SingleAsync(v => v.Id == venta.VentaId);
            deAyer.CreadaUtc = A(12);
            db.Entry(deAyer).Property(v => v.PagadaUtc).CurrentValue = A(12);
            (await db.Abonos.SingleAsync(a => a.Id == abono.AbonoId)).FechaUtc = A(13);
            await db.SaveChangesAsync();
        }
        async Task<CorteDelDiaDto> CorteAsync(DateOnly fecha) => await Leer<CorteDelDiaDto>(await http.GetAsync(
            $"api/cajas/{caja.Id}/corte-del-dia?usuarioId={dueno.UsuarioId}&fecha={fecha.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)}"));
        static (long, long, int, int, long, int, long) Cuenta(CorteDelDiaDto d) => (d.VendidoCentavos, d.TransferenciaCentavos,
            d.TransferenciasPorVerificar, d.Abonos, d.AbonosCentavos, d.TransferenciasRechazadas, d.TransferenciasRechazadasCentavos);
        var antes = await CorteAsync(ayer);

        // Hoy el encargado las rechaza: no llegaron.
        var transferencias = (await http.GetFromJsonAsync<List<TransferenciaDto>>($"api/sucursales/{caja.SucursalId}/transferencias"))!;
        Assert.Equal(2, transferencias.Count);
        foreach (var t in transferencias)
            Assert.True((await http.PostAsJsonAsync(t.EsAbono ? $"api/abonos/{t.CobroId}/verificacion" : $"api/cobros/{t.CobroId}/verificacion",
                new SolicitudVerificacion(encargado.UsuarioId, false))).IsSuccessStatusCode);

        // El corte de ayer sigue con lo vendido, la transferencia y el abono; ya no las tiene por verificar (se verificaron) ni las cuenta como
        // rechazadas: eso va hoy, el día del rechazo, con las dos (la venta y el abono).
        Assert.Equal((30000L, 30000L, 2, 1, 50000L, 0, 0L), Cuenta(antes));
        Assert.Equal((30000L, 30000L, 0, 1, 50000L, 0, 0L), Cuenta(await CorteAsync(ayer)));
        Assert.Equal((0L, 0L, 0, 0, 0L, 2, 80000L), Cuenta(await CorteAsync(hoy)));
    }
}
