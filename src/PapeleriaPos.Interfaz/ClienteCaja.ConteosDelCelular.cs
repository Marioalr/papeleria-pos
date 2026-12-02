using PapeleriaPos.Nucleo.Contratos;

namespace PapeleriaPos.Interfaz;

/// <summary>
/// Los conteos que mandan los celulares a esta caja (docs/celular-como-caja.md, «Mandar un conteo a una caja»): los que esperan, uno con
/// lo que hay ahora de cada producto, y aceptarlo o rechazarlo. Solo con conexión: sin ella esperan en la caja principal. En el piloto con
/// eleventa (2026-11-27), además: las listas aceptadas que quedaron por capturar en eleventa, su Excel y «Ya lo capturé».
/// </summary>
public sealed partial class ClienteCaja
{
    /// <summary>
    /// Los que esperan aquí. Lo pregunta el aviso de la venta cada pocos segundos: directo, sin la contingencia, para que una pregunta de
    /// fondo que no contesta no ponga la caja «sin conexión».
    /// </summary>
    public async Task<List<ConteoRecibidoDto>> ConteosRecibidosAsync(Guid cajaId) =>
        await _http.GetAsync<List<ConteoRecibidoDto>>($"api/cajas/{cajaId}/conteos-recibidos", espera: TimeSpan.FromSeconds(5)) ?? [];

    public Task<ConteoPorRevisarDto> ConteoRecibidoAsync(Guid cajaId, Guid conteoId) =>
        ConRespaldoAsync(async () => (await _http.GetAsync<ConteoPorRevisarDto>($"api/cajas/{cajaId}/conteos-recibidos/{conteoId}"))!, plazoDeLaVenta: false);

    public Task<EstadoConteoDto> AceptarConteoAsync(Guid cajaId, Guid conteoId, SolicitudAceptarConteo solicitud) =>
        ConRespaldoAsync(() => _http.PostAsync<EstadoConteoDto>($"api/cajas/{cajaId}/conteos-recibidos/{conteoId}/aceptar", solicitud), plazoDeLaVenta: false);

    /// <summary>Las aceptadas en esta caja en el piloto con eleventa que tienen diferencias por capturar allá. Directo, como las que esperan.</summary>
    public async Task<List<ConteoPorCapturarDto>> ConteosPorCapturarAsync(Guid cajaId) =>
        await _http.GetAsync<List<ConteoPorCapturarDto>>($"api/cajas/{cajaId}/conteos-por-capturar", espera: TimeSpan.FromSeconds(5)) ?? [];

    /// <summary>«Ya lo capturé en eleventa»: cierra la lista por capturar.</summary>
    public Task<EstadoConteoDto> ConteoCapturadoAsync(Guid cajaId, Guid conteoId, SolicitudConteoCapturado solicitud) =>
        ConRespaldoAsync(() => _http.PostAsync<EstadoConteoDto>($"api/cajas/{cajaId}/conteos-por-capturar/{conteoId}/capturado", solicitud), plazoDeLaVenta: false);

    /// <summary>La lista por capturar en eleventa, en Excel.</summary>
    public Task<ArchivoPorGuardar> ExcelConteoPorCapturarAsync(Guid cajaId, Guid conteoId, Guid usuarioId) =>
        ArchivoDeLaPrincipalAsync($"api/cajas/{cajaId}/conteos-por-capturar/{conteoId}/excel?usuarioId={usuarioId}");

    /// <summary>
    /// Las aceptadas en esta caja con «Mandar los conteos a eleventa»: cada diferencia y cómo va allá (va, ya quedó, no la tomó). Directo,
    /// como las que esperan.
    /// </summary>
    public async Task<List<ConteoEnEleventaDto>> ConteosEnEleventaAsync(Guid cajaId) =>
        await _http.GetAsync<List<ConteoEnEleventaDto>>($"api/cajas/{cajaId}/conteos-en-eleventa", espera: TimeSpan.FromSeconds(5)) ?? [];

    /// <summary>«Quién manda en el catálogo» de la sucursal de esta instalación (central-catalogo-unico.md, decisión 2).</summary>
    public Task<QuienMandaEnElCatalogoDto> QuienMandaEnElCatalogoAsync(Guid cajaId) =>
        ConRespaldoAsync(async () => (await _http.GetAsync<QuienMandaEnElCatalogoDto>($"api/cajas/{cajaId}/configuracion/catalogo"))!);

    public Task<QuienMandaEnElCatalogoDto> GuardarQuienMandaEnElCatalogoAsync(Guid cajaId, SolicitudQuienMandaEnElCatalogo solicitud) =>
        ConRespaldoAsync(() => _http.PutAsync<QuienMandaEnElCatalogoDto>($"api/cajas/{cajaId}/configuracion/catalogo", solicitud));

    /// <summary>El ensayo en seco de prenderlo: lo que cambiaría en eleventa, leído en vivo (puede tardar).</summary>
    public async Task<EnsayoDelCatalogoDto> EnsayoDelCatalogoAsync(Guid cajaId, Guid usuarioId) =>
        (await _http.GetAsync<EnsayoDelCatalogoDto>($"api/cajas/{cajaId}/configuracion/catalogo/ensayo?usuarioId={usuarioId}", espera: TimeSpan.FromMinutes(2)))!;

    /// <summary>«Mandar los conteos a eleventa» (Configuración › Inventario): cómo está, y si esta tienda convive con eleventa.</summary>
    public Task<MandarConteosDto> MandarConteosAsync(Guid cajaId) =>
        ConRespaldoAsync(async () => (await _http.GetAsync<MandarConteosDto>($"api/cajas/{cajaId}/configuracion/mandar-conteos"))!);

    /// <summary>Lo prende o lo apaga quien entró con «Configuración de la tienda».</summary>
    public Task<MandarConteosDto> GuardarMandarConteosAsync(Guid cajaId, SolicitudMandarConteos solicitud) =>
        ConRespaldoAsync(() => _http.PutAsync<MandarConteosDto>($"api/cajas/{cajaId}/configuracion/mandar-conteos", solicitud));

    /// <summary>«Recibir mercancía en el POS» (recibir-mercancia-con-eleventa.md, R2): de la sucursal de esta instalación.</summary>
    public Task<RecibirEnElPosDto> RecibirEnElPosAsync(Guid cajaId) =>
        ConRespaldoAsync(async () => (await _http.GetAsync<RecibirEnElPosDto>($"api/cajas/{cajaId}/configuracion/recibir-en-el-pos"))!);

    public Task<RecibirEnElPosDto> GuardarRecibirEnElPosAsync(Guid cajaId, SolicitudRecibirEnElPos solicitud) =>
        ConRespaldoAsync(() => _http.PutAsync<RecibirEnElPosDto>($"api/cajas/{cajaId}/configuracion/recibir-en-el-pos", solicitud));

    public Task<EstadoConteoDto> RechazarConteoAsync(Guid cajaId, Guid conteoId, SolicitudRechazarConteo solicitud) =>
        ConRespaldoAsync(() => _http.PostAsync<EstadoConteoDto>($"api/cajas/{cajaId}/conteos-recibidos/{conteoId}/rechazar", solicitud), plazoDeLaVenta: false);
}
