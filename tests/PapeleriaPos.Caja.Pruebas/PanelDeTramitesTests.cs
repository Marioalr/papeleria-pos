using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.AspNetCore.Components.WebView.Wpf;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using PapeleriaPos.Interfaz;
using Xunit.Abstractions;
using Xunit.Sdk;
using ComponentBase = Microsoft.AspNetCore.Components.ComponentBase;

namespace PapeleriaPos.Caja.Pruebas;

/// <summary>
/// El panel de los trámites de verdad (2026-12-08): «/curp» nunca abrió en la tienda («La página oficial no abrió aquí») y ninguna
/// prueba creaba el panel; las de Linux usan uno falso. Aquí se arma como en la caja (MainWindow): la página de la caja en una
/// <see cref="VistaDeLaCaja"/>, la capa encima, y el panel con su propio navegador (PR #379: con el de la página de la caja, crear el panel
/// tronaba siempre con 0x8007139F). Nunca va a internet: abre una página en blanco. La carpeta del navegador del panel es una temporal:
/// nunca la de la PC. Sin WebView2 falla con su error; si algo se queda esperando, falla por tiempo.
/// </summary>
public sealed class PanelDeTramitesTests(ITestOutputHelper salida) : IDisposable
{
    private static readonly TimeSpan Plazo = TimeSpan.FromSeconds(180);

    private readonly string _carpeta = Directory.CreateTempSubdirectory("panel-tramites-").FullName;

    private string CarpetaDelNavegador => Path.Combine(_carpeta, "tramites-navegador");

