using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PapeleriaPos.Nucleo.Central;

namespace PapeleriaPos.Datos.Central;

/// <summary>
/// El central recibe (docs/propuestas/central-subida-y-cuadre.md, paso 4 y «El contrato de la subida»): cada lote, de la sucursal de la
/// llave con que llegó, se aplica en orden por (sucursal, época, cambio), en una sola transacción de su réplica con «hasta dónde voy».
/// <list type="bullet">
/// <item>Repetido: no se vuelve a aplicar. Hueco o fuera de orden: no se aplica ni se guarda; se dice desde dónde.</item>
/// <item>Época nueva: la réplica anterior se aparta y empieza otra. De una época apartada: se rechaza.</item>
/// <item>Lo que este central no conoce (protocolo, estructura, tabla): a cuarentena, tal cual, y se aplica al arrancar ya actualizado.</item>
/// </list>
/// Los lotes de una sucursal van de uno en uno; los de sucursales distintas, a la par.
/// </summary>
public sealed class ReceptorDeLotes(string carpeta, ReplicasDelCentral replicas, TimeProvider reloj, ILogger<ReceptorDeLotes> registro,
    OpcionesDelReceptor? opciones = null)
{
    /// <summary>La carpeta de la cuarentena de cada sucursal, junto a su réplica.</summary>
    public const string CarpetaCuarentena = "cuarentena";

    /// <summary>Con más lotes de una sucursal esperando en cuarentena, el central contesta 503: algo está mal y no se llena el disco.</summary>
    public const int CuarentenaMaxima = 100;

    /// <summary>SQLITE_FULL: el disco (o el tope de la base) se llenó.</summary>
    private const int SqliteLlena = 13;

    private static readonly TimeSpan ReintentarSinEspacio = TimeSpan.FromMinutes(5);

    private readonly OpcionesDelReceptor _opciones = opciones ?? new OpcionesDelReceptor();
    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> _candados = new();
    private readonly Lazy<HashSet<string>> _estructuras = new(() =>
    {
        using var db = new PosDbContext(BaseDeDatos.Opciones("Data Source=:memory:"));
        return db.Database.GetMigrations().ToHashSet(StringComparer.Ordinal);
    });

    /// <summary>
    /// Recibe el cuerpo de un lote (gzip, ya leído con su límite) que llegó con la llave de <paramref name="sucursalDeLaLlave"/>.
    /// </summary>
    public Task<RecepcionDelLote> RecibirAsync(Guid sucursalDeLaLlave, byte[] cuerpo, CancellationToken ct = default) =>
        ProcesarAsync(sucursalDeLaLlave, cuerpo, desdeCuarentena: false, ct);

    /// <summary>
    /// Vuelve a intentar los lotes en cuarentena, en el orden en que llegaron: al arrancar el central (ya actualizado). Los que ahora se
    /// aplican, ya estaban o no se pueden aplicar nunca quedan resueltos; los que siguen sin conocerse, o con un hueco antes, esperan.
    /// Devuelve cuántos se resolvieron.
    /// </summary>
    public async Task<int> AplicarCuarentenaAsync(CancellationToken ct = default)
    {
        List<LoteEnCuarentena> pendientes;
        await using (var db = new CentralDbContext(CentralDbContext.Opciones(carpeta)))
            pendientes = await db.Cuarentena.Where(l => l.ResueltoUtc == null).OrderBy(l => l.Id).ToListAsync(ct);
        var resueltos = 0;
        foreach (var lote in pendientes)
        {
            RecepcionDelLote recepcion;
            try
            {
                recepcion = await ProcesarAsync(lote.SucursalId, await File.ReadAllBytesAsync(Path.Combine(carpeta, lote.Archivo), ct),
                    desdeCuarentena: true, ct);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                registro.LogWarning(ex, "No se pudo leer el lote {Id} en cuarentena ({Archivo}); se queda esperando.", lote.Id, lote.Archivo);
                continue;
            }
            if (recepcion.Respuesta is not RespuestaDelLote { Resultado: not (ResultadoDelLote.Cuarentena or ResultadoDelLote.Hueco) } respuesta)
            {
                registro.LogInformation("El lote {Id} en cuarentena sigue esperando: {Motivo}", lote.Id, Motivo(recepcion));
                continue;
            }
            await using var db = new CentralDbContext(CentralDbContext.Opciones(carpeta));
            var guardado = await db.Cuarentena.SingleAsync(l => l.Id == lote.Id, ct);
            guardado.ResueltoUtc = reloj.GetUtcNow().UtcDateTime;
            guardado.Resultado = respuesta.Motivo is { } motivo ? $"{respuesta.Resultado}: {motivo}" : respuesta.Resultado.ToString();
            await db.SaveChangesAsync(ct);
            registro.LogInformation("El lote {Id} en cuarentena se resolvió: {Resultado}.", lote.Id, guardado.Resultado);
            resueltos++;
        }
        return resueltos;
    }

    private async Task<RecepcionDelLote> ProcesarAsync(Guid sucursalDeLaLlave, byte[] cuerpo, bool desdeCuarentena, CancellationToken ct)
    {
        byte[] json;
        CabeceraDelLote cabecera;
        try
        {
            json = await ContratoDeSubida.DescomprimirAsync(new MemoryStream(cuerpo, writable: false), ct);
            cabecera = ContratoDeSubida.LeerCabecera(json);
        }
        catch (LoteDemasiadoGrande ex)
        {
            return Rechazado(413, 0, ex.Message);
        }
        catch (LoteIlegible ex)
        {
            return Rechazado(400, 0, ex.Message);
        }
        if (cabecera.Sucursal != sucursalDeLaLlave)
            return new RecepcionDelLote(403, new ErrorDelCentral("El lote es de otra sucursal: cada llave escribe solo en la réplica de la suya."));

        var candado = _candados.GetOrAdd(sucursalDeLaLlave, _ => new SemaphoreSlim(1, 1));
        await candado.WaitAsync(ct);
        try
        {
            return await ProcesarEnOrdenAsync(cabecera, cuerpo, json, desdeCuarentena, ct);
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode == SqliteLlena)
        {
            registro.LogError("Sin espacio para el lote de {Sucursal} ({Desde}–{Hasta}): no se aplicó nada; la tienda lo vuelve a mandar.",
                cabecera.Sucursal, cabecera.Desde, cabecera.Hasta);
            return SinEspacio();
        }
        catch (IOException ex) when (EsDiscoLleno(ex))
        {
            registro.LogError("Sin espacio en el disco para el lote de {Sucursal} ({Desde}–{Hasta}): no se aplicó nada.",
                cabecera.Sucursal, cabecera.Desde, cabecera.Hasta);
            return SinEspacio();
        }
        finally
        {
            candado.Release();
        }
    }

    private async Task<RecepcionDelLote> ProcesarEnOrdenAsync(CabeceraDelLote cabecera, byte[] cuerpo, byte[] json, bool desdeCuarentena,
        CancellationToken ct)
    {
        // Lo que este central no conoce: un protocolo o una estructura más nuevos. Lo demás del lote quizá ni se lee.
        if (cabecera.Protocolo > ContratoDeSubida.Protocolo)
            return await CuarentenaAsync(cabecera, cuerpo, $"El protocolo {cabecera.Protocolo} es más nuevo que el del central ({ContratoDeSubida.Protocolo}).",
                desdeCuarentena, ct);
        if (!(_opciones.ConoceLaEstructura?.Invoke(cabecera.Estructura) ?? _estructuras.Value.Contains(cabecera.Estructura)))
            return await CuarentenaAsync(cabecera, cuerpo, $"La estructura «{cabecera.Estructura}» no está entre las migraciones del central: es más nueva.",
                desdeCuarentena, ct);

        LoteDeSubida lote;
        try
        {
            lote = ContratoDeSubida.LeerLote(json);
        }
        catch (LoteIlegible ex)
        {
            return Rechazado(400, 0, ex.Message);
        }
        catch (LoteInvalido ex)
        {
            return Rechazado(422, 0, ex.Message);
        }
        var desconocidas = lote.Tablas.Select(t => t.Tabla).Concat(lote.Borrados.Select(b => b.Tabla))
            .Where(t => !AplicadorDeLotes.Conoce(t)).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        if (desconocidas.Count > 0)
            return await CuarentenaAsync(cabecera, cuerpo, $"El central no conoce {(desconocidas.Count == 1 ? "la tabla" : "las tablas")} "
                + string.Join(", ", desconocidas.Select(t => $"«{t}»")) + ".", desdeCuarentena, ct);

        PlanDelLote plan;
        try
        {
            plan = AplicadorDeLotes.Revisar(lote);
        }
        catch (LoteInvalido ex)
        {
            return Rechazado(422, 0, ex.Message);
        }

        // La época: la vigente sale de central.db; una nueva que empieza en 0 aparta la réplica de antes.
        await using var central = new CentralDbContext(CentralDbContext.Opciones(carpeta));
        var sucursal = await central.Sucursales.SingleAsync(s => s.Id == lote.Sucursal, ct);
        sucursal.UltimoLoteUtc = reloj.GetUtcNow().UtcDateTime;
        if (await central.EpocasApartadas.AnyAsync(a => a.Epoca == lote.Epoca && a.SucursalId == lote.Sucursal, ct))
        {
            await central.SaveChangesAsync(ct);
            return Rechazado(422, 0, "El lote es de una época ya apartada (la base se restauró después): la tienda sube con su época de ahora.");
        }
        if (sucursal.Epoca != lote.Epoca)
        {
            if (lote.Desde != 0)
            {
                await central.SaveChangesAsync(ct);
                return new RecepcionDelLote(409, new RespuestaDelLote(ResultadoDelLote.Hueco, 0,
                    "Es una época nueva para el central: se sube desde el principio (desde 0)."));
            }
            if (sucursal.Epoca is { } anterior)
            {
                central.EpocasApartadas.Add(new EpocaApartada { Epoca = anterior, SucursalId = sucursal.Id, ApartadaUtc = sucursal.UltimoLoteUtc.Value });
                registro.LogWarning("La sucursal {Sucursal} empezó otra época ({Nueva}): la réplica de la época {Anterior} se aparta.",
                    sucursal.Id, lote.Epoca, anterior);
            }
            sucursal.Epoca = lote.Epoca;
        }
        // Primero central.db (cuál es la vigente) y después los archivos: si algo se corta en medio, al siguiente lote la réplica no
        // coincide con la vigente y se aparta entonces.
        await central.SaveChangesAsync(ct);
        if (await replicas.EpocaDeAsync(lote.Sucursal, ct) is { } deLaReplica && deLaReplica != lote.Epoca)
        {
            var apartada = replicas.Apartar(lote.Sucursal, deLaReplica);
            if (deLaReplica != Guid.Empty && await central.EpocasApartadas.FindAsync([deLaReplica], ct) is { } registrada)
            {
                registrada.Carpeta = apartada;
                await central.SaveChangesAsync(ct);
            }
        }
        if (!File.Exists(replicas.RutaDe(lote.Sucursal)))
            await replicas.CrearAsync(lote.Sucursal, lote.Epoca, ct);

        await using var conexion = await replicas.AbrirAsync(lote.Sucursal, ct);
        _opciones.AlAbrirLaReplica?.Invoke(conexion);
        await using var transaccion = (SqliteTransaction)await conexion.BeginTransactionAsync(ct);
        var hasta = await HastaAsync(conexion, transaccion, ct);
        if (lote.Desde > hasta)
            return new RecepcionDelLote(409, new RespuestaDelLote(ResultadoDelLote.Hueco, hasta,
                $"Al central le falta desde {hasta}: el lote empieza en {lote.Desde}."));
        if (lote.Hasta <= hasta)
            return new RecepcionDelLote(200, new RespuestaDelLote(ResultadoDelLote.Repetido, hasta));

        await AplicadorDeLotes.AplicarAsync(conexion, transaccion, plan, _opciones.AlAplicarFila, ct);
        await using (var avanzar = conexion.CreateCommand())
        {
            avanzar.Transaction = transaccion;
            avanzar.CommandText = $"UPDATE \"{ReplicasDelCentral.TablaRecibido}\" SET \"Hasta\" = $hasta, \"RecibidoUtc\" = $ahora WHERE \"Id\" = 1";
            avanzar.Parameters.AddWithValue("$hasta", lote.Hasta);
            avanzar.Parameters.AddWithValue("$ahora", reloj.GetUtcNow().UtcDateTime.ToString("O", CultureInfo.InvariantCulture));
            await avanzar.ExecuteNonQueryAsync(ct);
        }
        await transaccion.CommitAsync(ct);

        foreach (var (tabla, columnas) in plan.Descartadas)
            registro.LogWarning("Lote de {Sucursal} ({Desde}–{Hasta}): en «{Tabla}» se descartó {Columnas}: no sube al central.",
                lote.Sucursal, lote.Desde, lote.Hasta, tabla, string.Join(", ", columnas.Select(c => $"«{c}»")));
        registro.LogInformation("Lote de {Sucursal} aplicado: {Filas} filas y borrados, de {Desde} a {Hasta}.",
            lote.Sucursal, plan.CuantasFilas, lote.Desde, lote.Hasta);
        return new RecepcionDelLote(200, new RespuestaDelLote(ResultadoDelLote.Aceptado, lote.Hasta));
    }

    /// <summary>Hasta dónde va la réplica (la de la época vigente).</summary>
    private static async Task<long> HastaAsync(SqliteConnection conexion, SqliteTransaction transaccion, CancellationToken ct)
    {
        await using var comando = conexion.CreateCommand();
        comando.Transaction = transaccion;
        comando.CommandText = $"SELECT \"Hasta\" FROM \"{ReplicasDelCentral.TablaRecibido}\" WHERE \"Id\" = 1";
        return (long)(await comando.ExecuteScalarAsync(ct))!;
    }

    /// <summary>
    /// Guarda el lote tal cual (el cuerpo comprimido) en la cuarentena de su sucursal, una sola vez por contenido. No cambia hasta dónde va
    /// la réplica. Desde la cuarentena misma no se vuelve a guardar.
    /// </summary>
    private async Task<RecepcionDelLote> CuarentenaAsync(CabeceraDelLote cabecera, byte[] cuerpo, string motivo, bool desdeCuarentena,
        CancellationToken ct)
    {
        var hasta = await HastaActualAsync(cabecera, ct);
        var respuesta = new RecepcionDelLote(202, new RespuestaDelLote(ResultadoDelLote.Cuarentena, hasta,
            motivo + " Se guardó y se aplica al actualizar el central."));
        if (desdeCuarentena)
            return respuesta;
        var huella = Convert.ToHexStringLower(SHA256.HashData(cuerpo));
        await using var db = new CentralDbContext(CentralDbContext.Opciones(carpeta));
        if (await db.Cuarentena.AnyAsync(l => l.SucursalId == cabecera.Sucursal && l.Huella == huella, ct))
            return respuesta;
        if (await db.Cuarentena.CountAsync(l => l.SucursalId == cabecera.Sucursal && l.ResueltoUtc == null, ct) >= CuarentenaMaxima)
        {
            registro.LogError("La sucursal {Sucursal} ya tiene {Maximo} lotes en cuarentena: no se guardan más hasta actualizar el central.",
                cabecera.Sucursal, CuarentenaMaxima);
            return new RecepcionDelLote(503, new ErrorDelCentral(
                $"El central ya tiene {CuarentenaMaxima} lotes de esta sucursal esperando a que se actualice: no guarda más."), ReintentarSinEspacio);
        }
        var ahora = reloj.GetUtcNow().UtcDateTime;
        var relativo = Path.Combine(ReplicasDelCentral.CarpetaSucursales, cabecera.Sucursal.ToString("D"), CarpetaCuarentena,
            $"{ahora:yyyyMMddHHmmssfff}-{cabecera.Desde}-{cabecera.Hasta}-{huella[..8]}.json.gz");
        var archivo = Path.Combine(carpeta, relativo);
        Directory.CreateDirectory(Path.GetDirectoryName(archivo)!);
        await File.WriteAllBytesAsync(archivo + ".escribiendo", cuerpo, ct);
        File.Move(archivo + ".escribiendo", archivo, overwrite: true);
        db.Cuarentena.Add(new LoteEnCuarentena
        {
            SucursalId = cabecera.Sucursal, Epoca = cabecera.Epoca, Protocolo = cabecera.Protocolo, Estructura = cabecera.Estructura,
            Desde = cabecera.Desde, Hasta = cabecera.Hasta, Motivo = motivo, Archivo = relativo, Huella = huella, RecibidoUtc = ahora,
        });
        await db.SaveChangesAsync(ct);
        registro.LogWarning("Lote de {Sucursal} ({Desde}–{Hasta}) a cuarentena: {Motivo}", cabecera.Sucursal, cabecera.Desde, cabecera.Hasta, motivo);
        return respuesta;
    }

    /// <summary>Hasta dónde va la réplica si es de la época del lote; si no, 0.</summary>
    private async Task<long> HastaActualAsync(CabeceraDelLote cabecera, CancellationToken ct)
    {
        if (await replicas.EpocaDeAsync(cabecera.Sucursal, ct) != cabecera.Epoca)
            return 0;
        await using var conexion = await replicas.AbrirAsync(cabecera.Sucursal, ct);
        await using var transaccion = (SqliteTransaction)await conexion.BeginTransactionAsync(ct);
        return await HastaAsync(conexion, transaccion, ct);
    }

    private static RecepcionDelLote Rechazado(int http, long hasta, string motivo) =>
        new(http, new RespuestaDelLote(ResultadoDelLote.Rechazado, hasta, motivo));

    private static RecepcionDelLote SinEspacio() =>
        new(503, new ErrorDelCentral("El central no tiene espacio ahora: no aplicó nada. Se vuelve a mandar después."), ReintentarSinEspacio);

    private static string? Motivo(RecepcionDelLote recepcion) => recepcion.Respuesta switch
    {
        RespuestaDelLote respuesta => respuesta.Motivo,
        ErrorDelCentral error => error.Motivo,
        _ => null,
    };

    /// <summary>ENOSPC en Linux (28) o ERROR_DISK_FULL / ERROR_HANDLE_DISK_FULL en Windows.</summary>
    private static bool EsDiscoLleno(IOException ex) => (ex.HResult & 0xFFFF) is 28 or 112 or 39;
}

/// <summary>Lo que se contesta: el código HTTP, el cuerpo (<see cref="RespuestaDelLote"/> o <see cref="ErrorDelCentral"/>) y cuándo reintentar.</summary>
public sealed record RecepcionDelLote(int Http, object Respuesta, TimeSpan? ReintentarEn = null);

/// <summary>Para las pruebas: lo que en el central de verdad no cambia.</summary>
public sealed class OpcionesDelReceptor
{
    /// <summary>Si el central conoce una estructura; por omisión, si está entre sus migraciones. Las pruebas simulan un central actualizado.</summary>
    public Func<string, bool>? ConoceLaEstructura { get; init; }

    /// <summary>Se llama con cada réplica recién abierta para un lote (las pruebas le ponen un tope de páginas: el disco lleno).</summary>
    public Action<SqliteConnection>? AlAbrirLaReplica { get; init; }

    /// <summary>Se llama después de cada fila o borrado aplicado, con cuántos van (las pruebas cortan el lote a la mitad).</summary>
    public Action<int>? AlAplicarFila { get; init; }
}
