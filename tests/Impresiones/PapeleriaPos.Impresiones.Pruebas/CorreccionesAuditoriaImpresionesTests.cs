using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Impresiones.Contratos;
using PapeleriaPos.Impresiones.Datos;
using PapeleriaPos.Impresiones.Medicion;
using PapeleriaPos.Nucleo;

namespace PapeleriaPos.Impresiones.Pruebas;

/// <summary>
/// Pruebas de las correcciones de impresión de auditoría 2 (A8-04, A8-05 y A8-06):
/// <list type="bullet">
/// <item>A8-04: ventana deslizante de calibración, reinicio que conserva factores, separación por cartucho y limpiezas;</item>
/// <item>A8-05: papel ligado al inventario sigue automáticamente el costo vigente del inventario;</item>
/// <item>A8-06: «solo lo que salió» usa los costos de la impresora y papel elegido, poda de lecturas viejas y retiro de textos del piloto.</item>
/// </list>
/// </summary>
public sealed class CorreccionesAuditoriaImpresionesTests : IAsyncLifetime
{
    private BaseDelModulo _base = null!;

    private DateTime Ahora => _base.Pos.Hora.Ahora.UtcDateTime;

    public async Task InitializeAsync() => _base = await BaseDelModulo.CrearAsync();

    public async Task DisposeAsync() => await _base.DisposeAsync();

    private const double KPunto = 467.5;
    private const double CPunto = 327.25;

    private static PrinterStatus Lectura(DateTime utc, int k, int c, long life, long mono, long color, int? maint = 80) => new()
    {
        TakenUtc = utc,
        InkK = k,
        InkC = c,
        InkM = 80,
        InkY = 80,
        Maintenance = maint,
        LifeCount = life,
        MonoCount = mono,
        ColorCount = color,
    };

    private static TrabajoMedidoDto TrabajoDe(CajaDelPos caja, string doc, DateTime utc, int? impresora = null, int paginas = 10,
        double inkK = KPunto, double inkC = 0, bool aColor = false) =>
        new(Guid.NewGuid(), caja.Id, null, "CAJA1", impresora is { } n ? $"Cola {n}" : "WF-6590", 7, doc, "cajero", utc, EstadoTrabajo.Impreso,
            new AjustesTrabajoDto("Standard", "Plain", "NorthAmericaLetter", 215.9, 279.4, false, aColor, 1, 1, true),
            Enumerable.Range(0, paginas).Select(_ => new CoberturaPaginaDto(inkC, 0, 0, inkK, 0.05, 93.5, aColor)).ToList(),
            true, null, null, utc.AddSeconds(-20), Impresora: impresora);

    // ── A8-04 ────────────────────────────────────────────────────────────────

