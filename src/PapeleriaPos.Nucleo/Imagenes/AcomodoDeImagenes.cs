namespace PapeleriaPos.Nucleo.Imagenes;

/// <summary>Cómo se dice el tamaño en «Juntar imágenes para Word» (docs/propuestas/juntar-imagenes.md).</summary>
public enum ModoDelTamano
{
    /// <summary>Todas del mismo alto, en cm; el ancho sale de cada una. El que más se usa.</summary>
    Alto,

    /// <summary>Todas del mismo ancho, en cm; el alto sale de cada una.</summary>
    Ancho,

    /// <summary>El alto más grande con el que caben todas en tantas hojas.</summary>
    EnHojas,

    /// <summary>
    /// Tantas por hoja (1 es la hoja completa), lo más grandes que dejan los márgenes; con «Girar», la que sale más grande girada se gira
    /// (el dueño, 2026-11-29). Va al final: así se guarda en los ajustes.
    /// </summary>
    PorHoja,

    /// <summary>
    /// Todas de ese alto y ese ancho, en cm: quedan justo de esa medida aunque se deformen (el dueño, 2026-12-09: en «Medidas» se escribe
    /// el alto, el ancho o los dos; con uno solo no se deforman, y es <see cref="Alto"/> o <see cref="Ancho"/>). Va al final, como
    /// <see cref="PorHoja"/>.
    /// </summary>
    AltoYAncho,
}

public enum TamanoDeHoja
{
    Carta,
    Oficio,
    A4,
}

/// <summary>Una hoja de Word, en centímetros: su tamaño y sus márgenes.</summary>
public sealed record Hoja(double Ancho, double Alto, double Arriba, double Abajo, double Izquierda, double Derecha)
{
    /// <summary>Lo que trae un documento nuevo de Word en español: carta, 2.5 cm arriba y abajo, 3 cm a los lados.</summary>
    public static Hoja Carta { get; } = De(TamanoDeHoja.Carta, horizontal: false, 2.5, 2.5, 3, 3);

    public static Hoja De(TamanoDeHoja tamano, bool horizontal, double arriba, double abajo, double izquierda, double derecha)
    {
        var (ancho, alto) = tamano switch
        {
            TamanoDeHoja.Oficio => (21.59, 34.0),
            TamanoDeHoja.A4 => (21.0, 29.7),
            _ => (21.59, 27.94),
        };
        if (horizontal)
            (ancho, alto) = (alto, ancho);
        return new Hoja(ancho, alto, Math.Max(0, arriba), Math.Max(0, abajo), Math.Max(0, izquierda), Math.Max(0, derecha));
    }

    /// <summary>Lo que queda entre los márgenes (al menos 1 cm, aunque los márgenes no dejen nada).</summary>
    public double AnchoUtil => Math.Max(1, Ancho - Izquierda - Derecha);

    public double AltoUtil => Math.Max(1, Alto - Arriba - Abajo);
}

/// <summary>Una imagen por acomodar: sus píxeles como se van a ver (ya girada, si se giró).</summary>
public sealed record ImagenPorAcomodar(int AnchoPx, int AltoPx)
{
    /// <summary>Ancho ÷ alto.</summary>
    public double Proporcion => AltoPx <= 0 ? 1 : (double)Math.Max(1, AnchoPx) / AltoPx;
}

/// <summary>Dónde queda una imagen: en qué hoja y renglón, su lugar y su tamaño dentro de lo útil de la hoja (cm).</summary>
/// <param name="PuntosPorPulgada">Los píxeles que le tocan a cada pulgada impresa: abajo de 150 se ve borrosa.</param>
/// <param name="Achicada">No cabía a lo ancho (o a lo alto) de la hoja con el tamaño pedido: se achicó a lo que da la hoja.</param>
/// <param name="Girada">En «Por hoja» con «Girar»: va un cuarto de vuelta más que como se ve, porque así sale más grande.</param>
/// <param name="Deformada">Con el alto y el ancho: su proporción cambia más de <see cref="AcomodoDeImagenes.DeformadaDesde"/>.</param>
public sealed record PiezaAcomodada(int Indice, int HojaNumero, int Renglon, double X, double Y, double Ancho, double Alto, double PuntosPorPulgada, bool Achicada,
    bool Girada = false, bool Deformada = false)
{
    public bool Borrosa => PuntosPorPulgada < AcomodoDeImagenes.Borrosa;

    public bool MuyBorrosa => PuntosPorPulgada < AcomodoDeImagenes.MuyBorrosa;
}

