using PapeleriaPos.Datos.Documentos;
using PapeleriaPos.Nucleo.Contratos;

namespace PapeleriaPos.Pruebas.Datos;

/// <summary>
/// Un cargo que el proveedor agrega a su factura como un concepto aparte, un porcentaje de su costo, que se reparte en el costo de los
/// productos y que en las promociones no viene (dueño, 2026-12-03). Con facturas ficticias de la misma forma que la real (un concepto de
/// servicio, E48, con su propio IVA) y un cargo inventado: el nombre de verdad va en la configuración de la PC, no aquí.
/// </summary>
public class CargosQueSeRepartenTests
{
    private const string NombreDelCargo = "CUOTA DE SURTIDO";

    private static readonly CargoQueSeReparte[] Configurado = [new() { Concepto = NombreDelCargo, Porcentaje = 1.5m }];

    /// <summary>El cargo como lo trae la factura: un servicio con su IVA.</summary>
    private static ConceptoDePrueba Cargo(decimal importe, decimal descuento = 0, string descripcion = NombreDelCargo) =>
        new("00000000", descripcion, 1, importe, Descuento: descuento, Unidad: "Unidad de servicio", ClaveUnidad: "E48", ClaveProdServ: "80141600");

    private static IReadOnlyList<LineaLeida> Leer(params ConceptoDePrueba[] conceptos) =>
        LectorDocumentos.Leer(CfdiDePrueba.Factura(Guid.NewGuid().ToString(), conceptos)).Lineas;

    private static readonly ConceptoDePrueba[] Productos =
    [
        new("10000001", "LAPIZ AMARILLO DEL 2 C/12", 20, 50m),
        new("10000002", "GOMA BLANCA MIGAJON", 10, 50m),
        new("10000003", "FOLDER CARTA AZUL C/100", 1, 250.50m),
    ];

    [Fact]
    public void Con_el_cargo_cada_costo_sube_su_porcentaje_y_lo_repartido_es_lo_que_cobra()
    {
        // 1.5 % de $1,750.50 = $26.26, más su IVA ($4.20): $30.46.
        var leidas = Leer([.. Productos, Cargo(26.26m)]);

        var (lineas, cargo) = CargosQueSeReparten.Repartir(leidas, Configurado);

        // El cargo no es un renglón: quedan los tres productos, con su parte en el importe.
        Assert.Equal(["LAPIZ AMARILLO DEL 2 C/12", "GOMA BLANCA MIGAJON", "FOLDER CARTA AZUL C/100"], lineas.Select(l => l.Descripcion));
        Assert.Equal(new CargoRepartidoDto(NombreDelCargo, 3046, 3, 1.5001m, 1.5m), cargo);
        Assert.Equal(leidas.Sum(l => l.ImporteCentavos), lineas.Sum(l => l.ImporteCentavos));
        // Cada parte hacia abajo; el centavo que sobra, al que más cobra (el primero).
        Assert.Equal([116000 + 1740 + 1, 58000 + 870, 29058 + 435], lineas.Select(l => l.ImporteCentavos));
        // Es el 1.5 % de cada costo, con un centavo de redondeo.
        Assert.All(lineas.Zip(leidas), x => Assert.InRange(x.First.ImporteCentavos - x.Second.ImporteCentavos * 1.015m, -1, 2));
        Assert.Equal("«CUOTA DE SURTIDO»: se repartieron $30.46 entre 3 productos (1.5 % de su costo); ya está en el importe de cada renglón.", cargo!.Linea());
        Assert.Null(cargo.Aviso());
    }

    [Fact]
    public void Sin_el_cargo_como_en_una_promocion_no_se_suma_nada()
    {
        var leidas = Leer(Productos);

        var (lineas, cargo) = CargosQueSeReparten.Repartir(leidas, Configurado);

        Assert.Null(cargo);
        Assert.Equal(leidas, lineas);
    }

    [Fact]
    public void Con_el_cargo_en_cero_no_se_suma_nada_y_se_dice()
    {
        // El cargo viene, pero con su descuento completo.
        var leidas = Leer([.. Productos, Cargo(26.26m, descuento: 26.26m)]);

        var (lineas, cargo) = CargosQueSeReparten.Repartir(leidas, Configurado);

        Assert.Equal(leidas.Take(3), lineas);
        Assert.Equal((0L, 0), (cargo!.ImporteCentavos!.Value, cargo.Productos));
        Assert.Equal("«CUOTA DE SURTIDO» viene sin importe: no se sumó nada al costo de los productos.", cargo.Linea());
        Assert.Null(cargo.Aviso());
        // Quien no ve los costos no sabe si venía en cero.
        Assert.Equal("«CUOTA DE SURTIDO»: no se sumó nada al costo de los productos.", (cargo with { ImporteCentavos = null }).Linea());
    }

