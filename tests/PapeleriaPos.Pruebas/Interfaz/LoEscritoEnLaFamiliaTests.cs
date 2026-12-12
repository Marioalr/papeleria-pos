using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Ventas;
using PapeleriaPos.Pruebas.Servicio;

namespace PapeleriaPos.Pruebas.Interfaz;

/// <summary>
/// En el renglón de una familia, Enter agrega lo que se escribió, no el más vendido (el dueño, al probar la caja 2 con la base
/// real, 2026-11-07: «el renglón junta varios y Enter agrega el más vendido, no el que escribí»). Con unos encajes como los
/// nombra eleventa, que se venden por metro: «encaje 1» también encuentra el 1.5 y el 12.0, y el 1.5 es el que más se vende.
/// La base de prueba no trae encajes: con «encaje colores» solo salen estos, y su renglón dice «3 tamaños».
/// </summary>
public sealed class LoEscritoEnLaFamiliaTests : IAsyncLifetime
{
    private readonly string _baseLocal = Path.Combine(Path.GetTempPath(), $"caja-familia-{Guid.NewGuid():N}.db");

    /// <summary>
    /// Lo que ya se buscó en esta prueba, con la clave de «lo elegido antes» (<see cref="IndiceDeBusqueda.Clave"/>, sin la cantidad, como
    /// <c>_textoBuscado</c>). Elegir algo de la lista lo aprende la caja (sin esperarlo: <c>RegistrarBusquedaAsync</c>) y la siguiente
    /// búsqueda con ese mismo texto lo pone primero y cambia lo que agrega Enter en una familia. Si la prueba repitiera el texto, su
    /// resultado dependería de si eso ya llegó (#378, 2026-12-08: en el CI llegó y el tul salió antes que la cinta). Por eso cada búsqueda
    /// de una prueba lleva su propio texto, y repetir uno truena siempre, haya llegado o no. xUnit arma una instancia por prueba.
    /// </summary>
    private readonly HashSet<string> _buscados = [];

    /// <summary>Lo escrito como búsqueda: truena si su clave ya se buscó en esta prueba.</summary>
    private string Nueva(string texto)
    {
        var sinCantidad = texto.IndexOf('*') is var asterisco and > 0 ? texto[(asterisco + 1)..] : texto;
        var clave = IndiceDeBusqueda.Clave(sinCantidad);
        Assert.True(_buscados.Add(clave), $"«{texto}» ya se buscó en esta prueba (clave «{clave}»): usa otro texto.");
        return texto;
    }
    private ServicioDePrueba _servicio = null!;

    /// <summary>Los tres encajes, nombrados como en eleventa, con un código cada uno.</summary>
    private static readonly (string Nombre, string Codigo)[] Encajes =
    [
        ("Encaje 1.0 V Colores X Metro", "9900000011001"), ("Encaje 1.5 V/Colores X Metro", "9900000011002"),
        ("Encaje 12.0 V Colores X Metro", "9900000011003"),
        // Para las flechas: con «colores metro» salen arriba y abajo de los encajes (la cinta también se vendió, y por su nombre va antes; el tul, después).
        (Cinta, "9900000011004"), (Tul, "9900000011005"),
    ];

    private const string Cinta = "Cinta Roja Colores X Metro";
    private const string Tul = "Tul Blanco Colores X Metro";

    private const string ElDe1 = "Encaje 1.0 V Colores X Metro";
    private const string ElMasVendido = "Encaje 1.5 V/Colores X Metro";

