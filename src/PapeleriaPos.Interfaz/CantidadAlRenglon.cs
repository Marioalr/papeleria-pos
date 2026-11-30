using System.Text.RegularExpressions;

namespace PapeleriaPos.Interfaz;

/// <summary>Qué le hace al renglón elegido lo escrito en el cuadro de captura (<see cref="CantidadAlRenglon"/>).</summary>
public enum OperacionCantidad
{
    /// <summary>«5++»: le suma.</summary>
    Sumar,

    /// <summary>«2--»: le quita.</summary>
    Quitar,

    /// <summary>«40**» (y «40*» con Enter, como antes): lo deja en eso.</summary>
    Poner,
}

/// <summary>
/// La cantidad para el renglón elegido (dueño, 2026-11-29; docs/propuestas/cantidades-en-la-venta.md): un número y el mismo signo dos
/// veces, «5++», «2--», «40**», o con uno solo y Enter. Con «$» delante es un importe: «$20**», lo que alcanza con $20. Enter con solo
/// un número sigue siendo un código: en la tienda hay códigos de una cifra muy vendidos. caja.js manda el segundo signo como un Enter.
/// </summary>
/// <param name="Numero">Como se escribió, sin el «$»: la pantalla lo lee con la regla de los números del POS (la coma no se adivina).</param>
/// <param name="Dobles">Si llegó con el signo dos veces (si no, con Enter).</param>
public sealed partial record CantidadAlRenglon(OperacionCantidad Operacion, string Numero, bool EnPesos, bool Dobles)
{
    [GeneratedRegex(@"^\s*(?<pesos>\$)?\s*(?<numero>[0-9.,]*[0-9][0-9.,]*)\s*(?<signo>\+\+?|--?|\*\*?)\s*$")]
    private static partial Regex Forma();

    /// <summary>Lo escrito, si es una cantidad para el renglón elegido; null si es otra cosa (un código, «40*código», un folio).</summary>
    public static CantidadAlRenglon? Leer(string texto)
    {
        var m = Forma().Match(texto);
        if (!m.Success)
            return null;
        var signo = m.Groups["signo"].Value;
        var operacion = signo[0] switch
        {
            '+' => OperacionCantidad.Sumar,
            '-' => OperacionCantidad.Quitar,
            _ => OperacionCantidad.Poner,
        };
        return new CantidadAlRenglon(operacion, m.Groups["numero"].Value, m.Groups["pesos"].Success, signo.Length == 2);
    }

    /// <summary>
    /// Lo que se va escribiendo, para la línea bajo el cuadro: un número solo («40», «$20») o con su primer signo («5+»). Null si
    /// el cuadro tiene otra cosa.
    /// </summary>
    public static (string Numero, bool EnPesos, char? Signo)? EnCurso(string texto)
    {
        var m = EnCursoForma().Match(texto);
        if (!m.Success)
            return null;
        return (m.Groups["numero"].Value, m.Groups["pesos"].Success, m.Groups["signo"].Success ? m.Groups["signo"].Value[0] : null);
    }

    [GeneratedRegex(@"^\s*(?<pesos>\$)?\s*(?<numero>[0-9.,]*[0-9][0-9.,]*)\s*(?<signo>[+\-*])?\s*$")]
    private static partial Regex EnCursoForma();
}
