using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.JSInterop;
using PapeleriaPos.Impresion;

namespace PapeleriaPos.Interfaz;

/// <summary>El JavaScript de la caja (wwwroot/caja.js): teclas de función, foco y lo que recuerda el celular.</summary>
public sealed class ModuloCaja(IJSRuntime js) : IAsyncDisposable
{
    private Task<IJSObjectReference>? _modulo;

    private Task<IJSObjectReference> Modulo => _modulo ??= js.InvokeAsync<IJSObjectReference>("import", "./_content/PapeleriaPos.Interfaz/caja.js").AsTask();

    public async Task RegistrarTeclasAsync<T>(DotNetObjectReference<T> pantalla) where T : class =>
        await (await Modulo).InvokeVoidAsync("registrar", pantalla);

    /// <summary>La pantalla de venta se va, y sus ventanas y su página con ella.</summary>
    public async Task QuitarTeclasAsync()
    {
        _deLaVenta = default;
        await (await Modulo).InvokeVoidAsync("quitar");
    }

    /// <summary>
    /// Se ve una página (Productos, Inventario o Clientes, entrega 8) en lugar de la venta: caja.js deja las flechas, Enter y
    /// lo que se escribe a la página, y lo que se escribe fuera de un campo (también el lector) va a su búsqueda. Esc, las F y
    /// las Ctrl de la caja van a la pantalla, que decide.
    /// </summary>
    public async Task PaginaAbiertaAsync(bool abierta) => await (await Modulo).InvokeVoidAsync("paginaAbierta", abierta);

    /// <summary>
    /// El mostrador (Ctrl+M, entrega 13) está abierto con el cursor en el cuadro de captura: caja.js le pasa a la venta las
    /// flechas, Tab y el Enter del cuadro (<c>EnMostrador</c>), y lo escrito ahí es la cantidad. Con la franja de la prueba
    /// encima, no (caja.js lo revisa con el panel).
    /// </summary>
    public async Task MostradorAbiertoAsync(bool abierto) => await (await Modulo).InvokeVoidAsync("mostradorAbierto", abierto);

    /// <summary>Lo último que dijo la pantalla de venta de sus ventanas.</summary>
    private (bool Abierta, bool EnPanel, bool Varios) _deLaVenta;

    /// <summary>Si la franja de la prueba tiene algo encima de la venta (<see cref="VentanaDeLaFranjaAsync"/>).</summary>
    private bool _deLaFranja;

    /// <summary>
    /// La franja de la prueba tiene algo encima (la guía, sus avisos o el cursor en su nota): mientras, Esc no toca la página
    /// de abajo (entrega 8). Si no, Esc en la guía cerraba sin que se viera lo abierto en la página (la ficha de un producto,
    /// una tarea) o regresaba a la venta.
    /// </summary>
    public bool FranjaEncima => _deLaFranja;

    /// <summary>
    /// Alt+E (terminar el puente, sección 6): la franja del «Interruptor con eleventa» de la pantalla abierta lo atiende (prender o apagar).
    /// Vacío, no hay franja. La pone y la quita la franja.
    /// </summary>
    public Func<Task>? AltE { get; set; }

    /// <summary>
    /// Con una ventana abierta, caja.js solo atrapa las teclas que no escriben en sus campos. <paramref name="enPanel"/>: es
    /// un panel a la derecha (el ticket y la barra de teclas a la vista), y también Ins y Ctrl+Q son de la venta.
    /// <paramref name="varios"/>: es el de Ins («Varios», como en eleventa), con el cursor en el cuadro de captura, y su Enter
    /// va a la venta (<c>EnVarios</c>). Van juntos en una sola llamada: ningún Enter del lector cae entre uno y otro.
    /// </summary>
    public async Task VentanaAbiertaAsync(bool abierta, bool enPanel = false, bool varios = false)
    {
        _deLaVenta = (abierta, enPanel, varios);
        await MandarVentanaAsync();
    }

    /// <summary>
    /// La franja de la prueba con algo encima de la venta (la guía, sus avisos, el cuadro de la nota de la tarea): mientras,
    /// caja.js lo trata como una ventana, y la venta de atrás no se queda con las teclas que se escriben ahí. Al quitarlo
    /// vuelve lo que dijo la pantalla de venta, que puede tener un panel abierto: la franja se puede tocar con un panel a la
    /// vista. Antes la franja mandaba «sin ventana» al cerrar la guía, y con el panel abierto caja.js
    /// mandaba a la venta, como teclas del ticket, Supr en un campo vacío del panel o las flechas fuera de sus campos.
    /// </summary>
    public async Task VentanaDeLaFranjaAsync(bool abierta)
    {
        _deLaFranja = abierta;
        await MandarVentanaAsync();
    }

