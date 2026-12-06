using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using PapeleriaPos.Datos;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Configuracion;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Servicio;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// Auditoría 2, A12-06 y D9: restaurar un respaldo regresaba hasta un día (había uno al día y uno por corte Z), y con la base dañada no se
/// hacía ninguno mientras se seguía vendiendo. Ahora sale uno cada hora en el horario de la tienda, y con la base dañada uno de rescate. También
/// A12-09 b y c: las bases apartadas se borran pasados los días de historia, y los respaldos quedan sin WAL.
/// </summary>
public sealed class RespaldoCadaHoraTests : IDisposable
{
    private readonly string _carpeta = Directory.CreateTempSubdirectory("pos-respaldo-cada-hora-").FullName;

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        ArchivosDePrueba.BorrarCarpeta(_carpeta);
    }

    private string Ruta => Path.Combine(_carpeta, "pos.db");
    private string Cadena => $"Data Source={Ruta};Pooling=False";
    private string CarpetaRespaldos => Path.Combine(_carpeta, "respaldos");

    private void CrearBase()
    {
        using var conexion = new SqliteConnection(Cadena);
        conexion.Open();
        using var comando = conexion.CreateCommand();
        comando.CommandText = """
            PRAGMA journal_mode=WAL;
            CREATE TABLE Ventas (Id INTEGER PRIMARY KEY, Detalle TEXT NOT NULL);
            WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT i + 1 FROM n WHERE i < 500)
            INSERT INTO Ventas (Detalle) SELECT printf('Venta %d con su detalle', i) FROM n;
            """;
        comando.ExecuteNonQuery();
    }

    private void Vender(string detalle)
    {
        using var conexion = new SqliteConnection(Cadena);
        conexion.Open();
        using var comando = conexion.CreateCommand();
        comando.CommandText = "INSERT INTO Ventas (Detalle) VALUES ($d)";
        comando.Parameters.AddWithValue("$d", detalle);
        comando.ExecuteNonQuery();
    }

    private static long Contar(string archivo, string detalle)
    {
        using var conexion = new SqliteConnection($"Data Source={archivo};Mode=ReadOnly;Pooling=False");
        conexion.Open();
        using var comando = conexion.CreateCommand();
        comando.CommandText = "SELECT count(*) FROM Ventas WHERE Detalle = $d";
        comando.Parameters.AddWithValue("$d", detalle);
        return (long)comando.ExecuteScalar()!;
    }

    /// <param name="horarioDeLaBase">Lee el horario de la tienda de la base, como en la tienda; si no, cualquier hora va en el horario.</param>
    /// <summary>La venta más reciente, sin pasar por las demás páginas (con la base dañada, recorrer toda la tabla truena).</summary>
    private static string UltimaVenta(string archivo)
    {
        using var conexion = new SqliteConnection($"Data Source={archivo};Mode=ReadOnly;Pooling=False");
        conexion.Open();
        using var comando = conexion.CreateCommand();
        comando.CommandText = "SELECT Detalle FROM Ventas ORDER BY Id DESC LIMIT 1";
        return (string)comando.ExecuteScalar()!;
    }

    private ServicioRespaldos Servicio(Func<DateTime> ahoraUtc, bool horarioDeLaBase = false, RevisionAlArrancar? revision = null, int dias = 30) =>
        new(Cadena, CarpetaRespaldos, dias, NullLogger<ServicioRespaldos>.Instance)
        {
            AhoraUtc = ahoraUtc,
            EnHorario = horarioDeLaBase ? null : _ => true,
            Revision = revision,
        };

    private string[] LosRespaldos() =>
        Directory.Exists(CarpetaRespaldos) ? Directory.GetFiles(CarpetaRespaldos, "pos-*.db").Select(a => Path.GetFileName(a)!).Order(StringComparer.Ordinal).ToArray() : [];

    // ── A12-06: cada hora ──

    [Fact]
    public void En_el_horario_sale_un_respaldo_cada_hora_y_restaurarlo_pierde_a_lo_mas_esa_hora()
    {
        CrearBase();
        var ahora = DateTime.UtcNow;
        var respaldos = Servicio(() => ahora);
        respaldos.Hacer();
        // Las horas, desde la que dice el disco que se escribió (la que usa el servicio): sin depender de qué tan junto va el reloj del programa.
        ahora = File.GetLastWriteTimeUtc(Path.Combine(CarpetaRespaldos, LosRespaldos().Single()));
        Vender("vendida después del del día");

        // Media hora después: el del día es reciente, no toca.
        ahora = ahora.AddMinutes(30);
        respaldos.CadaHoraSiToca();
        Assert.Single(LosRespaldos());

        // Una hora después del del día: sale el de cada hora, con lo vendido.
        ahora = ahora.AddMinutes(31);
        respaldos.CadaHoraSiToca();
        var deLaHora = Assert.Single(LosRespaldos(), a => Respaldos.TipoDe(a) == TipoRespaldo.CadaHora);
        Assert.Matches(@"^pos-\d{4}-\d{2}-\d{2}-hora-\d{4}\.db$", deLaHora);
        Assert.Equal("Cada hora", RespaldoGuardadoDto.Nombre(TipoRespaldo.CadaHora));
        Assert.Equal(1, Contar(Path.Combine(CarpetaRespaldos, deLaHora), "vendida después del del día"));

        // Un cuarto de hora después ya no: el de cada hora es de hace menos de una hora.
        ahora = ahora.AddMinutes(15);
        respaldos.CadaHoraSiToca();
        Assert.Equal(2, LosRespaldos().Length);
    }

    [Fact]
    public void Fuera_del_horario_no_sale_el_de_cada_hora()
    {
        CrearBase();
        var respaldos = new ServicioRespaldos(Cadena, CarpetaRespaldos, 30, NullLogger<ServicioRespaldos>.Instance)
        {
            AhoraUtc = () => DateTime.UtcNow.AddHours(2),
            EnHorario = _ => false,
        };

        respaldos.CadaHoraSiToca();

        Assert.Empty(LosRespaldos());
    }

    /// <summary>El horario es el de la tienda (Configuración › Tienda): también la hora después del cierre, y nada más.</summary>
    [Fact]
    public async Task El_horario_se_lee_de_la_configuracion_de_la_tienda_con_la_hora_despues_del_cierre()
    {
        await using (var db = new PosDbContext(BaseDeDatos.Opciones(Cadena)))
        {
            await BaseDeDatos.PrepararAsync(db);
            var sucursal = await db.Sucursales.FirstOrDefaultAsync() ?? db.Sucursales.Add(new Sucursal { Clave = "M", Nombre = "Tienda de prueba" }).Entity;
            await db.SaveChangesAsync();
            await IdentidadDeLaInstalacion.FijarAsync(db, sucursal.Id);
            var configuracion = await db.ConfiguracionesSucursal.FindAsync(sucursal.Id)
                ?? db.ConfiguracionesSucursal.Add(new ConfiguracionSucursal { SucursalId = sucursal.Id }).Entity;
            configuracion.HoraApertura = new TimeOnly(9, 0);
            configuracion.HoraCierre = new TimeOnly(18, 0);
            await db.SaveChangesAsync();
        }
        SqliteConnection.ClearAllPools();
        // Un día cualquiera que ya pasó: nada en la carpeta es «de la última hora».
        DateTime A(int hora, int minuto) => HoraMexico.AUtc(new DateTime(2026, 3, 10, hora, minuto, 0));

        Servicio(() => A(8, 30), horarioDeLaBase: true).CadaHoraSiToca();
        Assert.Empty(LosRespaldos());
        Servicio(() => A(12, 0), horarioDeLaBase: true).CadaHoraSiToca();
        Assert.Single(LosRespaldos());
        Servicio(() => A(18, 45), horarioDeLaBase: true).CadaHoraSiToca();
        Assert.Equal(2, LosRespaldos().Length);
        Servicio(() => A(19, 30), horarioDeLaBase: true).CadaHoraSiToca();
        Assert.Equal(2, LosRespaldos().Length);
    }

    [Fact]
    public void Los_de_cada_hora_de_ayer_se_van_salvo_el_ultimo_del_dia_y_los_de_hoy_se_quedan()
    {
        Directory.CreateDirectory(CarpetaRespaldos);
        var hoy = new DateOnly(2026, 12, 5);
        void Poner(string nombre, DateTime cuando)
        {
            var ruta = Path.Combine(CarpetaRespaldos, nombre);
            File.WriteAllText(ruta, nombre);
            File.SetLastWriteTimeUtc(ruta, cuando);
        }
        var ayer = new DateTime(2026, 12, 4, 15, 0, 0, DateTimeKind.Utc);
        Poner("pos-2026-12-04.db", ayer);
        Poner("pos-2026-12-04-hora-1000.db", ayer.AddHours(1));
        Poner("pos-2026-12-04-hora-1100.db", ayer.AddHours(2));
        Poner("pos-2026-12-04-z-1300.db", ayer.AddHours(4));
        Poner("pos-2026-12-03-hora-1900.db", ayer.AddHours(-20));
        var hoyUtc = new DateTime(2026, 12, 5, 15, 0, 0, DateTimeKind.Utc);
        Poner("pos-2026-12-05.db", hoyUtc);
        Poner("pos-2026-12-05-hora-1000.db", hoyUtc.AddHours(1));
        Poner("pos-2026-12-05-hora-1100.db", hoyUtc.AddHours(2));
        Poner("pos-2026-12-05-hora-1200.db", hoyUtc.AddHours(3));
        Poner("pos-2026-12-05-hora-1300.db", hoyUtc.AddHours(4));
        Poner("pos-2026-12-05-hora-1400.db", hoyUtc.AddHours(5));

        Respaldos.Podar(CarpetaRespaldos, hoy, 30);

        // De ayer: el del día y el corte Z (los primeros 7 días se quedan todos); los de cada hora, no. Del 3: el de cada hora era el último de su día.
        Assert.Equal(
            ["pos-2026-12-03-hora-1900.db", "pos-2026-12-04-z-1300.db", "pos-2026-12-04.db", "pos-2026-12-05-hora-1000.db", "pos-2026-12-05-hora-1100.db",
                "pos-2026-12-05-hora-1200.db", "pos-2026-12-05-hora-1300.db", "pos-2026-12-05-hora-1400.db", "pos-2026-12-05.db"],
            LosRespaldos());
    }

    // ── D9: con la base dañada, el de rescate ──

    /// <summary>Basura donde estaba una página de la base (un apagón a media escritura).</summary>
    private void DanarPagina(long pagina)
    {
        SqliteConnection.ClearAllPools();
        using var archivo = new FileStream(Ruta, FileMode.Open, FileAccess.Write);
        archivo.Seek((pagina - 1) * 4096, SeekOrigin.Begin);
        archivo.Write(Enumerable.Repeat((byte)0xFF, 4096).ToArray());
    }

    [Fact]
    public void Con_la_base_danada_no_hay_respaldos_pero_cada_hora_una_copia_de_rescate_con_lo_vendido()
    {
        CrearBase();
        using (var conexion = new SqliteConnection(Cadena))
        {
            conexion.Open();
            using var comando = conexion.CreateCommand();
            comando.CommandText = "PRAGMA wal_checkpoint(TRUNCATE)";
            comando.ExecuteNonQuery();
        }
        var antes = Servicio(() => DateTime.UtcNow);
        antes.Hacer();
        DanarPagina(3);
        File.WriteAllText(Ruta + ".en-uso", "arrancó y se fue la luz");
        var revision = new RevisionAlArrancar(Cadena, CarpetaRespaldos, new RevisionRapidaSqlite(), NullLogger<RevisionAlArrancar>.Instance);
        revision.Revisar();
        Assert.True(revision.BaseDanada);
        Vender("vendida con la base dañada");
        var ahora = DateTime.UtcNow.AddHours(2);
        var respaldos = Servicio(() => ahora, revision: revision);

        respaldos.CadaHoraSiToca();

        // Ningún respaldo nuevo: el de antes del apagón sigue siendo el más reciente.
        Assert.Single(LosRespaldos());
        var rescate = Assert.Single(Directory.GetFiles(respaldos.CarpetaDeRescate));
        Assert.Matches(@"rescate-\d{4}-\d{2}-\d{2}-\d{4}\.db$", rescate);
        Assert.Equal("vendida con la base dañada", UltimaVenta(rescate));
        Assert.DoesNotContain(Respaldos.Listar(CarpetaRespaldos), r => r.Archivo.Contains("rescate", StringComparison.Ordinal));

        // Uno por hora; se quedan los 5 más recientes y el primero (revisión del #356, N3: el de cuando empezó el daño es el menos dañado).
        for (var hora = 1; hora <= 6; hora++)
        {
            ahora = ahora.AddHours(1);
            respaldos.CadaHoraSiToca();
        }
        var quedan = Directory.GetFiles(respaldos.CarpetaDeRescate, "rescate-*.db");
        Assert.Equal(Respaldos.RescatesQueSeQuedan + 1, quedan.Length);
        Assert.Contains(rescate, quedan);
        Assert.Single(LosRespaldos());
    }

    // ── A12-09 b: lo apartado se borra pasados los días ──

    [Fact]
    public void Las_bases_apartadas_de_hace_los_dias_de_historia_se_borran_y_las_recientes_no()
    {
        CrearBase();
        var hoy = DateOnly.FromDateTime(HoraMexico.ALocal(DateTime.UtcNow));
        var vieja = Apartar($"antes-de-restaurar-{hoy.AddDays(-31):yyyy-MM-dd}_10.00.00");
        var viejaMudada = Apartar($"antes-de-mudar-{hoy.AddDays(-40):yyyy-MM-dd}-1000");
        var reciente = Apartar($"antes-de-restaurar-{hoy.AddDays(-2):yyyy-MM-dd}_10.00.00");
        var sinFecha = Apartar("antes-de-restaurar-a-mano");
        var otra = Apartar("actualizaciones");

        Servicio(() => DateTime.UtcNow).DiarioSiFalta();

        var quedan = Directory.GetDirectories(_carpeta).Select(Path.GetFileName).ToHashSet();
        Assert.DoesNotContain(vieja, quedan);
        Assert.DoesNotContain(viejaMudada, quedan);
        Assert.Contains(reciente, quedan);
        Assert.Contains(sinFecha, quedan);
        Assert.Contains(otra, quedan);
    }

    /// <summary>Una carpeta apartada junto a la base, con su base de antes.</summary>
    private string Apartar(string nombre)
    {
        var carpeta = Path.Combine(_carpeta, nombre);
        Directory.CreateDirectory(carpeta);
        File.WriteAllText(Path.Combine(carpeta, "pos.db"), "la base de antes");
        return nombre;
    }

    /// <summary>
    /// Revisión del #356, C2: con Respaldos:Dias en 0 o menos en servicio.json, la base que una restauración apartó hoy se borraba en la
    /// siguiente hora, y las copias de rescate también. Ahora lo apartado y lo de rescate se guardan al menos una semana, diga lo que diga.
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(-3)]
    public void Con_los_dias_en_0_o_menos_lo_apartado_y_lo_de_rescate_de_la_semana_se_quedan(int dias)
    {
        CrearBase();
        var hoy = DateOnly.FromDateTime(HoraMexico.ALocal(DateTime.UtcNow));
        var deHoy = Apartar($"antes-de-restaurar-{hoy:yyyy-MM-dd}_10.00.00");
        var deHaceSeis = Apartar($"antes-de-mudar-{hoy.AddDays(-6):yyyy-MM-dd}-1000");
        var deHaceSiete = Apartar($"antes-de-restaurar-{hoy.AddDays(-7):yyyy-MM-dd}_10.00.00");
        var respaldos = Servicio(() => DateTime.UtcNow, dias: dias);
        Directory.CreateDirectory(respaldos.CarpetaDeRescate);
        string Rescate(DateOnly dia)
        {
            var ruta = Path.Combine(respaldos.CarpetaDeRescate, $"rescate-{dia:yyyy-MM-dd}-0900.db");
            File.WriteAllText(ruta, "copia de rescate");
            File.SetLastWriteTimeUtc(ruta, dia.ToDateTime(new TimeOnly(15, 0), DateTimeKind.Utc));
            return Path.GetFileName(ruta);
        }
        var rescateDeHoy = Rescate(hoy);
        var rescateDeHaceTres = Rescate(hoy.AddDays(-3));
        var rescateDeHaceOcho = Rescate(hoy.AddDays(-8));

        respaldos.DiarioSiFalta();

        var quedan = Directory.GetDirectories(_carpeta).Select(Path.GetFileName).ToHashSet();
        Assert.Contains(deHoy, quedan);
        Assert.Contains(deHaceSeis, quedan);
        Assert.DoesNotContain(deHaceSiete, quedan);
        Assert.Equal([rescateDeHaceTres, rescateDeHoy],
            Directory.GetFiles(respaldos.CarpetaDeRescate).Select(a => Path.GetFileName(a)!).Order(StringComparer.Ordinal));
        Assert.DoesNotContain(rescateDeHaceOcho, Directory.GetFiles(respaldos.CarpetaDeRescate).Select(Path.GetFileName));
    }

    // ── A12-09 c: los respaldos sin WAL ──

    /// <summary>Los bytes 18 y 19 de la cabecera de SQLite: 1 y 1 sin WAL, 2 y 2 con WAL.</summary>
    private static (byte, byte) Modo(string archivo)
    {
        using var leer = new FileStream(archivo, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var cabecera = new byte[20];
        leer.ReadExactly(cabecera);
        return (cabecera[18], cabecera[19]);
    }

    [Fact]
    public void El_respaldo_queda_sin_wal_y_abrirlo_con_un_visor_no_deja_nada_junto_a_el()
    {
        CrearBase();
        // El servicio, con la base abierta: lo último sigue en el -wal.
        using var servicio = new SqliteConnection(Cadena);
        servicio.Open();
        using (var comando = servicio.CreateCommand())
        {
            comando.CommandText = "PRAGMA wal_autocheckpoint=0; INSERT INTO Ventas (Detalle) VALUES ('lo último, en el -wal')";
            comando.ExecuteNonQuery();
        }
        Assert.True(new FileInfo(Ruta + "-wal").Length > 0);

        var ruta = Respaldos.Hacer(Cadena, CarpetaRespaldos, HoraMexico.ALocal(DateTime.UtcNow));

        Assert.Equal(((byte)1, (byte)1), Modo(ruta));
        Assert.Equal(1, Contar(ruta, "lo último, en el -wal"));
        // Como un visor de SQLite: lo abre, lee y lo deja abierto un rato.
        using (var visor = new SqliteConnection($"Data Source={ruta};Pooling=False"))
        {
            visor.Open();
            using var comando = visor.CreateCommand();
            comando.CommandText = "SELECT count(*) FROM Ventas";
            comando.ExecuteScalar();
            Assert.False(File.Exists(ruta + "-wal"));
            Assert.False(File.Exists(ruta + "-shm"));
        }
        Assert.Equal([Path.GetFileName(ruta)], Directory.GetFiles(CarpetaRespaldos).Select(Path.GetFileName));
    }

    [Fact]
    public void La_limpieza_borra_lo_que_quedo_junto_a_un_respaldo_que_ya_no_esta()
    {
        Directory.CreateDirectory(CarpetaRespaldos);
        var hoy = new DateOnly(2026, 12, 5);
        // Cada uno escrito en su día, como los de verdad: las 5 más recientes por hora de escritura siempre se quedan, y sin esto el orden
        // dependería de cuánto distingue el disco entre dos archivos escritos en el mismo milisegundo.
        void Poner(string nombre)
        {
            var ruta = Path.Combine(CarpetaRespaldos, nombre);
            File.WriteAllText(ruta, nombre);
            File.SetLastWriteTimeUtc(ruta, DateOnly.ParseExact(nombre[4..14], "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)
                .ToDateTime(new TimeOnly(20, 0), DateTimeKind.Utc));
        }
        for (var dia = 1; dia <= 5; dia++)
            Poner($"pos-2026-12-0{dia}.db");
        Poner("pos-2026-12-05.db-wal");
        Poner("pos-2026-12-05.db-shm");
        Poner("pos-2026-10-01.db-wal");
        Poner("pos-2026-10-01.db-shm");
        Poner("pos-2026-10-01.db");

        Respaldos.Podar(CarpetaRespaldos, hoy, 30);

        // El del 1 de octubre ya venció: se va, y lo que tenía junto también. Los del que se queda, no (quien lo tenga abierto los usa).
        Assert.Equal(["pos-2026-12-01.db", "pos-2026-12-02.db", "pos-2026-12-03.db", "pos-2026-12-04.db", "pos-2026-12-05.db", "pos-2026-12-05.db-shm",
                "pos-2026-12-05.db-wal"],
            Directory.GetFiles(CarpetaRespaldos).Select(a => Path.GetFileName(a)!).Order(StringComparer.Ordinal));
    }
}
