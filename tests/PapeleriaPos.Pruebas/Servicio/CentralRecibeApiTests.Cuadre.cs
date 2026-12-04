using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PapeleriaPos.Datos.Central;
using PapeleriaPos.Nucleo.Central;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// La ruta del cuadre con el central de verdad (docs/propuestas/central-cuadre.md, «El contrato», paso 6b): pide la llave de su
/// sucursal como los lotes (y sus llaves que no sirven gastan el mismo tope), no cuadra la réplica de otra, tiene su propio límite
/// de tamaño y su tope por hora, que va por sucursal; atiende un cuadre a la vez por sucursal sin estorbar a los lotes, y lo que
/// contesta va con los nombres del contrato. Qué compara y cómo está en <c>CuadreDelCentralTests</c>.
/// </summary>
public sealed partial class CentralRecibeApiTests
{
    private static Task<HttpResponseMessage> CuadrarAsync(HttpClient cliente, string? autorizacion, byte[] cuerpo, bool conGzip = true)
    {
        var contenido = new ByteArrayContent(cuerpo);
        contenido.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        if (conGzip)
            contenido.Headers.ContentEncoding.Add(ContratoDeSubida.Compresion);
        var peticion = new HttpRequestMessage(HttpMethod.Post, ContratoDelCuadre.Ruta) { Content = contenido };
        if (autorizacion is not null)
            peticion.Headers.TryAddWithoutValidation("Authorization", autorizacion);
        return cliente.SendAsync(peticion);
    }

    private static Task<HttpResponseMessage> CuadrarAsync(HttpClient cliente, string llave, ResumenDelCuadre resumen) =>
        CuadrarAsync(cliente, $"Bearer {llave}", ContratoDelCuadre.Comprimir(resumen));

    /// <summary>
    /// El resumen de la réplica de una sucursal, que es el que mandaría su tienda si tiene lo mismo: los dos lados lo calculan con el
    /// mismo código.
    /// </summary>
    private async Task<ResumenDelCuadre> ResumenDeAsync(Guid sucursal)
    {
        await using var replica = new SqliteConnection(ReplicasDelCentral.Cadena(new ReplicasDelCentral(_carpeta).RutaDe(sucursal)));
        await replica.OpenAsync();
        var lectura = await ResumenDeLaBase.DeLaReplicaAsync(replica);
        return new ResumenDelCuadre(ContratoDelCuadre.Cuadre, sucursal, lectura.Epoca, lectura.Estructura, "1.0.0-prueba", lectura.Hasta,
            new DateTime(2026, 12, 4, 2, 10, 11, DateTimeKind.Utc), false, lectura.Tablas, null, null);
    }

    private static async Task<string> MotivoAsync(HttpResponseMessage respuesta) =>
        (await respuesta.Content.ReadFromJsonAsync<ErrorDelCentral>(ContratoDeSubida.Json))!.Motivo;

    /// <summary>
    /// El central con un reloj que la prueba mueve. Empieza en la hora de verdad: los códigos de enlace se generan aparte, con ella.
    /// </summary>
    private FabricaDePrueba CentralCon(RelojDePrueba reloj, params (string Clave, string Valor)[] ajustes) => Central(s =>
    {
        s.RemoveAll<TimeProvider>();
        s.AddSingleton<TimeProvider>(reloj);
    }, ajustes);

