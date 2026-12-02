using System.Security.Cryptography;
using System.Text.Json;

namespace PapeleriaPos.Servicio.Central;

/// <summary>Lo que se guarda del enlace con el central: a dónde, con qué llave y de qué sucursal.</summary>
/// <param name="Direccion">El central (su dirección de NetBird, con su puerto), sin ruta.</param>
/// <param name="Llave">La llave de esta sucursal, que el central dio una sola vez. Nunca va al registro, a la bitácora ni a la base.</param>
/// <param name="Sucursal">La sucursal de la base cuando se enlazó.</param>
public sealed record EnlaceGuardado(Uri Direccion, string Llave, Guid Sucursal, DateTime EnlazadaUtc);

/// <summary>
/// El enlace de esta tienda con el central (docs/propuestas/central-subida-y-cuadre.md, «El enlace en la tienda»): en
/// <c>central.enlace</c>, junto a la base y fuera de sus respaldos (que solo copian la base). En Windows va cifrado para esa PC (DPAPI de la
/// máquina, como <see cref="LlaveDelServicio"/>): una copia de la base en otra PC no lleva el enlace, y ahí no se sube nada hasta enlazar.
/// Fuera de Windows, el archivo solo lo lee el usuario del servicio. Si no se puede leer, cuenta como sin enlace (y se dice en el registro).
/// </summary>
public sealed class EnlaceConElCentral(string archivo, ILogger<EnlaceConElCentral> log)
{
    /// <summary>El nombre del archivo, junto a la base.</summary>
    public const string NombreDelArchivo = "central.enlace";

    /// <summary>Con qué se cifra en Windows, además de la máquina: solo sirve para esto.</summary>
    private static readonly byte[] Proposito = "PapeleriaPos.Servicio/enlace-con-el-central"u8.ToArray();

    private readonly Lock _candado = new();
    private EnlaceGuardado? _leido;
    private bool _cargado;

    /// <summary>El archivo junto a la base de esa cadena de conexión.</summary>
    public static string Archivo(string rutaDeLaBase) => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(rutaDeLaBase))!, NombreDelArchivo);

    /// <summary>El enlace guardado, o nada.</summary>
    public EnlaceGuardado? Leer()
    {
        lock (_candado)
        {
            if (_cargado)
                return _leido;
            _cargado = true;
            if (!File.Exists(archivo))
                return _leido = null;
            try
            {
                var datos = File.ReadAllBytes(archivo);
                if (OperatingSystem.IsWindows())
                    datos = ProtectedData.Unprotect(datos, Proposito, DataProtectionScope.LocalMachine);
                return _leido = JsonSerializer.Deserialize<EnlaceGuardado>(datos);
            }
            catch (Exception ex) when (ex is CryptographicException or IOException or UnauthorizedAccessException or JsonException)
            {
                // Sin el mensaje de la excepción: no trae la llave, pero tampoco hace falta.
                log.LogWarning("El enlace con el central ({Archivo}) no se pudo leer (¿viene de otra PC?): no se sube nada hasta enlazar otra vez.",
                    archivo);
                return _leido = null;
            }
        }
    }

    /// <summary>Lo guarda (primero a un archivo aparte, hasta el disco, y después se cambia de un jalón).</summary>
    public void Guardar(EnlaceGuardado enlace)
    {
        var datos = JsonSerializer.SerializeToUtf8Bytes(enlace);
        if (OperatingSystem.IsWindows())
            datos = ProtectedData.Protect(datos, Proposito, DataProtectionScope.LocalMachine);
        lock (_candado)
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
            (_leido, _cargado) = (enlace, true);
        }
    }

    /// <summary>Lo borra: no se sube nada hasta enlazar otra vez.</summary>
    public void Borrar()
    {
        lock (_candado)
        {
            if (File.Exists(archivo))
                File.Delete(archivo);
            (_leido, _cargado) = (null, true);
        }
    }

    /// <summary>
    /// Si la bandeja va encendida (docs/propuestas/central-subida-y-cuadre.md, «La bandeja se enciende con el enlace»): nunca en el modo
    /// de prueba; <c>Central:Bandeja</c> en <c>false</c> la apaga aunque esté enlazada y en <c>true</c> la enciende sin enlace (el
    /// simulador, las pruebas); sin ponerlo, sigue al enlace.
    /// </summary>
    public static bool BandejaEncendida(IConfiguration configuracion, bool enlazada, bool modoPrueba) =>
        !modoPrueba && (configuracion.GetValue<bool?>("Central:Bandeja") ?? enlazada);
}
