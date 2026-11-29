using System.Net.Http.Json;
using PapeleriaPos.Datos;
using PapeleriaPos.Impresiones;
using PapeleriaPos.Impresiones.Contratos;
using PapeleriaPos.Impresiones.Datos;
using PapeleriaPos.Impresiones.Medicion;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Ventas;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// Las copias que cuenta la impresora, de punta a punta (2026-11-28): salen en lo que falta cobrar como copias del panel y se cobran en la línea
/// «Copias», como las registradas a mano.
/// </summary>
public sealed class CopiasDetectadasApiTests(ServicioConVariasImpresoras servicio) : IClassFixture<ServicioConVariasImpresoras>
{
    [Fact]
    public async Task Las_copias_que_conto_la_impresora_se_cobran_en_su_linea()
    {
        var (http, caja, cajero, _) = await ApiDeImpresoras.AbrirAsync(servicio.Fabrica);
        var turno = (await http.GetAsync($"api/cajas/{caja.Id}/turno")) is { StatusCode: System.Net.HttpStatusCode.NoContent }
            ? await ApiDeImpresoras.Leer<TurnoDto>(await http.PostAsJsonAsync("api/turnos", new SolicitudTurno(caja.Id, cajero.UsuarioId, 50000)))
            : await http.GetFromJsonAsync<TurnoDto>($"api/cajas/{caja.Id}/turno");
        var ahora = DateTime.UtcNow.AddMinutes(-10);
        Guid impresoraId;
        await using (var db = servicio.Base())
            impresoraId = (await ImpresionesDelPos.Impresora(db).PrimeraAsync(caja.SucursalId, crear: true))!.Id;
        // Tres lecturas como las de la vigilancia: la base, 2 copias en el panel y, pasada la pausa, nada nuevo.
        foreach (var (segundos, total, copias) in new[] { (0, 5000L, 2000L), (10, 5002L, 2002L), (90, 5002L, 2002L) })
        {
            var lectura = new PrinterStatus
            {
                TakenUtc = ahora.AddSeconds(segundos), LifeCount = total, ColorCount = 100, MonoCount = total - 100, Serial = "SERIE-PRUEBA",
                CopyCount = copias, CopyColorCount = 10,
            };
            await using var db = servicio.Base();
            var impresoras = ImpresionesDelPos.Impresora(db);
            await impresoras.GuardarLecturaAsync((await impresoras.PorIdAsync(impresoraId))!, lectura);
            await new TarjetasDelContador(db, ImpresionesDelPos.Pos(db)).RevisarAsync(impresoraId, lectura, conControlPrint: false);
        }

        var porCobrar = (await http.GetFromJsonAsync<List<ImpresionPorCobrarDto>>(
            $"api/sucursales/{caja.SucursalId}/impresiones/por-cobrar?usuarioId={cajero.UsuarioId}"))!;
        var copiasDelPanel = Assert.Single(porCobrar, t => t.Pc == CopiasDetectadas.Pc);
        Assert.Equal((TipoTrabajoImpresion.Copia, "Copias del panel · 2 caras (B/N)"), (copiasDelPanel.Tipo, copiasDelPanel.Documento));

        var ticket = await ApiDeImpresoras.Leer<TicketDto>(await http.PostAsJsonAsync("api/ventas",
            new SolicitudCobro(caja.Id, turno!.Id, cajero.UsuarioId, [], [new CobroSolicitado(FormaPago.Efectivo, 100000)], Impresiones: [copiasDelPanel.Id])));
        var linea = Assert.Single(ticket.Lineas);
        Assert.Equal(LineaDeImpresiones.NombreCopias, linea.Descripcion);
        Assert.Equal(copiasDelPanel.PrecioCentavos, ticket.TotalCentavos);
    }
}