/// <summary>Cómo quedaron todas.</summary>
/// <param name="Piezas">En el orden de las imágenes.</param>
/// <param name="Hojas">Cuántas hojas salen (al menos 1).</param>
/// <param name="AltoCalculado">En «En hojas», el alto que salió (cm); en los otros modos, null.</param>
/// <param name="NoCaben">En «En hojas»: ni con el alto más chico caben en esas hojas.</param>
/// <param name="LlenadoDeLaUltima">Qué tanto de lo alto de la última hoja se usa (0 a 1).</param>
public sealed record Acomodo(IReadOnlyList<PiezaAcomodada> Piezas, int Hojas, double? AltoCalculado, bool NoCaben, double LlenadoDeLaUltima)
{
    /// <summary>«Por hoja»: cada hoja empieza con salto de página en Word, para que no se suban las de la siguiente.</summary>
    public bool SaltoEnCadaHoja { get; init; }

    /// <summary>Las piezas de cada renglón, en orden: cada renglón va a Word como un párrafo.</summary>
    public IReadOnlyList<IReadOnlyList<PiezaAcomodada>> Renglones() =>
        Piezas.GroupBy(p => p.Renglon).OrderBy(g => g.Key).Select(g => (IReadOnlyList<PiezaAcomodada>)g.ToList()).ToList();
}

/// <summary>
/// El acomodo de «Juntar imágenes para Word»: las imágenes en renglones, de izquierda a derecha, en el orden en que se juntaron, y a la
/// siguiente hoja cuando ya no cabe un renglón. Es lo mismo que hace Word con imágenes en línea: cada renglón va como un párrafo, con la
/// separación entre imágenes y debajo de cada renglón. Lo que se ve en la ventanita y lo que se pega salen de aquí.
/// </summary>
public static class AcomodoDeImagenes
{
    /// <summary>Puntos por pulgada abajo de los cuales una imagen se ve borrosa al imprimirla.</summary>
    public const double Borrosa = 150;

    /// <summary>Con el alto y el ancho, una que cambia de proporción más que esto (2 %) cuenta como deformada; menos no se nota.</summary>
    public const double DeformadaDesde = 0.02;

    /// <summary>Abajo de esto se ve muy mal (el aviso va en rojo).</summary>
    public const double MuyBorrosa = 100;

    /// <summary>
    /// Lo que Word deja de más bajo cada renglón de imágenes en línea (el renglón lleva letra de 1 punto: queda casi nada). Se cuenta para
    /// que «En hojas» no se pase por poco.
    /// </summary>
    public const double HolguraPorRenglon = 0.05;

    /// <summary>El alto más chico que se prueba en «En hojas».</summary>
    public const double AltoMinimo = 0.5;