    [Fact]
    public async Task El_cuadre_pide_la_llave_de_su_sucursal_y_contesta_con_los_nombres_del_contrato()
    {
        await using var fabrica = Central();
        using var cliente = fabrica.CreateClient();
        var (sucursal, otra, epoca) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var llave = await LlaveAsync(cliente, await CodigoAsync(), sucursal);
        var llaveDeOtra = await LlaveAsync(cliente, await CodigoAsync(), otra);
        Assert.Equal(HttpStatusCode.OK, (await MandarAsync(cliente, llave, Lote(sucursal, epoca, 0, 1, "Papelería"))).StatusCode);
        var resumen = await ResumenDeAsync(sucursal);

        // Sin llave, o con una que no es de nadie: 401, también desde la misma máquina.
        foreach (var autorizacion in new[] { null, "", "Bearer ", "Bearer no-es-de-nadie" })
        {
            var sinLlave = await CuadrarAsync(cliente, autorizacion, ContratoDelCuadre.Comprimir(resumen));
            Assert.Equal(HttpStatusCode.Unauthorized, sinLlave.StatusCode);
            Assert.Contains("llave", await MotivoAsync(sinLlave), StringComparison.Ordinal);
        }
        // Con la llave de otra sucursal: 403. Cada llave cuadra solo la réplica de la suya.
        var conLaDeOtra = await CuadrarAsync(cliente, llaveDeOtra, resumen);
        Assert.Equal(HttpStatusCode.Forbidden, conLaDeOtra.StatusCode);
        Assert.Contains("otra sucursal", await MotivoAsync(conLaDeOtra), StringComparison.Ordinal);

        // Con la suya: cuadra, y el JSON lleva el resultado por su nombre.
        var bien = await CuadrarAsync(cliente, llave, resumen);
        Assert.Equal(HttpStatusCode.OK, bien.StatusCode);
        var json = await bien.Content.ReadAsStringAsync();
        Assert.StartsWith($$"""{"resultado":"cuadra","epoca":"{{epoca}}","hasta":1,"ahoraUtc":""", json, StringComparison.Ordinal);
        Assert.EndsWith(""","distintas":[],"sinComparar":[],"dias":[],"detalle":[]}""", json, StringComparison.Ordinal);

        // Y cuando no coincide, dice cuáles tablas.
        var distinto = await CuadrarAsync(cliente, llave, resumen with
        {
            Tablas = [.. resumen.Tablas.Select(t => t.Tabla == "Departamentos" ? t with { Filas = t.Filas + 1 } : t)],
        });
        var respuesta = (await distinto.Content.ReadFromJsonAsync<RespuestaDelCuadre>(ContratoDelCuadre.Json))!;
        Assert.Equal((HttpStatusCode.OK, ResultadoDelCuadre.Distinto, "Departamentos"), (distinto.StatusCode, respuesta.Resultado, Assert.Single(respuesta.Distintas)));

        // De una versión del cuadre que este central no conoce: no la rechaza, contesta que espera a que lo actualicen.
        var delFuturo = await CuadrarAsync(cliente, llave, resumen with { Cuadre = ContratoDelCuadre.Cuadre + 1 });
        Assert.Equal(HttpStatusCode.OK, delFuturo.StatusCode);
        Assert.StartsWith("""{"resultado":"espera",""", await delFuturo.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        // Quedó guardado en central.db, y la llave no quedó en ningún lado.
        await using (var db = new CentralDbContext(CentralDbContext.Opciones(_carpeta)))
            Assert.Equal(["cuadra", "distinto", "espera"], await db.Cuadres.OrderBy(c => c.Id).Select(c => c.Resultado).ToListAsync());
        Assert.DoesNotContain(_registro.Textos, t => t.Contains(llave, StringComparison.Ordinal) || t.Contains(llaveDeOtra, StringComparison.Ordinal));
        Assert.Contains(_registro.Textos, t => t.StartsWith("Cuadre de ", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Al_cuadre_no_entra_lo_que_pasa_de_su_tamano_ni_lo_que_no_tiene_su_forma()
    {
        await using var fabrica = Central();
        using var cliente = fabrica.CreateClient();
        var sucursal = Guid.NewGuid();
        var llave = await LlaveAsync(cliente, await CodigoAsync(), sucursal);
        Assert.Equal(HttpStatusCode.OK, (await MandarAsync(cliente, llave, Lote(sucursal, Guid.NewGuid(), 0, 1, "Papelería"))).StatusCode);
        var resumen = await ResumenDeAsync(sucursal);
        const string Malo = "Marcas\"; DROP TABLE \"Marcas";

        // Comprimido pasa de su límite, que es mucho menor que el de un lote: 413, sin leerlo.
        var grande = new byte[ContratoDelCuadre.BytesComprimidosMaximos + 1];
        Random.Shared.NextBytes(grande);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await CuadrarAsync(cliente, $"Bearer {llave}", grande)).StatusCode);
        // Chico comprimido y enorme al descomprimir: 413 también.
        using (var inflado = new MemoryStream())
        {
            using (var gzip = new System.IO.Compression.GZipStream(inflado, System.IO.Compression.CompressionLevel.Fastest, leaveOpen: true))
                gzip.Write(new byte[ContratoDelCuadre.BytesSinComprimirMaximos + 1]);
            Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await CuadrarAsync(cliente, $"Bearer {llave}", inflado.ToArray())).StatusCode);
        }
        // Sin gzip, o que no es el JSON del contrato: 400.
        Assert.Equal(HttpStatusCode.BadRequest,
            (await CuadrarAsync(cliente, $"Bearer {llave}", Encoding.UTF8.GetBytes("{}"), conGzip: false)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await CuadrarAsync(cliente, $"Bearer {llave}", Encoding.UTF8.GetBytes("no es gzip"))).StatusCode);
        // Con SQL en un nombre: 422, y lo que contesta no lo repite.
        var conSql = await CuadrarAsync(cliente, llave, resumen with { Tablas = [.. resumen.Tablas, new TablaDelResumen(Malo, ["Id"], 1, SumaDelCuadre.Cero)] });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, conSql.StatusCode);
        Assert.DoesNotContain("DROP", await conSql.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.DoesNotContain(_registro.Textos, t => t.Contains("DROP", StringComparison.Ordinal));

        // Nada de eso quedó guardado como un cuadre, y el bueno sigue entrando.
        await using (var db = new CentralDbContext(CentralDbContext.Opciones(_carpeta)))
            Assert.Equal(0, await db.Cuadres.CountAsync());
        Assert.Equal(HttpStatusCode.OK, (await CuadrarAsync(cliente, llave, resumen)).StatusCode);
    }

