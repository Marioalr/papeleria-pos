using System.Net.Http.Json;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using PapeleriaPos.Impresiones;
using PapeleriaPos.Impresiones.Contratos;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Interfaz.Componentes;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Pruebas.Servicio;

namespace PapeleriaPos.Pruebas.Interfaz;

/// <summary>
/// Cambiar el precio de una impresión en F2, solo con el teclado (2026-11-29, aprobado por el dueño;
/// docs/propuestas/cambiar-precio-de-una-impresion.md): Ctrl+E en la tarjeta, «¿En cuánto queda?», Enter guarda, Esc regresa; «Volver al de
/// antes».
/// </summary>
public sealed class PrecioDeImpresionesEnF2Tests(ServicioConVariasImpresoras servicio) : IClassFixture<ServicioConVariasImpresoras>
{
    private static async Task CtrlEAsync(PantallaSinNavegador p, string id) =>
        await p.DispararAsync(await p.PorIdAsync(id), "onkeydown", new KeyboardEventArgs { Key = "e", CtrlKey = true });

    private async Task<(CajaDto Caja, TrabajoMedidoDto Trabajo, ClienteCaja Cliente, ServiceProvider Servicios)> PrepararAsync(string documento)
    {
        var (http, caja, _, _) = await ApiDeImpresoras.AbrirAsync(servicio.Fabrica);
        var trabajo = ApiDeImpresoras.Trabajo(caja, documento, 4, DateTime.UtcNow, null);
        await ApiDeImpresoras.Leer<object>(await http.PostAsJsonAsync("api/impresiones", trabajo));
        var servicios = CajaConVariasImpresoras.Servicios(servicio, caja);
        return (caja, trabajo, servicios.GetRequiredService<ClienteCaja>(), servicios);
    }

    [Fact]
    public async Task Quien_puede_lo_cambia_con_Ctrl_E_y_Enter_y_vuelve_al_de_antes()
    {
        var (caja, trabajo, cliente, servicios) = await PrepararAsync("Precio en F2 de prueba.pdf");
        await using var _ = servicios;
        var sesion = await cliente.EntrarAsync("dueno", "3333");
        await using var p = new PantallaSinNavegador(servicios);
        await p.AbrirAsync<ImpresionesPorCobrar>(new() { [nameof(ImpresionesPorCobrar.Caja)] = caja, [nameof(ImpresionesPorCobrar.Sesion)] = sesion });
        var tarjeta = $"imp-m{trabajo.Id:N}";
        await p.EsperarElementoAsync(tarjeta);
        Assert.Contains("Ctrl+E precio", PantallaSinNavegador.Limpio(await p.TextoAsync()));
        var antes = (await cliente.ImpresionesPorCobrarAsync(caja.SucursalId, sesion.UsuarioId)).Single(t => t.Id == trabajo.Id).PrecioCentavos;

        // Ctrl+E: el cuadro, con el precio de ahora; la nota es opcional para quien puede.
        await CtrlEAsync(p, tarjeta);
        Assert.Equal((antes / 100m).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture), (await p.EsperarElementoAsync("imp-precio-valor")).Valor);
        Assert.Contains("Nota (opcional)", PantallaSinNavegador.Limpio(await p.TextoAsync()));
        // Esc regresa sin cambiar nada.
        await p.TeclaAsync("imp-precio-valor", "Escape");
        await p.EsperarElementoAsync(tarjeta);
        Assert.DoesNotContain((await p.LeerAsync()).Elementos, e => e.Id == "imp-precio-valor");

