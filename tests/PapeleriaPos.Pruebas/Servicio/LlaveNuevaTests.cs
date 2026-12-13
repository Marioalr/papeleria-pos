using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PapeleriaPos.Nucleo.Avisos;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Turnos;
using PapeleriaPos.Servicio;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// Lo que ya viajó en claro (auditoría 2, A6-12; docs/propuestas/sesion-y-tls.md, decisión 2): el alta dice el tipo de equipo, cada equipo
/// estrena llave por TLS en dos pasos que aguantan un corte, y una llave reemplazada que vuelve a llegar se avisa.
/// </summary>
public sealed class LlaveNuevaTests : IAsyncLifetime
{
    private ServicioDePrueba _servicio = null!;

    public async Task InitializeAsync() => _servicio = await ServicioDePrueba.CrearAsync();

    public Task DisposeAsync() => _servicio.DisposeAsync();

    private static async Task<T> Leer<T>(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        return (await r.Content.ReadFromJsonAsync<T>())!;
    }

    private static async Task<string?> CodigoAsync(HttpResponseMessage r) => (await r.Content.ReadFromJsonAsync<ErrorDto>())?.Codigo;

    /// <summary>Una caja nueva de otra PC (no la principal, sin turnos ni impresora) con una llave de la forma de antes.</summary>
    private async Task<(Guid Caja, string Llave)> CajaConLlaveDeAntesAsync(string nombre = "Caja de prueba", string serie = "Q")
    {
        await using var db = _servicio.Base();
        var caja = new Caja { SucursalId = (await db.Sucursales.FirstAsync()).Id, Nombre = nombre, Serie = serie };
        db.Cajas.Add(caja);
        var llave = caja.DarDeAlta("PC-PRUEBA-" + serie, DateTime.UtcNow, TipoEquipo.Caja);
        await db.SaveChangesAsync();
        await db.Cajas.Where(c => c.Id == caja.Id).ExecuteUpdateAsync(c => c.SetProperty(x => x.LlaveHuella, LlaveCaja.HuellaDeAntes(llave)));
        return (caja.Id, llave);
    }

    private async Task<string?> HuellaAsync(Guid caja)
    {
        await using var db = _servicio.Base();
        return await db.Cajas.Where(c => c.Id == caja).Select(c => c.LlaveHuella).SingleAsync();
    }

    /// <summary>Los dos pasos por TLS: la huella sin tipo de la nueva con la de antes, y confirmar con la nueva.</summary>
    private static async Task<LlaveEstrenadaDto> EstrenarAsync(WebApplicationFactory<Program> red, Guid caja, string deAntes, string nueva)
    {
        var paso1 = await red.PorTls(deAntes).PostAsJsonAsync(RutasDeLaRedCifrada.LlaveNueva(caja), new SolicitudLlaveNueva(LlaveCaja.HuellaSinTipo(nueva)));
        Assert.Equal(HttpStatusCode.Accepted, paso1.StatusCode);
        return await Leer<LlaveEstrenadaDto>(await red.PorTls(nueva).PostAsync(RutasDeLaRedCifrada.ConfirmarLlaveNueva(caja), null));
    }

    [Fact]
    public async Task El_alta_dice_el_tipo_y_sin_el_se_rechaza()
    {
        await using var db = _servicio.Base();
        var sucursal = (await db.Sucursales.FirstAsync()).Id;
        var red = _servicio.ConDirecciones();
        var http = red.DesdeEstaPc();

        var sinTipo = await http.PostAsJsonAsync("api/alta", new SolicitudAltaCaja("dueno", "3333", sucursal, null, "Caja del alta", "R", "PC-R"));
        Assert.Equal(HttpStatusCode.BadRequest, sinTipo.StatusCode);
        Assert.Equal(ApiCajas.CodigoActualizaEsteEquipo, await CodigoAsync(sinTipo));

        var celular = await Leer<AltaCajaDto>(await http.PostAsJsonAsync("api/alta?tipo=celular",
            new SolicitudAltaCaja("dueno", "3333", sucursal, null, "Celular del alta", "CEL", "Celular")));
        var caja = await Leer<AltaCajaDto>(await http.PostAsJsonAsync("api/alta?tipo=caja",
            new SolicitudAltaCaja("dueno", "3333", sucursal, null, "Caja del alta", "R", "PC-R")));

        Assert.Equal(LlaveCaja.Huella(celular.Llave, TipoEquipo.Celular), await HuellaAsync(celular.Caja.Id));
        Assert.Equal(LlaveCaja.Huella(caja.Llave, TipoEquipo.Caja), await HuellaAsync(caja.Caja.Id));
    }

