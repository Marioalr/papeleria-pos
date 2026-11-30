using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Datos;
using PapeleriaPos.Impresiones;

namespace PapeleriaPos.Pruebas.Datos;

/// <summary>
/// Las impresiones en la bandeja (dueño, 2026-11-30): el nombre del documento del cliente no sube y un cambio que solo lo toque
/// no marca la fila; todo lo demás sí sube; en el central se llama «Impresión N», con un número que sale del orden del día.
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

    [Fact]
    public void Impresion_N_se_cuenta_por_sucursal_y_dia_de_Mexico_en_el_orden_de_su_hora()
    {
        var (matriz, otra) = (Guid.NewGuid(), Guid.NewGuid());
        // 2026-11-30 a las 23:30 de México es el 1 de diciembre a las 05:30 UTC: cuenta en el 30.
        var noche = new DateTime(2026, 12, 1, 5, 30, 0, DateTimeKind.Utc);
        var manana = new DateTime(2026, 11, 30, 15, 0, 0, DateTimeKind.Utc);
        var siguiente = new DateTime(2026, 12, 1, 15, 0, 0, DateTimeKind.Utc);
        (string, Guid, DateTime)[] filas =
        [
            ("C", matriz, noche), ("B", matriz, manana), ("A", matriz, manana), ("D", otra, manana), ("E", matriz, siguiente),
        ];

        var numeros = ImpresionDelDia.Numerar(filas);

        // A la misma hora, por la llave; la de la noche es la tercera del 30; la otra sucursal y el día siguiente empiezan en 1.
        Assert.Equal([("A", 1), ("B", 2), ("C", 3), ("D", 1), ("E", 1)], numeros.OrderBy(n => n.Key).Select(n => (n.Key, n.Value)));
        // Estable: el mismo número aunque las filas lleguen en otro orden.
        Assert.Equal(numeros, ImpresionDelDia.Numerar(filas.Reverse()));
        Assert.Equal("Impresión 3", ImpresionDelDia.Nombre(numeros["C"]));
    }
}
