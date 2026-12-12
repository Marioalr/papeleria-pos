using PapeleriaPos.Impresiones;

namespace PapeleriaPos.Interfaz;

public enum EstadoTramite
{
    /// <summary>Abriendo la página oficial.</summary>
    Abriendo,

    /// <summary>La página oficial, esperando el documento: el cajero escribe y da clic.</summary>
    EnLaPagina,

    /// <summary>La página no cargó por falta de internet: no hay nada que cobrar.</summary>
    SinInternet,

    /// <summary>La página no contestó (el sitio caído) o el panel no abrió: no hay nada que cobrar.</summary>
    NoContesta,

    /// <summary>Llega el documento (la descarga, o «Ya salió») y se revisa que abra.</summary>
    Atrapando,

    /// <summary>El documento, listo para imprimir o compartir.</summary>
    Listo,

    /// <summary>Lo que dio la página no es un PDF que abra: no se cobra.</summary>
    NoAbre,

    /// <summary>Se abrió en Edge, por si algo fallaba en el panel: se cobra con «Cobrar».</summary>
    EnElNavegador,

    /// <summary>La caja del navegador (sin panel): la página se abre en otra pestaña y se cobra con «Cobrar».</summary>
    EnOtraPestana,

    Terminado,
}

/// <summary>
/// Un trámite en la caja, de que se abre a que se termina (docs/tramites.md, «La CURP, paso a paso»; 2026-10-31). Lo de Windows lo
/// hace el panel (<see cref="IPanelDeTramites"/>); aquí se decide todo lo demás, y así se prueba en Linux:
/// <list type="bullet">
/// <item><b>El folio</b> («T-0042») va en el nombre del archivo y en el del trabajo de impresión, nunca el nombre ni la CURP del cliente.</item>
/// <item><b>Atrapar:</b> lo que la página descarga se guarda en la carpeta del trámite con el nombre neutro («T-0042.pdf»), solo si es un
/// PDF, y se revisa que abra antes de ofrecer «Imprimir».</item>
/// <item><b>Imprimir:</b> la primera copia es «T-0042 · CURP» (incluida: el módulo de impresión no la cobra otra vez); las demás, aparte,
/// «T-0042 · CURP · copias extra» (decisión 4 del estudio). Cada una se anota (<see cref="TrabajosDeTramites"/>) para que el agente de
/// esta caja la reconozca. En la impresora del agente las de más salen en F2 al precio de la impresión; en otra, se cobran a mano
/// (<see cref="ImpresorasParaTramites"/>).</item>
/// <item><b>Cobrar una vez:</b> al entregar el documento (imprimirlo o compartirlo) por primera vez, su producto entra al ticket; sin
/// documento (la página no cargó, el PDF no abrió), nada. Si no entra, no cuenta como entregado: se reintenta sin volver a imprimir.</item>
/// <item><b>Edge (el plan B):</b> si la página falla en el panel, se abre en Edge InPrivate; el PDF que se descarga ahí se elige en la caja,
/// que lo copia con su nombre neutro y sigue igual que con el panel. El original se borra de Descargas solo al entregarlo, y solo si está
/// ahí (segunda revisión): uno elegido por error no se pierde.</item>
/// <item><b>Terminar:</b> se cierra el panel (se borra lo de su perfil), se borra la carpeta y se anota una línea sin datos personales:
/// «Trámite T-0042 · CURP · impreso · 1 min 12 s».</item>
/// </list>
/// Nada de lo que escribe el cajero en la página oficial pasa por aquí: ni la CURP, ni el nombre, ni el nombre original del archivo.
/// </summary>
public sealed class TramiteEnCurso : IAtrapaDocumentos
{
    /// <summary>Lo más que se imprime de una vez.</summary>
    public const int CopiasMaximas = 20;

    /// <summary>Entre la primera Esc en la página oficial y la que termina el trámite.</summary>
    public static readonly TimeSpan EscOtraVez = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Lo más que se espera a que el trámite de antes termine de cerrarse (limpiar su perfil) para abrir otro (segunda revisión): después se
    /// suelta y se anota. Se puede cambiar en las pruebas.
    /// </summary>
    public static TimeSpan EsperaDelCierre { get; internal set; } = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Cuánto esperar antes de cada reintento de borrar lo que no se pudo al terminar (lo tenía abierto otro programa): a los 5 y a los 30 s.
    /// </summary>
    internal IReadOnlyList<TimeSpan> EsperasDelBorrado { get; set; } = [TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(25)];

    /// <summary>Los reintentos de borrar lo de este trámite: nadie los espera (las pruebas sí).</summary>
    internal Task ReintentoDelBorrado { get; private set; } = Task.CompletedTask;

    private const string CierraEdge = "Cierra la ventana de Edge: sigue con los datos del cliente.";

    /// <summary>Las páginas que se imprimen de un documento: uno más largo lo dice (la CURP es una).</summary>
    public const int PaginasMaximas = 50;

    private readonly IPanelDeTramites? _panel;
    private readonly ArchivosDeTramites _archivos;
    private readonly Func<Task<string?>> _cobrar;
    private readonly Func<Task<bool>>? _soloCobrar;
    private readonly RegistroDiario? _registro;
    private readonly TimeProvider _reloj;
    private readonly DateTimeOffset _inicio;
    private readonly PoliticaDeNavegacion _politica;
    private readonly TrabajosDeTramites? _trabajos;
    private bool _abierto;

    /// <summary>
    /// Cuántas veces se cerró solo su panel (<see cref="IAtrapaDocumentos.SeCerroElPanel"/>): lo que esperaba al panel ve si se cayó mientras
    /// tanto. «Reintentar» abre otro (<see cref="_abierto"/> en falso), nunca vuelve al muerto.
    /// </summary>
    private int _caidas;

    /// <summary>
    /// Cuántas veces pidió este trámite el panel (<see cref="AbrirAsync"/>, también desde «Reintentar»): lo que regresa tarde de una
    /// apertura vieja no cambia lo que dijo la más nueva (F1, 2026-12-09).
    /// </summary>
    private int _aperturas;

    /// <summary>El documento ya llegó y se está revisando: eso no usa el navegador, así que una caída no lo detiene.</summary>
    private bool _revisando;
    private FallaDeLaPagina? _falla;
    private bool _noAbrio;
    private int _copias;
    private bool _enUsb;
    private bool _paraWhatsApp;

    /// <summary>Lo que pasa con el PDF elegido en Edge (el plan B): se borra de Descargas solo al entregarlo, y solo si está ahí.</summary>
    private enum PdfDeEdge
    {
        NoHay,
        PorBorrar,
        Borrado,
        NoSeBorro,
        FueraDeDescargas,
    }

    private PdfDeEdge _deEdge;
    private string? _elegido;

