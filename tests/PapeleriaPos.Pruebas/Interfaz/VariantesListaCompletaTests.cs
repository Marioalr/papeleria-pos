using System.Net.Http.Json;
using System.Text.RegularExpressions;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Pruebas.Impresion;

namespace PapeleriaPos.Pruebas.Interfaz;

/// <summary>
/// La lista completa desde el modo compacto (el dueño, 2026-12-07; docs/propuestas/variantes-compactas-lista-completa.md): Mayús+↓ despliega
/// la familia con un renglón por variante y Mayús+↑ regresa a las fichitas. Las teclas, como las manda caja.js: con la lista de familias en
/// la pantalla, Mayús+↑ ↓ llegan como «Shift+ArrowUp» y «Shift+ArrowDown» con lo que hay en el cuadro (dentro de la familia, solo la
/// cantidad), y la venta decide si abren, regresan, no hacen nada o son ↑ ↓. Los mismos productos inventados del modo compacto.
/// </summary>
public sealed partial class VariantesCompactasTests
{
    // ── Lo que se ve en la lista completa ──

    /// <summary>Los renglones de las variantes en la lista completa: llevan su propio id, «completa-renglón-valor».</summary>
    private static async Task<List<ElementoDibujado>> ListaCompletaAsync(VentaConCopia v) =>
        (await v.Pantalla.LeerAsync()).Elementos.Where(e => e.Id?.StartsWith("completa-", StringComparison.Ordinal) == true).ToList();

    /// <summary>Lo primero que dice un renglón de la lista completa: su color (o su medida), sin la etiqueta «más vendido» que va pegada.</summary>
    private static string Primera(ElementoDibujado e) => TextoDe(e).Replace("más vendido", " ").Split(' ', StringSplitOptions.RemoveEmptyEntries)[0];

    /// <summary>La variante con el cursor en la lista completa, o null.</summary>
    private static async Task<string?> CursorAsync(VentaConCopia v) =>
        (await ListaCompletaAsync(v)).Where(e => TieneClase(e, "activa")).Select(Primera).SingleOrDefault();

    private static Task MayusAbajoAsync(VentaConCopia v, string texto) => TeclaAsync(v, "Shift+ArrowDown", texto);

    private static Task MayusArribaAsync(VentaConCopia v, string texto) => TeclaAsync(v, "Shift+ArrowUp", texto);

    private static bool Mostro(PaginaQueContesta pagina, string selector) =>
        pagina.Llamadas.Any(l => l.Funcion == "mostrar" && l.Argumentos?[0] as string == selector);

