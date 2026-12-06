using SkiaSharp;

namespace PapeleriaPos.Pruebas.Impresion;

/// <summary>
/// Fotos de hojas e imágenes de documentos dibujadas aquí, con letras de verdad (nota N1 de la revisión de
/// docs/propuestas/mejorar-documentos.md); ninguna es de un cliente. Las «fotos» ponen una hoja sobre una mesa con textura, girada, con
/// sombra, poca luz, luz amarilla, grano o borrosa; las «digitales» son lo que casi siempre llega por WhatsApp y no debe tocarse.
/// </summary>
public static class FotosDeDocumentoDePrueba
{
    public enum AlineacionDelTexto
    {
        Izquierda,
        Derecha,
        Justificado,
        Centrado,
    }

    public enum Contenido
    {
        /// <summary>Párrafos con la alineación que se pida.</summary>
        Parrafos,

        /// <summary>Una tabla con rayas y texto en las celdas.</summary>
        Tabla,

        /// <summary>Un formulario: etiquetas y rayas para llenar.</summary>
        Formulario,
    }

    /// <summary>Cómo sale la foto.</summary>
    public sealed record Camara
    {
        public double Sombra { get; init; } = 0.6;
        public double Luz { get; init; } = 1;
        public (double R, double G, double B) Tinte { get; init; } = (1, 1, 1);
        public double Ruido { get; init; } = 2;
        public float Borroso { get; init; } = 0.6f;
        public int Calidad { get; init; } = 80;
        public double Escala { get; init; } = 0.62;
        public int Ancho { get; init; } = 1200;
        public int Alto { get; init; } = 1600;
    }

    private static readonly string[] Palabras =
    [
        "constancia", "de", "la", "situación", "fiscal", "del", "contribuyente", "registro", "federal", "por", "medio", "presente", "se",
        "hace", "constar", "que", "domicilio", "ubicado", "en", "calle", "número", "colonia", "código", "postal", "municipio", "estado",
        "fecha", "expedición", "nombre", "apellido", "trámite", "papelería", "documento", "original", "copia", "firma", "y", "el", "los",
        "para", "todos", "fines", "legales", "correspondientes", "lugar", "hoja", "folio", "año", "mes", "día",
    ];

    private static SKTypeface? _letra;

