using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using PapeleriaPos.Datos.Central;
using PapeleriaPos.Pruebas.Servicio;

namespace PapeleriaPos.Pruebas.Datos;

/// <summary>
/// Las migraciones de <c>central.db</c> con un central que ya trabajaba: lo que tenía antes de una migración nueva sigue igual
/// después. La del paso 6b (docs/propuestas/central-cuadre.md) solo agrega la tabla de los cuadres; la del paso 6d, dos columnas a
/// esa tabla (el día como negocio), vacías en los cuadres que ya había.
/// </summary>
public sealed class CentralDbMigracionesTests : IDisposable
{
    private const string Inicial = "CentralInicial";
    private const string ConCuadres = "CuadresDelCentral";
    private const string ConDiaDelCuadre = "DiaDelCuadre";
    private const string ConCuentasDelPanel = "CuentasDelPanel";
    private const string ConSesionesDelPanel = "SesionesDelPanel";
    private static readonly string[] TablasDelPanel = ["Cuentas", "PermisosDelPanel", "RastroDelPanel", "SesionesDelPanel"];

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

        // Todo lo que había sigue igual, fila por fila; las tablas nuevas (Cuadres y las del panel) llegan vacías.
        var despues = await TodoAsync();
        Assert.Empty(despues["Cuadres"]);
        foreach (var tabla in TablasDelPanel)
            Assert.Empty(despues[tabla]);
        Assert.Equal(antes.Keys.Append("Cuadres").Concat(TablasDelPanel).Order(StringComparer.Ordinal), despues.Keys);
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

