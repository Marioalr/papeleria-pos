using System.Globalization;
using System.Text.Json.Serialization;

namespace PapeleriaPos.Nucleo.Imagenes;

/// <summary>El fondo que se le pone a la persona en «Quitar fondo» (docs/propuestas/quitar-fondo-interfaz.md, «Los controles»).</summary>
public enum FondoNuevo
{
    Blanco,
    Azul,

    /// <summary>Sin fondo: el PNG lleva la transparencia, y en Word queda lo que haya detrás (la hoja).</summary>
    Transparente,

    /// <summary>El color de <see cref="AjustesDeQuitarFondo.OtroColor"/>.</summary>
    Otro,
}

/// <summary>
/// Lo que la ventanita de «Quitar fondo» recuerda en cada caja: el fondo, el borde y la orilla de la vez pasada.
/// </summary>
public sealed record AjustesDeQuitarFondo
{
    /// <summary>El azul de fábrica. Por decidir con el dueño (algunos documentos piden un tono): se cambia con «Otro».</summary>
    public const string ColorAzul = "#3B6FD8";

    /// <summary>Los que ofrece «Otro» de un toque: gris claro, crema, celeste y rojo.</summary>
    public static readonly IReadOnlyList<string> OtrosColores = ["#D9D9D9", "#F3E6C8", "#B9D7F0", "#C0392B"];

    /// <summary>El borde va de −5 (come orilla) a +5 (deja más).</summary>
    public const int BordeMaximo = 5;

    public FondoNuevo Fondo { get; init; } = FondoNuevo.Blanco;

    public string OtroColor { get; init; } = OtrosColores[0];

    public int Borde { get; init; }

    /// <summary>Suave (de fábrica, para el pelo) o dura (ropa lisa, uniformes).</summary>
    public bool OrillaSuave { get; init; } = true;

    /// <summary>
    /// Las medidas para documentos de la lista. Las de fábrica son las comunes; el dueño las cambia con «Editar medidas…» (por revisar con
    /// él: cada dependencia pide la suya).
    /// </summary>
    public IReadOnlyList<MedidaDeDocumento> Medidas { get; init; } = MedidasDeFabrica;

    public static readonly IReadOnlyList<MedidaDeDocumento> MedidasDeFabrica =
    [
        new("Infantil", 2.5, 3),
        new("Credencial", 3.5, 4.5),
    ];

    /// <summary>El nombre de la medida elegida; null es «Foto entera».</summary>
    public string? Medida { get; init; }

    /// <summary>
    /// Cuántas fotos lleva la tira (de 1 a <see cref="CopiasMaximas"/>), una al lado de la otra. No se recuerda: con una medida empieza en
    /// <see cref="FotosDeLaTira"/> y se cambia en el momento (el dueño, 2026-11-29); la foto entera, en 1.
    /// </summary>
    public int Copias { get; init; } = 1;

    public const int CopiasMaximas = 30;

    /// <summary>La tira de siempre para fotos de documento.</summary>
    public const int FotosDeLaTira = 6;

    /// <summary>La medida elegida, si sigue en la lista.</summary>
    [JsonIgnore]
    public MedidaDeDocumento? MedidaElegida => Medida is null ? null : Medidas.FirstOrDefault(m => m.Nombre == Medida);

    public AjustesDeQuitarFondo ConCopias(int copias) => this with { Copias = Math.Clamp(copias, 1, CopiasMaximas) };

    public AjustesDeQuitarFondo ConBorde(int borde) => this with { Borde = Math.Clamp(borde, -BordeMaximo, BordeMaximo) };

    /// <summary>El color de atrás en RGB; null con <see cref="FondoNuevo.Transparente"/>. Un «otro» que no se entiende queda blanco.</summary>
    [JsonIgnore]
    public (byte R, byte G, byte B)? ColorDeFondo => Fondo switch
    {
        FondoNuevo.Transparente => null,
        FondoNuevo.Azul => LeerColor(ColorAzul),
        FondoNuevo.Otro => LeerColor(OtroColor) ?? (255, 255, 255),
        _ => (255, 255, 255),
    };

    /// <summary>«#RRGGBB» (con o sin #). Null si no lo es.</summary>
    public static (byte R, byte G, byte B)? LeerColor(string? texto)
    {
        var t = texto?.Trim().TrimStart('#') ?? "";
        if (t.Length != 6 || !int.TryParse(t, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var v))
            return null;
        return ((byte)(v >> 16), (byte)(v >> 8), (byte)v);
    }

    /// <summary>Para el registro diario: «fondo blanco, borde −2, orilla dura».</summary>
    public string Resumen()
    {
        var fondo = Fondo switch
        {
            FondoNuevo.Azul => "fondo azul",
            FondoNuevo.Transparente => "sin fondo",
            FondoNuevo.Otro => $"fondo {OtroColor}",
            _ => "fondo blanco",
        };
        var borde = Borde == 0 ? "" : $", borde {(Borde > 0 ? "+" : "−")}{Math.Abs(Borde)}";
        var medida = MedidaElegida is { } m ? $", {m.Texto}" : "";
        var copias = Copias > 1 ? $", tira de {Copias}" : "";
        return $"{fondo}{borde}{(OrillaSuave ? "" : ", orilla dura")}{medida}{copias}";
    }
}
