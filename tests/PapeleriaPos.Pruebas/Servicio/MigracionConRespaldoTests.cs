using System.Data.Common;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using PapeleriaPos.Datos;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Servicio;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// La migración del primer arranque después de actualizar, con su respaldo (auditoría 2, A12-02 y A12-05; contrato 1C/1D de la
/// corrección). La base es la de una versión anterior: migrada hasta antes de <c>RecibirConFactura</c>, una de las que corren fuera de una
/// transacción.
/// </summary>
public sealed class MigracionConRespaldoTests : IDisposable
{
    private readonly string _carpeta = Directory.CreateTempSubdirectory("pos-migrar-con-respaldo-").FullName;

    private string Ruta => Path.Combine(_carpeta, "pos.db");
    private string Cadena => $"Data Source={Ruta};Pooling=False";
    private string CarpetaRespaldos => Path.Combine(_carpeta, "respaldos");
    private string Marca => Ruta + ".migrando";
    private string Cortada => Path.Combine(_carpeta, MigracionConRespaldo.CarpetaCortada);

    public void Dispose() => ArchivosDePrueba.BorrarCarpeta(_carpeta);

    /// <summary>
    /// Se detiene a media migración, en la parte de <c>RecibirConFactura</c> que corre fuera de una transacción (después de su
    /// <c>PRAGMA foreign_keys = 0</c>, que deja guardada su columna nueva). Con <see cref="SeFueLaLuz"/>, como el proceso que se muere ahí
    /// (un corte, que no cuenta como falla); con otro error, una falla de la migración misma.
    /// </summary>
    private sealed class Corte(Func<Exception>? error = null) : DbCommandInterceptor
    {
        private bool _agrego;

        public bool Corto { get; private set; }

        private void Revisar(DbCommand comando)
        {
            if (comando.CommandText.Contains("ADD \"Agregado\"", StringComparison.Ordinal))
                _agrego = true;
            else if (_agrego && !Corto && comando.CommandText.Contains("PRAGMA foreign_keys = 0", StringComparison.Ordinal))
            {
                Corto = true;
                throw error?.Invoke() ?? new SeFueLaLuz();
            }
        }

        public override int NonQueryExecuted(DbCommand command, CommandExecutedEventData eventData, int result)
        {
            Revisar(command);
            return result;
        }

        public override ValueTask<int> NonQueryExecutedAsync(DbCommand command, CommandExecutedEventData eventData, int result, CancellationToken cancellationToken = default)
        {
            Revisar(command);
            return ValueTask.FromResult(result);
        }
    }

    /// <summary>Un corte: el proceso se muere ahí. Como nada lo atrapa, tampoco cuenta como falla (aquí, por ser un error de E/S).</summary>
    private sealed class SeFueLaLuz : IOException;

    /// <summary>Una falla de la migración misma: la que, repetida, hace que la versión deje de intentarlo.</summary>
    private sealed class MigracionQueFalla : Exception;

    private RevisionAlArrancar Revision(RegistroDePrueba<RevisionAlArrancar>? registro = null) =>
        new(Cadena, CarpetaRespaldos, new RevisionRapidaSqlite(), registro ?? new RegistroDePrueba<RevisionAlArrancar>());

    /// <summary>La revisión de otra versión del programa (la marca de la migración dice cuál la empezó).</summary>
    private RevisionAlArrancar Revision(string version, RegistroDePrueba<RevisionAlArrancar>? registro = null)
    {
        var revision = Revision(registro);
        revision.Migracion.Version = version;
        return revision;
    }

