using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace PapeleriaPos.Nucleo.Contratos;

// La copia firmada (auditoría 2, A9-06; docs/propuestas/sesion-y-tls.md, decisión 4): aparte de Contratos.cs, que comparten muchos grupos.

/// <summary>
/// La firma del servicio sobre lo que una caja decide sin conexión: quién entra (cada usuario con el hash de su PIN) y qué puede (sus
/// permisos). Cubre la caja a la que va, la base de la copia, cuándo se hizo y la huella de eso; la hace la llave del servicio.
/// </summary>
/// <param name="Huella">La de <see cref="FirmaDeLaCopia.Huella"/> sobre los usuarios y permisos de la copia de esa caja.</param>
public sealed record FirmaDeLaCopiaDto(Guid CajaId, Guid Base, DateTime FechaUtc, string Huella, string Firma);

/// <summary>Lo que firman el servicio y revisa la caja, igual en los dos lados.</summary>
public static class FirmaDeLaCopia
{
    /// <summary>El prefijo propio de esta firma: con la misma llave se firman otras cosas (la identidad), y ninguna sirve por otra.</summary>
    private const string Prefijo = "papeleria-pos/copia-de-la-caja/1";

    /// <summary>Lo más que puede envejecer sin la caja principal: después la caja sigue vendiendo, pero sin conexión no entra nadie nuevo.</summary>
    public static readonly TimeSpan Vejez = TimeSpan.FromDays(7);

    public static string Ruta(Guid cajaId) => $"api/cajas/{cajaId}/copia/firma";

    /// <summary>
    /// La huella (SHA-256, base64 para URL) de los usuarios y permisos de una copia, en un orden fijo y con cada texto escapado como en JSON:
    /// la misma copia da la misma huella en el servicio y en la caja.
    /// </summary>
    public static string Huella(IEnumerable<UsuarioLocalDto> usuarios, IEnumerable<PermisosLocalesDto> permisos)
    {
        var texto = new StringBuilder();
        foreach (var u in usuarios.OrderBy(u => u.Id))
            texto.Append("u\n").Append(u.Id.ToString("D")).Append('\n').Append(JsonSerializer.Serialize(u.Usuario)).Append('\n')
                .Append((int)u.Rol).Append('\n').Append(JsonSerializer.Serialize(u.PinHash)).Append('\n').Append(u.Activo ? '1' : '0').Append('\n');
        foreach (var p in permisos.OrderBy(p => p.UsuarioId?.ToString("D") ?? ""))
        {
            texto.Append("p\n").Append(p.UsuarioId?.ToString("D") ?? "-").Append('\n');
            foreach (var x in p.Permisos.OrderBy(x => x.Accion))
                texto.Append((int)x.Accion).Append(':').Append((int)x.Nivel).Append(':')
                    .Append(x.UmbralCentavos?.ToString(CultureInfo.InvariantCulture) ?? "-").Append(':').Append(x.PideMotivo ? '1' : '0').Append('\n');
        }
        return Base64Url(SHA256.HashData(Encoding.UTF8.GetBytes(texto.ToString())));
    }

    /// <summary>Lo que se firma: el prefijo, la caja, la base de la copia, la fecha (al segundo) y la huella.</summary>
    public static byte[] Mensaje(Guid cajaId, Guid laBase, DateTime fechaUtc, string huella) => Encoding.UTF8.GetBytes(
        $"{Prefijo}\n{cajaId:D}\n{laBase:D}\n{fechaUtc.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)}\n{huella}");

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
