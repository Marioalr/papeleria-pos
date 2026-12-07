using System.Diagnostics;
using FirebirdSql.Data.FirebirdClient;
using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Datos;
using PapeleriaPos.Datos.Importacion;
using PapeleriaPos.Eleventa;
using PapeleriaPos.Eleventa.Importacion;
using PapeleriaPos.Herramientas.Eleventa;
using PapeleriaPos.Nucleo;
using Xunit.Abstractions;

namespace PapeleriaPos.Pruebas.Eleventa;

/// <summary>Solo corre con el Firebird de prueba y la variable <c>MEDIR_HISTORIAL</c> (los tickets por día): mide, no prueba (y tarda).</summary>
public sealed class FactDeMedicionDelHistorialAttribute : FactAttribute
{
    public FactDeMedicionDelHistorialAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("PRUEBAS_FIREBIRD")))
            Skip = "Sin Firebird de prueba (variable PRUEBAS_FIREBIRD).";
        else if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("MEDIR_HISTORIAL")))
            Skip = "Solo mide con la variable MEDIR_HISTORIAL.";
    }
}

/// <summary>
/// Cuánto tarda una vuelta del historial poco a poco (auditoría 2, D12) con el tramo de fábrica (14 días) en una base de eleventa ficticia
/// y grande: un año de tickets (<c>MEDIR_HISTORIAL</c> por día, de 1 a 5 artículos), 2,000 productos, una devolución de cada 200 tickets
/// y los índices de la base de la tienda (por fecha de venta y por ticket en los artículos; el esquema de prueba no los trae). La base del
/// POS en un archivo, como en la tienda. Mide la lectura de siempre (el catálogo), la misma con el tramo, y aplicarlo, vuelta por vuelta
/// hasta llegar al primer ticket, y una vuelta más ya completo. Para el cuerpo del PR; no revisa nada.
/// </summary>
public sealed class MedicionHistorialTests(ITestOutputHelper salida) : IDisposable
{
    private readonly string _base = Path.Combine(Path.GetTempPath(), $"pos-medicion-historial-{Guid.NewGuid():N}.db");

    public void Dispose() => ArchivosDePrueba.BorrarBase(_base);

    private const int Productos = 2000;
    private const int Departamentos = 10;

