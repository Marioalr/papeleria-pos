using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace PapeleriaPos.Impresiones;

/// <summary>
/// Un servicio que se reconoce por el nombre de lo que se imprimió (2026-11-28; docs/propuestas/servicios-en-las-impresiones.md): la
/// CURP, el recibo de CFE, la constancia del SAT… Solo se <b>sugiere</b>: el dueño pidió que nunca se marque solo.
/// </summary>
/// <param name="Clave">Para el código y las pruebas: «curp», «recibo-cfe».</param>
/// <param name="Nombre">Como se dice en la tienda y en la tarjeta de F2: «CURP», «Recibo de CFE».</param>
/// <param name="CodigoProducto">El producto con que se cobra hoy en eleventa (CURP, RECIBO, ACTA), si hay uno; vacío si no.</param>
public sealed record ServicioReconocido(string Clave, string Nombre, string? CodigoProducto);

/// <summary>
/// Reconoce los servicios con el Estado por el nombre del documento (2026-11-28). Con los 3,438 trabajos de Control Print (del 26 de
/// septiembre al 20 de noviembre) reconoce 562: 404 CURP, 108 recibos de CFE, 18 constancias del SAT, 17 citas, 10 vigencias del IMSS y
/// 5 actas, y ninguno que no lo fuera (los revisados a mano: «acta constitutiva», «acta de no verificativo», «comprobante fiscal», un CFDI
/// con la CURP en el nombre, quedan fuera).
/// <para>
/// Lo de «pocas hojas y menos de $20» (el dueño) no sirve solo: se cumple en el 83 % de todo lo demás. Aquí sirve de freno:
/// con más de <see cref="MaximoCaras"/> caras no se sugiere aunque se llame «curp» (sería otra cosa, como un expediente).
/// </para>
/// <para>
/// No se sugiere lo de un trámite del POS («T-0042 · CURP»): ese ya se cobra con su producto, y sus copias de más, como impresión.
/// </para>
/// </summary>
public static class ServiciosReconocidos
{
    /// <summary>Con más caras que esto, no se sugiere: un servicio con el Estado son una o dos hojas (todas las de Control Print, 5 o menos).</summary>
    public const int MaximoCaras = 5;

    public static ServicioReconocido Curp { get; } = new("curp", "CURP", "CURP");
    public static ServicioReconocido ReciboCfe { get; } = new("recibo-cfe", "Recibo de CFE", "RECIBO");
    public static ServicioReconocido ActaNacimiento { get; } = new("acta", "Acta de nacimiento", "ACTA");
    public static ServicioReconocido ConstanciaSat { get; } = new("constancia-sat", "Constancia del SAT", null);
    public static ServicioReconocido VigenciaImss { get; } = new("vigencia-imss", "Vigencia del IMSS", null);
    public static ServicioReconocido Cita { get; } = new("cita", "Cita", null);

    private const string CurpEscrita = "[a-z]{4}[0-9]{6}[hm][a-z]{5}[a-z0-9][0-9]";

    private static string Palabra(string palabra) => $"(^|[^a-z]){palabra}([^a-z]|$)";

    /// <summary>Cada servicio con lo que lo reconoce y lo que no lo deja (sobre el nombre sin acentos ni mayúsculas). En este orden: el acta antes que la CURP («…_nacimiento.pdf» lleva la CURP).</summary>
    private static readonly (ServicioReconocido Servicio, Regex Si, Regex? No)[] Reglas =
    [
        (ActaNacimiento, Regla(@"acta ?(de )?nacimiento|actanacimiento|_nacimiento\.|^nacimiento"), Regla("constitutiva|verificativo|estadistica")),
        (ConstanciaSat, Regla($@"idcgeneraconstancia|situacion ?fiscal|{Palabra("csf")}|^constancia_[a-z0-9]{{12,18}}([^a-z0-9]|$)"), null),
        (VigenciaImss, Regla("vigencia ?(de )?derechos|derechohabiencia|semanas ?cotizadas"), null),
        (ReciboCfe, Regla($"recibo[ _-]?cfe|{Palabra("cfe")}"), null),
        (Cita, Regla("cita[ _-]?verificacion|acusecita|citas en linea"), null),
        (Curp, Regla($@"{Palabra("curp")}|^{CurpEscrita}(\.pdf|$| \([0-9]+\))"), Regla("cfdi|factura")),
    ];

    /// <summary>Para elegir en F2, del más común al menos (con los datos de Control Print); las reglas van en otro orden.</summary>
    public static IReadOnlyList<ServicioReconocido> Todos { get; } = [Curp, ReciboCfe, ActaNacimiento, ConstanciaSat, VigenciaImss, Cita];

    /// <summary>Lo que no se reconoce por el nombre (una cita, una actualización, una transcripción): se marca a mano, con su nota.</summary>
    public static ServicioReconocido Otro { get; } = new("otro", "Otro servicio", null);

    /// <summary>El de una clave (los reconocidos y «otro»); vacío si no hay.</summary>
    public static ServicioReconocido? PorClave(string? clave) =>
        clave == Otro.Clave ? Otro : Todos.FirstOrDefault(s => s.Clave == clave);

    private static Regex Regla(string patron) => new(patron, RegexOptions.CultureInvariant | RegexOptions.Compiled);

    /// <summary>
    /// El servicio que parece ser, por el nombre del documento; vacío si no parece ninguno.
    /// </summary>
    /// <param name="caras">Las caras que salieron, si se saben (en Control Print no llegan): con más de <see cref="MaximoCaras"/>, ninguno.</param>
    public static ServicioReconocido? De(string? documento, int? caras)
    {
        if (string.IsNullOrWhiteSpace(documento) || caras > MaximoCaras || TrabajoDeTramite.SeLlamaComoUnTramite(documento))
            return null;
        var nombre = Normalizar(documento);
        foreach (var (servicio, si, no) in Reglas)
        {
            if (si.IsMatch(nombre) && no?.IsMatch(nombre) != true)
                return servicio;
        }
        return null;
    }

    /// <summary>Sin acentos, en minúsculas y con un solo espacio entre palabras.</summary>
    private static string Normalizar(string texto)
    {
        var sb = new StringBuilder(texto.Length);
        foreach (var c in texto.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                sb.Append(char.ToLowerInvariant(c));
        }
        return string.Join(' ', sb.ToString().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }
}
