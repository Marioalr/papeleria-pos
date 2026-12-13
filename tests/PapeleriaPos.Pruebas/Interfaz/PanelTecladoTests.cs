using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using PapeleriaPos.Servicio.Central.Panel;

namespace PapeleriaPos.Pruebas.Interfaz;

/// <summary>
/// Manejo con solo teclado en las páginas del panel P1b (docs/propuestas/central-panel.md, «Cómo se maneja» y «El teclado»):
/// el cursor empieza en el primer campo que se usa (<c>autofocus</c>), el orden de Tab recorre todos los controles en el orden
/// natural del DOM sin saltos ni elementos atrapados, y Enter envía cada formulario POST sin requerir mouse ni JavaScript.
/// </summary>
public sealed partial class PanelTecladoTests
{
    [GeneratedRegex(@"<(input|button|a|form)\b([^>]*)>", RegexOptions.IgnoreCase)]
    private static partial Regex PatronEtiqueta();

    [GeneratedRegex("""([a-zA-Z0-9_-]+)(?:\s*=\s*"([^"]*)")?""")]
    private static partial Regex PatronAtributo();

    private sealed record EtiquetaHtml(string Nombre, Dictionary<string, string> Atributos)
    {
        public string? Id => Atributos.GetValueOrDefault("id");
    }

