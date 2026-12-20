using System.Text;
using PapeleriaPos.Datos.Documentos;
using PapeleriaPos.Nucleo.Inventario;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

namespace PapeleriaPos.Pruebas.Datos;

public class DocumentoProveedorTests
{
    /// <summary>Una factura CFDI 4.0 mínima: los conceptos van tal cual, con su IVA trasladado.</summary>
    public static byte[] Factura(string uuid, string rfc = "DEC010101AB1", string tipo = "I", string moneda = "MXN", string? tipoCambio = null,
        string total = "116.00", params string[] conceptos) =>
        Encoding.UTF8.GetBytes($"""
            <?xml version="1.0" encoding="UTF-8"?>
            <cfdi:Comprobante xmlns:cfdi="http://www.sat.gob.mx/cfd/4" xmlns:tfd="http://www.sat.gob.mx/TimbreFiscalDigital" Version="4.0"
                Serie="F" Folio="1234" Fecha="2026-10-07T10:00:00" SubTotal="100.00" Moneda="{moneda}" {(tipoCambio is null ? "" : $"TipoCambio=\"{tipoCambio}\"")}
                Total="{total}" TipoDeComprobante="{tipo}">
              <cfdi:Emisor Rfc="{rfc}" Nombre="DISTRIBUIDORA ESCOLAR DEL CENTRO" RegimenFiscal="601" />
              <cfdi:Receptor Rfc="XAXX010101000" Nombre="PAPELERIA" UsoCFDI="G01" />
              <cfdi:Conceptos>{string.Concat(conceptos)}</cfdi:Conceptos>
              <cfdi:Complemento><tfd:TimbreFiscalDigital Version="1.1" UUID="{uuid}" /></cfdi:Complemento>
            </cfdi:Comprobante>
            """);

    public static string Concepto(string? clave, string descripcion, string cantidad, string unidad, string importe, string? iva, string? descuento = null) =>
        $"""
        <cfdi:Concepto ClaveProdServ="44121701" {(clave is null ? "" : $"NoIdentificacion=\"{clave}\"")} Cantidad="{cantidad}" ClaveUnidad="H87" Unidad="{unidad}"
            Descripcion="{descripcion}" ValorUnitario="1" Importe="{importe}" {(descuento is null ? "" : $"Descuento=\"{descuento}\"")} ObjetoImp="02">
          {(iva is null ? "" : $"""<cfdi:Impuestos><cfdi:Traslados><cfdi:Traslado Base="{importe}" Impuesto="002" TipoFactor="Tasa" TasaOCuota="0.160000" Importe="{iva}" /></cfdi:Traslados></cfdi:Impuestos>""")}
        </cfdi:Concepto>
        """;

    /// <summary>Un PDF con texto en posiciones dadas (renglón por renglón, de arriba abajo).</summary>
    public static byte[] Pdf(params (double Y, (double X, string Texto)[] Celdas)[] renglones)
    {
        var builder = new PdfDocumentBuilder();
        var fuente = builder.AddStandard14Font(Standard14Font.Helvetica);
        var pagina = builder.AddPage(PageSize.Letter);
        foreach (var (y, celdas) in renglones)
            foreach (var (x, texto) in celdas)
                pagina.AddText(texto, 10, new PdfPoint(x, y), fuente);
        return builder.Build();
    }

    [Fact]
    public void La_factura_trae_cada_concepto_con_lo_que_se_paga_incluido_el_iva()
    {
        var xml = Factura("aaaa1111-2222-3333-4444-555566667777", total: "528.80", conceptos:
        [
            Concepto("7508669136854", "PLUMA BIC AZUL CAJA C/12", "3", "CAJA", "232.758621", "37.241379"),
            Concepto("DEC-500", "CUADERNO PROFESIONAL 100 HOJAS", "10", "PIEZA", "200.00", "28.80", descuento: "20.00"),
            Concepto(null, "LIBRO SIN IVA", "2.5", "PIEZA", "50.00", null),
        ]);

        var leido = LectorDocumentos.Leer(xml);

        Assert.Equal(TipoDocumentoProveedor.Xml, leido.Tipo);
        Assert.Equal(("F1234", "AAAA1111-2222-3333-4444-555566667777", "DEC010101AB1"), (leido.Folio, leido.Uuid, leido.RfcEmisor));
        Assert.Equal(
        [
            new LineaLeida("7508669136854", "PLUMA BIC AZUL CAJA C/12", "CAJA", 3m, 27000, BaseCentavos: 23276),
            new LineaLeida("DEC-500", "CUADERNO PROFESIONAL 100 HOJAS", "PIEZA", 10m, 20880, BaseCentavos: 18000),
            new LineaLeida(null, "LIBRO SIN IVA", "PIEZA", 2.5m, 5000, BaseCentavos: 5000),
        ], leido.Lineas);
        Assert.Empty(leido.Avisos);
    }

