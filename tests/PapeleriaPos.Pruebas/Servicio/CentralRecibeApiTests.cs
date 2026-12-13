using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using PapeleriaPos.Datos.Central;
using PapeleriaPos.Nucleo.Central;
using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Pruebas.Datos;
using PapeleriaPos.Servicio;
using PapeleriaPos.Servicio.Central;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// Las rutas del central, paso 4 (docs/propuestas/central-subida-y-cuadre.md, «El contrato de la subida»): todas piden la llave de su
/// sucursal (o el código, el enlace), también desde la misma máquina; una sucursal no escribe en la réplica de otra; los límites de tamaño
/// y de peticiones por minuto; y ni la llave ni el código quedan en el registro ni en central.db.
/// </summary>
public sealed partial class CentralRecibeApiTests : IDisposable
{
    private readonly string _carpeta = Path.Combine(Path.GetTempPath(), $"pos-central-api-{Guid.NewGuid():N}");
    private readonly RegistroEnMemoria _registro = new();

    public void Dispose() => ArchivosDePrueba.BorrarCarpeta(_carpeta);

    /// <summary>El central de verdad, con todo lo que llega como si viniera de la misma máquina (127.0.0.1).</summary>
    private FabricaDePrueba Central(params (string Clave, string Valor)[] ajustes) => Central(null, ajustes);

    private FabricaDePrueba Central(Action<IServiceCollection>? servicios, params (string Clave, string Valor)[] ajustes) => new(b =>
    {
        b.UseSetting(ModoCentral.Clave, "Central");
        b.UseSetting("Datos:Carpeta", _carpeta);
        foreach (var (clave, valor) in ajustes)
            b.UseSetting(clave, valor);
        b.ConfigureTestServices(s =>
        {
            s.RemoveAll<ReplicasDelCentral>();
            s.AddSingleton(new ReplicasDelCentral(_carpeta, migrarNueva: CentralDePrueba.CopiarPlantillaAsync));
            s.AddSingleton<ILoggerProvider>(_registro);
            s.AddSingleton<IStartupFilter>(new DesdeLaMismaMaquina());
            servicios?.Invoke(s);
        });
    });

