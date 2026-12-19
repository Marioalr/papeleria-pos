using System.Collections;
using System.Reflection;
using PapeleriaPos.Nucleo.Central;
using PapeleriaPos.Nucleo.Contratos;

namespace PapeleriaPos.Pruebas.Nucleo;

/// <summary>
/// El corte del día como partidas (docs/propuestas/central-cuadre.md, «El día cuadra como negocio»): cada propiedad del corte es una
/// partida o está excluida a propósito, y quien agregue un número al corte tiene que decidir cuál de las dos; lo que entra, al cambiar,
/// cambia las partidas, y lo excluido no; los nombres tienen la forma del contrato y se dicen en palabras sin un solo número.
/// </summary>
public sealed class PartidasDelCorteTests
{
    private static readonly Guid TurnoCerrado = new("11111111-1111-4111-8111-111111111111");
    private static readonly Guid TurnoAbierto = new("22222222-2222-4222-8222-222222222222");

    /// <summary>Un corte inventado con algo en cada número: dos turnos (uno abierto), dos salidas, dos departamentos, utilidad y cierre.</summary>
    private static CorteDelDiaDto CorteLleno() => new(
        new DateOnly(2026, 3, 10),
        [
            new TurnoDelDiaDto(TurnoCerrado, new Guid("33333333-3333-4333-8333-333333333333"), "Caja 1", "Ana", new DateTime(2026, 3, 10, 9, 0, 0),
                new DateTime(2026, 3, 10, 15, 0, 0), 7, 70_000, 5_000, 3_000, 112_000, 111_500, -500, false, "Corte de prueba"),
            new TurnoDelDiaDto(TurnoAbierto, new Guid("44444444-4444-4444-8444-444444444444"), "Caja 2", "Beto", new DateTime(2026, 3, 10, 15, 5, 0),
                null, 4, 30_000, 2_000, 1_000, 77_000, null, null, true),
        ],
        VendidoCentavos: 100_000, Tickets: 11, EfectivoCentavos: 80_000, TarjetaCentavos: 7_000, TransferenciaCentavos: 4_000, FiadoCentavos: 9_000,
        TransferenciasPorVerificar: 2, Salidas: [new SalidaDelDiaDto("Garrafón", 2, 9_000), new SalidaDelDiaDto("Pasajes", 1, 3_500)],
        EntradasCentavos: 20_000, Devoluciones: 3, DevolucionesCentavos: 6_000, Cancelaciones: 1, CancelacionesCentavos: 4_000, Abonos: 2,
        AbonosCentavos: 15_000, ImpresionesCentavos: 12_000, PorQueNoSeCierra: ["Hay un turno abierto"], Avisos: ["Una transferencia sin verificar"],
        Piloto: false, Cierre: new CierreDelDiaDto(new DateTime(2026, 3, 10, 21, 0, 0), "Carmen", EnvioResumen.Enviado, "Cambio de prueba"),
        Utilidad: new UtilidadDelDiaDto(90_000, 50_000, 3_500), DeOtroDia: true,
        PorDepartamento: new VentasPorDepartamentoDto(
            [new DepartamentoDelDiaDto("Escritura", 60_000, 30_000), new DepartamentoDelDiaDto("Cuadernos", 18_000, 12_000)], 12_000, 4_000, 4_000),
        TransferenciasRechazadas: 1, TransferenciasRechazadasCentavos: 2_500, Copias: "Copias: 40 cobradas", RedondeoCentavos: 50,
        IntegridadBitacora: "La bitácora está completa.",
        CobradoEnEleventa: new CobradoEnEleventaDto(6, 42_000, new DateTime(2026, 3, 10, 18, 0, 0), new DateTime(2026, 3, 10, 8, 0, 0)),
        CuadreConEleventa: new CuadreConEleventaDto(EstadoCuadreEleventa.Cuadrado, 4, 30_000, 30_000, 1, 1, 1, "Cuadra con eleventa."));

