using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Datos;
using PapeleriaPos.Datos.Central;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Central;

namespace PapeleriaPos.Pruebas.Datos;

/// <summary>
/// Lo que la tienda marca cuando el cuadre no coincide (docs/propuestas/central-cuadre.md, «Cuando no coincide», paso 6c): con el detalle
/// que contesta el central, la bandeja marca la fila que al central le falta, la que tiene distinta y la que le sobra, y al subir por el
/// camino de siempre la réplica vuelve a ser igual. El cuadre no escribe en ninguna tabla del negocio: solo marcas, y solo las que
/// tienen la forma de una llave de esa tabla. La tienda es una base de prueba con su catálogo mínimo y 300 sinónimos inventados,
/// subida a un central de prueba con lotes de verdad.
/// </summary>
public sealed class BandejaDelCentralCuadreTests : IAsyncLifetime
{
    private readonly CatalogoMinimo _catalogo = new();
    private BaseEnMemoria _tienda = null!;
    private CentralDePrueba _central = null!;
    private CuadreDelCentral _cuadre = null!;

    private Guid Sucursal => _catalogo.Matriz.Id;

    public async Task InitializeAsync()
    {
        _tienda = await BaseEnMemoria.CrearAsync();
        _central = await CentralDePrueba.CrearAsync();
        _cuadre = _central.Cuadre();
        await using var db = _tienda.Contexto();
        _catalogo.Agregar(db);
        await IdentidadDeLaInstalacion.FijarAsync(db, Sucursal);
        db.Sinonimos.AddRange(Enumerable.Range(0, 300).Select(i => new Sinonimo { Palabra = $"palabra-{i}", Equivale = "pluma" }));
        await db.SaveChangesAsync();
        await _central.EnlazarAsync(Sucursal);
        await BandejaDelCentral.EncenderAsync(db);
        await BandejaDelCentral.EmpezarSubidaCompletaAsync(db);
        Assert.True(await _central.SubirLoMarcadoAsync(db) > 0);
    }

    public async Task DisposeAsync()
    {
        await _tienda.DisposeAsync();
        await _central.DisposeAsync();
    }

    /// <summary>Lo que el central contesta al resumen de la tienda de ahora, como lo lee la tienda: pasado por el JSON del contrato.</summary>
    private async Task<RespuestaDelCuadre> CuadrarAsync(params string[] conTramos)
    {
        await using var db = _tienda.Contexto();
        var lectura = await ResumenDeLaBase.DeLaTiendaAsync(db, conTramos);
        Assert.NotNull(lectura);
        var resumen = new ResumenDelCuadre(ContratoDelCuadre.Cuadre, lectura.Sucursal, lectura.Epoca, lectura.Estructura, "1.0.0-prueba", lectura.Hasta,
            _central.Reloj.AhoraUtc, false, lectura.Tablas, null, conTramos.Length == 0 ? null : lectura.Tramos);
        var recepcion = await _cuadre.RecibirAsync(Sucursal, ContratoDelCuadre.Comprimir(resumen));
        Assert.True(recepcion.Http == 200, $"{recepcion.Http}: {(recepcion.Respuesta as ErrorDelCentral)?.Motivo}");
        var json = JsonSerializer.Serialize(Assert.IsType<RespuestaDelCuadre>(recepcion.Respuesta), ContratoDelCuadre.Json);
        return JsonSerializer.Deserialize<RespuestaDelCuadre>(json, ContratoDelCuadre.Json)!;
    }

    /// <summary>Algo que cambia la réplica por fuera de los lotes: lo que el cuadre tiene que encontrar.</summary>
    private async Task AlterarLaReplicaAsync(string sql)
    {
        await using var replica = await _central.Replicas.AbrirAsync(Sucursal, CancellationToken.None);
        await using var alterar = replica.CreateCommand();
        alterar.CommandText = sql;
        Assert.True(await alterar.ExecuteNonQueryAsync() > 0);
    }

    private async Task<string> IdDeAsync(string palabra)
    {
        await using var db = _tienda.Contexto();
        return await db.Database.SqlQueryRaw<string>("SELECT \"Id\" AS \"Value\" FROM \"Sinonimos\" WHERE \"Palabra\" = {0}", palabra).SingleAsync();
    }