    public void Dispose()
    {
        try
        {
            Directory.Delete(_carpeta, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // El navegador del panel puede tardar en soltar su carpeta: es temporal.
        }
    }

    [Fact]
    public async Task El_panel_abre_dos_tramites_seguidos_con_su_propio_navegador_privado()
    {
        var resultado = await EnUnaVentanaAsync(async (ventana, vista, capa) =>
        {
            var panel = Panel(ventana, vista, capa);
            var primero = await AbrirAsync(panel, capa, "el primero");
            // Medido, no supuesto: ¿el SDK da el mismo objeto si se le pide dos veces el entorno del MISMO panel abierto?
            var pagina = capa.Children.OfType<WebView2>().Last().CoreWebView2;
            var mismoObjeto = ReferenceEquals(pagina.Environment, pagina.Environment);
            await CerrarAsync(panel, "el primero");
            var segundo = await AbrirAsync(panel, capa, "el segundo");
            await CerrarAsync(panel, "el segundo");
            return (primero, segundo, mismoObjeto, Caja: vista.WebView.CoreWebView2.Environment.UserDataFolder, Creados: panel.NavegadoresCreados);
        });

        salida.WriteLine($"Primer trámite (crea el navegador): {resultado.primero.Tardo.TotalMilliseconds:0} ms; segundo: {resultado.segundo.Tardo.TotalMilliseconds:0} ms.");
        salida.WriteLine($"ENVOLTURA ReferenceEquals(pagina.Environment, pagina.Environment) en un mismo panel abierto: {resultado.mismoObjeto}");
        foreach (var abierto in new[] { resultado.primero, resultado.segundo })
            Revisar(abierto, resultado.Caja);
        // El segundo trámite usa el mismo navegador del panel: se creó una sola vez. Todos los paneles usan ese entorno porque AbrirAsync
        // se lo pasa a ArrancarAsync (EnsureCoreWebView2Async), y Revisar sigue pidiendo su carpeta. No se comparan los
        // CoreWebView2Environment de cada panel con Assert.Same: con 0862a323 eran objetos distintos aunque fuera el mismo navegador
        // (la línea «ENVOLTURA» de arriba mide si el SDK da uno nuevo cada vez que se le pide).
        Assert.Equal(1, resultado.Creados);
    }

    [Fact]
    public async Task Abrir_otro_mientras_el_de_antes_se_cierra_espera_o_lo_suelta_y_abre()
    {
        var antes = TramiteEnCurso.EsperaDelCierre;
        try
        {
            var resultado = await EnUnaVentanaAsync(async (ventana, vista, capa) =>
            {
                var panel = Panel(ventana, vista, capa);
                // Con su espera de siempre: el nuevo espera a que el de antes termine de cerrarse.
                var primero = await PrimerClienteAsync(panel, capa, "el primero");
                var esperando = await SiguienteClienteAsync(panel, capa, "el que espera el cierre");
                // Sin espera: el de antes se suelta como esté (SoltarElDeAntes) y el nuevo abre igual. Es el camino de un cierre que no
                // regresa (corrida 48376735110), forzado en cada corrida: aquí el borrado apenas empezó, no está atorado.
                TramiteEnCurso.EsperaDelCierre = TimeSpan.Zero;
                var soltando = await SiguienteClienteAsync(panel, capa, "el que suelta al de antes");
                await CerrarAsync(panel, "el que suelta al de antes");
                return (Vueltas: new List<Vuelta> { primero, esperando, soltando }, Caja: vista.WebView.CoreWebView2.Environment.UserDataFolder);
            });
            var (vueltas, caja) = resultado;
            // El forzado escribe su renglón (y si el borrado pendiente regresó después de soltarlo). Se acepta además uno que no se forzó.
            CierresSoltados("SOLTAR", vueltas, CierresSoltadosQueSeAceptan + 1);
            Assert.True(vueltas[2].SeSoltoElDeAntes, "Con EsperaDelCierre en cero, la caja no soltó el de antes.");
            Assert.Contains("se soltó para abrir otro", LoQueSeAnoto());
            // Cada uno, también el que abrió tras soltar el de antes: el de antes fuera de la capa y nada del cliente de antes en el suyo.
            foreach (var vuelta in vueltas)
                Revisar(vuelta, caja);
        }
        finally
        {
            TramiteEnCurso.EsperaDelCierre = antes;
        }
    }

    /// <summary>Cuántos clientes seguidos en la prueba de la hora pico.</summary>
    private const int Clientes = 15;

    [Fact]
    public async Task En_la_hora_pico_cada_cliente_abre_su_tramite_en_cuanto_se_cierra_el_de_antes()
    {
        // El dueño (2026-12-08): un par de horas seguidas, CURP tras CURP (bajarla, imprimirla, una o dos copias, cobrar, el siguiente).
        // El siguiente /curp se pide en cuanto se cobró: el panel de antes todavía se está cerrando (borrando lo de su perfil) y el
        // nuevo espera a que termine (hasta EsperaDelCierre). Cada vuelta abre y carga, con el mismo navegador. Lo que se mide es lo
        // del panel con about:blank: lo que tarda la página oficial va encima y solo se mide en la tienda.
        var resultado = await EnUnaVentanaAsync(async (ventana, vista, capa) =>
        {
            var panel = Panel(ventana, vista, capa);
            var vueltas = new List<Vuelta> { await PrimerClienteAsync(panel, capa, "cliente 1") };
            for (var i = 1; i < Clientes; i++)
                vueltas.Add(await SiguienteClienteAsync(panel, capa, $"cliente {i + 1}"));
            // Lo que tarda el cierre solo (borrar lo del perfil), esperándolo.
            var reloj = Stopwatch.StartNew();
            await CerrarAsync(panel, $"cliente {Clientes}");
            var cierre = reloj.Elapsed;
            // Sin panel un rato (entre clientes, sin prisa): ¿su navegador sigue vivo, o el siguiente lo vuelve a arrancar?
            var navegadorAntes = vueltas[^1].Navegador;
            await Task.Delay(TimeSpan.FromSeconds(5));
            var sigueVivo = Vivo(navegadorAntes);
            var despues = await PrimerClienteAsync(panel, capa, "el de después de 5 s sin panel");
            // Y el cliente que sigue en cuanto se cobró: ¿los ~2 s del cliente 2 se pagan una vez por caja, o cada vez que el navegador
            // vuelve a arrancar tras estar sin panel?
            var siguienteDespues = await SiguienteClienteAsync(panel, capa, "el siguiente, en cuanto se cobró");
            await CerrarAsync(panel, "el siguiente, en cuanto se cobró");
            return (vueltas, cierre, sigueVivo, despues, siguienteDespues, navegadorAntes,
                Caja: vista.WebView.CoreWebView2.Environment.UserDataFolder, Creados: panel.NavegadoresCreados,
                QuedanPaneles: capa.Children.OfType<WebView2>().Count());
        });

        var (vueltas, cierre, sigueVivo, despues, siguienteDespues, navegadorAntes, caja, creados, quedanPaneles) = resultado;
        for (var i = 0; i < vueltas.Count; i++)
            salida.WriteLine($"HORA PICO cliente {i + 1}: " + (i == 0 ? $"{vueltas[i].Abierto.Tardo.TotalMilliseconds:0} ms (crea el navegador)" : Partes(vueltas[i]))
                + $"; navegador {vueltas[i].Navegador}; memoria del navegador del panel {vueltas[i].Megas:0} MB");
        salida.WriteLine($"HORA PICO cierre solo (ClearBrowsingDataAsync y soltar el panel): {cierre.TotalMilliseconds:0} ms");
        salida.WriteLine($"HORA PICO 5 s sin panel: navegador {(sigueVivo ? "sigue vivo" : "terminó")}; el siguiente tardó {despues.Abierto.Tardo.TotalMilliseconds:0} ms "
            + $"({(navegadorAntes == despues.Navegador ? "mismo navegador" : "navegador nuevo")})");
        salida.WriteLine($"HORA PICO el cliente que sigue, en cuanto se cobró: {Partes(siguienteDespues)}; navegador {siguienteDespues.Navegador}");
        var todas = vueltas.Append(despues).Append(siguienteDespues).ToList();
        CierresSoltados("HORA PICO", todas);
        foreach (var vuelta in todas)
            Revisar(vuelta, caja);
        // Un solo navegador del panel para todos, también después de que el suyo terminó por estar sin panel.
        Assert.Equal(1, creados);
        // Tras el último cierre esperado no queda ningún panel en la capa.
        Assert.Equal(0, quedanPaneles);
    }

    /// <summary>Cuántos clientes seguidos en la vuelta larga.</summary>
    private const int ClientesDeLaVueltaLarga = 100;

    /// <summary>
    /// La vuelta larga entera: por debajo del corte por inactividad del CI (10 min, --blame-hang), para que una espera que no regresa
    /// falle aquí, con su paso, y no en el corte sin decir nada (Pruebas 48274475025). Cada cliente tarda ~0.2 s.
    /// </summary>
    private static readonly TimeSpan PlazoDeLaVueltaLarga = TimeSpan.FromMinutes(8);

    [Fact]
    public async Task Cien_clientes_seguidos_no_dejan_paneles_en_la_capa()
    {
        // Solo se anota la memoria (no hay un límite de MB que pedir); lo único que se pide es que al final no quede ningún panel.
        var resultado = await EnUnaVentanaAsync(async (ventana, vista, capa) =>
        {
            var panel = Panel(ventana, vista, capa);
            var vueltas = new List<Vuelta> { await PrimerClienteAsync(panel, capa, "cliente 1") };
            for (var i = 1; i < ClientesDeLaVueltaLarga; i++)
                vueltas.Add(await SiguienteClienteAsync(panel, capa, $"cliente {i + 1}"));
            await CerrarAsync(panel, $"cliente {ClientesDeLaVueltaLarga}");
            return (vueltas, Caja: vista.WebView.CoreWebView2.Environment.UserDataFolder, Creados: panel.NavegadoresCreados,
                QuedanPaneles: capa.Children.OfType<WebView2>().Count());
        }, PlazoDeLaVueltaLarga);

        var (vueltas, caja, creados, quedanPaneles) = resultado;
        foreach (var n in new[] { 1, 25, 50, 75, 100 })
            salida.WriteLine($"CIEN cliente {n}: memoria del navegador del panel {vueltas[n - 1].Megas:0} MB; {(n == 1 ? $"{vueltas[0].Abierto.Tardo.TotalMilliseconds:0} ms (crea el navegador)" : Partes(vueltas[n - 1]))}");
        var lento = Enumerable.Range(1, vueltas.Count - 1).MaxBy(i => vueltas[i].Abierto.Tardo);
        salida.WriteLine($"CIEN el más lento (sin contar el primero): cliente {lento + 1}, {Partes(vueltas[lento])}");
        salida.WriteLine($"CIEN navegadores distintos: {vueltas.Select(v => v.Navegador).Distinct().Count()}; creados por el panel: {creados}");
        CierresSoltados("CIEN", vueltas);
        foreach (var vuelta in vueltas)
            Revisar(vuelta, caja);
        Assert.Equal(0, quedanPaneles);
    }

    /// <summary>
    /// Cierres del de antes que la caja soltó en una prueba (no regresaron en <see cref="TramiteEnCurso.EsperaDelCierre"/>) que todavía
    /// se aceptan: uno. Hasta la corrida 48376735110 no se había visto ninguno (el más lento conocido, 5.5 s); uno solo en una corrida puede
    /// ser el equipo del CI ocupado, y la caja lo aguanta (el cliente espera 10 s de más). Dos en la misma prueba ya no es un tropiezo.
    /// </summary>
    private const int CierresSoltadosQueSeAceptan = 1;

    /// <summary>Escribe cada cierre que la caja soltó, con lo que esperó ese cliente, y falla si son más de los que se aceptan.</summary>
    private void CierresSoltados(string prueba, IReadOnlyList<Vuelta> vueltas, int aceptados = CierresSoltadosQueSeAceptan)
    {
        var soltados = vueltas.Where(v => v.SeSoltoElDeAntes).ToList();
        foreach (var vuelta in soltados)
            salida.WriteLine($"{prueba} {vuelta.Quien}: el de antes no se cerró en {TramiteEnCurso.EsperaDelCierre.TotalSeconds:0} s y la caja lo soltó "
                + $"(«se soltó para abrir otro»); este cliente esperó {vuelta.Abierto.Tardo.TotalMilliseconds:0} ms hasta la página lista; el cierre "
                + (vuelta.CerroElDeAntes ? $"regresó a los {vuelta.EsperandoElCierre.TotalMilliseconds:0} ms" : $"no regresó en {LimiteDelCierre.TotalSeconds:0} s"));
        Assert.True(soltados.Count <= aceptados,
            $"La caja soltó {soltados.Count} cierres del de antes ({string.Join(", ", soltados.Select(v => v.Quien))}); se aceptan {aceptados}.");
    }

    /// <summary>
    /// Un cliente de la hora pico: lo suyo (<see cref="Abierto"/>), y del de antes, si su cierre regresó y cuándo, si la caja lo soltó, y si
    /// su WebView2 sigue en la capa. <c>RastroDeAntes</c> y <c>RastroPropio</c>: ver <see cref="DejarRastroAsync"/>.
    /// </summary>
    private sealed record Vuelta(string Quien, Abierto Abierto, int Navegador, double Megas, int RastroPropio, TimeSpan EsperandoElCierre = default,
        bool CerroElDeAntes = true, bool SeSoltoElDeAntes = false, bool QuedoElDeAntes = false, int RastroDeAntes = 0);

    /// <summary>
    /// El primero (o el primero tras un rato sin panel): abre sin otro cerrándose, revisa que no traiga nada de un cliente de antes (tras
    /// un cierre esperado) y deja su rastro para el siguiente.
    /// </summary>
    private async Task<Vuelta> PrimerClienteAsync(PanelDeTramitesDeWindows panel, Canvas capa, string quien)
    {
        var abierto = await AbrirAsync(panel, capa, quien);
        var rastroDeAntes = abierto.AlAbrir is null && abierto.Resultado == "cargó" ? await RastroAsync(capa) : 0;
        return new Vuelta(quien, abierto, NavegadorDe(capa), Megas(abierto.Entorno), await DejarRastroAsync(abierto, capa), RastroDeAntes: rastroDeAntes);
    }

    /// <summary>
    /// <paramref name="quien"/> pide el suyo en cuanto se cobró: el de antes se cierra mientras abre el suyo. El cierre de antes se espera
    /// con el límite de la caja (<see cref="LimiteDelCierre"/>), no sin límite: en la caja nadie lo espera más que eso. Si no regresa, la
    /// caja ya lo soltó (a los <see cref="TramiteEnCurso.EsperaDelCierre"/>, al abrir el suyo) y su WebView2 ya no está: puede no regresar
    /// nunca (corrida 48376735110). Eso no falla aquí; falla que no regrese y la caja no lo haya soltado (el registro no lo dice), que abrir
    /// el suyo no regrese (<see cref="AbrirAsync"/>, con su límite) o que se suelten más de <see cref="CierresSoltadosQueSeAceptan"/>.
    /// </summary>
    private async Task<Vuelta> SiguienteClienteAsync(PanelDeTramitesDeWindows panel, Canvas capa, string quien)
    {
        var deAntes = capa.Children.OfType<WebView2>().LastOrDefault();
        var soltadosAntes = VecesSoltado();
        var desde = Stopwatch.StartNew();
        var cierreDeAntes = panel.CerrarAsync();
        var abriendo = AbrirAsync(panel, capa, quien, mientrasSeCierra: true);
        // Sin marcar: el último paso que empezó sigue siendo abrir el suyo (que también espera ese cierre, dentro del panel).
        var cerro = await Task.WhenAny(cierreDeAntes, Task.Delay(LimiteDelCierre)) == cierreDeAntes;
        var espera = desde.Elapsed;
        var abierto = await abriendo;
        if (cerro)
            await cierreDeAntes;
        var seSolto = VecesSoltado() > soltadosAntes;
        if (!cerro && !seSolto)
            throw new XunitException($"Se quedó en «{quien}: esperar que se cierre el de antes (ClearBrowsingDataAsync)»: no regresó en "
                + $"{LimiteDelCierre.TotalSeconds:0} s y la caja no lo soltó (el registro no dice «se soltó para abrir otro»).");
        var rastroDeAntes = abierto.AlAbrir is null && abierto.Resultado == "cargó" ? await RastroAsync(capa) : 0;
        return new Vuelta(quien, abierto, NavegadorDe(capa), Megas(abierto.Entorno), await DejarRastroAsync(abierto, capa), espera, cerro, seSolto,
            QuedoElDeAntes: deAntes is not null && capa.Children.Contains(deAntes), RastroDeAntes: rastroDeAntes);
    }

    /// <summary>Cuántas veces dice el registro que la caja soltó el de antes para abrir otro.</summary>
    private int VecesSoltado()
    {
        var anotado = LoQueSeAnoto();
        const string soltado = "se soltó para abrir otro";
        var veces = 0;
        for (var i = anotado.IndexOf(soltado, StringComparison.Ordinal); i >= 0; i = anotado.IndexOf(soltado, i + soltado.Length, StringComparison.Ordinal))
            veces++;
        return veces;
    }

    /// <summary>
    /// Lo que deja un cliente en su panel, como lo que deja la página oficial: una cookie (inventada, de un sitio que no existe). El panel del
    /// siguiente no debe tenerla (<see cref="RastroAsync"/>): es InPrivate y el de antes se limpió, o se soltó («Es InPrivate: lo que guardó
    /// se va con él», <see cref="PanelDeTramitesDeWindows"/>). Regresa cuántas tiene el suyo después de dejarla: 1, o la revisión no prueba nada.
    /// </summary>
    private static async Task<int> DejarRastroAsync(Abierto abierto, Canvas capa)
    {
        if (abierto.AlAbrir is not null || abierto.Resultado != "cargó")
            return 0;
        var cookies = PaginaDe(capa).CookieManager;
        cookies.AddOrUpdateCookie(cookies.CreateCookie("cliente-de-antes", "1", SitioDelRastro.Host, "/"));
        return await RastroAsync(capa);
    }

    /// <summary>Cuántas cookies del sitio del rastro tiene el panel de ahora.</summary>
    private static async Task<int> RastroAsync(Canvas capa) => (await PaginaDe(capa).CookieManager.GetCookiesAsync(SitioDelRastro.AbsoluteUri)).Count;

    private static readonly Uri SitioDelRastro = new("https://cliente-de-antes.example/");

    private static CoreWebView2 PaginaDe(Canvas capa) => capa.Children.OfType<WebView2>().Last().CoreWebView2;

    /// <summary>
    /// Lo que se le pide a cada cliente: lo de <see cref="Revisar(Abierto, string)"/> (abrió sin tronar, cargó, perfil «Tramites» InPrivate,
    /// en la carpeta del panel y no en la de la caja); que el WebView2 del de antes ya no esté en la capa; y que su panel sea uno nuevo,
    /// sin nada del cliente de antes (que el de antes sí tenía: <c>RastroPropio</c>), también cuando la caja soltó el de antes.
    /// </summary>
    private void Revisar(Vuelta vuelta, string carpetaDeLaCaja)
    {
        Revisar(vuelta.Abierto, carpetaDeLaCaja);
        Assert.False(vuelta.QuedoElDeAntes, $"{vuelta.Quien}: el panel de antes sigue en la capa.");
        Assert.True(vuelta.RastroPropio == 1, $"{vuelta.Quien}: no se pudo dejar la cookie del cliente ({vuelta.RastroPropio}): la revisión del siguiente no probaría nada.");
        Assert.True(vuelta.RastroDeAntes == 0, $"{vuelta.Quien}: su panel tiene {vuelta.RastroDeAntes} cookie(s) del cliente de antes"
            + $"{(vuelta.SeSoltoElDeAntes ? " (la caja soltó el de antes)" : "")}.");
    }

    /// <summary>Lo que tardó un cliente, partido: esperando que se cerrara el de antes, y lo suyo (crear el panel y cargar).</summary>
    private static string Partes(Vuelta vuelta) => !vuelta.CerroElDeAntes || vuelta.SeSoltoElDeAntes
        ? $"{vuelta.Abierto.Tardo.TotalMilliseconds:0} ms hasta la página lista; la caja soltó el de antes a los {TramiteEnCurso.EsperaDelCierre.TotalSeconds:0} s"
        : $"{vuelta.Abierto.Tardo.TotalMilliseconds:0} ms hasta la página lista = {vuelta.EsperandoElCierre.TotalMilliseconds:0} ms esperando que se cerrara el de antes"
        + $" + {(vuelta.Abierto.Tardo - vuelta.EsperandoElCierre).TotalMilliseconds:0} ms abriendo el suyo";

    [Fact]
    public async Task Con_un_WebView2_nuevo_instalado_sigue_con_el_de_antes_hasta_que_termina_solo()
    {
        // No es una actualización real de WebView2 (esa no se probó nunca): se marca como lo haría su aviso, NewBrowserVersionAvailable.
        // Microsoft pide esperar a que el navegador de antes termine antes de crear otro en la misma carpeta; en la hora pico la caja
        // sigue con el de antes.
        var resultado = await EnUnaVentanaAsync(async (ventana, vista, capa) =>
        {
            var panel = Panel(ventana, vista, capa);
            var primero = await AbrirAsync(panel, capa, "el de la versión de antes");
            var navegador = NavegadorDe(capa);
            panel.SeInstaloUnWebView2Nuevo();
            var vueltas = new List<Vuelta>();
            for (var i = 0; i < 3; i++)
                vueltas.Add(await SiguienteClienteAsync(panel, capa, $"cliente {i + 2} con la versión nueva instalada"));
            var creadosEnLaHoraPico = panel.NavegadoresCreados;
            await CerrarAsync(panel, "el último con la versión nueva instalada");
            // Sin panel: su navegador termina solo (en la hora pico terminó en menos de 5 s) y el panel lo suelta.
            var reloj = Stopwatch.StartNew();
            while (reloj.Elapsed < TimeSpan.FromSeconds(30) && !LoQueSeAnoto().Contains("el siguiente trámite usa el WebView2 nuevo"))
                await Task.Delay(100);
            var solto = reloj.Elapsed;
            var despues = await AbrirAsync(panel, capa, "el de después de que terminó el de antes");
            var navegadorDespues = NavegadorDe(capa);
            await CerrarAsync(panel, "el de después de que terminó el de antes");
            return (primero, vueltas, creadosEnLaHoraPico, solto, despues, navegador, navegadorDespues,
                Caja: vista.WebView.CoreWebView2.Environment.UserDataFolder, Creados: panel.NavegadoresCreados);
        });
        var (primero, vueltas, creadosEnLaHoraPico, solto, despues, navegador, navegadorDespues, caja, creados) = resultado;
        foreach (var vuelta in vueltas)
            salida.WriteLine($"VERSIÓN NUEVA cliente siguiente: {Partes(vuelta)}; navegador {vuelta.Navegador} (el de antes: {navegador})");
        salida.WriteLine($"VERSIÓN NUEVA sin panel: se soltó a los {solto.TotalMilliseconds:0} ms; el siguiente tardó {despues.Tardo.TotalMilliseconds:0} ms; "
            + $"navegador {navegadorDespues}; creados {creados}");
        Revisar(primero, caja);
        foreach (var vuelta in vueltas)
        {
            Revisar(vuelta.Abierto, caja);
            Assert.Equal(navegador, vuelta.Navegador);
        }
        Assert.Equal(1, creadosEnLaHoraPico);
        Assert.Contains("el siguiente trámite usa el WebView2 nuevo", LoQueSeAnoto());
        Revisar(despues, caja);
        Assert.Equal(2, creados);
    }

    [Fact]
    public async Task Si_su_navegador_se_cae_sin_panel_abierto_el_siguiente_tramite_crea_otro()
    {
        var resultado = await EnUnaVentanaAsync(async (ventana, vista, capa) =>
        {
            var panel = Panel(ventana, vista, capa);
            await AbrirAsync(panel, capa, "el primero");
            var navegador = NavegadorDe(capa);
            var deLaCaja = (int)vista.WebView.CoreWebView2.BrowserProcessId;
            await CerrarAsync(panel, "el primero");
            // En seguida, antes de que termine solo por estar sin panel (en la hora pico terminó en menos de 5 s).
            var anotado = await MatarAsync(navegador, deLaCaja);
            var siguiente = await AbrirAsync(panel, capa, "el siguiente");
            await CerrarAsync(panel, "el siguiente");
            return (anotado, siguiente, Caja: vista.WebView.CoreWebView2.Environment.UserDataFolder, Creados: panel.NavegadoresCreados);
        });
        salida.WriteLine($"CAÍDA SIN PANEL: «se cayó» anotado en {resultado.anotado.TotalMilliseconds:0} ms; el siguiente tardó {resultado.siguiente.Tardo.TotalMilliseconds:0} ms; creados {resultado.Creados}");
        Revisar(resultado.siguiente, resultado.Caja);
        Assert.Contains("el navegador del panel se cayó", LoQueSeAnoto());
        Assert.Equal(2, resultado.Creados);
    }

    [Fact]
    public async Task Si_su_navegador_se_cae_con_el_panel_abierto_el_siguiente_tramite_abre()
    {
        var resultado = await EnUnaVentanaAsync(async (ventana, vista, capa) =>
        {
            var panel = Panel(ventana, vista, capa);
            var primero = await AbrirAsync(panel, capa, "el primero");
            var navegador = NavegadorDe(capa);
            var deLaCaja = (int)vista.WebView.CoreWebView2.BrowserProcessId;
            var anotado = await MatarAsync(navegador, deLaCaja);
            // Lo que haría quien atiende: pide el siguiente trámite (abrir cierra el de antes).
            var siguiente = await AbrirAsync(panel, capa, "el siguiente");
            var paneles = capa.Children.OfType<WebView2>().Count();
            await CerrarAsync(panel, "el siguiente");
            return (primero, anotado, siguiente, paneles, Caja: vista.WebView.CoreWebView2.Environment.UserDataFolder, Creados: panel.NavegadoresCreados);
        });
        salida.WriteLine($"CAÍDA CON PANEL: el primero tardó {resultado.primero.Tardo.TotalMilliseconds:0} ms; «se cayó» anotado en {resultado.anotado.TotalMilliseconds:0} ms; "
            + $"el siguiente tardó {resultado.siguiente.Tardo.TotalMilliseconds:0} ms ({(resultado.siguiente.AlAbrir is { } ex ? $"tronó: {ex.GetType().Name}: {ex.Message}" : resultado.siguiente.Resultado)}); "
            + $"paneles en la capa: {resultado.paneles}; creados {resultado.Creados}");
        salida.WriteLine($"CAÍDA CON PANEL registro:{Environment.NewLine}{LoQueSeAnoto()}");
        Revisar(resultado.siguiente, resultado.Caja);
        Assert.True(resultado.siguiente.Tardo <= TramiteEnCurso.EsperaDelCierre + resultado.primero.Tardo + TimeSpan.FromSeconds(1),
            $"El siguiente tardó {resultado.siguiente.Tardo.TotalMilliseconds:0} ms: más que la espera del cierre y lo que tardó el primero.");
        // El panel muerto ya no está: solo el nuevo.
        Assert.Equal(1, resultado.paneles);
        Assert.Equal(2, resultado.Creados);
    }

    /// <summary>
    /// Mata el navegador del panel (nunca el de la página de la caja) y espera a que el panel anote «se cayó», hasta 10 s; dice cuánto
    /// tardó en anotarlo (o los 10 s, si no lo anotó: la prueba lo dice después).
    /// </summary>
    private async Task<TimeSpan> MatarAsync(int navegador, int deLaCaja)
    {
        Assert.NotEqual(deLaCaja, navegador);
        var proceso = Process.GetProcessById(navegador);
        var reloj = Stopwatch.StartNew();
        proceso.Kill(entireProcessTree: true);
        while (reloj.Elapsed < TimeSpan.FromSeconds(10) && !LoQueSeAnoto().Contains("el navegador del panel se cayó"))
            await Task.Delay(50);
        return reloj.Elapsed;
    }

    /// <summary>El proceso del navegador del panel abierto.</summary>
    private static int NavegadorDe(Canvas capa) => (int)capa.Children.OfType<WebView2>().Last().CoreWebView2.BrowserProcessId;

    private static bool Vivo(int proceso)
    {
        try
        {
            return !Process.GetProcessById(proceso).HasExited;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    /// <summary>La memoria (working set) de todos los procesos del navegador del panel.</summary>
    private static double Megas(CoreWebView2Environment? entorno)
    {
        if (entorno is null)
            return 0;
        long total = 0;
        foreach (var info in entorno.GetProcessInfos())
        {
            try
            {
                total += Process.GetProcessById(info.ProcessId).WorkingSet64;
            }
            catch (ArgumentException)
            {
            }
        }
        return total / 1024.0 / 1024.0;
    }

    [Fact]
    public async Task Si_crear_su_navegador_falla_Reintentar_crea_otro()
    {
        // Donde va la carpeta del navegador hay un archivo: crearlo falla.
        await File.WriteAllTextAsync(CarpetaDelNavegador, "no es una carpeta");
        var resultado = await EnUnaVentanaAsync(async (ventana, vista, capa) =>
        {
            var panel = Panel(ventana, vista, capa);
            Exception? primero = null;
            try
            {
                await panel.AbrirAsync(new Uri("about:blank"), new PoliticaDeNavegacion(["localhost"]), new LoQueDiceElPanel());
            }
            catch (Exception ex)
            {
                primero = ex;
            }
            File.Delete(CarpetaDelNavegador);
            // «Reintentar»: el navegador que falló no se quedó guardado; se crea otro.
            var segundo = await AbrirAsync(panel, capa, "el de Reintentar");
            await CerrarAsync(panel, "el de Reintentar");
            return (primero, segundo, Caja: vista.WebView.CoreWebView2.Environment.UserDataFolder, Creados: panel.NavegadoresCreados);
        });
        Assert.NotNull(resultado.primero);
        // El intento que falló no creó ninguno; «Reintentar» creó uno.
        Assert.Equal(1, resultado.Creados);
        Revisar(resultado.segundo, resultado.Caja);
    }

    /// <summary>Un trámite de verdad (TramiteEnCurso) con el panel de verdad, en una página en blanco: nunca va a internet.</summary>
    private TramiteEnCurso TramiteEnBlanco(PanelDeTramitesDeWindows panel, string folio = "T-0001") =>
        new(Tramites.Curp with { Direccion = new Uri("about:blank") }, folio, panel, new ArchivosDeTramites(Path.Combine(_carpeta, "tramites")),
            () => Task.FromResult<string?>(null), registro: Registro);

    /// <summary>Espera, hasta 30 s, a que el trámite llegue a ese estado (en el hilo de la ventana); dice cuánto tardó.</summary>
    private static async Task<TimeSpan> HastaAsync(TramiteEnCurso tramite, Func<TramiteEnCurso, bool> listo)
    {
        var reloj = Stopwatch.StartNew();
        while (!listo(tramite) && reloj.Elapsed < TimeSpan.FromSeconds(30))
            await Task.Delay(20);
        return reloj.Elapsed;
    }

    /// <param name="todoElArbol">
    /// Con sus procesos de página, GPU y utilidades, o solo el proceso principal del navegador (revisión de #387, C4): así los suyos se
    /// quedan un momento y el primer «Reintentar» llega mientras se van. Si ese falla, se reporta tal cual: no se agrega una espera.
    /// </param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Si_su_navegador_se_cae_con_un_tramite_abierto_el_tramite_lo_sabe_y_Reintentar_abre_otro_panel(bool todoElArbol)
    {
        var resultado = await EnUnaVentanaAsync(async (ventana, vista, capa) =>
        {
            var panel = Panel(ventana, vista, capa);
            var tramite = TramiteEnBlanco(panel);
            await tramite.AbrirAsync();
            await HastaAsync(tramite, t => t.Estado == EstadoTramite.EnLaPagina);
            var cargo = tramite.Estado;
            var navegador = NavegadorDe(capa);
            var deLaCaja = (int)vista.WebView.CoreWebView2.BrowserProcessId;
            Assert.NotEqual(deLaCaja, navegador);
            Process.GetProcessById(navegador).Kill(entireProcessTree: todoElArbol);
            // En cuanto el trámite se entera, «Reintentar», sin esperar a que se anote «se cayó».
            var seEntero = await HastaAsync(tramite, t => t.Estado == EstadoTramite.NoContesta);
            var dijo = tramite.Aviso;
            var paneles = capa.Children.OfType<WebView2>().Count(w => w.Visibility == Visibility.Visible);
            var reloj = Stopwatch.StartNew();
            await tramite.ReintentarAsync();
            await HastaAsync(tramite, t => t.Estado != EstadoTramite.Abriendo);
            var reintento = (tramite.Estado, reloj.Elapsed, tramite.Aviso);
            var navegadorNuevo = tramite.Estado == EstadoTramite.EnLaPagina ? NavegadorDe(capa) : 0;
            await tramite.TerminarAsync();
            return (cargo, seEntero, dijo, paneles, reintento, navegador, navegadorNuevo, Creados: panel.NavegadoresCreados);
        });
        var cual = todoElArbol ? "todo el árbol" : "solo el principal";
        salida.WriteLine($"CAÍDA CON TRÁMITE ({cual}): se enteró en {resultado.seEntero.TotalMilliseconds:0} ms; dijo «{resultado.dijo}»; paneles a la vista {resultado.paneles}");
        salida.WriteLine($"CAÍDA CON TRÁMITE ({cual}): «Reintentar» → {resultado.reintento.Estado} en {resultado.reintento.Elapsed.TotalMilliseconds:0} ms"
            + $" ({resultado.reintento.Aviso}); navegador {resultado.navegador} → {resultado.navegadorNuevo}; creados {resultado.Creados}");
        salida.WriteLine($"CAÍDA CON TRÁMITE ({cual}) registro:{Environment.NewLine}{LoQueSeAnoto()}");
        Assert.Equal(EstadoTramite.EnLaPagina, resultado.cargo);
        Assert.StartsWith("El panel de la página se cerró solo", resultado.dijo);
        // El muerto ya no se ve.
        Assert.Equal(0, resultado.paneles);
        // El primer «Reintentar», sin esperar nada: abre y carga con otro navegador.
        Assert.Equal(EstadoTramite.EnLaPagina, resultado.reintento.Estado);
        Assert.NotEqual(resultado.navegador, resultado.navegadorNuevo);
        Assert.Equal(2, resultado.Creados);
        Assert.Contains("el panel se cerró solo (BrowserProcessExited", LoQueSeAnoto());
        Assert.DoesNotContain("about:blank", LoQueSeAnoto());
        // Su perfil (InPrivate) se fue con el navegador: no se intenta limpiar, y el registro de la caída no trae otra falla.
        Assert.DoesNotContain("no se borró lo del perfil", LoQueSeAnoto());
    }

    [Fact]
    public async Task Si_se_cae_solo_el_proceso_de_la_pagina_Reintentar_abre_otro_panel_con_el_mismo_navegador()
    {
        var resultado = await EnUnaVentanaAsync(async (ventana, vista, capa) =>
        {
            var panel = Panel(ventana, vista, capa);
            var tramite = TramiteEnBlanco(panel);
            await tramite.AbrirAsync();
            await HastaAsync(tramite, t => t.Estado == EstadoTramite.EnLaPagina);
            var web = capa.Children.OfType<WebView2>().Last();
            var navegador = (int)web.CoreWebView2.BrowserProcessId;
            // Los procesos de página de su navegador (con una sola página abierta, el suyo): se matan; el navegador sigue.
            var paginas = web.CoreWebView2.Environment.GetProcessInfos().Where(p => p.Kind == CoreWebView2ProcessKind.Renderer).Select(p => p.ProcessId).ToList();
            foreach (var id in paginas)
                Process.GetProcessById(id).Kill();
            var seEntero = await HastaAsync(tramite, t => t.Estado == EstadoTramite.NoContesta);
            var estado = tramite.Estado;
            await tramite.ReintentarAsync();
            await HastaAsync(tramite, t => t.Estado != EstadoTramite.Abriendo);
            var reintento = tramite.Estado;
            var navegadorDespues = reintento == EstadoTramite.EnLaPagina ? NavegadorDe(capa) : 0;
            await tramite.TerminarAsync();
            return (paginas.Count, seEntero, estado, reintento, navegador, navegadorDespues, Creados: panel.NavegadoresCreados);
        });
        salida.WriteLine($"CAÍDA DE LA PÁGINA: {resultado.Count} procesos de página; se enteró en {resultado.seEntero.TotalMilliseconds:0} ms ({resultado.estado}); "
            + $"«Reintentar» → {resultado.reintento}; navegador {resultado.navegador} → {resultado.navegadorDespues}; creados {resultado.Creados}");
        salida.WriteLine($"CAÍDA DE LA PÁGINA registro:{Environment.NewLine}{LoQueSeAnoto()}");
        Assert.True(resultado.Count > 0, "No había proceso de página que matar.");
        Assert.Equal(EstadoTramite.NoContesta, resultado.estado);
        Assert.Equal(EstadoTramite.EnLaPagina, resultado.reintento);
        Assert.Equal(resultado.navegador, resultado.navegadorDespues);
        Assert.Equal(1, resultado.Creados);
        Assert.Contains("el panel se cerró solo (RenderProcessExited", LoQueSeAnoto());
    }

    // ── F1: dos aperturas encimadas (revisión de la espera de apertura, 2026-12-09). Se termina un trámite (o se cierra el panel)
    //    mientras su apertura todavía espera, y se pide otro: la apertura de antes no debe dejar un panel en la capa ni cerrar el del
    //    siguiente. Las llamadas van seguidas, sin esperar entre ellas, en el hilo de la ventana. Lo que mostró el CI (#394, antes del
    //    arreglo): esperando el mismo cierre del de antes, las dos llegan a la misma espera y quedaban dos paneles (la prueba roja);
    //    con el navegador ya creado, la primera llega de una vez a EnsureCoreWebView2Async y el cierre de en medio suelta su WebView2;
    //    en la primera apertura (sin navegador todavía), crearlo regresó sin ceder, así que la primera ya tenía su panel cuando corrió
    //    el cierre. Esas pruebas fijan el comportamiento (un panel con su página, o nada en la capa) y anotan en cuál espera quedó
    //    atrás; no prueban la revisión después de crear el navegador, que no tiene prueba hasta que haya una costura para la creación. ──

    private static readonly Uri EnBlanco = new("about:blank");

    private static PoliticaDeNavegacion Politica() => new(["localhost"]);

    /// <summary>
    /// Lo que se ve, cada 5 ms en el hilo de la ventana, hasta que <paramref name="hasta"/> termina y medio segundo más: cuántos paneles
    /// llegó a haber a la vez en la capa y si el teclado pasó a un panel.
    /// </summary>
    private static async Task<(int MasPaneles, bool TecladoEnUnPanel)> VigilarAsync(Canvas capa, Task hasta)
    {
        var (mas, teclado) = (0, false);
        var reloj = Stopwatch.StartNew();
        var fin = TimeSpan.MaxValue;
        while (reloj.Elapsed < fin && reloj.Elapsed < TimeSpan.FromSeconds(60))
        {
            mas = Math.Max(mas, capa.Children.OfType<WebView2>().Count());
            teclado |= Keyboard.FocusedElement is WebView2 w && capa.Children.Contains(w);
            if (hasta.IsCompleted && fin == TimeSpan.MaxValue)
                fin = reloj.Elapsed + TimeSpan.FromMilliseconds(500);
            await Task.Delay(5);
        }
        return (mas, teclado);
    }

    /// <summary>Espera una apertura que puede fallar (la de antes, después del arreglo): dice cómo terminó, sin lanzar.</summary>
    private static async Task<string> ComoTerminoAsync(Task apertura)
    {
        try
        {
            await apertura.WaitAsync(TimeSpan.FromSeconds(60));
            return "regresó normal";
        }
        catch (Exception ex)
        {
            return $"{ex.GetType().Name}: {ex.Message}";
        }
    }

    /// <summary>Lo que queda al final: los paneles en la capa, los que se ven, y si el que queda tiene su página cargada.</summary>
    private static (int Paneles, int Visibles, bool ConPagina) LoQueQueda(Canvas capa)
    {
        var paneles = capa.Children.OfType<WebView2>().ToList();
        return (paneles.Count, paneles.Count(w => w.Visibility == Visibility.Visible),
            paneles.Count == 1 && paneles[0].CoreWebView2 is { } pagina && pagina.Source == "about:blank");
    }

    /// <summary>Uno, otro encima (con el cierre de en medio): el segundo se queda, el primero no deja nada ni recibe nada.</summary>
    private static async Task<(string Primero, string? DijoAlPrimero, string? DijoAlSegundo, (int, int, bool) Queda, (int, bool) Vigilado,
        (int Paneles, int Creados) TrasElPrimero)> UnoYOtroEncimaAsync(PanelDeTramitesDeWindows panel, Canvas capa)
    {
        var (atrapaA, atrapaB) = (new LoQueDiceElPanel(), new LoQueDiceElPanel());
        var a = panel.AbrirAsync(EnBlanco, Politica(), atrapaA);
        // Medido: ¿la primera ya puso su panel (y ya creó el navegador) cuando regresa su tarea?
        var trasElPrimero = (Paneles: capa.Children.OfType<WebView2>().Count(), Creados: panel.NavegadoresCreados);
        var cierre = panel.CerrarAsync();
        var b = panel.AbrirAsync(EnBlanco, Politica(), atrapaB);
        var vigilado = VigilarAsync(capa, Task.WhenAll(ComoTerminoAsync(a), ComoTerminoAsync(b), ComoTerminoAsync(cierre)));
        var primero = await ComoTerminoAsync(a);
        await b.WaitAsync(TimeSpan.FromSeconds(60));
        await atrapaB.Termino.Task.WaitAsync(TimeSpan.FromSeconds(60));
        var visto = await vigilado;
        var queda = LoQueQueda(capa);
        await panel.CerrarAsync();
        return (primero, atrapaA.Resultado, atrapaB.Resultado, queda, (visto.MasPaneles, visto.TecladoEnUnPanel), trasElPrimero);
    }

    /// <param name="donde">La espera en la que la primera debe quedar atrás; null: cualquiera de las dos donde puede (se anota cuál).</param>
    private void Revisar(string caso, string? donde, (string Primero, string? DijoAlPrimero, string? DijoAlSegundo, (int Paneles, int Visibles, bool ConPagina) Queda, (int Mas, bool Teclado) Vigilado, (int Paneles, int Creados) TrasElPrimero) r)
    {
        salida.WriteLine($"F1 {caso}: el primero {r.Primero}; le dijo «{r.DijoAlPrimero ?? "nada"}»; al segundo «{r.DijoAlSegundo}»; quedan {r.Queda.Paneles} "
            + $"paneles ({r.Queda.Visibles} a la vista, con su página: {r.Queda.ConPagina}); llegó a haber {r.Vigilado.Mas} a la vez");
        salida.WriteLine($"F1 {caso}: cuando la primera regresó su tarea, paneles en la capa {r.TrasElPrimero.Paneles}, navegadores creados {r.TrasElPrimero.Creados}; "
            + $"quedó atrás {LoQueQuedoAtras(donde) ?? "(no se anotó)"}");
        salida.WriteLine($"F1 {caso} registro:{Environment.NewLine}{LoQueSeAnoto()}");
        Assert.Equal("cargó", r.DijoAlSegundo);
        Assert.Null(r.DijoAlPrimero);
        Assert.Equal((1, 1, true), r.Queda);
        Assert.Equal(1, r.Vigilado.Mas);
        // El primero quedó atrás: no regresó normal, y se anotó en cuál espera (sin datos del cliente).
        Assert.StartsWith(nameof(AperturaSuperada), r.Primero);
        if (donde is null)
            Assert.NotNull(EnCualQuedoAtras());
        else
            Assert.Contains($"una apertura del panel quedó atrás {donde}", LoQueSeAnoto());
    }

    /// <summary>
    /// En cuál espera quedó atrás la apertura según el registro, entre las dos donde puede pasar en la primera apertura (sin navegador todavía): si la creación
    /// cede, «creando el navegador»; si regresa sin ceder (lo que mostró el CI), «arrancando el panel».
    /// </summary>
    private string? EnCualQuedoAtras() =>
        new[] { "creando el navegador", "arrancando el panel" }
            .FirstOrDefault(d => LoQueSeAnoto().Contains($"una apertura del panel quedó atrás {d}"));

    /// <summary>
    /// Lo que se escribe en la salida: la espera pedida si el registro la tiene (como «esperando el cierre del de antes», que no está
    /// entre las dos de <see cref="EnCualQuedoAtras"/>); si no, cualquiera de esas dos.
    /// </summary>
    private string? LoQueQuedoAtras(string? donde) =>
        donde is not null && LoQueSeAnoto().Contains($"una apertura del panel quedó atrás {donde}") ? donde : EnCualQuedoAtras();

    [Fact]
    public async Task F1_en_la_primera_apertura_sin_navegador_otra_apertura_encima_deja_un_solo_panel_el_suyo()
    {
        var resultado = await EnUnaVentanaAsync(async (ventana, vista, capa) =>
        {
            var panel = Panel(ventana, vista, capa);
            var r = await UnoYOtroEncimaAsync(panel, capa);
            return (r, Creados: panel.NavegadoresCreados);
        });
        Revisar("primera apertura, sin navegador", null, resultado.r);
        Assert.Equal(1, resultado.Creados);
    }

    [Fact]
    public async Task F1_arrancando_el_panel_otra_apertura_encima_deja_un_solo_panel_el_suyo()
    {
        var resultado = await EnUnaVentanaAsync(async (ventana, vista, capa) =>
        {
            var panel = Panel(ventana, vista, capa);
            // El navegador ya está: abrir corre de una vez hasta EnsureCoreWebView2Async, con su WebView2 ya en la capa.
            var antes = new LoQueDiceElPanel();
            await panel.AbrirAsync(EnBlanco, Politica(), antes);
            await antes.Termino.Task.WaitAsync(TimeSpan.FromSeconds(60));
            await panel.CerrarAsync();
            var r = await UnoYOtroEncimaAsync(panel, capa);
            return (r, Creados: panel.NavegadoresCreados);
        });
        // Medido: qué hace EnsureCoreWebView2Async de un WebView2 que ya se soltó (regresa normal, o con cuál excepción).
        salida.WriteLine($"F1 ENSURE SOBRE UNO SOLTADO: {resultado.r.Primero}");
        Revisar("arrancando el panel", "arrancando el panel", resultado.r);
        Assert.Equal(1, resultado.Creados);
    }

    [Fact]
    public async Task F1_esperando_el_cierre_del_de_antes_otra_apertura_encima_deja_un_solo_panel_el_suyo()
    {
        var resultado = await EnUnaVentanaAsync(async (ventana, vista, capa) =>
        {
            var panel = Panel(ventana, vista, capa);
            var antes = new LoQueDiceElPanel();
            await panel.AbrirAsync(EnBlanco, Politica(), antes);
            await antes.Termino.Task.WaitAsync(TimeSpan.FromSeconds(60));
            // El de antes se está cerrando (ClearBrowsingDataAsync en camino): las dos aperturas lo esperan.
            _ = panel.CerrarAsync();
            var r = await UnoYOtroEncimaAsync(panel, capa);
            return (r, Creados: panel.NavegadoresCreados);
        });
        Revisar("esperando el cierre del de antes", "esperando el cierre del de antes", resultado.r);
        Assert.Equal(1, resultado.Creados);
        Assert.DoesNotContain("se soltó para abrir otro", LoQueSeAnoto());
    }

    /// <summary>
    /// Dos trámites como en la venta (la tecla del trámite dos veces en el primero del día: la segunda termina el abierto y abre otro):
    /// el primero se termina mientras abre y el segundo se pide en seguida. El segundo se queda en su página aunque la apertura del
    /// primero regrese tarde, con un solo panel en la capa.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task F1_dos_tramites_el_segundo_se_queda_en_su_pagina_aunque_el_primero_regrese_tarde(bool conElNavegadorYaCreado)
    {
        var resultado = await EnUnaVentanaAsync(async (ventana, vista, capa) =>
        {
            var panel = Panel(ventana, vista, capa);
            if (conElNavegadorYaCreado)
            {
                // Así el del primero se queda en EnsureCoreWebView2Async (4b), no en la creación del navegador.
                var antes = TramiteEnBlanco(panel, "T-0000");
                await antes.AbrirAsync();
                await HastaAsync(antes, t => t.Estado == EstadoTramite.EnLaPagina);
                await antes.TerminarAsync();
            }
            var t1 = TramiteEnBlanco(panel, "T-0001");
            var abre1 = t1.AbrirAsync();
            var trasElPrimero = (Paneles: capa.Children.OfType<WebView2>().Count(), Creados: panel.NavegadoresCreados);
            await t1.TerminarAsync();
            var t2 = TramiteEnBlanco(panel, "T-0002");
            var abre2 = t2.AbrirAsync();
            var vigilado = VigilarAsync(capa, Task.WhenAll(ComoTerminoAsync(abre1), ComoTerminoAsync(abre2)));
            var primero = await ComoTerminoAsync(abre1);
            await abre2.WaitAsync(TimeSpan.FromSeconds(60));
            await HastaAsync(t2, t => t.Estado == EstadoTramite.EnLaPagina);
            var visto = await vigilado;
            // Después del regreso tardío del primero (ya pasó: vigilado espera medio segundo más).
            var (estado, queda) = (t2.Estado, LoQueQueda(capa));
            await t2.TerminarAsync();
            return (primero, estado, queda, visto, Creados: panel.NavegadoresCreados, trasElPrimero);
        });
        var caso = conElNavegadorYaCreado ? "dos trámites, arrancando el panel" : "dos trámites, primera apertura sin navegador";
        salida.WriteLine($"F1 {caso}: el primero {resultado.primero}; el segundo {resultado.estado}; quedan {resultado.queda}; llegó a haber "
            + $"{resultado.visto.MasPaneles} a la vez");
        salida.WriteLine($"F1 {caso}: cuando el primero regresó su tarea, paneles en la capa {resultado.trasElPrimero.Paneles}, navegadores creados "
            + $"{resultado.trasElPrimero.Creados}; quedó atrás {EnCualQuedoAtras() ?? "(no se anotó)"}");
        salida.WriteLine($"F1 {caso} registro:{Environment.NewLine}{LoQueSeAnoto()}");
        Assert.Equal(EstadoTramite.EnLaPagina, resultado.estado);
        Assert.Equal((1, 1, true), resultado.queda);
        Assert.Equal(1, resultado.visto.MasPaneles);
        Assert.Equal(1, resultado.Creados);
        Assert.DoesNotContain("T-0001 · CURP: el panel no abrió", LoQueSeAnoto());
        // Con el navegador ya creado, arrancando el panel; en la primera apertura, cualquiera de las dos (se anota cuál).
        if (conElNavegadorYaCreado)
            Assert.Contains("una apertura del panel quedó atrás arrancando el panel", LoQueSeAnoto());
        else
            Assert.NotNull(EnCualQuedoAtras());
    }

    /// <summary>
    /// Esc solo: el primer trámite del día (sin navegador todavía) se termina mientras abre y nadie pide otro. Cuando su apertura regresa, nada
    /// entra a la capa, no se pide la página oficial y el teclado se queda en la caja.
    /// </summary>
    [Fact]
    public async Task F1_terminado_en_la_primera_apertura_sin_navegador_al_regresar_no_entra_nada_a_la_capa()
    {
        var resultado = await EnUnaVentanaAsync(async (ventana, vista, capa) =>
        {
            var panel = Panel(ventana, vista, capa);
            var t1 = TramiteEnBlanco(panel);
            var abre = t1.AbrirAsync();
            var trasAbrir = (Paneles: capa.Children.OfType<WebView2>().Count(), Creados: panel.NavegadoresCreados);
            await t1.TerminarAsync();
            var visto = await VigilarAsync(capa, ComoTerminoAsync(abre));
            var creado = await HastaNavegadorAsync(panel);
            return (visto, creado, Queda: capa.Children.OfType<WebView2>().Count(), t1.Estado, trasAbrir);
        });
        // El vigía empieza después de TerminarAsync: si el panel ya estaba y Esc lo quitó, aquí no se ve (lo dice «trasAbrir»).
        salida.WriteLine($"F1 ESC SOLO: cuando abrir regresó su tarea, paneles en la capa {resultado.trasAbrir.Paneles}, navegadores creados "
            + $"{resultado.trasAbrir.Creados}; después de Esc llegó a haber {resultado.visto.MasPaneles} paneles; teclado en un panel: "
            + $"{resultado.visto.TecladoEnUnPanel}; navegador creado: {resultado.creado}; quedan {resultado.Queda}; {resultado.Estado}; "
            + $"quedó atrás {EnCualQuedoAtras() ?? "(no se anotó)"}");
        Assert.True(resultado.creado, "La creación del navegador no regresó: la prueba no probó nada.");
        Assert.Equal(0, resultado.visto.MasPaneles);
        Assert.False(resultado.visto.TecladoEnUnPanel);
        Assert.Equal(0, resultado.Queda);
        Assert.Equal(EstadoTramite.Terminado, resultado.Estado);
        Assert.NotNull(EnCualQuedoAtras());
    }

    /// <summary>Si el panel ya creó su navegador (hasta 30 s).</summary>
    private static async Task<bool> HastaNavegadorAsync(PanelDeTramitesDeWindows panel)
    {
        var reloj = Stopwatch.StartNew();
        while (panel.NavegadoresCreados == 0 && reloj.Elapsed < TimeSpan.FromSeconds(30))
            await Task.Delay(20);
        return panel.NavegadoresCreados > 0;
    }

    [Fact]
    public async Task La_curp_se_copia_sin_historial_se_quita_al_terminar_y_la_que_quedo_se_quita_al_abrir_la_caja()
    {
        // Inventada (empieza con XXXX), con su dígito bien calculado.
        const string curp = "XXXX800101HDFBCD05";
        var resultado = await EnUnaVentanaAsync((ventana, vista, capa) =>
        {
            var panel = Panel(ventana, vista, capa);
            panel.CopiarTexto(curp);
            var copiada = Clipboard.GetText();
            var datos = Clipboard.GetDataObject();
            var marcas = new[] { "CanIncludeInClipboardHistory", "CanUploadToCloudClipboard", "ExcludeClipboardContentFromMonitorProcessing" }
                .Select(datos.GetDataPresent).ToList();
            // Lo que se copió después no se toca.
            Clipboard.SetText("lo que copió el cajero");
            panel.QuitarTexto(curp);
            var otraSeQueda = Clipboard.GetText();
            panel.CopiarTexto(curp);
            panel.QuitarTexto(curp);
            var quitada = !Clipboard.ContainsText();
            // Al abrir la caja: una CURP que quedó se quita; lo demás no.
            Clipboard.SetText(curp);
            var dijo = PanelDeTramitesDeWindows.QuitarCurpQueQuedo();
            var quitadaAlAbrir = !Clipboard.ContainsText();
            Clipboard.SetText("otra cosa");
            var nada = PanelDeTramitesDeWindows.QuitarCurpQueQuedo();
            var otraAlAbrir = Clipboard.GetText();
            Clipboard.Clear();
            return Task.FromResult((copiada, marcas, otraSeQueda, quitada, dijo, quitadaAlAbrir, nada, otraAlAbrir));
        });
        Assert.Equal(curp, resultado.copiada);
        Assert.Equal([true, true, true], resultado.marcas);
        Assert.Equal("lo que copió el cajero", resultado.otraSeQueda);
        Assert.True(resultado.quitada);
        Assert.Equal("Trámites: quedó una CURP en el portapapeles; se quitó al abrir la caja.", resultado.dijo);
        Assert.True(resultado.quitadaAlAbrir);
        Assert.Null(resultado.nada);
        Assert.Equal("otra cosa", resultado.otraAlAbrir);
    }

    [Fact]
    public async Task F1_F12_y_Esc_con_el_cursor_en_la_pagina_oficial_llegan_a_la_caja_y_las_demas_no()
    {
        // La tecla como la recibe WPF del WebView2 (sus teclas «aceleradoras»); no es una tecla oprimida de verdad en la página.
        var resultado = await EnUnaVentanaAsync(async (ventana, vista, capa) =>
        {
            var panel = Panel(ventana, vista, capa);
            var atrapa = new LoQueDiceElPanel();
            await panel.AbrirAsync(new Uri("about:blank"), new PoliticaDeNavegacion(["localhost"]), atrapa);
            await atrapa.Termino.Task;
            var web = capa.Children.OfType<WebView2>().Last();
            var tomadas = new List<(Key, bool)>();
            foreach (var tecla in new[] { Key.F1, Key.F12, Key.Escape, Key.F2, Key.A })
            {
                var e = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(web)!, 0, tecla) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
                web.RaiseEvent(e);
                tomadas.Add((tecla, e.Handled));
            }
            await panel.CerrarAsync();
            return (atrapa.Teclas, tomadas);
        });
        Assert.Equal(["F1", "F12", "Escape"], resultado.Teclas);
        Assert.Equal([(Key.F1, true), (Key.F12, true), (Key.Escape, false), (Key.F2, false), (Key.A, false)], resultado.tomadas);
    }

    private sealed record Abierto(Exception? AlAbrir, string? Resultado, string? Perfil, bool? Privado, string? Carpeta, CoreWebView2Environment? Entorno, TimeSpan Tardo);

    private PanelDeTramitesDeWindows Panel(Window ventana, VistaDeLaCaja vista, Canvas capa) =>
        new(ventana, capa, () => vista.WebView?.ZoomFactor ?? 1, () => vista.WebView?.Focus(), () => [], null, Registro, CarpetaDelNavegador);

    private RegistroDiario Registro => new(Path.Combine(_carpeta, "registros"), "caja");

    private string LoQueSeAnoto() => File.Exists(Registro.ArchivoDeHoy) ? File.ReadAllText(Registro.ArchivoDeHoy) : "";

    /// <summary>
    /// Abre un trámite en blanco y dice qué pasó: si abrir tronó, si la página cargó, y el perfil y la carpeta que tuvo el panel. Abrir y
    /// cargar son dos pasos con su límite (<see cref="PasoAsync"/>): si uno no regresa, la prueba falla diciendo de quién y en cuál.
    /// </summary>
    private async Task<Abierto> AbrirAsync(PanelDeTramitesDeWindows panel, Canvas capa, string quien, bool mientrasSeCierra = false)
    {
        // La política deja about:blank (PoliticaDeNavegacion.Permite): que la página no cargue o se bloquee no sería por ella.
        Assert.True(new PoliticaDeNavegacion(["localhost"]).Permite(new Uri("about:blank")));
        var atrapa = new LoQueDiceElPanel();
        var reloj = Stopwatch.StartNew();
        var (creadosAntes, panelesAntes) = (panel.NavegadoresCreados, capa.Children.OfType<WebView2>().ToHashSet());
        var abrir = $"{quien}: abrir el suyo{(mientrasSeCierra ? " mientras se cierra el de antes" : "")} "
            + "(panel.AbrirAsync: el cierre de antes, CreateAsync, EnsureCoreWebView2Async)";
        try
        {
            Marcar(abrir);
            await PasoAsync(abrir, panel.AbrirAsync(new Uri("about:blank"), new PoliticaDeNavegacion(["localhost"]), atrapa),
                estado: () => ComoVaElPanel(panel, capa, creadosAntes, panelesAntes));
        }
        catch (Exception ex) when (ex is not XunitException)
        {
            return new Abierto(ex, null, null, null, null, null, reloj.Elapsed);
        }
        await PasoAsync($"{quien}: cargar about:blank (NavigationCompleted)", atrapa.Termino.Task,
            estado: () => $"Lo que dijo el panel: {atrapa.Resultado ?? "nada"}.");
        var tardo = reloj.Elapsed;
        var pagina = capa.Children.OfType<WebView2>().Last().CoreWebView2;
        return new Abierto(null, atrapa.Resultado, pagina.Profile.ProfileName, pagina.Profile.IsInPrivateModeEnabled, pagina.Environment.UserDataFolder,
            pagina.Environment, tardo);
    }

    // ── Los pasos con nombre y su límite (Pruebas 48274475025: la vuelta larga se quedó esperando 10 min y el corte del CI la mató sin
    //    decir dónde). Cada paso tiene su límite y, si no regresa, la prueba falla con quién y cuál. El último que empezó queda marcado,
    //    para el límite de toda la prueba: si el hilo de la ventana está bloqueado (no esperando), el límite del paso no puede hablar,
    //    porque regresa en ese hilo; el de la prueba sí. ──

    /// <summary>Lo que se espera a un paso: abrir, cargar about:blank, la página de la caja. En el CI cada uno tarda menos de 3 s.</summary>
    private static readonly TimeSpan PlazoDelPaso = TimeSpan.FromSeconds(60);

    /// <summary>
    /// El cierre de un panel (ClearBrowsingDataAsync): la espera de la caja (TramiteEnCurso.EsperaDelCierre, 10 s) y 5 s de margen. Fija:
    /// una prueba cambia EsperaDelCierre mientras corre.
    /// </summary>
    private static readonly TimeSpan LimiteDelCierre = TimeSpan.FromSeconds(15);

    /// <summary>El último paso que empezó y cuándo: se escribe en el hilo de la ventana y se lee desde el límite de la prueba, en otro.</summary>
    private volatile string _paso = "ninguno todavía";

    private long _pasoDesde = Stopwatch.GetTimestamp();

    private void Marcar(string paso)
    {
        _paso = paso;
        Interlocked.Exchange(ref _pasoDesde, Stopwatch.GetTimestamp());
    }

    /// <summary>El último paso que empezó (o «después de» él, si ya regresó), para el mensaje del límite de la prueba.</summary>
    private string UltimoPaso() => $"«{_paso}», hace {Stopwatch.GetElapsedTime(Interlocked.Read(ref _pasoDesde)).TotalSeconds:0} s";

    /// <summary>
    /// Un paso con nombre: si no regresa en <paramref name="limite"/> (<see cref="PlazoDelPaso"/>), la prueba falla diciendo cuál, y
    /// <paramref name="estado"/> lo que se ve en ese momento.
    /// </summary>
    private async Task PasoAsync(string paso, Task tarea, TimeSpan? limite = null, Func<string>? estado = null, bool marcar = true)
    {
        if (marcar)
            Marcar(paso);
        var plazo = limite ?? PlazoDelPaso;
        if (await Task.WhenAny(tarea, Task.Delay(plazo)) != tarea)
            throw new XunitException($"Se quedó en «{paso}»: no regresó en {plazo.TotalSeconds:0} s.{(estado is null ? "" : " " + estado())}");
        await tarea;
        // Ya regresó: lo que siga (una espera sin nombre, o el hilo ocupado en lo de la prueba) es después de él, no él.
        if (marcar)
            Marcar($"después de «{paso}»");
    }

    /// <summary>Cómo va el panel cuando abrir no regresó: si ya creó su navegador, si ya puso el suyo en la capa y si ese ya tiene CoreWebView2.</summary>
    /// <remarks>El suyo es el que no estaba antes de abrir: el de antes puede seguir en la capa mientras se cierra, o ya no.</remarks>
    private static string ComoVaElPanel(PanelDeTramitesDeWindows panel, Canvas capa, int creadosAntes, IReadOnlySet<WebView2> panelesAntes)
    {
        var paneles = capa.Children.OfType<WebView2>().ToList();
        var ultimo = paneles.LastOrDefault(p => !panelesAntes.Contains(p));
        var suyo = ultimo is null ? "el suyo todavía no está en la capa (antes de EnsureCoreWebView2Async: el cierre de antes o CreateAsync)"
            : ultimo.CoreWebView2 is null ? "el suyo está en la capa sin CoreWebView2 (EnsureCoreWebView2Async no regresó)"
            : "el suyo ya tiene CoreWebView2";
        return $"Navegadores creados por el panel: {creadosAntes} antes, {panel.NavegadoresCreados} ahora; paneles en la capa: {panelesAntes.Count} antes, "
            + $"{paneles.Count} ahora; {suyo}.";
    }

    /// <summary>Cierra el panel esperando el cierre como mucho <see cref="LimiteDelCierre"/>.</summary>
    private Task CerrarAsync(PanelDeTramitesDeWindows panel, string quien) =>
        PasoAsync($"{quien}: cerrar el panel (ClearBrowsingDataAsync)", panel.CerrarAsync(), LimiteDelCierre);

    /// <summary>Abrió y cargó, con el perfil «Tramites» InPrivate y en otra carpeta que la de la página de la caja.</summary>
    private void Revisar(Abierto abierto, string carpetaDeLaCaja)
    {
        // Primero: abrir el panel no truena (con el error completo, si truena). Lo de la tienda era esto.
        Assert.True(abierto.AlAbrir is null, $"El panel no abrió: {abierto.AlAbrir}");
        // Después: la página cargó.
        Assert.Equal("cargó", abierto.Resultado);
        Assert.Equal(PanelDeTramitesDeWindows.Perfil, abierto.Perfil);
        Assert.True(abierto.Privado);
        Assert.NotEqual(Path.GetFullPath(carpetaDeLaCaja), Path.GetFullPath(abierto.Carpeta!));
        Assert.Equal(Path.GetFullPath(CarpetaDelNavegador), Path.GetFullPath(abierto.Carpeta!));
    }

    /// <summary>
    /// Una ventana como la de la caja (la página de la caja y la capa del trámite encima), en el hilo de WPF de las pruebas: lo de
    /// adentro corre ahí, ya con la página de la caja lista. Lo que tarde más de <see cref="Plazo"/> falla en lugar de esperar para siempre.
    /// </summary>
    /// <remarks>
    /// Si no termina, el mensaje dice el último paso que empezó (<see cref="Marcar"/>): lo de cada prueba que use los pasos con nombre
    /// (<see cref="AbrirAsync"/>, <see cref="CerrarAsync(PanelDeTramitesDeWindows, string)"/>, la vuelta de cada cliente), y si no, lo de
    /// aquí. Si cerrar la ventana al final truena (un WebView2 a medias) en una prueba que ya falló, se anota y se queda el mensaje de la
    /// prueba; en una que pasó, la hace fallar, como siempre.
    /// </remarks>
    private async Task<T> EnUnaVentanaAsync<T>(Func<Window, VistaDeLaCaja, Canvas, Task<T>> prueba, TimeSpan? plazo = null)
    {
        var limite = plazo ?? Plazo;
        Marcar("esperar el hilo de la ventana de las pruebas (lo de la prueba de antes no lo soltó)");
        var tarea = HiloDeWpf.Despachador.InvokeAsync(async () =>
        {
            Window? ventana = null;
            Exception? fallo = null;
            try
            {
                Marcar("crear la ventana y la página de la caja");
                var vista = new VistaDeLaCaja { HostPage = Path.Combine(AppContext.BaseDirectory, "wwwroot", "index.html") };
                vista.RootComponents.Add(new RootComponent { Selector = "#app", ComponentType = typeof(PaginaVacia) });
                var servicios = new ServiceCollection();
                servicios.AddWpfBlazorWebView();
                vista.Services = servicios.BuildServiceProvider();
                var lista = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                // La primera navegación de la página de la caja: la que BlazorWebView pide después de este evento. Una que termine
                // en about:blank no es la suya. Si no carga, también termina la espera (y se anota).
                var navego = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
                vista.BlazorWebViewInitialized += (_, e) =>
                {
                    var navegador = e.WebView;
                    navegador.NavigationCompleted += (_, a) =>
                    {
                        if (navegador.Source is { } fuente && fuente.AbsoluteUri != "about:blank")
                            navego.TrySetResult(a.IsSuccess ? null : $"{a.WebErrorStatus}");
                    };
                    lista.TrySetResult();
                };
                var capa = new Canvas();
                var rejilla = new Grid();
                rejilla.Children.Add(vista);
                rejilla.Children.Add(capa);
                ventana = new Window
                {
                    Width = 1200, Height = 800, Left = 0, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false,
                    Content = rejilla,
                };
                ventana.Show();
                await PasoAsync("la página de la caja (BlazorWebViewInitialized)", lista.Task);
                // Y su primera navegación, terminada. Después de BlazorWebViewInitialized, BlazorWebView hace una llamada más al
                // navegador y luego deja en la cola de este hilo esa navegación. Si la ventana se cerraba justo entre las dos (una prueba
                // que no espera nada, como la de la CURP), la navegación tocaba un WebView2 ya cerrado y su error salía aquí, en el hilo
                // de la ventana, donde ninguna prueba lo atrapa: tumbaba el proceso con las pruebas de la caja que faltaban (corrida
                // 48427200754). Después de esa navegación no hay nada más: esta página pide _framework/blazor.webview.js, pero
                // window.Blazor se queda sin definir y la página nunca se conecta (corrida 48452716674). Si un día esta página arranca
                // Blazor en las pruebas, esta espera ya no cubre lo que venga después de la navegación.
                await PasoAsync("la primera navegación de la página de la caja (NavigationCompleted)", navego.Task);
                if (navego.Task.Result is { } noCargo)
                    Anotar($"La página de la caja no cargó ({noCargo}); la prueba sigue.");
                Marcar("lo de la prueba (sin pasos con nombre)");
                return await prueba(ventana, vista, capa);
            }
            catch (Exception ex)
            {
                fallo = ex;
                throw;
            }
            finally
            {
                var antes = _paso;
                Marcar($"cerrar la ventana de la prueba (después de «{antes}»)");
                try
                {
                    ventana?.Close();
                }
                // Si lo de la prueba ya falló, su mensaje se queda y esto solo se anota. Si pasó, que cerrar truene la hace fallar, como siempre.
                catch (Exception ex) when (fallo is not null && ex is not OutOfMemoryException)
                {
                    Anotar($"Al cerrar la ventana de la prueba (que ya había fallado): {ex.GetType().Name}: {ex.Message}.");
                }
            }
        }).Task.Unwrap();
        if (await Task.WhenAny(tarea, Task.Delay(limite)) != tarea)
            Assert.Fail($"La prueba no terminó en {limite.TotalSeconds:0} s. Por dónde iba: {UltimoPaso()}. Cada paso tiene su "
                + $"límite ({PlazoDelPaso.TotalSeconds:0} s; el cierre, {LimiteDelCierre.TotalSeconds:0} s): si el suyo no lo dijo, el hilo de la "
                + "ventana no está libre (algo lo bloquea), o el paso no tiene límite.");
        return await tarea;
    }

    /// <summary>A la salida de la prueba, si todavía hay a quién: al final de una prueba que ya falló por tiempo, ya no.</summary>
    private void Anotar(string linea)
    {
        try
        {
            salida.WriteLine(linea);
        }
        catch (InvalidOperationException)
        {
        }
    }

    /// <summary>
    /// Un solo hilo de WPF para todas las pruebas, con su Application como la caja (App.xaml): BlazorWebView toma el despachador de
    /// Application.Current al crearse, y solo puede haber una por proceso.
    /// </summary>
    private static class HiloDeWpf
    {
        public static Dispatcher Despachador { get; } = Arrancar();

        private static Dispatcher Arrancar()
        {
            var listo = new TaskCompletionSource<Dispatcher>(TaskCreationOptions.RunContinuationsAsynchronously);
            var hilo = new Thread(() =>
            {
                var despachador = Dispatcher.CurrentDispatcher;
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(despachador));
                _ = Application.Current ?? new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                listo.SetResult(despachador);
                Dispatcher.Run();
            })
            {
                IsBackground = true,
                Name = "Ventana de la caja (pruebas)",
            };
            hilo.SetApartmentState(ApartmentState.STA);
            hilo.Start();
            return listo.Task.GetAwaiter().GetResult();
        }
    }

    /// <summary>La página de la caja, sin nada: aquí solo importa su navegador.</summary>
    private sealed class PaginaVacia : ComponentBase;

    /// <summary>Lo que el panel le dice al trámite: aquí solo si la página cargó o no, y por qué.</summary>
    private sealed class LoQueDiceElPanel : IAtrapaDocumentos
    {
        public TaskCompletionSource Termino { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public string? Resultado { get; private set; }

        public void Cargo()
        {
            Resultado ??= "cargó";
            Termino.TrySetResult();
        }

        public void NoCargo(FallaDeLaPagina falla, string? motivo = null)
        {
            Resultado ??= $"no cargó: {falla} ({motivo})";
            Termino.TrySetResult();
        }

        public void Bloqueado()
        {
            Resultado ??= "bloqueado";
            Termino.TrySetResult();
        }

        public void SeCerroElPanel(string motivo)
        {
            Resultado ??= $"se cerró: {motivo}";
            Termino.TrySetResult();
        }

        public string? DondeGuardar(string? extension, string? tipo) => null;

        public Task DescargadoAsync(string archivo) => Task.CompletedTask;

        public void NoSeDescargo()
        {
        }

        /// <summary>Las teclas que el panel le pasó a la caja.</summary>
        public List<string> Teclas { get; } = [];

        public bool Tecla(string tecla)
        {
            Teclas.Add(tecla);
            return tecla is "F1" or "F12";
        }
    }
}
