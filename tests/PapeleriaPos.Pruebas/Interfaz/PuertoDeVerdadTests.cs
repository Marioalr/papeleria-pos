using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Ports;
using System.Runtime.InteropServices;
using System.Text;
using PapeleriaPos.Interfaz;

namespace PapeleriaPos.Pruebas.Interfaz;

/// <summary>Solo en Linux: una terminal virtual (pty) hace del puerto COM.</summary>
public sealed class FactConTerminalVirtualAttribute : FactAttribute
{
    public FactConTerminalVirtualAttribute()
    {
        if (!OperatingSystem.IsLinux() || !File.Exists("/dev/ptmx"))
            Skip = "La terminal virtual que hace del puerto COM es de Linux; en Windows corren las de mentira.";
    }
}

/// <summary>
/// Una terminal virtual de Linux (pty): lo que se escribe en su lado maestro llega a su lado esclavo («/dev/pts/N»), que se abre
/// como un puerto COM con System.IO.Ports. Así se prueba la lectura de verdad de la caja (<see cref="PuertosDelSistema"/>: abrir,
/// esperar con su plazo, leer lo que llega en pedazos y soltar la lectura al cerrar), no solo el puerto de mentira.
/// </summary>
internal sealed class TerminalVirtual : IDisposable
{
    /// <summary>
    /// O_RDWR, O_NOCTTY y O_CLOEXEC de Linux. El último: un programa que otra prueba lance mientras la terminal está abierta no se
    /// queda con el lado maestro. Si se quedara con él, cerrarlo aquí no haría desaparecer la terminal hasta que ese programa
    /// terminara: el lado esclavo seguiría vivo, sin datos, y una prueba que la cierra para que el puerto «desaparezca» vería un
    /// puerto que sigue ahí.
    /// </summary>
    private const int LecturaEscritura = 2, SinTerminalDeControl = 0x100, NoPasaAProgramasNuevos = 0x80000;

    [DllImport("libc", SetLastError = true)]
    private static extern int posix_openpt(int flags);

    [DllImport("libc", SetLastError = true)]
    private static extern int grantpt(int fd);

    [DllImport("libc", SetLastError = true)]
    private static extern int unlockpt(int fd);

    [DllImport("libc", SetLastError = true)]
    private static extern int ptsname_r(int fd, byte[] buf, nint buflen);

    [DllImport("libc", SetLastError = true)]
    private static extern nint write(int fd, byte[] buf, nint count);

    [DllImport("libc", SetLastError = true)]
    private static extern int close(int fd);

    private int _maestro;

    private TerminalVirtual(int maestro, string esclavo) => (_maestro, Esclavo) = (maestro, esclavo);

    /// <summary>El nombre del lado que se abre como puerto: «/dev/pts/7».</summary>
    public string Esclavo { get; }

    public static TerminalVirtual Abrir()
    {
        var maestro = posix_openpt(LecturaEscritura | SinTerminalDeControl | NoPasaAProgramasNuevos);
        if (maestro < 0 || grantpt(maestro) != 0 || unlockpt(maestro) != 0)
            throw new IOException($"No se abrió la terminal virtual (errno {Marshal.GetLastPInvokeError()}).");
        var nombre = new byte[128];
        if (ptsname_r(maestro, nombre, nombre.Length) != 0)
            throw new IOException($"Sin el nombre de la terminal virtual (errno {Marshal.GetLastPInvokeError()}).");
        return new TerminalVirtual(maestro, Encoding.ASCII.GetString(nombre, 0, Array.IndexOf(nombre, (byte)0)));
    }

    /// <summary>Lo que «manda el lector».</summary>
    public void Escribir(string texto)
    {
        var bytes = Encoding.Latin1.GetBytes(texto);
        if (write(_maestro, bytes, bytes.Length) != bytes.Length)
            throw new IOException($"No se escribió en la terminal virtual (errno {Marshal.GetLastPInvokeError()}).");
    }

    public void Dispose()
    {
        if (_maestro > 0)
            close(_maestro);
        _maestro = -1;
    }
}

