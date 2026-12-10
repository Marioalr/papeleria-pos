using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Interfaz.Componentes;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Pruebas.Instalacion;
using SkiaSharp;

namespace PapeleriaPos.Pruebas.Interfaz;

/// <summary>
/// La franja de una caja que todavía no habla cifrado con su caja principal (auditoría 2, 2G). Si no entró por el puerto cifrado y la caja
/// principal dice en su estado que escucha en él, la frase pide volver a correr su actualización (abre el puerto); si no lo dice (una de
/// antes, o el campo vacío) o la ruta del estreno no existe (404), la de siempre, «actualiza la caja principal». El campo solo escoge la
/// frase: por dónde va la caja, a qué puerto, el estreno y la llave son los mismos con él o sin él. Contra una caja principal de mentiras,
/// sin red: el puerto cifrado se cierra o contesta 404 a voluntad.
/// </summary>
public sealed class FranjaSinCifrarTests : IDisposable
{
    private const string LlaveDeAntes = "llave-de-antes-de-prueba";

    private static readonly Uri LaPrincipal = new("http://192.168.1.10:5080/");

    private const string EstadoDeAntes = """{"servicio":"Papelería POS","version":"1.0.0","sucursales":["Sucursal de prueba"]}""";

    private static string EstadoCon(string puerto) =>
        $$"""{"servicio":"Papelería POS","version":"1.0.1","sucursales":["Sucursal de prueba"],"puertoCifrado":{{puerto}}}""";

    private readonly CarpetaDePrueba _carpeta = new();

    public void Dispose() => _carpeta.Dispose();

    /// <summary>
    /// Dos cajas iguales con el puerto cifrado cerrado: a una la caja principal le dice que escucha (en otro puerto, para ver que no se
    /// sigue), a la otra no le dice nada. Lo único distinto es la frase; lo que pide la caja, a dónde, con qué llave, cuántas veces intenta
    /// estrenar y lo que guarda de su llave son lo mismo.
    /// </summary>
    [Fact]
    public async Task Si_la_principal_dice_que_escucha_solo_cambia_la_frase_y_no_la_ruta_ni_el_estreno_ni_la_llave()
    {
        using var dice = Caja.Abrir(_carpeta, EstadoCon("5099"), PrincipalFalsa.Cifrado.Cerrado);
        using var calla = Caja.Abrir(_carpeta, EstadoDeAntes, PrincipalFalsa.Cifrado.Cerrado);

        foreach (var caja in new[] { dice, calla })
        {
            await caja.Contingencia.LatidoAsync();
            caja.Reloj.Avanzar(Contingencia.EstrenoOtraVez);
            await caja.Contingencia.LatidoAsync();
        }

        Assert.Equal(AvisosDeRed.SinEntrarAlCifrado(5082), dice.Contingencia.SinCifrar);
        Assert.Equal(AvisosDeRed.SinCifrar, calla.Contingencia.SinCifrar);
        foreach (var caja in new[] { dice, calla })
        {
            Assert.True(caja.Contingencia.PrincipalSinCifrar);
            Assert.True(caja.Contingencia.ServidorResponde);
            // La llave de antes, sin estrenar: sigue por HTTP al 5080, y el puerto cifrado es el suyo, no el que dijo el estado.
            Assert.Equal(LlaveDeAntes, caja.Conexion.Llave);
            Assert.False(caja.Conexion.LlaveNueva);
            Assert.False(caja.Conexion.PorTls);
            Assert.False(caja.Conexion.YaHabloTls);
            Assert.Equal(5082, caja.Conexion.PuertoCifrado);
            Assert.Equal(LaPrincipal, caja.Conexion.Destino);
            Assert.True(EstrenoDeLaLlave.Falta(caja.Conexion));
            // Dos latidos, dos intentos de estrenar, los dos al 5082 con TLS; lo demás, al 5080 con la llave de antes.
            Assert.Equal(2, caja.Principal.Pedidas.Count(p => p.Puerto == 5082));
            Assert.All(caja.Principal.Pedidas.Where(p => p.Puerto == 5082), p => Assert.Equal(Uri.UriSchemeHttps, p.Esquema));
            Assert.All(caja.Principal.Pedidas.Where(p => p.Puerto != 5082), p => Assert.Equal((Uri.UriSchemeHttp, 5080, LlaveDeAntes), (p.Esquema, p.Puerto, p.Llave)));
            Assert.DoesNotContain(caja.Principal.Pedidas, p => p.Puerto == 5099);
        }
        Assert.Equal(Peticiones(calla), Peticiones(dice));
    }

