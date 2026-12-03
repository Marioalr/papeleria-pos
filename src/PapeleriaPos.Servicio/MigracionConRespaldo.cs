using System.Reflection;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Datos;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Contratos;

namespace PapeleriaPos.Servicio;

/// <summary>
/// La migración del primer arranque después de actualizar, con su respaldo (auditoría 2, A12-02). Algunas migraciones corren fuera de una
/// transacción (las que reconstruyen una tabla): si una se corta a la mitad, la base ya no se podía volver a migrar y nada lo arreglaba
/// solo.
/// <list type="number">
/// <item>Antes de migrar (<see cref="AntesAsync"/>): un respaldo de la base tal como está (<c>pos-AAAA-MM-DD-antes-de-migrar-HHmmss.db</c>,
/// en la carpeta de respaldos, donde lo ven <c>restaurar.ps1</c> y la pantalla; nunca pisa uno que ya está), la marca <c>pos.db.migrando</c>
/// junto a la base y su ficha dentro de la base (<see cref="BaseDeDatos.PonerFichaAsync"/>). Una base nueva, sin ninguna migración, no lleva
/// respaldo: no tiene nada.</item>
/// <item>Al terminar bien (<see cref="TerminadaAsync"/>): se quitan la ficha y la marca.</item>
/// <item>Si se cortó o falló (<see cref="AlArrancar"/>, al siguiente arranque, antes de revisar la base): se regresa el respaldo (la base a
/// medias se aparta en <c>migracion-cortada</c>, una sola copia que se reemplaza) y se vuelve a migrar. No depende del texto del error.</item>
/// <item>Un corte (un apagón, Windows que cierra el proceso) o un error pasajero (la base ocupada, el disco lleno, un archivo que el
/// antivirus tenía abierto) no cuenta como falla: volver a empezar del mismo respaldo siempre es seguro. Solo las fallas de la migración
/// misma (<see cref="Fallo"/>): con <see cref="FallasPorVersion"/> de la misma versión, o <see cref="IntentosPorVersion"/> intentos
/// (también los cortados y los de errores pasajeros), ya no se intenta más. El servicio no arranca, la base se queda como antes de migrar
/// (la que usa la versión de antes) y el registro dice cómo regresar. Con el disco lleno no se gasta el intento: se reintenta hasta que haya
/// espacio, como antes de esta corrección (regresar a la versión de antes tampoco serviría sin espacio).</item>
/// </list>
/// <para>
/// La marca de fuera solo vale si la base lleva su ficha: una base que alguien puso después (el paso 8 de <c>actualizar.ps1</c>,
/// <c>restaurar.ps1</c>, una restauración pedida en la pantalla, a mano) no la lleva, y la marca se quita sola sin tocar nada. Así nunca se
/// regresa un respaldo encima de lo que se vendió después. Si la base no se puede leer, no se sabe: el servicio no arranca. Los respaldos
/// que hace el servicio no llevan la ficha (se hacen antes de ponerla); la base que se queda al rendirse sí la lleva, y un respaldo que
/// alguien haga de ella también.
/// </para>
/// <para>
/// El contrato con <c>actualizar.ps1</c> (1C y 1D de la corrección de la auditoría 2): un corte durante <c>actualizar.ps1</c>, antes del
/// primer arranque, lo resuelve su respaldo (la base todavía no se migró); un corte durante la migración del primer arranque, este. Regresar
/// al programa de antes siempre va con la base de antes.
/// </para>
/// <para>
/// Límites conocidos (ninguno se alcanza con el paso 8 normal de <c>actualizar.ps1</c>): una segunda actualización encima de una base a
/// medio migrar respalda esa base con su ficha, y si después se regresa con ese respaldo, la marca ya no coincide y la versión de antes abre
/// la base a medias; y un programa viejo puesto con <c>-Forzar</c> sobre una base con la ficha viva (sin «Restaurada») vende en ella, y la
/// siguiente versión regresa encima el respaldo de antes de migrar.
/// </para>
/// <para>
/// El techo de intentos se reinicia (revisión del #326, segunda vuelta) cuando la marca se quita por no ser de esta base: si el proceso se
/// muere justo entre escribir la marca y poner la ficha en una migración que empieza con un respaldo nuevo. Ahí la base está como antes de
/// migrar y no se hace otra copia por eso (se prueba antes que se pueden escribir la marca y la base, con un tope de
/// <see cref="RespaldosPorDia"/> al día). Con la base ya regresada, la ficha es la misma de la marca y no se reinicia.
/// </para>
/// </summary>
public sealed class MigracionConRespaldo(string cadenaConexion, string carpetaRespaldos, ILogger log) : IAlMigrar
{
    /// <summary>Las fallas de la migración misma (no los cortes ni los errores pasajeros) con una misma versión antes de dejar de intentarlo.</summary>
    public const int FallasPorVersion = 2;

    /// <summary>
    /// Los intentos con una misma versión, también los cortados y los de errores pasajeros: un techo alto, para que algo que tumba al proceso
    /// cada vez no se quede regresando el respaldo para siempre. Con los reinicios del servicio (5 s, 5 s y luego 60 s), unos 18 minutos.
    /// No cuentan los que pararon con el disco lleno (<see cref="EsDiscoLleno"/>).
    /// </summary>
    public const int IntentosPorVersion = 20;

    /// <summary>
    /// Lo más de respaldos de antes de migrar en un día (revisión del #326, segunda vuelta). Antes de cada uno se prueba que se pueden escribir
    /// la marca y la base; si aun así la migración no llega a empezar una y otra vez, no se hace una copia completa en cada reinicio.
    /// </summary>
    public const int RespaldosPorDia = 3;

