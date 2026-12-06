using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using PapeleriaPos.Datos;
using PapeleriaPos.Eleventa;
using PapeleriaPos.Herramientas;
using PapeleriaPos.Herramientas.Eleventa;
using PapeleriaPos.Herramientas.Ficticios;
using PapeleriaPos.Herramientas.Importacion;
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
                "333333", "Caja 1", "", "PC-PRINCIPAL"));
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

    // ── Reponerla al preparar la base (revisión del PR #265) ────────────────

    [Fact]
    public async Task Al_preparar_la_base_se_repone_la_fila_si_hay_una_sola_sucursal_y_con_varias_lo_dice()
    {
        await using var b = await BaseEnMemoria.CrearAsync();
        await using (var db = b.Contexto())
            Assert.Null(await BaseDeDatos.PrepararAsync(db)); // Sin tienda: nada que reponer ni que decir.
        var una = new Sucursal { Clave = "S2", Nombre = "Centro" };
        await using (var db = b.Contexto())
        {
            db.Sucursales.Add(una);
            await db.SaveChangesAsync();
            Assert.Null(await BaseDeDatos.PrepararAsync(db));
        }
        await using (var db = b.Contexto())
        {
            Assert.Equal(una.Id, (await db.Instalacion.AsNoTracking().SingleAsync()).SucursalId);
            Assert.NotNull(await IdentidadDeLaInstalacion.EpocaAsync(db));
            // Ya con la fila, otra sucursal no la cambia ni hay aviso.
            db.Sucursales.Add(new Sucursal { Clave = "A", Nombre = "Aaa" });
            await db.SaveChangesAsync();
            Assert.Null(await BaseDeDatos.PrepararAsync(db));
            Assert.Equal(una.Id, await IdentidadDeLaInstalacion.SucursalAsync(db));
            // Sin la fila y con dos, no se adivina: el aviso.
            await db.Instalacion.ExecuteDeleteAsync();
            Assert.Equal(IdentidadDeLaInstalacion.SinSucursal, await BaseDeDatos.PrepararAsync(db));
            Assert.False(await db.Instalacion.AnyAsync());
        }
    }

    /// <summary>
    /// Dos procesos a la vez (el servicio y una herramienta): el otro la pone entre la revisión y el guardado. Reponerla no truena: ya
    /// está, con la del otro (revisión del PR #268).
    /// </summary>
    [Fact]
    public async Task Reponer_la_fila_a_la_vez_que_otro_proceso_se_queda_con_la_suya()
    {
        await using var b = await BaseEnMemoria.CrearAsync();
        var una = new Sucursal { Clave = "M", Nombre = "Matriz" };
        await using (var db = b.Contexto())
        {
            db.Sucursales.Add(una);
            await db.SaveChangesAsync();
        }
        var delOtro = Guid.NewGuid();
        await using (var db = b.Contexto())
        {
            db.SavingChanges += (_, _) =>
            {
                using var otro = b.Contexto();
                otro.Instalacion.Add(new EstaInstalacion { SucursalId = una.Id, Epoca = delOtro });
                otro.SaveChanges();
            };
            Assert.Null(await IdentidadDeLaInstalacion.ReponerAsync(db));
            Assert.Empty(db.ChangeTracker.Entries<EstaInstalacion>());
        }
        await using (var db = b.Contexto())
            Assert.Equal(delOtro, (await db.Instalacion.AsNoTracking().SingleAsync()).Epoca);
    }

    // ── Las herramientas ─────────────────────────────────────────────────────

    /// <summary>
    /// analizar-control-print y cargar-control-print: con varias sucursales, sin --sucursal no se toma la primera; y lo que avisa preparar la
    /// base se dice.
    /// </summary>
    [Fact]
    public async Task Las_herramientas_piden_la_sucursal_si_hay_varias_y_dicen_el_aviso()
    {
        await using var b = await BaseEnMemoria.CrearAsync();
        await using var db = b.Contexto();
        Assert.Equal((null, "Esa base no tiene sucursales."), await BaseDeLasHerramientas.SucursalAsync(db, null));
        var matriz = new Sucursal { Clave = "M", Nombre = "Matriz" };
        db.Sucursales.Add(matriz);
        await db.SaveChangesAsync();
        Assert.Equal(matriz.Id, (await BaseDeLasHerramientas.SucursalAsync(db, null)).Sucursal!.Id);

        db.Sucursales.Add(new Sucursal { Clave = "A", Nombre = "Aaa" });
        await db.SaveChangesAsync();
        await db.Instalacion.ExecuteDeleteAsync();
        Assert.Equal((null, BaseDeLasHerramientas.VariasSucursales), await BaseDeLasHerramientas.SucursalAsync(db, null));
        Assert.Equal(matriz.Id, (await BaseDeLasHerramientas.SucursalAsync(db, "m")).Sucursal!.Id);
        Assert.Equal((null, "Esa base no tiene la sucursal «X»."), await BaseDeLasHerramientas.SucursalAsync(db, "X"));

        var errores = new StringWriter();
        await BaseDeLasHerramientas.PrepararAsync(db, errores);
        Assert.Equal($"Aviso: {IdentidadDeLaInstalacion.SinSucursal}", errores.ToString().Trim());
    }

    // ── Las importaciones la dejan ───────────────────────────────────────────

    [Fact]
    public async Task Los_datos_ficticios_y_la_importacion_de_eleventa_dejan_la_fila_en_la_matriz()
    {
        await using (var b = await BaseEnMemoria.CrearAsync())
        await using (var db = b.Contexto())
        {
            await GuardadoLote.GuardarAsync(GeneradorFicticios.Generar(new OpcionesFicticios { Dias = 1 }), db);
            var matriz = await db.Sucursales.SingleAsync(s => s.Clave == "M");
            Assert.Equal(matriz.Id, (await db.Instalacion.AsNoTracking().SingleAsync()).SucursalId);
        }
        await using (var b = await BaseEnMemoria.CrearAsync())
        await using (var db = b.Contexto())
        {
            await GuardadoLote.GuardarAsync(ImportadorEleventa.Importar(new DatosEleventa { Departamentos = [new(2, "Papelería", true)] }), db);
            var sucursal = await db.Sucursales.SingleAsync();
            Assert.Equal(sucursal.Id, (await db.Instalacion.AsNoTracking().SingleAsync()).SucursalId);
        }
    }

    // ── Con dos sucursales ───────────────────────────────────────────────────

    /// <summary>
    /// La lectura de eleventa con la «M» en la base y esta instalación de la sucursal 2: las existencias van a la sucursal 2. Antes tomaba
    /// la «M».
    /// </summary>
    [Fact]
    public async Task La_lectura_de_eleventa_pone_las_existencias_en_la_sucursal_de_esta_instalacion()
    {
        await using var b = await BaseEnMemoria.CrearAsync();
        // La tienda nueva es la «M»; luego se dice que esta instalación es de la sucursal 2.
        var esta = new Sucursal { Clave = "S2", Nombre = "Centro" };
        Sucursal matriz;
        await using (var db = b.Contexto())
        {
            matriz = (await new RegistroTiendaNueva(db).CrearAsync(new SolicitudTiendaNueva("Matriz", ["PAPELERÍA"], [], "Dueño de prueba", "dueno",
                "333333", "Caja 1", "", "PC-PRINCIPAL"))).Sucursal;
            db.Sucursales.Add(esta);
            await db.SaveChangesAsync();
            await db.Instalacion.ExecuteUpdateAsync(x => x.SetProperty(i => i.SucursalId, esta.Id));
        }
        await using (var db = b.Contexto())
        {
            var datos = new DatosEleventa
            {
                Departamentos = [new(2, "Papelería", true)],
                Productos = [new FilaProducto(1, "750100000001", "Pluma", 'U', 1, 10, 15, 0, 2, false)],
                Existencias = [new FilaExistencia(1, 7)],
            };
            await SincronizacionEleventa.AplicarAsync(db, datos, b.Reloj.GetUtcNow().UtcDateTime);
        }
        await using (var db = b.Contexto())
        {
            var existencia = await db.Existencias.AsNoTracking().SingleAsync();
            Assert.Equal("M", matriz.Clave);
            Assert.Equal(esta.Id, existencia.SucursalId);
            Assert.False(await db.Existencias.AnyAsync(e => e.SucursalId == matriz.Id));
        }
    }

    /// <summary>pin-usuario con el dueño (de todas las sucursales): el renglón va a la sucursal de esta instalación, no a la «M».</summary>
    [Fact]
    public async Task El_pin_del_dueno_desde_la_linea_de_comandos_se_anota_en_la_sucursal_de_esta_instalacion()
    {
        await using var b = await BaseEnMemoria.CrearAsync();
        var (matriz, esta) = (new Sucursal { Clave = "M", Nombre = "Matriz" }, new Sucursal { Clave = "S2", Nombre = "Centro" });
        var dueno = new Usuario { Nombre = "Dueño de prueba", NombreUsuario = "dueno", Rol = Rol.Dueno, SucursalId = null };
        await using (var db = b.Contexto())
        {
            db.Sucursales.AddRange(matriz, esta);
            db.Usuarios.Add(dueno);
            await IdentidadDeLaInstalacion.FijarAsync(db, esta.Id);
            await db.SaveChangesAsync();
        }
        await using (var db = b.Contexto())
        {
            await PinUsuario.PonerPinAsync(db, await db.Usuarios.SingleAsync(u => u.Id == dueno.Id), "3333");
            await db.SaveChangesAsync();
        }
        await using (var db = b.Contexto())
        {
            var renglon = await db.Bitacora.AsNoTracking().SingleAsync(r => r.Detalle.Contains("pin-usuario"));
            Assert.Equal(esta.Id, renglon.SucursalId);
        }
    }
}
