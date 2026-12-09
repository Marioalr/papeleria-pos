using PapeleriaPos.Interfaz;

namespace PapeleriaPos.Pruebas.Interfaz;

/// <summary>
/// El panel de los trámites de la ventana de Windows, de mentiras (2026-10-31): anota lo que se le pide (abrir, imprimir con qué nombre
/// de trabajo, guardar, copiar, cerrar) y la prueba hace lo que haría la página oficial: cargar, no cargar, descargar un documento.
/// Así se prueba en Linux todo lo que decide el trámite (<see cref="TramiteEnCurso"/>): atrapar, nombrar, cobrar una vez y borrar.
/// </summary>
internal sealed class PanelDeTramitesFalso : IPanelDeTramites
{
    private readonly List<string> _pedido = [];

    public IAtrapaDocumentos? Atrapa { get; private set; }

    public PoliticaDeNavegacion? Politica { get; private set; }

    public Uri? Abierta { get; private set; }

    /// <summary>Lo que se le pidió, en orden («abrir https://…», «imprimir T-0001 · CURP ×1 en …», «cerrar»).</summary>
    public IReadOnlyList<string> Pedido
    {
        get
        {
            lock (_pedido)
                return [.. _pedido];
        }
    }

    /// <summary>Los trabajos que se mandaron a imprimir: su nombre y sus copias.</summary>
    public List<(string Nombre, int Copias, string Impresora)> Impresos { get; } = [];

    public List<LugarEnPantalla> Lugares { get; } = [];

    /// <summary>Cuántas páginas dice que tiene un PDF que abre; vacío: no abre.</summary>
    public int? PaginasDelPdf { get; set; } = 1;

    /// <summary>Si hay una memoria USB conectada (sin ella, «Guardar en USB» no guarda nada).</summary>
    public bool HayMemoriaUsb { get; set; } = true;

    public List<(string Archivo, string Nombre)> EnUsb { get; } = [];

    /// <summary>Lo que se elige con «Elegir el PDF descargado» (el plan B, con Edge); vacío: se cancela el diálogo.</summary>
    public string? Descargado { get; set; }

    /// <summary>La carpeta Descargas del usuario de Windows (de ahí, y solo de ahí, se borra el PDF elegido al entregarlo); vacía: no se sabe.</summary>
    public string? CarpetaDeDescargas { get; set; }

    /// <summary>Mientras está puesta, cerrar (borrar lo del perfil) espera a que se suelte, como un WebView2 que tarda en limpiarse.</summary>
    public TaskCompletionSource? CierreLento { get; set; }

    public string? Copiado { get; private set; }

    /// <summary>Lo que estaba en el portapapeles al cerrar: se quita.</summary>
    public bool PortapapelesLimpio { get; private set; }

    public bool Cerrado { get; private set; }

    /// <summary>Lo que pasa al abrir, ya con el trámite como su atrapa y antes de regresar (una caída mientras abre).</summary>
    public Action? AlAbrir { get; set; }

    /// <summary>Que abrir falle (el WebView2 no arranca).</summary>
    public bool FallaAlAbrir { get; set; }

    /// <summary>Que imprimir falle con este mensaje.</summary>
    public string? FallaAlImprimir { get; set; }

    /// <summary>Que guardar en la memoria USB falle con este mensaje.</summary>
    public string? FallaAlGuardarEnUsb { get; set; }

    /// <summary>Mientras está puesta, imprimir espera a que se suelte (la hoja todavía va a la cola), como un documento largo.</summary>
    public TaskCompletionSource? ImpresionLenta { get; set; }

