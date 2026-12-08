using System.Globalization;

namespace PapeleriaPos.Impresiones.Medicion;

/// <summary>
/// La tinta de una página en 12×12 celdas (P3-a de la investigación de los mosaicos, 2026-12-07): la suma, por canal, de la fracción de tinta de
/// cada píxel de la celda, y cuántos píxeles tiene. 12 se divide entre 2, 3 y 4, así que con las mismas celdas salen las hojas de un póster
/// 2×2, 3×3, 4×4 y 2×1 (en cualquier dirección), con los mismos bordes que si se cortara directo (<see cref="Borde"/>). La llena el dibujo de la
/// página (el agente y Cotizar, en Windows); aquí se juntan en hojas.
/// </summary>
public sealed class InkCells
{
    public const int N = 12;

    public InkCells(int width, int height)
    {
        if (width < 1 || height < 1) throw new ArgumentOutOfRangeException(nameof(width), "La página no tiene píxeles.");
        (Width, Height) = (width, height);
    }

    /// <summary>Ancho y alto de lo dibujado, en píxeles.</summary>
    public int Width { get; }
    public int Height { get; }

    public double[] C { get; } = new double[N * N];
    public double[] M { get; } = new double[N * N];
    public double[] Y { get; } = new double[N * N];
    public double[] K { get; } = new double[N * N];
    public double[] Gray { get; } = new double[N * N];

    /// <summary>
    /// Dónde empieza la parte <paramref name="i"/> de <paramref name="partes"/> de un lado de <paramref name="size"/> píxeles: en píxeles enteros,
    /// ⌊i·size/partes⌋. Con partes = 12 da las celdas; con 2, 3 o 4, las hojas, y coinciden: el borde de la hoja r de n es el de la celda r·12/n.
    /// </summary>
    public static int Borde(int size, int i, int partes = N) => (int)((long)i * size / partes);

    /// <summary>La celda (0 a 11) de cada píxel de un lado de <paramref name="size"/> píxeles, con los bordes de <see cref="Borde"/>.</summary>
    public static int[] CeldaDe(int size)
    {
        var celda = new int[size];
        for (int i = 0; i < N; i++)
            for (int p = Borde(size, i); p < Borde(size, i + 1); p++)
                celda[p] = i;
        return celda;
    }

    /// <summary>Los píxeles de la celda (fila, columna).</summary>
    public long Pixeles(int fila, int columna) =>
        (long)(Borde(Height, fila + 1) - Borde(Height, fila)) * (Borde(Width, columna + 1) - Borde(Width, columna));
}

/// <summary>La cobertura de una hoja de un póster: fracciones 0..1 de cada canal sobre la hoja, como <see cref="PageCoverage"/>.</summary>
public sealed record SheetCoverage(double C, double M, double Y, double K, double Gray)
{
    /// <summary>La tinta de la hoja (%), como la lee la curva: la suma de sus canales a color, o su gris en B/N.</summary>
    public double Percent(bool color) => (color ? C + M + Y + K : Gray) * 100;
}

/// <summary>
/// Las hojas de un póster del driver a partir de las celdas de su página (P3-a, 2026-12-07). Solo para verlas: el precio, el margen y los pisos
/// siguen saliendo del promedio de la página, como antes.
/// </summary>
public static class PosterGrid
{
    /// <summary>
    /// Filas y columnas del póster: 2×2, 3×3, 4×4; de 2 hojas, partida a lo largo del lado largo de la página (supuesto: la dirección del 2×1 del
    /// driver no se ha medido). Otro número: no es póster.
    /// </summary>
    public static (int Filas, int Columnas)? Layout(int hojas, bool deAlto) => hojas switch
    {
        2 => deAlto ? (2, 1) : (1, 2),
        4 => (2, 2),
        9 => (3, 3),
        16 => (4, 4),
        _ => null,
    };

    /// <summary>
    /// Las hojas de una página que llena la hoja (el agente mide el área imprimible ya armada): cada hoja, la suma de sus celdas entre sus
    /// píxeles. La tinta se conserva: la suma de lo de cada hoja por sus píxeles es la de la página. De izquierda a derecha y de arriba abajo.
    /// </summary>
    public static IReadOnlyList<SheetCoverage>? Sheets(InkCells celdas, int hojas)
    {
        if (Layout(hojas, celdas.Height >= celdas.Width) is not var (filas, columnas))
            return null;
        int porFila = InkCells.N / filas, porColumna = InkCells.N / columnas;
        var resultado = new List<SheetCoverage>(hojas);
        for (int r = 0; r < filas; r++)
            for (int q = 0; q < columnas; q++)
            {
                double c = 0, m = 0, y = 0, k = 0, g = 0;
                long pixeles = 0;
                for (int f = r * porFila; f < (r + 1) * porFila; f++)
                    for (int col = q * porColumna; col < (q + 1) * porColumna; col++)
                    {
                        int i = f * InkCells.N + col;
                        (c, m, y, k, g) = (c + celdas.C[i], m + celdas.M[i], y + celdas.Y[i], k + celdas.K[i], g + celdas.Gray[i]);
                        pixeles += celdas.Pixeles(f, col);
                    }
                resultado.Add(pixeles == 0 ? new SheetCoverage(0, 0, 0, 0, 0) : new SheetCoverage(c / pixeles, m / pixeles, y / pixeles, k / pixeles, g / pixeles));
            }
        return resultado;
    }

