using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using PapeleriaPos.Datos;
using PapeleriaPos.Datos.Central;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Central;
using PapeleriaPos.Pruebas.Servicio;

namespace PapeleriaPos.Pruebas.Datos;

/// <summary>
/// Pruebas del paso P2 del panel del central (docs/propuestas/central-panel.md, §2, §6 y §7):
/// cada renglón de la franja «qué tan al día», lectura estrictamente de solo lectura (byte por byte),
/// concurrencia con lotes y topes de lectura, réplicas apartadas nunca leídas y banderas
/// <c>CortaEnEleventa</c>/<c>CobraEnEleventa</c> guardadas en cada cuadre.
/// </summary>
public sealed class QueTanAlDiaTests : IDisposable
{
    private readonly string _carpeta = Path.Combine(Path.GetTempPath(), $"pos-aldia-{Guid.NewGuid():N}");
    private readonly RelojDePrueba _reloj = new(new DateTime(2026, 12, 19, 16, 42, 0, DateTimeKind.Utc)); // 10:42 hora México

    public QueTanAlDiaTests() => Directory.CreateDirectory(_carpeta);

    public void Dispose() => ArchivosDePrueba.BorrarCarpeta(_carpeta);

    private async Task<(Guid SucursalId, Guid Epoca, ReplicasDelCentral Replicas, QueTanAlDia AlDia)> PrepararSucursalAsync(
        string nombre = "Sucursal 2")
    {
        await CentralDbContext.PrepararAsync(_carpeta);
        var enlace = new EnlaceDeSucursales(_carpeta, _reloj);
        var sucursalId = Guid.NewGuid();
        Assert.IsType<ResultadoDelEnlace.Enlazada>(
            await enlace.EnlazarAsync((await enlace.GenerarCodigoAsync()).Codigo, sucursalId, nombre));
        var epoca = Guid.NewGuid();
        var replicas = new ReplicasDelCentral(_carpeta, _reloj);
        var alDia = new QueTanAlDia(_carpeta, replicas, _reloj);
        return (sucursalId, epoca, replicas, alDia);
    }

    private async Task<PaseDelPanel> CrearPaseAsync(Guid sucursalId, bool verCostos = false)
    {
        var cuentas = new CuentasDelPanel(_carpeta, _reloj);
        var emitida = await cuentas.CrearCuentaAsync("encargado");
        Assert.IsType<ResultadoCambioContrasena.Cambiada>(
            await cuentas.EstablecerContrasenaConTemporalAsync("encargado", emitida.Temporal, "clave-propia-de-prueba"));
        await cuentas.EstablecerPermisosAsync("encargado", sucursalId, verSucursal: true, verCostosYGanancia: verCostos);
        return (await cuentas.ArmarPaseAsync(emitida.CuentaId, sucursalId))!;
    }

    private static async Task ActualizarRecibidoAsync(
        ReplicasDelCentral replicas, Guid sucursalId, Guid epoca, long hasta, DateTime? recibidoUtc)
    {
        await using var conexion = await replicas.AbrirAsync(sucursalId, CancellationToken.None);
        await using var cmd = conexion.CreateCommand();
        cmd.CommandText = $"""
            UPDATE "{ReplicasDelCentral.TablaRecibido}"
            SET "Epoca" = $epoca, "Hasta" = $hasta, "RecibidoUtc" = $recibido
            WHERE "Id" = 1;
            """;
        cmd.Parameters.AddWithValue("$epoca", epoca.ToString("D"));
        cmd.Parameters.AddWithValue("$hasta", hasta);
        cmd.Parameters.AddWithValue("$recibido", recibidoUtc is { } r ? (object)r.ToString("O") : DBNull.Value);
        await cmd.ExecuteNonQueryAsync();
    }

