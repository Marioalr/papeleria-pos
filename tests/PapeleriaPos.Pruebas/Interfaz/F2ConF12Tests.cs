using System.Net.Http.Json;
using PapeleriaPos.Impresiones.Contratos;
using PapeleriaPos.Interfaz.Componentes;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Pruebas.Servicio;

namespace PapeleriaPos.Pruebas.Interfaz;

/// <summary>
/// F2 en la venta (el dueño, 2026-11-30): con F2 abierto llegan a comprar, se escanean los productos y F12 decía «Primero termina aquí».
/// Ahora F12 va al cobro sin agregar las elegidas y, al cobrar, F2 vuelve como estaba (las elegidas, el cursor). Y el pie suma las
/// páginas de las elegidas.
/// </summary>
public sealed class F2ConF12Tests(ServicioDePrueba servicio) : IClassFixture<ServicioDePrueba>, IDisposable
{
    private readonly string _baseLocal = Path.Combine(Path.GetTempPath(), $"caja-f2-f12-{Guid.NewGuid():N}.db");

    public void Dispose() => ArchivosDePrueba.BorrarBase(_baseLocal);

    private static Task TeclaAsync(VentaConCopia v, string tecla) => v.Pantalla.Dispatcher.InvokeAsync(() => v.Venta.Tecla(tecla, null));

    private static async Task<string> Texto(VentaConCopia v) => PantallaSinNavegador.Limpio(await v.Pantalla.TextoAsync());

