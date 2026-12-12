using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Control;
using PapeleriaPos.Nucleo.Ventas;
using PapeleriaPos.Pruebas.Servicio;

namespace PapeleriaPos.Pruebas.Interfaz;

/// <summary>
/// El modo compacto de las variantes (el dueño, 2026-12-04; docs/propuestas/variantes-compactas.md): en la búsqueda de la venta, →
/// entra a las fichitas del renglón de una familia y ← → eligen entre ellas, sin desplegar un renglón por variante. Todo con el
/// teclado, como lo manda caja.js, y con productos inventados: unos bolígrafos de diez colores (más de 8 fichitas; el verde sin
/// existencia y el gris con 2), unos cordones de cuatro medidas que se venden por metro y unos listones con medida y color (dos
/// ejes, para Tab).
/// </summary>
public sealed partial class VariantesCompactasTests : IAsyncLifetime
{
    private readonly string _baseLocal = Path.Combine(Path.GetTempPath(), $"caja-compactas-{Guid.NewGuid():N}.db");

    /// <summary>La de una segunda venta en la misma prueba (la primera ya se cerró).</summary>
    private readonly string _otraBaseLocal = Path.Combine(Path.GetTempPath(), $"caja-compactas-{Guid.NewGuid():N}.db");
    private ServicioDePrueba _servicio = null!;
    private HttpClient _http = null!;
    private CajaDto _caja = null!;
    private SesionDto _dueno = null!;

    /// <summary>Los bolígrafos por color, como se dieron de alta.</summary>
    private readonly Dictionary<string, VarianteFichaDto> _boligrafos = [];

    /// <summary>En este orden salen: los cuatro primeros por lo vendido (5, 4, 3 y 2); los demás no se han vendido.</summary>
    private static readonly string[] Colores = ["Azul", "Negro", "Rojo", "Verde", "Morado", "Rosa", "Naranja", "Amarillo", "Gris", "Blanco"];

    private static readonly string[] Medidas = ["1.0", "1.5", "3.0", "12.0"];

    private static string Boligrafo(string color) => $"Boligrafo Zarcillo 0.7 {color}";

    private static string CodigoDeBoligrafo(string color) => $"99000000310{Array.IndexOf(Colores, color):00}";

    private static string Cordon(string medida) => $"Cordon Zarcillo {medida} X Metro";

    private const string Boligrafos = "boligrafo zarcillo";

    private static string Enmicado(string medida) => $"Enmicado Pampano {medida} X Metro";

    /// <summary>
    /// Entre tecla y tecla, más que la ráfaga de caja.js (<c>RAFAGA_MS</c>, 50 ms): cada texto intermedio llega a la venta, como al
    /// escribir a paso de persona (la revisión de la propuesta lo pidió así).
    /// </summary>
    private static readonly TimeSpan PasoDePersona = TimeSpan.FromMilliseconds(60);

    /// <summary>Uno propio: los productos, su venta y el modo prendido no se cruzan con las demás pruebas.</summary>
    public async Task InitializeAsync()
    {
        _servicio = await ServicioDePrueba.CrearAsync();
        _http = _servicio.Fabrica.CreateClient();
        _caja = (await _http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.First();
        var encargado = await Leer<SesionDto>(await _http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("encargado", "2222")));
        _dueno = await Leer<SesionDto>(await _http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("dueno", "3333")));
        var opciones = (await _http.GetFromJsonAsync<OpcionesCatalogoDto>("api/catalogo/opciones"))!;

        async Task<VarianteFichaDto> CrearAsync(string nombre, string codigo, UnidadBase unidad, string presentacion, long precio,
            TipoProducto tipo = TipoProducto.Mercancia)
        {
            var ficha = await Leer<FichaProductoDto>(await _http.PostAsJsonAsync("api/catalogo/productos", new SolicitudGuardarProducto(encargado.UsuarioId,
                _caja.SucursalId, new FichaProductoDto(null, nombre, opciones.Departamentos[0].Id, null, tipo, Impuesto.Iva16, null, true, false,
                [
                    new VarianteFichaDto(null, "", unidad, true, [new PresentacionFichaDto(null, presentacion, 1000, true, [new CodigoFichaDto(codigo)])],
                        [new PrecioFichaDto(null, 1000, precio)]),
                ]))));
            return ficha.Variantes[0];
        }

        var boligrafos = _boligrafos;
        foreach (var color in Colores)
            boligrafos[color] = await CrearAsync(Boligrafo(color), CodigoDeBoligrafo(color), UnidadBase.Pieza, "Pieza", 1500);
        var otros = new List<VarianteFichaDto>();
        for (var i = 0; i < Medidas.Length; i++)
            otros.Add(await CrearAsync(Cordon(Medidas[i]), $"99000000320{i:00}", UnidadBase.Metro, "Metro", 800));
        var listones = new[] { ("1.0", "Rojo"), ("1.0", "Azul"), ("3.0", "Rojo"), ("3.0", "Azul") };
        for (var i = 0; i < listones.Length; i++)
            otros.Add(await CrearAsync($"Liston Zarcillo {listones[i].Item1} {listones[i].Item2} X Metro", $"99000000330{i:00}", UnidadBase.Metro, "Metro", 600));

        // Unos enmicados por metro, de otra marca (no salen con «zarcillo»): el 1.0 y el 3.0 son servicios, sin existencia; el 6.0 es
        // mercancía y no tiene ninguno.
        await CrearAsync(Enmicado("1.0"), "9900000034000", UnidadBase.Metro, "Metro", 2500, TipoProducto.Servicio);
        await CrearAsync(Enmicado("3.0"), "9900000034001", UnidadBase.Metro, "Metro", 2500, TipoProducto.Servicio);
        await CrearAsync(Enmicado("6.0"), "9900000034002", UnidadBase.Metro, "Metro", 2500);

