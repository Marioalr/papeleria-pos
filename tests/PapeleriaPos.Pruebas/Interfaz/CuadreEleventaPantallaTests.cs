using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using PapeleriaPos.Datos;
using PapeleriaPos.Impresion;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Interfaz.Componentes;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Historico;
using PapeleriaPos.Nucleo.Ventas;
using PapeleriaPos.Pruebas.Servicio;

namespace PapeleriaPos.Pruebas.Interfaz;

/// <summary>
/// Pantalla sin navegador (Reportes › Hoy, CorteCaja y el ticket impreso) para «Cobrado en eleventa» (A9-56) y
/// «Cuadre con eleventa» (A11-56), y su flujo solo con teclado.
/// </summary>
public sealed class CuadreEleventaPantallaTests
{
    private sealed class ConsultaPrueba(Func<IReadOnlyCollection<int>, LecturaCuadreEleventa> responder) : IConsultaCuadreEleventa
    {
        public bool PuenteEscribiendo => true;

        public Task<LecturaCuadreEleventa> LeerTicketsAsync(IReadOnlyCollection<int> ticketIds, CancellationToken ct = default) =>
            Task.FromResult(responder(ticketIds));
    }

    private sealed record Caja(ClienteCaja Cliente, CajaDto Datos, ServiceProvider Servicios, SesionDto Cajero, SesionDto Dueno);

    private static async Task<Caja> PrepararAsync(ServicioDePrueba servicio, IConsultaCuadreEleventa consulta, string? turnoPropio = null)
    {
        var fabrica = servicio.Fabrica.WithWebHostBuilder(b =>
        {
            b.UseSetting("Eleventa:Escribir", "true");
            b.UseSetting("Eleventa:Activo", "false");
            if (turnoPropio is not null)
                b.UseSetting("Eleventa:TurnoPropio", turnoPropio);
            b.ConfigureServices(s => s.AddSingleton(consulta));
        });
        var conexion = new ConexionCaja { Servicio = new Uri("http://localhost/") };
        var cliente = new ClienteCaja(new HttpClient(fabrica.Server.CreateHandler()), conexion);
        var caja = (await cliente.CajasAsync()).Single();
        conexion.CajaId = caja.Id;
        var servicios = new ServiceCollection()
            .AddSingleton(conexion)
            .AddSingleton(cliente)
            .AddSingleton<IImpresora>(new SinImpresora())
            .AddSingleton<IJSRuntime>(new PaginaQueContesta())
            .AddScoped<ModuloCaja>()
            .BuildServiceProvider();
        return new Caja(cliente, caja, servicios,
            await cliente.EntrarAsync("cajero", "1111"),
            await cliente.EntrarAsync("dueno", "3333"));
    }

    private static DateOnly Hoy => DateOnly.FromDateTime(HoraMexico.ALocal(DateTime.UtcNow));

    private static DateTime Marca(DateTime fechaUtc)
    {
        var local = HoraMexico.ALocal(fechaUtc);
        return new DateTime(local.Ticks - local.Ticks % 1000);
    }

    [Fact]
    public async Task Reportes_y_impresion_muestran_cobrado_en_eleventa_y_cuadre_y_navegan_con_teclado()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync();
        DateTime? creadaUtc = null;
        var consulta = new ConsultaPrueba(_ => new LecturaCuadreEleventa(
            creadaUtc is { } cUtc
                ? new Dictionary<int, TicketEnEleventaParaCuadre> { [701] = new(701, 901, 15000L, false, Marca(cUtc)) }
                : new Dictionary<int, TicketEnEleventaParaCuadre>(),
            PuenteEscribiendo: true));
        var c = await PrepararAsync(servicio, consulta);

