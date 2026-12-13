using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace PapeleriaPos.Nucleo.Usuarios;

/// <summary>
/// PIN de 4 a 6 dígitos, guardado con PBKDF2 (nunca en claro): "pbkdf2-sha256$iteraciones$sal$hash".
/// <para>
/// Las vueltas dicen si el PIN se puso antes de la red cifrada (auditoría 2, 2G; docs/propuestas/sesion-y-tls.md, decisión 2, b):
/// <see cref="IteracionesDeAntes"/> es el de antes, y todo PIN que pone el código desde entonces lleva <see cref="Iteraciones"/>. Es solo
/// una marca, sin migración, que una caja todavía sin actualizar lee igual: <see cref="Verificar"/> toma las vueltas del texto. Al PIN no
/// lo protegen las vueltas (son pocas cifras); lo protegen el freno por cuenta y que su hash no salga a donde no debe.
/// </para>
/// </summary>
public static class Pin
{
    /// <summary>Las vueltas de un PIN puesto antes de la red cifrada (pudo verse en la red).</summary>
    public const int IteracionesDeAntes = 100_000;

    /// <summary>Las de todo PIN que pone el código desde la red cifrada: la marca.</summary>
    public const int Iteraciones = 100_001;
    private const int BytesSal = 16;
    private const int BytesHash = 32;

    public static bool EsValido(string pin) => pin.Length is >= 4 and <= 6 && pin.All(char.IsAsciiDigit);

    public static string Hash(string pin)
    {
        if (!EsValido(pin))
            throw new ArgumentException("El PIN debe tener de 4 a 6 dígitos.");

        var sal = RandomNumberGenerator.GetBytes(BytesSal);
        var hash = Derivar(pin, sal, Iteraciones);
        return $"pbkdf2-sha256${Iteraciones}${Convert.ToBase64String(sal)}${Convert.ToBase64String(hash)}";
    }

    /// <summary>
    /// Si el PIN guardado se puso antes de la red cifrada (con <see cref="IteracionesDeAntes"/>). Sin PIN, o uno que no se entiende, no:
    /// no hay nada que cambiar.
    /// </summary>
    public static bool EsDeAntes(string guardado)
    {
        var partes = guardado.Split('$');
        return partes.Length == 4 && partes[0] == "pbkdf2-sha256"
            && int.TryParse(partes[1], NumberStyles.None, CultureInfo.InvariantCulture, out var vueltas) && vueltas == IteracionesDeAntes;
    }

    public static bool Verificar(string pin, string guardado)
    {
        var partes = guardado.Split('$');
        if (partes.Length != 4 || partes[0] != "pbkdf2-sha256" || !EsValido(pin))
            return false;

        var iteraciones = int.Parse(partes[1], CultureInfo.InvariantCulture);
        var esperado = Convert.FromBase64String(partes[3]);
        var calculado = Derivar(pin, Convert.FromBase64String(partes[2]), iteraciones);
        return CryptographicOperations.FixedTimeEquals(esperado, calculado);
    }

    private static byte[] Derivar(string pin, byte[] sal, int iteraciones) =>
        Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(pin), sal, iteraciones, HashAlgorithmName.SHA256, BytesHash);
}