    /// <summary>
    /// Acomoda las imágenes. <paramref name="valor"/> son cm en Alto y Ancho, y hojas en «En hojas» (se redondea; al menos 1). Sin
    /// imágenes o con un valor que no sirve (0, negativo), null.
    /// </summary>
    /// <remarks>En «Por hoja» y hoja completa también null si con esa separación y márgenes no cabe ninguna cuadrícula.</remarks>
    /// <param name="girar">En «Por hoja» y en «En hojas» con hoja completa: girar las que así salen más grandes.</param>
    /// <param name="hojaCompleta">
    /// En «En hojas»: en vez de todas del mismo alto en renglones, se reparten parejas en las hojas y cada una ocupa lo más que puede de su
    /// lugar, como en «Por hoja» (el dueño, 2026-11-29).
    /// </param>
    /// <param name="ancho">En <see cref="ModoDelTamano.AltoYAncho"/>, el ancho en cm (<paramref name="valor"/> es el alto); sin él, null.</param>
    public static Acomodo? Acomodar(IReadOnlyList<ImagenPorAcomodar> imagenes, Hoja hoja, ModoDelTamano modo, double valor, double separacion,
        bool girar = false, bool hojaCompleta = false, double? ancho = null)
    {
        if (imagenes.Count == 0 || double.IsNaN(valor) || valor <= 0)
            return null;
        separacion = Math.Max(0, separacion);
        if (modo == ModoDelTamano.AltoYAncho)
        {
            if (ancho is not { } a || double.IsNaN(a) || a <= 0)
                return null;
            return EnRenglones(imagenes, hoja, modo, valor, separacion, altoCalculado: null, noCaben: false, anchoPedido: a);
        }
        var numero = Math.Max(1, (int)Math.Round(valor, MidpointRounding.AwayFromZero));
        if (modo == ModoDelTamano.PorHoja)
        {
            numero = Math.Min(numero, imagenes.Count);
            var grupos = Enumerable.Repeat(numero, imagenes.Count / numero).ToList();
            if (imagenes.Count % numero > 0)
                grupos.Add(imagenes.Count % numero);
            return PorHoja(imagenes, hoja, grupos, separacion, girar);
        }
        if (modo == ModoDelTamano.EnHojas && hojaCompleta)
        {
            // Parejas: 7 en 3 hojas son 3, 2 y 2.
            var enCuantas = Math.Min(numero, imagenes.Count);
            var grupos = Enumerable.Range(0, enCuantas).Select(h => imagenes.Count / enCuantas + (h < imagenes.Count % enCuantas ? 1 : 0)).ToList();
            return PorHoja(imagenes, hoja, grupos, separacion, girar);
        }
        if (modo != ModoDelTamano.EnHojas)
            return EnRenglones(imagenes, hoja, modo, valor, separacion, altoCalculado: null, noCaben: false);
        var hojas = Math.Max(1, (int)Math.Round(valor, MidpointRounding.AwayFromZero));
        if (EnRenglones(imagenes, hoja, ModoDelTamano.Alto, AltoMinimo, separacion, null, false).Hojas > hojas)
            return EnRenglones(imagenes, hoja, ModoDelTamano.Alto, AltoMinimo, separacion, AltoMinimo, noCaben: true);
        // El alto más grande con el que caben: más alto, más hojas (casi siempre; donde no, se queda con uno que sí cabe).
        double bajo = AltoMinimo, alto = hoja.AltoUtil;
        for (var i = 0; i < 40; i++)
        {
            var medio = (bajo + alto) / 2;
            if (EnRenglones(imagenes, hoja, ModoDelTamano.Alto, medio, separacion, null, false).Hojas <= hojas)
                bajo = medio;
            else
                alto = medio;
        }
        // A décimas, hacia abajo: «Salen de 6.3 cm» es lo que se le dice al cliente.
        var redondo = Math.Max(AltoMinimo, Math.Floor(bajo * 10 + 1e-9) / 10);
        return EnRenglones(imagenes, hoja, ModoDelTamano.Alto, redondo, separacion, redondo, noCaben: false);
    }

    /// <summary>Lo más grande que cabe en un cuadro de <paramref name="ancho"/> × <paramref name="alto"/> cm, y si para eso se gira.</summary>
    /// <remarks>Casi igual girada (menos de 2 % más grande) no se gira.</remarks>
    public static (double Ancho, double Alto, bool Girada) EnElCuadro(ImagenPorAcomodar imagen, double ancho, double alto, bool girar)
    {
        var p = imagen.Proporcion;
        var tal = p > ancho / alto ? (ancho, ancho / p) : (alto * p, alto);
        if (!girar)
            return (tal.Item1, tal.Item2, false);
        var q = 1 / p;
        var girada = q > ancho / alto ? (ancho, ancho / q) : (alto * q, alto);
        return girada.Item1 * girada.Item2 > tal.Item1 * tal.Item2 * 1.02 ? (girada.Item1, girada.Item2, true) : (tal.Item1, tal.Item2, false);
    }

