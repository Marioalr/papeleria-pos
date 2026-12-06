using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace PapeleriaPos.Servicio.Nube;

/// <summary>Cómo se guardan los secretos de la nube en esta PC.</summary>
public interface IGuardaSecretos
{
    byte[] Proteger(byte[] datos);

    byte[] Desproteger(byte[] protegidos);
}

/// <summary>
/// DPAPI con el alcance de la máquina (auditoría 2, D8): el servicio corre como LocalSystem y quien conecta la nube es un administrador, así
/// que el alcance del usuario no serviría (cada uno tendría el suyo). Lo que lo protege es la carpeta de datos, que solo pueden leer el sistema
/// y los administradores; fuera de esta PC, el archivo no se puede abrir.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class DpapiDeLaMaquina : IGuardaSecretos
{
    private static readonly byte[] Proposito = Encoding.ASCII.GetBytes("PapeleriaPos/nube/v1");

    public byte[] Proteger(byte[] datos) => ProtectedData.Protect(datos, Proposito, DataProtectionScope.LocalMachine);

    public byte[] Desproteger(byte[] protegidos) => ProtectedData.Unprotect(protegidos, Proposito, DataProtectionScope.LocalMachine);
}

/// <summary>
/// La nube conectada (<c>nube.json</c>, junto a la base): el cliente de Google, el permiso para subir (el token de renovación) y el secreto del
/// código de recuperación, todo protegido con DPAPI (<see cref="IGuardaSecretos"/>); nunca va en el repositorio ni sale de la PC. La carpeta
/// de Drive donde van las copias la crea el programa la primera vez, con el nombre de la sucursal (<paramref name="Sucursal"/>, el de la base al
/// conectar: revisión del #359, C5).
/// </summary>
public sealed record ConexionDeLaNube(string Cliente, string Secreto, string TokenDeRenovacion, byte[] SecretoDelCodigo, DateTime ConectadaUtc,
    string? Carpeta = null, string? Sucursal = null)
{
    public const string Archivo = "nube.json";

    /// <summary>El nombre de la carpeta de Drive de esta caja principal (<see cref="ClienteDeGoogle.CarpetaDe"/>).</summary>
    public string NombreDeLaCarpeta => ClienteDeGoogle.CarpetaDe(Sucursal);

    private sealed record Guardada(int Version, string Cliente, DateTime ConectadaUtc, string Protegido, string? Sucursal = null);

    private sealed record Secretos(string Secreto, string TokenDeRenovacion, string Codigo, string? Carpeta);

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    /// <summary>La de esta PC; vacía si no se ha conectado. Si el archivo no se puede abrir (de otra PC, dañado), truena.</summary>
    public static ConexionDeLaNube? Leer(string carpetaDeLaBase, IGuardaSecretos guarda)
    {
        var archivo = Path.Combine(carpetaDeLaBase, Archivo);
        if (!File.Exists(archivo))
            return null;
        var guardada = JsonSerializer.Deserialize<Guardada>(File.ReadAllText(archivo))
            ?? throw new InvalidDataException($"{Archivo} está vacío.");
        var secretos = JsonSerializer.Deserialize<Secretos>(guarda.Desproteger(Convert.FromBase64String(guardada.Protegido)))
            ?? throw new InvalidDataException($"{Archivo} no se pudo leer.");
        return new ConexionDeLaNube(guardada.Cliente, secretos.Secreto, secretos.TokenDeRenovacion, Convert.FromBase64String(secretos.Codigo),
            guardada.ConectadaUtc, secretos.Carpeta, guardada.Sucursal);
    }

    /// <summary>Se escribe en un temporal y luego se le pone el nombre: un corte a la mitad no deja la conexión a medias.</summary>
    public void Guardar(string carpetaDeLaBase, IGuardaSecretos guarda)
    {
        var archivo = Path.Combine(carpetaDeLaBase, Archivo);
        var protegido = guarda.Proteger(JsonSerializer.SerializeToUtf8Bytes(new Secretos(Secreto, TokenDeRenovacion, Convert.ToBase64String(SecretoDelCodigo),
            Carpeta)));
        var temporal = archivo + ".tmp";
        File.WriteAllText(temporal, JsonSerializer.Serialize(new Guardada(1, Cliente, ConectadaUtc, Convert.ToBase64String(protegido), Sucursal), Json));
        File.Move(temporal, archivo, overwrite: true);
    }
}

/// <summary>
/// Cómo va la nube (<c>nube-estado.json</c>, junto a la base): la última copia subida, la subida que va a medias (para seguirla después de un
/// corte o de un reinicio) y si Google dejó de dar permiso. No lleva el token ni el código de recuperación, pero sí la dirección de la subida
/// reanudable que va a medias, que basta para escribir en esa subida mientras dura (una semana): lo cuida la carpeta de datos, que solo leen el
/// sistema y los administradores (revisión del #359, N1).
/// </summary>
public sealed record EstadoDeLaNube(DateOnly? UltimoDia = null, DateTime? UltimaSubidaUtc = null, string? UltimoArchivo = null,
    SubidaAMedias? AMedias = null, bool SinPermiso = false, bool SinEspacio = false, string? UltimoError = null)
{
    public const string Archivo = "nube-estado.json";

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static EstadoDeLaNube Leer(string carpetaDeLaBase)
    {
        var archivo = Path.Combine(carpetaDeLaBase, Archivo);
        try
        {
            return File.Exists(archivo) ? JsonSerializer.Deserialize<EstadoDeLaNube>(File.ReadAllText(archivo)) ?? new() : new();
        }
        catch (JsonException)
        {
            // Dañado: se empieza de nuevo (a lo más se sube otra vez la del último día).
            return new();
        }
    }

    public void Guardar(string carpetaDeLaBase)
    {
        var archivo = Path.Combine(carpetaDeLaBase, Archivo);
        File.WriteAllText(archivo + ".tmp", JsonSerializer.Serialize(this, Json));
        File.Move(archivo + ".tmp", archivo, overwrite: true);
    }
}

/// <param name="Dia">De qué día es la copia.</param>
/// <param name="Cifrada">La copia cifrada que se está subiendo (en la carpeta de trabajo): se sube la misma, byte por byte.</param>
/// <param name="Sesion">La dirección de la subida reanudable de Google (dura una semana).</param>
public sealed record SubidaAMedias(DateOnly Dia, string Cifrada, string Nombre, string Sesion, DateTime IniciadaUtc);
