using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Datos.Central;
using PapeleriaPos.Nucleo.Central;

namespace PapeleriaPos.Pruebas.Datos;

/// <summary>
/// Cuándo avisa el central de una diferencia y qué dice su estado para el latido (docs/propuestas/central-cuadre.md, «Cuántas
/// veces» y «Una sucursal no sube en horas»): una diferencia que dura avisa aunque nunca junte sus rondas, también si las tablas
/// se relevan; una tabla que no se comparó ni cuenta, ni corta la cuenta, ni quita el aviso; y con versiones distintas, o con una
/// tabla que nunca se compara, el plazo es de 7 días y no el de 36 horas.
/// </summary>
public sealed partial class CuadreDelCentralTests
{
    /// <summary>Por qué la cuenta de rondas nunca llega a tres.</summary>
    public enum SinJuntarRondas
    {
        /// <summary>Los tramos no llegan nunca: la tienda solo logra mandar el resumen.</summary>
        SinTramos,

        /// <summary>Llegan, pero los tramos distintos suben y bajan: ninguna racha de tres sin mejorar.</summary>
        SubenYBajan,

        /// <summary>Entre una ronda y la siguiente hay más cuadres de los que se miran para contar.</summary>
        NoCabenEnLoQueSeMira,
    }

    private async Task<List<AvisoDelCentral>> DeLaDiferenciaAsync() =>
        (await AvisosAsync()).Where(a => a.Motivo == MotivosDeAviso.CuadreDiferencia).ToList();

    /// <summary>El tramo en que cae un sinónimo de la tienda.</summary>
    private async Task<int> TramoDeAsync(string palabra)
    {
        await using var db = _tienda.Contexto();
        var id = await db.Database.SqlQueryRaw<string>("SELECT \"Id\" AS \"Value\" FROM \"Sinonimos\" WHERE \"Palabra\" = {0}", palabra).SingleAsync();
        return FormaFija.TramoDe([ValorDeFila.Texto(id)]);
    }

    /// <summary>El resumen de la tienda, pero con Sinonimos resumida con otras columnas: esa tabla no se compara.</summary>
    private async Task<ResumenDelCuadre> SinSinonimosAsync()
    {
        var resumen = await ResumenAsync();
        return resumen with
        {
            Tablas = [.. resumen.Tablas.Select(t => t.Tabla == "Sinonimos" ? t with { Columnas = [.. t.Columnas.Where(c => c != "Palabra")] } : t)],
        };
    }

