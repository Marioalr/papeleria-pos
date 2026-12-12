using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Windows;
using Microsoft.AspNetCore.Components.WebView;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Web.WebView2.Core;
using PapeleriaPos.Impresion;
using PapeleriaPos.Impresiones;
using PapeleriaPos.Impresiones.Medicion;
using PapeleriaPos.Impresiones.Windows;
using PapeleriaPos.Interfaz;

namespace PapeleriaPos.Caja;

/// <summary>
/// Configuración de esta PC. La primera vez sale de caja.json, junto al programa; lo que pone el instalador (la impresora, las colas, el
/// lector, la dirección para la primera vez) está en ProgramData\PapeleriaPos\Caja, que el instalador (administrador) deja con escritura
/// para los usuarios. El alta (la llave, cifrada por Windows solo para la cuenta) y la copia son de la cuenta de Windows que usa la caja, en
/// su perfil (auditoría 2, A6-13: <see cref="CajaDeLaCuenta"/>); una cuenta administradora sigue con la carpeta común, como antes.
/// </summary>
/// <param name="Impresora">"tcp://ip:9100" (impresora de red), el nombre de una impresora de Windows, o vacío para ver el ticket en pantalla.</param>
/// <param name="LlaveProtegida">La llave de la caja cifrada para esta PC: copiada a otra no sirve.</param>
/// <param name="ColaImpresion">La cola de Windows de la WF-6590 que vigila esta PC (vacío: no vigila ninguna), de la primera impresora de la
/// sucursal. Mientras Control Print siga en uso, se prueba con su cola de laboratorio.</param>
/// <param name="ColasImpresion">
/// Varias colas de esta PC, cada una con el número de su impresora en la sucursal (2026-11-03: la matriz tiene dos WF-6590 y una L5590):
/// «"ColasImpresion": [ { "Cola": "EPSON L5590 Series", "Impresora": 3 } ]». Se lee aparte y sin tronar (<see cref="ColasDeLaCaja"/>),
/// como el lector, y se suma a <paramref name="ColaImpresion"/>.
/// </param>
/// <param name="QuitarImpresos">Quitar de la cola lo ya impreso y medido (la cola conserva los documentos impresos).</param>
/// <param name="Prueba">La caja de la prueba con una persona real: arranca su propio servicio y no pide alta.</param>
/// <param name="ServicioLocal">En la prueba: el servicio, relativo a la carpeta de la caja.</param>
/// <param name="BaseInicial">En la prueba: la base con que se instaló (de solo lectura, en Archivos de programa).</param>
/// <param name="CarpetaDatos">En la prueba: dónde va la base de trabajo y las respuestas (admite %ProgramData%).</param>
/// <param name="LlaveDelServicio">
/// La llave pública de la caja principal (de su servicio, no de su base): la caja no se cambia sola a otro que no firme con ella.
/// No es secreta; se aprende al darse de alta o la primera vez que la caja principal prueba quién es.
/// </param>
/// <param name="DireccionDeConfianza">
/// La dirección que puso el dueño al darla de alta (en una caja de antes, la que ya tenía): solo ahí se aprende esa llave.
/// </param>
/// <param name="PuertoCifrado">
/// El puerto TLS de la caja principal (auditoría 2, A6-12): el que firmó al probar quién es; sin él, el de siempre
/// (<see cref="ConexionCaja.PuertoCifradoPorOmision"/>).
/// </param>
/// <param name="LlaveNueva">La llave de esta caja ya es de la forma nueva (la dio un alta por la red cifrada, o se estrenó).</param>
/// <param name="YaHabloTls">Ya habló por TLS con su caja principal: no vuelve a bajar a HTTP ni a la identidad de antes.</param>
/// <param name="LlavePorEstrenarProtegida">La llave nueva mientras se estrena, cifrada para esta PC como la otra.</param>
/// <param name="ComoCelular">Al estrenar su llave quedó como celular: la caja lo dice hasta darla de alta otra vez.</param>
/// <param name="Red">Lo de la bitácora de red: «"Red": { "DetalleWifi": true }» anota el Wi-Fi (apagado: ver <see cref="AjustesDeRed"/>).</param>
/// <param name="Lector">
/// El lector de códigos por puerto COM (piloto alfa): «"Lector": { "Puerto": "COM3", "Baudios": 9600 }» (ver <see cref="AjustesLector"/>).
/// Se guarda tal cual y se lee aparte (<see cref="AjustesLector.Leer"/>): un error de dedo ahí no impide abrir la caja, lo dice
/// arriba. Sin la sección, el lector solo se lee como teclado, como siempre.
/// </param>
public sealed record ConfiguracionCaja(
    string Servicio, Guid? CajaId, string? Impresora, string? LlaveProtegida = null, string? ColaImpresion = null, bool QuitarImpresos = true,
    bool Prueba = false, string? ServicioLocal = null, string? BaseInicial = null, string? CarpetaDatos = null, string? LlaveDelServicio = null,
    string? DireccionDeConfianza = null, AjustesDeRed? Red = null, JsonElement? Lector = null, JsonElement? ColasImpresion = null,
    int? PuertoCifrado = null, bool LlaveNueva = false, bool YaHabloTls = false, string? LlavePorEstrenarProtegida = null, bool ComoCelular = false)
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true, WriteIndented = true };

    /// <summary>Dónde quedó el alta al abrirla: en la carpeta común (una cuenta administradora) o en el perfil de esta cuenta.</summary>
    [JsonIgnore]
    public CajaDeLaCuenta.Donde Donde { get; init; } = CajaDeLaCuenta.Donde.Comun;

    /// <summary>La base local de la caja (copia del catálogo, bandeja de salida y diario del turno): con el alta.</summary>
    [JsonIgnore]
    public string BaseLocal { get; init; } = Path.Combine(Carpeta, CajaDeLaCuenta.BaseLocal);

    /// <summary>Lo que dice la franja de la caja de esta cuenta (CajaDeLaCuenta.Leida.Aviso); vacío si nada.</summary>
    [JsonIgnore]
    public string? AvisoDeLaCuenta { get; init; }

    /// <summary>
    /// La marca de la carpeta común (CajaDeLaCuenta.EnUnaCuenta): la caja ya es de una cuenta. Solo se lee en una cuenta administradora (en
    /// la de la cuenta no va), para que al guardar ahí no se pierda: el instalador la necesita para saber dónde dejar el cambio de una mudanza.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? EnUnaCuenta { get; init; }

    private static string Raiz => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "PapeleriaPos");

    private static string Carpeta => Path.Combine(Raiz, "Caja");

    private static string Guardada => Path.Combine(Carpeta, "caja.json");

    /// <summary>Donde la guardaban las versiones anteriores (antes de la carpeta con permisos para los usuarios).</summary>
    private static string GuardadaAntes => Path.Combine(Raiz, "caja.json");

    /// <summary>
    /// La carpeta común de la caja de la tienda (los usuarios escriben en ella): ahí va el token de GitHub de Actualización y los ajustes del
    /// panel de herramientas.
    /// </summary>
    public static string CarpetaDeLaCaja => Carpeta;

    /// <summary>
    /// En esta PC está el servicio (la caja principal o «La única caja»): su configuración, servicio.json, junto a la carpeta de la caja.
    /// Lo pone instalar-servicio.ps1 (y actualizar.ps1) o el instalador; «Otra caja» no tiene servicio ni servicio.json, que es como el
    /// instalador distingue los papeles de una PC (segunda revisión, 2026-10-31).
    /// </summary>
    public static bool HayServicioEnEstaPc => File.Exists(Path.Combine(Raiz, "servicio.json"));

    /// <param name="anotar">El registro de la caja: lo que pasó al pasarla a la cuenta.</param>
    public static ConfiguracionCaja Leer(Action<string>? anotar = null)
    {
        // La de la prueba manda sobre la guardada: en la misma PC puede estar la caja de verdad.
        var junto = Path.Combine(AppContext.BaseDirectory, "caja.json");
        if (Deserializar(junto) is { Prueba: true } prueba)
            return prueba;
        // Las versiones de antes la guardaban fuera de la carpeta Caja: se parte de esa (el instalador también la pasa).
        if (!File.Exists(Guardada) && File.Exists(GuardadaAntes))
        {
            try
            {
                Directory.CreateDirectory(Carpeta);
                File.Copy(GuardadaAntes, Guardada);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Sin poder pasarla, se abre la de antes como antes (en la carpeta común); se intenta la próxima vez.
                anotar?.Invoke($"No se pudo pasar caja.json a la carpeta Caja ({ex.Message}): se abre la de antes.");
                return Deserializar(GuardadaAntes) ?? throw new InvalidOperationException($"{GuardadaAntes} está vacío.");
            }
        }
        var archivo = File.Exists(Guardada) ? Guardada : File.Exists(junto) ? junto : null;
        var repetidas = archivo is not null ? LlavesRepetidas.Buscar(File.ReadAllText(archivo)) : [];
        var leida = DeLaCuenta(anotar).Leer();
        var configuracion = leida.Configuracion.Deserialize<ConfiguracionCaja>(Json) ?? throw new InvalidOperationException($"{Guardada} está vacío.");
        return configuracion with
        {
            Donde = leida.Donde,
            BaseLocal = leida.BaseLocal,
            AvisoDeLaCuenta = leida.Aviso,
            Archivo = archivo,
            LlavesDelArchivo = repetidas,
        };
    }

    /// <summary>La caja de esta cuenta de Windows (auditoría 2, A6-13).</summary>
    private static CajaDeLaCuenta DeLaCuenta(Action<string>? anotar = null) =>
        new(Carpeta, CuentaDeWindows.CarpetaDeLaCuenta, CuentaDeWindows.CarpetaDelInstalador, new CuentaDeWindows(), CuentaDeWindows.EsAdministradora(),
            CuentaDeWindows.SoloLoEscribeUnAdministrador, anotar, porOmision: Path.Combine(AppContext.BaseDirectory, "caja.json"));

    /// <summary>
    /// Ese archivo, con su ruta y sus llaves repetidas (<see cref="LlavesRepetidas"/>, 2026-12-09). Se buscan en el mismo texto que se
    /// entendió (revisión del #397: el Bloc de notas puede guardarlo en UTF-16 o en ANSI), así que siempre son las del archivo que se usó
    /// (el de la prueba, el de la carpeta Caja o el de antes). Como siempre, con una llave repetida gana la de abajo; la caja abre igual y lo
    /// dice. Buscarlas nunca impide abrir.
    /// </summary>
    internal static ConfiguracionCaja? Deserializar(string ruta)
    {
        if (!File.Exists(ruta))
            return null;
        // Como File.ReadAllText: UTF-8, o lo que diga su marca al principio.
        var texto = File.ReadAllText(ruta);
        return JsonSerializer.Deserialize<ConfiguracionCaja>(texto, Json) is { } leida
            ? leida with { Archivo = ruta, LlavesDelArchivo = LlavesRepetidas.Buscar(texto) }
            : null;
    }

    /// <summary>El archivo de donde se leyó (vacío si no se leyó de uno). No se guarda.</summary>
    [JsonIgnore]
    public string? Archivo { get; init; }

    /// <summary>Lo que tiene mal ese archivo y la caja aguanta: hoy, sus llaves repetidas. No se guarda.</summary>
    [JsonIgnore]
    public IReadOnlyList<LlaveRepetida> LlavesDelArchivo { get; init; } = [];

    /// <summary>Cómo se dice cada una (para el registro al abrir).</summary>
    [JsonIgnore]
    public IReadOnlyList<string> AvisosDelArchivo => [.. LlavesDelArchivo.Select(r => LlavesRepetidas.Aviso(Archivo ?? "caja.json", r))];

    /// <summary>Si no se puede descifrar (el archivo viene de otra PC, o de otra cuenta), la caja se vuelve a dar de alta.</summary>
    public string? Llave() => Descifrar(LlaveProtegida);

    /// <summary>La llave nueva que se estaba estrenando, si quedó a medias.</summary>
    public string? LlavePorEstrenar() => Descifrar(LlavePorEstrenarProtegida);

    /// <summary>En el perfil de la cuenta, cifrada solo para ella; en la carpeta común, para toda la PC, como antes.</summary>
    private string? Descifrar(string? protegida)
    {
        if (protegida is null)
            return null;
        try
        {
            return new CuentaDeWindows().Abrir(Convert.FromBase64String(protegida), Donde == CajaDeLaCuenta.Donde.Cuenta) is { } abierta
                ? Encoding.UTF8.GetString(abierta)
                : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private string? Cifrar(string? llave) =>
        llave is null ? null : Convert.ToBase64String(new CuentaDeWindows().Proteger(Encoding.UTF8.GetBytes(llave), Donde == CajaDeLaCuenta.Donde.Cuenta));

    public ConfiguracionCaja Guardar(ConexionCaja conexion)
    {
        var nueva = this with
        {
            Servicio = conexion.Servicio.ToString(),
            CajaId = conexion.CajaId,
            LlaveDelServicio = conexion.LlaveDelServicio,
            DireccionDeConfianza = conexion.DireccionDeConfianza?.ToString(),
            PuertoCifrado = conexion.PuertoCifrado == ConexionCaja.PuertoCifradoPorOmision ? null : conexion.PuertoCifrado,
            LlaveNueva = conexion.LlaveNueva,
            YaHabloTls = conexion.YaHabloTls,
            ComoCelular = conexion.ComoCelular,
            LlaveProtegida = Cifrar(conexion.Llave),
            LlavePorEstrenarProtegida = Cifrar(conexion.LlavePorEstrenar),
        };
        // En el perfil de la cuenta, solo lo del alta: lo demás es del instalador, en la común.
        if (Donde == CajaDeLaCuenta.Donde.Cuenta)
        {
            DeLaCuenta().GuardarEnLaCuenta(JsonSerializer.SerializeToNode(nueva, Json)!.AsObject());
            return nueva;
        }
        // En la carpeta común se escribe entero, con cada llave una vez.
        nueva = nueva with { Archivo = Guardada, LlavesDelArchivo = [] };
        nueva.Escribir();
        return nueva;
    }

    /// <summary>
    /// Las colas que vigila, desde Configuración › Impresoras e impresiones › «Colas de esta PC» (2026-12-09): la primera, la de los trámites, en
    /// <c>ColaImpresion</c>; todas, esa incluida, con su número en <c>ColasImpresion</c> (así nada depende de «la primera activa»). Se escribe
    /// entero, con cada llave una vez. Nunca en la caja de prueba: su caja.json es otro y aquí se escribiría el de la caja de verdad.
    /// </summary>
    public ConfiguracionCaja GuardarColas(IReadOnlyList<ColaVigilada> colas)
    {
        var nueva = ConColas(colas) with { Archivo = Guardada, LlavesDelArchivo = [] };
        if (Donde == CajaDeLaCuenta.Donde.Cuenta)
        {
            // En la carpeta común se queda solo lo de esta PC (sin lo del alta de la cuenta) y la marca EnUnaCuenta.
            var comun = JsonSerializer.SerializeToNode(nueva, Json)!.AsObject();
            foreach (var clave in CajaDeLaCuenta.DeLaCuenta.Where(c => c != "Servicio"))
                comun.Remove(clave);
            comun[CajaDeLaCuenta.EnUnaCuenta] = true;
            EscribirTexto(comun.ToJsonString(Json));
            return nueva;
        }
        nueva.Escribir();
        return nueva;
    }

    /// <summary>Con esas colas, sin escribirla (lo que <see cref="GuardarColas"/> escribe).</summary>
    internal ConfiguracionCaja ConColas(IReadOnlyList<ColaVigilada> colas) =>
        Prueba
            ? throw new InvalidOperationException("En la caja de prueba las colas no se cambian desde aquí.")
            : this with
            {
                ColaImpresion = colas.FirstOrDefault()?.Cola,
                ColasImpresion = colas.Count == 0 ? null : JsonSerializer.SerializeToElement(colas.Select(c => new { c.Cola, c.Impresora })),
            };

    /// <summary>Como la escribe <see cref="Guardar"/>: el texto de caja.json.</summary>
    internal string ComoTexto() => JsonSerializer.Serialize(this, Json);

    private void Escribir() => EscribirTexto(ComoTexto());

    private static void EscribirTexto(string texto)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Guardada)!);
        // Primero a un archivo aparte, hasta el disco, y después se cambia de un jalón: si se va la luz a media escritura (puede
        // pasar cuando la caja guarda sola la dirección nueva de la caja principal, en plena falla de la red), caja.json no queda
        // a medias ni en ceros.
        var nuevoArchivo = Guardada + ".nuevo";
        using (var archivo = new FileStream(nuevoArchivo, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            archivo.Write(Encoding.UTF8.GetBytes(texto));
            archivo.Flush(flushToDisk: true);
        }
        File.Move(nuevoArchivo, Guardada, overwrite: true);
    }
}