    /// <summary>
    /// La CURP que se escaneó o tecleó en la caja para este trámite (2026-12-08): solo en memoria, para volver a copiarla (Ctrl+K) y para
    /// quitarla del portapapeles al terminar. Nunca se enseña, se anota ni se guarda.
    /// </summary>
    private string? _curp;

    /// <summary>La última Esc en la página oficial: la segunda seguida termina el trámite.</summary>
    private DateTimeOffset? _escEnLaPagina;

    /// <param name="folio">«T-0042» (<see cref="FolioDe"/>).</param>
    /// <param name="panel">El de la ventana de Windows; sin él (la caja del navegador), la página se abre en otra pestaña.</param>
    /// <param name="cobrar">Agrega el producto del trámite al ticket; devuelve por qué no, o vacío si entró.</param>
    /// <param name="soloCobrar">«Solo cobrar» (el rápido de siempre, cuando el cliente trae su archivo); sin él, no se ofrece.</param>
    /// <param name="trabajos">Donde se anota lo que se manda a imprimir, para el agente de impresión de esta caja (la ventana de Windows).</param>
    public TramiteEnCurso(Tramite tramite, string folio, IPanelDeTramites? panel, ArchivosDeTramites archivos, Func<Task<string?>> cobrar,
        Func<Task<bool>>? soloCobrar = null, RegistroDiario? registro = null, TimeProvider? reloj = null, TrabajosDeTramites? trabajos = null)
    {
        Tramite = tramite;
        Folio = folio;
        _panel = panel;
        _archivos = archivos;
        _cobrar = cobrar;
        _soloCobrar = soloCobrar;
        _registro = registro;
        _reloj = reloj ?? TimeProvider.System;
        _inicio = _reloj.GetUtcNow();
        _politica = tramite.Politica();
        _trabajos = trabajos;
    }

    /// <summary>«T-0042»: el folio de un trámite por su número.</summary>
    public static string FolioDe(int numero) => $"T-{Math.Max(0, numero):0000}";

    public Tramite Tramite { get; }

    public string Folio { get; }

    public EstadoTramite Estado { get; private set; } = EstadoTramite.Abriendo;

    /// <summary>La página va en el panel de la caja (la ventana de Windows), no en otra pestaña.</summary>
    public bool ConPanel => _panel is not null;

    public bool Terminado => Estado == EstadoTramite.Terminado;

    /// <summary>Su producto ya entró al ticket (una vez por trámite).</summary>
    public bool Cobrado { get; private set; }

    /// <summary>Cuántas copias se imprimieron: la primera va incluida, las demás se cobran en F2.</summary>
    public int Copias => _copias;

    public bool Impreso => _copias > 0;

    public bool Compartido => _enUsb || _paraWhatsApp;

    /// <summary>Se cobró sin que el documento pasara por la caja (en otra pestaña o en Edge).</summary>
    public bool CobradoSinDocumento { get; private set; }

    /// <summary>«Solo cobrar»: el cliente traía su archivo.</summary>
    public bool SoloCobrado { get; private set; }

    /// <summary>Se abrió en Edge (el plan B): su PDF se elige con «Elegir el PDF descargado».</summary>
    public bool EnEdge { get; private set; }

    /// <summary>
    /// Ya se entregó y se cobró (o «Solo cobrar»): con otra tecla (F12) se termina sin perder nada. Impreso o compartido sin que su producto
    /// entrara al ticket no cuenta (revisión de servicios/curp): F12 lo terminaría sin cobrarlo.
    /// </summary>
    public bool Entregado => Cobrado || SoloCobrado;

    /// <summary>Se entregó, pero su producto no entró al ticket: «Agregar la CURP al ticket» lo vuelve a intentar sin imprimir otra vez.</summary>
    public bool SinCobrar => (Impreso || Compartido) && !Cobrado && !Terminado;

    /// <summary>Se ofrece «Solo cobrar»: hay rápido y todavía no se cobró nada.</summary>
    public bool PuedeSoloCobrar => _soloCobrar is not null && !Cobrado && !SoloCobrado && !Terminado;

    /// <summary>
    /// Todavía en la página (abriendo, en ella, o con «Reintentar» a la mano: sin internet, no contestó, no abrió, tras una caída del
    /// panel; o en Edge u otra pestaña): una CURP que se escanea ahora es para buscarla aquí (revisión de #387, C1). Con el documento ya
    /// aquí, no.
    /// </summary>
    public bool TomaLaCurp => !Terminado && Estado is EstadoTramite.Abriendo or EstadoTramite.EnLaPagina or EstadoTramite.SinInternet
        or EstadoTramite.NoContesta or EstadoTramite.NoAbre or EstadoTramite.EnElNavegador or EstadoTramite.EnOtraPestana;

    /// <summary>La CURP escaneada o tecleada en la caja está en el portapapeles: la barra lo dice, con Ctrl+K para copiarla otra vez.</summary>
    public bool CurpCopiada { get; private set; }

    /// <summary>
    /// La CURP que se escaneó o tecleó en la caja (2026-12-08; docs/tramites.md, «La CURP, escaneada o tecleada en la caja»): se revisa
    /// y se copia; el cajero la pega con Ctrl+V en la página oficial y da Enter. El POS nunca llena la página. Si algo no cuadra, lo
    /// dice, y se puede pegar igual: RENAPO es la autoridad. Sin panel (la caja del navegador) no se copia: se dice si cuadra.
    /// </summary>
    public void UsarCurp(string curp)
    {
        if (Terminado)
            return;
        _curp = curp;
        var noCuadra = Curp.Revisar(curp);
        // Lo que se dijo de la CURP de antes ya no aplica a esta.
        if (_avisoDeLaCurp is { } deAntes && Aviso == deAntes)
            Limpiar();
        _avisoDeLaCurp = null;
        if (_panel is null)
        {
            Avisar(noCuadra ?? "La CURP cuadra: escríbela en la página oficial (esta caja no la copia).", error: noCuadra is not null);
            Cambiar();
            return;
        }
        try
        {
            _panel.CopiarTexto(curp);
            CurpCopiada = true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Sin el mensaje: el portapapeles no dice nada útil, y así nunca trae la CURP.
            _registro?.AnotarSinRepetir("Trámites: no se copió la CURP", ex.GetType().Name);
            CurpCopiada = false;
            _avisoDeLaCurp = "No se pudo copiar la CURP: escríbela en la página oficial, o escanéala otra vez.";
            Avisar(_avisoDeLaCurp, error: true);
            Cambiar();
            return;
        }
        if (noCuadra is not null)
        {
            _avisoDeLaCurp = $"{noCuadra} Está copiada por si de todos modos quieres buscarla.";
            Avisar(_avisoDeLaCurp, error: true);
        }
        Cambiar();
    }

    /// <summary>
    /// Lo que se dijo de la CURP (que no cuadra, o que no se pudo copiar), mientras siga siendo cierto: cargar la página lo vuelve a
    /// poner (P1, 2026-12-09). Antes, la primera carga lo borraba, y con la CURP escaneada antes de que cargara (lo normal) el cajero no
    /// lo alcanzaba a ver. Si abrir falla, se dice eso mientras aplica, y al cargar después vuelve esto.
    /// </summary>
    private string? _avisoDeLaCurp;

