using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PapeleriaPos.Nucleo;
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
/// <item>Una tabla que lleva <see cref="ContratoDelCuadre.RondasSinMejorar"/> rondas sin mejorar deja un aviso para el dueño; y
/// también, aunque no junte sus rondas, lo que sale distinto cuando los cuadres llevan más de <see cref="DistintaMaximo"/> así sin
/// que ninguno cuadre en medio. Las rondas y el tiempo los cuenta el central con lo que guardó (<see cref="SinCorregirse"/>,
/// <see cref="SiguenDistintas"/>): no le cree a la tienda cuántas lleva.</item>
/// <item>Una tabla que no se comparó no dice nada: ni cuenta, ni corta la cuenta, ni quita el aviso. El aviso se quita solo
/// cuando las tablas que estaban en diferencia se compararon y coinciden.</item>
/// <item>El día como negocio («El día cuadra como negocio», paso 6d): si el resumen trae sus días y la tienda tiene la misma
/// versión del programa, arma sobre la réplica el mismo corte del día (<see cref="DiasDelCuadre"/>), con el reloj fijo en la hora
/// que dijo la tienda, y compara partida por partida. Contesta y guarda el día y el nombre de las partidas que no coinciden;
/// nunca un importe. Con las filas iguales y el día distinto, deja un aviso.</item>
/// </list>
/// El cuadre nunca escribe en la réplica: la abre para leer y nada más (<c>PRAGMA query_only</c>).
/// </summary>
public sealed class CuadreDelCentral(string carpeta, ReplicasDelCentral replicas, ReceptorDeLotes receptor, TimeProvider reloj,
    ILogger<CuadreDelCentral> registro, OpcionesDelCuadre? opciones = null)
{
    /// <summary>Cuántos días se guarda cada cuadre en <c>central.db</c>.</summary>
    public const int DiasQueSeGuardan = 90;

    /// <summary>
    /// Lo más que una sucursal que ya cuadraba y sigue ahí puede pasar sin un cuadre comparado: con más,
    /// <see cref="EstadoDelCuadre.SinCuadrar"/>. Y lo más que puede durar una réplica que no se deja leer para cuadrarla
    /// (<see cref="EstadoDelCuadre.ReplicaSinLeerDeMas"/>).
    /// </summary>
    public static readonly TimeSpan SinCuadreMaximo = TimeSpan.FromHours(36);

    /// <summary>
    /// Lo más que los cuadres de una sucursal, o una tabla, pueden seguir saliendo distintos sin ser una diferencia, junten o no
    /// sus rondas: el respaldo por tiempo de <see cref="ContratoDelCuadre.RondasSinMejorar"/>.
    /// </summary>
    public static readonly TimeSpan DistintaMaximo = TimeSpan.FromHours(36);

    /// <summary>
    /// Lo más que pueden durar las versiones distintas en la tienda y el central, una tabla del modelo sin compararse, o una
    /// sucursal mandando resúmenes sin que ninguno se haya comparado nunca: con más, <see cref="EstadoDelCuadre.Falla"/>.
    /// </summary>
    public static readonly TimeSpan SinCompararMaximo = TimeSpan.FromDays(7);

    /// <summary>
    /// Los cuadres comparados de una época que se miran para contar rondas: de sobra para las que hacen falta. Si no alcanzan (muchos
    /// resúmenes entre una ronda y otra), queda el respaldo por tiempo (<see cref="DistintaMaximo"/>).
    /// </summary>
    public const int ComparadosQueSeMiran = 200;

    /// <summary>El motivo del aviso cuando las tablas coinciden pero hay filas que apuntan a otra que no existe.</summary>
    public const string AvisoReferenciasSueltas = "referencias-sueltas";

    /// <summary>SQLite dice que la base está ocupada o bloqueada: pasa solo, no es una réplica que no se deje leer.</summary>
    private const int SqliteOcupada = 5;
    private const int SqliteBloqueada = 6;

    private static readonly TimeSpan ReintentarDespues = TimeSpan.FromMinutes(5);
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

    /// <summary>Los que no dicen nada de las tablas: el instante no era el mismo, o las versiones no eran las mismas.</summary>
    private static readonly string OtroInstante = Nombre(ResultadoDelCuadre.OtroInstante);
    private static readonly string SinCompararse = Nombre(ResultadoDelCuadre.SinComparar);
    private static readonly string Espera = Nombre(ResultadoDelCuadre.Espera);

    /// <summary>Como se guarda <see cref="CuadreDeSucursal.Distintas"/> cuando ninguna tabla salió distinta.</summary>
    private const string SinTablas = "[]";

    private readonly OpcionesDelCuadre _opciones = opciones ?? new OpcionesDelCuadre();

    /// <summary>La versión del programa de este central: el día se compara solo con una tienda que tenga la misma.</summary>
    private readonly string _programa = opciones?.Programa ?? ContratoDelCuadre.ProgramaDe(typeof(CuadreDelCentral).Assembly);
    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> _enCurso = new();
    private readonly ConcurrentDictionary<Guid, DateOnly> _ultimaComprobacionNoSuben = new();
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
            // No se pudo poner al día, así que tampoco recibe lotes: es el aviso que pone quien los recibe, y él lo quita.
            await AvisarAsync(sucursalDeLaLlave, MotivosDeAviso.ReplicaDanada, nombre =>
                $"La réplica de la sucursal «{nombre}» está dañada: no recibe lotes ni se puede cuadrar hasta que alguien la revise: {ex.Message}");
            return AhoraNo();
        }
        catch (ReplicaSinLeer ex)
        {
            // Esto solo lo ve el cuadre (los lotes pueden seguir entrando): su aviso es aparte, y lo quita el cuadre que la lea entera.
            await AvisarAsync(sucursalDeLaLlave, MotivosDeAviso.ReplicaSinCuadrar, nombre =>
                $"La réplica de la sucursal «{nombre}» no se puede cuadrar: {ex.Message} Mientras siga así no se sabe si es igual a la "
                + "tienda: alguien tiene que revisarla.");
            return AhoraNo();
        }
        catch (Exception ex) when (ex is SqliteException or DbUpdateException)
        {
            // central.db no se pudo leer o escribir, o la réplica estaba ocupada. No se contesta nada a medias ni queda nada a medio
            // guardar: para la tienda es «no hubo cuadre», y lo vuelve a mandar.
            registro.LogError("El cuadre de {Sucursal} no se pudo hacer: {Detalle}", sucursalDeLaLlave, (ex.InnerException ?? ex).Message);
            return AhoraNo();
        }
    }

    /// <summary>Deja un aviso de algo que impidió el cuadre. Si central.db tampoco se deja escribir, queda en el registro.</summary>
    private async Task AvisarAsync(Guid sucursalId, string motivo, Func<string, string> texto)
    {
        try
        {
            await using var central = new CentralDbContext(CentralDbContext.Opciones(carpeta));
            var sucursal = await central.Sucursales.SingleAsync(s => s.Id == sucursalId, CancellationToken.None);
            _avisos.Avisar(central, sucursalId, motivo, texto(sucursal.Nombre));
            await central.SaveChangesAsync(CancellationToken.None);
        }
        catch (Exception ex) when (ex is SqliteException or DbUpdateException or InvalidOperationException)
        {
            registro.LogError("No se pudo dejar el aviso «{Motivo}» de {Sucursal}: {Detalle}", motivo, sucursalId, (ex.InnerException ?? ex).Message);
        }
    }

    private async Task<RecepcionDelCuadre> CuadrarAsync(CabeceraDelCuadre cabecera, ResumenDelCuadre? resumen, CancellationToken ct)
    {
        await using var central = new CentralDbContext(CentralDbContext.Opciones(carpeta));
        var sucursal = await central.Sucursales.SingleAsync(s => s.Id == cabecera.Sucursal, ct);
        var guardado = new CuadreDeSucursal
        {
            SucursalId = sucursal.Id, Epoca = cabecera.Epoca, Hasta = cabecera.Hasta, FechaUtc = reloj.GetUtcNow().UtcDateTime, Resultado = "",
            Estructura = resumen?.Estructura, Programa = resumen?.Programa,
            CortaEnEleventa = resumen?.Piloto, CobraEnEleventa = resumen?.CobraEnEleventa,
        };
        return await ContestarAsync(central, sucursal, guardado, await CompararAsync(sucursal.Id, cabecera, resumen, ct), ct);
    }

    /// <summary>
    /// Lee la réplica y la compara con el resumen. Todo lo que toca a la réplica va aquí: si no se deja leer es ella la que falla
    /// (<see cref="ReplicaSinLeer"/>), no central.db.
    /// </summary>
    private async Task<Veredicto> CompararAsync(Guid sucursal, CabeceraDelCuadre cabecera, ResumenDelCuadre? resumen, CancellationToken ct)
    {
        // Una sucursal que todavía no sube nada no tiene réplica: no hay con qué comparar.
        if (!File.Exists(replicas.RutaDe(sucursal)))
            return new Veredicto(ResultadoDelCuadre.OtroInstante, Guid.Empty, 0);
        try
        {
            await using var replica = await replicas.AbrirAsync(sucursal, ct);
            InstanteDeLaReplica instante;
            try
            {
                instante = ResumenDeLaBase.InstanteDeLaReplica(replica);
            }
            catch (InvalidOperationException)
            {
                throw new ReplicaSinLeer("no dice de qué sucursal ni de qué época es.");
            }
            if (instante.Sucursal != sucursal)
                throw new ReplicaSinLeer("el archivo es la réplica de otra sucursal.");

            // Comprobación diaria (en el primer cuadre del día de cada sucursal): lo que no sube sigue vacío.
            IReadOnlyList<ColumnaVaciada> vaciadas = [];
            var hoy = DateOnly.FromDateTime(HoraMexico.ALocal(reloj.GetUtcNow().UtcDateTime));
            if (!_ultimaComprobacionNoSuben.TryGetValue(sucursal, out var ultima) || ultima != hoy)
            {
                vaciadas = await ReplicasDelCentral.VaciarLoQueNoSubeAsync(replica, ct);
                _ultimaComprobacionNoSuben[sucursal] = hoy;
                if (vaciadas.Count > 0)
                    registro.LogWarning(
                        "La réplica de {Sucursal} tenía datos que no suben al central; se vaciaron en la comprobación diaria ({Columnas}).",
                        sucursal, string.Join(", ", vaciadas.Select(v => $"{v.Tabla}.{v.Columna}")));
            }

            // De aquí en adelante esta conexión solo lee: ni el corte del día ni nada más puede escribir en la réplica.
            await using (var soloLeer = replica.CreateCommand())
            {
                soloLeer.CommandText = "PRAGMA query_only = 1";
                await soloLeer.ExecuteNonQueryAsync(ct);
            }

            if (resumen is null)
            {
                registro.LogWarning("La sucursal {Sucursal} manda el cuadre {Suyo}, más nuevo que el del central ({Mio}): espera a que se actualice.",
                    sucursal, cabecera.Cuadre, ContratoDelCuadre.Cuadre);
                return new Veredicto(ResultadoDelCuadre.Espera, instante.Epoca, instante.Hasta) { Vaciadas = vaciadas };
            }
            // El mismo instante: la réplica en la época y el cambio en que la tienda tomó su resumen. Si no, no se calcula nada.
            if (instante.Epoca != resumen.Epoca || instante.Hasta != resumen.Hasta)
                return new Veredicto(ResultadoDelCuadre.OtroInstante, instante.Epoca, instante.Hasta) { Vaciadas = vaciadas };
            // La misma estructura: el central migra sus réplicas antes de que la tienda se actualice, y una migración puede dejar filas
            // distintas hasta que la tienda también migre. Una que el central no conoce es más nueva: espera, como la cuarentena.
            if (!string.Equals(instante.Estructura, resumen.Estructura, StringComparison.Ordinal))
                return new Veredicto(
                    Estructuras.Value.Contains(resumen.Estructura) ? ResultadoDelCuadre.SinComparar : ResultadoDelCuadre.Espera,
                    instante.Epoca, instante.Hasta) { Vaciadas = vaciadas };

            // Qué se compara: las tablas que los dos lados resumen con las mismas columnas. Los nombres que llegaron solo se buscan en
            // el modelo; las consultas se arman con los del modelo. Los que el central no conoce vuelven a la tienda en la respuesta,
            // pero no se guardan: de ellos, solo cuántos.
            var sinComparar = new SortedSet<string>(StringComparer.Ordinal);
            var desconocidas = new SortedSet<string>(StringComparer.Ordinal);
            var comparables = new Dictionary<string, TablaDelResumen>(StringComparer.Ordinal);
            foreach (var deLaTienda in resumen.Tablas)
                if (!DelModelo.Value.TryGetValue(deLaTienda.Tabla, out var mia))
                    desconocidas.Add(deLaTienda.Tabla);
                else if (mia.Columnas.SequenceEqual(deLaTienda.Columnas, StringComparer.Ordinal))
                    comparables.Add(deLaTienda.Tabla, deLaTienda);
            foreach (var mia in DelModelo.Value.Keys)
                if (!comparables.ContainsKey(mia))
                    sinComparar.Add(mia);
            var tramosDeLaTienda = (resumen.Tramos ?? []).Where(t => comparables.ContainsKey(t.Tabla)).ToList();

            var (lectura, detalle) = await ResumenDeLaBase.DeLaReplicaConDetalleAsync(replica, tramosDeLaTienda, _opciones.LlavesDelDetalle,
                _opciones.BytesDelDetalle, ct);
            // Con el candado, la réplica no cambió entre mirar su instante y leerla; si cambió, lo leído es de otro instante.
            if (lectura.Epoca != resumen.Epoca || lectura.Hasta != resumen.Hasta)
                return new Veredicto(ResultadoDelCuadre.OtroInstante, lectura.Epoca, lectura.Hasta) { Vaciadas = vaciadas };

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
            // El día como negocio, si hay con qué: con el candado, la réplica es la misma que se acaba de resumir.
            var (dias, diasComparados) = comparables.Count == 0 ? ([], null) : await CompararLosDiasAsync(replica, sucursal, resumen, ct);
            var referencias = comparables.Count == 0 ? [] : await ReferenciasSueltasAsync(replica, ct);
            var resultado = distintas.Count > 0 || dias.Count > 0 ? ResultadoDelCuadre.Distinto
                : comparables.Count == 0 ? ResultadoDelCuadre.SinComparar
                : ResultadoDelCuadre.Cuadra;
            return new Veredicto(resultado, lectura.Epoca, lectura.Hasta)
            {
                Iguales = iguales, Distintas = distintas, SinComparar = [.. sinComparar], Desconocidas = [.. desconocidas], Detalle = detalle,
                Dias = dias, DiasComparados = diasComparados, Vaciadas = vaciadas, ReferenciasSueltas = referencias,
            };
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode is not (SqliteOcupada or SqliteBloqueada))
        {
            registro.LogError("La réplica de {Sucursal} no se pudo leer para cuadrarla: {Detalle}", sucursal, ex.Message);
            throw new ReplicaSinLeer($"la base no se deja leer (SQLite {ex.SqliteErrorCode}).");
        }
    }

    /// <summary>
    /// El día como negocio: arma sobre la réplica el corte de los mismos días que mandó la tienda, con el reloj fijo en la hora que
    /// ella dijo y con su mismo «piloto», y devuelve los días que no coinciden (con el nombre de sus partidas distintas) y cuántos
    /// días se compararon. Sin días en el resumen no hay nada que decir (nulo): es una petición con tramos, o una tienda con un
    /// programa de antes, que todavía no los manda. Cero comparados es «el día, sin comparar», que no es una diferencia:
    /// <list type="bullet">
    /// <item>la tienda tiene otra versión del programa: la cuenta del corte puede cambiar de una versión a otra;</item>
    /// <item>la tienda mandó sus días vacíos: no pudo armar su corte;</item>
    /// <item>el corte no se pudo armar sobre la réplica: queda en el registro, y las filas se comparan igual.</item>
    /// </list>
    /// De lo que dice la tienda solo se comparan sus números: no se guardan ni se contestan.
    /// </summary>
    private async Task<(IReadOnlyList<DiaDistinto> Distintos, int? Comparados)> CompararLosDiasAsync(SqliteConnection replica, Guid sucursal,
        ResumenDelCuadre resumen, CancellationToken ct)
    {
        if (resumen.Dias is not { } deLaTienda)
            return ([], null);
        if (deLaTienda.Count == 0 || !string.Equals(resumen.Programa, _programa, StringComparison.Ordinal))
            return ([], 0);
        try
        {
            using var lectura = replica.BeginTransaction(deferred: true);
            var mios = await DiasDelCuadre.DeUnaLecturaAsync(replica, lectura, sucursal, new CorteQueSeCuadra(resumen.TomadoUtc, resumen.Piloto), ct);
            return DiasDelCuadre.Comparar(deLaTienda, mios);
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or SqliteException))
        {
            // Solo qué clase de falla: el mensaje de una excepción puede traer un valor de la base.
            registro.LogError("El corte del día no se pudo armar sobre la réplica de {Sucursal} ({Falla}): el día queda sin comparar; las filas sí se compararon.",
                sucursal, ex.GetType().Name);
            return ([], 0);
        }
    }

    /// <summary>
    /// Guarda el cuadre con lo que se decidió, pone o quita el aviso de la diferencia y el del día, y arma la respuesta. Todo lo que
    /// escribe va en una sola transacción: o queda todo o no queda nada.
    /// </summary>
    private async Task<RecepcionDelCuadre> ContestarAsync(CentralDbContext central, SucursalEnlazada sucursal, CuadreDeSucursal guardado,
        Veredicto veredicto, CancellationToken ct)
    {
        var ahora = guardado.FechaUtc;
        guardado.Resultado = Nombre(veredicto.Resultado);
        guardado.Distintas = JsonSerializer.Serialize(veredicto.Distintas, ContratoDelCuadre.Json);
        // Solo nombres del modelo del central. De lo que mandó la tienda y el central no conoce, cuántos.
        guardado.SinComparar = JsonSerializer.Serialize(veredicto.SinComparar, ContratoDelCuadre.Json);
        guardado.Desconocidas = veredicto.Desconocidas.Count;

        // Lo que seguía distinto viene del cuadre anterior de la sucursal, el que sea: uno que no se comparó lo pasa tal cual.
        var siguen = TablasQueSiguen(await central.Cuadres.AsNoTracking().Where(c => c.SucursalId == sucursal.Id)
            .OrderByDescending(c => c.Id).Select(c => c.SiguenDistintas).FirstOrDefaultAsync(ct));
        if (veredicto.Resultado is ResultadoDelCuadre.Cuadra or ResultadoDelCuadre.Distinto)
        {
            var anteriores = await central.Cuadres.AsNoTracking()
                .Where(c => c.SucursalId == sucursal.Id && c.Epoca == guardado.Epoca
                    && (c.Resultado == Cuadra || c.Resultado == Distinto))
                .OrderByDescending(c => c.Id).Take(_opciones.ComparadosQueSeMiran).ToListAsync(ct);
            siguen = SiguenDistintas(siguen, guardado, anteriores,
                veredicto.Distintas.Count > 0 ? await DistintoDesdeAsync(central, guardado, ct) : ahora);
            // Solo un cuadre que sí se comparó pone o quita el aviso, y lo quita solo si ya no queda ninguna tabla en diferencia:
            // las que no se compararon esta vez siguen ahí.
            if (siguen.Where(s => s.EnDiferencia).Select(s => s.Tabla).ToList() is { Count: > 0 } enDiferencia)
                _avisos.Avisar(central, sucursal.Id, MotivosDeAviso.CuadreDiferencia,
                    $"La réplica de la sucursal «{sucursal.Nombre}» no coincide con la tienda y no se corrigió sola en: {string.Join(", ", enDiferencia)}. "
                    + "No se perdió nada: la base de la tienda está completa y su subida sigue. El remedio es desenlazar la tienda y volver a "
                    + $"enlazarla con un código nuevo ({EnlaceDeSucursales.Verbo} {EnlaceDeSucursales.OpcionReenlazar}): sube todo otra vez.");
            else
                await _avisos.ResolverAsync(central, sucursal.Id, MotivosDeAviso.CuadreDiferencia, ct);
            // La réplica se leyó entera: si había un aviso de que no se podía cuadrar, ya no pasa.
            await _avisos.ResolverAsync(central, sucursal.Id, MotivosDeAviso.ReplicaSinCuadrar, ct);

            // El día como negocio. Si no se comparó, no dice nada: su aviso se queda como estaba.
            guardado.DiasComparados = veredicto.DiasComparados;
            if (veredicto.DiasComparados > 0)
            {
                guardado.Dias = JsonSerializer.Serialize(veredicto.Dias, ContratoDelCuadre.Json);
                if (veredicto.Dias.Count == 0)
                    await _avisos.ResolverAsync(central, sucursal.Id, MotivosDeAviso.CuadreDia, ct);
                // Con tablas distintas, el día distinto es lo esperado y se arregla al corregirlas: avisa solo con las filas iguales.
                else if (veredicto.Distintas.Count == 0)
                    _avisos.Avisar(central, sucursal.Id, MotivosDeAviso.CuadreDia,
                        $"El corte del día de la sucursal «{sucursal.Nombre}» no da lo mismo en el central que en la tienda: "
                        + $"{PartidasDelCorte.EnPalabras(veredicto.Dias)}. Las filas de la réplica sí coinciden con las de la tienda: no falta "
                        + "nada, lo que sale distinto es la cuenta. Hay que revisarlo: puede ser una falla del programa, o algo que el corte "
                        + "lee y no sube.");
            }
            // Las referencias entre tablas y columnas que suben: con las filas iguales, una fila suelta también la tiene la tienda.
            if (veredicto.Distintas.Count == 0)
            {
                var sueltas = veredicto.ReferenciasSueltas
                    .Where(r => !veredicto.SinComparar.Contains(r.Tabla) && !veredicto.SinComparar.Contains(r.Padre))
                    .ToList();
                if (sueltas.Count > 0)
                {
                    var total = sueltas.Sum(r => r.Cuantas);
                    _avisos.Avisar(central, sucursal.Id, AvisoReferenciasSueltas,
                        $"La réplica de la sucursal «{sucursal.Nombre}» tiene {total} "
                        + (total == 1 ? "referencia suelta" : "referencias sueltas")
                        + $" entre tablas que suben ({string.Join(", ", sueltas.Select(r => $"{r.Tabla} → {r.Padre}: {r.Cuantas}"))}). "
                        + "Como las tablas coinciden con la tienda, la tienda las tiene igual; no se inventa la fila que falta.");
                }
                else
                    await _avisos.ResolverAsync(central, sucursal.Id, AvisoReferenciasSueltas, ct);
            }
        }
        if (veredicto.Vaciadas.Count > 0)
        {
            var columnas = string.Join(", ", veredicto.Vaciadas.Select(v => $"{v.Tabla}.{v.Columna}"));
            _avisos.Avisar(central, sucursal.Id, null,
                $"La réplica de la sucursal «{sucursal.Nombre}» tenía datos que no suben al central en la comprobación diaria; se vaciaron: {columnas}.");
        }
        guardado.SiguenDistintas = JsonSerializer.Serialize(siguen, ContratoDelCuadre.Json);
        central.Cuadres.Add(guardado);

        await using (var transaccion = await central.Database.BeginTransactionAsync(ct))
        {
            await central.SaveChangesAsync(ct);
            // Una fila que el central quitó por un choque ya no dice nada de una tabla que coincide. Solo las de esta época: las de
            // otra son de otra réplica.
            if (veredicto.Iguales.Count > 0)
                await central.FilasQuitadas
                    .Where(f => f.SucursalId == sucursal.Id && f.Epoca == guardado.Epoca && veredicto.Iguales.Contains(f.Tabla))
                    .ExecuteDeleteAsync(ct);
            // Lo vencido, de cualquier sucursal, con una sola orden: dos cuadres a la par no se estorban. De cada sucursal quedan
            // siempre su último cuadre, que es el que dice qué tablas siguen distintas, y su último comparado, que es desde donde
            // se cuenta «sin cuadrar»: si se borrara, una que dejó de cuadrar dejaría de fallar sin que nada se arreglara.
            var vencido = ahora.AddDays(-DiasQueSeGuardan);
            await central.Cuadres
                .Where(c => c.FechaUtc < vencido && central.Cuadres.Any(n => n.SucursalId == c.SucursalId && n.Id > c.Id)
                    && ((c.Resultado != Cuadra && c.Resultado != Distinto)
                        || central.Cuadres.Any(n => n.SucursalId == c.SucursalId && n.Id > c.Id
                            && (n.Resultado == Cuadra || n.Resultado == Distinto))))
                .ExecuteDeleteAsync(ct);
            await transaccion.CommitAsync(ct);
        }

        // Nombres de tablas, días y nombres de partidas, y nada más: ni cuántas filas, ni qué traen, ni un importe.
        registro.LogInformation("Cuadre de {Sucursal} en el cambio {Hasta}: {Resultado}. Tablas distintas: {Distintas}. Tablas sin comparar: {SinComparar}. Días: {Dias}.",
            sucursal.Id, guardado.Hasta, guardado.Resultado,
            veredicto.Distintas.Count == 0 ? "ninguna" : string.Join(", ", veredicto.Distintas.Select(d => d.Tabla)),
            veredicto.SinComparar.Count + veredicto.Desconocidas.Count,
            guardado.DiasComparados is not > 0 ? "sin comparar"
                : veredicto.Dias.Count == 0 ? $"{guardado.DiasComparados} comparados, todos coinciden"
                : $"no coinciden {PartidasDelCorte.EnPalabras(veredicto.Dias)}");
        // A la tienda le vuelven también los nombres que ella mandó y el central no conoce.
        return new RecepcionDelCuadre(200, new RespuestaDelCuadre(veredicto.Resultado, veredicto.Epoca, veredicto.Hasta, ahora,
            veredicto.Distintas.Select(d => d.Tabla).ToList(),
            [.. veredicto.SinComparar.Concat(veredicto.Desconocidas).Order(StringComparer.Ordinal)], veredicto.Dias, veredicto.Detalle,
            guardado.DiasComparados > 0 ? guardado.DiasComparados : null));
    }

    /// <summary>
    /// Las tablas que siguen distintas después de un cuadre que sí se comparó: desde cuándo, y si ya son una diferencia.
    /// <list type="bullet">
    /// <item>La que se comparó y coincide se quita: ahí se resuelve.</item>
    /// <item>La que no se comparó se queda como venía: ni cuenta ni corta.</item>
    /// <item>La que salió distinta sigue desde cuando venía, o empieza ahora. Es una diferencia si lleva
    /// <see cref="ContratoDelCuadre.RondasSinMejorar"/> rondas sin mejorar (<see cref="SinCorregirse"/>); si los cuadres llevan más
    /// de <see cref="DistintaMaximo"/> saliendo distintos sin que ninguno cuadre en medio, aunque ella acabe de empezar; o si ella
    /// lleva más de ese tiempo saliendo distinta (una que en medio dejó de compararse no corta su tiempo). Lleguen o no sus
    /// tramos; y una vez que lo es, lo sigue siendo hasta que coincida.</item>
    /// </list>
    /// El tiempo se cuenta dentro de una época: en el primer cuadre comparado de una nueva (la réplica se hizo otra vez) empieza de
    /// cero, pero la que ya era una diferencia lo sigue siendo hasta que se compare y coincida.
    /// </summary>
    /// <param name="venian">Lo que dejó el cuadre anterior de la sucursal.</param>
    /// <param name="nuevo">El cuadre comparado que se va a guardar, ya con sus tablas distintas y sin comparar.</param>
    /// <param name="anteriores">Los comparados anteriores de su misma época, del más nuevo al más viejo.</param>
    /// <param name="distintoDesde">
    /// Desde cuándo los cuadres comparados de esa época salen distintos sin que ninguno cuadre en medio; la hora de
    /// <paramref name="nuevo"/> si es el primero.
    /// </param>
    public static IReadOnlyList<TablaQueSigue> SiguenDistintas(IReadOnlyList<TablaQueSigue> venian, CuadreDeSucursal nuevo,
        IReadOnlyList<CuadreDeSucursal> anteriores, DateTime distintoDesde)
    {
        var distintas = TablasDistintas(nuevo).Select(d => d.Tabla).ToHashSet(StringComparer.Ordinal);
        var sinComparar = TablasSinComparar(nuevo).ToHashSet(StringComparer.Ordinal);
        var porRondas = SinCorregirse([nuevo, .. anteriores]).ToHashSet(StringComparer.Ordinal);
        var mismaEpoca = anteriores.Count > 0;
        var siguen = new SortedDictionary<string, TablaQueSigue>(StringComparer.Ordinal);
        foreach (var venia in venian)
            // La que no era una diferencia y viene de otra época se olvida: aquella réplica ya no es esta.
            if ((distintas.Contains(venia.Tabla) || sinComparar.Contains(venia.Tabla)) && (venia.EnDiferencia || mismaEpoca))
                siguen[venia.Tabla] = venia;
        foreach (var tabla in distintas)
        {
            var venia = siguen.GetValueOrDefault(tabla);
            var desde = venia is not null && mismaEpoca ? venia.DesdeUtc : nuevo.FechaUtc;
            siguen[tabla] = new TablaQueSigue(tabla, desde,
                venia is { EnDiferencia: true } || porRondas.Contains(tabla)
                || nuevo.FechaUtc - distintoDesde > DistintaMaximo || nuevo.FechaUtc - desde > DistintaMaximo);
        }
        return [.. siguen.Values];
    }

    /// <summary>
    /// Desde cuándo los cuadres comparados de la sucursal salen distintos sin que ninguno cuadre en medio, en la época de este: la
    /// hora del primero que salió distinto después del último que cuadró, o del primero que se comparó. Si antes de este no hay
    /// ninguno así, es su propia hora: a la primera nunca es una diferencia.
    /// <para>
    /// Se pregunta a la base y no a los que se miran para contar rondas (<see cref="ComparadosQueSeMiran"/>): no depende de cuántos
    /// cuadres haya en medio.
    /// </para>
    /// </summary>
    private static async Task<DateTime> DistintoDesdeAsync(CentralDbContext central, CuadreDeSucursal nuevo, CancellationToken ct)
    {
        var comparados = central.Cuadres.AsNoTracking().Where(c => c.SucursalId == nuevo.SucursalId && c.Epoca == nuevo.Epoca
            && (c.Resultado == Cuadra || c.Resultado == Distinto));
        // Un cuadre en que solo el día salió distinto sí coincidió en todas sus tablas: aquí cuenta como uno que cuadró.
        var cuadro = await comparados.Where(c => c.Resultado == Cuadra || c.Distintas == SinTablas).MaxAsync(c => (int?)c.Id, ct) ?? 0;
        return await comparados.Where(c => c.Id > cuadro).OrderBy(c => c.Id).Select(c => (DateTime?)c.FechaUtc).FirstOrDefaultAsync(ct)
            ?? nuevo.FechaUtc;
    }

    /// <summary>
    /// Las tablas que llevan <see cref="ContratoDelCuadre.RondasSinMejorar"/> rondas seguidas sin mejorar, por nombre.
    /// <para>
    /// Para el central, una ronda de una tabla es un instante (un cambio) en que no coincidió y llegaron sus tramos: la tienda los
    /// manda una vez por cada intento de corregir, y con ellos se sabe en cuántos tramos no coincide. Entre una ronda y la
    /// siguiente la tienda marcó y subió; mejoró si quedó en menos tramos. Los instantes en que no coincidió pero no llegaron sus
    /// tramos (la primera petición, o una tabla que espera su turno entre las 16) ni cuentan ni cortan la cuenta, y tampoco los
    /// instantes en que la tabla no se comparó. Un instante en que se comparó y coincidió sí la corta: ahí empieza de nuevo.
    /// </para>
    /// </summary>
    /// <param name="comparados">Los cuadres comparados de una época, del más nuevo al más viejo.</param>
    public static IReadOnlyList<string> SinCorregirse(IReadOnlyList<CuadreDeSucursal> comparados)
    {
        // Por instante, del más nuevo al más viejo: de cada tabla que no coincidió, en cuántos tramos (nulo si no llegaron); y las
        // que no se compararon en ninguno de los cuadres de ese instante.
        var instantes = new List<(Dictionary<string, int?> Distintas, HashSet<string> SinComparar)>();
        long? hasta = null;
        foreach (var cuadre in comparados)
        {
            var sinComparar = TablasSinComparar(cuadre);
            if (cuadre.Hasta != hasta)
            {
                instantes.Add((new Dictionary<string, int?>(StringComparer.Ordinal), new HashSet<string>(sinComparar, StringComparer.Ordinal)));
                hasta = cuadre.Hasta;
            }
            else
                instantes[^1].SinComparar.IntersectWith(sinComparar);
            // De cada tabla, lo último que se supo en ese instante (van del más nuevo al más viejo).
            foreach (var distinta in TablasDistintas(cuadre))
                if (!instantes[^1].Distintas.TryGetValue(distinta.Tabla, out var yaSabido) || yaSabido is null)
                    instantes[^1].Distintas[distinta.Tabla] = distinta.Tramos;
        }
        if (instantes.Count == 0)
            return [];
        var sinCorregirse = new List<string>();
        foreach (var tabla in instantes[0].Distintas.Keys)
        {
            // Sus rondas, de la más nueva a la más vieja, hasta el instante en que coincidía.
            var rondas = new List<int>(ContratoDelCuadre.RondasSinMejorar + 1);
            foreach (var instante in instantes)
            {
                if (!instante.Distintas.TryGetValue(tabla, out var tramos))
                {
                    // No se comparó: ese instante no dice nada de ella. Si se comparó, coincidía: hasta aquí llega la cuenta.
                    if (instante.SinComparar.Contains(tabla))
                        continue;
                    break;
                }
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
    /// <para>
    /// Dos plazos, y cuál gana: mientras sus cuadres salen «sin comparar» o «espera» (la tienda y el central no tienen la misma
    /// versión) no corre el de <see cref="SinCuadreMaximo"/>; corre el de <see cref="SinCompararMaximo"/>, contado desde el primero
    /// de esos. Al primer cuadre que sí se compara vuelve el otro.
    /// </para>
    /// <para>
    /// Una tienda cerrada no falla por lo que dejó a medias: «sin cuadrar», «nunca se ha comparado» y «la réplica no se deja leer»
    /// piden que, pasado su plazo, la tienda siga ahí (un lote, un resumen o un intento más de cuadrar).
    /// </para>
    /// </summary>
    public async Task<IReadOnlyList<EstadoDelCuadre>> EstadoAsync(CancellationToken ct = default)
    {
        await using var central = new CentralDbContext(CentralDbContext.Opciones(carpeta));
        var ahora = reloj.GetUtcNow().UtcDateTime;
        var estados = new List<EstadoDelCuadre>();
        foreach (var sucursal in await central.Sucursales.AsNoTracking().OrderBy(s => s.Nombre).ToListAsync(ct))
        {
            var suyos = central.Cuadres.AsNoTracking().Where(c => c.SucursalId == sucursal.Id);
            var ultimo = await suyos.OrderByDescending(c => c.Id).FirstOrDefaultAsync(ct);
            var comparado = await suyos.Where(c => c.Resultado == Cuadra || c.Resultado == Distinto)
                .OrderByDescending(c => c.Id).Select(c => new { c.Id, c.FechaUtc }).FirstOrDefaultAsync(ct);
            var conDiferencia = await central.Avisos.AnyAsync(
                a => a.SucursalId == sucursal.Id && a.Motivo == MotivosDeAviso.CuadreDiferencia && a.ResueltoUtc == null, ct);
            // Lo último que se supo de la tienda: su último lote o su último resumen, el que sea.
            var vive = Mayor(sucursal.UltimoLoteUtc, ultimo?.FechaUtc);

            // Versiones distintas: después del último que se comparó, los que salieron «sin comparar» o «espera».
            var desdeElComparado = comparado?.Id ?? 0;
            var deVersiones = suyos.Where(c => c.Id > desdeElComparado && (c.Resultado == SinCompararse || c.Resultado == Espera));
            var versionesDesde = await deVersiones.OrderBy(c => c.Id).Select(c => (DateTime?)c.FechaUtc).FirstOrDefaultAsync(ct);
            var loQueDijo = versionesDesde is null ? null
                : await deVersiones.OrderByDescending(c => c.Id).Select(c => new { c.Estructura, c.Programa }).FirstAsync(ct);
            var versionesDeMas = versionesDesde is { } desde && ahora - desde > SinCompararMaximo;

            // Ya cuadraba y, pasado el plazo desde su último cuadre comparado, la tienda sigue ahí (llegó un lote o un resumen) sin
            // que ninguno se compare. Un lote de poco después del último cuadre no cuenta: con la tienda cerrada no falla. Si no
            // llega nada, eso lo dice el latido de la subida: no hay dos alarmas por lo mismo. Con versiones distintas no cuenta:
            // ese plazo es el otro.
            var sinCuadrar = versionesDesde is null && comparado is not null && vive - comparado.FechaUtc > SinCuadreMaximo;
            // Si ya falla por las versiones, no se repite con cada tabla: ninguna se compara.
            var sinCompararDeMas = versionesDeMas ? [] : await SinCompararDeMasAsync(suyos, ahora - SinCompararMaximo, ct);

            // Nunca se ha comparado ninguno, y sí manda resúmenes: desde el primero. La que no manda (un programa de antes del
            // cuadre) no entra aquí.
            var nuncaDesde = comparado is not null ? null
                : await suyos.OrderBy(c => c.Id).Select(c => (DateTime?)c.FechaUtc).FirstOrDefaultAsync(ct);
            // Su réplica no se deja leer para cuadrarla: de eso no queda cuadre, queda su aviso, con la primera vez y la última.
            var sinLeer = await central.Avisos.AsNoTracking()
                .Where(a => a.SucursalId == sucursal.Id && a.Motivo == MotivosDeAviso.ReplicaSinCuadrar && a.ResueltoUtc == null)
                .OrderBy(a => a.Id).Select(a => new { a.FechaUtc, a.UltimaUtc }).FirstOrDefaultAsync(ct);
            // El día como negocio: su aviso, lo que dijo el último cuadre que lo comparó y, si los comparados de después ya no lo
            // comparan, desde cuándo.
            var conDiaDistinto = await central.Avisos.AnyAsync(
                a => a.SucursalId == sucursal.Id && a.Motivo == MotivosDeAviso.CuadreDia && a.ResueltoUtc == null, ct);
            var conDia = await suyos.Where(c => c.DiasComparados > 0).OrderByDescending(c => c.Id).Select(c => new { c.Id, c.Dias }).FirstOrDefaultAsync(ct);
            var desdeElDia = conDia?.Id ?? 0;
            var diaSinCompararDesde = await suyos.Where(c => c.Id > desdeElDia && c.DiasComparados == 0)
                .OrderBy(c => c.Id).Select(c => (DateTime?)c.FechaUtc).FirstOrDefaultAsync(ct);
            estados.Add(new EstadoDelCuadre(sucursal.Id, sucursal.Nombre, EnUtc(ultimo?.FechaUtc), ultimo?.Resultado, EnUtc(comparado?.FechaUtc),
                conDiferencia, sinCuadrar)
            {
                ConDiaDistinto = conDiaDistinto, DiasDistintos = DiasDistintos(conDia?.Dias),
                DiaSinCompararDesdeUtc = EnUtc(diaSinCompararDesde), DiaSinCompararDeMas = vive - diaSinCompararDesde > SinCompararMaximo,
                VersionesDistintasDesdeUtc = EnUtc(versionesDesde), Estructura = loQueDijo?.Estructura, Programa = loQueDijo?.Programa,
                VersionesDeMas = versionesDeMas, SinCompararDeMas = sinCompararDeMas,
                NuncaComparadoDesdeUtc = EnUtc(nuncaDesde), NuncaComparadoDeMas = vive - nuncaDesde > SinCompararMaximo,
                ReplicaSinLeerDesdeUtc = EnUtc(sinLeer?.FechaUtc),
                ReplicaSinLeerDeMas = sinLeer is not null && sinLeer.UltimaUtc - sinLeer.FechaUtc > SinCuadreMaximo,
                CortaEnEleventa = ultimo?.CortaEnEleventa,
                CobraEnEleventa = ultimo?.CobraEnEleventa,
            });
        }
        return estados;
    }

    /// <summary>
    /// Las tablas del modelo que llevan más de <see cref="SinCompararMaximo"/> sin compararse: no se compararon en el último cuadre
    /// de antes de ese plazo que dijo algo de las tablas, ni en ninguno de los comparados desde entonces. Los de «otro instante» no
    /// dicen nada; en los de «sin comparar» y «espera» no se comparó ninguna.
    /// </summary>
    private static async Task<IReadOnlyList<string>> SinCompararDeMasAsync(IQueryable<CuadreDeSucursal> suyos, DateTime desde, CancellationToken ct)
    {
        var deAntes = await suyos.Where(c => c.FechaUtc < desde && c.Resultado != OtroInstante)
            .OrderByDescending(c => c.Id).Select(c => new { c.Resultado, c.SinComparar }).FirstOrDefaultAsync(ct);
        if (deAntes is null)
            return [];
        var siguen = new SortedSet<string>(
            deAntes.Resultado == Cuadra || deAntes.Resultado == Distinto ? Nombres(deAntes.SinComparar) : DelModelo.Value.Keys,
            StringComparer.Ordinal);
        // Solo las que hoy son del modelo: una que ya no lo es no está «sin comparar».
        siguen.IntersectWith(DelModelo.Value.Keys);
        if (siguen.Count == 0)
            return [];
        // Lo normal es una sola lista, y vacía: aquí se acaba.
        foreach (var lista in await suyos.Where(c => c.FechaUtc >= desde && (c.Resultado == Cuadra || c.Resultado == Distinto))
                     .Select(c => c.SinComparar).Distinct().ToListAsync(ct))
        {
            siguen.IntersectWith(Nombres(lista));
            if (siguen.Count == 0)
                return [];
        }
        return [.. siguen];
    }

    /// <summary>Como se guarda un resultado: con su nombre del contrato («otroInstante»).</summary>
    public static string Nombre(ResultadoDelCuadre resultado) => JsonNamingPolicy.CamelCase.ConvertName(resultado.ToString());

    /// <summary>Las tablas que no coincidieron en un cuadre guardado.</summary>
    public static IReadOnlyList<TablaDistinta> TablasDistintas(CuadreDeSucursal cuadre) =>
        JsonSerializer.Deserialize<List<TablaDistinta>>(cuadre.Distintas, ContratoDelCuadre.Json) ?? [];

    /// <summary>Las tablas del modelo del central que no se compararon en un cuadre guardado.</summary>
    public static IReadOnlyList<string> TablasSinComparar(CuadreDeSucursal cuadre) => Nombres(cuadre.SinComparar);

    /// <summary>Las tablas que seguían distintas al guardar un cuadre (<see cref="CuadreDeSucursal.SiguenDistintas"/>).</summary>
    public static IReadOnlyList<TablaQueSigue> TablasQueSiguen(string? guardadas) =>
        guardadas is null ? [] : JsonSerializer.Deserialize<List<TablaQueSigue>>(guardadas, ContratoDelCuadre.Json) ?? [];

    /// <summary>Los días que no coincidieron en un cuadre guardado (<see cref="CuadreDeSucursal.Dias"/>); vacío si no se compararon.</summary>
    public static IReadOnlyList<DiaDistinto> DiasDistintos(string? guardados) =>
        guardados is null ? [] : JsonSerializer.Deserialize<List<DiaDistinto>>(guardados, ContratoDelCuadre.Json) ?? [];

    private static List<string> Nombres(string guardados) => JsonSerializer.Deserialize<List<string>>(guardados, ContratoDelCuadre.Json) ?? [];

    private static DateTime? Mayor(DateTime? una, DateTime? otra) => una is null || otra > una ? otra : una;

    /// <summary>Una fecha que sale de central.db es UTC, aunque la base no lo diga.</summary>
    private static DateTime? EnUtc(DateTime? fecha) => fecha is { } f ? DateTime.SpecifyKind(f, DateTimeKind.Utc) : null;

    /// <summary>
    /// Las referencias rotas en <paramref name="replica"/> (<c>PRAGMA foreign_key_check</c>), contando solo las que van entre tablas y
    /// columnas que suben (<see cref="LoQueSubeAlCentral"/>). Nunca lee ni devuelve los valores de las filas.
    /// </summary>
    public static async Task<IReadOnlyList<ReferenciaSuelta>> ReferenciasSueltasAsync(SqliteConnection replica, CancellationToken ct = default)
    {
        var errores = new Dictionary<(string Tabla, string Padre, long FkId), int>();
        await using (var revisar = replica.CreateCommand())
        {
            revisar.CommandText = "PRAGMA foreign_key_check";
            await using var lector = await revisar.ExecuteReaderAsync(ct);
            while (await lector.ReadAsync(ct))
            {
                var clave = (lector.GetString(0), lector.GetString(2), lector.GetInt64(3));
                errores[clave] = errores.GetValueOrDefault(clave) + 1;
            }
        }
        if (errores.Count == 0)
            return [];

        var porTabla = new Dictionary<(string Tabla, string Padre), int>();
        var listas = new Dictionary<string, Dictionary<long, List<(string Desde, string Hasta)>>>(StringComparer.Ordinal);
        foreach (var ((tabla, padre, fkid), cuantas) in errores)
        {
            if (!DelModelo.Value.TryGetValue(tabla, out var hijaInfo) || !DelModelo.Value.TryGetValue(padre, out var padreInfo))
                continue;
            if (!listas.TryGetValue(tabla, out var fks))
            {
                fks = new Dictionary<long, List<(string Desde, string Hasta)>>();
                await using var fkCmd = replica.CreateCommand();
                fkCmd.CommandText = $"PRAGMA foreign_key_list(\"{tabla.Replace("\"", "\"\"")}\")";
                await using var lector = await fkCmd.ExecuteReaderAsync(ct);
                while (await lector.ReadAsync(ct))
                {
                    var id = lector.GetInt64(0);
                    var desde = lector.GetString(3);
                    var hasta = lector.IsDBNull(4) ? "" : lector.GetString(4);
                    if (!fks.TryGetValue(id, out var cols))
                        fks[id] = cols = [];
                    cols.Add((desde, hasta));
                }
                listas[tabla] = fks;
            }
            if (!fks.TryGetValue(fkid, out var pares) || pares.Count == 0)
                continue;
            var sube = pares.All(p =>
                hijaInfo.Columnas.Contains(p.Desde, StringComparer.Ordinal)
                && (string.IsNullOrEmpty(p.Hasta)
                    ? padreInfo.Llave.All(l => padreInfo.Columnas.Contains(l, StringComparer.Ordinal))
                    : padreInfo.Columnas.Contains(p.Hasta, StringComparer.Ordinal)));
            if (!sube)
                continue;
            porTabla[(tabla, padre)] = porTabla.GetValueOrDefault((tabla, padre)) + cuantas;
        }
        return porTabla
            .OrderBy(p => p.Key.Tabla, StringComparer.Ordinal)
            .ThenBy(p => p.Key.Padre, StringComparer.Ordinal)
            .Select(p => new ReferenciaSuelta(p.Key.Tabla, p.Key.Padre, p.Value))
            .ToList();
    }

    private static RecepcionDelCuadre AhoraNo() =>
        new(503, new ErrorDelCentral("El central no puede cuadrar esta sucursal ahora: se vuelve a intentar después."), ReintentarDespues);

    /// <summary>Lo que salió de comparar, o de no poder: con esto se guarda y se contesta.</summary>
    private sealed record Veredicto(ResultadoDelCuadre Resultado, Guid Epoca, long Hasta)
    {
        public IReadOnlyList<string> Iguales { get; init; } = [];
        public IReadOnlyList<TablaDistinta> Distintas { get; init; } = [];

        /// <summary>Las tablas del modelo del central que no se compararon.</summary>
        public IReadOnlyList<string> SinComparar { get; init; } = [];

        /// <summary>Los nombres que mandó la tienda y el central no conoce.</summary>
        public IReadOnlyList<string> Desconocidas { get; init; } = [];

        public IReadOnlyList<DetalleDeUnaTabla> Detalle { get; init; } = [];

        /// <summary>Los días como negocio que no coinciden, con el nombre de sus partidas distintas.</summary>
        public IReadOnlyList<DiaDistinto> Dias { get; init; } = [];

        /// <summary>Cuántos días se compararon; cero si la tienda mandó sus días y no se compararon. Nulo si no los mandó.</summary>
        public int? DiasComparados { get; init; }

        /// <summary>Columnas que no suben al central y se vaciaron en la comprobación diaria.</summary>
        public IReadOnlyList<ColumnaVaciada> Vaciadas { get; init; } = [];

        /// <summary>Referencias sueltas entre tablas y columnas que suben.</summary>
        public IReadOnlyList<ReferenciaSuelta> ReferenciasSueltas { get; init; } = [];
    }

    /// <summary>
    /// La réplica está ahí pero el cuadre no la puede leer: no dice de quién es, es de otra sucursal o la base no se deja leer. Los
    /// lotes pueden seguir entrando, así que no es <see cref="ReplicaDanada"/>.
    /// </summary>
    private sealed class ReplicaSinLeer(string motivo) : Exception(motivo);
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

/// <summary>Cuántas filas de <paramref name="Tabla"/> apuntan a una fila que no existe en <paramref name="Padre"/>.</summary>
public sealed record ReferenciaSuelta(string Tabla, string Padre, int Cuantas);

/// <summary>Una tabla que no coincidió en un cuadre y, si llegaron sus tramos, en cuántos.</summary>
public sealed record TablaDistinta(string Tabla, int? Tramos);

/// <summary>
/// Una tabla cuya última comparación no coincidió (<see cref="CuadreDelCentral.SiguenDistintas"/>).
/// </summary>
/// <param name="DesdeUtc">Desde cuándo sale distinta sin haber coincidido: la hora del central en el primer cuadre en que salió así.</param>
/// <param name="EnDiferencia">Si ya es una diferencia que no se corrigió sola: lo sigue siendo hasta que se compare y coincida.</param>
public sealed record TablaQueSigue(string Tabla, DateTime DesdeUtc, bool EnDiferencia);

/// <summary>Cómo va el cuadre de una sucursal, para el latido y para quien lo consulte en el central. Sin cuentas ni importes.</summary>
/// <param name="UltimoUtc">Cuándo llegó su último resumen (hora del central); nulo si nunca mandó uno.</param>
/// <param name="Ultimo">Cómo salió ese: <c>cuadra</c>, <c>distinto</c>, <c>otroInstante</c>, <c>sinComparar</c> o <c>espera</c>.</param>
/// <param name="ComparadoUtc">Cuándo fue el último que sí se comparó (cuadra o distinto).</param>
/// <param name="ConDiferencia">Si tiene una diferencia que no se corrigió sola y sigue sin resolverse.</param>
/// <param name="SinCuadrar">
/// Si ya cuadraba y, pasadas <see cref="CuadreDelCentral.SinCuadreMaximo"/> de su último cuadre comparado, siguen llegando sus
/// lotes o sus resúmenes sin que ninguno se compare. Con versiones distintas (<see cref="VersionesDistintasDesdeUtc"/>) no:
/// entonces el plazo es el de <see cref="VersionesDeMas"/>.
/// </param>
public sealed record EstadoDelCuadre(Guid Sucursal, string Nombre, DateTime? UltimoUtc, string? Ultimo, DateTime? ComparadoUtc,
    bool ConDiferencia, bool SinCuadrar)
{
    /// <summary>
    /// Desde cuándo sus cuadres salen «sin comparar» o «espera» sin que ninguno se haya comparado después: la tienda y el central
    /// no tienen la misma versión. Nulo si no pasa.
    /// </summary>
    public DateTime? VersionesDistintasDesdeUtc { get; init; }

    /// <summary>La estructura que dijo la tienda en el último de esos; nula si no hay, o si mandó un cuadre que este central no lee.</summary>
    public string? Estructura { get; init; }

    /// <summary>La versión del programa que dijo la tienda en el último de esos; nula igual que <see cref="Estructura"/>.</summary>
    public string? Programa { get; init; }

    /// <summary>Si las versiones distintas ya duran más de <see cref="CuadreDelCentral.SinCompararMaximo"/>: solo falta actualizar.</summary>
    public bool VersionesDeMas { get; init; }

    /// <summary>
    /// Las tablas del modelo del central que llevan más de <see cref="CuadreDelCentral.SinCompararMaximo"/> sin compararse aunque
    /// sus cuadres sí se comparan (vacía si ya falla por <see cref="VersionesDeMas"/>: ahí no se compara ninguna).
    /// </summary>
    public IReadOnlyList<string> SinCompararDeMas { get; init; } = [];

    /// <summary>
    /// Desde cuándo manda resúmenes sin que ninguno se haya comparado nunca: la hora de su primer cuadre. Nulo si ya se comparó
    /// alguno, o si todavía no manda ninguno.
    /// </summary>
    public DateTime? NuncaComparadoDesdeUtc { get; init; }

    /// <summary>
    /// Si pasados <see cref="CuadreDelCentral.SinCompararMaximo"/> de ese primero siguen llegando sus resúmenes o sus lotes y
    /// ninguno se ha comparado.
    /// </summary>
    public bool NuncaComparadoDeMas { get; init; }

    /// <summary>
    /// Desde cuándo su réplica no se deja leer para cuadrarla (el aviso <see cref="MotivosDeAviso.ReplicaSinCuadrar"/> sin
    /// resolver); nulo si no pasa.
    /// </summary>
    public DateTime? ReplicaSinLeerDesdeUtc { get; init; }

    /// <summary>
    /// Si pasadas <see cref="CuadreDelCentral.SinCuadreMaximo"/> de la primera vez la tienda volvió a intentar y sigue sin dejarse
    /// leer.
    /// </summary>
    public bool ReplicaSinLeerDeMas { get; init; }

    /// <summary>
    /// Si el corte del día no da lo mismo sobre su réplica que en la tienda, con las filas iguales (el aviso
    /// <see cref="MotivosDeAviso.CuadreDia"/> sin resolver).
    /// </summary>
    public bool ConDiaDistinto { get; init; }

    /// <summary>
    /// Los días que no coincidieron en el último cuadre que comparó el día, con el nombre de sus partidas distintas. Sin importes.
    /// </summary>
    public IReadOnlyList<DiaDistinto> DiasDistintos { get; init; } = [];

    /// <summary>
    /// Desde cuándo la tienda manda sus días y el central no los compara (otra versión del programa, o el corte no se pudo armar
    /// en alguno de los dos lados): la hora del primer cuadre así después del último que sí comparó el día. Nulo si no pasa. No
    /// cuentan los cuadres sin días: los de antes del paso 6d, los de una tienda que todavía no los manda y los que llevan tramos.
    /// </summary>
    public DateTime? DiaSinCompararDesdeUtc { get; init; }

    /// <summary>
    /// Si pasados <see cref="CuadreDelCentral.SinCompararMaximo"/> de ese primero la tienda sigue ahí y el día sigue sin
    /// compararse. Lo normal es que solo falte actualizar; con la misma versión en los dos lados, el corte no se pudo armar y el
    /// registro dice en cuál.
    /// </summary>
    public bool DiaSinCompararDeMas { get; init; }

    /// <summary>Si la tienda dijo que corta en eleventa en su último cuadre (nulo si no se sabe).</summary>
    public bool? CortaEnEleventa { get; init; }

    /// <summary>Si la tienda dijo que cobra en eleventa en su último cuadre (nulo si no lo mandó o no se sabe).</summary>
    public bool? CobraEnEleventa { get; init; }

    /// <summary>Si el latido debe marcar falla por esta sucursal.</summary>
    public bool Falla =>
        ConDiferencia || SinCuadrar || VersionesDeMas || SinCompararDeMas.Count > 0 || NuncaComparadoDeMas || ReplicaSinLeerDeMas
        || ConDiaDistinto || DiaSinCompararDeMas;
}

/// <summary>Para las pruebas: lo que en el central de verdad no cambia.</summary>
public sealed class OpcionesDelCuadre
{
    /// <summary>Las llaves que caben en el detalle de una respuesta; por omisión, las del contrato.</summary>
    public int LlavesDelDetalle { get; init; } = ContratoDelCuadre.LlavesDelDetalleMaximas;

    /// <summary>Los bytes que caben en el detalle de una respuesta; por omisión, los del contrato.</summary>
    public int BytesDelDetalle { get; init; } = ContratoDelCuadre.BytesDelDetalleMaximos;

    /// <summary>Los cuadres comparados que se miran para contar rondas; por omisión, <see cref="CuadreDelCentral.ComparadosQueSeMiran"/>.</summary>
    public int ComparadosQueSeMiran { get; init; } = CuadreDelCentral.ComparadosQueSeMiran;

    /// <summary>Se llama con el candado de la sucursal ya tomado, antes de abrir la réplica (las pruebas mandan un lote ahí).</summary>
    public Action? ConElCandado { get; init; }

    /// <summary>La versión del programa de este central; por omisión, la de su compilación (<see cref="ContratoDelCuadre.ProgramaDe"/>).</summary>
    public string? Programa { get; init; }
}
