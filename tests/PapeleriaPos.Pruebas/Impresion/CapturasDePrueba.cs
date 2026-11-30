using PapeleriaPos.Nucleo.Imagenes;
using SkiaSharp;

namespace PapeleriaPos.Pruebas.Impresion;

/// <summary>
/// Capturas de pantalla de celular dibujadas aquí (ninguna es de un cliente), como las de docs/propuestas/recorte-de-capturas/generar.py:
/// barra de estado con hora e íconos, la barra de la app, lo que importa y la barra de abajo. Las letras son manchitas (sin depender de las
/// fuentes de la PC). Cada una sabe qué rectángulo es el que importa.
/// </summary>
public static class CapturasDePrueba
{
    public enum Caso
    {
        /// <summary>Visor de PDF: barra oscura, fondo gris, la hoja blanca; abajo, tres botones.</summary>
        VisorDePdf,

        /// <summary>Una página de un trámite, toda blanca, con la dirección arriba y la rayita abajo.</summary>
        PaginaWeb,

        /// <summary>Visor de fotos, todo negro, con la foto de un documento al centro.</summary>
        VisorDeFotos,

        /// <summary>Un chat de WhatsApp con un mensaje con imagen.</summary>
        Chat,

        /// <summary>Una que el cliente ya recortó: solo texto sobre blanco, de orilla a orilla, sin barras.</summary>
        YaRecortada,

        /// <summary>Una foto alta (no captura) con textura en todos lados: pasto, una pared.</summary>
        FotoAltaConTextura,
    }

    /// <summary>La captura en JPEG de calidad 75 (como las manda WhatsApp), y el rectángulo que importa.</summary>
    public static (byte[] Jpeg, RectanguloPx Importa) Captura(Caso caso)
    {
        var (w, h) = caso == Caso.VisorDeFotos ? (1170, 2532) : (1080, 2400);
        using var mapa = new SKBitmap(w, h);
        RectanguloPx importa;
        using (var c = new SKCanvas(mapa))
        {
            var azar = new Random(7);
            switch (caso)
            {
                case Caso.VisorDePdf:
                {
                    c.Clear(new SKColor(90, 90, 90));
                    BarraDeEstado(c, w, 66, new SKColor(32, 33, 36), new SKColor(230, 230, 230));
                    Rect(c, 0, 66, w, 216, new SKColor(32, 33, 36));
                    Letras(c, azar, 40, 110, w * 0.5f, 160, 44, SKColors.White);
                    var hoja = new RectanguloPx(40, 520, w - 80, (int)((w - 80) * 1.29));
                    Rect(c, hoja.X, hoja.Y, hoja.X + hoja.Ancho, hoja.Y + hoja.Alto, SKColors.White);
                    Letras(c, azar, hoja.X + 60, hoja.Y + 80, hoja.X + hoja.Ancho - 60, hoja.Y + hoja.Alto - 80, 30, new SKColor(40, 40, 40));
                    BarraDeAbajo(c, w, h, 126, SKColors.Black, new SKColor(200, 200, 200), botones: true);
                    importa = hoja;
                    break;
                }
                case Caso.PaginaWeb:
                {
                    c.Clear(SKColors.White);
                    BarraDeEstado(c, w, 63, SKColors.White, new SKColor(20, 20, 20));
                    Rect(c, 0, 63, w, 203, new SKColor(241, 243, 244));
                    Rect(c, 30, 88, w - 30, 178, SKColors.White);
                    Letras(c, azar, 80, 110, 400, 160, 40, new SKColor(60, 60, 60));
                    // Una raya de lado a lado (como las de las páginas), para saber hasta dónde llega lo que importa.
                    Rect(c, 60, 283, w - 60, 287, new SKColor(120, 120, 120));
                    Letras(c, azar, 60, 300, w - 60, 2032, 44, new SKColor(30, 30, 30));
                    Rect(c, w * 0.3f, 2062, w * 0.7f, 2172, new SKColor(98, 17, 50));
                    BarraDeAbajo(c, w, h, 48, SKColors.White, new SKColor(30, 30, 30), botones: false);
                    importa = new RectanguloPx(60, 283, w - 120, 2172 - 283);
                    break;
                }
                case Caso.VisorDeFotos:
                {
                    c.Clear(SKColors.Black);
                    BarraDeEstado(c, w, 120, SKColors.Black, new SKColor(220, 220, 220));
                    var foto = new RectanguloPx(0, 760, w, (int)(w * 0.75));
                    Rect(c, foto.X, foto.Y, foto.X + foto.Ancho, foto.Y + foto.Alto, new SKColor(214, 200, 170));
                    Letras(c, azar, 80, foto.Y + 60, w - 80, foto.Y + foto.Alto - 60, 50, new SKColor(70, 60, 50));
                    BarraDeAbajo(c, w, h, 100, SKColors.Black, new SKColor(200, 200, 200), botones: false);
                    importa = foto;
                    break;
                }
                case Caso.YaRecortada:
                {
                    c.Clear(SKColors.White);
                    Letras(c, azar, 20, 12, w - 20, h - 12, 44, new SKColor(30, 30, 30));
                    // De lado a lado arriba y abajo, para saber que no se comió nada.
                    Rect(c, 20, 6, w - 20, 9, new SKColor(120, 120, 120));
                    Rect(c, 20, h - 9, w - 20, h - 6, new SKColor(120, 120, 120));
                    importa = new RectanguloPx(20, 6, w - 40, h - 12);
                    break;
                }
                case Caso.FotoAltaConTextura:
                {
                    var px = mapa.GetPixels();
                    for (var y = 0; y < h; y++)
                        for (var x = 0; x < w; x++)
                        {
                            var v = (byte)(60 + azar.Next(0, 140));
                            mapa.SetPixel(x, y, new SKColor((byte)(v / 2), v, (byte)(v / 3)));
                        }
                    importa = new RectanguloPx(0, 0, w, h);
                    break;
                }
                default:
                {
                    c.Clear(new SKColor(236, 229, 221));
                    BarraDeEstado(c, w, 63, new SKColor(7, 94, 84), SKColors.White);
                    Rect(c, 0, 63, w, 223, new SKColor(7, 94, 84));
                    Letras(c, azar, 180, 110, 500, 170, 50, SKColors.White);
                    var globo = new RectanguloPx(270, 700, w - 40 - 270, 900);
                    Rect(c, globo.X, globo.Y, globo.X + globo.Ancho, globo.Y + globo.Alto, new SKColor(220, 248, 198));
                    Rect(c, globo.X + 12, globo.Y + 12, globo.X + globo.Ancho - 12, globo.Y + globo.Alto - 70, new SKColor(250, 250, 250));
                    Letras(c, azar, globo.X + 40, globo.Y + 40, globo.X + globo.Ancho - 40, globo.Y + globo.Alto - 90, 36, new SKColor(30, 30, 30));
                    Rect(c, 0, h - 48 - 150, w, h, new SKColor(240, 240, 240));
                    BarraDeAbajo(c, w, h, 48, new SKColor(240, 240, 240), new SKColor(30, 30, 30), botones: false);
                    importa = globo;
                    break;
                }
            }
        }
        using var imagen = SKImage.FromBitmap(mapa);
        using var jpeg = imagen.Encode(SKEncodedImageFormat.Jpeg, 75);
        return (jpeg.ToArray(), importa);
    }

