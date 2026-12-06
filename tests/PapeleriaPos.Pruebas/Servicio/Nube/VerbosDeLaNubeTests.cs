using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using PapeleriaPos.Servicio.Nube;

namespace PapeleriaPos.Pruebas.Servicio.Nube;

/// <summary>
/// Auditoría 2, D8: <c>nube-conectar</c> (una vez, en la caja principal: el código en el celular o, con un cliente «Desktop app», el navegador)
/// y <c>abrir-copia</c> (en cualquier PC, con la hoja del código de recuperación).
/// </summary>
public sealed class VerbosDeLaNubeTests : IDisposable
{
    private readonly string _carpeta = Directory.CreateTempSubdirectory("pos-verbos-nube-").FullName;
    private readonly GoogleDePrueba _google = new();
    private readonly GuardaDePrueba _guarda = new();

    public void Dispose()
    {
        _google.Dispose();
        SqliteConnection.ClearAllPools();
        ArchivosDePrueba.BorrarCarpeta(_carpeta);
    }

    private string Cadena => $"Data Source={Path.Combine(_carpeta, "datos", "pos.db")}";
    private string CarpetaDeLaBase => Path.Combine(_carpeta, "datos");
    private string Hoja => Path.Combine(_carpeta, "hoja");

    private async Task<(int Codigo, string Salida, string Errores)> ConectarAsync(string[] args, Action<string>? abrir = null)
    {
        var (salida, errores) = (new StringWriter(), new StringWriter());
        var codigo = await VerbosDeLaNube.ConectarAsync(Cadena, args, salida, errores, _guarda, _google.Cliente(), abrir ?? (_ => Assert.Fail("No debía abrir el navegador.")),
            (_, _) => Task.CompletedTask);
        return (codigo, salida.ToString(), errores.ToString());
    }

    [Fact]
    public async Task Con_el_codigo_en_el_celular_queda_conectada_y_sale_la_hoja_del_codigo_de_recuperacion()
    {
        _google.MientrasAutoriza.Enqueue("authorization_pending");
        _google.MientrasAutoriza.Enqueue("slow_down");
        _google.MientrasAutoriza.Enqueue("authorization_pending");

        var (codigo, salida, errores) = await ConectarAsync(["--cliente", "cliente-tv", "--secreto", "secreto-tv", "--hoja", Hoja]);

        Assert.True(codigo == 0, salida + errores);
        Assert.Contains("https://www.google.com/device", salida);
        Assert.Contains("ABCD-EFGH", salida);
        var conexion = ConexionDeLaNube.Leer(CarpetaDeLaBase, _guarda)!;
        Assert.Equal(("cliente-tv", "secreto-tv", _google.TokenDeRenovacion, _google.Carpeta!.Id),
            (conexion.Cliente, conexion.Secreto, conexion.TokenDeRenovacion, conexion.Carpeta));
        var recuperacion = CodigoDeRecuperacion.Escribir(conexion.SecretoDelCodigo);
        Assert.Contains(recuperacion, salida);
        var hoja = await File.ReadAllTextAsync(Assert.Single(Directory.GetFiles(Hoja, "hoja-de-recuperacion-*.html")));
        Assert.Contains(recuperacion, hoja);
        Assert.Contains("abrir-copia", hoja);
        Assert.Contains("Respaldos PapeleriaPos", hoja);

        // Otra vez (otro permiso, el mismo código): la hoja de antes sigue sirviendo y no sale otra.
        File.Delete(Directory.GetFiles(Hoja).Single());
        (codigo, salida, _) = await ConectarAsync(["--cliente", "cliente-tv", "--secreto", "secreto-tv", "--hoja", Hoja]);
        Assert.Equal(0, codigo);
        Assert.Contains("sirve la hoja que ya tienes", salida);
        Assert.DoesNotContain(recuperacion, salida);
        Assert.Empty(Directory.GetFiles(Hoja));
        Assert.Equal(conexion.SecretoDelCodigo, ConexionDeLaNube.Leer(CarpetaDeLaBase, _guarda)!.SecretoDelCodigo);
        Assert.Single(_google.Archivos.Values, a => a.EsCarpeta);
    }

