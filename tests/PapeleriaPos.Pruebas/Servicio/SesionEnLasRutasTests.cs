using System.IO.Pipelines;
using System.Net.Http.Json;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.DependencyInjection;
using PapeleriaPos.Nucleo.Contratos;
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

    /// <summary>
    /// Cada ruta de un servicio de verdad se trata como dice la tabla, tal como antes de guardar el trato en el filtro de cada ruta
    /// (auditoría 2, 2G): el de la tabla si todos sus métodos dan el mismo; con dos que dan distinto, o sin ruta, se compara (cerrado
    /// por omisión).
    /// </summary>
    [Fact]
    public void Cada_ruta_se_trata_como_dice_la_tabla_y_con_dos_tratos_o_sin_ruta_se_compara()
    {
        var rutas = servicio.Fabrica.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>().ToList();
        Assert.True(rutas.Count > 200, $"Solo {rutas.Count} rutas.");
        Assert.All(rutas, ruta =>
        {
            var tratos = (ruta.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? [])
                .Select(m => SesionEnLasRutas.TratoDe(m, ruta.RoutePattern.RawText!)).Distinct().ToList();
            Assert.Equal(tratos.Count == 1 ? tratos[0] : SesionEnLasRutas.Trato.Comparar, SesionEnLasRutas.TratoDe(ruta));
        });
        // Exenta con POST y comparar con DELETE (no está en la tabla): se compara.
        Assert.Equal(SesionEnLasRutas.Trato.Exenta, SesionEnLasRutas.TratoDe("POST", "/api/sesion"));
        var dosTratos = new RouteEndpoint(_ => Task.CompletedTask, RoutePatternFactory.Parse("/api/sesion"), 0,
            new EndpointMetadataCollection(new HttpMethodMetadata(["POST", "DELETE"])), "dos tratos");
        Assert.Equal(SesionEnLasRutas.Trato.Comparar, SesionEnLasRutas.TratoDe(dosTratos));
        Assert.Equal(SesionEnLasRutas.Trato.Comparar, SesionEnLasRutas.TratoDe(new Endpoint(_ => Task.CompletedTask, EndpointMetadataCollection.Empty, "sin ruta")));
        Assert.Equal(SesionEnLasRutas.Trato.Comparar, SesionEnLasRutas.TratoDe((Endpoint?)null));
    }

    /// <summary>
    /// Lo que guarda el filtro de una ruta solo sirve para esa misma ruta (auditoría 2, 2G): si por él pasara otra con otro trato, se
    /// calcula el suyo y no se guarda; lo guardado sigue siendo de la primera. Sin ruta, nada se guarda y se compara.
    /// </summary>
    [Fact]
    public void Lo_que_guarda_el_filtro_de_una_ruta_no_sirve_para_otra_ni_se_guarda_sin_ruta()
    {
        static RouteEndpoint Ruta(string metodo, string patron) => new(_ => Task.CompletedTask, RoutePatternFactory.Parse(patron), 0,
            new EndpointMetadataCollection(new HttpMethodMetadata([metodo])), $"{metodo} {patron}");
        var exenta = Ruta("POST", "/api/sesion");
        var soloConsulta = Ruta("POST", "/api/impresiones/cotizar");
        var noEstaEnLaTabla = Ruta("POST", "/api/no-esta-en-la-tabla");
        Assert.Equal(SesionEnLasRutas.Trato.Exenta, SesionEnLasRutas.TratoDe(exenta));
        Assert.Equal(SesionEnLasRutas.Trato.PorLaLlaveSoloConsulta, SesionEnLasRutas.TratoDe(soloConsulta));

        SesionEnLasRutas.TratoGuardado? guardado = null;
        Assert.Equal(SesionEnLasRutas.Trato.Exenta, SesionEnLasRutas.DeEstaRuta(ref guardado, exenta));
        Assert.Same(exenta, guardado?.Ruta);
        Assert.Equal(SesionEnLasRutas.Trato.PorLaLlaveSoloConsulta, SesionEnLasRutas.DeEstaRuta(ref guardado, soloConsulta));
        Assert.Equal(SesionEnLasRutas.Trato.Comparar, SesionEnLasRutas.DeEstaRuta(ref guardado, noEstaEnLaTabla));
        Assert.Equal(SesionEnLasRutas.Trato.Comparar, SesionEnLasRutas.DeEstaRuta(ref guardado, null));
        Assert.Same(exenta, guardado?.Ruta);
        Assert.Equal(SesionEnLasRutas.Trato.Exenta, guardado?.Trato);
        Assert.Equal(SesionEnLasRutas.Trato.Exenta, SesionEnLasRutas.DeEstaRuta(ref guardado, exenta));

        SesionEnLasRutas.TratoGuardado? sinRuta = null;
        Assert.Equal(SesionEnLasRutas.Trato.Comparar,
            SesionEnLasRutas.DeEstaRuta(ref sinRuta, new Endpoint(_ => Task.CompletedTask, EndpointMetadataCollection.Empty, "sin ruta")));
        Assert.Equal(SesionEnLasRutas.Trato.Comparar, SesionEnLasRutas.DeEstaRuta(ref sinRuta, null));
        Assert.Null(sinRuta);
    }

    /// <summary>
    /// Un servicio que contestó un POST con cuerpo por el filtro, con dirección, no se queda en memoria al desecharlo (auditoría 2, 2G):
    /// una ruta con cuerpo lleva dentro al servicio entero, y guardarla en algo estático lo dejaba vivo, de 12 MB en 12 MB, en cada prueba
    /// que arma el suyo. Se cuenta después de recoger la basura; uno puede seguir un momento en algo que va terminando.
    /// </summary>
    [Fact]
    public async Task Un_servicio_que_contesto_un_post_con_direccion_no_se_queda_en_memoria_al_desecharlo()
    {
        const int Servicios = 3;
        var vivos = new List<WeakReference>();
        for (var i = 0; i < Servicios; i++)
            vivos.Add(await ContestarYDesecharAsync());
        for (var vuelta = 0; vuelta < 10 && vivos.Count(v => v.IsAlive) > 1; vuelta++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            if (vivos.Count(v => v.IsAlive) > 1)
                await Task.Delay(200);
        }
        Assert.True(vivos.Count(v => v.IsAlive) <= 1, $"Siguen en memoria {vivos.Count(v => v.IsAlive)} de {Servicios} servicios ya desechados.");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<WeakReference> ContestarYDesecharAsync()
    {
        await using var otro = await ServicioDePrueba.CrearAsync();
        var red = otro.ConDirecciones();
        using (var respuesta = await red.DesdeEstaPc().PostAsJsonAsync("api/sesion", new SolicitudEntrada("cajero", "1111")))
            Assert.Equal(System.Net.HttpStatusCode.OK, respuesta.StatusCode);
        return new WeakReference(red.Services);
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
