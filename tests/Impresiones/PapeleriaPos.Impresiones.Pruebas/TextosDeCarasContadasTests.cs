using PapeleriaPos.Impresiones.Contratos;
using PapeleriaPos.Impresiones.Datos;
using PapeleriaPos.Impresiones.Medicion;

namespace PapeleriaPos.Impresiones.Pruebas;

/// <summary>
/// Lo que se le dice a quien cobra cuando la impresora contó menos caras (2026-12-09). Una foto lenta en la L5590 puede salir después de que
/// se cerró la cuenta y quedar en «contó 0 de 1»: los textos ya no dan por hecho un atasco y dicen qué hacer si la hoja sí salió. Solo
/// cambian los textos; el conteo y el costo, igual. Nombres y montos inventados.
/// </summary>
public sealed class TextosDeCarasContadasTests : IAsyncLifetime
{
    private BaseDelModulo _base = null!;

    private DateTime Ahora => _base.Pos.Hora.Ahora.UtcDateTime;

    public async Task InitializeAsync() => _base = await BaseDelModulo.CrearAsync();

    public async Task DisposeAsync() => await _base.DisposeAsync();

    private static TrabajoMedidoDto Trabajo(CajaDelPos caja, string documento, DateTime impresoUtc, int paginas) =>
        new(Guid.NewGuid(), caja.Id, null, "PC-PRUEBA", "Cola de prueba", 7, documento, "cajero", impresoUtc, EstadoTrabajo.Impreso,
            new AjustesTrabajoDto("Standard", "Plain", "NorthAmericaLetter", 215.9, 279.4, false, false, 1, 1, true),
            Enumerable.Range(0, paginas).Select(_ => new CoberturaPaginaDto(0, 0, 0, 0.05, 0.05, 93.5, false)).ToList(),
            true, null, null, impresoUtc.AddSeconds(-20));

    [Fact]
    public void Revisar_hojas_dice_que_hacer_si_la_hoja_si_salio()
    {
        Assert.Equal("La impresora contó 0 de 1 caras. Si salió completa, cóbrala como siempre; si no salió nada, márcala como no vendida.",
            TrabajoImpresion.RevisarHojas(0, 1));
        Assert.Equal("La impresora contó 0 de 4 caras. Si salió completa, cóbrala como siempre; si no salió nada, márcala como no vendida.",
            TrabajoImpresion.RevisarHojas(0, 4));
        Assert.Equal("La impresora contó 1 de 3 caras. Si salió completa, cóbrala como siempre; si faltaron caras, cobra lo que salió.",
            TrabajoImpresion.RevisarHojas(1, 3));
        Assert.DoesNotContain("atasco", TrabajoImpresion.RevisarHojas(0, 1));
    }

    [Fact]
    public async Task Con_cero_caras_solo_lo_que_salio_dice_que_hacer_y_el_aviso_no_da_por_hecho_un_atasco()
    {
        var caja = _base.Pos.NuevaCaja("Caja 1");
        var medido = Trabajo(caja, "Foto de prueba.jpg", Ahora, paginas: 1);
        await using var db = _base.Contexto();
        var trabajo = await _base.Registro(db).RegistrarAsync(medido);
        var precio = trabajo.PrecioCentavos;

        await _base.Impresora(db).AplicarVerificacionAsync([new PageAuditor.JobCount(medido.Id, 1, 0)]);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => _base.Registro(db).SoloLoQueSalioAsync(medido.Id));
        Assert.Equal("La impresora no contó ninguna cara. Si salió completa, cóbrala como siempre; si no salió nada, márcala como no vendida.", ex.Message);
        var aviso = Assert.Single(_base.Pos.Avisos);
        Assert.EndsWith(" Puede ser un atasco, una cancelación en el panel o una impresión lenta que la impresora contó tarde: revisa si salió.", aviso.Texto);
        Assert.Contains("contó 0 de 1 caras.", aviso.Texto);
        // Lo de siempre, sin cambios: el precio se queda y el trabajo sigue por cobrar.
        Assert.Equal(0, trabajo.CarasContadas);
        Assert.Equal(precio, trabajo.PrecioCentavos);
        Assert.Equal(EstadoCobroImpresion.PorCobrar, trabajo.Cobro);
    }

    [Fact]
    public async Task En_un_poster_el_aviso_dice_lo_mismo_al_final()
    {
        var caja = _base.Pos.NuevaCaja("Caja 1");
        var medido = Trabajo(caja, "Mosaico de prueba.pdf", Ahora, paginas: 4);
        await using var db = _base.Contexto();
        var trabajo = await _base.Registro(db).RegistrarAsync(medido);
        trabajo.Nota = "Póster 2 × 2";

        await _base.Impresora(db).AplicarVerificacionAsync([new PageAuditor.JobCount(medido.Id, 4, 2)]);

        Assert.EndsWith(" Es un póster: puede que en el driver se quitaran algunos pedazos, o un atasco, una cancelación en el panel o una "
            + "impresión lenta que la impresora contó tarde: revisa si salió.", Assert.Single(_base.Pos.Avisos).Texto);
    }

    /// <summary>
    /// El papel no se cambia con una cuenta corta (`CambiarPapelAsync`), pero el precio sí (revisión del #398, R1): el texto ya no da por
    /// hecho que salió a medias y dice cómo salir si sí salió.
    /// </summary>
    [Fact]
    public void Con_una_cuenta_corta_el_papel_no_se_cambia_y_se_dice_que_hacer()
    {
        TrabajoImpresion Contado(int caras, int contadas)
        {
            var t = new TrabajoImpresion
            {
                Tipo = TipoTrabajoImpresion.Impresion, Documento = "Uno", Pc = "", Cola = "", Tamano = "Carta", TipoPapel = "Normal", Calidad = "Normal",
                DetalleJson = "{}", Caras = caras,
            };
            t.AplicarCarasContadas(contadas);
            return t;
        }

        Assert.Equal("La impresora contó 0 de 1 caras, y con esa cuenta el papel no se cambia. Si salió completa y era otro papel, cámbiale el "
            + "precio (Ctrl+E); si no salió nada, márcala como no vendida.", RegistroImpresiones.SalioAMedias(Contado(1, 0)));
        Assert.Equal("La impresora contó 2 de 6 caras, y con esa cuenta el papel no se cambia. Si salió completa y era otro papel, cámbiale el "
            + "precio (Ctrl+E); si faltaron caras, cobra lo que salió.", RegistroImpresiones.SalioAMedias(Contado(6, 2)));
    }
}
