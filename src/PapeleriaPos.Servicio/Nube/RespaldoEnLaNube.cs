using System.Globalization;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using PapeleriaPos.Datos;
using PapeleriaPos.Nucleo;

namespace PapeleriaPos.Servicio.Nube;

/// <summary>
/// La copia en la nube (auditoría 2, D8, opción A con el OK del dueño): una vez al día sube a Google Drive la última copia del día, comprimida y
/// cifrada (<see cref="CopiaCifrada"/>), para que un robo, un incendio o un disco muerto no se lleven también los respaldos. Sin instalar nada:
/// el servicio habla directo con Google, con el permiso <c>drive.file</c>.
/// <list type="bullet">
/// <item>Qué sube: la última copia del último día cerrado (hoy, dos horas después del cierre de la tienda; si no, ayer). Si se juntan varios días
/// sin internet, solo la más reciente. Nunca las de rescate.</item>
/// <item>Cómo: subida reanudable; si se corta (internet, reinicio), la siguiente vuelta pregunta cuánto llegó y sigue desde ahí, con la misma
/// copia cifrada. Con freno de velocidad (Nube:MaximoKBps) para no estorbar.</item>
/// <item>Qué se queda allá: las de los últimos Nube:Dias días (30) y una por mes de los últimos Nube:Meses meses (12), y siempre las 5 más
/// recientes. Lo demás se borra para siempre (sin papelera, que contaría contra el espacio).</item>
/// <item>El aviso en las cajas: si Google ya no deja subir, si la cuenta se llenó, o si, con algo por subir, la última subida buena (o la
/// conexión, si nunca hubo) es de hace Nube:AvisarALosDias días (3) o más.</item>
/// </list>
/// Se conecta una vez con <c>PapeleriaPos.Servicio.exe nube-conectar</c> (<see cref="VerbosDeLaNube"/>); sin conectar, no hace nada ni avisa.
/// </summary>
public sealed partial class RespaldoEnLaNube : BackgroundService
{
    public const string CarpetaDeTrabajo = "nube";
    public const int MinimoQueSeQueda = 5;

    private readonly ServicioRespaldos _respaldos;
    private readonly IGuardaSecretos? _guarda;
    private readonly ClienteDeGoogle _google;
    private readonly ILogger _log;

    private volatile string? _aviso;

    public RespaldoEnLaNube(ServicioRespaldos respaldos, IConfiguration configuracion, ILogger<RespaldoEnLaNube> log)
        : this(respaldos, OperatingSystem.IsWindows() ? new DpapiDeLaMaquina() : null,
            ClienteDeGoogle.DeVerdad(TimeSpan.FromMinutes(5)), log)
    {
        Dias = Math.Max(1, configuracion.GetValue("Nube:Dias", Dias));
        Meses = Math.Max(0, configuracion.GetValue("Nube:Meses", Meses));
        AvisarALosDias = Math.Max(1, configuracion.GetValue("Nube:AvisarALosDias", AvisarALosDias));
        MaximoKBps = Math.Max(0, configuracion.GetValue("Nube:MaximoKBps", MaximoKBps));
    }

    internal RespaldoEnLaNube(ServicioRespaldos respaldos, IGuardaSecretos? guarda, ClienteDeGoogle google, ILogger log)
    {
        _respaldos = respaldos;
        _guarda = guarda;
        _google = google;
        _log = log;
        // El aviso va en la franja de las cajas con los de los respaldos (después de «Queda poco disco», como el de la segunda carpeta).
        respaldos.AvisoDeLaNube = () => _aviso;
    }

    public int Dias { get; init; } = 30;
    public int Meses { get; init; } = 12;
    public int AvisarALosDias { get; init; } = 3;
    public int MaximoKBps { get; init; } = 512;

    internal Func<DateTime> AhoraUtc { get; init; } = () => DateTime.UtcNow;

    /// <summary>Lo que dice la franja de las cajas; vacío si va bien o si la nube no está conectada.</summary>
    public string? Aviso => _aviso;

    private string CarpetaDeLaBase => _respaldos.CarpetaDeLaBase ?? _respaldos.Carpeta;