    /// <summary>Con menos espacio libre que esto en el disco de la base, un error de E/S de SQLite se toma como el disco lleno.</summary>
    private const long PocoEspacio = 64L * 1024 * 1024;

    /// <summary>La carpeta junto a la base donde se aparta la base a medias al regresar el respaldo (una sola: la siguiente la reemplaza).</summary>
    public const string CarpetaCortada = "migracion-cortada";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    /// <summary>La versión de este programa, como la dice <c>/api/estado</c>.</summary>
    public static readonly string VersionDelPrograma =
        typeof(MigracionConRespaldo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "0";

    /// <summary>La versión que migra; las pruebas la cambian para simular otra.</summary>
    internal string Version { get; set; } = VersionDelPrograma;

    /// <summary>La hora; las pruebas la fijan.</summary>
    internal Func<DateTime> RelojUtc { get; set; } = () => DateTime.UtcNow;

    /// <summary>
    /// Las pruebas cortan aquí cada paso de <see cref="Regresar"/> («copiada», «con-ficha», «apartada…», «puesta») y de <see cref="AntesAsync"/>
    /// («respaldada», «marcada»), como un apagón.
    /// </summary>
    internal Action<string>? AlPaso { get; set; }

    /// <summary>Lo libre en el disco de esa carpeta (nada si no se sabe); las pruebas lo cambian.</summary>
    internal Func<string, long?> EspacioLibre { get; set; } = carpeta =>
    {
        try
        {
            return new DriveInfo(Path.GetPathRoot(Path.GetFullPath(carpeta))!).AvailableFreeSpace;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
        {
            return null;
        }
    };

    /// <summary>
    /// La carpeta de los respaldos, ya completa (revisión del #326, segunda vuelta): con <c>Respaldos:Carpeta</c> relativa («respaldos»,
    /// «E:respaldos», «\respaldos»), la marca llevaba una ruta que el siguiente arranque rechazaba, y se abría la base a medio migrar.
    /// </summary>
    private readonly string _carpetaRespaldos = Path.GetFullPath(carpetaRespaldos);

    /// <summary>Ya se anotó cómo terminó la migración de este arranque (<see cref="Fallo"/>): una sola vez.</summary>
    private bool _anotada;

    /// <summary>El archivo de la base; nada si está en memoria (entonces no hay nada que respaldar ni regresar).</summary>
    private readonly string? _base = Archivo(cadenaConexion);

    /// <summary>La marca de la migración en curso (<c>pos.db.migrando</c>); nada si la base está en memoria.</summary>
    public string? Marca => _base is null ? null : MarcaDe(_base);

    /// <summary>La marca de la migración en curso de esa base.</summary>
    public static string MarcaDe(string base_) => base_ + ".migrando";

    /// <summary>La copia del respaldo mientras se pone (<c>pos.db.regresando</c>).</summary>
    private string? Regresando => _base is null ? null : _base + ".regresando";

    /// <summary>Lo que dice la marca. <see cref="Ficha"/> es la que lleva la base mientras migra.</summary>
    /// <param name="Respaldo">La ruta completa del respaldo de antes de migrar; nada si la base era nueva.</param>
    /// <param name="Intentos">
    /// Los intentos con esta versión que cuentan para <see cref="IntentosPorVersion"/>: también los cortados y los de errores pasajeros; no
    /// los que pararon con el disco lleno.
    /// </param>
    /// <param name="Restaurada">Ya se regresó el respaldo: la base es la de antes de migrar (con la ficha).</param>
    /// <param name="Fallas">Las veces que la migración misma falló con esta versión (<see cref="Fallo"/>).</param>
    /// <param name="DiscoLleno">Las veces que paró con el disco lleno: no cuentan en <paramref name="Intentos"/>; solo para el registro.</param>
    public sealed record EnCurso(int Ficha, string? Respaldo, string Version, int Intentos, bool Restaurada, DateTime DesdeUtc, int Pendientes,
        int Fallas = 0, int DiscoLleno = 0);

    /// <summary>Cómo cuenta un error de la migración (<see cref="Fallo"/>).</summary>
    public enum Cuenta
    {
        /// <summary>Una falla de la migración misma: con <see cref="FallasPorVersion"/>, ya no se intenta más.</summary>
        Falla,

        /// <summary>Un error pasajero: no es falla, pero el intento cuenta para <see cref="IntentosPorVersion"/>.</summary>
        Pasajero,

        /// <summary>El disco lleno: no es falla ni gasta el intento; se reintenta hasta que haya espacio.</summary>
        DiscoLleno,
    }

    /// <summary>La de una migración que no terminó (de esta base), al arrancar; nada si no había.</summary>
    public EnCurso? Anterior { get; private set; }

    /// <summary>La de este arranque, mientras migra (ya con la ficha en la base); nada antes y después de terminar bien.</summary>
    public EnCurso? Ahora { get; private set; }

    /// <summary>Al arrancar se regresó el respaldo de antes de migrar (o la base nueva): la base es ese respaldo.</summary>
    public bool SeRegreso { get; private set; }

    private static string? Archivo(string cadenaConexion)
    {
        var datos = new SqliteConnectionStringBuilder(cadenaConexion);
        return datos.Mode == SqliteOpenMode.Memory || datos.DataSource is "" or ":memory:" ? null : Path.GetFullPath(datos.DataSource);
    }

    private string CarpetaDeLaBase => Path.GetDirectoryName(_base!) ?? ".";

    /// <summary>
    /// Si esa base está a la mitad de regresar su respaldo de antes de migrar (la marca es buena y todavía no dice «Restaurada»): entonces
    /// puede faltar un momento, y <see cref="AlArrancar"/> la pone. La restauración de respaldos no la da por perdida (revisión del #326).
    /// </summary>
    public static bool TerminaDeRegresar(string base_)
    {
        try
        {
            return File.Exists(MarcaDe(base_)) && Leer(MarcaDe(base_)) is { Restaurada: false };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            return false;
        }
    }

    /// <summary>La marca, si es una que dejó este programa; si no se entiende o no tiene lo que debe, <see cref="JsonException"/>.</summary>
    private static EnCurso Leer(string marca)
    {
        var enCurso = JsonSerializer.Deserialize<EnCurso>(File.ReadAllText(marca), Json) ?? throw new JsonException("La marca está vacía.");
        if (NoSirve(enCurso) is { } porque)
            throw new JsonException($"La marca no tiene lo que deja este programa: {porque}.");
        return enCurso;
    }

    /// <summary>
    /// Por qué una marca no es de las que deja este programa (nada si sirve). La misma regla al leerla y al escribirla (revisión del #326,
    /// segunda vuelta): nunca se escribe una que el siguiente arranque apartaría. «{}» se leería como ficha 0, la de cualquier base: se
    /// regresaría un respaldo (o una base vacía) encima de la de producción.
    /// </summary>
    internal static string? NoSirve(EnCurso enCurso) =>
        enCurso.Ficha <= 0 ? "sin ficha"
        : string.IsNullOrWhiteSpace(enCurso.Version) ? "sin versión"
        : enCurso.Intentos < 0 || enCurso.Fallas < 0 || enCurso.DiscoLleno < 0 ? "con cuentas negativas"
        : enCurso.Respaldo is { } respaldo && !Path.IsPathFullyQualified(respaldo) ? $"el respaldo no es una ruta completa ({respaldo})"
        : null;

    /// <summary>
    /// Al arrancar, antes de revisar la base y de abrirla: si quedó una migración sin terminar de esta base, regresa su respaldo. Una marca
    /// que ya no es de esta base se quita. Si no se sabe (la base no se puede leer), si no se puede regresar (no está el respaldo, un
    /// archivo ocupado) o si la marca dice que la base era nueva y la base tiene datos, <see cref="MigracionDetenidaException"/> o el error,
    /// y el servicio no arranca: nunca abre una base a medio migrar ni pisa una base con datos.
    /// </summary>
    public void AlArrancar()
    {
        if (Marca is not { } marca)
            return;
        if (!File.Exists(marca))
        {
            BorrarRegresando();
            return;
        }
        EnCurso enCurso;
        try
        {
            enCurso = Leer(marca);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            // Se escribe aparte y se renombra: nunca queda a medias. Una que no se entiende no la dejó este programa: no se regresa nada.
            var apartada = $"{marca}.no-se-entendio-{HoraMexico.ALocal(RelojUtc()):yyyy-MM-dd_HH.mm.ss}";
            log.LogError(ex, "La marca de una migración {Marca} no se entiende: no se regresa ningún respaldo y se aparta en {Apartada}.", marca, apartada);
            File.Move(marca, apartada, overwrite: true);
            return;
        }
        var base_ = _base!;
        if (File.Exists(base_))
        {
            long ficha;
            try
            {
                using var conexion = new SqliteConnection(CadenaSinPool(base_));
                conexion.Open();
                ficha = BaseDeDatos.FichaAsync(conexion).GetAwaiter().GetResult();
            }
            catch (SqliteException ex)
            {
                // No se sabe si es la base de la marca: ni se regresa el respaldo encima, ni se abre una base que puede estar a medio migrar.
                throw Detenida($"Quedó la marca de una migración ({marca}), pero la base no se pudo leer para saber si es la suya ({ex.Message}): el "
                    + "servicio no arranca, para no abrir una base a medio migrar. Windows lo vuelve a intentar en unos segundos (si el antivirus la "
                    + "tenía abierta, para entonces ya la soltó). Si sigue así: " + QueSirve(enCurso.Respaldo), ex);
            }
            if (ficha != enCurso.Ficha)
            {
                log.LogInformation("La marca de una migración de antes ({Marca}, versión {Version}) ya no es de esta base (alguien puso otra después): se quita sin tocar nada.",
                    marca, enCurso.Version);
                try
                {
                    File.Delete(marca);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    log.LogWarning(ex, "No se pudo quitar la marca {Marca}: como no es de esta base, no hace nada; se vuelve a intentar al arrancar.", marca);
                }
                BorrarRegresando();
                return;
            }
            if (enCurso.Respaldo is null && !enCurso.Restaurada && TieneDatos(base_) is { } tabla)
                throw Detenida($"La marca de una migración ({marca}) dice que la base era nueva, pero la base tiene datos (en {tabla}): el servicio no "
                    + "arranca, para no cambiarla por una vacía. Avisa a quien le da soporte a la caja.");
        }
        else if (enCurso.Restaurada)
        {
            // El respaldo ya se había puesto y alguien quitó la base: no se arranca con una vacía.
            throw Detenida($"No está la base ({base_}) y quedó la marca de una migración ({marca}): el servicio no arranca, para no empezar con una "
                + "base vacía. Si estabas actualizando, vuelve a correr el instalador de esta versión (o actualizar.ps1, como administrador); si no, "
                + "pon un respaldo con restaurar.ps1.");
        }
        Anterior = enCurso;
        if (!enCurso.Restaurada)
            Regresar(enCurso);
    }

    /// <summary>
    /// Qué sirve con la base a medio migrar y sin poder regresarla aquí (revisión del #326, segunda vuelta). Con la nota de
    /// <c>actualizar.ps1</c> (la actualización a medias), volver a correrlo regresa la versión de antes con la base de antes de actualizar: así
    /// lo atiende el #323 mientras la versión nueva no contesta. Sin la nota, volver a poner el programa de antes no basta (la base que está es
    /// la de a medio migrar): hace falta un respaldo, con <c>restaurar.ps1</c>.
    /// </summary>
    private static string QueSirve(string? respaldo) =>
        "si estabas actualizando, vuelve a correr el instalador de esta versión (o actualizar.ps1, como administrador): con la actualización a "
        + "medias, regresa la versión de antes con la base de antes de actualizar. Si dice que ya está instalada (o no estabas actualizando), volver "
        + "a poner la versión de antes no basta, porque la base que está es la de a medio migrar: pon un respaldo con restaurar.ps1 (en esta PC, "
        + "como administrador), "
        + (respaldo is null
            ? "el más reciente de antes de esta actualización."
            : $"el de antes de migrar ({Path.GetFileName(respaldo)}) o, si no sirve, el más reciente de antes de esta actualización.");

    /// <summary>
    /// Pone el respaldo de antes de migrar (o una base nueva) en lugar de la base a medias, con la ficha (sigue siendo la base de esa
    /// migración). Se puede repetir después de un corte en cualquier paso: mientras la marca no diga «Restaurada», se vuelve a empezar.
    /// </summary>
    private void Regresar(EnCurso enCurso)
    {
        var base_ = _base!;
        var regresando = Regresando!;
        log.LogWarning("La migración a la versión {Version} no terminó (intento {Intento}, {Fallas} fallas; empezó el {Desde:O}): se regresa la base de antes "
            + "de migrar ({Respaldo}) y se vuelve a intentar.", enCurso.Version, enCurso.Intentos, enCurso.Fallas, enCurso.DesdeUtc, enCurso.Respaldo ?? "era nueva");
        // La revisión de al arrancar pudo dejar una conexión guardada en el pool: en Windows no deja mover la base.
        SqliteConnection.ClearAllPools();
        BorrarRegresando();
        try
        {
            CopiarParaRegresar(enCurso, regresando);
        }
        catch (Exception ex) when (EsDiscoLlenoAqui(ex))
        {
            // El atasco más común (revisión del #326, segunda vuelta): sin espacio para la copia, el registro decía «No se pudo revisar o
            // regresar…» y nada del disco.
            BorrarRegresando();
            var hacenFalta = enCurso.Respaldo is { } conRespaldo && File.Exists(conRespaldo) ? $" (hacen falta unos {RespaldoDto.TamanoDe(new FileInfo(conRespaldo).Length)} libres)" : "";
            throw Detenida($"No hay espacio en el disco {Path.GetPathRoot(base_)} para regresar la base de antes de migrar{hacenFalta}: el servicio no "
                + "arranca con la base a medio migrar. Libera espacio en ese disco: Windows vuelve a intentar solo, si su recuperación del servicio "
                + "está puesta (cada minuto, como la deja instalar-servicio.ps1).", ex);
        }
        AlPaso?.Invoke("con-ficha");
        // La base a medias (con su -wal, su -shm y su diario) se aparta: no tiene nada que no esté en el respaldo (no se atendió a nadie con
        // ella), pero no se borra. Una sola copia: la de la vez anterior se reemplaza (solo al empezar, con la base todavía en su lugar).
        var aparte = Path.Combine(CarpetaDeLaBase, CarpetaCortada);
        if (File.Exists(base_) && Directory.Exists(aparte))
            Directory.Delete(aparte, recursive: true);
        Directory.CreateDirectory(aparte);
        // Primero la base y después lo suyo, como al restaurar: cortado en medio, falta la base (y el siguiente arranque sigue aquí). Al revés,
        // quedaría una base cuya ficha solo estaba en su -wal: la marca se daría por vieja y se abriría sin lo del -wal.
        foreach (var final in new[] { "", "-wal", "-shm", "-journal" })
        {
            if (File.Exists(base_ + final))
            {
                Mover(base_ + final, Path.Combine(aparte, Path.GetFileName(base_) + final), reemplazar: true);
                AlPaso?.Invoke("apartada" + final);
            }
        }
        Mover(regresando, base_, reemplazar: false);
        AlPaso?.Invoke("puesta");
        Escribir(enCurso with { Restaurada = true });
        Anterior = enCurso with { Restaurada = true };
        SeRegreso = true;
        log.LogWarning("Se regresó la base de antes de migrar ({Respaldo}); la base a medias quedó en {Aparte}. Ahora se migra otra vez.",
            enCurso.Respaldo ?? "una base nueva", aparte);
    }

    /// <summary>
    /// La copia del respaldo de antes de migrar (o una base vacía, si la base era nueva) en <paramref name="regresando"/>, con la ficha: así, si
    /// se corta después, la marca sigue siendo de esta base. Todavía no toca la base a medias.
    /// </summary>
    private void CopiarParaRegresar(EnCurso enCurso, string regresando)
    {
        if (enCurso.Respaldo is { } respaldo)
        {
            if (!File.Exists(respaldo))
                throw Detenida($"La migración a la versión {enCurso.Version} no terminó y ya no está su respaldo de antes de migrar ({respaldo}): el servicio no "
                    + "arranca con la base a medias. Para seguir: " + QueSirve(null));
            using (var origen = new FileStream(respaldo, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var destino = new FileStream(regresando, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                origen.CopyTo(destino);
                destino.Flush(flushToDisk: true);
            }
        }
        AlPaso?.Invoke("copiada");
        using (var conexion = new SqliteConnection(CadenaSinPool(regresando)))
        {
            conexion.Open();
            BaseDeDatos.Ajustar(conexion);
            BaseDeDatos.PonerFichaAsync(conexion, enCurso.Ficha).GetAwaiter().GetResult();
        }
        if (File.Exists(regresando + "-wal"))
            throw new IOException($"La copia del respaldo {regresando} se quedó con su -wal: se vuelve a intentar al arrancar.");
    }

    /// <summary>
    /// Antes de migrar: si esta versión ya falló <see cref="FallasPorVersion"/> veces con esta base (o llegó a <see cref="IntentosPorVersion"/>
    /// intentos), no se intenta más (<see cref="MigracionDetenidaException"/>). Si no, el respaldo, la marca y la ficha. Si no sale el
    /// respaldo, no se migra.
    /// </summary>
    public async Task AntesAsync(PosDbContext db, IReadOnlyList<string> aplicadas, IReadOnlyList<string> pendientes)
    {
        if (_base is null)
            return;
        // La de antes solo vale mientras la base lleve su ficha: entre el arranque y aquí se pudo poner otra (una restauración pedida).
        if (Anterior is { } previa && await LeerAsync(db, BaseDeDatos.FichaAsync) != previa.Ficha)
        {
            log.LogInformation("La marca de la migración a la versión {Version} ya no es de la base de ahora (se puso otra al arrancar): se empieza de cero.",
                previa.Version);
            Anterior = null;
            SeRegreso = false;
        }
        var deEsta = Anterior is { } anterior && anterior.Version == Version ? anterior : null;
        if (deEsta is not null && (deEsta.Fallas >= FallasPorVersion || deEsta.Intentos >= IntentosPorVersion))
            throw Detenida(Rendida(deEsta));
        // Recién regresado, la base es ese respaldo: se sigue con él y con su ficha, sin otra copia (un corte tras otro no llena el disco).
        // Si no, un respaldo nuevo de la base de ahora; antes se le quita la ficha de la vez anterior, que el respaldo nunca lleva.
        var mismo = SeRegreso && Anterior is { } puesta && (puesta.Respaldo is null ? aplicadas.Count == 0 : File.Exists(puesta.Respaldo));
        string? respaldo;
        if (mismo)
            respaldo = Anterior!.Respaldo;
        else
        {
            // Antes de la copia completa, que se puedan escribir la marca y la base (revisión del #326, segunda vuelta): si no, la migración no
            // llegaría a empezar, la marca se quitaría al siguiente arranque, y se haría otra copia completa en cada reinicio (cada minuto).
            // Quitarle a la base la ficha de la vez anterior, que el respaldo nunca lleva, es también la prueba de que se puede escribir.
            ProbarLaMarca();
            await ConLaConexionAsync(db, conexion => BaseDeDatos.PonerFichaAsync(conexion, 0));
            respaldo = aplicadas.Count == 0 ? null : Respaldar();
            AlPaso?.Invoke("respaldada");
        }
        var enCurso = new EnCurso(mismo ? Anterior!.Ficha : Random.Shared.Next(1, int.MaxValue), respaldo, Version, (deEsta?.Intentos ?? 0) + 1, false,
            RelojUtc(), pendientes.Count, deEsta?.Fallas ?? 0, deEsta?.DiscoLleno ?? 0);
        // Primero la marca y luego la ficha: cortado en medio, la marca no es de esta base y se quita sola.
        Escribir(enCurso);
        try
        {
            AlPaso?.Invoke("marcada");
            await ConLaConexionAsync(db, conexion => BaseDeDatos.PonerFichaAsync(conexion, enCurso.Ficha));
        }
        catch (Exception ex) when (EsDiscoLlenoAqui(ex))
        {
            // Sin espacio ni para la ficha: no se empezó a migrar, y el intento se devuelve (revisión del #326, segunda vuelta).
            try
            {
                Escribir(enCurso with { Intentos = enCurso.Intentos - 1, DiscoLleno = enCurso.DiscoLleno + 1 });
            }
            catch (Exception escribir) when (escribir is IOException or UnauthorizedAccessException)
            {
                log.LogWarning(escribir, "Tampoco se pudo anotar en {Marca} que el disco está lleno.", Marca);
            }
            throw Detenida($"No se pudo empezar a migrar la base a la versión {Version}: el disco {Path.GetPathRoot(_base)} está lleno. Libera espacio en "
                + "ese disco: Windows vuelve a intentar solo, si su recuperación del servicio está puesta (esto no gasta intentos).", ex);
        }
        // Hasta aquí no hay nada que regresar: si falló antes, la base está como estaba.
        Ahora = enCurso;
        _anotada = false;
        log.LogInformation("Se migra la base a la versión {Version} ({Pendientes} migraciones, intento {Intento} de {Techo}, {Fallas} fallas, {DiscoLleno} veces con el "
            + "disco lleno). Respaldo de antes: {Respaldo}.", Version, pendientes.Count, enCurso.Intentos, IntentosPorVersion, enCurso.Fallas, enCurso.DiscoLleno,
            respaldo ?? "ninguno (la base es nueva)");
    }

    /// <summary>
    /// La migración de este arranque falló (no se cortó). Una falla de la migración misma queda en la marca. Con el disco lleno, el intento
    /// se devuelve: no cuenta para <see cref="IntentosPorVersion"/>. Un error pasajero no cambia la marca (el intento ya contó al empezar).
    /// Devuelve cómo contó. Al volver a arrancar se regresa el respaldo, cuente como cuente.
    /// </summary>
    public Cuenta Fallo(Exception ex)
    {
        var cuenta = EsDiscoLlenoAqui(ex) ? Cuenta.DiscoLleno : EsPasajero(ex) ? Cuenta.Pasajero : Cuenta.Falla;
        // Una sola vez por arranque, y nunca bajo cero (revisión del #326, segunda vuelta): una segunda llamada escribiría intentos en -1, que
        // el siguiente arranque no entiende, y abriría la base a medio migrar.
        if (Ahora is not { } enCurso || cuenta == Cuenta.Pasajero || _anotada)
            return cuenta;
        _anotada = true;
        var anotada = cuenta == Cuenta.Falla
            ? enCurso with { Fallas = enCurso.Fallas + 1 }
            : enCurso with { Intentos = Math.Max(0, enCurso.Intentos - 1), DiscoLleno = enCurso.DiscoLleno + 1 };
        try
        {
            Escribir(anotada);
        }
        catch (Exception escribir) when (escribir is IOException or UnauthorizedAccessException)
        {
            // Con el disco lleno puede no caber ni la marca: entonces el intento sí cuenta (y con el techo, se rinde en un lugar seguro).
            log.LogWarning(escribir, "No se pudo anotar en {Marca} cómo terminó la migración: cuenta como un error pasajero, y al arrancar se vuelve a intentar.", Marca);
            return Cuenta.Pasajero;
        }
        Ahora = anotada;
        return cuenta;
    }

    /// <summary>
    /// El disco lleno (SQLITE_FULL, o el error de Windows; como <c>ReceptorDeLotes</c>): se arregla liberando espacio, y regresar a la versión
    /// de antes no serviría sin él. Por eso no gasta intentos: se reintenta hasta que haya espacio, como antes de esta corrección.
    /// </summary>
    public static bool EsDiscoLleno(Exception ex) => ex switch
    {
        SqliteException sqlite => sqlite.SqliteErrorCode == 13,
        // ENOSPC (Linux), ERROR_DISK_FULL y ERROR_HANDLE_DISK_FULL.
        IOException io => (io.HResult & 0xFFFF) is 28 or 112 or 39,
        DbUpdateException { InnerException: { } adentro } => EsDiscoLleno(adentro),
        _ => false,
    };

    /// <summary>
    /// <see cref="EsDiscoLleno"/>, y además un error de E/S de SQLite (SQLITE_IOERR) con el disco de la base casi lleno (revisión del #326,
    /// segunda vuelta): algunos caminos del disco lleno salen así, y contaban para el techo como un error pasajero cualquiera.
    /// </summary>
    private bool EsDiscoLlenoAqui(Exception ex) =>
        EsDiscoLleno(ex)
        || (ex is SqliteException { SqliteErrorCode: 10 } or DbUpdateException { InnerException: SqliteException { SqliteErrorCode: 10 } }
            && _base is not null && EspacioLibre(CarpetaDeLaBase) is { } libre && libre < PocoEspacio);

    /// <summary>
    /// Lo que se arregla solo o esperando (la base ocupada, el disco lleno, un archivo abierto por el antivirus, un error de E/S): no cuenta
    /// como falla de la migración.
    /// </summary>
    public static bool EsPasajero(Exception ex) => ex switch
    {
        IOException or UnauthorizedAccessException or TimeoutException => true,
        // SQLITE_BUSY, LOCKED, NOMEM, IOERR, FULL, CANTOPEN y PROTOCOL.
        SqliteException sqlite => sqlite.SqliteErrorCode is 5 or 6 or 7 or 10 or 13 or 14 or 15,
        DbUpdateException { InnerException: { } adentro } => EsPasajero(adentro),
        _ => false,
    };

    /// <summary>
    /// Ya migrada, o sin nada que migrar con la marca de esta base todavía puesta (otra versión, que no tenía nada que migrar, arrancó con la
    /// base regresada): primero la ficha y luego la marca (cortado en medio, la marca ya no es de esta base y se quita sola).
    /// </summary>
    public async Task TerminadaAsync(PosDbContext db)
    {
        if (_base is null || (Ahora ?? Anterior) is not { } enCurso)
            return;
        await ConLaConexionAsync(db, conexion => BaseDeDatos.PonerFichaAsync(conexion, 0));
        try
        {
            File.Delete(Marca!);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.LogWarning(ex, "No se pudo quitar la marca de la migración {Marca}: la base ya no lleva su ficha, y al arrancar se quita sola.", Marca);
        }
        Ahora = null;
        Anterior = null;
        if (enCurso.Intentos > 1)
            log.LogInformation("La base quedó migrada a la versión {Version} en el intento {Intento}.", enCurso.Version, enCurso.Intentos);
    }

    /// <summary>
    /// Lo que dice el registro (el de eventos de Windows) cuando esta versión ya no lo intenta: la base quedó como antes de migrar, y cómo
    /// regresar (con la nota de <c>actualizar.ps1</c>, volver a correr el instalador regresa solo a la versión de antes y su base). No manda
    /// a restaurar nada a mano: eso lo hace el instalador.
    /// </summary>
    private static string Rendida(EnCurso enCurso) =>
        (enCurso.Fallas >= FallasPorVersion
            ? $"La versión {enCurso.Version} no pudo migrar la base: falló {enCurso.Fallas} veces"
            : $"La versión {enCurso.Version} no alcanzó a migrar la base en {enCurso.Intentos} intentos (se cortaron o tuvieron errores pasajeros)")
        + $" (el último empezó el {HoraMexico.ALocal(enCurso.DesdeUtc):dd/MM/yyyy HH:mm}): el servicio no arranca y no lo vuelve a intentar. La base "
        + "quedó como estaba antes de migrar"
        + (enCurso.Respaldo is { } respaldo ? $" (el respaldo {Path.GetFileName(respaldo)})" : "")
        + ", la que usa la versión de antes. Para seguir vendiendo: vuelve a correr el instalador de esta versión (o actualizar.ps1, como administrador): "
        + "con la actualización a medias, regresa solo a la versión de antes con su base. Si el instalador dice que ya está instalada (se borró la nota "
        + "de la actualización), avisa a quien le da soporte a la caja: la base ya es la de la versión de antes, y solo falta volver a poner esa versión.";

    /// <summary>
    /// El respaldo de antes de migrar, en la carpeta de respaldos; si ahí no se puede (otra carpeta configurada que no está), en
    /// <c>respaldos</c> junto a la base. Va al segundo, y nunca pisa uno que ya está (con -2, -3…). Sin respaldo no se migra
    /// (<see cref="MigracionDetenidaException"/>).
    /// </summary>
    private string Respaldar()
    {
        var ahora = HoraMexico.ALocal(RelojUtc());
        var carpetas = new[] { _carpetaRespaldos, Path.Combine(CarpetaDeLaBase, "respaldos") }.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        // Un tope por día (revisión del #326, segunda vuelta): si aun con las pruebas de arriba la migración no llega a empezar una y otra vez,
        // no se llena el disco con una copia completa en cada reinicio.
        var deHoy = carpetas.Where(Directory.Exists).SelectMany(carpeta => Directory.EnumerateFiles(carpeta, $"pos-{ahora:yyyy-MM-dd}-*.db"))
            .Count(archivo => Respaldos.TipoDe(Path.GetFileName(archivo)) == TipoRespaldo.AntesDeMigrar);
        if (deHoy >= RespaldosPorDia)
            throw Detenida($"Hoy ya se hicieron {deHoy} respaldos de antes de migrar y la migración no llegó a empezar: el servicio no arranca, para no "
                + "llenar el disco con otra copia completa en cada reinicio. La base no se tocó. Lo normal es que otro programa tenga la base (pos.db) "
                + "abierta: ciérralo y reinicia la PC; mañana lo vuelve a intentar solo. Para vender hoy con la versión de antes: vuelve a correr el "
                + "instalador de esta versión (o actualizar.ps1, como administrador): con la actualización a medias, regresa la versión de antes con su base.");
        Exception? fallo = null;
        foreach (var carpeta in carpetas)
        {
            try
            {
                // Completa, como la valida el siguiente arranque (revisión del #326, segunda vuelta).
                var ruta = Path.GetFullPath(Respaldos.Hacer(cadenaConexion, carpeta, ahora, EtiquetaLibre(carpeta, ahora)));
                if (fallo is not null)
                    log.LogWarning(fallo, "El respaldo de antes de migrar no se pudo hacer en {Carpeta}: quedó en {Ruta}.", _carpetaRespaldos, ruta);
                return ruta;
            }
            catch (CopiaDanadaException ex)
            {
                throw Detenida($"La base no pasó la revisión al respaldarla antes de migrar ({ex.Message}): no se migra una base dañada. Pon un respaldo "
                    + "con restaurar.ps1 (en esta PC, como administrador).", ex);
            }
            catch (Exception ex) when (ex is IOException or SqliteException or UnauthorizedAccessException)
            {
                fallo ??= ex;
            }
        }
        throw Detenida($"No se pudo hacer el respaldo de antes de migrar ({fallo!.Message}): sin él no se migra la base. Si el disco está lleno, libera "
            + "espacio; el servicio lo vuelve a intentar solo.", fallo);
    }

    /// <summary>La etiqueta del respaldo de antes de migrar que todavía no está en esa carpeta: al segundo y, si ya hay uno igual, con -2, -3…</summary>
    private static string EtiquetaLibre(string carpeta, DateTime ahora)
    {
        var etiqueta = $"{Respaldos.AntesDeMigrar}-{ahora:HHmmss}";
        for (var numero = 2; File.Exists(Respaldos.Ruta(carpeta, ahora, etiqueta)); numero++)
            etiqueta = $"{Respaldos.AntesDeMigrar}-{ahora:HHmmss}-{numero}";
        return etiqueta;
    }

    /// <summary>
    /// La primera tabla con datos de la tienda, o nada si la base solo tiene lo que dejan las migraciones (su historia y las filas que
    /// siembran, como los exhibidores de fábrica): una base nueva a medio migrar. Lo que dejan se cuenta en una base nueva en memoria.
    /// </summary>
    private static string? TieneDatos(string base_)
    {
        Dictionary<string, long> deFabrica;
        using (var enMemoria = new SqliteConnection("Data Source=:memory:"))
        {
            enMemoria.Open();
            using (var nueva = new PosDbContext(new DbContextOptionsBuilder<PosDbContext>().UseSqlite(enMemoria).Options))
                nueva.Database.Migrate();
            deFabrica = Filas(enMemoria);
        }
        using var conexion = new SqliteConnection(CadenaSinPool(base_));
        conexion.Open();
        return Filas(conexion).FirstOrDefault(tabla => tabla.Value > deFabrica.GetValueOrDefault(tabla.Key)).Key;
    }

    /// <summary>Cuántas filas tiene cada tabla (sin las de SQLite ni la historia de las migraciones).</summary>
    private static Dictionary<string, long> Filas(SqliteConnection conexion)
    {
        var tablas = new List<string>();
        using (var lista = conexion.CreateCommand())
        {
            // Sin las de SQLite, la historia de las migraciones ni las tablas de paso de EF Core (ef_temp_…): un corte a media reconstrucción de
            // una tabla con datos de fábrica las deja con renglones, y no son de la tienda (revisión del #326, segunda vuelta).
            lista.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%' AND name NOT LIKE '__EFMigrations%' "
                + "AND name NOT LIKE 'ef\\_temp\\_%' ESCAPE '\\' ORDER BY name";
            using var lector = lista.ExecuteReader();
            while (lector.Read())
                tablas.Add(lector.GetString(0));
        }
        var filas = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var tabla in tablas)
        {
            using var cuenta = conexion.CreateCommand();
            cuenta.CommandText = $"SELECT COUNT(*) FROM \"{tabla.Replace("\"", "\"\"")}\"";
            filas[tabla] = Convert.ToInt64(cuenta.ExecuteScalar());
        }
        return filas;
    }

    private static async Task<T> LeerAsync<T>(PosDbContext db, Func<System.Data.Common.DbConnection, Task<T>> hacer)
    {
        await db.Database.OpenConnectionAsync(CancellationToken.None);
        try
        {
            return await hacer(db.Database.GetDbConnection());
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }

    private static Task ConLaConexionAsync(PosDbContext db, Func<System.Data.Common.DbConnection, Task> hacer) =>
        LeerAsync(db, async conexion =>
        {
            await hacer(conexion);
            return true;
        });

    /// <summary>
    /// Se escribe aparte, en el disco de una vez, y se renombra: la marca nunca queda a medias. Nunca se escribe una que el siguiente arranque
    /// apartaría por no entenderla (<see cref="NoSirve"/>): esa abriría la base a medio migrar.
    /// </summary>
    private void Escribir(EnCurso enCurso)
    {
        if (NoSirve(enCurso) is { } porque)
            throw Detenida($"No se escribe la marca de la migración: el siguiente arranque no la entendería ({porque}). El servicio no arranca y la base "
                + "no se tocó; avisa a quien le da soporte a la caja.");
        var marca = Marca!;
        var temporal = marca + ".tmp";
        using (var archivo = new FileStream(temporal, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(archivo, enCurso, Json);
            archivo.Flush(flushToDisk: true);
        }
        File.Move(temporal, marca, overwrite: true);
    }

    /// <summary>Que se pueda escribir junto a la marca, antes de la copia completa: si no, se vería hasta después, y se haría otra en cada reinicio.</summary>
    private void ProbarLaMarca()
    {
        var prueba = Marca! + ".tmp";
        try
        {
            using (new FileStream(prueba, FileMode.Create, FileAccess.Write, FileShare.None))
            {
            }
            File.Delete(prueba);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw Detenida($"No se puede escribir junto a la base ({prueba}): sin la marca de la migración no se migra, y no se hizo el respaldo de antes "
                + $"de migrar. El servicio no arranca y la base no se tocó. Si el disco {Path.GetPathRoot(_base)} está lleno, libera espacio; si no, "
                + "revisa los permisos de esa carpeta. Windows vuelve a intentar solo.", ex);
        }
    }

    private void BorrarRegresando()
    {
        foreach (var final in new[] { "", "-wal", "-shm", "-journal" })
        {
            var archivo = Regresando! + final;
            try
            {
                if (File.Exists(archivo))
                    File.Delete(archivo);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                log.LogWarning(ex, "No se pudo borrar {Archivo}: se vuelve a intentar al arrancar.", archivo);
            }
        }
    }

    /// <summary>Cambia de nombre, con unos intentos: el antivirus puede tener abierto un momento un archivo recién copiado.</summary>
    private static void Mover(string origen, string destino, bool reemplazar)
    {
        for (var intento = 1; ; intento++)
        {
            try
            {
                File.Move(origen, destino, reemplazar);
                return;
            }
            catch (Exception ex) when ((ex is IOException or UnauthorizedAccessException) && intento < 5 && File.Exists(origen))
            {
                Thread.Sleep(TimeSpan.FromSeconds(1));
            }
        }
    }

    private static string CadenaSinPool(string ruta) => new SqliteConnectionStringBuilder { DataSource = ruta, Pooling = false }.ToString();

    private MigracionDetenidaException Detenida(string mensaje, Exception? causa = null)
    {
        log.LogCritical(causa, "{Mensaje}", mensaje);
        return new MigracionDetenidaException(mensaje, causa);
    }
}

/// <summary>
/// La base no se migra, y el servicio no arranca: ya falló con esta versión, no salió el respaldo de antes de migrar, no se pudo regresar,
/// o no se sabe si la marca es de esta base. El mensaje dice qué hacer; ya quedó en el registro (<see cref="MigracionConRespaldo"/>).
/// </summary>
public sealed class MigracionDetenidaException(string mensaje, Exception? causa = null) : InvalidOperationException(mensaje, causa);
