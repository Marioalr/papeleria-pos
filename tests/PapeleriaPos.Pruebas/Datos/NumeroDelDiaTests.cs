using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Datos;
using PapeleriaPos.Impresiones;

namespace PapeleriaPos.Pruebas.Datos;

/// <summary>
/// «Impresión N» (paso 3b de la 6.1): el consecutivo del día (hora de México) en la sucursal, fijado al registrar la fila y que
/// ya no cambia. Una que llega tarde toma el que sigue aunque su hora sea anterior. Lo de Control Print lleva el mismo número en
/// el historial y en lo cobrado. Las filas de antes lo reciben una sola vez, en orden de hora y luego de llave.
/// </summary>
public sealed class NumeroDelDiaTests : IAsyncLifetime
{
    private BaseEnMemoria _base = null!;
    private readonly Guid _matriz = Guid.NewGuid();
    private readonly Guid _centro = Guid.NewGuid();

    /// <summary>El 30 de noviembre de 2026 en México (UTC-6): de las 06:00 UTC del 30 a las 06:00 UTC del 1.</summary>
    private static DateTime El30(int hora, int minuto = 0) => new DateTime(2026, 11, 30, 6, 0, 0, DateTimeKind.Utc).AddHours(hora).AddMinutes(minuto);

    public async Task InitializeAsync()
    {
        _base = await BaseEnMemoria.CrearAsync();
        // Sin cajas, ventas ni sucursales de verdad: aquí solo importa el número.
        await using var db = _base.Contexto();
        await db.Database.ExecuteSqlRawAsync("PRAGMA foreign_keys = OFF");
    }

    public async Task DisposeAsync() => await _base.DisposeAsync();

    private TrabajoImpresion Trabajo(DateTime impreso, Guid? sucursal = null, Guid? id = null) => new()
    {
        Id = id ?? Guid.NewGuid(), SucursalId = sucursal ?? _matriz, CajaId = Guid.NewGuid(), Pc = "CAJA1", Cola = "Cola", Documento = "Tarea.pdf",
        ImpresoUtc = impreso, Tamano = "Carta", TipoPapel = "Bond", Calidad = "Normal", DetalleJson = "{}",
    };

    private TrabajoHistorialControlPrint DelHistorial(long trabajo, DateTime detectado) => new()
    {
        SucursalId = _matriz, TrabajoId = trabajo, DetectadoUtc = detectado, Documento = "recibo.pdf", Pc = "PRINCIPAL", Estado = "Impreso", Cobro = "PorCobrar",
    };

    private TrabajoControlPrintCobrado Cobrado(long trabajo, DateTime detectado) => new()
    {
        SucursalId = _matriz, TrabajoId = trabajo, DetectadoUtc = detectado, VentaId = Guid.NewGuid(), Documento = "recibo.pdf", Pc = "PRINCIPAL",
        CobradoUtc = detectado,
    };

    private async Task Guardar(params object[] filas)
    {
        await using var db = _base.Contexto();
        db.AddRange(filas);
        await db.SaveChangesAsync();
    }

    private async Task<int?> NumeroAsync<T>(Guid id) where T : class
    {
        await using var db = _base.Contexto();
        return await db.Set<T>().Where(t => EF.Property<Guid>(t, "Id") == id).Select(t => EF.Property<int?>(t, "NumeroDelDia")).SingleAsync();
    }

    [Fact]
    public async Task Se_fija_al_registrar_por_sucursal_y_dia_y_la_que_llega_tarde_toma_el_que_sigue()
    {
        var (a, b) = (Trabajo(El30(9)), Trabajo(El30(10)));
        await Guardar(a, b);
        // Llega tarde una de las 8, y otra a las 23:30 (ya el 1 de diciembre en UTC, pero el 30 en México).
        var (tarde, noche) = (Trabajo(El30(8)), Trabajo(El30(23, 30)));
        await Guardar(tarde);
        await Guardar(noche);
        var (otraSucursal, otroDia) = (Trabajo(El30(9), _centro), Trabajo(El30(24, 30)));
        await Guardar(otraSucursal, otroDia);

        Assert.Equal(1, await NumeroAsync<TrabajoImpresion>(a.Id));
        Assert.Equal(2, await NumeroAsync<TrabajoImpresion>(b.Id));
        Assert.Equal(3, await NumeroAsync<TrabajoImpresion>(tarde.Id));
        Assert.Equal(4, await NumeroAsync<TrabajoImpresion>(noche.Id));
        Assert.Equal(1, await NumeroAsync<TrabajoImpresion>(otraSucursal.Id));
        Assert.Equal(1, await NumeroAsync<TrabajoImpresion>(otroDia.Id));
        Assert.Equal("Impresión 4", NumeroDelDia.Impresion(4));
    }

