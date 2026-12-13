using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace PapeleriaPos.Datos.Central;

/// <summary>
/// Las cuentas propias del panel mínimo de solo consulta (docs/propuestas/central-panel.md, «3. El acceso», paso P1a):
/// viven en <c>central.db</c> (nunca son usuarios de la tienda ni usan su PIN), guardan su contraseña con PBKDF2-HMAC-SHA256
/// (sal por cuenta y 600,000 vueltas), comparan en tiempo y trabajo constantes exista o no la cuenta, entregan contraseñas
/// de un solo uso que vencen a las 72 horas y solo sirven para poner la propia, llevan los permisos por sucursal («Puede»/«No»,
/// en «No» de fábrica; sin «Ver la sucursal» no arman pase) y dejan rastro de cada entrada recortado a 90 días (sin contraseñas,
/// huellas ni búsquedas).
/// </summary>
public sealed class CuentasDelPanel
{
    /// <summary>Vueltas de PBKDF2-HMAC-SHA256 (OWASP 2023+ para ese algoritmo).</summary>
    public const int Iteraciones = 600_000;

    public const int LargoMinimoContrasena = 10;
    public const int LargoMaximoContrasena = 256;
    public const int LargoMaximoNombre = 64;
    public const int LargoMaximoDireccion = 64;
    public const int DiasDeRastro = 90;
    public static readonly TimeSpan VigenciaTemporal = TimeSpan.FromHours(72);
    public static readonly TimeSpan InactividadMaxima = TimeSpan.FromMinutes(30);
    public static readonly TimeSpan DuracionMaximaSesion = TimeSpan.FromHours(12);

    /// <summary>Respuesta única cuando falla la entrada o el cambio con contraseña temporal, exista o no la cuenta.</summary>
    public const string MensajeAccesoRechazado = "Nombre o contraseña incorrectos.";

    private const int BytesSal = 16;
    private const int BytesHash = 32;
    private const string PrefijoHash = "pbkdf2-sha256";
    private const string AlfabetoTemporal = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    // Huella válida de 16 bytes de sal y 32 bytes de hash con 600,000 vueltas para hacer el mismo trabajo cuando la cuenta no existe.
    private const string HuellaDeRelleno =
        "pbkdf2-sha256$600000$AAAAAAAAAAAAAAAAAAAAAA==$AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=";

    private readonly string _carpeta;
    private readonly TimeProvider _reloj;
    private readonly ILogger<CuentasDelPanel> _registro;
    private readonly OpcionesDeCuentas _opciones;

    public CuentasDelPanel(string carpeta, TimeProvider? reloj = null, ILogger<CuentasDelPanel>? registro = null, OpcionesDeCuentas? opciones = null)
    {
        _carpeta = carpeta;
        _reloj = reloj ?? TimeProvider.System;
        _registro = registro ?? NullLogger<CuentasDelPanel>.Instance;
        _opciones = opciones ?? new OpcionesDeCuentas();
    }

    /// <summary>Normaliza y valida el nombre de una cuenta del panel.</summary>
    public static string NormalizarNombre(string? nombre)
    {
        var limpio = (nombre ?? "").Trim().ToLowerInvariant();
        if (limpio.Length == 0 || limpio.Length > LargoMaximoNombre || limpio.Any(c => char.IsWhiteSpace(c) || char.IsControl(c)))
            throw new ArgumentException($"El nombre de la cuenta debe tener de 1 a {LargoMaximoNombre} caracteres, sin espacios ni saltos de línea.");
        return limpio;
    }

    private static string? IntentarNormalizarNombre(string? nombre)
    {
        var limpio = (nombre ?? "").Trim().ToLowerInvariant();
        return limpio.Length is > 0 and <= LargoMaximoNombre && !limpio.Any(c => char.IsWhiteSpace(c) || char.IsControl(c))
            ? limpio
            : null;
    }

    /// <summary>Revisa que una contraseña propia cumpla con las reglas del panel (10 caracteres o más).</summary>
    public static string? RevisarContrasena(string? contrasena)
    {
        if (string.IsNullOrEmpty(contrasena) || contrasena.Length < LargoMinimoContrasena)
            return $"La contraseña debe tener {LargoMinimoContrasena} caracteres o más.";
        if (contrasena.Length > LargoMaximoContrasena)
            return $"La contraseña puede tener hasta {LargoMaximoContrasena} caracteres.";
        if (string.IsNullOrWhiteSpace(contrasena))
            return "La contraseña no puede ser solo espacios.";
        if (contrasena.Any(char.IsControl))
            return "La contraseña no puede llevar saltos de línea ni caracteres de control.";
        return null;
    }

