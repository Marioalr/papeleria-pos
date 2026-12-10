using System.IO;
using System.Text.Json;
using PapeleriaPos.Impresiones;
using PapeleriaPos.Impresiones.Windows;

namespace PapeleriaPos.Caja.Pruebas;

/// <summary>
/// «Colas de esta PC» en Windows (2026-12-09): el modo elevado de «Conservar» empieza y termina solo (C1), lo que se escribe en caja.json
/// (B5, B4) y lo que cuenta y borra (C3). Ninguna cola del runner se cambia: aquí solo se lee.
/// </summary>
public sealed class ColasDeEstaPcEnWindowsTests
{
    private static string RaizDelRepositorio()
    {
        for (var carpeta = new DirectoryInfo(AppContext.BaseDirectory); carpeta is not null; carpeta = carpeta.Parent)
            if (File.Exists(Path.Combine(carpeta.FullName, "src", "PapeleriaPos.Caja", "App.xaml.cs")))
                return carpeta.FullName;
        throw new InvalidOperationException("No se encontró el repositorio.");
    }

    /// <summary>
    /// C1: lo primero de OnStartup, antes de leer caja.json, del candado de una sola caja y de cualquier renglón del registro. Se fija en el
    /// código, porque el modo de verdad pide la ventana de administrador.
    /// </summary>
    [Fact]
    public void El_modo_elevado_va_antes_de_leer_la_configuracion_el_candado_y_el_registro()
    {
        var app = File.ReadAllText(Path.Combine(RaizDelRepositorio(), "src", "PapeleriaPos.Caja", "App.xaml.cs"));
        var inicio = app.IndexOf("protected override void OnStartup(StartupEventArgs e)", StringComparison.Ordinal);
        var cuerpo = app[inicio..];
        var modo = cuerpo.IndexOf("ModoDeUnSoloUso(e.Args)", StringComparison.Ordinal);

        Assert.True(modo > 0);
        foreach (var despues in new[] { "ConfiguracionCaja.Leer()", "new Mutex(", "_registro.", "base.OnStartup(e)", "UnhandledException +=" })
            Assert.True(cuerpo.IndexOf(despues, StringComparison.Ordinal) > modo, $"«{despues}» va después del modo elevado.");
        // Entre el modo y su salida no hay nada más que la marca, Shutdown y return.
        Assert.Matches(@"if \(ModoDeUnSoloUso\(e\.Args\) is \{ \} codigo\)\s*\{\s*_deUnSoloUso = true;\s*Shutdown\(codigo\);\s*return;\s*\}", cuerpo);
        // Y al salir tampoco escribe «Se cerró la caja»: OnExit sale antes de tocar el registro.
        var alSalir = app[app.IndexOf("protected override void OnExit(ExitEventArgs e)", StringComparison.Ordinal)..];
        var marca = alSalir.IndexOf("_deUnSoloUso", StringComparison.Ordinal);
        Assert.True(marca > 0 && marca < alSalir.IndexOf("_registro.", StringComparison.Ordinal), "OnExit sale antes del registro en el modo elevado.");
    }

    [Fact]
    public void Sin_el_modo_la_caja_abre_como_siempre_y_mal_pedido_no_toca_nada()
    {
        Assert.Null(App.ModoDeUnSoloUso([]));
        Assert.Null(App.ModoDeUnSoloUso(["--otra-cosa"]));
        // Mal pedido: contesta sin enumerar colas ni cambiar nada.
        Assert.Equal(ModoConservar.MalPedido, App.ModoDeUnSoloUso(["--conservar", "no-es-base64!", "si"]));
        // Una cola que no existe en el runner: no es de esta PC.
        Assert.Equal(ModoConservar.NoEsDeEstaPc, App.ModoDeUnSoloUso(ModoConservar.Argumentos("Cola que no existe 7f3a", true)));
    }

    private static ConfiguracionCaja Tienda => new("http://localhost:5080/", Guid.Parse("5a1d4c3e-0000-4000-8000-000000000002"), null, ColaImpresion: "Vieja",
        ColasImpresion: JsonDocument.Parse("""[ { "Cola": "Vieja", "Impresora": 1 } ]""").RootElement);