    [Theory]
    [InlineData(SinJuntarRondas.SinTramos)]
    [InlineData(SinJuntarRondas.SubenYBajan)]
    [InlineData(SinJuntarRondas.NoCabenEnLoQueSeMira)]
    public async Task Una_diferencia_que_dura_mas_de_36_horas_avisa_aunque_nunca_junte_sus_rondas(SinJuntarRondas camino)
    {
        // Una fila de la réplica cambiada por fuera, que la tienda no vuelve a subir: no se corrige sola.
        await AlterarLaReplicaAsync("UPDATE \"Sinonimos\" SET \"Equivale\" = 'alterada' WHERE \"Palabra\" = 'palabra-10'");
        var cuadre = _central.Cuadre(new OpcionesDelCuadre
        {
            ComparadosQueSeMiran = camino == SinJuntarRondas.NoCabenEnLoQueSeMira ? 3 : CuadreDelCentral.ComparadosQueSeMiran,
        });
        // Otra fila, en otro tramo, para que los tramos distintos suban y bajen.
        var enDonde = await TramoDeAsync("palabra-10");
        var otra = "";
        foreach (var palabra in Enumerable.Range(11, 20).Select(i => $"palabra-{i}"))
            if (await TramoDeAsync(palabra) != enDonde)
            {
                otra = palabra;
                break;
            }
        Assert.NotEqual("", otra);
        var vuelta = 0;
        async Task VueltaAsync()
        {
            vuelta++;
            await CambiarYSubirAsync($"UPDATE \"Marcas\" SET \"Nombre\" = 'Marca {vuelta}'");
            switch (camino)
            {
                case SinJuntarRondas.SinTramos:
                    Assert.Equal(ResultadoDelCuadre.Distinto, (await CuadrarAsync(await ResumenAsync(), cuadre)).Resultado);
                    break;
                case SinJuntarRondas.SubenYBajan:
                    // En las vueltas pares hay otra fila cambiada (dos tramos); en las nones vuelve a estar bien (uno).
                    await AlterarLaReplicaAsync($"UPDATE \"Sinonimos\" SET \"Equivale\" = '{(vuelta % 2 == 0 ? "alterada" : "pluma")}' WHERE \"Palabra\" = '{otra}'");
                    await CuadrarAsync(await ResumenAsync(), cuadre);
                    var conTramos = await CuadrarAsync(await ResumenAsync("Sinonimos"), cuadre);
                    Assert.Equal(2 - vuelta % 2, Assert.Single(conTramos.Detalle).Tramos.Count);
                    break;
                case SinJuntarRondas.NoCabenEnLoQueSeMira:
                    // Una ronda con sus tramos, sin mejorar, y luego más resúmenes de los que se miran.
                    Assert.Single(Assert.Single((await CuadrarAsync(await ResumenAsync("Sinonimos"), cuadre)).Detalle).Tramos);
                    for (var i = 0; i < 4; i++)
                        await CuadrarAsync(await ResumenAsync(), cuadre);
                    break;
            }
        }

        // Cuatro vueltas en 27 horas, y otra a las 36 justas de la primera: todavía se espera a que se corrija sola. (Con cuatro
        // rondas que se pudieran contar ya habría aviso.)
        for (var i = 0; i < 4; i++)
        {
            await VueltaAsync();
            _central.Reloj.Avanzar(TimeSpan.FromHours(9));
        }
        await VueltaAsync();
        Assert.Empty(await DeLaDiferenciaAsync());
        Assert.False((await EstadoAsync()).Falla);

        // Pasadas las 36 horas saliendo distinta, es una diferencia: el mismo aviso que el de las rondas, puesto al guardar ese
        // cuadre, con la tabla que sigue distinta.
        _central.Reloj.Avanzar(TimeSpan.FromMinutes(1));
        await VueltaAsync();
        var aviso = Assert.Single(await DeLaDiferenciaAsync());
        Assert.Equal((Sucursal, _central.Reloj.AhoraUtc, (DateTime?)null), (aviso.SucursalId, aviso.FechaUtc, aviso.ResueltoUtc));
        Assert.Contains("no se corrigió sola en: Sinonimos.", aviso.Texto, StringComparison.Ordinal);
        Assert.Contains("central-codigo --reenlazar", aviso.Texto, StringComparison.Ordinal);
        var estado = await EstadoAsync();
        Assert.Equal((true, true), (estado.ConDiferencia, estado.Falla));

        // Cuando la réplica vuelve a ser igual a la tienda, el cuadre coincide y el aviso se quita solo.
        await AlterarLaReplicaAsync($"UPDATE \"Sinonimos\" SET \"Equivale\" = 'pluma' WHERE \"Palabra\" IN ('palabra-10', '{otra}')");
        Assert.Equal(ResultadoDelCuadre.Cuadra, (await CuadrarAsync(await ResumenAsync(), cuadre)).Resultado);
        Assert.NotNull(Assert.Single(await DeLaDiferenciaAsync()).ResueltoUtc);
    }

