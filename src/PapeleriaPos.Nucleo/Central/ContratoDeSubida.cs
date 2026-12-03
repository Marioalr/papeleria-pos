using System.Buffers.Binary;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PapeleriaPos.Nucleo.Central;

/// <summary>
/// El contrato entre la caja principal de cada sucursal y el central (docs/propuestas/central-subida-y-cuadre.md, «El contrato de la
/// subida»): cómo va un lote, qué contesta el central, los límites y el enlace. Lo usan los dos lados, del mismo programa: la tienda arma
/// y manda (paso 5) y el central recibe (paso 4). Lo que aquí cambie de forma que el otro lado no entienda sube <see cref="Protocolo"/>.
/// </summary>
public static class ContratoDeSubida
{
    /// <summary>
    /// La versión del protocolo. Un lote con una más nueva que la del central va a cuarentena (el central se actualiza primero); una más
    /// vieja que la que el central todavía lee se rechaza.
    /// </summary>
    public const int Protocolo = 1;

    /// <summary>
    /// La estructura más vieja de una tienda que el central todavía lee (el Id de una migración del POS). Un lote de una tienda más vieja
    /// no se aplica: se rechaza con «actualiza la tienda». Sube cuando una migración quita o renombra una columna o una tabla que viaja:
    /// lo de antes de esa migración ya no cae donde debe (docs/propuestas/central-subida-y-cuadre.md, «Lo que aplica el central»). Una
    /// prueba del repositorio lo exige.
    /// </summary>
    public const string EstructuraMinima = "20261201043502_NumeroDelDia";

    /// <summary>
    /// Donde la tienda pide su llave con el código de un solo uso: no pide llave, pide el código. La otra que no pide llave es
    /// <see cref="RutaDelEstado"/>.
    /// </summary>
    public const string RutaDelEnlace = "/api/central/enlace";

    /// <summary>El estado del central, sin llave ni código: solo el modo y la versión del programa.</summary>
    public const string RutaDelEstado = "/api/central/estado";

    /// <summary>Donde la tienda manda cada lote, con su llave.</summary>
    public const string RutaDeLotes = "/api/central/lotes";

    /// <summary>Cómo va la llave en cada petición: <c>Authorization: Bearer &lt;llave&gt;</c>.</summary>
    public const string EsquemaDeLaLlave = "Bearer";

    /// <summary>El cuerpo de un lote va comprimido: <c>Content-Encoding: gzip</c>, con JSON adentro. Sin ese encabezado, 400.</summary>
    public const string Compresion = "gzip";

    /// <summary>
    /// El <see cref="RespuestaDelLote.Codigo"/> de un «rechazado» porque el lote es de una época que el central ya apartó: la tienda lo
    /// reconoce por este código (no por el motivo, que es para personas) y sube todo con época nueva en lugar de detenerse.
    /// </summary>
    public const string CodigoEpocaApartada = "epoca-apartada";

    /// <summary>Lo más que pesa un lote comprimido. La fila más grande de hoy (un documento de compra de 10 MB) cabe.</summary>
    public const int BytesComprimidosMaximos = 24 * 1024 * 1024;

    /// <summary>Lo más que pesa un lote ya descomprimido: más que esto se corta al leer (una bomba de gzip no pasa de aquí).</summary>
    public const int BytesSinComprimirMaximos = 64 * 1024 * 1024;

    /// <summary>Lo más de filas más borrados en un lote.</summary>
    public const int FilasMaximas = 5000;

    /// <summary>
    /// Lo que la tienda junta en un lote (paso 5): hasta estas filas o hasta <see cref="BytesPorLote"/>, lo que llegue primero. Una fila
    /// más grande que eso va sola.
    /// </summary>
    public const int FilasPorLote = 500;

    /// <summary>Ver <see cref="FilasPorLote"/>.</summary>
    public const int BytesPorLote = 4 * 1024 * 1024;

    /// <summary>Lo más que pesa un pedido de enlace.</summary>
    public const int BytesDelEnlaceMaximos = 4 * 1024;

    /// <summary>Lo más que mide el nombre de una sucursal en el enlace (sin saltos de línea ni otros caracteres de control).</summary>
    public const int NombreDeSucursalMaximo = 100;

