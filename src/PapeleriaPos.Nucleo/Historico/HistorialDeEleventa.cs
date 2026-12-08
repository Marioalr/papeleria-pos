namespace PapeleriaPos.Nucleo.Historico;

/// <summary>
/// Hasta dónde está completo el historial de eleventa de una sucursal (<see cref="VentaHistorica"/>), mientras la tienda cobra también
/// en eleventa (el piloto): la marca que pide el diseño del panel (docs/propuestas/central-panel.md). La lectura de cada pocos minutos
/// trae al historial lo cobrado allá, poco a poco: hacia adelante lo nuevo y, hasta llegar al primer ticket de eleventa, un tramo
/// hacia atrás en cada vuelta. Entre <see cref="CompletoDesdeUtc"/> y <see cref="HastaUtc"/> el historial tiene todo lo cobrado en
/// eleventa, sin las ventas que escribió el puente (esas ya están como ventas): ahí se puede sumar con las ventas de aquí sin contar
/// nada dos veces. Una fila por sucursal; sube al central.
/// </summary>
public class HistorialDeEleventa
{
    public Guid Id { get; set; } = Ids.Nuevo();
    public Guid SucursalId { get; set; }

    /// <summary>
    /// Desde cuándo está completo: el inicio (a las 00:00 de la tienda) del día más viejo que ya se leyó entero. Con
    /// <see cref="LlegoAlInicio"/>, de antes ya no hay nada en eleventa.
    /// </summary>
    public DateTime CompletoDesdeUtc { get; set; }

    /// <summary>
    /// Hasta cuándo está completo: la hora de esta PC justo antes de la última lectura que se aplicó (con la lectura atrasada muchos días,
    /// el final del tramo que trajo). Con la lectura apagada o sin poder leer, no avanza.
    /// </summary>
    public DateTime HastaUtc { get; set; }

    /// <summary>La lectura ya llegó al primer ticket de eleventa: el historial tiene todo lo de antes de <see cref="HastaUtc"/>.</summary>
    public bool LlegoAlInicio { get; set; }

    /// <summary>Cuándo se aplicó la última lectura (la hora de esta PC).</summary>
    public DateTime ActualizadoUtc { get; set; }

    /// <summary>Si un momento cae dentro de lo completo.</summary>
    public bool Cubre(DateTime utc) => (LlegoAlInicio || utc >= CompletoDesdeUtc) && utc <= HastaUtc;

    /// <summary>Si un periodo [desde, hasta) cae entero dentro de lo completo.</summary>
    public bool CubreEntero(DateTime desdeUtc, DateTime hastaUtc) => (LlegoAlInicio || desdeUtc >= CompletoDesdeUtc) && hastaUtc <= HastaUtc;
}
