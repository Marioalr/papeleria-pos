using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using PapeleriaPos.Datos;
using PapeleriaPos.Impresiones;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Inventario;
using PapeleriaPos.Nucleo.Turnos;
using PapeleriaPos.Nucleo.Usuarios;

namespace PapeleriaPos.Pruebas.Datos;

/// <summary>
/// La bandeja de lo que sube al central (docs/propuestas/central-subida-y-cuadre.md, paso 3): cada entidad está clasificada,
/// el PIN, la llave de las cajas y las miniaturas no suben nunca, los disparadores salen del modelo y marcan cada fila una sola
/// vez con un número que no retrocede, y apagada (como viene) no hay ninguno.
/// </summary>
public partial class BandejaDelCentralTests : IAsyncLifetime
{
    private BaseEnMemoria _base = null!;
    private readonly CatalogoMinimo _catalogo = new();

    public async Task InitializeAsync()
    {
        _base = await BaseEnMemoria.CrearAsync();
        await using var db = _base.Contexto();
        _catalogo.Agregar(db);
        await db.SaveChangesAsync();
    }

    public async Task DisposeAsync() => await _base.DisposeAsync();

    private async Task EncenderAsync()
    {
        await using var db = _base.Contexto();
        await BandejaDelCentral.AplicarAsync(db, encendida: true);
    }

    private async Task<List<PorSubir>> MarcasAsync()
    {
        await using var db = _base.Contexto();
        return await db.PorSubir.OrderBy(p => p.Cambio).ToListAsync();
    }

    /// <summary>Un Guid como lo guarda la base.</summary>
    private static string Texto(Guid id) => id.ToString().ToUpperInvariant();

    private static string Llave(params Guid[] ids) => "[" + string.Join(",", ids.Select(i => $"\"{Texto(i)}\"")) + "]";

    [Fact]
    public async Task Cada_entidad_del_modelo_dice_si_viaja_o_no()
    {
        await using var db = _base.Contexto();
        var delModelo = db.Model.GetEntityTypes().Select(e => e.ClrType).ToHashSet();

        var sinDecidir = delModelo.Where(t => LoQueSubeAlCentral.Viajan.Contains(t) == LoQueSubeAlCentral.NoViajan.Contains(t)).Select(t => t.Name);
        Assert.True(!sinDecidir.Any(), "Cada tabla nueva va en LoQueSubeAlCentral: en Viajan o en NoViajan (una sola). Sin decidir o en las dos: "
            + string.Join(", ", sinDecidir));
        Assert.Empty(LoQueSubeAlCentral.Viajan.Concat(LoQueSubeAlCentral.NoViajan).Where(t => !delModelo.Contains(t)).Select(t => t.Name));
        foreach (var (tipo, columnas) in LoQueSubeAlCentral.NoSuben)
        {
            Assert.Contains(tipo, LoQueSubeAlCentral.Viajan);
            var entidad = db.Model.FindEntityType(tipo)!;
            Assert.All(columnas, c => Assert.NotNull(entidad.FindProperty(c)));
        }
    }

    [Fact]
    public async Task Nunca_suben_el_PIN_la_llave_de_las_cajas_ni_las_miniaturas_y_las_fotos_si()
    {
        Assert.False(LoQueSubeAlCentral.Sube(typeof(Usuario), nameof(Usuario.PinHash)));
        Assert.False(LoQueSubeAlCentral.Sube(typeof(Usuario), nameof(Usuario.IntentosFallidos)));
        Assert.False(LoQueSubeAlCentral.Sube(typeof(Caja), nameof(Caja.LlaveHuella)));
        Assert.False(LoQueSubeAlCentral.Sube(typeof(TrabajoImpresion), nameof(TrabajoImpresion.Miniatura)));
        Assert.True(LoQueSubeAlCentral.Sube(typeof(Usuario), nameof(Usuario.Nombre)));
        Assert.True(LoQueSubeAlCentral.Sube(typeof(FotoProducto), nameof(FotoProducto.Datos)));
        Assert.True(LoQueSubeAlCentral.Sube(typeof(TrabajoImpresion), nameof(TrabajoImpresion.PrecioCentavos)));

        await using var db = _base.Contexto();
        var disparadores = BandejaDelCentral.Disparadores(db.Model);
        Assert.DoesNotContain("PinHash", disparadores["PorSubir_Usuarios_cambio"]);
        Assert.DoesNotContain("LlaveHuella", disparadores["PorSubir_Cajas_cambio"]);
        Assert.DoesNotContain("Miniatura", disparadores["PorSubir_TrabajosImpresion_cambio"]);
        Assert.Contains("\"Datos\"", disparadores["PorSubir_FotosProducto_cambio"]);
        Assert.DoesNotContain(disparadores.Keys, n => n.StartsWith("PorSubir_ChatsTelegram_", StringComparison.Ordinal));
    }