/// <summary>«Red» en caja.json.</summary>
/// <param name="DetalleWifi">
/// Que la bitácora de red anote el nombre del Wi-Fi y su señal, para diagnosticar una caída (se prende en la caja 2 cuando hace
/// falta). Apagado por omisión: en Windows 11 24H2, leerlo podría sacar la pregunta del permiso de ubicación encima de la venta.
/// </param>
public sealed record AjustesDeRed(bool DetalleWifi = false);

/// <summary>La ventana de la caja: muestra la interfaz compartida y manda el ticket a la impresora de tickets.</summary>
public partial class MainWindow : Window
{
    private readonly RegistroDiario _registro;

    /// <summary>caja.json se guarda de uno en uno: el alta y la dirección nueva de la caja principal pueden llegar a la vez.</summary>
    private readonly Lock _guardando = new();

    /// <summary>Para volver a cargar sin que la caja se quede en «Cargando…» (AlgoFallo quita antes la pantalla).</summary>
    private readonly RecargaDeLaCaja _recarga = new();

    /// <param name="configuracion">La lee App al abrir: de ella sale también la carpeta del registro.</param>
    /// <param name="registro">El de la caja (App): aquí lo usan AlgoFallo y RaizCaja, y junto a él va el del servicio de la prueba.</param>
    public MainWindow(ConfiguracionCaja configuracion, RegistroDiario registro)
    {
        InitializeComponent();
        _registro = registro;

        // La prueba con una persona real: su propio servicio en esta PC, sin alta. También trabaja sin conexión (con su
        // copia y su bandeja junto a los datos de la prueba), para probar el crédito sin conexión con «Simular sin conexión».
        var prueba = configuracion.Prueba ? ServicioDePrueba.Iniciar(configuracion, new RegistroDiario(registro.Carpeta, "servicio")) : null;
        if (prueba is not null)
        {
            Closed += (_, _) => prueba.Dispose();
            // Si no arranca, la caja lo dice al entrar (PantallaCaja); aquí queda anotado.
            _ = prueba.Listo.ContinueWith(t => registro.AnotarError("El servicio de la prueba no arrancó", t.Exception!.InnerException ?? t.Exception),
                TaskContinuationOptions.OnlyOnFaulted);
        }
        // El caja.json que se leyó y sus llaves repetidas (2026-12-09): el chip de arriba y Configuración › Acerca de.
        var archivoDeLaCaja = new ArchivoDeLaCaja(configuracion.Archivo ?? "", configuracion.LlavesDelArchivo);
        var conexion = new ConexionCaja
        {
            Servicio = new Uri(configuracion.Servicio),
            CajaId = prueba is null ? configuracion.CajaId : null,
            Llave = prueba is null ? configuracion.Llave() : null,
            LlaveDelServicio = prueba is null ? configuracion.LlaveDelServicio : null,
            // Una caja de antes (sin esto guardado): la dirección que ya tenía, la que puso el dueño.
            DireccionDeConfianza = new Uri(configuracion.DireccionDeConfianza ?? configuracion.Servicio),
            // La red cifrada (auditoría 2, 2G): la prueba habla con su servicio en esta PC, sin TLS.
            PuertoCifrado = configuracion.PuertoCifrado ?? ConexionCaja.PuertoCifradoPorOmision,
            LlaveNueva = prueba is null && configuracion.LlaveNueva,
            YaHabloTls = prueba is null && configuracion.YaHabloTls,
            LlavePorEstrenar = prueba is null ? configuracion.LlavePorEstrenar() : null,
            ComoCelular = prueba is null && configuracion.ComoCelular,
            // Una cuenta administradora con la caja todavía en la carpeta común (auditoría 2, A6-13): la franja dice que se abra desde la de la venta.
            AvisoDeLaCuenta = prueba is null ? configuracion.AvisoDeLaCuenta : null,
            PideAlta = prueba is null,
            // «Otra caja» instalada sin la IP de la caja principal se queda en localhost: sin el servicio aquí, la caja la busca en la red.
            ServicioEnEstaPc = prueba is not null || ConfiguracionCaja.HayServicioEnEstaPc,
            Listo = prueba?.Listo ?? Task.CompletedTask,
            AlGuardar = c =>
            {
                // Lo guarda el alta (en la ventana) y también la caja sola, de fondo, al encontrar la caja principal en otra IP.
                string? guardada;
                lock (_guardando)
                {
                    configuracion = configuracion.Guardar(c);
                    guardada = configuracion.Donde == CajaDeLaCuenta.Donde.Comun ? configuracion.Archivo : null;
                }
                // Se escribió entero, con cada llave una vez: el aviso de una llave repetida se quita ya, y se anota qué valor quedó.
                if (guardada is not null && archivoDeLaCaja.SeEscribioEntero(guardada) is { } escrito)
                    registro.Anotar(escrito);
                return Task.CompletedTask;
            },
        };
        // Como eleventa (2026-11-07): sin la barra de título, y desde arriba solo se minimiza; se cierra desde el corte. Antes que los
        // demás que escuchan al cerrar (el aviso de lo que falta imprimir, el del corte en eleventa).
        var ventanaDeWindows = VentanaDeWindows.Preparar(this);
        var servicios = new ServiceCollection();
        servicios.AddWpfBlazorWebView();
        servicios.AddSingleton<IVentanaDeLaCaja>(ventanaDeWindows);
        servicios.AddSingleton(registro);
        servicios.AddSingleton(_recarga);
        servicios.AddSingleton(archivoDeLaCaja);
        // Guardar un archivo (el Excel de los reportes, entrega 9, parte 2): «Guardar como» de Windows, en Documentos. Antes de la
        // interfaz: si no, la caja lo descargaría como en el navegador. Abrir uno (el Excel de los productos que se importa,
        // 2026-10-22): «Abrir» de Windows. Los dos empiezan en la carpeta del último que se guardó o se abrió: el Excel que se acaba de
        // exportar se encuentra ahí.
        var carpeta = new CarpetaDeArchivos();
        servicios.AddSingleton<IGuardarArchivo>(new GuardadoEnLaPc(new GuardarComoDeWindows(this, () => Vista.WebView?.Focus()).PreguntarAsync, carpeta, registro));
        servicios.AddSingleton<IAbrirArchivo>(new AbiertoEnLaPc(new AbrirDeWindows(this, () => Vista.WebView?.Focus()).PreguntarAsync, carpeta, registro));
        // "tcp://192.168.1.100:9100" imprime directo por la red; un nombre (como "Tickets") usa la impresora de Windows.
        var impresora = Impresoras.Crear(configuracion.Impresora, nombre => new ImpresoraWindows(nombre));
        // La copia para vender sin la caja principal y la bandeja de salida, junto a la configuración de la caja. La red de la
        // tienda en el POS: la bitácora de red junto al registro de la caja (red-caja-AAAA-MM-DD.log), el Wi-Fi y la MAC del
        // router, y el puerto de la impresora de tickets (si es WSD o por nombre, el estado de arriba lo dice).
        servicios.AgregarInterfazCaja(conexion, impresora,
            prueba is null ? configuracion.BaseLocal : Path.Combine(ServicioDePrueba.CarpetaDatos(configuracion), "caja-local.db"),
            new OpcionesRedDeLaCaja
            {
                CarpetaBitacora = registro.Carpeta,
                Impresora = configuracion.Impresora,
                Puertos = new PuertosDeImpresorasWindows(),
                Detalles = new RedDeWindows(),
                DetalleWifi = configuracion.Red?.DetalleWifi ?? false,
            });
        // Cotizar: el PDF se mide aquí, en la PC donde está; el precio lo pone la caja principal.
        servicios.AddSingleton<IMedidorPdf, MedidorPdfWindows>();
        // Y el cuadro del driver (2026-11-29): cotizar con lo que se elige en las Preferencias de impresión de Epson.
        // Las colas que vigila esta caja (2026-12-09): una sola lista que cambia desde Configuración › Impresoras e impresiones › «Colas de esta PC», sin
        // cerrar la caja. La leen el cuadro del driver, el panel de los trámites y los agentes, cada vez.
        var colasDeEstaCaja = ColasDeEstaCaja.De(configuracion.ColaImpresion, configuracion.ColasImpresion);
        _agentesDeLasColas = new AgentesDeLasColas(colasDeEstaCaja, (cola, ultimo) =>
        {
            var contingencia = _contingenciaDelAgente ?? throw new InvalidOperationException("la caja todavía no abre su venta; empieza al abrirla.");
            var agente = new AgenteImpresion(cola.Cola, trabajo =>
            {
                if (conexion.CajaId is not { } caja)
                    throw new InvalidOperationException("La caja todavía no está dada de alta.");
                contingencia.EncolarImpresion(trabajo with { CajaId = caja, AtendioId = conexion.UsuarioEnCaja });
                return Task.CompletedTask;
            }, configuracion.QuitarImpresos, _trabajosDeTramites, cola.Impresora);
            // Al registro de la caja (registros\caja-….log): ahí se ve el fin de semana si cada cola se puede medir. Lo que se repite (la
            // cola que no existe, cada 15 s) va una vez y luego contado. Lo último, también en «Colas de esta PC».
            agente.Aviso += aviso =>
            {
                System.Diagnostics.Trace.TraceInformation(aviso);
                _registro.AnotarSinRepetir("Agente de impresión", cola.Impresora is { } n ? $"{aviso} (impresora {n})" : aviso);
                ultimo(aviso);
            };
            return agente;
        });
        servicios.AddSingleton<IColasDeEstaPc>(new ColasDeEstaPcDeWindows(colasDeEstaCaja, _agentesDeLasColas, colas =>
        {
            string? guardada;
            lock (_guardando)
            {
                configuracion = configuracion.GuardarColas(colas);
                guardada = configuracion.Archivo;
            }
            if (guardada is not null && archivoDeLaCaja.SeEscribioEntero(guardada) is { } escrito)
                registro.Anotar(escrito);
        }, configuracion.Prueba, configuracion.QuitarImpresos, configuracion.Impresora));
        servicios.AddSingleton<IOpcionesDelDriver>(new OpcionesDelDriverDeWindows(this, () => colasDeEstaCaja.Colas, () => Vista.WebView?.Focus()));
        // Los trámites («Servicios», la CURP; 2026-10-31): la página oficial en su propio perfil, encima del lugar del ticket. Lo que haya
        // quedado de uno (la caja se cerró a la mitad) se borra al abrir.
        var tramites = new ArchivosDeTramites(ArchivosDeTramites.CarpetaDeLaPc);
        if (tramites.LimpiarAlArrancar() is var restos and > 0)
            registro.Anotar($"Trámites: se borró lo que quedó de {restos} {(restos == 1 ? "trámite" : "trámites")} de antes (la caja se cerró a la mitad).");
        if (tramites.Atorados is var atorados and > 0)
            registro.Anotar($"Trámites: quedó sin borrar lo de {atorados} {(atorados == 1 ? "trámite" : "trámites")} de antes (otro programa lo tiene abierto): se vuelve a intentar al terminar el siguiente trámite.");
        servicios.AddSingleton(tramites);
        // El navegador propio del panel (PR #379): su carpeta, vacía entera o entera como estaba, antes de que haya panel.
        if (CarpetaDelNavegadorDeTramites.VaciarAlArrancar(CarpetaDelNavegadorDeTramites.DeLaPc) is { } delNavegador)
            registro.Anotar(delNavegador);
        // Una CURP que quedó en el portapapeles (la caja se cerró con un trámite abierto): se quita (P2, 2026-12-08).
        if (PanelDeTramitesDeWindows.QuitarCurpQueQuedo() is { } curpQueQuedo)
            registro.Anotar(curpQueQuedo);
        // Con varias colas (2026-11-03), el trámite ofrece primero la primera (ColaImpresion si está), y en todas las copias de más salen en F2.
        var panelDeTramites = new PanelDeTramitesDeWindows(this, CapaDelTramite, () => Vista.WebView?.ZoomFactor ?? 1,
            () => Vista.WebView?.Focus(), () => [.. colasDeEstaCaja.Colas.Select(c => c.Cola)], configuracion.Impresora, registro);
        servicios.AddSingleton<IPanelDeTramites>(panelDeTramites);
        // Lo que el panel manda a imprimir: el agente de esta caja (el mismo proceso) reconoce así sus trabajos y los manda marcados.
        servicios.AddSingleton(_trabajosDeTramites);
        Closed += async (_, _) => await panelDeTramites.CerrarAsync();
        // Los tiempos de la caja en su registro (el piloto alfa, 2026-10-25: juntar datos): cada venta (del primer artículo al cobro,
        // lo que esperó a eleventa y con qué folio salió) y, cada hora y al terminar el turno, lo que tardaron los escaneos.
        servicios.AddSingleton(p => new TiemposDeLaCaja(p.GetRequiredService<RendimientoCaja>(), registro));
        // El lector de códigos por puerto COM («Lector» en caja.json; piloto alfa): cada código llega a la página como un escaneo
        // del teclado. Sin la sección, el lector solo se lee como teclado, como siempre; con ella, también. Siempre está, para que
        // Configuración › Acerca de › Lector diga los puertos de la PC.
        var (ajustesLector, problemaLector) = AjustesLector.Leer(configuracion.Lector);
        var lector = new LectorPorPuerto(ajustesLector, problemaLector, new PuertosDelSistema(), registro);
        servicios.AddSingleton(lector);
        // Se actualiza desde Configuración con los instaladores que arma GitHub: la prueba con el suyo, en silencio; la de la tienda con
        // el de siempre, con sus páginas (2026-11-28, el dueño: actualizar desde el POS, sin iniciar sesión en GitHub en la tienda).
        if (prueba is not null)
            servicios.AgregarActualizacionPrueba(new EquipoPrueba(ServicioDePrueba.CarpetaDatos(configuracion)), GitHubPrueba.RepositorioPorOmision);
        else
            servicios.AgregarActualizacionPrueba(new EquipoPrueba(ConfiguracionCaja.CarpetaDeLaCaja, enSilencio: false), GitHubPrueba.RepositorioPorOmision,
                tienda: true);
        var proveedor = servicios.BuildServiceProvider();
        Vista.Services = proveedor;
        // El panel de herramientas (2026-11-28, docs/propuestas/quitar-fondo-interfaz.md): Ctrl+Alt+H en cualquier programa, y ahí juntar
        // imágenes para Word o quitar el fondo de una foto. Sus ajustes, junto a la configuración de la caja.
        var herramientas = new HerramientasDeWindows(registro,
            prueba is null ? ConfiguracionCaja.CarpetaDeLaCaja : ServicioDePrueba.CarpetaDatos(configuracion));
        SourceInitialized += (_, _) => herramientas.Iniciar();
        Closed += (_, _) => herramientas.Dispose();
        var tiempos = proveedor.GetRequiredService<TiemposDeLaCaja>();
        tiempos.Iniciar();
        // Al cerrar la caja, lo de la hora que iba y lo del turno hasta ahora.
        Closed += (_, _) =>
        {
            tiempos.Cerrar();
            tiempos.Dispose();
        };
        Vista.BlazorWebViewInitialized += AlIniciarLaPagina;
        Vista.UrlLoading += AlCargarUnaDireccion;
        IniciarLector(lector, problemaLector);
        // Antes que el aviso del corte en eleventa: si se decide no cerrar, ese ya no sale.
        AvisarLoQueNoSeImprimio(ColaDeImpresion.De(impresora));
        if (proveedor.GetService<Contingencia>() is { } contingencia)
        {
            // Lo que el panel de los trámites mandó a imprimir se recuerda en la base local (segunda revisión de servicios/curp): el agente lo
            // reconoce aunque salga de la impresora horas después o tras reiniciar la caja. Si no se puede leer, se empieza de cero y se anota
            // (tercera revisión: la caja no abría); lo siguiente que se guarde lo reemplaza.
            var impresos = contingencia.TramitesImpresos(problema =>
                registro.Anotar($"Trámites: lo que se recordaba de lo impreso no se pudo leer ({problema}); se empieza de cero."));
            _trabajosDeTramites.Recordar(impresos, enviados => contingencia.RecordarTramitesImpresosAsync(enviados)
                .ContinueWith(t => registro.AnotarSinRepetir("Trámites: no se guardó lo que se mandó a imprimir", t.Exception!.InnerException?.GetType().Name ?? ""),
                    TaskContinuationOptions.OnlyOnFaulted));
            IniciarAgente(configuracion, conexion, contingencia);
            RecordarElCorteAlCerrar(contingencia);
            // Lo que estaba en la cola del escritor de la base local (entrega 5) queda en el disco antes de cerrar.
            Closed += (_, _) => contingencia.Cerrar();
        }
    }

