using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Datos;
using PapeleriaPos.Datos.Central;
using PapeleriaPos.Nucleo.Central;
using PapeleriaPos.Pruebas.Servicio;

namespace PapeleriaPos.Pruebas.Datos;

/// <summary>
/// Un central en una carpeta temporal para las pruebas del paso 4: su central.db, sus réplicas y su receptor, con un registro en memoria.
/// Las réplicas nuevas salen de una plantilla ya migrada por el central (<see cref="ReplicasDelCentral.MigrarAsync"/>, una vez por
/// corrida): migrar cada una son más de 180 migraciones.
/// </summary>
internal sealed class CentralDePrueba : IAsyncDisposable
{
    private static readonly Lazy<Task<string>> Plantilla = new(async () =>
    {
        var armando = Path.Combine(Path.GetTempPath(), $"pos-replica-{Guid.NewGuid():N}-armando.db");
        var ruta = Path.Combine(Path.GetTempPath(), $"pos-replica-{Guid.NewGuid():N}.db");
        await ReplicasDelCentral.MigrarAsync(armando, CancellationToken.None);
        await using (var conexion = new SqliteConnection(ReplicasDelCentral.Cadena(armando)))
        {
            await conexion.OpenAsync();
            await using var vacuum = conexion.CreateCommand();
            vacuum.CommandText = $"VACUUM INTO '{ruta.Replace("'", "''")}'";
            await vacuum.ExecuteNonQueryAsync();
        }
        ArchivosDePrueba.BorrarBase(armando);
        AppDomain.CurrentDomain.ProcessExit += (_, _) => ArchivosDePrueba.BorrarArchivo(ruta);
        return ruta;
    });

    /// <summary>Lo que hace el central con una réplica nueva, pero copiando la plantilla.</summary>
    public static async Task CopiarPlantillaAsync(string ruta, CancellationToken ct)
    {
        File.Copy(await Plantilla.Value, ruta);
        await using var conexion = new SqliteConnection(ReplicasDelCentral.Cadena(ruta));
        await conexion.OpenAsync(ct);
        await using var wal = conexion.CreateCommand();
        wal.CommandText = "PRAGMA journal_mode=WAL;";
        await wal.ExecuteNonQueryAsync(ct);
    }

    public static readonly string Estructura = new PosDbContext(BaseDeDatos.Opciones("Data Source=:memory:")).Database.GetMigrations().Last();

    public string Carpeta { get; } = Path.Combine(Path.GetTempPath(), $"pos-central-{Guid.NewGuid():N}");
    public RegistroEnMemoria Registro { get; } = new();
    public RelojDePrueba Reloj { get; } = RelojDePrueba.AlMediodia();
    public ReplicasDelCentral Replicas { get; private set; } = null!;
    public ReceptorDeLotes Receptor { get; private set; } = null!;

    public static async Task<CentralDePrueba> CrearAsync(OpcionesDelReceptor? opciones = null,
        Func<string, CancellationToken, Task>? migrarNueva = null)
    {
        var central = new CentralDePrueba();
        Directory.CreateDirectory(central.Carpeta);
        await CentralDbContext.PrepararAsync(central.Carpeta);
        central.Replicas = new ReplicasDelCentral(central.Carpeta, central.Reloj, migrarNueva ?? CopiarPlantillaAsync);
        central.Receptor = central.ReceptorCon(opciones);
        return central;
    }

    /// <summary>Otro receptor sobre las mismas réplicas (el central después de actualizarse, o con otra falla).</summary>
    public ReceptorDeLotes ReceptorCon(OpcionesDelReceptor? opciones) => new(Carpeta, Replicas, Reloj,
        Microsoft.Extensions.Logging.LoggerFactoryExtensions.CreateLogger<ReceptorDeLotes>(new Microsoft.Extensions.Logging.LoggerFactory([Registro])),
        opciones);

    /// <summary>El cuadre de este central, sobre las mismas réplicas y con el candado de su receptor.</summary>
    public CuadreDelCentral Cuadre(OpcionesDelCuadre? opciones = null) => new(Carpeta, Replicas, Receptor, Reloj,
        Microsoft.Extensions.Logging.LoggerFactoryExtensions.CreateLogger<CuadreDelCentral>(new Microsoft.Extensions.Logging.LoggerFactory([Registro])),
        opciones);

    /// <summary>Una sucursal enlazada (sin pasar por el código: aquí no importa su llave).</summary>
    public async Task<Guid> SucursalAsync()
    {
        var sucursal = Guid.NewGuid();
        await using var db = new CentralDbContext(CentralDbContext.Opciones(Carpeta));
        db.Sucursales.Add(new SucursalEnlazada { Id = sucursal, Nombre = "Matriz", HuellaDeLlave = sucursal.ToString("N"), EnlazadaUtc = Reloj.AhoraUtc });
        await db.SaveChangesAsync();
        return sucursal;
    }

    /// <summary>Enlaza una sucursal que ya tiene su Id: la de la base de una tienda.</summary>
    public async Task EnlazarAsync(Guid sucursal)
    {
        await using var db = Base();
        db.Sucursales.Add(new SucursalEnlazada { Id = sucursal, Nombre = "Matriz", HuellaDeLlave = sucursal.ToString("N"), EnlazadaUtc = Reloj.AhoraUtc });
        await db.SaveChangesAsync();
    }

    public Task<RecepcionDelLote> RecibirAsync(Guid sucursal, LoteDeSubida lote) => Receptor.RecibirAsync(sucursal, ContratoDeSubida.Comprimir(lote));

    /// <summary>
    /// Lo que hace el trabajador de la subida, sin la red: cada lote de la tienda al receptor, y lo que confirma se borra de su
    /// bandeja. Devuelve cuántos lotes subió.
    /// </summary>
    public async Task<int> SubirLoMarcadoAsync(PosDbContext db)
    {
        var sucursal = await IdentidadDeLaInstalacion.SucursalRequeridaAsync(db);
        var lotes = 0;
        while (await LotesDeLaTienda.ArmarAsync(db) is { } lote)
        {
            var recepcion = await RecibirAsync(sucursal, lote);
            var respuesta = Assert.IsType<RespuestaDelLote>(recepcion.Respuesta);
            Assert.True(respuesta.Resultado == ResultadoDelLote.Aceptado, respuesta.Motivo);
            await LotesDeLaTienda.AlConfirmarAsync(db, lote.Epoca, respuesta.Hasta);
            lotes++;
        }
        return lotes;
    }

    /// <summary>Un valor de la réplica de una sucursal.</summary>
    public async Task<object?> LeerAsync(Guid sucursal, string sql, string? ruta = null)
    {
        await using var conexion = new SqliteConnection(ReplicasDelCentral.Cadena(ruta ?? Replicas.RutaDe(sucursal)));
        await conexion.OpenAsync();
        await using var comando = conexion.CreateCommand();
        comando.CommandText = sql;
        return await comando.ExecuteScalarAsync();
    }

    public async Task<long> HastaAsync(Guid sucursal) => (long)(await LeerAsync(sucursal, "SELECT \"Hasta\" FROM \"__Recibido\""))!;

    public CentralDbContext Base() => new(CentralDbContext.Opciones(Carpeta));

    public ValueTask DisposeAsync()
    {
        ArchivosDePrueba.BorrarCarpeta(Carpeta);
        return ValueTask.CompletedTask;
    }
}
