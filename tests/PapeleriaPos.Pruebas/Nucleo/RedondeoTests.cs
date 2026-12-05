using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Turnos;
using PapeleriaPos.Nucleo.Ventas;

namespace PapeleriaPos.Pruebas.Nucleo;

/// <summary>
/// El efectivo se cobra exacto, como en eleventa (dueño, 2026-12-05: «lo único que se redondea son las impresiones»): las ventas, los
/// reembolsos y el corte. Lo que se cobró al peso antes (fase 3) sigue cuadrando: cancelarlo regresa lo cobrado y sus devoluciones
/// no regresan más de lo que entró.
/// </summary>
public class RedondeoTests
{
    private static readonly DateTime Ahora = new(2026, 10, 7, 18, 0, 0, DateTimeKind.Utc);
    private static readonly Guid Usuario = Ids.Nuevo();

    private readonly Turno _turno = new() { FondoCentavos = 50000 };
    private readonly ProductoEnVenta _goma = new(Ids.Nuevo(), "Goma", Impuesto.Iva16, UnidadBase.Pieza, true);
    private readonly ProductoEnVenta _lapiz = new(Ids.Nuevo(), "Lápiz", Impuesto.Iva16, UnidadBase.Pieza, true);
    private readonly Presentacion _piezaGoma;
    private readonly Presentacion _piezaLapiz;

    public RedondeoTests()
    {
        _piezaGoma = new Presentacion { VarianteId = _goma.VarianteId, Nombre = "Pieza", EsBase = true };
        _piezaLapiz = new Presentacion { VarianteId = _lapiz.VarianteId, Nombre = "Pieza", EsBase = true };
    }

    /// <summary>Una venta con una goma y un lápiz a esos precios (todavía sin cobrar).</summary>
    private Venta Venta(long goma, long lapiz = 0)
    {
        var venta = new Venta { TurnoId = _turno.Id, Serie = "A" };
        venta.AgregarProducto(_goma, _piezaGoma, Cantidad.Piezas(1), [new Precio { VarianteId = _goma.VarianteId, PrecioCentavos = goma }]);
        if (lapiz > 0)
            venta.AgregarProducto(_lapiz, _piezaLapiz, Cantidad.Piezas(1), [new Precio { VarianteId = _lapiz.VarianteId, PrecioCentavos = lapiz }]);
        return venta;
    }

    private Devolucion Devolver(Venta venta, VentaLinea linea, params Devolucion[] anteriores)
    {
        var d = CalculoDevolucion.Armar(venta, [new LineaPorDevolver(linea.Id, Cantidad.Piezas(1))], Ids.Nuevo(), _turno.Id, Usuario, "x", Ahora, anteriores);
        CalculoDevolucion.Aplicar(venta, d);
        return d;
    }

    // ── Desde el 2026-12-05: exacto ──────────────────────────────────────────

    [Fact]
    public void Una_venta_de_37_50_se_cobra_37_50_exacto()
    {
        var venta = Venta(3750);

        Assert.Equal(new EfectivoACobrar(3750, 3750), venta.Efectivo(0));
        Assert.Equal((3750L, 3750L), venta.ValidarCobros([new CobroSolicitado(FormaPago.Efectivo, 3750)]));
        var faltan = Assert.Throws<InvalidOperationException>(() => venta.ValidarCobros([new CobroSolicitado(FormaPago.Efectivo, 3700)]));
        venta.Pagar(1, [new CobroSolicitado(FormaPago.Efectivo, 3750)], Ahora);

        Assert.Contains("0.50", faltan.Message);
        var efectivo = venta.Cobros.Single();
        Assert.Equal((3750L, 0L, 3750L), (venta.TotalCentavos, venta.RedondeoCentavos, venta.TotalCobradoCentavos));
        Assert.Equal((3750L, 3750L, 0L), (efectivo.MontoCentavos, efectivo.RecibidoCentavos, efectivo.CambioCentavos));
    }

    [Fact]
    public void El_cambio_lleva_centavos()
    {
        var venta = Venta(3749);

        venta.Pagar(1, [new CobroSolicitado(FormaPago.Efectivo, 5000)], Ahora);

        Assert.Equal((0L, 3749L, 1251L), (venta.RedondeoCentavos, venta.Cobros.Single().MontoCentavos, venta.CambioCentavos));
        // El IVA se desglosa del total, como siempre.
        Assert.Equal(3749 - Redondeo.Dividir(3749 * 100L, 116), venta.IvaCentavos);
    }

