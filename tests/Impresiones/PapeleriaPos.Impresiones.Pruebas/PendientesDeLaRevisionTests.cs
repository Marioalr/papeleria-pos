using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Impresiones.Contratos;
using PapeleriaPos.Impresiones.Datos;
using PapeleriaPos.Impresiones.Medicion;

namespace PapeleriaPos.Impresiones.Pruebas;

/// <summary>
/// Lo que dejó para después la revisión de los PR #257 (precio a mano) y #258 (papel del inventario), 2026-11-30
/// (reporte-revision-pr-257-260.md): los errores dicen cuál, nada se guarda si otra caja ya la cobró, P no va en una impresión a medias y se
/// puede volver al papel de la Configuración.
/// </summary>
public sealed class PendientesDeLaRevisionTests : IAsyncLifetime
{
    private BaseDelModulo _base = null!;
    private static readonly Guid Ana = Guid.NewGuid();

    private DateTime Ahora => _base.Pos.Hora.Ahora.UtcDateTime;

    public async Task InitializeAsync() => _base = await BaseDelModulo.CrearAsync();

    public async Task DisposeAsync() => await _base.DisposeAsync();

    private static TrabajoMedidoDto Trabajo(CajaDelPos caja, string documento, DateTime impresoUtc, int paginas = 1) =>
        new(Guid.NewGuid(), caja.Id, null, "PC-PRUEBA", "ControlPrint Lab (WF-6590)", 7, documento, "cajero", impresoUtc, EstadoTrabajo.Impreso,
            new AjustesTrabajoDto("Standard", "Plain", "NorthAmericaLetter", 215.9, 279.4, false, false, 1, 1, true),
            Enumerable.Range(0, paginas).Select(_ => new CoberturaPaginaDto(0, 0, 0, 0.05, 0.05, 93.5, false)).ToList(),
            true, null, null, impresoUtc.AddSeconds(-20));

    private static PapelDelInventario Opalina() => new(Guid.NewGuid(), "Opalina carta 225 g", 150, 80);

    /// <summary>#257, puntos 7 y 8: en el lote, el error dice cuál (con servicio, a la que no le toca nada, la que queda debajo del costo).</summary>
    [Fact]
    public void En_el_lote_el_error_dice_cual()
    {
        TrabajoImpresion Una(string documento, long precio, long costo = 10, Guid? servicio = null) => new()
        {
            Tipo = TipoTrabajoImpresion.Impresion, Documento = documento, Pc = "", Cola = "", Tamano = "Carta", TipoPapel = "Normal", Calidad = "Normal",
            DetalleJson = "{}", PrecioCentavos = precio, CostoCentavos = costo, ServicioId = servicio,
        };
        var conServicio = Assert.Throws<InvalidOperationException>(() =>
            PrecioDeImpresiones.Revisar([Una("a.pdf", 500), Una("curp.pdf", 500, servicio: Guid.NewGuid())], 2000));
        Assert.Contains("«curp.pdf» tiene un servicio marcado", conServicio.Message);
        // Una sola con servicio: el texto de siempre.
        Assert.Equal(TrabajoImpresion.ConServicio,
            Assert.Throws<InvalidOperationException>(() => PrecioDeImpresiones.Revisar([Una("curp.pdf", 500, servicio: Guid.NewGuid())], 900)).Message);

        // $0.03 entre 3 con pesos 1, 1, 1000: a las chicas no les toca nada.
        var sinNada = Assert.Throws<InvalidOperationException>(() =>
            PrecioDeImpresiones.Revisar([Una("grande.pdf", 100000, costo: 0), Una("chica.pdf", 1, costo: 0), Una("otra.pdf", 1, costo: 0)], 3));
        Assert.Contains("a «chica.pdf» no le toca nada", sinNada.Message);

        var debajo = Assert.Throws<InvalidOperationException>(() =>
            PrecioDeImpresiones.Revisar([Una("barata.pdf", 100, costo: 10), Una("cara.pdf", 100, costo: 150)], 250));
        Assert.Contains("«cara.pdf» queda debajo de lo que cuesta", debajo.Message);
    }