    [Fact]
    public async Task Una_tabla_que_no_se_comparo_no_corta_la_cuenta_ni_quita_el_aviso()
    {
        await AlterarLaReplicaAsync("UPDATE \"Sinonimos\" SET \"Equivale\" = 'alterada' WHERE \"Palabra\" = 'palabra-10'");
        var instante = 0;
        Task OtroInstanteAsync() => CambiarYSubirAsync($"UPDATE \"Marcas\" SET \"Nombre\" = 'Marca {++instante}'");
        async Task RondaAsync()
        {
            await OtroInstanteAsync();
            Assert.Equal(ResultadoDelCuadre.Distinto, (await CuadrarAsync(await ResumenAsync("Sinonimos"))).Resultado);
        }
        async Task<IReadOnlyList<TablaQueSigue>> SiguenAsync() => CuadreDelCentral.TablasQueSiguen((await GuardadosAsync())[^1].SiguenDistintas);

        // Dos rondas sin mejorar. Luego un instante en que Sinonimos no se compara y otra tabla sale distinta: de Sinonimos no dice
        // nada, así que su cuenta sigue donde iba.
        await RondaAsync();
        var desde = _central.Reloj.AhoraUtc;
        await RondaAsync();
        await OtroInstanteAsync();
        await AlterarLaReplicaAsync("UPDATE \"Departamentos\" SET \"Nombre\" = \"Nombre\" || ' (alterado)'");
        var sinElla = await CuadrarAsync(await SinSinonimosAsync());
        Assert.Equal((ResultadoDelCuadre.Distinto, "Departamentos", "Sinonimos"),
            (sinElla.Resultado, Assert.Single(sinElla.Distintas), Assert.Single(sinElla.SinComparar)));
        await AlterarLaReplicaAsync("UPDATE \"Departamentos\" SET \"Nombre\" = replace(\"Nombre\", ' (alterado)', '')");

        // Con dos rondas más ya son tres sin mejorar: si aquel instante hubiera cortado la cuenta, todavía no avisaría.
        await RondaAsync();
        Assert.Empty(await DeLaDiferenciaAsync());
        _central.Reloj.Avanzar(TimeSpan.FromMinutes(10));
        await RondaAsync();
        var aviso = Assert.Single(await DeLaDiferenciaAsync());
        Assert.Contains("no se corrigió sola en: Sinonimos.", aviso.Texto, StringComparison.Ordinal);
        Assert.Equal([new TablaQueSigue("Sinonimos", desde, true)], await SiguenAsync());

        // Un cuadre en que todo lo comparado coincide pero Sinonimos no se comparó contesta «cuadra», y no quita el aviso.
        await OtroInstanteAsync();
        var cuadraSinElla = await CuadrarAsync(await SinSinonimosAsync());
        Assert.Equal((ResultadoDelCuadre.Cuadra, "Sinonimos"), (cuadraSinElla.Resultado, Assert.Single(cuadraSinElla.SinComparar)));
        Assert.Null(Assert.Single(await DeLaDiferenciaAsync()).ResueltoUtc);
        var estado = await EstadoAsync();
        Assert.Equal(("cuadra", true, true), (estado.Ultimo, estado.ConDiferencia, estado.Falla));
        // Tampoco uno que no se comparó: lo que seguía distinto pasa tal cual al siguiente.
        Assert.Equal(ResultadoDelCuadre.OtroInstante, (await CuadrarAsync((await ResumenAsync()) with { Hasta = 0 })).Resultado);
        Assert.Null(Assert.Single(await DeLaDiferenciaAsync()).ResueltoUtc);
        Assert.Equal([new TablaQueSigue("Sinonimos", desde, true)], await SiguenAsync());

        // Cuando se compara y coincide, sí.
        await CambiarYSubirAsync("UPDATE \"Sinonimos\" SET \"Equivale\" = 'boli' WHERE \"Palabra\" = 'palabra-10'");
        Assert.Equal(ResultadoDelCuadre.Cuadra, (await CuadrarAsync(await ResumenAsync())).Resultado);
        Assert.NotNull(Assert.Single(await DeLaDiferenciaAsync()).ResueltoUtc);
        Assert.Empty(await SiguenAsync());
        Assert.False((await EstadoAsync()).Falla);
    }