    /// <summary>Lo que pidió una caja, sin la llave de estrenar (cada caja hace la suya): el método, a dónde y con qué llave.</summary>
    private static List<string> Peticiones(Caja caja) =>
        [.. caja.Principal.Pedidas.Select(p => $"{p.Metodo} {p.Esquema}://{p.Puerto}{Regex.Replace(p.Ruta, "[0-9a-f]{8}-[0-9a-f-]{27}", "{caja}")} {(p.Llave == LlaveDeAntes ? "llave de antes" : p.Llave is null ? "sin llave" : "otra llave")}")
            .Order(StringComparer.Ordinal)];

    public static TheoryData<string, string, PrincipalFalsa.Cifrado> LaDeSiempre => new()
    {
        { "sin el campo (una caja principal de antes)", EstadoDeAntes, PrincipalFalsa.Cifrado.Cerrado },
        { "con el campo vacío", EstadoCon("null"), PrincipalFalsa.Cifrado.Cerrado },
        { "con la ruta del estreno que no existe (404), aunque diga que escucha", EstadoCon("5082"), PrincipalFalsa.Cifrado.SinLaRuta },
        { "con la ruta que no existe y sin el campo", EstadoDeAntes, PrincipalFalsa.Cifrado.SinLaRuta },
    };

    [Theory]
    [MemberData(nameof(LaDeSiempre))]
    public async Task Sin_el_campo_con_el_campo_vacio_o_con_un_404_la_frase_es_la_de_siempre(string caso, string estado, PrincipalFalsa.Cifrado cifrado)
    {
        using var caja = Caja.Abrir(_carpeta, estado, cifrado);

        await caja.Contingencia.LatidoAsync();

        Assert.True(caja.Contingencia.PrincipalSinCifrar, caso);
        Assert.Equal(AvisosDeRed.SinCifrar, caja.Contingencia.SinCifrar);
        Assert.False(caja.Conexion.LlaveNueva, caso);
        Assert.Equal(LaPrincipal, caja.Conexion.Destino);
        var franja = await caja.FranjaAsync(t => t.Contains(AvisosDeRed.SinCifrar, StringComparison.Ordinal));
        Assert.DoesNotContain("no se pudo entrar", franja, StringComparison.Ordinal);
    }

    /// <summary>
    /// Con el puerto cifrado cerrado y la caja principal que dice que escucha, la franja pide avisar y volver a correr su actualización. En
    /// cuanto se abre y el estreno sale, la franja ya no dice nada de cifrar y la caja sigue por TLS.
    /// </summary>
    [Fact]
    public async Task Con_el_puerto_cerrado_la_franja_pide_correr_otra_vez_la_actualizacion_y_al_estrenar_se_quita()
    {
        using var caja = Caja.Abrir(_carpeta, EstadoCon("5082"), PrincipalFalsa.Cifrado.Cerrado);

        await caja.Contingencia.LatidoAsync();

        var franja = await caja.FranjaAsync(t => t.Contains("Sin cifrar", StringComparison.Ordinal));
        Assert.Contains("Sin cifrar: no se pudo entrar por el puerto cifrado (5082) de la caja principal. Avisa al dueño: hay que volver a correr ahí "
            + "la actualización.", franja, StringComparison.Ordinal);
        Assert.DoesNotContain(AvisosDeRed.SinCifrar, franja, StringComparison.Ordinal);

        caja.Principal.ElCifrado = PrincipalFalsa.Cifrado.Abierto;
        caja.Reloj.Avanzar(Contingencia.EstrenoOtraVez);
        await caja.Contingencia.LatidoAsync();

        Assert.False(caja.Contingencia.PrincipalSinCifrar);
        Assert.Null(caja.Contingencia.SinCifrar);
        Assert.True(caja.Conexion.LlaveNueva);
        Assert.NotEqual(LlaveDeAntes, caja.Conexion.Llave);
        Assert.True(caja.Conexion.PorTls);
        Assert.Equal(new Uri("https://192.168.1.10:5082/"), caja.Conexion.Destino);
        var despues = await caja.FranjaAsync(_ => true);
        Assert.DoesNotContain("Sin cifrar", despues, StringComparison.Ordinal);
    }

