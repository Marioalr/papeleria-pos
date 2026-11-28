using PapeleriaPos.Impresiones.Contratos;
using PapeleriaPos.Impresiones.Datos;

namespace PapeleriaPos.Impresiones.Pruebas;

/// <summary>
/// El hueco del cobro doble (el dueño, 2026-11-28: «sí, ahora»): dos cobros (dos cajas, o una caja y el celular) cargan la misma impresión
/// antes del candado del cobro; el segundo ya no la cobra, porque dentro de la transacción se marca cobrada solo si sigue por cobrar.
/// </summary>
public sealed class CobroDobleTests : IAsyncLifetime
{
    private BaseDelModulo _base = null!;

    public async Task InitializeAsync() => _base = await BaseDelModulo.CrearAsync();

    public async Task DisposeAsync() => await _base.DisposeAsync();

    [Fact]
    public async Task Dos_cobros_que_la_cargaron_a_la_vez_solo_uno_la_cobra()
    {
        var caja = _base.Pos.NuevaCaja("Caja 1");
        TrabajoImpresion trabajo;
        await using (var db = _base.Contexto())
            trabajo = await _base.Registro(db).RegistrarAsync(new TrabajoMedidoDto(Guid.NewGuid(), caja.Id, null, "CAJA1", "WF-6590", 7, "Tesis.pdf", "cajero",
                _base.Pos.Hora.Ahora.UtcDateTime, EstadoTrabajo.Impreso,
                new AjustesTrabajoDto("Standard", "Plain", "NorthAmericaLetter", 215.9, 279.4, false, false, 1, 1, true),
                [new CoberturaPaginaDto(0, 0, 0, 0.05, 0.05, 93.5, false)], true, null, null, _base.Pos.Hora.Ahora.UtcDateTime.AddSeconds(-20)));

        // Los dos la cargan (antes del candado): sigue por cobrar para los dos.
        await using var primero = _base.Contexto();
        await using var segundo = _base.Contexto();
        var delPrimero = await _base.EnLaVenta(primero).ParaCobrarAsync(PosDePrueba.Sucursal, [trabajo.Id]);
        var delSegundo = await _base.EnLaVenta(segundo).ParaCobrarAsync(PosDePrueba.Sucursal, [trabajo.Id]);

        await _base.EnLaVenta(primero).CobrarAsync(delPrimero, Guid.NewGuid(), _base.Pos.Hora.Ahora.UtcDateTime);
        await primero.SaveChangesAsync();

        var ex = await Assert.ThrowsAsync<ImpresionesYaNoPorCobrar>(() => _base.EnLaVenta(segundo).CobrarAsync(delSegundo, Guid.NewGuid(), _base.Pos.Hora.Ahora.UtcDateTime));
        Assert.Equal([trabajo.Id], ex.Ids);
        Assert.Equal("«Tesis.pdf» ya no está por cobrar: quítala del ticket.", ex.Message);
    }
}
