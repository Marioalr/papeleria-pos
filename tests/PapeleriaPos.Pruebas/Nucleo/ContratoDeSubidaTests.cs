using System.IO.Compression;
using System.Text;
using System.Text.Json;
using PapeleriaPos.Nucleo.Central;

namespace PapeleriaPos.Pruebas.Nucleo;

/// <summary>
/// El contrato de la subida al central (docs/propuestas/central-subida-y-cuadre.md, «El contrato de la subida»): cada valor va y vuelve con
/// su tipo de SQLite, el lote se comprime y se lee igual, los límites se cumplen al leer (también contra una bomba de gzip), lo de un
/// protocolo más nuevo deja leer al menos su cabecera, y la forma se revisa sin saber nada de la base.
/// </summary>
public sealed class ContratoDeSubidaTests
{
    private static readonly Guid Sucursal = Guid.Parse("5f0c1d2e-3a4b-4c5d-8e6f-708192a3b4c5");
    private static readonly Guid Epoca = Guid.Parse("0a1b2c3d-4e5f-4061-8273-8495a6b7c8d9");

    private static LoteDeSubida Lote(IReadOnlyList<TablaDelLote>? tablas = null, IReadOnlyList<BorradoDelLote>? borrados = null,
        long desde = 0, long hasta = 3) => new(ContratoDeSubida.Protocolo, Sucursal, Epoca, "20261201043502_NumeroDelDia", desde, hasta,
        tablas ?? [new TablaDelLote("Departamentos", ["Id", "Nombre", "Version"],
            [[ValorDeFila.Texto("7C9E6679-7425-40DE-944B-E07FC1F90AE7"), ValorDeFila.Texto("Papelería"), ValorDeFila.Entero(3)]])],
        borrados ?? [new BorradoDelLote("Marcas", [ValorDeFila.Texto("0F8FAD5B-D9CB-469F-A165-70867728950E")])]);

    [Fact]
    public void Cada_valor_va_y_vuelve_con_su_tipo_de_SQLite()
    {
        ValorDeFila[] valores =
        [
            ValorDeFila.Nulo, ValorDeFila.Entero(0), ValorDeFila.Entero(long.MinValue), ValorDeFila.Entero(long.MaxValue),
            ValorDeFila.Real(0.0), ValorDeFila.Real(-0.0), ValorDeFila.Real(2.0), ValorDeFila.Real(0.1), ValorDeFila.Real(1.5e-7),
            ValorDeFila.Real(double.MaxValue), ValorDeFila.Texto(""), ValorDeFila.Texto("12"), ValorDeFila.Texto("Lápiz «Mirado» n.º 2"),
            ValorDeFila.Bytes([]), ValorDeFila.Bytes([0, 1, 2, 255]),
        ];

        var json = JsonSerializer.Serialize(valores, ContratoDeSubida.Json);
        var leidos = JsonSerializer.Deserialize<ValorDeFila[]>(json, ContratoDeSubida.Json)!;

        Assert.Equal(valores, leidos);
        // Un entero no se lee como real ni al revés, aunque valga lo mismo; el texto «12» sigue siendo texto y los bytes, bytes.
        Assert.IsType<long>(leidos[1].Valor);
        Assert.IsType<double>(leidos[4].Valor);
        Assert.IsType<double>(leidos[6].Valor);
        Assert.IsType<string>(leidos[11].Valor);
        Assert.IsType<byte[]>(leidos[13].Valor);
        Assert.StartsWith("[null,0,-9223372036854775808,9223372036854775807,0.0,-0.0,2.0,0.1,1.5E-07,", json, StringComparison.Ordinal);
        Assert.EndsWith("{\"b64\":\"\"},{\"b64\":\"AAEC/w==\"}]", json, StringComparison.Ordinal);
        Assert.NotEqual(ValorDeFila.Real(0.0), ValorDeFila.Real(-0.0));
        Assert.NotEqual(ValorDeFila.Entero(2), ValorDeFila.Real(2.0));
    }

    [Theory]
    [InlineData("[true]")]
    [InlineData("[[1]]")]
    [InlineData("[{\"b64\":\"no es base64!\"}]")]
    [InlineData("[{\"texto\":\"x\"}]")]
    [InlineData("[{\"b64\":\"AA==\",\"otra\":1}]")]
    [InlineData("[92233720368547758070]")]
    [InlineData("[1e999]")]
    public void Un_valor_que_no_es_de_SQLite_no_se_lee(string json) =>
        Assert.ThrowsAny<JsonException>(() => JsonSerializer.Deserialize<ValorDeFila[]>(json, ContratoDeSubida.Json));

