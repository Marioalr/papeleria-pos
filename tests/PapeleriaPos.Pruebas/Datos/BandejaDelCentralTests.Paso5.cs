using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using PapeleriaPos.Datos;
using PapeleriaPos.Datos.Central;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Central;
using static PapeleriaPos.Datos.BandejaDelCentral;

namespace PapeleriaPos.Pruebas.Datos;

/// <summary>
/// Lo de la bandeja para el paso 5 (docs/propuestas/central-subida-y-cuadre.md, «La tienda manda»): el lote de la tienda (en orden, con sus
/// borrados, con su límite), lo que se confirma solo en su época, la subida completa que no se empieza dos veces ni se queda a medias, el
/// hueco si falta cualquier disparador, el eco dentro de la transacción de quien llama, las migraciones que escriben datos y un
/// <c>PrepararAsync</c> de verdad con una migración pendiente.
/// </summary>
public partial class BandejaDelCentralTests
{
    private async Task<(Guid Epoca, long Hasta)> SubirTodoYConfirmarAsync()
    {
        await ConSucursalAsync();
        await EncenderLaAsync();
        await using var db = _base.Contexto();
        var (epoca, hasta) = await EmpezarSubidaCompletaAsync(db);
        await LotesDeLaTienda.AlConfirmarAsync(db, epoca, hasta);
        return (epoca, hasta);
    }

    private async Task<LoteDeSubida?> ArmarAsync(int filas = ContratoDeSubida.FilasPorLote, int bytes = ContratoDeSubida.BytesPorLote)
    {
        await using var db = _base.Contexto();
        return await LotesDeLaTienda.ArmarAsync(db, filas, bytes);
    }

    [Fact]
    public async Task El_lote_de_la_tienda_va_en_orden_con_sus_borrados_y_su_limite()
    {
        var (epoca, hasta) = await SubirTodoYConfirmarAsync();
        Assert.Null(await ArmarAsync());
        var marca = new Marca { Nombre = "Para borrar" };
        await using (var db = _base.Contexto())
        {
            db.Marcas.Add(marca);
            await db.SaveChangesAsync();
            db.Marcas.Remove(marca);
            await db.SaveChangesAsync();
            await db.Database.ExecuteSqlRawAsync("UPDATE \"Departamentos\" SET \"Nombre\" = 'Escritura y dibujo'");
        }

        // De a una fila: el borrado de la marca primero (se marcó antes), con su llave; después el departamento como está ahora.
        var primero = (await ArmarAsync(filas: 1))!;
        Assert.Equal((epoca, hasta, _catalogo.Matriz.Id), (primero.Epoca, primero.Desde, primero.Sucursal));
        var borrado = Assert.Single(primero.Borrados);
        Assert.Equal("Marcas", borrado.Tabla);
        Assert.Equal([ValorDeFila.Texto(Texto(marca.Id))], borrado.Llave);
        Assert.Empty(primero.Tablas);
        Assert.Equal(await UltimaMigracionAsync(), primero.Estructura);
        await using (var db = _base.Contexto())
            await LotesDeLaTienda.AlConfirmarAsync(db, epoca, primero.Hasta);
        // Con un límite de un byte, la primera fila va sola de todos modos.
        var segundo = (await ArmarAsync(bytes: 1))!;
        Assert.Equal(primero.Hasta, segundo.Desde);
        var departamentos = Assert.Single(segundo.Tablas);
        Assert.Equal("Departamentos", departamentos.Tabla);
        Assert.Contains(ValorDeFila.Texto("Escritura y dibujo"), Assert.Single(departamentos.Filas));
        // La llave primero y solo lo que sube.
        Assert.Equal("Id", departamentos.Columnas[0]);
        Assert.All(departamentos.Columnas.Skip(1), c => Assert.True(LoQueSubeAlCentral.Sube(typeof(Departamento), c), c));
        AplicadorDeLotes.Revisar(segundo);
    }

    private async Task<string> UltimaMigracionAsync()
    {
        await using var db = _base.Contexto();
        return (await db.Database.GetAppliedMigrationsAsync()).Last();
    }

