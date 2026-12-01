namespace PapeleriaPos.Impresiones;

/// <summary>
/// La bitácora de copias y de lo impreso sin PC (docs/propuestas/cuenta-de-copias.md, paso 1; el dueño, 2026-12-01): lo que contaron las
/// impresoras de la sucursal, por hora, al lado de lo que mandaron las PC. Solo junta números: no descuenta nada ni decide qué se cobró (eso
/// lo pone el reporte al lado, y el dueño lo lee).
/// <list type="bullet">
/// <item>Lo que una impresora contó entre dos lecturas va a la hora de la segunda. Si entre ellas pasó más de <see cref="SinLectura"/>, esa hora
/// lo dice («incluye lo de las 9:10 a las 11:40, sin lectura») y queda con un hueco (<see cref="Hora.Huecos"/>): no se compara con lo cobrado.</item>
/// <item>Nunca inventa, con las reglas del contador (<see cref="ConciliacionDelContador"/>): si contesta otra serie, si el contador bajó o si
/// saltó más de lo que se puede imprimir, ese tramo no se cuenta, la hora lo dice y sus copias quedan «sin dato» (no en cero).</item>
/// <item>Las caras copiadas salen de la tabla por función de la impresora (la WF-6590, #243). Si una impresora la dio alguna vez, solo cuentan sus
/// lecturas con la tabla (como las tarjetas del contador): una que llegó sin ella no deja el día sin dato. Si nunca la dio, sus horas con caras
/// no saben cuántas fueron copias: «sin dato» (vacío), no cero. Su total contado sí cuenta.</item>
/// <item>Impreso sin PC = impreso contado − lo de las PC. Si da negativo (un trabajo que la impresora contó en otra hora), se queda en cero
/// con su nota; el total del día lo absorbe.</item>
/// </list>
/// </summary>
public static class BitacoraDeCopias
{
    /// <summary>Más que esto entre dos lecturas con caras: la hora lo dice (el POS estuvo apagado o la impresora fuera de alcance).</summary>
    public static readonly TimeSpan SinLectura = TimeSpan.FromMinutes(70);

    /// <summary>Una lectura de una impresora: su contador total y, si lo dice, el de las copias (y de ellas, a color).</summary>
    public sealed record Lectura(Guid ImpresoraId, DateTime TomadaUtc, long Contador, long? Copias, long? CopiasColor, string? Serie);

    /// <summary>Lo que mandó una PC a una impresora (sus caras: las que contó la impresora si se sabe, si no las del trabajo).</summary>
    public sealed record DeUnaPc(DateTime ImpresoUtc, int Caras);

    /// <summary>
    /// Una hora de la bitácora (<paramref name="Inicio"/>, hora local): lo que contaron las impresoras, las caras copiadas (y de ellas, a color),
    /// lo impreso (lo contado menos las copias), lo que mandaron las PC y lo impreso sin PC. Vacío: «sin dato» (<paramref name="Copiadas"/>,
    /// <paramref name="Impreso"/> y <paramref name="SinPc"/> si una impresora con caras no separa las copias; <paramref name="CopiadasColor"/>
    /// si no dice cuántas copias fueron a color).
    /// </summary>
    /// <param name="ConHuecos">
    /// Lo que no se pudo contar en su hora (horas sin lectura que caen aquí, tramos que no se contaron); también están en <paramref name="Notas"/>.
    /// Con alguno, la hora no se compara con lo cobrado.
    /// </param>
    public sealed record Hora(DateTime Inicio, long Contado, long? Copiadas, long? CopiadasColor, long? Impreso, long DesdePc, long? SinPc,
        IReadOnlyList<string> Notas, IReadOnlyList<string>? ConHuecos = null)
    {
        /// <summary>Las copiadas en blanco y negro, si se sabe cuántas fueron a color.</summary>
        public long? CopiadasBN => Copiadas is { } c && CopiadasColor is { } x ? c - x : null;

        /// <summary>Lo que no se pudo contar en su hora (vacío: nada).</summary>
        public IReadOnlyList<string> Huecos => ConHuecos ?? [];
    }