    /// <summary>
    /// «Por hoja» y «En hojas» con hoja completa: en cada hoja las de su <paramref name="grupos"/>, en una cuadrícula igual para todas las
    /// hojas (la que deja más área de imagen: 3 en una hoja vertical, por ejemplo, salen una abajo de otra o en dos columnas, según cómo
    /// sean). Cada una, lo más grande que deja su cuadro; en Word van en renglones como siempre.
    /// </summary>
    /// <summary>El espacio que Word deja entre dos imágenes en línea aunque la separación sea 0 (5 twips).</summary>
    public const double EspacioDeWord = 5 * 2.54 / 1440;

    /// <summary>Lo que se deja libre a lo ancho en «Por hoja», para el redondeo a twips de Word.</summary>
    public const double HolguraALoAncho = 0.03;

    private static Acomodo? PorHoja(IReadOnlyList<ImagenPorAcomodar> imagenes, Hoja hoja, IReadOnlyList<int> grupos, double separacion, bool girar)
    {
        var porHoja = grupos.Max();
        List<PiezaAcomodada>? mejor = null;
        var mejorArea = -1.0;
        for (var columnas = 1; columnas <= porHoja; columnas++)
        {
            var renglones = (porHoja + columnas - 1) / columnas;
            // Entre imágenes Word deja al menos un espacio (5 twips, ver DocumentoParaWord) y redondea cada medida a twips: con un poco
            // de holgura, un renglón que llena lo ancho no se parte.
            var hueco = Math.Max(separacion, EspacioDeWord);
            var anchoDelCuadro = (hoja.AnchoUtil - (columnas - 1) * hueco - HolguraALoAncho) / columnas;
            var altoDelCuadro = (hoja.AltoUtil - (renglones - 1) * separacion - renglones * HolguraPorRenglon) / renglones;
            if (anchoDelCuadro <= 0.1 || altoDelCuadro <= 0.1)
                continue;
            var piezas = new List<PiezaAcomodada>(imagenes.Count);
            var area = 0.0;
            var inicio = 0;
            for (var g = 0; g < grupos.Count; inicio += grupos[g], g++)
            {
                var numeroHoja = g + 1;
                var fin = inicio + grupos[g];
                double y = 0;
                for (var r = 0; r < renglones && inicio + r * columnas < fin; r++)
                {
                    double x = 0, altoDelRenglon = 0;
                    for (var c = 0; c < columnas; c++)
                    {
                        var i = inicio + r * columnas + c;
                        if (i >= fin)
                            break;
                        var imagen = imagenes[i];
                        var (ancho, alto, girada) = EnElCuadro(imagen, anchoDelCuadro, altoDelCuadro, girar);
                        var pxDeAncho = girada ? imagen.AltoPx : imagen.AnchoPx;
                        piezas.Add(new PiezaAcomodada(i, numeroHoja, (numeroHoja - 1) * renglones + r, x, y, ancho, alto, pxDeAncho / (ancho / 2.54), false, girada));
                        area += ancho * alto;
                        x += ancho + hueco;
                        altoDelRenglon = Math.Max(altoDelRenglon, alto);
                    }
                    y += altoDelRenglon + separacion + HolguraPorRenglon;
                }
            }
            if (area > mejorArea + 1e-9)
                (mejor, mejorArea) = (piezas, area);
        }
        // Ninguna cuadrícula cabe (una separación de 8 cm por 0.8): como un número que no sirve.
        if (mejor is not { Count: > 0 })
            return null;
        // Los renglones, numerados seguidos (sin huecos), para Word.
        var numeros = mejor.Select(p => p.Renglon).Distinct().OrderBy(r => r).Select((r, k) => (r, k)).ToDictionary(t => t.r, t => t.k);
        mejor = mejor.Select(p => p with { Renglon = numeros[p.Renglon] }).ToList();
        var hojas = Math.Max(1, grupos.Count);
        var ultima = mejor.Where(p => p.HojaNumero == hojas).ToList();
        var llenado = ultima.Count == 0 ? 0 : Math.Clamp(ultima.Max(p => p.Y + p.Alto) / hoja.AltoUtil, 0, 1);
        return new Acomodo(mejor, hojas, null, false, llenado) { SaltoEnCadaHoja = true };
    }

