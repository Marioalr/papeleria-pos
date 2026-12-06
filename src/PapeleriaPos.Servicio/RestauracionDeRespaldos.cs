using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting.WindowsServices;
using PapeleriaPos.Datos;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Control;
using PapeleriaPos.Nucleo.Ventas;

namespace PapeleriaPos.Servicio;

/// <summary>Por dónde va una restauración: cada paso queda escrito en el pedido antes de dar el siguiente.</summary>
public enum PasoDeRestauracion
{
    /// <summary>Se pidió: todavía no se toca nada.</summary>
    Pedida,

    /// <summary>El respaldo ya está copiado junto a la base (<c>pos.db.restaurando</c>) y pasó la revisión completa.</summary>
    Copiada,

    /// <summary>La base de antes (con su -wal, su -shm y sus marcas) ya está en su carpeta <c>antes-de-restaurar-…</c>.</summary>
    Apartada,

    /// <summary>La copia ya es la base: falta migrarla, anotarlo en su bitácora y lo del puente con eleventa.</summary>
    Puesta,

    /// <summary>
    /// No se pudo (el respaldo no pasó la revisión, ya no estaba, no cabía en el disco…): la base de ahora se quedó como estaba, o
    /// regresó a su lugar.
    /// </summary>
    Fallida,
}

/// <summary>
/// El pedido de restaurar un respaldo (<c>pos.db.restaurar</c>, junto a la base): qué respaldo, quién lo pidió y por dónde va.
/// Se escribe en el disco de una vez en cada paso, así un apagón a media restauración sigue donde se quedó al volver a arrancar.
/// </summary>
/// <param name="Carpeta">El nombre de la carpeta de la base de antes (<c>antes-de-restaurar-AAAA-MM-DD_HH.mm.ss</c>), junto a la base.</param>
/// <param name="PorElScript">
/// Lo dejó <c>restaurar.ps1</c> (el servicio ni arrancaba), ya puesto: sin usuario ni caja; aquí solo falta lo de después de migrar.
/// </param>
/// <param name="PorMudanza">
/// El respaldo es la base de otra PC, que se mudó a esta con el instalador (<see cref="MudanzaDeLaBase"/>; <c>restaurar.ps1 -PorMudanza</c>):
/// el nombre de esa PC. Solo cambia lo que dice la bitácora; vacío en cualquier otra restauración.
/// </param>
public sealed record PedidoDeRestauracion(
    Guid Id, string Archivo, TipoRespaldo Tipo, DateTime FechaUtc, Guid UsuarioId, Guid CajaId, Guid SucursalId, DateTime PedidaUtc,
    bool ReinicioAutomatico, PasoDeRestauracion Paso = PasoDeRestauracion.Pedida, string? Carpeta = null, DateTime? HechaUtc = null,
    string? Fallo = null, bool PorElScript = false, string? PorMudanza = null);

