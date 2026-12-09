using System.Collections.Concurrent;
using System.Text;
using PapeleriaPos.Impresion;
using PapeleriaPos.Nucleo.Contratos;

namespace PapeleriaPos.Pruebas.Impresion;

/// <summary>
/// La impresora de tickets de prueba: anota lo que le llega y falla como se le pida en cada intento, o se detiene hasta
/// soltarla (como la de la tienda mientras imprime lo de la otra caja).
/// </summary>
internal sealed class TicketeraDePrueba : IImpresora
{
    private int _intentos;

    public bool MuestraVistaPrevia => false;

    /// <summary>Lo que salió, en orden (el texto de cada papel).</summary>
    public ConcurrentQueue<string> Salieron { get; } = new();

    /// <summary>Lo que se le mandó en cada intento, haya salido o no.</summary>
    public ConcurrentQueue<byte[]> Mandados { get; } = new();

    /// <summary>Con qué falla cada intento (el primero es el 1); null: sale.</summary>
    public Func<int, Exception?>? Falla { get; set; }

    /// <summary>Mientras está puesta, lo que llega espera a que se suelte.</summary>
    public TaskCompletionSource? Detenida { get; set; }

    /// <summary>Lo que espera cada intento antes de salir o fallar (el primero es el 1).</summary>
    public Func<int, Task>? AntesDeCadaIntento { get; set; }

    public int Intentos => Volatile.Read(ref _intentos);

    public async Task EnviarAsync(byte[] escPos, CancellationToken ct = default)
    {
        var intento = Interlocked.Increment(ref _intentos);
        Mandados.Enqueue(escPos);
        if (Detenida is { } detenida)
            await detenida.Task.WaitAsync(ct);
        if (AntesDeCadaIntento?.Invoke(intento) is { } antes)
            await antes.WaitAsync(ct);
        if (Falla?.Invoke(intento) is { } error)
            throw error;
        Salieron.Enqueue(Encoding.UTF8.GetString(escPos));
    }

    public static async Task EsperarAsync(Func<bool> condicion, string que)
    {
        var limite = DateTime.UtcNow.AddSeconds(20);
        while (!condicion())
        {
            if (DateTime.UtcNow > limite)
                throw new Xunit.Sdk.XunitException($"No llegó {que}.");
            await Task.Delay(10);
        }
    }

    /// <summary>
    /// Espera a que la cola suelte lo que ya salió. <see cref="Salieron"/> no basta: se anota dentro del envío, y la cola
    /// quita el trabajo de sus pendientes después, ya con el candado; tampoco basta el «… impreso» de la pantalla, que
    /// sale del estado del trabajo, puesto también antes de quitarlo. Los pendientes se leen con ese mismo candado: vacíos,
    /// ya se quitó. Solo después de algo que muestre que el trabajo entró a la cola (la espera de lo que salió o se mandó,
    /// o el «impreso» de la pantalla): antes, la cola vacía es cierta sin probar nada.
    /// </summary>
    public static Task EsperarVaciaAsync(ColaDeImpresion cola) => EsperarAsync(() => cola.Pendientes.Count == 0, "la cola vacía");

    /// <summary>
    /// Espera a que la cola se detenga por lo que no salió, antes de oprimir «Reintentar», «No imprimirlo» o «No imprimir los N».
    /// El «No salió» de la pantalla no basta: sale del estado del trabajo, que se pone antes de que la cola se detenga, ya con
    /// el candado; en ese hueco esos botones no hacen nada (la cola todavía no está detenida). <see cref="ColaDeImpresion.Detenida"/>
    /// se lee con ese mismo candado. Solo después de una señal de que el trabajo no salió (el «No salió» de la pantalla): antes,
    /// no dice nada de ese trabajo. Para revisar el estado de arriba tampoco basta, porque se repinta después: se espera su texto.
    /// </summary>
    public static Task EsperarDetenidaAsync(ColaDeImpresion cola) => EsperarAsync(() => cola.Detenida, "la cola detenida");
}

/// <summary>
/// La cola de la impresora de tickets (entrega 5, parte 3, «Imprimir aparte»): lo que se imprime entra y la pantalla sigue;
/// sale en orden; si la impresora no contesta al conectarse se vuelve a intentar sola; si no sale, la cola se detiene hasta
/// «Reintentar» y nada se pierde. Las esperas se ponen cortas y se espera a cada cosa con un límite: no depende de la PC.
/// </summary>
public sealed class ColaDeImpresionTests
{
    private static readonly TimeSpan[] Cortas = [TimeSpan.FromMilliseconds(1), TimeSpan.FromMilliseconds(1), TimeSpan.FromMilliseconds(1)];