    [Fact]
    public async Task Mas_de_36_horas_saliendo_distinto_sin_cuadrar_en_medio_avisa_aunque_las_tablas_se_releven()
    {
        // Con solo dos comparados a la vista para contar rondas: el tiempo no depende de cuántos se miran.
        var cuadre = _central.Cuadre(new OpcionesDelCuadre { ComparadosQueSeMiran = 2 });
        var instante = 0;
        async Task<RespuestaDelCuadre> CuadreAsync()
        {
            await CambiarYSubirAsync($"UPDATE \"Marcas\" SET \"Nombre\" = 'Marca {++instante}'");
            return await CuadrarAsync(await ResumenAsync(), cuadre);
        }
        Task SinonimosAsync(string equivale) =>
            AlterarLaReplicaAsync($"UPDATE \"Sinonimos\" SET \"Equivale\" = '{equivale}' WHERE \"Palabra\" = 'palabra-10'");
        Task DepartamentosAsync(bool alterados) => AlterarLaReplicaAsync(alterados
            ? "UPDATE \"Departamentos\" SET \"Nombre\" = \"Nombre\" || ' (alterado)'"
            : "UPDATE \"Departamentos\" SET \"Nombre\" = replace(\"Nombre\", ' (alterado)', '')");

        // Cuadraba. La tienda pasa dos días apagada y su primer cuadre al volver sale distinto: el tiempo corre desde ese cuadre, no
        // desde el último que cuadró, así que a la primera no avisa. Tampoco cuenta lo que salió distinto en otra época: aquella
        // réplica ya no es esta.
        Assert.Equal(ResultadoDelCuadre.Cuadra, (await CuadreAsync()).Resultado);
        _central.Reloj.Avanzar(TimeSpan.FromHours(48));
        await using (var db = _central.Base())
        {
            db.Cuadres.Add(new CuadreDeSucursal
            {
                SucursalId = Sucursal, Epoca = Guid.NewGuid(), Hasta = 1, FechaUtc = _central.Reloj.AhoraUtc.AddHours(-40), Resultado = "distinto",
                Distintas = """[{"tabla":"Sinonimos","tramos":null}]""",
            });
            await db.SaveChangesAsync();
        }
        await SinonimosAsync("alterada");
        Assert.Equal("Sinonimos", Assert.Single((await CuadreAsync()).Distintas));
        Assert.Empty(await DeLaDiferenciaAsync());

        // A las 20 horas Sinonimos ya coincide, pero en ese mismo cuadre sale distinta otra tabla: ninguno cuadró en medio.
        _central.Reloj.Avanzar(TimeSpan.FromHours(20));
        await SinonimosAsync("pluma");
        await DepartamentosAsync(true);
        Assert.Equal("Departamentos", Assert.Single((await CuadreAsync()).Distintas));
        // A las 36 justas del primero que salió distinto, todavía no.
        _central.Reloj.Avanzar(TimeSpan.FromHours(16));
        await CuadreAsync();
        Assert.Empty(await DeLaDiferenciaAsync());

        // Pasadas, es una diferencia, con la tabla distinta de ese momento: aunque ella lleve 16 horas y ninguna haya juntado rondas.
        _central.Reloj.Avanzar(TimeSpan.FromMinutes(1));
        await CuadreAsync();
        var aviso = Assert.Single(await DeLaDiferenciaAsync());
        Assert.Equal((_central.Reloj.AhoraUtc, (DateTime?)null), (aviso.FechaUtc, aviso.ResueltoUtc));
        Assert.Contains("no se corrigió sola en: Departamentos.", aviso.Texto, StringComparison.Ordinal);
        await DepartamentosAsync(false);
        Assert.Equal(ResultadoDelCuadre.Cuadra, (await CuadreAsync()).Resultado);
        Assert.NotNull(Assert.Single(await DeLaDiferenciaAsync()).ResueltoUtc);

        // Un cuadre que cuadra en medio corta el tiempo: lo mismo otra vez, pero entre una tabla y la otra hay uno que cuadra.
        await SinonimosAsync("alterada");
        Assert.Equal(ResultadoDelCuadre.Distinto, (await CuadreAsync()).Resultado);
        _central.Reloj.Avanzar(TimeSpan.FromHours(20));
        await SinonimosAsync("pluma");
        Assert.Equal(ResultadoDelCuadre.Cuadra, (await CuadreAsync()).Resultado);
        await DepartamentosAsync(true);
        Assert.Equal(ResultadoDelCuadre.Distinto, (await CuadreAsync()).Resultado);
        _central.Reloj.Avanzar(TimeSpan.FromHours(17));
        Assert.Equal("Departamentos", Assert.Single((await CuadreAsync()).Distintas));
        Assert.NotNull(Assert.Single(await DeLaDiferenciaAsync()).ResueltoUtc);
        Assert.False((await EstadoAsync()).ConDiferencia);
    }