    // ── Cuando algo falla: el aviso de arriba (lo pide App) ──

    private const string AlgoFallo =
        "Algo falló y quedó anotado; la caja no se cerró. Si la pantalla no responde, vuelve a cargarla y entra con tu PIN: "
        + "los tickets en espera regresan solos. Si responde, puedes terminar el ticket y seguir.";

    private const string SinRespuesta =
        "Algo falló y la pantalla dejó de responder; quedó anotado y la caja no se cerró. Vuelve a cargarla y entra con tu PIN: "
        + "los tickets en espera regresan solos. Revisa el ticket que estabas atendiendo: puede regresar sin los últimos productos.";

    private const string SinPagina =
        "La pantalla de la caja dejó de funcionar y quedó anotado. Cierra la caja y vuelve a abrirla: los tickets en espera regresan solos.";

    /// <summary>Lo que la página le dice a la ventana cuando Blazor ya no contesta (registroCaja, en index.html).</summary>
    private const string PaginaSinRespuesta = "caja:sin-respuesta";

    private DateTime _ultimaSinResponder;

    /// <summary>
    /// La página ya no contesta hasta volver a cargarla (Blazor la dio por perdida, o su proceso se cayó): el aviso ya no
    /// ofrece «Seguir», aunque después llegue otro error.
    /// </summary>
    private bool _sinRespuesta;

