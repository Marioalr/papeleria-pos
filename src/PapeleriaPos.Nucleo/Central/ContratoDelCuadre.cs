using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PapeleriaPos.Nucleo.Central;

/// <summary>
/// El contrato del cuadre diario entre la caja principal de cada sucursal y el central (docs/propuestas/central-cuadre.md, «El
/// contrato»): la tienda manda el resumen de su base (<see cref="ResumenDelCuadre"/>) y el central contesta si su réplica es igual
/// (<see cref="RespuestaDelCuadre"/>). Lo usan los dos lados, del mismo programa. Cómo se calcula cada huella está en
/// <see cref="FormaFija"/> y <see cref="SumaDelCuadre"/>: si eso cambia, sube <see cref="Cuadre"/>.
/// </summary>
public static class ContratoDelCuadre
{
    /// <summary>
    /// La versión del cuadre: cómo se calcula el resumen y cómo va. Es aparte del protocolo de los lotes
    /// (<see cref="ContratoDeSubida.Protocolo"/>), que no sube por el cuadre: una tienda nueva contra un central viejo sigue subiendo.
    /// </summary>
    public const int Cuadre = 1;

    /// <summary>
    /// En cuántos tramos se reparten las filas de una tabla que no coincide: por el primer byte de la huella de su llave
    /// (<see cref="FormaFija.Tramo"/>). El detalle se pide solo de los tramos distintos.
    /// </summary>
    public const int Tramos = 256;

    /// <summary>De cuántas tablas van los tramos en una petición, a lo más. Si hay más tablas distintas, van en la siguiente.</summary>
    public const int TablasConTramosMaximas = 16;

    /// <summary>Lo más de llaves que trae el detalle de una respuesta. Si no cupieron todas, lo dice (<see cref="DetalleDeUnaTabla.Completo"/>).</summary>
    public const int LlavesDelDetalleMaximas = 20_000;

    /// <summary>
    /// Lo más que pesa el detalle de una respuesta, en bytes de su JSON: el otro techo, para llaves largas. Lo demás de la respuesta
    /// (los nombres de las tablas) cabe de sobra en lo que falta para <see cref="BytesDeLaRespuestaMaximos"/>.
    /// </summary>
    public const int BytesDelDetalleMaximos = 3 * 1024 * 1024;

    /// <summary>Lo más que pesa una petición del cuadre comprimida.</summary>
    public const int BytesComprimidosMaximos = 256 * 1024;

    /// <summary>Lo más que pesa una petición del cuadre ya descomprimida.</summary>
    public const int BytesSinComprimirMaximos = 2 * 1024 * 1024;

    /// <summary>Lo más que pesa una respuesta del cuadre: una más grande no se lee.</summary>
    public const int BytesDeLaRespuestaMaximos = 4 * 1024 * 1024;

    /// <summary>
    /// La ruta del central que recibe el resumen: como los lotes, con la llave de la sucursal
    /// (<c>Authorization: Bearer …</c>) y el JSON comprimido con gzip.
    /// </summary>
    public const string Ruta = "/api/central/cuadre";

    /// <summary>Las peticiones de cuadre que el central acepta de cada sucursal en una hora; con más, 429.</summary>
    public const int PorHora = 60;

    /// <summary>
    /// Las rondas seguidas sin mejorar (los mismos tramos distintos, o más) con que una tabla queda como «diferencia»: ya no se
    /// espera a que se corrija sola, y se avisa.
    /// </summary>
    public const int RondasSinMejorar = 3;

    /// <summary>Los días como negocio que caben en una petición: hoy y los 7 anteriores.</summary>
    public const int DiasMaximos = 8;

    /// <summary>Las partidas que caben en un día.</summary>
    public const int PartidasMaximas = 1000;

