using System.Text.RegularExpressions;

namespace PapeleriaPos.Impresiones.Datos;

/// <summary>
/// La nota de una impresión que no se pudo medir, sin el mensaje de la excepción (revisión del #287). Un agente de antes de la
/// revisión del #286 (el de la tienda, 1.0.101) manda «Página 3 estimada: Could not find file 'C:\Windows\System32\spool\…'» o «No
/// se pudo leer el contenido: …», que puede traer la ruta del spool o el nombre del documento, y la nota sube al central. Queda como
/// la manda un agente de ahora, con un texto fijo. Va al registrar lo que manda el agente y una vez sobre lo ya guardado.
/// <para>
/// En lo guardado, la parte del agente va al principio y después, separadas por un espacio, las que agrega el servidor (el póster, la
/// impresora, el papel cambiado en F2, las de las tarjetas del contador): esas se quedan. El mensaje termina donde empieza la primera
/// de ellas, o al final.
/// </para>
/// </summary>
public static partial class NotaDelAgente
{
    [GeneratedRegex(@"\APágina (\d+) estimada: (?!no se pudo medir)", RegexOptions.Singleline)]
    private static partial Regex PaginaEstimada();

    private const string NoSeLeyo = "No se pudo leer el contenido";

    /// <summary>Lo que el servidor agrega a la nota del agente: donde empieza lo primero de esto, terminó el mensaje.</summary>
    [GeneratedRegex(@" (?:Póster |La caja dijo que salió de la impresora |Papel cambiado en F2 |La impresora ya contó sus caras |Se pasaron de la |Con \d+ caras? más que contó )")]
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
        var resto = LoQueAgregaElServidor().Match(nota, desde) is { Success: true } r ? nota[r.Index..] : "";
        return fijo + resto;
    }

    /// <summary>Si la nota trae el mensaje de un agente de antes (para buscar lo guardado).</summary>
    public static bool TraeElMensaje(string? nota) => SinElMensajeDelError(nota) != nota;
}
