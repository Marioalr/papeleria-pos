using System.Security.Cryptography;
using ClosedXML.Excel;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Datos;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Inventario;
using PapeleriaPos.Nucleo.Telegram;
using PapeleriaPos.Nucleo.Turnos;
using PapeleriaPos.Nucleo.Usuarios;
using PapeleriaPos.Pruebas.Datos;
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

    private static PosDbContext Contexto(string archivo) =>
        new(new DbContextOptionsBuilder<PosDbContext>().UseSqlite($"Data Source={archivo};Pooling=False").Options);

    /// <summary>Los valores de una columna, leídos de la base (para buscarlos en el Excel).</summary>
    private static List<string> Valores(string archivo, string sql)
    {
        using var conexion = new SqliteConnection($"Data Source={archivo};Pooling=False;Mode=ReadOnly");
        conexion.Open();
        using var comando = conexion.CreateCommand();
        comando.CommandText = sql;
        using var lector = comando.ExecuteReader();
        var valores = new List<string>();
        while (lector.Read())
            valores.Add(lector.GetString(0));
        return valores;
    }

    /// <summary>
    /// Revisión del #356, C1: con las tablas de verdad (las dos bases hechas por las migraciones), un usuario al que le cambiaron el PIN,
    /// una caja dada de alta y un código para ligar Telegram. El Excel dice que el PIN cambió y que hay una llave, sin escribir ninguna;
    /// y se comparan todas las tablas, también las de llave compuesta (Existencias).
    /// </summary>
    [Fact]
    public async Task Con_las_tablas_de_verdad_el_excel_no_lleva_el_pin_ni_la_llave_de_una_caja_y_compara_todas()
    {
        var catalogo = new CatalogoMinimo();
        var usuaria = new Usuario { Nombre = "Usuaria de prueba", NombreUsuario = "usuaria", Rol = Rol.Dueno };
        usuaria.EstablecerPin("482193");
        var primera = new Caja { SucursalId = catalogo.Matriz.Id, Nombre = "Caja 1", Serie = "A" };
        primera.DarDeAlta("PC-UNO", DateTime.UtcNow, TipoEquipo.Caja);
        Directory.CreateDirectory(CarpetaDeAntes);
        await using (var db = Contexto(Antes))
        {
            await BaseDeDatos.PrepararAsync(db);
            catalogo.Agregar(db);
            db.AddRange(usuaria, primera,
                new Existencia { SucursalId = catalogo.Matriz.Id, VarianteId = catalogo.Azul.Id, Cantidad = Cantidad.Piezas(10), CostoCentavos = 10_000 });
            await db.SaveChangesAsync();
        }
        // El respaldo que se restauró: la base hasta aquí.
        SqliteConnection.ClearAllPools();
        File.Copy(Antes, Ahora);
        // Lo que se hizo después en la de antes: otro PIN y un intento fallido, otra caja, el inventario y un código de Telegram.
        await using (var db = Contexto(Antes))
        {
            var u = await db.Usuarios.SingleAsync(x => x.Id == usuaria.Id);
            u.EstablecerPin("907153");
            u.VerificarPin("000000", DateTime.UtcNow);
            var segunda = new Caja { SucursalId = catalogo.Matriz.Id, Nombre = "Caja 2", Serie = "B" };
            segunda.DarDeAlta("PC-DOS", DateTime.UtcNow, TipoEquipo.Caja);
            db.Add(segunda);
            (await db.Existencias.SingleAsync()).Cantidad = Cantidad.Piezas(7);
            db.Add(new CodigoVinculacion { UsuarioId = u.Id, Codigo = "736251", VenceUtc = DateTime.UtcNow.AddMinutes(10) });
            await db.SaveChangesAsync();
        }
        SqliteConnection.ClearAllPools();
        var secretos = Valores(Antes, "SELECT PinHash FROM Usuarios UNION SELECT LlaveHuella FROM Cajas WHERE LlaveHuella IS NOT NULL")
            .Concat(Valores(Ahora, "SELECT PinHash FROM Usuarios UNION SELECT LlaveHuella FROM Cajas WHERE LlaveHuella IS NOT NULL"))
            .Append("736251").Distinct().ToList();
        Assert.Equal(5, secretos.Count);
        var (salida, errores) = (new StringWriter(), new StringWriter());

        var codigo = await RescateDeLaBase.CorrerAsync(CadenaAhora, [CarpetaDeAntes, "--salida", Salida], salida, errores);

        Assert.True(codigo == 0, $"{salida}\n{errores}");
        using var libro = new XLWorkbook(Assert.Single(Directory.GetFiles(Salida, "rescate-*.xlsx")));
        // Todas las tablas se compararon: ninguna sin leer ni sin llave.
        var resumen = libro.Worksheet("Resumen").RowsUsed().Where(r => r.RowNumber() >= 7).ToList();
        Assert.True(resumen.Count > 100, $"{resumen.Count} tablas");
        Assert.Empty(resumen.Where(r => r.Cell(4).GetString() != "").Select(r => $"{r.Cell(1).GetString()}: {r.Cell(4).GetString()}"));
        // Ningún secreto, en ninguna celda.
        var celdas = libro.Worksheets.SelectMany(h => h.CellsUsed()).Select(c => c.GetString()).ToList();
        Assert.DoesNotContain(secretos, s => celdas.Any(c => c.Contains(s, StringComparison.Ordinal)));

        string Celda(string hoja, string columna, int renglon = 2)
        {
            var h = libro.Worksheet(hoja);
            var c = h.Row(1).CellsUsed().Single(x => x.GetString() == columna).Address.ColumnNumber;
            return h.Cell(renglon, c).GetString();
        }
        Assert.Equal(("Cambiado", ColumnasSecretas.CambioNoSeMuestra, "1"), (Celda("Usuarios", "Qué"), Celda("Usuarios", "PinHash"), Celda("Usuarios", "IntentosFallidos")));
        Assert.Equal(2, libro.Worksheet("Usuarios").RowsUsed().Count());
        Assert.Equal(("Nuevo", "Caja 2", ColumnasSecretas.NoSeMuestra), (Celda("Cajas", "Qué"), Celda("Cajas", "Nombre"), Celda("Cajas", "LlaveHuella")));
        Assert.Equal(2, libro.Worksheet("Cajas").RowsUsed().Count());
        Assert.Equal(("Nuevo", ColumnasSecretas.NoSeMuestra), (Celda("CodigosVinculacion", "Qué"), Celda("CodigosVinculacion", "Codigo")));
        Assert.Equal("Cambiado", Celda("Existencias", "Qué"));
        Assert.Contains("Usuarios 0 nuevos y 1 cambiados", salida.ToString());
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
