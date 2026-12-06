using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Control;
using PapeleriaPos.Nucleo.Usuarios;
using PapeleriaPos.Servicio;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// La sesión en el servicio (auditoría 2, R4, A6-17 y A6-18; docs/propuestas/sesion-y-tls.md, decisiones 4 y 5): al entrar con el PIN por
/// TLS o desde la misma PC, la caja recibe su sesión, y las rutas que reciben el id de quien hace la acción lo comparan con ella. Quien
/// administra con un PIN de antes, o de menos de 6 cifras, solo entra en la caja principal y pone el nuevo antes de cualquier otra cosa.
/// </summary>
public sealed class SesionDeLaTiendaTests : IAsyncLifetime
{
    private ServicioDePrueba _servicio = null!;
    private WebApplicationFactory<Program> _red = null!;
    private Guid _sucursal;

    public async Task InitializeAsync()
    {
        _servicio = await ServicioDePrueba.CrearAsync();
        _red = _servicio.ConDirecciones();
        await using var db = _servicio.Base();
        _sucursal = (await db.Sucursales.FirstAsync()).Id;
    }

    public Task DisposeAsync() => _servicio.DisposeAsync();

    private static async Task<T> Leer<T>(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        return (await r.Content.ReadFromJsonAsync<T>())!;
    }

    private static async Task<string?> CodigoAsync(HttpResponseMessage r) => (await r.Content.ReadFromJsonAsync<ErrorDto>())?.Codigo;

    private static string? Sesion(HttpResponseMessage r) =>
        r.Headers.TryGetValues(SesionesDeLaTienda.Encabezado, out var valores) ? valores.Single() : null;

    private async Task<Guid> IdAsync(string usuario)
    {
        await using var db = _servicio.Base();
        return await db.Usuarios.Where(u => u.NombreUsuario == usuario).Select(u => u.Id).SingleAsync();
    }

    /// <summary>Una caja de otra PC, dada de alta desde la principal (su llave ya es de la forma nueva).</summary>
    private async Task<AltaCajaDto> CajaAsync(string serie = "Q") =>
        await Leer<AltaCajaDto>(await _red.DesdeEstaPc().PostAsJsonAsync("api/alta?tipo=caja",
            new SolicitudAltaCaja("dueno", "3333", _sucursal, null, $"Caja {serie}", serie, $"PC-{serie}")));

