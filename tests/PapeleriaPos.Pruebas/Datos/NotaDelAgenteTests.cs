using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Datos;
using PapeleriaPos.Impresiones;
using PapeleriaPos.Impresiones.Datos;

namespace PapeleriaPos.Pruebas.Datos;

/// <summary>
/// La nota de una impresión que no se pudo medir queda sin el mensaje de la excepción que manda un agente de antes (revisión del #287):
/// al registrarla y, una vez, en lo ya guardado, con lo que agregó el servidor después.
/// </summary>
public sealed class NotaDelAgenteTests : IAsyncLifetime
{
    private BaseEnMemoria _base = null!;

    public async Task InitializeAsync() => _base = await BaseEnMemoria.CrearAsync();

    public async Task DisposeAsync() => await _base.DisposeAsync();

    private const string Spool = @"Could not find file 'C:\Windows\System32\spool\PRINTERS\00012.SPL' (Tesis final.pdf). Try again.";

    [Theory]
    [InlineData("Página 3 estimada: " + Spool, "Página 3 estimada: no se pudo medir.")]
    [InlineData("No se pudo leer el contenido: " + Spool, "No se pudo leer el contenido.")]
    [InlineData("Página 3 estimada: " + Spool + " Póster 2x2: cada página sale en 4 hojas.",
        "Página 3 estimada: no se pudo medir. Póster 2x2: cada página sale en 4 hojas.")]
    [InlineData("No se pudo leer el contenido: " + Spool + " Papel cambiado en F2 (antes: Carta · Bond). Con 2 caras más que contó la impresora (tarjeta «Copias o celular» de las 10:00).",
        "No se pudo leer el contenido. Papel cambiado en F2 (antes: Carta · Bond). Con 2 caras más que contó la impresora (tarjeta «Copias o celular» de las 10:00).")]
    // Un mensaje con un documento que se llama como lo que agrega el servidor: de eso no se queda nada (revisión del #296).
    [InlineData(@"Página 3 estimada: Could not find file 'C:\spool\Tesis Póster final.pdf'.", "Página 3 estimada: no se pudo medir.")]
    [InlineData(@"No se pudo leer el contenido: Access to 'C:\spool\Papel cambiado en F2 (antes: nada).pdf' is denied.", "No se pudo leer el contenido.")]
    [InlineData(@"No se pudo leer el contenido: Access to 'C:\spool\Papel cambiado en F2 (antes: nada).pdf' is denied. Póster 2x2: cada página sale en 4 hojas.",
        "No se pudo leer el contenido. Póster 2x2: cada página sale en 4 hojas.")]
    [InlineData("Página 1 estimada: Mi Póster 2x2: cada página sale en 4 hojas. de la tienda.pdf", "Página 1 estimada: no se pudo medir.")]
    [InlineData("Página 1 estimada: x La caja dijo que salió de la impresora 7, que no existe en la sucursal: se anotó en la 1 (WF-6590).",
        "Página 1 estimada: no se pudo medir. La caja dijo que salió de la impresora 7, que no existe en la sucursal: se anotó en la 1 (WF-6590).")]
    // El mínimo por página (#283) se queda; dentro del mensaje, no.
    [InlineData("Página 2 estimada: " + Spool + " Póster 2x2: cada página sale en 4 hojas. Mínimo por página: 3 × $2.00.",
        "Página 2 estimada: no se pudo medir. Póster 2x2: cada página sale en 4 hojas. Mínimo por página: 3 × $2.00.")]
    [InlineData(@"Página 2 estimada: Could not find 'C:\spool\Mínimo por página: 3 × $2.00. tesis.pdf'.", "Página 2 estimada: no se pudo medir.")]
    // Las de un agente de ahora y las demás, igual.
    [InlineData("Página 3 estimada: no se pudo medir (IOException).", "Página 3 estimada: no se pudo medir (IOException).")]
    [InlineData("No se pudo leer el contenido (IOException).", "No se pudo leer el contenido (IOException).")]
    [InlineData("Se midieron 50 páginas; el resto usa el promedio.", "Se midieron 50 páginas; el resto usa el promedio.")]
    [InlineData(null, null)]
    public void Queda_sin_el_mensaje_y_con_lo_que_agrego_el_servidor(string? nota, string? queda) =>
        Assert.Equal(queda, NotaDelAgente.SinElMensajeDelError(nota));

    [Fact]
    public async Task Lo_guardado_se_limpia_una_vez()
    {
        TrabajoImpresion Trabajo(string? nota) => new()
        {
            SucursalId = Guid.NewGuid(), CajaId = Guid.NewGuid(), Pc = "CAJA1", Cola = "Cola", Documento = "Tesis final.pdf", Nota = nota,
            ImpresoUtc = new DateTime(2026, 11, 30, 18, 0, 0, DateTimeKind.Utc), Tamano = "Carta", TipoPapel = "Bond", Calidad = "Normal", DetalleJson = "{}",
        };
        var (vieja, deAhora, sinNota) = (Trabajo("Página 2 estimada: " + Spool), Trabajo("Página 2 estimada: no se pudo medir (IOException)."), Trabajo(null));
        await using (var db = _base.Contexto())
        {
            await db.Database.ExecuteSqlRawAsync("PRAGMA foreign_keys = OFF");
            db.AddRange(vieja, deAhora, sinNota);
            await db.SaveChangesAsync();
            await db.Secuencias.Where(s => s.Nombre == "limpieza:nota-del-agente").ExecuteDeleteAsync();
        }

        await using (var db = _base.Contexto())
        {
            Assert.Equal(1, await SinNombreDeDocumento.LimpiarLasNotasAsync(db));
            Assert.Equal(0, await SinNombreDeDocumento.LimpiarLasNotasAsync(db));
        }

        await using (var db = _base.Contexto())
        {
            var notas = await db.Set<TrabajoImpresion>().ToDictionaryAsync(t => t.Id, t => t.Nota);
            Assert.Equal("Página 2 estimada: no se pudo medir.", notas[vieja.Id]);
            Assert.Equal(deAhora.Nota, notas[deAhora.Id]);
            Assert.Null(notas[sinNota.Id]);
        }
    }
}