    /// <summary>
    /// Las hojas de una página de Cotizar: la página del PDF (<paramref name="anchoPulg"/> × <paramref name="altoPulg"/>) se ajusta al área
    /// imprimible como lo hace el programa que imprime (<see cref="QuoteCalculator.PrintedArea"/>: de pie o acostada, lo que quede más grande, y
    /// centrada), y cada celda va completa a la hoja donde cae su centro. Su tinta se conserva; el error queda en las celdas del borde entre
    /// hojas (1/12 del lado). La cobertura de cada hoja es su tinta entre el área de la hoja (el área imprimible entre las hojas).
    /// </summary>
    public static IReadOnlyList<SheetCoverage>? SheetsOfFittedPage(InkCells celdas, double anchoPulg, double altoPulg, double imprimibleAncho,
        double imprimibleAlto, int hojas)
    {
        if (anchoPulg <= 0 || altoPulg <= 0 || imprimibleAncho <= 0 || imprimibleAlto <= 0
            || Layout(hojas, imprimibleAlto >= imprimibleAncho) is not var (filas, columnas))
            return null;
        double dePie = Math.Min(imprimibleAncho / anchoPulg, imprimibleAlto / altoPulg);
        double acostada = Math.Min(imprimibleAncho / altoPulg, imprimibleAlto / anchoPulg);
        bool girada = acostada > dePie;
        double escala = Math.Max(dePie, acostada);
        // Lo que ocupa la página ya ajustada, centrada en el área imprimible.
        double ocupaAncho = (girada ? altoPulg : anchoPulg) * escala, ocupaAlto = (girada ? anchoPulg : altoPulg) * escala;
        double x0 = (imprimibleAncho - ocupaAncho) / 2, y0 = (imprimibleAlto - ocupaAlto) / 2;
        double areaPagina = ocupaAncho * ocupaAlto, totalPixeles = (double)celdas.Width * celdas.Height;
        var tinta = new double[filas * columnas, 5];
        for (int f = 0; f < InkCells.N; f++)
            for (int col = 0; col < InkCells.N; col++)
            {
                // El centro de la celda en la página (fracción 0..1), y en el área imprimible (girada 90° a la derecha si va acostada).
                double u = (InkCells.Borde(celdas.Width, col) + InkCells.Borde(celdas.Width, col + 1)) / 2.0 / celdas.Width;
                double v = (InkCells.Borde(celdas.Height, f) + InkCells.Borde(celdas.Height, f + 1)) / 2.0 / celdas.Height;
                double x = x0 + (girada ? 1 - v : u) * ocupaAncho, y = y0 + (girada ? u : v) * ocupaAlto;
                int r = Math.Clamp((int)(y / imprimibleAlto * filas), 0, filas - 1), q = Math.Clamp((int)(x / imprimibleAncho * columnas), 0, columnas - 1);
                int i = f * InkCells.N + col, hoja = r * columnas + q;
                // Tinta de la celda en in² cubiertas: su suma de fracciones entre los píxeles de la página, por el área que ocupa la página.
                double aIn2 = areaPagina / totalPixeles;
                tinta[hoja, 0] += celdas.C[i] * aIn2;
                tinta[hoja, 1] += celdas.M[i] * aIn2;
                tinta[hoja, 2] += celdas.Y[i] * aIn2;
                tinta[hoja, 3] += celdas.K[i] * aIn2;
                tinta[hoja, 4] += celdas.Gray[i] * aIn2;
            }
        double areaHoja = imprimibleAncho * imprimibleAlto / (filas * columnas);
        return [.. Enumerable.Range(0, filas * columnas).Select(h =>
            new SheetCoverage(tinta[h, 0] / areaHoja, tinta[h, 1] / areaHoja, tinta[h, 2] / areaHoja, tinta[h, 3] / areaHoja, tinta[h, 4] / areaHoja))];
    }

    /// <summary>
    /// Lo que dice la ficha de F2 de las hojas de un póster: cada hoja redondeada al 10 % de tinta más cercano; con uno o dos grupos, cuántas hay
    /// de cada uno («Póster 3×3: 6 hojas con ≈80 % de tinta y 3 con ≈20 %.»); con más, el rango con los extremos exactos («Póster 4×4: 16 hojas de
    /// 18 % a 93 % de tinta.»). Siempre un renglón. Vacío sin hojas.
    /// </summary>
    public static string? Texto(int hojasDelPoster, IReadOnlyList<SheetCoverage> hojas, bool color)
    {
        if (hojas.Count == 0 || DevModeDelDriver.NombreDelPoster(hojasDelPoster) is not { } nombre)
            return null;
        var tintas = hojas.Select(h => h.Percent(color)).ToList();
        var grupos = tintas.GroupBy(t => Math.Round(t / 10, MidpointRounding.AwayFromZero) * 10).OrderByDescending(g => g.Key).ToList();
        string Pct(double v) => v.ToString("0.#", CultureInfo.InvariantCulture);
        return grupos switch
        {
            [var uno] => $"Póster {nombre}: {(uno.Count() == 1 ? "la hoja" : $"las {uno.Count()} hojas")} con ≈{Pct(uno.Key)} % de tinta.",
            [var a, var b] => $"Póster {nombre}: {a.Count()} {(a.Count() == 1 ? "hoja" : "hojas")} con ≈{Pct(a.Key)} % de tinta y {b.Count()} con ≈{Pct(b.Key)} %.",
            _ => $"Póster {nombre}: {tintas.Count} hojas de {Pct(tintas.Min())} % a {Pct(tintas.Max())} % de tinta.",
        };
    }
}