    /// <summary>
    /// La tabla «Lo que hacen en cada lugar», fuera de la familia: en un renglón suelto, Mayús+↓ y Mayús+↑ son ↓ y ↑; en el renglón de una
    /// familia, Mayús+↑ es ↑ y Mayús+↓ abre la lista completa sin pasar por las fichitas, con el cursor en la que agrega Enter. Cada variante
    /// lleva su código, precio y existencia; el renglón de la familia va sin el contorno de «agrega» y sin «y N más →», y los renglones de la
    /// búsqueda conservan sus id.
    /// </summary>
    [Fact]
    public async Task Fuera_de_la_familia_son_las_flechas_y_en_su_renglon_Mayus_abajo_abre_la_lista_completa()
    {
        var pagina = new PaginaQueContesta();
        await using var v = await AbrirAsync(pagina);
        // «zarcillo», por color: los bolígrafos (res-0), cuatro cordones sueltos (res-1 a res-4) y los listones de 1.0 y de 3.0 (res-5 y res-6).
        const string z = "zarcillo";
        await EscribirAsync(v, z);
        Assert.Equal(3, (await v.Pantalla.LeerAsync()).Elementos.Count(e => TieneClase(e, "agrega")));
        await TeclaAsync(v, "ArrowDown", z);
        await MayusAbajoAsync(v, z);
        Assert.Equal("res-2", await RenglonActivoAsync(v));
        await MayusArribaAsync(v, z);
        await MayusArribaAsync(v, z);
        Assert.Equal("res-0", await RenglonActivoAsync(v));
        // En el renglón de una familia, Mayús+↑ es ↑: del listón de 1.0 sube al último cordón, sin entrar.
        await TeclaAsync(v, "PageDown", z);
        Assert.Equal("res-5", await RenglonActivoAsync(v));
        await MayusArribaAsync(v, z);
        Assert.Equal("res-4", await RenglonActivoAsync(v));
        Assert.Empty(await FichitasAsync(v));
        Assert.Empty(await ListaCompletaAsync(v));

        // Mayús+↓ en el renglón de los bolígrafos: la lista completa, en el azul (el más vendido); el cuadro se queda con la cantidad.
        await TeclaAsync(v, "PageUp", z);
        await MayusAbajoAsync(v, z);
        var completa = await ListaCompletaAsync(v);
        Assert.Equal(10, completa.Count);
        Assert.All(completa, e => Assert.StartsWith("completa-0-", e.Id, StringComparison.Ordinal));
        Assert.Equal(["Azul", "Negro", "Rojo", "Verde"], completa.Take(4).Select(Primera));
        Assert.Equal("Azul", await CursorAsync(v));
        Assert.Empty(await FichitasAsync(v));
        Assert.Equal("", Cuadro(pagina));
        Assert.True(Mostro(pagina, "#completa-0-0"));
        var verde = completa.Single(e => Primera(e) == "Verde");
        Assert.Contains(CodigoDeBoligrafo("Verde"), TextoDe(verde));
        Assert.Contains("$15.00", TextoDe(verde));
        Assert.EndsWith("Sin existencia", TextoDe(verde));

        // Los renglones de la búsqueda siguen siendo res-0 a res-6 (↑ ↓ y «mostrar» los buscan por ese número), y ninguno tiene el cursor.
        var (texto, elementos) = await v.Pantalla.LeerAsync();
        Assert.Equal(Enumerable.Range(0, 7).Select(i => $"res-{i}"),
            elementos.Where(e => e.Id is { } id && Regex.IsMatch(id, @"^res-\d+$")).Select(e => e.Id));
        Assert.Null(await RenglonActivoAsync(v));
        // El renglón de los bolígrafos, sin el contorno (los listones sí lo llevan) ni «y 2 más»; dice cuántos son y cómo regresar.
        Assert.Equal(2, elementos.Count(e => TieneClase(e, "agrega")));
        Assert.DoesNotContain("y 2 más", PantallaSinNavegador.Limpio(texto));
        Assert.Contains("10 colores · Mayús+↑ regresa a las fichitas", PantallaSinNavegador.Limpio(texto));
        Assert.Contains(elementos, e => e.Clase == "vn-fam-flecha" && e.Atributos.GetValueOrDefault("title") as string == "Regresar a las fichitas (Mayús+↑)");
        Assert.StartsWith("Escribe para buscar entre estos colores ↑ ↓ elegir · Mayús+↑ fichitas · Esc regresa a «zarcillo»", await FiltroAsync(v));
        Assert.Contains("→ fichitas · ← → elegir · Mayús+↓ lista completa · Esc regresa", PantallaSinNavegador.Limpio(texto));
        Assert.Empty(await VentaConCopia.RenglonesAsync(v.Pantalla));
        Assert.Empty(v.Pantalla.Errores);
    }