    /// <param name="anchoPedido">En <see cref="ModoDelTamano.AltoYAncho"/>: el ancho (<paramref name="valor"/> es el alto).</param>
    private static Acomodo EnRenglones(IReadOnlyList<ImagenPorAcomodar> imagenes, Hoja hoja, ModoDelTamano modo, double valor, double separacion,
        double? altoCalculado, bool noCaben, double anchoPedido = 0)
    {
        const double Tolerancia = 1e-6;
        double anchoUtil = hoja.AnchoUtil, altoUtil = hoja.AltoUtil;
        var piezas = new List<PiezaAcomodada>(imagenes.Count);
        int numeroHoja = 1, renglon = 0;
        double x = 0, y = 0, altoDelRenglon = 0;
        for (var i = 0; i < imagenes.Count; i++)
        {
            var imagen = imagenes[i];
            // Con alto y ancho, la proporción es la de esas medidas (se deforma a ellas), no la de la imagen: si no cabe, se achica sin
            // deformarla más.
            var proporcion = modo == ModoDelTamano.AltoYAncho ? anchoPedido / valor : imagen.Proporcion;
            double ancho, alto;
            if (modo == ModoDelTamano.AltoYAncho)
                (ancho, alto) = (anchoPedido, valor);
            else if (modo == ModoDelTamano.Ancho)
                (ancho, alto) = (valor, valor / proporcion);
            else
                (ancho, alto) = (valor * proporcion, valor);
            var achicada = false;
            if (ancho > anchoUtil + Tolerancia)
                (ancho, alto, achicada) = (anchoUtil, anchoUtil / proporcion, true);
            if (alto > altoUtil + Tolerancia)
                (ancho, alto, achicada) = (altoUtil * proporcion, altoUtil, true);
            // Al siguiente renglón si ya no cabe a lo ancho.
            if (x > 0 && x + ancho > anchoUtil + Tolerancia)
            {
                y += altoDelRenglon + separacion + HolguraPorRenglon;
                (x, altoDelRenglon) = (0, 0);
                renglon++;
            }
            // A la siguiente hoja si el renglón (con esta imagen) ya no cabe a lo alto.
            if (y > 0 && y + Math.Max(altoDelRenglon, alto) > altoUtil + Tolerancia)
            {
                if (x > 0)
                {
                    // Una más alta que las de su renglón ya no cabe: el renglón entero baja con ella, como en Word.
                    var delRenglon = piezas.Where(p => p.Renglon == renglon).ToList();
                    piezas.RemoveRange(piezas.Count - delRenglon.Count, delRenglon.Count);
                    numeroHoja++;
                    piezas.AddRange(delRenglon.Select(p => p with { HojaNumero = numeroHoja, Y = 0 }));
                    y = 0;
                }
                else
                {
                    numeroHoja++;
                    y = 0;
                }
            }
            // Deformada, se ve borrosa por el lado donde le tocan menos píxeles.
            var ppp = modo switch
            {
                ModoDelTamano.AltoYAncho => Math.Min(imagen.AnchoPx / (ancho / 2.54), imagen.AltoPx / (alto / 2.54)),
                ModoDelTamano.Ancho => imagen.AnchoPx / (ancho / 2.54),
                _ => imagen.AltoPx / (alto / 2.54),
            };
            var deformada = modo == ModoDelTamano.AltoYAncho && Math.Abs(ancho / alto / imagen.Proporcion - 1) > DeformadaDesde;
            piezas.Add(new PiezaAcomodada(i, numeroHoja, renglon, x, y, ancho, alto, ppp, achicada, Deformada: deformada));
            x += ancho + separacion;
            altoDelRenglon = Math.Max(altoDelRenglon, alto);
        }
        var llenado = Math.Clamp((y + altoDelRenglon) / altoUtil, 0, 1);
        return new Acomodo(piezas, numeroHoja, altoCalculado, noCaben, llenado);
    }
}
