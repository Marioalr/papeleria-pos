namespace PapeleriaPos.Impresiones.Pruebas.ControlPrint;

/// <summary>
/// Las pruebas del cliente y de la cola contra el Control Print falso: corren solas, después de las demás (xUnit deja para el
/// final las colecciones sin paralelo). Usan los plazos de verdad del cliente (3 s para conectar, 6 s el saludo, 8 s cada
/// llamada), y en el CI de Windows, en sus primeros segundos, corrían a la par de las de precio que ocupan el procesador
/// (<c>PrecioNuncaBajaTests</c>, 29 s) mientras el CI todavía compilaba lo demás: una búsqueda se pasó de sus 8 s (el #325, el
/// 2026-12-03), y antes, un saludo de sus 6 s. Lo que miden es el protocolo, no si el procesador alcanza para todos.
/// </summary>
[CollectionDefinition(Nombre, DisableParallelization = true)]
public sealed class ControlPrintSinOtrasALaPar
{
    public const string Nombre = "Control Print, sin otras pruebas a la par";
}
