using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using PapeleriaPos.Impresion;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Interfaz.Componentes;
using PapeleriaPos.Nucleo.Imagenes;
using SkiaSharp;

namespace PapeleriaPos.Pruebas.Interfaz;

/// <summary>
/// La ventanita de «Quitar fondo» (docs/propuestas/quitar-fondo-interfaz.md), sin mouse: abre con el cursor en Copiar, que se prende cuando
/// el modelo contesta; Enter copia; Alt+B/Z/T/O el fondo, + y − el borde, Alt+S la orilla, Ctrl+O abre en Word y Esc cierra.
/// </summary>
public class QuitarElFondoTests
{
    private sealed class FondoDePrueba(TrabajoDeFondo trabajo) : IQuitarElFondo
    {
        public TrabajoDeFondo Trabajo { get; } = trabajo;
        public AjustesDeQuitarFondo Ajustes { get; init; } = new();
        public bool HayWord { get; init; } = true;
        public List<(string Que, AjustesDeQuitarFondo? Ajustes, Recorte? Recorte)> Pedidos { get; } = [];

        public Task CopiarAsync(AjustesDeQuitarFondo ajustes, Recorte? recorte)
        {
            Pedidos.Add(("copiar", ajustes, recorte));
            return Task.CompletedTask;
        }

        public Task AbrirEnWordAsync(AjustesDeQuitarFondo ajustes, Recorte? recorte)
        {
            Pedidos.Add(("abrir", ajustes, recorte));
            return Task.CompletedTask;
        }

        public void Cerrar() => Pedidos.Add(("cerrar", null, null));
    }

    private sealed record Abierta(PantallaSinNavegador Pantalla, QuitarElFondo Ventanita, FondoDePrueba Fondo, PaginaQueContesta Pagina) : IAsyncDisposable
    {
        public Task TeclaAsync(string tecla, bool alt = false, bool ctrl = false, string? donde = "") =>
            Pantalla.Dispatcher.InvokeAsync(() => Ventanita.TeclaAsync(tecla, alt, ctrl, donde));

        public string? UltimoFoco => Pagina.Llamadas.LastOrDefault(l => l.Funcion == "enfocar").Argumentos?[0] as string;

        public async ValueTask DisposeAsync()
        {
            await Pantalla.DisposeAsync();
            Fondo.Trabajo.Dispose();
        }
    }

    private static async Task<Abierta> AbrirAsync(FondoDePrueba fondo)
    {
        var pagina = new PaginaQueContesta();
        var servicios = new ServiceCollection()
            .AddSingleton<IJSRuntime>(pagina)
            .AddSingleton<IQuitarElFondo>(fondo)
            .AddScoped<ModuloFondo>()
            .BuildServiceProvider();
        var pantalla = new PantallaSinNavegador(servicios);
        var ventanita = await pantalla.AbrirAsync<QuitarElFondo>([]);
        return new Abierta(pantalla, ventanita, fondo, pagina);
    }

