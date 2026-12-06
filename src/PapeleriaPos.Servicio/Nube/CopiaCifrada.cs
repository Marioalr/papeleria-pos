using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace PapeleriaPos.Servicio.Nube;

/// <summary>
/// El código de recuperación de las copias en la nube (auditoría 2, D8): 8 grupos de 6 cifras, como la clave de recuperación de BitLocker. Cada
/// grupo lleva 16 bits del secreto multiplicados por 11: un grupo mal escrito (una cifra cambiada o dos volteadas) casi siempre deja de ser
/// múltiplo de 11 y se dice cuál. El secreto (128 bits al azar) no se usa directo: de él salen, con HKDF, la clave AES-256 y su huella.
/// </summary>
public static class CodigoDeRecuperacion
{
    public const int Grupos = 8;

    private const int BytesDelSecreto = Grupos * 2;
    private static readonly byte[] Sal = Encoding.ASCII.GetBytes("papeleria-pos/nube/v1");

    /// <summary>Un secreto nuevo, al azar.</summary>
    public static byte[] Nuevo() => RandomNumberGenerator.GetBytes(BytesDelSecreto);

    /// <summary>Como se escribe en la hoja: <c>123456-234567-…</c>.</summary>
    public static string Escribir(ReadOnlySpan<byte> secreto)
    {
        if (secreto.Length != BytesDelSecreto)
            throw new ArgumentException($"El secreto lleva {BytesDelSecreto} bytes.", nameof(secreto));
        var grupos = new string[Grupos];
        for (var i = 0; i < Grupos; i++)
            grupos[i] = (BinaryPrimitives.ReadUInt16BigEndian(secreto.Slice(i * 2, 2)) * 11).ToString("D6", CultureInfo.InvariantCulture);
        return string.Join('-', grupos);
    }

    /// <summary>Lee lo que se escribió (con guiones, espacios o nada entre grupos). Si no sirve, dice por qué (y qué grupo).</summary>
    public static bool TryLeer(string? texto, out byte[] secreto, out string? problema)
    {
        secreto = [];
        var cifras = new string((texto ?? "").Where(c => !char.IsWhiteSpace(c) && c != '-').ToArray());
        if (cifras.Length != Grupos * 6 || !cifras.All(char.IsAsciiDigit))
        {
            problema = $"El código son {Grupos} grupos de 6 cifras (48 cifras); se escribieron {cifras.Count(char.IsAsciiDigit)} cifras"
                + (cifras.All(char.IsAsciiDigit) ? "." : " y algo que no es cifra.");
            return false;
        }
        var bytes = new byte[BytesDelSecreto];
        for (var i = 0; i < Grupos; i++)
        {
            var grupo = int.Parse(cifras.AsSpan(i * 6, 6), CultureInfo.InvariantCulture);
            if (grupo % 11 != 0 || grupo / 11 > ushort.MaxValue)
            {
                problema = $"El grupo {i + 1} ({cifras.Substring(i * 6, 6)}) no está bien escrito: revísalo en la hoja.";
                return false;
            }
            BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(i * 2, 2), (ushort)(grupo / 11));
        }
        secreto = bytes;
        problema = null;
        return true;
    }

    /// <summary>La clave AES-256 y su huella (8 bytes, va en cada copia para decir pronto si el código no es el suyo).</summary>
    public static (byte[] Clave, byte[] Huella) Derivar(byte[] secreto) =>
        (HKDF.DeriveKey(HashAlgorithmName.SHA256, secreto, 32, Sal, Encoding.ASCII.GetBytes("clave aes-256-gcm")),
            HKDF.DeriveKey(HashAlgorithmName.SHA256, secreto, 8, Sal, Encoding.ASCII.GetBytes("huella")));
}

/// <summary>Una copia cifrada que no se pudo abrir: el porqué, para quien la abre.</summary>
public sealed class CopiaCifradaException(string message) : Exception(message);