    [Fact]
    public void Calibrator_separa_limpiezas_y_reinicia_por_cartucho_sin_contaminar_otros_canales()
    {
        var t0 = new DateTime(2026, 10, 1, 10, 0, 0, DateTimeKind.Utc);
        var cfg = new CostSettings();
        // Tramo 1: B/N y color normales. Cian baja 4 pts (2 estimados -> ratio 2.0), Negro baja 5 pts (5 estimados).
        // Tramo 2: limpieza en seco (0 caras impresas), Negro baja 8 pts y Cian baja 6 pts -> deben quedar en CleaningPoints.
        // Tramo 3: trabajo en B/N puro donde Cian igual bajó 3 pts (0 caras color) -> limpieza de color a CleaningPoints.
        // Tramo 4: se cambia solo el cartucho Negro (10 -> 100), Cian sigue intacto.
        // Tramo 5 (post-cambio Negro): Negro baja 20 pts con 10 estimados (factor real 2.0); Cian baja otros 4 pts con 2 estimados (sigue 2.0).
        var lecturas = new List<PrinterStatus>
        {
            Lectura(t0, k: 20, c: 90, life: 1000, mono: 500, color: 500),
            Lectura(t0.AddHours(1), k: 15, c: 86, life: 1007, mono: 505, color: 502),
            Lectura(t0.AddHours(2), k: 7, c: 80, life: 1007, mono: 505, color: 502),
            Lectura(t0.AddHours(3), k: 10, c: 77, life: 1012, mono: 510, color: 502),
            Lectura(t0.AddHours(4), k: 100, c: 77, life: 1012, mono: 510, color: 502),
            Lectura(t0.AddHours(5), k: 80, c: 73, life: 1024, mono: 520, color: 504),
        };
        var jobs = new List<CalibrationJob>();
        for (var i = 0; i < 5; i++)
            jobs.Add(new CalibrationJob(t0.AddMinutes(10 + i), 1, 0, 0, 0, 0, KPunto));
        for (var i = 0; i < 2; i++)
            jobs.Add(new CalibrationJob(t0.AddMinutes(30 + i), 1, 1, CPunto, 0, 0, 0));
        for (var i = 0; i < 5; i++)
            jobs.Add(new CalibrationJob(t0.AddHours(2).AddMinutes(10 + i), 1, 0, 0, 0, 0, KPunto));
        for (var i = 0; i < 10; i++)
            jobs.Add(new CalibrationJob(t0.AddHours(4).AddMinutes(10 + i), 1, 0, 0, 0, 0, KPunto));
        for (var i = 0; i < 2; i++)
            jobs.Add(new CalibrationJob(t0.AddHours(4).AddMinutes(30 + i), 1, 1, CPunto, 0, 0, 0));

        var res = Calibrator.Calibrate(lecturas, jobs, cfg, separateCartridges: true, separateCleanings: true);
        var negro = res.Channels.Single(x => x.Channel == InkChannel.Black);
        var cian = res.Channels.Single(x => x.Channel == InkChannel.Cyan);

        // Negro reinició al cambiar su cartucho: solo conserva el tramo 5 (20 pts observados / 10 estimados).
        Assert.Equal(20, negro.ObservedPoints);
        Assert.Equal(10, negro.EstimatedPoints, 3);
        Assert.Equal(2.0, negro.Ratio!.Value, 3);
        Assert.Equal(0, negro.CleaningPoints);
        Assert.Contains(res.Changes, ch => ch.Supply == "Negro" && ch.From == 10 && ch.To == 100);

        // Cian no cambió de cartucho: conserva tramos 1 y 5 (4 + 4 = 8 pts), mientras sus 6 + 3 = 9 pts de limpiezas fueron separados.
        Assert.Equal(8, cian.ObservedPoints);
        Assert.Equal(4, cian.EstimatedPoints, 3);
        Assert.Equal(9, cian.CleaningPoints);
    }

