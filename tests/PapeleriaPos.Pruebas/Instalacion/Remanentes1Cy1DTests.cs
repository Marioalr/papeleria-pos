using System.Text.RegularExpressions;

namespace PapeleriaPos.Pruebas.Instalacion;

/// <summary>
/// Remanentes de compuerta 1C/1D (#323/#326/#356):
/// <list type="bullet">
/// <item><c>actualizar.ps1</c>: guarda los nombres de respaldos existentes al iniciar para no depender solo de <c>LastWriteTime</c> si el reloj
/// retrocede, detiene si la hora actual es menor que <c>$desde</c>, y conserva <c>pos.db.danada</c> cuando regresa por <c>avisoBase</c>.</item>
/// <item><c>restaurar.ps1</c>: resuelve <c>Respaldos:Carpeta</c> relativa junto a <c>$datos</c>.</item>
/// <item><c>.github/instalacion/migracion.ps1</c>: parámetro compatible con <c>ayudas.ps1</c> en <c>Registro-Del-Servicio</c> y comentario preciso en <c>Cortar-La-Actualizacion</c>.</item>
/// </list>
/// </summary>
public sealed class Remanentes1Cy1DTests
{
    [Fact]
    public void Actualizar_guarda_nombres_de_respaldos_detiene_si_retrocede_el_reloj_y_conserva_danada_en_avisoBase()
    {
        var actualizar = ContratoDelInstaladorTests.SinComentarios(ContratoDelInstaladorTests.Leer("instalacion", "actualizar.ps1"));

        Assert.Contains("Respaldos-Existentes", actualizar);
        Assert.Contains("respaldos=$($script:respaldosDeAntes -join '|')", actualizar);
        Assert.Contains("$script:respaldosDeAntes -notcontains $_.Name", actualizar);
        Assert.Contains("if ((Get-Date) -lt $desde)", actualizar);
        Assert.Contains("if ($lectura.Escrita -and (Get-Date) -lt $lectura.Escrita)", actualizar);

        Assert.Contains("$script:conservarDanada = $true", actualizar);
        Assert.Contains("conservardanada=$(if ($script:conservarDanada) { 'si' } else { 'no' })", actualizar);
        Assert.Contains("$danadaApartada = Join-Path $script:apartada 'pos.db.danada'", actualizar);
        Assert.DoesNotContain("respaldo de antes del apagon", actualizar);
        Assert.Contains("primero se restaura un respaldo sano", actualizar);
    }

    [Fact]
    public void Restaurar_resuelve_carpeta_relativa_junto_a_datos()
    {
        var restaurar = ContratoDelInstaladorTests.SinComentarios(ContratoDelInstaladorTests.Leer("instalacion", "restaurar.ps1"));
        var fn = ContratoDelInstaladorTests.FuncionDelScript(restaurar, "Carpeta-De-Respaldos");
        Assert.Contains("IsPathRooted($otra)", fn);
        Assert.Contains("Join-Path $datos $otra", fn);
    }

    [Fact]
    public void Migracion_ps1_no_tapa_RegistroDelServicio_de_ayudas_ni_deja_comentario_viejo()
    {
        var raw = ContratoDelInstaladorTests.Leer(".github", "instalacion", "migracion.ps1");
        Assert.DoesNotContain("con su recuperación de entonces", raw);
        Assert.Contains("function Todo-El-Registro-Del-Servicio", raw);
        Assert.Matches(new Regex(@"function Registro-Del-Servicio\(\[string\]\$carpeta,\s*\[datetime\]\$desde,\s*\[string\]\$Nombre\s*=\s*'servicio'\)"), raw);
    }
}