        // Lo que no es dinero no se guarda; $50 sí, y queda elegida con su chip.
        await CtrlEAsync(p, tarjeta);
        await p.EscribirAsync("imp-precio-valor", "0");
        await p.TeclaAsync("imp-precio-valor", "Enter");
        await p.EsperarAsync(t => t.Contains("Escribe en cuánto queda"), "que falta el precio");
        await p.EscribirAsync("imp-precio-valor", "50");
        await p.TeclaAsync("imp-precio-valor", "Enter");
        await CajaConVariasImpresoras.EsperarAsync(async () => (await cliente.ImpresionesPorCobrarAsync(caja.SucursalId, sesion.UsuarioId))
            .Single(t => t.Id == trabajo.Id).PrecioCentavos == 5000, "el precio nuevo");
        await p.EsperarAsync(t => !t.Contains("¿En cuánto queda?"), "las tarjetas otra vez");
        var cambiada = await p.EsperarElementoAsync(tarjeta);
        Assert.Equal("true", cambiada.Atributos["aria-checked"]);
        Assert.Contains("Precio cambiado", cambiada.Texto);
        Assert.Contains("$50.00", cambiada.Texto);
        Assert.Contains($"era {Formato.Dinero(antes)}", cambiada.Texto);

        // Otra vez Ctrl+E: «Volver al de antes».
        await CtrlEAsync(p, tarjeta);
        await p.OprimirAsync(await p.EsperarElementoAsync("imp-precio-de-antes"));
        await CajaConVariasImpresoras.EsperarAsync(async () => (await cliente.ImpresionesPorCobrarAsync(caja.SucursalId, sesion.UsuarioId))
            .Single(t => t.Id == trabajo.Id) is { PrecioCambiado: null } t && t.PrecioCentavos == antes, "el precio de antes");
        Assert.Empty(p.Errores);
    }
}

/// <summary>
/// En la venta (2026-11-29): Ctrl+E sobre la línea «Impresiones» abre F2 en su impresión y lo dice; ahí Ctrl+E cambia su precio, y como ya
/// estaba en el ticket, el ticket se pone al día solo.
/// </summary>
public sealed class PrecioDeImpresionesEnLaVentaTests(ServicioDePrueba servicio) : IClassFixture<ServicioDePrueba>, IDisposable
{
    private readonly string _baseLocal = Path.Combine(Path.GetTempPath(), $"caja-precio-imp-{Guid.NewGuid():N}.db");

    public void Dispose() => ArchivosDePrueba.BorrarBase(_baseLocal);

    private static Task TeclaAsync(VentaConCopia v, string tecla) => v.Pantalla.Dispatcher.InvokeAsync(() => v.Venta.Tecla(tecla, null));