    /// <summary>Uno propio: los encajes y su venta no se cruzan con las demás pruebas.</summary>
    public async Task InitializeAsync()
    {
        _servicio = await ServicioDePrueba.CrearAsync();
        var http = _servicio.Fabrica.CreateClient();
        var caja = (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.First();
        var encargado = await Leer<SesionDto>(await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("encargado", "2222")));
        var opciones = (await http.GetFromJsonAsync<OpcionesCatalogoDto>("api/catalogo/opciones"))!;
        var variantes = new Dictionary<string, VarianteFichaDto>();
        foreach (var (nombre, codigo) in Encajes)
        {
            var ficha = await Leer<FichaProductoDto>(await http.PostAsJsonAsync("api/catalogo/productos", new SolicitudGuardarProducto(encargado.UsuarioId,
                caja.SucursalId, new FichaProductoDto(null, nombre, opciones.Departamentos[0].Id, null, TipoProducto.Mercancia, Impuesto.Iva16, null, true, false,
                [
                    new VarianteFichaDto(null, "", UnidadBase.Metro, true, [new PresentacionFichaDto(null, "Metro", 1000, true, [new CodigoFichaDto(codigo)])],
                        [new PrecioFichaDto(null, 1000, 800)]),
                ]))));
            variantes[nombre] = ficha.Variantes[0];
        }
        // El 1.5 es el más vendido: 2 metros.
        var cajero = await Leer<SesionDto>(await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("cajero", "1111")));
        var respuesta = await http.GetAsync($"api/cajas/{caja.Id}/turno");
        var turno = respuesta.StatusCode == HttpStatusCode.NoContent
            ? await Leer<TurnoDto>(await http.PostAsJsonAsync("api/turnos", new SolicitudTurno(caja.Id, cajero.UsuarioId, 50000)))
            : await Leer<TurnoDto>(respuesta);
        var masVendido = variantes[ElMasVendido];
        var cinta = variantes[Cinta];
        await Leer<TicketDto>(await http.PostAsJsonAsync("api/ventas", new SolicitudCobro(caja.Id, turno.Id, cajero.UsuarioId,
            [new LineaSolicitada(masVendido.Id!.Value, masVendido.Presentaciones[0].Id!.Value, 2000),
                new LineaSolicitada(cinta.Id!.Value, cinta.Presentaciones[0].Id!.Value, 5000)], [new CobroSolicitado(FormaPago.Efectivo, 7000)])));
        // Lo vendido se cuenta una vez al día; aquí, como si fuera otro día.
        _servicio.Fabrica.Services.GetRequiredService<PapeleriaPos.Servicio.CatalogoEnMemoria>().Invalidar();
        await _servicio.CatalogoAlDiaAsync();
    }

    public async Task DisposeAsync()
    {
        await _servicio.DisposeAsync();
        ArchivosDePrueba.BorrarBase(_baseLocal);
    }

    private static async Task<T> Leer<T>(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        return (await r.Content.ReadFromJsonAsync<T>())!;
    }

    /// <summary>Lo que dice abajo el renglón de estos encajes.</summary>
    private static async Task<string> SubDelRenglonAsync(VentaConCopia v) =>
        PantallaSinNavegador.Limpio((await v.Pantalla.ElementoAsync(e => e.Clase == "vn-res-sub" && e.Texto.Contains("3 tamaños"), "el renglón de los encajes")).Texto);

    [Fact]
    public async Task Enter_en_el_renglon_de_la_familia_agrega_lo_escrito_con_sus_metros()
    {
        await using var v = await VentaConCopia.AbrirAsync(_servicio, _baseLocal);
        // Sin decir la medida: el más vendido, como antes.
        await v.Pantalla.Dispatcher.InvokeAsync(() => v.Venta.Escribiendo("encaje colores"));
        Assert.Equal("3 tamaños · Enter agrega 1.5, el más vendido", await SubDelRenglonAsync(v));
        // Con la medida, esa; la cantidad en metros va antes del asterisco, como «0.8*cop» con un código.
        await v.Pantalla.Dispatcher.InvokeAsync(() => v.Venta.Escribiendo("0.8*encaje 1 colores"));
        Assert.Equal("3 tamaños · Enter agrega 1.0, lo que escribiste", await SubDelRenglonAsync(v));
        await v.EscanearAsync("0.8*encaje 1 colores");

        Assert.StartsWith($"0.8 {ElDe1}", Assert.Single(await VentaConCopia.RenglonesAsync(v.Pantalla)));
        Assert.Empty(v.Pantalla.Errores);
    }

    [Fact]
    public async Task Enter_sin_abrir_la_lista_y_lo_que_abre_la_flecha_usan_la_misma_regla()
    {
        await using var v = await VentaConCopia.AbrirAsync(_servicio, _baseLocal);
        // Enter antes de que salga la lista (como el lector de la PC lenta): el nombre se busca ahí mismo, con la misma regla.
        await v.EscanearAsync(Nueva("1.5*encaje 1 colores"));
        Assert.StartsWith($"1.5 {ElDe1}", Assert.Single(await VentaConCopia.RenglonesAsync(v.Pantalla)));

        // → despliega la familia con el cursor en lo que agrega Enter; la etiqueta «más vendido» se queda en el 1.5. Con otro texto: el de
        // arriba ya eligió el 1.0 (ver _buscados).
        await DesplegarAsync(v, "colores encaje 1");
        var (_, elementos) = await v.Pantalla.LeerAsync();
        var activo = elementos.Single(e => e.Clase?.Split(' ') is { } c && c.Contains("vn-res-valor") && c.Contains("activa"));
        Assert.Contains("1.0", PantallaSinNavegador.Limpio(activo.Texto));
        var conEtiqueta = elementos.Single(e => e.Clase?.Split(' ').Contains("vn-res-valor") == true && e.Texto.Contains("más vendido"));
        Assert.Contains("1.5", PantallaSinNavegador.Limpio(conEtiqueta.Texto));
        Assert.Empty(v.Pantalla.Errores);
    }

    // ── Buscar dentro de la familia desplegada y elegir varios (pedidos del dueño, 2026-11-07) ──

    private const string ElDe12 = "Encaje 12.0 V Colores X Metro";

    /// <summary>Lo que dice la línea de arriba de los valores al buscar dentro de la familia.</summary>
    private static async Task<string?> FiltroAsync(VentaConCopia v) =>
        (await v.Pantalla.LeerAsync()).Elementos.FirstOrDefault(e => e.Clase == "vn-res-filtro") is { } f ? PantallaSinNavegador.Limpio(f.Texto) : null;

    private static async Task<int> ValoresALaVistaAsync(VentaConCopia v) =>
        (await v.Pantalla.LeerAsync()).Elementos.Count(e => e.Clase?.Split(' ').Contains("vn-res-valor") == true);

    private Task DesplegarAsync(VentaConCopia v, string texto) => v.Pantalla.Dispatcher.InvokeAsync(async () =>
    {
        Nueva(texto);
        await v.Venta.Escribiendo(texto);
        await v.Venta.Tecla("ArrowRight", texto);
    });

    private static Task EscribirAsync(VentaConCopia v, string texto) => v.Pantalla.Dispatcher.InvokeAsync(() => v.Venta.Escribiendo(texto));

    private static Task TeclaAsync(VentaConCopia v, string tecla, string texto) => v.Pantalla.Dispatcher.InvokeAsync(() => v.Venta.Tecla(tecla, texto));

    [Fact]
    public async Task Con_la_familia_desplegada_lo_que_se_escribe_busca_dentro_de_ella()
    {
        await using var v = await VentaConCopia.AbrirAsync(_servicio, _baseLocal);
        await DesplegarAsync(v, "encaje colores");
        Assert.Equal(3, await ValoresALaVistaAsync(v));
        Assert.StartsWith("Escribe para buscar entre estos tamaños", await FiltroAsync(v));

        // «12» deja solo el 12.0 (no el 1.0 ni el 1.5): cada palabra escrita empieza una del valor.
        await EscribirAsync(v, "12");
        Assert.Equal(1, await ValoresALaVistaAsync(v));
        Assert.StartsWith("«12»: 1 de 3", await FiltroAsync(v));
        // Lo que no está en la familia lo dice, y la lista no se busca otra vez.
        await EscribirAsync(v, "azul");
        Assert.Equal(0, await ValoresALaVistaAsync(v));
        Assert.StartsWith("Ninguno dice «azul»", await FiltroAsync(v));

        // Esc (o ←) cierra la familia: lo buscado regresa y la lista sigue como estaba.
        await TeclaAsync(v, "Escape-familia", "azul");
        Assert.Null(await FiltroAsync(v));
        Assert.Equal(0, await ValoresALaVistaAsync(v));
        Assert.Contains("3 tamaños", await SubDelRenglonAsync(v));
        Assert.Empty(v.Pantalla.Errores);
    }

    [Fact]
    public async Task Enter_dentro_de_la_familia_agrega_el_que_quedo_con_la_cantidad_de_antes()
    {
        await using var v = await VentaConCopia.AbrirAsync(_servicio, _baseLocal);
        // La cantidad se queda en el cuadro al desplegar: «2*» y luego «12».
        await DesplegarAsync(v, "2*encaje colores");
        await EscribirAsync(v, "2*12");
        await v.EscanearAsync("2*12");
        Assert.StartsWith($"2 {ElDe12}", Assert.Single(await VentaConCopia.RenglonesAsync(v.Pantalla)));

        // Sin escribir nada después de desplegar, Enter (el cuadro vacío) agrega donde está el cursor: lo que agrega su renglón. Con otro
        // texto: con «encaje colores» otra vez, lo elegido arriba (el 12.0) sería lo que agrega (ver _buscados).
        await DesplegarAsync(v, "colores encaje");
        await v.EscanearAsync("");
        Assert.Equal(2, (await VentaConCopia.RenglonesAsync(v.Pantalla)).Count);
        Assert.Contains(await VentaConCopia.RenglonesAsync(v.Pantalla), r => r.StartsWith($"1 {ElMasVendido}", StringComparison.Ordinal));
        Assert.Empty(v.Pantalla.Errores);
    }

    [Fact]
    public async Task Lo_que_lee_el_lector_con_la_familia_desplegada_entra_por_su_codigo()
    {
        await using var v = await VentaConCopia.AbrirAsync(_servicio, _baseLocal);
        await DesplegarAsync(v, "encaje colores");
        await v.Pantalla.Dispatcher.InvokeAsync(() => v.Venta.Escaneado("9900000011003", delLector: true));
        Assert.StartsWith($"1 {ElDe12}", Assert.Single(await VentaConCopia.RenglonesAsync(v.Pantalla)));
        Assert.Empty(v.Pantalla.Errores);
    }

    [Fact]
    public async Task Ctrl_Enter_aparta_varios_con_su_globito_y_Enter_agrega_solo_los_apartados()
    {
        await using var v = await VentaConCopia.AbrirAsync(_servicio, _baseLocal);
        await DesplegarAsync(v, "encaje colores");
        await EscribirAsync(v, "12");
        await TeclaAsync(v, "Ctrl+Enter", "12");
        // Otra vez con la cantidad: «3*1.0» aparta 3 del 1.0, y repetirlo le suma.
        await EscribirAsync(v, "3*1.0");
        await TeclaAsync(v, "Ctrl+Enter", "3*1.0");
        await TeclaAsync(v, "Ctrl+Enter", "3*1.0");
        var (_, elementos) = await v.Pantalla.LeerAsync();
        var tira = PantallaSinNavegador.Limpio(elementos.Single(e => e.Clase == "vn-apartados").Texto);
        Assert.Contains($"1{ElDe12}".Replace(" ", ""), tira.Replace(" ", ""), StringComparison.Ordinal);
        Assert.Contains($"26×{ElDe1}".Replace(" ", ""), tira.Replace(" ", ""), StringComparison.Ordinal);
        Assert.Contains(elementos, e => e.Clase == "vn-apartado" && PantallaSinNavegador.Limpio(e.Texto) == "2");
        Assert.Empty(await VentaConCopia.RenglonesAsync(v.Pantalla));

        // El cursor en el 1.5 sin apartarlo y sin escribir nada después del Ctrl+Enter (que vació el cuadro): Enter agrega solo los dos
        // apartados, en orden. (Escribiendo después, entra también el del cursor: ver Enter_tras_escribir_despues_de_apartar….)
        Assert.Equal(["1.5"], await FlechasAsync(v, "ArrowDown"));
        await v.EscanearAsync("");
        var renglones = await VentaConCopia.RenglonesAsync(v.Pantalla);
        Assert.Equal(2, renglones.Count);
        Assert.Contains(renglones, r => r.StartsWith($"1 {ElDe12}", StringComparison.Ordinal));
        Assert.Contains(renglones, r => r.StartsWith($"6 {ElDe1}", StringComparison.Ordinal));
        Assert.DoesNotContain(renglones, r => r.Contains(ElMasVendido, StringComparison.Ordinal));
        Assert.Empty(v.Pantalla.Errores);
    }

    /// <summary>
    /// Apartar con la familia desplegada borra lo escrito para buscar el siguiente (el dueño, 2026-12-10: en la pintura «ver», Ctrl+Enter,
    /// y luego «blan» y Enter). La familia sigue desplegada y completa, y el cursor, en el apartado.
    /// </summary>
    [Fact]
    public async Task Apartar_en_la_familia_borra_lo_escrito_para_buscar_el_siguiente()
    {
        await using var v = await VentaConCopia.AbrirAsync(_servicio, _baseLocal);
        await DesplegarAsync(v, "colores encaje");
        await EscribirAsync(v, "1.0");
        Assert.Equal(1, await ValoresALaVistaAsync(v));
        await TeclaAsync(v, "Ctrl+Enter", "1.0");

        Assert.StartsWith("Escribe para buscar entre estos tamaños", await FiltroAsync(v));
        Assert.Equal(3, await ValoresALaVistaAsync(v));
        Assert.Contains($"1{ElDe1}".Replace(" ", ""), PantallaSinNavegador.Limpio((await v.Pantalla.LeerAsync()).Elementos
            .Single(e => e.Clase == "vn-apartados").Texto).Replace(" ", ""), StringComparison.Ordinal);

        // El siguiente: «12» lo deja solo a él y Enter agrega los dos.
        await EscribirAsync(v, "12");
        Assert.Equal(1, await ValoresALaVistaAsync(v));
        await TeclaAsync(v, "Ctrl+Enter", "12");
        await v.EscanearAsync("");
        var renglones = await VentaConCopia.RenglonesAsync(v.Pantalla);
        Assert.Equal(2, renglones.Count);
        Assert.Contains(renglones, r => r.StartsWith($"1 {ElDe1}", StringComparison.Ordinal));
        Assert.Contains(renglones, r => r.StartsWith($"1 {ElDe12}", StringComparison.Ordinal));
        Assert.Empty(v.Pantalla.Errores);
    }

    /// <summary>
    /// El ejemplo del dueño tal cual («ver», Ctrl+Enter, «blan» y Enter): el último no lleva Ctrl+Enter y entra con el apartado. Si lo
    /// que tiene el cursor ya estaba apartado, no entra dos veces; y sin escribir nada después de apartar, Enter agrega solo lo apartado.
    /// </summary>
    [Fact]
    public async Task Enter_tras_escribir_despues_de_apartar_agrega_tambien_el_del_cursor()
    {
        await using var v = await VentaConCopia.AbrirAsync(_servicio, _baseLocal);
        await DesplegarAsync(v, "colores encaje");
        await EscribirAsync(v, "1.0");
        await TeclaAsync(v, "Ctrl+Enter", "1.0");
        await EscribirAsync(v, "12");
        await v.EscanearAsync("12");
        var renglones = await VentaConCopia.RenglonesAsync(v.Pantalla);
        Assert.Equal(2, renglones.Count);
        Assert.StartsWith($"1 {ElDe1}", renglones[0]);
        Assert.StartsWith($"1 {ElDe12}", renglones[1]);

        // Lo escrito deja al cursor en el ya apartado: entra una vez, sin sumarle.
        await DesplegarAsync(v, "encaje x metro");
        await EscribirAsync(v, "1.5");
        await TeclaAsync(v, "Ctrl+Enter", "1.5");
        await EscribirAsync(v, "1.5");
        await v.EscanearAsync("1.5");
        renglones = await VentaConCopia.RenglonesAsync(v.Pantalla);
        Assert.Equal(3, renglones.Count);
        Assert.Contains(renglones, r => r.StartsWith($"1 {ElMasVendido}", StringComparison.Ordinal));

        // Sin escribir nada después del Ctrl+Enter, o solo la cantidad, solo lo apartado: el cursor está en él y no se suma otro.
        await DesplegarAsync(v, "metro encaje");
        await EscribirAsync(v, "12");
        await TeclaAsync(v, "Ctrl+Enter", "12");
        Assert.Equal(["1.5"], await FlechasAsync(v, "ArrowUp"));
        await EscribirAsync(v, "3*");
        await v.EscanearAsync("3*");
        renglones = await VentaConCopia.RenglonesAsync(v.Pantalla);
        Assert.Contains(renglones, r => r.StartsWith($"2 {ElDe12}", StringComparison.Ordinal));
        Assert.Equal(3, renglones.Count);
        Assert.Empty(v.Pantalla.Errores);
    }

    [Fact]
    public async Task Con_apartados_F12_no_cobra_sin_ellos()
    {
        await using var v = await VentaConCopia.AbrirAsync(_servicio, _baseLocal);
        await v.EscanearAsync("9900000011001");
        await DesplegarAsync(v, "encaje colores");
        await EscribirAsync(v, "12");
        await TeclaAsync(v, "Ctrl+Enter", "12");
        await TeclaAsync(v, "F12", "12");

        Assert.Contains("Hay 1 producto apartado sin agregar", PantallaSinNavegador.Limpio(await v.Pantalla.TextoAsync()));
        Assert.Contains((await v.Pantalla.LeerAsync()).Elementos, e => e.Clase == "vn-apartados");
        // Lo escrito tampoco se agregó al ir al cobro: sigue solo el del principio.
        Assert.Single(await VentaConCopia.RenglonesAsync(v.Pantalla));
        await v.EscanearAsync("");
        Assert.Equal(2, (await VentaConCopia.RenglonesAsync(v.Pantalla)).Count);
        Assert.Empty(v.Pantalla.Errores);
    }

    [Fact]
    public async Task Supr_quita_el_ultimo_apartado_y_Esc_los_quita_todos()
    {
        await using var v = await VentaConCopia.AbrirAsync(_servicio, _baseLocal);
        await DesplegarAsync(v, "encaje colores");
        await EscribirAsync(v, "12");
        await TeclaAsync(v, "Ctrl+Enter", "12");
        await EscribirAsync(v, "1.0");
        await TeclaAsync(v, "Ctrl+Enter", "1.0");
        // Ctrl+Enter vació el cuadro: Supr y Enter van con él vacío, como en la caja.
        await TeclaAsync(v, "Delete-apartado", "");
        await v.EscanearAsync("");
        Assert.StartsWith($"1 {ElDe12}", Assert.Single(await VentaConCopia.RenglonesAsync(v.Pantalla)));

        // Otro texto: «encaje colores» ya eligió arriba (ver _buscados).
        await DesplegarAsync(v, "colores encaje");
        await TeclaAsync(v, "Ctrl+Enter", "");
        await TeclaAsync(v, "Escape", "");
        Assert.DoesNotContain((await v.Pantalla.LeerAsync()).Elementos, e => e.Clase == "vn-apartados");
        await v.EscanearAsync("");
        Assert.Single(await VentaConCopia.RenglonesAsync(v.Pantalla));
        Assert.Empty(v.Pantalla.Errores);
    }

    // ── ↑ ↓ con la familia desplegada, al salir de ella y al regresar (el dueño, 2026-12-07: «si te pasas un poco no puedes volver
    // rápido al final del menú»). Con «colores metro» la lista es la cinta, los encajes y el tul. ──

    /// <summary>
    /// Textos que dan la misma lista (la cinta, los encajes y el tul, en ese orden) con claves distintas: cada búsqueda de una prueba lleva
    /// el suyo (ver <see cref="_buscados"/>). No juntarlos en uno.
    /// </summary>
    private static readonly string[] ColoresMetro = ["colores metro", "metro colores", "colores x metro"];

    /// <summary>Los renglones de la lista, como los dice <see cref="CursorAsync"/>.</summary>
    private static async Task<List<string>> ListaAsync(VentaConCopia v) =>
        (await v.Pantalla.LeerAsync()).Elementos.Where(e => e.Clase?.Split(' ') is { } c && c.Contains("vn-res") && !c.Contains("vn-res-valor"))
            .Select(e => e.Clase!.Split(' ').Contains("vn-fam") ? "familia" : PantallaSinNavegador.Limpio(e.Texto) is var texto
                && texto.StartsWith(Cinta, StringComparison.Ordinal) ? Cinta : texto.StartsWith(Tul, StringComparison.Ordinal) ? Tul : texto)
            .ToList();

    /// <summary>Lo que tiene el cursor: «familia», «Cinta…», «Tul…» o el valor («1.0», «1.5», «12.0»).</summary>
    private static async Task<string> CursorAsync(VentaConCopia v)
    {
        var activo = (await v.Pantalla.LeerAsync()).Elementos.Single(e => e.Clase?.Split(' ') is { } c && c.Contains("vn-res") && c.Contains("activa"));
        var clases = activo.Clase!.Split(' ');
        var texto = PantallaSinNavegador.Limpio(activo.Texto);
        if (clases.Contains("vn-fam"))
            return "familia";
        if (clases.Contains("vn-res-valor"))
            return texto.Split(' ')[0].Replace("más", "", StringComparison.Ordinal);
        return texto.StartsWith(Cinta, StringComparison.Ordinal) ? Cinta : texto.StartsWith(Tul, StringComparison.Ordinal) ? Tul : texto;
    }

    /// <summary>
    /// Busca con el <paramref name="vez"/>-ésimo texto de <see cref="ColoresMetro"/> (uno nuevo cada vez: ver <see cref="_buscados"/>),
    /// revisa que la lista sea la cinta, los encajes y el tul, baja hasta los encajes y los despliega: el cursor queda en el 1.5, lo que
    /// agrega Enter.
    /// </summary>
    private async Task DesplegarLosEncajesAsync(VentaConCopia v, int vez)
    {
        var buscado = Nueva(ColoresMetro[vez]);
        await EscribirAsync(v, buscado);
        Assert.Equal([Cinta, "familia", Tul], await ListaAsync(v));
        Assert.Equal(Cinta, await CursorAsync(v));
        await TeclaAsync(v, "ArrowDown", buscado);
        Assert.Equal("familia", await CursorAsync(v));
        await TeclaAsync(v, "ArrowRight", buscado);
        Assert.Equal("1.5", await CursorAsync(v));
    }

    /// <summary>Las teclas, con el cuadro vacío; dice dónde quedó el cursor tras cada una.</summary>
    private static Task<List<string>> FlechasAsync(VentaConCopia v, params string[] teclas) => FlechasConAsync(v, "", teclas);

    /// <summary>Las teclas con <paramref name="enElCuadro"/> en el cuadro, como las manda caja.js.</summary>
    private static async Task<List<string>> FlechasConAsync(VentaConCopia v, string enElCuadro, params string[] teclas)
    {
        var donde = new List<string>();
        foreach (var tecla in teclas)
        {
            await TeclaAsync(v, tecla, enElCuadro);
            donde.Add(await CursorAsync(v));
        }
        return donde;
    }

    [Fact]
    public async Task Con_la_familia_desplegada_las_flechas_salen_de_ella_y_regresan_a_su_ultimo_valor()
    {
        await using var v = await VentaConCopia.AbrirAsync(_servicio, _baseLocal);
        await DesplegarLosEncajesAsync(v, 0);
        // ↓ pasa del último valor al tul y no regresa a la familia; ↑ vuelve al último valor (antes saltaba al primero).
        Assert.Equal(["12.0", Tul, Tul], await FlechasAsync(v, "ArrowDown", "ArrowDown", "ArrowDown"));
        Assert.Equal(["12.0", "1.5", "1.0", "familia", Cinta, Cinta], await FlechasAsync(v, "ArrowUp", "ArrowUp", "ArrowUp", "ArrowUp", "ArrowUp", "ArrowUp"));
        // De arriba hacia abajo otra vez, por toda la familia.
        Assert.Equal(["familia", "1.0", "1.5", "12.0", Tul], await FlechasAsync(v, "ArrowDown", "ArrowDown", "ArrowDown", "ArrowDown", "ArrowDown"));
        Assert.Empty(v.Pantalla.Errores);
    }

    [Fact]
    public async Task Con_la_familia_desplegada_Enter_y_Ctrl_Enter_usan_el_renglon_del_cursor_aunque_este_fuera_de_ella()
    {
        await using var v = await VentaConCopia.AbrirAsync(_servicio, _baseLocal);
        // Enter en el tul, abajo de la familia: el tul (antes agregaba el 1.5).
        await DesplegarLosEncajesAsync(v, 0);
        await FlechasAsync(v, "ArrowDown", "ArrowDown");
        await v.EscanearAsync("");
        Assert.StartsWith($"1 {Tul}", Assert.Single(await VentaConCopia.RenglonesAsync(v.Pantalla)));

        // Ctrl+Enter en la cinta, arriba de la familia, la aparta a ella; Enter agrega solo lo apartado.
        await DesplegarLosEncajesAsync(v, 1);
        await FlechasAsync(v, "ArrowUp", "ArrowUp", "ArrowUp");
        await TeclaAsync(v, "Ctrl+Enter", "");
        await v.EscanearAsync("");
        var renglones = await VentaConCopia.RenglonesAsync(v.Pantalla);
        Assert.Equal(2, renglones.Count);
        Assert.Contains(renglones, r => r.StartsWith($"1 {Cinta}", StringComparison.Ordinal));

        // Enter en el renglón de la familia: lo que dice su renglón, el 1.5.
        await DesplegarLosEncajesAsync(v, 2);
        Assert.Equal(["1.0", "familia"], await FlechasAsync(v, "ArrowUp", "ArrowUp"));
        await v.EscanearAsync("");
        renglones = await VentaConCopia.RenglonesAsync(v.Pantalla);
        Assert.Equal(3, renglones.Count);
        Assert.Contains(renglones, r => r.StartsWith($"1 {ElMasVendido}", StringComparison.Ordinal));
        Assert.Empty(v.Pantalla.Errores);
    }

    [Fact]
    public async Task Con_el_cursor_fuera_de_la_familia_lo_escrito_sigue_buscando_dentro_de_ella()
    {
        await using var v = await VentaConCopia.AbrirAsync(_servicio, _baseLocal);
        // Escribir con el cursor en el tul lo lleva a lo que queda de la familia.
        await DesplegarLosEncajesAsync(v, 0);
        await FlechasAsync(v, "ArrowDown", "ArrowDown");
        await EscribirAsync(v, "12");
        Assert.Equal("12.0", await CursorAsync(v));
        // Ya filtrado, ↓ ↑ siguen desde ahí.
        Assert.Equal([Tul, "12.0", "familia"], await FlechasConAsync(v, "12", "ArrowDown", "ArrowUp", "ArrowUp"));

        // Una flecha que llega con lo escrito sin filtrar todavía: primero se filtra (el cursor va al 12.0) y luego da su paso.
        await TeclaAsync(v, "Escape", "12");
        await DesplegarLosEncajesAsync(v, 1);
        await FlechasAsync(v, "ArrowDown", "ArrowDown");
        Assert.Equal(Tul, await CursorAsync(v));
        await TeclaAsync(v, "ArrowUp", "12");
        Assert.Equal("familia", await CursorAsync(v));
        Assert.Empty(v.Pantalla.Errores);
    }

    [Fact]
    public async Task Con_el_cursor_fuera_de_la_familia_la_cantidad_se_escribe_como_siempre()
    {
        await using var v = await VentaConCopia.AbrirAsync(_servicio, _baseLocal);
        await DesplegarLosEncajesAsync(v, 0);
        await FlechasAsync(v, "ArrowDown", "ArrowDown");
        // «3» todavía es filtro (ningún tamaño empieza con 3: el cursor va al renglón de la familia); «3*» ya es la cantidad y el cursor
        // vuelve a lo que agrega Enter.
        await EscribirAsync(v, "3");
        Assert.Equal("familia", await CursorAsync(v));
        await EscribirAsync(v, "3*");
        Assert.Equal("1.5", await CursorAsync(v));
        await v.EscanearAsync("3*");
        Assert.StartsWith($"3 {ElMasVendido}", Assert.Single(await VentaConCopia.RenglonesAsync(v.Pantalla)));
        Assert.Empty(v.Pantalla.Errores);
    }
}
