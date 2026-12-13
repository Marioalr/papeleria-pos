using System.Net.Http.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using PapeleriaPos.Datos;
using PapeleriaPos.Impresion;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Interfaz.Componentes;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Clientes;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Control;
using PapeleriaPos.Nucleo.Ventas;
using PapeleriaPos.Pruebas.Servicio;

namespace PapeleriaPos.Pruebas.Interfaz;

/// <summary>
/// Las líneas y notas del efectivo del día en pantalla, solo con teclado (A13-55):
/// «Venta de hoy» (<see cref="CorteCaja"/>) enseña «Fiado» y, cuando hay redondeo, «Redondeo de las impresiones»;
/// el corte del día (<see cref="MovimientosDelDia"/>) enseña la misma línea junto a «Efectivo»; y Reportes › Hoy › Formas de pago
/// (<see cref="Reportes"/>) aclara que ya lleva las devoluciones restadas y el efectivo sin el redondeo.
/// </summary>
public sealed class EfectivoDelDiaEnPantallaTests
{
    private sealed record Caja(ClienteCaja Cliente, CajaDto Datos, ServiceProvider Servicios, SesionDto Encargado, SesionDto Dueno);

    private static async Task<Caja> PrepararAsync(ServicioDePrueba servicio)
    {
        var conexion = new ConexionCaja { Servicio = new Uri("http://localhost/") };
        var cliente = new ClienteCaja(new HttpClient(servicio.Fabrica.Server.CreateHandler()), conexion);
        var caja = (await cliente.CajasAsync()).Single();
        conexion.CajaId = caja.Id;
        var servicios = new ServiceCollection()
            .AddSingleton(conexion)
            .AddSingleton(cliente)
            .AddSingleton<IImpresora>(new SinImpresora())
            .AddSingleton<IJSRuntime>(new PaginaQueContesta())
            .AddScoped<ModuloCaja>()
            .BuildServiceProvider();
        return new Caja(cliente, caja, servicios, await cliente.EntrarAsync("encargado", "2222"), await cliente.EntrarAsync("dueno", "3333"));
    }

    private static async Task<T> Leer<T>(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        return (await r.Content.ReadFromJsonAsync<T>())!;
    }

    private static async Task<(PantallaSinNavegador Pantalla, PantallaVenta Venta)> VentaAsync(Caja c, SesionDto quien, TurnoDto turno)
    {
        var p = new PantallaSinNavegador(c.Servicios);
        var venta = await p.AbrirAsync<PantallaVenta>(new()
        {
            [nameof(PantallaVenta.Caja)] = c.Datos,
            [nameof(PantallaVenta.Sesion)] = quien,
            [nameof(PantallaVenta.Turno)] = turno,
        });
        await p.EsperarAsync(t => t.Contains("Copia B/N"), "los rápidos");
        return (p, venta);
    }

    private static Task TeclaAsync(PantallaSinNavegador p, PantallaVenta venta, string tecla) =>
        p.Dispatcher.InvokeAsync(() => venta.Tecla(tecla, null));

    [Fact]
    public async Task Venta_de_hoy_corte_del_dia_y_reportes_muestran_fiado_redondeo_y_nota_con_teclado()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync();
        var c = await PrepararAsync(servicio);
        var http = servicio.Fabrica.CreateClient();

        // El encargado puede ver el corte del día sin ver los reportes de ventas, así que Reportes › Hoy pinta MovimientosDelDia con formas de pago.
        await c.Cliente.CambiarPermisoAsync(c.Datos.Id, c.Encargado.UsuarioId,
            new SolicitudPermisoUsuario(c.Dueno.UsuarioId, AccionControlada.CorteDelDia, NivelPermiso.Permitido, PinDeQuienEntro: "3333"));
        var encargado = await c.Cliente.EntrarAsync("encargado", "2222");