    /// <summary>Ctrl+K: la CURP otra vez al portapapeles (si se copió otra cosa encima).</summary>
    public void CopiarCurpOtraVez()
    {
        if (_curp is { } curp)
            UsarCurp(curp);
    }

    /// <summary>Las páginas del documento atrapado.</summary>
    public int Paginas { get; private set; }

    /// <summary>Lo que se le dice al cajero en el panel.</summary>
    public string? Aviso { get; private set; }

    public bool AvisoEsError { get; private set; }

    /// <summary>Imprimiendo, guardando o cobrando: los botones esperan (un doble clic no imprime dos veces).</summary>
    public bool Ocupado { get; private set; }

    /// <summary>El documento atrapado, con su nombre neutro.</summary>
    public string Documento => _archivos.DocumentoDe(Folio);

    /// <summary>El trabajo de la copia incluida: «T-0042 · CURP».</summary>
    public string NombreDelTrabajo => TrabajoDeTramite.Nombre(Folio, Tramite.Nombre);

    /// <summary>El de las copias de más: «T-0042 · CURP · copias extra».</summary>
    public string NombreDeCopiasExtra => TrabajoDeTramite.NombreDeCopiasExtra(Folio, Tramite.Nombre);

    /// <summary>Cambió algo que se ve: el panel se vuelve a pintar.</summary>
    public event Action? Cambio;

    /// <summary>Esc, F12 o F1 con el cursor en la página oficial: la caja las atiende como si se oprimieran en ella.</summary>
    public event Action<string>? TeclaDeLaPagina;

    /// <summary>
    /// La copia incluida terminó de imprimirse cuando el trámite ya estaba cerrado (tercera revisión): no se cobró, para no meterla en el
    /// ticket que esté abierto en ese momento. La caja lo guarda y lo dice hasta «Entendido» (cuarta revisión), aunque su pantalla ya no
    /// esté: solo el folio, el trámite y la hora.
    /// </summary>
    public event Action<CopiaTardia>? ImpresoTrasCerrar;

    /// <summary>
    /// La hoja va a la impresora: el trámite no se deja con nada que abra otra ventana, cambie de usuario o salga (cuarta revisión: un clic
    /// en «Corte» lo cerraba y la copia salía sin cobrar). Esc sí, con su regla.
    /// </summary>
    public bool Imprimiendo { get; private set; }

    /// <summary>
    /// Una pista que se va sola, en su propio renglón (tercera revisión: tapaba lo que decía el panel): «Esc otra vez…» los 2 s después de la
    /// primera Esc en la página oficial. Vacía si no.
    /// </summary>
    public string? Pista => !Terminado && _escEnLaPagina is { } antes && _reloj.GetUtcNow() - antes <= EscOtraVez
        ? "Esc otra vez para terminar el trámite (se pierde lo escrito en la página)."
        : null;

    /// <summary>Abre la página oficial en el panel; sin panel, queda para abrirla en otra pestaña.</summary>
    public async Task AbrirAsync()
    {
        if (_panel is null)
        {
            Estado = EstadoTramite.EnOtraPestana;
            Cambiar();
            return;
        }
        Estado = EstadoTramite.Abriendo;
        Cambiar();
        var caidas = _caidas;
        var mia = ++_aperturas;
        try
        {
            await _panel.AbrirAsync(Tramite.Direccion, _politica, this);
            // Si se cayó mientras abría, ya no hay a dónde volver: «Reintentar» abre otro.
            _abierto = _caidas == caidas;
        }
        catch (AperturaSuperada)
        {
            // Otra apertura o un cierre la dejó atrás (F1): no dejó nada en la pantalla. Esta llamada termina aquí, sin llegar al cierre
            // tardío de abajo: _abierto es del trámite, no de la llamada («Reintentar» pudo ponerlo), y ese cierre cerraría el panel de
            // otro. Si el trámite sigue y esta era su apertura más nueva, no se queda en «Abriendo» sin decir nada.
            if (!Terminado && mia == _aperturas && Estado == EstadoTramite.Abriendo)
            {
                (Estado, _falla) = (EstadoTramite.NoContesta, FallaDeLaPagina.NoContesta);
                Avisar(NoAbrioAqui, error: true);
            }
            Cambiar();
            return;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Todavía no se escribió nada en la página: lo que diga el error no trae datos del cliente. Una apertura vieja que falla
            // tarde no cambia lo que dijo la más nueva.
            if (!Terminado && mia == _aperturas)
            {
                _registro?.AnotarError($"Trámite {Folio} · {Tramite.Nombre}: el panel no abrió", ex);
                (Estado, _falla) = (EstadoTramite.NoContesta, FallaDeLaPagina.NoContesta);
                Avisar(NoAbrioAqui, error: true);
            }
        }
        // Se terminó mientras abría (Esc enseguida): el panel no se queda. Solo su apertura más nueva, que regresó normal: fue la vigente
        // del panel hasta el final, así que nadie abrió en medio y el panel de ahora es el suyo.
        if (Terminado && _abierto && mia == _aperturas)
            await CerrarElPanelAsync();
        Cambiar();
    }

    /// <summary>Lo que se dice cuando el panel no abrió (la página oficial ni se pidió).</summary>
    private const string NoAbrioAqui = "La página oficial no abrió aquí: «Reintentar», o ábrela en el navegador.";

    /// <summary>El lugar del ticket en la página de la caja: ahí va la página oficial.</summary>
    public void Colocar(LugarEnPantalla lugar)
    {
        if (!Terminado)
            _panel?.Colocar(lugar);
    }

    /// <summary>«Reintentar»: la página oficial otra vez.</summary>
    public async Task ReintentarAsync()
    {
        if (_panel is null || Ocupado || Estado is not (EstadoTramite.SinInternet or EstadoTramite.NoContesta or EstadoTramite.NoAbre or EstadoTramite.EnLaPagina))
            return;
        if (!_abierto)
        {
            await AbrirAsync();
            return;
        }
        Estado = EstadoTramite.Abriendo;
        Limpiar();
        Cambiar();
        try
        {
            await _panel.IrAAsync(Tramite.Direccion);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            (Estado, _falla) = (EstadoTramite.NoContesta, FallaDeLaPagina.NoContesta);
            Avisar("La página oficial no abrió: inténtalo en un momento, o ábrela en el navegador.", error: true);
        }
        Cambiar();
    }

    // ── Lo que dice el panel (IAtrapaDocumentos) ──