    [Fact]
    public async Task Renglon_al_dia_y_cuadrada()
    {
        var (sucursalId, epoca, replicas, alDia) = await PrepararSucursalAsync("Sucursal 2");
        await replicas.CrearAsync(sucursalId, epoca, CancellationToken.None);
        var recibidoUtc = _reloj.AhoraUtc.AddMinutes(-3); // 10:39
        var cuadreUtc = _reloj.AhoraUtc.AddMinutes(-40); // 10:02
        await ActualizarRecibidoAsync(replicas, sucursalId, epoca, 125, recibidoUtc);

        await using (var db = new CentralDbContext(CentralDbContext.Opciones(_carpeta)))
        {
            var s = await db.Sucursales.SingleAsync(x => x.Id == sucursalId);
            s.Epoca = epoca;
            s.UltimoLoteUtc = recibidoUtc;
            db.Cuadres.Add(new CuadreDeSucursal
            {
                SucursalId = sucursalId, Epoca = epoca, Hasta = 120, FechaUtc = cuadreUtc, Resultado = "cuadra",
                CortaEnEleventa = true, CobraEnEleventa = false,
            });
            await db.SaveChangesAsync();
        }

        var estado = await alDia.ConsultarAsync(await CrearPaseAsync(sucursalId));
        Assert.NotNull(estado);
        Assert.Equal(EstadoAlDia.AlDiaYCuadrada, estado.Estado);
        Assert.True(estado.PuedeAbrirConsultas);
        Assert.Contains("Sucursal 2", estado.Mensaje);
        Assert.Contains("hace 3 min", estado.Mensaje);
        Assert.Contains("igual a la tienda", estado.Mensaje);
        Assert.True(estado.CortaEnEleventa);
        Assert.False(estado.CobraEnEleventa);
        Assert.False(estado.CobraEnEleventaEfectivo);
        Assert.Equal("bien", estado.NivelCss);
    }

    [Fact]
    public async Task Renglon_lleva_rato_sin_recibir()
    {
        var (sucursalId, epoca, replicas, alDia) = await PrepararSucursalAsync();
        await replicas.CrearAsync(sucursalId, epoca, CancellationToken.None);
        var recibidoUtc = _reloj.AhoraUtc - TimeSpan.FromHours(2) - TimeSpan.FromMinutes(24);
        await ActualizarRecibidoAsync(replicas, sucursalId, epoca, 50, recibidoUtc);

        await using (var db = new CentralDbContext(CentralDbContext.Opciones(_carpeta)))
        {
            var s = await db.Sucursales.SingleAsync(x => x.Id == sucursalId);
            s.Epoca = epoca;
            s.UltimoLoteUtc = recibidoUtc;
            db.Cuadres.Add(new CuadreDeSucursal
            {
                SucursalId = sucursalId, Epoca = epoca, Hasta = 50, FechaUtc = recibidoUtc, Resultado = "cuadra",
            });
            await db.SaveChangesAsync();
        }

        var estado = await alDia.ConsultarAsync(await CrearPaseAsync(sucursalId));
        Assert.NotNull(estado);
        Assert.Equal(EstadoAlDia.SinRecibirRato, estado.Estado);
        Assert.True(estado.PuedeAbrirConsultas);
        Assert.Contains("hace 2 h 24 min", estado.Mensaje);
        Assert.Contains("sin internet", estado.Mensaje);
        Assert.Contains("llega hasta esa hora", estado.Mensaje);
        Assert.Equal("aviso", estado.NivelCss);
    }

