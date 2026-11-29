using System.Collections.Concurrent;

namespace PapeleriaPos.Impresiones.Servicio;

/// <summary>
/// Las impresiones que lleva un ticket del celular (2026-11-28), solo para que F2 lo diga: el dueño decidió que se marquen «solo
/// simbólicamente» (en gris o con un símbolo, y se pueden seguir eligiendo). La marca avisa, no aparta: si dos tickets llevan la misma, el
/// cobro de la segunda no pasa (409) y la app avisa lo que ya se había cobrado o se cobró después (con
/// <c>GET /api/cajas/{id}/impresiones/estado</c>).
/// <para>
/// Vive en memoria del servicio: cada ticket (su Id) con lo último que dijo que lleva, al cotizar con su Id o al mandarlo. Se suelta al cobrar
/// ese ticket, al cotizarlo otra vez sin ellas, o sola a las <see cref="Dura"/>. Si el servicio se reinicia, las marcas se pierden (no
/// cambian nada del cobro).
/// </para>
/// </summary>
public sealed class ImpresionesEnElCelular(TimeProvider reloj)
{
    /// <summary>Cuánto dura la marca sin que el celular vuelva a decir que la lleva.</summary>
    public static readonly TimeSpan Dura = TimeSpan.FromHours(2);

    private sealed record Ticket(string Celular, IReadOnlyList<Guid> DelModulo, IReadOnlyList<long> DeControlPrint, DateTimeOffset Hasta);

    private readonly ConcurrentDictionary<Guid, Ticket> _tickets = new();
    private long _version;

    /// <summary>Cambia cada vez que cambia una marca: la firma de lo que falta cobrar la lleva, para que F2 y el celular vuelvan a leer.</summary>
    public long Version => Interlocked.Read(ref _version);

    /// <summary>Lo que lleva ahora ese ticket del celular (sin nada, se suelta).</summary>
    public void Poner(Guid ticketId, string celular, IReadOnlyCollection<Guid> delModulo, IReadOnlyCollection<long> deControlPrint)
    {
        if (delModulo.Count == 0 && deControlPrint.Count == 0)
        {
            Soltar(ticketId);
            return;
        }
        var nuevo = new Ticket(celular, [.. delModulo.Distinct()], [.. deControlPrint.Distinct()], reloj.GetUtcNow() + Dura);
        var antes = _tickets.TryGetValue(ticketId, out var a) ? a : null;
        _tickets[ticketId] = nuevo;
        if (antes is null || !antes.DelModulo.SequenceEqual(nuevo.DelModulo) || !antes.DeControlPrint.SequenceEqual(nuevo.DeControlPrint)
            || antes.Celular != nuevo.Celular)
            Interlocked.Increment(ref _version);
    }

    /// <summary>Ese ticket ya no lleva impresiones (se cobró o se quitaron).</summary>
    public void Soltar(Guid ticketId)
    {
        if (_tickets.TryRemove(ticketId, out _))
            Interlocked.Increment(ref _version);
    }

    /// <summary>El celular en cuyo ticket va esa impresión del módulo (el más reciente); vacío si en ninguno.</summary>
    public string? De(Guid impresionId) => Vigentes().Where(t => t.DelModulo.Contains(impresionId)).OrderByDescending(t => t.Hasta).FirstOrDefault()?.Celular;

    /// <summary>El celular en cuyo ticket va esa tarjeta de Control Print; vacío si en ninguno.</summary>
    public string? DeControlPrint(long id) => Vigentes().Where(t => t.DeControlPrint.Contains(id)).OrderByDescending(t => t.Hasta).FirstOrDefault()?.Celular;

    private IEnumerable<Ticket> Vigentes()
    {
        var ahora = reloj.GetUtcNow();
        foreach (var (id, t) in _tickets)
        {
            if (t.Hasta > ahora)
                yield return t;
            else if (_tickets.TryRemove(id, out _))
                Interlocked.Increment(ref _version);
        }
    }

    /// <summary>Las impresiones del módulo con su marca («Celular de Luis»), si la tienen.</summary>
    public IReadOnlyList<Contratos.ImpresionPorCobrarDto> Marcar(IEnumerable<Contratos.ImpresionPorCobrarDto> impresiones) =>
        [.. impresiones.Select(i => De(i.Id) is { } celular ? i with { EnTicketDe = celular } : i)];

    /// <summary>La cola de Control Print con la marca de cada tarjeta; su versión cambia con las marcas.</summary>
    public Contratos.ColaControlPrintDto Marcar(Contratos.ColaControlPrintDto cola) => cola with
    {
        Trabajos = [.. cola.Trabajos.Select(t => DeControlPrint(t.Id) is { } celular ? t with { EnTicketDe = celular } : t)],
        Version = cola.Version == 0 ? 0 : unchecked(cola.Version * 31 + Version),
    };
}