    private async Task MandarVentanaAsync() =>
        await (await Modulo).InvokeVoidAsync("ventanaAbierta", _deLaFranja || _deLaVenta.Abierta, !_deLaFranja && _deLaVenta.EnPanel,
            !_deLaFranja && _deLaVenta.Varios);

    /// <summary>
    /// Ya se dibujó lo de esos escaneos (entrega 5): con la hora de su Enter (el reloj de la página), caja.js mide en el
    /// siguiente cuadro cuánto tardaron en verse y se lo dice a la pantalla (<c>Pintados</c>), de a varios.
    /// </summary>
    public async Task PintadoAsync(IReadOnlyList<double> horas)
    {
        try
        {
            await (await Modulo).InvokeVoidAsync("pintado", horas);
        }
        catch (Exception ex) when (ex is JSDisconnectedException or JSException or TaskCanceledException or InvalidOperationException)
        {
            // Sin la página (se está volviendo a cargar), esos no se miden: no es un error de la venta.
        }
    }

    /// <summary>Lo escrito en el cuadro de captura de la venta (no está enlazado: lo maneja caja.js); nada si está vacío.</summary>
    public async Task<string?> LeerCapturaAsync() => await (await Modulo).InvokeAsync<string?>("leerCaptura");

    /// <summary>Vacía el cuadro de captura de la venta (no está enlazado: lo maneja caja.js).</summary>
    public async Task LimpiarCapturaAsync() => await (await Modulo).InvokeVoidAsync("limpiarCaptura");

    /// <summary>Deja un texto en el cuadro de captura de la venta, con el cursor al final («/» para las acciones).</summary>
    public async Task EscribirCapturaAsync(string texto) => await (await Modulo).InvokeVoidAsync("escribirCaptura", texto);

    /// <summary>
    /// Lo que la venta no tomó regresa al cuadro de captura, seleccionado, solo si el cuadro está vacío (revisión de la coma: lo
    /// que el lector ya va tecleando no se pisa ni se le pega). Devuelve si lo puso.
    /// </summary>
    public async Task<bool> RegresarACapturaAsync(string texto) => await (await Modulo).InvokeAsync<bool>("regresarACaptura", texto);

    /// <summary>El aviso del lector por puerto, arriba al centro, un momento, sin tomar el cursor (el que caja.js da por su cuenta).</summary>
    public async Task AvisarDelLectorAsync(string texto) => await (await Modulo).InvokeVoidAsync("avisarDelLector", texto);

    /// <summary>
    /// La página oficial de un trámite (2026-10-31) va encima de <paramref name="selector"/>, el hueco que la venta deja en el lugar del
    /// ticket: caja.js le dice a la venta dónde está y cuánto mide cada vez que cambia (<c>LugarDelTramite</c>).
    /// </summary>
    public async Task ObservarLugarAsync(string selector) => await (await Modulo).InvokeVoidAsync("observarLugar", selector);

    public async Task DejarDeObservarLugarAsync() => await (await Modulo).InvokeVoidAsync("dejarDeObservarLugar");

    /// <summary>Un clic en un elemento, como el selector de archivos de Ctrl+Q.</summary>
    public async Task ClicAsync(string selector) => await (await Modulo).InvokeVoidAsync("clic", selector);

    /// <summary>Al cerrar el menú del «!» con el teclado: el cursor regresa a donde estaba antes de Alt+A (o al «!»).</summary>
    public async Task RegresarDeLosAvisosAsync() => await (await Modulo).InvokeVoidAsync("regresarDeLosAvisos");

    public async Task EnfocarAsync(string selector) => await (await Modulo).InvokeVoidAsync("enfocar", selector);

    /// <summary>
    /// El PIN de quien entró está a la vista (<c>PinDeQuienEntro</c>, auditoría 2, 2G): mientras, caja.js atiende todas las teclas en ese
    /// recuadro y ninguna llega a lo de abajo; lo que teclea el lector en el PIN no se manda, y Enter en un campo va a <c>Enter</c>.
    /// </summary>
    public async Task PinAbiertoAsync<T>(string selector, DotNetObjectReference<T> pin) where T : class =>
        await (await Modulo).InvokeVoidAsync("pinAbierto", selector, pin);

    public async Task PinCerradoAsync(string selector) => await (await Modulo).InvokeVoidAsync("pinCerrado", selector);