    [Fact]
    public async Task Renglon_copia_nueva_sin_cuadre()
    {
        var (sucursalId, epocaVieja, replicas, alDia) = await PrepararSucursalAsync();
        var epocaNueva = Guid.NewGuid();
        await replicas.CrearAsync(sucursalId, epocaNueva, CancellationToken.None);
        var desdeUtc = _reloj.AhoraUtc.AddMinutes(-52);
        await ActualizarRecibidoAsync(replicas, sucursalId, epocaNueva, 10, _reloj.AhoraUtc.AddMinutes(-1));

        await using (var db = new CentralDbContext(CentralDbContext.Opciones(_carpeta)))
        {
            var s = await db.Sucursales.SingleAsync(x => x.Id == sucursalId);
            s.Epoca = epocaNueva;
            s.EpocaDesdeUtc = desdeUtc;
            s.UltimoLoteUtc = _reloj.AhoraUtc.AddMinutes(-1);
            db.EpocasApartadas.Add(new EpocaApartada
            {
                Epoca = epocaVieja, SucursalId = sucursalId, ApartadaUtc = desdeUtc,
            });
            db.Cuadres.Add(new CuadreDeSucursal
            {
                SucursalId = sucursalId, Epoca = epocaVieja, Hasta = 99, FechaUtc = _reloj.AhoraUtc.AddHours(-2), Resultado = "cuadra",
            });
            await db.SaveChangesAsync();
        }

        var estado = await alDia.ConsultarAsync(await CrearPaseAsync(sucursalId));
        Assert.NotNull(estado);
        Assert.Equal(EstadoAlDia.CopiaNuevaSinCuadre, estado.Estado);
        Assert.True(estado.PuedeAbrirConsultas);
        Assert.Contains("subiendo todo otra vez", estado.Mensaje);
        Assert.Contains("incompletos", estado.Mensaje);
    }

    [Fact]
    public async Task Renglon_cuadre_no_coincide()
    {
        var (sucursalId, epoca, replicas, alDia) = await PrepararSucursalAsync();
        await replicas.CrearAsync(sucursalId, epoca, CancellationToken.None);
        var recibidoUtc = _reloj.AhoraUtc.AddMinutes(-2);
        await ActualizarRecibidoAsync(replicas, sucursalId, epoca, 88, recibidoUtc);

        await using (var db = new CentralDbContext(CentralDbContext.Opciones(_carpeta)))
        {
            var s = await db.Sucursales.SingleAsync(x => x.Id == sucursalId);
            s.Epoca = epoca;
            s.UltimoLoteUtc = recibidoUtc;
            db.Cuadres.Add(new CuadreDeSucursal
            {
                SucursalId = sucursalId, Epoca = epoca, Hasta = 88, FechaUtc = _reloj.AhoraUtc.AddMinutes(-40),
                Resultado = "distinto",
                Distintas = """[{"tabla":"Ventas","tramos":2},{"tabla":"Cobros","tramos":1}]""",
            });
            await db.SaveChangesAsync();
        }

        var estado = await alDia.ConsultarAsync(await CrearPaseAsync(sucursalId));
        Assert.NotNull(estado);
        Assert.Equal(EstadoAlDia.CuadreNoCoincide, estado.Estado);
        Assert.True(estado.PuedeAbrirConsultas);
        Assert.Contains("no coincide en Ventas y Cobros", estado.Mensaje);
        Assert.Equal("error", estado.NivelCss);
    }

    [Fact]
    public async Task Renglon_versiones_distintas()
    {
        var (sucursalId, epoca, replicas, alDia) = await PrepararSucursalAsync();
        await replicas.CrearAsync(sucursalId, epoca, CancellationToken.None);
        var ayerUtc = _reloj.AhoraUtc.AddDays(-1).AddHours(9);
        await ActualizarRecibidoAsync(replicas, sucursalId, epoca, 40, _reloj.AhoraUtc.AddMinutes(-5));

        await using (var db = new CentralDbContext(CentralDbContext.Opciones(_carpeta)))
        {
            var s = await db.Sucursales.SingleAsync(x => x.Id == sucursalId);
            s.Epoca = epoca;
            s.UltimoLoteUtc = _reloj.AhoraUtc.AddMinutes(-5);
            db.Cuadres.Add(new CuadreDeSucursal
            {
                SucursalId = sucursalId, Epoca = epoca, Hasta = 30, FechaUtc = ayerUtc, Resultado = "cuadra",
            });
            db.Cuadres.Add(new CuadreDeSucursal
            {
                SucursalId = sucursalId, Epoca = epoca, Hasta = 40, FechaUtc = _reloj.AhoraUtc.AddMinutes(-10), Resultado = "sinComparar",
            });
            await db.SaveChangesAsync();
        }

        var estado = await alDia.ConsultarAsync(await CrearPaseAsync(sucursalId));
        Assert.NotNull(estado);
        Assert.Equal(EstadoAlDia.VersionesDistintas, estado.Estado);
        Assert.True(estado.PuedeAbrirConsultas);
        Assert.Contains("versiones distintas", estado.Mensaje);
        Assert.Contains("El último igual: ayer", estado.Mensaje);
    }

