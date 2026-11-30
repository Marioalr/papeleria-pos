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
            await db.Set<TrabajoImpresion>().ExecuteUpdateAsync(u => u.SetProperty(t => t.NumeroDelDia, (int?)null));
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

    private static string Texto(Guid id) => id.ToString().ToUpperInvariant();
}