    /// <summary>Lo de eleventa, directo y en lotes (no por el puente: serían horas). Regresa cuántos tickets y artículos quedaron.</summary>
    private static async Task<(int Tickets, int Articulos)> LlenarAsync(EleventaDePrueba e, int porDia, DateTime hasta)
    {
        await e.EjecutarAsync("CREATE INDEX IDX_VT_FECHA ON VENTATICKETS (VENDIDO_EN)");
        await e.EjecutarAsync("CREATE INDEX IDX_VT_CAJA ON VENTATICKETS (CAJA_ID)");
        await e.EjecutarAsync("CREATE INDEX VENTATICKETS_ARTICULOS_IDX1 ON VENTATICKETS_ARTICULOS (TICKET_ID)");
        var azar = new Random(20261206);
        var precios = Enumerable.Range(1, Productos).Select(_ => Math.Round(5 + azar.NextDouble() * 195, 1)).ToArray();

        var tx = await e.Conexion.BeginTransactionAsync();
        FbCommand Comando(string sql, params string[] parametros)
        {
            var c = new FbCommand(sql, e.Conexion, tx);
            foreach (var p in parametros)
                c.Parameters.Add(new FbParameter(p, null));
            return c;
        }
        var filas = 0;
        async Task FilaAsync(FbCommand c, params object?[] valores)
        {
            for (var i = 0; i < valores.Length; i++)
                c.Parameters[i].Value = valores[i] ?? DBNull.Value;
            c.Transaction = tx;
            await c.ExecuteNonQueryAsync();
            if (++filas % 20_000 == 0)
            {
                await tx.CommitAsync();
                await tx.DisposeAsync();
                tx = await e.Conexion.BeginTransactionAsync();
            }
        }

        await using (var depto = Comando("INSERT INTO DEPARTAMENTOS (ID, NOMBRE) VALUES (@id, @nombre)", "id", "nombre"))
            for (var d = 1; d <= Departamentos; d++)
                await FilaAsync(depto, d, $"Departamento {d}");
        await using (var producto = Comando("""
            INSERT INTO PRODUCTOS (ID, CODIGO, DESCRIPCION, TVENTA, PCOSTO, PVENTA, DEPT, PFINAL, USA_INVENTARIO)
            VALUES (@id, @codigo, @nombre, 'U', @costo, @precio, @depto, @precio, 't')
            """, "id", "codigo", "nombre", "costo", "precio", "depto"))
        await using (var existencia = Comando("INSERT INTO INVENTARIO_BALANCES (PRODUCTO_ID, CANTIDAD_ACTUAL, ALMACEN_ID) VALUES (@id, 100, 1)", "id"))
            for (var p = 1; p <= Productos; p++)
            {
                await FilaAsync(producto, p, $"P{p:D5}", $"Producto {p}", Math.Round(precios[p - 1] / 2, 2), precios[p - 1], 1 + p % Departamentos);
                await FilaAsync(existencia, p);
            }

        var tickets = 0;
        var articulos = 0;
        await using var ticket = Comando("""
            INSERT INTO VENTATICKETS (ID, FOLIO, CAJA_ID, CAJERO_ID, CREADO_EN, VENDIDO_EN, PAGADO_EN, SUBTOTAL, TOTAL, ESTA_ABIERTO, ESTA_CANCELADO,
                OPERACION_ID, TURNO_ID, NUMERO_ARTICULOS)
            VALUES (@id, @folio, 1, 1, @creado, @vendido, @vendido, @total, @total, 'f', 'f', 1, 1, @n)
            """, "id", "folio", "creado", "vendido", "total", "n");
        await using var articulo = Comando("""
            INSERT INTO VENTATICKETS_ARTICULOS (ID, TICKET_ID, PRODUCTO_CODIGO, PRODUCTO_NOMBRE, CANTIDAD, GANANCIA, DEPARTAMENTO_ID, PAGADO_EN,
                PRECIO_USADO, PRECIO_FINAL, TOTAL_ARTICULO, USA_MAYOREO)
            VALUES (@id, @ticket, @codigo, @nombre, @cantidad, @ganancia, @depto, @pagado, @precio, @precio, @total, 'f')
            """, "id", "ticket", "codigo", "nombre", "cantidad", "ganancia", "depto", "pagado", "precio", "total");
        await using var devolucion = Comando("INSERT INTO DEVOLUCIONES (ID, TICKET_ID, DEVUELTO_EN, TOTAL_DEVUELTO) VALUES (@id, @ticket, @devuelto, 0)",
            "id", "ticket", "devuelto");
        var devoluciones = 0;
        for (var dia = hasta.Date.AddDays(-365); dia <= hasta.Date; dia = dia.AddDays(1))
            for (var i = 0; i < porDia; i++)
            {
                // De 9:00 a 20:00, y nada después de «hasta».
                var vendido = dia.AddHours(9).AddSeconds(azar.Next(11 * 3600));
                if (vendido >= hasta)
                    continue;
                var id = ++tickets;
                var total = 0.0;
                var n = azar.Next(1, 6);
                for (var a = 0; a < n; a++)
                {
                    var p = azar.Next(1, Productos + 1);
                    var cantidad = azar.Next(1, 4);
                    var importe = Math.Round(cantidad * precios[p - 1], 2);
                    total += importe;
                    await FilaAsync(articulo, ++articulos, id, $"P{p:D5}", $"Producto {p}", cantidad, Math.Round(importe / 2, 2), 1 + p % Departamentos,
                        vendido, precios[p - 1], importe);
                }
                await FilaAsync(ticket, id, id, vendido.AddMinutes(-1), vendido, Math.Round(total, 2), n);
                if (id % 200 == 0)
                    await FilaAsync(devolucion, ++devoluciones, id, vendido.AddDays(1) < hasta ? vendido.AddDays(1) : hasta);
            }
        await tx.CommitAsync();
        await tx.DisposeAsync();
        await e.EjecutarAsync("SET STATISTICS INDEX IDX_VT_FECHA");
        await e.EjecutarAsync("SET STATISTICS INDEX VENTATICKETS_ARTICULOS_IDX1");
        return (tickets, articulos);
    }