    [Fact]
    public async Task Un_cambio_despues_no_lo_mueve()
    {
        var a = Trabajo(El30(9));
        await Guardar(a);
        await using (var db = _base.Contexto())
        {
            var guardado = await db.Set<TrabajoImpresion>().SingleAsync(t => t.Id == a.Id);
            guardado.Cobro = EstadoCobroImpresion.Cobrada;
            guardado.ImpresoUtc = El30(1);
            await db.SaveChangesAsync();
        }
        await Guardar(Trabajo(El30(0, 30)));

        Assert.Equal(1, await NumeroAsync<TrabajoImpresion>(a.Id));
    }

    [Fact]
    public async Task Lo_de_Control_Print_lleva_el_mismo_numero_en_el_historial_y_en_lo_cobrado()
    {
        var (h7, h8) = (DelHistorial(7, El30(9)), DelHistorial(8, El30(10)));
        await Guardar(h7, h8);
        // El #8 se cobra: copia el del historial. El #9 se cobra antes de estar en el historial: toma el siguiente, y el
        // historial, al llegar, copia el suyo. El #7 de otro día (un Control Print reinstalado) es otro trabajo.
        var (c8, c9) = (Cobrado(8, El30(10)), Cobrado(9, El30(11)));
        await Guardar(c8, c9);
        var (h9, h7OtroDia) = (DelHistorial(9, El30(11)), DelHistorial(7, El30(30)));
        await Guardar(h9, h7OtroDia);

        Assert.Equal(1, await NumeroAsync<TrabajoHistorialControlPrint>(h7.Id));
        Assert.Equal(2, await NumeroAsync<TrabajoHistorialControlPrint>(h8.Id));
        Assert.Equal(2, await NumeroAsync<TrabajoControlPrintCobrado>(c8.Id));
        Assert.Equal(3, await NumeroAsync<TrabajoControlPrintCobrado>(c9.Id));
        Assert.Equal(3, await NumeroAsync<TrabajoHistorialControlPrint>(h9.Id));
        Assert.Equal(1, await NumeroAsync<TrabajoHistorialControlPrint>(h7OtroDia.Id));
    }

    [Fact]
    public async Task Las_cotizaciones_llevan_su_propio_contador()
    {
        await Guardar(Trabajo(El30(9)));
        var cotizacion = new CotizacionImpresion
        {
            SucursalId = _matriz, CreadaUtc = El30(9), ModificadaUtc = El30(9), VenceUtc = El30(10), Documento = "Tarea.pdf", Tamano = "Carta",
            TipoPapel = "Bond", Calidad = "Normal",
        };
        await Guardar(cotizacion);

        Assert.Equal(1, await NumeroAsync<CotizacionImpresion>(cotizacion.Id));
    }

