using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Impresion;
using PapeleriaPos.Nucleo.Avisos;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Ventas;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// Las transferencias por verificar en la lista y en el «!» (auditoría 2, A13-01), y lo que dice el comprobante de devolver lo pagado por
/// transferencia (decisión D4 del dueño, 2026-12-03), por la API como la usa la caja.
/// </summary>
public class TransferenciasYDevolucionesApiTests(ServicioDePrueba servicio) : IClassFixture<ServicioDePrueba>
{
    private async Task<(HttpClient Http, CajaDto Caja, SesionDto Cajero, SesionDto Encargado, SesionDto Dueno, TurnoDto Turno)> PrepararAsync()
    {
        var http = servicio.Fabrica.CreateClient();
        var caja = (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single();
        async Task<SesionDto> Entrar(string usuario, string pin) =>
            (await (await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada(usuario, pin))).Content.ReadFromJsonAsync<SesionDto>())!;
        var cajero = await Entrar("cajero", "1111");
        var respuesta = await http.GetAsync($"api/cajas/{caja.Id}/turno");
        var turno = respuesta.StatusCode == HttpStatusCode.NoContent
            ? (await (await http.PostAsJsonAsync("api/turnos", new SolicitudTurno(caja.Id, cajero.UsuarioId, 0))).Content.ReadFromJsonAsync<TurnoDto>())!
            : (await respuesta.Content.ReadFromJsonAsync<TurnoDto>())!;
        return (http, caja, cajero, await Entrar("encargado", "2222"), await Entrar("dueno", "3333"), turno);
    }

    /// <summary>Una venta de <paramref name="monto"/> por transferencia, con una referencia que solo ella tiene.</summary>
    private static async Task<(TicketDto Ticket, string Referencia)> VenderPorTransferenciaAsync(HttpClient http, CajaDto caja, SesionDto cajero, TurnoDto turno,
        long monto)
    {
        var referencia = $"REF-{Guid.NewGuid():N}"[..14];
        var respuesta = await http.PostAsJsonAsync("api/ventas", new SolicitudCobro(caja.Id, turno.Id, cajero.UsuarioId,
            [new LineaSolicitada(null, null, 1000, "Recuerdo", monto)], [new CobroSolicitado(FormaPago.Transferencia, monto, referencia)]));
        Assert.True(respuesta.IsSuccessStatusCode, await respuesta.Content.ReadAsStringAsync());
        return ((await respuesta.Content.ReadFromJsonAsync<TicketDto>())!, referencia);
    }

    /// <summary>Como si la venta se hubiera cobrado hace <paramref name="dias"/> días (lo que hizo la auditoría en su base ficticia).</summary>
    private async Task RecorrerAsync(string referencia, int dias)
    {
        await using var db = servicio.Base();
        var ventaId = await db.Cobros.Where(c => c.Referencia == referencia).Select(c => c.VentaId).SingleAsync();
        var venta = await db.Ventas.SingleAsync(v => v.Id == ventaId);
        db.Entry(venta).Property(v => v.PagadaUtc).CurrentValue = venta.PagadaUtc!.Value.AddDays(-dias);
        await db.SaveChangesAsync();
    }

    private static async Task<List<TransferenciaDto>> TransferenciasAsync(HttpClient http, CajaDto caja) =>
        await http.GetFromJsonAsync<List<TransferenciaDto>>($"api/sucursales/{caja.SucursalId}/transferencias") ?? [];

    private static async Task VerificarAsync(HttpClient http, TransferenciaDto t, SesionDto quien, bool llego)
    {
        var respuesta = await http.PostAsJsonAsync($"api/cobros/{t.CobroId}/verificacion", new SolicitudVerificacion(quien.UsuarioId, llego));
        Assert.True(respuesta.IsSuccessStatusCode, await respuesta.Content.ReadAsStringAsync());
    }