    /// <summary>
    /// La migración del paso 6d: un central que ya cuadraba (pasos 6b y 6c) conserva sus cuadres, sus avisos y sus sucursales; cada
    /// cuadre de antes queda sin decir nada del día (ni «se comparó» ni «no se comparó»), y los nuevos ya lo guardan.
    /// </summary>
    [Fact]
    public async Task Un_central_que_ya_cuadraba_pasa_a_la_del_dia_y_sus_cuadres_de_antes_no_dicen_nada_del_dia()
    {
        await using (var db = new CentralDbContext(CentralDbContext.Opciones(_carpeta)))
        {
            await db.GetService<IMigrator>().MigrateAsync(ConCuadres);
            Assert.EndsWith(ConCuadres, (await db.Database.GetAppliedMigrationsAsync()).Last(), StringComparison.Ordinal);
            Assert.True((await db.Database.GetPendingMigrationsAsync()).Any(), "Ya no hay una migración después de la de los cuadres: esta prueba no prueba nada.");
        }
        var reloj = RelojDePrueba.AlMediodia();
        var enlace = new EnlaceDeSucursales(_carpeta, reloj);
        var (matriz, epoca) = (Guid.NewGuid(), Guid.NewGuid());
        Assert.IsType<ResultadoDelEnlace.Enlazada>(await enlace.EnlazarAsync((await enlace.GenerarCodigoAsync()).Codigo, matriz, "Matriz"));
        // Dos cuadres como los guardaba el central de antes (con sus columnas de entonces) y un aviso de una diferencia.
        await using (var conexion = new SqliteConnection($"Data Source={Path.Combine(_carpeta, CentralDbContext.Archivo)};Pooling=False"))
        {
            await conexion.OpenAsync();
            await using var guardar = conexion.CreateCommand();
            guardar.CommandText = """
                INSERT INTO "Cuadres" ("SucursalId", "Epoca", "Hasta", "FechaUtc", "Resultado", "Distintas", "SinComparar", "Desconocidas", "SiguenDistintas", "Estructura", "Programa")
                VALUES ($sucursal, $epoca, 7, '2026-03-10 18:00:00', 'cuadra', '[]', '[]', 0, '[]', 'UnaEstructura', '1.0.0-prueba'),
                       ($sucursal, $epoca, 9, '2026-03-11 18:00:00', 'distinto', '[{"tabla":"Marcas","tramos":2}]', '["Sinonimos"]', 1, '[{"tabla":"Marcas","desdeUtc":"2026-03-11T18:00:00Z","enDiferencia":false}]', 'UnaEstructura', '1.0.0-prueba');
                INSERT INTO "Avisos" ("SucursalId", "FechaUtc", "UltimaUtc", "Texto", "Motivo", "Veces")
                VALUES ($sucursal, '2026-03-11 18:00:00', '2026-03-11 18:00:00', 'Una diferencia que sigue', 'cuadre-diferencia', 1);
                """;
            guardar.Parameters.AddWithValue("$sucursal", matriz.ToString().ToUpperInvariant());
            guardar.Parameters.AddWithValue("$epoca", epoca.ToString().ToUpperInvariant());
            Assert.Equal(3, await guardar.ExecuteNonQueryAsync());
        }
        var antes = await TodoAsync();
        Assert.Equal(2, antes["Cuadres"].Count);

        await CentralDbContext.PrepararAsync(_carpeta);

        // Las mismas filas; cada cuadre de antes, con sus dos columnas nuevas vacías, y las tablas del panel vacías.
        var despues = await TodoAsync();
        foreach (var tabla in TablasDelPanel)
            Assert.Empty(despues[tabla]);
        Assert.Equal(antes.Keys.Concat(TablasDelPanel).Order(StringComparer.Ordinal), despues.Keys);
        foreach (var (tabla, filas) in antes.Where(t => t.Key != "Cuadres"))
            Assert.Equal(filas, despues[tabla]);
        Assert.Equal(antes["Cuadres"].Select(fila => fila + " | Dias=nulo | DiasComparados=nulo | CobraEnEleventa=nulo | CortaEnEleventa=nulo"), despues["Cuadres"]);

        // El central nuevo los lee como estaban, no los cuenta como «el día sin comparar», y ya guarda uno con su día.
        await using (var db = new CentralDbContext(CentralDbContext.Opciones(_carpeta)))
        {
            Assert.Empty(await db.Database.GetPendingMigrationsAsync());
            var guardados = await db.Cuadres.AsNoTracking().OrderBy(c => c.Id).ToListAsync();
            Assert.Equal(new long[] { 7, 9 }, guardados.Select(c => c.Hasta));
            Assert.All(guardados, c => Assert.Equal(((int?)null, (string?)null), (c.DiasComparados, c.Dias)));
            Assert.Empty(CuadreDelCentral.DiasDistintos(guardados[0].Dias));
            db.Cuadres.Add(new CuadreDeSucursal
            {
                SucursalId = matriz, Epoca = epoca, Hasta = 12, FechaUtc = reloj.AhoraUtc, Resultado = "distinto", DiasComparados = 8,
                Dias = "[{\"fecha\":\"2026-03-10\",\"partidas\":[\"cobros.efectivo\"]}]",
            });
            await db.SaveChangesAsync();
            var nuevo = await db.Cuadres.AsNoTracking().OrderBy(c => c.Id).LastAsync();
            var dia = Assert.Single(CuadreDelCentral.DiasDistintos(nuevo.Dias));
            Assert.Equal((new DateOnly(2026, 3, 10), "cobros.efectivo"), (dia.Fecha, Assert.Single(dia.Partidas)));
        }
    }

