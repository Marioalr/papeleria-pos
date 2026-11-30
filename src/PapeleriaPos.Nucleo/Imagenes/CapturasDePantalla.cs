namespace PapeleriaPos.Nucleo.Imagenes;

/// <summary>Un rectángulo en píxeles de una imagen.</summary>
public readonly record struct RectanguloPx(int X, int Y, int Ancho, int Alto)
{
    /// <summary>
    /// El mismo rectángulo en la imagen girada <paramref name="giro"/> grados a la derecha (0, 90, 180, 270); <paramref name="ancho"/> y
    /// <paramref name="alto"/> son de la imagen sin girar.
    /// </summary>
    public RectanguloPx Girado(int giro, int ancho, int alto) => (((giro % 360) + 360) % 360) switch
    {
        90 => new(alto - Y - Alto, X, Alto, Ancho),
        180 => new(ancho - X - Ancho, alto - Y - Alto, Ancho, Alto),
        270 => new(Y, ancho - X - Ancho, Alto, Ancho),
        _ => this,
    };

    /// <summary>¿Deja fuera algo de una imagen de <paramref name="ancho"/> × <paramref name="alto"/>?</summary>
    public bool RecortaAlgo(int ancho, int alto) => X > 0 || Y > 0 || X + Ancho < ancho || Y + Alto < alto;
}

/// <summary>Lo que el recorte automático le quitó a una captura: el rectángulo que se deja y qué se quitó (para el registro y la ventanita).</summary>
public sealed record RecorteDeCaptura(RectanguloPx Rectangulo, IReadOnlyList<string> Quitado)
{
    public string Resumen => string.Join(", ", Quitado);
}

/// <summary>
/// El recorte automático de capturas de pantalla de celular (docs/propuestas/recorte-de-capturas.md): quita las barras de arriba (hora y
/// batería, el encabezado de la app) y de abajo (botones, la caja de escribir del chat), y el fondo alrededor (el gris del visor de PDF, el
/// negro del de fotos, el tapiz del chat). Lo que no tiene proporción de pantalla de celular no se toca. Es el prototipo de
/// docs/propuestas/recorte-de-capturas/recortar.py, con los mismos umbrales.
/// </summary>
public static class CapturasDePantalla
{
    /// <summary>
    /// Un celular es de 19.5:9 o 20:9 (2.17 a 2.22); una foto de cámara, de 4:3 o 16:9 (1.33 o 1.78). De aquí para arriba se trata como
    /// captura.
    /// </summary>
    public const double ProporcionMinima = 1.85;

    /// <summary>Si el rectángulo que queda es más chico que esto (de la imagen), algo salió mal: no se recorta.</summary>
    public const double AreaMinima = 0.12;

    public static bool PareceCaptura(int ancho, int alto) =>
        ancho > 0 && alto > 0 && (double)Math.Max(ancho, alto) / Math.Min(ancho, alto) >= ProporcionMinima;

