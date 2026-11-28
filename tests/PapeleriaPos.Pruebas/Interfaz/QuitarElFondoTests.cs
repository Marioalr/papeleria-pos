using System.Text.RegularExpressions;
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
        public List<(string Que, AjustesDeQuitarFondo? Ajustes)> Pedidos { get; } = [];

        public Task CopiarAsync(AjustesDeQuitarFondo ajustes)
        {
            Pedidos.Add(("copiar", ajustes));
            return Task.CompletedTask;
        }

        public Task AbrirEnWordAsync(AjustesDeQuitarFondo ajustes)
        {
            Pedidos.Add(("abrir", ajustes));
            return Task.CompletedTask;
        }

        public void Cerrar() => Pedidos.Add(("cerrar", null));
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
        var (que, ajustes) = Assert.Single(a.Fondo.Pedidos);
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

    [Fact]
    public void Para_Word_va_la_foto_en_png_a_9_cm_de_alto()
    {
        using var foto = Persona();
        var png = foto.Png(new AjustesDeQuitarFondo());
        var rtf = TrabajoDeFondo.ParaWord(png, 300, 400, hoja: null);
        Assert.Contains(@"{\pict\pngblip\picw300\pich400", rtf);
        Assert.Contains($@"\pichgoal{DocumentoParaWord.Tw(TrabajoDeFondo.AltoEnWord)}", rtf);
        Assert.DoesNotContain(@"\paperw", rtf);
        Assert.Single(Regex.Matches(rtf, @"\\pict"));
        // Con la hoja, para «Abrir en Word».
        Assert.Contains(@"\paperw", TrabajoDeFondo.ParaWord(png, 300, 400, new AjustesDeJuntarImagenes().Hoja));
    }
}
