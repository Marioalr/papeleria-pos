using System.ComponentModel;
using System.Diagnostics;

namespace PapeleriaPos.Pruebas.Interfaz;

/// <summary>Se salta si en esta PC no está node (en el CI sí está: lo traen las de GitHub).</summary>
public sealed class FactConNodeAttribute : FactAttribute
{
    public FactConNodeAttribute()
    {
        if (!Node.Esta)
            Skip = "Sin node: caja.js se prueba con node.";
    }
}

/// <summary>Correr node con un archivo y sus argumentos.</summary>
internal static class Node
{
    private static readonly Lazy<bool> _esta = new(() =>
    {
        try
        {
            return Correr("--version").Codigo == 0;
        }
        catch (Win32Exception)
        {
            return false;
        }
    });

    public static bool Esta => _esta.Value;

    public static (int Codigo, string Salida) Correr(params string[] argumentos)
    {
        var info = new ProcessStartInfo("node") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var argumento in argumentos)
            info.ArgumentList.Add(argumento);
        using var proceso = Process.Start(info)!;
        var salida = proceso.StandardOutput.ReadToEndAsync();
        var errores = proceso.StandardError.ReadToEndAsync();
        if (!proceso.WaitForExit(TimeSpan.FromSeconds(120)))
        {
            proceso.Kill(entireProcessTree: true);
            throw new TimeoutException("node no terminó.");
        }
        return (proceso.ExitCode, salida.Result + errores.Result);
    }
}

/// <summary>
/// caja.js en node, con un DOM mínimo (CajaJs/prueba-caja.mjs; revisión del PR #133): lo que manda a la pantalla con cada tecla.
/// F4 en el monto del abono es Inventario (la nota es del cobro de la venta, sin ventana); con «Varios», F11 manda lo escrito
/// (la pantalla lo regresa al cuadro si el panel no se deja); el Enter del lector es el código, y lo tecleado a mano no. En los
/// campos de números de una página (data-rafaga, «Agregar inventario»; revisión del PR #138), la ráfaga del lector no se queda
/// como número: el campo vuelve a lo que tenía y el código va a la página. Lo que la venta no tomó regresa al cuadro de captura
/// solo si está vacío, seleccionado y sin quitarle el cursor a «Pagó con» (revisión de la coma). El lector por puerto COM
/// (escaneoExterno, piloto alfa) entrega cada código donde está el cursor como una ráfaga del lector reconocida: en el cuadro de
/// captura a la venta (con «3*» delante son tres), en «Pagó con» al ticket (nunca dinero, aunque sea corto), a «Varios» y al mostrador
/// como código, en un campo para códigos con su Enter, y en cualquier otro campo no escribe nada y lo dice; con una ventana encima,
/// tampoco al cobro ni a los números de atrás. Las teclas llevan la hora de la PC en que se oprimieron (también el Enter de «Pagó
/// con», que cobra): el cobro, F6 y «5*» esperan solo lo que el puerto empezó a leer antes (segunda revisión del PR #142). El Enter
/// del cuadro de captura dice si es del lector (2026-10-31): «/curp» tecleado a mano es un comando, un escaneo nunca (y con «/» escrito
/// antes va solo el código); y caja.js le dice a la venta dónde está el lugar del ticket, donde va la página oficial de un trámite.
/// Donde no van códigos (data-sin-codigos, la ficha del producto, 2026-11-26), la ráfaga del lector no se queda en el campo: va a su
/// campo de códigos, sin repetirlo y sin quitarle el cursor al campo; sin uno a la mano, solo no se escribe y se dice.
/// Con «Pon tu PIN para seguir» a la vista (pinAbierto; auditoría 2, 2G, revisión C2 del #365) ninguna tecla llega a la venta; la
/// ráfaga del lector en el PIN deja el campo como estaba y no lo manda, ni oprime «Salir» o «Seguir»; lo tecleado a mano sí; y el
/// lector por puerto no escribe en ningún lado ni mueve el cursor, sea cual sea la venta, página o ventana de abajo; y si lo de abajo pide
/// el cursor (el cobro que no se hizo), se queda en el recuadro y al quitarse va ahí.
/// </summary>
public sealed class CajaJsTests
{
    [FactConNode]
    public void Las_teclas_de_caja_js_llegan_a_la_pantalla_como_se_espera()
    {
        var raiz = RaizDelRepositorio();
        // Como módulo (.mjs): node no tiene que adivinar qué es caja.js.
        var copia = Path.Combine(Path.GetTempPath(), $"caja-{Guid.NewGuid():N}.mjs");
        File.Copy(Path.Combine(raiz, "src", "PapeleriaPos.Interfaz", "wwwroot", "caja.js"), copia);
        try
        {
            var (codigo, salida) = Node.Correr(Path.Combine(raiz, "tests", "PapeleriaPos.Pruebas", "Interfaz", "CajaJs", "prueba-caja.mjs"), copia);

            Assert.True(codigo == 0, salida);
            Assert.Contains("todo ok", salida);
        }
        finally
        {
            File.Delete(copia);
        }
    }

