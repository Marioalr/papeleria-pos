using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PapeleriaPos.Datos;
using PapeleriaPos.Datos.Central;
using PapeleriaPos.Nucleo.Central;
using PapeleriaPos.Nucleo.Control;
using PapeleriaPos.Servicio;
using PapeleriaPos.Servicio.Central;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// El cuadre del lado de la tienda (docs/propuestas/central-cuadre.md, paso 6c), con el central de mentiras: cuándo manda el resumen, qué
/// hace con cada respuesta, cómo corrige, cuándo deja de corregir y solo avisa, y que nada de lo que conteste el central (ni que no
/// conteste) detiene la subida ni toca una tabla del negocio. El cuadre de punta a punta contra un central de verdad va en
/// <c>SubidaAlCentralTests</c>, y lo que marca la bandeja con un detalle, en <c>BandejaDelCentralCuadreTests</c>.
/// </summary>
public sealed partial class SubidaAlCentralRespuestasTests
{
    private static HttpResponseMessage DelCuadre<T>(T cuerpo, HttpStatusCode codigo = HttpStatusCode.OK) =>
        new(codigo) { Content = JsonContent.Create(cuerpo, options: ContratoDelCuadre.Json) };

    // El central de mentiras tiene la hora de la tienda (la que dice su resumen): así ninguna prueba que adelante el reloj pone el
    // aviso de «el reloj está mal». Las que lo prueban dicen otra hora a propósito.
    private static HttpResponseMessage Cuadra(ResumenDelCuadre resumen) =>
        DelCuadre(new RespuestaDelCuadre(ResultadoDelCuadre.Cuadra, resumen.Epoca, resumen.Hasta, resumen.TomadoUtc, [], [], [], []));

    /// <summary>
    /// «Distinto» en esas tablas. De las que llegaron con sus tramos va su detalle: el que diga <paramref name="detalle"/> o, sin él, uno
    /// que no cupo (sin tramos y sin estar completo).
    /// </summary>
    private static HttpResponseMessage Distinto(ResumenDelCuadre resumen, string[] tablas, Func<string, DetalleDeUnaTabla>? detalle = null) =>
        DelCuadre(new RespuestaDelCuadre(ResultadoDelCuadre.Distinto, resumen.Epoca, resumen.Hasta, resumen.TomadoUtc, tablas, [], [],
            (resumen.Tramos ?? []).Where(t => tablas.Contains(t.Tabla)).Select(t => detalle?.Invoke(t.Tabla) ?? new DetalleDeUnaTabla(t.Tabla, false, []))
            .ToList()));

    private static HttpResponseMessage Distinto(ResumenDelCuadre resumen, string tabla) => Distinto(resumen, [tabla]);

    private static HttpResponseMessage OtroInstante(ResumenDelCuadre resumen, long hasta) =>
        DelCuadre(new RespuestaDelCuadre(ResultadoDelCuadre.OtroInstante, resumen.Epoca, hasta, resumen.TomadoUtc, [], [], [], []));

    private static Task<TimeSpan> VueltaAsync(SubidaAlCentral subida) => subida.VueltaAsync(CancellationToken.None);

    /// <summary>Las marcas de la bandeja, por tabla.</summary>
    private async Task<List<string>> TablasMarcadasAsync()
    {
        await using var db = _tienda.Base();
        return await db.PorSubir.AsNoTracking().OrderBy(p => p.Cambio).Select(p => p.Tabla).ToListAsync();
    }

    private async Task<int> DepartamentosAsync()
    {
        await using var db = _tienda.Base();
        return await db.Departamentos.CountAsync();
    }

    private async Task<Guid> EpocaAsync()
    {
        await using var db = _tienda.Base();
        return (await IdentidadDeLaInstalacion.EpocaAsync(db))!.Value;
    }

    /// <summary>Lo que el cuadre dejó anotado en la base, en <c>Secuencias</c>: dos números, y uno más por cada tabla en diferencia.</summary>
    private async Task<Dictionary<string, long>> AnotadoDelCuadreAsync()
    {
        await using var db = _tienda.Base();
        return await db.Secuencias.AsNoTracking().Where(s => s.Nombre.StartsWith("cuadre:")).ToDictionaryAsync(s => s.Nombre, s => s.Valor);
    }

    private async Task<List<PapeleriaPos.Nucleo.Avisos.Aviso>> AvisosDelCuadreAsync() =>
        (await AvisosAsync()).Where(a => a.Clave.StartsWith(SubidaAlCentral.AvisosDelCuadre, StringComparison.Ordinal)).ToList();

