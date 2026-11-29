using System.Buffers.Binary;
using System.Text;

namespace PapeleriaPos.Impresiones.Medicion;

/// <summary>
/// Lo que regresa el cuadro del driver (sus «Preferencias de impresión», 2026-11-29; docs/propuestas/cotizar-con-el-driver.md): el DEVMODE de
/// Windows, con su parte pública (tamaño, copias, color, doble cara, páginas por hoja…) y la privada del driver (lo de Epson, como el póster),
/// que va después de la pública y no se documenta. Aquí solo se lee y se compara: no depende de Windows.
/// </summary>
public static class DevModeDelDriver
{
    /// <summary>Lo público de un DEVMODEW (sus campos de impresora).</summary>
    public sealed record Publico(string Dispositivo, int Tamano, int Largo, int Ancho, int Copias, int Calidad, int Color, int DobleCara,
        string Forma, int PaginasPorHoja, int TipoDePapel, int Orientacion, int Escala, int TamanoPublico, int TamanoPrivado);

    // Los lugares de DEVMODEW (wingdi.h): 32 caracteres de nombre, y luego cada campo.
    private const int Nombre = 0, Size = 68, DriverExtra = 70, Orientacion = 76, PaperSize = 78, PaperLength = 80, PaperWidth = 82, Scale = 84,
        Copies = 86, PrintQuality = 90, ColorCampo = 92, Duplex = 94, FormName = 102, Nup = 180, MediaType = 196;

    /// <summary>Los campos públicos (vacío si no alcanza a ser un DEVMODE).</summary>
    public static Publico? LeerPublico(byte[] dm)
    {
        if (dm.Length < 72)
            return null;
        short S(int at) => dm.Length >= at + 2 ? BinaryPrimitives.ReadInt16LittleEndian(dm.AsSpan(at)) : (short)0;
        int I(int at) => dm.Length >= at + 4 ? BinaryPrimitives.ReadInt32LittleEndian(dm.AsSpan(at)) : 0;
        string Texto(int at, int caracteres) => dm.Length >= at + caracteres * 2
            ? Encoding.Unicode.GetString(dm, at, caracteres * 2).Split('\0')[0] : "";
        var tamano = (ushort)S(Size);
        return new Publico(Texto(Nombre, 32), S(PaperSize), S(PaperLength), S(PaperWidth), S(Copies), S(PrintQuality), S(ColorCampo), S(Duplex),
            Texto(FormName, 32), tamano >= Nup + 4 ? I(Nup) : 0, tamano >= MediaType + 4 ? I(MediaType) : 0, S(Orientacion), S(Scale), tamano,
            (ushort)S(DriverExtra));
    }

    /// <summary>La parte privada del driver (lo que va después de la pública).</summary>
    public static byte[] Privada(byte[] dm)
    {
        if (LeerPublico(dm) is not { } p || p.TamanoPublico + p.TamanoPrivado > dm.Length)
            return [];
        return dm[p.TamanoPublico..(p.TamanoPublico + p.TamanoPrivado)];
    }

