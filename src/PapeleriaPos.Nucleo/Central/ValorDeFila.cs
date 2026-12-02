using System.Buffers;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PapeleriaPos.Nucleo.Central;

/// <summary>
/// Un valor de una fila que sube al central, con su tipo de SQLite tal cual (docs/propuestas/central-subida-y-cuadre.md, «El contrato de
/// la subida»): nulo, entero, real, texto o bytes. La tienda lo lee de su base sin convertirlo y el central lo guarda igual en la réplica:
/// un Guid es el texto que guardó la base, una fecha también, un decimal lo que la base tenga. Así el cuadre (paso 6) compara lo mismo de
/// los dos lados.
/// <para>
/// En el JSON: <c>null</c>; un entero, sin punto (<c>42</c>); un real, siempre con punto o exponente (<c>42.0</c>, <c>1.5E-07</c>); un
/// texto entre comillas; y los bytes como <c>{"b64":"…"}</c> (Base64 normal, con relleno). Un número sin punto que no cabe en 64 bits no
/// se lee.
/// </para>
/// </summary>
[JsonConverter(typeof(ValorDeFilaJson))]
public readonly struct ValorDeFila : IEquatable<ValorDeFila>
{
    private ValorDeFila(object? valor) => Valor = valor;

    /// <summary>El valor: <c>null</c>, <see cref="long"/>, <see cref="double"/>, <see cref="string"/> o <see cref="T:byte[]"/>.</summary>
    public object? Valor { get; }

    public static ValorDeFila Nulo => default;

    public static ValorDeFila Entero(long valor) => new(valor);

    /// <summary>Un real finito: SQLite no guarda NaN (lo vuelve nulo) y JSON no tiene infinito.</summary>
    public static ValorDeFila Real(double valor) =>
        double.IsFinite(valor) ? new(valor) : throw new ArgumentOutOfRangeException(nameof(valor), valor, "Un real que sube al central tiene que ser finito.");

    public static ValorDeFila Texto(string valor) => new(valor ?? throw new ArgumentNullException(nameof(valor)));

    public static ValorDeFila Bytes(byte[] valor) => new(valor ?? throw new ArgumentNullException(nameof(valor)));

    /// <summary>
    /// Lo que devuelve un lector de SQLite (<c>GetValue</c>) sin convertir: <see cref="DBNull"/> o <c>null</c>, <see cref="long"/>,
    /// <see cref="double"/>, <see cref="string"/> o <see cref="T:byte[]"/>. Cualquier otro tipo es un error de quien arma el lote: ya
    /// viene convertido.
    /// </summary>
    public static ValorDeFila DeSqlite(object? valor) => valor switch
    {
        null or DBNull => Nulo,
        long entero => Entero(entero),
        double real => Real(real),
        string texto => Texto(texto),
        byte[] bytes => Bytes(bytes),
        _ => throw new ArgumentException(
            $"Un valor de SQLite es nulo, entero, real, texto o bytes; llegó un {valor.GetType().Name}: se convirtió antes de subir.", nameof(valor)),
    };

    /// <summary>Para guardarlo en la réplica: <see cref="DBNull.Value"/> en lugar de <c>null</c>.</summary>
    public object ParaSqlite => Valor ?? DBNull.Value;

    public bool EsNulo => Valor is null;

    public bool Equals(ValorDeFila otro) => (Valor, otro.Valor) switch
    {
        (null, null) => true,
        (byte[] a, byte[] b) => a.AsSpan().SequenceEqual(b),
        (long a, long b) => a == b,
        // Por sus bits: 0.0 y -0.0 son distintos en la base (y en el cuadre), y NaN no existe aquí.
        (double a, double b) => BitConverter.DoubleToInt64Bits(a) == BitConverter.DoubleToInt64Bits(b),
        (string a, string b) => string.Equals(a, b, StringComparison.Ordinal),
        _ => false,
    };

    public override bool Equals(object? obj) => obj is ValorDeFila otro && Equals(otro);

    public override int GetHashCode() => Valor switch
    {
        null => 0,
        byte[] bytes => bytes.Length,
        double real => BitConverter.DoubleToInt64Bits(real).GetHashCode(),
        var valor => valor.GetHashCode(),
    };

    public static bool operator ==(ValorDeFila a, ValorDeFila b) => a.Equals(b);

    public static bool operator !=(ValorDeFila a, ValorDeFila b) => !a.Equals(b);

    public override string ToString() => Valor switch
    {
        null => "null",
        byte[] bytes => $"({bytes.Length} bytes)",
        double real => ValorDeFilaJson.Real(real),
        long entero => entero.ToString(CultureInfo.InvariantCulture),
        var texto => $"«{texto}»",
    };
}