    [Fact]
    public async Task Ctrl_E_en_la_linea_Impresiones_lleva_a_F2_y_el_ticket_se_pone_al_dia()
    {
        var http = servicio.Fabrica.CreateClient();
        var caja = (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.First();
        var trabajo = ApiDeImpresoras.Trabajo(caja, "Ticket al día de prueba.pdf", 3, DateTime.UtcNow, null);
        await ApiDeImpresoras.Leer<object>(await http.PostAsJsonAsync("api/impresiones", trabajo));
        await using var v = await VentaConCopia.AbrirAsync(servicio, _baseLocal, quien: ("dueno", "3333"));
        var tarjeta = $"imp-m{trabajo.Id:N}";

        await TeclaAsync(v, "F2");
        await v.Pantalla.EsperarElementoAsync(tarjeta);
        await v.Pantalla.TeclaAsync(tarjeta, "Enter");
        await EsperarSinF2Async(v);

        // Ctrl+E sobre la línea: F2, con el aviso, no «Precio y descuento».
        await TeclaAsync(v, "Ctrl+E");
        await v.Pantalla.EsperarElementoAsync("imp-aviso");
        Assert.Contains(PantallaVenta.PrecioDeImpresionesEnF2, PantallaSinNavegador.Limpio(await v.Pantalla.TextoAsync()));
        Assert.DoesNotContain((await v.Pantalla.LeerAsync()).Elementos, e => e.Id == "descuento-valor");

        // Con F2 abierto, Ctrl+E (caja.js la manda a la pantalla) abre el precio de la tarjeta.
        await v.Pantalla.EsperarElementoAsync(tarjeta);
        await TeclaAsync(v, "Ctrl+E");
        await v.Pantalla.EsperarElementoAsync("imp-precio-valor");
        await v.Pantalla.EscribirAsync("imp-precio-valor", "77");
        await v.Pantalla.TeclaAsync("imp-precio-valor", "Enter");
        // Ya estaba en el ticket: F2 se cierra y el ticket trae el precio nuevo.
        await EsperarSinF2Async(v);
        await v.Pantalla.EsperarAsync(t => t.Contains("$77.00"), "el ticket al día");
        Assert.Empty(v.Pantalla.Errores);
    }

    /// <summary>
    /// Quien lo tiene «Con autorización» (el cajero): el motivo primero (el dueño: «con autorización sí es obligatorio»), luego quien autoriza.
    /// Hasta que autorice, nada cambia.
    /// </summary>
    [Fact]
    public async Task Con_autorizacion_pide_el_motivo_y_luego_quien_autoriza()
    {
        var http = servicio.Fabrica.CreateClient();
        var caja = (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.First();
        var trabajo = ApiDeImpresoras.Trabajo(caja, "Motivo en F2 de prueba.pdf", 2, DateTime.UtcNow, null);
        await ApiDeImpresoras.Leer<object>(await http.PostAsJsonAsync("api/impresiones", trabajo));
        var pagina = new PaginaQueContesta();
        await using var v = await VentaConCopia.AbrirAsync(servicio, _baseLocal, quien: ("cajero", "1111"), pagina: pagina);
        var tarjeta = $"imp-m{trabajo.Id:N}";

        await TeclaAsync(v, "F2");
        await v.Pantalla.EsperarElementoAsync(tarjeta);
        // La tarjeta muestra su «Impresión N» (revisión del PR #286), el mismo nombre que ve quien autoriza. Las de otras pruebas
        // también están en F2: se busca en la suya.
        var dueno = await ApiDeImpresoras.Leer<SesionDto>(await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("dueno", "3333")));
        var porCobrarUrl = $"api/sucursales/{caja.SucursalId}/impresiones/por-cobrar?usuarioId={dueno.UsuarioId}";
        var numero = (await http.GetFromJsonAsync<List<ImpresionPorCobrarDto>>(porCobrarUrl))!.Single(t => t.Id == trabajo.Id).NumeroDelDia;
        Assert.NotNull(numero);
        Assert.Contains($"Impresión {numero}", PantallaSinNavegador.Limpio((await v.Pantalla.PorIdAsync(tarjeta)).Texto));
        await v.Pantalla.DispararAsync(await v.Pantalla.PorIdAsync(tarjeta), "onkeydown", new KeyboardEventArgs { Key = "e", CtrlKey = true });
        await v.Pantalla.EsperarElementoAsync("imp-precio-valor");
        Assert.Contains("Motivo (lo lee quien autoriza)", PantallaSinNavegador.Limpio(await v.Pantalla.TextoAsync()));
        await v.Pantalla.EscribirAsync("imp-precio-valor", "40");
        await v.Pantalla.TeclaAsync("imp-precio-valor", "Enter");
        await v.Pantalla.EsperarAsync(t => t.Contains(TextosDelPrecio.FaltaElMotivo), "que falta el motivo");
        await v.Pantalla.EscribirAsync("imp-precio-nota", "papel opalina");
        await v.Pantalla.TeclaAsync("imp-precio-nota", "Enter");
        await v.Pantalla.EsperarAsync(t => t.Contains("Lo autoriza") || t.Contains("requiere autorización"), "quien autoriza");
        // Cancelar regresa al cuadro con el cursor en el precio (revisión del PR #257: se perdía el foco).
        var cancelar = (await v.Pantalla.LeerAsync()).Elementos.First(e => e.Etiqueta == "button" && PantallaSinNavegador.Limpio(e.Texto) == "Cancelar");
        await v.Pantalla.OprimirAsync(cancelar);
        await v.Pantalla.EsperarElementoAsync("imp-precio-valor");
        await VentaConCopia.EsperarAsync(() => pagina.Llamadas.LastOrDefault(l => l.Funcion == "enfocar").Argumentos?[0] as string == "#imp-precio-valor",
            "el cursor en el precio");
        await v.Pantalla.TeclaAsync("imp-precio-nota", "Enter");
        await v.Pantalla.EsperarAsync(t => t.Contains("Lo autoriza") || t.Contains("requiere autorización"), "quien autoriza otra vez");
        // Nada cambió todavía.
        Assert.Null((await http.GetFromJsonAsync<List<ImpresionPorCobrarDto>>(porCobrarUrl))!.Single(t => t.Id == trabajo.Id).PrecioCambiado);
        // Lo que se autoriza (y sube al central con la autorización) la nombra por su número del día, no por el documento.
        Assert.Contains($"Precio de «Impresión {numero}»:", PantallaSinNavegador.Limpio(await v.Pantalla.TextoAsync()));
        Assert.Empty(v.Pantalla.Errores);
    }

    /// <summary>
    /// Revisión del PR #257: desde el ticket, Ctrl+E es para la de la línea (antes cambiaba el lote de todo lo del ticket); para el total hay
    /// que elegirlas con Espacio. Con el cuadro de S abierto, Ctrl+E no abre el del precio detrás.
    /// </summary>
    [Fact]
    public async Task Desde_el_ticket_Ctrl_E_es_para_una_y_con_S_abierto_no_abre_el_precio()
    {
        var http = servicio.Fabrica.CreateClient();
        var caja = (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.First();
        var una = ApiDeImpresoras.Trabajo(caja, "Una del ticket de prueba.pdf", 2, DateTime.UtcNow, null);
        var otra = ApiDeImpresoras.Trabajo(caja, "Otra del ticket de prueba.pdf", 3, DateTime.UtcNow, null);
        await ApiDeImpresoras.Leer<object>(await http.PostAsJsonAsync("api/impresiones", una));
        await ApiDeImpresoras.Leer<object>(await http.PostAsJsonAsync("api/impresiones", otra));
        await using var v = await VentaConCopia.AbrirAsync(servicio, _baseLocal, quien: ("dueno", "3333"));
        var (tarjetaUna, tarjetaOtra) = ($"imp-m{una.Id:N}", $"imp-m{otra.Id:N}");

        // Las dos al ticket.
        await TeclaAsync(v, "F2");
        await v.Pantalla.EsperarElementoAsync(tarjetaUna);
        await v.Pantalla.TeclaAsync(tarjetaUna, " ");
        await v.Pantalla.TeclaAsync(tarjetaOtra, " ");
        await v.Pantalla.TeclaAsync(tarjetaOtra, "Enter");
        await EsperarSinF2Async(v);

        // Ctrl+E en la línea y luego en F2: el cuadro es de una sola.
        await TeclaAsync(v, "Ctrl+E");
        await v.Pantalla.EsperarElementoAsync("imp-aviso");
        await TeclaAsync(v, "Ctrl+E");
        await v.Pantalla.EsperarElementoAsync("imp-precio-valor");
        var titulo = PantallaSinNavegador.Limpio((await v.Pantalla.PorIdAsync("imp-precio-titulo")).Texto);
        Assert.DoesNotContain("más", titulo);
        Assert.Contains("¿En cuánto queda?", PantallaSinNavegador.Limpio(await v.Pantalla.TextoAsync()));
        await v.Pantalla.TeclaAsync("imp-precio-valor", "Escape");

        // Con S abierto, Ctrl+E no hace nada.
        var tarjeta = await v.Pantalla.EsperarElementoAsync(tarjetaUna);
        await v.Pantalla.TeclaAsync(tarjetaUna, "s");
        await v.Pantalla.EsperarAsync(t => t.Contains("servicio", StringComparison.OrdinalIgnoreCase) && !t.Contains("¿En cuánto queda?"), "el cuadro de S");
        await TeclaAsync(v, "Ctrl+E");
        await Task.Delay(200);
        Assert.DoesNotContain((await v.Pantalla.LeerAsync()).Elementos, e => e.Id == "imp-precio-valor");
        Assert.Empty(v.Pantalla.Errores);
    }

    /// <summary>F2 cerrado: ya no está su botón «Agrandar».</summary>
    private static async Task EsperarSinF2Async(VentaConCopia v)
    {
        var limite = DateTime.UtcNow.AddSeconds(20);
        while ((await v.Pantalla.LeerAsync()).Elementos.Any(e => e.Id == "imp-agrandar"))
        {
            Assert.True(DateTime.UtcNow < limite, "F2 no se cerró.");
            await Task.Delay(20);
        }
    }
}
