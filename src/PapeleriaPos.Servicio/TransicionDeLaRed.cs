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

    /// <summary>A los cuántos días de empezar se cierra el HTTP de la red aunque falte alguien (decisión 6).</summary>
    public static readonly TimeSpan Plazo = TimeSpan.FromDays(7);

    /// <summary>Desde cuándo el «!» dice el nombre de cada equipo que todavía habla sin cifrar.</summary>
    public static readonly TimeSpan AvisarDesde = TimeSpan.FromDays(3);

    /// <summary>En qué va la transición.</summary>
    public enum Etapa
    {
        /// <summary>Nunca empezó: al arrancar no había llaves de la forma de antes (una tienda nueva, o las pruebas).</summary>
        SinEmpezar,

        /// <summary>El HTTP de la red sirve para las llaves de la forma de antes, hasta <see cref="Plazo"/> después de empezar.</summary>
        Abierta,

        /// <summary>Cerrada: las llaves de la forma de antes ya no sirven, y al arrancar el 5080 solo escucha en esta misma PC.</summary>
        Cerrada,
    }

    /// <summary>Una huella reemplazada: de qué caja era, cómo se llamaba y cuándo se reemplazó.</summary>
    public sealed record Reemplazada(string Huella, Guid CajaId, string Caja, DateTime CuandoUtc);

    /// <param name="SinTransicion">
    /// Se anotó cerrada al arrancar porque no había a quién esperar (una tienda nueva, o la base vacía de una PC recién instalada antes de
    /// mudarle la de otra): no hubo transición que cerrar.
    /// </param>
    private sealed record Contenido(List<Reemplazada> Reemplazadas, DateTime? InicioUtc = null, DateTime? CerradaUtc = null, bool SinTransicion = false);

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

    /// <summary>En qué va, a esa hora (pasado el plazo cuenta como cerrada aunque todavía no se haya anotado).</summary>
    public Etapa EtapaA(DateTime ahoraUtc)
    {
        lock (_candado)
            return _contenido switch
            {
                { CerradaUtc: not null } => Etapa.Cerrada,
                { InicioUtc: { } inicio } when ahoraUtc - inicio >= Plazo => Etapa.Cerrada,
                { InicioUtc: not null } => Etapa.Abierta,
                _ => Etapa.SinEmpezar,
            };
    }

    /// <summary>Cuándo empezó; null si nunca.</summary>
    public DateTime? InicioUtc
    {
        get
        {
            lock (_candado)
                return _contenido.InicioUtc;
        }
    }

    /// <summary>Cuándo se anotó cerrada; null si no.</summary>
    public DateTime? CerradaUtc
    {
        get
        {
            lock (_candado)
                return _contenido.CerradaUtc;
        }
    }

    /// <summary>Cuándo se cierra sola (con la que está abierta).</summary>
    public DateTime? SeCierraUtc
    {
        get
        {
            lock (_candado)
                return _contenido is { InicioUtc: { } inicio, CerradaUtc: null } ? inicio + Plazo : null;
        }
    }

    /// <summary>Empieza la transición, si no había empezado ni se había cerrado. Dice si empezó ahora.</summary>
    public bool Empezar(DateTime ahoraUtc)
    {
        lock (_candado)
        {
            if (_contenido.InicioUtc is not null || _contenido.CerradaUtc is not null)
                return false;
            _contenido = _contenido with { InicioUtc = ahoraUtc };
            Guardar(_contenido);
            return true;
        }
    }

    /// <summary>
    /// La anota cerrada (el dueño, el plazo, o una PC nueva). Con <paramref name="sinTransicion"/>, porque al arrancar no había a quién
    /// esperar (<see cref="CerradaSinTransicion"/>). Dice si se cerró ahora.
    /// </summary>
    public bool Cerrar(DateTime ahoraUtc, bool sinTransicion = false)
    {
        lock (_candado)
        {
            if (_contenido.CerradaUtc is not null)
                return false;
            _contenido = _contenido with { CerradaUtc = ahoraUtc, SinTransicion = sinTransicion && _contenido.InicioUtc is null };
            Guardar(_contenido);
            return true;
        }
    }

    /// <summary>Se anotó cerrada sin haber habido transición: al arrancar no había llaves de la forma de antes.</summary>
    public bool CerradaSinTransicion
    {
        get
        {
            lock (_candado)
                return _contenido is { CerradaUtc: not null, SinTransicion: true };
        }
    }

    /// <summary>
    /// Una cerrada <see cref="CerradaSinTransicion"/> a la que después llegó una base con llaves de la forma de antes (la mudanza de la base
    /// de otra PC, o un respaldo de antes del cambio): empieza la transición, como si se actualizara aquí. Una cerrada de verdad no se
    /// reabre. Dice si empezó ahora.
    /// </summary>
    public bool Reabrir(DateTime ahoraUtc)
    {
        lock (_candado)
        {
            if (_contenido is not { CerradaUtc: not null, SinTransicion: true })
                return false;
            _contenido = _contenido with { InicioUtc = ahoraUtc, CerradaUtc = null, SinTransicion = false };
            Guardar(_contenido);
            return true;
        }
    }

    /// <summary>
    /// Lo que dice el archivo, sin el servicio (al armar Kestrel, antes de que haya base): si ya se anotó cerrada. Lo que no se lee, no.
    /// Una cerrada <see cref="CerradaSinTransicion"/> con un respaldo por poner (<paramref name="pedidoDeRestauracion"/>, la mudanza) todavía
    /// no: esa base puede traer llaves de antes, y entonces la transición empieza en este mismo arranque.
    /// </summary>
    public static bool YaCerrada(string archivo, string? pedidoDeRestauracion = null)
    {
        try
        {
            return File.Exists(archivo) && JsonSerializer.Deserialize<Contenido>(File.ReadAllText(archivo)) is { CerradaUtc: not null } leido
                && !(leido.SinTransicion && pedidoDeRestauracion is not null && File.Exists(pedidoDeRestauracion));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return false;
        }
    }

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
