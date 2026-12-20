using System.Net;
using System.Net.Sockets;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Datos;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Contratos;

namespace PapeleriaPos.Servicio;

/// <summary>Dónde vive la base y sus respaldos en la caja principal.</summary>
public static class RutasServicio
{
    /// <summary>
    /// La configuración de esta PC (<see cref="PapeleriaPos.Servicio.ConfiguracionDeLaPc"/>): <c>servicio.json</c> en ProgramData
    /// (<c>C:\ProgramData\PapeleriaPos</c>), junto a la base y fuera de la carpeta del programa. «ConfiguracionDeLaPc» la cambia
    /// (las pruebas; vacía, ninguna).
    /// <para>
    /// La prueba con una persona real (<c>Prueba:Activa</c>) no la lee: tiene su propia carpeta de datos, puede estar en la misma
    /// PC que el servicio de verdad y tomaría su configuración (el puente con eleventa). Se sigue configurando solo con lo que le
    /// pasa la caja de la prueba al arrancarlo, como antes.
    /// </para>
    /// </summary>
    public static string? ConfiguracionDeLaPc(IConfiguration configuracion)
    {
        if (configuracion.GetValue("Prueba:Activa", false))
            return null;
        if (configuracion["ConfiguracionDeLaPc"] is { } ruta)
            return ruta.Length > 0 ? ruta : null;
        return Path.Combine(CarpetaDeDatos(configuracion), "servicio.json");
    }

    /// <summary>
    /// La carpeta de datos de esta instalación: la base, servicio.json, la llave, los registros y los respaldos. En Windows,
    /// <c>C:\ProgramData\PapeleriaPos</c>; fuera de Windows (el central, en Linux), <c>/var/lib/papeleriapos</c>: la carpeta
    /// «de todos» de .NET ahí es <c>/usr/share</c>, que es de solo lectura para el servicio y no arrancaba. «Datos:Carpeta» la cambia
    /// (las pruebas).
    /// </summary>
    public static string CarpetaDeDatos(IConfiguration configuracion) =>
        configuracion["Datos:Carpeta"] is { Length: > 0 } carpeta ? carpeta : CarpetaDeDatosPorOmision;

    /// <summary>La de <see cref="CarpetaDeDatos"/> sin configurar.</summary>
    public static string CarpetaDeDatosPorOmision => OperatingSystem.IsWindows()
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "PapeleriaPos")
        : "/var/lib/papeleriapos";

    /// <summary>Sin configurar, la base va en la carpeta de datos (<see cref="CarpetaDeDatos"/>): como servicio no hay "carpeta actual" útil.</summary>
    public static string CadenaConexion(IConfiguration configuracion)
    {
        if (configuracion.GetConnectionString("Pos") is { Length: > 0 } cadena)
            return cadena;
        var carpeta = CarpetaDeDatos(configuracion);
        Directory.CreateDirectory(carpeta);
        return $"Data Source={Path.Combine(carpeta, "pos.db")}";
    }

    /// <summary>
    /// "registros", junto a la base (C:\ProgramData\PapeleriaPos\registros): ahí va la bitácora de red de la caja principal
    /// (red-servicio-AAAA-MM-DD.log), que se abre con el Bloc de notas. Red:Carpeta la cambia.
    /// </summary>
    public static string CarpetaRegistros(IConfiguration configuracion, string cadenaConexion) =>
        configuracion["Red:Carpeta"] is { Length: > 0 } carpeta
            ? carpeta
            : Path.Combine(Path.GetDirectoryName(Path.GetFullPath(new SqliteConnectionStringBuilder(cadenaConexion).DataSource)) ?? ".", "registros");

    /// <summary>
    /// "respaldos", junto a la base, salvo que se configure otra carpeta (Respaldos:Carpeta; si es relativa, se resuelve junto a la base,
    /// igual que en los scripts). Para una copia fuera de este disco (auditoría 2, A12-04) va además la segunda carpeta
    /// (<see cref="OpcionesRespaldos.SegundaCarpeta"/>).
    /// </summary>
    public static string CarpetaRespaldos(IConfiguration configuracion, string cadenaConexion) =>
        configuracion["Respaldos:Carpeta"]?.Trim() is { Length: > 0 } carpeta
            ? ResolverJuntoALaBase(carpeta, cadenaConexion)
            : Path.Combine(CarpetaDeLaBase(cadenaConexion), "respaldos");

    private static string ResolverJuntoALaBase(string carpeta, string cadenaConexion)
    {
        if (Path.IsPathRooted(carpeta))
            return carpeta;
        try
        {
            return Path.GetFullPath(carpeta, CarpetaDeLaBase(cadenaConexion));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException or System.Security.SecurityException)
        {
            return carpeta;
        }
    }

    /// <summary>
    /// El piloto: los respaldos que hace el puente de eleventa (Eleventa:CarpetaRespaldos), por omisión en
    /// "respaldos-eleventa", junto a la base: en el disco de la caja 2 (ProgramData) y fuera de OneDrive.
    /// </summary>
    public static string CarpetaRespaldosEleventa(OpcionesEleventa eleventa, string cadenaConexion) =>
        eleventa.CarpetaRespaldos is { Length: > 0 } carpeta ? carpeta : Path.Combine(CarpetaDeLaBase(cadenaConexion), "respaldos-eleventa");

    private static string CarpetaDeLaBase(string cadenaConexion) =>
        Path.GetDirectoryName(Path.GetFullPath(new SqliteConnectionStringBuilder(cadenaConexion).DataSource)) ?? ".";
}

/// <summary>
/// Lo de los respaldos que se configura en servicio.json, además de la carpeta y los días (auditoría 2, A12-04 y A12-09 a). Lo que no sirve
/// no detiene el servicio: se usa lo de fábrica (o no se copia a la segunda carpeta) y se dice (<paramref name="Problema"/>).
/// </summary>
/// <param name="SegundaCarpeta">
/// Respaldos:SegundaCarpeta: otra carpeta, fuera del disco de la base (una que suba la nube, una USB que se queda conectada, otra PC).
/// Tiene que existir: el servicio nunca la crea (si falta la USB de los respaldos y la de un cliente toma su letra, no le copia la base).
/// Cada caja principal escribe en su propia subcarpeta (<see cref="ServicioRespaldos.Subcarpeta"/>). Vacía, o si no sirve: ninguna.
/// </param>
/// <param name="Tope">Respaldos:TopeGb: lo más que ocupan los respaldos en la carpeta de aquí (<see cref="Respaldos.Podar"/>).</param>
/// <param name="TopeSegunda">Respaldos:SegundaTopeGb: lo mismo en la segunda carpeta; si no se dice, el de arriba.</param>
/// <param name="Problema">Todo lo de servicio.json que no sirve, para el registro.</param>
/// <param name="ProblemaSegunda">
/// Se configuró una segunda carpeta que no sirve, así que no se copia a ninguna: eso sí va a la franja de las cajas (un tope que no sirve
/// solo va al registro: se usa el de fábrica y los respaldos siguen saliendo).
/// </param>
public sealed record OpcionesRespaldos(string? SegundaCarpeta, long Tope, long TopeSegunda, string? Problema = null, string? ProblemaSegunda = null)
{
    public static readonly OpcionesRespaldos PorOmision = new(null, Respaldos.TopePorOmision, Respaldos.TopePorOmision);

    /// <param name="carpeta">La carpeta de los respaldos de aquí.</param>
    /// <param name="carpetaDeLaBase">La de la base; nada si está en memoria.</param>
    public static OpcionesRespaldos De(IConfiguration configuracion, string carpeta, string? carpetaDeLaBase)
    {
        var problemas = new List<string>();
        // Los días los lee Program.cs; uno de 0 o menos no detiene nada, pero se dice qué pasa con él (revisión del #356, C2).
        if (configuracion["Respaldos:Dias"] is { } dias && int.TryParse(dias, System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture, out var numero) && numero < 1)
            problemas.Add($"Respaldos:Dias («{dias}») tiene que ser 1 o más: de los respaldos se quedan solo los {Respaldos.SiempreSeQuedan} más recientes, "
                + $"y las bases apartadas y las copias de rescate, {Respaldos.DiasMinimosDeLoApartado} días.");
        var tope = Gb(configuracion["Respaldos:TopeGb"], "Respaldos:TopeGb", Respaldos.TopePorOmision, problemas);
        var topeSegunda = Gb(configuracion["Respaldos:SegundaTopeGb"], "Respaldos:SegundaTopeGb", tope, problemas);
        string? segunda = null;
        string? problemaSegunda = null;
        if (configuracion["Respaldos:SegundaCarpeta"] is { } texto && !string.IsNullOrWhiteSpace(texto))
        {
            if (PorQueNoSirve(texto, carpeta, carpetaDeLaBase) is { } porque)
                problemas.Add(problemaSegunda = $"Respaldos:SegundaCarpeta («{texto}») {porque}: no se copia ahí.");
            else
                segunda = Path.TrimEndingDirectorySeparator(Path.GetFullPath(texto));
        }
        return new(segunda, tope, topeSegunda, problemas.Count == 0 ? null : string.Join(" ", problemas), problemaSegunda);
    }

    /// <summary>
    /// Un tope como se escribe en servicio.json: «5 GB», «2.5 GB» (no «5120.0 MB»). Uno tan chico que saldría «0 GB», en MB o KB (revisión
    /// del #329, tercera vuelta).
    /// </summary>
    public static string EnGb(long bytes) =>
        bytes < (1L << 30) / 200
            ? RespaldoDto.TamanoDe(bytes)
            : $"{(bytes / (double)(1L << 30)).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)} GB";