    /// <summary>Se cayó el navegador entero: solo queda cerrar la caja y volver a abrirla.</summary>
    private bool _sinNavegador;

    private bool _recargando;

    /// <summary>
    /// Lo pide App con cada error que nadie atrapó. Arriba, sin tapar el ticket: si la pantalla sigue respondiendo, se
    /// termina la venta antes de volver a cargar (lo que se pasó al ticket que se atiende desde que se cambió de ticket se
    /// pierde al volver a cargar).
    /// </summary>
    internal void AvisarQueAlgoFallo()
    {
        if (_sinNavegador)
            Avisar(SinPagina, volverACargar: false, seguir: false);
        else if (_sinRespuesta)
            Avisar(SinRespuesta, volverACargar: true, seguir: false);
        else
            Avisar(AlgoFallo, volverACargar: true, seguir: true);
    }

    private void Avisar(string texto, bool volverACargar, bool seguir)
    {
        TextoAviso.Text = texto;
        BotonVolverACargar.Visibility = volverACargar ? Visibility.Visible : Visibility.Collapsed;
        BotonSeguir.Visibility = seguir ? Visibility.Visible : Visibility.Collapsed;
        Aviso.Visibility = Visibility.Visible;
        // Con la página muerta, el teclado también: Enter vuelve a cargar, sin buscar el ratón.
        if (volverACargar && !seguir)
            BotonVolverACargar.Focus();
    }