/// <summary>Cómo va <see cref="ValorDeFila"/> en el JSON del lote.</summary>
public sealed class ValorDeFilaJson : JsonConverter<ValorDeFila>
{
    /// <summary>La única propiedad del objeto de los bytes.</summary>
    public const string PropiedadDeBytes = "b64";

    public override ValorDeFila Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.Null:
                return ValorDeFila.Nulo;
            case JsonTokenType.String:
                return ValorDeFila.Texto(reader.GetString()!);
            case JsonTokenType.Number:
                var crudo = reader.HasValueSequence ? reader.ValueSequence.ToArray() : reader.ValueSpan.ToArray();
                if (crudo.AsSpan().IndexOfAny((byte)'.', (byte)'e', (byte)'E') >= 0)
                    return reader.TryGetDouble(out var real) && double.IsFinite(real)
                        ? ValorDeFila.Real(real)
                        : throw new JsonException("Un real del lote no cabe en un double.");
                return reader.TryGetInt64(out var entero) ? ValorDeFila.Entero(entero) : throw new JsonException("Un entero del lote no cabe en 64 bits.");
            case JsonTokenType.StartObject:
                if (!reader.Read() || reader.TokenType != JsonTokenType.PropertyName || !reader.ValueTextEquals(PropiedadDeBytes))
                    throw new JsonException($"Un objeto en una fila solo puede ser {{\"{PropiedadDeBytes}\":\"…\"}}.");
                if (!reader.Read() || reader.TokenType != JsonTokenType.String)
                    throw new JsonException($"«{PropiedadDeBytes}» va con un texto en Base64.");
                byte[] bytes;
                try
                {
                    bytes = reader.GetBytesFromBase64();
                }
                catch (FormatException ex)
                {
                    throw new JsonException($"«{PropiedadDeBytes}» no es Base64.", ex);
                }
                if (!reader.Read() || reader.TokenType != JsonTokenType.EndObject)
                    throw new JsonException($"Un objeto en una fila solo puede ser {{\"{PropiedadDeBytes}\":\"…\"}}.");
                return ValorDeFila.Bytes(bytes);
            default:
                throw new JsonException($"Un valor de una fila es nulo, número, texto o {{\"{PropiedadDeBytes}\":\"…\"}}; llegó {reader.TokenType}.");
        }
    }

    public override void Write(Utf8JsonWriter writer, ValorDeFila value, JsonSerializerOptions options)
    {
        switch (value.Valor)
        {
            case null:
                writer.WriteNullValue();
                break;
            case long entero:
                writer.WriteNumberValue(entero);
                break;
            case double real:
                writer.WriteRawValue(Real(real), skipInputValidation: true);
                break;
            case string texto:
                writer.WriteStringValue(texto);
                break;
            case byte[] bytes:
                writer.WriteStartObject();
                writer.WriteBase64String(PropiedadDeBytes, bytes);
                writer.WriteEndObject();
                break;
        }
    }

    /// <summary>Un real como texto que se lee igual (redondo) y siempre con punto o exponente, para no confundirlo con un entero.</summary>
    internal static string Real(double real)
    {
        var texto = real.ToString("R", CultureInfo.InvariantCulture);
        return texto.AsSpan().IndexOfAny('.', 'E', 'e') >= 0 ? texto : texto + ".0";
    }
}
