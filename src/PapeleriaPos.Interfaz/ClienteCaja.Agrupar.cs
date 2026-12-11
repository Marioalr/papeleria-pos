using PapeleriaPos.Nucleo.Contratos;

namespace PapeleriaPos.Interfaz;

/// <summary>
/// «Mover a otro producto…» de la ficha (terminar el puente con eleventa, docs/propuestas/puente-terminacion.md, sección 2): a qué producto
/// se puede mover una variante, la confirmación y moverla o separarla. Solo con la caja principal, como la ficha.
/// </summary>
public sealed partial class ClienteCaja
{
    /// <summary>Lo que encuentra la búsqueda de siempre, solo los productos del mismo tipo y sin el suyo.</summary>
    public Task<List<DestinoParaMoverDto>> DestinosParaMoverAsync(Guid varianteId, string texto, Guid sucursalId) =>
        ConRespaldoAsync(async () => await _http.GetAsync<List<DestinoParaMoverDto>>(
            $"api/catalogo/mover/destinos?varianteId={varianteId}&q={Uri.EscapeDataString(texto)}&sucursalId={sucursalId}") ?? [], plazoDeLaVenta: false);

    /// <summary>La confirmación: qué propone el POS, qué cambia y qué se lleva. No guarda nada.</summary>
    public Task<VistaDeMoverDto> VistaDeMoverAsync(SolicitudMoverVariante solicitud) =>
        ConRespaldoAsync(async () => (await _http.PostAsync<VistaDeMoverDto>("api/catalogo/mover/vista", solicitud))!, plazoDeLaVenta: false);

    /// <summary>La mueve (o la separa): el producto donde quedó y lo que se dice arriba.</summary>
    public Task<VarianteMovidaDto> MoverVarianteAsync(SolicitudMoverVariante solicitud) =>
        ConRespaldoAsync(async () => (await _http.PostAsync<VarianteMovidaDto>("api/catalogo/mover", solicitud))!, plazoDeLaVenta: false);
}