/// <summary>
/// Una copia de la base para la nube (auditoría 2, D8): comprimida y cifrada con AES-256-GCM por trozos de 1 MiB, para que no salga de la
/// tienda nada legible. <c>AesGcm</c> cifra un búfer de una vez, así que cada trozo va con su nonce (8 bytes al azar de la copia y el número
/// del trozo) y su etiqueta; los datos asociados llevan el encabezado, el número del trozo y si es el último: no se puede cortar, reordenar ni
/// cambiar nada sin que se note. Dentro va el SHA-256 de la base, que se revisa al abrirla.
/// <code>
/// encabezado: «PPOSNUBE», versión (1), huella de la clave (8), nonce de la copia (8), tamaño del trozo (4), SHA-256 de la base (32),
///             largo del nombre (2) y el nombre de la base (UTF-8)
/// cada trozo: último (1), largo (4), cifrado (largo), etiqueta (16)
/// </code>
/// </summary>
public static class CopiaCifrada
{
    public const string Extension = ".cifrado";
    public const int Trozo = 1024 * 1024;

    private static readonly byte[] Magia = Encoding.ASCII.GetBytes("PPOSNUBE");
    private const byte Version = 1;
    private const int Etiqueta = 16;

    /// <summary>
    /// Comprime y cifra <paramref name="origen"/> en <paramref name="destino"/> (primero en temporales junto a él; al final, el nombre). Devuelve
    /// lo que pesa la copia.
    /// </summary>
    public static long Cifrar(string origen, string destino, byte[] secreto, CancellationToken ct = default)
    {
        var (clave, huella) = CodigoDeRecuperacion.Derivar(secreto);
        var comprimido = destino + ".comprimido.tmp";
        var temporal = destino + ".tmp";
        try
        {
            byte[] sha;
            using (var entrada = new FileStream(origen, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var salida = new FileStream(comprimido, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            {
                using (var gzip = new GZipStream(salida, CompressionLevel.Optimal, leaveOpen: true))
                {
                    var bufer = new byte[Trozo];
                    int leidos;
                    while ((leidos = entrada.Read(bufer)) > 0)
                    {
                        ct.ThrowIfCancellationRequested();
                        hash.AppendData(bufer, 0, leidos);
                        gzip.Write(bufer, 0, leidos);
                    }
                }
                sha = hash.GetHashAndReset();
            }
            var encabezado = Encabezado(huella, RandomNumberGenerator.GetBytes(8), sha, Path.GetFileName(origen));
            using (var entrada = new FileStream(comprimido, FileMode.Open, FileAccess.Read, FileShare.None))
            using (var salida = new FileStream(temporal, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var aes = new AesGcm(clave, Etiqueta))
            {
                salida.Write(encabezado);
                var nonceDeLaCopia = encabezado.AsSpan(Magia.Length + 1 + 8, 8).ToArray();
                var claro = new byte[Trozo];
                var cifrado = new byte[Trozo];
                var etiqueta = new byte[Etiqueta];
                var total = entrada.Length;
                var numero = 0u;
                long llevados = 0;
                do
                {
                    ct.ThrowIfCancellationRequested();
                    var largo = (int)Math.Min(Trozo, total - llevados);
                    entrada.ReadExactly(claro, 0, largo);
                    llevados += largo;
                    var ultimo = llevados == total;
                    aes.Encrypt(Nonce(nonceDeLaCopia, numero), claro.AsSpan(0, largo), cifrado.AsSpan(0, largo), etiqueta,
                        Asociados(encabezado, numero, ultimo));
                    salida.WriteByte(ultimo ? (byte)1 : (byte)0);
                    Span<byte> largoEnBytes = stackalloc byte[4];
                    BinaryPrimitives.WriteInt32BigEndian(largoEnBytes, largo);
                    salida.Write(largoEnBytes);
                    salida.Write(cifrado, 0, largo);
                    salida.Write(etiqueta);
                    numero++;
                }
                while (llevados < total);
                salida.Flush(flushToDisk: true);
            }
            File.Move(temporal, destino, overwrite: true);
            return new FileInfo(destino).Length;
        }
        finally
        {
            Borrar(comprimido);
            Borrar(temporal);
        }
    }

    /// <summary>
    /// Abre una copia cifrada con el secreto del código de recuperación y deja la base en <paramref name="destino"/>. Si el código no es el suyo,
    /// o la copia está incompleta, dañada o cambiada, lo dice (<see cref="CopiaCifradaException"/>) y no deja nada.
    /// </summary>
    /// <returns>El nombre que tenía la base en la caja (de qué día y de qué tipo era).</returns>
    public static string Descifrar(string origen, string destino, byte[] secreto, CancellationToken ct = default)
    {
        var (clave, huella) = CodigoDeRecuperacion.Derivar(secreto);
        var comprimido = destino + ".comprimido.tmp";
        var temporal = destino + ".tmp";
        try
        {
            byte[] encabezado, sha;
            string nombre;
            using (var entrada = new FileStream(origen, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                (encabezado, sha, nombre, var suHuella, var trozo) = LeerEncabezado(entrada);
                if (!CryptographicOperations.FixedTimeEquals(suHuella, huella))
                    throw new CopiaCifradaException("Ese código no es el de esta copia: revisa que sea la hoja de esta tienda y que esté bien escrito.");
                if (trozo is <= 0 or > 64 * 1024 * 1024)
                    throw new CopiaCifradaException("La copia está dañada (el encabezado no cuadra).");
                var nonceDeLaCopia = encabezado.AsSpan(Magia.Length + 1 + 8, 8).ToArray();
                using var salida = new FileStream(comprimido, FileMode.Create, FileAccess.Write, FileShare.None);
                using var aes = new AesGcm(clave, Etiqueta);
                var cifrado = new byte[trozo];
                var claro = new byte[trozo];
                var etiqueta = new byte[Etiqueta];
                Span<byte> largoEnBytes = stackalloc byte[4];
                var numero = 0u;
                while (true)
                {
                    ct.ThrowIfCancellationRequested();
                    var marca = entrada.ReadByte();
                    if (marca < 0)
                        throw new CopiaCifradaException("La copia está incompleta (le falta el final): bájala otra vez de la nube.");
                    if (marca > 1 || entrada.Read(largoEnBytes) != 4)
                        throw new CopiaCifradaException("La copia está dañada.");
                    var largo = BinaryPrimitives.ReadInt32BigEndian(largoEnBytes);
                    if (largo < 0 || largo > trozo)
                        throw new CopiaCifradaException("La copia está dañada.");
                    try
                    {
                        entrada.ReadExactly(cifrado, 0, largo);
                        entrada.ReadExactly(etiqueta);
                    }
                    catch (EndOfStreamException)
                    {
                        throw new CopiaCifradaException("La copia está incompleta (le falta el final): bájala otra vez de la nube.");
                    }
                    try
                    {
                        aes.Decrypt(Nonce(nonceDeLaCopia, numero), cifrado.AsSpan(0, largo), etiqueta, claro.AsSpan(0, largo),
                            Asociados(encabezado, numero, marca == 1));
                    }
                    catch (AuthenticationTagMismatchException)
                    {
                        throw new CopiaCifradaException($"La copia está dañada o se cambió (trozo {numero + 1}): no se puede abrir.");
                    }
                    salida.Write(claro, 0, largo);
                    numero++;
                    if (marca == 1)
                        break;
                }
                if (entrada.ReadByte() >= 0)
                    throw new CopiaCifradaException("La copia trae algo de más después del final: no se puede confiar en ella.");
            }
            using (var entrada = new FileStream(comprimido, FileMode.Open, FileAccess.Read, FileShare.None))
            using (var gzip = new GZipStream(entrada, CompressionMode.Decompress))
            using (var salida = new FileStream(temporal, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            {
                var bufer = new byte[Trozo];
                int leidos;
                while ((leidos = gzip.Read(bufer)) > 0)
                {
                    ct.ThrowIfCancellationRequested();
                    hash.AppendData(bufer, 0, leidos);
                    salida.Write(bufer, 0, leidos);
                }
                if (!CryptographicOperations.FixedTimeEquals(hash.GetHashAndReset(), sha))
                    throw new CopiaCifradaException("La base que salió no es la que se subió (su SHA-256 no cuadra): no se puede confiar en ella.");
                salida.Flush(flushToDisk: true);
            }
            File.Move(temporal, destino, overwrite: false);
            return nombre;
        }
        catch (InvalidDataException)
        {
            throw new CopiaCifradaException("La copia está dañada (no se pudo descomprimir).");
        }
        finally
        {
            Borrar(comprimido);
            Borrar(temporal);
        }
    }

    /// <summary>El nombre que tenía la base (sin abrir la copia ni pedir el código), o vacío si el archivo no es una copia de la nube.</summary>
    public static string? NombreDeLaBase(string origen)
    {
        try
        {
            using var entrada = new FileStream(origen, FileMode.Open, FileAccess.Read, FileShare.Read);
            return LeerEncabezado(entrada).Nombre;
        }
        catch (CopiaCifradaException)
        {
            return null;
        }
    }

    private static byte[] Encabezado(byte[] huella, byte[] nonceDeLaCopia, byte[] sha, string nombre)
    {
        var nombreEnBytes = Encoding.UTF8.GetBytes(nombre.Length > 200 ? nombre[..200] : nombre);
        var encabezado = new byte[Magia.Length + 1 + 8 + 8 + 4 + 32 + 2 + nombreEnBytes.Length];
        var i = 0;
        Magia.CopyTo(encabezado, i);
        i += Magia.Length;
        encabezado[i++] = Version;
        huella.CopyTo(encabezado, i);
        i += 8;
        nonceDeLaCopia.CopyTo(encabezado, i);
        i += 8;
        BinaryPrimitives.WriteInt32BigEndian(encabezado.AsSpan(i, 4), Trozo);
        i += 4;
        sha.CopyTo(encabezado, i);
        i += 32;
        BinaryPrimitives.WriteUInt16BigEndian(encabezado.AsSpan(i, 2), (ushort)nombreEnBytes.Length);
        i += 2;
        nombreEnBytes.CopyTo(encabezado, i);
        return encabezado;
    }

    private static (byte[] Encabezado, byte[] Sha, string Nombre, byte[] Huella, int Trozo) LeerEncabezado(Stream entrada)
    {
        var fijo = new byte[Magia.Length + 1 + 8 + 8 + 4 + 32 + 2];
        if (entrada.ReadAtLeast(fijo, fijo.Length, throwOnEndOfStream: false) != fijo.Length || !fijo.AsSpan(0, Magia.Length).SequenceEqual(Magia))
            throw new CopiaCifradaException("Ese archivo no es una copia de la nube de PapeleriaPos.");
        if (fijo[Magia.Length] != Version)
            throw new CopiaCifradaException($"Esa copia es de otra versión del formato ({fijo[Magia.Length]}): ábrela con una versión más nueva del programa.");
        var i = Magia.Length + 1;
        var huella = fijo.AsSpan(i, 8).ToArray();
        i += 16;
        var trozo = BinaryPrimitives.ReadInt32BigEndian(fijo.AsSpan(i, 4));
        i += 4;
        var sha = fijo.AsSpan(i, 32).ToArray();
        i += 32;
        var largoDelNombre = BinaryPrimitives.ReadUInt16BigEndian(fijo.AsSpan(i, 2));
        var nombreEnBytes = new byte[largoDelNombre];
        if (entrada.ReadAtLeast(nombreEnBytes, largoDelNombre, throwOnEndOfStream: false) != largoDelNombre)
            throw new CopiaCifradaException("La copia está incompleta (le falta el final): bájala otra vez de la nube.");
        return ([.. fijo, .. nombreEnBytes], sha, Path.GetFileName(Encoding.UTF8.GetString(nombreEnBytes)), huella, trozo);
    }

    private static byte[] Nonce(byte[] nonceDeLaCopia, uint numero)
    {
        var nonce = new byte[12];
        nonceDeLaCopia.CopyTo(nonce, 0);
        BinaryPrimitives.WriteUInt32BigEndian(nonce.AsSpan(8, 4), numero);
        return nonce;
    }

    private static byte[] Asociados(byte[] encabezado, uint numero, bool ultimo)
    {
        var asociados = new byte[encabezado.Length + 5];
        encabezado.CopyTo(asociados, 0);
        BinaryPrimitives.WriteUInt32BigEndian(asociados.AsSpan(encabezado.Length, 4), numero);
        asociados[^1] = ultimo ? (byte)1 : (byte)0;
        return asociados;
    }

    private static void Borrar(string archivo)
    {
        try
        {
            File.Delete(archivo);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Un temporal: lo vuelve a intentar la siguiente vez.
        }
    }
}
