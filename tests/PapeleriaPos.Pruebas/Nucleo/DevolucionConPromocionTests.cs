using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Ventas;

namespace PapeleriaPos.Pruebas.Nucleo;

/// <summary>
/// Devolver una parte de una línea cobrada con una promoción por grupos (D13 del dueño, auditoría 2, A13-02): lo que se regresa es lo
/// cobrado menos lo que vale lo que el cliente se queda con la misma promoción, o a su precio de lista si ya no completa un grupo. El
/// porcentaje, el precio especial y el mayoreo siguen en proporción, y una promoción cambiada después del cobro también.
/// </summary>
public class DevolucionConPromocionTests
{
    private static readonly Guid Matriz = Ids.Nuevo();

    /// <summary>Un miércoles.</summary>
    private static readonly DateOnly Hoy = new(2027, 8, 4);

    private static readonly DateTime Ahora = HoraMexico.AUtc(Hoy.ToDateTime(new TimeOnly(12, 0)));

    private readonly Variante _cuaderno = new() { UnidadBase = UnidadBase.Pieza };
    private readonly Presentacion _pieza;

    public DevolucionConPromocionTests() =>
        _pieza = new Presentacion { VarianteId = _cuaderno.Id, Nombre = "Pieza", Factor = Cantidad.Piezas(1), EsBase = true };

    private Precio PorPieza(long centavos, int desde = 1) => new() { VarianteId = _cuaderno.Id, CantidadMinima = Cantidad.Piezas(desde), PrecioCentavos = centavos };

    private static PromocionDeProducto Regla(TipoPromocion tipo, int lleva = 0, int paga = 0, int centesimas = 0) =>
        new(Ids.Nuevo(), "Regreso a clases", tipo, lleva, paga, centesimas, null, Hoy.AddDays(-10), Hoy.AddDays(10), DiasDeLaSemana.Todos);

    /// <summary>Una venta cobrada en efectivo con una línea de <paramref name="piezas"/>, con la promoción que se da (o ninguna).</summary>
    private Venta Vendida(int piezas, Precio[] precios, PromocionDeProducto? promocion = null, int? descuento = null)
    {
        var venta = new Venta
        {
            Serie = "A", SucursalId = Matriz,
            Promociones = new PromocionesDeLaVenta(_ => promocion is null ? [] : [promocion], () => Hoy),
        };
        var linea = venta.AgregarProducto(new ProductoEnVenta(_cuaderno.Id, "Cuaderno", Impuesto.Iva16, UnidadBase.Pieza, true), _pieza, Cantidad.Piezas(piezas), precios);
        if (descuento is { } centesimas)
            venta.DescontarLinea(linea, centesimas, null, "Pasta doblada");
        linea.CostoCentavos = 500L * piezas;
        venta.Pagar(1, [new CobroSolicitado(FormaPago.Efectivo, linea.ImporteCentavos)], Ahora);
        return venta;
    }

    /// <summary>Como el servicio: la promoción de la línea si da su ahorro.</summary>
    private static Dictionary<Guid, PromocionPorGrupos> Grupos(Venta venta, PromocionDeProducto promocion) =>
        venta.Lineas.Select(l => (l.Id, Grupos: PromocionPorGrupos.De(l, promocion.Tipo, promocion.Lleva, promocion.Paga)))
            .Where(x => x.Grupos is not null).ToDictionary(x => x.Id, x => x.Grupos!);

    /// <summary>Devuelve de la línea, una tras otra, las piezas que se dan; regresa lo que salió en cada una.</summary>
    private static List<Devolucion> Devolver(Venta venta, IReadOnlyDictionary<Guid, PromocionPorGrupos>? grupos, params int[] piezas)
    {
        var hechas = new List<Devolucion>();
        foreach (var p in piezas)
        {
            var d = CalculoDevolucion.Armar(venta, [new LineaPorDevolver(venta.Lineas[0].Id, Cantidad.Piezas(p))], Ids.Nuevo(), Ids.Nuevo(), Ids.Nuevo(),
                "No era", Ahora, hechas, grupos);
            CalculoDevolucion.Aplicar(venta, d);
            hechas.Add(d);
        }
        return hechas;
    }

