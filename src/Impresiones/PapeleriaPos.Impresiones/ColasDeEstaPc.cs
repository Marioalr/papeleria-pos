using System.Text;

namespace PapeleriaPos.Impresiones;

/// <summary>
/// Lo que le falta a una cola para medir la tinta (docs/pruebas-en-tienda.md, «Control Print en la caja 2»): conservar los documentos
/// impresos, guardar los trabajos en EMF (no solo en RAW) y ser de esta PC (no la compartida desde otra). Sin eso, el costo se estima por
/// páginas. Lo dice el agente en el registro al empezar a vigilarla y, con los mismos textos, «Colas de esta PC» en la Configuración.
/// </summary>
public static class AvisosDeUnaCola
{
    public static string NoConserva(string cola) => $"La cola «{cola}» no conserva los documentos impresos: el costo se estimará por páginas.";

    public static string SoloRaw(string cola) =>
        $"La cola «{cola}» tiene apagadas las «Características de impresión avanzadas» (Propiedades de la impresora → Opciones " +
        "avanzadas): Windows guarda los trabajos en RAW y la tinta no se puede medir; el costo se estimará por páginas.";

    public static string Compartida(string cola) =>
        $"«{cola}» es una impresora compartida desde otra PC: el agente necesita una cola de esta PC con su puerto TCP/IP a la " +
        "impresora; con la compartida, la tinta no se puede medir.";

    public static bool EsCompartida(string cola) => cola.StartsWith(@"\\", StringComparison.Ordinal);

    public static IReadOnlyList<string> De(string cola, bool conserva, bool soloRaw)
    {
        var avisos = new List<string>();
        if (!conserva)
            avisos.Add(NoConserva(cola));
        if (soloRaw)
            avisos.Add(SoloRaw(cola));
        if (EsCompartida(cola))
            avisos.Add(Compartida(cola));
        return avisos;
    }
}

/// <summary>
/// Las colas que vigila esta caja ahora (2026-12-09, «Colas de esta PC»): las leen el cuadro del driver al cotizar, el panel de los
/// trámites y los agentes. Antes cada uno guardaba su copia al abrir la caja; ahora piden esta cada vez, y con <see cref="Cambio"/> los
/// agentes se ajustan al guardar, sin cerrar la caja.
/// </summary>
public sealed class ColasDeEstaCaja
{
    private readonly object _candado = new();
    private IReadOnlyList<ColaVigilada> _colas;

    public ColasDeEstaCaja(IReadOnlyList<ColaVigilada> colas) => _colas = colas;

    /// <summary>De caja.json, como al abrir (<see cref="ColasDeLaCaja.Leer"/>): la primera es la de los trámites.</summary>
    public static ColasDeEstaCaja De(string? colaImpresion, System.Text.Json.JsonElement? colasImpresion) =>
        new(ColasDeLaCaja.Leer(colaImpresion, colasImpresion).Colas);

    /// <summary>Las vigiladas, la de los trámites primero.</summary>
    public IReadOnlyList<ColaVigilada> Colas
    {
        get
        {
            lock (_candado)
                return _colas;
        }
    }

    /// <summary>La de los trámites: la primera (como hasta hoy, también con <c>ColaImpresion</c> vacía y colas en la lista).</summary>
    public string? DeTramites => Colas.FirstOrDefault()?.Cola;

    /// <summary>Cambió la lista (se guardó en la Configuración).</summary>
    public event Action? Cambio;

    public void Poner(IReadOnlyList<ColaVigilada> colas)
    {
        lock (_candado)
            _colas = colas;
        Cambio?.Invoke();
    }
}

/// <summary>
/// «Conservar documentos impresos» como administrador (2026-12-09, condiciones B2 y C1 de la revisora): la caja se vuelve a lanzar a sí
/// misma, elevada, con <c>--conservar &lt;cola en Base64&gt; si|no</c>. El nombre de la cola viaja en Base64 de UTF-8, que no trae
/// comillas, «;», «$», espacios ni acentos, y nunca pasa por un intérprete. El lado elevado solo acepta una cola de esta PC (no una
/// compartida), solo cambia ese atributo y solo contesta con su código de salida: no lee caja.json, no abre ventana ni escribe archivos.
/// </summary>
public static class ModoConservar
{
    public const string Argumento = "--conservar";

