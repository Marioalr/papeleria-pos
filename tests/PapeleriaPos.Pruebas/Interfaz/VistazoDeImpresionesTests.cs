using System.Net.Http.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Interfaz.Componentes;
using PapeleriaPos.Pruebas.Servicio;

namespace PapeleriaPos.Pruebas.Interfaz;

/// <summary>
/// El vistazo rápido de F2 (2026-11-28, el dueño: «agregar la función de ampliar imagen también para las impresiones, similar a la de
/// los productos», como la foto del producto de #213): Ctrl+Espacio en una tarjeta enseña su vista previa en grande, ↑ ↓ la cambian por
/// la de la otra tarjeta, Espacio la elige sin cerrarla, Ctrl+Espacio o un clic (Esc, en caja.js) la cierran y el cursor vuelve a la
/// tarjeta; Enter agrega como siempre. Todo con el teclado. Con su propio servicio: solo estas impresiones.
/// </summary>
public sealed class VistazoDeImpresionesTests(ServicioConVariasImpresoras servicio) : IClassFixture<ServicioConVariasImpresoras>
{
    private static async Task CtrlEspacioAsync(PantallaSinNavegador p, string id) =>
        await p.DispararAsync(await p.PorIdAsync(id), "onkeydown", new KeyboardEventArgs { Key = " ", CtrlKey = true });

    private static async Task<ElementoDibujado?> VistazoAsync(PantallaSinNavegador p) =>
        (await p.LeerAsync()).Elementos.SingleOrDefault(e => e.Id == "imp-vistazo");

    private static async Task<string?> SrcDelVistazoAsync(PantallaSinNavegador p) =>
        (await p.LeerAsync()).Elementos.SingleOrDefault(e => e.Clase == "imp-vistazo-img")?.Atributos["src"] as string;