    /// <summary>Si un tipo es parte del corte: un contrato que no es ni un texto ni una lista ni una enumeración.</summary>
    private static bool EsDelCorte(Type tipo) => tipo.IsClass && tipo != typeof(string) && tipo.Namespace == typeof(CorteDelDiaDto).Namespace;

    /// <summary>El tipo de lo que trae una propiedad, sin el «puede faltar»; de una lista, el de sus elementos.</summary>
    private static Type Contenido(Type tipo)
    {
        tipo = Nullable.GetUnderlyingType(tipo) ?? tipo;
        return tipo.IsGenericType && typeof(IEnumerable).IsAssignableFrom(tipo) ? tipo.GetGenericArguments()[0] : tipo;
    }

    /// <summary>Todos los tipos a los que se llega desde el corte del día.</summary>
    private static List<Type> TiposDelCorte()
    {
        var tipos = new List<Type> { typeof(CorteDelDiaDto) };
        for (var i = 0; i < tipos.Count; i++)
            foreach (var propiedad in tipos[i].GetProperties(BindingFlags.Public | BindingFlags.Instance))
                if (Contenido(propiedad.PropertyType) is var contenido && EsDelCorte(contenido) && !tipos.Contains(contenido))
                    tipos.Add(contenido);
        return tipos;
    }

    private static List<string> PropiedadesDelCorte() => TiposDelCorte()
        .SelectMany(t => t.GetProperties(BindingFlags.Public | BindingFlags.Instance).Select(p => $"{t.Name}.{p.Name}"))
        .ToList();

    /// <summary>
    /// La que obliga: un número nuevo en el corte (o en lo que el corte trae dentro) hace fallar esta prueba hasta que alguien lo
    /// ponga entre las partidas (<see cref="PartidasDelCorte.EnPartidas"/> y <see cref="PartidasDelCorte.De"/>) o entre lo excluido,
    /// con su porqué (<see cref="PartidasDelCorte.Excluidos"/>).
    /// </summary>
    [Fact]
    public void Cada_propiedad_del_corte_es_una_partida_o_esta_excluida_a_proposito()
    {
        var delCorte = PropiedadesDelCorte();
        // Se llega a los nueve tipos: el corte, sus turnos, sus salidas, la utilidad, los departamentos, el cierre y los de eleventa.
        Assert.Equal(
            new[]
            {
                nameof(CierreDelDiaDto), nameof(CobradoEnEleventaDto), nameof(CorteDelDiaDto), nameof(CuadreConEleventaDto),
                nameof(DepartamentoDelDiaDto), nameof(SalidaDelDiaDto), nameof(TurnoDelDiaDto),
                nameof(UtilidadDelDiaDto), nameof(VentasPorDepartamentoDto),
            },
            TiposDelCorte().Select(t => t.Name).Order(StringComparer.Ordinal));

        var sinDecidir = delCorte.Where(p => !PartidasDelCorte.EnPartidas.Contains(p) && !PartidasDelCorte.Excluidos.ContainsKey(p)).ToList();
        Assert.True(sinDecidir.Count == 0,
            "El corte del día tiene propiedades que no son una partida del cuadre ni están excluidas a propósito: " + string.Join(", ", sinDecidir)
            + ". Hay que decidirlo en PartidasDelCorte: si es una cuenta, va en De() y en EnPartidas; si no, en Excluidos con su porqué.");

        // Ninguna está en los dos lados, y no queda ninguna que el corte ya no tenga.
        Assert.Empty(PartidasDelCorte.EnPartidas.Intersect(PartidasDelCorte.Excluidos.Keys));
        Assert.Empty(PartidasDelCorte.EnPartidas.Concat(PartidasDelCorte.Excluidos.Keys).Except(delCorte));
        Assert.All(PartidasDelCorte.Excluidos, e => Assert.False(string.IsNullOrWhiteSpace(e.Value), $"{e.Key} no dice por qué no entra."));
    }

