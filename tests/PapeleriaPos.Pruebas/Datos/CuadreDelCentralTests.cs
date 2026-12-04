using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using PapeleriaPos.Datos;
using PapeleriaPos.Datos.Central;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Central;

namespace PapeleriaPos.Pruebas.Datos;

/// <summary>
/// El central cuadra (docs/propuestas/central-cuadre.md, paso 6b): compara el resumen de una tienda con el de su réplica y contesta
/// qué tablas no coinciden; de las que llegan con sus tramos, el detalle con que la tienda sabe qué fila falta, cuál es distinta y
/// cuál sobra; solo compara en el mismo instante y con la misma estructura; no se cruza con un lote; guarda cada cuadre con nombres
/// y sin cuentas; y avisa cuando una tabla lleva tres rondas sin mejorar. La tienda es una base de prueba con su catálogo mínimo y
/// 300 sinónimos inventados, subida al central con lotes de verdad. Cuándo avisa, qué no quita un aviso y qué dice el estado para
/// el latido van en <c>CuadreDelCentralTests.Avisos.cs</c>.
/// </summary>
public sealed partial class CuadreDelCentralTests : IAsyncLifetime
{
    private const string Programa = "1.0.0-prueba";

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

    /// <summary>El resumen que mandaría la tienda ahora: su lectura, con los tramos de las tablas que se pidan.</summary>
    private async Task<ResumenDelCuadre> ResumenAsync(params string[] conTramos)
    {
        await using var db = _tienda.Contexto();
        var lectura = await ResumenDeLaBase.DeLaTiendaAsync(db, conTramos);
        Assert.NotNull(lectura);
        return new ResumenDelCuadre(ContratoDelCuadre.Cuadre, lectura.Sucursal, lectura.Epoca, lectura.Estructura, Programa, lectura.Hasta,
            new DateTime(2026, 12, 4, 2, 10, 11, DateTimeKind.Utc), false, lectura.Tablas, null, conTramos.Length == 0 ? null : lectura.Tramos);
    }

    private Task<RecepcionDelCuadre> MandarAsync(ResumenDelCuadre resumen, CuadreDelCentral? cuadre = null) =>
        (cuadre ?? _cuadre).RecibirAsync(Sucursal, ContratoDelCuadre.Comprimir(resumen));

    /// <summary>Lo que el central contesta a un resumen, como lo lee la tienda: pasado por el JSON del contrato.</summary>
    private async Task<RespuestaDelCuadre> CuadrarAsync(ResumenDelCuadre resumen, CuadreDelCentral? cuadre = null) =>
        Respuesta(await MandarAsync(resumen, cuadre));

    private static RespuestaDelCuadre Respuesta(RecepcionDelCuadre recepcion)
    {
        Assert.True(recepcion.Http == 200, $"{recepcion.Http}: {(recepcion.Respuesta as ErrorDelCentral)?.Motivo}");
        var json = JsonSerializer.Serialize(Assert.IsType<RespuestaDelCuadre>(recepcion.Respuesta), ContratoDelCuadre.Json);
        return JsonSerializer.Deserialize<RespuestaDelCuadre>(json, ContratoDelCuadre.Json)!;
    }

    private static ErrorDelCentral Error(RecepcionDelCuadre recepcion, int http)
    {
        Assert.Equal(http, recepcion.Http);
        return Assert.IsType<ErrorDelCentral>(recepcion.Respuesta);
    }

    /// <summary>La tienda cambia algo y lo sube: la réplica pasa a otro instante.</summary>
    private async Task CambiarYSubirAsync(string sql)
    {
        await using var db = _tienda.Contexto();
        await db.Database.ExecuteSqlRawAsync(sql);
        Assert.True(await _central.SubirLoMarcadoAsync(db) > 0);
    }

    /// <summary>Algo que cambia la réplica por fuera de los lotes: lo que el cuadre tiene que encontrar.</summary>
    private async Task AlterarLaReplicaAsync(string sql)
    {
        await using var replica = await _central.Replicas.AbrirAsync(Sucursal, CancellationToken.None);
        await using var alterar = replica.CreateCommand();
        alterar.CommandText = sql;
        Assert.True(await alterar.ExecuteNonQueryAsync() > 0);
    }

    private async Task<List<CuadreDeSucursal>> GuardadosAsync()
    {
        await using var db = _central.Base();
        return await db.Cuadres.AsNoTracking().OrderBy(c => c.Id).ToListAsync();
    }

    private async Task<List<AvisoDelCentral>> AvisosAsync()
    {
        await using var db = _central.Base();
        return await db.Avisos.AsNoTracking().OrderBy(a => a.Id).ToListAsync();
    }

    private async Task<EstadoDelCuadre> EstadoAsync(Guid? sucursal = null) =>
        (await _cuadre.EstadoAsync()).Single(e => e.Sucursal == (sucursal ?? Sucursal));

    private static string Json(IEnumerable<ValorDeFila> llave) => JsonSerializer.Serialize(llave.ToList(), ContratoDelCuadre.Json);

    private static byte[] Gzip(string texto)
    {
        using var salida = new MemoryStream();
        using (var gzip = new GZipStream(salida, CompressionLevel.Fastest, leaveOpen: true))
            gzip.Write(Encoding.UTF8.GetBytes(texto));
        return salida.ToArray();
    }

    /// <summary>La llave de un sinónimo de la tienda, como va en el detalle.</summary>
    private async Task<string> LlaveDeAsync(string palabra)
    {
        await using var db = _tienda.Contexto();
        var id = await db.Database.SqlQueryRaw<string>("SELECT \"Id\" AS \"Value\" FROM \"Sinonimos\" WHERE \"Palabra\" = {0}", palabra).SingleAsync();
        return Json([ValorDeFila.Texto(id)]);
    }