    /// <summary>Una «persona» roja sobre pared verde, con su máscara: lo que dejaría el modelo.</summary>
    private static FotoSinFondo Persona(double cobertura = 0.5)
    {
        var foto = new SKBitmap(new SKImageInfo(300, 400, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        using (var lienzo = new SKCanvas(foto))
            lienzo.Clear(new SKColor(40, 160, 60));
        var alfa = new byte[300 * 400];
        var filas = (int)(400 * cobertura);
        for (var y = 400 - filas; y < 400; y++)
            for (var x = 0; x < 300; x++)
            {
                alfa[y * 300 + x] = 255;
                foto.SetPixel(x, y, new SKColor(200, 30, 30));
            }
        return new FotoSinFondo(foto, alfa, TimeSpan.FromSeconds(1.4));
    }

    private static FondoDePrueba Lista(FotoSinFondo? foto = null, AjustesDeQuitarFondo? ajustes = null) =>
        new(TrabajoDeFondo.DePrueba(Task.FromResult<FotoSinFondo?>(foto ?? Persona()), 300, 400)) { Ajustes = ajustes ?? new() };

    private static async Task EsperarVistaAsync(Abierta a) => await a.Pantalla.EsperarElementoAsync("qf-despues");

    [Fact]
    public async Task Abre_en_Copiar_y_Enter_copia_con_el_fondo_de_la_vez_pasada()
    {
        await using var a = await AbrirAsync(Lista(ajustes: new AjustesDeQuitarFondo { Fondo = FondoNuevo.Azul }));
        await EsperarVistaAsync(a);
        Assert.Equal("#qf-copiar", a.UltimoFoco);
        Assert.False((await a.Pantalla.PorIdAsync("qf-copiar")).Desactivado);
        Assert.Contains("300 × 400 · listo en 1.4 s", await a.Pantalla.TextoAsync());
        Assert.Equal("true", (await a.Pantalla.PorIdAsync("qf-fondo-azul")).Atributos["aria-pressed"]);

        await a.TeclaAsync("Enter");
        var (que, ajustes, recorte) = Assert.Single(a.Fondo.Pedidos);
        Assert.Null(recorte);
        Assert.Equal("copiar", que);
        Assert.Equal(FondoNuevo.Azul, ajustes!.Fondo);
        Assert.Empty(a.Pantalla.Errores);
    }

    [Fact]
    public async Task Mientras_trabaja_dice_quitando_el_fondo_y_no_copia()
    {
        var nunca = new TaskCompletionSource<FotoSinFondo?>();
        await using var a = await AbrirAsync(new FondoDePrueba(TrabajoDeFondo.DePrueba(nunca.Task, 1080, 1350)));
        Assert.Contains("Quitando el fondo…", await a.Pantalla.TextoAsync());
        Assert.Contains("1080 × 1350 · trabajando…", await a.Pantalla.TextoAsync());
        Assert.True((await a.Pantalla.PorIdAsync("qf-copiar")).Desactivado);
        await a.TeclaAsync("Enter");
        await a.TeclaAsync("o", ctrl: true);
        Assert.Empty(a.Fondo.Pedidos);
    }

    [Fact]
    public async Task Con_el_teclado_se_cambian_fondo_borde_y_orilla()
    {
        await using var a = await AbrirAsync(Lista());
        await EsperarVistaAsync(a);
        var antes = a.Ventanita.VistaActual;

        await a.TeclaAsync("t", alt: true);
        Assert.Equal(FondoNuevo.Transparente, a.Ventanita.Ajustes.Fondo);
        Assert.NotEqual(antes, a.Ventanita.VistaActual);
        Assert.Contains("qf-cuadros", (await a.Pantalla.ElementoAsync(e => e.Clase?.Contains("qf-marco") == true && e.Clase.Contains("qf-cuadros"), "los cuadritos")).Clase);

        await a.TeclaAsync("z", alt: true);
        Assert.Equal(FondoNuevo.Azul, a.Ventanita.Ajustes.Fondo);
        await a.TeclaAsync("b", alt: true);
        Assert.Equal(FondoNuevo.Blanco, a.Ventanita.Ajustes.Fondo);

        await a.TeclaAsync("-");
        await a.TeclaAsync("-");
        Assert.Equal(-2, a.Ventanita.Ajustes.Borde);
        Assert.Equal("−2", (await a.Pantalla.PorIdAsync("qf-borde")).Texto.Trim());
        for (var i = 0; i < 9; i++)
            await a.TeclaAsync("+");
        Assert.Equal(AjustesDeQuitarFondo.BordeMaximo, a.Ventanita.Ajustes.Borde);

        await a.TeclaAsync("s", alt: true);
        Assert.False(a.Ventanita.Ajustes.OrillaSuave);
        Assert.Equal("dura", (await a.Pantalla.PorIdAsync("qf-orilla")).Valor);
    }

    [Fact]
    public async Task Alt_O_ensena_otros_colores_y_pone_el_cursor_en_el_primero()
    {
        await using var a = await AbrirAsync(Lista());
        await EsperarVistaAsync(a);
        await a.TeclaAsync("o", alt: true);
        Assert.Equal(FondoNuevo.Otro, a.Ventanita.Ajustes.Fondo);
        Assert.Equal("#qf-otro-0", a.UltimoFoco);
        await a.Pantalla.OprimirAsync(await a.Pantalla.PorIdAsync("qf-otro-2"));
        Assert.Equal(AjustesDeQuitarFondo.OtrosColores[2], a.Ventanita.Ajustes.OtroColor);
    }

    [Fact]
    public async Task Enter_en_un_boton_o_en_la_lista_no_copia()
    {
        await using var a = await AbrirAsync(Lista());
        await EsperarVistaAsync(a);
        await a.TeclaAsync("Enter", donde: "boton");
        await a.TeclaAsync("Enter", donde: "lista");
        Assert.Empty(a.Fondo.Pedidos);
    }

    [Fact]
    public async Task Ctrl_O_abre_en_Word_y_Esc_cierra()
    {
        await using var a = await AbrirAsync(Lista());
        await EsperarVistaAsync(a);
        await a.TeclaAsync("o", ctrl: true);
        await a.TeclaAsync("Escape");
        Assert.Equal(["abrir", "cerrar"], a.Fondo.Pedidos.Select(p => p.Que));
    }

    [Fact]
    public async Task Sin_Word_Abrir_en_Word_sale_apagado()
    {
        await using var a = await AbrirAsync(new FondoDePrueba(TrabajoDeFondo.DePrueba(Task.FromResult<FotoSinFondo?>(Persona()), 300, 400)) { HayWord = false });
        await EsperarVistaAsync(a);
        Assert.True((await a.Pantalla.PorIdAsync("qf-abrir")).Desactivado);
        await a.TeclaAsync("o", ctrl: true);
        Assert.Empty(a.Fondo.Pedidos);
    }

    [Fact]
    public async Task Sin_persona_lo_dice_y_no_copia()
    {
        await using var a = await AbrirAsync(Lista(Persona(cobertura: 0.005)));
        await a.Pantalla.EsperarAsync(t => t.Contains("No encontré a una persona"), "el aviso");
        Assert.True((await a.Pantalla.PorIdAsync("qf-copiar")).Desactivado);
        await a.TeclaAsync("Enter");
        Assert.Empty(a.Fondo.Pedidos);
    }

    [Fact]
    public async Task Si_el_modelo_no_carga_lo_dice_en_rojo()
    {
        var falla = Task.FromException<FotoSinFondo?>(new InvalidOperationException("No está el modelo de fondo."));
        await using var a = await AbrirAsync(new FondoDePrueba(TrabajoDeFondo.DePrueba(falla, 300, 400)));
        await a.Pantalla.EsperarAsync(t => t.Contains("No se pudo cargar la herramienta de fondo"), "el aviso");
        Assert.Contains("jn-rojo", (await a.Pantalla.PorIdAsync("qf-aviso")).Clase);
        Assert.Equal("No está el modelo de fondo.", a.Fondo.Trabajo.Error);
    }

    private static Task ElegirAsync(Abierta a, string id, string valor) =>
        a.Pantalla.PorIdAsync(id).ContinueWith(t => a.Pantalla.DispararAsync(t.Result, "onchange", new ChangeEventArgs { Value = valor })).Unwrap();

    [Fact]
    public async Task Con_una_medida_sale_el_recorte_y_se_mueve_con_las_flechas()
    {
        await using var a = await AbrirAsync(Lista());
        await EsperarVistaAsync(a);
        await a.TeclaAsync("m", alt: true);
        Assert.Equal("#qf-medida", a.UltimoFoco);
        await ElegirAsync(a, "qf-medida", "Infantil");
        Assert.Equal("Infantil", a.Ventanita.Ajustes.Medida);
        var inicial = a.Ventanita.RecorteActual!.Value;
        Assert.Equal(2.5 / 3, inicial.Ancho / inicial.Alto, 3);
        await a.Pantalla.PorIdAsync("qf-recorte");
        Assert.Contains("mover el recorte", await a.Pantalla.TextoAsync());

        await a.TeclaAsync("ArrowRight", donde: "boton");
        Assert.True(a.Ventanita.RecorteActual!.Value.X > inicial.X);
        await a.TeclaAsync("ArrowUp", alt: true);
        Assert.True(a.Ventanita.RecorteActual!.Value.Alto > inicial.Alto);
        await a.TeclaAsync("Home", donde: "boton");
        Assert.Equal(inicial, a.Ventanita.RecorteActual);

        await a.TeclaAsync("Enter");
        var (que, ajustes, recorte) = Assert.Single(a.Fondo.Pedidos);
        Assert.Equal("copiar", que);
        Assert.Equal("Infantil", ajustes!.Medida);
        Assert.Equal(inicial, recorte);

        // De regreso a la foto entera, sin recorte.
        await ElegirAsync(a, "qf-medida", "");
        Assert.Null(a.Ventanita.RecorteActual);
    }

    [Fact]
    public async Task Con_medida_la_tira_empieza_en_6_una_al_lado_de_la_otra_y_se_cambia_al_momento()
    {
        // Aunque la vez pasada se copió una sola: la tira no se recuerda.
        await using var a = await AbrirAsync(Lista(ajustes: new AjustesDeQuitarFondo { Medida = "Infantil", Copias = 1 }));
        await EsperarVistaAsync(a);
        Assert.NotNull(a.Ventanita.RecorteActual);
        Assert.Equal(AjustesDeQuitarFondo.FotosDeLaTira, a.Ventanita.Ajustes.Copias);
        Assert.Equal("Tira de 6: todas en un renglón, con líneas de corte.", (await a.Pantalla.PorIdAsync("qf-copias-aviso")).Texto.Trim());
        Assert.Contains("Copiar la tira de 6 para Word", await a.Pantalla.TextoAsync());

        await a.TeclaAsync("c", alt: true);
        Assert.Equal("#qf-copias", a.UltimoFoco);
        await a.Pantalla.EscribirAsync("qf-copias", "8");
        Assert.Equal(8, a.Ventanita.Ajustes.Copias);
        Assert.Equal("Tira de 8: no caben en un renglón; van 6 por renglón en 2 renglones, con líneas de corte.",
            (await a.Pantalla.PorIdAsync("qf-copias-aviso")).Texto.Trim());
        // Enter en el campo copia.
        await a.TeclaAsync("Enter", donde: "campo");
        Assert.Equal(8, Assert.Single(a.Fondo.Pedidos).Ajustes!.Copias);
    }

    [Fact]
    public async Task La_foto_entera_va_sola_y_al_escoger_una_medida_sale_la_tira()
    {
        await using var a = await AbrirAsync(Lista(ajustes: new AjustesDeQuitarFondo { Copias = 4 }));
        await EsperarVistaAsync(a);
        Assert.Equal(1, a.Ventanita.Ajustes.Copias);
        await ElegirAsync(a, "qf-medida", "Infantil");
        Assert.Equal(AjustesDeQuitarFondo.FotosDeLaTira, a.Ventanita.Ajustes.Copias);
        await ElegirAsync(a, "qf-medida", "");
        Assert.Equal(1, a.Ventanita.Ajustes.Copias);
    }

    [Fact]
    public async Task Las_medidas_se_editan_con_el_teclado()
    {
        await using var a = await AbrirAsync(Lista());
        await EsperarVistaAsync(a);
        await ElegirAsync(a, "qf-medida", "\u0001editar");
        Assert.True(a.Ventanita.Editando);
        Assert.Equal("#qf-m-nombre-0", a.UltimoFoco);
        Assert.True((await a.Pantalla.PorIdAsync("qf-copiar")).Desactivado);

        // Una nueva en el renglón vacío, y una mal escrita primero.
        await a.Pantalla.EscribirAsync("qf-m-nombre-2", "Visa");
        await a.Pantalla.EscribirAsync("qf-m-ancho-2", "5");
        await a.Pantalla.EscribirAsync("qf-m-alto-2", "50");
        await a.TeclaAsync("Enter", donde: "campo");
        Assert.True(a.Ventanita.Editando);
        Assert.Contains("el alto de 0.5 a 25", (await a.Pantalla.PorIdAsync("qf-problema-medidas")).Texto);
        await a.Pantalla.EscribirAsync("qf-m-alto-2", "5");
        // Quitar «Credencial»: se borra su nombre.
        await a.Pantalla.EscribirAsync("qf-m-nombre-1", "");
        await a.TeclaAsync("Enter", donde: "campo");
        Assert.False(a.Ventanita.Editando);
        Assert.Equal(["Infantil", "Visa"], a.Ventanita.Ajustes.Medidas.Select(m => m.Nombre));
        Assert.Equal(new MedidaDeDocumento("Visa", 5, 5), a.Ventanita.Ajustes.Medidas[1]);
        Assert.Equal("#qf-medida", a.UltimoFoco);
    }

    [Fact]
    public async Task Esc_al_editar_medidas_cancela_sin_cerrar()
    {
        await using var a = await AbrirAsync(Lista());
        await EsperarVistaAsync(a);
        await ElegirAsync(a, "qf-medida", "\u0001editar");
        await a.Pantalla.EscribirAsync("qf-m-nombre-0", "Otra");
        await a.TeclaAsync("Escape", donde: "campo");
        Assert.False(a.Ventanita.Editando);
        Assert.Equal(AjustesDeQuitarFondo.MedidasDeFabrica, a.Ventanita.Ajustes.Medidas);
        Assert.Empty(a.Fondo.Pedidos);
    }

    [Fact]
    public void Para_Word_va_la_foto_en_png_a_9_cm_de_alto()
    {
        using var foto = Persona();
        var png = foto.Png(new AjustesDeQuitarFondo());
        var rtf = TrabajoDeFondo.ParaWord(png, new AjustesDeQuitarFondo(), hoja: null);
        Assert.Contains(@"{\pict\pngblip\picw300\pich400", rtf);
        Assert.Contains($@"\pichgoal{DocumentoParaWord.Tw(TrabajoDeFondo.AltoEnWord)}", rtf);
        Assert.DoesNotContain(@"\paperw", rtf);
        Assert.DoesNotContain(@"\chbrdr", rtf);
        Assert.Single(Regex.Matches(rtf, @"\\pict"));
        // Con la hoja, para «Abrir en Word».
        Assert.Contains(@"\paperw", TrabajoDeFondo.ParaWord(png, new AjustesDeQuitarFondo(), new AjustesDeJuntarImagenes().Hoja));
    }

    [Fact]
    public void Con_medida_y_copias_van_todas_a_la_medida_con_lineas_de_corte()
    {
        using var foto = Persona();
        var ajustes = new AjustesDeQuitarFondo { Medida = "Infantil" }.ConCopias(6);
        var recorte = new Recorte(50, 20, 200, 240); // 2.5 × 3
        var png = foto.Png(ajustes, recorte);
        var rtf = TrabajoDeFondo.ParaWord(png, ajustes, hoja: null);
        Assert.Equal(6, Regex.Matches(rtf, @"\\pict").Count);
        Assert.Equal(6, Regex.Matches(rtf, @"\\chbrdr").Count);
        Assert.Contains($@"\picw200\pich240\picwgoal{DocumentoParaWord.Tw(2.5)}\pichgoal{DocumentoParaWord.Tw(3)}", rtf);
        // Pegadas, sin separación: las 6 infantiles caben en un renglón de carta (15.59 cm útiles).
        Assert.Equal((6, 1, 1), TrabajoDeFondo.Acomodo(200, 240, ajustes));
        Assert.Single(Regex.Matches(rtf, @"\\par\b"));
    }
}
