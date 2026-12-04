using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PapeleriaPos.Nucleo.Central;

namespace PapeleriaPos.Datos.Central;

/// <summary>
/// El central cuadra (docs/propuestas/central-cuadre.md, «La réplica igual al original», «Cuando no coincide» y «El contrato»): recibe
/// el resumen de la base de una tienda, calcula el mismo resumen sobre su réplica con el mismo código
/// (<see cref="ResumenDeLaBase"/>) y contesta si son iguales. Que cuadra lo decide el central: de lo que dice la tienda solo se
/// comparan las cuentas, y sus nombres se buscan en el modelo.
/// <list type="bullet">
/// <item>De cada sucursal, un cuadre a la vez y sin hacer cola: su pase (<see cref="TomarElPase"/>), que es aparte del de los
/// lotes.</item>
/// <item>Con el candado de los lotes de esa sucursal: un lote y un cuadre no se cruzan; el que llega segundo espera.</item>
/// <item>Solo compara en el mismo instante: la réplica en la época y el cambio del resumen. Si no, «otro instante», que no es una
/// diferencia.</item>
/// <item>Solo compara con la misma estructura (la última migración). Si no, «sin comparar» o «espera», que tampoco lo son.</item>
/// <item>De las tablas que llegan con sus tramos, contesta el detalle: las llaves de los tramos que no coinciden.</item>
/// <item>Guarda cada cuadre en <c>central.db</c> (<see cref="CuadreDeSucursal"/>): nombres de tablas, nunca cuentas ni importes.</item>
/// <item>Una tabla que lleva <see cref="ContratoDelCuadre.RondasSinMejorar"/> rondas sin mejorar deja un aviso para el dueño, que se
/// quita solo cuando un cuadre coincide. Las rondas las cuenta el central con lo que guardó (<see cref="SinCorregirse"/>): no le
/// cree a la tienda cuántas lleva.</item>
/// </list>
/// El cuadre nunca escribe en la réplica.
/// </summary>
public sealed class CuadreDelCentral(string carpeta, ReplicasDelCentral replicas, ReceptorDeLotes receptor, TimeProvider reloj,
    ILogger<CuadreDelCentral> registro, OpcionesDelCuadre? opciones = null)
{
    /// <summary>Cuántos días se guarda cada cuadre en <c>central.db</c>.</summary>
    public const int DiasQueSeGuardan = 90;

    /// <summary>
    /// Lo más que una sucursal que ya cuadraba y sigue subiendo puede pasar sin un cuadre comparado: con más,
    /// <see cref="EstadoDelCuadre.SinCuadrar"/>.
    /// </summary>
    public static readonly TimeSpan SinCuadreMaximo = TimeSpan.FromHours(36);

    /// <summary>Los cuadres comparados de una época que se miran para contar rondas: de sobra para las que hacen falta.</summary>
    private const int ComparadosQueSeMiran = 200;

    private static readonly TimeSpan ReintentarConLaReplicaDanada = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan ReintentarConOtroEnCurso = TimeSpan.FromSeconds(5);

    /// <summary>Las estructuras que este central conoce: las migraciones de su programa.</summary>
    private static readonly Lazy<HashSet<string>> Estructuras = new(() =>
    {
        using var db = new PosDbContext(BaseDeDatos.Opciones("Data Source=:memory:"));
        return db.Database.GetMigrations().ToHashSet(StringComparer.Ordinal);
    });

    private static readonly Lazy<Dictionary<string, TablaQueSeResume>> DelModelo =
        new(() => ResumenDeLaBase.Tablas.ToDictionary(t => t.Nombre, StringComparer.Ordinal));

    /// <summary>Los dos resultados de un cuadre que sí se comparó, como se guardan.</summary>
    private static readonly string Cuadra = Nombre(ResultadoDelCuadre.Cuadra);
    private static readonly string Distinto = Nombre(ResultadoDelCuadre.Distinto);

    private readonly OpcionesDelCuadre _opciones = opciones ?? new OpcionesDelCuadre();
    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> _enCurso = new();
    private readonly AvisadorDelCentral _avisos = new(reloj, registro);

    /// <summary>
    /// El pase de una sucursal para cuadrar: de cada una, un cuadre a la vez y sin hacer cola (la tienda manda uno y espera la
    /// respuesta). Quien atiende la petición lo toma con la sucursal de la llave, antes de leer el cuerpo: otro a la par no ocupa
    /// memoria. Nulo si ya hay un cuadre de esa sucursal a medias; entonces se contesta <see cref="ConOtroEnCurso"/>. Se devuelve al
    /// desecharlo.
    /// <para>
    /// Es del cuadre, aparte de lo que lleva la cuenta de los lotes: un lote nunca se rechaza por culpa de un cuadre.
    /// </para>
    /// </summary>
    public PaseDelCuadre? TomarElPase(Guid sucursalDeLaLlave)
    {
        var enCurso = _enCurso.GetOrAdd(sucursalDeLaLlave, _ => new SemaphoreSlim(1, 1));
        return enCurso.Wait(0) ? new PaseDelCuadre(sucursalDeLaLlave, enCurso) : null;
    }

    /// <summary>Lo que se contesta cuando no hay pase: ya hay un cuadre de esa sucursal a medias.</summary>
    public static RecepcionDelCuadre ConOtroEnCurso =>
        new(429, new ErrorDelCentral("Ya hay un cuadre de esta sucursal a medias: el siguiente se manda al terminar."), ReintentarConOtroEnCurso);

    /// <summary>
    /// Recibe el cuerpo de un resumen (gzip, ya leído con su límite) de quien ya lo tiene en memoria: toma el pase de
    /// <paramref name="sucursalDeLaLlave"/> y, si lo hay, recibe.
    /// </summary>
    public async Task<RecepcionDelCuadre> RecibirAsync(Guid sucursalDeLaLlave, byte[] cuerpo, CancellationToken ct = default)
    {
        using var pase = TomarElPase(sucursalDeLaLlave);
        return pase is null ? ConOtroEnCurso : await RecibirAsync(pase, cuerpo, ct);
    }

    /// <summary>
    /// Recibe el cuerpo de un resumen (gzip, ya leído con su límite) que llegó con la llave de la sucursal de <paramref name="pase"/>.
    /// El pase lo devuelve quien lo tomó.
    /// </summary>
    public async Task<RecepcionDelCuadre> RecibirAsync(PaseDelCuadre pase, byte[] cuerpo, CancellationToken ct = default)
    {
        var sucursalDeLaLlave = pase.Sucursal;
        CabeceraDelCuadre cabecera;
        ResumenDelCuadre? resumen;
        try
        {
            var json = ContratoDelCuadre.Descomprimir(cuerpo);
            cabecera = ContratoDelCuadre.LeerCabecera(json);
            // De una versión del cuadre más nueva solo se lee la cabecera: lo demás puede tener otra forma.
            resumen = cabecera.Cuadre > ContratoDelCuadre.Cuadre ? null : ContratoDelCuadre.LeerResumen(json);
        }
        catch (ResumenRechazado ex)
        {
            registro.LogWarning("Un resumen del cuadre de {Sucursal} no se aceptó ({Http}): {Motivo}", sucursalDeLaLlave, ex.Http, ex.Message);
            return new RecepcionDelCuadre(ex.Http, new ErrorDelCentral(ex.Message));
        }
        if (cabecera.Sucursal != sucursalDeLaLlave)
            return new RecepcionDelCuadre(403, new ErrorDelCentral("El resumen es de otra sucursal: cada llave cuadra solo la réplica de la suya."));

        // El candado de los lotes: mientras se cuadra, ningún lote de esta sucursal se aplica, y al revés. Aquí adentro nunca se
        // recibe un lote: el candado no es reentrante.
        using var candado = await receptor.TomarElCandadoAsync(sucursalDeLaLlave, ct);
        _opciones.ConElCandado?.Invoke();
        try
        {
            return await CuadrarAsync(cabecera, resumen, ct);
        }
        catch (ReplicaDanada ex)
        {
            await using var central = new CentralDbContext(CentralDbContext.Opciones(carpeta));
            var sucursal = await central.Sucursales.SingleAsync(s => s.Id == ex.Sucursal, CancellationToken.None);
            _avisos.Avisar(central, ex.Sucursal, MotivosDeAviso.ReplicaDanada,
                $"La réplica de la sucursal «{sucursal.Nombre}» está dañada: no recibe lotes ni se puede cuadrar hasta que alguien la revise: {ex.Message}");
            await central.SaveChangesAsync(CancellationToken.None);
            return SinLaReplica();
        }
        catch (SqliteException ex)
        {
            // Una base que no se pudo leer o escribir (la réplica o central.db). No se contesta nada a medias: para la tienda es
            // «no hubo cuadre», y lo vuelve a mandar.
            registro.LogError("El cuadre de {Sucursal} no se pudo hacer: {Detalle}", sucursalDeLaLlave, ex.Message);
            return SinLaReplica();
        }
    }

    private async Task<RecepcionDelCuadre> CuadrarAsync(CabeceraDelCuadre cabecera, ResumenDelCuadre? resumen, CancellationToken ct)
    {
        await using var central = new CentralDbContext(CentralDbContext.Opciones(carpeta));
        var sucursal = await central.Sucursales.SingleAsync(s => s.Id == cabecera.Sucursal, ct);
        var ahora = reloj.GetUtcNow().UtcDateTime;
        var guardado = new CuadreDeSucursal
        {
            SucursalId = sucursal.Id, Epoca = cabecera.Epoca, Hasta = cabecera.Hasta, FechaUtc = ahora, Resultado = "",
            Estructura = resumen?.Estructura, Programa = resumen?.Programa,
        };

        // Una sucursal que todavía no sube nada no tiene réplica: no hay con qué comparar.
        if (!File.Exists(replicas.RutaDe(sucursal.Id)))
            return await ContestarAsync(central, sucursal, guardado, ResultadoDelCuadre.OtroInstante, Guid.Empty, 0, ct: ct);
        await using var replica = await replicas.AbrirAsync(sucursal.Id, ct);
        InstanteDeLaReplica instante;
        try
        {
            instante = ResumenDeLaBase.InstanteDeLaReplica(replica);
        }
        catch (InvalidOperationException ex)
        {
            // No dice de quién es ni en qué cambio va: no hay con qué comparar, y tampoco es una réplica que reciba lotes.
            throw new ReplicaDanada(sucursal.Id, ex.Message);
        }
        if (instante.Sucursal != sucursal.Id)
            throw new ReplicaDanada(sucursal.Id, "el archivo es la réplica de otra sucursal.");

        if (resumen is null)
        {
            registro.LogWarning("La sucursal {Sucursal} manda el cuadre {Suyo}, más nuevo que el del central ({Mio}): espera a que se actualice.",
                sucursal.Id, cabecera.Cuadre, ContratoDelCuadre.Cuadre);
            return await ContestarAsync(central, sucursal, guardado, ResultadoDelCuadre.Espera, instante.Epoca, instante.Hasta, ct: ct);
        }
        // El mismo instante: la réplica en la época y el cambio en que la tienda tomó su resumen. Si no, no se calcula nada.
        if (instante.Epoca != resumen.Epoca || instante.Hasta != resumen.Hasta)
            return await ContestarAsync(central, sucursal, guardado, ResultadoDelCuadre.OtroInstante, instante.Epoca, instante.Hasta, ct: ct);
        // La misma estructura: el central migra sus réplicas antes de que la tienda se actualice, y una migración puede dejar filas
        // distintas hasta que la tienda también migre. Una que el central no conoce es más nueva: espera, como la cuarentena.
        if (!string.Equals(instante.Estructura, resumen.Estructura, StringComparison.Ordinal))
            return await ContestarAsync(central, sucursal, guardado,
                Estructuras.Value.Contains(resumen.Estructura) ? ResultadoDelCuadre.SinComparar : ResultadoDelCuadre.Espera,
                instante.Epoca, instante.Hasta, ct: ct);

        // Qué se compara: las tablas que los dos lados resumen con las mismas columnas. Los nombres que llegaron solo se buscan en
        // el modelo; las consultas se arman con los del modelo.
        var sinComparar = new SortedSet<string>(StringComparer.Ordinal);
        var comparables = new Dictionary<string, TablaDelResumen>(StringComparer.Ordinal);
        foreach (var deLaTienda in resumen.Tablas)
            if (DelModelo.Value.TryGetValue(deLaTienda.Tabla, out var mia) && mia.Columnas.SequenceEqual(deLaTienda.Columnas, StringComparer.Ordinal))
                comparables.Add(deLaTienda.Tabla, deLaTienda);
            else
                sinComparar.Add(deLaTienda.Tabla);
        foreach (var mia in DelModelo.Value.Keys)
            if (!comparables.ContainsKey(mia))
                sinComparar.Add(mia);
        var tramosDeLaTienda = (resumen.Tramos ?? []).Where(t => comparables.ContainsKey(t.Tabla)).ToList();

        var (lectura, detalle) = await ResumenDeLaBase.DeLaReplicaConDetalleAsync(replica, tramosDeLaTienda, _opciones.LlavesDelDetalle, ct);
        // Con el candado, la réplica no cambió entre mirar su instante y leerla; si cambió, lo leído es de otro instante.
        if (lectura.Epoca != resumen.Epoca || lectura.Hasta != resumen.Hasta)
            return await ContestarAsync(central, sucursal, guardado, ResultadoDelCuadre.OtroInstante, lectura.Epoca, lectura.Hasta, ct: ct);

        var tramosDelCentral = lectura.Tramos.ToDictionary(t => t.Tabla, t => t.Tramos, StringComparer.Ordinal);
        var iguales = new List<string>();
        var distintas = new List<TablaDistinta>();
        foreach (var mia in lectura.Tablas)
        {
            if (!comparables.TryGetValue(mia.Tabla, out var suya))
                continue;
            if ((mia.Filas, mia.Suma) == (suya.Filas, suya.Suma))
                iguales.Add(mia.Tabla);
            else
                // En cuántos tramos no coincide, si llegaron: con eso se ve si una ronda mejoró.
                distintas.Add(new TablaDistinta(mia.Tabla, tramosDeLaTienda.FirstOrDefault(t => t.Tabla == mia.Tabla) is { } suyos
                    ? Enumerable.Range(0, ContratoDelCuadre.Tramos).Count(i => tramosDelCentral[mia.Tabla][i] != suyos.Tramos[i])
                    : null));
        }
        var resultado = distintas.Count > 0 ? ResultadoDelCuadre.Distinto
            : comparables.Count == 0 ? ResultadoDelCuadre.SinComparar
            : ResultadoDelCuadre.Cuadra;
        return await ContestarAsync(central, sucursal, guardado, resultado, lectura.Epoca, lectura.Hasta, iguales, distintas, sinComparar, detalle, ct);
    }

    /// <summary>Guarda el cuadre con lo que se decidió, pone o quita el aviso de la diferencia, y arma la respuesta.</summary>
    private async Task<RecepcionDelCuadre> ContestarAsync(CentralDbContext central, SucursalEnlazada sucursal, CuadreDeSucursal guardado,
        ResultadoDelCuadre resultado, Guid epocaDeLaReplica, long hastaDeLaReplica, IReadOnlyList<string>? iguales = null,
        IReadOnlyList<TablaDistinta>? distintas = null, IReadOnlyCollection<string>? sinComparar = null,
        IReadOnlyList<DetalleDeUnaTabla>? detalle = null, CancellationToken ct = default)
    {
        iguales ??= [];
        distintas ??= [];
        sinComparar ??= [];
        var ahora = guardado.FechaUtc;
        guardado.Resultado = Nombre(resultado);
        guardado.Distintas = JsonSerializer.Serialize(distintas, ContratoDelCuadre.Json);
        guardado.SinComparar = JsonSerializer.Serialize(sinComparar, ContratoDelCuadre.Json);
        central.Cuadres.Add(guardado);

        if (resultado == ResultadoDelCuadre.Cuadra)
            await _avisos.ResolverAsync(central, sucursal.Id, MotivosDeAviso.CuadreDiferencia, ct);
        else if (resultado == ResultadoDelCuadre.Distinto)
        {
            var anteriores = await central.Cuadres.AsNoTracking()
                .Where(c => c.SucursalId == sucursal.Id && c.Epoca == guardado.Epoca
                    && (c.Resultado == Cuadra || c.Resultado == Distinto))
                .OrderByDescending(c => c.Id).Take(ComparadosQueSeMiran).ToListAsync(ct);
            if (SinCorregirse([guardado, .. anteriores]) is { Count: > 0 } sinCorregirse)
                _avisos.Avisar(central, sucursal.Id, MotivosDeAviso.CuadreDiferencia,
                    $"La réplica de la sucursal «{sucursal.Nombre}» no coincide con la tienda y no se corrigió sola en: {string.Join(", ", sinCorregirse)}. "
                    + "No se perdió nada: la base de la tienda está completa y su subida sigue. El remedio es desenlazar la tienda y volver a "
                    + $"enlazarla con un código nuevo ({EnlaceDeSucursales.Verbo} {EnlaceDeSucursales.OpcionReenlazar}): sube todo otra vez.");
        }
        // Una fila que el central quitó por un choque ya no dice nada de una tabla que coincide.
        if (iguales.Count > 0 && await central.FilasQuitadas.AnyAsync(f => f.SucursalId == sucursal.Id, ct))
            central.FilasQuitadas.RemoveRange(await central.FilasQuitadas
                .Where(f => f.SucursalId == sucursal.Id && iguales.Contains(f.Tabla)).ToListAsync(ct));
        var vencido = ahora.AddDays(-DiasQueSeGuardan);
        central.Cuadres.RemoveRange(await central.Cuadres.Where(c => c.FechaUtc < vencido).ToListAsync(ct));
        await central.SaveChangesAsync(ct);

        // Nombres de tablas y nada más: ni cuántas filas ni qué traen.
        registro.LogInformation("Cuadre de {Sucursal} en el cambio {Hasta}: {Resultado}. Tablas distintas: {Distintas}. Tablas sin comparar: {SinComparar}.",
            sucursal.Id, guardado.Hasta, guardado.Resultado, distintas.Count == 0 ? "ninguna" : string.Join(", ", distintas.Select(d => d.Tabla)),
            sinComparar.Count);
        return new RecepcionDelCuadre(200, new RespuestaDelCuadre(resultado, epocaDeLaReplica, hastaDeLaReplica, ahora,
            distintas.Select(d => d.Tabla).ToList(), [.. sinComparar], [], detalle ?? []));
    }

    /// <summary>
    /// Las tablas que llevan <see cref="ContratoDelCuadre.RondasSinMejorar"/> rondas seguidas sin mejorar, por nombre.
    /// <para>
    /// Para el central, una ronda de una tabla es un instante (un cambio) en que no coincidió y llegaron sus tramos: la tienda los
    /// manda una vez por cada intento de corregir, y con ellos se sabe en cuántos tramos no coincide. Entre una ronda y la
    /// siguiente la tienda marcó y subió; mejoró si quedó en menos tramos. Los instantes en que no coincidió pero no llegaron sus
    /// tramos (la primera petición, o una tabla que espera su turno entre las 16) ni cuentan ni cortan la cuenta. Un instante en que
    /// coincidió sí la corta: ahí empieza de nuevo.
    /// </para>
    /// </summary>
    /// <param name="comparados">Los cuadres comparados de una época, del más nuevo al más viejo.</param>
    public static IReadOnlyList<string> SinCorregirse(IReadOnlyList<CuadreDeSucursal> comparados)
    {
        // Por instante, del más nuevo al más viejo: de cada tabla que no coincidió, en cuántos tramos (nulo si no llegaron).
        var instantes = new List<Dictionary<string, int?>>();
        long? hasta = null;
        foreach (var cuadre in comparados)
        {
            if (cuadre.Hasta != hasta)
            {
                instantes.Add(new Dictionary<string, int?>(StringComparer.Ordinal));
                hasta = cuadre.Hasta;
            }
            // De cada tabla, lo último que se supo en ese instante (van del más nuevo al más viejo).
            foreach (var distinta in TablasDistintas(cuadre))
                if (!instantes[^1].TryGetValue(distinta.Tabla, out var yaSabido) || yaSabido is null)
                    instantes[^1][distinta.Tabla] = distinta.Tramos;
        }
        if (instantes.Count == 0)
            return [];
        var sinCorregirse = new List<string>();
        foreach (var tabla in instantes[0].Keys)
        {
            // Sus rondas, de la más nueva a la más vieja, hasta el instante en que coincidía.
            var rondas = new List<int>(ContratoDelCuadre.RondasSinMejorar + 1);
            foreach (var instante in instantes)
            {
                if (!instante.TryGetValue(tabla, out var tramos))
                    break;
                if (tramos is { } cuantos)
                    rondas.Add(cuantos);
                if (rondas.Count > ContratoDelCuadre.RondasSinMejorar)
                    break;
            }
            // La primera es de donde se parte; después, tantas rondas seguidas con los mismos tramos distintos, o más.
            if (rondas.Count > ContratoDelCuadre.RondasSinMejorar
                && Enumerable.Range(0, ContratoDelCuadre.RondasSinMejorar).All(i => rondas[i] >= rondas[i + 1]))
                sinCorregirse.Add(tabla);
        }
        sinCorregirse.Sort(StringComparer.Ordinal);
        return sinCorregirse;
    }

    /// <summary>
    /// Cómo va el cuadre de cada sucursal enlazada: la consulta que usa el latido para saber si algo falla
    /// (<see cref="EstadoDelCuadre.Falla"/>). Solo lee. Una sucursal que todavía no manda resúmenes (una tienda con un programa de
    /// antes del cuadre) no falla por eso.
    /// </summary>
    public async Task<IReadOnlyList<EstadoDelCuadre>> EstadoAsync(CancellationToken ct = default)
    {
        await using var central = new CentralDbContext(CentralDbContext.Opciones(carpeta));
        var ahora = reloj.GetUtcNow().UtcDateTime;
        var estados = new List<EstadoDelCuadre>();
        foreach (var sucursal in await central.Sucursales.AsNoTracking().OrderBy(s => s.Nombre).ToListAsync(ct))
        {
            var ultimo = await central.Cuadres.AsNoTracking().Where(c => c.SucursalId == sucursal.Id)
                .OrderByDescending(c => c.Id).FirstOrDefaultAsync(ct);
            var comparado = await central.Cuadres.AsNoTracking()
                .Where(c => c.SucursalId == sucursal.Id && (c.Resultado == Cuadra || c.Resultado == Distinto))
                .OrderByDescending(c => c.Id).Select(c => (DateTime?)c.FechaUtc).FirstOrDefaultAsync(ct);
            var conDiferencia = await central.Avisos.AnyAsync(
                a => a.SucursalId == sucursal.Id && a.Motivo == MotivosDeAviso.CuadreDiferencia && a.ResueltoUtc == null, ct);
            // Ya cuadraba, sigue subiendo y lleva demasiado sin un cuadre comparado. Si tampoco llegan lotes, eso lo dice el latido
            // de la subida: no hay dos alarmas por lo mismo.
            var sinCuadrar = comparado is { } cuando && ahora - cuando > SinCuadreMaximo && sucursal.UltimoLoteUtc > cuando;
            estados.Add(new EstadoDelCuadre(sucursal.Id, sucursal.Nombre, EnUtc(ultimo?.FechaUtc), ultimo?.Resultado, EnUtc(comparado), conDiferencia,
                sinCuadrar));
        }
        return estados;
    }

    /// <summary>Como se guarda un resultado: con su nombre del contrato («otroInstante»).</summary>
    public static string Nombre(ResultadoDelCuadre resultado) => JsonNamingPolicy.CamelCase.ConvertName(resultado.ToString());

    /// <summary>Las tablas que no coincidieron en un cuadre guardado.</summary>
    public static IReadOnlyList<TablaDistinta> TablasDistintas(CuadreDeSucursal cuadre) =>
        JsonSerializer.Deserialize<List<TablaDistinta>>(cuadre.Distintas, ContratoDelCuadre.Json) ?? [];

    /// <summary>Una fecha que sale de central.db es UTC, aunque la base no lo diga.</summary>
    private static DateTime? EnUtc(DateTime? fecha) => fecha is { } f ? DateTime.SpecifyKind(f, DateTimeKind.Utc) : null;

    private static RecepcionDelCuadre SinLaReplica() =>
        new(503, new ErrorDelCentral("El central no puede cuadrar esta sucursal ahora: se vuelve a intentar después."),
            ReintentarConLaReplicaDanada);
}

