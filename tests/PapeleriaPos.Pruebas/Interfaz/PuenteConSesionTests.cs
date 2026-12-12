using System.Net.Http.Json;
using System.Reflection;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Usuarios;
using PapeleriaPos.Pruebas.Servicio;
using PapeleriaPos.Servicio;

namespace PapeleriaPos.Pruebas.Interfaz;

/// <summary>
/// El puente de eleventa lleva la sesión de quien entró (revisión del #365). Antes iba sin ella: todo lo que hace una persona en él contestaba
/// «Pon tu PIN para seguir» en cualquier caja, y no salía el recuadro. Las pruebas de siempre no lo veían porque van sin dirección, y sin
/// dirección el anfitrión de las pruebas no revisa la sesión; estas van por localhost, con dirección, como la ventana de la caja principal.
/// Cada método de <see cref="ClientePuente"/> está en una de dos listas: los que llevan a quien hace la acción (el filtro la compara con la
/// sesión) y las consultas sin persona (pasan sin sesión). Uno nuevo hace fallar la prueba hasta ponerlo en una.
/// </summary>
public sealed class PuenteConSesionTests
{
    /// <summary>Lo que contesta el filtro de la sesión, no la ruta.</summary>
    private static readonly string[] DelFiltro =
    [
        SesionEnLasRutas.CodigoSesionRequerida, SesionEnLasRutas.CodigoSesionVencida, SesionEnLasRutas.CodigoOtraPersona,
        SesionEnLasRutas.CodigoSinPersona, SesionEnLasRutas.CodigoElCelularNoHablaPorNadie, PinDeQuienAdministra.CodigoPonloAntes,
    ];

    /// <summary>Lo que hace una persona en el puente: con quién lo hace (<c>u</c>), sobre algo que no existe (el filtro va antes).</summary>
    private static List<(string Metodo, Func<ClientePuente, Guid, Task> Hacer)> ConPersona(Guid cajaId)
    {
        var algo = Guid.NewGuid();
        return
        [
            (nameof(ClientePuente.DevolverAsync), (p, u) => p.DevolverAsync(1, new SolicitudDevolucion(u, cajaId, "prueba", []))),
            (nameof(ClientePuente.AnotarAManoAsync), (p, u) => p.AnotarAManoAsync(algo, new SolicitudAnotadoAMano(u, null))),
            (nameof(ClientePuente.ReintentarRecepcionAsync), (p, u) => p.ReintentarRecepcionAsync(algo, new SolicitudRevision(u, null))),
            (nameof(ClientePuente.NoVaAEleventaAsync), (p, u) => p.NoVaAEleventaAsync(algo, new SolicitudRevision(u, null))),
            (nameof(ClientePuente.QuitarDeLaRecepcionAsync), (p, u) => p.QuitarDeLaRecepcionAsync(algo, Guid.NewGuid(), new SolicitudRevision(u, null))),
            (nameof(ClientePuente.DejarPorRevisarAsync), (p, u) => p.DejarPorRevisarAsync(algo, new SolicitudRevision(u, null))),
            (nameof(ClientePuente.ResolverAManoAsync), (p, u) => p.ResolverAManoAsync(algo, new SolicitudRevision(u, null))),
            (nameof(ClientePuente.ReanudarAsync), (p, u) => p.ReanudarAsync(new SolicitudReanudarPuente(u, cajaId, null))),
            (nameof(ClientePuente.VueltaRevisadaAsync), (p, u) => p.VueltaRevisadaAsync(algo, new SolicitudRevision(u, null))),
            (nameof(ClientePuente.RevisionAManoAsync), (p, u) => p.RevisionAManoAsync(algo, u)),
            (nameof(ClientePuente.DecidirAManoAsync), (p, u) => p.DecidirAManoAsync(algo, new SolicitudDecisionAMano(u, null))),
        ];
    }

    /// <summary>Las consultas sin persona: el folio y el ticket de eleventa, la pantalla del puente y las anotaciones de un envío.</summary>
    private static readonly List<(string Metodo, Func<ClientePuente, Task> Hacer)> SinPersona =
    [
        (nameof(ClientePuente.FolioAsync), p => p.FolioAsync(1)),
        (nameof(ClientePuente.TicketAsync), p => p.TicketAsync(1)),
        (nameof(ClientePuente.PantallaAsync), p => p.PantallaAsync()),
        (nameof(ClientePuente.AnotacionesAsync), p => p.AnotacionesAsync(Guid.NewGuid())),
    ];

    [Fact]
    public void Cada_metodo_del_puente_esta_en_una_de_las_dos_listas()
    {
        var metodos = typeof(ClientePuente).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(m => typeof(Task).IsAssignableFrom(m.ReturnType)).Select(m => m.Name).ToHashSet();
        var listados = ConPersona(Guid.Empty).Select(x => x.Metodo).Concat(SinPersona.Select(x => x.Metodo)).ToHashSet();
        Assert.True(metodos.SetEquals(listados),
            $"Sin lista: {string.Join(", ", metodos.Except(listados))}; ya no existen: {string.Join(", ", listados.Except(metodos))}");
    }