    void IAtrapaDocumentos.Cargo()
    {
        // Solo si estaba abriendo (o había fallado): lo que se le dijo al cajero se queda aunque la página cargue otra cosa (revisión de
        // servicios/curp: antes se borraba con cada carga).
        if (Estado is EstadoTramite.Abriendo or EstadoTramite.SinInternet or EstadoTramite.NoContesta)
        {
            (Estado, _falla) = (EstadoTramite.EnLaPagina, null);
            Limpiar();
            if (_avisoDeLaCurp is { } deLaCurp)
                Avisar(deLaCurp, error: true);
        }
        Cambiar();
    }

    void IAtrapaDocumentos.NoCargo(FallaDeLaPagina falla, string? motivo)
    {
        // Con el documento ya aquí, que la página falle después no cambia nada.
        if (Estado is EstadoTramite.Atrapando or EstadoTramite.Listo or EstadoTramite.Terminado or EstadoTramite.EnElNavegador)
            return;
        // Por qué, en el registro (2026-12-08): solo el estado del navegador y el código HTTP, con el folio y el nombre del trámite.
        if (motivo is { Length: > 0 })
            _registro?.Anotar($"Trámite {Folio} · {Tramite.Nombre}: la página no cargó ({motivo}).");
        _falla = falla;
        Estado = falla == FallaDeLaPagina.SinInternet ? EstadoTramite.SinInternet : EstadoTramite.NoContesta;
        Avisar(falla == FallaDeLaPagina.SinInternet
            ? "Sin internet: los trámites no funcionan y no hay nada que cobrar. La venta sigue: lo demás se cobra como siempre."
            : "La página oficial no contesta (puede estar caída): no hay nada que cobrar. «Reintentar» en un momento, o ábrela en el navegador.",
            error: true);
        Cambiar();
    }

    void IAtrapaDocumentos.Bloqueado()
    {
        if (Terminado)
            return;
        Avisar($"Ese enlace va fuera de {Tramite.DireccionALaVista}: aquí no se abre.", error: false);
        Cambiar();
    }

    /// <summary>La frase de la caída: nunca culpa a la página oficial ni dice que no hay nada que cobrar (el renglón puede ya estar en el ticket).</summary>
    private const string SeCerro = "El panel de la página se cerró solo (falla de esta PC, no de la página oficial).";

    /// <summary>
    /// Su panel se cerró solo (2026-12-08; docs/tramites.md, «Si el panel se cae con un trámite abierto»): ya no está en pantalla. Lo
    /// que se dice y lo que se queda depende de cómo iba: sin documento, «Reintentar» abre un panel nuevo; con el documento aquí, nada se
    /// pierde.
    /// </summary>
    void IAtrapaDocumentos.SeCerroElPanel(string motivo)
    {
        if (Terminado)
            return;
        _abierto = false;
        _caidas++;
        _registro?.Anotar($"Trámite {Folio} · {Tramite.Nombre}: el panel se cerró solo ({motivo}).");
        switch (Estado)
        {
            case EstadoTramite.Abriendo or EstadoTramite.EnLaPagina:
                (Estado, _falla) = (EstadoTramite.NoContesta, FallaDeLaPagina.SeCerroElPanel);
                Avisar($"{SeCerro} «Reintentar» lo abre otra vez; lo que se había escrito ahí hay que escribirlo de nuevo.", error: true);
                break;
            case EstadoTramite.Atrapando when !_revisando:
                // Bajaba el PDF (o «Ya salió» lo guardaba): ya no va a llegar. Lo que quedó a medias se borra; no se espera más.
                _archivos.Borrar(Folio);
                (Estado, _falla) = (EstadoTramite.NoContesta, FallaDeLaPagina.SeCerroElPanel);
                Avisar("El panel de la página se cerró solo mientras llegaba el documento (falla de esta PC, no de la página oficial): no llegó. "
                    + "«Reintentar» abre la página otra vez para bajarlo de nuevo.", error: true);
                break;
            case EstadoTramite.Listo:
                Avisar($"{SeCerro} {DocumentoAqui}", error: false);
                break;
            // Revisando el documento (queda Listo y lo dice ahí), o ya sin página (sin internet, no contestó, no abrió, en Edge): lo que se
            // dijo se queda; «Reintentar», donde se ofrece, abre un panel nuevo.
        }
        Cambiar();
    }

    private const string DocumentoAqui = "El documento ya está aquí: se imprime y se comparte igual.";

    string? IAtrapaDocumentos.DondeGuardar(string? extension, string? tipo)
    {
        if (Terminado)
            return null;
        if (!string.Equals(extension, ".pdf", StringComparison.OrdinalIgnoreCase) && !string.Equals(tipo, "application/pdf", StringComparison.OrdinalIgnoreCase))
        {
            Avisar("La página quiso descargar algo que no es un PDF: no se guardó.", error: true);
            Cambiar();
            return null;
        }
        // Ya se entregó (impreso, compartido o cobrado): otra descarga no reemplaza ese documento ni lo de WhatsApp (revisión de #387: si
        // además el panel se cayera bajándola, se borraría lo ya entregado). Otro documento es otro trámite.
        if (Impreso || Compartido || Cobrado)
        {
            Avisar("Este documento ya se entregó y se queda: otra descarga no lo reemplaza. Para otra copia, «Imprimir» otra vez; para bajarlo de nuevo, F1 (o Esc) y abre otro trámite.", error: true);
            Cambiar();
            return null;
        }
        var ruta = _archivos.NuevoDocumento(Folio);
        _politica.PermitirArchivo(ruta);
        (Estado, Paginas) = (EstadoTramite.Atrapando, 0);
        Limpiar();
        Cambiar();
        return ruta;
    }

    async Task IAtrapaDocumentos.DescargadoAsync(string archivo)
    {
        // Solo el que se le dio: otro archivo no se toca.
        if (!string.Equals(Path.GetFullPath(archivo), Documento, StringComparison.OrdinalIgnoreCase))
            return;
        if (Terminado)
        {
            // Llegó cuando ya se había terminado: no se queda.
            _archivos.Borrar(Folio);
            return;
        }
        await RevisarAsync();
    }

    bool IAtrapaDocumentos.Tecla(string tecla)
    {
        if (Terminado)
            return false;
        // F12 y F1 siempre son de la caja (F1: terminar el trámite ya entregado, 2026-12-08; si no se entregó, la caja dice por qué), y
        // Ctrl+K: la CURP otra vez al portapapeles.
        if (tecla is "F12" or "F1" or "Ctrl+K")
        {
            TeclaDeLaPagina?.Invoke(tecla);
            return true;
        }
        if (tecla != "Escape")
            return false;
        // La primera es de la página (cierra sus listas y sus avisos); la segunda seguida termina el trámite, como Esc en la caja.
        var ahora = _reloj.GetUtcNow();
        if (_escEnLaPagina is { } antes && ahora - antes <= EscOtraVez)
        {
            _escEnLaPagina = null;
            TeclaDeLaPagina?.Invoke(tecla);
            return true;
        }
        // La pista, aparte de lo que diga el panel («No se agregó la CURP…», «Se borró de Descargas…»): eso se queda. Se va sola.
        _escEnLaPagina = ahora;
        Cambiar();
        _ = QuitarLaPistaAsync();
        return false;
    }

