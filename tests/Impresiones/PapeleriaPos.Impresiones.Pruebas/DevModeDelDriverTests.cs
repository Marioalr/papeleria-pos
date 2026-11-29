using System.Buffers.Binary;
using System.Text;
using PapeleriaPos.Impresiones.Medicion;

namespace PapeleriaPos.Impresiones.Pruebas;

/// <summary>
/// Leer y comparar lo que regresa el cuadro del driver (2026-11-29; docs/propuestas/cotizar-con-el-driver.md): los campos públicos de un DEVMODE,
/// los tramos privados que cambian (donde Epson guardaría el póster), los renglones del PrintTicket y poner lo ya elegido antes de abrirlo.
/// </summary>
public sealed class DevModeDelDriverTests
{
    /// <summary>Un DEVMODEW de 220 bytes públicos y 16 privados, como lo daría un driver.</summary>
    private static byte[] DevMode(short copias = 1, short color = 2, short dobleCara = 1, int nup = 1, byte privado = 0)
    {
        var dm = new byte[220 + 16];
        Encoding.Unicode.GetBytes("EPSON WF-6590 Series").CopyTo(dm, 0);
        BinaryPrimitives.WriteUInt16LittleEndian(dm.AsSpan(68), 220);
        BinaryPrimitives.WriteUInt16LittleEndian(dm.AsSpan(70), 16);
        BinaryPrimitives.WriteInt16LittleEndian(dm.AsSpan(78), 1);
        BinaryPrimitives.WriteInt16LittleEndian(dm.AsSpan(86), copias);
        BinaryPrimitives.WriteInt16LittleEndian(dm.AsSpan(92), color);
        BinaryPrimitives.WriteInt16LittleEndian(dm.AsSpan(94), dobleCara);
        BinaryPrimitives.WriteInt32LittleEndian(dm.AsSpan(180), nup);
        dm[220 + 5] = privado;
        return dm;
    }

    [Fact]
    public void Lee_lo_publico_y_separa_lo_privado()
    {
        var p = DevModeDelDriver.LeerPublico(DevMode(copias: 3, nup: 4))!;
        Assert.Equal(("EPSON WF-6590 Series", 1, 3, 2, 1, 4, 220, 16), (p.Dispositivo, p.Tamano, p.Copias, p.Color, p.DobleCara, p.PaginasPorHoja,
            p.TamanoPublico, p.TamanoPrivado));
        Assert.Equal(16, DevModeDelDriver.Privada(DevMode()).Length);
        Assert.Null(DevModeDelDriver.LeerPublico(new byte[10]));
    }

    [Fact]
    public void Dice_que_cambio_en_lo_publico_y_en_que_bytes_privados()
    {
        var cambios = DevModeDelDriver.Diferencias(DevMode(), DevMode(dobleCara: 2, privado: 0x09));
        Assert.Contains("Doble cara (1 no, 2 y 3 sí): 1 → 2", cambios);
        // El póster 3×3, por ejemplo, en el byte 5 de la parte privada.
        Assert.Contains("privado 0x0005–0x0005: 00 → 09", cambios);
        Assert.Empty(DevModeDelDriver.Diferencias(DevMode(), DevMode()));
    }

    [Fact]
    public void Del_PrintTicket_dice_los_renglones_que_cambiaron()
    {
        var antes = "<psf:Feature name=\"psk:JobNUpAllDocumentsContiguously\">\n<psf:Option name=\"psk:OnePage\"/>\n</psf:Feature>";
        var despues = "<psf:Feature name=\"psk:JobNUpAllDocumentsContiguously\">\n<psf:Option name=\"ns0000:Poster3x3\"/>\n</psf:Feature>";
        Assert.Equal(["- <psf:Option name=\"psk:OnePage\"/>", "+ <psf:Option name=\"ns0000:Poster3x3\"/>"], DevModeDelDriver.DiferenciasDelTicket(antes, despues));
    }

    [Fact]
    public void Pone_lo_ya_elegido_sin_tocar_lo_privado()
    {
        var antes = DevMode(privado: 0x07);
        var puesto = DevModeConCampos.Poner(antes, copias: 5, color: false, dobleCara: true, tamano: PaperSize.Oficio);
        var p = DevModeDelDriver.LeerPublico(puesto)!;
        Assert.Equal((5, 1, 2, 5), (p.Copias, p.Color, p.DobleCara, p.Tamano));
        Assert.Equal(DevModeDelDriver.Privada(antes), DevModeDelDriver.Privada(puesto));
        // Dice qué campos trae (dmFields): copias, color, doble cara y tamaño.
        Assert.Equal(0x100 | 0x800 | 0x1000 | 0x2, BinaryPrimitives.ReadInt32LittleEndian(puesto.AsSpan(72)) & (0x100 | 0x800 | 0x1000 | 0x2));
        // El largo, el ancho y la forma de antes ya no mandan sobre el tamaño (revisión del PR #249).
        var conForma = (byte[])antes.Clone();
        BinaryPrimitives.WriteInt32LittleEndian(conForma.AsSpan(72), 0x4 | 0x8 | 0x10000);
        Assert.Equal(0, BinaryPrimitives.ReadInt32LittleEndian(DevModeConCampos.Poner(conForma, tamano: PaperSize.Carta).AsSpan(72)) & (0x4 | 0x8 | 0x10000));
        // El de antes no cambia.
        Assert.Equal(1, DevModeDelDriver.LeerPublico(antes)!.Copias);
    }
}
