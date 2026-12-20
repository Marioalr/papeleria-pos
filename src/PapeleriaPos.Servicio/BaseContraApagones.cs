using System.Diagnostics;
using System.Text;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Datos;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Telegram;
using PapeleriaPos.Servicio.Telegram;

namespace PapeleriaPos.Servicio;

/// <summary>La revisión rápida de la base (<see cref="BaseDeDatos.RevisionRapida"/>). Se cambia en las pruebas para simular una base dañada.</summary>
public interface IRevisionRapida
{
    IReadOnlyList<string> Revisar(string cadenaConexion);
}

public sealed class RevisionRapidaSqlite : IRevisionRapida
{
    public IReadOnlyList<string> Revisar(string cadenaConexion) => BaseDeDatos.RevisionRapida(cadenaConexion);
}

/// <summary>
/// La revisión completa de un respaldo antes de restaurarlo (<see cref="BaseDeDatos.RevisionCompleta"/>, revisión del PR #136). Se
/// cambia en las pruebas para simular un respaldo dañado.
/// </summary>
public interface IRevisionCompleta
{
    IReadOnlyList<string> Revisar(string cadenaConexion);
}

public sealed class RevisionCompletaSqlite : IRevisionCompleta
{
    public IReadOnlyList<string> Revisar(string cadenaConexion) => BaseDeDatos.RevisionCompleta(cadenaConexion);
}

/// <summary>
/// El espacio libre en el disco de una carpeta, para no empezar a restaurar un respaldo que no cabe (revisión del PR #136). Se
/// cambia en las pruebas para simular un disco casi lleno.
/// </summary>
public interface IEspacioEnDisco
{
    /// <summary>Los bytes libres en el disco de <paramref name="carpeta"/>; vacío si Windows no lo dice (una carpeta de la red).</summary>
    long? Libre(string carpeta);
}

public sealed class EspacioEnDisco : IEspacioEnDisco
{
    /// <summary>Con menos de esto libre (una copia de la base, y un respaldo de eleventa) la franja de la caja avisa.</summary>
    public const long PocoDisco = 2L * 1024 * 1024 * 1024;

    /// <summary>
    /// Antes de que falte: cuando se llena, primero fallan los respaldos (y, sin el de eleventa, no se manda nada allá) y después el
    /// cobro. Nada si hay espacio o Windows no lo dice.
    /// </summary>
    public static string? Aviso(long? libre) =>
        libre is { } bytes && bytes < PocoDisco
            ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"Queda poco disco en esta PC ({bytes / (1024d * 1024 * 1024):0.0} GB libres): avisa al dueño antes de que dejen de salir los respaldos.")
            : null;

    public long? Libre(string carpeta)
    {
        try
        {
            return new DriveInfo(Path.GetFullPath(carpeta)).AvailableFreeSpace;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}

/// <summary>
/// Lo pesado del arranque (Program.cs), como un trabajo de fondo registrado antes que los demás: el host primero habla con el sistema
/// (<see cref="IHostLifetime"/>) y después arranca estos, de uno en uno. Así Windows ya dio el servicio por arrancado: no hay plazo de 30 s, y
/// un error es una caída, con su reintento (auditoría, 2026-11-04).
/// </summary>
public sealed class PreparacionAlArrancar(Func<CancellationToken, Task> preparar) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken) => preparar(cancellationToken);

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}