    /// <summary>Cuando se pasa el tiempo de la segunda Esc, el panel se vuelve a pintar sin la pista.</summary>
    private async Task QuitarLaPistaAsync()
    {
        await Task.Delay(EscOtraVez + TimeSpan.FromMilliseconds(100));
        Cambiar();
    }

    void IAtrapaDocumentos.NoSeDescargo()
    {
        if (Estado != EstadoTramite.Atrapando)
            return;
        Estado = EstadoTramite.EnLaPagina;
        Avisar("La descarga no terminó: da «Descargar pdf» otra vez.", error: true);
        Cambiar();
    }

    /// <summary>Que sea un PDF y que abra; entonces se enseña. Si no, se borra y no se cobra.</summary>
    private async Task RevisarAsync()
    {
        Estado = EstadoTramite.Atrapando;
        Limpiar();
        Cambiar();
        _revisando = true;
        try
        {
            await RevisarElDocumentoAsync(_caidas);
        }
        finally
        {
            _revisando = false;
        }
    }

    /// <param name="caidas">Cuántas caídas del panel iban al llegar el documento.</param>
    private async Task RevisarElDocumentoAsync(int caidas)
    {
        int? paginas = null;
        if (ArchivosDeTramites.EsPdf(Documento))
        {
            try
            {
                paginas = await _panel!.PaginasAsync(Documento);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                paginas = null;
            }
        }
        if (Terminado)
            return;
        if (paginas is not > 0)
        {
            _noAbrio = true;
            _archivos.Borrar(Folio);
            Estado = EstadoTramite.NoAbre;
            Avisar("Lo que dio la página no es un PDF que abra (pasó en agosto de 2026): no se cobra. Da «Descargar pdf» otra vez, o ábrela en el navegador.",
                error: true);
            Cambiar();
            return;
        }
        (Paginas, Estado) = (paginas.Value, EstadoTramite.Listo);
        if (Paginas > PaginasMaximas)
            Avisar($"El documento tiene {Paginas} páginas: se imprimen las primeras {PaginasMaximas}.", error: false);
        // El panel se cerró mientras se revisaba: no se enseña aquí, pero el documento ya está.
        if (_caidas != caidas)
        {
            Avisar(Aviso is { } antes ? $"{SeCerro} {DocumentoAqui} {antes}" : $"{SeCerro} {DocumentoAqui}", error: false);
            Cambiar();
            return;
        }
        try
        {
            await _panel!.MostrarDocumentoAsync(Documento);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Sin verlo aquí también se imprime y se comparte.
            Avisar("El documento no se pudo enseñar aquí, pero se puede imprimir y compartir.", error: false);
        }
        Cambiar();
    }

    // ── Lo que hace el cajero ──

    /// <summary>«Ya salió»: la página enseña el documento sin descargarlo (una página para imprimir); se guarda como PDF y sigue igual.</summary>
    public async Task YaSalioAsync()
    {
        // Sin página (su panel se cerró solo): no hay qué guardar; «Reintentar» la abre.
        if (_panel is null || Ocupado || !_abierto || Estado is not (EstadoTramite.EnLaPagina or EstadoTramite.NoAbre))
            return;
        var destino = _archivos.NuevoDocumento(Folio);
        _politica.PermitirArchivo(destino);
        (Estado, Ocupado) = (EstadoTramite.Atrapando, true);
        var caidas = _caidas;
        Limpiar();
        Cambiar();
        bool guardada;
        try
        {
            guardada = await _panel.GuardarPaginaComoPdfAsync(destino);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            guardada = false;
        }
        Ocupado = false;
        // Se cerró el panel mientras guardaba la página: ya lo dijo (SeCerroElPanel), y no hay página a la cual volver.
        if (Terminado || _caidas != caidas)
            return;
        if (!guardada)
        {
            Estado = EstadoTramite.EnLaPagina;
            Avisar("No se pudo guardar la página como PDF: da «Descargar pdf» en la página, o ábrela en el navegador.", error: true);
            Cambiar();
            return;
        }
        await RevisarAsync();
    }

    /// <summary>
    /// Las impresoras para el trámite (<see cref="ImpresorasParaTramites"/>): la que vigila el agente primero; ni las que guardan archivos
    /// ni las compartidas desde otra PC.
    /// </summary>
    public IReadOnlyList<ImpresoraParaTramite> Impresoras() =>
        _panel is null ? [] : ImpresorasParaTramites.ElegirDeVarias(_panel.Colas(), _panel.ColasDelAgente);

    /// <summary>
    /// «Imprimir»: la primera copia del trámite como «T-0042 · CURP» (incluida) y, si se piden más, aparte como «T-0042 · CURP · copias
    /// extra»: en la impresora del agente salen en F2 al precio de la impresión; en otra, se cobran a mano. Cada trabajo se anota para el
    /// agente antes de mandarlo. Con la primera que sale, el trámite entra al ticket.
    /// </summary>
    public async Task ImprimirAsync(string? impresora, int copias)
    {
        if (_panel is null || Estado != EstadoTramite.Listo || Ocupado)
            return;
        if (Impresoras().FirstOrDefault(i => i.Nombre == impresora) is not { } elegida)
        {
            Avisar(string.IsNullOrWhiteSpace(impresora) ? "Elige en qué impresora sale." : $"«{impresora}» no es una impresora para trámites.", error: true);
            Cambiar();
            return;
        }
        copias = Math.Clamp(copias, 1, CopiasMaximas);
        (Ocupado, Imprimiendo) = (true, true);
        Limpiar();
        Cambiar();
        var extra = 0;
        try
        {
            var incluida = _copias == 0 ? 1 : 0;
            string? deDescargas = null;
            if (incluida == 1)
            {
                _trabajos?.Enviado(NombreDelTrabajo, new TrabajoDeTramite(Folio, CopiasExtra: false));
                await _panel.ImprimirAsync(Documento, elegida.Nombre, NombreDelTrabajo, 1);
                _copias++;
                deDescargas = BorrarElElegidoAlEntregar();
            }
            // Se cerró mientras se imprimía (Esc): no se cobra en el ticket que esté abierto ahora, ni se imprimen las de más.
            if (Terminado)
            {
                if (incluida == 1)
                    ImpresoDespuesDeCerrar();
                return;
            }
            // Con la primera que sale entra al ticket; si no entró antes (no había producto), se vuelve a intentar.
            await CobrarUnaVezAsync();
            if (copias - incluida is var deMas and > 0)
            {
                _trabajos?.Enviado(NombreDeCopiasExtra, new TrabajoDeTramite(Folio, CopiasExtra: true));
                await _panel.ImprimirAsync(Documento, elegida.Nombre, NombreDeCopiasExtra, deMas);
                (_copias, extra) = (_copias + deMas, deMas);
            }
            if (Cobrado)
                Avisar(extra == 0 ? $"Impreso en «{elegida.Nombre}»." : $"Impreso en «{elegida.Nombre}». {LasDeMas(extra, elegida)}", error: false);
            Agregar(deDescargas);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _registro?.AnotarError($"Trámite {Folio} · {Tramite.Nombre}: no salió en «{elegida.Nombre}»", ex);
            Avisar($"No salió en «{elegida.Nombre}»: revisa que esté prendida y con papel, o elige otra.", error: true);
        }
        finally
        {
            (Ocupado, Imprimiendo) = (false, false);
            Cambiar();
        }
    }

