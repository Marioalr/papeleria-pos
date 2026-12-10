using System.Security.Cryptography;
using PapeleriaPos.Interfaz;

namespace PapeleriaPos.Servicio;

/// <summary>
/// La llave propia del servicio (la red de la tienda en el POS): con ella firma la prueba de quién es (<see cref="Descubrimiento"/>)
/// y las cajas la recuerdan (al darlas de alta, o la primera vez que la comprueban en su dirección de siempre). Así, una copia de la
/// base en otra PC (la caja principal de antes, un respaldo abierto en una laptop) sabe la huella de la llave de cada caja, pero no
/// firma como este servicio: una caja que ya la conoce no se cambia sola a ella.
/// <para>
/// Es una llave ECDSA P-256 que se hace sola la primera vez y se guarda junto a la base, en su propio archivo
/// (<c>pos.llave</c>), fuera de la base y de sus respaldos. En Windows va cifrada para esa PC (DPAPI de la máquina): copiada a otra
/// PC no sirve. En los demás sistemas, el archivo solo lo lee quien corre el servicio. Si no se puede leer (viene de otra PC), se
/// aparta y se hace otra: las cajas que conocían la de antes tienen que darse de alta otra vez (lo dicen en la franja).
/// </para>
/// </summary>
public sealed class LlaveDelServicio : IDisposable
{
    /// <summary>Con qué se cifra en Windows, además de la máquina: solo sirve para esto.</summary>
    private static readonly byte[] Proposito = "PapeleriaPos.Servicio/llave-del-servicio"u8.ToArray();

    private readonly ECDsa _privada;

    private LlaveDelServicio(ECDsa privada, bool nueva = false, string? anterior = null, string? firmaDelCambio = null)
    {
        _privada = privada;
        Publica = Convert.ToBase64String(privada.ExportSubjectPublicKeyInfo());
        Nueva = nueva;
        (Anterior, FirmaDelCambio) = (anterior, firmaDelCambio);
    }

    /// <summary>
    /// Se hizo al arrancar esta vez (no había, o la que había no se pudo leer: una PC nueva). Con una nueva no hay transición a la red
    /// cifrada: las cajas con la llave de antes se dan de alta otra vez de todos modos (auditoría 2, decisión 6).
    /// </summary>
    public bool Nueva { get; }

    /// <summary>La llave pública, en base64 (SubjectPublicKeyInfo): la que recuerdan las cajas.</summary>
    public string Publica { get; }

    /// <summary>
    /// Después de un cambio de llave planeado (<see cref="Cambiar"/>; auditoría 2, 2G, paso 8): la llave pública de antes, y la firma con
    /// ella de la de ahora (<see cref="Descubrimiento.MensajeDelCambioDeLlave"/>). Van en la identidad versión 2: un equipo que todavía
    /// conoce la de antes aprende la nueva sin darse de alta otra vez. Vacías si no hubo cambio.
    /// </summary>
    public string? Anterior { get; }

    /// <inheritdoc cref="Anterior"/>
    public string? FirmaDelCambio { get; }

    /// <summary>Junto a la base: «pos.db» → «pos.llave».</summary>
    public static string Archivo(string rutaDeLaBase) => Path.ChangeExtension(Path.GetFullPath(rutaDeLaBase), ".llave");

    /// <summary>La de antes de un cambio de llave planeado: «pos.llave» → «pos.llave.anterior», cifrada igual.</summary>
    public static string ArchivoAnterior(string archivo) => archivo + ".anterior";

    /// <summary>
    /// El cambio de llave planeado (<c>cambiar-llave</c>, <see cref="CambioDeLaLlave"/>): la de ahora pasa tal cual a
    /// <see cref="ArchivoAnterior"/> (la que hubiera ahí se va: solo se guarda una) y se hace una nueva. El servicio la usa al arrancar otra
    /// vez. Si la de ahora no se puede leer (no hay, o viene de otra PC), no hay nada que cambiar y no se toca nada: CryptographicException,
    /// IOException.
    /// </summary>
    public static void Cambiar(string archivo)
    {
        var guardada = File.ReadAllBytes(archivo);
        // Fuera de Windows lo guardado es la llave misma: se revisa (y se borra de la memoria) una copia, y lo guardado pasa tal cual.
        var pkcs8 = Abrir((byte[])guardada.Clone());
        try
        {
            using var actual = ECDsa.Create();
            actual.ImportPkcs8PrivateKey(pkcs8, out _);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(pkcs8);
        }
        Guardar(ArchivoAnterior(archivo), guardada);
        using var nueva = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        Guardar(archivo, Cerrar(nueva.ExportPkcs8PrivateKey()));
    }

