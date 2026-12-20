using System.Globalization;
using System.Reflection;
using System.Security.Claims;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PapeleriaPos.Datos.Central;
using PapeleriaPos.Nucleo.Contratos;

namespace PapeleriaPos.Servicio.Central.Panel;

/// <summary>
/// Registro y rutas del panel mínimo de solo consulta del central (docs/propuestas/central-panel.md, paso P1b;
/// docs/propuestas/sesion-y-tls.md, «El navegador»): cookie ASP.NET (<c>__Host-</c>, <c>Secure</c>, <c>HttpOnly</c>,
/// <c>SameSite=Strict</c>), llaves de DataProtection persistidas en la carpeta del central, sesión en <c>central.db</c>
/// (30 min sin uso / 12 h máximo), formularios POST con ficha antifalsificación y cabeceras de seguridad en toda respuesta.
/// </summary>
public static class PanelDelCentral
{
    public const string EsquemaCookie = "PanelCentral";
    public const string NombreCookie = "__Host-PapeleriaCentralPanel";
    public const string NombreCookieAntiforgery = "__Host-PapeleriaCentralAntiforgery";
    public const string CarpetaLlaves = "llaves-panel";

    private const string ClaimCuentaId = "panel:cuenta_id";
    private const string ClaimSesionId = "panel:sesion_id";
    private const string RecursoCss = "PapeleriaPos.Servicio.Central.Panel.panel.css";

    private static readonly Lazy<byte[]> CssBytes = new(() =>
    {
        using var stream = typeof(PanelDelCentral).Assembly.GetManifestResourceStream(RecursoCss)
            ?? throw new InvalidOperationException($"Falta el recurso incrustado «{RecursoCss}».");
        using var memoria = new MemoryStream();
        stream.CopyTo(memoria);
        return memoria.ToArray();
    });

    /// <summary>Registra los servicios del panel; solo se llama cuando <c>Central:Panel</c> está encendido.</summary>
    public static void Agregar(WebApplicationBuilder builder, string carpeta)
    {
        var carpetaLlaves = Path.Combine(carpeta, CarpetaLlaves);
        ModoCentral.PrepararCarpeta(carpetaLlaves);

        builder.Services.AddRazorComponents();
        builder.Services.AddDataProtection()
            .SetApplicationName("PapeleriaPos.Central.Panel")
            .PersistKeysToFileSystem(new DirectoryInfo(carpetaLlaves));

        builder.Services.AddAntiforgery(o =>
        {
            o.Cookie.Name = NombreCookieAntiforgery;
            o.Cookie.HttpOnly = true;
            o.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            o.Cookie.SameSite = SameSiteMode.Strict;
            o.Cookie.Path = "/";
            o.Cookie.Domain = null;
            o.Cookie.IsEssential = true;
        });

        builder.Services.AddAuthentication(EsquemaCookie)
            .AddCookie(EsquemaCookie, o =>
            {
                o.Cookie.Name = NombreCookie;
                o.Cookie.HttpOnly = true;
                o.Cookie.SecurePolicy = CookieSecurePolicy.Always;
                o.Cookie.SameSite = SameSiteMode.Strict;
                o.Cookie.Path = "/";
                o.Cookie.Domain = null;
                o.Cookie.IsEssential = true;
                o.ExpireTimeSpan = CuentasDelPanel.DuracionMaximaSesion;
                o.SlidingExpiration = false;
                o.LoginPath = "/entrar";
                o.LogoutPath = "/salir";
                o.AccessDeniedPath = "/entrar";
                o.Events.OnValidatePrincipal = async contexto =>
                {
                    if (contexto.Principal is not { Identity.IsAuthenticated: true } principal
                        || !int.TryParse(principal.FindFirstValue(ClaimCuentaId), NumberStyles.Integer, CultureInfo.InvariantCulture, out var cuentaId)
                        || !Guid.TryParse(principal.FindFirstValue(ClaimSesionId), out var sesionId))
                    {
                        await RechazarAsync(contexto);
                        return;
                    }

                    // Pedir la hoja de estilos no renueva el tiempo sin uso de la sesión.
                    var actualizarActividad = !string.Equals(contexto.Request.Path.Value, "/panel.css", StringComparison.OrdinalIgnoreCase);
                    var cuentas = contexto.HttpContext.RequestServices.GetRequiredService<CuentasDelPanel>();
                    if (await cuentas.ValidarYRefrescarSesionAsync(cuentaId, sesionId, actualizarActividad, contexto.HttpContext.RequestAborted) is null)
                        await RechazarAsync(contexto);
                };
            });
        builder.Services.AddOptions<Microsoft.AspNetCore.Authentication.Cookies.CookieAuthenticationOptions>(EsquemaCookie)
            .Configure<TimeProvider>((o, reloj) => o.TimeProvider = reloj);

        builder.Services.AddAuthorization();

        builder.Services.TryAddSingleton(p => new CuentasDelPanel(
            carpeta,
            p.GetRequiredService<TimeProvider>(),
            p.GetRequiredService<ILogger<CuentasDelPanel>>()));
        builder.Services.TryAddSingleton(p => new IntentosDelPanel(
            carpeta,
            p.GetRequiredService<CuentasDelPanel>(),
            p.GetRequiredService<TimeProvider>(),
            p.GetRequiredService<ILogger<IntentosDelPanel>>()));
        builder.Services.TryAddSingleton(p => new ReplicasDelCentral(
            carpeta,
            p.GetRequiredService<TimeProvider>(),
            registro: p.GetRequiredService<ILogger<ReplicasDelCentral>>()));
        builder.Services.TryAddSingleton(p => new LecturaDeReplicas(
            p.GetRequiredService<ReplicasDelCentral>(),
            reloj: p.GetRequiredService<TimeProvider>()));
        builder.Services.TryAddSingleton(p => new CortesDelPanel(
            p.GetRequiredService<LecturaDeReplicas>(),
            p.GetRequiredService<TimeProvider>()));
        builder.Services.TryAddSingleton(p => new QueTanAlDia(
            carpeta,
            p.GetRequiredService<ReplicasDelCentral>(),
            p.GetRequiredService<TimeProvider>()));
        builder.Services.TryAddSingleton(p => new VentasDelPanel(
            p.GetRequiredService<LecturaDeReplicas>(),
            p.GetRequiredService<TimeProvider>()));
        builder.Services.TryAddSingleton(p => new ProductosDelPanel(
            p.GetRequiredService<LecturaDeReplicas>(),
            p.GetRequiredService<ILogger<ProductosDelPanel>>()));
    }