    [Fact]
    public void Un_cargo_que_no_es_el_de_siempre_se_reparte_igual_y_avisa()
    {
        // El 3.5 % de $1,750.50 = $61.27.
        var leidas = Leer([.. Productos, Cargo(61.27m)]);

        var (lineas, cargo) = CargosQueSeReparten.Repartir(leidas, Configurado);

        Assert.Equal(leidas.Sum(l => l.ImporteCentavos), lineas.Sum(l => l.ImporteCentavos));
        Assert.Equal("3.5", CargoRepartidoDto.Por(cargo!.Porcentaje));
        Assert.Equal("«CUOTA DE SURTIDO» es el 3.5 % del costo de los productos y suele ser el 1.5 %: revísalo con el proveedor. Ya se repartió lo que "
            + "cobra la factura; puedes recibirla.", cargo.Aviso());
        Assert.Equal($"{cargo.Linea()} {cargo.Aviso()}", cargo.Completo());
        // Sin el porcentaje de siempre en la configuración, no se revisa.
        Assert.Null(CargosQueSeReparten.Repartir(leidas, [new CargoQueSeReparte { Concepto = NombreDelCargo }]).Cargo!.Aviso());
    }

    [Theory]
    [InlineData(0.01)]
    [InlineData(0.05)]
    [InlineData(0.57)]
    [InlineData(13.13)]
    [InlineData(999.99)]
    public void El_redondeo_no_pierde_ni_duplica_centavos(double cargo)
    {
        // Siete renglones con importes que no se dejan partir parejo.
        ConceptoDePrueba[] productos = [.. Enumerable.Range(1, 7).Select(i => new ConceptoDePrueba($"2000000{i}", $"PRODUCTO {i}", 1, 1.01m * i))];
        var leidas = Leer([.. productos, Cargo((decimal)cargo)]);
        var importe = leidas[^1].ImporteCentavos;

        var (lineas, repartido) = CargosQueSeReparten.Repartir(leidas, Configurado);

        var partes = lineas.Zip(leidas, (despues, antes) => despues.ImporteCentavos - antes.ImporteCentavos).ToList();
        Assert.Equal(importe, partes.Sum());
        Assert.Equal(7, repartido!.Productos);
        Assert.All(partes, p => Assert.True(p >= 0));
        // Cada uno, su parte hacia abajo; lo que sobra (menos de un centavo por renglón), al que más cobra: el último.
        var pesoTotal = leidas.Take(7).Sum(l => l.BaseCentavos!.Value);
        for (var i = 0; i < 6; i++)
            Assert.Equal(importe * leidas[i].BaseCentavos!.Value / pesoTotal, partes[i]);
        Assert.InRange(partes[6] - importe * leidas[6].BaseCentavos!.Value / (decimal)pesoTotal, 0, 7);
    }

    [Fact]
    public void Se_reparte_sobre_lo_que_cobra_cada_uno_sin_impuestos()
    {
        // Dos de $100.00, uno con IVA y otro sin: el cargo (1.5 % de $200 = $3.00, más su IVA = $3.48) se reparte por mitad. El que no
        // lleva IVA también paga el IVA del cargo: repartirlo con el IVA de cada uno le tocaría menos.
        var leidas = Leer(new("30000001", "CUADERNO PROFESIONAL", 1, 100m), new("30000002", "LIBRO DE LECTURA", 1, 100m, Iva: 0), Cargo(3m));

        var (lineas, cargo) = CargosQueSeReparten.Repartir(leidas, Configurado);

        Assert.Equal([11600 + 174, 10000 + 174], lineas.Select(l => l.ImporteCentavos));
        Assert.Equal((348L, 1.5000m), (cargo!.ImporteCentavos!.Value, cargo.Porcentaje));
    }

