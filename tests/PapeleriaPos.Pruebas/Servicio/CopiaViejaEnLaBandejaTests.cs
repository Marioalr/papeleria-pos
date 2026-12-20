using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using PapeleriaPos.Datos;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Avisos;
using PapeleriaPos.Nucleo.Clientes;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Control;
using PapeleriaPos.Nucleo.Turnos;
using PapeleriaPos.Nucleo.Ventas;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// Con qué copia se decidió cada cosa hecha sin conexión (auditoría 2, 2G, A9-06; docs/propuestas/sesion-y-tls.md, «La copia firmada»):
/// <list type="bullet">
/// <item>la caja anota en cada cosa que va a la bandeja la versión de la copia con que la decidió, tomada al decidirla y no al subirla;</item>
/// <item>lo decidido con una copia de antes de un cambio en el usuario o los permisos de quien lo hizo o lo autorizó queda «Por revisar», un
/// renglón por turno y persona, y solo decide la versión (no la hora de la última escritura);</item>
/// <item>lo que llega sin versión, o con la de otra base, no deja nada: solo se cuenta en el registro del servicio;</item>
/// <item>un permiso que se quitó no lo cuenta esta regla: lo ve la revisión de 2B, con los permisos de hoy.</item>
/// </list>
/// </summary>
public sealed class CopiaViejaEnLaBandejaTests : IAsyncLifetime
{
    private readonly string _baseLocal = Path.Combine(Path.GetTempPath(), $"caja-copia-vieja-{Guid.NewGuid():N}.db");
    private ServicioDePrueba _servicio = null!;

    public async Task InitializeAsync() => _servicio = await ServicioDePrueba.CrearAsync();

    public async Task DisposeAsync()
    {
        await _servicio.DisposeAsync();
        ArchivosDePrueba.BorrarBase(_baseLocal);
    }

    private static async Task<T> Leer<T>(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        return (await r.Content.ReadFromJsonAsync<T>())!;
    }

    /// <summary>
    /// La caja principal sin turno abierto en el servicio (los datos ficticios pueden traer uno): lo que abra sin conexión sube como su turno.
    /// </summary>
    private async Task<CajaDto> PrincipalSinTurnoAsync()
    {
        var http = _servicio.Fabrica.CreateClient();
        var caja = (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single(c => c.Serie == Folios.SinLetra);
        var abierto = await http.GetAsync($"api/cajas/{caja.Id}/turno");
        if (abierto.StatusCode != HttpStatusCode.NoContent)
        {
            var encargado = await Leer<SesionDto>(await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("encargado", "2222")));
            await Leer<CorteDto>(await http.PostAsJsonAsync($"api/turnos/{(await Leer<TurnoDto>(abierto)).Id}/corte-z",
                new SolicitudCorteZ(encargado.UsuarioId, 0, Pin: "2222")));
        }
        return caja;
    }

    /// <summary>Lo que la caja sube con la bandeja, tal como sale (la ruta y el cuerpo), y si el servicio lo tomó.</summary>
    private sealed class Grabadora(HttpMessageHandler interno) : DelegatingHandler(interno)
    {
        public ConcurrentQueue<(string Ruta, string Json, bool Bien)> Subido { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var ruta = request.RequestUri!.AbsolutePath;
            var json = request.Method == HttpMethod.Post && ruta.StartsWith("/api/bandeja/", StringComparison.Ordinal) && request.Content is { } cuerpo
                ? await cuerpo.ReadAsStringAsync(cancellationToken)
                : null;
            var respuesta = await base.SendAsync(request, cancellationToken);
            if (json is not null)
                Subido.Enqueue((ruta, json, respuesta.IsSuccessStatusCode));
            return respuesta;
        }
    }

