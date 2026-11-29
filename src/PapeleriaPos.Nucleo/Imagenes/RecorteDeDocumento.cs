using System.Globalization;

namespace PapeleriaPos.Nucleo.Imagenes;

/// <summary>Una medida para documentos («Infantil», 2.5 × 3 cm). La lista la edita el dueño en la ventanita de «Quitar fondo».</summary>
public sealed record MedidaDeDocumento(string Nombre, double Ancho, double Alto)
{
    /// <summary>Ancho entre alto.</summary>
    public double Aspecto => Ancho / Alto;

    public bool EsValida => !string.IsNullOrWhiteSpace(Nombre) && Ancho is >= 0.5 and <= 20 && Alto is >= 0.5 and <= 25;

    /// <summary>«Infantil · 2.5 × 3 cm».</summary>
    public string Texto => $"{Nombre} · {Cm(Ancho)} × {Cm(Alto)} cm";

    public static string Cm(double cm) => cm.ToString("0.##", CultureInfo.InvariantCulture);
}

/// <summary>Un recorte en píxeles de la foto. Puede salirse de ella (una cabeza pegada arriba): lo de afuera se rellena con el fondo.</summary>
public readonly record struct Recorte(double X, double Y, double Ancho, double Alto)
{
    public Recorte Mover(double dx, double dy) => this with { X = X + dx, Y = Y + dy };

    /// <summary>Más grande o más chico desde su centro, sin cambiar la proporción.</summary>
    public Recorte Escalar(double factor)
    {
        var (cx, cy) = (X + Ancho / 2, Y + Alto / 2);
        var (w, h) = (Ancho * factor, Alto * factor);
        return new Recorte(cx - w / 2, cy - h / 2, w, h);
    }
}

/// <summary>
/// El recorte para una foto de documento (docs/propuestas/quitar-fondo-interfaz.md, «Con una medida»): centrado en la cara, con aire
/// arriba de la cabeza y los hombros abajo. La cabeza se encuentra con la misma máscara de la persona (sin otro modelo): de arriba hacia
/// abajo, la persona se ensancha (la cabeza), se angosta (el cuello) y se vuelve a ensanchar (los hombros).
/// </summary>
public static class RecorteDeDocumento
{
    /// <summary>La parte del alto de la foto que ocupa la cabeza, de la coronilla a la barbilla. Por revisar con el dueño.</summary>
    public const double AltoDeLaCabeza = 0.58;

    /// <summary>El aire arriba de la cabeza, en partes del alto de la foto.</summary>
    public const double AireArriba = 0.1;

    /// <summary>
    /// El recorte con la proporción <paramref name="aspecto"/> (ancho entre alto) para la máscara <paramref name="alfa"/> (0 fondo, 255
    /// persona, renglón por renglón) de una foto de <paramref name="ancho"/> × <paramref name="alto"/>. Sin persona, el más grande al centro.
    /// </summary>
    public static Recorte CentradoEnLaCara(byte[] alfa, int ancho, int alto, double aspecto)
    {
        if (Cabeza(alfa, ancho, alto) is not { } c)
            return AlCentro(ancho, alto, aspecto);
        var h = c.Alto / AltoDeLaCabeza;
        // No se pasa de abajo (quedaría una franja de fondo bajo los hombros): en una selfie muy de cerca, el recorte llega hasta abajo.
        if (c.Arriba + (1 - AireArriba) * h > alto)
            h = (alto - c.Arriba) / (1 - AireArriba);
        var w = h * aspecto;
        // Ni de los lados.
        if (w > ancho)
            (w, h) = (ancho, ancho / aspecto);
        var x = Math.Clamp(c.CentroX - w / 2, 0, ancho - w);
        // Solo de arriba, si la cabeza está pegada al borde: ese aire se rellena con el fondo.
        return new Recorte(x, c.Arriba - AireArriba * h, w, h);
    }

    /// <summary>El más grande con esa proporción que cabe, al centro.</summary>
    public static Recorte AlCentro(int ancho, int alto, double aspecto)
    {
        var (w, h) = ancho / (double)alto > aspecto ? (alto * aspecto, (double)alto) : (ancho, ancho / aspecto);
        return new Recorte((ancho - w) / 2, (alto - h) / 2, w, h);
    }