    [Fact]
    public void De_un_tres_por_dos_se_regresa_lo_cobrado_menos_lo_que_vale_lo_que_se_queda()
    {
        var tresPorDos = Regla(TipoPromocion.LlevaNPagaM, lleva: 3, paga: 2);
        var venta = Vendida(3, [PorPieza(1250)], tresPorDos);
        Assert.Equal(2500, venta.Lineas[0].ImporteCentavos);

        var hechas = Devolver(venta, Grupos(venta, tresPorDos), 1, 1, 1);

        // La primera es la que iba gratis: con dos ya no alcanza el 3×2 y valen $25.00, lo mismo que se cobró.
        Assert.Equal([0L, 1250L, 1250L], hechas.Select(d => d.TotalCentavos));
        Assert.Equal([0L, 1250L, 1250L], hechas.Select(d => d.ReembolsoEfectivoCentavos));
        // Lo que regresa al inventario sigue en proporción: es el costo de cada pieza.
        Assert.Equal([500L, 500L, 500L], hechas.Select(d => d.Lineas[0].CostoCentavos));
    }

    [Fact]
    public void Devolver_dos_de_un_tres_por_dos_deja_la_otra_a_su_precio()
    {
        var tresPorDos = Regla(TipoPromocion.LlevaNPagaM, lleva: 3, paga: 2);
        var venta = Vendida(3, [PorPieza(1250)], tresPorDos);

        var hechas = Devolver(venta, Grupos(venta, tresPorDos), 2, 1);

        Assert.Equal([1250L, 1250L], hechas.Select(d => d.TotalCentavos));
    }

    [Fact]
    public void Con_dos_grupos_lo_que_se_queda_sigue_con_su_tres_por_dos()
    {
        var tresPorDos = Regla(TipoPromocion.LlevaNPagaM, lleva: 3, paga: 2);
        var venta = Vendida(6, [PorPieza(1000)], tresPorDos);
        Assert.Equal(4000, venta.Lineas[0].ImporteCentavos);

        // Se queda con 5: un grupo y dos sueltas, $40.00; con 3, $20.00; con 2, $20.00; con ninguna, nada.
        var hechas = Devolver(venta, Grupos(venta, tresPorDos), 1, 2, 1, 2);

        Assert.Equal([0L, 2000L, 0L, 2000L], hechas.Select(d => d.TotalCentavos));
    }

    [Fact]
    public void Del_segundo_a_mitad_la_que_se_queda_vuelve_a_su_precio()
    {
        var segundo = Regla(TipoPromocion.SegundoAMitad);
        var venta = Vendida(2, [PorPieza(1100)], segundo);
        Assert.Equal(1650, venta.Lineas[0].ImporteCentavos);

        var hechas = Devolver(venta, Grupos(venta, segundo), 1, 1);

        Assert.Equal([550L, 1100L], hechas.Select(d => d.TotalCentavos));
    }

    [Fact]
    public void Un_descuento_a_mano_en_la_linea_se_reparte_igual()
    {
        var tresPorDos = Regla(TipoPromocion.LlevaNPagaM, lleva: 3, paga: 2);
        var venta = Vendida(3, [PorPieza(1000)], tresPorDos, descuento: 1000);
        Assert.Equal((1800L, 200L), (venta.Lineas[0].ImporteCentavos, venta.Lineas[0].DescuentoCentavos));

        var hechas = Devolver(venta, Grupos(venta, tresPorDos), 1, 1, 1);

        Assert.Equal([0L, 900L, 900L], hechas.Select(d => d.TotalCentavos));
    }

    [Fact]
    public void Lo_devuelto_antes_en_proporcion_cuenta_y_la_linea_suma_lo_cobrado()
    {
        var tresPorDos = Regla(TipoPromocion.LlevaNPagaM, lleva: 3, paga: 2);
        var venta = Vendida(3, [PorPieza(1000)], tresPorDos);
        // Una devuelta con la regla de antes: en proporción.
        var antes = Devolver(venta, null, 1);
        Assert.Equal(667, antes[0].TotalCentavos);

        var grupos = Grupos(venta, tresPorDos);
        var segunda = CalculoDevolucion.Armar(venta, [new LineaPorDevolver(venta.Lineas[0].Id, Cantidad.Piezas(1))], Ids.Nuevo(), Ids.Nuevo(), Ids.Nuevo(),
            "No era", Ahora, antes, grupos);
        CalculoDevolucion.Aplicar(venta, segunda);
        var ultima = CalculoDevolucion.Armar(venta, [new LineaPorDevolver(venta.Lineas[0].Id, Cantidad.Piezas(1))], Ids.Nuevo(), Ids.Nuevo(), Ids.Nuevo(),
            "No era", Ahora, [.. antes, segunda], grupos);

        // Se queda con una: vale $10.00, así que de lo cobrado ($20.00) ya salen $10.00, y $6.67 ya habían salido.
        Assert.Equal((333L, 1000L), (segunda.TotalCentavos, ultima.TotalCentavos));
        Assert.Equal(2000, antes[0].TotalCentavos + segunda.TotalCentavos + ultima.TotalCentavos);
    }