    [Fact]
    public async Task Renglon_falta_actualizar_el_central()
    {
        var (sucursalId, epoca, replicas, alDia) = await PrepararSucursalAsync();
        await replicas.CrearAsync(sucursalId, epoca, CancellationToken.None);
        var ayerUtc = _reloj.AhoraUtc.AddDays(-1);
        await ActualizarRecibidoAsync(replicas, sucursalId, epoca, 12, ayerUtc);

        await using (var db = new CentralDbContext(CentralDbContext.Opciones(_carpeta)))
        {
            var s = await db.Sucursales.SingleAsync(x => x.Id == sucursalId);
            s.Epoca = epoca;
            s.UltimoLoteUtc = ayerUtc;
            s.EsperaDesdeUtc = _reloj.AhoraUtc.AddMinutes(-15);
            s.EsperaMotivo = "estructura desconocida";
            await db.SaveChangesAsync();
        }

        var estado = await alDia.ConsultarAsync(await CrearPaseAsync(sucursalId));
        Assert.NotNull(estado);
        Assert.Equal(EstadoAlDia.FaltaActualizarCentral, estado.Estado);
        Assert.Contains("todavía no entiende", estado.Mensaje);
        Assert.Contains("ayer", estado.Mensaje);
    }

    [Fact]
    public async Task Renglon_enlazada_sin_subir_nada()
    {
        var (sucursalId, _, _, alDia) = await PrepararSucursalAsync();

        var estado = await alDia.ConsultarAsync(await CrearPaseAsync(sucursalId));
        Assert.NotNull(estado);
        Assert.Equal(EstadoAlDia.EnlazadaSinSubir, estado.Estado);
        Assert.False(estado.PuedeAbrirConsultas);
        Assert.Contains("Todavía no ha subido nada", estado.Mensaje);
        Assert.True(estado.CobraEnEleventaEfectivo);
    }

    [Fact]
    public async Task Renglon_primera_subida_sin_ningun_cuadre()
    {
        var (sucursalId, epoca, replicas, alDia) = await PrepararSucursalAsync();
        await replicas.CrearAsync(sucursalId, epoca, CancellationToken.None);
        await ActualizarRecibidoAsync(replicas, sucursalId, epoca, 5, _reloj.AhoraUtc.AddMinutes(-1));

        var estado = await alDia.ConsultarAsync(await CrearPaseAsync(sucursalId));
        Assert.NotNull(estado);
        Assert.Equal(EstadoAlDia.PrimeraSubidaSinCuadre, estado.Estado);
        Assert.False(estado.PuedeAbrirConsultas);
        Assert.Contains("Todavía no ha terminado de subir", estado.Mensaje);
    }

    [Fact]
    public async Task Renglon_replica_danada()
    {
        var (sucursalId, _, replicas, alDia) = await PrepararSucursalAsync();
        Directory.CreateDirectory(replicas.CarpetaDe(sucursalId));
        await File.WriteAllBytesAsync(replicas.RutaDe(sucursalId), "esto-no-es-sqlite"u8.ToArray());

        var estado = await alDia.ConsultarAsync(await CrearPaseAsync(sucursalId));
        Assert.NotNull(estado);
        Assert.Equal(EstadoAlDia.ReplicaDanada, estado.Estado);
        Assert.False(estado.PuedeAbrirConsultas);
        Assert.Contains("No se puede leer la copia de esta sucursal", estado.Mensaje);
        Assert.Equal("error", estado.NivelCss);
    }

