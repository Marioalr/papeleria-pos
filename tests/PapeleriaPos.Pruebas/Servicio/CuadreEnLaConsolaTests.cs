using System.Globalization;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using PapeleriaPos.Datos;
using PapeleriaPos.Datos.Central;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Central;
using PapeleriaPos.Nucleo.Turnos;
using PapeleriaPos.Nucleo.Ventas;
using PapeleriaPos.Pruebas.Datos;
using PapeleriaPos.Servicio.Central;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// El verbo <c>central-cuadre</c> (docs/propuestas/central-cuadre.md, «Lo que se ve», paso 6e):
/// sin argumentos resume cada sucursal sin imprimir importes; con <c>--sucursal</c> enseña los últimos 30 días (un renglón por día);
/// y solo enseña importes con <c>--dia F --con-importes</c>, corriendo el corte sobre la réplica en solo lectura.
/// </summary>
public sealed class CuadreEnLaConsolaTests : IAsyncLifetime
{
    private const string Programa = "1.0.0-prueba";
    private const long ImporteDistintivo = 7_654_321;

    private static readonly DateTime Ahora = new(2026, 12, 4, 15, 0, 0);
    private static readonly DateOnly Hoy = DateOnly.FromDateTime(Ahora);
    private static readonly DateTime AhoraUtc = HoraMexico.AUtc(Ahora);

    private TiendaDeReportes _tienda = null!;
    private CentralDePrueba _central = null!;
    private IConfiguration _config = null!;

    private Guid Sucursal => _tienda.Matriz.Id;

    public async Task InitializeAsync()
    {
        _tienda = await TiendaDeReportes.CrearAsync(Ahora);
        _central = await CentralDePrueba.CrearAsync();
        _central.Reloj.Avanzar(AhoraUtc - _central.Reloj.AhoraUtc);
        _config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Datos:Carpeta"] = _central.Carpeta })
            .Build();
        await using (var db = _tienda.Contexto())
        {
            await IdentidadDeLaInstalacion.FijarAsync(db, Sucursal);
            await db.SaveChangesAsync();
            await _central.EnlazarAsync(Sucursal);
            await BandejaDelCentral.EncenderAsync(db);
            await BandejaDelCentral.EmpezarSubidaCompletaAsync(db);
        }

        // Creamos un turno con una entrada de dinero distintiva ($76,543.21) y una venta.
        var turno = await _tienda.TurnoAsync(_tienda.Ana, AhoraUtc.AddHours(-2));
        await _tienda.VenderAsync(turno, AhoraUtc.AddHours(-1), [(_tienda.Cuaderno, 1)]);
        await using (var db = _tienda.Contexto())
        {
            db.MovimientosCaja.Add(new MovimientoCaja
            {
                TurnoId = turno.Id, Tipo = TipoMovimientoCaja.Entrada, MontoCentavos = ImporteDistintivo,
                Motivo = "Cambio inicial", UsuarioId = _tienda.Ana.Id, FechaUtc = AhoraUtc.AddMinutes(-30),
            });
            await db.SaveChangesAsync();
            Assert.True(await _central.SubirLoMarcadoAsync(db) > 0);
        }
    }

    public async Task DisposeAsync()
    {
        await _tienda.DisposeAsync();
        await _central.DisposeAsync();
    }

    private async Task<(int Codigo, string Salida, string Errores)> CorrerAsync(params string[] argumentos)
    {
        var (salida, errores) = (new StringWriter(), new StringWriter());
        var codigo = await CuadreEnLaConsola.CorrerAsync(_config, argumentos, salida, errores, _central.Reloj);
        return (codigo, salida.ToString(), errores.ToString());
    }