    /// <summary>Lo que por su nombre parece un secreto (o la imagen de un cliente) en lo que viaja, ya revisado: sube a propósito.</summary>
    private static readonly HashSet<string> RevisadasSiSuben =
    [
        "FotosProducto.Huella", // la huella de la foto (su SHA-256 corto), no de un secreto
        "Bitacora.Huella", // la huella SHA-256 encadenada del renglón, para comprobar que no se alteró
        "Sucursales.Clave", // «M»: la clave de la sucursal en los folios
        "Productos.ClaveSat", "Productos.ClaveUnidadSat",
        "LigasProveedor.Clave", // el código o la descripción del proveedor con que se liga un renglón de su factura
        "ServiciosDeImpresion.Clave", // «curp», «recibo-cfe»: qué servicio es
        "Traspasos.Huella", // el SHA-256 del archivo del traspaso, para comparar las dos sucursales
        // Datos de personas y archivos (segunda revisión del PR #269). El nombre y la nota de cada tabla los decide la lista de
        // columnas de LoQueSubeAlCentral, que pide clasificar cada columna nueva.
        "Compras.Documento", // el folio de la factura o la nota del proveedor
        "ComprasDocumentos.RfcEmisor", "Proveedores.Rfc", "Proveedores.Telefono", // del proveedor, un negocio
        "ConfiguracionesSucursal.Direccion", "ConfiguracionesSucursal.Telefono", // los de la sucursal, los del ticket
        "Traspasos.Archivo", // el nombre del archivo del traspaso entre sucursales, que arma el POS
        "ClientesRegistrados.Telefono", // el del cliente con crédito: el central lo necesita para el crédito entre sucursales (por revisar con el dueño)
        "Cajas.Equipo", "TrabajosImpresion.Pc", "TrabajosImpresion.UsuarioWindows", "HistorialControlPrint.Pc",
        "TrabajosControlPrintCobrados.Pc", // de la tienda, no del cliente (dueño, 2026-11-30: suben por ahora)
    ];

    [GeneratedRegex("Pin|Hash|Huella|Llave|Token|Secret|Contrasena|Password|Clave|Miniatura|Imagen|^Documento$|^Archivo$|Telefono|Correo|Email|Rfc|Direccion|^Pc$|Equipo|UsuarioWindows",
        RegexOptions.IgnoreCase)]
    private static partial Regex PareceSecreto();

    [Fact]
    public async Task Lo_que_parece_secreto_en_lo_que_viaja_ya_se_reviso()
    {
        await using var db = _base.Contexto();
        var porRevisar = db.Model.GetEntityTypes().Where(e => LoQueSubeAlCentral.Viaja(e.ClrType))
            .SelectMany(e => e.GetProperties().Where(p => LoQueSubeAlCentral.Sube(e.ClrType, p.Name)).Select(p => $"{e.GetTableName()}.{p.GetColumnName()}"))
            .Where(c => PareceSecreto().IsMatch(c.Split('.')[1]) && !RevisadasSiSuben.Contains(c))
            .ToList();
        Assert.True(porRevisar.Count == 0, "¿Suben al central? Si no, van en LoQueSubeAlCentral.NoSuben; si sí, en RevisadasSiSuben de esta prueba: "
            + string.Join(", ", porRevisar));
    }

    [Fact]
    public async Task Apagada_como_viene_no_hay_disparadores_ni_marcas()
    {
        await using (var db = _base.Contexto())
        {
            Assert.Empty(await BandejaDelCentral.EnLaBaseAsync(db));
            db.Marcas.Single().Nombre = "BIC";
            await db.SaveChangesAsync();
        }
        Assert.Empty(await MarcasAsync());
    }

