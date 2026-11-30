namespace PapeleriaPos.Nucleo.Configuracion;

/// <summary>
/// Quién es esta instalación (el servidor central, paso 1, 2026-11-30): una sola fila con la sucursal de esta base y su época.
/// Antes no existía el dato y unos 10 lugares tomaban «la primera sucursal». El central sabrá con ella de quién es lo que sube.
/// </summary>
public class EstaInstalacion
{
    /// <summary>El Id de la única fila: la base no deja guardar otra.</summary>
    public const int Unica = 1;

    public int Id { get; set; } = Unica;

    /// <summary>La sucursal de esta base: la de su caja principal.</summary>
    public Guid SucursalId { get; set; }

    /// <summary>
    /// Cambia al restaurar un respaldo (sus cambios regresan en el tiempo): el central ve una época nueva y no mezcla lo de antes con
    /// lo de ahora. Mudar la base a otra PC la conserva.
    /// </summary>
    public Guid Epoca { get; set; } = Guid.NewGuid();

    /// <summary>Desde cuándo va esta época.</summary>
    public DateTime EpocaDesdeUtc { get; set; }

    /// <summary>Empieza otra época (al restaurar un respaldo).</summary>
    public void NuevaEpoca(DateTime ahoraUtc)
    {
        Epoca = Guid.NewGuid();
        EpocaDesdeUtc = ahoraUtc;
    }
}
