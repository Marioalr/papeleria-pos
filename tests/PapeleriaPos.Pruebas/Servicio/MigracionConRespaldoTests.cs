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
        Assert.Contains("vuelve a correr el instalador de esta versión (o actualizar.ps1", error.Message);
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
        Assert.Contains("vuelve a correr el instalador de esta versión", error.Message);
        // Sin la nota de la actualización, el instalador dice «ya está instalada» (lo avisó 1D): el mensaje dice qué hacer entonces.
        Assert.Contains("Si el instalador dice que ya está instalada", error.Message);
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
}