/// <summary>
/// La base contra apagones (entrega 10; en la tienda no hay no-break). Al arrancar, el servicio deja una marca junto a la
/// base y la quita al detenerse bien. Si al arrancar la marca sigue ahí, la vez anterior se apagó de golpe (un apagón,
/// la PC apagada del botón, el proceso cerrado a la fuerza) y, antes de seguir escribiendo, se hace la revisión rápida de
/// SQLite. Si no sale bien, queda en el registro y en el estado del servicio (la caja lo muestra en la franja), se avisa
/// al dueño por Telegram y se dejan de hacer respaldos (<see cref="ServicioRespaldos"/>): así se usa el de antes del
/// apagón antes de seguir encima de una base dañada. La venta no se detiene; lo decide el dueño. La base dañada deja su
/// propia marca, que solo se quita cuando otra revisión sale bien: mientras tanto, cada arranque vuelve a revisar y a
/// avisar, aunque el servicio se haya detenido bien (la tienda apaga las PC cada noche).
/// <para>
/// La revisión rápida se hace en cada arranque, también después de detenerse bien (auditoría 2, A12-09 d): una base que se dañó sin
/// apagón (un sector malo del disco) antes solo la encontraba el respaldo del día. Con una base de un año tarda unas décimas de segundo.
/// </para>
/// </summary>
/// <param name="telegram">Solo si Telegram está activo: para avisar directo cuando la base ni siquiera se puede migrar.</param>
public sealed class RevisionAlArrancar(
    string cadenaConexion, string carpetaRespaldos, IRevisionRapida revisionRapida, ILogger<RevisionAlArrancar> log, ITelegram? telegram = null)
{
    /// <summary>Cómo empieza lo que dice el estado del servicio (y la franja de la caja) mientras la base esté dañada.</summary>
    public const string AvisoBaseDanada = "La base no pasó la revisión después de apagarse de golpe";

    /// <summary>Lo mismo, cuando la base se encontró dañada sin que se hubiera apagado de golpe (A12-09 d).</summary>
    public const string AvisoBaseDanadaAlArrancar = "La base no pasó la revisión al arrancar";

    /// <summary>Lo que lleva la marca de la base dañada cuando se encontró sin apagón: los arranques de después lo siguen diciendo así.</summary>
    private const string SinApagon = "(sin apagón)";

    /// <summary>Lo más que se espera a Telegram cuando la base ni se puede migrar (el servicio no arranca de todos modos).</summary>
    private static readonly TimeSpan EsperaTelegram = TimeSpan.FromSeconds(20);

    /// <summary>El archivo de la base; nada si está en memoria.</summary>
    private readonly string? _base = Archivo(cadenaConexion);

    /// <summary>
    /// La migración del primer arranque después de actualizar, con su respaldo (auditoría 2, A12-02): si la anterior no terminó, al
    /// arrancar se regresa la base de antes de migrar, antes de revisarla.
    /// </summary>
    public MigracionConRespaldo Migracion { get; } = new(cadenaConexion, carpetaRespaldos, log);

    /// <summary>La marca de que el servicio está corriendo (<c>pos.db.en-uso</c>); nada si la base está en memoria.</summary>
    public string? Marca => _base is null ? null : _base + ".en-uso";

    /// <summary>
    /// La marca de la base dañada (<c>pos.db.danada</c>): se deja cuando la revisión no sale bien y solo se quita cuando
    /// otra sale bien (después de restaurar el respaldo). Nada si la base está en memoria.
    /// </summary>
    public string? MarcaDanada => _base is null ? null : _base + ".danada";

    public DateTime ArrancoUtc { get; private set; }

    /// <summary>La vez anterior el servicio no se detuvo bien: quedó la marca.</summary>
    public bool SeApagoDeGolpe { get; private set; }

    /// <summary>Al arrancar seguía la marca de la base dañada: un arranque anterior ya la encontró así.</summary>
    public bool SeguiaDanada { get; private set; }

    /// <summary>Lo que dijo la revisión rápida (en cada arranque); nada si la base está en memoria.</summary>
    public IReadOnlyList<string>? Revision { get; private set; }

    /// <summary>La base está dañada y no fue por un apagón: la revisión la encontró así en un arranque normal (A12-09 d).</summary>
    public bool DanadaSinApagon { get; private set; }

    /// <summary>«de antes del apagón» o, si se dañó sin apagón, «más reciente»: el respaldo que hay que restaurar.</summary>
    private string CualRespaldo => DanadaSinApagon ? "más reciente" : "de antes del apagón";

    /// <summary>
    /// El respaldo más reciente al revisar: el de antes del apagón, porque mientras la base esté dañada no se hacen otros.
    /// Nada si no hizo falta revisar o si no hay ninguno.
    /// </summary>
    public string? Respaldo { get; private set; }

    /// <summary>
    /// No pasó la revisión, o no se pudo hacer con una base que ya estaba marcada. Si solo no se pudo leer (disco lleno, otro programa con
    /// la base), puede estar sana: pedir restaurar haría perder sin necesidad lo vendido desde el respaldo (auditoría, 2026-11-04).
    /// </summary>
    public bool BaseDanada => Revision is { } r && !BaseDeDatos.EstaSana(r) && (SeguiaDanada || !BaseDeDatos.NoSePudoRevisar(r));

    /// <summary>
    /// Para el estado del servicio: la base está dañada. Nada si no: los scripts de actualizar y restaurar lo leen como base dañada, así que
    /// lo que solo no se pudo revisar va aparte (<see cref="AvisoSinRevisar"/>).
    /// </summary>
    public string? Aviso => !BaseDanada
        ? null
        : Respaldo is { } respaldo
            ? $"{(DanadaSinApagon ? AvisoBaseDanadaAlArrancar : AvisoBaseDanada)}: avisa al dueño, hay que restaurar el respaldo {CualRespaldo} ({Path.GetFileName(respaldo)}) en Configuración › Respaldos."
            : $"{(DanadaSinApagon ? AvisoBaseDanadaAlArrancar : AvisoBaseDanada)} y no hay respaldo: avisa al dueño.";

    /// <summary>
    /// No se pudo leer la base al revisarla, y puede estar sana (disco lleno, otro programa con ella). La franja lo dice, en el campo de los
    /// respaldos: con el de arriba, <c>actualizar.ps1</c> regresaba la actualización como si la base estuviera dañada (revisión, 2026-11-06).
    /// </summary>
    public string? AvisoSinRevisar => !BaseDanada && Revision is { } revision && BaseDeDatos.NoSePudoRevisar(revision)
        ? $"No se pudo revisar la base {(SeApagoDeGolpe ? "después de apagarse de golpe" : "al arrancar")}: avisa al dueño, hay que mirar si el disco está lleno o si "
            + "otro programa la tiene abierta."
        : null;

    private static string? Archivo(string cadenaConexion)
    {
        var datos = new SqliteConnectionStringBuilder(cadenaConexion);
        return datos.Mode == SqliteOpenMode.Memory || datos.DataSource is "" or ":memory:" ? null : Path.GetFullPath(datos.DataSource);
    }

    /// <summary>
    /// Al arrancar, antes de migrar: si una migración anterior no terminó, regresa la base de antes de migrar
    /// (<see cref="MigracionConRespaldo.AlArrancar"/>; si no se puede, el servicio no arranca). Después revisa la base: en cada arranque
    /// (A12-09 d), y lo dice distinto si quedó la marca (se apagó de golpe) o la de la base dañada. Al final deja la marca de este
    /// arranque, escrita en el disco de una vez (si se va la luz un segundo después, ya está).
    /// </summary>
    public void Revisar()
    {
        ArrancoUtc = DateTime.UtcNow;
        if (Marca is not { } marca || MarcaDanada is not { } marcaDanada)
            return;
        try
        {
            Migracion.AlArrancar();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SqliteException)
        {
            log.LogCritical(ex, "No se pudo revisar o regresar la migración que quedó a medias: el servicio no arranca, para no abrir una base a medio "
                + "migrar. Windows lo vuelve a intentar en unos segundos, y sigue donde se quedó.");
            throw;
        }
        SeApagoDeGolpe = File.Exists(marca);
        SeguiaDanada = File.Exists(marcaDanada);
        if (SeApagoDeGolpe)
            log.LogWarning("El servicio no se detuvo bien la vez anterior ({Anterior}): se revisa la base antes de seguir.", Leer(marca));
        else if (SeguiaDanada)
            log.LogWarning("La base no había pasado la revisión ({Anterior}): se vuelve a revisar.", Leer(marcaDanada));
        // Una base que todavía no existe (la primera vez) no se revisa: abrirla aquí la haría, vacía, antes de tiempo.
        if (File.Exists(_base))
        {
            Respaldo = UltimoRespaldo();
            var reloj = Stopwatch.StartNew();
            Revision = revisionRapida.Revisar(cadenaConexion);
            DanadaSinApagon = BaseDanada && (SeguiaDanada ? Leer(marcaDanada).Contains(SinApagon, StringComparison.Ordinal) : !SeApagoDeGolpe);
            if (BaseDanada)
            {
                log.LogError("La base no pasó la revisión rápida (PRAGMA quick_check, {Ms} ms). Hay que restaurar el respaldo {Cual} ({Respaldo}); "
                    + "mientras tanto no se hacen respaldos. Encontró: {Revision}", reloj.ElapsedMilliseconds, CualRespaldo, NombreRespaldo(),
                    string.Join(" | ", Revision));
                // La primera vez; si ya estaba, se queda como está (con la fecha y los avisos que lleva).
                if (!SeguiaDanada)
                    Escribir(marcaDanada, $"no pasó la revisión el {ArrancoUtc:O}{(DanadaSinApagon ? " " + SinApagon : "")}: {Revision.FirstOrDefault()}",
                        "si el servicio se detiene, al volver a arrancar no se sabrá que la base sigue dañada");
            }
            else if (BaseDeDatos.NoSePudoRevisar(Revision))
            {
                log.LogError("No se pudo revisar la base ({Ms} ms): no se marca como dañada ni hace falta restaurar. Mira si el disco está lleno o si otro programa la tiene abierta. {Revision}",
                    reloj.ElapsedMilliseconds, Revision[0]);
            }
            else
            {
                log.LogInformation("La base pasó la revisión rápida en {Ms} ms.", reloj.ElapsedMilliseconds);
                if (SeguiaDanada && Quitar(marcaDanada))
                    log.LogInformation("La base ya pasó la revisión (se restauró el respaldo): se quitó la marca de la base dañada.");
            }
        }
        Escribir(marca, $"arrancó {ArrancoUtc:O}, proceso {Environment.ProcessId}", "después de un apagón no se sabrá que hay que revisar la base");
    }

    /// <summary>
    /// Se detuvo bien (al apagar Windows también): todo lo guardado ya está en el disco, se quita la marca. La de la base
    /// dañada se queda: el siguiente arranque vuelve a revisar.
    /// </summary>
    public void Detenido()
    {
        if (Marca is { } marca)
            Quitar(marca);
    }

    /// <summary>
    /// Después de <see cref="Revisar"/>: migra la base (si se cortó a media migración, antes quita el candado que quedó
    /// puesto) y, si salió dañada, deja el aviso para el dueño en la cola de Telegram, uno al día mientras siga así (si ni
    /// eso se puede guardar, queda en el registro); al final lee de vuelta los ajustes de la conexión
    /// (<c>synchronous=FULL</c>). Si está tan dañada que ni se puede migrar, el servicio no arranca: lo dice el registro
    /// (el de eventos de Windows), se avisa directo por Telegram si se alcanzan a leer los chats, y las cajas venden sin
    /// conexión hasta que se restaure el respaldo.
    /// </summary>
    public async Task PrepararAsync(PosDbContext db, CancellationToken ct = default)
    {
        if (SeApagoDeGolpe)
        {
            try
            {
                if (BaseDeDatos.QuitarCandadoDeMigraciones(cadenaConexion))
                    log.LogWarning("Se quitó el candado de las migraciones que dejó el arranque anterior a medias: si no, esta esperaría para siempre.");
            }
            catch (SqliteException ex)
            {
                log.LogWarning(ex, "No se pudo revisar el candado de las migraciones.");
            }
        }
        try
        {
            if (await BaseDeDatos.PrepararAsync(db, ct, Migracion) is { } sinIdentidad)
                log.LogWarning("{Aviso}", sinIdentidad);
        }
        catch (MigracionDetenidaException)
        {
            // Ya quedó en el registro, con qué hacer. Con la base dañada (su respaldo no pasa la revisión), además el aviso de siempre.
            if (BaseDanada)
                await AvisarSinColaAsync(db, ct);
            throw;
        }
        catch (BaseDeOtraVersionException ex)
        {
            log.LogCritical("{Mensaje}", ConUnaVersionMasNueva(ex.Desconocidas));
            throw;
        }
        catch (SqliteException ex) when (BaseDanada)
        {
            // Si ya migraba, también cuenta para la migración (al volver a arrancar se regresa su respaldo).
            Migracion.Fallo(ex);
            log.LogCritical(ex, "La base está tan dañada que el servicio no puede arrancar. Hay que restaurar el respaldo {Cual} ({Respaldo}).",
                CualRespaldo, NombreRespaldo());
            await AvisarSinColaAsync(db, ct);
            throw;
        }
        catch (Exception ex) when (Migracion.Ahora is not null && ex is not OperationCanceledException)
        {
            // Empezó a migrar (la base ya lleva la ficha) y falló: puede quedar a medias. Al volver a arrancar (Windows lo hace solo) se regresa
            // su respaldo. Un error pasajero (la base ocupada) no cuenta como falla; el disco lleno, ni como intento.
            var cuenta = Migracion.Fallo(ex);
            var enCurso = Migracion.Ahora!;
            switch (cuenta)
            {
                case MigracionConRespaldo.Cuenta.Falla:
                    log.LogCritical(ex, "La migración de la base a la versión {Version} falló (falla {Falla} de {Fallas}) y el servicio no arranca. Al volver a "
                        + "arrancar se regresa la base de antes de migrar ({Respaldo}) y se intenta otra vez.", enCurso.Version, enCurso.Fallas,
                        MigracionConRespaldo.FallasPorVersion, enCurso.Respaldo ?? "era nueva");
                    break;
                case MigracionConRespaldo.Cuenta.DiscoLleno:
                    log.LogCritical(ex, "La migración de la base a la versión {Version} se detuvo porque el disco está lleno, y el servicio no arranca. Libera "
                        + "espacio en el disco: Windows lo vuelve a intentar solo cada minuto, sin límite (esto no gasta intentos), y antes regresa la base "
                        + "de antes de migrar ({Respaldo}).", enCurso.Version, enCurso.Respaldo ?? "era nueva");
                    break;
                default:
                    log.LogCritical(ex, "La migración de la base a la versión {Version} se detuvo por un error pasajero (no cuenta como falla; van {Intento} de "
                        + "{Techo} intentos) y el servicio no arranca. Al volver a arrancar se regresa la base de antes de migrar ({Respaldo}) y se intenta "
                        + "otra vez.", enCurso.Version, enCurso.Intentos, MigracionConRespaldo.IntentosPorVersion, enCurso.Respaldo ?? "era nueva");
                    break;
            }
            throw;
        }
        catch (Exception ex) when (ex is SqliteException or DbUpdateException { InnerException: SqliteException })
        {
            // Sin marca de apagón: lo normal es el disco lleno (migrar y abrir escriben; reponer la fila de la instalación guarda con EF Core,
            // que lo envuelve en DbUpdateException; si otro proceso la puso a la vez, eso ya no llega aquí: revisión del PR #268). No se pide restaurar: la base puede estar sana.
            log.LogCritical(ex, "No se pudo preparar la base y el servicio no arranca; Windows lo vuelve a intentar. Si el disco está lleno, libera espacio y arranca solo: "
                + "no hace falta restaurar.");
            throw;
        }
        if (BaseDanada)
        {
            try
            {
                var chats = AlertasTelegram.Chats(db);
                if (chats.Count == 0)
                    log.LogWarning("No hay ningún chat de Telegram vinculado: el aviso de la base dañada solo queda aquí y en la caja.");
                else if (AlertasTelegram.Agregar(db, chats, TipoAlerta.BaseDanada, TextoAlerta(arranca: true), $"base-danada:{Hoy}"))
                    await db.SaveChangesAsync(ct);
            }
            catch (Exception ex) when (ex is SqliteException or DbUpdateException or InvalidOperationException)
            {
                log.LogError(ex, "No se pudo dejar el aviso de la base dañada en la cola de Telegram.");
            }
        }
        if (await BaseDeDatos.RevisarAjustesAsync(db, ct) is { } problema)
            log.LogError("La base no quedó con los ajustes contra apagones: {Problema}", problema);
    }

    /// <summary>
    /// Si el servicio se detuvo de plano al arrancar (la migración se rindió, la base es de otra versión o está tan dañada que ni abre),
    /// lo que las cajas muestran en su franja (<see cref="EstadoServicioDto.AvisoBase"/>). Vacío si solo fue un error pasajero que Windows
    /// reintenta solo.
    /// </summary>
    public string? MotivoDeNoArrancar(Exception error) => error switch
    {
        MigracionDetenidaException det => det.Message,
        BaseDeOtraVersionException nueva => ConUnaVersionMasNueva(nueva.Desconocidas),
        SqliteException when BaseDanada => Aviso ?? $"La base está tan dañada que el servicio no puede arrancar ({NombreRespaldo()}): avisa al dueño.",
        _ => null,
    };

    /// <summary>
    /// La base la migró una versión más nueva (auditoría 2, A12-05): qué hacer. Regresar con <c>actualizar.ps1</c> siempre pone la base de
    /// antes; esto es para un programa viejo puesto a mano sobre una base nueva. Dice cuál respaldo de la carpeta conoce esta versión (el
    /// más reciente; casi siempre el de antes de migrar a la nueva) para ponerlo con <c>restaurar.ps1</c>.
    /// </summary>
    private string ConUnaVersionMasNueva(IReadOnlyList<string> desconocidas)
    {
        var texto = new StringBuilder($"La base la migró una versión más nueva del programa: tiene ")
            .Append(desconocidas.Count == 1 ? "un cambio" : $"{desconocidas.Count} cambios")
            .Append($" que la versión {MigracionConRespaldo.VersionDelPrograma} no conoce ({string.Join(", ", desconocidas)}). El servicio no arranca con ella: ")
            .Append("una columna que esta versión no llena haría fallar los cobros. Para seguir, vuelve a instalar la versión nueva. ");
        texto.Append(RespaldoQueConoce() is { } respaldo
            ? $"Si de verdad hay que usar esta versión, pon la base de antes con restaurar.ps1 (en esta PC, como administrador): el respaldo {respaldo.Archivo} "
                + $"({respaldo.FechaLocal:dd/MM/yyyy HH:mm}) es el más reciente que esta versión conoce; lo de después de él se pierde."
            : $"En {carpetaRespaldos} no hay un respaldo que esta versión conozca.");
        return texto.ToString();
    }

    /// <summary>El respaldo más reciente de la carpeta sin migraciones que esta versión no conozca; nada si no hay (o no se pudo leer).</summary>
    private PapeleriaPos.Nucleo.Contratos.RespaldoGuardadoDto? RespaldoQueConoce()
    {
        try
        {
            foreach (var respaldo in Respaldos.Listar(carpetaRespaldos).Take(30))
            {
                try
                {
                    var ruta = Path.Combine(carpetaRespaldos, respaldo.Archivo);
                    if (BaseDeDatos.MigracionesDesconocidas(new SqliteConnectionStringBuilder { DataSource = ruta, Pooling = false }.ToString()).Count == 0)
                        return respaldo;
                }
                catch (SqliteException ex)
                {
                    log.LogDebug(ex, "No se pudo leer el respaldo {Respaldo}.", respaldo.Archivo);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.LogWarning(ex, "No se pudo buscar en {Carpeta} un respaldo que esta versión conozca.", carpetaRespaldos);
        }
        return null;
    }

    /// <summary>La fecha de este arranque en la tienda: el aviso por Telegram sale una vez al día mientras la base siga dañada.</summary>
    private string Hoy => $"{HoraMexico.ALocal(ArrancoUtc):yyyy-MM-dd}";

    /// <summary>
    /// Si la base ni se puede migrar, la cola de Telegram no sirve: vive en esa base y el servicio no va a arrancar. Se manda
    /// directo a los chats que se alcancen a leer, una vez al día (queda anotado en la marca de la base dañada): Windows
    /// vuelve a arrancar el servicio cada minuto y, recién vuelta la luz, puede no haber internet todavía; entonces se
    /// intenta en el siguiente arranque.
    /// </summary>
    private async Task AvisarSinColaAsync(PosDbContext db, CancellationToken ct)
    {
        if (telegram is not { Configurado: true } || MarcaDanada is not { } marcaDanada)
            return;
        var avisado = $"avisado por Telegram el {Hoy}";
        if (Leer(marcaDanada).Contains(avisado, StringComparison.Ordinal))
            return;
        List<long> chats;
        try
        {
            chats = AlertasTelegram.Chats(db);
        }
        catch (Exception ex) when (ex is SqliteException or InvalidOperationException)
        {
            log.LogWarning(ex, "Tampoco se pudieron leer los chats de Telegram de la base: el aviso solo queda aquí.");
            return;
        }
        if (chats.Count == 0)
        {
            log.LogWarning("No hay ningún chat de Telegram vinculado: el aviso de la base dañada solo queda aquí.");
            return;
        }
        using var limite = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limite.CancelAfter(EsperaTelegram);
        var texto = TextoAlerta(arranca: false);
        var enviados = 0;
        foreach (var chat in chats)
        {
            try
            {
                await telegram.EnviarAsync(chat, texto, null, limite.Token);
                enviados++;
            }
            catch (Exception ex) when (ex is TelegramException or OperationCanceledException)
            {
                log.LogWarning(ex, "No se pudo avisar por Telegram al chat {Chat} (¿todavía sin internet?): se intenta en el siguiente arranque.", chat);
            }
        }
        if (enviados > 0)
        {
            try
            {
                File.AppendAllText(marcaDanada, Environment.NewLine + avisado);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                log.LogWarning(ex, "No se pudo anotar el aviso en {Marca}: en el siguiente arranque se vuelve a mandar.", marcaDanada);
            }
        }
    }

    /// <param name="arranca">El servicio sigue (con la base dañada) o no puede arrancar.</param>
    internal string TextoAlerta(bool arranca = true)
    {
        var texto = new StringBuilder(AlertasTelegram.Titulo(TipoAlerta.BaseDanada)).AppendLine();
        texto.AppendLine(SeguiaDanada && !SeApagoDeGolpe
            ? "La base sigue sin pasar la revisión rápida al arrancar el servicio (todavía no se restaura el respaldo). Encontró:"
            : SeApagoDeGolpe
                ? "El servicio se apagó de golpe (un apagón o un cierre forzado) y, al volver a arrancar, la revisión rápida de la base encontró:"
                : "Al arrancar el servicio, la revisión rápida de la base encontró (sin que se hubiera apagado de golpe: puede ser el disco):");
        foreach (var renglon in Revision!.Take(3))
            texto.AppendLine($"«{renglon}»");
        if (!arranca)
            texto.AppendLine("Está tan dañada que el servicio no puede arrancar: las cajas venden sin conexión hasta que se restaure.");
        texto.AppendLine(Respaldo is { } respaldo
            ? $"Hay que restaurar el respaldo {CualRespaldo}: {Path.GetFileName(respaldo)} ({HoraMexico.ALocal(File.GetLastWriteTimeUtc(respaldo)):dd/MM/yyyy HH:mm}), en {carpetaRespaldos}."
                + (arranca ? " Mientras tanto no se hacen respaldos nuevos (saldrían dañados): cada hora, una copia de rescate con lo que se venda." : "")
            : $"Hay que restaurar un respaldo, pero no hay ninguno en {carpetaRespaldos}.");
        // Las dos formas (2026-10-23): la pantalla, con el servicio en marcha, y restaurar.ps1 si ni arranca. Las dos apartan la
        // base dañada con su -wal y su -shm (SQLite aplicaría ese -wal encima del respaldo); el servicio la borra pasados los días de historia
        // de los respaldos (auditoría 2, A12-09 b).
        var nombre = Path.GetFileName(_base);
        texto.Append(arranca
            ? "Para restaurarlo: en una caja, Configuración › Respaldos › «Restaurar un respaldo»; la caja principal se reinicia sola. "
            : "Para restaurarlo: en la caja principal, como administrador, restaurar.ps1 (en C:\\Program Files\\PapeleriaPos\\Servicio). ");
        texto.Append($"La base dañada ({nombre}, con su -wal y su -shm) se aparta en una carpeta, por si hay que rescatar algo (PapeleriaPos.Servicio.exe "
            + $"{RescateDeLaBase.Verbo}); se borra sola pasados los días de historia de los respaldos. "
            + "Al arrancar se revisa otra vez y, si ya está bien, se quita el aviso.");
        return texto.ToString();
    }

    private string? UltimoRespaldo()
    {
        try
        {
            return Respaldos.Ultima(carpetaRespaldos);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.LogWarning(ex, "No se pudo buscar el último respaldo en {Carpeta}.", carpetaRespaldos);
            return null;
        }
    }

    private string NombreRespaldo() => Respaldo ?? $"no hay ninguno en {carpetaRespaldos}";

    /// <summary>Escribe la marca en el disco de una vez; si no se puede, lo dice el registro con <paramref name="siNo"/>.</summary>
    private void Escribir(string ruta, string contenido, string siNo)
    {
        try
        {
            using var archivo = new FileStream(ruta, FileMode.Create, FileAccess.Write, FileShare.Read);
            archivo.Write(Encoding.UTF8.GetBytes(contenido));
            archivo.Flush(flushToDisk: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.LogWarning(ex, "No se pudo dejar la marca {Marca}: {SiNo}.", ruta, siNo);
        }
    }

    private bool Quitar(string ruta)
    {
        try
        {
            File.Delete(ruta);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.LogWarning(ex, "No se pudo quitar la marca {Marca}: al arrancar se revisará la base sin hacer falta.", ruta);
            return false;
        }
    }

    private static string Leer(string marca)
    {
        try
        {
            return File.ReadAllText(marca);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return marca;
        }
    }
}
