using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PapeleriaPos.Datos;
using PapeleriaPos.Datos.Central;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Central;
using PapeleriaPos.Nucleo.Turnos;
using PapeleriaPos.Nucleo.Usuarios;
using PapeleriaPos.Nucleo.Ventas;
using PapeleriaPos.Pruebas.Datos;
using PapeleriaPos.Servicio;
using PapeleriaPos.Servicio.Central;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// Pruebas web y de teclado del paso P4 (Ventas, Ventas por período y Ticket) sobre el panel del central por HTTPS:
/// autenticación, permisos por sucursal y costos, ticket de otra sucursal (404), cabeceras de seguridad, CSP sin JS/CSS inline
/// y navegación por teclado (autofocus y controles etiquetados).
/// </summary>
public sealed partial class PanelVentasWebTests : IDisposable
{
    private readonly string _carpeta = Path.Combine(Path.GetTempPath(), $"pos-panel-p4-web-{Guid.NewGuid():N}");
    private readonly RelojDePrueba _reloj = new(new DateTime(2026, 12, 19, 18, 0, 0, DateTimeKind.Utc));

    public PanelVentasWebTests() => Directory.CreateDirectory(_carpeta);

    public void Dispose() => ArchivosDePrueba.BorrarCarpeta(_carpeta);