    [Fact]
    public void La_factura_de_un_mayorista_se_lee_con_su_bom_su_adenda_y_el_servicio_marcado()
    {
        // Como la de ejemplo del dueño (2026-11-27), con datos ficticios: claves de 8 cifras, «Pieza» y «PIEZA», una caja que se cobra
        // como pieza («CJA/12»), un descuento, el flete como servicio (E48) y la adenda del proveedor.
        var xml = CfdiDePrueba.Factura("14bbcf61-0000-4928-a869-ba19f1646ea7",
        [
            new("09110001", "PISTOLA SILICON MINI GRIS BLISTER", 25, 40m),
            new("09110002", "CARTULINA NEON 50X70 VERDE", 50, 4m, Descuento: 20m, Unidad: "PIEZA"),
            new("09110003", "MARCADOR PIZARRA CINCEL NEGRO CJA/12", 1, 186.47m),
            new("09110099", "FLETE", 1, 131.07m, Unidad: "Unidad de servicio", ClaveUnidad: "E48", ClaveProdServ: "78101802"),
        ]);

        var leido = LectorDocumentos.Leer(xml);

        Assert.Equal(TipoDocumentoProveedor.Xml, leido.Tipo);
        Assert.Equal(("PGF20431", "14BBCF61-0000-4928-A869-BA19F1646EA7", CfdiDePrueba.Rfc, CfdiDePrueba.Nombre),
            (leido.Folio, leido.Uuid, leido.RfcEmisor, leido.NombreEmisor));
        Assert.Equal(
        [
            new LineaLeida("09110001", "PISTOLA SILICON MINI GRIS BLISTER", "Pieza", 25m, 116000),
            // Lo que se paga: importe − descuento + IVA (200 − 20 + 28.80).
            new LineaLeida("09110002", "CARTULINA NEON 50X70 VERDE", "PIEZA", 50m, 20880),
            new LineaLeida("09110003", "MARCADOR PIZARRA CINCEL NEGRO CJA/12", "Pieza", 1m, 21631),
            new LineaLeida("09110099", "FLETE", "Unidad de servicio", 1m, 15204, Servicio: true),
        ], leido.Lineas.Select(l => l with { BaseCentavos = null }));
        // El total cuadra con los conceptos: sin avisos.
        Assert.Empty(leido.Avisos);
        Assert.Equal(116000 + 20880 + 21631 + 15204, leido.TotalCentavos);
    }

    [Theory]
    [InlineData("E48", "78101802", true)]
    [InlineData("ACT", "14111514", true)]
    [InlineData("H87", "78101802", true)]
    [InlineData("H87", "80141600", true)]
    [InlineData("H87", "14111514", false)]
    [InlineData("XBX", "44121708", false)]
    [InlineData("H87", "01010101", false)]
    [InlineData(null, null, false)]
    public void Un_concepto_es_servicio_por_su_unidad_o_su_clave_del_sat(string? claveUnidad, string? claveProdServ, bool servicio) =>
        Assert.Equal(servicio, LectorCfdi.EsServicio(claveUnidad, claveProdServ));

    [Fact]
    public void Si_los_conceptos_no_suman_el_total_se_avisa()
    {
        // Una retención o un descuento general: el total de la factura no es la suma de lo que cobra cada concepto.
        var leido = LectorDocumentos.Leer(Factura("u-3", total: "100.00", conceptos: [Concepto("A1", "TINTA", "1", "PIEZA", "10.00", "1.60")]));
        Assert.Contains(leido.Avisos, a => a.Contains("$11.60") && a.Contains("$100.00") && a.Contains("Revisa los costos"));
    }