    /// <summary>Qué pasa con las copias de más: en la impresora del agente salen en F2; en otra, nada las cuenta.</summary>
    private static string LasDeMas(int extra, ImpresoraParaTramite impresora) => impresora.LaMideElAgente
        ? $"{(extra == 1 ? "La copia de más sale" : $"Las {extra} copias de más salen")} en F2 al precio de la impresión: agrégala{(extra == 1 ? "" : "s")} al ticket."
        : $"En esta impresora {(extra == 1 ? "la copia de más no se cuenta sola" : $"las {extra} copias de más no se cuentan solas")}: cóbrala{(extra == 1 ? "" : "s")} a mano.";

    /// <summary>
    /// «Guardar en USB»: directo en la memoria USB conectada, como «CURP.pdf» (sin pisar lo que tenga). Sin memoria no se guarda nada ni cuenta
    /// como entregado: se dice que se conecte. La primera vez que se entrega, el trámite entra al ticket.
    /// </summary>
    public async Task GuardarEnUsbAsync()
    {
        if (_panel is null || Estado != EstadoTramite.Listo || Ocupado)
            return;
        Ocupado = true;
        Limpiar();
        Cambiar();
        try
        {
            var guardado = await _panel.GuardarEnUsbAsync(Documento, Tramite.NombreDelDocumento);
            if (guardado.Donde is not { } donde)
            {
                Avisar(guardado.PorQueNo ?? GuardadoEnUsb.SinMemoria.PorQueNo!, error: true);
                return;
            }
            _enUsb = true;
            var deDescargas = BorrarElElegidoAlEntregar();
            if (Terminado)
            {
                // No pasa (guardar en la memoria no espera nada): solo se anota, sin cobrarla.
                _registro?.Anotar($"Trámite {Folio} · {Tramite.Nombre}: se guardó en la memoria USB después de cerrar el trámite; no se cobró.");
                return;
            }
            await CobrarUnaVezAsync();
            if (Cobrado)
                Avisar($"Guardado en la memoria USB «{guardado.Unidad ?? Path.GetPathRoot(donde)}» como «{Path.GetFileName(donde)}».", error: false);
            Agregar(deDescargas);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _registro?.AnotarError($"Trámite {Folio} · {Tramite.Nombre}: no se guardó en la memoria USB", ex);
            Avisar("No se pudo guardar en la memoria USB: revisa que siga conectada y con espacio.", error: true);
        }
        finally
        {
            Ocupado = false;
            Cambiar();
        }
    }

    /// <summary>
    /// «Copiar para WhatsApp» (a mano, como hoy): el archivo con el nombre para el cliente, en el portapapeles, para pegarlo en su chat.
    /// La primera vez que se entrega, el trámite entra al ticket.
    /// </summary>
    public async Task CopiarParaWhatsAppAsync()
    {
        if (_panel is null || Estado != EstadoTramite.Listo || Ocupado)
            return;
        Ocupado = true;
        Limpiar();
        Cambiar();
        try
        {
            _panel.CopiarArchivo(_archivos.ParaCompartir(Folio, Tramite.NombreDelDocumento));
            _paraWhatsApp = true;
            var deDescargas = BorrarElElegidoAlEntregar();
            await CobrarUnaVezAsync();
            if (Cobrado)
                Avisar($"Copiado: pégalo con Ctrl+V en el chat del cliente en WhatsApp. Después bórralo del chat de la tienda («Eliminar para mí»); "
                    + "al terminar el trámite se quita de aquí.", error: false);
            Agregar(deDescargas);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _registro?.AnotarError($"Trámite {Folio} · {Tramite.Nombre}: no se copió", ex);
            Avisar("No se copió: vuelve a intentarlo o guárdalo en la USB.", error: true);
        }
        finally
        {
            Ocupado = false;
            Cambiar();
        }
    }

    /// <summary>
    /// «Abrir en el navegador», por si algo falla aquí: Edge, InPrivate (el plan B del estudio). El PDF que se descargue ahí se elige en la caja
    /// con «Elegir el PDF descargado»: no se imprime desde Edge (saldría con el nombre del cliente y su miniatura, y por cobrar en F2).
    /// </summary>
    public void AbrirEnElNavegador()
    {
        if (_panel is null || Terminado)
            return;
        _panel.AbrirEnElNavegador(Tramite.Direccion);
        EnEdge = true;
        if (Estado is not (EstadoTramite.Atrapando or EstadoTramite.Listo))
            Estado = EstadoTramite.EnElNavegador;
        Avisar($"Se abrió en Edge (InPrivate). Descarga ahí el PDF, sin imprimirlo, y elígelo aquí con «Elegir el PDF descargado»: la caja lo "
            + "imprime con su folio y, al entregarlo, lo borra de Descargas. Cierra la ventana de Edge al terminar.", error: false);
        Cambiar();
    }

    /// <summary>
    /// «Elegir el PDF descargado» (el plan B, con Edge): se copia como el documento del trámite, con su nombre neutro, y sigue igual que con el
    /// panel: se imprime con su folio y la primera copia va incluida. El original no se toca al elegirlo (segunda revisión: uno elegido por
    /// error, de otro cliente, se perdía): se borra de Descargas al entregarlo (<see cref="BorrarElElegidoAlEntregar"/>), y solo si está ahí.
    /// Esc antes de entregarlo lo deja donde estaba.
    /// </summary>
    public async Task ElegirPdfDescargadoAsync()
    {
        if (_panel is null || Ocupado || Estado is not (EstadoTramite.EnElNavegador or EstadoTramite.NoAbre))
            return;
        Ocupado = true;
        Limpiar();
        Cambiar();
        try
        {
            if (await _panel.ElegirPdfDescargadoAsync() is not { } descargado)
                return;
            (_elegido, _deEdge) = (null, PdfDeEdge.NoHay);
            _archivos.OlvidarDescargado(Folio);
            _politica.PermitirArchivo(_archivos.Adoptar(Folio, descargado));
            await RevisarAsync();
            if (Estado == EstadoTramite.NoAbre)
            {
                Avisar("Ese archivo no es un PDF que abra: no se cobra ni se borra. Elige el PDF que bajó Edge.", error: true);
                return;
            }
            if (Estado != EstadoTramite.Listo)
                return;
            var enDescargas = ArchivosDeTramites.EstaEn(descargado, _panel.CarpetaDeDescargas);
            (_elegido, _deEdge) = (descargado, enDescargas ? PdfDeEdge.PorBorrar : PdfDeEdge.FueraDeDescargas);
            if (enDescargas)
                AnotarElDescargado(descargado);
            var elegido = enDescargas
                ? $"Revisa con el cliente que sea el suyo. Al imprimirlo o compartirlo, la caja borra de Descargas «{Path.GetFileName(descargado)}»."
                : "Ese PDF no está en Descargas: la caja no lo borra (si es del cliente, bórralo a mano). Revisa con el cliente que sea el suyo.";
            // Con lo que ya dijo la revisión (un documento de más de 50 páginas), después.
            Avisar(Aviso is { } antes ? $"{elegido} {antes}" : elegido, error: AvisoEsError);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Sin el mensaje: trae la ruta del PDF, y su nombre lleva la CURP.
            _registro?.AnotarSinRepetir("Trámites: no se pudo tomar el PDF elegido", ex.GetType().Name);
            Avisar("No se pudo tomar ese PDF: elígelo otra vez.", error: true);
        }
        finally
        {
            Ocupado = false;
            Cambiar();
        }
    }

