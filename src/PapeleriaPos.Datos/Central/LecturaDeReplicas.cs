using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace PapeleriaPos.Datos.Central;

/// <summary>
/// Lectura de solo lectura sobre las réplicas de las sucursales para el panel del central (docs/propuestas/central-panel.md,
/// §2 y §7, paso P2): exige un <see cref="PaseDelPanel"/>, limita a <see cref="ConcurrenciaMaxima"/> consultas simultáneas (las
/// demás esperan), corta cada consulta a los <see cref="TopeConsulta"/> y ejecuta todo dentro de una sola transacción de lectura
/// (<see cref="ReportesDeVentas.EnUnMismoMomentoAsync"/>) para que un lote que llegue a media lectura no espere y todos los
/// números de la página salgan del mismo instante.
/// </summary>
public sealed class LecturaDeReplicas
{
    /// <summary>Cuántas consultas del panel pueden correr a la vez; las demás esperan su turno.</summary>
    public const int ConcurrenciaMaxima = 2;

    /// <summary>Tope de tiempo por consulta del panel.</summary>
    public static readonly TimeSpan TopeConsulta = TimeSpan.FromSeconds(15);

    /// <summary>Tamaño de página por omisión para los listados del panel.</summary>
    public const int TamanoPagina = 50;

    private readonly ReplicasDelCentral _replicas;
    private readonly SemaphoreSlim _cupo;
    private readonly TimeSpan _tope;
    private readonly TimeProvider _reloj;

    public LecturaDeReplicas(ReplicasDelCentral replicas, int concurrencia = ConcurrenciaMaxima, TimeSpan? tope = null, TimeProvider? reloj = null)
    {
        ArgumentNullException.ThrowIfNull(replicas);
        if (concurrencia <= 0)
            throw new ArgumentOutOfRangeException(nameof(concurrencia), "La concurrencia debe ser mayor que cero.");
        if (tope is { } t && t <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(tope), "El tope de tiempo debe ser mayor que cero.");

        _replicas = replicas;
        _cupo = new SemaphoreSlim(concurrencia, concurrencia);
        _tope = tope ?? TopeConsulta;
        _reloj = reloj ?? TimeProvider.System;
    }

    /// <summary>
    /// Ejecuta una consulta de solo lectura sobre la réplica de la sucursal del <paramref name="pase"/> dentro de una sola lectura
    /// consistente. Devuelve <c>null</c> si la réplica aún no existe; lanza <see cref="ReplicaDanada"/> si no se puede leer y
    /// <see cref="TimeoutException"/> si se agota el tope de tiempo.
    /// </summary>
    public async Task<T?> LeerAsync<T>(PaseDelPanel pase, Func<PosDbContext, CancellationToken, Task<T>> consulta, CancellationToken ct = default)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(pase);
        ArgumentNullException.ThrowIfNull(consulta);

        return await ConCupoAsync(pase.SucursalId, async (conexion, topeCt) =>
        {
            var opciones = new DbContextOptionsBuilder<PosDbContext>().UseSqlite(conexion).Options;
            await using var db = new PosDbContext(opciones) { Reloj = _reloj };
            db.Database.SetCommandTimeout(Math.Max(1, (int)Math.Ceiling(_tope.TotalSeconds)));
            return await ReportesDeVentas.EnUnMismoMomentoAsync(db, () => consulta(db, topeCt), topeCt);
        }, ct);
    }

    /// <summary>
    /// Ejecuta una lectura directa con <see cref="SqliteConnection"/> de solo lectura sobre la réplica de la sucursal del
    /// <paramref name="pase"/>. Devuelve <c>default</c> si la réplica aún no existe.
    /// </summary>
    public async Task<(bool Existe, T? Valor)> LeerConexionAsync<T>(
        PaseDelPanel pase,
        Func<SqliteConnection, CancellationToken, Task<T>> consulta,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(pase);
        ArgumentNullException.ThrowIfNull(consulta);

        await _cupo.WaitAsync(ct);
        try
        {
            await using var conexion = await _replicas.AbrirSoloLecturaAsync(pase.SucursalId, ct);
            if (conexion is null)
                return (false, default);

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(_tope);
            try
            {
                var valor = await consulta(conexion, cts.Token);
                return (true, valor);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested && cts.IsCancellationRequested)
            {
                throw new TimeoutException($"La consulta de la sucursal {pase.SucursalId} superó el tope de {_tope.TotalSeconds:0.##} s.");
            }
        }
        finally
        {
            _cupo.Release();
        }
    }

    private async Task<T?> ConCupoAsync<T>(Guid sucursalId, Func<SqliteConnection, CancellationToken, Task<T>> ejecutar, CancellationToken ct)
        where T : class
    {
        await _cupo.WaitAsync(ct);
        try
        {
            await using var conexion = await _replicas.AbrirSoloLecturaAsync(sucursalId, ct);
            if (conexion is null)
                return null;

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(_tope);
            try
            {
                return await ejecutar(conexion, cts.Token);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested && cts.IsCancellationRequested)
            {
                throw new TimeoutException($"La consulta de la sucursal {sucursalId} superó el tope de {_tope.TotalSeconds:0.##} s.");
            }
        }
        finally
        {
            _cupo.Release();
        }
    }
}