    /// <summary>
    /// Cómo es la versión del programa que dice la tienda («1.0.160», «0.0.0-local»): letras, números, puntos y guiones, de a lo
    /// más 64 caracteres.
    /// </summary>
    public static readonly System.Text.RegularExpressions.Regex FormaDelPrograma = new(@"^[A-Za-z0-9][A-Za-z0-9.+_-]{0,63}\z",
        System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>
    /// La versión del programa de un ensamblado, como va en el resumen: la que dice su compilación, sin lo que sigue al «+»; si no
    /// tiene la forma de <see cref="FormaDelPrograma"/>, «0». La tienda dice la suya y el central la compara con la suya: el día como
    /// negocio se compara solo si son la misma, porque la cuenta del corte puede cambiar de una versión a otra.
    /// </summary>
    public static string ProgramaDe(System.Reflection.Assembly ensamblado) =>
        System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(ensamblado)
            ?.InformationalVersion.Split('+')[0] is { } version && FormaDelPrograma.IsMatch(version) ? version : "0";

    /// <summary>Cómo es el nombre de una partida del día («cobros.efectivo»): letras, números, puntos, guiones y dos puntos.</summary>
    public static readonly System.Text.RegularExpressions.Regex FormaDeLaPartida = new(@"^[A-Za-z0-9][A-Za-z0-9._:-]{0,127}\z",
        System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>
    /// Las opciones del JSON de los dos lados: nombres en camelCase, también los resultados («otroInstante»), y sin sangría. Las
    /// partidas de un día van con su nombre tal cual.
    /// </summary>
    public static JsonSerializerOptions Json { get; } = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) },
        WriteIndented = false,
    };

    /// <summary>El cuerpo de una petición como la manda la tienda: el JSON comprimido con gzip, igual que un lote.</summary>
    public static byte[] Comprimir(ResumenDelCuadre resumen)
    {
        using var salida = new MemoryStream();
        using (var gzip = new GZipStream(salida, CompressionLevel.Fastest, leaveOpen: true))
            JsonSerializer.Serialize(gzip, resumen, Json);
        return salida.ToArray();
    }

    /// <summary>
    /// Descomprime el cuerpo de una petición, sin pasarse de los límites. Si pesa de más, comprimido o ya descomprimido,
    /// <see cref="ResumenRechazado"/> con 413; si no es gzip o viene cortado, con 400. No lee el JSON
    /// (<see cref="LeerCabecera"/> y <see cref="LeerResumen"/>).
    /// </summary>
    public static byte[] Descomprimir(byte[] cuerpo)
    {
        if (cuerpo.Length > BytesComprimidosMaximos)
            throw new ResumenRechazado(413, $"El resumen comprimido pasa de {BytesComprimidosMaximos / 1024} KB.");
        byte[] json;
        try
        {
            using var gzip = new GZipStream(new MemoryStream(cuerpo, writable: false), CompressionMode.Decompress);
            using var destino = new MemoryStream();
            var bufer = new byte[81920];
            int leidos;
            while ((leidos = gzip.Read(bufer)) > 0)
            {
                if (destino.Length + leidos > BytesSinComprimirMaximos)
                    throw new ResumenRechazado(413, $"El resumen descomprimido pasa de {BytesSinComprimirMaximos / 1024 / 1024} MB.");
                destino.Write(bufer, 0, leidos);
            }
            json = destino.ToArray();
        }
        catch (InvalidDataException)
        {
            throw new ResumenRechazado(400, "El resumen no es gzip, o viene cortado.");
        }
        // GZipStream no avisa si el gzip viene cortado: entrega lo que alcanzó. El gzip termina con el largo de lo descomprimido.
        if (cuerpo.Length < 18 || BinaryPrimitives.ReadUInt32LittleEndian(cuerpo.AsSpan(cuerpo.Length - 4)) != (uint)json.Length)
            throw new ResumenRechazado(400, "El resumen viene cortado: el gzip no termina donde dice.");
        return json;
    }

    /// <summary>
    /// La cabecera de un resumen (<see cref="CabeceraDelCuadre"/>), aunque el resto venga en una versión del cuadre que este programa
    /// no entiende: con ella el central contesta «espera» en lugar de rechazarlo. Si ni la cabecera se lee,
    /// <see cref="ResumenRechazado"/> con 400.
    /// </summary>
    public static CabeceraDelCuadre LeerCabecera(byte[] json)
    {
        CabeceraDelCuadre? cabecera;
        try
        {
            cabecera = JsonSerializer.Deserialize<CabeceraDelCuadre>(json, Json);
        }
        catch (JsonException)
        {
            cabecera = null;
        }
        if (cabecera is null || cabecera.Cuadre <= 0 || cabecera.Sucursal == Guid.Empty || cabecera.Epoca == Guid.Empty || cabecera.Hasta < 0)
            throw new ResumenRechazado(400, "El resumen no se lee: le falta su cabecera (la versión del cuadre, la sucursal, la época y el cambio).");
        return cabecera;
    }

    /// <summary>
    /// El resumen completo, ya revisada su forma (<see cref="RevisarForma"/>). Solo para <see cref="Cuadre"/>: de una versión más
    /// nueva se lee solo la cabecera. Si el JSON no se lee, <see cref="ResumenRechazado"/> con 400; si se lee pero su forma no sirve,
    /// con 422. Lo que se contesta nunca repite lo que llegó.
    /// </summary>
    public static ResumenDelCuadre LeerResumen(byte[] json)
    {
        ResumenDelCuadre? resumen;
        try
        {
            resumen = JsonSerializer.Deserialize<ResumenDelCuadre>(json, Json);
        }
        catch (JsonException)
        {
            resumen = null;
        }
        if (resumen is null)
            throw new ResumenRechazado(400, "El resumen no se lee: no es un JSON del contrato del cuadre.");
        RevisarForma(resumen);
        return resumen;
    }

    /// <summary>
    /// Revisa la forma de un resumen que llegó: que estén sus partes, que cada nombre de tabla y de columna tenga la forma de un
    /// nombre (<see cref="ContratoDeSubida.Nombre"/>: nada de comillas, espacios ni SQL), que nada se repita y que nada pase de su
    /// tope. Con algo mal, <see cref="ResumenRechazado"/> con 422 y un motivo fijo: nunca repite lo que llegó.
    /// <para>
    /// No revisa que las tablas existan ni que las cuentas sean ciertas: eso lo decide el central comparando con su réplica.
    /// </para>
    /// </summary>
    public static void RevisarForma(ResumenDelCuadre resumen)
    {
        if (resumen.Cuadre <= 0 || resumen.Sucursal == Guid.Empty || resumen.Epoca == Guid.Empty || resumen.Hasta < 0)
            throw Invalido("le falta su cabecera (la versión del cuadre, la sucursal, la época y el cambio)");
        if (resumen.Estructura is null || !ContratoDeSubida.FormaDeLaEstructura.IsMatch(resumen.Estructura))
            throw Invalido("su estructura no es el Id de una migración (14 dígitos, guion bajo y su nombre)");
        if (resumen.Programa is null || !FormaDelPrograma.IsMatch(resumen.Programa))
            throw Invalido("la versión del programa no tiene la forma de una versión");
        if (resumen.Tablas is null || resumen.Tablas.Count > ContratoDeSubida.TablasMaximas)
            throw Invalido($"no trae sus tablas, o trae más de {ContratoDeSubida.TablasMaximas}");

        var tablas = new HashSet<string>(StringComparer.Ordinal);
        foreach (var tabla in resumen.Tablas)
        {
            if (tabla?.Tabla is null || !ContratoDeSubida.Nombre.IsMatch(tabla.Tabla) || !tablas.Add(tabla.Tabla))
                throw Invalido("trae una tabla sin nombre, con un nombre que no es un nombre, o repetida");
            if (tabla.Columnas is null || tabla.Columnas.Count is 0 or > ContratoDeSubida.ColumnasMaximas
                || tabla.Columnas.Any(c => c is null || !ContratoDeSubida.Nombre.IsMatch(c))
                || tabla.Columnas.Distinct(StringComparer.Ordinal).Count() != tabla.Columnas.Count)
                throw Invalido($"una tabla viene sin columnas, con más de {ContratoDeSubida.ColumnasMaximas}, con una repetida o con una "
                    + "que no es un nombre");
            if (tabla.Filas < 0)
                throw Invalido("una tabla dice que tiene menos de cero filas");
        }

        if (resumen.Tramos is { } tramos)
        {
            if (tramos.Count > TablasConTramosMaximas)
                throw Invalido($"trae los tramos de más de {TablasConTramosMaximas} tablas");
            var conTramos = new HashSet<string>(StringComparer.Ordinal);
            foreach (var deUna in tramos)
            {
                if (deUna?.Tabla is null || !tablas.Contains(deUna.Tabla) || !conTramos.Add(deUna.Tabla))
                    throw Invalido("trae los tramos de una tabla que no está en el resumen, o dos veces los de la misma");
                if (deUna.Tramos is null || deUna.Tramos.Count != Tramos)
                    throw Invalido($"los tramos de una tabla no son {Tramos}");
            }
        }

        if (resumen.Dias is { } dias)
        {
            if (dias.Count > DiasMaximos || dias.Any(d => d is null) || dias.Select(d => d.Fecha).Distinct().Count() != dias.Count)
                throw Invalido($"trae más de {DiasMaximos} días, o uno repetido");
            foreach (var dia in dias)
                if (dia.Partidas is null || dia.Partidas.Count > PartidasMaximas || dia.Partidas.Keys.Any(p => !FormaDeLaPartida.IsMatch(p)))
                    throw Invalido($"un día viene sin partidas, con más de {PartidasMaximas} o con una cuyo nombre no es un nombre");
        }
    }

    private static ResumenRechazado Invalido(string porQue) => new(422, $"El resumen no tiene la forma del contrato: {porQue}.");
}