    /// <summary>
    /// Cuál se eligió en Descargas, en la carpeta del trámite (auditoría 2, A6-19): si la caja se cierra antes de entregarlo, se borra al volver
    /// a abrirla (<see cref="ArchivosDeTramites.LimpiarAlArrancar"/>). Si no se pudo anotar, todo sigue igual: solo eso no se borraría.
    /// </summary>
    private void AnotarElDescargado(string descargado)
    {
        try
        {
            _archivos.AnotarDescargado(Folio, descargado);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Sin el mensaje: trae la ruta del PDF.
            _registro?.AnotarSinRepetir("Trámites: no se pudo anotar el PDF elegido en Descargas", ex.GetType().Name);
        }
    }

    /// <summary>
    /// La primera vez que se entrega (impreso o compartido) el PDF elegido en Edge: se borra de Descargas (sin la Papelera, que guardaría la
    /// CURP), ese archivo y solo si está ahí. Devuelve qué decir (con su nombre: es lo que se ve en la carpeta), o vacío.
    /// </summary>
    private string? BorrarElElegidoAlEntregar()
    {
        if (_deEdge != PdfDeEdge.PorBorrar || _elegido is not { } elegido)
            return null;
        var nombre = Path.GetFileName(elegido);
        if (ArchivosDeTramites.BorrarDescargado(elegido))
        {
            _deEdge = PdfDeEdge.Borrado;
            _archivos.OlvidarDescargado(Folio);
            return $"Se borró de Descargas: «{nombre}».";
        }
        _deEdge = PdfDeEdge.NoSeBorro;
        return $"No se pudo borrar «{nombre}» de Descargas: bórralo a mano.";
    }

    /// <summary>
    /// Lo de Descargas, después de lo que ya se dijo (y con su gravedad). Y si se usó Edge, que se cierre: esa ventana no es de la caja, y
    /// sigue con el nombre y la CURP detrás de la caja cuando el trámite ya terminó.
    /// </summary>
    private void Agregar(string? texto)
    {
        if (EnEdge)
            texto = texto is null ? CierraEdge : $"{texto} {CierraEdge}";
        if (texto is null)
            return;
        var error = AvisoEsError || _deEdge == PdfDeEdge.NoSeBorro;
        Avisar(Aviso is { } antes ? $"{antes} {texto}" : texto, error);
    }

    /// <summary>«Cobrar»: el trámite se hizo en otra pestaña (la caja del navegador, sin panel). Una vez.</summary>
    public async Task CobrarSinDocumentoAsync()
    {
        if (Ocupado || Cobrado || Estado != EstadoTramite.EnOtraPestana)
            return;
        Ocupado = true;
        Limpiar();
        Cambiar();
        try
        {
            await CobrarUnaVezAsync();
            CobradoSinDocumento = Cobrado;
            if (Cobrado)
                Avisar($"La {Tramite.Nombre} ya está en el ticket. Borra el PDF de Descargas: el navegador no deja que la caja lo borre.", error: false);
        }
        finally
        {
            Ocupado = false;
            Cambiar();
        }
    }

    /// <summary>
    /// «Agregar la CURP al ticket»: se entregó pero su producto no entró (no había, o no contestó la caja principal). Se vuelve a intentar sin
    /// imprimir otra vez.
    /// </summary>
    public async Task ReintentarCobroAsync()
    {
        if (Ocupado || !SinCobrar)
            return;
        Ocupado = true;
        Limpiar();
        Cambiar();
        try
        {
            await CobrarUnaVezAsync();
            if (Cobrado)
                Avisar($"La {Tramite.Nombre} ya está en el ticket.", error: false);
        }
        finally
        {
            Ocupado = false;
            Cambiar();
        }
    }

    /// <summary>«Solo cobrar»: el cliente trae su archivo; se vende lo del rápido, como antes. Devuelve si entró al ticket.</summary>
    public async Task<bool> SoloCobrarAsync()
    {
        if (_soloCobrar is null || Ocupado || !PuedeSoloCobrar)
            return false;
        Ocupado = true;
        Cambiar();
        try
        {
            SoloCobrado = await _soloCobrar();
            return SoloCobrado;
        }
        finally
        {
            Ocupado = false;
            Cambiar();
        }
    }

    /// <summary>
    /// La copia incluida terminó de imprimirse cuando el trámite ya estaba cerrado (tercera revisión; con Esc o porque la pantalla se fue):
    /// no se cobra, se anota y la caja lo dice hasta «Entendido» (<see cref="ImpresoTrasCerrar"/>), para que se cobre a mano si de verdad
    /// se entregó.
    /// </summary>
    private void ImpresoDespuesDeCerrar()
    {
        if (Cobrado)
            return;
        _registro?.Anotar($"Trámite {Folio} · {Tramite.Nombre}: terminó de imprimirse después de cerrar el trámite; no se cobró.");
        ImpresoTrasCerrar?.Invoke(new CopiaTardia(Folio, Tramite.Nombre, _reloj.GetUtcNow().UtcDateTime));
    }

    /// <summary>Su producto al ticket, solo la primera vez. Si no entra, lo dice y se puede volver a intentar entregándolo otra vez.</summary>
    private async Task CobrarUnaVezAsync()
    {
        if (Cobrado)
            return;
        string? porQueNo;
        try
        {
            porQueNo = await _cobrar();
        }
        catch (ErrorCaja ex)
        {
            porQueNo = ex.Message;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _registro?.AnotarError($"Trámite {Folio} · {Tramite.Nombre}: no entró al ticket", ex);
            porQueNo = "vuelve a intentarlo.";
        }
        Cobrado = porQueNo is null;
        if (porQueNo is not null)
            Avisar($"No se agregó la {Tramite.Nombre} al ticket: {porQueNo}", error: true);
    }

