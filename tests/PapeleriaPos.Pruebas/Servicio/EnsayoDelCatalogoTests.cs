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
}