/// <summary>
/// Lo que el central lee primero de cada resumen, y que no cambia de nombre entre versiones del cuadre: la versión, de quién es y
/// en qué instante se tomó.
/// </summary>
public sealed record CabeceraDelCuadre(int Cuadre, Guid Sucursal, Guid Epoca, long Hasta);

/// <summary>
/// Un resumen que el central no acepta: pesa de más (413), no se lee (400) o su forma no sirve (422). El mensaje es para la tienda
/// y es fijo: nunca repite lo que llegó.
/// </summary>
public sealed class ResumenRechazado(int http, string motivo) : Exception(motivo)
{
    /// <summary>El código HTTP con que se contesta.</summary>
    public int Http { get; } = http;
}

/// <summary>
/// La forma fija de una fila, para sacar su huella: cada valor, en orden, como un byte que dice qué es y luego el valor. Nulo: nada
/// más. Entero: sus 8 bytes. Real: los 8 bytes de su doble. Texto: su largo en bytes (4 bytes) y sus bytes en UTF-8. Bytes: su largo
/// (4 bytes) y los bytes. Los números van con el byte más significativo primero. Con el largo delante, «ab» y «c» no se confunden con
/// «a» y «bc»; con el tipo delante, el entero 2, el real 2.0 y el texto «2» son distintos, como en la base.
/// <para>
/// Los valores son los que guarda SQLite, sin convertir (los de <see cref="ValorDeFila"/>): así la tienda y el central calculan lo
/// mismo sobre lo mismo. Un objeto de estos se usa para muchas filas (<see cref="Empezar"/>), una a la vez.
/// </para>
/// </summary>
public sealed class FormaFija
{
    /// <summary>El byte que va delante de cada valor y dice qué es.</summary>
    public const byte Nulo = 0, Entero = 1, Real = 2, Texto = 3, Bytes = 4;

