using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PapeleriaPos.Nucleo.Central;

namespace PapeleriaPos.Datos.Central;

/// <summary>
/// El central recibe (docs/propuestas/central-subida-y-cuadre.md, paso 4 y «El contrato de la subida»): cada lote, de la sucursal de la
/// llave con que llegó, se aplica en orden por (sucursal, época, cambio), en una sola transacción de su réplica con «hasta dónde voy».
/// Revisa en el orden del contrato («En qué orden revisa el central»):
/// <list type="bullet">
/// <item>Repetido: no se vuelve a aplicar. Hueco o fuera de orden: no se aplica ni se guarda; se dice desde dónde.</item>
/// <item>Época nueva: la réplica anterior se aparta (nunca se borra, hasta <see cref="ApartadasMaximas"/>) y empieza otra, con un aviso
/// para el dueño; no más seguido que <see cref="EntreEpocas"/>. De una época apartada: se rechaza.</item>
/// <item>Lo que este central no conoce (protocolo, estructura, tabla): cuarentena. No aplica ni guarda nada; anota que la sucursal espera
/// a que se actualice. La tienda no borra sus marcas y lo vuelve a mandar.</item>
/// <item>Una tienda más vieja que <see cref="ContratoDeSubida.EstructuraMinima"/>: se rechaza con «actualiza la tienda».</item>
/// </list>
/// Los lotes de una sucursal van de uno en uno, desde que se descomprimen; los de sucursales distintas, a la par.
/// </summary>
public sealed class ReceptorDeLotes(string carpeta, ReplicasDelCentral replicas, TimeProvider reloj, ILogger<ReceptorDeLotes> registro,
    OpcionesDelReceptor? opciones = null)
{
    /// <summary>Las réplicas apartadas que guarda el central por sucursal; con estas, una época nueva espera a que se borren a mano.</summary>
    public const int ApartadasMaximas = 5;

    /// <summary>
    /// El motivo de «rechazado» para un lote de una época ya apartada, para personas. La tienda reconoce ese rechazo por su código
    /// (<see cref="ContratoDeSubida.CodigoEpocaApartada"/>): su base regresó a una época que ya pasó, así que sube todo con época nueva en
    /// lugar de detenerse.
    /// </summary>
    public const string DeUnaEpocaApartada = "El lote es de una época ya apartada (la base se restauró o subió todo otra vez después): la tienda sube "
        + "con su época de ahora.";

    /// <summary>Lo menos que pasa entre dos épocas nuevas de una sucursal: una tienda que reinicia su subida completa no llena el disco.</summary>
    public static readonly TimeSpan EntreEpocas = TimeSpan.FromMinutes(10);

    /// <summary>Con menos espacio libre que esto en el disco del central, cada vez que se aparta una réplica queda un aviso.</summary>
    public const long EspacioSinAviso = 2L * 1024 * 1024 * 1024;

    /// <summary>Cuántas columnas descartadas se nombran en la línea del registro de un lote.</summary>
    private const int DescartadasNombradas = 10;

    /// <summary>SQLITE_FULL: el disco (o el tope de la base) se llenó.</summary>
    private const int SqliteLlena = 13;

    /// <summary>SQLITE_CONSTRAINT: una restricción de la base (un nulo donde no puede, una regla CHECK).</summary>
    private const int SqliteRestriccion = 19;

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
        // Con el candado desde antes de descomprimir: de cada sucursal, un lote de hasta 64 MB a la vez en memoria.
        var candado = _candados.GetOrAdd(sucursalDeLaLlave, _ => new SemaphoreSlim(1, 1));
        await candado.WaitAsync(ct);
        try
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
                return Rechazado(413, ex.Message);
            }
            catch (LoteIlegible ex)
            {
                return Ilegible(sucursalDeLaLlave, ex);
            }
            catch (LoteInvalido ex)
            {
                return Rechazado(422, ex.Message);
            }
            if (cabecera.Sucursal != sucursalDeLaLlave)
                return new RecepcionDelLote(403, new ErrorDelCentral("El lote es de otra sucursal: cada llave escribe solo en la réplica de la suya."));
            try
            {
                return await ProcesarEnOrdenAsync(cabecera, cuerpo, json, ct);
            }
            catch (SqliteException ex) when (ex.SqliteErrorCode == SqliteLlena)
            {
                registro.LogError("Sin espacio para el lote de {Sucursal} ({Desde}–{Hasta}): no se aplicó nada; la tienda lo vuelve a mandar.",
                    cabecera.Sucursal, cabecera.Desde, cabecera.Hasta);
                return SinEspacio();
            }
            catch (SqliteException ex) when (ex.SqliteErrorCode == SqliteRestriccion)
            {
                // Lo que se escribió del lote se deshizo con la transacción. Un 500 la tienda lo repetiría para siempre.
                registro.LogWarning("El lote de {Sucursal} ({Desde}–{Hasta}) no cumple una restricción de la base y no se aplicó: {Detalle}",
                    cabecera.Sucursal, cabecera.Desde, cabecera.Hasta, ex.Message);
                return Rechazado(422, "Un valor del lote no cumple una restricción de la base (un nulo donde no puede ir, por ejemplo): no se aplicó nada.");
            }
            catch (ReplicaDanada ex)
            {
                await using var central = new CentralDbContext(CentralDbContext.Opciones(carpeta));
                var sucursal = await central.Sucursales.SingleAsync(s => s.Id == ex.Sucursal, CancellationToken.None);
                Avisar(central, ex.Sucursal, MotivosDeAviso.ReplicaDanada,
                    $"La réplica de la sucursal «{sucursal.Nombre}» está dañada y no recibe lotes hasta que alguien la revise: {ex.Message}");
                await central.SaveChangesAsync(CancellationToken.None);
                return new RecepcionDelLote(503, new ErrorDelCentral("La réplica de esta sucursal está dañada en el central: se vuelve a intentar después."),
                    ReintentarSinEspacio);
            }
            catch (IOException ex) when (EsDiscoLleno(ex))
            {
                registro.LogError("Sin espacio en el disco para el lote de {Sucursal} ({Desde}–{Hasta}): no se aplicó nada.",
                    cabecera.Sucursal, cabecera.Desde, cabecera.Hasta);
                return SinEspacio();
            }
        }
        finally
        {
            candado.Release();
        }
    }

    private async Task<RecepcionDelLote> ProcesarEnOrdenAsync(CabeceraDelLote cabecera, byte[] cuerpo, byte[] json, CancellationToken ct)
    {
        // Lo que este central no conoce: un protocolo o una estructura más nuevos. Lo demás del lote quizá ni se lee.
        if (cabecera.Protocolo > ContratoDeSubida.Protocolo)
            return await EsperarAsync(cabecera, cuerpo, $"El protocolo {cabecera.Protocolo} es más nuevo que el del central ({ContratoDeSubida.Protocolo}).", ct);
        if (!(_opciones.ConoceLaEstructura?.Invoke(cabecera.Estructura) ?? _estructuras.Value.Contains(cabecera.Estructura)))
            return await EsperarAsync(cabecera, cuerpo, $"La estructura «{cabecera.Estructura}» no está entre las migraciones del central: es más nueva.", ct);
        // Y lo que ya no puede leer bien: una tienda de antes de una migración que quitó o renombró algo que viaja.
        if (string.CompareOrdinal(cabecera.Estructura, ContratoDeSubida.EstructuraMinima) < 0)
            return Rechazado(422, $"La tienda tiene la estructura «{cabecera.Estructura}», más vieja que la mínima que lee el central "
                + $"(«{ContratoDeSubida.EstructuraMinima}»): actualiza la tienda. No se aplicó nada; lo marcado se queda en la tienda.");

        LoteDeSubida lote;
        try
        {
            lote = ContratoDeSubida.LeerLote(json);
        }
        catch (LoteIlegible ex)
        {
            return Ilegible(cabecera.Sucursal, ex);
        }
        catch (LoteInvalido ex)
        {
            return Rechazado(422, ex.Message);
        }
        var desconocidas = lote.Tablas.Select(t => t.Tabla).Concat(lote.Borrados.Select(b => b.Tabla))
            .Where(t => !AplicadorDeLotes.Conoce(t)).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        if (desconocidas.Count > 0)
            return await EsperarAsync(cabecera, cuerpo, $"El central no conoce {desconocidas.Count} "
                + (desconocidas.Count == 1 ? "tabla" : "tablas") + $" del lote (la primera, «{desconocidas[0]}»).", ct);

        PlanDelLote plan;
        try
        {
            plan = AplicadorDeLotes.Revisar(lote);
        }
        catch (LoteInvalido ex)
        {
            return Rechazado(422, ex.Message);
        }

        // La época: la vigente sale de central.db; una nueva que empieza en 0 aparta la réplica de antes.
        await using var central = new CentralDbContext(CentralDbContext.Opciones(carpeta));
        var sucursal = await central.Sucursales.SingleAsync(s => s.Id == lote.Sucursal, ct);
        var ahora = reloj.GetUtcNow().UtcDateTime;
        sucursal.UltimoLoteUtc = ahora;
        if (await central.EpocasApartadas.AnyAsync(a => a.SucursalId == lote.Sucursal && a.Epoca == lote.Epoca, ct))
        {
            await central.SaveChangesAsync(ct);
            return Rechazado(422, DeUnaEpocaApartada, ContratoDeSubida.CodigoEpocaApartada);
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
                if (sucursal.EpocaDesdeUtc is { } desde && ahora - desde < EntreEpocas)
                {
                    await central.SaveChangesAsync(ct);
                    var falta = EntreEpocas - (ahora - desde);
                    registro.LogWarning("La sucursal {Sucursal} pidió otra época a los {Minutos:0.#} minutos de la anterior: espera.", sucursal.Id,
                        (ahora - desde).TotalMinutes);
                    return new RecepcionDelLote(503, new ErrorDelCentral(
                        $"Esta sucursal empezó otra época hace menos de {EntreEpocas.TotalMinutes:0} minutos: se vuelve a intentar después."), falta);
                }
                if (replicas.Apartadas(sucursal.Id) >= ApartadasMaximas)
                {
                    Avisar(central, sucursal.Id, MotivosDeAviso.TopeDeApartadas, $"La sucursal «{sucursal.Nombre}» quiere empezar una época nueva, pero ya tiene {ApartadasMaximas} "
                        + $"réplicas apartadas en {Path.Combine(replicas.CarpetaDe(sucursal.Id), ReplicasDelCentral.CarpetaApartadas)}: no se aparta "
                        + "otra. Borra a mano las que ya no sirvan; mientras, su subida espera.");
                    await central.SaveChangesAsync(ct);
                    return new RecepcionDelLote(503, new ErrorDelCentral(
                        $"El central ya guarda {ApartadasMaximas} réplicas apartadas de esta sucursal: espera a que el dueño borre alguna."),
                        ReintentarSinEspacio);
                }
                central.EpocasApartadas.Add(new EpocaApartada { Epoca = anterior, SucursalId = sucursal.Id, ApartadaUtc = ahora });
                await ResolverAsync(central, sucursal.Id, MotivosDeAviso.TopeDeApartadas, ct);
                Avisar(central, sucursal.Id, null, $"La sucursal «{sucursal.Nombre}» empezó una época nueva el "
                    + $"{Nucleo.HoraMexico.ALocal(ahora):yyyy-MM-dd HH:mm} (restauró un respaldo o volvió a subir todo): su réplica de antes se apartó.");
                await AvisarDelDiscoAsync(central, ct);
            }
            sucursal.Epoca = lote.Epoca;
            sucursal.EpocaDesdeUtc = ahora;
        }
        // Primero central.db (cuál es la vigente) y después los archivos: si algo se corta en medio, al siguiente lote la réplica no
        // coincide con la vigente y se aparta entonces.
        await central.SaveChangesAsync(ct);
        if (await replicas.EpocaDeAsync(lote.Sucursal, ct) is { } deLaReplica && deLaReplica != lote.Epoca)
        {
            var apartada = replicas.Apartar(lote.Sucursal, deLaReplica);
            if (await central.EpocasApartadas.SingleOrDefaultAsync(a => a.SucursalId == lote.Sucursal && a.Epoca == deLaReplica, ct) is { } registrada)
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
        {
            await transaccion.RollbackAsync(ct);
            YaNoEspera(sucursal);
            await central.SaveChangesAsync(ct);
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
        _opciones.AlConfirmar?.Invoke();
        // Ya confirmado en la réplica: lo que sigue (el registro, las filas quitadas, la espera) no se cancela aunque la petición se corte.

        var descartadas = plan.Descartadas.SelectMany(d => d.Value.Select(c => $"«{d.Key}.{c}»")).ToList();
        if (descartadas.Count > 0)
            registro.LogWarning("Lote de {Sucursal} ({Desde}–{Hasta}): se descartaron {Cuantas} columnas o tablas que no suben al central ({Cuales}).",
                lote.Sucursal, lote.Desde, lote.Hasta, descartadas.Count,
                string.Join(", ", descartadas.Take(DescartadasNombradas)) + (descartadas.Count > DescartadasNombradas ? ", …" : ""));
        // Las quitadas por chocar que no están al final del lote (el aplicador ya descartó las que el lote volvió a poner): para el cuadre.
        foreach (var quitada in quitadas)
        {
            central.FilasQuitadas.Add(new FilaQuitadaPorChoque
            {
                SucursalId = lote.Sucursal, Epoca = lote.Epoca, Tabla = quitada.Tabla, FechaUtc = ahora,
                Llave = JsonSerializer.Serialize(quitada.Llave, ContratoDeSubida.Json),
            });
            registro.LogWarning("Lote de {Sucursal} ({Desde}–{Hasta}): se quitó de la réplica {Fila}: chocaba con una fila que llegó; su estado "
                + "nuevo viene después. Queda en central.db para el cuadre.", lote.Sucursal, lote.Desde, lote.Hasta, quitada.ToString());
        }
        YaNoEspera(sucursal);
        // Su réplica ya recibe: si estaba dañada (y alguien la arregló o la quitó), ese aviso queda resuelto.
        await ResolverAsync(central, sucursal.Id, MotivosDeAviso.ReplicaDanada, CancellationToken.None);
        await central.SaveChangesAsync(CancellationToken.None);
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
    /// mandar); se anota que la sucursal espera a que se actualice el central, con la cabecera del lote, el motivo y la huella del cuerpo.
    /// </summary>
    private async Task<RecepcionDelLote> EsperarAsync(CabeceraDelLote cabecera, byte[] cuerpo, string motivo, CancellationToken ct)
    {
        await using var central = new CentralDbContext(CentralDbContext.Opciones(carpeta));
        var sucursal = await central.Sucursales.SingleAsync(s => s.Id == cabecera.Sucursal, ct);
        sucursal.UltimoLoteUtc = reloj.GetUtcNow().UtcDateTime;
        sucursal.EsperaDesdeUtc ??= sucursal.UltimoLoteUtc;
        sucursal.EsperaMotivo = motivo;
        sucursal.EsperaLote = $"época {cabecera.Epoca}, de {cabecera.Desde} a {cabecera.Hasta}, protocolo {cabecera.Protocolo}, estructura {cabecera.Estructura}";
        sucursal.EsperaHuella = Convert.ToHexStringLower(SHA256.HashData(cuerpo));
        await central.SaveChangesAsync(ct);
        registro.LogWarning("La sucursal {Sucursal} espera a que se actualice el central (lote {Desde}–{Hasta}): {Motivo}",
            cabecera.Sucursal, cabecera.Desde, cabecera.Hasta, motivo);
        return new RecepcionDelLote(202, new RespuestaDelLote(ResultadoDelLote.Cuarentena, await HastaActualAsync(cabecera, ct),
            motivo + " No se aplicó nada: se vuelve a mandar cuando el central se actualice."));
    }

    /// <summary>Ya le aceptó un lote: si esperaba a que se actualizara el central, ya no.</summary>
    private static void YaNoEspera(SucursalEnlazada sucursal)
    {
        sucursal.EsperaDesdeUtc = null;
        sucursal.EsperaMotivo = null;
        sucursal.EsperaLote = null;
        sucursal.EsperaHuella = null;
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

    /// <summary>
    /// Un aviso para el dueño, en central.db y en el registro. Con <paramref name="motivo"/> (algo que dura), uno solo por sucursal y motivo
    /// mientras siga: si ya hay uno sin resolver, se le pone la fecha nueva y se le suma a su cuenta.
    /// </summary>
    private void Avisar(CentralDbContext central, Guid? sucursal, string? motivo, string texto)
    {
        var ahora = reloj.GetUtcNow().UtcDateTime;
        var vigente = motivo is null ? null
            : central.Avisos.Local.FirstOrDefault(a => a.SucursalId == sucursal && a.Motivo == motivo && a.ResueltoUtc == null)
              ?? central.Avisos.FirstOrDefault(a => a.SucursalId == sucursal && a.Motivo == motivo && a.ResueltoUtc == null);
        if (vigente is not null)
        {
            vigente.Veces++;
            vigente.UltimaUtc = ahora;
            vigente.Texto = texto;
            return;
        }
        central.Avisos.Add(new AvisoDelCentral { SucursalId = sucursal, FechaUtc = ahora, UltimaUtc = ahora, Texto = texto, Motivo = motivo });
        registro.LogWarning("Aviso para el dueño: {Aviso}", texto);
    }

    /// <summary>Lo que avisaba ya no pasa: el aviso queda resuelto, y si vuelve a pasar es otro.</summary>
    private async Task ResolverAsync(CentralDbContext central, Guid? sucursal, string motivo, CancellationToken ct)
    {
        foreach (var aviso in await central.Avisos.Where(a => a.SucursalId == sucursal && a.Motivo == motivo && a.ResueltoUtc == null).ToListAsync(ct))
            aviso.ResueltoUtc = reloj.GetUtcNow().UtcDateTime;
    }

    /// <summary>Las réplicas apartadas no se borran solas: con poco disco, se avisa (uno mientras dure) cada vez que se aparta otra.</summary>
    private async Task AvisarDelDiscoAsync(CentralDbContext central, CancellationToken ct)
    {
        var libre = _opciones.EspacioLibre?.Invoke() ?? new DriveInfo(Path.GetFullPath(carpeta)).AvailableFreeSpace;
        if (libre < EspacioSinAviso)
            Avisar(central, null, MotivosDeAviso.PocoDisco,
                $"Quedan {libre / 1024 / 1024} MB libres en el disco del central. Las réplicas apartadas no se borran solas.");
        else
            await ResolverAsync(central, null, MotivosDeAviso.PocoDisco, ct);
    }

    /// <summary>Un lote que no se lee: el motivo fijo a la tienda, y lo que dijo el lector (que puede traer pedazos del lote) al registro.</summary>
    private RecepcionDelLote Ilegible(Guid sucursal, LoteIlegible ex)
    {
        registro.LogWarning("Un lote de {Sucursal} no se pudo leer: {Motivo} {Detalle}", sucursal, ex.Message, ex.InnerException?.Message);
        return Rechazado(400, ex.Message);
    }

    /// <summary>Rechazado: siempre con <c>hasta</c> en 0 (no dice nada de dónde va el central).</summary>
    private static RecepcionDelLote Rechazado(int http, string motivo, string? codigo = null) =>
        new(http, new RespuestaDelLote(ResultadoDelLote.Rechazado, 0, motivo, codigo));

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

    /// <summary>Se llama justo después de confirmar el lote en la réplica (las pruebas cortan la petición ahí).</summary>
    public Action? AlConfirmar { get; init; }
}
