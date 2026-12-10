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
/// (<see cref="BaseMinima"/>) ni de lo que ya se les acreditó a los cortos por encima de su base. Las copias del panel nunca se acreditan:
/// con el contador de copias de la impresora, lo que subió; sin él, las registradas en el POS.
/// <para>
/// Solo acredita: nunca le quita a nadie, así que nunca inventa un faltante. Lo que sí puede pasar, con trabajos lentos y un atasco de
/// verdad: el chip queda en la tarjeta equivocada, o en ninguna (la hoja de un trabajo lento que salió después de cerrar su lote se le
/// acredita al atascado). En unas pocas líneas (15–25 de 20 000 al azar con un atasco; hoy, miles) una hoja todavía cuenta dos veces: la
/// base de un lote sube solo lo que seguro está arriba de su lectura. Vive en memoria, como el lote.
/// </para>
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

    /// <summary>
    /// Lo repartido (revisión del #401, R4): <c>Caras</c> caras que estaban entre <c>Desde</c> y el contador de ese momento, las que contó
    /// un lote al cerrar (desde su base) o las que se les acreditaron a los cortos. Con eso, la base de un lote nuevo sube lo que ya tiene
    /// dueño por encima de ella, y esa hoja no cuenta dos veces. Lo que se tiró no: podría ser la hoja del trabajo nuevo.
    /// </summary>
    private readonly List<(long Desde, long Caras, DateTime Utc)> _repartidas = [];

    /// <summary>Lo repartido se recuerda esto (la base de un lote es la lectura de unos minutos antes).</summary>
    private static readonly TimeSpan Recordar = TimeSpan.FromHours(1);

    /// <summary>El contador hasta donde ya se repartió (al cerrar un lote o al acreditar); vacío si todavía no.</summary>
    public long? Repartido { get; private set; }

    /// <summary>Cuándo se leyó <see cref="Repartido"/>.</summary>
    public DateTime? RepartidoUtc { get; private set; }

    /// <summary>El contador de copias del panel en esa lectura (vacío si la impresora no lo da).</summary>
    public long? RepartidoCopias { get; private set; }

    public bool HayPendientes => _cortos.Count > 0;

    public IReadOnlyList<Guid> Pendientes => [.. _cortos.Select(c => c.Id)];

    /// <summary>
    /// La base de un lote nuevo: nunca por debajo de lo ya repartido (lo de antes ya se contó o se acreditó), pero solo si eso se leyó antes de
    /// <paramref name="hasta"/> (el envío del trabajo menos el margen del reloj, como la base de siempre): si no, el contador ya podría traer
    /// la hoja del trabajo nuevo, y subir la base inventaría un faltante.
    /// </summary>
    /// <remarks>
    /// Si lo repartido se leyó después (revisión del #401, R4), la base sube solo lo ya repartido que seguro está por encima de
    /// <paramref name="antes"/>: de cada reparto (lo que contó un lote, o lo que se acreditó), sus caras menos las que cabían entre su
    /// <c>Desde</c> y <paramref name="antes"/>; nunca más que hasta <see cref="Repartido"/>. Lo que se tiró no sube la base. No usa relojes:
    /// con el de una PC atrasado, o un trabajo registrado tarde, la hoja del trabajo nuevo pudo ya tener otro dueño (el faltante cambia de
    /// tarjeta), pero el total sigue dentro del contador. Medido en 40 000 líneas al azar sin atasco (#401): nunca marca una línea que hoy no se marca.
    /// </remarks>
    public long BaseMinima(long antes, DateTime hasta)
    {
        if (Repartido is { } r && r > antes && RepartidoUtc <= hasta)
            return r;
        // De cada reparto, las caras que seguro quedan arriba de «antes» (si no cabían todas entre su Desde y «antes»); nunca más de lo
        // repartido, por si una hoja se contó dos veces.
        var arriba = _repartidas.Sum(a => Math.Max(0, a.Caras - Math.Max(0, antes - a.Desde)));
        return antes + Math.Min(arriba, Math.Max(0, (Repartido ?? antes) - antes));
    }

    /// <summary>
    /// Desde dónde cuenta lo que sobra al cerrar un lote con esa base: lo ya repartido, si está más arriba. Con su hora y su contador de
    /// copias, para saber qué copias del panel hubo desde ahí.
    /// </summary>
    public (DateTime? Utc, long? Copias) DesdeDondeSobra(long baseDelLote, DateTime? baseUtc, long? baseCopias) =>
        Repartido is { } r && r >= baseDelLote ? (RepartidoUtc, RepartidoCopias) : (baseUtc, baseCopias);

    /// <summary>
    /// Se cerró un lote con <paramref name="conteo"/>, contando desde <paramref name="baseDelLote"/> hasta <paramref name="contador"/>. Lo
    /// que sobró va a los cortos de antes (en orden); después, los cortos de este lote quedan pendientes.
    /// </summary>
    /// <param name="explicadas">
    /// Las copias del panel desde <see cref="DesdeDondeSobra"/> (las que subió el contador de copias, o sin él las registradas en el POS):
    /// no son de ningún corto (revisión del #401, R2).
    /// </param>
    /// <param name="copias">El contador de copias de esta lectura, si la impresora lo da.</param>
    public IReadOnlyList<Credito> AlCerrar(IReadOnlyList<PageAuditor.JobCount> conteo, long baseDelLote, long contador, DateTime utc,
        long explicadas = 0, long? copias = null)
    {
        Vencer(utc);
        // Desde lo ya repartido, si está más arriba que la base (revisión del #401, R1): eso ya se contó o se acreditó.
        var desde = Math.Max(baseDelLote, Repartido ?? baseDelLote);
        var sobro = contador - desde - conteo.Sum(c => (long)c.Counted) - Math.Max(0, explicadas);
        var creditos = Acreditar(sobro, desde, utc);
        if (conteo.Sum(c => (long)c.Counted) is > 0 and var contadas)
            _repartidas.Add((baseDelLote, contadas, utc));
        foreach (var c in conteo.Where(c => c.Shortfall))
            _cortos.Add(new Corto(c.JobId, c.Expected - c.Counted, utc));
        (Repartido, RepartidoUtc, RepartidoCopias) = (Math.Max(Repartido ?? contador, contador), utc, copias);
        return creditos;
    }

    /// <summary>
    /// Una lectura sin lote abierto: lo que subió el contador desde lo repartido va a los cortos, menos <paramref name="explicadas"/> (las
    /// copias del panel desde <see cref="RepartidoUtc"/>: lo que subió el contador de copias, o sin él las registradas en el POS).
    /// </summary>
    public IReadOnlyList<Credito> AlLeerSinLote(long contador, DateTime utc, long explicadas = 0, long? copias = null)
    {
        Vencer(utc);
        if (Repartido is not { } r || contador <= r || !HayPendientes)
            return [];
        var creditos = Acreditar(contador - r - Math.Max(0, explicadas), r, utc);
        (Repartido, RepartidoUtc, RepartidoCopias) = (contador, utc, copias);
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
        _repartidas.Clear();
        (Repartido, RepartidoUtc, RepartidoCopias) = (null, null, null);
    }

    /// <summary>
    /// Olvida lo vencido. Se llama con cada lectura, también sin contador (revisión del #401): si no, una impresora que contesta sin él
    /// dejaría los cortos pendientes, y la lectura de cada 30 s, para siempre.
    /// </summary>
    public void Vencer(DateTime utc)
    {
        _cortos.RemoveAll(c => utc - c.UltimoUtc > SinAcreditar || utc - c.CierreUtc > Tope);
        _repartidas.RemoveAll(a => utc - a.Utc > Recordar);
    }

    private List<Credito> Acreditar(long caras, long desde, DateTime utc)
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
        {
            foreach (var c in _cortos)
                c.UltimoUtc = utc;
            _repartidas.Add((desde, creditos.Sum(c => (long)c.Caras), utc));
        }
        return creditos;
    }
}
