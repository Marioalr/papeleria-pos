using System.Security.Cryptography;
using System.Text.Json;

namespace PapeleriaPos.Servicio.Central;

/// <summary>Lo que se guarda del enlace con el central: a dónde, con qué llave y de qué sucursal.</summary>
/// <param name="Direccion">El central (su dirección de NetBird, con su puerto), sin ruta.</param>
/// <param name="Llave">La llave de esta sucursal, que el central dio una sola vez. Nunca va al registro, a la bitácora ni a la base.</param>
/// <param name="Sucursal">La sucursal de la base cuando se enlazó.</param>
public sealed record EnlaceGuardado(Uri Direccion, string Llave, Guid Sucursal, DateTime EnlazadaUtc);

/// <summary>El archivo del enlace está, pero ahora no se pudo abrir (otro lo tiene, un permiso, el disco): se vuelve a intentar.</summary>
public sealed class EnlaceQueNoSeLeyo(string archivo, Exception causa)
    : IOException($"El enlace con el central ({archivo}) está, pero ahora no se pudo abrir: se vuelve a intentar.", causa);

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

    /// <summary>
    /// Si el archivo está pero no sirve (cifrado en otra PC, dañado, sin la llave): cuenta como sin enlace y la tarjeta y el «!» lo dicen
    /// (<see cref="SubidaAlCentral"/>). Enlazar otra vez o desenlazar lo quita.
    /// </summary>
    public bool Danado { get; private set; }

    /// <summary>
    /// El enlace guardado, o nada si no hay archivo o si el que hay no sirve (<see cref="Danado"/>). Si el archivo está pero ahora no se
    /// puede abrir (otro lo tiene abierto, un permiso, el disco), no es «sin enlace»: lanza <see cref="EnlaceQueNoSeLeyo"/>, no lo recuerda
    /// y la siguiente vez lo vuelve a intentar. Así un error pasajero al arrancar no apaga la bandeja (lo que se vendiera mientras no se
    /// marcaría, y la siguiente vez costaría una época).
    /// </summary>
    public EnlaceGuardado? Leer()
    {
        lock (_candado)
        {
            if (_cargado)
                return _leido;
            if (!File.Exists(archivo))
            {
                _cargado = true;
                return _leido = null;
            }
            byte[] datos;
            try
            {
                datos = File.ReadAllBytes(archivo);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                log.LogWarning("El enlace con el central ({Archivo}) está, pero ahora no se pudo abrir ({Tipo}): se vuelve a intentar.", archivo,
                    ex.GetType().Name);
                throw new EnlaceQueNoSeLeyo(archivo, ex);
            }
            _cargado = true;
            try
            {
                if (OperatingSystem.IsWindows())
                    datos = ProtectedData.Unprotect(datos, Proposito, DataProtectionScope.LocalMachine);
                _leido = JsonSerializer.Deserialize<EnlaceGuardado>(datos);
                if (_leido is null || string.IsNullOrWhiteSpace(_leido.Llave) || _leido.Direccion is null || _leido.Sucursal == Guid.Empty)
                    throw new JsonException("Le falta algo.");
                return _leido;
            }
            catch (Exception ex) when (ex is CryptographicException or JsonException or NotSupportedException or ArgumentException)
            {
                // Sin el mensaje de la excepción: no trae la llave, pero tampoco hace falta.
                log.LogWarning("El enlace con el central ({Archivo}) no sirve ({Tipo}; ¿viene de otra PC?): no se sube nada hasta enlazar otra vez.",
                    archivo, ex.GetType().Name);
                Danado = true;
                return _leido = null;
            }
        }
    }

    /// <summary>
    /// Para lo que solo muestra o decide si apagar: el enlace, o nada; con <c>Ilegible</c> si el archivo está pero ahora no se pudo abrir
    /// (quien llama no lo toma como «sin enlace»).
    /// </summary>
    public (EnlaceGuardado? Enlace, bool Ilegible) LeerSinFallar()
    {
        try
        {
            return (Leer(), false);
        }
        catch (EnlaceQueNoSeLeyo)
        {
            return (null, true);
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
            EscribirDeUnJalon(archivo, datos);
            (_leido, _cargado, Danado) = (enlace, true, false);
        }
    }

    /// <summary>
    /// Escribe <paramref name="datos"/> en <paramref name="destino"/> sin dejarlo a medias: primero a un archivo aparte, hasta el disco, y
    /// después se cambia de un jalón. Fuera de Windows, solo para el usuario del servicio desde que se crea.
    /// </summary>
    internal static void EscribirDeUnJalon(string destino, byte[] datos)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(destino)!);
        var nuevo = destino + ".nuevo";
        var opciones = new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write, Share = FileShare.None };
        if (!OperatingSystem.IsWindows())
            opciones.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        using (var flujo = new FileStream(nuevo, opciones))
        {
            flujo.Write(datos);
            flujo.Flush(flushToDisk: true);
        }
        File.Move(nuevo, destino, overwrite: true);
    }

    /// <summary>Lo borra: no se sube nada hasta enlazar otra vez.</summary>
    public void Borrar()
    {
        lock (_candado)
        {
            if (File.Exists(archivo))
                File.Delete(archivo);
            (_leido, _cargado, Danado) = (null, true, false);
        }
    }

    /// <summary>
    /// El ajuste de la PC que enciende el central en esta tienda (servicio.json): la tarjeta «Central», las rutas para enlazar y la subida.
    /// Apagado de fábrica: una sucursal sin central no tiene nada de eso (auditoría 2, AD-01 y AD-02). En el central no se usa (allá manda
    /// <c>PapeleriaPos:Modo</c>).
    /// </summary>
    public const string ClaveActivo = "Central:Activo";

    /// <summary>Si el central está encendido en esta tienda (<see cref="ClaveActivo"/>; apagado si no se pone).</summary>
    public static bool Activo(IConfiguration configuracion) => configuracion.GetValue(ClaveActivo, false);

    /// <summary>
    /// Si la bandeja va encendida (docs/propuestas/central-subida-y-cuadre.md, «La bandeja se enciende con el enlace»): nunca en el modo
    /// de prueba; <c>Central:Bandeja</c> en <c>false</c> la apaga aunque esté enlazada y en <c>true</c> la enciende sin enlace (el
    /// simulador, las pruebas); sin ponerlo, sigue al enlace, y solo con el central encendido en esta PC (<see cref="ClaveActivo"/>): un
    /// enlace que quedó de cuando estaba encendido no cuenta.
    /// </summary>
    public static bool BandejaEncendida(IConfiguration configuracion, bool enlazada, bool modoPrueba) =>
        !modoPrueba && (configuracion.GetValue<bool?>("Central:Bandeja") ?? (enlazada && Activo(configuracion)));
}
