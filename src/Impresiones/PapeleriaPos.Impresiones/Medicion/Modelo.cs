// Traído de Control Print (src/ControlPrint.Core/Analysis): lo que mide el agente y usa el cálculo de costos.

namespace PapeleriaPos.Impresiones.Medicion;

/// <summary>Configuración de impresión de un trabajo, en términos del Print Schema de Windows.</summary>
public sealed record JobSettings
{
    /// <summary>Nombre local de la opción de calidad (Draft, Standard, StandardVivid, HighQuality, AdvancedSetting).</summary>
    public string Quality { get; init; } = "Standard";

    /// <summary>Nombre local del tipo de papel (Plain, PhotographicHighGloss, ThickPaper, ...).</summary>
    public string MediaType { get; init; } = "Plain";

    /// <summary>Nombre local del tamaño (NorthAmericaLetter, ISOA4, MexicoOficio, ...).</summary>
    public string MediaSizeName { get; init; } = "NorthAmericaLetter";

    public double MediaWidthMm { get; init; } = 215.9;
    public double MediaHeightMm { get; init; } = 279.4;
    public bool Color { get; init; } = true;
    public bool Duplex { get; init; }
    public int Copies { get; init; } = 1;
    public int PagesPerSheet { get; init; } = 1;

    /// <summary>
    /// Con el «Póster» del driver (2026-11-30): las hojas en que sale cada página (2×2 son 4); 1 sin póster. Cada una lleva la tinta de su
    /// página (la imagen crece al tamaño de la hoja). Ver <see cref="DevModeDelDriver.HojasDelPoster"/>.
    /// </summary>
    public int PosterSheets { get; init; } = 1;

    /// <summary>Indica si los datos vinieron del PrintTicket (true) o del DEVMODE público (false).</summary>
    public bool FromPrintTicket { get; init; }
}

/// <summary>Cobertura de tinta estimada para una página. Fracciones 0..1 sobre el área imprimible.</summary>
public sealed record PageCoverage(double C, double M, double Y, double K, double Gray, double AreaSqIn, bool HasColor)
{
    public bool IsBlank => K == 0 && C == 0 && M == 0 && Y == 0;

    /// <summary>
    /// Ancho y alto de la página en pulgadas, cuando se conocen: los pone Cotizar (la página del PDF, 2026-11-08) para ajustarla a la
    /// hoja como lo hace el programa que imprime. El agente no los necesita (mide el área imprimible).
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public double? WidthIn { get; init; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public double? HeightIn { get; init; }

    /// <summary>
    /// La tinta de la página en 12×12 celdas, mientras se mide (P3-a, 2026-12-07): el agente las pide solo con póster (Cotizar todavía no). No se
    /// guarda ni viaja: de ellas salen <see cref="Sheets"/>.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public InkCells? Cells { get; init; }

    /// <summary>
    /// Con póster, la cobertura de cada una de sus hojas (P3-a, 2026-12-07; <see cref="PosterGrid"/>). Solo para verla en la ficha: el cálculo
    /// del costo y el precio no la lee (cada hoja sigue llevando la cobertura de la página). Vacía sin póster o de un agente de antes.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<SheetCoverage>? Sheets { get; init; }

    public static PageCoverage Estimated(double areaSqIn, bool color, double fraction) =>
        color ? new(fraction, fraction, fraction, fraction, fraction, areaSqIn, true)
              : new(0, 0, 0, fraction, fraction, areaSqIn, false);
}

public enum AnalysisLevel
{
    /// <summary>Estimación por número de páginas (sin contenido).</summary>
    Estimated = 1,
    /// <summary>Cobertura medida página por página desde el EMF.</summary>
    Measured = 2,
}

public sealed record JobAnalysis(
    JobSettings Settings,
    IReadOnlyList<PageCoverage> Pages,
    AnalysisLevel Level,
    byte[]? Thumbnail,
    string? Note,
    TimeSpan Elapsed,
    int ThumbnailPage = 0);

public sealed class AnalysisOptions
{
    /// <summary>
    /// Resolución de rasterizado para medir cobertura. Comparado con la imagen que el driver manda a la
    /// impresora (600 dpi): a 300 dpi el texto difiere &lt; 1 % (8.24 % vs 8.19 %); a 100 dpi el texto delgado
    /// se adelgaza y subestima ~30 %. Costo: ~36 ms y ~32 MB temporales por página carta.
    /// </summary>
    public double Dpi { get; init; } = 300;
    public int ThumbnailMaxSide { get; init; } = 320;
    /// <summary>Cobertura supuesta por canal cuando no hay contenido que medir.</summary>
    public double FallbackCoverage { get; init; } = 0.05;
    /// <summary>Límite de páginas a rasterizar; las restantes usan el promedio medido.</summary>
    public int MaxMeasuredPages { get; init; } = 500;
}

