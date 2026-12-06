using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using PapeleriaPos.Datos;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Servicio.Nube;

namespace PapeleriaPos.Pruebas.Servicio.Nube;

/// <summary>
/// Auditoría 2, D8: <c>nube-conectar</c> (una vez, en la caja principal: el código en el celular o, con un cliente «Desktop app», el navegador)
/// y <c>abrir-copia</c> (en cualquier PC, con la hoja del código de recuperación). Ningún secreto va en la línea de órdenes (revisión del #359,
/// C3): el secreto del cliente se teclea sin que se vea (aquí, <see cref="ConectarAsync"/> lo da) o sale del JSON que da Google, y el código de
/// la hoja siempre se pregunta.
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

    private string Cadena => CadenaDe(CarpetaDeLaBase);
    private string CarpetaDeLaBase => Path.Combine(_carpeta, "datos");
    private string Hoja => Path.Combine(_carpeta, "hoja");

    private static string CadenaDe(string carpetaDeLaBase) => $"Data Source={Path.Combine(carpetaDeLaBase, "pos.db")}";

    /// <summary>Lo que se pregunta sin que se vea, en orden.</summary>
    private readonly List<string> _preguntas = [];

    /// <summary>La base de la caja principal, ya migrada, de la sucursal de ejemplo que se diga.</summary>
    private static async Task BaseDeLaSucursalAsync(string carpetaDeLaBase, string clave, string nombre)
    {
        Directory.CreateDirectory(carpetaDeLaBase);
        await using var db = new PosDbContext(BaseDeDatos.Opciones(CadenaDe(carpetaDeLaBase) + ";Pooling=False"));
        await BaseDeDatos.PrepararAsync(db);
        var sucursal = new Sucursal { Clave = clave, Nombre = nombre };
        db.Sucursales.Add(sucursal);
        await IdentidadDeLaInstalacion.FijarAsync(db, sucursal.Id);
        await db.SaveChangesAsync();
    }

    /// <param name="tecleado">Lo que se teclea cuando pregunta el secreto del cliente.</param>
    /// <param name="carpetaDeLaBase">Otra caja principal (vacía: la de la prueba, con la base de «Sucursal de prueba»).</param>
    private async Task<(int Codigo, string Salida, string Errores)> ConectarAsync(string[] args, Action<string>? abrir = null, string? tecleado = "secreto-tv",
        string? carpetaDeLaBase = null)
    {
        if (carpetaDeLaBase is null && !File.Exists(Path.Combine(CarpetaDeLaBase, "pos.db")))
            await BaseDeLaSucursalAsync(CarpetaDeLaBase, "PRU", "Sucursal de prueba");
        var (salida, errores) = (new StringWriter(), new StringWriter());
        var codigo = await VerbosDeLaNube.ConectarAsync(CadenaDe(carpetaDeLaBase ?? CarpetaDeLaBase), args, salida, errores, _guarda, _google.Cliente(),
            abrir ?? (_ => Assert.Fail("No debía abrir el navegador.")), (_, _) => Task.CompletedTask, pregunta =>
            {
                _preguntas.Add(pregunta);
                return tecleado;
            });
        return (codigo, salida.ToString(), errores.ToString());
    }

    [Fact]
    public async Task Con_el_codigo_en_el_celular_queda_conectada_y_sale_la_hoja_del_codigo_de_recuperacion()
    {
        _google.MientrasAutoriza.Enqueue("authorization_pending");
        _google.MientrasAutoriza.Enqueue("slow_down");
        _google.MientrasAutoriza.Enqueue("authorization_pending");

        var (codigo, salida, errores) = await ConectarAsync(["--cliente", "cliente-tv", "--hoja", Hoja]);

        Assert.True(codigo == 0, salida + errores);
        Assert.Contains("no se ve", Assert.Single(_preguntas));
        Assert.DoesNotContain("secreto-tv", salida + errores);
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
        Assert.DoesNotContain("--codigo", hoja);
        // De qué sucursal es y en qué carpeta de Drive están sus copias (revisión del #359, C5).
        Assert.Contains("Sucursal: Sucursal de prueba", hoja);
        Assert.Contains("«Respaldos PapeleriaPos - Sucursal de prueba»", hoja);
        Assert.Equal("Respaldos PapeleriaPos - Sucursal de prueba", _google.Carpeta!.Nombre);
        Assert.Contains("Respaldos PapeleriaPos - Sucursal de prueba", salida);

        // Otra vez (otro permiso, el mismo código): la hoja de antes sigue sirviendo y no sale otra.
        File.Delete(Directory.GetFiles(Hoja).Single());
        (codigo, salida, _) = await ConectarAsync(["--cliente", "cliente-tv", "--hoja", Hoja]);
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

        var (codigo, salida, errores) = await ConectarAsync(["--cliente", "cliente-escritorio", "--hoja", Hoja], tecleado: "secreto-escritorio", abrir: url =>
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
        // El secreto ya no va en la línea de órdenes (revisión del #359, C3): ni con --secreto, ni con --cliente y --json juntos.
        var conSecreto = await ConectarAsync(["--cliente", "c", "--secreto", "s"]);
        Assert.Equal(1, conSecreto.Codigo);
        Assert.Contains("--json", conSecreto.Errores);
        Assert.Equal(1, (await ConectarAsync(["--cliente", "c", "--json", "cliente.json"])).Codigo);
        // Si no se teclea nada (o la entrada no es un teclado), no sigue.
        var sinSecreto = await ConectarAsync(["--cliente", "solo-cliente"], tecleado: null);
        Assert.Equal(1, sinSecreto.Codigo);
        Assert.Contains("Falta el secreto", sinSecreto.Errores);
        Assert.Empty(_google.Pedidos);
        _google.MientrasAutoriza.Enqueue("access_denied");
        var (codigo, _, errores) = await ConectarAsync(["--cliente", "c", "--hoja", Hoja]);
        Assert.Equal(1, codigo);
        Assert.Contains("se dijo que no", errores);
        Assert.False(File.Exists(Path.Combine(CarpetaDeLaBase, ConexionDeLaNube.Archivo)));
        Assert.False(Directory.Exists(Hoja));
    }

    /// <summary>Revisión del #359, C3: con el JSON que da Google al crear el cliente, sin teclear el secreto; y dice que se borre el archivo.</summary>
    [Fact]
    public async Task Con_el_json_que_da_google_no_se_teclea_nada_y_pide_borrarlo()
    {
        var json = Path.Combine(_carpeta, "client_secret_de_prueba.json");
        await File.WriteAllTextAsync(json, """
            {"installed":{"client_id":"cliente-json.apps.googleusercontent.com","project_id":"proyecto-de-prueba","auth_uri":"https://accounts.google.com/o/oauth2/auth",
            "token_uri":"https://oauth2.googleapis.com/token","client_secret":"secreto-json","redirect_uris":["http://localhost"]}}
            """);

        var (codigo, salida, errores) = await ConectarAsync(["--json", json, "--hoja", Hoja], tecleado: null);

        Assert.True(codigo == 0, salida + errores);
        Assert.Empty(_preguntas);
        var conexion = ConexionDeLaNube.Leer(CarpetaDeLaBase, _guarda)!;
        Assert.Equal(("cliente-json.apps.googleusercontent.com", "secreto-json"), (conexion.Cliente, conexion.Secreto));
        Assert.Contains($"Borra {json}", salida);
        Assert.DoesNotContain("secreto-json", salida + errores);

        // Un archivo que no es eso: no sigue, sin preguntarle nada a Google.
        var pedidos = _google.Pedidos.Count;
        await File.WriteAllTextAsync(json, """{"otra":"cosa"}""");
        var mal = await ConectarAsync(["--json", json, "--hoja", Hoja]);
        Assert.Equal(1, mal.Codigo);
        Assert.Contains("no es el JSON de un cliente de Google", mal.Errores);
        Assert.Equal(pedidos, _google.Pedidos.Count);
    }

    /// <summary>
    /// Revisión del #359, N4: sin poder escribir junto a la base (PowerShell sin administrador), no se autoriza para luego fallar al guardar:
    /// lo dice antes de pedirle nada a Google. Aquí no se puede escribir porque en el lugar de la prueba de escritura hay una carpeta.
    /// </summary>
    [Fact]
    public async Task Sin_poder_escribir_junto_a_la_base_no_se_autoriza()
    {
        await BaseDeLaSucursalAsync(CarpetaDeLaBase, "PRU", "Sucursal de prueba");
        Directory.CreateDirectory(Path.Combine(CarpetaDeLaBase, ConexionDeLaNube.Archivo + ".prueba"));

        var (codigo, _, errores) = await ConectarAsync(["--cliente", "c", "--hoja", Hoja]);

        Assert.Equal(1, codigo);
        Assert.Contains("como administrador", errores);
        Assert.Empty(_google.Pedidos);
        Assert.Empty(_preguntas);
        Assert.False(File.Exists(Path.Combine(CarpetaDeLaBase, ConexionDeLaNube.Archivo)));
    }

    /// <summary>Sin la base de la caja principal (o sin saber de qué sucursal es), no se conecta: la carpeta y la hoja llevan la sucursal.</summary>
    [Fact]
    public async Task Sin_la_base_de_la_caja_principal_no_se_conecta()
    {
        var otra = Path.Combine(_carpeta, "sin-base");

        var (codigo, _, errores) = await ConectarAsync(["--cliente", "c", "--hoja", Hoja], carpetaDeLaBase: otra);

        Assert.Equal(1, codigo);
        Assert.Contains("de que sucursal", errores);
        Assert.Empty(_google.Pedidos);
    }

    /// <summary>
    /// Revisión del #359, C5: las dos cajas principales (una por sucursal) se conectan a la misma cuenta y al mismo proyecto de Google; cada una
    /// sube a su carpeta, con el nombre de su sucursal, y cada hoja dice de cuál es.
    /// </summary>
    [Fact]
    public async Task Dos_sucursales_en_la_misma_cuenta_tienen_cada_una_su_carpeta_y_su_hoja()
    {
        var segunda = Path.Combine(_carpeta, "segunda", "datos");
        await BaseDeLaSucursalAsync(segunda, "S2", "Sucursal 2");

        var primera = await ConectarAsync(["--cliente", "cliente-tv", "--hoja", Path.Combine(Hoja, "1")]);
        var otra = await ConectarAsync(["--cliente", "cliente-tv", "--hoja", Path.Combine(Hoja, "2")], carpetaDeLaBase: segunda);

        Assert.True(primera.Codigo == 0 && otra.Codigo == 0, primera.Errores + otra.Errores);
        Assert.Equal(["Respaldos PapeleriaPos - Sucursal 2", "Respaldos PapeleriaPos - Sucursal de prueba"],
            _google.Carpetas.Select(c => c.Nombre).Order(StringComparer.Ordinal));
        var (una, dos) = (ConexionDeLaNube.Leer(CarpetaDeLaBase, _guarda)!, ConexionDeLaNube.Leer(segunda, _guarda)!);
        Assert.NotEqual(una.Carpeta, dos.Carpeta);
        Assert.NotEqual(una.SecretoDelCodigo, dos.SecretoDelCodigo);
        var hojaDos = await File.ReadAllTextAsync(Assert.Single(Directory.GetFiles(Path.Combine(Hoja, "2"))));
        Assert.Contains("Sucursal: Sucursal 2", hojaDos);
        Assert.DoesNotContain("Sucursal de prueba", hojaDos);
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
        Assert.Equal(1, await VerbosDeLaNube.AbrirCopiaAsync([copia], new StringReader(codigo + "\n"), TextWriter.Null, errores));
        Assert.Contains("Ya existe", errores.ToString());

        // El código ya no va en la línea de órdenes (revisión del #359, C3).
        var uso = new StringWriter();
        Assert.Equal(1, await VerbosDeLaNube.AbrirCopiaAsync([copia, "--codigo", codigo], TextReader.Null, TextWriter.Null, uso));
        Assert.StartsWith("Uso:", uso.ToString());
        Assert.DoesNotContain("--codigo", uso.ToString());
    }

    [Fact]
    public async Task Abrir_copia_con_un_codigo_mal_escrito_o_de_otra_hoja_no_deja_nada()
    {
        var (copia, codigo, _) = UnaCopia();
        var salida = Path.Combine(_carpeta, "salida");
        var errores = new StringWriter();

        Assert.Equal(1, await VerbosDeLaNube.AbrirCopiaAsync([copia, "--salida", salida],
            new StringReader(codigo[..^1] + (codigo[^1] == '9' ? '0' : '9') + "\n"), TextWriter.Null, errores));
        Assert.Contains("El grupo 8", errores.ToString());
        Assert.Equal(1, await VerbosDeLaNube.AbrirCopiaAsync([copia, "--salida", salida],
            new StringReader(CodigoDeRecuperacion.Escribir(CodigoDeRecuperacion.Nuevo()) + "\n"), TextWriter.Null, errores));
        Assert.Contains("no es el de esta copia", errores.ToString());
        Assert.Equal(1, await VerbosDeLaNube.AbrirCopiaAsync([Path.Combine(_carpeta, "no-esta.cifrado")], TextReader.Null, TextWriter.Null, errores));
        Assert.Equal(1, await VerbosDeLaNube.AbrirCopiaAsync([], TextReader.Null, TextWriter.Null, errores));
        Assert.True(!Directory.Exists(salida) || Directory.GetFiles(salida).Length == 0);
    }

    /// <summary>
    /// Con el programa del servicio de verdad, como en otra PC: abrir-copia con el código tecleado, y nube-conectar mal llamado. La PC puede ser
    /// la del central (revisión del #359, N3): abrir-copia no arranca nada, tampoco ahí.
    /// </summary>
    [Fact]
    public async Task El_programa_del_servicio_abre_una_copia_tambien_en_el_central_y_sabe_de_nube_conectar()
    {
        var (copia, codigo, original) = UnaCopia();

        var abrir = await ProgramaDelServicio.CorrerAsync(_carpeta, [VerbosDeLaNube.AbrirCopia, copia], entrada: codigo + "\n",
            ademas: [("PapeleriaPos__Modo", "Central")]);
        var conectar = await ProgramaDelServicio.CorrerAsync(_carpeta, [VerbosDeLaNube.Conectar]);

        Assert.True(abrir.Codigo == 0, abrir.Todo);
        Assert.Equal(original, File.ReadAllBytes(Path.Combine(Path.GetDirectoryName(copia)!, "pos-2026-12-04-hora-2100.db")));
        Assert.Equal(1, conectar.Codigo);
        Assert.Contains("--json", conectar.Errores);
        Assert.Contains("--cliente", conectar.Errores);
        Assert.DoesNotContain("--secreto", conectar.Errores);
    }
}