    /// <summary>
    /// Termina el trámite (Esc, F12 después de entregarlo, cambiar de usuario, cerrar la caja): se cierra el panel (con lo de su
    /// perfil), se borra la carpeta del trámite y se anota una línea sin datos del cliente. Lo que no se pudo borrar se vuelve a intentar a los
    /// 5 y a los 30 s, al terminar el siguiente trámite y al abrir la caja.
    /// </summary>
    public async Task TerminarAsync()
    {
        if (Terminado)
            return;
        Estado = EstadoTramite.Terminado;
        Cambiar();
        // Aunque no haya abierto: su control ya estaba puesto sobre el ticket, y lo copiado para WhatsApp con el plan B está en el portapapeles.
        if (_panel is not null)
        {
            // Lo del cliente no espera al panel más de lo que espera abrir otro (tercera revisión): si su perfil no termina de limpiarse, la
            // carpeta (el PDF) se borra igual y la línea del registro se escribe.
            var cierre = CerrarElPanelAsync();
            if (await Task.WhenAny(cierre, Task.Delay(EsperaDelCierre)) != cierre)
                _registro?.Anotar($"Trámites: el panel de {Folio} no terminó de cerrarse en {EsperaDelCierre.TotalSeconds:0} s; lo del trámite se borró igual.");
        }
        QuitarLaCurp();
        // Sin entregarlo, el PDF elegido en Descargas se queda donde estaba (Esc): que abrir la caja no lo borre si la carpeta no se pudo borrar.
        if (_deEdge == PdfDeEdge.PorBorrar)
            _archivos.OlvidarDescargado(Folio);
        var borrado = _archivos.Borrar(Folio);
        _registro?.Anotar(Resumen(borrado));
        AnotarLoYaBorrado();
        if (!borrado)
            ReintentoDelBorrado = VolverABorrarAsync();
    }

    /// <summary>Lo que se atoró al terminar (WhatsApp recién pegado, el antivirus) suele soltarse en segundos. Nadie lo espera.</summary>
    private async Task VolverABorrarAsync()
    {
        try
        {
            foreach (var espera in EsperasDelBorrado)
            {
                await Task.Delay(espera).ConfigureAwait(false);
                AnotarLoYaBorrado();
                if (_archivos.Atorados == 0)
                    break;
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _registro?.AnotarSinRepetir("Trámites: no se volvió a intentar borrar", ex.GetType().Name);
        }
    }

    private void AnotarLoYaBorrado()
    {
        if (_archivos.VolverABorrar() is { Count: > 0 } folios)
            _registro?.Anotar($"Trámites: ya se borró lo que quedó de {string.Join(", ", folios)}.");
    }

    /// <summary>La CURP copiada se quita del portapapeles al terminar (si sigue ahí), y se olvida.</summary>
    private void QuitarLaCurp()
    {
        _avisoDeLaCurp = null;
        if (_curp is not { } curp)
            return;
        (_curp, CurpCopiada) = (null, false);
        try
        {
            _panel?.QuitarTexto(curp);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _registro?.AnotarSinRepetir("Trámites: no se quitó la CURP del portapapeles", ex.GetType().Name);
        }
    }

    private async Task CerrarElPanelAsync()
    {
        if (_panel is null)
            return;
        try
        {
            await _panel.CerrarAsync();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Sin el mensaje: podría traer una dirección de la página.
            _registro?.AnotarSinRepetir("Trámites: el panel no se cerró bien", ex.GetType().Name);
        }
    }

    /// <summary>«Trámite T-0042 · CURP · impreso · 1 min 12 s»: lo que pasó, sin nada del cliente.</summary>
    private string Resumen(bool borrado)
    {
        var partes = new List<string>();
        if (Impreso)
            partes.Add(_copias == 1 ? "impreso" : $"impreso ({_copias} copias)");
        if (_enUsb)
            partes.Add("guardado en USB");
        if (_paraWhatsApp)
            partes.Add("copiado para WhatsApp");
        if (CobradoSinDocumento)
            partes.Add("cobrado (en otra pestaña)");
        if (SoloCobrado)
            partes.Add("solo cobrar");
        if (partes.Count == 0)
            partes.Add(_noAbrio ? "sin documento (el PDF no abrió)"
                : _falla == FallaDeLaPagina.SinInternet ? "sin documento (sin internet)"
                : _falla == FallaDeLaPagina.NoContesta ? "sin documento (la página no contestó)"
                : _falla == FallaDeLaPagina.SeCerroElPanel ? "sin documento (el panel se cerró solo)"
                : "sin documento");
        var que = partes.Count == 1 ? partes[0] : $"{string.Join(", ", partes[..^1])} y {partes[^1]}";
        if (_deEdge != PdfDeEdge.NoHay)
            que += " (descargado en Edge)";
        if ((Impreso || Compartido) && !Cobrado)
            que += ", sin cobrar (no entró al ticket)";
        var linea = $"Trámite {Folio} · {Tramite.Nombre} · {que} · {Duracion(_reloj.GetUtcNow() - _inicio)}";
        // Del PDF elegido en Edge, sin su nombre: qué pasó con el original.
        linea += _deEdge switch
        {
            PdfDeEdge.NoSeBorro => " · el PDF se quedó en Descargas",
            PdfDeEdge.FueraDeDescargas => " · el PDF elegido no estaba en Descargas: no se borró",
            PdfDeEdge.PorBorrar => " · el PDF elegido se quedó donde estaba (no se entregó)",
            _ => "",
        };
        return borrado ? linea : $"{linea} · su archivo no se pudo borrar: se vuelve a intentar";
    }

    /// <summary>«45 s», «1 min 12 s», «1 h 3 min».</summary>
    public static string Duracion(TimeSpan tiempo)
    {
        if (tiempo < TimeSpan.Zero)
            tiempo = TimeSpan.Zero;
        return tiempo.TotalMinutes < 1 ? $"{(int)tiempo.TotalSeconds} s"
            : tiempo.TotalHours < 1 ? $"{(int)tiempo.TotalMinutes} min {tiempo.Seconds} s"
            : $"{(int)tiempo.TotalHours} h {tiempo.Minutes} min";
    }

    private void Avisar(string texto, bool error) => (Aviso, AvisoEsError) = (texto, error);

    private void Limpiar() => (Aviso, AvisoEsError) = (null, false);

    private void Cambiar() => Cambio?.Invoke();
}

/// <summary>
/// Una copia de un trámite que terminó de imprimirse después de cerrarlo (cuarta revisión de servicios/curp): no se cobró, y la caja lo
/// dice hasta «Entendido», también al abrir otra vez la venta. Solo el folio, el nombre del trámite y la hora: nada del cliente.
/// </summary>
public sealed record CopiaTardia(string Folio, string Tramite, DateTime CuandoUtc);
