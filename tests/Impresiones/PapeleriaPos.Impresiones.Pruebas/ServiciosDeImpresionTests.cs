using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Impresiones.Contratos;
using PapeleriaPos.Impresiones.Datos;

namespace PapeleriaPos.Impresiones.Pruebas;

/// <summary>
/// Marcar impresiones como servicio (2026-11-28; docs/propuestas/servicios-en-las-impresiones.md): solo para medir. Se siguen cobrando como
/// impresiones, con lo cobrado repartido entre ellas; quitarlo regresa su precio; lo cobrado ya no cambia. Y el historial de Control Print,
/// traído de una recopilación para consultar.
/// </summary>
public sealed class ServiciosDeImpresionTests : IAsyncLifetime
{
    private BaseDelModulo _base = null!;

    private DateTime Ahora => _base.Pos.Hora.Ahora.UtcDateTime;

    public async Task InitializeAsync() => _base = await BaseDelModulo.CrearAsync();

    public async Task DisposeAsync() => await _base.DisposeAsync();

    private RegistroServiciosDeImpresion Servicios(DbContext db) => new(db, _base.Pos);

    private static TrabajoMedidoDto Trabajo(CajaDelPos caja, string documento, DateTime impresoUtc, int paginas = 1) =>
        new(Guid.NewGuid(), caja.Id, null, "CAJA2", "EPSON WF-6590 Series", 12, documento, "caja", impresoUtc, EstadoTrabajo.Impreso,
            new AjustesTrabajoDto("Standard", "Plain", "NorthAmericaLetter", 215.9, 279.4, false, false, 1, 1, true),
            [.. Enumerable.Range(0, paginas).Select(_ => new CoberturaPaginaDto(0, 0, 0, 0.08, 0.08, 93.5, false))], true, null, null,
            impresoUtc.AddSeconds(-15));

    private async Task<List<TrabajoImpresion>> ImprimirAsync(params (string Documento, int Paginas)[] documentos)
    {
        var caja = _base.Pos.NuevaCaja("Caja 2");
        var lista = new List<TrabajoImpresion>();
        await using var db = _base.Contexto();
        foreach (var (documento, paginas) in documentos)
            lista.Add(await _base.Registro(db).RegistrarAsync(Trabajo(caja, documento, Ahora, paginas)));
        return lista;
    }

    private async Task<TrabajoImpresion> LeerAsync(Guid id)
    {
        await using var db = _base.Contexto();
        return await db.Set<TrabajoImpresion>().AsNoTracking().SingleAsync(t => t.Id == id);
    }

    [Fact]
    public void Lo_cobrado_se_reparte_por_el_precio_de_impresion_y_siempre_suma_lo_mismo()
    {
        Assert.Equal([750, 250], ServicioDeImpresion.Repartir(1000, [300, 100]));
        // Lo que sobra del redondeo, a la primera.
        Assert.Equal([334, 333, 333], ServicioDeImpresion.Repartir(1000, [100, 100, 100]));
        // Sin precio de impresión, por partes iguales.
        Assert.Equal([500, 500], ServicioDeImpresion.Repartir(1000, [0, 0]));
        Assert.Equal(1999, ServicioDeImpresion.Repartir(1999, [7, 13, 1]).Sum());
    }

