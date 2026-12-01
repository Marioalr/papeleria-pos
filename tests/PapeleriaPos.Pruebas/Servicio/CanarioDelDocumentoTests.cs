using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Datos;
using PapeleriaPos.Impresiones;
using PapeleriaPos.Impresiones.Contratos;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Control;
using PapeleriaPos.Nucleo.Telegram;
using PapeleriaPos.Nucleo.Ventas;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// El canario (revisión del PR #286, punto 7): una impresión con un nombre que no se repite pasa por todo lo que le puede pasar
/// (cotizarla, cambiarle el precio con autorización y con una negada, pedirla por Telegram, no vendida, servicio, cobrarla y devolverla), con lo que
/// mandaría una caja de antes (el detalle de la autorización con el nombre). Después, el nombre no aparece en ninguna columna de
/// texto que sube al central (<see cref="LoQueSubeAlCentral.Sube"/>). Una columna o un texto nuevo que lo lleve hace fallar esta
/// prueba.
/// </summary>
public sealed class CanarioDelDocumentoTests(ServicioConVariasImpresoras servicio) : IClassFixture<ServicioConVariasImpresoras>
{
    [Fact]
    public async Task El_nombre_del_documento_no_queda_en_nada_de_lo_que_sube()
    {
        var canario = $"CANARIO-{Guid.NewGuid():N}";
        var (http, caja, cajero, dueno) = await ApiDeImpresoras.AbrirAsync(servicio.Fabrica);
        var ruta = $"api/sucursales/{caja.SucursalId}/impresiones";
        var ahora = DateTime.UtcNow;
        TrabajoMedidoDto Impresion(string sufijo, int minutos) => ApiDeImpresoras.Trabajo(caja, $"{canario} {sufijo}.pdf", 2, ahora.AddMinutes(minutos), null);
        var (cobrada, noVendida, servicioCurp) = (Impresion("cobrada", 0), Impresion("no vendida", 1), Impresion("CURP", 2));
        foreach (var t in new[] { cobrada, noVendida, servicioCurp })
            await ApiDeImpresoras.Leer<object>(await http.PostAsJsonAsync("api/impresiones", t));

        // Cotizarla, guardada con su documento.
        var paginas = Enumerable.Range(0, 2).Select(_ => new CoberturaPaginaDto(0, 0, 0, 0.05, 0.05, 93.5, false)).ToList();
        await ApiDeImpresoras.Leer<CotizacionDto>(await http.PostAsJsonAsync("api/impresiones/cotizar",
            new SolicitudCotizacion(caja.SucursalId, cajero.UsuarioId, paginas, new OpcionesCotizacionDto(), Id: Guid.NewGuid(),
                Documento: $"{canario} cotizada.pdf", PaginasDocumento: 2, CajaId: caja.Id)));

        // El precio, como lo pide una caja de antes: el detalle de la autorización nombra el documento. Una negada y una que sí.
        var antes = (await http.GetFromJsonAsync<List<ImpresionPorCobrarDto>>($"{ruta}/por-cobrar?usuarioId={dueno.UsuarioId}"))!
            .Single(t => t.Id == cobrada.Id).PrecioCentavos;
        var nuevo = antes + 500;
        var detalleDeAntes = $"Precio de «{cobrada.Documento}»: $1.00 → $2.00";
        Assert.False((await http.PostAsJsonAsync("api/autorizaciones", new SolicitudAutorizacion(AccionControlada.CambiarPrecio, caja.SucursalId,
            caja.Id, cajero.UsuarioId, "dueno", "0000", nuevo, detalleDeAntes))).IsSuccessStatusCode);
        var autorizacion = await ApiDeImpresoras.Leer<AutorizacionDto>(await http.PostAsJsonAsync("api/autorizaciones",
            new SolicitudAutorizacion(AccionControlada.CambiarPrecio, caja.SucursalId, caja.Id, cajero.UsuarioId, "dueno", "3333", nuevo, detalleDeAntes)));
        await ApiDeImpresoras.Leer<List<ImpresionPorCobrarDto>>(await http.PostAsJsonAsync($"{ruta}/precio",
            new SolicitudPrecioImpresiones(cajero.UsuarioId, [cobrada.Id], nuevo, "papel opalina", autorizacion.Id, caja.Id)));

        // No vendida, y otra marcada como servicio.
        var marcada = await http.PostAsJsonAsync($"api/impresiones/{noVendida.Id}/no-vendida",
            new SolicitudNoVendida(cajero.UsuarioId, MotivoNoVendida.SalioMal, null));
        Assert.True(marcada.IsSuccessStatusCode, await marcada.Content.ReadAsStringAsync());
        await ApiDeImpresoras.Leer<List<ImpresionPorCobrarDto>>(await http.PostAsJsonAsync($"{ruta}/servicio",
            new SolicitudServicioImpresion(cajero.UsuarioId, [servicioCurp.Id], "curp", null, 1000)));

        // Cobrarla y devolverla.
        var turno = (await http.GetAsync($"api/cajas/{caja.Id}/turno")) is { StatusCode: HttpStatusCode.NoContent }
            ? await ApiDeImpresoras.Leer<TurnoDto>(await http.PostAsJsonAsync("api/turnos", new SolicitudTurno(caja.Id, cajero.UsuarioId, 50000)))
            : (await http.GetFromJsonAsync<TurnoDto>($"api/cajas/{caja.Id}/turno"))!;
        var ticket = await ApiDeImpresoras.Leer<TicketDto>(await http.PostAsJsonAsync("api/ventas",
            new SolicitudCobro(caja.Id, turno.Id, cajero.UsuarioId, [], [new CobroSolicitado(FormaPago.Efectivo, 100000)],
                Impresiones: [cobrada.Id, servicioCurp.Id])));
        await using (var db = servicio.Base())
        {
            var linea = await db.VentasLineas.Where(l => l.VentaId == ticket.VentaId && l.Descripcion == "Impresiones").SingleAsync();
            await ApiDeImpresoras.Leer<object>(await http.PostAsJsonAsync($"api/ventas/{ticket.VentaId}/devoluciones",
                new SolicitudDevolucion(dueno.UsuarioId, caja.Id, "Salió mal", [new LineaDevolucionSolicitada(linea.Id, linea.Cantidad.Milesimas)])));
        }

        // Por Telegram (en pausa, pero el código está): la caja de antes manda el mismo detalle; una se aprueba y otra se rechaza.
        await using (var db = servicio.Base())
        {
            var chat = new ChatTelegram { UsuarioId = dueno.UsuarioId, ChatId = 8_286_287, VinculadoUtc = DateTime.UtcNow };
            db.ChatsTelegram.Add(chat);
            await db.SaveChangesAsync();
            try
            {
                var telegram = new ServicioTelegram(db);
                foreach (var aprobar in new[] { true, false })
                {
                    var solicitud = await telegram.PedirAsync(AccionControlada.CambiarPrecio, caja.SucursalId, caja.Id, cajero.UsuarioId, nuevo, detalleDeAntes);
                    await telegram.ResponderAsync(solicitud.Id, chat.ChatId, aprobar);
                }
            }
            finally
            {
                chat.Activo = false;
                await db.SaveChangesAsync();
            }
        }

        await using (var db = servicio.Base())
        {
            var (fugas, dondeNoSube) = await BuscarAsync(db, canario);
            // El canario sí se escribió (en lo que no sube): si no, la prueba no probaría nada.
            Assert.Contains("TrabajosImpresion.Documento", dondeNoSube);
            Assert.Contains("CotizacionesImpresion.Documento", dondeNoSube);
            Assert.True(fugas.Count == 0, "El nombre del documento quedó en lo que sube al central: " + string.Join(", ", fugas));
        }
    }

    /// <summary>Cada columna de texto de las tablas que viajan donde aparece el canario: las que suben (fugas) y las que no.</summary>
    private static async Task<(List<string> Suben, List<string> NoSuben)> BuscarAsync(PosDbContext db, string canario)
    {
        var (suben, noSuben) = (new List<string>(), new List<string>());
        foreach (var entidad in db.Model.GetEntityTypes().Where(e => LoQueSubeAlCentral.Viaja(e.ClrType)))
        {
            var tabla = entidad.GetTableName()!;
            foreach (var p in entidad.GetProperties().Where(p => p.ClrType == typeof(string)))
            {
                var sql = $"SELECT count(*) AS \"Value\" FROM \"{tabla}\" WHERE instr(\"{p.GetColumnName()}\", {{0}}) > 0";
                if (await db.Database.SqlQueryRaw<long>(sql, canario).SingleAsync() == 0)
                    continue;
                (LoQueSubeAlCentral.Sube(entidad.ClrType, p.Name) ? suben : noSuben).Add($"{tabla}.{p.GetColumnName()}");
            }
        }
        return (suben, noSuben);
    }
}
