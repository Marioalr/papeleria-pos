using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Usuarios;
using PapeleriaPos.Servicio;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// La copia del celular va sin ningún hash de PIN y sin los clientes (auditoría 2, A6-11): la app no entra como persona ni guarda clientes.
/// La de una caja de Windows los lleva, también una recién dada de alta que bajó su primera copia antes de que su ventana dijera su
/// impresora: en cuanto la dice, lo que cambió le trae los usuarios con su PIN y los clientes, y sin conexión se entra con el PIN. Y si la
/// dice mientras se arma su copia completa, esa copia ya los lleva.
/// </summary>
public sealed class CopiaDelCelularTests : IDisposable
{
    private readonly string _baseLocal = Path.Combine(Path.GetTempPath(), $"caja-local-{Guid.NewGuid():N}.db");

    public void Dispose()
    {
        ArchivosDePrueba.BorrarBase(_baseLocal);
    }

    private static async Task<T> Leer<T>(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        return (await r.Content.ReadFromJsonAsync<T>())!;
    }

    private static string Cambios(Guid caja, PaqueteContingenciaDto desde) =>
        $"api/cajas/{caja}/cambios?desde={desde.Version}&existencias={desde.VersionExistencias}&base={desde.Base}&formato={desde.Formato}"
        + $"&vendidos={desde.VersionVendidos ?? 0}&elegidos={desde.VersionElegidos ?? 0}&promociones={desde.HuellaPromociones}";

    private static Task<ClienteRegistradoDto> ClienteAsync(HttpClient http, SesionDto quien, Guid sucursal, string nombre) =>
        http.PostAsJsonAsync("api/clientes", new SolicitudGuardarCliente(quien.UsuarioId, sucursal, new ClienteRegistradoDto(Guid.Empty, nombre, 0, null, true)))
            .ContinueWith(r => Leer<ClienteRegistradoDto>(r.Result)).Unwrap();

    [Fact]
    public async Task La_copia_del_celular_va_sin_pin_ni_clientes_y_la_de_una_caja_los_lleva()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync();
        var principal = servicio.Fabrica.CreateClient();
        var caja = (await principal.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single();
        var dueno = await Leer<SesionDto>(await principal.PostAsJsonAsync("api/sesion", new SolicitudEntrada("dueno", "3333")));
        var encargado = await Leer<SesionDto>(await principal.PostAsJsonAsync("api/sesion", new SolicitudEntrada("encargado", "2222")));
        await ClienteAsync(principal, encargado, caja.SucursalId, "Cliente de prueba");
        var alta = await Leer<AltaCajaDto>(await principal.PostAsJsonAsync("api/alta?tipo=celular",
            new SolicitudAltaCaja("dueno", "3333", caja.SucursalId, null, "Celular de prueba", "CEL", "Equipo de prueba")));
        var celular = servicio.Fabrica.CreateClient();
        celular.DefaultRequestHeaders.Add(ClienteCaja.EncabezadoLlave, alta.Llave);

        // La copia completa del celular: los usuarios (sus nombres, para decir quién cobró), sin ningún hash de PIN; ningún cliente.
        var paquete = await Leer<PaqueteContingenciaDto>(await celular.GetAsync($"api/cajas/{alta.Caja.Id}/paquete"));
        Assert.Contains(paquete.Usuarios, u => u.Usuario == "cajero");
        Assert.All(paquete.Usuarios, u => Assert.Equal("", u.PinHash));
        Assert.Empty(paquete.Clientes ?? []);
        Assert.Empty(paquete.Registrados ?? []);

        // Lo que cambió, igual: un usuario nuevo llega sin su hash, y un cliente nuevo no llega.
        await Leer<UsuariosYPermisosDto>(await principal.PostAsJsonAsync($"api/cajas/{caja.Id}/usuarios-y-permisos/usuarios",
            new SolicitudNuevoUsuario(dueno.UsuarioId, "Usuario de prueba", "4545", "3333")));
        await ClienteAsync(principal, encargado, caja.SucursalId, "Otro cliente de prueba");
        var cambios = await Leer<CambiosCopiaDto>(await celular.GetAsync(Cambios(alta.Caja.Id, paquete)));
        Assert.Null(cambios.PaqueteCompleto);
        Assert.Contains(cambios.Usuarios!, u => u.Nombre == "Usuario de prueba");
        Assert.All(cambios.Usuarios!, u => Assert.Equal("", u.PinHash));
        Assert.Null(cambios.Clientes);
        Assert.Null(cambios.Registrados);

        // La caja principal sí los lleva: los PIN para entrar sin conexión y los clientes.
        var suya = await Leer<PaqueteContingenciaDto>(await principal.GetAsync($"api/cajas/{caja.Id}/paquete"));
        Assert.True(Pin.Verificar("1111", suya.Usuarios.Single(u => u.Usuario == "cajero").PinHash));
        Assert.Contains(suya.Registrados!, c => c.Nombre == "Cliente de prueba");
        Assert.Contains(suya.Registrados!, c => c.Nombre == "Otro cliente de prueba");
    }