    [Fact]
    public void Con_tarjeta_el_efectivo_cubre_exacto_lo_que_falta()
    {
        var mixta = Venta(5049);

        var faltan = Assert.Throws<InvalidOperationException>(() =>
            mixta.ValidarCobros([new CobroSolicitado(FormaPago.Tarjeta, 2000, "123"), new CobroSolicitado(FormaPago.Efectivo, 3000)]));
        mixta.Pagar(1, [new CobroSolicitado(FormaPago.Tarjeta, 2000, "123"), new CobroSolicitado(FormaPago.Efectivo, 5000)], Ahora);

        Assert.Contains("0.49", faltan.Message);
        Assert.Equal(2000, mixta.Cobros.Single(c => c.Forma == FormaPago.Tarjeta).MontoCentavos);
        var efectivo = mixta.Cobros.Single(c => c.Forma == FormaPago.Efectivo);
        Assert.Equal((3049L, 5000L, 1951L), (efectivo.MontoCentavos, efectivo.RecibidoCentavos, efectivo.CambioCentavos));
        Assert.Equal((0L, 5049L), (mixta.RedondeoCentavos, mixta.TotalCobradoCentavos));
    }

    [Fact]
    public void Lo_que_cuesta_menos_de_un_peso_se_cobra_exacto()
    {
        var clip = Venta(30);

        Assert.Equal(new EfectivoACobrar(30, 30), clip.Efectivo(0));
        clip.Pagar(1, [new CobroSolicitado(FormaPago.Efectivo, 100)], Ahora);
        Assert.Equal((0L, 30L, 70L), (clip.RedondeoCentavos, clip.Cobros.Single().MontoCentavos, clip.CambioCentavos));
    }

    [Fact]
    public void La_mercancia_y_las_impresiones_van_exactas()
    {
        var venta = Venta(1025);
        venta.FijarImpresiones(450, 120);

        Assert.Equal(new EfectivoACobrar(1475, 1475), venta.Efectivo(0));
        Assert.Equal(new EfectivoACobrar(475, 475), venta.Efectivo(1000));
    }

    [Fact]
    public void Las_devoluciones_regresan_lo_devuelto_exacto()
    {
        var venta = Venta(1025, 2724);
        venta.Pagar(1, [new CobroSolicitado(FormaPago.Efectivo, 5000)], Ahora);

        var primera = Devolver(venta, venta.Lineas.Single(l => l.Descripcion == "Goma"));
        var segunda = Devolver(venta, venta.Lineas.Single(l => l.Descripcion == "Lápiz"), primera);
        var corte = CalculoCorte.Calcular(_turno, [venta], [], TipoCorte.X, Usuario, Ahora, devoluciones: [primera, segunda]);

        Assert.Equal((1025L, 1025L, 0L), (primera.TotalCentavos, primera.ReembolsoEfectivoCentavos, primera.RedondeoCentavos));
        Assert.Equal((2724L, 2724L, 0L), (segunda.TotalCentavos, segunda.ReembolsoEfectivoCentavos, segunda.RedondeoCentavos));
        Assert.Equal((0L, 50000L), (corte.RedondeoCentavos, corte.EsperadoCentavos));
    }

    [Fact]
    public void Lo_pagado_con_tarjeta_se_regresa_en_efectivo_exacto()
    {
        var venta = Venta(3749);
        venta.Pagar(1, [new CobroSolicitado(FormaPago.Tarjeta, 3749, "123")], Ahora);

        var devolucion = Devolver(venta, venta.Lineas.Single());

        Assert.Equal((3749L, 0L), (devolucion.ReembolsoEfectivoCentavos, devolucion.RedondeoCentavos));
    }

    [Fact]
    public void Tres_piezas_devueltas_una_por_una_suman_lo_cobrado()
    {
        var venta = new Venta { TurnoId = _turno.Id, Serie = "A" };
        var linea = venta.AgregarProducto(_goma, _piezaGoma, Cantidad.Piezas(3), [new Precio { VarianteId = _goma.VarianteId, PrecioCentavos = 3333 }]);
        venta.Pagar(1, [new CobroSolicitado(FormaPago.Tarjeta, 9999, "123")], Ahora);

        var anteriores = new List<Devolucion>();
        for (var i = 0; i < 3; i++)
            anteriores.Add(Devolver(venta, linea, [.. anteriores]));

        Assert.Equal([3333L, 3333L, 3333L], anteriores.Select(d => d.ReembolsoEfectivoCentavos));
        Assert.All(anteriores, d => Assert.Equal(0, d.RedondeoCentavos));
    }

