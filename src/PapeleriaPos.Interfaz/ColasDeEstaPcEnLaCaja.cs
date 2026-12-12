using PapeleriaPos.Impresiones;

namespace PapeleriaPos.Interfaz;

/// <summary>Cómo terminó cambiar «Conservar documentos impresos» en una cola (2026-12-09).</summary>
public enum ResultadoConservar
{
    /// <summary>Quedó como se pidió (se vuelve a leer la cola para decirlo).</summary>
    Quedo,

    /// <summary>Con los derechos de la caja, Windows dijo «acceso denegado»: se puede pedir como administrador.</summary>
    Denegado,

    /// <summary>Se canceló la ventana de administrador de Windows.</summary>
    Cancelado,

    /// <summary>Windows no dejó pedir permiso de administrador en esta cuenta (política).</summary>
    SinPermisoDePedir,

    /// <summary>No es una cola de esta PC.</summary>
    NoEsDeEstaPc,

    /// <summary>Se dejó de esperar, o el proceso no terminó: no se sabe; se vuelve a leer la cola.</summary>
    NoSeSabe,
}

/// <summary>
/// «Colas de esta PC» (2026-12-09): qué cola de Windows de esta PC es qué impresora de la sucursal, sin editar caja.json. Solo en la ventana
/// de Windows (en el navegador no está). Nunca da ni guarda nombres de documentos: solo cuentas (C4).
/// </summary>
public interface IColasDeEstaPc
{
    /// <summary>La caja de prueba: su caja.json no es el que se guardaría, así que la sección solo se lee (B4).</summary>
    bool EsPrueba { get; }

    /// <summary>Si esta caja quita de la cola lo que ya midió (<c>QuitarImpresos</c> de caja.json).</summary>
    bool QuitarImpresos { get; }

    /// <summary>Las que vigila ahora.</summary>
    ColasDeEstaCaja Vigiladas { get; }

    /// <summary>Las colas de Windows de esta PC, con lo de cada una (como Get-Printer, sin PowerShell).</summary>
    IReadOnlyList<ColaDeWindows> Leer();

    /// <summary>Lo último que dijo el agente de esa cola («Vigilando…», o su error); vacío si no la vigila.</summary>
    string? DelAgente(string cola);

    /// <summary>Con los derechos de la caja.</summary>
    Task<ResultadoConservar> ConservarAsync(string cola, bool conservar);

    /// <summary>Con la ventana de administrador de Windows (la caja se vuelve a lanzar elevada, solo para eso).</summary>
    Task<ResultadoConservar> ConservarComoAdministradorAsync(string cola, bool conservar, CancellationToken dejarDeEsperar);

    /// <summary>Borra solo los ya impresos y conservados (nunca uno que espera o se imprime). Cuántos se borraron y cuántos no dejó Windows.</summary>
    Task<(int Borrados, int Quedaron)> BorrarImpresosAsync(string cola);

    /// <summary>
    /// Las escribe en caja.json (la primera es la de los trámites; todas con su número) y cambia los agentes sin cerrar la caja. Regresa lo
    /// que no se pudo (un agente que no arrancó), con su texto.
    /// </summary>
    Task<IReadOnlyList<string>> GuardarAsync(IReadOnlyList<ColaVigilada> colas);
}
