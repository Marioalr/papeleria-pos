using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace PapeleriaPos.Servicio;

/// <summary>
/// El certificado TLS de la red de la tienda (auditoría 2, A6-12; docs/propuestas/sesion-y-tls.md, decisión 1): se hace al arrancar con
/// la llave propia del servicio (<see cref="LlaveDelServicio"/>, <c>pos.llave</c>), firmado por sí mismo, con un nombre neutro y
/// vigente de un día antes a diez años después. No se guarda en ningún archivo: cada arranque hace uno nuevo con la misma llave, y para
/// las cajas es el mismo, porque fijan la llave y no el certificado (<see cref="Interfaz.LlaveFijada"/>). No depende de internet ni de
/// la hora de la PC.
/// <para>
/// En Windows, Schannel no acepta una llave «efímera» (falla el saludo con «No credentials are available in the security package»):
/// la llave se pone en el almacén de llaves de la máquina con un nombre fijo (<see cref="NombreEnWindows"/>), una sola por llave del
/// servicio (se escribe encima en cada arranque y se borra al detenerse), y solo la leen el sistema y los administradores, igual que
/// <c>pos.llave</c>. Si esta cuenta no puede escribir en el de la máquina (no es el servicio ni un administrador), va al de la cuenta.
/// </para>
/// </summary>
public sealed class CertificadoDelServicio : IDisposable
{
    /// <summary>El nombre del certificado: neutro, sin la tienda ni la PC.</summary>
    public const string Nombre = "CN=Papelería POS";

    /// <summary>Lo más que Kestrel espera el saludo de una caja (la primera conexión TLS de un programa en Windows tarda segundos).</summary>
    public static readonly TimeSpan PlazoDeSaludo = TimeSpan.FromSeconds(15);

    private readonly Lazy<(X509Certificate2 Certificado, Action? Borrar)> _hecho;

    public CertificadoDelServicio(Lazy<LlaveDelServicio> llave, TimeProvider reloj) =>
        _hecho = new(() => Crear(llave.Value, reloj.GetUtcNow()));

    /// <summary>El de este arranque; se hace la primera vez que se pide (el primer saludo, o el calentamiento al arrancar).</summary>
    public X509Certificate2 Certificado => _hecho.Value.Certificado;

    /// <summary>El nombre de la llave en el almacén de Windows: uno por llave del servicio, para que nunca se junten copias.</summary>
    public static string NombreEnWindows(LlaveDelServicio llave) =>
        "PapeleriaPos-servicio-" + Convert.ToHexString(SHA256.HashData(Convert.FromBase64String(llave.Publica)), 0, 8);

    /// <summary>Lo hace con esa llave; en Windows, con la llave puesta en su almacén (arriba). <c>Borrar</c> la quita al detenerse.</summary>
    internal static (X509Certificate2 Certificado, Action? Borrar) Crear(LlaveDelServicio llave, DateTimeOffset ahora)
    {
        if (!OperatingSystem.IsWindows())
            return (Firmar(llave.Privada, ahora), null);
        return CrearEnWindows(llave, ahora);
    }

    [SupportedOSPlatform("windows")]
    private static (X509Certificate2 Certificado, Action? Borrar) CrearEnWindows(LlaveDelServicio llave, DateTimeOffset ahora)
    {
        var guardada = EnElAlmacenDeWindows(llave);
        using var privada = new ECDsaCng(guardada);
        var certificado = Firmar(privada, ahora);
        return (certificado, () => BorrarDeWindows(guardada));
    }

    private static X509Certificate2 Firmar(ECDsa privada, DateTimeOffset ahora)
    {
        var pedido = new CertificateRequest(Nombre, privada, HashAlgorithmName.SHA256);
        pedido.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        pedido.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
        pedido.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1")], false));
        return pedido.CreateSelfSigned(ahora.AddDays(-1), ahora.AddYears(10));
    }

    /// <summary>Solo el sistema y los administradores, como la carpeta del servicio (instalar-servicio.ps1).</summary>
    private const string SoloSistemaYAdministradores = "D:P(A;;GA;;;SY)(A;;GA;;;BA)";

    [SupportedOSPlatform("windows")]
    private static CngKey EnElAlmacenDeWindows(LlaveDelServicio llave)
    {
        var nombre = NombreEnWindows(llave);
        try
        {
            var descriptor = new RawSecurityDescriptor(SoloSistemaYAdministradores);
            var binario = new byte[descriptor.BinaryLength];
            descriptor.GetBinaryForm(binario, 0);
            return Guardar(llave, nombre, CngKeyCreationOptions.MachineKey,
                new CngProperty("Security Descr", binario, (CngPropertyOptions)4 /* DACL_SECURITY_INFORMATION */));
        }
        catch (CryptographicException)
        {
            // Esta cuenta no puede escribir en el almacén de la máquina (no es el servicio ni un administrador): en el de la cuenta,
            // que solo lee ella.
            return Guardar(llave, nombre, CngKeyCreationOptions.None, null);
        }
    }

    /// <summary>BCRYPT_ECDSA_PRIVATE_P256_MAGIC («ECS2»): una llave privada ECDSA P-256 en la forma de Windows.</summary>
    private const int MagiaPrivadaP256 = 0x32534345;

    /// <summary>
    /// Pone la llave con su nombre: se crea y, antes de terminarla, se le da su contenido en la forma de Windows (ECCPRIVATEBLOB: la
    /// magia, el largo y X, Y y d) y sus permisos. El almacén no acepta PKCS#8 de esta manera («not supported»).
    /// </summary>
    [SupportedOSPlatform("windows")]
    private static CngKey Guardar(LlaveDelServicio llave, string nombre, CngKeyCreationOptions donde, CngProperty? permisos)
    {
        var valores = llave.Privada.ExportParameters(true);
        var blob = new byte[8 + 3 * 32];
        try
        {
            BitConverter.TryWriteBytes(blob.AsSpan(0, 4), MagiaPrivadaP256);
            BitConverter.TryWriteBytes(blob.AsSpan(4, 4), 32);
            valores.Q.X!.CopyTo(blob, 8);
            valores.Q.Y!.CopyTo(blob, 8 + 32);
            valores.D!.CopyTo(blob, 8 + 64);
            var parametros = new CngKeyCreationParameters
            {
                ExportPolicy = CngExportPolicies.None,
                KeyCreationOptions = donde | CngKeyCreationOptions.OverwriteExistingKey,
                KeyUsage = CngKeyUsages.Signing,
                Provider = CngProvider.MicrosoftSoftwareKeyStorageProvider,
            };
            parametros.Parameters.Add(new CngProperty(CngKeyBlobFormat.EccPrivateBlob.Format, blob, CngPropertyOptions.None));
            if (permisos is { } p)
                parametros.Parameters.Add(p);
            return CngKey.Create(CngAlgorithm.ECDsaP256, nombre, parametros);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(blob);
            CryptographicOperations.ZeroMemory(valores.D);
        }
    }

    [SupportedOSPlatform("windows")]
    private static void BorrarDeWindows(CngKey guardada)
    {
        try
        {
            guardada.Delete();
        }
        catch (CryptographicException)
        {
            // Se escribe encima en el siguiente arranque.
        }
    }

    public void Dispose()
    {
        if (!_hecho.IsValueCreated)
            return;
        var (certificado, borrar) = _hecho.Value;
        certificado.Dispose();
        borrar?.Invoke();
    }
}
