using System.Text.Json;
using System.Text.Json.Nodes;
using PapeleriaPos.Impresiones.Contratos;
using PapeleriaPos.Impresiones.Datos;
using PapeleriaPos.Impresiones.Medicion;

namespace PapeleriaPos.Impresiones.Pruebas;

/// <summary>
/// Antes de escalar por las caras contadas (2026-12-09): la tinta, los tres costos y las caras a color como se midieron quedan en el detalle,
/// bajo «SinVerificar», para que una cuenta tardía pueda volver a poner el costo. No cambia nada de lo que ya hacía. Datos inventados.
/// </summary>
public sealed class LoDeAntesDeEscalarTests : IAsyncLifetime
{
    private BaseDelModulo _base = null!;

    private DateTime Ahora => _base.Pos.Hora.Ahora.UtcDateTime;

    public async Task InitializeAsync() => _base = await BaseDelModulo.CrearAsync();

    public async Task DisposeAsync() => await _base.DisposeAsync();

    private static TrabajoMedidoDto Trabajo(CajaDelPos caja, string documento, DateTime impresoUtc, int paginas) =>
        new(Guid.NewGuid(), caja.Id, null, "PC-PRUEBA", "Cola de prueba", 7, documento, "cajero", impresoUtc, EstadoTrabajo.Impreso,
            new AjustesTrabajoDto("Standard", "Plain", "NorthAmericaLetter", 215.9, 279.4, true, false, 1, 1, true),
            Enumerable.Range(0, paginas).Select(i => new CoberturaPaginaDto(0.1 * i, 0.02, 0.03, 0.04, 0.05, 90, false)).ToList(),
            true, null, null, impresoUtc.AddSeconds(-20));

    [Fact]
    public async Task Se_guarda_lo_de_antes_sin_tocar_lo_demas_y_se_sigue_leyendo_igual()
    {
        var caja = _base.Pos.NuevaCaja("Caja 1");
        var medido = Trabajo(caja, "Tres fotos.jpg", Ahora, paginas: 3);
        await using var db = _base.Contexto();
        var trabajo = await _base.Registro(db).RegistrarAsync(medido);
        var antes = (trabajo.TintaC, trabajo.TintaM, trabajo.TintaY, trabajo.TintaK, trabajo.CostoTintaCentavos, trabajo.CostoPapelCentavos,
            trabajo.CostoOtrosCentavos, trabajo.CarasColor);
        var detalleAntes = JsonNode.Parse(trabajo.DetalleJson)!.AsObject();
        var margen = RegistroImpresiones.Margen(trabajo.DetalleJson);
        var analisis = JsonSerializer.Serialize(RegistroImpresiones.AnalisisGuardado(trabajo.Tipo, trabajo.DetalleJson, trabajo.Medido, trabajo.Paginas,
            trabajo.Color, trabajo.Duplex, trabajo.Tamano));
        Assert.NotNull(margen);
        Assert.NotEqual("null", analisis);

        await _base.Impresora(db).AplicarVerificacionAsync([new PageAuditor.JobCount(medido.Id, 3, 1)]);

        // Lo de siempre: escalado a 1 de 3.
        Assert.Equal(1, trabajo.CarasContadas);
        Assert.True(trabajo.CostoTintaCentavos < antes.CostoTintaCentavos);
        // Lo de antes, en el detalle.
        var detalle = JsonNode.Parse(trabajo.DetalleJson)!.AsObject();
        var guardado = detalle[TrabajoImpresion.SinVerificar]!.AsObject();
        Assert.Equal(antes, ((double)guardado["TintaC"]!, (double)guardado["TintaM"]!, (double)guardado["TintaY"]!, (double)guardado["TintaK"]!,
            (long)guardado["CostoTintaCentavos"]!, (long)guardado["CostoPapelCentavos"]!, (long)guardado["CostoOtrosCentavos"]!,
            (int)guardado["CarasColor"]!));
        // Lo demás, igual: «Ajustes», «Paginas» y «Margen», y quien los lee.
        Assert.Equal(detalleAntes.Select(p => p.Key).Append(TrabajoImpresion.SinVerificar), detalle.Select(p => p.Key));
        foreach (var (llave, valor) in detalleAntes)
            Assert.True(JsonNode.DeepEquals(valor, detalle[llave]), llave);
        Assert.Equal(margen, RegistroImpresiones.Margen(trabajo.DetalleJson));
        Assert.Equal(analisis, JsonSerializer.Serialize(RegistroImpresiones.AnalisisGuardado(trabajo.Tipo, trabajo.DetalleJson, trabajo.Medido,
            trabajo.Paginas, trabajo.Color, trabajo.Duplex, trabajo.Tamano)));
    }

    [Fact]
    public async Task Completa_no_se_guarda_nada()
    {
        var caja = _base.Pos.NuevaCaja("Caja 1");
        var medido = Trabajo(caja, "Completa.pdf", Ahora, paginas: 2);
        await using var db = _base.Contexto();
        var trabajo = await _base.Registro(db).RegistrarAsync(medido);
        var detalle = trabajo.DetalleJson;

        await _base.Impresora(db).AplicarVerificacionAsync([new PageAuditor.JobCount(medido.Id, 2, 2)]);

        Assert.Equal(detalle, trabajo.DetalleJson);
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("no es JSON")]
    [InlineData("")]
    public void Si_el_detalle_no_es_un_objeto_se_escala_como_siempre_y_no_truena(string detalleJson)
    {
        var trabajo = new TrabajoImpresion
        {
            Tipo = TipoTrabajoImpresion.Impresion, Documento = "Uno", Pc = "", Cola = "", Tamano = "Carta", TipoPapel = "Normal", Calidad = "Normal",
            DetalleJson = detalleJson, Caras = 4, CostoTintaCentavos = 400, CostoPapelCentavos = 80, CostoOtrosCentavos = 40, CostoCentavos = 520,
        };

        trabajo.AplicarCarasContadas(1);

        Assert.Equal(detalleJson, trabajo.DetalleJson);
        Assert.Equal((100, 20, 10, 130), (trabajo.CostoTintaCentavos, trabajo.CostoPapelCentavos, trabajo.CostoOtrosCentavos, trabajo.CostoCentavos));
    }
}