    /// <summary>
    /// El proyecto «Personal» de Google crea en un paso un cliente «Desktop app»: Google dice que no es para aparatos y se autoriza con el
    /// navegador de esta PC (127.0.0.1, con PKCE y el «state» de esta vez). Aquí el navegador es la prueba: va a la dirección de regreso.
    /// </summary>
    [Fact]
    public async Task Con_un_cliente_de_escritorio_se_autoriza_con_el_navegador_de_esta_pc()
    {
        _google.ErrorDelCodigo = "invalid_client";
        string? abierta = null;
        Task? navegacion = null;
        using var navegador = new HttpClient();

        var (codigo, salida, errores) = await ConectarAsync(["--cliente", "cliente-escritorio", "--secreto", "secreto-escritorio", "--hoja", Hoja], url =>
        {
            abierta = url;
            var consulta = System.Web.HttpUtility.ParseQueryString(new Uri(url).Query);
            Assert.Equal(ClienteDeGoogle.Alcance, consulta["scope"]);
            Assert.Equal("S256", consulta["code_challenge_method"]);
            // El navegador va aparte: primero algo que no es (el ícono), luego Google regresa con el código.
            navegacion = Task.Run(async () =>
            {
                await navegador.GetStringAsync(consulta["redirect_uri"] + "favicon.ico");
                var regreso = await navegador.GetStringAsync($"{consulta["redirect_uri"]}?state={Uri.EscapeDataString(consulta["state"]!)}&code=codigo-del-navegador");
                Assert.Contains("Listo", regreso);
            });
        });

        await navegacion!.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.True(codigo == 0, salida + errores);
        Assert.Contains("Desktop app", salida);
        Assert.StartsWith(GoogleDePrueba.Autorizar.ToString(), abierta);
        var cambio = _google.CambioDelCodigo!;
        Assert.Equal("codigo-del-navegador", cambio["code"]);
        var reto = System.Web.HttpUtility.ParseQueryString(new Uri(abierta!).Query)["code_challenge"];
        Assert.Equal(reto, Convert.ToBase64String(SHA256.HashData(Encoding.ASCII.GetBytes(cambio["code_verifier"]))).TrimEnd('=').Replace('+', '-').Replace('/', '_'));
        Assert.StartsWith("http://127.0.0.1:", cambio["redirect_uri"]);
        Assert.Equal(_google.TokenDeRenovacion, ConexionDeLaNube.Leer(CarpetaDeLaBase, _guarda)!.TokenDeRenovacion);
    }

    [Fact]
    public async Task Mal_llamado_o_si_dicen_que_no_no_se_conecta_y_sale_con_1()
    {
        Assert.Equal(1, (await ConectarAsync([])).Codigo);
        Assert.Equal(1, (await ConectarAsync(["--cliente", "solo-cliente"])).Codigo);
        _google.MientrasAutoriza.Enqueue("access_denied");
        var (codigo, _, errores) = await ConectarAsync(["--cliente", "c", "--secreto", "s", "--hoja", Hoja]);
        Assert.Equal(1, codigo);
        Assert.Contains("se dijo que no", errores);
        Assert.False(File.Exists(Path.Combine(CarpetaDeLaBase, ConexionDeLaNube.Archivo)));
        Assert.False(Directory.Exists(Hoja));
    }

