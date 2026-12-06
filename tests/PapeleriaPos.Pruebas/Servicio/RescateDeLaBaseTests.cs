using System.Security.Cryptography;
using ClosedXML.Excel;
using Microsoft.Data.Sqlite;
using PapeleriaPos.Servicio;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// Auditoría 2, A12-06 y D9: restaurar un respaldo regresa la base a ese momento, y lo que se hizo después se quedaba en la base apartada sin
/// manera de verlo. La herramienta de rescate (<c>PapeleriaPos.Servicio.exe rescatar</c>) la compara con la de ahora y deja en un Excel lo
/// que falta, sin escribir en ninguna de las dos.
/// </summary>
public sealed class RescateDeLaBaseTests : IDisposable
{
    private readonly string _carpeta = Directory.CreateTempSubdirectory("pos-rescate-prueba-").FullName;

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        ArchivosDePrueba.BorrarCarpeta(_carpeta);
    }

    private string Ahora => Path.Combine(_carpeta, "pos.db");
    private string CadenaAhora => $"Data Source={Ahora};Pooling=False";
    private string CarpetaDeAntes => Path.Combine(_carpeta, "antes-de-restaurar-2026-12-05_10.00.00");
    private string Antes => Path.Combine(CarpetaDeAntes, "pos.db");
    private string Salida => Path.Combine(_carpeta, "salida");

    private static void Ejecutar(string archivo, string sql)
    {
        using var conexion = new SqliteConnection($"Data Source={archivo};Pooling=False");
        conexion.Open();
        using var comando = conexion.CreateCommand();
        comando.CommandText = sql;
        comando.ExecuteNonQuery();
    }

    /// <summary>
    /// La base de antes: el respaldo y, después, dos ventas, una cancelada y un cliente nuevo; lo último, todavía en su -wal. La de ahora: el
    /// respaldo restaurado y una venta que se hizo ya restaurado (esa no es de la de antes: no sale).
    /// </summary>
    private void PrepararLasDos()
    {
        Directory.CreateDirectory(CarpetaDeAntes);
        Ejecutar(Ahora, """
            PRAGMA journal_mode=WAL;
            CREATE TABLE Ventas (Id TEXT PRIMARY KEY, Folio INTEGER NOT NULL, Total REAL NOT NULL, Cancelada INTEGER NOT NULL, Nota TEXT);
            CREATE TABLE Clientes (Id TEXT PRIMARY KEY, Nombre TEXT NOT NULL, Foto BLOB);
            CREATE TABLE SinLlave (Texto TEXT);
            INSERT INTO Ventas VALUES ('v1', 1, 37.5, 0, NULL), ('v2', 2, 12, 0, 'con nota');
            INSERT INTO Clientes VALUES ('c1', 'Cliente de prueba', NULL);
            INSERT INTO SinLlave VALUES ('algo');
            """);
        SqliteConnection.ClearAllPools();
        File.Copy(Ahora, Antes);
        Ejecutar(Antes, """
            PRAGMA journal_mode=WAL;
            UPDATE Ventas SET Cancelada = 1 WHERE Id = 'v2';
            INSERT INTO Clientes VALUES ('c2', 'Cliente nuevo', x'0102030405');
            CREATE TABLE DeOtraVersion (Id INTEGER PRIMARY KEY);
            """);
        // Lo último, solo en el -wal de la de antes (como queda si se apartó con el servicio detenido de golpe).
        using (var conexion = new SqliteConnection($"Data Source={Antes};Pooling=False"))
        {
            conexion.Open();
            using var comando = conexion.CreateCommand();
            comando.CommandText = "PRAGMA wal_autocheckpoint=0; INSERT INTO Ventas VALUES ('v3', 3, 99.9, 0, NULL), ('v4', 4, 5, 0, 'la última');";
            comando.ExecuteNonQuery();
            CopiarAbierto(Antes, Antes + ".como-estaba");
            CopiarAbierto(Antes + "-wal", Antes + "-wal.como-estaba");
        }
        File.Move(Antes + ".como-estaba", Antes, overwrite: true);
        File.Move(Antes + "-wal.como-estaba", Antes + "-wal", overwrite: true);
        Ejecutar(Ahora, "INSERT INTO Ventas VALUES ('v9', 3, 20, 0, 'ya restaurada');");
        SqliteConnection.ClearAllPools();
    }

    /// <summary>Copia un archivo que SQLite tiene abierto (en Windows, File.Copy no deja con un escritor abierto).</summary>
    private static void CopiarAbierto(string origen, string destino)
    {
        using var de = new FileStream(origen, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var a = new FileStream(destino, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        de.CopyTo(a);
    }

    private static string Huella(string archivo) => File.Exists(archivo) ? Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(archivo))) : "(no está)";

    /// <summary>Las dos bases, y lo último de la de antes en su -wal.</summary>
    private string[] Huellas() => [Huella(Ahora), Huella(Antes), Huella(Antes + "-wal")];

    [Fact]
    public async Task Deja_en_un_excel_lo_que_la_base_de_antes_tiene_y_la_de_ahora_no_sin_tocar_ninguna()
    {
        PrepararLasDos();
        var huellas = Huellas();
        var (salida, errores) = (new StringWriter(), new StringWriter());

        var codigo = await RescateDeLaBase.CorrerAsync(CadenaAhora, [CarpetaDeAntes, "--salida", Salida], salida, errores);

        Assert.True(codigo == 0, $"{salida}\n{errores}");
        Assert.Equal(huellas, Huellas());
        Assert.Contains("Ventas 2 nuevos y 1 cambiados", salida.ToString());
        Assert.Contains("Clientes 1 nuevos y 0 cambiados", salida.ToString());
        var excel = Assert.Single(Directory.GetFiles(Salida, "rescate-*.xlsx"));
        using var libro = new XLWorkbook(excel);
        var resumen = libro.Worksheet("Resumen");
        string Nota(string tabla) =>
            resumen.RowsUsed().Single(r => r.Cell(1).GetString() == tabla).Cell(4).GetString();
        Assert.Equal("", Nota("Ventas"));
        Assert.Contains("Sin llave", Nota("SinLlave"));
        Assert.Contains("Solo está en la base de antes", Nota("DeOtraVersion"));
        // Ventas va primero; las demás, por nombre.
        Assert.Equal("Ventas", resumen.Cell(7, 1).GetString());

        var ventas = libro.Worksheet("Ventas");
        Assert.Equal(["Qué", "Id", "Folio", "Total", "Cancelada", "Nota"], ventas.Row(1).CellsUsed().Select(c => c.GetString()));
        var renglones = ventas.RowsUsed().Skip(1).Select(r => (Que: r.Cell(1).GetString(), Id: r.Cell(2).GetString(), Total: r.Cell(4).GetDouble(),
            Cancelada: r.Cell(5).GetDouble(), Nota: r.Cell(6).GetString())).OrderBy(r => r.Id, StringComparer.Ordinal).ToList();
        Assert.Equal([("Cambiado", "v2", 12d, 1d, "con nota"), ("Nuevo", "v3", 99.9, 0d, ""), ("Nuevo", "v4", 5d, 0d, "la última")], renglones);
        var clientes = libro.Worksheet("Clientes");
        Assert.Equal(["Nuevo", "c2", "Cliente nuevo", "(binario, 5 bytes)"], clientes.Row(2).CellsUsed().Select(c => c.GetString()));
    }

    [Fact]
    public async Task Con_la_base_de_antes_danada_anota_la_tabla_que_no_se_pudo_leer_y_sigue_con_las_demas()
    {
        PrepararLasDos();
        // Pasa el -wal a la base de antes y la cierra, para dañar una página de Clientes en el archivo.
        Ejecutar(Antes, "PRAGMA wal_checkpoint(TRUNCATE); PRAGMA journal_mode=DELETE;");
        long pagina;
        using (var conexion = new SqliteConnection($"Data Source={Antes};Pooling=False"))
        {
            conexion.Open();
            using var comando = conexion.CreateCommand();
            comando.CommandText = "SELECT rootpage FROM sqlite_master WHERE name = 'Clientes'";
            pagina = (long)comando.ExecuteScalar()!;
        }
        SqliteConnection.ClearAllPools();
        using (var archivo = new FileStream(Antes, FileMode.Open, FileAccess.Write))
        {
            archivo.Seek((pagina - 1) * 4096, SeekOrigin.Begin);
            archivo.Write(Enumerable.Repeat((byte)0xFF, 4096).ToArray());
        }
        var (salida, errores) = (new StringWriter(), new StringWriter());

        var codigo = await RescateDeLaBase.CorrerAsync(CadenaAhora, [Antes, "--salida", Salida], salida, errores);

        Assert.True(codigo == 0, $"{salida}\n{errores}");
        Assert.Contains("Ventas 2 nuevos y 1 cambiados", salida.ToString());
        Assert.Contains("No se pudieron comparar: Clientes", salida.ToString());
        using var libro = new XLWorkbook(Assert.Single(Directory.GetFiles(Salida, "rescate-*.xlsx")));
        Assert.StartsWith("No se pudo leer", libro.Worksheet("Resumen").RowsUsed().Single(r => r.Cell(1).GetString() == "Clientes").Cell(4).GetString());
    }

    [Fact]
    public async Task Sin_la_base_de_antes_o_con_la_misma_de_ahora_no_hace_nada_y_sale_con_1()
    {
        PrepararLasDos();
        var errores = new StringWriter();

        Assert.Equal(1, await RescateDeLaBase.CorrerAsync(CadenaAhora, [], TextWriter.Null, errores));
        Assert.Contains("Uso:", errores.ToString());
        Assert.Equal(1, await RescateDeLaBase.CorrerAsync(CadenaAhora, [Path.Combine(_carpeta, "no-esta")], TextWriter.Null, errores));
        Assert.Equal(1, await RescateDeLaBase.CorrerAsync(CadenaAhora, [Ahora], TextWriter.Null, errores));
        Assert.Contains("la misma que la de ahora", errores.ToString());
        Assert.False(Directory.Exists(Salida));
        Assert.Empty(Directory.GetFiles(_carpeta, "*.xlsx", SearchOption.AllDirectories));
    }

    /// <summary>Con el programa del servicio de verdad, como lo corre el dueño: <c>PapeleriaPos.Servicio.exe rescatar &lt;carpeta&gt;</c>.</summary>
    [Fact]
    public async Task El_programa_del_servicio_lo_hace_con_rescatar()
    {
        PrepararLasDos();

        var corrida = await ProgramaDelServicio.CorrerAsync(_carpeta, [RescateDeLaBase.Verbo, CarpetaDeAntes]);

        Assert.True(corrida.Codigo == 0, corrida.Todo);
        Assert.Contains("Ventas 2 nuevos y 1 cambiados", corrida.Salida);
        // Sin --salida, el Excel queda junto a la base de antes.
        Assert.Single(Directory.GetFiles(CarpetaDeAntes, "rescate-*.xlsx"));
    }
}
