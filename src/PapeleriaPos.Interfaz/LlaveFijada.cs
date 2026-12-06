using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace PapeleriaPos.Interfaz;

/// <summary>
/// TLS con la llave del servicio fijada (auditoría 2, A6-12; docs/propuestas/sesion-y-tls.md, decisión 1): la caja, el instalador y
/// el propio servicio aceptan el certificado de la caja principal solo si su llave pública es la que guardan desde el alta
/// (<c>LlaveDelServicio</c> de caja.json). El nombre, las fechas y la cadena no cuentan: la dirección de la caja principal cambia, la
/// PC puede no tener bien la hora y no hay ninguna autoridad de por medio. Nunca «acepta cualquier certificado».
/// </summary>
public static class LlaveFijada
{
    /// <summary>
    /// Si el certificado trae esa llave pública (SubjectPublicKeyInfo en base64, como la guarda la caja), comparada en tiempo
    /// constante. Sin certificado, sin llave guardada o con una que no se lee: no.
    /// </summary>
    public static bool EsLaLlave(X509Certificate? certificado, string? llaveDelServicio)
    {
        if (certificado is null || string.IsNullOrEmpty(llaveDelServicio))
            return false;
        byte[] esperada;
        try
        {
            esperada = Convert.FromBase64String(llaveDelServicio);
        }
        catch (FormatException)
        {
            return false;
        }
        var propio = certificado as X509Certificate2;
        var leido = propio ?? X509CertificateLoader.LoadCertificate(certificado.GetRawCertData());
        try
        {
            return CryptographicOperations.FixedTimeEquals(leido.PublicKey.ExportSubjectPublicKeyInfo(), esperada);
        }
        catch (CryptographicException)
        {
            return false;
        }
        finally
        {
            if (propio is null)
                leido.Dispose();
        }
    }

    /// <summary>
    /// La llave pública de un certificado como la guarda la caja (SubjectPublicKeyInfo en base64): la que se aprende en el alta, antes de
    /// tener otra con qué compararla (decisión 1, «El alta de una caja o un celular nuevo»). Vacía si no se lee.
    /// </summary>
    public static string? LlaveDe(X509Certificate? certificado)
    {
        if (certificado is null)
            return null;
        var propio = certificado as X509Certificate2;
        var leido = propio ?? X509CertificateLoader.LoadCertificate(certificado.GetRawCertData());
        try
        {
            return Convert.ToBase64String(leido.PublicKey.ExportSubjectPublicKeyInfo());
        }
        catch (CryptographicException)
        {
            return null;
        }
        finally
        {
            if (propio is null)
                leido.Dispose();
        }
    }

    /// <summary>
    /// La revisión del certificado para un cliente de .NET (<see cref="SslClientAuthenticationOptions.RemoteCertificateValidationCallback"/>):
    /// solo la llave guardada, la que diga <paramref name="llaveDelServicio"/> en el momento del saludo (cambia al dar de alta otra
    /// vez o al cambiar la llave del servicio). Los errores de la cadena y del nombre se ignoran a propósito: lo fijado es la llave.
    /// </summary>
    public static RemoteCertificateValidationCallback Revision(Func<string?> llaveDelServicio) =>
        (_, certificado, _, _) => EsLaLlave(certificado, llaveDelServicio());
}