    [Fact]
    public async Task Marcar_reparte_lo_cobrado_guarda_como_eran_y_quitarlo_regresa_el_precio()
    {
        var (curp, acta) = (await ImprimirAsync(("curp_GOMA800101HPLRRN09.pdf", 1), ("Tesis.pdf", 3))) is var l ? (l[0], l[1]) : default;
        var precios = (curp.PrecioCentavos, acta.PrecioCentavos);
        var usuario = Guid.NewGuid();
        List<TrabajoImpresion> marcadas;
        await using (var db = _base.Contexto())
            marcadas = await Servicios(db).MarcarAsync(PosDePrueba.Sucursal,
                new SolicitudServicioImpresion(usuario, [acta.Id, curp.Id], "otro", "  registro de cita ", 5000));
        Assert.Equal(5000, marcadas.Sum(t => t.PrecioCentavos));
        var deCurp = await LeerAsync(curp.Id);
        Assert.Equal(precios.Item1, deCurp.PrecioSinServicioCentavos);
        Assert.Equal(precios.Item1, deCurp.PrecioDeLaImpresionCentavos);
        await using (var db = _base.Contexto())
        {
            var servicio = await db.Set<ServicioDeImpresion>().SingleAsync();
            Assert.Equal(("otro", "Otro servicio", "registro de cita", 5000L), (servicio.Clave, servicio.Nombre, servicio.Nota, servicio.CobradoCentavos));
            Assert.Equal(precios.Item1 + precios.Item2, servicio.PrecioImpresionCentavos);
            // F2 sugería la CURP por el nombre de la primera: queda, para ver qué tanto acierta.
            Assert.Equal(("curp", usuario, Ahora), (servicio.Sugerido, servicio.UsuarioId, servicio.MarcadoUtc));
        }

        // Ya marcada, «no vendida», «solo lo que salió» y «lo cotizado» piden quitarlo antes.
        await using (var db = _base.Contexto())
        {
            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                _base.Registro(db).NoVendidaAsync(curp.Id, new SolicitudNoVendida(usuario, MotivoNoVendida.SalioMal, null)));
            Assert.Equal(TrabajoImpresion.ConServicio, ex.Message);
        }

        // Marcar una de ellas en otro servicio quita el de antes completo: la otra vuelve a su precio.
        await using (var db = _base.Contexto())
            await Servicios(db).MarcarAsync(PosDePrueba.Sucursal, new SolicitudServicioImpresion(usuario, [curp.Id], "curp", null, 1000));
        Assert.Equal(1000, (await LeerAsync(curp.Id)).PrecioCentavos);
        var deActa = await LeerAsync(acta.Id);
        Assert.Equal((precios.Item2, null, null), (deActa.PrecioCentavos, deActa.ServicioId, deActa.PrecioSinServicioCentavos));
        await using (var db = _base.Contexto())
            Assert.Equal("curp", (await db.Set<ServicioDeImpresion>().SingleAsync()).Clave);

