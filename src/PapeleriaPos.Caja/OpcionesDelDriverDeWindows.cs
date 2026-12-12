using System.Collections.Concurrent;
using System.Windows;
using System.Windows.Interop;
using PapeleriaPos.Impresiones;
using PapeleriaPos.Impresiones.Medicion;
using PapeleriaPos.Impresiones.Windows;
using PapeleriaPos.Interfaz;

namespace PapeleriaPos.Caja;

/// <summary>
/// El cuadro del driver para Cotizar (2026-11-29; docs/propuestas/cotizar-con-el-driver.md): las Preferencias de impresión de la cola de esa
/// impresora en esta PC (las de caja.json: ColaImpresion y ColasImpresion), con la ventana de la caja como dueña. Lo elegido se lee como el
/// agente lee cada impresión (<see cref="PrintTicketReader"/>). La última elección de cada cola se recuerda mientras la caja está abierta, para
/// que el cuadro abra como se dejó.
/// </summary>
/// <param name="alCerrar">
/// Al cerrar el cuadro (con Aceptar o Cancelar): el teclado regresa a la caja, como en los otros cuadros de Windows (WebView2 no siempre lo
/// recupera solo; revisión del PR #249).
/// </param>
/// <param name="colas">Las colas vigiladas ahora, con su número: se piden cada vez (desde «Colas de esta PC», 2026-12-09, cambian sin cerrar la caja).</param>
public sealed class OpcionesDelDriverDeWindows(Window ventana, Func<IReadOnlyList<ColaVigilada>> colas, Action? alCerrar = null) : IOpcionesDelDriver
{
    private readonly ConcurrentDictionary<string, byte[]> _ultimo = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>La cola de esa impresora: la de su número, o (sin número o la 1) la que no dice número.</summary>
    private string? Cola(int? impresora) =>
        (impresora is null or 1
            ? colas().FirstOrDefault(c => c.Impresora is null or 1)
            : colas().FirstOrDefault(c => c.Impresora == impresora))?.Cola;

    public bool Hay(int? impresora) => Cola(impresora) is not null;

    public async Task<LoDelDriver?> ElegirAsync(int? impresora, JobSettings actuales)
    {
        if (Cola(impresora) is not { } cola)
            return null;
        // El cuadro es de la ventana: se abre en su hilo y la caja espera a que se cierre.
        return await ventana.Dispatcher.InvokeAsync(() =>
        {
            try
            {
                var dueno = new WindowInteropHelper(ventana).Handle;
                var inicial = _ultimo.TryGetValue(cola, out var antes) ? antes : PreferenciasDelDriver.DeLaCola(cola);
                // Con el póster de la pantalla (revisión del PR #272): lo recordado va sin él, y reabrir el cuadro en el mismo PDF lo quitaba.
                inicial = DevModeConCampos.Poner(inicial, actuales.Copies, actuales.Color, actuales.Duplex,
                    CostCalculator.Classify(actuales.MediaWidthMm, actuales.MediaHeightMm), actuales.PosterSheets);
                if (PreferenciasDelDriver.Abrir(dueno, cola, inicial) is not { } elegido)
                    return null;
                // Solo se recuerda uno que cuadra (su tamaño público más el privado caben en lo que regresó; revisión del PR #249).
                if (DevModeDelDriver.LeerPublico(elegido) is { } p && p.TamanoPublico + p.TamanoPrivado <= elegido.Length)
                    _ultimo[cola] = DevModeDelDriver.SinPoster(elegido);
                using var lector = new PrintTicketReader(cola);
                return new LoDelDriver(lector.Read(elegido), elegido, cola);
            }
            finally
            {
                alCerrar?.Invoke();
            }
        });
    }
}