    /// <summary>Qué tanto coinciden dos rectángulos (la intersección entre la unión, de 0 a 1).</summary>
    public static double Coincide(RectanguloPx a, RectanguloPx b)
    {
        var ix = Math.Max(0, Math.Min(a.X + a.Ancho, b.X + b.Ancho) - Math.Max(a.X, b.X));
        var iy = Math.Max(0, Math.Min(a.Y + a.Alto, b.Y + b.Alto) - Math.Max(a.Y, b.Y));
        double i = (double)ix * iy;
        return i / ((double)a.Ancho * a.Alto + (double)b.Ancho * b.Alto - i);
    }

    /// <summary>Si <paramref name="dentro"/> queda completo en <paramref name="fuera"/>.</summary>
    public static bool Contiene(RectanguloPx fuera, RectanguloPx dentro) =>
        dentro.X >= fuera.X && dentro.Y >= fuera.Y && dentro.X + dentro.Ancho <= fuera.X + fuera.Ancho && dentro.Y + dentro.Alto <= fuera.Y + fuera.Alto;

    private static void Rect(SKCanvas c, float x0, float y0, float x1, float y1, SKColor color)
    {
        using var p = new SKPaint { Color = color };
        c.DrawRect(new SKRect(x0, y0, x1, y1), p);
    }

    private static void BarraDeEstado(SKCanvas c, int w, int alto, SKColor fondo, SKColor tinta)
    {
        Rect(c, 0, 0, w, alto, fondo);
        var azar = new Random(3);
        Letras(c, azar, w * 0.05f, alto * 0.25f, w * 0.05f + 110, alto * 0.25f + alto * 0.5f, (int)(alto * 0.5), tinta);
        for (var i = 0; i < 3; i++)
        {
            var x = w - w * 0.06f - i * w * 0.05f;
            Rect(c, x, alto * 0.3f, x + w * 0.03f, alto * 0.7f, tinta);
        }
    }

    private static void BarraDeAbajo(SKCanvas c, int w, int h, int alto, SKColor fondo, SKColor tinta, bool botones)
    {
        Rect(c, 0, h - alto, w, h, fondo);
        if (!botones)
        {
            Rect(c, w * 0.37f, h - alto * 0.45f, w * 0.63f, h - alto * 0.35f, tinta);
            return;
        }
        using var p = new SKPaint { Color = tinta, Style = SKPaintStyle.Stroke, StrokeWidth = 4, IsAntialias = true };
        foreach (var cx in new[] { 0.25f, 0.5f, 0.75f })
            c.DrawCircle(w * cx, h - alto / 2f, alto * 0.18f, p);
    }

    /// <summary>Renglones de «palabras»: manchitas del alto de una letra, de 4 a 9 px de ancho, con huecos como entre letras.</summary>
    private static void Letras(SKCanvas c, Random azar, float x0, float y0, float x1, float y1, int alto, SKColor tinta)
    {
        using var p = new SKPaint { Color = tinta };
        for (var y = y0; y + alto <= y1; y += alto)
        {
            var fin = x0 + (x1 - x0) * (float)(0.5 + azar.NextDouble() * 0.5);
            var x = x0;
            while (x < fin)
            {
                var letras = azar.Next(2, 9);
                for (var l = 0; l < letras && x < fin; l++)
                {
                    var ancho = azar.Next(4, 10) * alto / 30f;
                    c.DrawRect(new SKRect(x, y + alto * 0.15f, x + ancho, y + alto * 0.7f), p);
                    x += ancho + 3 * alto / 30f;
                }
                x += 12 * alto / 30f;
            }
        }
    }
}