        var turno = await c.Cliente.AbrirTurnoAsync(c.Datos.Id, c.Cajero.UsuarioId, 50000);
        using var http = servicio.Fabrica.CreateClient();
        var ventaResp = await http.PostAsJsonAsync("api/ventas", new SolicitudCobro(c.Datos.Id, turno.Id, c.Cajero.UsuarioId,
                [new LineaSolicitada(null, null, 1000, "Recuerdo", 15000)],
                [new CobroSolicitado(FormaPago.Efectivo, 15000)]));
        Assert.True(ventaResp.IsSuccessStatusCode);
        var ticket = (await ventaResp.Content.ReadFromJsonAsync<TicketDto>())!;

        var hoy = Hoy;
        var mediodia = HoraMexico.AUtc(hoy.ToDateTime(new TimeOnly(12, 0)));
        await using (var db = servicio.Base())
        {
            var venta = db.Ventas.Single(v => v.Id == ticket.VentaId);
            creadaUtc = venta.CreadaUtc;
            db.EnviosAEleventa.Add(new EnvioAEleventa
            {
                Tipo = TipoEnvioEleventa.Venta,
                VentaId = venta.Id,
                Estado = EstadoEnvioEleventa.Enviada,
                CreadoUtc = venta.CreadaUtc,
                EnviadaUtc = venta.CreadaUtc,
                TicketEleventa = 701,
                FolioEleventa = 901,
            });
            db.HistorialesDeEleventa.Add(new HistorialDeEleventa
            {
                SucursalId = c.Datos.SucursalId,
                CompletoDesdeUtc = mediodia.AddDays(-7),
                HastaUtc = HoraMexico.AUtc(hoy.AddDays(1).ToDateTime(TimeOnly.MinValue)),
                ActualizadoUtc = mediodia,
            });
            db.VentasHistoricas.Add(new VentaHistorica
            {
                SucursalId = c.Datos.SucursalId,
                FolioOrigen = "EL-1",
                FechaUtc = mediodia,
                TotalCentavos = 23500L,
            });
            await db.SaveChangesAsync();
        }

        await using var p = new PantallaSinNavegador(c.Servicios);
        await p.AbrirAsync<Reportes>(new()
        {
            [nameof(Reportes.Caja)] = c.Datos,
            [nameof(Reportes.Sesion)] = c.Dueno,
            [nameof(Reportes.Estado)] = new ReportesVistos(),
        });
        await p.EsperarElementoAsync("rep-eleventa");
        await p.EsperarAsync(t => !t.Contains("Cargando…"), "el reporte completo");

        var bloque = PantallaSinNavegador.Limpio((await p.PorIdAsync("rep-eleventa")).Texto);
        Assert.Contains("Cobrado en eleventa · 1 ticket", bloque);
        Assert.Contains("$235.00", bloque);
        Assert.Contains("Cuadre con eleventa", bloque);
        Assert.Contains("Cuadra", bloque);

        // Imprimir el corte del día incluye ambos renglones.
        await p.OprimirAsync(await p.PorIdAsync("rep-imprimir-corte"));
        var impreso = (await p.EsperarElementoAsync("corte-dia-impreso")).Texto;
        Assert.Contains("Cobrado en eleventa (1)", impreso);
        Assert.Contains("Cuadre con eleventa", impreso);

