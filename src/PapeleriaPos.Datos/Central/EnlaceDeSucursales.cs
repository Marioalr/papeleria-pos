using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;

namespace PapeleriaPos.Datos.Central;

/// <summary>
/// El enlace de una sucursal con el central (docs/propuestas/central-subida-y-cuadre.md, «El enlace»): el código de un solo uso que se
/// genera en la máquina del central, la llave que se cambia por él una sola vez, y quién es dueño de cada llave. <c>central.db</c> guarda
/// solo huellas (SHA-256) de códigos y llaves; ninguno de los dos va a un registro. Sin DPAPI: no hay nada que descifrar.
/// </summary>
public sealed class EnlaceDeSucursales(string carpeta, TimeProvider reloj)
{
    /// <summary>El verbo del programa que genera un código, en la máquina del central: <c>PapeleriaPos.Servicio central-codigo</c>.</summary>
    public const string Verbo = "central-codigo";

    /// <summary>La opción del verbo para volver a enlazar una sucursal ya enlazada (con llave nueva).</summary>
    public const string OpcionReenlazar = "--reenlazar";

    /// <summary>Cuánto dura un código.</summary>
    public static readonly TimeSpan Vigencia = TimeSpan.FromMinutes(30);

    /// <summary>Al quinto intento con un código que no sirve, los vigentes se anulan.</summary>
    public const int IntentosMaximos = 5;

    /// <summary>Las letras y números de un código: sin 0 ni O, sin 1 ni I, para dictarlo sin equivocarse.</summary>
    public const string Alfabeto = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    /// <summary>Cuántos caracteres tiene un código (se muestra en grupos de 4): unos 60 bits.</summary>
    public const int Largo = 12;

    /// <summary>Solo un enlace a la vez: los intentos fallidos cuentan contra todos los códigos.</summary>
    private static readonly SemaphoreSlim UnoALaVez = new(1, 1);

    /// <summary>
    /// Genera un código y guarda su huella. Devuelve el código (para mostrarlo una vez en la consola de quien lo pidió, nunca en un
    /// registro) y cuándo vence. Con <paramref name="reenlaza"/>, es para cambiarle la llave a esa sucursal, que tiene que estar
    /// enlazada.
    /// </summary>
    public async Task<(string Codigo, DateTime VenceUtc)> GenerarCodigoAsync(Guid? reenlaza = null, CancellationToken ct = default)
    {
        await using var db = new CentralDbContext(CentralDbContext.Opciones(carpeta));
        if (reenlaza is { } sucursal && !await db.Sucursales.AnyAsync(s => s.Id == sucursal, ct))
            throw new InvalidOperationException($"La sucursal {sucursal} no está enlazada: para enlazarla, un código sin «{OpcionReenlazar}».");
        var letras = RandomNumberGenerator.GetString(Alfabeto, Largo);
        var ahora = reloj.GetUtcNow().UtcDateTime;
        var codigo = new CodigoDeEnlace { Huella = Huella(letras), CreadoUtc = ahora, VenceUtc = ahora + Vigencia, Reenlaza = reenlaza };
        db.Codigos.Add(codigo);
        await db.SaveChangesAsync(ct);
        return ($"{letras[..4]}-{letras[4..8]}-{letras[8..]}", codigo.VenceUtc);
    }

