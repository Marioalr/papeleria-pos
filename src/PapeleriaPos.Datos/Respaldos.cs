using System.Globalization;
using Microsoft.Data.Sqlite;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Contratos;

namespace PapeleriaPos.Datos;

/// <summary>
/// Copias de la base en la caja principal: una al día y otra con cada corte Z, con los últimos días de historia. Se
/// hacen con la copia en línea de SQLite, así que la venta no se detiene.
/// </summary>
public static class Respaldos
{
    private const string Prefijo = "pos-";

    /// <summary>
    /// La etiqueta del respaldo que hace el servicio antes de migrar (<c>pos-AAAA-MM-DD-antes-de-migrar-HHmmss[-N].db</c>, auditoría 2,
    /// A12-02). Va al segundo, y con un número si ya hubiera uno igual: nunca se pisa uno que ya está.
    /// </summary>
    public const string AntesDeMigrar = "antes-de-migrar";

    /// <summary>
    /// La etiqueta del respaldo de cada hora en el horario de la tienda (<c>pos-AAAA-MM-DD-hora-HHmm.db</c>, auditoría 2, A12-06): restaurar
    /// pierde a lo más una hora. Solo se quedan los de hoy; de los días anteriores, solo si es el último de su día.
    /// </summary>
    public const string CadaHora = "hora";

