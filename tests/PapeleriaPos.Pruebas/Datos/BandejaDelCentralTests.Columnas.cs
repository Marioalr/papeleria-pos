using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Datos;
using PapeleriaPos.Nucleo.Usuarios;

namespace PapeleriaPos.Pruebas.Datos;

/// <summary>
/// Las columnas que suben, una por una (segunda revisión del PR #269): una columna nueva en una tabla que viaja no sube sola, la
/// llave de cada tabla que viaja cabe en el JSON de la marca, y los disparadores de todas esas tablas, no solo de unas cuantas,
/// marcan el alta, el cambio y la baja.
/// </summary>
public partial class BandejaDelCentralTests
{
    [Fact]
    public async Task Cada_columna_de_lo_que_viaja_dice_si_sube_o_no()
    {
        await using var db = _base.Contexto();
        var faltan = new List<string>();
        var enLasDos = new List<string>();
        foreach (var entidad in db.Model.GetEntityTypes().Where(e => LoQueSubeAlCentral.Viaja(e.ClrType)))
        {
            var si = LoQueSubeAlCentral.SubenLasColumnas.GetValueOrDefault(entidad.ClrType) ?? [];
            var no = LoQueSubeAlCentral.NoSuben.GetValueOrDefault(entidad.ClrType) ?? [];
            foreach (var p in entidad.GetProperties().Select(p => p.Name))
            {
                if (si.Contains(p) && no.Contains(p))
                    enLasDos.Add($"{entidad.ClrType.Name}.{p}");
                else if (!si.Contains(p) && !no.Contains(p))
                    faltan.Add($"{entidad.ClrType.Name}.{p}");
            }
            // Lo listado existe, y la llave sube siempre.
            Assert.All(si, c => Assert.True(entidad.FindProperty(c) is not null, $"{entidad.ClrType.Name}.{c} ya no está en el modelo: quítala de la lista."));
            Assert.All(entidad.FindPrimaryKey()!.Properties, p => Assert.Contains(p.Name, si));
        }
        Assert.True(faltan.Count == 0, "Columnas nuevas en tablas que viajan: ¿suben al central? Van en LoQueSubeAlCentral, en SubenColumnas o en "
            + "NoSubenColumnas (con su porqué): " + string.Join(", ", faltan));
        Assert.True(enLasDos.Count == 0, "En las dos listas de LoQueSubeAlCentral: " + string.Join(", ", enLasDos));
        Assert.Empty(LoQueSubeAlCentral.SubenLasColumnas.Keys.Where(t => !LoQueSubeAlCentral.Viaja(t)).Select(t => t.Name));
    }

    [Fact]
    public void Una_columna_que_no_esta_en_la_lista_no_sube()
    {
        Assert.False(LoQueSubeAlCentral.Sube(typeof(Usuario), "UnaColumnaNueva"));
        Assert.False(LoQueSubeAlCentral.Sube(typeof(Usuario), nameof(Usuario.BloqueadoHastaUtc)));
        Assert.True(LoQueSubeAlCentral.Sube(typeof(Usuario), nameof(Usuario.Id)));
    }

    /// <summary>La marca guarda la llave con <c>json_array</c>: con un BLOB fallaría el disparador, y con él la escritura.</summary>
    [Fact]
    public async Task La_llave_de_cada_tabla_que_viaja_es_texto_o_entero()
    {
        await using var db = _base.Contexto();
        var otras = db.Model.GetEntityTypes().Where(e => LoQueSubeAlCentral.Viaja(e.ClrType))
            .SelectMany(e => e.FindPrimaryKey()!.Properties.Select(p => (Columna: $"{e.GetTableName()}.{p.GetColumnName()}", Tipo: p.GetColumnType())))
            .Where(c => c.Tipo is not ("TEXT" or "INTEGER"))
            .Select(c => $"{c.Columna} ({c.Tipo})")
            .ToList();
        Assert.True(otras.Count == 0, "Llaves que json_array no guarda como se leen: " + string.Join(", ", otras));
    }