        // Navegación solo teclado: ← va al día anterior y → regresa al de hoy sin errores.
        await p.TeclaAsync("reportes", "ArrowLeft");
        await p.EsperarAsync(t => t.Contains(TextosDeReportes.TituloDeHoy(hoy.AddDays(-1), hoy)) && !t.Contains("Cargando"), "día anterior");
        await p.TeclaAsync("reportes", "ArrowRight");
        await p.EsperarAsync(t => t.Contains(TextosDeReportes.TituloDeHoy(hoy, hoy)) && !t.Contains("Cargando"), "regreso a hoy");
        Assert.NotNull(await p.PorIdAsync("rep-eleventa"));
        Assert.Empty(p.Errores);
    }

    [Fact]
    public async Task CorteCaja_muestra_cobrado_en_eleventa_y_diferencias_en_VentaDeHoy_y_cierra_con_teclado()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync();
        // TurnoPropio permite cerrar el turno aquí mostrando VentaDeHoy y operando el corte solo con teclado.
        var consulta = new ConsultaPrueba(_ => new LecturaCuadreEleventa(
            new Dictionary<int, TicketEnEleventaParaCuadre>(), PuenteEscribiendo: true));
        var c = await PrepararAsync(servicio, consulta, turnoPropio: "true");
        var turno = await c.Cliente.AbrirTurnoAsync(c.Datos.Id, c.Cajero.UsuarioId, 50000);

        await using (var db = servicio.Base())
        {
            var venta = new PapeleriaPos.Nucleo.Ventas.Venta
            {
                SucursalId = c.Datos.SucursalId,
                CajaId = c.Datos.Id,
                TurnoId = turno.Id,
                CajeroId = c.Cajero.UsuarioId,
                Serie = "A",
                CreadaUtc = DateTime.UtcNow,
            };
            venta.AgregarArticuloComun("Copia especial", 10000, Cantidad.Piezas(1));
            venta.Pagar(1, [new CobroSolicitado(FormaPago.Efectivo, 10000)], DateTime.UtcNow);
            db.Ventas.Add(venta);
            db.EnviosAEleventa.Add(new EnvioAEleventa
            {
                Tipo = TipoEnvioEleventa.Venta,
                VentaId = venta.Id,
                Estado = EstadoEnvioEleventa.Enviada,
                CreadoUtc = venta.CreadaUtc,
                EnviadaUtc = venta.CreadaUtc,
                TicketEleventa = 999,
                FolioEleventa = 999,
            });
            var hoy = Hoy;
            db.HistorialesDeEleventa.Add(new HistorialDeEleventa
            {
                SucursalId = c.Datos.SucursalId,
                CompletoDesdeUtc = HoraMexico.AUtc(hoy.AddDays(-1).ToDateTime(TimeOnly.MinValue)),
                HastaUtc = HoraMexico.AUtc(hoy.AddDays(1).ToDateTime(TimeOnly.MinValue)),
                ActualizadoUtc = DateTime.UtcNow,
            });
            db.VentasHistoricas.Add(new VentaHistorica
            {
                SucursalId = c.Datos.SucursalId,
                FolioOrigen = "EL-2",
                FechaUtc = HoraMexico.AUtc(hoy.ToDateTime(new TimeOnly(11, 0))),
                TotalCentavos = 18000L,
            });
            await db.SaveChangesAsync();
        }

        await using var p = new PantallaSinNavegador(c.Servicios);
        await p.AbrirAsync<CorteCaja>(new()
        {
            [nameof(CorteCaja.Turno)] = turno,
            [nameof(CorteCaja.Sesion)] = c.Dueno,
            [nameof(CorteCaja.Caja)] = c.Datos.Nombre,
        });
        await p.EsperarElementoAsync("salir-cobrado-eleventa");
        await p.EsperarElementoAsync("salir-cuadre-eleventa");

        var cobrado = PantallaSinNavegador.Limpio((await p.PorIdAsync("salir-cobrado-eleventa")).Texto);
        var cuadre = PantallaSinNavegador.Limpio((await p.PorIdAsync("salir-cuadre-eleventa")).Texto);
        var detalle = PantallaSinNavegador.Limpio((await p.PorIdAsync("salir-cuadre-eleventa-detalle")).Texto);
        Assert.Contains("$180.00", cobrado);
        Assert.Contains("Diferencias", cuadre);
        Assert.Contains("1 diferencia con eleventa", detalle);

        // Flujo solo teclado: escribe contado, Enter pide PIN, escribe PIN, Enter cierra el turno sin bloquear.
        await p.EscribirAsync("corte-contado", "600");
        await p.TeclaAsync("corte-contado", "Enter");
        await p.EsperarElementoAsync("corte-pin");
        await p.EscribirAsync("corte-pin", "3333");
        await p.TeclaAsync("corte-pin", "Enter");
        await p.EsperarAsync(t => t.Contains("cerrado"), "cierre del turno");
        Assert.Empty(p.Errores);
    }
}