    /// <summary>Copia la base a <c>pos-AAAA-MM-DD[-etiqueta].db</c> y devuelve la ruta.</summary>
    /// <remarks>
    /// Si la copia falla, su temporal (y su -wal o -shm) se borra ahí mismo (revisión del PR #133): con el nombre por minuto de
    /// «Respaldar ahora» nadie lo volvía a borrar, y la limpieza tampoco. Antes de darle el nombre bueno se le hace la revisión completa
    /// (auditoría, 2026-11-04): la copia lleva lo que tenga la base, también una página dañada o un índice que no cuadra, y con los días
    /// la limpieza se llevaría los buenos. Corre sobre la copia: no detiene la venta. Si no pasa, <see cref="CopiaDanadaException"/>.
    /// </remarks>
    /// <param name="antesDePonerla">
    /// Justo antes de darle el nombre bueno, con ese nombre (revisión del #329): a quien lo esté leyendo (la copia a la segunda carpeta) se
    /// le avisa que ya no sirve. No se le espera (tercera vuelta): el de antes se aparta aunque esté abierto (<see cref="Poner"/>).
    /// </param>
    /// <param name="mover">Las pruebas lo cambian para detener o hacer fallar el cambio de nombre (<see cref="Poner"/>).</param>
    public static string Hacer(string cadenaConexion, string carpeta, DateTime fechaLocal, string? etiqueta = null, Action<string>? antesDePonerla = null,
        Action<string, string, bool>? mover = null)
    {
        Directory.CreateDirectory(carpeta);
        var destino = Ruta(carpeta, fechaLocal, etiqueta);
        var temporal = destino + Temporal;
        BorrarTemporal(temporal);
        try
        {
            using (var origen = new SqliteConnection(cadenaConexion))
            using (var copia = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = temporal, Pooling = false }.ToString()))
            {
                origen.Open();
                copia.Open();
                // También aquí synchronous=FULL: la copia queda en el disco antes de renombrarla (entrega 10).
                BaseDeDatos.Ajustar(origen);
                BaseDeDatos.Ajustar(copia);
                origen.BackupDatabase(copia);
            }
            SinWal(temporal);
            // Sin el pool: con la conexión abierta, Windows no dejaría renombrar el archivo.
            var revision = BaseDeDatos.RevisionCompleta(new SqliteConnectionStringBuilder { DataSource = temporal, Pooling = false }.ToString());
            if (BaseDeDatos.NoSePudoRevisar(revision))
                throw new IOException(revision[0]);
            if (!BaseDeDatos.EstaSana(revision))
                throw new CopiaDanadaException($"La copia no pasó la revisión: {revision[0]}");
            // Se escribe aparte y se renombra: una copia a medias nunca queda con el nombre bueno.
            antesDePonerla?.Invoke(destino);
            Poner(temporal, destino, mover);
            return destino;
        }
        finally
        {
            // Ya renombrada no queda nada; si falló, no se queda a medias ocupando el disco.
            BorrarTemporal(temporal);
        }
    }

    /// <summary>
    /// La copia sale con el modo de la base (WAL), y un archivo en ese modo deja su <c>-wal</c> y su <c>-shm</c> junto a él en cuanto alguien
    /// lo abre (un visor de SQLite): entonces restaurar.ps1 lo rechazaba («no terminó de escribirse») y la limpieza no los borraba (auditoría
    /// 2, A12-09 c). Se deja en el modo de siempre de SQLite, con todo dentro del archivo. Al restaurarlo, el servicio lo vuelve a poner en WAL
    /// al arrancar (<see cref="BaseDeDatos.PrepararAsync"/>).
    /// </summary>
    private static void SinWal(string archivo)
    {
        using var conexion = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = archivo, Pooling = false }.ToString());
        conexion.Open();
        using var comando = conexion.CreateCommand();
        comando.CommandText = "PRAGMA journal_mode=DELETE;";
        if (comando.ExecuteScalar() is not string modo || !modo.Equals("delete", StringComparison.OrdinalIgnoreCase))
            throw new IOException("La copia no se pudo dejar sin WAL.");
    }

    /// <summary>Lo que SQLite deja junto a un archivo de base mientras está abierto.</summary>
    private static readonly string[] DeJunto = ["-wal", "-shm", "-journal"];

    /// <summary>Dónde queda la copia de <see cref="Hacer"/> con esa fecha y esa etiqueta (si ya hay una ahí, <see cref="Hacer"/> la reemplaza).</summary>
    public static string Ruta(string carpeta, DateTime fechaLocal, string? etiqueta = null) =>
        Path.Combine(carpeta, $"{Prefijo}{fechaLocal:yyyy-MM-dd}{(etiqueta is null ? "" : "-" + etiqueta)}.db");

    /// <summary>Unos intentos, como al restaurar: el antivirus puede tener abierto un momento el archivo recién escrito.</summary>
    /// <remarks>También para la copia a la segunda carpeta (un antivirus o el programa de la nube la pueden tener abierta).</remarks>
    public static void Renombrar(string temporal, string destino, Action<string, string, bool>? mover = null)
    {
        mover ??= File.Move;
        for (var intento = 1; ; intento++)
        {
            try
            {
                mover(temporal, destino, true);
                return;
            }
            catch (Exception ex) when ((ex is IOException or UnauthorizedAccessException) && intento < 5 && File.Exists(temporal))
            {
                Thread.Sleep(TimeSpan.FromSeconds(1));
            }
        }
    }

    /// <summary>
    /// La copia nueva con su nombre, aunque ya haya una con ese nombre (dos respaldos del mismo minuto) y otro la tenga abierta (revisión
    /// del #329, tercera y cuarta vuelta). Primero, el reemplazo de siempre, de una vez: nunca queda un momento sin ninguna con el nombre
    /// bueno. Solo si no se deja (en Windows, un archivo abierto no se deja reemplazar: la copia a la segunda carpeta lo lee, y su último
    /// vaciado al disco no se puede cortar), el de antes se aparta con otro nombre aunque siga abierto (la copia lo abre dejando que lo
    /// borren), la nueva toma el nombre y el apartado se borra. Esperar a la copia hacía fallar el respaldo de aquí. Si el nuevo no se puede
    /// poner, el de antes regresa a su nombre; y si un corte o un error deja el apartado sin su nombre, <see cref="RecuperarApartados"/> lo
    /// regresa (al arrancar, cada hora y en cada limpieza).
    /// </summary>
    /// <param name="mover">Las pruebas lo cambian para simular un archivo ocupado (como <see cref="File.Move(string, string, bool)"/>).</param>
    public static void Poner(string temporal, string destino, Action<string, string, bool>? mover = null)
    {
        mover ??= File.Move;
        try
        {
            mover(temporal, destino, true);
            return;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Abajo: se aparta el de antes, o se reintenta como siempre.
        }
        string? apartado = null;
        if (File.Exists(destino))
        {
            // Con la terminación de los temporales: nunca se lista, ni se cuenta, ni se copia, ni se restaura.
            var aparte = $"{destino}{Temporal}{Apartado}{Guid.NewGuid():N}";
            try
            {
                mover(destino, aparte, false);
                apartado = aparte;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Quien lo tiene no deja apartarlo (un antivirus): se reemplaza con los intentos de siempre.
            }
        }
        try
        {
            Renombrar(temporal, destino, mover);
        }
        catch when (apartado is not null)
        {
            try
            {
                mover(apartado, destino, false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Se queda apartado: lo regresa RecuperarApartados.
            }
            throw;
        }
        if (apartado is not null)
            BorrarTemporal(apartado);
    }

    /// <summary>Lo que lleva, después de <c>.tmp</c>, un respaldo que <see cref="Poner"/> apartó.</summary>
    private const string Apartado = "-apartado-";

    /// <summary>
    /// Un respaldo que <see cref="Poner"/> apartó y que se quedó sin su nombre bueno (un corte o un apagón entre apartarlo y poner el nuevo, o
    /// un regreso que falló) vuelve a su nombre (revisión del #329, cuarta vuelta): era un respaldo bueno, y la limpieza de temporales lo
    /// borraría al día siguiente. Si hay varios del mismo nombre, el más reciente. Los que ya tienen su nombre ocupado se quedan para la
    /// limpieza. Devuelve cuántos regresó.
    /// </summary>
    public static int RecuperarApartados(string carpeta)
    {
        if (!Directory.Exists(carpeta))
            return 0;
        var regresados = 0;
        var sufijo = Temporal + Apartado;
        foreach (var delMismo in Directory.EnumerateFiles(carpeta, Prefijo + "*.db" + sufijo + "*").Select(ruta => new FileInfo(ruta))
            .GroupBy(a => a.FullName[..a.FullName.LastIndexOf(sufijo, StringComparison.Ordinal)], StringComparer.Ordinal))
        {
            if (File.Exists(delMismo.Key))
                continue;
            try
            {
                File.Move(delMismo.OrderByDescending(a => a.LastWriteTimeUtc).First().FullName, delMismo.Key);
                regresados++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Se vuelve a intentar a la siguiente.
            }
        }
        return regresados;
    }

    /// <summary>Lo que lleva el archivo mientras se escribe: <c>pos-….db.tmp</c>, con su -wal y su -shm si los hace SQLite.</summary>
    private const string Temporal = ".tmp";

    /// <summary>El temporal y lo que SQLite deja junto a él; lo que no se puede borrar (ocupado), se queda para la limpieza.</summary>
    private static void BorrarTemporal(string temporal)
    {
        BorrarSiSePuede(temporal);
        foreach (var fin in DeJunto)
            BorrarSiSePuede(temporal + fin);
    }

    private static void BorrarSiSePuede(string archivo)
    {
        try
        {
            File.Delete(archivo);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Lo borra la limpieza al día siguiente.
        }
    }

    /// <summary>
    /// La copia más reciente por la hora en que se escribió (la diaria o la de un corte Z), o nada si no hay. Es el mismo reloj de la limpieza
    /// y de la lista: con el reloj de la PC adelantado una vez, la de entonces sigue siendo «la más reciente» hasta que se escriba otra más
    /// nueva.
    /// </summary>
    public static string? Ultima(string carpeta) =>
        Directory.Exists(carpeta)
            ? Directory.EnumerateFiles(carpeta, Prefijo + "*.db").OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault()
            : null;

    /// <summary>La última copia de un día (por la fecha de su nombre y, en ese día, la más reciente).</summary>
    public sealed record RespaldoDelDia(DateOnly Dia, string Ruta);

    /// <summary>
    /// La última copia de cada día que hay en la carpeta (auditoría 2, D8: a la nube sube solo esa). Las de rescate no: van en su propia carpeta
    /// y no son <c>pos-…</c>.
    /// </summary>
    public static IReadOnlyList<RespaldoDelDia> UltimaDeCadaDia(string carpeta) =>
        !Directory.Exists(carpeta)
            ? []
            : Directory.EnumerateFiles(carpeta, Prefijo + "*.db")
                .Select(ruta => new FileInfo(ruta))
                .Where(archivo => FechaDe(archivo.Name) is not null)
                .GroupBy(archivo => FechaDe(archivo.Name)!.Value)
                .Select(dia => new RespaldoDelDia(dia.Key, dia.MaxBy(a => a.LastWriteTimeUtc)!.FullName))
                .OrderBy(r => r.Dia)
                .ToList();

    /// <summary>Si ya está la copia diaria (sin etiqueta) de esa fecha.</summary>
    public static bool HayDelDia(string carpeta, DateOnly fecha) =>
        File.Exists(Path.Combine(carpeta, $"{Prefijo}{fecha:yyyy-MM-dd}.db"));

    /// <summary>Cuántas copias se quedan siempre, sean de cuando sean: con la fecha de la PC adelantada, si no, se irían todas (auditoría, 2026-11-04).</summary>
    public const int SiempreSeQuedan = 5;

    /// <summary>
    /// Los días en que se quedan todas las copias (la del día, las de cada corte Z, las de «Respaldar ahora»). De ahí para atrás, y
    /// hasta los días de historia, solo la última de cada día (auditoría 2, A12-09 a): con dos cajas y dos turnos eran unas 150 copias
    /// completas.
    /// </summary>
    public const int DiasConTodas = 7;

    /// <summary>
    /// Lo menos que se guardan las bases apartadas (<see cref="LimpiarApartadas"/>) y las copias de rescate (<see cref="PodarRescate"/>), diga
    /// lo que diga Respaldos:Dias (revisión del #356, C2): son la única copia de lo que se hizo después del respaldo. Con 0 en servicio.json, la
    /// base que una restauración apartó hoy se habría borrado en la siguiente hora.
    /// </summary>
    public const int DiasMinimosDeLoApartado = DiasConTodas;

    /// <summary>Lo apartado de esta fecha o antes ya se puede borrar: hace los días de historia, y nunca menos de <see cref="DiasMinimosDeLoApartado"/>.</summary>
    private static DateOnly LimiteDeLoApartado(DateOnly hoy, int dias) => hoy.AddDays(-Math.Max(dias, DiasMinimosDeLoApartado));

    /// <summary>
    /// Lo más que ocupan las copias de una carpeta si no se dice otra cosa (<c>Respaldos:TopeGb</c>, auditoría 2, A12-09 a). Con la base
    /// de un año (unos 112 MB) caben unas 45 copias.
    /// </summary>
    public const long TopePorOmision = 5L * 1024 * 1024 * 1024;

    /// <summary>
    /// Lo que hizo la limpieza: cuántas borró (y cuántas de ellas por el tope), de qué día es la más vieja que se quedó, y cuántos días
    /// enteros se fueron por el tope (no solo una copia de más de un día que sigue teniendo otra).
    /// </summary>
    public sealed record Limpieza(int Borradas, int PorElTope, DateOnly? DesdeCuando, int DiasPorElTope = 0);

    /// <summary>
    /// <see cref="Podar"/> sin tope (el de fábrica) y sin una recién hecha que cuidar; devuelve cuántas borró.
    /// </summary>
    public static int Limpiar(string carpeta, DateOnly hoy, int dias) => Podar(carpeta, hoy, dias).Borradas;

    /// <param name="borrar">Las pruebas lo cambian para simular un archivo ocupado: los demás se borran, y al final se lanza ese error.</param>
    public static int Limpiar(string carpeta, DateOnly hoy, int dias, Action<string> borrar) => Podar(carpeta, hoy, dias, borrar: borrar).Borradas;

    /// <summary>
    /// La limpieza de una carpeta de respaldos. También corre cuando la copia de hoy falla, y nunca se queda sin ninguna. En orden:
    /// <list type="number">
    /// <item>las de hace <paramref name="dias"/> días o más;</item>
    /// <item>de hace más de <see cref="DiasConTodas"/> días, las que no son la última de su día (auditoría 2, A12-09 a); y las de cada hora
    /// (<see cref="CadaHora"/>) de un día anterior a hoy, igual (A12-06): sirven para perder a lo más una hora el día que se restaura;</item>
    /// <item>si aun así pasan de <paramref name="tope"/> bytes: primero las de más de una por día (de la más vieja a la más nueva), y solo
    /// después días enteros, del más viejo (revisión del #326);</item>
    /// <item>los temporales que se quedaron de un día anterior (una copia que se cortó: un apagón a media copia), que ya nadie va a terminar
    /// (revisión del PR #133). Un respaldo apartado sin su nombre bueno no: antes se le regresa su nombre (<see cref="RecuperarApartados"/>).</item>
    /// </list>
    /// El día de cada copia es el de su nombre. Todo lo que es orden (las <see cref="SiempreSeQuedan"/> más recientes, cuál se queda de cada
    /// día y cuál se va primero por el tope) va con un solo reloj: la hora en que se escribió, la misma de <see cref="Ultima"/>. Nunca se
    /// borran las <see cref="SiempreSeQuedan"/> más recientes ni <paramref name="recienHecha"/>: con el reloj de la PC atrasado, la copia
    /// nueva tendría el nombre más viejo y se iría en la misma limpieza que la siguió (revisión del #326).
    /// </summary>
    /// <param name="borrar">Las pruebas lo cambian para simular un archivo ocupado: los demás se borran, y al final se lanza ese error.</param>
    public static Limpieza Podar(string carpeta, DateOnly hoy, int dias, long tope = TopePorOmision, string? recienHecha = null, Action<string>? borrar = null)
    {
        borrar ??= File.Delete;
        if (!Directory.Exists(carpeta))
            return new(0, 0, null);
        // Antes que nada, un respaldo apartado que se quedó sin su nombre lo recupera: si no, la limpieza de temporales lo borraría.
        RecuperarApartados(carpeta);
        var limite = hoy.AddDays(-dias);
        var conTodas = hoy.AddDays(-DiasConTodas);
        Exception? ocupado = null;
        var porHora = Directory.EnumerateFiles(carpeta, Prefijo + "*.db").Select(ruta => new FileInfo(ruta)).Where(a => FechaDe(a.Name) is not null)
            .OrderByDescending(a => a.LastWriteTimeUtc).ThenByDescending(a => a.Name, StringComparer.Ordinal).ToList();
        var cuidadas = porHora.Take(SiempreSeQuedan).Select(a => a.FullName).ToHashSet(StringComparer.Ordinal);
        if (recienHecha is not null)
            cuidadas.Add(Path.GetFullPath(recienHecha));
        // De cada día, la última que se escribió: la del último corte, casi siempre.
        var laDelDia = porHora.GroupBy(a => FechaDe(a.Name)!.Value).ToDictionary(dia => dia.Key, dia => dia.First().FullName);
        var borradas = 0;
        var quedan = new List<FileInfo>();
        foreach (var archivo in porHora)
        {
            var fecha = FechaDe(archivo.Name)!.Value;
            var noEsLaDelDia = laDelDia[fecha] != archivo.FullName;
            var sobra = fecha <= limite || (fecha <= conTodas && noEsLaDelDia) || (fecha < hoy && noEsLaDelDia && TipoDe(archivo.Name) == TipoRespaldo.CadaHora);
            if (sobra && !cuidadas.Contains(archivo.FullName) && Borrar(archivo.FullName))
                borradas++;
            else
                quedan.Add(archivo);
        }
        var porElTope = 0;
        var diasPorElTope = 0;
        var ocupan = quedan.Sum(a => a.Length);
        if (ocupan > tope)
        {
            var deMas = quedan.Where(a => laDelDia[FechaDe(a.Name)!.Value] != a.FullName).OrderBy(a => a.LastWriteTimeUtc);
            var diasEnteros = quedan.Where(a => laDelDia[FechaDe(a.Name)!.Value] == a.FullName).OrderBy(a => a.LastWriteTimeUtc);
            foreach (var archivo in deMas.Concat(diasEnteros).ToList())
            {
                if (ocupan <= tope)
                    break;
                if (cuidadas.Contains(archivo.FullName) || !Borrar(archivo.FullName))
                    continue;
                borradas++;
                porElTope++;
                ocupan -= archivo.Length;
                quedan.Remove(archivo);
                var dia = FechaDe(archivo.Name);
                if (!quedan.Any(a => FechaDe(a.Name) == dia))
                    diasPorElTope++;
            }
        }
        foreach (var archivo in Directory.EnumerateFiles(carpeta, Prefijo + "*.db" + Temporal + "*"))
        {
            if (FechaDe(archivo) is { } fecha && (fecha < hoy || fecha <= limite))
                Borrar(archivo);
        }
        // Lo que SQLite dejó junto a un respaldo que ya no está (alguien lo abrió con un visor; auditoría 2, A12-09 c): solo ocupaba lugar.
        // Los de un respaldo que sigue se quedan: quien lo tenga abierto los usa.
        foreach (var fin in DeJunto)
        {
            foreach (var suelto in Directory.EnumerateFiles(carpeta, Prefijo + "*.db" + fin).ToList())
            {
                if (!File.Exists(suelto[..^fin.Length]))
                    BorrarSiSePuede(suelto);
            }
        }
        if (ocupado is not null)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(ocupado);
        return new(borradas, porElTope, quedan.Count == 0 ? null : quedan.Min(a => FechaDe(a.Name)), diasPorElTope);

        // Un archivo ocupado no detiene a los demás: al final se lanza el primer error.
        bool Borrar(string archivo)
        {
            try
            {
                borrar(archivo);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                ocupado ??= ex;
                return false;
            }
        }
    }

    /// <summary>
    /// Los respaldos de la carpeta (<c>pos-….db</c>, sin los temporales), el más reciente primero: para elegir cuál restaurar
    /// (Configuración › Respaldos, 2026-10-23). Su hora, la de cuando se terminó de escribir (la del nombre solo la llevan el del
    /// corte Z y el de «Respaldar ahora»).
    /// </summary>
    public static IReadOnlyList<RespaldoGuardadoDto> Listar(string carpeta)
    {
        if (!Directory.Exists(carpeta))
            return [];
        return Directory.EnumerateFiles(carpeta, Prefijo + "*.db")
            .Select(ruta => new FileInfo(ruta))
            .Where(archivo => FechaDe(archivo.Name) is not null)
            .OrderByDescending(archivo => archivo.LastWriteTimeUtc)
            .Select(archivo => new RespaldoGuardadoDto(archivo.Name, TipoDe(archivo.Name), HoraMexico.ALocal(archivo.LastWriteTimeUtc), archivo.Length))
            .ToList();
    }

    /// <summary>
    /// De qué es, por su nombre: <c>pos-AAAA-MM-DD.db</c> el del día, <c>…-z-HHmm.db</c> el de un corte Z, <c>…-ahora-HHmm.db</c> el
    /// de «Respaldar ahora», <c>…-restaurado-HHmm.db</c> el de al arrancar con un respaldo restaurado (<see cref="Hacer"/>) y
    /// <c>…-antes-de-migrar-HHmmss.db</c> el que hace el servicio antes de migrar la base de una versión anterior (auditoría 2, A12-02) y
    /// <c>…-hora-HHmm.db</c> el de cada hora en el horario de la tienda (A12-06).
    /// </summary>
    public static TipoRespaldo TipoDe(string archivo)
    {
        var nombre = Path.GetFileNameWithoutExtension(archivo);
        if (FechaDe(archivo) is null)
            return TipoRespaldo.Otro;
        var etiqueta = nombre.Length > Prefijo.Length + 10 ? nombre[(Prefijo.Length + 10)..] : "";
        return etiqueta switch
        {
            "" => TipoRespaldo.Diario,
            _ when System.Text.RegularExpressions.Regex.IsMatch(etiqueta, @"^-z-\d{4}$") => TipoRespaldo.CorteZ,
            _ when System.Text.RegularExpressions.Regex.IsMatch(etiqueta, @"^-ahora-\d{4}$") => TipoRespaldo.Ahora,
            _ when System.Text.RegularExpressions.Regex.IsMatch(etiqueta, @"^-restaurado-\d{4}$") => TipoRespaldo.Restaurado,
            _ when System.Text.RegularExpressions.Regex.IsMatch(etiqueta, @"^-" + AntesDeMigrar + @"-\d{6}(-\d+)?$") => TipoRespaldo.AntesDeMigrar,
            _ when System.Text.RegularExpressions.Regex.IsMatch(etiqueta, @"^-" + CadaHora + @"-\d{4}$") => TipoRespaldo.CadaHora,
            _ => TipoRespaldo.Otro,
        };
    }

    /// <summary>
    /// Un respaldo de la carpeta por su nombre, tal como lo da <see cref="Listar"/>: solo el nombre (nada de otra carpeta), que
    /// exista y sea un respaldo. Si no, <see cref="InvalidOperationException"/> con el porqué.
    /// </summary>
    public static string Ruta(string carpeta, string archivo)
    {
        if (string.IsNullOrWhiteSpace(archivo) || archivo != Path.GetFileName(archivo) || archivo.Contains("..", StringComparison.Ordinal)
            || !archivo.StartsWith(Prefijo, StringComparison.OrdinalIgnoreCase) || !archivo.EndsWith(".db", StringComparison.OrdinalIgnoreCase)
            || FechaDe(archivo) is null)
            throw new InvalidOperationException($"«{archivo}» no es un respaldo de la carpeta de respaldos.");
        var ruta = Path.Combine(carpeta, archivo);
        return File.Exists(ruta) ? ruta : throw new InvalidOperationException($"Ya no está el respaldo {archivo} en {carpeta}.");
    }

    /// <summary>La fecha del nombre (<c>pos-AAAA-MM-DD…</c>); vacía si no la tiene.</summary>
    private static DateOnly? FechaDe(string archivo) => FechaTras(archivo, Prefijo);

    /// <summary>La fecha del nombre, justo después de <paramref name="principio"/> (<c>principioAAAA-MM-DD…</c>); vacía si no la tiene.</summary>
    private static DateOnly? FechaTras(string ruta, string principio)
    {
        var nombre = Path.GetFileName(ruta);
        return nombre.Length >= principio.Length + 10 && nombre.StartsWith(principio, StringComparison.OrdinalIgnoreCase)
            && DateOnly.TryParseExact(nombre.AsSpan(principio.Length, 10), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var fecha)
            ? fecha
            : null;
    }

    // ── Con la base dañada: los de rescate (auditoría 2, A12-06 y D9) ──

    /// <summary>
    /// La carpeta de los de rescate, dentro de la de respaldos: no son <c>pos-…</c>, así que nunca salen en la lista para restaurar, ni los
    /// cuenta la limpieza de los buenos, ni van a la segunda carpeta.
    /// </summary>
    public const string CarpetaDeRescate = "rescate";

    private const string PrefijoRescate = "rescate-";

    /// <summary>
    /// Cuántos de rescate se quedan (los más recientes, por hora de escritura), mientras no pasen los días de historia. Además, el primero que
    /// queda en esos días (<see cref="PodarRescate"/>).
    /// </summary>
    public const int RescatesQueSeQuedan = 5;

    /// <summary>
    /// Una copia de la base dañada, tal como está (<c>rescate/rescate-AAAA-MM-DD-HHmm.db</c>), sin la revisión: no la pasaría. Con la base
    /// dañada la venta sigue (lo decide el dueño) y los respaldos de siempre se detienen; si la base dañada empeora, en estas queda lo que se
    /// vendió mientras tanto, para sacarlo con la herramienta de rescate después de restaurar (<c>PapeleriaPos.Servicio.exe rescatar</c>).
    /// Nunca se ofrecen para restaurar.
    /// </summary>
    public static string HacerRescate(string cadenaConexion, string carpetaDeRescate, DateTime fechaLocal)
    {
        Directory.CreateDirectory(carpetaDeRescate);
        var destino = Path.Combine(carpetaDeRescate, $"{PrefijoRescate}{fechaLocal:yyyy-MM-dd-HHmm}.db");
        var temporal = destino + Temporal;
        BorrarTemporal(temporal);
        try
        {
            using (var origen = new SqliteConnection(cadenaConexion))
            using (var copia = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = temporal, Pooling = false }.ToString()))
            {
                origen.Open();
                copia.Open();
                // La copia en línea de SQLite copia las páginas como están, dañadas o no: no revisa lo que llevan.
                origen.BackupDatabase(copia);
            }
            try
            {
                SinWal(temporal);
            }
            catch (Exception ex) when (ex is SqliteException or IOException)
            {
                // Con la base dañada puede no dejarse; la copia ya tiene todo dentro del archivo.
            }
            Renombrar(temporal, destino);
            return destino;
        }
        finally
        {
            BorrarTemporal(temporal);
        }
    }

    /// <summary>El de rescate más reciente (por hora de escritura); vacío si no hay.</summary>
    public static string? UltimoRescate(string carpetaDeRescate) =>
        Directory.Exists(carpetaDeRescate)
            ? Directory.EnumerateFiles(carpetaDeRescate, PrefijoRescate + "*.db").OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault()
            : null;

    /// <summary>
    /// Se quedan los <see cref="RescatesQueSeQuedan"/> de rescate más recientes y el primero (el más viejo que queda), y ninguno de hace
    /// <paramref name="dias"/> días o más (nunca menos de <see cref="DiasMinimosDeLoApartado"/>): para entonces, lo que llevaban ya se rescató
    /// o ya no se va a rescatar. El primero es el de cuando empezó el daño: si el daño crece, es el menos dañado (revisión del #356, N3). Nunca <paramref name="recienHecho"/>. También los temporales de un
    /// día anterior. Devuelve cuántos borró.
    /// </summary>
    public static int PodarRescate(string carpetaDeRescate, DateOnly hoy, int dias, string? recienHecho = null)
    {
        if (!Directory.Exists(carpetaDeRescate))
            return 0;
        var limite = LimiteDeLoApartado(hoy, dias);
        var borrados = 0;
        var porHora = Directory.EnumerateFiles(carpetaDeRescate, PrefijoRescate + "*.db").Select(ruta => new FileInfo(ruta))
            .OrderByDescending(a => a.LastWriteTimeUtc).ThenByDescending(a => a.Name, StringComparer.Ordinal).ToList();
        bool Viejo(FileInfo archivo) => FechaTras(archivo.Name, PrefijoRescate) is { } fecha && fecha <= limite;
        var primero = porHora.LastOrDefault(a => !Viejo(a));
        for (var i = 0; i < porHora.Count; i++)
        {
            var archivo = porHora[i];
            var viejo = Viejo(archivo);
            if ((i >= RescatesQueSeQuedan || viejo) && archivo != primero && !string.Equals(archivo.FullName, recienHecho is null ? null : Path.GetFullPath(recienHecho), StringComparison.Ordinal)
                && Borrado(archivo.FullName))
                borrados++;
        }
        foreach (var temporal in Directory.EnumerateFiles(carpetaDeRescate, PrefijoRescate + "*.db" + Temporal + "*").ToList())
        {
            if (FechaTras(temporal, PrefijoRescate) is { } fecha && fecha < hoy)
                BorrarSiSePuede(temporal);
        }
        return borrados;
    }

    /// <summary>
    /// Las carpetas con la base que había antes de restaurar un respaldo (<c>antes-de-restaurar-AAAA-MM-DD_…</c>) o antes de traer la de otra
    /// PC (<c>antes-de-mudar-AAAA-MM-DD-…</c>), junto a la base. Antes no se borraban nunca y nada lo decía (auditoría 2, A12-09 b).
    /// </summary>
    public static readonly string[] PrincipiosDeApartadas = ["antes-de-restaurar-", "antes-de-mudar-"];

    /// <summary>
    /// Borra las carpetas apartadas (<see cref="PrincipiosDeApartadas"/>) de hace <paramref name="dias"/> días o más, por la fecha de su nombre
    /// (una que no la tenga no se toca): como los respaldos, se guardan los días de historia (Respaldos:Dias), y nunca menos de
    /// <see cref="DiasMinimosDeLoApartado"/>. Para entonces, lo de después del
    /// respaldo ya se rescató, o ya no se va a rescatar. Lo que no se puede borrar (ocupado) se queda para la siguiente vez. Devuelve sus
    /// nombres.
    /// </summary>
    public static IReadOnlyList<string> LimpiarApartadas(string carpetaDeLaBase, DateOnly hoy, int dias)
    {
        if (!Directory.Exists(carpetaDeLaBase))
            return [];
        var limite = LimiteDeLoApartado(hoy, dias);
        var borradas = new List<string>();
        foreach (var principio in PrincipiosDeApartadas)
        {
            foreach (var carpeta in Directory.EnumerateDirectories(carpetaDeLaBase, principio + "*").ToList())
            {
                if (FechaTras(carpeta, principio) is not { } fecha || fecha > limite)
                    continue;
                try
                {
                    Directory.Delete(carpeta, recursive: true);
                    borradas.Add(Path.GetFileName(carpeta));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Se vuelve a intentar a la siguiente.
                }
            }
        }
        return borradas;
    }

    private static bool Borrado(string archivo)
    {
        try
        {
            File.Delete(archivo);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}

/// <summary>
/// La copia salió, pero no pasó la revisión completa: la base que se copió está dañada (<see cref="Respaldos.Hacer"/>). No queda como
/// respaldo, y mientras siga así no se borra ninguno de los que hay.
/// </summary>
public sealed class CopiaDanadaException(string mensaje) : IOException(mensaje);
