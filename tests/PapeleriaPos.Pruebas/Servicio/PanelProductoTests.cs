using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using PapeleriaPos.Datos;
using PapeleriaPos.Datos.Central;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Central;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Inventario;
using PapeleriaPos.Servicio;
using EntidadProducto = PapeleriaPos.Nucleo.Catalogo.Producto;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// Pruebas de extremo a extremo de las rutas de P5 Producto en el panel del central:
/// sesión obligatoria, rechazo por HTTP y por sucursal sin permiso, cabeceras de seguridad,
/// cero fuga de costos/margen/proveedores sin <c>VerCostosYGanancia</c> y cero registro de lo buscado.
/// </summary>
public sealed partial class PanelProductoTests : IDisposable
{
    private readonly string _carpeta = Path.Combine(Path.GetTempPath(), $"pos-panel-prod-http-{Guid.NewGuid():N}");
    private readonly RelojDePrueba _reloj = new(new DateTime(2026, 12, 19, 16, 42, 0, DateTimeKind.Utc));
    private readonly RegistroEnMemoria _registro = new();

    public PanelProductoTests() => Directory.CreateDirectory(_carpeta);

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
            s.AddSingleton<ILoggerProvider>(_registro);
            s.AddSingleton<IStartupFilter>(new IpDePrueba(() => IPAddress.Parse("100.64.0.40")));
        });
    });

    private static HttpClient CrearClienteHttps(FabricaDePrueba fabrica)
    {
        var handler = new CookieHttpHandler(fabrica.Server.CreateHandler(), new CookieContainer());
        return new HttpClient(handler) { BaseAddress = new Uri("https://localhost") };
    }

    private static async Task EntrarAsync(HttpClient cliente, string nombre, string clave)
    {
        var get = await cliente.GetAsync("/entrar");
        Assert.Equal(HttpStatusCode.OK, get.StatusCode);
        var match = PatronFicha().Match(await get.Content.ReadAsStringAsync());
        Assert.True(match.Success);
        var ficha = WebUtility.HtmlDecode(match.Groups[1].Value);
        var post = await cliente.PostAsync("/entrar", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = ficha,
            ["nombre"] = nombre,
            ["contrasena"] = clave,
        }));
        Assert.Equal(HttpStatusCode.Redirect, post.StatusCode);
        Assert.Equal("/", post.Headers.Location?.OriginalString);
    }

    private static void AfirmarCabeceras(HttpResponseMessage respuesta)
    {
        Assert.True(respuesta.Headers.TryGetValues("Content-Security-Policy", out var csp));
        Assert.Equal("default-src 'self'; frame-ancestors 'none'", Assert.Single(csp));
        Assert.True(respuesta.Headers.TryGetValues("Referrer-Policy", out var refPolicy));
        Assert.Equal("no-referrer", Assert.Single(refPolicy));
        Assert.True(respuesta.Headers.TryGetValues("X-Content-Type-Options", out var nosniff));
        Assert.Equal("nosniff", Assert.Single(nosniff));
        Assert.True(respuesta.Headers.CacheControl?.NoStore);
    }

    private async Task<(Guid SucursalId, Guid OtraSucursalId, Guid ProductoId)> PrepararEscenarioAsync(bool conCuadre = true)
    {
        await CentralDbContext.PrepararAsync(_carpeta);
        var sucursalId = Guid.NewGuid();
        var otraSucursalId = Guid.NewGuid();
        var epoca = Guid.NewGuid();
        var rutaOriginal = Path.Combine(_carpeta, "tienda.db");
        var cadenaOriginal = ReplicasDelCentral.Cadena(rutaOriginal);

        var depto = new Departamento { Nombre = "Papelería" };
        var proveedor = new Proveedor { Nombre = "Proveedor Secreto SA" };
        var producto = new EntidadProducto
        {
            Nombre = "Carpeta argolla carta",
            Departamento = depto,
            Tipo = TipoProducto.Mercancia,
            Impuesto = Impuesto.Iva16,
            Activo = true,
        };
        var variante = new Variante
        {
            Producto = producto,
            Descripcion = "Azul marino",
            UnidadBase = UnidadBase.Pieza,
            Activa = true,
        };
        var presentacion = new Presentacion
        {
            Variante = variante,
            Nombre = "Pieza",
            Factor = Cantidad.Unidades(1),
            EsBase = true,
        };

        await using (var db = new PosDbContext(BaseDeDatos.Opciones(cadenaOriginal)))
        {
            await db.Database.MigrateAsync();
            db.Departamentos.Add(depto);
            db.Proveedores.Add(proveedor);
            db.Productos.Add(producto);
            db.Variantes.Add(variante);
            db.Presentaciones.Add(presentacion);
            db.CodigosBarras.Add(new CodigoBarras { Presentacion = presentacion, Codigo = "7507771112223" });
            db.Precios.Add(new Precio { Variante = variante, CantidadMinima = Cantidad.Unidades(1), PrecioCentavos = 10000 }); // $100.00
            db.Existencias.Add(new Existencia
            {
                SucursalId = sucursalId,
                VarianteId = variante.Id,
                Cantidad = Cantidad.Unidades(7),
                CostoCentavos = 7 * 6321, // promedio: $63.21 (canario de costo)
            });
            db.ProveedoresVariantes.Add(new ProveedorVariante
            {
                Proveedor = proveedor,
                VarianteId = variante.Id,
                CodigoProveedor = "PROV-SEC-99",
                UltimoCostoCentavos = 6147, // $61.47 (canario de último costo)
                UltimaCompraUtc = _reloj.AhoraUtc.AddDays(-2),
            });
            db.MovimientosInventario.Add(new MovimientoInventario
            {
                SucursalId = sucursalId,
                VarianteId = variante.Id,
                Tipo = TipoMovimiento.Compra,
                Cantidad = Cantidad.Unidades(7),
                CostoCentavos = 7 * 6321,
                Motivo = "Entrada prueba",
                FechaUtc = _reloj.AhoraUtc.AddDays(-1),
            });
            await db.SaveChangesAsync();
        }

        var enlace = new EnlaceDeSucursales(_carpeta, _reloj);
        Assert.IsType<ResultadoDelEnlace.Enlazada>(
            await enlace.EnlazarAsync((await enlace.GenerarCodigoAsync()).Codigo, sucursalId, "Sucursal 2"));
        Assert.IsType<ResultadoDelEnlace.Enlazada>(
            await enlace.EnlazarAsync((await enlace.GenerarCodigoAsync()).Codigo, otraSucursalId, "Matriz"));

        var replicas = new ReplicasDelCentral(_carpeta, _reloj);
        var rutaReplica = replicas.RutaDe(sucursalId);
        Directory.CreateDirectory(Path.GetDirectoryName(rutaReplica)!);
        await using (var origen = new SqliteConnection(cadenaOriginal))
        {
            await origen.OpenAsync();
            await using var cmd = origen.CreateCommand();
            cmd.CommandText = $"VACUUM INTO '{rutaReplica.Replace("'", "''")}'";
            await cmd.ExecuteNonQueryAsync();
        }
        await using (var rep = new SqliteConnection(ReplicasDelCentral.Cadena(rutaReplica)))
        {
            await rep.OpenAsync();
            await using var cmd = rep.CreateCommand();
            cmd.CommandText = $"""
                CREATE TABLE IF NOT EXISTS "{ReplicasDelCentral.TablaRecibido}" (
                    "Id" INTEGER PRIMARY KEY,
                    "Sucursal" TEXT NOT NULL,
                    "Epoca" TEXT NOT NULL,
                    "Hasta" INTEGER NOT NULL,
                    "RecibidoUtc" TEXT NULL
                );
                INSERT OR REPLACE INTO "{ReplicasDelCentral.TablaRecibido}" ("Id", "Sucursal", "Epoca", "Hasta", "RecibidoUtc")
                VALUES (1, $sucursal, $epoca, 15, $recibido);
                """;
            cmd.Parameters.AddWithValue("$sucursal", sucursalId.ToString("D"));
            cmd.Parameters.AddWithValue("$epoca", epoca.ToString("D"));
            cmd.Parameters.AddWithValue("$recibido", _reloj.AhoraUtc.AddMinutes(-2).ToString("O"));
            await cmd.ExecuteNonQueryAsync();
        }

        await using (var central = new CentralDbContext(CentralDbContext.Opciones(_carpeta)))
        {
            var s = await central.Sucursales.SingleAsync(x => x.Id == sucursalId);
            s.Epoca = epoca;
            s.UltimoLoteUtc = _reloj.AhoraUtc.AddMinutes(-2);
            if (conCuadre)
            {
                central.Cuadres.Add(new CuadreDeSucursal
                {
                    SucursalId = sucursalId,
                    Epoca = epoca,
                    Hasta = 15,
                    FechaUtc = _reloj.AhoraUtc.AddMinutes(-10),
                    Resultado = "cuadra",
                    CortaEnEleventa = true,
                    CobraEnEleventa = true,
                });
            }
            await central.SaveChangesAsync();
        }

        var cuentas = new CuentasDelPanel(_carpeta, _reloj);
        var sinCostos = await cuentas.CrearCuentaAsync("sincostos");
        Assert.IsType<ResultadoCambioContrasena.Cambiada>(
            await cuentas.EstablecerContrasenaConTemporalAsync("sincostos", sinCostos.Temporal, "ClaveSinCostos#1"));
        await cuentas.EstablecerPermisosAsync("sincostos", sucursalId, verSucursal: true, verCostosYGanancia: false);

        var conCostos = await cuentas.CrearCuentaAsync("concostos");
        Assert.IsType<ResultadoCambioContrasena.Cambiada>(
            await cuentas.EstablecerContrasenaConTemporalAsync("concostos", conCostos.Temporal, "ClaveConCostos#1"));
        await cuentas.EstablecerPermisosAsync("concostos", sucursalId, verSucursal: true, verCostosYGanancia: true);

        return (sucursalId, otraSucursalId, producto.Id);
    }

    [Fact]
    public async Task Rutas_de_producto_exigen_sesion_https_y_permiso_de_sucursal()
    {
        var (sucursalId, otraSucursalId, productoId) = await PrepararEscenarioAsync();
        await using var fabrica = CrearCentral();
        using var cliente = CrearClienteHttps(fabrica);
        using var clienteHttp = fabrica.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("http://localhost"),
            AllowAutoRedirect = false,
        });

        // Sin sesión: redirige a /entrar.
        var r1 = await cliente.GetAsync($"/sucursal/{sucursalId:D}/productos");
        Assert.Equal(HttpStatusCode.Redirect, r1.StatusCode);
        Assert.Equal("/entrar", RutaDe(r1.Headers.Location));
        AfirmarCabeceras(r1);

        var r2 = await cliente.GetAsync($"/sucursal/{sucursalId:D}/productos/{productoId:D}");
        Assert.Equal(HttpStatusCode.Redirect, r2.StatusCode);
        Assert.Equal("/entrar", RutaDe(r2.Headers.Location));
        AfirmarCabeceras(r2);

        // Por HTTP: 404.
        Assert.Equal(HttpStatusCode.NotFound, (await clienteHttp.GetAsync($"/sucursal/{sucursalId:D}/productos")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await clienteHttp.GetAsync($"/sucursal/{sucursalId:D}/productos/{productoId:D}")).StatusCode);

        // Con sesión, otra sucursal sin permiso -> 404.
        await EntrarAsync(cliente, "sincostos", "ClaveSinCostos#1");
        var otraResp = await cliente.GetAsync($"/sucursal/{otraSucursalId:D}/productos");
        Assert.Equal(HttpStatusCode.NotFound, otraResp.StatusCode);
        AfirmarCabeceras(otraResp);

        // Producto inexistente -> 404.
        var missingResp = await cliente.GetAsync($"/sucursal/{sucursalId:D}/productos/{Guid.NewGuid():D}");
        Assert.Equal(HttpStatusCode.NotFound, missingResp.StatusCode);
        AfirmarCabeceras(missingResp);
    }

    [Fact]
    public async Task Sin_permiso_de_costos_no_aparecen_costos_margen_ni_proveedores_en_el_html_y_no_registra_busqueda()
    {
        var (sucursalId, _, productoId) = await PrepararEscenarioAsync();
        await using var fabrica = CrearCentral();

        // 1. Cuenta SIN permiso de costos.
        using var clienteSin = CrearClienteHttps(fabrica);
        await EntrarAsync(clienteSin, "sincostos", "ClaveSinCostos#1");

        const string BusquedaCanario = "carpeta argolla canario";
        var listaResp = await clienteSin.GetAsync($"/sucursal/{sucursalId:D}/productos?q={Uri.EscapeDataString("carpeta")}");
        Assert.Equal(HttpStatusCode.OK, listaResp.StatusCode);
        AfirmarCabeceras(listaResp);
        var listaHtml = WebUtility.HtmlDecode(await listaResp.Content.ReadAsStringAsync());
        Assert.Contains("Carpeta argolla carta", listaHtml);
        Assert.Contains("$100.00", listaHtml);
        Assert.Contains("7", listaHtml);
        Assert.DoesNotContain("63.21", listaHtml);
        Assert.DoesNotContain("61.47", listaHtml);
        Assert.DoesNotContain("Proveedor Secreto SA", listaHtml);

        var fichaSinResp = await clienteSin.GetAsync($"/sucursal/{sucursalId:D}/productos/{productoId:D}?q=carpeta");
        Assert.Equal(HttpStatusCode.OK, fichaSinResp.StatusCode);
        AfirmarCabeceras(fichaSinResp);
        var fichaSinHtml = WebUtility.HtmlDecode(await fichaSinResp.Content.ReadAsStringAsync());
        Assert.Contains("Carpeta argolla carta", fichaSinHtml);
        Assert.Contains("7507771112223", fichaSinHtml);
        Assert.DoesNotContain("Costo promedio", fichaSinHtml);
        Assert.DoesNotContain("Último costo", fichaSinHtml);
        Assert.DoesNotContain("Margen", fichaSinHtml);
        Assert.DoesNotContain("Proveedores y costos", fichaSinHtml);
        Assert.DoesNotContain("63.21", fichaSinHtml);
        Assert.DoesNotContain("61.47", fichaSinHtml);
        Assert.DoesNotContain("36.8 %", fichaSinHtml);
        Assert.DoesNotContain("Proveedor Secreto SA", fichaSinHtml);
        Assert.DoesNotContain("PROV-SEC-99", fichaSinHtml);

        // Búsqueda con texto canario: nunca debe aparecer en los logs.
        _ = await clienteSin.GetAsync($"/sucursal/{sucursalId:D}/productos?q={Uri.EscapeDataString(BusquedaCanario)}");
        Assert.DoesNotContain(BusquedaCanario, string.Join("\n", _registro.Textos), StringComparison.OrdinalIgnoreCase);

        // 2. Cuenta CON permiso de costos.
        using var clienteCon = CrearClienteHttps(fabrica);
        await EntrarAsync(clienteCon, "concostos", "ClaveConCostos#1");
        var fichaConResp = await clienteCon.GetAsync($"/sucursal/{sucursalId:D}/productos/{productoId:D}");
        Assert.Equal(HttpStatusCode.OK, fichaConResp.StatusCode);
        AfirmarCabeceras(fichaConResp);
        var fichaConHtml = WebUtility.HtmlDecode(await fichaConResp.Content.ReadAsStringAsync());
        Assert.Contains("Costo promedio", fichaConHtml);
        Assert.Contains("63.21", fichaConHtml);
        Assert.Contains("Margen", fichaConHtml);
        Assert.Contains("36.8 %", fichaConHtml);
        Assert.Contains("Proveedor Secreto SA", fichaConHtml);
        Assert.Contains("61.47", fichaConHtml);
    }

    [Fact]
    public async Task Sucursal_sin_cuadre_muestra_franja_y_no_abre_buscador()
    {
        var (sucursalId, _, _) = await PrepararEscenarioAsync(conCuadre: false);
        await using var fabrica = CrearCentral();
        using var cliente = CrearClienteHttps(fabrica);
        await EntrarAsync(cliente, "sincostos", "ClaveSinCostos#1");

        var resp = await cliente.GetAsync($"/sucursal/{sucursalId:D}/productos");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        AfirmarCabeceras(resp);
        var html = WebUtility.HtmlDecode(await resp.Content.ReadAsStringAsync());
        Assert.Contains("Todavía no ha terminado de subir", html);
        Assert.Contains("todavía no se pueden abrir", html);
        Assert.DoesNotContain("id=\"producto-buscar\"", html);
    }

    private static string RutaDe(Uri? uri) =>
        uri is null ? "" : uri.IsAbsoluteUri ? uri.AbsolutePath : uri.OriginalString.Split('?')[0];

    private sealed class IpDePrueba(Func<IPAddress> obtener) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((ctx, sig) =>
            {
                ctx.Connection.RemoteIpAddress = obtener();
                return sig(ctx);
            });
            next(app);
        };
    }

    private sealed class CookieHttpHandler(HttpMessageHandler interno, CookieContainer cookies) : DelegatingHandler(interno)
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var uri = request.RequestUri!;
            var cabecera = cookies.GetCookieHeader(uri);
            if (!string.IsNullOrEmpty(cabecera))
                request.Headers.TryAddWithoutValidation("Cookie", cabecera);
            var respuesta = await base.SendAsync(request, ct);
            if (respuesta.Headers.TryGetValues("Set-Cookie", out var valores))
                foreach (var valor in valores)
                    cookies.SetCookies(uri, valor);
            return respuesta;
        }
    }
}
