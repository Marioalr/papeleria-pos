using System.Collections;
using System.Net.Http.Json;
using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using PapeleriaPos.Impresiones;
using PapeleriaPos.Impresiones.Servicio;
using PapeleriaPos.Impresiones.Contratos;
using PapeleriaPos.Nucleo.Contratos;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// Una foto lenta (A3, 2026-12-09): la hoja sale después de que se cerró la cuenta, y la vigilancia de la impresora se la acredita. Con el
/// servicio de verdad, su reloj y una impresora de prueba. Nombres y números inventados.
/// </summary>
public sealed class CuentaTardiaApiTests(ServicioConImpresora servicio) : IClassFixture<ServicioConImpresora>
{
    private static async Task<T> Leer<T>(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        return (await r.Content.ReadFromJsonAsync<T>())!;
    }

    private static TrabajoMedidoDto Trabajo(CajaDto caja, string documento, int paginas, DateTime enviadoUtc) =>
        new(Guid.NewGuid(), caja.Id, null, "PC-PRUEBA", "Cola de prueba", 9, documento, "cajero", enviadoUtc.AddSeconds(20), EstadoTrabajo.Impreso,
            new AjustesTrabajoDto("Photo", "Plain", "NorthAmericaLetter", 215.9, 279.4, true, false, 1, 1, true),
            Enumerable.Range(0, paginas).Select(_ => new CoberturaPaginaDto(0.2, 0.2, 0.2, 0.1, 0.05, 50, false)).ToList(), true, null, null, enviadoUtc);

    [Fact]
    public async Task La_hoja_que_sale_tarde_se_acredita_y_vuelve_el_costo()
    {
        var http = servicio.Fabrica.CreateClient();
        var caja = (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single();
        var cajero = await Leer<SesionDto>(await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("cajero", "1111")));
        var dueno = await Leer<SesionDto>(await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("dueno", "3333")));
        await Leer<EstadoImpresoraDto>(await http.PutAsJsonAsync($"api/sucursales/{caja.SucursalId}/impresora",
            new SolicitudConfiguracionImpresora(dueno.UsuarioId, new ConfiguracionImpresoraDto("impresora-de-prueba", 10, 5))));
        async Task LeerImpresora() => await Leer<EstadoImpresoraDto>(await http.PostAsync($"api/sucursales/{caja.SucursalId}/impresora/leer", null));
        async Task<ImpresionPorCobrarDto> Leida(Guid id) => (await http.GetFromJsonAsync<List<ImpresionPorCobrarDto>>(
            $"api/sucursales/{caja.SucursalId}/impresiones/por-cobrar?usuarioId={cajero.UsuarioId}"))!.Single(t => t.Id == id);
        var contador = servicio.Impresora.Estado.LifeCount!.Value;
        await LeerImpresora();

        // Una foto: Windows terminó de mandarla, y la hoja todavía no sale cuando llega la primera lectura.
        servicio.Reloj.Avanzar(TimeSpan.FromMinutes(3));
        var foto = Trabajo(caja, "Foto lenta de prueba.jpg", 1, servicio.Reloj.AhoraUtc);
        await Leer<object>(await http.PostAsJsonAsync("api/impresiones", foto));
        var completa = await Leida(foto.Id);
        servicio.Reloj.Avanzar(TimeSpan.FromSeconds(90));
        await LeerImpresora();
        var corta = await Leida(foto.Id);
        Assert.Equal(0, corta.CarasContadas);

        // Sale la hoja: la siguiente lectura la acredita.
        servicio.Impresora.Estado = servicio.Impresora.Estado with { LifeCount = contador + 1 };
        servicio.Reloj.Avanzar(TimeSpan.FromSeconds(30));
        await LeerImpresora();
        var tarde = await Leida(foto.Id);

        Assert.Equal(1, tarde.CarasContadas);
        Assert.Equal(completa.PrecioCentavos, tarde.PrecioCentavos);
        Assert.Null(tarde.PrecioSoloLoQueSalioCentavos);
        Assert.Equal(completa.Costo, tarde.Costo);
    }
}