    private byte[] _bufer = new byte[1024];
    private int _largo;

    /// <summary>Lo escrito de la fila hasta ahora.</summary>
    public ReadOnlySpan<byte> Escrito => _bufer.AsSpan(0, _largo);

    /// <summary>Empieza otra fila.</summary>
    public FormaFija Empezar()
    {
        _largo = 0;
        return this;
    }

    /// <summary>
    /// Agrega un valor como lo da un lector de SQLite: <c>null</c> o <see cref="DBNull"/>, <see cref="long"/>, <see cref="double"/>,
    /// <see cref="string"/> o <see cref="T:byte[]"/>. Cualquier otro tipo ya viene convertido: es un error de quien llama.
    /// </summary>
    public FormaFija Agregar(object? valor)
    {
        switch (valor)
        {
            case long entero:
                var deEntero = Sitio(9);
                deEntero[0] = Entero;
                BinaryPrimitives.WriteInt64BigEndian(deEntero[1..], entero);
                break;
            case string texto:
                // Lo más que ocupa un texto en UTF-8 son 3 bytes por cada carácter de .NET: se escribe y después se anota su largo.
                Asegurar(checked(5 + texto.Length * 3));
                var bytesDelTexto = Encoding.UTF8.GetBytes(texto, _bufer.AsSpan(_largo + 5));
                _bufer[_largo] = Texto;
                BinaryPrimitives.WriteInt32BigEndian(_bufer.AsSpan(_largo + 1), bytesDelTexto);
                _largo += 5 + bytesDelTexto;
                break;
            case null or DBNull:
                Sitio(1)[0] = Nulo;
                break;
            case double real:
                var deReal = Sitio(9);
                deReal[0] = Real;
                BinaryPrimitives.WriteDoubleBigEndian(deReal[1..], real);
                break;
            case byte[] bytes:
                var deBytes = Sitio(5 + bytes.Length);
                deBytes[0] = Bytes;
                BinaryPrimitives.WriteInt32BigEndian(deBytes[1..], bytes.Length);
                bytes.CopyTo(deBytes[5..]);
                break;
            default:
                throw new ArgumentException(
                    $"Un valor de SQLite es nulo, entero, real, texto o bytes; llegó un {valor.GetType().Name}: se convirtió antes del cuadre.", nameof(valor));
        }
        return this;
    }

