using System.Text.RegularExpressions;

namespace PapeleriaPos.Interfaz;

/// <summary>
/// La CURP que se escanea o se teclea en la caja (2026-12-08; docs/tramites.md, «La CURP, escaneada o tecleada en la caja»): reconocerla
/// antes de cualquier búsqueda, revisarla y taparla donde no debe verse. Del QR de la CURP impresa de RENAPO
/// («CURP||apellido|apellido|nombre|…») solo se toma el primer campo: lo demás se tira ahí mismo. La revisión avisa, nunca frena:
/// RENAPO es la autoridad. Nada de aquí anota ni guarda la CURP.
/// </summary>
public static partial class Curp
{
    /// <summary>El orden con que RENAPO cuenta cada carácter para el dígito verificador (la Ñ va después de la N).</summary>
    private const string Valores = "0123456789ABCDEFGHIJKLMNÑOPQRSTUVWXYZ";

    /// <summary>Las 32 entidades como las escribe la CURP (la Ciudad de México sigue siendo DF), y NE: nacido en el extranjero.</summary>
    private static readonly HashSet<string> Entidades =
    [
        "AS", "BC", "BS", "CC", "CL", "CM", "CS", "CH", "DF", "DG", "GT", "GR", "HG", "JC", "MC", "MN", "MS", "NT", "NL", "OC", "PL", "QT",
        "QR", "SP", "SL", "SR", "TC", "TS", "TL", "VZ", "YN", "ZS", "NE",
    ];

    /// <summary>Con la forma de una CURP, aunque no cuadre en lo fino: 4 letras, 6 cifras, el sexo, 5 letras, una letra o cifra y una cifra.</summary>
    [GeneratedRegex(@"[A-Z]{4}[0-9]{6}[HMX][A-Z]{5}[0-9A-Z][0-9]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Forma();

    /// <summary>Lo mismo, y nada más.</summary>
    [GeneratedRegex(@"^[A-Z]{4}[0-9]{6}[HMX][A-Z]{5}[0-9A-Z][0-9]$", RegexOptions.CultureInvariant)]
    private static partial Regex Sola();

    /// <summary>El principio de una (4 letras, 6 cifras y el sexo): lo que se va tecleando a mano ya trae las iniciales y la fecha.</summary>
    [GeneratedRegex(@"[A-Z]{4}[0-9]{6}[HMX]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Principio();

    /// <summary>
    /// La CURP en lo que mandó el lector o se tecleó: los 18 caracteres solos (el Code 128 de la CURP impresa, o tecleada) o el primer
    /// campo del QR de RENAPO, en mayúsculas. Vacía si no tiene la forma: entonces es un código como cualquier otro. Lo demás del QR no
    /// sale de aquí.
    /// </summary>
    public static string? DeLoLeido(string? texto)
    {
        if (string.IsNullOrWhiteSpace(texto))
            return null;
        var primero = texto.Trim();
        if (primero.IndexOf('|') is var barra and >= 0)
            primero = primero[..barra].Trim();
        primero = primero.ToUpperInvariant();
        return Sola().IsMatch(primero) ? primero : null;
    }

    /// <summary>
    /// Que no vaya a una búsqueda ni al registro de búsquedas (P1 de la revisión): trae una CURP, o el principio de una (lo que se va
    /// tecleando).
    /// </summary>
    public static bool Parece(string? texto) => texto is { Length: >= 11 } && (Forma().IsMatch(texto) || Principio().IsMatch(texto));

    /// <summary>Trae una CURP completa (con su forma).</summary>
    public static bool Contiene(string? texto) => texto is { Length: >= 18 } && Forma().IsMatch(texto);

    /// <summary>Lo mismo con cada CURP cambiada por «[CURP]»: para lo que se enseña de lo que llegó (el diagnóstico del lector).</summary>
    public static string Tapar(string texto) => Forma().Replace(texto, "[CURP]");

    /// <summary>
    /// Lo que no cuadra de una CURP ya reconocida (<see cref="DeLoLeido"/>), con lo que RENAPO usa hoy: la fecha, el sexo (H, M o X), la
    /// entidad (las 32 o NE), tres consonantes y el dígito verificador. Vacío si todo cuadra. Solo avisa: se puede seguir igual.
    /// </summary>
    public static string? Revisar(string curp)
    {
        if (!Sola().IsMatch(curp))
            return "No tiene la forma de una CURP: revísala.";
        var mes = int.Parse(curp.AsSpan(6, 2));
        var dia = int.Parse(curp.AsSpan(8, 2));
        if (mes is < 1 or > 12 || dia is < 1 or > 31)
            return "La fecha de la CURP no es una fecha: revísala.";
        if (!Entidades.Contains(curp.Substring(11, 2)))
            return "La entidad de la CURP no es una de México ni NE: revísala.";
        if (curp.AsSpan(13, 3).IndexOfAny("AEIOU") >= 0)
            return "Las letras 14 a 16 de la CURP son consonantes: revísala.";
        if (curp[17] - '0' != DigitoVerificador(curp))
            return "El último dígito no cuadra: revisa la CURP.";
        return null;
    }

    /// <summary>
    /// El dígito 18 de una CURP, de sus primeros 17 caracteres: cada uno por su valor (<see cref="Valores"/>) y por 18 menos su lugar,
    /// y lo que le falta a la suma para la siguiente decena.
    /// </summary>
    public static int DigitoVerificador(string curp)
    {
        var suma = 0;
        for (var i = 0; i < 17; i++)
            suma += Valores.IndexOf(curp[i]) * (18 - i);
        return (10 - suma % 10) % 10;
    }
}