    /// <summary>
    /// El recorte de una captura en <paramref name="rgba"/> (RGBA, 4 bytes por píxel, renglón tras renglón). Null si no parece captura o
    /// no hay nada que quitar. Conviene pasarla achicada (unos 1200 px de alto): los umbrales están pensados para eso y es más rápido.
    /// </summary>
    public static RecorteDeCaptura? Calcular(ReadOnlySpan<byte> rgba, int ancho, int alto)
    {
        if (!PareceCaptura(ancho, alto) || rgba.Length < ancho * alto * 4)
            return null;
        int w = ancho, h = alto;
        var quitado = new List<string>();
        // Por renglón: su color promedio y qué tanto tiene de dibujo (letras, íconos): el % de píxeles con un salto fuerte de color.
        var color = new float[h * 3];
        var dibujo = new float[h];
        // Y cuánto de ese dibujo cae en el centro (del 30 al 70 % de lo ancho): la barra de estado tiene la hora a la izquierda y los
        // íconos a la derecha, y nada en medio; un renglón de texto, sí.
        var enMedio = new float[h];
        int medio0 = (int)(w * 0.3), medio1 = (int)(w * 0.7);
        for (var y = 0; y < h; y++)
        {
            var renglon = rgba.Slice(y * w * 4, w * 4);
            float r = 0, g = 0, b = 0;
            int saltos = 0, saltosEnMedio = 0;
            for (var x = 0; x < w; x++)
            {
                int i = x * 4;
                r += renglon[i];
                g += renglon[i + 1];
                b += renglon[i + 2];
                if (x > 0 && Math.Abs(renglon[i] - renglon[i - 4]) + Math.Abs(renglon[i + 1] - renglon[i - 3]) + Math.Abs(renglon[i + 2] - renglon[i - 2]) > 60)
                {
                    saltos++;
                    if (x >= medio0 && x < medio1)
                        saltosEnMedio++;
                }
            }
            (color[y * 3], color[y * 3 + 1], color[y * 3 + 2]) = (r / w, g / w, b / w);
            dibujo[y] = saltos * 100f / w;
            enMedio[y] = saltosEnMedio * 100f / w;
        }

        // El borde entre dos franjas parejas de distinto color (una barra y lo que sigue): arriba y abajo de él, k renglones sin dibujo y
        // casi del mismo color, y entre las dos, otro color. Se saltan g renglones junto al borde: la compresión de WhatsApp los emborrona.
        int k = Math.Max(3, (int)Math.Round(h * 0.006)), sal = Math.Max(2, (int)Math.Ceiling(h * 0.0017));
        int? Frontera(int desde, int hasta, bool ultima)
        {
            int? hallada = null;
            for (var y = Math.Max(desde, k + sal); y < Math.Min(hasta, h - k - sal); y++)
            {
                if (!Pareja(y - sal - k, y - sal, out var arriba) || !Pareja(y + sal, y + sal + k, out var abajo))
                    continue;
                if (Math.Abs(arriba.R - abajo.R) + Math.Abs(arriba.G - abajo.G) + Math.Abs(arriba.B - abajo.B) <= 20)
                    continue;
                hallada = y;
                if (!ultima)
                    return y;
            }
            return hallada;
        }
        bool Pareja(int desde, int hasta, out (float R, float G, float B) promedio)
        {
            promedio = default;
            float minR = 999, minG = 999, minB = 999, maxR = -1, maxG = -1, maxB = -1, sr = 0, sg = 0, sb = 0;
            for (var y = desde; y < hasta; y++)
            {
                if (dibujo[y] > 0.05f)
                    return false;
                float r = color[y * 3], g = color[y * 3 + 1], b = color[y * 3 + 2];
                (minR, maxR, sr) = (Math.Min(minR, r), Math.Max(maxR, r), sr + r);
                (minG, maxG, sg) = (Math.Min(minG, g), Math.Max(maxG, g), sg + g);
                (minB, maxB, sb) = (Math.Min(minB, b), Math.Max(maxB, b), sb + b);
            }
            if (maxR - minR > 12 || maxG - minG > 12 || maxB - minB > 12)
                return false;
            var n = hasta - desde;
            promedio = (sr / n, sg / n, sb / n);
            return true;
        }

        // Arriba: las barras terminan con un cambio de color en el primer 15 %. Sin cambio (todo blanco), solo la barra de estado: la
        // primera franja con dibujo, si empieza en el primer 4 %.
        var hayDibujo = 0.2f;
        var corteArriba = Frontera((int)(h * 0.02), (int)(h * 0.15), ultima: true);
        if (corteArriba is not null)
            quitado.Add("barras de arriba");
        else
        {
            int limite = (int)(h * 0.06), primera = -1;
            for (var y = 0; y < limite && primera < 0; y++)
                if (dibujo[y] > hayDibujo)
                    primera = y;
            if (primera >= 0 && primera < h * 0.04)
            {
                var fin = primera;
                while (fin + 1 < limite && (dibujo[fin + 1] > hayDibujo || MaximoDibujo(fin + 2, fin + 6) > hayDibujo))
                    fin++;
                // Solo si parece barra de estado: nada en medio (la hora a un lado, los íconos al otro) y debajo un hueco parejo. Sin
                // esto, una captura que el cliente ya recortó perdía su primer renglón, y una foto alta con textura, un 6 % de arriba.
                if (MaximoEnMedio(primera, fin + 1) <= 0.05f && fin + 1 + k <= h && MaximoDibujo(fin + 1, fin + 1 + k) <= hayDibujo)
                {
                    corteArriba = fin + (int)(h * 0.004);
                    quitado.Add("barra de estado");
                }
            }
        }
        // Abajo: igual, con la barra de botones o la rayita, y la caja de escribir del chat.
        var corteAbajo = Frontera((int)(h * 0.85), (int)(h * 0.985), ultima: false);
        if (corteAbajo is not null)
            quitado.Add("barras de abajo");
        else
        {
            for (var y = (int)(h * 0.93); y < h; y++)
                if (dibujo[y] > hayDibujo)
                {
                    // Solo si parece barra de abajo: poco dibujo (la rayita, tres botones; un renglón de texto tiene mucho más) y un
                    // hueco parejo arriba de ella.
                    if (MaximoDibujo(y, h) <= 1.5f && y - k >= 0 && MaximoDibujo(y - k, y) <= hayDibujo)
                    {
                        corteAbajo = y - (int)(h * 0.004);
                        quitado.Add("barra de abajo");
                    }
                    break;
                }
        }
        int y0 = Math.Clamp(corteArriba ?? 0, 0, h - 1), y1 = Math.Clamp(corteAbajo ?? h, y0 + 1, h);
        float MaximoEnMedio(int desde, int hasta)
        {
            var m = 0f;
            for (var y = Math.Max(0, desde); y < Math.Min(h, hasta); y++)
                m = Math.Max(m, enMedio[y]);
            return m;
        }
        float MaximoDibujo(int desde, int hasta)
        {
            var m = 0f;
            for (var y = Math.Max(0, desde); y < Math.Min(h, hasta); y++)
                m = Math.Max(m, dibujo[y]);
            return m;
        }

        // Lo que no es fondo: el fondo es el color más común (la mediana) en la orilla de lo que quedó.
        var x0 = 0;
        var x1 = w;
        var fondo = MedianaDeLaOrilla(rgba, w, y0, y1);
        var filas = new int[y1 - y0];
        var columnas = new int[w];
        for (var y = y0; y < y1; y++)
        {
            var renglon = rgba.Slice(y * w * 4, w * 4);
            for (var x = 0; x < w; x++)
            {
                int i = x * 4;
                if (Math.Abs(renglon[i] - fondo.R) + Math.Abs(renglon[i + 1] - fondo.G) + Math.Abs(renglon[i + 2] - fondo.B) > 40)
                {
                    filas[y - y0]++;
                    columnas[x]++;
                }
            }
        }
        // Basta con unos pocos píxeles distintos: una raya delgada o la orilla de una tabla también es de lo que importa.
        int cy0 = -1, cy1 = -1, cx0 = -1, cx1 = -1;
        for (var i = 0; i < filas.Length; i++)
            if (filas[i] > Math.Max(1, w * 0.002))
                (cy0, cy1) = (cy0 < 0 ? i : cy0, i);
        for (var i = 0; i < w; i++)
            if (columnas[i] > Math.Max(1, (y1 - y0) * 0.002))
                (cx0, cx1) = (cx0 < 0 ? i : cx0, i);
        if (cy0 >= 0 && cx0 >= 0)
        {
            int ax0 = cx0, ax1 = cx1 + 1, ay0 = y0 + cy0, ay1 = y0 + cy1 + 1;
            if ((double)(ax1 - ax0) * (ay1 - ay0) < 0.9 * w * (y1 - y0))
            {
                var aire = (int)(Math.Min(w, h) * 0.01);
                (x0, x1) = (Math.Max(0, ax0 - aire), Math.Min(w, ax1 + aire));
                (y0, y1) = (Math.Max(y0, ay0 - aire), Math.Min(y1, ay1 + aire));
                quitado.Add("fondo alrededor");
            }
        }
        var rect = new RectanguloPx(x0, y0, x1 - x0, y1 - y0);
        if (quitado.Count == 0 || !rect.RecortaAlgo(w, h) || (double)rect.Ancho * rect.Alto < AreaMinima * w * h)
            return null;
        return new RecorteDeCaptura(rect, quitado);
    }

