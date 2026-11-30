using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Datos;
using PapeleriaPos.Impresiones;

namespace PapeleriaPos.Pruebas.Datos;

/// <summary>
/// Las impresiones en la bandeja (dueño, 2026-11-30): el nombre del documento del cliente no sube y un cambio que solo lo toque
/// no marca la fila; todo lo demás sí sube. En el central se llamará «Impresión N», con el consecutivo del día que se guarda al registrarla (paso 3b).
/// </summary>
public partial class BandejaDelCentralTests
{
    [Theory]
    [InlineData("TrabajosImpresion")]
    [InlineData("HistorialControlPrint")]
    [InlineData("TrabajosControlPrintCobrados")]
    [InlineData("CotizacionesImpresion")]
    public async Task El_nombre_del_documento_no_sube_ni_marca_la_fila(string tabla)
    {
        await using var db = _base.Contexto();
        var entidad = db.Model.GetEntityTypes().Single(e => e.GetTableName() == tabla);
        Assert.False(LoQueSubeAlCentral.Sube(entidad.ClrType, "Documento"));

        // El cambio solo mira lo que sube: renombrar el documento no lo dispara.
        var cambio = BandejaDelCentral.Disparadores(db.Model)[$"{BandejaDelCentral.Prefijo}{tabla}_cambio"];
        Assert.DoesNotContain("\"Documento\"", cambio);
    }

    [Fact]
    public async Task De_una_impresion_sube_todo_lo_demas()
    {
        await using var db = _base.Contexto();
        var cambio = BandejaDelCentral.Disparadores(db.Model)[$"{BandejaDelCentral.Prefijo}TrabajosImpresion_cambio"];
        foreach (var columna in new[]
                 {
                     nameof(TrabajoImpresion.Cobro), nameof(TrabajoImpresion.CobroUtc), nameof(TrabajoImpresion.ImpresoUtc),
                     nameof(TrabajoImpresion.EnviadoUtc), nameof(TrabajoImpresion.Hojas), nameof(TrabajoImpresion.Caras),
                     nameof(TrabajoImpresion.TintaC), nameof(TrabajoImpresion.TintaM), nameof(TrabajoImpresion.TintaY),
                     nameof(TrabajoImpresion.TintaK), nameof(TrabajoImpresion.CostoCentavos), nameof(TrabajoImpresion.PrecioCentavos),
                     nameof(TrabajoImpresion.UsuarioWindows), nameof(TrabajoImpresion.Pc),
                 })
            Assert.Contains($"\"{columna}\"", cambio);
    }
}
