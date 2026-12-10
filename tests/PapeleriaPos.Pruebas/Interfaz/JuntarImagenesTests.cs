using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Interfaz.Componentes;
using PapeleriaPos.Nucleo.Imagenes;

namespace PapeleriaPos.Pruebas.Interfaz;

/// <summary>
/// La ventanita de «Juntar imágenes para Word» (docs/propuestas/juntar-imagenes-interfaz.md), sin mouse: el cursor empieza en el número,
/// Enter copia, Alt+A/N/H cambian el modo, en las miniaturas se reordena, quita, gira y deshace, y Esc pregunta antes de borrar más de 3.
/// </summary>
public class JuntarImagenesTests
{
    private sealed class JuntadasDePrueba(params (int Ancho, int Alto)[] medidas) : IJuntarImagenes
    {
        public IReadOnlyList<ImagenEnLaVentanita> Imagenes { get; init; } =
            medidas.Select(m => new ImagenEnLaVentanita("data:image/jpeg;base64,", "data:image/jpeg;base64,", m.Ancho, m.Alto)).ToList();
        public int Repetidas { get; init; }
        public bool SonCapturas { get; init; }
        public IReadOnlyList<ImagenOrdenada>? Orden { get; init; }
        public AjustesDeJuntarImagenes Ajustes { get; init; } = new();
        public bool HayWord { get; init; } = true;
        public List<(string Que, IReadOnlyList<ImagenOrdenada> Orden, AjustesDeJuntarImagenes? Ajustes)> Pedidos { get; } = [];

        public Task CopiarAsync(IReadOnlyList<ImagenOrdenada> orden, AjustesDeJuntarImagenes ajustes)
        {
            Pedidos.Add(("copiar", orden, ajustes));
            return Task.CompletedTask;
        }

        public Task AbrirEnWordAsync(IReadOnlyList<ImagenOrdenada> orden, AjustesDeJuntarImagenes ajustes)
        {
            Pedidos.Add(("abrir", orden, ajustes));
            return Task.CompletedTask;
        }

        public void JuntarMas(IReadOnlyList<ImagenOrdenada> orden, AjustesDeJuntarImagenes ajustes) => Pedidos.Add(("mas", orden, ajustes));

        /// <summary>La F: las de índice par salen sin fondo; las impares, «no encontré a una persona».</summary>
        public List<int> SinFondoPedidas { get; } = [];

        public Task<FondoDeUnaJuntada> QuitarFondoAsync(int indice)
        {
            SinFondoPedidas.Add(indice);
            return Task.FromResult(indice % 2 == 0
                ? new FondoDeUnaJuntada(new ImagenEnLaVentanita("data:image/jpeg;base64,sinfondo", "data:image/jpeg;base64,sinfondo", Imagenes[indice].AnchoPx, Imagenes[indice].AltoPx), null)
                : new FondoDeUnaJuntada(null, "no encontré a una persona."));
        }

        public void Cancelar() => Pedidos.Add(("cancelar", [], null));

        public void Minimizar() => Pedidos.Add(("minimizar", [], null));

        public void Recordar(AjustesDeJuntarImagenes ajustes) => Pedidos.Add(("recordar", [], ajustes));
    }

    private sealed record Abierta(PantallaSinNavegador Pantalla, JuntarImagenes Ventanita, JuntadasDePrueba Juntadas, PaginaQueContesta Pagina) : IAsyncDisposable
    {
        public Task TeclaAsync(string tecla, bool alt = false, bool ctrl = false, string? donde = "") =>
            Pantalla.Dispatcher.InvokeAsync(() => Ventanita.TeclaAsync(tecla, alt, ctrl, donde));

        public Task MiniaturaAsync(string tecla, bool alt = false, bool ctrl = false) => TeclaAsync(tecla, alt, ctrl, "miniaturas");

        public string? UltimoFoco => Pagina.Llamadas.LastOrDefault(l => l.Funcion == "enfocar").Argumentos?[0] as string;

        public async ValueTask DisposeAsync() => await Pantalla.DisposeAsync();
    }

    private static async Task<Abierta> AbrirAsync(JuntadasDePrueba juntadas)
    {
        var pagina = new PaginaQueContesta();
        var servicios = new ServiceCollection()
            .AddSingleton<IJSRuntime>(pagina)
            .AddSingleton<IJuntarImagenes>(juntadas)
            .AddScoped<ModuloJuntar>()
            .BuildServiceProvider();
        var pantalla = new PantallaSinNavegador(servicios);
        var ventanita = await pantalla.AbrirAsync<JuntarImagenes>([]);
        return new Abierta(pantalla, ventanita, juntadas, pagina);
    }

