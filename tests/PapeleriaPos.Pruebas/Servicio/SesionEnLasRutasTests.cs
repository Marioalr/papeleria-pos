using System.IO.Pipelines;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using PapeleriaPos.Servicio;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// Que ninguna ruta se escape del filtro de la sesión (auditoría 2, R4; docs/propuestas/sesion-y-tls.md, decisión 5): cada <see cref="Guid"/>
/// de los parámetros de cada ruta de la tienda y de sus cuerpos, por tipo y a cualquier profundidad, está en una de tres listas cerradas:
/// de quien hace la acción (el filtro lo compara con la sesión), de otra persona, o de algo que no es una persona. Uno nuevo hace fallar la
/// prueba aunque se llame parecido: quien escribe la ruta lo clasifica. Y ninguna ruta de la tienda recibe el cuerpo sin tipo.
/// </summary>
public sealed class SesionEnLasRutasTests(ServicioDePrueba servicio) : IClassFixture<ServicioDePrueba>
{
    [Fact]
    public void Cada_id_de_cada_ruta_esta_en_una_de_las_tres_listas_y_ninguna_recibe_el_cuerpo_sin_tipo()
    {
        var rutas = Rutas();
        Assert.True(rutas.Count > 300, $"Solo {rutas.Count} rutas: ¿cambió cómo se registran?");
        var sinClasificar = new SortedSet<string>(StringComparer.Ordinal);
        var sinTipo = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var (nombre, metodo) in rutas)
        {
            foreach (var p in metodo.GetParameters())
            {
                if (p.ParameterType == typeof(Guid) || p.ParameterType == typeof(Guid?))
                {
                    if (!Clasificado(p.Name!, enElCuerpo: false))
                        sinClasificar.Add($"{nombre} · {p.Name}");
                    continue;
                }
                if (CuerpoSinTipo(p.ParameterType))
                    sinTipo.Add($"{nombre} · {p.Name} ({p.ParameterType.Name})");
                foreach (var campo in GuidsDentro(p.ParameterType, []))
                {
                    if (!Clasificado(campo, enElCuerpo: true))
                        sinClasificar.Add($"{nombre} · {p.ParameterType.Name}.{campo}");
                }
            }
        }
        Assert.True(sinClasificar.Count == 0, "Sin clasificar en SesionEnLasRutas:\n" + string.Join("\n", sinClasificar));
        Assert.True(sinTipo.Count == 0, "Reciben el cuerpo sin tipo (el filtro no ve nada):\n" + string.Join("\n", sinTipo));
    }

    [Fact]
    public void La_tabla_de_excepciones_solo_nombra_rutas_que_existen()
    {
        var existentes = Rutas().Select(r => r.Nombre.ToLowerInvariant()).ToHashSet();
        Assert.All(SesionEnLasRutas.Excepciones, e => Assert.Contains($"{e.Metodo} {e.Ruta}".ToLowerInvariant(), existentes));
    }

    /// <summary>Las rutas de la API de la tienda con su manejador («POST /api/…»); las del central no son de la tienda.</summary>
    private List<(string Nombre, MethodInfo Metodo)> Rutas()
    {
        var fuente = servicio.Fabrica.Services.GetRequiredService<EndpointDataSource>();
        return fuente.Endpoints.OfType<RouteEndpoint>()
            .Where(r => r.RoutePattern.RawText?.StartsWith("/api/", StringComparison.OrdinalIgnoreCase) == true
                && !r.RoutePattern.RawText.StartsWith("/api/central/", StringComparison.OrdinalIgnoreCase))
            .SelectMany(r => (r.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? ["?"])
                .Select(m => (Nombre: $"{m} {r.RoutePattern.RawText}", Metodo: r.Metadata.GetMetadata<MethodInfo>())))
            .Where(r => r.Metodo is not null)
            .Select(r => (r.Nombre, r.Metodo!))
            .ToList();
    }

    private static bool Clasificado(string nombre, bool enElCuerpo) =>
        (enElCuerpo ? SesionEnLasRutas.QuienHaceEnElCuerpo : SesionEnLasRutas.QuienHaceEnLaRuta).Contains(nombre)
        || nombre == SesionEnLasRutas.QuienAtendio
        || SesionEnLasRutas.DeOtraPersona.Contains(nombre)
        || SesionEnLasRutas.NoEsPersona.Contains(nombre);

    private static bool CuerpoSinTipo(Type tipo) =>
        tipo == typeof(HttpRequest) || tipo == typeof(JsonElement) || tipo == typeof(JsonDocument) || tipo == typeof(JsonNode)
        || tipo == typeof(JsonObject) || typeof(Stream).IsAssignableFrom(tipo) || tipo == typeof(PipeReader) || tipo == typeof(IFormCollection)
        || tipo == typeof(IFormFile);

    /// <summary>Los nombres de los Guid dentro de un tipo del cuerpo, a cualquier profundidad (como los recorre el filtro).</summary>
    private static IEnumerable<string> GuidsDentro(Type tipo, HashSet<Type> enCamino)
    {
        if (SesionEnLasRutas.Recorrido.EsHoja(tipo) || !enCamino.Add(tipo))
            yield break;
        if (SesionEnLasRutas.Recorrido.Elemento(tipo) is { } elemento)
        {
            foreach (var n in GuidsDentro(elemento, enCamino))
                yield return n;
        }
        else
        {
            foreach (var propiedad in SesionEnLasRutas.Recorrido.Propiedades(tipo))
            {
                if (propiedad.PropertyType == typeof(Guid) || propiedad.PropertyType == typeof(Guid?))
                    yield return propiedad.Name;
                else
                {
                    foreach (var n in GuidsDentro(propiedad.PropertyType, enCamino))
                        yield return n;
                }
            }
        }
        enCamino.Remove(tipo);
    }
}
