using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Datos;
using PapeleriaPos.Nucleo.Catalogo;
using static PapeleriaPos.Datos.BandejaDelCentral;

namespace PapeleriaPos.Pruebas.Datos;

/// <summary>
/// La subida completa, el hueco y el eco (revisión del #287). Lo marcado se manda solo con la marca positiva de que el central ya
/// tiene todo en esta época; sin ella (la primera vez, después de apagarla o en otra época) primero se sube todo. Lo que se aplica del
/// central no se marca.
/// </summary>
public partial class BandejaDelCentralTests
{
    private async Task ConSucursalAsync()
    {
        await using var db = _base.Contexto();
        await IdentidadDeLaInstalacion.FijarAsync(db, _catalogo.Matriz.Id);
        await db.SaveChangesAsync();
    }

    private async Task<(QueSeEnvia Que, string? PorQue)> QueSeEnviaAsync(bool modoPrueba = false)
    {
        await using var db = _base.Contexto();
        return await BandejaDelCentral.QueSeEnviaAsync(db, modoPrueba);
    }

    private async Task<(int Puestos, int Quitados)> EncenderLaAsync()
    {
        await using var db = _base.Contexto();
        return await BandejaDelCentral.EncenderAsync(db);
    }

    [Fact]
    public async Task Se_niega_por_omision_en_el_modo_de_prueba_apagada_y_sin_la_subida_completa()
    {
        await ConSucursalAsync();
        Assert.Equal(QueSeEnvia.Nada, (await QueSeEnviaAsync()).Que);
        await EncenderLaAsync();
        // Encendida por primera vez: el central no tiene nada.
        var (que, porQue) = await QueSeEnviaAsync();
        Assert.Equal(QueSeEnvia.SubirTodo, que);
        Assert.Contains("primero se sube todo", porQue);
        Assert.Equal(QueSeEnvia.Nada, (await QueSeEnviaAsync(modoPrueba: true)).Que);
    }

    [Fact]
    public async Task La_subida_completa_marca_todo_en_una_epoca_nueva_y_queda_cuando_el_central_llega_a_su_ultimo_cambio()
    {
        await ConSucursalAsync();
        await EncenderLaAsync();
        Guid antes;
        await using (var db = _base.Contexto())
        {
            antes = (await IdentidadDeLaInstalacion.EpocaAsync(db))!.Value;
            db.Marcas.Add(new Marca { Nombre = "Pelikan" });
            await db.SaveChangesAsync();
        }

        Guid epoca;
        long hasta;
        await using (var db = _base.Contexto())
        {
            (epoca, hasta) = await BandejaDelCentral.EmpezarSubidaCompletaAsync(db);
            Assert.NotEqual(antes, epoca);
            Assert.Equal(epoca, await IdentidadDeLaInstalacion.EpocaAsync(db));
            // Cada fila de cada tabla que viaja, una vez, y nada más.
            var esperadas = 0L;
            foreach (var entidad in db.Model.GetEntityTypes().Where(e => LoQueSubeAlCentral.Viaja(e.ClrType)))
            {
                var contar = $"SELECT count(*) AS \"Value\" FROM \"{entidad.GetTableName()}\"";
                esperadas += await db.Database.SqlQueryRaw<long>(contar).SingleAsync();
            }
            Assert.True(esperadas > 0);
            Assert.Equal(esperadas, await db.PorSubir.CountAsync());
            Assert.Equal(hasta, await db.PorSubir.MaxAsync(p => p.Cambio));
        }
        // En camino: se manda lo marcado, aunque todavía no está completa.
        Assert.Equal(QueSeEnvia.LoMarcado, (await QueSeEnviaAsync()).Que);
        await using (var db = _base.Contexto())
        {
            Assert.Null(await BandejaDelCentral.SubidaCompletaAsync(db));
            Assert.False(await BandejaDelCentral.ConfirmadoAsync(db, epoca, hasta - 1));
            Assert.False(await BandejaDelCentral.ConfirmadoAsync(db, antes, hasta));
            Assert.True(await BandejaDelCentral.ConfirmadoAsync(db, epoca, hasta + 3));
            Assert.Equal(hasta + 3, await BandejaDelCentral.SubidaCompletaAsync(db));
            Assert.False(await BandejaDelCentral.ConfirmadoAsync(db, epoca, hasta + 9));
        }
        Assert.Equal(QueSeEnvia.LoMarcado, (await QueSeEnviaAsync()).Que);
    }