    [Fact]
    public async Task ServicioImpresora_aplica_ventana_de_60_dias_y_reiniciar_conserva_factores_aplicados()
    {
        var caja = _base.Pos.NuevaCaja("Caja 1");
        await using var db = _base.Contexto();
        var impresoras = _base.Impresora(db);
        var imp = (await impresoras.PrimeraAsync(PosDePrueba.Sucursal, crear: true))!;

        // Lecturas viejas (hace 75 días): fuera de la ventana de 60 días, con un factor absurdo que ya no debe contaminar hoy.
        var hace75 = Ahora.AddDays(-75);
        db.Set<LecturaImpresora>().AddRange(
            new LecturaImpresora { SucursalId = PosDePrueba.Sucursal, ImpresoraId = imp.Id, TomadaUtc = hace75, TintaK = 90, TintaC = 90, TintaM = 90, TintaY = 90, Mantenimiento = 80, Contador = 100, ContadorBN = 100, ContadorColor = 0 },
            new LecturaImpresora { SucursalId = PosDePrueba.Sucursal, ImpresoraId = imp.Id, TomadaUtc = hace75.AddHours(2), TintaK = 30, TintaC = 90, TintaM = 90, TintaY = 90, Mantenimiento = 80, Contador = 105, ContadorBN = 105, ContadorColor = 0 });
        var registro = _base.Registro(db);
        var viejo = await registro.RegistrarAsync(TrabajoDe(caja, "Viejo.pdf", hace75.AddHours(1), imp.Numero, paginas: 5));
        viejo.CarasContadas = 5;
        viejo.TintaK = KPunto * 5;

        // Lecturas recientes (hace 5 días): dentro de la ventana, más una limpieza sin páginas.
        var hace5 = Ahora.AddDays(-5);
        db.Set<LecturaImpresora>().AddRange(
            new LecturaImpresora { SucursalId = PosDePrueba.Sucursal, ImpresoraId = imp.Id, TomadaUtc = hace5, TintaK = 80, TintaC = 80, TintaM = 80, TintaY = 80, Mantenimiento = 80, Contador = 200, ContadorBN = 200, ContadorColor = 0 },
            new LecturaImpresora { SucursalId = PosDePrueba.Sucursal, ImpresoraId = imp.Id, TomadaUtc = hace5.AddMinutes(30), TintaK = 74, TintaC = 80, TintaM = 80, TintaY = 80, Mantenimiento = 80, Contador = 200, ContadorBN = 200, ContadorColor = 0 },
            new LecturaImpresora { SucursalId = PosDePrueba.Sucursal, ImpresoraId = imp.Id, TomadaUtc = hace5.AddHours(2), TintaK = 64, TintaC = 80, TintaM = 80, TintaY = 80, Mantenimiento = 80, Contador = 205, ContadorBN = 205, ContadorColor = 0 });
        var reciente = await registro.RegistrarAsync(TrabajoDe(caja, "Reciente.pdf", hace5.AddHours(1), imp.Numero, paginas: 5));
        reciente.CarasContadas = 5;
        reciente.TintaK = KPunto * 5;
        await db.SaveChangesAsync();

        var calAntes = await impresoras.CalibracionAsync(imp);
        Assert.Equal(60, calAntes.VentanaDias);
        var negroAntes = calAntes.Canales.Single(c => c.Canal == "Negro");
        // Solo contó el tramo reciente (bajó 10 puntos con 5 estimados -> ratio 2.0), no los 60 pts de hace 75 días ni los 6 de limpieza.
        Assert.Equal(10, negroAntes.Observado);
        Assert.Equal(6, negroAntes.Limpieza);
        Assert.Equal(5, calAntes.CarasImpresora);

        // Aplicamos esa corrección (factor > 1) y luego reiniciamos la medición.
        var aplicada = await impresoras.AplicarCalibracionAsync(imp);
        var factorAplicado = aplicada.Canales.Single(c => c.Canal == "Negro").Actual;
        Assert.True(factorAplicado > 1.2);

        _base.Pos.Hora.Ahora = _base.Pos.Hora.Ahora.AddMinutes(10);
        var reiniciada = await impresoras.ReiniciarCalibracionAsync(imp);
        var negroReiniciado = reiniciada.Canales.Single(c => c.Canal == "Negro");
        Assert.NotNull(reiniciada.ReiniciadaLocal);
        Assert.Equal(0, reiniciada.CarasImpresora);
        Assert.Equal(0, negroReiniciado.Observado);
        Assert.Equal(factorAplicado, negroReiniciado.Actual, 3);
    }

    [Fact]
    public void CostosDeImpresora_preserva_ventana_reinicio_y_separacion_de_cartuchos()
    {
        var baseSucursal = new CostSettings
        {
            Calibration = new CalibrationSettings { SinceUtc = new DateTime(2026, 10, 10, 0, 0, 0, DateTimeKind.Utc), WindowDays = 45, SeparateCartridges = true },
        };
        var propios = new CostosDeImpresora
        {
            Calibracion = new CalibracionDeImpresora
            {
                Calibration = new CalibrationSettings { K = 1.4, SinceUtc = new DateTime(2026, 10, 12, 0, 0, 0, DateTimeKind.Utc), WindowDays = 30, SeparateCartridges = true },
            },
        };

        var aplicados = CostosDeImpresora.Aplicar(baseSucursal, propios);
        Assert.Equal(1.4, aplicados.Calibration.K);
        Assert.Equal(new DateTime(2026, 10, 12, 0, 0, 0, DateTimeKind.Utc), aplicados.Calibration.SinceUtc);
        Assert.Equal(30, aplicados.Calibration.WindowDays);
        Assert.True(aplicados.Calibration.SeparateCartridges);
    }