    [Fact]
    public void Devolver_toda_la_linea_regresa_todo_lo_cobrado()
    {
        var tresPorDos = Regla(TipoPromocion.LlevaNPagaM, lleva: 3, paga: 2);
        var venta = Vendida(3, [PorPieza(1000)], tresPorDos);

        var hechas = Devolver(venta, Grupos(venta, tresPorDos), 3);

        Assert.Equal(2000, Assert.Single(hechas).TotalCentavos);
    }

    [Fact]
    public void Una_promocion_cambiada_despues_del_cobro_no_dice_cuanto_valia_lo_que_se_queda()
    {
        var tresPorDos = Regla(TipoPromocion.LlevaNPagaM, lleva: 3, paga: 2);
        var venta = Vendida(3, [PorPieza(1000)], tresPorDos);

        // Hoy dice 4×3 o segundo a mitad: con ellas no sale el ahorro que guardó la línea, así que va en proporción, como antes.
        Assert.Null(PromocionPorGrupos.De(venta.Lineas[0], TipoPromocion.LlevaNPagaM, 4, 3));
        Assert.Null(PromocionPorGrupos.De(venta.Lineas[0], TipoPromocion.SegundoAMitad, 0, 0));
        Assert.Equal([667L, 666L, 667L], Devolver(venta, new Dictionary<Guid, PromocionPorGrupos>(), 1, 1, 1).Select(d => d.TotalCentavos));
    }

    [Fact]
    public void El_porcentaje_y_el_mayoreo_siguen_en_proporcion()
    {
        // El porcentaje es por pieza: no es de grupos.
        var porciento = Regla(TipoPromocion.Porcentaje, centesimas: 2000);
        var conPorcentaje = Vendida(3, [PorPieza(1000)], porciento);
        Assert.Null(PromocionPorGrupos.De(conPorcentaje.Lineas[0], porciento.Tipo, 0, 0));

        // El mayoreo, como eleventa mientras convivan (D13): de 12 a $10.50, devolver 11 regresa 11 a $10.50.
        var mayoreo = Vendida(12, [PorPieza(1200), PorPieza(1050, desde: 12)]);
        Assert.True(mayoreo.Lineas[0].TieneMayoreo);
        Assert.Empty(Grupos(mayoreo, Regla(TipoPromocion.LlevaNPagaM, lleva: 3, paga: 2)));
        Assert.Equal(11 * 1050, Assert.Single(Devolver(mayoreo, null, 11)).TotalCentavos);
    }

    [Fact]
    public void Dice_si_lo_que_se_queda_todavia_alcanza()
    {
        var tresPorDos = Regla(TipoPromocion.LlevaNPagaM, lleva: 3, paga: 2);
        var venta = Vendida(4, [PorPieza(1000)], tresPorDos);
        var grupos = PromocionPorGrupos.De(venta.Lineas[0], tresPorDos.Tipo, tresPorDos.Lleva, tresPorDos.Paga)!;

        Assert.Equal(("el 3×2", true, false), (grupos.Texto, grupos.Alcanza(Cantidad.Piezas(3)), grupos.Alcanza(Cantidad.Piezas(2))));
        Assert.Equal("el segundo a mitad", (grupos with { Tipo = TipoPromocion.SegundoAMitad }).Texto);
    }