    [Fact]
    public void Se_escribe_cada_llave_una_vez_y_todas_las_colas_con_su_numero_la_de_los_tramites_primero()
    {
        var nueva = Tienda.ConColas([new ColaVigilada("L5590", 2), new ColaVigilada("WF 1", 1)]);
        var texto = nueva.ComoTexto();

        Assert.Equal(1, texto.Split("\"ColasImpresion\"").Length - 1);
        Assert.Equal(1, texto.Split("\"ColaImpresion\"").Length - 1);
        Assert.Equal("L5590", nueva.ColaImpresion);
        // Se lee igual que lo leerá la caja al abrir: la de los trámites primero, cada una con su número.
        var leida = ColasDeLaCaja.Leer(nueva.ColaImpresion, nueva.ColasImpresion);
        Assert.Empty(leida.Avisos);
        Assert.Equal([new ColaVigilada("L5590", 2), new ColaVigilada("WF 1", 1)], leida.Colas);

        var sinColas = Tienda.ConColas([]);
        Assert.Null(sinColas.ColaImpresion);
        Assert.Null(sinColas.ColasImpresion);
    }

    [Fact]
    public void En_la_caja_de_prueba_no_se_escribe()
    {
        var prueba = Tienda with { Prueba = true };
        Assert.Throws<InvalidOperationException>(() => prueba.ConColas([new ColaVigilada("L5590", 2)]));
        Assert.Throws<InvalidOperationException>(() => prueba.GuardarColas([new ColaVigilada("L5590", 2)]));
    }

    private static SpoolJob Trabajo(SpoolJobStatus estado) =>
        new(7, "(no se lee)", "", "", "NT EMF 1.008", estado, 1, 1, 100, DateTime.UtcNow, null);

    [Fact]
    public void Solo_cuenta_y_borra_lo_ya_impreso_y_conservado()
    {
        Assert.True(ColasDeEstaPcDeWindows.EsImpresoConservado(Trabajo(SpoolJobStatus.Printed)));
        Assert.True(ColasDeEstaPcDeWindows.EsImpresoConservado(Trabajo(SpoolJobStatus.Complete)));
        Assert.False(ColasDeEstaPcDeWindows.EsImpresoConservado(Trabajo(0)));
        Assert.False(ColasDeEstaPcDeWindows.EsImpresoConservado(Trabajo(SpoolJobStatus.Spooling)));
        Assert.False(ColasDeEstaPcDeWindows.EsImpresoConservado(Trabajo(SpoolJobStatus.Printing | SpoolJobStatus.Printed)));
        Assert.False(ColasDeEstaPcDeWindows.EsImpresoConservado(Trabajo(SpoolJobStatus.Printed | SpoolJobStatus.Deleting)));
    }

    [Fact]
    public void Lee_las_colas_del_runner_sin_cambiar_nada()
    {
        var colas = new ColasDeEstaCaja([]);
        var lector = new ColasDeEstaPcDeWindows(colas, new AgentesDeLasColas(colas, (_, _) => throw new InvalidOperationException()), _ => throw new InvalidOperationException(),
            esPrueba: false, quitarImpresos: true, impresoraDeTickets: null);

        var leidas = lector.Leer();

        Assert.All(leidas, c => Assert.False(string.IsNullOrEmpty(c.Nombre)));
        Assert.All(leidas, c => Assert.True(c.Impresos >= c.ImpresosRecientes));
    }

    /// <summary>Revisión del #400 (A2): la clase de Windows también lo rechaza, antes de tocar la cola (en el runner no existe).</summary>
    [Fact]
    public async Task No_borra_los_impresos_de_una_cola_que_vigila()
    {
        var colas = new ColasDeEstaCaja([new ColaVigilada("Cola vigilada 7f3a", 1)]);
        var lector = new ColasDeEstaPcDeWindows(colas, new AgentesDeLasColas(colas, (_, _) => throw new InvalidOperationException()), _ => throw new InvalidOperationException(),
            esPrueba: false, quitarImpresos: true, impresoraDeTickets: null);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => lector.BorrarImpresosAsync("cola vigilada 7F3A"));
        Assert.Equal(TextosDeColas.NoSeBorraVigilada("cola vigilada 7F3A"), ex.Message);
        Assert.Equal((0, 0), await lector.BorrarImpresosAsync("Cola que no existe 7f3a"));
    }
}