    [Fact]
    public async Task Una_caja_nueva_que_bajo_su_copia_antes_de_decir_su_impresora_entra_sin_conexion_con_el_pin()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync();
        var principal = servicio.Fabrica.CreateClient();
        var caja = (await principal.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single();
        var encargado = await Leer<SesionDto>(await principal.PostAsJsonAsync("api/sesion", new SolicitudEntrada("encargado", "2222")));
        await ClienteAsync(principal, encargado, caja.SucursalId, "Cliente de prueba");
        var alta = await Leer<AltaCajaDto>(await principal.PostAsJsonAsync("api/alta?tipo=caja",
            new SolicitudAltaCaja("dueno", "3333", caja.SucursalId, null, "Caja de prueba", "B", "Equipo de prueba")));
        // Dada de alta antes de la red cifrada: su llave no dice si es caja o celular, y vale la regla de antes (2A).
        await LlaveDeAntes.PonerAsync(servicio.Fabrica, alta.Caja.Id, alta.Llave);
        var nueva = alta.Caja.Id;
        var interruptor = new Interruptor(servicio.Fabrica.Server.CreateHandler());
        var http = new HttpClient(interruptor);
        var conexion = new ConexionCaja { Servicio = new Uri("http://localhost/"), CajaId = nueva, Llave = alta.Llave };
        var contingencia = new Contingencia(new AlmacenLocal(_baseLocal), http, conexion);
        var cliente = new ClienteCaja(http, conexion, contingencia);
        var conLlave = servicio.Fabrica.CreateClient();
        conLlave.DefaultRequestHeaders.Add(ClienteCaja.EncabezadoLlave, alta.Llave);

        // 1. Primero la copia: la caja recién dada de alta la baja antes de que su ventana pregunte qué imprimir (todavía parece celular).
        await contingencia.LatidoAsync();
        Assert.True(contingencia.EnLinea);
        var cajero = (await cliente.FichasAsync(nueva)).Single(f => f.Nombre == "Cajero de prueba");
        var primera = await Leer<PaqueteContingenciaDto>(await conLlave.GetAsync($"api/cajas/{nueva}/paquete"));
        Assert.All(primera.Usuarios, u => Assert.Equal("", u.PinHash));

        // 2. Luego su ventana pregunta qué imprimir y dice su impresora: deja de parecer celular, y lo que cambió desde su copia trae los
        // usuarios con su PIN y los clientes, sin esperar a que cambien.
        Assert.True((await conLlave.GetAsync($"api/cajas/{nueva}/por-imprimir?impresora=Impresora%20de%20prueba")).IsSuccessStatusCode);
        var cambios = await Leer<CambiosCopiaDto>(await conLlave.GetAsync(Cambios(nueva, primera)));
        Assert.Null(cambios.PaqueteCompleto);
        Assert.True(Pin.Verificar("1111", cambios.Usuarios!.Single(u => u.Usuario == "cajero").PinHash));
        Assert.Contains(cambios.Registrados!, c => c.Nombre == "Cliente de prueba");
        await contingencia.LatidoAsync();

        // 3. Sin la caja principal, el cajero entra con su PIN, con la copia.
        interruptor.Caido = true;
        await contingencia.LatidoAsync();
        Assert.False(contingencia.EnLinea);
        var sesion = await cliente.EntrarAsync(nueva, cajero.UsuarioId, "1111");
        Assert.Equal(cajero.UsuarioId, sesion.UsuarioId);
        Assert.Contains(contingencia.Clientes(), c => c.Nombre == "Cliente de prueba");
    }

    /// <summary>
    /// La copia completa se arma con la caja que había al leer su versión, no con la del principio: la ventana de una PC recién dada de alta
    /// pregunta qué imprimir y baja su copia a la vez, y si dice su impresora en medio, la copia ya la ve. Sin eso saldría como la del
    /// celular con una versión que ya incluye la impresora, y lo que cambió no volvería a traer los usuarios ni los clientes.
    /// </summary>
    [Fact]
    public async Task La_copia_completa_ve_la_impresora_que_su_ventana_dijo_mientras_se_armaba()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync();
        var principal = servicio.Fabrica.CreateClient();
        var caja = (await principal.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single();
        var encargado = await Leer<SesionDto>(await principal.PostAsJsonAsync("api/sesion", new SolicitudEntrada("encargado", "2222")));
        await ClienteAsync(principal, encargado, caja.SucursalId, "Cliente de prueba");
        var alta = await Leer<AltaCajaDto>(await principal.PostAsJsonAsync("api/alta?tipo=caja",
            new SolicitudAltaCaja("dueno", "3333", caja.SucursalId, null, "Caja de prueba", "B", "Equipo de prueba")));
        // Dada de alta antes de la red cifrada: su llave no dice si es caja o celular, y vale la regla de antes (2A).
        await LlaveDeAntes.PonerAsync(servicio.Fabrica, alta.Caja.Id, alta.Llave);
        var nueva = alta.Caja.Id;
        var conLlave = servicio.Fabrica.CreateClient();
        conLlave.DefaultRequestHeaders.Add(ClienteCaja.EncabezadoLlave, alta.Llave);
        await using var alcance = servicio.Fabrica.Services.CreateAsyncScope();
        var s = alcance.ServiceProvider;
        var db = s.GetRequiredService<PapeleriaPos.Datos.PosDbContext>();

        // La copia ya cargó la caja (todavía sin impresora: parece celular) cuando su ventana dice su impresora, desde otra petición.
        Assert.Null((await db.Cajas.FindAsync(nueva))!.ImpresoraDeTickets);
        Assert.True((await conLlave.GetAsync($"api/cajas/{nueva}/por-imprimir?impresora=Impresora%20de%20prueba")).IsSuccessStatusCode);
        var paquete = await CopiaDeLaCaja.PaqueteAsync(db, s.GetRequiredService<CatalogoEnMemoria>(), s.GetRequiredService<VersionesDeLaCopia>(), nueva,
            s.GetRequiredService<IOptions<OpcionesTicket>>().Value);

        // La versión de la copia ya incluye la impresora: lo que cambió no se la volvería a contar. Por eso la copia ya lleva los PIN y los clientes.
        await using (var base_ = servicio.Base())
            Assert.True(paquete.Version >= (await base_.Cajas.AsNoTracking().SingleAsync(c => c.Id == nueva)).Version);
        Assert.True(Pin.Verificar("1111", paquete.Usuarios.Single(u => u.Usuario == "cajero").PinHash));
        Assert.Contains(paquete.Registrados ?? [], c => c.Nombre == "Cliente de prueba");
    }

