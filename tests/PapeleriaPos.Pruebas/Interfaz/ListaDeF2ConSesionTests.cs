using Microsoft.Extensions.DependencyInjection;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Pruebas.Servicio;
using PapeleriaPos.Servicio;

namespace PapeleriaPos.Pruebas.Interfaz;

/// <summary>
/// La última lista de F2 es de quien la vio y es del circuito: sobrevive al cambio de cajera. Revisión del #365 (Q1): el chip de arriba
/// la volvía a leer con el id guardado, así que con otra persona adentro el filtro contestaba 403 (otra-persona, sin decir nada), y con
/// la sesión cerrada su 401 levantaba «Pon tu PIN para seguir» desde el reloj. Van por localhost, con dirección: sin ella el anfitrión de
/// las pruebas no revisa la sesión.
/// </summary>
public sealed class ListaDeF2ConSesionTests
{
    [Fact]
    public async Task La_lista_de_otra_persona_no_se_lee_con_su_id_y_se_olvida()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync();
        var (red, caja, conexion) = await PuenteConSesionTests.PrincipalAsync(servicio);
        var cliente = new ClienteCaja(red.DesdeEstaPc(), conexion);
        var resumen = await cliente.ResumenPorCobrarAsync(caja.SucursalId);
        var cajero = await PuenteConSesionTests.IdAsync(servicio, "cajero");
        var encargado = await PuenteConSesionTests.IdAsync(servicio, "encargado");

        await cliente.EntrarAsync(caja.Id, cajero, "1111");
        cliente.UltimaListaDeF2 = ListaDe(caja.SucursalId, cajero, resumen.FirmaDeLaSucursal - 1);
        await cliente.EntrarAsync(caja.Id, encargado, "2222");
        Assert.Equal(encargado, cliente.QuienEntro);
        Assert.Null(cliente.UltimaListaDeF2);

        // Aunque se quedara (o la guardara alguien más): poner al día no la lee con el id del cajero, la olvida.
        cliente.UltimaListaDeF2 = ListaDe(caja.SucursalId, cajero, resumen.FirmaDeLaSucursal - 1);
        await cliente.PonerAlDiaListaDeF2Async(caja.SucursalId, resumen);
        Assert.Null(cliente.UltimaListaDeF2);

        // Después de salir no hay nadie: tampoco se lee.
        cliente.UltimaListaDeF2 = ListaDe(caja.SucursalId, encargado, resumen.FirmaDeLaSucursal - 1);
        await cliente.SalirAsync();
        Assert.Null(cliente.QuienEntro);
        await cliente.PonerAlDiaListaDeF2Async(caja.SucursalId, resumen);
        Assert.Null(cliente.UltimaListaDeF2);
    }

    [Fact]
    public async Task Con_la_sesion_cerrada_poner_al_dia_no_levanta_el_recuadro()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync();
        var (red, caja, conexion) = await PuenteConSesionTests.PrincipalAsync(servicio);
        var cliente = new ClienteCaja(red.DesdeEstaPc(), conexion);
        var perdidas = new List<string>();
        cliente.Sesion.SePerdio += perdidas.Add;
        var resumen = await cliente.ResumenPorCobrarAsync(caja.SucursalId);
        var cajero = await PuenteConSesionTests.IdAsync(servicio, "cajero");

        await cliente.EntrarAsync(caja.Id, cajero, "1111");
        var guardada = ListaDe(caja.SucursalId, cajero, resumen.FirmaDeLaSucursal - 1);
        cliente.UltimaListaDeF2 = guardada;
        red.Services.GetRequiredService<SesionesDeLaTienda>().CerrarDe(cajero);
        await cliente.PonerAlDiaListaDeF2Async(caja.SucursalId, resumen);

        // De fondo: no avisa que se perdió la sesión; lo pide lo siguiente que haga la persona. La lista se queda como estaba.
        Assert.Empty(perdidas);
        Assert.Same(guardada, cliente.UltimaListaDeF2);
        Assert.Equal(cajero, cliente.QuienEntro);
    }

    [Fact]
    public async Task La_misma_persona_con_su_pin_otra_vez_sigue_con_su_lista_y_se_pone_al_dia()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync();
        var (red, caja, conexion) = await PuenteConSesionTests.PrincipalAsync(servicio);
        var cliente = new ClienteCaja(red.DesdeEstaPc(), conexion);
        var resumen = await cliente.ResumenPorCobrarAsync(caja.SucursalId);
        var cajero = await PuenteConSesionTests.IdAsync(servicio, "cajero");

        await cliente.EntrarAsync(caja.Id, cajero, "1111");
        var guardada = ListaDe(caja.SucursalId, cajero, resumen.FirmaDeLaSucursal - 1);
        cliente.UltimaListaDeF2 = guardada;
        // Como «Pon tu PIN para seguir» (PinDeQuienEntro): la misma persona entra otra vez.
        red.Services.GetRequiredService<SesionesDeLaTienda>().CerrarDe(cajero);
        await cliente.EntrarAsync(caja.Id, cajero, "1111");
        Assert.Same(guardada, cliente.UltimaListaDeF2);

        await cliente.PonerAlDiaListaDeF2Async(caja.SucursalId, resumen);
        var alDia = cliente.UltimaListaDeF2;
        Assert.NotNull(alDia);
        Assert.NotSame(guardada, alDia);
        Assert.Equal((cajero, resumen.FirmaDeLaSucursal), (alDia.UsuarioId, alDia.Firma));
    }

    private static ClienteCaja.ListaDeF2 ListaDe(Guid sucursalId, Guid usuarioId, long firma) => new(sucursalId, usuarioId, false, [], null, firma, 0);
}
