using System.Text.RegularExpressions;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Servicio;

namespace PapeleriaPos.Pruebas.Instalacion;

/// <summary>
/// La regla del firewall del puerto cifrado (5082, auditoría 2, 2G) es la misma en los tres scripts que la ponen: el nombre, TCP 5082, solo
/// la red local y cualquier perfil. Ninguno la pone callado: si no queda, lo dice con lo que contestó netsh y la línea para abrirla, y nunca
/// detiene lo que hacía. actualizar.ps1 la abre al terminar bien (también con «ya está instalada» y al terminar una cortada), nunca al
/// regresar. Que de verdad la abra en una PC sin ella, y lo que dice cuando netsh no puede, lo prueba instalacion.yml en Windows.
/// </summary>
public sealed class ReglaDelPuertoCifradoTests
{
    private const string Nombre = "Papeleria POS - cajas cifrado";

    private const string LaRegla =
        "netsh advfirewall firewall add rule name=\"$reglaCifrado\" dir=in action=allow protocol=TCP localport=5082 remoteip=localsubnet profile=any";

    /// <summary>La línea para copiar que da el aviso: la misma regla, con el nombre escrito.</summary>
    private const string ParaCopiar =
        "netsh advfirewall firewall add rule name=`\"$reglaCifrado`\" dir=in action=allow protocol=TCP localport=5082 remoteip=localsubnet profile=any";

    /// <summary>El script sin comentarios, con LF (en Windows el repositorio sale con CRLF).</summary>
    private static string Script(string nombre) =>
        ContratoDelInstaladorTests.SinComentarios(ContratoDelInstaladorTests.Leer("instalacion", nombre).Replace("\r\n", "\n"));

    /// <summary>Una función, de su «function Nombre» a la «}» con que cierra, al principio del renglón.</summary>
    private static string Funcion(string script, string nombre)
    {
        var funcion = Regex.Match(script, $@"^function {Regex.Escape(nombre)}(?=[ (]).*?^\}}", RegexOptions.Multiline | RegexOptions.Singleline);
        Assert.True(funcion.Success, $"No está «function {nombre}»");
        return funcion.Value;
    }

    [Theory]
    [InlineData("actualizar.ps1")]
    [InlineData("instalar-servicio.ps1")]
    [InlineData("instalar-pc.ps1")]
    public void La_regla_es_la_misma_en_los_tres_y_ninguno_la_pone_callado(string nombre)
    {
        var script = Script(nombre);
        Assert.Contains($"$reglaCifrado = '{Nombre}'", script);
        // Un solo lugar la agrega, y es esa línea.
        var agrega = Regex.Matches(script, @"netsh advfirewall firewall add rule name=""\$reglaCifrado""[^\n|]*?profile=\w+");
        Assert.Equal(LaRegla, Assert.Single(agrega).Value);

        var abrir = Funcion(script, "Abrir-El-Cifrado");
        // Lo que contesta netsh se guarda para decirlo: nada a Out-Null.
        Assert.Contains(LaRegla + " 2>&1", abrir);
        Assert.DoesNotMatch(@"profile=any\s*\|\s*Out-Null", abrir);
        // Si falta la revisa antes (no la pone dos veces) y después (si no quedó, no la da por puesta).
        Assert.Equal(2, Regex.Matches(abrir, @"\(Regla(-Esta)? \$reglaCifrado\)").Count);
        // Si no quedó: el aviso, lo que dijo netsh y la línea para abrirla a mano.
        Assert.Contains("AVISO: no se pudo abrir en el firewall el puerto cifrado (5082)", abrir);
        Assert.Contains("Lo que dijo netsh: $dijo", abrir);
        Assert.Contains("en PowerShell como administrador", abrir);
        Assert.Contains(ParaCopiar, abrir);
        // Nunca detiene lo que hacía, y lo que escribe va sin acentos, como todo lo que dicen los scripts.
        Assert.DoesNotMatch(@"\b(Terminar|Salir|Regresar|Fallo|exit|throw)\b", abrir);
        Assert.DoesNotMatch("[áéíóúñÁÉÍÓÚÑ]", abrir);
    }

