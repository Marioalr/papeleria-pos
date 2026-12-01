namespace PapeleriaPos.Impresiones.Pruebas;

/// <summary>
/// La bitácora de copias (docs/propuestas/cuenta-de-copias.md, paso 1): lo que contaron las impresoras por hora, al lado de lo que mandaron las
/// PC. Solo junta números; nunca inventa ni da negativo sin decirlo.
/// </summary>
public sealed class BitacoraDeCopiasTests
{
    private static readonly Guid Una = Guid.NewGuid(), Otra = Guid.NewGuid();

    /// <summary>Hora de la tienda = UTC en estas pruebas.</summary>
    private static DateTime ALocal(DateTime utc) => utc;

    private static readonly DateTime Dia = new(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);

    private static DateTime A(int hora, int minuto = 0) => Dia.AddHours(hora).AddMinutes(minuto);

    private static BitacoraDeCopias.Lectura L(Guid impresora, DateTime cuando, long contador, long? copias = null, long? color = null, string? serie = "X1") =>
        new(impresora, cuando, contador, copias, color, serie);

    private static IReadOnlyList<BitacoraDeCopias.Hora> Armar(IEnumerable<BitacoraDeCopias.Lectura> lecturas, params BitacoraDeCopias.DeUnaPc[] dePc) =>
        BitacoraDeCopias.Armar(lecturas, dePc, Dia, Dia.AddDays(1), ALocal);

    [Fact]
    public void Cada_hora_lo_que_contaron_las_impresoras_las_copias_y_lo_de_las_PC()
    {
        var horas = Armar(
        [
            L(Una, A(9), 1000, 400, 10), L(Una, A(9, 30), 1030, 420, 12), L(Una, A(10, 10), 1050, 425, 12),
            L(Otra, A(9), 5000, 100, 0), L(Otra, A(9, 40), 5010, 106, 0),
        ], new BitacoraDeCopias.DeUnaPc(A(9, 20), 6), new BitacoraDeCopias.DeUnaPc(A(10, 5), 10));

        var nueve = Assert.Single(horas, h => h.Inicio == A(9));
        // Una: 30 caras, 20 copias (2 a color); otra: 10 caras, 6 copias.
        Assert.Equal((40L, 26L, 2L, 24L, 14L, 6L, 8L), (nueve.Contado, nueve.Copiadas!.Value, nueve.CopiadasColor!.Value, nueve.CopiadasBN!.Value,
            nueve.Impreso!.Value, nueve.DesdePc, nueve.SinPc!.Value));
        var diez = Assert.Single(horas, h => h.Inicio == A(10));
        Assert.Equal((20L, 5L, 15L, 10L, 5L), (diez.Contado, diez.Copiadas!.Value, diez.Impreso!.Value, diez.DesdePc, diez.SinPc!.Value));
        Assert.Empty(nueve.Notas);

        var dia = BitacoraDeCopias.Total(Dia, horas);
        Assert.Equal((60L, 31L, 29L, 16L, 13L), (dia.Contado, dia.Copiadas!.Value, dia.Impreso!.Value, dia.DesdePc, dia.SinPc!.Value));
    }

    [Fact]
    public void Lo_de_horas_sin_lectura_cae_en_la_hora_de_la_siguiente_y_lo_dice()
    {
        var horas = Armar([L(Una, A(9, 10), 1000, 400), L(Una, A(11, 40), 1100, 460)]);
        var hora = Assert.Single(horas);
        Assert.Equal((A(11), 100L, 60L), (hora.Inicio, hora.Contado, hora.Copiadas!.Value));
        Assert.Contains("Incluye lo de las 9:10 a las 11:40, sin lectura.", hora.Notas);
        // Es un hueco: esa hora no se compara con lo cobrado.
        Assert.Equal(["Incluye lo de las 9:10 a las 11:40, sin lectura."], hora.Huecos);
    }

    [Fact]
    public void Las_horas_dentro_de_un_tramo_sin_lectura_lo_saben_y_las_leidas_tambien()
    {
        var r = BitacoraDeCopias.ArmarConLeidas([L(Una, A(9, 10), 1000, 400), L(Una, A(11, 40), 1100, 460), L(Una, A(13, 5), 1100, 460)], [],
            Dia, Dia.AddDays(1), ALocal);

        // Lo de las 9 y las 10 cayó en las 11; a las 13 se leyó (sin nada contado).
        Assert.Equal([A(9), A(10)], r.SinLecturaEn.Keys.Order());
        Assert.Equal("Lo copiado en esta hora cae en la de las 11:40 (sin lectura de las 9:10 a las 11:40).", r.SinLecturaEn[A(10)]);
        Assert.Equal([A(9), A(11), A(13)], r.Leidas.Order());
        Assert.Equal(A(11), Assert.Single(r.Horas).Inicio);
    }