public sealed class PuertoDeVerdadTests
{
    /// <summary>
    /// Lo que se espera pasa en milisegundos; el plazo, amplio, solo es para que una prueba rota no se quede para siempre (con la suite
    /// cargada, el vencimiento de una lectura puede tardar en dispararse).
    /// </summary>
    private static async Task EsperarAsync(Func<bool> condicion, Func<string> que)
    {
        var reloj = Stopwatch.StartNew();
        while (!condicion())
        {
            if (reloj.Elapsed > TimeSpan.FromSeconds(30))
                throw new TimeoutException($"No pasó: {que()}.");
            await Task.Delay(10);
        }
    }

    [FactConTerminalVirtual]
    public async Task El_puerto_de_verdad_lee_los_codigos_en_pedazos_con_su_fin_o_su_pausa_y_suelta_la_lectura_al_cerrar()
    {
        using var terminal = TerminalVirtual.Abrir();
        // Una terminal virtual no tiene las líneas DTR y RTS de un puerto: abre igual, sin ellas.
        // La pausa que termina un código, larga: con la PC cargada (el CI de Linux, 2026-11-09, dos veces en un día) la prueba se atrasaba más
        // de los 80 ms de antes entre «75» y «02», y el lector, con razón, los daba por dos códigos. La pausa de verdad la prueban las del
        // puerto de mentira, con su reloj.
        var ajustes = new AjustesLector(terminal.Esclavo) { Silencio = 1500 };
        var lector = new LectorPorPuerto(ajustes, null, new PuertosDelSistema(), reintento: TimeSpan.FromMilliseconds(200));
        var codigos = new ConcurrentQueue<string>();
        lector.Codigo += l => codigos.Enqueue(l.Codigo!);
        // Lo último que leyó del puerto, para mandar el segundo pedazo cuando ya leyó el primero (sin contar milisegundos).
        var leido = new StringBuilder();
        lector.Pedazo += (bytes, _) =>
        {
            lock (leido)
                leido.Append(Encoding.Latin1.GetString(bytes));
        };
        bool YaLeyo(string final)
        {
            lock (leido)
                return leido.ToString().EndsWith(final, StringComparison.Ordinal);
        }
        lector.Iniciar();
        await EsperarAsync(() => lector.Estado.Situacion == SituacionLector.Listo, () => $"que abra {terminal.Esclavo} ({lector.Estado.Situacion}: {lector.Estado.Detalle})");

        terminal.Escribir("7501234567890\r\n");
        terminal.Escribir("75");
        // En dos pedazos de verdad: el segundo sale cuando el lector ya leyó el primero.
        await EsperarAsync(() => YaLeyo("75"), () => "que lea el primer pedazo");
        terminal.Escribir("02\r");
        terminal.Escribir("A-000123");
        await EsperarAsync(() => codigos.Count == 3, () => $"los tres códigos (llegaron {string.Join(", ", codigos)})");

        Assert.Equal(["7501234567890", "7502", "A-000123"], codigos);
        Assert.Equal([FinLeido.Pausa, FinLeido.CR, FinLeido.CRLF], lector.Ultimas.Select(l => l.Fin));

        // Al cerrar la caja, la lectura que esperaba se suelta: el hilo del lector termina.
        var cerrar = lector.DisposeAsync().AsTask();
        Assert.True(await Task.WhenAny(cerrar, Task.Delay(TimeSpan.FromSeconds(5))) == cerrar, "La lectura no se soltó al cerrar.");
    }

