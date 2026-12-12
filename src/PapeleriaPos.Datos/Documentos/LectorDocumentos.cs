using System.Globalization;
using PapeleriaPos.Nucleo.Inventario;

namespace PapeleriaPos.Datos.Documentos;

/// <summary>Un renglón como viene en el documento del proveedor. El importe ya lleva impuestos y descuentos.</summary>
/// <param name="Servicio">
/// El concepto es un servicio, no mercancía (un flete, el empaque, una maniobra): en el CFDI, su clave de unidad es de servicio
/// (E48, ACT) o su clave de producto es de las de servicios del SAT (de la 70000000 en adelante). Solo lo sabe el XML.
/// </param>
/// <param name="BaseCentavos">
/// Lo que cobra sin impuestos (importe − descuento): con eso se reparte un cargo del proveedor (<see cref="CargosQueSeReparten"/>), que
/// el proveedor calcula sobre el costo sin IVA. Solo lo sabe el XML; vacío en un PDF.
/// </param>
public sealed record LineaLeida(
    string? Codigo, string Descripcion, string? Unidad, decimal Cantidad, long ImporteCentavos, bool Servicio = false, long? BaseCentavos = null);

/// <param name="Avisos">Lo que conviene revisar de la lectura, para mostrarlo junto a los renglones.</param>
/// <param name="SustituyeA">Los folios fiscales que este documento sustituye (<c>TipoRelacion="04"</c> en CFDI), en mayúsculas.</param>
public sealed record DocumentoLeido(
    TipoDocumentoProveedor Tipo, string? Folio, string? Uuid, string? RfcEmisor, string? NombreEmisor, long? TotalCentavos, IReadOnlyList<LineaLeida> Lineas,
    IReadOnlyList<string> Avisos, IReadOnlyList<string>? SustituyeA = null);

/// <summary>
/// Lee el documento del proveedor (docs/fase-2-inventario.md, entrega 2): el XML de una factura o el PDF de una nota.
/// Los errores son para mostrarlos tal cual (InvalidOperationException).
/// </summary>
public static class LectorDocumentos
{
    public const int BytesMaximos = 10 * 1024 * 1024;

    public static DocumentoLeido Leer(byte[] contenido)
    {
        if (contenido.Length == 0)
            throw new InvalidOperationException("El archivo está vacío.");
        if (contenido.Length > BytesMaximos)
            throw new InvalidOperationException("El archivo pesa más de 10 MB.");
        var inicio = contenido.AsSpan(0, Math.Min(contenido.Length, 1024));
        if (inicio.IndexOf("%PDF"u8) >= 0)
            return LectorNotaPdf.Leer(contenido);
        if (inicio.IndexOf("<"u8) >= 0)
            return LectorCfdi.Leer(contenido);
        throw new InvalidOperationException("El archivo no es el XML de una factura ni un PDF.");
    }

    internal static long Centavos(decimal pesos) => (long)Math.Round(pesos * 100, MidpointRounding.AwayFromZero);

    internal static decimal? Decimal(string? texto) =>
        decimal.TryParse(texto, NumberStyles.Number, CultureInfo.InvariantCulture, out var valor) ? valor : null;
}