    [Fact]
    public async Task Con_mas_cuadres_de_los_que_caben_en_una_hora_contesta_429()
    {
        Assert.Equal(60, ContratoDelCuadre.PorHora);
        var reloj = new RelojDePrueba(DateTime.UtcNow);
        await using var fabrica = CentralCon(reloj, ("Central:CuadresPorHora", "2"));
        using var cliente = fabrica.CreateClient();
        var (sucursal, otra) = (Guid.NewGuid(), Guid.NewGuid());
        var llave = await LlaveAsync(cliente, await CodigoAsync(), sucursal);
        var llaveDeOtra = await LlaveAsync(cliente, await CodigoAsync(), otra);
        var lote = Lote(sucursal, Guid.NewGuid(), 0, 1, "Papelería");
        Assert.Equal(HttpStatusCode.OK, (await MandarAsync(cliente, llave, lote)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await MandarAsync(cliente, llaveDeOtra, Lote(otra, Guid.NewGuid(), 0, 1, "Papelería"))).StatusCode);
        var resumen = await ResumenDeAsync(sucursal);

        Assert.Equal(HttpStatusCode.OK, (await CuadrarAsync(cliente, llave, resumen)).StatusCode);
        reloj.Avanzar(TimeSpan.FromMinutes(10));
        Assert.Equal(HttpStatusCode.OK, (await CuadrarAsync(cliente, llave, resumen)).StatusCode);
        reloj.Avanzar(TimeSpan.FromMinutes(20));
        var demasiados = await CuadrarAsync(cliente, llave, resumen);

        Assert.Equal(HttpStatusCode.TooManyRequests, demasiados.StatusCode);
        Assert.Contains("cuadres", await MotivoAsync(demasiados), StringComparison.Ordinal);
        // Dice cuánto falta para que vuelva a haber sitio: lo que queda de la hora que empezó con el primero, no un minuto.
        Assert.Equal("1800", demasiados.Headers.RetryAfter?.ToString());
        // El tope es de cada sucursal, y aparte del de los lotes: otra sucursal cuadra, y los lotes de esta siguen entrando.
        Assert.Equal(HttpStatusCode.OK, (await CuadrarAsync(cliente, llaveDeOtra, await ResumenDeAsync(otra))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await MandarAsync(cliente, llave, lote)).StatusCode);
        // Cuando falta menos de un minuto dice un minuto, como los demás topes; el que no cupo no se contó.
        reloj.Avanzar(TimeSpan.FromMinutes(29.5));
        var casi = await CuadrarAsync(cliente, llave, resumen);
        Assert.Equal((HttpStatusCode.TooManyRequests, "60"), (casi.StatusCode, casi.Headers.RetryAfter?.ToString()));
        // Al terminar la hora vuelve a haber sitio, y empieza otra.
        reloj.Avanzar(TimeSpan.FromSeconds(30));
        Assert.Equal(HttpStatusCode.OK, (await CuadrarAsync(cliente, llave, resumen)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await CuadrarAsync(cliente, llave, resumen)).StatusCode);
        var otraVez = await CuadrarAsync(cliente, llave, resumen);
        Assert.Equal((HttpStatusCode.TooManyRequests, "3600"), (otraVez.StatusCode, otraVez.Headers.RetryAfter?.ToString()));
        await using var db = new CentralDbContext(CentralDbContext.Opciones(_carpeta));
        Assert.Equal(4, await db.Cuadres.CountAsync(c => c.SucursalId == sucursal));
    }