    /// <summary>Quedó como se pidió.</summary>
    public const int Quedo = 0;

    /// <summary>Los argumentos no se entienden.</summary>
    public const int MalPedido = 1;

    /// <summary>No es una cola de esta PC (o es compartida desde otra).</summary>
    public const int NoEsDeEstaPc = 2;

    /// <summary>Windows no lo dejó cambiar.</summary>
    public const int WindowsNoLoDejo = 3;

    /// <summary>
    /// Algo que no se esperaba (revisión del #400): con el spooler detenido, leer las colas falla con un tipo que no es de los de arriba. El
    /// lado elevado siempre termina con un código, nunca con una excepción sin atrapar (todavía no hay manejadores en ese momento).
    /// </summary>
    public const int Inesperado = 4;

    public static IReadOnlyList<string> Argumentos(string cola, bool conservar) =>
        [Argumento, Convert.ToBase64String(Encoding.UTF8.GetBytes(cola)), conservar ? "si" : "no"];

    /// <summary>Si la caja se abrió en este modo: la cola y qué se pide; vacío si no (la caja abre como siempre).</summary>
    public static bool EsEsteModo(IReadOnlyList<string> args) => args.Count > 0 && args[0] == Argumento;

    public static (string Cola, bool Conservar)? Leer(IReadOnlyList<string> args)
    {
        if (args.Count != 3 || args[0] != Argumento || args[2] is not ("si" or "no"))
            return null;
        try
        {
            var cola = new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(Convert.FromBase64String(args[1]));
            return cola.Length is > 0 and <= 260 ? (cola, args[2] == "si") : null;
        }
        catch (Exception ex) when (ex is FormatException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>
    /// Lo que hace el lado elevado, con lo de Windows por fuera (<paramref name="colasDeEstaPc"/>: las colas locales; <paramref name="cambiar"/>:
    /// solo ese atributo). Regresa el código de salida.
    /// </summary>
    public static int Hacer(IReadOnlyList<string> args, Func<IReadOnlyList<string>> colasDeEstaPc, Action<string, bool> cambiar)
    {
        try
        {
            if (Leer(args) is not var (cola, conservar))
                return MalPedido;
            if (AvisosDeUnaCola.EsCompartida(cola) || !colasDeEstaPc().Contains(cola, StringComparer.Ordinal))
                return NoEsDeEstaPc;
            cambiar(cola, conservar);
            return Quedo;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or UnauthorizedAccessException or InvalidOperationException)
        {
            return WindowsNoLoDejo;
        }
        catch (Exception)
        {
            // Lo que sea (también leer las colas): un código, y la caja que lo pidió vuelve a leer la cola y dice lo que quedó.
            return Inesperado;
        }
    }
}

/// <summary>Cómo es el puerto de una cola, para saber si dos colas van a la misma impresora.</summary>
public enum PuertoDeLaCola
{
    /// <summary>TCP/IP estándar: su dirección se lee (HostName o IPAddress).</summary>
    TcpIp,

    /// <summary>WSD: su dirección no se lee.</summary>
    Wsd,

    /// <summary>Compartida desde otra PC.</summary>
    Compartida,

    /// <summary>USB, archivo, PDF…</summary>
    Local,

    /// <summary>Otro monitor (EpsonNet Print…): su dirección no se lee.</summary>
    Otro,
}

/// <summary>Una cola de Windows de esta PC, como la ve «Colas de esta PC». Sin nombres de documentos: solo cuentas (C4).</summary>
/// <param name="Impresos">Los trabajos ya impresos que la cola guarda (conservados).</param>
/// <param name="ImpresosRecientes">De esos, los de las últimas 24 horas (<see cref="TrabajoDeLaCola.Vigencia"/>): los que llegarían a F2.</param>
public sealed record ColaDeWindows(
    string Nombre, string Driver, string Puerto, PuertoDeLaCola TipoDePuerto, string? Direccion, bool Conserva, bool SoloRaw,
    int Impresos, int ImpresosRecientes)
{
    public bool DeEstaPc => !AvisosDeUnaCola.EsCompartida(Nombre) && TipoDePuerto != PuertoDeLaCola.Compartida;

    /// <summary>Lo que le falta para medir la tinta, con los textos del agente.</summary>
    public IReadOnlyList<string> Avisos => AvisosDeUnaCola.De(Nombre, Conserva, SoloRaw);

    public string DireccionTexto => TipoDePuerto switch
    {
        PuertoDeLaCola.TcpIp => Direccion is { } d ? $"TCP/IP, a {d}" : "TCP/IP, sin dirección",
        PuertoDeLaCola.Wsd => "puerto WSD: no se sabe a qué impresora va",
        PuertoDeLaCola.Compartida => "compartida desde otra PC",
        PuertoDeLaCola.Local => "local (USB o archivo)",
        _ => "otro puerto: no se sabe a qué impresora va",
    };
}

/// <summary>Lo que dicen las filas de «Colas de esta PC» (2026-12-09): portable, para probarlo sin Windows.</summary>
public static class TextosDeColas
{
    /// <summary>
    /// B1: una cola que conserva y nadie vigila. Con Control Print (C3), otro programa puede estar quitándolos: no se afirma que nada lo haga.
    /// </summary>
    public static string? SeJuntan(ColaDeWindows cola, bool vigilada, bool conControlPrint) =>
        vigilada || !cola.Conserva || cola.Impresos == 0 ? null
        : conControlPrint ? $"Conserva {Documentos(cola.Impresos)} impresos de clientes y el POS no la vigila (si Control Print la mide, él los quita)."
        : $"Conserva {Documentos(cola.Impresos)} impresos de clientes y nada los quita.";

    /// <summary>B1: antes de vigilar una cola que ya guarda impresos, qué les pasa (la regla del agente: un día).</summary>
    public static string? AlVigilar(ColaDeWindows cola) =>
        cola.Impresos == 0 ? null
        : $"Esta cola tiene {Documentos(cola.Impresos)} impresos. Los de las últimas 24 horas ({cola.ImpresosRecientes}) llegan a F2 para "
          + $"cobrarse; los demás ({cola.Impresos - cola.ImpresosRecientes}) se quitan sin subir.";

    /// <summary>
    /// Las que van a la misma impresora: la misma dirección en su puerto TCP/IP. Sin dirección (WSD, EpsonNet Print) no se adivina.
    /// </summary>
    public static IReadOnlyList<string> MismaImpresora(ColaDeWindows cola, IReadOnlyList<ColaDeWindows> todas) =>
        cola.TipoDePuerto == PuertoDeLaCola.TcpIp && cola.Direccion is { } d
            ? [.. todas.Where(o => o.Nombre != cola.Nombre && o.TipoDePuerto == PuertoDeLaCola.TcpIp
                && string.Equals(o.Direccion, d, StringComparison.OrdinalIgnoreCase)).Select(o => o.Nombre)]
            : [];

    /// <summary>La cola duplicada que no se vigila, dicho como es.</summary>
    public static string? Duplicada(ColaDeWindows cola, IReadOnlyList<ColaDeWindows> todas, Func<string, bool> vigilada)
    {
        if (vigilada(cola.Nombre))
            return null;
        var otra = MismaImpresora(cola, todas).FirstOrDefault(vigilada);
        return otra is null ? null
            : $"Va a la misma impresora que «{otra}»: lo que se imprima por esta cola no se mide y no sale en F2. Quítala de Windows o vigílala también.";
    }

    /// <summary>
    /// «Borrar» no se ofrece en una cola que esta caja vigila (revisión del #400): ahí, los impresos que se conservan son los que el agente
    /// todavía no mide, y borrados no llegarían a F2. Si se juntan (sin «QuitarImpresos»), primero «No se vigila» y guardar.
    /// </summary>
    public static bool SeVigila(ColasDeEstaCaja vigiladas, string cola) =>
        vigiladas.Colas.Any(c => string.Equals(c.Cola, cola, StringComparison.OrdinalIgnoreCase));

    public static string NoSeBorraVigilada(string cola) =>
        $"No se borran los impresos de «{cola}»: esta caja la vigila, y los que conserva son los que todavía no mide. Para borrarlos, primero "
        + "«No se vigila» y guarda.";

    private static string Documentos(int n) => n == 1 ? "1 documento" : $"{n} documentos";
}
