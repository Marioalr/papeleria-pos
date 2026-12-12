using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Pruebas.Instalacion;
using PapeleriaPos.Servicio;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// Los clientes de la caja que hablan sin sesión (<c>sesion: null</c>: el alta, lo de fondo de la caja con sus fotos y el estreno de la
/// llave, y lo de los celulares) solo llaman rutas que el filtro deja pasar sin ella: exentas, o sin persona en la ruta ni en el cuerpo
/// (<see cref="SesionEnLasRutas.SeHaceSinSesion"/>).
/// Revisión del #365: el puente de eleventa iba sin sesión a rutas que la piden y ninguna prueba lo vio. Falla el día que alguien le agregue
/// una persona a una de estas rutas o a su cuerpo, y el día que uno de estos clientes llame una ruta que no está en la lista.
/// </summary>
public sealed class SinSesionSoloRutasSinPersonaTests(ServicioDePrueba servicio) : IClassFixture<ServicioDePrueba>
{
    /// <summary>Lo que llama cada cliente sin sesión (su archivo en PapeleriaPos.Interfaz): método y ruta, como en su código.</summary>
    private static readonly (string Archivo, string Metodo, string Ruta)[] Llamadas =
    [
        // El alta de la caja: todavía no entró nadie.
        ("AltaCifrada.cs", "GET", "api/estado"),
        ("AltaCifrada.cs", "POST", "api/alta/opciones"),
        ("AltaCifrada.cs", "POST", "api/alta"),
        // Lo de fondo de la caja: el latido, la copia, los créditos, el aviso de cambios y la bandeja.
        ("Contingencia.cs", "GET", "api/estado"),
        ("Contingencia.cs", "GET", "api/cajas"),
        ("Contingencia.cs", "GET", "api/cajas/{caja}/paquete"),
        ("Contingencia.cs", "GET", "api/cajas/{caja}/cambios"),
        ("Contingencia.cs", "GET", "api/cajas/{caja}/avisos"),
        ("Contingencia.cs", "POST", "api/cajas/{caja}/creditos"),
        ("Contingencia.cs", "POST", "api/cajas/{caja}/folio-usado"),
        ("Contingencia.cs", "GET", "api/turnos/{turno}/resumen"),
        ("Contingencia.cs", "POST", "api/bandeja/turnos"),
        ("Contingencia.cs", "POST", "api/bandeja/ventas"),
        ("Contingencia.cs", "POST", "api/bandeja/abonos"),
        ("Contingencia.cs", "POST", "api/bandeja/bitacora"),
        ("Contingencia.cs", "POST", "api/bandeja/turnos/{turno}/movimientos"),
        ("Contingencia.cs", "POST", "api/bandeja/turnos/{turno}/corte-z"),
        ("Contingencia.cs", "POST", "api/impresiones"),
        // Con el mismo transporte de fondo de Contingencia: las fotos de la venta y el estreno de la llave.
        ("FotosDeLaCaja.cs", "GET", "api/fotos/{varianteId}"),
        ("EstrenoDeLaLlave.cs", "GET", "api/cajas/equipos"),
        ("EstrenoDeLaLlave.cs", "POST", "api/cajas/{cajaId}/llave-nueva"),
        ("EstrenoDeLaLlave.cs", "POST", "api/cajas/{cajaId}/llave-nueva/confirmar"),
        // Lo de los celulares, por la red de fondo de la caja.
        ("ConteosDelCelularEnLaVenta.cs", "GET", "api/cajas/{caja}/conteos-recibidos"),
        ("TicketsDelCelular.cs", "GET", "api/cajas/{caja}/por-imprimir"),
        ("TicketsDelCelular.cs", "POST", "api/cajas/{caja}/por-imprimir"),
        ("TicketsDelCelular.cs", "GET", "api/cajas/{caja}/recibidos"),
        ("TicketsDelCelular.cs", "POST", "api/cajas/{caja}/recibidos"),
    ];

    [Fact]
    public void Cada_ruta_que_llaman_sin_sesion_pasa_el_filtro_sin_ella()
    {
        var rutas = servicio.Fabrica.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .SelectMany(r => (r.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? []).Select(m => (Metodo: m, Ruta: r)))
            .ToList();
        var malas = new List<string>();
        foreach (var (archivo, metodo, ruta) in Llamadas)
        {
            var suyas = rutas.Where(r => r.Metodo == metodo && Normal(r.Ruta.RoutePattern.RawText ?? "") == Normal(ruta)).ToList();
            if (suyas.Count == 0)
                malas.Add($"{archivo}: {metodo} {ruta} — no hay una ruta así en el servicio");
            // Si hay más de una así (las fotos: por variante y por archivo), todas tienen que pasar: no se sabe a cuál llega.
            foreach (var endpoint in suyas.Select(s => s.Ruta))
            {
                var trato = SesionEnLasRutas.TratoDe(metodo, endpoint.RoutePattern.RawText!);
                var plan = SesionEnLasRutas.Plan.De(endpoint.Metadata.GetMetadata<MethodInfo>()!);
                // PorLaLlaveSoloConsulta pasa sin sesión cuando quien llama no manda ningún id de persona (Contingencia.cs: api/turnos/{turno}/resumen).
                if (!SesionEnLasRutas.SeHaceSinSesion(trato, plan) && trato != SesionEnLasRutas.Trato.PorLaLlaveSoloConsulta)
                    malas.Add($"{archivo}: {metodo} {endpoint.RoutePattern.RawText} ({trato}) pide la sesión, y este cliente va sin ella");
            }
        }
        Assert.True(malas.Count == 0, string.Join("\n", malas));
    }