    [Fact]
    public void Una_factura_en_dolares_se_pasa_a_pesos_y_una_nota_de_credito_no_se_toma()
    {
        var dolares = LectorDocumentos.Leer(Factura("u-1", moneda: "USD", tipoCambio: "18.50", conceptos: [Concepto("A1", "TINTA", "1", "PIEZA", "10.00", "1.60")]));
        var credito = Assert.Throws<InvalidOperationException>(() => LectorDocumentos.Leer(Factura("u-2", tipo: "E", conceptos: [Concepto("A1", "TINTA", "1", "PIEZA", "10.00", null)])));
        var conDtd = Encoding.UTF8.GetBytes("""<?xml version="1.0"?><!DOCTYPE x [<!ENTITY a "aaaa">]><x>&a;</x>""");

        Assert.Equal(21460, Assert.Single(dolares.Lineas).ImporteCentavos);
        Assert.Contains(dolares.Avisos, a => a.Contains("USD"));
        Assert.Contains("nota de crédito", credito.Message);
        Assert.Throws<InvalidOperationException>(() => LectorDocumentos.Leer(conDtd));
        Assert.Throws<InvalidOperationException>(() => LectorDocumentos.Leer("hola"u8.ToArray()));
    }

    [Fact]
    public void Del_pdf_se_toman_los_renglones_que_cuadran_y_el_iva_se_reparte()
    {
        var pdf = Pdf(
            (720, [(40, "DISTRIBUIDORA ESCOLAR DEL CENTRO"), (400, "NOTA DE VENTA 5512")]),
            (690, [(40, "CLAVE"), (130, "DESCRIPCION"), (330, "CANT"), (380, "UNIDAD"), (440, "P.UNIT"), (510, "IMPORTE")]),
            (670, [(40, "DEC-PFA12"), (130, "PLUMA PUNTO FINO AZUL C/12"), (330, "3"), (380, "CAJA"), (440, "75.00"), (510, "225.00")]),
            (655, [(40, "7503505687545"), (130, "PLUMA PUNTO FINO NEGRO"), (330, "5"), (380, "PZA"), (440, "6.90"), (510, "34.50")]),
            (640, [(40, "CU-100"), (130, "CUADERNO 100 HOJAS RAYA"), (330, "12"), (380, "PZA"), (440, "1,050.00"), (510, "$12,600.00")]),
            (600, [(440, "SUBTOTAL"), (510, "12,859.50")]),
            (585, [(440, "IVA 16%"), (510, "2,057.52")]),
            (570, [(440, "TOTAL"), (510, "$14,917.02")]));

        var leido = LectorDocumentos.Leer(pdf);

        Assert.Equal(TipoDocumentoProveedor.Pdf, leido.Tipo);
        Assert.Equal(1491702, leido.TotalCentavos);
        Assert.Equal(["DEC-PFA12", "7503505687545", "CU-100"], leido.Lineas.Select(l => l.Codigo));
        Assert.Equal(["PLUMA PUNTO FINO AZUL C/12", "PLUMA PUNTO FINO NEGRO", "CUADERNO 100 HOJAS RAYA"], leido.Lineas.Select(l => l.Descripcion));
        Assert.Equal([3m, 5m, 12m], leido.Lineas.Select(l => l.Cantidad));
        Assert.Equal(["CAJA", "PZA", "PZA"], leido.Lineas.Select(l => l.Unidad));
        // Los precios venían sin IVA: cada renglón sube 16 % y entre todos dan el total.
        Assert.Equal([26100, 4002, 1461600], leido.Lineas.Select(l => l.ImporteCentavos));
        Assert.Equal(1491702, leido.Lineas.Sum(l => l.ImporteCentavos));
        Assert.Contains(leido.Avisos, a => a.Contains("repartió en proporción"));
    }

