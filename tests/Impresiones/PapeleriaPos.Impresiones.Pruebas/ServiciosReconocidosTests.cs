namespace PapeleriaPos.Impresiones.Pruebas;

/// <summary>
/// Los servicios que se reconocen por el nombre del documento (2026-11-28): los nombres como llegaron a Control Print, con una CURP
/// inventada en lugar de las de los clientes.
/// </summary>
public sealed class ServiciosReconocidosTests
{
    private const string UnaCurp = "GOMA800101HPLRRN09";

    [Theory]
    [InlineData("curp_" + UnaCurp + ".pdf", "curp")]
    [InlineData("curp_" + UnaCurp + " (2).pdf", "curp")]
    [InlineData(UnaCurp + ".pdf", "curp")]
    [InlineData(UnaCurp + ".pdf_20261004_181738_0000.pdf", "curp")]
    [InlineData("CURP (1) (16).pdf", "curp")]
    [InlineData("recibo_cfe (7).pdf", "recibo-cfe")]
    [InlineData("recibo_cfe noviembre.pdf", "recibo-cfe")]
    [InlineData("actanacimiento_2054701982.pdf", "acta")]
    [InlineData(UnaCurp + "_nacimiento.pdf", "acta")]
    [InlineData("Acta de Nacimiento de Juan Pérez.pdf", "acta")]
    [InlineData("idcgeneraconstancia.jsf", "constancia-sat")]
    [InlineData("constancia_" + UnaCurp + " (3).pdf", "constancia-sat")]
    [InlineData("Constancia de Situación Fiscal.pdf", "constancia-sat")]
    [InlineData("CSF_GOMA800101AB1.pdf", "constancia-sat")]
    [InlineData("reportevigenciaderechos (8).pdf", "vigencia-imss")]
    [InlineData("comprobanteVigenciaDerechos03146762418.pdf", "vigencia-imss")]
    [InlineData("acusecita (1).pdf", "cita")]
    [InlineData("cita_verificacion_0000060d112c3200.pdf", "cita")]
    [InlineData("Gmail - Citas en linea folio 363bb53.pdf", "cita")]
    public void Reconoce_los_del_Estado_por_su_nombre(string documento, string clave) =>
        Assert.Equal(clave, ServiciosReconocidos.De(documento, 1)?.Clave);

    [Theory]
    // Se parecen, pero no son el servicio (vistos en Control Print).
    [InlineData("ActaConstitutiva.pdf")]
    [InlineData("Microsoft Word - acta de no verificativo pozo 1.docx")]
    [InlineData("estadistica de nacimientos registrados (ENR)")]
    [InlineData("CFDI_COMPROBANTE_" + UnaCurp + "_2026.pdf")]
    [InlineData("comprobante.pdf")]
    [InlineData("Microsoft Word - Documento1")]
    [InlineData("Tesis.pdf")]
    // Lo de un trámite del POS ya se cobra con su producto.
    [InlineData("T-0042 · CURP")]
    [InlineData("T-0042 · CURP · copias extra")]
    [InlineData("")]
    [InlineData(null)]
    public void No_sugiere_lo_que_no_es(string? documento) => Assert.Null(ServiciosReconocidos.De(documento, 1));

    [Fact]
    public void Con_muchas_caras_no_lo_sugiere_y_sin_saberlas_si()
    {
        Assert.Null(ServiciosReconocidos.De("curp.pdf", ServiciosReconocidos.MaximoCaras + 1));
        Assert.Equal(ServiciosReconocidos.Curp, ServiciosReconocidos.De("curp.pdf", ServiciosReconocidos.MaximoCaras));
        // En Control Print no llegan las caras: solo el nombre.
        Assert.Equal(ServiciosReconocidos.Curp, ServiciosReconocidos.De("curp.pdf", null));
    }

    [Fact]
    public void Los_que_tienen_producto_en_eleventa_lo_dicen() =>
        Assert.Equal(["ACTA", "CURP", "RECIBO"], ServiciosReconocidos.Todos.Select(s => s.CodigoProducto).OfType<string>().Order(StringComparer.Ordinal));
}