    private sealed class DesdeLaMismaMaquina : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> siguiente) => app =>
        {
            app.Use((contexto, despues) =>
            {
                contexto.Connection.RemoteIpAddress = IPAddress.Loopback;
                return despues(contexto);
            });
            siguiente(app);
        };
    }

    [GeneratedRegex("[A-Z2-9]{4}-[A-Z2-9]{4}-[A-Z2-9]{4}")]
    private static partial Regex ElCodigo();

    /// <summary>Lo que hace el dueño en la máquina del central: <c>central-codigo</c>.</summary>
    private async Task<string> CodigoAsync(params string[] argumentos)
    {
        var (salida, errores) = (new StringWriter(), new StringWriter());
        var configuracion = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Datos:Carpeta"] = _carpeta }).Build();
        Assert.Equal(0, await CodigoDeEnlaceDelCentral.CorrerAsync(configuracion, argumentos, salida, errores));
        return ElCodigo().Match(salida.ToString()).Value;
    }

    private static Task<HttpResponseMessage> EnlazarAsync(HttpClient cliente, string codigo, Guid sucursal) =>
        cliente.PostAsJsonAsync(ContratoDeSubida.RutaDelEnlace, new PedidoDeEnlace(ContratoDeSubida.Protocolo, codigo, sucursal, "Matriz"),
            ContratoDeSubida.Json);

    private static async Task<string> LlaveAsync(HttpClient cliente, string codigo, Guid sucursal)
    {
        var respuesta = await EnlazarAsync(cliente, codigo, sucursal);
        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
        var enlace = (await respuesta.Content.ReadFromJsonAsync<RespuestaDeEnlace>(ContratoDeSubida.Json))!;
        Assert.Equal(sucursal, enlace.Sucursal);
        return enlace.Llave;
    }

    private static LoteDeSubida Lote(Guid sucursal, Guid epoca, long desde, long hasta, string nombre) =>
        new(ContratoDeSubida.Protocolo, sucursal, epoca, CentralDePrueba.Estructura, desde, hasta,
            [new TablaDelLote("Departamentos", ["Id", "Nombre"], [[ValorDeFila.Texto(Guid.NewGuid().ToString().ToUpperInvariant()), ValorDeFila.Texto(nombre)]])], []);

    private static Task<HttpResponseMessage> MandarAsync(HttpClient cliente, string? autorizacion, byte[] cuerpo)
    {
        var contenido = new ByteArrayContent(cuerpo);
        contenido.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        contenido.Headers.ContentEncoding.Add(ContratoDeSubida.Compresion);
        var peticion = new HttpRequestMessage(HttpMethod.Post, ContratoDeSubida.RutaDeLotes) { Content = contenido };
        if (autorizacion is not null)
            peticion.Headers.TryAddWithoutValidation("Authorization", autorizacion);
        return cliente.SendAsync(peticion);
    }

    private static Task<HttpResponseMessage> MandarAsync(HttpClient cliente, string llave, LoteDeSubida lote) =>
        MandarAsync(cliente, $"Bearer {llave}", ContratoDeSubida.Comprimir(lote));

    private static async Task<RespuestaDelLote> RespuestaAsync(HttpResponseMessage respuesta) =>
        (await respuesta.Content.ReadFromJsonAsync<RespuestaDelLote>(ContratoDeSubida.Json))!;

    [Fact]
    public async Task Sin_su_llave_no_entra_ni_desde_la_misma_maquina()
    {
        await using var fabrica = Central();
        using var cliente = fabrica.CreateClient();
        var sucursal = Guid.NewGuid();
        var cuerpo = ContratoDeSubida.Comprimir(Lote(sucursal, Guid.NewGuid(), 0, 1, "Papelería"));

        foreach (var autorizacion in new[] { null, "", "Bearer ", "Bearer no-es-de-nadie", "Basic dXN1YXJpbzpjbGF2ZQ==" })
        {
            var respuesta = await MandarAsync(cliente, autorizacion, cuerpo);
            Assert.Equal(HttpStatusCode.Unauthorized, respuesta.StatusCode);
            Assert.Contains("llave", (await respuesta.Content.ReadFromJsonAsync<ErrorDelCentral>(ContratoDeSubida.Json))!.Motivo, StringComparison.Ordinal);
        }
        // El enlace, sin un código que sirva, tampoco.
        foreach (var codigo in new[] { "", "AAAA-AAAA-AAAA" })
            Assert.Equal(HttpStatusCode.Unauthorized, (await EnlazarAsync(cliente, codigo, sucursal)).StatusCode);
        Assert.False(Directory.Exists(Path.Combine(_carpeta, ReplicasDelCentral.CarpetaSucursales)));
    }

    [Fact]
    public async Task Se_enlaza_con_el_codigo_y_sube_con_su_llave_sin_dejarlas_en_ningun_registro()
    {
        await using var fabrica = Central();
        using var cliente = fabrica.CreateClient();
        var (sucursal, epoca) = (Guid.NewGuid(), Guid.NewGuid());
        var codigo = await CodigoAsync();
        var llave = await LlaveAsync(cliente, codigo, sucursal);

        // El código ya se usó.
        Assert.Equal(HttpStatusCode.Unauthorized, (await EnlazarAsync(cliente, codigo, Guid.NewGuid())).StatusCode);
        // Ya enlazada, con otro código normal no.
        Assert.Equal(HttpStatusCode.Conflict, (await EnlazarAsync(cliente, await CodigoAsync(), sucursal)).StatusCode);

        var lote = Lote(sucursal, epoca, 0, 3, "Papelería");
        var aceptado = await MandarAsync(cliente, llave, lote);
        Assert.Equal(HttpStatusCode.OK, aceptado.StatusCode);
        Assert.Equal(new RespuestaDelLote(ResultadoDelLote.Aceptado, 3), await RespuestaAsync(aceptado));
        var repetido = await MandarAsync(cliente, llave, lote);
        Assert.Equal((HttpStatusCode.OK, new RespuestaDelLote(ResultadoDelLote.Repetido, 3)), (repetido.StatusCode, await RespuestaAsync(repetido)));
        var hueco = await MandarAsync(cliente, llave, Lote(sucursal, epoca, 8, 9, "Regalos"));
        var faltaDesde = await RespuestaAsync(hueco);
        Assert.Equal((HttpStatusCode.Conflict, ResultadoDelLote.Hueco, 3L), (hueco.StatusCode, faltaDesde.Resultado, faltaDesde.Hasta));
        Assert.True(File.Exists(Path.Combine(_carpeta, ReplicasDelCentral.CarpetaSucursales, sucursal.ToString("D"), ReplicasDelCentral.Archivo)));

        // Ni la llave ni el código, en el registro ni en central.db.
        Assert.NotEmpty(_registro.Textos);
        foreach (var secreto in new[] { llave, codigo, EnlaceDeSucursales.Normalizar(codigo) })
        {
            Assert.DoesNotContain(_registro.Lineas, l => l.Texto.Contains(secreto, StringComparison.Ordinal) || (l.Error?.ToString().Contains(secreto, StringComparison.Ordinal) ?? false));
            Assert.DoesNotContain(secreto, Encoding.Latin1.GetString(await File.ReadAllBytesAsync(Path.Combine(_carpeta, CentralDbContext.Archivo))), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Con_la_llave_de_una_sucursal_no_se_escribe_en_la_de_otra()
    {
        await using var fabrica = Central();
        using var cliente = fabrica.CreateClient();
        var (matriz, sucursal2) = (Guid.NewGuid(), Guid.NewGuid());
        await LlaveAsync(cliente, await CodigoAsync(), matriz);
        var llave2 = await LlaveAsync(cliente, await CodigoAsync(), sucursal2);

        var ajeno = await MandarAsync(cliente, llave2, Lote(matriz, Guid.NewGuid(), 0, 1, "Ajeno"));

        Assert.Equal(HttpStatusCode.Forbidden, ajeno.StatusCode);
        Assert.False(Directory.Exists(Path.Combine(_carpeta, ReplicasDelCentral.CarpetaSucursales, matriz.ToString("D"))));
    }

    [Fact]
    public async Task Lo_que_pasa_de_su_tamano_no_entra()
    {
        await using var fabrica = Central();
        using var cliente = fabrica.CreateClient();
        var sucursal = Guid.NewGuid();
        var llave = await LlaveAsync(cliente, await CodigoAsync(), sucursal);

        var grande = await MandarAsync(cliente, $"Bearer {llave}", new byte[ContratoDeSubida.BytesComprimidosMaximos + 1]);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, grande.StatusCode);
        Assert.Equal(ResultadoDelLote.Rechazado, (await RespuestaAsync(grande)).Resultado);
        // Un gzip que no es (o cortado) se rechaza sin tocar nada.
        var roto = await MandarAsync(cliente, $"Bearer {llave}", "no es gzip"u8.ToArray());
        Assert.Equal((HttpStatusCode.BadRequest, ResultadoDelLote.Rechazado), (roto.StatusCode, (await RespuestaAsync(roto)).Resultado));

        var enlaceGrande = await cliente.PostAsync(ContratoDeSubida.RutaDelEnlace,
            new StringContent(new string(' ', ContratoDeSubida.BytesDelEnlaceMaximos + 1), Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, enlaceGrande.StatusCode);
    }

    [Fact]
    public async Task Con_muchas_peticiones_en_un_minuto_contesta_429()
    {
        await using var fabrica = Central(("Central:LotesPorMinuto", "2"), ("Central:EnlacesPorMinuto", "3"));
        using var cliente = fabrica.CreateClient();
        var sucursal = Guid.NewGuid();
        var llave = await LlaveAsync(cliente, await CodigoAsync(), sucursal);
        var lote = Lote(sucursal, Guid.NewGuid(), 0, 1, "Papelería");

        Assert.Equal(HttpStatusCode.OK, (await MandarAsync(cliente, llave, lote)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await MandarAsync(cliente, llave, lote)).StatusCode);
        var demasiados = await MandarAsync(cliente, llave, lote);
        Assert.Equal(HttpStatusCode.TooManyRequests, demasiados.StatusCode);
        Assert.Equal("60", demasiados.Headers.RetryAfter?.ToString());
        // Sin llave (otra partición) contesta lo suyo.
        Assert.Equal(HttpStatusCode.Unauthorized, (await MandarAsync(cliente, null, [])).StatusCode);

        // El enlace, por dirección: ya se usó uno; dos más y el siguiente, aunque sea bueno, espera.
        Assert.Equal(HttpStatusCode.Unauthorized, (await EnlazarAsync(cliente, "AAAA-AAAA-AAAA", Guid.NewGuid())).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await EnlazarAsync(cliente, "AAAA-AAAA-AAAA", Guid.NewGuid())).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await EnlazarAsync(cliente, await CodigoAsync(), Guid.NewGuid())).StatusCode);
    }

    [Fact]
    public async Task El_tope_de_los_lotes_es_por_sucursal_llegue_como_llegue_su_llave()
    {
        await using var fabrica = Central(("Central:LotesPorMinuto", "2"));
        using var cliente = fabrica.CreateClient();
        var (sucursal, otra) = (Guid.NewGuid(), Guid.NewGuid());
        var llave = await LlaveAsync(cliente, await CodigoAsync(), sucursal);
        var llaveDeOtra = await LlaveAsync(cliente, await CodigoAsync(), otra);
        var cuerpo = ContratoDeSubida.Comprimir(Lote(sucursal, Guid.NewGuid(), 0, 1, "Papelería"));
        var cuerpoDeOtra = ContratoDeSubida.Comprimir(Lote(otra, Guid.NewGuid(), 0, 1, "Papelería"));

        // La misma llave escrita de dos formas es la misma sucursal: comparte el tope.
        Assert.Equal(HttpStatusCode.OK, (await MandarAsync(cliente, $"Bearer {llave}", cuerpo)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await MandarAsync(cliente, $"bearer  {llave}", cuerpo)).StatusCode);
        foreach (var forma in new[] { $"Bearer {llave}", $"bearer  {llave}" })
        {
            var demasiados = await MandarAsync(cliente, forma, cuerpo);
            Assert.Equal(HttpStatusCode.TooManyRequests, demasiados.StatusCode);
            Assert.Equal("60", demasiados.Headers.RetryAfter?.ToString());
        }

        // Una llave que no sirve no gasta el tope de ninguna sucursal, y otra sucursal tiene el suyo.
        Assert.Equal(HttpStatusCode.Unauthorized, (await MandarAsync(cliente, "Bearer no-es-de-nadie", cuerpo)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await MandarAsync(cliente, $"Bearer {llaveDeOtra}", cuerpoDeOtra)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await MandarAsync(cliente, $"Bearer {llaveDeOtra}", cuerpoDeOtra)).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await MandarAsync(cliente, $"Bearer {llaveDeOtra}", cuerpoDeOtra)).StatusCode);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-5")]
    public async Task Con_el_tope_de_lotes_en_cero_o_menos_el_central_no_arranca(string tope)
    {
        await using var fabrica = Central(("Central:LotesPorMinuto", tope));
        var error = Assert.ThrowsAny<Exception>(() => fabrica.CreateClient());
        Assert.Contains("Central:LotesPorMinuto", error.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Muchas_llaves_que_no_sirven_desde_una_direccion_contestan_429()
    {
        // El tope por llave no alcanza a quien prueba una distinta cada vez: por dirección, las que no sirven.
        await using var fabrica = Central(("Central:FallidosPorMinuto", "3"));
        using var cliente = fabrica.CreateClient();
        var sucursal = Guid.NewGuid();
        var llave = await LlaveAsync(cliente, await CodigoAsync(), sucursal);
        var cuerpo = ContratoDeSubida.Comprimir(Lote(sucursal, Guid.NewGuid(), 0, 1, "Papelería"));

        for (var i = 0; i < 3; i++)
            Assert.Equal(HttpStatusCode.Unauthorized, (await MandarAsync(cliente, $"Bearer otra-{i}", cuerpo)).StatusCode);
        var cuarta = await MandarAsync(cliente, "Bearer otra-mas", cuerpo);
        Assert.Equal(HttpStatusCode.TooManyRequests, cuarta.StatusCode);
        Assert.Equal("60", cuarta.Headers.RetryAfter?.ToString());
        // Desde esa dirección espera el minuto, aunque la siguiente traiga la buena.
        Assert.Equal(HttpStatusCode.TooManyRequests, (await MandarAsync(cliente, $"Bearer {llave}", cuerpo)).StatusCode);
    }

    [Fact]
    public async Task Sin_gzip_no_entra()
    {
        await using var fabrica = Central();
        using var cliente = fabrica.CreateClient();
        var sucursal = Guid.NewGuid();
        var llave = await LlaveAsync(cliente, await CodigoAsync(), sucursal);
        var cuerpo = ContratoDeSubida.Comprimir(Lote(sucursal, Guid.NewGuid(), 0, 1, "Papelería"));

        // Sin «Content-Encoding: gzip»: 400 sin leerlo.
        var sinGzip = new HttpRequestMessage(HttpMethod.Post, ContratoDeSubida.RutaDeLotes) { Content = new ByteArrayContent(cuerpo) };
        sinGzip.Headers.TryAddWithoutValidation("Authorization", $"Bearer {llave}");
        var respuesta = await cliente.SendAsync(sinGzip);
        Assert.Equal((HttpStatusCode.BadRequest, ResultadoDelLote.Rechazado), (respuesta.StatusCode, (await RespuestaAsync(respuesta)).Resultado));

        // Con él, sí.
        Assert.Equal(HttpStatusCode.OK, (await MandarAsync(cliente, llave, Lote(sucursal, Guid.NewGuid(), 0, 1, "Papelería"))).StatusCode);
    }

    [Fact]
    public async Task Con_otro_lote_de_la_misma_llave_a_medias_contesta_429()
    {
        // El primero se queda a la mitad de aplicarse; el segundo, de la misma llave, no se lee: 429.
        var soltar = new TaskCompletionSource();
        var detenido = new TaskCompletionSource();
        await using var fabrica = Central(servicios: s =>
        {
            s.RemoveAll<OpcionesDelReceptor>();
            s.AddSingleton(new OpcionesDelReceptor
            {
                AlAplicarFila = _ =>
                {
                    detenido.TrySetResult();
                    soltar.Task.Wait(TimeSpan.FromSeconds(30));
                },
            });
        });
        using var cliente = fabrica.CreateClient();
        var sucursal = Guid.NewGuid();
        var llave = await LlaveAsync(cliente, await CodigoAsync(), sucursal);
        var epoca = Guid.NewGuid();

        var primero = MandarAsync(cliente, llave, Lote(sucursal, epoca, 0, 1, "Primero"));
        await detenido.Task.WaitAsync(TimeSpan.FromSeconds(30));
        var segundo = await MandarAsync(cliente, llave, Lote(sucursal, epoca, 1, 2, "Segundo"));
        Assert.Equal(HttpStatusCode.TooManyRequests, segundo.StatusCode);
        Assert.NotNull(segundo.Headers.RetryAfter);
        soltar.SetResult();
        Assert.Equal(HttpStatusCode.OK, (await primero).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await MandarAsync(cliente, llave, Lote(sucursal, epoca, 1, 2, "Segundo"))).StatusCode);
    }

    [Fact]
    public async Task Las_replicas_apartadas_se_borran_solo_a_mano_y_con_confirmacion()
    {
        await using var central = await PapeleriaPos.Pruebas.Datos.CentralDePrueba.CrearAsync();
        var sucursal = await central.SucursalAsync();
        var (vieja, nueva) = (Guid.NewGuid(), Guid.NewGuid());
        LoteDeSubida LoteDe(Guid epoca, long desde) => new(ContratoDeSubida.Protocolo, sucursal, epoca, CentralDePrueba.Estructura, desde, desde + 1,
            [new TablaDelLote("Departamentos", ["Id", "Nombre"], [[ValorDeFila.Texto(Guid.NewGuid().ToString().ToUpperInvariant()), ValorDeFila.Texto("D")]])], []);
        await central.RecibirAsync(sucursal, LoteDe(vieja, 0));
        central.Reloj.Avanzar(ReceptorDeLotes.EntreEpocas);
        await central.RecibirAsync(sucursal, LoteDe(nueva, 0));
        var configuracion = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Datos:Carpeta"] = central.Carpeta }).Build();
        async Task<(int Codigo, string Salida)> CorrerAsync(string confirmacion, params string[] argumentos)
        {
            var (salida, errores) = (new StringWriter(), new StringWriter());
            var codigo = await ApartadasEnLaConsola.CorrerAsync(configuracion, argumentos, new StringReader(confirmacion), salida, errores);
            return (codigo, salida + errores.ToString());
        }

        var lista = await CorrerAsync("");
        Assert.Equal(0, lista.Codigo);
        Assert.Contains(vieja.ToString("D"), lista.Salida, StringComparison.Ordinal);
        // Sin confirmar bien, nada.
        Assert.Equal(1, (await CorrerAsync("otra cosa", ApartadasEnLaConsola.OpcionBorrar, sucursal.ToString(), vieja.ToString("D"))).Codigo);
        Assert.Equal(1, central.Replicas.Apartadas(sucursal));
        Assert.Equal(1, (await CorrerAsync("..", ApartadasEnLaConsola.OpcionBorrar, sucursal.ToString(), "..")).Codigo);

        Assert.Equal(0, (await CorrerAsync(vieja.ToString("D"), ApartadasEnLaConsola.OpcionBorrar, sucursal.ToString(), vieja.ToString("D"))).Codigo);

        Assert.Equal(0, central.Replicas.Apartadas(sucursal));
        await using (var db = central.Base())
        {
            var epoca = await db.EpocasApartadas.SingleAsync();
            Assert.Equal((vieja, (string?)null), (epoca.Epoca, epoca.Carpeta));
            Assert.NotNull(epoca.BorradaUtc);
        }
        // Un lote tarde de esa época se sigue rechazando.
        Assert.Equal(422, (await central.RecibirAsync(sucursal, LoteDe(vieja, 1))).Http);
    }

    [Fact]
    public async Task El_verbo_del_codigo_dice_como_se_usa()
    {
        var configuracion = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Datos:Carpeta"] = _carpeta }).Build();
        var (salida, errores) = (new StringWriter(), new StringWriter());
        Assert.Equal(2, await CodigoDeEnlaceDelCentral.CorrerAsync(configuracion, ["--otra"], salida, errores));
        Assert.Contains("Uso:", errores.ToString(), StringComparison.Ordinal);
        Assert.Equal(1, await CodigoDeEnlaceDelCentral.CorrerAsync(configuracion, [EnlaceDeSucursales.OpcionReenlazar, Guid.NewGuid().ToString()], salida, errores));
        Assert.Contains("no está enlazada", errores.ToString(), StringComparison.Ordinal);
        Assert.Empty(salida.ToString());

        Assert.Matches(ElCodigo(), await CodigoAsync());
    }
}