    [Fact]
    public async Task Las_de_antes_lo_reciben_una_vez_en_orden_de_hora_y_luego_de_llave()
    {
        // Como las deja la migración: escritas sin número.
        var ids = Enumerable.Range(0, 4).Select(_ => Guid.NewGuid()).Order().ToList();
        var (primera, empateA, empateB, ultima) = (Trabajo(El30(8), id: ids[3]), Trabajo(El30(9), id: ids[2]), Trabajo(El30(9), id: ids[1]),
            Trabajo(El30(12), id: ids[0]));
        await Guardar(primera, empateA, empateB, ultima);
        await using (var db = _base.Contexto())
        {
            await db.Set<TrabajoImpresion>().ExecuteUpdateAsync(u => u.SetProperty(t => t.NumeroDelDia, (int?)null).SetProperty(t => t.DiaDelNumero, (DateOnly?)null));
            await db.Database.ExecuteSqlRawAsync("DELETE FROM \"Secuencias\" WHERE \"Nombre\" LIKE 'impresion:%'");
        }

        await using (var db = _base.Contexto())
        {
            Assert.Equal(4, await NumeroDelDia.NumerarLasQueFaltanAsync(db));
            Assert.Equal(0, await NumeroDelDia.NumerarLasQueFaltanAsync(db));
        }

        var (menor, mayor) = string.CompareOrdinal(Texto(empateA.Id), Texto(empateB.Id)) < 0 ? (empateA, empateB) : (empateB, empateA);
        Assert.Equal(1, await NumeroAsync<TrabajoImpresion>(primera.Id));
        Assert.Equal(2, await NumeroAsync<TrabajoImpresion>(menor.Id));
        Assert.Equal(3, await NumeroAsync<TrabajoImpresion>(mayor.Id));
        Assert.Equal(4, await NumeroAsync<TrabajoImpresion>(ultima.Id));
        // Y la siguiente sigue el contador.
        var nueva = Trabajo(El30(7));
        await Guardar(nueva);
        Assert.Equal(5, await NumeroAsync<TrabajoImpresion>(nueva.Id));
    }

    /// <summary>
    /// Un guardado que falla regresa los contadores con su transacción, y la fila vuelve a quedar sin número (revisión del PR #286):
    /// si se quedara con el suyo, el reintento lo guardaría y la siguiente impresión repetiría ese mismo número.
    /// </summary>
    [Fact]
    public async Task Un_guardado_que_falla_no_se_queda_con_el_numero()
    {
        var falla = new FallaUnaVez();
        var trabajo = Trabajo(El30(9));
        await using (var db = _base.Contexto(falla))
        {
            db.Add(trabajo);
            await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
            Assert.Null(trabajo.NumeroDelDia);
            await db.SaveChangesAsync();
        }
        var siguiente = Trabajo(El30(10));
        await Guardar(siguiente);

        Assert.Equal(1, await NumeroAsync<TrabajoImpresion>(trabajo.Id));
        Assert.Equal(2, await NumeroAsync<TrabajoImpresion>(siguiente.Id));
    }

    private sealed class FallaUnaVez : Microsoft.EntityFrameworkCore.Diagnostics.SaveChangesInterceptor
    {
        private bool _fallo;

        public override ValueTask<Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int>> SavingChangesAsync(
            Microsoft.EntityFrameworkCore.Diagnostics.DbContextEventData eventData, Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            if (!_fallo)
            {
                _fallo = true;
                throw new InvalidOperationException("Falla de prueba.");
            }
            return base.SavingChangesAsync(eventData, result, cancellationToken);
        }
    }

    /// <summary>
    /// El servicio y Herramientas pueden numerar las de antes a la vez, en dos conexiones a la misma base (revisión del PR #286):
    /// el segundo espera el candado y ya no encuentra ninguna sin número, así que nadie numera dos veces.
    /// </summary>
    [Fact]
    public async Task Dos_que_numeran_las_de_antes_a_la_vez_no_las_numeran_dos_veces()
    {
        var ruta = Path.Combine(Path.GetTempPath(), $"numero-del-dia-{Guid.NewGuid():N}.db");
        var cadena = $"Data Source={ruta}";
        try
        {
            await using (var db = new PosDbContext(BaseDeDatos.Opciones(cadena)))
            {
                await BaseDeDatos.PrepararAsync(db);
                await db.Database.OpenConnectionAsync();
                await db.Database.ExecuteSqlRawAsync("PRAGMA foreign_keys = OFF");
                db.AddRange(Enumerable.Range(0, 40).Select(i => Trabajo(El30(8, i))));
                await db.SaveChangesAsync();
                await db.Set<TrabajoImpresion>().ExecuteUpdateAsync(u => u.SetProperty(t => t.NumeroDelDia, (int?)null).SetProperty(t => t.DiaDelNumero, (DateOnly?)null));
                await db.Database.ExecuteSqlRawAsync("DELETE FROM \"Secuencias\" WHERE \"Nombre\" LIKE 'impresion:%'");
            }

            async Task<int> NumerarAsync()
            {
                await using var db = new PosDbContext(BaseDeDatos.Opciones(cadena));
                return await NumeroDelDia.NumerarLasQueFaltanAsync(db);
            }
            var numeradas = await Task.WhenAll(Task.Run(NumerarAsync), Task.Run(NumerarAsync), Task.Run(NumerarAsync));

            Assert.Equal(40, numeradas.Sum());
            await using var lectura = new PosDbContext(BaseDeDatos.Opciones(cadena));
            var numeros = await lectura.Set<TrabajoImpresion>().Select(t => t.NumeroDelDia).ToListAsync();
            Assert.Equal(Enumerable.Range(1, 40).Select(n => (int?)n), numeros.Order());
            Assert.Equal(40, await lectura.Secuencias.Where(s => s.Nombre.StartsWith("impresion:")).Select(s => s.Valor).SingleAsync());
        }
        finally
        {
            ArchivosDePrueba.BorrarBase(ruta);
        }
    }