    /// <summary>
    /// Las colas de la PC: la del agente (la WF-6590 por su IP), una que guarda PDF, la compartida desde la caja principal y una láser de la
    /// misma PC. Para un trámite se ofrecen la del agente primero y la láser (<see cref="ImpresorasParaTramites"/>).
    /// </summary>
    public IReadOnlyList<ColaDeLaPc> ColasDeLaPc { get; set; } =
    [
        new("Microsoft Print to PDF", "PORTPROMPT:", "Microsoft Print To PDF"),
        new("EPSON WF-6590 Series", "IP_192.168.1.197", "EPSON WF-6590 Series"),
        new(@"\\PRINCIPAL\EPSON WF-6590 Series", null, "EPSON WF-6590 Series", DeOtraPc: true),
        new("Brother HL-L2350DW", "USB001", "Brother HL-L2350DW series"),
    ];

    public string? ColaDelAgente { get; set; } = "EPSON WF-6590 Series";

    /// <summary>Otras colas que vigila el agente, además de <see cref="ColaDelAgente"/> (varias impresoras, 2026-11-03).</summary>
    public IReadOnlyList<string> OtrasColasDelAgente { get; set; } = [];

    public IReadOnlyList<string> ColasDelAgente => [.. ColaDelAgente is { } cola ? new[] { cola } : [], .. OtrasColasDelAgente];

    private void Anotar(string que)
    {
        lock (_pedido)
            _pedido.Add(que);
    }

    /// <summary>Que abrir tarde hasta que se le diga (el WebView2 arrancando): la página ya se pidió, la apertura no ha regresado.</summary>
    public TaskCompletionSource? AperturaLenta { get; set; }

    public async Task AbrirAsync(Uri direccion, PoliticaDeNavegacion politica, IAtrapaDocumentos atrapa)
    {
        Anotar($"abrir {direccion}");
        if (FallaAlAbrir)
            throw new InvalidOperationException("El WebView2 no arrancó.");
        (Abierta, Politica, Atrapa, Cerrado) = (direccion, politica, atrapa, false);
        AlAbrir?.Invoke();
        if (AperturaLenta is { } lenta)
            await lenta.Task;
    }

    public void Colocar(LugarEnPantalla lugar)
    {
        lock (Lugares)
            Lugares.Add(lugar);
    }

    public Task IrAAsync(Uri direccion)
    {
        Anotar($"ir a {direccion}");
        return Task.CompletedTask;
    }

    /// <summary>Mientras está puesta, «Ya salió» (guardar la página como PDF) espera a que se suelte.</summary>
    public TaskCompletionSource? GuardadoLento { get; set; }

    /// <summary>Mientras está puesta, revisar el PDF (contar sus páginas) espera a que se suelte.</summary>
    public TaskCompletionSource? RevisionLenta { get; set; }

    public async Task<bool> GuardarPaginaComoPdfAsync(string destino)
    {
        if (GuardadoLento is { } lento)
        {
            await lento.Task;
            // Si el panel se cayó mientras tanto, ya no hay página que guardar.
            if (Atrapa is null)
                return false;
        }
        Anotar($"guardar la página como {Path.GetFileName(destino)}");
        await File.WriteAllBytesAsync(destino, Pdf);
        return true;
    }

    /// <summary>Ya llegó a revisar un PDF (contar sus páginas).</summary>
    public bool Revisando { get; private set; }

    public async Task<int?> PaginasAsync(string archivo)
    {
        Revisando = true;
        if (RevisionLenta is { } lenta)
            await lenta.Task;
        return PaginasDelPdf;
    }

    /// <summary>
    /// Su navegador (o el proceso de la página) se cae con el trámite abierto: el panel ya no está, sin tocar el portapapeles, y se lo
    /// dice al trámite, como el de Windows.
    /// </summary>
    public void SeCae(string motivo = "BrowserProcessExited, Unexpected, código -1")
    {
        var atrapa = Atrapa;
        (Atrapa, Politica) = (null, null);
        Anotar("se cayó");
        atrapa?.SeCerroElPanel(motivo);
    }

    public Task MostrarDocumentoAsync(string archivo)
    {
        Anotar($"enseñar {Path.GetFileName(archivo)}");
        return Task.CompletedTask;
    }