    /// <summary>
    /// La migración de P1a (<c>CuentasDelPanel</c>): un central que ya trabajaba con cuadre y día del cuadre conserva todas sus
    /// filas intactas y gana las tablas <c>Cuentas</c>, <c>PermisosDelPanel</c> y <c>RastroDelPanel</c> vacías.
    /// </summary>
    [Fact]
    public async Task Un_central_del_dia_del_cuadre_pasa_a_la_del_panel_sin_perder_nada()
    {
        await using (var db = new CentralDbContext(CentralDbContext.Opciones(_carpeta)))
        {
            await db.GetService<IMigrator>().MigrateAsync(ConDiaDelCuadre);
            Assert.EndsWith(ConDiaDelCuadre, (await db.Database.GetAppliedMigrationsAsync()).Last(), StringComparison.Ordinal);
            Assert.True((await db.Database.GetPendingMigrationsAsync()).Any(), "Ya no hay una migración después de la del día del cuadre: esta prueba no prueba nada.");
        }

        var reloj = RelojDePrueba.AlMediodia();
        var enlace = new EnlaceDeSucursales(_carpeta, reloj);
        var (matriz, epoca) = (Guid.NewGuid(), Guid.NewGuid());
        var llave = Assert.IsType<ResultadoDelEnlace.Enlazada>(
            await enlace.EnlazarAsync((await enlace.GenerarCodigoAsync()).Codigo, matriz, "Matriz")).Llave;
        await using (var db = new CentralDbContext(CentralDbContext.Opciones(_carpeta)))
        {
            db.Avisos.Add(new AvisoDelCentral { SucursalId = matriz, FechaUtc = reloj.AhoraUtc, UltimaUtc = reloj.AhoraUtc, Texto = "Aviso previo", Motivo = MotivosDeAviso.CuadreDia });
            await db.SaveChangesAsync();
        }
        await using (var conexion = new SqliteConnection($"Data Source={Path.Combine(_carpeta, CentralDbContext.Archivo)};Pooling=False"))
        {
            await conexion.OpenAsync();
            await using var cmd = conexion.CreateCommand();
            cmd.CommandText = """
                INSERT INTO "Cuadres" ("SucursalId", "Epoca", "Hasta", "FechaUtc", "Resultado", "Distintas", "SinComparar", "Desconocidas", "SiguenDistintas", "Dias", "DiasComparados")
                VALUES ($sucursal, $epoca, 15, $fecha, 'cuadra', '[]', '[]', 0, '[]', '[]', 4);
                """;
            cmd.Parameters.AddWithValue("$sucursal", matriz.ToString().ToUpperInvariant());
            cmd.Parameters.AddWithValue("$epoca", epoca.ToString().ToUpperInvariant());
            cmd.Parameters.AddWithValue("$fecha", reloj.AhoraUtc.ToString("yyyy-MM-dd HH:mm:ss"));
            Assert.Equal(1, await cmd.ExecuteNonQueryAsync());
        }

        var antes = await TodoAsync();
        Assert.DoesNotContain("Cuentas", antes.Keys);
        Assert.DoesNotContain("PermisosDelPanel", antes.Keys);
        Assert.DoesNotContain("RastroDelPanel", antes.Keys);

        await CentralDbContext.PrepararAsync(_carpeta);

        var despues = await TodoAsync();
        Assert.Equal(antes.Keys.Concat(TablasDelPanel).Order(StringComparer.Ordinal), despues.Keys);
        foreach (var (tabla, filas) in antes.Where(t => t.Key != "Cuadres"))
            Assert.Equal(filas, despues[tabla]);
        Assert.Equal(antes["Cuadres"].Select(fila => fila + " | CobraEnEleventa=nulo | CortaEnEleventa=nulo"), despues["Cuadres"]);
        foreach (var tabla in TablasDelPanel)
            Assert.Empty(despues[tabla]);
        Assert.Equal(matriz, await enlace.SucursalDeLaLlaveAsync(llave));

        await using (var db = new CentralDbContext(CentralDbContext.Opciones(_carpeta)))
            Assert.Empty(await db.Database.GetPendingMigrationsAsync());

        var cuentas = new CuentasDelPanel(_carpeta, reloj);
        var emitida = await cuentas.CrearCuentaAsync("encargado");
        Assert.IsType<ResultadoCambioContrasena.Cambiada>(
            await cuentas.EstablecerContrasenaConTemporalAsync("encargado", emitida.Temporal, "clave-propia-de-prueba"));
        await cuentas.EstablecerPermisosAsync("encargado", matriz, verSucursal: true, verCostosYGanancia: false);
        await cuentas.RegistrarEntradaAsync(emitida.CuentaId, "100.64.0.20");
        Assert.NotNull(await cuentas.ArmarPaseAsync(emitida.CuentaId, matriz));
        Assert.Single(await cuentas.LeerRastroAsync());
    }