    /// <summary>
    /// La tarjeta lleva su miniatura chica (2026-12-02, el dueño: con 150 por cobrar F2 tardaba unos 2 s en abrir y «no vendida» un segundo):
    /// la del agente (hasta 320 px, en PNG) iba dos veces en cada tarjeta, que la enseña a 46×60. Ahora va una JPEG de 120 px; el vistazo y
    /// el mouse (caja.js, con FotoGrande) siguen con la completa.
    /// </summary>
    [Fact]
    public async Task La_tarjeta_lleva_la_miniatura_chica_y_el_vistazo_la_completa()
    {
        var (http, caja, _, _) = await ApiDeImpresoras.AbrirAsync(servicio.Fabrica);
        byte[] png;
        using (var bitmap = new SkiaSharp.SKBitmap(320, 414))
        {
            using (var lienzo = new SkiaSharp.SKCanvas(bitmap))
            {
                lienzo.Clear(SkiaSharp.SKColors.White);
                var azar = new Random(7);
                using var pintura = new SkiaSharp.SKPaint();
                // Algo con detalle (renglones de «texto»), como una página: no se comprime a nada.
                for (var y = 10; y < 404; y += 6)
                    for (var x = 10; x < 310; x += 3)
                        if (azar.Next(3) > 0)
                        {
                            pintura.Color = new SkiaSharp.SKColor((byte)azar.Next(256), (byte)azar.Next(256), (byte)azar.Next(256));
                            lienzo.DrawRect(x, y, 2, 4, pintura);
                        }
            }
            using var datos = bitmap.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
            png = datos.ToArray();
        }
        var trabajo = ApiDeImpresoras.Trabajo(caja, "Página llena.pdf", 1, DateTime.UtcNow, null) with { MiniaturaBase64 = Convert.ToBase64String(png) };
        await ApiDeImpresoras.Leer<object>(await http.PostAsJsonAsync("api/impresiones", trabajo));

        var conexion = new ConexionCaja { Servicio = new Uri("http://localhost/"), CajaId = caja.Id };
        await using var servicios = new ServiceCollection().AddSingleton(conexion)
            .AddSingleton(new ClienteCaja(servicio.Fabrica.CreateClient(), conexion)).AddSingleton<IJSRuntime>(new PaginaQueContesta()).BuildServiceProvider();
        var cliente = servicios.GetRequiredService<ClienteCaja>();
        var sesion = await cliente.EntrarAsync("cajero", "1111");
        await using var p = new PantallaSinNavegador(servicios);
        await p.AbrirAsync<ImpresionesPorCobrar>(new()
        {
            [nameof(ImpresionesPorCobrar.Caja)] = caja, [nameof(ImpresionesPorCobrar.Sesion)] = sesion,
            [nameof(ImpresionesPorCobrar.AlAgregar)] = EventCallback.Factory.Create<ImpresionesPorCobrar.Elegidas>(this, _ => { }),
        });
        var tarjeta = $"imp-m{trabajo.Id:N}";
        await CajaConVariasImpresoras.EsperarAsync(async () => (await p.LeerAsync()).Elementos.Any(e => e.Etiqueta == "img"
            && e.Atributos.GetValueOrDefault("data-foto-clave") as string == $"m{trabajo.Id:N}"), "la miniatura");
        var mini = (await p.LeerAsync()).Elementos.Single(e => e.Etiqueta == "img" && e.Atributos.GetValueOrDefault("data-foto-clave") as string == $"m{trabajo.Id:N}");
        var src = (string)mini.Atributos["src"]!;
        Assert.StartsWith("data:image/jpeg;base64,", src, StringComparison.Ordinal);
        using (var chica = SkiaSharp.SKBitmap.Decode(Convert.FromBase64String(src[(src.IndexOf(',') + 1)..])))
            Assert.Equal(120, Math.Max(chica.Width, chica.Height));
        // Antes la tarjeta llevaba la completa dos veces (src y data-foto); ahora la chica, que pesa menos que una (cuánto menos depende de
        // cómo comprima el PNG; lo que se fija es su tamaño, 120 px, arriba).
        var completa = Convert.ToBase64String(png).Length;
        Assert.True(src.Length < completa, $"La chica pesa {src.Length} y la completa {completa}.");
        Assert.Equal("pedir", mini.Atributos["data-foto"]);
        // La completa sigue a la mano: la que da FotoGrande al mouse, y la del vistazo.
        Assert.Equal($"data:image/png;base64,{Convert.ToBase64String(png)}", cliente.MiniaturaImpresionGuardada(trabajo.Id));
        await CtrlEspacioAsync(p, tarjeta);
        Assert.Equal($"data:image/png;base64,{Convert.ToBase64String(png)}", await SrcDelVistazoAsync(p));
        Assert.Empty(p.Errores);
    }

