using System.Text.Json;
using PapeleriaPos.Datos;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Avisos;

namespace PapeleriaPos.Servicio;

/// <summary>
/// Las veces de un día que un trabajo de fondo tronó y reinició el servicio (<see cref="AvisoDeTrabajoCaido.Archivo"/>, junto a la base).
/// </summary>
/// <param name="Dia">El día de la tienda (hora de México) de estas veces; otro día empieza en cero.</param>
/// <param name="Ultimo">El trabajo de la última vez.</param>
/// <param name="Error">El tipo de error de la última vez (sin su mensaje: el detalle va al registro).</param>
/// <param name="PorTrabajo">Cuántas veces tronó cada uno ese día.</param>
public sealed record CaidasDelDia(DateOnly Dia, int Veces, DateTime UltimaUtc, string Ultimo, string? Error, Dictionary<string, int> PorTrabajo);

/// <summary>
/// Un servicio que se reinicia no se reinicia callado (revisión del #356, C3). Desde A3-03, un trabajo de fondo que truena hace que el servicio
/// salga con 1 y Windows lo vuelva a arrancar; el arranque siguiente se veía como cualquier otro, y solo el registro decía qué tronó. Uno que
/// truena en cada arranque reiniciaría el servicio cada minuto todo el día, con las cajas entrando y saliendo de la conexión, sin que nadie se
/// enterara.
/// <para>
/// Al detenerse por eso, <see cref="TrabajosDeFondoCaidos"/> lo anota (<see cref="Anotar"/>) en una marca junto a la base: qué trabajo, cuándo
/// y cuántas veces hoy. Al arrancar, antes que los demás trabajos, esto la convierte en un aviso en el «!» de las cajas (el puerto de los
/// avisos, <see cref="IAvisos"/>), y cada vez que vuelve a tronar el mismo aviso dice la cuenta nueva: la de hasta el arranque anterior. Desde la tercera vez en el día es urgente. El aviso se quita solo
/// <see cref="Vigencia"/> después de la última vez, y la marca con él.
/// </para>
/// </summary>
/// <param name="carpetaDeLaBase">Donde está la base (y la marca); vacía si la base está en memoria: entonces no hace nada.</param>
public sealed class AvisoDeTrabajoCaido(string? carpetaDeLaBase, IServiceScopeFactory alcances, ILogger<AvisoDeTrabajoCaido> log) : BackgroundService
{
    public const string Archivo = "trabajos-caidos.json";

    /// <summary>La clave del aviso en el módulo del servicio (<see cref="ModulosDeAvisos.Servicio"/>).</summary>
    public const string Clave = "trabajo-caido";

    /// <summary>Cuánto se queda el aviso después de la última vez.</summary>
    public static readonly TimeSpan Vigencia = TimeSpan.FromHours(24);

    /// <summary>Desde cuántas veces en un día el aviso es urgente.</summary>
    public const int VecesUrgente = 3;

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    internal Func<DateTime> AhoraUtc { get; set; } = () => DateTime.UtcNow;

    /// <summary>La marca; vacía si la base está en memoria.</summary>
    public string? Ruta => carpetaDeLaBase is null ? null : Path.Combine(carpetaDeLaBase, Archivo);

    /// <summary>La carpeta de la base de esa cadena; vacía si es una base en memoria.</summary>
    public static string? CarpetaDe(string cadenaConexion)
    {
        var datos = new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder(cadenaConexion);
        return string.IsNullOrWhiteSpace(datos.DataSource) || datos.DataSource == ":memory:" || datos.Mode == Microsoft.Data.Sqlite.SqliteOpenMode.Memory
            ? null
            : Path.GetDirectoryName(Path.GetFullPath(datos.DataSource));
    }

    /// <summary>Lo anota <see cref="TrabajosDeFondoCaidos"/> al detenerse por un trabajo que tronó. Nunca lanza: el servicio se detiene igual.</summary>
    public void Anotar(string trabajo, Exception? error)
    {
        if (Ruta is not { } ruta)
            return;
        try
        {
            var ahora = AhoraUtc();
            var hoy = DateOnly.FromDateTime(HoraMexico.ALocal(ahora));
            var antes = Leer();
            var porTrabajo = antes is not null && antes.Dia == hoy ? new Dictionary<string, int>(antes.PorTrabajo) : [];
            porTrabajo[trabajo] = porTrabajo.GetValueOrDefault(trabajo) + 1;
            var caidas = new CaidasDelDia(hoy, porTrabajo.Values.Sum(), ahora, trabajo, error?.GetType().Name, porTrabajo);
            var temporal = ruta + ".tmp";
            File.WriteAllText(temporal, JsonSerializer.Serialize(caidas, Json));
            File.Move(temporal, ruta, overwrite: true);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            log.LogWarning(ex, "No se pudo anotar que el trabajo de fondo {Trabajo} tronó (marca {Ruta}).", trabajo, ruta);
        }
    }