    [Fact]
    public async Task Estrenar_la_llave_en_dos_pasos_deja_la_nueva_y_la_de_antes_ya_no_sirve()
    {
        var (caja, deAntes) = await CajaConLlaveDeAntesAsync();
        var red = _servicio.ConDirecciones();
        var nueva = LlaveCaja.Nueva();

        // Antes de confirmar, la de antes sigue (por el HTTP de la red, como una caja vieja) y la nueva todavía no.
        var paso1 = await red.PorTls(deAntes).PostAsJsonAsync(RutasDeLaRedCifrada.LlaveNueva(caja), new SolicitudLlaveNueva(LlaveCaja.HuellaSinTipo(nueva)));
        Assert.Equal(HttpStatusCode.Accepted, paso1.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await red.PorHttpDeLaRed(deAntes).GetAsync("api/cajas")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await red.PorTls(nueva).GetAsync("api/cajas")).StatusCode);

        var estrenada = await Leer<LlaveEstrenadaDto>(await red.PorTls(nueva).PostAsync(RutasDeLaRedCifrada.ConfirmarLlaveNueva(caja), null));

        Assert.Equal(LlaveCaja.Huella(nueva, estrenada.Tipo), await HuellaAsync(caja));
        Assert.Equal(HttpStatusCode.OK, (await red.PorTls(nueva).GetAsync("api/cajas")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await red.PorTls(deAntes).GetAsync("api/cajas")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await red.PorHttpDeLaRed(deAntes).GetAsync("api/cajas")).StatusCode);
        await using var db = _servicio.Base();
        Assert.Contains(await db.Bitacora.Where(b => b.CajaId == caja).Select(b => b.Detalle).ToListAsync(), d => d.Contains("estrenó su llave", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Cortado_antes_del_segundo_paso_la_de_antes_sigue_y_otra_llave_no_confirma()
    {
        var (caja, deAntes) = await CajaConLlaveDeAntesAsync();
        var red = _servicio.ConDirecciones();
        var nueva = LlaveCaja.Nueva();
        await red.PorTls(deAntes).PostAsJsonAsync(RutasDeLaRedCifrada.LlaveNueva(caja), new SolicitudLlaveNueva(LlaveCaja.HuellaSinTipo(nueva)));

        var otra = await red.PorTls(LlaveCaja.Nueva()).PostAsync(RutasDeLaRedCifrada.ConfirmarLlaveNueva(caja), null);

        Assert.Equal(HttpStatusCode.Conflict, otra.StatusCode);
        Assert.Equal(LlaveCaja.HuellaDeAntes(deAntes), await HuellaAsync(caja));
        Assert.Equal(HttpStatusCode.OK, (await red.PorHttpDeLaRed(deAntes).GetAsync("api/cajas")).StatusCode);
    }

    [Fact]
    public async Task Con_el_servicio_reiniciado_entre_los_dos_pasos_vuelve_a_empezar()
    {
        var (caja, deAntes) = await CajaConLlaveDeAntesAsync();
        var nueva = LlaveCaja.Nueva();
        await using (var antes = _servicio.ConDirecciones())
            Assert.Equal(HttpStatusCode.Accepted, (await antes.PorTls(deAntes).PostAsJsonAsync(RutasDeLaRedCifrada.LlaveNueva(caja),
                new SolicitudLlaveNueva(LlaveCaja.HuellaSinTipo(nueva)))).StatusCode);

        // Otro servidor sobre la misma base: lo pendiente estaba en la memoria del de antes.
        var despues = _servicio.ConDirecciones();
        var confirmar = await despues.PorTls(nueva).PostAsync(RutasDeLaRedCifrada.ConfirmarLlaveNueva(caja), null);

        Assert.Equal(HttpStatusCode.Conflict, confirmar.StatusCode);
        Assert.Equal("sin-llave-por-estrenar", await CodigoAsync(confirmar));
        Assert.Equal(LlaveCaja.Huella(nueva, (await EstrenarAsync(despues, caja, deAntes, nueva)).Tipo), await HuellaAsync(caja));
    }

    [Fact]
    public async Task Por_tls_una_llave_de_antes_solo_sirve_para_estrenar_y_por_el_http_de_la_red_no_se_estrena()
    {
        var (caja, deAntes) = await CajaConLlaveDeAntesAsync();
        var red = _servicio.ConDirecciones();

        var porTls = await red.PorTls(deAntes).GetAsync("api/cajas");
        Assert.Equal(HttpStatusCode.Unauthorized, porTls.StatusCode);
        Assert.Equal(SeguridadCajas.CodigoEstrenaTuLlave, await CodigoAsync(porTls));

        var porHttp = await red.PorHttpDeLaRed(deAntes).PostAsJsonAsync(RutasDeLaRedCifrada.LlaveNueva(caja), new SolicitudLlaveNueva(LlaveCaja.HuellaSinTipo(LlaveCaja.Nueva())));
        Assert.Equal(HttpStatusCode.Forbidden, porHttp.StatusCode);
        Assert.Equal(ApiLlavesDeLosEquipos.SoloCifrado, await CodigoAsync(porHttp));

        // Desde la misma PC sí (la ventana de la caja principal habla con su servicio por localhost).
        var nueva = LlaveCaja.Nueva();
        Assert.Equal(HttpStatusCode.Accepted, (await red.DesdeEstaPc(deAntes).PostAsJsonAsync(RutasDeLaRedCifrada.LlaveNueva(caja),
            new SolicitudLlaveNueva(LlaveCaja.HuellaSinTipo(nueva)))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await red.DesdeEstaPc(nueva).PostAsync(RutasDeLaRedCifrada.ConfirmarLlaveNueva(caja), null)).StatusCode);
    }

    [Fact]
    public async Task Una_caja_de_pc_que_nunca_abrio_turno_queda_como_celular_y_el_alta_otra_vez_la_deja_como_caja()
    {
        var (caja, deAntes) = await CajaConLlaveDeAntesAsync();
        var red = _servicio.ConDirecciones();

        var nueva = LlaveCaja.Nueva();
        var estrenada = await EstrenarAsync(red, caja, deAntes, nueva);

        Assert.Equal(TipoEquipo.Celular, estrenada.Tipo);
        var http = red.DesdeEstaPc();
        var equipos = await Leer<List<EquipoDeCajaDto>>(await red.PorTls(nueva).GetAsync(RutasDeLaRedCifrada.Equipos));
        Assert.Equal(TipoEquipo.Celular, equipos.Single(e => e.CajaId == caja).Tipo);
        Assert.False(equipos.Single(e => e.CajaId == caja).LlaveDeAntes);

        await using var db = _servicio.Base();
        var sucursal = await db.Cajas.Where(c => c.Id == caja).Select(c => c.SucursalId).SingleAsync();
        var otraVez = await Leer<AltaCajaDto>(await http.PostAsJsonAsync("api/alta?tipo=caja", new SolicitudAltaCaja("dueno", "3333", sucursal, caja, null, null, "PC-PRUEBA-Q")));
        equipos = await Leer<List<EquipoDeCajaDto>>(await red.PorTls(otraVez.Llave).GetAsync(RutasDeLaRedCifrada.Equipos));
        Assert.Equal(TipoEquipo.Caja, equipos.Single(e => e.CajaId == caja).Tipo);
        Assert.Equal(LlaveCaja.Huella(otraVez.Llave, TipoEquipo.Caja), await HuellaAsync(caja));
    }

    /// <summary>
    /// Alguien con la llave de antes estrenó primero: la del equipo de verdad ya no sirve, y cuando llega se avisa en el «!» con el nombre
    /// de la caja. El alta otra vez sobre la misma caja deja sin servir la del que se adelantó.
    /// </summary>
    [Fact]
    public async Task Si_otro_estreno_antes_la_de_antes_prende_el_aviso_y_el_alta_otra_vez_deja_sin_servir_la_del_otro()
    {
        var (caja, deAntes) = await CajaConLlaveDeAntesAsync("Caja adelantada", "Z");
        var red = _servicio.ConDirecciones();
        var delOtro = LlaveCaja.Nueva();
        await EstrenarAsync(red, caja, deAntes, delOtro);
        // Ya pasó la gracia del mismo equipo que todavía la mandaba.
        var transicion = red.Services.GetRequiredService<TransicionDeLaRed>();
        transicion.Anotar(transicion.DeLaHuella([LlaveCaja.HuellaDeAntes(deAntes)])! with { CuandoUtc = DateTime.UtcNow - TimeSpan.FromHours(1) });

        Assert.Equal(HttpStatusCode.Unauthorized, (await red.PorHttpDeLaRed(deAntes).GetAsync("api/cajas")).StatusCode);

        await using var db = _servicio.Base();
        var sucursal = await db.Cajas.Where(c => c.Id == caja).Select(c => c.SucursalId).SingleAsync();
        var avisos = await Leer<List<AvisoDto>>(await red.PorTls(delOtro).GetAsync($"api/sucursales/{sucursal}/avisos"));
        var aviso = Assert.Single(avisos, a => a.Modulo == ModulosDeAvisos.Red.Clave);
        Assert.Contains("Caja adelantada", aviso.Titulo, StringComparison.Ordinal);

        var http = red.DesdeEstaPc();
        await Leer<AltaCajaDto>(await http.PostAsJsonAsync("api/alta?tipo=caja", new SolicitudAltaCaja("dueno", "3333", sucursal, caja, null, null, "PC-PRUEBA-Z")));
        Assert.Equal(HttpStatusCode.Unauthorized, (await red.PorTls(delOtro).GetAsync("api/cajas")).StatusCode);
    }
}
