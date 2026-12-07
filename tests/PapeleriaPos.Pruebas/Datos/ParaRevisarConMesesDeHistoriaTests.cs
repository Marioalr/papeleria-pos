using System.Data.Common;
using System.Diagnostics;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using PapeleriaPos.Datos;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Clientes;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Control;
using PapeleriaPos.Nucleo.Turnos;
using PapeleriaPos.Nucleo.Usuarios;
using PapeleriaPos.Nucleo.Ventas;
using Xunit.Abstractions;

namespace PapeleriaPos.Pruebas.Datos;

/// <summary>
/// «Para revisar hoy» con meses de historia (auditoría 2, revisión del A9-50): el «!» de cada caja lo pide cada 30 segundos, así que cada
/// consulta tiene que ir por un índice y con su cota (la bitácora por sucursal y fecha; los turnos por caja y hora del corte; las ventas, los
/// movimientos y los abonos por turno). Se revisa el plan de cada consulta (ninguna recorre una tabla grande entera) y se mide el tiempo.
/// </summary>
public sealed class ParaRevisarConMesesDeHistoriaTests(ITestOutputHelper salida)
{
    private const int Dias = 183, Cajas = 3, VentasPorTurno = 18, AbonosPorTurno = 3, RenglonesDeBitacoraPorDia = 40;