    /// <summary>Genera la huella PBKDF2-HMAC-SHA256 con sal aleatoria por cuenta y 600,000 vueltas.</summary>
    public string HashContrasena(string contrasena)
    {
        if (RevisarContrasena(contrasena) is { } error)
            throw new ArgumentException(error);
        var sal = RandomNumberGenerator.GetBytes(BytesSal);
        var hash = Derivar(contrasena, sal, Iteraciones);
        return $"{PrefijoHash}${Iteraciones}${Convert.ToBase64String(sal)}${Convert.ToBase64String(hash)}";
    }

    private byte[] Derivar(string contrasena, byte[] sal, int iteraciones)
    {
        _opciones.AlDerivar?.Invoke(iteraciones);
        return Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(contrasena), sal, iteraciones, HashAlgorithmName.SHA256, BytesHash);
    }

    /// <summary>
    /// Verifica <paramref name="contrasena"/> contra <paramref name="guardado"/> ejecutando siempre la derivación PBKDF2 y comparación
    /// en tiempo constante. Si <paramref name="guardado"/> es nulo o inválido, deriva contra <see cref="HuellaDeRelleno"/> y devuelve <c>false</c>.
    /// </summary>
    private bool VerificarHash(string? contrasena, string? guardado)
    {
        var esReal = IntentarLeerHuella(guardado, out var iteraciones, out var sal, out var esperado);
        if (!esReal)
            IntentarLeerHuella(HuellaDeRelleno, out iteraciones, out sal, out esperado);
        var demasiadoLarga = contrasena is { Length: > LargoMaximoContrasena };
        var calculado = Derivar(demasiadoLarga ? "" : (contrasena ?? ""), sal, iteraciones);
        var iguales = !demasiadoLarga && CryptographicOperations.FixedTimeEquals(esperado, calculado);
        return esReal && iguales;
    }

    private static bool IntentarLeerHuella(string? guardado, out int iteraciones, out byte[] sal, out byte[] esperado)
    {
        (iteraciones, sal, esperado) = (Iteraciones, [], []);
        if (string.IsNullOrEmpty(guardado))
            return false;
        var partes = guardado.Split('$');
        if (partes.Length != 4 || partes[0] != PrefijoHash
            || !int.TryParse(partes[1], NumberStyles.None, CultureInfo.InvariantCulture, out iteraciones)
            || iteraciones < 1)
            return false;
        try
        {
            sal = Convert.FromBase64String(partes[2]);
            esperado = Convert.FromBase64String(partes[3]);
            return sal.Length == BytesSal && esperado.Length == BytesHash;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static string GenerarTemporal()
    {
        var letras = RandomNumberGenerator.GetString(AlfabetoTemporal, 16);
        return $"{letras[..4]}-{letras[4..8]}-{letras[8..12]}-{letras[12..]}";
    }

    private static string SanitizarDireccion(string? direccion)
    {
        var limpia = (direccion ?? "").Trim();
        if (limpia.Length == 0 || limpia.Any(char.IsControl))
            return "desconocida";
        return limpia.Length > LargoMaximoDireccion ? limpia[..LargoMaximoDireccion] : limpia;
    }

    /// <summary>
    /// Crea una cuenta nueva del panel con permisos en «No» por defecto y genera su contraseña de un solo uso (vence en 72 horas).
    /// La contraseña en claro se devuelve una sola vez aquí y nunca se guarda ni se escribe en registros.
    /// </summary>
    public async Task<ContrasenaTemporalEmitida> CrearCuentaAsync(string nombre, CancellationToken ct = default)
    {
        var normalizado = NormalizarNombre(nombre);
        var ahora = _reloj.GetUtcNow().UtcDateTime;
        var temporal = GenerarTemporal();
        var huella = HashContrasena(temporal);
        var vence = ahora + VigenciaTemporal;

        await using var db = new CentralDbContext(CentralDbContext.Opciones(_carpeta));
        if (await db.Cuentas.AnyAsync(c => c.Nombre == normalizado, ct))
            throw new InvalidOperationException($"Ya existe una cuenta del panel llamada «{normalizado}». Para darle otra contraseña de un solo uso, reiníciala.");

        var cuenta = new CuentaDelPanel
        {
            Nombre = normalizado,
            Activa = true,
            HuellaTemporal = huella,
            TemporalVenceUtc = vence,
            CreadaUtc = ahora,
        };
        db.Cuentas.Add(cuenta);
        await db.SaveChangesAsync(ct);
        _registro.LogInformation("Cuenta del panel «{Cuenta}» creada con contraseña de un solo uso.", cuenta.Nombre);
        return new ContrasenaTemporalEmitida(cuenta.Id, cuenta.Nombre, temporal, vence);
    }

    /// <summary>
    /// Emite una nueva contraseña de un solo uso (vence en 72 horas) e invalida la contraseña anterior hasta que ponga una nueva.
    /// </summary>
    public async Task<ContrasenaTemporalEmitida> ReiniciarContrasenaAsync(string nombre, CancellationToken ct = default)
    {
        var normalizado = NormalizarNombre(nombre);
        var ahora = _reloj.GetUtcNow().UtcDateTime;
        var temporal = GenerarTemporal();
        var huella = HashContrasena(temporal);
        var vence = ahora + VigenciaTemporal;

        await using var db = new CentralDbContext(CentralDbContext.Opciones(_carpeta));
        var cuenta = await db.Cuentas.SingleOrDefaultAsync(c => c.Nombre == normalizado, ct)
            ?? throw new InvalidOperationException($"No existe ninguna cuenta del panel llamada «{normalizado}».");

        cuenta.HuellaContrasena = null;
        cuenta.HuellaTemporal = huella;
        cuenta.TemporalVenceUtc = vence;
        await db.SaveChangesAsync(ct);
        await db.SesionesDelPanel.Where(s => s.CuentaId == cuenta.Id).ExecuteDeleteAsync(ct);
        _registro.LogInformation("Se emitió una contraseña de un solo uso para la cuenta del panel «{Cuenta}».", cuenta.Nombre);
        return new ContrasenaTemporalEmitida(cuenta.Id, cuenta.Nombre, temporal, vence);
    }

    /// <summary>
    /// Revisa nombre y contraseña para entrar al panel, ejecutando siempre el mismo trabajo PBKDF2 exista o no la cuenta.
    /// Si coincide la contraseña de un solo uso vigente, devuelve <see cref="ResultadoEntradaPanel.RequiereCambio"/> (no entra al panel).
    /// </summary>
    public async Task<ResultadoEntradaPanel> VerificarEntradaAsync(string nombre, string contrasena, string? direccion = null,
        bool registrarRastro = false, CancellationToken ct = default)
    {
        var ahora = _reloj.GetUtcNow().UtcDateTime;
        var normalizado = IntentarNormalizarNombre(nombre);
        await using var db = new CentralDbContext(CentralDbContext.Opciones(_carpeta));
        var cuenta = normalizado is null ? null : await db.Cuentas.SingleOrDefaultAsync(c => c.Nombre == normalizado, ct);

        string? huellaAProbar;
        var esTemporal = false;
        if (cuenta?.HuellaContrasena is { } propia)
            huellaAProbar = propia;
        else if (cuenta?.HuellaTemporal is { } temporal)
        {
            huellaAProbar = temporal;
            esTemporal = true;
        }
        else
            huellaAProbar = null;

        var coincide = VerificarHash(contrasena, huellaAProbar);
        var origen = SanitizarDireccion(direccion);

        if (!coincide || cuenta is null || !cuenta.Activa)
        {
            // Nunca se registra el nombre tecleado (podría no existir y contener la contraseña) ni la contraseña.
            _registro.LogWarning("Intento de entrada al panel rechazado desde {Direccion}.", origen);
            return new ResultadoEntradaPanel.Rechazado(MensajeAccesoRechazado);
        }

        if (esTemporal)
        {
            if (cuenta.TemporalVenceUtc is not { } vence || ahora >= vence)
            {
                _registro.LogWarning("Intento de entrada al panel con contraseña temporal vencida desde {Direccion}.", origen);
                return new ResultadoEntradaPanel.Rechazado(MensajeAccesoRechazado);
            }
            return new ResultadoEntradaPanel.RequiereCambio(cuenta.Id, cuenta.Nombre);
        }

        if (registrarRastro)
            await AnotarRastroYRecortarAsync(db, cuenta, ahora, origen, ct);
        _registro.LogInformation("Entrada al panel de «{Cuenta}» desde {Direccion}.", cuenta.Nombre, origen);
        return new ResultadoEntradaPanel.Permitido(cuenta.Id, cuenta.Nombre);
    }

    /// <summary>
    /// Usa la contraseña de un solo uso vigente (menos de 72 horas) para fijar la contraseña propia de la cuenta.
    /// Hace el mismo trabajo PBKDF2 de verificación exista o no la cuenta.
    /// </summary>
    public async Task<ResultadoCambioContrasena> EstablecerContrasenaConTemporalAsync(string nombre, string temporal,
        string nuevaContrasena, CancellationToken ct = default)
    {
        var ahora = _reloj.GetUtcNow().UtcDateTime;
        var normalizado = IntentarNormalizarNombre(nombre);
        await using var db = new CentralDbContext(CentralDbContext.Opciones(_carpeta));
        var cuenta = normalizado is null ? null : await db.Cuentas.SingleOrDefaultAsync(c => c.Nombre == normalizado, ct);

        var coincide = VerificarHash(temporal, cuenta?.HuellaTemporal);
        if (!coincide || cuenta is null || !cuenta.Activa || cuenta.HuellaTemporal is null
            || cuenta.TemporalVenceUtc is not { } vence || ahora >= vence)
        {
            _registro.LogWarning("Intento rechazado de poner contraseña propia con clave temporal.");
            return new ResultadoCambioContrasena.Rechazado(MensajeAccesoRechazado);
        }

        if (RevisarContrasena(nuevaContrasena) is { } invalida)
            return new ResultadoCambioContrasena.Invalida(invalida);
        if (string.Equals(nuevaContrasena, temporal, StringComparison.Ordinal))
            return new ResultadoCambioContrasena.Invalida("Elige una contraseña propia distinta a la de un solo uso.");

        cuenta.HuellaContrasena = HashContrasena(nuevaContrasena);
        cuenta.HuellaTemporal = null;
        cuenta.TemporalVenceUtc = null;
        cuenta.ContrasenaCambiadaUtc = ahora;
        await db.SaveChangesAsync(ct);
        await db.SesionesDelPanel.Where(s => s.CuentaId == cuenta.Id).ExecuteDeleteAsync(ct);
        _registro.LogInformation("La cuenta del panel «{Cuenta}» puso su contraseña propia.", cuenta.Nombre);
        return new ResultadoCambioContrasena.Cambiada(cuenta.Id, cuenta.Nombre);
    }

    /// <summary>Cambia la contraseña propia verificando primero la contraseña actual en trabajo constante y cierra todas las sesiones.</summary>
    public Task<ResultadoCambioContrasena> CambiarContrasenaAsync(int cuentaId, string actual, string nuevaContrasena,
        CancellationToken ct = default) =>
        CambiarContrasenaAsync(cuentaId, actual, nuevaContrasena, conservarSesionId: null, ct);

    /// <summary>
    /// Cambia la contraseña propia verificando primero la contraseña actual en trabajo constante y cierra las demás sesiones
    /// de esa cuenta (conservando únicamente <paramref name="conservarSesionId"/> si se indica).
    /// </summary>
    public async Task<ResultadoCambioContrasena> CambiarContrasenaAsync(int cuentaId, string actual, string nuevaContrasena,
        Guid? conservarSesionId, CancellationToken ct = default)
    {
        var ahora = _reloj.GetUtcNow().UtcDateTime;
        await using var db = new CentralDbContext(CentralDbContext.Opciones(_carpeta));
        var cuenta = await db.Cuentas.SingleOrDefaultAsync(c => c.Id == cuentaId, ct);

        var coincide = VerificarHash(actual, cuenta?.HuellaContrasena);
        if (!coincide || cuenta is null || !cuenta.Activa || cuenta.HuellaContrasena is null)
            return new ResultadoCambioContrasena.Rechazado(MensajeAccesoRechazado);

        if (RevisarContrasena(nuevaContrasena) is { } invalida)
            return new ResultadoCambioContrasena.Invalida(invalida);

        cuenta.HuellaContrasena = HashContrasena(nuevaContrasena);
        cuenta.ContrasenaCambiadaUtc = ahora;
        await db.SaveChangesAsync(ct);
        var porCerrar = db.SesionesDelPanel.Where(s => s.CuentaId == cuenta.Id);
        if (conservarSesionId is { } conservar)
            porCerrar = porCerrar.Where(s => s.Id != conservar);
        await porCerrar.ExecuteDeleteAsync(ct);
        _registro.LogInformation("La cuenta del panel «{Cuenta}» cambió su contraseña.", cuenta.Nombre);
        return new ResultadoCambioContrasena.Cambiada(cuenta.Id, cuenta.Nombre);
    }

    /// <summary>Configura los permisos de una cuenta sobre una sucursal (ambos vienen en «No» / <c>false</c> por defecto).</summary>
    public async Task<PermisoDeSucursalPanel> EstablecerPermisosAsync(string nombreCuenta, Guid sucursalId, bool? verSucursal = null,
        bool? verCostosYGanancia = null, CancellationToken ct = default)
    {
        if (sucursalId == Guid.Empty)
            throw new ArgumentException("Falta la sucursal.", nameof(sucursalId));
        var normalizado = NormalizarNombre(nombreCuenta);

        await using var db = new CentralDbContext(CentralDbContext.Opciones(_carpeta));
        var cuenta = await db.Cuentas.SingleOrDefaultAsync(c => c.Nombre == normalizado, ct)
            ?? throw new InvalidOperationException($"No existe ninguna cuenta del panel llamada «{normalizado}».");

        var permiso = await db.PermisosDelPanel.FindAsync([cuenta.Id, sucursalId], ct);
        if (permiso is null)
        {
            permiso = new PermisoDelPanel { CuentaId = cuenta.Id, SucursalId = sucursalId };
            db.PermisosDelPanel.Add(permiso);
        }
        if (verSucursal is { } ver)
            permiso.VerSucursal = ver;
        if (verCostosYGanancia is { } costos)
            permiso.VerCostosYGanancia = costos;

        await db.SaveChangesAsync(ct);
        _registro.LogInformation("Permisos de la cuenta «{Cuenta}» actualizados para la sucursal {Sucursal}.", cuenta.Nombre, sucursalId);
        return new PermisoDeSucursalPanel(sucursalId, permiso.VerSucursal, permiso.VerCostosYGanancia);
    }

    /// <summary>Activa o desactiva una cuenta del panel.</summary>
    public async Task CambiarEstadoAsync(string nombreCuenta, bool activa, CancellationToken ct = default)
    {
        var normalizado = NormalizarNombre(nombreCuenta);
        await using var db = new CentralDbContext(CentralDbContext.Opciones(_carpeta));
        var cuenta = await db.Cuentas.SingleOrDefaultAsync(c => c.Nombre == normalizado, ct)
            ?? throw new InvalidOperationException($"No existe ninguna cuenta del panel llamada «{normalizado}».");
        cuenta.Activa = activa;
        await db.SaveChangesAsync(ct);
        if (!activa)
            await db.SesionesDelPanel.Where(s => s.CuentaId == cuenta.Id).ExecuteDeleteAsync(ct);
        _registro.LogInformation("Cuenta del panel «{Cuenta}» {Estado}.", cuenta.Nombre, activa ? "encendida" : "apagada");
    }

    /// <summary>
    /// Crea una sesión activa en <c>central.db</c> para la cuenta indicada (activa y con contraseña propia),
    /// limpiando de paso las sesiones ya vencidas. Nunca escribe el identificador de sesión en los registros.
    /// </summary>
    public async Task<SesionPanelActiva?> CrearSesionAsync(int cuentaId, string? direccion = null, CancellationToken ct = default)
    {
        var ahora = _reloj.GetUtcNow().UtcDateTime;
        var origen = SanitizarDireccion(direccion);
        await using var db = new CentralDbContext(CentralDbContext.Opciones(_carpeta));
        var cuenta = await db.Cuentas.AsNoTracking().SingleOrDefaultAsync(c => c.Id == cuentaId, ct);
        if (cuenta is null || !cuenta.Activa || cuenta.HuellaContrasena is null)
            return null;

        var limiteInactividad = ahora - InactividadMaxima;
        await db.SesionesDelPanel
            .Where(s => s.VenceAbsolutoUtc <= ahora || s.UltimaActividadUtc <= limiteInactividad)
            .ExecuteDeleteAsync(ct);

        var sesion = new SesionDelPanel
        {
            Id = Guid.NewGuid(),
            CuentaId = cuenta.Id,
            CreadaUtc = ahora,
            UltimaActividadUtc = ahora,
            VenceAbsolutoUtc = ahora + DuracionMaximaSesion,
            Direccion = origen,
        };
        db.SesionesDelPanel.Add(sesion);
        await db.SaveChangesAsync(ct);
        return new SesionPanelActiva(sesion.Id, cuenta.Id, cuenta.Nombre, sesion.CreadaUtc, sesion.VenceAbsolutoUtc);
    }

    /// <summary>
    /// Verifica que la sesión exista en <c>central.db</c>, siga vigente (menos de 30 min sin uso y menos de 12 h desde que abrió)
    /// y la cuenta siga activa y con contraseña propia. Si sigue vigente y <paramref name="actualizarActividad"/> es verdadero,
    /// renueva <see cref="SesionDelPanel.UltimaActividadUtc"/>.
    /// </summary>
    public async Task<SesionPanelActiva?> ValidarYRefrescarSesionAsync(int cuentaId, Guid sesionId, bool actualizarActividad = true,
        CancellationToken ct = default)
    {
        if (sesionId == Guid.Empty)
            return null;
        var ahora = _reloj.GetUtcNow().UtcDateTime;
        await using var db = new CentralDbContext(CentralDbContext.Opciones(_carpeta));
        var sesion = await db.SesionesDelPanel.AsNoTracking().SingleOrDefaultAsync(s => s.Id == sesionId, ct);
        if (sesion is null || sesion.CuentaId != cuentaId)
            return null;

        var cuenta = await db.Cuentas.AsNoTracking().SingleOrDefaultAsync(c => c.Id == cuentaId, ct);
        if (cuenta is null || !cuenta.Activa || cuenta.HuellaContrasena is null
            || ahora >= sesion.VenceAbsolutoUtc
            || ahora - sesion.UltimaActividadUtc >= InactividadMaxima)
        {
            await db.SesionesDelPanel.Where(s => s.Id == sesionId).ExecuteDeleteAsync(ct);
            return null;
        }

        if (actualizarActividad)
        {
            var actualizada = await db.SesionesDelPanel
                .Where(s => s.Id == sesionId)
                .ExecuteUpdateAsync(u => u.SetProperty(s => s.UltimaActividadUtc, ahora), ct);
            if (actualizada == 0)
                return null;
        }
        return new SesionPanelActiva(sesion.Id, cuenta.Id, cuenta.Nombre, sesion.CreadaUtc, sesion.VenceAbsolutoUtc);
    }

    /// <summary>Cierra una sesión concreta del panel (por ejemplo al oprimir «Salir»).</summary>
    public async Task<bool> CerrarSesionAsync(Guid sesionId, CancellationToken ct = default)
    {
        if (sesionId == Guid.Empty)
            return false;
        await using var db = new CentralDbContext(CentralDbContext.Opciones(_carpeta));
        return await db.SesionesDelPanel.Where(s => s.Id == sesionId).ExecuteDeleteAsync(ct) > 0;
    }

    /// <summary>Cierra todas las sesiones activas de una cuenta (desde <c>central-cuenta</c>).</summary>
    public async Task<int> CerrarSesionesDeCuentaAsync(string nombreCuenta, CancellationToken ct = default)
    {
        var normalizado = NormalizarNombre(nombreCuenta);
        await using var db = new CentralDbContext(CentralDbContext.Opciones(_carpeta));
        var cuenta = await db.Cuentas.AsNoTracking().SingleOrDefaultAsync(c => c.Nombre == normalizado, ct)
            ?? throw new InvalidOperationException($"No existe ninguna cuenta del panel llamada «{normalizado}».");
        var cerradas = await db.SesionesDelPanel.Where(s => s.CuentaId == cuenta.Id).ExecuteDeleteAsync(ct);
        _registro.LogInformation("Se cerraron {Cantidad} sesiones del panel para la cuenta «{Cuenta}».", cerradas, cuenta.Nombre);
        return cerradas;
    }

    /// <summary>Cuenta las sesiones vigentes de una cuenta (o de todas).</summary>
    public async Task<int> ContarSesionesActivasAsync(string? nombreCuenta = null, CancellationToken ct = default)
    {
        var ahora = _reloj.GetUtcNow().UtcDateTime;
        var limiteInactividad = ahora - InactividadMaxima;
        var normalizado = nombreCuenta is null ? null : NormalizarNombre(nombreCuenta);
        await using var db = new CentralDbContext(CentralDbContext.Opciones(_carpeta));
        var consulta =
            from s in db.SesionesDelPanel.AsNoTracking()
            join c in db.Cuentas.AsNoTracking() on s.CuentaId equals c.Id
            where c.Activa && c.HuellaContrasena != null
                && s.VenceAbsolutoUtc > ahora && s.UltimaActividadUtc > limiteInactividad
                && (normalizado == null || c.Nombre == normalizado)
            select s.Id;
        return await consulta.CountAsync(ct);
    }

    /// <summary>Devuelve el nombre normalizado si la cuenta existe en <c>central.db</c>, o <c>null</c> si no existe (sin repetir nombres inexistentes).</summary>
    public async Task<string?> CuentaExistenteAsync(string? nombre, CancellationToken ct = default)
    {
        if (IntentarNormalizarNombre(nombre) is not { } normalizado)
            return null;
        await using var db = new CentralDbContext(CentralDbContext.Opciones(_carpeta));
        return await db.Cuentas.AsNoTracking()
            .Where(c => c.Nombre == normalizado)
            .Select(c => c.Nombre)
            .SingleOrDefaultAsync(ct);
    }

    /// <summary>
    /// Arma el pase para consultar una sucursal. Devuelve <c>null</c> si la cuenta no existe, está apagada,
    /// no tiene contraseña propia todavía o no tiene «Ver la sucursal» en «Puede».
    /// </summary>
    public async Task<PaseDelPanel?> ArmarPaseAsync(int cuentaId, Guid sucursalId, CancellationToken ct = default)
    {
        if (sucursalId == Guid.Empty)
            return null;
        await using var db = new CentralDbContext(CentralDbContext.Opciones(_carpeta));
        var cuenta = await db.Cuentas.AsNoTracking().SingleOrDefaultAsync(c => c.Id == cuentaId, ct);
        if (cuenta is null || !cuenta.Activa || cuenta.HuellaContrasena is null)
            return null;
        var permiso = await db.PermisosDelPanel.AsNoTracking()
            .SingleOrDefaultAsync(p => p.CuentaId == cuentaId && p.SucursalId == sucursalId, ct);
        if (permiso is null || !permiso.VerSucursal)
            return null;
        return new PaseDelPanel(cuenta.Id, cuenta.Nombre, sucursalId, permiso.VerCostosYGanancia);
    }

    /// <summary>Sobrecarga por nombre de cuenta para armar el pase de una sucursal.</summary>
    public async Task<PaseDelPanel?> ArmarPaseAsync(string nombreCuenta, Guid sucursalId, CancellationToken ct = default)
    {
        if (IntentarNormalizarNombre(nombreCuenta) is not { } normalizado)
            return null;
        await using var db = new CentralDbContext(CentralDbContext.Opciones(_carpeta));
        var id = await db.Cuentas.AsNoTracking().Where(c => c.Nombre == normalizado).Select(c => (int?)c.Id).SingleOrDefaultAsync(ct);
        return id is { } cuentaId ? await ArmarPaseAsync(cuentaId, sucursalId, ct) : null;
    }

    /// <summary>Las sucursales enlazadas que la cuenta puede ver (en «Puede» y con contraseña propia).</summary>
    public async Task<IReadOnlyList<SucursalPermitidaPanel>> SucursalesPermitidasAsync(int cuentaId, CancellationToken ct = default)
    {
        await using var db = new CentralDbContext(CentralDbContext.Opciones(_carpeta));
        var cuenta = await db.Cuentas.AsNoTracking().SingleOrDefaultAsync(c => c.Id == cuentaId, ct);
        if (cuenta is null || !cuenta.Activa || cuenta.HuellaContrasena is null)
            return [];

        return await (
            from p in db.PermisosDelPanel.AsNoTracking()
            join s in db.Sucursales.AsNoTracking() on p.SucursalId equals s.Id
            where p.CuentaId == cuentaId && p.VerSucursal
            orderby s.Nombre
            select new SucursalPermitidaPanel(s.Id, s.Nombre, p.VerCostosYGanancia)
        ).ToListAsync(ct);
    }

    /// <summary>Anota una entrada al panel en el rastro y recorta los registros con más de 90 días.</summary>
    public async Task RegistrarEntradaAsync(int cuentaId, string direccion, CancellationToken ct = default)
    {
        var ahora = _reloj.GetUtcNow().UtcDateTime;
        var origen = SanitizarDireccion(direccion);
        await using var db = new CentralDbContext(CentralDbContext.Opciones(_carpeta));
        var cuenta = await db.Cuentas.AsNoTracking().SingleOrDefaultAsync(c => c.Id == cuentaId, ct)
            ?? throw new InvalidOperationException("La cuenta del panel no existe.");
        await AnotarRastroYRecortarAsync(db, cuenta, ahora, origen, ct);
    }

    private static async Task AnotarRastroYRecortarAsync(CentralDbContext db, CuentaDelPanel cuenta, DateTime ahoraUtc, string direccion,
        CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.RastroDelPanel.Add(new RastroDelPanel
        {
            CuentaId = cuenta.Id,
            Cuenta = cuenta.Nombre,
            FechaUtc = ahoraUtc,
            Direccion = direccion,
        });
        await db.SaveChangesAsync(ct);
        var vencido = ahoraUtc.AddDays(-DiasDeRastro);
        await db.RastroDelPanel.Where(r => r.FechaUtc < vencido).ExecuteDeleteAsync(ct);
        await tx.CommitAsync(ct);
    }

    /// <summary>Lista las cuentas del panel con su estado y sus permisos por sucursal (sin contraseñas ni huellas).</summary>
    public async Task<IReadOnlyList<ResumenCuentaPanel>> ListarAsync(CancellationToken ct = default)
    {
        await using var db = new CentralDbContext(CentralDbContext.Opciones(_carpeta));
        var cuentas = await db.Cuentas.AsNoTracking().OrderBy(c => c.Nombre).ToListAsync(ct);
        var permisos = await db.PermisosDelPanel.AsNoTracking().ToListAsync(ct);
        var porCuenta = permisos.ToLookup(p => p.CuentaId, p => new PermisoDeSucursalPanel(p.SucursalId, p.VerSucursal, p.VerCostosYGanancia));

        return cuentas.Select(c => new ResumenCuentaPanel(
            c.Id,
            c.Nombre,
            c.Activa,
            c.HuellaContrasena is not null,
            c.HuellaTemporal is not null ? c.TemporalVenceUtc : null,
            c.CreadaUtc,
            c.ContrasenaCambiadaUtc,
            porCuenta[c.Id].OrderBy(p => p.SucursalId).ToList())).ToList();
    }

    /// <summary>Lee el rastro de entradas (las más recientes primero), opcionalmente filtrado por cuenta.</summary>
    public async Task<IReadOnlyList<RastroDelPanel>> LeerRastroAsync(string? nombreCuenta = null, int limite = 100, CancellationToken ct = default)
    {
        var normalizado = nombreCuenta is null ? null : NormalizarNombre(nombreCuenta);
        await using var db = new CentralDbContext(CentralDbContext.Opciones(_carpeta));
        var consulta = db.RastroDelPanel.AsNoTracking();
        if (normalizado is not null)
            consulta = consulta.Where(r => r.Cuenta == normalizado);
        return await consulta.OrderByDescending(r => r.FechaUtc).ThenByDescending(r => r.Id).Take(Math.Max(1, limite)).ToListAsync(ct);
    }
}

/// <summary>Opciones para las pruebas (contar trabajo/iteraciones sin depender del reloj).</summary>
public sealed class OpcionesDeCuentas
{
    /// <summary>Se invoca cada vez que se ejecuta PBKDF2, con la cantidad de vueltas.</summary>
    public Action<int>? AlDerivar { get; init; }
}

/// <summary>
/// El pase para consultar una sucursal desde el panel: solo lo arma <see cref="CuentasDelPanel.ArmarPaseAsync(int, Guid, CancellationToken)"/>
/// tras validar la cuenta y su permiso en <c>central.db</c>. Constructor <c>internal</c> para que ninguna ruta de la tienda ni código externo
/// pueda fabricarlo.
/// </summary>
public sealed class PaseDelPanel
{
    public int CuentaId { get; }
    public string Cuenta { get; }
    public Guid SucursalId { get; }
    public bool VerCostosYGanancia { get; }

    internal PaseDelPanel(int cuentaId, string cuenta, Guid sucursalId, bool verCostosYGanancia)
    {
        CuentaId = cuentaId;
        Cuenta = cuenta;
        SucursalId = sucursalId;
        VerCostosYGanancia = verCostosYGanancia;
    }
}

public sealed record ContrasenaTemporalEmitida(int CuentaId, string Nombre, string Temporal, DateTime VenceUtc);

public sealed record SesionPanelActiva(Guid SesionId, int CuentaId, string Nombre, DateTime CreadaUtc, DateTime VenceAbsolutoUtc);

public sealed record PermisoDeSucursalPanel(Guid SucursalId, bool VerSucursal, bool VerCostosYGanancia);

public sealed record SucursalPermitidaPanel(Guid SucursalId, string Nombre, bool VerCostosYGanancia);

public sealed record ResumenCuentaPanel(
    int Id,
    string Nombre,
    bool Activa,
    bool TieneContrasenaPropia,
    DateTime? TemporalVenceUtc,
    DateTime CreadaUtc,
    DateTime? ContrasenaCambiadaUtc,
    IReadOnlyList<PermisoDeSucursalPanel> Permisos);

public abstract record ResultadoEntradaPanel
{
    public sealed record Permitido(int CuentaId, string Nombre) : ResultadoEntradaPanel;
    public sealed record RequiereCambio(int CuentaId, string Nombre) : ResultadoEntradaPanel;
    public sealed record Rechazado(string Motivo) : ResultadoEntradaPanel;
}

public abstract record ResultadoCambioContrasena
{
    public sealed record Cambiada(int CuentaId, string Nombre) : ResultadoCambioContrasena;
    public sealed record Invalida(string Motivo) : ResultadoCambioContrasena;
    public sealed record Rechazado(string Motivo) : ResultadoCambioContrasena;
}