    [Fact]
    public void Lo_que_sigue_distinto_pasa_de_un_cuadre_al_siguiente()
    {
        var t0 = new DateTime(2026, 12, 4, 8, 0, 0, DateTimeKind.Utc);
        // Venían dos: una que solo sale distinta y otra que ya es una diferencia. Hay un comparado anterior de la misma época.
        IReadOnlyList<TablaQueSigue> venian = [new("Cobros", t0, true), new("Ventas", t0, false)];
        IReadOnlyList<CuadreDeSucursal> anteriores = [Guardado(1, ("Cobros", null), ("Ventas", null))];
        anteriores[0].FechaUtc = t0;
        // Lo que queda después de un cuadre a tantas horas. Si no se dice otra cosa, los cuadres salen distintos desde ese mismo:
        // así lo único que cuenta es desde cuándo viene cada tabla.
        IReadOnlyList<TablaQueSigue> Siguen(IReadOnlyList<TablaQueSigue> veniaAsi, double horas, CuadreDeSucursal cuadre, bool otraEpoca = false,
            double? distintoDesde = null)
        {
            cuadre.FechaUtc = t0.AddHours(horas);
            return CuadreDelCentral.SiguenDistintas(veniaAsi, cuadre, otraEpoca ? [] : anteriores, t0.AddHours(distintoDesde ?? horas));
        }

        // La que se comparó y coincide se quita, fuera o no una diferencia; la que sigue distinta conserva desde cuándo.
        Assert.Equal([new TablaQueSigue("Ventas", t0, false)], Siguen(venian, 1, Guardado(2, ("Ventas", null))));
        Assert.Empty(Siguen(venian, 1, Guardado(2)));
        // La que no se comparó se queda como venía, aunque todo lo demás coincida.
        Assert.Equal(venian, Siguen(venian, 1, Sin(Guardado(2), "Cobros", "Ventas")));
        // Una nueva empieza a contar en ese cuadre.
        Assert.Equal([new TablaQueSigue("Marcas", t0.AddHours(1), false)], Siguen([], 1, Guardado(2, ("Marcas", 3))));

        // A las 36 horas justas todavía no es una diferencia; pasadas, sí, lleguen o no sus tramos.
        IReadOnlyList<TablaQueSigue> una = [new("Ventas", t0, false)];
        Assert.False(Assert.Single(Siguen(una, 36, Guardado(2, ("Ventas", null)))).EnDiferencia);
        Assert.Equal([new TablaQueSigue("Ventas", t0, true)], Siguen(una, 36.01, Guardado(2, ("Ventas", null))));
        Assert.Equal([new TablaQueSigue("Ventas", t0, true)], Siguen(una, 36.01, Guardado(2, ("Ventas", 1))));
        // El tiempo en que no se comparó no la vuelve una diferencia: ahí no se sabe.
        Assert.Equal(una, Siguen(una, 100, Sin(Guardado(2), "Ventas")));
        // Y la que ya lo es lo sigue siendo mientras no coincida, aunque esta vez mejore.
        Assert.Equal([new TablaQueSigue("Cobros", t0, true)], Siguen(venian, 1, Guardado(2, ("Cobros", 1))));

        // Si los cuadres llevan más de 36 horas saliendo distintos sin que ninguno cuadre, lo que sale distinto en ese momento es
        // una diferencia aunque esa tabla acabe de empezar. A las 36 justas, todavía no. La que no se comparó no entra.
        Assert.False(Assert.Single(Siguen([], 36, Guardado(2, ("Marcas", null)), distintoDesde: 0)).EnDiferencia);
        Assert.Equal([new TablaQueSigue("Marcas", t0.AddHours(36.01), true)], Siguen([], 36.01, Guardado(2, ("Marcas", null)), distintoDesde: 0));
        Assert.Equal([new TablaQueSigue("Marcas", t0.AddHours(100), true), new TablaQueSigue("Ventas", t0, false)],
            Siguen(una, 100, Sin(Guardado(2, ("Marcas", null)), "Ventas"), distintoDesde: 0));

        // En el primer cuadre comparado de otra época (la réplica se hizo otra vez) el tiempo empieza de cero y lo que solo salía
        // distinto se olvida; lo que ya era una diferencia sigue hasta que se compare y coincida.
        Assert.Equal([new TablaQueSigue("Cobros", t0, true), new TablaQueSigue("Ventas", t0.AddHours(100), false)],
            Siguen(venian, 100, Sin(Guardado(1, ("Ventas", null)), "Cobros"), otraEpoca: true));
        Assert.Equal([new TablaQueSigue("Cobros", t0, true)], Siguen(venian, 100, Sin(Guardado(1), "Cobros", "Ventas"), otraEpoca: true));
        Assert.Empty(Siguen(venian, 100, Guardado(1), otraEpoca: true));
    }

