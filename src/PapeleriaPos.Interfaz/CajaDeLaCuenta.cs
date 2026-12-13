using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace PapeleriaPos.Interfaz;

/// <summary>Cómo cifra la caja su llave con Windows: para toda la PC (DPAPI de la máquina, como antes) o solo para la cuenta que la usa.</summary>
public interface IProteccionDeLaCaja
{
    byte[] Proteger(byte[] datos, bool deLaCuenta);

    /// <summary>Vacío si no se puede abrir: viene de otra PC, de otra cuenta, o Windows se reinstaló.</summary>
    byte[]? Abrir(byte[] cifrado, bool deLaCuenta);
}

/// <summary>
/// De quién es la caja en Windows (auditoría 2, A6-13; docs/propuestas/sesion-y-tls.md, «De quién es la caja en Windows», y la respuesta 2 del
/// dueño, 2026-12-04: ligarla a su cuenta). Antes, la llave de la caja (cifrada para toda la PC) y su copia estaban en la carpeta común
/// (C:\ProgramData\PapeleriaPos\Caja), que cualquier cuenta de la PC lee y cambia. Ahora:
/// <list type="bullet">
/// <item>Lo del alta y de la confianza (<see cref="DeLaCuenta"/>) y la copia (<see cref="BaseLocal"/>) van en el perfil de la cuenta que la
/// usa (%LOCALAPPDATA%\PapeleriaPos\Caja), con la llave cifrada solo para esa cuenta. Otra cuenta de la PC no la lee: si abre la caja, la
/// caja pide su alta.</item>
/// <item>La primera cuenta que NO es administradora y abre la caja después de actualizar se la queda: pasa el alta y la copia de la carpeta
/// común a su perfil y las quita de ahí. El instalador corre como administrador y no la pasa; una cuenta administradora sigue como antes
/// (con la carpeta común) y la franja dice que se abra desde la cuenta de la venta para terminar.</item>
/// <item>En la carpeta común se queda lo que pone el instalador (la impresora, las colas, el lector, la red, la dirección para la primera
/// vez) y la marca <see cref="EnUnaCuenta"/>.</item>
/// <item>Lo que cambia el instalador al terminar una mudanza (la dirección y la llave del servicio de la PC nueva, nunca la llave de la
/// caja) lo deja en <see cref="ArchivoDelCambio"/>, en una carpeta que solo escribe un administrador; la caja lo toma una vez, la próxima
/// vez que la abra su cuenta.</item>
/// </list>
/// Lo de Windows (DPAPI, si la cuenta es administradora, de quién es el archivo del cambio) lo pone quien la usa (<c>CuentaDeWindows</c>);
/// aquí solo los archivos, para probarlo en cualquier PC.
/// </summary>
/// <param name="comun">La carpeta común de la caja (C:\ProgramData\PapeleriaPos\Caja).</param>
/// <param name="deLaCuenta">La de la cuenta (%LOCALAPPDATA%\PapeleriaPos\Caja).</param>
/// <param name="delInstalador">Donde el instalador deja <see cref="ArchivoDelCambio"/> (C:\ProgramData\PapeleriaPos\Instalador).</param>
/// <param name="soloLoEscribeUnAdministrador">Si ese archivo es de un administrador y ninguna otra cuenta lo puede cambiar.</param>
/// <param name="porOmision">Sin caja.json en la común (nunca se instaló con el instalador): el caja.json que trae el programa.</param>
public sealed class CajaDeLaCuenta(string comun, string deLaCuenta, string delInstalador, IProteccionDeLaCaja proteccion, bool administradora,
    Func<string, bool> soloLoEscribeUnAdministrador, Action<string>? anotar = null, string? porOmision = null)
{
    public const string Archivo = "caja.json";

    public const string BaseLocal = "caja-local.db";

    /// <summary>Lo que deja el instalador al terminar una mudanza, para la caja de una cuenta.</summary>
    public const string ArchivoDelCambio = "cambio-de-la-caja.json";

    /// <summary>La marca en el caja.json común: el alta ya está en el perfil de una cuenta (el instalador ya no la puede leer).</summary>
    public const string EnUnaCuenta = "EnUnaCuenta";

    /// <summary>En el caja.json de la cuenta: el último <see cref="ArchivoDelCambio"/> que ya se tomó.</summary>
    public const string CambioTomado = "CambioTomado";

    /// <summary>Lo del alta y de la confianza: en la cuenta. «Servicio» también se queda en la común, como la dirección para la primera vez.</summary>
    public static readonly IReadOnlyList<string> DeLaCuenta =
    [
        "Servicio", "CajaId", "LlaveProtegida", "LlavePorEstrenarProtegida", "LlaveDelServicio", "DireccionDeConfianza", "PuertoCifrado", "LlaveNueva",
        "YaHabloTls", "ComoCelular", CambioTomado,
    ];

    /// <summary>Las llaves cifradas: con la de la máquina en la común, con la de la cuenta en la cuenta.</summary>
    private static readonly string[] Cifradas = ["LlaveProtegida", "LlavePorEstrenarProtegida"];

    /// <summary>La copia y lo que va con ella (su diario, y la marca de «se cerró a la mitad», que pide revisarla al abrir).</summary>
    private static readonly string[] DeLaCopia = ["", "-wal", "-shm", ".en-uso"];

    /// <summary>Lo que dice la franja en una cuenta administradora con la caja todavía en la carpeta común.</summary>
    public const string AbrelaDesdeLaVenta =
        "Esta caja todavía es de todas las cuentas de esta PC: ábrela una vez desde la cuenta de Windows de la venta para terminar de actualizarla.";

    /// <summary>
    /// Lo que dice la franja si la caja de esta PC ya es de otra cuenta de Windows y esta no tiene la suya: desde aquí se daría de alta como
    /// otra caja.
    /// </summary>
    public const string EsDeOtraCuenta =
        "La caja de esta PC ya es de otra cuenta de Windows: ábrela desde esa cuenta. Si la das de alta desde esta, queda como otra caja.";

    private static readonly JsonSerializerOptions Escritura = new() { WriteIndented = true };

    /// <summary>Dónde quedó la caja al abrirla.</summary>
    public enum Donde
    {
        /// <summary>En la carpeta común, como antes: una cuenta administradora.</summary>
        Comun,

        /// <summary>En el perfil de esta cuenta.</summary>
        Cuenta,
    }

    /// <summary>Lo que se leyó: la configuración completa (lo común y, encima, lo de la cuenta), dónde vive y dónde está su copia.</summary>
    /// <param name="Aviso">Lo que dice la franja (<see cref="AbrelaDesdeLaVenta"/> o <see cref="EsDeOtraCuenta"/>); vacío si nada.</param>
    public sealed record Leida(JsonObject Configuracion, Donde Donde, string BaseLocal, string? Aviso);

    private string RutaComun => Path.Combine(comun, Archivo);

    private string RutaDeLaCuenta => Path.Combine(deLaCuenta, Archivo);

    private string RutaDelCambio => Path.Combine(delInstalador, ArchivoDelCambio);

    /// <summary>
    /// Abre la caja de esta cuenta: si es la primera cuenta común que la abre, se la pasa a su perfil; y si el instalador dejó un cambio
    /// nuevo, lo toma. Lo que no se pueda pasar (la copia abierta en otra sesión de Windows) se queda como estaba y se intenta la próxima vez.
    /// </summary>
    public Leida Leer()
    {
        var enLaComun = LeerJson(RutaComun) ?? (porOmision is null ? null : LeerJson(porOmision)) ?? [];
        var deOtraCuenta = !TieneAlta(enLaComun) && enLaComun[EnUnaCuenta] is JsonValue marca && marca.GetValueKind() == JsonValueKind.True;
        if (administradora)
            return new Leida(enLaComun, Donde.Comun, Path.Combine(comun, BaseLocal),
                TieneAlta(enLaComun) ? AbrelaDesdeLaVenta : deOtraCuenta ? EsDeOtraCuenta : null);
        var propia = LeerJson(RutaDeLaCuenta);
        var aviso = propia is null && deOtraCuenta ? EsDeOtraCuenta : null;
        if (propia is null && TieneAlta(enLaComun))
        {
            propia = Pasar(enLaComun);
            if (propia is null)
                return new Leida(enLaComun, Donde.Comun, Path.Combine(comun, BaseLocal), null);
        }
        else if (propia is not null && TieneAlta(enLaComun))
            // Ya es de esta cuenta y en la común quedó un alta (no se alcanzó a quitar, o la dio otra vez una cuenta administradora): esa
            // llave la leería cualquier cuenta de la PC, y la caja es de esta.
            QuitarElAltaDeLaComun(enLaComun);
        propia ??= [];
        TomarElCambio(propia);
        return new Leida(Juntar(enLaComun, propia), Donde.Cuenta, Path.Combine(deLaCuenta, BaseLocal), aviso);
    }

    /// <summary>
    /// Guarda lo de la cuenta (solo <see cref="DeLaCuenta"/>), de un jalón: si se va la luz a la mitad, no queda a medias. El último cambio
    /// del instalador que ya se tomó se queda aunque <paramref name="configuracion"/> no lo traiga; y un alta nueva (la cuenta no tenía)
    /// se dio con la PC a la que ya le habla, así que el cambio que haya dejado el instalador antes ya no es para ella: queda como tomado.
    /// </summary>
    public void GuardarEnLaCuenta(JsonObject configuracion)
    {
        var propia = new JsonObject();
        foreach (var clave in DeLaCuenta)
            if (configuracion.TryGetPropertyValue(clave, out var valor))
                propia[clave] = valor?.DeepClone();
        if (!propia.ContainsKey(CambioTomado))
        {
            var guardada = LeerJson(RutaDeLaCuenta);
            if (guardada?["CajaId"] is not JsonValue && propia["CajaId"] is JsonValue && LeerElCambio() is { } cambio)
                propia[CambioTomado] = cambio.Id;
            else if (guardada?[CambioTomado] is JsonValue tomado)
                propia[CambioTomado] = tomado.DeepClone();
        }
        Directory.CreateDirectory(deLaCuenta);
        EscribirDeUnJalon(RutaDeLaCuenta, propia);
    }

    /// <summary>La común sin lo de la cuenta (salvo «Servicio», la dirección para la primera vez), y encima lo de la cuenta.</summary>
    private static JsonObject Juntar(JsonObject enLaComun, JsonObject propia)
    {
        var junta = (JsonObject)enLaComun.DeepClone();
        foreach (var clave in DeLaCuenta.Where(c => c != "Servicio").Append(EnUnaCuenta))
            junta.Remove(clave);
        foreach (var (clave, valor) in propia)
            junta[clave] = valor?.DeepClone();
        return junta;
    }

    private static bool TieneAlta(JsonObject configuracion) =>
        configuracion["CajaId"] is JsonValue && configuracion["LlaveProtegida"] is JsonValue;

    /// <summary>
    /// Pasa el alta y la copia de la carpeta común al perfil de esta cuenta: la llave, cifrada otra vez solo para ella. Primero se escribe la
    /// de la cuenta y se mueve la copia; solo después se quita de la común. Vacío si no se pudo (y la común queda como estaba).
    /// </summary>
    private JsonObject? Pasar(JsonObject enLaComun)
    {
        var propia = new JsonObject();
        foreach (var clave in DeLaCuenta)
            if (enLaComun.TryGetPropertyValue(clave, out var valor))
                propia[clave] = valor?.DeepClone();
        foreach (var clave in Cifradas)
        {
            if (propia[clave] is not JsonValue cifrada || cifrada.GetValueKind() != JsonValueKind.String)
                continue;
            byte[]? abierta = null;
            try
            {
                abierta = proteccion.Abrir(Convert.FromBase64String(cifrada.GetValue<string>()), deLaCuenta: false);
                // Una llave que ya no se abre (el archivo vino de otra PC) tampoco se abriría en la cuenta: se queda vacía, y la caja pide su alta.
                propia[clave] = abierta is null ? null : Convert.ToBase64String(proteccion.Proteger(abierta, deLaCuenta: true));
            }
            catch (FormatException)
            {
                propia[clave] = null;
            }
            finally
            {
                if (abierta is not null)
                    Array.Clear(abierta);
            }
        }
        // Lo que el instalador ya escribió en la común antes de pasarla no se vuelve a tomar.
        if (LeerElCambio() is { } cambio)
            propia[CambioTomado] = cambio.Id;
        var copia = Path.Combine(comun, BaseLocal);
        var nueva = Path.Combine(deLaCuenta, BaseLocal);
        var movidas = new List<(string De, string A)>();
        try
        {
            Directory.CreateDirectory(deLaCuenta);
            foreach (var final in DeLaCopia)
            {
                if (!File.Exists(copia + final))
                    continue;
                File.Move(copia + final, nueva + final, overwrite: true);
                movidas.Add((copia + final, nueva + final));
            }
            EscribirDeUnJalon(RutaDeLaCuenta, propia);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // La copia abierta en otra sesión de Windows (la otra cuenta tiene la caja abierta): se regresa lo movido y se intenta la próxima vez.
            foreach (var (de, a) in movidas)
                try
                {
                    File.Move(a, de, overwrite: true);
                }
                catch (Exception ex2) when (ex2 is IOException or UnauthorizedAccessException)
                {
                    anotar?.Invoke($"No se pudo regresar {Path.GetFileName(a)} a la carpeta común: {ex2.Message}");
                }
            try
            {
                if (File.Exists(RutaDeLaCuenta))
                    File.Delete(RutaDeLaCuenta);
            }
            catch (Exception ex2) when (ex2 is IOException or UnauthorizedAccessException)
            {
                anotar?.Invoke($"No se pudo quitar el {Archivo} a medias de esta cuenta: {ex2.Message}");
            }
            anotar?.Invoke($"La caja no se pudo pasar a esta cuenta de Windows (se intenta la próxima vez): {ex.Message}");
            return null;
        }
        anotar?.Invoke("La caja pasó a esta cuenta de Windows: su llave y su copia ya solo las lee esta cuenta (auditoría 2, A6-13).");
        QuitarElAltaDeLaComun(enLaComun);
        return propia;
    }

    /// <summary>
    /// De la común se quita el alta y queda la marca <see cref="EnUnaCuenta"/>, para que el instalador sepa que ya no la puede leer. Si no se
    /// puede escribir ahora, se intenta la próxima vez que se abra la caja.
    /// </summary>
    private void QuitarElAltaDeLaComun(JsonObject enLaComun)
    {
        var sinAlta = (JsonObject)enLaComun.DeepClone();
        foreach (var clave in DeLaCuenta.Where(c => c != "Servicio"))
            sinAlta.Remove(clave);
        sinAlta[EnUnaCuenta] = true;
        try
        {
            Directory.CreateDirectory(comun);
            EscribirDeUnJalon(RutaComun, sinAlta);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            anotar?.Invoke($"No se pudo quitar el alta de la carpeta común (se intenta la próxima vez): {ex.Message}");
        }
    }

    /// <summary>
    /// Lo que dejó el instalador al terminar una mudanza, si es nuevo, lo escribió un administrador y esta cuenta tiene alta: la dirección de
    /// la PC nueva (también la de confianza), su llave del servicio, y si la PC nueva ya no reconoce esta caja, el alta se quita.
    /// </summary>
    private void TomarElCambio(JsonObject propia)
    {
        if (propia["CajaId"] is not JsonValue || LeerElCambio() is not { } cambio || (propia[CambioTomado] as JsonValue)?.ToString() == cambio.Id)
            return;
        if (!soloLoEscribeUnAdministrador(RutaDelCambio))
        {
            anotar?.Invoke($"No se tomó {ArchivoDelCambio}: no es de un administrador, o otra cuenta lo puede cambiar.");
            return;
        }
        propia["Servicio"] = cambio.Servicio;
        propia["DireccionDeConfianza"] = cambio.Servicio;
        propia["LlaveDelServicio"] = cambio.LlaveDelServicio;
        if (cambio.AltaOtraVez)
            foreach (var delAlta in new[] { "CajaId", "LlaveProtegida", "LlavePorEstrenarProtegida" })
                propia[delAlta] = null;
        propia[CambioTomado] = cambio.Id;
        GuardarEnLaCuenta(propia);
        anotar?.Invoke($"La caja tomó el cambio del instalador: ahora le habla a {cambio.Servicio}{(cambio.AltaOtraVez ? ", y pide su alta otra vez" : "")}.");
    }

    private CambioDeLaCaja? LeerElCambio()
    {
        try
        {
            return File.Exists(RutaDelCambio) ? JsonSerializer.Deserialize<CambioDeLaCaja>(File.ReadAllText(RutaDelCambio)) is { Id.Length: > 0, Servicio.Length: > 0 } leido ? leido : null : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            anotar?.Invoke($"No se pudo leer {ArchivoDelCambio}: {ex.Message}");
            return null;
        }
    }

    private static readonly JsonNodeOptions OpcionesJson = new() { PropertyNameCaseInsensitive = true };

    private static JsonObject? LeerJson(string ruta)
    {
        if (!File.Exists(ruta))
            return null;
        using var doc = JsonDocument.Parse(File.ReadAllText(ruta), new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        return doc.RootElement.ValueKind == JsonValueKind.Object ? (JsonObject?)Desde(doc.RootElement) : null;
    }

    // Con llaves repetidas (aunque cambien las mayúsculas), gana la de abajo, como JsonSerializer.Deserialize (#397):
    // JsonNode.Parse directo en un JsonObject truena al armar el diccionario.
    private static JsonNode? Desde(JsonElement elemento) => elemento.ValueKind switch
    {
        JsonValueKind.Object => ObjetoDesde(elemento),
        JsonValueKind.Array => new JsonArray([.. elemento.EnumerateArray().Select(Desde)]),
        JsonValueKind.Null or JsonValueKind.Undefined => null,
        _ => JsonNode.Parse(elemento.GetRawText()),
    };

    private static JsonObject ObjetoDesde(JsonElement elemento)
    {
        var objeto = new JsonObject(OpcionesJson);
        foreach (var propiedad in elemento.EnumerateObject())
            objeto[propiedad.Name] = Desde(propiedad.Value);
        return objeto;
    }

    private static void EscribirDeUnJalon(string ruta, JsonObject contenido)
    {
        var nuevo = ruta + ".nuevo";
        using (var archivo = new FileStream(nuevo, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            archivo.Write(Encoding.UTF8.GetBytes(contenido.ToJsonString(Escritura)));
            archivo.Flush(flushToDisk: true);
        }
        File.Move(nuevo, ruta, overwrite: true);
    }
}

/// <summary>
/// Lo que deja el instalador al terminar una mudanza para la caja de una cuenta (<see cref="CajaDeLaCuenta.ArchivoDelCambio"/>): lo escribe
/// PapeleriaPos.Instalacion con la misma forma.
/// </summary>
/// <param name="Id">Uno nuevo cada vez: la caja toma cada cambio una sola vez.</param>
/// <param name="Servicio">La dirección de la PC que ya tiene la base («http://192.168.1.10:5080/»).</param>
/// <param name="LlaveDelServicio">La llave pública del servicio de esa PC; vacía, la caja la aprende al abrirla.</param>
/// <param name="AltaOtraVez">Esa PC ya no reconoce la llave de esta caja: se quita el alta para que la pida.</param>
public sealed record CambioDeLaCaja(string Id, string Servicio, string? LlaveDelServicio, bool AltaOtraVez);