    private string Trabajo => Path.Combine(_respaldos.Carpeta, CarpetaDeTrabajo);

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        // Que primero arranque lo demás (migrar, el respaldo del día).
        await Task.Delay(TimeSpan.FromMinutes(2), ct);
        using var reloj = new PeriodicTimer(TimeSpan.FromMinutes(15));
        do
        {
            try
            {
                await SiTocaAsync(ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                _log.LogError(ex, "Falló la copia en la nube: se vuelve a intentar en un cuarto de hora.");
            }
        }
        while (await reloj.WaitForNextTickAsync(ct));
    }

    /// <summary>Una vuelta: si hay una copia por subir, la sube (o sigue la que iba a medias) y limpia lo viejo de allá.</summary>
    public async Task SiTocaAsync(CancellationToken ct)
    {
        if (_guarda is null)
            return;
        ConexionDeLaNube? conexion;
        try
        {
            conexion = ConexionDeLaNube.Leer(CarpetaDeLaBase, _guarda);
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException or InvalidDataException or System.Text.Json.JsonException)
        {
            _log.LogError(ex, "No se pudo leer la conexión de la nube ({Archivo}): hay que volver a conectarla con nube-conectar.", ConexionDeLaNube.Archivo);
            _aviso = "La copia en la nube no se pudo leer en esta PC: avisa al dueño (hay que volver a conectarla).";
            return;
        }
        if (conexion is null)
        {
            _aviso = null;
            return;
        }
        var ahoraUtc = AhoraUtc();
        var local = HoraMexico.ALocal(ahoraUtc);
        var cerrado = UltimoDiaCerrado(local);
        try
        {
            var estado = SinElRelojAdelantado(EstadoDeLaNube.Leer(CarpetaDeLaBase), cerrado, ahoraUtc);
            var porSubir = PorSubir(estado, cerrado);
            try
            {
                if (porSubir is not null || estado.AMedias is not null)
                    await SubirAsync(conexion, estado, porSubir, ahoraUtc, ct);
            }
            catch (Exception ex) when (ex is NubeSinPermisoException or NubeSinEspacioException)
            {
                _log.LogError(ex, "La copia en la nube no subió: {Problema}", ex.Message);
                // Lo guardado (con la subida a medias, si ya empezó), no lo de antes de subir.
                (EstadoDeLaNube.Leer(CarpetaDeLaBase) with
                {
                    SinPermiso = ex is NubeSinPermisoException, SinEspacio = ex is NubeSinEspacioException, UltimoError = ex.Message,
                }).Guardar(CarpetaDeLaBase);
            }
            catch (Exception ex) when (ex is NubeException or HttpRequestException or IOException or SocketException or UnauthorizedAccessException
                                           || (ex is TaskCanceledException && !ct.IsCancellationRequested))
            {
                // Sin internet, Google ocupado, la copia ocupada: se sigue en la siguiente vuelta, desde donde se quedó.
                _log.LogWarning(ex, "La copia en la nube no subió en esta vuelta: se sigue en un cuarto de hora.");
                (EstadoDeLaNube.Leer(CarpetaDeLaBase) with { UltimoError = ex.Message }).Guardar(CarpetaDeLaBase);
            }
        }
        finally
        {
            // Pase lo que pase en la vuelta (también un error que no se esperaba), el aviso se vuelve a calcular con lo guardado (revisión del #359,
            // C1): si no, se quedaría el de la vuelta de antes para siempre.
            try
            {
                var guardado = EstadoDeLaNube.Leer(CarpetaDeLaBase);
                _aviso = AvisoDe(guardado, PorSubir(guardado, cerrado) is not null || guardado.AMedias is not null, conexion, local);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _log.LogWarning(ex, "No se pudo leer cómo va la copia en la nube ({Archivo}).", EstadoDeLaNube.Archivo);
            }
        }
    }