    [Fact]
    public void Dos_cargos_configurados_distintos_se_reparten_juntos_y_la_linea_los_nombra_a_los_dos()
    {
        // No se espera (hoy hay uno), pero si pasa no se dice solo el primero: el 1.5 % y el 1 % de $1,750.50 ($26.26 y $17.51, sin IVA).
        CargoQueSeReparte[] dos = [.. Configurado, new() { Concepto = "CUOTA DE EXHIBICION", Porcentaje = 1 }];
        var leidas = Leer([.. Productos, Cargo(26.26m), Cargo(17.51m, descripcion: "CUOTA DE EXHIBICION")]);

        var (lineas, cargo) = CargosQueSeReparten.Repartir(leidas, dos);

        Assert.Equal(3, lineas.Count);
        Assert.Equal(leidas.Sum(l => l.ImporteCentavos), lineas.Sum(l => l.ImporteCentavos));
        Assert.Equal((leidas[3].ImporteCentavos + leidas[4].ImporteCentavos, 3, (decimal?)2.5m), (cargo!.ImporteCentavos!.Value, cargo.Productos, cargo.Esperado));
        Assert.Equal("2.5", CargoRepartidoDto.Por(cargo.Porcentaje));
        Assert.StartsWith("«CUOTA DE SURTIDO» y «CUOTA DE EXHIBICION»: se repartieron $", cargo.Linea());
        Assert.Null(cargo.Aviso());
        // Si a uno le falta el porcentaje de siempre, no se revisa.
        Assert.Null(CargosQueSeReparten.Repartir(leidas, [.. Configurado, new() { Concepto = "CUOTA DE EXHIBICION" }]).Cargo!.Esperado);
    }

    [Fact]
    public void La_factura_de_otro_proveedor_no_cambia()
    {
        // Su flete es un servicio y no es el cargo configurado: no se toma, como siempre.
        var leidas = Leer([.. Productos, new("40000001", "FLETE", 1, 87.50m, Unidad: "Unidad de servicio", ClaveUnidad: "E48", ClaveProdServ: "78101800")]);

        var (lineas, cargo) = CargosQueSeReparten.Repartir(leidas, Configurado);

        Assert.Null(cargo);
        Assert.Same(leidas, lineas);
        Assert.True(lineas[^1].Servicio);
        // Sin nada configurado, igual.
        Assert.Same(leidas, CargosQueSeReparten.Repartir(leidas, []).Lineas);
        Assert.Same(leidas, CargosQueSeReparten.Repartir(leidas, null).Lineas);
    }

    [Fact]
    public void El_concepto_se_reconoce_sin_importar_mayusculas_acentos_ni_espacios_pero_completo()
    {
        var leidas = Leer([.. Productos, Cargo(26.26m, descripcion: "Cuota de  surtído")]);

        Assert.Equal(3, CargosQueSeReparten.Repartir(leidas, Configurado).Cargo!.Productos);
        // Solo una parte del nombre no es el cargo.
        Assert.Null(CargosQueSeReparten.Repartir(leidas, [new CargoQueSeReparte { Concepto = "CUOTA" }]).Cargo);
    }

    [Fact]
    public void Lo_repartido_se_guarda_con_los_avisos_del_documento_y_se_vuelve_a_leer()
    {
        var cargo = new CargoRepartidoDto(NombreDelCargo, 3046, 3, 3.5m, 1.5m);
        var guardados = string.Join('\n', CargosQueSeReparten.ParaGuardar(cargo), "Se dio de alta el proveedor «X».");

        var (avisos, leido) = CargosQueSeReparten.Separar(guardados);
        Assert.Equal(["Se dio de alta el proveedor «X»."], avisos);
        Assert.Equal(cargo, leido);
        // Como texto (en «Compras y notas»): lo repartido primero, con su aviso.
        Assert.Equal([cargo.Linea(), cargo.Aviso()!, "Se dio de alta el proveedor «X»."], CargosQueSeReparten.ComoTexto(guardados));
        // Uno dañado no tumba la factura ni sale como aviso; sin avisos, nada.
        var (sinAvisos, dañado) = CargosQueSeReparten.Separar("[cargo repartido] {no");
        Assert.Empty(sinAvisos);
        Assert.Null(dañado);
        Assert.Empty(CargosQueSeReparten.ComoTexto(null));
    }

    [Fact]
    public void Quien_no_ve_los_costos_lo_ve_sin_el_importe()
    {
        Assert.Equal("«CUOTA DE SURTIDO» se repartió entre 12 productos (1.5 % de su costo).",
            new CargoRepartidoDto(NombreDelCargo, null, 12, 1.4996m, 1.5m).Linea());
        Assert.Equal("«CUOTA DE SURTIDO»: se repartieron $2,384.65 en 1 producto (1.5 % de su costo); ya está en el importe de cada renglón.",
            new CargoRepartidoDto(NombreDelCargo, 238465, 1, 1.5m, 1.5m).Linea());
    }
}