        var cliente = await Leer<ClienteRegistradoDto>(await http.PostAsJsonAsync("api/clientes",
            new SolicitudGuardarCliente(c.Dueno.UsuarioId, c.Datos.SucursalId, new ClienteRegistradoDto(Guid.Empty, "Cliente de prueba", 0, null, true))));
        await Leer<ClienteRegistradoDto>(await http.PutAsJsonAsync($"api/clientes/{cliente.Id}/credito",
            new SolicitudCreditoCliente(c.Dueno.UsuarioId, c.Datos.SucursalId, 100_000, 30)));
        var clienteId = cliente.Id;
        var turno = await c.Cliente.AbrirTurnoAsync(c.Datos.Id, c.Dueno.UsuarioId, 50_000);

        // 1. Venta en efectivo ($10.00) + devolución parcial de $4.00 más adelante.
        var efectivo = await Leer<TicketDto>(await http.PostAsJsonAsync("api/ventas", new SolicitudCobro(
            c.Datos.Id, turno.Id, c.Dueno.UsuarioId,
            [new LineaSolicitada(null, null, 2000, "Recuerdo", 500)],
            [new CobroSolicitado(FormaPago.Efectivo, 1000)])));
        // 2. Venta con tarjeta ($20.00).
        await Leer<TicketDto>(await http.PostAsJsonAsync("api/ventas", new SolicitudCobro(
            c.Datos.Id, turno.Id, c.Dueno.UsuarioId,
            [new LineaSolicitada(null, null, 1000, "Recuerdo", 2000)],
            [new CobroSolicitado(FormaPago.Tarjeta, 2000, "Aut 1")])));
        // 3. Venta fiada ($40.00).
        await Leer<TicketDto>(await http.PostAsJsonAsync("api/ventas", new SolicitudCobro(
            c.Datos.Id, turno.Id, c.Dueno.UsuarioId,
            [new LineaSolicitada(null, null, 1000, "Recuerdo", 4000)],
            [new CobroSolicitado(FormaPago.Credito, 4000)],
            ClienteId: clienteId)));

        // Sin redondeo: «Venta de hoy» ya enseña «Fiado» y no enseña «Redondeo de las impresiones».
        {
            var (p, venta) = await VentaAsync(c, c.Dueno, turno);
            await using (p)
            {
                await TeclaAsync(p, venta, "Ctrl+S");
                await p.EsperarAsync(t => t.Contains("Venta de hoy ·"), "la venta de hoy");
                var hoy = PantallaSinNavegador.Limpio((await p.PorIdAsync("salir-venta-de-hoy")).Texto);
                Assert.Contains("Vendido hoy · 3 tickets $70.00", hoy);
                Assert.Contains("Efectivo $10.00", hoy);
                Assert.Contains("Tarjeta $20.00", hoy);
                Assert.Contains("Transferencia $0.00", hoy);
                Assert.Contains("Fiado $40.00", hoy);
                Assert.DoesNotContain("Redondeo de las impresiones", hoy);
                await TeclaAsync(p, venta, "Escape");
                Assert.Empty(p.Errores);
            }
        }

        // 4. Venta con redondeo (+$0.50 en efectivo): $12.50 de venta cobrados en $13.00.
        Guid varianteId, presentacionId;
        long precioRedondeado;
        await using (var db = servicio.Base())
        {
            var candidatos = await (from pr in db.Precios
                                    join p in db.Presentaciones on pr.VarianteId equals p.VarianteId
                                    join v in db.Variantes on pr.VarianteId equals v.Id
                                    where pr.PresentacionId == null && pr.SucursalId == null && p.EsBase && v.Activa && v.UnidadBase == UnidadBase.Pieza
                                    select new { pr.VarianteId, PresentacionId = p.Id, pr.CantidadMinima, pr.PrecioCentavos }).ToListAsync();
            var elegido = candidatos.GroupBy(x => x.VarianteId)
                .Select(g => g.OrderBy(x => x.CantidadMinima.Milesimas).First())
                .First(x => x.PrecioCentavos % 100 == 50);
            (varianteId, presentacionId, precioRedondeado) = (elegido.VarianteId, elegido.PresentacionId, elegido.PrecioCentavos);
        }
        var paquete = await Leer<PaqueteContingenciaDto>(await http.GetAsync($"api/cajas/{c.Datos.Id}/paquete"));
        var conRedondeo = new VentaContingenciaDto(Ids.Nuevo(), c.Datos.Id, turno.Id, c.Dueno.UsuarioId, paquete.UltimoFolio + 1, DateTime.UtcNow,
            [new LineaContingenciaDto(varianteId, presentacionId, "Producto", 1000, precioRedondeado)],
            [new CobroSolicitado(FormaPago.Efectivo, 20_000)], RedondeoCentavos: 50);
        Assert.True((await http.PostAsJsonAsync("api/bandeja/ventas", conRedondeo)).IsSuccessStatusCode);