        // Quitarlo: su precio de impresión.
        Guid id;
        await using (var db = _base.Contexto())
            id = (await db.Set<ServicioDeImpresion>().SingleAsync()).Id;
        await using (var db = _base.Contexto())
            await Servicios(db).QuitarAsync(PosDePrueba.Sucursal, id);
        deCurp = await LeerAsync(curp.Id);
        Assert.Equal((precios.Item1, null), (deCurp.PrecioCentavos, deCurp.ServicioId));
        await using (var db = _base.Contexto())
            Assert.Empty(await db.Set<ServicioDeImpresion>().ToListAsync());
    }

    [Fact]
    public async Task Se_cobra_como_impresion_con_lo_cobrado_y_ya_cobrado_no_se_quita()
    {
        var curp = (await ImprimirAsync(("curp.pdf", 1)))[0];
        await using (var db = _base.Contexto())
            await Servicios(db).MarcarAsync(PosDePrueba.Sucursal, new SolicitudServicioImpresion(Guid.NewGuid(), [curp.Id], "curp", null, 1000));
        await using (var db = _base.Contexto())
        {
            var paraCobrar = await _base.EnLaVenta(db).ParaCobrarAsync(PosDePrueba.Sucursal, [curp.Id]);
            Assert.Equal(1000, paraCobrar.Single().PrecioCentavos);
            paraCobrar.Single().Cobrar(Guid.NewGuid(), Ahora);
            await db.SaveChangesAsync();
        }
        Guid id;
        await using (var db = _base.Contexto())
            id = (await db.Set<ServicioDeImpresion>().SingleAsync()).Id;
        await using (var db = _base.Contexto())
        {
            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => Servicios(db).QuitarAsync(PosDePrueba.Sucursal, id));
            Assert.Contains("ya se cobró", ex.Message);
        }
    }

    [Theory]
    [InlineData("", 1000, "Elige qué servicio fue.")]
    [InlineData("curp", 0, "Escribe cuánto se cobró.")]
    [InlineData("curp", 1_000_001, "Eso es demasiado para un servicio: revisa la cantidad.")]
    public async Task Sin_servicio_o_sin_lo_cobrado_no_se_marca(string clave, long cobrado, string mensaje)
    {
        var curp = (await ImprimirAsync(("curp.pdf", 1)))[0];
        await using var db = _base.Contexto();
        var ex = await Assert.ThrowsAsync<ArgumentException>(() =>
            Servicios(db).MarcarAsync(PosDePrueba.Sucursal, new SolicitudServicioImpresion(Guid.NewGuid(), [curp.Id], clave, null, cobrado)));
        Assert.Equal(mensaje, ex.Message);
    }

    [Fact]
    public async Task El_historial_de_Control_Print_se_trae_de_la_recopilacion_y_otra_vez_se_pone_al_dia()
    {
        var ruta = Path.Combine(Path.GetTempPath(), $"recopilacion-{Guid.NewGuid():N}.db");
        try
        {
            await using (var c = new SqliteConnection($"Data Source={ruta};Pooling=False"))
            {
                await c.OpenAsync();
                var cmd = c.CreateCommand();
                cmd.CommandText = """
                    CREATE TABLE trabajos (id INTEGER, detectado_utc TEXT, documento TEXT, pc_origen TEXT, impresora TEXT, estado TEXT, paginas INTEGER,
                      copias INTEGER, caras INTEGER, caras_color INTEGER, hojas INTEGER, tamano_papel TEXT, tipo_papel TEXT, precio_a_cobrar REAL,
                      costo_total REAL, cobro TEXT);
                    INSERT INTO trabajos VALUES (1, '2026-09-26T22:39:40.3100000Z', 'curp_GOMA800101HPLRRN09.pdf', 'PRINCIPAL', 'NUEVA', 'Impreso', 1, 1, 1, 1, 1,
                      'Carta', 'Plain', 3.0, 0.526, 'PorCobrar');
                    INSERT INTO trabajos VALUES (2, '2026-09-26T23:18:57.7920000Z', 'Tesis.pdf', 'PRINCIPAL', 'NUEVA', 'Impreso', 8, 1, 8, 7, 8, 'Carta', 'Plain',
                      57.0, 11.2088, 'Cobrado');
                    """;
                await cmd.ExecuteNonQueryAsync();
            }
            var leidos = HistorialDeControlPrint.Leer(ruta);
            Assert.Equal([300L, 5700L], leidos.Select(t => t.PrecioCentavos));
            Assert.Equal(new DateTime(2026, 9, 26, 22, 39, 40, 310, DateTimeKind.Utc), leidos[0].DetectadoUtc);
            await using (var db = _base.Contexto())
                Assert.Equal((2, 0), (await HistorialDeControlPrint.GuardarAsync(db, PosDePrueba.Sucursal, leidos, Ahora)) is var r ? (r.Nuevos, r.AlDia) : default);
            // Otra vez (una recopilación más nueva): se ponen al día, no se repiten.
            await using (var db = _base.Contexto())
                Assert.Equal((0, 2), (await HistorialDeControlPrint.GuardarAsync(db, PosDePrueba.Sucursal, HistorialDeControlPrint.Leer(ruta), Ahora)) is var r
                    ? (r.Nuevos, r.AlDia) : default);
            await using (var db = _base.Contexto())
            {
                var guardados = await db.Set<TrabajoHistorialControlPrint>().OrderBy(h => h.TrabajoId).ToListAsync();
                Assert.Equal(2, guardados.Count);
                Assert.Equal(("PRINCIPAL", "NUEVA", 7, 1121L, "Cobrado"),
                    (guardados[1].Pc, guardados[1].Cola, guardados[1].CarasColor, guardados[1].CostoCentavos, guardados[1].Cobro));
            }
        }
        finally
        {
            File.Delete(ruta);
        }
    }

    [Fact]
    public void Un_archivo_que_no_es_recopilacion_lo_dice()
    {
        var ruta = Path.Combine(Path.GetTempPath(), $"otra-{Guid.NewGuid():N}.db");
        try
        {
            using (var c = new SqliteConnection($"Data Source={ruta};Pooling=False"))
            {
                c.Open();
                var cmd = c.CreateCommand();
                cmd.CommandText = "CREATE TABLE otra (x INTEGER)";
                cmd.ExecuteNonQuery();
            }
            Assert.Contains("no es una recopilación", Assert.Throws<InvalidOperationException>(() => HistorialDeControlPrint.Leer(ruta)).Message);
        }
        finally
        {
            File.Delete(ruta);
        }
    }
}