    /// <summary>
    /// El día del contador se guarda con el número (revisión del PR #286): el central no lo recalcula de la hora. Las que ya tenían
    /// número de antes de guardar el día lo reciben una vez, sin cambiar su número ni subir el contador.
    /// </summary>
    [Fact]
    public async Task El_dia_se_guarda_con_el_numero_y_las_de_antes_lo_reciben_sin_cambiar_de_numero()
    {
        // 23:30 del 30 en México: ya es el 1 en UTC, y su día sigue siendo el 30. La otra ya es del 1 en México.
        var noche = Trabajo(El30(23, 30));
        var otra = Trabajo(El30(24));
        await Guardar(noche, otra);
        await using (var db = _base.Contexto())
        {
            var dias = await db.Set<TrabajoImpresion>().OrderBy(t => t.ImpresoUtc).Select(t => new { t.NumeroDelDia, t.DiaDelNumero }).ToListAsync();
            Assert.Equal([new { NumeroDelDia = (int?)1, DiaDelNumero = (DateOnly?)new DateOnly(2026, 11, 30) },
                new { NumeroDelDia = (int?)1, DiaDelNumero = (DateOnly?)new DateOnly(2026, 12, 1) }], dias);
            // Como las deja la migración DiaDelNumero: con número y sin día.
            await db.Set<TrabajoImpresion>().ExecuteUpdateAsync(u => u.SetProperty(t => t.DiaDelNumero, (DateOnly?)null));
        }

        await using (var db = _base.Contexto())
            Assert.Equal(2, await NumeroDelDia.NumerarLasQueFaltanAsync(db));

        Assert.Equal(1, await NumeroAsync<TrabajoImpresion>(noche.Id));
        await using (var db = _base.Contexto())
        {
            Assert.Equal(new DateOnly(2026, 11, 30), await db.Set<TrabajoImpresion>().Where(t => t.Id == noche.Id).Select(t => t.DiaDelNumero).SingleAsync());
            Assert.Equal(1, await db.Secuencias.Where(s => s.Nombre == NumeroDelDia.Contador("impresion", _matriz, noche.ImpresoUtc)).Select(s => s.Valor).SingleAsync());
        }
    }

    /// <summary>Lo que el arranque busca cada vez va por el índice parcial de las que faltan, no recorre las tablas (revisión del PR #286).</summary>
    [Theory]
    [InlineData("TrabajosImpresion")]
    [InlineData("HistorialControlPrint")]
    [InlineData("TrabajosControlPrintCobrados")]
    [InlineData("CotizacionesImpresion")]
    public async Task Las_que_faltan_se_buscan_por_su_indice(string tabla)
    {
        await using var db = _base.Contexto();
        var conexion = db.Database.GetDbConnection();
        await db.Database.OpenConnectionAsync();
        await using var comando = conexion.CreateCommand();
        comando.CommandText = $"EXPLAIN QUERY PLAN SELECT 1 FROM \"{tabla}\" WHERE \"DiaDelNumero\" IS NULL LIMIT 1";
        await using var lector = await comando.ExecuteReaderAsync();
        var plan = new List<string>();
        while (await lector.ReadAsync())
            plan.Add(lector.GetString(3));
        Assert.Contains(plan, p => p.Contains($"IX_{tabla}_SinNumero", StringComparison.Ordinal));
    }

    private static string Texto(Guid id) => id.ToString().ToUpperInvariant();
}