    [Fact]
    public void Una_nota_con_la_cantidad_primero_y_sin_claves_tambien_se_lee()
    {
        var pdf = Pdf(
            (700, [(40, "CANT"), (90, "DESCRIPCION"), (400, "PRECIO"), (480, "IMPORTE")]),
            (680, [(40, "2"), (90, "FOLDER CARTA CREMA"), (400, "$ 3.50"), (480, "$ 7.00")]),
            (665, [(40, "1"), (90, "ENGRAPADORA"), (400, "85.00"), (480, "85.00")]),
            (640, [(400, "TOTAL:"), (480, "92.00")]));

        var leido = LectorDocumentos.Leer(pdf);

        Assert.Equal(
        [
            new LineaLeida(null, "FOLDER CARTA CREMA", null, 2m, 700),
            new LineaLeida(null, "ENGRAPADORA", null, 1m, 8500),
        ], leido.Lineas);
        Assert.DoesNotContain(leido.Avisos, a => a.Contains("repartió"));
    }

    [Fact]
    public void Un_pdf_sin_texto_pide_capturar_a_mano()
    {
        var vacio = Pdf();

        var error = Assert.Throws<InvalidOperationException>(() => LectorDocumentos.Leer(vacio));

        Assert.Contains("captura la nota a mano", error.Message);
    }

    [Fact]
    public void Se_leen_los_folios_fiscales_que_sustituye_y_las_otras_relaciones_no()
    {
        var u1 = "11111111-1111-1111-1111-111111111111";
        var u2 = "22222222-2222-2222-2222-222222222222";
        var u3 = "33333333-3333-3333-3333-333333333333";
        var u4 = "44444444-4444-4444-4444-444444444444";
        var relacionados = $"""
            <cfdi:CfdiRelacionados TipoRelacion="01"><cfdi:CfdiRelacionado UUID="{u3}" /></cfdi:CfdiRelacionados>
            <cfdi:CfdiRelacionados TipoRelacion="04">
              <cfdi:CfdiRelacionado UUID="{u1.ToLowerInvariant()}" />
              <cfdi:CfdiRelacionado UUID="{u2}" />
            </cfdi:CfdiRelacionados>
            <cfdi:CfdiRelacionados TipoRelacion="04">
              <cfdi:CfdiRelacionado UUID="{u1}" />
            </cfdi:CfdiRelacionados>
            <cfdi:CfdiRelacionados TipoRelacion="07"><cfdi:CfdiRelacionado UUID="{u4}" /></cfdi:CfdiRelacionados>
            """;

        var leido = LectorDocumentos.Leer(CfdiDePrueba.Factura(Guid.NewGuid().ToString(), [new("A1", "LAPIZ", 1, 5m)], relacionadosXml: relacionados));
        var sinSustitucion = LectorDocumentos.Leer(CfdiDePrueba.Factura(Guid.NewGuid().ToString(), [new("A1", "LAPIZ", 1, 5m)],
            relacionadosXml: $"""<cfdi:CfdiRelacionados TipoRelacion="01"><cfdi:CfdiRelacionado UUID="{u3}" /></cfdi:CfdiRelacionados>"""));

        Assert.Equal([u1, u2], leido.SustituyeA);
        Assert.Null(sinSustitucion.SustituyeA);
    }

    [Fact]
    public void Del_pdf_total_de_piezas_no_sustituye_el_total_monetario()
    {
        var pdf = Pdf(
            (700, [(40, "CLAVE"), (130, "DESCRIPCION"), (330, "CANT"), (440, "P.UNIT"), (510, "IMPORTE")]),
            (680, [(40, "A1"), (130, "LAPIZ GRAFITO"), (330, "20"), (440, "5.00"), (510, "100.00")]),
            (650, [(440, "SUBTOTAL"), (510, "100.00")]),
            (635, [(440, "IVA 16%"), (510, "16.00")]),
            (620, [(440, "TOTAL"), (510, "$116.00")]),
            (605, [(40, "TOTAL DE PIEZAS:"), (160, "20")]));

        var leido = LectorDocumentos.Leer(pdf);

        Assert.Equal(11600, leido.TotalCentavos);
        Assert.Equal(11600, Assert.Single(leido.Lineas).ImporteCentavos);
    }

