using System.Diagnostics;
using System.Globalization;
using System.Net;
using Microsoft.Data.Sqlite;
using PapeleriaPos.Nucleo;

namespace PapeleriaPos.Servicio.Nube;

/// <summary>
/// Lo que se corre a mano para la copia en la nube (auditoría 2, D8), con el mismo programa del servicio y sin arrancarlo:
/// <code>
/// PapeleriaPos.Servicio.exe nube-conectar --cliente &lt;id del cliente&gt; --secreto &lt;secreto del cliente&gt; [--navegador] [--hoja &lt;carpeta&gt;]
/// PapeleriaPos.Servicio.exe abrir-copia &lt;copia .cifrado&gt; [--codigo &lt;código de la hoja&gt;] [--salida &lt;carpeta&gt;]
/// </code>
/// <c>nube-conectar</c> va una vez, como administrador, en la caja principal: autoriza con el código en el celular (o, si el cliente es
/// «Desktop app», con el navegador de esta PC), revisa que la carpeta de Drive se pueda crear y, la primera vez, saca el código de
/// recuperación y su hoja para imprimir. Si se vuelve a conectar, el código es el mismo (las copias de antes se siguen abriendo con la misma
/// hoja). <c>abrir-copia</c> va en cualquier PC con el programa: con el código de la hoja deja la base lista para restaurarla.
/// </summary>
public static class VerbosDeLaNube
{
    public const string Conectar = "nube-conectar";
    public const string AbrirCopia = "abrir-copia";

    private const string UsoConectar =
        $"Uso: PapeleriaPos.Servicio.exe {Conectar} --cliente <id del cliente> --secreto <secreto del cliente> [--navegador] [--hoja <carpeta>]";

    private const string UsoAbrir = $"Uso: PapeleriaPos.Servicio.exe {AbrirCopia} <copia .cifrado> [--codigo <codigo de la hoja>] [--salida <carpeta>]";

    private static Dictionary<string, string?>? Opciones(IReadOnlyList<string> args, string[] conValor, string[] sinValor, out string? suelto)
    {
        suelto = null;
        var opciones = new Dictionary<string, string?>(StringComparer.Ordinal);
        for (var i = 0; i < args.Count; i++)
        {
            if (conValor.Contains(args[i]) && i + 1 < args.Count)
                opciones[args[i]] = args[++i];
            else if (sinValor.Contains(args[i]))
                opciones[args[i]] = null;
            else if (suelto is null && !args[i].StartsWith("--", StringComparison.Ordinal))
                suelto = args[i];
            else
                return null;
        }
        return opciones;
    }