    /// <summary>El hueco: apagarla y volver a encenderla olvida la subida completa. Quitarlos y ponerlos para migrar, no.</summary>
    [Fact]
    public async Task Apagarla_y_encenderla_olvida_la_subida_completa_y_migrar_no()
    {
        await ConSucursalAsync();
        await EncenderLaAsync();
        await SubirTodoAsync();
        await using (var db = _base.Contexto())
        {
            await BandejaDelCentral.AplicarAsync(db, encendida: false);
            await BandejaDelCentral.AplicarAsync(db, encendida: true);
        }
        Assert.Equal(QueSeEnvia.LoMarcado, (await QueSeEnviaAsync()).Que);
        // Encenderla con los disparadores puestos (cada arranque) tampoco.
        Assert.Equal((0, 0), await EncenderLaAsync());
        Assert.Equal(QueSeEnvia.LoMarcado, (await QueSeEnviaAsync()).Que);

        await using (var db = _base.Contexto())
            Assert.True((await BandejaDelCentral.ApagarAsync(db)).Quitados > 0);
        Assert.Equal(QueSeEnvia.Nada, (await QueSeEnviaAsync()).Que);
        await EncenderLaAsync();
        Assert.Equal(QueSeEnvia.SubirTodo, (await QueSeEnviaAsync()).Que);

        // Si los quitó otro (no el servicio), encenderla lo nota igual.
        await SubirTodoAsync();
        await using (var db = _base.Contexto())
            await BandejaDelCentral.AplicarAsync(db, encendida: false);
        await EncenderLaAsync();
        Assert.Equal(QueSeEnvia.SubirTodo, (await QueSeEnviaAsync()).Que);
    }

    /// <summary>Una base de otra época (un respaldo restaurado) no tiene la subida completa de la suya.</summary>
    [Fact]
    public async Task Otra_epoca_empieza_por_subir_todo()
    {
        await ConSucursalAsync();
        await EncenderLaAsync();
        await SubirTodoAsync();
        await using (var db = _base.Contexto())
        {
            await IdentidadDeLaInstalacion.NuevaEpocaAsync(db);
            await db.SaveChangesAsync();
        }
        Assert.Equal(QueSeEnvia.SubirTodo, (await QueSeEnviaAsync()).Que);
    }

    private async Task SubirTodoAsync()
    {
        await using var db = _base.Contexto();
        var (epoca, hasta) = await BandejaDelCentral.EmpezarSubidaCompletaAsync(db);
        Assert.True(await BandejaDelCentral.ConfirmadoAsync(db, epoca, hasta));
    }

    [Fact]
    public async Task Con_la_bandeja_apagada_no_se_empieza_a_subir_todo()
    {
        await ConSucursalAsync();
        await using var db = _base.Contexto();
        await Assert.ThrowsAsync<InvalidOperationException>(() => BandejaDelCentral.EmpezarSubidaCompletaAsync(db));
    }

    /// <summary>El eco: lo que se aplica del central no se marca, y lo de después sí. Si falla, no queda nada a medias.</summary>
    [Fact]
    public async Task Lo_que_se_aplica_del_central_no_se_marca()
    {
        await EncenderLaAsync();
        var delCentral = new Marca { Nombre = "Del central" };
        await using (var db = _base.Contexto())
        {
            await BandejaDelCentral.SinMarcarAsync(db, async () =>
            {
                db.Marcas.Add(delCentral);
                await db.SaveChangesAsync();
            });
            await Assert.ThrowsAsync<InvalidOperationException>(() => BandejaDelCentral.SinMarcarAsync(db, async () =>
            {
                db.Marcas.Add(new Marca { Nombre = "A medias" });
                await db.SaveChangesAsync();
                throw new InvalidOperationException("se cortó");
            }));
        }
        await using (var db = _base.Contexto())
        {
            Assert.Empty(await MarcasAsync());
            Assert.True(await db.Marcas.AnyAsync(m => m.Id == delCentral.Id));
            Assert.False(await db.Marcas.AnyAsync(m => m.Nombre == "A medias"));
            Assert.False(await db.Secuencias.AnyAsync(s => s.Nombre == SinMarcar));
            db.Marcas.Add(new Marca { Nombre = "De la tienda" });
            await db.SaveChangesAsync();
        }
        Assert.Single(await MarcasAsync());
    }

