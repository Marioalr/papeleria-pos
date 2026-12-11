using System.Net.Http.Json;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Impresiones.Contratos;
using PapeleriaPos.Interfaz.Componentes;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Turnos;
using PapeleriaPos.Nucleo.Ventas;
using PapeleriaPos.Pruebas.Servicio;

namespace PapeleriaPos.Pruebas.Interfaz;

/// <summary>
/// Las tres respuestas de teclado del dueño (2026-12-11), con la venta de verdad y sin oprimir botones: F1 y F2 cobran solo si al
/// cobro se entró con F12 en ese ticket; Esc en el cobro quita también la tarjeta, la transferencia o el crédito; y «Salir» avisa
/// las impresiones por cobrar de toda la sucursal, sin detener el corte. Cada prueba con su propio servicio.
/// </summary>
public sealed class CobroConTecladoTests : IDisposable
{
    private readonly string _baseLocal = Path.Combine(Path.GetTempPath(), $"caja-cobro-teclado-{Guid.NewGuid():N}.db");

    public void Dispose() => ArchivosDePrueba.BorrarBase(_baseLocal);

    private static Task Tecla(VentaConCopia v, string tecla, string? texto = null) => v.Pantalla.Dispatcher.InvokeAsync(() => v.Venta.Tecla(tecla, texto));

    private static async Task<string> Texto(VentaConCopia v) => PantallaSinNavegador.Limpio(await v.Pantalla.TextoAsync());

    /// <summary>El cursor llega a «Pagó con» sin F12, con un clic o con Tab: solo su «onfocus».</summary>
    private static async Task SinF12EnPagoConAsync(VentaConCopia v) =>
        await v.Pantalla.DispararAsync(await v.Pantalla.PorIdAsync("pago-nuevo"), "onfocus", new FocusEventArgs { Type = "focus" });

    private static async Task<int> CobradasAsync(ServicioDePrueba servicio)
    {
        using var db = servicio.Base();
        return await db.Ventas.CountAsync(x => x.PagadaUtc != null);
    }

    /// <summary>Espera (con su límite) a que haya <paramref name="cuantas"/> ventas cobradas en la base.</summary>
    private static async Task EsperarCobradasAsync(ServicioDePrueba servicio, int cuantas)
    {
        var limite = DateTime.UtcNow.AddSeconds(20);
        while (await CobradasAsync(servicio) < cuantas)
        {
            Assert.True(DateTime.UtcNow < limite, $"No llegaron las {cuantas} ventas cobradas.");
            await Task.Delay(50);
        }
    }

    /// <summary>El ticket sigue con su renglón y nada se cobró.</summary>
    private static async Task SinCobrarAsync(VentaConCopia v, ServicioDePrueba servicio, int cobradasAntes)
    {
        Assert.Single(await VentaConCopia.RenglonesAsync(v.Pantalla));
        Assert.Equal(cobradasAntes, await CobradasAsync(servicio));
    }

    // ── F1 y F2 en el cobro ─────────────────────────────────────────────────

    [Fact]
    public async Task F1_y_F2_cobran_solo_si_al_cobro_se_entro_con_F12_en_ese_ticket()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync();
        // El dueño tiene «Cobrar sin imprimir el ticket»: con F12, F2 en el cobro vende sin ticket.
        await using var v = await VentaConCopia.AbrirAsync(servicio, _baseLocal, quien: ("dueno", "3333"));
        var (a, _) = v.DosDeLaCopia();
        await v.EscanearAsync(a.Codigo!);

        // Al cobro sin F12: F1 no cobra y dice cómo se cobra; F2 abre las impresiones, como fuera del cobro.
        await SinF12EnPagoConAsync(v);
        await Tecla(v, "F1-cobro", "");
        await SinCobrarAsync(v, servicio, 0);
        Assert.Contains("F1 y F2 cobran después de F12. Aquí, Enter cobra.", await Texto(v));
        await Tecla(v, "F2-cobro", "");
        await v.Pantalla.EsperarElementoAsync("imp-agrandar");
        await Tecla(v, "Escape");
        Assert.DoesNotContain((await v.Pantalla.LeerAsync()).Elementos, e => e.Id == "imp-agrandar");
        await SinCobrarAsync(v, servicio, 0);

        // Con F12 (caja.js ya pasó el cursor a «Pagó con»), F1 cobra con ticket.
        await Tecla(v, "F12-pago", "");
        await Tecla(v, "F1-cobro", "");
        await EsperarCobradasAsync(servicio, 1);

        // El siguiente cliente: el F12 del ticket de antes ya no cuenta.
        await v.EscanearAsync(a.Codigo!);
        await SinF12EnPagoConAsync(v);
        await Tecla(v, "F1-cobro", "");
        await SinCobrarAsync(v, servicio, 1);

