using System.Text.RegularExpressions;

namespace PapeleriaPos.Pruebas.Instalacion;

/// <summary>
/// Tienda, 2026-11-30: la primera actualización desde la caja (Configuración › Actualización, de la 1.0.97 a la 1.0.101) regresó sola
/// a la de antes porque actualizar.ps1 no pudo cambiarle el nombre a la carpeta de la caja: «El proceso no puede obtener acceso al
/// archivo porque está siendo utilizado en otro proceso». El acceso directo abre la caja con su carpeta como carpeta actual, y lo que
/// la caja abre la hereda (el instalador, Word, Edge); mientras uno de ellos viva, Windows no deja cambiarle el nombre. La caja es de
/// WPF y aquí no se compila: se revisa su código. Que actualizar.ps1 espere, no cambie nada y lo diga se prueba de verdad en Windows
/// (.github/workflows/instalacion.yml, «Con la carpeta de la caja ocupada…»), y el instalador abierto desde la carpeta de la caja, en
/// .github/workflows/prueba.yml («Abierto desde la carpeta de la caja»).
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
    public void El_instalador_abierto_desde_la_carpeta_del_programa_no_empieza()
    {
        // Una caja de antes del arreglo lo sigue abriendo con su carpeta como carpeta actual: avisa antes de cambiar nada.
        var inicio = ContratoDelInstaladorTests.FuncionDelAsistente("InitializeSetup");
        var revisar = inicio.IndexOf("if AbiertoDesdeLaCarpetaDelPrograma then", StringComparison.Ordinal);
        Assert.True(revisar >= 0, "InitializeSetup no revisa la carpeta actual");
        Assert.True(revisar < inicio.IndexOf("ExtractTemporaryFile", StringComparison.Ordinal), "Revisa después de empezar a hacer cosas");
        var asistente = ContratoDelInstaladorTests.Leer("instalacion", "papeleria-pos.iss");
        Assert.Contains("Pos(Programa, Actual) = 1", asistente);
        Assert.Contains("GetCurrentDir", asistente);
        Assert.Contains("abre el instalador desde el Explorador de archivos", asistente);
    }

    [Fact]
    public void Actualizar_espera_solo_si_esta_ocupada_y_dice_cual_quien_y_que_hacer()
    {
        var script = ContratoDelInstaladorTests.Leer("instalacion", "actualizar.ps1");
        var segundos = Regex.Match(script, @"^\$SegundosParaSoltarUnaCarpeta = (\d+)\s*$", RegexOptions.Multiline);
        Assert.True(segundos.Success, "Falta $SegundosParaSoltarUnaCarpeta");
        Assert.InRange(int.Parse(segundos.Groups[1].Value), 30, 120);

        var mover = ContratoDelInstaladorTests.SinComentarios(ContratoDelInstaladorTests.FuncionDelScript(script, "Mover-Carpeta"));
        Assert.Contains("(Get-Date).AddSeconds($SegundosParaSoltarUnaCarpeta)", mover);
        Assert.Contains("-ErrorAction Stop", mover);
        // Otro error (ya existe la de destino, no está la de origen) no espera.
        Assert.True(mover.IndexOf("if (-not (Esta-Ocupada $_)) { throw", StringComparison.Ordinal) < mover.IndexOf("Start-Sleep", StringComparison.Ordinal));
        Assert.Contains("@(5, 32, 33)", ContratoDelInstaladorTests.FuncionDelScript(script, "Esta-Ocupada"));
        Assert.Contains("la carpeta $desde siguio ocupada", mover);
        Assert.Contains("Quien-Tiene-La-Carpeta $desde", mover);
        Assert.Contains("como el mismo instalador si se abrio desde la caja", mover);
        Assert.Contains("Explorador de archivos", mover);
        Assert.DoesNotContain("$intento -ge 5", mover);
        // Lo que escribe va sin acentos, como todo lo que dice actualizar.ps1.
        Assert.DoesNotMatch("[áéíóúñ]", mover);
        Assert.Contains("AddSeconds(10)", ContratoDelInstaladorTests.FuncionDelScript(script, "Quien-Tiene-La-Carpeta"));
    }

    [Fact]
    public void Actualizar_revisa_la_carpeta_de_la_caja_antes_de_detener_el_servicio()
    {
        var script = ContratoDelInstaladorTests.SinComentarios(ContratoDelInstaladorTests.Leer("instalacion", "actualizar.ps1"));
        var revisar = script.IndexOf("    Revisar-Que-Se-Mueve $carpetaCaja", StringComparison.Ordinal);
        Assert.True(revisar > script.IndexOf("    Cerrar-Caja\n", StringComparison.Ordinal), "Se revisa antes de cerrar la caja");
        Assert.True(revisar < script.IndexOf("Detener-Servicio\n            Escribir 'Respaldando", StringComparison.Ordinal), "Se revisa después de detener el servicio");
        // Si no se deja, Terminar: «No se cambio nada», sin vuelta atrás. Se prueba con .anterior, que Limpiar-Restos recupera.
        var funcion = ContratoDelInstaladorTests.FuncionDelScript(script, "Revisar-Que-Se-Mueve");
        Assert.Contains("Mover-Carpeta $carpeta $anterior", funcion);
        Assert.Contains("catch { Terminar \"No se puede poner la caja nueva: $(Mensaje $_).\" }", funcion);
        Assert.Contains("Mover-Carpeta $anterior $carpeta", funcion);
    }

    [Fact]
    public void Lo_ultimo_que_dice_actualizar_al_regresar_es_por_que()
    {
        // El instalador enseña los últimos 3 renglones (instalar-pc.ps1, Lo-Que-Dijo): el porqué va en el último, y no al principio.
        Assert.Contains("($lineas | Select-Object -Last $cuantos)", ContratoDelInstaladorTests.Leer("instalacion", "instalar-pc.ps1"));
        var regresar = ContratoDelInstaladorTests.SinComentarios(
            ContratoDelInstaladorTests.FuncionDelScript(ContratoDelInstaladorTests.Leer("instalacion", "actualizar.ps1"), "Regresar"));
        foreach (var salida in new[] { "Salir 1", "Salir 2" })
        {
            var antes = regresar[..regresar.IndexOf(salida, StringComparison.Ordinal)].TrimEnd();
            Assert.EndsWith("Escribir \"La version nueva no quedo porque $porque.\"", antes);
        }
    }

    [Fact]
    public void Reemplazar_no_deja_restos_si_no_se_pudo()
    {
        var reemplazar = ContratoDelInstaladorTests.SinComentarios(
            ContratoDelInstaladorTests.FuncionDelScript(ContratoDelInstaladorTests.Leer("instalacion", "actualizar.ps1"), "Reemplazar-Carpeta"));
        Assert.Contains("catch { try { Borrar-Carpeta $nueva } catch { }; throw }", reemplazar);
        Assert.Contains("try { Move-Item -LiteralPath $anterior -Destination $destino } catch { }", reemplazar);
    }
}
