using System.Globalization;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Pruebas.Servicio;

namespace PapeleriaPos.Pruebas.Interfaz;

/// <summary>
/// La cantidad para el renglón elegido en la venta (dueño, 2026-11-29; docs/propuestas/cantidades-en-la-venta.md): «5++» suma,
/// «2--» quita y «40**» la deja, sin Enter (caja.js manda el segundo signo como su Enter); con un signo y Enter, igual. «$20**» es
/// lo que alcanza con $20 y «$20*código» agrega lo que alcanza. Lo que no se toma regresa al cuadro.
/// </summary>
public sealed class CantidadAlRenglonEnLaVentaTests(ServicioDePrueba servicio) : IClassFixture<ServicioDePrueba>, IDisposable
{
    private readonly string _baseLocal = Path.Combine(Path.GetTempPath(), $"caja-al-renglon-{Guid.NewGuid():N}.db");

    public void Dispose()
    {
        ArchivosDePrueba.BorrarBase(_baseLocal);
    }

    private static async Task<string> AvisoAsync(VentaConCopia v) =>
        PantallaSinNavegador.Limpio((await v.Pantalla.ElementoAsync(e => e.Clase?.StartsWith("vn-aviso", StringComparison.Ordinal) == true,
            "el aviso bajo el cuadro")).Texto);

    private static string? EnElCuadro(PaginaQueContesta pagina) =>
        pagina.Llamadas.LastOrDefault(l => l.Funcion == "regresarACaptura").Argumentos?[0] as string;

    private static Task EscribiendoAsync(VentaConCopia v, string texto) => v.Pantalla.Dispatcher.InvokeAsync(() => v.Venta.Escribiendo(texto));

    private static long PrecioDe(PapeleriaPos.Nucleo.Contratos.ProductoVentaDto p) => p.Precios.Where(x => x.PresentacionId is null).OrderBy(x => x.CantidadMinimaMilesimas).First().PrecioCentavos;

    [Fact]
    public async Task Mas_mas_suma_menos_menos_quita_y_por_por_la_deja_con_o_sin_Enter()
    {
        await using var v = await VentaConCopia.AbrirAsync(servicio, _baseLocal);
        var (a, _) = v.DosDeLaCopia();

        await v.EscanearAsync(a.Codigo!);
        await v.EscanearAsync("5++");
        Assert.StartsWith($"6 {a.Descripcion}", Assert.Single(await VentaConCopia.RenglonesAsync(v.Pantalla)));
        Assert.Contains($"✓ {a.Descripcion} · 6 ×", await AvisoAsync(v));

        await v.EscanearAsync("2--");
        Assert.StartsWith($"4 {a.Descripcion}", Assert.Single(await VentaConCopia.RenglonesAsync(v.Pantalla)));
        await v.EscanearAsync("40**");
        Assert.StartsWith($"40 {a.Descripcion}", Assert.Single(await VentaConCopia.RenglonesAsync(v.Pantalla)));
        // Un solo signo y Enter: lo mismo («40*» y Enter ya lo hacía).
        await v.EscanearAsync("2+");
        Assert.StartsWith($"42 {a.Descripcion}", Assert.Single(await VentaConCopia.RenglonesAsync(v.Pantalla)));
        await v.EscanearAsync("3*");
        Assert.StartsWith($"3 {a.Descripcion}", Assert.Single(await VentaConCopia.RenglonesAsync(v.Pantalla)));
        // De cero para abajo se quita el renglón.
        await v.EscanearAsync("9--");
        Assert.Empty(await VentaConCopia.RenglonesAsync(v.Pantalla));
        Assert.Empty(v.Pantalla.Errores);
    }

    [Fact]
    public async Task Va_al_renglon_elegido_aunque_no_sea_el_ultimo()
    {
        await using var v = await VentaConCopia.AbrirAsync(servicio, _baseLocal);
        var (a, b) = v.DosDeLaCopia();

        await v.EscanearAsync(a.Codigo!);
        await v.EscanearAsync(b.Codigo!);
        await v.Pantalla.Dispatcher.InvokeAsync(() => v.Venta.Tecla("ArrowUp", ""));
        await v.EscanearAsync("4++");

        var renglones = await VentaConCopia.RenglonesAsync(v.Pantalla);
        Assert.StartsWith($"5 {a.Descripcion}", renglones[0]);
        Assert.StartsWith($"1 {b.Descripcion}", renglones[1]);
    }