        // F12 y Esc: Esc deja el cobro, y F1 ya no cobra.
        await Tecla(v, "F12-pago", "");
        await Tecla(v, "Escape");
        await SinF12EnPagoConAsync(v);
        await Tecla(v, "F1-cobro", "");
        await SinCobrarAsync(v, servicio, 1);

        // F12 y luego F6: en el ticket nuevo, F1 no cobra.
        await Tecla(v, "F12-pago", "");
        await Tecla(v, "F6", "");
        await Tecla(v, "Escape");
        await v.EscanearAsync(a.Codigo!);
        await SinF12EnPagoConAsync(v);
        await Tecla(v, "F1-cobro", "");
        await SinCobrarAsync(v, servicio, 1);

        // En ese mismo ticket, con F12, F2 vende sin imprimir el ticket.
        await Tecla(v, "F12-pago", "");
        await Tecla(v, "F2-cobro", "");
        await EsperarCobradasAsync(servicio, 2);
        using (var db = servicio.Base())
            Assert.True((await db.Ventas.AsNoTracking().OrderByDescending(x => x.PagadaUtc).FirstAsync()).TicketSinImprimir);
        Assert.Equal(2, await CobradasAsync(servicio));
        Assert.Empty(v.Pantalla.Errores);
    }

    [Fact]
    public async Task F1_y_F2_dejan_de_cobrar_al_salir_del_cobro_o_llegar_a_otro_campo_sin_F12()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync();
        await using var v = await VentaConCopia.AbrirAsync(servicio, _baseLocal, quien: ("dueno", "3333"));
        var (a, b) = v.DosDeLaCopia();
        await v.EscanearAsync(a.Codigo!);

        // Sin F12, llegar al botón «Cobrar» o a «Tarjeta» con Tab o clic no convierte F1 ni F2 en teclas de cobro.
        await v.Pantalla.DispararAsync(await v.Pantalla.PorIdAsync("cobrar-nuevo"), "onfocus", new FocusEventArgs { Type = "focus" });
        await Tecla(v, "F1-cobro", "");
        await SinCobrarAsync(v, servicio, 0);
        Assert.Contains("F1 y F2 cobran después de F12. Aquí, Enter cobra.", await Texto(v));
        await Tecla(v, "F2-cobro", "");
        await v.Pantalla.EsperarElementoAsync("imp-agrandar");
        await Tecla(v, "Escape");

        // F12 y luego volver al cuadro de captura: el F12 de antes se olvida.
        await Tecla(v, "F12-pago", "");
        await v.Pantalla.DispararAsync(await v.Pantalla.PorIdAsync("codigo"), "onfocus", new FocusEventArgs { Type = "focus" });
        await SinF12EnPagoConAsync(v);
        await Tecla(v, "F1-cobro", "");
        await SinCobrarAsync(v, servicio, 0);

        // F12 y abrir y cerrar un panel (Ctrl+L): al regresar al cobro con clic o Tab, F1 y F2 ya no cobran.
        await Tecla(v, "F12-pago", "");
        await Tecla(v, "Ctrl+L", "");
        await v.Pantalla.EsperarAsync(t => t.Contains("Cliente del ticket"), "el panel de clientes");
        await Tecla(v, "Escape");
        await SinF12EnPagoConAsync(v);
        await Tecla(v, "F2-cobro", "");
        await v.Pantalla.EsperarElementoAsync("imp-agrandar");
        await Tecla(v, "Escape");
        await SinCobrarAsync(v, servicio, 0);

        // F12 e ir a Productos (F3) y regresar (F1): también se olvida.
        await Tecla(v, "F12-pago", "");
        await Tecla(v, "F3", "");
        await Tecla(v, "F1", "");
        await SinF12EnPagoConAsync(v);
        await Tecla(v, "F1-cobro", "");
        await SinCobrarAsync(v, servicio, 0);

        // F12 y escanear otro producto con el cursor en el cobro: regresa a la captura y olvida el F12.
        await Tecla(v, "F12-pago", "");
        await v.Pantalla.Dispatcher.InvokeAsync(() => v.Venta.EscaneoEnPago(b.Codigo!));
        await v.Pantalla.EsperarAsync(t => t.Contains(b.Descripcion), "el segundo producto en el ticket");
        await SinF12EnPagoConAsync(v);
        await Tecla(v, "F1-cobro", "");
        Assert.Equal(0, await CobradasAsync(servicio));

        // Ya con el cursor en «Pagó con», F12 sí cobra.
        await Tecla(v, "F12", "");
        await EsperarCobradasAsync(servicio, 1);
        Assert.Empty(v.Pantalla.Errores);
    }

    // ── Esc en el cobro ─────────────────────────────────────────────────────

    [Fact]
    public async Task Esc_en_el_cobro_quita_tambien_la_tarjeta_la_transferencia_y_el_credito()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync();
        await using var v = await VentaConCopia.AbrirAsync(servicio, _baseLocal, quien: ("dueno", "3333"));
        // Un cliente con crédito, para que Alt+C agregue su renglón.
        var cliente = await v.Cliente.GuardarClienteAsync(new SolicitudGuardarCliente(v.Cajero.UsuarioId, v.Caja.SucursalId,
            new ClienteRegistradoDto(Guid.Empty, "Escuela del cobro", 0, null, true)));
        var http = servicio.Fabrica.CreateClient();
        await ApiDeImpresoras.Leer<ClienteRegistradoDto>(await http.PutAsJsonAsync($"api/clientes/{cliente.Id}/credito",
            new SolicitudCreditoCliente(v.Cajero.UsuarioId, v.Caja.SucursalId, 100_000, 30)));
        var (a, _) = v.DosDeLaCopia();
        await v.EscanearAsync(a.Codigo!);
        await Tecla(v, "Ctrl+L", "");
        await v.Pantalla.EsperarAsync(t => t.Contains("Escuela del cobro"), "la lista de clientes");
        await v.Pantalla.OprimirAsync(await v.Pantalla.ElementoAsync(e => e.Etiqueta == "tr" && e.Texto.Contains("Escuela del cobro"), "el cliente"));
        await v.Pantalla.EsperarAsync(t => t.Contains("Cliente: Escuela del cobro"), "el cliente en el ticket");

        foreach (var (tecla, renglon) in new[] { ("Alt+T", "Tarjeta (terminal)"), ("Alt+R", "Transferencia"), ("Alt+C", "A crédito de") })
        {
            await Tecla(v, "F12-pago", "");
            await Tecla(v, tecla);
            Assert.Contains(renglon, await Texto(v));
            await v.Pantalla.PorIdAsync("pago-monto-0");

            await Tecla(v, "Escape");
            Assert.DoesNotContain(renglon, await Texto(v));
            Assert.DoesNotContain((await v.Pantalla.LeerAsync()).Elementos, e => e.Id == "pago-monto-0");
        }

        // El siguiente F12 empieza en blanco: Enter cobra todo en efectivo, sin lo que se quitó.
        await Tecla(v, "F12-pago", "");
        await Tecla(v, "Enter-cobro");
        await EsperarCobradasAsync(servicio, 1);
        using var db = servicio.Base();
        var venta = await db.Ventas.Include(x => x.Cobros).AsNoTracking().SingleAsync(x => x.PagadaUtc != null);
        Assert.Equal(FormaPago.Efectivo, Assert.Single(venta.Cobros).Forma);
        Assert.Empty(v.Pantalla.Errores);
    }

    [Fact]
    public async Task Esc_en_el_cobro_quita_varias_formas_juntas_y_espera_si_la_nota_esta_abierta()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync();
        await using var v = await VentaConCopia.AbrirAsync(servicio, _baseLocal);
        var (a, _) = v.DosDeLaCopia();
        await v.EscanearAsync("5*" + a.Codigo!);

        // Tarjeta por una parte y transferencia por el resto, más la nota abierta (F4).
        await Tecla(v, "F12-pago", "");
        await Tecla(v, "Alt+T");
        await v.Pantalla.EscribirAsync("pago-monto-0", "1.00");
        await Tecla(v, "Alt+R");
        await v.Pantalla.PorIdAsync("pago-monto-1");
        await Tecla(v, "F4-cobro");
        await v.Pantalla.EsperarElementoAsync("nota-ticket");

        // El primer Esc solo cierra la nota; el segundo sale del cobro y quita las dos formas.
        await Tecla(v, "Escape");
        Assert.DoesNotContain((await v.Pantalla.LeerAsync()).Elementos, e => e.Id == "nota-ticket");
        Assert.Contains("Tarjeta (terminal)", await Texto(v));
        Assert.Contains("Transferencia", await Texto(v));

        await Tecla(v, "Escape");
        Assert.DoesNotContain("Tarjeta (terminal)", await Texto(v));
        Assert.DoesNotContain("Transferencia", await Texto(v));
        await v.Pantalla.PorIdAsync("pago-nuevo");

        await Tecla(v, "F12-pago", "");
        await Tecla(v, "Enter-cobro");
        await EsperarCobradasAsync(servicio, 1);
        using var db = servicio.Base();
        var venta = await db.Ventas.Include(x => x.Cobros).AsNoTracking().SingleAsync(x => x.PagadaUtc != null);
        Assert.Equal(FormaPago.Efectivo, Assert.Single(venta.Cobros).Forma);
        Assert.Empty(v.Pantalla.Errores);
    }

    // ── «Salir» y las impresiones por cobrar ────────────────────────────────

    [Fact]
    public async Task Salir_avisa_las_impresiones_por_cobrar_de_toda_la_sucursal_sin_detener_el_corte()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync();
        await using var v = await VentaConCopia.AbrirAsync(servicio, _baseLocal);
        // Una impresión de esta caja y otra de otra caja de la misma sucursal.
        var otraCaja = new Caja { SucursalId = v.Caja.SucursalId, Nombre = "Caja de las copias", Serie = "Q" };
        using (var db = servicio.Base())
        {
            db.Cajas.Add(otraCaja);
            await db.SaveChangesAsync();
        }
        var http = servicio.Fabrica.CreateClient();
        var deEsta = ApiDeImpresoras.Trabajo(v.Caja, "Salir de esta caja.pdf", 2, DateTime.UtcNow.AddMinutes(-5), null);
        var deOtra = ApiDeImpresoras.Trabajo(v.Caja, "Salir de la otra caja.pdf", 1, DateTime.UtcNow, null) with { CajaId = otraCaja.Id, Pc = "OTRA-PC" };
        await ApiDeImpresoras.Leer<object>(await http.PostAsJsonAsync("api/impresiones", deEsta));
        await ApiDeImpresoras.Leer<object>(await http.PostAsJsonAsync("api/impresiones", deOtra));

        // Ctrl+S abre «Salir» ya; la cuenta de la sucursal llega enseguida, con las dos.
        await Tecla(v, "Ctrl+S");
        await v.Pantalla.EsperarElementoAsync("corte-contado");
        var aviso = await v.Pantalla.EsperarElementoAsync("salir-impresiones");
        Assert.Equal("Quedan 2 impresiones por cobrar en la sucursal, de todas las PC (F2). El turno se puede cerrar igual.",
            PantallaSinNavegador.Limpio(aviso.Texto));

        // No detiene el corte: lo contado, Enter, el PIN y Enter cierran el turno, y el aviso se va con él.
        await v.Pantalla.EscribirAsync("corte-contado", "500");
        await v.Pantalla.TeclaAsync("corte-contado", "Enter");
        await v.Pantalla.EsperarElementoAsync("corte-pin");
        await v.Pantalla.EscribirAsync("corte-pin", "1111");
        await v.Pantalla.TeclaAsync("corte-pin", "Enter");
        await v.Pantalla.EsperarAsync(t => t.Contains("Turno de Cajero de prueba cerrado"), "el turno cerrado");
        Assert.Null(await v.Cliente.TurnoAsync(v.Caja.Id));
        Assert.DoesNotContain((await v.Pantalla.LeerAsync()).Elementos, e => e.Id == "salir-impresiones");
        Assert.Empty(v.Pantalla.Errores);
    }

    [Fact]
    public async Task Salir_avisa_en_singular_una_impresion_de_otra_pc_y_no_avisa_sin_pendientes()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync();
        await using var v = await VentaConCopia.AbrirAsync(servicio, _baseLocal);

        // Sin impresiones por cobrar no aparece el aviso.
        await Tecla(v, "Ctrl+S");
        await v.Pantalla.EsperarElementoAsync("corte-contado");
        await Task.Delay(150);
        Assert.DoesNotContain((await v.Pantalla.LeerAsync()).Elementos, e => e.Id == "salir-impresiones");
        await Tecla(v, "Escape");

        // Una sola impresión en otra caja de la misma sucursal: «Salir» la avisa en singular.
        var otraCaja = new Caja { SucursalId = v.Caja.SucursalId, Nombre = "Caja de las copias", Serie = "Q" };
        using (var db = servicio.Base())
        {
            db.Cajas.Add(otraCaja);
            await db.SaveChangesAsync();
        }
        var http = servicio.Fabrica.CreateClient();
        var deOtra = ApiDeImpresoras.Trabajo(v.Caja, "Solo en la otra caja.pdf", 1, DateTime.UtcNow, null) with { CajaId = otraCaja.Id, Pc = "OTRA-PC" };
        await ApiDeImpresoras.Leer<object>(await http.PostAsJsonAsync("api/impresiones", deOtra));

        await Tecla(v, "Ctrl+S");
        await v.Pantalla.EsperarElementoAsync("corte-contado");
        var aviso = await v.Pantalla.EsperarElementoAsync("salir-impresiones");
        Assert.Equal("Queda 1 impresión por cobrar en la sucursal, de todas las PC (F2). El turno se puede cerrar igual.",
            PantallaSinNavegador.Limpio(aviso.Texto));
        Assert.Empty(v.Pantalla.Errores);
    }
}