        // Lo vendido decide el orden de los colores: azul 5, negro 4, rojo 3 y verde 2.
        var cajero = await Leer<SesionDto>(await _http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("cajero", "1111")));
        var respuesta = await _http.GetAsync($"api/cajas/{_caja.Id}/turno");
        var turno = respuesta.StatusCode == System.Net.HttpStatusCode.NoContent
            ? await Leer<TurnoDto>(await _http.PostAsJsonAsync("api/turnos", new SolicitudTurno(_caja.Id, cajero.UsuarioId, 50000)))
            : await Leer<TurnoDto>(respuesta);
        var vendidos = new[] { ("Azul", 5), ("Negro", 4), ("Rojo", 3), ("Verde", 2) };
        await Leer<TicketDto>(await _http.PostAsJsonAsync("api/ventas", new SolicitudCobro(_caja.Id, turno.Id, cajero.UsuarioId,
            [.. vendidos.Select(x => new LineaSolicitada(boligrafos[x.Item1].Id!.Value, boligrafos[x.Item1].Presentaciones[0].Id!.Value, x.Item2 * 1000L))],
            [new CobroSolicitado(FormaPago.Efectivo, 14 * 1500)])));

        // La existencia: 20 de cada color, salvo el verde (ninguno) y el gris (2); 50 metros de lo demás.
        foreach (var color in Colores)
        {
            var existencia = color switch { "Verde" => 0, "Gris" => 2_000, _ => 20_000L };
            await Leer<AjusteInventarioDto>(await _http.PostAsJsonAsync("api/inventario/ajustes",
                new SolicitudAjuste(_dueno.UsuarioId, _caja.SucursalId, boligrafos[color].Id!.Value, existencia, "Conté el anaquel")));
        }
        foreach (var variante in otros)
        {
            await Leer<AjusteInventarioDto>(await _http.PostAsJsonAsync("api/inventario/ajustes",
                new SolicitudAjuste(_dueno.UsuarioId, _caja.SucursalId, variante.Id!.Value, 50_000, "Conté el anaquel")));
        }
        await PrenderAsync(true);
        // Lo vendido se cuenta una vez al día; aquí, como si fuera otro día.
        _servicio.Fabrica.Services.GetRequiredService<PapeleriaPos.Servicio.CatalogoEnMemoria>().Invalidar();
        await _servicio.CatalogoAlDiaAsync();
    }

    public async Task DisposeAsync()
    {
        await _servicio.DisposeAsync();
        ArchivosDePrueba.BorrarBase(_baseLocal);
        ArchivosDePrueba.BorrarBase(_otraBaseLocal);
    }

    private static async Task<T> Leer<T>(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        return (await r.Content.ReadFromJsonAsync<T>())!;
    }

    private async Task<ConfiguracionSucursalDto> ConfiguracionAsync() =>
        (await _http.GetFromJsonAsync<ConfiguracionSucursalDto>($"api/sucursales/{_caja.SucursalId}/configuracion"))!;

    /// <summary>El modo, como lo cambia el dueño en Configuración › Venta y cobro.</summary>
    private async Task PrenderAsync(bool prendido)
    {
        var actual = (await ConfiguracionAsync());
        await Leer<ConfiguracionSucursalDto>(await _http.PutAsJsonAsync($"api/cajas/{_caja.Id}/configuracion",
            new SolicitudConfiguracionSucursal(_dueno.UsuarioId, actual with { VariantesCompactas = prendido })));
    }

    private Task<VentaConCopia> AbrirAsync(PaginaQueContesta pagina, (string, string)? quien = null, bool otra = false) =>
        VentaConCopia.AbrirAsync(_servicio, otra ? _otraBaseLocal : _baseLocal, pagina: pagina, quien: quien);

    // ── Lo que manda caja.js ──

    private static Task EscribirAsync(VentaConCopia v, string texto) => v.Pantalla.Dispatcher.InvokeAsync(() => v.Venta.Escribiendo(texto));

    private static Task TeclaAsync(VentaConCopia v, string tecla, string texto) => v.Pantalla.Dispatcher.InvokeAsync(() => v.Venta.Tecla(tecla, texto));

    /// <summary>Cada texto, uno por tecla y a paso de persona.</summary>
    private static async Task TecleaAsync(VentaConCopia v, params string[] textos)
    {
        foreach (var texto in textos)
        {
            await Task.Delay(PasoDePersona);
            await EscribirAsync(v, texto);
        }
    }

    // ── Lo que se ve ──

    private static bool TieneClase(ElementoDibujado e, string clase) => e.Clase?.Split(' ', StringSplitOptions.RemoveEmptyEntries).Contains(clase) == true;

    /// <summary>Las fichitas de la familia en la que se está, en su orden (solo tienen id en el modo compacto, con la familia abierta).</summary>
    private static async Task<List<ElementoDibujado>> FichitasAsync(VentaConCopia v) =>
        (await v.Pantalla.LeerAsync()).Elementos.Where(e => e.Id?.StartsWith("fichita-", StringComparison.Ordinal) == true).ToList();

    /// <summary>Lo que dice una fichita, sin el número de su globito si está apartada («2 Rojo»; «1.5» no lo lleva).</summary>
    private static string TextoDe(ElementoDibujado e) => Regex.Replace(PantallaSinNavegador.Limpio(e.Texto), @"^\d+\s*(?=\p{L})", "");

    /// <summary>La tira de «Apartados» dice «3× Bolígrafo…» (con el globito antes); los espacios no importan.</summary>
    private static bool EnLaTira(string tira, string loApartado) => tira.Replace(" ", "").Contains(loApartado.Replace(" ", ""), StringComparison.Ordinal);

    private static async Task<List<string>> FichitasVisiblesAsync(VentaConCopia v) => [.. (await FichitasAsync(v)).Select(TextoDe)];

    /// <summary>La fichita que se ve elegida (rellena), o null.</summary>
    private static async Task<string?> ElegidaAsync(VentaConCopia v) =>
        (await FichitasAsync(v)).Where(f => TieneClase(f, "elegida")).Select(TextoDe).SingleOrDefault();

    /// <summary>La línea de abajo del renglón en las fichitas: qué agrega Enter.</summary>
    private static async Task<string?> QueAgregaAsync(VentaConCopia v) =>
        (await v.Pantalla.LeerAsync()).Elementos.FirstOrDefault(e => TieneClase(e, "vn-fichita-elegida")) is { } sub ? TextoDe(sub) : null;

    private static async Task<string?> FiltroAsync(VentaConCopia v) =>
        (await v.Pantalla.LeerAsync()).Elementos.FirstOrDefault(e => e.Clase == "vn-res-filtro") is { } f ? TextoDe(f) : null;

    /// <summary>Lo último que la venta le puso al cuadro de captura.</summary>
    private static string? Cuadro(PaginaQueContesta pagina) =>
        pagina.Llamadas.LastOrDefault(l => l.Funcion == "escribirCaptura").Argumentos?[0] as string;

    /// <summary>El renglón de la lista que tiene el cursor (su id).</summary>
    private static async Task<string?> RenglonActivoAsync(VentaConCopia v) =>
        (await v.Pantalla.LeerAsync()).Elementos.SingleOrDefault(e => e.Id?.StartsWith("res-", StringComparison.Ordinal) == true && TieneClase(e, "activa"))?.Id;

    private static async Task<string> ApartadosAsync(VentaConCopia v) =>
        (await v.Pantalla.LeerAsync()).Elementos.FirstOrDefault(e => e.Clase == "vn-apartados") is { } tira ? TextoDe(tira) : "";

    /// <summary>→ hasta la fichita con ese texto (no da la vuelta: si no se llega, falla).</summary>
    private static async Task LlegarAAsync(VentaConCopia v, string fichita, string texto = "")
    {
        for (var i = 0; i < 12 && await ElegidaAsync(v) != fichita; i++)
            await TeclaAsync(v, "ArrowLeft", texto);
        for (var i = 0; i < 12 && await ElegidaAsync(v) != fichita; i++)
            await TeclaAsync(v, "ArrowRight", texto);
        Assert.Equal(fichita, await ElegidaAsync(v));
    }

    [Fact]
    public async Task Flecha_derecha_entra_a_las_fichitas_y_las_flechas_eligen_sin_dar_la_vuelta()
    {
        var pagina = new PaginaQueContesta();
        await using var v = await AbrirAsync(pagina);
        await EscribirAsync(v, Boligrafos);
        // Fuera de las fichitas no cambia nada: 8 y «y 2 más».
        var (texto, elementos) = await v.Pantalla.LeerAsync();
        Assert.Equal(8, elementos.Count(e => TieneClase(e, "vn-valor")));
        Assert.Contains("y 2 más", PantallaSinNavegador.Limpio(texto));
        Assert.Contains("→ fichitas · ← → elegir · Mayús+↓ lista completa · Esc regresa", PantallaSinNavegador.Limpio(texto));
        Assert.Empty(await FichitasAsync(v));

        // → entra en la que agrega Enter (el azul, el más vendido): se ven las diez, sin «y N más» y sin un renglón por variante.
        await TeclaAsync(v, "ArrowRight", Boligrafos);
        (texto, elementos) = await v.Pantalla.LeerAsync();
        var orden = await FichitasVisiblesAsync(v);
        Assert.Equal(["Azul", "Negro", "Rojo", "Verde"], orden.Take(4));
        Assert.Equal(Colores.Order(), orden.Order());
        Assert.DoesNotContain("y 2 más", PantallaSinNavegador.Limpio(texto));
        Assert.DoesNotContain(elementos, e => TieneClase(e, "vn-res-valor"));
        Assert.Equal("Azul", await ElegidaAsync(v));
        // La etiqueta va aparte (el espacio lo pone la hoja de estilos).
        var queAgrega = await QueAgregaAsync(v);
        Assert.StartsWith($"Enter agrega {Boligrafo("Azul")} · {CodigoDeBoligrafo("Azul")}", queAgrega);
        Assert.EndsWith("más vendido", queAgrega);
        Assert.StartsWith("Escribe para buscar entre estos colores ← → elegir · Mayús+↓ lista completa · Esc regresa a «boligrafo zarcillo»", await FiltroAsync(v));
        Assert.Equal("", Cuadro(pagina));
        Assert.Equal("res-0", await RenglonActivoAsync(v));
        // El precio y la existencia son los de la elegida, en las columnas del renglón; la flecha del renglón no se ve.
        Assert.Equal("$15.00", TextoDe(elementos.Single(e => e.Clase == "vn-res-precio")));
        Assert.DoesNotContain(elementos, e => e.Clase == "vn-fam-flecha");

        // ← en la primera no hace nada ni sale.
        await TeclaAsync(v, "ArrowLeft", "");
        await TeclaAsync(v, "ArrowLeft", "");
        Assert.Equal("Azul", await ElegidaAsync(v));
        Assert.Equal(10, (await FichitasAsync(v)).Count);
        // → → → llega al verde, sin existencia: así lo dice su columna. La lista va hasta ella.
        foreach (var _ in Enumerable.Range(0, 3))
            await TeclaAsync(v, "ArrowRight", "");
        Assert.Equal("Verde", await ElegidaAsync(v));
        Assert.Equal($"Enter agrega {Boligrafo("Verde")} · {CodigoDeBoligrafo("Verde")}", await QueAgregaAsync(v));
        elementos = (await v.Pantalla.LeerAsync()).Elementos;
        Assert.Equal("Sin existencia", TextoDe(elementos.Single(e => e.Clase?.StartsWith("vn-res-exist", StringComparison.Ordinal) == true)));
        Assert.Contains(pagina.Llamadas, l => l.Funcion == "mostrar" && l.Argumentos?[0] as string == "#fichita-0-3");
        // El gris tiene 2: «Quedan 2».
        await LlegarAAsync(v, "Gris");
        elementos = (await v.Pantalla.LeerAsync()).Elementos;
        Assert.Equal("Quedan 2", TextoDe(elementos.Single(e => e.Clase?.StartsWith("vn-res-exist", StringComparison.Ordinal) == true)));
        // → en la última no da la vuelta.
        await TeclaAsync(v, "ArrowRight", "");
        await TeclaAsync(v, "ArrowRight", "");
        await TeclaAsync(v, "ArrowRight", "");
        Assert.Equal(orden[^1], await ElegidaAsync(v));
        Assert.Empty(await VentaConCopia.RenglonesAsync(v.Pantalla));
        Assert.Empty(v.Pantalla.Errores);
    }

    [Fact]
    public async Task Enter_agrega_la_elegida_con_la_cantidad_y_el_lector_entra_por_su_codigo()
    {
        var pagina = new PaginaQueContesta();
        await using var v = await AbrirAsync(pagina);
        // La cantidad antes de buscar se queda en el cuadro al entrar.
        await EscribirAsync(v, "2*" + Boligrafos);
        await TeclaAsync(v, "ArrowRight", "2*" + Boligrafos);
        Assert.Equal("2*", Cuadro(pagina));
        await TeclaAsync(v, "ArrowRight", "2*");
        await TeclaAsync(v, "ArrowRight", "2*");
        Assert.Equal("Rojo", await ElegidaAsync(v));
        await v.EscanearAsync("2*");
        Assert.StartsWith($"2 {Boligrafo("Rojo")}", Assert.Single(await VentaConCopia.RenglonesAsync(v.Pantalla)));
        Assert.Empty(await FichitasAsync(v));

        // En las fichitas, lo que lee el lector entra por su código.
        await EscribirAsync(v, Boligrafos);
        await TeclaAsync(v, "ArrowRight", Boligrafos);
        await v.Pantalla.Dispatcher.InvokeAsync(() => v.Venta.Escaneado(CodigoDeBoligrafo("Morado"), delLector: true));
        var renglones = await VentaConCopia.RenglonesAsync(v.Pantalla);
        Assert.Equal(2, renglones.Count);
        Assert.Contains(renglones, r => r.StartsWith($"1 {Boligrafo("Morado")}", StringComparison.Ordinal));

        // La que no tiene existencia solo avisa: se agrega como hoy.
        await EscribirAsync(v, Boligrafos);
        await TeclaAsync(v, "ArrowRight", Boligrafos);
        await LlegarAAsync(v, "Verde");
        await v.EscanearAsync("");
        Assert.Contains(await VentaConCopia.RenglonesAsync(v.Pantalla), r => r.StartsWith($"1 {Boligrafo("Verde")}", StringComparison.Ordinal));
        Assert.Empty(v.Pantalla.Errores);
    }

    [Fact]
    public async Task Arriba_abajo_y_las_paginas_salen_de_las_fichitas_y_cambian_de_renglon()
    {
        var pagina = new PaginaQueContesta();
        await using var v = await AbrirAsync(pagina);
        // «zarcillo», desplegado por color: los bolígrafos (res-0), los cuatro cordones sueltos (res-1 a res-4) y los listones de 1.0 y de 3.0
        // (res-5 y res-6). caja.js manda cada tecla con lo que hay en el cuadro: vacío dentro de las fichitas, «zarcillo» fuera.
        const string z = "zarcillo";
        await EscribirAsync(v, z);
        Assert.Equal("res-0", await RenglonActivoAsync(v));
        await TeclaAsync(v, "ArrowRight", z);
        Assert.Equal(10, (await FichitasAsync(v)).Count);
        Assert.All(await FichitasAsync(v), f => Assert.StartsWith("fichita-0-", f.Id, StringComparison.Ordinal));

        // ↓ sale (lo buscado regresa al cuadro) y baja un renglón: un cordón suelto, donde → no hace nada.
        await TeclaAsync(v, "ArrowDown", "");
        Assert.Empty(await FichitasAsync(v));
        Assert.Equal(z, Cuadro(pagina));
        Assert.Equal("res-1", await RenglonActivoAsync(v));
        await TeclaAsync(v, "ArrowRight", z);
        Assert.Empty(await FichitasAsync(v));
        foreach (var _ in Enumerable.Range(0, 4))
            await TeclaAsync(v, "ArrowDown", z);
        Assert.Equal("res-5", await RenglonActivoAsync(v));
        await TeclaAsync(v, "ArrowRight", z);
        Assert.Equal(2, (await FichitasAsync(v)).Count);
        Assert.All(await FichitasAsync(v), f => Assert.StartsWith("fichita-5-", f.Id, StringComparison.Ordinal));
        // ↑ sale y sube.
        await TeclaAsync(v, "ArrowUp", "");
        Assert.Empty(await FichitasAsync(v));
        Assert.Equal("res-4", await RenglonActivoAsync(v));
        Assert.Equal(z, Cuadro(pagina));
        // Re Pág y Av Pág, igual, de cinco en cinco.
        await TeclaAsync(v, "ArrowDown", z);
        await TeclaAsync(v, "ArrowRight", z);
        Assert.Equal(2, (await FichitasAsync(v)).Count);
        await TeclaAsync(v, "PageUp", "");
        Assert.Empty(await FichitasAsync(v));
        Assert.Equal("res-0", await RenglonActivoAsync(v));
        await TeclaAsync(v, "ArrowRight", z);
        Assert.Equal(10, (await FichitasAsync(v)).Count);
        await TeclaAsync(v, "PageDown", "");
        Assert.Empty(await FichitasAsync(v));
        Assert.Equal("res-5", await RenglonActivoAsync(v));
        Assert.Equal(z, Cuadro(pagina));

        // Esc sale de las fichitas y la lista se queda; un segundo Esc hace lo de siempre.
        await TeclaAsync(v, "ArrowRight", z);
        await TeclaAsync(v, "Escape-familia", "");
        Assert.Empty(await FichitasAsync(v));
        Assert.Equal(z, Cuadro(pagina));
        Assert.Equal("res-5", await RenglonActivoAsync(v));
        Assert.Contains((await v.Pantalla.LeerAsync()).Elementos, e => e.Clase == "vn-resultados");
        await TeclaAsync(v, "Escape", z);
        Assert.DoesNotContain((await v.Pantalla.LeerAsync()).Elementos, e => e.Clase == "vn-resultados");
        Assert.Empty(await VentaConCopia.RenglonesAsync(v.Pantalla));
        Assert.Empty(v.Pantalla.Errores);
    }

    [Fact]
    public async Task El_filtro_tapa_a_la_elegida_sin_moverla_y_lo_escrito_dentro_se_pierde_al_salir()
    {
        var pagina = new PaginaQueContesta();
        await using var v = await AbrirAsync(pagina);
        await EscribirAsync(v, "2*" + Boligrafos);
        await TeclaAsync(v, "ArrowRight", "2*" + Boligrafos);
        Assert.Equal("Azul", await ElegidaAsync(v));

        // «ro» deja el rojo y el rosa: el cursor se ve en el primero que queda.
        await TecleaAsync(v, "2*r", "2*ro");
        Assert.Equal(["Rojo", "Rosa"], await FichitasVisiblesAsync(v));
        Assert.Equal("Rojo", await ElegidaAsync(v));
        Assert.StartsWith("«ro»: 2 de 10", await FiltroAsync(v));
        // Ctrl+Enter aparta el que se ve, con la cantidad; la lista sigue y la fichita lleva su globito.
        await TeclaAsync(v, "Ctrl+Enter", "2*ro");
        Assert.True(EnLaTira(await ApartadosAsync(v), $"2× {Boligrafo("Rojo")}"));
        Assert.StartsWith("1", PantallaSinNavegador.Limpio((await FichitasAsync(v)).Single(f => TextoDe(f) == "Rojo").Texto));
        // Al borrar el filtro, la elegida regresa: era el azul.
        await TecleaAsync(v, "2*r", "2*");
        Assert.Equal("Azul", await ElegidaAsync(v));
        Assert.Equal(10, (await FichitasAsync(v)).Count);
        // Con el filtro puesto, ← → mueven entre las que quedan y la elegida pasa a ser esa.
        await TecleaAsync(v, "2*r", "2*ro");
        await TeclaAsync(v, "ArrowRight", "2*ro");
        Assert.Equal("Rosa", await ElegidaAsync(v));
        await TecleaAsync(v, "2*r", "2*");
        Assert.Equal("Rosa", await ElegidaAsync(v));
        // Nada a la vista: lo dice, y la elegida se recuerda.
        await TecleaAsync(v, "2*x");
        Assert.Empty(await FichitasAsync(v));
        Assert.StartsWith("Ninguno dice «x»", await FiltroAsync(v));
        await TecleaAsync(v, "2*");
        Assert.Equal("Rosa", await ElegidaAsync(v));

        // Una cantidad escrita dentro se pierde al salir: el cuadro regresa a lo de antes de entrar. Los apartados se quedan.
        await TecleaAsync(v, "", "5", "5*");
        await TeclaAsync(v, "Escape-familia", "5*");
        Assert.Empty(await FichitasAsync(v));
        Assert.Equal("2*" + Boligrafos, Cuadro(pagina));
        Assert.True(EnLaTira(await ApartadosAsync(v), $"2× {Boligrafo("Rojo")}"));
        // Enter con apartados agrega solo ellos.
        await v.EscanearAsync("2*" + Boligrafos);
        Assert.StartsWith($"2 {Boligrafo("Rojo")}", Assert.Single(await VentaConCopia.RenglonesAsync(v.Pantalla)));
        Assert.Empty(v.Pantalla.Errores);
    }

    /// <summary>
    /// En las fichitas, lo mismo que en la lista (a prueba, el dueño 2026-12-10): Ctrl+Enter vacía el filtro, y lo escrito después
    /// deja elegida la siguiente, que Enter agrega con la apartada.
    /// </summary>
    [Fact]
    public async Task En_las_fichitas_Enter_tras_escribir_despues_de_apartar_agrega_tambien_la_elegida()
    {
        var pagina = new PaginaQueContesta();
        await using var v = await AbrirAsync(pagina);
        await EscribirAsync(v, Boligrafos);
        await TeclaAsync(v, "ArrowRight", Boligrafos);
        await TecleaAsync(v, "a", "az");
        Assert.Equal("Azul", await ElegidaAsync(v));
        await TeclaAsync(v, "Ctrl+Enter", "az");
        Assert.Equal(10, (await FichitasAsync(v)).Count);
        await TecleaAsync(v, "r", "ro", "roj");
        Assert.Equal("Rojo", await ElegidaAsync(v));
        await v.EscanearAsync("roj");
        var renglones = await VentaConCopia.RenglonesAsync(v.Pantalla);
        Assert.Equal(2, renglones.Count);
        Assert.StartsWith($"1 {Boligrafo("Azul")}", renglones[0]);
        Assert.StartsWith($"1 {Boligrafo("Rojo")}", renglones[1]);
        Assert.Empty(v.Pantalla.Errores);
    }

    /// <summary>El ejemplo de la propuesta tal cual, tecla por tecla: la elegida no se mueve al escribir ni al borrar la cantidad.</summary>
    [Fact]
    public async Task El_ejemplo_de_la_propuesta_a_paso_de_persona()
    {
        var pagina = new PaginaQueContesta();
        await using var v = await AbrirAsync(pagina);
        await EscribirAsync(v, Boligrafos);
        // → entra a los colores en el azul (el más vendido).
        await TeclaAsync(v, "ArrowRight", Boligrafos);
        Assert.Equal("Azul", await ElegidaAsync(v));
        // «3» no deja ningún color a la vista; con el «*» regresa el azul, y Ctrl+Enter aparta 3 azules.
        await TecleaAsync(v, "3");
        Assert.Null(await ElegidaAsync(v));
        await TecleaAsync(v, "3*");
        Assert.Equal("Azul", await ElegidaAsync(v));
        await TeclaAsync(v, "Ctrl+Enter", "3*");
        // → → llega al rojo y Ctrl+Enter aparta 3 rojos.
        await Task.Delay(PasoDePersona);
        await TeclaAsync(v, "ArrowRight", "3*");
        await Task.Delay(PasoDePersona);
        await TeclaAsync(v, "ArrowRight", "3*");
        Assert.Equal("Rojo", await ElegidaAsync(v));
        await TeclaAsync(v, "Ctrl+Enter", "3*");
        // Retroceso dos veces deja el cuadro vacío y el cursor se queda en el rojo.
        await TecleaAsync(v, "3");
        Assert.Null(await ElegidaAsync(v));
        await TecleaAsync(v, "");
        Assert.Equal("Rojo", await ElegidaAsync(v));
        // → pasa al verde y Ctrl+Enter aparta 1.
        await Task.Delay(PasoDePersona);
        await TeclaAsync(v, "ArrowRight", "");
        Assert.Equal("Verde", await ElegidaAsync(v));
        await TeclaAsync(v, "Ctrl+Enter", "");
        var tira = await ApartadosAsync(v);
        Assert.True(EnLaTira(tira, $"3× {Boligrafo("Azul")}"));
        Assert.True(EnLaTira(tira, $"3× {Boligrafo("Rojo")}"));
        Assert.True(EnLaTira(tira, Boligrafo("Verde")));
        Assert.Empty(await VentaConCopia.RenglonesAsync(v.Pantalla));

        // Enter agrega los tres renglones al ticket.
        await v.EscanearAsync("");
        var renglones = await VentaConCopia.RenglonesAsync(v.Pantalla);
        Assert.Equal(3, renglones.Count);
        Assert.Contains(renglones, r => r.StartsWith($"3 {Boligrafo("Azul")}", StringComparison.Ordinal));
        Assert.Contains(renglones, r => r.StartsWith($"3 {Boligrafo("Rojo")}", StringComparison.Ordinal));
        Assert.Contains(renglones, r => r.StartsWith($"1 {Boligrafo("Verde")}", StringComparison.Ordinal));
        Assert.Empty(v.Pantalla.Errores);
    }

    [Fact]
    public async Task Cambiar_3_por_5_a_paso_de_persona_no_mueve_la_elegida()
    {
        var pagina = new PaginaQueContesta();
        await using var v = await AbrirAsync(pagina);
        await EscribirAsync(v, Boligrafos);
        await TeclaAsync(v, "ArrowRight", Boligrafos);
        await TeclaAsync(v, "ArrowRight", "");
        await TeclaAsync(v, "ArrowRight", "");
        Assert.Equal("Rojo", await ElegidaAsync(v));
        await TecleaAsync(v, "3", "3*");
        await TeclaAsync(v, "Ctrl+Enter", "3*");
        // Retroceso, retroceso, «5», «*»: en cada paso en que se ve alguna, es el rojo.
        foreach (var texto in new[] { "3", "", "5", "5*" })
        {
            await TecleaAsync(v, texto);
            Assert.Equal(texto.EndsWith('*') || texto == "" ? "Rojo" : null, await ElegidaAsync(v));
        }
        // Repetirlo le suma: 3 + 5.
        await TeclaAsync(v, "Ctrl+Enter", "5*");
        Assert.True(EnLaTira(await ApartadosAsync(v), $"8× {Boligrafo("Rojo")}"));
        await v.EscanearAsync("5*");
        Assert.StartsWith($"8 {Boligrafo("Rojo")}", Assert.Single(await VentaConCopia.RenglonesAsync(v.Pantalla)));
        Assert.Empty(v.Pantalla.Errores);
    }

    /// <summary>
    /// En una familia de tamaños sí se ve el paso: mientras no llega el «*», «1» deja los que empiezan con 1. Con el 3.0 elegido, el
    /// cursor se ve en el 1.0 un momento y regresa al 3.0 al escribir el «*», con la cantidad puesta.
    /// </summary>
    [Fact]
    public async Task En_una_familia_de_tamanos_el_1_filtra_y_la_elegida_regresa_con_el_asterisco()
    {
        var pagina = new PaginaQueContesta();
        await using var v = await AbrirAsync(pagina);
        await EscribirAsync(v, "cordon zarcillo");
        await TeclaAsync(v, "ArrowRight", "cordon zarcillo");
        Assert.Equal(Medidas, await FichitasVisiblesAsync(v));
        await LlegarAAsync(v, "3.0");

        await TecleaAsync(v, "1");
        Assert.Equal(["1.0", "1.5", "12.0"], await FichitasVisiblesAsync(v));
        Assert.Equal("1.0", await ElegidaAsync(v));
        await TecleaAsync(v, "1.");
        Assert.Equal("1.0", await ElegidaAsync(v));
        await TecleaAsync(v, "1.5");
        Assert.Equal(["1.5"], await FichitasVisiblesAsync(v));
        Assert.Equal("1.5", await ElegidaAsync(v));
        await TecleaAsync(v, "1.5*");
        Assert.Equal(Medidas, await FichitasVisiblesAsync(v));
        Assert.Equal("3.0", await ElegidaAsync(v));
        Assert.StartsWith($"Enter agrega {Cordon("3.0")}", await QueAgregaAsync(v));

        await v.EscanearAsync("1.5*");
        Assert.StartsWith($"1.5 {Cordon("3.0")}", Assert.Single(await VentaConCopia.RenglonesAsync(v.Pantalla)));
        Assert.Empty(v.Pantalla.Errores);
    }

    [Fact]
    public async Task Con_apartados_Supr_quita_el_ultimo_y_F12_no_cobra_sin_ellos()
    {
        var pagina = new PaginaQueContesta();
        await using var v = await AbrirAsync(pagina);
        await v.EscanearAsync(CodigoDeBoligrafo("Blanco"));
        await EscribirAsync(v, Boligrafos);
        await TeclaAsync(v, "ArrowRight", Boligrafos);
        await TeclaAsync(v, "Ctrl+Enter", "");
        await TeclaAsync(v, "ArrowRight", "");
        await TeclaAsync(v, "Ctrl+Enter", "");
        Assert.True(EnLaTira(await ApartadosAsync(v), Boligrafo("Negro")));
        // Supr quita el último (el negro).
        await TeclaAsync(v, "Delete-apartado", "");
        Assert.False(EnLaTira(await ApartadosAsync(v), Boligrafo("Negro")));
        Assert.True(EnLaTira(await ApartadosAsync(v), Boligrafo("Azul")));

        await TeclaAsync(v, "F12", "");
        Assert.Contains("Hay 1 producto apartado sin agregar", PantallaSinNavegador.Limpio(await v.Pantalla.TextoAsync()));
        Assert.Single(await VentaConCopia.RenglonesAsync(v.Pantalla));
        await v.EscanearAsync("");
        var renglones = await VentaConCopia.RenglonesAsync(v.Pantalla);
        Assert.Equal(2, renglones.Count);
        Assert.Contains(renglones, r => r.StartsWith($"1 {Boligrafo("Azul")}", StringComparison.Ordinal));
        Assert.Empty(v.Pantalla.Errores);
    }

    [Fact]
    public async Task Tab_sale_de_las_fichitas_y_las_cambia_por_las_del_otro_eje()
    {
        var pagina = new PaginaQueContesta();
        await using var v = await AbrirAsync(pagina);
        await EscribirAsync(v, "liston zarcillo");
        await TeclaAsync(v, "ArrowRight", "liston zarcillo");
        var antes = await FichitasVisiblesAsync(v);
        Assert.Equal(2, antes.Count);

        await TeclaAsync(v, "Tab", "");
        Assert.Empty(await FichitasAsync(v));
        Assert.Equal("liston zarcillo", Cuadro(pagina));
        Assert.Equal("res-0", await RenglonActivoAsync(v));
        await TeclaAsync(v, "ArrowRight", "liston zarcillo");
        var despues = await FichitasVisiblesAsync(v);
        Assert.Equal(2, despues.Count);
        Assert.Empty(antes.Intersect(despues));
        // Mayús+Tab regresa al de antes.
        await TeclaAsync(v, "Shift+Tab", "");
        Assert.Empty(await FichitasAsync(v));
        await TeclaAsync(v, "ArrowRight", "liston zarcillo");
        Assert.Equal(antes, await FichitasVisiblesAsync(v));
        Assert.Empty(v.Pantalla.Errores);
    }

    [Fact]
    public async Task Con_el_mouse_la_banda_sale_sin_agregar_y_un_clic_en_una_fichita_la_agrega()
    {
        var pagina = new PaginaQueContesta();
        await using var v = await AbrirAsync(pagina);
        await EscribirAsync(v, Boligrafos);
        // La flecha del renglón entra a las fichitas.
        await v.Pantalla.OprimirAsync(await v.Pantalla.ElementoAsync(e => e.Clase == "vn-fam-flecha", "la flecha del renglón"));
        Assert.Equal("Azul", await ElegidaAsync(v));
        await v.Pantalla.OprimirAsync(await v.Pantalla.ElementoAsync(e => e.Clase == "vn-salir-fichitas", "la banda para salir"));
        Assert.Empty(await FichitasAsync(v));
        Assert.Equal(Boligrafos, Cuadro(pagina));
        Assert.Empty(await VentaConCopia.RenglonesAsync(v.Pantalla));

        await TeclaAsync(v, "ArrowRight", Boligrafos);
        await v.Pantalla.OprimirAsync((await FichitasAsync(v)).Single(f => TextoDe(f) == "Naranja"));
        Assert.StartsWith($"1 {Boligrafo("Naranja")}", Assert.Single(await VentaConCopia.RenglonesAsync(v.Pantalla)));
        Assert.Empty(v.Pantalla.Errores);
    }

    [Fact]
    public async Task La_que_no_tiene_existencia_va_marcada_solo_con_el_modo_prendido()
    {
        {
            var pagina = new PaginaQueContesta();
            await using var v = await AbrirAsync(pagina);
            await EscribirAsync(v, Boligrafos);
            // En el renglón (fuera de las fichitas) y dentro de ellas: solo el verde.
            var marcadas = (await v.Pantalla.LeerAsync()).Elementos.Where(e => TieneClase(e, "vn-valor") && TieneClase(e, "sin")).Select(TextoDe);
            Assert.Equal(["Verde"], marcadas);
            await TeclaAsync(v, "ArrowRight", Boligrafos);
            Assert.Equal(["Verde"], (await FichitasAsync(v)).Where(f => TieneClase(f, "sin")).Select(TextoDe));
            await LlegarAAsync(v, "Verde");
            Assert.Equal("vn-valor elegida sin", (await FichitasAsync(v)).Single(f => TextoDe(f) == "Verde").Clase);
            Assert.Empty(v.Pantalla.Errores);
        }

        await PrenderAsync(false);
        {
            var pagina = new PaginaQueContesta();
            await using var v = await AbrirAsync(pagina, otra: true);
            await EscribirAsync(v, Boligrafos);
            var fichitas = (await v.Pantalla.LeerAsync()).Elementos.Where(e => TieneClase(e, "vn-valor")).ToList();
            Assert.DoesNotContain(fichitas, f => TieneClase(f, "sin"));
            Assert.Equal(8, fichitas.Count);
            Assert.Empty(v.Pantalla.Errores);
        }
    }

    /// <summary>
    /// Revisión del #343 (V1): con las fichitas abiertas, un clic en el renglón (su nombre, precio o existencia) es la que se ve elegida,
    /// como Enter: la agrega; con Ctrl, la aparta; con apartados, la aparta también y agrega todos. Si lo escrito no deja ninguna a la vista,
    /// el clic no hace nada.
    /// </summary>
    [Fact]
    public async Task Con_las_fichitas_abiertas_un_clic_en_el_renglon_es_la_elegida()
    {
        var pagina = new PaginaQueContesta();
        await using var v = await AbrirAsync(pagina);
        var conCtrl = new Microsoft.AspNetCore.Components.Web.MouseEventArgs { CtrlKey = true };
        await EscribirAsync(v, Boligrafos);
        await TeclaAsync(v, "ArrowRight", Boligrafos);
        await LlegarAAsync(v, "Rojo");
        await v.Pantalla.OprimirAsync(await v.Pantalla.PorIdAsync("res-0"));
        Assert.StartsWith($"1 {Boligrafo("Rojo")}", Assert.Single(await VentaConCopia.RenglonesAsync(v.Pantalla)));

        // Ctrl+clic aparta la elegida (el negro); un clic sin Ctrl con apartados aparta la de ese momento (el gris) y agrega todos.
        await EscribirAsync(v, Boligrafos);
        await TeclaAsync(v, "ArrowRight", Boligrafos);
        await LlegarAAsync(v, "Negro");
        await v.Pantalla.DispararAsync(await v.Pantalla.PorIdAsync("res-0"), "onclick", conCtrl);
        var tira = await ApartadosAsync(v);
        Assert.True(EnLaTira(tira, Boligrafo("Negro")), tira);
        Assert.False(EnLaTira(tira, Boligrafo("Azul")), tira);
        Assert.Single(await VentaConCopia.RenglonesAsync(v.Pantalla));
        await LlegarAAsync(v, "Gris");
        await v.Pantalla.OprimirAsync(await v.Pantalla.PorIdAsync("res-0"));
        var renglones = await VentaConCopia.RenglonesAsync(v.Pantalla);
        Assert.Equal(3, renglones.Count);
        Assert.Contains(renglones, r => r.StartsWith($"1 {Boligrafo("Negro")}", StringComparison.Ordinal));
        Assert.Contains(renglones, r => r.StartsWith($"1 {Boligrafo("Gris")}", StringComparison.Ordinal));

        // Con el filtro tapando a la elegida, el clic es la primera que queda.
        await EscribirAsync(v, Boligrafos);
        await TeclaAsync(v, "ArrowRight", Boligrafos);
        await TecleaAsync(v, "r", "ro");
        Assert.Equal("Rojo", await ElegidaAsync(v));
        await v.Pantalla.DispararAsync(await v.Pantalla.PorIdAsync("res-0"), "onclick", conCtrl);
        Assert.True(EnLaTira(await ApartadosAsync(v), Boligrafo("Rojo")));
        await TeclaAsync(v, "Delete-apartado", "ro");
        Assert.Equal("", await ApartadosAsync(v));

        // Sin ninguna a la vista, ni el clic ni Ctrl+clic hacen nada.
        await TecleaAsync(v, "x");
        Assert.Empty(await FichitasAsync(v));
        await v.Pantalla.OprimirAsync(await v.Pantalla.PorIdAsync("res-0"));
        await v.Pantalla.DispararAsync(await v.Pantalla.PorIdAsync("res-0"), "onclick", conCtrl);
        Assert.Equal(3, (await VentaConCopia.RenglonesAsync(v.Pantalla)).Count);
        Assert.Equal("", await ApartadosAsync(v));
        Assert.StartsWith("Ninguno dice «x»", await FiltroAsync(v));
        Assert.Empty(v.Pantalla.Errores);
    }

    /// <summary>
    /// Decisión 4: solo se marca lo que lleva existencia y tiene cero o menos. Un servicio no lleva existencia: no se marca, y su columna
    /// dice «Servicio»; en la misma familia, la mercancía sin ninguna sí (la revisión de la propuesta lo pidió con un servicio de verdad).
    /// </summary>
    [Fact]
    public async Task Un_servicio_en_la_familia_no_se_marca_y_la_mercancia_sin_existencia_si()
    {
        var pagina = new PaginaQueContesta();
        await using var v = await AbrirAsync(pagina);
        await EscribirAsync(v, "enmicado pampano");
        var marcadas = (await v.Pantalla.LeerAsync()).Elementos.Where(e => TieneClase(e, "vn-valor") && TieneClase(e, "sin")).Select(TextoDe);
        Assert.Equal(["6.0"], marcadas);

        await TeclaAsync(v, "ArrowRight", "enmicado pampano");
        Assert.Equal(["1.0", "3.0", "6.0"], await FichitasVisiblesAsync(v));
        Assert.Equal(["6.0"], (await FichitasAsync(v)).Where(f => TieneClase(f, "sin")).Select(TextoDe));
        string Existencia(List<ElementoDibujado> elementos) =>
            TextoDe(elementos.Single(e => e.Clase?.StartsWith("vn-res-exist", StringComparison.Ordinal) == true));
        foreach (var servicio in new[] { "1.0", "3.0" })
        {
            await LlegarAAsync(v, servicio);
            Assert.Equal("vn-valor elegida", (await FichitasAsync(v)).Single(f => TextoDe(f) == servicio).Clase);
            Assert.Equal("Servicio", Existencia((await v.Pantalla.LeerAsync()).Elementos));
        }
        await LlegarAAsync(v, "6.0");
        Assert.Equal("vn-valor elegida sin", (await FichitasAsync(v)).Single(f => TextoDe(f) == "6.0").Clase);
        Assert.Equal("Sin existencia", Existencia((await v.Pantalla.LeerAsync()).Elementos));
        Assert.Empty(v.Pantalla.Errores);
    }

    /// <summary>Apagado (como llega), todo como antes: → despliega un renglón por variante, ↑ ↓ los recorren y Esc cierra.</summary>
    [Fact]
    public async Task Con_el_modo_apagado_la_familia_se_despliega_como_siempre()
    {
        await PrenderAsync(false);
        var pagina = new PaginaQueContesta();
        await using var v = await AbrirAsync(pagina);
        await EscribirAsync(v, Boligrafos);
        var (texto, elementos) = await v.Pantalla.LeerAsync();
        Assert.Contains("→ desplegar · ← cerrar", PantallaSinNavegador.Limpio(texto));
        Assert.DoesNotContain("→ fichitas", PantallaSinNavegador.Limpio(texto));
        Assert.Contains("y 2 más", PantallaSinNavegador.Limpio(texto));
        var fichitas = elementos.Where(e => TieneClase(e, "vn-valor")).ToList();
        Assert.Equal("vn-valor agrega", fichitas[0].Clase);
        Assert.All(fichitas.Skip(1), f => Assert.Equal("vn-valor ", f.Clase));
        Assert.All(fichitas, f => Assert.Null(f.Id));
        Assert.Equal("Ver cada uno con su precio y existencia (→)", elementos.Single(e => e.Clase == "vn-fam-flecha").Atributos.GetValueOrDefault("title"));

        await TeclaAsync(v, "ArrowRight", Boligrafos);
        elementos = (await v.Pantalla.LeerAsync()).Elementos;
        Assert.Equal(10, elementos.Count(e => TieneClase(e, "vn-res-valor")));
        Assert.Empty(await FichitasAsync(v));
        Assert.Contains(elementos, e => TieneClase(e, "vn-res-valor") && TieneClase(e, "activa") && TextoDe(e).Contains("Azul"));
        await TeclaAsync(v, "ArrowDown", "");
        elementos = (await v.Pantalla.LeerAsync()).Elementos;
        Assert.Contains(elementos, e => TieneClase(e, "vn-res-valor") && TieneClase(e, "activa") && TextoDe(e).Contains("Negro"));
        await TeclaAsync(v, "Escape-familia", "");
        Assert.DoesNotContain((await v.Pantalla.LeerAsync()).Elementos, e => TieneClase(e, "vn-res-valor"));
        Assert.Equal(Boligrafos, Cuadro(pagina));
        Assert.Empty(v.Pantalla.Errores);
    }

    /// <summary>
    /// Configuración › Venta y cobro, solo con el teclado: el dueño lo prende desde la venta, queda en la bitácora, viaja con la copia
    /// de la caja y la venta lo usa en cuanto se guarda (la familia desplegada con el modo de antes se cierra).
    /// </summary>
    [Fact]
    public async Task El_interruptor_se_prende_con_el_teclado_y_la_venta_lo_usa_al_momento()
    {
        await PrenderAsync(false);
        var pagina = new PaginaQueContesta();
        await using var v = await AbrirAsync(pagina, ("dueno", "3333"));
        await EscribirAsync(v, Boligrafos);
        await TeclaAsync(v, "ArrowRight", Boligrafos);
        Assert.Contains((await v.Pantalla.LeerAsync()).Elementos, e => TieneClase(e, "vn-res-valor"));

        var p = v.Pantalla;
        await p.OprimirAsync(await p.BotonAsync("Configuración"));
        await p.OprimirAsync(await p.EsperarElementoAsync("cfg-venta"));
        await p.EsperarElementoAsync("aj-variantes-compactas-apagado");
        var renglon = await p.ElementoAsync(e => e.Clase?.Trim() == "vn-ajuste"
            && PantallaSinNavegador.Limpio(e.Texto).StartsWith("Modo compacto de las variantes", StringComparison.Ordinal), "el renglón del interruptor");
        Assert.Contains("Toda la tienda", renglon.Texto);
        Assert.Contains("→ entra a las fichitas", PantallaSinNavegador.Limpio(renglon.Texto));
        Assert.Contains("Las otras cajas lo toman cuando alguien entra a ellas.", PantallaSinNavegador.Limpio(renglon.Texto));
        foreach (var (opcion, elegida) in new[] { ("apagado", "true"), ("prendido", "false") })
        {
            var boton = await p.PorIdAsync($"aj-variantes-compactas-{opcion}");
            Assert.Equal("button", boton.Etiqueta);
            Assert.Equal("radio", boton.Atributos.GetValueOrDefault("role"));
            Assert.False(boton.Desactivado, $"«{opcion}» desactivado");
            Assert.Null(boton.Atributos.GetValueOrDefault("tabindex"));
            Assert.True(boton.Eventos.ContainsKey("onkeydown"), $"«{opcion}» sin flechas");
            Assert.Equal(elegida, boton.Atributos.GetValueOrDefault("aria-checked"));
        }

        // → en «Apagado»: «Prendido», guardado, con el cursor en él; → otra vez no hace nada.
        await p.TeclaAsync("aj-variantes-compactas-apagado", "ArrowRight");
        Assert.True((await ConfiguracionAsync()).VariantesCompactas);
        Assert.Equal("true", (await p.PorIdAsync("aj-variantes-compactas-prendido")).Atributos.GetValueOrDefault("aria-checked"));
        Assert.Contains(pagina.Llamadas, l => l.Funcion == "enfocar" && l.Argumentos?[0] as string == "#aj-variantes-compactas-prendido");
        await p.TeclaAsync("aj-variantes-compactas-prendido", "ArrowRight");
        Assert.True((await ConfiguracionAsync()).VariantesCompactas);
        // La copia de la caja lo trae: sin conexión, sigue igual.
        Assert.True((await _http.GetFromJsonAsync<PaqueteContingenciaDto>($"api/cajas/{_caja.Id}/paquete"))!.Configuracion!.VariantesCompactas);

        // Esc cierra la Configuración: la familia desplegada se cerró y → ya entra a las fichitas.
        await p.Dispatcher.InvokeAsync(() => v.Venta.Tecla("Escape", null));
        await p.EsperarAsync(t => !t.Contains("Modo compacto de las variantes"), "la venta");
        Assert.DoesNotContain((await p.LeerAsync()).Elementos, e => TieneClase(e, "vn-res-valor"));
        await EscribirAsync(v, Boligrafos);
        await TeclaAsync(v, "ArrowRight", Boligrafos);
        Assert.Equal("Azul", await ElegidaAsync(v));
        Assert.DoesNotContain((await p.LeerAsync()).Elementos, e => TieneClase(e, "vn-res-valor"));

        // ← en «Prendido» lo apaga. Cada cambio, en la bitácora a nombre del dueño y de esta caja.
        await TeclaAsync(v, "Escape-familia", "");
        await p.OprimirAsync(await p.BotonAsync("Configuración"));
        await p.OprimirAsync(await p.EsperarElementoAsync("cfg-venta"));
        await p.EsperarElementoAsync("aj-variantes-compactas-prendido");
        await p.TeclaAsync("aj-variantes-compactas-prendido", "ArrowLeft");
        Assert.False((await ConfiguracionAsync()).VariantesCompactas);
        await using var db = _servicio.Base();
        var bitacora = await db.Bitacora.AsNoTracking()
            .Where(b => b.Accion == AccionControlada.ConfigurarTienda && b.CajaId == _caja.Id && b.UsuarioId == _dueno.UsuarioId && b.Resultado == ResultadoBitacora.Hecho)
            .OrderBy(b => b.FechaUtc).Select(b => b.Detalle).ToListAsync();
        Assert.Equal(
            [
                "Configuración de la tienda: Modo compacto de las variantes prendido",
                "Configuración de la tienda: Modo compacto de las variantes apagado",
                "Configuración de la tienda: Modo compacto de las variantes prendido",
                "Configuración de la tienda: Modo compacto de las variantes apagado",
            ],
            bitacora);
        Assert.Empty(p.Errores);
    }
}