    [Fact]
    public async Task Encendida_pone_los_del_modelo_una_vez_y_apagada_los_quita()
    {
        await using var db = _base.Contexto();
        var delModelo = BandejaDelCentral.Disparadores(db.Model);
        Assert.Equal(4 * LoQueSubeAlCentral.Viajan.Count, delModelo.Count);

        Assert.Equal((delModelo.Count, 0), await BandejaDelCentral.AplicarAsync(db, encendida: true));
        // La base los guarda tal cual: al arrancar otra vez no se quita ni se pone ninguno.
        Assert.Equal(delModelo, await BandejaDelCentral.EnLaBaseAsync(db));
        Assert.Equal((0, 0), await BandejaDelCentral.AplicarAsync(db, encendida: true));

        // Uno que una migración se llevó (al rehacer su tabla) y uno que cambió: se ponen otra vez. Uno de más, se quita.
        await db.Database.ExecuteSqlRawAsync("DROP TRIGGER \"PorSubir_Ventas_alta\"");
        await db.Database.ExecuteSqlRawAsync("DROP TRIGGER \"PorSubir_Marcas_cambio\"");
        await db.Database.ExecuteSqlRawAsync("CREATE TRIGGER \"PorSubir_Marcas_cambio\" AFTER UPDATE ON \"Marcas\" BEGIN SELECT 1; END");
        await db.Database.ExecuteSqlRawAsync("CREATE TRIGGER \"PorSubir_Viejo_alta\" AFTER INSERT ON \"Marcas\" BEGIN SELECT 1; END");
        Assert.Equal((2, 2), await BandejaDelCentral.AplicarAsync(db, encendida: true));
        Assert.Equal(delModelo, await BandejaDelCentral.EnLaBaseAsync(db));

        Assert.Equal((0, delModelo.Count), await BandejaDelCentral.AplicarAsync(db, encendida: false));
        Assert.Empty(await BandejaDelCentral.EnLaBaseAsync(db));
    }

    [Fact]
    public async Task Cada_fila_espera_una_sola_vez_con_el_numero_de_su_ultimo_cambio()
    {
        await EncenderAsync();
        var nueva = new Marca { Nombre = "Azor" };
        await using (var db = _base.Contexto())
        {
            db.Marcas.Add(nueva);
            await db.SaveChangesAsync();
        }
        var alta = Assert.Single(await MarcasAsync());
        Assert.Equal(("Marcas", Llave(nueva.Id)), (alta.Tabla, alta.Llave));

        await using (var db = _base.Contexto())
        {
            db.Marcas.Single(m => m.Id == nueva.Id).Nombre = "AZOR";
            await db.SaveChangesAsync();
            db.Productos.Single().Nombre = "Pluma punto mediano";
            await db.SaveChangesAsync();
        }
        var marcas = await MarcasAsync();
        Assert.Equal([("Marcas", Llave(nueva.Id)), ("Productos", Llave(_catalogo.Pluma.Id))], marcas.Select(m => (m.Tabla, m.Llave)));
        Assert.True(marcas[0].Cambio > alta.Cambio);

        // Lo borrado sube «se borró»: queda su marca, con su llave.
        await using (var db = _base.Contexto())
        {
            db.Marcas.Remove(db.Marcas.Single(m => m.Id == nueva.Id));
            await db.SaveChangesAsync();
        }
        marcas = await MarcasAsync();
        Assert.Equal(("Marcas", Llave(nueva.Id)), (marcas[^1].Tabla, marcas[^1].Llave));
        Assert.Equal(2, marcas.Count);
    }

