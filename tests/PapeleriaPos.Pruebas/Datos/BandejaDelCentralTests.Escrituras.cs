using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Datos;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Pruebas.Instalacion;

namespace PapeleriaPos.Pruebas.Datos;

/// <summary>
/// Las formas de escribir que no son un alta, un cambio o una baja de EF (revisión del PR #269): el «agrega o cambia» de SQLite,
/// un cambio de llave, la reconstrucción de las existencias y el <c>INSERT OR REPLACE</c>, que no debe aparecer.
/// </summary>
public partial class BandejaDelCentralTests
{
    [Fact]
    public async Task Agregar_o_cambiar_con_ON_CONFLICT_marca_la_fila_con_un_numero_nuevo()
    {
        await EncenderAsync();
        await using var db = _base.Contexto();
        db.Marcas.Single().Nombre = "BIC";
        await db.SaveChangesAsync();
        var antes = (await MarcasAsync()).Single().Cambio;

        await db.Database.ExecuteSqlInterpolatedAsync(
            $"INSERT INTO \"Marcas\" (\"Id\", \"Nombre\", \"NombreNormalizado\", \"Activa\", \"ModificadoUtc\", \"Version\") VALUES ({Texto(_catalogo.Bic.Id)}, 'Bic', 'BIC', 1, '2026-11-30 00:00:00', 1) ON CONFLICT (\"Id\") DO UPDATE SET \"Nombre\" = excluded.\"Nombre\"");

        var marca = (await MarcasAsync()).Single();
        Assert.Equal(("Marcas", Llave(_catalogo.Bic.Id)), (marca.Tabla, marca.Llave));
        Assert.True(marca.Cambio > antes);
    }

    [Fact]
    public async Task Un_cambio_de_llave_sube_la_de_antes_como_borrada_y_la_nueva()
    {
        // Una marca sin productos: con ellos, la llave foránea no deja cambiarla.
        var sola = new Marca { Nombre = "Pelikan" };
        await using var db = _base.Contexto();
        db.Marcas.Add(sola);
        await db.SaveChangesAsync();
        await EncenderAsync();
        var nueva = Guid.NewGuid();

        await db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE \"Marcas\" SET \"Id\" = {Texto(nueva)} WHERE \"Id\" = {Texto(sola.Id)}");

        Assert.Equal(new[] { Llave(sola.Id), Llave(nueva) }.Order(StringComparer.Ordinal),
            (await MarcasAsync()).Where(m => m.Tabla == "Marcas").Select(m => m.Llave).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Reconstruir_las_existencias_marca_las_que_quita_y_las_que_vuelve_a_poner()
    {
        await using (var db = _base.Contexto())
        {
            // Una existencia que el kardex ya no respalda (se quita) y un movimiento que la reconstrucción vuelve a sumar.
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"INSERT INTO \"Existencias\" (\"SucursalId\", \"VarianteId\", \"Cantidad\", \"CostoCentavos\", \"Version\") VALUES ({Texto(_catalogo.Matriz.Id)}, {Texto(_catalogo.Azul.Id)}, 5000, 0, 1)");
        }
        await EncenderAsync();

        await using (var db = _base.Contexto())
            await new RegistroInventario(db).ReconstruirExistenciasAsync();

        Assert.Empty(await _base.Contexto().Existencias.ToListAsync());
        Assert.Equal([("Existencias", Llave(_catalogo.Matriz.Id, _catalogo.Azul.Id))], (await MarcasAsync()).Select(m => (m.Tabla, m.Llave)));
    }

    /// <summary>
    /// <c>INSERT OR REPLACE</c> (o <c>REPLACE INTO</c>) borra la fila que choca sin disparar su baja (SQLite solo la dispara con
    /// <c>recursive_triggers</c>): si el choque es por un índice único que no es la llave, la fila de la otra llave se perdería
    /// en el central. En lo que escribe la base del POS no se usa; para lo mismo, <c>ON CONFLICT … DO UPDATE</c>. Con las
    /// impresiones también; <c>ArchivoRecopilacion</c> no, porque escribe en su propio archivo (<c>control-print.db</c>), no en la base. Y
    /// el aplicador del central (<c>AplicadorDeLotes</c>) sí, a propósito: escribe en una réplica, que nunca lleva la bandeja
    /// (<c>CentralRecibeTests</c>), y ahí quitar la fila que choca es lo que se quiere.
    /// </summary>
    [Fact]
    public void En_lo_que_escribe_la_base_del_POS_no_hay_INSERT_OR_REPLACE()
    {
        var raiz = ServicioJsonTests.RaizDelRepositorio();
        var encontrados = new[] { "PapeleriaPos.Datos", "PapeleriaPos.Servicio", "PapeleriaPos.Herramientas", "Impresiones" }
            .SelectMany(p => Directory.EnumerateFiles(Path.Combine(raiz, "src", p), "*.cs", SearchOption.AllDirectories))
            .Where(f => !f.Split(Path.DirectorySeparatorChar).Any(d => d is "bin" or "obj" or "Migraciones"))
            .Where(f => Path.GetFileName(f) is not ("ArchivoRecopilacion.cs" or "AplicadorDeLotes.cs"))
            .SelectMany(f => File.ReadLines(f).Select((renglon, i) => (f, i, renglon)))
            .Where(x => !x.renglon.TrimStart().StartsWith("//", StringComparison.Ordinal) && Reemplazar().IsMatch(x.renglon))
            .Select(x => $"{Path.GetRelativePath(raiz, x.f)}:{x.i + 1}")
            .ToList();
        Assert.True(encontrados.Count == 0, "Con la bandeja del central, INSERT OR REPLACE pierde borrados: " + string.Join(", ", encontrados));
    }

    [GeneratedRegex(@"\bOR\s+REPLACE\b|\bREPLACE\s+INTO\b", RegexOptions.IgnoreCase)]
    private static partial Regex Reemplazar();
}