    [Fact]
    public void Partir_la_devolucion_no_gana_nada()
    {
        // Dos gomas de 50 centavos, cobradas en $1.
        var venta = new Venta { TurnoId = _turno.Id, Serie = "A" };
        var linea = venta.AgregarProducto(_goma, _piezaGoma, Cantidad.Piezas(2), [new Precio { VarianteId = _goma.VarianteId, PrecioCentavos = 50 }]);
        venta.Pagar(1, [new CobroSolicitado(FormaPago.Efectivo, 100)], Ahora);

        var una = Devolver(venta, linea);
        var otra = Devolver(venta, linea, una);

        Assert.Equal((50L, 50L), (una.ReembolsoEfectivoCentavos, otra.ReembolsoEfectivoCentavos));
    }

    [Fact]
    public void Al_cancelar_se_regresa_lo_cobrado_exacto()
    {
        var cancelada = Venta(3750);
        cancelada.Pagar(1, [new CobroSolicitado(FormaPago.Efectivo, 5000)], Ahora);
        var vigente = Venta(3749);
        vigente.Pagar(2, [new CobroSolicitado(FormaPago.Efectivo, 3749)], Ahora);

        var cancelacion = CalculoDevolucion.ArmarCancelacion(cancelada, _turno.Id, Usuario, "Se arrepintió", Ahora);
        CalculoDevolucion.Aplicar(cancelada, cancelacion);
        var corte = CalculoCorte.Calcular(_turno, [cancelada, vigente], [], TipoCorte.X, Usuario, Ahora, devoluciones: [cancelacion]);

        Assert.Equal((3750L, 0L), (cancelacion.ReembolsoEfectivoCentavos, cancelacion.RedondeoCentavos));
        Assert.Equal(50000 + 3750 + 3749 - 3750, corte.EsperadoCentavos);
        Assert.Equal(0, corte.RedondeoCentavos);
    }

    [Fact]
    public void La_cancelacion_con_tarjeta_regresa_en_efectivo_solo_lo_que_entro_en_efectivo()
    {
        var venta = Venta(5049);
        venta.Pagar(1, [new CobroSolicitado(FormaPago.Tarjeta, 2000, "123"), new CobroSolicitado(FormaPago.Efectivo, 3049)], Ahora);

        var cancelacion = CalculoDevolucion.ArmarCancelacion(venta, _turno.Id, Usuario, "x", Ahora);

        Assert.Equal((5049L, 3049L, 0L), (cancelacion.TotalCentavos, cancelacion.ReembolsoEfectivoCentavos, cancelacion.RedondeoCentavos));
    }

    // ── Lo que se cobró al peso antes del 2026-12-05 ─────────────────────────

    [Theory]
    [InlineData(3749, 3700)]
    [InlineData(3750, 3800)]
    [InlineData(3700, 3700)]
    [InlineData(49, 0)]
    [InlineData(50, 100)]
    public void Al_peso_mas_cercano_los_50_centavos_suben(long centavos, long redondeado) => Assert.Equal(redondeado, Redondeo.AlPeso(centavos));

    [Fact]
    public void Lo_que_una_caja_de_antes_cobro_al_peso_se_guarda_como_se_cobro()
    {
        // Una caja de antes, sin conexión: la mercancía al peso (al menos $1) y las impresiones exactas. Sube así y así se guarda.
        var arriba = Venta(3750);
        var clip = Venta(30);
        var conImpresiones = Venta(1025);
        conImpresiones.FijarImpresiones(450, 120);

        arriba.Pagar(1, [new CobroSolicitado(FormaPago.Efectivo, 5000)], Ahora, alPesoDeAntes: true);
        clip.Pagar(2, [new CobroSolicitado(FormaPago.Efectivo, 100)], Ahora, alPesoDeAntes: true);
        conImpresiones.Pagar(3, [new CobroSolicitado(FormaPago.Efectivo, 1450)], Ahora, alPesoDeAntes: true);

        Assert.Equal((50L, 3800L, 1200L), (arriba.RedondeoCentavos, arriba.Cobros.Single().MontoCentavos, arriba.CambioCentavos));
        Assert.Equal((70L, 100L), (clip.RedondeoCentavos, clip.Cobros.Single().MontoCentavos));
        Assert.Equal((-25L, 1450L), (conImpresiones.RedondeoCentavos, conImpresiones.Cobros.Single().MontoCentavos));
    }

