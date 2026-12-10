using System.IO;
using System.Text;

namespace PapeleriaPos.Caja.Pruebas;

/// <summary>
/// La caja lee caja.json con una llave repetida (2026-12-09) como siempre, la de abajo gana, pero ahora sabe de qué archivo y qué renglones:
/// las llaves se buscan en los mismos bytes que se leen, así que son las del archivo que se usó (el de la prueba, el de la carpeta Caja o el
/// de antes). Números y nombres inventados.
/// </summary>
public sealed class CajaJsonConLlaveRepetidaTests : IDisposable
{
    private readonly string _carpeta = Path.Combine(Path.GetTempPath(), $"caja-json-{Guid.NewGuid():N}");

    public CajaJsonConLlaveRepetidaTests() => Directory.CreateDirectory(_carpeta);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_carpeta, recursive: true);
        }
        catch (IOException)
        {
            // Lo quita la siguiente limpieza de la carpeta temporal.
        }
    }

    private const string ComoQuedo = """
        {
          "Servicio": "http://localhost:5080/",
          "CajaId": null,
          "Impresora": null,
          "ColaImpresion": "Cola de la 1",
          "ColasImpresion": [ { "Cola": "Cola de la 2", "Impresora": 2 } ],
          "QuitarImpresos": true,
          "ColasImpresion": null
        }
        """;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void La_de_abajo_gana_como_siempre_y_el_aviso_es_de_ese_archivo(bool conMarca)
    {
        var ruta = Path.Combine(_carpeta, "caja.json");
        File.WriteAllText(ruta, ComoQuedo, new UTF8Encoding(encoderShouldEmitUTF8Identifier: conMarca));

        var leida = ConfiguracionCaja.Deserializar(ruta)!;

        Assert.Null(leida.ColasImpresion);
        Assert.Equal("Cola de la 1", leida.ColaImpresion);
        Assert.Equal(ruta, leida.Archivo);
        Assert.Equal([$"{ruta} trae dos veces «ColasImpresion» (renglones 6 y 8): la caja usa la de abajo, la del renglón 8. Deja solo una."],
            leida.AvisosDelArchivo);
    }

    [Fact]
    public void Sin_repetidas_no_hay_avisos_y_sin_archivo_no_hay_nada()
    {
        var ruta = Path.Combine(_carpeta, "caja.json");
        File.WriteAllText(ruta, ComoQuedo.Replace("  \"ColasImpresion\": null", "  \"Prueba\": false"));

        var leida = ConfiguracionCaja.Deserializar(ruta)!;

        Assert.NotNull(leida.ColasImpresion);
        Assert.Empty(leida.AvisosDelArchivo);
        Assert.Null(ConfiguracionCaja.Deserializar(Path.Combine(_carpeta, "no-esta.json")));
    }

    /// <summary>
    /// Revisión del #397: guardado desde el Bloc de notas en UTF-16 (con su marca) o en ANSI, con un acento en una llave del primer nivel o en
    /// un valor. La caja lo lee como siempre y el aviso sale igual; antes, en UTF-16 no se veía y con el acento en una llave la caja no abría.
    /// </summary>
    [Theory]
    [InlineData("utf-16", null)]
    [InlineData("ansi", "\"QuitarImpresión\"")]
    [InlineData("ansi", "\"Cola de la impresión 1\"")]
    public void En_UTF16_o_en_ANSI_abre_igual_y_avisa(string guardado, string? conAcento)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var ruta = Path.Combine(_carpeta, "caja.json");
        var texto = conAcento switch
        {
            null => ComoQuedo,
            var a when a.Contains("Quitar") => ComoQuedo.Replace("\"QuitarImpresos\"", a),
            var a => ComoQuedo.Replace("\"Cola de la 1\"", a),
        };
        File.WriteAllText(ruta, texto, guardado == "utf-16" ? Encoding.Unicode : Encoding.GetEncoding(1252));

        var leida = ConfiguracionCaja.Deserializar(ruta)!;

        Assert.Null(leida.ColasImpresion);
        Assert.Equal([$"{ruta} trae dos veces «ColasImpresion» (renglones 6 y 8): la caja usa la de abajo, la del renglón 8. Deja solo una."],
            leida.AvisosDelArchivo);
    }
}