    private static async Task RechazarAsync(Microsoft.AspNetCore.Authentication.Cookies.CookieValidatePrincipalContext contexto)
    {
        contexto.RejectPrincipal();
        await contexto.HttpContext.SignOutAsync(EsquemaCookie);
    }

    /// <summary>Agrega los middlewares de HTTPS obligatorio, cabeceras de seguridad, autenticación y antifalsificación.</summary>
    public static void UsarMiddlewares(WebApplication app)
    {
        // Por el puerto http:// de los lotes, el panel no existe: contesta 404 sin tocar sesión ni cookies.
        app.Use(async (contexto, siguiente) =>
        {
            if (!contexto.Request.IsHttps && !EsRutaApiCentral(contexto.Request.Path))
            {
                contexto.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }
            await siguiente(contexto);
        });

        // Toda respuesta del panel (incluidas redirecciones, 400, 401, 405, 429 y /panel.css) lleva estas cabeceras.
        app.Use(async (contexto, siguiente) =>
        {
            if (contexto.Request.IsHttps && !EsRutaApiCentral(contexto.Request.Path))
            {
                PonerCabecerasDeSeguridad(contexto.Response.Headers);
                contexto.Response.OnStarting(() =>
                {
                    PonerCabecerasDeSeguridad(contexto.Response.Headers);
                    return Task.CompletedTask;
                });
            }
            await siguiente(contexto);
        });

        app.UseAuthentication();
        app.UseAuthorization();
        app.UseAntiforgery();
    }

    private static bool EsRutaApiCentral(PathString ruta) =>
        ruta.StartsWithSegments("/api/central", StringComparison.OrdinalIgnoreCase);

    public static void PonerCabecerasDeSeguridad(IHeaderDictionary cabeceras)
    {
        cabeceras.ContentSecurityPolicy = "default-src 'self'; frame-ancestors 'none'";
        cabeceras["Referrer-Policy"] = "no-referrer";
        cabeceras.XContentTypeOptions = "nosniff";
        cabeceras.CacheControl = "no-store";
    }

