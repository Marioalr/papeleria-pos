using System.Security.Cryptography;
using System.Text;

namespace PapeleriaPos.Nucleo.Turnos;

/// <summary>
/// La huella larga de la llave del servicio (auditoría 2, A6-12; docs/propuestas/sesion-y-tls.md, decisión 1, «El alta de una caja o un
/// celular nuevo»): la que compara el dueño al dar de alta un equipo, entre lo que enseña el equipo nuevo (la llave del certificado de su
/// conexión TLS) y Configuración › Cajas de la caja principal. 20 caracteres en grupos de 4 (100 bits), del alfabeto base32 sin las letras
/// que se confunden (I, L, O, U). La calculan igual el servicio, la caja y la app, con los mismos casos de prueba.
/// </summary>
public static class HuellaLarga
{
    /// <summary>Con qué se calcula: una huella de otro uso no coincide nunca con esta.</summary>
    private const string Contexto = "papeleria-pos/huella-del-servicio/1\n";

    private const string Alfabeto = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

    /// <summary>De la llave pública del servicio (SubjectPublicKeyInfo en base64, como la guardan las cajas); vacía si no se lee.</summary>
    public static string? De(string? llavePublica)
    {
        byte[] llave;
        try
        {
            llave = Convert.FromBase64String(llavePublica ?? "");
        }
        catch (FormatException)
        {
            return null;
        }
        if (llave.Length == 0)
            return null;
        var hash = SHA256.HashData([.. Encoding.ASCII.GetBytes(Contexto), .. llave]);
        // Los primeros 100 bits, de 5 en 5.
        var texto = new StringBuilder(24);
        for (var i = 0; i < 20; i++)
        {
            if (i > 0 && i % 4 == 0)
                texto.Append('-');
            var bit = i * 5;
            var dos = (hash[bit / 8] << 8) | hash[bit / 8 + 1];
            texto.Append(Alfabeto[(dos >> (11 - bit % 8)) & 0x1F]);
        }
        return texto.ToString();
    }
}
