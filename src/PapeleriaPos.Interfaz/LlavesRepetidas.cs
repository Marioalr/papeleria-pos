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
    /// <summary>
    /// Las llaves repetidas del primer nivel, en el orden en que salen, en el texto que la caja ya leyó y entendió. Se busca en ese texto y no
    /// en los bytes del archivo (revisión del #397): guardado en UTF-16 o en ANSI desde el Bloc de notas, la caja lo lee y los bytes no son
    /// UTF-8. Nunca truena: es solo un aviso y no debe impedir que la caja abra; si algo falla, lo que se alcanzó a leer.
    /// </summary>
    public static IReadOnlyList<LlaveRepetida> Buscar(string texto)
    {
        var vistas = new Dictionary<string, List<(string Escrita, int Renglon)>>(StringComparer.OrdinalIgnoreCase);
        var orden = new List<string>();
        try
        {
            ReadOnlySpan<byte> json = Encoding.UTF8.GetBytes(texto.TrimStart('\uFEFF'));
            var lector = new Utf8JsonReader(json, new JsonReaderOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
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
        catch (Exception)
        {
            // Mal escrito (la caja no abre y lo dice ella) o cualquier otra cosa: el aviso nunca detiene la caja. Basta lo que se leyó.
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
/// El caja.json de la ventana de Windows (el de la prueba, el de la carpeta Caja o el de antes) y sus llaves repetidas
/// (<see cref="LlavesRepetidas"/>), para el chip de arriba y Configuración › Acerca de. No está en el navegador. Cuando la caja vuelve a
/// escribir el archivo (al darse de alta, o sola al encontrar la caja principal en otra IP) lo escribe entero, con cada llave una vez: el
/// aviso se quita al momento (revisión del #397).
/// </summary>
public sealed class ArchivoDeLaCaja(string ruta, IReadOnlyList<LlaveRepetida> repetidas)
{
    private readonly Lock _candado = new();

    public string Ruta { get; private set; } = ruta;

    public IReadOnlyList<LlaveRepetida> Repetidas { get; private set; } = repetidas;

    /// <summary>Lo que se anota y se enseña de cada una (vacío si no hay).</summary>
    public IReadOnlyList<string> Avisos
    {
        get
        {
            lock (_candado)
                return [.. Repetidas.Select(r => LlavesRepetidas.Aviso(Ruta, r))];
        }
    }

    /// <summary>Cuando cambia lo que hay que decir (el chip y Acerca de se vuelven a dibujar). Puede llegar desde otro hilo.</summary>
    public event Action? Cambio;

    /// <summary>
    /// La caja escribió el archivo entero en <paramref name="guardada"/>, con cada llave una vez. Devuelve el renglón para el registro si
    /// había llaves repetidas: qué valor quedó (el de abajo, el que la caja usaba). Null si no había nada que decir.
    /// </summary>
    public string? SeEscribioEntero(string guardada)
    {
        string renglon;
        lock (_candado)
        {
            var antes = Repetidas;
            Ruta = guardada;
            Repetidas = [];
            if (antes.Count == 0)
                return null;
            renglon = $"caja.json se escribió entero en {guardada}, con cada llave una vez: "
                + string.Join("; ", antes.Select(r => $"de «{r.Llave}» quedó la del renglón {r.Renglones[^1]} (la de abajo, la que la caja usaba)"))
                + ". Ya no hay llaves repetidas.";
        }
        Cambio?.Invoke();
        return renglon;
    }
}