    [Fact]
    public void Varias_promociones_y_mayoreo_en_el_mismo_ticket_se_devuelven_cada_uno_con_su_regla()
    {
        var lapiz = new Variante { UnidadBase = UnidadBase.Pieza };
        var piezaLapiz = new Presentacion { VarianteId = lapiz.Id, Nombre = "Pieza", Factor = Cantidad.Piezas(1), EsBase = true };
        var pluma = new Variante { UnidadBase = UnidadBase.Pieza };
        var piezaPluma = new Presentacion { VarianteId = pluma.Id, Nombre = "Pieza", Factor = Cantidad.Piezas(1), EsBase = true };
        var mochila = new Variante { UnidadBase = UnidadBase.Pieza };
        var piezaMochila = new Presentacion { VarianteId = mochila.Id, Nombre = "Pieza", Factor = Cantidad.Piezas(1), EsBase = true };

        var tresPorDos = Regla(TipoPromocion.LlevaNPagaM, lleva: 3, paga: 2);
        var segundo = Regla(TipoPromocion.SegundoAMitad);
        var veinte = Regla(TipoPromocion.Porcentaje, centesimas: 2000);
        var venta = new Venta
        {
            Serie = "A", SucursalId = Matriz,
            Promociones = new PromocionesDeLaVenta(v =>
                v == _cuaderno.Id ? [tresPorDos]
                : v == lapiz.Id ? [segundo]
                : v == mochila.Id ? [veinte]
                : [], () => Hoy),
        };
        var l1 = venta.AgregarProducto(new ProductoEnVenta(_cuaderno.Id, "Cuaderno", Impuesto.Iva16, UnidadBase.Pieza, true), _pieza, Cantidad.Piezas(3), [PorPieza(1000)]);
        var l2 = venta.AgregarProducto(new ProductoEnVenta(lapiz.Id, "Lápiz", Impuesto.Iva16, UnidadBase.Pieza, true), piezaLapiz, Cantidad.Piezas(4),
            [new Precio { VarianteId = lapiz.Id, CantidadMinima = Cantidad.Piezas(1), PrecioCentavos = 1000 }]);
        var l3 = venta.AgregarProducto(new ProductoEnVenta(pluma.Id, "Pluma", Impuesto.Iva16, UnidadBase.Pieza, true), piezaPluma, Cantidad.Piezas(12),
            [
                new Precio { VarianteId = pluma.Id, CantidadMinima = Cantidad.Piezas(1), PrecioCentavos = 1000 },
                new Precio { VarianteId = pluma.Id, CantidadMinima = Cantidad.Piezas(12), PrecioCentavos = 800 },
            ]);
        var l4 = venta.AgregarProducto(new ProductoEnVenta(mochila.Id, "Mochila", Impuesto.Iva16, UnidadBase.Pieza, true), piezaMochila, Cantidad.Piezas(2),
            [new Precio { VarianteId = mochila.Id, CantidadMinima = Cantidad.Piezas(1), PrecioCentavos = 5000 }]);
        venta.Pagar(1, [new CobroSolicitado(FormaPago.Efectivo, venta.TotalCentavos)], Ahora);
        Assert.Equal(2000 + 3000 + 9600 + 8000, venta.TotalCentavos);

        var grupos = new Dictionary<Guid, PromocionPorGrupos>
        {
            [l1.Id] = PromocionPorGrupos.De(l1, tresPorDos.Tipo, tresPorDos.Lleva, tresPorDos.Paga)!,
            [l2.Id] = PromocionPorGrupos.De(l2, segundo.Tipo, 0, 0)!,
        };

        var primera = CalculoDevolucion.Armar(venta, [
            new(l1.Id, Cantidad.Piezas(1)),
            new(l2.Id, Cantidad.Piezas(1)),
            new(l3.Id, Cantidad.Piezas(1)),
            new(l4.Id, Cantidad.Piezas(1)),
        ], Ids.Nuevo(), Ids.Nuevo(), Ids.Nuevo(), "Parcial 1", Ahora, promociones: grupos);
        CalculoDevolucion.Aplicar(venta, primera);

        // 3×2: $0; segundo a mitad (4 -> 3): $5; mayoreo (12 -> 11): $8; porcentaje (2 -> 1): $40.
        Assert.Equal([0L, 500L, 800L, 4000L], primera.Lineas.Select(d => d.ImporteCentavos));
        Assert.Equal(5300, primera.TotalCentavos);

        var segunda = CalculoDevolucion.Armar(venta, [
            new(l1.Id, Cantidad.Piezas(1)),
            new(l2.Id, Cantidad.Piezas(1)),
            new(l3.Id, Cantidad.Piezas(1)),
        ], Ids.Nuevo(), Ids.Nuevo(), Ids.Nuevo(), "Parcial 2", Ahora, [primera], grupos);

        // 3×2 (2 -> 1): $10; segundo a mitad (3 -> 2): $10; mayoreo (11 -> 10): $8.
        Assert.Equal([1000L, 1000L, 800L], segunda.Lineas.Select(d => d.ImporteCentavos));
        Assert.Equal(2800, segunda.TotalCentavos);
    }

