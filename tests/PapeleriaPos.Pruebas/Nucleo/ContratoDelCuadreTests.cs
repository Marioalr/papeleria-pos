using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using PapeleriaPos.Nucleo.Central;

namespace PapeleriaPos.Pruebas.Nucleo;

/// <summary>
/// El contrato del cuadre diario (docs/propuestas/central-cuadre.md, «La réplica igual al original» y «El contrato»): la forma fija de
/// cada valor y la huella de una fila con valores conocidos (calculados aparte, con otro programa: si alguien cambia la cuenta, esta
/// prueba lo dice), la suma sin acarreo y sin orden, el tramo de una llave, y los dos mensajes como los escribe el documento.
/// </summary>
public sealed class ContratoDelCuadreTests
{
    private static string Hex(ReadOnlySpan<byte> bytes) => Convert.ToHexString(bytes);

    private static SumaDelCuadre Suma(string texto) => SumaDelCuadre.TryParse(texto, out var suma) ? suma : throw new FormatException(texto);

    /// <summary>Una fila con un valor de cada tipo: nulo, entero, real, texto con acentos y bytes.</summary>
    private static FormaFija UnaDeCadaTipo() => new FormaFija().Agregar(null).Agregar(42L).Agregar(1.5).Agregar("Lápiz ñ").Agregar(new byte[] { 0, 255 });