    [Fact]
    public async Task Sin_ajustar_nada_caben_60_cuadres_en_una_hora_y_el_61_no()
    {
        // El tope de fábrica, sin «Central:CuadresPorHora». Cuenta cada petición de esa sucursal, entre o no: aquí ninguna trae un
        // resumen que se lea, así que cada una contesta 400 sin tocar ninguna réplica.
        var reloj = new RelojDePrueba(DateTime.UtcNow);
        await using var fabrica = CentralCon(reloj);
        using var cliente = fabrica.CreateClient();
        var llave = await LlaveAsync(cliente, await CodigoAsync(), Guid.NewGuid());
        var cuerpo = Encoding.UTF8.GetBytes("no es gzip");

        for (var i = 1; i <= ContratoDelCuadre.PorHora; i++)
            Assert.Equal(HttpStatusCode.BadRequest, (await CuadrarAsync(cliente, $"Bearer {llave}", cuerpo)).StatusCode);
        var la61 = await CuadrarAsync(cliente, $"Bearer {llave}", cuerpo);

        Assert.Equal(61, ContratoDelCuadre.PorHora + 1);
        Assert.Equal(HttpStatusCode.TooManyRequests, la61.StatusCode);
        Assert.Contains("cuadres", await MotivoAsync(la61), StringComparison.Ordinal);
        // La hora entera: el reloj no se movió desde el primero.
        Assert.Equal("3600", la61.Headers.RetryAfter?.ToString());
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-5")]
    public async Task Con_el_tope_del_cuadre_en_cero_o_menos_el_central_no_arranca(string tope)
    {
        // Con cero nadie podría cuadrar nunca, y se le contestaría «demasiados» sin que nadie supiera por qué.
        await using var fabrica = Central(("Central:CuadresPorHora", tope));
        var error = Assert.ThrowsAny<Exception>(() => fabrica.CreateClient());
        Assert.Contains("Central:CuadresPorHora", error.ToString(), StringComparison.Ordinal);

        // Con uno, sí.
        await using var conUno = Central(("Central:CuadresPorHora", "1"));
        using var cliente = conUno.CreateClient();
    }

    [Fact]
    public async Task El_tope_del_cuadre_es_de_la_sucursal_llegue_como_llegue_su_llave()
    {
        await using var fabrica = Central(("Central:CuadresPorHora", "2"));
        using var cliente = fabrica.CreateClient();
        var (sucursal, otra) = (Guid.NewGuid(), Guid.NewGuid());
        var llave = await LlaveAsync(cliente, await CodigoAsync(), sucursal);
        var llaveDeOtra = await LlaveAsync(cliente, await CodigoAsync(), otra);
        Assert.Equal(HttpStatusCode.OK, (await MandarAsync(cliente, llave, Lote(sucursal, Guid.NewGuid(), 0, 1, "Papelería"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await MandarAsync(cliente, llaveDeOtra, Lote(otra, Guid.NewGuid(), 0, 1, "Papelería"))).StatusCode);
        var cuerpo = ContratoDelCuadre.Comprimir(await ResumenDeAsync(sucursal));

        // La misma llave escrita de dos formas es la misma sucursal: comparte el tope.
        Assert.Equal(HttpStatusCode.OK, (await CuadrarAsync(cliente, $"Bearer {llave}", cuerpo)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await CuadrarAsync(cliente, $"bearer  {llave}", cuerpo)).StatusCode);
        foreach (var forma in new[] { $"Bearer {llave}", $"bearer  {llave}" })
            Assert.Equal(HttpStatusCode.TooManyRequests, (await CuadrarAsync(cliente, forma, cuerpo)).StatusCode);

        // Se cuenta con la llave ya revisada: una que no es de nadie no gasta el tope de ninguna sucursal, y otra sucursal tiene el suyo.
        Assert.Equal(HttpStatusCode.Unauthorized, (await CuadrarAsync(cliente, "Bearer no-es-de-nadie", cuerpo)).StatusCode);
        var resumenDeOtra = ContratoDelCuadre.Comprimir(await ResumenDeAsync(otra));
        Assert.Equal(HttpStatusCode.OK, (await CuadrarAsync(cliente, $"Bearer {llaveDeOtra}", resumenDeOtra)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await CuadrarAsync(cliente, $"Bearer {llaveDeOtra}", resumenDeOtra)).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await CuadrarAsync(cliente, $"Bearer {llaveDeOtra}", resumenDeOtra)).StatusCode);
        await using var db = new CentralDbContext(CentralDbContext.Opciones(_carpeta));
        Assert.Equal([(sucursal, 2), (otra, 2)], (await db.Cuadres.ToListAsync()).GroupBy(c => c.SucursalId).Select(g => (g.Key, g.Count())));
    }

    [Fact]
    public async Task Las_llaves_que_no_sirven_gastan_el_mismo_tope_en_el_cuadre_y_en_los_lotes()
    {
        await using var fabrica = Central(("Central:FallidosPorMinuto", "3"));
        using var cliente = fabrica.CreateClient();
        var sucursal = Guid.NewGuid();
        var llave = await LlaveAsync(cliente, await CodigoAsync(), sucursal);
        var lote = ContratoDeSubida.Comprimir(Lote(sucursal, Guid.NewGuid(), 0, 1, "Papelería"));
        Assert.Equal(HttpStatusCode.OK, (await MandarAsync(cliente, $"Bearer {llave}", lote)).StatusCode);
        var resumen = ContratoDelCuadre.Comprimir(await ResumenDeAsync(sucursal));

        // Dos llaves que no sirven en el cuadre y una en los lotes: las tres cuentan contra el mismo tope de esa dirección.
        Assert.Equal(HttpStatusCode.Unauthorized, (await CuadrarAsync(cliente, "Bearer otra-0", resumen)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await CuadrarAsync(cliente, "Bearer otra-1", resumen)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await MandarAsync(cliente, "Bearer otra-2", lote)).StatusCode);
        var cuarta = await CuadrarAsync(cliente, "Bearer otra-mas", resumen);
        Assert.Equal(HttpStatusCode.TooManyRequests, cuarta.StatusCode);
        Assert.Equal("60", cuarta.Headers.RetryAfter?.ToString());
        Assert.Contains("sin una llave", await MotivoAsync(cuarta), StringComparison.Ordinal);
        // Desde esa dirección espera el minuto en las dos rutas, aunque la siguiente traiga la buena.
        Assert.Equal(HttpStatusCode.TooManyRequests, (await CuadrarAsync(cliente, $"Bearer {llave}", resumen)).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await MandarAsync(cliente, $"Bearer {llave}", lote)).StatusCode);
        await using var db = new CentralDbContext(CentralDbContext.Opciones(_carpeta));
        Assert.Equal(0, await db.Cuadres.CountAsync());
    }

    [Fact]
    public async Task Con_otro_cuadre_de_la_misma_sucursal_a_medias_contesta_429_sin_leer_su_cuerpo()
    {
        // El primer cuadre se queda con el candado de su sucursal ya tomado, a medio hacer.
        var soltar = new TaskCompletionSource();
        var detenido = new TaskCompletionSource();
        await using var fabrica = Central(servicios: s =>
        {
            s.RemoveAll<OpcionesDelCuadre>();
            s.AddSingleton(new OpcionesDelCuadre
            {
                ConElCandado = () =>
                {
                    // Solo el primero se detiene, y de sobra: con la máquina cargada, lo que sigue tarda.
                    if (detenido.TrySetResult())
                        soltar.Task.Wait(TimeSpan.FromMinutes(2));
                },
            });
        });
        using var cliente = fabrica.CreateClient();
        var (sucursal, otra, epoca) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var llave = await LlaveAsync(cliente, await CodigoAsync(), sucursal);
        var llaveDeOtra = await LlaveAsync(cliente, await CodigoAsync(), otra);
        Assert.Equal(HttpStatusCode.OK, (await MandarAsync(cliente, llave, Lote(sucursal, epoca, 0, 1, "Papelería"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await MandarAsync(cliente, llaveDeOtra, Lote(otra, Guid.NewGuid(), 0, 1, "Papelería"))).StatusCode);

        var primero = CuadrarAsync(cliente, llave, await ResumenDeAsync(sucursal));
        await detenido.Task.WaitAsync(TimeSpan.FromMinutes(2));

        // El segundo, de la misma llave, no hace cola y su cuerpo no se lee: uno que pasa del límite daría 413 y uno sin gzip, 400.
        var grande = new byte[ContratoDelCuadre.BytesComprimidosMaximos + 1];
        Random.Shared.NextBytes(grande);
        var segundo = await CuadrarAsync(cliente, $"Bearer {llave}", grande);
        Assert.Equal(HttpStatusCode.TooManyRequests, segundo.StatusCode);
        Assert.Equal("5", segundo.Headers.RetryAfter?.ToString());
        Assert.StartsWith("Ya hay un cuadre", await MotivoAsync(segundo), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.TooManyRequests,
            (await CuadrarAsync(cliente, $"Bearer {llave}", Encoding.UTF8.GetBytes("{}"), conGzip: false)).StatusCode);
        // El pase es de cada sucursal: otra cuadra mientras tanto.
        Assert.Equal(HttpStatusCode.OK, (await CuadrarAsync(cliente, llaveDeOtra, await ResumenDeAsync(otra))).StatusCode);
        // Y un lote de la misma sucursal no se rechaza por culpa del cuadre: espera el candado.
        var lote = MandarAsync(cliente, llave, Lote(sucursal, epoca, 1, 2, "Otra más"));
        Assert.NotSame(lote, await Task.WhenAny(lote, Task.Delay(TimeSpan.FromMilliseconds(300))));

        soltar.SetResult();
        var respuesta = await primero;
        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
        // El primero comparó la réplica de antes del lote, que entró después, completo.
        Assert.StartsWith($$"""{"resultado":"cuadra","epoca":"{{epoca}}","hasta":1,""", await respuesta.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        var recibido = await lote;
        Assert.Equal((HttpStatusCode.OK, ResultadoDelLote.Aceptado), (recibido.StatusCode, (await RespuestaAsync(recibido)).Resultado));
        // Con el pase devuelto, el siguiente cuadre de esa sucursal entra.
        Assert.Equal(HttpStatusCode.OK, (await CuadrarAsync(cliente, llave, await ResumenDeAsync(sucursal))).StatusCode);
        await using var db = new CentralDbContext(CentralDbContext.Opciones(_carpeta));
        Assert.Equal(["cuadra", "cuadra"], await db.Cuadres.Where(c => c.SucursalId == sucursal).OrderBy(c => c.Id).Select(c => c.Resultado).ToListAsync());
    }
}