    private static JuntadasDePrueba Capturas(int cuantas) => new(Enumerable.Range(0, cuantas).Select(_ => (1080, 2340)).ToArray());

    [Fact]
    public async Task Abre_con_el_cursor_en_el_numero_y_Enter_copia_con_el_alto_escrito()
    {
        await using var a = await AbrirAsync(Capturas(24));
        Assert.Equal("#jn-num", a.UltimoFoco);
        Assert.Contains("24 imágenes", await a.Pantalla.TextoAsync());
        Assert.Equal("5", (await a.Pantalla.PorIdAsync("jn-num")).Valor);

        await a.Pantalla.EscribirAsync("jn-num", "6");
        Assert.StartsWith("Salen ", a.Ventanita.Resultado);
        await a.TeclaAsync("Enter");

        var (que, orden, ajustes) = Assert.Single(a.Juntadas.Pedidos);
        Assert.Equal("copiar", que);
        Assert.Equal(6, ajustes!.Alto);
        Assert.Equal(Enumerable.Range(0, 24), orden.Select(o => o.Indice));
        Assert.Empty(a.Pantalla.Errores);
    }

    [Fact]
    public async Task Enter_en_un_boton_o_en_una_lista_no_copia()
    {
        await using var a = await AbrirAsync(Capturas(3));
        await a.TeclaAsync("Enter", donde: "boton");
        await a.TeclaAsync("Enter", donde: "lista");
        await a.MiniaturaAsync("Enter");
        Assert.Empty(a.Juntadas.Pedidos);
    }

    [Fact]
    public async Task Alt_H_cambia_a_en_hojas_y_dice_de_que_alto_salen()
    {
        await using var a = await AbrirAsync(Capturas(24));
        await a.TeclaAsync("h", alt: true);
        Assert.Equal(ModoDelTamano.EnHojas, a.Ventanita.Ajustes.Modo);
        Assert.Equal("#jn-num", a.UltimoFoco);
        Assert.Equal("1", (await a.Pantalla.PorIdAsync("jn-num")).Valor);
        Assert.Matches(@"^Salen de [\d.]+ cm de alto · 1 hoja$", a.Ventanita.Resultado);

        await a.Pantalla.EscribirAsync("jn-num", "2");
        Assert.Matches(@"^Salen de [\d.]+ cm de alto · 2 hojas$", a.Ventanita.Resultado);
        // Cada modo guarda su número: de regreso en Alto siguen los 5 cm.
        await a.TeclaAsync("a", alt: true);
        Assert.Equal("5", (await a.Pantalla.PorIdAsync("jn-num")).Valor);
        Assert.Equal(2, a.Ventanita.Ajustes.Hojas);
    }

    [Fact]
    public async Task Sin_numero_no_copia_y_lo_dice()
    {
        await using var a = await AbrirAsync(Capturas(3));
        await a.Pantalla.EscribirAsync("jn-num", "");
        Assert.Equal("Escribe el alto, el ancho o los dos", a.Ventanita.Resultado);
        Assert.True((await a.Pantalla.PorIdAsync("jn-copiar")).Desactivado);
        await a.TeclaAsync("Enter");
        Assert.Empty(a.Juntadas.Pedidos);
    }

    // ── Medidas (el dueño, 2026-12-09): el alto, el ancho o los dos ──

