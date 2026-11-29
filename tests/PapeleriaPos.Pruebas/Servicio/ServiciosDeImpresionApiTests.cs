using System.Net.Http.Json;
using ClosedXML.Excel;
using PapeleriaPos.Impresiones;
using PapeleriaPos.Impresiones.Contratos;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Ventas;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// Marcar impresiones como servicio, por la API (2026-11-28; docs/propuestas/servicios-en-las-impresiones.md). El dueño: «vamos a dejar todo
/// exactamente como ahora»: el ticket dice «Impresiones» (con lo que se cobró), y el servicio solo se anota para el Excel de Reportes ›
/// Impresiones por período, junto con lo que se reconoce por el nombre del historial de Control Print.
/// </summary>
public sealed class ServiciosDeImpresionApiTests(ServicioConVariasImpresoras servicio) : IClassFixture<ServicioConVariasImpresoras>
{
    [Fact]
    public async Task Se_marca_se_cobra_como_impresiones_y_sale_en_el_Excel_con_el_historial_de_Control_Print()
    {
        var (http, caja, cajero, dueno) = await ApiDeImpresoras.AbrirAsync(servicio.Fabrica);
        var turno = (await http.GetAsync($"api/cajas/{caja.Id}/turno")) is { StatusCode: System.Net.HttpStatusCode.NoContent }
            ? await ApiDeImpresoras.Leer<TurnoDto>(await http.PostAsJsonAsync("api/turnos", new SolicitudTurno(caja.Id, cajero.UsuarioId, 50000)))
            : await http.GetFromJsonAsync<TurnoDto>($"api/cajas/{caja.Id}/turno");
        var ahora = DateTime.UtcNow;
        var curp = ApiDeImpresoras.Trabajo(caja, "curp_GOMA800101HPLRRN09.pdf", 1, ahora, null);
        var cita = ApiDeImpresoras.Trabajo(caja, "Microsoft Word - Documento1", 2, ahora, null);
        await ApiDeImpresoras.Leer<object>(await http.PostAsJsonAsync("api/impresiones", curp));
        await ApiDeImpresoras.Leer<object>(await http.PostAsJsonAsync("api/impresiones", cita));
        var ruta = $"api/sucursales/{caja.SucursalId}/impresiones";

        // Las opciones: los que se reconocen y «otro», al final.
        var opciones = (await http.GetFromJsonAsync<List<OpcionServicioDto>>($"{ruta}/servicios"))!;
        Assert.Equal("curp", opciones[0].Clave);
        Assert.Equal(("otro", "Otro servicio"), (opciones[^1].Clave, opciones[^1].Nombre));

        var marcadas = await ApiDeImpresoras.Leer<List<ImpresionPorCobrarDto>>(await http.PostAsJsonAsync($"{ruta}/servicio",
            new SolicitudServicioImpresion(cajero.UsuarioId, [cita.Id], "otro", "registro de cita", 3500)));
        var marcada = Assert.Single(marcadas);
        Assert.Equal(3500, marcada.PrecioCentavos);
        Assert.Equal(("Otro servicio", "registro de cita", 3500L, 1), (marcada.Servicio!.Nombre, marcada.Servicio.Nota, marcada.Servicio.CobradoCentavos,
            marcada.Servicio.Impresiones));
        var porCobrar = (await http.GetFromJsonAsync<List<ImpresionPorCobrarDto>>($"{ruta}/por-cobrar?usuarioId={cajero.UsuarioId}"))!;
        Assert.Equal("registro de cita", porCobrar.Single(t => t.Id == cita.Id).Servicio!.Nota);
        Assert.Null(porCobrar.Single(t => t.Id == curp.Id).Servicio);
        var precioCurp = porCobrar.Single(t => t.Id == curp.Id).PrecioCentavos;

        // Se cobra como siempre: una línea «Impresiones», con lo que se cobró por el servicio.
        var ticket = await ApiDeImpresoras.Leer<TicketDto>(await http.PostAsJsonAsync("api/ventas",
            new SolicitudCobro(caja.Id, turno!.Id, cajero.UsuarioId, [], [new CobroSolicitado(FormaPago.Efectivo, 100000)], Impresiones: [curp.Id, cita.Id])));
        var linea = Assert.Single(ticket.Lineas);
        Assert.Equal("Impresiones", linea.Descripcion);
        Assert.Equal(3500 + precioCurp, ticket.TotalCentavos);
        // Ya cobrada, el servicio no se quita.
        Assert.False((await http.PostAsync($"{ruta}/servicio/{marcada.Servicio.Id}/quitar", null)).IsSuccessStatusCode);

        // El historial de Control Print, para el concentrado (como lo deja importar-historial-control-print).
        await using (var db = servicio.Base())
        {
            await PapeleriaPos.Impresiones.Datos.HistorialDeControlPrint.GuardarAsync(db, caja.SucursalId,
            [
                new TrabajoHistorialControlPrint { TrabajoId = 1, DetectadoUtc = ahora, Documento = "recibo_cfe (3).pdf", Pc = "PRINCIPAL", Estado = "Impreso",
                    Caras = 1, PrecioCentavos = 300, CostoCentavos = 60, Cobro = "PorCobrar" },
                new TrabajoHistorialControlPrint { TrabajoId = 2, DetectadoUtc = ahora, Documento = "recibo_cfe (4).pdf", Pc = "PRINCIPAL", Estado = "Cancelado",
                    Caras = 1, PrecioCentavos = 300, CostoCentavos = 60, Cobro = "PorCobrar" },
            ], ahora);
        }

        var excel = await http.GetAsync($"api/cajas/{caja.Id}/reportes/impresiones/excel?usuarioId={dueno.UsuarioId}");
        Assert.True(excel.IsSuccessStatusCode, await excel.Content.ReadAsStringAsync());
        using var libro = new XLWorkbook(new MemoryStream(await excel.Content.ReadAsByteArrayAsync()));
        var servicios = libro.Worksheet("Servicios").Table("TablaServicios").DataRange.Rows().ToList();
        var renglon = Assert.Single(servicios, r => r.Field("Nota").GetString() == "registro de cita");
        Assert.Equal(("Otro servicio", 35m, 2), (renglon.Field("Servicio").GetString(), renglon.Field("Se cobró").GetValue<decimal>(),
            renglon.Field("Caras").GetValue<int>()));
        Assert.Equal("Cobrada", renglon.Field("Cobro").GetString());
        var reconocidos = libro.Worksheet("Servicios reconocidos").Table("TablaReconocidos").DataRange.Rows().ToList();
        Assert.Contains(reconocidos, r => r.Field("Servicio").GetString() == "CURP" && r.Field("De dónde").GetString() == "POS");
        // Lo cancelado de Control Print no cuenta.
        var recibos = Assert.Single(reconocidos, r => r.Field("Servicio").GetString() == "Recibo de CFE" && r.Field("De dónde").GetString() == "Control Print");
        Assert.Equal(1, recibos.Field("Impresiones").GetValue<int>());
    }
}