    [Fact]
    public void Una_fila_con_un_valor_de_cada_tipo_da_la_forma_y_la_huella_conocidas()
    {
        var forma = UnaDeCadaTipo();

        // El tipo delante de cada valor; los números, con el byte más significativo primero; el texto y los bytes, con su largo.
        Assert.Equal(
            "00"                                    // nulo
            + "01" + "000000000000002A"             // el entero 42
            + "02" + "3FF8000000000000"             // el real 1.5
            + "03" + "00000009" + "4CC3A170697A20C3B1" // «Lápiz ñ»: 9 bytes en UTF-8
            + "04" + "00000002" + "00FF",           // dos bytes
            Hex(forma.Escrito));
        // Los primeros 16 bytes de su SHA-256.
        Assert.Equal("9cc3c1a5e6b470c0d77b5d08c1e24083", forma.Huella().ToString());
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(forma.Escrito))[..32], forma.Huella().ToString());

        // Lo mismo desde los valores de un lote, y DBNull es el nulo de un lector de SQLite.
        Assert.Equal(forma.Huella(), FormaFija.HuellaDe(
            [ValorDeFila.Nulo, ValorDeFila.Entero(42), ValorDeFila.Real(1.5), ValorDeFila.Texto("Lápiz ñ"), ValorDeFila.Bytes([0, 255])]));
        Assert.Equal(forma.Huella(), new FormaFija().Agregar(DBNull.Value).Agregar(42L).Agregar(1.5).Agregar("Lápiz ñ").Agregar(new byte[] { 0, 255 }).Huella());
        // El mismo objeto sirve para otra fila.
        Assert.Equal("e3b0c44298fc1c149afbf4c8996fb924", forma.Empezar().Huella().ToString());
        Assert.Equal("644081a98db5f0060d4e11dc27b73d6e",
            forma.Empezar().Agregar("7C9E6679-7425-40DE-944B-E07FC1F90AE7").Agregar("Papelería").Agregar(3L).Huella().ToString());
    }

    [Fact]
    public void Valores_parecidos_no_dan_la_misma_huella()
    {
        static SumaDelCuadre De(params object?[] valores)
        {
            var forma = new FormaFija();
            foreach (var valor in valores)
                forma.Agregar(valor);
            return forma.Huella();
        }

        // Con el largo delante, dónde se parte un texto importa.
        Assert.NotEqual(De("ab", "c"), De("a", "bc"));
        Assert.NotEqual(De("abc"), De("ab", "c"));
        // Con el tipo delante: el entero, el real y el texto «2»; el nulo, el texto vacío y ningún byte; el texto y sus bytes.
        SumaDelCuadre[] distintas =
        [
            De(2L), De(2.0), De("2"), De((object?)null), De(""), De(Array.Empty<byte>()), De("a"), De(new byte[] { (byte)'a' }),
            De(0.0), De(-0.0), De(0L), De(-2L), De("A"), De("á"), De(null, null), De(1L, 2L), De(2L, 1L),
        ];
        Assert.Equal(distintas.Length, distintas.Distinct().Count());
        // Un valor que no es de SQLite ya viene convertido: no se le saca huella.
        Assert.Throws<ArgumentException>(() => new FormaFija().Agregar(2));
        Assert.Throws<ArgumentException>(() => new FormaFija().Agregar(Guid.Empty));
    }

    [Fact]
    public void Un_texto_o_unos_bytes_grandes_caben()
    {
        var texto = new string('ñ', 100_000);
        var bytes = new byte[300_000];
        var forma = new FormaFija().Agregar(texto).Agregar(bytes).Agregar(7L);

        Assert.Equal(5 + 200_000 + 5 + 300_000 + 9, forma.Escrito.Length);
        Assert.Equal("03" + "00030D40", Hex(forma.Escrito[..5]));
        Assert.Equal("04" + "000493E0", Hex(forma.Escrito.Slice(200_005, 5)));
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(forma.Escrito))[..32], forma.Huella().ToString());
    }

    [Fact]
    public void La_suma_no_depende_del_orden_y_no_lleva_acarreo()
    {
        var una = UnaDeCadaTipo().Huella();
        var otra = Suma("644081a98db5f0060d4e11dc27b73d6e");
        var tercera = FormaFija.HuellaDe([ValorDeFila.Entero(1)]);

        // Calculada aparte: la primera mitad pasa de 64 bits y lo que pasa se pierde.
        Assert.Equal("0104434f746a60c6e4c96ee4e9997df1", (una + otra).ToString());
        Assert.Equal(una + otra + tercera, tercera + una + otra);
        Assert.Equal(una + otra + tercera, otra + (tercera + una));
        Assert.Equal(una, una + SumaDelCuadre.Cero);
        Assert.Equal(new string('0', 32), SumaDelCuadre.Cero.ToString());
        // Cada mitad por su lado: lo que le sobra a una no pasa a la otra.
        Assert.Equal(new SumaDelCuadre(0, 0), new SumaDelCuadre(0, ulong.MaxValue) + new SumaDelCuadre(0, 1));
        Assert.Equal(new SumaDelCuadre(0, 5), new SumaDelCuadre(ulong.MaxValue, 2) + new SumaDelCuadre(1, 3));
        // Quitar una fila y poner otra cambia la suma aunque el conteo quede igual.
        Assert.NotEqual(una + otra, una + tercera);
    }

    [Fact]
    public void La_suma_va_y_vuelve_como_32_letras_y_numeros()
    {
        var suma = new SumaDelCuadre(0x0123456789ABCDEF, 0x00000000000000FF);

        Assert.Equal("0123456789abcdef00000000000000ff", suma.ToString());
        Assert.Equal("\"0123456789abcdef00000000000000ff\"", JsonSerializer.Serialize(suma, ContratoDelCuadre.Json));
        Assert.Equal(suma, JsonSerializer.Deserialize<SumaDelCuadre>("\"0123456789ABCDEF00000000000000ff\"", ContratoDelCuadre.Json));
        Assert.True(SumaDelCuadre.TryParse(suma.ToString(), out var leida));
        Assert.Equal(suma, leida);
    }

    [Theory]
    [InlineData("\"\"")]
    [InlineData("\"0123456789abcdef00000000000000f\"")]
    [InlineData("\"0123456789abcdef00000000000000fff\"")]
    [InlineData("\"0123456789abcdef00000000000000fg\"")]
    [InlineData("\"+123456789abcdef00000000000000ff\"")]
    [InlineData("\" 123456789abcdef00000000000000ff\"")]
    [InlineData("12")]
    [InlineData("null")]
    public void Lo_que_no_es_una_suma_no_se_lee(string json) =>
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<SumaDelCuadre>(json, ContratoDelCuadre.Json));

    [Fact]
    public void El_tramo_es_el_primer_byte_de_la_huella_de_la_llave()
    {
        IReadOnlyList<ValorDeFila> llave = [ValorDeFila.Texto("0F8FAD5B-D9CB-469F-A165-70867728950E")];

        // Calculado aparte: el SHA-256 de esa llave empieza con 47.
        Assert.Equal(0x47, FormaFija.TramoDe(llave));
        Assert.Equal(0x47, new FormaFija().Agregar("0F8FAD5B-D9CB-469F-A165-70867728950E").Tramo());
        // Una llave de dos columnas, en su orden.
        IReadOnlyList<ValorDeFila> doble = [ValorDeFila.Texto("A"), ValorDeFila.Texto("B")];
        Assert.Equal(SHA256.HashData(new FormaFija().Agregar("A").Agregar("B").Escrito.ToArray())[0], FormaFija.TramoDe(doble));
        Assert.InRange(FormaFija.TramoDe(doble), 0, ContratoDelCuadre.Tramos - 1);
    }

    private const string ResumenDelDocumento =
        """
        {"cuadre":1,"sucursal":"5f0c1d2e-3a4b-4c5d-8e6f-708192a3b4c5","epoca":"0a1b2c3d-4e5f-4061-8273-8495a6b7c8d9",
        "estructura":"20261201043502_NumeroDelDia","programa":"1.0.160","hasta":1712,"tomadoUtc":"2026-12-04T02:10:11Z","piloto":true,
        "tablas":[{"tabla":"Marcas","columnas":["Id","Nombre","Version"],"filas":12,"suma":"9f2c41d09f2c41d09f2c41d09f2c41d0"}],
        "dias":[{"fecha":"2026-12-03","partidas":{"ventas.tickets":58,"cobros.efectivo":123400}}],
        "tramos":[{"tabla":"Marcas","tramos":[[0,"00000000000000000000000000000000"],[1,"51ab51ab51ab51ab51ab51ab51ab51ab"]]}]}
        """;

    private const string RespuestaDelDocumento =
        """
        {"resultado":"distinto","epoca":"0a1b2c3d-4e5f-4061-8273-8495a6b7c8d9","hasta":1712,"ahoraUtc":"2026-12-04T02:10:13Z",
        "distintas":["Marcas"],"sinComparar":[],"dias":[{"fecha":"2026-12-03","partidas":["cobros.efectivo"]}],
        "detalle":[{"tabla":"Marcas","completo":true,
        "tramos":[{"tramo":71,"llaves":[[["0F8FAD5B-D9CB-469F-A165-70867728950E"],"a41ca41ca41ca41ca41ca41ca41ca41c"]]}]}]}
        """;

    private static string SinSaltos(string json) => json.ReplaceLineEndings("").Trim();

    [Fact]
    public void El_resumen_se_lee_y_se_escribe_como_en_el_documento()
    {
        var resumen = JsonSerializer.Deserialize<ResumenDelCuadre>(ResumenDelDocumento, ContratoDelCuadre.Json)!;

        Assert.Equal((ContratoDelCuadre.Cuadre, 1712L, "1.0.160", true), (resumen.Cuadre, resumen.Hasta, resumen.Programa, resumen.Piloto));
        Assert.Equal(new DateTime(2026, 12, 4, 2, 10, 11, DateTimeKind.Utc), resumen.TomadoUtc);
        Assert.Equal(DateTimeKind.Utc, resumen.TomadoUtc.Kind);
        var marcas = Assert.Single(resumen.Tablas);
        Assert.Equal(("Marcas", 12L, Suma("9f2c41d09f2c41d09f2c41d09f2c41d0")), (marcas.Tabla, marcas.Filas, marcas.Suma));
        Assert.Equal(["Id", "Nombre", "Version"], marcas.Columnas);
        var dia = Assert.Single(resumen.Dias!);
        Assert.Equal((new DateOnly(2026, 12, 3), 58L, 123400L), (dia.Fecha, dia.Partidas["ventas.tickets"], dia.Partidas["cobros.efectivo"]));
        var tramos = Assert.Single(resumen.Tramos!);
        Assert.Equal("Marcas", tramos.Tabla);
        Assert.Equal([new TramoDelCuadre(0, SumaDelCuadre.Cero), new TramoDelCuadre(1, Suma("51ab51ab51ab51ab51ab51ab51ab51ab"))], tramos.Tramos);

        Assert.Equal(SinSaltos(ResumenDelDocumento), JsonSerializer.Serialize(resumen, ContratoDelCuadre.Json));
        // La primera petición no lleva tramos, y sin el paso del día tampoco días: no van ni vacíos.
        var primera = JsonSerializer.Serialize(resumen with { Dias = null, Tramos = null }, ContratoDelCuadre.Json);
        Assert.EndsWith("\"suma\":\"9f2c41d09f2c41d09f2c41d09f2c41d0\"}]}", primera, StringComparison.Ordinal);
        var leida = JsonSerializer.Deserialize<ResumenDelCuadre>(primera, ContratoDelCuadre.Json)!;
        Assert.Null(leida.Dias);
        Assert.Null(leida.Tramos);
    }

    [Fact]
    public void El_resumen_va_comprimido_como_un_lote()
    {
        var resumen = JsonSerializer.Deserialize<ResumenDelCuadre>(ResumenDelDocumento, ContratoDelCuadre.Json)!;

        using var gzip = new GZipStream(new MemoryStream(ContratoDelCuadre.Comprimir(resumen)), CompressionMode.Decompress);
        using var lector = new StreamReader(gzip, Encoding.UTF8);
        Assert.Equal(SinSaltos(ResumenDelDocumento), lector.ReadToEnd());
    }

    [Fact]
    public void La_respuesta_se_lee_y_se_escribe_como_en_el_documento()
    {
        var respuesta = JsonSerializer.Deserialize<RespuestaDelCuadre>(RespuestaDelDocumento, ContratoDelCuadre.Json)!;

        Assert.Equal((ResultadoDelCuadre.Distinto, 1712L), (respuesta.Resultado, respuesta.Hasta));
        Assert.Equal(Guid.Parse("0a1b2c3d-4e5f-4061-8273-8495a6b7c8d9"), respuesta.Epoca);
        Assert.Equal(new DateTime(2026, 12, 4, 2, 10, 13, DateTimeKind.Utc), respuesta.AhoraUtc);
        Assert.Equal(["Marcas"], respuesta.Distintas);
        Assert.Empty(respuesta.SinComparar);
        var dia = Assert.Single(respuesta.Dias);
        Assert.Equal(new DateOnly(2026, 12, 3), dia.Fecha);
        Assert.Equal(["cobros.efectivo"], dia.Partidas);
        var detalle = Assert.Single(respuesta.Detalle);
        Assert.Equal(("Marcas", true), (detalle.Tabla, detalle.Completo));
        var tramo = Assert.Single(detalle.Tramos);
        var fila = Assert.Single(tramo.Llaves);
        Assert.Equal([ValorDeFila.Texto("0F8FAD5B-D9CB-469F-A165-70867728950E")], fila.Llave);
        Assert.Equal(Suma("a41ca41ca41ca41ca41ca41ca41ca41c"), fila.Huella);
        // La llave del detalle cae en el tramo que dice.
        Assert.Equal(tramo.Tramo, FormaFija.TramoDe(fila.Llave));

        Assert.Equal(SinSaltos(RespuestaDelDocumento), JsonSerializer.Serialize(respuesta, ContratoDelCuadre.Json));
    }

    [Theory]
    [InlineData(ResultadoDelCuadre.Cuadra, "cuadra")]
    [InlineData(ResultadoDelCuadre.Distinto, "distinto")]
    [InlineData(ResultadoDelCuadre.OtroInstante, "otroInstante")]
    [InlineData(ResultadoDelCuadre.SinComparar, "sinComparar")]
    [InlineData(ResultadoDelCuadre.Espera, "espera")]
    public void Cada_resultado_va_con_su_nombre(ResultadoDelCuadre resultado, string nombre)
    {
        Assert.Equal($"\"{nombre}\"", JsonSerializer.Serialize(resultado, ContratoDelCuadre.Json));
        Assert.Equal(resultado, JsonSerializer.Deserialize<ResultadoDelCuadre>($"\"{nombre}\"", ContratoDelCuadre.Json));
        // Un número no es un resultado.
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<ResultadoDelCuadre>(((int)resultado).ToString(), ContratoDelCuadre.Json));
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("[1]")]
    [InlineData("[-1,\"00000000000000000000000000000000\"]")]
    [InlineData("[1.5,\"00000000000000000000000000000000\"]")]
    [InlineData("[\"1\",\"00000000000000000000000000000000\"]")]
    [InlineData("[1,\"0000\"]")]
    [InlineData("[1,\"00000000000000000000000000000000\",2]")]
    [InlineData("{\"filas\":1}")]
    public void Un_tramo_que_no_tiene_su_forma_no_se_lee(string json) =>
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<TramoDelCuadre>(json, ContratoDelCuadre.Json));

    [Theory]
    [InlineData("[]")]
    [InlineData("[\"a41ca41ca41ca41ca41ca41ca41ca41c\"]")]
    [InlineData("[[\"A\"]]")]
    [InlineData("[\"A\",\"a41ca41ca41ca41ca41ca41ca41ca41c\"]")]
    [InlineData("[[\"A\"],\"a41c\"]")]
    [InlineData("[[true],\"a41ca41ca41ca41ca41ca41ca41ca41c\"]")]
    [InlineData("[[\"A\"],\"a41ca41ca41ca41ca41ca41ca41ca41c\",1]")]
    public void Una_fila_del_detalle_que_no_tiene_su_forma_no_se_lee(string json) =>
        Assert.ThrowsAny<JsonException>(() => JsonSerializer.Deserialize<FilaDelDetalle>(json, ContratoDelCuadre.Json));

    // ---- Lo que llega al central (paso 6b): leer el mensaje con sus límites y revisar su forma. ----

    private const string Estructura = "20261201043502_NumeroDelDia";

    /// <summary>Un resumen con todas sus partes y la forma bien: dos tablas, los tramos de una y un día.</summary>
    private static ResumenDelCuadre ResumenValido() => new(ContratoDelCuadre.Cuadre, Guid.Parse("5f0c1d2e-3a4b-4c5d-8e6f-708192a3b4c5"),
        Guid.Parse("0a1b2c3d-4e5f-4061-8273-8495a6b7c8d9"), Estructura, "1.0.160", 1712, new DateTime(2026, 12, 4, 2, 10, 11, DateTimeKind.Utc), true,
        [
            new TablaDelResumen("Marcas", ["Id", "Nombre", "Version"], 12, Suma("9f2c41d0000000000000000000000001")),
            new TablaDelResumen("Sinonimos", ["Equivale", "Id", "Palabra"], 3, Suma("51ab0000000000000000000000000002")),
        ],
        [new DiaDelCuadre(new DateOnly(2026, 12, 3), new Dictionary<string, long> { ["ventas.tickets"] = 58, ["cobros.efectivo"] = 123400 })],
        [new TramosDeUnaTabla("Marcas", Enumerable.Range(0, ContratoDelCuadre.Tramos).Select(i => new TramoDelCuadre(i % 2, SumaDelCuadre.Cero)).ToList())]);

    private static byte[] Gzip(byte[] bytes)
    {
        using var salida = new MemoryStream();
        using (var gzip = new GZipStream(salida, CompressionLevel.Fastest, leaveOpen: true))
            gzip.Write(bytes);
        return salida.ToArray();
    }

    private static ResumenRechazado Rechazo(Action leer) => Assert.Throws<ResumenRechazado>(leer);

    [Fact]
    public void Un_resumen_que_llega_se_descomprime_y_se_lee_entero()
    {
        var resumen = ResumenValido();

        var json = ContratoDelCuadre.Descomprimir(ContratoDelCuadre.Comprimir(resumen));
        var cabecera = ContratoDelCuadre.LeerCabecera(json);
        var leido = ContratoDelCuadre.LeerResumen(json);

        Assert.Equal(new CabeceraDelCuadre(resumen.Cuadre, resumen.Sucursal, resumen.Epoca, resumen.Hasta), cabecera);
        Assert.Equal(JsonSerializer.Serialize(resumen, ContratoDelCuadre.Json), JsonSerializer.Serialize(leido, ContratoDelCuadre.Json));
        // Sin días ni tramos también es un resumen: así va la primera petición antes del paso del día.
        ContratoDelCuadre.RevisarForma(resumen with { Dias = null, Tramos = null });
    }

    [Fact]
    public void Un_cuerpo_que_pesa_de_mas_no_se_lee()
    {
        // Comprimido: ni se intenta descomprimir.
        var grande = new byte[ContratoDelCuadre.BytesComprimidosMaximos + 1];
        Assert.Equal(413, Rechazo(() => ContratoDelCuadre.Descomprimir(grande)).Http);
        // Chico comprimido y enorme al descomprimir: se deja de leer al pasar el tope.
        var inflado = Gzip(new byte[ContratoDelCuadre.BytesSinComprimirMaximos + 1]);
        Assert.True(inflado.Length < ContratoDelCuadre.BytesComprimidosMaximos);
        Assert.Equal(413, Rechazo(() => ContratoDelCuadre.Descomprimir(inflado)).Http);
        // Justo en el tope sí se lee.
        Assert.Equal(ContratoDelCuadre.BytesSinComprimirMaximos, ContratoDelCuadre.Descomprimir(Gzip(new byte[ContratoDelCuadre.BytesSinComprimirMaximos])).Length);
    }

    [Fact]
    public void Un_cuerpo_que_no_es_gzip_o_viene_cortado_no_se_lee()
    {
        var entero = ContratoDelCuadre.Comprimir(ResumenValido());

        Assert.Equal(400, Rechazo(() => ContratoDelCuadre.Descomprimir(JsonSerializer.SerializeToUtf8Bytes(ResumenValido(), ContratoDelCuadre.Json))).Http);
        Assert.Equal(400, Rechazo(() => ContratoDelCuadre.Descomprimir([])).Http);
        Assert.Equal(400, Rechazo(() => ContratoDelCuadre.Descomprimir(entero[..(entero.Length / 2)])).Http);
        Assert.Equal(400, Rechazo(() => ContratoDelCuadre.Descomprimir(entero[..^1])).Http);
    }

    [Fact]
    public void De_un_cuadre_mas_nuevo_se_lee_solo_la_cabecera()
    {
        // Una versión que este programa no conoce, con lo demás en otra forma: la cabecera se lee, y con ella el central contesta «espera».
        var nuevo = Encoding.UTF8.GetBytes("""
            {"cuadre":2,"sucursal":"5f0c1d2e-3a4b-4c5d-8e6f-708192a3b4c5","epoca":"0a1b2c3d-4e5f-4061-8273-8495a6b7c8d9","hasta":7,
             "tablas":"de otra forma","algoNuevo":[1,2,3]}
            """);

        Assert.Equal(new CabeceraDelCuadre(2, Guid.Parse("5f0c1d2e-3a4b-4c5d-8e6f-708192a3b4c5"), Guid.Parse("0a1b2c3d-4e5f-4061-8273-8495a6b7c8d9"), 7),
            ContratoDelCuadre.LeerCabecera(nuevo));
        Assert.Equal(400, Rechazo(() => ContratoDelCuadre.LeerResumen(nuevo)).Http);
    }

    [Theory]
    [InlineData("")]
    [InlineData("no es json")]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("""{"cuadre":0,"sucursal":"5f0c1d2e-3a4b-4c5d-8e6f-708192a3b4c5","epoca":"0a1b2c3d-4e5f-4061-8273-8495a6b7c8d9","hasta":7}""")]
    [InlineData("""{"cuadre":1,"sucursal":"00000000-0000-0000-0000-000000000000","epoca":"0a1b2c3d-4e5f-4061-8273-8495a6b7c8d9","hasta":7}""")]
    [InlineData("""{"cuadre":1,"sucursal":"5f0c1d2e-3a4b-4c5d-8e6f-708192a3b4c5","hasta":7}""")]
    [InlineData("""{"cuadre":1,"sucursal":"5f0c1d2e-3a4b-4c5d-8e6f-708192a3b4c5","epoca":"0a1b2c3d-4e5f-4061-8273-8495a6b7c8d9","hasta":-1}""")]
    [InlineData("""{"cuadre":"uno","sucursal":"5f0c1d2e-3a4b-4c5d-8e6f-708192a3b4c5","epoca":"0a1b2c3d-4e5f-4061-8273-8495a6b7c8d9","hasta":7}""")]
    public void Sin_su_cabecera_el_resumen_no_se_lee(string json) =>
        Assert.Equal(400, Rechazo(() => ContratoDelCuadre.LeerCabecera(Encoding.UTF8.GetBytes(json))).Http);

    /// <summary>Lo que un resumen puede traer mal, cada cosa con un texto que se reconoce si alguien lo repite.</summary>
    public static TheoryData<string, Func<ResumenDelCuadre, ResumenDelCuadre>> FormasQueNoSirven()
    {
        const string Malo = "Marcas\"; DROP TABLE \"Marcas";
        TablaDelResumen Primera(ResumenDelCuadre r) => r.Tablas[0];
        IReadOnlyList<TablaDelResumen> Con(ResumenDelCuadre r, TablaDelResumen primera) => [primera, .. r.Tablas.Skip(1)];
        var tramos = Enumerable.Repeat(new TramoDelCuadre(0, SumaDelCuadre.Cero), ContratoDelCuadre.Tramos).ToList();
        return new TheoryData<string, Func<ResumenDelCuadre, ResumenDelCuadre>>
        {
            { "una tabla con SQL en el nombre", r => r with { Tablas = Con(r, Primera(r) with { Tabla = Malo }), Tramos = null } },
            { "una tabla con un espacio", r => r with { Tablas = Con(r, Primera(r) with { Tabla = "Mar cas" }), Tramos = null } },
            { "una tabla sin nombre", r => r with { Tablas = Con(r, Primera(r) with { Tabla = "" }), Tramos = null } },
            { "una tabla repetida", r => r with { Tablas = [.. r.Tablas, r.Tablas[1]] } },
            { "una columna con SQL", r => r with { Tablas = Con(r, Primera(r) with { Columnas = ["Id", Malo] }) } },
            { "una columna repetida", r => r with { Tablas = Con(r, Primera(r) with { Columnas = ["Id", "Nombre", "Id"] }) } },
            { "una tabla sin columnas", r => r with { Tablas = Con(r, Primera(r) with { Columnas = [] }) } },
            { "demasiadas columnas", r => r with { Tablas = Con(r, Primera(r) with { Columnas = [.. Enumerable.Range(0, 201).Select(i => $"C{i}")] }) } },
            { "filas en negativo", r => r with { Tablas = Con(r, Primera(r) with { Filas = -1 }) } },
            { "demasiadas tablas", r => r with { Tablas = [.. Enumerable.Range(0, 201).Select(i => new TablaDelResumen($"T{i}", ["Id"], 0, SumaDelCuadre.Cero))], Tramos = null } },
            { "una estructura que no es una migración", r => r with { Estructura = "la de ayer; --" } },
            { "un programa que no es una versión", r => r with { Programa = "1.0 <script>" } },
            { "un programa vacío", r => r with { Programa = "" } },
            { "los tramos de una tabla que no viene", r => r with { Tramos = [new TramosDeUnaTabla("Otra", tramos)] } },
            { "los tramos de una tabla con SQL", r => r with { Tramos = [new TramosDeUnaTabla(Malo, tramos)] } },
            { "dos veces los tramos de la misma", r => r with { Tramos = [r.Tramos![0], r.Tramos[0]] } },
            { "255 tramos", r => r with { Tramos = [new TramosDeUnaTabla("Marcas", tramos.Take(255).ToList())] } },
            { "257 tramos", r => r with { Tramos = [new TramosDeUnaTabla("Marcas", [.. tramos, tramos[0]])] } },
            {
                "los tramos de 17 tablas", r => r with
                {
                    Tablas = [.. Enumerable.Range(0, 17).Select(i => new TablaDelResumen($"T{i}", ["Id"], 0, SumaDelCuadre.Cero))],
                    Tramos = [.. Enumerable.Range(0, 17).Select(i => new TramosDeUnaTabla($"T{i}", tramos))],
                }
            },
            { "nueve días", r => r with { Dias = [.. Enumerable.Range(1, 9).Select(d => new DiaDelCuadre(new DateOnly(2026, 12, d), new Dictionary<string, long>()))] } },
            { "un día repetido", r => r with { Dias = [r.Dias![0], r.Dias[0]] } },
            { "una partida con SQL", r => r with { Dias = [new DiaDelCuadre(new DateOnly(2026, 12, 3), new Dictionary<string, long> { [Malo] = 1 })] } },
            {
                "demasiadas partidas", r => r with
                {
                    Dias = [new DiaDelCuadre(new DateOnly(2026, 12, 3), Enumerable.Range(0, 1001).ToDictionary(p => $"partida.{p}", p => (long)p))],
                }
            },
        };
    }

    [Theory]
    [MemberData(nameof(FormasQueNoSirven))]
    public void Un_resumen_con_la_forma_mal_se_rechaza_sin_repetir_lo_que_llego(string que, Func<ResumenDelCuadre, ResumenDelCuadre> estropear)
    {
        var malo = estropear(ResumenValido());

        var rechazo = Rechazo(() => ContratoDelCuadre.LeerResumen(JsonSerializer.SerializeToUtf8Bytes(malo, ContratoDelCuadre.Json)));

        Assert.True(rechazo.Http == 422, que);
        // El motivo es fijo: ni el nombre que llegó ni nada de él.
        Assert.DoesNotContain("DROP", rechazo.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("script", rechazo.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("ayer", rechazo.Message, StringComparison.OrdinalIgnoreCase);
        Assert.StartsWith("El resumen no tiene la forma del contrato", rechazo.Message, StringComparison.Ordinal);
    }

    [Theory]
    // Sin tablas, sin estructura, sin programa, una tabla nula, unos tramos nulos, un día sin partidas.
    [InlineData("""{"cuadre":1,"sucursal":"5f0c1d2e-3a4b-4c5d-8e6f-708192a3b4c5","epoca":"0a1b2c3d-4e5f-4061-8273-8495a6b7c8d9","estructura":"20261201043502_NumeroDelDia","programa":"1.0.160","hasta":7,"tomadoUtc":"2026-12-04T02:10:11Z","piloto":false}""")]
    [InlineData("""{"cuadre":1,"sucursal":"5f0c1d2e-3a4b-4c5d-8e6f-708192a3b4c5","epoca":"0a1b2c3d-4e5f-4061-8273-8495a6b7c8d9","programa":"1.0.160","hasta":7,"tomadoUtc":"2026-12-04T02:10:11Z","piloto":false,"tablas":[]}""")]
    [InlineData("""{"cuadre":1,"sucursal":"5f0c1d2e-3a4b-4c5d-8e6f-708192a3b4c5","epoca":"0a1b2c3d-4e5f-4061-8273-8495a6b7c8d9","estructura":"20261201043502_NumeroDelDia","hasta":7,"tomadoUtc":"2026-12-04T02:10:11Z","piloto":false,"tablas":[]}""")]
    [InlineData("""{"cuadre":1,"sucursal":"5f0c1d2e-3a4b-4c5d-8e6f-708192a3b4c5","epoca":"0a1b2c3d-4e5f-4061-8273-8495a6b7c8d9","estructura":"20261201043502_NumeroDelDia","programa":"1.0.160","hasta":7,"tomadoUtc":"2026-12-04T02:10:11Z","piloto":false,"tablas":[null]}""")]
    [InlineData("""{"cuadre":1,"sucursal":"5f0c1d2e-3a4b-4c5d-8e6f-708192a3b4c5","epoca":"0a1b2c3d-4e5f-4061-8273-8495a6b7c8d9","estructura":"20261201043502_NumeroDelDia","programa":"1.0.160","hasta":7,"tomadoUtc":"2026-12-04T02:10:11Z","piloto":false,"tablas":[{"tabla":"Marcas","columnas":["Id"],"filas":1,"suma":"00000000000000000000000000000001"}],"tramos":[{"tabla":"Marcas"}]}""")]
    [InlineData("""{"cuadre":1,"sucursal":"5f0c1d2e-3a4b-4c5d-8e6f-708192a3b4c5","epoca":"0a1b2c3d-4e5f-4061-8273-8495a6b7c8d9","estructura":"20261201043502_NumeroDelDia","programa":"1.0.160","hasta":7,"tomadoUtc":"2026-12-04T02:10:11Z","piloto":false,"tablas":[],"dias":[{"fecha":"2026-12-03"}]}""")]
    public void A_un_resumen_le_pueden_faltar_partes_y_se_rechaza_sin_tronar(string json) =>
        Assert.Equal(422, Rechazo(() => ContratoDelCuadre.LeerResumen(Encoding.UTF8.GetBytes(json))).Http);

    [Theory]
    // Una suma que no es una suma, un tramo con filas en negativo, una fecha que no es fecha: ni siquiera se leen.
    [InlineData("""{"cuadre":1,"sucursal":"5f0c1d2e-3a4b-4c5d-8e6f-708192a3b4c5","epoca":"0a1b2c3d-4e5f-4061-8273-8495a6b7c8d9","estructura":"20261201043502_NumeroDelDia","programa":"1.0.160","hasta":7,"tomadoUtc":"2026-12-04T02:10:11Z","piloto":false,"tablas":[{"tabla":"Marcas","columnas":["Id"],"filas":1,"suma":"' OR 1=1 --"}]}""")]
    [InlineData("""{"cuadre":1,"sucursal":"5f0c1d2e-3a4b-4c5d-8e6f-708192a3b4c5","epoca":"0a1b2c3d-4e5f-4061-8273-8495a6b7c8d9","estructura":"20261201043502_NumeroDelDia","programa":"1.0.160","hasta":7,"tomadoUtc":"2026-12-04T02:10:11Z","piloto":false,"tablas":[],"tramos":[{"tabla":"Marcas","tramos":[[-1,"00000000000000000000000000000000"]]}]}""")]
    [InlineData("""{"cuadre":1,"sucursal":"5f0c1d2e-3a4b-4c5d-8e6f-708192a3b4c5","epoca":"0a1b2c3d-4e5f-4061-8273-8495a6b7c8d9","estructura":"20261201043502_NumeroDelDia","programa":"1.0.160","hasta":7,"tomadoUtc":"2026-12-04T02:10:11Z","piloto":false,"tablas":[],"dias":[{"fecha":"ayer","partidas":{}}]}""")]
    public void Un_resumen_con_un_valor_que_no_se_lee_se_rechaza_sin_repetirlo(string json)
    {
        var rechazo = Rechazo(() => ContratoDelCuadre.LeerResumen(Encoding.UTF8.GetBytes(json)));

        Assert.Equal(400, rechazo.Http);
        Assert.DoesNotContain("OR 1=1", rechazo.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("ayer", rechazo.Message, StringComparison.Ordinal);
    }
}
