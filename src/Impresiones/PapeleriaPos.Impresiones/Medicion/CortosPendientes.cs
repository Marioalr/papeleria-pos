namespace PapeleriaPos.Impresiones.Medicion;

/// <summary>
/// Las caras que la impresora cuenta tarde (A3, aprobado por la revisora el 2026-12-09). Una foto lenta en la L5590 puede salir después de
/// que <see cref="PageAuditor"/> cerró su lote: el trabajo queda «corto» (contó 0 de 1) aunque la hoja salió. Aquí quedan esos trabajos
/// cortos, en el orden en que se mandaron, y lo que el contador sube después se les acredita:
/// <list type="bullet">
/// <item>al cerrar un lote, lo que contó la impresora por encima de lo que se esperaba de ese lote (hoy se tiraba);</item>
/// <item>sin lote abierto, cada paso del contador.</item>
/// </list>
/// Un trabajo corto se olvida si pasan <see cref="SinAcreditar"/> sin acreditarle nada o <see cref="Tope"/> desde su cierre. Otro trabajo
/// no cierra la ventana: lo de un lote abierto va primero a ese lote. La base de un lote nuevo nunca queda por debajo de lo ya repartido
/// (<see cref="BaseMinima"/>). Solo acredita: nunca le quita a nadie, así que nunca inventa un faltante en la impresora; por trabajo, un
/// atasco seguido de un trabajo lento puede dejar el chip en la tarjeta equivocada (lo dice el PR). Vive en memoria, como el lote.
/// </summary>
public sealed class CortosPendientes
{
    /// <summary>Sin acreditarle nada en este tiempo, un trabajo corto se olvida.</summary>
    public static readonly TimeSpan SinAcreditar = TimeSpan.FromMinutes(10);

    /// <summary>Desde su cierre, un trabajo corto se olvida a más tardar en este tiempo.</summary>
    public static readonly TimeSpan Tope = TimeSpan.FromMinutes(30);

    /// <summary>Lo que se le acredita a un trabajo corto.</summary>
    public readonly record struct Credito(Guid JobId, int Caras);

    private sealed class Corto(Guid id, int falta, DateTime cierreUtc)
    {
        public Guid Id { get; } = id;
        public int Falta { get; set; } = falta;
        public DateTime CierreUtc { get; } = cierreUtc;
        public DateTime UltimoUtc { get; set; } = cierreUtc;
    }

    private readonly List<Corto> _cortos = [];

    /// <summary>El contador hasta donde ya se repartió (al cerrar un lote o al acreditar); vacío si todavía no.</summary>
    public long? Repartido { get; private set; }

    /// <summary>Cuándo se leyó <see cref="Repartido"/>.</summary>
    public DateTime? RepartidoUtc { get; private set; }

    public bool HayPendientes => _cortos.Count > 0;

    public IReadOnlyList<Guid> Pendientes => [.. _cortos.Select(c => c.Id)];

    /// <summary>
    /// La base de un lote nuevo: nunca por debajo de lo ya repartido (lo de antes ya se contó o se acreditó), pero solo si eso se leyó antes de
    /// <paramref name="hasta"/> (el envío del trabajo menos el margen del reloj, como la base de siempre): si no, el contador ya podría traer
    /// la hoja del trabajo nuevo, y subir la base inventaría un faltante.
    /// </summary>
    public long BaseMinima(long antes, DateTime hasta) => Repartido is { } r && r > antes && RepartidoUtc <= hasta ? r : antes;

    /// <summary>
    /// Se cerró un lote con <paramref name="conteo"/>, contando desde <paramref name="baseDelLote"/> hasta <paramref name="contador"/>. Lo
    /// que sobró va a los cortos de antes (en orden); después, los cortos de este lote quedan pendientes.
    /// </summary>
    public IReadOnlyList<Credito> AlCerrar(IReadOnlyList<PageAuditor.JobCount> conteo, long baseDelLote, long contador, DateTime utc)
    {
        Vencer(utc);
        var sobro = contador - baseDelLote - conteo.Sum(c => (long)c.Counted);
        var creditos = Acreditar(sobro, utc);
        foreach (var c in conteo.Where(c => c.Shortfall))
            _cortos.Add(new Corto(c.JobId, c.Expected - c.Counted, utc));
        (Repartido, RepartidoUtc) = (Math.Max(Repartido ?? contador, contador), utc);
        return creditos;
    }

    /// <summary>
    /// Una lectura sin lote abierto: lo que subió el contador desde lo repartido va a los cortos, menos <paramref name="explicadas"/> (las
    /// copias del panel que se registraron en el POS desde <see cref="RepartidoUtc"/>: esas caras ya tienen dueño).
    /// </summary>
    public IReadOnlyList<Credito> AlLeerSinLote(long contador, DateTime utc, int explicadas = 0)
    {
        Vencer(utc);
        if (Repartido is not { } r || contador <= r || !HayPendientes)
            return [];
        var creditos = Acreditar(contador - r - Math.Max(0, explicadas), utc);
        (Repartido, RepartidoUtc) = (contador, utc);
        return creditos;
    }

    /// <summary>
    /// Un trabajo que ya no espera caras: alguien lo resolvió («No vendida», «Cobrar lo que salió») o ya no está. Sale de los pendientes, y
    /// lo que suba el contador ya no se le acredita (una copia del panel sigue saliendo como tarjeta).
    /// </summary>
    public void Quitar(Guid jobId) => _cortos.RemoveAll(c => c.Id == jobId);

    /// <summary>Se olvida todo (otra impresora en esa dirección, o el lote se descartó).</summary>
    public void Olvidar()
    {
        _cortos.Clear();
        (Repartido, RepartidoUtc) = (null, null);
    }

    private void Vencer(DateTime utc) =>
        _cortos.RemoveAll(c => utc - c.UltimoUtc > SinAcreditar || utc - c.CierreUtc > Tope);

    private List<Credito> Acreditar(long caras, DateTime utc)
    {
        var creditos = new List<Credito>();
        while (caras > 0 && _cortos.Count > 0)
        {
            var c = _cortos[0];
            var da = (int)Math.Min(c.Falta, caras);
            creditos.Add(new Credito(c.Id, da));
            caras -= da;
            c.Falta -= da;
            c.UltimoUtc = utc;
            if (c.Falta == 0)
                _cortos.RemoveAt(0);
        }
        // La ventana de los que siguen pendientes también cuenta desde el último paso acreditado.
        if (creditos.Count > 0)
            foreach (var c in _cortos)
                c.UltimoUtc = utc;
        return creditos;
    }
}