    /// <summary>Agrega un valor de una fila de un lote o de una llave.</summary>
    public FormaFija Agregar(ValorDeFila valor) => Agregar(valor.Valor);

    /// <summary>La huella de lo escrito: los primeros 16 bytes de su SHA-256 (<see cref="SumaDelCuadre.DeLaHuella"/>).</summary>
    public SumaDelCuadre Huella()
    {
        Span<byte> sha = stackalloc byte[SHA256.HashSizeInBytes];
        SHA256.HashData(Escrito, sha);
        return SumaDelCuadre.DeLaHuella(sha);
    }

    /// <summary>
    /// Si lo escrito es la llave de una fila (sus valores en el orden del modelo, el de <c>PorSubir.Llave</c>): el tramo en que cae
    /// esa fila, de 0 a 255. Es el primer byte de la huella de la llave.
    /// </summary>
    public int Tramo() => (int)(Huella().Primera >> 56);

    /// <summary>La huella de una fila: sus valores en el orden de las columnas del resumen.</summary>
    public static SumaDelCuadre HuellaDe(IEnumerable<ValorDeFila> fila) => De(fila).Huella();

    /// <summary>El tramo en que cae la fila de esa llave (<see cref="Tramo"/>).</summary>
    public static int TramoDe(IEnumerable<ValorDeFila> llave) => De(llave).Tramo();

    private static FormaFija De(IEnumerable<ValorDeFila> valores)
    {
        var forma = new FormaFija();
        foreach (var valor in valores)
            forma.Agregar(valor);
        return forma;
    }

    /// <summary>Hace sitio para <paramref name="bytes"/> bytes más y lo entrega, ya contado en lo escrito.</summary>
    private Span<byte> Sitio(int bytes)
    {
        Asegurar(bytes);
        var sitio = _bufer.AsSpan(_largo, bytes);
        _largo += bytes;
        return sitio;
    }

    private void Asegurar(int bytes)
    {
        if (_bufer.Length - _largo < bytes)
            Array.Resize(ref _bufer, Math.Max(checked(_largo + bytes), _bufer.Length * 2));
    }
}