    /// <summary>
    /// La migración de P1b (<c>SesionesDelPanel</c>): un central que ya tenía cuentas, permisos y rastro de P1a
    /// conserva todo intacto y gana <c>SesionesDelPanel</c> vacía y lista para crear y validar sesiones.
    /// </summary>
    [Fact]
    public async Task Un_central_con_cuentas_del_panel_pasa_a_sesiones_sin_perder_nada()
    {
        await using (var db = new CentralDbContext(CentralDbContext.Opciones(_carpeta)))
        {
            await db.GetService<IMigrator>().MigrateAsync(ConCuentasDelPanel);
            Assert.EndsWith(ConCuentasDelPanel, (await db.Database.GetAppliedMigrationsAsync()).Last(), StringComparison.Ordinal);
            Assert.True((await db.Database.GetPendingMigrationsAsync()).Any(), "Ya no hay una migración después de CuentasDelPanel: esta prueba no prueba nada.");
        }

        var reloj = RelojDePrueba.AlMediodia();
        var enlace = new EnlaceDeSucursales(_carpeta, reloj);
        var matriz = Guid.NewGuid();
        Assert.IsType<ResultadoDelEnlace.Enlazada>(
            await enlace.EnlazarAsync((await enlace.GenerarCodigoAsync()).Codigo, matriz, "Matriz"));

        var cuentas = new CuentasDelPanel(_carpeta, reloj);
        await using (var db = new CentralDbContext(CentralDbContext.Opciones(_carpeta)))
        {
            var cuenta = new CuentaDelPanel
            {
                Nombre = "encargado",
                Activa = true,
                HuellaContrasena = cuentas.HashContrasena("clave-propia-de-prueba"),
                CreadaUtc = reloj.AhoraUtc,
                ContrasenaCambiadaUtc = reloj.AhoraUtc,
            };
            db.Cuentas.Add(cuenta);
            await db.SaveChangesAsync();
            db.PermisosDelPanel.Add(new PermisoDelPanel
            {
                CuentaId = cuenta.Id,
                SucursalId = matriz,
                VerSucursal = true,
                VerCostosYGanancia = true,
            });
            db.RastroDelPanel.Add(new RastroDelPanel
            {
                CuentaId = cuenta.Id,
                Cuenta = cuenta.Nombre,
                FechaUtc = reloj.AhoraUtc,
                Direccion = "100.64.0.20",
            });
            await db.SaveChangesAsync();
        }

        var antes = await TodoAsync();
        Assert.DoesNotContain("SesionesDelPanel", antes.Keys);
        Assert.Single(antes["Cuentas"]);
        Assert.Single(antes["PermisosDelPanel"]);
        Assert.Single(antes["RastroDelPanel"]);

        await CentralDbContext.PrepararAsync(_carpeta);

        var despues = await TodoAsync();
        Assert.Equal(antes.Keys.Append("SesionesDelPanel").Order(StringComparer.Ordinal), despues.Keys);
        foreach (var (tabla, filas) in antes)
            Assert.Equal(filas, despues[tabla]);
        Assert.Empty(despues["SesionesDelPanel"]);

        await using (var db = new CentralDbContext(CentralDbContext.Opciones(_carpeta)))
            Assert.Empty(await db.Database.GetPendingMigrationsAsync());

        var encargadoId = (await cuentas.ListarAsync()).Single().Id;
        var sesion = await cuentas.CrearSesionAsync(encargadoId, "100.64.0.20");
        Assert.NotNull(sesion);
        Assert.NotNull(await cuentas.ValidarYRefrescarSesionAsync(encargadoId, sesion.SesionId));
        Assert.Single((await TodoAsync())["SesionesDelPanel"]);
    }