    [Fact]
    public async Task En_medidas_con_el_alto_y_el_ancho_quedan_justo_de_esa_medida_y_con_uno_no_se_deforman()
    {
        // Una alta (1 × 2) y una acostada (2 × 1).
        await using var a = await AbrirAsync(new JuntadasDePrueba((1000, 2000), (2000, 1000)));
        Assert.Equal("5", (await a.Pantalla.PorIdAsync("jn-num")).Valor);
        Assert.Equal("", (await a.Pantalla.PorIdAsync("jn-ancho")).Valor);
        Assert.Contains("Con una sola medida no se deforman", await a.Pantalla.TextoAsync());

        // Alt+N: sigue en «Medidas», el cursor al ancho y el alto se queda.
        await a.TeclaAsync("n", alt: true);
        Assert.Equal("#jn-ancho", a.UltimoFoco);
        Assert.Equal("5", (await a.Pantalla.PorIdAsync("jn-num")).Valor);
        await a.Pantalla.EscribirAsync("jn-ancho", "8");
        Assert.Equal(ModoDelTamano.AltoYAncho, a.Ventanita.Ajustes.Modo);
        Assert.All(a.Ventanita.Acomodo!.Piezas, p => Assert.Equal((5.0, 8.0), (Math.Round(p.Alto, 6), Math.Round(p.Ancho, 6))));
        Assert.Contains("aunque se deformen", await a.Pantalla.TextoAsync());
        // A la vista, en la línea del resultado: las dos cambian de proporción.
        Assert.EndsWith(" · 2 se deforman", a.Ventanita.Resultado);
        await a.TeclaAsync("Enter");
        var (_, _, ajustes) = Assert.Single(a.Juntadas.Pedidos);
        Assert.Equal((ModoDelTamano.AltoYAncho, 5.0, 8.0), (ajustes!.Modo, ajustes.Alto, ajustes.Ancho));

        // Sin el alto: solo el ancho, cada una con su proporción.
        await a.Pantalla.EscribirAsync("jn-num", "");
        Assert.Equal(ModoDelTamano.Ancho, a.Ventanita.Ajustes.Modo);
        Assert.DoesNotContain("deform", a.Ventanita.Resultado);
        Assert.Equal(16, a.Ventanita.Acomodo!.Piezas[0].Alto, 6);
        Assert.Equal(4, a.Ventanita.Acomodo!.Piezas[1].Alto, 6);

        // Sin ninguno: no hay qué copiar.
        await a.Pantalla.EscribirAsync("jn-ancho", "");
        Assert.Equal("Escribe el alto, el ancho o los dos", a.Ventanita.Resultado);
        Assert.True((await a.Pantalla.PorIdAsync("jn-copiar")).Desactivado);

        // Solo el alto otra vez: como siempre.
        await a.Pantalla.EscribirAsync("jn-num", "6");
        Assert.Equal(ModoDelTamano.Alto, a.Ventanita.Ajustes.Modo);
        Assert.Equal(3, a.Ventanita.Acomodo!.Piezas[0].Ancho, 6);
        Assert.Empty(a.Pantalla.Errores);
    }

    [Fact]
    public async Task Medidas_regresa_como_se_dejo_despues_de_en_hojas_y_su_boton_no_borra_lo_escrito()
    {
        await using var a = await AbrirAsync(Capturas(3));
        await a.TeclaAsync("n", alt: true);
        await a.Pantalla.EscribirAsync("jn-ancho", "4");
        await a.TeclaAsync("h", alt: true);
        Assert.Equal(ModoDelTamano.EnHojas, a.Ventanita.Ajustes.Modo);
        Assert.DoesNotContain((await a.Pantalla.LeerAsync()).Elementos, e => e.Id == "jn-ancho");

        // Alt+A regresa a «Medidas» con las dos, el cursor en el alto.
        await a.TeclaAsync("a", alt: true);
        Assert.Equal(ModoDelTamano.AltoYAncho, a.Ventanita.Ajustes.Modo);
        Assert.Equal(("5", "4"), ((await a.Pantalla.PorIdAsync("jn-num")).Valor, (await a.Pantalla.PorIdAsync("jn-ancho")).Valor));
        Assert.Equal("#jn-num", a.UltimoFoco);

        // El botón «Medidas», ya en Medidas, no cambia nada de lo escrito.
        await a.Pantalla.OprimirAsync(await a.Pantalla.PorIdAsync("jn-modo-Medidas"));
        Assert.Equal(("5", "4"), ((await a.Pantalla.PorIdAsync("jn-num")).Valor, (await a.Pantalla.PorIdAsync("jn-ancho")).Valor));
        Assert.Equal("true", (await a.Pantalla.PorIdAsync("jn-modo-Medidas")).Atributos["aria-pressed"]?.ToString());
    }

