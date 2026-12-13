using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using PapeleriaPos.Nucleo.Avisos;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Control;
using PapeleriaPos.Nucleo.Turnos;
using PapeleriaPos.Nucleo.Usuarios;
using PapeleriaPos.Servicio;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// La transición a la red cifrada (auditoría 2, 2G; docs/propuestas/sesion-y-tls.md, decisión 6): por el HTTP de la red solo habla una
/// caja de antes, y nunca quien administra; el plazo de 7 días con su aviso desde el día 3; «Cerrar el HTTP de la red» desde
/// Configuración › Cajas; y al arrancar, empezar, no tener transición o quitar el equipo a las llaves de antes de un respaldo viejo.
/// </summary>
public sealed class TransicionDeLaRedTests : IAsyncLifetime
{
    private readonly string _carpeta = Path.Combine(Path.GetTempPath(), $"pos-transicion-{Guid.NewGuid():N}");
    private readonly RelojDePrueba _reloj = new(new DateTime(2026, 12, 1, 18, 0, 0, DateTimeKind.Utc));
    private ServicioDePrueba _servicio = null!;
    private TransicionDeLaRed _transicion = null!;
    private WebApplicationFactory<Program> _red = null!;
    private Guid _sucursal;

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(_carpeta);
        _transicion = new TransicionDeLaRed(Path.Combine(_carpeta, "pos.transicion"));
        _servicio = await ServicioDePrueba.CrearAsync(servicios =>
        {
            _reloj.UsarEnElServicio(servicios);
            servicios.RemoveAll<TransicionDeLaRed>();
            servicios.AddSingleton(_transicion);
        });
        _red = _servicio.ConDirecciones();
        await using var db = _servicio.Base();
        _sucursal = (await db.Sucursales.FirstAsync()).Id;
    }

    public async Task DisposeAsync()
    {
        await _servicio.DisposeAsync();
        Directory.Delete(_carpeta, recursive: true);
    }

    private static async Task<T> Leer<T>(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        return (await r.Content.ReadFromJsonAsync<T>())!;
    }

    private static async Task<string?> CodigoAsync(HttpResponseMessage r) => (await r.Content.ReadFromJsonAsync<ErrorDto>())?.Codigo;

    private async Task<Guid> IdAsync(string usuario)
    {
        await using var db = _servicio.Base();
        return await db.Usuarios.Where(u => u.NombreUsuario == usuario).Select(u => u.Id).SingleAsync();
    }

    /// <summary>Una caja de otra PC, dada de alta desde la principal; con <paramref name="deAntes"/>, su llave queda en la forma de antes.</summary>
    private async Task<AltaCajaDto> CajaAsync(string serie, bool deAntes)
    {
        var alta = await Leer<AltaCajaDto>(await _red.DesdeEstaPc().PostAsJsonAsync("api/alta?tipo=caja",
            new SolicitudAltaCaja("dueno", "3333", _sucursal, null, $"Caja {serie}", serie, $"PC-{serie}")));
        if (deAntes)
            await LlaveDeAntes.PonerAsync(_red, alta.Caja.Id, alta.Llave);
        return alta;
    }

    /// <summary>La caja principal, dada de alta en su misma PC, con su llave todavía de la forma de antes (no ha abierto su ventana).</summary>
    private async Task<(Guid Id, string Llave)> PrincipalDeAntesAsync()
    {
        var principal = (await _red.DesdeEstaPc().GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.First(c => c.Serie == "");
        var alta = await Leer<AltaCajaDto>(await _red.DesdeEstaPc().PostAsJsonAsync("api/alta?tipo=caja",
            new SolicitudAltaCaja("dueno", "3333", _sucursal, principal.Id, null, null, "PC-PRINCIPAL")));
        await using (var db = _servicio.Base())
            await db.Cajas.Where(c => c.Id == principal.Id).ExecuteUpdateAsync(c => c.SetProperty(x => x.EsPrincipal, true));
        await LlaveDeAntes.PonerAsync(_red, principal.Id, alta.Llave);
        return (principal.Id, alta.Llave);
    }

    private async Task<string?> EquipoAsync(Guid caja)
    {
        await using var db = _servicio.Base();
        return await db.Cajas.Where(c => c.Id == caja).Select(c => c.Equipo).SingleAsync();
    }

    /// <summary>El cierre con este reloj y esta transición; la llave del servicio, nueva (otra PC) o la misma de antes.</summary>
    private CierreDeLaRed Cierre(bool llaveNueva)
    {
        var archivo = Path.Combine(_carpeta, "pos.llave");
        if (!llaveNueva)
            LlaveDelServicio.CargarOCrear(archivo);
        var llave = new Lazy<LlaveDelServicio>(() => LlaveDelServicio.CargarOCrear(archivo));
        Assert.Equal(llaveNueva, llave.Value.Nueva);
        return new CierreDeLaRed(_red.Services.GetRequiredService<IServiceScopeFactory>(), _transicion, llave,
            _red.Services.GetRequiredService<RevisionAlArrancar>(), _red.Services.GetRequiredService<LlavesDeCajas>(),
            new ConfigurationBuilder().Build(), _reloj, NullLogger<CierreDeLaRed>.Instance);
    }

    private async Task<List<Aviso>> AvisosAsync()
    {
        await using var db = _servicio.Base();
        // Los vigentes: uno que se quita queda retirado (con su fecha), no se borra.
        return await db.Avisos.Where(a => a.Clave.StartsWith(CierreDeLaRed.PrefijoDelAviso) && a.RetiradoUtc == null).ToListAsync();
    }

    [Fact]
    public async Task Por_el_HTTP_de_la_red_solo_habla_una_llave_de_antes_y_sin_llave_solo_el_estado()
    {
        var nueva = await CajaAsync("N", deAntes: false);
        var vieja = await CajaAsync("V", deAntes: true);

        var conLaNueva = await _red.PorHttpDeLaRed(nueva.Llave).GetAsync("api/cajas");
        Assert.Equal(HttpStatusCode.Unauthorized, conLaNueva.StatusCode);
        Assert.Equal(ApiLlavesDeLosEquipos.SoloCifrado, await CodigoAsync(conLaNueva));
        Assert.Equal(HttpStatusCode.OK, (await _red.PorTls(nueva.Llave).GetAsync("api/cajas")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _red.PorHttpDeLaRed(vieja.Llave).GetAsync("api/cajas")).StatusCode);

        // Sin llave: el estado sí; lo demás no, y el alta (también la de una tienda nueva) se rechaza desde el primer arranque.
        Assert.Equal(HttpStatusCode.OK, (await _red.PorHttpDeLaRed().GetAsync("api/estado")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _red.PorHttpDeLaRed().GetAsync("api/cajas")).StatusCode);
        foreach (var ruta in new[] { "api/alta?tipo=caja", "api/alta/opciones" })
        {
            var alta = await _red.PorHttpDeLaRed().PostAsJsonAsync(ruta, new SolicitudAltaCaja("dueno", "482913", _sucursal, null, "Caja S", "S", "PC-S"));
            Assert.Equal(HttpStatusCode.Forbidden, alta.StatusCode);
            Assert.Equal(ApiCajas.CodigoActualizaEsteEquipo, await CodigoAsync(alta));
        }

        // Estrenar la llave tampoco va por ahí: el segundo paso, con una llave que trae, no llega.
        var confirmar = await _red.PorHttpDeLaRed(LlaveCaja.Nueva()).PostAsync(RutasDeLaRedCifrada.ConfirmarLlaveNueva(vieja.Caja.Id), null);
        Assert.Equal(HttpStatusCode.Unauthorized, confirmar.StatusCode);
    }

    [Fact]
    public async Task Por_el_HTTP_de_la_red_quien_administra_no_entra_ni_autoriza_y_un_cajero_si_entra()
    {
        var vieja = await CajaAsync("V", deAntes: true);
        var http = _red.PorHttpDeLaRed(vieja.Llave);
        var dueno = await IdAsync("dueno");
        var cajero = await IdAsync("cajero");

        var entrada = await http.PostAsJsonAsync($"api/cajas/{vieja.Caja.Id}/sesion", new SolicitudEntradaFicha(dueno, "3333"));
        Assert.Equal(HttpStatusCode.Forbidden, entrada.StatusCode);
        Assert.Equal(PinDeQuienAdministra.CodigoActualizaEstaCaja, await CodigoAsync(entrada));

        var autoriza = await http.PostAsJsonAsync("api/autorizaciones", new SolicitudAutorizacion(
            AccionControlada.CancelarTicket, _sucursal, vieja.Caja.Id, cajero, "dueno", "3333", null, "Prueba"));
        Assert.Equal(HttpStatusCode.Forbidden, autoriza.StatusCode);
        Assert.Equal(PinDeQuienAdministra.ActualizaEstaCaja, (await autoriza.Content.ReadFromJsonAsync<ErrorDto>())?.Mensaje);
        await using (var db = _servicio.Base())
            Assert.Contains(await db.Bitacora.Where(b => b.CajaId == vieja.Caja.Id).Select(b => b.Detalle).ToListAsync(),
                d => d.Contains("no autoriza en una caja sin cifrar", StringComparison.Ordinal));

        var delCajero = await http.PostAsJsonAsync($"api/cajas/{vieja.Caja.Id}/sesion", new SolicitudEntradaFicha(cajero, "1111"));
        Assert.True(delCajero.IsSuccessStatusCode, await delCajero.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Cerrar_desde_configuracion_quita_el_equipo_a_las_llaves_de_antes_salvo_a_la_principal()
    {
        var principal = await PrincipalDeAntesAsync();
        var vieja = await CajaAsync("V", deAntes: true);
        var nueva = await CajaAsync("N", deAntes: false);
        _transicion.Empezar(_reloj.AhoraUtc);
        var dueno = await IdAsync("dueno");

        var antes = await Leer<TransicionDeLaRedDto>(await _red.PorTls(nueva.Llave).GetAsync(RutasDeLaTransicion.Estado));
        Assert.Equal("abierta", antes.Etapa);
        Assert.Equal(_reloj.AhoraUtc + TransicionDeLaRed.Plazo, antes.SeCierraUtc);
        Assert.Equal(2, antes.SinCifrar.Count);
        Assert.Contains(antes.SinCifrar, e => e.CajaId == principal.Id && e.EsPrincipal);
        Assert.Contains(antes.SinCifrar, e => e.CajaId == vieja.Caja.Id && !e.EsPrincipal && e.Equipo == "PC-V");

        // Quien administra entra en la principal, pone su PIN nuevo y cierra con él: con el PIN malo, no.
        var entrada = await _red.DesdeEstaPc(principal.Llave).PostAsJsonAsync($"api/cajas/{principal.Id}/sesion", new SolicitudEntradaFicha(dueno, "3333"));
        var sesion = entrada.Headers.GetValues(SesionesDeLaTienda.Encabezado).Single();
        var enLaPrincipal = _red.DesdeEstaPc(principal.Llave);
        enLaPrincipal.DefaultRequestHeaders.Add(SesionesDeLaTienda.Encabezado, sesion);
        Assert.Equal(HttpStatusCode.NoContent, (await enLaPrincipal.PostAsJsonAsync(RutasDeLaRedCifrada.MiPin(principal.Id),
            new SolicitudMiPin(dueno, "482913", "482913"))).StatusCode);
        var pinMalo = await enLaPrincipal.PostAsJsonAsync(RutasDeLaTransicion.Cerrar, new SolicitudCerrarLaRed(dueno, "000000"));
        Assert.Equal(RechazosDeQuitarEquipo.Pin, await CodigoAsync(pinMalo));
        Assert.Equal(TransicionDeLaRed.Etapa.Abierta, _transicion.EtapaA(_reloj.AhoraUtc));

        var cerrada = await Leer<LaRedCerradaDto>(await enLaPrincipal.PostAsJsonAsync(RutasDeLaTransicion.Cerrar, new SolicitudCerrarLaRed(dueno, "482913")));

        Assert.Equal(1, cerrada.EquiposQuitados);
        Assert.Equal(TransicionDeLaRed.Etapa.Cerrada, _transicion.EtapaA(_reloj.AhoraUtc));
        Assert.Null(await EquipoAsync(vieja.Caja.Id));
        Assert.Equal("PC-PRINCIPAL", await EquipoAsync(principal.Id));
        Assert.Equal("PC-N", await EquipoAsync(nueva.Caja.Id));
        // Cerrado, una llave de antes ya no sirve para nada: ni por el HTTP de la red ni por TLS; la de la principal, solo en su misma PC.
        Assert.Equal(HttpStatusCode.Unauthorized, (await _red.PorHttpDeLaRed(vieja.Llave).GetAsync("api/cajas")).StatusCode);
        var principalPorLaRed = await _red.PorHttpDeLaRed(principal.Llave).GetAsync("api/cajas");
        Assert.Equal(HttpStatusCode.Unauthorized, principalPorLaRed.StatusCode);
        Assert.Equal("caja-sin-alta", await CodigoAsync(principalPorLaRed));
        Assert.Equal(HttpStatusCode.Unauthorized, (await _red.PorTls(principal.Llave).PostAsJsonAsync(RutasDeLaRedCifrada.LlaveNueva(principal.Id),
            new SolicitudLlaveNueva(LlaveCaja.HuellaSinTipo(LlaveCaja.Nueva())))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _red.DesdeEstaPc(principal.Llave).GetAsync("api/cajas")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _red.PorTls(nueva.Llave).GetAsync("api/cajas")).StatusCode);
        var despues = await Leer<TransicionDeLaRedDto>(await _red.PorTls(nueva.Llave).GetAsync(RutasDeLaTransicion.Estado));
        Assert.Equal("cerrada", despues.Etapa);
        await using var db = _servicio.Base();
        var bitacora = await db.Bitacora.Select(b => b.Detalle).ToListAsync();
        Assert.Contains("Cerró el HTTP de la red", bitacora);
        Assert.Contains(bitacora, d => d.StartsWith("Se quitó el equipo «PC-V» de Caja V", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Con_la_llave_del_celular_no_se_cierra()
    {
        var celular = await Leer<AltaCajaDto>(await _red.DesdeEstaPc().PostAsJsonAsync("api/alta?tipo=celular",
            new SolicitudAltaCaja("dueno", "3333", _sucursal, null, "Celular", "CEL", "Celular")));

        var cerrar = await _red.PorTls(celular.Llave).PostAsJsonAsync(RutasDeLaTransicion.Cerrar, new SolicitudCerrarLaRed(await IdAsync("dueno"), "482913"));

        // Lo para antes el filtro de la sesión (el celular no habla por nadie) o el de administración: los dos, 403.
        Assert.Equal(HttpStatusCode.Forbidden, cerrar.StatusCode);
        Assert.Contains(await CodigoAsync(cerrar), new[] { SeguridadCajas.CodigoElCelularNoAdministra, SesionEnLasRutas.CodigoElCelularNoHablaPorNadie });
        Assert.Equal(TransicionDeLaRed.Etapa.SinEmpezar, _transicion.EtapaA(_reloj.AhoraUtc));
    }

    [Fact]
    public async Task El_plazo_avisa_desde_el_dia_3_y_cierra_el_dia_7()
    {
        var principal = await PrincipalDeAntesAsync();
        var vieja = await CajaAsync("V", deAntes: true);
        var cierre = Cierre(llaveNueva: false);
        await cierre.AlArrancarAsync();
        Assert.Equal(TransicionDeLaRed.Etapa.Abierta, _transicion.EtapaA(_reloj.AhoraUtc));

        _reloj.Avanzar(TimeSpan.FromDays(2.9));
        await cierre.RevisarAsync();
        Assert.Empty(await AvisosAsync());

        _reloj.Avanzar(TimeSpan.FromDays(0.2));
        await cierre.RevisarAsync();
        var avisos = await AvisosAsync();
        Assert.Equal([CierreDeLaRed.ClaveDelAviso(principal.Id), CierreDeLaRed.ClaveDelAviso(vieja.Caja.Id)], avisos.Select(a => a.Clave).Order());
        Assert.Contains(avisos, a => a.Titulo == "«PC-V» (Caja V) todavía habla sin cifrar" && a.Nivel == NivelAviso.Urgente);
        // Si ya se actualizó y no entra por el puerto cifrado, qué hacer (auditoría 2, 2G): la caja principal tampoco distingue los dos casos.
        Assert.All(avisos, a => Assert.EndsWith("Si ya está actualizado, no está entrando por el puerto cifrado (5082): vuelve a correr la "
            + "actualización en la caja principal, que lo abre.", a.Texto, StringComparison.Ordinal));

        // Si una ya estrenó, su aviso se quita en la siguiente vuelta.
        await using (var db = _servicio.Base())
            await db.Cajas.Where(c => c.Id == principal.Id).ExecuteUpdateAsync(c => c.SetProperty(x => x.LlaveHuella, LlaveCaja.Huella(LlaveCaja.Nueva(), TipoEquipo.Caja)));
        await cierre.RevisarAsync();
        Assert.Equal([CierreDeLaRed.ClaveDelAviso(vieja.Caja.Id)], (await AvisosAsync()).Select(a => a.Clave));

        _reloj.Avanzar(TimeSpan.FromDays(4));
        await cierre.RevisarAsync();

        Assert.Equal(TransicionDeLaRed.Etapa.Cerrada, _transicion.EtapaA(_reloj.AhoraUtc));
        Assert.NotNull(_transicion.CerradaUtc);
        Assert.Null(await EquipoAsync(vieja.Caja.Id));
        Assert.Empty(await AvisosAsync());
    }

    [Fact]
    public async Task Al_arrancar_sin_llaves_de_antes_se_anota_cerrada_sin_quitar_nada()
    {
        // Sin llaves de antes (una tienda nueva): se anota cerrada y no se le quita nada a nadie.
        var nueva = await CajaAsync("N", deAntes: false);
        await Cierre(llaveNueva: false).AlArrancarAsync();
        Assert.Equal(TransicionDeLaRed.Etapa.Cerrada, _transicion.EtapaA(_reloj.AhoraUtc));
        Assert.Equal("PC-N", await EquipoAsync(nueva.Caja.Id));
    }

    /// <summary>
    /// La mudanza a una PC recién instalada: su servicio arranca primero con la base vacía (se anota cerrada, sin transición) y después
    /// restaurar.ps1 -PorMudanza le pone la de la otra PC, con llaves de antes. Esa base no es un respaldo viejo de esta: empieza la
    /// transición y sus cajas siguen, como si se actualizara aquí. Una cerrada de verdad no se reabre.
    /// </summary>
    [Fact]
    public async Task La_base_que_llega_con_llaves_de_antes_a_una_pc_recien_instalada_empieza_la_transicion()
    {
        var archivo = Path.Combine(_carpeta, "pos.transicion");
        await Cierre(llaveNueva: false).AlArrancarAsync();
        Assert.True(_transicion.CerradaSinTransicion);
        Assert.True(TransicionDeLaRed.YaCerrada(archivo));
        // Con la base de la mudanza por poner, Kestrel todavía escucha en la red: puede traer llaves de antes.
        var pedido = Path.Combine(_carpeta, "pos.db.restaurar");
        await File.WriteAllTextAsync(pedido, "");
        Assert.False(TransicionDeLaRed.YaCerrada(archivo, pedido));

        var principal = await PrincipalDeAntesAsync();
        var vieja = await CajaAsync("V", deAntes: true);
        await Cierre(llaveNueva: false).AlArrancarAsync();

        Assert.Equal(TransicionDeLaRed.Etapa.Abierta, _transicion.EtapaA(_reloj.AhoraUtc));
        Assert.False(_transicion.CerradaSinTransicion);
        Assert.False(TransicionDeLaRed.YaCerrada(archivo));
        Assert.Equal("PC-V", await EquipoAsync(vieja.Caja.Id));
        Assert.Equal("PC-PRINCIPAL", await EquipoAsync(principal.Id));
        Assert.Equal(HttpStatusCode.OK, (await _red.PorHttpDeLaRed(vieja.Llave).GetAsync("api/cajas")).StatusCode);
        // Cerrada ya de verdad (el plazo o el dueño), otra base con llaves de antes no la reabre: es la regla del respaldo viejo.
        Assert.True(_transicion.Cerrar(_reloj.AhoraUtc, sinTransicion: true));
        Assert.False(_transicion.CerradaSinTransicion);
        Assert.False(_transicion.Reabrir(_reloj.AhoraUtc));
        Assert.True(TransicionDeLaRed.YaCerrada(archivo, pedido));
    }

    [Fact]
    public async Task Al_arrancar_con_otra_llave_del_servicio_se_quita_el_equipo_a_todas_las_de_antes()
    {
        var principal = await PrincipalDeAntesAsync();
        var vieja = await CajaAsync("V", deAntes: true);

        await Cierre(llaveNueva: true).AlArrancarAsync();

        Assert.Equal(TransicionDeLaRed.Etapa.Cerrada, _transicion.EtapaA(_reloj.AhoraUtc));
        Assert.Null(await EquipoAsync(vieja.Caja.Id));
        Assert.Null(await EquipoAsync(principal.Id));
    }

    [Fact]
    public async Task Un_respaldo_viejo_restaurado_no_reabre_y_sus_llaves_de_antes_se_quitan()
    {
        _transicion.Cerrar(_reloj.AhoraUtc - TimeSpan.FromDays(1));
        // La base restaurada trae llaves de antes: la de la principal también.
        var principal = await PrincipalDeAntesAsync();
        var vieja = await CajaAsync("V", deAntes: true);

        await Cierre(llaveNueva: false).AlArrancarAsync();

        Assert.Equal(TransicionDeLaRed.Etapa.Cerrada, _transicion.EtapaA(_reloj.AhoraUtc));
        Assert.Null(await EquipoAsync(vieja.Caja.Id));
        Assert.Null(await EquipoAsync(principal.Id));
        Assert.Equal(HttpStatusCode.Unauthorized, (await _red.PorHttpDeLaRed(vieja.Llave).GetAsync("api/cajas")).StatusCode);
    }

    [Fact]
    public async Task Las_paginas_del_servicio_solo_se_abren_en_esta_pc()
    {
        // El conteo desde el navegador del celular ya no está (el dueño, 2026-12-04): desde otro aparato, ni por el HTTP de la red ni por TLS.
        var porLaRed = await _red.PorHttpDeLaRed().GetAsync("conteo");
        Assert.Equal(HttpStatusCode.NotFound, porLaRed.StatusCode);
        Assert.Equal(RedCifrada.PaginasSoloEnEstaPc, await porLaRed.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.NotFound, (await _red.PorHttpDeLaRed().GetAsync("")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _red.PorTls().GetAsync("conteo")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _red.DesdeEstaPc().GetAsync("conteo")).StatusCode);
        // La API sigue por la red (con su llave): el estado, sin ella.
        Assert.Equal(HttpStatusCode.OK, (await _red.PorHttpDeLaRed().GetAsync("api/estado")).StatusCode);
    }

    [Theory]
    [InlineData("http://*:5080", "http://localhost:5080")]
    [InlineData("http://0.0.0.0:5080;http://+:5090", "http://localhost:5080;http://localhost:5090")]
    [InlineData("http://[::]:5080", "http://localhost:5080")]
    [InlineData("http://192.168.1.10:5080", "http://192.168.1.10:5080")]
    [InlineData("http://localhost:5180", "http://localhost:5180")]
    public void Cerrada_el_http_solo_escucha_en_esta_pc(string urls, string esperado) =>
        Assert.Equal(esperado, PuertoCifrado.SoloEnEstaPc(urls));

    [Fact]
    public void Cerrada_queda_en_su_archivo_aunque_se_lea_otra_vez()
    {
        var archivo = Path.Combine(_carpeta, "otra.transicion");
        var transicion = new TransicionDeLaRed(archivo);
        Assert.False(TransicionDeLaRed.YaCerrada(archivo));
        transicion.Empezar(_reloj.AhoraUtc);
        Assert.False(TransicionDeLaRed.YaCerrada(archivo));
        transicion.Cerrar(_reloj.AhoraUtc);
        Assert.True(TransicionDeLaRed.YaCerrada(archivo));
        Assert.Equal(TransicionDeLaRed.Etapa.Cerrada, new TransicionDeLaRed(archivo).EtapaA(_reloj.AhoraUtc));
    }
}
