using System.Net.Http.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using PapeleriaPos.Eleventa;
using PapeleriaPos.Impresion;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Interfaz.Componentes;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Control;
using PapeleriaPos.Nucleo.Ventas;
using PapeleriaPos.Servicio;
using PapeleriaPos.Pruebas.Servicio;

namespace PapeleriaPos.Pruebas.Interfaz;

/// <summary>
/// «Quién manda en el catálogo» en Configuración › Inventario (central-catalogo-unico.md, decisión 2; dueño, 2026-11-30): solo se ve en el
/// piloto, con la opción de la PC y con «Configuración de la tienda». Las flechas solo mueven el cursor; prenderlo pide confirmar con Enter
/// después de la advertencia del dueño y el ensayo en seco, y Escape cancela. Todo con el teclado.
/// </summary>
public sealed class QuienMandaEnConfiguracionTests
{
    private sealed class NavegacionDePrueba : NavigationManager
    {
        public NavegacionDePrueba() => Initialize("http://localhost/", "http://localhost/");

        protected override void NavigateToCore(string uri, bool forceLoad)
        {
        }
    }

    private static async Task<T> Leer<T>(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        return (await r.Content.ReadFromJsonAsync<T>())!;
    }

    private static async Task<PantallaSinNavegador> ConfiguracionAsync(ServicioDePrueba servicio, CajaDto caja, SesionDto sesion, PaginaQueContesta pagina)
    {
        var conexion = new ConexionCaja { Servicio = new Uri("http://localhost/"), CajaId = caja.Id };
        var servicios = new ServiceCollection();
        servicios.AddSingleton(conexion)
            .AddSingleton(new ClienteCaja(servicio.Fabrica.CreateClient(), conexion))
            .AddSingleton<IImpresora>(new SinImpresora())
            .AddSingleton<IJSRuntime>(pagina)
            .AddScoped<ModuloCaja>()
            .AddSingleton(new RendimientoCaja())
            .AddSingleton(new InstalacionDeLaCaja(null))
            .AddSingleton<NavigationManager>(new NavegacionDePrueba());
        var pantalla = new PantallaSinNavegador(servicios.BuildServiceProvider());
        await pantalla.AbrirAsync<Configuracion>(new()
        {
            [nameof(Configuracion.Caja)] = caja,
            [nameof(Configuracion.Sesion)] = sesion,
            [nameof(Configuracion.AlCambiar)] = new EventCallback(null, (Action)(() => { })),
            [nameof(Configuracion.AlNoGuardar)] = new EventCallback<string>(null, (Action<string>)(_ => { })),
        });
        await pantalla.EsperarAsync(t => !t.Contains("Cargando…"), "lo guardado");
        return pantalla;
    }

    private static async Task<QuienMandaEnElCatalogoDto> ComoEstaAsync(HttpClient http, CajaDto caja) =>
        (await http.GetFromJsonAsync<QuienMandaEnElCatalogoDto>($"api/cajas/{caja.Id}/configuracion/catalogo"))!;