    /// <summary>
    /// En las fichitas, Mayús+↓ abre la lista completa en la elegida y Mayús+↑ no hace nada; en la lista completa, Mayús+↑ regresa a las
    /// fichitas en la del cursor, con la cantidad, y Mayús+↓ no hace nada. Sostenidas (la tecla se repite) no mueven el cursor ni sacan de
    /// la familia. Con el mouse: las dos bandas, la flecha del renglón y un clic en una variante, que la agrega.
    /// </summary>
    [Fact]
    public async Task Sostenidas_no_mueven_el_cursor_y_Mayus_arriba_regresa_a_las_fichitas_en_la_del_cursor()
    {
        var pagina = new PaginaQueContesta();
        await using var v = await AbrirAsync(pagina);
        await EscribirAsync(v, "2*" + Boligrafos);
        await TeclaAsync(v, "ArrowRight", "2*" + Boligrafos);
        Assert.Equal("Azul", await ElegidaAsync(v));
        Assert.Equal("2*", Cuadro(pagina));
        foreach (var _ in Enumerable.Range(0, 5))
            await MayusAbajoAsync(v, "2*");
        Assert.Equal("Azul", await CursorAsync(v));
        Assert.Equal(10, (await ListaCompletaAsync(v)).Count);
        await TeclaAsync(v, "ArrowDown", "2*");
        await TeclaAsync(v, "ArrowDown", "2*");
        Assert.Equal("Rojo", await CursorAsync(v));
        Assert.True(Mostro(pagina, "#completa-0-2"));

        foreach (var _ in Enumerable.Range(0, 5))
            await MayusArribaAsync(v, "2*");
        Assert.Empty(await ListaCompletaAsync(v));
        Assert.Equal(10, (await FichitasAsync(v)).Count);
        Assert.Equal("Rojo", await ElegidaAsync(v));
        Assert.Equal("res-0", await RenglonActivoAsync(v));
        Assert.Equal("2*", Cuadro(pagina));
        Assert.StartsWith("Escribe para buscar entre estos colores ← → elegir · Mayús+↓ lista completa · Esc regresa", await FiltroAsync(v));
        await TeclaAsync(v, "ArrowRight", "2*");
        await MayusAbajoAsync(v, "2*");
        Assert.Equal("Verde", await CursorAsync(v));
        await TeclaAsync(v, "ArrowUp", "2*");

        // Con el mouse.
        await v.Pantalla.OprimirAsync(await v.Pantalla.PorIdAsync("ver-fichitas"));
        Assert.Empty(await ListaCompletaAsync(v));
        Assert.Equal("Rojo", await ElegidaAsync(v));
        await v.Pantalla.OprimirAsync(await v.Pantalla.PorIdAsync("ver-lista-completa"));
        Assert.Equal("Rojo", await CursorAsync(v));
        await v.Pantalla.OprimirAsync(await v.Pantalla.ElementoAsync(e => e.Clase == "vn-fam-flecha"
            && e.Atributos.GetValueOrDefault("title") as string == "Regresar a las fichitas (Mayús+↑)", "la flecha del renglón"));
        Assert.Empty(await ListaCompletaAsync(v));
        Assert.Equal("Rojo", await ElegidaAsync(v));
        Assert.Empty(await VentaConCopia.RenglonesAsync(v.Pantalla));
        await MayusAbajoAsync(v, "2*");
        await v.Pantalla.OprimirAsync(await v.Pantalla.PorIdAsync("completa-0-1"));
        Assert.StartsWith($"2 {Boligrafo("Negro")}", Assert.Single(await VentaConCopia.RenglonesAsync(v.Pantalla)));
        Assert.Empty(await ListaCompletaAsync(v));

        // Mayús+↑ con lo escrito al día: «ro» tecleado justo antes no llegó como «Escribiendo» (caja.js lo deja sin mandar por el camino
        // de ↑ ↓), y aun así las fichitas salen filtradas. En las fichitas, donde no hace nada, también lo pone al día.
        await EscribirAsync(v, Boligrafos);
        await MayusAbajoAsync(v, Boligrafos);
        await MayusArribaAsync(v, "ro");
        Assert.Equal(["Rojo", "Rosa"], await FichitasVisiblesAsync(v));
        Assert.StartsWith("«ro»: 2 de 10", await FiltroAsync(v));
        await MayusArribaAsync(v, "");
        Assert.Equal(10, (await FichitasAsync(v)).Count);
        Assert.Empty(v.Pantalla.Errores);
    }