    private async Task<(TrabajoMedidoDto Vieja, TrabajoMedidoDto Nueva)> DosImpresionesAsync(string prefijo)
    {
        var http = servicio.Fabrica.CreateClient();
        var caja = (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.First();
        var vieja = ApiDeImpresoras.Trabajo(caja, $"{prefijo} vieja.pdf", 2, DateTime.UtcNow.AddMinutes(-20), null);
        var nueva = ApiDeImpresoras.Trabajo(caja, $"{prefijo} nueva.pdf", 3, DateTime.UtcNow, null);
        await ApiDeImpresoras.Leer<object>(await http.PostAsJsonAsync("api/impresiones", vieja));
        await ApiDeImpresoras.Leer<object>(await http.PostAsJsonAsync("api/impresiones", nueva));
        return (vieja, nueva);
    }

    [Fact]
    public async Task F12_con_F2_abierto_cobra_lo_del_ticket_y_vuelve_a_F2_como_estaba()
    {
        var (vieja, nueva) = await DosImpresionesAsync("F12 de prueba");
        await using var v = await VentaConCopia.AbrirAsync(servicio, _baseLocal);
        var (a, _) = v.DosDeLaCopia();
        var (tarjetaVieja, tarjetaNueva) = ($"imp-m{vieja.Id:N}", $"imp-m{nueva.Id:N}");

        await TeclaAsync(v, "F2");
        await v.Pantalla.EsperarElementoAsync(tarjetaVieja);
        // Las páginas suman con lo que se elige: 3 de la nueva, luego 2 de la vieja (el cursor se queda en la vieja).
        await v.Pantalla.TeclaAsync(tarjetaNueva, " ");
        Assert.Matches(@"1 elegidas · \$[\d.,]+ · 3 págs", await Texto(v));
        await v.Pantalla.TeclaAsync(tarjetaVieja, " ");
        Assert.Matches(@"2 elegidas · \$[\d.,]+ · 5 págs", await Texto(v));

        // Llega a comprar: con F2 abierto se escanea (como siempre) y F12 va al cobro, sin «Primero termina aquí».
        await v.EscanearAsync(a.Codigo!);
        await CajaConVariasImpresoras.EsperarAsync(async () => (await VentaConCopia.RenglonesAsync(v.Pantalla)).Count == 1, "el producto en el ticket");
        await TeclaAsync(v, "F12");
        Assert.DoesNotContain("Primero termina aquí", await Texto(v));
        Assert.DoesNotContain((await v.Pantalla.LeerAsync()).Elementos, e => e.Id == "imp-agrandar");
        await v.Pantalla.OprimirAsync(await v.Pantalla.BotonAsync("Cobrar exacto")).WaitAsync(TimeSpan.FromSeconds(20));

        // Cobrado solo el producto: F2 vuelve con las dos elegidas y el cursor en la vieja.
        await v.Pantalla.EsperarElementoAsync(tarjetaVieja);
        var texto = await Texto(v);
        Assert.Matches(@"Venta \S+ cobrada", texto);
        Assert.Matches(@"2 elegidas · \$[\d.,]+ · 5 págs", texto);
        Assert.Equal("true", (await v.Pantalla.PorIdAsync(tarjetaVieja)).Atributos["aria-checked"]);
        Assert.Equal("true", (await v.Pantalla.PorIdAsync(tarjetaNueva)).Atributos["aria-checked"]);
        var pagina = (PaginaQueContesta)v.Servicios.GetService(typeof(Microsoft.JSInterop.IJSRuntime))!;
        Assert.Equal($"#{tarjetaVieja}", pagina.Llamadas.Last(l => l.Funcion == "enfocar").Argumentos?[0]);
        var porCobrar = await v.Cliente.ImpresionesPorCobrarAsync(v.Caja.SucursalId, v.Cajero.UsuarioId);
        Assert.Contains(porCobrar, t => t.Id == vieja.Id);
        Assert.Contains(porCobrar, t => t.Id == nueva.Id);

        // Ctrl+E es para las dos, como antes de F12 (con #273: solo si se eligieron aquí); Esc regresa.
        await TeclaAsync(v, "Ctrl+E");
        Assert.Contains("y 1 más", PantallaSinNavegador.Limpio((await v.Pantalla.EsperarElementoAsync("imp-precio-titulo")).Texto));
        await v.Pantalla.TeclaAsync("imp-precio-valor", "Escape");
        await v.Pantalla.EsperarElementoAsync(tarjetaVieja);

        // Enter ya las agrega, las dos.
        await v.Pantalla.TeclaAsync(tarjetaVieja, "Enter");
        await v.Pantalla.EsperarAsync(t => !t.Contains("elegidas ·"), "F2 cerrado");
        Assert.Empty(v.Pantalla.Errores);
    }

    [Fact]
    public async Task Con_algo_a_medias_en_F2_o_el_ticket_vacio_F12_no_se_va()
    {
        var (vieja, _) = await DosImpresionesAsync("A medias de prueba");
        await using var v = await VentaConCopia.AbrirAsync(servicio, _baseLocal);
        var tarjeta = $"imp-m{vieja.Id:N}";

        await TeclaAsync(v, "F2");
        await v.Pantalla.EsperarElementoAsync(tarjeta);
        // Sin nada en el ticket: lo dice y F2 se queda.
        await TeclaAsync(v, "F12");
        Assert.Contains(PantallaVenta.F12SinNadaQueCobrar, await Texto(v));
        await v.Pantalla.EsperarElementoAsync(tarjeta);

        // Con el motivo de «No vendida» abierto: primero se termina, como antes.
        var (a, _) = v.DosDeLaCopia();
        await v.EscanearAsync(a.Codigo!);
        await CajaConVariasImpresoras.EsperarAsync(async () => (await VentaConCopia.RenglonesAsync(v.Pantalla)).Count == 1, "el producto en el ticket");
        await v.Pantalla.OprimirAsync(await v.Pantalla.PorIdAsync($"no-vendida-{vieja.Id:N}"));
        await v.Pantalla.EsperarAsync(t => t.Contains("Marcar como no vendida"), "el motivo");
        await TeclaAsync(v, "F12");
        var texto = await Texto(v);
        Assert.Contains("Primero termina aquí", texto);
        Assert.Contains("Marcar como no vendida", texto);
        Assert.Empty(v.Pantalla.Errores);
    }
    /// <summary>
    /// 3 (revisión de #282): F12 desde F2 y Esc en el cobro, o el ticket a la espera: F2 ya no vuelve con lo elegido para otro cliente, ni
    /// sale solo al cobrar ese ticket después.
    /// </summary>
    [Theory]
    [InlineData("Escape")]
    [InlineData("F6")]
    public async Task Si_no_se_cobra_ese_ticket_F2_no_vuelve_con_lo_de_antes(string tecla)
    {
        var (vieja, _) = await DosImpresionesAsync($"Sin volver {tecla}");
        await using var v = await VentaConCopia.AbrirAsync(servicio, _baseLocal);
        var (a, b) = v.DosDeLaCopia();
        var tarjeta = $"imp-m{vieja.Id:N}";

        await TeclaAsync(v, "F2");
        await v.Pantalla.EsperarElementoAsync(tarjeta);
        await v.Pantalla.TeclaAsync(tarjeta, " ");
        await v.EscanearAsync(a.Codigo!);
        await CajaConVariasImpresoras.EsperarAsync(async () => (await VentaConCopia.RenglonesAsync(v.Pantalla)).Count == 1, "el producto en el ticket");
        await TeclaAsync(v, "F12");
        await TeclaAsync(v, tecla);
        if (tecla == "Escape")
        {
            // Sigue el mismo ticket: se cobra con el botón y F2 no sale solo.
            await v.Pantalla.OprimirAsync(await v.Pantalla.BotonAsync("Cobrar exacto")).WaitAsync(TimeSpan.FromSeconds(20));
            await v.Pantalla.EsperarAsync(t => t.Contains("cobrada"), "el cobro");
            Assert.DoesNotContain((await v.Pantalla.LeerAsync()).Elementos, e => e.Id == "imp-agrandar");
        }
        else
        {
            // Otro cliente, otro ticket.
            await v.EscanearAsync(b.Codigo!);
            await CajaConVariasImpresoras.EsperarAsync(async () => (await VentaConCopia.RenglonesAsync(v.Pantalla)).Count == 1, "el otro ticket");
        }

        // F2 con su tecla: sin las elegidas de antes.
        await TeclaAsync(v, "F2");
        await v.Pantalla.EsperarElementoAsync(tarjeta);
        Assert.Equal("false", (await v.Pantalla.PorIdAsync(tarjeta)).Atributos["aria-checked"]);
        Assert.Contains("0 elegidas", await Texto(v));
        Assert.Empty(v.Pantalla.Errores);
    }
}