    /// <summary>La caja principal, dada de alta en su misma PC (su ventana habla con su servicio por localhost, con su llave).</summary>
    private async Task<(Guid Id, string Llave)> PrincipalAsync()
    {
        var principal = (await _red.DesdeEstaPc().GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.First(c => c.Serie == "");
        var alta = await Leer<AltaCajaDto>(await _red.DesdeEstaPc().PostAsJsonAsync("api/alta?tipo=caja",
            new SolicitudAltaCaja("dueno", "3333", _sucursal, principal.Id, null, null, "PC-PRINCIPAL")));
        return (principal.Id, alta.Llave);
    }

    private static HttpClient ConSesion(HttpClient http, string? sesion)
    {
        if (sesion is not null)
            http.DefaultRequestHeaders.Add(SesionesDeLaTienda.Encabezado, sesion);
        return http;
    }

    /// <summary>Una ruta que recibe a quien hace la acción y solo enseña lo suyo: sus permisos.</summary>
    private Task<HttpResponseMessage> PermisosAsync(HttpClient http, Guid usuarioId) =>
        http.GetAsync($"api/usuarios/{usuarioId}/permisos?sucursalId={_sucursal}");

    [Fact]
    public async Task Por_TLS_la_sesion_es_de_quien_entro_y_de_esa_llave()
    {
        var caja = await CajaAsync();
        var otra = await CajaAsync("R");
        var cajero = await IdAsync("cajero");
        var dueno = await IdAsync("dueno");

        // Sin sesión, una ruta con persona no pasa; las que no llevan persona, sí.
        var sinSesion = await PermisosAsync(_red.PorTls(caja.Llave), cajero);
        Assert.Equal(HttpStatusCode.Unauthorized, sinSesion.StatusCode);
        Assert.Equal(SesionEnLasRutas.CodigoSesionRequerida, await CodigoAsync(sinSesion));
        Assert.True((await _red.PorTls(caja.Llave).GetAsync("api/cajas")).IsSuccessStatusCode);

        // Entra con su ficha y su PIN: la sesión vuelve en la cabecera.
        var entrada = await _red.PorTls(caja.Llave).PostAsJsonAsync($"api/cajas/{caja.Caja.Id}/sesion", new SolicitudEntradaFicha(cajero, "1111"));
        Assert.True(entrada.IsSuccessStatusCode, await entrada.Content.ReadAsStringAsync());
        var sesion = Sesion(entrada);
        Assert.NotNull(sesion);
        Assert.False(entrada.Headers.Contains(SesionesDeLaTienda.EncabezadoPinNuevo));

        // Con su id, pasa; con el de otra persona o vacío, no.
        Assert.True((await PermisosAsync(ConSesion(_red.PorTls(caja.Llave), sesion), cajero)).IsSuccessStatusCode);
        var deOtro = await PermisosAsync(ConSesion(_red.PorTls(caja.Llave), sesion), dueno);
        Assert.Equal(HttpStatusCode.Forbidden, deOtro.StatusCode);
        Assert.Equal(SesionEnLasRutas.CodigoOtraPersona, await CodigoAsync(deOtro));
        var vacio = await PermisosAsync(ConSesion(_red.PorTls(caja.Llave), sesion), Guid.Empty);
        Assert.Equal(HttpStatusCode.Forbidden, vacio.StatusCode);
        Assert.Equal(SesionEnLasRutas.CodigoSinPersona, await CodigoAsync(vacio));

        // La sesión con la llave de otra caja no sirve: robar una sin la otra no abre nada.
        var otraLlave = await PermisosAsync(ConSesion(_red.PorTls(otra.Llave), sesion), cajero);
        Assert.Equal(HttpStatusCode.Unauthorized, otraLlave.StatusCode);
        Assert.Equal(SesionEnLasRutas.CodigoSesionVencida, await CodigoAsync(otraLlave));

        // Entrar otra persona en esa caja cierra la anterior.
        var encargado = await IdAsync("encargado");
        var segunda = await _red.PorTls(caja.Llave).PostAsJsonAsync($"api/cajas/{caja.Caja.Id}/sesion", new SolicitudEntradaFicha(encargado, "2222"));
        Assert.True(segunda.IsSuccessStatusCode, await segunda.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Unauthorized, (await PermisosAsync(ConSesion(_red.PorTls(caja.Llave), sesion), cajero)).StatusCode);
        Assert.True((await PermisosAsync(ConSesion(_red.PorTls(caja.Llave), Sesion(segunda)), encargado)).IsSuccessStatusCode);

        // Salir la cierra.
        Assert.Equal(HttpStatusCode.NoContent, (await ConSesion(_red.PorTls(caja.Llave), Sesion(segunda)).PostAsync(RutasDeLaRedCifrada.Salir, null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await PermisosAsync(ConSesion(_red.PorTls(caja.Llave), Sesion(segunda)), encargado)).StatusCode);
    }

    [Fact]
    public async Task Por_el_HTTP_de_la_red_no_se_entrega_sesion_y_escribiendo_el_usuario_solo_se_entra_en_esta_pc()
    {
        var caja = await CajaAsync();
        var cajero = await IdAsync("cajero");
        // Por el HTTP de la red solo habla una caja sin actualizar: con su llave de la forma de antes.
        var vieja = await CajaAsync("V");
        await LlaveDeAntes.PonerAsync(_red, vieja.Caja.Id, vieja.Llave);

        var porHttp = await _red.PorHttpDeLaRed(vieja.Llave).PostAsJsonAsync($"api/cajas/{vieja.Caja.Id}/sesion", new SolicitudEntradaFicha(cajero, "1111"));
        Assert.True(porHttp.IsSuccessStatusCode, await porHttp.Content.ReadAsStringAsync());
        Assert.Null(Sesion(porHttp));

        // Sin llave, desde otra PC, ni llega (no está dada de alta); con la de una caja, tampoco.
        Assert.Equal(HttpStatusCode.Unauthorized, (await _red.PorTls().PostAsJsonAsync("api/sesion", new SolicitudEntrada("cajero", "1111"))).StatusCode);
        foreach (var desdeLaRed in new[] { _red.PorTls(caja.Llave), _red.PorHttpDeLaRed(vieja.Llave) })
        {
            var escrito = await desdeLaRed.PostAsJsonAsync("api/sesion", new SolicitudEntrada("cajero", "1111"));
            Assert.Equal(HttpStatusCode.Forbidden, escrito.StatusCode);
            Assert.Equal(ApiSesion.CodigoSoloEnEstaPc, await CodigoAsync(escrito));
        }
        var guion = await _red.DesdeEstaPc().PostAsJsonAsync("api/sesion", new SolicitudEntrada("cajero", "1111"));
        Assert.True(guion.IsSuccessStatusCode, await guion.Content.ReadAsStringAsync());
        Assert.NotNull(Sesion(guion));
        // Desde esta PC la sesión también se pide (los respaldos de juntar-datos-piloto.ps1): sin ella, no; con la del guion (sin llave),
        // llega a la ruta, que revisa su permiso.
        var principal = (await _red.DesdeEstaPc().GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.First(c => c.Serie == "");
        var respaldos = $"api/cajas/{principal.Id}/configuracion/respaldos?usuarioId={cajero}";
        var sinSesion = await _red.DesdeEstaPc().GetAsync(respaldos);
        Assert.Equal(HttpStatusCode.Unauthorized, sinSesion.StatusCode);
        Assert.Equal(SesionEnLasRutas.CodigoSesionRequerida, await CodigoAsync(sinSesion));
        var conSesion = await ConSesion(_red.DesdeEstaPc(), Sesion(guion)).GetAsync(respaldos);
        Assert.Equal("no-permitido", await CodigoAsync(conSesion));
    }

    [Fact]
    public async Task Quien_administra_con_un_pin_corto_pone_el_nuevo_en_la_principal_antes_de_cualquier_otra_cosa()
    {
        var caja = await CajaAsync();
        var dueno = await IdAsync("dueno");

        // Por TLS no entra, no autoriza ni da de alta.
        var entrada = await _red.PorTls(caja.Llave).PostAsJsonAsync($"api/cajas/{caja.Caja.Id}/sesion", new SolicitudEntradaFicha(dueno, "3333"));
        Assert.Equal(HttpStatusCode.Forbidden, entrada.StatusCode);
        Assert.Equal(PinDeQuienAdministra.CodigoPonloEnLaPrincipal, await CodigoAsync(entrada));
        var alta = await _red.PorTls().PostAsJsonAsync("api/alta?tipo=caja", new SolicitudAltaCaja("dueno", "3333", _sucursal, null, "Caja S", "S", "PC-S"));
        Assert.Equal(HttpStatusCode.Forbidden, alta.StatusCode);
        Assert.Equal(PinDeQuienAdministra.CodigoPonloEnLaPrincipal, await CodigoAsync(alta));
        var cajero = await _red.PorTls(caja.Llave).PostAsJsonAsync($"api/cajas/{caja.Caja.Id}/sesion", new SolicitudEntradaFicha(await IdAsync("cajero"), "1111"));
        var autoriza = await ConSesion(_red.PorTls(caja.Llave), Sesion(cajero)).PostAsJsonAsync("api/autorizaciones", new SolicitudAutorizacion(
            AccionControlada.CancelarTicket, _sucursal, caja.Caja.Id, await IdAsync("cajero"), "dueno", "3333", null, "Prueba"));
        Assert.Equal(HttpStatusCode.Forbidden, autoriza.StatusCode);

        // En la principal entra, y lo primero es su PIN nuevo: hasta entonces, nada más.
        var principal = await PrincipalAsync();
        var enLaPrincipal = await _red.DesdeEstaPc(principal.Llave).PostAsJsonAsync($"api/cajas/{principal.Id}/sesion", new SolicitudEntradaFicha(dueno, "3333"));
        Assert.True(enLaPrincipal.IsSuccessStatusCode, await enLaPrincipal.Content.ReadAsStringAsync());
        Assert.True(enLaPrincipal.Headers.Contains(SesionesDeLaTienda.EncabezadoPinNuevo));
        var sesion = Sesion(enLaPrincipal);
        var antes = await PermisosAsync(ConSesion(_red.DesdeEstaPc(principal.Llave), sesion), dueno);
        Assert.Equal(HttpStatusCode.Forbidden, antes.StatusCode);
        Assert.Equal(PinDeQuienAdministra.CodigoPonloAntes, await CodigoAsync(antes));

        // De 4 cifras no; de 6, sí, y su sesión sigue.
        var corto = await ConSesion(_red.DesdeEstaPc(principal.Llave), sesion).PostAsJsonAsync(RutasDeLaRedCifrada.MiPin(principal.Id), new SolicitudMiPin(dueno, "4444", "4444"));
        Assert.Equal(HttpStatusCode.BadRequest, corto.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await ConSesion(_red.DesdeEstaPc(principal.Llave), sesion)
            .PostAsJsonAsync(RutasDeLaRedCifrada.MiPin(principal.Id), new SolicitudMiPin(dueno, "482913", "482913"))).StatusCode);
        Assert.True((await PermisosAsync(ConSesion(_red.DesdeEstaPc(principal.Llave), sesion), dueno)).IsSuccessStatusCode);

        // Con el nuevo, entra por TLS.
        var conElNuevo = await _red.PorTls(caja.Llave).PostAsJsonAsync($"api/cajas/{caja.Caja.Id}/sesion", new SolicitudEntradaFicha(dueno, "482913"));
        Assert.True(conElNuevo.IsSuccessStatusCode, await conElNuevo.Content.ReadAsStringAsync());
        Assert.False(conElNuevo.Headers.Contains(SesionesDeLaTienda.EncabezadoPinNuevo));
    }

    [Fact]
    public async Task El_pin_nuevo_de_quien_administra_no_es_el_de_antes_de_la_red_cifrada()
    {
        var dueno = await IdAsync("dueno");
        var principal = await PrincipalAsync();
        await using (var db = _servicio.Base())
            await db.Usuarios.Where(u => u.Id == dueno).ExecuteUpdateAsync(u => u.SetProperty(x => x.PinHash, HashDeAntes("135790")));

        // De 6 cifras, pero de antes: también se cambia, por uno distinto.
        var entrada = await _red.DesdeEstaPc(principal.Llave).PostAsJsonAsync($"api/cajas/{principal.Id}/sesion", new SolicitudEntradaFicha(dueno, "135790"));
        Assert.True(entrada.Headers.Contains(SesionesDeLaTienda.EncabezadoPinNuevo), await entrada.Content.ReadAsStringAsync());
        var mismo = await ConSesion(_red.DesdeEstaPc(principal.Llave), Sesion(entrada)).PostAsJsonAsync(RutasDeLaRedCifrada.MiPin(principal.Id),
            new SolicitudMiPin(dueno, "135790", "135790"));
        Assert.Equal(HttpStatusCode.BadRequest, mismo.StatusCode);
        Assert.Contains("distinto", (await mismo.Content.ReadFromJsonAsync<ErrorDto>())!.Mensaje);
        Assert.Equal(HttpStatusCode.NoContent, (await ConSesion(_red.DesdeEstaPc(principal.Llave), Sesion(entrada)).PostAsJsonAsync(RutasDeLaRedCifrada.MiPin(principal.Id),
            new SolicitudMiPin(dueno, "246801", "246801"))).StatusCode);

        // El nuevo lleva la marca; el de hoy lo revisa igual (una caja sin actualizar).
        await using var despues = _servicio.Base();
        var hash = await despues.Usuarios.Where(u => u.Id == dueno).Select(u => u.PinHash).SingleAsync();
        Assert.False(Pin.EsDeAntes(hash));
        Assert.StartsWith($"pbkdf2-sha256${Pin.Iteraciones}$", hash);
        Assert.True(Pin.Verificar("246801", hash));
    }

    [Fact]
    public async Task Cambiarle_el_pin_a_alguien_o_darlo_de_baja_cierra_sus_sesiones()
    {
        var caja = await CajaAsync();
        var cajero = await IdAsync("cajero");
        var dueno = await IdAsync("dueno");
        var principal = await PrincipalAsync();
        var enLaPrincipal = _red.DesdeEstaPc(principal.Llave);
        var delDueno = Sesion(await enLaPrincipal.PostAsJsonAsync($"api/cajas/{principal.Id}/sesion", new SolicitudEntradaFicha(dueno, "3333")));
        ConSesion(enLaPrincipal, delDueno);
        Assert.True((await enLaPrincipal.PostAsJsonAsync(RutasDeLaRedCifrada.MiPin(principal.Id), new SolicitudMiPin(dueno, "482913", "482913"))).IsSuccessStatusCode);
        var delCajero = Sesion(await _red.PorTls(caja.Llave).PostAsJsonAsync($"api/cajas/{caja.Caja.Id}/sesion", new SolicitudEntradaFicha(cajero, "1111")));
        Assert.True((await PermisosAsync(ConSesion(_red.PorTls(caja.Llave), delCajero), cajero)).IsSuccessStatusCode);

        var cambio = await enLaPrincipal.PutAsJsonAsync($"api/cajas/{principal.Id}/usuarios-y-permisos/{cajero}/pin",
            new SolicitudPinUsuario(dueno, "5151", "482913"));
        Assert.True(cambio.IsSuccessStatusCode, await cambio.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Unauthorized, (await PermisosAsync(ConSesion(_red.PorTls(caja.Llave), delCajero), cajero)).StatusCode);
        // La de quien lo cambió sigue.
        Assert.True((await PermisosAsync(enLaPrincipal, dueno)).IsSuccessStatusCode);

        delCajero = Sesion(await _red.PorTls(caja.Llave).PostAsJsonAsync($"api/cajas/{caja.Caja.Id}/sesion", new SolicitudEntradaFicha(cajero, "5151")));
        var baja = await enLaPrincipal.PutAsJsonAsync($"api/cajas/{principal.Id}/usuarios-y-permisos/{cajero}/activo",
            new SolicitudActivarUsuario(dueno, false, "482913"));
        Assert.True(baja.IsSuccessStatusCode, await baja.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Unauthorized, (await PermisosAsync(ConSesion(_red.PorTls(caja.Llave), delCajero), cajero)).StatusCode);
    }

    [Fact]
    public async Task La_llave_del_celular_no_habla_por_nadie()
    {
        var celular = await Leer<AltaCajaDto>(await _red.DesdeEstaPc().PostAsJsonAsync("api/alta?tipo=celular",
            new SolicitudAltaCaja("dueno", "3333", _sucursal, null, "Celular", "CEL", "Celular")));
        var cajero = await IdAsync("cajero");
        var conId = await PermisosAsync(_red.PorTls(celular.Llave), cajero);
        Assert.Equal(HttpStatusCode.Forbidden, conId.StatusCode);
        Assert.Equal(SesionEnLasRutas.CodigoElCelularNoHablaPorNadie, await CodigoAsync(conId));
    }

    [Fact]
    public async Task Lo_hecho_sin_conexion_entra_sin_sesion_y_la_consulta_no_cambia_de_caja()
    {
        var caja = await CajaAsync();
        var otra = await CajaAsync("R");
        // La bandeja no pide sesión: lo que no cuadre lo marca 2B. Llega a su manejador (no un 401 del filtro).
        var bandeja = await _red.PorTls(caja.Llave).PostAsJsonAsync("api/bandeja/bitacora", new { });
        Assert.NotEqual(HttpStatusCode.Unauthorized, bandeja.StatusCode);
        // «?cajaId=» de otra caja, tampoco con la llave de esta.
        var consulta = await _red.PorTls(caja.Llave).GetAsync($"api/cajas/{caja.Caja.Id}/turno?cajaId={otra.Caja.Id}");
        Assert.Equal(HttpStatusCode.Forbidden, consulta.StatusCode);
        Assert.Equal("otra-caja", await CodigoAsync(consulta));
    }

    [Fact]
    public async Task Una_autorizacion_solo_la_gasta_quien_la_pidio()
    {
        var http = _servicio.Fabrica.CreateClient();
        var cajero = await IdAsync("cajero");
        var encargado = await IdAsync("encargado");
        var principal = (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.First(c => c.Serie == "");
        var autorizacion = await Leer<AutorizacionDto>(await http.PostAsJsonAsync("api/autorizaciones", new SolicitudAutorizacion(
            AccionControlada.CambiarPrecio, _sucursal, principal.Id, cajero, "dueno", "3333", null, "Prueba")));
        await using var db = _servicio.Base();
        var control = new PapeleriaPos.Datos.ServicioControl(db);
        var ajena = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            control.RequerirAsync(encargado, _sucursal, principal.Id, AccionControlada.CambiarPrecio, null, "Prueba", autorizacion.Id));
        Assert.Contains("otra persona", ajena.Message);
    }

    /// <summary>Un hash como los de antes de la red cifrada (las vueltas de entonces).</summary>
    private static string HashDeAntes(string pin)
    {
        var sal = RandomNumberGenerator.GetBytes(16);
        var hash = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(pin), sal, Pin.IteracionesDeAntes, HashAlgorithmName.SHA256, 32);
        return $"pbkdf2-sha256${Pin.IteracionesDeAntes}${Convert.ToBase64String(sal)}${Convert.ToBase64String(hash)}";
    }
}