    /// <summary>Unos GB escritos con punto (5, 2.5): mayores que 0. Si no, el de fábrica, y se anota el problema.</summary>
    private static long Gb(string? texto, string clave, long porOmision, List<string> problemas)
    {
        if (string.IsNullOrWhiteSpace(texto))
            return porOmision;
        if (double.TryParse(texto, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var gb)
            && double.IsFinite(gb) && gb > 0 && gb < 1024 * 1024)
            return (long)(gb * 1024 * 1024 * 1024);
        problemas.Add($"{clave} («{texto}») no es un número de GB mayor que 0: se usa {EnGb(porOmision)}.");
        return porOmision;
    }

    /// <summary>
    /// Por qué esa ruta no sirve de segunda carpeta: tiene que ser completa (no relativa, ni «E:carpeta», ni con una %VARIABLE% sin
    /// expandir), no la raíz de un disco, ni la de la base, ni la de los respaldos (ni dentro de ella). Nada si sirve.
    /// </summary>
    public static string? PorQueNoSirve(string ruta, string carpeta, string? carpetaDeLaBase)
    {
        if (ruta.Contains('%'))
            return "lleva una %VARIABLE% sin expandir";
        if (!Path.IsPathFullyQualified(ruta))
            return "no es una ruta completa (como E:\\respaldos-pos)";
        string completa;
        try
        {
            completa = Path.TrimEndingDirectorySeparator(Path.GetFullPath(ruta));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return "no es una ruta que sirva";
        }
        if (Path.GetPathRoot(completa) is { } raiz && Igual(Path.TrimEndingDirectorySeparator(raiz), completa))
            return "es la raíz de un disco: pon una carpeta";
        if (Dentro(completa, carpeta))
            return "es la carpeta de los respaldos de aquí, o está dentro de ella";
        if (carpetaDeLaBase is not null && Igual(completa, Path.TrimEndingDirectorySeparator(Path.GetFullPath(carpetaDeLaBase))))
            return "es la carpeta de la base";
        return null;
    }

    private static bool Igual(string una, string otra) => string.Equals(una, otra, StringComparison.OrdinalIgnoreCase);

