using PapeleriaPos.Impresiones.Medicion;

namespace PapeleriaPos.Impresiones.Pruebas;

/// <summary>
/// Las caras que la impresora cuenta tarde (A3, 2026-12-09; revisión del #401): las líneas de tiempo de la propuesta y de la revisión, con
/// <see cref="LineaDeTiempo"/> (<see cref="PageAuditor"/> y <see cref="CortosPendientes"/> de verdad, las lecturas como las hace
/// VigilanciaImpresora). Cada hoja de foto sale 100 s después de la anterior: inventado, todavía no se ha medido.
/// </summary>
public sealed class CortosPendientesTests
{
    private static readonly DateTime T0 = new(2026, 12, 9, 12, 0, 0, DateTimeKind.Utc);

    private static int[] Correr((int Envio, int Caras)[] trabajos, int[] pasos, bool tarjetas) =>
        LineaDeTiempo.Correr([.. trabajos.Select(t => new LineaDeTiempo.Trabajo(t.Envio, t.Caras))], pasos, tarjetas).Contadas;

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
        // R1: una impresora rápida y el primero atascado. Lo que sobra al cerrar cuenta desde lo ya repartido: la hoja del segundo no se le
        // vuelve a acreditar al atascado.
        { "R1: rápida, atasco en el 1.º", [(0, 1), (100, 1), (200, 1)], [105, 205], [0, 1, 1] },
        // R4: cinco fotos lentas y falta una hoja. Hoy 0,0,1,1,0; sin subir la base por lo ya repartido, A3 llegaba a 1,1,1,1,1 con cuatro hojas.
        { "R4: 5 fotos cada 60 s, falta una hoja", [(0, 1), (60, 1), (120, 1), (180, 1), (240, 1)], [100, 200, 300, 400], [1, 1, 1, 1, 0] },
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

    [Theory]
    [InlineData(-90)]
    [InlineData(-60)]
    [InlineData(60)]
    [InlineData(90)]
    public void Con_el_reloj_de_la_PC_movido_el_faltante_no_desaparece(int reloj)
    {
        LineaDeTiempo.Trabajo[] fotos = [new(0, 1), new(60, 1), new(120, 1), new(180, 1), new(240, 1)];
        foreach (var tarjetas in new[] { false, true })
        {
            var r = LineaDeTiempo.Correr(fotos, [100, 200, 300, 400], tarjetas, relojDeLaPc: reloj);
            Assert.Equal([1, 1, 1, 1, 0], r.Contadas);
            Assert.Equal(0, r.Adelanto);
        }
    }

    /// <summary>
    /// Lo que A3 promete, línea por línea (revisión del #401, R4): sin un atasco, nunca marca un trabajo corto en una línea que hoy no se
    /// marca; con uno, lo marca más que hoy. Líneas al azar de 2–6 trabajos de 1–4 caras, 5–150 s por cara, registrados hasta 60 s tarde y
    /// con el reloj de la PC hasta 2 min movido; en la mitad, la primera cara de un trabajo no sale.
    /// </summary>
    [Fact]
    public void Al_azar_nunca_marca_una_linea_que_hoy_no_se_marca()
    {
        var rnd = new Random(401);
        var (atascos, hoyLos, a3Los) = (0, 0, 0);
        for (var k = 0; k < 1500; k++)
        {
            var t = new List<LineaDeTiempo.Trabajo>();
            var cuantos = rnd.Next(2, 7);
            for (int i = 0, envio = 0; i < cuantos; i++, envio += rnd.Next(5, 151))
                t.Add(new(envio, rnd.Next(1, 5), rnd.Next(0, 61)));
            var (paso, reloj, tarjetas, atascado) = (rnd.Next(5, 151), rnd.Next(-120, 121), rnd.Next(2) == 0, rnd.Next(2) == 0 ? -1 : rnd.Next(t.Count));
            var pasos = new List<int>();
            for (int i = 0, libre = 0; i < t.Count; i++)
                for (var c = 0; c < t[i].Caras; c++)
                    if ((libre = Math.Max(libre, t[i].Envio) + paso) > 0 && (i != atascado || c > 0))
                        pasos.Add(libre);
            bool Marcada(LineaDeTiempo.Resultado r) => r.Contadas.Where((c, i) => c >= 0 && c < t[i].Caras).Any();
            var hoy = LineaDeTiempo.Correr(t, pasos, tarjetas, a3: false, relojDeLaPc: reloj);
            var a3 = LineaDeTiempo.Correr(t, pasos, tarjetas, relojDeLaPc: reloj);
            if (atascado < 0)
            {
                Assert.False(Marcada(a3) && !Marcada(hoy), $"línea {k}");
                continue;
            }
            (atascos, hoyLos, a3Los) = (atascos + 1, hoyLos + (Marcada(hoy) ? 1 : 0), a3Los + (Marcada(a3) ? 1 : 0));
        }
        Assert.True(a3Los > hoyLos && a3Los > atascos * 99 / 100, $"de {atascos} atascos, hoy se ven {hoyLos} y con A3 {a3Los}");
    }