    [Fact]
    public async Task Con_versiones_distintas_el_plazo_es_de_siete_dias_y_no_el_de_36_horas()
    {
        string anterior;
        await using (var db = _tienda.Contexto())
            anterior = db.Database.GetMigrations().Reverse().Skip(1).First();
        async Task<ResumenDelCuadre> DeAntesAsync() => (await ResumenAsync()) with { Estructura = anterior };

        // Ya cuadraba. Después la tienda se queda con la estructura de antes (el central ya migró su réplica) y sus cuadres salen
        // «sin comparar»; sigue subiendo lotes.
        await CuadrarAsync(await ResumenAsync());
        _central.Reloj.Avanzar(TimeSpan.FromHours(1));
        var desde = _central.Reloj.AhoraUtc;
        Assert.Equal(ResultadoDelCuadre.SinComparar, (await CuadrarAsync(await DeAntesAsync())).Resultado);
        _central.Reloj.Avanzar(CuadreDelCentral.SinCuadreMaximo + TimeSpan.FromHours(1));
        await CambiarYSubirAsync("UPDATE \"Marcas\" SET \"Nombre\" = 'Otra marca'");

        // Van más de 36 horas sin un cuadre comparado y con lotes llegando, y no falla: el estado dice que son las versiones, desde
        // cuándo y cuáles dijo la tienda.
        var estado = await EstadoAsync();
        Assert.Equal((false, false, false), (estado.SinCuadrar, estado.VersionesDeMas, estado.Falla));
        Assert.Equal(((DateTime?)desde, anterior, Programa), (estado.VersionesDistintasDesdeUtc, estado.Estructura, estado.Programa));
        Assert.Equal(DateTimeKind.Utc, estado.VersionesDistintasDesdeUtc!.Value.Kind);

        // Otros que tampoco se comparan no mueven la fecha: se cuenta desde el primero. Y dice lo último que dijo la tienda.
        _central.Reloj.Avanzar(TimeSpan.FromDays(3));
        Assert.Equal(ResultadoDelCuadre.Espera, (await CuadrarAsync((await ResumenAsync()) with { Estructura = "29990101000000_DelFuturo" })).Resultado);
        Assert.Equal(ResultadoDelCuadre.OtroInstante, (await CuadrarAsync((await ResumenAsync()) with { Hasta = 0 })).Resultado);
        estado = await EstadoAsync();
        Assert.Equal(((DateTime?)desde, "29990101000000_DelFuturo", "otroInstante", false),
            (estado.VersionesDistintasDesdeUtc, estado.Estructura, estado.Ultimo, estado.Falla));

        // A los 7 días justos todavía no; pasados, falla: solo falta actualizar. No es «sin cuadrar» ni una tabla suelta.
        _central.Reloj.Avanzar(desde + CuadreDelCentral.SinCompararMaximo - _central.Reloj.AhoraUtc);
        Assert.False((await EstadoAsync()).Falla);
        _central.Reloj.Avanzar(TimeSpan.FromMinutes(1));
        estado = await EstadoAsync();
        Assert.Equal((true, true, false, false), (estado.VersionesDeMas, estado.Falla, estado.SinCuadrar, estado.ConDiferencia));
        Assert.Empty(estado.SinCompararDeMas);

        // La tienda se actualiza y su cuadre se compara: ya no hay versiones distintas, y vuelve a correr el plazo de 36 horas.
        Assert.Equal(ResultadoDelCuadre.Cuadra, (await CuadrarAsync(await ResumenAsync())).Resultado);
        estado = await EstadoAsync();
        Assert.Equal(((DateTime?)null, (string?)null, false, false), (estado.VersionesDistintasDesdeUtc, estado.Estructura, estado.VersionesDeMas, estado.Falla));
        _central.Reloj.Avanzar(CuadreDelCentral.SinCuadreMaximo + TimeSpan.FromHours(1));
        await CambiarYSubirAsync("UPDATE \"Marcas\" SET \"Nombre\" = 'Una más'");
        estado = await EstadoAsync();
        Assert.Equal((true, true, false), (estado.SinCuadrar, estado.Falla, estado.VersionesDeMas));

        // Una sucursal que nunca se ha comparado (se enlazó ya con otra versión) falla igual a los 7 días de su primer cuadre así.
        var nunca = await _central.SucursalAsync();
        await using (var db = _central.Base())
        {
            db.Cuadres.Add(new CuadreDeSucursal
            {
                SucursalId = nunca, Epoca = Guid.NewGuid(), Hasta = 1, FechaUtc = _central.Reloj.AhoraUtc.AddDays(-7).AddMinutes(1), Resultado = "espera",
            });
            await db.SaveChangesAsync();
        }
        Assert.Equal((false, (DateTime?)null), ((await EstadoAsync(nunca)).Falla, (await EstadoAsync(nunca)).ComparadoUtc));
        _central.Reloj.Avanzar(TimeSpan.FromMinutes(2));
        estado = await EstadoAsync(nunca);
        Assert.Equal((true, true, (string?)null), (estado.VersionesDeMas, estado.Falla, estado.Estructura));
    }

