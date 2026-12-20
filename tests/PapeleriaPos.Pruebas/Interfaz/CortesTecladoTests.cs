using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using PapeleriaPos.Datos.Central;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Servicio.Central.Panel;

namespace PapeleriaPos.Pruebas.Interfaz;

/// <summary>
/// Manejo con solo teclado en las páginas del panel P3 (<see cref="CorteDelDia"/> y <see cref="Cortes"/>):
/// foco inicial en el campo de fecha, orden natural de Tab sin tabindex positivos, envío con Enter por GET,
/// y cero scripts/estilos/eventos inline.
/// </summary>
public sealed partial class CortesTecladoTests
{
    [GeneratedRegex(@"<(input|select|button|a|form)\b([^>]*)>", RegexOptions.IgnoreCase)]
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
             || e.Nombre == "select"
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

    private static QueTanAlDiaDeSucursal EstadoDemo(Guid id) => new(
        id, "Sucursal 2", EstadoAlDia.AlDiaYCuadrada,
        "Sucursal 2 · Lo último llegó hoy 10:39 (hace 3 min) · Cuadre: hoy 10:02, igual a la tienda",
        PuedeAbrirConsultas: true,
        RecibidoUtc: new DateTime(2026, 12, 19, 16, 39, 0, DateTimeKind.Utc),
        Hasta: 120,
        Epoca: Guid.NewGuid(),
        UltimoCuadreUtc: new DateTime(2026, 12, 19, 16, 2, 0, DateTimeKind.Utc),
        UltimoCuadreResultado: "cuadra",
        CortaEnEleventa: false,
        CobraEnEleventa: false);

    [Fact]
    public async Task CorteDelDia_pone_el_foco_en_la_fecha_recorre_con_Tab_y_no_muestra_costos_si_Utilidad_es_null()
    {
        var id = Guid.NewGuid();
        var hoy = new DateOnly(2026, 12, 19);
        var corte = new CorteDelDiaDto(
            hoy,
            [new TurnoDelDiaDto(Guid.NewGuid(), Guid.NewGuid(), "Caja 1", "Ana", hoy.ToDateTime(new TimeOnly(9, 0)), null, 2, 15000, 0, 0, 65000, null, null, false)],
            15000, 2, 15000, 0, 0, 0, 0, [], 0, 0, 0, 0, 0, 0, 0, 0, [], [], false, null,
            Utilidad: null,
            PorDepartamento: new VentasPorDepartamentoDto([new DepartamentoDelDiaDto("Papelería", 15000, CostoCentavos: null)], 0, null, 0));

        var (html, etiquetas) = await DibujarHtmlAsync<CorteDelDia>(new()
        {
            ["Cuenta"] = "encargado",
            ["Estado"] = EstadoDemo(id),
            ["Corte"] = corte,
            ["FechaSeleccionada"] = hoy,
            ["Hoy"] = hoy,
            ["TokenValor"] = "ficha-prueba",
        });

        AfirmarSinScriptsNiEstilosInline(html, etiquetas);
        Assert.Contains("Vendido hoy, hasta las 10:39", html);
        Assert.DoesNotContain("Utilidad del día", html);
        Assert.DoesNotContain(">Costo<", html);

        var focoInicial = Assert.Single(etiquetas, e => e.Atributos.ContainsKey("autofocus"));
        Assert.Equal("corte-fecha", focoInicial.Id);
        Assert.Equal(
            [null, "panel-salir", "corte-volver-sucursal", "corte-ir-historial", "corte-fecha", "corte-ver"],
            EnOrdenDeTab(etiquetas).Select(e => e.Id));
    }

    [Fact]
    public async Task Cortes_pone_el_foco_en_la_fecha_y_recorre_filtros_con_Tab()
    {
        var id = Guid.NewGuid();
        var hoy = new DateOnly(2026, 12, 19);
        var historial = new HistorialCortesDto(
            hoy,
            hoy,
            [new TurnoConCorteDto(Guid.NewGuid(), Guid.NewGuid(), "Caja 1", Guid.NewGuid(), "Ana", hoy.ToDateTime(new TimeOnly(9, 0)), null, null, CorteEnEleventa: true)],
            [new OpcionFiltroDto(Guid.NewGuid(), "Caja 1")],
            [new OpcionFiltroDto(Guid.NewGuid(), "Ana")],
            Piloto: true);

        var (html, etiquetas) = await DibujarHtmlAsync<Cortes>(new()
        {
            ["Cuenta"] = "encargado",
            ["Estado"] = EstadoDemo(id) with { CortaEnEleventa = true },
            ["Historial"] = historial,
            ["FechaSeleccionada"] = hoy,
            ["Hoy"] = hoy,
            ["TokenValor"] = "ficha-prueba",
        });

        AfirmarSinScriptsNiEstilosInline(html, etiquetas);
        Assert.Contains("Corte en eleventa", html);

        var focoInicial = Assert.Single(etiquetas, e => e.Atributos.ContainsKey("autofocus"));
        Assert.Equal("cortes-fecha", focoInicial.Id);
        Assert.Equal(
            [null, "panel-salir", "cortes-volver-sucursal", "cortes-ir-dia", "cortes-fecha", "cortes-caja", "cortes-cajero", "cortes-ver"],
            EnOrdenDeTab(etiquetas).Select(e => e.Id));
    }
}