    // ── A8-05 ────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Papel_ligado_sigue_dinamicamente_el_costo_del_inventario()
    {
        await using var db = _base.Contexto();
        var registro = _base.Registro(db);
        var impresoras = _base.Impresora(db);
        var wf = (await impresoras.PrimeraAsync(PosDePrueba.Sucursal, crear: true))!;
        var varianteId = Guid.NewGuid();

        var iniciales = await registro.CostosAsync(PosDePrueba.Sucursal);
        var conPapelLigado = CostosEnLaConfiguracion.De(iniciales);
        var listaPapeles = conPapelesLiga(conPapelLigado.Papeles, varianteId);
        await registro.GuardarCostosAsync(PosDePrueba.Sucursal, CostosEnLaConfiguracion.Aplicar(iniciales, conPapelLigado with { Papeles = listaPapeles }), origen: "Prueba");

        // Primero a $0.45 por hoja en el inventario ($225 por 500 hojas, en lugar de los $100 guardados).
        _base.Pos.CostosPapel[varianteId] = 0.45m;
        var a045 = await registro.CostosAsync(PosDePrueba.Sucursal);
        Assert.Equal(0.45m, a045.Papers[0].PricePerSheet);
        var dto045 = CostosEnLaConfiguracion.De(a045).Papeles[0];
        Assert.True(dto045.SigueInventario);
        Assert.Equal(225.00m, dto045.PrecioPaquete);
        Assert.Equal(0.45m, a045.Clone().Papers[0].PricePerSheet);

        // Cambia el costo del inventario a $0.70 por hoja: CostosAsync (sucursal e impresora) lo refleja sin volver a guardar Costos.
        _base.Pos.CostosPapel[varianteId] = 0.70m;
        var a070 = await registro.CostosAsync(PosDePrueba.Sucursal);
        Assert.Equal(0.70m, a070.Papers[0].PricePerSheet);
        Assert.Equal(0.70m, (await impresoras.CostosAsync(wf)).Papers[0].PricePerSheet);

        // Si se guarda otro ajuste en la Configuración mientras sigue al inventario, no sobreescribe el precio manual ni inventa cambio en bitácora.
        var dtoOtro = CostosEnLaConfiguracion.De(a070) with { MargenUnico = 150m };
        var aplicadoOtro = CostosEnLaConfiguracion.Aplicar(a070, dtoOtro);
        Assert.Equal(100m, aplicadoOtro.Papers[0].PackPrice);
        Assert.Equal(["el margen para todo"], CostosEnLaConfiguracion.Cambios(a070, aplicadoOtro));

        // Si el inventario no tiene costo para esa variante, vuelve al costo manual guardado (100 / 500 = 0.20).
        _base.Pos.CostosPapel.Remove(varianteId);
        var manual = await registro.CostosAsync(PosDePrueba.Sucursal);
        Assert.Equal(0.20m, manual.Papers[0].PricePerSheet);
        Assert.False(CostosEnLaConfiguracion.De(manual).Papeles[0].SigueInventario);

        static IReadOnlyList<PapelCostoDto> conPapelesLiga(IReadOnlyList<PapelCostoDto> originales, Guid id) =>
            originales.Select((p, i) => i == 0
                ? p with { PrecioPaquete = 100m, HojasPaquete = 500, VarianteId = id, Producto = "Hoja ligada", ConLoPropio = true }
                : p).ToList();
    }

    // ── A8-06 ────────────────────────────────────────────────────────────────