    [Fact]
    public async Task Leer_no_cambia_la_replica_byte_por_byte_y_no_lee_apartadas()
    {
        var (sucursalId, epoca, replicas, alDia) = await PrepararSucursalAsync();
        await replicas.CrearAsync(sucursalId, epoca, CancellationToken.None);
        await ActualizarRecibidoAsync(replicas, sucursalId, epoca, 7, _reloj.AhoraUtc.AddMinutes(-1));
        var ruta = replicas.RutaDe(sucursalId);

        // Asegurar que no queden cambios pendientes en -wal antes de comparar bytes.
        await using (var chk = await replicas.AbrirAsync(sucursalId, CancellationToken.None))
        {
            await using var cmd = chk.CreateCommand();
            cmd.CommandText = "PRAGMA wal_checkpoint(TRUNCATE);";
            await cmd.ExecuteNonQueryAsync();
        }

        var bytesAntes = await File.ReadAllBytesAsync(ruta);
        var pase = await CrearPaseAsync(sucursalId);
        var lectura = new LecturaDeReplicas(replicas);

        var (existe, _) = await lectura.LeerConexionAsync(pase, async (conexion, ct) =>
        {
            await using var cmd = conexion.CreateCommand();
            cmd.CommandText = "SELECT COUNT(*) FROM \"Productos\"";
            return Convert.ToInt64(await cmd.ExecuteScalarAsync(ct));
        });
        Assert.True(existe);

        // Intentar escribir debe fallar porque está en modo de solo lectura.
        await Assert.ThrowsAsync<SqliteException>(() => lectura.LeerConexionAsync(pase, async (conexion, ct) =>
        {
            await using var cmd = conexion.CreateCommand();
            cmd.CommandText = "DELETE FROM \"Productos\"";
            return await cmd.ExecuteNonQueryAsync(ct);
        }));

        var estado = await alDia.ConsultarAsync(pase);
        Assert.NotNull(estado);
        var bytesDespues = await File.ReadAllBytesAsync(ruta);
        Assert.Equal(bytesAntes, bytesDespues);

        // Si se aparta la réplica, nunca se lee la apartada: ahora se reporta sin subir nada.
        Assert.NotNull(replicas.Apartar(sucursalId, epoca));
        Assert.Null(await replicas.AbrirSoloLecturaAsync(sucursalId));
        var trasApartar = await alDia.ConsultarAsync(pase);
        Assert.NotNull(trasApartar);
        Assert.Equal(EstadoAlDia.EnlazadaSinSubir, trasApartar.Estado);
    }

    [Fact]
    public async Task Lote_que_escribe_a_media_lectura_no_espera()
    {
        var (sucursalId, epoca, replicas, _) = await PrepararSucursalAsync();
        await replicas.CrearAsync(sucursalId, epoca, CancellationToken.None);
        var pase = await CrearPaseAsync(sucursalId);
        var lectura = new LecturaDeReplicas(replicas);

        var lecturaAbierta = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var soltarLectura = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var tareaLectura = lectura.LeerAsync(pase, async (db, ct) =>
        {
            _ = await db.Productos.CountAsync(ct);
            lecturaAbierta.SetResult();
            await soltarLectura.Task.WaitAsync(ct);
            return "ok";
        });

        await lecturaAbierta.Task.WaitAsync(TimeSpan.FromSeconds(5));

        // Mientras la lectura está abierta en su snapshot, otra conexión puede escribir sin esperar.
        await using (var escritor = await replicas.AbrirAsync(sucursalId, CancellationToken.None))
        {
            await using var cmd = escritor.CreateCommand();
            cmd.CommandText = $"UPDATE \"{ReplicasDelCentral.TablaRecibido}\" SET \"Hasta\" = 42 WHERE \"Id\" = 1;";
            Assert.Equal(1, await cmd.ExecuteNonQueryAsync());
        }

        soltarLectura.SetResult();
        Assert.Equal("ok", await tareaLectura);
    }

