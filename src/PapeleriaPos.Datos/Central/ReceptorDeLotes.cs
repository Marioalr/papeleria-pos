using System.Collections.Concurrent;
using System.Globalization;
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
/// <item>Época nueva: la réplica anterior se aparta (nunca se borra) y empieza otra, con un aviso para el dueño. De una época apartada:
/// se rechaza.</item>
/// <item>Lo que este central no conoce (protocolo, estructura, tabla): cuarentena. No aplica ni guarda nada; anota que la sucursal espera
/// a que se actualice. La tienda no borra sus marcas y lo vuelve a mandar.</item>
/// <item>Una tienda más vieja que <see cref="ContratoDeSubida.EstructuraMinima"/>: se rechaza con «actualiza la tienda».</item>
/// </list>
/// Los lotes de una sucursal van de uno en uno; los de sucursales distintas, a la par.
/// </summary>
public sealed class ReceptorDeLotes(string carpeta, ReplicasDelCentral replicas, TimeProvider reloj, ILogger<ReceptorDeLotes> registro,
    OpcionesDelReceptor? opciones = null)
{
    /// <summary>Con más réplicas apartadas que esto en una sucursal, cada vez que se aparta otra queda un aviso: no se borran solas.</summary>
    public const int ApartadasSinAviso = 3;

    /// <summary>Con menos espacio libre que esto en el disco del central, cada vez que se aparta una réplica queda un aviso.</summary>
    public const long EspacioSinAviso = 2L * 1024 * 1024 * 1024;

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
    public async Task<RecepcionDelLote> RecibirAsync(Guid sucursalDeLaLlave, byte[] cuerpo, CancellationToken ct = default)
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
            return await ProcesarEnOrdenAsync(cabecera, json, ct);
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

    private async Task<RecepcionDelLote> ProcesarEnOrdenAsync(CabeceraDelLote cabecera, byte[] json, CancellationToken ct)
    {
        // Lo que este central no conoce: un protocolo o una estructura más nuevos. Lo demás del lote quizá ni se lee.
        if (cabecera.Protocolo > ContratoDeSubida.Protocolo)
            return await EsperarAsync(cabecera, $"El protocolo {cabecera.Protocolo} es más nuevo que el del central ({ContratoDeSubida.Protocolo}).", ct);
        if (!(_opciones.ConoceLaEstructura?.Invoke(cabecera.Estructura) ?? _estructuras.Value.Contains(cabecera.Estructura)))
            return await EsperarAsync(cabecera, $"La estructura «{cabecera.Estructura}» no está entre las migraciones del central: es más nueva.", ct);
        // Y lo que ya no puede leer bien: una tienda de antes de una migración que quitó o renombró algo que viaja.
        if (string.CompareOrdinal(cabecera.Estructura, ContratoDeSubida.EstructuraMinima) < 0)
            return Rechazado(422, 0, $"La tienda tiene la estructura «{cabecera.Estructura}», más vieja que la mínima que lee el central "
                + $"(«{ContratoDeSubida.EstructuraMinima}»): actualiza la tienda. No se aplicó nada; lo marcado se queda en la tienda.");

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
            return await EsperarAsync(cabecera, $"El central no conoce {(desconocidas.Count == 1 ? "la tabla" : "las tablas")} "
                + string.Join(", ", desconocidas.Select(t => $"«{t}»")) + ".", ct);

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
        var ahora = reloj.GetUtcNow().UtcDateTime;
        sucursal.UltimoLoteUtc = ahora;
        if (await central.EpocasApartadas.AnyAsync(a => a.Epoca == lote.Epoca && a.SucursalId == lote.Sucursal, ct))
        {
            await central.SaveChangesAsync(ct);
            return Rechazado(422, 0, "El lote es de una época ya apartada (la base se restauró o subió todo otra vez después): la tienda sube "
                + "con su época de ahora.");
        }
        var epocaNueva = false;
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
                central.EpocasApartadas.Add(new EpocaApartada { Epoca = anterior, SucursalId = sucursal.Id, ApartadaUtc = ahora });
                Avisar(central, sucursal.Id, $"La sucursal «{sucursal.Nombre}» empezó una época nueva el "
                    + $"{Nucleo.HoraMexico.ALocal(ahora):yyyy-MM-dd HH:mm} (restauró un respaldo o volvió a subir todo): su réplica de antes se apartó.");
                epocaNueva = true;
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
                registrada.Carpeta = apartada;
            AvisarDelEspacio(central, sucursal);
            await central.SaveChangesAsync(ct);
        }
        else if (epocaNueva)
        {
            AvisarDelEspacio(central, sucursal);
            await central.SaveChangesAsync(ct);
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
        {
            await transaccion.RollbackAsync(ct);
            await YaNoEsperaAsync(central, sucursal, ct);
            return new RecepcionDelLote(200, new RespuestaDelLote(ResultadoDelLote.Repetido, hasta));
        }

        var quitadas = await AplicadorDeLotes.AplicarAsync(conexion, transaccion, plan, _opciones.AlAplicarFila, ct);
        await using (var avanzar = conexion.CreateCommand())
        {
            avanzar.Transaction = transaccion;
            avanzar.CommandText = $"UPDATE \"{ReplicasDelCentral.TablaRecibido}\" SET \"Hasta\" = $hasta, \"RecibidoUtc\" = $ahora WHERE \"Id\" = 1";
            avanzar.Parameters.AddWithValue("$hasta", lote.Hasta);
            avanzar.Parameters.AddWithValue("$ahora", ahora.ToString("O", CultureInfo.InvariantCulture));
            await avanzar.ExecuteNonQueryAsync(ct);
        }
        await transaccion.CommitAsync(ct);

        foreach (var (tabla, columnas) in plan.Descartadas)
            registro.LogWarning("Lote de {Sucursal} ({Desde}–{Hasta}): en «{Tabla}» se descartó {Columnas}: no sube al central.",
                lote.Sucursal, lote.Desde, lote.Hasta, tabla, string.Join(", ", columnas.Select(c => $"«{c}»")));
        foreach (var quitada in quitadas)
            registro.LogWarning("Lote de {Sucursal} ({Desde}–{Hasta}): se quitó de la réplica {Fila}: chocaba con una fila que llegó; su estado "
                + "nuevo viene después. Si no llega, el cuadre lo encuentra.", lote.Sucursal, lote.Desde, lote.Hasta, quitada.ToString());
        sucursal.FilasQuitadasPorChoque += quitadas.Count;
        await YaNoEsperaAsync(central, sucursal, ct);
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
    /// Cuarentena: el lote trae algo que este central no conoce. No se aplica ni se guarda (la tienda no borra sus marcas y lo vuelve a
    /// mandar); se anota que la sucursal espera a que se actualice el central, y queda en el registro.
    /// </summary>
    private async Task<RecepcionDelLote> EsperarAsync(CabeceraDelLote cabecera, string motivo, CancellationToken ct)
    {
        await using var central = new CentralDbContext(CentralDbContext.Opciones(carpeta));
        var sucursal = await central.Sucursales.SingleAsync(s => s.Id == cabecera.Sucursal, ct);
        sucursal.UltimoLoteUtc = reloj.GetUtcNow().UtcDateTime;
        sucursal.EsperaDesdeUtc ??= sucursal.UltimoLoteUtc;
        sucursal.EsperaMotivo = motivo;
        await central.SaveChangesAsync(ct);
        registro.LogWarning("La sucursal {Sucursal} espera a que se actualice el central (lote {Desde}–{Hasta}): {Motivo}",
            cabecera.Sucursal, cabecera.Desde, cabecera.Hasta, motivo);
        return new RecepcionDelLote(202, new RespuestaDelLote(ResultadoDelLote.Cuarentena, await HastaActualAsync(cabecera, ct),
            motivo + " No se aplicó nada: se vuelve a mandar cuando el central se actualice."));
    }

    /// <summary>Ya le aceptó un lote: si esperaba a que se actualizara el central, ya no.</summary>
    private static async Task YaNoEsperaAsync(CentralDbContext central, SucursalEnlazada sucursal, CancellationToken ct)
    {
        sucursal.EsperaDesdeUtc = null;
        sucursal.EsperaMotivo = null;
        await central.SaveChangesAsync(ct);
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

    /// <summary>Un aviso para el dueño, en central.db y en el registro.</summary>
    private void Avisar(CentralDbContext central, Guid? sucursal, string texto)
    {
        central.Avisos.Add(new AvisoDelCentral { SucursalId = sucursal, FechaUtc = reloj.GetUtcNow().UtcDateTime, Texto = texto });
        registro.LogWarning("Aviso para el dueño: {Aviso}", texto);
    }

    /// <summary>Las réplicas apartadas no se borran solas: con muchas, o con poco disco, se avisa cada vez que se aparta otra.</summary>
    private void AvisarDelEspacio(CentralDbContext central, SucursalEnlazada sucursal)
    {
        var apartadas = Path.Combine(replicas.CarpetaDe(sucursal.Id), ReplicasDelCentral.CarpetaApartadas);
        var cuantas = Directory.Exists(apartadas) ? Directory.GetDirectories(apartadas).Length : 0;
        if (cuantas > ApartadasSinAviso)
            Avisar(central, sucursal.Id, $"La sucursal «{sucursal.Nombre}» tiene {cuantas} réplicas apartadas en {apartadas}. No se borran solas: "
                + "borra a mano las que ya no sirvan.");
        var libre = _opciones.EspacioLibre?.Invoke() ?? new DriveInfo(Path.GetFullPath(carpeta)).AvailableFreeSpace;
        if (libre < EspacioSinAviso)
            Avisar(central, null, $"Quedan {libre / 1024 / 1024} MB libres en el disco del central. Las réplicas apartadas no se borran solas.");
    }

    private static RecepcionDelLote Rechazado(int http, long hasta, string motivo) =>
        new(http, new RespuestaDelLote(ResultadoDelLote.Rechazado, hasta, motivo));

    private static RecepcionDelLote SinEspacio() =>
        new(503, new ErrorDelCentral("El central no tiene espacio ahora: no aplicó nada. Se vuelve a mandar después."), ReintentarSinEspacio);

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

    /// <summary>Cuánto espacio libre hay en el disco del central; por omisión, el de verdad.</summary>
    public Func<long>? EspacioLibre { get; init; }
}