/// <summary>
/// La suma de las huellas de unas filas: dos números de 64 bits, cada uno sumado por su lado y sin acarreo (lo que pase de 64 bits se
/// pierde). La huella de una fila es la suma de esa sola fila: los primeros 16 bytes del SHA-256 de su <see cref="FormaFija"/>, como dos
/// números. Sumar no depende del orden: la tabla se lee de corrido, sin ordenar, y la suma de los tramos de una tabla es la de la tabla.
/// <para>
/// No es un candado de seguridad (la tienda ya manda sobre su réplica): encuentra accidentes. En el JSON va como 32 letras y números
/// (hexadecimal, en minúsculas); la de una sola fila son los primeros 32 de su SHA-256.
/// </para>
/// </summary>
/// <param name="Primera">Los primeros 8 bytes de cada huella, sumados.</param>
/// <param name="Segunda">Los 8 bytes siguientes de cada huella, sumados.</param>
[JsonConverter(typeof(SumaDelCuadreJson))]
public readonly record struct SumaDelCuadre(ulong Primera, ulong Segunda)
{
    /// <summary>La suma de ninguna fila: la de una tabla vacía.</summary>
    public static SumaDelCuadre Cero => default;

    /// <summary>La huella de una fila, de su SHA-256: sus primeros 16 bytes como dos números.</summary>
    public static SumaDelCuadre DeLaHuella(ReadOnlySpan<byte> sha256) =>
        new(BinaryPrimitives.ReadUInt64BigEndian(sha256), BinaryPrimitives.ReadUInt64BigEndian(sha256[8..]));

    public static SumaDelCuadre operator +(SumaDelCuadre a, SumaDelCuadre b) =>
        unchecked(new SumaDelCuadre(a.Primera + b.Primera, a.Segunda + b.Segunda));

    /// <summary>Lee las 32 letras y números de <see cref="ToString"/>; cualquier otra cosa no es una suma.</summary>
    public static bool TryParse(string? texto, out SumaDelCuadre suma)
    {
        suma = default;
        if (texto is not { Length: 32 } || !texto.All(char.IsAsciiHexDigit))
            return false;
        suma = new SumaDelCuadre(ulong.Parse(texto.AsSpan(0, 16), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture),
            ulong.Parse(texto.AsSpan(16), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture));
        return true;
    }

    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Primera:x16}{Segunda:x16}");
}

/// <summary>Cómo va <see cref="SumaDelCuadre"/> en el JSON: un texto de 32 letras y números.</summary>
public sealed class SumaDelCuadreJson : JsonConverter<SumaDelCuadre>
{
    public override SumaDelCuadre Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.TokenType == JsonTokenType.String && SumaDelCuadre.TryParse(reader.GetString(), out var suma)
            ? suma
            : throw new JsonException("Una suma del cuadre son 32 letras y números (hexadecimal).");

    public override void Write(Utf8JsonWriter writer, SumaDelCuadre value, JsonSerializerOptions options) => writer.WriteStringValue(value.ToString());
}

/// <summary>
/// Lo que manda la tienda: el resumen de su base, tomado en una sola lectura y con todo subido (nada marcado después de
/// <paramref name="Hasta"/>). La segunda petición, la de una tabla que no coincidió, es otro resumen completo, de otra lectura, con
/// los <paramref name="Tramos"/> de esas tablas.
/// </summary>
/// <param name="Cuadre">La versión del cuadre (<see cref="ContratoDelCuadre.Cuadre"/>).</param>
/// <param name="Sucursal">La sucursal de la base: la misma que la de su llave.</param>
/// <param name="Epoca">La época de esa base.</param>
/// <param name="Estructura">La última migración aplicada en esa base. Las filas se comparan solo si es la del central.</param>
/// <param name="Programa">La versión del programa de la tienda. El día se compara solo si es la del central.</param>
/// <param name="Hasta">
/// Hasta qué cambio le confirmó el central a la tienda: el instante del resumen. El central compara solo si su réplica va en ese
/// mismo cambio de esa época.
/// </param>
/// <param name="TomadoUtc">La hora de la tienda al tomarlo: el central la usa para repetir la cuenta del día, no para las suyas.</param>
/// <param name="Piloto">Si la tienda corta en eleventa: cambia qué entra en el corte del día.</param>
/// <param name="Tablas">Cada tabla que sube, con sus filas y su suma.</param>
/// <param name="Dias">Los últimos días como negocio; sin ellos, solo se comparan las filas.</param>
/// <param name="Tramos">Los 256 tramos de las tablas que no coincidieron; solo en la segunda petición.</param>
/// <param name="CobraEnEleventa">
/// Si la tienda cobra en eleventa (con la lectura o el envío a eleventa prendidos): cambia qué cuentan sus reportes de ventas, y no
/// está en la réplica. Es aparte de <paramref name="Piloto"/>, que es si corta allá. Opcional: una tienda de antes no lo manda, y
/// no entra en el cuadre; lo guardará el panel del central (docs/propuestas/central-panel.md).
/// </param>
public sealed record ResumenDelCuadre(
    int Cuadre, Guid Sucursal, Guid Epoca, string Estructura, string Programa, long Hasta, DateTime TomadoUtc, bool Piloto,
    IReadOnlyList<TablaDelResumen> Tablas,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<DiaDelCuadre>? Dias = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<TramosDeUnaTabla>? Tramos = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? CobraEnEleventa = null);