    /// <summary>
    /// Una transferencia que nadie verificó en más de 30 días sigue en «Verificar transferencias», antes que las nuevas. Una ya revisada de
    /// hace más de 30 días ya no sale.
    /// </summary>
    [Fact]
    public async Task Una_transferencia_por_verificar_de_hace_mas_de_30_dias_sigue_en_la_lista()
    {
        var (http, caja, cajero, encargado, _, turno) = await PrepararAsync();
        var (vieja, deLaVieja) = await VenderPorTransferenciaAsync(http, caja, cajero, turno, 4100);
        var (revisada, deLaRevisada) = await VenderPorTransferenciaAsync(http, caja, cajero, turno, 4200);
        await VerificarAsync(http, (await TransferenciasAsync(http, caja)).Single(t => t.Referencia == deLaRevisada), encargado, llego: true);
        var (_, deLaNueva) = await VenderPorTransferenciaAsync(http, caja, cajero, turno, 4300);
        await RecorrerAsync(deLaVieja, 31);
        await RecorrerAsync(deLaRevisada, 31);

        var lista = await TransferenciasAsync(http, caja);

        var porVerificar = lista.Where(t => t.Verificacion == Verificacion.PorVerificar).Select(t => t.Referencia).ToList();
        Assert.Contains(deLaVieja, porVerificar);
        Assert.True(porVerificar.IndexOf(deLaVieja) < porVerificar.IndexOf(deLaNueva), "la más vieja va primero");
        Assert.DoesNotContain(lista, t => t.Referencia == deLaRevisada);
        Assert.NotEqual(vieja.Folio, revisada.Folio);
        // Que no se quede por verificar para las demás pruebas.
        foreach (var t in lista.Where(t => t.Referencia == deLaVieja || t.Referencia == deLaNueva))
            await VerificarAsync(http, t, encargado, llego: true);
    }

    /// <summary>
    /// Una transferencia lleva más de 2 días sin verificar: el «!» de la caja lo dice. Al verificarla, el aviso se quita solo.
    /// </summary>
    [Fact]
    public async Task A_los_2_dias_sin_verificar_la_caja_avisa_y_al_verificarla_se_quita()
    {
        var (http, caja, cajero, encargado, _, turno) = await PrepararAsync();
        var (_, referencia) = await VenderPorTransferenciaAsync(http, caja, cajero, turno, 4400);
        async Task<List<AvisoDto>> Avisos() =>
            (await http.GetFromJsonAsync<List<AvisoDto>>($"api/sucursales/{caja.SucursalId}/avisos?cajaId={caja.Id}") ?? [])
            .Where(a => a.Modulo == ModulosDeAvisos.Transferencias.Clave).ToList();
        Assert.Empty(await Avisos());

        await RecorrerAsync(referencia, 3);
        var aviso = Assert.Single(await Avisos());
        await VerificarAsync(http, (await TransferenciasAsync(http, caja)).Single(t => t.Referencia == referencia), encargado, llego: true);

        Assert.Equal(NivelAviso.Atencion, aviso.Nivel);
        Assert.Contains("sin verificar", aviso.Titulo);
        Assert.Empty(await Avisos());
    }

    /// <summary>
    /// Se devuelve lo que llegó por transferencia: el comprobante dice que se regresa por transferencia y que del cajón no sale nada.
    /// </summary>
    [Fact]
    public async Task El_comprobante_dice_lo_que_se_regresa_por_transferencia()
    {
        var (http, caja, cajero, encargado, dueno, turno) = await PrepararAsync();
        var (ticket, referencia) = await VenderPorTransferenciaAsync(http, caja, cajero, turno, 4500);
        await VerificarAsync(http, (await TransferenciasAsync(http, caja)).Single(t => t.Referencia == referencia), encargado, llego: true);
        var venta = (await http.GetFromJsonAsync<VentaParaDevolverDto>($"api/sucursales/{caja.SucursalId}/ventas/folio/{ticket.Folio}"))!;

        var respuesta = await http.PostAsJsonAsync($"api/ventas/{venta.Id}/devoluciones",
            new SolicitudDevolucion(dueno.UsuarioId, caja.Id, "No le sirvió", [new LineaDevolucionSolicitada(venta.Lineas.Single().LineaId, 1000)]));

        Assert.Equal((4500L, 0L, (IReadOnlyList<string>?)null), (venta.TransferenciaCentavos, venta.NoLlegoCentavos, venta.VerificanTransferencias));
        var comprobante = (await respuesta.Content.ReadFromJsonAsync<ComprobanteDevolucionDto>())!;
        Assert.Equal((0L, 4500L), (comprobante.ReembolsoEfectivoCentavos, comprobante.CobradoSinEfectivoCentavos));
        Assert.Contains("Se regresa por transferencia", TicketTexto.Generar(DisenoComprobante.Devolucion(comprobante)));
        var despues = (await http.GetFromJsonAsync<VentaParaDevolverDto>($"api/sucursales/{caja.SucursalId}/ventas/folio/{ticket.Folio}"))!;
        Assert.Equal(4500, despues.DevueltoCentavos);
    }

