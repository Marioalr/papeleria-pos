namespace PapeleriaPos.Nucleo.Imagenes;

/// <summary>Por qué se sabe que es la foto de una hoja (docs/propuestas/mejorar-documentos.md, §2).</summary>
public enum CaminoDeLaMejora
{
    /// <summary>Camino A: una hoja clara, rectangular, con mesa en los cuatro lados.</summary>
    HojaConMesa,

    /// <summary>Camino B: sin orillas de hoja, pero papel con tinta en renglones y algún defecto de foto medido.</summary>
    PapelConTinta,
}

/// <summary>Lo que se midió mal en el papel de la foto: lo que se aclara.</summary>
[Flags]
public enum DefectosDeLaFoto
{
    Ninguno = 0,

    /// <summary>El papel cambia de brillo de una zona a otra.</summary>
    Sombra = 1,

    /// <summary>El papel salió oscuro.</summary>
    Oscura = 2,

    /// <summary>El papel salió de un color (luz amarilla, azulosa).</summary>
    Tono = 4,

    /// <summary>Grano de cámara o de poca luz.</summary>
    Grano = 8,
}

/// <summary>
/// La hoja en la imagen analizada: su centro y, ya derecha (después de girar <see cref="AnalisisDeFoto.Grados"/>), su ancho y su alto, en
/// píxeles de la imagen analizada.
/// </summary>
public readonly record struct HojaEnLaFoto(double CentroX, double CentroY, double Ancho, double Alto);