    /// <summary>
    /// La lista no puede decir una cosa y la cuenta hacer otra: cada propiedad que dice estar en una partida, al cambiar, cambia las
    /// partidas; y ninguna de las excluidas las cambia.
    /// </summary>
    [Fact]
    public void Lo_que_entra_cambia_las_partidas_y_lo_excluido_no()
    {
        var corte = CorteLleno();
        var partidas = PartidasDelCorte.De(corte);

        foreach (var nombre in PartidasDelCorte.EnPartidas)
        {
            var cambiado = ConOtroValor(corte, nombre);
            Assert.True(cambiado is not null, $"{nombre} no se pudo cambiar: no es un dato del corte.");
            Assert.False(PartidasDelCorte.De(cambiado).SequenceEqual(partidas), $"{nombre} dice que entra en una partida, y al cambiar no cambia ninguna.");
        }
        foreach (var nombre in PartidasDelCorte.Excluidos.Keys)
        {
            // Lo que se calcula de otros datos no se puede cambiar solo: no tiene con qué. Lo demás se cambia y no mueve nada.
            if (ConOtroValor(corte, nombre) is { } cambiado)
                Assert.True(PartidasDelCorte.De(cambiado).SequenceEqual(partidas), $"{nombre} está excluida, y al cambiar cambia una partida.");
            else
                Assert.False(Propiedad(nombre).CanWrite, $"{nombre} es un dato del corte y no se pudo cambiar.");
        }
    }

