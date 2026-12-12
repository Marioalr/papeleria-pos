using PapeleriaPos.Nucleo.Contratos;

namespace PapeleriaPos.Interfaz;

/// <summary>
/// Inventario › «Solo emparejar» (pedido del dueño, temporal): leer varios XML de facturas viejas sin recibirlas y guardar solo
/// lo emparejado. Parcial para aislarla de <c>ClienteCaja.cs</c>.
/// </summary>
public sealed partial class ClienteCaja
{
    public Task<LecturaSoloEmparejarDto> LeerSoloEmparejarAsync(SolicitudLeerSoloEmparejar solicitud) =>
        ConRespaldoAsync(() => _http.PostAsync<LecturaSoloEmparejarDto>("api/solo-emparejar/leer", solicitud), plazoDeLaVenta: false);

    public Task<ResultadoSoloEmparejarDto> GuardarSoloEmparejarAsync(SolicitudGuardarSoloEmparejar solicitud) =>
        ConRespaldoAsync(() => _http.PostAsync<ResultadoSoloEmparejarDto>("api/solo-emparejar/guardar", solicitud), plazoDeLaVenta: false);
}
