using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media.Imaging;
using PapeleriaPos.Interfaz;

namespace PapeleriaPos.Caja;

/// <summary>
/// El portapapeles de Windows para las herramientas de imágenes (juntar, quitar fondo): leer lo que se copió, poner lo que la caja deja
/// para Word sin que entre al historial, y saber si lo último es de la caja (para que juntar no cuente lo que copia quitar fondo).
/// </summary>
internal static class PortapapelesDeImagenes
{
    /// <summary>El número del portapapeles después de que la caja puso algo: lo que llegue con ese número es suyo.</summary>
    private static uint _loNuestro;

    public static bool EsNuestro => _loNuestro != 0 && GetClipboardSequenceNumber() == _loNuestro;

    /// <summary>
    /// Lo que se acaba de copiar. Primero los archivos (Ctrl+C en una carpeta, o lo que deje la app de WhatsApp): son el original, tal
    /// cual. Luego el «PNG» que ponen los navegadores y muchas apps, y al último la imagen de Windows (se guarda en PNG, sin perder nada).
    /// Lanza <see cref="COMException"/> si otro programa lo tiene abierto.
    /// </summary>
    public static List<byte[]> LoQueHay()
    {
        var leidas = new List<byte[]>();
        if (Clipboard.ContainsFileDropList())
        {
            foreach (var archivo in Clipboard.GetFileDropList().Cast<string>())
            {
                try
                {
                    if (new FileInfo(archivo) is { Exists: true, Length: > 0 and < 100L * 1024 * 1024 })
                        leidas.Add(File.ReadAllBytes(archivo));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                }
            }
            if (leidas.Count > 0)
                return leidas;
        }
        if (Clipboard.GetData("PNG") is MemoryStream png)
        {
            leidas.Add(png.ToArray());
            return leidas;
        }
        if (Clipboard.ContainsImage() && Clipboard.GetImage() is { } imagen)
        {
            var codificador = new PngBitmapEncoder();
            codificador.Frames.Add(BitmapFrame.Create(imagen));
            using var salida = new MemoryStream();
            codificador.Save(salida);
            leidas.Add(salida.ToArray());
        }
        return leidas;
    }

    /// <summary>Lo que hay, con reintentos si otro programa lo tiene abierto. Null si no se alcanzó a leer.</summary>
    public static List<byte[]>? Leer()
    {
        for (var intento = 0; intento < 6; intento++)
        {
            try
            {
                return LoQueHay();
            }
            catch (COMException)
            {
                Thread.Sleep(60);
            }
        }
        return null;
    }

    /// <summary>Para el panel: si hay una imagen (y la primera), otra cosa, o nada.</summary>
    public static (LoCopiado Que, byte[]? Imagen) QueHay()
    {
        try
        {
            if (Leer() is { Count: > 0 } leidas)
                return (LoCopiado.Imagen, leidas[0]);
            return Clipboard.GetDataObject() is { } datos && datos.GetFormats().Length > 0 ? (LoCopiado.Otro, null) : (LoCopiado.Nada, null);
        }
        catch (COMException)
        {
            return (LoCopiado.Nada, null);
        }
    }

    /// <summary>Lo pone (sin historial, ver <see cref="SinHistorial"/>) y lo marca como de la caja. False si otro programa no lo soltó.</summary>
    public static bool Poner(DataObject datos)
    {
        SinHistorial(datos);
        for (var intento = 0; intento < 5; intento++)
        {
            try
            {
                Clipboard.SetDataObject(datos, copy: true);
                _loNuestro = GetClipboardSequenceNumber();
                return true;
            }
            catch (COMException)
            {
                Thread.Sleep(80);
            }
        }
        return false;
    }

    /// <summary>Si lo último es de la caja, lo quita (al borrar lo juntado: que no se quede la copia en el portapapeles).</summary>
    public static void QuitarLoNuestro()
    {
        if (EsNuestro)
        {
            try
            {
                Clipboard.Clear();
            }
            catch (COMException)
            {
            }
        }
        _loNuestro = 0;
    }

    /// <summary>Que no quede en el historial del portapapeles (Win+V), ni se suba a la nube (como «Copiar para WhatsApp» de los trámites).</summary>
    private static void SinHistorial(DataObject datos)
    {
        datos.SetData("CanIncludeInClipboardHistory", new MemoryStream(BitConverter.GetBytes(0)));
        datos.SetData("CanUploadToCloudClipboard", new MemoryStream(BitConverter.GetBytes(0)));
        datos.SetData("ExcludeClipboardContentFromMonitorProcessing", new MemoryStream(BitConverter.GetBytes(0)));
    }

    [DllImport("user32.dll")]
    private static extern uint GetClipboardSequenceNumber();
}
