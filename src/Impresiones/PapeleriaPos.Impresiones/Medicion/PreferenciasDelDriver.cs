using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace PapeleriaPos.Impresiones.Medicion;

/// <summary>
/// El cuadro de «Preferencias de impresión» del driver de una cola de Windows (2026-11-29; docs/propuestas/cotizar-con-el-driver.md): el mismo
/// que sale en Word con «Propiedades de la impresora». Se abre con <c>DocumentProperties</c> (winspool) y regresa lo elegido como un DEVMODE,
/// <b>sin imprimir nada ni cambiar lo guardado de la impresora</b>. Lo usan Cotizar (en la caja de Windows) y <c>diagnosticar-driver</c>.
/// </summary>
[SupportedOSPlatform("windows")]
public static class PreferenciasDelDriver
{
    private const int DmOutBuffer = 2, DmInPrompt = 4, DmInBuffer = 8, IdOk = 1;

    /// <summary>
    /// Abre el cuadro del driver de <paramref name="cola"/> (con <paramref name="inicial"/> si se da; si no, con lo de la cola), dueño de la
    /// ventana <paramref name="ventana"/>. Regresa lo elegido, o vacío si se canceló. Bloquea hasta que se cierra: va en el hilo de la ventana.
    /// </summary>
    public static byte[]? Abrir(IntPtr ventana, string cola, byte[]? inicial = null)
    {
        using var impresora = Abrir(cola);
        var tamano = DocumentProperties(ventana, impresora.Handle, cola, IntPtr.Zero, IntPtr.Zero, 0);
        if (tamano <= 0)
            throw new InvalidOperationException($"El driver de «{cola}» no contestó (DocumentProperties: {Marshal.GetLastWin32Error()}).");
        var salida = Marshal.AllocHGlobal(Math.Max(tamano, inicial?.Length ?? 0));
        var entrada = IntPtr.Zero;
        try
        {
            var modo = DmInPrompt | DmOutBuffer;
            if (inicial is { Length: > 0 })
            {
                entrada = Marshal.AllocHGlobal(inicial.Length);
                Marshal.Copy(inicial, 0, entrada, inicial.Length);
                modo |= DmInBuffer;
            }
            var r = DocumentProperties(ventana, impresora.Handle, cola, salida, entrada, modo);
            if (r != IdOk)
                return null;
            var dm = new byte[tamano];
            Marshal.Copy(salida, dm, 0, tamano);
            return Recortar(dm);
        }
        finally
        {
            Marshal.FreeHGlobal(salida);
            if (entrada != IntPtr.Zero)
                Marshal.FreeHGlobal(entrada);
        }
    }

    /// <summary>Lo que tiene la cola ahora (sus preferencias guardadas), sin abrir el cuadro.</summary>
    public static byte[] DeLaCola(string cola)
    {
        using var impresora = Abrir(cola);
        var tamano = DocumentProperties(IntPtr.Zero, impresora.Handle, cola, IntPtr.Zero, IntPtr.Zero, 0);
        if (tamano <= 0)
            throw new InvalidOperationException($"El driver de «{cola}» no contestó (DocumentProperties: {Marshal.GetLastWin32Error()}).");
        var salida = Marshal.AllocHGlobal(tamano);
        try
        {
            if (DocumentProperties(IntPtr.Zero, impresora.Handle, cola, salida, IntPtr.Zero, DmOutBuffer) != IdOk)
                throw new InvalidOperationException($"El driver de «{cola}» no dio sus preferencias.");
            var dm = new byte[tamano];
            Marshal.Copy(salida, dm, 0, tamano);
            return Recortar(dm);
        }
        finally
        {
            Marshal.FreeHGlobal(salida);
        }
    }

    /// <summary>
    /// El PrintTicket (XML) de ese DEVMODE, como lo da el proveedor del driver (prntvpt): ahí un driver puede nombrar sus opciones privadas.
    /// Vacío si no se pudo (el driver no lo da, o no hay COM).
    /// </summary>
    public static string? PrintTicket(string cola, byte[] dm)
    {
        try
        {
            if (PTOpenProvider(cola, 1, out var proveedor) != 0)
                return null;
            var memoria = Marshal.AllocHGlobal(dm.Length);
            try
            {
                Marshal.Copy(dm, 0, memoria, dm.Length);
                if (CreateStreamOnHGlobal(IntPtr.Zero, true, out var flujo) != 0)
                    return null;
                if (PTConvertDevModeToPrintTicket(proveedor, dm.Length, memoria, 2 /* kPTJobScope */, flujo) != 0)
                    return null;
                flujo.Seek(0, 0, IntPtr.Zero);
                using var texto = new MemoryStream();
                var trozo = new byte[64 * 1024];
                var leidos = Marshal.AllocHGlobal(sizeof(int));
                try
                {
                    while (true)
                    {
                        flujo.Read(trozo, trozo.Length, leidos);
                        var n = Marshal.ReadInt32(leidos);
                        if (n <= 0)
                            break;
                        texto.Write(trozo, 0, n);
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(leidos);
                }
                return System.Text.Encoding.UTF8.GetString(texto.ToArray());
            }
            finally
            {
                Marshal.FreeHGlobal(memoria);
                PTCloseProvider(proveedor);
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or COMException or NotSupportedException
            or MarshalDirectiveException)
        {
            return null;
        }
    }

    [DllImport("prntvpt.dll", CharSet = CharSet.Unicode)]
    private static extern int PTOpenProvider(string pszPrinterName, int dwVersion, out IntPtr phProvider);

    [DllImport("prntvpt.dll")]
    private static extern int PTCloseProvider(IntPtr hProvider);

    [DllImport("prntvpt.dll")]
    private static extern int PTConvertDevModeToPrintTicket(IntPtr hProvider, int cbDevmode, IntPtr pDevmode, int scope,
        System.Runtime.InteropServices.ComTypes.IStream pPrintTicket);

    [DllImport("ole32.dll")]
    private static extern int CreateStreamOnHGlobal(IntPtr hGlobal, bool fDeleteOnRelease, out System.Runtime.InteropServices.ComTypes.IStream ppstm);

    /// <summary>Lo que dice el propio DEVMODE que mide (su parte pública más la privada).</summary>
    private static byte[] Recortar(byte[] dm) =>
        DevModeDelDriver.LeerPublico(dm) is { } p && p.TamanoPublico + p.TamanoPrivado is var largo and > 0 && largo <= dm.Length ? dm[..largo] : dm;

    private static ColaAbierta Abrir(string cola)
    {
        if (!OpenPrinter(cola, out var handle, IntPtr.Zero) || handle == IntPtr.Zero)
            throw new InvalidOperationException($"No se abrió la cola «{cola}» (¿se llama así en esta PC?): {Marshal.GetLastWin32Error()}.");
        return new ColaAbierta(handle);
    }

    private sealed class ColaAbierta(IntPtr handle) : IDisposable
    {
        public IntPtr Handle { get; } = handle;

        public void Dispose() => ClosePrinter(Handle);
    }

    [DllImport("winspool.drv", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "OpenPrinterW")]
    private static extern bool OpenPrinter(string pPrinterName, out IntPtr phPrinter, IntPtr pDefault);

    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool ClosePrinter(IntPtr hPrinter);

    [DllImport("winspool.drv", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "DocumentPropertiesW")]
    private static extern int DocumentProperties(IntPtr hWnd, IntPtr hPrinter, string pDeviceName, IntPtr pDevModeOutput, IntPtr pDevModeInput, int fMode);
}