    [Fact]
    public void Del_pdf_con_subtotal_que_no_cuadra_no_reparte_la_diferencia()
    {
        var pdf = Pdf(
            (700, [(40, "CLAVE"), (130, "DESCRIPCION"), (330, "CANT"), (440, "P.UNIT"), (510, "IMPORTE")]),
            (680, [(40, "A1"), (130, "LAPIZ GRAFITO"), (330, "20"), (440, "5.00"), (510, "100.00")]),
            (665, [(40, "A2"), (130, "RENGLON INCOMPLETO")]),
            (640, [(440, "SUBTOTAL"), (510, "200.00")]),
            (625, [(440, "IVA 16%"), (510, "32.00")]),
            (610, [(440, "TOTAL"), (510, "$232.00")]));

        var leido = LectorDocumentos.Leer(pdf);

        Assert.Equal(10000, Assert.Single(leido.Lineas).ImporteCentavos);
        Assert.Contains(leido.Avisos, a => a.Contains("No se repartió") && a.Contains("faltó leer"));
    }

    [Fact]
    public void Del_pdf_sin_subtotal_no_reparte_la_diferencia()
    {
        var pdf = Pdf(
            (700, [(40, "CLAVE"), (130, "DESCRIPCION"), (330, "CANT"), (440, "P.UNIT"), (510, "IMPORTE")]),
            (680, [(40, "A1"), (130, "LAPIZ GRAFITO"), (330, "20"), (440, "5.00"), (510, "100.00")]),
            (640, [(440, "TOTAL"), (510, "$232.00")]));

        var leido = LectorDocumentos.Leer(pdf);

        Assert.Equal(10000, Assert.Single(leido.Lineas).ImporteCentavos);
        Assert.Contains(leido.Avisos, a => a.Contains("no se repartió"));
    }

    [Fact]
    public void La_factura_con_retenciones_que_explican_el_total_no_avisa_revisa_los_costos()
    {
        var xml = Encoding.UTF8.GetBytes("""
            <?xml version="1.0" encoding="UTF-8"?>
            <cfdi:Comprobante xmlns:cfdi="http://www.sat.gob.mx/cfd/4" xmlns:tfd="http://www.sat.gob.mx/TimbreFiscalDigital" Version="4.0"
                Serie="F" Folio="99" Fecha="2026-10-07T10:00:00" SubTotal="100.00" Moneda="MXN" Total="106.00" TipoDeComprobante="I">
              <cfdi:Emisor Rfc="DEC010101AB1" Nombre="DISTRIBUIDORA ESCOLAR DEL CENTRO" RegimenFiscal="601" />
              <cfdi:Receptor Rfc="XAXX010101000" Nombre="PAPELERIA" UsoCFDI="G01" />
              <cfdi:Conceptos>
                <cfdi:Concepto ClaveProdServ="44121701" NoIdentificacion="A1" Cantidad="1" ClaveUnidad="H87" Unidad="PIEZA"
                    Descripcion="PRODUCTO" ValorUnitario="100" Importe="100.00" ObjetoImp="02">
                  <cfdi:Impuestos>
                    <cfdi:Traslados><cfdi:Traslado Base="100.00" Impuesto="002" TipoFactor="Tasa" TasaOCuota="0.160000" Importe="16.00" /></cfdi:Traslados>
                    <cfdi:Retenciones><cfdi:Retencion Base="100.00" Impuesto="002" TipoFactor="Tasa" TasaOCuota="0.100000" Importe="10.00" /></cfdi:Retenciones>
                  </cfdi:Impuestos>
                </cfdi:Concepto>
              </cfdi:Conceptos>
              <cfdi:Impuestos TotalImpuestosTrasladados="16.00" TotalImpuestosRetenidos="10.00" />
              <cfdi:Complemento><tfd:TimbreFiscalDigital Version="1.1" UUID="55555555-5555-5555-5555-555555555555" /></cfdi:Complemento>
            </cfdi:Comprobante>
            """);

        var leido = LectorDocumentos.Leer(xml);

        Assert.DoesNotContain(leido.Avisos, a => a.Contains("Revisa los costos"));
    }
}