/// <summary>
/// Restaurar un respaldo (Configuración › Respaldos, 2026-10-23; en eleventa, «restaurar»). La base no se cambia con el servicio
/// en marcha: se deja el pedido junto a la base y el servicio se detiene; Windows lo vuelve a arrancar
/// (<see cref="IReinicioDelServicio"/>) y, al arrancar, antes de revisar la base y de migrarla, se restaura
/// (<see cref="SiSePidio"/>):
/// <list type="number">
/// <item>que quepa en el disco (la copia y lugar para seguir trabajando); si no, no se toca nada;</item>
/// <item>el respaldo se copia junto a la base (<c>pos.db.restaurando</c>) y se le hace la revisión completa (también que cada
/// índice cuadre con su tabla) y que no sea de una versión más nueva del programa; si no pasa, se borra la copia y no se toca
/// nada;</item>
/// <item>la base de ahora, con su -wal, su -shm y sus marcas (la de la base dañada también), se mueve a una carpeta
/// <c>antes-de-restaurar-…</c> junto a ella: se borra pasados los días de historia de los respaldos (auditoría 2, A12-09 b), y con ella se
/// saca lo de después del respaldo (<see cref="RescateDeLaBase"/>);</item>
/// <item>la copia, revisada otra vez si hace falta, pasa a ser la base. La marca de la base dañada se fue con la de antes: queda
/// quitada solo porque la restaurada pasó la revisión. Si ya no se puede poner, la base de antes regresa a su lugar;</item>
/// <item>después se migra como siempre y, ya migrada (<see cref="DespuesDeMigrarAsync"/>), se anota en su bitácora y lo que el
/// puente con eleventa tenía pendiente queda como «ya se intentó».</item>
/// </list>
/// Todo va al registro. Cada paso queda escrito en el pedido: si se va la luz (o se llena el disco) a la mitad, al volver sigue donde
/// se quedó, sin arrancar nunca con la base a medias ni con una vacía (revisión del PR #136). Al arrancar con la base restaurada las
/// cajas bajan su copia completa: la base de la copia (<see cref="VersionesDeLaCopia.Base"/>) es otra en cada arranque.
/// </summary>
public sealed class RestauracionDeRespaldos(
    string cadenaConexion, string carpetaRespaldos, IRevisionCompleta revisionCompleta, IEspacioEnDisco espacio,
    ILogger<RestauracionDeRespaldos> log, TimeProvider reloj)
{
    /// <summary>Lo que se mueve con la base a su carpeta: la base, su -wal, su -shm, su diario y las marcas contra apagones.</summary>
    private static readonly string[] LoDeLaBase = ["", "-wal", "-shm", "-journal", ".en-uso", ".danada"];

    private const string PrincipioCarpeta = "antes-de-restaurar-";

    /// <summary>Lo menos que se deja libre en el disco, además de la copia del respaldo: para migrar y seguir vendiendo.</summary>
    private const long MargenMinimo = 64L * 1024 * 1024;

    /// <summary>Con los pasos y los tipos por su nombre: el pedido se lee en el Bloc de notas, y restaurar.ps1 escribe el suyo así.</summary>
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() },
    };

    private readonly Lock _candado = new();
    private PedidoDeRestauracion? _alArrancar;
    private RestauracionDto? _ultima;

    /// <summary>
    /// La copia del respaldo pasó la revisión en este mismo arranque (<see cref="CopiarYRevisar"/>): antes de ponerla no se vuelve a
    /// revisar (la revisión completa de una base grande tarda; Windows espera unos 30 s a que el servicio arranque). Solo la que dejó
    /// un arranque anterior se revisa otra vez.
    /// </summary>
    private bool _copiaRevisadaAqui;

    /// <summary>El archivo de la base; nada si está en memoria (entonces no hay qué restaurar).</summary>
    public string? Base { get; } = Archivo(cadenaConexion);

    /// <summary>El pedido (<c>pos.db.restaurar</c>), junto a la base.</summary>
    public string? Pedido => Base is null ? null : Base + ".restaurar";

    /// <summary>La copia del respaldo mientras se revisa (<c>pos.db.restaurando</c>).</summary>
    private string? Copia => Base is null ? null : Base + ".restaurando";

    /// <summary>Dónde se guardan los respaldos (los mismos de <see cref="ServicioRespaldos"/>).</summary>
    public string CarpetaRespaldos => carpetaRespaldos;

    /// <summary>
    /// La que se pidió y espera a que el servicio vuelva a arrancar, o la que se hizo (o no se pudo hacer) al arrancar esta vez:
    /// Configuración › Respaldos lo dice. Vacía si no hay ninguna.
    /// </summary>
    public RestauracionDto? Ultima
    {
        get
        {
            lock (_candado)
                return _ultima;
        }
    }

    /// <summary>
    /// Lo que tiene que haber libre en el disco de la base para restaurar un respaldo de <paramref name="bytes"/> (revisión del PR
    /// #136): la copia, y lugar para que el servicio migre la base y siga escribiendo (la mitad del respaldo, nunca menos de 64 MB).
    /// restaurar.ps1 pide lo mismo.
    /// </summary>
    public static long EspacioNecesario(long bytes) => bytes + Math.Max(MargenMinimo, bytes / 2);

    private DateTime Ahora => reloj.GetUtcNow().UtcDateTime;

    private static string? Archivo(string cadenaConexion)
    {
        var datos = new SqliteConnectionStringBuilder(cadenaConexion);
        return datos.Mode == SqliteOpenMode.Memory || datos.DataSource is "" or ":memory:" ? null : Path.GetFullPath(datos.DataSource);
    }

    // ── La lista y el pedido (la API) ───────────────────────────────────────

    /// <summary>Los respaldos de la carpeta, el más reciente primero, con el de antes del apagón señalado (si la base está dañada).</summary>
    public IReadOnlyList<RespaldoGuardadoDto> Listar(string? deAntesDelApagon = null)
    {
        var suyo = deAntesDelApagon is null ? null : Path.GetFileName(deAntesDelApagon);
        return Respaldos.Listar(carpetaRespaldos).Select(r => r with { DeAntesDelApagon = r.Archivo == suyo }).ToList();
    }

    /// <summary>
    /// Deja el pedido de restaurar <paramref name="archivo"/> (que quien llama ya revisó quién lo pide): el respaldo tiene que estar
    /// en la carpeta, caber en el disco, pasar la revisión completa y no ser de una versión más nueva del programa; si no,
    /// <see cref="InvalidOperationException"/> con el porqué y no se pide nada. Si ya había uno pedido, este lo reemplaza. El
    /// servicio lo hace al volver a arrancar (<see cref="SiSePidio"/>), y antes lo vuelve a revisar todo.
    /// </summary>
    public RestauracionDto Pedir(string archivo, Guid usuarioId, Guid cajaId, Guid sucursalId, bool reinicioAutomatico)
    {
        if (Pedido is not { } pedido)
            throw new InvalidOperationException("La base de este servicio no es un archivo: no hay qué restaurar.");
        var ruta = Respaldos.Ruta(carpetaRespaldos, archivo);
        if ((NoCabe(ruta, archivo) ?? NoSirve(ruta, archivo)) is { } porque)
        {
            log.LogWarning("No se pidió restaurar {Respaldo}: {Porque}", ruta, porque);
            throw new InvalidOperationException(porque);
        }
        var nuevo = new PedidoDeRestauracion(Guid.NewGuid(), archivo, Respaldos.TipoDe(archivo), File.GetLastWriteTimeUtc(ruta), usuarioId, cajaId,
            sucursalId, Ahora, reinicioAutomatico);
        lock (_candado)
        {
            Escribir(pedido, nuevo);
            _ultima = Dto(nuevo);
            log.LogWarning("Se pidió restaurar el respaldo {Respaldo} (usuario {Usuario}, caja {Caja}): {Cuando}.", ruta, usuarioId, cajaId,
                reinicioAutomatico ? "el servicio se detiene y Windows lo vuelve a arrancar" : "se restaura la próxima vez que arranque el servicio");
            return _ultima;
        }
    }

    /// <summary>
    /// Quita el pedido mientras el servicio no ha vuelto a arrancar (sin el reinicio automático: la caja del navegador; o si la
    /// respuesta del pedido no pudo salir). Devuelve el que se quitó; nada si no había.
    /// </summary>
    public RestauracionDto? Cancelar()
    {
        lock (_candado)
        {
            if (Pedido is not { } pedido || _ultima is not { Pendiente: true } pendiente || !File.Exists(pedido))
                return null;
            File.Delete(pedido);
            _ultima = null;
            log.LogWarning("Se canceló la restauración del respaldo {Respaldo} que se había pedido.", pendiente.Archivo);
            return pendiente;
        }
    }

    // ── Al arrancar ──────────────────────────────────────────────────────────

    /// <summary>
    /// Al arrancar, antes de revisar la base y de migrarla: si hay un pedido, restaura el respaldo (ver la clase). Si el respaldo no
    /// sirve (no está, no cabe, no pasa la revisión) no toca la base, o la regresa a su lugar, y queda dicho. Si no se puede apartar la
    /// base de antes o poner la copia (un archivo ocupado), o si el pedido no se puede leer, el servicio no arranca: así nunca abre una
    /// base a medias, y al volver a arrancar sigue donde se quedó. Tampoco arranca si a media restauración falta la base: nunca con
    /// una vacía (revisión del PR #136).
    /// </summary>
    public void SiSePidio()
    {
        if (Pedido is not { } archivoPedido)
            return;
        if (!File.Exists(archivoPedido))
        {
            NoArrancarSinLaBase(null, conPedido: false);
            return;
        }
        PedidoDeRestauracion pedido;
        try
        {
            pedido = JsonSerializer.Deserialize<PedidoDeRestauracion>(File.ReadAllText(archivoPedido), Json)
                ?? throw new JsonException("El pedido está vacío.");
            // Solo un nombre, junto a la base: con una ruta, la base de antes se iría a donde dijera el archivo (auditoría, 2026-11-04).
            if (pedido.Carpeta is { } carpeta && (carpeta is "." or ".." || Path.GetFileName(carpeta) != carpeta))
                throw new JsonException($"La carpeta del pedido no es un nombre: {carpeta}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // No se sabe por dónde iba: arrancar podría abrir la base a media restauración, o hacer una vacía (revisión del PR #136).
            // Windows lo vuelve a arrancar en unos segundos; para entonces el antivirus ya lo soltó.
            log.LogCritical(ex, "El pedido de restaurar {Pedido} no se pudo leer: el servicio no arranca, para no abrir la base a media restauración. "
                + "Windows lo vuelve a intentar en unos segundos.", archivoPedido);
            throw;
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            // Mejor no restaurar que restaurar algo que no se entiende: se aparta y se dice. Si además falta la base, no se arranca.
            var apartado = $"{archivoPedido}.no-se-entendio-{HoraMexico.ALocal(Ahora):yyyy-MM-dd_HH.mm.ss}";
            log.LogError(ex, "El pedido de restaurar {Pedido} no se entiende: no se restaura nada y se aparta en {Apartado}.", archivoPedido, apartado);
            Mover(archivoPedido, apartado);
            NoArrancarSinLaBase(null, conPedido: true);
            return;
        }
        if (pedido.Paso is PasoDeRestauracion.Puesta or PasoDeRestauracion.Fallida)
        {
            // Ya se hizo (o no se pudo), o lo puso restaurar.ps1: lo de después de migrar lo termina DespuesDeMigrarAsync.
            if (pedido.PorElScript)
                log.LogWarning("restaurar.ps1 puso el respaldo {Archivo}; la base de antes quedó en {Carpeta}. Al arrancar se revisa la base.",
                    pedido.Archivo, CarpetaDe(pedido));
            Recordar(pedido);
            NoArrancarSinLaBase(pedido, conPedido: true);
            if (pedido is { PorElScript: true, Paso: PasoDeRestauracion.Puesta })
                NoArrancarConUnaVersionMasNueva(pedido);
            return;
        }
        var cronometro = Stopwatch.StartNew();
        log.LogWarning("Se pidió restaurar el respaldo {Archivo} de {Cuando:dd/MM/yyyy HH:mm} ({Paso}): se restaura antes de abrir la base.",
            pedido.Archivo, HoraMexico.ALocal(pedido.FechaUtc), pedido.Paso);
        if (pedido.Paso == PasoDeRestauracion.Pedida)
        {
            // Lo que falle aquí no tocó la base de ahora: se sigue con ella, y la pantalla y la bitácora dicen por qué.
            try
            {
                CopiarYRevisar(pedido);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or SqliteException)
            {
                Fallar(archivoPedido, pedido, ex.Message, ex);
                return;
            }
            var copiada = pedido with { Paso = PasoDeRestauracion.Copiada, Carpeta = pedido.Carpeta ?? CarpetaNueva() };
            try
            {
                Escribir(archivoPedido, copiada);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Sin poder anotar el paso no se sigue (un corte después no sabría por dónde iba): la copia se borra y la base se queda.
                BorrarCopiaSiSePuede();
                Fallar(archivoPedido, pedido, $"No se pudo anotar el paso en {archivoPedido} ({ex.Message}).", ex);
                return;
            }
            pedido = copiada;
        }
        // Desde aquí se mueve la base de antes: lo que falle (un archivo ocupado) detiene el arranque y el siguiente sigue en el mismo
        // paso, sin abrir nunca una base a medias.
        try
        {
            if (pedido.Paso == PasoDeRestauracion.Copiada)
            {
                ApartarLaDeAntes(pedido);
                pedido = pedido with { Paso = PasoDeRestauracion.Apartada };
                Escribir(archivoPedido, pedido);
            }
            if (pedido.Paso == PasoDeRestauracion.Apartada)
            {
                if (PonerLaCopia(pedido) is { } fallo)
                {
                    Fallar(archivoPedido, pedido, fallo, null);
                    NoArrancarSinLaBase(pedido, conPedido: true);
                    return;
                }
                pedido = pedido with { Paso = PasoDeRestauracion.Puesta, HechaUtc = Ahora };
                try
                {
                    Escribir(archivoPedido, pedido);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Ya quedó: si el pedido sigue diciendo «Apartada», el siguiente arranque ve que la copia ya es la base y sigue.
                    log.LogError(ex, "El respaldo {Archivo} ya es la base, pero no se pudo anotar en {Pedido}: al volver a arrancar se ve que ya quedó.",
                        pedido.Archivo, archivoPedido);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            log.LogCritical(ex, "No se pudo terminar de restaurar el respaldo {Archivo} (paso: {Paso}): el servicio no arranca para no abrir la base a "
                + "medias, y al volver a arrancar sigue donde se quedó. La base de antes está en {Carpeta}. Si sigue sin arrancar, en esta PC, como "
                + "administrador: restaurar.ps1.", pedido.Archivo, pedido.Paso, CarpetaDe(pedido));
            throw;
        }
        Recordar(pedido);
        NoArrancarSinLaBase(pedido, conPedido: true);
        log.LogWarning("Se restauró el respaldo {Archivo} en {Ms} ms: la base de antes (con su -wal, su -shm y sus marcas) quedó en {Carpeta}; "
            + "se borra pasados los días de historia de los respaldos, y lo de después del respaldo se saca de ahí con «rescatar». Ahora se migra "
            + "como siempre.", pedido.Archivo, cronometro.ElapsedMilliseconds, CarpetaDe(pedido));
    }

    /// <summary>
    /// Ya migrada la base: si al arrancar se restauró un respaldo, se anota en su bitácora (con quien lo pidió, si está en esa base)
    /// y lo pendiente del puente con eleventa queda como «ya se intentó» (ver abajo); si no se pudo, se anota en la base de ahora.
    /// Después se quita el pedido. Lo que falle aquí queda en el registro y no detiene el arranque; el pedido se queda, y al volver a
    /// arrancar se intenta otra vez (revisión del PR #136): lo anotado no se repite, va con el Id del pedido. Devuelve si la base es un
    /// respaldo recién puesto (para hacerle su respaldo, <see cref="ServicioRespaldos.HacerAlRestaurar"/>).
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>El piloto con eleventa.</b> Restaurar la base del POS no toca eleventa: la bandeja de salida (<c>EnviosAEleventa</c>)
    /// regresa como estaba en el respaldo, y lo que el puente mandó después vuelve a estar pendiente (con sus intentos de entonces,
    /// muchas veces ninguno). No se manda dos veces: cada intento busca primero en eleventa, dentro de la misma transacción, la
    /// marca de lo suyo (la venta por <c>CAJA_ID</c> y <c>CREADO_EN</c>, la devolución por su ticket y <c>DEVUELTO_EN</c>, la
    /// entrada o salida por su caja, su tipo y <c>CUANDO_FUE</c>); si ya está, queda como enviado sin escribir nada, y sin cambiarle
    /// el folio que ya salió impreso (revisión del PR #136). Pero hay cuatro lugares que toman «nunca se intentó» como «no llegó a
    /// eleventa»: cancelar aquí una venta que no se ha mandado (se descarta sin buscarla), «dejar por revisar» (pide anotarla a
    /// mano), la lectura de las existencias (la vuelve a restar) y la búsqueda de un folio de eleventa (la toma por ajena). Por eso
    /// aquí todo lo pendiente queda con al menos un intento: así esos cuatro también la buscan en eleventa antes. Lo que de verdad
    /// nunca llegó se manda en cuanto toca, como siempre.
    /// </para>
    /// </remarks>
    public async Task<bool> DespuesDeMigrarAsync(PosDbContext db, CancellationToken ct = default)
    {
        PedidoDeRestauracion? pedido;
        lock (_candado)
            pedido = _alArrancar;
        if (pedido is null || Pedido is not { } archivoPedido)
            return false;
        var restaurada = pedido.Paso == PasoDeRestauracion.Puesta;
        try
        {
            if (restaurada)
            {
                var marcados = await db.EnviosAEleventa.Where(e => e.Estado == EstadoEnvioEleventa.Pendiente && e.Intentos == 0)
                    .ExecuteUpdateAsync(s => s.SetProperty(e => e.Intentos, 1), ct);
                if (marcados > 0)
                    log.LogWarning("Lo pendiente del puente con eleventa que regresó con el respaldo ({Marcados}) quedó como «ya se intentó»: antes de "
                        + "mandarlo, descartarlo o dejarlo por revisar se busca en eleventa, por si ya había llegado.", marcados);
                // Un respaldo regresa la base en el tiempo: otra época, para que el central no mezcle lo de antes con lo de ahora (el
                // servidor central, paso 1). La mudanza es la misma base en otra PC: conserva la suya. Una sola vez por pedido: se
                // guarda junto con su renglón de la bitácora (que va con el Id del pedido), y si ese renglón ya está no se cambia otra
                // vez; así, si no se pudo quitar el pedido, el siguiente arranque no saca otra época (revisión del PR #265).
                if (DeQuienSeMudo(pedido) is null && !await db.Bitacora.AnyAsync(b => b.Id == pedido.Id, ct))
                    await IdentidadDeLaInstalacion.NuevaEpocaAsync(db, ct);
                // La mudanza de la base de otra PC (el instalador, 2026-11-11) dice de quién es, y no que el servicio no arrancaba.
                await AnotarAsync(db, pedido, (DeQuienSeMudo(pedido) is { } equipo ? $"Se mudó aquí la base de {equipo} (respaldo {pedido.Archivo})"
                    : pedido.PorElScript ? $"Con restaurar.ps1 (el servicio no arrancaba) se restauró {Descripcion(pedido)}"
                    : $"Restauró {Descripcion(pedido)}") + $". La base de antes quedó en {CarpetaDe(pedido)}", ct);
            }
            else if (pedido.Paso == PasoDeRestauracion.Fallida)
                await AnotarAsync(db, pedido, $"No se restauró {Descripcion(pedido)}: {pedido.Fallo}", ct);
        }
        catch (Exception ex) when (ex is SqliteException or DbUpdateException or InvalidOperationException)
        {
            log.LogError(ex, "No se pudo anotar la restauración de {Archivo} en la bitácora ni revisar lo del puente: el pedido {Pedido} se queda, "
                + "y al volver a arrancar se intenta otra vez.", pedido.Archivo, archivoPedido);
            lock (_candado)
                _alArrancar = null;
            return restaurada;
        }
        try
        {
            File.Delete(archivoPedido);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.LogError(ex, "No se pudo quitar el pedido {Pedido}: al volver a arrancar se revisa otra vez (lo anotado no se repite).", archivoPedido);
        }
        lock (_candado)
            _alArrancar = null;
        return restaurada;
    }

    // ── Los pasos ────────────────────────────────────────────────────────────

    /// <summary>
    /// El respaldo, copiado junto a la base y escrito en el disco de una vez; después, la revisión de la copia (la base que va a
    /// quedar). Antes, que quepa. Si algo falla (no cabe, el disco se llenó a media copia, la copia no pasó la revisión), la copia se
    /// borra ahí mismo, para no dejar el disco lleno (revisión del PR #136; es solo eso: el respaldo se queda), y sale la excepción con
    /// el porqué.
    /// </summary>
    private void CopiarYRevisar(PedidoDeRestauracion pedido)
    {
        var respaldo = Respaldos.Ruta(carpetaRespaldos, pedido.Archivo);
        var copia = Copia!;
        _copiaRevisadaAqui = false;
        BorrarCopia();
        if (NoCabe(respaldo, pedido.Archivo) is { } noCabe)
            throw new InvalidOperationException(noCabe);
        try
        {
            using (var origen = new FileStream(respaldo, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var destino = new FileStream(copia, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                origen.CopyTo(destino);
                destino.Flush(flushToDisk: true);
            }
            if (NoSirve(copia, pedido.Archivo) is { } noSirve)
                throw new InvalidOperationException(noSirve);
        }
        catch
        {
            BorrarCopiaSiSePuede();
            throw;
        }
        _copiaRevisadaAqui = true;
        log.LogInformation("El respaldo {Respaldo} se copió en {Copia} y pasó la revisión completa.", respaldo, copia);
    }

    /// <summary>Por qué no cabe el respaldo en el disco de la base; vacío si cabe (o si Windows no dice cuánto hay libre).</summary>
    private string? NoCabe(string respaldo, string archivo)
    {
        var necesario = EspacioNecesario(new FileInfo(respaldo).Length);
        if (espacio.Libre(CarpetaDeLaBase) is not { } libre || libre >= necesario)
            return null;
        return $"No hay espacio en el disco de la caja principal para restaurar el respaldo {archivo}: hacen falta {RespaldoDto.TamanoDe(necesario)} "
            + $"libres (la copia del respaldo y lugar para seguir trabajando) y hay {RespaldoDto.TamanoDe(libre)}. Libera espacio (o lleva respaldos "
            + "viejos a una USB) y vuelve a intentarlo.";
    }

    /// <summary>
    /// La revisión de un respaldo (o de su copia) antes de que sea la base: la completa de SQLite (también que cada índice cuadre con
    /// su tabla) y que no lo haya hecho una versión más nueva del programa, con cambios en la base que esta no sabe llenar (revisión
    /// del PR #136). Vacío si sirve; si no, por qué.
    /// </summary>
    private string? NoSirve(string ruta, string archivo)
    {
        var cadena = CadenaDe(ruta);
        var revision = revisionCompleta.Revisar(cadena);
        if (!BaseDeDatos.EstaSana(revision))
        {
            log.LogWarning("El respaldo {Archivo} ({Ruta}) no pasó la revisión completa (PRAGMA integrity_check): {Revision}", archivo, ruta,
                string.Join(" | ", revision));
            return $"El respaldo {archivo} no pasó la revisión ({revision.FirstOrDefault()}): elige otro.";
        }
        IReadOnlyList<string> desconocidas;
        try
        {
            desconocidas = BaseDeDatos.MigracionesDesconocidas(cadena);
        }
        catch (SqliteException ex)
        {
            log.LogWarning(ex, "No se pudieron leer las migraciones del respaldo {Archivo} ({Ruta}).", archivo, ruta);
            return $"El respaldo {archivo} no se pudo leer ({ex.Message}): elige otro.";
        }
        if (desconocidas.Count == 0)
            return null;
        log.LogWarning("El respaldo {Archivo} lo hizo una versión más nueva del programa: tiene {Migraciones}, que esta no conoce.", archivo,
            string.Join(", ", desconocidas));
        return $"El respaldo {archivo} lo hizo una versión más nueva del programa (su base tiene "
            + (desconocidas.Count == 1 ? "un cambio" : $"{desconocidas.Count} cambios") + " que esta no conoce): actualiza el programa de la caja "
            + "principal antes de restaurarlo, o elige uno de antes.";
    }

    /// <summary>
    /// La base de ahora y lo que la acompaña, a su carpeta (un cambio de nombre en el mismo disco: un momento), la base primero: si se
    /// corta a la mitad, falta la base y no se arranca sin ella. Lo que ya se movió en un intento anterior ya no está; lo que llegara a
    /// estar en la carpeta con el mismo nombre no se pisa.
    /// </summary>
    private void ApartarLaDeAntes(PedidoDeRestauracion pedido)
    {
        var carpeta = CarpetaDe(pedido);
        Directory.CreateDirectory(carpeta);
        foreach (var final in LoDeLaBase)
        {
            var origen = Base! + final;
            if (!File.Exists(origen))
                continue;
            var destino = Libre(Path.Combine(carpeta, Path.GetFileName(origen)));
            Mover(origen, destino);
            log.LogInformation("{Origen} → {Destino}", origen, destino);
        }
    }

    /// <summary>
    /// En «Apartada» (la base de antes ya está en su carpeta): la copia del respaldo pasa a ser la base. Devuelve por qué no se pudo
    /// (entonces la base de antes ya regresó a su lugar), o nada si quedó. Se puede repetir después de un corte en cualquier momento
    /// (revisión del PR #136):
    /// <list type="bullet">
    /// <item>la copia ya es la base (se cortó justo después de ponerla, o no se pudo anotar «Puesta»): no se toca nada, y la base se
    /// revisa al arrancar (con la marca de la base dañada, que quita esa revisión si pasa);</item>
    /// <item>la copia está, pero puede estar a medias (se cortó mientras se volvía a copiar): se revisa antes de ponerla y, si no
    /// pasa, se copia otra vez;</item>
    /// <item>en el lugar de la base hay algo que no es la de antes: se aparta también, a la misma carpeta, sin pisar nada;</item>
    /// <item>el respaldo ya no se puede poner (ya no está, no pasa la revisión, no cabe): la base de antes regresa a su lugar.</item>
    /// </list>
    /// </summary>
    private string? PonerLaCopia(PedidoDeRestauracion pedido)
    {
        var base_ = Base!;
        var copia = Copia!;
        if (File.Exists(base_) && !File.Exists(copia))
        {
            if (!File.Exists(Path.Combine(CarpetaDe(pedido), Path.GetFileName(base_))))
            {
                // La base de antes ya regresó a su lugar: un arranque anterior no pudo poner el respaldo y no alcanzó a anotarlo.
                log.LogWarning("La base de antes ya había regresado a su lugar ({Base}): el respaldo {Archivo} no se restauró.", base_, pedido.Archivo);
                return "No se pudo poner el respaldo (el porqué quedó en el registro del servicio).";
            }
            log.LogWarning("La copia del respaldo {Archivo} ya era la base (se cortó justo después de ponerla): se sigue desde ahí, y la base se revisa "
                + "al arrancar.", pedido.Archivo);
            MarcarParaRevisar($"La copia del respaldo {pedido.Archivo} ya era la base al volver a arrancar ({Ahora:O}): se revisa al arrancar.");
            return null;
        }
        try
        {
            if (LoQueEstorba().Any())
            {
                log.LogWarning("En el lugar de la base hay algo que no es la de antes (la de antes ya está en {Carpeta}): se aparta también.", CarpetaDe(pedido));
                ApartarLaDeAntes(pedido);
            }
            if (!File.Exists(copia) || (!_copiaRevisadaAqui && NoSirve(copia, pedido.Archivo) is not null))
            {
                if (File.Exists(copia))
                    log.LogWarning("La copia del respaldo {Copia} no pasó la revisión (se cortó mientras se copiaba): se copia otra vez.", copia);
                CopiarYRevisar(pedido);
            }
            Mover(copia, base_);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or SqliteException)
        {
            log.LogError(ex, "No se pudo poner el respaldo {Archivo}: la base de antes regresa a su lugar.", pedido.Archivo);
            BorrarCopiaSiSePuede();
            RegresarLaDeAntes(pedido);
            return ex.Message;
        }
    }

    /// <summary>Lo que hay en el lugar de la base (la base, su -wal, su -shm, su diario o sus marcas).</summary>
    private IEnumerable<string> LoQueEstorba() => LoDeLaBase.Select(final => Base! + final).Where(File.Exists);

    /// <summary>
    /// El respaldo no se pudo poner: la base de antes regresa a su lugar desde su carpeta, con su -wal, su -shm y sus marcas, como
    /// estaba. Primero lo que la acompaña y la base al final: si se corta a la mitad, la base nunca queda sin su -wal (ni se arranca
    /// sin ella). Lo que llegara a estar en su lugar se aparta a la carpeta: nunca se pisa nada ni se mezcla con la de antes.
    /// </summary>
    private void RegresarLaDeAntes(PedidoDeRestauracion pedido)
    {
        var carpeta = CarpetaDe(pedido);
        var nombre = Path.GetFileName(Base!);
        foreach (var final in LoDeLaBase.Skip(1).Append(""))
        {
            var aparte = Path.Combine(carpeta, nombre + final);
            if (!File.Exists(aparte))
                continue;
            var lugar = Base! + final;
            if (File.Exists(lugar))
            {
                var otro = Libre(aparte);
                Mover(lugar, otro);
                log.LogWarning("{Lugar} no es de la base de antes: se aparta en {Otro}.", lugar, otro);
            }
            Mover(aparte, lugar);
            log.LogInformation("{Origen} → {Destino}", aparte, lugar);
        }
    }

    /// <summary>
    /// Deja la marca de la base dañada para que la revisión al arrancar (<see cref="RevisionAlArrancar"/>) revise la base; si pasa, la
    /// quita. Como la deja restaurar.ps1. Si no se puede escribir, queda en el registro.
    /// </summary>
    private void MarcarParaRevisar(string porque)
    {
        try
        {
            File.WriteAllText(Base! + ".danada", porque);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.LogWarning(ex, "No se pudo dejar la marca para revisar la base al arrancar.");
        }
    }

    /// <summary>
    /// No se pudo restaurar, y la base de ahora sigue en su lugar (no se tocó, o ya regresó): queda en el pedido como «Fallida», para la
    /// pantalla y la bitácora. Si ni eso se puede escribir (el disco lleno), se quita el pedido, así no se vuelve a intentar en cada
    /// arranque (revisión del PR #136); la pantalla y la bitácora lo dicen igual.
    /// </summary>
    private void Fallar(string archivoPedido, PedidoDeRestauracion pedido, string fallo, Exception? ex)
    {
        var fallida = pedido with { Paso = PasoDeRestauracion.Fallida, Fallo = fallo };
        Recordar(fallida);
        log.LogError(ex, "No se restauró el respaldo {Archivo}: {Fallo} La base de ahora se queda como estaba.", pedido.Archivo, fallo);
        try
        {
            Escribir(archivoPedido, fallida);
        }
        catch (Exception otra) when (otra is IOException or UnauthorizedAccessException)
        {
            log.LogError(otra, "No se pudo anotar en {Pedido} que no se restauró: se quita el pedido, para no volver a intentarlo en cada arranque.", archivoPedido);
            try
            {
                File.Delete(archivoPedido);
            }
            catch (Exception tampoco) when (tampoco is IOException or UnauthorizedAccessException)
            {
                log.LogError(tampoco, "Tampoco se pudo quitar el pedido {Pedido}: se vuelve a intentar al volver a arrancar.", archivoPedido);
            }
        }
    }

    /// <summary>
    /// Nunca se arranca con una base vacía a media restauración (revisión del PR #136): si falta la base y hay rastro de una
    /// restauración (el pedido, o la copia del respaldo), el servicio no arranca, y el registro (el de eventos de Windows) dice dónde
    /// está cada cosa. Sin rastro (la primera vez que arranca), sigue: la migración hace la base.
    /// </summary>
    private void NoArrancarSinLaBase(PedidoDeRestauracion? pedido, bool conPedido)
    {
        if (Base is not { } base_ || File.Exists(base_))
            return;
        // Falta porque la migración del arranque anterior se cortó mientras regresaba su respaldo (auditoría 2, A12-02): la pone
        // MigracionConRespaldo.AlArrancar, justo después de esto (revisión del #326). Si no se puede, ese tampoco arranca.
        if (MigracionConRespaldo.TerminaDeRegresar(base_))
        {
            log.LogWarning("No está la base ({Base}), pero quedó a la mitad de regresar su respaldo de antes de migrar: se pone al revisar el arranque.", base_);
            return;
        }
        var copia = File.Exists(Copia);
        if (!conPedido && !copia)
            return;
        var nombre = Path.GetFileName(base_);
        var carpetas = pedido?.Carpeta is not null ? [CarpetaDe(pedido)]
            : Directory.Exists(CarpetaDeLaBase) ? Directory.GetDirectories(CarpetaDeLaBase, PrincipioCarpeta + "*").OrderDescending(StringComparer.Ordinal).ToArray()
            : Array.Empty<string>();
        var deAntes = carpetas.Select(c => Path.Combine(c, nombre)).FirstOrDefault(File.Exists);
        var mensaje = $"No está la base ({base_}) y quedó una restauración a medias: el servicio no arranca, para no empezar con una base vacía."
            + (deAntes is null ? "" : $" La base de antes está en {deAntes}.")
            + (copia ? $" La copia del respaldo está en {Copia}." : "")
            + " Para seguir, en esta PC, como administrador: restaurar.ps1 (pone un respaldo), o regresar la base de antes a su lugar.";
        log.LogCritical("{Mensaje}", mensaje);
        throw new InvalidOperationException(mensaje);
    }

    /// <summary>
    /// El respaldo que puso restaurar.ps1 lo hizo una versión más nueva del programa (revisión del PR #136): el script no lo puede
    /// revisar (PowerShell no abre la base), así que se revisa aquí, antes de migrar. Con cambios en la base que esta versión no
    /// conoce no se arranca (una columna nueva que esta no llena haría fallar los cobros): el registro (el de eventos de Windows, que
    /// el script enseña) dice qué hacer. Una base que ni se puede leer la dice la revisión de al arrancar.
    /// </summary>
    private void NoArrancarConUnaVersionMasNueva(PedidoDeRestauracion pedido)
    {
        if (Base is not { } base_ || !File.Exists(base_))
            return;
        IReadOnlyList<string> desconocidas;
        try
        {
            desconocidas = BaseDeDatos.MigracionesDesconocidas(CadenaDe(base_));
        }
        catch (SqliteException)
        {
            return;
        }
        if (desconocidas.Count == 0)
            return;
        var mensaje = $"restaurar.ps1 puso el respaldo {pedido.Archivo}, que lo hizo una versión más nueva del programa (su base tiene "
            + $"{string.Join(", ", desconocidas)}, que esta no conoce): el servicio no arranca con él. Actualiza el programa, o corre "
            + $"restaurar.ps1 otra vez y elige uno de antes. La base de antes está en {CarpetaDe(pedido)}.";
        log.LogCritical("{Mensaje}", mensaje);
        throw new InvalidOperationException(mensaje);
    }

    /// <summary>Cambia de nombre, con unos intentos: el antivirus puede tener abierto un momento un archivo recién copiado.</summary>
    private static void Mover(string origen, string destino)
    {
        for (var intento = 1; ; intento++)
        {
            try
            {
                File.Move(origen, destino);
                return;
            }
            catch (Exception ex) when ((ex is IOException or UnauthorizedAccessException) && intento < 5 && File.Exists(origen))
            {
                Thread.Sleep(TimeSpan.FromSeconds(1));
            }
        }
    }

    /// <summary>La ruta, o la misma con -2, -3… si ya hay algo con ese nombre: nunca se pisa nada.</summary>
    private static string Libre(string ruta)
    {
        if (!File.Exists(ruta) && !Directory.Exists(ruta))
            return ruta;
        for (var n = 2; ; n++)
        {
            var otra = $"{ruta}-{n}";
            if (!File.Exists(otra) && !Directory.Exists(otra))
                return otra;
        }
    }

    private void BorrarCopia()
    {
        foreach (var final in new[] { "", "-wal", "-shm", "-journal" })
        {
            if (File.Exists(Copia + final))
                File.Delete(Copia + final);
        }
    }

    private void BorrarCopiaSiSePuede()
    {
        try
        {
            BorrarCopia();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.LogWarning(ex, "No se pudo borrar la copia del respaldo {Copia}: se borra la próxima vez que se restaure.", Copia);
        }
    }

    /// <summary>La carpeta para la base de antes, junto a ella, con la hora: si ya hay una así, con -2, -3…</summary>
    private string CarpetaNueva() =>
        Path.GetFileName(Libre(Path.Combine(CarpetaDeLaBase, $"{PrincipioCarpeta}{HoraMexico.ALocal(Ahora):yyyy-MM-dd_HH.mm.ss}")));

    private string CarpetaDeLaBase => Path.GetDirectoryName(Base!) ?? ".";

    private string CarpetaDe(PedidoDeRestauracion pedido) => Path.Combine(CarpetaDeLaBase, pedido.Carpeta ?? "");

    private static string CadenaDe(string ruta) => new SqliteConnectionStringBuilder { DataSource = ruta, Pooling = false }.ToString();

    /// <summary>
    /// Escribe el pedido en el disco de una vez: aparte y con otro nombre al final, así nunca queda a medias. Con unos intentos (el
    /// antivirus); si no se pudo, no deja el temporal ocupando el disco (revisión del PR #136).
    /// </summary>
    private static void Escribir(string ruta, PedidoDeRestauracion pedido)
    {
        var temporal = ruta + ".tmp";
        var contenido = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(pedido, Json));
        for (var intento = 1; ; intento++)
        {
            try
            {
                using (var archivo = new FileStream(temporal, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    archivo.Write(contenido);
                    archivo.Flush(flushToDisk: true);
                }
                File.Move(temporal, ruta, overwrite: true);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                try
                {
                    File.Delete(temporal);
                }
                catch (Exception otra) when (otra is IOException or UnauthorizedAccessException)
                {
                    // Lo reemplaza el siguiente intento.
                }
                if (intento >= 3)
                    throw;
                Thread.Sleep(TimeSpan.FromSeconds(1));
            }
        }
    }

    private void Recordar(PedidoDeRestauracion pedido)
    {
        lock (_candado)
        {
            _alArrancar = pedido;
            _ultima = Dto(pedido);
        }
    }

    private RestauracionDto Dto(PedidoDeRestauracion p) =>
        new(p.Archivo, p.Tipo, HoraMexico.ALocal(p.FechaUtc), HoraMexico.ALocal(p.PedidaUtc),
            Pendiente: p.Paso is not (PasoDeRestauracion.Puesta or PasoDeRestauracion.Fallida), p.ReinicioAutomatico,
            p.HechaUtc is { } hecha ? HoraMexico.ALocal(hecha) : null, p.Carpeta is null || p.Paso == PasoDeRestauracion.Fallida ? null : CarpetaDe(p),
            p.Fallo);

    private string Descripcion(PedidoDeRestauracion p) => Dto(p).Descripcion;

    /// <summary>La PC de donde se mudó la base que se puso (<see cref="PedidoDeRestauracion.PorMudanza"/>); nada si no fue una mudanza.</summary>
    private static string? DeQuienSeMudo(PedidoDeRestauracion p) => p.PorMudanza?.Trim() is { Length: > 0 } equipo ? equipo : null;

    /// <summary>
    /// A la bitácora de la base que quedó, una vez (con el Id del pedido): con quien lo pidió y su caja si están en esa base (un
    /// respaldo de antes de darlos de alta no los tiene). Lo de restaurar.ps1 no trae sucursal: va a la de esta instalación
    /// (<see cref="IdentidadDeLaInstalacion"/>); lo de una mudanza tampoco (nadie de esta base la pidió), ni un respaldo sin la sucursal de quien
    /// lo pidió. Sin sucursal, solo queda en el registro. El renglón se guarda en el mismo paso que la época nueva, si se cambió.
    /// </summary>
    private async Task AnotarAsync(PosDbContext db, PedidoDeRestauracion pedido, string detalle, CancellationToken ct)
    {
        if (await db.Bitacora.AnyAsync(b => b.Id == pedido.Id, ct))
            return;
        // La sucursal de quien lo pidió; si el respaldo no la tiene (o lo pidió el script o la mudanza), la de esta instalación.
        var sucursal = await db.Sucursales.AnyAsync(s => s.Id == pedido.SucursalId, ct) ? pedido.SucursalId
            : await IdentidadDeLaInstalacion.SucursalAsync(db, ct);
        if (sucursal is not { } sucursalId)
        {
            // Sin sucursal tampoco hay fila de la instalación (si la hubiera, diría la suya): no hay época nueva que guardar.
            log.LogWarning("La base no dice de qué sucursal es: no se anota en la bitácora. {Detalle}", detalle);
            return;
        }
        var usuario = await db.Usuarios.AnyAsync(u => u.Id == pedido.UsuarioId, ct) ? pedido.UsuarioId : (Guid?)null;
        var caja = await db.Cajas.AnyAsync(c => c.Id == pedido.CajaId, ct) ? pedido.CajaId : (Guid?)null;
        db.Bitacora.Add(new Bitacora
        {
            Id = pedido.Id, SucursalId = sucursalId, CajaId = caja, UsuarioId = usuario, Accion = AccionControlada.ConfigurarTienda,
            Detalle = detalle, Resultado = pedido.Paso == PasoDeRestauracion.Fallida ? ResultadoBitacora.Negado : ResultadoBitacora.Hecho,
            FechaUtc = pedido.HechaUtc ?? Ahora,
        });
        await db.SaveChangesAsync(ct);
    }
}

/// <summary>
/// El reinicio del servicio para restaurar un respaldo. Como servicio de Windows se detiene y Windows lo vuelve a arrancar (las
/// acciones de recuperación que pone <c>instalar-servicio.ps1</c>: a los 5 s, otra vez a los 5 s y luego al minuto). En la caja
/// del navegador (desarrollo) no hay quién lo vuelva a arrancar: la restauración espera a la próxima vez que se arranque.
/// </summary>
public interface IReinicioDelServicio
{
    /// <summary>Windows lo vuelve a arrancar solo (corre como servicio de Windows).</summary>
    bool Automatico { get; }

    /// <summary>Se detiene para que Windows lo vuelva a arrancar; nada si no es <see cref="Automatico"/>.</summary>
    void Reiniciar();
}

/// <summary>
/// El de verdad. Se detiene con calma (las cajas que esperaban terminan, el puente con eleventa deja de mandar, la base se cierra
/// y se quita la marca de que está en uso) y, al final, termina el proceso con el código 1 antes de decirle a Windows que se
/// detuvo (<see cref="AlDetenerse"/>): para Windows es una falla, y con sus acciones de recuperación lo vuelve a arrancar. Si se
/// detuviera como siempre, el servicio de Windows de .NET le avisaría «detenido» con el código 0 y Windows no haría nada.
/// </summary>
public sealed class ReinicioComoServicioDeWindows(IHostApplicationLifetime vida, ILogger<ReinicioComoServicioDeWindows> log) : IReinicioDelServicio
{
    private int _pedido;

    public bool Automatico { get; } = WindowsServiceHelpers.IsWindowsService();

    /// <summary>Se pidió y ya se está deteniendo para eso.</summary>
    public bool Pedido => Volatile.Read(ref _pedido) == 1;

    public void Reiniciar()
    {
        if (!Automatico || Interlocked.Exchange(ref _pedido, 1) == 1)
            return;
        log.LogWarning("El servicio se detiene para restaurar un respaldo: Windows lo vuelve a arrancar en unos segundos.");
        vida.StopApplication();
    }

    /// <summary>
    /// Cuando ya se detuvo todo (el último aviso del apagado, antes de que el servicio de Windows de .NET le diga a Windows que se
    /// detuvo): si se pidió el reinicio, lo que tiene que quedar (<paramref name="antes"/>: quitar la marca de que la base está en
    /// uso) y salir con 1. Lo mismo si se detuvo porque un trabajo de fondo tronó (<paramref name="trabajoQueCayo"/>, auditoría 2, A3-03):
    /// se detuvo en orden, y Windows lo vuelve a arrancar igual que al restaurar.
    /// </summary>
    public void AlDetenerse(Action antes, string? trabajoQueCayo = null)
    {
        if (!Pedido && (trabajoQueCayo is null || !Automatico))
            return;
        antes();
        SqliteConnection.ClearAllPools();
        if (Pedido)
            log.LogWarning("Detenido para restaurar: sale con el código 1 para que Windows lo vuelva a arrancar.");
        else
            log.LogWarning("Detenido porque el trabajo de fondo {Trabajo} tronó: sale con el código 1 para que Windows lo vuelva a arrancar.", trabajoQueCayo);
        Environment.Exit(1);
    }
}