    [Fact]
    public async Task Lo_que_no_se_toma_regresa_al_cuadro_y_dice_por_que()
    {
        var pagina = new PaginaQueContesta();
        await using var v = await VentaConCopia.AbrirAsync(servicio, _baseLocal, pagina: pagina);
        var (a, _) = v.DosDeLaCopia();

        // Sin renglón: nada que cambiar.
        await v.EscanearAsync("5++");
        Assert.Contains("Selecciona un renglón", await AvisoAsync(v));
        Assert.Equal("5++", EnElCuadro(pagina));

        // Medio en algo por pieza.
        await v.EscanearAsync(a.Codigo!);
        await v.EscanearAsync(".5++");
        Assert.StartsWith($"1 {a.Descripcion}", Assert.Single(await VentaConCopia.RenglonesAsync(v.Pantalla)));
        Assert.Contains("por pieza", await AvisoAsync(v));
        Assert.Equal(".5++", EnElCuadro(pagina));

        // La coma no se adivina, como en «2,5*».
        await v.EscanearAsync("2,5++");
        Assert.StartsWith($"1 {a.Descripcion}", Assert.Single(await VentaConCopia.RenglonesAsync(v.Pantalla)));
        Assert.Contains("con punto", await AvisoAsync(v));
        Assert.Empty(v.Pantalla.Errores);
    }

    [Fact]
    public async Task Con_pesos_queda_en_lo_que_alcanza()
    {
        await using var v = await VentaConCopia.AbrirAsync(servicio, _baseLocal);
        var (a, b) = v.DosDeLaCopia();
        string Pesos(long centavos) => (centavos / 100m).ToString("0.00", CultureInfo.InvariantCulture);

        await v.EscanearAsync(a.Codigo!);
        // Lo de tres y un poco más: tres.
        await v.EscanearAsync($"${Pesos(PrecioDe(a) * 3 + 1)}**");
        Assert.StartsWith($"3 {a.Descripcion}", Assert.Single(await VentaConCopia.RenglonesAsync(v.Pantalla)));
        // Con menos de uno, no cambia y lo dice.
        await v.EscanearAsync($"${Pesos(PrecioDe(a) - 1)}**");
        Assert.StartsWith($"3 {a.Descripcion}", Assert.Single(await VentaConCopia.RenglonesAsync(v.Pantalla)));
        Assert.Contains("no alcanza", await AvisoAsync(v));

        // «$…*código»: agrega lo que alcanza.
        await v.EscanearAsync($"${Pesos(PrecioDe(b) * 2)}*{b.Codigo}");
        var renglones = await VentaConCopia.RenglonesAsync(v.Pantalla);
        Assert.Equal(2, renglones.Count);
        Assert.StartsWith($"2 {b.Descripcion}", renglones[1]);
        // Y si ya estaba, le suma lo que alcanza.
        await v.EscanearAsync($"${Pesos(PrecioDe(b))}*{b.Codigo}");
        Assert.StartsWith($"3 {b.Descripcion}", (await VentaConCopia.RenglonesAsync(v.Pantalla))[1]);
        Assert.Empty(v.Pantalla.Errores);
    }

    [Fact]
    public async Task Bajo_el_cuadro_dice_que_hace_cada_signo_mientras_se_escribe()
    {
        await using var v = await VentaConCopia.AbrirAsync(servicio, _baseLocal);
        var (a, _) = v.DosDeLaCopia();

        await EscribiendoAsync(v, "40");
        Assert.Contains("Enter busca el código 40", await AvisoAsync(v));

        await v.EscanearAsync(a.Codigo!);
        await EscribiendoAsync(v, "40");
        var conNumero = await AvisoAsync(v);
        Assert.Contains($"++ suma a «{a.Descripcion}»", conNumero);
        Assert.Contains("** lo deja en 40", conNumero);

        await EscribiendoAsync(v, "5+");
        Assert.Contains($"Otro +: «{a.Descripcion}» 1 → 6", await AvisoAsync(v));

        // Un código largo del lector no es una cantidad: no dice nada de eso.
        await EscribiendoAsync(v, "7501234567890");
        Assert.DoesNotContain("Enter busca el código", await AvisoAsync(v));
    }