/// <summary>Lo que se contesta: el código HTTP, el cuerpo (<see cref="RespuestaDelCuadre"/> o <see cref="ErrorDelCentral"/>) y cuándo reintentar.</summary>
public sealed record RecepcionDelCuadre(int Http, object Respuesta, TimeSpan? ReintentarEn = null);

/// <summary>
/// El pase de una sucursal para cuadrar (<see cref="CuadreDelCentral.TomarElPase"/>): mientras alguien lo tiene, no hay otro cuadre de
/// esa sucursal. Se devuelve al desecharlo, una sola vez.
/// </summary>
public sealed class PaseDelCuadre : IDisposable
{
    private readonly SemaphoreSlim _enCurso;
    private int _devuelto;

    internal PaseDelCuadre(Guid sucursal, SemaphoreSlim enCurso) => (Sucursal, _enCurso) = (sucursal, enCurso);

    /// <summary>La sucursal de la llave con que llegó la petición.</summary>
    public Guid Sucursal { get; }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _devuelto, 1) == 0)
            _enCurso.Release();
    }
}

/// <summary>Una tabla que no coincidió en un cuadre y, si llegaron sus tramos, en cuántos.</summary>
public sealed record TablaDistinta(string Tabla, int? Tramos);

/// <summary>Cómo va el cuadre de una sucursal, para el latido y para quien lo consulte en el central. Sin cuentas ni importes.</summary>
/// <param name="UltimoUtc">Cuándo llegó su último resumen (hora del central); nulo si nunca mandó uno.</param>
/// <param name="Ultimo">Cómo salió ese: <c>cuadra</c>, <c>distinto</c>, <c>otroInstante</c>, <c>sinComparar</c> o <c>espera</c>.</param>
/// <param name="ComparadoUtc">Cuándo fue el último que sí se comparó (cuadra o distinto).</param>
/// <param name="ConDiferencia">Si tiene una diferencia que no se corrigió sola y sigue sin resolverse.</param>
/// <param name="SinCuadrar">Si ya cuadraba, sigue subiendo lotes y lleva más de <see cref="CuadreDelCentral.SinCuadreMaximo"/> sin comparar.</param>
public sealed record EstadoDelCuadre(Guid Sucursal, string Nombre, DateTime? UltimoUtc, string? Ultimo, DateTime? ComparadoUtc,
    bool ConDiferencia, bool SinCuadrar)
{
    /// <summary>Si el latido debe marcar falla por esta sucursal.</summary>
    public bool Falla => ConDiferencia || SinCuadrar;
}

/// <summary>Para las pruebas: lo que en el central de verdad no cambia.</summary>
public sealed class OpcionesDelCuadre
{
    /// <summary>Las llaves que caben en el detalle de una respuesta; por omisión, las del contrato.</summary>
    public int LlavesDelDetalle { get; init; } = ContratoDelCuadre.LlavesDelDetalleMaximas;

    /// <summary>Se llama con el candado de la sucursal ya tomado, antes de abrir la réplica (las pruebas mandan un lote ahí).</summary>
    public Action? ConElCandado { get; init; }
}