    [Fact]
    public async Task Prenderlo_pide_confirmar_la_advertencia_con_enter_y_escape_cancela()
    {
        // El piloto que lee y escribe, la opción de la PC y nada que falte para encender; eleventa, una lectura de mentiras que la prueba
        // suelta cuando quiere (la primera vez no se puede leer).
        var lecturas = 0;
        var soltar = new TaskCompletionSource();
        async Task<DatosEleventa> Leer(ServidorEleventa _, CancellationToken __)
        {
            if (Interlocked.Increment(ref lecturas) == 1)
                throw new InvalidOperationException("eleventa no contesta");
            await soltar.Task;
            return new DatosEleventa();
        }
        await using var servicio = await ServicioDePrueba.CrearAsync(s => s.AddSingleton(new RequisitosDelCatalogo([]))
                .AddSingleton(new EnsayoEnVivo(TimeProvider.System) { Leer = Leer }),
            ("Eleventa:Activo", "true"), ("Eleventa:Escribir", "true"),
            ("Eleventa:CatalogoDesdeElPos", "true"), ("Eleventa:Servidor", "127.0.0.1"), ("Eleventa:Puerto", "1"), ("Eleventa:Base", @"C:\eleventa\PDVDATA.FDB"),
            ("Eleventa:Clave", "x"), ("Eleventa:Caja", "4"), ("Eleventa:Cajero", "7"), ("Eleventa:SegundosMaximos", "3"),
            ("Eleventa:SegundosEntreEnvios", "3600"), ("Eleventa:Minutos", "600"), ("Eleventa:RespaldoObligatorio", "false"));
        var http = servicio.Fabrica.CreateClient();
        var caja = (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single();
        var dueno = await Leer<SesionDto>(await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("dueno", "3333")));
        var pagina = new PaginaQueContesta();
        await using var p = await ConfiguracionAsync(servicio, caja, dueno, pagina);
        await p.OprimirAsync(await p.PorIdAsync("cfg-inventario"));
        foreach (var opcion in new[] { "eleventa", "pos" })
        {
            var boton = await p.PorIdAsync($"aj-catalogo-manda-{opcion}");
            Assert.Equal(("button", "radio"), (boton.Etiqueta, boton.Atributos.GetValueOrDefault("role")));
            Assert.True(boton.Eventos.ContainsKey("onkeydown"), $"«{opcion}» sin flechas");
        }

        // Las flechas solo mueven el cursor: no se guarda nada.
        await p.TeclaAsync("aj-catalogo-manda-eleventa", "ArrowRight");
        Assert.Contains(pagina.Llamadas, l => l.Funcion == "enfocar" && l.Argumentos?[0] as string == "#aj-catalogo-manda-pos");
        Assert.False((await ComoEstaAsync(http, caja)).ElPosManda);
        Assert.DoesNotContain((await p.LeerAsync()).Elementos, e => e.Id == "aj-catalogo-manda-confirmar");

        // Elegirlo pide confirmar: la advertencia del dueño (con de quién es el riesgo) y el ensayo. El cursor va a la confirmación ya
        // pintada, y Escape es de ella (data-esc: no cierra la Configuración).
        var antes = pagina.Llamadas.Count;
        await p.OprimirAsync(await p.PorIdAsync("aj-catalogo-manda-pos"));
        Assert.Contains(AdvertenciaDelCatalogo.Texto, (await p.PorIdAsync("aj-catalogo-manda-advertencia")).Texto);
        Assert.Contains("el riesgo es de quien lo enciende", AdvertenciaDelCatalogo.Texto);
        var confirmar = await p.PorIdAsync("aj-catalogo-manda-confirmar");
        Assert.True(confirmar.Atributos.ContainsKey("data-esc"));
        Assert.Contains(pagina.Llamadas.Skip(antes), l => l.Funcion == "enfocar" && l.Argumentos?[0] as string == "#aj-catalogo-manda-confirmar");

        // Si no se pudo leer eleventa, Enter no lo enciende.
        await p.EsperarAsync(t => t.Contains("No se pudo leer eleventa"), "el ensayo que no leyó");
        await p.TeclaAsync("aj-catalogo-manda-confirmar", "Enter");
        Assert.False((await ComoEstaAsync(http, caja)).ElPosManda);
        await p.TeclaAsync("aj-catalogo-manda-confirmar", "Escape");
        Assert.False((await ComoEstaAsync(http, caja)).ElPosManda);
        Assert.DoesNotContain((await p.LeerAsync()).Elementos, e => e.Id == "aj-catalogo-manda-confirmar");

        // Otra vez: mientras se lee eleventa, Enter tampoco; ya leído, Enter lo enciende y queda en la bitácora quién y con qué advertencia.
        var eligiendo = p.OprimirAsync(await p.PorIdAsync("aj-catalogo-manda-pos"));
        await p.EsperarAsync(t => t.Contains("Leyendo eleventa"), "la lectura");
        await p.TeclaAsync("aj-catalogo-manda-confirmar", "Enter");
        Assert.False((await ComoEstaAsync(http, caja)).ElPosManda);
        soltar.SetResult();
        await eligiendo;
        await p.EsperarAsync(t => t.Contains("departamentos borrados"), "el ensayo");
        await p.TeclaAsync("aj-catalogo-manda-confirmar", "Enter");
        Assert.True((await ComoEstaAsync(http, caja)).ElPosManda);
        Assert.Equal("true", (await p.PorIdAsync("aj-catalogo-manda-pos")).Atributos.GetValueOrDefault("aria-checked"));

        // Apagarlo con lo de la pantalla viejo (decía que no había nada sin mandar): el servicio pide confirmarlo y la confirmación se abre
        // con lo que dice ahora. Escape cancela; Enter lo apaga.
        await using (var db = servicio.Base())
        {
            db.EnviosAEleventa.Add(new EnvioAEleventa { Tipo = TipoEnvioEleventa.Producto, VarianteId = await db.Variantes.Select(v => v.Id).FirstAsync(), CreadoUtc = DateTime.UtcNow });
            await db.SaveChangesAsync();
        }
        await p.OprimirAsync(await p.PorIdAsync("aj-catalogo-manda-eleventa"));
        Assert.True((await ComoEstaAsync(http, caja)).ElPosManda);
        Assert.Matches("se pierde|queda solo en el POS", (await p.PorIdAsync("aj-catalogo-manda-advertencia")).Texto);
        await p.TeclaAsync("aj-catalogo-manda-confirmar", "Escape");
        Assert.True((await ComoEstaAsync(http, caja)).ElPosManda);
        await p.OprimirAsync(await p.PorIdAsync("aj-catalogo-manda-eleventa"));
        await p.TeclaAsync("aj-catalogo-manda-confirmar", "Enter");
        Assert.False((await ComoEstaAsync(http, caja)).ElPosManda);

        await using var lectura = servicio.Base();
        Assert.Single(await lectura.Bitacora.AsNoTracking().Where(b => b.UsuarioId == dueno.UsuarioId
            && b.Detalle == $"Prendió «El POS manda en el catálogo», con la advertencia: {AdvertenciaDelCatalogo.Texto}").ToListAsync());
        Assert.Empty(p.Errores);
    }

    [Fact]
    public async Task Sin_la_opcion_de_la_pc_no_aparece()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync(("Eleventa:Activo", "true"), ("Eleventa:Escribir", "true"));
        var http = servicio.Fabrica.CreateClient();
        var caja = (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single();
        var dueno = await Leer<SesionDto>(await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("dueno", "3333")));
        await using var p = await ConfiguracionAsync(servicio, caja, dueno, new PaginaQueContesta());
        await p.OprimirAsync(await p.PorIdAsync("cfg-inventario"));

        Assert.DoesNotContain((await p.LeerAsync()).Elementos, e => e.Id?.StartsWith("aj-catalogo-manda", StringComparison.Ordinal) == true);
        Assert.DoesNotContain("Quién manda en el catálogo", await p.TextoAsync());
    }
}