    [FactDeMedicionDelHistorial]
    public async Task Una_vuelta_con_el_tramo_de_14_dias_en_una_base_grande()
    {
        var porDia = int.TryParse(Environment.GetEnvironmentVariable("MEDIR_HISTORIAL"), out var n) && n > 0 ? n : 300;
        await using var e = await EleventaDePrueba.CrearAsync();
        var reloj = Stopwatch.StartNew();
        var (tickets, articulos) = await LlenarAsync(e, porDia, HoraMexico.ALocal(DateTime.UtcNow).AddMinutes(-30));
        salida.WriteLine($"Base de eleventa: {tickets:N0} tickets, {articulos:N0} artículos, {Productos:N0} productos ({porDia} tickets por día), "
            + $"llenada en {reloj.Elapsed.TotalSeconds:N0} s.");

        // La base del POS como la deja importar-eleventa con el catálogo (sin tickets: el historial lo trae la lectura).
        var opciones = BaseDeDatos.Opciones(ArchivosDePrueba.Cadena(_base));
        await using (var db = new PosDbContext(opciones))
        {
            await BaseDeDatos.PrepararAsync(db);
            await GuardadoLote.GuardarAsync(ImportadorEleventa.Importar(await LectorEleventa.LeerCatalogoAsync(e.Servidor)), db);
        }

        // La lectura de siempre (solo el catálogo), para comparar.
        var deSiempre = new List<double>();
        for (var i = 0; i < 3; i++)
        {
            reloj.Restart();
            await LectorEleventa.LeerCatalogoAsync(e.Servidor, (ConsultaDelPiloto?)null, (ConsultaDelHistorial?)null);
            deSiempre.Add(reloj.Elapsed.TotalSeconds);
        }
        salida.WriteLine($"La lectura de siempre (catálogo): {deSiempre.Min():N2} a {deSiempre.Max():N2} s.");

        for (var vuelta = 1; ; vuelta++)
        {
            await using var db = new PosDbContext(opciones);
            var ahora = DateTime.UtcNow;
            var consulta = (await HistorialPorTramos.VueltaAsync(db, 14, ahora))!;
            var completo = consulta.Marca is { LlegoAlInicio: true };
            reloj.Restart();
            var datos = await LectorEleventa.LeerCatalogoAsync(e.Servidor, null, consulta.Consulta);
            var leer = reloj.Elapsed.TotalSeconds;
            reloj.Restart();
            var r = await HistorialPorTramos.AplicarAsync(db, consulta, datos, [], ahora, DateTime.UtcNow);
            var aplicar = reloj.Elapsed.TotalSeconds;
            salida.WriteLine($"Vuelta {vuelta}{(completo ? " (ya completo)" : "")}: {datos.Historial!.Tickets.Count:N0} tickets leídos; leer {leer:N2} s "
                + $"(con el catálogo), aplicar {aplicar:N2} s; {r}.");
            if (completo || vuelta > 40)
                break;
        }
        await using (var db = new PosDbContext(opciones))
        {
            var marca = await db.HistorialesDeEleventa.SingleAsync();
            salida.WriteLine($"Marca: desde {HoraMexico.ALocal(marca.CompletoDesdeUtc):yyyy-MM-dd}, llegó al inicio: {marca.LlegoAlInicio}; "
                + $"{await db.VentasHistoricas.CountAsync():N0} ventas en el historial.");
        }
    }
}
