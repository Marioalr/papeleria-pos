using PapeleriaPos.Impresiones.Medicion;

namespace PapeleriaPos.Impresiones.Pruebas;

/// <summary>
/// Las caras que la impresora cuenta tarde (A3, 2026-12-09): las siete líneas de tiempo de la propuesta, con <see cref="PageAuditor"/> y
/// <see cref="CortosPendientes"/> de verdad y las lecturas como las hace VigilanciaImpresora. Sin las tarjetas «Copias o celular»: 90 s
/// después de registrar, luego cada 30 s, más la periódica de 5 min; con ellas, además cada 10 s mientras hay lote abierto o cortos
/// pendientes. La base de un lote nuevo es la última lectura guardada 2 min antes del envío, sin bajar de lo ya repartido. Cada hoja de foto
/// sale 100 s después de la anterior: inventado, todavía no se ha medido.
/// </summary>
public sealed class CortosPendientesTests
{
    private static readonly DateTime T0 = new(2026, 12, 9, 12, 0, 0, DateTimeKind.Utc);

    /// <summary>Corre una línea de tiempo y da lo que cuenta cada trabajo al final.</summary>
    private static int[] Correr((int Envio, int Caras)[] trabajos, int[] pasos, bool tarjetas)
    {
        var auditor = new PageAuditor();
        var cortos = new CortosPendientes();
        var guardadas = new List<(int T, long C)> { (-200, 1000) };
        var ids = trabajos.Select(_ => Guid.NewGuid()).ToArray();
        var contadas = new int?[trabajos.Length];
        long Contador(int s) => 1000 + pasos.Count(p => p <= s);
        int? pronto = null;
        var periodica = 100;
        int Indice(Guid id) => Array.IndexOf(ids, id);
        void Acreditar(IEnumerable<CortosPendientes.Credito> creditos)
        {
            foreach (var c in creditos)
                contadas[Indice(c.JobId)] = Math.Min(trabajos[Indice(c.JobId)].Caras, contadas[Indice(c.JobId)]!.Value + c.Caras);
        }
        for (var s = 0; s <= 2400; s++)
        {
            for (var j = 0; j < trabajos.Length; j++)
                if (trabajos[j].Envio == s)
                {
                    var hasta = T0.AddSeconds(s - 120);
                    long? antes = guardadas.Where(g => g.T <= s - 120).Select(g => (long?)g.C).LastOrDefault();
                    auditor.JobDetected(ids[j], antes is { } a ? cortos.BaseMinima(a, hasta) : null, T0.AddSeconds(s));
                    auditor.JobFinished(T0.AddSeconds(s));
                    if (pronto is null || s + 90 < pronto)
                        pronto = s + 90;
                }
            var rapida = tarjetas && (auditor.IsOpen || cortos.HayPendientes) && s % 10 == 0 && s > 0;
            if (s != periodica && s != pronto && !rapida)
                continue;
            if (s == periodica || s == pronto)
            {
                (periodica, pronto) = (s + 300, null);
                guardadas.Add((s, Contador(s)));
            }
            else if (guardadas[^1].C != Contador(s))
                guardadas.Add((s, Contador(s)));
            var contador = Contador(s);
            PageAuditor.JobInfo Info(Guid id) => new(trabajos[Indice(id)].Caras, true, true);
            if (auditor.IsOpen)
            {
                var baseDelLote = auditor.Baseline!.Value;
                if (auditor.OnCounter(contador, T0.AddSeconds(s), Info) is { } cerrado)
                {
                    foreach (var x in cerrado)
                        contadas[Indice(x.JobId)] = x.Counted;
                    Acreditar(cortos.AlCerrar(cerrado, baseDelLote, contador, T0.AddSeconds(s)));
                }
                else if (auditor.WantsReading(Info) && pronto is null)
                    pronto = s + 30;
            }
            else if (cortos.HayPendientes)
                Acreditar(cortos.AlLeerSinLote(contador, T0.AddSeconds(s)));
            if (cortos.HayPendientes && pronto is null)
                pronto = s + 30;
        }
        // Nunca inventa un faltante en la impresora: lo contado nunca pasa de lo que subió el contador.
        Assert.True(contadas.Sum(c => c ?? 0) <= pasos.Length);
        return [.. contadas.Select(c => c ?? -1)];
    }

    public static TheoryData<string, (int, int)[], int[], int[]> LineasDeTiempo => new()
    {
        { "1 cara lenta", [(0, 1)], [100], [1] },
        { "5 fotos, 5 trabajos cada 20 s", [(0, 1), (20, 1), (40, 1), (60, 1), (80, 1)], [100, 200, 300, 400, 500], [1, 1, 1, 1, 1] },
        { "5 fotos, 5 trabajos cada 60 s", [(0, 1), (60, 1), (120, 1), (180, 1), (240, 1)], [100, 200, 300, 400, 500], [1, 1, 1, 1, 1] },
        { "1 trabajo de 5 caras lentas", [(0, 5)], [100, 200, 300, 400, 500], [5] },
        { "atasco y otro bueno a los 180 s", [(0, 1), (180, 1)], [200], [0, 1] },
        // La séptima: el bueno es lento y su hoja sale después de que cerró su lote. Queda 1 y 0: el chip en la tarjeta equivocada. Nunca
        // inventar un faltante se cumple en la impresora, no en cada trabajo; solo el estado de la impresora (B) distingue estos dos.
        { "atasco y otro bueno pero lento", [(0, 1), (180, 1)], [300], [1, 0] },
    };

