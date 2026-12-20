using PapeleriaPos.Impresiones.Contratos;

namespace PapeleriaPos.Interfaz;

public sealed partial class ClienteCaja
{
    /// <summary>Reinicia la ventana de medición de calibración de esa impresora desde ahora (auditoría 2, A8-04).</summary>
    public Task<CalibracionDto> ReiniciarCalibracionAsync(Guid sucursalId, int numero, SolicitudCalibracion solicitud) =>
        ConRespaldoAsync(() => _http.PostAsync<CalibracionDto>($"api/sucursales/{sucursalId}/impresoras/{numero}/calibracion/reiniciar", solicitud));

    public Task<CalibracionDto> ReiniciarCalibracionAsync(Guid sucursalId, SolicitudCalibracion solicitud) =>
        ConRespaldoAsync(() => _http.PostAsync<CalibracionDto>($"api/sucursales/{sucursalId}/impresora/calibracion/reiniciar", solicitud));
}