    /// <summary>La versión de la copia que dice lo que subió a esa ruta (por su forma: abrir el turno, una venta, el corte…).</summary>
    private static long? VersionDe(string ruta, string json) => ruta switch
    {
        "/api/bandeja/turnos" => JsonSerializer.Deserialize<TurnoContingenciaDto>(json, AlmacenLocal.Json)!.CopiaVersion,
        "/api/bandeja/ventas" => JsonSerializer.Deserialize<VentaContingenciaDto>(json, AlmacenLocal.Json)!.CopiaVersion,
        "/api/bandeja/abonos" => JsonSerializer.Deserialize<AbonoContingenciaDto>(json, AlmacenLocal.Json)!.CopiaVersion,
        "/api/bandeja/bitacora" => JsonSerializer.Deserialize<BitacoraContingenciaDto>(json, AlmacenLocal.Json)!.CopiaVersion,
        _ when ruta.EndsWith("/movimientos", StringComparison.Ordinal) => JsonSerializer.Deserialize<MovimientoContingenciaDto>(json, AlmacenLocal.Json)!.CopiaVersion,
        _ when ruta.EndsWith("/corte-z", StringComparison.Ordinal) => JsonSerializer.Deserialize<CorteContingenciaDto>(json, AlmacenLocal.Json)!.CopiaVersion,
        _ => throw new InvalidOperationException($"No se esperaba {ruta}."),
    };

    /// <summary>Qué es lo que subió, para revisar que subió de todo.</summary>
    private static string Que(string ruta) =>
        ruta.EndsWith("/movimientos", StringComparison.Ordinal) ? "movimientos" : ruta.EndsWith("/corte-z", StringComparison.Ordinal) ? "corte-z" : ruta[(ruta.LastIndexOf('/') + 1)..];

    /// <summary>
    /// Sin conexión, la caja abre el turno, cobra fiado, abona, saca efectivo, anota en la bitácora y hace el corte, todo con su copia. Antes
    /// de que suba, la copia se renueva (cambió un usuario): cada cosa sube con la versión de la copia con que se decidió, no con la de ahora.
    /// </summary>
    [Fact]
    public async Task Cada_cosa_sube_con_la_version_de_la_copia_con_que_se_decidio_aunque_se_renueve_antes_de_subir()
    {
        var caja = await PrincipalSinTurnoAsync();
        var cliente = new ClienteRegistrado { SucursalId = caja.SucursalId, Nombre = "Cliente de prueba con crédito", LimiteCreditoCentavos = 100000 };
        await using (var db = _servicio.Base())
        {
            db.ClientesRegistrados.Add(cliente);
            await db.SaveChangesAsync();
        }
        await _servicio.CatalogoAlDiaAsync();
        var red = new Interruptor(_servicio.Fabrica.Server.CreateHandler());
        var grabadora = new Grabadora(red);
        var contingencia = new Contingencia(new AlmacenLocal(_baseLocal), new HttpClient(grabadora),
            new ConexionCaja { Servicio = new Uri("http://localhost/"), CajaId = caja.Id });
        await contingencia.LatidoAsync();
        var copia = contingencia.Paquete!;
        Assert.NotNull(contingencia.Saldos);
        var cajero = copia.Usuarios.Single(u => u.Usuario == "cajero").Id;
        static long PrecioDe(ProductoVentaDto p) => p.Precios.Where(x => x.PresentacionId == null).MinBy(x => x.CantidadMinimaMilesimas)!.PrecioCentavos;
        var producto = copia.Productos.First(p => p.Precios.Any(x => x.PresentacionId == null) && PrecioDe(p) is >= 1000 and <= 20000);

        // Sin conexión: todo con la copia de la versión de ahora.
        red.Caido = true;
        await contingencia.LatidoAsync();
        Assert.False(contingencia.ServidorResponde);
        var turno = contingencia.AbrirTurno(new SolicitudTurno(caja.Id, cajero, 50000));
        contingencia.Cobrar(new SolicitudCobro(caja.Id, turno.Id, cajero, [new LineaSolicitada(producto.VarianteId, producto.Presentacion.Id, 1000)],
            [new CobroSolicitado(FormaPago.Credito, PrecioDe(producto))], Ids.Nuevo(), ClienteId: cliente.Id));
        contingencia.Abonar(new SolicitudAbono(Ids.Nuevo(), caja.Id, turno.Id, cajero, cliente.Id, FormaPago.Efectivo, 500, 500));
        contingencia.Movimiento(turno.Id, new SolicitudMovimiento(TipoMovimientoCaja.Salida, 1500, "Garrafón de agua", cajero));
        contingencia.Bitacora(new SolicitudBitacora(cajero, caja.SucursalId, caja.Id, AccionControlada.QuitarProducto, "Quitó «Producto de prueba» del ticket"));
        contingencia.CorteZ(turno.Id, new SolicitudCorteZ(cajero, 50000, Pin: "1111"));

        // Vuelve la conexión y, antes de subir, la copia se renueva: cambió un usuario.
        await using (var db = _servicio.Base())
        {
            (await db.Usuarios.SingleAsync(u => u.NombreUsuario == "encargado")).Nombre = "Encargado de prueba renombrado";
            await db.SaveChangesAsync();
        }
        await _servicio.CatalogoAlDiaAsync();
        red.Caido = false;
        await contingencia.ActualizarPaqueteAsync();
        Assert.True(contingencia.Paquete!.Version > copia.Version, $"La copia no se renovó: {contingencia.Paquete.Version}.");
        Assert.True(contingencia.Pendientes > 0);

        // Ya con la copia nueva, sube: cada cosa con la de cuando se decidió.
        await contingencia.LatidoAsync();
        contingencia.Cerrar();

        var subido = grabadora.Subido.ToList();
        Assert.All(subido, s => Assert.True(s.Bien, $"No subió {s.Ruta}: {s.Json}"));
        Assert.Equal(["abonos", "bitacora", "corte-z", "movimientos", "turnos", "ventas"], subido.Select(s => Que(s.Ruta)).Distinct().Order(StringComparer.Ordinal));
        Assert.All(subido, s => Assert.Equal(copia.Version, VersionDe(s.Ruta, s.Json)));
        Assert.Equal(0, contingencia.Pendientes);
    }