    /// <summary>
    /// El cursor a ese campo solo si se perdió (quedó en la página, sin campo): al mover un renglón se pierde; si se hizo clic en otro lado, no
    /// se lo lleva (las curvas del margen, 2026-11-22).
    /// </summary>
    public async Task SeguirAAsync(string selector) => await (await Modulo).InvokeVoidAsync("seguirA", selector);

    public async Task MostrarAsync(string selector, bool iluminar = false) => await (await Modulo).InvokeVoidAsync("mostrar", selector, iluminar);

    /// <summary>Lleva a una parte de la página y la deja arriba (Configuración › Impresoras e impresiones › Costos).</summary>
    public async Task IrAAsync(string selector) => await (await Modulo).InvokeVoidAsync("irA", selector);

    public async Task CopiarAsync(string texto) => await (await Modulo).InvokeVoidAsync("copiar", texto);

    /// <summary>Pone una página en un marco (la hoja de etiquetas) y espera a que cargue.</summary>
    public async Task MostrarEnMarcoAsync(string selector, string html) => await (await Modulo).InvokeVoidAsync("mostrarEnMarco", selector, html);

    /// <summary>Abre el diálogo de impresión solo con lo que hay en el marco.</summary>
    public async Task ImprimirMarcoAsync(string selector) => await (await Modulo).InvokeVoidAsync("imprimirMarco", selector);

    /// <summary>
    /// La foto de un producto en su ficha (entrega 13, parte 2): Ctrl+V con el cursor en ese cuadro le pasa la imagen pegada,
    /// ya achicada, a <paramref name="ficha"/> (su <c>ImagenPegada</c>).
    /// </summary>
    public async Task PegarImagenAsync<T>(string selector, DotNetObjectReference<T> ficha) where T : class =>
        await (await Modulo).InvokeVoidAsync("pegarImagen", selector, ficha);

    /// <summary>
    /// Los campos de números de una página (<c>data-rafaga</c>: «Cuántos llegaron» y el costo de «Agregar inventario», revisión
    /// del PR #138): lo que el lector escanea ahí no se queda como número. caja.js lo reconoce por su ritmo, como en el cobro,
    /// deja el campo como estaba, no deja pasar su Enter y le pasa el código a <paramref name="pagina"/> (su <c>RafagaEnCampo</c>).
    /// Vacío: ya no hay a quién (la página se fue).
    /// </summary>
    public async Task RafagasAsync<T>(DotNetObjectReference<T>? pagina) where T : class =>
        await (await Modulo).InvokeVoidAsync("rafagasDe", pagina);

    /// <summary>
    /// Descarga un archivo en la caja del navegador (el Excel de un reporte, entrega 9, parte 2), por un flujo: no viaja como texto
    /// en un solo mensaje. En la ventana de Windows no se usa: ahí se guarda con «Guardar como» (<see cref="GuardadoEnLaPc"/>).
    /// </summary>
    public async Task DescargarAsync(string nombre, string tipo, byte[] datos)
    {
        using var flujo = new DotNetStreamReference(new MemoryStream(datos));
        await (await Modulo).InvokeVoidAsync("descargar", nombre, tipo, flujo);
    }

    /// <summary>Guarda en el navegador (vacío: lo borra).</summary>
    public async Task GuardarAsync(string clave, string? valor) => await (await Modulo).InvokeVoidAsync("guardar", clave, valor);

    public async Task<string?> LeerAsync(string clave) => await (await Modulo).InvokeAsync<string?>("leer", clave);

    public async ValueTask DisposeAsync()
    {
        if (_modulo is { IsCompletedSuccessfully: true })
        {
            try
            {
                await (await _modulo).DisposeAsync();
            }
            catch (JSDisconnectedException)
            {
                // El navegador ya se cerró.
            }
        }
    }
}

