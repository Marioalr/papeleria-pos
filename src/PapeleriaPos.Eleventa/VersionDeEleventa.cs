using System.Globalization;
using FirebirdSql.Data.FirebirdClient;

namespace PapeleriaPos.Eleventa;

/// <summary>
/// La versión de la base de eleventa (<c>SCHEMA_INFO.VERSION_DB</c>; auditoría 2, A11-54). El puente escribe con columnas fijas, tal como las
/// escribe la versión que tiene la tienda: una actualización de eleventa que cambie su base (una columna o tabla nueva que su corte o su
/// kardex usen) dejaría lo del POS a medias sin ningún error. Por eso solo se escribe en una versión probada: con otra, lo que va a eleventa
/// espera en la bandeja, la caja sigue vendiendo y la lectura sigue. Una versión nueva se prueba antes con una copia de su base, y se agrega
/// (en el código, o en la configuración de la PC: <c>Eleventa:VersionesProbadas</c>). Solo para convivir con eleventa: se quita al dejarlo.
/// </summary>
public static class VersionDeEleventa
{
    /// <summary>La de las dos tiendas (copias del 2026-10-24 y 2026-11-21) y la de la base de las pruebas.</summary>
    public const int DeLaTienda = 216;

    /// <summary>Las versiones de la base de eleventa en las que el puente ya se probó.</summary>
    public static IReadOnlySet<int> Probadas { get; } = new HashSet<int> { DeLaTienda };

    /// <summary>La versión de la base, en la misma transacción que lo demás; vacía si no se pudo leer (sin la tabla, o sin renglón).</summary>
    public static async Task<int?> LeerAsync(FbConnection c, FbTransaction tx, CancellationToken ct = default)
    {
        try
        {
            await using var comando = new FbCommand("SELECT MAX(VERSION_DB) FROM SCHEMA_INFO", c, tx);
            return await comando.ExecuteScalarAsync(ct) is { } valor and not DBNull ? Convert.ToInt32(valor, CultureInfo.InvariantCulture) : null;
        }
        catch (FbException)
        {
            // Una base sin SCHEMA_INFO no es una versión que se conozca: no se escribe en ella.
            return null;
        }
    }

    /// <summary>Lo que dice la caja cuando eleventa tiene una versión que el puente no conoce.</summary>
    public static string NoProbada(int? version, IReadOnlySet<int> probadas) =>
        (version is { } v
            ? $"Eleventa tiene la versión {v.ToString(CultureInfo.InvariantCulture)} de su base"
            : "No se pudo leer la versión de la base de eleventa")
        + $" y el puente solo se probó con la {string.Join(" y la ", probadas.Order().Select(p => p.ToString(CultureInfo.InvariantCulture)))}: "
        + "no se le manda nada hasta probarla con una copia. La caja sigue vendiendo y lo que va a eleventa espera en la bandeja. Avísale al dueño.";
}

/// <summary>
/// Eleventa tiene una versión de su base en la que el puente no se probó (<see cref="VersionDeEleventa"/>): no se escribió nada. No es un rechazo
/// (nada queda por revisar) ni la red: espera hasta que la versión se pruebe.
/// </summary>
public sealed class EleventaDeOtraVersion(int? version, IReadOnlySet<int> probadas) : InvalidOperationException(VersionDeEleventa.NoProbada(version, probadas))
{
    public int? Version { get; } = version;
}
