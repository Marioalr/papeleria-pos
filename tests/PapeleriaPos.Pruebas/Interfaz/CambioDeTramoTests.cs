using PapeleriaPos.Impresiones.Contratos;
using PapeleriaPos.Interfaz.Componentes;

namespace PapeleriaPos.Pruebas.Interfaz;

/// <summary>
/// La pantalla del margen por tramos dice en pesos dónde cae cada cambio de tramo y el trecho parejo que deja «nunca baja» (2026-11-30, por
/// revisar con el dueño: le preocupa un salto entre $15 y $50).
/// </summary>
public sealed class CambioDeTramoTests
{
    [Fact]
    public void Dice_cuanto_cobra_al_cambiar_y_hasta_donde_se_queda_parejo()
    {
        // Los de fábrica: de $100 de costo pasa de 100 % a 80 %: cobra $200 parejo hasta $111.11 de costo.
        List<TramoMargenDto> tramos = [new(0, 100), new(100, 80), new(500, 60), new(1000, 50)];
        Assert.Null(ConfiguracionImpresora.CambioDeTramo(tramos, 0, porTrabajo: true));
        var (texto, enRango) = ConfiguracionImpresora.CambioDeTramo(tramos, 1, porTrabajo: true)!.Value;
        Assert.Equal(("Cobra $200.00 parejo hasta un costo de $111.11", false), (texto, enRango));

        // Uno que cae entre $15 y $50: se marca.
        List<TramoMargenDto> baratos = [new(0, 100), new(10, 80)];
        Assert.Equal(("Cobra $20.00 parejo hasta un costo de $11.11", true), ConfiguracionImpresora.CambioDeTramo(baratos, 1, porTrabajo: true));

        // Por hoja, dice «por hoja» y no se marca (el rango es del trabajo). Si el margen sube, nada.
        Assert.Equal("Cobra $4.00 por hoja parejo hasta un costo de $2.22 por hoja",
            ConfiguracionImpresora.CambioDeTramo([new(0, 100), new(2, 80)], 1, porTrabajo: false)!.Value.Texto);
        Assert.Null(ConfiguracionImpresora.CambioDeTramo([new(0, 50), new(100, 80)], 1, porTrabajo: true));
    }
}
