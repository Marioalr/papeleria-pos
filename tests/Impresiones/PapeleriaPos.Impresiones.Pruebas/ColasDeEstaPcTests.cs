using System.ComponentModel;
using PapeleriaPos.Impresiones;

namespace PapeleriaPos.Impresiones.Pruebas;

/// <summary>
/// «Colas de esta PC» (2026-12-09), la parte que no necesita Windows: el modo elevado de «Conservar» (B2, C1), los agentes que cambian sin
/// cerrar la caja (C5) y lo que dicen las filas (B1, C3). Nombres inventados.
/// </summary>
public class ColasDeEstaPcTests
{
    public static TheoryData<string> NombresRaros => new()
    {
        "EPSON L5590 Series",
        "Cola \"con\" comillas",
        "Cola 'simple'",
        "a; del C:\\Windows",
        "$(calc) & | > <",
        "  con espacios al principio y al final  ",
        "Señal de cañón · acentuación",
        "%PATH% `whoami` ^",
    };

    [Theory]
    [MemberData(nameof(NombresRaros))]
    public void El_nombre_viaja_como_dato_y_regresa_igual(string cola)
    {
        var args = ModoConservar.Argumentos(cola, conservar: true);

        Assert.Equal(3, args.Count);
        Assert.Equal("--conservar", args[0]);
        // Base64: sin comillas, «;», «$», espacios ni acentos; los argumentos se pueden juntar con espacios sin intérprete.
        Assert.Matches("^[A-Za-z0-9+/=]+$", args[1]);
        Assert.Equal((cola, true), ModoConservar.Leer(args));
        Assert.Equal((cola, false), ModoConservar.Leer(ModoConservar.Argumentos(cola, conservar: false)));
    }

    [Theory]
    [MemberData(nameof(NombresRaros))]
    public void El_lado_elevado_solo_cambia_una_cola_de_esta_PC_tal_cual(string cola)
    {
        var cambios = new List<(string, bool)>();
        var codigo = ModoConservar.Hacer(ModoConservar.Argumentos(cola, true), () => ["Otra", cola], (c, v) => cambios.Add((c, v)));

        Assert.Equal(ModoConservar.Quedo, codigo);
        Assert.Equal([(cola, true)], cambios);
    }

    [Fact]
    public void Lo_que_no_es_de_esta_PC_o_no_se_entiende_no_se_toca()
    {
        var cambios = new List<string>();
        void Cambiar(string c, bool _) => cambios.Add(c);

        // No está en las colas de esta PC (ni con otras mayúsculas), o es compartida desde otra PC aunque la lista la traiga.
        Assert.Equal(ModoConservar.NoEsDeEstaPc, ModoConservar.Hacer(ModoConservar.Argumentos("Otra cola", true), () => ["EPSON L5590 Series"], Cambiar));
        Assert.Equal(ModoConservar.NoEsDeEstaPc, ModoConservar.Hacer(ModoConservar.Argumentos("epson l5590 series", true), () => ["EPSON L5590 Series"], Cambiar));
        Assert.Equal(ModoConservar.NoEsDeEstaPc, ModoConservar.Hacer(ModoConservar.Argumentos(@"\\otra-pc\L5590", true), () => [@"\\otra-pc\L5590"], Cambiar));
        // Mal pedido: otro modo, Base64 roto, «sí» con acento, de más o de menos.
        foreach (string[] args in new[]
                 {
                     new[] { "--conservar", "no-es-base64!", "si" }, ["--conservar", "QQ==", "sí"], ["--conservar", "QQ=="], ["--conservar", "QQ==", "si", "de más"],
                     ["--otro", "QQ==", "si"], ["--conservar", "", "si"],
                 })
            Assert.Equal(ModoConservar.MalPedido, ModoConservar.Hacer(args, () => ["A"], Cambiar));
        Assert.Empty(cambios);
        // Windows no lo deja: su código.
        Assert.Equal(ModoConservar.WindowsNoLoDejo, ModoConservar.Hacer(ModoConservar.Argumentos("A", true), () => ["A"], (_, _) => throw new Win32Exception(5)));
        Assert.False(ModoConservar.EsEsteModo([]));
        Assert.False(ModoConservar.EsEsteModo(["--prueba"]));
    }

    /// <summary>Un agente falso que dice cuándo arrancó y cuándo se detuvo del todo.</summary>
    private sealed class AgenteFalso(string cola, List<string> bitacora, TimeSpan? tarda = null) : IAgenteDeCola
    {
        public void Iniciar() => bitacora.Add($"arranca {cola}");

