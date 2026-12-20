using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using PapeleriaPos.Impresiones;
using PapeleriaPos.Impresiones.Contratos;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Interfaz.Componentes;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Ventas;

namespace PapeleriaPos.Pruebas.Interfaz;

/// <summary>Pruebas de la ola 3 · 3A después (A1-07, A2-06).</summary>
public sealed class VentaYTeclado3ADespuesTests
{
    private static ImpresionPorCobrarDto Impresion(string documento, ServicioDeImpresionDto? servicio = null) =>
        new(Guid.NewGuid(), documento, "CAJA1", DateTime.Now, 5, 1, false, "Carta", 500, null, null, null, Servicio: servicio);

    [Fact]
    public void NombresCortos_en_la_linea_de_impresiones_conserva_el_titulo_y_lista_los_documentos()
    {
        var uno = Impresion("tarea_historia.pdf");
        var dos = Impresion(@"C:\Users\demo\receta_medica_muy_larga_para_un_renglon.docx");
        var tres = Impresion("croquis.png");
        var cuatro = Impresion("portada.pdf");

        var venta = new Venta { TurnoId = Guid.NewGuid(), Serie = "A" };
        ImpresionesDelTicket.Fijar(venta, [uno, dos, tres], [], _ => null);
        var linea = venta.Lineas[0];

        Assert.Equal("Impresiones (3)", ImpresionesDelTicket.Renglon(linea, [uno, dos, tres], []));
        Assert.Equal("tarea_historia, receta_medica_muy_lar…, croquis", ImpresionesDelTicket.NombresCortos(linea, [uno, dos, tres], []));
        Assert.Equal("tarea_historia, receta_medica_muy_lar…, croquis y 1 más", ImpresionesDelTicket.NombresCortos(linea, [uno, dos, tres, cuatro], []));
    }

    [Fact]
    public void NombresCortos_omite_los_servicios_con_su_propia_linea_y_lineas_de_producto()
    {
        var recibo = Impresion("recibo_cfe.pdf", servicio: new ServicioDeImpresionDto(Guid.NewGuid(), "recibo-cfe", "Recibo de CFE", null, 2000, 300, 1));
        var suelta = Impresion("apunte.pdf");
        var producto = new ProductoDelServicio("Recibo de luz", new ImpresionesComoProducto(Guid.NewGuid(), Guid.NewGuid(), UnidadBase.Pieza, 2500), false);

        var venta = new Venta { TurnoId = Guid.NewGuid(), Serie = "A" };
        ImpresionesDelTicket.Fijar(venta, [recibo, suelta], [], c => c == "RECIBO" ? producto : null);
        venta.AgregarArticuloComun("Cuaderno", 1000, Cantidad.Piezas(1));

        var lineaImpresiones = venta.Lineas.Single(l => l.EsImpresiones);
        var lineaProducto = venta.Lineas.Single(l => !l.EsDeImpresiones);

        Assert.Equal("apunte", ImpresionesDelTicket.NombresCortos(lineaImpresiones, [recibo, suelta], [], ["recibo-cfe"]));
        Assert.Null(ImpresionesDelTicket.NombresCortos(lineaProducto, [suelta], []));
    }

    [Fact]
    public async Task Ventana_modal_declara_dialogo_modal_para_contener_el_foco()
    {
        using var servicios = new ServiceCollection().BuildServiceProvider();
        await using var pantalla = new PantallaSinNavegador(servicios);
        await pantalla.AbrirAsync<Ventana>(new Dictionary<string, object?>
        {
            [nameof(Ventana.Titulo)] = "Confirmar",
            [nameof(Ventana.ChildContent)] = (RenderFragment)(b => b.AddContent(0, "Contenido")),
        });
        Assert.Empty(pantalla.Errores);

        var (texto, elementos) = await pantalla.LeerAsync();
        var fondo = elementos.FirstOrDefault(e => e.Etiqueta == "div" && e.Clase == "fondo-ventana");
        Assert.NotNull(fondo);
        Assert.Equal("dialog", fondo.Atributos.GetValueOrDefault("role")?.ToString());
        Assert.Equal("true", fondo.Atributos.GetValueOrDefault("aria-modal")?.ToString());
        Assert.Equal("Confirmar", fondo.Atributos.GetValueOrDefault("aria-label")?.ToString());
    }
}