    private static async Task<(string Html, List<EtiquetaHtml> Etiquetas)> DibujarHtmlAsync<T>(Dictionary<string, object?> parametros)
        where T : IComponent
    {
        await using var servicios = new ServiceCollection().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(servicios, NullLoggerFactory.Instance);
        var html = await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var salida = await renderer.RenderComponentAsync<T>(ParameterView.FromDictionary(parametros));
            return salida.ToHtmlString();
        });

        var etiquetas = new List<EtiquetaHtml>();
        foreach (Match m in PatronEtiqueta().Matches(html))
        {
            var attrs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (Match a in PatronAtributo().Matches(m.Groups[2].Value))
                attrs[a.Groups[1].Value] = a.Groups[2].Success ? a.Groups[2].Value : "";
            etiquetas.Add(new EtiquetaHtml(m.Groups[1].Value.ToLowerInvariant(), attrs));
        }
        return (html, etiquetas);
    }

    private static List<EtiquetaHtml> EnOrdenDeTab(IReadOnlyList<EtiquetaHtml> etiquetas) =>
        etiquetas.Where(e =>
            ((e.Nombre == "input" && e.Atributos.GetValueOrDefault("type") != "hidden")
             || e.Nombre == "button"
             || e.Nombre == "a")
            && !e.Atributos.ContainsKey("disabled")
            && e.Atributos.GetValueOrDefault("tabindex") != "-1")
            .ToList();

    private static void AfirmarSinScriptsNiEstilosInline(string html, IReadOnlyList<EtiquetaHtml> etiquetas)
    {
        Assert.DoesNotContain("<script", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<style", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("javascript:", html, StringComparison.OrdinalIgnoreCase);
        foreach (var e in etiquetas)
        {
            Assert.False(e.Atributos.ContainsKey("style"), $"<{e.Nombre}#{e.Id}> no debe tener style inline.");
            Assert.All(e.Atributos.Keys, a => Assert.False(a.StartsWith("on", StringComparison.OrdinalIgnoreCase),
                $"<{e.Nombre}#{e.Id}> no debe tener evento inline «{a}»."));
            Assert.False(e.Atributos.TryGetValue("tabindex", out var tab) && int.TryParse(tab, out var n) && n > 0,
                $"<{e.Nombre}#{e.Id}> no debe usar tabindex positivo.");
        }
    }

    [Fact]
    public async Task Entrada_empieza_en_la_cuenta_recorre_con_Tab_y_envia_con_Enter()
    {
        var (html, etiquetas) = await DibujarHtmlAsync<Entrada>(new() { ["TokenValor"] = "ficha-prueba" });
        AfirmarSinScriptsNiEstilosInline(html, etiquetas);

        var formulario = Assert.Single(etiquetas, e => e.Nombre == "form");
        Assert.Equal("post", formulario.Atributos["method"]);
        Assert.Equal("/entrar", formulario.Atributos["action"]);

        var focoInicial = Assert.Single(etiquetas, e => e.Atributos.ContainsKey("autofocus"));
        Assert.Equal("entrada-nombre", focoInicial.Id);

        var tabOrden = EnOrdenDeTab(etiquetas);
        Assert.Equal(["entrada-nombre", "entrada-contrasena", "entrada-entrar", "entrada-ir-contrasena"], tabOrden.Select(e => e.Id));
        Assert.Equal("submit", tabOrden[2].Atributos["type"]);
    }

    [Fact]
    public async Task Contrasena_temporal_coloca_el_cursor_al_principio_y_recorre_con_Tab()
    {
        var (html, etiquetas) = await DibujarHtmlAsync<Contrasena>(new()
        {
            ["EstaAutenticado"] = false,
            ["TokenValor"] = "ficha-prueba",
        });
        AfirmarSinScriptsNiEstilosInline(html, etiquetas);

        var formulario = Assert.Single(etiquetas, e => e.Nombre == "form");
        Assert.Equal("post", formulario.Atributos["method"]);
        Assert.Equal("/contrasena", formulario.Atributos["action"]);

        var focoInicial = Assert.Single(etiquetas, e => e.Atributos.ContainsKey("autofocus"));
        Assert.Equal("contrasena-nombre", focoInicial.Id);

        var tabOrden = EnOrdenDeTab(etiquetas);
        Assert.Equal(
            ["contrasena-nombre", "contrasena-actual", "contrasena-nueva", "contrasena-confirmar", "contrasena-guardar", "contrasena-volver"],
            tabOrden.Select(e => e.Id));
        Assert.Equal("submit", tabOrden[4].Atributos["type"]);
    }

    [Fact]
    public async Task Contrasena_con_nombre_precargado_o_sesion_activa_coloca_el_cursor_en_la_clave_actual()
    {
        var (html1, elem1) = await DibujarHtmlAsync<Contrasena>(new()
        {
            ["EstaAutenticado"] = false,
            ["Nombre"] = "encargado",
            ["TokenValor"] = "ficha-prueba",
        });
        AfirmarSinScriptsNiEstilosInline(html1, elem1);
        Assert.Equal("contrasena-actual", Assert.Single(elem1, e => e.Atributos.ContainsKey("autofocus")).Id);

        var (html2, elem2) = await DibujarHtmlAsync<Contrasena>(new()
        {
            ["EstaAutenticado"] = true,
            ["Cuenta"] = "encargado",
            ["TokenValor"] = "ficha-prueba",
        });
        AfirmarSinScriptsNiEstilosInline(html2, elem2);
        Assert.Equal("contrasena-actual", Assert.Single(elem2, e => e.Atributos.ContainsKey("autofocus")).Id);
        Assert.Equal(
            [null, "panel-salir", "contrasena-actual", "contrasena-nueva", "contrasena-confirmar", "contrasena-guardar", "contrasena-volver"],
            EnOrdenDeTab(elem2).Select(e => e.Id));
    }

    [Fact]
    public async Task Bienvenida_tiene_foco_inicial_y_salir_en_orden_de_Tab()
    {
        var (html, etiquetas) = await DibujarHtmlAsync<Bienvenida>(new()
        {
            ["Cuenta"] = "encargado",
            ["TokenValor"] = "ficha-prueba",
        });
        AfirmarSinScriptsNiEstilosInline(html, etiquetas);

        var formSalir = Assert.Single(etiquetas, e => e.Nombre == "form");
        Assert.Equal("post", formSalir.Atributos["method"]);
        Assert.Equal("/salir", formSalir.Atributos["action"]);

        var focoInicial = Assert.Single(etiquetas, e => e.Atributos.ContainsKey("autofocus"));
        Assert.Equal("panel-cambiar-contrasena", focoInicial.Id);
        Assert.Equal([null, "panel-salir", "panel-cambiar-contrasena"], EnOrdenDeTab(etiquetas).Select(e => e.Id));
    }
}
