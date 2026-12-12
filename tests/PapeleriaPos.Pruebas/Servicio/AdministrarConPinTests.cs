using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Control;
using PapeleriaPos.Servicio;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// Lo de administrar, con el PIN otra vez y nunca con la llave del celular (auditoría 2, A6-10, lo mínimo): cambiar usuarios y permisos y
/// quitar el equipo de una caja piden el PIN de quien entró; sin él no cuenta como intento, con uno que no es sí (y queda en la bitácora).
/// Con la llave del celular no se ven ni se cambian usuarios y permisos, ni se quita el equipo de una caja, aunque traiga el PIN.
/// </summary>
public sealed class AdministrarConPinTests
{
    private static async Task<T> Leer<T>(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        return (await r.Content.ReadFromJsonAsync<T>())!;
    }

    private static async Task<ErrorDto> RechazoAsync(HttpResponseMessage r, HttpStatusCode? estado = null)
    {
        Assert.False(r.IsSuccessStatusCode);
        if (estado is { } esperado)
            Assert.Equal(esperado, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<ErrorDto>())!;
    }

    private static async Task<int> IntentosAsync(ServicioDePrueba servicio, Guid usuarioId)
    {
        await using var db = servicio.Base();
        return (await db.Usuarios.AsNoTracking().SingleAsync(u => u.Id == usuarioId)).IntentosFallidos;
    }

    [Fact]
    public async Task Cambiar_usuarios_y_permisos_pide_el_pin_de_quien_entro_y_el_que_no_es_cuenta()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync();
        var http = servicio.Fabrica.CreateClient();
        var caja = (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single();
        var dueno = await Leer<SesionDto>(await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("dueno", "3333")));
        var lista = $"api/cajas/{caja.Id}/usuarios-y-permisos";
        var cajero = (await http.GetFromJsonAsync<UsuariosYPermisosDto>($"{lista}?usuarioId={dueno.UsuarioId}"))!.Usuarios.Single(u => u.Usuario == "cajero");
        async Task<NivelPermiso> ReimprimirAsync() =>
            (await http.GetFromJsonAsync<UsuariosYPermisosDto>($"{lista}?usuarioId={dueno.UsuarioId}"))!
                .Usuarios.Single(u => u.Id == cajero.Id).Permisos.Single(p => p.Accion == AccionControlada.Reimprimir).Nivel;
        var antes = await ReimprimirAsync();
        Assert.NotEqual(NivelPermiso.NoPermitido, antes);

        // Sin el PIN (lo que mandaba una caja de antes): no se cambia, se dice qué falta y no cuenta como intento.
        var sinPin = await RechazoAsync(await http.PutAsJsonAsync($"{lista}/{cajero.Id}",
            new SolicitudPermisoUsuario(dueno.UsuarioId, AccionControlada.Reimprimir, NivelPermiso.NoPermitido)));
        Assert.Equal((RechazosDeUsuarios.EscribeTuPin, RechazosDeUsuarios.Pin), (sinPin.Mensaje, sinPin.Codigo));
        Assert.Equal(0, await IntentosAsync(servicio, dueno.UsuarioId));
        Assert.Equal(antes, await ReimprimirAsync());

        // Con un PIN que no es el suyo: tampoco, y cuenta como intento, con su renglón en la bitácora.
        var malo = await RechazoAsync(await http.PutAsJsonAsync($"{lista}/{cajero.Id}",
            new SolicitudPermisoUsuario(dueno.UsuarioId, AccionControlada.Reimprimir, NivelPermiso.NoPermitido, PinDeQuienEntro: "1111")));
        Assert.Equal(("Ese no es tu PIN.", RechazosDeUsuarios.Pin), (malo.Mensaje, malo.Codigo));
        Assert.Equal(1, await IntentosAsync(servicio, dueno.UsuarioId));
        Assert.Equal(antes, await ReimprimirAsync());
        await using (var db = servicio.Base())
            Assert.Contains(await db.Bitacora.AsNoTracking().Where(b => b.UsuarioId == dueno.UsuarioId).ToListAsync(),
                b => b.Detalle == "PIN incorrecto al cambiar usuarios y permisos" && b.Resultado == ResultadoBitacora.Negado);

        // Con el suyo, se guarda y los intentos vuelven a cero.
        await Leer<UsuariosYPermisosDto>(await http.PutAsJsonAsync($"{lista}/{cajero.Id}",
            new SolicitudPermisoUsuario(dueno.UsuarioId, AccionControlada.Reimprimir, NivelPermiso.NoPermitido, PinDeQuienEntro: "3333")));
        Assert.Equal(NivelPermiso.NoPermitido, await ReimprimirAsync());
        Assert.Equal(0, await IntentosAsync(servicio, dueno.UsuarioId));

