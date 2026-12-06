using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using PapeleriaPos.Servicio.Nube;

namespace PapeleriaPos.Pruebas.Servicio.Nube;

/// <summary>Auditoría 2, D8: la copia que sale a la nube, cifrada, y el código de recuperación que la abre.</summary>
public sealed class CopiaCifradaTests : IDisposable
{
    private readonly string _carpeta = Directory.CreateTempSubdirectory("pos-cifrada-").FullName;

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        ArchivosDePrueba.BorrarCarpeta(_carpeta);
    }

    private string Ruta(string nombre) => Path.Combine(_carpeta, nombre);

    /// <summary>Una base de SQLite de verdad, con renglones repetitivos como los de una tienda.</summary>
    private string Base()
    {
        var ruta = Ruta("pos-2026-12-04-z-2105.db");
        using var conexion = new SqliteConnection($"Data Source={ruta};Pooling=False");
        conexion.Open();
        using var comando = conexion.CreateCommand();
        comando.CommandText = """
            CREATE TABLE Ventas (Id INTEGER PRIMARY KEY, Folio INTEGER, Total REAL, Detalle TEXT);
            WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT i + 1 FROM n WHERE i < 20000)
            INSERT INTO Ventas (Folio, Total, Detalle) SELECT i, i * 1.5, printf('Venta %d de prueba con su detalle', i) FROM n;
            """;
        comando.ExecuteNonQuery();
        return ruta;
    }

    [Fact]
    public void Se_cifra_comprimida_y_con_el_codigo_sale_la_misma_base_con_su_nombre()
    {
        var base_ = Base();
        var secreto = CodigoDeRecuperacion.Nuevo();
        var cifrada = Ruta("pos-2026-12-04.db.cifrado");

        var bytes = CopiaCifrada.Cifrar(base_, cifrada, secreto);

        Assert.True(bytes < new FileInfo(base_).Length / 2, $"{bytes} de {new FileInfo(base_).Length}");
        Assert.DoesNotContain("Venta 1", System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(cifrada)));
        Assert.Equal("pos-2026-12-04-z-2105.db", CopiaCifrada.NombreDeLaBase(cifrada));
        var abierta = Ruta("abierta.db");
        Assert.Equal("pos-2026-12-04-z-2105.db", CopiaCifrada.Descifrar(cifrada, abierta, secreto));
        Assert.Equal(SHA256.HashData(File.ReadAllBytes(base_)), SHA256.HashData(File.ReadAllBytes(abierta)));
        Assert.Equal(["abierta.db", Path.GetFileName(base_), "pos-2026-12-04.db.cifrado"],
            Directory.GetFiles(_carpeta).Select(a => Path.GetFileName(a)!).Order(StringComparer.Ordinal));
    }

    /// <summary>Tres trozos (algo que no se comprime): cambiar un byte, cortar el final, agregarle algo o cambiar dos trozos de lugar se nota.</summary>
    [Fact]
    public void Cambiada_cortada_alargada_o_revuelta_no_se_abre_y_no_deja_nada()
    {
        var original = Ruta("pos-2026-12-04.db");
        File.WriteAllBytes(original, RandomNumberGenerator.GetBytes(CopiaCifrada.Trozo * 2 + 1000));
        var secreto = CodigoDeRecuperacion.Nuevo();
        var cifrada = Ruta("copia.cifrado");
        CopiaCifrada.Cifrar(original, cifrada, secreto);
        var bytes = File.ReadAllBytes(cifrada);
        // El encabezado (63 bytes y el nombre) y luego los trozos: los dos primeros llenos (lo aleatorio no se comprime).
        var encabezado = 63 + "pos-2026-12-04.db".Length;
        var largo = 1 + 4 + CopiaCifrada.Trozo + 16;
        Assert.True(bytes.Length > encabezado + largo * 2);
        string Intentar(byte[] copia)
        {
            var archivo = Ruta("intento.cifrado");
            File.WriteAllBytes(archivo, copia);
            var error = Assert.Throws<CopiaCifradaException>(() => CopiaCifrada.Descifrar(archivo, Ruta("intento.db"), secreto)).Message;
            Assert.False(File.Exists(Ruta("intento.db")));
            Assert.Empty(Directory.GetFiles(_carpeta, "intento.db*"));
            return error;
        }

        var cambiada = (byte[])bytes.Clone();
        cambiada[encabezado + largo + 1000] ^= 1;
        Assert.Contains("dañada o se cambió", Intentar(cambiada));
        Assert.Contains("incompleta", Intentar(bytes[..(encabezado + largo * 2)]));
        Assert.Contains("algo de más", Intentar([.. bytes, 0, 1, 2]));
        // El trozo 1 en el lugar del 2.
        var revuelta = (byte[])bytes.Clone();
        Array.Copy(bytes, encabezado, revuelta, encabezado + largo, largo);
        Array.Copy(bytes, encabezado + largo, revuelta, encabezado, largo);
        Assert.Contains("dañada o se cambió", Intentar(revuelta));
    }

    [Fact]
    public void Con_otro_codigo_dice_que_no_es_el_de_esta_copia()
    {
        var cifrada = Ruta("copia.cifrado");
        var base_ = Base();
        CopiaCifrada.Cifrar(base_, cifrada, CodigoDeRecuperacion.Nuevo());

        var error = Assert.Throws<CopiaCifradaException>(() => CopiaCifrada.Descifrar(cifrada, Ruta("otra.db"), CodigoDeRecuperacion.Nuevo()));

        Assert.Contains("no es el de esta copia", error.Message);
        Assert.Null(CopiaCifrada.NombreDeLaBase(base_));
    }

    [Fact]
    public void El_codigo_son_8_grupos_de_6_cifras_y_uno_mal_escrito_se_nota_y_se_dice_cual()
    {
        for (var vez = 0; vez < 50; vez++)
        {
            var secreto = CodigoDeRecuperacion.Nuevo();
            var codigo = CodigoDeRecuperacion.Escribir(secreto);
            Assert.Matches(@"^\d{6}(-\d{6}){7}$", codigo);
            // Con espacios en lugar de guiones, o todo junto, también.
            Assert.True(CodigoDeRecuperacion.TryLeer(codigo.Replace('-', ' '), out var leido, out _));
            Assert.Equal(secreto, leido);
            Assert.True(CodigoDeRecuperacion.TryLeer(codigo.Replace("-", "", StringComparison.Ordinal), out leido, out _));
            Assert.Equal(secreto, leido);
            // Una cifra cambiada en el tercer grupo.
            var mal = codigo.ToCharArray();
            mal[16] = mal[16] == '9' ? '0' : (char)(mal[16] + 1);
            Assert.False(CodigoDeRecuperacion.TryLeer(new string(mal), out _, out var problema));
            Assert.StartsWith("El grupo 3", problema);
        }
        Assert.False(CodigoDeRecuperacion.TryLeer("123456-123456", out _, out var corto));
        Assert.Contains("48 cifras", corto);
        Assert.False(CodigoDeRecuperacion.TryLeer(null, out _, out _));
    }
}