    // ── Que quepa ──

    /// <summary>La ventana más angosta de una caja: el monitor de 1366 × 768 para el que se diseñó (docs/arquitectura.md), maximizada.</summary>
    private const float AnchoDeLaVentana = 1366;

    /// <summary>La misma ventana con Windows al 125 %: Blazor la ve de 1366 / 1.25 px.</summary>
    private const float AnchoAl125 = AnchoDeLaVentana / 1.25f;

    /// <summary>De caja.css: la franja va a todo lo ancho (dentro de .caja), con 12 px de relleno a cada lado, en la letra del cuerpo (15 px) y en 600.</summary>
    private const float Relleno = 2 * 12;

    private const float TamanoDeLetra = 15;

    [Fact]
    public void Lo_que_se_mide_es_lo_que_dice_caja_css()
    {
        var css = ContratoDelInstaladorTests.Leer("src", "PapeleriaPos.Interfaz", "wwwroot", "caja.css");
        Assert.Contains(".franja-contingencia { padding: 6px 12px; font-weight: 600; text-align: center; }", css, StringComparison.Ordinal);
        Assert.Contains("body { font-family: \"Segoe UI\", system-ui, sans-serif; font-size: 15px;", css, StringComparison.Ordinal);
        Assert.Contains(".caja { height: 100vh; display: flex; flex-direction: column; }", css, StringComparison.Ordinal);
        // La tarjeta del alta (ConfigurarCaja: «tarjeta ancha»): 640 px con su relleno y su borde adentro; el error, en la letra del cuerpo.
        Assert.Contains("* { box-sizing: border-box; }", css, StringComparison.Ordinal);
        Assert.Contains(".tarjeta { background: #fff; border: 1px solid var(--borde); border-radius: 8px; padding: 24px 28px; width: 380px;", css,
            StringComparison.Ordinal);
        Assert.Contains(".tarjeta.ancha { width: 640px; }", css, StringComparison.Ordinal);
        Assert.Contains(".error { color: var(--error); margin: 4px 0; }", css, StringComparison.Ordinal);
        Assert.Contains("<div class=\"tarjeta ancha configurar-caja\">",
            ContratoDelInstaladorTests.Leer("src", "PapeleriaPos.Interfaz", "Componentes", "ConfigurarCaja.razor"), StringComparison.Ordinal);
    }

    /// <summary>
    /// Las dos frases caben en un renglón de la franja en la ventana de 1366, y con Windows al 125 % en dos a lo más. Se cuentan renglones
    /// con la letra de la caja (Segoe UI Semibold) donde está, y donde no (Linux), con DejaVu Sans Bold, que es más ancha: si cabe con
    /// ella, cabe con la de verdad.
    /// </summary>
    [Fact]
    public void Las_frases_de_sin_cifrar_caben_en_un_renglon_de_la_franja()
    {
        using var letra = new SKFont(Letra("seguisb.ttf", "DejaVuSans-Bold.ttf"), TamanoDeLetra);
        foreach (var frase in new[] { AvisosDeRed.SinCifrar, AvisosDeRed.SinEntrarAlCifrado(5082) })
        {
            Assert.True(Renglones(frase, AnchoDeLaVentana - Relleno, letra) == 1,
                $"«{frase}» mide {letra.MeasureText(frase):N0} px y no cabe en un renglón de {AnchoDeLaVentana - Relleno:N0} px.");
            Assert.True(Renglones(frase, AnchoAl125 - Relleno, letra) <= 2, $"«{frase}», con Windows al 125 %, en más de dos renglones.");
        }
    }