public static class RegistroInterfaz
{
    /// <summary>
    /// Lo que necesita la interfaz de la caja; cada anfitrión (ventana de Windows o navegador) pone su conexión e impresora.
    /// Con <paramref name="baseLocal"/> (la ventana de Windows), la caja sigue vendiendo si la caja principal no contesta.
    /// </summary>
    /// <param name="red">
    /// La red de la tienda en el POS (la ventana de Windows): la carpeta de la bitácora de red, la impresora de tickets como está en
    /// caja.json y lo que solo sabe Windows. Sin esto, sin bitácora de red ni volver a buscar a la caja principal.
    /// </param>
    public static IServiceCollection AgregarInterfazCaja(this IServiceCollection servicios, ConexionCaja conexion, IImpresora impresora, string? baseLocal = null,
        OpcionesRedDeLaCaja? red = null)
    {
        // La red con la caja principal (entrega 5, parte 2): un cliente para lo que espera el cajero, con un plazo por operación
        // (lo de la venta, 800 ms leer y 2.5 s cobrar; lo de atrás, hasta 15 s), y otro para lo de fondo (el latido, el aviso
        // por SSE, la copia, la bandeja). Con keepalive de TCP: una conexión medio muerta tras reconectarse el Wi-Fi se nota en
        // segundos. Si la caja principal está apagada, conectar falla en 2 s. A otra PC, por TLS con la llave del servicio fijada (2G).
        var redCaja = RedCaja.Crear(conexion);
        servicios.AddSingleton(redCaja);
        // Lo que mide la caja de su rendimiento (entrega 5): los escaneos y lo que tarda, para el vigía de la pantalla.
        var rendimiento = new RendimientoCaja();
        servicios.AddSingleton(rendimiento);
        // La red de la tienda en el POS: la bitácora de red y su vigía, volver a encontrar a la caja principal si le cambió la IP
        // (solo con la contingencia, que es la que late) y los avisos de lo configurado por nombre o con WSD.
        // Sin la contingencia (el navegador) no hay latido: solo los avisos de la impresora de tickets.
        var opcionesDeRed = baseLocal is null && red is not null ? new OpcionesRedDeLaCaja { Impresora = red.Impresora, Puertos = red.Puertos } : red;
        var redDeLaCaja = RedDeLaCaja.Crear(conexion, opcionesDeRed);
        servicios.AddSingleton(redDeLaCaja);
        Contingencia? contingencia = null;
        AlmacenLocal? almacen = null;
        if (baseLocal is not null)
        {
            almacen = new AlmacenLocal(baseLocal);
            almacen.EscrituraLarga += (que, tardo) => rendimiento.Actividad($"la base de la caja ({que})", tardo);
            // Buena, lenta o caída según lo que tarda el latido (con histéresis); en lenta, como sin conexión. La caja con el
            // servicio en la misma PC no tiene red de por medio: solo si contesta o no.
            contingencia = new Contingencia(almacen, redCaja.Fondo, conexion, rendimiento: rendimiento,
                reglas: conexion.Servicio.IsLoopback ? ReglasDeLaRed.MismaPc : ReglasDeLaRed.DeLaTienda, redDeLaCaja: redDeLaCaja);
            servicios.AddSingleton(contingencia);
            contingencia.Iniciar();
        }
        servicios.AddSingleton(conexion);
        // Los tickets que mandan los celulares: la venta abierta los recoge por la red de fondo (docs/celular-como-caja.md).
        // Y por ahí mismo la ventana pregunta qué imprimir de lo que cobró el celular, y dice qué impresora de tickets tiene (paso 11).
        servicios.AddSingleton(new CanalDelCelular(redCaja.Fondo, conexion, red?.Impresora));
        // Los conteos que mandan los celulares: la venta pregunta por ellos para su aviso y su chip (docs/celular-como-caja.md).
        servicios.AddSingleton(new ConteosDelCelularEnLaVenta(redCaja.Fondo, conexion));
        // «Terminar la instalación» (2026-10-31): lo que ya se probó en esta caja, en su base local (sin ella, mientras corra).
        servicios.AddSingleton(new InstalacionDeLaCaja(almacen));
        // Prender el interruptor con eleventa espera una lectura completa de eleventa: va por la red de fondo, sin el tope de lo interactivo.
        servicios.AddScoped(_ => new ClienteCaja(redCaja.Interactivo, conexion, contingencia, redCaja.Descargas, largas: redCaja.Fondo)
        {
            PlazoLectura = Transporte.PlazoLectura,
            PlazoEscritura = Transporte.PlazoEscritura,
        });
        // Solo del piloto con eleventa: lo que la caja 2 le pide al puente (se quita al dejarlo). Por el cliente de lo que
        // espera el cajero, con su tope (RedCaja.TopeInteractivo), sin los plazos cortos de la venta: nada de esto se hace sin
        // conexión. Con la sesión de quien entró, la de su ClienteCaja (revisión del #365).
        servicios.AddScoped(sp => new ClientePuente(redCaja.Interactivo, conexion, sp.GetRequiredService<ClienteCaja>().Sesion));
        servicios.AddSingleton(impresora);
        servicios.AddScoped<ModuloCaja>();
        // Guardar un archivo (el Excel de los reportes, entrega 9, parte 2): la ventana de Windows ya puso su «Guardar como»; si
        // no, es la caja del navegador, y se descarga.
        servicios.TryAddScoped<IGuardarArchivo, DescargaDelNavegador>();
        return servicios;
    }
}
