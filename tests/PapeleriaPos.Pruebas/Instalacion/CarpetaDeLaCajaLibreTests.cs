using System.Text.RegularExpressions;

namespace PapeleriaPos.Pruebas.Instalacion;

/// <summary>
/// Tienda, 2026-11-30: la primera actualización desde la caja (Configuración › Actualización, de la 1.0.97 a la 1.0.101) regresó sola
/// a la de antes porque actualizar.ps1 no pudo cambiarle el nombre a la carpeta de la caja: «El proceso no puede obtener acceso al
/// archivo porque está siendo utilizado en otro proceso». El acceso directo abre la caja con su carpeta como carpeta actual, y lo que
/// la caja abre la hereda (el instalador, Word, Edge); mientras uno de ellos viva, Windows no deja cambiarle el nombre. La caja es de
/// WPF y aquí no se compila: se revisa su código. Que actualizar.ps1 espere y lo diga se prueba de verdad en Windows
/// (.github/workflows/instalacion.yml, «Con la carpeta de la caja ocupada»).
/// </summary>
public sealed class CarpetaDeLaCajaLibreTests
{
    private static readonly string Raiz = ServicioJsonTests.RaizDelRepositorio();

    private static IEnumerable<(string Archivo, string Texto)> CodigoDeLaCaja() =>
        Directory.EnumerateFiles(Path.Combine(Raiz, "src", "PapeleriaPos.Caja"), "*.cs", SearchOption.AllDirectories)
            .Where(a => !a.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !a.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            .Select(a => (Path.GetFileName(a), File.ReadAllText(a)));

    [Fact]
    public void Todo_lo_que_abre_la_caja_dice_en_que_carpeta_corre()
    {
        var faltan = new List<string>();
        var vistos = 0;
        foreach (var (archivo, texto) in CodigoDeLaCaja())
        {
            foreach (Match m in Regex.Matches(texto, @"ProcessStartInfo\b[^;]*;"))
            {
                vistos++;
                if (!m.Value.Contains("WorkingDirectory", StringComparison.Ordinal))
                    faltan.Add($"{archivo}: {m.Value.Split('\n')[0].Trim()}");
            }
            // Process.Start("programa", …) no deja decir la carpeta.
            foreach (Match m in Regex.Matches(texto, @"Process\.Start\(\s*(""|\$""|[a-zA-Z_][\w.]*\s*,)"))
                faltan.Add($"{archivo}: {m.Value} (con ProcessStartInfo y su WorkingDirectory)");
        }
        Assert.True(vistos >= 5, $"Solo se encontraron {vistos} ProcessStartInfo en la caja: ¿cambió cómo abre los programas?");
        ContratoDelInstaladorTests.Faltan(faltan);
    }

    [Fact]
    public void El_instalador_de_la_tienda_se_abre_en_su_propia_carpeta()
    {
        var codigo = File.ReadAllText(Path.Combine(Raiz, "src", "PapeleriaPos.Caja", "EquipoPrueba.cs"));
        Assert.Contains("Process.Start(ComoAbrir(instalador, enSilencio));", codigo);
        Assert.Contains("WorkingDirectory = Path.GetDirectoryName(Path.GetFullPath(instalador)) ?? Path.GetTempPath()", codigo);
        Assert.Contains("UseShellExecute = true", codigo);
    }

    [Fact]
    public void El_asistente_corre_todo_desde_su_carpeta_temporal()
    {
        // Exec(programa, parámetros, carpeta, …): con '' hereda la del que lo abrió, que puede ser la de la caja.
        // Del texto tal cual: ContratoDelInstaladorTests.Codigo quita lo que va entre llaves, y con eso el '{tmp}'.
        var asistente = ContratoDelInstaladorTests.Leer("instalacion", "papeleria-pos.iss");
        var llamadas = Regex.Matches(asistente[asistente.IndexOf("[Code]", StringComparison.Ordinal)..], @"\bExec\((?:[^;]*?)\bSW_HIDE\b", RegexOptions.Singleline);
        Assert.True(llamadas.Count >= 5, $"Solo se encontraron {llamadas.Count} Exec en el asistente");
        ContratoDelInstaladorTests.Faltan(llamadas
            .Where(m => !Regex.IsMatch(m.Value, @"ExpandConstant\('\{tmp\}'\),\s*SW_HIDE"))
            .Select(m => m.Value.Split('\n')[0].Trim()));
    }

    [Fact]
    public void Actualizar_espera_a_que_se_suelte_la_carpeta_y_dice_cual_es_y_que_hacer()
    {
        var script = ContratoDelInstaladorTests.Leer("instalacion", "actualizar.ps1");
        var segundos = Regex.Match(script, @"^\$SegundosParaSoltarUnaCarpeta = (\d+)\s*$", RegexOptions.Multiline);
        Assert.True(segundos.Success, "Falta $SegundosParaSoltarUnaCarpeta");
        Assert.InRange(int.Parse(segundos.Groups[1].Value), 30, 120);

        var mover = ContratoDelInstaladorTests.SinComentarios(ContratoDelInstaladorTests.FuncionDelScript(script, "Mover-Carpeta"));
        Assert.Contains("(Get-Date).AddSeconds($SegundosParaSoltarUnaCarpeta)", mover);
        Assert.Contains("-ErrorAction Stop", mover);
        // El error dice la carpeta, quién la tiene (si se sabe) y qué hacer; Regresar lo repite en su último renglón, que es lo que llega a
        // la pantalla del instalador (Lo_ultimo_que_dice_actualizar_al_regresar_es_por_que).
        Assert.Contains("no se pudo cambiar de nombre la carpeta $desde", mover);
        Assert.Contains("Quien-Tiene-La-Carpeta $desde", mover);
        Assert.Contains("Explorador de archivos", mover);
        Assert.DoesNotContain("$intento -ge 5", mover);
        // Lo que escribe va sin acentos, como todo lo que dice actualizar.ps1.
        Assert.DoesNotMatch("[áéíóúñ]", mover);
    }

    [Fact]
    public void Lo_ultimo_que_dice_actualizar_al_regresar_es_por_que()
    {
        // El instalador enseña solo los últimos 3 renglones (instalar-pc.ps1, Lo-Que-Dijo): el porqué va en el último, no al principio.
        Assert.Contains("($lineas | Select-Object -Last $cuantos)", ContratoDelInstaladorTests.Leer("instalacion", "instalar-pc.ps1"));
        var regresar = ContratoDelInstaladorTests.SinComentarios(
            ContratoDelInstaladorTests.FuncionDelScript(ContratoDelInstaladorTests.Leer("instalacion", "actualizar.ps1"), "Regresar"));
        foreach (var salida in new[] { "Salir 1", "Salir 2" })
        {
            var antes = regresar[..regresar.IndexOf(salida, StringComparison.Ordinal)].TrimEnd();
            Assert.EndsWith("Escribir \"La version nueva no quedo porque $porque.\"", antes);
        }
    }
}