    /// <summary>Lo más de tablas en un lote (el modelo tiene unas 100).</summary>
    public const int TablasMaximas = 200;

    /// <summary>Lo más de columnas de una tabla en un lote (la más ancha tiene unas 70).</summary>
    public const int ColumnasMaximas = 200;

    /// <summary>
    /// Cómo es el nombre de una tabla o una columna en un lote: letras sin acento, números y guion bajo, empezando con letra o guion bajo,
    /// de 1 a 128. Un nombre con comillas, espacios, saltos de línea o SQL no se lee: el lote se rechaza sin buscarlo en el modelo.
    /// </summary>
    public static readonly System.Text.RegularExpressions.Regex Nombre = new(@"^[A-Za-z_][A-Za-z0-9_]{0,127}\z",
        System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>
    /// Cómo es la estructura de un lote: el Id de una migración de EF (14 dígitos de la fecha, guion bajo y su nombre), de a lo más
    /// 150 caracteres.
    /// </summary>
    public static readonly System.Text.RegularExpressions.Regex FormaDeLaEstructura = new(@"^[0-9]{14}_[A-Za-z0-9_]{1,135}\z",
        System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>
    /// Cuántos lotes por minuto acepta el central de una sucursal; con más contesta 429 y <c>Retry-After</c>. La tienda manda uno a la vez
    /// y espera la respuesta: a 500 filas son 60 000 filas por minuto.
    /// </summary>
    public const int LotesPorMinuto = 120;

    /// <summary>Cuántos pedidos de enlace por minuto acepta el central de una misma dirección.</summary>
    public const int EnlacesPorMinuto = 10;

    /// <summary>Las opciones del JSON de los dos lados: nombres en camelCase y los resultados por su nombre.</summary>
    public static JsonSerializerOptions Json { get; } = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
        // Un lote es de máquina a máquina: sin sangría.
        WriteIndented = false,
    };

    /// <summary>El cuerpo de un lote como lo manda la tienda: el JSON comprimido con gzip.</summary>
    public static byte[] Comprimir(LoteDeSubida lote)
    {
        using var salida = new MemoryStream();
        using (var gzip = new GZipStream(salida, CompressionLevel.Fastest, leaveOpen: true))
            JsonSerializer.Serialize(gzip, lote, Json);
        return salida.ToArray();
    }

    /// <summary>
    /// Descomprime un lote con sus límites: si el cuerpo pasa de <see cref="BytesComprimidosMaximos"/> o lo descomprimido de
    /// <see cref="BytesSinComprimirMaximos"/>, <see cref="LoteDemasiadoGrande"/>; si el gzip viene roto o cortado,
    /// <see cref="LoteIlegible"/>. No lee el JSON (<see cref="LeerCabecera"/> y <see cref="LeerLote"/>).
    /// </summary>
    public static async Task<byte[]> DescomprimirAsync(Stream cuerpo, CancellationToken ct = default)
    {
        var comprimido = await LeerHastaAsync(cuerpo, BytesComprimidosMaximos, "comprimido", ct);
        try
        {
            await using var gzip = new GZipStream(new MemoryStream(comprimido, writable: false), CompressionMode.Decompress);
            var json = await LeerHastaAsync(gzip, BytesSinComprimirMaximos, "descomprimido", ct);
            // GZipStream no avisa si el gzip viene cortado: entrega lo que alcanzó. El gzip termina con el largo de lo descomprimido (un
            // solo miembro, como lo arma Comprimir): si no coincide, se cortó en el camino.
            if (comprimido.Length < 18 || BinaryPrimitives.ReadUInt32LittleEndian(comprimido.AsSpan(comprimido.Length - 4)) != (uint)json.Length)
                throw new LoteIlegible("El lote viene cortado: el gzip no termina donde dice.");
            return json;
        }
        catch (InvalidDataException ex)
        {
            throw new LoteIlegible("El lote no es gzip, o viene cortado.", ex);
        }
    }

    /// <summary>
    /// La cabecera del lote (<see cref="CabeceraDelLote"/>), aunque el resto venga en un protocolo que este programa no entiende: con ella
    /// el central anota qué lote espera en cuarentena (sin guardarlo). Si ni la cabecera se lee, <see cref="LoteIlegible"/>; si la estructura
    /// no tiene la forma de un Id de migración, <see cref="LoteInvalido"/>.
    /// </summary>
    public static CabeceraDelLote LeerCabecera(byte[] json)
    {
        CabeceraDelLote? cabecera;
        try
        {
            cabecera = JsonSerializer.Deserialize<CabeceraDelLote>(json, Json);
        }
        catch (JsonException ex)
        {
            throw new LoteIlegible("El lote no es un JSON del contrato.", ex);
        }
        if (cabecera is null || cabecera.Protocolo <= 0 || cabecera.Sucursal == Guid.Empty || cabecera.Epoca == Guid.Empty
            || string.IsNullOrWhiteSpace(cabecera.Estructura))
            throw new LoteIlegible("Al lote le falta su cabecera: protocolo, sucursal, época y estructura.");
        if (!FormaDeLaEstructura.IsMatch(cabecera.Estructura))
            throw new LoteInvalido("La estructura del lote no es el Id de una migración (14 dígitos, guion bajo y su nombre).");
        return cabecera;
    }

    /// <summary>
    /// El lote completo, ya revisada su forma (<see cref="LoteDeSubida.RevisarForma"/>). Solo para <see cref="Protocolo"/>: de uno más
    /// nuevo se lee solo la cabecera (cuarentena). Si el JSON no se lee, <see cref="LoteIlegible"/>; si se lee pero su forma no sirve,
    /// <see cref="LoteInvalido"/>.
    /// </summary>
    public static LoteDeSubida LeerLote(byte[] json)
    {
        LoteDeSubida? lote;
        try
        {
            lote = JsonSerializer.Deserialize<LoteDeSubida>(json, Json);
        }
        catch (JsonException ex)
        {
            throw new LoteIlegible("El lote no es un JSON del contrato.", ex);
        }
        if (lote is null)
            throw new LoteIlegible("El lote viene vacío.");
        lote.RevisarForma();
        return lote;
    }

    private static async Task<byte[]> LeerHastaAsync(Stream origen, int maximo, string que, CancellationToken ct)
    {
        using var destino = new MemoryStream();
        var bufer = new byte[81920];
        int leidos;
        while ((leidos = await origen.ReadAsync(bufer, ct)) > 0)
        {
            if (destino.Length + leidos > maximo)
                throw new LoteDemasiadoGrande($"El lote {que} pasa de {maximo / 1024 / 1024} MB: se manda en lotes más chicos.");
            destino.Write(bufer, 0, leidos);
        }
        return destino.ToArray();
    }
}

/// <summary>
/// Lo que el central lee primero de cada lote, y que no cambia de nombre entre versiones del protocolo: de quién es, de qué época, de qué
/// estructura y qué tramo de cambios trae.
/// </summary>
/// <param name="Protocolo">La versión del protocolo (<see cref="ContratoDeSubida.Protocolo"/>).</param>
/// <param name="Sucursal">La sucursal de la base que sube (la de su identidad, <c>EstaInstalacion</c>): la misma que la de su llave.</param>
/// <param name="Epoca">
/// La época de esa base (<c>EstaInstalacion.Epoca</c>): cambia al restaurar un respaldo. Una época nueva es una réplica nueva.
/// </param>
/// <param name="Estructura">La última migración aplicada en esa base (su Id en <c>__EFMigrationsHistory</c>).</param>
/// <param name="Desde">
/// Hasta dónde le confirmó el central a la tienda (0 la primera vez y al empezar una época): el lote trae los cambios después de este.
/// </param>
/// <param name="Hasta">El número de cambio más alto que trae (<c>PorSubir.Cambio</c>). Igual a <paramref name="Desde"/> si no trae nada.</param>
public record CabeceraDelLote(int Protocolo, Guid Sucursal, Guid Epoca, string Estructura, long Desde, long Hasta);

/// <summary>
/// Un lote: la cabecera y, por tabla, las filas que cambiaron como están ahora, más las que se borraron. Trae todo lo marcado en la
/// bandeja de la tienda con número de cambio después de <see cref="CabeceraDelLote.Desde"/> y hasta <see cref="CabeceraDelLote.Hasta"/>,
/// sin saltarse ninguno: lo que se marcó y ya no existe va en <see cref="Borrados"/>.
/// </summary>
public sealed record LoteDeSubida(
    int Protocolo, Guid Sucursal, Guid Epoca, string Estructura, long Desde, long Hasta,
    // Después de la cabecera, para que se lea primero lo que dice de quién es.
    [property: JsonPropertyOrder(1)] IReadOnlyList<TablaDelLote> Tablas,
    [property: JsonPropertyOrder(2)] IReadOnlyList<BorradoDelLote> Borrados)
    : CabeceraDelLote(Protocolo, Sucursal, Epoca, Estructura, Desde, Hasta)
{
    /// <summary>Cuántas filas y borrados trae (no va en el JSON).</summary>
    [JsonIgnore]
    public int CuantasFilas => (Tablas?.Sum(t => t?.Filas?.Count ?? 0) ?? 0) + (Borrados?.Count ?? 0);

    /// <summary>
    /// Que el lote tenga la forma del contrato, sin saber nada de la base: cabecera completa, el tramo en orden, cada tabla una vez y con
    /// nombre, columnas con nombre y sin repetir, cada fila con un valor por columna, y no más de <see cref="ContratoDeSubida.FilasMaximas"/>.
    /// Lo que depende de la base (qué tablas y columnas hay, cuál es la llave) lo revisa el central. Si algo falla,
    /// <see cref="LoteInvalido"/>.
    /// </summary>
    public void RevisarForma()
    {
        if (Protocolo <= 0 || Sucursal == Guid.Empty || Epoca == Guid.Empty || string.IsNullOrWhiteSpace(Estructura))
            throw new LoteInvalido("Al lote le falta su cabecera: protocolo, sucursal, época y estructura.");
        if (Desde < 0 || Hasta < Desde)
            throw new LoteInvalido($"El tramo del lote no va en orden: de {Desde} a {Hasta}.");
        if (Tablas is null || Borrados is null)
            throw new LoteInvalido("Al lote le faltan sus tablas o sus borrados (van vacíos si no hay).");
        if (CuantasFilas > ContratoDeSubida.FilasMaximas)
            throw new LoteInvalido($"El lote trae {CuantasFilas} filas y borrados: lo más son {ContratoDeSubida.FilasMaximas}.");
        if (CuantasFilas > 0 && Hasta == Desde)
            throw new LoteInvalido("El lote trae filas pero su tramo está vacío (desde y hasta son iguales).");
        if (!ContratoDeSubida.FormaDeLaEstructura.IsMatch(Estructura))
            throw new LoteInvalido("La estructura del lote no es el Id de una migración (14 dígitos, guion bajo y su nombre).");
        if (Tablas.Count > ContratoDeSubida.TablasMaximas)
            throw new LoteInvalido($"El lote trae {Tablas.Count} tablas: lo más son {ContratoDeSubida.TablasMaximas}.");
        // Los nombres, antes de usarlos en un mensaje: solo los que tienen la forma del contrato.
        if (Tablas.Any(t => t?.Tabla is null || !ContratoDeSubida.Nombre.IsMatch(t.Tabla))
            || Tablas.Any(t => t?.Columnas is { } columnas && columnas.Any(c => c is null || !ContratoDeSubida.Nombre.IsMatch(c)))
            || Borrados.Any(b => b?.Tabla is null || !ContratoDeSubida.Nombre.IsMatch(b.Tabla)))
            throw new LoteInvalido("Un nombre de tabla o de columna del lote no tiene la forma del contrato (letras, números y guion bajo, hasta 128).");
        var tablas = new HashSet<string>(StringComparer.Ordinal);
        foreach (var tabla in Tablas)
        {
            if (tabla is null || string.IsNullOrWhiteSpace(tabla.Tabla) || tabla.Columnas is null || tabla.Filas is null)
                throw new LoteInvalido("Una tabla del lote viene sin nombre, sin columnas o sin filas.");
            if (tabla.Columnas.Count > ContratoDeSubida.ColumnasMaximas)
                throw new LoteInvalido($"La tabla «{tabla.Tabla}» trae {tabla.Columnas.Count} columnas: lo más son {ContratoDeSubida.ColumnasMaximas}.");
            if (!tablas.Add(tabla.Tabla))
                throw new LoteInvalido($"La tabla «{tabla.Tabla}» viene dos veces en el lote.");
            if (tabla.Columnas.Count == 0 || tabla.Columnas.Any(string.IsNullOrWhiteSpace))
                throw new LoteInvalido($"Las columnas de «{tabla.Tabla}» vienen vacías o sin nombre.");
            if (tabla.Columnas.Distinct(StringComparer.Ordinal).Count() != tabla.Columnas.Count)
                throw new LoteInvalido($"Una columna de «{tabla.Tabla}» viene dos veces.");
            if (tabla.Filas.Any(f => f is null || f.Count != tabla.Columnas.Count))
                throw new LoteInvalido($"Una fila de «{tabla.Tabla}» no trae un valor por columna.");
        }
        foreach (var borrado in Borrados)
            if (borrado is null || string.IsNullOrWhiteSpace(borrado.Tabla) || borrado.Llave is null || borrado.Llave.Count == 0
                || borrado.Llave.Any(v => v.EsNulo))
                throw new LoteInvalido("Un borrado del lote viene sin tabla o sin su llave completa.");
    }
}

/// <summary>
/// Las filas de una tabla en un lote, como están ahora en la tienda. Cada fila trae su llave completa entre sus columnas. Solo van las
/// columnas que suben (<c>LoQueSubeAlCentral</c>); el central, de todos modos, solo guarda las que su propia lista dice.
/// </summary>
/// <param name="Tabla">El nombre de la tabla en la base («Ventas»): el mismo en la réplica.</param>
/// <param name="Columnas">Los nombres de las columnas, en el orden de los valores de cada fila.</param>
/// <param name="Filas">Cada fila, un valor por columna.</param>
public sealed record TablaDelLote(string Tabla, IReadOnlyList<string> Columnas, IReadOnlyList<IReadOnlyList<ValorDeFila>> Filas);

/// <summary>Una fila que se marcó y ya no existe en la tienda: el central la quita de la réplica.</summary>
/// <param name="Tabla">El nombre de la tabla en la base.</param>
/// <param name="Llave">
/// Los valores de su llave primaria en el orden del modelo: los mismos de <c>PorSubir.Llave</c>, que ya es un arreglo JSON con esa forma.
/// </param>
public sealed record BorradoDelLote(string Tabla, IReadOnlyList<ValorDeFila> Llave);

/// <summary>Lo que el central hizo con un lote.</summary>
public enum ResultadoDelLote
{
    /// <summary>Lo aplicó: ya tiene hasta <see cref="RespuestaDelLote.Hasta"/>. La tienda borra sus marcas hasta ahí. HTTP 200.</summary>
    Aceptado,