    /// <summary>
    /// Las horas que tienen lo de la bitácora; las horas en que se leyó alguna impresora (aunque no contara nada); y las horas que quedaron dentro
    /// de un tramo sin lectura (lo copiado en ellas cayó en la hora de la siguiente), con su nota.
    /// </summary>
    public sealed record Resultado(IReadOnlyList<Hora> Horas, IReadOnlySet<DateTime> Leidas, IReadOnlyDictionary<DateTime, string> SinLecturaEn);

    /// <summary>
    /// Las horas de <paramref name="desdeUtc"/> a <paramref name="hastaUtc"/> con algo (contado o de las PC), en orden. <paramref name="lecturas"/>
    /// puede traer una de antes de <paramref name="desdeUtc"/> por impresora: es desde donde se cuenta. <paramref name="aLocal"/> pasa de UTC a
    /// la hora de la tienda.
    /// </summary>
    public static IReadOnlyList<Hora> Armar(IEnumerable<Lectura> lecturas, IEnumerable<DeUnaPc> dePc, DateTime desdeUtc, DateTime hastaUtc,
        Func<DateTime, DateTime> aLocal) => ArmarConLeidas(lecturas, dePc, desdeUtc, hastaUtc, aLocal).Horas;

    /// <summary>Como <see cref="Armar"/>, y además las horas en que se leyó alguna impresora.</summary>
    public static Resultado ArmarConLeidas(IEnumerable<Lectura> lecturas, IEnumerable<DeUnaPc> dePc, DateTime desdeUtc, DateTime hastaUtc,
        Func<DateTime, DateTime> aLocal)
    {
        var horas = new SortedDictionary<DateTime, Acumulado>();
        var leidas = new HashSet<DateTime>();
        var sinLecturaEn = new Dictionary<DateTime, string>();
        DateTime InicioDe(DateTime utc)
        {
            var local = aLocal(utc);
            return new DateTime(local.Year, local.Month, local.Day, local.Hour, 0, 0, local.Kind);
        }
        Acumulado En(DateTime utc)
        {
            var inicio = InicioDe(utc);
            if (!horas.TryGetValue(inicio, out var a))
                horas[inicio] = a = new Acumulado();
            return a;
        }
        string Hhmm(DateTime utc) => aLocal(utc).ToString("H:mm");

        foreach (var impresora in lecturas.GroupBy(l => l.ImpresoraId))
        {
            var todas = impresora.OrderBy(l => l.TomadaUtc).ToList();
            // Si alguna vez dio la tabla de copias, solo sus lecturas con ella (una que llegó sin la tabla no deja todo sin dato).
            var puntos = todas.Any(l => l.Copias is not null) ? todas.Where(l => l.Copias is not null).ToList() : todas;
            foreach (var l in todas.Where(l => l.TomadaUtc >= desdeUtc && l.TomadaUtc < hastaUtc))
                leidas.Add(InicioDe(l.TomadaUtc));
            for (var i = 1; i < puntos.Count; i++)
            {
                var (a, b) = (puntos[i - 1], puntos[i]);
                if (b.TomadaUtc < desdeUtc || b.TomadaUtc >= hastaUtc)
                    continue;
                string? corte = b.Serie is { } s && a.Serie is { } antes && !string.Equals(s, antes, StringComparison.OrdinalIgnoreCase)
                    ? "contestó otra serie"
                    : b.Contador < a.Contador
                        ? "el contador bajó (se cambió o se reinició)"
                        : b.Contador - a.Contador > ConciliacionDelContador.CarasPorMinutoMaximas * Math.Max(0, (b.TomadaUtc - a.TomadaUtc).TotalMinutes)
                          + ConciliacionDelContador.SaltoMinimo
                            ? "el contador saltó más de lo que se puede imprimir"
                            : null;
                if (corte is not null)
                {
                    var cortada = En(b.TomadaUtc);
                    cortada.Huecos.Add($"No se contó de las {Hhmm(a.TomadaUtc)} a las {Hhmm(b.TomadaUtc)}: {corte}.");
                    // Lo de ese tramo no se sabe: las copias de la hora, «sin dato» (no cero).
                    cortada.SinCopias = true;
                    continue;
                }
                var caras = b.Contador - a.Contador;
                // Una lectura sin nada contado no hace hora (sí cuenta como leída).
                if (caras == 0)
                    continue;
                var hora = En(b.TomadaUtc);
                hora.Contado += caras;
                if (b.TomadaUtc - a.TomadaUtc > SinLectura)
                {
                    hora.Huecos.Add($"Incluye lo de las {Hhmm(a.TomadaUtc)} a las {Hhmm(b.TomadaUtc)}, sin lectura.");
                    // Las horas de antes del tramo no saben lo que se copió en ellas: cayó en esta.
                    for (var h = InicioDe(Max(a.TomadaUtc, desdeUtc)); h < InicioDe(b.TomadaUtc); h = h.AddHours(1))
                        sinLecturaEn.TryAdd(h, $"Lo copiado en esta hora cae en la de las {Hhmm(b.TomadaUtc)} (sin lectura de las {Hhmm(a.TomadaUtc)} a las {Hhmm(b.TomadaUtc)}).");
                }
                if (a.Copias is { } ca && b.Copias is { } cb && cb >= ca && cb - ca <= caras)
                {
                    var copias = cb - ca;
                    long? color = a.CopiasColor is { } xa && b.CopiasColor is { } xb && xb >= xa && xb - xa <= copias ? xb - xa : null;
                    hora.Copiadas += copias;
                    if (color is { } c)
                        hora.CopiadasColor += c;
                    else if (copias > 0)
                        hora.SinColor = true;
                }
                else
                    hora.SinCopias = true;
            }
        }

        foreach (var trabajo in dePc.Where(t => t.ImpresoUtc >= desdeUtc && t.ImpresoUtc < hastaUtc))
            En(trabajo.ImpresoUtc).DesdePc += trabajo.Caras;

        foreach (var (inicio, nota) in sinLecturaEn)
            if (horas.TryGetValue(inicio, out var a) && !a.Huecos.Contains(nota))
                a.Huecos.Add(nota);
        var lista = horas.Select(h =>
        {
            var a = h.Value;
            long? impreso = a.SinCopias ? null : a.Contado - a.Copiadas;
            var notas = a.Huecos.ToList();
            if (impreso is { } i && i < a.DesdePc)
                notas.Add($"La impresora contó {a.DesdePc - i} menos de lo que mandaron las PC en esta hora.");
            return new Hora(h.Key, a.Contado, a.SinCopias ? null : a.Copiadas, a.SinCopias || a.SinColor ? null : a.CopiadasColor, impreso, a.DesdePc,
                impreso is { } x ? Math.Max(0, x - a.DesdePc) : null, notas, a.Huecos.ToList());
        }).ToList();
        return new Resultado(lista, leidas, sinLecturaEn);
    }