    [Fact]
    public void La_base_sube_por_lo_ya_repartido_arriba_de_ella_y_nunca_mas_que_lo_repartido()
    {
        var cortos = new CortosPendientes();
        var (a, b) = (Guid.NewGuid(), Guid.NewGuid());
        // Un lote de 1000 contó 1 (b) y dejó a «a» corto; luego, sin lote, una hoja se le acreditó a «a».
        cortos.AlCerrar([new(a, 1, 0), new(b, 1, 1)], 1000, 1001, T0);
        cortos.AlLeerSinLote(1002, T0.AddSeconds(100));
        // Lo repartido se leyó después del envío: la base sube lo repartido que seguro está arriba de la lectura de antes.
        Assert.Equal(1002, cortos.BaseMinima(1000, T0.AddSeconds(-60)));
        Assert.Equal(1002, cortos.BaseMinima(1001, T0.AddSeconds(-60)));
        Assert.Equal(1002, cortos.BaseMinima(1002, T0.AddSeconds(-60)));
        Assert.Equal(1003, cortos.BaseMinima(1003, T0.AddSeconds(-60)));
        // Nunca arriba de lo repartido, aunque los repartos se encimen.
        cortos.AlCerrar([new(b, 3, 3)], 999, 1002, T0.AddSeconds(200));
        Assert.Equal(1002, cortos.BaseMinima(999, T0.AddSeconds(-60)));
    }

    [Fact]
    public void Al_cerrar_lo_que_sobra_cuenta_desde_lo_repartido_y_sin_las_copias()
    {
        var cortos = new CortosPendientes();
        var (atascado, b) = (Guid.NewGuid(), Guid.NewGuid());
        cortos.AlCerrar([new(atascado, 1, 0)], 1000, 1000, T0, copias: 50);
        Assert.Equal((T0, 50L), ((DateTime, long))cortos.DesdeDondeSobra(990, T0.AddSeconds(-300), 40)!);
        // Un lote de base 999 (antes de lo repartido) cierra en 1002 con b=1: sobra 1 desde 1000, menos 1 copia del panel: nada.
        Assert.Empty(cortos.AlCerrar([new(b, 1, 1)], 999, 1002, T0.AddSeconds(60), explicadas: 1, copias: 51));
        // Sin la copia, ese 1 sí era del atascado.
        var otros = new CortosPendientes();
        otros.AlCerrar([new(atascado, 1, 0)], 1000, 1000, T0);
        Assert.Equal([new CortosPendientes.Credito(atascado, 1)], otros.AlCerrar([new(b, 1, 1)], 999, 1002, T0.AddSeconds(60)));
        // Y la base del lote más arriba de lo repartido: lo de antes ya no se toca.
        Assert.Equal((T0.AddSeconds(-5), 44L), ((DateTime, long))new CortosPendientes().DesdeDondeSobra(990, T0.AddSeconds(-5), 44)!);
    }

    [Fact]
    public void Vencer_sin_contador_tambien_olvida()
    {
        var cortos = new CortosPendientes();
        cortos.AlCerrar([new(Guid.NewGuid(), 1, 0)], 1000, 1000, T0);
        cortos.Vencer(T0.AddMinutes(10).AddSeconds(1));
        Assert.False(cortos.HayPendientes);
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