    /// <summary>
    /// Dentro de la lista completa: en las orillas, la familia se cierra (lo buscado regresa al cuadro) y el cursor da un paso al renglón que
    /// se ve junto: ↑ en la primera, al de la familia; ↓ en la última, al de abajo, y en el último renglón se queda en él. Av Pág y Re Pág van
    /// de cinco en cinco sin salir, ← → no hacen nada y Esc sale de todo.
    /// </summary>
    [Fact]
    public async Task En_la_lista_completa_las_orillas_cierran_la_familia_y_las_paginas_no_salen()
    {
        var pagina = new PaginaQueContesta();
        await using var v = await AbrirAsync(pagina);
        const string z = "zarcillo";
        await EscribirAsync(v, z);
        await MayusAbajoAsync(v, z);
        Assert.Equal("Azul", await CursorAsync(v));
        await TeclaAsync(v, "ArrowUp", "");
        Assert.Empty(await ListaCompletaAsync(v));
        Assert.Empty(await FichitasAsync(v));
        Assert.Equal("res-0", await RenglonActivoAsync(v));
        Assert.Equal(z, Cuadro(pagina));
        Assert.True(Mostro(pagina, "#res-0"));

        await MayusAbajoAsync(v, z);
        var orden = (await ListaCompletaAsync(v)).Select(Primera).ToList();
        await TeclaAsync(v, "PageDown", "");
        Assert.Equal(orden[5], await CursorAsync(v));
        await TeclaAsync(v, "PageDown", "");
        await TeclaAsync(v, "PageDown", "");
        Assert.Equal(orden[9], await CursorAsync(v));
        await TeclaAsync(v, "ArrowRight", "");
        await TeclaAsync(v, "ArrowLeft", "");
        Assert.Equal(orden[9], await CursorAsync(v));
        await TeclaAsync(v, "PageUp", "");
        Assert.Equal(orden[4], await CursorAsync(v));
        await TeclaAsync(v, "PageUp", "");
        await TeclaAsync(v, "PageUp", "");
        Assert.Equal(orden[0], await CursorAsync(v));
        Assert.Equal(10, (await ListaCompletaAsync(v)).Count);
        Assert.Equal("", Cuadro(pagina));

        // ↓ en la última: el primer cordón, con la familia cerrada.
        await TeclaAsync(v, "PageDown", "");
        await TeclaAsync(v, "PageDown", "");
        await TeclaAsync(v, "ArrowDown", "");
        Assert.Empty(await ListaCompletaAsync(v));
        Assert.Equal("res-1", await RenglonActivoAsync(v));
        Assert.Equal(z, Cuadro(pagina));
        Assert.True(Mostro(pagina, "#res-1"));

        // El listón de 3.0 es el último renglón: ↓ más allá de su última variante lo cierra y el cursor se queda en él.
        await TeclaAsync(v, "PageDown", z);
        Assert.Equal("res-6", await RenglonActivoAsync(v));
        await MayusAbajoAsync(v, z);
        Assert.Equal(2, (await ListaCompletaAsync(v)).Count);
        await TeclaAsync(v, "ArrowDown", "");
        await TeclaAsync(v, "ArrowDown", "");
        Assert.Empty(await ListaCompletaAsync(v));
        Assert.Equal("res-6", await RenglonActivoAsync(v));

        // Esc sale de todo: lo buscado regresa al cuadro y la lista se queda.
        await MayusAbajoAsync(v, z);
        await TeclaAsync(v, "Escape-familia", "");
        Assert.Empty(await ListaCompletaAsync(v));
        Assert.Empty(await FichitasAsync(v));
        Assert.Equal(z, Cuadro(pagina));
        Assert.Equal("res-6", await RenglonActivoAsync(v));
        Assert.Empty(await VentaConCopia.RenglonesAsync(v.Pantalla));
        Assert.Empty(v.Pantalla.Errores);
    }