    [Fact]
    public async Task Consulta_lenta_se_corta_en_su_tope_y_respeta_concurrencia()
    {
        var (sucursalId, epoca, replicas, _) = await PrepararSucursalAsync();
        await replicas.CrearAsync(sucursalId, epoca, CancellationToken.None);
        var pase = await CrearPaseAsync(sucursalId);

        var lecturaConTope = new LecturaDeReplicas(replicas, concurrencia: 2, tope: TimeSpan.FromMilliseconds(100));
        await Assert.ThrowsAsync<TimeoutException>(() => lecturaConTope.LeerAsync(pase, async (_, ct) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(5), ct);
            return "no-llega";
        }));

        // Concurrencia máxima de 2: una tercera consulta espera hasta que una de las primeras termine.
        var enCurso = 0;
        var maximoSimultaneo = 0;
        var dosDentro = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var soltar = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var lectura = new LecturaDeReplicas(replicas, concurrencia: 2, tope: TimeSpan.FromSeconds(5));

        Task<string> CorrerAsync() => lectura.LeerAsync(pase, async (_, ct) =>
        {
            var actual = Interlocked.Increment(ref enCurso);
            int previo;
            while (actual > (previo = Volatile.Read(ref maximoSimultaneo)))
                Interlocked.CompareExchange(ref maximoSimultaneo, actual, previo);
            if (actual == 2)
                dosDentro.TrySetResult();
            await soltar.Task.WaitAsync(ct);
            Interlocked.Decrement(ref enCurso);
            return "listo";
        });

        var t1 = CorrerAsync();
        var t2 = CorrerAsync();
        await dosDentro.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var t3 = CorrerAsync();
        await Task.Delay(50);
        Assert.Equal(2, Volatile.Read(ref maximoSimultaneo));
        soltar.SetResult();
        await Task.WhenAll(t1, t2, t3);
        Assert.Equal(2, maximoSimultaneo);
    }

    [Fact]
    public async Task Cuadre_guarda_corta_y_cobra_en_eleventa_y_sin_dato_cuenta_como_true()
    {
        var (sucursalId, epoca, replicas, alDia) = await PrepararSucursalAsync();
        await replicas.CrearAsync(sucursalId, epoca, CancellationToken.None);
        await ActualizarRecibidoAsync(replicas, sucursalId, epoca, 0, _reloj.AhoraUtc);

        var receptor = new ReceptorDeLotes(_carpeta, replicas, _reloj, NullLogger<ReceptorDeLotes>.Instance);
        var cuadre = new CuadreDelCentral(_carpeta, replicas, receptor, _reloj, NullLogger<CuadreDelCentral>.Instance);
        var estructura = UltimaEstructura();

        // 1. Tienda anterior que NO manda CobraEnEleventa: cuadra igual y CobraEnEleventaEfectivo es true.
        var sinCobra = new ResumenDelCuadre(
            ContratoDelCuadre.Cuadre, sucursalId, epoca, estructura, "1.0.0-prueba", 0, _reloj.AhoraUtc,
            Piloto: true, Tablas: [], CobraEnEleventa: null);
        var resp1 = await cuadre.RecibirAsync(sucursalId, ContratoDelCuadre.Comprimir(sinCobra));
        Assert.Equal(200, resp1.Http);

        var pase = await CrearPaseAsync(sucursalId);
        var estado1 = await alDia.ConsultarAsync(pase);
        Assert.NotNull(estado1);
        Assert.True(estado1.CortaEnEleventa);
        Assert.Null(estado1.CobraEnEleventa);
        Assert.True(estado1.CobraEnEleventaEfectivo);

        // 2. Tienda que sí manda CobraEnEleventa = false.
        var conCobra = sinCobra with { Piloto = false, CobraEnEleventa = false };
        var resp2 = await cuadre.RecibirAsync(sucursalId, ContratoDelCuadre.Comprimir(conCobra));
        Assert.Equal(200, resp2.Http);

        var estado2 = await alDia.ConsultarAsync(pase);
        Assert.NotNull(estado2);
        Assert.False(estado2.CortaEnEleventa);
        Assert.False(estado2.CobraEnEleventa);
        Assert.False(estado2.CobraEnEleventaEfectivo);
    }

    private static string UltimaEstructura()
    {
        using var db = new PosDbContext(BaseDeDatos.Opciones("Data Source=:memory:"));
        return db.Database.GetMigrations().Last();
    }
}
