using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using PapeleriaPos.Datos;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Avisos;
using PapeleriaPos.Pruebas.Datos;
using PapeleriaPos.Servicio;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// Auditoría 2, A3-03: un trabajo de fondo que truena detenía el servicio entero y el programa salía con 0. Como servicio de Windows eso es
/// «se detuvo», no «falló», y Windows no lo volvía a arrancar. Ahora sale con 1 (y, como servicio de Windows, igual que al restaurar).
/// </summary>
public sealed class TrabajosDeFondoCaidosTests : IDisposable
{
    private readonly string _carpeta = Directory.CreateTempSubdirectory("pos-trabajos-caidos-").FullName;

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        ArchivosDePrueba.BorrarCarpeta(_carpeta);
    }

    /// <summary>
    /// Un trabajo de fondo con un error que nadie atrapa, poco después de arrancar (o a los milisegundos de <c>PRUEBA_TRUENA_TRAS_MS</c>, para
    /// dejar que el arranque haga lo suyo antes).
    /// </summary>
    internal sealed class TruenaAlArrancar : BackgroundService
    {
        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            var tras = int.TryParse(Environment.GetEnvironmentVariable("PRUEBA_TRUENA_TRAS_MS"), out var ms) ? ms : 300;
            await Task.Delay(TimeSpan.FromMilliseconds(tras), stoppingToken);
            throw new InvalidOperationException("Un error que nadie atrapa (prueba).");
        }
    }

    /// <summary>Un trabajo de fondo que solo truena cuando ya le pidieron detenerse.</summary>
    private sealed class TruenaAlDetenerse : BackgroundService
    {
        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            try
            {
                await Task.Delay(Timeout.Infinite, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                throw new ObjectDisposedException("algo", "Truena al detenerse (prueba).");
            }
        }
    }

    private sealed class Tranquilo : BackgroundService
    {
        protected override Task ExecuteAsync(CancellationToken stoppingToken) => Task.Delay(Timeout.Infinite, stoppingToken);
    }

    private static IHost Host<T>() where T : class, IHostedService
    {
        var builder = Microsoft.Extensions.Hosting.Host.CreateApplicationBuilder();
        builder.Logging.ClearProviders();
        builder.Services.AddHostedService<Tranquilo>();
        builder.Services.AddHostedService<T>();
        return builder.Build();
    }

    [Fact]
    public async Task Si_un_trabajo_de_fondo_truena_el_servicio_se_detiene_y_sale_con_1_diciendo_cual()
    {
        using var host = Host<TruenaAlArrancar>();
        var caidos = TrabajosDeFondoCaidos.Vigilar(host);

        await host.RunAsync().WaitAsync(TimeSpan.FromSeconds(30));

        Assert.Equal(1, caidos.Codigo);
        Assert.Equal(nameof(TruenaAlArrancar), caidos.Cual);
    }

    [Fact]
    public async Task Si_lo_detienen_sale_con_0_aunque_un_trabajo_truene_al_detenerse()
    {
        using var host = Host<TruenaAlDetenerse>();
        var caidos = TrabajosDeFondoCaidos.Vigilar(host);
        await host.StartAsync();

        await host.StopAsync();

        Assert.Equal(0, caidos.Codigo);
        Assert.Null(caidos.Cual);
    }

    // ── Con el programa de verdad ──

    /// <summary>
    /// Lo que depende de Program.cs, con el programa del servicio de verdad en otro proceso: se le agrega un trabajo de fondo que truena
    /// (<see cref="global::StartupHook"/>, sin tocar el programa) y el proceso termina con 1. Antes terminaba con 0.
    /// </summary>
    [Fact]
    public async Task El_programa_de_verdad_sale_con_1_si_un_trabajo_de_fondo_truena()
    {
        var corrida = await ProgramaDelServicio.CorrerAsync(_carpeta, [], ("DOTNET_STARTUP_HOOKS", typeof(global::StartupHook).Assembly.Location));

        Assert.True(corrida.Codigo == 1, corrida.Todo);
        Assert.Contains(nameof(TruenaAlArrancar), corrida.Todo + LoQueDijoElRegistro());
    }

    /// <summary>
    /// Revisión del #356, N4: lo que le dice a Windows que lo vuelva a arrancar está en instalar-servicio.ps1 (sin contar comentarios): las
    /// acciones de recuperación y «las detenciones con errores» (<c>failureflag</c>), sin las que salir con 1 podría no contar como falla.
    /// </summary>
    [Fact]
    public void Instalar_servicio_le_dice_a_windows_que_lo_vuelva_a_arrancar_tambien_si_se_detiene_con_error()
    {
        var script = Instalacion.ContratoDelInstaladorTests.SinComentarios(Instalacion.ContratoDelInstaladorTests.Leer("instalacion", "instalar-servicio.ps1"));

        Assert.Matches(@"(?m)^sc\.exe failure \$nombre reset= \d+ actions= restart/\d+", script);
        Assert.Matches(@"(?m)^sc\.exe failureflag \$nombre 1\b", script);
    }

    // ── Revisión del #356, C3: no se reinicia callado ──

    private string Base => Path.Combine(_carpeta, "pos.db");

    private PosDbContext Contexto() => new(new DbContextOptionsBuilder<PosDbContext>().UseSqlite($"Data Source={Base};Pooling=False").Options);

    /// <summary>Una base migrada con su sucursal (la de una tienda), como la de la caja principal.</summary>
    private async Task CrearBaseAsync()
    {
        await using var db = Contexto();
        await BaseDeDatos.PrepararAsync(db);
        new CatalogoMinimo().Agregar(db);
        await db.SaveChangesAsync();
    }

    private AvisoDeTrabajoCaido Aviso(Func<DateTime> ahoraUtc) =>
        new(_carpeta, null!, NullLogger<AvisoDeTrabajoCaido>.Instance) { AhoraUtc = ahoraUtc };

    private async Task<IReadOnlyList<Aviso>> VigentesAsync()
    {
        await using var db = Contexto();
        return await new RegistroAvisos(db).VigentesAsync((await db.Sucursales.SingleAsync()).Id, null);
    }

    [Fact]
    public void Anota_que_trabajo_cuando_y_cuantas_veces_hoy_y_otro_dia_empieza_en_cero()
    {
        // Las 10:00 de la tienda.
        var ahora = HoraMexico.AUtc(new DateTime(2026, 12, 7, 10, 0, 0));
        var aviso = Aviso(() => ahora);

        aviso.Anotar("SubidaAlCentral", new InvalidOperationException("prueba"));
        ahora = ahora.AddMinutes(1);
        aviso.Anotar("SubidaAlCentral", new InvalidOperationException("prueba"));
        ahora = ahora.AddMinutes(1);
        aviso.Anotar("EnvioVentasEleventa", new TimeoutException("prueba"));

        var caidas = aviso.Leer()!;
        Assert.Equal((new DateOnly(2026, 12, 7), 3, ahora, "EnvioVentasEleventa", nameof(TimeoutException)),
            (caidas.Dia, caidas.Veces, caidas.UltimaUtc, caidas.Ultimo, caidas.Error));
        Assert.Equal(2, caidas.PorTrabajo["SubidaAlCentral"]);
        // El mensaje del error no va en la marca: solo al registro.
        Assert.DoesNotContain("prueba", File.ReadAllText(Path.Combine(_carpeta, AvisoDeTrabajoCaido.Archivo)));

        // Al otro día de la tienda, la cuenta empieza otra vez.
        ahora = HoraMexico.AUtc(new DateTime(2026, 12, 8, 0, 30, 0));
        aviso.Anotar("SubidaAlCentral", null);
        Assert.Equal((new DateOnly(2026, 12, 8), 1), (aviso.Leer()!.Dia, aviso.Leer()!.Veces));
    }

    [Fact]
    public async Task El_arranque_lo_dice_en_el_signo_de_las_cajas_urgente_desde_la_tercera_y_se_quita_al_dia()
    {
        await CrearBaseAsync();
        var ahora = HoraMexico.AUtc(new DateTime(2026, 12, 7, 10, 0, 0));
        var aviso = Aviso(() => ahora);
        await using (var db = Contexto())
            await aviso.RevisarAsync(db, CancellationToken.None);
        Assert.Empty(await VigentesAsync());

        aviso.Anotar("SubidaAlCentral", new InvalidOperationException());
        ahora = ahora.AddMinutes(2);
        await using (var db = Contexto())
            await aviso.RevisarAsync(db, CancellationToken.None);
        var uno = Assert.Single(await VigentesAsync());
        Assert.Equal((ModulosDeAvisos.Servicio.Clave, AvisoDeTrabajoCaido.Clave, NivelAviso.Atencion), (uno.Modulo, uno.Clave, uno.Nivel));
        Assert.Equal("El servicio se volvió a arrancar: tronó «SubidaAlCentral»", uno.Titulo);
        Assert.StartsWith("Hoy van 1 vez, la última a las 10:00.", uno.Texto);
        Assert.Contains("avisa a quien da soporte", uno.Texto);

        // Truena otra vez, dos veces: el mismo aviso, con la cuenta nueva, y ya urgente.
        aviso.Anotar("SubidaAlCentral", new InvalidOperationException());
        ahora = ahora.AddMinutes(1);
        aviso.Anotar("RespaldoDiario", new IOException());
        await using (var db = Contexto())
            await aviso.RevisarAsync(db, CancellationToken.None);
        var tres = Assert.Single(await VigentesAsync());
        Assert.Equal((uno.Id, NivelAviso.Urgente), (tres.Id, tres.Nivel));
        Assert.Equal("El servicio se volvió a arrancar: tronó «RespaldoDiario»", tres.Titulo);
        Assert.StartsWith("Hoy van 3 veces, la última a las 10:03. Cuántas veces cada uno: «SubidaAlCentral» 2, «RespaldoDiario» 1.", tres.Texto);

        // Al día siguiente, todavía dentro de las 24 horas, dice cuándo fue.
        ahora = HoraMexico.AUtc(new DateTime(2026, 12, 8, 9, 0, 0));
        await using (var db = Contexto())
            await aviso.RevisarAsync(db, CancellationToken.None);
        Assert.StartsWith("Fue el 07/12 a las 10:03 (3 veces ese día).", Assert.Single(await VigentesAsync()).Texto);

        // Pasadas las 24 horas, sin volver a tronar: se quita, y la marca también.
        ahora = HoraMexico.AUtc(new DateTime(2026, 12, 8, 10, 4, 0));
        await using (var db = Contexto())
            await aviso.RevisarAsync(db, CancellationToken.None);
        Assert.Empty(await VigentesAsync());
        Assert.False(File.Exists(Path.Combine(_carpeta, AvisoDeTrabajoCaido.Archivo)));
    }

    /// <summary>
    /// Revisión del #356, R1: en el programa de verdad (sus servicios como los arma Program.cs), el aviso de un trabajo que tronó es el
    /// segundo en arrancar, justo después de preparar la base y antes de todos los demás trabajos. El host los arranca uno por uno, así que
    /// su primera pasada termina (o se rinde a los 15 s) antes de que arranque cualquier trabajo que pudiera tronar y detener el servicio.
    /// </summary>
    [Fact]
    public async Task En_el_programa_el_aviso_arranca_justo_despues_de_preparar_la_base_y_antes_de_los_demas_trabajos()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync();

        var orden = servicio.Fabrica.Services.GetServices<IHostedService>().ToList();

        Assert.True(orden.Count > 5, $"{orden.Count} trabajos");
        Assert.IsType<PreparacionAlArrancar>(orden[0]);
        Assert.IsType<AvisoDeTrabajoCaido>(orden[1]);
        Assert.Single(orden, t => t is AvisoDeTrabajoCaido);
    }

    /// <summary>
    /// Con el programa de verdad, con un trabajo que truena en cuanto arranca (0 ms), en cada arranque: el ciclo que C3 quería quitar. La
    /// primera vez lo anota junto a la base; desde la segunda, el aviso ya está en el «!» (la pasada al arrancar va antes que los demás
    /// trabajos: revisión del #356, R1), con la cuenta de hasta el arranque anterior, y urgente desde la tercera. Antes, el arranque siguiente
    /// era como cualquier otro.
    /// </summary>
    [Fact]
    public async Task Con_un_trabajo_que_truena_en_cuanto_arranca_desde_el_segundo_arranque_lo_dicen_las_cajas()
    {
        await CrearBaseAsync();
        SqliteConnection.ClearAllPools();
        var gancho = ("DOTNET_STARTUP_HOOKS", typeof(global::StartupHook).Assembly.Location);
        var deInmediato = ("PRUEBA_TRUENA_TRAS_MS", "0");
        var marca = Path.Combine(_carpeta, AvisoDeTrabajoCaido.Archivo);
        int Veces() => System.Text.Json.JsonSerializer.Deserialize<CaidasDelDia>(File.ReadAllText(marca))!.Veces;
        async Task<Aviso?> CorrerAsync()
        {
            var corrida = await ProgramaDelServicio.CorrerAsync(_carpeta, [], gancho, deInmediato);
            Assert.True(corrida.Codigo == 1, corrida.Todo);
            SqliteConnection.ClearAllPools();
            return (await VigentesAsync()).SingleOrDefault();
        }

        // La primera: lo anota; todavía no hay aviso (nada había tronado antes de este arranque).
        Assert.Null(await CorrerAsync());
        var caidas = System.Text.Json.JsonSerializer.Deserialize<CaidasDelDia>(File.ReadAllText(marca))!;
        Assert.Equal((nameof(TruenaAlArrancar), 1, nameof(InvalidOperationException)), (caidas.Ultimo, caidas.Veces, caidas.Error));

        // La segunda: el aviso ya está, con la vez de antes.
        var aviso = await CorrerAsync();
        Assert.NotNull(aviso);
        Assert.Equal((ModulosDeAvisos.Servicio.Clave, $"El servicio se volvió a arrancar: tronó «{nameof(TruenaAlArrancar)}»", NivelAviso.Atencion),
            (aviso.Modulo, aviso.Titulo, aviso.Nivel));
        Assert.StartsWith("Hoy van 1 vez", aviso.Texto);
        Assert.Equal(2, Veces());

        // La tercera y la cuarta: el mismo aviso, con la cuenta; en la cuarta, las tres de antes y urgente.
        Assert.StartsWith("Hoy van 2 veces", (await CorrerAsync())!.Texto);
        var cuarta = await CorrerAsync();
        Assert.Equal((aviso.Id, NivelAviso.Urgente), (cuarta!.Id, cuarta.Nivel));
        Assert.StartsWith("Hoy van 3 veces", cuarta.Texto);
        Assert.Equal(4, Veces());
    }

    private string LoQueDijoElRegistro()
    {
        var registros = Path.Combine(_carpeta, "registros");
        return Directory.Exists(registros)
            ? string.Join("\n", Directory.EnumerateFiles(registros, "*.log").Select(archivo =>
            {
                using var leer = new FileStream(archivo, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                return new StreamReader(leer).ReadToEnd();
            }))
            : "";
    }
}