    [Fact]
    public async Task Una_junta_nueva_despues_de_una_con_alto_y_ancho_abre_solo_con_el_alto()
    {
        // El dueño (2026-12-09): la siguiente no abre deformando.
        var conLasDos = new AjustesDeJuntarImagenes { Modo = ModoDelTamano.AltoYAncho, ModoDeLasMedidas = ModoDelTamano.AltoYAncho, Alto = 5, Ancho = 8 };
        await using (var a = await AbrirAsync(new JuntadasDePrueba((100, 200), (200, 100)) { Ajustes = conLasDos }))
        {
            Assert.Equal(ModoDelTamano.Alto, a.Ventanita.Ajustes.Modo);
            Assert.Equal(("5", ""), ((await a.Pantalla.PorIdAsync("jn-num")).Valor, (await a.Pantalla.PorIdAsync("jn-ancho")).Valor));
            Assert.DoesNotContain("deform", a.Ventanita.Resultado);
        }
        // Igual si se dejó en En hojas después de usar las dos: al regresar a Medidas, solo el alto.
        await using (var a = await AbrirAsync(new JuntadasDePrueba((100, 200)) { Ajustes = conLasDos with { Modo = ModoDelTamano.EnHojas } }))
        {
            await a.TeclaAsync("a", alt: true);
            Assert.Equal(ModoDelTamano.Alto, a.Ventanita.Ajustes.Modo);
            Assert.Equal("", (await a.Pantalla.PorIdAsync("jn-ancho")).Valor);
        }
        // Al seguir la misma junta («Juntar más»), se queda como estaba.
        await using (var a = await AbrirAsync(new JuntadasDePrueba((100, 200), (200, 100)) { Ajustes = conLasDos, Orden = [new(0, 0)] }))
        {
            Assert.Equal(ModoDelTamano.AltoYAncho, a.Ventanita.Ajustes.Modo);
            Assert.Equal(("5", "8"), ((await a.Pantalla.PorIdAsync("jn-num")).Valor, (await a.Pantalla.PorIdAsync("jn-ancho")).Valor));
            Assert.EndsWith(" · 2 se deforman", a.Ventanita.Resultado);
        }
    }

    [Fact]
    public async Task Con_alto_y_ancho_de_su_misma_proporcion_no_dice_que_se_deformen()
    {
        await using var a = await AbrirAsync(new JuntadasDePrueba((1000, 1000), (500, 500)));
        await a.TeclaAsync("n", alt: true);
        await a.Pantalla.EscribirAsync("jn-ancho", "5");
        Assert.Equal(ModoDelTamano.AltoYAncho, a.Ventanita.Ajustes.Modo);
        Assert.DoesNotContain("deform", a.Ventanita.Resultado);
    }

    [Fact]
    public async Task Con_ajustes_de_antes_solo_con_el_ancho_medidas_regresa_con_el_ancho_sin_escribir_nada()
    {
        // Guardados antes de «Medidas»: con el ancho y sin ModoDeLasMedidas (que entonces vale Alto).
        await using var a = await AbrirAsync(new JuntadasDePrueba((100, 200), (200, 100))
        {
            Ajustes = new AjustesDeJuntarImagenes { Modo = ModoDelTamano.Ancho, Ancho = 7 },
        });
        await a.TeclaAsync("h", alt: true);
        await a.TeclaAsync("n", alt: true);
        Assert.Equal(ModoDelTamano.Ancho, a.Ventanita.Ajustes.Modo);
        Assert.Equal(("", "7"), ((await a.Pantalla.PorIdAsync("jn-num")).Valor, (await a.Pantalla.PorIdAsync("jn-ancho")).Valor));
        Assert.Equal("#jn-ancho", a.UltimoFoco);
        // Y con Alt+A desde Por hoja, igual: el ancho, aunque el cursor vaya al alto.
        await a.TeclaAsync("p", alt: true);
        await a.TeclaAsync("a", alt: true);
        Assert.Equal(ModoDelTamano.Ancho, a.Ventanita.Ajustes.Modo);
        Assert.Equal(("", "7"), ((await a.Pantalla.PorIdAsync("jn-num")).Valor, (await a.Pantalla.PorIdAsync("jn-ancho")).Valor));
    }

    [Fact]
    public async Task En_las_miniaturas_se_reordena_quita_gira_y_deshace_con_el_teclado()
    {
        await using var a = await AbrirAsync(Capturas(5));
        await a.MiniaturaAsync("ArrowRight");
        Assert.Equal(1, a.Ventanita.Foco);
        // Alt+→ lleva la segunda al tercer lugar.
        await a.MiniaturaAsync("ArrowRight", alt: true);
        Assert.Equal([0, 2, 1, 3, 4], a.Ventanita.Orden.Select(o => o.Indice));
        Assert.Equal(2, a.Ventanita.Foco);
        await a.MiniaturaAsync("r");
        Assert.Equal(90, a.Ventanita.Orden[2].Giro);
        // Girada, la captura queda acostada: más ancha que alta.
        var pieza = a.Ventanita.Acomodo!.Piezas[2];
        Assert.True(pieza.Ancho > pieza.Alto);
        await a.MiniaturaAsync("Delete");
        Assert.Equal([0, 2, 3, 4], a.Ventanita.Orden.Select(o => o.Indice));
        Assert.Contains("4 imágenes · 1 quitada", await a.Pantalla.TextoAsync());

        await a.MiniaturaAsync("z", ctrl: true);
        Assert.Equal([0, 2, 1, 3, 4], a.Ventanita.Orden.Select(o => o.Indice));
        await a.MiniaturaAsync("z", ctrl: true);
        Assert.Equal(0, a.Ventanita.Orden[2].Giro);
        await a.MiniaturaAsync("z", ctrl: true);
        Assert.Equal([0, 1, 2, 3, 4], a.Ventanita.Orden.Select(o => o.Indice));

        await a.TeclaAsync("Enter");
        Assert.Equal([0, 1, 2, 3, 4], Assert.Single(a.Juntadas.Pedidos).Orden.Select(o => o.Indice));
    }

