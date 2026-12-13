using PapeleriaPos.Nucleo.Contratos;

namespace PapeleriaPos.Interfaz;

/// <summary>
/// La sesión que dio el servicio a quien entró en esta caja (auditoría 2, 2G; docs/propuestas/sesion-y-tls.md, decisión 4). Vive en
/// <see cref="ClienteCaja"/>, que es uno por circuito, no en <see cref="ConexionCaja"/> (hallazgo 12): cada navegador de la misma PC
/// lleva la suya aunque compartan la llave de la página, y entrar en uno no saca a otro. Nunca se guarda en disco.
/// </summary>
public sealed class SesionDelCircuito
{
    private readonly Lock _candado = new();
    private string? _texto;

    /// <summary>Lo que va en la cabecera <see cref="RutasDeLaRedCifrada.EncabezadoSesion"/>; vacío sin sesión.</summary>
    public string? Texto
    {
        get
        {
            lock (_candado)
                return _texto;
        }
    }

    /// <summary>Quien administra entró con un PIN de antes (o corto): antes de cualquier otra cosa pone el nuevo.</summary>
    public bool PidePinNuevo { get; private set; }

    /// <summary>
    /// El servicio dejó de reconocer la sesión (venció, se reinició, le cambiaron el PIN): la pantalla pide el PIN de la misma persona sin
    /// perder lo que llevaba. Recibe el código (<c>sesion-requerida</c> o <c>sesion-vencida</c>).
    /// </summary>
    public event Action<string>? SePerdio;

    /// <summary>Lo que trajo la respuesta de una entrada con PIN.</summary>
    internal void Recibir(HttpResponseMessage respuesta)
    {
        if (!respuesta.Headers.TryGetValues(RutasDeLaRedCifrada.EncabezadoSesion, out var valores))
            return;
        lock (_candado)
            _texto = valores.FirstOrDefault();
        PidePinNuevo = respuesta.Headers.Contains(RutasDeLaRedCifrada.EncabezadoPinNuevo);
    }

    /// <summary>
    /// El servicio contestó que la sesión ya no vale: se olvida y se avisa, pero solo si es la misma con la que salió esa petición
    /// (<paramref name="enviada"/>, vacía si salió sin sesión). Una respuesta que llega tarde, cuando ya se puso el PIN bueno y hay otra,
    /// no la borra ni vuelve a pedir el PIN (auditoría 2, 2G). Devuelve si se olvidó.
    /// </summary>
    internal bool Perdida(string codigo, string? enviada)
    {
        lock (_candado)
        {
            if (!string.Equals(_texto, enviada, StringComparison.Ordinal))
                return false;
            _texto = null;
        }
        PidePinNuevo = false;
        SePerdio?.Invoke(codigo);
        return true;
    }

    /// <summary>Quien administra ya puso su PIN nuevo: la sesión sigue.</summary>
    internal void PinPuesto() => PidePinNuevo = false;

    /// <summary>Al salir o antes de entrar otra persona.</summary>
    public void Olvidar()
    {
        lock (_candado)
            _texto = null;
        PidePinNuevo = false;
    }

    /// <summary>Los códigos del servicio que dicen que la sesión no vale.</summary>
    public static bool EsDeSesion(string? codigo) => codigo is "sesion-requerida" or "sesion-vencida";

    private static readonly AsyncLocal<bool> _deFondo = new();

    /// <summary>
    /// Lo que se pide con esto puesto es una lectura de fondo (el «!» y el recordatorio del corte cada tanto, lo que cuentan los demás en
    /// un conteo, cómo va el central): si la sesión ya no vale, no se avisa (<see cref="SePerdio"/>), y «Pon tu PIN para seguir» no sale a
    /// media captura ni se lleva el cursor. Lo pide lo siguiente que haga la persona (revisión C1 del #365).
    /// </summary>
    public static IDisposable DeFondo()
    {
        var antes = _deFondo.Value;
        _deFondo.Value = true;
        return new Regreso(antes);
    }

    /// <summary>Si lo que se está pidiendo es de fondo (<see cref="DeFondo"/>).</summary>
    internal static bool EsDeFondo => _deFondo.Value;

    private sealed class Regreso(bool antes) : IDisposable
    {
        public void Dispose() => _deFondo.Value = antes;
    }
}