    /// <summary>La base de una versión de antes, con algo que no viene de ninguna migración (para saber que es la misma después).</summary>
    private async Task BaseDeAntesAsync()
    {
        await using var db = new PosDbContext(BaseDeDatos.Opciones(Cadena));
        var migraciones = db.Database.GetMigrations().ToList();
        await db.GetService<IMigrator>().MigrateAsync(migraciones[migraciones.FindIndex(m => m.EndsWith("_RecibirConFactura", StringComparison.Ordinal)) - 1]);
        await db.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL; CREATE TABLE \"DeLaTienda\" (\"Nota\" TEXT); INSERT INTO \"DeLaTienda\" VALUES ('lo vendido');");
    }

    /// <summary>La base de antes, y un arranque que se cortó a media migración: queda la base a medias, con la marca y su ficha.</summary>
    private async Task CortadaAsync()
    {
        await BaseDeAntesAsync();
        await Assert.ThrowsAsync<SeFueLaLuz>(() => ArrancarAsync(Revision(), new Corte()));
        Assert.True(await TieneLaColumnaAsync());
        Assert.True(File.Exists(Marca));
    }

    /// <summary>Un arranque: la revisión, y preparar la base (con el corte, si se da).</summary>
    private async Task ArrancarAsync(RevisionAlArrancar revision, Corte? corte = null)
    {
        revision.Revisar();
        var opciones = new DbContextOptionsBuilder<PosDbContext>().UseSqlite(Cadena);
        if (corte is not null)
            opciones.AddInterceptors(corte);
        await using var db = new PosDbContext(opciones.Options);
        await revision.PrepararAsync(db);
    }

    /// <summary>Lo que sigue en la base: lo que se guardó antes de actualizar, y las migraciones que le faltan.</summary>
    private async Task<(List<string> DeLaTienda, List<string> Pendientes, long Ficha)> ComoQuedoAsync()
    {
        await using var db = new PosDbContext(BaseDeDatos.Opciones(Cadena));
        var deLaTienda = await db.Database.SqlQueryRaw<string>("SELECT \"Nota\" AS \"Value\" FROM \"DeLaTienda\"").ToListAsync();
        var pendientes = (await db.Database.GetPendingMigrationsAsync()).ToList();
        var ficha = (await db.Database.SqlQueryRaw<long>("SELECT user_version AS \"Value\" FROM pragma_user_version").ToListAsync()).Single();
        return (deLaTienda, pendientes, ficha);
    }

    private async Task<bool> TieneLaColumnaAsync()
    {
        await using var conexion = new SqliteConnection(Cadena);
        await conexion.OpenAsync();
        await using var comando = conexion.CreateCommand();
        comando.CommandText = "SELECT COUNT(*) FROM pragma_table_info('ComprasRenglones') WHERE name = 'Agregado'";
        return Convert.ToInt64(await comando.ExecuteScalarAsync()) > 0;
    }

    private async Task EjecutarAsync(string sql)
    {
        await using var conexion = new SqliteConnection(Cadena);
        await conexion.OpenAsync();
        await using var comando = conexion.CreateCommand();
        comando.CommandText = sql;
        await comando.ExecuteNonQueryAsync();
    }

    private JsonObject LeerMarca() => JsonNode.Parse(File.ReadAllText(Marca))!.AsObject();

    private void CambiarMarca(Action<JsonObject> cambiar)
    {
        var marca = LeerMarca();
        cambiar(marca);
        File.WriteAllText(Marca, marca.ToJsonString());
    }

    [Fact]
    public async Task Si_la_migracion_no_termina_el_siguiente_arranque_regresa_el_respaldo_y_la_termina()
    {
        await BaseDeAntesAsync();
        var corte = new Corte();
        await Assert.ThrowsAsync<SeFueLaLuz>(() => ArrancarAsync(Revision(), corte));
        Assert.True(corte.Corto, "La prueba no llegó a cortar a mitad de RecibirConFactura: cambió su SQL.");
        // A medias: la columna ya está y la migración no quedó anotada.
        Assert.True(await TieneLaColumnaAsync());

        var registro = new RegistroDePrueba<RevisionAlArrancar>();
        await ArrancarAsync(Revision(registro));

        var (deLaTienda, pendientes, ficha) = await ComoQuedoAsync();
        Assert.Empty(pendientes);
        Assert.Equal(["lo vendido"], deLaTienda);
        Assert.Equal(0, ficha);
        Assert.False(File.Exists(Marca));
        Assert.Contains(registro.De(LogLevel.Warning), m => m.Contains("Se regresó la base de antes de migrar"));
        // La base a medias se apartó, no se borró.
        Assert.True(File.Exists(Path.Combine(Cortada, "pos.db")));
    }

    [Fact]
    public async Task Antes_de_migrar_queda_un_respaldo_y_al_terminar_no_queda_marca()
    {
        await BaseDeAntesAsync();
        var revision = Revision();

        await ArrancarAsync(revision);

        var respaldo = Assert.Single(Respaldos.Listar(CarpetaRespaldos));
        Assert.Equal(TipoRespaldo.AntesDeMigrar, respaldo.Tipo);
        Assert.Equal("Antes de actualizar", respaldo.Cual);
        // Es la base de antes, sin la ficha: restaurarla con restaurar.ps1 no la confunde con una migración en curso.
        await using (var copia = new PosDbContext(BaseDeDatos.Opciones($"Data Source={Path.Combine(CarpetaRespaldos, respaldo.Archivo)};Pooling=False")))
        {
            Assert.Contains(await copia.Database.GetPendingMigrationsAsync(), m => m.EndsWith("_RecibirConFactura", StringComparison.Ordinal));
            await copia.Database.OpenConnectionAsync();
            Assert.Equal(0, await BaseDeDatos.FichaAsync(copia.Database.GetDbConnection()));
        }
        Assert.Empty((await ComoQuedoAsync()).Pendientes);
        Assert.False(File.Exists(Marca));
        Assert.Null(revision.Migracion.Ahora);

        // Sin nada que migrar, ni respaldo ni marca.
        await ArrancarAsync(Revision());
        Assert.Single(Respaldos.Listar(CarpetaRespaldos));
    }

    /// <summary>
    /// Contrato 1C/1D: si la migración misma falla dos veces con la misma versión, no arranca, la base se queda como antes de migrar (la
    /// que usa la versión de antes) y el registro dice cómo regresar, sin mandar a restaurar nada a mano. Otra versión sí lo vuelve a intentar.
    /// </summary>
    [Fact]
    public async Task Si_falla_dos_veces_con_la_misma_version_no_arranca_y_la_base_queda_como_antes()
    {
        await BaseDeAntesAsync();
        var original = (await ComoQuedoAsync()).Pendientes;
        await Assert.ThrowsAsync<MigracionQueFalla>(() => ArrancarAsync(Revision("1.0.900"), new Corte(() => new MigracionQueFalla())));
        Assert.Equal(1, (int)LeerMarca()["fallas"]!);
        await Assert.ThrowsAsync<MigracionQueFalla>(() => ArrancarAsync(Revision("1.0.900"), new Corte(() => new MigracionQueFalla())));

        var registro = new RegistroDePrueba<RevisionAlArrancar>();
        var error = await Assert.ThrowsAsync<MigracionDetenidaException>(() => ArrancarAsync(Revision("1.0.900", registro)));

        Assert.Contains("no pudo migrar la base: falló 2 veces", error.Message);
        Assert.Contains("si se actualizó con el instalador (o con actualizar.ps1), vuelve a correrlo", error.Message);
        Assert.DoesNotContain("restaurar.ps1", error.Message);
        Assert.Contains(registro.De(LogLevel.Critical), m => m == error.Message);
        var (deLaTienda, pendientes, _) = await ComoQuedoAsync();
        Assert.Equal(["lo vendido"], deLaTienda);
        Assert.Equal(original, pendientes);
        Assert.False(await TieneLaColumnaAsync());
        Assert.True(LeerMarca()["restaurada"]!.GetValue<bool>());

        // Windows lo vuelve a arrancar cada minuto: sigue sin intentarlo, sin cortes de por medio.
        await Assert.ThrowsAsync<MigracionDetenidaException>(() => ArrancarAsync(Revision("1.0.900")));

        // Otra versión (la que arregla la migración) sí lo intenta.
        await ArrancarAsync(Revision("1.0.901"));
        Assert.Empty((await ComoQuedoAsync()).Pendientes);
        Assert.False(File.Exists(Marca));
    }

    /// <summary>
    /// Revisión del #326 (A1): un apagón, Windows que cierra el proceso o un error pasajero (el disco lleno, la base ocupada) no cuentan como
    /// fallas; el disco lleno, ni como intento. Se vuelve a empezar del mismo respaldo, sin hacer otro cada vez.
    /// </summary>
    [Fact]
    public async Task Los_cortes_y_los_errores_pasajeros_no_cuentan_como_fallas()
    {
        await BaseDeAntesAsync();
        await Assert.ThrowsAsync<SeFueLaLuz>(() => ArrancarAsync(Revision("1.0.900"), new Corte()));
        await Assert.ThrowsAsync<SqliteException>(() => ArrancarAsync(Revision("1.0.900"), new Corte(() => new SqliteException("disco lleno", 13))));
        await Assert.ThrowsAsync<SeFueLaLuz>(() => ArrancarAsync(Revision("1.0.900"), new Corte()));
        await Assert.ThrowsAsync<SqliteException>(() => ArrancarAsync(Revision("1.0.900"), new Corte(() => new SqliteException("base ocupada", 5))));
        Assert.Equal(0, (int)LeerMarca()["fallas"]!);
        Assert.Equal(3, (int)LeerMarca()["intentos"]!);
        Assert.Equal(1, (int)LeerMarca()["discoLleno"]!);

        await ArrancarAsync(Revision("1.0.900"));

        var (deLaTienda, pendientes, _) = await ComoQuedoAsync();
        Assert.Empty(pendientes);
        Assert.Equal(["lo vendido"], deLaTienda);
        Assert.False(File.Exists(Marca));
        // Un solo respaldo de antes de migrar: los intentos siguientes arrancaron del mismo.
        Assert.Single(Directory.GetFiles(CarpetaRespaldos));
    }

    /// <summary>Con un techo alto de intentos de cualquier tipo, algo que tumba al proceso cada vez tampoco se queda regresando para siempre.</summary>
    [Fact]
    public async Task Con_el_techo_de_intentos_tampoco_arranca()
    {
        await CortadaAsync();
        CambiarMarca(marca => marca["intentos"] = MigracionConRespaldo.IntentosPorVersion - 1);
        await Assert.ThrowsAsync<SeFueLaLuz>(() => ArrancarAsync(Revision(), new Corte()));

        var error = await Assert.ThrowsAsync<MigracionDetenidaException>(() => ArrancarAsync(Revision()));

        Assert.Contains($"no alcanzó a migrar la base en {MigracionConRespaldo.IntentosPorVersion} intentos", error.Message);
        // Sin la nota de la actualización, el instalador dice «ya está instalada» (lo avisó 1D): el mensaje dice qué hacer entonces.
        // Tercera vuelta: «si se actualizó con el instalador», y qué hacer si dice que ya está instalada.
        Assert.Contains("si se actualizó con el instalador (o con actualizar.ps1), vuelve a correrlo", error.Message);
        Assert.Contains("Si dice que ya está instalada (la versión se puso sin el instalador", error.Message);
        Assert.DoesNotContain("restaurar.ps1", error.Message);
        Assert.Equal(["lo vendido"], (await ComoQuedoAsync()).DeLaTienda);
        Assert.False(await TieneLaColumnaAsync());
    }

    /// <summary>
    /// Revisión del #326 (A1, segunda vuelta): con el disco lleno no se gasta el intento. Antes de esta corrección, un disco lleno se
    /// reintentaba hasta que hubiera espacio; con el techo de intentos, uno que durara más de unos 18 minutos lo habría hecho rendirse, y
    /// regresar a la versión de antes tampoco sirve sin espacio. Aquí, a un intento del techo, se llena varias veces y no se rinde; cuando
    /// hay espacio, termina.
    /// </summary>
    [Fact]
    public async Task Con_el_disco_lleno_no_se_gastan_los_intentos_y_se_reintenta_hasta_que_haya_espacio()
    {
        await CortadaAsync();
        CambiarMarca(marca => marca["intentos"] = MigracionConRespaldo.IntentosPorVersion - 1);
        var registro = new RegistroDePrueba<RevisionAlArrancar>();
        for (var vez = 0; vez < 3; vez++)
            await Assert.ThrowsAsync<SqliteException>(() => ArrancarAsync(Revision(registro), new Corte(() => new SqliteException("disco lleno", 13))));
        // ERROR_DISK_FULL de Windows, como lo da un archivo.
        await Assert.ThrowsAsync<IOException>(() => ArrancarAsync(Revision(), new Corte(() => new IOException("disco lleno", unchecked((int)0x80070070)))));

        Assert.Equal(MigracionConRespaldo.IntentosPorVersion - 1, (int)LeerMarca()["intentos"]!);
        Assert.Equal(4, (int)LeerMarca()["discoLleno"]!);
        Assert.Equal(0, (int)LeerMarca()["fallas"]!);
        Assert.Contains(registro.De(LogLevel.Critical), m => m.Contains("el disco está lleno") && m.Contains("sin límite"));

        await ArrancarAsync(Revision());

        var (deLaTienda, pendientes, ficha) = await ComoQuedoAsync();
        Assert.Empty(pendientes);
        Assert.Equal(["lo vendido"], deLaTienda);
        Assert.Equal(0, ficha);
        Assert.False(File.Exists(Marca));
        Assert.Single(Directory.GetFiles(CarpetaRespaldos));
    }

    /// <summary>
    /// La marca solo vale para la base que lleva su ficha: si alguien puso otra base después (restaurar.ps1, o actualizar.ps1 al regresar
    /// con la suya), se quita sin regresar nada encima de lo de esa base.
    /// </summary>
    [Fact]
    public async Task Una_marca_que_no_es_de_esta_base_se_quita_sin_tocar_nada()
    {
        await CortadaAsync();
        // Pusieron otra base (la de antes de actualizar, de otra copia) y se vendió con ella.
        ArchivosDePrueba.BorrarBase(Ruta);
        await BaseDeAntesAsync();
        await EjecutarAsync("INSERT INTO \"DeLaTienda\" VALUES ('lo de después')");
        var registro = new RegistroDePrueba<RevisionAlArrancar>();

        await ArrancarAsync(Revision(registro));

        Assert.Equal(["lo vendido", "lo de después"], (await ComoQuedoAsync()).DeLaTienda);
        Assert.Contains(registro.De(LogLevel.Information), m => m.Contains("ya no es de esta base"));
        Assert.DoesNotContain(registro.De(LogLevel.Warning), m => m.Contains("Se regresó"));
        Assert.False(File.Exists(Marca));
    }

    /// <summary>La primera vez, con una base nueva: no hay nada que respaldar, y si se corta, vuelve a empezar desde una vacía.</summary>
    [Fact]
    public async Task Una_base_nueva_que_no_termino_de_migrar_vuelve_a_empezar()
    {
        await Assert.ThrowsAsync<SeFueLaLuz>(() => ArrancarAsync(Revision(), new Corte()));
        Assert.False(Directory.Exists(CarpetaRespaldos) && Directory.EnumerateFiles(CarpetaRespaldos).Any());

        await ArrancarAsync(Revision());

        await using var db = new PosDbContext(BaseDeDatos.Opciones(Cadena));
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        Assert.False(File.Exists(Marca));
    }

    /// <summary>Revisión del #326 (A5): si la marca dice que la base era nueva pero la base tiene datos, no se cambia por una vacía.</summary>
    [Fact]
    public async Task Una_marca_de_base_nueva_no_cambia_una_base_con_datos()
    {
        await BaseDeAntesAsync();
        await ArrancarAsync(Revision());
        await EjecutarAsync("PRAGMA user_version = 12345");
        File.WriteAllText(Marca, JsonSerializer.Serialize(new MigracionConRespaldo.EnCurso(12345, null, "1.0.900", 1, false, DateTime.UtcNow, 3),
            new JsonSerializerOptions(JsonSerializerDefaults.Web)));

        var error = await Assert.ThrowsAsync<MigracionDetenidaException>(() => ArrancarAsync(Revision()));

        Assert.Contains("dice que la base era nueva, pero la base tiene datos", error.Message);
        Assert.Equal(["lo vendido"], (await ComoQuedoAsync()).DeLaTienda);
        Assert.False(Directory.Exists(Cortada));
    }

    /// <summary>Sin el respaldo de antes no se migra: la base se queda como estaba y el registro dice por qué.</summary>
    [Fact]
    public async Task Si_no_sale_el_respaldo_no_se_migra()
    {
        await BaseDeAntesAsync();
        // Las dos carpetas posibles son archivos: no se puede escribir ahí.
        File.WriteAllText(CarpetaRespaldos, "no es carpeta");
        var registro = new RegistroDePrueba<RevisionAlArrancar>();

        var error = await Assert.ThrowsAsync<MigracionDetenidaException>(() => ArrancarAsync(Revision(registro)));

        Assert.StartsWith("No se pudo hacer el respaldo de antes de migrar", error.Message);
        Assert.False(await TieneLaColumnaAsync());
        Assert.False(File.Exists(Marca));
        Assert.Contains(registro.De(LogLevel.Critical), m => m.StartsWith("No se pudo hacer el respaldo de antes de migrar"));
    }

    /// <summary>Revisión del #326 (A7): si ya no está el respaldo de antes de migrar, no arranca y no toca la base a medias.</summary>
    [Fact]
    public async Task Si_ya_no_esta_el_respaldo_no_arranca_y_no_toca_la_base()
    {
        await CortadaAsync();
        File.Delete(Assert.Single(Directory.GetFiles(CarpetaRespaldos)));

        var error = await Assert.ThrowsAsync<MigracionDetenidaException>(() => ArrancarAsync(Revision()));

        Assert.Contains("ya no está su respaldo de antes de migrar", error.Message);
        // Revisión del #326, segunda vuelta (3): qué sí sirve. Con la nota de actualizar.ps1, volver a correrlo; sin ella, un respaldo.
        Assert.Contains("si se actualizó con el instalador (o con actualizar.ps1), vuelve a correrlo", error.Message);
        Assert.Contains(@"actualizaciones\<fecha>-<versión de antes>\base", error.Message);
        Assert.Contains("volver a poner la versión de antes no basta", error.Message);
        Assert.Contains("pon un respaldo con restaurar.ps1", error.Message);
        Assert.True(await TieneLaColumnaAsync());
        Assert.True(File.Exists(Marca));
    }

    /// <summary>Revisión del #326 (A3): con la marca viva y una base que no se puede leer, no se sabe si es la suya: no arranca y no toca nada.</summary>
    [Fact]
    public async Task Con_la_marca_viva_y_la_base_que_no_se_lee_no_arranca()
    {
        await CortadaAsync();
        ArchivosDePrueba.BorrarBase(Ruta);
        File.WriteAllText(Ruta, "esto no es una base de datos, pero ocupa más de cien bytes para que SQLite lea su cabecera completa y diga que no lo es.");

        var error = await Assert.ThrowsAsync<MigracionDetenidaException>(() => ArrancarAsync(Revision()));

        Assert.Contains("la base no se pudo leer para saber si es la suya", error.Message);
        // Cuándo dice el #323 «ya está instalada»: sin la nota de una actualización a medias.
        Assert.Contains("Si dice que ya está instalada (no encontró la nota de una actualización a medias", error.Message);
        Assert.Contains("pon un respaldo con restaurar.ps1", error.Message);
        Assert.Contains($"el de antes de migrar ({Path.GetFileName(Assert.Single(Directory.GetFiles(CarpetaRespaldos)))})", error.Message);
        Assert.StartsWith("esto no es una base de datos", File.ReadAllText(Ruta));
        Assert.True(File.Exists(Marca));
        Assert.Single(Directory.GetFiles(CarpetaRespaldos));
        Assert.False(Directory.Exists(Cortada));
    }

    /// <summary>Revisión del #326 (A3): el respaldo de antes de migrar va al segundo, y nunca pisa uno que ya está.</summary>
    [Fact]
    public async Task El_respaldo_de_antes_de_migrar_nunca_pisa_uno_que_ya_esta()
    {
        await BaseDeAntesAsync();
        var hora = new DateTime(2026, 12, 3, 21, 30, 15, DateTimeKind.Utc);
        var local = HoraMexico.ALocal(hora);
        var yaEstaba = Respaldos.Ruta(CarpetaRespaldos, local, $"{Respaldos.AntesDeMigrar}-{local:HHmmss}");
        Directory.CreateDirectory(CarpetaRespaldos);
        File.WriteAllText(yaEstaba, "el bueno de antes");
        var revision = Revision();
        revision.Migracion.RelojUtc = () => hora;

        await ArrancarAsync(revision);

        Assert.Equal("el bueno de antes", File.ReadAllText(yaEstaba));
        var nuevo = Respaldos.Ruta(CarpetaRespaldos, local, $"{Respaldos.AntesDeMigrar}-{local:HHmmss}-2");
        Assert.True(File.Exists(nuevo));
        Assert.Equal(TipoRespaldo.AntesDeMigrar, Respaldos.TipoDe(Path.GetFileName(nuevo)));
        Assert.Empty((await ComoQuedoAsync()).Pendientes);
    }

    /// <summary>
    /// Revisión del #326 (A4 y A7): un corte en cada paso de regresar el respaldo. El siguiente arranque sigue donde se quedó, sin abrir
    /// nunca la base a medias.
    /// </summary>
    [Theory]
    [InlineData("copiada")]
    [InlineData("con-ficha")]
    [InlineData("apartada")]
    [InlineData("puesta")]
    public async Task Cortado_en_cada_paso_de_regresar_el_siguiente_arranque_lo_termina(string paso)
    {
        await CortadaAsync();
        var cortado = Revision();
        var llego = false;
        cortado.Migracion.AlPaso = enEste =>
        {
            if (enEste != paso)
                return;
            llego = true;
            throw new SeFueLaLuz();
        };
        await Assert.ThrowsAsync<SeFueLaLuz>(() => ArrancarAsync(cortado));
        Assert.True(llego, $"No pasó por «{paso}».");

        await ArrancarAsync(Revision());

        var (deLaTienda, pendientes, ficha) = await ComoQuedoAsync();
        Assert.Empty(pendientes);
        Assert.Equal(["lo vendido"], deLaTienda);
        Assert.Equal(0, ficha);
        Assert.False(File.Exists(Marca));
        Assert.Single(Directory.GetFiles(CarpetaRespaldos));
    }

    /// <summary>
    /// Revisión del #326 (A4 y A7), con un -wal de verdad: cortado después de apartar la base, su -wal sigue en su lugar. Se aparta antes de
    /// poner el respaldo: si SQLite lo leyera junto con el respaldo, le metería lo de la base a medias.
    /// </summary>
    [Fact]
    public async Task Con_la_base_apartada_y_su_wal_en_su_lugar_no_se_mezclan()
    {
        await CortadaAsync();
        // Lo último de la base a medias, solo en su -wal (como un proceso que se murió sin pasarlo a la base).
        var principal = Ruta + ".copia-principal";
        var wal = Ruta + ".copia-wal";
        await using (var abierta = new SqliteConnection(Cadena))
        {
            await abierta.OpenAsync();
            await using var comando = abierta.CreateCommand();
            comando.CommandText = "PRAGMA wal_autocheckpoint = 0; INSERT INTO \"DeLaTienda\" VALUES ('solo en el wal de la base a medias');";
            await comando.ExecuteNonQueryAsync();
            File.Copy(Ruta, principal);
            File.Copy(Ruta + "-wal", wal);
        }
        File.Copy(principal, Ruta, overwrite: true);
        File.Copy(wal, Ruta + "-wal", overwrite: true);
        File.Delete(Ruta + "-shm");
        // El corte: la base ya se apartó y su -wal todavía no.
        Directory.CreateDirectory(Cortada);
        File.Move(Ruta, Path.Combine(Cortada, "pos.db"));

        await ArrancarAsync(Revision());

        var (deLaTienda, pendientes, _) = await ComoQuedoAsync();
        Assert.Equal(["lo vendido"], deLaTienda);
        Assert.Empty(pendientes);
        Assert.True(File.Exists(Path.Combine(Cortada, "pos.db-wal")));
        Assert.False(File.Exists(Marca));
    }

    /// <summary>Revisión del #326 (A5 y A7): una marca vacía, ajena o que no se entiende se aparta; nunca se regresa nada encima de la base.</summary>
    [Theory]
    [InlineData("{}")]
    [InlineData("no es una marca")]
    [InlineData("{\"ficha\":0,\"version\":\"1.0.900\",\"intentos\":1}")]
    [InlineData("{\"ficha\":7,\"version\":\"1.0.900\",\"intentos\":1,\"respaldo\":\"respaldos/pos.db\"}")]
    [InlineData("{\"ficha\":7,\"intentos\":1}")]
    [InlineData("{\"ficha\":7,\"version\":\"1.0.900\",\"intentos\":-1}")]
    public async Task Una_marca_vacia_o_ajena_se_aparta_sin_tocar_la_base(string marca)
    {
        await BaseDeAntesAsync();
        await ArrancarAsync(Revision());
        await EjecutarAsync("INSERT INTO \"DeLaTienda\" VALUES ('lo de después')");
        File.WriteAllText(Marca, marca);
        var registro = new RegistroDePrueba<RevisionAlArrancar>();

        await ArrancarAsync(Revision(registro));

        Assert.Equal(["lo vendido", "lo de después"], (await ComoQuedoAsync()).DeLaTienda);
        Assert.False(File.Exists(Marca));
        Assert.Single(Directory.GetFiles(_carpeta, "pos.db.migrando.no-se-entendio-*"));
        Assert.False(Directory.Exists(Cortada));
        Assert.Contains(registro.De(LogLevel.Error), m => m.Contains("no se entiende"));
    }

    /// <summary>
    /// Revisión del #326 (A6): con una restauración pedida (ya puesta) y un corte justo entre apartar la base a medias y poner la copia del
    /// respaldo, la restauración no se queda sin arrancar para siempre: ve la marca viva y deja que la migración ponga su respaldo.
    /// </summary>
    [Fact]
    public async Task Una_restauracion_pedida_deja_terminar_de_regresar_la_base()
    {
        await CortadaAsync();
        var cortado = Revision();
        cortado.Migracion.AlPaso = paso =>
        {
            if (paso == "apartada")
                throw new SeFueLaLuz();
        };
        await Assert.ThrowsAsync<SeFueLaLuz>(() => ArrancarAsync(cortado));
        // El corte: la base ya se apartó y la copia del respaldo todavía no está en su lugar.
        Assert.False(File.Exists(Ruta));
        Assert.True(File.Exists(Path.Combine(Cortada, "pos.db")));
        Assert.True(MigracionConRespaldo.TerminaDeRegresar(Ruta));
        PedidoPuesto();

        Restauracion().SiSePidio();
        await ArrancarAsync(Revision());

        var (deLaTienda, pendientes, _) = await ComoQuedoAsync();
        Assert.Equal(["lo vendido"], deLaTienda);
        Assert.Empty(pendientes);
    }

    /// <summary>Lo de arriba, solo con una marca buena: con una que no sirve, sin la base y con el pedido, sigue sin arrancar.</summary>
    [Fact]
    public void Una_marca_que_no_sirve_no_deja_arrancar_sin_la_base()
    {
        File.WriteAllText(Marca, "{}");
        PedidoPuesto();

        Assert.Throws<InvalidOperationException>(() => Restauracion().SiSePidio());
    }

    private RestauracionDeRespaldos Restauracion() =>
        new(Cadena, CarpetaRespaldos, new RevisionCompletaSqlite(), new EspacioEnDisco(), NullLogger<RestauracionDeRespaldos>.Instance, TimeProvider.System);

    private void PedidoPuesto()
    {
        var ahora = DateTime.UtcNow;
        var pedido = new PedidoDeRestauracion(Guid.NewGuid(), "pos-2026-12-01-ahora-1200.db", TipoRespaldo.Ahora, ahora, Guid.Empty, Guid.Empty, Guid.Empty,
            ahora, true, PasoDeRestauracion.Puesta, "antes-de-restaurar-prueba", ahora);
        File.WriteAllText(Ruta + ".restaurar", JsonSerializer.Serialize(pedido,
            new JsonSerializerOptions(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } }));
    }

    /// <summary>
    /// A12-05: una base que migró una versión más nueva no arranca con esta, y el registro dice qué respaldo poner (el más reciente que esta
    /// conoce). Antes arrancaba sin decir nada.
    /// </summary>
    [Fact]
    public async Task Una_base_de_una_version_mas_nueva_no_arranca_y_dice_que_respaldo_poner()
    {
        await using (var db = new PosDbContext(BaseDeDatos.Opciones(Cadena)))
            await BaseDeDatos.PrepararAsync(db);
        var conocido = Respaldos.Hacer(Cadena, CarpetaRespaldos, new DateTime(2026, 12, 1, 21, 0, 0), "z-2100");
        File.SetLastWriteTimeUtc(conocido, DateTime.UtcNow.AddHours(-2));
        await EjecutarAsync("INSERT INTO __EFMigrationsHistory (MigrationId, ProductVersion) VALUES ('29991231235959_DeUnaVersionMasNueva', '99.0.0');"
            + " CREATE TABLE TablaDeLaVersionNueva (Id INTEGER NOT NULL)");
        // Un respaldo más reciente, ya de la versión nueva: ese no sirve.
        var deLaNueva = Respaldos.Hacer(Cadena, CarpetaRespaldos, new DateTime(2026, 12, 2, 21, 0, 0), "z-2100");
        File.SetLastWriteTimeUtc(deLaNueva, DateTime.UtcNow.AddHours(-1));
        var registro = new RegistroDePrueba<RevisionAlArrancar>();

        await Assert.ThrowsAnyAsync<InvalidOperationException>(() => ArrancarAsync(Revision(registro)));

        var dice = Assert.Single(registro.De(LogLevel.Critical));
        Assert.Contains("La base la migró una versión más nueva del programa", dice);
        Assert.Contains("29991231235959_DeUnaVersionMasNueva", dice);
        Assert.Contains($"el respaldo {Path.GetFileName(conocido)}", dice);
        Assert.Contains("restaurar.ps1", dice);
        Assert.False(File.Exists(Marca));
    }

    // ── Segunda revisión del #326 ──

    /// <summary>
    /// Revisión del #326, segunda vuelta (1): con Respaldos:Carpeta relativa, la marca llevaba esa ruta tal cual, el siguiente arranque la
    /// apartaba por no entenderla y abría la base a medio migrar. Ahora va completa, y el programa nunca escribe una marca que él mismo
    /// rechazaría.
    /// </summary>
    [Fact]
    public async Task Con_la_carpeta_de_respaldos_relativa_la_marca_se_entiende_y_el_siguiente_arranque_regresa()
    {
        var propia = Path.Combine("pruebas-respaldos-relativos", Guid.NewGuid().ToString("N"));
        var relativa = Path.Combine(propia, "respaldos");
        Assert.False(Path.IsPathFullyQualified(relativa));
        try
        {
            await BaseDeAntesAsync();
            RevisionAlArrancar Con() => new(Cadena, relativa, new RevisionRapidaSqlite(), new RegistroDePrueba<RevisionAlArrancar>());
            await Assert.ThrowsAsync<SeFueLaLuz>(() => ArrancarAsync(Con(), new Corte()));
            var enLaMarca = (string)LeerMarca()["respaldo"]!;
            Assert.True(Path.IsPathFullyQualified(enLaMarca));
            Assert.Equal(Path.GetFullPath(relativa), Path.GetDirectoryName(enLaMarca));

            await ArrancarAsync(Con());

            var (deLaTienda, pendientes, ficha) = await ComoQuedoAsync();
            Assert.Equal(["lo vendido"], deLaTienda);
            Assert.Empty(pendientes);
            Assert.Equal(0, ficha);
            Assert.Empty(Directory.GetFiles(_carpeta, "pos.db.migrando.no-se-entendio-*"));
        }
        finally
        {
            ArchivosDePrueba.BorrarCarpeta(Path.GetFullPath(propia));
        }
    }

    /// <summary>Revisión del #326, segunda vuelta (1): la misma regla al escribir que al leer.</summary>
    [Fact]
    public void Una_marca_que_el_programa_rechazaria_al_leerla_no_se_escribe()
    {
        var buena = new MigracionConRespaldo.EnCurso(7, Path.Combine(_carpeta, "pos-2026-12-03-antes-de-migrar-120000.db"), "1.0.900", 1, false, DateTime.UtcNow, 3);
        Assert.Null(MigracionConRespaldo.NoSirve(buena));
        Assert.NotNull(MigracionConRespaldo.NoSirve(buena with { Respaldo = Path.Combine("respaldos", "pos.db") }));
        Assert.NotNull(MigracionConRespaldo.NoSirve(buena with { Intentos = -1 }));
        Assert.NotNull(MigracionConRespaldo.NoSirve(buena with { Ficha = 0 }));
    }

    /// <summary>
    /// Revisión del #326, segunda vuelta (2): si no se puede escribir junto a la base, no se hace el respaldo de antes de migrar. Antes la
    /// migración no llegaba a empezar y cada reinicio (cada minuto) hacía otra copia completa.
    /// </summary>
    [Fact]
    public async Task Si_no_se_puede_escribir_la_marca_no_se_hace_el_respaldo_en_cada_reinicio()
    {
        await BaseDeAntesAsync();
        Directory.CreateDirectory(Marca + ".tmp");
        foreach (var _ in Enumerable.Range(0, 3))
        {
            var error = await Assert.ThrowsAsync<MigracionDetenidaException>(() => ArrancarAsync(Revision()));
            Assert.Contains("No se puede escribir la marca de la migración junto a la base", error.Message);
        }
        Assert.False(Directory.Exists(CarpetaRespaldos) && Directory.EnumerateFiles(CarpetaRespaldos).Any());
        Assert.False(await TieneLaColumnaAsync());

        Directory.Delete(Marca + ".tmp");
        await ArrancarAsync(Revision());

        Assert.Empty((await ComoQuedoAsync()).Pendientes);
        Assert.Single(Directory.GetFiles(CarpetaRespaldos));
    }

    /// <summary>
    /// Revisión del #326, segunda vuelta (2 y 8): con el respaldo hecho y la marca sin escribir (el proceso se muere ahí), cada reinicio haría
    /// otro. Con el tope, a lo más <see cref="MigracionConRespaldo.RespaldosPorDia"/> al día; después no arranca y dice por qué.
    /// </summary>
    [Fact]
    public async Task Con_el_respaldo_hecho_y_la_marca_sin_escribir_hay_un_tope_de_respaldos_al_dia()
    {
        await BaseDeAntesAsync();
        RevisionAlArrancar SeMuereAlRespaldar()
        {
            var revision = Revision();
            revision.Migracion.AlPaso = paso =>
            {
                if (paso == "respaldada")
                    throw new SeFueLaLuz();
            };
            return revision;
        }
        foreach (var _ in Enumerable.Range(0, MigracionConRespaldo.RespaldosPorDia))
            await Assert.ThrowsAsync<SeFueLaLuz>(() => ArrancarAsync(SeMuereAlRespaldar()));

        var error = await Assert.ThrowsAsync<MigracionDetenidaException>(() => ArrancarAsync(SeMuereAlRespaldar()));

        Assert.Contains($"Hoy ya se hicieron {MigracionConRespaldo.RespaldosPorDia} respaldos de antes de migrar", error.Message);
        // Tercera vuelta: lo que sí pasó (antes decía que la migración no llegó a empezar y culpaba a otro programa).
        Assert.Contains("ninguna migración terminó después", error.Message);
        Assert.Contains("Si dice que ya está instalada", error.Message);
        Assert.Equal(MigracionConRespaldo.RespaldosPorDia, Directory.GetFiles(CarpetaRespaldos).Length);
        Assert.False(File.Exists(Marca));
        Assert.False(await TieneLaColumnaAsync());
    }

    /// <summary>
    /// Revisión del #326, segunda vuelta (4): <see cref="MigracionConRespaldo.Fallo"/> anota una sola vez por arranque. Una segunda llamada con
    /// el disco lleno ya no devuelve otro intento (llegaba a -1, que el siguiente arranque no entiende, y abría la base a medio migrar).
    /// </summary>
    [Fact]
    public async Task Fallo_anota_una_sola_vez_y_nunca_bajo_cero()
    {
        await BaseDeAntesAsync();
        var revision = Revision();
        await Assert.ThrowsAsync<SqliteException>(() => ArrancarAsync(revision, new Corte(() => new SqliteException("disco lleno", 13))));
        Assert.Equal(0, (int)LeerMarca()["intentos"]!);

        revision.Migracion.Fallo(new SqliteException("disco lleno", 13));
        revision.Migracion.Fallo(new MigracionQueFalla());

        Assert.Equal(0, (int)LeerMarca()["intentos"]!);
        Assert.Equal(1, (int)LeerMarca()["discoLleno"]!);
        Assert.Equal(0, (int)LeerMarca()["fallas"]!);
        await ArrancarAsync(Revision());
        Assert.Equal(["lo vendido"], (await ComoQuedoAsync()).DeLaTienda);
    }

    /// <summary>
    /// Revisión del #326, segunda vuelta (5 y 8): sin espacio ni para la ficha, no se empieza a migrar, el intento se devuelve y el registro
    /// nombra el disco. Antes gastaba el intento y lo decía el mensaje de un error cualquiera.
    /// </summary>
    [Fact]
    public async Task Con_el_disco_lleno_al_poner_la_ficha_no_se_gasta_el_intento_y_se_nombra_el_disco()
    {
        await CortadaAsync();
        CambiarMarca(marca => marca["intentos"] = 5);
        var revision = Revision();
        revision.Migracion.AlPaso = paso =>
        {
            if (paso == "marcada")
                throw new SqliteException("disco lleno", 13);
        };

        var error = await Assert.ThrowsAsync<MigracionDetenidaException>(() => ArrancarAsync(revision));

        Assert.Contains($"el disco {Path.GetPathRoot(Ruta)} está lleno", error.Message);
        Assert.Equal(5, (int)LeerMarca()["intentos"]!);
        Assert.Equal(1, (int)LeerMarca()["discoLleno"]!);
        await ArrancarAsync(Revision());
        Assert.Empty((await ComoQuedoAsync()).Pendientes);
    }

    /// <summary>
    /// Revisión del #326, segunda vuelta (5): un error de E/S de SQLite con el disco casi lleno cuenta como el disco lleno (no gasta el intento);
    /// con espacio, como un error pasajero (sí lo gasta).
    /// </summary>
    [Theory]
    [InlineData(1024L, 0)]
    [InlineData(10L * 1024 * 1024 * 1024, 1)]
    public async Task Un_error_de_es_con_el_disco_casi_lleno_cuenta_como_disco_lleno(long libres, int intentos)
    {
        await BaseDeAntesAsync();
        var revision = Revision();
        revision.Migracion.EspacioLibre = _ => libres;

        await Assert.ThrowsAsync<SqliteException>(() => ArrancarAsync(revision, new Corte(() => new SqliteException("error de E/S", 10))));

        Assert.Equal(intentos, (int)LeerMarca()["intentos"]!);
        Assert.Equal(1 - intentos, (int)LeerMarca()["discoLleno"]!);
    }

    /// <summary>
    /// Revisión del #326, segunda vuelta (5 y 8): sin espacio para la copia que regresa la base (el atasco más común), el registro nombra el
    /// disco y cuánto hace falta, y no toca la base. Antes decía «No se pudo revisar o regresar…» y nada del disco.
    /// </summary>
    [Fact]
    public async Task Sin_espacio_para_regresar_la_base_se_nombra_el_disco_y_no_se_toca_nada()
    {
        await CortadaAsync();
        var revision = Revision();
        revision.Migracion.AlPaso = paso =>
        {
            if (paso == "copiada")
                throw new IOException("No hay espacio en el disco.", unchecked((int)0x80070070));
        };

        var error = await Assert.ThrowsAsync<MigracionDetenidaException>(() => ArrancarAsync(revision));

        Assert.Contains($"No hay espacio en el disco {Path.GetPathRoot(Ruta)} para regresar la base de antes de migrar", error.Message);
        Assert.Contains("hacen falta unos", error.Message);
        Assert.Contains("Libera espacio en ese disco", error.Message);
        Assert.True(await TieneLaColumnaAsync());
        Assert.False(File.Exists(Ruta + ".regresando"));
        Assert.True(File.Exists(Marca));
        await ArrancarAsync(Revision());
        Assert.Equal(["lo vendido"], (await ComoQuedoAsync()).DeLaTienda);
    }

    /// <summary>
    /// Revisión del #326, segunda vuelta (6): un corte a media reconstrucción de una tabla con datos de fábrica deja su tabla de paso de EF Core
    /// (ef_temp_…) con renglones. No son datos de la tienda: una base nueva a medio migrar sigue siendo nueva.
    /// </summary>
    [Fact]
    public async Task Las_tablas_de_paso_de_ef_no_cuentan_como_datos_de_la_tienda()
    {
        await Assert.ThrowsAsync<SeFueLaLuz>(() => ArrancarAsync(Revision(), new Corte()));
        await EjecutarAsync("CREATE TABLE \"ef_temp_Exhibidores\" (\"Id\" INTEGER); INSERT INTO \"ef_temp_Exhibidores\" VALUES (1), (2), (3);");

        await ArrancarAsync(Revision());

        await using var db = new PosDbContext(BaseDeDatos.Opciones(Cadena));
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        Assert.False(File.Exists(Marca));
    }

    /// <summary>
    /// Revisión del #326, segunda vuelta (7): el modo de prueba tampoco pone su base inicial donde falta la base porque se cortó a media vuelta
    /// de una migración: la migración pone su respaldo (lo mismo que A6 con una restauración pedida). Program.cs no cambia.
    /// </summary>
    [Fact]
    public async Task El_modo_de_prueba_deja_terminar_de_regresar_la_base()
    {
        await CortadaAsync();
        var cortado = Revision();
        cortado.Migracion.AlPaso = paso =>
        {
            if (paso == "apartada")
                throw new SeFueLaLuz();
        };
        await Assert.ThrowsAsync<SeFueLaLuz>(() => ArrancarAsync(cortado));
        var inicial = Path.Combine(_carpeta, "inicial.db");
        File.WriteAllText(inicial, "la base inicial de la prueba");

        new ModoPrueba(true, inicial, Cadena).PrepararBase();

        Assert.False(File.Exists(Ruta));
        await ArrancarAsync(Revision());
        Assert.Equal(["lo vendido"], (await ComoQuedoAsync()).DeLaTienda);
    }

    /// <summary>
    /// Revisión del #326, segunda vuelta (8): si no se puede escribir la marca para devolver el intento del disco lleno, el intento cuenta (y el
    /// registro lo dice); la marca sigue siendo buena.
    /// </summary>
    [Fact]
    public async Task Si_no_se_puede_devolver_el_intento_cuenta_y_la_marca_sigue_buena()
    {
        await BaseDeAntesAsync();
        var registro = new RegistroDePrueba<RevisionAlArrancar>();
        var corte = new Corte(() =>
        {
            Directory.CreateDirectory(Marca + ".tmp");
            return new SqliteException("disco lleno", 13);
        });

        await Assert.ThrowsAsync<SqliteException>(() => ArrancarAsync(Revision(registro), corte));

        Assert.Equal(1, (int)LeerMarca()["intentos"]!);
        Assert.Equal(0, (int)LeerMarca()["discoLleno"]!);
        Assert.Contains(registro.De(LogLevel.Warning), m => m.Contains("No se pudo anotar"));
        Directory.Delete(Marca + ".tmp");
        await ArrancarAsync(Revision());
        Assert.Equal(["lo vendido"], (await ComoQuedoAsync()).DeLaTienda);
    }

    /// <summary>
    /// Revisión del #326, segunda vuelta (8), las ventanas del contador. Con la base ya regresada (la ficha es la misma de la marca), una muerte
    /// entre escribir la marca y poner la ficha no lo reinicia: sigue contando.
    /// </summary>
    [Fact]
    public async Task Con_la_base_regresada_una_muerte_antes_de_la_ficha_no_reinicia_el_contador()
    {
        await CortadaAsync();
        CambiarMarca(marca => marca["intentos"] = 7);
        var cortado = Revision();
        cortado.Migracion.AlPaso = paso =>
        {
            if (paso == "marcada")
                throw new SeFueLaLuz();
        };
        await Assert.ThrowsAsync<SeFueLaLuz>(() => ArrancarAsync(cortado));
        Assert.Equal(8, (int)LeerMarca()["intentos"]!);

        await Assert.ThrowsAsync<SeFueLaLuz>(() => ArrancarAsync(Revision(), new Corte()));

        Assert.Equal(9, (int)LeerMarca()["intentos"]!);
        Assert.Single(Directory.GetFiles(CarpetaRespaldos));
    }

    /// <summary>
    /// Revisión del #326, segunda vuelta (8), la otra ventana, que sí reinicia (lo dice MigracionConRespaldo): en una migración que empieza
    /// con un respaldo nuevo, una muerte entre la marca y la ficha deja la base sin ficha; la marca se quita sola y se vuelve a empezar en el
    /// intento 1, con otro respaldo (con su tope al día). La base no se tocó.
    /// </summary>
    [Fact]
    public async Task Con_un_respaldo_nuevo_una_muerte_antes_de_la_ficha_vuelve_a_empezar_sin_tocar_la_base()
    {
        await BaseDeAntesAsync();
        var cortado = Revision();
        cortado.Migracion.AlPaso = paso =>
        {
            if (paso == "marcada")
                throw new SeFueLaLuz();
        };
        await Assert.ThrowsAsync<SeFueLaLuz>(() => ArrancarAsync(cortado));
        Assert.False(await TieneLaColumnaAsync());

        await Assert.ThrowsAsync<SeFueLaLuz>(() => ArrancarAsync(Revision(), new Corte()));

        Assert.Equal(1, (int)LeerMarca()["intentos"]!);
        Assert.Equal(2, Directory.GetFiles(CarpetaRespaldos).Length);
        await ArrancarAsync(Revision());
        Assert.Equal(["lo vendido"], (await ComoQuedoAsync()).DeLaTienda);
    }

    /// <summary>
    /// Revisión del #326, segunda vuelta (8): la ficha se lee a través del -wal. Con la ficha solo en el -wal (sin pasarla a la base), el
    /// arranque la reconoce y regresa el respaldo; si leyera solo el archivo de la base, daría la marca por vieja y abriría la base a medias.
    /// </summary>
    [Fact]
    public async Task La_ficha_se_lee_a_traves_del_wal()
    {
        await CortadaAsync();
        var ficha = (long)LeerMarca()["ficha"]!;
        await EjecutarAsync("PRAGMA user_version = 0; PRAGMA wal_checkpoint(TRUNCATE);");
        var principal = Ruta + ".copia-principal";
        var wal = Ruta + ".copia-wal";
        await using (var abierta = new SqliteConnection(Cadena))
        {
            await abierta.OpenAsync();
            await using var comando = abierta.CreateCommand();
            comando.CommandText = $"PRAGMA wal_autocheckpoint = 0; PRAGMA user_version = {ficha};";
            await comando.ExecuteNonQueryAsync();
            Copiar(Ruta, principal);
            Copiar(Ruta + "-wal", wal);
        }
        File.Copy(principal, Ruta, overwrite: true);
        File.Copy(wal, Ruta + "-wal", overwrite: true);
        File.Delete(Ruta + "-shm");
        Assert.Equal(0, LeerFichaDelArchivo(Ruta));

        await ArrancarAsync(Revision());

        var (deLaTienda, pendientes, _) = await ComoQuedoAsync();
        Assert.Equal(["lo vendido"], deLaTienda);
        Assert.Empty(pendientes);
        Assert.True(Directory.Exists(Cortada));
    }

    /// <summary>
    /// Revisión del #326, segunda vuelta (8): una muerte del proceso a media migración, de verdad: sin que corra nada del programa después (ni
    /// <see cref="MigracionConRespaldo.Fallo"/>, ni los catch, ni el cierre de la base). Lo que queda en el disco es lo que había en ese instante:
    /// se toma la foto de la carpeta en el momento del corte (la base con su -wal abierto, la marca, el respaldo) y se pone de vuelta después.
    /// La muerte del servicio de verdad, con el proceso que Windows cierra, va en la prueba juntos del CI de Windows (A2, después del #323).
    /// </summary>
    [Fact]
    public async Task Una_muerte_del_proceso_a_media_migracion_y_el_siguiente_arranque_regresa_la_base()
    {
        await BaseDeAntesAsync();
        var foto = Directory.CreateTempSubdirectory("pos-foto-de-la-muerte-").FullName;
        try
        {
            await Assert.ThrowsAsync<SeFueLaLuz>(() => ArrancarAsync(Revision(), new Corte(() =>
            {
                Fotografiar(_carpeta, foto);
                return new SeFueLaLuz();
            })));
            SqliteConnection.ClearAllPools();
            foreach (var archivo in Directory.GetFiles(_carpeta))
                File.Delete(archivo);
            Directory.Delete(CarpetaRespaldos, recursive: true);
            Fotografiar(foto, _carpeta);
            Assert.True(File.Exists(Marca));

            await ArrancarAsync(Revision());

            var (deLaTienda, pendientes, ficha) = await ComoQuedoAsync();
            Assert.Equal(["lo vendido"], deLaTienda);
            Assert.Empty(pendientes);
            Assert.Equal(0, ficha);
            Assert.False(File.Exists(Marca));
            Assert.Single(Directory.GetFiles(CarpetaRespaldos));
        }
        finally
        {
            ArchivosDePrueba.BorrarCarpeta(foto);
        }
    }

    // ── Tercera revisión del #326 ──

    private string SinMigrar => Ruta + ".respaldos-sin-migrar";

    /// <summary>
    /// Revisión del #326, tercera vuelta (1): el tope cuenta los respaldos de antes de migrar desde la última migración que terminó. Antes
    /// contaba los archivos del día, y cada actualización o restauración de un respaldo viejo que terminaba bien también contaba: el cuarto
    /// arranque así se negaba con un mensaje falso, y en una restauración nada lo atendía hasta el día siguiente.
    /// </summary>
    [Fact]
    public async Task Las_migraciones_que_terminan_no_cuentan_para_el_tope()
    {
        await BaseDeAntesAsync();
        await EjecutarAsync("PRAGMA wal_checkpoint(TRUNCATE);");
        var deAntes = Path.Combine(_carpeta, "base-de-antes.db");
        File.Copy(Ruta, deAntes);
        var veces = MigracionConRespaldo.RespaldosPorDia + 2;
        foreach (var _ in Enumerable.Range(0, veces))
        {
            // Como una restauración de un respaldo de una versión de antes.
            foreach (var final in new[] { "", "-wal", "-shm" })
                File.Delete(Ruta + final);
            File.Copy(deAntes, Ruta);

            await ArrancarAsync(Revision());

            Assert.Empty((await ComoQuedoAsync()).Pendientes);
            Assert.False(File.Exists(SinMigrar));
        }
        Assert.Equal(veces, Directory.GetFiles(CarpetaRespaldos).Length);
    }

    /// <summary>
    /// Revisión del #326, tercera vuelta (1 y 6): el tope es por día. Con la fecha de la PC cambiada (otro día, o el reloj movido para atrás),
    /// la cuenta es de otra fecha y se vuelve a empezar; al terminar una migración, la cuenta se borra.
    /// </summary>
    [Fact]
    public async Task El_tope_vuelve_a_empezar_con_otra_fecha_y_se_borra_al_terminar()
    {
        await BaseDeAntesAsync();
        var mediodia = DateTime.UtcNow.Date.AddHours(18);
        RevisionAlArrancar A(DateTime hora, bool seMuere)
        {
            var revision = Revision();
            revision.Migracion.RelojUtc = () => hora;
            if (seMuere)
                revision.Migracion.AlPaso = paso =>
                {
                    if (paso == "respaldada")
                        throw new SeFueLaLuz();
                };
            return revision;
        }
        foreach (var _ in Enumerable.Range(0, MigracionConRespaldo.RespaldosPorDia))
            await Assert.ThrowsAsync<SeFueLaLuz>(() => ArrancarAsync(A(mediodia, seMuere: true)));
        await Assert.ThrowsAsync<MigracionDetenidaException>(() => ArrancarAsync(A(mediodia, seMuere: false)));

        // El reloj de la PC, un día para atrás: es otra fecha.
        await Assert.ThrowsAsync<SeFueLaLuz>(() => ArrancarAsync(A(mediodia.AddDays(-1), seMuere: true)));
        Assert.Equal(1, (int)System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(SinMigrar))!["respaldos"]!);
        // Y el día siguiente.
        await ArrancarAsync(A(mediodia.AddDays(1), seMuere: false));

        Assert.Empty((await ComoQuedoAsync()).Pendientes);
        Assert.Equal(["lo vendido"], (await ComoQuedoAsync()).DeLaTienda);
        Assert.False(File.Exists(SinMigrar));
        Assert.Equal(MigracionConRespaldo.RespaldosPorDia + 2, Directory.GetFiles(CarpetaRespaldos).Length);
    }

    /// <summary>
    /// Revisión del #326, tercera vuelta (2): no poder borrar el temporal de la prueba de la marca (un antivirus que lo detiene un momento) no
    /// detiene el arranque: la marca se escribe igual.
    /// </summary>
    [Fact]
    public async Task Si_no_se_puede_borrar_el_temporal_de_la_prueba_igual_se_migra()
    {
        await BaseDeAntesAsync();
        var revision = Revision();
        revision.Migracion.BorrarArchivo = _ => throw new IOException("El antivirus lo tiene abierto.");

        await ArrancarAsync(revision);

        Assert.Empty((await ComoQuedoAsync()).Pendientes);
        Assert.False(File.Exists(Marca));
    }

    /// <summary>
    /// Revisión del #326, tercera vuelta (5): la prueba de la marca también ve que la marca que ya está se pueda reemplazar (aquí, una carpeta en
    /// su lugar). Antes solo probaba crear el temporal, y cada reinicio hacía otra copia completa hasta el tope.
    /// </summary>
    [Fact]
    public async Task Si_la_marca_que_ya_esta_no_se_puede_reemplazar_no_se_hace_el_respaldo()
    {
        await BaseDeAntesAsync();
        Directory.CreateDirectory(Marca);
        foreach (var _ in Enumerable.Range(0, 3))
        {
            var error = await Assert.ThrowsAsync<MigracionDetenidaException>(() => ArrancarAsync(Revision()));
            Assert.Contains("No se puede escribir la marca de la migración", error.Message);
        }
        Assert.False(Directory.Exists(CarpetaRespaldos) && Directory.EnumerateFiles(CarpetaRespaldos).Any());

        Directory.Delete(Marca);
        await ArrancarAsync(Revision());

        Assert.Empty((await ComoQuedoAsync()).Pendientes);
    }

    /// <summary>
    /// Revisión del #326, tercera vuelta (5): una marca de esta base que ya está (la de otra versión que se rindió) se reemplaza en la prueba por
    /// lo mismo que dice, y la migración de esta versión sigue con su propia cuenta.
    /// </summary>
    [Fact]
    public async Task La_prueba_de_la_marca_deja_la_que_ya_esta_como_estaba()
    {
        await BaseDeAntesAsync();
        foreach (var _ in Enumerable.Range(0, MigracionConRespaldo.FallasPorVersion))
            await Assert.ThrowsAsync<MigracionQueFalla>(() => ArrancarAsync(Revision("1.0.1"), new Corte(() => new MigracionQueFalla())));
        // Se rindió: la base ya es la de antes y la marca dice «restaurada».
        await Assert.ThrowsAsync<MigracionDetenidaException>(() => ArrancarAsync(Revision("1.0.1")));
        var antes = File.ReadAllText(Marca);
        Assert.True(LeerMarca()["restaurada"]!.GetValue<bool>());
        var revision = Revision();
        string? enLaPrueba = null;
        revision.Migracion.AlPaso = paso =>
        {
            if (paso == "respaldada")
                enLaPrueba = File.ReadAllText(Marca);
        };

        await ArrancarAsync(revision);

        Assert.Equal(antes, enLaPrueba);
        Assert.Empty((await ComoQuedoAsync()).Pendientes);
    }

    /// <summary>
    /// Revisión del #326, tercera vuelta (6): una marca que el siguiente arranque no entendería de verdad no se escribe (aquí, sin versión), y la
    /// base no se toca. Cuarta vuelta: se revisa antes de la copia completa, así que tampoco cuesta un respaldo.
    /// </summary>
    [Fact]
    public async Task Una_marca_que_no_serviria_no_se_escribe_ni_cuesta_un_respaldo_y_la_base_no_se_toca()
    {
        await BaseDeAntesAsync();

        var error = await Assert.ThrowsAsync<MigracionDetenidaException>(() => ArrancarAsync(Revision(" ")));

        Assert.Contains("No se escribe la marca de la migración", error.Message);
        Assert.Contains("sin versión", error.Message);
        Assert.False(File.Exists(Marca));
        Assert.False(Directory.Exists(CarpetaRespaldos) && Directory.EnumerateFiles(CarpetaRespaldos).Any());
        Assert.False(File.Exists(Ruta + ".respaldos-sin-migrar"));
        Assert.False(await TieneLaColumnaAsync());
        Assert.Equal(["lo vendido"], (await ComoQuedoAsync()).DeLaTienda);
    }

    /// <summary>
    /// Revisión del #326, tercera vuelta (6), la segunda revisión de la ficha: si entre el arranque (que regresó el respaldo) y la migración se
    /// pone otra base (una restauración pedida), se respalda esa y no se sigue con el respaldo de antes. Si se siguiera, un corte regresaría el
    /// respaldo viejo encima de la base nueva.
    /// </summary>
    [Fact]
    public async Task Si_se_pone_otra_base_entre_el_arranque_y_la_migracion_se_respalda_esa()
    {
        await CortadaAsync();
        var revision = Revision();
        revision.Revisar();
        // Otra base: la de antes con otra venta, y sin la ficha (como cualquier base que alguien pone).
        await EjecutarAsync("PRAGMA user_version = 0; INSERT INTO \"DeLaTienda\" VALUES ('lo de la otra base');");
        var opciones = new DbContextOptionsBuilder<PosDbContext>().UseSqlite(Cadena).AddInterceptors(new Corte());
        await using (var db = new PosDbContext(opciones.Options))
            await Assert.ThrowsAsync<SeFueLaLuz>(() => revision.PrepararAsync(db));
        Assert.Equal(2, Directory.GetFiles(CarpetaRespaldos).Length);

        await ArrancarAsync(Revision());

        Assert.Equal(["lo vendido", "lo de la otra base"], (await ComoQuedoAsync()).DeLaTienda);
        Assert.Empty((await ComoQuedoAsync()).Pendientes);
    }

    /// <summary>
    /// Revisión del #326, tercera vuelta (3): un Respaldos:Carpeta vacío (TareasDeFondo lo acepta) ya no impide arrancar: el respaldo de antes
    /// de migrar va en respaldos, junto a la base.
    /// </summary>
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Con_la_carpeta_de_respaldos_vacia_el_respaldo_va_junto_a_la_base(string carpeta)
    {
        await BaseDeAntesAsync();
        var revision = new RevisionAlArrancar(Cadena, carpeta, new RevisionRapidaSqlite(), new RegistroDePrueba<RevisionAlArrancar>());

        await ArrancarAsync(revision);

        Assert.Empty((await ComoQuedoAsync()).Pendientes);
        Assert.Single(Directory.GetFiles(Path.Combine(_carpeta, "respaldos")));
    }

    /// <summary>
    /// Revisión del #326, tercera vuelta (4): con el disco lleno al poner la ficha, si tampoco se pudo anotar en la marca que el intento no
    /// cuenta, el mensaje no dice «esto no gasta intentos».
    /// </summary>
    [Fact]
    public async Task Con_el_disco_lleno_si_no_se_puede_devolver_el_intento_el_mensaje_no_lo_promete()
    {
        await CortadaAsync();
        CambiarMarca(marca => marca["intentos"] = 5);
        var revision = Revision();
        revision.Migracion.AlPaso = paso =>
        {
            if (paso != "marcada")
                return;
            Directory.CreateDirectory(Marca + ".tmp");
            throw new SqliteException("disco lleno", 13);
        };

        var error = await Assert.ThrowsAsync<MigracionDetenidaException>(() => ArrancarAsync(revision));

        Assert.Contains("este intento sí cuenta", error.Message);
        Assert.DoesNotContain("esto no gasta intentos", error.Message);
        Assert.Equal(6, (int)LeerMarca()["intentos"]!);
        Directory.Delete(Marca + ".tmp");
    }

    /// <summary>Copia la carpeta (con sus subcarpetas) aunque la base esté abierta: lo que hay en el disco en ese instante.</summary>
    private static void Fotografiar(string desde, string hacia)
    {
        foreach (var archivo in Directory.GetFiles(desde, "*", SearchOption.AllDirectories))
        {
            var destino = Path.Combine(hacia, Path.GetRelativePath(desde, archivo));
            Directory.CreateDirectory(Path.GetDirectoryName(destino)!);
            Copiar(archivo, destino);
        }
    }

    /// <summary>Una copia que no le pide nada al que lo tiene abierto (SQLite).</summary>
    private static void Copiar(string desde, string hacia)
    {
        using var origen = new FileStream(desde, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var destino = new FileStream(hacia, FileMode.Create, FileAccess.Write);
        origen.CopyTo(destino);
    }

    /// <summary>La ficha como está en el archivo de la base (los bytes 60 a 63 de su cabecera), sin lo del -wal.</summary>
    private static int LeerFichaDelArchivo(string ruta)
    {
        var cabecera = new byte[100];
        using (var archivo = new FileStream(ruta, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            archivo.ReadExactly(cabecera);
        return System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(cabecera.AsSpan(60, 4));
    }

    // ── Tercera revisión del #323, el punto «a» (con 1D) ──

    private string SinEmpezar => Ruta + ".migracion-sin-empezar";

    /// <summary>Tres arranques que hacen su respaldo de antes de migrar y se mueren antes de la marca (a esta hora): el siguiente llega al tope.</summary>
    private async Task HastaElTopeAsync(DateTime hora)
    {
        foreach (var _ in Enumerable.Range(0, MigracionConRespaldo.RespaldosPorDia))
        {
            var revision = Revision();
            revision.Migracion.RelojUtc = () => hora;
            revision.Migracion.AlPaso = paso =>
            {
                if (paso == "respaldada")
                    throw new SeFueLaLuz();
            };
            await Assert.ThrowsAsync<SeFueLaLuz>(() => ArrancarAsync(revision));
        }
    }

    private async Task<MigracionDetenidaException> SeNiegaAsync(DateTime hora)
    {
        var revision = Revision();
        revision.Migracion.RelojUtc = () => hora;
        return await Assert.ThrowsAsync<MigracionDetenidaException>(() => ArrancarAsync(revision));
    }

    /// <summary>
    /// Revisión del #323, tercera vuelta («a»): al negarse por el tope no hay marca, y sí respaldos de antes de migrar más nuevos que la nota de
    /// <c>actualizar.ps1</c>, que sin más los tomaría por una migración que terminó y pudo vender (se detendría con «NO VENDAS»). La negativa deja
    /// <c>pos.db.migracion-sin-empezar</c>, más nuevo que el último de esos respaldos (lo que compara el script), y cada negativa lo vuelve a
    /// escribir. Con él, el mensaje promete lo que hace el script: regresar la versión de antes con su base.
    /// </summary>
    [Fact]
    public async Task Al_negarse_por_el_tope_deja_la_prueba_de_que_la_migracion_no_empezo()
    {
        await BaseDeAntesAsync();
        var hora = DateTime.UtcNow.Date.AddHours(18);
        await HastaElTopeAsync(hora);
        Assert.False(File.Exists(SinEmpezar));
        var ultimoRespaldo = Directory.GetFiles(CarpetaRespaldos).Max(File.GetLastWriteTimeUtc);

        var error = await SeNiegaAsync(hora.AddMinutes(1));

        Assert.True(File.Exists(SinEmpezar));
        Assert.True(File.GetLastWriteTimeUtc(SinEmpezar) > ultimoRespaldo);
        var negativa = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(SinEmpezar))!;
        Assert.Equal(MigracionConRespaldo.RespaldosPorDia, (int)negativa["respaldos"]!);
        Assert.Equal(hora.AddMinutes(1), (DateTime)negativa["negadaUtc"]!);
        Assert.Contains("vuelve a correrlo, como administrador: con la actualización a medias, regresa la versión de antes con su base", error.Message);
        Assert.Contains("o en cuanto alguien quite pos.db.respaldos-sin-migrar", error.Message);
        Assert.False(File.Exists(Marca));
        Assert.Equal(MigracionConRespaldo.RespaldosPorDia, Directory.GetFiles(CarpetaRespaldos).Length);

        // La siguiente negativa la vuelve a escribir, con su hora.
        await SeNiegaAsync(hora.AddMinutes(2));
        Assert.Equal(hora.AddMinutes(2), (DateTime)System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(SinEmpezar))!["negadaUtc"]!);
        Assert.False(await TieneLaColumnaAsync());
    }

    /// <summary>
    /// Revisión del #323, tercera vuelta («a»): la prueba de la negativa se quita con un respaldo nuevo de antes de migrar (otro día) y al terminar
    /// una migración, también sin nada que migrar. Así el script nunca la ve junto a una migración que terminó; y si no se pudiera borrar, ya es
    /// más vieja que ese respaldo, y el script no la cuenta.
    /// </summary>
    [Fact]
    public async Task La_prueba_de_la_negativa_se_quita_con_un_respaldo_nuevo_y_al_terminar()
    {
        await BaseDeAntesAsync();
        var hora = DateTime.UtcNow.Date.AddHours(18);
        await HastaElTopeAsync(hora);
        await SeNiegaAsync(hora);
        Assert.True(File.Exists(SinEmpezar));

        // Al día siguiente: un respaldo nuevo, y se muere antes de la marca.
        var otroDia = Revision();
        otroDia.Migracion.RelojUtc = () => hora.AddDays(1);
        otroDia.Migracion.AlPaso = paso =>
        {
            if (paso == "respaldada")
                throw new SeFueLaLuz();
        };
        await Assert.ThrowsAsync<SeFueLaLuz>(() => ArrancarAsync(otroDia));
        Assert.False(File.Exists(SinEmpezar));

        // Una que se quedó (no se pudo borrar): la quita la migración que termina.
        File.WriteAllText(SinEmpezar, "{}");
        var termina = Revision();
        termina.Migracion.RelojUtc = () => hora.AddDays(1);
        await ArrancarAsync(termina);
        Assert.Empty((await ComoQuedoAsync()).Pendientes);
        Assert.False(File.Exists(SinEmpezar));

        // Y también sin nada que migrar.
        File.WriteAllText(SinEmpezar, "{}");
        await ArrancarAsync(Revision());
        Assert.False(File.Exists(SinEmpezar));
    }

    /// <summary>
    /// Revisión del #323, tercera vuelta («a»): si la prueba de la negativa no se puede dejar junto a la base, volver a correr el instalador no
    /// sabría que la migración no empezó y se detendría sin tocar nada. El mensaje del tope no promete la vuelta atrás.
    /// </summary>
    [Fact]
    public async Task Si_no_se_puede_dejar_la_prueba_el_mensaje_del_tope_no_promete_la_vuelta_atras()
    {
        await BaseDeAntesAsync();
        var hora = DateTime.UtcNow.Date.AddHours(18);
        await HastaElTopeAsync(hora);
        // En su lugar hay una carpeta: no se puede escribir.
        Directory.CreateDirectory(SinEmpezar);

        var error = await SeNiegaAsync(hora);

        Assert.Contains("no se pudo dejar junto a la base pos.db.migracion-sin-empezar", error.Message);
        Assert.Contains("se detendría sin tocar nada", error.Message);
        Assert.DoesNotContain("vuelve a correrlo", error.Message);
        Assert.Contains("solo falta volver a poner la versión de antes", error.Message);
        Assert.False(File.Exists(SinEmpezar + ".tmp"));
    }
}