    [Fact]
    public async Task Una_tabla_que_lleva_mas_de_siete_dias_sin_compararse_falla_aunque_lo_demas_cuadre()
    {
        // Cuadra todo. Después la tienda empieza a resumir Sinonimos con otras columnas: no se compara, y sus cuadres siguen
        // saliendo «cuadra», uno al día.
        await CuadrarAsync(await ResumenAsync());
        // Uno de otro instante no dice nada de las tablas: lo último que se supo de ellas sigue siendo el que cuadró.
        Assert.Equal(ResultadoDelCuadre.OtroInstante, (await CuadrarAsync((await ResumenAsync()) with { Hasta = 0 })).Resultado);
        _central.Reloj.Avanzar(TimeSpan.FromDays(1));
        var desde = _central.Reloj.AhoraUtc;
        for (var dia = 0; dia < 7; dia++)
        {
            Assert.Equal(ResultadoDelCuadre.Cuadra, (await CuadrarAsync(await SinSinonimosAsync())).Resultado);
            Assert.False((await EstadoAsync()).Falla);
            _central.Reloj.Avanzar(TimeSpan.FromDays(1));
        }

        // A los 7 días justos del primero así, todavía no. Pasados, falla y dice cuál, como con las versiones distintas.
        Assert.Equal(desde + CuadreDelCentral.SinCompararMaximo, _central.Reloj.AhoraUtc);
        Assert.False((await EstadoAsync()).Falla);
        _central.Reloj.Avanzar(TimeSpan.FromMinutes(1));
        var estado = await EstadoAsync();
        Assert.Equal(["Sinonimos"], estado.SinCompararDeMas);
        Assert.Equal((true, false, false, false, "cuadra"), (estado.Falla, estado.SinCuadrar, estado.ConDiferencia, estado.VersionesDeMas, estado.Ultimo));
        Assert.Null(estado.VersionesDistintasDesdeUtc);
        // Otro cuadre igual, o uno de otro instante, no lo arregla.
        await CuadrarAsync(await SinSinonimosAsync());
        await CuadrarAsync((await ResumenAsync()) with { Hasta = 0 });
        Assert.Equal(["Sinonimos"], (await EstadoAsync()).SinCompararDeMas);

        // Cuando se compara, deja de fallar.
        Assert.Equal(ResultadoDelCuadre.Cuadra, (await CuadrarAsync(await ResumenAsync())).Resultado);
        estado = await EstadoAsync();
        Assert.Empty(estado.SinCompararDeMas);
        Assert.False(estado.Falla);
    }

