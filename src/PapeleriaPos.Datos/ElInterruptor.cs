using PapeleriaPos.Nucleo.Contratos;

namespace PapeleriaPos.Datos;

/// <summary>
/// El «Interruptor con eleventa» de esta instalación, como lo ve la base (terminar el puente, docs/propuestas/puente-terminacion.md,
/// sección 6; PR 3). Lo vive el servicio de la caja principal, en su memoria, y lo pone en cada <see cref="PosDbContext"/> que crea
/// (<see cref="PosDbContext.Interruptor"/>). Sin él (las herramientas, las pruebas de la base), está apagado y esta PC no da de alta nada en
/// eleventa: así nunca encolan nada del catálogo (respuesta 8 de la revisora, 2026-12-11).
/// </summary>
public interface IInterruptorConEleventa
{
    /// <summary>Cómo está ahora.</summary>
    EstadoDelInterruptor Estado { get; }

    /// <summary>
    /// Si esta PC le escribe a eleventa lo del catálogo: el puente escribiendo, la opción de la PC (<c>Eleventa:CatalogoDesdeElPos</c>) y
    /// nada pendiente para encender. Con eso, lo que se crea aquí va con su alta aunque el interruptor esté apagado (sección 3.2); con eso y la
    /// lectura prendida, el interruptor se puede prender. Sin eso, nada del catálogo entra a la bandeja.
    /// </summary>
    bool DaDeAlta { get; }

    /// <summary>
    /// Lo que dice el servicio cuando no guardó porque el interruptor ya no está prendido (<see cref="InterruptorApagado"/>): cuándo y por qué
    /// se apagó.
    /// </summary>
    string NoSeGuardo();

    /// <summary>Se guardó algo en una de sus pantallas con él prendido: los 15 minutos sin guardar vuelven a empezar.</summary>
    void Guardo();
}

/// <summary>
/// No se guardó porque el interruptor ya no está prendido (sección 6, «Si se apaga a media captura», M8): lo revisa el servicio al guardar,
/// en la misma operación. La pantalla lo reconoce por su código (<see cref="TextosDelInterruptor.CodigoApagado"/>), ofrece prenderlo otra
/// vez y no pierde lo tecleado.
/// </summary>
public sealed class InterruptorApagado(string mensaje) : InvalidOperationException(mensaje);