        public async ValueTask DisposeAsync()
        {
            bitacora.Add($"detiene {cola}");
            await Task.Delay(tarda ?? TimeSpan.Zero);
            bitacora.Add($"detenido {cola}");
        }
    }

    [Fact]
    public async Task Los_agentes_cambian_sin_cerrar_la_caja_y_el_de_antes_se_detiene_del_todo_antes_del_nuevo()
    {
        var bitacora = new List<string>();
        var colas = new ColasDeEstaCaja([new ColaVigilada("WF 1", 1)]);
        await using var agentes = new AgentesDeLasColas(colas, (c, ultimo) =>
        {
            ultimo($"Vigilando «{c.Cola}» (impresora {c.Impresora})");
            return new AgenteFalso($"{c.Cola}#{c.Impresora}", bitacora, TimeSpan.FromMilliseconds(30));
        });
        Assert.Empty(await agentes.AjustarAsync());
        Assert.Equal(["arranca WF 1#1"], bitacora);
        Assert.Equal("Vigilando «WF 1» (impresora 1)", agentes.Ultimo("WF 1"));

        // La WF 1 pasa a ser la 2 y llega la L5590: la de antes se detiene del todo antes de arrancar la nueva.
        bitacora.Clear();
        colas.Poner([new ColaVigilada("WF 1", 2), new ColaVigilada("L5590", 3)]);
        Assert.Empty(await agentes.AjustarAsync());
        Assert.Equal(["detiene WF 1#1", "detenido WF 1#1", "arranca WF 1#2", "arranca L5590#3"], bitacora);

        // Sin cambios, nada; dos ajustes a la vez van uno tras otro.
        bitacora.Clear();
        colas.Poner([new ColaVigilada("L5590", 3)]);
        await Task.WhenAll(agentes.AjustarAsync(), agentes.AjustarAsync());
        Assert.Equal(["detiene WF 1#2", "detenido WF 1#2"], bitacora);
        Assert.Equal([new ColaVigilada("L5590", 3)], agentes.Vivos);

        // Al cerrar la caja, los de ese momento.
        bitacora.Clear();
        await agentes.DisposeAsync();
        Assert.Equal(["detiene L5590#3", "detenido L5590#3"], bitacora);
        colas.Poner([new ColaVigilada("Otra", 1)]);
        Assert.Empty(await agentes.AjustarAsync());
        Assert.Equal(["detiene L5590#3", "detenido L5590#3"], bitacora);
    }

    [Fact]
    public async Task Un_agente_que_no_arranca_se_dice_y_los_demas_siguen()
    {
        var bitacora = new List<string>();
        var colas = new ColasDeEstaCaja([new ColaVigilada("Rota", 2), new ColaVigilada("Buena", 1)]);
        await using var agentes = new AgentesDeLasColas(colas, (c, _) =>
            c.Cola == "Rota" ? throw new InvalidOperationException("No se pudo abrir la cola 'Rota'") : new AgenteFalso(c.Cola, bitacora));

        Assert.Equal(["No se pudo empezar a vigilar «Rota»: No se pudo abrir la cola 'Rota'"], await agentes.AjustarAsync());
        Assert.Equal(["arranca Buena"], bitacora);
    }

    [Fact]
    public void La_de_los_tramites_es_la_primera_como_hasta_hoy()
    {
        // C8: con ColaImpresion vacía y colas en la lista, los trámites ya usaban la primera de la lista.
        var colas = ColasDeEstaCaja.De(null, System.Text.Json.JsonDocument.Parse("""[ { "Cola": "B", "Impresora": 2 }, { "Cola": "A", "Impresora": 1 } ]""").RootElement);
        Assert.Equal("B", colas.DeTramites);
        Assert.Equal("C", ColasDeEstaCaja.De("C", null).DeTramites);
        Assert.Null(ColasDeEstaCaja.De(null, null).DeTramites);
    }

    private static ColaDeWindows Cola(string nombre, int impresos = 0, int recientes = 0, bool conserva = true, string? ip = null,
        PuertoDeLaCola tipo = PuertoDeLaCola.TcpIp) =>
        new(nombre, "EPSON L5590 Series", ip is null ? "WSD-1" : $"IP_{ip}", ip is null ? tipo : PuertoDeLaCola.TcpIp, ip, conserva, false, impresos, recientes);