    /// <summary>
    /// Qué cambió de <paramref name="antes"/> a <paramref name="despues"/>: los campos públicos («Copias: 1 → 2») y, de la parte privada, cada
    /// tramo de bytes distintos («privado 0x01A4–0x01A7: 00 00 00 00 → 02 00 00 00»). Para ver en la tienda dónde guarda Epson el póster.
    /// </summary>
    public static List<string> Diferencias(byte[] antes, byte[] despues)
    {
        var cambios = new List<string>();
        if (LeerPublico(antes) is { } a && LeerPublico(despues) is { } d)
        {
            void Si<T>(string que, T x, T y)
            {
                if (!EqualityComparer<T>.Default.Equals(x, y))
                    cambios.Add($"{que}: {x} → {y}");
            }
            Si("Tamaño (dmPaperSize)", a.Tamano, d.Tamano);
            Si("Largo (dmPaperLength)", a.Largo, d.Largo);
            Si("Ancho (dmPaperWidth)", a.Ancho, d.Ancho);
            Si("Copias", a.Copias, d.Copias);
            Si("Calidad (dmPrintQuality)", a.Calidad, d.Calidad);
            Si("Color (1 B/N, 2 color)", a.Color, d.Color);
            Si("Doble cara (1 no, 2 y 3 sí)", a.DobleCara, d.DobleCara);
            Si("Forma", a.Forma, d.Forma);
            Si("Páginas por hoja (dmNup)", a.PaginasPorHoja, d.PaginasPorHoja);
            Si("Tipo de papel (dmMediaType)", a.TipoDePapel, d.TipoDePapel);
            Si("Orientación", a.Orientacion, d.Orientacion);
            Si("Escala", a.Escala, d.Escala);
            Si("Tamaño de la parte privada", a.TamanoPrivado, d.TamanoPrivado);
        }
        var pa = Privada(antes);
        var pd = Privada(despues);
        var largo = Math.Max(pa.Length, pd.Length);
        var i = 0;
        while (i < largo)
        {
            if (i < pa.Length && i < pd.Length && pa[i] == pd[i])
            {
                i++;
                continue;
            }
            var inicio = i;
            while (i < largo && !(i < pa.Length && i < pd.Length && pa[i] == pd[i]))
                i++;
            // Hasta 16 bytes por renglón, para que se lea.
            var fin = Math.Min(i, inicio + 16);
            string Hex(byte[] b) => b.Length <= inicio ? "—"
                : string.Join(' ', b[inicio..Math.Min(fin, b.Length)].Select(x => x.ToString("X2")));
            cambios.Add($"privado 0x{inicio:X4}–0x{i - 1:X4}: {Hex(pa)} → {Hex(pd)}{(i > fin ? " …" : "")}");
        }
        return cambios;
    }

    /// <summary>Los renglones de un PrintTicket que están en uno y no en el otro (para ver qué cambió, sin un comparador de XML).</summary>
    public static List<string> DiferenciasDelTicket(string? antes, string? despues)
    {
        static HashSet<string> Renglones(string? xml) =>
            [.. (xml ?? "").Split('\n').Select(r => r.Trim()).Where(r => r.Length > 0)];
        var a = Renglones(antes);
        var d = Renglones(despues);
        return [.. a.Except(d).Select(r => $"- {r}"), .. d.Except(a).Select(r => $"+ {r}")];
    }
}

/// <summary>Poner en un DEVMODE lo que ya se eligió (para abrir el cuadro del driver con eso), sin tocar la parte privada.</summary>
public static class DevModeConCampos
{
    private const int DmFields = 72, PaperSize = 78, Copies = 86, ColorCampo = 92, Duplex = 94;
    private const int DmPaperSize = 0x2, DmPaperLength = 0x4, DmPaperWidth = 0x8, DmCopies = 0x100, DmColor = 0x800, DmDuplex = 0x1000,
        DmFormName = 0x10000;

    /// <summary>El código de Windows de cada tamaño: carta 1, oficio (legal) 5, A4 9.</summary>
    public static short? CodigoDeTamano(PaperSize tamano) => tamano switch
    {
        Medicion.PaperSize.Carta => 1,
        Medicion.PaperSize.Oficio => 5,
        Medicion.PaperSize.A4 => 9,
        _ => null,
    };

    public static byte[] Poner(byte[] dm, int? copias = null, bool? color = null, bool? dobleCara = null, PaperSize? tamano = null)
    {
        if (DevModeDelDriver.LeerPublico(dm) is null || dm.Length < Duplex + 2)
            return dm;
        var copia = (byte[])dm.Clone();
        var campos = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(copia.AsSpan(DmFields));
        void S(int at, short valor, int campo)
        {
            System.Buffers.Binary.BinaryPrimitives.WriteInt16LittleEndian(copia.AsSpan(at), valor);
            campos |= campo;
        }
        if (copias is { } c and > 0)
            S(Copies, (short)Math.Min(c, short.MaxValue), DmCopies);
        if (color is { } col)
            S(ColorCampo, (short)(col ? 2 : 1), DmColor);
        if (dobleCara is { } dc)
            S(Duplex, (short)(dc ? 2 : 1), DmDuplex);
        if (tamano is { } t && CodigoDeTamano(t) is { } codigo)
        {
            S(PaperSize, codigo, DmPaperSize);
            // Que el largo, el ancho y el nombre de la forma de antes no manden sobre el tamaño (revisión del PR #249).
            campos &= ~(DmPaperLength | DmPaperWidth | DmFormName);
        }
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(copia.AsSpan(DmFields), campos);
        return copia;
    }
}