    /// <summary>
    /// En cada tabla que viaja: una fila nueva se marca con su llave, un cambio en lo que sube la vuelve a marcar con un número mayor,
    /// y al borrarla queda marcada otra vez. Sin llaves foráneas: aquí importa el disparador, no la fila.
    /// </summary>
    [Fact]
    public async Task En_cada_tabla_que_viaja_el_alta_el_cambio_y_la_baja_se_marcan()
    {
        await EncenderAsync();
        await using var db = _base.Contexto();
        await db.Database.ExecuteSqlRawAsync("PRAGMA foreign_keys = OFF");
        var conexion = db.Database.GetDbConnection();
        var revisadas = 0;
        var mal = new List<string>();
        foreach (var entidad in db.Model.GetEntityTypes().Where(e => LoQueSubeAlCentral.Viaja(e.ClrType)))
        {
            var tabla = entidad.GetTableName()!;
            var columnas = await ColumnasAsync(conexion, tabla);
            var valores = columnas.ToDictionary(c => c.Nombre, c => Valor(c.Tipo));
            var llave = entidad.FindPrimaryKey()!.Properties.Select(p => p.GetColumnName()).ToList();
            var json = "[" + string.Join(",", llave.Select(c => valores[c] is string s ? $"\"{s}\"" : Convert.ToString(valores[c], System.Globalization.CultureInfo.InvariantCulture))) + "]";

            await Ejecutar(conexion, $"INSERT INTO \"{tabla}\" ({string.Join(", ", columnas.Select(c => $"\"{c.Nombre}\""))}) "
                + $"VALUES ({string.Join(", ", columnas.Select((_, i) => $"$v{i}"))})", columnas.Select(c => valores[c.Nombre]).ToArray());
            var alta = await CambioAsync(conexion, tabla, json);

            var cambia = entidad.GetProperties().FirstOrDefault(p => !p.IsPrimaryKey() && LoQueSubeAlCentral.Sube(entidad.ClrType, p.Name));
            long? cambio = null;
            if (cambia is not null)
            {
                var columna = columnas.Single(c => c.Nombre == cambia.GetColumnName());
                await Ejecutar(conexion, $"UPDATE \"{tabla}\" SET \"{columna.Nombre}\" = $v0 WHERE {Donde(llave)}",
                    [Valor(columna.Tipo), .. llave.Select(c => valores[c])]);
                cambio = await CambioAsync(conexion, tabla, json);
            }
            await Ejecutar(conexion, $"DELETE FROM \"{tabla}\" WHERE {Donde(llave)}", [null, .. llave.Select(c => valores[c])]);
            var baja = await CambioAsync(conexion, tabla, json);

            if (alta is null || baja is null || (cambia is not null && !(cambio > alta)) || !(baja > (cambio ?? alta)))
                mal.Add($"{tabla} (alta {alta}, cambio {cambio}, baja {baja})");
            revisadas++;
        }
        Assert.True(mal.Count == 0, "Disparadores que no marcan: " + string.Join(", ", mal));
        Assert.Equal(LoQueSubeAlCentral.Viajan.Count, revisadas);
    }

    private sealed record ColumnaSqlite(string Nombre, string Tipo);

    private static async Task<List<ColumnaSqlite>> ColumnasAsync(DbConnection conexion, string tabla)
    {
        await using var comando = conexion.CreateCommand();
        comando.CommandText = $"SELECT \"name\", \"type\" FROM pragma_table_info('{tabla}')";
        await using var lector = await comando.ExecuteReaderAsync();
        var columnas = new List<ColumnaSqlite>();
        while (await lector.ReadAsync())
            columnas.Add(new(lector.GetString(0), lector.GetString(1)));
        return columnas;
    }

    /// <summary>Un valor nuevo de ese tipo: distinto cada vez, para no chocar con un índice único.</summary>
    private static object Valor(string tipo) => tipo.ToUpperInvariant() switch
    {
        "INTEGER" => Random.Shared.NextInt64(1_000_000, long.MaxValue),
        "REAL" => Random.Shared.NextDouble() + 1,
        "BLOB" => Guid.NewGuid().ToByteArray(),
        _ => Guid.NewGuid().ToString().ToUpperInvariant(),
    };

    /// <summary>Las columnas de la llave, de <c>$v1</c> en adelante (<c>$v0</c> es el valor nuevo de un cambio).</summary>
    private static string Donde(List<string> llave) => string.Join(" AND ", llave.Select((c, i) => $"\"{c}\" = $v{i + 1}"));

    private static async Task Ejecutar(DbConnection conexion, string sql, object?[] valores)
    {
        await using var comando = conexion.CreateCommand();
        comando.CommandText = sql;
        for (var i = 0; i < valores.Length; i++)
        {
            if (valores[i] is null)
                continue;
            var p = comando.CreateParameter();
            p.ParameterName = $"$v{i}";
            p.Value = valores[i];
            comando.Parameters.Add(p);
        }
        await comando.ExecuteNonQueryAsync();
    }

    private static async Task<long?> CambioAsync(DbConnection conexion, string tabla, string llave)
    {
        await using var comando = conexion.CreateCommand();
        comando.CommandText = "SELECT \"Cambio\" FROM \"PorSubir\" WHERE \"Tabla\" = $t AND \"Llave\" = $l";
        var t = comando.CreateParameter();
        (t.ParameterName, t.Value) = ("$t", tabla);
        var l = comando.CreateParameter();
        (l.ParameterName, l.Value) = ("$l", llave);
        comando.Parameters.Add(t);
        comando.Parameters.Add(l);
        return await comando.ExecuteScalarAsync() is long cambio ? cambio : null;
    }
}