    /// <summary>
    /// La migración de P2 (<c>CuadreEleventa</c>): un central con sesiones del panel conserva todo intacto y gana las columnas
    /// opcionales <c>CobraEnEleventa</c> y <c>CortaEnEleventa</c> en <c>Cuadres</c>, nulas en los cuadres previos.
    /// </summary>
    [Fact]
    public async Task Un_central_con_sesiones_del_panel_pasa_a_cuadre_eleventa_sin_perder_nada()
    {
        await using (var db = new CentralDbContext(CentralDbContext.Opciones(_carpeta)))
        {
            await db.GetService<IMigrator>().MigrateAsync(ConSesionesDelPanel);
            Assert.EndsWith(ConSesionesDelPanel, (await db.Database.GetAppliedMigrationsAsync()).Last(), StringComparison.Ordinal);
            Assert.True((await db.Database.GetPendingMigrationsAsync()).Any(), "Ya no hay una migración después de SesionesDelPanel: esta prueba no prueba nada.");
        }

        var reloj = RelojDePrueba.AlMediodia();
        var enlace = new EnlaceDeSucursales(_carpeta, reloj);
        var (matriz, epoca) = (Guid.NewGuid(), Guid.NewGuid());
        Assert.IsType<ResultadoDelEnlace.Enlazada>(
            await enlace.EnlazarAsync((await enlace.GenerarCodigoAsync()).Codigo, matriz, "Matriz"));

        await using (var conexion = new SqliteConnection($"Data Source={Path.Combine(_carpeta, CentralDbContext.Archivo)};Pooling=False"))
        {
            await conexion.OpenAsync();
            await using var cmd = conexion.CreateCommand();
            cmd.CommandText = """
                INSERT INTO "Cuadres" ("SucursalId", "Epoca", "Hasta", "FechaUtc", "Resultado", "Distintas", "SinComparar", "Desconocidas", "SiguenDistintas", "Estructura", "Programa", "Dias", "DiasComparados")
                VALUES ($sucursal, $epoca, 21, '2026-12-13 18:00:00', 'cuadra', '[]', '[]', 0, '[]', 'UnaEstructura', '1.0.0-prueba', '[]', 2);
                """;
            cmd.Parameters.AddWithValue("$sucursal", matriz.ToString().ToUpperInvariant());
            cmd.Parameters.AddWithValue("$epoca", epoca.ToString().ToUpperInvariant());
            Assert.Equal(1, await cmd.ExecuteNonQueryAsync());
        }

        var antes = await TodoAsync();
        await CentralDbContext.PrepararAsync(_carpeta);
        var despues = await TodoAsync();

        Assert.Equal(antes.Keys, despues.Keys);
        foreach (var (tabla, filas) in antes.Where(t => t.Key != "Cuadres"))
            Assert.Equal(filas, despues[tabla]);
        Assert.Equal(antes["Cuadres"].Select(f => f + " | CobraEnEleventa=nulo | CortaEnEleventa=nulo"), despues["Cuadres"]);

        await using (var db = new CentralDbContext(CentralDbContext.Opciones(_carpeta)))
        {
            Assert.Empty(await db.Database.GetPendingMigrationsAsync());
            var previo = await db.Cuadres.AsNoTracking().SingleAsync();
            Assert.Null(previo.CortaEnEleventa);
            Assert.Null(previo.CobraEnEleventa);

            db.Cuadres.Add(new CuadreDeSucursal
            {
                SucursalId = matriz,
                Epoca = epoca,
                Hasta = 25,
                FechaUtc = reloj.AhoraUtc,
                Resultado = "cuadra",
                CortaEnEleventa = true,
                CobraEnEleventa = false,
            });
            await db.SaveChangesAsync();

            var nuevo = await db.Cuadres.AsNoTracking().OrderByDescending(c => c.Id).FirstAsync();
            Assert.True(nuevo.CortaEnEleventa);
            Assert.False(nuevo.CobraEnEleventa);
        }
    }
}