    private async Task<ResumenDelCuadre> ResumenAsync()
    {
        await using var db = _tienda.Contexto();
        var lectura = await ResumenDeLaBase.DeLaTiendaAsync(db, losDias: (conexion, enLectura, sucursal) =>
            DiasDelCuadre.DeUnaLecturaAsync(conexion, enLectura, sucursal, new CorteQueSeCuadra(AhoraUtc, false)).GetAwaiter().GetResult());
        Assert.NotNull(lectura);
        return new ResumenDelCuadre(ContratoDelCuadre.Cuadre, lectura.Sucursal, lectura.Epoca, lectura.Estructura, Programa, lectura.Hasta,
            AhoraUtc, false, lectura.Tablas, lectura.Dias);
    }

    private static void SinImportes(string texto)
    {
        Assert.DoesNotContain("7654321", texto, StringComparison.Ordinal);
        Assert.DoesNotContain("76,543.21", texto, StringComparison.Ordinal);
        Assert.DoesNotContain("76543.21", texto, StringComparison.Ordinal);
        Assert.DoesNotContain("$", texto, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Sin_argumentos_muestra_cada_sucursal_sin_importes()
    {
        var cuadre = _central.Cuadre(new OpcionesDelCuadre { Programa = Programa });
        var resumen = await ResumenAsync();

        // Dejamos una partida del día distinta, una tabla en corrección/diferencia, una fila quitada por choque y una referencia suelta.
        var alterado = resumen with
        {
            Dias = resumen.Dias!.Select(d => d.Fecha == Hoy
                ? d with { Partidas = new Dictionary<string, long>(d.Partidas) { ["cobros.efectivo"] = 999_999_999 } }
                : d).ToList(),
        };
        await cuadre.RecibirAsync(Sucursal, ContratoDelCuadre.Comprimir(alterado));
        await using (var db = _central.Base())
        {
            db.FilasQuitadas.Add(new FilaQuitadaPorChoque
            {
                SucursalId = Sucursal, Epoca = resumen.Epoca, Tabla = "CodigosBarras", Llave = "[\"LLAVE-1\"]", FechaUtc = AhoraUtc,
            });
            var ultimo = await db.Cuadres.OrderByDescending(c => c.Id).FirstAsync();
            ultimo.SiguenDistintas = """[{"tabla":"Departamentos","desdeUtc":"2026-12-04T12:00:00Z","enDiferencia":false},{"tabla":"Marcas","desdeUtc":"2026-12-02T12:00:00Z","enDiferencia":true}]""";
            await db.SaveChangesAsync();
        }
        await using (var replica = await _central.Replicas.AbrirAsync(Sucursal, CancellationToken.None))
        {
            await using var cmd = replica.CreateCommand();
            cmd.CommandText = $"INSERT INTO \"Productos\" (\"Id\", \"DepartamentoId\", \"Nombre\", \"Tipo\", \"Impuesto\", \"Activo\", \"PorCompletar\", \"Version\", \"ModificadoUtc\") "
                + $"VALUES ('{Guid.NewGuid().ToString().ToUpperInvariant()}', '{Guid.NewGuid().ToString().ToUpperInvariant()}', 'Suelto', 0, 0, 1, 0, 1, '2026-12-04T00:00:00Z')";
            await cmd.ExecuteNonQueryAsync();
        }

        var (codigo, salida, errores) = await CorrerAsync();

        Assert.Equal((0, ""), (codigo, errores));
        Assert.Contains($"Matriz ({Sucursal})", salida, StringComparison.Ordinal);
        Assert.Contains($"{Ahora:yyyy-MM-dd HH:mm}", salida, StringComparison.Ordinal);
        Assert.Contains("resultado distinto", salida, StringComparison.Ordinal);
        Assert.Contains("en corrección: Departamentos", salida, StringComparison.Ordinal);
        Assert.Contains("en diferencia: Marcas", salida, StringComparison.Ordinal);
        Assert.Contains("cobros en efectivo", salida, StringComparison.Ordinal);
        Assert.Contains("Filas quitadas por choque: 1 (CodigosBarras: 1)", salida, StringComparison.Ordinal);
        Assert.Contains("referencias sueltas: 1 (Productos → Departamentos: 1)", salida, StringComparison.Ordinal);
        SinImportes(salida);
        Assert.DoesNotContain("999", salida, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Con_sucursal_muestra_los_ultimos_treinta_dias_un_renglon_por_dia_sin_importes()
    {
        await using (var db = _central.Base())
        {
            var epoca = Guid.NewGuid();
            db.Cuadres.AddRange(
                new CuadreDeSucursal { SucursalId = Sucursal, Epoca = epoca, Hasta = 1, FechaUtc = AhoraUtc.AddDays(-2), Resultado = "cuadra" },
                new CuadreDeSucursal { SucursalId = Sucursal, Epoca = epoca, Hasta = 2, FechaUtc = AhoraUtc.AddDays(-2).AddHours(1), Resultado = "cuadra" },
                new CuadreDeSucursal
                {
                    SucursalId = Sucursal, Epoca = epoca, Hasta = 3, FechaUtc = AhoraUtc, Resultado = "distinto",
                    Distintas = """[{"tabla":"Sinonimos","tramos":1}]""",
                    DiasComparados = 8,
                    Dias = $$"""[{"fecha":"{{Hoy:yyyy-MM-dd}}","partidas":["cobros.efectivo"]}]""",
                });
            await db.SaveChangesAsync();
        }

        var (codigo, salida, errores) = await CorrerAsync("--sucursal", Sucursal.ToString());
        Assert.Equal((0, ""), (codigo, errores));
        var renglones = salida.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        // 1 encabezado + 30 renglones (uno por día).
        Assert.Equal(31, renglones.Length);
        Assert.Contains($"{Hoy.AddDays(-2):yyyy-MM-dd}: 2 cuadres (cuadra: 2), 0 diferencias", salida, StringComparison.Ordinal);
        Assert.Contains($"{Hoy.AddDays(-1):yyyy-MM-dd}: sin cuadres", salida, StringComparison.Ordinal);
        Assert.Contains($"{Hoy:yyyy-MM-dd}: 1 cuadres (distinto: 1), diferencias en tablas: Sinonimos; días: {Hoy:yyyy-MM-dd} (cobros en efectivo)",
            salida, StringComparison.Ordinal);
        SinImportes(salida);

        // También se puede pedir por nombre de sucursal.
        var (codigoNombre, salidaNombre, _) = await CorrerAsync("--sucursal", "Matriz");
        Assert.Equal(0, codigoNombre);
        Assert.Equal(salida, salidaNombre);
    }

    [Fact]
    public async Task Con_dia_sin_con_importes_no_ensena_importes_y_con_el_si_arma_el_corte_sobre_la_replica()
    {
        // Sin --con-importes: rechazado y sin un solo importe.
        var (sinPedir, salidaSin, errorSin) = await CorrerAsync("--dia", Hoy.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        Assert.Equal(2, sinPedir);
        Assert.Empty(salidaSin);
        Assert.Contains("--con-importes", errorSin, StringComparison.Ordinal);
        SinImportes(errorSin);

        // Con --con-importes: arma el corte sobre la réplica en solo lectura y enseña los importes.
        var ruta = _central.Replicas.RutaDe(Sucursal);
        await using var testigo = new SqliteConnection(ReplicasDelCentral.Cadena(ruta));
        await testigo.OpenAsync();
        await using var ver = testigo.CreateCommand();
        ver.CommandText = "PRAGMA data_version";
        var antes = (long)(await ver.ExecuteScalarAsync())!;

        var (codigo, salida, errores) = await CorrerAsync("--dia", Hoy.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), "--con-importes");
        Assert.Equal((0, ""), (codigo, errores));
        Assert.Equal(antes, (long)(await ver.ExecuteScalarAsync())!);
        Assert.Contains($"Corte del {Hoy:yyyy-MM-dd}", salida, StringComparison.Ordinal);
        Assert.Contains("76,543.21", salida, StringComparison.Ordinal);
        Assert.Contains("Vendido:", salida, StringComparison.Ordinal);
        Assert.Contains("Utilidad", salida, StringComparison.Ordinal);
    }
}