    /// <summary>Mapea las rutas HTML/POST y la hoja de estilos estática del panel.</summary>
    public static void Mapear(WebApplication app)
    {
        app.MapGet("/panel.css", () => Results.Bytes(CssBytes.Value, "text/css; charset=utf-8")).AllowAnonymous();

        app.MapGet("/", [Authorize] async (HttpContext contexto, CuentasDelPanel cuentas, QueTanAlDia alDia, IAntiforgery antiforgery) =>
        {
            if (!int.TryParse(contexto.User.FindFirstValue(ClaimCuentaId), NumberStyles.Integer, CultureInfo.InvariantCulture, out var cuentaId))
                return Results.Redirect("/entrar");

            var permitidas = await cuentas.SucursalesPermitidasAsync(cuentaId, contexto.RequestAborted);
            var estados = await alDia.ConsultarPermitidasAsync(permitidas, contexto.RequestAborted);
            var ficha = antiforgery.GetAndStoreTokens(contexto);
            var cuenta = contexto.User.Identity?.Name ?? "";
            return (IResult)new RazorComponentResult<Inicio>(new Dictionary<string, object?>
            {
                [nameof(Inicio.Cuenta)] = cuenta,
                [nameof(Inicio.Sucursales)] = estados,
                [nameof(Inicio.TokenNombre)] = ficha.FormFieldName,
                [nameof(Inicio.TokenValor)] = ficha.RequestToken,
            });
        });

        app.MapGet("/sucursal/{id:guid}", [Authorize] async (Guid id, HttpContext contexto, CuentasDelPanel cuentas, QueTanAlDia alDia, IAntiforgery antiforgery) =>
        {
            if (!int.TryParse(contexto.User.FindFirstValue(ClaimCuentaId), NumberStyles.Integer, CultureInfo.InvariantCulture, out var cuentaId))
                return Results.Redirect("/entrar");

            var pase = await cuentas.ArmarPaseAsync(cuentaId, id, contexto.RequestAborted);
            if (pase is null)
                return Results.NotFound();

            var estado = await alDia.ConsultarAsync(pase, contexto.RequestAborted);
            if (estado is null)
                return Results.NotFound();

            var ficha = antiforgery.GetAndStoreTokens(contexto);
            var cuenta = contexto.User.Identity?.Name ?? "";
            return (IResult)new RazorComponentResult<Inicio>(new Dictionary<string, object?>
            {
                [nameof(Inicio.Cuenta)] = cuenta,
                [nameof(Inicio.SucursalSeleccionada)] = estado,
                [nameof(Inicio.TokenNombre)] = ficha.FormFieldName,
                [nameof(Inicio.TokenValor)] = ficha.RequestToken,
            });
        });

        app.MapGet("/sucursal/{id:guid}/corte-del-dia", [Authorize] async (
            Guid id,
            string? fecha,
            HttpContext contexto,
            CuentasDelPanel cuentas,
            QueTanAlDia alDia,
            CortesDelPanel cortes,
            IAntiforgery antiforgery) =>
        {
            if (!int.TryParse(contexto.User.FindFirstValue(ClaimCuentaId), NumberStyles.Integer, CultureInfo.InvariantCulture, out var cuentaId))
                return Results.Redirect("/entrar");

            var pase = await cuentas.ArmarPaseAsync(cuentaId, id, contexto.RequestAborted);
            if (pase is null)
                return Results.NotFound();

            var estado = await alDia.ConsultarAsync(pase, contexto.RequestAborted);
            if (estado is null)
                return Results.NotFound();

            var hoy = cortes.Hoy;
            var dia = hoy;
            string? error = null;
            PapeleriaPos.Nucleo.Contratos.CorteDelDiaDto? corte = null;
            var status = StatusCodes.Status200OK;

            if (estado.PuedeAbrirConsultas)
            {
                if (!IntentarLeerFecha(fecha, hoy, out dia, out error))
                {
                    status = StatusCodes.Status400BadRequest;
                }
                else
                {
                    try
                    {
                        corte = await cortes.CorteDelDiaAsync(pase, dia, estado.CortaEnEleventa, contexto.RequestAborted);
                        if (corte is null)
                            return Results.NotFound();
                    }
                    catch (ArgumentException ex)
                    {
                        error = ex.Message;
                        status = StatusCodes.Status400BadRequest;
                    }
                    catch (ReplicaDanada)
                    {
                        error = "No se puede leer la copia de esta sucursal. Avísale al dueño.";
                        status = StatusCodes.Status503ServiceUnavailable;
                    }
                    catch (TimeoutException)
                    {
                        error = "La consulta tardó demasiado. Intenta de nuevo.";
                        status = StatusCodes.Status504GatewayTimeout;
                    }
                }
            }

            var ficha = antiforgery.GetAndStoreTokens(contexto);
            var cuenta = contexto.User.Identity?.Name ?? "";
            return (IResult)new RazorComponentResult<CorteDelDia>(new Dictionary<string, object?>
            {
                [nameof(CorteDelDia.Cuenta)] = cuenta,
                [nameof(CorteDelDia.Estado)] = estado,
                [nameof(CorteDelDia.Corte)] = corte,
                [nameof(CorteDelDia.FechaSeleccionada)] = dia,
                [nameof(CorteDelDia.Hoy)] = hoy,
                [nameof(CorteDelDia.Error)] = error,
                [nameof(CorteDelDia.TokenNombre)] = ficha.FormFieldName,
                [nameof(CorteDelDia.TokenValor)] = ficha.RequestToken,
            })
            { StatusCode = status };
        });

        app.MapGet("/sucursal/{id:guid}/cortes", [Authorize] async (
            Guid id,
            string? fecha,
            string? caja,
            string? cajero,
            HttpContext contexto,
            CuentasDelPanel cuentas,
            QueTanAlDia alDia,
            CortesDelPanel cortes,
            IAntiforgery antiforgery) =>
        {
            if (!int.TryParse(contexto.User.FindFirstValue(ClaimCuentaId), NumberStyles.Integer, CultureInfo.InvariantCulture, out var cuentaId))
                return Results.Redirect("/entrar");

            var pase = await cuentas.ArmarPaseAsync(cuentaId, id, contexto.RequestAborted);
            if (pase is null)
                return Results.NotFound();

            var estado = await alDia.ConsultarAsync(pase, contexto.RequestAborted);
            if (estado is null)
                return Results.NotFound();

            var hoy = cortes.Hoy;
            var dia = hoy;
            Guid? cajaId = Guid.TryParse(caja, out var parsedCaja) ? parsedCaja : null;
            Guid? cajeroId = Guid.TryParse(cajero, out var parsedCajero) ? parsedCajero : null;
            string? error = null;
            PapeleriaPos.Nucleo.Contratos.HistorialCortesDto? historial = null;
            var status = StatusCodes.Status200OK;

            if (estado.PuedeAbrirConsultas)
            {
                if (!IntentarLeerFecha(fecha, hoy, out dia, out error))
                {
                    status = StatusCodes.Status400BadRequest;
                }
                else
                {
                    try
                    {
                        historial = await cortes.HistorialAsync(pase, dia, cajaId, cajeroId, estado.CortaEnEleventa, contexto.RequestAborted);
                        if (historial is null)
                            return Results.NotFound();
                    }
                    catch (ArgumentException ex)
                    {
                        error = ex.Message;
                        status = StatusCodes.Status400BadRequest;
                    }
                    catch (ReplicaDanada)
                    {
                        error = "No se puede leer la copia de esta sucursal. Avísale al dueño.";
                        status = StatusCodes.Status503ServiceUnavailable;
                    }
                    catch (TimeoutException)
                    {
                        error = "La consulta tardó demasiado. Intenta de nuevo.";
                        status = StatusCodes.Status504GatewayTimeout;
                    }
                }
            }

            var ficha = antiforgery.GetAndStoreTokens(contexto);
            var cuenta = contexto.User.Identity?.Name ?? "";
            return (IResult)new RazorComponentResult<Cortes>(new Dictionary<string, object?>
            {
                [nameof(Cortes.Cuenta)] = cuenta,
                [nameof(Cortes.Estado)] = estado,
                [nameof(Cortes.Historial)] = historial,
                [nameof(Cortes.FechaSeleccionada)] = dia,
                [nameof(Cortes.Hoy)] = hoy,
                [nameof(Cortes.CajaSeleccionada)] = cajaId,
                [nameof(Cortes.CajeroSeleccionado)] = cajeroId,
                [nameof(Cortes.Error)] = error,
                [nameof(Cortes.TokenNombre)] = ficha.FormFieldName,
                [nameof(Cortes.TokenValor)] = ficha.RequestToken,
            })
            { StatusCode = status };
        });

        app.MapGet("/sucursal/{id:guid}/ventas", [Authorize] async (
            Guid id,
            string? periodo,
            DateOnly? fecha,
            HttpContext contexto,
            CuentasDelPanel cuentas,
            QueTanAlDia alDia,
            VentasDelPanel ventas,
            IAntiforgery antiforgery) =>
        {
            if (!int.TryParse(contexto.User.FindFirstValue(ClaimCuentaId), NumberStyles.Integer, CultureInfo.InvariantCulture, out var cuentaId))
                return Results.Redirect("/entrar");

            var pase = await cuentas.ArmarPaseAsync(cuentaId, id, contexto.RequestAborted);
            if (pase is null)
                return Results.NotFound();

            var estado = await alDia.ConsultarAsync(pase, contexto.RequestAborted);
            if (estado is null)
                return Results.NotFound();
            if (!estado.PuedeAbrirConsultas)
                return Results.Redirect($"/sucursal/{id:D}");

            var ficha = antiforgery.GetAndStoreTokens(contexto);
            var cuenta = contexto.User.Identity?.Name ?? "";
            var tipo = ParsearPeriodo(periodo);
            ReporteVentasDelPanel? resultado = null;
            string? error = null;
            var status = StatusCodes.Status200OK;
            try
            {
                resultado = await ventas.ReporteAsync(pase, tipo, fecha, estado.CobraEnEleventaEfectivo, contexto.RequestAborted);
                if (resultado is null)
                    return Results.NotFound();
            }
            catch (ArgumentException ex)
            {
                error = ex.Message;
                status = StatusCodes.Status400BadRequest;
            }
            catch (ReplicaDanada)
            {
                error = "No se puede leer la copia de esta sucursal. Avísale al dueño.";
                status = StatusCodes.Status503ServiceUnavailable;
            }
            catch (TimeoutException)
            {
                error = "La consulta tardó demasiado. Intenta con un período más corto.";
                status = StatusCodes.Status503ServiceUnavailable;
            }

            return (IResult)new RazorComponentResult<Ventas>(new Dictionary<string, object?>
            {
                [nameof(Ventas.Cuenta)] = cuenta,
                [nameof(Ventas.Estado)] = estado,
                [nameof(Ventas.Periodo)] = tipo,
                [nameof(Ventas.Fecha)] = fecha,
                [nameof(Ventas.Resultado)] = resultado,
                [nameof(Ventas.Error)] = error,
                [nameof(Ventas.TokenNombre)] = ficha.FormFieldName,
                [nameof(Ventas.TokenValor)] = ficha.RequestToken,
            })
            { StatusCode = status };
        });

        app.MapGet("/sucursal/{id:guid}/ventas/periodo", [Authorize] async (
            Guid id,
            DateOnly? desde,
            DateOnly? hasta,
            Guid? caja,
            int? pagina,
            HttpContext contexto,
            CuentasDelPanel cuentas,
            QueTanAlDia alDia,
            VentasDelPanel ventas,
            IAntiforgery antiforgery) =>
        {
            if (!int.TryParse(contexto.User.FindFirstValue(ClaimCuentaId), NumberStyles.Integer, CultureInfo.InvariantCulture, out var cuentaId))
                return Results.Redirect("/entrar");

            var pase = await cuentas.ArmarPaseAsync(cuentaId, id, contexto.RequestAborted);
            if (pase is null)
                return Results.NotFound();

            var estado = await alDia.ConsultarAsync(pase, contexto.RequestAborted);
            if (estado is null)
                return Results.NotFound();
            if (!estado.PuedeAbrirConsultas)
                return Results.Redirect($"/sucursal/{id:D}");

            var ficha = antiforgery.GetAndStoreTokens(contexto);
            var cuenta = contexto.User.Identity?.Name ?? "";
            VentasPorPeriodoDelPanel? resultado = null;
            string? error = null;
            var status = StatusCodes.Status200OK;
            try
            {
                resultado = await ventas.PorPeriodoAsync(pase, desde, hasta, caja, pagina ?? 0, estado.CobraEnEleventaEfectivo, contexto.RequestAborted);
                if (resultado is null)
                    return Results.NotFound();
            }
            catch (ArgumentException ex)
            {
                error = ex.Message;
                status = StatusCodes.Status400BadRequest;
            }
            catch (ReplicaDanada)
            {
                error = "No se puede leer la copia de esta sucursal. Avísale al dueño.";
                status = StatusCodes.Status503ServiceUnavailable;
            }
            catch (TimeoutException)
            {
                error = "La consulta tardó demasiado. Intenta con menos días.";
                status = StatusCodes.Status503ServiceUnavailable;
            }

            return (IResult)new RazorComponentResult<VentasPorPeriodo>(new Dictionary<string, object?>
            {
                [nameof(VentasPorPeriodo.Cuenta)] = cuenta,
                [nameof(VentasPorPeriodo.Estado)] = estado,
                [nameof(VentasPorPeriodo.Desde)] = desde,
                [nameof(VentasPorPeriodo.Hasta)] = hasta,
                [nameof(VentasPorPeriodo.Resultado)] = resultado,
                [nameof(VentasPorPeriodo.Error)] = error,
                [nameof(VentasPorPeriodo.TokenNombre)] = ficha.FormFieldName,
                [nameof(VentasPorPeriodo.TokenValor)] = ficha.RequestToken,
            })
            { StatusCode = status };
        });

        app.MapGet("/sucursal/{id:guid}/ventas/{ventaId:guid}", [Authorize] async (
            Guid id,
            Guid ventaId,
            HttpContext contexto,
            CuentasDelPanel cuentas,
            QueTanAlDia alDia,
            VentasDelPanel ventas,
            IAntiforgery antiforgery) =>
        {
            if (!int.TryParse(contexto.User.FindFirstValue(ClaimCuentaId), NumberStyles.Integer, CultureInfo.InvariantCulture, out var cuentaId))
                return Results.Redirect("/entrar");

            var pase = await cuentas.ArmarPaseAsync(cuentaId, id, contexto.RequestAborted);
            if (pase is null)
                return Results.NotFound();

            var estado = await alDia.ConsultarAsync(pase, contexto.RequestAborted);
            if (estado is null)
                return Results.NotFound();
            if (!estado.PuedeAbrirConsultas)
                return Results.Redirect($"/sucursal/{id:D}");

            TicketDelPanel? detalle;
            try
            {
                detalle = await ventas.TicketAsync(pase, ventaId, contexto.RequestAborted);
            }
            catch (ReplicaDanada)
            {
                return Results.Text("No se puede leer la copia de esta sucursal. Avísale al dueño.", "text/plain; charset=utf-8",
                    statusCode: StatusCodes.Status503ServiceUnavailable);
            }
            catch (TimeoutException)
            {
                return Results.Text("La consulta tardó demasiado.", "text/plain; charset=utf-8",
                    statusCode: StatusCodes.Status503ServiceUnavailable);
            }
            if (detalle is null)
                return Results.NotFound();

            var ficha = antiforgery.GetAndStoreTokens(contexto);
            var cuenta = contexto.User.Identity?.Name ?? "";
            return (IResult)new RazorComponentResult<Ticket>(new Dictionary<string, object?>
            {
                [nameof(Ticket.Cuenta)] = cuenta,
                [nameof(Ticket.Estado)] = estado,
                [nameof(Ticket.Detalle)] = detalle,
                [nameof(Ticket.TokenNombre)] = ficha.FormFieldName,
                [nameof(Ticket.TokenValor)] = ficha.RequestToken,
            });
        });
        app.MapGet("/sucursal/{id:guid}/productos", [Authorize] async (
            Guid id,
            HttpContext contexto,
            CuentasDelPanel cuentas,
            QueTanAlDia alDia,
            ProductosDelPanel productos,
            IAntiforgery antiforgery,
            string? q,
            int? p) =>
        {
            if (!int.TryParse(contexto.User.FindFirstValue(ClaimCuentaId), NumberStyles.Integer, CultureInfo.InvariantCulture, out var cuentaId))
                return Results.Redirect("/entrar");

            var pase = await cuentas.ArmarPaseAsync(cuentaId, id, contexto.RequestAborted);
            if (pase is null)
                return Results.NotFound();

            var estado = await alDia.ConsultarAsync(pase, contexto.RequestAborted);
            if (estado is null)
                return Results.NotFound();

            var consulta = (q ?? "").Trim();
            var pagina = Math.Max(1, p ?? 1);
            ResultadoBusquedaProductosPanel? resultado = estado.PuedeAbrirConsultas
                ? await productos.BuscarAsync(pase, consulta, pagina, ProductosDelPanel.TamanoPagina, contexto.RequestAborted)
                : null;

            var ficha = antiforgery.GetAndStoreTokens(contexto);
            var cuenta = contexto.User.Identity?.Name ?? "";
            return (IResult)new RazorComponentResult<Productos>(new Dictionary<string, object?>
            {
                [nameof(Productos.Cuenta)] = cuenta,
                [nameof(Productos.Estado)] = estado,
                [nameof(Productos.Consulta)] = consulta,
                [nameof(Productos.Resultado)] = resultado,
                [nameof(Productos.TokenNombre)] = ficha.FormFieldName,
                [nameof(Productos.TokenValor)] = ficha.RequestToken,
            });
        });

        app.MapGet("/sucursal/{id:guid}/productos/{productoId:guid}", [Authorize] async (
            Guid id,
            Guid productoId,
            HttpContext contexto,
            CuentasDelPanel cuentas,
            QueTanAlDia alDia,
            ProductosDelPanel productos,
            IAntiforgery antiforgery,
            string? q,
            int? p) =>
        {
            if (!int.TryParse(contexto.User.FindFirstValue(ClaimCuentaId), NumberStyles.Integer, CultureInfo.InvariantCulture, out var cuentaId))
                return Results.Redirect("/entrar");

            var pase = await cuentas.ArmarPaseAsync(cuentaId, id, contexto.RequestAborted);
            if (pase is null)
                return Results.NotFound();

            var estado = await alDia.ConsultarAsync(pase, contexto.RequestAborted);
            if (estado is null)
                return Results.NotFound();

            FichaProductoPanel? producto = null;
            if (estado.PuedeAbrirConsultas)
            {
                producto = await productos.FichaAsync(pase, productoId, ProductosDelPanel.MaximoMovimientos, contexto.RequestAborted);
                if (producto is null)
                    return Results.NotFound();
            }

            var ficha = antiforgery.GetAndStoreTokens(contexto);
            var cuenta = contexto.User.Identity?.Name ?? "";
            return (IResult)new RazorComponentResult<Producto>(new Dictionary<string, object?>
            {
                [nameof(Producto.Cuenta)] = cuenta,
                [nameof(Producto.Estado)] = estado,
                [nameof(Producto.Ficha)] = producto,
                [nameof(Producto.ConsultaVolver)] = string.IsNullOrWhiteSpace(q) ? null : q.Trim(),
                [nameof(Producto.PaginaVolver)] = Math.Max(1, p ?? 1),
                [nameof(Producto.TokenNombre)] = ficha.FormFieldName,
                [nameof(Producto.TokenValor)] = ficha.RequestToken,
            });
        });

        app.MapGet("/entrar", (HttpContext contexto, IAntiforgery antiforgery, string? returnUrl) =>
        {
            if (contexto.User.Identity?.IsAuthenticated == true)
                return Results.Redirect("/");
            var ficha = antiforgery.GetAndStoreTokens(contexto);
            return new RazorComponentResult<Entrada>(new Dictionary<string, object?>
            {
                [nameof(Entrada.ReturnUrl)] = EsRutaLocal(returnUrl) ? returnUrl : null,
                [nameof(Entrada.TokenNombre)] = ficha.FormFieldName,
                [nameof(Entrada.TokenValor)] = ficha.RequestToken,
            });
        }).AllowAnonymous();

        app.MapPost("/entrar", async (HttpContext contexto, CuentasDelPanel cuentas, IntentosDelPanel intentos, IAntiforgery antiforgery) =>
        {
            if (!await ValidarAntifalsificacionAsync(contexto, antiforgery))
                return FichaInvalida();

            var form = await contexto.Request.ReadFormAsync(contexto.RequestAborted);
            var nombre = form["nombre"].ToString();
            var contrasena = form["contrasena"].ToString();
            var returnUrl = form["returnUrl"].ToString();
            var direccion = IntentosDelPanel.DireccionDe(contexto);

            IResult MostrarError(string mensaje, int status)
            {
                var ficha = antiforgery.GetAndStoreTokens(contexto);
                return new RazorComponentResult<Entrada>(new Dictionary<string, object?>
                {
                    [nameof(Entrada.Error)] = mensaje,
                    [nameof(Entrada.ReturnUrl)] = EsRutaLocal(returnUrl) ? returnUrl : null,
                    [nameof(Entrada.TokenNombre)] = ficha.FormFieldName,
                    [nameof(Entrada.TokenValor)] = ficha.RequestToken,
                })
                { StatusCode = status };
            }

            if (intentos.EstaBloqueado(direccion, nombre))
            {
                contexto.Response.Headers.RetryAfter = ((int)IntentosDelPanel.Espera.TotalSeconds).ToString(CultureInfo.InvariantCulture);
                return MostrarError(IntentosDelPanel.MensajeBloqueado, StatusCodes.Status429TooManyRequests);
            }

            if (string.IsNullOrWhiteSpace(nombre) || string.IsNullOrEmpty(contrasena))
                return MostrarError("Escribe tu cuenta y tu contraseña.", StatusCodes.Status400BadRequest);

            var resultado = await cuentas.VerificarEntradaAsync(nombre, contrasena, direccion, registrarRastro: false, contexto.RequestAborted);
            switch (resultado)
            {
                case ResultadoEntradaPanel.Permitido permitido:
                {
                    intentos.Reiniciar(direccion, permitido.Nombre);
                    var sesion = await cuentas.CrearSesionAsync(permitido.CuentaId, direccion, contexto.RequestAborted);
                    if (sesion is null)
                        return MostrarError(CuentasDelPanel.MensajeAccesoRechazado, StatusCodes.Status401Unauthorized);
                    await cuentas.RegistrarEntradaAsync(permitido.CuentaId, direccion, contexto.RequestAborted);
                    await IniciarSesionCookieAsync(contexto, sesion);
                    return Results.Redirect(EsRutaLocal(returnUrl) ? returnUrl : "/");
                }
                case ResultadoEntradaPanel.RequiereCambio cambio:
                    intentos.Reiniciar(direccion, cambio.Nombre);
                    return Results.Redirect($"/contrasena?cuenta={Uri.EscapeDataString(cambio.Nombre)}");
                case ResultadoEntradaPanel.Rechazado rechazado:
                {
                    var bloqueado = await intentos.RegistrarFalloAsync(direccion, nombre, contexto.RequestAborted);
                    if (bloqueado)
                    {
                        contexto.Response.Headers.RetryAfter = ((int)IntentosDelPanel.Espera.TotalSeconds).ToString(CultureInfo.InvariantCulture);
                        return MostrarError(IntentosDelPanel.MensajeBloqueado, StatusCodes.Status429TooManyRequests);
                    }
                    return MostrarError(rechazado.Motivo, StatusCodes.Status401Unauthorized);
                }
                default:
                    return MostrarError(CuentasDelPanel.MensajeAccesoRechazado, StatusCodes.Status401Unauthorized);
            }
        }).AllowAnonymous();

        app.MapGet("/contrasena", (HttpContext contexto, IAntiforgery antiforgery, string? cuenta) =>
        {
            var ficha = antiforgery.GetAndStoreTokens(contexto);
            var autenticado = contexto.User.Identity?.IsAuthenticated == true;
            return new RazorComponentResult<Contrasena>(new Dictionary<string, object?>
            {
                [nameof(Contrasena.EstaAutenticado)] = autenticado,
                [nameof(Contrasena.Cuenta)] = autenticado ? contexto.User.Identity?.Name : null,
                [nameof(Contrasena.Nombre)] = autenticado ? null : SanitizarCuentaPrefill(cuenta),
                [nameof(Contrasena.TokenNombre)] = ficha.FormFieldName,
                [nameof(Contrasena.TokenValor)] = ficha.RequestToken,
            });
        }).AllowAnonymous();

        app.MapPost("/contrasena", async (HttpContext contexto, CuentasDelPanel cuentas, IntentosDelPanel intentos, IAntiforgery antiforgery) =>
        {
            if (!await ValidarAntifalsificacionAsync(contexto, antiforgery))
                return FichaInvalida();

            var form = await contexto.Request.ReadFormAsync(contexto.RequestAborted);
            var autenticado = contexto.User.Identity?.IsAuthenticated == true;
            var actual = form["actual"].ToString();
            var nueva = form["nueva"].ToString();
            var confirmar = form["confirmar"].ToString();
            var nombre = autenticado ? (contexto.User.Identity?.Name ?? "") : form["nombre"].ToString();
            var direccion = IntentosDelPanel.DireccionDe(contexto);

            IResult Mostrar(string? error, string? mensaje, int status)
            {
                var ficha = antiforgery.GetAndStoreTokens(contexto);
                return new RazorComponentResult<Contrasena>(new Dictionary<string, object?>
                {
                    [nameof(Contrasena.EstaAutenticado)] = autenticado,
                    [nameof(Contrasena.Cuenta)] = autenticado ? contexto.User.Identity?.Name : null,
                    [nameof(Contrasena.Nombre)] = autenticado ? null : SanitizarCuentaPrefill(nombre),
                    [nameof(Contrasena.Error)] = error,
                    [nameof(Contrasena.Mensaje)] = mensaje,
                    [nameof(Contrasena.TokenNombre)] = ficha.FormFieldName,
                    [nameof(Contrasena.TokenValor)] = ficha.RequestToken,
                })
                { StatusCode = status };
            }

            if (intentos.EstaBloqueado(direccion, nombre))
            {
                contexto.Response.Headers.RetryAfter = ((int)IntentosDelPanel.Espera.TotalSeconds).ToString(CultureInfo.InvariantCulture);
                return Mostrar(IntentosDelPanel.MensajeBloqueado, null, StatusCodes.Status429TooManyRequests);
            }

            if (string.IsNullOrWhiteSpace(nombre) || string.IsNullOrEmpty(actual) || string.IsNullOrEmpty(nueva) || string.IsNullOrEmpty(confirmar))
                return Mostrar("Completa todos los campos.", null, StatusCodes.Status400BadRequest);

            if (!string.Equals(nueva, confirmar, StringComparison.Ordinal))
                return Mostrar("Las dos contraseñas nuevas no coinciden.", null, StatusCodes.Status400BadRequest);

            if (autenticado)
            {
                if (!int.TryParse(contexto.User.FindFirstValue(ClaimCuentaId), NumberStyles.Integer, CultureInfo.InvariantCulture, out var cuentaId)
                    || !Guid.TryParse(contexto.User.FindFirstValue(ClaimSesionId), out var sesionId))
                    return Results.Redirect("/entrar");

                var cambio = await cuentas.CambiarContrasenaAsync(cuentaId, actual, nueva, sesionId, contexto.RequestAborted);
                switch (cambio)
                {
                    case ResultadoCambioContrasena.Cambiada:
                        intentos.Reiniciar(direccion, nombre);
                        return Mostrar(null, "Contraseña actualizada. Se cerraron tus demás sesiones activas.", StatusCodes.Status200OK);
                    case ResultadoCambioContrasena.Invalida invalida:
                        return Mostrar(invalida.Motivo, null, StatusCodes.Status400BadRequest);
                    case ResultadoCambioContrasena.Rechazado rechazado:
                    {
                        var bloqueado = await intentos.RegistrarFalloAsync(direccion, nombre, contexto.RequestAborted);
                        if (bloqueado)
                        {
                            contexto.Response.Headers.RetryAfter = ((int)IntentosDelPanel.Espera.TotalSeconds).ToString(CultureInfo.InvariantCulture);
                            return Mostrar(IntentosDelPanel.MensajeBloqueado, null, StatusCodes.Status429TooManyRequests);
                        }
                        return Mostrar(rechazado.Motivo, null, StatusCodes.Status401Unauthorized);
                    }
                    default:
                        return Mostrar(CuentasDelPanel.MensajeAccesoRechazado, null, StatusCodes.Status401Unauthorized);
                }
            }
            else
            {
                var cambio = await cuentas.EstablecerContrasenaConTemporalAsync(nombre, actual, nueva, contexto.RequestAborted);
                switch (cambio)
                {
                    case ResultadoCambioContrasena.Cambiada cambiada:
                    {
                        intentos.Reiniciar(direccion, cambiada.Nombre);
                        var sesion = await cuentas.CrearSesionAsync(cambiada.CuentaId, direccion, contexto.RequestAborted);
                        if (sesion is null)
                            return Results.Redirect("/entrar");
                        await cuentas.RegistrarEntradaAsync(cambiada.CuentaId, direccion, contexto.RequestAborted);
                        await IniciarSesionCookieAsync(contexto, sesion);
                        return Results.Redirect("/");
                    }
                    case ResultadoCambioContrasena.Invalida invalida:
                        return Mostrar(invalida.Motivo, null, StatusCodes.Status400BadRequest);
                    case ResultadoCambioContrasena.Rechazado rechazado:
                    {
                        var bloqueado = await intentos.RegistrarFalloAsync(direccion, nombre, contexto.RequestAborted);
                        if (bloqueado)
                        {
                            contexto.Response.Headers.RetryAfter = ((int)IntentosDelPanel.Espera.TotalSeconds).ToString(CultureInfo.InvariantCulture);
                            return Mostrar(IntentosDelPanel.MensajeBloqueado, null, StatusCodes.Status429TooManyRequests);
                        }
                        return Mostrar(rechazado.Motivo, null, StatusCodes.Status401Unauthorized);
                    }
                    default:
                        return Mostrar(CuentasDelPanel.MensajeAccesoRechazado, null, StatusCodes.Status401Unauthorized);
                }
            }
        }).AllowAnonymous();

        // Salir solo por POST y con ficha antifalsificación (GET /salir no cierra sesión: contesta 405).
        app.MapPost("/salir", async (HttpContext contexto, CuentasDelPanel cuentas, IAntiforgery antiforgery) =>
        {
            if (!await ValidarAntifalsificacionAsync(contexto, antiforgery))
                return FichaInvalida();

            if (Guid.TryParse(contexto.User.FindFirstValue(ClaimSesionId), out var sesionId))
                await cuentas.CerrarSesionAsync(sesionId, contexto.RequestAborted);

            await contexto.SignOutAsync(EsquemaCookie);
            return Results.Redirect("/entrar");
        }).RequireAuthorization();
    }

