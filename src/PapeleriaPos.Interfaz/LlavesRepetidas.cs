using System.Text;
using System.Text.Json;

namespace PapeleriaPos.Interfaz;

/// <summary>Una llave que está más de una vez en el primer nivel de caja.json, con los renglones donde sale.</summary>
/// <param name="Llave">Como está escrita la última vez, la que se usa.</param>
/// <param name="Renglones">Los renglones de cada vez, de arriba abajo (desde 1).</param>
/// <param name="ConOtrasMayusculas">Si alguna está escrita con otras mayúsculas («colasimpresion»): para la caja es la misma.</param>
public sealed record LlaveRepetida(string Llave, IReadOnlyList<int> Renglones, bool ConOtrasMayusculas);

/// <summary>
/// Las llaves repetidas de caja.json (2026-12-09). Con dos, la caja toma en silencio la de abajo: en la caja 2 se agregó
/// «"ColasImpresion": [ … ]» junto a «ColaImpresion», abajo seguía el «"ColasImpresion": null» que deja la caja al guardar, y la caja vigiló
/// solo una cola sin decir nada. La caja sigue tomando la de abajo (abre igual, como con un error de dedo en el lector), pero ahora lo
/// anota en su registro y lo dice arriba y en Configuración › Acerca de. Solo el primer nivel: lo de adentro de «Lector» o «Red» no.
/// Sin distinguir mayúsculas, porque así lee la caja (<c>PropertyNameCaseInsensitive</c>).
/// </summary>
public static class LlavesRepetidas
{
    /// <summary>Las llaves repetidas del primer nivel, en el orden en que salen. Si el archivo está mal escrito, lo que se alcanzó a leer.</summary>
    public static IReadOnlyList<LlaveRepetida> Buscar(ReadOnlySpan<byte> json)
    {
        var bom = Encoding.UTF8.Preamble;
        if (json.StartsWith(bom))
            json = json[bom.Length..];
        var vistas = new Dictionary<string, List<(string Escrita, int Renglon)>>(StringComparer.OrdinalIgnoreCase);
        var orden = new List<string>();
        var lector = new Utf8JsonReader(json, new JsonReaderOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        try
        {
            while (lector.Read())
            {
                if (lector.TokenType != JsonTokenType.PropertyName || lector.CurrentDepth != 1)
                    continue;
                var llave = lector.GetString()!;
                var renglon = Renglon(json, (int)lector.TokenStartIndex);
                if (!vistas.TryGetValue(llave, out var veces))
                {
                    vistas[llave] = veces = [];
                    orden.Add(llave);
                }
                veces.Add((llave, renglon));
            }
        }
        catch (JsonException)
        {
            // Mal escrito: la caja no abrirá y lo dice ella; aquí basta lo que se leyó.
        }
        return [.. orden.Select(l => vistas[l]).Where(v => v.Count > 1).Select(v => new LlaveRepetida(
            v[^1].Escrita, [.. v.Select(x => x.Renglon)], v.Select(x => x.Escrita).Distinct(StringComparer.Ordinal).Count() > 1))];
    }

    /// <summary>
    /// Lo que se anota y se enseña: «C:\…\caja.json trae dos veces «ColasImpresion» (renglones 6 y 17): la caja usa la de abajo, la del
    /// renglón 17. Deja solo una.».
    /// </summary>
    public static string Aviso(string archivo, LlaveRepetida repetida)
    {
        var veces = repetida.Renglones.Count == 2 ? "dos veces" : $"{repetida.Renglones.Count} veces";
        var renglones = string.Join(", ", repetida.Renglones.SkipLast(1)) + " y " + repetida.Renglones[^1];
        var mayusculas = repetida.ConOtrasMayusculas ? ", con otras mayúsculas: para la caja es la misma" : "";
        return $"{archivo} trae {veces} «{repetida.Llave}» (renglones {renglones}{mayusculas}): la caja usa la de abajo, la del renglón "
            + $"{repetida.Renglones[^1]}. Deja solo una.";
    }

    private static int Renglon(ReadOnlySpan<byte> json, int posicion) => json[..posicion].Count((byte)'\n') + 1;
}

/// <summary>
/// El caja.json que leyó la ventana de Windows al abrir (el de la prueba, el de la carpeta Caja o el de antes) y sus llaves repetidas
/// (<see cref="LlavesRepetidas"/>), para el chip de arriba y Configuración › Acerca de. No está en el navegador.
/// </summary>
public sealed record ArchivoDeLaCaja(string Ruta, IReadOnlyList<string> Avisos);