    /// <summary>
    /// Con el reloj de la PC adelantado se sube una copia con fecha del futuro, y la última subida queda en el futuro: al corregir el reloj,
    /// nada sería «más nuevo» y no subiría nada, sin avisar (revisión del #359, C2). Una subida de un día que todavía no cierra, o de una hora
    /// que todavía no llega, no puede ser buena: se olvida el día (sube la última de un día cerrado, una vez), la hora de la última subida se
    /// toma como ahora (para contar los días del aviso) y la que iba a medias con fecha del futuro se deja.
    /// </summary>
    private EstadoDeLaNube SinElRelojAdelantado(EstadoDeLaNube estado, DateOnly cerrado, DateTime ahoraUtc)
    {
        var diaDelFuturo = estado.UltimoDia is { } dia && dia > cerrado;
        var horaDelFuturo = estado.UltimaSubidaUtc is { } hora && hora > ahoraUtc.AddHours(1);
        var aMediasDelFuturo = estado.AMedias is { } medias && medias.Dia > cerrado;
        if (!diaDelFuturo && !horaDelFuturo && !aMediasDelFuturo)
            return estado;
        _log.LogWarning("La copia en la nube tenía fechas del futuro (el {Dia}): el reloj de esta PC estuvo adelantado. Sube la última copia de un día "
            + "cerrado.", estado.UltimoDia?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? estado.AMedias?.Dia.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        estado = estado with
        {
            UltimoDia = diaDelFuturo ? null : estado.UltimoDia,
            UltimaSubidaUtc = horaDelFuturo ? ahoraUtc : estado.UltimaSubidaUtc,
            AMedias = aMediasDelFuturo ? null : estado.AMedias,
        };
        estado.Guardar(CarpetaDeLaBase);
        return estado;
    }

    /// <summary>La copia que toca subir: la más reciente de un día cerrado que todavía no se subió; vacía si no hay.</summary>
    private Respaldos.RespaldoDelDia? PorSubir(EstadoDeLaNube estado, DateOnly cerrado) =>
        Respaldos.UltimaDeCadaDia(_respaldos.Carpeta)
            .Where(r => r.Dia <= cerrado && (estado.UltimoDia is not { } ultimo || r.Dia > ultimo))
            .MaxBy(r => r.Dia);

    /// <summary>Hoy, si ya pasaron dos horas del cierre de la tienda (ya salió el último de cada hora); si no, ayer.</summary>
    internal DateOnly UltimoDiaCerrado(DateTime local)
    {
        var cierre = _respaldos.HorarioDeLaTienda()?.HoraCierre ?? new TimeOnly(21, 0);
        var hoy = DateOnly.FromDateTime(local);
        return cierre.Hour < 22 && TimeOnly.FromDateTime(local) >= cierre.AddHours(2) ? hoy : hoy.AddDays(-1);
    }

    /// <summary>
    /// Lo que dicen las cajas. «No sube desde…»: mientras haya algo por subir, se cuenta desde la última subida buena (o desde la conexión, si
    /// nunca hubo), no desde el día de la copia que espera (revisión del #359, C1): con un respaldo cada día, la que espera siempre es de ayer y
    /// nunca avisaba.
    /// </summary>
    private string? AvisoDe(EstadoDeLaNube estado, bool hayPendiente, ConexionDeLaNube conexion, DateTime local)
    {
        if (estado.SinPermiso)
            return "Google ya no deja subir la copia a la nube: avisa al dueño (hay que volver a conectarla).";
        if (estado.SinEspacio)
            return "La cuenta de Google de los respaldos se llenó y la copia a la nube no sube: avisa al dueño.";
        var desde = HoraMexico.ALocal(estado.UltimaSubidaUtc ?? conexion.ConectadaUtc);
        if (hayPendiente && DateOnly.FromDateTime(local).DayNumber - DateOnly.FromDateTime(desde).DayNumber >= AvisarALosDias)
            return $"La copia a la nube no sube desde el {desde.ToString("dd/MM", CultureInfo.InvariantCulture)}: revisa el internet "
                + "de la caja principal; si sigue así, avisa al dueño.";
        return null;
    }

    private async Task<EstadoDeLaNube> SubirAsync(ConexionDeLaNube conexion, EstadoDeLaNube estado, Respaldos.RespaldoDelDia? porSubir, DateTime ahoraUtc,
        CancellationToken ct)
    {
        var token = await _google.TokenDeAccesoAsync(conexion, ct);
        var carpeta = await _google.CarpetaAsync(token, conexion.Carpeta, conexion.NombreDeLaCarpeta, ct);
        if (carpeta != conexion.Carpeta)
        {
            conexion = conexion with { Carpeta = carpeta };
            conexion.Guardar(CarpetaDeLaBase, _guarda!);
        }
        // La que iba a medias sigue, si todavía es la que toca (si ya hay una más nueva, esa se deja).
        var aMedias = estado.AMedias is { } medias && File.Exists(medias.Cifrada) && (porSubir is null || porSubir.Dia <= medias.Dia) ? medias : null;
        if (aMedias is null && porSubir is null)
        {
            LimpiarTrabajo(null);
            return estado with { AMedias = null };
        }
        long desde = 0;
        if (aMedias is not null)
        {
            var bytes = new FileInfo(aMedias.Cifrada).Length;
            switch (aMedias.Sesion.Length == 0 ? null : await _google.LlegoAsync(token, aMedias.Sesion, bytes, ct))
            {
                case -1:
                    return await TerminoAsync(conexion, carpeta, estado, aMedias, ahoraUtc, ct);
                case { } llego:
                    desde = llego;
                    _log.LogInformation("Sigue la subida a la nube de {Nombre}: ya habían llegado {Llego} de {Bytes} bytes.", aMedias.Nombre, llego, bytes);
                    break;
                default:
                    // Venció (una semana): la misma copia cifrada, en otra subida.
                    aMedias = aMedias with { Sesion = await _google.EmpezarSubidaAsync(token, carpeta, aMedias.Nombre, bytes, ct), IniciadaUtc = ahoraUtc };
                    estado = estado with { AMedias = aMedias };
                    estado.Guardar(CarpetaDeLaBase);
                    break;
            }
        }
        else
        {
            Directory.CreateDirectory(Trabajo);
            var nombre = NombreEnLaNube(porSubir!.Dia);
            var cifrada = Path.Combine(Trabajo, nombre);
            LimpiarTrabajo(cifrada);
            var bytes = CopiaCifrada.Cifrar(porSubir.Ruta, cifrada, conexion.SecretoDelCodigo, ct);
            _log.LogInformation("Copia para la nube: {Respaldo} cifrada en {Cifrada} ({Bytes} bytes; la base pesa {Base}).", Path.GetFileName(porSubir.Ruta), cifrada,
                bytes, new FileInfo(porSubir.Ruta).Length);
            aMedias = new SubidaAMedias(porSubir.Dia, cifrada, nombre, await _google.EmpezarSubidaAsync(token, carpeta, nombre, bytes, ct), ahoraUtc);
            estado = estado with { AMedias = aMedias };
            estado.Guardar(CarpetaDeLaBase);
        }
        // El token de acceso dura una hora: una subida lenta o larga puede pasarse. Un 401 a media subida pide otro, pregunta cuánto llegó y sigue
        // (revisión del #359, C4); no es «sin permiso». Si vuelve a pasar enseguida, se sigue en la siguiente vuelta.
        var subio = false;
        for (var renovado = 0; ; renovado++)
        {
            try
            {
                subio = await _google.SubirAsync(token, aMedias.Sesion, aMedias.Cifrada, desde, MaximoKBps, ct);
                break;
            }
            catch (NubeTokenVencidoException ex) when (renovado < 2)
            {
                _log.LogInformation("{Motivo} Se pide otro y la subida de {Nombre} sigue.", ex.Message, aMedias.Nombre);
                token = await _google.TokenDeAccesoAsync(conexion, ct);
                var llego = await _google.LlegoAsync(token, aMedias.Sesion, new FileInfo(aMedias.Cifrada).Length, ct);
                if (llego == -1)
                    return await TerminoAsync(conexion, carpeta, estado, aMedias, ahoraUtc, ct);
                if (llego is null)
                    break;
                desde = llego.Value;
            }
        }
        if (!subio)
        {
            // Venció justo ahora: en la siguiente vuelta se empieza otra con la misma copia.
            estado = estado with { AMedias = aMedias with { Sesion = "" } };
            estado.Guardar(CarpetaDeLaBase);
            throw new NubeException("La subida a la nube venció: se empieza otra en la siguiente vuelta.");
        }
        return await TerminoAsync(conexion, carpeta, estado, aMedias, ahoraUtc, ct);
    }

    private async Task<EstadoDeLaNube> TerminoAsync(ConexionDeLaNube conexion, string carpeta, EstadoDeLaNube estado, SubidaAMedias subida, DateTime ahoraUtc,
        CancellationToken ct)
    {
        estado = estado with
        {
            UltimoDia = estado.UltimoDia is { } antes && antes > subida.Dia ? antes : subida.Dia, UltimaSubidaUtc = ahoraUtc, UltimoArchivo = subida.Nombre,
            AMedias = null, SinPermiso = false, SinEspacio = false, UltimoError = null,
        };
        estado.Guardar(CarpetaDeLaBase);
        _log.LogInformation("La copia del {Dia} ya está en la nube ({Nombre}).", subida.Dia.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), subida.Nombre);
        LimpiarTrabajo(null);
        // Con un token nuevo: la subida pudo tardar más de la hora que dura el de antes (revisión del #359, C4).
        await PodarAsync(await _google.TokenDeAccesoAsync(conexion, ct), carpeta, DateOnly.FromDateTime(HoraMexico.ALocal(ahoraUtc)), ct);
        return estado;
    }