    [GeneratedRegex("name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"")]
    private static partial Regex PatronFicha();

    private FabricaDePrueba CrearCentral() => new(b =>
    {
        b.UseSetting(ModoCentral.Clave, "Central");
        b.UseSetting(ModoCentral.ClavePanel, "true");
        b.UseSetting("Central:Urls", "http://127.0.0.1:5080;https://127.0.0.1:5443");
        b.UseSetting("Datos:Carpeta", _carpeta);
        b.ConfigureTestServices(s =>
        {
            s.RemoveAll<TimeProvider>();
            s.AddSingleton<TimeProvider>(_reloj);
            s.RemoveAll<ReplicasDelCentral>();
            s.AddSingleton(p => new ReplicasDelCentral(_carpeta, _reloj, CentralDePrueba.CopiarPlantillaAsync));
        });
    });

    private async Task<(Guid SucursalId, Guid OtraSucursalId, Guid VentaId, Guid VentaAjenaId)> PrepararDatosAsync(
        bool verCostos, string usuario = "encargado", string clave = "clave-segura-123")
    {
        await CentralDbContext.PrepararAsync(_carpeta);
        var sucursalId = Guid.NewGuid();
        var otraSucursalId = Guid.NewGuid();
        var epoca = Guid.NewGuid();

        await using (var central = new CentralDbContext(CentralDbContext.Opciones(_carpeta)))
        {
            central.Sucursales.Add(new SucursalEnlazada
            {
                Id = sucursalId, Nombre = "Matriz", HuellaDeLlave = sucursalId.ToString("N"),
                Epoca = epoca, UltimoLoteUtc = _reloj.AhoraUtc, EnlazadaUtc = _reloj.AhoraUtc,
            });
            central.Cuadres.Add(new CuadreDeSucursal
            {
                SucursalId = sucursalId, Epoca = epoca, Hasta = 10, FechaUtc = _reloj.AhoraUtc,
                Resultado = CuadreDelCentral.Nombre(ResultadoDelCuadre.Cuadra),
                CortaEnEleventa = false, CobraEnEleventa = false,
            });
            await central.SaveChangesAsync();
        }

        var replicas = new ReplicasDelCentral(_carpeta, _reloj, CentralDePrueba.CopiarPlantillaAsync);
        await replicas.CrearAsync(sucursalId, epoca, CancellationToken.None);

        var ventaId = Guid.NewGuid();
        var ventaAjenaId = Guid.NewGuid();
        await using (var con = await replicas.AbrirAsync(sucursalId, CancellationToken.None))
        {
            var opciones = new DbContextOptionsBuilder<PosDbContext>().UseSqlite(con).Options;
            await using var db = new PosDbContext(opciones) { Reloj = _reloj };

            var cajaId = Guid.NewGuid();
            var cajeroId = Guid.NewGuid();
            var deptoId = Guid.NewGuid();
            var prodId = Guid.NewGuid();
            var varId = Guid.NewGuid();
            var turnoId = Guid.NewGuid();
            var pagadaUtc = new DateTime(2026, 12, 19, 17, 0, 0, DateTimeKind.Utc);

            db.Sucursales.Add(new Sucursal { Id = sucursalId, Nombre = "Matriz", Clave = "MAT" });
            db.Sucursales.Add(new Sucursal { Id = otraSucursalId, Nombre = "Otra", Clave = "OTR" });
            db.Cajas.Add(new Caja { Id = cajaId, SucursalId = sucursalId, Nombre = "Caja 1", Serie = "A", EsPrincipal = true });
            var cajero = new Usuario { Id = cajeroId, Nombre = "Ana", NombreUsuario = "ana", Rol = Rol.Cajero, SucursalId = sucursalId, Activo = true };
            cajero.EstablecerPin("1234");
            db.Usuarios.Add(cajero);

            var depto = new Departamento { Id = deptoId, Nombre = "Papelería" };
            var prod = new Producto { Id = prodId, Nombre = "Cuaderno", DepartamentoId = deptoId, Tipo = TipoProducto.Mercancia };
            var variante = new Variante { Id = varId, ProductoId = prodId, Descripcion = "Raya", UnidadBase = UnidadBase.Pieza };
            var pieza = new Presentacion { VarianteId = varId, Nombre = "Pieza", EsBase = true };
            var precio = new Precio { VarianteId = varId, PrecioCentavos = 10000 };
            db.AddRange(depto, prod, variante, pieza, precio);

            db.Turnos.Add(new Turno { Id = turnoId, SucursalId = sucursalId, CajaId = cajaId, CajeroId = cajeroId, AbiertoUtc = pagadaUtc.AddHours(-2), FondoCentavos = 50000 });

            var venta = new Venta { Id = ventaId, SucursalId = sucursalId, CajaId = cajaId, TurnoId = turnoId, CajeroId = cajeroId, Serie = "A", CreadaUtc = pagadaUtc };
            var linea = venta.AgregarProducto(new ProductoEnVenta(varId, "Cuaderno Raya", Impuesto.Iva16, UnidadBase.Pieza, true), pieza, Cantidad.Piezas(1), [precio]);
            linea.CostoCentavos = 5432;
            venta.Pagar(7, [new CobroSolicitado(FormaPago.Efectivo, venta.TotalCentavos)], pagadaUtc, alPesoDeAntes: false);
            db.Ventas.Add(venta);

            var ventaAjena = new Venta { Id = ventaAjenaId, SucursalId = otraSucursalId, CajaId = cajaId, TurnoId = turnoId, CajeroId = cajeroId, Serie = "B", CreadaUtc = pagadaUtc };
            ventaAjena.AgregarProducto(new ProductoEnVenta(varId, "Cuaderno Raya", Impuesto.Iva16, UnidadBase.Pieza, true), pieza, Cantidad.Piezas(1), [precio]);
            ventaAjena.Pagar(9, [new CobroSolicitado(FormaPago.Efectivo, ventaAjena.TotalCentavos)], pagadaUtc, alPesoDeAntes: false);
            db.Ventas.Add(ventaAjena);

            await db.SaveChangesAsync();
        }

        var cuentas = new CuentasDelPanel(_carpeta, _reloj);
        var emitida = await cuentas.CrearCuentaAsync(usuario);
        Assert.IsType<ResultadoCambioContrasena.Cambiada>(
            await cuentas.EstablecerContrasenaConTemporalAsync(usuario, emitida.Temporal, clave));
        await cuentas.EstablecerPermisosAsync(usuario, sucursalId, verSucursal: true, verCostosYGanancia: verCostos);

        return (sucursalId, otraSucursalId, ventaId, ventaAjenaId);
    }

    private static async Task<HttpClient> ClienteAutenticadoAsync(FabricaDePrueba fabrica, string usuario, string clave)
    {
        var handler = new CookieContainerHandler(fabrica.Server.CreateHandler());
        var cliente = new HttpClient(handler) { BaseAddress = new Uri("https://localhost") };
        var get = await cliente.GetAsync("/entrar");
        var ficha = WebUtility.HtmlDecode(PatronFicha().Match(await get.Content.ReadAsStringAsync()).Groups[1].Value);
        var post = await cliente.PostAsync("/entrar", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = ficha,
            ["nombre"] = usuario,
            ["contrasena"] = clave,
        }));
        Assert.Equal(HttpStatusCode.OK, post.StatusCode);
        return cliente;
    }

    private static void AfirmarCabeceras(HttpResponseMessage r)
    {
        Assert.Equal("default-src 'self'; frame-ancestors 'none'", Assert.Single(r.Headers.GetValues("Content-Security-Policy")));
        Assert.Equal("no-referrer", Assert.Single(r.Headers.GetValues("Referrer-Policy")));
        Assert.Equal("nosniff", Assert.Single(r.Headers.GetValues("X-Content-Type-Options")));
        Assert.True(r.Headers.CacheControl?.NoStore);
    }