    private HttpClient Http() => _servicio.Fabrica.CreateClient();

    private static async Task Bien(HttpResponseMessage r) => Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());

    private async Task<Guid> IdAsync(string usuario)
    {
        await using var db = _servicio.Base();
        return await db.Usuarios.Where(u => u.NombreUsuario == usuario).Select(u => u.Id).SingleAsync();
    }

    /// <summary>La copia que bajaría la caja ahora, con lo último que se guardó.</summary>
    private async Task<PaqueteContingenciaDto> CopiaAsync(CajaDto caja)
    {
        await _servicio.CatalogoAlDiaAsync();
        return (await Http().GetFromJsonAsync<PaqueteContingenciaDto>($"api/cajas/{caja.Id}/paquete"))!;
    }

    /// <summary>Le cambia el PIN en el servicio: su usuario sube de versión.</summary>
    private async Task CambiarPinAsync(string usuario, string pin)
    {
        await using var db = _servicio.Base();
        (await db.Usuarios.SingleAsync(u => u.NombreUsuario == usuario)).EstablecerPin(pin);
        await db.SaveChangesAsync();
    }

    /// <summary>Los renglones de la copia vieja de esa caja.</summary>
    private async Task<List<Bitacora>> CopiasViejasAsync(Guid cajaId)
    {
        await using var db = _servicio.Base();
        return await db.Bitacora.AsNoTracking()
            .Where(b => b.CajaId == cajaId && b.Resultado == ResultadoBitacora.PorRevisar && b.Detalle.StartsWith(CopiaViejaEnLaBandeja.Inicio)).ToListAsync();
    }

    private static string Movimientos(Guid turnoId) => $"api/bandeja/turnos/{turnoId}/movimientos";

    private static MovimientoContingenciaDto Movimiento(TipoMovimientoCaja tipo, long monto, Guid quien, long? copia) =>
        new(Guid.NewGuid(), tipo, monto, "Garrafón de agua", quien, DateTime.UtcNow.AddMinutes(-5), copia);

    /// <summary>La caja principal con su base local y la red de la prueba (por localhost, como en su misma PC).</summary>
    private (Contingencia Contingencia, Interruptor Red) Caja(CajaDto caja)
    {
        var red = new Interruptor(_servicio.Fabrica.Server.CreateHandler());
        return (new Contingencia(new AlmacenLocal(_baseLocal), new HttpClient(red), new ConexionCaja { Servicio = new Uri("http://localhost/"), CajaId = caja.Id }),
            red);
    }

    /// <summary>
    /// Con la copia de después de un cambio, nada. Con la de antes de cambiarle el PIN al cajero y de dar de baja al encargado, lo que cada
    /// uno hizo en el turno queda «Por revisar»: un renglón por persona, aunque suban varias cosas y aunque se repita la subida. Va con
    /// «Hacer el corte del turno de otro» y sin monto, y dice al empezar que no es un corte; sale en «Para revisar hoy».
    /// </summary>
    [Fact]
    public async Task Lo_decidido_con_una_copia_de_antes_de_un_cambio_queda_por_revisar_una_vez_por_turno_y_persona()
    {
        var hoy = await LejosDeLaMedianoche.HoyAsync();
        var caja = await PrincipalSinTurnoAsync();
        var http = Http();
        var (cajero, encargado, dueno) = (await IdAsync("cajero"), await IdAsync("encargado"), await IdAsync("dueno"));
        var antes = await CopiaAsync(caja);
        var turno = new TurnoContingenciaDto(Guid.NewGuid(), caja.Id, cajero, 50000, DateTime.UtcNow.AddMinutes(-30), antes.Version);
        await Bien(await http.PostAsJsonAsync("api/bandeja/turnos", turno));
        Assert.Empty(await CopiasViejasAsync(caja.Id));

        await CambiarPinAsync("cajero", "4321");
        await using (var db = _servicio.Base())
        {
            (await db.Usuarios.SingleAsync(u => u.Id == encargado)).Activo = false;
            await db.SaveChangesAsync();
        }
        var despues = await CopiaAsync(caja);
        Assert.True(despues.Version > antes.Version);

        // Con la copia de después: nada.
        await Bien(await http.PostAsJsonAsync(Movimientos(turno.Id), Movimiento(TipoMovimientoCaja.Salida, 1100, cajero, despues.Version)));
        Assert.Empty(await CopiasViejasAsync(caja.Id));

        // Con la de antes: la salida, un renglón que anotó la caja, una venta y lo del encargado; la salida, dos veces.
        var salida = Movimiento(TipoMovimientoCaja.Salida, 1200, cajero, antes.Version);
        await Bien(await http.PostAsJsonAsync(Movimientos(turno.Id), salida));
        await Bien(await http.PostAsJsonAsync("api/bandeja/bitacora", new BitacoraContingenciaDto(Guid.NewGuid(), caja.SucursalId, caja.Id, cajero,
            AccionControlada.QuitarProducto, "Quitó «Producto de prueba» del ticket", null, null, ResultadoBitacora.Hecho, DateTime.UtcNow.AddMinutes(-4),
            CopiaVersion: antes.Version)));
        static long PrecioDe(ProductoVentaDto p) => p.Precios.Where(x => x.PresentacionId == null).MinBy(x => x.CantidadMinimaMilesimas)!.PrecioCentavos;
        var producto = antes.Productos.First(p => p.Precios.Any(x => x.PresentacionId == null) && PrecioDe(p) is >= 1000 and <= 20000);
        await Bien(await http.PostAsJsonAsync("api/bandeja/ventas", new VentaContingenciaDto(Guid.NewGuid(), caja.Id, turno.Id, cajero, antes.UltimoFolio + 1,
            DateTime.UtcNow.AddMinutes(-3), [new LineaContingenciaDto(producto.VarianteId, producto.Presentacion.Id, producto.Descripcion, 1000, PrecioDe(producto))],
            [new CobroSolicitado(FormaPago.Efectivo, 100000)], Serie: Folios.SinConexion(caja.Serie), CopiaVersion: antes.Version)));
        await Bien(await http.PostAsJsonAsync(Movimientos(turno.Id), Movimiento(TipoMovimientoCaja.Entrada, 1300, encargado, antes.Version)));
        await Bien(await http.PostAsJsonAsync(Movimientos(turno.Id), salida));

        var marcas = await CopiasViejasAsync(caja.Id);
        Assert.Equal(new[] { cajero, encargado }.Order(), marcas.Select(m => m.UsuarioId!.Value).Order());
        Assert.All(marcas, m =>
        {
            Assert.Equal((AccionControlada.CorteZ, (long?)null, (Guid?)null, true), (m.Accion, m.MontoCentavos, m.VentaId, m.EnContingencia));
            Assert.Equal(CopiaViejaEnLaBandeja.IdDelRenglon(turno.Id, caja.Id, hoy, m.UsuarioId!.Value), m.Id);
            Assert.Contains("en el turno de Cajero de prueba", m.Detalle);
            Assert.Contains("con una copia de antes de un cambio en su usuario o sus permisos", m.Detalle);
        });
        var paraRevisar = await Leer<ParaRevisarDto>(await http.GetAsync($"api/cajas/{caja.Id}/corte-del-dia/para-revisar?usuarioId={dueno}"));
        Assert.Equal(2, paraRevisar.Personas.SelectMany(p => p.Renglones)
            .Count(r => r.Que == QueRevisar.PorRevisar && r.Detalle.StartsWith(CopiaViejaEnLaBandeja.Inicio, StringComparison.Ordinal)));
    }

    /// <summary>
    /// Solo decide la versión (P1 del revisor): al cajero le cambian el PIN en el servicio (su usuario sube de versión) y la caja, sin
    /// conexión, sigue con la copia de antes; después alguien teclea mal su PIN en línea (cambia la hora de la última escritura, no la
    /// versión). Al subir, lo suyo de ese turno queda «Por revisar» una sola vez.
    /// </summary>
    [Fact]
    public async Task Un_PIN_cambiado_y_despues_mal_tecleado_en_linea_marca_lo_hecho_con_la_copia_de_antes_una_vez()
    {
        var caja = await PrincipalSinTurnoAsync();
        var cajero = await IdAsync("cajero");
        var (contingencia, red) = Caja(caja);
        await contingencia.LatidoAsync();
        var copia = contingencia.Paquete!.Version;
        red.Caido = true;
        await contingencia.LatidoAsync();

        await CambiarPinAsync("cajero", "4321");
        async Task<(long Version, DateTime Modificado, int Intentos)> CajeroAsync()
        {
            await using var db = _servicio.Base();
            var u = await db.Usuarios.AsNoTracking().SingleAsync(x => x.Id == cajero);
            return (u.Version, u.ModificadoUtc, u.IntentosFallidos);
        }
        var conPinNuevo = await CajeroAsync();
        Assert.True(conPinNuevo.Version > copia);

        // Sin conexión, con la copia de antes: entra con su PIN de antes, abre el turno y saca efectivo.
        Assert.Equal(cajero, contingencia.Entrar("cajero", "1111").UsuarioId);
        var turno = contingencia.AbrirTurno(new SolicitudTurno(caja.Id, cajero, 50000));
        contingencia.Movimiento(turno.Id, new SolicitudMovimiento(TipoMovimientoCaja.Salida, 1500, "Garrafón de agua", cajero));

        // En línea, alguien teclea mal su PIN: la hora de su última escritura cambia, su versión no.
        Assert.False((await Http().PostAsJsonAsync("api/sesion", new SolicitudEntrada("cajero", "0000"))).IsSuccessStatusCode);
        var trasElPinMalo = await CajeroAsync();
        Assert.Equal(conPinNuevo.Intentos + 1, trasElPinMalo.Intentos);
        Assert.True(trasElPinMalo.Modificado > conPinNuevo.Modificado);
        Assert.Equal(conPinNuevo.Version, trasElPinMalo.Version);

        red.Caido = false;
        await contingencia.LatidoAsync();
        contingencia.Cerrar();
        Assert.Equal(0, contingencia.Pendientes);
        var marca = Assert.Single(await CopiasViejasAsync(caja.Id));
        Assert.Equal(cajero, marca.UsuarioId);
        Assert.Equal(CopiaViejaEnLaBandeja.IdDelRenglon(turno.Id, caja.Id, default, cajero), marca.Id);
    }

    /// <summary>
    /// Un permiso que se quitó (P2 del revisor): por omisión el cajero no puede sacar efectivo, pero tiene el suyo que sí. La caja baja su
    /// copia, en el servicio se le quita el suyo, y sin conexión la caja lo deja con la copia de antes. Al subir, la salida queda «Por
    /// revisar» por la revisión de 2B (con los permisos de hoy ya no puede); la regla de la copia no lo cuenta (no queda nada con versión).
    /// </summary>
    [Fact]
    public async Task Un_permiso_quitado_despues_de_la_copia_lo_deja_por_revisar_la_revision_de_la_bandeja()
    {
        var caja = await PrincipalSinTurnoAsync();
        var cajero = await IdAsync("cajero");
        Guid suyo;
        await using (var db = _servicio.Base())
        {
            (await db.PermisosUsuario.SingleAsync(p => p.UsuarioId == null && p.Accion == AccionControlada.SalidaEfectivo)).Nivel = NivelPermiso.NoPermitido;
            var delCajero = await db.PermisosUsuario.SingleAsync(p => p.UsuarioId == cajero && p.Accion == AccionControlada.SalidaEfectivo);
            delCajero.Nivel = NivelPermiso.Permitido;
            suyo = delCajero.Id;
            await db.SaveChangesAsync();
        }
        await _servicio.CatalogoAlDiaAsync();
        var (contingencia, red) = Caja(caja);
        await contingencia.LatidoAsync();
        red.Caido = true;
        await contingencia.LatidoAsync();

        await using (var db = _servicio.Base())
        {
            db.PermisosUsuario.Remove(await db.PermisosUsuario.SingleAsync(p => p.Id == suyo));
            await db.SaveChangesAsync();
        }
        var turno = contingencia.AbrirTurno(new SolicitudTurno(caja.Id, cajero, 50000));
        contingencia.Movimiento(turno.Id, new SolicitudMovimiento(TipoMovimientoCaja.Salida, 1500, "Garrafón de agua", cajero));

        red.Caido = false;
        await contingencia.LatidoAsync();
        contingencia.Cerrar();
        Assert.Equal(0, contingencia.Pendientes);
        await using var revisar = _servicio.Base();
        var porRevisar = await revisar.Bitacora.AsNoTracking().Where(b => b.CajaId == caja.Id && b.Resultado == ResultadoBitacora.PorRevisar).ToListAsync();
        Assert.Contains(porRevisar, b => b.Accion == AccionControlada.SalidaEfectivo && b.UsuarioId == cajero && b.MontoCentavos == 1500
            && b.Detalle.Contains("sin el permiso"));
        Assert.DoesNotContain(porRevisar, b => b.Detalle.StartsWith(CopiaViejaEnLaBandeja.Inicio));
    }

    /// <summary>
    /// 200 cosas de una caja de antes (sin la versión de su copia), después de un cambio de PIN que con versión las marcaría: no dejan nada.
    /// «Para revisar hoy» y el «!» quedan igual, y solo se cuentan en el registro del servicio.
    /// </summary>
    [Fact]
    public async Task Lo_que_sube_sin_version_no_deja_nada_aunque_sean_200()
    {
        await LejosDeLaMedianoche.HoyAsync();
        var caja = await PrincipalSinTurnoAsync();
        var http = Http();
        var (cajero, dueno) = (await IdAsync("cajero"), await IdAsync("dueno"));
        await CambiarPinAsync("cajero", "4321");
        async Task<string> ParaRevisarAsync() =>
            JsonSerializer.Serialize(await Leer<ParaRevisarDto>(await http.GetAsync($"api/cajas/{caja.Id}/corte-del-dia/para-revisar?usuarioId={dueno}")));
        async Task<List<(string, NivelAviso, string, string)>> AvisosAsync() =>
            (await http.GetFromJsonAsync<List<AvisoDto>>($"api/sucursales/{caja.SucursalId}/avisos?cajaId={caja.Id}&usuarioId={dueno}"))!
            .Select(a => (a.Clave, a.Nivel, a.Titulo, a.Texto)).ToList();
        var (paraRevisar, avisos) = (await ParaRevisarAsync(), await AvisosAsync());

        var turno = new TurnoContingenciaDto(Guid.NewGuid(), caja.Id, cajero, 50000, DateTime.UtcNow.AddHours(-1));
        await Bien(await http.PostAsJsonAsync("api/bandeja/turnos", turno));
        for (var i = 0; i < 199; i++)
            await Bien(await http.PostAsJsonAsync(Movimientos(turno.Id), Movimiento(TipoMovimientoCaja.Entrada, 100 + i, cajero, null)));

        Assert.Empty(await CopiasViejasAsync(caja.Id));
        Assert.Equal(paraRevisar, await ParaRevisarAsync());
        Assert.Equal(avisos, await AvisosAsync());
        Assert.Equal(200, _servicio.Fabrica.Services.GetRequiredService<PapeleriaPos.Servicio.CopiaSinVersion>().Cuantas(caja.Id));
    }

    /// <summary>
    /// Una versión más nueva que la de esta base (P3) es de la copia de otra base (de antes de restaurar un respaldo más viejo): se toma como
    /// sin versión, no deja nada y se cuenta. La misma persona con una copia vieja de esta base sí queda por revisar.
    /// </summary>
    [Fact]
    public async Task Una_copia_mas_nueva_que_la_base_se_toma_como_sin_version()
    {
        var caja = await PrincipalSinTurnoAsync();
        var http = Http();
        var cajero = await IdAsync("cajero");
        var antes = await CopiaAsync(caja);
        var turno = new TurnoContingenciaDto(Guid.NewGuid(), caja.Id, cajero, 50000, DateTime.UtcNow.AddMinutes(-30), antes.Version);
        await Bien(await http.PostAsJsonAsync("api/bandeja/turnos", turno));
        await CambiarPinAsync("cajero", "4321");
        var actual = (await CopiaAsync(caja)).Version;

        await Bien(await http.PostAsJsonAsync(Movimientos(turno.Id), Movimiento(TipoMovimientoCaja.Salida, 1100, cajero, actual + 1000)));
        Assert.Empty(await CopiasViejasAsync(caja.Id));
        Assert.Equal(1, _servicio.Fabrica.Services.GetRequiredService<PapeleriaPos.Servicio.CopiaSinVersion>().Cuantas(caja.Id));

        await Bien(await http.PostAsJsonAsync(Movimientos(turno.Id), Movimiento(TipoMovimientoCaja.Salida, 1200, cajero, antes.Version)));
        Assert.Single(await CopiasViejasAsync(caja.Id));
    }

    /// <summary>Varias cosas del mismo turno y persona que suben a la vez (P5): todas entran, y queda un solo renglón.</summary>
    [Fact]
    public async Task Lo_que_sube_a_la_vez_deja_un_solo_renglon_y_todo_entra()
    {
        var caja = await PrincipalSinTurnoAsync();
        var http = Http();
        var cajero = await IdAsync("cajero");
        var antes = await CopiaAsync(caja);
        var turno = new TurnoContingenciaDto(Guid.NewGuid(), caja.Id, cajero, 50000, DateTime.UtcNow.AddMinutes(-30), antes.Version);
        await Bien(await http.PostAsJsonAsync("api/bandeja/turnos", turno));
        await CambiarPinAsync("cajero", "4321");

        var respuestas = await Task.WhenAll(Enumerable.Range(0, 6)
            .Select(i => http.PostAsJsonAsync(Movimientos(turno.Id), Movimiento(TipoMovimientoCaja.Salida, 1000 + i, cajero, antes.Version))));

        foreach (var respuesta in respuestas)
            await Bien(respuesta);
        Assert.Single(await CopiasViejasAsync(caja.Id));
        await using var db = _servicio.Base();
        Assert.Equal(6, await db.MovimientosCaja.CountAsync(m => m.TurnoId == turno.Id));
    }

    /// <summary>
    /// Otra subida que guarda el mismo renglón justo antes de que esta tome el candado de escritura (entre que lo busca y lo guarda).
    /// Desde 3F, <see cref="PosDbContext"/> abre la transacción antes de <c>base.SaveChangesAsync</c> para encadenar la huella de la bitácora;
    /// por eso se intercepta antes de <c>BEGIN IMMEDIATE</c> (<see cref="DbTransactionInterceptor"/>).
    /// </summary>
    private sealed class OtraSubidaAntes(ServicioDePrueba servicio, Bitacora suya) : DbTransactionInterceptor
    {
        public bool Guardo { get; private set; }

        public override async ValueTask<InterceptionResult<System.Data.Common.DbTransaction>> TransactionStartingAsync(
            System.Data.Common.DbConnection connection, TransactionStartingEventData eventData,
            InterceptionResult<System.Data.Common.DbTransaction> result, CancellationToken cancellationToken = default)
        {
            if (!Guardo)
            {
                Guardo = true;
                await using var otra = servicio.Base();
                otra.Bitacora.Add(suya);
                await otra.SaveChangesAsync(cancellationToken);
            }
            return result;
        }
    }

    /// <summary>
    /// Si otra subida guarda el mismo renglón entre que esta lo busca y lo guarda (P5), la base rechaza la llave repetida: esta lo encuentra
    /// guardado, lo suelta y sigue, sin fallar.
    /// </summary>
    [Fact]
    public async Task Si_otra_subida_guarda_el_mismo_renglon_a_la_vez_esta_lo_encuentra_y_sigue()
    {
        var caja = await PrincipalSinTurnoAsync();
        var id = MarcaDeUnaVez.Id($"prueba:{Guid.NewGuid():N}");
        Bitacora Renglon() => new()
        {
            Id = id, SucursalId = caja.SucursalId, CajaId = caja.Id, Accion = AccionControlada.CorteZ, Detalle = CopiaViejaEnLaBandeja.Inicio + "de prueba",
            Resultado = ResultadoBitacora.PorRevisar, FechaUtc = DateTime.UtcNow, EnContingencia = true,
        };
        var otra = new OtraSubidaAntes(_servicio, Renglon());
        var opciones = new DbContextOptionsBuilder<PosDbContext>(BaseDeDatos.Opciones($"Data Source={_servicio.Ruta};Pooling=False")).AddInterceptors(otra).Options;
        await using var db = new PosDbContext(opciones);

        Assert.False(await MarcaDeUnaVez.GuardarAsync(db, Renglon(), null));

        Assert.True(otra.Guardo);
        Assert.DoesNotContain(db.ChangeTracker.Entries(), e => e.State == EntityState.Added);
        Assert.Equal(1, await db.Bitacora.CountAsync(b => b.Id == id));
    }
}