    /// <summary>Lo que se manda a la base, con sus parámetros, para preguntarle después cómo lo leería.</summary>
    private sealed class Consultas : DbCommandInterceptor
    {
        public List<(string Texto, List<(string Nombre, object? Valor)> Parametros)> Leidas { get; } = [];

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            Leidas.Add((command.CommandText, [.. command.Parameters.Cast<DbParameter>().Select(p => (p.ParameterName, p.Value))]));
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }
    }

    private static async Task<List<string>> PlanAsync(PosDbContext db, string texto, List<(string Nombre, object? Valor)> parametros)
    {
        var conexion = db.Database.GetDbConnection();
        if (conexion.State != System.Data.ConnectionState.Open)
            await conexion.OpenAsync();
        await using var comando = conexion.CreateCommand();
        comando.CommandText = "EXPLAIN QUERY PLAN " + texto;
        foreach (var (nombre, valor) in parametros)
            comando.Parameters.Add(new SqliteParameter(nombre, valor ?? DBNull.Value));
        var lineas = new List<string>();
        await using var lector = await comando.ExecuteReaderAsync();
        while (await lector.ReadAsync())
            lineas.Add(lector.GetString(3));
        return lineas;
    }

    [Fact]
    public async Task Con_meses_de_historia_el_aviso_y_el_bloque_van_por_indice_y_siguen_siendo_rapidos()
    {
        await using var pos = await BaseEnMemoria.CrearAsync();
        var ahora = pos.Reloj.GetUtcNow().UtcDateTime;
        var hoy = DateOnly.FromDateTime(HoraMexico.ALocal(ahora));
        DateTime A(DateOnly dia, int hora, int minuto = 0) => HoraMexico.AUtc(dia.ToDateTime(new TimeOnly(hora, minuto)));
        var sucursal = Guid.NewGuid();
        var cajas = Enumerable.Range(1, Cajas).Select(n => new Caja { SucursalId = sucursal, Nombre = $"Caja {n}", Serie = ((char)('A' + n - 1)).ToString() }).ToList();
        var cajero = new Usuario { Nombre = "Cajero de prueba", NombreUsuario = "cajero-historia" };

        // Medio año: dos turnos al día por caja, con sus ventas, un movimiento de efectivo y abonos; y la bitácora de cada día.
        var cuantas = 0;
        await using (var db = pos.Contexto())
        {
            await db.Database.ExecuteSqlRawAsync("PRAGMA foreign_keys = OFF");
            db.ChangeTracker.AutoDetectChangesEnabled = false;
            db.Cajas.AddRange(cajas);
            db.Usuarios.Add(cajero);
            var folio = 0;
            for (var d = Dias; d >= 1; d--)
            {
                var dia = hoy.AddDays(-d);
                foreach (var caja in cajas)
                    foreach (var (abre, cierra) in new[] { (8, 15), (15, 21) })
                    {
                        var turno = new Turno { SucursalId = sucursal, CajaId = caja.Id, CajeroId = cajero.Id, AbiertoUtc = A(dia, abre), CerradoUtc = A(dia, cierra) };
                        db.Turnos.Add(turno);
                        for (var v = 0; v < VentasPorTurno; v++)
                        {
                            var venta = new Venta { SucursalId = sucursal, CajaId = caja.Id, TurnoId = turno.Id, CajeroId = cajero.Id, Serie = caja.Serie,
                                Estado = EstadoVenta.Pagada, CreadaUtc = A(dia, abre, v * 3) };
                            db.Ventas.Add(venta);
                            var entrada = db.Entry(venta);
                            entrada.Property(x => x.Folio).CurrentValue = ++folio;
                            entrada.Property(x => x.PagadaUtc).CurrentValue = venta.CreadaUtc;
                            entrada.Property(x => x.TotalCentavos).CurrentValue = 2500;
                            cuantas++;
                        }
                        db.MovimientosCaja.Add(new MovimientoCaja { TurnoId = turno.Id, Tipo = TipoMovimientoCaja.Salida, MontoCentavos = 5000, Motivo = "Garrafón",
                            UsuarioId = cajero.Id, FechaUtc = A(dia, abre, 30) });
                        for (var a = 0; a < AbonosPorTurno; a++)
                            db.Abonos.Add(new Abono { SucursalId = sucursal, CajaId = caja.Id, TurnoId = turno.Id, ClienteId = Guid.NewGuid(), UsuarioId = cajero.Id,
                                Tipo = TipoAbono.Abono, Forma = FormaPago.Efectivo, MontoCentavos = 10000, FechaUtc = A(dia, abre, 40 + a) });
                    }
                for (var b = 0; b < RenglonesDeBitacoraPorDia; b++)
                    db.Bitacora.Add(new Bitacora { SucursalId = sucursal, CajaId = cajas[b % Cajas].Id, UsuarioId = cajero.Id,
                        Accion = (b % 4) switch { 0 => AccionControlada.Descuento, 1 => AccionControlada.QuitarProducto, 2 => AccionControlada.EditarCatalogo, _ => AccionControlada.Reimprimir },
                        Detalle = $"Renglón {b} de prueba", MontoCentavos = 100, Resultado = ResultadoBitacora.Hecho, FechaUtc = A(dia, 9, b) });
            }
            // Hoy: dos descuentos y una venta de un turno de ayer que llegó después de su corte.
            db.Bitacora.Add(new Bitacora { SucursalId = sucursal, CajaId = cajas[0].Id, UsuarioId = cajero.Id, Accion = AccionControlada.Descuento,
                Detalle = "Descuento de hoy", MontoCentavos = 100, Resultado = ResultadoBitacora.Hecho, FechaUtc = A(hoy, 9) });
            db.Bitacora.Add(new Bitacora { SucursalId = sucursal, CajaId = cajas[1].Id, UsuarioId = cajero.Id, Accion = AccionControlada.Descuento,
                Detalle = "Otro descuento de hoy", MontoCentavos = 100, Resultado = ResultadoBitacora.Hecho, FechaUtc = A(hoy, 10) });
            db.ChangeTracker.DetectChanges();
            await db.SaveChangesAsync();
            db.ChangeTracker.AutoDetectChangesEnabled = true;
            var tarde = await db.Ventas.Where(v => v.CajaId == cajas[2].Id).OrderByDescending(v => v.CreadaUtc).FirstAsync();
            tarde.FueraDeCorteUtc = A(hoy, 8, 5);
            await db.SaveChangesAsync();
        }
        salida.WriteLine($"Historia: {Dias} días, {Dias * Cajas * 2} turnos, {cuantas} ventas, {Dias * Cajas * 2 * AbonosPorTurno} abonos, "
            + $"{Dias * RenglonesDeBitacoraPorDia} renglones de bitácora.");

        // Lo que dice: dos descuentos hoy y la venta que llegó tarde, a nombre del cajero.
        var consultas = new Consultas();
        await using (var db = pos.Contexto(consultas))
        {
            var resumen = await new RegistroParaRevisar(db).ResumenAsync(sucursal, hoy);
            Assert.Equal([(QueRevisar.Descuento, 2)], resumen.DelDia);
            Assert.Equal(1, resumen.DespuesDelCorte);
            var bloque = await new RegistroParaRevisar(db).ArmarAsync(sucursal, hoy, conCostos: true);
            Assert.Equal([QueRevisar.DespuesDelCorte, QueRevisar.Descuento, QueRevisar.Descuento], Assert.Single(bloque.Personas).Renglones.Select(r => r.Que));
        }

        // Ninguna consulta recorre una tabla entera: todas buscan por un índice (SQLite dice «SEARCH»; «SCAN» es recorrerla toda). Y las de los
        // turnos, además, con la hora del corte (no todos los de la caja).
        await using (var db = pos.Contexto())
            foreach (var (texto, parametros) in consultas.Leidas)
            {
                var plan = await PlanAsync(db, texto, parametros);
                salida.WriteLine($"{texto.ReplaceLineEndings(" ")}\n    → {string.Join(" | ", plan)}");
                Assert.DoesNotContain(plan, l => l.StartsWith("SCAN ", StringComparison.Ordinal));
                if (texto.Contains("FROM \"Turnos\"", StringComparison.Ordinal))
                    Assert.Contains(plan, l => l.Contains("CerradoUtc", StringComparison.Ordinal));
            }
        Assert.True(consultas.Leidas.Count >= 10, $"Solo {consultas.Leidas.Count} consultas.");

        // Y el tiempo: la primera vez prepara las consultas; se mide lo que sigue.
        async Task<TimeSpan> MedirAsync(Func<RegistroParaRevisar, Task> que)
        {
            await using var db = pos.Contexto();
            await que(new RegistroParaRevisar(db));
            var cronometro = Stopwatch.StartNew();
            for (var i = 0; i < 10; i++)
                await que(new RegistroParaRevisar(db));
            return cronometro.Elapsed / 10;
        }
        var aviso = await MedirAsync(r => r.ResumenAsync(sucursal, hoy));
        var bloqueCompleto = await MedirAsync(r => r.ArmarAsync(sucursal, hoy, conCostos: false));
        salida.WriteLine($"El «!» (ResumenAsync): {aviso.TotalMilliseconds:0.0} ms. El bloque (ArmarAsync): {bloqueCompleto.TotalMilliseconds:0.0} ms.");
        Assert.True(aviso < TimeSpan.FromMilliseconds(250), $"El «!» tardó {aviso.TotalMilliseconds:0} ms.");
        Assert.True(bloqueCompleto < TimeSpan.FromMilliseconds(500), $"El bloque tardó {bloqueCompleto.TotalMilliseconds:0} ms.");
    }
}
