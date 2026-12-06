using System.Text.Json;

namespace PapeleriaPos.Servicio;

/// <summary>
/// Lo de la transición a TLS que no va en la base (auditoría 2, A6-12; docs/propuestas/sesion-y-tls.md, decisiones 2 y 6), en un archivo
/// junto a <c>pos.llave</c> (<c>pos.transicion</c>), fuera de la base y de sus respaldos, como <c>central.enlace</c>: restaurar un
/// respaldo viejo no lo deshace. Guarda las huellas reemplazadas al estrenar llave cada equipo (si una vuelve a llegar, alguien más tenía
/// esa llave: se avisa en el «!»), y la fecha en que empezó la transición y si ya se cerró (el paso 6).
/// <para>
/// Se lee al arrancar y se guarda entero a cada cambio (primero a un archivo aparte y luego de un jalón). Si no se puede leer, se
/// empieza vacío y se avisa en el registro: lo que se pierde son los avisos de llaves de antes que vuelvan a llegar.
/// </para>
/// </summary>
public sealed class TransicionDeLaRed
{
    /// <summary>Lo más que se recuerda: de sobra para las cajas y los celulares de una tienda.</summary>
    public const int TopeDeReemplazadas = 200;

    /// <summary>
    /// Una llave reemplazada que llega en este rato después de estrenar la nueva no se avisa: es el mismo equipo, con una petición que
    /// ya iba en camino (una conexión vive hasta 2 minutos).
    /// </summary>
    public static readonly TimeSpan Gracia = TimeSpan.FromMinutes(2);

    /// <summary>Una huella reemplazada: de qué caja era, cómo se llamaba y cuándo se reemplazó.</summary>
    public sealed record Reemplazada(string Huella, Guid CajaId, string Caja, DateTime CuandoUtc);

    private sealed record Contenido(List<Reemplazada> Reemplazadas, DateTime? InicioUtc = null, DateTime? CerradaUtc = null);

    private readonly string _archivo;
    private readonly ILogger? _registro;
    private readonly Lock _candado = new();
    private Contenido _contenido;

    public TransicionDeLaRed(string archivo, ILogger? registro = null)
    {
        (_archivo, _registro) = (archivo, registro);
        _contenido = Leer();
    }

    /// <summary>Junto a la base: «pos.db» → «pos.transicion».</summary>
    public static string Archivo(string rutaDeLaBase) => Path.ChangeExtension(Path.GetFullPath(rutaDeLaBase), ".transicion");

    /// <summary>La que tenía esa huella, si ya se reemplazó.</summary>
    public Reemplazada? DeLaHuella(IEnumerable<string> huellas)
    {
        lock (_candado)
            return _contenido.Reemplazadas.LastOrDefault(r => huellas.Contains(r.Huella, StringComparer.Ordinal));
    }

    /// <summary>La última vez que esa caja estrenó llave; null si nunca.</summary>
    public DateTime? EstrenoUtc(Guid cajaId)
    {
        lock (_candado)
            return _contenido.Reemplazadas.LastOrDefault(r => r.CajaId == cajaId)?.CuandoUtc;
    }

    /// <summary>Anota una huella reemplazada y lo guarda.</summary>
    public void Anotar(Reemplazada reemplazada)
    {
        lock (_candado)
        {
            var lista = _contenido.Reemplazadas.Where(r => r.Huella != reemplazada.Huella).Append(reemplazada).TakeLast(TopeDeReemplazadas).ToList();
            _contenido = _contenido with { Reemplazadas = lista };
            Guardar(_contenido);
        }
    }

    private Contenido Leer()
    {
        try
        {
            if (File.Exists(_archivo) && JsonSerializer.Deserialize<Contenido>(File.ReadAllText(_archivo)) is { } leido)
                return leido with { Reemplazadas = leido.Reemplazadas ?? [] };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            _registro?.LogWarning(ex, "No se pudo leer {Archivo}: se empieza sin las llaves reemplazadas.", _archivo);
        }
        return new Contenido([]);
    }

    private void Guardar(Contenido contenido)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_archivo)!);
            var nuevo = _archivo + ".nuevo";
            var opciones = new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write, Share = FileShare.None };
            if (!OperatingSystem.IsWindows())
                opciones.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            using (var flujo = new FileStream(nuevo, opciones))
            {
                JsonSerializer.Serialize(flujo, contenido);
                flujo.Flush(flushToDisk: true);
            }
            File.Move(nuevo, _archivo, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // En memoria sí quedó: los avisos siguen hasta que se reinicie el servicio.
            _registro?.LogWarning(ex, "No se pudo guardar {Archivo}.", _archivo);
        }
    }
}
