using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using PapeleriaPos.Datos;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Configuracion;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Control;
using PapeleriaPos.Nucleo.Usuarios;

namespace PapeleriaPos.Pruebas.Datos;

/// <summary>
/// Quién es esta instalación (el servidor central, paso 1, 2026-11-30): una sola fila con su sucursal y su época. La migración la pone
/// en las bases que ya tenían tienda, la tienda nueva al crearse, y los lugares que tomaban «la primera sucursal» la usan.
/// </summary>
public sealed class IdentidadDeLaInstalacionTests
{
    private const string Anterior = "20261130145335_PrecioCambiadoDeImpresiones";
    private const string Fecha = "'2026-11-01 12:00:00'";

    private static string Id() => Guid.NewGuid().ToString().ToUpperInvariant();

    private static async Task SucursalAsync(PosDbContext db, string id, string clave, string nombre) =>
        await db.Database.ExecuteSqlRawAsync(
            $"INSERT INTO Sucursales (Id, Clave, Nombre, Activa, Version, ModificadoUtc) VALUES ({{0}}, {{1}}, {{2}}, 1, 1, {Fecha})", id, clave, nombre);

    private static async Task CajaAsync(PosDbContext db, string sucursal, string serie, bool principal, bool activa = true) =>
        await db.Database.ExecuteSqlRawAsync(
            $"INSERT INTO Cajas (Id, SucursalId, Nombre, Serie, EsPrincipal, Activa, Version, ModificadoUtc) VALUES ({{0}}, {{1}}, 'Caja', {{2}}, {{3}}, {{4}}, 1, {Fecha})",
            Id(), sucursal, serie, principal ? 1 : 0, activa ? 1 : 0);

    /// <summary>Una base en la migración de antes, con lo que deje <paramref name="llenar"/>; después, migrada hasta hoy.</summary>
    private static async Task<(SqliteConnection Conexion, PosDbContext Db)> MigradaAsync(Func<PosDbContext, Task> llenar)
    {
        var conexion = new SqliteConnection("Data Source=:memory:");
        await conexion.OpenAsync();
        var db = new PosDbContext(new DbContextOptionsBuilder<PosDbContext>().UseSqlite(conexion).Options);
        var migrador = db.GetService<IMigrator>();
        await migrador.MigrateAsync(Anterior);
        await llenar(db);
        await migrador.MigrateAsync();
        return (conexion, db);
    }

    // ── La migración ─────────────────────────────────────────────────────────

    [Fact]
    public async Task Al_migrar_es_la_sucursal_de_su_caja_principal_aunque_no_sea_la_M()
    {
        var (matriz, sucursal2) = (Id(), Id());
        var (conexion, db) = await MigradaAsync(async db =>
        {
            await SucursalAsync(db, matriz, "M", "Matriz");
            await SucursalAsync(db, sucursal2, "S2", "Centro");
            await CajaAsync(db, matriz, "B", principal: false);
            await CajaAsync(db, sucursal2, "", principal: true);
        });
        await using (conexion)
        await using (db)
        {
            var fila = await db.Instalacion.AsNoTracking().SingleAsync();
            Assert.Equal((EstaInstalacion.Unica, Guid.Parse(sucursal2)), (fila.Id, fila.SucursalId));
            Assert.NotEqual(Guid.Empty, fila.Epoca);
            // Como guarda los GUID el POS: en mayúsculas, con guiones, y de la versión 4.
            var texto = (string)(await db.Database.SqlQueryRaw<string>("SELECT \"Epoca\" AS \"Value\" FROM \"Instalacion\"").SingleAsync());
            Assert.Equal(fila.Epoca.ToString().ToUpperInvariant(), texto);
            Assert.Equal(4, fila.Epoca.Version);
            Assert.Equal(Guid.Parse(sucursal2), await IdentidadDeLaInstalacion.SucursalAsync(db));
        }
    }

    [Fact]
    public async Task Al_migrar_sin_caja_principal_activa_es_la_M_y_si_no_la_primera_por_nombre()
    {
        var (matriz, otra) = (Id(), Id());
        var (conexion, db) = await MigradaAsync(async db =>
        {
            await SucursalAsync(db, otra, "A", "Aaa");
            await SucursalAsync(db, matriz, "M", "Zócalo");
            await CajaAsync(db, otra, "", principal: true, activa: false);
        });
        await using (conexion)
        await using (db)
            Assert.Equal(Guid.Parse(matriz), (await db.Instalacion.SingleAsync()).SucursalId);

        var (z, b) = (Id(), Id());
        (conexion, db) = await MigradaAsync(async db =>
        {
            await SucursalAsync(db, z, "Z", "Zapata");
            await SucursalAsync(db, b, "B", "Bosques");
        });
        await using (conexion)
        await using (db)
            Assert.Equal(Guid.Parse(b), (await db.Instalacion.SingleAsync()).SucursalId);
    }

    [Fact]
    public async Task Al_migrar_una_base_sin_tienda_queda_sin_fila_hasta_que_se_crea()
    {
        var (conexion, db) = await MigradaAsync(_ => Task.CompletedTask);
        await using (conexion)
        await using (db)
        {
            Assert.False(await db.Instalacion.AnyAsync());
            Assert.Null(await IdentidadDeLaInstalacion.SucursalAsync(db));
            Assert.Null(await IdentidadDeLaInstalacion.EpocaAsync(db));

            var creada = await new RegistroTiendaNueva(db).CrearAsync(new SolicitudTiendaNueva("Sucursal 2", ["PAPELERÍA"], [], "Dueño de prueba", "dueno",
                "3333", "Caja 1", "", "PC-PRINCIPAL"));
            var fila = await db.Instalacion.AsNoTracking().SingleAsync();
            Assert.Equal(creada.Sucursal.Id, fila.SucursalId);
            Assert.NotNull(await IdentidadDeLaInstalacion.EpocaAsync(db));
        }
    }