    /// <summary>Si <paramref name="ruta"/> es <paramref name="carpeta"/> o está dentro de ella.</summary>
    private static bool Dentro(string ruta, string carpeta)
    {
        var de = Path.TrimEndingDirectorySeparator(Path.GetFullPath(carpeta));
        return Igual(ruta, de) || ruta.StartsWith(de + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Lo que dice el registro al arrancar: lo que vale de verdad.</summary>
    public string Resumen(string carpeta, int dias) =>
        $"Respaldos en {carpeta}: {dias} días (después de {Respaldos.DiasConTodas}, uno por día), hasta {EnGb(Tope)}. "
        + (SegundaCarpeta is null ? "Sin segunda carpeta." : $"Segunda carpeta: {SegundaCarpeta}, hasta {EnGb(TopeSegunda)}.");
}

/// <summary>
/// Las copias de la base: la diaria la hace <see cref="RespaldoDiario"/>; la del corte Z, el corte; y la de «Respaldar ahora»,
/// quien tiene «Configuración de la tienda» (<see cref="Ahora"/>, 2026-10-22). Todas con la copia en línea de SQLite
/// (<see cref="Respaldos.Hacer"/>), que toma la base completa, también lo que sigue en el -wal, sin detener la venta.
/// </summary>
public sealed class ServicioRespaldos(string cadenaConexion, string carpeta, int dias, ILogger<ServicioRespaldos> log)
{
    private readonly Lock _candado = new();

    /// <summary>Lo que se queda la miniatura de una impresión ya cobrada o no vendida (F2 solo la usa en lo que falta cobrar).</summary>
    public const int DiasDeMiniaturas = 7;

    public bool Activo { get; init; } = true;

    /// <summary>
    /// La base contra apagones (entrega 10): si la base no pasó la revisión al arrancar, no se hacen copias. Saldrían
    /// dañadas, quedarían como la más reciente encima de la buena de antes del apagón y, pasados los días de historia,
    /// la limpieza borraría la buena.
    /// </summary>
    public RevisionAlArrancar? Revision { get; init; }

    /// <summary>Para no llenar el disco con una copia que no va a caber: un cobro puede fallar en ese rato. Sin esto, no se revisa.</summary>
    public IEspacioEnDisco? Disco { get; init; }

    /// <summary>Por qué no salió la última copia: lo que dice la franja (sin detalles, lo lee quien atiende) y el detalle para el dueño.</summary>
    private sealed record CopiaFallida(string Aviso, string Detalle);

    private volatile CopiaFallida? _fallida;

    /// <summary>La copia a la segunda carpeta no salió (<see cref="SegundaCopiaSiFalta"/>), o no sirve la que se configuró; vacío si no.</summary>
    private volatile CopiaFallida? _segundaFallida;

    /// <summary>La última copia no pasó la revisión: no se borra ningún respaldo, tampoco en la segunda carpeta.</summary>
    private volatile bool _noBorrar;

    private OpcionesRespaldos _opciones = OpcionesRespaldos.PorOmision;

    /// <summary>
    /// La segunda carpeta y los topes (auditoría 2, A12-04 y A12-09 a). Program.cs hace este servicio con la carpeta y los días; esto lo pone
    /// <see cref="RespaldoDiario"/> al crearse, con lo de servicio.json, antes de que el servicio atienda a nadie (en la ola 1 de la corrección
    /// Program.cs es de otro grupo). Sin respaldos (Respaldos:Activo en false) no hace falta. Si la segunda carpeta que se configuró no sirve,
    /// la franja lo dice hasta que se arregle (servicio.json se lee al arrancar); un tope que no sirve solo va al registro (revisión del #329).
    /// </summary>
    public OpcionesRespaldos Opciones
    {
        get => _opciones;
        set
        {
            _opciones = value;
            _segundaFallida = value.ProblemaSegunda is { } problema
                ? new("La segunda carpeta de respaldos no está bien configurada: avisa al dueño.", problema)
                : null;
        }
    }

    /// <summary>
    /// Para la franja de las cajas (auditoría, 2026-11-04): la última copia no salió. Hasta que salga una; se reintenta cada hora
    /// (<see cref="DiarioSiFalta"/>) y, como va en memoria, al arrancar lo vuelve a decir el primer intento. Vacío si no se hacen a propósito:
    /// con la base dañada, la franja ya lo dice. Si tampoco salió la copia a la segunda carpeta, lo agrega: no se queda escondido.
    /// </summary>
    public string? Aviso => NoSeHacenPorque is null && _fallida is { } fallida
        ? fallida.Aviso + (_segundaFallida is null ? "" : " Tampoco salió la copia a la segunda carpeta.")
        : null;

    /// <summary>
    /// La copia a la segunda carpeta no salió (o la que se configuró no sirve), y la de aquí sí (auditoría 2, A12-04). Va después de
    /// «Queda poco disco» en la franja: ese es más urgente (revisión del #326).
    /// </summary>
    public string? AvisoSegunda => Aviso is null ? _segundaFallida?.Aviso ?? AvisoDeLaNube?.Invoke() : null;

    /// <summary>
    /// El de la copia en la nube (auditoría 2, D8; <see cref="Nube.RespaldoEnLaNube"/> lo pone al crearse): va con el de la segunda carpeta, que
    /// es el más parecido. Vacío si va bien o si la nube no está conectada.
    /// </summary>
    public Func<string?>? AvisoDeLaNube { get; set; }

    /// <summary>El mismo caso con el detalle, para Configuración › Respaldos.</summary>
    public string? Fallo => NoSeHacenPorque is null
        ? string.Join(" ", new[] { _fallida?.Detalle, _segundaFallida?.Detalle }.OfType<string>()) is { Length: > 0 } fallo ? fallo : null
        : null;

    /// <summary>Dónde se guardan (Respaldos:Carpeta; si no, «respaldos» junto a la base).</summary>
    public string Carpeta => carpeta;

    /// <summary>Los días que se guardan (Respaldos:Dias).</summary>
    public int Dias => dias;

    /// <summary>
    /// Qué se guarda, para Configuración › Respaldos (revisión del #326): ya no son «los de los últimos 30 días» completos; de una semana
    /// para atrás, uno por día, y con el tope pueden ser menos días. Desde cuándo hay de verdad, solo cuando el tope se llevó días enteros
    /// (revisión del #329, tercera vuelta, con <see cref="Respaldos.Limpieza.DiasPorElTope"/>): una historia que todavía no llega a los días,
    /// un día cerrado o un tope que solo quita las copias de más no son eso. Se guarda en la carpeta de los respaldos
    /// (<see cref="ArchivoDelTope"/>, cuarta vuelta): recién arrancado, en una tienda que apaga cada noche, ya lo dice. La segunda carpeta no
    /// sale aquí: lo de su tope va al registro.
    /// </summary>
    public string Guardan
    {
        get
        {
            var guardan = $"los de los últimos {dias} días (después de {Respaldos.DiasConTodas}, uno por día), hasta {OpcionesRespaldos.EnGb(Opciones.Tope)}";
            var hoy = HoyLocal;
            if (DesdePorElTope is { } desde && hoy.DayNumber - desde.DayNumber + 1 < dias)
                guardan += $"; con ese tope hay desde el {desde:dd/MM}{DiasDesde(desde, hoy)}";
            return guardan + (Opciones.SegundaCarpeta is { } segunda ? $" · copia en {segunda}" : "");
        }
    }

    /// <summary>
    /// « (N días)» de esa fecha a hoy, contando los dos, con su singular. Nada si la fecha es de después de hoy (el reloj de la PC atrasado):
    /// no se dice «-2 días».
    /// </summary>
    private static string DiasDesde(DateOnly desde, DateOnly hoy) =>
        (hoy.DayNumber - desde.DayNumber + 1) switch
        {
            < 1 => "",
            1 => " (1 día)",
            var n => $" ({n} días)",
        };

    private DateOnly HoyLocal => DateOnly.FromDateTime(HoraMexico.ALocal(AhoraUtc()));

    /// <summary>
    /// Desde cuándo hay respaldos aquí porque el tope se llevó días enteros (su número de día; 0 si no). Se pone cuando una limpieza se lleva un
    /// día; sigue a la copia más vieja mientras la historia no llegue a los días de Respaldos:Dias; se quita si vuelve a haber copias más
    /// viejas (un respaldo puesto a mano) o si la historia ya está completa. Un entero: la pantalla lo lee desde otro hilo. Se guarda en
    /// <see cref="ArchivoDelTope"/> y se lee al arrancar (revisión del #329, cuarta vuelta).
    /// </summary>
    private volatile int _desdePorElTope = LeerElTope(carpeta);

    /// <summary>Dónde se guarda <see cref="DesdePorElTope"/>, en la carpeta de los respaldos: es de lo que hay en ella.</summary>
    public const string ArchivoDelTope = "respaldos-tope-desde.txt";

    private DateOnly? DesdePorElTope => _desdePorElTope == 0 ? null : DateOnly.FromDayNumber(_desdePorElTope);

    private void AnotarElTope(Respaldos.Limpieza limpieza, DateOnly hoy)
    {
        var antes = _desdePorElTope;
        _desdePorElTope = limpieza switch
        {
            { DiasPorElTope: > 0, DesdeCuando: { } desde } => desde.DayNumber,
            { DesdeCuando: { } desde } when DesdePorElTope is { } anotada && desde >= anotada && hoy.DayNumber - desde.DayNumber + 1 < dias => desde.DayNumber,
            _ => 0,
        };
        if (_desdePorElTope == antes)
            return;
        var archivo = Path.Combine(carpeta, ArchivoDelTope);
        try
        {
            if (_desdePorElTope == 0)
                File.Delete(archivo);
            else
            {
                File.WriteAllText(archivo + ".tmp", DateOnly.FromDayNumber(_desdePorElTope).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
                File.Move(archivo + ".tmp", archivo, overwrite: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Solo es lo que dice la pantalla: al siguiente arranque lo dice desde la limpieza que se lleve un día.
            log.LogDebug(ex, "No se pudo guardar en {Archivo} desde cuándo hay respaldos por el tope.", archivo);
        }
    }

    private static int LeerElTope(string carpeta)
    {
        try
        {
            var archivo = Path.Combine(carpeta, ArchivoDelTope);
            return File.Exists(archivo) && DateOnly.TryParseExact(File.ReadAllText(archivo).Trim(), "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out var desde)
                ? desde.DayNumber
                : 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return 0;
        }
    }

    /// <summary>La carpeta de la base; nada si está en memoria (o si la cadena de conexión no se entiende: entonces el respaldo falla y lo dice).</summary>
    public string? CarpetaDeLaBase
    {
        get
        {
            try
            {
                return new SqliteConnectionStringBuilder(cadenaConexion) is { DataSource: { Length: > 0 } ruta } datos && datos.Mode != SqliteOpenMode.Memory
                    && ruta != ":memory:"
                    ? Path.GetDirectoryName(Path.GetFullPath(ruta))
                    : null;
            }
            catch (ArgumentException)
            {
                return null;
            }
        }
    }

    /// <summary>Por qué ahora no se hacen copias (apagadas, o la base no pasó la revisión al arrancar); vacío si se hacen.</summary>
    public string? NoSeHacenPorque =>
        !Activo ? "En esta caja principal los respaldos están apagados (Respaldos:Activo)."
        : Revision is { BaseDanada: true } revision
            ? $"La base no pasó la revisión al arrancar: la copia saldría dañada. Se guarda la de antes del apagón ({revision.Respaldo ?? "no hay ninguna"})."
            : null;

    public void Hacer(string? etiqueta = null) => Hacer(_ => etiqueta, etiqueta ?? "del día");

    /// <summary>
    /// Recién restaurado un respaldo, ya migrada la base (revisión del PR #136): una copia de la base restaurada
    /// (<c>pos-AAAA-MM-DD-restaurado-HHmm.db</c>). Así lo más reciente de la carpeta es de esta base, y no de la que se dejó (la
    /// diaria de hoy, si ya se había hecho, es de aquella): si más tarde hay que restaurar «el más reciente», o el de antes de un
    /// apagón, no regresa lo que se quiso dejar.
    /// </summary>
    public void HacerAlRestaurar() => Hacer(hora => $"restaurado-{hora:HHmm}", "de la base restaurada");

    private void Hacer(Func<DateTime, string?> etiqueta, string cual)
    {
        if (!Activo)
            return;
        if (Revision is { BaseDanada: true } revision)
        {
            log.LogWarning("No se hace el respaldo {Etiqueta}: la base no pasó la revisión al arrancar y la copia saldría dañada. Se guarda el de antes del apagón ({Respaldo}).",
                cual, revision.Respaldo ?? "no hay ninguno");
            return;
        }
        try
        {
            Copiar(etiqueta);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Un respaldo fallido no detiene la venta (ni el corte Z): queda en el registro y en la franja, y se reintenta cada hora.
            log.LogError(ex, "No se pudo hacer el respaldo en {Carpeta}.", carpeta);
        }
    }

    // ── «Respaldar ahora» (Configuración › Respaldos, 2026-10-22) ──

    private readonly Lock _candadoAhora = new();
    private RespaldoAhoraDto? _ahora;

    /// <summary>El último «Respaldar ahora» que se pidió: haciéndose, hecho o fallido; vacío si no se ha pedido.</summary>
    public RespaldoAhoraDto? EstadoAhora
    {
        get
        {
            lock (_candadoAhora)
                return _ahora;
        }
    }

    /// <summary>Para las pruebas: lo que espera la copia de «Respaldar ahora» antes de empezar.</summary>
    internal Func<Task>? AntesDeCopiarAhora { get; set; }

    /// <summary>Para las pruebas: la hora de la PC con la que se nombra cada respaldo (un reloj atrasado).</summary>
    internal Func<DateTime> AhoraUtc { get; init; } = () => DateTime.UtcNow;

    /// <summary>Para las pruebas: la limpieza de la carpeta de aquí, en lugar de <see cref="Respaldos.Podar"/>.</summary>
    internal Func<string, DateOnly, int, int>? Limpiar { get; init; }

    private Respaldos.Limpieza LimpiarCarpeta(DateOnly hoy, string? recienHecha = null)
    {
        var limpieza = Limpiar is { } limpiar ? new(limpiar(carpeta, hoy, dias), 0, null) : Respaldos.Podar(carpeta, hoy, dias, Opciones.Tope, recienHecha);
        AnotarElTope(limpieza, hoy);
        return limpieza;
    }

    /// <summary>
    /// Si el tope se llevó un día entero, para decirlo (revisión del #326): el tope de fábrica alcanza para unas 45 copias, y con una base
    /// grande se queda con menos días. Solo cuando de verdad se fue un día (revisión del #329): quitar una copia de más de un día que sigue
    /// teniendo otra no pierde ningún día, y una historia que todavía no llega a los días de Respaldos:Dias no es culpa del tope.
    /// </summary>
    private string? MenosDias(Respaldos.Limpieza limpieza, DateOnly hoy, long tope, string clave) =>
        limpieza is { DiasPorElTope: > 0, DesdeCuando: { } desde }
            ? $"El tope de {OpcionesRespaldos.EnGb(tope)} se llevó los respaldos de {(limpieza.DiasPorElTope == 1 ? "un día" : $"{limpieza.DiasPorElTope} días")}: quedan desde el "
                + $"{desde:dd/MM}{DiasDesde(desde, hoy)}, de los {dias} días de Respaldos:Dias. Para más, sube {clave} en servicio.json."
            : null;

    /// <summary>
    /// «Respaldar ahora» (Configuración › Respaldos): una copia en este momento, igual que la diaria y la del corte
    /// (<c>pos-AAAA-MM-DD-ahora-HHmm.db</c>), con su limpieza de los días de historia. Se hace en segundo plano y esto regresa
    /// enseguida, ya empezada (revisión del PR #133): con una base grande, esperarla pasaba de los 15 s que espera la caja, que
    /// lo daba por fallido aunque la copia saliera, y al volver a pedirlo hacía otra completa. Si ya hay uno en camino, no
    /// empieza otro: regresa ese. Quien lo pidió ve cómo va con <see cref="EstadoAhora"/>.
    /// </summary>
    /// <param name="alTerminar">Ya terminado, bien o mal (para la bitácora), antes de que <see cref="EstadoAhora"/> lo diga.</param>
    public RespaldoAhoraDto IniciarAhora(Func<RespaldoAhoraDto, Task>? alTerminar = null)
    {
        if (NoSeHacenPorque is { } porque)
            throw new InvalidOperationException($"No se hizo el respaldo. {porque}");
        RespaldoAhoraDto empezado;
        lock (_candadoAhora)
        {
            if (_ahora is { Haciendo: true } enCamino)
                return enCamino;
            _ahora = empezado = new RespaldoAhoraDto(true, HoraMexico.ALocal(DateTime.UtcNow));
        }
        _ = Task.Run(() => HacerAhoraAsync(empezado, alTerminar));
        return empezado;
    }

    private async Task HacerAhoraAsync(RespaldoAhoraDto empezado, Func<RespaldoAhoraDto, Task>? alTerminar)
    {
        RespaldoAhoraDto terminado;
        try
        {
            if (AntesDeCopiarAhora is { } antes)
                await antes();
            terminado = empezado with { Haciendo = false, Hecho = Copiar(hora => $"ahora-{hora:HHmm}") };
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Cualquier error termina el que estaba en camino: si no, se quedaría «haciéndose» y no se podría pedir otro.
            log.LogError(ex, "No se pudo hacer el respaldo en {Carpeta}.", carpeta);
            terminado = empezado with { Haciendo = false, Fallo = $"No se pudo hacer el respaldo en {carpeta}: {ex.Message}" };
        }
        if (alTerminar is not null)
        {
            try
            {
                await alTerminar(terminado);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                log.LogWarning(ex, "El respaldo terminó, pero no se pudo anotar en la bitácora.");
            }
        }
        lock (_candadoAhora)
            _ahora = terminado;
    }

    /// <summary>El más reciente de la carpeta (el del día, el de un corte Z o el de «Respaldar ahora»); vacío si no hay.</summary>
    public RespaldoDto? Ultimo()
    {
        try
        {
            if (Respaldos.Ultima(carpeta) is not { } ruta)
                return null;
            var archivo = new FileInfo(ruta);
            return new RespaldoDto(ruta, archivo.Length, HoraMexico.ALocal(archivo.LastWriteTimeUtc));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.LogWarning(ex, "No se pudo leer la carpeta de respaldos {Carpeta}.", carpeta);
            return null;
        }
    }

    /// <summary>
    /// Uno a la vez: la copia (con su etiqueta, según la hora) y la limpieza de los de hace más días. Si la copia salió pero la
    /// limpieza no (un archivo ocupado), el respaldo está hecho: lo que no se borró va aparte (revisión del PR #133), en el
    /// registro y en <see cref="RespaldoDto.AvisoLimpieza"/>.
    /// </summary>
    private RespaldoDto Copiar(Func<DateTime, string?> etiqueta)
    {
        lock (_candado)
        {
            var ahora = HoraMexico.ALocal(AhoraUtc());
            var inicio = System.Diagnostics.Stopwatch.GetTimestamp();
            string ruta;
            try
            {
                // Si no cabe, primero lo vencido: puede que así ya quepa. Revisarlo también puede fallar (la carpeta no se puede crear).
                if (NoCabeLaCopia() is not null)
                    LimpiarAunqueFallo(ahora);
                if (NoCabeLaCopia() is { } noCabe)
                    throw new CopiaNoCabeException(noCabe);
                ruta = Respaldos.Hacer(cadenaConexion, carpeta, ahora, etiqueta(ahora), SoltarLaLecturaDe, Mover);
            }
            catch (CopiaDanadaException ex)
            {
                // Sin limpiar, ni aquí ni en la segunda carpeta: los que hay pueden ser los últimos buenos.
                _noBorrar = true;
                _fallida = new("La copia de la base no pasó la revisión y la base de esta PC puede estar dañada: avisa al dueño. No se borra ningún respaldo.",
                    $"La copia de la base no pasó la revisión y la base puede estar dañada. No se borra ningún respaldo. {ex.Message}");
                throw;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // Cualquier cosa que impida el respaldo lo dice la franja (revisión del #329): antes, un error que no fuera de disco o de la
                // base solo quedaba en el registro, cada hora, sin que ninguna caja dijera nada.
                var ultimo = UltimoDicho();
                _fallida = ex is CopiaNoCabeException
                    ? new($"El respaldo de la base no cabe en el disco de esta PC: avisa al dueño. {ultimo}", $"No se pudo hacer el respaldo: {ex.Message}")
                    : new($"No salió el respaldo de la base: avisa al dueño. {ultimo}", $"No se pudo hacer el respaldo: {ex.Message}");
                LimpiarAunqueFallo(ahora);
                throw;
            }
            _fallida = null;
            _noBorrar = false;
            _ultimaHecha = ruta;
            var tardo = System.Diagnostics.Stopwatch.GetElapsedTime(inicio);
            var tamano = new FileInfo(ruta).Length;
            // Fuera del disco de la base enseguida (revisión del #326): el respaldo del corte Z, al cerrar el día, no espera a la siguiente
            // hora (la PC se apaga antes). En segundo plano: una USB lenta no detiene el corte.
            _ = SegundaCopiaSiFalta();
            var hoy = DateOnly.FromDateTime(ahora);
            try
            {
                var limpieza = LimpiarCarpeta(hoy, ruta);
                log.LogInformation("Respaldo en {Ruta} ({Tamano}, en {Tardo}); se borraron {Borradas} (de {Dias} días o más, las de más de una por día "
                    + "después de {ConTodas} días, o por el tope).", ruta, EnvioVentasEleventa.Tamano(ruta), EnvioVentasEleventa.Milisegundos(tardo),
                    limpieza.Borradas, dias, Respaldos.DiasConTodas);
                if (MenosDias(limpieza, hoy, Opciones.Tope, "Respaldos:TopeGb") is { } menos)
                {
                    log.LogWarning("{Aviso}", menos);
                    return new RespaldoDto(ruta, tamano, ahora, menos);
                }
                return new RespaldoDto(ruta, tamano, ahora);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // El respaldo ya está: lo que falló es la limpieza.
                log.LogWarning(ex, "Respaldo en {Ruta}, pero no se pudieron borrar los respaldos viejos.", ruta);
                return new RespaldoDto(ruta, tamano, ahora, $"No se pudieron borrar los respaldos viejos: {ex.Message}");
            }
        }
    }

    /// <summary>Lo que falta para que quepa la copia, como al restaurar (<see cref="RestauracionDeRespaldos.EspacioNecesario"/>); vacío si cabe o no se sabe.</summary>
    private string? NoCabeLaCopia()
    {
        if (Disco is null || new SqliteConnectionStringBuilder(cadenaConexion).DataSource is not { Length: > 0 } baseDeDatos || !File.Exists(baseDeDatos))
            return null;
        var necesario = RestauracionDeRespaldos.EspacioNecesario(new FileInfo(baseDeDatos).Length + (File.Exists(baseDeDatos + "-wal") ? new FileInfo(baseDeDatos + "-wal").Length : 0));
        Directory.CreateDirectory(carpeta);
        return Disco.Libre(carpeta) is { } libre && libre < necesario
            ? $"no cabe en el disco: hacen falta {RespaldoDto.TamanoDe(necesario)} libres y hay {RespaldoDto.TamanoDe(libre)}."
            : null;
    }

    private string UltimoDicho() =>
        Ultimo() is { } ultimo ? $"El último es del {ultimo.FechaLocal.ToString("dd/MM 'a las' HH:mm", System.Globalization.CultureInfo.InvariantCulture)}." : "No hay ninguno.";

    /// <summary>
    /// Con el disco lleno la copia falla antes de limpiar: los de hace más días se quedarían ahí, y la copia seguiría fallando cada
    /// hora. Se limpia de todos modos, sin quitar los más recientes por hora de escritura (<see cref="Respaldos.Podar"/>) ni el último que
    /// hizo este servicio (revisión del #329): con el reloj de la PC atrasado y después corregido, ese tiene un nombre viejo y la regla de los
    /// días se lo llevaría, justo cuando el respaldo nuevo no sale. Lo que importa es el fallo de la copia. Solo cuida el que hizo este
    /// proceso (revisión del #329, tercera vuelta, aceptado): con el reloj mal ayer, la PC apagada en la noche y los respaldos fallando hoy,
    /// el de ayer no es «el último de este servicio», y lo cuidan solo las <c>SiempreSeQuedan</c> más recientes por hora de escritura.
    /// </summary>
    private void LimpiarAunqueFallo(DateTime ahora)
    {
        try
        {
            LimpiarCarpeta(DateOnly.FromDateTime(ahora), _ultimaHecha);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            log.LogWarning(ex, "Tampoco se pudieron borrar los respaldos viejos.");
        }
    }

    /// <summary>La de hoy, si falta o si la última que se intentó (la de un corte Z) no salió.</summary>
    public void DiarioSiFalta()
    {
        // Al arrancar y cada hora (revisión del #329, cuarta vuelta): un respaldo que se quedó apartado sin su nombre (un corte justo al poner
        // uno del mismo minuto) vuelve a su nombre, antes de ver si falta el del día. Con el candado de los respaldos (quinta vuelta): nunca a
        // media vuelta de un Poner, que tiene apartado el de antes un momento y lo regresaría él mismo si el nuevo no se pudiera poner.
        try
        {
            int regresados;
            lock (_candado)
                regresados = Respaldos.RecuperarApartados(carpeta);
            if (regresados > 0)
                log.LogWarning("Se regresaron a su nombre {Regresados} respaldos que se habían quedado apartados en {Carpeta}.", regresados, carpeta);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.LogWarning(ex, "No se pudo revisar si quedó algún respaldo apartado en {Carpeta}.", carpeta);
        }
        // Lo de los clientes, una vez al día y antes de la copia del día (auditoría 2, A6-14 y A6-15), aunque los respaldos estén apagados o la
        // copia del día ya esté (el servicio se reinició): no espera a la de mañana.
        QuitarLoDeLosClientesSiToca();
        if (Activo && (_fallida is not null || !Respaldos.HayDelDia(carpeta, DateOnly.FromDateTime(HoraMexico.ALocal(DateTime.UtcNow)))))
            Hacer();
        LimpiarLoApartado();
    }

    // ── El de cada hora y el de rescate (auditoría 2, A12-06 y D9) ──

    /// <summary>Lo más seguido que sale el de cada hora (o el de rescate).</summary>
    public static readonly TimeSpan CadaHora = TimeSpan.FromHours(1);

    /// <summary>Dónde van los de rescate (<see cref="Respaldos.HacerRescate"/>), dentro de la carpeta de los respaldos.</summary>
    public string CarpetaDeRescate => Path.Combine(carpeta, Respaldos.CarpetaDeRescate);

    /// <summary>Para las pruebas: si esa hora (de México) va en el horario de la tienda, en lugar de leerlo de la base.</summary>
    internal Func<DateTime, bool>? EnHorario { get; init; }

    private DateTime _ultimoDeCadaHoraUtc = DateTime.MinValue;

    /// <summary>
    /// Un respaldo cada hora en el horario de la tienda (auditoría 2, A12-06): antes había uno al día y uno por corte Z, y restaurar perdía hasta
    /// un día de ventas. Sale si el último (de cualquier tipo) tiene una hora o más, y si no se intentó en la última hora (uno que falla lo dice
    /// la franja y se reintenta a la hora). Es la copia en línea de siempre: unas décimas de segundo, sin detener la venta. Con la base dañada
    /// no se hacen respaldos (saldrían dañados y la limpieza se llevaría los buenos): en su lugar, uno de rescate (D9,
    /// <see cref="Respaldos.HacerRescate"/>), con lo que se venda mientras el dueño restaura. Lo llama <see cref="RespaldoDiario"/> cada cuarto
    /// de hora.
    /// </summary>
    public void CadaHoraSiToca()
    {
        if (!Activo)
            return;
        var ahoraUtc = AhoraUtc();
        if (Reciente(_ultimoDeCadaHoraUtc, ahoraUtc))
            return;
        var danada = Revision is { BaseDanada: true };
        try
        {
            if ((danada ? Respaldos.UltimoRescate(CarpetaDeRescate) : Respaldos.Ultima(carpeta)) is { } ultimo && Reciente(File.GetLastWriteTimeUtc(ultimo), ahoraUtc))
                return;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // No se pudo ver cuál es el último: se intenta la copia, que dice lo que pase.
        }
        var local = HoraMexico.ALocal(ahoraUtc);
        if (!EnElHorario(local))
            return;
        _ultimoDeCadaHoraUtc = ahoraUtc;
        if (danada)
            HacerRescate(local);
        else
            Hacer(hora => $"{Respaldos.CadaHora}-{hora:HHmm}", "de cada hora");
    }

    /// <summary>De hace menos de una hora (una hora del futuro, con el reloj de la PC atrasado después, no cuenta como reciente).</summary>
    private static bool Reciente(DateTime desdeUtc, DateTime ahoraUtc) => ahoraUtc - desdeUtc is var paso && paso >= TimeSpan.Zero && paso < CadaHora;

    /// <summary>
    /// En el horario de la tienda (Configuración › Tienda), o en la hora después del cierre: lo que se vende al cerrar también se respalda (el
    /// corte Z hace el suyo). Si no se puede leer (la base dañada), sí: es lo seguro.
    /// </summary>
    private bool EnElHorario(DateTime local)
    {
        if (EnHorario is { } enHorario)
            return enHorario(local);
        return HorarioDeLaTienda() is not { } configuracion || !configuracion.FueraDeHorario(local) || !configuracion.FueraDeHorario(local.AddHours(-1));
    }

    /// <summary>
    /// El horario de la tienda de esta instalación (Configuración › Tienda; el de fábrica si no se ha puesto). Vacío si no se puede leer.
    /// También lo usa la copia en la nube (auditoría 2, D8), para saber cuándo ya cerró el día.
    /// </summary>
    public PapeleriaPos.Nucleo.Configuracion.ConfiguracionSucursal? HorarioDeLaTienda()
    {
        try
        {
            using var db = new PosDbContext(BaseDeDatos.Opciones(cadenaConexion));
            return IdentidadDeLaInstalacion.SucursalAsync(db).GetAwaiter().GetResult() is { } sucursal
                ? AlertasTelegram.Configuracion(db, sucursal)
                : new PapeleriaPos.Nucleo.Configuracion.ConfiguracionSucursal();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            log.LogDebug(ex, "No se pudo leer el horario de la tienda.");
            return null;
        }
    }

    private void HacerRescate(DateTime local)
    {
        try
        {
            if (NoCabeLaCopia() is { } noCabe)
                throw new CopiaNoCabeException(noCabe);
            string ruta;
            lock (_candado)
                ruta = Respaldos.HacerRescate(cadenaConexion, CarpetaDeRescate, local);
            log.LogWarning("La base está dañada y no se hacen respaldos: copia de rescate en {Ruta} ({Tamano}). Con ella se saca después lo que se "
                + "vendió mientras tanto (PapeleriaPos.Servicio.exe rescatar).", ruta, EnvioVentasEleventa.Tamano(ruta));
            Respaldos.PodarRescate(CarpetaDeRescate, DateOnly.FromDateTime(local), dias, ruta);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            log.LogError(ex, "No se pudo hacer la copia de rescate de la base dañada en {Carpeta}.", CarpetaDeRescate);
        }
    }

    /// <summary>
    /// Lo que se apartó y ya no hace falta (auditoría 2, A12-09 b): las bases de antes de restaurar o de mudar, y los de rescate, de hace los días
    /// de historia o más (<see cref="Respaldos.LimpiarApartadas"/>, <see cref="Respaldos.PodarRescate"/>). Cada hora, con la del día.
    /// </summary>
    private void LimpiarLoApartado()
    {
        var hoy = HoyLocal;
        try
        {
            if (CarpetaDeLaBase is { } deLaBase && Respaldos.LimpiarApartadas(deLaBase, hoy, dias) is { Count: > 0 } borradas)
                log.LogInformation("Se borraron {Borradas}, de hace {Dias} días o más (Respaldos:Dias, nunca menos de {Minimo}).", string.Join(", ", borradas),
                    Math.Max(dias, Respaldos.DiasMinimosDeLoApartado), Respaldos.DiasMinimosDeLoApartado);
            if (Respaldos.PodarRescate(CarpetaDeRescate, hoy, dias) is > 0 and var rescates)
                log.LogInformation("Se borraron {Rescates} copias de rescate viejas de {Carpeta}.", rescates, CarpetaDeRescate);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            log.LogWarning(ex, "No se pudo limpiar lo apartado (bases de antes de restaurar o de mudar, copias de rescate).");
        }
    }

    // ── La segunda carpeta (auditoría 2, A12-04; revisiones del #326 y del #329) ──

    private readonly Lock _candadoSegunda = new();

    /// <summary>La última copia que hizo este servicio: la que va a la segunda carpeta (no la más reciente por hora, que con el reloj adelantado una vez se quedaría meses).</summary>
    private volatile string? _ultimaHecha;

    /// <summary>La que falta llevar a la segunda carpeta, y la copia que la lleva (una a la vez).</summary>
    private string? _pendiente;
    private Task? _copiando;
    private DateTime _copiandoDesdeUtc;

    /// <summary>
    /// El respaldo de aquí que la copia a la segunda carpeta tiene abierto, y cómo avisarle que ya no sirve (<see cref="SoltarLaLecturaDe"/>).
    /// </summary>
    private sealed record Lectura(string Ruta, CancellationTokenSource Soltar);

    private Lectura? _lectura;

    /// <summary>El servicio se detiene: la copia en curso se corta y deja todo limpio (<see cref="DetenerLaSegundaCopia"/>).</summary>
    private readonly CancellationTokenSource _detener = new();

    /// <summary>Lo más que espera una copia a la segunda carpeta: una USB que falla o una carpeta de red que se atora no la dejan para siempre.</summary>
    internal TimeSpan LimiteDeLaCopia { get; init; } = TimeSpan.FromMinutes(30);

    /// <summary>Para las pruebas: cómo se cambia de nombre al poner un respaldo (<see cref="Respaldos.Poner"/>), para detenerlo o hacerlo fallar.</summary>
    internal Action<string, string, bool>? Mover { get; init; }

    /// <summary>Para las pruebas: se llama con el respaldo ya abierto y el primer pedazo ya copiado (para detener ahí la copia).</summary>
    internal Func<CancellationToken, Task>? AlLeerParaLaSegunda { get; set; }

    /// <summary>
    /// Para las pruebas: se llama justo antes del último vaciado de la copia al disco, que no se puede cortar (para atorarla ahí, como una
    /// carpeta de red o una USB colgada).
    /// </summary>
    internal Action? AntesDeVaciar { get; set; }

    /// <summary>Para las pruebas: se llama con la copia ya escrita, antes de leerla de vuelta (para cambiarla ahí).</summary>
    internal Action<string>? AntesDeReleer { get; set; }

    /// <summary>
    /// La copia fuera del disco de la base (auditoría 2, A12-04): si hay segunda carpeta, le lleva el último respaldo que se hizo, si no lo
    /// tiene. Se llama justo después de cada respaldo (el del día, el del corte Z, «Respaldar ahora», el de al restaurar) y cada hora
    /// (<see cref="RespaldoDiario"/>), que reintenta. Con la base dañada no se hacen respaldos: lleva el de antes del apagón, que también
    /// debe salir del disco sospechoso. Corre en segundo plano, una a la vez, con su límite de tiempo: nunca detiene el corte Z ni el ciclo de
    /// cada hora. Nunca lanza: lo que falle lo dice la franja. Devuelve la copia en curso (las pruebas la esperan).
    /// </summary>
    public Task SegundaCopiaSiFalta()
    {
        if (!Activo || Opciones.SegundaCarpeta is not { } segunda)
            return Task.CompletedTask;
        string? origen;
        try
        {
            // Recién arrancado, hasta el primer respaldo de este servicio (a lo más el del día), va el más reciente por hora de escritura: la
            // misma regla que la limpieza y la lista (revisión del #329). Si quedó uno «del futuro», es ese el que se lleva en ese rato.
            origen = Revision is { BaseDanada: true } revision ? revision.Respaldo : _ultimaHecha ?? Respaldos.Ultima(carpeta);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _segundaFallida = new("No se pudo copiar el respaldo a la segunda carpeta: avisa al dueño.",
                $"No se pudo ver cuál respaldo llevar a la segunda carpeta {segunda}: {ex.Message}");
            log.LogError(ex, "No se pudo ver cuál respaldo llevar a la segunda carpeta {Segunda}.", segunda);
            return Task.CompletedTask;
        }
        if (origen is null)
            return Task.CompletedTask;
        lock (_candadoSegunda)
        {
            _pendiente = origen;
            if (_copiando is { } enCurso)
            {
                if (DateTime.UtcNow - _copiandoDesdeUtc > LimiteDeLaCopia)
                    _segundaFallida = new($"La copia a la segunda carpeta lleva más de {LimiteDeLaCopia.TotalMinutes:0} minutos: avisa al dueño.",
                        $"La copia a la segunda carpeta {segunda} lleva más de {LimiteDeLaCopia.TotalMinutes:0} minutos sin terminar.");
                return enCurso;
            }
            // Desde ya: si la siguiente llamada llega antes de que la copia tome lo pendiente, no se compara con la hora de una copia vieja.
            _copiandoDesdeUtc = DateTime.UtcNow;
            return _copiando = Task.Run(CopiarLoPendienteAsync);
        }
    }

    /// <summary>
    /// El servicio se detiene: corta la copia en curso (borra su temporal) y no empieza otra. Al volver a arrancar, la del último respaldo
    /// se vuelve a hacer entera. Devuelve la copia en curso, para esperarla un momento.
    /// </summary>
    public Task DetenerLaSegundaCopia()
    {
        _detener.Cancel();
        lock (_candadoSegunda)
            return _copiando ?? Task.CompletedTask;
    }

    /// <summary>
    /// Uno tras otro, lo pendiente. Lo que truene en una copia lo dice la franja, y la siguiente se puede empezar: <see cref="_copiando"/>
    /// se quita siempre (revisión del #329: con un error que no se esperaba se quedaba puesto, y ya no se copiaba nada hasta reiniciar).
    /// </summary>
    private async Task CopiarLoPendienteAsync()
    {
        var termino = false;
        try
        {
            while (true)
            {
                string origen;
                lock (_candadoSegunda)
                {
                    if (_pendiente is null || _detener.IsCancellationRequested)
                    {
                        _copiando = null;
                        termino = true;
                        return;
                    }
                    origen = _pendiente;
                    _pendiente = null;
                    _copiandoDesdeUtc = DateTime.UtcNow;
                }
                try
                {
                    await CopiarALaSegundaAsync(origen);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    _segundaFallida = new("No se pudo copiar el respaldo a la segunda carpeta: avisa al dueño.",
                        $"No se pudo copiar el respaldo a la segunda carpeta {Opciones.SegundaCarpeta}: {ex.Message}");
                    log.LogError(ex, "No se pudo copiar el respaldo {Origen} a la segunda carpeta.", origen);
                }
            }
        }
        finally
        {
            if (!termino)
            {
                lock (_candadoSegunda)
                    _copiando = null;
            }
        }
    }

    /// <summary>
    /// Un respaldo nuevo va a tomar el nombre de <paramref name="destino"/> (dos del mismo minuto se llaman igual): si la copia a la segunda
    /// carpeta lo está leyendo, se le avisa que se corte, porque enseguida se lleva el nuevo. No se le espera (revisión del #329, tercera
    /// vuelta): el respaldo de aquí nunca depende de la segunda carpeta. El de antes se aparta aunque la copia lo tenga abierto
    /// (<c>Respaldos.Poner</c>), y si la copia no alcanza a cortarse (su último vaciado al disco no se puede cortar), termina con el de antes
    /// y la siguiente vuelta ve que no es el mismo (<see cref="YaLaTiene"/>) y lleva el nuevo.
    /// </summary>
    private void SoltarLaLecturaDe(string destino)
    {
        Lectura? lectura;
        lock (_candadoSegunda)
            lectura = _lectura is { } esta && string.Equals(Path.GetFullPath(esta.Ruta), Path.GetFullPath(destino), StringComparison.OrdinalIgnoreCase) ? esta : null;
        try
        {
            // Fuera del candado: cortarla puede correr ahí mismo lo que sigue de la copia.
            lectura?.Soltar.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Ya había terminado.
        }
    }

    private async Task CopiarALaSegundaAsync(string origen)
    {
        var segunda = Opciones.SegundaCarpeta!;
        string? temporal = null;
        using var limite = new CancellationTokenSource(LimiteDeLaCopia);
        using var alto = CancellationTokenSource.CreateLinkedTokenSource(limite.Token, _detener.Token);
        try
        {
            // Nunca se crea: si falta la USB de los respaldos y la de un cliente toma su letra, no se le copia la base (revisión del #326). Una
            // carpeta con el mismo nombre en otro aparato sí cuenta: no hay un archivo que diga cuál es la buena (aceptado en la revisión del #329).
            if (!Directory.Exists(segunda))
                throw new DirectoryNotFoundException($"No se encuentra la carpeta {segunda} (no se crea sola: si es una USB, conéctala).");
            var suya = Path.Combine(segunda, Subcarpeta());
            Directory.CreateDirectory(suya);
            var datos = new FileInfo(origen);
            var destino = Path.Combine(suya, datos.Name);
            if (!await YaLaTieneAsync(datos, destino, alto.Token))
            {
                // Primero lo vencido: en una USB chica, puede que así ya quepa.
                PodarSegunda(suya, null);
                // En el disco de la base (una carpeta de Drive en C:), el mismo margen que guardan los respaldos de aquí (revisión del #329): la
                // copia no debe dejar sin espacio a la venta.
                var mismoDisco = CarpetaDeLaBase is { } deLaBase && MismoDisco(suya, deLaBase);
                var necesario = mismoDisco ? RestauracionDeRespaldos.EspacioNecesario(datos.Length) : datos.Length + datos.Length / 10;
                if (Disco?.Libre(suya) is { } libre && libre < necesario)
                    throw new CopiaNoCabeException($"no cabe: hacen falta {RespaldoDto.TamanoDe(necesario)} libres y hay {RespaldoDto.TamanoDe(libre)}"
                        + (mismoDisco ? " (está en el disco de la base: se deja el mismo margen que para los respaldos de aquí)." : "."));
                var inicio = System.Diagnostics.Stopwatch.GetTimestamp();
                temporal = destino + ".tmp";
                var huella = await CopiarConLecturaAsync(origen, temporal, alto.Token);
                AntesDeReleer?.Invoke(temporal);
                // Lo que quedó escrito, leído de vuelta y comparado con lo que se leyó del respaldo (revisión del #326). Con lo que se sabe
                // (revisión del #329): se lee como cualquier archivo, así que en un disco local o una USB lo puede dar la memoria de Windows y no
                // el aparato. Atrapa un archivo que otro programa cambió o cortó entre escribir y renombrar (la nube, un antivirus) y un error de
                // escritura que Windows sí dijo; no prueba que la USB guardó bien cada sector.
                var leida = await HuellaAsync(temporal, alto.Token);
                if (!huella.AsSpan().SequenceEqual(leida))
                    throw new IOException("La copia no quedó igual al respaldo (se leyó de vuelta y no cuadra).");
                Respaldos.Renombrar(temporal, destino);
                temporal = null;
                // Con la hora del respaldo: la más reciente de allá es la misma que la de aquí.
                File.SetLastWriteTimeUtc(destino, datos.LastWriteTimeUtc);
                Llevada(datos, destino);
                log.LogInformation("Copia del respaldo en la segunda carpeta: {Destino} ({Tamano}, en {Tardo}).", destino, EnvioVentasEleventa.Tamano(destino),
                    EnvioVentasEleventa.Milisegundos(System.Diagnostics.Stopwatch.GetElapsedTime(inicio)));
            }
            _segundaFallida = null;
            PodarSegunda(suya, destino);
        }
        catch (OperationCanceledException) when (!limite.IsCancellationRequested)
        {
            if (temporal is not null)
                BorrarSiSePuede(temporal);
            // No es una falla: o el servicio se detiene (al arrancar se vuelve a copiar), o un respaldo nuevo toma el mismo nombre (y es el que
            // se lleva enseguida).
            if (_detener.IsCancellationRequested)
                log.LogInformation("El servicio se detiene a media copia de {Origen} a la segunda carpeta: se vuelve a copiar al arrancar.", origen);
            else
                log.LogInformation("Un respaldo nuevo tomó el nombre de {Origen} mientras se copiaba a la segunda carpeta: se lleva el nuevo.", origen);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (temporal is not null)
                BorrarSiSePuede(temporal);
            var porque = ex is OperationCanceledException ? $"tardó más de {LimiteDeLaCopia.TotalMinutes:0} minutos" : ex.Message;
            _segundaFallida = new($"No se pudo copiar el respaldo a la segunda carpeta: avisa al dueño. {UltimaEnLaSegunda(segunda)}",
                $"No se pudo copiar el respaldo a la segunda carpeta {segunda}: {porque}");
            log.LogError(ex, "No se pudo copiar el respaldo {Origen} a la segunda carpeta {Segunda}.", origen, segunda);
        }
    }

    /// <summary>Si las dos rutas están en el mismo disco (la misma letra en Windows).</summary>
    private static bool MismoDisco(string una, string otra) =>
        string.Equals(Path.GetPathRoot(Path.GetFullPath(una)), Path.GetPathRoot(Path.GetFullPath(otra)), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// La última que llevó este servicio: de qué respaldo (su hora exacta) y cómo quedó allá (largo y hora, como los da esa carpeta).
    /// </summary>
    private sealed record LaLlevada(string Destino, long Largo, DateTime HoraDelRespaldo, DateTime HoraAlla);

    private LaLlevada? _llevada;

    private void Llevada(FileInfo origen, string destino)
    {
        var alla = new FileInfo(destino);
        _llevada = new(Path.GetFullPath(destino), alla.Length, origen.LastWriteTimeUtc, alla.LastWriteTimeUtc);
    }

    /// <summary>
    /// Si la segunda carpeta ya tiene este respaldo (revisión del #329, tercera vuelta). Antes bastaba el mismo largo y una hora a menos de 2
    /// segundos: con una base chica, el segundo de dos respaldos del mismo minuto cumplía las dos cosas y no se llevaba. Ahora:
    /// <list type="bullet">
    /// <item>si este servicio la llevó: la hora exacta del respaldo es la misma, y allá nadie la cambió;</item>
    /// <item>si no (recién arrancado): con la misma hora exacta allá, sí; si allá la hora no es exacta (una USB con FAT32 o una carpeta de la
    /// nube la redondean), se compara la huella de las dos, una vez por arranque.</item>
    /// </list>
    /// </summary>
    private async Task<bool> YaLaTieneAsync(FileInfo origen, string destino, CancellationToken ct)
    {
        var copia = new FileInfo(destino);
        if (!copia.Exists || copia.Length != origen.Length)
            return false;
        if (_llevada is { } llevada && string.Equals(llevada.Destino, Path.GetFullPath(destino), StringComparison.OrdinalIgnoreCase))
            return llevada.HoraDelRespaldo == origen.LastWriteTimeUtc && llevada.Largo == copia.Length && llevada.HoraAlla == copia.LastWriteTimeUtc;
        if (copia.LastWriteTimeUtc != origen.LastWriteTimeUtc)
        {
            var aqui = await HuellaAsync(origen.FullName, ct, FileShare.Read | FileShare.Delete);
            var alla = await HuellaAsync(destino, ct);
            if (!aqui.AsSpan().SequenceEqual(alla))
                return false;
        }
        Llevada(origen, destino);
        return true;
    }

    /// <summary>
    /// La copia, con la huella de lo que se leyó. El respaldo se abre dejando que lo borren o lo cambien de nombre (revisión del #329): ni la
    /// limpieza de aquí ni un respaldo nuevo con su mismo nombre chocan con la copia, que se corta si ese llega (<see cref="SoltarLaLecturaDe"/>).
    /// </summary>
    private async Task<byte[]> CopiarConLecturaAsync(string origen, string destino, CancellationToken ct)
    {
        var lectura = new Lectura(origen, CancellationTokenSource.CreateLinkedTokenSource(ct));
        lock (_candadoSegunda)
            _lectura = lectura;
        try
        {
            var soltar = lectura.Soltar.Token;
            using var huella = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
            var bufer = new byte[1 << 20];
            await using (var leer = new FileStream(origen, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 1 << 16,
                FileOptions.Asynchronous | FileOptions.SequentialScan))
            await using (var escribir = new FileStream(destino, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, FileOptions.Asynchronous))
            {
                var primero = true;
                int leidos;
                while ((leidos = await leer.ReadAsync(bufer, soltar)) > 0)
                {
                    huella.AppendData(bufer, 0, leidos);
                    await escribir.WriteAsync(bufer.AsMemory(0, leidos), soltar);
                    if (primero && AlLeerParaLaSegunda is { } alLeer)
                        await alLeer(soltar);
                    primero = false;
                }
                AntesDeVaciar?.Invoke();
                escribir.Flush(flushToDisk: true);
            }
            return huella.GetHashAndReset();
        }
        finally
        {
            lock (_candadoSegunda)
            {
                _lectura = null;
                lectura.Soltar.Dispose();
            }
        }
    }

    private static async Task<byte[]> HuellaAsync(string archivo, CancellationToken ct, FileShare compartir = FileShare.Read)
    {
        await using var leer = new FileStream(archivo, FileMode.Open, FileAccess.Read, compartir, 1 << 16, FileOptions.Asynchronous | FileOptions.SequentialScan);
        return await System.Security.Cryptography.SHA256.HashDataAsync(leer, ct);
    }

    /// <summary>
    /// La limpieza de la subcarpeta de esta caja principal, con sus días y su tope; la de otra caja que use la misma carpeta no se toca. No
    /// se poda mientras la franja diga «No se borra ningún respaldo» (la última copia no pasó la revisión), ni con la base dañada.
    /// </summary>
    private void PodarSegunda(string suya, string? recienHecha)
    {
        if (_noBorrar || NoSeHacenPorque is not null)
            return;
        try
        {
            var hoy = DateOnly.FromDateTime(HoraMexico.ALocal(DateTime.UtcNow));
            var limpieza = Respaldos.Podar(suya, hoy, dias, Opciones.TopeSegunda, recienHecha);
            if (limpieza.Borradas > 0)
                log.LogInformation("Se borraron {Borradas} respaldos viejos de la segunda carpeta {Carpeta} ({PorElTope} por el tope).", limpieza.Borradas, suya,
                    limpieza.PorElTope);
            if (MenosDias(limpieza, hoy, Opciones.TopeSegunda, "Respaldos:SegundaTopeGb") is { } menos)
                log.LogWarning("En la segunda carpeta: {Aviso}", menos);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            log.LogWarning(ex, "No se pudieron borrar los respaldos viejos de la segunda carpeta {Carpeta}.", suya);
        }
    }

    private string? _subcarpeta;

    /// <summary>
    /// Dónde se guarda la subcarpeta de esta caja principal (revisión del #329), junto a la base y fuera de ella: así no cambia sola si
    /// después la base no se puede leer (una base dañada, justo cuando hay que llevar el respaldo de antes del apagón).
    /// </summary>
    public const string ArchivoDeLaSubcarpeta = "respaldos-subcarpeta.txt";

    /// <summary>
    /// Lo más largo que puede ser el nombre de la subcarpeta, el que se escribe y el que se lee (revisión del #329, tercera vuelta: se
    /// escribían hasta 49 y se leían 40, y con el nombre de una sucursal largo, lo guardado nunca se usaba).
    /// </summary>
    internal const int LargoDeLaSubcarpeta = 40;

    /// <summary>
    /// La subcarpeta de esta caja principal en la segunda carpeta (revisión del #326): el dueño eligió la misma nube para las dos tiendas,
    /// y con los mismos nombres de archivo una se llevaba o se saltaba los de la otra. Lleva el nombre de la sucursal y el principio de su
    /// Id (no cambia si se cambia el nombre). La primera vez que se sabe, se guarda en <see cref="ArchivoDeLaSubcarpeta"/>, y de ahí en
    /// adelante se usa esa (revisión del #329). Sin sucursal todavía (o si nunca se pudo leer la base), el nombre de la PC, sin guardarlo:
    /// cuando haya sucursal, cambia, y la subcarpeta vieja se queda sin podar (lo dice la plantilla de servicio.json).
    /// </summary>
    public string Subcarpeta()
    {
        if (_subcarpeta is { } ya)
            return ya;
        var guardada = CarpetaDeLaBase is { } deLaBase ? Path.Combine(deLaBase, ArchivoDeLaSubcarpeta) : null;
        try
        {
            if (guardada is not null && File.Exists(guardada) && File.ReadAllText(guardada).Trim() is { Length: > 0 } leida
                && ParaCarpeta(leida, "", LargoDeLaSubcarpeta) == leida)
                return _subcarpeta = leida;
            if (guardada is not null && File.Exists(guardada))
                log.LogWarning("{Archivo} no tiene un nombre de subcarpeta que sirva: se vuelve a sacar de la base.", guardada);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.LogWarning(ex, "No se pudo leer {Archivo}: se lee la sucursal de la base.", guardada);
        }
        try
        {
            using var db = new PosDbContext(BaseDeDatos.Opciones(cadenaConexion));
            if (IdentidadDeLaInstalacion.SucursalAsync(db).GetAwaiter().GetResult() is { } id)
            {
                var nombre = db.Sucursales.AsNoTracking().Where(s => s.Id == id).Select(s => s.Nombre).FirstOrDefault();
                _subcarpeta = $"{ParaCarpeta(nombre, "sucursal", LargoDeLaSubcarpeta - 9)}-{id.ToString("N")[..8]}";
                if (guardada is not null)
                    GuardarSubcarpeta(guardada, _subcarpeta);
                return _subcarpeta;
            }
        }
        catch (Exception ex) when (ex is SqliteException or InvalidOperationException)
        {
            log.LogWarning(ex, "No se pudo leer la sucursal para la subcarpeta de la segunda carpeta: va en la del nombre de la PC.");
        }
        return $"pc-{ParaCarpeta(Environment.MachineName, "caja-principal", LargoDeLaSubcarpeta - 3)}";
    }

    private void GuardarSubcarpeta(string archivo, string subcarpeta)
    {
        try
        {
            File.WriteAllText(archivo + ".tmp", subcarpeta);
            File.Move(archivo + ".tmp", archivo, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.LogWarning(ex, "No se pudo guardar la subcarpeta de la segunda carpeta en {Archivo}: se vuelve a intentar al arrancar.", archivo);
        }
    }

    /// <summary>
    /// Un nombre que sirve de carpeta en Windows y en la nube: letras, números y guiones, de a lo más <paramref name="largo"/> letras. Cortado,
    /// tampoco termina en guion: con el principio del Id quedaría «--», y al leerlo de vuelta no sería el mismo.
    /// </summary>
    private static string ParaCarpeta(string? nombre, string siNoHay, int largo)
    {
        var limpio = new string((nombre ?? "").Trim().Select(c => char.IsLetterOrDigit(c) ? c : '-').ToArray()).Trim('-');
        while (limpio.Contains("--", StringComparison.Ordinal))
            limpio = limpio.Replace("--", "-", StringComparison.Ordinal);
        limpio = limpio[..Math.Min(limpio.Length, largo)].TrimEnd('-');
        return limpio.Length == 0 ? siNoHay : limpio;
    }

    private string UltimaEnLaSegunda(string segunda)
    {
        try
        {
            if (!Directory.Exists(segunda))
                return "No se encuentra la carpeta.";
            var suya = Path.Combine(segunda, Subcarpeta());
            return Respaldos.Ultima(suya) is { } ultima
                ? $"La última que tiene es del {HoraMexico.ALocal(File.GetLastWriteTimeUtc(ultima)).ToString("dd/MM 'a las' HH:mm", System.Globalization.CultureInfo.InvariantCulture)}."
                : "No tiene ninguna.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return "No se pudo ver qué tiene.";
        }
    }

    private void BorrarSiSePuede(string archivo)
    {
        try
        {
            File.Delete(archivo);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.LogWarning(ex, "No se pudo borrar {Archivo}: se reemplaza en la siguiente copia.", archivo);
        }
    }

    /// <summary>El día (de México) en que ya se quitó lo de los clientes (<see cref="QuitarLoDeLosClientesSiToca"/>); en memoria.</summary>
    private DateOnly? _quitadoElDia;

    /// <summary>
    /// Una vez al día, antes de la copia: lo de los clientes en lo impreso hace más de <see cref="DiasDeMiniaturas"/> días ya no va en ella
    /// (la miniatura y, desde la auditoría 2, A6-15, el nombre del documento), y lo que ya estaba suelto en el archivo de antes de que lo
    /// borrado quedara en ceros, una vez (A6-14, <see cref="PaginasLibres"/>). Al arrancar se vuelve a revisar: lo ya quitado no se toca.
    /// </summary>
    private void QuitarLoDeLosClientesSiToca()
    {
        if (Revision is { BaseDanada: true } || _quitadoElDia == HoyLocal)
            return;
        _quitadoElDia = HoyLocal;
        var antesUtc = AhoraUtc().AddDays(-DiasDeMiniaturas);
        try
        {
            using var db = new PosDbContext(BaseDeDatos.Opciones(cadenaConexion));
            var quitadas = ImpresionesDelPos.QuitarMiniaturasViejas(db, antesUtc);
            if (quitadas > 0)
                log.LogInformation("Se quitaron {Quitadas} miniaturas de impresiones cobradas hace más de {Dias} días.", quitadas, DiasDeMiniaturas);
            var nombres = ImpresionesDelPos.QuitarNombresViejos(db, antesUtc);
            if (nombres > 0)
                log.LogInformation("Se quitó el nombre del documento de {Nombres} impresiones cobradas hace más de {Dias} días.", nombres, DiasDeMiniaturas);
            if (PaginasLibres.PonerEnCeros(db) is > 0 and var paginas)
                log.LogInformation("Se pusieron en ceros {Paginas} páginas libres de la base (lo borrado antes de esta versión).", paginas);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Se reintenta al día siguiente (o al arrancar otra vez), y la copia no depende de esto (revisión del #329: ningún error de aquí
            // la detiene).
            log.LogWarning(ex, "No se pudo quitar lo viejo de los clientes en las impresiones.");
        }
    }
}

/// <summary>La copia no se empezó: no cabe en el disco.</summary>
public sealed class CopiaNoCabeException(string mensaje) : IOException(mensaje);

/// <summary>
/// Cuántas preguntas por UDP contesta el servicio: a lo más <see cref="PorEquipo"/> por segundo a cada IP y
/// <see cref="EnTotal"/> por segundo entre todas. Así quien pregunta sin parar (o con IP falsas) no deja sin respuesta a las cajas
/// de verdad, que preguntan una vez cada tanto. Lo usa un solo hilo (el que recibe).
/// </summary>
public sealed class LimiteDeRespuestas(int porEquipo = LimiteDeRespuestas.PorEquipo, int enTotal = LimiteDeRespuestas.EnTotal)
{
    public const int PorEquipo = 5;
    public const int EnTotal = 200;

    private readonly Dictionary<IPAddress, int> _deCadaUno = [];
    private long _segundo = long.MinValue;
    private int _total;

    /// <summary>Si se le contesta a <paramref name="quien"/> en este segundo (de un reloj que solo avanza).</summary>
    public bool Contestar(IPAddress quien, long segundo)
    {
        if (segundo != _segundo)
        {
            (_segundo, _total) = (segundo, 0);
            _deCadaUno.Clear();
        }
        if (_total >= enTotal)
            return false;
        var suyas = _deCadaUno.GetValueOrDefault(quien);
        if (suyas >= porEquipo)
            return false;
        _deCadaUno[quien] = suyas + 1;
        _total++;
        return true;
    }
}

/// <summary>
/// Revisa cada hora si ya está la copia del día; así sale aunque la PC se prenda tarde. Después, la de la segunda carpeta, si hay
/// (auditoría 2, A12-04). Y cada cuarto de hora, si toca la de cada hora (A12-06).
/// </summary>
public sealed class RespaldoDiario : BackgroundService
{
    private readonly ServicioRespaldos _respaldos;
    private readonly ILogger<RespaldoDiario> _log;
    private readonly IServiceScopeFactory? _alcances;

    public RespaldoDiario(ServicioRespaldos respaldos, IConfiguration configuracion, ILogger<RespaldoDiario> log, IServiceScopeFactory? alcances = null)
    {
        _respaldos = respaldos;
        _log = log;
        _alcances = alcances;
        // Al crearse, antes de que arranque nada que atienda (el host crea todos sus trabajos de fondo antes de arrancar el primero).
        respaldos.Opciones = OpcionesRespaldos.De(configuracion, respaldos.Carpeta, respaldos.CarpetaDeLaBase);
        log.LogInformation("{Respaldos}", respaldos.Opciones.Resumen(respaldos.Carpeta, respaldos.Dias));
        if (respaldos.Opciones.Problema is { } problema)
            log.LogWarning("Lo de los respaldos en servicio.json que no sirve: {Problema}", problema);
    }

    /// <summary>Cada cuánto se revisa si toca el de cada hora (auditoría 2, A12-06): sale a más tardar un cuarto de hora después de cumplirla.</summary>
    internal static readonly TimeSpan Revisar = TimeSpan.FromMinutes(15);

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var reloj = new PeriodicTimer(Revisar);
        long? ultimaVuelta = null;
        do
        {
            // Un error que nadie esperaba no detiene el ciclo: sin él, ya no habría respaldo diario hasta que el servicio reiniciara.
            try
            {
                // La del día y la de la segunda carpeta, cada hora como siempre (un respaldo que falla se reintenta a la hora).
                var tocaHora = ultimaVuelta is not { } vuelta
                    || System.Diagnostics.Stopwatch.GetElapsedTime(vuelta) >= ServicioRespaldos.CadaHora - TimeSpan.FromMinutes(1);
                if (tocaHora)
                {
                    ultimaVuelta = System.Diagnostics.Stopwatch.GetTimestamp();
                    await Task.Run(_respaldos.DiarioSiFalta, ct);
                    // La de la segunda carpeta va sola: el ciclo no la espera.
                    _ = _respaldos.SegundaCopiaSiFalta();
                }
                // El de cada hora en el horario de la tienda, o el de rescate con la base dañada.
                await Task.Run(_respaldos.CadaHoraSiToca, ct);
                if (tocaHora)
                    await MantenerAsync(ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _log.LogError(ex, "Falló la revisión de cada hora de los respaldos: se vuelve a intentar en una hora.");
            }
        }
        while (await reloj.WaitForNextTickAsync(ct));
    }

    private async Task MantenerAsync(CancellationToken ct)
    {
        if (_alcances is null)
            return;
        await using var alcance = _alcances.CreateAsyncScope();
        var db = alcance.ServiceProvider.GetRequiredService<PosDbContext>();
        await BaseDeDatos.MantenerAsync(db, ct);
        if (alcance.ServiceProvider.GetService<CatalogoEnMemoria>() is { } catalogo)
            await catalogo.MantenerLoMasVendidoAsync(db, ct);
        if (GC.GetTotalMemory(forceFullCollection: false) >= 128L * 1024 * 1024)
            Excel.LibroExcel.SoltarObjetosGrandes();
    }

    /// <summary>
    /// Al detenerse el servicio, la copia a la segunda carpeta que vaya en camino se corta y borra su temporal (revisión del #329); al
    /// arrancar se vuelve a hacer. Si Windows se apaga segundos después del corte Z, la copia de ese respaldo se corta así y sale al volver a
    /// prender (aceptado en la revisión del #329).
    /// </summary>
    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        var copia = _respaldos.DetenerLaSegundaCopia();
        try
        {
            await copia.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
        }
        catch (Exception ex) when (ex is TimeoutException or OperationCanceledException)
        {
            _log.LogWarning("La copia a la segunda carpeta no terminó de detenerse; su temporal se reemplaza en la siguiente copia.");
        }
        await base.StopAsync(cancellationToken);
    }
}

/// <summary>
/// Contesta a las cajas que buscan al servicio en la red (<see cref="Descubrimiento"/>): solo a las de la red de la tienda (la
/// misma red que alguna tarjeta de cable o Wi-Fi de esta PC; el firewall, además, solo abre el puerto para la red local), y solo
/// con su puerto. Contestar no prueba nada: la caja le pide después al servicio que pruebe quién es, con la huella de su llave.
/// Prendido solo en el servicio de la caja principal (Descubrimiento:Activo; apagado en el de la prueba y en desarrollo).
/// </summary>
public sealed class DescubrimientoEnRed(IServer servidor, RedLocalDelServicio redLocal, ILogger<DescubrimientoEnRed> log) : BackgroundService
{

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        UdpClient udp;
        try
        {
            udp = new UdpClient(new IPEndPoint(IPAddress.Any, Descubrimiento.Puerto));
            // En Windows, un «puerto inalcanzable» (ICMP) de una caja que ya cerró su búsqueda no corta la recepción.
            Descubrimiento.SinCortesPorIcmp(udp.Client);
        }
        catch (SocketException ex)
        {
            log.LogWarning(ex, "No se pudo escuchar en el puerto {Puerto}: las cajas tendrán que usar la IP fija.", Descubrimiento.Puerto);
            return;
        }

        using (udp)
        {
            var limite = new LimiteDeRespuestas();
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    var recibido = await udp.ReceiveAsync(ct);
                    if (!Descubrimiento.EsPregunta(recibido.Buffer) || PuertoHttp() is not { } puerto || !redLocal.EsDeLaRedLocal(recibido.RemoteEndPoint.Address))
                        continue;
                    if (limite.Contestar(recibido.RemoteEndPoint.Address, Environment.TickCount64 / 1000))
                        await udp.SendAsync(Descubrimiento.ArmarRespuesta(puerto), recibido.RemoteEndPoint, ct);
                }
                catch (SocketException ex)
                {
                    log.LogWarning(ex, "Falló una respuesta de descubrimiento.");
                }
            }
        }
    }

    private int? PuertoHttp() =>
        servidor.Features.Get<IServerAddressesFeature>()?.Addresses
            .Select(a => Uri.TryCreate(a.Replace("*", "localhost").Replace("+", "localhost"), UriKind.Absolute, out var u) ? u.Port : (int?)null)
            .FirstOrDefault(p => p is not null);
}