/// <summary>
/// Lo que hay que hacerle a la foto de una hoja: enderezarla <see cref="Grados"/> (a la derecha), girarla <see cref="Giro"/> (0, 90, 180 o
/// 270, a la derecha) para ponerla al derecho, recortarla a la <see cref="Hoja"/> si se encontró con mesa alrededor y aclararla si hay
/// <see cref="Defectos"/>. Las medidas son de la imagen analizada (<see cref="AnchoAnalizado"/> × <see cref="AltoAnalizado"/>).
/// </summary>
public sealed record AnalisisDeFoto(
    CaminoDeLaMejora Camino,
    double Grados,
    int Giro,
    HojaEnLaFoto? Hoja,
    DefectosDeLaFoto Defectos,
    int AnchoAnalizado,
    int AltoAnalizado)
{
    /// <summary>Para el registro y la ventanita: «enderezada −7°, girada 180°, recortada a la hoja, aclarada (sombra, grano)».</summary>
    public string Resumen
    {
        get
        {
            var partes = new List<string>();
            if (Grados != 0)
                partes.Add($"enderezada {Grados.ToString("+0.#;−0.#", System.Globalization.CultureInfo.InvariantCulture)}°");
            if (Giro != 0)
                partes.Add($"girada {Giro}°");
            if (Hoja is not null)
                partes.Add("recortada a la hoja");
            if (Defectos != DefectosDeLaFoto.Ninguno)
            {
                var cuales = new List<string>();
                if (Defectos.HasFlag(DefectosDeLaFoto.Sombra)) cuales.Add("sombra");
                if (Defectos.HasFlag(DefectosDeLaFoto.Oscura)) cuales.Add("oscura");
                if (Defectos.HasFlag(DefectosDeLaFoto.Tono)) cuales.Add("tono de la luz");
                if (Defectos.HasFlag(DefectosDeLaFoto.Grano)) cuales.Add("grano");
                partes.Add($"aclarada ({string.Join(", ", cuales)})");
            }
            return string.Join(", ", partes);
        }
    }
}

/// <summary>
/// «Mejorar documentos» (docs/propuestas/mejorar-documentos.md): decide, con cuidado, si una imagen es la foto de una hoja de papel y qué
/// le hace falta. Lo que no tiene evidencia de ser una hoja fotografiada no se toca (corrección C1 de la revisión); cada paso corre solo si
/// se midió que hace falta; el giro de 90 o 180 grados, solo con margen de confianza (C2); el recorte, solo con mesa en los cuatro lados (C3).
/// Aquí solo se mide, sobre una copia chica; dibujar a tamaño completo es de PapeleriaPos.Impresion.
/// </summary>
public static class MejoraDeDocumento
{
    /// <summary>Lado más largo de la copia que se analiza: los umbrales están pensados para eso.</summary>
    public const int LadoParaAnalizar = 1200;

    /// <summary>Hasta aquí se mejora (unos 200 MB de memoria); una foto más grande va como llegó, sin achicar.</summary>
    public const long PixelesMaximos = 25_000_000;

    /// <summary>Menos de esto no se endereza: girar vuelve a calcular todos los píxeles.</summary>
    public const double GradosMinimos = 0.5;

    /// <summary>A lo más esto se endereza por los renglones (sin orillas de hoja).</summary>
    public const double GradosMaximosPorElTexto = 12;

    /// <summary>
    /// Grano desde el que se suaviza: el percentil 25 de qué tanto cambia un píxel contra sus vecinos (con grano parejo de desviación σ,
    /// es más o menos un tercio de σ).
    /// </summary>
    public const double GranoMinimo = 1;

    /// <summary>Lado del pedazo a tamaño completo en el que se mide el grano.</summary>
    public const int LadoParaElGrano = 384;

    /// <summary>
    /// Qué hacerle a la foto en <paramref name="rgba"/> (RGBA, 4 bytes por píxel, renglón tras renglón; de a lo más
    /// <see cref="LadoParaAnalizar"/> de lado). <paramref name="grano"/> se mide aparte con <see cref="Grano"/>, a tamaño completo. Null si no
    /// hay evidencia de que sea la foto de una hoja o si no hay nada que hacerle: entonces va como llegó.
    /// </summary>
    public static AnalisisDeFoto? Analizar(ReadOnlySpan<byte> rgba, int ancho, int alto, double grano)
    {
        if (ancho < 64 || alto < 64 || rgba.Length < ancho * alto * 4 || CapturasDePantalla.PareceCaptura(ancho, alto))
            return null;
        int w = ancho, h = alto, n = w * h;
        var lum = new byte[n];
        for (var i = 0; i < n; i++)
            lum[i] = (byte)((rgba[i * 4] * 299 + rgba[i * 4 + 1] * 587 + rgba[i * 4 + 2] * 114) / 1000);
        var fondo = FondoLocal(lum, w, h);
        // Tinta: bastante más oscura que lo de alrededor (con sombra no sirve un umbral fijo). Papel: casi tan claro como lo de alrededor.
        var tinta = new bool[n];
        var papel = new bool[n];
        for (var i = 0; i < n; i++)
        {
            tinta[i] = lum[i] < fondo[i] * 0.7 && fondo[i] > 40;
            papel[i] = lum[i] >= fondo[i] * 0.85 && fondo[i] > 40;
        }

        // Camino A: la hoja con mesa alrededor.
        var hoja = HojaConMesa(rgba, lum, w, h, out var mascaraDeLaHoja, out var gradosDeLaHoja);
        CaminoDeLaMejora camino;
        double grados;
        bool[] region;
        if (hoja is not null)
        {
            camino = CaminoDeLaMejora.HojaConMesa;
            grados = gradosDeLaHoja;
            region = mascaraDeLaHoja!;
        }
        else
        {
            camino = CaminoDeLaMejora.PapelConTinta;
            region = new bool[n];
            Array.Fill(region, true);
            // Camino B: la mitad o más es papel de poco color, y entre el 2 y el 30 % es tinta.
            int cuantosPapel = 0, cuantaTinta = 0;
            var saturacion = new List<double>();
            for (var i = 0; i < n; i++)
            {
                if (tinta[i]) cuantaTinta++;
                if (!papel[i]) continue;
                cuantosPapel++;
                if (i % 7 == 0)
                {
                    int r = rgba[i * 4], g = rgba[i * 4 + 1], b = rgba[i * 4 + 2];
                    int max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
                    saturacion.Add(max == 0 ? 0 : (max - min) / (double)max);
                }
            }
            if (cuantosPapel < n * 0.5 || cuantaTinta < n * 0.02 || cuantaTinta > n * 0.3 || Mediana(saturacion) > 0.5)
                return null;
            grados = -GiroDeLosRenglones(tinta, region, w, h);
        }

        var defectos = Defectos(rgba, lum, papel, region, w, h, grano);
        // Las cuentas de la tinta, ya derecha.
        var (renglones, giro) = AlDerecho(tinta, region, w, h, -grados);
        if (Math.Abs(grados) < GradosMinimos)
            grados = 0;
        grados = Math.Round(grados, 2);
        // Corrección R1 de la revisión: un color, un gris o una textura de fondo puestos a propósito miden igual que «tono», «oscura» o
        // «grano». Sin orillas de hoja, solo una foto sale chueca o con luz dispareja: sin eso, es un diseño derecho y no se toca.
        if (camino == CaminoDeLaMejora.PapelConTinta
            && (renglones < 5 || defectos == DefectosDeLaFoto.Ninguno || (grados == 0 && !defectos.HasFlag(DefectosDeLaFoto.Sombra))))
            return null;
        // Y una «hoja» derecha, al derecho y sin defectos, a la que solo habría que recortarle lo de alrededor, es una composición digital
        // (una tarjeta blanca sobre un fondo de color, con el nombre del banco arriba): tampoco se toca.
        if (grados == 0 && giro == 0 && defectos == DefectosDeLaFoto.Ninguno)
            return null;
        return new AnalisisDeFoto(camino, grados, giro, hoja, defectos, w, h);
    }

    /// <summary>
    /// El grano de una foto: la mediana de qué tanto cambia cada píxel (su brillo) contra el promedio de sus 8 vecinos. Se mide a tamaño
    /// completo, en un pedazo del centro (<see cref="LadoParaElGrano"/>): achicada, el grano se pierde.
    /// </summary>
    public static double Grano(ReadOnlySpan<byte> rgba, int ancho, int alto)
    {
        if (ancho < 3 || alto < 3 || rgba.Length < ancho * alto * 4)
            return 0;
        // En cuartos de nivel. Se toma el percentil 25, no la mediana: un fondo con dibujo fino (el de seguridad de un acta, una trama)
        // cambia mucho junto a sus rayas pero nada entre ellas; el grano de la cámara está en todos lados.
        var conteo = new int[1024];
        var total = 0;
        for (var y = 1; y < alto - 1; y++)
            for (var x = 1; x < ancho - 1; x++)
            {
                double suma = 0;
                for (var dy = -1; dy <= 1; dy++)
                    for (var dx = -1; dx <= 1; dx++)
                        if (dx != 0 || dy != 0)
                            suma += Brillo(rgba, ((y + dy) * ancho + x + dx) * 4);
                var d = (int)Math.Min(1023, Math.Abs(Brillo(rgba, (y * ancho + x) * 4) - suma / 8) * 4);
                conteo[d]++;
                total++;
            }
        var acumulado = 0;
        for (var v = 0; v < conteo.Length; v++)
        {
            acumulado += conteo[v];
            if (acumulado * 4 >= total)
                return v / 4.0;
        }
        return 0;
    }

    private static double Brillo(ReadOnlySpan<byte> rgba, int i) => rgba[i] * 0.299 + rgba[i + 1] * 0.587 + rgba[i + 2] * 0.114;

    /// <summary>
    /// El «papel» de cada zona de un canal ya achicado (a 1/8): lo más claro en 7 × 7, difuminado. Para aclarar: cada píxel se divide entre
    /// el papel de su zona.
    /// </summary>
    public static float[] PapelDeCadaZona(byte[] canal, int ancho, int alto) =>
        Difuminar(Difuminar(Maximo(canal, ancho, alto, 3), ancho, alto, 2), ancho, alto, 2);

    /// <summary>Lo más claro alrededor de cada píxel (9 × 9), difuminado: el «papel» de esa zona.</summary>
    private static float[] FondoLocal(byte[] lum, int w, int h)
    {
        var maximo = Maximo(lum, w, h, 4);
        return Difuminar(maximo, w, h, 8);
    }

    private static float[] Maximo(byte[] v, int w, int h, int radio)
    {
        var temp = new byte[w * h];
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                byte m = 0;
                for (int xx = Math.Max(0, x - radio), fin = Math.Min(w - 1, x + radio); xx <= fin; xx++)
                    m = Math.Max(m, v[y * w + xx]);
                temp[y * w + x] = m;
            }
        var salida = new float[w * h];
        for (var x = 0; x < w; x++)
            for (var y = 0; y < h; y++)
            {
                byte m = 0;
                for (int yy = Math.Max(0, y - radio), fin = Math.Min(h - 1, y + radio); yy <= fin; yy++)
                    m = Math.Max(m, temp[yy * w + x]);
                salida[y * w + x] = m;
            }
        return salida;
    }

    /// <summary>Promedio en un cuadro de (2·radio + 1) de lado, con sumas corridas.</summary>
    private static float[] Difuminar(float[] v, int w, int h, int radio)
    {
        var temp = new float[w * h];
        for (var y = 0; y < h; y++)
        {
            double suma = 0;
            int cuantos = 0;
            for (var x = 0; x < Math.Min(w, radio + 1); x++) { suma += v[y * w + x]; cuantos++; }
            for (var x = 0; x < w; x++)
            {
                temp[y * w + x] = (float)(suma / cuantos);
                if (x + radio + 1 < w) { suma += v[y * w + x + radio + 1]; cuantos++; }
                if (x - radio >= 0) { suma -= v[y * w + x - radio]; cuantos--; }
            }
        }
        var salida = new float[w * h];
        for (var x = 0; x < w; x++)
        {
            double suma = 0;
            int cuantos = 0;
            for (var y = 0; y < Math.Min(h, radio + 1); y++) { suma += temp[y * w + x]; cuantos++; }
            for (var y = 0; y < h; y++)
            {
                salida[y * w + x] = (float)(suma / cuantos);
                if (y + radio + 1 < h) { suma += temp[(y + radio + 1) * w + x]; cuantos++; }
                if (y - radio >= 0) { suma -= temp[(y - radio) * w + x]; cuantos--; }
            }
        }
        return salida;
    }

    // ---------------------------------------------------------------------------------------------------------------- Camino A: la hoja

    /// <summary>
    /// La hoja con mesa alrededor (§2, camino A): la mancha clara más grande, con lo que encierra rellenado; del 15 al 92 % de la foto; que
    /// llene al menos el 85 % de su rectángulo; sin tocar las orillas de la foto; y con mesa justo afuera de cada lado. Si algo que no es mesa
    /// la toca (un encabezado de color), no se sabe dónde termina la hoja: null (corrección C3a).
    /// </summary>
    private static HojaEnLaFoto? HojaConMesa(ReadOnlySpan<byte> rgba, byte[] lum, int w, int h, out bool[]? mascara, out double grados)
    {
        mascara = null;
        grados = 0;
        int n = w * h;
        var umbral = Otsu(lum);
        var claro = new bool[n];
        for (var i = 0; i < n; i++)
            claro[i] = lum[i] > umbral;
        var mancha = MayorMancha(claro, w, h);
        if (mancha is null)
            return null;
        RellenarHoyos(mancha, w, h);
        var cuantos = 0;
        for (var i = 0; i < n; i++)
            if (mancha[i]) cuantos++;
        if (cuantos < n * 0.15 || cuantos > n * 0.92)
            return null;

        // La orilla de la mancha y el rectángulo más chico que la encierra.
        var orilla = new List<(double X, double Y)>();
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                var i = y * w + x;
                if (mancha[i] && (x == 0 || y == 0 || x == w - 1 || y == h - 1 || !mancha[i - 1] || !mancha[i + 1] || !mancha[i - w] || !mancha[i + w]))
                    orilla.Add((x, y));
            }
        var (theta, u0, u1, v0, v1) = RectanguloMasChico(orilla);
        var area = (u1 - u0) * (v1 - v0);
        if (area <= 0 || cuantos / area < 0.85)
            return null;
        double c = Math.Cos(theta * Math.PI / 180), s = Math.Sin(theta * Math.PI / 180);
        (double X, double Y) Punto(double u, double v) => (u * c - v * s, u * s + v * c);

        // Sin tocar las orillas de la foto.
        var aire = Math.Min(w, h) * 0.01;
        foreach (var (u, v) in new[] { (u0, v0), (u1, v0), (u0, v1), (u1, v1) })
        {
            var (x, y) = Punto(u, v);
            if (x < aire || y < aire || x > w - 1 - aire || y > h - 1 - aire)
                return null;
        }

        // La mesa: el color típico de la orilla de la foto. El papel: el de la mancha.
        var mesa = ColorMediano(rgba, w, h, (x, y) => x < w * 0.02 || y < h * 0.02 || x >= w * 0.98 || y >= h * 0.98);
        var papel = ColorMediano(rgba, w, h, (x, y) => mancha[y * w + x] && lum[y * w + x] > umbral);
        var brilloDelPapel = papel.R * 0.299 + papel.G * 0.587 + papel.B * 0.114;
        // Justo afuera de cada lado (del 1.5 al 3 % de la foto), ¿hay mesa? Mismo tono (proporción de colores) y más oscuro que el papel.
        var lejos = new[] { Math.Min(w, h) * 0.015, Math.Min(w, h) * 0.022, Math.Min(w, h) * 0.03 };
        var lados = new (Func<double, double, (double, double)> Afuera, bool)[]
        {
            ((t, d) => (u0 + (u1 - u0) * t, v0 - d), true),
            ((t, d) => (u0 + (u1 - u0) * t, v1 + d), true),
            ((t, d) => (u0 - d, v0 + (v1 - v0) * t), true),
            ((t, d) => (u1 + d, v0 + (v1 - v0) * t), true),
        };
        foreach (var (afuera, _) in lados)
        {
            var muestras = new List<(int R, int G, int B)>();
            for (var k = 1; k < 20; k++)
                foreach (var d in lejos)
                {
                    var (u, v) = afuera(k / 20.0, d);
                    var (x, y) = Punto(u, v);
                    int xi = (int)Math.Round(x), yi = (int)Math.Round(y);
                    if (xi < 0 || yi < 0 || xi >= w || yi >= h)
                        continue;
                    var i = (yi * w + xi) * 4;
                    muestras.Add((rgba[i], rgba[i + 1], rgba[i + 2]));
                }
            if (muestras.Count < 10)
                return null;
            var lado = (R: Mediana(muestras.Select(m => (double)m.R).ToList()), G: Mediana(muestras.Select(m => (double)m.G).ToList()),
                B: Mediana(muestras.Select(m => (double)m.B).ToList()));
            var brilloDelLado = lado.R * 0.299 + lado.G * 0.587 + lado.B * 0.114;
            if (brilloDelLado > brilloDelPapel - 25 || DistanciaDeTono(lado, mesa) > 0.06)
                return null;
        }

        // La hoja, un poquito hacia adentro para no dejar orilla de mesa.
        var adentro = Math.Max(w, h) * 0.004;
        var (cx, cy) = Punto((u0 + u1) / 2, (v0 + v1) / 2);
        mascara = mancha;
        grados = -theta;
        return new HojaEnLaFoto(cx, cy, Math.Max(1, u1 - u0 - 2 * adentro), Math.Max(1, v1 - v0 - 2 * adentro));
    }

    /// <summary>El giro (−45 a 45 grados, a la derecha) del rectángulo de menor área que encierra los puntos, y sus límites en ese giro.</summary>
    private static (double Theta, double U0, double U1, double V0, double V1) RectanguloMasChico(List<(double X, double Y)> puntos)
    {
        (double, double, double, double, double) Medir(double theta)
        {
            double c = Math.Cos(theta * Math.PI / 180), s = Math.Sin(theta * Math.PI / 180);
            double u0 = double.MaxValue, u1 = double.MinValue, v0 = double.MaxValue, v1 = double.MinValue;
            foreach (var (x, y) in puntos)
            {
                double u = x * c + y * s, v = -x * s + y * c;
                u0 = Math.Min(u0, u); u1 = Math.Max(u1, u); v0 = Math.Min(v0, v); v1 = Math.Max(v1, v);
            }
            return (theta, u0, u1, v0, v1);
        }
        var mejor = Medir(0);
        double Area((double T, double U0, double U1, double V0, double V1) r) => (r.U1 - r.U0) * (r.V1 - r.V0);
        for (var t = -45.0; t < 45; t += 0.25)
            if (Medir(t) is var r && Area(r) < Area(mejor))
                mejor = r;
        var centro = mejor.Item1;
        for (var t = centro - 0.25; t <= centro + 0.25; t += 0.05)
            if (Medir(t) is var r && Area(r) < Area(mejor))
                mejor = r;
        return mejor;
    }

    private static double DistanciaDeTono((double R, double G, double B) a, (double R, double G, double B) b)
    {
        double sa = Math.Max(1, a.R + a.G + a.B), sb = Math.Max(1, b.R + b.G + b.B);
        return Math.Max(Math.Abs(a.R / sa - b.R / sb), Math.Max(Math.Abs(a.G / sa - b.G / sb), Math.Abs(a.B / sa - b.B / sb)));
    }

    private static (double R, double G, double B) ColorMediano(ReadOnlySpan<byte> rgba, int w, int h, Func<int, int, bool> donde)
    {
        var r = new int[256];
        var g = new int[256];
        var b = new int[256];
        var total = 0;
        for (var y = 0; y < h; y += 2)
            for (var x = 0; x < w; x += 2)
                if (donde(x, y))
                {
                    var i = (y * w + x) * 4;
                    r[rgba[i]]++; g[rgba[i + 1]]++; b[rgba[i + 2]]++;
                    total++;
                }
        return (MedianaDeConteo(r, total), MedianaDeConteo(g, total), MedianaDeConteo(b, total));
    }

    private static double MedianaDeConteo(int[] conteo, int total)
    {
        if (total == 0)
            return 0;
        var acumulado = 0;
        for (var v = 0; v < conteo.Length; v++)
        {
            acumulado += conteo[v];
            if (acumulado * 2 >= total)
                return v;
        }
        return conteo.Length - 1;
    }

    private static int Otsu(byte[] v)
    {
        var conteo = new double[256];
        foreach (var x in v)
            conteo[x]++;
        double total = v.Length, sumaTotal = 0;
        for (var i = 0; i < 256; i++)
            sumaTotal += i * conteo[i];
        double peso = 0, suma = 0, mejor = -1;
        var umbral = 128;
        for (var i = 0; i < 256; i++)
        {
            peso += conteo[i];
            if (peso == 0 || peso == total)
                continue;
            suma += i * conteo[i];
            double m0 = suma / peso, m1 = (sumaTotal - suma) / (total - peso);
            var entre = peso * (total - peso) * (m0 - m1) * (m0 - m1);
            if (entre > mejor)
            {
                mejor = entre;
                umbral = i;
            }
        }
        return umbral;
    }

    /// <summary>La mancha (4 vecinos) más grande de <paramref name="m"/>.</summary>
    private static bool[]? MayorMancha(bool[] m, int w, int h)
    {
        var etiqueta = new int[w * h];
        var cola = new int[w * h];
        int mejor = 0, mejorCuantos = 0, actual = 0;
        for (var inicio = 0; inicio < m.Length; inicio++)
        {
            if (!m[inicio] || etiqueta[inicio] != 0)
                continue;
            actual++;
            int cabeza = 0, fin = 0;
            cola[fin++] = inicio;
            etiqueta[inicio] = actual;
            while (cabeza < fin)
            {
                var i = cola[cabeza++];
                int x = i % w, y = i / w;
                if (x > 0 && m[i - 1] && etiqueta[i - 1] == 0) { etiqueta[i - 1] = actual; cola[fin++] = i - 1; }
                if (x < w - 1 && m[i + 1] && etiqueta[i + 1] == 0) { etiqueta[i + 1] = actual; cola[fin++] = i + 1; }
                if (y > 0 && m[i - w] && etiqueta[i - w] == 0) { etiqueta[i - w] = actual; cola[fin++] = i - w; }
                if (y < h - 1 && m[i + w] && etiqueta[i + w] == 0) { etiqueta[i + w] = actual; cola[fin++] = i + w; }
            }
            if (fin > mejorCuantos)
            {
                mejorCuantos = fin;
                mejor = actual;
            }
        }
        if (mejor == 0)
            return null;
        var salida = new bool[w * h];
        for (var i = 0; i < salida.Length; i++)
            salida[i] = etiqueta[i] == mejor;
        return salida;
    }

    /// <summary>Lo que la mancha encierra (las letras dentro de la hoja) pasa a ser de ella.</summary>
    private static void RellenarHoyos(bool[] m, int w, int h)
    {
        var fuera = new bool[w * h];
        var cola = new int[w * h];
        int cabeza = 0, fin = 0;
        void Meter(int i)
        {
            if (!m[i] && !fuera[i]) { fuera[i] = true; cola[fin++] = i; }
        }
        for (var x = 0; x < w; x++) { Meter(x); Meter((h - 1) * w + x); }
        for (var y = 0; y < h; y++) { Meter(y * w); Meter(y * w + w - 1); }
        while (cabeza < fin)
        {
            var i = cola[cabeza++];
            int x = i % w, y = i / w;
            if (x > 0) Meter(i - 1);
            if (x < w - 1) Meter(i + 1);
            if (y > 0) Meter(i - w);
            if (y < h - 1) Meter(i + w);
        }
        for (var i = 0; i < m.Length; i++)
            if (!fuera[i]) m[i] = true;
    }

    // ------------------------------------------------------------------------------------------------------------- Camino B y el texto

    /// <summary>Puntos de tinta dentro de la región (a lo más unos 40 mil, parejos).</summary>
    private static List<(int X, int Y)> PuntosDeTinta(bool[] tinta, bool[] region, int w, int h)
    {
        var cuantos = 0;
        for (var i = 0; i < tinta.Length; i++)
            if (tinta[i] && region[i]) cuantos++;
        var paso = Math.Max(1, cuantos / 40_000);
        var puntos = new List<(int, int)>(Math.Min(cuantos, 40_000) + 1);
        var k = 0;
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                var i = y * w + x;
                if (tinta[i] && region[i] && k++ % paso == 0)
                    puntos.Add((x, y));
            }
        return puntos;
    }

    /// <summary>El giro (−12 a 12 grados, a la derecha) de los renglones: el que deja más marcado el perfil por renglón.</summary>
    private static double GiroDeLosRenglones(bool[] tinta, bool[] region, int w, int h)
    {
        var puntos = PuntosDeTinta(tinta, region, w, h);
        if (puntos.Count < 200)
            return 0;
        double Marcado(double theta)
        {
            double c = Math.Cos(theta * Math.PI / 180), s = Math.Sin(theta * Math.PI / 180);
            var desde = -(w + h);
            var perfil = new int[3 * (w + h)];
            foreach (var (x, y) in puntos)
                perfil[(int)Math.Round(-x * s + y * c) - desde]++;
            double suma = 0, cuadrados = 0;
            foreach (var p in perfil) { suma += p; cuadrados += (double)p * p; }
            return cuadrados / perfil.Length - (suma / perfil.Length) * (suma / perfil.Length);
        }
        double mejor = 0, mejorMarcado = Marcado(0);
        for (var t = -GradosMaximosPorElTexto; t <= GradosMaximosPorElTexto; t += 0.25)
            if (Marcado(t) is var m && m > mejorMarcado)
            {
                mejorMarcado = m;
                mejor = t;
            }
        return mejor;
    }

    /// <summary>
    /// Cuántos renglones hay y el giro (0, 90, 180 o 270, a la derecha) que pone el texto al derecho, ya enderezado <paramref name="theta"/>
    /// (la dirección de los renglones). Solo con margen de confianza (corrección C2): de lado, si las rayas de los renglones marcan al menos
    /// 1.3 veces más en una dirección; de cabeza, si coinciden dos señales (la orilla izquierda pareja y la tinta arriba del renglón). Si no,
    /// 0: se queda como llegó.
    /// </summary>
    private static (int Renglones, int Giro) AlDerecho(bool[] tinta, bool[] region, int w, int h, double theta)
    {
        var puntos = PuntosDeTinta(tinta, region, w, h);
        if (puntos.Count < 200)
            return (0, 0);
        double c = Math.Cos(theta * Math.PI / 180), s = Math.Sin(theta * Math.PI / 180);
        var girados = puntos.Select(p => (U: p.X * c + p.Y * s, V: -p.X * s + p.Y * c)).ToList();
        double u0 = girados.Min(p => p.U), v0 = girados.Min(p => p.V);
        int gw = (int)Math.Ceiling(girados.Max(p => p.U) - u0) + 1, gh = (int)Math.Ceiling(girados.Max(p => p.V) - v0) + 1;
        // La tinta de verdad (no muestreada) para las cuentas finas: se vuelve a poner cada píxel de tinta de la región.
        var rejilla = new bool[gw * gh];
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                var i = y * w + x;
                if (!tinta[i] || !region[i]) continue;
                int gu = (int)Math.Round(x * c + y * s - u0), gv = (int)Math.Round(-x * s + y * c - v0);
                if (gu >= 0 && gv >= 0 && gu < gw && gv < gh)
                    rejilla[gv * gw + gu] = true;
            }
        double MarcadoDe(int[] perfil)
        {
            double suma = 0, cuadrados = 0;
            foreach (var p in perfil) { suma += p; cuadrados += (double)p * p; }
            var media = suma / perfil.Length;
            return media == 0 ? 0 : Math.Sqrt(Math.Max(0, cuadrados / perfil.Length - media * media)) / media;
        }
        var porRenglon = new int[gh];
        var porColumna = new int[gw];
        for (var y = 0; y < gh; y++)
            for (var x = 0; x < gw; x++)
                if (rejilla[y * gw + x]) { porRenglon[y]++; porColumna[x]++; }
        double aLoAncho = MarcadoDe(porRenglon), aLoAlto = MarcadoDe(porColumna);
        if (aLoAncho >= aLoAlto * 1.3)
        {
            var (renglones, veredicto) = Veredicto(rejilla, gw, gh);
            return (renglones, veredicto == Sentido.DeCabeza ? 180 : 0);
        }
        if (aLoAlto >= aLoAncho * 1.3)
        {
            // De lado: girada 90° a la derecha, los renglones quedan a lo ancho; ahí se ve si quedó al derecho o de cabeza.
            var girada = new bool[gw * gh];
            for (var y = 0; y < gh; y++)
                for (var x = 0; x < gw; x++)
                    if (rejilla[y * gw + x])
                        girada[x * gh + (gh - 1 - y)] = true;
            var (renglones, veredicto) = Veredicto(girada, gh, gw);
            return (renglones, veredicto switch { Sentido.Derecho => 90, Sentido.DeCabeza => 270, _ => 0 });
        }
        return (0, 0);
    }

    private enum Sentido
    {
        NoSe,
        Derecho,
        DeCabeza,
    }

    /// <summary>
    /// Con los renglones a lo ancho: ¿al derecho o de cabeza? Solo si están de acuerdo la orilla (alineado a la izquierda: los renglones
    /// empiezan parejo y terminan disparejo) y la tinta arriba y abajo del cuerpo de la letra (en letra latina hay más arriba: mayúsculas,
    /// b, d, f, h, k, l, t; que abajo: g, j, p, q, y). Con 8 renglones o más.
    /// </summary>
    private static (int Renglones, Sentido Sentido) Veredicto(bool[] rejilla, int w, int h)
    {
        var porRenglon = new int[h];
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
                if (rejilla[y * w + x]) porRenglon[y]++;
        var minimo = Math.Max(2, w * 0.01);
        var empiezan = new List<double>();
        var terminan = new List<double>();
        double arriba = 0, abajo = 0;
        var renglones = 0;
        for (var y = 0; y < h;)
        {
            if (porRenglon[y] <= minimo) { y++; continue; }
            var y1 = y;
            while (y1 < h && porRenglon[y1] > minimo) y1++;
            if (y1 - y >= 3)
            {
                renglones++;
                int primero = w, ultimo = -1, pico = 0;
                for (var yy = y; yy < y1; yy++)
                {
                    pico = Math.Max(pico, porRenglon[yy]);
                    for (var x = 0; x < w; x++)
                        if (rejilla[yy * w + x]) { primero = Math.Min(primero, x); ultimo = Math.Max(ultimo, x); }
                }
                empiezan.Add(primero);
                terminan.Add(ultimo);
                // El cuerpo de la letra: los renglones de píxeles con al menos la mitad del pico.
                int c0 = y, c1 = y1 - 1;
                while (c0 < y1 && porRenglon[c0] < pico * 0.5) c0++;
                while (c1 > c0 && porRenglon[c1] < pico * 0.5) c1--;
                for (var yy = y; yy < c0; yy++) arriba += porRenglon[yy];
                for (var yy = c1 + 1; yy < y1; yy++) abajo += porRenglon[yy];
            }
            y = y1;
        }
        if (renglones < 8)
            return (renglones, Sentido.NoSe);
        double de = Desviacion(empiezan), dt = Desviacion(terminan);
        var orilla = dt >= de * 1.6 ? Sentido.Derecho : de >= dt * 1.6 ? Sentido.DeCabeza : Sentido.NoSe;
        var letra = arriba >= abajo * 1.25 && arriba > 0 ? Sentido.Derecho : abajo >= arriba * 1.25 && abajo > 0 ? Sentido.DeCabeza : Sentido.NoSe;
        return (renglones, orilla == letra ? orilla : Sentido.NoSe);
    }

    private static double Desviacion(List<double> v)
    {
        var media = v.Average();
        return Math.Sqrt(v.Sum(x => (x - media) * (x - media)) / v.Count);
    }

    private static double Mediana(List<double> v)
    {
        if (v.Count == 0)
            return 0;
        v.Sort();
        return v[v.Count / 2];
    }

    // --------------------------------------------------------------------------------------------------------------------- Defectos

    /// <summary>
    /// Lo que hay que aclarar, medido solo en el papel de la región (dentro de la hoja; corrección C3b): sombra (el brillo del papel cambia
    /// más de 25 de una zona a otra), oscura (el papel por debajo de 200), tono (los colores del papel separados más de 20, y no es papel
    /// blanco) y grano.
    /// </summary>
    private static DefectosDeLaFoto Defectos(ReadOnlySpan<byte> rgba, byte[] lum, bool[] papel, bool[] region, int w, int h, double grano)
    {
        var defectos = DefectosDeLaFoto.Ninguno;
        var brillos = new List<double>();
        var r = new List<double>();
        var g = new List<double>();
        var b = new List<double>();
        const int Celdas = 8;
        var porCelda = new List<double>[Celdas * Celdas];
        var regionPorCelda = new int[Celdas * Celdas];
        for (var k = 0; k < porCelda.Length; k++) porCelda[k] = [];
        // El tono típico del papel (la proporción de sus colores): lo que tiene otro tono (un encabezado azul, un recuadro de foto, los
        // círculos de un dibujo) no es papel, aunque sea claro, y no cuenta para la sombra ni lo demás.
        var tonos = new List<double>[3] { [], [], [] };
        for (var y = 0; y < h; y += 4)
            for (var x = 0; x < w; x += 4)
            {
                var i = y * w + x;
                if (!region[i] || !papel[i]) continue;
                double suma = Math.Max(1, rgba[i * 4] + rgba[i * 4 + 1] + rgba[i * 4 + 2]);
                for (var c = 0; c < 3; c++) tonos[c].Add(rgba[i * 4 + c] / suma);
            }
        if (tonos[0].Count == 0)
            return defectos;
        var tono = new[] { Mediana(tonos[0]), Mediana(tonos[1]), Mediana(tonos[2]) };
        for (var y = 0; y < h; y += 2)
            for (var x = 0; x < w; x += 2)
            {
                var i = y * w + x;
                if (!region[i]) continue;
                var celda = Math.Min(Celdas - 1, y * Celdas / h) * Celdas + Math.Min(Celdas - 1, x * Celdas / w);
                regionPorCelda[celda]++;
                if (!papel[i]) continue;
                double suma = Math.Max(1, rgba[i * 4] + rgba[i * 4 + 1] + rgba[i * 4 + 2]);
                if (Math.Abs(rgba[i * 4] / suma - tono[0]) > 0.04 || Math.Abs(rgba[i * 4 + 1] / suma - tono[1]) > 0.04
                    || Math.Abs(rgba[i * 4 + 2] / suma - tono[2]) > 0.04)
                    continue;
                brillos.Add(lum[i]);
                r.Add(rgba[i * 4]); g.Add(rgba[i * 4 + 1]); b.Add(rgba[i * 4 + 2]);
                porCelda[celda].Add(lum[i]);
            }
        if (brillos.Count == 0)
            return defectos;
        var brillo = Mediana(brillos);
        if (brillo < 200)
            defectos |= DefectosDeLaFoto.Oscura;
        double mr = Mediana(r), mg = Mediana(g), mb = Mediana(b);
        if (Math.Max(mr, Math.Max(mg, mb)) - Math.Min(mr, Math.Min(mg, mb)) > 20 && brillo < 225)
            defectos |= DefectosDeLaFoto.Tono;
        var celdas = new List<double>();
        for (var k = 0; k < porCelda.Length; k++)
            if (regionPorCelda[k] > 0 && porCelda[k].Count >= regionPorCelda[k] * 0.2)
                celdas.Add(Mediana(porCelda[k]));
        if (celdas.Count >= 4)
        {
            celdas.Sort();
            if (celdas[(int)(celdas.Count * 0.9)] - celdas[(int)(celdas.Count * 0.1)] > 25)
                defectos |= DefectosDeLaFoto.Sombra;
        }
        if (grano >= GranoMinimo)
            defectos |= DefectosDeLaFoto.Grano;
        return defectos;
    }
}
