using System.Net.Http.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using PapeleriaPos.Impresion;
using PapeleriaPos.Impresiones;
using PapeleriaPos.Impresiones.Contratos;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Interfaz.Componentes;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Control;
using PapeleriaPos.Pruebas.Servicio;

namespace PapeleriaPos.Pruebas.Interfaz;

/// <summary>
/// Configuración › Impresoras e impresiones › «Colas de esta PC» (2026-12-09; el dueño: «se debe abrir el notepad cada vez?»): qué cola de esta PC es qué
/// impresora, sin editar caja.json, todo con teclado. Con unas colas falsas (lo de Windows se prueba en su trabajo del CI y en la tienda).
/// Nombres inventados.
/// </summary>
public sealed class ColasDeEstaPcEnConfiguracionTests(ServicioDePrueba servicio) : IClassFixture<ServicioDePrueba>, IDisposable
{
    private readonly string _carpeta = Path.Combine(Path.GetTempPath(), $"colas-pc-{Guid.NewGuid():N}");

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_carpeta))
                Directory.Delete(_carpeta, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Lo quita la siguiente limpieza de la carpeta temporal.
        }
    }

    /// <summary>Las colas de una PC de mentira: lo que se guarda y lo que se pide, para revisarlo.</summary>
    private sealed class ColasFalsas(IReadOnlyList<ColaDeWindows> colas, IReadOnlyList<ColaVigilada> vigiladas, bool esPrueba = false, bool quitarImpresos = true)
        : IColasDeEstaPc
    {
        public List<IReadOnlyList<ColaVigilada>> Guardadas { get; } = [];
        public List<(string Cola, bool Conservar, bool ComoAdministrador)> Pedidos { get; } = [];
        public List<string> Borradas { get; } = [];
        public ResultadoConservar AlConservar { get; set; } = ResultadoConservar.Denegado;
        public ResultadoConservar ComoAdministrador { get; set; } = ResultadoConservar.Cancelado;
        public List<ColaDeWindows> Lista { get; } = [.. colas];

        public bool EsPrueba => esPrueba;
        public bool QuitarImpresos => quitarImpresos;
        public ColasDeEstaCaja Vigiladas { get; } = new(vigiladas);
        public IReadOnlyList<ColaDeWindows> Leer() => [.. Lista];
        public string? DelAgente(string cola) => Vigiladas.Colas.Any(c => c.Cola == cola) ? $"Vigilando «{cola}»" : null;

        public Task<ResultadoConservar> ConservarAsync(string cola, bool conservar)
        {
            Pedidos.Add((cola, conservar, false));
            return Task.FromResult(AlConservar);
        }

        public Task<ResultadoConservar> ConservarComoAdministradorAsync(string cola, bool conservar, CancellationToken dejarDeEsperar)
        {
            Pedidos.Add((cola, conservar, true));
            if (ComoAdministrador == ResultadoConservar.Quedo)
            {
                var i = Lista.FindIndex(c => c.Nombre == cola);
                Lista[i] = Lista[i] with { Conserva = conservar };
            }
            return Task.FromResult(ComoAdministrador);
        }

        /// <summary>Lo que lanza Windows al borrar (la cola se quitó, el spooler se detuvo); vacío, borra.</summary>
        public Exception? AlBorrar { get; set; }

        public Task<(int Borrados, int Quedaron)> BorrarImpresosAsync(string cola)
        {
            if (AlBorrar is not null)
                return Task.FromException<(int, int)>(AlBorrar);
            Borradas.Add(cola);
            var i = Lista.FindIndex(c => c.Nombre == cola);
            var antes = Lista[i].Impresos;
            Lista[i] = Lista[i] with { Impresos = 1, ImpresosRecientes = 0 };
            return Task.FromResult((antes - 1, 1));
        }

        public Task<IReadOnlyList<string>> GuardarAsync(IReadOnlyList<ColaVigilada> elegidas)
        {
            if (esPrueba)
                throw new InvalidOperationException("prueba");
            Guardadas.Add(elegidas);
            Vigiladas.Poner(elegidas);
            return Task.FromResult<IReadOnlyList<string>>([]);
        }
    }

    private static ColaDeWindows Wf => new("WF-6590 de mostrador", "EPSON WF-6590 Series", "IP_wf", PuertoDeLaCola.TcpIp, "10.9.9.1", true, false, 0, 0);

    private static ColaDeWindows L5590 => new("EPSON L5590 Series", "EPSON L5590 Series", "IP_l5590", PuertoDeLaCola.TcpIp, "10.9.9.2", true, false, 37, 5);

    private static ColaDeWindows Copia => new("EPSON L5590 Series (copia 1)", "EPSON L5590 Series", "IP_l5590b", PuertoDeLaCola.TcpIp, "10.9.9.2", false, true, 0, 0);

    private async Task<(CajaDto Caja, SesionDto Sesion, HttpClient Http)> EntrarAsync(string usuario = "dueno", string pin = "3333")
    {
        var http = servicio.Fabrica.CreateClient();
        var caja = (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single();
        var sesion = (await (await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada(usuario, pin))).Content.ReadFromJsonAsync<SesionDto>())!;
        return (caja, sesion, http);
    }

    private ServiceProvider Servicios(IColasDeEstaPc colas, HttpClient? cliente = null)
    {
        var conexion = new ConexionCaja { Servicio = new Uri("http://localhost/") };
        return new ServiceCollection()
            .AddSingleton(conexion)
            .AddSingleton(new ClienteCaja(cliente ?? servicio.Fabrica.CreateClient(), conexion))
            .AddSingleton<IImpresora>(new SinImpresora())
            .AddSingleton<IJSRuntime>(new PaginaQueContesta())
            .AddScoped<ModuloCaja>()
            .AddSingleton(new RegistroDiario(_carpeta, "caja"))
            .AddSingleton(colas)
            .BuildServiceProvider();
    }

    private static IReadOnlyList<ImpresoraDto> Impresoras =>
    [
        new(1, "WF-6590", PerfilImpresora.WF6590, true, new EstadoImpresoraDto(new ConfiguracionImpresoraDto(null, 15, 5), null, null, null), false),
        new(2, "L5590", PerfilImpresora.L5590, true, new EstadoImpresoraDto(new ConfiguracionImpresoraDto(null, 15, 5), null, null, null), true),
    ];

    private static async Task<PantallaSinNavegador> AbrirAsync(ServiceProvider servicios, CajaDto caja, SesionDto sesion, bool conControlPrint = false)
    {
        var pantalla = new PantallaSinNavegador(servicios);
        await pantalla.AbrirAsync<ColasDeEstaPc>(new()
        {
            [nameof(ColasDeEstaPc.Caja)] = caja,
            [nameof(ColasDeEstaPc.Sesion)] = sesion,
            [nameof(ColasDeEstaPc.Impresoras)] = Impresoras,
            [nameof(ColasDeEstaPc.ConControlPrint)] = conControlPrint,
        });
        return pantalla;
    }

    private static Task ElegirAsync(PantallaSinNavegador p, string id, string valor) =>
        p.PorIdAsync(id).ContinueWith(async e => await p.DispararAsync(await e, "onchange", new ChangeEventArgs { Value = valor })).Unwrap();

    [Fact]
    public async Task Cada_cola_con_lo_que_daba_PowerShell_y_sus_avisos_en_rojo_como_texto()
    {
        var (caja, sesion, _) = await EntrarAsync();
        var colas = new ColasFalsas([Wf, L5590, Copia], [new ColaVigilada("WF-6590 de mostrador", 1), new ColaVigilada("EPSON L5590 Series (copia 1)", 2)]);
        await using var servicios = Servicios(colas);
        await using var p = await AbrirAsync(servicios, caja, sesion);

        var texto = PantallaSinNavegador.Limpio(await p.TextoAsync());
        Assert.Contains("Colas de esta PC", texto);
        // Las columnas (sin espacio entre celdas en el texto de la pantalla de prueba).
        Assert.Contains("ColaEs la impresoraTrámitesConserva impresosEMF o RAWEl agente", texto);
        // La copia vigilada: no conserva y está en RAW, con los textos del agente.
        Assert.Contains(AvisosDeUnaCola.NoConserva("EPSON L5590 Series (copia 1)"), texto);
        Assert.Contains(AvisosDeUnaCola.SoloRaw("EPSON L5590 Series (copia 1)"), texto);
        Assert.Contains("RAW: no se puede medir", texto);
        // La L5590 sin vigilar: conserva 37 y nada los quita; va a la misma impresora que la copia vigilada (misma IP).
        Assert.Contains("Conserva 37 documentos impresos de clientes y nada los quita.", texto);
        Assert.Contains("Va a la misma impresora que «EPSON L5590 Series (copia 1)»: lo que se imprima por esta cola no se mide y no sale en F2.", texto);
        Assert.Contains("Vigilando «WF-6590 de mostrador»", texto);
        // La primera vigilada es la de los trámites, como hasta hoy (C8).
        Assert.True((await p.PorIdAsync("cola-0-tramites")).Atributos.ContainsKey("checked"));
        Assert.DoesNotContain("se juntan", texto);

        // La flecha a la derecha abre el detalle de la fila; la izquierda lo cierra.
        await p.TeclaAsync("cola-1", "ArrowRight");
        var detalle = PantallaSinNavegador.Limpio((await p.PorIdAsync("cola-1-detalle")).Texto);
        Assert.Contains("Driver: EPSON L5590 Series · Puerto: IP_l5590 (TCP/IP, a 10.9.9.2) · de esta PC", detalle);
        Assert.Contains("Documentos impresos que guarda: 37 (de las últimas 24 horas: 5).", detalle);
        await p.TeclaAsync("cola-1", "ArrowLeft");
        Assert.DoesNotContain("Documentos impresos que guarda", await p.TextoAsync());
        Assert.Empty(p.Errores);
    }

    [Fact]
    public async Task Elegir_con_teclado_guardar_con_numeros_explicitos_y_queda_en_el_registro_y_la_bitacora()
    {
        var (caja, sesion, _) = await EntrarAsync();
        var colas = new ColasFalsas([Wf, L5590, Copia], [new ColaVigilada("WF-6590 de mostrador", 1)]);
        await using var servicios = Servicios(colas);
        await using var p = await AbrirAsync(servicios, caja, sesion);

        // La L5590 como la 2 y la de los trámites con la barra espaciadora.
        await ElegirAsync(p, "cola-1-numero", "2");
        await p.TeclaAsync("cola-1", " ");
        Assert.True((await p.PorIdAsync("cola-1-tramites")).Atributos.ContainsKey("checked"));

        // Tiene 37 impresos: antes de guardar se dice qué les pasa; Escape lo deja como estaba.
        await p.OprimirAsync(await p.PorIdAsync("colas-guardar"));
        var confirmar = PantallaSinNavegador.Limpio((await p.PorIdAsync("colas-confirmar")).Texto);
        Assert.StartsWith("Esta cola tiene 37 documentos impresos. Los de las últimas 24 horas (5) llegan a F2 para cobrarse; los demás (32) se quitan sin subir.", confirmar);
        Assert.EndsWith("Enter guarda · Escape cancela", confirmar);
        await p.TeclaAsync("colas-confirmar", "Escape");
        Assert.Empty(colas.Guardadas);
        await p.OprimirAsync(await p.PorIdAsync("colas-guardar"));
        await p.TeclaAsync("colas-confirmar", "Enter");

        // B5: todas con su número, la de los trámites primero.
        Assert.Equal([new ColaVigilada("EPSON L5590 Series", 2), new ColaVigilada("WF-6590 de mostrador", 1)], Assert.Single(colas.Guardadas));
        Assert.StartsWith("Guardado: la caja ya vigila estas colas, sin cerrarla.", PantallaSinNavegador.Limpio((await p.PorIdAsync("colas-resultado")).Texto));
        var registro = File.ReadAllText(Directory.GetFiles(_carpeta).Single());
        Assert.Contains("Colas de esta PC: Dueño de prueba puso «EPSON L5590 Series» como la impresora 2 (antes: no se vigilaba); guardado.", registro);
        await using var db = servicio.Base();
        var anotada = await db.Bitacora.AsNoTracking().Where(b => b.Accion == AccionControlada.ConfigurarImpresora && b.CajaId == caja.Id)
            .OrderByDescending(b => b.FechaUtc).FirstAsync();
        Assert.Equal($"Colas de esta PC: «EPSON L5590 Series» en «{caja.Nombre}» pasa de «no se vigila» a «la impresora 2»", anotada.Detalle);
        Assert.Empty(p.Errores);
    }

    [Fact]
    public async Task Esc_con_cambios_avisa_y_otra_vez_los_deja_como_estaban()
    {
        var (caja, sesion, _) = await EntrarAsync();
        var colas = new ColasFalsas([Wf, L5590], [new ColaVigilada("WF-6590 de mostrador", 1)]);
        await using var servicios = Servicios(colas);
        await using var p = await AbrirAsync(servicios, caja, sesion);

        await ElegirAsync(p, "cola-1-numero", "2");
        // Con cambios, la fila es de la sección (data-esc): Escape no cierra la Configuración.
        Assert.True((await p.PorIdAsync("cola-1")).Atributos.ContainsKey("data-esc"));
        await p.TeclaAsync("cola-1", "Escape");
        Assert.Contains("Hay cambios sin guardar en las colas de esta PC", await p.TextoAsync());
        await p.TeclaAsync("cola-1", "Escape");
        Assert.Contains("Las colas se quedaron como estaban; Esc otra vez sale.", await p.TextoAsync());
        Assert.False((await p.PorIdAsync("cola-1")).Atributos.ContainsKey("data-esc"));
        Assert.Empty(colas.Guardadas);
    }

    /// <summary>
    /// Una tecla en un control de la fila como en el navegador (revisión del #400): primero el keydown del control; si no lo detiene, sube al
    /// de la fila que lo contiene. <see cref="PantallaSinNavegador.TeclaAsync"/> solo lo da al elemento que se le pide.
    /// </summary>
    private static async Task TeclaEnUnControlAsync(PantallaSinNavegador p, string control, string fila, string tecla)
    {
        var suyo = await p.PorIdAsync(control);
        var datos = new KeyboardEventArgs { Key = tecla };
        if (suyo.Eventos.ContainsKey("onkeydown"))
            await p.DispararAsync(suyo, "onkeydown", datos);
        if (suyo.Atributos.GetValueOrDefault("__internal_stopPropagation_onkeydown") is not true)
            await p.DispararAsync(await p.PorIdAsync(fila), "onkeydown", datos);
    }

    [Fact]
    public async Task Las_teclas_en_la_lista_o_el_radio_de_una_fila_no_suben_a_la_fila()
    {
        var (caja, sesion, _) = await EntrarAsync();
        var colas = new ColasFalsas([Wf, L5590, Copia], [new ColaVigilada("WF-6590 de mostrador", 1)]);
        await using var servicios = Servicios(colas);
        await using var p = await AbrirAsync(servicios, caja, sesion);

        // Recién elegido el número, el foco sigue en la lista: un Esc avisa y el cambio sigue ahí.
        await ElegirAsync(p, "cola-1-numero", "2");
        await TeclaEnUnControlAsync(p, "cola-1-numero", "cola-1", "Escape");
        Assert.Contains("Hay cambios sin guardar en las colas de esta PC", await p.TextoAsync());
        Assert.Equal("2", (await p.PorIdAsync("cola-1-numero")).Valor);
        // Las flechas y la barra son de la lista: ni abren el detalle ni marcan los trámites.
        foreach (var tecla in new[] { "ArrowRight", " ", "ArrowDown" })
            await TeclaEnUnControlAsync(p, "cola-1-numero", "cola-1", tecla);
        Assert.Equal("false", (await p.PorIdAsync("cola-1")).Atributos.GetValueOrDefault("aria-expanded"));
        Assert.False((await p.PorIdAsync("cola-1-tramites")).Atributos.ContainsKey("checked"));
        // En el radio, igual: las flechas no abren el detalle.
        await TeclaEnUnControlAsync(p, "cola-1-tramites", "cola-1", "ArrowRight");
        Assert.Equal("false", (await p.PorIdAsync("cola-1")).Atributos.GetValueOrDefault("aria-expanded"));
        // Esc otra vez, en la lista: lo deja como estaba.
        await TeclaEnUnControlAsync(p, "cola-1-numero", "cola-1", "Escape");
        Assert.Contains("Las colas se quedaron como estaban; Esc otra vez sale.", await p.TextoAsync());
        // La lista vuelve a «No se vigila» por su value: ya elegida a mano, el navegador no hace caso de «selected» en las opciones.
        Assert.Equal("", (await p.PorIdAsync("cola-1-numero")).Valor);
        Assert.Empty(colas.Guardadas);
        Assert.Empty(p.Errores);
    }

    [Fact]
    public async Task Conservar_con_la_caja_y_si_Windows_no_deja_como_administrador_con_lo_que_quedo()
    {
        var (caja, sesion, _) = await EntrarAsync();
        var colas = new ColasFalsas([Wf, Copia], [new ColaVigilada("WF-6590 de mostrador", 1)]);
        await using var servicios = Servicios(colas);
        await using var p = await AbrirAsync(servicios, caja, sesion);
        await p.TeclaAsync("cola-1", "ArrowRight");

        await p.OprimirAsync(await p.PorIdAsync("cola-1-conservar"));
        Assert.Contains("Windows no deja cambiarlo con los derechos de la caja", PantallaSinNavegador.Limpio((await p.PorIdAsync("cola-1-mensaje")).Texto));
        // Cancelada la ventana de Windows: se dice.
        await p.OprimirAsync(await p.PorIdAsync("cola-1-administrador"));
        Assert.Equal("No se cambió: se canceló la ventana de administrador.", PantallaSinNavegador.Limpio((await p.PorIdAsync("cola-1-mensaje")).Texto));
        // Otra vez, y ahora sí: se vuelve a leer la cola y se dice lo que quedó.
        await p.OprimirAsync(await p.PorIdAsync("cola-1-conservar"));
        colas.ComoAdministrador = ResultadoConservar.Quedo;
        await p.OprimirAsync(await p.PorIdAsync("cola-1-administrador"));
        Assert.Equal("Conserva impresos: sí.", PantallaSinNavegador.Limpio((await p.PorIdAsync("cola-1-mensaje")).Texto));
        Assert.Equal([("EPSON L5590 Series (copia 1)", true, false), ("EPSON L5590 Series (copia 1)", true, true), ("EPSON L5590 Series (copia 1)", true, false),
            ("EPSON L5590 Series (copia 1)", true, true)], colas.Pedidos);
        var registro = File.ReadAllText(Directory.GetFiles(_carpeta).Single());
        Assert.Contains("Colas de esta PC: Dueño de prueba, Activar «Conservar documentos impresos» en «EPSON L5590 Series (copia 1)» como administrador: quedó.", registro);
    }

    [Fact]
    public async Task Borrar_los_impresos_dice_cuantos_quedaron_y_con_Control_Print_no_se_ofrece()
    {
        var (caja, sesion, _) = await EntrarAsync();
        var colas = new ColasFalsas([Wf, L5590], [new ColaVigilada("WF-6590 de mostrador", 1)]);
        await using (var servicios = Servicios(colas))
        await using (var p = await AbrirAsync(servicios, caja, sesion))
        {
            await p.TeclaAsync("cola-1", "ArrowRight");
            await p.OprimirAsync(await p.PorIdAsync("cola-1-borrar"));
            await p.TeclaAsync("cola-1-confirmar-borrar", "Enter");
            Assert.Equal(["EPSON L5590 Series"], colas.Borradas);
            Assert.StartsWith("Se borraron 36. Windows no dejó borrar 1.", PantallaSinNavegador.Limpio((await p.PorIdAsync("cola-1-mensaje")).Texto));
        }

        var otra = new ColasFalsas([Wf, L5590], [new ColaVigilada("WF-6590 de mostrador", 1)]);
        await using (var servicios = Servicios(otra))
        await using (var p = await AbrirAsync(servicios, caja, sesion, conControlPrint: true))
        {
            await p.TeclaAsync("cola-1", "ArrowRight");
            var texto = PantallaSinNavegador.Limpio(await p.TextoAsync());
            Assert.DoesNotContain("Borrar los", texto);
            Assert.DoesNotContain("nada los quita", texto);
            Assert.Contains("Esta sucursal cobra con Control Print: no vigiles con el POS una cola que mida Control Print", texto);
        }
    }

    /// <summary>
    /// Revisión del #400 (A2): en una cola que esta caja vigila, los impresos que conserva son los que el agente todavía no mide; borrados no
    /// llegarían a F2. Cuenta lo guardado, no lo que se está eligiendo.
    /// </summary>
    [Fact]
    public async Task Borrar_no_se_ofrece_en_una_cola_que_esta_caja_vigila()
    {
        var (caja, sesion, _) = await EntrarAsync();
        var colas = new ColasFalsas([Wf, L5590], [new ColaVigilada("WF-6590 de mostrador", 1), new ColaVigilada("EPSON L5590 Series", 2)]);
        await using var servicios = Servicios(colas);
        await using var p = await AbrirAsync(servicios, caja, sesion);

        await p.TeclaAsync("cola-1", "ArrowRight");
        Assert.Contains("Documentos impresos que guarda: 37", await p.TextoAsync());
        Assert.DoesNotContain("Borrar los", await p.TextoAsync());
        // Elegir «No se vigila» sin guardar todavía no lo ofrece: el agente la sigue vigilando.
        await ElegirAsync(p, "cola-1-numero", "");
        Assert.DoesNotContain("Borrar los", await p.TextoAsync());
        await p.OprimirAsync(await p.PorIdAsync("colas-guardar"));
        Assert.Equal([new ColaVigilada("WF-6590 de mostrador", 1)], colas.Guardadas.Last());
        await p.TeclaAsync("cola-1", "ArrowRight");
        Assert.Contains("Borrar los 37 documentos impresos", PantallaSinNavegador.Limpio(await p.TextoAsync()));
        Assert.Empty(p.Errores);
    }

    /// <summary>Revisión del #400 (L2): vigilada con un número que no está entre las activas; también ColaImpresion sin número sin la 1.</summary>
    [Fact]
    public async Task Un_numero_que_no_esta_activo_se_ve_con_su_linea_roja()
    {
        var (caja, sesion, _) = await EntrarAsync();
        var colas = new ColasFalsas([Wf, L5590], [new ColaVigilada("WF-6590 de mostrador", 1), new ColaVigilada("EPSON L5590 Series", 7)]);
        await using var servicios = Servicios(colas);
        await using var p = await AbrirAsync(servicios, caja, sesion);

        Assert.Equal("7", (await p.PorIdAsync("cola-1-numero")).Valor);
        var texto = PantallaSinNavegador.Limpio(await p.TextoAsync());
        Assert.Contains("7 · no está activa", texto);
        Assert.Contains("Está como la impresora 7, que no está activa en esta sucursal: elige otra o «No se vigila», y guarda.", texto);
        // Las activas (1 y 2) no la traen.
        Assert.Equal("1", (await p.PorIdAsync("cola-0-numero")).Valor);
        Assert.DoesNotContain("1 · no está activa", texto);
        Assert.Empty(p.Errores);
    }

    /// <summary>Revisión del #400 (L5): si Windows falla al borrar, se dice en la fila; la pantalla no se cae.</summary>
    [Fact]
    public async Task Si_Windows_falla_al_borrar_se_dice_en_la_fila()
    {
        var (caja, sesion, _) = await EntrarAsync();
        var colas = new ColasFalsas([Wf, L5590], [new ColaVigilada("WF-6590 de mostrador", 1)]) { AlBorrar = new System.ComponentModel.Win32Exception(1801) };
        await using var servicios = Servicios(colas);
        await using var p = await AbrirAsync(servicios, caja, sesion);

        await p.TeclaAsync("cola-1", "ArrowRight");
        await p.OprimirAsync(await p.PorIdAsync("cola-1-borrar"));
        await p.TeclaAsync("cola-1-confirmar-borrar", "Enter");
        Assert.Equal("No se borró nada: Windows no dejó leer la cola (Win32Exception). Vuelve a leer las colas.",
            PantallaSinNavegador.Limpio((await p.PorIdAsync("cola-1-mensaje")).Texto));
        Assert.Contains("no pudo borrar los impresos de «EPSON L5590 Series»: Win32Exception.", File.ReadAllText(Directory.GetFiles(_carpeta).Single()));

        // Y si otra pantalla ya la vigila (el lado de Windows lo rechaza), su propio texto.
        colas.AlBorrar = new InvalidOperationException(TextosDeColas.NoSeBorraVigilada("EPSON L5590 Series"));
        await p.OprimirAsync(await p.PorIdAsync("cola-1-borrar"));
        await p.TeclaAsync("cola-1-confirmar-borrar", "Enter");
        Assert.Equal(TextosDeColas.NoSeBorraVigilada("EPSON L5590 Series"), PantallaSinNavegador.Limpio((await p.PorIdAsync("cola-1-mensaje")).Texto));
        Assert.Empty(p.Errores);
    }

    [Fact]
    public async Task En_la_caja_de_prueba_o_sin_permiso_solo_se_lee_y_sin_QuitarImpresos_se_dice()
    {
        var (caja, dueno, _) = await EntrarAsync();
        var prueba = new ColasFalsas([Wf, L5590], [new ColaVigilada("WF-6590 de mostrador", 1)], esPrueba: true, quitarImpresos: false);
        await using (var servicios = Servicios(prueba))
        await using (var p = await AbrirAsync(servicios, caja, dueno))
        {
            var texto = PantallaSinNavegador.Limpio(await p.TextoAsync());
            Assert.Contains("En la caja de prueba no se cambia: usa la de la tienda.", texto);
            Assert.Contains("Esta caja no quita de la cola lo que mide", texto);
            Assert.True((await p.PorIdAsync("cola-1-numero")).Atributos.ContainsKey("disabled"));
            Assert.DoesNotContain("Guardar las colas de esta PC", texto);
            await p.TeclaAsync("cola-1", "ArrowRight");
            Assert.DoesNotContain("Conservar documentos impresos»", PantallaSinNavegador.Limpio((await p.PorIdAsync("cola-1-detalle")).Texto));
        }
        await Assert.ThrowsAsync<InvalidOperationException>(() => prueba.GuardarAsync([]));

        var (_, cajero, _) = await EntrarAsync("cajero", "1111");
        var colas = new ColasFalsas([Wf], [new ColaVigilada("WF-6590 de mostrador", 1)]);
        await using (var servicios = Servicios(colas))
        await using (var p = await AbrirAsync(servicios, caja, cajero))
        {
            Assert.Contains("Las cambia quien tiene «Configurar la impresora».", await p.TextoAsync());
            Assert.True((await p.PorIdAsync("cola-0-numero")).Atributos.ContainsKey("disabled"));
        }
    }

    [Fact]
    public async Task Sin_la_caja_principal_se_guarda_igual_y_dice_que_no_se_anoto_en_la_bitacora()
    {
        var (caja, sesion, _) = await EntrarAsync();
        var colas = new ColasFalsas([Wf], []);
        // Una caja principal que no contesta (o de antes, sin la llamada).
        await using var servicios = Servicios(colas, new HttpClient { BaseAddress = new Uri("http://127.0.0.1:9/"), Timeout = TimeSpan.FromSeconds(2) });
        await using var p = await AbrirAsync(servicios, caja, sesion);

        await ElegirAsync(p, "cola-0-numero", "1");
        await p.OprimirAsync(await p.PorIdAsync("colas-guardar"));

        Assert.Equal([new ColaVigilada("WF-6590 de mostrador", 1)], Assert.Single(colas.Guardadas));
        Assert.Contains("No se anotó en la bitácora", PantallaSinNavegador.Limpio((await p.PorIdAsync("colas-resultado")).Texto));
    }

    [Fact]
    public async Task La_bitacora_la_cuida_el_servicio_con_su_permiso_y_su_tope()
    {
        var (caja, dueno, http) = await EntrarAsync();
        var (_, cajero, _) = await EntrarAsync("cajero", "1111");
        var solicitud = new SolicitudColaDeCaja(cajero.UsuarioId, caja.Id, "Cola", AccionColaDeCaja.Vigilar, null, 2);

        // C6: el permiso se revisa en el servicio, no en la caja.
        var sinPermiso = await http.PostAsJsonAsync($"api/sucursales/{caja.SucursalId}/impresoras/colas-de-caja", solicitud);
        Assert.False(sinPermiso.IsSuccessStatusCode);

        // Con un nombre larguísimo y saltos de renglón: el texto se arma con los campos y con tope.
        var larga = new string('x', 500) + "\nsegundo renglón";
        var bien = await http.PostAsJsonAsync($"api/sucursales/{caja.SucursalId}/impresoras/colas-de-caja",
            solicitud with { UsuarioId = dueno.UsuarioId, Cola = larga, Accion = AccionColaDeCaja.BorrarImpresos, Borrados = 3, Quedaron = 1 });
        Assert.True(bien.IsSuccessStatusCode);
        await using var db = servicio.Base();
        var anotada = await db.Bitacora.AsNoTracking().Where(b => b.CajaId == caja.Id && b.Detalle.StartsWith("Colas de esta PC: se borraron"))
            .OrderByDescending(b => b.FechaUtc).FirstAsync();
        Assert.True(anotada.Detalle.Length <= 300);
        Assert.DoesNotContain("\n", anotada.Detalle);
        Assert.Equal($"Colas de esta PC: se borraron 3 documentos impresos de «{new string('x', 79)}…» en «{caja.Nombre}»; 1 no los dejó borrar Windows",
            anotada.Detalle);
    }
}
