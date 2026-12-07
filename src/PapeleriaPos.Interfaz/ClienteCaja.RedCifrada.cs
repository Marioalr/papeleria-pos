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

    /// <summary>La huella larga de la caja principal, para comparar al dar de alta un equipo. Solo con conexión, directo.</summary>
    public Task<HuellaDelServicioDto?> HuellaDelServicioAsync() =>
        _http.GetAsync<HuellaDelServicioDto>(RutasDeLaRedCifrada.HuellaDelServicio, espera: TimeSpan.FromSeconds(5));

    /// <summary>
    /// La primera conexión TLS con la caja principal, al abrir la ventana y antes de las fichas (docs/propuestas/sesion-y-tls.md, «La
    /// primera conexión»): con plazo amplio (conectar más <see cref="RedCaja.Saludo"/>), para que el saludo no lo pague la primera venta,
    /// que tiene plazos de menos de un segundo. Dice lo que tardaron la primera y la segunda (se anotan en la bitácora de red para fijar
    /// los plazos con lo medido). Sin TLS, nada; sin conexión, vacío: la caja sigue como hoy y lo vuelve a intentar al reconectar.
    /// </summary>
    public async Task<(TimeSpan Primera, TimeSpan Segunda)?> CalentarAsync()
    {
        if (!_conexion.PorTls)
            return null;
        var espera = TimeSpan.FromSeconds(3) + RedCaja.Saludo;
        try
        {
            var reloj = System.Diagnostics.Stopwatch.StartNew();
            await _http.GetAsync<EstadoServicioDto>("api/estado", espera: espera);
            var primera = reloj.Elapsed;
            reloj.Restart();
            await _http.GetAsync<EstadoServicioDto>("api/estado", espera: espera);
            return (primera, reloj.Elapsed);
        }
        catch (ErrorCaja)
        {
            return null;
        }
    }

    /// <summary>
    /// Salir: el servicio cierra la sesión de este circuito (las de otros navegadores con la misma llave siguen). Si no contesta, se olvida
    /// aquí igual: vence sola. Ya no hay nadie en el circuito (<see cref="ClienteCaja.QuienEntro"/>).
    /// </summary>
    public async Task SalirAsync()
    {
        QuienEntro = null;
        _esperaLaRestauracion = null;
        if (Sesion.Texto is null)
            return;
        try
        {
            await _http.PostAsync<object>(RutasDeLaRedCifrada.Salir, null, sinRespuesta: true, espera: TimeSpan.FromSeconds(2));
        }
        catch (ErrorCaja)
        {
            // Sin la caja principal: la sesión vence sola, y sin ella no se manda.
        }
        finally
        {
            Sesion.Olvidar();
        }
    }

    /// <summary>
    /// El PIN de quien entró (A6-18 y decisión 2, b): quien administra pone el nuevo de 6 cifras antes de cualquier otra cosa, y un cajero el
    /// suyo cuando quiera. Escrito dos veces. Directo: sin la caja principal no se cambia.
    /// </summary>
    public async Task PonerMiPinAsync(Guid cajaId, Guid usuarioId, string pin, string otraVez)
    {
        await _http.PostAsync<object>(RutasDeLaRedCifrada.MiPin(cajaId), new SolicitudMiPin(usuarioId, pin, otraVez), sinRespuesta: true);
        Sesion.PinPuesto();
    }
}
