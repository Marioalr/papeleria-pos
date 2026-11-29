using System.Globalization;
using System.Text;
using PapeleriaPos.Impresiones.Medicion;

namespace PapeleriaPos.Herramientas.Impresoras;

/// <summary>
/// <c>diagnosticar-driver</c> (2026-11-29; docs/propuestas/cotizar-con-el-driver.md): dónde guarda el driver de Epson cada opción de su cuadro
/// de «Preferencias de impresión», sobre todo el póster (una hoja en 4 o 9) y las páginas por hoja, que hoy no se leen. Abre el cuadro de una
/// cola una y otra vez; cada vez que se da Aceptar guarda lo que regresa (el DEVMODE, con su parte privada, y su PrintTicket) y dice qué cambió
/// contra la primera (la referencia). <b>No imprime ni cambia lo guardado de la impresora.</b>
/// </summary>
/// <param name="abrir">Abre el cuadro del driver con un DEVMODE (vacío: lo de la cola) y regresa lo elegido; vacío si se canceló.</param>
/// <param name="ticket">El PrintTicket de un DEVMODE (vacío si no se puede).</param>
public sealed class DiagnosticoDelDriver(string cola, string carpeta, TextWriter salida, Func<byte[]?, byte[]?> abrir, Func<byte[], string?> ticket,
    Func<byte[]> deLaCola)
{
    /// <summary>Una opción medida: su nombre, lo que regresó el driver y su PrintTicket.</summary>
    public sealed record Medida(string Nombre, byte[] DevMode, string? Ticket);

    public List<Medida> Medidas { get; } = [];

    /// <summary>Pide cada opción (como «antes y después»): su nombre, abre el cuadro y guarda; «salir» o un renglón vacío termina.</summary>
    public async Task EjecutarAsync(Func<string, Task<string?>> leerRenglon, CancellationToken ct = default)
    {
        Directory.CreateDirectory(carpeta);
        salida.WriteLine($"Cola: {cola}. Primero lo que tiene ahora la cola (la referencia), sin abrir el cuadro.");
        var referencia = deLaCola();
        Guardar(new Medida("como está la cola", referencia, ticket(referencia)));
        salida.WriteLine("Ahora, por cada opción: escribe su nombre (p. ej. «poster 3x3») y Enter; se abre el cuadro del driver; elígela ahí, solo esa, "
            + "y da Aceptar. Escribe «salir» para terminar.");
        while (!ct.IsCancellationRequested)
        {
            var nombre = (await leerRenglon("Opción: "))?.Trim();
            if (string.IsNullOrEmpty(nombre) || string.Equals(nombre, "salir", StringComparison.OrdinalIgnoreCase))
                break;
            // Cada opción contra la referencia: el cuadro abre como está la cola, no con la opción de antes.
            var elegido = abrir(referencia);
            if (elegido is null)
            {
                salida.WriteLine("  Se canceló: no se guardó nada.");
                continue;
            }
            var medida = new Medida(nombre, elegido, ticket(elegido));
            Guardar(medida);
            var cambios = Cambios(Medidas[0], medida);
            salida.WriteLine(cambios.Count == 0 ? "  No cambió nada contra la referencia." : $"  Cambió ({cambios.Count}):");
            foreach (var c in cambios.Take(40))
                salida.WriteLine($"    {c}");
        }
        await File.WriteAllTextAsync(Path.Combine(carpeta, "resumen.md"), Resumen(), CancellationToken.None);
        salida.WriteLine($"Quedó en {carpeta} (resumen.md y un archivo por opción). Son datos de la tienda: no van al repositorio.");
    }

    /// <summary>Lo que cambió de la referencia a una opción: lo público, los bytes privados y los renglones del PrintTicket.</summary>
    public static List<string> Cambios(Medida referencia, Medida opcion) =>
        [.. DevModeDelDriver.Diferencias(referencia.DevMode, opcion.DevMode),
            .. DevModeDelDriver.DiferenciasDelTicket(referencia.Ticket, opcion.Ticket).Select(r => $"ticket {r}")];

    private void Guardar(Medida m)
    {
        Medidas.Add(m);
        var nombre = $"{Medidas.Count:00}-{Archivo(m.Nombre)}";
        File.WriteAllBytes(Path.Combine(carpeta, $"{nombre}.devmode"), m.DevMode);
        if (m.Ticket is { } xml)
            File.WriteAllText(Path.Combine(carpeta, $"{nombre}.printticket.xml"), xml);
    }

    private static string Archivo(string nombre)
    {
        var limpio = new string([.. nombre.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : '-')]).Trim('-');
        return limpio.Length == 0 ? "opcion" : limpio.Length > 40 ? limpio[..40] : limpio;
    }

    public string Resumen()
    {
        var md = new StringBuilder();
        md.AppendLine(CultureInfo.InvariantCulture, $"# El driver de «{cola}» ({DateTime.Now:yyyy-MM-dd HH:mm})");
        md.AppendLine();
        md.AppendLine("Solo se abrió el cuadro de Preferencias de impresión: no se imprimió ni se cambió lo guardado de la impresora. Cada opción, "
            + "contra la primera (como está la cola).");
        if (Medidas.Count > 0 && DevModeDelDriver.LeerPublico(Medidas[0].DevMode) is { } p)
        {
            md.AppendLine();
            md.AppendLine(CultureInfo.InvariantCulture,
                $"- Driver: «{p.Dispositivo}»; DEVMODE de {p.TamanoPublico} bytes públicos y {p.TamanoPrivado} privados; PrintTicket: {(Medidas[0].Ticket is null ? "no lo dio" : "sí")}.");
        }
        foreach (var m in Medidas.Skip(1))
        {
            md.AppendLine();
            md.AppendLine(CultureInfo.InvariantCulture, $"## {m.Nombre}");
            md.AppendLine();
            var cambios = Cambios(Medidas[0], m);
            if (cambios.Count == 0)
                md.AppendLine("No cambió nada contra la referencia.");
            foreach (var c in cambios)
                md.AppendLine(CultureInfo.InvariantCulture, $"- `{c}`");
        }
        return md.ToString();
    }
}