    [Theory]
    [MemberData(nameof(LineasDeTiempo))]
    public void Sin_tarjetas(string caso, (int, int)[] trabajos, int[] pasos, int[] esperado) =>
        Assert.True(esperado.SequenceEqual(Correr(trabajos, pasos, tarjetas: false)), caso);

    [Theory]
    [MemberData(nameof(LineasDeTiempo))]
    public void Con_tarjetas(string caso, (int, int)[] trabajos, int[] pasos, int[] esperado) =>
        Assert.True(esperado.SequenceEqual(Correr(trabajos, pasos, tarjetas: true)), caso);

    [Fact]
    public void Una_copia_del_panel_dentro_de_la_ventana_tapa_un_atasco()
    {
        // Lo que cuesta A3, dicho: sin otro trabajo, una copia a los 300 s se le acredita al atascado.
        Assert.Equal([1], Correr([(0, 1)], [300], tarjetas: false));
    }

    private static PageAuditor.JobCount Corto(Guid id, int esperadas = 1) => new(id, esperadas, 0);

    [Fact]
    public void Sin_acreditarle_nada_en_10_minutos_o_a_los_30_del_cierre_se_olvida()
    {
        var cortos = new CortosPendientes();
        var a = Guid.NewGuid();
        cortos.AlCerrar([Corto(a)], 1000, 1000, T0);
        Assert.Empty(cortos.AlLeerSinLote(1000, T0.AddMinutes(9)));
        Assert.True(cortos.HayPendientes);
        Assert.Empty(cortos.AlLeerSinLote(1001, T0.AddMinutes(10).AddSeconds(1)));
        Assert.False(cortos.HayPendientes);

        // Cinco caras que salen cada 8 minutos: la ventana cuenta desde el último paso, pero con tope de 30 minutos desde el cierre.
        var b = Guid.NewGuid();
        cortos.AlCerrar([Corto(b, 5)], 2000, 2000, T0);
        var acreditadas = 0;
        for (var i = 1; i <= 5; i++)
            acreditadas += cortos.AlLeerSinLote(2000 + i, T0.AddMinutes(8 * i)).Sum(c => c.Caras);
        Assert.Equal(3, acreditadas);
        Assert.False(cortos.HayPendientes);
    }

    [Fact]
    public void Lo_resuelto_sale_de_los_pendientes_y_lo_que_sube_va_al_siguiente()
    {
        var cortos = new CortosPendientes();
        var (noVendida, cobrada) = (Guid.NewGuid(), Guid.NewGuid());
        cortos.AlCerrar([Corto(noVendida), Corto(cobrada)], 1000, 1000, T0);
        cortos.Quitar(noVendida);
        Assert.Equal([new CortosPendientes.Credito(cobrada, 1)], cortos.AlLeerSinLote(1001, T0.AddSeconds(30)));
        // Ya sin pendientes, lo que sube no se le acredita a nadie (sale como copia en sus tarjetas).
        Assert.Empty(cortos.AlLeerSinLote(1002, T0.AddSeconds(60)));
    }

    [Fact]
    public void La_base_minima_solo_si_lo_repartido_se_leyo_antes_del_envio()
    {
        var cortos = new CortosPendientes();
        Assert.Equal(990, cortos.BaseMinima(990, T0));
        cortos.AlCerrar([], 990, 1000, T0);
        Assert.Equal(1000, cortos.BaseMinima(990, T0.AddSeconds(1)));
        Assert.Equal(1005, cortos.BaseMinima(1005, T0.AddSeconds(1)));
        // Leído después del envío (menos el margen): el contador ya podría traer la hoja nueva, y subir la base inventaría un faltante.
        Assert.Equal(990, cortos.BaseMinima(990, T0.AddSeconds(-1)));
    }

    [Fact]
    public void Las_copias_registradas_en_el_POS_no_se_le_acreditan_a_un_corto()
    {
        var cortos = new CortosPendientes();
        var corto = Guid.NewGuid();
        cortos.AlCerrar([Corto(corto)], 1000, 1000, T0);
        // Subió 3 y el POS registró 3 copias del panel: ya tienen dueño.
        Assert.Empty(cortos.AlLeerSinLote(1003, T0.AddSeconds(30), explicadas: 3));
        Assert.True(cortos.HayPendientes);
        Assert.Equal([new CortosPendientes.Credito(corto, 1)], cortos.AlLeerSinLote(1004, T0.AddSeconds(60), explicadas: 0));
    }
}