    private async void AlVolverACargar(object sender, RoutedEventArgs e) => await VolverACargarAsync();

    /// <summary>
    /// Toda recarga de la página que pide la propia página (el botón de «Algo falló», «Empezar de cero» de la prueba) se detiene si hay pantalla de venta que quitar, y se repite con VolverACargarAsync. La
    /// de VolverACargarAsync ya no la encuentra (la quitó) y sigue; también la primera, cuando todavía no hay pantalla.
    /// </summary>
    private void AlCargarUnaDireccion(object? sender, UrlLoadingEventArgs e)
    {
        if (e.UrlLoadingStrategy != UrlLoadingStrategy.OpenInWebView || !_recarga.HayPantalla)
            return;
        e.UrlLoadingStrategy = UrlLoadingStrategy.CancelLoad;
        // Ya fuera del aviso de WebView2 (que la está deteniendo): quitar la pantalla le habla a la página.
        var destino = e.Url;
        _ = Dispatcher.InvokeAsync(() => VolverACargarAsync(destino));
    }

    /// <summary>
    /// Vuelve a cargar la página: la caja se arma de nuevo (con el PIN) sin cerrar la ventana ni el servicio. Antes se quita
    /// la pantalla de la página de ahora (RecargaDeLaCaja): si no, la nueva se quedaba en «Cargando…» hasta volver a cargar
    /// otra vez. Async void desde el botón: aquí se atrapa lo que pueda fallar.
    /// </summary>
    /// <param name="destino">A dónde iba la página, si lo pidió ella; si no, la misma.</param>
    private async Task VolverACargarAsync(Uri? destino = null)
    {
        if (_recargando)
            return;
        _recargando = true;
        try
        {
            if (Vista.WebView?.CoreWebView2 is not { } pagina)
                throw new InvalidOperationException("La página todavía no estaba lista.");
            Aviso.Visibility = Visibility.Collapsed;
            try
            {
                await _recarga.SoltarAsync(RecargaDeLaCaja.Espera);
            }
            catch (Exception ex)
            {
                // Lo que sea: se vuelve a cargar igual, que es el remedio. Lo peor es que haya que volver a cargar otra vez.
                _registro.AnotarError("No se quitó la pantalla antes de volver a cargar", ex);
            }
            _registro.Anotar(destino is null ? "Se vuelve a cargar la página (el aviso de arriba)." : "Se vuelve a cargar la página (lo pidió la página).");
            (_sinRespuesta, _ultimaSinResponder) = (false, default);
            if (destino is null)
                pagina.Reload();
            else
                pagina.Navigate(destino.AbsoluteUri);
            // Lo que haya avisado App mientras se quitaba la pantalla ya no aplica: la página es otra.
            Aviso.Visibility = Visibility.Collapsed;
            Vista.WebView.Focus();
        }
        catch (Exception ex) when (ex is InvalidOperationException or COMException)
        {
            _registro.AnotarError("No se pudo volver a cargar", ex);
            // Sin el navegador (COMException) ya no hay qué volver a cargar, aunque lleguen otros errores.
            _sinNavegador = ex is COMException;
            Avisar(SinPagina, volverACargar: false, seguir: false);
        }
        finally
        {
            _recargando = false;
        }
    }