    [Fact]
    public async Task Rutas_p4_exigen_sesion_ocultan_costos_sin_permiso_y_respetan_teclado_y_csp()
    {
        var (sucursalId, otraSucursalId, ventaId, ventaAjenaId) = await PrepararDatosAsync(verCostos: false);
        using var fabrica = CrearCentral();

        // Sin sesión: redirige a /entrar
        var anon = fabrica.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false,
        });
        foreach (var ruta in new[]
                 {
                     $"/sucursal/{sucursalId:D}/ventas",
                     $"/sucursal/{sucursalId:D}/ventas/periodo",
                     $"/sucursal/{sucursalId:D}/ventas/{ventaId:D}",
                 })
        {
            var r = await anon.GetAsync(ruta);
            Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
            Assert.StartsWith("/entrar", r.Headers.Location?.PathAndQuery ?? "");
            AfirmarCabeceras(r);
        }

        // Con sesión sin permiso de costos
        var cliente = await ClienteAutenticadoAsync(fabrica, "encargado", "clave-segura-123");

        // Sucursal no permitida -> 404
        Assert.Equal(HttpStatusCode.NotFound, (await cliente.GetAsync($"/sucursal/{otraSucursalId:D}/ventas")).StatusCode);
        // Ticket de otra sucursal -> 404
        Assert.Equal(HttpStatusCode.NotFound, (await cliente.GetAsync($"/sucursal/{sucursalId:D}/ventas/{ventaAjenaId:D}")).StatusCode);

        // Ventas (resumen)
        var rVentas = await cliente.GetAsync($"/sucursal/{sucursalId:D}/ventas");
        Assert.Equal(HttpStatusCode.OK, rVentas.StatusCode);
        AfirmarCabeceras(rVentas);
        var htmlVentas = await rVentas.Content.ReadAsStringAsync();
        Assert.Contains("Ventas · Matriz", htmlVentas);
        Assert.Contains("autofocus", htmlVentas);
        Assert.DoesNotContain("<script", htmlVentas, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("style=", htmlVentas, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Utilidad", htmlVentas);
        Assert.DoesNotContain("54.32", htmlVentas); // costo oculto

        // Ventas por período
        var rPeriodo = await cliente.GetAsync($"/sucursal/{sucursalId:D}/ventas/periodo?desde=2026-12-19&hasta=2026-12-19");
        Assert.Equal(HttpStatusCode.OK, rPeriodo.StatusCode);
        AfirmarCabeceras(rPeriodo);
        var htmlPeriodo = await rPeriodo.Content.ReadAsStringAsync();
        Assert.Contains("A-7", htmlPeriodo);
        Assert.Contains("autofocus", htmlPeriodo);
        Assert.DoesNotContain("<script", htmlPeriodo, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("style=", htmlPeriodo, StringComparison.OrdinalIgnoreCase);

        // Ticket
        var rTicket = await cliente.GetAsync($"/sucursal/{sucursalId:D}/ventas/{ventaId:D}");
        Assert.Equal(HttpStatusCode.OK, rTicket.StatusCode);
        AfirmarCabeceras(rTicket);
        var htmlTicket = await rTicket.Content.ReadAsStringAsync();
        Assert.Contains("Ticket A-7", htmlTicket);
        Assert.Contains("Cuaderno Raya", htmlTicket);
        Assert.Contains("autofocus", htmlTicket);
        Assert.DoesNotContain("<script", htmlTicket, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("style=", htmlTicket, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("54.32", htmlTicket);
    }

    [Fact]
    public async Task Ventas_con_permiso_de_costos_muestra_utilidad_y_costo()
    {
        var (sucursalId, _, _, _) = await PrepararDatosAsync(verCostos: true);
        using var fabrica = CrearCentral();
        var cliente = await ClienteAutenticadoAsync(fabrica, "encargado", "clave-segura-123");

        var r = await cliente.GetAsync($"/sucursal/{sucursalId:D}/ventas");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var html = await r.Content.ReadAsStringAsync();
        Assert.Contains("Utilidad", html);
        Assert.Contains("54.32", html); // costo visible con permiso
    }

    private sealed class CookieContainerHandler : DelegatingHandler
    {
        private readonly CookieContainer _cookies = new();

        public CookieContainerHandler(HttpMessageHandler inner) : base(inner) { }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var uri = request.RequestUri!;
            var header = _cookies.GetCookieHeader(uri);
            if (!string.IsNullOrEmpty(header))
                request.Headers.Add("Cookie", header);

            var response = await base.SendAsync(request, ct);
            if (response.Headers.TryGetValues("Set-Cookie", out var setCookies))
            {
                foreach (var sc in setCookies)
                    _cookies.SetCookies(uri, sc);
            }

            if (response.StatusCode is HttpStatusCode.Found or HttpStatusCode.Redirect or HttpStatusCode.SeeOther
                && response.Headers.Location is { } location)
            {
                var nextUri = location.IsAbsoluteUri ? location : new Uri(uri, location);
                var get = new HttpRequestMessage(HttpMethod.Get, nextUri);
                return await SendAsync(get, ct);
            }
            return response;
        }
    }
}