    /// <param name="cadenaConexion">La de la base de esta PC: <c>nube.json</c> va junto a ella.</param>
    public static async Task<int> ConectarAsync(string cadenaConexion, IReadOnlyList<string> args, TextWriter salida, TextWriter errores,
        IGuardaSecretos? guarda = null, ClienteDeGoogle? google = null, Action<string>? abrirNavegador = null,
        Func<TimeSpan, CancellationToken, Task>? esperar = null, CancellationToken ct = default)
    {
        if (Opciones(args, ["--cliente", "--secreto", "--hoja"], ["--navegador"], out var suelto) is not { } opciones || suelto is not null
            || opciones.GetValueOrDefault("--cliente") is not { Length: > 0 } cliente || opciones.GetValueOrDefault("--secreto") is not { Length: > 0 } secreto)
        {
            await errores.WriteLineAsync(UsoConectar);
            return 1;
        }
        guarda ??= OperatingSystem.IsWindows() ? new DpapiDeLaMaquina() : null;
        if (guarda is null)
        {
            await errores.WriteLineAsync("La copia en la nube solo se conecta en Windows (el permiso se guarda con DPAPI).");
            return 1;
        }
        var carpetaDeLaBase = Path.GetDirectoryName(Path.GetFullPath(new SqliteConnectionStringBuilder(cadenaConexion).DataSource))!;
        Directory.CreateDirectory(carpetaDeLaBase);
        ConexionDeLaNube? antes = null;
        try
        {
            antes = ConexionDeLaNube.Leer(carpetaDeLaBase, guarda);
        }
        catch (Exception ex) when (ex is System.Security.Cryptography.CryptographicException or FormatException or InvalidDataException
                                       or System.Text.Json.JsonException)
        {
            await salida.WriteLineAsync($"La conexion de antes ({ConexionDeLaNube.Archivo}) no se pudo leer en esta PC: se hace una nueva, con otro codigo de recuperacion.");
        }
        google ??= ClienteDeGoogle.DeVerdad(TimeSpan.FromMinutes(1));
        esperar ??= (cuanto, token) => Task.Delay(cuanto, token);
        abrirNavegador ??= AbrirEnElNavegador;
        string token;
        try
        {
            token = await AutorizarAsync(google, cliente, secreto, opciones.ContainsKey("--navegador"), salida, abrirNavegador, esperar, ct);
        }
        catch (NubeException ex)
        {
            await errores.WriteLineAsync(ex.Message);
            return 1;
        }
        var nueva = new ConexionDeLaNube(cliente, secreto, token, antes?.SecretoDelCodigo ?? CodigoDeRecuperacion.Nuevo(), DateTime.UtcNow, antes?.Carpeta);
        // Que de una vez se vea si Drive deja (la API de Drive encendida en el proyecto, el permiso bien dado).
        try
        {
            var acceso = await google.TokenDeAccesoAsync(nueva, ct);
            nueva = nueva with { Carpeta = await google.CarpetaAsync(acceso, nueva.Carpeta, ct) };
        }
        catch (Exception ex) when (ex is NubeException or NubeSinPermisoException or NubeSinEspacioException or HttpRequestException)
        {
            await errores.WriteLineAsync($"Se autorizo, pero Drive no dejo crear la carpeta de las copias: {ex.Message} Revisa que la API de Google Drive "
                + "este encendida en el proyecto y vuelve a correr esto.");
            return 1;
        }
        nueva.Guardar(carpetaDeLaBase, guarda);
        (EstadoDeLaNube.Leer(carpetaDeLaBase) with { SinPermiso = false, SinEspacio = false, UltimoError = null }).Guardar(carpetaDeLaBase);
        await salida.WriteLineAsync($"Listo: la copia en la nube quedo conectada. Las copias van a la carpeta «{ClienteDeGoogle.NombreDeLaCarpeta}» de tu Drive, "
            + "una por dia, cifradas. La primera sube en menos de una hora si ya hay un respaldo de un dia cerrado.");
        if (antes is not null)
        {
            await salida.WriteLineAsync("El codigo de recuperacion es el mismo de antes: sirve la hoja que ya tienes.");
            return 0;
        }
        var codigo = CodigoDeRecuperacion.Escribir(nueva.SecretoDelCodigo);
        await salida.WriteLineAsync();
        await salida.WriteLineAsync("CODIGO DE RECUPERACION (sin el, las copias de la nube no se pueden abrir):");
        await salida.WriteLineAsync();
        await salida.WriteLineAsync("    " + codigo);
        await salida.WriteLineAsync();
        var carpetaDeLaHoja = opciones.GetValueOrDefault("--hoja") is { Length: > 0 } dada ? dada : Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        if (string.IsNullOrEmpty(carpetaDeLaHoja))
            carpetaDeLaHoja = Directory.GetCurrentDirectory();
        try
        {
            Directory.CreateDirectory(carpetaDeLaHoja);
            var hoja = Path.Combine(carpetaDeLaHoja, $"hoja-de-recuperacion-{HoraMexico.ALocal(nueva.ConectadaUtc).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}.html");
            await File.WriteAllTextAsync(hoja, Hoja(codigo, HoraMexico.ALocal(nueva.ConectadaUtc)), ct);
            await salida.WriteLineAsync($"La hoja para imprimir quedo en {hoja}. Imprimela dos veces, guardalas fuera de la tienda y borra el archivo de esta PC.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await salida.WriteLineAsync($"No se pudo dejar la hoja en {carpetaDeLaHoja} ({ex.Message}): copia el codigo a mano, dos veces, y guardalo fuera de la tienda.");
        }
        return 0;
    }

    private static async Task<string> AutorizarAsync(ClienteDeGoogle google, string cliente, string secreto, bool conNavegador, TextWriter salida,
        Action<string> abrirNavegador, Func<TimeSpan, CancellationToken, Task> esperar, CancellationToken ct)
    {
        if (!conNavegador)
        {
            try
            {
                var codigo = await google.PedirCodigoAsync(cliente, ct);
                await salida.WriteLineAsync($"En tu celular, entra a {codigo.Direccion} con la cuenta de Google de los respaldos y escribe este codigo:");
                await salida.WriteLineAsync();
                await salida.WriteLineAsync("    " + codigo.CodigoParaEscribir);
                await salida.WriteLineAsync();
                await salida.WriteLineAsync($"Luego dale «Permitir». Esto espera hasta {Math.Round(codigo.Vence.TotalMinutes).ToString(CultureInfo.InvariantCulture)} minutos.");
                return await google.EsperarAutorizacionAsync(cliente, secreto, codigo, esperar, ct);
            }
            catch (ClienteSinAparatosException)
            {
                await salida.WriteLineAsync("Ese cliente es de tipo «Desktop app»: se autoriza una sola vez con el navegador de esta PC.");
            }
        }
        await salida.WriteLineAsync("Se abre el navegador. Entra con la cuenta de Google de los respaldos y dale «Permitir»; al terminar, cierra la sesion "
            + "de Google en ese navegador. Si no se abre, copia esta direccion en el navegador de esta PC:");
        return await google.AutorizarConNavegadorAsync(cliente, secreto, url =>
        {
            salida.WriteLine(url);
            abrirNavegador(url);
        }, TimeSpan.FromMinutes(10), ct);
    }

    private static void AbrirEnElNavegador(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or PlatformNotSupportedException)
        {
            // Se copia a mano: ya se escribió la dirección.
        }
    }

