using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using PapeleriaPos.Servicio;
using Xunit.Abstractions;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>Solo en Windows (el trabajo «windows» del CI).</summary>
public sealed class FactEnWindowsAttribute : FactAttribute
{
    public FactEnWindowsAttribute()
    {
        if (!OperatingSystem.IsWindows())
            Skip = "Solo en Windows.";
    }
}

/// <summary>
/// El certificado TLS en Windows (docs/propuestas/sesion-y-tls.md, decisión 1 y «Las pruebas», en Windows): Schannel no acepta una
/// llave efímera, así que la llave va al almacén de llaves de Windows. Tiene que ser una sola por llave del servicio, aunque arranque
/// muchas veces, y que una cuenta común no la lea, igual que <c>pos.llave</c>. Que el saludo pase con Schannel lo prueban las de
/// <see cref="PuertoCifradoTests"/> en este mismo trabajo.
/// </summary>
public sealed class CertificadoEnWindowsTests(ITestOutputHelper salida)
{
    [FactEnWindows]
    [SupportedOSPlatform("windows")]
    public void Diez_arranques_dejan_una_sola_llave_en_windows_y_ninguna_cuenta_comun_la_lee()
    {
        var carpeta = Path.Combine(Path.GetTempPath(), $"pos-cert-{Guid.NewGuid():N}");
        Directory.CreateDirectory(carpeta);
        try
        {
            using var llave = LlaveDelServicio.CargarOCrear(Path.Combine(carpeta, "pos.llave"));
            var nombre = CertificadoDelServicio.NombreEnWindows(llave);
            var antes = LlavesDeLaMaquina().Count;

            for (var vez = 0; vez < 10; vez++)
            {
                using var certificado = new CertificadoDelServicio(new Lazy<LlaveDelServicio>(llave), TimeProvider.System);
                Assert.True(certificado.Certificado.HasPrivateKey);
                var (archivo, deLaMaquina) = DondeQuedo(nombre);
                salida.WriteLine($"Vuelta {vez + 1}: {(deLaMaquina ? "almacén de la máquina" : "almacén de la cuenta")}.");
                Assert.True(File.Exists(archivo), "La llave no quedó en el almacén de Windows.");
                if (deLaMaquina)
                    NadieComunLaLee(archivo);
                // Mientras corre hay a lo más una más que antes (la suya), en cada vuelta.
                Assert.InRange(LlavesDeLaMaquina().Count, antes, antes + 1);
            }

            // Detenido, no queda ninguna.
            Assert.Equal(antes, LlavesDeLaMaquina().Count);
            Assert.False(Existe(nombre, CngKeyOpenOptions.MachineKey) || Existe(nombre, CngKeyOpenOptions.None));
        }
        finally
        {
            Directory.Delete(carpeta, recursive: true);
        }
    }

    private static string CarpetaDeLaMaquina => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Microsoft", "Crypto", "Keys");

    private static List<string> LlavesDeLaMaquina() =>
        Directory.Exists(CarpetaDeLaMaquina) ? Directory.GetFiles(CarpetaDeLaMaquina).ToList() : [];

    [SupportedOSPlatform("windows")]
    private static bool Existe(string nombre, CngKeyOpenOptions donde) =>
        CngKey.Exists(nombre, CngProvider.MicrosoftSoftwareKeyStorageProvider, donde);

    [SupportedOSPlatform("windows")]
    private static (string Archivo, bool DeLaMaquina) DondeQuedo(string nombre)
    {
        if (Existe(nombre, CngKeyOpenOptions.MachineKey))
        {
            using var llave = CngKey.Open(nombre, CngProvider.MicrosoftSoftwareKeyStorageProvider, CngKeyOpenOptions.MachineKey);
            return (Path.Combine(CarpetaDeLaMaquina, llave.UniqueName!), true);
        }
        using var deLaCuenta = CngKey.Open(nombre, CngProvider.MicrosoftSoftwareKeyStorageProvider, CngKeyOpenOptions.None);
        var carpeta = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Microsoft", "Crypto", "Keys");
        return (Path.Combine(carpeta, deLaCuenta.UniqueName!), false);
    }

    /// <summary>Ni Usuarios, ni Todos, ni Usuarios autenticados: solo el sistema y los administradores.</summary>
    [SupportedOSPlatform("windows")]
    private static void NadieComunLaLee(string archivo)
    {
        var reglas = new FileInfo(archivo).GetAccessControl().GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().ToList();
        var comunes = new[]
        {
            new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null),
            new SecurityIdentifier(WellKnownSidType.WorldSid, null),
            new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null),
        };
        Assert.DoesNotContain(reglas, r => r.AccessControlType == AccessControlType.Allow && comunes.Contains(r.IdentityReference));
        Assert.All(reglas.Where(r => r.AccessControlType == AccessControlType.Allow), r => Assert.Contains(r.IdentityReference, new IdentityReference[]
        {
            new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
            new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
        }));
    }
}