        // 5. Devolución en efectivo ($5.00).
        var detalleEfectivo = await Leer<VentaParaDevolverDto>(await http.GetAsync($"api/sucursales/{c.Datos.SucursalId}/ventas/folio/{efectivo.Folio}"));
        var lineaId = detalleEfectivo.Lineas.Single().LineaId;
        Assert.True((await http.PostAsJsonAsync($"api/ventas/{detalleEfectivo.Id}/devoluciones", new SolicitudDevolucion(
            c.Dueno.UsuarioId, c.Datos.Id, "Prueba", [new LineaDevolucionSolicitada(lineaId, 1000)]))).IsSuccessStatusCode);

        var esperadoVendido = 7000L + precioRedondeado;
        var esperadoEfectivo = 1000L + precioRedondeado + 50L;
        var esperadoEfectivoNeto = 1000L + precioRedondeado - 500L;

        // 1) CorteCaja («Venta de hoy»), solo con teclado (Ctrl+S y Escape).
        {
            var (p, venta) = await VentaAsync(c, c.Dueno, turno);
            await using (p)
            {
                await TeclaAsync(p, venta, "Ctrl+S");
                await p.EsperarAsync(t => t.Contains("Venta de hoy ·"), "la venta de hoy");
                var hoy = PantallaSinNavegador.Limpio((await p.PorIdAsync("salir-venta-de-hoy")).Texto);
                Assert.Contains($"Vendido hoy · 4 tickets {Formato.Dinero(esperadoVendido)}", hoy);
                Assert.Contains($"Efectivo {Formato.Dinero(esperadoEfectivo)}", hoy);
                Assert.Contains("Redondeo de las impresiones −$0.50", hoy);
                Assert.Contains("Tarjeta $20.00", hoy);
                Assert.Contains("Transferencia $0.00", hoy);
                Assert.Contains("Fiado $40.00", hoy);
                await TeclaAsync(p, venta, "Escape");
                Assert.DoesNotContain((await p.LeerAsync()).Elementos, e => e.Id == "salir-venta-de-hoy");
                Assert.Empty(p.Errores);
            }
        }

        // 2) MovimientosDelDia en Reportes › Hoy (para quien ve el corte del día sin reportes de ventas), navegando con ← / →.
        await using (var p = new PantallaSinNavegador(c.Servicios))
        {
            await p.AbrirAsync<Reportes>(new()
            {
                [nameof(Reportes.Caja)] = c.Datos,
                [nameof(Reportes.Sesion)] = encargado,
                [nameof(Reportes.Estado)] = new ReportesVistos(),
            });
            await p.EsperarElementoAsync("rep-movimientos");
            var mov = PantallaSinNavegador.Limpio((await p.PorIdAsync("rep-movimientos")).Texto);
            Assert.Contains($"Efectivo {Formato.Dinero(esperadoEfectivo)}", mov);
            Assert.Contains("Redondeo de las impresiones −$0.50", mov);
            Assert.True(mov.IndexOf("Efectivo", StringComparison.Ordinal) < mov.IndexOf("Redondeo de las impresiones", StringComparison.Ordinal));
            Assert.True(mov.IndexOf("Redondeo de las impresiones", StringComparison.Ordinal) < mov.IndexOf("Tarjeta", StringComparison.Ordinal));

            // Ayer (sin ventas) no muestra el redondeo; → regresa a hoy.
            await p.TeclaAsync("reportes", "ArrowLeft");
            await p.EsperarAsync(t => t.Contains("Es de un día que ya pasó"), "el día anterior");
            Assert.DoesNotContain("Redondeo de las impresiones", await p.TextoAsync());
            await p.TeclaAsync("reportes", "ArrowRight");
            await p.EsperarAsync(t => PantallaSinNavegador.Limpio(t).Contains("Redondeo de las impresiones −$0.50"), "hoy otra vez");
            Assert.Empty(p.Errores);
        }