    /// <summary>
    /// Cambia un código por la llave de la sucursal. La llave sale de aquí una sola vez; se guarda su huella. Un código que no sirve
    /// (no existe, ya se usó, venció o se anuló) cuenta contra todos los vigentes: al quinto, se anulan.
    /// </summary>
    public async Task<ResultadoDelEnlace> EnlazarAsync(string codigo, Guid sucursal, string nombre, CancellationToken ct = default)
    {
        if (sucursal == Guid.Empty || string.IsNullOrWhiteSpace(nombre))
            return new ResultadoDelEnlace.Invalido("Faltan la sucursal o su nombre.");
        if (nombre.Length > Nucleo.Central.ContratoDeSubida.NombreDeSucursalMaximo || nombre.Any(char.IsControl))
            return new ResultadoDelEnlace.Invalido(
                $"El nombre de la sucursal va en una línea, de hasta {Nucleo.Central.ContratoDeSubida.NombreDeSucursalMaximo} caracteres.");
        await UnoALaVez.WaitAsync(ct);
        try
        {
            await using var db = new CentralDbContext(CentralDbContext.Opciones(carpeta));
            var ahora = reloj.GetUtcNow().UtcDateTime;
            var vigentes = await db.Codigos.Where(c => c.UsadoUtc == null && !c.Anulado && c.VenceUtc > ahora).ToListAsync(ct);
            var huella = Normalizar(codigo) is { Length: Largo } normalizado ? Huella(normalizado) : null;
            var elCodigo = vigentes.FirstOrDefault(c => huella is not null && CryptographicOperations.FixedTimeEquals(
                Encoding.ASCII.GetBytes(c.Huella), Encoding.ASCII.GetBytes(huella)));
            if (elCodigo is null)
            {
                foreach (var vigente in vigentes)
                    vigente.Anulado = ++vigente.Fallidos >= IntentosMaximos;
                await db.SaveChangesAsync(ct);
                return new ResultadoDelEnlace.CodigoQueNoSirve();
            }
            var ya = await db.Sucursales.FindAsync([sucursal], ct);
            if (ya is not null && elCodigo.Reenlaza != sucursal)
                return new ResultadoDelEnlace.YaEnlazada();
            if (ya is null && elCodigo.Reenlaza is not null)
                return new ResultadoDelEnlace.YaEnlazada("Ese código es para volver a enlazar otra sucursal.");

            var llave = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
            if (ya is null)
                db.Sucursales.Add(new SucursalEnlazada { Id = sucursal, Nombre = nombre.Trim(), HuellaDeLlave = Huella(llave), EnlazadaUtc = ahora });
            else
            {
                // La llave de antes deja de servir; la réplica, la época y lo recibido se quedan.
                ya.HuellaDeLlave = Huella(llave);
                ya.Nombre = nombre.Trim();
                ya.EnlazadaUtc = ahora;
            }
            elCodigo.UsadoUtc = ahora;
            await db.SaveChangesAsync(ct);
            return new ResultadoDelEnlace.Enlazada(sucursal, llave);
        }
        finally
        {
            UnoALaVez.Release();
        }
    }

    /// <summary>La sucursal de esta llave, o nada si no es la de ninguna.</summary>
    public async Task<Guid?> SucursalDeLaLlaveAsync(string? llave, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(llave) || llave.Length > 100)
            return null;
        var huella = Encoding.ASCII.GetBytes(Huella(llave));
        await using var db = new CentralDbContext(CentralDbContext.Opciones(carpeta));
        // Son pocas sucursales: se comparan todas, en tiempo constante, en lugar de buscar la huella en la base.
        Guid? deLaLlave = null;
        foreach (var (id, suya) in await db.Sucursales.Select(s => new ValueTuple<Guid, string>(s.Id, s.HuellaDeLlave)).ToListAsync(ct))
            if (CryptographicOperations.FixedTimeEquals(huella, Encoding.ASCII.GetBytes(suya)))
                deLaLlave = id;
        return deLaLlave;
    }

    /// <summary>Un código como lo tecleó alguien: sin guiones ni espacios, en mayúsculas.</summary>
    public static string Normalizar(string? codigo) =>
        new((codigo ?? "").Where(c => c != '-' && !char.IsWhiteSpace(c)).Select(char.ToUpperInvariant).ToArray());

    /// <summary>La huella de un secreto: SHA-256 en hexadecimal, en minúsculas.</summary>
    public static string Huella(string secreto) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(secreto)));
}

/// <summary>Cómo terminó un pedido de enlace.</summary>
public abstract record ResultadoDelEnlace
{
    /// <summary>Enlazada: la llave, que se da una sola vez.</summary>
    public sealed record Enlazada(Guid Sucursal, string Llave) : ResultadoDelEnlace;

    /// <summary>El código no existe, ya se usó, venció o se anuló: el mismo motivo para todos (HTTP 401).</summary>
    public sealed record CodigoQueNoSirve() : ResultadoDelEnlace
    {
        public string Motivo => "El código no sirve: pide uno nuevo en el central (central-codigo). Es de un solo uso y vence a los 30 minutos.";
    }

    /// <summary>La sucursal ya está enlazada y el código no es para volver a enlazarla (HTTP 409).</summary>
    public sealed record YaEnlazada(string Motivo =
        "Esta sucursal ya está enlazada. Para cambiarle la llave, pide en el central un código con «central-codigo --reenlazar <sucursal>».")
        : ResultadoDelEnlace;

    /// <summary>El pedido no se puede usar (HTTP 400).</summary>
    public sealed record Invalido(string Motivo) : ResultadoDelEnlace;
}