    /// <summary>
    /// #257 punto 6 y #258: si otra caja la cobra entre leerla y guardar, ni el precio ni el papel se guardan, y lo dice. Antes se escribía
    /// igual sobre una ya cobrada.
    /// </summary>
    [Fact]
    public async Task Si_otra_caja_la_cobra_en_medio_no_se_guarda_nada()
    {
        var caja = _base.Pos.NuevaCaja("Caja 1");
        TrabajoImpresion registrado;
        await using (var db = _base.Contexto())
            registrado = await _base.Registro(db).RegistrarAsync(Trabajo(caja, "Carrera.pdf", Ahora, paginas: 4));

        await using var aqui = _base.Contexto();
        var precio = new PrecioDeImpresiones(aqui, _base.Pos);
        var leidos = await precio.LeerAsync(PosDePrueba.Sucursal, [registrado.Id]);
        // La otra caja la cobra.
        await using (var otra = _base.Contexto())
        {
            (await otra.Set<TrabajoImpresion>().FindAsync(registrado.Id))!.Cobrar(Guid.NewGuid(), Ahora);
            await otra.SaveChangesAsync();
        }
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => precio.CambiarAsync(leidos, registrado.PrecioCentavos + 500, Ana, null));
        Assert.Contains("«Carrera.pdf» ya no está por cobrar", ex.Message);
        await using (var despues = _base.Contexto())
        {
            var guardado = await despues.Set<TrabajoImpresion>().AsNoTracking().SingleAsync(t => t.Id == registrado.Id);
            Assert.Equal((registrado.PrecioCentavos, (long?)null, EstadoCobroImpresion.Cobrada),
                (guardado.PrecioCentavos, guardado.PrecioAntesDelCambioCentavos, guardado.Cobro));
        }
    }

    /// <summary>#258: a medias, P no (la tinta ya se escaló a lo que salió y el papel sería el de todas: quedaba más barato).</summary>
    [Fact]
    public async Task A_medias_no_se_cambia_el_papel()
    {
        var caja = _base.Pos.NuevaCaja("Caja 1");
        await using var db = _base.Contexto();
        var medido = Trabajo(caja, "Atasco.pdf", Ahora, paginas: 6);
        var trabajo = await _base.Registro(db).RegistrarAsync(medido);
        await _base.Impresora(db).AplicarVerificacionAsync([new PageAuditor.JobCount(medido.Id, 6, 2)]);
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => _base.Registro(db).CambiarPapelAsync(trabajo.Id, Opalina()));
        Assert.Equal(RegistroImpresiones.SalioAMedias(trabajo), ex.Message);
        Assert.Contains("contó 2 de 6 caras", ex.Message);
        Assert.Null(trabajo.PapelVarianteId);
    }

    /// <summary>#258: se vuelve al papel de la Configuración, con el costo y el precio de antes, y la firma de F2 cambia con el papel.</summary>
    [Fact]
    public async Task Se_vuelve_al_papel_de_la_Configuracion_como_estaba()
    {
        var caja = _base.Pos.NuevaCaja("Caja 1");
        await using (var db = _base.Contexto())
        {
            var registro = _base.Registro(db);
            var costos = await registro.CostosAsync(PosDePrueba.Sucursal);
            foreach (var p in costos.Papers)
                p.PackPrice = p.PackSheets; // $1 la hoja
            await registro.GuardarCostosAsync(PosDePrueba.Sucursal, costos);
        }
        TrabajoImpresion antes;
        await using (var db = _base.Contexto())
            antes = await _base.Registro(db).RegistrarAsync(Trabajo(caja, "Volante.pdf", Ahora, paginas: 3));
        Assert.Equal(300, antes.CostoPapelCentavos);
        long firmaAntes;
        await using (var db = _base.Contexto())
            firmaAntes = (await _base.Registro(db).CuantosPorCobrarAsync(PosDePrueba.Sucursal)).Firma;

        await using (var db = _base.Contexto())
            await _base.Registro(db).CambiarPapelAsync(antes.Id, Opalina());
        await using (var db = _base.Contexto())
            Assert.NotEqual(firmaAntes, (await _base.Registro(db).CuantosPorCobrarAsync(PosDePrueba.Sucursal)).Firma);

        TrabajoImpresion vuelto;
        await using (var db = _base.Contexto())
            vuelto = await _base.Registro(db).VolverAlPapelDeLaConfiguracionAsync(antes.Id);
        Assert.Equal((antes.CostoPapelCentavos, antes.PrecioCentavos), (vuelto.CostoPapelCentavos, vuelto.PrecioCentavos));
        // El costo es la suma de sus partes ya redondeadas: puede diferir un centavo del total que se redondeó al registrarla.
        Assert.Equal(antes.CostoCentavos, vuelto.CostoCentavos, tolerance: 1);
        Assert.Equal(((Guid?)null, (string?)null, (long?)null), (vuelto.PapelVarianteId, vuelto.PapelProducto, vuelto.PapelPrecioHojaCentavos));
        Assert.DoesNotContain("Papel cambiado en F2", vuelto.Nota ?? "");
        await using (var db = _base.Contexto())
            Assert.Equal(firmaAntes, (await _base.Registro(db).CuantosPorCobrarAsync(PosDePrueba.Sucursal)).Firma);
    }
}