    [FactConTerminalVirtual]
    public async Task Con_el_puerto_abierto_por_otro_dice_ocupado_y_si_desaparece_dice_sin_conectar()
    {
        var terminal = TerminalVirtual.Abrir();
        var ajustes = new AjustesLector(terminal.Esclavo);
        await using var primero = new LectorPorPuerto(ajustes, null, new PuertosDelSistema(), reintento: TimeSpan.FromMilliseconds(100));
        primero.Iniciar();
        await EsperarAsync(() => primero.Estado.Situacion == SituacionLector.Listo, () => $"que abra el primero ({primero.Estado.Situacion}: {primero.Estado.Detalle})");

        // Otro programa con el mismo puerto (como eleventa y la caja): el segundo dice ocupado y lo sigue intentando.
        await using (var segundo = new LectorPorPuerto(ajustes, null, new PuertosDelSistema(), reintento: TimeSpan.FromMilliseconds(100)))
        {
            segundo.Iniciar();
            await EsperarAsync(() => segundo.Estado.Situacion == SituacionLector.Ocupado, () => $"ocupado ({segundo.Estado.Situacion}: {segundo.Estado.Detalle})");
            Assert.Equal("Lector ocupado: ¿eleventa abierto?", segundo.Estado.Chip);
        }

        // Desaparece el puerto (como un lector USB que se desconecta): el primero lo nota, sin girar, y lo busca. Aunque una lectura venza
        // justo entonces (la prueba de abajo).
        terminal.Dispose();
        await EsperarAsync(() => primero.Estado.Situacion == SituacionLector.SinConectar, () => $"sin conectar ({primero.Estado.Situacion}: {primero.Estado.Detalle})");
    }

    [FactConTerminalVirtual]
    public async Task Si_desaparece_justo_cuando_vence_una_lectura_leer_lo_dice_y_no_regresa_vacio_para_siempre()
    {
        // Lo que con la suite cargada dejaba al lector «listo» con el puerto ya desaparecido (CI de Linux, 2026-11-08 y 2026-12-03): una
        // lectura vence justo cuando el puerto desaparece. El lazo que lee de System.IO.Ports ve el error con la lectura ya vencida, no
        // se lo da a nadie y se detiene; desde ahí cada lectura solo vence. Aquí, a propósito: una lectura que se cancela y, enseguida,
        // se cierra la terminal. Así queda unas 7 de cada 10 veces (el lazo a veces quita la cancelada antes de ver el cierre): se repite.
        for (var vuelta = 0; vuelta < 5; vuelta++)
        {
            using var terminal = TerminalVirtual.Abrir();
            var serie = new SerialPort(terminal.Esclavo);
            serie.Open();
            using var abierto = new PuertosDelSistema.Abierto(serie);
            using (var vence = new CancellationTokenSource())
            {
                var lectura = serie.BaseStream.ReadAsync(new byte[16], 0, 16, vence.Token);
                // Que el lazo ya la esté esperando.
                await Task.Delay(20);
                vence.Cancel();
                terminal.Dispose();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => lectura);
            }

            // La lectura del lector dice que falló (y el lector lo vuelve a buscar); antes regresaba 0, «nada llegó», cada vez.
            var fallo = Record.Exception(() => abierto.Leer(new byte[256], TimeSpan.FromMilliseconds(100)));
            Assert.True(fallo is IOException or ObjectDisposedException, $"Vuelta {vuelta}: leer no dijo que el puerto desapareció ({fallo?.GetType().Name ?? "regresó sin datos"}).");
        }
    }

    [FactConTerminalVirtual]
    public void Un_programa_que_se_lanza_con_la_terminal_abierta_no_la_mantiene_viva_al_cerrarla()
    {
        // Las pruebas de aquí cierran la terminal para que el puerto desaparezca. Hay otras pruebas que lanzan programas, y la suite corre
        // clases a la par: si un programa lanzado justo entonces se quedara con el lado maestro, la terminal seguiría viva hasta que
        // terminara, y leer regresaría sin datos en vez de decir que el puerto ya no está (la de arriba salió roja así, con la suite
        // cargada). Aquí, a propósito: un programa que se lanza con la terminal abierta y sigue vivo cuando se cierra.
        using var terminal = TerminalVirtual.Abrir();
        var serie = new SerialPort(terminal.Esclavo);
        serie.Open();
        using var abierto = new PuertosDelSistema.Abierto(serie);
        using var programa = Process.Start(new ProcessStartInfo("sleep", "60") { UseShellExecute = false })!;
        try
        {
            terminal.Dispose();
            var fallo = Record.Exception(() => abierto.Leer(new byte[256], TimeSpan.FromMilliseconds(100)));
            Assert.True(fallo is IOException or ObjectDisposedException, $"Leer no dijo que el puerto desapareció ({fallo?.GetType().Name ?? "regresó sin datos"}).");
        }
        finally
        {
            programa.Kill();
            programa.WaitForExit();
        }
    }
}