/// <summary>Una tabla en el resumen.</summary>
/// <param name="Tabla">El nombre de la tabla en la base.</param>
/// <param name="Columnas">
/// Las columnas que entran en la huella de cada fila, en ese orden: la llave y las que suben, por nombre. Si no son las del central,
/// esa tabla no se compara.
/// </param>
/// <param name="Filas">Cuántas filas tiene.</param>
/// <param name="Suma">La suma de las huellas de sus filas.</param>
public sealed record TablaDelResumen(string Tabla, IReadOnlyList<string> Columnas, long Filas, SumaDelCuadre Suma);

/// <summary>Los tramos de una tabla: <see cref="ContratoDelCuadre.Tramos"/>, en orden (el primero es el tramo 0).</summary>
public sealed record TramosDeUnaTabla(string Tabla, IReadOnlyList<TramoDelCuadre> Tramos);

/// <summary>Un tramo de una tabla: cuántas filas cayeron en él y la suma de sus huellas. En el JSON va como <c>[filas, "suma"]</c>.</summary>
[JsonConverter(typeof(TramoDelCuadreJson))]
public readonly record struct TramoDelCuadre(long Filas, SumaDelCuadre Suma);

/// <summary>Cómo va <see cref="TramoDelCuadre"/> en el JSON: <c>[filas, "suma"]</c>.</summary>
public sealed class TramoDelCuadreJson : JsonConverter<TramoDelCuadre>
{
    private const string Forma = "Un tramo del cuadre va como [filas, \"suma\"].";

    public override TramoDelCuadre Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartArray || !reader.Read() || reader.TokenType != JsonTokenType.Number
            || !reader.TryGetInt64(out var filas) || filas < 0 || !reader.Read())
            throw new JsonException(Forma);
        var suma = JsonSerializer.Deserialize<SumaDelCuadre>(ref reader, options);
        if (!reader.Read() || reader.TokenType != JsonTokenType.EndArray)
            throw new JsonException(Forma);
        return new TramoDelCuadre(filas, suma);
    }

    public override void Write(Utf8JsonWriter writer, TramoDelCuadre value, JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        writer.WriteNumberValue(value.Filas);
        writer.WriteStringValue(value.Suma.ToString());
        writer.WriteEndArray();
    }
}

/// <summary>
/// Un día como negocio, en la hora de la tienda: cada partida del corte de ese día con su número (tickets, o centavos). Qué partidas
/// hay lo dice el paso del día (docs/propuestas/central-cuadre.md, «El día cuadra como negocio»).
/// </summary>
public sealed record DiaDelCuadre(DateOnly Fecha, IReadOnlyDictionary<string, long> Partidas);

/// <summary>Lo que el central decidió con un resumen.</summary>
public enum ResultadoDelCuadre
{
    /// <summary>Todo lo comparado coincide.</summary>
    Cuadra,

    /// <summary>Hay tablas o partidas que no coinciden: la tienda pide el detalle, marca y sube.</summary>
    Distinto,

    /// <summary>
    /// La réplica va en otro cambio o en otra época que el resumen (<see cref="RespuestaDelCuadre.Epoca"/> y
    /// <see cref="RespuestaDelCuadre.Hasta"/> dicen en cuál). No es una diferencia: se reintenta; si el central va atrás, la tienda
    /// sube todo.
    /// </summary>
    OtroInstante,

    /// <summary>La tienda y el central tienen versiones distintas: no se comparó nada, y no es una diferencia.</summary>
    SinComparar,

    /// <summary>El central no conoce esa estructura o esa versión del cuadre: la tienda reintenta después.</summary>
    Espera,
}