    /// <summary>
    /// Ya lo tenía (su <c>Hasta</c> no pasa de donde va el central): no lo volvió a aplicar. <see cref="RespuestaDelLote.Hasta"/> es
    /// dónde va el central, que puede ser más que el <c>Hasta</c> del lote: la tienda borra sus marcas hasta ese número. HTTP 200.
    /// </summary>
    Repetido,

    /// <summary>
    /// Le falta algo antes de este lote (su <c>Desde</c> pasa de donde va el central, o es una época nueva que no empieza en 0): no lo
    /// aplicó ni lo guardó. La tienda vuelve a mandar desde <see cref="RespuestaDelLote.Hasta"/>. HTTP 409.
    /// </summary>
    Hueco,

    /// <summary>
    /// Trae algo que este central todavía no conoce (una estructura que no está entre sus migraciones, un protocolo más nuevo, una tabla
    /// que no existe): no aplicó nada ni guardó el cuerpo; anotó que la sucursal espera a que se actualice. No se pierde: la tienda no borra sus marcas, deja de
    /// mandar y reintenta cada tanto. HTTP 202.
    /// </summary>
    Cuarentena,

    /// <summary>
    /// No se puede aplicar así: no se lee (o no viene con gzip), pasa los límites, su forma no sirve, un valor no es del tipo de su columna
    /// (o es nulo donde no puede), falla una restricción de la base al escribir, es de una época ya apartada, o la tienda es más vieja que
    /// <see cref="ContratoDeSubida.EstructuraMinima"/> y tiene que actualizarse. No aplicó nada ni lo guardó, y <see cref="RespuestaDelLote.Hasta"/>
    /// es siempre 0. La tienda no borra sus marcas, se detiene y lo dice en su estado. HTTP 400, 413 o 422.
    /// </summary>
    Rechazado,
}

/// <summary>
/// Lo que contesta el central a un lote. Las respuestas que no son sobre el lote llevan solo <see cref="ErrorDelCentral"/>: 401 sin llave o
/// con una que no es; 403 si el lote es de otra sucursal; 429 por ir muy rápido (por llave, o por dirección con llaves que no sirven, o con
/// otro lote de esa llave a medias); y 503 si el central no puede ahora: sin espacio en disco, con el tope de réplicas apartadas de la
/// sucursal, una época nueva a menos de 10 minutos de la anterior, o su réplica dañada. La tienda reintenta después las 429 y 503 (con
/// <c>Retry-After</c>), y con 401 o 403 se detiene.
/// </summary>
/// <param name="Hasta">
/// Hasta dónde tiene el central de esa sucursal y época, después de este lote. En un <see cref="ResultadoDelLote.Hueco"/>, desde dónde
/// volver a mandar. En <see cref="ResultadoDelLote.Rechazado"/>, siempre 0.
/// </param>
/// <param name="Motivo">Por qué, en palabras, si no se aceptó.</param>
/// <param name="Codigo">
/// Para la tienda, qué rechazo es, cuando actúa distinto por él: hoy solo <see cref="ContratoDeSubida.CodigoEpocaApartada"/>. Sin él, el
/// rechazo la detiene. Sin código no va en el JSON: las respuestas de siempre no cambian.
/// </param>
public sealed record RespuestaDelLote(
    ResultadoDelLote Resultado,
    long Hasta,
    string? Motivo = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Codigo = null);

/// <summary>Una respuesta del central que no es sobre un lote ni un enlace: solo el motivo, en palabras.</summary>
public sealed record ErrorDelCentral(string Motivo);

/// <summary>
/// Lo que manda la tienda para enlazarse (Configuración, con permiso de dueño, en el paso 5): el código de un solo uso que se generó en
/// el central y quién es.
/// </summary>
/// <param name="Codigo">El código, como lo tecleó quien lo enlaza (sin importar guiones, espacios ni mayúsculas).</param>
/// <param name="Sucursal">La sucursal de esa base (<c>EstaInstalacion.SucursalId</c>).</param>
/// <param name="Nombre">
/// El nombre de la sucursal, para reconocerla en el central: hasta <see cref="ContratoDeSubida.NombreDeSucursalMaximo"/> caracteres, sin
/// caracteres de control.
/// </param>
public sealed record PedidoDeEnlace(int Protocolo, string Codigo, Guid Sucursal, string Nombre);

/// <summary>
/// La llave de la sucursal, que el central da una sola vez y no guarda: solo su huella. La tienda la guarda como su secreto (paso 5) y
/// la manda en cada lote. Errores: 401 si el código no sirve (no existe, ya se usó, venció o se anuló por intentos), 409 si la sucursal
/// ya está enlazada y el código no es para volver a enlazarla, 400 si el pedido no se lee, 429 por ir muy rápido; con
/// <see cref="ErrorDelCentral"/>.
/// </summary>
public sealed record RespuestaDeEnlace(Guid Sucursal, string Llave);

/// <summary>El lote no se puede leer: no es gzip, viene cortado o no es el JSON del contrato. HTTP 400.</summary>
public sealed class LoteIlegible(string mensaje, Exception? causa = null) : Exception(mensaje, causa);

/// <summary>El lote pasa de los límites del contrato. HTTP 413.</summary>
public sealed class LoteDemasiadoGrande(string mensaje) : Exception(mensaje);

/// <summary>El lote se lee pero su forma no sirve. HTTP 422.</summary>
public sealed class LoteInvalido(string mensaje) : Exception(mensaje);
