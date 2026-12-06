using PapeleriaPos.Nucleo.Contratos;

namespace PapeleriaPos.Interfaz;

/// <summary>
/// La red cifrada de la tienda vista desde la caja (auditoría 2, A6-12; docs/propuestas/sesion-y-tls.md, decisión 2): lo que enseña
/// Configuración › Cajas de cada equipo.
/// </summary>
public sealed partial class ClienteCaja
{
    /// <summary>
    /// El tipo de cada equipo dado de alta (caja o celular) y si ya estrenó su llave por la red cifrada. Solo con conexión, directo: sin
    /// ella (o con una caja principal de antes, que no lo sabe) es un <see cref="ErrorCaja"/> y la pantalla no lo enseña.
    /// </summary>
    public async Task<List<EquipoDeCajaDto>> EquiposAsync() =>
        await _http.GetAsync<List<EquipoDeCajaDto>>(RutasDeLaRedCifrada.Equipos, espera: TimeSpan.FromSeconds(5)) ?? [];
}