    /// <summary>
    /// Solo deja de marcar lo que aplica quien recibe: lo que escribe la tienda a la vez espera el candado de SQLite y se marca.
    /// </summary>
    [Fact]
    public async Task Lo_que_escribe_la_tienda_mientras_se_aplica_lo_del_central_si_se_marca()
    {
        var ruta = Path.Combine(Path.GetTempPath(), $"eco-{Guid.NewGuid():N}.db");
        var cadena = $"Data Source={ruta}";
        try
        {
            await using (var db = new PosDbContext(BaseDeDatos.Opciones(cadena)))
            {
                await BaseDeDatos.PrepararAsync(db);
                await BandejaDelCentral.EncenderAsync(db);
            }
            var tienda = new Marca { Nombre = "De la tienda" };
            var aplicando = new TaskCompletionSource();
            Task? escribe = null;
            await using (var recibe = new PosDbContext(BaseDeDatos.Opciones(cadena)))
                await BandejaDelCentral.SinMarcarAsync(recibe, async () =>
                {
                    recibe.Marcas.Add(new Marca { Nombre = "Del central" });
                    await recibe.SaveChangesAsync();
                    escribe = Task.Run(async () =>
                    {
                        await using var db = new PosDbContext(BaseDeDatos.Opciones(cadena));
                        aplicando.SetResult();
                        db.Marcas.Add(tienda);
                        await db.SaveChangesAsync();
                    });
                    await aplicando.Task;
                    await Task.Delay(300);
                    Assert.False(escribe.IsCompleted);
                });
            await escribe!;

            await using var lectura = new PosDbContext(BaseDeDatos.Opciones(cadena));
            var marcadas = await lectura.PorSubir.Where(p => p.Tabla == "Marcas").Select(p => p.Llave).ToListAsync();
            Assert.Equal([Llave(tienda.Id)], marcadas);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            ArchivosDePrueba.BorrarBase(ruta);
        }
    }

    /// <summary>
    /// Si lo que se aplica del central confirma la transacción, la fila del eco se habría confirmado con ella: se quita igual y truena
    /// (revisión del #296).
    /// </summary>
    [Fact]
    public async Task Si_lo_que_se_aplica_confirma_la_transaccion_la_fila_del_eco_no_se_queda()
    {
        await EncenderLaAsync();
        await using (var db = _base.Contexto())
        {
            // La de quien llama (con una propia, confirmarla dos veces ya truena sola).
            await using var deQuienLlama = await db.Database.BeginTransactionAsync();
            await Assert.ThrowsAsync<InvalidOperationException>(() => BandejaDelCentral.SinMarcarAsync(db, async () =>
            {
                db.Marcas.Add(new Marca { Nombre = "Del central" });
                await db.SaveChangesAsync();
                await deQuienLlama.CommitAsync();
            }));
        }
        await using (var db = _base.Contexto())
        {
            Assert.False(await db.Secuencias.AnyAsync(s => s.Nombre == SinMarcar));
            db.Marcas.Add(new Marca { Nombre = "De la tienda" });
            await db.SaveChangesAsync();
        }
        Assert.Single(await MarcasAsync());
    }

    /// <summary>Una fila del eco que se quedó confirmada la quita EncenderAsync, y como nada se marcaba, pide subir todo.</summary>
    [Fact]
    public async Task Encenderla_quita_la_fila_del_eco_que_se_quedo_y_olvida_la_subida_completa()
    {
        await ConSucursalAsync();
        await EncenderLaAsync();
        await SubirTodoAsync();
        await using (var db = _base.Contexto())
            await db.Database.ExecuteSqlRawAsync($"INSERT INTO \"Secuencias\" (\"Nombre\", \"Valor\") VALUES ('{SinMarcar}', 0)");

        await EncenderLaAsync();

        await using (var db = _base.Contexto())
            Assert.False(await db.Secuencias.AnyAsync(s => s.Nombre == SinMarcar));
        Assert.Equal(QueSeEnvia.SubirTodo, (await QueSeEnviaAsync()).Que);
    }

    /// <summary>Empezar la subida completa no guarda lo que el contexto tenga pendiente (revisión del #296).</summary>
    [Fact]
    public async Task Empezar_la_subida_completa_no_guarda_lo_pendiente_del_contexto()
    {
        await ConSucursalAsync();
        await EncenderLaAsync();
        await using (var db = _base.Contexto())
        {
            db.Marcas.Add(new Marca { Nombre = "Pendiente" });
            await BandejaDelCentral.EmpezarSubidaCompletaAsync(db);
        }
        await using (var db = _base.Contexto())
            Assert.False(await db.Marcas.AnyAsync(m => m.Nombre == "Pendiente"));
    }
}
