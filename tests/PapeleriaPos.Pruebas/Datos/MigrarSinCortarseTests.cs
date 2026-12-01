using System.Data.Common;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using PapeleriaPos.Datos;

namespace PapeleriaPos.Pruebas.Datos;

/// <summary>
/// Detener el servicio no corta una migración ya empezada (<see cref="BaseDeDatos.PrepararAsync"/>). En el CI del instalador (2026-11-30,
/// PR #269) el paso revisar reiniciaba el servicio recién instalado mientras migraba la base nueva: <c>RecibirConFactura</c> corre fuera de
/// una transacción, se quedó a la mitad (con la columna «Agregado» ya puesta y sin anotarse) y cada arranque después fallaba con
/// «duplicate column name: Agregado».
/// </summary>
public sealed class MigrarSinCortarseTests
{
    /// <summary>Pide detenerse justo después de que <c>RecibirConFactura</c> agrega su columna, como el reinicio del instalador.</summary>
    private sealed class DetenerAMitad(CancellationTokenSource detener) : DbCommandInterceptor
    {
        public bool Pidio { get; private set; }

        private void Revisar(DbCommand comando)
        {
            if (!Pidio && comando.CommandText.Contains("ADD \"Agregado\"", StringComparison.Ordinal))
            {
                Pidio = true;
                detener.Cancel();
            }
        }

        public override DbDataReader ReaderExecuted(DbCommand command, CommandExecutedEventData eventData, DbDataReader result)
        {
            Revisar(command);
            return result;
        }

        public override ValueTask<DbDataReader> ReaderExecutedAsync(DbCommand command, CommandExecutedEventData eventData, DbDataReader result, CancellationToken cancellationToken = default)
        {
            Revisar(command);
            return ValueTask.FromResult(result);
        }

        public override int NonQueryExecuted(DbCommand command, CommandExecutedEventData eventData, int result)
        {
            Revisar(command);
            return result;
        }

        public override ValueTask<int> NonQueryExecutedAsync(DbCommand command, CommandExecutedEventData eventData, int result, CancellationToken cancellationToken = default)
        {
            Revisar(command);
            return ValueTask.FromResult(result);
        }
    }

    [Fact]
    public async Task Detenerse_a_media_migracion_la_deja_terminar_y_la_base_vuelve_a_arrancar()
    {
        using var conexion = new SqliteConnection("Data Source=:memory:");
        conexion.Open();
        using var detener = new CancellationTokenSource();
        var interceptor = new DetenerAMitad(detener);
        await using (var db = new PosDbContext(new DbContextOptionsBuilder<PosDbContext>().UseSqlite(conexion).AddInterceptors(interceptor).Options))
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => BaseDeDatos.PrepararAsync(db, detener.Token));
            Assert.True(interceptor.Pidio, "La prueba no llegó a pedir detenerse a mitad de RecibirConFactura: cambió su SQL.");
            Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        }

        // El siguiente arranque, con la misma base: antes fallaba con «duplicate column name: Agregado».
        await using var otraVez = new PosDbContext(new DbContextOptionsBuilder<PosDbContext>().UseSqlite(conexion).Options);
        await BaseDeDatos.PrepararAsync(otraVez);
        Assert.Empty(await otraVez.Database.GetPendingMigrationsAsync());
    }

    /// <summary>
    /// Con la bandeja del central encendida, detenerse a media migración no deja la base sin sus disparadores (revisión del #285): se
    /// quitan antes de migrar y, si el stop cortaba entre migrar y reponerlos, lo que se cambiara después ya no subía al central.
    /// </summary>
    [Fact]
    public async Task Detenerse_a_media_migracion_con_la_bandeja_encendida_la_deja_con_sus_disparadores()
    {
        using var conexion = new SqliteConnection("Data Source=:memory:");
        conexion.Open();
        using var detener = new CancellationTokenSource();
        var interceptor = new DetenerAMitad(detener);
        await using var db = new PosDbContext(new DbContextOptionsBuilder<PosDbContext>().UseSqlite(conexion).AddInterceptors(interceptor).Options);
        // La base de antes de RecibirConFactura, con la bandeja encendida (uno de sus disparadores, que nombra una columna).
        var migraciones = db.Database.GetMigrations().ToList();
        var antes = migraciones[migraciones.FindIndex(m => m.EndsWith("_RecibirConFactura", StringComparison.Ordinal)) - 1];
        await db.GetService<IMigrator>().MigrateAsync(antes);
        await db.Database.ExecuteSqlRawAsync(
            "CREATE TRIGGER \"PorSubir_Marcas_cambio\" AFTER UPDATE OF \"Nombre\" ON \"Marcas\" BEGIN SELECT NEW.\"Nombre\"; END");

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => BaseDeDatos.PrepararAsync(db, detener.Token));

        Assert.True(interceptor.Pidio, "La prueba no llegó a pedir detenerse a mitad de RecibirConFactura: cambió su SQL.");
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        Assert.Equal(BandejaDelCentral.Disparadores(db.Model), await BandejaDelCentral.EnLaBaseAsync(db));
    }

    [Fact]
    public async Task Si_ya_se_pidio_detenerse_no_empieza_a_migrar()
    {
        using var conexion = new SqliteConnection("Data Source=:memory:");
        conexion.Open();
        await using var db = new PosDbContext(new DbContextOptionsBuilder<PosDbContext>().UseSqlite(conexion).Options);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => BaseDeDatos.PrepararAsync(db, new CancellationToken(canceled: true)));

        Assert.Empty(await db.Database.GetAppliedMigrationsAsync());
    }
}