    /// <summary>
    /// Cada tabla que sube, con sus filas y su suma, leída sin el resumen de la tienda (que solo se deja con la bandeja al día): si el
    /// cuadre tocara alguna, cambiaría.
    /// </summary>
    private async Task<List<(string Tabla, long Filas, SumaDelCuadre Suma)>> LoQueTieneLaTiendaAsync()
    {
        await using var db = _tienda.Base();
        await db.Database.OpenConnectionAsync();
        var leidas = new List<(string Tabla, long Filas, SumaDelCuadre Suma)>();
        foreach (var tabla in ResumenDeLaBase.Tablas)
        {
            var forma = new FormaFija();
            var (filas, suma) = (0L, SumaDelCuadre.Cero);
            await using var leer = db.Database.GetDbConnection().CreateCommand();
            leer.CommandText = $"SELECT {string.Join(", ", tabla.Columnas.Select(c => $"\"{c}\""))} FROM \"{tabla.Nombre}\"";
            await using var lector = await leer.ExecuteReaderAsync();
            var valores = new object[tabla.Columnas.Count];
            while (await lector.ReadAsync())
            {
                lector.GetValues(valores);
                forma.Empezar();
                foreach (var valor in valores)
                    forma.Agregar(valor);
                (filas, suma) = (filas + 1, suma + forma.Huella());
            }
            leidas.Add((tabla.Nombre, filas, suma));
        }
        return leidas;
    }

    /// <summary>
    /// Con un central que siempre dice que «Departamentos» no coincide y cuyo detalle nunca cabe: las cuatro rondas (una al quedar al
    /// día y tres más, cada una al minuto de subir lo marcado) que dejan la diferencia.
    /// </summary>
    private async Task HastaLaDiferenciaAsync(SubidaAlCentral subida, RelojDePrueba reloj)
    {
        _central.CuadreSiNoHayCola = r => Distinto(r, "Departamentos");
        await HastaAlDiaAsync(subida);
        for (var ronda = 2; ronda <= ContratoDelCuadre.RondasSinMejorar + 1; ronda++)
        {
            Assert.Equal(ComoVaElCuadre.Corrigiendo, subida.Cuadre.Como);
            // Lo marcado sube por el camino de siempre y, al minuto, se cuadra otra vez.
            await HastaAlDiaAsync(subida);
            Assert.Equal(0, await MarcasAsync());
            reloj.Avanzar(SubidaAlCentral.EntreCuadres);
            await VueltaAsync(subida);
        }
    }

    [Fact]
    public async Task El_primer_cuadre_va_en_cuanto_la_subida_queda_al_dia_y_lo_que_anota_no_crea_marcas()
    {
        _central.CuadreSiNoHayCola = Cuadra;
        var reloj = new RelojDePrueba(DateTime.UtcNow);
        var subida = Subida(reloj);
        Assert.Equal(ComoVaElCuadre.TodaviaNo, subida.Cuadre.Como);

        await HastaAlDiaAsync(subida);

        // Mientras subía todo no hubo cuadre: el primero llegó después del último lote, y es del cambio en que quedó el central.
        Assert.Equal(_central.Llego.Count - 1, _central.Llego.IndexOf("cuadre"));
        var resumen = Assert.Single(_central.Resumenes);
        Assert.Equal((_central.Lotes[^1].Sucursal, _central.Lotes[^1].Epoca, _central.Lotes[^1].Hasta, _central.Lotes[^1].Estructura),
            (resumen.Sucursal, resumen.Epoca, resumen.Hasta, resumen.Estructura));
        Assert.Equal(ResumenDeLaBase.Tablas.Select(t => t.Nombre), resumen.Tablas.Select(t => t.Tabla));
        Assert.True(resumen.Tablas.Sum(t => t.Filas) > 1000);
        Assert.Null(resumen.Tramos);
        Assert.Equal(reloj.AhoraUtc, resumen.TomadoUtc);
        // Con el resumen va el día como negocio (paso 6d): hoy y los 7 anteriores en la hora de la tienda, cada uno con sus partidas.
        var hoy = DateOnly.FromDateTime(PapeleriaPos.Nucleo.HoraMexico.ALocal(reloj.AhoraUtc));
        Assert.Equal(Enumerable.Range(0, ContratoDelCuadre.DiasMaximos).Select(i => hoy.AddDays(-i)), resumen.Dias!.Select(d => d.Fecha));
        Assert.All(resumen.Dias!, d => Assert.True(d.Partidas.ContainsKey("ventas.tickets") && d.Partidas.ContainsKey("cobros.efectivo")));
        // Como viene, sin eleventa: ni corta ni cobra allá.
        Assert.Equal((false, (bool?)false), (resumen.Piloto, resumen.CobraEnEleventa));
        Assert.Equal((ComoVaElCuadre.Coincide, (DateTime?)reloj.AhoraUtc), (subida.Cuadre.Como, subida.Cuadre.UltimoUtc));
        Assert.Empty(subida.Cuadre.Tablas);

        // Lo que anota (dos números en Secuencias, que no sube) no crea marcas ni pide otro cuadre; y no pone ningún aviso.
        Assert.Equal(0, await MarcasAsync());
        var anotado = await AnotadoDelCuadreAsync();
        Assert.Equal(2, anotado.Count);
        Assert.Equal(new DateTimeOffset(reloj.AhoraUtc).ToUnixTimeSeconds(), anotado[SubidaAlCentral.UltimoCuadre]);
        Assert.Equal((long)ComoVaElCuadre.Coincide, anotado[SubidaAlCentral.ComoSalioElCuadre]);
        var lotes = _central.Lotes.Count;
        await VueltaAsync(subida);
        await VueltaAsync(subida);
        Assert.Equal((lotes, 1, ComoVaLaSubida.AlDia), (_central.Lotes.Count, _central.Resumenes.Count, subida.Estado.Como));
        Assert.Empty(await AvisosDelCuadreAsync());
    }

    [Fact]
    public async Task El_resumen_dice_si_la_tienda_corta_en_eleventa_y_aparte_si_cobra_alla()
    {
        _central.CuadreSiNoHayCola = Cuadra;
        var reloj = new RelojDePrueba(DateTime.UtcNow);
        var subida = Subida(reloj);
        await HastaAlDiaAsync(subida);
        var eleventa = _tienda.Fabrica.Services.GetRequiredService<OpcionesEleventa>();
        var (escribir, turnoPropio) = (eleventa.Escribir, eleventa.TurnoPropio);
        try
        {
            // Manda las ventas a eleventa y corta allá: «piloto» y «cobra en eleventa».
            (eleventa.Escribir, eleventa.TurnoPropio) = (true, false);
            reloj.Avanzar(SubidaAlCentral.CuadreAlMenosCada);
            await VueltaAsync(subida);
            // Las manda, pero con su turno propio el corte es del POS: «piloto» es si corta allá, no si cobra allá.
            (eleventa.Escribir, eleventa.TurnoPropio) = (true, true);
            reloj.Avanzar(SubidaAlCentral.CuadreAlMenosCada);
            await VueltaAsync(subida);
        }
        finally
        {
            (eleventa.Escribir, eleventa.TurnoPropio) = (escribir, turnoPropio);
        }
        Assert.Equal([(false, (bool?)false), (true, true), (false, true)], _central.Resumenes.Select(r => (r.Piloto, r.CobraEnEleventa)));
    }

    [Fact]
    public async Task Cuadra_al_dia_si_no_subio_nada_a_la_hora_si_subio_algo_y_al_minuto_si_subio_el_cierre_del_dia()
    {
        _central.CuadreSiNoHayCola = Cuadra;
        var reloj = new RelojDePrueba(DateTime.UtcNow);
        var subida = Subida(reloj);
        await HastaAlDiaAsync(subida);
        Assert.Single(_central.Resumenes);

        // Sin nada subido desde el último: ni al minuto ni a la hora; al día, sí.
        foreach (var espera in new[] { SubidaAlCentral.EntreCuadres, SubidaAlCentral.CuadreCadaHora, TimeSpan.FromHours(21) })
        {
            reloj.Avanzar(espera);
            await VueltaAsync(subida);
            Assert.Single(_central.Resumenes);
        }
        reloj.Avanzar(SubidaAlCentral.CuadreAlMenosCada - SubidaAlCentral.CuadreCadaHora - SubidaAlCentral.EntreCuadres - TimeSpan.FromHours(21));
        await VueltaAsync(subida);
        Assert.Equal(2, _central.Resumenes.Count);

        // Con algo subido: a la hora, no antes.
        await CambiarUnDepartamentoAsync("Uno");
        await HastaAlDiaAsync(subida);
        reloj.Avanzar(SubidaAlCentral.CuadreCadaHora - TimeSpan.FromSeconds(1));
        await VueltaAsync(subida);
        Assert.Equal(2, _central.Resumenes.Count);
        reloj.Avanzar(TimeSpan.FromSeconds(1));
        await VueltaAsync(subida);
        Assert.Equal(3, _central.Resumenes.Count);
        Assert.True(_central.Resumenes[2].Hasta > _central.Resumenes[1].Hasta);

        // Con algo subido que no es el cierre, al par de minutos todavía no toca.
        await CambiarUnDepartamentoAsync("Dos");
        await HastaAlDiaAsync(subida);
        reloj.Avanzar(TimeSpan.FromMinutes(2));
        await VueltaAsync(subida);
        Assert.Equal(3, _central.Resumenes.Count);
        // El cierre del día sube como cualquier otra cosa, y con él se cuadra: es el cuadre de la noche.
        await using (var db = _tienda.Base())
        {
            db.Bitacora.Add(new Bitacora
            {
                SucursalId = await IdentidadDeLaInstalacion.SucursalRequeridaAsync(db), Accion = AccionControlada.CorteDelDia,
                Detalle = "Cierre del día de prueba", Resultado = ResultadoBitacora.Hecho, FechaUtc = reloj.AhoraUtc,
            });
            await db.SaveChangesAsync();
        }
        await HastaAlDiaAsync(subida);
        Assert.Equal(4, _central.Resumenes.Count);
        // Y entre dos cuadres pasa al menos un minuto, haya subido lo que haya subido.
        Assert.All(_central.Resumenes.Zip(_central.Resumenes.Skip(1)), par => Assert.True(par.Second.TomadoUtc - par.First.TomadoUtc >= SubidaAlCentral.EntreCuadres));
    }

    [Fact]
    public async Task Con_un_detalle_que_no_cabe_marca_la_tabla_entera_la_sube_y_vuelve_a_cuadrar_al_minuto()
    {
        var reloj = new RelojDePrueba(DateTime.UtcNow);
        var subida = Subida(reloj);
        _central.Cuadres.Enqueue(r => Distinto(r, "Departamentos"));
        _central.Cuadres.Enqueue(r => Distinto(r, "Departamentos"));
        _central.CuadreSiNoHayCola = Cuadra;

        await HastaAlDiaAsync(subida);

        // Dos peticiones en la misma vuelta y del mismo cambio: el resumen solo y, como no coincidió, con los 256 tramos de esa tabla.
        Assert.Equal(2, _central.Resumenes.Count);
        Assert.Null(_central.Resumenes[0].Tramos);
        var tramos = Assert.Single(_central.Resumenes[1].Tramos!);
        Assert.Equal(("Departamentos", ContratoDelCuadre.Tramos), (tramos.Tabla, tramos.Tramos.Count));
        Assert.Equal(_central.Resumenes[0].Tablas.Single(t => t.Tabla == "Departamentos").Filas, tramos.Tramos.Sum(t => t.Filas));
        Assert.Equal((_central.Resumenes[0].Epoca, _central.Resumenes[0].Hasta), (_central.Resumenes[1].Epoca, _central.Resumenes[1].Hasta));
        // El detalle no cupo: la tabla entera queda marcada, y nada más.
        var marcadas = await TablasMarcadasAsync();
        Assert.Equal(await DepartamentosAsync(), marcadas.Count);
        Assert.All(marcadas, tabla => Assert.Equal("Departamentos", tabla));
        Assert.Equal(ComoVaElCuadre.Corrigiendo, subida.Cuadre.Como);
        Assert.Equal(["Departamentos"], subida.Cuadre.Tablas);
        Assert.Empty(await AvisosDelCuadreAsync());

        // Sube por el camino de siempre; el cuadre que lo comprueba va al minuto, no antes.
        var lotes = _central.Lotes.Count;
        await HastaAlDiaAsync(subida);
        Assert.Equal(0, await MarcasAsync());
        Assert.True(_central.Lotes.Count > lotes);
        Assert.Equal(await DepartamentosAsync(), _central.Lotes.Skip(lotes).Sum(l => l.CuantasFilas));
        await VueltaAsync(subida);
        Assert.Equal(2, _central.Resumenes.Count);
        reloj.Avanzar(SubidaAlCentral.EntreCuadres);
        await VueltaAsync(subida);
        Assert.Equal(3, _central.Resumenes.Count);
        Assert.Null(_central.Resumenes[2].Tramos);
        Assert.True(_central.Resumenes[2].Hasta > _central.Resumenes[1].Hasta);
        Assert.Equal(ComoVaElCuadre.Coincide, subida.Cuadre.Como);
        Assert.Empty(subida.Cuadre.Tablas);
    }

    [Fact]
    public async Task Tres_rondas_sin_mejorar_dejan_la_diferencia_la_tienda_solo_avisa_y_sigue_subiendo()
    {
        var reloj = new RelojDePrueba(DateTime.UtcNow);
        var subida = Subida(reloj);

        await HastaLaDiferenciaAsync(subida, reloj);

        // Cuatro rondas, cada una en un cambio distinto, con el resumen solo y luego con los tramos.
        Assert.Equal(8, _central.Resumenes.Count);
        Assert.Equal(4, _central.Resumenes.Where(r => r.Tramos is not null).Select(r => r.Hasta).Distinct().Count());
        // En la cuarta ya no marcó nada: no se corrigió sola, y la tienda solo lo dice. Nunca sube todo otra vez por su cuenta.
        Assert.Equal(0, await MarcasAsync());
        Assert.Equal(ComoVaElCuadre.Diferencia, subida.Cuadre.Como);
        Assert.Equal(["Departamentos"], subida.Cuadre.Tablas);
        Assert.Single(_central.Lotes.Select(l => l.Epoca).Distinct());
        Assert.Empty(await BitacoraDelCentralAsync());
        var aviso = Assert.Single(await AvisosDelCuadreAsync());
        Assert.Equal((SubidaAlCentral.AvisosDelCuadre + "diferencia", SubidaAlCentral.CuadreNoCoincide), (aviso.Clave, aviso.Titulo));
        Assert.Equal("Lo de la tienda está completo y se sigue vendiendo normal. No se pudo corregir solo en: Departamentos. Avísale al dueño.", aviso.Texto);
        var anotado = await AnotadoDelCuadreAsync();
        Assert.Equal((long)ComoVaElCuadre.Diferencia, anotado[SubidaAlCentral.ComoSalioElCuadre]);
        // Qué tabla quedó en diferencia también se anota: es lo que sobrevive a un reinicio.
        Assert.Equal([SubidaAlCentral.DiferenciaDelCuadre + "Departamentos"],
            anotado.Keys.Where(n => n.StartsWith(SubidaAlCentral.DiferenciaDelCuadre, StringComparison.Ordinal)));

        // La subida no se detiene: lo que cambia sigue subiendo, y el aviso de la subida no es este.
        await CambiarUnDepartamentoAsync("Sigue vendiendo");
        await HastaAlDiaAsync(subida);
        Assert.Equal((0, ComoVaLaSubida.AlDia), (await MarcasAsync(), subida.Estado.Como));
        // Los cuadres siguen a su paso (ya no al minuto), sin pedir más el detalle de esa tabla ni marcarla.
        reloj.Avanzar(TimeSpan.FromMinutes(5));
        await VueltaAsync(subida);
        Assert.Equal(8, _central.Resumenes.Count);
        reloj.Avanzar(SubidaAlCentral.CuadreCadaHora);
        await VueltaAsync(subida);
        Assert.Equal(9, _central.Resumenes.Count);
        Assert.Null(_central.Resumenes[8].Tramos);
        Assert.Equal((0, ComoVaElCuadre.Diferencia), (await MarcasAsync(), subida.Cuadre.Como));
        Assert.Single(await AvisosDelCuadreAsync());

        // Cuando un cuadre coincide, el aviso se quita solo.
        _central.CuadreSiNoHayCola = Cuadra;
        reloj.Avanzar(SubidaAlCentral.CuadreAlMenosCada);
        await VueltaAsync(subida);
        Assert.Equal(ComoVaElCuadre.Coincide, subida.Cuadre.Como);
        Assert.Empty(subida.Cuadre.Tablas);
        Assert.Empty(await AvisosDelCuadreAsync());
        Assert.Equal([SubidaAlCentral.ComoSalioElCuadre, SubidaAlCentral.UltimoCuadre], (await AnotadoDelCuadreAsync()).Keys.Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// La PC de la tienda se apaga cada noche. Con una tabla en diferencia, al prenderla la tienda no vuelve a corregirla: sigue «solo
    /// avisa», sin mandar sus tramos ni marcarla, hasta que un cuadre la compare y coincida.
    /// </summary>
    [Fact]
    public async Task Al_reiniciar_con_una_tabla_en_diferencia_la_tienda_sigue_solo_avisando_hasta_que_coincide()
    {
        var reloj = new RelojDePrueba(DateTime.UtcNow);
        await HastaLaDiferenciaAsync(Subida(reloj), reloj);
        var (resumenes, lotes) = (_central.Resumenes.Count, _central.Lotes.Count);

        // Otro trabajo sobre la misma base, como al prender la PC al día siguiente. Sin red, la tarjeta ya dice en qué tabla.
        reloj.Avanzar(TimeSpan.FromHours(14));
        var otra = Subida(reloj);
        _central.SinRed = true;
        await VueltaAsync(otra);
        Assert.Equal(ComoVaElCuadre.Diferencia, otra.Cuadre.Como);
        Assert.Equal(["Departamentos"], otra.Cuadre.Tablas);
        _central.SinRed = false;

        // Su primer cuadre dice que sigue sin coincidir. La tienda no manda los tramos ni marca nada: solo avisa.
        reloj.Avanzar(SubidaAlCentral.EntreCuadres);
        await VueltaAsync(otra);
        Assert.Equal(resumenes + 1, _central.Resumenes.Count);
        Assert.Null(_central.Resumenes[^1].Tramos);
        Assert.Equal((0, lotes, ComoVaLaSubida.AlDia), (await MarcasAsync(), _central.Lotes.Count, otra.Estado.Como));
        Assert.Equal(ComoVaElCuadre.Diferencia, otra.Cuadre.Como);
        Assert.Equal(["Departamentos"], otra.Cuadre.Tablas);
        Assert.Single(await AvisosDelCuadreAsync());
        // Y así sigue en el cuadre del otro día.
        reloj.Avanzar(SubidaAlCentral.CuadreAlMenosCada);
        await VueltaAsync(otra);
        Assert.Equal(resumenes + 2, _central.Resumenes.Count);
        Assert.Null(_central.Resumenes[^1].Tramos);
        Assert.Equal((0, ComoVaElCuadre.Diferencia), (await MarcasAsync(), otra.Cuadre.Como));

        // Cuando coincide, se quitan el aviso y la nota de la tabla.
        _central.CuadreSiNoHayCola = Cuadra;
        reloj.Avanzar(SubidaAlCentral.CuadreAlMenosCada);
        await VueltaAsync(otra);
        Assert.Equal(ComoVaElCuadre.Coincide, otra.Cuadre.Como);
        Assert.Empty(await AvisosDelCuadreAsync());
        Assert.Equal([SubidaAlCentral.ComoSalioElCuadre, SubidaAlCentral.UltimoCuadre], (await AnotadoDelCuadreAsync()).Keys.Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// La nota de una tabla en diferencia dice de qué época es. Si la base ya va en otra (se restauró un respaldo, se subió todo otra
    /// vez), esa nota no cuenta: la época nueva se subió entera y la cuenta empieza de cero.
    /// </summary>
    [Fact]
    public async Task Una_diferencia_anotada_en_otra_epoca_no_cuenta_al_reiniciar()
    {
        var reloj = new RelojDePrueba(DateTime.UtcNow);
        await HastaLaDiferenciaAsync(Subida(reloj), reloj);
        // Como si la nota fuera de una época de antes.
        await using (var db = _tienda.Base())
            Assert.Equal(1, await db.Secuencias.Where(s => s.Nombre == SubidaAlCentral.DiferenciaDelCuadre + "Departamentos")
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.Valor, x => x.Valor + 1)));
        var resumenes = _central.Resumenes.Count;

        reloj.Avanzar(TimeSpan.FromHours(14));
        var otra = Subida(reloj);
        await VueltaAsync(otra);

        // La tienda pide el detalle y corrige, como con una diferencia que acaba de encontrar; y la nota vieja se quitó.
        Assert.Equal(resumenes + 2, _central.Resumenes.Count);
        Assert.Equal(["Departamentos"], _central.Resumenes[^1].Tramos!.Select(t => t.Tabla));
        Assert.Equal(ComoVaElCuadre.Corrigiendo, otra.Cuadre.Como);
        Assert.Equal(await DepartamentosAsync(), await MarcasAsync());
        Assert.Equal([SubidaAlCentral.ComoSalioElCuadre, SubidaAlCentral.UltimoCuadre], (await AnotadoDelCuadreAsync()).Keys.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Al_desenlazar_se_quita_el_aviso_del_cuadre_y_lo_que_tenia_anotado()
    {
        var reloj = new RelojDePrueba(DateTime.UtcNow);
        var subida = Subida(reloj);
        await HastaLaDiferenciaAsync(subida, reloj);
        Assert.Single(await AvisosDelCuadreAsync());
        Assert.Equal(3, (await AnotadoDelCuadreAsync()).Count);

        _enlace.Borrar();
        await VueltaAsync(subida);

        Assert.Equal(ComoVaLaSubida.SinEnlace, subida.Estado.Como);
        Assert.Empty(await AvisosDelCuadreAsync());
        Assert.Empty(await AnotadoDelCuadreAsync());
        Assert.Equal((ComoVaElCuadre.TodaviaNo, (DateTime?)null), (subida.Cuadre.Como, subida.Cuadre.UltimoUtc));
        // Sin enlace no hay más cuadres, pase lo que pase.
        var resumenes = _central.Resumenes.Count;
        reloj.Avanzar(SubidaAlCentral.CuadreAlMenosCada);
        await VueltaAsync(subida);
        Assert.Equal(resumenes, _central.Resumenes.Count);
    }

    [Fact]
    public async Task Si_se_pierde_la_respuesta_del_detalle_esa_ronda_no_se_queda_sin_corregir()
    {
        var reloj = new RelojDePrueba(DateTime.UtcNow);
        var subida = Subida(reloj);
        _central.Cuadres.Enqueue(r => Distinto(r, "Departamentos"));
        // El central recibe los tramos (y guarda esa ronda), pero su respuesta no llega.
        _central.Cuadres.Enqueue(_ => throw new HttpRequestException("Se cortó la respuesta"));
        _central.CuadreSiNoHayCola = Cuadra;
        await HastaAlDiaAsync(subida);
        Assert.Equal(2, _central.Resumenes.Count);
        Assert.NotNull(_central.Resumenes[1].Tramos);
        Assert.Equal((0, ComoVaLaSubida.AlDia), (await MarcasAsync(), subida.Estado.Como));

        // Mientras la base siga en el mismo cambio, repite los mismos tramos: para el central es la misma ronda, no otra. Y no antes
        // del minuto.
        _central.Cuadres.Enqueue(_ => new HttpResponseMessage(HttpStatusCode.BadGateway));
        await VueltaAsync(subida);
        Assert.Equal(2, _central.Resumenes.Count);
        reloj.Avanzar(SubidaAlCentral.EntreCuadres);
        await VueltaAsync(subida);
        Assert.Equal(3, _central.Resumenes.Count);
        Assert.Equal(_central.Resumenes[1].Hasta, _central.Resumenes[2].Hasta);
        Assert.Equal(["Departamentos"], _central.Resumenes[2].Tramos!.Select(t => t.Tabla));
        Assert.Equal(0, await MarcasAsync());

        // La tienda vende y sube: la base ya va en otro cambio. Mandar los tramos ahí sería otra ronda para el central, sin que la tienda
        // hubiera corregido la que él ya contó. Esa ronda se corrige sin el detalle: la tabla entera, y sin otra petición.
        await CambiarUnaMarcaAsync("Mientras tanto");
        reloj.Avanzar(SubidaAlCentral.EntreCuadres * 2);
        await VueltaAsync(subida);
        Assert.Equal(0, await MarcasAsync());
        await VueltaAsync(subida);
        Assert.Equal(3, _central.Resumenes.Count);
        var marcadas = await TablasMarcadasAsync();
        Assert.Equal(await DepartamentosAsync(), marcadas.Count);
        Assert.All(marcadas, tabla => Assert.Equal("Departamentos", tabla));
        Assert.Equal(ComoVaElCuadre.Corrigiendo, subida.Cuadre.Como);

        // Sube, y el cuadre que sigue es de un cambio nuevo y empieza por el resumen solo.
        await HastaAlDiaAsync(subida);
        Assert.Equal(0, await MarcasAsync());
        Assert.Equal(4, _central.Resumenes.Count);
        Assert.Null(_central.Resumenes[3].Tramos);
        Assert.True(_central.Resumenes[3].Hasta > _central.Resumenes[2].Hasta);
        Assert.Equal(ComoVaElCuadre.Coincide, subida.Cuadre.Como);
    }

    [Fact]
    public async Task Con_otro_instante_y_el_central_atras_sube_todo_con_epoca_nueva_y_cuadra_al_terminar()
    {
        _central.CuadreSiNoHayCola = Cuadra;
        var reloj = new RelojDePrueba(DateTime.UtcNow);
        var subida = Subida(reloj);
        await HastaAlDiaAsync(subida);
        var epoca = await EpocaAsync();
        await EpocaDeHaceRatoAsync();

        // El central va atrás de lo que ya le había confirmado a esta base: perdió algo que la tienda ya no tiene marcado.
        _central.Cuadres.Enqueue(r => OtroInstante(r, r.Hasta - 1));
        reloj.Avanzar(SubidaAlCentral.CuadreAlMenosCada);
        await VueltaAsync(subida);
        Assert.Equal(ComoVaLaSubida.Subiendo, subida.Estado.Como);
        Assert.Contains("perdió algo", Assert.Single(await BitacoraDelCentralAsync()), StringComparison.Ordinal);

        await HastaAlDiaAsync(subida);
        var nueva = await EpocaAsync();
        Assert.NotEqual(epoca, nueva);
        // El primer cuadre de la época nueva va en cuanto termina de subir: es la prueba de que esa subida dejó la réplica igual.
        Assert.Equal(3, _central.Resumenes.Count);
        Assert.Equal((nueva, _central.Lotes[^1].Hasta), (_central.Resumenes[2].Epoca, _central.Resumenes[2].Hasta));
        Assert.Equal("cuadre", _central.Llego[^1]);
        Assert.Equal(ComoVaElCuadre.Coincide, subida.Cuadre.Como);
        Assert.Empty(await AvisosDelCuadreAsync());
    }

    [Fact]
    public async Task Con_otro_instante_y_el_central_adelante_no_es_una_diferencia_y_reintenta_con_pausas_que_crecen()
    {
        _central.CuadreSiNoHayCola = r => OtroInstante(r, r.Hasta + 5);
        var reloj = new RelojDePrueba(DateTime.UtcNow);
        var subida = Subida(reloj);
        await HastaAlDiaAsync(subida);
        var lotes = _central.Lotes.Count;

        // Al minuto, a los dos, a los cuatro…
        foreach (var (espera, van) in new[] { (TimeSpan.FromSeconds(59), 1), (TimeSpan.FromSeconds(1), 2), (TimeSpan.FromSeconds(119), 2), (TimeSpan.FromSeconds(1), 3),
                     (TimeSpan.FromSeconds(239), 3), (TimeSpan.FromSeconds(1), 4) })
        {
            reloj.Avanzar(espera);
            await VueltaAsync(subida);
            Assert.Equal(van, _central.Resumenes.Count);
        }
        Assert.Equal((lotes, ComoVaLaSubida.AlDia, 0), (_central.Lotes.Count, subida.Estado.Como, await MarcasAsync()));
        Assert.Equal(ComoVaElCuadre.TodaviaNo, subida.Cuadre.Como);
        Assert.Empty(await AvisosDelCuadreAsync());
        Assert.Empty(await BitacoraDelCentralAsync());
    }

    public static TheoryData<string> LoQueNoEsUnCuadre() =>
        ["html", "vacio", "llaves", "cortado", "numeros", "otro-cambio", "otra-epoca", "cuadra-con-distintas", "resultado-inventado", "sin-cambio", "500", "400", "401", "red"];

    [Theory]
    [MemberData(nameof(LoQueNoEsUnCuadre))]
    public async Task Una_respuesta_que_no_es_del_contrato_no_es_un_cuadra_y_no_detiene_la_subida(string caso)
    {
        HttpResponseMessage Texto(string cuerpo) => new(HttpStatusCode.OK) { Content = new StringContent(cuerpo, System.Text.Encoding.UTF8, "application/json") };
        _central.CuadreSiNoHayCola = r => caso switch
        {
            "html" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("<html><body>Portal de la red</body></html>", System.Text.Encoding.UTF8, "text/html") },
            "vacio" => new HttpResponseMessage(HttpStatusCode.OK),
            "llaves" => Texto("{}"),
            "cortado" => Texto($$"""{"resultado":"cuadra","epoca":"{{r.Epoca}}","hasta":{{r.Hasta}},"distintas":["""),
            "numeros" => Texto($$"""{"resultado":0,"epoca":"{{r.Epoca}}","hasta":{{r.Hasta}}}"""),
            "otro-cambio" => DelCuadre(new RespuestaDelCuadre(ResultadoDelCuadre.Cuadra, r.Epoca, r.Hasta - 1, r.TomadoUtc, [], [], [], [])),
            "otra-epoca" => DelCuadre(new RespuestaDelCuadre(ResultadoDelCuadre.Distinto, Guid.NewGuid(), r.Hasta, r.TomadoUtc, ["Departamentos"], [], [], [])),
            "cuadra-con-distintas" => DelCuadre(new RespuestaDelCuadre(ResultadoDelCuadre.Cuadra, r.Epoca, r.Hasta, r.TomadoUtc, ["Departamentos"], [], [], [])),
            "resultado-inventado" => Texto($$"""{"resultado":"todoBien","epoca":"{{r.Epoca}}","hasta":{{r.Hasta}}}"""),
            "sin-cambio" => Texto($$"""{"resultado":"cuadra","epoca":"{{r.Epoca}}"}"""),
            "500" => new HttpResponseMessage(HttpStatusCode.InternalServerError),
            "400" => DelCuadre(new ErrorDelCentral("El resumen no se entiende."), HttpStatusCode.BadRequest),
            "401" => new HttpResponseMessage(HttpStatusCode.Unauthorized),
            _ => throw new HttpRequestException("Sin red"),
        };
        var reloj = new RelojDePrueba(DateTime.UtcNow);
        var registro = new RegistroDePrueba();
        var subida = Subida(reloj, registro);

        await HastaAlDiaAsync(subida);

        // No hubo cuadre: ni «coincide», ni marcas, ni avisos, ni nada anotado. Y la subida sigue al día.
        Assert.Single(_central.Resumenes);
        Assert.Equal((ComoVaElCuadre.TodaviaNo, (DateTime?)null), (subida.Cuadre.Como, subida.Cuadre.UltimoUtc));
        Assert.Equal((0, ComoVaLaSubida.AlDia), (await MarcasAsync(), subida.Estado.Como));
        Assert.Empty(await AvisosAsync());
        Assert.Empty(await AnotadoDelCuadreAsync());
        Assert.Contains(registro.Lineas, l => l.Texto.Contains("no hubo cuadre", StringComparison.Ordinal));
        // Lo de la tienda sigue subiendo.
        await CambiarUnDepartamentoAsync("Sigue subiendo");
        await HastaAlDiaAsync(subida);
        Assert.Equal((0, ComoVaLaSubida.AlDia, 1), (await MarcasAsync(), subida.Estado.Como, _central.Resumenes.Count));
        // Se reintenta solo, al minuto; y cuando el central contesta bien, cuadra.
        _central.CuadreSiNoHayCola = Cuadra;
        reloj.Avanzar(SubidaAlCentral.EntreCuadres);
        await VueltaAsync(subida);
        Assert.Equal((2, ComoVaElCuadre.Coincide), (_central.Resumenes.Count, subida.Cuadre.Como));
    }

    [Fact]
    public async Task Una_respuesta_que_pesa_de_mas_no_se_lee()
    {
        // Un «cuadra» bien formado, con una cola que lo pasa del tope de la respuesta.
        _central.CuadreSiNoHayCola = r => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent($$"""{"resultado":"cuadra","epoca":"{{r.Epoca}}","hasta":{{r.Hasta}},"relleno":"{{new string('x', ContratoDelCuadre.BytesDeLaRespuestaMaximos)}}"}""",
                System.Text.Encoding.UTF8, "application/json"),
        };
        var subida = Subida(new RelojDePrueba(DateTime.UtcNow));
        await HastaAlDiaAsync(subida);
        Assert.Single(_central.Resumenes);
        Assert.Equal((ComoVaElCuadre.TodaviaNo, ComoVaLaSubida.AlDia), (subida.Cuadre.Como, subida.Estado.Como));
    }

    [Fact]
    public async Task Con_un_central_que_todavia_no_cuadra_pregunta_otra_vez_al_dia_siguiente_y_la_subida_sigue()
    {
        // Sin nada en la cola del cuadre, el central de mentiras contesta 404: no tiene la ruta.
        var reloj = new RelojDePrueba(DateTime.UtcNow);
        var subida = Subida(reloj);
        await HastaAlDiaAsync(subida);
        Assert.Single(_central.Resumenes);
        Assert.Equal((ComoVaElCuadre.CentralViejo, ComoVaLaSubida.AlDia), (subida.Cuadre.Como, subida.Estado.Como));
        Assert.Empty(await AvisosAsync());

        await CambiarUnDepartamentoAsync("Sigue subiendo");
        await HastaAlDiaAsync(subida);
        reloj.Avanzar(SubidaAlCentral.CuadreAlMenosCada - TimeSpan.FromMinutes(1));
        await VueltaAsync(subida);
        Assert.Equal((1, 0), (_central.Resumenes.Count, await MarcasAsync()));
        // Al día siguiente el central ya cuadra.
        _central.CuadreSiNoHayCola = Cuadra;
        reloj.Avanzar(TimeSpan.FromMinutes(1));
        await VueltaAsync(subida);
        Assert.Equal((2, ComoVaElCuadre.Coincide), (_central.Resumenes.Count, subida.Cuadre.Como));
    }

    [Fact]
    public async Task Versiones_distintas_no_es_una_diferencia_y_si_el_central_pide_esperar_espera()
    {
        var reloj = new RelojDePrueba(DateTime.UtcNow);
        var subida = Subida(reloj);
        // «Sin comparar»: versiones distintas. Se intenta otra vez al día siguiente.
        _central.Cuadres.Enqueue(r => DelCuadre(new RespuestaDelCuadre(ResultadoDelCuadre.SinComparar, r.Epoca, r.Hasta, r.TomadoUtc, [], [], [], [])));
        await HastaAlDiaAsync(subida);
        Assert.Equal(ComoVaElCuadre.VersionesDistintas, subida.Cuadre.Como);
        Assert.Empty(await AvisosAsync());
        reloj.Avanzar(SubidaAlCentral.CuadreAlMenosCada - TimeSpan.FromMinutes(1));
        await VueltaAsync(subida);
        Assert.Single(_central.Resumenes);

        // «Espera»: el central no conoce todavía esta versión. Como la cuarentena de un lote: en 15 minutos.
        _central.Cuadres.Enqueue(r => DelCuadre(new RespuestaDelCuadre(ResultadoDelCuadre.Espera, r.Epoca, r.Hasta, r.TomadoUtc, [], [], [], [])));
        reloj.Avanzar(TimeSpan.FromMinutes(1));
        await VueltaAsync(subida);
        Assert.Equal((2, ComoVaElCuadre.VersionesDistintas), (_central.Resumenes.Count, subida.Cuadre.Como));
        reloj.Avanzar(SubidaAlCentral.EnCuarentena - TimeSpan.FromSeconds(1));
        await VueltaAsync(subida);
        Assert.Equal(2, _central.Resumenes.Count);

        // 429 con Retry-After (el tope de cuadres por hora): espera lo que pide.
        _central.Cuadres.Enqueue(_ =>
        {
            var espera = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
            espera.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromMinutes(7));
            return espera;
        });
        reloj.Avanzar(TimeSpan.FromSeconds(1));
        await VueltaAsync(subida);
        Assert.Equal(3, _central.Resumenes.Count);
        reloj.Avanzar(TimeSpan.FromMinutes(7) - TimeSpan.FromSeconds(1));
        await VueltaAsync(subida);
        Assert.Equal(3, _central.Resumenes.Count);

        _central.CuadreSiNoHayCola = Cuadra;
        reloj.Avanzar(TimeSpan.FromSeconds(1));
        await VueltaAsync(subida);
        Assert.Equal((4, ComoVaElCuadre.Coincide, ComoVaLaSubida.AlDia), (_central.Resumenes.Count, subida.Cuadre.Como, subida.Estado.Como));
        Assert.Empty(await AvisosAsync());
    }

    [Fact]
    public async Task Lo_que_invente_el_central_en_su_respuesta_solo_puede_acabar_en_marcas_y_nunca_detiene_la_subida()
    {
        var reloj = new RelojDePrueba(DateTime.UtcNow);
        var subida = Subida(reloj);
        _central.CuadreSiNoHayCola = Cuadra;
        await HastaAlDiaAsync(subida);
        var antes = await LoQueTieneLaTiendaAsync();

        // Un central que miente: tablas que no existen o que no suben, y en el detalle llaves que no son de la tabla, tramos que no
        // existen, el detalle de una tabla que nadie pidió y una llave bien formada que nadie tiene.
        string[] tablas = ["Departamentos", "NoExiste", "Avisos", "Secuencias", "PorSubir", "Ventas\"; DROP TABLE \"Ventas"];
        FilaDelDetalle Fila(params ValorDeFila[] llave) => new(llave, new SumaDelCuadre(1, 2));
        HttpResponseMessage Mentira(ResumenDelCuadre r) => DelCuadre(new RespuestaDelCuadre(ResultadoDelCuadre.Distinto, r.Epoca, r.Hasta, r.TomadoUtc,
            tablas, ["NoExiste", "Usuarios"], [],
            r.Tramos is null ? [] :
            [
                new DetalleDeUnaTabla("Departamentos", true,
                [
                    new DetalleDeUnTramo(FormaFija.TramoDe([ValorDeFila.Texto("INVENTADA")]),
                    [
                        Fila(ValorDeFila.Texto("INVENTADA")), Fila(ValorDeFila.Entero(7)), Fila(ValorDeFila.Texto("A"), ValorDeFila.Texto("B")), Fila(),
                        Fila(ValorDeFila.Nulo), Fila(ValorDeFila.Bytes([1, 2])),
                    ]),
                    new DetalleDeUnTramo(ContratoDelCuadre.Tramos + 3, [Fila(ValorDeFila.Texto("FUERA"))]),
                ]),
                new DetalleDeUnaTabla("Ventas", true, [new DetalleDeUnTramo(0, [Fila(ValorDeFila.Texto("NADIE-LA-PIDIO"))])]),
                new DetalleDeUnaTabla("NoExiste", true, [new DetalleDeUnTramo(0, [Fila(ValorDeFila.Texto("X"))])]),
            ]));
        _central.Cuadres.Enqueue(Mentira);
        _central.Cuadres.Enqueue(Mentira);
        reloj.Avanzar(SubidaAlCentral.CuadreAlMenosCada);
        await VueltaAsync(subida);

        // Solo se pidió el detalle de la tabla que este programa conoce; los demás nombres no fueron a ningún lado.
        Assert.Equal(["Departamentos"], _central.Resumenes[^1].Tramos!.Select(t => t.Tabla));
        Assert.Equal(["Departamentos"], subida.Cuadre.Tablas);
        Assert.NotEqual(ComoVaLaSubida.Detenida, subida.Estado.Como);
        // Lo único que quedó son marcas de «Departamentos»: la llave inventada y lo que la tienda tiene en ese tramo. Ninguna tabla cambió.
        var marcadas = await TablasMarcadasAsync();
        Assert.NotEmpty(marcadas);
        Assert.All(marcadas, tabla => Assert.Equal("Departamentos", tabla));
        Assert.Equal(antes, await LoQueTieneLaTiendaAsync());

        // Y lo marcado sube como cualquier otra cosa (la inventada, como «se borró»): la subida no se detiene.
        var lotes = _central.Lotes.Count;
        await HastaAlDiaAsync(subida);
        Assert.Equal((0, ComoVaLaSubida.AlDia), (await MarcasAsync(), subida.Estado.Como));
        var borrado = Assert.Single(_central.Lotes.Skip(lotes).SelectMany(l => l.Borrados));
        Assert.Equal(("Departamentos", ValorDeFila.Texto("INVENTADA")), (borrado.Tabla, Assert.Single(borrado.Llave)));
        Assert.Equal(antes, await LoQueTieneLaTiendaAsync());
        Assert.Empty(await AvisosAsync());
    }

    [Fact]
    public async Task Detenida_o_con_la_bandeja_apagada_no_hay_cuadre()
    {
        _central.CuadreSiNoHayCola = Cuadra;
        var reloj = new RelojDePrueba(DateTime.UtcNow);
        var subida = Subida(reloj);
        await HastaAlDiaAsync(subida);
        Assert.Single(_central.Resumenes);

        // Detenida (el central rechazó un lote): aunque pase el día, no se cuadra hasta que la subida siga.
        await CambiarUnDepartamentoAsync("Rechazado");
        _central.Respuestas.Enqueue(_ => Json(HttpStatusCode.UnprocessableEntity, new RespuestaDelLote(ResultadoDelLote.Rechazado, 0, "No cuadra.")));
        await VueltaAsync(subida);
        Assert.Equal(ComoVaLaSubida.Detenida, subida.Estado.Como);
        reloj.Avanzar(SubidaAlCentral.CuadreAlMenosCada);
        await VueltaAsync(subida);
        Assert.Single(_central.Resumenes);
        subida.Reintentar();
        await HastaAlDiaAsync(subida);
        Assert.Equal(2, _central.Resumenes.Count);

        // Con la bandeja apagada lo que se escribe no se marca: no hay nada que comparar.
        await using (var db = _tienda.Base())
            await BandejaDelCentral.ApagarAsync(db);
        reloj.Avanzar(SubidaAlCentral.CuadreAlMenosCada);
        await VueltaAsync(subida);
        Assert.Equal((ComoVaLaSubida.EnPausa, 2), (subida.Estado.Como, _central.Resumenes.Count));
    }

    [Fact]
    public async Task Al_reiniciar_el_servicio_la_tarjeta_dice_lo_del_ultimo_cuadre_y_se_cuadra_otra_vez()
    {
        _central.CuadreSiNoHayCola = Cuadra;
        var reloj = new RelojDePrueba(DateTime.UtcNow);
        await HastaAlDiaAsync(Subida(reloj));
        var cuando = DateTimeOffset.FromUnixTimeSeconds(new DateTimeOffset(reloj.AhoraUtc).ToUnixTimeSeconds()).UtcDateTime;

        // Otro trabajo sobre la misma base, como al reiniciar; sin red, para ver lo que dice antes de su primer cuadre.
        reloj.Avanzar(TimeSpan.FromHours(3));
        var otra = Subida(reloj);
        _central.SinRed = true;
        await VueltaAsync(otra);
        Assert.Equal((ComoVaElCuadre.Coincide, (DateTime?)cuando), (otra.Cuadre.Como, otra.Cuadre.UltimoUtc));
        Assert.Equal(ComoVaLaSubida.AlDia, otra.Estado.Como);

        // Y el primero después de arrancar va al quedar al día, sin esperar la hora.
        _central.SinRed = false;
        reloj.Avanzar(SubidaAlCentral.EntreCuadres);
        await VueltaAsync(otra);
        Assert.Equal(2, _central.Resumenes.Count);
        Assert.Equal((ComoVaElCuadre.Coincide, (DateTime?)reloj.AhoraUtc), (otra.Cuadre.Como, otra.Cuadre.UltimoUtc));
    }

    /// <summary>
    /// El reloj de la PC estaba adelantado y se corrige: la hora del último cuadre, o la de una pausa, queda en el futuro. Los cuadres
    /// siguen contando desde ahora; no se quedan esperando hasta que alguien reinicie el servicio.
    /// </summary>
    [Fact]
    public async Task Si_el_reloj_de_la_PC_se_atrasa_los_cuadres_siguen_sin_esperar_a_un_reinicio()
    {
        _central.CuadreSiNoHayCola = Cuadra;
        var reloj = new RelojDePrueba(DateTime.UtcNow);
        var subida = Subida(reloj);
        await HastaAlDiaAsync(subida);
        Assert.Single(_central.Resumenes);

        // El último cuadre queda tres días adelante. No hay cuadre en ese momento, pero sí al día: no hasta dentro de cuatro.
        reloj.Avanzar(-TimeSpan.FromDays(3));
        await VueltaAsync(subida);
        Assert.Single(_central.Resumenes);
        reloj.Avanzar(SubidaAlCentral.CuadreAlMenosCada);
        await VueltaAsync(subida);
        Assert.Equal(2, _central.Resumenes.Count);

        // Lo mismo con una pausa: el central deja de tener la ruta (se pregunta otra vez al día) y el reloj se atrasa.
        _central.CuadreSiNoHayCola = null;
        reloj.Avanzar(SubidaAlCentral.CuadreAlMenosCada);
        await VueltaAsync(subida);
        Assert.Equal((3, ComoVaElCuadre.CentralViejo), (_central.Resumenes.Count, subida.Cuadre.Como));
        _central.CuadreSiNoHayCola = Cuadra;
        reloj.Avanzar(-TimeSpan.FromDays(3));
        await VueltaAsync(subida);
        Assert.Equal(3, _central.Resumenes.Count);
        reloj.Avanzar(SubidaAlCentral.CuadreAlMenosCada);
        await VueltaAsync(subida);
        Assert.Equal((4, ComoVaElCuadre.Coincide), (_central.Resumenes.Count, subida.Cuadre.Como));
    }

    [Fact]
    public async Task Con_veinte_rondas_en_un_dia_deja_de_corregir_hasta_que_pasan_y_los_cuadres_siguen()
    {
        // Un central que siempre dice «distinto» y cada vez en menos tramos (así nunca son tres rondas sin mejorar), todos vacíos de su
        // lado: la tienda marca lo que tenga en ellos.
        var ronda = 0;
        _central.CuadreSiNoHayCola = r => Distinto(r, ["Departamentos"], tabla =>
            new DetalleDeUnaTabla(tabla, true, Enumerable.Range(0, 60 - ++ronda).Select(tramo => new DetalleDeUnTramo(tramo, [])).ToList()));
        var reloj = new RelojDePrueba(DateTime.UtcNow);
        var subida = Subida(reloj);
        await HastaAlDiaAsync(subida);
        Assert.Equal(1, ronda);

        // Cada hora la tienda cambia algo, lo sube y cuadra: otra ronda. Hasta veinte en un día.
        for (var hora = 1; hora <= SubidaAlCentral.RondasDelCuadrePorDia + 2; hora++)
        {
            await CambiarUnaMarcaAsync($"Hora {hora}");
            await HastaAlDiaAsync(subida);
            reloj.Avanzar(SubidaAlCentral.CuadreCadaHora);
            await VueltaAsync(subida);
            await HastaAlDiaAsync(subida);
        }
        Assert.Equal(SubidaAlCentral.RondasDelCuadrePorDia, ronda);
        Assert.Equal(SubidaAlCentral.RondasDelCuadrePorDia, _central.Resumenes.Count(r => r.Tramos is not null));
        // Los cuadres siguieron (el resumen solo), sin marcar nada más.
        Assert.Null(_central.Resumenes[^1].Tramos);
        Assert.Equal((0, ComoVaElCuadre.Corrigiendo, ComoVaLaSubida.AlDia), (await MarcasAsync(), subida.Cuadre.Como, subida.Estado.Como));
        Assert.Empty(await AvisosDelCuadreAsync());

        // Cuando pasa el día de las primeras, vuelve a corregir.
        reloj.Avanzar(TimeSpan.FromHours(3));
        await VueltaAsync(subida);
        Assert.Equal(SubidaAlCentral.RondasDelCuadrePorDia + 1, ronda);
    }
}
