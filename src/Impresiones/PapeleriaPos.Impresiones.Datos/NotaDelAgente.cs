using System.Text.RegularExpressions;

namespace PapeleriaPos.Impresiones.Datos;

/// <summary>
/// La nota de una impresión que no se pudo medir, sin el mensaje de la excepción (revisión del #287). Un agente de antes de la
/// revisión del #286 (el de la tienda, 1.0.101) manda «Página 3 estimada: Could not find file 'C:\Windows\System32\spool\…'» o «No
/// se pudo leer el contenido: …», que puede traer la ruta del spool o el nombre del documento, y la nota sube al central. Queda como
/// la manda un agente de ahora, con un texto fijo. Va al registrar lo que manda el agente y una vez sobre lo ya guardado.
/// <para>
/// En lo guardado, la parte del agente va al principio y después, separadas por un espacio, las que agrega el servidor (el póster, la
/// impresora, el papel cambiado en F2, las de las tarjetas del contador): esas se quedan, si llegan completas hasta el final. Si no, no
/// se queda nada más que el texto fijo.
/// </para>
/// </summary>
public static partial class NotaDelAgente
{
    [GeneratedRegex(@"\APágina (\d+) estimada: (?!no se pudo medir)", RegexOptions.Singleline)]
    private static partial Regex PaginaEstimada();

    private const string NoSeLeyo = "No se pudo leer el contenido";

    /// <summary>
    /// Lo que el servidor agrega a la nota del agente, cada frase completa como la escribe (revisión del #296): el póster, el mínimo por
    /// página (#283), la impresora que
    /// no existe o está de baja, el papel cambiado en F2, la tarjeta del contador que ya la contó y las de «Copias o celular». Lo que sigue
    /// al mensaje se queda solo si es una o varias de estas, completas y hasta el final: un documento que se llame «… Póster final.pdf»
    /// dentro del mensaje no se confunde con la nota del póster.
    /// </summary>
    private const string Frase =
        @"Póster [^:]+: cada página sale en \d+ hojas\."
        + @"|Mínimo por (?:página|hoja): \d+ × \$\d[\d,]*\.\d{2}\."
        + @"|La caja dijo que salió de la impresora \d+(?: \([^)]*\))?, que (?:está dada de baja|no existe en la sucursal): se anotó en la \d+ \([^)]*\)\."
        + @"|Papel cambiado en F2 \(antes: .*?\)\."
        + @"|La impresora ya contó sus caras en «Copias o celular» de las \d{2}:\d{2}, que ya no está por cobrar: revisa que no se cobre dos veces\."
        + @"|Se pasaron de la .+? a la .+? \(tarjeta «Copias o celular» de las \d{2}:\d{2}\)\."
        + @"|Con \d+ caras? más que contó la impresora \(tarjeta «Copias o celular» de las \d{2}:\d{2}\)\.";

    [GeneratedRegex(@"\A(?:" + Frase + @")(?: (?:" + Frase + @"))*\z", RegexOptions.Singleline)]
    private static partial Regex LoQueAgregaElServidor();

    /// <summary>La nota sin el mensaje de la excepción que mandaba un agente de antes; las de ahora y las demás, igual.</summary>
    public static string? SinElMensajeDelError(string? nota)
    {
        if (string.IsNullOrEmpty(nota))
            return nota;
        string fijo;
        int desde;
        if (PaginaEstimada().Match(nota) is { Success: true } m)
            (fijo, desde) = ($"Página {m.Groups[1].Value} estimada: no se pudo medir.", m.Length);
        else if (nota.StartsWith(NoSeLeyo + ": ", StringComparison.Ordinal))
            (fijo, desde) = (NoSeLeyo + ".", NoSeLeyo.Length + 2);
        else
            return nota;
        // Lo de después del mensaje: desde el primer espacio tras el que todo lo que sigue son frases completas del servidor; si no hay, nada.
        for (var i = nota.IndexOf(' ', desde); i >= 0; i = nota.IndexOf(' ', i + 1))
            if (LoQueAgregaElServidor().IsMatch(nota.AsSpan(i + 1)))
                return fijo + nota[i..];
        return fijo;
    }

    /// <summary>Si la nota trae el mensaje de un agente de antes (para buscar lo guardado).</summary>
    public static bool TraeElMensaje(string? nota) => SinElMensajeDelError(nota) != nota;
}