    [Fact]
    public void Esos_clientes_no_llaman_otras_rutas_que_las_de_la_lista()
    {
        var raiz = ServicioJsonTests.RaizDelRepositorio();
        foreach (var archivo in Llamadas.Select(l => l.Archivo).Distinct())
        {
            var codigo = File.ReadAllText(Path.Combine(raiz, "src", "PapeleriaPos.Interfaz", archivo));
            var enElCodigo = Regex.Matches(codigo, "\"(api/[^\"?]*)").Select(m => Normal(m.Groups[1].Value))
                .Concat(Regex.Matches(codigo, @"RutasDeLaRedCifrada\.(\w+)").Select(m => DeLaRedCifrada(m.Groups[1].Value)))
                .ToHashSet();
            var enLaLista = Llamadas.Where(l => l.Archivo == archivo).Select(l => Normal(l.Ruta)).ToHashSet();
            Assert.True(enElCodigo.SetEquals(enLaLista),
                $"{archivo}: en el código y no en la lista: {string.Join(", ", enElCodigo.Except(enLaLista))}; "
                + $"en la lista y no en el código: {string.Join(", ", enLaLista.Except(enElCodigo))}");
        }
        // Las rutas PorLaLlaveSoloConsulta que llama un cliente sin sesión nunca llevan usuarioId en el código.
        var contingencia = File.ReadAllText(Path.Combine(raiz, "src", "PapeleriaPos.Interfaz", "Contingencia.cs"));
        Assert.DoesNotContain("resumen?usuarioId", contingencia, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Cada archivo de la caja que arma un transporte sin sesión (<c>sesion: null</c>, o un <c>null</c> sin nombre al final) está en la
    /// lista: un cliente nuevo sin sesión no entra sin que sus rutas se revisen aquí.
    /// </summary>
    [Fact]
    public void Cada_archivo_de_la_caja_que_va_sin_sesion_esta_en_la_lista()
    {
        var carpeta = Path.Combine(ServicioJsonTests.RaizDelRepositorio(), "src", "PapeleriaPos.Interfaz");
        var sinSesion = Directory.EnumerateFiles(carpeta, "*.*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(carpeta, f).Replace('\\', '/'))
            .Where(f => (f.EndsWith(".cs") || f.EndsWith(".razor")) && !f.StartsWith("bin/") && !f.StartsWith("obj/"))
            .Where(f => File.ReadLines(Path.Combine(carpeta, f)).Any(l => !l.TrimStart().StartsWith("//") && TransporteSinSesion.IsMatch(l)))
            .ToHashSet();
        var enLaLista = Llamadas.Select(l => l.Archivo).ToHashSet();
        Assert.NotEmpty(sinSesion);
        Assert.True(sinSesion.IsSubsetOf(enLaLista), $"Van sin sesión y no están en la lista: {string.Join(", ", sinSesion.Except(enLaLista))}");
    }

    private static readonly Regex TransporteSinSesion =
        new(@"sesion:\s*null|(new\s+Transporte\s*\(|Transporte\??\s+\w+\s*=\s*new\s*\()[^;]*,\s*null\s*\)");

    /// <summary>La ruta de una constante o un método de <see cref="RutasDeLaRedCifrada"/>, normalizada (la caja como «{}»).</summary>
    private static string DeLaRedCifrada(string nombre)
    {
        var tipo = typeof(RutasDeLaRedCifrada);
        var ruta = tipo.GetField(nombre)?.GetValue(null) as string
            ?? tipo.GetMethod(nombre, [typeof(Guid)])?.Invoke(null, [Guid.Empty]) as string
            ?? throw new InvalidOperationException($"RutasDeLaRedCifrada.{nombre} no es una ruta");
        return Normal(ruta.Replace(Guid.Empty.ToString(), "{}"));
    }

    /// <summary>La ruta sin la diagonal de las orillas, en minúsculas, con cada parámetro como «{}» (sin su nombre ni su tipo).</summary>
    private static string Normal(string ruta) => Regex.Replace(ruta.Trim('/').ToLowerInvariant(), @"\{[^}]*\}", "{}");
}