    /// <summary>
    /// Con la sesión buena, el filtro deja pasar cada cosa que hace la persona (lo que conteste la ruta sobre algo que no existe es suyo);
    /// con el id de otra persona, «otra-persona». Las consultas sin persona pasan con la sesión y sin ella.
    /// </summary>
    [Fact]
    public async Task Con_la_sesion_buena_el_filtro_deja_pasar_lo_de_la_persona_y_con_otra_persona_no()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync();
        var (red, caja, conexion) = await PrincipalAsync(servicio);
        var (cajeroId, encargadoId) = (await IdAsync(servicio, "cajero"), await IdAsync(servicio, "encargado"));
        var cliente = new ClienteCaja(red.DesdeEstaPc(), conexion);
        await cliente.EntrarAsync(caja.Id, cajeroId, "1111");
        var puente = new ClientePuente(red.DesdeEstaPc(), conexion, cliente.Sesion);

        foreach (var (metodo, hacer) in ConPersona(caja.Id))
        {
            if (await ErrorDeAsync(() => hacer(puente, cajeroId)) is { } suyo)
                Assert.False(DelFiltro.Contains(suyo.Codigo), $"{metodo}: el filtro contestó {suyo.Estado} {suyo.Codigo} con la sesión buena");
            var otra = await ErrorDeAsync(() => hacer(puente, encargadoId));
            Assert.True(otra is { Estado: 403, Codigo: SesionEnLasRutas.CodigoOtraPersona }, $"{metodo}: con otra persona, {otra?.Estado} {otra?.Codigo}");
            Assert.NotNull(cliente.Sesion.Texto);
        }
        foreach (var (metodo, hacer) in SinPersona)
        {
            if (await ErrorDeAsync(() => hacer(puente)) is { } conSesion)
                Assert.False(DelFiltro.Contains(conSesion.Codigo), $"{metodo}: el filtro contestó {conSesion.Estado} {conSesion.Codigo}");
        }
        var sinSesion = new ClientePuente(red.DesdeEstaPc(), conexion, new SesionDelCircuito());
        foreach (var (metodo, hacer) in SinPersona)
        {
            if (await ErrorDeAsync(() => hacer(sinSesion)) is { } sinElla)
                Assert.False(DelFiltro.Contains(sinElla.Codigo), $"{metodo} sin sesión: el filtro contestó {sinElla.Estado} {sinElla.Codigo}");
        }
    }

    /// <summary>
    /// Con la sesión cerrada en la caja principal, cada cosa que hace la persona contesta 401, dice que primero va el PIN y avisa que se perdió
    /// la sesión: así sale «Pon tu PIN para seguir» (PantallaCaja). Sin la sesión del puente, antes, salía el mensaje y no el recuadro.
    /// </summary>
    [Fact]
    public async Task Con_la_sesion_cerrada_cada_una_dice_que_primero_va_el_pin_y_levanta_el_recuadro()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync();
        var (red, caja, conexion) = await PrincipalAsync(servicio);
        var cajeroId = await IdAsync(servicio, "cajero");
        var cliente = new ClienteCaja(red.DesdeEstaPc(), conexion);
        var puente = new ClientePuente(red.DesdeEstaPc(), conexion, cliente.Sesion);
        var perdidas = new List<string>();
        cliente.Sesion.SePerdio += perdidas.Add;

        foreach (var (metodo, hacer) in ConPersona(caja.Id))
        {
            await cliente.EntrarAsync(caja.Id, cajeroId, "1111");
            red.Services.GetRequiredService<SesionesDeLaTienda>().CerrarDe(cajeroId);
            perdidas.Clear();
            var error = await ErrorDeAsync(() => hacer(puente, cajeroId));
            Assert.True(error is { Estado: 401 }, $"{metodo}: {error?.Estado} {error?.Codigo}");
            Assert.Equal(Transporte.NoSeHizoPorElPin, error!.Message);
            Assert.Equal([SesionEnLasRutas.CodigoSesionVencida], perdidas);
            Assert.Null(cliente.Sesion.Texto);
        }
    }

    private static async Task<ErrorCaja?> ErrorDeAsync(Func<Task> hacer)
    {
        try
        {
            await hacer().WaitAsync(TimeSpan.FromSeconds(30));
            return null;
        }
        catch (ErrorCaja ex)
        {
            return ex;
        }
    }

    internal static async Task<Guid> IdAsync(ServicioDePrueba servicio, string usuario)
    {
        await using var db = servicio.Base();
        return await db.Usuarios.Where(u => u.NombreUsuario == usuario).Select(u => u.Id).SingleAsync();
    }

    /// <summary>La caja principal dada de alta en su misma PC, que habla con su servicio por localhost, con dirección y con su llave.</summary>
    internal static async Task<(WebApplicationFactory<Program> Red, CajaDto Caja, ConexionCaja Conexion)> PrincipalAsync(ServicioDePrueba servicio)
    {
        var red = servicio.ConDirecciones();
        var caja = (await red.DesdeEstaPc().GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.First(c => c.Serie == "");
        var alta = await red.DesdeEstaPc().PostAsJsonAsync("api/alta?tipo=caja",
            new SolicitudAltaCaja("dueno", "3333", caja.SucursalId, caja.Id, null, null, "PC-PRINCIPAL"));
        Assert.True(alta.IsSuccessStatusCode, await alta.Content.ReadAsStringAsync());
        var llave = (await alta.Content.ReadFromJsonAsync<AltaCajaDto>())!.Llave;
        return (red, caja, new ConexionCaja { Servicio = new Uri("http://localhost:5080/"), CajaId = caja.Id, Llave = llave });
    }
}
