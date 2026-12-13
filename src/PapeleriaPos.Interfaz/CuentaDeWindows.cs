using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Claims;
using System.Security.Principal;

namespace PapeleriaPos.Interfaz;

/// <summary>
/// Lo de Windows para <see cref="CajaDeLaCuenta"/> (auditoría 2, A6-13): DPAPI de la máquina o de la cuenta (directo a crypt32, con la
/// misma llamada que hace ProtectedData: sin entropía y sin preguntar nada en pantalla, así lo que guardaron las cajas de antes se sigue
/// abriendo), si la cuenta es administradora, y si el archivo del instalador es de un administrador. Lo prueba el trabajo «windows» del CI.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class CuentaDeWindows : IProteccionDeLaCaja
{
    /// <summary>C:\ProgramData\PapeleriaPos\Caja: lo que pone el instalador, y la caja de antes.</summary>
    public static string CarpetaComun => Path.Combine(Raiz, "Caja");

    /// <summary>C:\ProgramData\PapeleriaPos\Instalador: lo que deja el instalador para la caja de una cuenta; solo lo escribe un administrador.</summary>
    public static string CarpetaDelInstalador => Path.Combine(Raiz, "Instalador");

    /// <summary>%LOCALAPPDATA%\PapeleriaPos\Caja: la caja de esta cuenta. Windows la deja solo para la cuenta (y para los administradores).</summary>
    public static string CarpetaDeLaCuenta =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create), "PapeleriaPos", "Caja");

    private static string Raiz => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "PapeleriaPos");

    public byte[] Proteger(byte[] datos, bool deLaCuenta) =>
        Llamar(datos, deLaCuenta, proteger: true) ?? throw new InvalidOperationException($"Windows no cifró la llave de la caja (error {Marshal.GetLastWin32Error()}).");

    public byte[]? Abrir(byte[] cifrado, bool deLaCuenta) => cifrado.Length == 0 ? null : Llamar(cifrado, deLaCuenta, proteger: false);

    /// <summary>
    /// Si esta cuenta es administradora, aunque no esté elevada: con el control de cuentas (UAC), una cuenta administradora sin elevar tiene a
    /// Administradores como grupo «solo para negar» y <see cref="WindowsPrincipal.IsInRole(WindowsBuiltInRole)"/> dice que no.
    /// </summary>
    public static bool EsAdministradora()
    {
        using var identidad = WindowsIdentity.GetCurrent();
        var administradores = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null).Value;
        return new WindowsPrincipal(identidad).IsInRole(WindowsBuiltInRole.Administrator)
            || identidad.Claims.Any(c => c.Type is ClaimTypes.GroupSid or ClaimTypes.DenyOnlySid && c.Value == administradores);
    }

    /// <summary>
    /// Si el archivo y su carpeta son de un administrador (o del sistema) y ninguna otra cuenta los puede cambiar, quitar, cambiarles los
    /// permisos, ni poner otro archivo en su lugar. Lo que no se pueda leer cuenta como «no».
    /// </summary>
    public static bool SoloLoEscribeUnAdministrador(string ruta)
    {
        try
        {
            var archivo = new FileInfo(ruta);
            return archivo.Exists && archivo.Directory is { } carpeta && SoloDeAdministradores(archivo.GetAccessControl())
                   && SoloDeAdministradores(carpeta.GetAccessControl());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or IdentityNotMappedException
                                   or PrivilegeNotHeldException)
        {
            return false;
        }
    }

    private static bool SoloDeAdministradores(FileSystemSecurity seguridad)
    {
        const FileSystemRights cambiar = FileSystemRights.WriteData | FileSystemRights.AppendData | FileSystemRights.WriteAttributes
            | FileSystemRights.WriteExtendedAttributes | FileSystemRights.Delete | FileSystemRights.DeleteSubdirectoriesAndFiles
            | FileSystemRights.ChangePermissions | FileSystemRights.TakeOwnership;
        if (seguridad.GetOwner(typeof(SecurityIdentifier)) is not SecurityIdentifier dueno || !EsDelSistema(dueno))
            return false;
        foreach (FileSystemAccessRule regla in seguridad.GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier)))
            if (regla.AccessControlType == AccessControlType.Allow && (regla.FileSystemRights & cambiar) != 0
                && (regla.IdentityReference is not SecurityIdentifier quien || !EsDelSistema(quien)))
                return false;
        return true;
    }

    /// <summary>Administradores, el sistema o TrustedInstaller: los que ya pueden todo en la PC.</summary>
    private static bool EsDelSistema(SecurityIdentifier sid) =>
        sid.IsWellKnown(WellKnownSidType.BuiltinAdministratorsSid) || sid.IsWellKnown(WellKnownSidType.LocalSystemSid)
        || sid.Value == TrustedInstaller;

    private const string TrustedInstaller = "S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464";

    private static byte[]? Llamar(byte[] entrada, bool deLaCuenta, bool proteger)
    {
        const int sinPreguntar = 0x1, deLaMaquina = 0x4;
        var banderas = sinPreguntar | (deLaCuenta ? 0 : deLaMaquina);
        var datos = new Bloque { Largo = entrada.Length, Datos = Marshal.AllocHGlobal(Math.Max(entrada.Length, 1)) };
        var sinEntropia = default(Bloque);
        var salida = default(Bloque);
        try
        {
            Marshal.Copy(entrada, 0, datos.Datos, entrada.Length);
            var bien = proteger
                ? CryptProtectData(ref datos, null, ref sinEntropia, IntPtr.Zero, IntPtr.Zero, banderas, ref salida)
                : CryptUnprotectData(ref datos, IntPtr.Zero, ref sinEntropia, IntPtr.Zero, IntPtr.Zero, banderas, ref salida);
            if (!bien || salida.Datos == IntPtr.Zero || salida.Largo < 0)
                return null;
            var resultado = new byte[salida.Largo];
            Marshal.Copy(salida.Datos, resultado, 0, resultado.Length);
            return resultado;
        }
        finally
        {
            // Lo que entró pudo ser la llave: no se queda en memoria de más.
            for (var i = 0; i < entrada.Length; i++)
                Marshal.WriteByte(datos.Datos, i, 0);
            Marshal.FreeHGlobal(datos.Datos);
            if (salida.Datos != IntPtr.Zero)
            {
                if (!proteger)
                    for (var i = 0; i < salida.Largo; i++)
                        Marshal.WriteByte(salida.Datos, i, 0);
                LocalFree(salida.Datos);
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Bloque
    {
        public int Largo;
        public IntPtr Datos;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptProtectData(ref Bloque datos, string? descripcion, ref Bloque entropia, IntPtr reservado, IntPtr pregunta, int banderas,
        ref Bloque cifrado);

    [DllImport("crypt32.dll", SetLastError = true)]
    private static extern bool CryptUnprotectData(ref Bloque cifrado, IntPtr descripcion, ref Bloque entropia, IntPtr reservado, IntPtr pregunta, int banderas,
        ref Bloque abierto);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr memoria);
}