    private static DateTime Max(DateTime a, DateTime b) => a > b ? a : b;

    /// <summary>
    /// El total de unas horas (el día): «sin dato» si alguna lo es; lo sin PC, del total (lo negativo de una hora se absorbe). Hereda los huecos
    /// de sus horas (y con ellos, no se compara con lo cobrado).
    /// </summary>
    public static Hora Total(DateTime inicio, IReadOnlyCollection<Hora> horas)
    {
        long? Suma(Func<Hora, long?> f) => horas.All(h => f(h) is not null) ? horas.Sum(h => f(h)!.Value) : null;
        var impreso = Suma(h => h.Impreso);
        var desdePc = horas.Sum(h => h.DesdePc);
        var huecos = horas.SelectMany(h => h.Huecos).ToList();
        var notas = huecos.ToList();
        if (impreso is { } i && i < desdePc)
            notas.Add($"La impresora contó {desdePc - i} menos de lo que mandaron las PC.");
        return new Hora(inicio, horas.Sum(h => h.Contado), Suma(h => h.Copiadas), Suma(h => h.CopiadasColor), impreso, desdePc,
            impreso is { } x ? Math.Max(0, x - desdePc) : null, notas, huecos);
    }

    private sealed class Acumulado
    {
        public long Contado, Copiadas, CopiadasColor, DesdePc;
        public bool SinCopias, SinColor;
        public List<string> Huecos { get; } = [];
    }
}