    [Fact]
    public void De_SQLite_solo_toma_lo_que_SQLite_devuelve()
    {
        Assert.Equal(ValorDeFila.Nulo, ValorDeFila.DeSqlite(DBNull.Value));
        Assert.Equal(ValorDeFila.Entero(5), ValorDeFila.DeSqlite(5L));
        Assert.Equal(DBNull.Value, ValorDeFila.Nulo.ParaSqlite);
        // Un Guid o un int ya vienen convertidos: quien arma el lote leyó con otra cosa que GetValue.
        Assert.Throws<ArgumentException>(() => ValorDeFila.DeSqlite(Guid.NewGuid()));
        Assert.Throws<ArgumentException>(() => ValorDeFila.DeSqlite(5));
        Assert.Throws<ArgumentOutOfRangeException>(() => ValorDeFila.Real(double.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => ValorDeFila.Real(double.PositiveInfinity));
    }

    [Fact]
    public async Task El_lote_se_comprime_y_se_lee_igual()
    {
        var lote = Lote();
        var cuerpo = ContratoDeSubida.Comprimir(lote);

        var json = await ContratoDeSubida.DescomprimirAsync(new MemoryStream(cuerpo));
        var leido = ContratoDeSubida.LeerLote(json);

        Assert.Equal((lote.Protocolo, lote.Sucursal, lote.Epoca, lote.Estructura, lote.Desde, lote.Hasta),
            (leido.Protocolo, leido.Sucursal, leido.Epoca, leido.Estructura, leido.Desde, leido.Hasta));
        Assert.Equal(["Id", "Nombre", "Version"], leido.Tablas.Single().Columnas);
        Assert.Equal(lote.Tablas[0].Filas[0], leido.Tablas[0].Filas[0]);
        Assert.Equal(lote.Borrados[0].Llave, leido.Borrados[0].Llave);
        Assert.Equal(2, leido.CuantasFilas);
        // Los nombres en camelCase, sin lo que se calcula.
        var texto = Encoding.UTF8.GetString(json);
        Assert.StartsWith("{\"protocolo\":1,\"sucursal\":\"5f0c1d2e-3a4b-4c5d-8e6f-708192a3b4c5\",", texto, StringComparison.Ordinal);
        Assert.DoesNotContain("cuantasFilas", texto, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void La_llave_de_un_borrado_es_la_de_la_bandeja_tal_cual()
    {
        // PorSubir.Llave es el json_array() de SQLite: se mete en el lote sin convertir.
        var borrado = JsonSerializer.Deserialize<BorradoDelLote>(
            "{\"tabla\":\"Existencias\",\"llave\":[\"7C9E6679-7425-40DE-944B-E07FC1F90AE7\",\"0F8FAD5B-D9CB-469F-A165-70867728950E\"]}",
            ContratoDeSubida.Json)!;
        Assert.Equal([ValorDeFila.Texto("7C9E6679-7425-40DE-944B-E07FC1F90AE7"), ValorDeFila.Texto("0F8FAD5B-D9CB-469F-A165-70867728950E")], borrado.Llave);
    }

    [Fact]
    public async Task Lo_que_pasa_de_los_limites_no_se_lee_entero()
    {
        // Comprimido de más.
        await Assert.ThrowsAsync<LoteDemasiadoGrande>(() =>
            ContratoDeSubida.DescomprimirAsync(new MemoryStream(new byte[ContratoDeSubida.BytesComprimidosMaximos + 1])));

        // Una bomba de gzip: unos KB que se vuelven más de 64 MB se cortan al pasar el límite, sin descomprimirse completos.
        using var bomba = new MemoryStream();
        using (var gzip = new GZipStream(bomba, CompressionLevel.SmallestSize, leaveOpen: true))
        {
            var ceros = new byte[1024 * 1024];
            for (var i = 0; i < ContratoDeSubida.BytesSinComprimirMaximos / ceros.Length + 1; i++)
                gzip.Write(ceros);
        }
        Assert.True(bomba.Length < 1024 * 1024);
        bomba.Position = 0;
        await Assert.ThrowsAsync<LoteDemasiadoGrande>(() => ContratoDeSubida.DescomprimirAsync(bomba));

        // Más filas de las que caben.
        var muchas = Enumerable.Range(0, ContratoDeSubida.FilasMaximas + 1)
            .Select(i => (IReadOnlyList<ValorDeFila>)[ValorDeFila.Entero(i)]).ToList();
        var json = await ContratoDeSubida.DescomprimirAsync(new MemoryStream(ContratoDeSubida.Comprimir(
            Lote([new TablaDelLote("CorteConteos", ["Id"], muchas)], [], 0, 9_000))));
        Assert.Contains("5000", Assert.Throws<LoteInvalido>(() => ContratoDeSubida.LeerLote(json)).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Un_lote_cortado_o_que_no_es_gzip_no_se_lee()
    {
        var cuerpo = ContratoDeSubida.Comprimir(Lote());
        await Assert.ThrowsAsync<LoteIlegible>(() => ContratoDeSubida.DescomprimirAsync(new MemoryStream(cuerpo[..(cuerpo.Length / 2)])));
        await Assert.ThrowsAsync<LoteIlegible>(() => ContratoDeSubida.DescomprimirAsync(new MemoryStream("{\"protocolo\":1}"u8.ToArray())));

        // Un JSON cortado dentro de un gzip sano.
        var json = await ContratoDeSubida.DescomprimirAsync(new MemoryStream(cuerpo));
        // Con un motivo fijo: lo que dijo el lector de JSON (que puede traer pedazos del lote) va dentro, para el registro.
        var ilegible = Assert.Throws<LoteIlegible>(() => ContratoDeSubida.LeerLote(json[..(json.Length - 10)]));
        Assert.Equal("El lote no es un JSON del contrato.", ilegible.Message);
        Assert.IsAssignableFrom<JsonException>(ilegible.InnerException);
    }

    [Fact]
    public void De_un_protocolo_mas_nuevo_se_lee_al_menos_la_cabecera()
    {
        // Lo demás puede ser otra cosa: la cabecera no cambia de nombre entre versiones, y con ella el lote se guarda en cuarentena.
        var json = Encoding.UTF8.GetBytes(
            $"{{\"protocolo\":2,\"sucursal\":\"{Sucursal}\",\"epoca\":\"{Epoca}\",\"estructura\":\"29991231000000_DelFuturo\",\"desde\":10,"
            + "\"hasta\":20,\"tablas\":{\"otra\":\"forma\"},\"comprimido\":\"zstd\"}");

        var cabecera = ContratoDeSubida.LeerCabecera(json);

        Assert.Equal(new CabeceraDelLote(2, Sucursal, Epoca, "29991231000000_DelFuturo", 10, 20), cabecera);
        Assert.Throws<LoteIlegible>(() => ContratoDeSubida.LeerLote(json));
        // Una estructura que no es el Id de una migración (muy larga, con saltos de línea) no se lee ni para la cuarentena.
        Assert.Throws<LoteInvalido>(() => ContratoDeSubida.LeerCabecera(Encoding.UTF8.GetBytes(
            $"{{\"protocolo\":1,\"sucursal\":\"{Sucursal}\",\"epoca\":\"{Epoca}\",\"estructura\":\"{new string('9', 5000)}\",\"desde\":0,\"hasta\":0}}")));
        Assert.Throws<LoteInvalido>(() => ContratoDeSubida.LeerCabecera(Encoding.UTF8.GetBytes(
            $"{{\"protocolo\":1,\"sucursal\":\"{Sucursal}\",\"epoca\":\"{Epoca}\",\"estructura\":\"20261201043502_A\\nB\",\"desde\":0,\"hasta\":0}}")));
        // Sin cabecera, nada.
        Assert.Throws<LoteIlegible>(() => ContratoDeSubida.LeerCabecera("{\"protocolo\":1,\"desde\":0,\"hasta\":0}"u8.ToArray()));
        Assert.Throws<LoteIlegible>(() => ContratoDeSubida.LeerCabecera("[]"u8.ToArray()));
    }

    public static TheoryData<string, LoteDeSubida> FormasQueNoSirven() => new()
    {
        { "tramo", Lote(desde: 5, hasta: 4) },
        { "tramo", Lote(desde: -1, hasta: 4) },
        { "vacío", Lote(desde: 4, hasta: 4) },
        { "dos veces", Lote([new TablaDelLote("Marcas", ["Id"], []), new TablaDelLote("Marcas", ["Id"], [])]) },
        { "dos veces", Lote([new TablaDelLote("Marcas", ["Id", "Id"], [])]) },
        { "forma del contrato", Lote([new TablaDelLote("Marcas", ["Id", " "], [])]) },
        // Nombres con comillas, SQL o saltos de línea, y muy largos: no se buscan ni se repiten en ningún mensaje.
        { "forma del contrato", Lote([new TablaDelLote("Marcas\"; DROP TABLE \"Ventas", ["Id"], [])]) },
        { "forma del contrato", Lote([new TablaDelLote("Marcas", ["Id", "Nombre\" = 'x' --"], [])]) },
        { "forma del contrato", Lote([new TablaDelLote("Marcas\nOtra", ["Id"], [])]) },
        // Un salto de línea al final tampoco ($ lo aceptaría; \z no).
        { "forma del contrato", Lote([new TablaDelLote("Marcas\n", ["Id"], [])]) },
        { "forma del contrato", Lote([new TablaDelLote("Marcas", ["Id", "Nombre\n"], [])]) },
        { "Id de una migración", Lote() with { Estructura = "20261201043502_NumeroDelDia\n" } },
        { "forma del contrato", Lote([new TablaDelLote(new string('M', 129), ["Id"], [])]) },
        { "forma del contrato", Lote(borrados: [new BorradoDelLote("Marcas'", [ValorDeFila.Texto("A")])]) },
        { "lo más son 200", Lote([new TablaDelLote("Marcas", [.. Enumerable.Range(0, 201).Select(i => $"C{i}")], [])]) },
        { "lo más son 200", Lote([.. Enumerable.Range(0, 201).Select(i => new TablaDelLote($"T{i}", ["Id"], []))]) },
        { "Id de una migración", Lote() with { Estructura = "Migración cualquiera" } },
        { "Id de una migración", Lote() with { Estructura = "20261201043502_" + new string('A', 200) } },
        { "un valor por columna", Lote([new TablaDelLote("Marcas", ["Id", "Nombre"], [[ValorDeFila.Texto("A")]])]) },
        { "llave completa", Lote(borrados: [new BorradoDelLote("Marcas", [])]) },
        { "llave completa", Lote(borrados: [new BorradoDelLote("Existencias", [ValorDeFila.Texto("A"), ValorDeFila.Nulo])]) },
        { "cabecera", Lote() with { Epoca = Guid.Empty } },
        { "cabecera", Lote() with { Estructura = "" } },
    };

    [Theory]
    [MemberData(nameof(FormasQueNoSirven))]
    public void Una_forma_que_no_sirve_no_se_acepta(string dice, LoteDeSubida lote) =>
        Assert.Contains(dice, Assert.Throws<LoteInvalido>(lote.RevisarForma).Message, StringComparison.Ordinal);

    [Fact]
    public void Un_lote_vacio_pregunta_hasta_donde_va()
    {
        // Sin filas y con el tramo vacío: sirve para saber dónde va el central.
        Lote([], [], 7, 7).RevisarForma();
    }

    [Fact]
    public void Las_respuestas_llevan_su_resultado_por_nombre()
    {
        var json = JsonSerializer.Serialize(new RespuestaDelLote(ResultadoDelLote.Hueco, 120, "Falta desde 120."), ContratoDeSubida.Json);
        Assert.Equal("{\"resultado\":\"Hueco\",\"hasta\":120,\"motivo\":\"Falta desde 120.\"}", json);
        Assert.Equal(new RespuestaDelLote(ResultadoDelLote.Hueco, 120, "Falta desde 120."),
            JsonSerializer.Deserialize<RespuestaDelLote>(json, ContratoDeSubida.Json));

        // El código va solo cuando lo hay.
        var apartada = new RespuestaDelLote(ResultadoDelLote.Rechazado, 0, "Apartada.", ContratoDeSubida.CodigoEpocaApartada);
        var conCodigo = JsonSerializer.Serialize(apartada, ContratoDeSubida.Json);
        Assert.Equal("{\"resultado\":\"Rechazado\",\"hasta\":0,\"motivo\":\"Apartada.\",\"codigo\":\"epoca-apartada\"}", conCodigo);
        Assert.Equal(apartada, JsonSerializer.Deserialize<RespuestaDelLote>(conCodigo, ContratoDeSubida.Json));
    }
}