/// <summary>Lo de cada prueba de la cuenta tardía con el servicio: la caja, quién cobra, leer la impresora y lo por cobrar.</summary>
internal sealed record CuentaTardiaEnElServicio(ServicioConImpresora Servicio, HttpClient Http, CajaDto Caja, SesionDto Cajero)
{
    public static async Task<CuentaTardiaEnElServicio> AbrirAsync(ServicioConImpresora servicio)
    {
        var http = servicio.Fabrica.CreateClient();
        var caja = (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single();
        var cajero = await Leer<SesionDto>(await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("cajero", "1111")));
        var dueno = await Leer<SesionDto>(await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("dueno", "3333")));
        await Leer<EstadoImpresoraDto>(await http.PutAsJsonAsync($"api/sucursales/{caja.SucursalId}/impresora",
            new SolicitudConfiguracionImpresora(dueno.UsuarioId, new ConfiguracionImpresoraDto("impresora-de-prueba", 10, 5))));
        var abierta = new CuentaTardiaEnElServicio(servicio, http, caja, cajero);
        await abierta.LeerImpresoraAsync();
        return abierta;
    }

    public static async Task<T> Leer<T>(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        return (await r.Content.ReadFromJsonAsync<T>())!;
    }

    public async Task LeerImpresoraAsync() => await Leer<EstadoImpresoraDto>(await Http.PostAsync($"api/sucursales/{Caja.SucursalId}/impresora/leer", null));

    public async Task<ImpresionPorCobrarDto> LeidaAsync(Guid id) => (await Http.GetFromJsonAsync<List<ImpresionPorCobrarDto>>(
        $"api/sucursales/{Caja.SucursalId}/impresiones/por-cobrar?usuarioId={Cajero.UsuarioId}"))!.Single(t => t.Id == id);

    /// <summary>Una foto de una cara que se manda ahora y queda «0 de 1» en la lectura de los 90 s (su hoja todavía no sale).</summary>
    public async Task<Guid> FotoCortaAsync(string documento)
    {
        var id = await MandarFotoAsync(documento);
        Servicio.Reloj.Avanzar(TimeSpan.FromSeconds(90));
        await LeerImpresoraAsync();
        Assert.Equal(0, (await LeidaAsync(id)).CarasContadas);
        return id;
    }

    /// <summary>Una foto de una cara que se manda ahora.</summary>
    public async Task<Guid> MandarFotoAsync(string documento)
    {
        var foto = new TrabajoMedidoDto(Guid.NewGuid(), Caja.Id, null, "PC-PRUEBA", "Cola de prueba", 9, documento, "cajero",
            Servicio.Reloj.AhoraUtc.AddSeconds(20), EstadoTrabajo.Impreso, new AjustesTrabajoDto("Photo", "Plain", "NorthAmericaLetter", 215.9, 279.4, true,
                false, 1, 1, true), [new CoberturaPaginaDto(0.2, 0.2, 0.2, 0.1, 0.05, 50, false)], true, null, null, Servicio.Reloj.AhoraUtc);
        await Leer<object>(await Http.PostAsJsonAsync("api/impresiones", foto));
        return foto.Id;
    }

    /// <summary>Cuándo es la siguiente lectura «pronto» de la única impresora (el estado de la vigilancia es privado).</summary>
    public DateTime? SiguientePronto()
    {
        var vigilancia = Servicio.Fabrica.Services.GetRequiredService<VigilanciaImpresora>();
        var estados = (IDictionary)typeof(VigilanciaImpresora).GetField("_impresoras", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(vigilancia)!;
        var estado = estados.Values.Cast<object>().Single();
        return (DateTime?)estado.GetType().GetField("SiguientePronto")!.GetValue(estado);
    }
}

/// <summary>
/// Revisión del #401 (R2): en una impresora que da su contador de copias (la WF-6590), una copia del panel nunca se le acredita a un corto,
/// aunque todavía no exista su trabajo «Copias» (lo crean las tarjetas después). Lo que sube aparte de las copias, sí.
/// </summary>
public sealed class CuentaTardiaConCopiasApiTests(ServicioConImpresora servicio) : IClassFixture<ServicioConImpresora>
{
    [Fact]
    public async Task Una_copia_del_panel_no_se_le_acredita_al_corto_y_la_hoja_tardia_si()
    {
        servicio.Impresora.Estado = servicio.Impresora.Estado with { CopyCount = 50, CopyColorCount = 10 };
        var t = await CuentaTardiaEnElServicio.AbrirAsync(servicio);
        servicio.Reloj.Avanzar(TimeSpan.FromMinutes(3));
        var foto = await t.FotoCortaAsync("Foto con copia de prueba.jpg");

        // Una copia en el panel: sube el contador y el de copias.
        var antes = servicio.Impresora.Estado;
        servicio.Impresora.Estado = antes with { LifeCount = antes.LifeCount + 1, MonoCount = antes.MonoCount + 1, CopyCount = antes.CopyCount + 1 };
        servicio.Reloj.Avanzar(TimeSpan.FromSeconds(30));
        await t.LeerImpresoraAsync();
        Assert.Equal(0, (await t.LeidaAsync(foto)).CarasContadas);

        // Sale la hoja de la foto: solo sube el contador.
        servicio.Impresora.Estado = servicio.Impresora.Estado with { LifeCount = servicio.Impresora.Estado.LifeCount + 1,
            ColorCount = servicio.Impresora.Estado.ColorCount + 1 };
        servicio.Reloj.Avanzar(TimeSpan.FromSeconds(30));
        await t.LeerImpresoraAsync();
        Assert.Equal(1, (await t.LeidaAsync(foto)).CarasContadas);
    }
}

/// <summary>
/// Revisión del #401 (R3): con un corto pendiente, la vigilancia lee cada 30 s; un trabajo nuevo que abre lote tiene sus 90 s de siempre
/// (si no, su lote se cerraba a los 50 s, antes de que saliera su hoja).
/// </summary>
public sealed class CuentaTardiaLoteNuevoApiTests(ServicioConImpresora servicio) : IClassFixture<ServicioConImpresora>
{
    [Fact]
    public async Task Un_lote_nuevo_tiene_sus_90_s_aunque_haya_un_corto_pendiente()
    {
        var t = await CuentaTardiaEnElServicio.AbrirAsync(servicio);
        servicio.Reloj.Avanzar(TimeSpan.FromMinutes(3));
        await t.FotoCortaAsync("Foto atorada de prueba.jpg");
        // El corto pide la siguiente lectura en 30 s.
        Assert.Equal(servicio.Reloj.AhoraUtc.AddSeconds(30), t.SiguientePronto());

        // A los 10 s se manda otra: su lote abre, y la lectura del corto (que tocaba en 20 s) se cambia por la de sus 90 s.
        servicio.Reloj.Avanzar(TimeSpan.FromSeconds(10));
        await t.MandarFotoAsync("Otra foto de prueba.jpg");
        Assert.Equal(servicio.Reloj.AhoraUtc.AddSeconds(90), t.SiguientePronto());
    }
}