    [Fact]
    public async Task Espacio_la_ensena_grande_y_Esc_la_cierra_sin_cancelar()
    {
        await using var a = await AbrirAsync(Capturas(5));
        await a.MiniaturaAsync(" ");
        Assert.Contains("Imagen 1 de 5 · 1080 × 2340 píxeles", await a.Pantalla.TextoAsync());
        await a.TeclaAsync("Escape");
        Assert.DoesNotContain("Espacio o Esc para cerrar", await a.Pantalla.TextoAsync());
        Assert.Empty(a.Juntadas.Pedidos);
    }

    [Fact]
    public async Task Esc_con_mas_de_tres_pregunta_y_Enter_borra()
    {
        await using var a = await AbrirAsync(Capturas(24));
        await a.TeclaAsync("Escape");
        Assert.Contains("¿Borrar las 24 imágenes?", await a.Pantalla.TextoAsync());
        Assert.Equal("#jn-si-borrar", a.UltimoFoco);
        Assert.Empty(a.Juntadas.Pedidos);
        await a.TeclaAsync("Escape");
        Assert.DoesNotContain("¿Borrar", await a.Pantalla.TextoAsync());
        Assert.Equal("#jn-num", a.UltimoFoco);

        await a.TeclaAsync("Escape");
        await a.TeclaAsync("Enter");
        Assert.Equal("cancelar", Assert.Single(a.Juntadas.Pedidos).Que);
    }

    [Fact]
    public async Task Esc_con_tres_o_menos_cancela_sin_preguntar()
    {
        await using var a = await AbrirAsync(Capturas(3));
        await a.TeclaAsync("Escape");
        Assert.Equal("cancelar", Assert.Single(a.Juntadas.Pedidos).Que);
    }

    [Fact]
    public async Task Ctrl_O_abre_en_Word_y_sin_Word_no()
    {
        await using (var a = await AbrirAsync(Capturas(3)))
        {
            await a.TeclaAsync("o", ctrl: true);
            Assert.Equal("abrir", Assert.Single(a.Juntadas.Pedidos).Que);
        }
        await using (var b = await AbrirAsync(new JuntadasDePrueba((800, 600)) { HayWord = false }))
        {
            await b.TeclaAsync("o", ctrl: true);
            Assert.Empty(b.Juntadas.Pedidos);
            Assert.True((await b.Pantalla.PorIdAsync("jn-abrir")).Desactivado);
            Assert.Contains("No encontré Word en esta PC", await b.Pantalla.TextoAsync());
        }
    }

    [Fact]
    public async Task Avisa_las_borrosas_y_las_que_no_caben_a_lo_ancho()
    {
        await using var a = await AbrirAsync(new JuntadasDePrueba((1080, 2340), (240, 240), (1600, 400), (160, 160)));
        var avisos = PantallaSinNavegador.Limpio((await a.Pantalla.PorIdAsync("jn-avisos")).Texto);
        Assert.Contains("⚠ 2 se verán borrosas La 2 y la 4", avisos);
        Assert.Contains("↔ 1 no cabe completa", avisos);
    }