    [Fact]
    public void A_granel_con_tres_por_dos_cuenta_las_unidades_enteras_que_se_queda()
    {
        var liston = new Variante { UnidadBase = UnidadBase.Metro };
        var metro = new Presentacion { VarianteId = liston.Id, Nombre = "Metro", Factor = Cantidad.Unidades(1), EsBase = true };
        var tresPorDos = Regla(TipoPromocion.LlevaNPagaM, lleva: 3, paga: 2);
        var venta = new Venta
        {
            Serie = "A", SucursalId = Matriz,
            Promociones = new PromocionesDeLaVenta(_ => [tresPorDos], () => Hoy),
        };
        var linea = venta.AgregarProducto(new ProductoEnVenta(liston.Id, "Listón", Impuesto.Iva16, UnidadBase.Metro, true), metro,
            Cantidad.Unidades(3.5m), [new Precio { VarianteId = liston.Id, CantidadMinima = Cantidad.Unidades(0.001m), PrecioCentavos = 600 }]);
        venta.Pagar(1, [new CobroSolicitado(FormaPago.Efectivo, linea.ImporteCentavos)], Ahora);
        Assert.Equal(1500, linea.ImporteCentavos);
        var grupos = Grupos(venta, tresPorDos);

        var hechas = new List<Devolucion>();
        foreach (var parte in new[] { 1.0m, 0.5m, 2.0m })
        {
            var d = CalculoDevolucion.Armar(venta, [new(linea.Id, Cantidad.Unidades(parte))], Ids.Nuevo(), Ids.Nuevo(), Ids.Nuevo(),
                "Sobrante", Ahora, hechas, grupos);
            CalculoDevolucion.Aplicar(venta, d);
            hechas.Add(d);
        }

        // Quedan 2.5 m ($15.00 -> $0.00), luego 2.0 m ($12.00 -> $3.00), luego 0 m ($12.00).
        Assert.Equal([0L, 300L, 1200L], hechas.Select(d => d.TotalCentavos));
        Assert.Equal(1500, hechas.Sum(d => d.TotalCentavos));
    }

    [Fact]
    public void En_paquete_por_piezas_o_con_precio_propio_calcula_igual_que_al_cobrar()
    {
        var tresPorDos = Regla(TipoPromocion.LlevaNPagaM, lleva: 3, paga: 2);
        // Paquete de 2 piezas sin precio propio: 2 paquetes (4 piezas) en 3×2 pagan 3 piezas ($30.00).
        var par = new Presentacion { VarianteId = _cuaderno.Id, Nombre = "Par", Factor = Cantidad.Piezas(2) };
        var porPiezas = new Venta { Serie = "A", SucursalId = Matriz, Promociones = new PromocionesDeLaVenta(_ => [tresPorDos], () => Hoy) };
        var lineaPar = porPiezas.AgregarProducto(new ProductoEnVenta(_cuaderno.Id, "Cuaderno", Impuesto.Iva16, UnidadBase.Pieza, true), par,
            Cantidad.Piezas(2), [PorPieza(1000)]);
        porPiezas.Pagar(1, [new CobroSolicitado(FormaPago.Efectivo, lineaPar.ImporteCentavos)], Ahora);
        Assert.Equal(3000, lineaPar.ImporteCentavos);
        var gruposPar = Grupos(porPiezas, tresPorDos);
        Assert.Equal([1000L, 2000L], Devolver(porPiezas, gruposPar, 1, 1).Select(d => d.TotalCentavos));

        // Docena con precio propio ($120 vs $12 pieza): 4 docenas en 3×2 pagan $360; devolver 1 docena deja 3 ($240 -> $120, no $90),
        // devolver otra deja 2 ($240 -> $0.00), y devolver las últimas 2 regresa $240.
        var docena = new Presentacion { VarianteId = _cuaderno.Id, Nombre = "Docena", Factor = Cantidad.Piezas(12) };
        var precioDocena = new Precio { VarianteId = _cuaderno.Id, PresentacionId = docena.Id, CantidadMinima = Cantidad.Piezas(1), PrecioCentavos = 12000 };
        var conPropio = new Venta { Serie = "A", SucursalId = Matriz, Promociones = new PromocionesDeLaVenta(_ => [tresPorDos], () => Hoy) };
        var lineaDocena = conPropio.AgregarProducto(new ProductoEnVenta(_cuaderno.Id, "Cuaderno", Impuesto.Iva16, UnidadBase.Pieza, true), docena,
            Cantidad.Piezas(4), [PorPieza(1200), precioDocena]);
        conPropio.Pagar(2, [new CobroSolicitado(FormaPago.Efectivo, lineaDocena.ImporteCentavos)], Ahora);
        Assert.Equal(36000, lineaDocena.ImporteCentavos);
        Assert.Equal([12000L, 0L, 24000L], Devolver(conPropio, Grupos(conPropio, tresPorDos), 1, 1, 2).Select(d => d.TotalCentavos));

        // Paquete de 4 piezas a $40: en 3 paquetes (12 piezas), las dos maneras ahorran $40; no se sabe cuál se usó y va en proporción.
        var cuatro = new Presentacion { VarianteId = _cuaderno.Id, Nombre = "Paquete 4", Factor = Cantidad.Piezas(4) };
        var ambiguo = new Venta { Serie = "A", SucursalId = Matriz, Promociones = new PromocionesDeLaVenta(_ => [tresPorDos], () => Hoy) };
        var lineaCuatro = ambiguo.AgregarProducto(new ProductoEnVenta(_cuaderno.Id, "Cuaderno", Impuesto.Iva16, UnidadBase.Pieza, true), cuatro,
            Cantidad.Piezas(3), [PorPieza(1000)]);
        Assert.Null(PromocionPorGrupos.De(lineaCuatro, tresPorDos.Tipo, tresPorDos.Lleva, tresPorDos.Paga));
    }