        // 3) Reportes › Hoy › Formas de pago (dueño): muestra la nota y el efectivo ya sin devoluciones ni redondeo;
        //    MovimientosDelDia aquí no repite las formas de pago.
        await using (var p = new PantallaSinNavegador(c.Servicios))
        {
            await p.AbrirAsync<Reportes>(new()
            {
                [nameof(Reportes.Caja)] = c.Datos,
                [nameof(Reportes.Sesion)] = c.Dueno,
                [nameof(Reportes.Estado)] = new ReportesVistos(),
            });
            await p.EsperarElementoAsync("rep-formas");
            var formas = PantallaSinNavegador.Limpio((await p.PorIdAsync("rep-formas")).Texto);
            Assert.Contains($"Efectivo {Formato.Dinero(esperadoEfectivoNeto)}", formas);
            Assert.Equal("Ya con las devoluciones restadas; el efectivo, sin el redondeo.",
                PantallaSinNavegador.Limpio((await p.PorIdAsync("rep-formas-nota")).Texto));
            var mov = PantallaSinNavegador.Limpio((await p.PorIdAsync("rep-movimientos")).Texto);
            Assert.StartsWith("Movimientos de efectivo", mov);
            Assert.DoesNotContain("Redondeo de las impresiones", mov);

            await p.OprimirAsync(await p.PorIdAsync("rep-Semana"));
            await p.EsperarAsync(t => t.Contains("Esta semana, del ") && !t.Contains("Cargando…"), "la semana");
            Assert.Equal("Ya con las devoluciones restadas; el efectivo, sin el redondeo.",
                PantallaSinNavegador.Limpio((await p.PorIdAsync("rep-formas-nota")).Texto));
            Assert.Empty(p.Errores);
        }
    }

    [Fact]
    public async Task Movimientos_del_dia_muestra_redondeo_negativo_con_signo_positivo_y_lo_oculta_en_cero()
    {
        var servicios = new ServiceCollection().BuildServiceProvider();
        var baseDto = new CorteDelDiaDto(
            new DateOnly(2026, 10, 21), [], VendidoCentavos: 1720, Tickets: 1, EfectivoCentavos: 1700,
            TarjetaCentavos: 0, TransferenciaCentavos: 0, FiadoCentavos: 0, TransferenciasPorVerificar: 0,
            Salidas: [], EntradasCentavos: 0, Devoluciones: 0, DevolucionesCentavos: 0,
            Cancelaciones: 0, CancelacionesCentavos: 0, Abonos: 0, AbonosCentavos: 0,
            ImpresionesCentavos: 0, PorQueNoSeCierra: [], Avisos: [], Piloto: false, Cierre: null,
            RedondeoCentavos: -20);

        await using (var p = new PantallaSinNavegador(servicios))
        {
            await p.AbrirAsync<MovimientosDelDia>(new()
            {
                [nameof(MovimientosDelDia.Dia)] = baseDto,
                [nameof(MovimientosDelDia.ConFormasDePago)] = true,
                [nameof(MovimientosDelDia.Id)] = "mov-neg",
            });
            var texto = PantallaSinNavegador.Limpio((await p.PorIdAsync("mov-neg")).Texto);
            Assert.Contains("Efectivo $17.00", texto);
            Assert.Contains("Redondeo de las impresiones $0.20", texto);
            Assert.Empty(p.Errores);
        }

        await using (var p = new PantallaSinNavegador(servicios))
        {
            await p.AbrirAsync<MovimientosDelDia>(new()
            {
                [nameof(MovimientosDelDia.Dia)] = baseDto with { VendidoCentavos = 1700, RedondeoCentavos = 0 },
                [nameof(MovimientosDelDia.ConFormasDePago)] = true,
                [nameof(MovimientosDelDia.Id)] = "mov-cero",
            });
            var texto = PantallaSinNavegador.Limpio((await p.PorIdAsync("mov-cero")).Texto);
            Assert.DoesNotContain("Redondeo de las impresiones", texto);
            Assert.Empty(p.Errores);
        }
    }
}