    [Fact]
    public async Task Al_juntar_mas_regresa_con_el_mismo_orden_y_las_nuevas_al_final()
    {
        var juntadas = new JuntadasDePrueba((100, 100), (200, 200), (300, 300), (400, 400))
        {
            Orden = [new(2, 90), new(0, 0)],
            Repetidas = 1,
            Ajustes = new AjustesDeJuntarImagenes { Modo = ModoDelTamano.Ancho, Ancho = 7 },
        };
        await using var a = await AbrirAsync(juntadas);
        Assert.Equal([(2, 90), (0, 0), (1, 0), (3, 0)], a.Ventanita.Orden.Select(o => (o.Indice, o.Giro)));
        // Guardado con el ancho: en «Medidas», el ancho escrito y el alto vacío.
        Assert.Equal("7", (await a.Pantalla.PorIdAsync("jn-ancho")).Valor);
        Assert.Equal("", (await a.Pantalla.PorIdAsync("jn-num")).Valor);
        Assert.Equal("#jn-ancho", a.UltimoFoco);
        Assert.Contains("4 imágenes · 1 repetida", await a.Pantalla.TextoAsync());
        await a.Pantalla.OprimirAsync(await a.Pantalla.PorIdAsync("jn-mas"));
        Assert.Equal("mas", Assert.Single(a.Juntadas.Pedidos).Que);
    }

    [Fact]
    public async Task Alt_M_y_el_boton_minimizan_sin_copiar_ni_borrar()
    {
        await using var a = await AbrirAsync(Capturas(5));
        await a.MiniaturaAsync("Delete");
        await a.TeclaAsync("m", alt: true);
        await a.Pantalla.OprimirAsync(await a.Pantalla.PorIdAsync("jn-minimizar"));
        Assert.Equal(["minimizar", "minimizar"], a.Juntadas.Pedidos.Select(p => p.Que));
        // Lo que se movió sigue en la ventanita, para cuando regrese.
        Assert.Equal(4, a.Ventanita.Orden.Count);
        Assert.Contains("Alt+M", await a.Pantalla.TextoAsync());
    }

    [Theory]
    [InlineData("5", 5.0)]
    [InlineData("6,5", 6.5)]
    [InlineData(" 4.2 ", 4.2)]
    [InlineData("0", null)]
    [InlineData("-1", null)]
    [InlineData("abc", null)]
    [InlineData("", null)]
    public void Lee_el_numero_con_punto_o_con_coma(string texto, double? esperado) =>
        Assert.Equal(esperado, JuntarImagenes.LeerNumero(texto));

    [Fact]
    public async Task F_le_quita_el_fondo_a_la_miniatura_y_otra_F_se_lo_regresa()
    {
        await using var a = await AbrirAsync(Capturas(3));
        await a.MiniaturaAsync("f");
        Assert.Equal([0], a.Juntadas.SinFondoPedidas);
        Assert.True(a.Ventanita.Orden[0].SinFondo);
        Assert.Contains("sin fondo", await a.Pantalla.TextoAsync());

        // Copia con la marca: la caja sabe cuál va sin fondo.
        await a.TeclaAsync("Enter");
        Assert.True(Assert.Single(a.Juntadas.Pedidos).Orden[0].SinFondo);

        await a.MiniaturaAsync("f");
        Assert.False(a.Ventanita.Orden[0].SinFondo);
        Assert.Single(a.Juntadas.SinFondoPedidas); // regresarlo no vuelve a pasar por el modelo
    }

    [Fact]
    public async Task Si_no_hay_persona_lo_dice_y_la_deja_como_estaba()
    {
        await using var a = await AbrirAsync(Capturas(3));
        await a.MiniaturaAsync("ArrowRight");
        await a.MiniaturaAsync("f");
        Assert.False(a.Ventanita.Orden[1].SinFondo);
        Assert.Equal("Imagen 2: no encontré a una persona.", (await a.Pantalla.PorIdAsync("jn-problema-fondo")).Texto.Trim());
    }

    [Fact]
    public async Task Alt_P_pone_cuantas_por_hoja_y_Alt_G_quita_el_giro()
    {
        await using var a = await AbrirAsync(new JuntadasDePrueba((2000, 1000), (1000, 2000), (2000, 1000)));
        await a.TeclaAsync("p", alt: true);
        Assert.Equal(ModoDelTamano.PorHoja, a.Ventanita.Ajustes.Modo);
        Assert.Equal("#jn-num", a.UltimoFoco);
        Assert.Equal("1", (await a.Pantalla.PorIdAsync("jn-num")).Valor);
        Assert.Equal("Una por hoja, a hoja completa · 3 hojas · 2 se giran para ocupar más", a.Ventanita.Resultado);

        await a.Pantalla.EscribirAsync("jn-num", "3");
        Assert.StartsWith("3 por hoja, lo más grandes que caben · 1 hoja", a.Ventanita.Resultado);
        await a.TeclaAsync("g", alt: true);
        Assert.False(a.Ventanita.Ajustes.Girar);
        Assert.DoesNotContain("se gira", a.Ventanita.Resultado);

        await a.TeclaAsync("Enter");
        var copia = Assert.Single(a.Juntadas.Pedidos);
        Assert.Equal(("copiar", ModoDelTamano.PorHoja, 3, false), (copia.Que, copia.Ajustes!.Modo, copia.Ajustes.PorHoja, copia.Ajustes.Girar));
    }