    /// <summary>
    /// Al cancelar un ticket cuya transferencia se rechazó, el comprobante no dice que se regrese por su medio: nunca llegó. Y la cuenta del
    /// turno de la caja no la resta otra vez: el corte ya no la contaba.
    /// </summary>
    [Fact]
    public async Task Cancelar_con_la_transferencia_rechazada_no_la_regresa_por_su_medio()
    {
        var (http, caja, cajero, encargado, dueno, turno) = await PrepararAsync();
        var (ticket, referencia) = await VenderPorTransferenciaAsync(http, caja, cajero, turno, 4600);
        await VerificarAsync(http, (await TransferenciasAsync(http, caja)).Single(t => t.Referencia == referencia), encargado, llego: false);
        var venta = (await http.GetFromJsonAsync<VentaParaDevolverDto>($"api/sucursales/{caja.SucursalId}/ventas/folio/{ticket.Folio}"))!;

        var respuesta = await http.PostAsJsonAsync($"api/ventas/{venta.Id}/cancelacion", new SolicitudCancelacion(dueno.UsuarioId, caja.Id, "Se equivocó"));

        var comprobante = (await respuesta.Content.ReadFromJsonAsync<ComprobanteDevolucionDto>())!;
        Assert.Equal((0L, 0L, 0L), (comprobante.ReembolsoEfectivoCentavos, comprobante.CobradoSinEfectivoCentavos, comprobante.TransferenciaCentavos));
        Assert.Equal(4600, comprobante.NoLlegoCentavos);
        Assert.Equal(4600, venta.NoLlegoCentavos);
    }

    /// <summary>Con la transferencia por verificar, la ventana sabe quiénes autorizan regresarla: quienes verifican transferencias.</summary>
    [Fact]
    public async Task Con_la_transferencia_por_verificar_la_ventana_sabe_quien_autoriza()
    {
        var (http, caja, cajero, encargado, _, turno) = await PrepararAsync();
        var (ticket, referencia) = await VenderPorTransferenciaAsync(http, caja, cajero, turno, 4700);

        var venta = (await http.GetFromJsonAsync<VentaParaDevolverDto>($"api/sucursales/{caja.SucursalId}/ventas/folio/{ticket.Folio}"))!;
        var sinAutorizacion = await http.PostAsJsonAsync($"api/ventas/{venta.Id}/devoluciones",
            new SolicitudDevolucion(cajero.UsuarioId, caja.Id, "No le sirvió", [new LineaDevolucionSolicitada(venta.Lineas.Single().LineaId, 1000)]));

        Assert.Contains("encargado", venta.VerificanTransferencias!);
        Assert.DoesNotContain("cajero", venta.VerificanTransferencias!);
        Assert.Equal(HttpStatusCode.Forbidden, sinAutorizacion.StatusCode);
        var error = (await sinAutorizacion.Content.ReadFromJsonAsync<ErrorDto>())!;
        Assert.Equal("requiere-autorizacion", error.Codigo);
        Assert.Contains("verifica transferencias", error.Mensaje);
        await VerificarAsync(http, (await TransferenciasAsync(http, caja)).Single(t => t.Referencia == referencia), encargado, llego: true);
    }
}