    [Fact]
    public async Task Lo_confirmado_se_borra_solo_en_su_epoca_y_lo_que_cambio_mientras_se_queda()
    {
        var (epoca, _) = await SubirTodoYConfirmarAsync();
        await using (var db = _base.Contexto())
            await db.Database.ExecuteSqlRawAsync("UPDATE \"Departamentos\" SET \"Nombre\" = 'Uno'");
        var lote = (await ArmarAsync())!;

        // Otra época (la base se restauró mientras): no borra nada.
        await using (var db = _base.Contexto())
            Assert.Equal(LotesDeLaTienda.OtraEpoca, await LotesDeLaTienda.AlConfirmarAsync(db, Guid.NewGuid(), lote.Hasta));
        Assert.Single(await MarcasAsync());

        // El departamento cambió otra vez después de armar el lote: su marca tiene un número mayor y se queda.
        await using (var db = _base.Contexto())
        {
            await db.Database.ExecuteSqlRawAsync("UPDATE \"Departamentos\" SET \"Nombre\" = 'Dos'");
            Assert.Equal(0, await LotesDeLaTienda.AlConfirmarAsync(db, epoca, lote.Hasta));
            Assert.Equal(lote.Hasta, await LotesDeLaTienda.ConfirmadoAsync(db, epoca));
            Assert.True(await LotesDeLaTienda.HayQueSubirAsync(db));
        }
        Assert.True(Assert.Single(await MarcasAsync()).Cambio > lote.Hasta);
    }

    [Fact]
    public async Task La_subida_completa_no_se_empieza_dos_veces_ni_se_queda_a_medias()
    {
        await ConSucursalAsync();
        await EncenderLaAsync();
        // Cortada a la mitad (no se confirmó la transacción): ni época nueva ni marcas.
        Guid epocaAntes;
        await using (var db = _base.Contexto())
        {
            epocaAntes = (await IdentidadDeLaInstalacion.EpocaAsync(db))!.Value;
            await using var transaccion = await db.Database.BeginTransactionAsync();
            await EmpezarSubidaCompletaAsync(db);
            await transaccion.RollbackAsync();
        }
        await using (var db = _base.Contexto())
            Assert.Equal(epocaAntes, await IdentidadDeLaInstalacion.EpocaAsync(db));
        Assert.Empty(await MarcasAsync());
        Assert.Equal(QueSeEnvia.SubirTodo, (await QueSeEnviaAsync()).Que);

        // Dos veces: la segunda devuelve la que va en camino, sin otra época.
        await using (var db = _base.Contexto())
        {
            var primera = await EmpezarSubidaCompletaAsync(db);
            Assert.Equal(primera, await EmpezarSubidaCompletaAsync(db));
            Assert.Equal(primera.Epoca, await IdentidadDeLaInstalacion.EpocaAsync(db));
        }
    }

    [Fact]
    public async Task Si_falta_cualquier_disparador_tambien_hay_que_subir_todo()
    {
        await SubirTodoYConfirmarAsync();
        Assert.Equal(QueSeEnvia.LoMarcado, (await QueSeEnviaAsync()).Que);
        await using (var db = _base.Contexto())
            await db.Database.ExecuteSqlRawAsync("DROP TRIGGER \"PorSubir_Marcas_cambio\"");

        await EncenderLaAsync();

        Assert.Equal(QueSeEnvia.SubirTodo, (await QueSeEnviaAsync()).Que);
        await using (var db = _base.Contexto())
            Assert.Equal(Disparadores(db.Model).Count, (await EnLaBaseAsync(db)).Count);
    }

    [Fact]
    public async Task Si_cambia_lo_que_sube_de_una_tabla_se_marca_completa_y_lo_de_una_que_ya_no_viaja_se_quita()
    {
        await SubirTodoYConfirmarAsync();
        Assert.Empty(await MarcasAsync());
        int departamentos;
        await using (var db = _base.Contexto())
        {
            departamentos = await db.Departamentos.CountAsync();
            // Como lo dejó una versión de antes que subía menos columnas de los departamentos: otro disparador con el mismo nombre.
            await db.Database.ExecuteSqlRawAsync("DROP TRIGGER \"PorSubir_Departamentos_cambio\"");
            await db.Database.ExecuteSqlRawAsync("CREATE TRIGGER \"PorSubir_Departamentos_cambio\" AFTER UPDATE OF \"Nombre\" ON \"Departamentos\" "
                + "BEGIN SELECT 1; END");
            // Y una marca de una tabla que no viaja (no se podría mandar: detendría la subida).
            await db.Database.ExecuteSqlRawAsync("INSERT INTO \"PorSubir\" (\"Tabla\", \"Llave\") VALUES ('EnviosAEleventa', '[\"x\"]')");
        }
        Assert.True(departamentos > 0);

        await EncenderLaAsync();

        var marcas = await MarcasAsync();
        Assert.Equal(departamentos, marcas.Count(m => m.Tabla == "Departamentos"));
        Assert.DoesNotContain(marcas, m => m.Tabla == "EnviosAEleventa");
        // No es una época nueva: sigue lo marcado.
        Assert.Equal(QueSeEnvia.LoMarcado, (await QueSeEnviaAsync()).Que);
        await using (var db = _base.Contexto())
            Assert.Equal(Disparadores(db.Model)["PorSubir_Departamentos_cambio"], (await EnLaBaseAsync(db))["PorSubir_Departamentos_cambio"]);
    }