    [Fact]
    public void El_puerto_es_el_del_servicio_y_el_de_la_caja_y_al_desinstalar_se_quita()
    {
        Assert.Contains($" localport={PuertoCifrado.PuertoPorOmision} ", LaRegla);
        Assert.Contains($" localport={ConexionCaja.PuertoCifradoPorOmision} ", LaRegla);
        // Las pruebas de Windows buscan la regla con ese nombre.
        Assert.Contains($"name='{Nombre}'", ContratoDelInstaladorTests.Leer(".github", "instalacion", "ayudas.ps1"));
        Assert.Contains($"-DisplayName '{Nombre}'", ContratoDelInstaladorTests.Leer(".github", "instalacion", "ayudas.ps1"));
        // instalar-servicio.ps1 -Quitar la quita (el asistente llega ahí al desinstalar, con instalar-pc.ps1 -Paso quitar).
        var quitar = Regex.Match(Script("instalar-servicio.ps1"), @"^if \(\$Quitar\) \{.*?^\}", RegexOptions.Multiline | RegexOptions.Singleline);
        Assert.True(quitar.Success, "No está «if ($Quitar)» en instalar-servicio.ps1");
        Assert.Contains("netsh advfirewall firewall delete rule name=\"$reglaCifrado\"", quitar.Value);
    }

    /// <summary>
    /// En actualizar.ps1 el aviso solo dice qué falló y qué quiere decir, no cómo quedó la caja: también sale con «ya está instalada», con el
    /// servicio que puede estar detenido. Lo de otro firewall es una pista: dice sin condiciones que ahí también hay que abrirlo, y nunca
    /// detiene nada ni avienta un error hacia afuera.
    /// </summary>
    [Fact]
    public void En_actualizar_el_aviso_no_dice_como_quedo_y_la_pista_de_otro_firewall_no_detiene_nada()
    {
        var script = Script("actualizar.ps1");
        var abrir = Funcion(script, "Abrir-El-Cifrado");
        Assert.Contains("'AVISO: no se pudo abrir en el firewall el puerto cifrado (5082): las otras cajas y los celulares no entran por la red "
            + "cifrada hasta abrirlo.'", abrir);
        Assert.DoesNotMatch(@"AVISO:[^\n]*\b(quedo|vende|actualizada|instalad)", abrir);

        var otro = Funcion(script, "Otro-Firewall");
        Assert.Contains("\"Ojo: esta PC tiene otro firewall ($($otros -join ', ')). Abre ahi tambien el puerto TCP 5082 para la red local: hasta "
            + "abrirlo, las otras cajas y los celulares no entran por la red cifrada.\"", otro);
        Assert.DoesNotMatch(@"\b(Terminar|Salir|Regresar|Fallo|exit|throw|break)\b", otro);
        // Lo único que puede fallar (leer Windows Security) va dentro de su try, y su catch solo regresa.
        var intento = Regex.Match(otro, @"try \{(?<dentro>.*?)\} catch \{ return \}", RegexOptions.Singleline);
        Assert.True(intento.Success, "Otro-Firewall sin «try { … } catch { return }»");
        Assert.Contains("Get-CimInstance", intento.Groups["dentro"].Value);
        Assert.Contains("-ErrorAction Stop", intento.Groups["dentro"].Value);
        Assert.DoesNotContain("-ErrorAction Stop", otro.Replace(intento.Value, ""));
        Assert.DoesNotMatch("[áéíóúñÁÉÍÓÚÑ]", otro);
    }

    [Fact]
    public void Actualizar_la_abre_al_terminar_bien_y_nunca_al_regresar()
    {
        var script = Script("actualizar.ps1");
        // Las tres salidas que quedan bien: la actualización, la que termina una cortada y «ya está instalada». Justo antes, la abre.
        var salidas = Regex.Matches(script, @"^\s*Salir 0\s*$", RegexOptions.Multiline);
        Assert.Equal(3, salidas.Count);
        foreach (Match salida in salidas)
            Assert.Equal("Abrir-El-Cifrado", script[..salida.Index].TrimEnd().Split('\n')[^1].Trim());
        Assert.Equal(3, Regex.Matches(script, @"^\s*Abrir-El-Cifrado\s*$", RegexOptions.Multiline).Count);
        Assert.DoesNotContain("Abrir-El-Cifrado", Funcion(script, "Regresar"));
        Assert.DoesNotContain("Abrir-El-Cifrado", Funcion(script, "Terminar"));
        // Solo en una PC con el servicio: en una que solo tiene la caja, ahí no escucha nada.
        Assert.Contains("Servicio-Instalado", Funcion(script, "Abrir-El-Cifrado"));
    }
}