    [Fact]
    public async Task Reescribir_lo_mismo_o_lo_que_no_sube_no_marca_y_el_SQL_directo_si()
    {
        var ana = new Usuario { Nombre = "Ana", NombreUsuario = "ana" };
        ana.EstablecerPin("1111");
        await using (var db = _base.Contexto())
        {
            db.Usuarios.Add(ana);
            await db.SaveChangesAsync();
        }
        await EncenderAsync();

        await using (var db = _base.Contexto())
        {
            // Un PIN mal tecleado (los intentos) y otro PIN: no suben, no marcan.
            var usuario = await db.Usuarios.SingleAsync(u => u.Id == ana.Id);
            usuario.VerificarPin("9999", _base.Reloj.Ahora.UtcDateTime);
            await db.SaveChangesAsync();
            await db.Database.ExecuteSqlRawAsync("UPDATE \"Usuarios\" SET \"PinHash\" = 'otra' WHERE \"NombreUsuario\" = 'ana'");
            // Lo mismo otra vez, con SQL directo (como reescribe las existencias la reconstrucción).
            await db.Database.ExecuteSqlRawAsync("UPDATE \"Marcas\" SET \"Nombre\" = \"Nombre\"");
        }
        Assert.Empty(await MarcasAsync());

        await using (var db = _base.Contexto())
        {
            await db.Database.ExecuteSqlRawAsync("UPDATE \"Usuarios\" SET \"Nombre\" = 'Ana María' WHERE \"NombreUsuario\" = 'ana'");
            // Las existencias, con su llave de dos columnas, escritas a mano como en la reconstrucción.
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"INSERT INTO \"Existencias\" (\"SucursalId\", \"VarianteId\", \"Cantidad\", \"CostoCentavos\", \"Version\") VALUES ({Texto(_catalogo.Matriz.Id)}, {Texto(_catalogo.Azul.Id)}, 5000, 0, 1)");
        }
        Assert.Equal([("Usuarios", Llave(ana.Id)), ("Existencias", Llave(_catalogo.Matriz.Id, _catalogo.Azul.Id))],
            (await MarcasAsync()).Select(m => (m.Tabla, m.Llave)));
    }

    [Fact]
    public async Task El_numero_no_retrocede_aunque_se_vacie_la_bandeja()
    {
        await EncenderAsync();
        await using var db = _base.Contexto();
        db.Marcas.Single().Nombre = "BIC";
        await db.SaveChangesAsync();
        var primero = (await MarcasAsync()).Single().Cambio;

        // Lo que confirma el central se borra de la bandeja; lo siguiente sigue después, no repite el número.
        await db.PorSubir.ExecuteDeleteAsync();
        db.Marcas.Single().Nombre = "Bic";
        await db.SaveChangesAsync();
        Assert.True((await MarcasAsync()).Single().Cambio > primero);
    }

    [Fact]
    public async Task Aunque_quien_escribe_pida_ignorar_choques_la_marca_sube_su_numero()
    {
        await EncenderAsync();
        await using var db = _base.Contexto();
        db.Marcas.Single().Nombre = "BIC";
        await db.SaveChangesAsync();
        var antes = (await MarcasAsync()).Single().Cambio;

        await db.Database.ExecuteSqlRawAsync("UPDATE OR IGNORE \"Marcas\" SET \"Nombre\" = 'Bic'");

        Assert.True((await MarcasAsync()).Single().Cambio > antes);
    }

    [Fact]
    public async Task Antes_de_migrar_se_quitan_y_despues_vuelven_y_marcan_lo_que_escribe_la_preparacion()
    {
        await using var conexion = new SqliteConnection("Data Source=:memory:");
        await conexion.OpenAsync();
        await using var db = new PosDbContext(new DbContextOptionsBuilder<PosDbContext>().UseSqlite(conexion).Options);
        var migraciones = db.Database.GetMigrations().ToList();
        await db.GetService<IMigrator>().MigrateAsync(migraciones[^2]);
        // Uno de la bandeja que nombra una columna: SQLite no la dejaría quitar con él puesto.
        await db.Database.ExecuteSqlRawAsync(
            "CREATE TRIGGER \"PorSubir_Marcas_cambio\" AFTER UPDATE OF \"Nombre\" ON \"Marcas\" BEGIN SELECT NEW.\"Nombre\"; END");

        // Como la preparan el servicio y las Herramientas (revisión del PR #269).
        await BaseDeDatos.PrepararAsync(db);

        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        // Estaba encendida: vuelve, ya como la pide esta versión, antes de que MigracionPermisos escriba los permisos de defecto.
        Assert.Equal(BandejaDelCentral.Disparadores(db.Model), await BandejaDelCentral.EnLaBaseAsync(db));
        Assert.NotEmpty(await db.PermisosUsuario.ToListAsync());
        Assert.Equal(await db.PermisosUsuario.CountAsync(), await db.PorSubir.CountAsync(m => m.Tabla == "PermisosUsuario"));
    }

    [Fact]
    public async Task Apagada_migrar_no_la_enciende()
    {
        await using var conexion = new SqliteConnection("Data Source=:memory:");
        await conexion.OpenAsync();
        await using var db = new PosDbContext(new DbContextOptionsBuilder<PosDbContext>().UseSqlite(conexion).Options);
        await db.GetService<IMigrator>().MigrateAsync(db.Database.GetMigrations().ToList()[^2]);

        await BaseDeDatos.PrepararAsync(db);

        Assert.Empty(await BandejaDelCentral.EnLaBaseAsync(db));
        Assert.Empty(await db.PorSubir.ToListAsync());
    }

    [Fact]
    public async Task Encendida_y_sin_migraciones_pendientes_preparar_la_deja_igual()
    {
        await EncenderAsync();
        await using var db = _base.Contexto();

        await BaseDeDatos.PrepararAsync(db);

        Assert.Equal(BandejaDelCentral.Disparadores(db.Model), await BandejaDelCentral.EnLaBaseAsync(db));
    }
}
