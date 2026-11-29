using System.Buffers.Binary;
using PapeleriaPos.Herramientas.Impresoras;

namespace PapeleriaPos.Pruebas.Herramientas;

/// <summary>
/// diagnosticar-driver (2026-11-29): guarda lo de la cola y cada opción que se elige en el cuadro del driver (aquí, uno falso), y dice qué cambió
/// contra lo de la cola. Una opción cancelada no se guarda.
/// </summary>
public sealed class DiagnosticoDelDriverTests
{
    private static byte[] DevMode(byte privado)
    {
        var dm = new byte[220 + 8];
        BinaryPrimitives.WriteUInt16LittleEndian(dm.AsSpan(68), 220);
        BinaryPrimitives.WriteUInt16LittleEndian(dm.AsSpan(70), 8);
        BinaryPrimitives.WriteInt16LittleEndian(dm.AsSpan(86), 1);
        dm[220 + 2] = privado;
        return dm;
    }

    [Fact]
    public async Task Guarda_cada_opcion_y_dice_que_cambio()
    {
        var carpeta = Path.Combine(Path.GetTempPath(), "driver-" + Guid.NewGuid().ToString("N"));
        var elecciones = new Queue<byte[]?>([DevMode(0x09), null]);
        var renglones = new Queue<string?>(["poster 3x3", "cancelada", "salir"]);
        var salida = new StringWriter();
        var d = new DiagnosticoDelDriver("WF-6590 de prueba", carpeta, salida, _ => elecciones.Dequeue(), dm => dm[222] == 9 ? "<x>\n<p>Poster</p>" : "<x>",
            () => DevMode(0));
        try
        {
            await d.EjecutarAsync(_ => Task.FromResult(renglones.Dequeue()));

            Assert.Equal(["como está la cola", "poster 3x3"], d.Medidas.Select(m => m.Nombre));
            Assert.Contains("Se canceló: no se guardó nada.", salida.ToString());
            var resumen = await File.ReadAllTextAsync(Path.Combine(carpeta, "resumen.md"));
            Assert.Contains("## poster 3x3", resumen);
            Assert.Contains("privado 0x0002–0x0002: 00 → 09", resumen);
            Assert.Contains("ticket + <p>Poster</p>", resumen);
            Assert.True(File.Exists(Path.Combine(carpeta, "02-poster-3x3.devmode")));
        }
        finally
        {
            Directory.Delete(carpeta, recursive: true);
        }
    }
}