    [Fact]
    public void Los_nombres_tienen_la_forma_del_contrato_y_se_dicen_en_palabras_sin_numeros()
    {
        var partidas = PartidasDelCorte.De(CorteLleno());

        Assert.InRange(partidas.Count, 30, ContratoDelCuadre.PartidasMaximas);
        Assert.All(partidas.Keys, nombre =>
        {
            Assert.Matches(ContratoDelCuadre.FormaDeLaPartida, nombre);
            Assert.True(PartidasDelCorte.EsDeEstePrograma(nombre), nombre);
            var palabras = PartidasDelCorte.EnPalabras(nombre);
            Assert.NotEqual(PartidasDelCorte.EnPalabras("otra.cosa"), palabras);
            // Ni el Id de un turno ni la huella de un departamento: en palabras no va ningún número.
            Assert.DoesNotContain(palabras, c => char.IsDigit(c));
        });
        // El nombre de un departamento no viaja en el nombre de su partida: va su huella.
        Assert.DoesNotContain(partidas.Keys, nombre => nombre.Contains("Escritura", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(4, partidas.Keys.Count(nombre => nombre.StartsWith("departamentos.", StringComparison.Ordinal) && nombre.Count(c => c == '.') == 2));
        Assert.Equal((11L, 100_000L, 80_000L, 3L, 12_500L, 1L, 2L, 2L, 6L, 42_000L),
            (partidas["ventas.tickets"], partidas["ventas.vendido"], partidas["cobros.efectivo"], partidas["movimientos.salidas"],
                partidas["movimientos.salidasImporte"], partidas["dia.cerrado"], partidas["turnos.cuantos"], partidas["departamentos.cuantos"],
                partidas["eleventa.tickets"], partidas["eleventa.cobrado"]));
        Assert.Equal((7L, 111_500L, -500L, 1L, 0L),
            (partidas[$"turnos.{TurnoCerrado:D}.tickets"], partidas[$"turnos.{TurnoCerrado:D}.contado"], partidas[$"turnos.{TurnoCerrado:D}.diferencia"],
                partidas[$"turnos.{TurnoCerrado:D}.cerrado"], partidas[$"turnos.{TurnoCerrado:D}.contingencia"]));
    }

    [Fact]
    public void Lo_que_el_corte_no_trae_no_es_una_partida_en_cero()
    {
        var corte = CorteLleno();
        var partidas = PartidasDelCorte.De(corte);

        // El turno abierto no tiene contado ni diferencia: no están, y lo demás suyo sí.
        Assert.False(partidas.ContainsKey($"turnos.{TurnoAbierto:D}.contado"));
        Assert.False(partidas.ContainsKey($"turnos.{TurnoAbierto:D}.diferencia"));
        Assert.Equal((77_000L, 0L, 1L),
            (partidas[$"turnos.{TurnoAbierto:D}.esperado"], partidas[$"turnos.{TurnoAbierto:D}.cerrado"], partidas[$"turnos.{TurnoAbierto:D}.contingencia"]));

        // Sin la utilidad, sin los departamentos, sin lo de eleventa y sin cierre: sus partidas no están (y «el día se cerró» dice que no).
        var sinNada = PartidasDelCorte.De(corte with { Utilidad = null, PorDepartamento = null, Cierre = null, CobradoEnEleventa = null });
        Assert.DoesNotContain(sinNada.Keys, nombre => nombre.StartsWith("utilidad.", StringComparison.Ordinal));
        Assert.DoesNotContain(sinNada.Keys, nombre => nombre.StartsWith("departamentos.", StringComparison.Ordinal));
        Assert.DoesNotContain(sinNada.Keys, nombre => nombre.StartsWith("eleventa.", StringComparison.Ordinal));
        Assert.Equal(0L, sinNada["dia.cerrado"]);

        // Un turno sin lo esperado (el piloto) y un departamento sin su costo: tampoco.
        var piloto = PartidasDelCorte.De(corte with
        {
            Turnos = [corte.Turnos[0] with { EsperadoCentavos = null }],
            PorDepartamento = new VentasPorDepartamentoDto([new DepartamentoDelDiaDto("Escritura", 60_000)], 12_000, null, 0),
        });
        Assert.False(piloto.ContainsKey($"turnos.{TurnoCerrado:D}.esperado"));
        Assert.False(piloto.ContainsKey("departamentos.impresionesCosto"));
        Assert.Single(piloto.Keys, nombre => nombre.StartsWith("departamentos.", StringComparison.Ordinal) && nombre.EndsWith(".venta", StringComparison.Ordinal));
        Assert.DoesNotContain(piloto.Keys, nombre => nombre.EndsWith(".costo", StringComparison.Ordinal) && nombre.StartsWith("departamentos.", StringComparison.Ordinal));
    }

    [Fact]
    public void Dos_departamentos_con_el_mismo_nombre_suman_en_la_misma_partida_sin_importar_el_orden()
    {
        var corte = CorteLleno();
        VentasPorDepartamentoDto Con(params DepartamentoDelDiaDto[] departamentos) => corte.PorDepartamento! with { Departamentos = departamentos };
        var (uno, otro, aparte) = (new DepartamentoDelDiaDto("Varios", 1_000, 400), new DepartamentoDelDiaDto("Varios", 2_500, 900),
            new DepartamentoDelDiaDto("Cuadernos", 700, 300));

        var enUnOrden = PartidasDelCorte.De(corte with { PorDepartamento = Con(uno, aparte, otro) });
        var enOtro = PartidasDelCorte.De(corte with { PorDepartamento = Con(otro, uno, aparte) });

        Assert.Equal(enUnOrden, enOtro);
        Assert.Contains(3_500L, enUnOrden.Where(p => p.Key.EndsWith(".venta", StringComparison.Ordinal)).Select(p => p.Value));
        Assert.Contains(1_300L, enUnOrden.Where(p => p.Key.EndsWith(".costo", StringComparison.Ordinal) && p.Key.StartsWith("departamentos.", StringComparison.Ordinal))
            .Select(p => p.Value));
        Assert.Equal(3L, enUnOrden["departamentos.cuantos"]);
    }

    [Fact]
    public void De_dos_listas_de_partidas_se_dicen_los_nombres_que_no_coinciden_y_nunca_un_nombre_que_no_es_de_este_programa()
    {
        var deLaTienda = new Dictionary<string, long>
        {
            ["ventas.tickets"] = 5, ["ventas.vendido"] = 10_000, ["cobros.efectivo"] = 9_000, ["cobros.tarjeta"] = 1_000,
            [$"turnos.{TurnoCerrado:D}.vendido"] = 10_000, ["algo.que-invento-la-tienda"] = 1, ["otra:cosa"] = 2,
        };
        var delCentral = new Dictionary<string, long>
        {
            ["ventas.tickets"] = 5, ["ventas.vendido"] = 10_000, ["cobros.efectivo"] = 8_000, ["abonos.cuantos"] = 0,
            [$"turnos.{TurnoCerrado:D}.vendido"] = 9_999,
        };

        // Lo que tiene otro número, lo que solo tiene la tienda y lo que solo tiene el central; lo que este programa no conoce, una
        // sola vez y con un nombre fijo. En orden y sin un solo número de los que se compararon.
        Assert.Equal(["abonos.cuantos", "cobros.efectivo", "cobros.tarjeta", PartidasDelCorte.Desconocida, $"turnos.{TurnoCerrado:D}.vendido"],
            PartidasDelCorte.Distintas(deLaTienda, delCentral));
        Assert.Empty(PartidasDelCorte.Distintas(deLaTienda, deLaTienda));
        Assert.Empty(PartidasDelCorte.Distintas(new Dictionary<string, long>(), new Dictionary<string, long>()));

        Assert.True(PartidasDelCorte.EsDeEstePrograma(PartidasDelCorte.Desconocida));
        Assert.False(PartidasDelCorte.EsDeEstePrograma("algo.que-invento-la-tienda"));
        Assert.False(PartidasDelCorte.EsDeEstePrograma(null));
        // La forma no basta: tiene que ser una partida de las de un turno o de un departamento.
        Assert.False(PartidasDelCorte.EsDeEstePrograma($"turnos.{TurnoCerrado:D}.inventada"));
        Assert.False(PartidasDelCorte.EsDeEstePrograma("turnos.no-es-un-id.vendido"));
        Assert.False(PartidasDelCorte.EsDeEstePrograma("departamentos.0123456789abcdef.inventada"));
        Assert.True(PartidasDelCorte.EsDeEstePrograma("departamentos.0123456789abcdef.venta"));
    }

    [Fact]
    public void Los_dias_distintos_se_dicen_con_su_fecha_y_sus_partidas_en_palabras()
    {
        var dias = new[]
        {
            new DiaDistinto(new DateOnly(2026, 3, 9), ["ventas.vendido", $"turnos.{TurnoCerrado:D}.vendido", $"turnos.{TurnoAbierto:D}.vendido"]),
            new DiaDistinto(new DateOnly(2026, 3, 10), ["cobros.efectivo", "algo.que-invento-la-tienda"]),
            new DiaDistinto(new DateOnly(2026, 3, 8), []),
        };

        // Del más nuevo al más viejo. Dos turnos con la misma partida se dicen una vez; lo que no es de este programa, sin su texto.
        Assert.Equal(
            "2026-03-10 (cobros en efectivo, una partida que este programa no conoce); 2026-03-09 (lo vendido, lo vendido de un turno); 2026-03-08",
            PartidasDelCorte.EnPalabras(dias));
        Assert.DoesNotContain("invento", PartidasDelCorte.EnPalabras(dias));

        // Con muchas, las primeras y cuántas más.
        var muchas = new DiaDistinto(new DateOnly(2026, 3, 10),
            ["ventas.tickets", "ventas.vendido", "cobros.efectivo", "cobros.tarjeta", "cobros.fiado", "abonos.importe", "devoluciones.importe"]);
        Assert.Equal("2026-03-10 (los tickets, lo vendido y 5 más)", PartidasDelCorte.EnPalabras([muchas], partidasPorDia: 2));
        Assert.Equal("", PartidasDelCorte.EnPalabras([]));
    }

    [Fact]
    public void La_version_del_programa_es_la_misma_en_los_dos_lados_y_va_sin_lo_que_sigue_al_mas()
    {
        // El central la saca del ensamblado de los datos y la tienda del servicio: los dos salen de la misma compilación.
        var delCentral = ContratoDelCuadre.ProgramaDe(typeof(PapeleriaPos.Datos.Central.CuadreDelCentral).Assembly);
        var deLaTienda = ContratoDelCuadre.ProgramaDe(typeof(PapeleriaPos.Servicio.Central.SubidaAlCentral).Assembly);

        Assert.Equal(delCentral, deLaTienda);
        Assert.Matches(ContratoDelCuadre.FormaDelPrograma, delCentral);
        Assert.DoesNotContain('+', delCentral);
        Assert.NotEqual("0", delCentral);
    }

    private static PropertyInfo Propiedad(string nombre)
    {
        var partes = nombre.Split('.');
        return TiposDelCorte().Single(t => t.Name == partes[0]).GetProperty(partes[1])!;
    }

    /// <summary>
    /// El mismo corte con esa propiedad (<c>Tipo.Propiedad</c>) cambiada en el primero de ese tipo que traiga; nada si esa propiedad
    /// no es un dato con que se arma su tipo (una que se calcula de otras).
    /// </summary>
    private static CorteDelDiaDto? ConOtroValor(CorteDelDiaDto corte, string nombre)
    {
        var partes = nombre.Split('.');
        var hecho = false;
        var cambiado = (CorteDelDiaDto)Cambiar(corte, partes[0], partes[1], ref hecho);
        return hecho ? cambiado : null;
    }

    private static object Cambiar(object objeto, string tipo, string propiedad, ref bool hecho)
    {
        var suTipo = objeto.GetType();
        var constructor = suTipo.GetConstructors().Single();
        var parametros = constructor.GetParameters();
        var valores = parametros.Select(p => suTipo.GetProperty(p.Name!)!.GetValue(objeto)).ToArray();
        for (var i = 0; i < parametros.Length && !hecho; i++)
        {
            if (suTipo.Name == tipo && parametros[i].Name == propiedad)
            {
                valores[i] = Otro(valores[i], parametros[i].ParameterType);
                hecho = true;
            }
            else if (valores[i] is not null && EsDelCorte(valores[i]!.GetType()))
                valores[i] = Cambiar(valores[i]!, tipo, propiedad, ref hecho);
            else if (valores[i] is IList lista && lista.Count > 0 && EsDelCorte(Contenido(parametros[i].ParameterType)))
            {
                var copia = Array.CreateInstance(Contenido(parametros[i].ParameterType), lista.Count);
                lista.CopyTo(copia, 0);
                copia.SetValue(Cambiar(lista[0]!, tipo, propiedad, ref hecho), 0);
                valores[i] = copia;
            }
        }
        return constructor.Invoke(valores);
    }

    /// <summary>Otro valor del mismo tipo: uno más, lo contrario, otro texto, una lista con uno menos, o nada donde había algo.</summary>
    private static object? Otro(object? valor, Type tipo) => valor switch
    {
        int n => n + 1,
        long n => n + 1,
        bool b => !b,
        Guid => new Guid("99999999-9999-4999-8999-999999999999"),
        string s => s + " (otro)",
        DateOnly d => d.AddDays(1),
        DateTime d when Nullable.GetUnderlyingType(tipo) is null => d.AddHours(1),
        IList<string> textos => textos.Append("Otro renglón").ToArray(),
        IList lista => SinElUltimo(lista, Contenido(tipo)),
        null when Nullable.GetUnderlyingType(tipo) == typeof(long) => 1L,
        null => throw new InvalidOperationException($"El corte de la prueba tiene que traer algo en cada dato ({tipo.Name})."),
        // Lo que puede faltar y venía: una hora, un cierre, la utilidad, los departamentos, cómo salió el resumen.
        _ => null,
    };

    private static Array SinElUltimo(IList lista, Type elemento)
    {
        var copia = Array.CreateInstance(elemento, lista.Count - 1);
        for (var i = 0; i < copia.Length; i++)
            copia.SetValue(lista[i], i);
        return copia;
    }
}
