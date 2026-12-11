using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using PapeleriaPos.Datos;
using PapeleriaPos.Impresiones;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Servicio;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// La miniatura de lo que imprimió un cliente, que se quita a los 7 días de cobrada, se va de verdad del archivo de la base y de los respaldos
/// (auditoría 2, A6-14): lo que se suelta queda en ceros (<see cref="BaseDeDatos.LoBorradoEnCeros"/>), también la copia de antes que deja
/// cobrarla, y lo que ya estaba suelto de antes de este cambio se pone en ceros una vez (<see cref="PaginasLibres"/>).
/// </summary>
public sealed class LoBorradoEnCerosTests : IDisposable
{
    private readonly string _carpeta = Path.Combine(Path.GetTempPath(), $"en-ceros-{Guid.NewGuid():N}");

    public LoBorradoEnCerosTests() => Directory.CreateDirectory(_carpeta);

    private string Ruta => Path.Combine(_carpeta, "pos.db");

    private string Cadena => $"Data Source={Ruta};Pooling=False";

    private string CarpetaDeRespaldos => Path.Combine(_carpeta, "respaldos");

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_carpeta))
            Directory.Delete(_carpeta, recursive: true);
    }

    /// <summary>La primera página de lo que imprimió un cliente: 20 KB que no se parecen a nada más de la base.</summary>
    private static byte[] Miniatura()
    {
        var bytes = new byte[20_000];
        new Random(4242).NextBytes(bytes);
        return bytes;
    }

    /// <summary>Cuántos pedazos de 64 bytes de <paramref name="buscado"/> siguen en el archivo (como se encontró en la auditoría).</summary>
    private static int PedazosEn(string archivo, byte[] buscado)
    {
        var contenido = File.ReadAllBytes(archivo);
        var encontrados = 0;
        for (var i = 0; i + 64 <= buscado.Length; i += 64)
        {
            if (contenido.AsSpan().IndexOf(buscado.AsSpan(i, 64)) >= 0)
                encontrados++;
        }
        return encontrados;
    }

    /// <summary>Cuántas veces está ese pedazo en el archivo.</summary>
    private static int VecesEn(string archivo, byte[] pedazo)
    {
        var contenido = File.ReadAllBytes(archivo).AsSpan();
        var veces = 0;
        for (int donde; (donde = contenido.IndexOf(pedazo)) >= 0; contenido = contenido[(donde + 1)..])
            veces++;
        return veces;
    }

    /// <summary>
    /// Una base como la del servicio (en WAL) con una impresión de un cliente que se cobró hace <paramref name="diasCobrada"/> días: se registró
    /// con su miniatura y después se cobró, como en la caja (cobrarla reescribe el renglón).
    /// </summary>
    private async Task<Guid> ImpresionCobradaAsync(byte[] miniatura, int diasCobrada, bool yaEnCeros = false)
    {
        await BasePlantilla.CopiarAAsync(Ruta);
        await using var db = new PosDbContext(BaseDeDatos.Opciones(Cadena));
        await db.Database.OpenConnectionAsync();
        await db.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;");
        // Sin armar la sucursal ni la venta: aquí solo importa lo que se guarda del documento.
        await db.Database.ExecuteSqlRawAsync("PRAGMA foreign_keys=OFF;");
        if (yaEnCeros)
            db.Secuencias.Add(new Secuencia { Nombre = PaginasLibres.EnCeros });
        var trabajo = new TrabajoImpresion
        {
            SucursalId = Guid.NewGuid(), CajaId = Guid.NewGuid(), Pc = "CAJA-1", Cola = "Cola", Documento = "Tarea.pdf", Tamano = "Carta", TipoPapel = "Bond",
            Calidad = "Normal", DetalleJson = "[]", Caras = 1, ImpresoUtc = DateTime.UtcNow.AddDays(-diasCobrada - 1), Miniatura = miniatura,
        };
        db.Add(trabajo);
        await db.SaveChangesAsync();
        (trabajo.Cobro, trabajo.VentaId, trabajo.CobroUtc) = (EstadoCobroImpresion.Cobrada, Guid.NewGuid(), DateTime.UtcNow.AddDays(-diasCobrada));
        await db.SaveChangesAsync();
        return trabajo.Id;
    }

    /// <summary>La vuelta de cada hora del servicio: lo de los clientes, una vez al día, y la copia del día.</summary>
    private ServicioRespaldos LaVuelta(bool activo = true) =>
        new(Cadena, CarpetaDeRespaldos, 30, NullLogger<ServicioRespaldos>.Instance) { Activo = activo };

    /// <summary>Todo lo de la base en el archivo, sin nada en el -wal.</summary>
    private void SinWal()
    {
        using var conexion = new SqliteConnection(Cadena);
        conexion.Open();
        using var comando = conexion.CreateCommand();
        comando.CommandText = "PRAGMA wal_checkpoint(TRUNCATE);";
        comando.ExecuteNonQuery();
    }

    [Fact]
    public async Task La_miniatura_quitada_no_se_queda_en_la_base_ni_en_el_respaldo()
    {
        var miniatura = Miniatura();
        var id = await ImpresionCobradaAsync(miniatura, diasCobrada: 8);
        SinWal();
        Assert.True(PedazosEn(Ruta, miniatura) > 250);

        LaVuelta().DiarioSiFalta();

        await using (var db = new PosDbContext(BaseDeDatos.Opciones(Cadena)))
            Assert.Null((await db.Set<TrabajoImpresion>().AsNoTracking().SingleAsync(t => t.Id == id)).Miniatura);
        var respaldo = Assert.Single(Directory.GetFiles(CarpetaDeRespaldos, "pos-*.db"));
        Assert.Equal(0, PedazosEn(respaldo, miniatura));
        SinWal();
        Assert.Equal(0, PedazosEn(Ruta, miniatura));
    }

    [Fact]
    public async Task Lo_que_se_suelta_queda_en_ceros_tambien_la_copia_que_deja_cobrarla()
    {
        var miniatura = Miniatura();
        // La base ya pasó por la limpieza de una vez: aquí solo cuenta lo que hace cada conexión.
        var id = await ImpresionCobradaAsync(miniatura, diasCobrada: 8, yaEnCeros: true);

        // Al cobrarla, SQLite reescribió el renglón en otras páginas y soltó las de antes: ahí ya no queda otra copia de la miniatura, solo
        // la del renglón.
        SinWal();
        Assert.Equal(1, VecesEn(Ruta, miniatura.AsSpan(10_000, 64).ToArray()));
        await using (var db = new PosDbContext(BaseDeDatos.Opciones(Cadena)))
        {
            await db.Database.OpenConnectionAsync();
            await using var comando = db.Database.GetDbConnection().CreateCommand();
            comando.CommandText = "PRAGMA secure_delete";
            Assert.Equal(1L, Convert.ToInt64(await comando.ExecuteScalarAsync()));
            Assert.Equal(1, ImpresionesDelPos.QuitarMiniaturasViejas(db, DateTime.UtcNow.AddDays(-7)));
            Assert.Null((await db.Set<TrabajoImpresion>().AsNoTracking().SingleAsync(t => t.Id == id)).Miniatura);
        }
        SinWal();
        Assert.Equal(0, PedazosEn(Ruta, miniatura));
        // Y en una conexión de fuera de EF (los respaldos, el rescate), igual.
        await using var otra = new SqliteConnection(Cadena);
        await otra.OpenAsync();
        BaseDeDatos.Ajustar(otra);
        await using var pregunta = otra.CreateCommand();
        pregunta.CommandText = "PRAGMA secure_delete";
        Assert.Equal(1L, Convert.ToInt64(await pregunta.ExecuteScalarAsync()));
    }

    [Fact]
    public async Task Las_paginas_libres_de_antes_se_ponen_en_ceros_una_sola_vez_sin_hacer_crecer_la_base()
    {
        var miniatura = Miniatura();
        await BasePlantilla.CopiarAAsync(Ruta);
        // Como lo dejaba una versión de antes: lo borrado se quedaba en las páginas libres.
        await using (var antes = new SqliteConnection(Cadena))
        {
            await antes.OpenAsync();
            await using var comando = antes.CreateCommand();
            comando.CommandText = "PRAGMA secure_delete=OFF; PRAGMA journal_mode=WAL; CREATE TABLE De_antes (Datos BLOB); INSERT INTO De_antes VALUES ($datos);";
            comando.Parameters.AddWithValue("$datos", miniatura);
            await comando.ExecuteNonQueryAsync();
            comando.Parameters.Clear();
            comando.CommandText = "DROP TABLE De_antes; PRAGMA wal_checkpoint(TRUNCATE);";
            await comando.ExecuteNonQueryAsync();
        }
        Assert.True(PedazosEn(Ruta, miniatura) > 250);
        var tamano = new FileInfo(Ruta).Length;

        await using (var db = new PosDbContext(BaseDeDatos.Opciones(Cadena)))
        {
            Assert.True(PaginasLibres.PonerEnCeros(db) > 0);
            // Ya no hace nada la segunda vez.
            Assert.Equal(0, PaginasLibres.PonerEnCeros(db));
            Assert.True(await db.Secuencias.AnyAsync(s => s.Nombre == PaginasLibres.EnCeros));
            await db.Database.OpenConnectionAsync();
            await using var comando = db.Database.GetDbConnection().CreateCommand();
            comando.CommandText = $"SELECT COUNT(*) FROM sqlite_master WHERE name = '{PaginasLibres.Tabla}'";
            Assert.Equal(0L, Convert.ToInt64(await comando.ExecuteScalarAsync()));
            comando.CommandText = "PRAGMA secure_delete";
            Assert.Equal(1L, Convert.ToInt64(await comando.ExecuteScalarAsync()));
        }
        SinWal();
        Assert.Equal(0, PedazosEn(Ruta, miniatura));
        // A lo más unas páginas más (las que tome la tabla de paso de más en su última vuelta).
        Assert.True(new FileInfo(Ruta).Length - tamano <= 8 * 4096, $"La base creció {new FileInfo(Ruta).Length - tamano} bytes.");
    }

    [Fact]
    public async Task Tambien_se_quita_si_los_respaldos_estan_apagados()
    {
        var miniatura = Miniatura();
        var id = await ImpresionCobradaAsync(miniatura, diasCobrada: 8);

        LaVuelta(activo: false).DiarioSiFalta();

        await using (var db = new PosDbContext(BaseDeDatos.Opciones(Cadena)))
            Assert.Null((await db.Set<TrabajoImpresion>().AsNoTracking().SingleAsync(t => t.Id == id)).Miniatura);
        Assert.False(Directory.Exists(CarpetaDeRespaldos));
        SinWal();
        Assert.Equal(0, PedazosEn(Ruta, miniatura));
    }

    [Fact]
    public async Task Si_la_copia_del_dia_ya_estaba_tambien_se_quita_al_arrancar()
    {
        var miniatura = Miniatura();
        var id = await ImpresionCobradaAsync(miniatura, diasCobrada: 8);
        Directory.CreateDirectory(CarpetaDeRespaldos);
        var copiaHoy = Respaldos.Ruta(CarpetaDeRespaldos, DateOnly.FromDateTime(HoraMexico.ALocal(DateTime.UtcNow)).ToDateTime(TimeOnly.MinValue));
        await File.WriteAllBytesAsync(copiaHoy, [0]);

        LaVuelta().DiarioSiFalta();

        await using (var db = new PosDbContext(BaseDeDatos.Opciones(Cadena)))
            Assert.Null((await db.Set<TrabajoImpresion>().AsNoTracking().SingleAsync(t => t.Id == id)).Miniatura);
        SinWal();
        Assert.Equal(0, PedazosEn(Ruta, miniatura));
    }
}