    private static async Task IniciarSesionCookieAsync(HttpContext contexto, SesionPanelActiva sesion)
    {
        var identidad = new ClaimsIdentity(
        [
            new Claim(ClaimTypes.Name, sesion.Nombre),
            new Claim(ClaimCuentaId, sesion.CuentaId.ToString(CultureInfo.InvariantCulture)),
            new Claim(ClaimSesionId, sesion.SesionId.ToString("D")),
        ], EsquemaCookie);
        var propiedades = new AuthenticationProperties
        {
            IsPersistent = false,
            IssuedUtc = new DateTimeOffset(DateTime.SpecifyKind(sesion.CreadaUtc, DateTimeKind.Utc)),
            ExpiresUtc = new DateTimeOffset(DateTime.SpecifyKind(sesion.VenceAbsolutoUtc, DateTimeKind.Utc)),
        };
        await contexto.SignInAsync(EsquemaCookie, new ClaimsPrincipal(identidad), propiedades);
    }

    private static async Task<bool> ValidarAntifalsificacionAsync(HttpContext contexto, IAntiforgery antiforgery)
    {
        try
        {
            await antiforgery.ValidateRequestAsync(contexto);
            return true;
        }
        catch (AntiforgeryValidationException)
        {
            return false;
        }
    }

    private static IResult FichaInvalida() =>
        Results.Text("La ficha del formulario no sirve o venció. Vuelve a cargar la página.", "text/plain; charset=utf-8",
            statusCode: StatusCodes.Status400BadRequest);