    [Fact]
    public async Task El_eco_dentro_de_una_transaccion_de_quien_llama()
    {
        await SubirTodoYConfirmarAsync();
        var (delCentral, deLaTienda) = (new Marca { Nombre = "Del central" }, new Marca { Nombre = "De la tienda" });
        await using (var db = _base.Contexto())
        {
            await using var transaccion = await db.Database.BeginTransactionAsync();
            await SinMarcarAsync(db, async () =>
            {
                db.Marcas.Add(delCentral);
                await db.SaveChangesAsync();
            });
            // En la misma transacción, ya fuera del eco: se marca.
            db.Marcas.Add(deLaTienda);
            await db.SaveChangesAsync();
            await transaccion.CommitAsync();
        }
        Assert.Equal([Llave(deLaTienda.Id)], (await MarcasAsync()).Select(m => m.Llave));
        await using (var db = _base.Contexto())
            Assert.False(await db.Secuencias.AnyAsync(s => s.Nombre == SinMarcar));
    }

    [Fact]
    public async Task Cada_migracion_desde_la_bandeja_dice_que_tablas_escribe()
    {
        await using var db = _base.Contexto();
        var migraciones = db.Database.GetMigrations().ToList();
        var sinDecir = migraciones.Where(m => string.CompareOrdinal(m, MigracionesQueEscriben.Desde) >= 0 && !MigracionesQueEscriben.Declaradas.Contains(m)).ToList();
        Assert.True(sinDecir.Count == 0, "Cada migración nueva va en MigracionesQueEscriben, con las tablas que viajan a las que les escribe datos "
            + "(casi siempre ninguna): " + string.Join(", ", sinDecir));
        Assert.All(MigracionesQueEscriben.Declaradas, m => Assert.Contains(m, migraciones));
        var viajan = db.Model.GetEntityTypes().Where(e => LoQueSubeAlCentral.Viaja(e.ClrType)).Select(e => e.GetTableName()).ToHashSet();
        Assert.All(MigracionesQueEscriben.Declaradas.SelectMany(MigracionesQueEscriben.DeLaMigracion), t => Assert.Contains(t, viajan));
    }

    [Fact]
    public async Task Marcar_las_tablas_de_una_migracion_no_quita_los_borrados_pendientes()
    {
        await SubirTodoYConfirmarAsync();
        var borrada = new Marca { Nombre = "Borrada" };
        await using (var db = _base.Contexto())
        {
            db.Marcas.Add(borrada);
            await db.SaveChangesAsync();
            db.Marcas.Remove(borrada);
            await db.SaveChangesAsync();
            Assert.Equal(1, await MigracionesQueEscriben.MarcarTablasAsync(db, ["Marcas"]));
            // Otra vez: ya estaba todo marcado.
            Assert.Equal(0, await MigracionesQueEscriben.MarcarTablasAsync(db, ["Marcas"]));
        }
        Assert.Equal([Llave(borrada.Id), Llave(_catalogo.Bic.Id)], (await MarcasAsync()).Select(m => m.Llave));
    }

    [Fact]
    public async Task Preparar_la_base_con_una_migracion_pendiente_y_la_bandeja_puesta_no_pierde_marcas_ni_la_subida_completa()
    {
        // La base de una versión anterior (le falta la última migración), con la bandeja encendida y algo marcado.
        await SubirTodoYConfirmarAsync();
        await using (var db = _base.Contexto())
        {
            await ApagarAsync(db);
            await db.GetService<IMigrator>().MigrateAsync(db.Database.GetMigrations().ToList()[^2]);
            await AplicarAsync(db, encendida: true);
            await db.Database.ExecuteSqlRawAsync("UPDATE \"Departamentos\" SET \"Nombre\" = 'Antes de actualizar'");
            Assert.Single(await db.Database.GetPendingMigrationsAsync());
        }
        // Volver a subir todo por haberla apagado no es lo que se prueba aquí: se da por subida.
        await using (var db = _base.Contexto())
        {
            var (epoca, hasta) = await EmpezarSubidaCompletaAsync(db);
            await LotesDeLaTienda.AlConfirmarAsync(db, epoca, hasta);
            await db.Database.ExecuteSqlRawAsync("UPDATE \"Departamentos\" SET \"Nombre\" = 'Pendiente'");
        }

        await using (var db = _base.Contexto())
            await BaseDeDatos.PrepararAsync(db);

        await using (var db = _base.Contexto())
        {
            Assert.Empty(await db.Database.GetPendingMigrationsAsync());
            Assert.Equal(Disparadores(db.Model).Count, (await EnLaBaseAsync(db)).Count);
        }
        Assert.Single(await MarcasAsync());
        Assert.Equal(QueSeEnvia.LoMarcado, (await QueSeEnviaAsync()).Que);
    }
}
