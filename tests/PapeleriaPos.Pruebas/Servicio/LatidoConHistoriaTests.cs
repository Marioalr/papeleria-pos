using System.Globalization;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Turnos;
using PapeleriaPos.Pruebas.Interfaz;
using PapeleriaPos.Servicio;
using PapeleriaPos.Servicio.Telegram;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// El latido con historia (auditoría 2, 2G; docs/propuestas/sesion-y-tls.md, la marca de 15 minutos por la bandeja): el servicio recuerda en
/// memoria los tramos en que cada caja latió con la red buena y algo en la bandeja, con el reloj de la caja. Los latidos a menos de 30 s van
/// juntos; uno que no cuenta (en red lenta, con la bandeja vacía o con un reloj a más de un día del de la caja principal) corta el tramo; se
/// recuerda un día y a lo más 1000 tramos por caja. Solo cuenta el de una caja de ahora, de sí misma (su llave o esta misma PC) y no por el
/// HTTP de la red, y solo si dice su reloj. La caja lo manda con su reloj, lo que tiene por subir y, si la red no está buena, con «lenta».
/// </summary>
public sealed class LatidoConHistoriaTests : IAsyncLifetime
{
    private static readonly DateTime Inicio = new(2026, 12, 7, 17, 0, 0, DateTimeKind.Utc);

    /// <summary>El reloj de la caja principal: a la hora en que empiezan los latidos de las pruebas.</summary>
    private readonly RelojDePrueba _reloj = new(Inicio);
    private readonly string _baseLocal = Path.Combine(Path.GetTempPath(), $"caja-latido-{Guid.NewGuid():N}.db");
    private ServicioDePrueba _servicio = null!;
    private WebApplicationFactory<Program> _red = null!;
    private Guid _sucursal;

    public async Task InitializeAsync()
    {
        _servicio = await ServicioDePrueba.CrearAsync(s => _reloj.UsarEnElServicio(s));
        _red = _servicio.ConDirecciones();
        await using var db = _servicio.Base();
        _sucursal = (await db.Sucursales.FirstAsync()).Id;
    }

    public async Task DisposeAsync()
    {
        await _servicio.DisposeAsync();
        ArchivosDePrueba.BorrarBase(_baseLocal);
    }

    private static DateTime A(int segundos) => Inicio.AddSeconds(segundos);

    private static PresenciaCajas.Tramo Tramo(int desde, int hasta) => new(A(desde), A(hasta));

    [Fact]
    public void Los_latidos_a_menos_de_30_segundos_van_en_un_tramo_y_uno_que_no_cuenta_lo_corta()
    {
        var presencia = new PresenciaCajas();
        var caja = Guid.NewGuid();
        foreach (var s in new[] { 0, 5, 10, 40 })
            presencia.Latio(caja, A(s), porLaBandeja: true);
        presencia.Latio(caja, A(45), porLaBandeja: false);
        presencia.Latio(caja, A(50), porLaBandeja: true);
        presencia.Latio(caja, A(55), porLaBandeja: true);

        Assert.Equal([Tramo(0, 10), Tramo(40, 40), Tramo(50, 55)], presencia.Tramos(caja));
        Assert.Empty(presencia.Tramos(Guid.NewGuid()));

        // Uno que llega tarde, entre los dos primeros, los junta.
        presencia.Latio(caja, A(25), porLaBandeja: true);
        Assert.Equal([Tramo(0, 40), Tramo(50, 55)], presencia.Tramos(caja));
    }

    [Fact]
    public void Se_recuerda_un_dia_y_a_lo_mas_1000_tramos_por_caja()
    {
        var presencia = new PresenciaCajas();
        var caja = Guid.NewGuid();
        presencia.Latio(caja, A(0), porLaBandeja: true);
        presencia.Latio(caja, Inicio + PresenciaCajas.Historia + TimeSpan.FromMinutes(1), porLaBandeja: true);
        Assert.Equal([new PresenciaCajas.Tramo(Inicio + PresenciaCajas.Historia + TimeSpan.FromMinutes(1), Inicio + PresenciaCajas.Historia + TimeSpan.FromMinutes(1))],
            presencia.Tramos(caja));

        var otra = Guid.NewGuid();
        for (var i = 0; i < PresenciaCajas.TramosPorCaja + 100; i++)
            presencia.Latio(otra, A(i * 31), porLaBandeja: true);
        var tramos = presencia.Tramos(otra);
        Assert.Equal(PresenciaCajas.TramosPorCaja, tramos.Count);
        Assert.Equal(A((PresenciaCajas.TramosPorCaja + 99) * 31), tramos[^1].DesdeUtc);
        Assert.Equal(A(100 * 31), tramos[0].DesdeUtc);
    }

    private static async Task<T> Leer<T>(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        return (await r.Content.ReadFromJsonAsync<T>())!;
    }

    private static string Reloj(DateTime utc) => Uri.EscapeDataString(utc.ToString("O", CultureInfo.InvariantCulture));