    // ── La fila ──────────────────────────────────────────────────────────────

    [Fact]
    public async Task La_base_no_deja_guardar_otra_fila()
    {
        await using var b = await BaseEnMemoria.CrearAsync();
        var (m, s2) = (new Sucursal { Clave = "M", Nombre = "Matriz" }, new Sucursal { Clave = "S2", Nombre = "Centro" });
        await using (var db = b.Contexto())
        {
            db.Sucursales.AddRange(m, s2);
            await IdentidadDeLaInstalacion.FijarAsync(db, s2.Id);
            await db.SaveChangesAsync();
        }
        await using (var db = b.Contexto())
        {
            db.Instalacion.Add(new EstaInstalacion { Id = 2, SucursalId = m.Id });
            var ex = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            Assert.Contains("CK_Instalacion_Unica", ex.InnerException!.Message);
        }
        await using (var db = b.Contexto())
        {
            // Fijarla otra vez no la cambia: ya decía de qué sucursal es.
            await IdentidadDeLaInstalacion.FijarAsync(db, m.Id);
            await db.SaveChangesAsync();
            Assert.Equal(s2.Id, await IdentidadDeLaInstalacion.SucursalAsync(db));
            Assert.Equal(1, await db.Instalacion.CountAsync());
        }
    }

    [Fact]
    public async Task Sin_la_fila_solo_se_sabe_con_una_sola_sucursal()
    {
        await using var b = await BaseEnMemoria.CrearAsync();
        var una = new Sucursal { Clave = "M", Nombre = "Matriz" };
        await using (var db = b.Contexto())
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => IdentidadDeLaInstalacion.SucursalRequeridaAsync(db));
            db.Sucursales.Add(una);
            await db.SaveChangesAsync();
            Assert.Equal(una.Id, await IdentidadDeLaInstalacion.SucursalRequeridaAsync(db));
        }
        var otra = new Sucursal { Clave = "A", Nombre = "Aaa" };
        await using (var db = b.Contexto())
        {
            db.Sucursales.Add(otra);
            await db.SaveChangesAsync();
            // Con dos y sin la fila, no se adivina.
            Assert.Null(await IdentidadDeLaInstalacion.SucursalAsync(db));
            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => IdentidadDeLaInstalacion.SucursalRequeridaAsync(db));
            Assert.Equal(IdentidadDeLaInstalacion.SinSucursal, ex.Message);
        }
    }

    [Fact]
    public async Task Otra_epoca_cambia_la_epoca_y_conserva_la_sucursal()
    {
        await using var b = await BaseEnMemoria.CrearAsync();
        var m = new Sucursal { Clave = "M", Nombre = "Matriz" };
        Guid antes;
        await using (var db = b.Contexto())
        {
            db.Sucursales.Add(m);
            await IdentidadDeLaInstalacion.FijarAsync(db, m.Id);
            await db.SaveChangesAsync();
            antes = (await IdentidadDeLaInstalacion.EpocaAsync(db))!.Value;
        }
        b.Reloj.Ahora += TimeSpan.FromDays(3);
        await using (var db = b.Contexto())
        {
            await IdentidadDeLaInstalacion.NuevaEpocaAsync(db);
            await db.SaveChangesAsync();
        }
        await using (var db = b.Contexto())
        {
            var fila = await db.Instalacion.AsNoTracking().SingleAsync();
            Assert.NotEqual(antes, fila.Epoca);
            Assert.Equal(m.Id, fila.SucursalId);
            Assert.Equal(b.Reloj.GetUtcNow().UtcDateTime, fila.EpocaDesdeUtc);
        }
    }

    // ── Los lugares que tomaban «la primera sucursal» ────────────────────────

    /// <summary>
    /// El dueño (de todas las sucursales) que se bloquea por PIN malos: el renglón va a la sucursal de esta instalación. Antes iba a la
    /// primera que diera la base, aquí la «Aaa», que no es esta.
    /// </summary>
    [Fact]
    public async Task El_bloqueo_del_dueno_se_anota_en_la_sucursal_de_esta_instalacion()
    {
        await using var b = await BaseEnMemoria.CrearAsync();
        var (otra, esta) = (new Sucursal { Clave = "A", Nombre = "Aaa" }, new Sucursal { Clave = "S2", Nombre = "Centro" });
        var dueno = new Usuario { Nombre = "Dueño de prueba", NombreUsuario = "dueno", Rol = Rol.Dueno, SucursalId = null };
        dueno.EstablecerPin("3333");
        await using (var db = b.Contexto())
        {
            db.Sucursales.AddRange(otra, esta);
            db.Usuarios.Add(dueno);
            await IdentidadDeLaInstalacion.FijarAsync(db, esta.Id);
            await db.SaveChangesAsync();
        }
        await using (var db = b.Contexto())
        {
            var control = new ServicioControl(db);
            ResultadoPin? resultado = null;
            for (var i = 0; i < Usuario.IntentosPermitidos && resultado != ResultadoPin.Bloqueado; i++)
                (_, resultado) = await control.VerificarPinAsync(u => u.Id == dueno.Id, "0000");
            Assert.Equal(ResultadoPin.Bloqueado, resultado);
        }
        await using (var db = b.Contexto())
        {
            var renglon = await db.Bitacora.AsNoTracking().SingleAsync(r => r.Detalle.StartsWith("Demasiados PIN incorrectos"));
            Assert.Equal(esta.Id, renglon.SucursalId);
        }
    }
}
