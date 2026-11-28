using PapeleriaPos.Impresiones.Medicion;

namespace PapeleriaPos.Impresiones.Pruebas;

/// <summary>
/// La calibración escrita a mano (el dueño, 2026-11-28: «solo a mano», para no esperar a que el POS junte sus datos; por ejemplo, con la que
/// midió Control Print): se guarda como «Aplicar» (la 1 en los costos de la sucursal, las demás en lo suyo), dentro de lo que permite la
/// calibración confiable, y las impresiones nuevas salen con ella.
/// </summary>
public sealed class CalibracionAManoTests : IAsyncLifetime
{
    private BaseDelModulo _base = null!;

    public async Task InitializeAsync() => _base = await BaseDelModulo.CrearAsync();

    public async Task DisposeAsync() => await _base.DisposeAsync();

    [Fact]
    public async Task La_de_Control_Print_se_escribe_a_mano_en_la_1_y_otra_en_la_2()
    {
        await using var db = _base.Contexto();
        var impresoras = _base.Impresora(db);
        var wf1 = (await impresoras.PrimeraAsync(PosDePrueba.Sucursal, crear: true))!;
        var wf2 = await impresoras.AgregarAsync(PosDePrueba.Sucursal, "WF-6590 2", PerfilImpresora.WF6590, null);

        // Lo que midió Control Print (sus proporciones sin su tope de 2.5) y su caja de mantenimiento.
        var dto = await impresoras.PonerCalibracionAsync(wf1, 0.529, 3.995, 3.108, 1.684, 35_878);

        var sucursal = await _base.Registro(db).CostosAsync(PosDePrueba.Sucursal);
        Assert.Equal((0.529, 3.995, 3.108, 1.684, true), (sucursal.Calibration.K, sucursal.Calibration.C, sucursal.Calibration.M, sucursal.Calibration.Y,
            sucursal.Calibration.Enabled));
        Assert.Equal(35_878, sucursal.Maintenance.PagesPerBox);
        Assert.Equal([0.529, 3.995, 3.108, 1.684], new[] { "Negro", "Cian", "Magenta", "Amarillo" }.Select(n => dto.Canales.Single(c => c.Canal == n).Actual));
        Assert.NotNull(dto.AplicadaLocal);
        // La 2, sin calibración propia, usa la de la sucursal (su punto de partida) hasta que se le escribe la suya, que se queda en ella.
        Assert.Equal(0.529, (await impresoras.CostosAsync(wf2)).Calibration.K, 3);
        await impresoras.PonerCalibracionAsync(wf2, 0.6, 2, 2, 1.5, null);
        Assert.Equal((0.6, 2.0), ((await impresoras.CostosAsync(wf2)).Calibration.K, (await impresoras.CostosAsync(wf2)).Calibration.C));
        Assert.Equal(0.529, (await impresoras.CostosAsync(wf1)).Calibration.K);
    }

    [Fact]
    public async Task Fuera_de_lo_que_se_permite_lo_dice_y_no_cambia_nada()
    {
        await using var db = _base.Contexto();
        var impresoras = _base.Impresora(db);
        var wf1 = (await impresoras.PrimeraAsync(PosDePrueba.Sucursal, crear: true))!;
        var l5590 = await impresoras.AgregarAsync(PosDePrueba.Sucursal, "L5590", PerfilImpresora.L5590, null);

        Assert.Equal("La corrección del cian va de 0.2 a 6 (1 es sin corregir).",
            (await Assert.ThrowsAsync<InvalidOperationException>(() => impresoras.PonerCalibracionAsync(wf1, 1, 7, 1, 1, null))).Message);
        Assert.Equal("La corrección del negro va de 0.2 a 6 (1 es sin corregir).",
            (await Assert.ThrowsAsync<InvalidOperationException>(() => impresoras.PonerCalibracionAsync(wf1, 0.1, 1, 1, 1, null))).Message);
        Assert.Contains("caras por caja de mantenimiento van de",
            (await Assert.ThrowsAsync<InvalidOperationException>(() => impresoras.PonerCalibracionAsync(wf1, 1, 1, 1, 1, 50))).Message);
        // La L5590 sin los precios de sus botellas no se calibra (cobra como una WF-6590).
        Assert.Contains("le faltan los precios de su tinta",
            (await Assert.ThrowsAsync<InvalidOperationException>(() => impresoras.PonerCalibracionAsync(l5590, 1, 1, 1, 1, null))).Message);
        Assert.Equal(1.0, (await _base.Registro(db).CostosAsync(PosDePrueba.Sucursal)).Calibration.C, 3);
    }
}