    /// <summary>Lo de allá que ya no se guarda (ver la clase). Los nombres que no son de una copia de este programa no se tocan.</summary>
    internal async Task PodarAsync(string token, string carpeta, DateOnly hoy, CancellationToken ct)
    {
        var copias = (await _google.ListarAsync(token, carpeta, ct))
            .Select(a => (Archivo: a, Dia: DiaDelNombre(a.Nombre)))
            .Where(c => c.Dia is not null)
            .Select(c => (c.Archivo, Dia: c.Dia!.Value))
            .ToList();
        var borrar = new List<ArchivoEnLaNube>();
        // Si el mismo día quedó dos veces (se subió otra vez tras un corte), la más nueva.
        foreach (var repetidas in copias.GroupBy(c => c.Dia).Where(g => g.Count() > 1))
            borrar.AddRange(repetidas.OrderByDescending(c => c.Archivo.CreadoUtc).Skip(1).Select(c => c.Archivo));
        var dias = copias.Select(c => c.Dia).Distinct().OrderDescending().ToList();
        var primeraDelMes = dias.GroupBy(d => (d.Year, d.Month)).Select(g => g.Min()).ToHashSet();
        var desdeMeses = new DateOnly(hoy.Year, hoy.Month, 1).AddMonths(-Meses);
        var seVan = dias.Where((dia, i) => i >= MinimoQueSeQueda && dia <= hoy.AddDays(-Dias) && !(primeraDelMes.Contains(dia) && dia >= desdeMeses)).ToHashSet();
        borrar.AddRange(copias.Where(c => seVan.Contains(c.Dia)).Select(c => c.Archivo));
        foreach (var archivo in borrar.DistinctBy(a => a.Id))
        {
            await _google.BorrarAsync(token, archivo.Id, ct);
            _log.LogInformation("Se borró de la nube la copia vieja {Nombre}.", archivo.Nombre);
        }
    }

    public static string NombreEnLaNube(DateOnly dia) => $"pos-{dia.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}.db{CopiaCifrada.Extension}";

    private static DateOnly? DiaDelNombre(string nombre) =>
        NombreDeLaCopia().Match(nombre) is { Success: true } m && DateOnly.TryParseExact(m.Groups[1].Value, "yyyy-MM-dd", CultureInfo.InvariantCulture,
            DateTimeStyles.None, out var dia)
            ? dia
            : null;

    [GeneratedRegex(@"^pos-(\d{4}-\d{2}-\d{2})\.db\.cifrado$")]
    private static partial Regex NombreDeLaCopia();

    /// <summary>En la carpeta de trabajo solo se queda la copia que va a medias.</summary>
    private void LimpiarTrabajo(string? queSeQueda)
    {
        if (!Directory.Exists(Trabajo))
            return;
        foreach (var archivo in Directory.EnumerateFiles(Trabajo))
        {
            if (string.Equals(archivo, queSeQueda, StringComparison.OrdinalIgnoreCase))
                continue;
            try
            {
                File.Delete(archivo);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A la siguiente.
            }
        }
    }
}