    /// <summary>
    /// <paramref name="recorte"/> calculado en una copia de <paramref name="anchoChica"/> × <paramref name="altoChica"/>, llevado a la imagen
    /// de <paramref name="ancho"/> × <paramref name="alto"/>: hacia afuera, para no comerse nada por el redondeo.
    /// </summary>
    public static RectanguloPx Escalar(RectanguloPx recorte, int anchoChica, int altoChica, int ancho, int alto)
    {
        double fx = (double)ancho / anchoChica, fy = (double)alto / altoChica;
        int x0 = Math.Max(0, (int)Math.Floor(recorte.X * fx)), y0 = Math.Max(0, (int)Math.Floor(recorte.Y * fy));
        int x1 = Math.Min(ancho, (int)Math.Ceiling((recorte.X + recorte.Ancho) * fx)), y1 = Math.Min(alto, (int)Math.Ceiling((recorte.Y + recorte.Alto) * fy));
        return new RectanguloPx(x0, y0, x1 - x0, y1 - y0);
    }

    private static (int R, int G, int B) MedianaDeLaOrilla(ReadOnlySpan<byte> rgba, int w, int y0, int y1)
    {
        var r = new List<byte>();
        var g = new List<byte>();
        var b = new List<byte>();
        var puntos = new List<int>();
        for (var x = 0; x < w; x++)
        {
            puntos.Add(y0 * w + x);
            puntos.Add((y1 - 1) * w + x);
        }
        for (var y = y0; y < y1; y++)
        {
            puntos.Add(y * w);
            puntos.Add(y * w + w - 1);
        }
        foreach (var p in puntos)
        {
            r.Add(rgba[p * 4]);
            g.Add(rgba[p * 4 + 1]);
            b.Add(rgba[p * 4 + 2]);
        }
        static int Mediana(List<byte> v)
        {
            v.Sort();
            return v[v.Count / 2];
        }
        return (Mediana(r), Mediana(g), Mediana(b));
    }
}