    /// <summary>Dónde está la cabeza: su renglón de arriba (la coronilla), su alto (hasta el cuello) y su centro a lo ancho.</summary>
    public readonly record struct LaCabeza(double Arriba, double Alto, double CentroX);

    public static LaCabeza? Cabeza(byte[] alfa, int ancho, int alto)
    {
        var anchos = new double[alto];
        var centros = new double[alto];
        for (var y = 0; y < alto; y++)
        {
            long suma = 0;
            var n = 0;
            for (var x = 0; x < ancho; x++)
            {
                if (alfa[y * ancho + x] >= 128)
                {
                    n++;
                    suma += x;
                }
            }
            anchos[y] = n;
            centros[y] = n > 0 ? (double)suma / n : 0;
        }
        var minimo = Math.Max(3, ancho * 0.01);
        var arriba = Array.FindIndex(anchos, a => a >= minimo);
        if (arriba < 0)
            return null;
        var abajo = Array.FindLastIndex(anchos, a => a >= minimo);
        var suaves = Suavizar(anchos, Math.Max(1, alto / 150));

        // Lo más ancho de la cabeza y luego el cuello: el primer máximo que después baja al menos 8 %, y lo más angosto antes de que vuelva
        // a ensancharse más allá de la cabeza (los hombros).
        double? anchoDeLaCabeza = null;
        int? cuello = null;
        var maximo = 0.0;
        var limite = arriba + (int)((abajo - arriba) * 0.8);
        for (var y = arriba; y <= limite; y++)
        {
            if (anchoDeLaCabeza is null)
            {
                if (suaves[y] > maximo)
                    maximo = suaves[y];
                else if (suaves[y] < maximo * 0.92)
                {
                    anchoDeLaCabeza = maximo;
                    cuello = y;
                }
            }
            else
            {
                if (suaves[y] < suaves[cuello!.Value])
                    cuello = y;
                if (suaves[y] > anchoDeLaCabeza * 1.15)
                    break;
            }
        }

        double altoDeLaCabeza;
        if (cuello is { } c && anchoDeLaCabeza is { } a && (c - arriba) is var h && h >= a * 0.7 && h <= a * 2.2)
            altoDeLaCabeza = h;
        else
        {
            // Sin cuello claro (una selfie muy de cerca, el pelo hasta los hombros): la cabeza es un poco más alta que ancha, y lo ancho se
            // mide en el primer tercio de la persona.
            var tercio = arriba + Math.Max(1, (abajo - arriba) / 3);
            var cabeza = suaves.Skip(arriba).Take(tercio - arriba).DefaultIfEmpty(0).Max();
            altoDeLaCabeza = Math.Min(abajo - arriba + 1, cabeza * 1.35);
        }
        var hasta = Math.Min(alto - 1, arriba + (int)altoDeLaCabeza);
        double sumaX = 0, pesos = 0;
        for (var y = arriba; y <= hasta; y++)
        {
            sumaX += centros[y] * anchos[y];
            pesos += anchos[y];
        }
        return new LaCabeza(arriba, altoDeLaCabeza, pesos > 0 ? sumaX / pesos : ancho / 2.0);
    }

    /// <summary>
    /// Cuántos puntos por pulgada da el recorte a esa medida: con menos de 150 se verá borrosa (como en juntar imágenes).
    /// </summary>
    public static double PuntosPorPulgada(Recorte recorte, MedidaDeDocumento medida) => recorte.Alto / (medida.Alto / 2.54);

    private static double[] Suavizar(double[] valores, int radio)
    {
        var suaves = new double[valores.Length];
        for (var i = 0; i < valores.Length; i++)
        {
            double suma = 0;
            var n = 0;
            for (var j = Math.Max(0, i - radio); j <= Math.Min(valores.Length - 1, i + radio); j++)
            {
                suma += valores[j];
                n++;
            }
            suaves[i] = suma / n;
        }
        return suaves;
    }
}
