using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Clientes;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Control;
using PapeleriaPos.Nucleo.Turnos;
using PapeleriaPos.Nucleo.Ventas;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// Con qué copia se decidió cada cosa hecha sin conexión (auditoría 2, 2G, A9-06; docs/propuestas/sesion-y-tls.md, «La copia firmada»): la
/// caja anota en cada cosa que va a la bandeja la versión de la copia con que la decidió, tomada al decidirla y no al subirla.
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
}