    /// <summary>
    /// De lo que decide la regla provisional (<see cref="TipoDeEquipo"/>), solo la impresora mueve la versión de la copia; el primer turno no
    /// (los turnos no van en la copia). Una caja que abre turno antes de decir su impresora ya no parece celular, pero lo que cambió todavía no
    /// le trae los usuarios; en cuanto la dice (aunque sea vacía: sin impresora), sí, con su PIN y los clientes. La ventana de una PC la dice al
    /// conocer su caja y cada 2 s mientras está abierta: en la tienda eso es cuestión de segundos.
    /// </summary>
    [Fact]
    public async Task Una_caja_que_abrio_turno_antes_de_decir_su_impresora_recibe_los_pin_al_decirla()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync();
        var principal = servicio.Fabrica.CreateClient();
        var caja = (await principal.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single();
        var encargado = await Leer<SesionDto>(await principal.PostAsJsonAsync("api/sesion", new SolicitudEntrada("encargado", "2222")));
        await ClienteAsync(principal, encargado, caja.SucursalId, "Cliente de prueba");
        var alta = await Leer<AltaCajaDto>(await principal.PostAsJsonAsync("api/alta?tipo=caja",
            new SolicitudAltaCaja("dueno", "3333", caja.SucursalId, null, "Caja de prueba", "B", "Equipo de prueba")));
        // Dada de alta antes de la red cifrada: su llave no dice si es caja o celular, y vale la regla de antes (2A).
        await LlaveDeAntes.PonerAsync(servicio.Fabrica, alta.Caja.Id, alta.Llave);
        var nueva = alta.Caja.Id;
        var conLlave = servicio.Fabrica.CreateClient();
        conLlave.DefaultRequestHeaders.Add(ClienteCaja.EncabezadoLlave, alta.Llave);

        // Baja su copia (parece celular: sin PIN) y abre su primer turno sin haber dicho su impresora: ya no parece celular.
        var primera = await Leer<PaqueteContingenciaDto>(await conLlave.GetAsync($"api/cajas/{nueva}/paquete"));
        Assert.All(primera.Usuarios, u => Assert.Equal("", u.PinHash));
        var cajero = await Leer<SesionDto>(await conLlave.PostAsJsonAsync("api/sesion", new SolicitudEntrada("cajero", "1111")));
        await Leer<TurnoDto>(await conLlave.PostAsJsonAsync("api/turnos", new SolicitudTurno(nueva, cajero.UsuarioId, 50_000, Guid.NewGuid())));
        await using (var base_ = servicio.Base())
            Assert.False(await TipoDeEquipo.EsCelularAsync(base_, nueva));

        // El turno no movió la versión: lo que cambió no trae los usuarios.
        var cambios = await Leer<CambiosCopiaDto>(await conLlave.GetAsync(Cambios(nueva, primera)));
        Assert.Null(cambios.Usuarios);

        // Dice su impresora (vacía, como una PC sin impresora de tickets): lo que cambió ya trae los usuarios con su PIN y los clientes.
        Assert.True((await conLlave.GetAsync($"api/cajas/{nueva}/por-imprimir?impresora=")).IsSuccessStatusCode);
        cambios = await Leer<CambiosCopiaDto>(await conLlave.GetAsync(Cambios(nueva, primera)));
        Assert.Null(cambios.PaqueteCompleto);
        Assert.True(Pin.Verificar("1111", cambios.Usuarios!.Single(u => u.Usuario == "cajero").PinHash));
        Assert.True(Pin.Verificar("2222", cambios.Usuarios!.Single(u => u.Usuario == "encargado").PinHash));
        Assert.Contains(cambios.Registrados!, c => c.Nombre == "Cliente de prueba");
    }
}