    /// <summary>Lo de adentro de la tarjeta del alta: 640 px menos su relleno (28 a cada lado) y su borde (1 a cada lado).</summary>
    private const float AnchoDeLaTarjetaDelAlta = 640 - 2 * 28 - 2 * 1;

    /// <summary>
    /// Lo que dice el alta cuando la caja principal no contesta cifrado: una frase para los dos casos (una de antes, o una actualizada que no
    /// deja entrar por su puerto), porque desde ahí no se distinguen. Sale solo en la tarjeta del alta, en la letra del cuerpo: cabe en tres
    /// renglones, contados con Segoe UI donde está y con DejaVu Sans, más ancha, donde no. Con la de antes eran dos.
    /// </summary>
    [Fact]
    public void La_frase_del_alta_sin_red_cifrada_dice_que_hacer_en_los_dos_casos_y_cabe_en_tres_renglones()
    {
        Assert.Equal("La caja principal no contesta por la red cifrada, y el alta de una caja ya solo va cifrada: actualízala o, si ya está "
            + "actualizada, vuelve a correr ahí su actualización (abre el 5082).", AltaCifrada.SinCifrar);
        using var letra = new SKFont(Letra("segoeui.ttf", "DejaVuSans.ttf"), TamanoDeLetra);
        var renglones = Renglones(AltaCifrada.SinCifrar, AnchoDeLaTarjetaDelAlta, letra);
        Assert.True(renglones <= 3, $"La frase del alta va en {renglones} renglones de {AnchoDeLaTarjetaDelAlta:N0} px.");
    }

    /// <summary>Los renglones de un texto que se parte por los espacios, como lo hace el navegador.</summary>
    private static int Renglones(string texto, float ancho, SKFont letra)
    {
        var renglones = 1;
        var renglon = "";
        foreach (var palabra in texto.Split(' '))
        {
            var conElla = renglon.Length == 0 ? palabra : $"{renglon} {palabra}";
            if (renglon.Length == 0 || letra.MeasureText(conElla) <= ancho)
                renglon = conElla;
            else
            {
                renglones++;
                renglon = palabra;
            }
        }
        return renglones;
    }