    [Fact]
    public void Los_impresos_que_se_juntan_y_lo_que_les_pasa_al_vigilar()
    {
        var sinVigilar = Cola("L5590", impresos: 37, recientes: 5);

        Assert.Equal("Conserva 37 documentos impresos de clientes y nada los quita.", TextosDeColas.SeJuntan(sinVigilar, vigilada: false, conControlPrint: false));
        // C3: con Control Print, otro programa puede estar quitándolos: no se afirma que nada lo haga.
        Assert.Equal("Conserva 37 documentos impresos de clientes y el POS no la vigila (si Control Print la mide, él los quita).",
            TextosDeColas.SeJuntan(sinVigilar, vigilada: false, conControlPrint: true));
        Assert.Null(TextosDeColas.SeJuntan(sinVigilar, vigilada: true, conControlPrint: false));
        Assert.Null(TextosDeColas.SeJuntan(sinVigilar with { Conserva = false }, vigilada: false, conControlPrint: false));
        Assert.Null(TextosDeColas.SeJuntan(Cola("Vacía"), vigilada: false, conControlPrint: false));
        Assert.Equal("Esta cola tiene 37 documentos impresos. Los de las últimas 24 horas (5) llegan a F2 para cobrarse; los demás (32) se quitan sin subir.",
            TextosDeColas.AlVigilar(sinVigilar));
        Assert.Null(TextosDeColas.AlVigilar(Cola("Vacía")));
    }

    [Fact]
    public void La_duplicada_solo_por_la_misma_direccion_TCP_IP_sin_adivinar_las_demas()
    {
        var vigilada = Cola("EPSON L5590 Series", ip: "10.9.9.9");
        var copia = Cola("EPSON L5590 Series (copia 1)", ip: "10.9.9.9");
        var wsd = Cola("EPSON L5590 Series (WSD)", tipo: PuertoDeLaCola.Wsd);
        IReadOnlyList<ColaDeWindows> todas = [vigilada, copia, wsd];
        bool Vigilada(string c) => c == vigilada.Nombre;

        Assert.Equal("Va a la misma impresora que «EPSON L5590 Series»: lo que se imprima por esta cola no se mide y no sale en F2. Quítala de "
            + "Windows o vigílala también.", TextosDeColas.Duplicada(copia, todas, Vigilada));
        Assert.Null(TextosDeColas.Duplicada(vigilada, todas, Vigilada));
        Assert.Null(TextosDeColas.Duplicada(wsd, todas, Vigilada));
        // Si las dos se vigilan, no hay aviso.
        Assert.Null(TextosDeColas.Duplicada(copia, todas, _ => true));
        Assert.Equal("puerto WSD: no se sabe a qué impresora va", wsd.DireccionTexto);
        Assert.Equal("TCP/IP, a 10.9.9.9", copia.DireccionTexto);
    }

    [Fact]
    public void Los_avisos_de_la_cola_son_los_del_agente()
    {
        var cola = Cola("L5590", conserva: false) with { SoloRaw = true };
        Assert.Equal([AvisosDeUnaCola.NoConserva("L5590"), AvisosDeUnaCola.SoloRaw("L5590")], cola.Avisos);
        Assert.Equal("La cola «L5590» no conserva los documentos impresos: el costo se estimará por páginas.", AvisosDeUnaCola.NoConserva("L5590"));
    }

    /// <summary>
    /// Revisión del #400 (A3): el lado elevado siempre termina con un código. Leer las colas con el spooler detenido falla con un tipo que no
    /// es de Windows, y cambiar el atributo puede fallar con otro.
    /// </summary>
    [Fact]
    public void El_lado_elevado_siempre_termina_con_un_codigo()
    {
        var args = ModoConservar.Argumentos("EPSON L5590 Series", true);
        Assert.Equal(ModoConservar.Inesperado, ModoConservar.Hacer(args, () => throw new NotSupportedException("spooler detenido"), (_, _) => { }));
        Assert.Equal(ModoConservar.Inesperado, ModoConservar.Hacer(args, () => ["EPSON L5590 Series"], (_, _) => throw new IOException("otra cosa")));
        Assert.Equal(ModoConservar.WindowsNoLoDejo, ModoConservar.Hacer(args, () => throw new UnauthorizedAccessException(), (_, _) => { }));
    }

    [Fact]
    public void Se_vigila_ve_lo_guardado_sin_mayusculas_y_el_texto_dice_que_hacer()
    {
        var vigiladas = new ColasDeEstaCaja([new ColaVigilada("EPSON L5590 Series", 2)]);
        Assert.True(TextosDeColas.SeVigila(vigiladas, "epson l5590 series"));
        Assert.False(TextosDeColas.SeVigila(vigiladas, "WF-6590 de mostrador"));
        Assert.Equal("No se borran los impresos de «X»: esta caja la vigila, y los que conserva son los que todavía no mide. Para borrarlos, "
            + "primero «No se vigila» y guarda.", TextosDeColas.NoSeBorraVigilada("X"));
    }
}
