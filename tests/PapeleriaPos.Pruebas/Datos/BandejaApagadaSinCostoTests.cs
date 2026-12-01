using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using PapeleriaPos.Datos;

namespace PapeleriaPos.Pruebas.Datos;

/// <summary>
/// La bandeja del central apagada (como viene) y sin disparadores no cuesta al arrancar: <see cref="BandejaDelCentral.AplicarAsync"/> va en
/// cada arranque del servicio y antes de cada migración, y con ella (#269) el paso de las pruebas en Windows pasó de 55-65 a 95-105 minutos.
/// </summary>
public sealed class BandejaApagadaSinCostoTests : IAsyncLifetime
{
    private BaseEnMemoria _base = null!;

    public async Task InitializeAsync() => _base = await BaseEnMemoria.CrearAsync();

    public async Task DisposeAsync() => await _base.DisposeAsync();

    private sealed class Transacciones : DbTransactionInterceptor
    {
        public int Abiertas { get; private set; }

        public override DbTransaction TransactionStarted(DbConnection connection, TransactionEndEventData eventData, DbTransaction result)
        {
            Abiertas++;
            return result;
        }

        public override ValueTask<DbTransaction> TransactionStartedAsync(DbConnection connection, TransactionEndEventData eventData, DbTransaction result,
            CancellationToken cancellationToken = default)
        {
            Abiertas++;
            return ValueTask.FromResult(result);
        }
    }

    [Fact]
    public async Task Apagada_y_sin_disparadores_solo_lee_sin_abrir_transaccion()
    {
        var transacciones = new Transacciones();
        await using var db = _base.Contexto(transacciones);

        Assert.Equal((0, 0), await BandejaDelCentral.AplicarAsync(db, encendida: false));

        Assert.Equal(0, transacciones.Abiertas);
    }

    [Fact]
    public async Task Apagada_con_disparadores_los_quita_como_antes()
    {
        await using (var db = _base.Contexto())
            await BandejaDelCentral.AplicarAsync(db, encendida: true);
        var transacciones = new Transacciones();
        await using var apagar = _base.Contexto(transacciones);

        var (puestos, quitados) = await BandejaDelCentral.AplicarAsync(apagar, encendida: false);

        Assert.Equal(0, puestos);
        Assert.Equal(BandejaDelCentral.Disparadores(apagar.Model).Count, quitados);
        Assert.Empty(await BandejaDelCentral.EnLaBaseAsync(apagar));
        Assert.Equal(1, transacciones.Abiertas);
    }
}