    private (string Copia, string Codigo, byte[] Original) UnaCopia()
    {
        var original = Path.Combine(_carpeta, "pos-2026-12-04-hora-2100.db");
        File.WriteAllBytes(original, RandomNumberGenerator.GetBytes(300_000));
        var secreto = CodigoDeRecuperacion.Nuevo();
        var copia = Path.Combine(_carpeta, "bajada", "pos-2026-12-04.db.cifrado");
        Directory.CreateDirectory(Path.GetDirectoryName(copia)!);
        CopiaCifrada.Cifrar(original, copia, secreto);
        var bytes = File.ReadAllBytes(original);
        File.Delete(original);
        return (copia, CodigoDeRecuperacion.Escribir(secreto), bytes);
    }

    [Fact]
    public async Task Abrir_copia_pide_el_codigo_y_deja_la_base_con_su_nombre_junto_a_la_copia()
    {
        var (copia, codigo, original) = UnaCopia();
        var (salida, errores) = (new StringWriter(), new StringWriter());

        var resultado = await VerbosDeLaNube.AbrirCopiaAsync([copia], new StringReader(codigo.Replace('-', ' ') + "\n"), salida, errores);

        Assert.True(resultado == 0, salida + "\n" + errores);
        Assert.Contains("Escribe el codigo", salida.ToString());
        Assert.Equal(original, File.ReadAllBytes(Path.Combine(Path.GetDirectoryName(copia)!, "pos-2026-12-04-hora-2100.db")));
        Assert.Contains("restaurar.ps1 -Carpeta", salida.ToString());

        // Ya está: no la pisa.
        Assert.Equal(1, await VerbosDeLaNube.AbrirCopiaAsync([copia, "--codigo", codigo], TextReader.Null, TextWriter.Null, errores));
        Assert.Contains("Ya existe", errores.ToString());
    }

    [Fact]
    public async Task Abrir_copia_con_un_codigo_mal_escrito_o_de_otra_hoja_no_deja_nada()
    {
        var (copia, codigo, _) = UnaCopia();
        var salida = Path.Combine(_carpeta, "salida");
        var errores = new StringWriter();

        Assert.Equal(1, await VerbosDeLaNube.AbrirCopiaAsync([copia, "--codigo", codigo[..^1] + (codigo[^1] == '9' ? '0' : '9'), "--salida", salida],
            TextReader.Null, TextWriter.Null, errores));
        Assert.Contains("El grupo 8", errores.ToString());
        Assert.Equal(1, await VerbosDeLaNube.AbrirCopiaAsync([copia, "--codigo", CodigoDeRecuperacion.Escribir(CodigoDeRecuperacion.Nuevo()), "--salida", salida],
            TextReader.Null, TextWriter.Null, errores));
        Assert.Contains("no es el de esta copia", errores.ToString());
        Assert.Equal(1, await VerbosDeLaNube.AbrirCopiaAsync([Path.Combine(_carpeta, "no-esta.cifrado")], TextReader.Null, TextWriter.Null, errores));
        Assert.Equal(1, await VerbosDeLaNube.AbrirCopiaAsync([], TextReader.Null, TextWriter.Null, errores));
        Assert.True(!Directory.Exists(salida) || Directory.GetFiles(salida).Length == 0);
    }

    /// <summary>Con el programa del servicio de verdad, como en otra PC: abrir-copia con el código, y nube-conectar mal llamado.</summary>
    [Fact]
    public async Task El_programa_del_servicio_abre_una_copia_y_sabe_de_nube_conectar()
    {
        var (copia, codigo, original) = UnaCopia();

        var abrir = await ProgramaDelServicio.CorrerAsync(_carpeta, [VerbosDeLaNube.AbrirCopia, copia, "--codigo", codigo]);
        var conectar = await ProgramaDelServicio.CorrerAsync(_carpeta, [VerbosDeLaNube.Conectar]);

        Assert.True(abrir.Codigo == 0, abrir.Todo);
        Assert.Equal(original, File.ReadAllBytes(Path.Combine(Path.GetDirectoryName(copia)!, "pos-2026-12-04-hora-2100.db")));
        Assert.Equal(1, conectar.Codigo);
        Assert.Contains("--cliente", conectar.Errores);
    }
}
