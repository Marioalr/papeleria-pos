using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using PapeleriaPos.Eleventa;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Servicio;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// El ensayo en seco de prender «el POS manda en el catálogo» (Configuración): lee eleventa en vivo sin pasarle a Firebird el token de la
/// petición (con el Firebird de la tienda, cancelar una llamada truena el servicio: <see cref="FirebirdSinCancelar"/>), una lectura a la
/// vez, y solo con «Configuración de la tienda». Eleventa es una lectura de mentiras.
/// </summary>
public sealed class EnsayoDelCatalogoTests
{
    private static readonly (string, string)[] Piloto =
    [
        ("Eleventa:Activo", "true"), ("Eleventa:Escribir", "true"), ("Eleventa:CatalogoDesdeElPos", "true"), ("Eleventa:Servidor", "127.0.0.1"),
        ("Eleventa:Puerto", "1"), ("Eleventa:Base", @"C:\eleventa\PDVDATA.FDB"), ("Eleventa:Clave", "x"), ("Eleventa:Caja", "4"), ("Eleventa:Cajero", "7"),
        ("Eleventa:SegundosMaximos", "30"), ("Eleventa:SegundosEntreEnvios", "3600"), ("Eleventa:Minutos", "600"), ("Eleventa:RespaldoObligatorio", "false"),
    ];

    private static async Task<T> Leer<T>(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        return (await r.Content.ReadFromJsonAsync<T>())!;
    }

    [Fact]
    public async Task Cortar_la_peticion_no_cancela_la_lectura_y_se_lee_una_a_la_vez()
    {
        var tokens = new ConcurrentBag<CancellationToken>();
        var lecturas = 0;
        var soltar = new TaskCompletionSource();
        async Task<DatosEleventa> Eleventa(ServidorEleventa _, CancellationToken ct)
        {
            tokens.Add(ct);
            Interlocked.Increment(ref lecturas);
            await soltar.Task;
            return new DatosEleventa();
        }
        await using var servicio = await ServicioDePrueba.CrearAsync(s => s.AddSingleton(new EnsayoEnVivo(TimeProvider.System) { Leer = Eleventa }), Piloto);
        var http = servicio.Fabrica.CreateClient();
        var caja = (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single();
        var dueno = await Leer<SesionDto>(await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("dueno", "3333")));
        var ruta = $"api/cajas/{caja.Id}/configuracion/catalogo/ensayo?usuarioId={dueno.UsuarioId}";

        // Se pide y se corta (se cerró la ventana, se cayó la red de esa caja) mientras se lee eleventa.
        using var corta = new CancellationTokenSource();
        var cortada = http.GetAsync(ruta, corta.Token);
        var limite = DateTime.UtcNow.AddSeconds(30);
        while (Volatile.Read(ref lecturas) == 0 && DateTime.UtcNow < limite)
            await Task.Delay(50);
        await corta.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cortada);

        // Otra mientras esa lectura sigue: se une a ella, no lee otra vez.
        var segunda = http.GetAsync(ruta);
        await Task.Delay(500);
        Assert.Equal(1, Volatile.Read(ref lecturas));
        soltar.SetResult();
        Assert.Null((await Leer<EnsayoDelCatalogoDto>(await segunda)).Error);

        // A Firebird nunca le llegó un token que se pueda cancelar, y el servicio sigue contestando.
        Assert.All(tokens, t => Assert.False(t.CanBeCanceled));
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync("api/cajas")).StatusCode);
    }

    [Fact]
    public async Task Solo_con_configuracion_de_la_tienda()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync(
            s => s.AddSingleton(new EnsayoEnVivo(TimeProvider.System) { Leer = (_, _) => Task.FromResult(new DatosEleventa()) }), Piloto);
        var http = servicio.Fabrica.CreateClient();
        var caja = (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single();
        var cajero = await Leer<SesionDto>(await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("cajero", "1111")));

        Assert.Equal(HttpStatusCode.Forbidden, (await http.GetAsync($"api/cajas/{caja.Id}/configuracion/catalogo/ensayo?usuarioId={cajero.UsuarioId}")).StatusCode);
    }

    [Fact]
    public async Task Un_ensayo_vale_quince_minutos_y_una_lectura_colgada_se_deja_a_los_cinco()
    {
        var reloj = new RelojDePrueba(new DateTime(2026, 12, 5, 18, 0, 0, DateTimeKind.Utc));
        var lecturas = 0;
        var colgada = new TaskCompletionSource<DatosEleventa>();
        var enVivo = new EnsayoEnVivo(reloj)
        {
            Leer = (_, _) =>
            {
                Interlocked.Increment(ref lecturas);
                return colgada.Task;
            },
        };
        var servidor = new ServidorEleventa("127.0.0.1", @"C:\eleventa\PDVDATA.FDB", "SYSDBA", "x", 1);

        // La vigencia, con el reloj de la prueba.
        Assert.False(enVivo.Reciente());
        enVivo.Leido();
        reloj.Avanzar(TimeSpan.FromMinutes(14));
        Assert.True(enVivo.Reciente());
        reloj.Avanzar(TimeSpan.FromMinutes(2));
        Assert.False(enVivo.Reciente());

        // Una lectura que no termina: quien llega antes de cinco minutos se une a ella; después, empieza otra (la colgada sigue sola).
        async Task LeerAsync()
        {
            await Assert.ThrowsAsync<TimeoutException>(() => enVivo.LeerAsync(servidor, TimeSpan.FromMilliseconds(100), CancellationToken.None));
            var limite = DateTime.UtcNow.AddSeconds(10);
            while (Volatile.Read(ref lecturas) == 0 && DateTime.UtcNow < limite)
                await Task.Delay(20);
        }
        await LeerAsync();
        reloj.Avanzar(TimeSpan.FromMinutes(4));
        await LeerAsync();
        Assert.Equal(1, Volatile.Read(ref lecturas));
        reloj.Avanzar(TimeSpan.FromMinutes(2));
        await Assert.ThrowsAsync<TimeoutException>(() => enVivo.LeerAsync(servidor, TimeSpan.FromMilliseconds(100), CancellationToken.None));
        var hasta = DateTime.UtcNow.AddSeconds(10);
        while (Volatile.Read(ref lecturas) < 2 && DateTime.UtcNow < hasta)
            await Task.Delay(20);
        Assert.Equal(2, Volatile.Read(ref lecturas));
    }
}