    [Fact]
    public async Task SoloLoQueSalio_usa_costos_y_margenes_de_la_impresora_y_margen_del_papel_elegido()
    {
        var caja = _base.Pos.NuevaCaja("Caja 1");
        await using var db = _base.Contexto();
        var impresoras = _base.Impresora(db);
        await impresoras.PrimeraAsync(PosDePrueba.Sucursal, crear: true);
        var l5590 = await impresoras.AgregarAsync(PosDePrueba.Sucursal, "L5590", PerfilImpresora.L5590, "192.0.2.55");
        var registro = _base.Registro(db);

        // Sucursal por tramos (con piso del tramo anterior > $21.50 al llegar a $4.50) y margen de papel 20 %.
        var deSucursal = await registro.CostosAsync(PosDePrueba.Sucursal);
        deSucursal.Scaling = ScalingMode.ByJobCost;
        deSucursal.JobCostTiers = [new() { From = 0m, Margin = 500m }, new() { From = 4m, Margin = 20m }];
        deSucursal.MarginPercent = 20m;
        deSucursal.PaperMarginPercent = 20m;
        deSucursal.MinimumPrice = 0m;
        deSucursal.RoundTo = 0m;
        deSucursal.Papers[0].PackPrice = 100m;
        deSucursal.Papers[0].PackSheets = 100; // $1.00 por hoja
        await registro.GuardarCostosAsync(PosDePrueba.Sucursal, deSucursal, origen: "Prueba");

        // L5590 con botellas económicas y margen único propio (200 %) + papel elegido con su margen (400 %).
        await impresoras.GuardarConsumiblesAsync(l5590, new SolicitudConsumiblesImpresora(Guid.NewGuid(),
            [new("Negro", 100m, 4300), new("Cian", 100m, 7300), new("Magenta", 100m, 7300), new("Amarillo", 100m, 7300)], 150m, 40_000));
        await impresoras.GuardarMargenesAsync(l5590, new SolicitudMargenesImpresora(Guid.NewGuid(),
            CostosEnLaConfiguracion.Margenes(deSucursal) with { Margen = MargenDeImpresiones.Unico, MargenUnico = 200m, MargenPapel = 300m }), deSucursal);

        var t = await registro.RegistrarAsync(TrabajoDe(caja, "ColorL5590.pdf", Ahora, l5590.Numero, paginas: 10));
        // Cambiamos papel con un margen propio de 400 % (costo $1.00, precio $5.00).
        await registro.CambiarPapelAsync(t.Id, new PapelDelInventario(Guid.NewGuid(), "Opalina", 500, 100));
        t.CarasContadas = 4;
        t.CostoTintaCentavos = 50;
        t.CostoPapelCentavos = 400;
        t.CostoOtrosCentavos = 0;
        t.CostoCentavos = 450;
        await db.SaveChangesAsync();

        var costosL5590 = await impresoras.CostosAsync(l5590);
        var esperadoConL5590 = RegistroImpresiones.PrecioSoloLoQueSalio(t, costosL5590)!.Value;
        var erraneoConSucursal = RegistroImpresiones.PrecioSoloLoQueSalio(t, deSucursal)!.Value;
        // Con L5590 (Único 200 % + papel 400 %) = $21.50 (2150 cts); con sucursal (tramo desde $4 -> piso $24.00) = 2400 cts.
        Assert.Equal(2150, esperadoConL5590);
        Assert.NotEqual(erraneoConSucursal, esperadoConL5590);

        var actualizado = await registro.SoloLoQueSalioAsync(t.Id);
        Assert.Equal(esperadoConL5590, actualizado.PrecioCentavos);

        // Sin papel elegido en F2: usa el margen de papel de la impresora (300 %), no el de la sucursal (20 %).
        var sinPapelElegido = await registro.RegistrarAsync(TrabajoDe(caja, "SinPapelElegido.pdf", Ahora.AddSeconds(1), l5590.Numero, paginas: 10));
        sinPapelElegido.CarasContadas = 4;
        sinPapelElegido.CostoTintaCentavos = 50;
        sinPapelElegido.CostoPapelCentavos = 100;
        sinPapelElegido.CostoOtrosCentavos = 0;
        sinPapelElegido.CostoCentavos = 150;
        await db.SaveChangesAsync();
        var esperadoSinElegido = RegistroImpresiones.PrecioSoloLoQueSalio(sinPapelElegido, costosL5590)!.Value;
        Assert.NotEqual(RegistroImpresiones.PrecioSoloLoQueSalio(sinPapelElegido, deSucursal)!.Value, esperadoSinElegido);
        Assert.Equal(esperadoSinElegido, (await registro.SoloLoQueSalioAsync(sinPapelElegido.Id)).PrecioCentavos);
    }