    /// <summary>
    /// Una letra de la caja, de su archivo: la de Windows donde está (Segoe UI), y si no, la de DejaVu Sans que se le da, más ancha (el SkiaSharp
    /// de Linux de este repo no trae quién busque las fuentes del sistema).
    /// </summary>
    private static SKTypeface Letra(string enWindows, string enLinux)
    {
        var candidatas = new List<string>
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), enWindows),
            $"/usr/share/fonts/truetype/dejavu/{enLinux}",
            $"/usr/share/fonts/TTF/{enLinux}",
            $"/usr/share/fonts/dejavu/{enLinux}",
        };
        if (Directory.Exists("/usr/share/fonts"))
            candidatas.AddRange(Directory.EnumerateFiles("/usr/share/fonts", enLinux, SearchOption.AllDirectories));
        foreach (var ruta in candidatas)
            if (Path.IsPathRooted(ruta) && File.Exists(ruta) && SKTypeface.FromFile(ruta) is { } letra)
                return letra;
        throw new InvalidOperationException($"No se encontró la letra para medir ({enWindows} o {enLinux}).");
    }

    // ── La caja y su caja principal de mentiras ──

    private sealed record Caja(ConexionCaja Conexion, Contingencia Contingencia, PrincipalFalsa Principal, RelojDeLaRed Reloj) : IDisposable
    {
        /// <summary>Una caja dada de alta con su llave de antes y la llave del servicio conocida: le falta estrenar.</summary>
        public static Caja Abrir(CarpetaDePrueba carpeta, string estado, PrincipalFalsa.Cifrado cifrado)
        {
            var conexion = new ConexionCaja
            {
                Servicio = LaPrincipal,
                CajaId = Guid.NewGuid(),
                Llave = LlaveDeAntes,
                LlaveDelServicio = "llave-del-servicio-de-prueba",
                PideAlta = true,
            };
            var principal = new PrincipalFalsa { Estado = estado, ElCifrado = cifrado };
            var reloj = RelojDeLaRed.Nuevo();
            var contingencia = new Contingencia(new AlmacenLocal(Path.Combine(carpeta.Ruta, $"caja-{Guid.NewGuid():N}.db")), new HttpClient(principal),
                conexion, reloj);
            return new Caja(conexion, contingencia, principal, reloj);
        }

        /// <summary>El texto de la franja, en cuanto cumple con lo que se espera.</summary>
        public async Task<string> FranjaAsync(Func<string, bool> cuando)
        {
            await using var servicios = new ServiceCollection().AddSingleton(Conexion).AddSingleton(Contingencia).BuildServiceProvider();
            var pantalla = new PantallaSinNavegador(servicios);
            await using var _ = pantalla;
            await pantalla.AbrirAsync<FranjaContingencia>([]);
            await pantalla.EsperarAsync(cuando, "la franja");
            return await pantalla.TextoAsync();
        }

        public void Dispose() => Contingencia.Cerrar(TimeSpan.FromSeconds(20));
    }

    /// <summary>
    /// Una caja principal de mentiras en 192.168.1.10: su <c>api/estado</c> por el 5080 contesta lo que se le diga, y su puerto cifrado está
    /// cerrado (no se puede conectar), contesta 404 a todo (la ruta del estreno no existe) o deja estrenar. Lo demás, 404.
    /// </summary>
    public sealed class PrincipalFalsa : HttpMessageHandler
    {
        public enum Cifrado
        {
            Cerrado,
            SinLaRuta,
            Abierto,
        }

        public required string Estado { get; init; }

        public Cifrado ElCifrado { get; set; }

        private readonly ConcurrentQueue<(string Metodo, string Esquema, int Puerto, string Ruta, string? Llave)> _pedidas = new();

        public IReadOnlyList<(string Metodo, string Esquema, int Puerto, string Ruta, string? Llave)> Pedidas => [.. _pedidas];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage peticion, CancellationToken cancellationToken)
        {
            var uri = peticion.RequestUri!;
            var llave = peticion.Headers.TryGetValues(ClienteCaja.EncabezadoLlave, out var llaves) ? llaves.FirstOrDefault() : null;
            _pedidas.Enqueue((peticion.Method.Method, uri.Scheme, uri.Port, uri.AbsolutePath, llave));
            if (uri.Port == ConexionCaja.PuertoCifradoPorOmision)
            {
                if (ElCifrado == Cifrado.Cerrado)
                    throw new HttpRequestException(HttpRequestError.ConnectionError, "El puerto cifrado no deja conectar.");
                if (ElCifrado == Cifrado.SinLaRuta)
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
                if (uri.AbsolutePath.EndsWith("/llave-nueva/confirmar", StringComparison.Ordinal))
                    return Json("""{"tipo":0}""");
                if (uri.AbsolutePath.EndsWith("/llave-nueva", StringComparison.Ordinal))
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent));
                // La llave por estrenar de cuando estaba cerrado nunca llegó: no la conoce, y la caja empieza con otra.
                if (uri.AbsolutePath == "/" + RutasDeLaRedCifrada.Equipos)
                    return Json("""{"mensaje":"Esta caja no está dada de alta.","codigo":"caja-sin-alta"}""", HttpStatusCode.Unauthorized);
            }
            return uri.AbsolutePath == "/api/estado" ? Json(Estado) : Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }

        private static Task<HttpResponseMessage> Json(string json, HttpStatusCode estado = HttpStatusCode.OK) =>
            Task.FromResult(new HttpResponseMessage(estado) { Content = new StringContent(json, Encoding.UTF8, "application/json") });
    }
}
