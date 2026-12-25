using System.Net.Http.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using PapeleriaPos.Impresiones.Contratos;
using PapeleriaPos.Impresiones.Pruebas.ControlPrint;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Interfaz.Componentes;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Pruebas.Servicio;
using SkiaSharp;
using static PapeleriaPos.Impresiones.Pruebas.ControlPrint.PorCobrarDePrueba;

namespace PapeleriaPos.Pruebas.Interfaz;

/// <summary>
/// Al abrir F2 con varias impresiones por cobrar (módulo y Control Print) cuyas miniaturas completas superan el tope de
/// memoria del caché de originales, las miniaturas de arriba aparecían ~1 segundo y desaparecían por completo al pedir el resto.
/// Con las miniaturas chicas en su propio caché (y LRU), las tarjetas conservan su miniatura al abrir, al confirmar por detrás
/// y al volver a abrir F2.
/// </summary>
public sealed class MiniaturasEnF2Tests(ServicioConVariasImpresoras servicio) : IClassFixture<ServicioConVariasImpresoras>
{
    private static byte[] PngGrande()
    {
        using var bitmap = new SKBitmap(320, 414);
        var azar = new Random(19);
        var pixeles = new byte[320 * 414 * 4];
        azar.NextBytes(pixeles);
        for (var i = 3; i < pixeles.Length; i += 4)
            pixeles[i] = 255;
        System.Runtime.InteropServices.Marshal.Copy(pixeles, 0, bitmap.GetPixels(), pixeles.Length);
        using var datos = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return datos.ToArray();
    }

    private static async Task<HashSet<string>> ClavesConMiniaturaAsync(PantallaSinNavegador p) =>
        (await p.LeerAsync()).Elementos
            .Where(e => e.Etiqueta == "img" && e.Atributos.GetValueOrDefault("data-foto-clave") is string)
            .Select(e => (string)e.Atributos["data-foto-clave"]!)
            .ToHashSet(StringComparer.Ordinal);

    [Fact]
    public async Task Modulo_con_muchas_impresiones_las_miniaturas_de_arriba_no_desaparecen_despues_de_cargar_las_de_abajo()
    {
        var (http, caja, _, _) = await ApiDeImpresoras.AbrirAsync(servicio.Fabrica);
        var png = PngGrande();
        var pngBase64 = Convert.ToBase64String(png);
        var ahora = DateTime.UtcNow;

        // 60 trabajos con PNG grande (~250 KB -> ~667 KB UTF-16 c/u, ~40 MB en total > 16 MB): el primer lote (40) supera el tope anterior.
        var trabajos = new List<TrabajoMedidoDto>(60);
        for (var i = 0; i < 60; i++)
        {
            var trabajo = ApiDeImpresoras.Trabajo(caja, $"Trabajo {i:00}.pdf", 1, ahora.AddMinutes(-3 * i), null) with
            {
                MiniaturaBase64 = pngBase64,
            };
            trabajos.Add(trabajo);
            await ApiDeImpresoras.Leer<object>(await http.PostAsJsonAsync("api/impresiones", trabajo));
        }

        var conexion = new ConexionCaja { Servicio = new Uri("http://localhost/"), CajaId = caja.Id };
        await using var servicios = new ServiceCollection()
            .AddSingleton(conexion)
            .AddSingleton(new ClienteCaja(servicio.Fabrica.CreateClient(), conexion))
            .AddSingleton<IJSRuntime>(new PaginaQueContesta())
            .BuildServiceProvider();
        var cliente = servicios.GetRequiredService<ClienteCaja>();
        var sesion = await cliente.EntrarAsync("cajero", "1111");

        var masNueva = $"m{trabajos[0].Id:N}";
        var masVieja = $"m{trabajos[^1].Id:N}";

        await using (var primera = new PantallaSinNavegador(servicios))
        {
            await primera.AbrirAsync<ImpresionesPorCobrar>(new()
            {
                [nameof(ImpresionesPorCobrar.Caja)] = caja,
                [nameof(ImpresionesPorCobrar.Sesion)] = sesion,
                [nameof(ImpresionesPorCobrar.AlAgregar)] = EventCallback.Factory.Create<ImpresionesPorCobrar.Elegidas>(this, _ => { }),
            });

            // Esperar hasta que la última tarjeta de la lista (el segundo lote) también haya recibido su miniatura.
            await CajaConVariasImpresoras.EsperarAsync(
                async () => (await ClavesConMiniaturaAsync(primera)).Contains(masVieja),
                "las miniaturas hasta la última tarjeta");

            var visibles = await ClavesConMiniaturaAsync(primera);
            Assert.Contains(masNueva, visibles);
            Assert.All(trabajos, t => Assert.Contains($"m{t.Id:N}", visibles));
            Assert.Empty(primera.Errores);
        }

        // Segunda apertura con UltimaListaDeF2 y un trabajo nuevo en el servidor (ConfirmarAlAbrirAsync refresca la lista).
        var nuevo = ApiDeImpresoras.Trabajo(caja, "Recién llegado.pdf", 1, ahora.AddMinutes(1), null) with
        {
            MiniaturaBase64 = pngBase64,
        };
        await ApiDeImpresoras.Leer<object>(await http.PostAsJsonAsync("api/impresiones", nuevo));
        var claveNuevo = $"m{nuevo.Id:N}";

        await using var segunda = new PantallaSinNavegador(servicios);
        await segunda.AbrirAsync<ImpresionesPorCobrar>(new()
        {
            [nameof(ImpresionesPorCobrar.Caja)] = caja,
            [nameof(ImpresionesPorCobrar.Sesion)] = sesion,
            [nameof(ImpresionesPorCobrar.AlAgregar)] = EventCallback.Factory.Create<ImpresionesPorCobrar.Elegidas>(this, _ => { }),
        });

        await CajaConVariasImpresoras.EsperarAsync(
            async () => (await ClavesConMiniaturaAsync(segunda)).Contains(claveNuevo),
            "la miniatura del recién llegado tras confirmar");

        var trasConfirmar = await ClavesConMiniaturaAsync(segunda);
        Assert.Contains(masNueva, trasConfirmar);
        Assert.Contains(masVieja, trasConfirmar);
        Assert.All(trabajos, t => Assert.Contains($"m{t.Id:N}", trasConfirmar));
        Assert.Empty(segunda.Errores);
    }

