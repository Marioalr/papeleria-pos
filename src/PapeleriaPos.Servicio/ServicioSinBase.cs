using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PapeleriaPos.Datos;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Turnos;

namespace PapeleriaPos.Servicio;

/// <summary>
/// Candidato 2B (auditoría 2): cuando la caja principal no pudo arrancar porque la migración de su base se rindió, la base es de otra
/// versión o está demasiado dañada, el servicio levanta solo lo mínimo para responder <c>/api/estado</c> (con <see cref="EstadoServicioDto.AvisoBase"/>)
/// y las pruebas de identidad si la tabla <c>Cajas</c> todavía se lee; cualquier otra llamada de la API responde 503 para que las cajas
/// secundarias muestren por qué no arrancó en lugar de solo «Sin la principal» y sigan cobrando sin conexión.
/// </summary>
internal static class ServicioSinBase
{
    public static async Task CorrerAsync(string[] args, string cadena, string avisoBase, CancellationToken ct)
    {
        var app = Construir(args, cadena, avisoBase);
        try
        {
            await app.RunAsync(ct);
        }
        finally
        {
            await app.DisposeAsync();
        }
    }

    internal static WebApplication Construir(string[] args, string cadena, string avisoBase, Action<WebApplicationBuilder>? ajustar = null)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            Args = args,
            ContentRootPath = AppContext.BaseDirectory,
        });
        ConfiguracionDeLaPc.Agregar(builder.Configuration, RutasServicio.ConfiguracionDeLaPc(builder.Configuration), args);
        if (string.IsNullOrWhiteSpace(builder.Configuration.GetConnectionString("Pos")))
            builder.Configuration["ConnectionStrings:Pos"] = cadena;
        builder.Host.UseWindowsService(o => o.ServiceName = "PapeleriaPos");
        RegistroDelServicio.Agregar(builder, cadena);
        builder.Services.TryAddSingleton(TimeProvider.System);
        builder.Services.TryAddSingleton(new RedLocalDelServicio());
        var archivoBase = new SqliteConnectionStringBuilder(cadena).DataSource;
        builder.Services.TryAddSingleton(p => new Lazy<LlaveDelServicio>(() => LlaveDelServicio.CargarOCrear(
            LlaveDelServicio.Archivo(archivoBase),
            ex => p.GetRequiredService<ILogger<LlaveDelServicio>>().LogWarning(ex, "La llave del servicio no se pudo leer al avisar del fallo."))));
        PuertoCifrado.Configurar(builder);
        var instalacion = builder.Configuration.GetSection("Instalacion").Get<OpcionesInstalacion>() ?? new OpcionesInstalacion();
        builder.Services.AddSingleton(instalacion);
        if (builder.Configuration.GetValue("Descubrimiento:Activo", true) && !instalacion.UnaSolaCaja)
            builder.Services.AddHostedService<DescubrimientoEnRed>();
        ajustar?.Invoke(builder);

        var app = builder.Build();
        Mapear(app, cadena, avisoBase);
        return app;
    }

    internal static void Mapear(WebApplication app, string cadena, string avisoBase)
    {
        app.UsarRedCifrada();
        var api = app.MapGroup("/api").ConErrores();

        api.MapGet("/estado", (HttpContext http) =>
        {
            var autorizado = SeguridadCajas.DesdeEstaPc(http)
                || (http.Request.Headers[SeguridadCajas.Encabezado].ToString() is { Length: > 0 } llave && CajaConEsaLlave(cadena, llave) is not null);
            var cifrado = http.RequestServices.GetService<IServer>() is { } servidor ? PuertoCifrado.Escuchando(servidor) : null;
            return new EstadoServicioDto("Papelería POS", autorizado ? ApiCajas.Version : ApiCajas.VersionMayor, [], AvisoBase: avisoBase, PuertoCifrado: cifrado);
        });

        api.MapGet("/identidad", (Guid? caja, string? reto, HttpContext http, RedLocalDelServicio redLocal, Lazy<LlaveDelServicio> llave) =>
        {
            if (!redLocal.EsDeLaRedLocal(http.Connection.RemoteIpAddress))
                return Results.Json(new ErrorDto("Solo desde la red de la tienda.", "fuera-de-la-red"), statusCode: StatusCodes.Status403Forbidden);
            if (caja is not { } cajaId || !Descubrimiento.EsRetoValido(reto))
                return Results.Json(new ErrorDto("Falta la caja o el reto.", "sin-reto"), statusCode: StatusCodes.Status400BadRequest);
            if (http.Connection.LocalIpAddress is not { } local)
                return Results.Json(new ErrorDto("No se sabe en qué dirección llegó la pregunta.", "sin-direccion"), statusCode: StatusCodes.Status503ServiceUnavailable);
            var (ok, huella) = HuellaDeLaCaja(cadena, cajaId);
            if (!ok)
                return Results.Json(new ErrorDto(avisoBase, "base-no-arranco"), statusCode: StatusCodes.Status503ServiceUnavailable);
            if (huella is null || !LlaveCaja.EsDeAntes(huella))
                return Results.Json(new ErrorDto("Esa caja no está dada de alta en este servicio.", "caja-sin-alta"), statusCode: StatusCodes.Status404NotFound);
            var direccion = Descubrimiento.Direccion(local, http.Connection.LocalPort);
            var prueba = Descubrimiento.Prueba(huella, cajaId, reto!, direccion);
            return Results.Ok(new IdentidadServicioDto(prueba, llave.Value.Publica, llave.Value.Firmar(Descubrimiento.MensajeFirmado(cajaId, reto!, direccion, prueba))));
        });

        api.MapGet("/identidad/2", (Guid? caja, string? reto, HttpContext http, RedLocalDelServicio redLocal, Lazy<LlaveDelServicio> llave) =>
        {
            if (!redLocal.EsDeLaRedLocal(http.Connection.RemoteIpAddress))
                return Results.Json(new ErrorDto("Solo desde la red de la tienda.", "fuera-de-la-red"), statusCode: StatusCodes.Status403Forbidden);
            if (!http.Request.IsHttps)
                return Results.Json(new ErrorDto("La versión 2 solo se contesta cifrada.", "solo-cifrado"), statusCode: StatusCodes.Status400BadRequest);
            if (caja is not { } cajaId || !Descubrimiento.EsRetoValido(reto))
                return Results.Json(new ErrorDto("Falta la caja o el reto.", "sin-reto"), statusCode: StatusCodes.Status400BadRequest);
            if (http.Connection.LocalIpAddress is not { } local)
                return Results.Json(new ErrorDto("No se sabe en qué dirección llegó la pregunta.", "sin-direccion"), statusCode: StatusCodes.Status503ServiceUnavailable);
            var (ok, huella) = HuellaDeLaCaja(cadena, cajaId);
            if (!ok)
                return Results.Json(new ErrorDto(avisoBase, "base-no-arranco"), statusCode: StatusCodes.Status503ServiceUnavailable);
            if (huella is null || LlaveCaja.SinTipo(huella) is not { } sinTipo)
                return Results.Json(new ErrorDto("Esa caja no está dada de alta en este servicio.", "caja-sin-alta"), statusCode: StatusCodes.Status404NotFound);
            var puerto = http.Connection.LocalPort;
            var direccion = Descubrimiento.Direccion(local, puerto);
            var publica = llave.Value.Publica;
            var prueba = Descubrimiento.PruebaDos(sinTipo, cajaId, reto!, direccion, publica, puerto);
            return Results.Ok(new IdentidadServicioDosDto(prueba, publica, puerto,
                llave.Value.Firmar(Descubrimiento.MensajeFirmadoDos(cajaId, reto!, direccion, publica, puerto, prueba)), llave.Value.Anterior,
                llave.Value.FirmaDelCambio));
        });

        api.Map("/{**resto}", () => Results.Json(new ErrorDto(avisoBase, "base-no-arranco"), statusCode: StatusCodes.Status503ServiceUnavailable));
        app.MapGet("/", () => Results.Text(avisoBase, "text/plain; charset=utf-8"));
    }

    private static (bool Ok, string? Huella) HuellaDeLaCaja(string cadena, Guid cajaId)
    {
        try
        {
            var soloLectura = SoloLectura(cadena);
            if (soloLectura is null)
                return (false, null);
            using var con = new SqliteConnection(soloLectura);
            con.Open();
            using var cmd = con.CreateCommand();
            cmd.CommandText = "SELECT \"LlaveHuella\" FROM \"Cajas\" WHERE \"Id\" = @id AND \"Activa\" = 1 AND \"LlaveHuella\" IS NOT NULL LIMIT 1";
            cmd.Parameters.AddWithValue("@id", cajaId.ToString().ToUpperInvariant());
            var valor = cmd.ExecuteScalar() as string;
            if (valor is null)
            {
                cmd.Parameters["@id"].Value = cajaId.ToString("D");
                valor = cmd.ExecuteScalar() as string;
            }
            return (true, valor);
        }
        catch (SqliteException)
        {
            return (false, null);
        }
    }

    private static Guid? CajaConEsaLlave(string cadena, string llave)
    {
        try
        {
            var soloLectura = SoloLectura(cadena);
            if (soloLectura is null)
                return null;
            var guardadas = LlaveCaja.Guardadas(llave);
            using var con = new SqliteConnection(soloLectura);
            con.Open();
            using var cmd = con.CreateCommand();
            cmd.CommandText = "SELECT \"Id\", \"LlaveHuella\" FROM \"Cajas\" WHERE \"Activa\" = 1 AND \"LlaveHuella\" IS NOT NULL";
            using var lector = cmd.ExecuteReader();
            while (lector.Read())
            {
                var huella = lector.GetString(1);
                if (guardadas.Any(g => string.Equals(g, huella, StringComparison.OrdinalIgnoreCase))
                    && Guid.TryParse(lector.GetString(0), out var id))
                    return id;
            }
            return null;
        }
        catch (SqliteException)
        {
            return null;
        }
    }

    private static string? SoloLectura(string cadena)
    {
        var constructor = new SqliteConnectionStringBuilder(cadena);
        if (constructor.Mode == SqliteOpenMode.Memory || constructor.DataSource is "" or ":memory:")
            return null;
        var ruta = Path.GetFullPath(constructor.DataSource);
        if (!File.Exists(ruta))
            return null;
        return new SqliteConnectionStringBuilder
        {
            DataSource = ruta,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false,
        }.ToString();
    }
}