    /// <summary>Lo anotado; vacío si no hay marca o no se puede leer.</summary>
    public CaidasDelDia? Leer()
    {
        if (Ruta is not { } ruta || !File.Exists(ruta))
            return null;
        try
        {
            return JsonSerializer.Deserialize<CaidasDelDia>(File.ReadAllText(ruta));
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            log.LogWarning(ex, "No se pudo leer la marca de los trabajos de fondo que tronaron ({Ruta}).", ruta);
            return null;
        }
    }

    /// <summary>
    /// Pone (o actualiza) el aviso con lo de la marca; pasada la <see cref="Vigencia"/>, lo quita y borra la marca. Sin marca no toca la base.
    /// Sin sucursal (la tienda nueva) no hay a quién avisar: solo el registro.
    /// </summary>
    internal async Task RevisarAsync(PosDbContext db, CancellationToken ct)
    {
        if (Leer() is not { } caidas)
            return;
        if (await IdentidadDeLaInstalacion.SucursalAsync(db, ct) is not { } sucursal)
        {
            log.LogWarning("El trabajo de fondo {Trabajo} tronó y reinició el servicio ({Veces} veces el {Dia:dd/MM}); la base no dice de qué sucursal es "
                + "y no se puede avisar en las cajas.", caidas.Ultimo, caidas.Veces, caidas.Dia);
            return;
        }
        var avisos = new RegistroAvisos(db);
        var ahora = AhoraUtc();
        if (ahora - caidas.UltimaUtc >= Vigencia)
        {
            if (await avisos.QuitarAsync(sucursal, ModulosDeAvisos.Servicio.Clave, Clave, ct: ct) > 0)
                await db.SaveChangesAsync(ct);
            File.Delete(Ruta!);
            return;
        }
        var hoy = DateOnly.FromDateTime(HoraMexico.ALocal(ahora));
        var cuando = HoraMexico.ALocal(caidas.UltimaUtc);
        var veces = caidas.Dia == hoy ? caidas.Veces : 0;
        var texto = (veces > 0
                ? $"Hoy van {veces} {(veces == 1 ? "vez" : "veces")}, la última a las {cuando:HH:mm}."
                : $"Fue el {cuando:dd/MM} a las {cuando:HH:mm} ({caidas.Veces} {(caidas.Veces == 1 ? "vez" : "veces")} ese día).")
            + (caidas.PorTrabajo.Count > 1 ? " Cuántas veces cada uno: " + string.Join(", ", caidas.PorTrabajo.OrderByDescending(p => p.Value).Select(p => $"«{p.Key}» {p.Value}")) + "." : "")
            + " Mientras se vuelve a arrancar, las cajas venden sin conexión. Si se repite, avisa a quien da soporte: el detalle está en el registro del servicio.";
        await avisos.PonerAsync(new AvisoNuevo(sucursal, ModulosDeAvisos.Servicio.Clave, Clave, veces >= VecesUrgente ? NivelAviso.Urgente : NivelAviso.Atencion,
            $"El servicio se volvió a arrancar: tronó «{caidas.Ultimo}»", texto), ct);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Lo más que espera la primera pasada al arrancar.</summary>
    public static readonly TimeSpan LimiteAlArrancar = TimeSpan.FromSeconds(15);

    private volatile bool _primeraHecha;

    /// <summary>
    /// La primera pasada va aquí, al arrancar, y no en el trabajo de fondo (revisión del #356, R1): Program.cs registra esto justo después de
    /// preparar la base y antes de todos los demás trabajos, así que uno que truena en cuanto arranca (lo que reinicia el servicio en ciclo) ya
    /// no alcanza a cancelarla. Con su propio límite, y sin tronar nunca: no impide que el servicio arranque.
    /// </summary>
    public override async Task StartAsync(CancellationToken cancellationToken)
    {
        if (Leer() is not null)
        {
            using var limite = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            limite.CancelAfter(LimiteAlArrancar);
            try
            {
                await using var alcance = alcances.CreateAsyncScope();
                await RevisarAsync(alcance.ServiceProvider.GetRequiredService<PosDbContext>(), limite.Token);
                _primeraHecha = true;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                log.LogWarning(ex, "No se pudo poner al arrancar el aviso de un trabajo de fondo que tronó: lo intenta otra vez el trabajo de fondo.");
            }
        }
        else
        {
            _primeraHecha = true;
        }
        await base.StartAsync(cancellationToken);
    }

    /// <summary>Después de la pasada al arrancar, cada cuarto de hora; si no se pudo, al minuto. Nunca truena.</summary>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (Ruta is null)
            return;
        var espera = _primeraHecha ? TimeSpan.FromMinutes(15) : TimeSpan.Zero;
        while (true)
        {
            try
            {
                await Task.Delay(espera, stoppingToken);
                await using var alcance = alcances.CreateAsyncScope();
                await RevisarAsync(alcance.ServiceProvider.GetRequiredService<PosDbContext>(), stoppingToken);
                espera = TimeSpan.FromMinutes(15);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                log.LogWarning(ex, "No se pudo poner el aviso de un trabajo de fondo que tronó: se vuelve a intentar en un minuto.");
                espera = TimeSpan.FromMinutes(1);
            }
        }
    }
}