    /// <summary>La pantalla responde: se quita el aviso y el teclado vuelve a la caja (al escáner).</summary>
    private void AlSeguir(object sender, RoutedEventArgs e)
    {
        Aviso.Visibility = Visibility.Collapsed;
        Vista.WebView?.Focus();
    }

    private void AlIniciarLaPagina(object? sender, BlazorWebViewInitializedEventArgs e)
    {
        _registro.Anotar($"La página corre en WebView2 {e.WebView.CoreWebView2.Environment.BrowserVersionString}.");
        // Sin las teclas del navegador: Ctrl+R (junto a Ctrl+E) se llevaba el ticket y Ctrl+F (junto a Ctrl+D) se quedaba con el lector de
        // teclado. Las de caja.js son de la página y siguen igual; copiar y pegar también.
        e.WebView.CoreWebView2.Settings.AreBrowserAcceleratorKeysEnabled = false;
        e.WebView.CoreWebView2.ProcessFailed += AlFallarLaPagina;
        e.WebView.CoreWebView2.WebMessageReceived += AlRecibirDeLaPagina;
        // El teclado a la página desde que abre la caja: en «¿Quién atiende?» la letra y el PIN se teclean sin tocar antes la
        // pantalla (entrega 6).
        e.WebView.Focus();
    }