    [Fact]
    public async Task PodarLecturas_borra_las_antiguas_pero_conserva_las_ultimas_referencias_por_impresora()
    {
        await using var db = _base.Contexto();
        var impresoras = _base.Impresora(db);
        var imp1 = (await impresoras.PrimeraAsync(PosDePrueba.Sucursal, crear: true))!;
        var imp2 = await impresoras.AgregarAsync(PosDePrueba.Sucursal, "Impresora inactiva", PerfilImpresora.L5590, null);

        var corte = Ahora.AddDays(-ServicioImpresora.DiasDeLecturas);
        // Imp1: una lectura vieja redundante, y dos recientes.
        var imp1Vieja = new LecturaImpresora { SucursalId = PosDePrueba.Sucursal, ImpresoraId = imp1.Id, TomadaUtc = corte.AddDays(-30), TintaK = 90, Contador = 100, Serie = "SER1" };
        var imp1Reciente = new LecturaImpresora { SucursalId = PosDePrueba.Sucursal, ImpresoraId = imp1.Id, TomadaUtc = corte.AddDays(5), TintaK = 80, Contador = 150, Serie = "SER1" };

        // Imp2: todas son > 90 días, cada una guarda una última referencia distinta (una vieja desechable, una de serie, una de contador, una de tinta/última general).
        var imp2Desechable = new LecturaImpresora { SucursalId = PosDePrueba.Sucursal, ImpresoraId = imp2.Id, TomadaUtc = corte.AddDays(-60), TintaK = 95, Contador = 10, Serie = "SER2" };
        var imp2UltimaSerie = new LecturaImpresora { SucursalId = PosDePrueba.Sucursal, ImpresoraId = imp2.Id, TomadaUtc = corte.AddDays(-25), Serie = "SER2-FIN" };
        var imp2UltimoContador = new LecturaImpresora { SucursalId = PosDePrueba.Sucursal, ImpresoraId = imp2.Id, TomadaUtc = corte.AddDays(-20), Contador = 42 };
        var imp2UltimaTinta = new LecturaImpresora { SucursalId = PosDePrueba.Sucursal, ImpresoraId = imp2.Id, TomadaUtc = corte.AddDays(-10), TintaK = 72 };

        db.Set<LecturaImpresora>().AddRange(imp1Vieja, imp1Reciente, imp2Desechable, imp2UltimaSerie, imp2UltimoContador, imp2UltimaTinta);
        await db.SaveChangesAsync();

        var borradas = await impresoras.PodarLecturasAsync(corte);
        Assert.Equal(2, borradas); // imp1Vieja e imp2Desechable

        var quedan = await db.Set<LecturaImpresora>().AsNoTracking().Select(l => l.Id).ToListAsync();
        Assert.DoesNotContain(imp1Vieja.Id, quedan);
        Assert.DoesNotContain(imp2Desechable.Id, quedan);
        Assert.Contains(imp1Reciente.Id, quedan);
        Assert.Contains(imp2UltimaSerie.Id, quedan);
        Assert.Contains(imp2UltimoContador.Id, quedan);
        Assert.Contains(imp2UltimaTinta.Id, quedan);
    }

    [Fact]
    public void Texto_del_piloto_en_reporte_de_impresiones_ya_no_habla_de_Control_Print_ni_caja_2()
    {
        Assert.DoesNotContain("Control Print", TextosDeImpresionesPorPeriodo.Piloto, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("caja 2", TextosDeImpresionesPorPeriodo.Piloto, StringComparison.OrdinalIgnoreCase);
    }
}
