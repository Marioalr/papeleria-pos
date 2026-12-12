using PapeleriaPos.Nucleo.Contratos;

namespace PapeleriaPos.Interfaz;

/// <summary>
/// El «Interruptor con eleventa» (terminar el puente con eleventa, docs/propuestas/puente-terminacion.md, sección 6): cómo está, prenderlo
/// desde una de sus pantallas, apagarlo y el latido de cada pantalla abierta. Solo con la caja principal: vive en su memoria.
/// </summary>
public sealed partial class ClienteCaja
{
    /// <summary>
    /// Lo más que espera prenderlo: la lectura de eleventa de antes tiene su propio tope (<c>Eleventa:SegundosMaximos</c>, 120 s), y si eleventa no
    /// contesta se prende con aviso (M7). Va por el cliente de las llamadas largas: con el tope de lo interactivo (15 s), una lectura lenta se
    /// cortaría antes y nunca se llegaría a prender con aviso.
    /// </summary>
    public static readonly TimeSpan EsperaParaPrender = TimeSpan.FromMinutes(5);

    public Task<InterruptorDto> InterruptorAsync(Guid cajaId) =>
        ConRespaldoAsync(async () => (await _http.GetAsync<InterruptorDto>($"api/cajas/{cajaId}/interruptor"))!, plazoDeLaVenta: false);

    /// <summary>Lo prende: antes, la caja principal lee eleventa. Soltarlo (<paramref name="ct"/>, Esc) cancela el prendido.</summary>
    public Task<InterruptorDto> PrenderInterruptorAsync(Guid cajaId, SolicitudPrenderInterruptor solicitud, CancellationToken ct) =>
        _largas.PostCancelableAsync<InterruptorDto>($"api/cajas/{cajaId}/interruptor/prender", solicitud, ct, EsperaParaPrender);

    /// <summary>Lo apaga; si otra caja está en una de sus pantallas, contesta «interruptor-en-uso» para que se confirme.</summary>
    public Task<InterruptorDto> ApagarInterruptorAsync(Guid cajaId, SolicitudApagarInterruptor solicitud) =>
        ConRespaldoAsync(() => _http.PostAsync<InterruptorDto>($"api/cajas/{cajaId}/interruptor/apagar", solicitud), plazoDeLaVenta: false);

    /// <summary>El latido de una de sus pantallas (o su salida): regresa cómo está.</summary>
    public Task<InterruptorDto> LatidoDelInterruptorAsync(Guid cajaId, LatidoDelInterruptor latido) =>
        ConRespaldoAsync(() => _http.PostAsync<InterruptorDto>($"api/cajas/{cajaId}/interruptor/latido", latido), plazoDeLaVenta: false);
}
