namespace PapeleriaPos.Impresiones;

/// <summary>El agente que vigila una cola (en Windows, <c>AgenteImpresion</c>), como lo usa <see cref="AgentesDeLasColas"/>.</summary>
public interface IAgenteDeCola : IAsyncDisposable
{
    void Iniciar();
}

/// <summary>
/// Los agentes de las colas que vigila esta caja (2026-12-09, «Colas de esta PC», condición C5 de la revisora): se ajustan a
/// <see cref="ColasDeEstaCaja"/> sin cerrar la caja. Un ajuste a la vez; el agente de una cola que salió o cambió de número se detiene del
/// todo antes de que arranque el nuevo; al cerrar la caja se detienen los que haya en ese momento.
/// </summary>
/// <param name="crear">Crea el agente de esa cola; el segundo argumento recibe lo que el agente avisa.</param>
public sealed class AgentesDeLasColas(ColasDeEstaCaja colas, Func<ColaVigilada, Action<string>, IAgenteDeCola> crear) : IAsyncDisposable
{
    private readonly SemaphoreSlim _uno = new(1, 1);
    private readonly Dictionary<string, (ColaVigilada Cola, IAgenteDeCola Agente)> _vivos = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _ultimo = new(StringComparer.OrdinalIgnoreCase);
    private bool _cerrado;

    /// <summary>Lo último que dijo el agente de esa cola; vacío si no tiene.</summary>
    public string? Ultimo(string cola)
    {
        lock (_ultimo)
            return _ultimo.GetValueOrDefault(cola);
    }

    /// <summary>Las colas con agente ahora.</summary>
    public IReadOnlyList<ColaVigilada> Vivos
    {
        get
        {
            lock (_vivos)
                return [.. _vivos.Values.Select(v => v.Cola)];
        }
    }

    /// <summary>
    /// Deja un agente por cada cola de <see cref="ColasDeEstaCaja.Colas"/>, con su número. Regresa lo que no se pudo (un agente que no
    /// arrancó), con su texto.
    /// </summary>
    public async Task<IReadOnlyList<string>> AjustarAsync()
    {
        await _uno.WaitAsync();
        try
        {
            if (_cerrado)
                return [];
            var problemas = new List<string>();
            var quedan = colas.Colas.ToDictionary(c => c.Cola, StringComparer.OrdinalIgnoreCase);
            // Primero se detienen del todo los que salen o cambian de número.
            foreach (var (nombre, vivo) in _vivos.ToList())
            {
                if (quedan.TryGetValue(nombre, out var cola) && cola.Impresora == vivo.Cola.Impresora)
                    continue;
                lock (_vivos)
                    _vivos.Remove(nombre);
                await vivo.Agente.DisposeAsync();
                lock (_ultimo)
                    _ultimo.Remove(nombre);
            }
            // Después arrancan los nuevos.
            foreach (var cola in colas.Colas.Where(c => !_vivos.ContainsKey(c.Cola)))
            {
                try
                {
                    var agente = crear(cola, aviso =>
                    {
                        lock (_ultimo)
                            _ultimo[cola.Cola] = aviso;
                    });
                    agente.Iniciar();
                    lock (_vivos)
                        _vivos[cola.Cola] = (cola, agente);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    problemas.Add($"No se pudo empezar a vigilar «{cola.Cola}»: {ex.Message}");
                }
            }
            return problemas;
        }
        finally
        {
            _uno.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _uno.WaitAsync();
        try
        {
            _cerrado = true;
            foreach (var vivo in _vivos.Values.ToList())
                await vivo.Agente.DisposeAsync();
            lock (_vivos)
                _vivos.Clear();
        }
        finally
        {
            _uno.Release();
        }
    }
}