    [Fact]
    public async Task En_hojas_con_Alt_C_las_reparte_a_hoja_completa()
    {
        await using var a = await AbrirAsync(new JuntadasDePrueba((2000, 1000), (1000, 2000), (2000, 1000)));
        await a.TeclaAsync("h", alt: true);
        await a.Pantalla.EscribirAsync("jn-num", "2");
        Assert.Matches(@"^Salen de [\d.]+ cm de alto · ", a.Ventanita.Resultado);
        await a.TeclaAsync("c", alt: true);
        Assert.True(a.Ventanita.Ajustes.HojaCompleta);
        Assert.Equal("Repartidas en 2 hojas, cada una lo más grande que cabe · 1 se gira para ocupar más", a.Ventanita.Resultado);
        await a.Pantalla.PorIdAsync("jn-girar");
        // En los otros modos, Alt+C no hace nada.
        await a.TeclaAsync("a", alt: true);
        await a.TeclaAsync("c", alt: true);
        Assert.True(a.Ventanita.Ajustes.HojaCompleta);
    }

    [Fact]
    public async Task Los_margenes_se_eligen_de_la_lista_y_se_guardan_con_nombre_con_Enter()
    {
        await using var a = await AbrirAsync(Capturas(2));
        Assert.Equal("Normal", (await a.Pantalla.PorIdAsync("jn-margenes-lista")).Valor);
        await a.Pantalla.DispararAsync(await a.Pantalla.PorIdAsync("jn-margenes-lista"), "onchange", new ChangeEventArgs { Value = "Estrecho" });
        Assert.Equal(1.27, a.Ventanita.Ajustes.MargenArriba, 6);

        await a.Pantalla.OprimirAsync(await a.Pantalla.PorIdAsync("jn-cambiar-margenes"));
        Assert.Equal("Estrecho", (await a.Pantalla.PorIdAsync("jn-nombre-margenes")).Valor);
        await a.Pantalla.EscribirAsync("jn-m-arriba", "0.8");
        Assert.Contains("Márgenes a mano", await a.Pantalla.TextoAsync());
        await a.Pantalla.EscribirAsync("jn-nombre-margenes", "Credencial");
        // Enter en el nombre guarda (no copia), y se recuerda de una vez.
        await a.TeclaAsync("Enter", donde: "nombre-margenes");
        var recordar = Assert.Single(a.Juntadas.Pedidos);
        Assert.Equal("recordar", recordar.Que);
        Assert.Equal(["Normal", "Estrecho", "Credencial"], recordar.Ajustes!.MargenesGuardados.Select(m => m.Nombre));
        Assert.Equal("Credencial", (await a.Pantalla.PorIdAsync("jn-margenes-lista")).Valor);

        await a.Pantalla.OprimirAsync(await a.Pantalla.PorIdAsync("jn-borrar-margen"));
        Assert.DoesNotContain(a.Ventanita.Ajustes.MargenesGuardados, m => m.Nombre == "Credencial");
        Assert.Equal(2, a.Juntadas.Pedidos.Count);
    }

    [Fact]
    public async Task Por_hoja_que_no_cabe_lo_dice_y_no_copia()
    {
        await using var a = await AbrirAsync(new JuntadasDePrueba(Enumerable.Range(0, 9).Select(_ => (1080, 2340)).ToArray()) { Ajustes = new AjustesDeJuntarImagenes { Separacion = 8 } });
        await a.TeclaAsync("p", alt: true);
        await a.Pantalla.EscribirAsync("jn-num", "9");
        Assert.Equal("No caben así: revisa la separación y los márgenes", a.Ventanita.Resultado);
        await a.TeclaAsync("Enter");
        Assert.Empty(a.Juntadas.Pedidos);
    }

    [Fact]
    public async Task Guardar_margenes_sin_nombre_avisa()
    {
        await using var a = await AbrirAsync(Capturas(2));
        await a.Pantalla.OprimirAsync(await a.Pantalla.PorIdAsync("jn-cambiar-margenes"));
        await a.Pantalla.EscribirAsync("jn-nombre-margenes", "  ");
        await a.Pantalla.OprimirAsync(await a.Pantalla.PorIdAsync("jn-guardar-margen"));
        Assert.Equal("Escribe un nombre para guardarlos", (await a.Pantalla.PorIdAsync("jn-aviso-margenes")).Texto);
        Assert.Empty(a.Juntadas.Pedidos);
    }