    [Fact]
    public void Lleva_cuatro_paga_tres_con_descuento_a_mano_y_cancelacion_suman_lo_cobrado()
    {
        var cuatroPorTres = Regla(TipoPromocion.LlevaNPagaM, lleva: 4, paga: 3);
        var venta = new Venta { Serie = "A", SucursalId = Matriz, Promociones = new PromocionesDeLaVenta(_ => [cuatroPorTres], () => Hoy) };
        var linea = venta.AgregarProducto(new ProductoEnVenta(_cuaderno.Id, "Cuaderno", Impuesto.Iva16, UnidadBase.Pieza, true), _pieza,
            Cantidad.Piezas(4), [PorPieza(1000)]);
        venta.DescontarLinea(linea, null, 101, "Detalle");
        venta.Pagar(1, [new CobroSolicitado(FormaPago.Efectivo, linea.ImporteCentavos)], Ahora);
        Assert.Equal(2899, linea.ImporteCentavos);

        var hechas = Devolver(venta, Grupos(venta, cuatroPorTres), 1, 1, 1, 1);

        Assert.Equal(0, hechas[0].TotalCentavos);
        Assert.Equal(2899, hechas.Sum(d => d.TotalCentavos));

        var paraCancelar = Vendida(3, [PorPieza(1000)], Regla(TipoPromocion.LlevaNPagaM, lleva: 3, paga: 2));
        var cancelacion = CalculoDevolucion.ArmarCancelacion(paraCancelar, paraCancelar.TurnoId, Ids.Nuevo(), "Se equivocó", Ahora);
        Assert.Equal(2000, cancelacion.TotalCentavos);
    }

    [Fact]
    public void En_venta_fiada_lo_recalculado_baja_primero_la_cuenta_y_luego_el_efectivo()
    {
        var tresPorDos = Regla(TipoPromocion.LlevaNPagaM, lleva: 3, paga: 2);
        var venta = new Venta
        {
            Serie = "A", SucursalId = Matriz, ClienteId = Ids.Nuevo(),
            Promociones = new PromocionesDeLaVenta(_ => [tresPorDos], () => Hoy),
        };
        venta.AgregarProducto(new ProductoEnVenta(_cuaderno.Id, "Cuaderno", Impuesto.Iva16, UnidadBase.Pieza, true), _pieza, Cantidad.Piezas(3), [PorPieza(1000)]);
        venta.Pagar(1, [new CobroSolicitado(FormaPago.Credito, 1500), new CobroSolicitado(FormaPago.Efectivo, 500)], Ahora);

        var hechas = Devolver(venta, Grupos(venta, tresPorDos), 1, 1, 1);

        Assert.Equal([(0L, 0L, 0L), (1000L, 1000L, 0L), (1000L, 500L, 500L)],
            hechas.Select(d => (d.TotalCentavos, d.AlCreditoCentavos, d.ReembolsoEfectivoCentavos)));
    }
}