    public IReadOnlyList<ColaDeLaPc> Colas() => ColasDeLaPc;

    public async Task ImprimirAsync(string archivo, string impresora, string nombreDelTrabajo, int copias)
    {
        if (FallaAlImprimir is { } falla)
            throw new InvalidOperationException(falla);
        if (ImpresionLenta is { } lenta)
            await lenta.Task;
        Anotar($"imprimir {nombreDelTrabajo} ×{copias} en {impresora} ({Path.GetFileName(archivo)})");
        lock (Impresos)
            Impresos.Add((nombreDelTrabajo, copias, impresora));
    }

    public Task<GuardadoEnUsb> GuardarEnUsbAsync(string archivo, string nombre)
    {
        Anotar($"guardar en USB como {nombre}");
        if (FallaAlGuardarEnUsb is { } falla)
            throw new IOException(falla);
        if (!HayMemoriaUsb)
            return Task.FromResult(GuardadoEnUsb.SinMemoria);
        EnUsb.Add((archivo, nombre));
        return Task.FromResult(new GuardadoEnUsb(Path.Combine("E:", nombre), Unidad: "KINGSTON (E:)"));
    }

    public Task<string?> ElegirPdfDescargadoAsync()
    {
        Anotar("elegir el PDF descargado");
        return Task.FromResult(Descargado);
    }

    public void CopiarArchivo(string archivo)
    {
        Anotar($"copiar {Path.GetFileName(archivo)}");
        Copiado = archivo;
    }

    /// <summary>El texto en el portapapeles (la CURP copiada); vacío si no hay o se quitó.</summary>
    public string? TextoCopiado { get; set; }

    /// <summary>Que copiar al portapapeles falle (otro programa lo tiene abierto).</summary>
    public bool FallaAlCopiar { get; set; }

    /// <summary>Cuántas veces se copió texto.</summary>
    public int TextosCopiados { get; private set; }

    public void CopiarTexto(string texto)
    {
        if (FallaAlCopiar)
            throw new System.Runtime.InteropServices.ExternalException("El portapapeles está ocupado.");
        // Sin anotar el texto en lo pedido: es la CURP.
        Anotar("copiar texto");
        (TextoCopiado, TextosCopiados) = (texto, TextosCopiados + 1);
    }

    public void QuitarTexto(string texto)
    {
        Anotar("quitar texto");
        if (TextoCopiado == texto)
            TextoCopiado = null;
    }

    public void AbrirEnElNavegador(Uri direccion) => Anotar($"abrir en el navegador {direccion}");

    public async Task CerrarAsync()
    {
        Anotar("cerrar");
        PortapapelesLimpio = Copiado is not null;
        (Atrapa, Politica) = (null, null);
        if (CierreLento is { } lento)
            await lento.Task;
        Cerrado = true;
        Anotar("cerrado");
    }

    /// <summary>
    /// La página descarga su documento, como lo haría la de la CURP («CURP_» y la CURP de la persona): al panel solo le llega la
    /// extensión y el tipo; el archivo va donde dijo el trámite, con <paramref name="contenido"/> (un PDF, si no se dice otra cosa).
    /// Devuelve dónde quedó, o vacío si el trámite no lo dejó.
    /// </summary>
    public async Task<string?> DescargarAsync(byte[]? contenido = null, string extension = ".pdf", string tipo = "application/pdf")
    {
        if (Atrapa is not { } atrapa || atrapa.DondeGuardar(extension, tipo) is not { } destino)
            return null;
        await File.WriteAllBytesAsync(destino, contenido ?? Pdf);
        await atrapa.DescargadoAsync(destino);
        return destino;
    }

    /// <summary>Un PDF chico de una página (lo que importa es que empiece como uno).</summary>
    public static byte[] Pdf { get; } = "%PDF-1.4\n1 0 obj << /Type /Catalog >> endobj\ntrailer << /Root 1 0 R >>\n%%EOF\n"u8.ToArray();
}