    [Fact]
    public async Task Una_sucursal_que_nunca_se_ha_comparado_falla_a_los_siete_dias_si_sigue_mandando()
    {
        // Todos sus resúmenes salen «otro instante» (dicen un cambio que no es el de su réplica) y sus lotes siguen llegando: nunca
        // se ha comparado ninguno. Sin esto nadie lo vería: no es «sin cuadrar» (nunca cuadró) ni versiones distintas.
        async Task ResumenDeOtroInstanteAsync() =>
            Assert.Equal(ResultadoDelCuadre.OtroInstante, (await CuadrarAsync((await ResumenAsync()) with { Hasta = 0 })).Resultado);
        await ResumenDeOtroInstanteAsync();
        var desde = _central.Reloj.AhoraUtc;
        var estado = await EstadoAsync();
        Assert.Equal(((DateTime?)desde, false, false, (DateTime?)null),
            (estado.NuncaComparadoDesdeUtc, estado.NuncaComparadoDeMas, estado.Falla, estado.ComparadoUtc));
        Assert.Equal(DateTimeKind.Utc, estado.NuncaComparadoDesdeUtc!.Value.Kind);
        for (var dia = 1; dia < 7; dia++)
        {
            _central.Reloj.Avanzar(TimeSpan.FromDays(1));
            await CambiarYSubirAsync($"UPDATE \"Marcas\" SET \"Nombre\" = 'Marca {dia}'");
            await ResumenDeOtroInstanteAsync();
            Assert.False((await EstadoAsync()).Falla);
        }

        // A los 7 días justos de su primer resumen, todavía no. Pasados, con que llegue un lote o un resumen más, falla, y el
        // estado dice por qué y desde cuándo.
        _central.Reloj.Avanzar(TimeSpan.FromDays(1));
        await ResumenDeOtroInstanteAsync();
        Assert.False((await EstadoAsync()).Falla);
        _central.Reloj.Avanzar(TimeSpan.FromMinutes(1));
        Assert.False((await EstadoAsync()).Falla);
        await CambiarYSubirAsync("UPDATE \"Marcas\" SET \"Nombre\" = 'Marca 7'");
        estado = await EstadoAsync();
        Assert.Equal(((DateTime?)desde, true, true), (estado.NuncaComparadoDesdeUtc, estado.NuncaComparadoDeMas, estado.Falla));
        Assert.Equal((false, false, false, (DateTime?)null), (estado.SinCuadrar, estado.ConDiferencia, estado.VersionesDeMas, estado.VersionesDistintasDesdeUtc));
        Assert.Empty(estado.SinCompararDeMas);

        // En cuanto uno se compara, ya no es de las que nunca.
        Assert.Equal(ResultadoDelCuadre.Cuadra, (await CuadrarAsync(await ResumenAsync())).Resultado);
        estado = await EstadoAsync();
        Assert.Equal(((DateTime?)null, false, false), (estado.NuncaComparadoDesdeUtc, estado.NuncaComparadoDeMas, estado.Falla));

        // Otra mandó un solo resumen hace un mes y cerró: no falla, ni con un lote de diez minutos después. Lo que dejó a medias
        // no dice que siga así.
        var cerrada = await _central.SucursalAsync();
        var hace = _central.Reloj.AhoraUtc.AddDays(-30);
        async Task UltimoLoteAsync(DateTime cuando)
        {
            await using var db = _central.Base();
            (await db.Sucursales.SingleAsync(s => s.Id == cerrada)).UltimoLoteUtc = cuando;
            await db.SaveChangesAsync();
        }
        await using (var db = _central.Base())
        {
            db.Cuadres.Add(new CuadreDeSucursal { SucursalId = cerrada, Epoca = Guid.NewGuid(), Hasta = 1, FechaUtc = hace, Resultado = "otroInstante" });
            await db.SaveChangesAsync();
        }
        Assert.Equal(((DateTime?)hace, false), ((await EstadoAsync(cerrada)).NuncaComparadoDesdeUtc, (await EstadoAsync(cerrada)).Falla));
        await UltimoLoteAsync(hace.AddMinutes(10));
        Assert.False((await EstadoAsync(cerrada)).Falla);
        // Si sus lotes siguen llegando pasados los 7 días, aunque ya no mande resúmenes, sí.
        await UltimoLoteAsync(hace + CuadreDelCentral.SinCompararMaximo);
        Assert.False((await EstadoAsync(cerrada)).Falla);
        await UltimoLoteAsync(hace + CuadreDelCentral.SinCompararMaximo + TimeSpan.FromMinutes(1));
        estado = await EstadoAsync(cerrada);
        Assert.Equal((true, true), (estado.NuncaComparadoDeMas, estado.Falla));

        // Y la que no manda resúmenes (una tienda con un programa de antes del cuadre) sigue sin fallar, suba o no.
        var vieja = await _central.SucursalAsync();
        await using (var db = _central.Base())
        {
            (await db.Sucursales.SingleAsync(s => s.Id == vieja)).UltimoLoteUtc = _central.Reloj.AhoraUtc;
            await db.SaveChangesAsync();
        }
        estado = await EstadoAsync(vieja);
        Assert.Equal(((DateTime?)null, false, false), (estado.NuncaComparadoDesdeUtc, estado.NuncaComparadoDeMas, estado.Falla));
    }
}
