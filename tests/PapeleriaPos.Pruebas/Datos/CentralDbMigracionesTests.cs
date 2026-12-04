using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using PapeleriaPos.Datos.Central;
using PapeleriaPos.Pruebas.Servicio;

namespace PapeleriaPos.Pruebas.Datos;

/// <summary>
/// Las migraciones de <c>central.db</c> con un central que ya trabajaba: lo que tenía antes de una migración nueva sigue igual
/// después. La del paso 6b (docs/propuestas/central-cuadre.md) solo agrega la tabla de los cuadres.
/// </summary>
public sealed class CentralDbMigracionesTests : IDisposable
{
    private const string Inicial = "CentralInicial";

    private readonly string _carpeta = Path.Combine(Path.GetTempPath(), $"pos-central-migra-{Guid.NewGuid():N}");

    public CentralDbMigracionesTests() => Directory.CreateDirectory(_carpeta);

    public void Dispose() => ArchivosDePrueba.BorrarCarpeta(_carpeta);

    /// <summary>Las tablas de central.db (sin las que EF lleva para migrar: su historial y su candado) con todas sus filas, como texto.</summary>
    private async Task<SortedDictionary<string, List<string>>> TodoAsync()
    {
        await using var conexion = new SqliteConnection($"Data Source={Path.Combine(_carpeta, CentralDbContext.Archivo)};Pooling=False");
        await conexion.OpenAsync();
        var tablas = new List<string>();
        await using (var cuales = conexion.CreateCommand())
        {
            cuales.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%' AND substr(name, 1, 4) <> '__EF'";
            await using var lector = await cuales.ExecuteReaderAsync();
            while (await lector.ReadAsync())
                tablas.Add(lector.GetString(0));
        }
        var todo = new SortedDictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var tabla in tablas)
        {
            await using var filas = conexion.CreateCommand();
            filas.CommandText = $"SELECT * FROM \"{tabla}\" ORDER BY 1";
            await using var lector = await filas.ExecuteReaderAsync();
            var columnas = Enumerable.Range(0, lector.FieldCount).ToList();
            todo[tabla] = [];
            while (await lector.ReadAsync())
                todo[tabla].Add(string.Join(" | ", columnas.Select(i => $"{lector.GetName(i)}={(lector.IsDBNull(i) ? "nulo" : lector.GetValue(i))}")));
        }
        return todo;
    }

    [Fact]
    public async Task Un_central_de_antes_del_cuadre_con_sucursales_enlazadas_pasa_a_la_nueva_sin_perder_nada()
    {
        // Un central.db como el del paso 5: solo con su primera migración.
        await using (var db = new CentralDbContext(CentralDbContext.Opciones(_carpeta)))
        {
            await db.GetService<IMigrator>().MigrateAsync(Inicial);
            Assert.EndsWith(Inicial, Assert.Single(await db.Database.GetAppliedMigrationsAsync()), StringComparison.Ordinal);
            Assert.True((await db.Database.GetPendingMigrationsAsync()).Any(), "Ya no hay una migración después de la inicial: esta prueba no prueba nada.");
        }
        Assert.DoesNotContain("Cuadres", (await TodoAsync()).Keys);

        // Con lo que un central que ya trabajó tiene: dos sucursales enlazadas con su llave, un código sin usar, una época apartada,
        // avisos (uno vigente y uno resuelto) y una fila quitada por un choque.
        var reloj = RelojDePrueba.AlMediodia();
        var enlace = new EnlaceDeSucursales(_carpeta, reloj);
        var (matriz, sucursal2, epoca) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var llaveDeMatriz = Assert.IsType<ResultadoDelEnlace.Enlazada>(
            await enlace.EnlazarAsync((await enlace.GenerarCodigoAsync()).Codigo, matriz, "Matriz")).Llave;
        var llaveDeLaOtra = Assert.IsType<ResultadoDelEnlace.Enlazada>(
            await enlace.EnlazarAsync((await enlace.GenerarCodigoAsync()).Codigo, sucursal2, "Sucursal 2")).Llave;
        await enlace.GenerarCodigoAsync();
        await using (var db = new CentralDbContext(CentralDbContext.Opciones(_carpeta)))
        {
            var enlazada = await db.Sucursales.SingleAsync(s => s.Id == matriz);
            (enlazada.Epoca, enlazada.EpocaDesdeUtc, enlazada.UltimoLoteUtc) = (epoca, reloj.AhoraUtc, reloj.AhoraUtc);
            (enlazada.EsperaDesdeUtc, enlazada.EsperaMotivo, enlazada.EsperaLote, enlazada.EsperaHuella) = (reloj.AhoraUtc, "un motivo", "un lote", "una huella");
            db.EpocasApartadas.Add(new EpocaApartada { Epoca = Guid.NewGuid(), SucursalId = matriz, ApartadaUtc = reloj.AhoraUtc, Carpeta = "apartadas/una" });
            db.Avisos.Add(new AvisoDelCentral
            {
                SucursalId = matriz, FechaUtc = reloj.AhoraUtc, UltimaUtc = reloj.AhoraUtc, Texto = "Un aviso que sigue", Motivo = MotivosDeAviso.ReplicaDanada, Veces = 3,
            });
            db.Avisos.Add(new AvisoDelCentral { FechaUtc = reloj.AhoraUtc, UltimaUtc = reloj.AhoraUtc, Texto = "Uno ya resuelto", ResueltoUtc = reloj.AhoraUtc });
            db.FilasQuitadas.Add(new FilaQuitadaPorChoque { SucursalId = sucursal2, Epoca = epoca, Tabla = "Marcas", FechaUtc = reloj.AhoraUtc, Llave = "[\"una\"]" });
            await db.SaveChangesAsync();
        }
        var antes = await TodoAsync();
        Assert.All(antes.Values, filas => Assert.NotEmpty(filas));
        Assert.Equal(2, antes["Sucursales"].Count);

        // Lo que hace el central al arrancar con el programa nuevo.
        await CentralDbContext.PrepararAsync(_carpeta);

        // Todo lo que había sigue igual, fila por fila; lo único nuevo es la tabla de los cuadres, vacía.
        var despues = await TodoAsync();
        Assert.Empty(despues["Cuadres"]);
        Assert.Equal(antes.Keys.Append("Cuadres").Order(StringComparer.Ordinal), despues.Keys);
        foreach (var (tabla, filas) in antes)
            Assert.Equal(filas, despues[tabla]);
        // Las llaves de las dos sucursales siguen sirviendo, y ya se puede guardar un cuadre.
        Assert.Equal(matriz, await enlace.SucursalDeLaLlaveAsync(llaveDeMatriz));
        Assert.Equal(sucursal2, await enlace.SucursalDeLaLlaveAsync(llaveDeLaOtra));
        await using (var db = new CentralDbContext(CentralDbContext.Opciones(_carpeta)))
        {
            Assert.Empty(await db.Database.GetPendingMigrationsAsync());
            db.Cuadres.Add(new CuadreDeSucursal { SucursalId = matriz, Epoca = epoca, Hasta = 7, FechaUtc = reloj.AhoraUtc, Resultado = "cuadra" });
            await db.SaveChangesAsync();
        }
        Assert.Single((await TodoAsync())["Cuadres"]);
    }
}
