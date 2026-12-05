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
        // Dónde buscarlo, como se escribe en la barra del Explorador ({src} sería una ruta escondida de AppData), y que sea donde lo baja la caja.
        Assert.Contains("%TEMP%\\PapeleriaPos-Prueba (escríbelo así en la barra del Explorador)", asistente);
        Assert.Contains("Path.Combine(Path.GetTempPath(), \"PapeleriaPos-Prueba\")",
            File.ReadAllText(Path.Combine(Raiz, "src", "PapeleriaPos.Caja", "EquipoPrueba.cs")));
    }

    [Fact]
    public void Lo_que_corre_el_asistente_no_corre_en_la_carpeta_del_programa()
    {
        // Exec(programa, parámetros, carpeta, …): la carpeta es {tmp} o '' (en Inno, '' es la carpeta de Windows, no la del que lo abrió).
        // Nunca la del programa: mientras algo corre ahí, actualizar.ps1 no le puede cambiar el nombre.
        // Del texto tal cual: ContratoDelInstaladorTests.Codigo quita lo que va entre llaves, y con eso el '{tmp}'.
        var asistente = ContratoDelInstaladorTests.Leer("instalacion", "papeleria-pos.iss");
        var llamadas = Regex.Matches(asistente[asistente.IndexOf("[Code]", StringComparison.Ordinal)..], @"\bExec\((?:[^;]*?)\bSW_HIDE\b", RegexOptions.Singleline);
        Assert.True(llamadas.Count >= 5, $"Solo se encontraron {llamadas.Count} Exec en el asistente");
        ContratoDelInstaladorTests.Faltan(llamadas
            .Where(m => !Regex.IsMatch(m.Value, @",\s*(?:ExpandConstant\('\{tmp\}'\)|'')\s*,\s*SW_HIDE$"))
            .Select(m => m.Value.Split('\n')[0].Trim()));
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
        // En Windows el repositorio sale con CRLF: se compara con LF. Lo que corre en orden es el cuerpo del script (fuera de las funciones):
        // ahí la revisión va justo después de cerrar la caja y antes de llamar a Actualizar, que es la que detiene el servicio. Desde la
        // revisión del #342 (O1), lo de antes de tocar nada va en un try, y la caja es lo último de ese try.
        var script = ContratoDelInstaladorTests.SinComentarios(ContratoDelInstaladorTests.Leer("instalacion", "actualizar.ps1").Replace("\r\n", "\n"));
        var cuerpo = CuerpoDelScript(script);
        var tramo = Regex.Match(cuerpo, @"^\$script:revisado = \$false\ntry \{\n", RegexOptions.Multiline);
        Assert.True(tramo.Success, "El cuerpo del script no abre el try de lo de antes de tocar nada");
        var revisar = Regex.Match(cuerpo,
            @"^    if \(\$cajaInstalada\) \{\n        Cerrar-Caja\n        Revisar-Que-Se-Mueve \$carpetaCaja\n    \}\n    \$script:revisado = \$true\n\} catch \{",
            RegexOptions.Multiline);
        Assert.True(revisar.Success, "El cuerpo del script no cierra la caja y en seguida revisa su carpeta, al final del try");
        Assert.True(tramo.Index < revisar.Index, "La caja se revisa fuera del try de lo de antes de tocar nada");
        var actualizar = Regex.Match(cuerpo, @"^try \{\n    Actualizar\n\}", RegexOptions.Multiline);
        Assert.True(actualizar.Success, "El cuerpo del script no llama a Actualizar");
        Assert.True(revisar.Index < actualizar.Index, "Se revisa después de llamar a Actualizar");
        var antes = cuerpo[..revisar.Index];
        Assert.DoesNotContain("Detener-Servicio", antes);
        Assert.DoesNotContain("Stop-Service", antes);
        Assert.Contains("Detener-Servicio", ContratoDelInstaladorTests.FuncionDelScript(script, "Actualizar"));
        // Si no se deja, Terminar: «No se cambio nada», sin vuelta atrás. Se prueba con .anterior, que Limpiar-Restos recupera.
        var funcion = ContratoDelInstaladorTests.FuncionDelScript(script, "Revisar-Que-Se-Mueve");
        Assert.Contains("Mover-Carpeta $carpeta $anterior", funcion);
        Assert.Contains("catch { Terminar \"No se puede poner la caja nueva: $(Mensaje $_).\" }", funcion);
        Assert.Contains("Mover-Carpeta $anterior $carpeta", funcion);
    }

    /// <summary>El script sin sus funciones: lo que corre en orden. Cada «function» va de su «{» al que lo cierra.</summary>
    private static string CuerpoDelScript(string script)
    {
        var cuerpo = new System.Text.StringBuilder();
        var i = 0;
        foreach (Match f in Regex.Matches(script, "^function ", RegexOptions.Multiline))
        {
            if (f.Index < i) continue;
            cuerpo.Append(script, i, f.Index - i);
            var j = script.IndexOf('{', f.Index);
            for (var nivel = 0; ; j++)
            {
                if (script[j] == '{') nivel++;
                else if (script[j] == '}' && --nivel == 0) break;
            }
            i = j + 1;
        }
        return cuerpo.Append(script, i, script.Length - i).ToString();
    }

    [Fact]
    public void Si_no_cambio_nada_deja_su_registro_y_el_porque_al_final()
    {
        // La carpeta de la actualización (con su actualizar.log) aún no existe: lo que dijo va a actualizaciones\no-se-actualizo.log. Y el
        // instalador enseña solo los últimos 3 renglones: el registro va antes del porqué.
        var terminar = ContratoDelInstaladorTests.SinComentarios(
            ContratoDelInstaladorTests.FuncionDelScript(ContratoDelInstaladorTests.Leer("instalacion", "actualizar.ps1"), "Terminar"));
        Assert.Contains("Join-Path $actualizaciones 'no-se-actualizo.log'", terminar);
        Assert.Contains("WriteAllLines($registro, $script:pendiente, $utf8)", terminar);
        Assert.Contains("Test-Path -LiteralPath $datos", terminar);
        var registro = terminar.IndexOf("Escribir \"El registro: $registro.\"", StringComparison.Ordinal);
        Assert.True(registro >= 0, "Terminar no dice dónde quedó el registro");
        var porque = terminar.IndexOf("Escribir $porque 'Red'", StringComparison.Ordinal);
        Assert.True(registro < porque, "El registro va antes del porqué");
        // Al final, «No se cambio nada»; o, si en esta corrida ya se terminó o se regresó lo que se había cortado, que eso sí cambió.
        var final = terminar[porque..terminar.IndexOf("exit $codigo", StringComparison.Ordinal)];
        Assert.Contains("Escribir 'No se cambio nada.'", final);
        Assert.Contains("if ($script:yaSeRetomo)", final);
    }

    [Fact]
    public void Lo_ultimo_que_dice_actualizar_al_regresar_es_por_que()
    {
        // El instalador enseña los últimos 3 renglones (instalar-pc.ps1, Lo-Que-Dijo): el porqué va en el último, y no al principio.
        Assert.Contains("($lineas | Select-Object -Last $cuantos)", ContratoDelInstaladorTests.Leer("instalacion", "instalar-pc.ps1"));
        var actualizar = ContratoDelInstaladorTests.Leer("instalacion", "actualizar.ps1");
        var regresar = ContratoDelInstaladorTests.SinComentarios(ContratoDelInstaladorTests.FuncionDelScript(actualizar, "Regresar"));
        // Si tampoco pudo regresar (ni intentándolo otra vez), termina en No-Pudo-Regresar, con el mismo porqué.
        Assert.Contains("Volver-A-Lo-De-Antes $porque", regresar);
        Assert.Contains("No-Pudo-Regresar $falla $porque",
            ContratoDelInstaladorTests.SinComentarios(ContratoDelInstaladorTests.FuncionDelScript(actualizar, "Volver-A-Lo-De-Antes")));
        var noPudo = ContratoDelInstaladorTests.SinComentarios(ContratoDelInstaladorTests.FuncionDelScript(actualizar, "No-Pudo-Regresar"));
        var dondeRegresar = regresar.IndexOf("Salir 1", StringComparison.Ordinal);
        Assert.True(dondeRegresar >= 0, "Regresar no termina con Salir 1");
        Assert.EndsWith("Escribir \"La version nueva no quedo porque $porque.\"", regresar[..dondeRegresar].TrimEnd());
        // Sin poder regresar, el servicio queda deshabilitado: lo último es «NO VENDAS EN ESTA CAJA», con el porqué (revisión del #323).
        var dondeNoPudo = noPudo.IndexOf("Salir 2", StringComparison.Ordinal);
        Assert.True(dondeNoPudo >= 0, "No-Pudo-Regresar no termina con Salir 2");
        var ultima = noPudo[..dondeNoPudo].TrimEnd().Split('\n')[^1].Trim();
        Assert.StartsWith("Escribir \"NO VENDAS EN ESTA CAJA: la version nueva no quedo porque $porque", ultima);
    }

    [Fact]
    public void Si_el_servicio_no_queda_funcionando_sale_con_2_y_lo_ultimo_es_no_vendas()
    {
        // Revisión del #323, tercera vuelta: si esta corrida tocó el servicio (o retomó una cortada) y al salir no queda en marcha y
        // habilitado, la salida es 2 y lo último que se lee es «NO VENDAS EN ESTA CAJA». Salir y Terminar (con 0 o 1) pasan por esa revisión.
        var actualizar = ContratoDelInstaladorTests.Leer("instalacion", "actualizar.ps1");
        var revisar = ContratoDelInstaladorTests.SinComentarios(ContratoDelInstaladorTests.FuncionDelScript(actualizar, "Revisar-Al-Salir"));
        Assert.Contains("-not $script:tocado", revisar);
        Assert.Contains("Escribir \"NO VENDAS EN ESTA CAJA: el servicio quedo $como; $porque.\" 'Red'", revisar);
        Assert.EndsWith("2", revisar.TrimEnd().TrimEnd('}').TrimEnd());
        Assert.Contains("$codigo = Revisar-Al-Salir $codigo",
            ContratoDelInstaladorTests.SinComentarios(ContratoDelInstaladorTests.FuncionDelScript(actualizar, "Salir")));
        var terminar = ContratoDelInstaladorTests.SinComentarios(ContratoDelInstaladorTests.FuncionDelScript(actualizar, "Terminar"));
        Assert.Contains("$codigo = Revisar-Al-Salir $codigo", terminar);
        // Con 2, el porqué (que empieza con NO VENDAS) va después de «No se cambio nada».
        Assert.Contains("if ($codigo -ge 2) { Escribir $porque 'Red' }", terminar);
        // Fuera de Salir y Terminar, solo se sale con exit en Fallo-Inesperado (que ya revisa) y en el arranque.
        Assert.DoesNotContain("\n    exit 0", actualizar);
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
