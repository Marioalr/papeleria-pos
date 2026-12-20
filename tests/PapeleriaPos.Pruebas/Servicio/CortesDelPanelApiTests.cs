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
using PapeleriaPos.Nucleo.Control;
using PapeleriaPos.Nucleo.Turnos;
using PapeleriaPos.Nucleo.Usuarios;
using PapeleriaPos.Nucleo.Ventas;
using PapeleriaPos.Pruebas.Datos;
using PapeleriaPos.Servicio;
using PapeleriaPos.Servicio.Central.Panel;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// Pruebas HTTP de extremo a extremo para las rutas P3 (<c>/sucursal/{id}/corte-del-dia</c> y <c>/sucursal/{id}/cortes</c>):
/// redirección sin sesión, 404 por HTTP y por sucursal ajena, cabeceras de seguridad, fechas inválidas y cero fugas de costos.
/// </summary>
public sealed partial class CortesDelPanelApiTests : IDisposable
{
    private readonly string _carpeta = Path.Combine(Path.GetTempPath(), $"pos-p3-api-{Guid.NewGuid():N}");
    private readonly RelojDePrueba _reloj = new(new DateTime(2026, 12, 19, 18, 0, 0, DateTimeKind.Utc)); // 12:00 hora México

    public CortesDelPanelApiTests() => Directory.CreateDirectory(_carpeta);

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
            s.AddSingleton<IStartupFilter>(new IpDePrueba(() => IPAddress.Parse("100.64.0.20")));
        });
    });

    private sealed class IpDePrueba(Func<IPAddress> ip) : IStartupFilter
    {
        public Action<Microsoft.AspNetCore.Builder.IApplicationBuilder> Configure(Action<Microsoft.AspNetCore.Builder.IApplicationBuilder> siguiente) => app =>
        {
            app.Use(siguiente => ctx =>
            {
                ctx.Connection.RemoteIpAddress = ip();
                return siguiente(ctx);
            });
            siguiente(app);
        };
    }

    private static HttpClient CrearClienteHttps(FabricaDePrueba fabrica)
    {
        var handler = new CookieHttpHandler(fabrica.Server.CreateHandler(), new CookieContainer());
        return new HttpClient(handler) { BaseAddress = new Uri("https://localhost") };
    }

    private sealed class CookieHttpHandler(HttpMessageHandler interno, CookieContainer cookies) : DelegatingHandler(interno)
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri is { } uri)
            {
                var header = cookies.GetCookieHeader(uri);
                if (!string.IsNullOrEmpty(header))
                    request.Headers.TryAddWithoutValidation("Cookie", header);
            }
            var respuesta = await base.SendAsync(request, cancellationToken);
            if (request.RequestUri is { } respUri && respuesta.Headers.TryGetValues("Set-Cookie", out var setCookies))
            {
                foreach (var sc in setCookies)
                    cookies.SetCookies(respUri, sc);
            }
            return respuesta;
        }
    }

    private static void AfirmarCabeceras(HttpResponseMessage respuesta)
    {
        Assert.Equal("default-src 'self'; frame-ancestors 'none'", Assert.Single(respuesta.Headers.GetValues("Content-Security-Policy")));
        Assert.Equal("no-referrer", Assert.Single(respuesta.Headers.GetValues("Referrer-Policy")));
        Assert.Equal("nosniff", Assert.Single(respuesta.Headers.GetValues("X-Content-Type-Options")));
        Assert.True(respuesta.Headers.CacheControl?.NoStore);
    }

    private async Task<Guid> SembrarSucursalConReplicaAsync()
    {
        await CentralDbContext.PrepararAsync(_carpeta);
        var enlace = new EnlaceDeSucursales(_carpeta, _reloj);
        var sucursalId = Guid.NewGuid();
        Assert.IsType<ResultadoDelEnlace.Enlazada>(
            await enlace.EnlazarAsync((await enlace.GenerarCodigoAsync()).Codigo, sucursalId, "Sucursal Centro"));

        var epoca = Guid.NewGuid();
        var replicas = new ReplicasDelCentral(_carpeta, _reloj, CentralDePrueba.CopiarPlantillaAsync);
        await replicas.CrearAsync(sucursalId, epoca, CancellationToken.None);
        var ruta = replicas.RutaDe(sucursalId);

        var recibidoUtc = _reloj.AhoraUtc.AddMinutes(-2);
        await using (var db = new PosDbContext(new DbContextOptionsBuilder<PosDbContext>().UseSqlite(ReplicasDelCentral.Cadena(ruta)).Options) { Reloj = _reloj })
        {
            var deptoId = Guid.NewGuid();
            var prodId = Guid.NewGuid();
            var varId = Guid.NewGuid();
            var presId = Guid.NewGuid();
            var cajaId = Guid.NewGuid();
            var cajeroId = Guid.NewGuid();
            var turnoId = Guid.NewGuid();

            db.Sucursales.Add(new Sucursal { Id = sucursalId, Clave = "C", Nombre = "Sucursal Centro", Activa = true });
            db.Cajas.Add(new Caja { Id = cajaId, SucursalId = sucursalId, Nombre = "Caja 1", Serie = "1", Activa = true });
            db.Usuarios.Add(new Usuario { Id = cajeroId, Nombre = "Ana", NombreUsuario = "ana", Rol = Rol.Cajero, Activo = true });
            db.Departamentos.Add(new Departamento { Id = deptoId, Nombre = "Papelería" });
            db.Productos.Add(new PapeleriaPos.Nucleo.Catalogo.Producto { Id = prodId, Nombre = "Cuaderno", DepartamentoId = deptoId, Activo = true });
            db.Variantes.Add(new Variante { Id = varId, ProductoId = prodId, Descripcion = "Raya", Activa = true });
            var pres = new Presentacion { Id = presId, VarianteId = varId, Nombre = "Pieza", EsBase = true };
            db.Presentaciones.Add(pres);
            db.Turnos.Add(new Turno { Id = turnoId, SucursalId = sucursalId, CajaId = cajaId, CajeroId = cajeroId, AbiertoUtc = _reloj.AhoraUtc.AddHours(-2), FondoCentavos = 50000 });
            await db.SaveChangesAsync();

            var pagadaUtc = _reloj.AhoraUtc.AddHours(-1);
            var venta = new Venta
            {
                SucursalId = sucursalId,
                CajaId = cajaId,
                TurnoId = turnoId,
                CajeroId = cajeroId,
                Serie = "1",
                CreadaUtc = pagadaUtc,
            };
            var linea = venta.AgregarProducto(
                new ProductoEnVenta(varId, "Cuaderno", Impuesto.Iva16, UnidadBase.Pieza, LlevaInventario: false),
                pres,
                Cantidad.Piezas(1),
                [new Precio { VarianteId = varId, PresentacionId = presId, CantidadMinima = Cantidad.Piezas(1), PrecioCentavos = 15000 }]);
            linea.CostoCentavos = 7319;
            venta.Pagar(1, [new CobroSolicitado(FormaPago.Efectivo, 15000)], pagadaUtc);
            db.Ventas.Add(venta);
            await db.SaveChangesAsync();
        }

        await using (var conexion = await replicas.AbrirAsync(sucursalId, CancellationToken.None))
        {
            await using var cmd = conexion.CreateCommand();
            cmd.CommandText = $"""
                UPDATE "{ReplicasDelCentral.TablaRecibido}"
                SET "Epoca" = $epoca, "Hasta" = 10, "RecibidoUtc" = $recibido
                WHERE "Id" = 1;
                """;
            cmd.Parameters.AddWithValue("$epoca", epoca.ToString("D"));
            cmd.Parameters.AddWithValue("$recibido", recibidoUtc.ToString("O"));
            await cmd.ExecuteNonQueryAsync();
        }

        await using (var central = new CentralDbContext(CentralDbContext.Opciones(_carpeta)))
        {
            var s = await central.Sucursales.SingleAsync(x => x.Id == sucursalId);
            s.Epoca = epoca;
            s.UltimoLoteUtc = recibidoUtc;
            central.Cuadres.Add(new CuadreDeSucursal
            {
                SucursalId = sucursalId, Epoca = epoca, Hasta = 10, FechaUtc = recibidoUtc, Resultado = "cuadra",
                CortaEnEleventa = false, CobraEnEleventa = false,
            });
            await central.SaveChangesAsync();
        }

        return sucursalId;
    }

    private async Task EntrarAsync(HttpClient cliente, string nombre, string clave, Guid sucursalId, bool verSucursal, bool verCostos)
    {
        var cuentas = new CuentasDelPanel(_carpeta, _reloj);
        var emitida = await cuentas.CrearCuentaAsync(nombre);
        Assert.IsType<ResultadoCambioContrasena.Cambiada>(
            await cuentas.EstablecerContrasenaConTemporalAsync(nombre, emitida.Temporal, clave));
        await cuentas.EstablecerPermisosAsync(nombre, sucursalId, verSucursal, verCostos);

        var get = await cliente.GetAsync("/entrar");
        var ficha = WebUtility.HtmlDecode(PatronFicha().Match(await get.Content.ReadAsStringAsync()).Groups[1].Value);
        var post = await cliente.PostAsync("/entrar", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = ficha,
            ["nombre"] = nombre,
            ["contrasena"] = clave,
        }));
        Assert.Equal(HttpStatusCode.Redirect, post.StatusCode);
    }

    [Fact]
    public async Task Rutas_P3_exigen_sesion_rechazan_http_y_respetan_permisos_de_sucursal_y_costos()
    {
        var sucursalId = await SembrarSucursalConReplicaAsync();
        using var fabrica = CrearCentral();

        // Por HTTP (puerto de los lotes): 404.
        using (var http = fabrica.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("http://localhost"), AllowAutoRedirect = false }))
        {
            Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync($"/sucursal/{sucursalId:D}/corte-del-dia")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync($"/sucursal/{sucursalId:D}/cortes")).StatusCode);
        }

        // Sin sesión: redirige a /entrar.
        using (var sinSesion = fabrica.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false }))
        {
            var r1 = await sinSesion.GetAsync($"/sucursal/{sucursalId:D}/corte-del-dia");
            Assert.Equal(HttpStatusCode.Redirect, r1.StatusCode);
            Assert.Equal("/entrar", r1.Headers.Location!.AbsolutePath);

            var r2 = await sinSesion.GetAsync($"/sucursal/{sucursalId:D}/cortes");
            Assert.Equal(HttpStatusCode.Redirect, r2.StatusCode);
            Assert.Equal("/entrar", r2.Headers.Location!.AbsolutePath);
        }

        // Sin permiso de costos: ve ventas pero NO el costo (73.19) ni la utilidad (76.81).
        using (var clienteSinCostos = CrearClienteHttps(fabrica))
        {
            await EntrarAsync(clienteSinCostos, "encargado", "clave-encargado-123", sucursalId, verSucursal: true, verCostos: false);

            var rCorte = await clienteSinCostos.GetAsync($"/sucursal/{sucursalId:D}/corte-del-dia");
            Assert.Equal(HttpStatusCode.OK, rCorte.StatusCode);
            AfirmarCabeceras(rCorte);
            var htmlCorte = await rCorte.Content.ReadAsStringAsync();
            Assert.Contains("150.00", htmlCorte);
            Assert.DoesNotContain("73.19", htmlCorte);
            Assert.DoesNotContain("76.81", htmlCorte);

            var rHist = await clienteSinCostos.GetAsync($"/sucursal/{sucursalId:D}/cortes");
            Assert.Equal(HttpStatusCode.OK, rHist.StatusCode);
            AfirmarCabeceras(rHist);
            Assert.Contains("Caja 1", await rHist.Content.ReadAsStringAsync());

            var rAjena = await clienteSinCostos.GetAsync($"/sucursal/{Guid.NewGuid():D}/corte-del-dia");
            Assert.Equal(HttpStatusCode.NotFound, rAjena.StatusCode);

            var rFechaMala = await clienteSinCostos.GetAsync($"/sucursal/{sucursalId:D}/corte-del-dia?fecha=no-es-fecha");
            Assert.Equal(HttpStatusCode.BadRequest, rFechaMala.StatusCode);
        }

        // Con permiso de costos: ve el costo (73.19) y la utilidad (76.81).
        using (var clienteConCostos = CrearClienteHttps(fabrica))
        {
            await EntrarAsync(clienteConCostos, "dueno", "clave-dueno-12345", sucursalId, verSucursal: true, verCostos: true);

            var rCorte = await clienteConCostos.GetAsync($"/sucursal/{sucursalId:D}/corte-del-dia");
            Assert.Equal(HttpStatusCode.OK, rCorte.StatusCode);
            AfirmarCabeceras(rCorte);
            var htmlCorte = await rCorte.Content.ReadAsStringAsync();
            Assert.Contains("73.19", htmlCorte);
            Assert.Contains("76.81", htmlCorte);
        }
    }
}