    /// <summary>Las marcas de la bandeja: de qué tabla y con qué llave, en el orden en que se pusieron.</summary>
    private async Task<List<(string Tabla, string Llave)>> MarcasAsync()
    {
        await using var db = _tienda.Contexto();
        return (await db.PorSubir.AsNoTracking().OrderBy(p => p.Cambio).Select(p => new { p.Tabla, p.Llave }).ToListAsync())
            .Select(p => (p.Tabla, Llave(p.Llave))).ToList();
    }

    /// <summary>Cada tabla que sube, con sus filas y su suma: si el cuadre tocara alguna, cambiaría.</summary>
    private async Task<List<(string Tabla, long Filas, SumaDelCuadre Suma)>> LoQueTieneLaTiendaAsync()
    {
        await using var db = _tienda.Contexto();
        var leidas = new List<(string Tabla, long Filas, SumaDelCuadre Suma)>();
        foreach (var tabla in ResumenDeLaBase.Tablas)
        {
            var forma = new FormaFija();
            var (filas, suma) = (0L, SumaDelCuadre.Cero);
            await using var leer = db.Database.GetDbConnection().CreateCommand();
            await db.Database.OpenConnectionAsync();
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

    private static string Llave(params ValorDeFila[] valores) => JsonSerializer.Serialize(valores, ContratoDeSubida.Json);

    /// <summary>La llave de una marca (el JSON que escribe SQLite), escrita como <see cref="Llave(ValorDeFila[])"/> para compararlas.</summary>
    private static string Llave(string deLaBandeja) => Llave([.. JsonSerializer.Deserialize<List<ValorDeFila>>(deLaBandeja, ContratoDeSubida.Json)!]);

    [Fact]
    public async Task Con_el_detalle_del_central_marca_la_que_falta_la_distinta_y_la_que_sobra_y_al_subir_cuadra()
    {
        // En la réplica, por fuera de los lotes: en Sinonimos una fila cambiada, una que falta y una que sobra (el conteo queda igual); y
        // una cambiada en Departamentos.
        await AlterarLaReplicaAsync("UPDATE \"Sinonimos\" SET \"Equivale\" = 'alterada' WHERE \"Palabra\" = 'palabra-10'; "
            + "INSERT INTO \"Sinonimos\" (\"Id\", \"Palabra\", \"Equivale\", \"Activo\", \"Version\", \"ModificadoUtc\") "
            + "SELECT 'DE-MAS', 'de-mas', \"Equivale\", \"Activo\", \"Version\", \"ModificadoUtc\" FROM \"Sinonimos\" WHERE \"Palabra\" = 'palabra-11'; "
            + "DELETE FROM \"Sinonimos\" WHERE \"Palabra\" = 'palabra-11'; "
            + "UPDATE \"Departamentos\" SET \"Nombre\" = \"Nombre\" || ' (alterado)' WHERE rowid = (SELECT min(rowid) FROM \"Departamentos\");");
        var antes = await LoQueTieneLaTiendaAsync();

        var primera = await CuadrarAsync();
        Assert.Equal(["Departamentos", "Sinonimos"], primera.Distintas);
        var segunda = await CuadrarAsync([.. primera.Distintas]);
        Assert.All(segunda.Detalle, d => Assert.True(d.Completo));

        await using (var db = _tienda.Contexto())
        {
            Assert.Equal((3, 0), await BandejaDelCentral.MarcarLoDistintoAsync(db, segunda.Detalle.Single(d => d.Tabla == "Sinonimos")));
            Assert.Equal((1, 0), await BandejaDelCentral.MarcarLoDistintoAsync(db, segunda.Detalle.Single(d => d.Tabla == "Departamentos")));
        }
        // Solo esas: la que al central le falta, la que tiene distinta y la que le sobra. De 300 sinónimos, tres marcas.
        var marcas = await MarcasAsync();
        Assert.Equal(
            new[] { Llave(ValorDeFila.Texto("DE-MAS")), Llave(ValorDeFila.Texto(await IdDeAsync("palabra-10"))), Llave(ValorDeFila.Texto(await IdDeAsync("palabra-11"))) }
                .Order(StringComparer.Ordinal),
            marcas.Where(m => m.Tabla == "Sinonimos").Select(m => m.Llave).Order(StringComparer.Ordinal));
        string departamento;
        await using (var db = _tienda.Contexto())
            departamento = await db.Database.SqlQueryRaw<string>(
                "SELECT \"Id\" AS \"Value\" FROM \"Departamentos\" WHERE rowid = (SELECT min(rowid) FROM \"Departamentos\")").SingleAsync();
        Assert.Equal([Llave(ValorDeFila.Texto(departamento))], marcas.Where(m => m.Tabla == "Departamentos").Select(m => m.Llave));
        Assert.Equal(4, marcas.Count);
        // El cuadre no escribió en ninguna tabla del negocio.
        Assert.Equal(antes, await LoQueTieneLaTiendaAsync());

        // Sube por el camino de siempre (la que sobra, como «se borró») y la réplica vuelve a ser igual.
        await using (var db = _tienda.Contexto())
        {
            var lote = await LotesDeLaTienda.ArmarAsync(db);
            Assert.Equal([("Sinonimos", Llave(ValorDeFila.Texto("DE-MAS")))], lote!.Borrados.Select(b => (b.Tabla, Llave([.. b.Llave]))));
            AplicadorDeLotes.Revisar(lote);
            Assert.True(await _central.SubirLoMarcadoAsync(db) > 0);
        }
        Assert.Equal(ResultadoDelCuadre.Cuadra, (await CuadrarAsync()).Resultado);
        Assert.Equal(0L, await _central.LeerAsync(Sucursal, "SELECT count(*) FROM \"Sinonimos\" WHERE \"Id\" = 'DE-MAS' OR \"Equivale\" = 'alterada'"));
    }

    [Fact]
    public async Task Lo_que_ya_estaba_marcado_se_queda_con_su_marca_y_marcar_dos_veces_no_duplica()
    {
        var id = await IdDeAsync("palabra-5");
        await using var db = _tienda.Contexto();
        await db.Database.ExecuteSqlRawAsync("UPDATE \"Sinonimos\" SET \"Equivale\" = 'boli' WHERE \"Palabra\" = 'palabra-5'");
        var deLaTienda = await db.PorSubir.AsNoTracking().SingleAsync();

        Assert.Equal((1, 0), await BandejaDelCentral.MarcarLlavesAsync(db, "Sinonimos", [[ValorDeFila.Texto(id)], [ValorDeFila.Texto("NO-EXISTE")]]));
        Assert.Equal((0, 0), await BandejaDelCentral.MarcarLlavesAsync(db, "Sinonimos", [[ValorDeFila.Texto(id)], [ValorDeFila.Texto("NO-EXISTE")]]));

        // La de la tienda, con el número que ya tenía; la nueva, después.
        var marcas = await db.PorSubir.AsNoTracking().OrderBy(p => p.Cambio).ToListAsync();
        Assert.Equal([Llave(ValorDeFila.Texto(id)), Llave(ValorDeFila.Texto("NO-EXISTE"))], marcas.Select(m => Llave(m.Llave)));
        Assert.Equal(deLaTienda.Cambio, marcas[0].Cambio);
        Assert.True(marcas[1].Cambio > deLaTienda.Cambio);
    }

    [Fact]
    public async Task Una_llave_que_no_tiene_la_forma_de_la_tabla_no_se_marca_y_lo_marcado_arma_un_lote_que_pasa()
    {
        await using var db = _tienda.Contexto();
        // La llave de Sinonimos es un texto. Nada de esto lo es: dos valores, ninguno, un nulo, un entero, un real, unos bytes.
        IReadOnlyList<ValorDeFila>[] sinForma =
        [
            [ValorDeFila.Texto("A"), ValorDeFila.Texto("B")], [], [ValorDeFila.Nulo], [ValorDeFila.Entero(7)], [ValorDeFila.Real(7.5)],
            [ValorDeFila.Bytes([1, 2, 3])], null!,
        ];
        // Y esta sí, aunque nadie la tenga: se marca, y sube «se borró».
        IReadOnlyList<ValorDeFila> conForma = [ValorDeFila.Texto("'); DROP TABLE \"Ventas\"; --")];

        Assert.Equal((1, sinForma.Length), await BandejaDelCentral.MarcarLlavesAsync(db, "Sinonimos", [.. sinForma, conForma]));

        Assert.Equal([("Sinonimos", Llave(conForma[0]))], await MarcasAsync());
        var lote = await LotesDeLaTienda.ArmarAsync(db);
        AplicadorDeLotes.Revisar(lote!);
        Assert.Equal([("Sinonimos", Llave(conForma[0]))], lote!.Borrados.Select(b => (b.Tabla, Llave([.. b.Llave]))));
        Assert.Empty(lote.Tablas);
        Assert.True(await _central.SubirLoMarcadoAsync(db) > 0);
        Assert.Equal(ResultadoDelCuadre.Cuadra, (await CuadrarAsync()).Resultado);
    }

    [Theory]
    [InlineData("NoExiste")]
    [InlineData("Avisos")]
    [InlineData("PorSubir")]
    [InlineData("Secuencias")]
    [InlineData("Sinonimos\"; DROP TABLE \"Ventas")]
    [InlineData("sinonimos")]
    public async Task Una_tabla_que_no_sube_no_se_marca(string tabla)
    {
        await using var db = _tienda.Contexto();
        var error = await Assert.ThrowsAsync<ArgumentException>(() => BandejaDelCentral.MarcarLlavesAsync(db, tabla, [[ValorDeFila.Texto("X")]]));
        // El nombre que llegó no vuelve en el mensaje.
        Assert.DoesNotContain(tabla, error.Message, StringComparison.Ordinal);
        await Assert.ThrowsAsync<ArgumentException>(() => BandejaDelCentral.MarcarLoDistintoAsync(db,
            new DetalleDeUnaTabla(tabla, true, [new DetalleDeUnTramo(0, [new FilaDelDetalle([ValorDeFila.Texto("X")], SumaDelCuadre.Cero)])])));
        Assert.Empty(await MarcasAsync());
    }

    [Fact]
    public async Task Un_detalle_inventado_solo_puede_acabar_en_marcas()
    {
        var antes = await LoQueTieneLaTiendaAsync();
        var buena = await IdDeAsync("palabra-20");
        var suTramo = FormaFija.TramoDe([ValorDeFila.Texto(buena)]);
        var otroTramo = (suTramo + 1) % ContratoDelCuadre.Tramos;
        // Un central que miente: llaves que no son de la tabla, un tramo que no existe, una llave en un tramo que no es el suyo y una
        // fila que la tienda tiene, con una huella que no es.
        var detalle = new DetalleDeUnaTabla("Sinonimos", true,
        [
            new DetalleDeUnTramo(suTramo, [new FilaDelDetalle([ValorDeFila.Texto(buena)], new SumaDelCuadre(1, 2))]),
            new DetalleDeUnTramo(otroTramo,
            [
                new FilaDelDetalle([ValorDeFila.Entero(1)], SumaDelCuadre.Cero), new FilaDelDetalle([], SumaDelCuadre.Cero),
                new FilaDelDetalle([ValorDeFila.Texto("A"), ValorDeFila.Texto("B")], SumaDelCuadre.Cero),
                new FilaDelDetalle([ValorDeFila.Texto("INVENTADA")], SumaDelCuadre.Cero),
            ]),
            new DetalleDeUnTramo(ContratoDelCuadre.Tramos, [new FilaDelDetalle([ValorDeFila.Texto("FUERA")], SumaDelCuadre.Cero)]),
            new DetalleDeUnTramo(-1, [new FilaDelDetalle([ValorDeFila.Texto("FUERA")], SumaDelCuadre.Cero)]),
        ]);

        int marcadas, saltadas;
        await using (var db = _tienda.Contexto())
            (marcadas, saltadas) = await BandejaDelCentral.MarcarLoDistintoAsync(db, detalle);

        // Se saltan las tres que no tienen la forma; se marca la inventada (sube «se borró», y el central no la tenía) y todo lo que la
        // tienda tiene en esos dos tramos, que es lo que un central con esos tramos así no tendría igual.
        Assert.Equal(3, saltadas);
        var marcas = await MarcasAsync();
        Assert.Equal(marcadas, marcas.Count);
        Assert.All(marcas, m => Assert.Equal("Sinonimos", m.Tabla));
        Assert.Contains(Llave(ValorDeFila.Texto("INVENTADA")), marcas.Select(m => m.Llave));
        Assert.Contains(Llave(ValorDeFila.Texto(buena)), marcas.Select(m => m.Llave));
        Assert.DoesNotContain(Llave(ValorDeFila.Texto("FUERA")), marcas.Select(m => m.Llave));
        Assert.InRange(marcas.Count, 2, 40);
        Assert.Equal(antes, await LoQueTieneLaTiendaAsync());
        // Y lo marcado sube sin detener nada.
        await using (var db = _tienda.Contexto())
        {
            AplicadorDeLotes.Revisar((await LotesDeLaTienda.ArmarAsync(db))!);
            Assert.True(await _central.SubirLoMarcadoAsync(db) > 0);
        }
        Assert.Equal(ResultadoDelCuadre.Cuadra, (await CuadrarAsync()).Resultado);
    }

    /// <summary>
    /// Al central le falta casi toda la tabla y el detalle cabe, porque él tiene pocas filas. Son demasiadas llaves para marcarlas una
    /// por una: la tienda marca la tabla entera de una sola orden, y por llave solo la que el central tiene de más. Al subir, cuadra.
    /// </summary>
    [Fact]
    public async Task Con_demasiadas_filas_por_marcar_marca_la_tabla_entera_y_por_llave_solo_lo_que_sobra_en_el_central()
    {
        await AlterarLaReplicaAsync("INSERT INTO \"Sinonimos\" (\"Id\", \"Palabra\", \"Equivale\", \"Activo\", \"Version\", \"ModificadoUtc\") "
            + "SELECT 'DE-MAS', 'de-mas', \"Equivale\", \"Activo\", \"Version\", \"ModificadoUtc\" FROM \"Sinonimos\" WHERE \"Palabra\" = 'palabra-11'; "
            + "DELETE FROM \"Sinonimos\" WHERE \"Palabra\" NOT IN ('palabra-1', 'palabra-2', 'de-mas');");
        var antes = await LoQueTieneLaTiendaAsync();
        var detalle = (await CuadrarAsync("Sinonimos")).Detalle.Single();
        Assert.True(detalle.Completo);

        int marcadas, saltadas;
        await using (var db = _tienda.Contexto())
            (marcadas, saltadas) = await BandejaDelCentral.MarcarLoDistintoAsync(db, detalle, llavesSueltasMaximas: 50);

        // Los 300 de la tienda (también los dos que el central tiene igual: es la tabla entera) y la que sobra allá.
        Assert.Equal((301, 0), (marcadas, saltadas));
        var marcas = await MarcasAsync();
        Assert.Equal(301, marcas.Count);
        Assert.All(marcas, m => Assert.Equal("Sinonimos", m.Tabla));
        Assert.Contains(Llave(ValorDeFila.Texto("DE-MAS")), marcas.Select(m => m.Llave));
        Assert.Equal(antes, await LoQueTieneLaTiendaAsync());
        await using (var db = _tienda.Contexto())
            Assert.True(await _central.SubirLoMarcadoAsync(db) > 0);
        Assert.Equal(ResultadoDelCuadre.Cuadra, (await CuadrarAsync()).Resultado);

        // Con el tope de siempre, las mismas filas se marcan una por una: sin los dos que el central tiene igual.
        await AlterarLaReplicaAsync("DELETE FROM \"Sinonimos\" WHERE \"Palabra\" NOT IN ('palabra-1', 'palabra-2');");
        detalle = (await CuadrarAsync("Sinonimos")).Detalle.Single();
        await using (var db = _tienda.Contexto())
            Assert.Equal((298, 0), await BandejaDelCentral.MarcarLoDistintoAsync(db, detalle));
    }

    [Fact]
    public async Task Marcar_muchas_llaves_va_por_partes_y_marca_todas()
    {
        await using var db = _tienda.Contexto();
        var llaves = Enumerable.Range(0, 1203).Select(i => (IReadOnlyList<ValorDeFila>)[ValorDeFila.Texto($"MUCHAS-{i}")]).ToList();
        Assert.Equal((1203, 0), await BandejaDelCentral.MarcarLlavesAsync(db, "Sinonimos", llaves));
        Assert.Equal(1203, await db.PorSubir.CountAsync());
        // Dentro de una transacción de quien llama, todo va en ella.
        await using (var transaccion = await db.Database.BeginTransactionAsync())
        {
            Assert.Equal((1, 0), await BandejaDelCentral.MarcarLlavesAsync(db, "Sinonimos", [[ValorDeFila.Texto("EN-LA-TRANSACCION")]]));
            await transaccion.RollbackAsync();
        }
        Assert.Equal(1203, await db.PorSubir.CountAsync());
    }
}