    /// <summary>
    /// Enter, Ctrl+Enter con su globito, Supr, el lector y la foto usan la variante del cursor, y la cantidad escrita a paso de persona no
    /// lo mueve: «3» las tapa todas y con «3*» regresa a la misma, como en las fichitas.
    /// </summary>
    [Fact]
    public async Task En_la_lista_completa_todo_usa_la_del_cursor_y_la_cantidad_no_lo_mueve()
    {
        // El rojo con foto, para la foto en grande (los demás no tienen).
        var rojo = _boligrafos["Rojo"].Id!.Value;
        Assert.True((await _http.PutAsJsonAsync($"api/fotos/{rojo}",
            new SolicitudFoto(_dueno.UsuarioId, _caja.SucursalId, Convert.ToBase64String(ImagenesDePrueba.Foto(800, 600))))).IsSuccessStatusCode);
        var pagina = new PaginaQueContesta();
        await using var v = await AbrirAsync(pagina);
        await VentaConCopia.EsperarAsync(() => v.Contingencia.Fotos.Direccion(rojo) is not null && v.Contingencia.Fotos.Faltan == 0, "la foto en la caja");
        await EscribirAsync(v, Boligrafos);
        await MayusAbajoAsync(v, Boligrafos);
        await TeclaAsync(v, "ArrowDown", "");
        await TeclaAsync(v, "ArrowDown", "");
        Assert.Equal("Rojo", await CursorAsync(v));
        await TecleaAsync(v, "3");
        Assert.Empty(await ListaCompletaAsync(v));
        Assert.StartsWith("Ninguno dice «3»", await FiltroAsync(v));
        await TecleaAsync(v, "3*");
        Assert.Equal("Rojo", await CursorAsync(v));
        Assert.Equal(10, (await ListaCompletaAsync(v)).Count);
        await TeclaAsync(v, "Ctrl+Enter", "3*");
        Assert.True(EnLaTira(await ApartadosAsync(v), $"3× {Boligrafo("Rojo")}"));
        Assert.Equal("Rojo", await CursorAsync(v));
        // El globito va en su renglón de la lista.
        Assert.Matches(@"^1\s*Rojo", PantallaSinNavegador.Limpio((await ListaCompletaAsync(v)).Single(e => TieneClase(e, "activa")).Texto));

        // Borrar la cantidad tampoco lo mueve; ↓ y Ctrl+Enter aparta el verde, y Supr lo quita.
        await TecleaAsync(v, "3", "");
        Assert.Equal("Rojo", await CursorAsync(v));
        await TeclaAsync(v, "ArrowDown", "");
        await TeclaAsync(v, "Ctrl+Enter", "");
        Assert.True(EnLaTira(await ApartadosAsync(v), Boligrafo("Verde")));
        await TeclaAsync(v, "Delete-apartado", "");
        Assert.False(EnLaTira(await ApartadosAsync(v), Boligrafo("Verde")));

        // La foto es la del cursor: el verde no tiene, y lo dice. La del rojo sí, y sigue al cursor con ↑ ↓; Esc la cierra y la lista se queda.
        await TeclaAsync(v, "Ctrl+Espacio", "");
        Assert.DoesNotContain((await v.Pantalla.LeerAsync()).Elementos, e => e.Id == "foto-grande");
        Assert.Contains("Este producto no tiene foto.", PantallaSinNavegador.Limpio(await v.Pantalla.TextoAsync()));
        await TeclaAsync(v, "ArrowUp", "");
        await TeclaAsync(v, "Ctrl+Espacio", "");
        Assert.Contains(Boligrafo("Rojo"), (await v.Pantalla.PorIdAsync("foto-grande")).Texto);
        await TeclaAsync(v, "ArrowUp", "");
        Assert.Contains(Boligrafo("Negro"), (await v.Pantalla.PorIdAsync("foto-grande")).Texto);
        Assert.Equal("Negro", await CursorAsync(v));
        await TeclaAsync(v, "ArrowDown", "");
        await TeclaAsync(v, "Escape-foto", "");
        Assert.DoesNotContain((await v.Pantalla.LeerAsync()).Elementos, e => e.Id == "foto-grande");
        Assert.Equal("Rojo", await CursorAsync(v));

        // Enter con apartados agrega solo los apartados.
        await TeclaAsync(v, "ArrowDown", "");
        await v.EscanearAsync("");
        Assert.StartsWith($"3 {Boligrafo("Rojo")}", Assert.Single(await VentaConCopia.RenglonesAsync(v.Pantalla)));
        Assert.Empty(await ListaCompletaAsync(v));

        // Sin apartados, Enter agrega la del cursor; y lo que lee el lector entra por su código.
        await EscribirAsync(v, Boligrafos);
        await MayusAbajoAsync(v, Boligrafos);
        await TeclaAsync(v, "PageUp", "");
        await TeclaAsync(v, "ArrowDown", "");
        Assert.Equal("Negro", await CursorAsync(v));
        await v.EscanearAsync("");
        Assert.Contains(await VentaConCopia.RenglonesAsync(v.Pantalla), r => r.StartsWith($"1 {Boligrafo("Negro")}", StringComparison.Ordinal));
        await EscribirAsync(v, Boligrafos);
        await MayusAbajoAsync(v, Boligrafos);
        await v.Pantalla.Dispatcher.InvokeAsync(() => v.Venta.Escaneado(CodigoDeBoligrafo("Morado"), delLector: true));
        var renglones = await VentaConCopia.RenglonesAsync(v.Pantalla);
        Assert.Equal(3, renglones.Count);
        Assert.Contains(renglones, r => r.StartsWith($"1 {Boligrafo("Morado")}", StringComparison.Ordinal));
        Assert.Empty(v.Pantalla.Errores);
    }