        // Lo demás que cambia usuarios y permisos, igual: sin el PIN no pasa nada.
        var sinElPin = new Func<Task<HttpResponseMessage>>[]
        {
            () => http.PutAsJsonAsync($"{lista}/defecto", new SolicitudPermisoUsuario(dueno.UsuarioId, AccionControlada.Reimprimir, NivelPermiso.NoPermitido)),
            () => http.PostAsJsonAsync($"{lista}/{cajero.Id}/copiar", new SolicitudCopiarPermisos(dueno.UsuarioId, dueno.UsuarioId)),
            () => http.PostAsJsonAsync($"{lista}/{cajero.Id}/todos", new SolicitudUsuarios(dueno.UsuarioId)),
            () => http.PostAsJsonAsync($"{lista}/{cajero.Id}/defecto", new SolicitudUsuarios(dueno.UsuarioId)),
            () => http.PostAsJsonAsync($"{lista}/usuarios", new SolicitudNuevoUsuario(dueno.UsuarioId, "Usuario de prueba", "4545")),
            () => http.PutAsJsonAsync($"{lista}/{cajero.Id}/pin", new SolicitudPinUsuario(dueno.UsuarioId, "4545")),
            () => http.PutAsJsonAsync($"{lista}/{cajero.Id}/activo", new SolicitudActivarUsuario(dueno.UsuarioId, false)),
        };
        foreach (var cambio in sinElPin)
            Assert.Equal(RechazosDeUsuarios.Pin, (await RechazoAsync(await cambio())).Codigo);
        var despues = (await http.GetFromJsonAsync<UsuariosYPermisosDto>($"{lista}?usuarioId={dueno.UsuarioId}"))!;
        Assert.DoesNotContain(despues.Usuarios, u => u.Nombre == "Usuario de prueba");
        Assert.True(despues.Usuarios.Single(u => u.Id == cajero.Id).Activo);
        Assert.Equal(0, await IntentosAsync(servicio, dueno.UsuarioId));
        // El cajero sigue entrando con su PIN de siempre.
        Assert.True((await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("cajero", "1111"))).IsSuccessStatusCode);
    }

    [Fact]
    public async Task Quitar_el_equipo_de_una_caja_pide_el_pin_otra_vez()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync();
        var http = servicio.Fabrica.CreateClient();
        var principal = (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single();
        var dueno = await Leer<SesionDto>(await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("dueno", "3333")));
        var otra = await Leer<AltaCajaDto>(await http.PostAsJsonAsync("api/alta?tipo=caja",
            new SolicitudAltaCaja("dueno", "3333", principal.SucursalId, null, "Caja de prueba", "B", "Equipo de prueba")));
        var quitar = $"api/cajas/{otra.Caja.Id}/quitar-equipo";
        async Task<bool> TieneEquipoAsync()
        {
            await using var db = servicio.Base();
            return (await db.Cajas.AsNoTracking().SingleAsync(c => c.Id == otra.Caja.Id)).TieneEquipo;
        }

        // Sin el PIN no se quita, y no cuenta; con uno que no es, tampoco, y cuenta.
        var sinPin = await RechazoAsync(await http.PostAsJsonAsync(quitar, new SolicitudQuitarEquipo(dueno.UsuarioId)));
        Assert.Equal((RechazosDeQuitarEquipo.EscribeTuPin, RechazosDeQuitarEquipo.Pin), (sinPin.Mensaje, sinPin.Codigo));
        Assert.Equal(0, await IntentosAsync(servicio, dueno.UsuarioId));
        var malo = await RechazoAsync(await http.PostAsJsonAsync(quitar, new SolicitudQuitarEquipo(dueno.UsuarioId, "1111")));
        Assert.Equal(("Ese no es tu PIN.", RechazosDeQuitarEquipo.Pin), (malo.Mensaje, malo.Codigo));
        Assert.Equal(1, await IntentosAsync(servicio, dueno.UsuarioId));
        Assert.True(await TieneEquipoAsync());

        // Con el suyo, se quita, con su renglón en la bitácora.
        Assert.Equal(HttpStatusCode.NoContent, (await http.PostAsJsonAsync(quitar, new SolicitudQuitarEquipo(dueno.UsuarioId, "3333"))).StatusCode);
        Assert.False(await TieneEquipoAsync());
        Assert.Equal(0, await IntentosAsync(servicio, dueno.UsuarioId));
        await using var db = servicio.Base();
        Assert.Contains(await db.Bitacora.AsNoTracking().Where(b => b.CajaId == otra.Caja.Id).ToListAsync(),
            b => b.Detalle == "Quitó el equipo «Equipo de prueba» de Caja de prueba" && b.Resultado == ResultadoBitacora.Hecho);
    }

    [Fact]
    public async Task Con_la_llave_del_celular_no_se_administra_aunque_traiga_el_pin()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync();
        var http = servicio.Fabrica.CreateClient();
        var principal = (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single();
        var dueno = await Leer<SesionDto>(await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("dueno", "3333")));
        // El celular se da de alta como cualquier caja; no tiene impresora de tickets ni abre turno.
        var altaCelular = await Leer<AltaCajaDto>(await http.PostAsJsonAsync("api/alta?tipo=celular",
            new SolicitudAltaCaja("dueno", "3333", principal.SucursalId, null, "Celular de prueba", "CEL", "Equipo de prueba")));
        var celular = servicio.Fabrica.CreateClient();
        celular.DefaultRequestHeaders.Add(ClienteCaja.EncabezadoLlave, altaCelular.Llave);
        var cel = altaCelular.Caja.Id;
        // Una caja de Windows, dada de alta igual; su ventana ya preguntó qué imprimir.
        var altaPc = await Leer<AltaCajaDto>(await http.PostAsJsonAsync("api/alta?tipo=caja",
            new SolicitudAltaCaja("dueno", "3333", principal.SucursalId, null, "Caja de prueba", "B", "Equipo B de prueba")));
        var pc = servicio.Fabrica.CreateClient();
        pc.DefaultRequestHeaders.Add(ClienteCaja.EncabezadoLlave, altaPc.Llave);
        Assert.True((await pc.GetAsync($"api/cajas/{altaPc.Caja.Id}/por-imprimir?impresora=Impresora%20de%20prueba")).IsSuccessStatusCode);

        // Con la llave del celular: ni ver usuarios y permisos, ni cambiarlos, ni quitar el equipo de una caja (ni el suyo).
        var celularNo = new Func<Task<HttpResponseMessage>>[]
        {
            () => celular.GetAsync($"api/cajas/{cel}/usuarios-y-permisos?usuarioId={dueno.UsuarioId}"),
            () => celular.PutAsJsonAsync($"api/cajas/{cel}/usuarios-y-permisos/defecto",
                new SolicitudPermisoUsuario(dueno.UsuarioId, AccionControlada.Reimprimir, NivelPermiso.NoPermitido, PinDeQuienEntro: "3333")),
            () => celular.PostAsJsonAsync($"api/cajas/{cel}/usuarios-y-permisos/usuarios",
                new SolicitudNuevoUsuario(dueno.UsuarioId, "Usuario de prueba", "4545", "3333")),
            () => celular.PostAsJsonAsync($"api/cajas/{altaPc.Caja.Id}/quitar-equipo", new SolicitudQuitarEquipo(dueno.UsuarioId, "3333")),
            () => celular.PostAsJsonAsync($"api/cajas/{cel}/quitar-equipo", new SolicitudQuitarEquipo(dueno.UsuarioId, "3333")),
        };
        foreach (var pedido in celularNo)
        {
            var no = await RechazoAsync(await pedido(), HttpStatusCode.Forbidden);
            Assert.Equal((SeguridadCajas.ElCelularNoAdministra, SeguridadCajas.CodigoElCelularNoAdministra), (no.Mensaje, no.Codigo));
        }
        await using (var db = servicio.Base())
        {
            Assert.All(await db.Cajas.AsNoTracking().Where(c => c.Id == cel || c.Id == altaPc.Caja.Id).ToListAsync(), c => Assert.True(c.TieneEquipo));
            Assert.DoesNotContain(await db.Usuarios.AsNoTracking().ToListAsync(), u => u.Nombre == "Usuario de prueba");
        }
        Assert.Equal(0, await IntentosAsync(servicio, dueno.UsuarioId));

        // Lo del celular sigue igual: su copia, su estado y buscar productos.
        Assert.True((await celular.GetAsync($"api/cajas/{cel}/paquete")).IsSuccessStatusCode);
        Assert.True((await celular.GetAsync($"api/estado?caja={cel}")).IsSuccessStatusCode);

        // La caja de Windows sí: ve usuarios y permisos y, con el PIN, le quita la llave al celular.
        Assert.True((await pc.GetAsync($"api/cajas/{altaPc.Caja.Id}/usuarios-y-permisos?usuarioId={dueno.UsuarioId}")).IsSuccessStatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await pc.PostAsJsonAsync($"api/cajas/{cel}/quitar-equipo", new SolicitudQuitarEquipo(dueno.UsuarioId, "3333"))).StatusCode);
        await using var despues = servicio.Base();
        Assert.False((await despues.Cajas.AsNoTracking().SingleAsync(c => c.Id == cel)).TieneEquipo);
    }
}