    /// <summary>
    /// corte.js en node (CajaJs/prueba-corte.mjs; 2026-11-09): «Efectivo contado» y el fondo al abrir el turno, donde no está caja.js. Un
    /// código del lector de teclado no se queda como dinero ni su Enter cierra o abre el turno; lo de una persona sí.
    /// </summary>
    [FactConNode]
    public void Corte_js_no_toma_como_dinero_la_rafaga_del_lector()
    {
        var raiz = RaizDelRepositorio();
        var copia = Path.Combine(Path.GetTempPath(), $"corte-{Guid.NewGuid():N}.mjs");
        File.Copy(Path.Combine(raiz, "src", "PapeleriaPos.Interfaz", "wwwroot", "corte.js"), copia);
        try
        {
            var (codigo, salida) = Node.Correr(Path.Combine(raiz, "tests", "PapeleriaPos.Pruebas", "Interfaz", "CajaJs", "prueba-corte.mjs"), copia);

            Assert.True(codigo == 0, salida);
            Assert.Contains("todo ok", salida);
        }
        finally
        {
            File.Delete(copia);
        }
    }

    /// <summary>
    /// El menú de F5 (.vn-elegir-espera) se dibuja dentro de .vn-espera con position: absolute y top: 100%: su ancla tiene que ser
    /// .vn-espera (position: relative). Sin eso (el dueño, 2026-11-26, en Windows) su ancla era toda la columna del ticket (.vn-izq): el
    /// menú salía debajo de la pantalla y, al llevarle el cursor, la página entera se recorría hacia arriba para enseñarlo.
    /// </summary>
    [Fact]
    public void El_menu_de_F5_se_ancla_a_los_tickets_en_espera()
    {
        var raiz = RaizDelRepositorio();
        var css = File.ReadAllText(Path.Combine(raiz, "src", "PapeleriaPos.Interfaz", "wwwroot", "caja.css"));
        var espera = System.Text.RegularExpressions.Regex.Match(css, @"^\.vn-espera \{([^}]*)\}", System.Text.RegularExpressions.RegexOptions.Multiline);
        Assert.True(espera.Success, "caja.css ya no tiene la regla de .vn-espera");
        Assert.Contains("position: relative", espera.Groups[1].Value);
        var menu = System.Text.RegularExpressions.Regex.Match(css, @"^\.vn-menu-espera \{([^}]*)\}", System.Text.RegularExpressions.RegexOptions.Multiline);
        Assert.Contains("position: absolute", menu.Groups[1].Value);

        // Y en la pantalla, el menú va dentro de .vn-espera (no suelto en la columna): se dibuja justo después de «Poner en espera».
        var venta = File.ReadAllText(Path.Combine(raiz, "src", "PapeleriaPos.Interfaz", "Componentes", "PantallaVenta.razor"));
        var abre = venta.IndexOf("<span class=\"vn-espera\">", StringComparison.Ordinal);
        var dibuja = venta.IndexOf("@ElegirEspera(esperan,", StringComparison.Ordinal);
        var cierra = venta.IndexOf("<div class=\"vn-ticket\">", StringComparison.Ordinal);
        Assert.True(abre >= 0 && abre < dibuja && dibuja < cierra, "el menú de F5 ya no se dibuja dentro de .vn-espera");
    }

    private static string RaizDelRepositorio()
    {
        for (var carpeta = new DirectoryInfo(AppContext.BaseDirectory); carpeta is not null; carpeta = carpeta.Parent)
            if (File.Exists(Path.Combine(carpeta.FullName, "src", "PapeleriaPos.Interfaz", "wwwroot", "caja.js")))
                return carpeta.FullName;
        throw new DirectoryNotFoundException("No encontré la raíz del repositorio.");
    }
}