    private static byte[] Papel(string texto) => Encoding.UTF8.GetBytes(texto);

    [Fact]
    public async Task Lo_que_entra_no_espera_a_la_impresora_y_sale_en_orden()
    {
        var impresora = new TicketeraDePrueba { Detenida = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously) };
        var cola = new ColaDeImpresion(impresora, Cortas);

        // La impresora está ocupada con lo primero: lo demás entra igual, al momento.
        var a = cola.Encolar("Ticket A-1", Papel("A"));
        var b = cola.Encolar("Ticket A-2", Papel("B"));
        var c = cola.Encolar("Devolución D-1", Papel("C"));
        await TicketeraDePrueba.EsperarAsync(() => a.Estado == EstadoImpresion.Imprimiendo, "lo primero a la impresora");

        Assert.Equal([EstadoImpresion.Imprimiendo, EstadoImpresion.EnCola, EstadoImpresion.EnCola], new[] { a, b, c }.Select(t => t.Estado));
        Assert.Equal(3, cola.Pendientes.Count);
        Assert.Null(cola.Problema);

        impresora.Detenida.SetResult();
        Assert.True(await c.Resultado.WaitAsync(TimeSpan.FromSeconds(20)));
        Assert.Equal(["A", "B", "C"], impresora.Salieron);
        Assert.All(new[] { a, b, c }, t => Assert.Equal(EstadoImpresion.Impreso, t.Estado));
        Assert.Empty(cola.Pendientes);
    }

    /// <summary>
    /// La impresora de tickets la comparten las dos cajas: si no contesta al conectarse (imprime lo de la otra), no se le mandó
    /// nada y se vuelve a intentar sola, sin que salga dos veces.
    /// </summary>
    [Fact]
    public async Task Si_no_contesta_al_conectarse_se_vuelve_a_intentar_sola()
    {
        var impresora = new TicketeraDePrueba { Falla = n => n <= 2 ? new ErrorAlConectar("No responde la impresora de tickets en 10.0.0.9:9100.") : null };
        var cola = new ColaDeImpresion(impresora, Cortas);
        // Lo que dice la cola cada vez que avisa (avisa en su hilo, justo después de cambiar).
        var vistos = new ConcurrentQueue<EstadoImpresion>();
        cola.Cambio += () =>
        {
            foreach (var t in cola.Pendientes)
                vistos.Enqueue(t.Estado);
        };
        var ticket = cola.Encolar("Ticket A-1", Papel("A"));

        Assert.True(await ticket.Resultado.WaitAsync(TimeSpan.FromSeconds(20)));
        Assert.Equal(3, impresora.Intentos);
        Assert.Equal(["A"], impresora.Salieron);
        Assert.Contains(EstadoImpresion.Ocupada, vistos);
        Assert.Null(cola.Problema);
    }

    /// <summary>
    /// Si no sale, la cola se detiene: lo que sigue espera en su orden (no se salta) y nada se pierde. «Reintentar» lo manda
    /// otra vez, y después lo demás.
    /// </summary>
    [Fact]
    public async Task Si_no_sale_la_cola_espera_a_reintentar_y_sigue_en_orden()
    {
        var apagada = true;
        var impresora = new TicketeraDePrueba { Falla = _ => apagada ? new ErrorAlConectar("No responde la impresora de tickets en 10.0.0.9:9100.") : null };
        var cola = new ColaDeImpresion(impresora, Cortas);

        var a = cola.Encolar("Ticket A-1", Papel("A"));
        Assert.False(await a.Resultado.WaitAsync(TimeSpan.FromSeconds(20)));
        var b = cola.Encolar("Ticket A-2", Papel("B"));

        // Se intentó una vez y otra con cada espera; después, no salió, y lo de atrás no se intentó.
        Assert.Equal(Cortas.Length + 1, impresora.Intentos);
        Assert.Equal(EstadoImpresion.NoSalio, a.Estado);
        Assert.DoesNotContain("Se intentó", a.Motivo);
        Assert.Equal(EstadoImpresion.EnCola, b.Estado);
        Assert.Same(a, cola.Problema);
        Assert.True(cola.Detenida);
        Assert.Equal([a, b], cola.Pendientes);
        Assert.Empty(impresora.Salieron);

        apagada = false;
        cola.Reintentar();
        Assert.True(await b.Resultado.WaitAsync(TimeSpan.FromSeconds(20)));
        Assert.True(await a.Resultado.WaitAsync(TimeSpan.FromSeconds(20)));
        Assert.Equal(["A", "B"], impresora.Salieron);
        Assert.False(cola.Detenida);
        Assert.Empty(cola.Pendientes);
    }

    /// <summary>
    /// Una impresora de Windows cuya llamada no regresa (una compartida de una PC apagada; auditoría, 2026-11-04): pasado el plazo no salió,
    /// avisa que pudo salir, y «No imprimirlo» sirve. Antes se quedaba en «imprimiendo…» y lo demás esperaba hasta cerrar la caja.
    /// </summary>
    [Fact]
    public async Task Una_impresora_que_no_regresa_no_deja_la_cola_colgada()
    {
        var impresora = new TicketeraDePrueba { Detenida = new TaskCompletionSource() };
        var cola = new ColaDeImpresion(impresora, Cortas, plazoDelEnvio: TimeSpan.FromMilliseconds(50));

        var a = cola.Encolar("Ticket A-1", Papel("A"));
        var b = cola.Encolar("Ticket A-2", Papel("B"));

        Assert.False(await a.Resultado.WaitAsync(TimeSpan.FromSeconds(20)));
        Assert.Equal(EstadoImpresion.NoSalio, a.Estado);
        Assert.Contains("mira si salió", a.Motivo);
        Assert.Same(a, cola.Problema);

        impresora.Detenida = null;
        Assert.True(cola.NoImprimir(a));
        Assert.True(await b.Resultado.WaitAsync(TimeSpan.FromSeconds(20)));
    }

    /// <summary>Tras un rato sin impresora: «Reintentar» sacaría los tickets de clientes que ya se fueron; de una vez se dejan todos sin imprimir.</summary>
    [Fact]
    public async Task No_imprimir_los_que_esperan_deja_la_cola_vacia_y_lista()
    {
        var apagada = true;
        var impresora = new TicketeraDePrueba { Falla = _ => apagada ? new IOException("Se acabó el papel de la impresora de tickets: pon papel.") : null };
        var cola = new ColaDeImpresion(impresora, Cortas);
        Assert.Empty(cola.NoImprimirTodos());
        var a = cola.Encolar("Ticket A-1", Papel("A"));
        Assert.False(await a.Resultado.WaitAsync(TimeSpan.FromSeconds(20)));
        var b = cola.Encolar("Ticket A-2", Papel("B"));

        Assert.Equal([a, b], cola.NoImprimirTodos());

        Assert.Equal((EstadoImpresion.SinImprimir, EstadoImpresion.SinImprimir), (a.Estado, b.Estado));
        Assert.Empty(cola.Pendientes);
        Assert.False(cola.Detenida);
        apagada = false;
        Assert.True(await cola.Encolar("Ticket A-3", Papel("C")).Resultado.WaitAsync(TimeSpan.FromSeconds(20)));
        Assert.Equal(["C"], impresora.Salieron);
    }

    /// <summary>
    /// Lo que falla después de mandarle algo (sin papel, no confirmó) pudo salir a medias: no se vuelve a mandar solo, para que
    /// no salga dos veces. Espera a «Reintentar».
    /// </summary>
    [Fact]
    public async Task Lo_que_falla_despues_de_mandarlo_no_se_manda_otra_vez_solo()
    {
        var sinPapel = true;
        var impresora = new TicketeraDePrueba { Falla = _ => sinPapel ? new IOException("Se acabó el papel de la impresora de tickets: pon papel.") : null };
        var cola = new ColaDeImpresion(impresora, Cortas);

        var corte = cola.Encolar("Corte del turno de Ana", Papel("Z"));

        Assert.False(await corte.Resultado.WaitAsync(TimeSpan.FromSeconds(20)));
        Assert.Equal(1, impresora.Intentos);
        Assert.Equal((EstadoImpresion.NoSalio, "Se acabó el papel de la impresora de tickets: pon papel."), (corte.Estado, corte.Motivo));

        sinPapel = false;
        cola.Reintentar();
        Assert.True(await corte.Resultado.WaitAsync(TimeSpan.FromSeconds(20)));
        Assert.Equal(["Z"], impresora.Salieron);
    }

    /// <summary>
    /// El cajón es para dar el cambio en ese momento: el pulso va al principio de su ticket si se manda a tiempo (también si
    /// antes la impresora no contestó al conectarse: no se le había mandado nada), y el cajón se abre aunque luego el papel
    /// no salga; pero no va otra vez con «Reintentar» después de mandárselo.
    /// </summary>
    [Fact]
    public async Task El_cajon_se_abre_con_su_ticket_al_momento_y_no_otra_vez_al_reintentar()
    {
        IReadOnlyList<Elemento> ticket = [new Renglon("Venta A-1")];
        var conCajon = TicketEscPos.Generar(ticket, abrirCajon: true);
        var sinCajon = TicketEscPos.Generar(ticket, abrirCajon: false);
        var impresora = new TicketeraDePrueba
        {
            Falla = n => n switch
            {
                1 => new ErrorAlConectar("No responde la impresora de tickets en 10.0.0.9:9100."),
                2 => new IOException("Se acabó el papel de la impresora de tickets: pon papel."),
                _ => null,
            },
        };
        var cola = new ColaDeImpresion(impresora, Cortas, cajonAlMomento: TimeSpan.FromHours(1));

        var venta = cola.Encolar("Ticket A-1", ticket, abrirCajon: true);
        Assert.False(await venta.Resultado.WaitAsync(TimeSpan.FromSeconds(20)));
        cola.Reintentar();
        Assert.True(await venta.Resultado.WaitAsync(TimeSpan.FromSeconds(20)));

        // Los dos primeros intentos, con el cajón (el primero no llegó; el segundo sí, y falló después); el de «Reintentar», sin.
        Assert.Equal([conCajon, conCajon, sinCajon], impresora.Mandados);
    }

    /// <summary>
    /// Lo que esperó más de la cuenta (detrás de otro, o a la impresora) sale sin abrir el cajón; y si solo era abrirlo (una
    /// entrada de efectivo), ya no se manda nada.
    /// </summary>
    [Fact]
    public async Task Lo_que_espero_de_mas_sale_sin_abrir_el_cajon()
    {
        IReadOnlyList<Elemento> ticket = [new Renglon("Venta A-2")];
        var impresora = new TicketeraDePrueba { Detenida = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously) };
        var cola = new ColaDeImpresion(impresora, Cortas, cajonAlMomento: TimeSpan.Zero);

        var antes = cola.Encolar("Corte del turno de Ana", Papel("Z"));
        var venta = cola.Encolar("Ticket A-2", ticket, abrirCajon: true);
        var cajon = cola.AbrirCajon("El cajón (entrada E-1)");
        await TicketeraDePrueba.EsperarAsync(() => antes.Estado == EstadoImpresion.Imprimiendo, "el corte a la impresora");
        impresora.Detenida.SetResult();

        Assert.True(await cajon.Resultado.WaitAsync(TimeSpan.FromSeconds(20)));
        Assert.True(await venta.Resultado.WaitAsync(TimeSpan.FromSeconds(20)));
        Assert.Equal([Papel("Z"), TicketEscPos.Generar(ticket, abrirCajon: false)], impresora.Mandados);
        Assert.Equal(EstadoImpresion.Impreso, cajon.Estado);
        Assert.Empty(cola.Pendientes);
    }

    /// <summary>
    /// «No imprimirlo»: lo que no salió (con «no confirmó» pudo salir ya; o el cliente ya se fue) se deja sin imprimir y la
    /// cola sigue con lo demás, en su orden. Solo lo que no salió: lo que espera su turno no se deja así.
    /// </summary>
    [Fact]
    public async Task No_imprimirlo_deja_lo_que_no_salio_y_la_cola_sigue_en_orden()
    {
        var impresora = new TicketeraDePrueba { Falla = n => n == 1 ? new IOException("La impresora de tickets no confirmó que lo recibió.") : null };
        var cola = new ColaDeImpresion(impresora, Cortas);
        var a = cola.Encolar("Ticket A-1", Papel("A"));
        Assert.False(await a.Resultado.WaitAsync(TimeSpan.FromSeconds(20)));
        var b = cola.Encolar("Ticket A-2", Papel("B"));
        var c = cola.Encolar("Ticket A-3", Papel("C"));
        Assert.False(cola.NoImprimir(b));
        Assert.True(cola.Detenida);

        Assert.True(cola.NoImprimir(a));

        Assert.True(await c.Resultado.WaitAsync(TimeSpan.FromSeconds(20)));
        Assert.Equal(["B", "C"], impresora.Salieron);
        Assert.Equal(EstadoImpresion.SinImprimir, a.Estado);
        Assert.Equal(3, impresora.Intentos);
        Assert.False(cola.Detenida);
        Assert.Empty(cola.Pendientes);
        // Ya no está en la cola: otra vez no hace nada.
        Assert.False(cola.NoImprimir(a));
    }

    /// <summary>
    /// «No imprimirlo» en el ticket de una venta que todavía no salía (2026-10-22): se hace lo que se pidió al encolarlo (la caja
    /// le dice a la caja principal que sigue sin salir), una vez. Si sale, o con «Reintentar», no.
    /// </summary>
    [Fact]
    public async Task No_imprimirlo_hace_lo_que_se_pidio_al_encolarlo_y_solo_eso()
    {
        var impresora = new TicketeraDePrueba { Falla = n => n is 1 or 2 ? new IOException("Sin papel.") : null };
        var cola = new ColaDeImpresion(impresora, Cortas);
        var dejados = new List<string>();
        IReadOnlyList<Elemento> papel = [new Renglon("Venta A-1")];

        var venta = cola.Encolar("Ticket A-1", papel, abrirCajon: false, () => dejados.Add("A-1"));
        Assert.False(await venta.Resultado.WaitAsync(TimeSpan.FromSeconds(20)));
        cola.Reintentar();
        Assert.False(await venta.Resultado.WaitAsync(TimeSpan.FromSeconds(20)));
        Assert.Empty(dejados);

        Assert.True(cola.NoImprimir(venta));
        Assert.Equal(["A-1"], dejados);
        Assert.False(cola.NoImprimir(venta));
        Assert.Equal(["A-1"], dejados);

        // El que sale no avisa nada.
        var otra = cola.Encolar("Ticket A-2", papel, abrirCajon: false, () => dejados.Add("A-2"));
        Assert.True(await otra.Resultado.WaitAsync(TimeSpan.FromSeconds(20)));
        Assert.Equal(["A-1"], dejados);
    }

    /// <summary>
    /// Lo que no se puede armar para la impresora (el logo del ticket dañado) no truena al encolarlo, donde la venta ya quedó
    /// guardada: entra como «no salió», con su motivo y su documento (para verlo en pantalla), sin mandarle nada a la
    /// impresora. La cola se detiene en él como en lo demás; «Reintentar» lo vuelve a armar, y «No imprimirlo» lo deja.
    /// </summary>
    [Fact]
    public async Task Lo_que_no_se_puede_armar_entra_como_no_salio_con_su_documento()
    {
        IReadOnlyList<Elemento> ticket = [new Imagen(new LogoTicketDto(8, 3, Convert.ToBase64String(new byte[] { 0xFF, 0x81 }))), new Renglon("Venta A-1")];
        var impresora = new TicketeraDePrueba();
        var cola = new ColaDeImpresion(impresora, Cortas);

        var venta = cola.Encolar("Ticket A-1", ticket, abrirCajon: true);

        Assert.Equal(EstadoImpresion.NoSalio, venta.Estado);
        Assert.Equal("No se pudo armar para la impresora. El logotipo del ticket está dañado: no tiene el tamaño que dice. Vuelve a ponerlo en Configuración › Ticket.",
            venta.Motivo);
        Assert.Same(ticket, venta.Documento);
        Assert.False(await venta.Resultado.WaitAsync(TimeSpan.FromSeconds(20)));
        var siguiente = cola.Encolar("Ticket A-2", Papel("B"));
        Assert.True(cola.Detenida);
        Assert.Same(venta, cola.Problema);

        cola.Reintentar();
        Assert.False(await venta.Resultado.WaitAsync(TimeSpan.FromSeconds(20)));
        Assert.Equal(EstadoImpresion.NoSalio, venta.Estado);
        Assert.Equal(EstadoImpresion.EnCola, siguiente.Estado);
        Assert.Equal(0, impresora.Intentos);

        Assert.True(cola.NoImprimir(venta));
        Assert.True(await siguiente.Resultado.WaitAsync(TimeSpan.FromSeconds(20)));
        Assert.Equal(["B"], impresora.Salieron);
    }

    [Fact]
    public void Hay_una_sola_cola_por_impresora()
    {
        var una = new TicketeraDePrueba();
        var otra = new TicketeraDePrueba();

        Assert.Same(ColaDeImpresion.De(una), ColaDeImpresion.De(una));
        Assert.NotSame(ColaDeImpresion.De(una), ColaDeImpresion.De(otra));
        Assert.True(ColaDeImpresion.De(new SinImpresora()).MuestraVistaPrevia);
    }
}
