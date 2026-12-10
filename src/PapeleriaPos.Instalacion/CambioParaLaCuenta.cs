using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json.Nodes;

namespace PapeleriaPos.Instalacion;

/// <summary>
/// Al terminar una mudanza en una PC cuya caja ya es de una cuenta de Windows (auditoría 2, A6-13; CajaDeLaCuenta, en
/// src/PapeleriaPos.Interfaz): su alta, su llave del servicio y su dirección de confianza están en el perfil de esa cuenta, que el
/// instalador no lee. Lo que cambia (la dirección de la PC nueva, la llave del servicio que presentó y, si ya no reconoce a esta caja,
/// que la pida otra vez) lo deja en <c>C:\ProgramData\PapeleriaPos\Instalador\cambio-de-la-caja.json</c>, con la misma forma que lee la
/// caja (CambioDeLaCaja), y la caja lo toma una vez, la próxima vez que la abra su cuenta. Nunca lleva la llave de la caja.
/// <para>
/// La carpeta y el archivo quedan solo para escribirlos un administrador (y el sistema); las demás cuentas solo los leen. La caja no toma
/// un cambio que otra cuenta pudo escribir: le diría a qué PC hablarle y en qué llave confiar.
/// </para>
/// </summary>
public static class CambioParaLaCuenta
{
    /// <summary>Como lo busca la caja (CajaDeLaCuenta.ArchivoDelCambio).</summary>
    public const string Archivo = "cambio-de-la-caja.json";

    /// <summary>C:\ProgramData\PapeleriaPos\Instalador (CuentaDeWindows.CarpetaDelInstalador, en la caja).</summary>
    public static string Carpeta(string datos) => Path.Combine(datos, "Instalador");

    public static string Ruta(string datos) => Path.Combine(Carpeta(datos), Archivo);

    /// <summary>Lo que se escribe: uno nuevo cada vez (<paramref name="id"/>), para que la caja lo tome una sola vez.</summary>
    public static byte[] Contenido(ConversionDeLaCaja conversion, Guid id)
    {
        var cambio = new JsonObject
        {
            ["Id"] = id.ToString("D"),
            ["Servicio"] = conversion.Direccion.ToString(),
            ["LlaveDelServicio"] = conversion.LlaveDelServicio,
            ["AltaOtraVez"] = conversion.AltaOtraVez,
        };
        return Encoding.UTF8.GetBytes(Json.Escribir(cambio).Replace("\n", Environment.NewLine) + Environment.NewLine);
    }

    /// <summary>Lo que se dice en «cambios»: no lleva la llave del servicio, solo a dónde.</summary>
    public static string Cambio(ConversionDeLaCaja conversion) =>
        $"{Archivo}: la caja de la cuenta de Windows que la usa le habla a {conversion.Direccion} al abrirla"
        + (conversion.AltaOtraVez ? " y pide su alta otra vez" : "");

    /// <summary>
    /// Lo escribe (de un jalón, nunca a través de un enlace) y, en Windows, deja la carpeta y el archivo solo para los administradores. Lo
    /// corre el ayudante como administrador.
    /// </summary>
    public static void Escribir(string datos, ConversionDeLaCaja conversion)
    {
        var ruta = Path.GetFullPath(Ruta(datos));
        var carpeta = Path.GetDirectoryName(ruta)!;
        Archivos.SinEnlaces(ruta);
        Directory.CreateDirectory(carpeta);
        if (OperatingSystem.IsWindows())
            SoloAdministradores(new DirectoryInfo(carpeta));
        Archivos.Guardar(ruta, antes: null, Contenido(conversion, Guid.NewGuid()));
        if (OperatingSystem.IsWindows())
            SoloAdministradores(new FileInfo(ruta));
    }

    /// <summary>
    /// Dueño: Administradores. Sin heredar nada de arriba (C:\ProgramData deja crear archivos a cualquier cuenta): el sistema y los
    /// administradores lo pueden todo, las demás cuentas (Usuarios) solo leen.
    /// </summary>
    [SupportedOSPlatform("windows")]
    private static void SoloAdministradores(FileSystemInfo cual)
    {
        var administradores = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
        var sistema = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
        var usuarios = new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null);
        if (cual is DirectoryInfo carpeta)
        {
            const InheritanceFlags aLoDeAdentro = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
            var seguridad = new DirectorySecurity();
            seguridad.SetOwner(administradores);
            seguridad.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            seguridad.AddAccessRule(new FileSystemAccessRule(sistema, FileSystemRights.FullControl, aLoDeAdentro, PropagationFlags.None, AccessControlType.Allow));
            seguridad.AddAccessRule(new FileSystemAccessRule(administradores, FileSystemRights.FullControl, aLoDeAdentro, PropagationFlags.None, AccessControlType.Allow));
            seguridad.AddAccessRule(new FileSystemAccessRule(usuarios, FileSystemRights.ReadAndExecute, aLoDeAdentro, PropagationFlags.None, AccessControlType.Allow));
            carpeta.SetAccessControl(seguridad);
        }
        else if (cual is FileInfo archivo)
        {
            var seguridad = new FileSecurity();
            seguridad.SetOwner(administradores);
            seguridad.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            seguridad.AddAccessRule(new FileSystemAccessRule(sistema, FileSystemRights.FullControl, AccessControlType.Allow));
            seguridad.AddAccessRule(new FileSystemAccessRule(administradores, FileSystemRights.FullControl, AccessControlType.Allow));
            seguridad.AddAccessRule(new FileSystemAccessRule(usuarios, FileSystemRights.Read, AccessControlType.Allow));
            archivo.SetAccessControl(seguridad);
        }
    }
}