    [Fact]
    public async Task ControlPrint_con_muchas_impresiones_las_miniaturas_de_arriba_no_desaparecen()
    {
        var png = PngGrande();
        var ahora = DateTime.UtcNow;
        await using var controlPrint = await ServidorControlPrintFalso.IniciarAsync(Codigo);
        controlPrint.CambiarTrabajos(lista =>
        {
            for (var i = 0; i < 60; i++)
            {
                var t = Trabajo(2000 + i, ahora.AddMinutes(-3 * i), precio: 5, documento: $"CP {i:00}.pdf");
                t.Thumbnail = png;
                lista.Add(t);
            }
        });

        await using var propio = await ServicioDePrueba.CrearAsync(ControlPrintEnLaCajaTests.Ajustes(controlPrint));
        ControlPrintEnLaCajaTests.SinPrisaAlCobrar(propio);
        var http = propio.Fabrica.CreateClient();
        var caja = (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single();

        var conexion = new ConexionCaja { Servicio = new Uri("http://localhost/"), CajaId = caja.Id };
        await using var servicios = new ServiceCollection()
            .AddSingleton(conexion)
            .AddSingleton(new ClienteCaja(propio.Fabrica.CreateClient(), conexion))
            .AddSingleton<IJSRuntime>(new PaginaQueContesta())
            .BuildServiceProvider();
        var cliente = servicios.GetRequiredService<ClienteCaja>();
        var sesion = await cliente.EntrarAsync("cajero", "1111");

        // Esperar a que el servicio tenga los 60 trabajos de Control Print.
        var limite = DateTime.UtcNow.AddSeconds(30);
        while ((await cliente.ColaControlPrintAsync(caja.SucursalId, sesion.UsuarioId))?.Trabajos.Count != 60 && DateTime.UtcNow < limite)
            await Task.Delay(50);

        await using var p = new PantallaSinNavegador(servicios);
        await p.AbrirAsync<ImpresionesPorCobrar>(new()
        {
            [nameof(ImpresionesPorCobrar.Caja)] = caja,
            [nameof(ImpresionesPorCobrar.Sesion)] = sesion,
            [nameof(ImpresionesPorCobrar.AlAgregar)] = EventCallback.Factory.Create<ImpresionesPorCobrar.Elegidas>(this, _ => { }),
        });

        // La cola se ordena del más nuevo (2000) al más viejo (2059).
        await CajaConVariasImpresoras.EsperarAsync(
            async () => (await ClavesConMiniaturaAsync(p)).Contains("c2059"),
            "las miniaturas de Control Print hasta la última tarjeta");

        var visibles = await ClavesConMiniaturaAsync(p);
        Assert.Contains("c2000", visibles);
        Assert.Equal(60, visibles.Count);
        Assert.Empty(p.Errores);
    }

    [Fact]
    public async Task Si_el_cache_de_completas_recorta_las_tarjetas_siguen_con_miniatura_y_el_vistazo_recupera_la_completa()
    {
        var (http, caja, _, _) = await ApiDeImpresoras.AbrirAsync(servicio.Fabrica);
        var png = PngGrande();
        var pngBase64 = Convert.ToBase64String(png);
        var ahora = DateTime.UtcNow;

        // 90 trabajos × ~850 KB UTF-16 ≈ 76 MB > TopeBytesMiniaturas (64 MB): el caché de PNG completas recorta las primeras.
        var trabajos = new List<TrabajoMedidoDto>(90);
        for (var i = 0; i < 90; i++)
        {
            var trabajo = ApiDeImpresoras.Trabajo(caja, $"Grande {i:00}.pdf", 1, ahora.AddMinutes(-3 * i), null) with
            {
                MiniaturaBase64 = pngBase64,
            };
            trabajos.Add(trabajo);
            await ApiDeImpresoras.Leer<object>(await http.PostAsJsonAsync("api/impresiones", trabajo));
        }

        var conexion = new ConexionCaja { Servicio = new Uri("http://localhost/"), CajaId = caja.Id };
        await using var servicios = new ServiceCollection()
            .AddSingleton(conexion)
            .AddSingleton(new ClienteCaja(servicio.Fabrica.CreateClient(), conexion))
            .AddSingleton<IJSRuntime>(new PaginaQueContesta())
            .BuildServiceProvider();
        var cliente = servicios.GetRequiredService<ClienteCaja>();
        var sesion = await cliente.EntrarAsync("cajero", "1111");

        var masNueva = $"m{trabajos[0].Id:N}";
        var masVieja = $"m{trabajos[^1].Id:N}";

        await using var p = new PantallaSinNavegador(servicios);
        await p.AbrirAsync<ImpresionesPorCobrar>(new()
        {
            [nameof(ImpresionesPorCobrar.Caja)] = caja,
            [nameof(ImpresionesPorCobrar.Sesion)] = sesion,
            [nameof(ImpresionesPorCobrar.AlAgregar)] = EventCallback.Factory.Create<ImpresionesPorCobrar.Elegidas>(this, _ => { }),
        });

        await CajaConVariasImpresoras.EsperarAsync(
            async () => (await ClavesConMiniaturaAsync(p)).Contains(masVieja),
            "todas las miniaturas chicas aunque se recorte el caché de completas");

        // El caché de completas sí recortó la primera para cuidar la memoria, pero la tarjeta conserva su miniatura chica.
        Assert.Null(cliente.MiniaturaImpresionGuardada(trabajos[0].Id));
        Assert.NotNull(cliente.MiniaturaChicaGuardada(masNueva));
        var visibles = await ClavesConMiniaturaAsync(p);
        Assert.Contains(masNueva, visibles);
        Assert.All(trabajos, t => Assert.Contains($"m{t.Id:N}", visibles));

        // Ctrl+Espacio en la tarjeta recortada enseña al instante la chica y vuelve a traer la completa bajo demanda.
        await p.DispararAsync(await p.PorIdAsync($"imp-{masNueva}"), "onkeydown", new KeyboardEventArgs { Key = " ", CtrlKey = true });
        await CajaConVariasImpresoras.EsperarAsync(
            async () => ((await p.LeerAsync()).Elementos.SingleOrDefault(e => e.Clase == "imp-vistazo-img")?.Atributos["src"] as string)
                ?.StartsWith("data:image/png;base64,", StringComparison.Ordinal) == true,
            "la miniatura completa en el vistazo");
        Assert.Equal($"data:image/png;base64,{pngBase64}", cliente.MiniaturaImpresionGuardada(trabajos[0].Id));
        Assert.Empty(p.Errores);
    }

    [Fact]
    public void CacheMiniaturas_usa_LRU_limpia_en_Olvidar_y_conserva_una_entrada_mayor_al_tope()
    {
        var cache = new ClienteCaja.CacheMiniaturas<string>(3, 20, StringComparer.Ordinal);
        cache.Guardar("a", "1234"); // 8 B
        cache.Guardar("b", "1234"); // 16 B
        // Tocar "a" la vuelve más reciente que "b".
        Assert.True(cache.TryGetValue("a", out _));
        cache.Guardar("c", "1234"); // 16 B tras recortar "b" (24 > 20)

        Assert.True(cache.TryGetValue("a", out _));
        Assert.False(cache.TryGetValue("b", out _));
        Assert.True(cache.TryGetValue("c", out _));
        Assert.Equal((2, 16L), (cache.Cantidad, cache.Bytes));

        cache.Olvidar(["c"]);
        Assert.False(cache.TryGetValue("a", out _));
        Assert.True(cache.TryGetValue("c", out _));
        Assert.Equal((1, 8L), (cache.Cantidad, cache.Bytes));

        // Una sola entrada mayor al tope en bytes recorta las demás y no se elimina sola.
        cache.Guardar("grande", "12345678901"); // 22 B > 20 B
        Assert.False(cache.TryGetValue("c", out _));
        Assert.True(cache.TryGetValue("grande", out var valor));
        Assert.Equal("12345678901", valor);
        Assert.Equal((1, 22L), (cache.Cantidad, cache.Bytes));
    }
}