    /// <summary>Tab y Mayús+Tab en la lista completa: como desde las fichitas, la familia se cierra y la lista se agrupa por el otro eje.</summary>
    [Fact]
    public async Task Tab_en_la_lista_completa_sale_y_despliega_por_el_otro_eje()
    {
        var pagina = new PaginaQueContesta();
        await using var v = await AbrirAsync(pagina);
        const string l = "liston zarcillo";
        await EscribirAsync(v, l);
        await MayusAbajoAsync(v, l);
        var antes = (await ListaCompletaAsync(v)).Select(Primera).ToList();
        Assert.Equal(2, antes.Count);

        await TeclaAsync(v, "Tab", "");
        Assert.Empty(await ListaCompletaAsync(v));
        Assert.Empty(await FichitasAsync(v));
        Assert.Equal(l, Cuadro(pagina));
        Assert.Equal("res-0", await RenglonActivoAsync(v));
        await MayusAbajoAsync(v, l);
        var despues = (await ListaCompletaAsync(v)).Select(Primera).ToList();
        Assert.Equal(2, despues.Count);
        Assert.Empty(antes.Intersect(despues));

        await TeclaAsync(v, "Shift+Tab", "");
        Assert.Empty(await ListaCompletaAsync(v));
        await MayusAbajoAsync(v, l);
        Assert.Equal(antes, (await ListaCompletaAsync(v)).Select(Primera));
        Assert.Empty(v.Pantalla.Errores);
    }

    /// <summary>Con el modo apagado, Mayús+↓ y Mayús+↑ son ↓ y ↑, como hoy: en los renglones y dentro de una familia desplegada.</summary>
    [Fact]
    public async Task Con_el_modo_apagado_Mayus_abajo_y_arriba_son_las_flechas_de_siempre()
    {
        await PrenderAsync(false);
        var pagina = new PaginaQueContesta();
        await using var v = await AbrirAsync(pagina);
        const string z = "zarcillo";
        await EscribirAsync(v, z);
        await MayusAbajoAsync(v, z);
        Assert.Equal("res-1", await RenglonActivoAsync(v));
        await MayusArribaAsync(v, z);
        Assert.Equal("res-0", await RenglonActivoAsync(v));
        Assert.DoesNotContain((await v.Pantalla.LeerAsync()).Elementos, e => TieneClase(e, "vn-res-valor"));

        // Desplegada con →: recorren sus valores (res-1 es el azul, res-2 el negro) y suben hasta el renglón de la familia, que sigue abierta.
        await TeclaAsync(v, "ArrowRight", z);
        Assert.Equal("res-1", await RenglonActivoAsync(v));
        await MayusAbajoAsync(v, "");
        Assert.Equal("res-2", await RenglonActivoAsync(v));
        Assert.StartsWith("Negro", TextoDe(await v.Pantalla.PorIdAsync("res-2")));
        await MayusArribaAsync(v, "");
        await MayusArribaAsync(v, "");
        Assert.Equal("res-0", await RenglonActivoAsync(v));
        Assert.Equal(10, (await v.Pantalla.LeerAsync()).Elementos.Count(e => TieneClase(e, "vn-res-valor")));
        Assert.Empty(await ListaCompletaAsync(v));
        Assert.Empty(await FichitasAsync(v));
        Assert.Empty(v.Pantalla.Errores);
    }