    /// <summary>Un latido, de ordinario con algo en la bandeja (<paramref name="porSubir"/>).</summary>
    private static async Task LatirAsync(HttpClient http, Guid caja, DateTime? reloj, bool lenta = false, int porSubir = 1, int conError = 0) =>
        Assert.True((await http.GetAsync($"api/estado?caja={caja}&porSubir={porSubir}&conError={conError}" + (reloj is { } r ? $"&reloj={Reloj(r)}" : "")
            + (lenta ? "&lenta=1" : ""))).IsSuccessStatusCode);

    /// <summary>
    /// Cuenta el latido de una caja de ahora con su propia llave por TLS (y el de la principal desde su misma PC); no el que dice ser de otra
    /// caja, ni el que llega sin llave desde otra PC, ni el de una caja de antes por el HTTP de la red, ni el que no dice su reloj. Con
    /// «lenta» no cuenta y el siguiente empieza otro tramo; con la bandeja vacía, igual, aunque tenga algo que no pudo subir (eso no la saca
    /// de en línea).
    /// </summary>
    [Fact]
    public async Task Solo_cuenta_el_latido_de_la_caja_misma_por_TLS_con_su_reloj()
    {
        var presencia = _red.Services.GetRequiredService<PresenciaCajas>();
        var q = await Leer<AltaCajaDto>(await _red.DesdeEstaPc().PostAsJsonAsync("api/alta?tipo=caja",
            new SolicitudAltaCaja("dueno", "3333", _sucursal, null, "Caja Q", "Q", "PC-Q")));
        var r = await Leer<AltaCajaDto>(await _red.DesdeEstaPc().PostAsJsonAsync("api/alta?tipo=caja",
            new SolicitudAltaCaja("dueno", "3333", _sucursal, null, "Caja R", "R", "PC-R")));
        var principal = (await _red.DesdeEstaPc().GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.First(c => c.Serie == "");
        var dePrincipal = await Leer<AltaCajaDto>(await _red.DesdeEstaPc().PostAsJsonAsync("api/alta?tipo=caja",
            new SolicitudAltaCaja("dueno", "3333", _sucursal, principal.Id, null, null, "PC-PRINCIPAL")));
        var (deAntes, llaveDeAntes) = await CajaConLlaveDeAntesAsync();

        await LatirAsync(_red.PorTls(q.Llave), q.Caja.Id, A(0));
        await LatirAsync(_red.PorTls(q.Llave), r.Caja.Id, A(0));
        await LatirAsync(_red.PorTls(), r.Caja.Id, A(0));
        await LatirAsync(_red.PorHttpDeLaRed(llaveDeAntes), deAntes, A(0));
        await LatirAsync(_red.DesdeEstaPc(dePrincipal.Llave), principal.Id, A(0));
        await LatirAsync(_red.PorTls(q.Llave), q.Caja.Id, null);

        Assert.Equal([Tramo(0, 0)], presencia.Tramos(q.Caja.Id));
        Assert.Empty(presencia.Tramos(r.Caja.Id));
        Assert.Empty(presencia.Tramos(deAntes));
        Assert.Equal([Tramo(0, 0)], presencia.Tramos(principal.Id));

        await LatirAsync(_red.PorTls(q.Llave), q.Caja.Id, A(5), lenta: true);
        await LatirAsync(_red.PorTls(q.Llave), q.Caja.Id, A(10));
        await LatirAsync(_red.PorTls(q.Llave), q.Caja.Id, A(15));
        Assert.Equal([Tramo(0, 0), Tramo(10, 15)], presencia.Tramos(q.Caja.Id));

        await LatirAsync(_red.PorTls(q.Llave), q.Caja.Id, A(20), porSubir: 0);
        await LatirAsync(_red.PorTls(q.Llave), q.Caja.Id, A(25));
        await LatirAsync(_red.PorTls(q.Llave), q.Caja.Id, A(30), porSubir: 0, conError: 2);
        await LatirAsync(_red.PorTls(q.Llave), q.Caja.Id, A(35), porSubir: 3);
        await LatirAsync(_red.PorTls(q.Llave), q.Caja.Id, A(40), porSubir: 2, conError: 2);
        Assert.Equal([Tramo(0, 0), Tramo(10, 15), Tramo(25, 25), Tramo(35, 40)], presencia.Tramos(q.Caja.Id));
    }

    /// <summary>
    /// Un latido con el reloj de la caja a más de un día del de la caja principal, adelantado o atrasado, no cuenta y corta el tramo: si
    /// contara, dejaría un tramo en el futuro, y lo de hoy se olvidaría como si fuera de hace más de un día. A un día justo, cuenta.
    /// </summary>
    [Fact]
    public async Task Un_reloj_a_mas_de_un_dia_no_cuenta_y_no_hace_olvidar_lo_de_hoy()
    {
        var presencia = _red.Services.GetRequiredService<PresenciaCajas>();
        var q = await Leer<AltaCajaDto>(await _red.DesdeEstaPc().PostAsJsonAsync("api/alta?tipo=caja",
            new SolicitudAltaCaja("dueno", "3333", _sucursal, null, "Caja Q", "Q", "PC-Q")));
        var http = _red.PorTls(q.Llave);
        var unDia = PresenciaCajas.RelojLejos;

        await LatirAsync(http, q.Caja.Id, A(0));
        await LatirAsync(http, q.Caja.Id, A(5));
        await LatirAsync(http, q.Caja.Id, Inicio + unDia + TimeSpan.FromSeconds(1));
        await LatirAsync(http, q.Caja.Id, Inicio - unDia - TimeSpan.FromSeconds(1));
        await LatirAsync(http, q.Caja.Id, A(10));
        Assert.Equal([Tramo(0, 5), Tramo(10, 10)], presencia.Tramos(q.Caja.Id));

        var otra = await Leer<AltaCajaDto>(await _red.DesdeEstaPc().PostAsJsonAsync("api/alta?tipo=caja",
            new SolicitudAltaCaja("dueno", "3333", _sucursal, null, "Caja R", "R", "PC-R")));
        await LatirAsync(_red.PorTls(otra.Llave), otra.Caja.Id, Inicio - unDia);
        Assert.Equal([new PresenciaCajas.Tramo(Inicio - unDia, Inicio - unDia)], presencia.Tramos(otra.Caja.Id));
    }

    /// <summary>Una caja nueva de otra PC con una llave de la forma de antes (como en <see cref="LlaveNuevaTests"/>).</summary>
    private async Task<(Guid Caja, string Llave)> CajaConLlaveDeAntesAsync()
    {
        await using var db = _servicio.Base();
        var caja = new Caja { SucursalId = _sucursal, Nombre = "Caja de antes", Serie = "D" };
        db.Cajas.Add(caja);
        var llave = caja.DarDeAlta("PC-PRUEBA-D", DateTime.UtcNow, TipoEquipo.Caja);
        await db.SaveChangesAsync();
        await db.Cajas.Where(c => c.Id == caja.Id).ExecuteUpdateAsync(c => c.SetProperty(x => x.LlaveHuella, LlaveCaja.HuellaDeAntes(llave)));
        return (caja.Id, llave);
    }

    /// <summary>
    /// La caja manda en su latido su reloj (en UTC) y, mientras la red no está buena (lenta, o no contestó a tiempo), «lenta»: con la red
    /// buena, no.
    /// </summary>
    [Fact]
    public async Task La_caja_late_con_su_reloj_y_dice_lenta_mientras_la_red_no_esta_buena()
    {
        var caja = (await _servicio.Fabrica.CreateClient().GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single(c => c.Serie == "");
        var reloj = new RelojDePrueba(Inicio);
        var red = new RedDePrueba(_servicio.Fabrica.Server.CreateHandler());
        var lento = false;
        red.RetrasoDe = ruta => lento && ruta.StartsWith("/api/estado", StringComparison.Ordinal) ? TimeSpan.FromMilliseconds(400) : TimeSpan.Zero;
        var contingencia = new Contingencia(new AlmacenLocal(_baseLocal), new HttpClient(red), new ConexionCaja { Servicio = new Uri("http://localhost/"), CajaId = caja.Id },
            reloj, reglas: new ReglasDeLaRed(TimeSpan.FromMilliseconds(100), TimeSpan.FromMilliseconds(300), 1, 3, TimeSpan.Zero));
        List<string> Latidos() => [.. red.Pedidas.Where(p => p.StartsWith("/api/estado", StringComparison.Ordinal))];

        await contingencia.LatidoAsync();
        Assert.Equal(EstadoRed.Buena, contingencia.EstadoDeLaRed);
        var buena = Assert.Single(Latidos());
        Assert.EndsWith($"&reloj={Reloj(Inicio)}", buena);

        // Se pone lenta: el latido que lo descubre salió con la red buena; los que siguen dicen «lenta».
        lento = true;
        reloj.Avanzar(TimeSpan.FromSeconds(5));
        await contingencia.LatidoAsync();
        Assert.Equal(EstadoRed.Lenta, contingencia.EstadoDeLaRed);
        reloj.Avanzar(TimeSpan.FromSeconds(5));
        await contingencia.LatidoAsync();
        Assert.EndsWith($"&reloj={Reloj(A(10))}&lenta=1", Latidos()[^1]);

        // Sin contestar (caída), el siguiente que sale también lo dice.
        lento = false;
        red.Caida = true;
        await contingencia.LatidoAsync();
        Assert.Equal(EstadoRed.Caida, contingencia.EstadoDeLaRed);
        red.Caida = false;
        reloj.Avanzar(TimeSpan.FromSeconds(5));
        await contingencia.LatidoAsync();
        Assert.EndsWith($"&reloj={Reloj(A(15))}&lenta=1", Latidos()[^1]);
        contingencia.Cerrar();
    }
}