    /// <summary>La firma (SHA-256, IEEE P1363) de ese mensaje, en base64.</summary>
    public string Firmar(byte[] mensaje) =>
        Convert.ToBase64String(_privada.SignData(mensaje, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation));

    /// <summary>La llave privada misma, para firmar el certificado TLS (<see cref="CertificadoDelServicio"/>). No sale del servicio.</summary>
    internal ECDsa Privada => _privada;

    /// <summary>La de ese archivo; si no hay (o no se puede leer: viene de otra PC), una nueva, guardada ahí.</summary>
    /// <param name="noSeLeyo">Lo que se avisa si había una que no se pudo leer (al registro del servicio).</param>
    public static LlaveDelServicio CargarOCrear(string archivo, Action<Exception>? noSeLeyo = null)
    {
        if (File.Exists(archivo))
        {
            try
            {
                var privada = ECDsa.Create();
                privada.ImportPkcs8PrivateKey(Abrir(File.ReadAllBytes(archivo)), out _);
                var publica = Convert.ToBase64String(privada.ExportSubjectPublicKeyInfo());
                var (anterior, firma) = DelCambio(ArchivoAnterior(archivo), publica, noSeLeyo);
                return new LlaveDelServicio(privada, anterior: anterior, firmaDelCambio: firma);
            }
            catch (Exception ex) when (ex is CryptographicException or IOException or UnauthorizedAccessException or ArgumentException)
            {
                noSeLeyo?.Invoke(ex);
                Apartar(archivo);
            }
        }
        // Una nueva sin cambio planeado (se perdió, o se quitó porque pudo filtrarse): la de antes de un cambio anterior no la avala.
        if (File.Exists(ArchivoAnterior(archivo)))
            Apartar(ArchivoAnterior(archivo));
        var nueva = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        Guardar(archivo, Cerrar(nueva.ExportPkcs8PrivateKey()));
        return new LlaveDelServicio(nueva, nueva: true);
    }

    /// <summary>
    /// La llave pública de antes y su firma de la de ahora, si hubo un cambio planeado; vacías si no (o si la de antes no se puede leer:
    /// entonces se avisa y los equipos que solo conocen la de antes se dan de alta otra vez).
    /// </summary>
    private static (string? Anterior, string? Firma) DelCambio(string archivo, string publica, Action<Exception>? noSeLeyo)
    {
        if (!File.Exists(archivo))
            return (null, null);
        try
        {
            using var anterior = ECDsa.Create();
            var pkcs8 = Abrir(File.ReadAllBytes(archivo));
            try
            {
                anterior.ImportPkcs8PrivateKey(pkcs8, out _);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(pkcs8);
            }
            var suya = Convert.ToBase64String(anterior.ExportSubjectPublicKeyInfo());
            if (suya == publica)
                return (null, null);
            var firma = anterior.SignData(Descubrimiento.MensajeDelCambioDeLlave(suya, publica), HashAlgorithmName.SHA256,
                DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
            return (suya, Convert.ToBase64String(firma));
        }
        catch (Exception ex) when (ex is CryptographicException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            noSeLeyo?.Invoke(ex);
            return (null, null);
        }
    }

    private static byte[] Cerrar(byte[] pkcs8) =>
        OperatingSystem.IsWindows() ? ProtectedData.Protect(pkcs8, Proposito, DataProtectionScope.LocalMachine) : pkcs8;

    private static byte[] Abrir(byte[] guardado) =>
        OperatingSystem.IsWindows() ? ProtectedData.Unprotect(guardado, Proposito, DataProtectionScope.LocalMachine) : guardado;

    /// <summary>Primero a un archivo aparte, hasta el disco, y después se cambia de un jalón; fuera de Windows, solo para su dueño.</summary>
    private static void Guardar(string archivo, byte[] datos)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(archivo)!);
        var nuevo = archivo + ".nuevo";
        var opciones = new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write, Share = FileShare.None };
        if (!OperatingSystem.IsWindows())
            opciones.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        using (var flujo = new FileStream(nuevo, opciones))
        {
            flujo.Write(datos);
            flujo.Flush(flushToDisk: true);
        }
        File.Move(nuevo, archivo, overwrite: true);
    }

    /// <summary>La que no se pudo leer se queda aparte (para revisarla), no se borra.</summary>
    private static void Apartar(string archivo)
    {
        try
        {
            File.Move(archivo, $"{archivo}.no-sirve-{DateTime.UtcNow:yyyyMMddHHmmss}", overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Se escribe encima al guardar la nueva.
        }
    }

    public void Dispose() => _privada.Dispose();
}