    /// <summary>
    /// Mayús+↓ que llega justo después de escribir, antes que la lista nueva (la de la pantalla es de otro texto): busca y mueve, como ↓, y
    /// no abre la familia que tenía el cursor en la lista de antes. Con «/» en el cuadro, recorre las acciones como ↓.
    /// </summary>
    [Fact]
    public async Task Recien_escrito_o_con_la_diagonal_Mayus_abajo_es_abajo()
    {
        var pagina = new PaginaQueContesta();
        await using var v = await AbrirAsync(pagina);
        // En la pantalla, la lista de los bolígrafos con el cursor en su renglón; el cuadro ya dice «zarcillo».
        await EscribirAsync(v, Boligrafos);
        Assert.Equal("res-0", await RenglonActivoAsync(v));
        await MayusAbajoAsync(v, "zarcillo");
        Assert.Empty(await ListaCompletaAsync(v));
        Assert.Empty(await FichitasAsync(v));
        Assert.Equal("res-1", await RenglonActivoAsync(v));
        Assert.Equal(7, (await v.Pantalla.LeerAsync()).Elementos.Count(e => e.Id is { } id && Regex.IsMatch(id, @"^res-\d+$")));

        // «/»: las acciones, igual que con ↓.
        await MayusAbajoAsync(v, "/");
        var conMayus = (await v.Pantalla.LeerAsync()).Elementos.SingleOrDefault(e => e.Id?.StartsWith("acc-", StringComparison.Ordinal) == true && TieneClase(e, "activa"))?.Id;
        Assert.NotNull(conMayus);
        Assert.Empty(await ListaCompletaAsync(v));
        await TeclaAsync(v, "Escape", "/");
        await TeclaAsync(v, "ArrowDown", "/");
        var sinMayus = (await v.Pantalla.LeerAsync()).Elementos.SingleOrDefault(e => e.Id?.StartsWith("acc-", StringComparison.Ordinal) == true && TieneClase(e, "activa"))?.Id;
        Assert.Equal(sinMayus, conMayus);
        Assert.Empty(v.Pantalla.Errores);
    }

    /// <summary>
    /// El modo se apaga con la lista completa abierta (la Configuración de esta caja, que la venta vuelve a leer al guardar; en las otras
    /// cajas llega cuando alguien entra, con la venta nueva): la familia se cierra con lo buscado de regreso en el cuadro. Prendido otra
    /// vez, → entra a las fichitas y no a la lista completa.
    /// </summary>
    [Fact]
    public async Task Si_se_apaga_el_modo_con_la_lista_completa_abierta_la_familia_se_cierra()
    {
        var pagina = new PaginaQueContesta();
        await using var v = await AbrirAsync(pagina, ("dueno", "3333"));
        var p = v.Pantalla;
        await EscribirAsync(v, Boligrafos);
        await MayusAbajoAsync(v, Boligrafos);
        await TeclaAsync(v, "ArrowDown", "");
        Assert.Equal("Negro", await CursorAsync(v));

        async Task CambiarAsync(string de, string tecla)
        {
            await p.OprimirAsync(await p.BotonAsync("Configuración"));
            await p.OprimirAsync(await p.EsperarElementoAsync("cfg-venta"));
            await p.EsperarElementoAsync($"aj-variantes-compactas-{de}");
            await p.TeclaAsync($"aj-variantes-compactas-{de}", tecla);
            await p.Dispatcher.InvokeAsync(() => v.Venta.Tecla("Escape", null));
            await p.EsperarAsync(t => !t.Contains("Modo compacto de las variantes"), "la venta");
        }

        await CambiarAsync("prendido", "ArrowLeft");
        Assert.False((await ConfiguracionAsync()).VariantesCompactas);
        Assert.Empty(await ListaCompletaAsync(v));
        Assert.DoesNotContain((await p.LeerAsync()).Elementos, e => TieneClase(e, "vn-res-valor"));
        Assert.Equal(Boligrafos, Cuadro(pagina));

        await CambiarAsync("apagado", "ArrowRight");
        Assert.True((await ConfiguracionAsync()).VariantesCompactas);
        await EscribirAsync(v, Boligrafos);
        await TeclaAsync(v, "ArrowRight", Boligrafos);
        Assert.Equal("Azul", await ElegidaAsync(v));
        Assert.Empty(await ListaCompletaAsync(v));
        Assert.Empty(p.Errores);
    }
}
