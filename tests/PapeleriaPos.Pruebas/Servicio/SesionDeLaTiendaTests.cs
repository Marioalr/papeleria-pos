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
    public async Task Los_avisos_del_signo_se_leen_con_la_llave_y_los_de_para_revisar_solo_con_la_sesion_de_quien_los_pide()
    {
        var caja = await CajaAsync();
        var cajero = await IdAsync("cajero");
        var encargado = await IdAsync("encargado");
        string Avisos(Guid? usuarioId = null) =>
            $"api/sucursales/{_sucursal}/avisos?cajaId={caja.Caja.Id}{(usuarioId is { } u ? $"&usuarioId={u}" : "")}";

        // Sin decir quién (lo de antes del #354): basta la llave de la caja, sin sesión.
        Assert.True((await _red.PorTls(caja.Llave).GetAsync(Avisos())).IsSuccessStatusCode);

        // Diciendo quién (los de «Para revisar» los ve quien entró): sin sesión, no; con la de otra persona, tampoco.
        var sinSesion = await _red.PorTls(caja.Llave).GetAsync(Avisos(encargado));
        Assert.Equal(HttpStatusCode.Unauthorized, sinSesion.StatusCode);
        Assert.Equal(SesionEnLasRutas.CodigoSesionRequerida, await CodigoAsync(sinSesion));
        var entrada = await _red.PorTls(caja.Llave).PostAsJsonAsync($"api/cajas/{caja.Caja.Id}/sesion", new SolicitudEntradaFicha(cajero, "1111"));
        Assert.True(entrada.IsSuccessStatusCode, await entrada.Content.ReadAsStringAsync());
        var deOtro = await ConSesion(_red.PorTls(caja.Llave), Sesion(entrada)).GetAsync(Avisos(encargado));
        Assert.Equal(HttpStatusCode.Forbidden, deOtro.StatusCode);
        Assert.Equal(SesionEnLasRutas.CodigoOtraPersona, await CodigoAsync(deOtro));

        // Con la suya, sí.
        Assert.True((await ConSesion(_red.PorTls(caja.Llave), Sesion(entrada)).GetAsync(Avisos(cajero))).IsSuccessStatusCode);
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
    public async Task Fuera_de_la_principal_el_pin_malo_de_quien_administra_cuenta_y_el_aviso_solo_sale_con_el_bueno()
    {
        var caja = await CajaAsync();
        var dueno = await IdAsync("dueno");
        async Task<HttpResponseMessage> EntrarAsync(string pin) =>
            await _red.PorTls(caja.Llave).PostAsJsonAsync($"api/cajas/{caja.Caja.Id}/sesion", new SolicitudEntradaFicha(dueno, pin));

        // Con uno malo no se dice «ponlo en la principal» (diría que el usuario administra): «PIN incorrecto», y cuenta para el freno.
        for (var i = 1; i < Usuario.IntentosPermitidos; i++)
        {
            var mala = await EntrarAsync("9999");
            Assert.Equal(HttpStatusCode.BadRequest, mala.StatusCode);
            Assert.Null(await CodigoAsync(mala));
        }
        var ultima = await EntrarAsync("9999");
        Assert.Equal(FichasEntrada.DemasiadosIntentos, (await ultima.Content.ReadFromJsonAsync<ErrorDto>())!.Mensaje);
        // Ya frenado, ni el bueno llega al aviso.
        var buena = await EntrarAsync("3333");
        Assert.Equal(HttpStatusCode.BadRequest, buena.StatusCode);
        Assert.Equal(FichasEntrada.DemasiadosIntentos, (await buena.Content.ReadFromJsonAsync<ErrorDto>())!.Mensaje);
        await using var db = _servicio.Base();
        Assert.NotNull(await db.Usuarios.Where(u => u.Id == dueno).Select(u => u.BloqueadoHastaUtc).SingleAsync());
    }

    [Fact]
    public async Task A_quien_le_dan_un_permiso_de_quien_administra_se_le_cierra_la_sesion_y_pone_el_pin_de_6_cifras()
    {
        var caja = await CajaAsync();
        var cajero = await IdAsync("cajero");
        var dueno = await IdAsync("dueno");
        var principal = await PrincipalAsync();
        var enLaPrincipal = _red.DesdeEstaPc(principal.Llave);
        ConSesion(enLaPrincipal, Sesion(await enLaPrincipal.PostAsJsonAsync($"api/cajas/{principal.Id}/sesion", new SolicitudEntradaFicha(dueno, "3333"))));
        Assert.True((await enLaPrincipal.PostAsJsonAsync(RutasDeLaRedCifrada.MiPin(principal.Id), new SolicitudMiPin(dueno, "482913", "482913"))).IsSuccessStatusCode);
        var delCajero = Sesion(await _red.PorTls(caja.Llave).PostAsJsonAsync($"api/cajas/{caja.Caja.Id}/sesion", new SolicitudEntradaFicha(cajero, "1111")));
        Assert.True((await PermisosAsync(ConSesion(_red.PorTls(caja.Llave), delCajero), cajero)).IsSuccessStatusCode);

        // Le dan «Usuarios y permisos»: su sesión, abierta con el PIN de cajero, se cierra al momento.
        var permiso = await enLaPrincipal.PutAsJsonAsync($"api/cajas/{principal.Id}/usuarios-y-permisos/{cajero}",
            new SolicitudPermisoUsuario(dueno, AccionControlada.EditarReglas, NivelPermiso.Permitido, PinDeQuienEntro: "482913"));
        Assert.True(permiso.IsSuccessStatusCode, await permiso.Content.ReadAsStringAsync());
        var cerrada = await PermisosAsync(ConSesion(_red.PorTls(caja.Llave), delCajero), cajero);
        Assert.Equal(HttpStatusCode.Unauthorized, cerrada.StatusCode);
        Assert.Equal(SesionEnLasRutas.CodigoSesionVencida, await CodigoAsync(cerrada));
        // La de quien se lo dio (ya con el de 6 cifras) sigue.
        Assert.True((await PermisosAsync(enLaPrincipal, dueno)).IsSuccessStatusCode);

        // Se cuenta con los permisos de ahora: con el de 4 cifras ya no entra en otra caja, y en la principal lo primero es el nuevo.
        var otraVez = await _red.PorTls(caja.Llave).PostAsJsonAsync($"api/cajas/{caja.Caja.Id}/sesion", new SolicitudEntradaFicha(cajero, "1111"));
        Assert.Equal(HttpStatusCode.Forbidden, otraVez.StatusCode);
        Assert.Equal(PinDeQuienAdministra.CodigoPonloEnLaPrincipal, await CodigoAsync(otraVez));
        var principalDelCajero = _red.DesdeEstaPc(principal.Llave);
        var entrada = await principalDelCajero.PostAsJsonAsync($"api/cajas/{principal.Id}/sesion", new SolicitudEntradaFicha(cajero, "1111"));
        Assert.True(entrada.Headers.Contains(SesionesDeLaTienda.EncabezadoPinNuevo), await entrada.Content.ReadAsStringAsync());
        ConSesion(principalDelCajero, Sesion(entrada));
        Assert.Equal(PinDeQuienAdministra.CodigoPonloAntes, await CodigoAsync(await PermisosAsync(principalDelCajero, cajero)));
        Assert.Equal(HttpStatusCode.BadRequest, (await principalDelCajero.PostAsJsonAsync(RutasDeLaRedCifrada.MiPin(principal.Id),
            new SolicitudMiPin(cajero, "4444", "4444"))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await principalDelCajero.PostAsJsonAsync(RutasDeLaRedCifrada.MiPin(principal.Id),
            new SolicitudMiPin(cajero, "573920", "573920"))).StatusCode);
        Assert.True((await _red.PorTls(caja.Llave).PostAsJsonAsync($"api/cajas/{caja.Caja.Id}/sesion", new SolicitudEntradaFicha(cajero, "573920")))
            .IsSuccessStatusCode);
    }

    [Fact]
    public async Task Sin_entrar_en_la_principal_pin_usuario_le_pone_a_quien_administra_uno_de_6_cifras_y_entra_en_cualquier_caja()
    {
        var caja = await CajaAsync();
        var dueno = await IdAsync("dueno");
        string cadena;
        await using (var db = _servicio.Base())
            cadena = db.Database.GetConnectionString()!;
        var (salida, errores) = (new StringWriter(), new StringWriter());
        var teclado = new Queue<string>(["4444", "4444", "735142", "735142"]);

        // El de 4 no lo toma (administra); el de 6, sí.
        Assert.Equal(0, await PinUsuarioDelServicio.CorrerAsync(cadena, ["--usuario", "dueno"], _ => teclado.Count > 0 ? teclado.Dequeue() : null, 3,
            salida, errores));
        Assert.Contains("Quien administra usa un PIN de 6 cifras.", errores.ToString());

        // Con él entra en otra caja por TLS, sin pasar por la principal.
        var entrada = await _red.PorTls(caja.Llave).PostAsJsonAsync($"api/cajas/{caja.Caja.Id}/sesion", new SolicitudEntradaFicha(dueno, "735142"));
        Assert.True(entrada.IsSuccessStatusCode, await entrada.Content.ReadAsStringAsync());
        Assert.False(entrada.Headers.Contains(SesionesDeLaTienda.EncabezadoPinNuevo));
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
        var ajena = await Assert.ThrowsAsync<AutorizacionYaNoSirve>(() =>
            control.RequerirAsync(encargado, _sucursal, principal.Id, AccionControlada.CambiarPrecio, null, "Prueba", autorizacion.Id));
        Assert.Contains("otra persona", ajena.Message);
        Assert.Equal(Autorizacion.CodigoYaNoSirve(AccionControlada.CambiarPrecio), ajena.Codigo);
    }

    /// <summary>
    /// Cruce 2G + A9-07 + M3: <c>GET /api/turnos/{turnoId}/resumen</c> sin <c>usuarioId</c> (lo que llama <c>Contingencia</c> de fondo) pasa
    /// sin sesión y esconde lo esperado; con <c>usuarioId</c> exige la sesión de esa persona. Y prender el interruptor pide la sesión de quien
    /// figura en la solicitud.
    /// </summary>
    [Fact]
    public async Task El_resumen_del_turno_sin_usuario_pasa_sin_sesion_y_con_usuario_o_interruptor_la_exige()
    {
        var caja = await CajaAsync();
        var otra = await CajaAsync("T");
        var cajero = await IdAsync("cajero");
        var dueno = await IdAsync("dueno");
        var entradaCajero = await _red.PorTls(caja.Llave).PostAsJsonAsync($"api/cajas/{caja.Caja.Id}/sesion", new SolicitudEntradaFicha(cajero, "1111"));
        var sesionCajero = Sesion(entradaCajero);
        var turno = await Leer<TurnoDto>(await ConSesion(_red.PorTls(caja.Llave), sesionCajero).PostAsJsonAsync("api/turnos",
            new SolicitudTurno(caja.Caja.Id, cajero, 10000)));
        var principal = await PrincipalAsync();
        var enPrincipal = await _red.DesdeEstaPc(principal.Llave).PostAsJsonAsync($"api/cajas/{principal.Id}/sesion", new SolicitudEntradaFicha(dueno, "3333"));
        Assert.Equal(HttpStatusCode.NoContent, (await ConSesion(_red.DesdeEstaPc(principal.Llave), Sesion(enPrincipal))
            .PostAsJsonAsync(RutasDeLaRedCifrada.MiPin(principal.Id), new SolicitudMiPin(dueno, "482913", "482913"))).StatusCode);
        var entradaDueno = await _red.PorTls(caja.Llave).PostAsJsonAsync($"api/cajas/{caja.Caja.Id}/sesion", new SolicitudEntradaFicha(dueno, "482913"));
        var sesionDueno = Sesion(entradaDueno);

        // Sin sesión y sin usuarioId (Contingencia): pasa y esconde EsperadoCentavos (A9-07).
        var sinUsuario = await Leer<CorteDto>(await _red.PorTls(caja.Llave).GetAsync($"api/turnos/{turno.Id}/resumen"));
        Assert.Equal(0L, sinUsuario.EsperadoCentavos);
        Assert.Null(sinUsuario.DiferenciaCentavos);

        // Con usuarioId: sin sesión da 401; con la sesión del dueño, pasa (A9-07).
        var conUsuarioSinSesion = await _red.PorTls(caja.Llave).GetAsync($"api/turnos/{turno.Id}/resumen?usuarioId={dueno}");
        Assert.Equal(HttpStatusCode.Unauthorized, conUsuarioSinSesion.StatusCode);
        Assert.Equal(SesionEnLasRutas.CodigoSesionRequerida, await CodigoAsync(conUsuarioSinSesion));

        var conUsuarioYSesion = await Leer<CorteDto>(await ConSesion(_red.PorTls(caja.Llave), sesionDueno).GetAsync(
            $"api/turnos/{turno.Id}/resumen?usuarioId={dueno}"));
        Assert.True(conUsuarioYSesion.EsperadoCentavos >= 10000);

        // Interruptor (M3): prender sin sesión da 401; con sesión de otro usuario da 403 otra-persona.
        var sinSesionPrender = await _red.PorTls(caja.Llave).PostAsJsonAsync($"api/cajas/{caja.Caja.Id}/interruptor/prender",
            new SolicitudPrenderInterruptor(dueno, PantallaDelInterruptor.Productos));
        Assert.Equal(HttpStatusCode.Unauthorized, sinSesionPrender.StatusCode);
        var entradaOtro = await _red.PorTls(otra.Llave).PostAsJsonAsync($"api/cajas/{otra.Caja.Id}/sesion", new SolicitudEntradaFicha(cajero, "1111"));
        var otraPersonaPrender = await ConSesion(_red.PorTls(otra.Llave), Sesion(entradaOtro)).PostAsJsonAsync(
            $"api/cajas/{otra.Caja.Id}/interruptor/prender",
            new SolicitudPrenderInterruptor(dueno, PantallaDelInterruptor.Productos));
        Assert.Equal(HttpStatusCode.Forbidden, otraPersonaPrender.StatusCode);
        Assert.Equal(SesionEnLasRutas.CodigoOtraPersona, await CodigoAsync(otraPersonaPrender));
    }

    /// <summary>
    /// Corrección C1 (A6-18): si un cajero cambia su PIN de 4 cifras por <see cref="ApiSesion.RutaMiPin"/> y luego recibe permiso de quien
    /// administra, su sesión NO quedó marcada como de administrador y se cierra al revalidar; quien puso PIN de 6 cifras sí la conserva.
    /// </summary>
    [Fact]
    public async Task Un_cajero_que_cambia_su_pin_de_4_cifras_y_luego_administra_pierde_su_sesion()
    {
        var caja = await CajaAsync();
        var cajero = await IdAsync("cajero");
        var dueno = await IdAsync("dueno");
        var principal = await PrincipalAsync();
        var enLaPrincipal = _red.DesdeEstaPc(principal.Llave);
        ConSesion(enLaPrincipal, Sesion(await enLaPrincipal.PostAsJsonAsync($"api/cajas/{principal.Id}/sesion", new SolicitudEntradaFicha(dueno, "3333"))));
        Assert.Equal(HttpStatusCode.NoContent, (await enLaPrincipal.PostAsJsonAsync(RutasDeLaRedCifrada.MiPin(principal.Id),
            new SolicitudMiPin(dueno, "482913", "482913"))).StatusCode);

        // El cajero entra por TLS y cambia su PIN a otro de 4 cifras por RutaMiPin.
        var delCajero = Sesion(await _red.PorTls(caja.Llave).PostAsJsonAsync($"api/cajas/{caja.Caja.Id}/sesion", new SolicitudEntradaFicha(cajero, "1111")));
        Assert.Equal(HttpStatusCode.NoContent, (await ConSesion(_red.PorTls(caja.Llave), delCajero).PostAsJsonAsync(
            RutasDeLaRedCifrada.MiPin(caja.Caja.Id), new SolicitudMiPin(cajero, "2468", "2468"))).StatusCode);
        Assert.True((await PermisosAsync(ConSesion(_red.PorTls(caja.Llave), delCajero), cajero)).IsSuccessStatusCode);

        // Le dan «Configuración de la tienda»: su sesión con PIN de 4 cifras se cierra al revalidar; la del dueño (6 cifras) sigue.
        var permiso = await enLaPrincipal.PutAsJsonAsync($"api/cajas/{principal.Id}/usuarios-y-permisos/{cajero}",
            new SolicitudPermisoUsuario(dueno, AccionControlada.ConfigurarTienda, NivelPermiso.Permitido, PinDeQuienEntro: "482913"));
        Assert.True(permiso.IsSuccessStatusCode, await permiso.Content.ReadAsStringAsync());

        var cerrada = await PermisosAsync(ConSesion(_red.PorTls(caja.Llave), delCajero), cajero);
        Assert.Equal(HttpStatusCode.Unauthorized, cerrada.StatusCode);
        Assert.Equal(SesionEnLasRutas.CodigoSesionVencida, await CodigoAsync(cerrada));
        Assert.True((await PermisosAsync(enLaPrincipal, dueno)).IsSuccessStatusCode);
    }

    /// <summary>Un hash como los de antes de la red cifrada (las vueltas de entonces).</summary>
    private static string HashDeAntes(string pin)
    {
        var sal = RandomNumberGenerator.GetBytes(16);
        var hash = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(pin), sal, Pin.IteracionesDeAntes, HashAlgorithmName.SHA256, 32);
        return $"pbkdf2-sha256${Pin.IteracionesDeAntes}${Convert.ToBase64String(sal)}${Convert.ToBase64String(hash)}";
    }
}