    [Fact]
    public async Task Con_el_teclado_se_abre_se_recorre_y_se_cierra_y_sigue_a_la_tarjeta_del_cursor()
    {
        var (http, caja, _, _) = await ApiDeImpresoras.AbrirAsync(servicio.Fabrica);
        var ahora = DateTime.UtcNow;
        var miniatura = Convert.ToBase64String([0x89, 0x50, 0x4E, 0x47, 4, 5, 6]);
        var conVista = ApiDeImpresoras.Trabajo(caja, "Credencial.pdf", 1, ahora.AddMinutes(-30), null) with { MiniaturaBase64 = miniatura };
        var sinVista = ApiDeImpresoras.Trabajo(caja, "Sin vista.pdf", 2, ahora, null);
        await ApiDeImpresoras.Leer<object>(await http.PostAsJsonAsync("api/impresiones", conVista));
        await ApiDeImpresoras.Leer<object>(await http.PostAsJsonAsync("api/impresiones", sinVista));

        var pagina = new PaginaQueContesta();
        var conexion = new ConexionCaja { Servicio = new Uri("http://localhost/"), CajaId = caja.Id };
        await using var servicios = new ServiceCollection().AddSingleton(conexion)
            .AddSingleton(new ClienteCaja(servicio.Fabrica.CreateClient(), conexion)).AddSingleton<IJSRuntime>(pagina).BuildServiceProvider();
        var cliente = servicios.GetRequiredService<ClienteCaja>();
        var sesion = await cliente.EntrarAsync("cajero", "1111");
        ImpresionesPorCobrar.Elegidas? agregadas = null;
        await using var p = new PantallaSinNavegador(servicios);
        await p.AbrirAsync<ImpresionesPorCobrar>(new()
        {
            [nameof(ImpresionesPorCobrar.Caja)] = caja, [nameof(ImpresionesPorCobrar.Sesion)] = sesion,
            [nameof(ImpresionesPorCobrar.AlAgregar)] = EventCallback.Factory.Create<ImpresionesPorCobrar.Elegidas>(this, e => agregadas = e),
        });
        await p.EsperarAsync(t => t.Contains("Sin vista.pdf"), "las tarjetas");
        await CajaConVariasImpresoras.EsperarAsync(async () => (await p.LeerAsync()).Elementos.Any(e => e.Etiqueta == "img"
            && e.Atributos.GetValueOrDefault("src") is string src && src.EndsWith(miniatura, StringComparison.Ordinal)), "la miniatura");
        var primera = $"imp-m{sinVista.Id:N}";
        var segunda = $"imp-m{conVista.Id:N}";

        // La miniatura lleva lo que caja.js enseña en grande al pasar el mouse; la ayuda del panel dice la tecla.
        var mini = Assert.Single((await p.LeerAsync()).Elementos, e => e.Etiqueta == "img" && e.Atributos.GetValueOrDefault("data-foto-clave") as string == $"m{conVista.Id:N}");
        // La grande la pide caja.js a la venta (FotoGrande) con su clave (2026-12-02); la tarjeta lleva la chica.
        Assert.Equal(("pedir", $"m{conVista.Id:N}"), (mini.Atributos["data-foto"], mini.Atributos["data-foto-clave"]));
        Assert.Equal("Credencial.pdf", mini.Atributos["data-foto-nombre"]);
        Assert.Contains("Ctrl+Espacio ver en grande", PantallaSinNavegador.Limpio(await p.TextoAsync()));
        Assert.Null(await VistazoAsync(p));

        // Ctrl+Espacio en la primera (la más nueva, sin vista previa): se abre y lo dice; no la elige.
        await CtrlEspacioAsync(p, primera);
        var vistazo = await VistazoAsync(p);
        Assert.NotNull(vistazo);
        Assert.Contains("Sin vista.pdf", vistazo.Texto);
        Assert.Contains("no tiene vista previa", vistazo.Texto);
        Assert.Null(await SrcDelVistazoAsync(p));
        Assert.Equal("false", (await p.PorIdAsync(primera)).Atributos["aria-checked"]);

        // ↓ pasa a la otra y el vistazo la sigue, ya con su miniatura.
        await p.TeclaAsync(primera, "ArrowDown");
        Assert.Contains(pagina.Llamadas, l => l.Funcion == "enfocar" && Equals(l.Argumentos?[0], $"#{segunda}"));
        Assert.Contains("Credencial.pdf", (await VistazoAsync(p))!.Texto);
        Assert.EndsWith(miniatura, await SrcDelVistazoAsync(p));

        // Espacio la elige y el vistazo se queda; Ctrl+Espacio lo cierra.
        await p.TeclaAsync(segunda, " ");
        Assert.Equal("true", (await p.PorIdAsync(segunda)).Atributos["aria-checked"]);
        Assert.NotNull(await VistazoAsync(p));
        await CtrlEspacioAsync(p, segunda);
        Assert.Null(await VistazoAsync(p));

        // Otra vez abierto, el clic (lo que hace caja.js con Esc) lo cierra y el cursor regresa a su tarjeta.
        await CtrlEspacioAsync(p, segunda);
        var llamadas = pagina.Llamadas.Count;
        await p.OprimirAsync((await VistazoAsync(p))!);
        Assert.Null(await VistazoAsync(p));
        Assert.Contains(pagina.Llamadas.Skip(llamadas), l => l.Funcion == "enfocar" && Equals(l.Argumentos?[0], $"#{segunda}"));

        // Enter con el vistazo abierto lo cierra y agrega lo elegido, como siempre.
        await CtrlEspacioAsync(p, segunda);
        await p.TeclaAsync(segunda, "Enter");
        Assert.Equal([conVista.Id], agregadas!.DelModulo.Select(t => t.Id));
        Assert.Null(await VistazoAsync(p));
        Assert.Empty(p.Errores);
    }
}