    /// <summary>
    /// Revisión del PR #254: lo que leyó el lector («123-», un Code 39 de proveedor) es un código, nunca la cantidad; y el artículo común
    /// no cambia de cantidad así: «99--» no lo quita, lo dice, y lo escrito regresa al cuadro.
    /// </summary>
    [Fact]
    public async Task Lo_del_lector_es_codigo_y_el_articulo_comun_no_se_quita_con_menos_menos()
    {
        var pagina = new PaginaQueContesta();
        await using var v = await VentaConCopia.AbrirAsync(servicio, _baseLocal, pagina: pagina);
        var (a, _) = v.DosDeLaCopia();

        await v.EscanearAsync(a.Codigo!);
        await v.Pantalla.Dispatcher.InvokeAsync(() => v.Venta.Escaneado("3--", delLector: true));
        Assert.StartsWith($"1 {a.Descripcion}", (await VentaConCopia.RenglonesAsync(v.Pantalla))[0]);
        // Se buscó como código (no está en la copia): que termine de buscarlo, y no entra.
        for (var vuelta = 0; vuelta < 100 && (await VentaConCopia.RenglonesAsync(v.Pantalla)).Any(r => r.Contains("Buscando", StringComparison.Ordinal)); vuelta++)
            await Task.Delay(50);
        Assert.Single(await VentaConCopia.RenglonesAsync(v.Pantalla));

        await v.Pantalla.Dispatcher.InvokeAsync(() => v.Venta.Tecla("Ctrl+P", "recuerdo"));
        await v.Pantalla.EsperarElementoAsync("comun-descripcion");
        await v.Pantalla.EscribirAsync("comun-precio", "5");
        await v.Pantalla.TeclaAsync("comun-precio", "Enter");
        var antes = await VentaConCopia.RenglonesAsync(v.Pantalla);
        Assert.Contains(antes, r => r.Contains("recuerdo", StringComparison.OrdinalIgnoreCase));

        await v.EscanearAsync("99--");
        Assert.Equal(antes, await VentaConCopia.RenglonesAsync(v.Pantalla));
        Assert.Contains("artículo común no se cambia", await AvisoAsync(v));
        Assert.Equal("99--", EnElCuadro(pagina));
        Assert.Empty(v.Pantalla.Errores);
    }

    /// <summary>
    /// «5+» a medias al cobrar (dueño, 2026-11-29): el primer signo solo avisa, así que el cobro no lo aplica y tampoco se detiene: se borra
    /// y se cobra lo que había. «40*» y Enter siguen dejando el renglón en 40 antes de cobrar, como siempre.
    /// </summary>
    [Fact]
    public async Task Al_cobrar_un_signo_a_medias_no_se_aplica_ni_detiene_el_cobro()
    {
        await using var v = await VentaConCopia.AbrirAsync(servicio, _baseLocal);
        var (a, _) = v.DosDeLaCopia();

        await v.EscanearAsync(a.Codigo!);
        await v.Pantalla.Dispatcher.InvokeAsync(() => v.Venta.Tecla("F12-pago", ""));
        await v.Pantalla.Dispatcher.InvokeAsync(() => v.Venta.Tecla("Enter-cobro", "5+"));
        await v.Pantalla.EsperarAsync(t => t.Contains("Cobrado"), "el cobro");

        await using var db = servicio.Base();
        // La última que se cobró (las pruebas de esta clase van una tras otra).
        var venta = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.FirstAsync(
            Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.Include(db.Ventas.Where(x => x.PagadaUtc != null), x => x.Lineas)
                .OrderByDescending(x => x.PagadaUtc));
        Assert.Equal(1m, Assert.Single(venta.Lineas).Cantidad.EnUnidades);
        Assert.Empty(v.Pantalla.Errores);
    }
}