    /// <summary>
    /// Lo que la tienda saca de un detalle (el paso 6c lo hará de verdad): con sus filas de esos tramos, las llaves que al central le
    /// faltan, las que tiene distintas y las que le sobran.
    /// </summary>
    private async Task<(List<string> Faltan, List<string> Distintas, List<string> Sobran)> CompararAsync(DetalleDeUnaTabla detalle)
    {
        var tabla = ResumenDeLaBase.Tablas.Single(t => t.Nombre == detalle.Tabla);
        var posiciones = tabla.Llave.Select(c => tabla.Columnas.ToList().IndexOf(c)).ToList();
        var tramos = detalle.Tramos.Select(t => t.Tramo).ToHashSet();
        var mias = new Dictionary<string, SumaDelCuadre>(StringComparer.Ordinal);
        await using (var db = _tienda.Contexto())
        {
            var conexion = (SqliteConnection)db.Database.GetDbConnection();
            await using var leer = conexion.CreateCommand();
            leer.CommandText = $"SELECT {string.Join(", ", tabla.Columnas.Select(c => $"\"{c}\""))} FROM \"{tabla.Nombre}\"";
            await using var lector = await leer.ExecuteReaderAsync();
            while (await lector.ReadAsync())
            {
                var valores = Enumerable.Range(0, lector.FieldCount).Select(i => ValorDeFila.DeSqlite(lector.GetValue(i))).ToList();
                var llave = posiciones.Select(p => valores[p]).ToList();
                if (tramos.Contains(FormaFija.TramoDe(llave)))
                    mias.Add(Json(llave), FormaFija.HuellaDe(valores));
            }
        }
        // Cada llave del detalle cae en el tramo que dice, y ninguna va dos veces.
        Assert.All(detalle.Tramos, t => Assert.All(t.Llaves, f => Assert.Equal(t.Tramo, FormaFija.TramoDe(f.Llave))));
        var suyas = detalle.Tramos.SelectMany(t => t.Llaves).ToDictionary(f => Json(f.Llave), f => f.Huella, StringComparer.Ordinal);
        return (mias.Keys.Except(suyas.Keys).Order(StringComparer.Ordinal).ToList(),
            mias.Keys.Where(llave => suyas.TryGetValue(llave, out var huella) && huella != mias[llave]).Order(StringComparer.Ordinal).ToList(),
            suyas.Keys.Except(mias.Keys).Order(StringComparer.Ordinal).ToList());
    }

    [Fact]
    public async Task Una_replica_igual_a_su_tienda_cuadra_y_queda_guardado()
    {
        var resumen = await ResumenAsync();
        Assert.True(resumen.Tablas.Sum(t => t.Filas) > 300);
        // Otra conexión a la réplica ve si alguien escribe en ella mientras tanto.
        await using var testigo = new SqliteConnection(ReplicasDelCentral.Cadena(_central.Replicas.RutaDe(Sucursal)));
        await testigo.OpenAsync();
        async Task<long> VersionDeLosDatosAsync()
        {
            await using var leer = testigo.CreateCommand();
            leer.CommandText = "PRAGMA data_version";
            return (long)(await leer.ExecuteScalarAsync())!;
        }
        var antes = await VersionDeLosDatosAsync();

        var respuesta = await CuadrarAsync(resumen);

        Assert.Equal(ResultadoDelCuadre.Cuadra, respuesta.Resultado);
        // Dice en qué instante va la réplica (el mismo) y su hora: la del central, no la que dijo la tienda.
        Assert.Equal((resumen.Epoca, resumen.Hasta, _central.Reloj.AhoraUtc), (respuesta.Epoca, respuesta.Hasta, respuesta.AhoraUtc));
        Assert.Empty(respuesta.Distintas);
        Assert.Empty(respuesta.SinComparar);
        Assert.Empty(respuesta.Dias);
        Assert.Empty(respuesta.Detalle);
        // El cuadre no escribió en la réplica.
        Assert.Equal(antes, await VersionDeLosDatosAsync());

        // Queda guardado en central.db: de quién, en qué instante, cuándo (hora del central) y cómo salió.
        var guardado = Assert.Single(await GuardadosAsync());
        Assert.Equal((Sucursal, resumen.Epoca, resumen.Hasta, _central.Reloj.AhoraUtc, "cuadra"),
            (guardado.SucursalId, guardado.Epoca, guardado.Hasta, guardado.FechaUtc, guardado.Resultado));
        Assert.Equal(("[]", "[]", resumen.Estructura, Programa),
            (guardado.Distintas, guardado.SinComparar, guardado.Estructura, guardado.Programa));
        Assert.Empty(await AvisosAsync());

        // Con los tramos de tablas que coinciden cuadra igual, y su detalle va completo y sin nada.
        var conTramos = await CuadrarAsync(await ResumenAsync("Sinonimos", "Marcas"));
        Assert.Equal(ResultadoDelCuadre.Cuadra, conTramos.Resultado);
        Assert.Equal([("Marcas", true, 0), ("Sinonimos", true, 0)], conTramos.Detalle.Select(d => (d.Tabla, d.Completo, d.Tramos.Count)));
    }

    [Fact]
    public async Task Una_fila_que_falta_una_distinta_y_una_que_sobra_salen_en_el_detalle()
    {
        // En la réplica, por fuera de los lotes: en Sinonimos una fila cambiada, una que falta y una que sobra (el conteo queda
        // igual); y una cambiada en Departamentos.
        await AlterarLaReplicaAsync("UPDATE \"Sinonimos\" SET \"Equivale\" = 'alterada' WHERE \"Palabra\" = 'palabra-10'; "
            + "INSERT INTO \"Sinonimos\" (\"Id\", \"Palabra\", \"Equivale\", \"Activo\", \"Version\", \"ModificadoUtc\") "
            + "SELECT 'DE-MAS', 'de-mas', \"Equivale\", \"Activo\", \"Version\", \"ModificadoUtc\" FROM \"Sinonimos\" WHERE \"Palabra\" = 'palabra-11'; "
            + "DELETE FROM \"Sinonimos\" WHERE \"Palabra\" = 'palabra-11'; "
            + "UPDATE \"Departamentos\" SET \"Nombre\" = \"Nombre\" || ' (alterado)' WHERE rowid = (SELECT min(rowid) FROM \"Departamentos\");");

        // Primera petición, el resumen: el central dice qué tablas no coinciden, y nada más.
        var primera = await CuadrarAsync(await ResumenAsync());
        Assert.Equal(ResultadoDelCuadre.Distinto, primera.Resultado);
        Assert.Equal(["Departamentos", "Sinonimos"], primera.Distintas);
        Assert.Empty(primera.Detalle);
        Assert.Empty(primera.SinComparar);

        // Segunda, con los tramos de esas tablas: el detalle de los tramos que no coinciden.
        var segunda = await CuadrarAsync(await ResumenAsync([.. primera.Distintas]));
        Assert.Equal(ResultadoDelCuadre.Distinto, segunda.Resultado);
        Assert.Equal(["Departamentos", "Sinonimos"], segunda.Distintas);
        Assert.Equal(["Departamentos", "Sinonimos"], segunda.Detalle.Select(d => d.Tabla));
        Assert.All(segunda.Detalle, d => Assert.True(d.Completo));
        var sinonimos = segunda.Detalle.Single(d => d.Tabla == "Sinonimos");
        // A lo más tres de los 256 tramos (el de cada fila tocada), y de 300 filas viajan unas cuantas llaves.
        Assert.InRange(sinonimos.Tramos.Count, 1, 3);
        Assert.InRange(sinonimos.Tramos.Sum(t => t.Llaves.Count), 2, 30);

        // Con eso la tienda sabe exactamente qué: la que al central le falta, la que tiene distinta y la que le sobra.
        var (faltan, distintas, sobran) = await CompararAsync(sinonimos);
        Assert.Equal([await LlaveDeAsync("palabra-11")], faltan);
        Assert.Equal([await LlaveDeAsync("palabra-10")], distintas);
        Assert.Equal([Json([ValorDeFila.Texto("DE-MAS")])], sobran);
        var departamentos = await CompararAsync(segunda.Detalle.Single(d => d.Tabla == "Departamentos"));
        Assert.Equal((0, 1, 0), (departamentos.Faltan.Count, departamentos.Distintas.Count, departamentos.Sobran.Count));

        // Lo guardado: las tablas por nombre y, cuando llegaron sus tramos, en cuántos no coincidieron. Ni filas ni sumas.
        var guardados = await GuardadosAsync();
        Assert.Equal(["distinto", "distinto"], guardados.Select(g => g.Resultado));
        Assert.Equal("""[{"tabla":"Departamentos","tramos":null},{"tabla":"Sinonimos","tramos":null}]""", guardados[0].Distintas);
        Assert.Equal($$"""[{"tabla":"Departamentos","tramos":1},{"tabla":"Sinonimos","tramos":{{sinonimos.Tramos.Count}}}]""", guardados[1].Distintas);
        // Y el registro del central dice las tablas, nada de lo que traen.
        var linea = _central.Registro.Textos.Last(t => t.StartsWith("Cuadre de ", StringComparison.Ordinal));
        Assert.Contains("distinto. Tablas distintas: Departamentos, Sinonimos.", linea, StringComparison.Ordinal);
        Assert.DoesNotContain(_central.Registro.Textos, t => t.Contains("alterad", StringComparison.Ordinal) || t.Contains("palabra-", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Un_detalle_que_no_cabe_lo_dice_y_cada_tramo_va_entero()
    {
        // Todas las filas de dos tablas, distintas en la réplica: los 300 sinónimos caen en casi todos los tramos.
        await AlterarLaReplicaAsync("UPDATE \"Sinonimos\" SET \"Equivale\" = 'alterada'; UPDATE \"Departamentos\" SET \"Nombre\" = \"Nombre\" || ' (alterado)';");
        var resumen = await ResumenAsync("Departamentos", "Sinonimos");
        IReadOnlyList<TramoDelCuadre> enElCentral;
        await using (var replica = await _central.Replicas.AbrirAsync(Sucursal, CancellationToken.None))
            enElCentral = Assert.Single((await ResumenDeLaBase.DeLaReplicaAsync(replica, ["Sinonimos"])).Tramos).Tramos;

        // Con sitio para todo, va todo: cada fila de la réplica, una vez.
        var todo = await CuadrarAsync(resumen);
        Assert.All(todo.Detalle, d => Assert.True(d.Completo));
        Assert.Equal(300, todo.Detalle.Single(d => d.Tabla == "Sinonimos").Tramos.Sum(t => t.Llaves.Count));

        // Con sitio para los departamentos y diez llaves más, entre todas las tablas: van los tramos que caben, enteros, y la tabla
        // que no cupo dice que no está completa.
        var departamentos = todo.Detalle.Single(d => d.Tabla == "Departamentos").Tramos.Sum(t => t.Llaves.Count);
        var corto = await CuadrarAsync(resumen, _central.Cuadre(new OpcionesDelCuadre { LlavesDelDetalle = departamentos + 10 }));
        Assert.Equal(ResultadoDelCuadre.Distinto, corto.Resultado);
        var sinonimos = corto.Detalle.Single(d => d.Tabla == "Sinonimos");
        Assert.False(sinonimos.Completo);
        Assert.NotEmpty(sinonimos.Tramos);
        Assert.InRange(sinonimos.Tramos.Sum(t => t.Llaves.Count), 1, 10);
        Assert.All(sinonimos.Tramos, t => Assert.Equal(enElCentral[t.Tramo].Filas, t.Llaves.Count));
        // La que sí cupo lo dice también.
        Assert.True(corto.Detalle.Single(d => d.Tabla == "Departamentos").Completo);

        // Un tramo con más llaves de las que caben no va, aunque no vaya ningún otro: con sitio para una sola, va un tramo de una.
        var una = await CuadrarAsync(resumen, _central.Cuadre(new OpcionesDelCuadre { LlavesDelDetalle = 1 }));
        Assert.Single(Assert.Single(una.Detalle.SelectMany(d => d.Tramos)).Llaves);
        Assert.Contains(una.Detalle, d => !d.Completo);

        // Sin sitio para ninguna no va ningún tramo: el techo no se pasa ni por uno. Cada tabla dice que no está completa.
        var ninguna = await CuadrarAsync(resumen, _central.Cuadre(new OpcionesDelCuadre { LlavesDelDetalle = 0 }));
        Assert.Equal(["Departamentos", "Sinonimos"], ninguna.Detalle.Select(d => d.Tabla));
        Assert.All(ninguna.Detalle, d => Assert.Equal((false, 0), (d.Completo, d.Tramos.Count)));
    }

    [Fact]
    public async Task El_detalle_tiene_un_techo_en_bytes_que_una_llave_larga_no_rebasa()
    {
        // Todas las filas distintas en la réplica y, además, una fila de más con una llave larguísima y con letras que en el JSON
        // pesan más que una: ese tramo solo ya pasa del techo que se va a poner.
        var larga = string.Concat(Enumerable.Repeat("llave-larguísima-", 6_000));
        await AlterarLaReplicaAsync("UPDATE \"Sinonimos\" SET \"Equivale\" = 'alterada'; "
            + "INSERT INTO \"Sinonimos\" (\"Id\", \"Palabra\", \"Equivale\", \"Activo\", \"Version\", \"ModificadoUtc\") "
            + $"SELECT '{larga}', 'de-mas', \"Equivale\", \"Activo\", \"Version\", \"ModificadoUtc\" FROM \"Sinonimos\" LIMIT 1;");
        var resumen = await ResumenAsync("Sinonimos");
        IReadOnlyList<TramoDelCuadre> enElCentral;
        await using (var replica = await _central.Replicas.AbrirAsync(Sucursal, CancellationToken.None))
            enElCentral = Assert.Single((await ResumenDeLaBase.DeLaReplicaAsync(replica, ["Sinonimos"])).Tramos).Tramos;
        var elDeLaLarga = FormaFija.TramoDe([ValorDeFila.Texto(larga)]);
        static int Pesa(IReadOnlyList<DetalleDeUnaTabla> detalle) => JsonSerializer.SerializeToUtf8Bytes(detalle, ContratoDelCuadre.Json).Length;

        // Con el techo de verdad cabe todo, también la larga.
        var todo = await CuadrarAsync(resumen);
        Assert.True(Assert.Single(todo.Detalle).Completo);
        Assert.Equal(301, todo.Detalle[0].Tramos.Sum(t => t.Llaves.Count));
        Assert.True(Pesa(todo.Detalle) > 100_000);

        // Con un techo menor que ese tramo: no va, la tabla dice que no está completa, y los demás van enteros.
        const int Techo = 60_000;
        var corto = await CuadrarAsync(resumen, _central.Cuadre(new OpcionesDelCuadre { BytesDelDetalle = Techo }));
        var sinonimos = Assert.Single(corto.Detalle);
        Assert.False(sinonimos.Completo);
        Assert.DoesNotContain(sinonimos.Tramos, t => t.Tramo == elDeLaLarga);
        Assert.Equal(enElCentral.Count(t => t.Filas > 0) - 1, sinonimos.Tramos.Count);
        Assert.All(sinonimos.Tramos, t => Assert.Equal(enElCentral[t.Tramo].Filas, t.Llaves.Count));
        Assert.Equal(301 - enElCentral[elDeLaLarga].Filas, sinonimos.Tramos.Sum(t => t.Llaves.Count));
        Assert.InRange(Pesa(corto.Detalle), 1, Techo);

        // Con uno en que no cabe ni un tramo, la tabla va sin tramos y lo dice.
        var nada = await CuadrarAsync(resumen, _central.Cuadre(new OpcionesDelCuadre { BytesDelDetalle = 100 }));
        Assert.Equal((false, 0), (Assert.Single(nada.Detalle).Completo, nada.Detalle[0].Tramos.Count));
        Assert.InRange(Pesa(nada.Detalle), 1, 100);
    }

    [Fact]
    public async Task Las_llaves_largas_que_no_caben_en_una_respuesta_se_cortan_en_el_techo()
    {
        // 300 filas de más en la réplica con llaves de 2,000 letras que en el JSON pesan seis veces: juntas pasan del límite de una
        // respuesta, aunque son muchas menos que las llaves que caben por número.
        await AlterarLaReplicaAsync("INSERT INTO \"Sinonimos\" (\"Id\", \"Palabra\", \"Equivale\", \"Activo\", \"Version\", \"ModificadoUtc\") "
            + "SELECT replace(hex(zeroblob(1000)), '0', 'ñ') || \"Id\", 'larga-' || \"Id\", \"Equivale\", \"Activo\", \"Version\", \"ModificadoUtc\" "
            + "FROM \"Sinonimos\";");
        IReadOnlyList<TramoDelCuadre> enElCentral;
        await using (var replica = await _central.Replicas.AbrirAsync(Sucursal, CancellationToken.None))
            enElCentral = Assert.Single((await ResumenDeLaBase.DeLaReplicaAsync(replica, ["Sinonimos"])).Tramos).Tramos;
        Assert.True(enElCentral.Sum(t => t.Filas) < ContratoDelCuadre.LlavesDelDetalleMaximas);

        var recepcion = await MandarAsync(await ResumenAsync("Sinonimos"));

        // Lo que sale, como va por el cable: bajo el límite de la respuesta, con el detalle bajo su techo y casi lleno.
        var respuesta = Assert.IsType<RespuestaDelCuadre>(recepcion.Respuesta);
        Assert.True(JsonSerializer.SerializeToUtf8Bytes(respuesta, ContratoDelCuadre.Json).Length < ContratoDelCuadre.BytesDeLaRespuestaMaximos);
        var pesa = JsonSerializer.SerializeToUtf8Bytes(respuesta.Detalle, ContratoDelCuadre.Json).Length;
        Assert.InRange(pesa, ContratoDelCuadre.BytesDelDetalleMaximos / 2, ContratoDelCuadre.BytesDelDetalleMaximos);
        var sinonimos = Assert.Single(respuesta.Detalle);
        Assert.False(sinonimos.Completo);
        Assert.NotEmpty(sinonimos.Tramos);
        Assert.All(sinonimos.Tramos, t => Assert.Equal(enElCentral[t.Tramo].Filas, t.Llaves.Count));
    }

    [Fact]
    public void Lo_demas_de_la_respuesta_mas_grande_y_el_techo_del_detalle_caben_en_su_limite()
    {
        // Lo más que pesa una respuesta sin su detalle: todas las tablas del central distintas; y sin comparar, las del central y
        // todas las que puede mandar una tienda, con los nombres más largos que acepta el contrato. (Los días llegan en el 6d, con
        // su propia cuenta.)
        var delCentral = ResumenDeLaBase.Tablas.Select(t => t.Nombre).ToList();
        var deLaTienda = Enumerable.Range(0, ContratoDeSubida.TablasMaximas).Select(i => new string('T', 125) + i.ToString("000")).ToList();
        Assert.All(deLaTienda, nombre => Assert.Equal(128, nombre.Length));
        var respuesta = new RespuestaDelCuadre(ResultadoDelCuadre.Distinto, Guid.NewGuid(), long.MaxValue,
            new DateTime(2026, 12, 4, 2, 10, 13, DateTimeKind.Utc).AddTicks(1_234_567), delCentral, [.. delCentral, .. deLaTienda], [], []);

        var loDemas = JsonSerializer.SerializeToUtf8Bytes(respuesta, ContratoDelCuadre.Json).Length;

        Assert.True(loDemas + ContratoDelCuadre.BytesDelDetalleMaximos <= ContratoDelCuadre.BytesDeLaRespuestaMaximos, $"{loDemas:N0} bytes");
    }

    [Fact]
    public async Task En_otro_instante_no_se_compara_y_no_es_una_diferencia()
    {
        var viejo = await ResumenAsync();
        // La tienda siguió y subió: la réplica ya va en otro cambio. Y además no coincide.
        await CambiarYSubirAsync("UPDATE \"Marcas\" SET \"Nombre\" = 'Otra marca'");
        await AlterarLaReplicaAsync("UPDATE \"Sinonimos\" SET \"Equivale\" = 'alterada'");
        var hasta = await _central.HastaAsync(Sucursal);
        Assert.True(hasta > viejo.Hasta);

        // Un resumen de antes: no se compara, y la respuesta dice en qué instante va la réplica.
        var deAntes = await CuadrarAsync(viejo with { Tramos = (await ResumenAsync("Sinonimos")).Tramos });
        Assert.Equal((ResultadoDelCuadre.OtroInstante, viejo.Epoca, hasta), (deAntes.Resultado, deAntes.Epoca, deAntes.Hasta));
        Assert.Empty(deAntes.Distintas);
        Assert.Empty(deAntes.Detalle);

        // De otra época (la tienda restauró su base): tampoco.
        var deOtraEpoca = await CuadrarAsync((await ResumenAsync()) with { Epoca = Guid.NewGuid() });
        Assert.Equal((ResultadoDelCuadre.OtroInstante, viejo.Epoca, hasta), (deOtraEpoca.Resultado, deOtraEpoca.Epoca, deOtraEpoca.Hasta));

        // Una sucursal enlazada que todavía no sube nada no tiene réplica: va atrás de todo, y el cuadre no se la crea.
        var sinReplica = await _central.SucursalAsync();
        var nada = Respuesta(await _cuadre.RecibirAsync(sinReplica, ContratoDelCuadre.Comprimir(viejo with { Sucursal = sinReplica })));
        Assert.Equal((ResultadoDelCuadre.OtroInstante, Guid.Empty, 0L), (nada.Resultado, nada.Epoca, nada.Hasta));
        Assert.False(File.Exists(_central.Replicas.RutaDe(sinReplica)));

        // Nada de eso es una diferencia: queda guardado como lo que fue, sin tablas y sin aviso.
        var guardados = await GuardadosAsync();
        Assert.Equal(["otroInstante", "otroInstante", "otroInstante"], guardados.Select(g => g.Resultado));
        Assert.All(guardados, g => Assert.Equal("[]", g.Distintas));
        Assert.Empty(await AvisosAsync());
        Assert.Equal((false, (DateTime?)null), ((await EstadoAsync()).Falla, (await EstadoAsync()).ComparadoUtc));

        // En el mismo instante sí se compara, y ahí sale.
        Assert.Equal(ResultadoDelCuadre.Distinto, (await CuadrarAsync(await ResumenAsync())).Resultado);
    }

    [Fact]
    public async Task Un_lote_y_un_cuadre_de_la_misma_sucursal_no_se_cruzan()
    {
        // La tienda toma su resumen y enseguida cambia algo: ya tiene otro lote listo.
        var resumen = await ResumenAsync();
        LoteDeSubida lote;
        await using (var db = _tienda.Contexto())
        {
            await db.Database.ExecuteSqlRawAsync("UPDATE \"Marcas\" SET \"Nombre\" = 'Otra marca'");
            lote = (await LotesDeLaTienda.ArmarAsync(db))!;
        }

        // El lote llega cuando el cuadre ya tiene el candado: espera. Y otro cuadre de la misma sucursal, a la par, no entra.
        Task<RecepcionDelLote>? elLote = null;
        var elLoteEspero = false;
        RecepcionDelCuadre? elSegundo = null;
        CuadreDelCentral cuadre = null!;
        cuadre = _central.Cuadre(new OpcionesDelCuadre
        {
            ConElCandado = () =>
            {
                elLote = Task.Run(() => _central.RecibirAsync(Sucursal, lote));
                elLoteEspero = !elLote.Wait(TimeSpan.FromMilliseconds(300));
                elSegundo = cuadre.RecibirAsync(Sucursal, ContratoDelCuadre.Comprimir(resumen)).GetAwaiter().GetResult();
            },
        });
        var respuesta = await CuadrarAsync(resumen, cuadre);

        Assert.True(elLoteEspero, "El lote se aplicó a medio cuadre.");
        // El cuadre comparó la réplica como estaba antes del lote: cuadra, en el cambio del resumen.
        Assert.Equal((ResultadoDelCuadre.Cuadra, resumen.Hasta), (respuesta.Resultado, respuesta.Hasta));
        // El lote entró después, completo.
        var recibido = Assert.IsType<RespuestaDelLote>((await elLote!).Respuesta);
        Assert.Equal(ResultadoDelLote.Aceptado, recibido.Resultado);
        Assert.True(await _central.HastaAsync(Sucursal) > resumen.Hasta);
        // Y el segundo cuadre no hizo cola: 429, que mande el siguiente al terminar.
        Assert.StartsWith("Ya hay un cuadre", Error(elSegundo!, 429).Motivo, StringComparison.Ordinal);
        Assert.NotNull(elSegundo!.ReintentarEn);
        await using (var db = _tienda.Contexto())
            await LotesDeLaTienda.AlConfirmarAsync(db, lote.Epoca, recibido.Hasta);

        // Al revés: un cuadre que llega a medio lote espera a que termine. Si leyera a la par vería la réplica de antes y diría
        // «cuadra»; como espera, la ve ya con el lote: en otro instante.
        var deAntes = await ResumenAsync();
        LoteDeSubida otroLote;
        await using (var db = _tienda.Contexto())
        {
            await db.Database.ExecuteSqlRawAsync("UPDATE \"Marcas\" SET \"Nombre\" = 'Una más'");
            otroLote = (await LotesDeLaTienda.ArmarAsync(db))!;
        }
        Task<RecepcionDelCuadre>? elCuadre = null;
        var elCuadreEspero = false;
        CuadreDelCentral conEseReceptor = null!;
        var receptor = _central.ReceptorCon(new OpcionesDelReceptor
        {
            AlAplicarFila = _ =>
            {
                if (elCuadre is not null)
                    return;
                elCuadre = Task.Run(() => conEseReceptor.RecibirAsync(Sucursal, ContratoDelCuadre.Comprimir(deAntes)));
                elCuadreEspero = !elCuadre.Wait(TimeSpan.FromMilliseconds(300));
            },
        });
        conEseReceptor = new CuadreDelCentral(_central.Carpeta, _central.Replicas, receptor, _central.Reloj, NullLogger<CuadreDelCentral>.Instance);
        var aplicado = Assert.IsType<RespuestaDelLote>((await receptor.RecibirAsync(Sucursal, ContratoDeSubida.Comprimir(otroLote))).Respuesta);

        Assert.Equal(ResultadoDelLote.Aceptado, aplicado.Resultado);
        Assert.True(elCuadreEspero, "El cuadre leyó la réplica a medio lote.");
        var tarde = Respuesta(await elCuadre!);
        Assert.Equal((ResultadoDelCuadre.OtroInstante, aplicado.Hasta), (tarde.Resultado, tarde.Hasta));
        Assert.True(aplicado.Hasta > deAntes.Hasta);
    }

    [Fact]
    public async Task El_candado_prestado_detiene_los_lotes_hasta_que_se_suelta_y_se_suelta_una_sola_vez()
    {
        LoteDeSubida lote;
        await using (var db = _tienda.Contexto())
        {
            await db.Database.ExecuteSqlRawAsync("UPDATE \"Marcas\" SET \"Nombre\" = 'Otra marca'");
            lote = (await LotesDeLaTienda.ArmarAsync(db))!;
        }

        var prestado = await _central.Receptor.TomarElCandadoAsync(Sucursal);
        var elLote = Task.Run(() => _central.RecibirAsync(Sucursal, lote));
        Assert.False(elLote.Wait(TimeSpan.FromMilliseconds(300)), "El lote se aplicó con el candado prestado.");
        // El de otra sucursal es otro candado: no espera.
        using (await _central.Receptor.TomarElCandadoAsync(Guid.NewGuid()))
        {
        }

        prestado.Dispose();
        Assert.Equal(ResultadoDelLote.Aceptado, Assert.IsType<RespuestaDelLote>((await elLote).Respuesta).Resultado);

        // Soltarlo dos veces no lo suelta de más: quien lo toma después lo tiene para él solo.
        prestado.Dispose();
        using var otro = await _central.Receptor.TomarElCandadoAsync(Sucursal);
        using var cancelar = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _central.Receptor.TomarElCandadoAsync(Sucursal, cancelar.Token));
    }

    [Fact]
    public async Task El_pase_del_cuadre_es_uno_por_sucursal_no_detiene_los_lotes_y_se_devuelve_una_sola_vez()
    {
        var pase = _cuadre.TomarElPase(Sucursal);
        Assert.NotNull(pase);
        Assert.Equal(Sucursal, pase.Sucursal);

        // Con el pase tomado no hay otro para esa sucursal; para otra, sí.
        Assert.Null(_cuadre.TomarElPase(Sucursal));
        using (var deOtra = _cuadre.TomarElPase(Guid.NewGuid()))
            Assert.NotNull(deOtra);
        // Quien llega sin pase no hace cola y su cuerpo ni se abre: uno que no es gzip recibe el mismo 429, no un 400.
        var sinPase = await _cuadre.RecibirAsync(Sucursal, Encoding.UTF8.GetBytes("no es gzip"));
        Assert.StartsWith("Ya hay un cuadre", Error(sinPase, 429).Motivo, StringComparison.Ordinal);
        Assert.Equal(TimeSpan.FromSeconds(5), sinPase.ReintentarEn);
        Assert.Empty(await GuardadosAsync());

        // El pase no es el candado de los lotes: con él tomado, un lote entra sin esperar ni rechazarse.
        await CambiarYSubirAsync("UPDATE \"Marcas\" SET \"Nombre\" = 'Otra marca'");

        // Con su pase se cuadra, y el pase lo devuelve quien lo tomó, no el cuadre.
        var respuesta = Respuesta(await _cuadre.RecibirAsync(pase, ContratoDelCuadre.Comprimir(await ResumenAsync())));
        Assert.Equal(ResultadoDelCuadre.Cuadra, respuesta.Resultado);
        Assert.Null(_cuadre.TomarElPase(Sucursal));
        pase.Dispose();

        // Devolverlo dos veces no deja dos pases.
        pase.Dispose();
        using var otro = _cuadre.TomarElPase(Sucursal);
        Assert.NotNull(otro);
        Assert.Null(_cuadre.TomarElPase(Sucursal));
    }

    [Fact]
    public async Task Con_otra_estructura_o_un_cuadre_mas_nuevo_no_se_compara()
    {
        // La réplica no coincide, y aun así nada de esto es una diferencia: no se comparó.
        await AlterarLaReplicaAsync("UPDATE \"Sinonimos\" SET \"Equivale\" = 'alterada'");
        var resumen = await ResumenAsync("Sinonimos");
        string anterior;
        await using (var db = _tienda.Contexto())
            anterior = db.Database.GetMigrations().Reverse().Skip(1).First();
        Assert.NotEqual(resumen.Estructura, anterior);

        // Una estructura que el central conoce y no es la de su réplica (la tienda todavía no se actualiza): sin comparar.
        var deAntes = await CuadrarAsync(resumen with { Estructura = anterior });
        Assert.Equal((ResultadoDelCuadre.SinComparar, resumen.Epoca, resumen.Hasta), (deAntes.Resultado, deAntes.Epoca, deAntes.Hasta));
        Assert.Empty(deAntes.Distintas);
        Assert.Empty(deAntes.Detalle);

        // Una que el central no conoce (la tienda se actualizó antes que él): espera, como la cuarentena de los lotes.
        var delFuturo = await CuadrarAsync(resumen with { Estructura = "29990101000000_DelFuturo" });
        Assert.Equal(ResultadoDelCuadre.Espera, delFuturo.Resultado);
        Assert.Empty(delFuturo.Distintas);

        // Un cuadre más nuevo, con lo demás en una forma que este central no lee: espera también. De él solo se lee la cabecera.
        var masNuevo = Respuesta(await _cuadre.RecibirAsync(Sucursal, Gzip(
            $$"""{"cuadre":{{ContratoDelCuadre.Cuadre + 1}},"sucursal":"{{Sucursal}}","epoca":"{{resumen.Epoca}}","hasta":{{resumen.Hasta}},"tablas":"de otra forma"}""")));
        Assert.Equal((ResultadoDelCuadre.Espera, resumen.Epoca, resumen.Hasta), (masNuevo.Resultado, masNuevo.Epoca, masNuevo.Hasta));

        var guardados = await GuardadosAsync();
        Assert.Equal(["sinComparar", "espera", "espera"], guardados.Select(g => g.Resultado));
        Assert.All(guardados, g => Assert.Equal("[]", g.Distintas));
        Assert.Equal([anterior, "29990101000000_DelFuturo", null], guardados.Select(g => g.Estructura));
        Assert.Equal([Programa, Programa, null], guardados.Select(g => g.Programa));
        Assert.Empty(await AvisosAsync());
        Assert.Null((await EstadoAsync()).ComparadoUtc);

        // Con la misma estructura sí se compara, y ahí sale.
        Assert.Equal(ResultadoDelCuadre.Distinto, (await CuadrarAsync(resumen)).Resultado);
    }

    [Fact]
    public async Task Una_tabla_con_otras_columnas_queda_sin_comparar_y_las_demas_se_comparan()
    {
        // En la réplica, Sinonimos no coincide. Pero la tienda la resume con otras columnas (otra versión del programa con la misma
        // estructura): no hay con qué compararla. Tampoco una tabla que el central no conoce, ni una que la tienda no manda.
        await AlterarLaReplicaAsync("UPDATE \"Sinonimos\" SET \"Equivale\" = 'alterada'");
        var resumen = await ResumenAsync("Sinonimos");
        var desconocida = new TablaDelResumen("TablaQueElCentralNoConoce", ["Id"], 7, SumaDelCuadre.Cero);
        var conOtras = resumen with
        {
            Tablas =
            [
                .. resumen.Tablas.Where(t => t.Tabla != "Marcas")
                    .Select(t => t.Tabla == "Sinonimos" ? t with { Columnas = [.. t.Columnas.Where(c => c != "Palabra")] } : t),
                desconocida,
            ],
        };

        var respuesta = await CuadrarAsync(conOtras);

        // Todo lo comparado coincide, y dice qué no se comparó. De una tabla que no se compara tampoco hay detalle.
        Assert.Equal(ResultadoDelCuadre.Cuadra, respuesta.Resultado);
        Assert.Equal(["Marcas", "Sinonimos", "TablaQueElCentralNoConoce"], respuesta.SinComparar);
        Assert.Empty(respuesta.Distintas);
        Assert.Empty(respuesta.Detalle);
        // En central.db quedan solo los nombres que el central conoce. Del que escribió la tienda, cuántos: uno.
        var guardado = Assert.Single(await GuardadosAsync());
        Assert.Equal(("""["Marcas","Sinonimos"]""", 1), (guardado.SinComparar, guardado.Desconocidas));

        // Las demás sí se compararon: cuando una de ellas no coincide, sale. Y sigue diciendo qué no se comparó.
        await AlterarLaReplicaAsync("UPDATE \"Departamentos\" SET \"Nombre\" = \"Nombre\" || ' (alterado)'");
        var conUnaDistinta = await CuadrarAsync(conOtras);
        Assert.Equal((ResultadoDelCuadre.Distinto, "Departamentos"), (conUnaDistinta.Resultado, Assert.Single(conUnaDistinta.Distintas)));
        Assert.Equal(["Marcas", "Sinonimos", "TablaQueElCentralNoConoce"], conUnaDistinta.SinComparar);

        // Si no queda ninguna tabla que comparar, eso contesta: no «cuadra».
        var ninguna = await CuadrarAsync(resumen with { Tablas = [desconocida], Tramos = null });
        Assert.Equal(ResultadoDelCuadre.SinComparar, ninguna.Resultado);
        Assert.Contains("Sinonimos", ninguna.SinComparar);
        Assert.Contains("TablaQueElCentralNoConoce", ninguna.SinComparar);
        Assert.Equal("sinComparar", (await EstadoAsync()).Ultimo);

        // Nada de lo guardado, ni el registro, repite el nombre que eligió la tienda.
        var guardados = await GuardadosAsync();
        Assert.Equal([1, 1, 1], guardados.Select(g => g.Desconocidas));
        Assert.DoesNotContain(guardados, g => (g.Distintas + g.SinComparar + g.SiguenDistintas).Contains("NoConoce", StringComparison.Ordinal));
        Assert.DoesNotContain(_central.Registro.Textos, t => t.Contains("NoConoce", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Tres_rondas_sin_mejorar_dejan_el_aviso_y_un_cuadre_que_coincide_lo_quita()
    {
        // Una fila de la réplica cambiada por fuera, que la tienda no vuelve a subir: no se corrige sola.
        await AlterarLaReplicaAsync("UPDATE \"Sinonimos\" SET \"Equivale\" = 'alterada' WHERE \"Palabra\" = 'palabra-10'");
        var instante = 0;
        // Una ronda como la ve el central: la tienda sube algo (otro instante), manda su resumen y luego los tramos de lo distinto.
        async Task<RespuestaDelCuadre> RondaAsync()
        {
            if (instante++ > 0)
                await CambiarYSubirAsync($"UPDATE \"Marcas\" SET \"Nombre\" = 'Marca {instante}'");
            var primera = await CuadrarAsync(await ResumenAsync());
            Assert.Equal((ResultadoDelCuadre.Distinto, "Sinonimos"), (primera.Resultado, Assert.Single(primera.Distintas)));
            return await CuadrarAsync(await ResumenAsync([.. primera.Distintas]));
        }
        async Task<List<AvisoDelCentral>> DeLaDiferenciaAsync() => (await AvisosAsync()).Where(a => a.Motivo == MotivosDeAviso.CuadreDiferencia).ToList();

        // Donde se encontró, y dos rondas en que sigue igual: todavía se espera a que se corrija sola.
        for (var i = 0; i < 3; i++)
        {
            await RondaAsync();
            _central.Reloj.Avanzar(TimeSpan.FromMinutes(10));
        }
        Assert.Empty(await DeLaDiferenciaAsync());
        Assert.False((await EstadoAsync()).Falla);

        // La tercera ronda sin mejorar: aviso para el dueño, con la tabla por su nombre y el remedio.
        await RondaAsync();
        var aviso = Assert.Single(await DeLaDiferenciaAsync());
        Assert.Equal((Sucursal, 1, (DateTime?)null), (aviso.SucursalId, aviso.Veces, aviso.ResueltoUtc));
        Assert.Contains("«Matriz»", aviso.Texto, StringComparison.Ordinal);
        Assert.Contains("no se corrigió sola en: Sinonimos.", aviso.Texto, StringComparison.Ordinal);
        Assert.Contains("central-codigo --reenlazar", aviso.Texto, StringComparison.Ordinal);
        Assert.DoesNotContain("alterada", aviso.Texto, StringComparison.Ordinal);
        var estado = await EstadoAsync();
        Assert.Equal((true, false, true, "distinto"), (estado.ConDiferencia, estado.SinCuadrar, estado.Falla, estado.Ultimo));
        // Ese aviso es el de la diferencia, no el de una réplica que no se deja leer.
        Assert.Equal(((DateTime?)null, false), (estado.ReplicaSinLeerDesdeUtc, estado.ReplicaSinLeerDeMas));

        // Mientras siga es el mismo aviso, no uno por cuadre.
        _central.Reloj.Avanzar(TimeSpan.FromMinutes(10));
        await RondaAsync();
        aviso = Assert.Single(await DeLaDiferenciaAsync());
        Assert.True(aviso.Veces > 1);
        Assert.Equal(_central.Reloj.AhoraUtc, aviso.UltimaUtc);

        // La tienda vuelve a subir esa fila (lo que hará al reparar): el cuadre coincide y el aviso se quita solo.
        await CambiarYSubirAsync("UPDATE \"Sinonimos\" SET \"Equivale\" = 'boli' WHERE \"Palabra\" = 'palabra-10'");
        Assert.Equal(ResultadoDelCuadre.Cuadra, (await CuadrarAsync(await ResumenAsync())).Resultado);
        Assert.NotNull(Assert.Single(await DeLaDiferenciaAsync()).ResueltoUtc);
        estado = await EstadoAsync();
        Assert.Equal((false, false, "cuadra"), (estado.ConDiferencia, estado.Falla, estado.Ultimo));

        // Si vuelve a pasar, la cuenta empieza de cero: no avisa en la primera.
        await AlterarLaReplicaAsync("UPDATE \"Sinonimos\" SET \"Equivale\" = 'otra vez' WHERE \"Palabra\" = 'palabra-12'");
        await RondaAsync();
        await RondaAsync();
        Assert.NotNull(Assert.Single(await DeLaDiferenciaAsync()).ResueltoUtc);
        Assert.False((await EstadoAsync()).ConDiferencia);
    }

    private static CuadreDeSucursal Guardado(long hasta, params (string Tabla, int? Tramos)[] distintas) => new()
    {
        Hasta = hasta,
        Resultado = CuadreDelCentral.Nombre(distintas.Length == 0 ? ResultadoDelCuadre.Cuadra : ResultadoDelCuadre.Distinto),
        Distintas = JsonSerializer.Serialize(distintas.Select(d => new TablaDistinta(d.Tabla, d.Tramos)), ContratoDelCuadre.Json),
    };

    /// <summary>El mismo cuadre, pero con esas tablas sin comparar.</summary>
    private static CuadreDeSucursal Sin(CuadreDeSucursal cuadre, params string[] sinComparar)
    {
        cuadre.SinComparar = JsonSerializer.Serialize(sinComparar, ContratoDelCuadre.Json);
        return cuadre;
    }

    /// <summary>Los cuadres de una tabla en instantes seguidos, del más viejo al más nuevo, como los quiere la cuenta: al revés.</summary>
    private static IReadOnlyList<string> SinCorregirse(params CuadreDeSucursal[] delMasViejoAlMasNuevo) =>
        CuadreDelCentral.SinCorregirse([.. delMasViejoAlMasNuevo.Reverse()]);

    [Fact]
    public void Una_ronda_es_un_instante_con_tramos_y_tres_sin_mejorar_son_una_diferencia()
    {
        // Donde se encontró y tres rondas con los mismos tramos distintos: diferencia. Con dos todavía no.
        Assert.Equal(["Ventas"], SinCorregirse(Guardado(1, ("Ventas", 2)), Guardado(2, ("Ventas", 2)), Guardado(3, ("Ventas", 2)), Guardado(4, ("Ventas", 2))));
        Assert.Empty(SinCorregirse(Guardado(2, ("Ventas", 2)), Guardado(3, ("Ventas", 2)), Guardado(4, ("Ventas", 2))));
        // Con más tramos que antes tampoco mejoró.
        Assert.Equal(["Ventas"], SinCorregirse(Guardado(1, ("Ventas", 2)), Guardado(2, ("Ventas", 2)), Guardado(3, ("Ventas", 5)), Guardado(4, ("Ventas", 5))));

        // Una ronda que mejora no cuenta: las tres tienen que ser seguidas, y las últimas.
        Assert.Empty(SinCorregirse(Guardado(1, ("Ventas", 9)), Guardado(2, ("Ventas", 9)), Guardado(3, ("Ventas", 9)), Guardado(4, ("Ventas", 8))));
        Assert.Empty(SinCorregirse(Guardado(1, ("Ventas", 9)), Guardado(2, ("Ventas", 8)), Guardado(3, ("Ventas", 8)), Guardado(4, ("Ventas", 8))));
        Assert.Equal(["Ventas"], SinCorregirse(Guardado(1, ("Ventas", 9)), Guardado(2, ("Ventas", 8)), Guardado(3, ("Ventas", 8)), Guardado(4, ("Ventas", 8)),
            Guardado(5, ("Ventas", 8))));

        // El resumen y la petición con tramos de un mismo instante son una sola ronda.
        Assert.Empty(SinCorregirse(Guardado(1, ("Ventas", null)), Guardado(1, ("Ventas", 2)), Guardado(2, ("Ventas", null)), Guardado(2, ("Ventas", 2)),
            Guardado(3, ("Ventas", null)), Guardado(3, ("Ventas", 2))));
        // Un instante en que no llegaron sus tramos (la tienda vendió y subió entre el resumen y los tramos) ni cuenta ni corta.
        Assert.Empty(SinCorregirse(Guardado(1, ("Ventas", null)), Guardado(2, ("Ventas", 2)), Guardado(3, ("Ventas", null)), Guardado(4, ("Ventas", 2)),
            Guardado(5, ("Ventas", null)), Guardado(6, ("Ventas", 2)), Guardado(7, ("Ventas", null))));
        Assert.Equal(["Ventas"], SinCorregirse(Guardado(1, ("Ventas", null)), Guardado(2, ("Ventas", 2)), Guardado(3, ("Ventas", null)), Guardado(4, ("Ventas", 2)),
            Guardado(5, ("Ventas", null)), Guardado(6, ("Ventas", 2)), Guardado(7, ("Ventas", null)), Guardado(8, ("Ventas", 2))));
        // Sin tramos nunca (una tabla que espera su turno entre las 16): no se sabe si mejora, y no se avisa por contar resúmenes.
        Assert.Empty(SinCorregirse([.. Enumerable.Range(1, 12).Select(i => Guardado(i, ("Ventas", null)))]));

        // Un instante en que coincidió corta la cuenta: lo de antes ya se corrigió.
        Assert.Empty(SinCorregirse(Guardado(1, ("Ventas", 2)), Guardado(2, ("Ventas", 2)), Guardado(3), Guardado(4, ("Ventas", 2)), Guardado(5, ("Ventas", 2)),
            Guardado(6, ("Ventas", 2))));
        Assert.Empty(SinCorregirse(Guardado(1, ("Ventas", 2)), Guardado(2, ("Ventas", 2)), Guardado(3, ("Cobros", 1)), Guardado(4, ("Ventas", 2)),
            Guardado(5, ("Ventas", 2)), Guardado(6, ("Ventas", 2))));

        // Un instante en que la tabla no se comparó ni cuenta ni corta, coincida o no lo demás en ese instante.
        Assert.Equal(["Ventas"], SinCorregirse(Guardado(1, ("Ventas", 2)), Guardado(2, ("Ventas", 2)), Sin(Guardado(3), "Ventas"), Guardado(4, ("Ventas", 2)),
            Guardado(5, ("Ventas", 2))));
        Assert.Equal(["Ventas"], SinCorregirse(Guardado(1, ("Ventas", 2)), Guardado(2, ("Ventas", 2)), Sin(Guardado(3, ("Cobros", 1)), "Ventas"),
            Guardado(4, ("Ventas", 2)), Guardado(5, ("Ventas", 2))));
        Assert.Empty(SinCorregirse(Guardado(2, ("Ventas", 2)), Sin(Guardado(3), "Ventas"), Sin(Guardado(4), "Ventas"), Guardado(5, ("Ventas", 2)),
            Guardado(6, ("Ventas", 2))));
        // Pero si en ese instante otro cuadre sí la comparó y coincidía, corta.
        Assert.Empty(SinCorregirse(Guardado(1, ("Ventas", 2)), Guardado(2, ("Ventas", 2)), Sin(Guardado(3), "Ventas"), Guardado(3), Guardado(4, ("Ventas", 2)),
            Guardado(5, ("Ventas", 2)), Guardado(6, ("Ventas", 2))));

        // Cada tabla lleva su cuenta; salen por nombre.
        Assert.Equal(["Cobros", "Ventas"], SinCorregirse(Guardado(1, ("Ventas", 2), ("Cobros", 1), ("Marcas", 4)), Guardado(2, ("Ventas", 2), ("Cobros", 1), ("Marcas", 3)),
            Guardado(3, ("Ventas", 2), ("Cobros", 1), ("Marcas", 2)), Guardado(4, ("Ventas", 2), ("Cobros", 1), ("Marcas", 1))));
        // Lo que ya coincide en el más nuevo no es una diferencia, por mucho que haya durado.
        Assert.Empty(SinCorregirse(Guardado(1, ("Ventas", 2)), Guardado(2, ("Ventas", 2)), Guardado(3, ("Ventas", 2)), Guardado(4, ("Ventas", 2)), Guardado(5)));
        Assert.Empty(SinCorregirse());
    }

    [Fact]
    public async Task Las_filas_quitadas_de_una_tabla_que_coincide_se_borran()
    {
        // El central quitó filas por un choque en tres tablas de esta época; hay una de otra época (otra réplica), y otra sucursal
        // tiene la suya, con la misma época.
        var otra = await _central.SucursalAsync();
        var epoca = (await ResumenAsync()).Epoca;
        await using (var db = _central.Base())
        {
            FilaQuitadaPorChoque Quitada(Guid sucursal, string tabla, Guid? deOtraEpoca = null) => new()
            {
                SucursalId = sucursal, Epoca = deOtraEpoca ?? epoca, Tabla = tabla, Llave = "[\"UNA-LLAVE\"]", FechaUtc = _central.Reloj.AhoraUtc,
            };
            db.FilasQuitadas.AddRange(Quitada(Sucursal, "Sinonimos"), Quitada(Sucursal, "Marcas"), Quitada(Sucursal, "Marcas"), Quitada(Sucursal, "Departamentos"),
                Quitada(Sucursal, "Marcas", Guid.NewGuid()), Quitada(otra, "Marcas"));
            await db.SaveChangesAsync();
        }
        async Task<List<(Guid, string)>> QuitadasAsync()
        {
            await using var db = _central.Base();
            return (await db.FilasQuitadas.AsNoTracking().OrderBy(f => f.Id).ToListAsync()).Select(f => (f.SucursalId, f.Tabla)).ToList();
        }

        // En otro instante no se comparó nada: no se borra nada.
        await CuadrarAsync((await ResumenAsync()) with { Hasta = 0 });
        Assert.Equal(6, (await QuitadasAsync()).Count);

        // Sinonimos no coincide: su renglón sigue ahí, que es la causa. Los de las tablas que sí coinciden ya no dicen nada; el de
        // otra época no es de esta réplica, y no se toca.
        await AlterarLaReplicaAsync("UPDATE \"Sinonimos\" SET \"Equivale\" = 'alterada' WHERE \"Palabra\" = 'palabra-10'");
        Assert.Equal(ResultadoDelCuadre.Distinto, (await CuadrarAsync(await ResumenAsync())).Resultado);
        Assert.Equal([(Sucursal, "Sinonimos"), (Sucursal, "Marcas"), (otra, "Marcas")], await QuitadasAsync());

        // Cuando coincide, el suyo también se borra. Lo de la otra época y lo de la otra sucursal siguen.
        await CambiarYSubirAsync("UPDATE \"Sinonimos\" SET \"Equivale\" = 'boli' WHERE \"Palabra\" = 'palabra-10'");
        Assert.Equal(ResultadoDelCuadre.Cuadra, (await CuadrarAsync(await ResumenAsync())).Resultado);
        Assert.Equal([(Sucursal, "Marcas"), (otra, "Marcas")], await QuitadasAsync());
    }

    [Fact]
    public async Task Cada_cuadre_se_guarda_noventa_dias_y_lo_vencido_de_cualquier_sucursal_lo_quita_el_siguiente_cuadre()
    {
        async Task<List<DateTime>> DeAsync(Guid sucursal) =>
            (await GuardadosAsync()).Where(g => g.SucursalId == sucursal).Select(g => g.FechaUtc).ToList();
        var inicio = _central.Reloj.AhoraUtc;
        await CuadrarAsync(await ResumenAsync());
        _central.Reloj.Avanzar(TimeSpan.FromDays(60));
        await CuadrarAsync(await ResumenAsync());
        Assert.Equal(2, (await DeAsync(Sucursal)).Count);

        // Otras sucursales dejaron cuadres: una, dos ya vencidos y uno que no; otra dejó de mandar y solo tiene vencidos; y otra
        // sigue mandando pero desde hace 200 días ninguno se compara.
        var (otra, callada, sinComparar) = (await _central.SucursalAsync(), await _central.SucursalAsync(), await _central.SucursalAsync());
        var hoy = _central.Reloj.AhoraUtc;
        await using (var db = _central.Base())
        {
            CuadreDeSucursal De(Guid sucursal, int haceDias, string resultado = "cuadra") =>
                new() { SucursalId = sucursal, Epoca = Guid.NewGuid(), Hasta = 1, FechaUtc = hoy.AddDays(-haceDias), Resultado = resultado };
            db.Cuadres.AddRange(De(otra, 120), De(otra, 91), De(otra, 10), De(callada, 200), De(callada, 150), De(callada, 140, "sinComparar"),
                De(sinComparar, 210), De(sinComparar, 200, "distinto"), De(sinComparar, 150, "otroInstante"), De(sinComparar, 100, "otroInstante"),
                De(sinComparar, 5, "otroInstante"));
            await db.SaveChangesAsync();
        }
        Assert.True((await EstadoAsync(sinComparar)).SinCuadrar);

        // A los 90 días y un poco del primero: el siguiente cuadre lo quita, y deja el de hace 30.
        _central.Reloj.Avanzar(TimeSpan.FromDays(CuadreDelCentral.DiasQueSeGuardan - 60).Add(TimeSpan.FromMinutes(1)));
        await CuadrarAsync(await ResumenAsync());

        Assert.Equal([inicio.AddDays(60), _central.Reloj.AhoraUtc], await DeAsync(Sucursal));
        // Ese mismo cuadre quitó lo vencido de las otras, que no mandaron nada. De una queda el que no vence…
        Assert.Equal([hoy.AddDays(-10)], await DeAsync(otra));
        // …y de la que dejó de mandar queda su último cuadre, aunque sea viejo y no se haya comparado: es el que dice qué tablas
        // seguían distintas. Y su último comparado.
        Assert.Equal([hoy.AddDays(-150), hoy.AddDays(-140)], await DeAsync(callada));
        // De la que sigue mandando sin compararse queda también su último comparado, aunque sea viejo: desde él se cuenta «sin
        // cuadrar». Si se borrara, dejaría de fallar sin que nada se hubiera arreglado.
        Assert.Equal([hoy.AddDays(-200), hoy.AddDays(-5)], await DeAsync(sinComparar));
        var estado = await EstadoAsync(sinComparar);
        Assert.Equal((true, true, (DateTime?)hoy.AddDays(-200)), (estado.SinCuadrar, estado.Falla, estado.ComparadoUtc));
    }

    [Fact]
    public async Task El_estado_dice_quien_ya_cuadraba_y_lleva_mas_de_36_horas_sin_cuadrar()
    {
        // Una sucursal que nunca manda un resumen (una tienda con un programa de antes del cuadre) no falla por eso, suba o no.
        var vieja = await _central.SucursalAsync();
        var estado = await EstadoAsync();
        Assert.Equal(((DateTime?)null, (string?)null, (DateTime?)null, false), (estado.UltimoUtc, estado.Ultimo, estado.ComparadoUtc, estado.Falla));
        Assert.Equal("Matriz", estado.Nombre);

        // Ya cuadra.
        await CuadrarAsync(await ResumenAsync());
        var cuando = _central.Reloj.AhoraUtc;
        estado = await EstadoAsync();
        Assert.Equal((cuando, "cuadra", cuando, false), (estado.UltimoUtc!.Value, estado.Ultimo, estado.ComparadoUtc!.Value, estado.Falla));
        Assert.Equal(DateTimeKind.Utc, estado.UltimoUtc.Value.Kind);

        // Diez minutos después sube un lote y la tienda cierra. Pasan 37 horas sin nada más: no falla. Lo que dejó a medias no
        // dice que siga sin cuadrar; si no sube, eso lo dice el latido de la subida, y no hay dos alarmas por lo mismo.
        _central.Reloj.Avanzar(TimeSpan.FromMinutes(10));
        await CambiarYSubirAsync("UPDATE \"Marcas\" SET \"Nombre\" = 'Una marca'");
        _central.Reloj.Avanzar(CuadreDelCentral.SinCuadreMaximo + TimeSpan.FromHours(1));
        Assert.False((await EstadoAsync()).SinCuadrar);
        await CuadrarAsync(await ResumenAsync());
        cuando = _central.Reloj.AhoraUtc;

        // Un lote a las 36 horas justas de su último cuadre comparado todavía no; uno pasado ese plazo, sí: sigue subiendo y no
        // cuadra.
        _central.Reloj.Avanzar(CuadreDelCentral.SinCuadreMaximo);
        await CambiarYSubirAsync("UPDATE \"Marcas\" SET \"Nombre\" = 'Otra marca'");
        Assert.False((await EstadoAsync()).SinCuadrar);
        _central.Reloj.Avanzar(TimeSpan.FromMinutes(1));
        await CambiarYSubirAsync("UPDATE \"Marcas\" SET \"Nombre\" = 'Otra más'");
        estado = await EstadoAsync();
        Assert.Equal((true, false, true), (estado.SinCuadrar, estado.ConDiferencia, estado.Falla));
        // Un resumen que no se comparó no lo arregla.
        Assert.Equal(ResultadoDelCuadre.OtroInstante, (await CuadrarAsync((await ResumenAsync()) with { Hasta = 0 })).Resultado);
        estado = await EstadoAsync();
        Assert.Equal((true, "otroInstante", cuando), (estado.SinCuadrar, estado.Ultimo, estado.ComparadoUtc!.Value));

        // Uno comparado, sí.
        await CuadrarAsync(await ResumenAsync());
        Assert.False((await EstadoAsync()).Falla);

        // También cuenta que pasado el plazo llegue un resumen que no se compara, aunque no suba nada: la tienda sigue ahí.
        _central.Reloj.Avanzar(CuadreDelCentral.SinCuadreMaximo + TimeSpan.FromMinutes(1));
        Assert.False((await EstadoAsync()).SinCuadrar);
        Assert.Equal(ResultadoDelCuadre.OtroInstante, (await CuadrarAsync((await ResumenAsync()) with { Hasta = 0 })).Resultado);
        Assert.True((await EstadoAsync()).SinCuadrar);
        await CuadrarAsync(await ResumenAsync());
        Assert.False((await EstadoAsync()).Falla);
        // Y la que nunca mandó sigue sin fallar.
        Assert.False((await EstadoAsync(vieja)).Falla);
        Assert.Equal(2, (await _cuadre.EstadoAsync()).Count);
    }

    [Fact]
    public async Task Una_replica_que_el_cuadre_no_puede_leer_deja_su_aviso_uno_solo_hasta_que_la_lee()
    {
        var resumen = await ResumenAsync();
        // El archivo de la réplica dice que es de otra sucursal.
        await AlterarLaReplicaAsync($"UPDATE \"{ReplicasDelCentral.TablaRecibido}\" SET \"Sucursal\" = '{Guid.NewGuid()}'");

        var recepcion = await MandarAsync(resumen);
        var desde = _central.Reloj.AhoraUtc;

        Assert.DoesNotContain("otra sucursal", Error(recepcion, 503).Motivo, StringComparison.Ordinal);
        Assert.NotNull(recepcion.ReintentarEn);
        // Es un aviso del cuadre, no el de la réplica que no recibe lotes: esos siguen entrando.
        var aviso = Assert.Single(await AvisosAsync());
        Assert.Equal((Sucursal, MotivosDeAviso.ReplicaSinCuadrar, 1, (DateTime?)null), (aviso.SucursalId, aviso.Motivo, aviso.Veces, aviso.ResueltoUtc));
        Assert.Contains("«Matriz»", aviso.Texto, StringComparison.Ordinal);
        Assert.Contains("no se puede cuadrar", aviso.Texto, StringComparison.Ordinal);
        Assert.DoesNotContain("no recibe lotes", aviso.Texto, StringComparison.Ordinal);

        // Un lote entra y no quita el aviso; el siguiente cuadre no pone otro: es el mismo.
        await CambiarYSubirAsync("UPDATE \"Marcas\" SET \"Nombre\" = 'Otra marca'");
        Assert.Null(Assert.Single(await AvisosAsync()).ResueltoUtc);
        Error(await MandarAsync(await ResumenAsync()), 503);
        aviso = Assert.Single(await AvisosAsync());
        Assert.Equal((2, (DateTime?)null), (aviso.Veces, aviso.ResueltoUtc));
        // No quedó como un cuadre, y todavía no falla: el estado dice desde cuándo no se deja leer.
        Assert.Empty(await GuardadosAsync());
        var estado = await EstadoAsync();
        Assert.Equal(((DateTime?)desde, false, false), (estado.ReplicaSinLeerDesdeUtc, estado.ReplicaSinLeerDeMas, estado.Falla));
        Assert.Equal(DateTimeKind.Utc, estado.ReplicaSinLeerDesdeUtc!.Value.Kind);
        // Es de esta sucursal y de nadie más.
        var otra = await _central.SucursalAsync();
        Assert.Null((await EstadoAsync(otra)).ReplicaSinLeerDesdeUtc);

        // Cuando vuelve a intentar a las 36 horas justas, todavía no. Pasadas, con la tienda cerrada el tiempo solo no la hace
        // fallar; cuando lo intenta otra vez, sí: sigue sin dejarse leer, y como no queda ningún cuadre nadie más lo vería.
        _central.Reloj.Avanzar(CuadreDelCentral.SinCuadreMaximo);
        Assert.False((await EstadoAsync()).Falla);
        Error(await MandarAsync(await ResumenAsync()), 503);
        Assert.False((await EstadoAsync()).Falla);
        _central.Reloj.Avanzar(TimeSpan.FromMinutes(1));
        Assert.False((await EstadoAsync()).Falla);
        Error(await MandarAsync(await ResumenAsync()), 503);
        estado = await EstadoAsync();
        Assert.Equal(((DateTime?)desde, true, true), (estado.ReplicaSinLeerDesdeUtc, estado.ReplicaSinLeerDeMas, estado.Falla));
        Assert.Equal((false, false, (DateTime?)null), (estado.SinCuadrar, estado.ConDiferencia, estado.NuncaComparadoDesdeUtc));
        Assert.Equal(4, Assert.Single(await AvisosAsync()).Veces);
        Assert.False((await EstadoAsync(otra)).Falla);

        // Alguien la arregla: el cuadre que la lee entera quita el aviso, y deja de fallar.
        await AlterarLaReplicaAsync($"UPDATE \"{ReplicasDelCentral.TablaRecibido}\" SET \"Sucursal\" = '{Sucursal}'");
        Assert.Equal(ResultadoDelCuadre.Cuadra, (await CuadrarAsync(await ResumenAsync())).Resultado);
        Assert.NotNull(Assert.Single(await AvisosAsync()).ResueltoUtc);
        estado = await EstadoAsync();
        Assert.Equal(((DateTime?)null, false, false), (estado.ReplicaSinLeerDesdeUtc, estado.ReplicaSinLeerDeMas, estado.Falla));

        // Si ya ni dice de quién es ni en qué cambio va, lo mismo: 503 y su aviso, que ahora es otro.
        await AlterarLaReplicaAsync($"DELETE FROM \"{ReplicasDelCentral.TablaRecibido}\"");
        Error(await MandarAsync(resumen), 503);
        var avisos = await AvisosAsync();
        Assert.Equal([MotivosDeAviso.ReplicaSinCuadrar, MotivosDeAviso.ReplicaSinCuadrar], avisos.Select(a => a.Motivo));
        Assert.Equal((1, (DateTime?)null), (avisos[1].Veces, avisos[1].ResueltoUtc));
    }

    [Fact]
    public async Task Una_replica_que_no_se_deja_leer_contesta_503_y_tambien_deja_el_aviso()
    {
        var resumen = await ResumenAsync();
        // A la réplica le falta una tabla: el instante se lee bien, pero al resumirla SQLite falla.
        await AlterarLaReplicaAsync($"UPDATE \"{ReplicasDelCentral.TablaRecibido}\" SET \"Hasta\" = \"Hasta\"; "
            + "ALTER TABLE \"Sinonimos\" RENAME TO \"SinonimosDeAntes\";");

        var recepcion = await MandarAsync(resumen);

        Error(recepcion, 503);
        Assert.NotNull(recepcion.ReintentarEn);
        var aviso = Assert.Single(await AvisosAsync());
        Assert.Equal((Sucursal, MotivosDeAviso.ReplicaSinCuadrar, 1, (DateTime?)null), (aviso.SucursalId, aviso.Motivo, aviso.Veces, aviso.ResueltoUtc));
        Assert.Contains("no se deja leer", aviso.Texto, StringComparison.Ordinal);
        Assert.Empty(await GuardadosAsync());
        Assert.Contains(_central.Registro.Lineas, l => l.Nivel == LogLevel.Error && l.Texto.Contains("no se pudo leer", StringComparison.Ordinal));

        // Con la tabla otra vez en su lugar, el cuadre la lee entera y el aviso se quita solo.
        await AlterarLaReplicaAsync($"UPDATE \"{ReplicasDelCentral.TablaRecibido}\" SET \"Hasta\" = \"Hasta\"; "
            + "ALTER TABLE \"SinonimosDeAntes\" RENAME TO \"Sinonimos\";");
        Assert.Equal(ResultadoDelCuadre.Cuadra, (await CuadrarAsync(resumen)).Resultado);
        Assert.NotNull(Assert.Single(await AvisosAsync()).ResueltoUtc);
    }

    [Fact]
    public async Task Con_la_replica_danada_no_hay_cuadre_y_queda_el_aviso_que_ya_ponen_los_lotes()
    {
        var resumen = await ResumenAsync();
        LoteDeSubida lote;
        await using (var db = _tienda.Contexto())
        {
            await db.Database.ExecuteSqlRawAsync("UPDATE \"Marcas\" SET \"Nombre\" = 'Otra marca'");
            lote = (await LotesDeLaTienda.ArmarAsync(db))!;
        }
        // La réplica ya no es una base, y el central arranca otra vez: no la puede poner al día, así que tampoco recibe lotes.
        var ruta = _central.Replicas.RutaDe(Sucursal);
        foreach (var compania in new[] { "-wal", "-shm" })
            File.Delete(ruta + compania);
        await File.WriteAllBytesAsync(ruta, [.. "SQLite format 3\0"u8.ToArray(), .. Enumerable.Repeat((byte)0x5A, 8192)]);
        var replicas = new ReplicasDelCentral(_central.Carpeta, _central.Reloj, CentralDePrueba.CopiarPlantillaAsync);
        var receptor = new ReceptorDeLotes(_central.Carpeta, replicas, _central.Reloj, NullLogger<ReceptorDeLotes>.Instance);
        var cuadre = new CuadreDelCentral(_central.Carpeta, replicas, receptor, _central.Reloj, NullLogger<CuadreDelCentral>.Instance);

        var recepcion = await MandarAsync(resumen, cuadre);

        Error(recepcion, 503);
        Assert.NotNull(recepcion.ReintentarEn);
        var aviso = Assert.Single(await AvisosAsync());
        Assert.Equal((Sucursal, MotivosDeAviso.ReplicaDanada, 1, (DateTime?)null), (aviso.SucursalId, aviso.Motivo, aviso.Veces, aviso.ResueltoUtc));
        Assert.Contains("no recibe lotes", aviso.Texto, StringComparison.Ordinal);
        // Es el mismo aviso que pone quien recibe los lotes: entre los dos, uno solo.
        Assert.Equal(503, (await receptor.RecibirAsync(Sucursal, ContratoDeSubida.Comprimir(lote))).Http);
        Assert.Equal(2, Assert.Single(await AvisosAsync()).Veces);
        Assert.Empty(await GuardadosAsync());
    }

    [Fact]
    public async Task Si_central_db_no_se_deja_escribir_contesta_503_y_no_queda_nada_a_medias()
    {
        var resumen = await ResumenAsync();
        async Task EnCentralAsync(string sql)
        {
            await using var db = _central.Base();
            await db.Database.ExecuteSqlRawAsync(sql);
        }
        await using (var db = _central.Base())
        {
            db.FilasQuitadas.Add(new FilaQuitadaPorChoque
            {
                SucursalId = Sucursal, Epoca = resumen.Epoca, Tabla = "Marcas", Llave = "[\"UNA-LLAVE\"]", FechaUtc = _central.Reloj.AhoraUtc,
            });
            await db.SaveChangesAsync();
        }

        // Guardar el cuadre falla: 503 con cuándo reintentar, no un error sin forma.
        await EnCentralAsync("CREATE TRIGGER \"NoSeGuarda\" BEFORE INSERT ON \"Cuadres\" BEGIN SELECT RAISE(ABORT, 'no se pudo'); END;");
        var recepcion = await MandarAsync(resumen);
        Error(recepcion, 503);
        Assert.Equal(TimeSpan.FromMinutes(5), recepcion.ReintentarEn);
        Assert.Empty(await GuardadosAsync());
        await EnCentralAsync("DROP TRIGGER \"NoSeGuarda\";");

        // Falla lo que va después de guardarlo (borrar la fila quitada de una tabla que ya coincide): tampoco queda el cuadre.
        await EnCentralAsync("CREATE TRIGGER \"NoSeBorra\" BEFORE DELETE ON \"FilasQuitadas\" BEGIN SELECT RAISE(ABORT, 'no se pudo'); END;");
        Error(await MandarAsync(resumen), 503);
        Assert.Empty(await GuardadosAsync());
        await EnCentralAsync("DROP TRIGGER \"NoSeBorra\";");
        Assert.Equal(2, _central.Registro.Lineas.Count(l => l.Nivel == LogLevel.Error && l.Texto.StartsWith("El cuadre de ", StringComparison.Ordinal)));

        // Para la tienda no hubo cuadre: lo vuelve a mandar y entra, completo.
        Assert.Equal(ResultadoDelCuadre.Cuadra, (await CuadrarAsync(resumen)).Resultado);
        Assert.Single(await GuardadosAsync());
        await using (var db = _central.Base())
            Assert.Equal(0, await db.FilasQuitadas.CountAsync());
        Assert.Empty(await AvisosAsync());
    }

    [Fact]
    public async Task Un_resumen_de_otra_sucursal_o_que_no_se_lee_se_rechaza_y_no_deja_nada()
    {
        var resumen = await ResumenAsync();
        const string Malo = "Marcas\"; DROP TABLE \"Marcas";
        // Otra conexión a la réplica ve si alguien escribe en ella mientras tanto.
        await using var testigo = new SqliteConnection(ReplicasDelCentral.Cadena(_central.Replicas.RutaDe(Sucursal)));
        await testigo.OpenAsync();
        async Task<long> VersionDeLosDatosAsync()
        {
            await using var leer = testigo.CreateCommand();
            leer.CommandText = "PRAGMA data_version";
            return (long)(await leer.ExecuteScalarAsync())!;
        }
        var antes = await VersionDeLosDatosAsync();

        // De otra sucursal: cada llave cuadra solo la réplica de la suya.
        Error(await _cuadre.RecibirAsync(Sucursal, ContratoDelCuadre.Comprimir(resumen with { Sucursal = Guid.NewGuid() })), 403);
        // Que no es gzip, o no es el JSON del contrato.
        Error(await _cuadre.RecibirAsync(Sucursal, Encoding.UTF8.GetBytes("no es gzip")), 400);
        Error(await _cuadre.RecibirAsync(Sucursal, Gzip("no es json")), 400);
        // Que pesa de más ya descomprimido.
        Error(await _cuadre.RecibirAsync(Sucursal, Gzip(new string(' ', ContratoDelCuadre.BytesSinComprimirMaximos + 1))), 413);
        // Con un nombre que no es un nombre: no se repite ni al contestar ni en el registro.
        var conSql = Error(await MandarAsync(resumen with { Tablas = [.. resumen.Tablas, new TablaDelResumen(Malo, ["Id"], 1, SumaDelCuadre.Cero)] }), 422);
        Assert.DoesNotContain("DROP", conSql.Motivo, StringComparison.Ordinal);
        Assert.DoesNotContain(_central.Registro.Textos, t => t.Contains("DROP", StringComparison.Ordinal));
        Assert.Contains(_central.Registro.Lineas, l => l.Nivel == LogLevel.Warning && l.Texto.Contains("(422)", StringComparison.Ordinal));

        // Nada de eso tocó la réplica ni quedó guardado, y la sucursal sigue cuadrando.
        Assert.Equal(antes, await VersionDeLosDatosAsync());
        Assert.Empty(await GuardadosAsync());
        Assert.Empty(await AvisosAsync());
        Assert.Equal(ResultadoDelCuadre.Cuadra, (await CuadrarAsync(resumen)).Resultado);
        Assert.Equal(antes, await VersionDeLosDatosAsync());
    }
}