    [Fact]
    public void Cancelar_una_venta_cobrada_al_peso_regresa_lo_que_se_cobro()
    {
        var cancelada = Venta(3750);
        cancelada.Pagar(1, [new CobroSolicitado(FormaPago.Efectivo, 5000)], Ahora, alPesoDeAntes: true);
        var vigente = Venta(3749);
        vigente.Pagar(2, [new CobroSolicitado(FormaPago.Efectivo, 3700)], Ahora, alPesoDeAntes: true);

        var cancelacion = CalculoDevolucion.ArmarCancelacion(cancelada, _turno.Id, Usuario, "Se arrepintió", Ahora);
        CalculoDevolucion.Aplicar(cancelada, cancelacion);
        var corte = CalculoCorte.Calcular(_turno, [cancelada, vigente], [], TipoCorte.X, Usuario, Ahora, devoluciones: [cancelacion]);

        Assert.Equal((3800L, 50L), (cancelacion.ReembolsoEfectivoCentavos, cancelacion.RedondeoCentavos));
        // Entraron $38 + $37, salieron $38: el esperado es lo que de verdad hay en el cajón.
        Assert.Equal(50000 + 3800 + 3700 - 3800, corte.EsperadoCentavos);
        Assert.Equal(-49, corte.RedondeoCentavos);
    }

    [Fact]
    public void De_una_venta_cobrada_de_mas_la_parcial_va_exacta_y_la_ultima_regresa_el_redondeo()
    {
        // $10.25 + $27.25 = $37.50, cobrado en $38.
        var venta = Venta(1025, 2725);
        venta.Pagar(1, [new CobroSolicitado(FormaPago.Efectivo, 3800)], Ahora, alPesoDeAntes: true);

        var primera = Devolver(venta, venta.Lineas.Single(l => l.Descripcion == "Goma"));
        var segunda = Devolver(venta, venta.Lineas.Single(l => l.Descripcion == "Lápiz"), primera);
        var corte = CalculoCorte.Calcular(_turno, [venta], [], TipoCorte.X, Usuario, Ahora, devoluciones: [primera, segunda]);

        Assert.Equal((1025L, 0L), (primera.ReembolsoEfectivoCentavos, primera.RedondeoCentavos));
        Assert.Equal((2775L, 50L), (segunda.ReembolsoEfectivoCentavos, segunda.RedondeoCentavos));
        // Se regresó exactamente lo que entró, y en el corte el redondeo se anula.
        Assert.Equal(venta.TotalCobradoCentavos, primera.ReembolsoEfectivoCentavos + segunda.ReembolsoEfectivoCentavos);
        Assert.Equal((0L, 50000L), (corte.RedondeoCentavos, corte.EsperadoCentavos));
    }

    [Fact]
    public void De_una_venta_cobrada_de_menos_la_parcial_no_regresa_mas_de_lo_que_entro()
    {
        // $37.40 + 9 centavos = $37.49, cobrado en $37: devolver solo la goma regresa los $37 que entraron, no $37.40.
        var venta = Venta(3740, 9);
        venta.Pagar(1, [new CobroSolicitado(FormaPago.Efectivo, 3700)], Ahora, alPesoDeAntes: true);

        var goma = Devolver(venta, venta.Lineas.Single(l => l.Descripcion == "Goma"));
        var lapiz = Devolver(venta, venta.Lineas.Single(l => l.Descripcion == "Lápiz"), goma);
        var corte = CalculoCorte.Calcular(_turno, [venta], [], TipoCorte.X, Usuario, Ahora, devoluciones: [goma, lapiz]);

        Assert.Equal((3700L, -40L), (goma.ReembolsoEfectivoCentavos, goma.RedondeoCentavos));
        Assert.Equal((0L, -9L), (lapiz.ReembolsoEfectivoCentavos, lapiz.RedondeoCentavos));
        Assert.Equal((0L, 50000L), (corte.RedondeoCentavos, corte.EsperadoCentavos));
    }

    [Fact]
    public void De_una_venta_cobrada_al_peso_con_tarjeta_se_regresa_lo_que_entro()
    {
        // $50.49: $20 con tarjeta y $30.49 que la caja de antes cobró en $30.
        var venta = Venta(5049);
        venta.Pagar(1, [new CobroSolicitado(FormaPago.Tarjeta, 2000, "123"), new CobroSolicitado(FormaPago.Efectivo, 3000)], Ahora, alPesoDeAntes: true);

        var devolucion = Devolver(venta, venta.Lineas.Single());

        Assert.Equal((-49L, 5000L), (venta.RedondeoCentavos, venta.TotalCobradoCentavos));
        Assert.Equal((5000L, -49L), (devolucion.ReembolsoEfectivoCentavos, devolucion.RedondeoCentavos));
    }
}