    /// <summary>
    /// Una letra de verdad, del archivo (el SkiaSharp de Linux de este repo no trae quién busque las fuentes del sistema): DejaVu o
    /// Liberation en Linux, Arial en Windows.
    /// </summary>
    public static SKTypeface Letra()
    {
        if (_letra is not null)
            return _letra;
        var candidatas = new List<string>
        {
            "/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf",
            "/usr/share/fonts/TTF/DejaVuSans.ttf",
            "/usr/share/fonts/dejavu/DejaVuSans.ttf",
            "/usr/share/fonts/truetype/liberation/LiberationSans-Regular.ttf",
            "/usr/share/fonts/liberation/LiberationSans-Regular.ttf",
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "arial.ttf"),
        };
        if (Directory.Exists("/usr/share/fonts"))
            candidatas.AddRange(Directory.EnumerateFiles("/usr/share/fonts", "DejaVuSans.ttf", SearchOption.AllDirectories));
        foreach (var ruta in candidatas)
            if (File.Exists(ruta) && SKTypeface.FromFile(ruta) is { } t)
                return _letra = t;
        throw new InvalidOperationException("No se encontró una letra para dibujar las hojas de prueba (DejaVu, Liberation o Arial).");
    }

    /// <summary>Una hoja carta (1275 × 1650, 150 ppp) con texto de verdad.</summary>
    public static SKBitmap Hoja(Contenido contenido = Contenido.Parrafos, AlineacionDelTexto alineacion = AlineacionDelTexto.Izquierda,
        bool encabezado = false, bool encabezadoHastaLaOrilla = false, bool sello = false, int semilla = 5)
    {
        const int W = 1275, H = 1650;
        var mapa = new SKBitmap(new SKImageInfo(W, H, SKColorType.Rgba8888, SKAlphaType.Premul));
        using var c = new SKCanvas(mapa);
        c.Clear(new SKColor(250, 249, 245));
        var azar = new Random(semilla);
        using var letra = new SKFont(Letra(), 24);
        using var tinta = new SKPaint { Color = new SKColor(30, 30, 30), IsAntialias = true };
        var y = 120f;
        if (encabezado)
        {
            using var azul = new SKPaint { Color = new SKColor(30, 70, 150) };
            var x0 = encabezadoHastaLaOrilla ? 0 : 90;
            c.DrawRect(new SKRect(x0, encabezadoHastaLaOrilla ? 0 : 80, W - x0, 230), azul);
            using var blanca = new SKPaint { Color = SKColors.White, IsAntialias = true };
            using var grande = new SKFont(Letra(), 40);
            c.DrawText("Comprobante de Domicilio", 140, 175, SKTextAlign.Left, grande, blanca);
            y = 300;
        }
        else
        {
            using var grande = new SKFont(Letra(), 40);
            c.DrawText("Constancia de Situación Fiscal", 120, y, SKTextAlign.Left, grande, tinta);
            y += 80;
        }
        if (sello)
        {
            using var rojo = new SKPaint { Color = new SKColor(180, 40, 40), Style = SKPaintStyle.Stroke, StrokeWidth = 8, IsAntialias = true };
            c.DrawCircle(W - 260, H - 330, 110, rojo);
        }
        float izquierda = 120, derecha = W - 120;
        switch (contenido)
        {
            case Contenido.Parrafos:
                while (y < H - 160)
                {
                    if (azar.NextDouble() < 0.12) { y += 30; continue; }
                    var largo = alineacion == AlineacionDelTexto.Justificado ? 1.0 : 0.55 + azar.NextDouble() * 0.45;
                    Renglon(c, azar, letra, tinta, izquierda, derecha, y, largo, alineacion);
                    y += 38;
                }
                break;
            case Contenido.Tabla:
            {
                using var raya = new SKPaint { Color = new SKColor(40, 40, 40), StrokeWidth = 2 };
                var columnas = new[] { izquierda, 420f, 760f, derecha };
                var y0 = y;
                for (; y < H - 160; y += 48)
                {
                    c.DrawLine(izquierda, y, derecha, y, raya);
                    for (var k = 0; k < 3; k++)
                        c.DrawText(Palabras[azar.Next(Palabras.Length)], columnas[k] + 12, y + 33, SKTextAlign.Left, letra, tinta);
                }
                c.DrawLine(izquierda, y, derecha, y, raya);
                foreach (var x in columnas)
                    c.DrawLine(x, y0, x, y, raya);
                break;
            }
            case Contenido.Formulario:
            {
                using var raya = new SKPaint { Color = new SKColor(40, 40, 40), StrokeWidth = 2 };
                for (; y < H - 160; y += 70)
                {
                    var etiqueta = Palabras[azar.Next(Palabras.Length)] + ":";
                    c.DrawText(etiqueta, izquierda, y + 30, SKTextAlign.Left, letra, tinta);
                    c.DrawLine(izquierda + 260, y + 34, derecha, y + 34, raya);
                }
                break;
            }
        }
        return mapa;
    }

    private static void Renglon(SKCanvas c, Random azar, SKFont letra, SKPaint tinta, float izquierda, float derecha, float y, double largo,
        AlineacionDelTexto alineacion)
    {
        var palabras = new List<string>();
        var espacio = letra.MeasureText(" ");
        var ancho = 0f;
        var tope = (float)((derecha - izquierda) * largo);
        if (espacio <= 0 || letra.MeasureText("constancia") <= 0)
            throw new InvalidOperationException($"La letra «{letra.Typeface?.FamilyName}» no mide: no hay letras con que dibujar.");
        while (palabras.Count < 60)
        {
            var p = Palabras[azar.Next(Palabras.Length)];
            if (palabras.Count == 0 || azar.NextDouble() < 0.1)
                p = char.ToUpperInvariant(p[0]) + p[1..];
            var a = letra.MeasureText(p);
            if (ancho + a + (palabras.Count > 0 ? espacio : 0) > tope)
                break;
            ancho += a + (palabras.Count > 0 ? espacio : 0);
            palabras.Add(p);
        }
        if (palabras.Count == 0)
            return;
        var hueco = espacio;
        float x = alineacion switch
        {
            AlineacionDelTexto.Derecha => derecha - ancho,
            AlineacionDelTexto.Centrado => (izquierda + derecha - ancho) / 2,
            _ => izquierda,
        };
        if (alineacion == AlineacionDelTexto.Justificado && palabras.Count > 1)
            hueco = espacio + (tope - ancho) / (palabras.Count - 1);
        foreach (var p in palabras)
        {
            c.DrawText(p, x, y, SKTextAlign.Left, letra, tinta);
            x += letra.MeasureText(p) + hueco;
        }
    }

    /// <summary>Una credencial (8.6 × 5.4 cm a 300 ppp): foto, unas líneas de texto.</summary>
    public static SKBitmap Credencial()
    {
        var mapa = new SKBitmap(new SKImageInfo(1016, 638, SKColorType.Rgba8888, SKAlphaType.Premul));
        using var c = new SKCanvas(mapa);
        c.Clear(new SKColor(235, 225, 240));
        using var foto = new SKPaint { Color = new SKColor(120, 100, 90) };
        c.DrawRect(new SKRect(50, 140, 330, 520), foto);
        using var letra = new SKFont(Letra(), 34);
        using var tinta = new SKPaint { Color = new SKColor(30, 30, 30), IsAntialias = true };
        var azar = new Random(9);
        c.DrawText("CREDENCIAL PARA VOTAR", 380, 90, SKTextAlign.Left, letra, tinta);
        for (var k = 0; k < 6; k++)
            c.DrawText(Palabras[azar.Next(Palabras.Length)].ToUpperInvariant() + " " + Palabras[azar.Next(Palabras.Length)].ToUpperInvariant(), 380, 190 + k * 60, SKTextAlign.Left, letra, tinta);
        return mapa;
    }

    /// <summary>
    /// La foto de <paramref name="hoja"/> sobre una mesa, girada <paramref name="grados"/> a la derecha (en el sentido del reloj), como
    /// JPEG. La hoja queda al centro.
    /// </summary>
    public static byte[] Foto(SKBitmap hoja, double grados, Camara? camara = null)
    {
        camara ??= new Camara();
        int W = camara.Ancho, H = camara.Alto;
        var azar = new Random(3);
        using var lienzo = new SKBitmap(new SKImageInfo(W, H, SKColorType.Rgba8888, SKAlphaType.Premul));
        // La mesa: madera café con grano.
        var mesa = new byte[(W / 8 + 2) * (H / 8 + 2)];
        for (var i = 0; i < mesa.Length; i++)
            mesa[i] = (byte)Math.Clamp(120 + 25 * Normal(azar), 0, 255);
        using (var chica = new SKBitmap(new SKImageInfo(W / 8 + 2, H / 8 + 2, SKColorType.Gray8, SKAlphaType.Opaque)))
        {
            System.Runtime.InteropServices.Marshal.Copy(mesa, 0, chica.GetPixels(), mesa.Length);
            using var c = new SKCanvas(lienzo);
            using var imagen = SKImage.FromBitmap(chica);
            using var cafe = new SKPaint
            {
                ColorFilter = SKColorFilter.CreateColorMatrix([1, 0, 0, 0, 0, 0.8f, 0, 0, 0, 0, 0.6f, 0, 0, 0, 0, 0, 0, 0, 1, 0]),
            };
            c.DrawImage(imagen, new SKRect(0, 0, W / 8 + 2, H / 8 + 2), new SKRect(0, 0, W, H), new SKSamplingOptions(SKCubicResampler.Mitchell), cafe);
            // La hoja, girada, al centro.
            var escala = (float)(camara.Escala * H / hoja.Height);
            c.Save();
            c.Translate(W / 2f, H / 2f);
            c.RotateDegrees((float)grados);
            c.Scale(escala);
            c.Translate(-hoja.Width / 2f, -hoja.Height / 2f);
            using var hojaSk = SKImage.FromBitmap(hoja);
            using var suave = new SKPaint { IsAntialias = true };
            c.DrawImage(hojaSk, 0, 0, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), suave);
            c.Restore();
        }
        Empeorar(lienzo, camara, azar);
        return Jpeg(lienzo, camara.Borroso, camara.Calidad);
    }

    /// <summary>Una hoja fotografiada tan de cerca que llena la foto (sin mesa), derecha: como escaneada.</summary>
    public static byte[] FotoLlena(SKBitmap hoja, Camara camara)
    {
        using var lienzo = new SKBitmap(new SKImageInfo(camara.Ancho, camara.Alto, SKColorType.Rgba8888, SKAlphaType.Premul));
        using (var c = new SKCanvas(lienzo))
        using (var imagen = SKImage.FromBitmap(hoja))
            c.DrawImage(imagen, new SKRect(0, 0, hoja.Width, hoja.Height), new SKRect(0, 0, camara.Ancho, camara.Alto),
                new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        Empeorar(lienzo, camara, new Random(4));
        return Jpeg(lienzo, camara.Borroso, camara.Calidad);
    }

    private static void Empeorar(SKBitmap lienzo, Camara camara, Random azar)
    {
        int W = lienzo.Width, H = lienzo.Height;
        var px = lienzo.GetPixelSpan();
        for (var y = 0; y < H; y++)
            for (var x = 0; x < W; x++)
            {
                var i = (y * W + x) * 4;
                // Sombra: más oscuro a la izquierda y un poco arriba (sin sombra, pareja).
                var luz = camara.Luz * (camara.Sombra + (1 - camara.Sombra) * x / (double)W) * (camara.Sombra >= 1 ? 1 : 0.85 + 0.15 * y / (double)H);
                var ruido = camara.Ruido > 0 ? camara.Ruido * Normal(azar) : 0;
                px[i] = (byte)Math.Clamp(px[i] * luz * camara.Tinte.R + ruido, 0, 255);
                px[i + 1] = (byte)Math.Clamp(px[i + 1] * luz * camara.Tinte.G + ruido, 0, 255);
                px[i + 2] = (byte)Math.Clamp(px[i + 2] * luz * camara.Tinte.B + ruido, 0, 255);
            }
    }

    private static byte[] Jpeg(SKBitmap lienzo, float borroso, int calidad)
    {
        using var final = new SKBitmap(lienzo.Info);
        using (var c = new SKCanvas(final))
        using (var imagen = SKImage.FromBitmap(lienzo))
        using (var filtro = new SKPaint { ImageFilter = borroso > 0 ? SKImageFilter.CreateBlur(borroso, borroso) : null })
            c.DrawImage(imagen, 0, 0, filtro);
        using var jpeg = SKImage.FromBitmap(final).Encode(SKEncodedImageFormat.Jpeg, calidad);
        return jpeg.ToArray();
    }

    private static double Normal(Random azar)
    {
        var u = 1 - azar.NextDouble();
        var v = azar.NextDouble();
        return Math.Sqrt(-2 * Math.Log(u)) * Math.Cos(2 * Math.PI * v);
    }

    /// <summary>
    /// <paramref name="foto"/> (JPEG, derecha) guardada como la guarda un celular de lado: los píxeles girados 90° a la izquierda y en el EXIF
    /// la orientación 6 («girar 90° a la derecha para verla»).
    /// </summary>
    public static byte[] ConGiroEnElExif(byte[] foto)
    {
        using var derecha = SKBitmap.Decode(foto);
        using var deLado = new SKBitmap(new SKImageInfo(derecha.Height, derecha.Width, SKColorType.Rgba8888, SKAlphaType.Premul));
        using (var c = new SKCanvas(deLado))
        using (var imagen = SKImage.FromBitmap(derecha))
        {
            c.Translate(0, deLado.Height);
            c.RotateDegrees(-90);
            c.DrawImage(imagen, 0, 0);
        }
        var jpeg = Codificar(deLado, SKEncodedImageFormat.Jpeg, 85);
        // APP1 «Exif» con un solo dato: orientación (0x0112) = 6.
        byte[] app1 =
        [
            0xFF, 0xE1, 0x00, 0x22,
            (byte)'E', (byte)'x', (byte)'i', (byte)'f', 0, 0,
            (byte)'I', (byte)'I', 0x2A, 0x00, 0x08, 0x00, 0x00, 0x00,
            0x01, 0x00,
            0x12, 0x01, 0x03, 0x00, 0x01, 0x00, 0x00, 0x00, 0x06, 0x00, 0x00, 0x00,
            0x00, 0x00, 0x00, 0x00,
        ];
        return [.. jpeg.AsSpan(0, 2), .. app1, .. jpeg.AsSpan(2)];
    }

    public static byte[] Codificar(SKBitmap mapa, SKEncodedImageFormat formato, int calidad = 80)
    {
        using var datos = SKImage.FromBitmap(mapa).Encode(formato, calidad);
        return datos.ToArray();
    }

    // ------------------------------------------------------------------------------------- Lo que NO es foto de una hoja (no se toca)

    public enum Digital
    {
        /// <summary>Una página digital limpia y derecha, en PNG.</summary>
        PaginaLimpia,

        /// <summary>Un dibujo de colores, sin texto.</summary>
        Dibujo,

        /// <summary>Una invitación de fondo oscuro de color con letras claras.</summary>
        Invitacion,

        /// <summary>Un recibo derecho con encabezado de color de orilla a orilla y un recuadro de foto.</summary>
        Recibo,

        /// <summary>Una tabla acostada (más ancha que alta).</summary>
        TablaAcostada,

        /// <summary>Una hoja derecha con un fondo de seguridad de color tenue detrás del texto.</summary>
        FondoDeSeguridad,

        /// <summary>Un volante con fondo pastel (rosa), en PNG (de la revisión, R1).</summary>
        VolantePastel,

        /// <summary>Una invitación sobre textura de papel kraft, en JPEG (R1).</summary>
        InvitacionKraft,

        /// <summary>Una página sobre gris parejo de 190, en PNG (R1).</summary>
        PaginaGris,

        /// <summary>Un formulario rosa con tabla, en PNG (R1).</summary>
        FormularioRosa,

        /// <summary>Un comprobante de transferencia: una tarjeta blanca sobre fondo gris azulado parejo, con el nombre del banco arriba (R1).</summary>
        ComprobanteDeTransferencia,

        /// <summary>Una tarjeta gris (190) sobre verde liso, con un título arriba, en PNG (R3).</summary>
        TarjetaGrisSobreVerde,

        /// <summary>Una tarjeta con textura kraft sobre negro liso, en JPEG (R3).</summary>
        TarjetaKraftSobreNegro,
    }

    /// <summary>Los diseños de color de la revisión (R1), como mapa de bits: para mandarlos tal cual o fotografiarlos.</summary>
    public static SKBitmap Diseno(Digital cual)
    {
        switch (cual)
        {
            case Digital.VolantePastel:
                return HojaSobre(new SKColor(255, 205, 215), Contenido.Parrafos, AlineacionDelTexto.Izquierda, textura: 0);
            case Digital.InvitacionKraft:
                return HojaSobre(new SKColor(203, 169, 124), Contenido.Parrafos, AlineacionDelTexto.Centrado, textura: 14);
            case Digital.PaginaGris:
                return HojaSobre(new SKColor(190, 190, 190), Contenido.Parrafos, AlineacionDelTexto.Izquierda, textura: 0);
            case Digital.FormularioRosa:
                return HojaSobre(new SKColor(250, 190, 200), Contenido.Tabla, AlineacionDelTexto.Izquierda, textura: 0);
            case Digital.TarjetaGrisSobreVerde:
                return TarjetaSobre(new SKColor(40, 120, 70), new SKColor(190, 190, 190), 0, "Aviso de pago");
            case Digital.TarjetaKraftSobreNegro:
                return TarjetaSobre(SKColors.Black, new SKColor(203, 169, 124), 14, null);
            case Digital.ComprobanteDeTransferencia:
            {
                var mapa = new SKBitmap(new SKImageInfo(1200, 1600, SKColorType.Rgba8888, SKAlphaType.Premul));
                using var c = new SKCanvas(mapa);
                c.Clear(new SKColor(96, 116, 146));
                using var blanca = new SKPaint { Color = SKColors.White, IsAntialias = true };
                using var grande = new SKFont(Letra(), 56);
                c.DrawText("Banco del Ejemplo", 600, 150, SKTextAlign.Center, grande, blanca);
                c.DrawRect(new SKRect(120, 260, 1080, 1380), blanca);
                using var letra = new SKFont(Letra(), 30);
                using var tinta = new SKPaint { Color = new SKColor(40, 40, 40), IsAntialias = true };
                var azar = new Random(4);
                for (var y = 340; y < 1320; y += 62)
                {
                    c.DrawText(Palabras[azar.Next(Palabras.Length)] + " " + Palabras[azar.Next(Palabras.Length)], 170, y, SKTextAlign.Left, letra, tinta);
                    c.DrawText(azar.Next(1000, 99999).ToString(), 1030, y, SKTextAlign.Right, letra, tinta);
                }
                return mapa;
            }
            default:
                throw new ArgumentOutOfRangeException(nameof(cual));
        }
    }

    /// <summary>Una tarjeta (la hoja de <see cref="HojaSobre"/> achicada) sobre un fondo liso de 1200 × 1600, con un título arriba si se da.</summary>
    private static SKBitmap TarjetaSobre(SKColor fondo, SKColor tarjeta, int textura, string? titulo)
    {
        using var hoja = HojaSobre(tarjeta, Contenido.Parrafos, AlineacionDelTexto.Izquierda, textura);
        var mapa = new SKBitmap(new SKImageInfo(1200, 1600, SKColorType.Rgba8888, SKAlphaType.Premul));
        using var c = new SKCanvas(mapa);
        c.Clear(fondo);
        if (titulo is not null)
        {
            using var blanca = new SKPaint { Color = SKColors.White, IsAntialias = true };
            using var grande = new SKFont(Letra(), 56);
            c.DrawText(titulo, 600, 150, SKTextAlign.Center, grande, blanca);
        }
        using var imagen = SKImage.FromBitmap(hoja);
        c.DrawImage(imagen, new SKRect(0, 0, hoja.Width, hoja.Height), new SKRect(120, 260, 1080, 260 + 960f * hoja.Height / hoja.Width),
            new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        return mapa;
    }

    /// <summary>Una hoja con el texto de <see cref="Hoja"/> sobre un fondo de color (con textura si se pide), sin el blanco del papel.</summary>
    private static SKBitmap HojaSobre(SKColor fondo, Contenido contenido, AlineacionDelTexto alineacion, int textura)
    {
        using var hoja = Hoja(contenido, alineacion);
        var mapa = new SKBitmap(hoja.Info);
        var px = mapa.GetPixelSpan();
        var azar = new Random(6);
        for (var i = 0; i < px.Length; i += 4)
        {
            var t = textura > 0 ? Normal(azar) * textura : 0;
            px[i] = (byte)Math.Clamp(fondo.Red + t, 0, 255);
            px[i + 1] = (byte)Math.Clamp(fondo.Green + t, 0, 255);
            px[i + 2] = (byte)Math.Clamp(fondo.Blue + t, 0, 255);
            px[i + 3] = 255;
        }
        using var c = new SKCanvas(mapa);
        using var imagen = SKImage.FromBitmap(hoja);
        // El texto encima: lo claro de la hoja no tapa el fondo.
        using var multiplicar = new SKPaint { BlendMode = SKBlendMode.Multiply };
        c.DrawImage(imagen, 0, 0, new SKSamplingOptions(SKFilterMode.Nearest), multiplicar);
        return mapa;
    }

    public static byte[] DeWhatsApp(Digital cual)
    {
        if (cual >= Digital.VolantePastel)
        {
            using var diseno = Diseno(cual);
            return Codificar(diseno, cual is Digital.InvitacionKraft or Digital.TarjetaKraftSobreNegro ? SKEncodedImageFormat.Jpeg : SKEncodedImageFormat.Png, 85);
        }
        switch (cual)
        {
            case Digital.PaginaLimpia:
            {
                using var hoja = Hoja();
                return Codificar(hoja, SKEncodedImageFormat.Png);
            }
            case Digital.Dibujo:
            {
                using var mapa = new SKBitmap(new SKImageInfo(1200, 900, SKColorType.Rgba8888, SKAlphaType.Premul));
                using (var c = new SKCanvas(mapa))
                {
                    c.Clear(new SKColor(250, 240, 200));
                    var azar = new Random(2);
                    for (var k = 0; k < 40; k++)
                    {
                        using var p = new SKPaint { Color = new SKColor((byte)azar.Next(256), (byte)azar.Next(256), (byte)azar.Next(256)), IsAntialias = true };
                        c.DrawCircle(azar.Next(1200), azar.Next(900), azar.Next(20, 140), p);
                    }
                }
                return Codificar(mapa, SKEncodedImageFormat.Jpeg);
            }
            case Digital.Invitacion:
            {
                using var mapa = new SKBitmap(new SKImageInfo(1080, 1350, SKColorType.Rgba8888, SKAlphaType.Premul));
                using (var c = new SKCanvas(mapa))
                {
                    c.Clear(new SKColor(85, 64, 106));
                    using var clara = new SKPaint { Color = new SKColor(240, 225, 180), IsAntialias = true };
                    using var letra = new SKFont(Letra(), 40);
                    var azar = new Random(8);
                    for (var y = 200; y < 1200; y += 70)
                    {
                        var texto = string.Join(" ", Enumerable.Range(0, azar.Next(2, 6)).Select(_ => Palabras[azar.Next(Palabras.Length)]));
                        c.DrawText(texto, (1080 - letra.MeasureText(texto)) / 2, y, SKTextAlign.Left, letra, clara);
                    }
                }
                return Codificar(mapa, SKEncodedImageFormat.Jpeg);
            }
            case Digital.Recibo:
            {
                using var hoja = Hoja(encabezado: true, encabezadoHastaLaOrilla: true);
                using (var c = new SKCanvas(hoja))
                using (var foto = new SKPaint { Color = new SKColor(150, 120, 100) })
                    c.DrawRect(new SKRect(900, 300, 1150, 600), foto);
                return Codificar(hoja, SKEncodedImageFormat.Jpeg);
            }
            case Digital.TablaAcostada:
            {
                using var hoja = Hoja(Contenido.Tabla);
                using var acostada = new SKBitmap(new SKImageInfo(1650, 1100, SKColorType.Rgba8888, SKAlphaType.Premul));
                using (var c = new SKCanvas(acostada))
                using (var imagen = SKImage.FromBitmap(hoja))
                {
                    c.Clear(SKColors.White);
                    c.DrawImage(imagen, new SKRect(0, 0, 1275, 1100), new SKRect(0, 0, 1650, 1100));
                }
                return Codificar(acostada, SKEncodedImageFormat.Png);
            }
            default:
            {
                using var hoja = Hoja();
                using var conFondo = new SKBitmap(hoja.Info);
                using (var c = new SKCanvas(conFondo))
                {
                    c.Clear(new SKColor(250, 249, 245));
                    using var tenue = new SKPaint { Color = new SKColor(200, 230, 205), Style = SKPaintStyle.Stroke, StrokeWidth = 3, IsAntialias = true };
                    for (var k = -1650; k < 1275 + 1650; k += 14)
                        c.DrawLine(k, 0, k + 400, 1650, tenue);
                    using var imagen = SKImage.FromBitmap(hoja);
                    // El texto encima: lo claro de la hoja no tapa el fondo.
                    using var multiplicar = new SKPaint { BlendMode = SKBlendMode.Multiply };
                    c.DrawImage(imagen, 0, 0, multiplicar);
                }
                return Codificar(conFondo, SKEncodedImageFormat.Jpeg, 85);
            }
        }
    }
}
