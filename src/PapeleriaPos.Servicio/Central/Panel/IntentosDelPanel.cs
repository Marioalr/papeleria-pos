using System.Net;
using Microsoft.Extensions.Logging.Abstractions;
using PapeleriaPos.Datos.Central;

namespace PapeleriaPos.Servicio.Central.Panel;

/// <summary>
/// Freno de intentos fallidos de entrada al panel (docs/propuestas/central-panel.md, «3. El acceso», paso P1b):
/// cinco intentos fallidos imponen 15 minutos de espera por cuenta y por dirección (sin confianza local: 127.0.0.1 también
/// cuenta) y dejan un aviso en <c>central-avisos</c>. El aviso nunca repite lo tecleado (ni la contraseña ni el nombre de una
/// cuenta que no existe): solo dice cuántos fueron, desde qué dirección y, si la cuenta existe, cuál.
/// </summary>
public sealed class IntentosDelPanel(
    string carpeta,
    CuentasDelPanel cuentas,
    TimeProvider reloj,
    ILogger<IntentosDelPanel>? registro = null)
{
    public const int Permitidos = 5;
    public static readonly TimeSpan Espera = TimeSpan.FromMinutes(15);
    public static readonly TimeSpan Olvido = TimeSpan.FromHours(1);
    public const string MensajeBloqueado = "Demasiados intentos fallidos. Espera 15 minutos antes de volver a intentar.";
    private const int EntradasSinLimpiar = 256;

    private sealed class Estado
    {
        public int Intentos;
        public DateTime UltimoUtc;
        public DateTime? BloqueadoHastaUtc;
        public bool Avisado;
    }

    private readonly Dictionary<string, Estado> _porDireccion = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Estado> _porCuenta = new(StringComparer.Ordinal);
    private readonly ILogger<IntentosDelPanel> _registro = registro ?? NullLogger<IntentosDelPanel>.Instance;

    private DateTime Ahora => reloj.GetUtcNow().UtcDateTime;

    /// <summary>Dirección del origen para el freno y el rastro; sin exención para 127.0.0.1 (no hay confianza local).</summary>
    public static string DireccionDe(HttpContext contexto)
    {
        var ip = contexto.Connection.RemoteIpAddress;
        if (ip is null)
            return "sin-direccion";
        if (ip.IsIPv4MappedToIPv6)
            ip = ip.MapToIPv4();
        return ip.ToString();
    }

    /// <summary>Indica si la dirección o la cuenta están esperando los 15 minutos.</summary>
    public bool EstaBloqueado(string direccion, string? nombre)
    {
        var ahora = Ahora;
        var cuenta = Normalizar(nombre);
        lock (_porDireccion)
        {
            if (EstaBloqueadoEn(_porDireccion, direccion, ahora))
                return true;
            if (cuenta is not null && EstaBloqueadoEn(_porCuenta, cuenta, ahora))
                return true;
            return false;
        }
    }

    /// <summary>
    /// Registra un intento fallido por dirección y por cuenta. Devuelve <c>true</c> si ya alcanzó el tope de 5 y quedó
    /// bloqueado 15 minutos; la primera vez que se bloquea deja un aviso en <c>central.db</c> (<c>central-avisos</c>).
    /// </summary>
    public async Task<bool> RegistrarFalloAsync(string direccion, string? nombre, CancellationToken ct = default)
    {
        var ahora = Ahora;
        var cuenta = Normalizar(nombre);
        bool bloqueadoAhora;
        bool debeAvisar;
        int intentosAviso;

        lock (_porDireccion)
        {
            LimpiarVencidos(_porDireccion, ahora);
            LimpiarVencidos(_porCuenta, ahora);

            var dirEstado = RegistrarEn(_porDireccion, direccion, ahora);
            var ctaEstado = cuenta is not null ? RegistrarEn(_porCuenta, cuenta, ahora) : null;

            bloqueadoAhora = dirEstado.BloqueadoHastaUtc > ahora || ctaEstado?.BloqueadoHastaUtc > ahora;
            debeAvisar = (dirEstado.BloqueadoHastaUtc > ahora && !dirEstado.Avisado)
                || (ctaEstado?.BloqueadoHastaUtc > ahora && !ctaEstado.Avisado);

            if (dirEstado.BloqueadoHastaUtc > ahora)
                dirEstado.Avisado = true;
            if (ctaEstado?.BloqueadoHastaUtc > ahora)
                ctaEstado.Avisado = true;

            intentosAviso = Math.Max(dirEstado.Intentos, ctaEstado?.Intentos ?? 0);
        }

        if (debeAvisar)
            await EscribirAvisoAsync(direccion, nombre, intentosAviso, ahora, ct);

        return bloqueadoAhora;
    }

    /// <summary>Limpia los contadores cuando la entrada fue buena.</summary>
    public void Reiniciar(string direccion, string? nombre)
    {
        var cuenta = Normalizar(nombre);
        lock (_porDireccion)
        {
            _porDireccion.Remove(direccion);
            if (cuenta is not null)
                _porCuenta.Remove(cuenta);
        }
    }

    private Estado RegistrarEn(Dictionary<string, Estado> tabla, string llave, DateTime ahora)
    {
        if (!tabla.TryGetValue(llave, out var estado) || ahora < estado.UltimoUtc || ahora - estado.UltimoUtc >= Olvido)
            tabla[llave] = estado = new Estado();
        else if (estado.BloqueadoHastaUtc is { } hasta && ahora >= hasta)
            tabla[llave] = estado = new Estado();

        estado.Intentos++;
        estado.UltimoUtc = ahora;
        if (estado.Intentos >= Permitidos && estado.BloqueadoHastaUtc is null)
            estado.BloqueadoHastaUtc = ahora + Espera;
        return estado;
    }

    private static bool EstaBloqueadoEn(Dictionary<string, Estado> tabla, string llave, DateTime ahora)
    {
        if (!tabla.TryGetValue(llave, out var estado) || estado.BloqueadoHastaUtc is not { } hasta)
            return false;
        if (ahora < hasta)
            return true;
        tabla.Remove(llave);
        return false;
    }

    private static void LimpiarVencidos(Dictionary<string, Estado> tabla, DateTime ahora)
    {
        if (tabla.Count <= EntradasSinLimpiar)
            return;
        foreach (var llave in tabla.Where(p => ahora - p.Value.UltimoUtc >= Olvido && (p.Value.BloqueadoHastaUtc is null || ahora >= p.Value.BloqueadoHastaUtc)).Select(p => p.Key).ToList())
            tabla.Remove(llave);
    }

    private async Task EscribirAvisoAsync(string direccion, string? nombreTecleado, int intentos, DateTime ahora, CancellationToken ct)
    {
        try
        {
            var cuentaExistente = await cuentas.CuentaExistenteAsync(nombreTecleado, ct);
            var texto = cuentaExistente is not null
                ? $"Panel: {intentos} intentos fallidos para la cuenta «{cuentaExistente}» desde {direccion}; espera 15 minutos."
                : $"Panel: {intentos} intentos fallidos con una cuenta que no existe desde {direccion}; espera 15 minutos.";

            // Nunca se registra ni el nombre inexistente tecleado ni la contraseña.
            _registro.LogWarning("Panel bloqueado 15 minutos por {Intentos} intentos fallidos desde {Direccion} ({Cuenta}).",
                intentos, direccion, cuentaExistente ?? "cuenta inexistente");

            await using var db = new CentralDbContext(CentralDbContext.Opciones(carpeta));
            db.Avisos.Add(new AvisoDelCentral
            {
                SucursalId = null,
                FechaUtc = ahora,
                UltimaUtc = ahora,
                Texto = texto,
                Motivo = null,
            });
            await db.SaveChangesAsync(ct);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _registro.LogWarning(ex, "No se pudo guardar el aviso de intentos fallidos del panel desde {Direccion}.", direccion);
        }
    }

    private static string? Normalizar(string? nombre)
    {
        var limpio = (nombre ?? "").Trim().ToLowerInvariant();
        return limpio.Length is > 0 and <= CuentasDelPanel.LargoMaximoNombre ? limpio : null;
    }
}