    private static JuntadasDePrueba Capturas3() => new()
    {
        SonCapturas = true,
        Imagenes =
        [
            new("data:image/jpeg;base64,completa", "data:image/jpeg;base64,grande", 1080, 2400, new RectanguloPx(40, 500, 1000, 1300),
                "data:image/jpeg;base64,recortada", "barras de arriba, fondo alrededor"),
            new("data:image/jpeg;base64,completa", "data:image/jpeg;base64,grande", 1080, 2400, new RectanguloPx(0, 200, 1080, 1900),
                "data:image/jpeg;base64,recortada", "barras de arriba"),
            // Una que no parecía captura: va como llegó.
            new("data:image/jpeg;base64,foto", "data:image/jpeg;base64,foto", 1600, 1200),
        ],
    };

    [Fact]
    public async Task En_capturas_las_miniaturas_van_recortadas_y_X_quita_o_pone_el_recorte()
    {
        await using var a = await AbrirAsync(Capturas3());
        Assert.Equal("Capturas", (await a.Pantalla.PorIdAsync("jn-titulo")).Texto);
        Assert.Equal("3 capturas · 2 recortadas", (await a.Pantalla.PorIdAsync("jn-cuenta")).Texto);
        var texto = await a.Pantalla.TextoAsync();
        Assert.Contains("✂", texto);
        Assert.Contains("X quitar o poner el recorte", texto);

        // X en la primera: va completa; otra X, recortada otra vez; Ctrl+Z deshace.
        await a.MiniaturaAsync("x");
        Assert.True(a.Ventanita.Orden[0].SinRecorte);
        Assert.Equal("3 capturas · 1 recortada", (await a.Pantalla.PorIdAsync("jn-cuenta")).Texto);
        await a.MiniaturaAsync("X");
        Assert.False(a.Ventanita.Orden[0].SinRecorte);
        await a.MiniaturaAsync("x");
        await a.MiniaturaAsync("z", ctrl: true);
        Assert.False(a.Ventanita.Orden[0].SinRecorte);

        // En la que no se recortó, X no hace nada.
        await a.MiniaturaAsync("End");
        await a.MiniaturaAsync("x");
        Assert.False(a.Ventanita.Orden[2].SinRecorte);

        await a.MiniaturaAsync("Home");
        await a.MiniaturaAsync("x");
        await a.TeclaAsync("Enter");
        var copia = Assert.Single(a.Juntadas.Pedidos);
        Assert.Equal([true, false, false], copia.Orden.Select(o => o.SinRecorte));
    }

    [Fact]
    public async Task En_grande_se_ve_la_captura_completa_con_el_recorte_punteado()
    {
        await using var a = await AbrirAsync(Capturas3());
        await a.MiniaturaAsync(" ");
        var recorte = await a.Pantalla.PorIdAsync("jn-recorte");
        Assert.Contains("top:20.83%", recorte.Atributos["style"]?.ToString());
        Assert.Contains("se quitan barras de arriba, fondo alrededor (X para dejarla completa)", await a.Pantalla.TextoAsync());
        // X ahí mismo: se ve de una vez que va completa, y otra X la recorta otra vez.
        await a.TeclaAsync("x");
        Assert.True(a.Ventanita.Orden[0].SinRecorte);
        Assert.Contains("va completa (X para recortarla)", await a.Pantalla.TextoAsync());
        await a.TeclaAsync("X");
        Assert.False(a.Ventanita.Orden[0].SinRecorte);
        await a.TeclaAsync(" ");
        Assert.DoesNotContain("jn-recorte", (await a.Pantalla.LeerAsync()).Elementos.Select(e => e.Id));
    }

    [Fact]
    public async Task Fuera_de_capturas_X_no_hace_nada()
    {
        await using var a = await AbrirAsync(Capturas(2));
        await a.MiniaturaAsync("x");
        Assert.All(a.Ventanita.Orden, o => Assert.False(o.SinRecorte));
        Assert.Equal("Juntar imágenes", (await a.Pantalla.PorIdAsync("jn-titulo")).Texto);
        Assert.DoesNotContain("recorte", await a.Pantalla.TextoAsync());
    }
}
