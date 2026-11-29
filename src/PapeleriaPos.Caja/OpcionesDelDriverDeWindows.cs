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
public sealed class OpcionesDelDriverDeWindows(Window ventana, IReadOnlyList<ColaVigilada> colas) : IOpcionesDelDriver
{
    private readonly ConcurrentDictionary<string, byte[]> _ultimo = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>La cola de esa impresora: la de su número, o (sin número o la 1) la que no dice número.</summary>
    private string? Cola(int? impresora) =>
        (impresora is null or 1
            ? colas.FirstOrDefault(c => c.Impresora is null or 1)
            : colas.FirstOrDefault(c => c.Impresora == impresora))?.Cola;

    public bool Hay(int? impresora) => Cola(impresora) is not null;

    public async Task<LoDelDriver?> ElegirAsync(int? impresora, JobSettings actuales)
    {
        if (Cola(impresora) is not { } cola)
            return null;
        // El cuadro es de la ventana: se abre en su hilo y la caja espera a que se cierre.
        return await ventana.Dispatcher.InvokeAsync(() =>
        {
            var dueno = new WindowInteropHelper(ventana).Handle;
            var inicial = _ultimo.TryGetValue(cola, out var antes) ? antes : PreferenciasDelDriver.DeLaCola(cola);
            inicial = DevModeConCampos.Poner(inicial, actuales.Copies, actuales.Color, actuales.Duplex,
                CostCalculator.Classify(actuales.MediaWidthMm, actuales.MediaHeightMm));
            if (PreferenciasDelDriver.Abrir(dueno, cola, inicial) is not { } elegido)
                return null;
            _ultimo[cola] = elegido;
            using var lector = new PrintTicketReader(cola);
            return new LoDelDriver(lector.Read(elegido), elegido, cola);
        });
    }
}