/// <summary>
/// Lo que contesta el central a un resumen. Solo nombres: de tablas, de columnas y de partidas, y las llaves del detalle; nunca un
/// importe ni una cantidad.
/// </summary>
/// <param name="Epoca">La época de la réplica.</param>
/// <param name="Hasta">Hasta qué cambio va la réplica.</param>
/// <param name="AhoraUtc">La hora del central: si difiere mucho de la de la tienda, la tienda avisa que su reloj está mal.</param>
/// <param name="Distintas">Las tablas que no coinciden.</param>
/// <param name="SinComparar">Las tablas que no se compararon (sus columnas no son las del central).</param>
/// <param name="Dias">De cada día que no coincide, qué partidas.</param>
/// <param name="Detalle">De las tablas que traían tramos, las llaves de los tramos que no coinciden.</param>
/// <param name="DiasComparados">
/// Cuántos días como negocio se compararon (paso 6d). Nulo si el día no se comparó: la tienda no los mandó, las versiones del
/// programa no son la misma, o el central es de antes y no los compara. Sin esto, un <paramref name="Dias"/> vacío no dice si los
/// días coinciden o si nadie los miró.
/// </param>
public sealed record RespuestaDelCuadre(
    ResultadoDelCuadre Resultado, Guid Epoca, long Hasta, DateTime AhoraUtc,
    IReadOnlyList<string> Distintas, IReadOnlyList<string> SinComparar, IReadOnlyList<DiaDistinto> Dias,
    IReadOnlyList<DetalleDeUnaTabla> Detalle,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? DiasComparados = null);

/// <summary>Un día que no coincide: los nombres de sus partidas distintas, sin sus números.</summary>
public sealed record DiaDistinto(DateOnly Fecha, IReadOnlyList<string> Partidas);

/// <summary>El detalle de una tabla: los tramos que no coinciden, con las filas que el central tiene en ellos.</summary>
/// <param name="Completo">
/// Si están todos los tramos distintos de la tabla. Si no cupieron (<see cref="ContratoDelCuadre.LlavesDelDetalleMaximas"/> y
/// <see cref="ContratoDelCuadre.BytesDelDetalleMaximos"/>, entre todas las tablas de la respuesta), van los que sí, cada uno
/// entero; si ni uno cupo, la tabla va sin tramos.
/// </param>
public sealed record DetalleDeUnaTabla(string Tabla, bool Completo, IReadOnlyList<DetalleDeUnTramo> Tramos);

/// <summary>Las filas que el central tiene en un tramo.</summary>
/// <param name="Tramo">El número del tramo, de 0 a 255.</param>
public sealed record DetalleDeUnTramo(int Tramo, IReadOnlyList<FilaDelDetalle> Llaves);

/// <summary>
/// Una fila del central en el detalle: su llave (como en <c>PorSubir.Llave</c>) y su huella. En el JSON va como
/// <c>[[llave], "huella"]</c>.
/// </summary>
[JsonConverter(typeof(FilaDelDetalleJson))]
public sealed record FilaDelDetalle(IReadOnlyList<ValorDeFila> Llave, SumaDelCuadre Huella);

/// <summary>Cómo va <see cref="FilaDelDetalle"/> en el JSON: <c>[[llave], "huella"]</c>.</summary>
public sealed class FilaDelDetalleJson : JsonConverter<FilaDelDetalle>
{
    private const string Forma = "Una fila del detalle va como [[llave], \"huella\"].";

    public override FilaDelDetalle Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartArray || !reader.Read() || reader.TokenType != JsonTokenType.StartArray)
            throw new JsonException(Forma);
        var llave = JsonSerializer.Deserialize<List<ValorDeFila>>(ref reader, options) ?? throw new JsonException(Forma);
        if (!reader.Read())
            throw new JsonException(Forma);
        var huella = JsonSerializer.Deserialize<SumaDelCuadre>(ref reader, options);
        if (!reader.Read() || reader.TokenType != JsonTokenType.EndArray)
            throw new JsonException(Forma);
        return new FilaDelDetalle(llave, huella);
    }

    public override void Write(Utf8JsonWriter writer, FilaDelDetalle value, JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        JsonSerializer.Serialize(writer, value.Llave, options);
        writer.WriteStringValue(value.Huella.ToString());
        writer.WriteEndArray();
    }
}