    private static bool EsRutaLocal(string? ruta) =>
        !string.IsNullOrEmpty(ruta)
        && !ruta.Any(char.IsControl)
        && ruta.StartsWith('/')
        && !ruta.StartsWith("//", StringComparison.Ordinal)
        && !ruta.StartsWith("/\\", StringComparison.Ordinal);

    private static bool IntentarLeerFecha(string? texto, DateOnly hoy, out DateOnly dia, out string? error)
    {
        if (string.IsNullOrWhiteSpace(texto))
        {
            dia = hoy;
            error = null;
            return true;
        }
        if (!DateOnly.TryParseExact(texto.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out dia))
        {
            dia = hoy;
            error = "La fecha no es válida. Usa el formato AAAA-MM-DD.";
            return false;
        }
        error = null;
        return true;
    }

    private static PeriodoReporte ParsearPeriodo(string? periodo) =>
        (periodo ?? "").Trim().ToLowerInvariant() switch
        {
            "semana" => PeriodoReporte.Semana,
            "mes" => PeriodoReporte.Mes,
            "anio" or "año" => PeriodoReporte.Anio,
            _ => PeriodoReporte.Hoy,
        };

    private static string? SanitizarCuentaPrefill(string? cuenta)
    {
        if (string.IsNullOrWhiteSpace(cuenta))
            return null;
        var limpia = cuenta.Trim();
        return limpia.Length <= CuentasDelPanel.LargoMaximoNombre && !limpia.Any(c => char.IsWhiteSpace(c) || char.IsControl(c))
            ? limpia
            : null;
    }
}
