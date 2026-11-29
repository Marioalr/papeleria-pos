using PapeleriaPos.Impresiones.Medicion;

namespace PapeleriaPos.Interfaz;

/// <summary>
/// El cuadro de «Preferencias de impresión» del driver (el de Epson), para cotizar con lo que se elige ahí (2026-11-29;
/// docs/propuestas/cotizar-con-el-driver.md). Solo en la caja de Windows: la del navegador no tiene drivers. Lo pone la caja
/// (<c>OpcionesDelDriverDeWindows</c>); sin él, Cotizar no ofrece el botón.
/// </summary>
public interface IOpcionesDelDriver
{
    /// <summary>Si esta PC tiene la cola de esa impresora (su número en la sucursal; vacío, la primera).</summary>
    bool Hay(int? impresora);

    /// <summary>
    /// Abre el cuadro del driver de esa impresora, con <paramref name="actuales"/> puestos (tamaño, color, doble cara, copias) y lo demás como se
    /// eligió la última vez. Regresa lo elegido, o vacío si se canceló. No imprime ni cambia lo guardado de la impresora.
    /// </summary>
    Task<LoDelDriver?> ElegirAsync(int? impresora, JobSettings actuales);
}

/// <summary>Lo elegido en el cuadro del driver: los ajustes que entiende el POS y el DEVMODE completo (con la parte privada de Epson).</summary>
public sealed record LoDelDriver(JobSettings Ajustes, byte[] DevMode, string Cola);