    /// <summary>
    /// Lo que dice la página por su cuenta (Blazor usa el mismo canal con sus propios mensajes, que aquí no se tocan): que
    /// ya no responde, cuando Blazor saca su aviso. Desde ahí no le contesta a nadie: solo queda volver a cargar.
    /// </summary>
    private void AlRecibirDeLaPagina(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        string? mensaje;
        try
        {
            mensaje = e.TryGetWebMessageAsString();
        }
        catch (ArgumentException)
        {
            return;
        }
        if (mensaje != PaginaSinRespuesta || _sinRespuesta)
            return;
        _registro.Anotar("La página dejó de responder (el aviso de Blazor): hay que volver a cargarla.");
        _sinRespuesta = true;
        AvisarQueAlgoFallo();
    }

    /// <summary>
    /// La página (WebView2) también puede caerse o colgarse sin pasar por .NET: la pantalla se queda en blanco o sin
    /// responder. Se anota y se avisa igual; si se cayó el navegador entero, ya no hay qué volver a cargar.
    /// </summary>
    private void AlFallarLaPagina(object? sender, CoreWebView2ProcessFailedEventArgs e)
    {
        // Colgada, WebView2 avisa cada pocos segundos hasta que vuelve a responder: se anota una vez cada medio minuto.
        if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.RenderProcessUnresponsive)
        {
            if (DateTime.UtcNow - _ultimaSinResponder < TimeSpan.FromSeconds(30))
                return;
            _ultimaSinResponder = DateTime.UtcNow;
        }
        _registro.Anotar($"Falló un proceso de la página: {e.ProcessFailedKind} ({e.Reason}, código {e.ExitCode}, {e.ProcessDescription}).");
        switch (e.ProcessFailedKind)
        {
            case CoreWebView2ProcessFailedKind.BrowserProcessExited:
                _sinNavegador = true;
                AvisarQueAlgoFallo();
                break;
            case CoreWebView2ProcessFailedKind.RenderProcessExited:
                // La página se fue con su proceso: ya no hay qué seguir.
                _sinRespuesta = true;
                AvisarQueAlgoFallo();
                break;
            case CoreWebView2ProcessFailedKind.RenderProcessUnresponsive:
                // Colgada puede volver a responder: se puede seguir.
                AvisarQueAlgoFallo();
                break;
            // Los demás (la tarjeta de video, los de apoyo) WebView2 los vuelve a levantar solo: basta con anotarlo.
        }
    }

    /// <summary>
    /// El piloto con eleventa (decisión del dueño, 2026-10-12): al cerrar la ventana, la caja recuerda que el corte se hace
    /// en eleventa. Solo avisa: con «Aceptar» la ventana se cierra como siempre (el aviso no cambia qué se guarda ni cómo).
    /// Lo sabe por la contingencia, también sin conexión. Al apagar Windows no sale (WPF no pasa por Closing). Solo para
    /// convivir con eleventa: se quita al dejarlo.
    /// </summary>
    private void RecordarElCorteAlCerrar(Contingencia contingencia) =>
        Closing += (_, e) =>
        {
            // Si ya se decidió no cerrar (quedaba algo por imprimir), no hace falta recordarlo.
            if (!e.Cancel && contingencia.CorteEnEleventa)
                MessageBox.Show(this, PilotoConEleventa.CorteAlCerrar(contingencia.FaltanEnEleventa), Title, MessageBoxButton.OK,
                    contingencia.FaltanEnEleventa > 0 ? MessageBoxImage.Warning : MessageBoxImage.Information);
        };

    /// <summary>
    /// La cola de la impresora de tickets (entrega 5, parte 3): lo que se imprime no detiene la pantalla, así que al cerrar la
    /// caja puede quedar algo sin imprimir (no salió, o espera a la impresora). Nada se pierde sin decirlo: se pregunta antes
    /// de cerrar, con lo que es, y si se cierra igual queda anotado en el registro del día. No se guarda para imprimirlo al
    /// abrir otra vez (saldría tarde, sin que nadie lo espere): lo que dice ya quedó guardado y se puede volver a imprimir.
    /// </summary>
    private void AvisarLoQueNoSeImprimio(ColaDeImpresion cola)
    {
        Closing += (_, e) =>
        {
            // Cerrándose por un error, Windows no deja detenerlo: no se pregunta (queda anotado al cerrarse).
            if (e.Cancel || Application.Current is App { SeCierraPorUnError: true } || cola.Pendientes is not { Count: > 0 } pendientes)
                return;
            var motivo = cola.Problema is { Estado: EstadoImpresion.NoSalio, Motivo: { } m } ? $" ({m.TrimEnd('.')})" : "";
            var respuesta = MessageBox.Show(this,
                $"Falta imprimir {string.Join(", ", pendientes.Select(t => $"«{t.Titulo}»"))}{motivo}.\n\n"
                + "Si cierras la caja, no sale: lo que dice ya quedó guardado y se puede volver a imprimir. ¿Cerrar de todos modos?",
                Title, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
            if (respuesta != MessageBoxResult.Yes)
                e.Cancel = true;
        };
        Closed += (_, _) =>
        {
            foreach (var trabajo in cola.Pendientes)
                _registro.Anotar($"Se cerró la caja sin imprimir «{trabajo.Titulo}»{(trabajo.Motivo is { } motivo ? $": {motivo}" : ".")}");
        };
    }

    // ── El lector de códigos por puerto COM (piloto alfa, 2026-10-25) ──

    /// <summary>
    /// En la caja 2 el lector está configurado como puerto COM, como en eleventa: <see cref="LectorPorPuerto"/> lo lee en su hilo y
    /// <see cref="EntregaDelLector"/> le da cada código a la página (caja.js, escaneoExterno), uno tras otro, desde el hilo de la
    /// ventana. Lo que se lee con la ventana detrás de otra (eleventa al frente, un aviso) no se usa: con el lector como teclado,
    /// tampoco le llegaría (cuenta la ventana al frente cuando se leyó: Activated y Deactivated se lo dicen al lector). Un problema
    /// con el puerto no detiene nada: lo dice el chip de arriba y se vuelve a intentar solo.
    /// </summary>
    private void IniciarLector(LectorPorPuerto lector, string? problema)
    {
        if (problema is not null)
            _registro.Anotar($"Lector por puerto: {problema}");
        var entrega = new EntregaDelLector(lector, EntregarEnLaPaginaAsync, _registro);
        Loaded += (_, _) =>
        {
            entrega.Iniciar();
            lector.AlFrente(IsActive);
            lector.Iniciar();
        };
        // Lo que se lee mientras la caja no está al frente no se usa; con «SoloAlFrente», además, el puerto se suelta (para eleventa).
        Activated += (_, _) => lector.AlFrente(true);
        Deactivated += (_, _) => lector.AlFrente(false);
        Closed += async (_, _) =>
        {
            await lector.DisposeAsync();
            await entrega.DisposeAsync();
        };
    }

    /// <summary>
    /// Un código del lector por puerto, a la página: caja.js lo pone donde está el cursor como una ráfaga del lector reconocida, le
    /// dice a la venta que lo recibió (con su número) y contesta qué hizo («captura», «cobro», «sin-lugar:Motivo»…). Sin la página, o
    /// sin caja.js (la entrada), «sin-caja».
    /// </summary>
    private async Task<string?> EntregarEnLaPaginaAsync(string codigo, long id)
    {
        if (Vista.WebView?.CoreWebView2 is not { } pagina)
            return "sin-caja";
        var resultado = await pagina.ExecuteScriptAsync(
            $"globalThis.cajaLector ? globalThis.cajaLector.escaneoExterno({JsonSerializer.Serialize(codigo)}, {id}) : 'sin-caja'");
        return JsonSerializer.Deserialize<string?>(resultado);
    }

    /// <summary>
    /// Un agente por cola que vigila esta PC (2026-11-03: varias, cada una de su impresora); desde «Colas de esta PC» (2026-12-09) cambian sin
    /// cerrar la caja.
    /// </summary>
    private AgentesDeLasColas? _agentesDeLasColas;

    /// <summary>La venta sin conexión, a donde el agente manda lo medido; los agentes arrancan cuando ya está.</summary>
    private Contingencia? _contingenciaDelAgente;

    /// <summary>Lo que el panel de los trámites mandó a imprimir (2026-10-31): lo comparten el trámite y el agente de impresión.</summary>
    private readonly TrabajosDeTramites _trabajosDeTramites = new();

    /// <summary>
    /// Si esta PC imprime a una impresora de inyección, mide cada impresión de cada cola que vigila (ColaImpresion y ColasImpresion de
    /// caja.json) y la manda a la caja principal con el número de su impresora (con la bandeja: sin conexión, sube cuando vuelva). Queda a
    /// nombre de quien atiende la caja.
    /// </summary>
    private void IniciarAgente(ConfiguracionCaja configuracion, ConexionCaja conexion, Contingencia contingencia)
    {
        foreach (var aviso in ColasDeLaCaja.Leer(configuracion.ColaImpresion, configuracion.ColasImpresion).Avisos)
            _registro.AnotarSinRepetir("Agente de impresión", aviso);
        _contingenciaDelAgente = contingencia;
        _ = _agentesDeLasColas!.AjustarAsync().ContinueWith(t =>
        {
            foreach (var problema in t.Result)
                _registro.AnotarSinRepetir("Agente de impresión", problema);
        }, TaskContinuationOptions.OnlyOnRanToCompletion);
        // Al cerrar la caja, los agentes de ese momento (C5).
        Closed += async (_, _) => await _agentesDeLasColas!.DisposeAsync();
    }
}
