using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Datos;
using PapeleriaPos.Impresiones;
using PapeleriaPos.Impresiones.Contratos;
using PapeleriaPos.Impresiones.Datos;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Control;
using PapeleriaPos.Nucleo.Telegram;
using PapeleriaPos.Nucleo.Ventas;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// El canario (revisión del PR #286, punto 7, ampliado en la del #287): unas impresiones con un nombre que no se repite pasan por todo
/// lo que les puede pasar, con lo que mandaría una caja y un agente de antes (el detalle de la autorización con el nombre, la nota con
/// el mensaje del error):
/// <list type="bullet">
/// <item>cotizarla;</item>
/// <item>cambiarle el precio con autorización y con una negada, por PIN y por Telegram;</item>
/// <item>el precio de un lote y volver al de antes;</item>
/// <item>P (el papel del inventario) y un póster;</item>
/// <item>no vendida, servicio, cobrarla y devolverla;</item>
/// <item>la bitácora de contingencia;</item>
/// <item>el historial importado de Control Print (lo cobrado en Control Print, en <see cref="CanarioDelDocumentoEnControlPrintTests"/>).</item>
/// </list>
/// Después, el nombre no aparece en ninguna columna de texto (también las que guardan texto con un convertidor) que sube al central
/// (<see cref="LoQueSubeAlCentral.Sube"/>). Una columna o un texto nuevo que lo lleve hace fallar esta prueba. El canario es corto y va al
/// principio del nombre: un nombre recortado también lo lleva. Las tarjetas del contador no llevan el nombre de ningún documento.
/// </summary>
public sealed class CanarioDelDocumentoTests(ServicioConVariasImpresoras servicio) : IClassFixture<ServicioConVariasImpresoras>
{
    [Fact]
    public async Task El_nombre_del_documento_no_queda_en_nada_de_lo_que_sube()
    {
        var canario = Canario.Nuevo();
        var (http, caja, cajero, dueno) = await ApiDeImpresoras.AbrirAsync(servicio.Fabrica);
        var ruta = $"api/sucursales/{caja.SucursalId}/impresiones";
        var ahora = DateTime.UtcNow;
        TrabajoMedidoDto Impresion(string sufijo, int minutos) => ApiDeImpresoras.Trabajo(caja, $"{canario} {sufijo}.pdf", 2, ahora.AddMinutes(minutos), null);
        var (cobrada, servicioCurp) = (Impresion("cobrada", 0), Impresion("CURP", 2));
        // Un agente de antes manda el mensaje del error en la nota, con la ruta y el nombre.
        var noVendida = Impresion("no vendida", 1) with { Nota = $@"Página 1 estimada: Could not find file 'C:\Windows\System32\spool\PRINTERS\{canario} no vendida.SPL'." };
        var (lote1, lote2) = (Impresion("lote uno", 3), Impresion("póster", 4));
        lote2 = lote2 with { Ajustes = lote2.Ajustes with { HojasDelPoster = 4 } };
        foreach (var t in new[] { cobrada, noVendida, servicioCurp, lote1, lote2 })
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

        // P (el papel del inventario), el precio de un lote y volver al precio de antes.
        Guid? papel = null;
        await using (var db = servicio.Base())
            foreach (var v in await db.Variantes.AsNoTracking().Select(v => v.Id).ToListAsync())
                if (await new RegistroCatalogo(db).PapelAsync(v) is not null)
                {
                    papel = v;
                    break;
                }
        Assert.NotNull(papel);
        await ApiDeImpresoras.Leer<ImpresionPorCobrarDto>(await http.PostAsJsonAsync($"api/impresiones/{lote1.Id}/papel",
            new SolicitudPapelImpresion(cajero.UsuarioId, papel.Value)));
        await ApiDeImpresoras.Leer<List<ImpresionPorCobrarDto>>(await http.PostAsJsonAsync($"{ruta}/precio",
            new SolicitudPrecioImpresiones(dueno.UsuarioId, [lote1.Id, lote2.Id], 2500, "lote", null, caja.Id)));
        await ApiDeImpresoras.Leer<List<ImpresionPorCobrarDto>>(await http.PostAsJsonAsync($"{ruta}/precio/volver",
            new SolicitudVolverAlPrecio(dueno.UsuarioId, [lote1.Id, lote2.Id], CajaId: caja.Id)));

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

        // Lo de contingencia llega después, cuando la impresión ya no está por cobrar: con el detalle de una caja de antes.
        var deContingencia = await http.PostAsJsonAsync("api/bandeja/bitacora", new BitacoraContingenciaDto(Guid.NewGuid(), caja.SucursalId, caja.Id,
            cajero.UsuarioId, AccionControlada.CambiarPrecio, $"Precio de «{noVendida.Documento}»: $1.00 → $2.00", nuevo, dueno.UsuarioId,
            ResultadoBitacora.Hecho, DateTime.UtcNow));
        Assert.True(deContingencia.IsSuccessStatusCode, await deContingencia.Content.ReadAsStringAsync());

        // El historial de Control Print, importado (lo que imprimió la tienda antes del POS).
        await using (var db = servicio.Base())
            await HistorialDeControlPrint.GuardarAsync(db, caja.SucursalId, [new TrabajoHistorialControlPrint
            {
                TrabajoId = Random.Shared.NextInt64(1_000_000, 9_000_000), DetectadoUtc = ahora, Documento = $"{canario} de Control Print.pdf", Pc = "CAJA1",
                Estado = "Impreso", Cobro = "Pagado", Paginas = 1, Copias = 1, Caras = 1, PrecioCentavos = 200,
            }], DateTime.UtcNow);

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
            Assert.Contains("HistorialControlPrint.Documento", dondeNoSube);
            Assert.True(fugas.Count == 0, "El nombre del documento quedó en lo que sube al central: " + string.Join(", ", fugas));
        }
    }

    /// <summary>
    /// Cada columna de texto de las tablas que viajan donde aparece el canario: las que suben (fugas) y las que no. De texto es lo que se
    /// guarda como TEXT, aunque en C# sea otra cosa (un convertidor).
    /// </summary>
    internal static async Task<(List<string> Suben, List<string> NoSuben)> BuscarAsync(PosDbContext db, string canario)
    {
        var (suben, noSuben) = (new List<string>(), new List<string>());
        foreach (var entidad in db.Model.GetEntityTypes().Where(e => LoQueSubeAlCentral.Viaja(e.ClrType)))
        {
            var tabla = entidad.GetTableName()!;
            foreach (var p in entidad.GetProperties().Where(p => string.Equals(p.GetRelationalTypeMapping().StoreType, "TEXT", StringComparison.OrdinalIgnoreCase)))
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

/// <summary>
/// Un nombre corto que no se repite: siete letras de la G a la Z, que no salen en un Guid ni en un número. Solo ASCII (revisión del
/// #296): System.Text.Json escapa lo demás (una «Ñ» queda como \u00D1), y el canario no se encontraría en DetalleJson y los otros JSON
/// que suben.
/// </summary>
internal static class Canario
{
    public static string Nuevo() => string.Concat(Enumerable.Range(0, 7).Select(_ => (char)('G' + Random.Shared.Next(20))));
}