    /// <summary>La hoja del código de recuperación, para imprimir. Sin nada de la tienda: solo el código, la fecha y qué hacer con ella.</summary>
    internal static string Hoja(string codigo, DateTime conectadaLocal) => $$"""
        <!doctype html>
        <html lang="es"><head><meta charset="utf-8"><title>Hoja de recuperación de las copias en la nube</title>
        <style>
          body { font-family: system-ui, sans-serif; max-width: 42em; margin: 2em auto; line-height: 1.45; }
          .codigo { font-family: ui-monospace, Consolas, monospace; font-size: 1.6em; letter-spacing: .06em; border: 2px solid #000; padding: .6em; text-align: center; }
          li { margin-bottom: .4em; }
        </style></head><body>
        <h1>Hoja de recuperación de las copias en la nube</h1>
        <p>Código de recuperación (hecho el {{conectadaLocal.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)}}):</p>
        <p class="codigo">{{WebUtility.HtmlEncode(codigo)}}</p>
        <h2>Para qué sirve</h2>
        <p>Cada día el programa sube a Google Drive una copia de la base, cerrada con este código. Sin esta hoja, esas copias no se pueden abrir:
        si la caja principal se pierde, se descompone o se roba, la hoja es lo único que las abre.</p>
        <h2>Dónde guardarla</h2>
        <ul>
          <li>Imprímela dos veces: una en casa y otra con alguien de confianza. No la dejes en la tienda.</li>
          <li>Borra de la computadora el archivo de esta hoja después de imprimirla.</li>
          <li>Quien tenga esta hoja y entre a la cuenta de Google de los respaldos puede abrir las copias: cuídala como una llave.</li>
        </ul>
        <h2>Cómo se abre una copia</h2>
        <ol>
          <li>En drive.google.com, con la cuenta de los respaldos, abre la carpeta «{{ClienteDeGoogle.NombreDeLaCarpeta}}» y descarga la copia del día que quieras
          (pos-AAAA-MM-DD.db.cifrado).</li>
          <li>En una computadora con el programa instalado, abre PowerShell como administrador y escribe:<br>
          <code>&amp; "C:\Program Files\PapeleriaPos\Servicio\PapeleriaPos.Servicio.exe" {{AbrirCopia}} "&lt;la copia descargada&gt;"</code></li>
          <li>Escribe el código de esta hoja cuando lo pida. Queda la base (pos-….db) junto a la copia.</li>
          <li>Restáurala como cualquier respaldo, en la caja principal y como administrador:<br>
          <code>powershell -ExecutionPolicy Bypass -File "C:\Program Files\PapeleriaPos\Servicio\restaurar.ps1" -Carpeta "&lt;la carpeta donde quedó&gt;"</code></li>
        </ol>
        <p>Una vez al año, abre una copia así para probar que la hoja sirve (y entra a la cuenta de Google, para que no se dé por abandonada).</p>
        </body></html>
        """;

    public static async Task<int> AbrirCopiaAsync(IReadOnlyList<string> args, TextReader entrada, TextWriter salida, TextWriter errores, CancellationToken ct = default)
    {
        if (Opciones(args, ["--codigo", "--salida"], [], out var copia) is not { } opciones || copia is null)
        {
            await errores.WriteLineAsync(UsoAbrir);
            return 1;
        }
        if (!File.Exists(copia))
        {
            await errores.WriteLineAsync($"No esta la copia: {copia}");
            return 1;
        }
        if (CopiaCifrada.NombreDeLaBase(copia) is not { Length: > 0 } nombre)
        {
            await errores.WriteLineAsync($"{Path.GetFileName(copia)} no es una copia de la nube de PapeleriaPos.");
            return 1;
        }
        var texto = opciones.GetValueOrDefault("--codigo");
        if (texto is null)
        {
            await salida.WriteLineAsync("Escribe el codigo de la hoja de recuperacion (8 grupos de 6 cifras) y Enter:");
            texto = await entrada.ReadLineAsync(ct);
        }
        if (!CodigoDeRecuperacion.TryLeer(texto, out var secreto, out var problema))
        {
            await errores.WriteLineAsync(problema);
            return 1;
        }
        var carpeta = Path.GetFullPath(opciones.GetValueOrDefault("--salida") ?? Path.GetDirectoryName(Path.GetFullPath(copia))!);
        var destino = Path.Combine(carpeta, nombre);
        if (File.Exists(destino))
        {
            await errores.WriteLineAsync($"Ya existe {destino}: muevelo o da otra carpeta con --salida.");
            return 1;
        }
        Directory.CreateDirectory(carpeta);
        try
        {
            CopiaCifrada.Descifrar(copia, destino, secreto, ct);
        }
        catch (CopiaCifradaException ex)
        {
            await errores.WriteLineAsync(ex.Message);
            return 1;
        }
        await salida.WriteLineAsync($"Listo: {destino}. Revisada (su SHA-256 cuadra). Para usarla, restaurala como cualquier respaldo, en la caja principal: "
            + $"restaurar.ps1 -Carpeta \"{carpeta}\".");
        return 0;
    }
}
