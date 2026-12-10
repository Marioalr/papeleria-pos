using PapeleriaPos.Impresiones.Medicion;

namespace PapeleriaPos.Impresiones.Pruebas;

/// <summary>
/// Una línea de tiempo de la impresora, segundo a segundo, con <see cref="PageAuditor"/> y <see cref="CortosPendientes"/> de verdad y las
/// lecturas como las hace VigilanciaImpresora (A3, 2026-12-09; revisión del #401):
/// <list type="bullet">
/// <item>sin las tarjetas «Copias o celular»: 90 s después de registrar un trabajo que abre lote, luego cada 30 s mientras el lote lo pide,
/// más la periódica de 5 min; con cortos pendientes y sin lote, cada 30 s;</item>
/// <item>con ellas, además cada 10 s mientras hay lote abierto o cortos pendientes;</item>
/// <item>un lote nuevo tiene sus 90 s aunque haya cortos pendientes (R3).</item>
/// </list>
/// La base de un lote nuevo es la última lectura guardada 2 min antes del envío (con el reloj de la PC que lo mandó), con
/// <see cref="CortosPendientes.BaseMinima"/>. Todo inventado: tiempos, contadores y relojes.
/// </summary>
internal static class LineaDeTiempo
{
    private static readonly DateTime T0 = new(2026, 12, 9, 12, 0, 0, DateTimeKind.Utc);

    /// <summary>Un trabajo: cuándo se mandó, cuántas caras, y cuántos segundos tardó en registrarse (el agente lo manda al terminar).</summary>
    public readonly record struct Trabajo(int Envio, int Caras, int Registro = 0);

    /// <summary>
    /// Lo que cuenta cada trabajo al final (−1: nunca se verificó) y cuánto se adelantó lo contado al contador en algún momento de la línea.
    /// </summary>
    /// <param name="Exceso">Al final, lo contado menos lo que subió el contador (más de cero: una hoja contó dos veces).</param>
    public sealed record Resultado(int[] Contadas, long Adelanto, long Exceso);

    /// <param name="a3">Sin A3: como hoy (lo que sobra se tira y la base es la lectura de siempre).</param>
    /// <param name="relojDeLaPc">Segundos que el reloj de la PC que manda va adelantado (negativo: atrasado).</param>
    public static Resultado Correr(IReadOnlyList<Trabajo> trabajos, IReadOnlyList<int> pasos, bool tarjetas, bool a3 = true, int relojDeLaPc = 0,
        Action<string>? traza = null)
    {
        var auditor = new PageAuditor();
        var cortos = new CortosPendientes();
        // Las lecturas periódicas de antes: con el reloj de una PC atrasado, el primer trabajo también tiene su base.
        var guardadas = new List<(int T, long C)> { (-500, 1000), (-200, 1000) };
        var ids = trabajos.Select(_ => Guid.NewGuid()).ToArray();
        var contadas = new int?[trabajos.Count];
        long Contador(int s) => 1000 + pasos.Count(p => p <= s);
        int? pronto = null;
        var periodica = 100;
        long adelanto = 0;
        int Indice(Guid id) => Array.IndexOf(ids, id);
        void Acreditar(IEnumerable<CortosPendientes.Credito> creditos)
        {
            foreach (var c in creditos)
                contadas[Indice(c.JobId)] = Math.Min(trabajos[Indice(c.JobId)].Caras, contadas[Indice(c.JobId)]!.Value + c.Caras);
        }
        var fin = trabajos.Max(t => t.Envio + t.Registro) + 3000;
        for (var s = 0; s <= fin; s++)
        {
            for (var j = 0; j < trabajos.Count; j++)
                if (trabajos[j].Envio + trabajos[j].Registro == s)
                {
                    // Lo que dice la PC: su envío, con su reloj, menos el margen de 2 min.
                    var hasta = trabajos[j].Envio + relojDeLaPc - 120;
                    long? antes = guardadas.Where(g => g.T <= hasta).Select(g => (long?)g.C).LastOrDefault();
                    var abria = !auditor.IsOpen;
                    var base0 = antes is { } a ? (a3 ? cortos.BaseMinima(a, T0.AddSeconds(hasta)) : a) : (long?)null;
                    traza?.Invoke($"{s}: trabajo {j} registrado; lectura antes {antes}, base {base0}{(auditor.IsOpen ? " (lote ya abierto)" : "")}");
                    auditor.JobDetected(ids[j], base0, T0.AddSeconds(s));
                    auditor.JobFinished(T0.AddSeconds(s));
                    if (abria && a3 && cortos.HayPendientes)
                        pronto = null;
                    if (pronto is null || s + 90 < pronto)
                        pronto = s + 90;
                }
            var rapida = tarjetas && (auditor.IsOpen || (a3 && cortos.HayPendientes)) && s % 10 == 0 && s > 0;
            if (s != periodica && s != pronto && !rapida)
                continue;
            if (s == periodica || s == pronto)
            {
                // Una lectura completa también corre la periódica, como en la vigilancia.
                (periodica, pronto) = (s + 300, null);
                guardadas.Add((s, Contador(s)));
            }
            else if (guardadas[^1].C != Contador(s))
                guardadas.Add((s, Contador(s)));
            var contador = Contador(s);
            PageAuditor.JobInfo Info(Guid id) => new(trabajos[Indice(id)].Caras, true, true);
            if (a3)
                cortos.Vencer(T0.AddSeconds(s));
            if (auditor.IsOpen)
            {
                var baseDelLote = auditor.Baseline!.Value;
                if (auditor.OnCounter(contador, T0.AddSeconds(s), Info) is { } cerrado)
                {
                    foreach (var x in cerrado)
                        contadas[Indice(x.JobId)] = x.Counted;
                    traza?.Invoke($"{s}: cierra el lote, base {baseDelLote}, contador {contador}: {string.Join(", ", cerrado.Select(x => $"{Indice(x.JobId)}={x.Counted}"))}");
                    if (a3)
                    {
                        var creditos = cortos.AlCerrar(cerrado, baseDelLote, contador, T0.AddSeconds(s));
                        traza?.Invoke($"{s}:   al cerrar acredita {string.Join(", ", creditos.Select(c => $"{Indice(c.JobId)}+{c.Caras}"))}");
                        Acreditar(creditos);
                    }
                }
                else if (auditor.WantsReading(Info) && pronto is null)
                    pronto = s + 30;
            }
            else if (a3 && cortos.HayPendientes)
            {
                var creditos = cortos.AlLeerSinLote(contador, T0.AddSeconds(s));
                if (creditos.Count > 0)
                    traza?.Invoke($"{s}: sin lote, contador {contador}: acredita {string.Join(", ", creditos.Select(c => $"{Indice(c.JobId)}+{c.Caras}"))}");
                Acreditar(creditos);
            }
            if (a3 && cortos.HayPendientes && !auditor.IsOpen && pronto is null)
                pronto = s + 30;
            adelanto = Math.Max(adelanto, contadas.Sum(c => c ?? 0) - (contador - 1000));
        }
        return new Resultado([.. contadas.Select(c => c ?? -1)], adelanto, contadas.Sum(c => c ?? 0) - pasos.Count);
    }
}
