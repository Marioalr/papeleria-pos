using System.Xml;
using System.Xml.Linq;
using PapeleriaPos.Nucleo.Inventario;

namespace PapeleriaPos.Datos.Documentos;

/// <summary>
/// El XML de una factura (CFDI 3.3 o 4.0). Cada concepto trae su clave del proveedor (NoIdentificacion), cantidad,
/// unidad e importe; el costo de cada renglón es lo que se paga: importe − descuento + impuestos trasladados (IVA, IEPS). Un
/// concepto que es un servicio (el flete, el empaque) se marca (<see cref="LineaLeida.Servicio"/>): no es mercancía. Lo que no
/// se usa (la clave de producto del SAT, el valor unitario, la forma y el método de pago, el receptor, la adenda del
/// proveedor) se queda en el XML, que se guarda tal cual con la compra.
/// </summary>
public static class LectorCfdi
{
    private static readonly XNamespace Timbre = "http://www.sat.gob.mx/TimbreFiscalDigital";

    public static DocumentoLeido Leer(byte[] contenido)
    {
        XDocument xml;
        try
        {
            // Sin DTD: un XML que llega de fuera no expande entidades.
            using var lector = XmlReader.Create(new MemoryStream(contenido), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            xml = XDocument.Load(lector);
        }
        catch (XmlException)
        {
            throw new InvalidOperationException("El XML está dañado o no es una factura.");
        }
        var raiz = xml.Root;
        if (raiz is null || raiz.Name.LocalName != "Comprobante" || !raiz.Name.NamespaceName.StartsWith("http://www.sat.gob.mx/cfd/", StringComparison.Ordinal))
            throw new InvalidOperationException("El XML no es una factura (CFDI).");
        var cfd = raiz.Name.Namespace;
        if (Texto(raiz, "TipoDeComprobante") is { } tipo && tipo != "I")
            throw new InvalidOperationException(tipo == "E"
                ? "Es una nota de crédito, no una factura de compra."
                : $"Es un comprobante de tipo «{tipo}», no una factura de compra.");

        var avisos = new List<string>();
        var tipoCambio = 1m;
        if (Texto(raiz, "Moneda") is { } moneda && moneda is not "MXN" and not "XXX")
        {
            tipoCambio = Numero(raiz, "TipoCambio") ?? throw new InvalidOperationException($"La factura es en {moneda} y no trae el tipo de cambio.");
            avisos.Add($"La factura es en {moneda}: se pasó a pesos al tipo de cambio {tipoCambio}.");
        }

        var lineas = new List<LineaLeida>();
        foreach (var concepto in raiz.Elements(cfd + "Conceptos").Elements(cfd + "Concepto"))
        {
            var descripcion = Texto(concepto, "Descripcion") ?? "";
            var cantidad = Math.Round(Numero(concepto, "Cantidad") ?? 0, 3, MidpointRounding.AwayFromZero);
            if (cantidad <= 0)
            {
                avisos.Add($"«{descripcion}» no trae cantidad: no se tomó.");
                continue;
            }
            var traslados = concepto.Elements(cfd + "Impuestos").Elements(cfd + "Traslados").Elements(cfd + "Traslado").Sum(t => Numero(t, "Importe") ?? 0);
            var sinImpuestos = (Numero(concepto, "Importe") ?? 0) - (Numero(concepto, "Descuento") ?? 0);
            lineas.Add(new LineaLeida(Texto(concepto, "NoIdentificacion"), descripcion, Texto(concepto, "Unidad") ?? Texto(concepto, "ClaveUnidad"), cantidad,
                LectorDocumentos.Centavos((sinImpuestos + traslados) * tipoCambio), EsServicio(Texto(concepto, "ClaveUnidad"), Texto(concepto, "ClaveProdServ")),
                LectorDocumentos.Centavos(sinImpuestos * tipoCambio)));
        }
        if (lineas.Count == 0)
            throw new InvalidOperationException("La factura no trae conceptos.");
        // Cada concepto se redondea por su lado: hasta un centavo por concepto no es diferencia.
        // Si la factura trae impuestos retenidos (p. ej. en flete o servicios), el Total ya los descuenta (auditoría 2, A13-57).
        var retencionesCentavos = Retenciones(raiz, cfd, tipoCambio);
        var sumaLineas = lineas.Sum(l => l.ImporteCentavos);
        if (Numero(raiz, "Total") is { } totalFactura && LectorDocumentos.Centavos(totalFactura * tipoCambio) is var totalDeLaFactura
            && Math.Abs(sumaLineas - retencionesCentavos - totalDeLaFactura) > lineas.Count)
            avisos.Add($"La suma de los conceptos ({AlertasTelegram.Dinero(sumaLineas)}) no es el total de la factura ({AlertasTelegram.Dinero(totalDeLaFactura)}): "
                + "puede traer retenciones o un descuento general. Revisa los costos.");

        var sustituye = Sustituidos(raiz, cfd);
        var emisor = raiz.Element(cfd + "Emisor");
        var folio = $"{Texto(raiz, "Serie")}{Texto(raiz, "Folio")}";
        return new DocumentoLeido(TipoDocumentoProveedor.Xml, folio.Length == 0 ? null : folio,
            raiz.Descendants(Timbre + "TimbreFiscalDigital").Select(t => Texto(t, "UUID")).FirstOrDefault(u => u is not null)?.ToUpperInvariant(),
            emisor is null ? null : Texto(emisor, "Rfc")?.ToUpperInvariant(), emisor is null ? null : Texto(emisor, "Nombre"),
            Numero(raiz, "Total") is { } total ? LectorDocumentos.Centavos(total * tipoCambio) : null, lineas, avisos,
            sustituye.Count == 0 ? null : sustituye);
    }

    private static long Retenciones(XElement raiz, XNamespace cfd, decimal tipoCambio)
    {
        var delComprobante = raiz.Element(cfd + "Impuestos") is { } impuestos ? Numero(impuestos, "TotalImpuestosRetenidos") : null;
        var retenciones = delComprobante ?? raiz.Elements(cfd + "Conceptos").Elements(cfd + "Concepto")
            .Elements(cfd + "Impuestos").Elements(cfd + "Retenciones").Elements(cfd + "Retencion")
            .Sum(r => Numero(r, "Importe") ?? 0);
        return retenciones > 0 ? LectorDocumentos.Centavos(retenciones * tipoCambio) : 0;
    }

    /// <summary>
    /// Los folios fiscales que esta factura sustituye (<c>CfdiRelacionados</c> con <c>TipoRelacion="04"</c>), en mayúsculas.
    /// Si el archivo no es un CFDI de ingreso válido, regresa vacío.
    /// </summary>
    internal static IReadOnlyList<string> Sustituidos(byte[] contenido)
    {
        if (contenido.Length == 0)
            return [];
        try
        {
            using var lector = XmlReader.Create(new MemoryStream(contenido), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            var raiz = XDocument.Load(lector).Root;
            if (raiz is null || raiz.Name.LocalName != "Comprobante" || !raiz.Name.NamespaceName.StartsWith("http://www.sat.gob.mx/cfd/", StringComparison.Ordinal))
                return [];
            if (Texto(raiz, "TipoDeComprobante") is { } tipo && tipo != "I")
                return [];
            return Sustituidos(raiz, raiz.Name.Namespace);
        }
        catch (XmlException)
        {
            return [];
        }
    }

    private static IReadOnlyList<string> Sustituidos(XElement raiz, XNamespace cfd) =>
        raiz.Elements(cfd + "CfdiRelacionados")
            .Where(g => Texto(g, "TipoRelacion") == "04")
            .Elements(cfd + "CfdiRelacionado")
            .Select(r => Texto(r, "UUID")?.ToUpperInvariant())
            .Where(u => u is not null)
            .Cast<string>()
            .Distinct(StringComparer.Ordinal)
            .ToList();

    /// <summary>
    /// Un servicio, no mercancía: la unidad de servicio (E48) o de actividad (ACT), o una clave de producto de las de servicios
    /// del catálogo del SAT (los segmentos 70 a 95). 01010101 («no existe en el catálogo») no dice nada: se toma como mercancía.
    /// </summary>
    public static bool EsServicio(string? claveUnidad, string? claveProdServ) =>
        claveUnidad?.ToUpperInvariant() is "E48" or "ACT"
        || claveProdServ is { Length: 8 } clave && clave.All(char.IsAsciiDigit) && int.Parse(clave[..2], System.Globalization.CultureInfo.InvariantCulture) >= 70;

    private static string? Texto(XElement elemento, string atributo) =>
        elemento.Attribute(atributo)?.Value.Trim() is { Length: > 0 } valor ? valor : null;

    private static decimal? Numero(XElement elemento, string atributo) => LectorDocumentos.Decimal(Texto(elemento, atributo));
}