    [Theory]
    [InlineData("otra serie")]
    [InlineData("bajó")]
    [InlineData("saltó")]
    public void Nunca_inventa_un_tramo_que_no_se_puede_contar_no_cuenta_y_lo_dice(string caso)
    {
        var b = caso switch
        {
            "otra serie" => L(Una, A(9, 5), 1010, 405, serie: "Y2"),
            "bajó" => L(Una, A(9, 5), 10, 5),
            _ => L(Una, A(9, 5), 9000, 405),
        };
        var horas = Armar([L(Una, A(9), 1000, 400), b, L(Una, A(9, 10), b.Contador + 4, b.Copias + 2, serie: b.Serie)]);
        var hora = Assert.Single(horas);
        // Lo del tramo que no se contó no se sabe: las copias de la hora, sin dato (no 2 ni 0).
        Assert.Equal(4L, hora.Contado);
        Assert.Null(hora.Copiadas);
        Assert.Null(hora.Impreso);
        Assert.Contains(hora.Notas, n => n.StartsWith("No se contó de las 9:00 a las 9:05", StringComparison.Ordinal));
        Assert.Contains(hora.Huecos, n => n.StartsWith("No se contó de las 9:00 a las 9:05", StringComparison.Ordinal));
    }

    [Fact]
    public void El_dia_hereda_los_huecos_de_sus_horas()
    {
        var horas = Armar([L(Una, A(9), 1000, 400), L(Una, A(9, 5), 10, 5), L(Una, A(9, 10), 14, 7), L(Una, A(10), 20, 10)]);
        var dia = BitacoraDeCopias.Total(Dia, horas);
        Assert.Contains(dia.Huecos, n => n.StartsWith("No se contó de las 9:00 a las 9:05", StringComparison.Ordinal));
        Assert.Contains(dia.Notas, n => n.StartsWith("No se contó de las 9:00 a las 9:05", StringComparison.Ordinal));
        Assert.Null(dia.Copiadas);
    }

    [Fact]
    public void Una_lectura_sin_la_tabla_de_copias_no_deja_la_hora_ni_el_dia_sin_dato()
    {
        // La de las 9:20 llegó sin la tabla (una hoja a media lectura): se cuenta de las 9:00 a las 9:40, como las tarjetas del contador.
        var horas = Armar([L(Una, A(9), 1000, 400, 0), L(Una, A(9, 20), 1010, null), L(Una, A(9, 40), 1020, 410, 1), L(Una, A(10, 10), 1030, 415, 1)]);
        var nueve = Assert.Single(horas, h => h.Inicio == A(9));
        Assert.Equal((20L, 10L, 1L, 10L), (nueve.Contado, nueve.Copiadas!.Value, nueve.CopiadasColor!.Value, nueve.Impreso!.Value));
        Assert.Equal(15L, BitacoraDeCopias.Total(Dia, horas).Copiadas);
    }

    [Fact]
    public void Una_impresora_que_no_separa_las_copias_deja_sin_dato_no_en_cero()
    {
        var horas = Armar([L(Una, A(9), 1000, 400), L(Una, A(9, 30), 1010, 404), L(Otra, A(9), 300), L(Otra, A(9, 30), 320)],
            new BitacoraDeCopias.DeUnaPc(A(9, 10), 3));
        var hora = Assert.Single(horas);
        Assert.Equal(30L, hora.Contado);
        Assert.Null(hora.Copiadas);
        Assert.Null(hora.Impreso);
        Assert.Null(hora.SinPc);
        Assert.Equal(3L, hora.DesdePc);
        Assert.Null(BitacoraDeCopias.Total(Dia, horas).Copiadas);

        // Sin el color de las copias: las copias sí, el color sin dato.
        var sinColor = Assert.Single(Armar([L(Una, A(9), 1000, 400, 10), L(Una, A(9, 30), 1010, 404, null)]));
        Assert.Equal((4L, (long?)null, (long?)null), (sinColor.Copiadas!.Value, sinColor.CopiadasColor, sinColor.CopiadasBN));
    }

    [Fact]
    public void Si_la_impresora_conto_menos_que_las_PC_en_una_hora_es_cero_con_su_nota_y_el_dia_lo_absorbe()
    {
        // A las 9 mandaron 10 y la impresora contó 4 (lo demás lo contó a las 10).
        var horas = Armar([L(Una, A(9), 1000, 0), L(Una, A(9, 50), 1004, 0), L(Una, A(10, 10), 1020, 0)],
            new BitacoraDeCopias.DeUnaPc(A(9, 40), 10), new BitacoraDeCopias.DeUnaPc(A(10, 5), 5));
        var nueve = Assert.Single(horas, h => h.Inicio == A(9));
        Assert.Equal(0L, nueve.SinPc!.Value);
        Assert.Contains("La impresora contó 6 menos de lo que mandaron las PC en esta hora.", nueve.Notas);
        var dia = BitacoraDeCopias.Total(Dia, horas);
        Assert.Equal((20L, 15L, 5L), (dia.Impreso!.Value, dia.DesdePc, dia.SinPc!.Value));
        Assert.Empty(dia.Notas);
    }

    [Fact]
    public void La_lectura_de_antes_del_dia_es_desde_donde_se_cuenta_y_lo_de_otro_dia_no_entra()
    {
        var horas = BitacoraDeCopias.Armar([L(Una, Dia.AddMinutes(-30), 900, 300), L(Una, A(8, 15), 950, 330), L(Una, A(24, 30), 990, 340)],
            [new BitacoraDeCopias.DeUnaPc(Dia.AddMinutes(-10), 7)], Dia, Dia.AddDays(1), ALocal);
        var hora = Assert.Single(horas);
        Assert.Equal((A(8), 50L, 30L, 0L), (hora.Inicio, hora.Contado, hora.Copiadas!.Value, hora.DesdePc));
    }
}
