using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Datos;
using PapeleriaPos.Datos.Importacion;
using PapeleriaPos.Eleventa;
using PapeleriaPos.Eleventa.Importacion;
using PapeleriaPos.Herramientas.Eleventa;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Control;
using PapeleriaPos.Nucleo.Historico;
using PapeleriaPos.Nucleo.Importacion;
using PapeleriaPos.Nucleo.Turnos;
using PapeleriaPos.Nucleo.Usuarios;
using PapeleriaPos.Nucleo.Ventas;
using PapeleriaPos.Pruebas.Datos;

namespace PapeleriaPos.Pruebas.Eleventa;

/// <summary>
/// Lo cobrado en eleventa, al historial poco a poco (auditoría 2, D12): por tramos, sin huecos, sin las ventas que escribió el puente y
/// con la marca de hasta dónde está completo. Sin Firebird: eleventa es una lista de tickets y la lectura trae de ella lo que pide la
/// consulta, como el lector (contra el Firebird de prueba, en HistorialPorTramosConEleventaTests).
/// </summary>
public sealed class HistorialPorTramosTests : IAsyncDisposable
{
    private BaseEnMemoria? _base;

    public async ValueTask DisposeAsync()
    {
        if (_base is not null)
            await _base.DisposeAsync();
    }

    /// <summary>Hora de la tienda de los dos tickets que ya estaban cuando se armó la base (el reloj de la base: 03/10/2026 12:00).</summary>
    private static readonly DateTime Antes = new(2026, 9, 20, 12, 0, 0);

    private const int CajaDelPuente = 4;

    private static FilaProducto Producto(int id, string codigo, string nombre, double precio) => new(id, codigo, nombre, 'U', 1, 10, precio, 0, 2, false);

    private static FilaLinea Linea(int ticket, string codigo, double cantidad, double precio) =>
        new(ticket, codigo, "Algo", cantidad, cantidad * precio, precio, precio / 3, 2, false);

    /// <summary>Un ticket de eleventa, de la principal si no se dice: lo abrió un momento antes de cobrarlo (sin la marca del puente).</summary>
    private static FilaTicket Ticket(int id, DateTime vendido, double total, bool cancelado = false, int caja = 1) =>
        new(id, id + 100, vendido, total, cancelado, vendido.AddMinutes(-1), caja);

    /// <summary>Eleventa: la goma ($15), el lápiz ($6) y sus tickets, con sus líneas y sus devoluciones (el ticket y cuándo).</summary>
    private sealed class Eleventa
    {
        public List<FilaTicket> Tickets { get; } = [new(10, 110, Antes, 15, false, Antes.AddMinutes(-1), 1), new(11, 111, Antes.AddHours(1), 12, false, Antes, 1)];
        public List<FilaLinea> Lineas { get; } = [Linea(10, "A1", 1, 15), Linea(11, "B2", 2, 6)];
        public List<(int Ticket, DateTime Devuelto)> Devoluciones { get; } = [];

        public void Agregar(FilaTicket t, params FilaLinea[] lineas)
        {
            Tickets.Add(t);
            Lineas.AddRange(lineas);
        }

        /// <summary>Lo que eleventa le baja a un ticket al devolver o cancelar: el ticket como queda y la devolución.</summary>
        public void Devolver(FilaTicket como, DateTime devuelto, params FilaLinea[] lineas)
        {
            Tickets[Tickets.FindIndex(t => t.Id == como.Id)] = como;
            Lineas.RemoveAll(l => l.TicketId == como.Id);
            Lineas.AddRange(lineas);
            Devoluciones.Add((como.Id, devuelto));
        }

        /// <summary>Lo que trae la lectura con esa consulta, como el lector: los tramos, lo devuelto desde la hora y el primer ticket.</summary>
        public DatosEleventa Leer(ConsultaDelHistorial c)
        {
            var leidos = Tickets.Where(t => t.VendidoEn is { } v && c.Tramos.Any(r => v >= r.Desde && (r.Hasta is null || v < r.Hasta))).ToList();
            if (c.DevolucionesDesde is { } desde)
                leidos.AddRange(Tickets.Where(t => Devoluciones.Any(d => d.Ticket == t.Id && d.Devuelto >= desde)));
            var tickets = leidos.DistinctBy(t => t.Id).OrderBy(t => t.Id).ToList();
            return new DatosEleventa
            {
                Departamentos = [new(2, "Papelería", true)],
                Productos = [Producto(1, "A1", "Goma", 15), Producto(2, "B2", "Lápiz", 6)],
                Existencias = [new(1, 50), new(2, 80)],
                Historial = new DatosDelHistorial
                {
                    Tickets = tickets,
                    Lineas = [.. Lineas.Where(l => tickets.Any(t => t.Id == l.TicketId))],
                    PrimerTicket = c.PrimerTicket ? Tickets.Min(t => t.VendidoEn) : null,
                },
            };
        }

        /// <summary>Todo, como lo lee importar-eleventa al armar la base.</summary>
        public DatosEleventa Todo() => new()
        {
            Departamentos = [new(2, "Papelería", true)],
            Productos = [Producto(1, "A1", "Goma", 15), Producto(2, "B2", "Lápiz", 6)],
            Existencias = [new(1, 50), new(2, 80)],
            Tickets = Tickets,
            Lineas = Lineas,
        };
    }

    private sealed record Mostrador(Caja Caja, Usuario Cajera, Turno Turno);

    /// <summary>La base de la tienda como la deja importar-eleventa (con los tickets 10 y 11) y, encima, la caja 2 con su turno abierto.</summary>
    private async Task<Mostrador> PilotoAsync(Eleventa e)
    {
        _base = await BaseEnMemoria.CrearAsync();
        await using (var importada = _base.Contexto())
            await GuardadoLote.GuardarAsync(ImportadorEleventa.Importar(e.Todo()), importada);
        await using var db = _base.Contexto();
        var caja = new Caja { Nombre = "Caja 2", Serie = "A", SucursalId = (await db.Sucursales.SingleAsync()).Id };
        var cajera = new Usuario { Nombre = "Ana", NombreUsuario = "ana" };
        cajera.EstablecerPin("1111");
        db.AddRange(caja, cajera);
        await db.SaveChangesAsync();
        await MigracionPermisos.AplicarAsync(db);
        return new Mostrador(caja, cajera, await new RegistroCaja(db).AbrirTurnoAsync(caja.Id, cajera.Id, 50000));
    }

    /// <summary>Una goma en efectivo en la caja 2, que entra a la bandeja con el cobro. Su marca en eleventa es cuándo se empezó.</summary>
    private async Task<Venta> VenderAsync(Mostrador m)
    {
        _base!.Reloj.Ahora = _base.Reloj.Ahora.AddMinutes(7);
        await using var db = _base.Contexto();
        var variante = await db.Variantes.Include(v => v.Producto)
            .SingleAsync(v => v.Id == db.CodigosBarras.Where(c => c.Codigo == "A1").Select(c => c.Presentacion!.VarianteId).Single());
        var venta = new Venta
        {
            SucursalId = m.Caja.SucursalId, CajaId = m.Caja.Id, TurnoId = m.Turno.Id, CajeroId = m.Cajera.Id, Serie = "A",
            CreadaUtc = _base.Reloj.Ahora.UtcDateTime.AddSeconds(-40).AddTicks(1_234_567),
        };
        venta.AgregarProducto(new ProductoEnVenta(variante.Id, variante.Producto!.Nombre, Impuesto.Iva16, UnidadBase.Pieza, true),
            await db.Presentaciones.SingleAsync(p => p.VarianteId == variante.Id && p.EsBase), Cantidad.Piezas(1),
            await db.Precios.Where(p => p.VarianteId == variante.Id).ToListAsync());
        db.EnviosAEleventa.Add(new EnvioAEleventa { Tipo = TipoEnvioEleventa.Venta, VentaId = venta.Id, CreadoUtc = _base.Reloj.Ahora.UtcDateTime });
        await new RegistroCaja(db).CobrarAsync(venta, [new CobroSolicitado(FormaPago.Efectivo, venta.TotalCentavos)]);
        return venta;
    }

    /// <summary>Lo que hizo la bandeja con la venta: entró a eleventa con ese número, se quedó sin él o se anotó a mano (a esa hora).</summary>
    private async Task EnvioAsync(Venta v, EstadoEnvioEleventa estado, int? ticket = null, DateTime? cuandoUtc = null)
    {
        await using var db = _base!.Contexto();
        var envio = await db.EnviosAEleventa.SingleAsync(e => e.Tipo == TipoEnvioEleventa.Venta && e.VentaId == v.Id);
        (envio.Estado, envio.Intentos, envio.TicketEleventa) = (estado, 1, ticket);
        if (estado is EstadoEnvioEleventa.Enviada or EstadoEnvioEleventa.AMano)
            envio.EnviadaUtc = cuandoUtc ?? _base.Reloj.Ahora.UtcDateTime;
        await db.SaveChangesAsync();
    }

    /// <summary>El ticket que escribió el puente con esa venta: su número y su marca (cuándo se empezó y se cobró aquí).</summary>
    private static FilaTicket TicketDe(Venta v, int id, int caja = CajaDelPuente) =>
        new(id, id + 100, AlSegundo(v.PagadaUtc!.Value), v.TotalCobradoCentavos / 100.0, false, RestauracionDeEleventa.Marca(v.CreadaUtc), caja);

    private static DateTime AlSegundo(DateTime utc)
    {
        var local = HoraMexico.ALocal(utc);
        return new DateTime(local.Ticks - local.Ticks % TimeSpan.TicksPerSecond);
    }

    /// <summary>Una hora de la tienda a tantos minutos de la del reloj.</summary>
    private DateTime Local(int minutos) => AlSegundo(_base!.Reloj.Ahora.UtcDateTime).AddMinutes(minutos);

    /// <summary>Una vuelta de la lectura: qué se pide según la marca, lo que trae de eleventa y lo que se aplica (14 días por vuelta).</summary>
    private async Task<(VueltaDelHistorial Vuelta, ResultadoDelHistorial Resultado)> VueltaAsync(Eleventa e, IReadOnlyCollection<int>? cajas = null)
    {
        var ahora = _base!.Reloj.Ahora.UtcDateTime;
        await using var db = _base.Contexto();
        var vuelta = await HistorialPorTramos.VueltaAsync(db, 14, ahora) ?? throw new InvalidOperationException("Sin vuelta del historial.");
        return (vuelta, await HistorialPorTramos.AplicarAsync(db, vuelta, e.Leer(vuelta.Consulta), cajas, ahora, ahora));
    }

    /// <summary>El historial de eleventa: cada ticket (su número en eleventa) con su venta.</summary>
    private async Task<Dictionary<int, VentaHistorica>> HistorialAsync()
    {
        await using var db = _base!.Contexto();
        var mapeos = await db.MapeosImportacion.Where(m => m.Origen == ImportadorEleventa.Origen && m.Entidad == nameof(VentaHistorica)).ToListAsync();
        var ventas = await db.VentasHistoricas.Include(v => v.Lineas).ToDictionaryAsync(v => v.Id);
        Assert.Equal(mapeos.Count, ventas.Count);
        return mapeos.ToDictionary(m => int.Parse(m.IdOrigen), m => ventas[m.IdNuevo]);
    }

    private async Task<HistorialDeEleventa> MarcaAsync()
    {
        await using var db = _base!.Contexto();
        return await db.HistorialesDeEleventa.SingleAsync();
    }

    [Fact]
    public async Task La_primera_vuelta_trae_hoy_y_dos_semanas_atras_y_la_orilla_de_abajo_baja_sola_hasta_el_primer_ticket()
    {
        var e = new Eleventa();
        await PilotoAsync(e);
        var hoy = HoraMexico.ALocal(_base!.Reloj.Ahora.UtcDateTime).Date;
        // Lo que se cobró en eleventa después de armar la base (el 28 y hoy), y uno de antes que la base no tenía.
        e.Agregar(Ticket(12, new DateTime(2026, 9, 28, 10, 0, 0), 30), Linea(12, "A1", 2, 15));
        e.Agregar(Ticket(13, hoy.AddHours(9), 6), Linea(13, "B2", 1, 6));
        e.Agregar(Ticket(14, new DateTime(2026, 9, 10, 17, 30, 0), 21), Linea(14, "A1", 1, 15), Linea(14, "B2", 1, 6));

        // La primera: hoy hacia adelante y dos semanas atrás, sin lo devuelto (no hay orilla de arriba todavía).
        var (primera, r1) = await VueltaAsync(e);
        Assert.Equal((hoy, (DateTime?)null), (primera.Adelante.Desde, primera.Adelante.Hasta));
        Assert.Equal((hoy.AddDays(-14), (DateTime?)hoy), (primera.Atras!.Desde, primera.Atras.Hasta));
        Assert.Equal((null, true), (primera.Consulta.DevolucionesDesde, primera.Consulta.PrimerTicket));
        Assert.Equal((2, 2, 0), (r1.Nuevos, r1.Iguales, r1.Actualizados));
        var marca = await MarcaAsync();
        Assert.Equal((HoraMexico.AUtc(hoy.AddDays(-14)), _base.Reloj.Ahora.UtcDateTime, false),
            (marca.CompletoDesdeUtc, marca.HastaUtc, marca.LlegoAlInicio));

        // La segunda: desde la orilla de arriba menos el margen (con lo devuelto desde ahí) y dos semanas más atrás, donde está el primero.
        _base.Reloj.Ahora = _base.Reloj.Ahora.AddMinutes(5);
        var (segunda, r2) = await VueltaAsync(e);
        var orilla = HoraMexico.ALocal(marca.HastaUtc) - HistorialPorTramos.MargenHaciaAdelante;
        Assert.Equal((orilla, (DateTime?)orilla), (segunda.Adelante.Desde, segunda.Consulta.DevolucionesDesde));
        Assert.Equal((hoy.AddDays(-28), (DateTime?)hoy.AddDays(-14)), (segunda.Atras!.Desde, segunda.Atras.Hasta));
        Assert.Equal((1, 0), (r2.Nuevos, r2.Iguales));
        marca = await MarcaAsync();
        Assert.Equal((HoraMexico.AUtc(hoy.AddDays(-28)), _base.Reloj.Ahora.UtcDateTime, true), (marca.CompletoDesdeUtc, marca.HastaUtc, marca.LlegoAlInicio));

        // Ya llegó al primer ticket: solo hacia adelante, y no vuelve a preguntar por el primero.
        _base.Reloj.Ahora = _base.Reloj.Ahora.AddMinutes(5);
        var (tercera, r3) = await VueltaAsync(e);
        Assert.Null(tercera.Atras);
        Assert.False(tercera.Consulta.PrimerTicket);
        Assert.Equal((0, 0), (r3.Nuevos, r3.Iguales));

        // Cada ticket de eleventa una vez, con su total.
        var historial = await HistorialAsync();
        Assert.Equal([10, 11, 12, 13, 14], historial.Keys.Order());
        Assert.Equal([1500L, 1200L, 3000L, 600L, 2100L], historial.OrderBy(x => x.Key).Select(x => x.Value.TotalCentavos));
        Assert.True(marca.Cubre(HoraMexico.AUtc(new DateTime(2026, 9, 1))));
    }

    [Fact]
    public async Task Lo_que_eleventa_le_bajo_a_un_ticket_despues_se_vuelve_a_escribir_con_el_mismo_Id_y_lo_demas_no_se_toca()
    {
        var e = new Eleventa();
        await PilotoAsync(e);
        e.Agregar(Ticket(12, new DateTime(2026, 9, 28, 10, 0, 0), 30), Linea(12, "A1", 2, 15));
        e.Agregar(Ticket(13, Local(-180), 6), Linea(13, "B2", 1, 6));
        await VueltaAsync(e);
        var antes = await HistorialAsync();

        // En eleventa se devuelve una goma del 12 (del 28, fuera de lo que se lee hacia adelante) y se cancela el 13.
        _base!.Reloj.Ahora = _base.Reloj.Ahora.AddMinutes(10);
        e.Devolver(Ticket(12, new DateTime(2026, 9, 28, 10, 0, 0), 15), Local(-2), Linea(12, "A1", 1, 15));
        e.Devolver(Ticket(13, Local(-180), 6, cancelado: true), Local(-1), Linea(13, "B2", 1, 6));
        var (vuelta, r) = await VueltaAsync(e);

        Assert.Equal((0, 2), (r.Nuevos, r.Actualizados));
        var despues = await HistorialAsync();
        Assert.Equal((antes[12].Id, 1500L, 1000L), (despues[12].Id, despues[12].TotalCentavos, Assert.Single(despues[12].Lineas).Cantidad.Milesimas));
        Assert.Equal((antes[13].Id, true), (despues[13].Id, despues[13].Cancelada));
        Assert.Equal(antes[10].Id, despues[10].Id);
    }

    [Fact]
    public async Task Lo_que_escribio_el_puente_no_entra_por_su_numero_ni_por_su_marca_aunque_la_bandeja_aun_no_guarde_su_numero()
    {
        var e = new Eleventa();
        var m = await PilotoAsync(e);
        // La primera venta entró a eleventa como el 20 y la bandeja lo sabe. La segunda ya está en eleventa (el 21, con su marca), pero
        // la bandeja todavía no guarda su número: la orilla. El 22 es de eleventa.
        var mandada = await VenderAsync(m);
        await EnvioAsync(mandada, EstadoEnvioEleventa.Enviada, ticket: 20);
        var sinNumero = await VenderAsync(m);
        await EnvioAsync(sinNumero, EstadoEnvioEleventa.Pendiente);
        e.Agregar(TicketDe(mandada, 20), Linea(20, "A1", 1, 15));
        e.Agregar(TicketDe(sinNumero, 21), Linea(21, "A1", 1, 15));
        e.Agregar(Ticket(22, Local(1), 12), Linea(22, "B2", 2, 6));
        _base!.Reloj.Ahora = _base.Reloj.Ahora.AddMinutes(5);

        var (_, r) = await VueltaAsync(e);

        Assert.Equal((1, 2), (r.Nuevos, r.DeAqui));
        Assert.Equal([10, 11, 22], (await HistorialAsync()).Keys.Order());
    }

    [Fact]
    public async Task Lo_que_ya_estaba_en_el_historial_y_resulta_ser_del_puente_se_quita()
    {
        var e = new Eleventa();
        var m = await PilotoAsync(e);
        // El puente lo escribió con la hora del cobro un minuto distinta y la bandeja no supo su número: con solo su marca no se reconoce,
        // y entra al historial. Después la bandeja sabe su número: con su número y su marca es de aquí, y se quita.
        var venta = await VenderAsync(m);
        await EnvioAsync(venta, EstadoEnvioEleventa.Pendiente);
        e.Agregar(TicketDe(venta, 20) with { VendidoEn = AlSegundo(venta.PagadaUtc!.Value).AddMinutes(1) }, Linea(20, "A1", 1, 15));
        _base!.Reloj.Ahora = _base.Reloj.Ahora.AddMinutes(5);
        await VueltaAsync(e);
        Assert.Contains(20, (await HistorialAsync()).Keys);

        await EnvioAsync(venta, EstadoEnvioEleventa.Enviada, ticket: 20);
        _base.Reloj.Ahora = _base.Reloj.Ahora.AddMinutes(5);
        var (_, r) = await VueltaAsync(e);

        Assert.Equal((1, 1), (r.Quitados, r.DeAqui));
        Assert.Equal([10, 11], (await HistorialAsync()).Keys.Order());
    }

    [Fact]
    public async Task Una_venta_a_mano_con_un_solo_ticket_de_la_caja_del_puente_que_puede_ser_ella_no_entra_al_historial()
    {
        var e = new Eleventa();
        var m = await PilotoAsync(e);
        var venta = await VenderAsync(m);
        // Alguien la anotó en el eleventa de la caja 2 (el 30, sin la marca) y la marcó «a mano» un minuto después. En la principal se
        // cobró lo mismo a esa hora (el 31): no es de la caja del puente.
        e.Agregar(Ticket(30, Local(2), 15, caja: CajaDelPuente), Linea(30, "A1", 1, 15));
        e.Agregar(Ticket(31, Local(2), 15), Linea(31, "A1", 1, 15));
        await EnvioAsync(venta, EstadoEnvioEleventa.AMano, cuandoUtc: _base!.Reloj.Ahora.UtcDateTime.AddMinutes(3));

        // Antes de que pase su tramo (la marca más la holgura de la hora), todavía no se decide.
        _base.Reloj.Ahora = _base.Reloj.Ahora.AddMinutes(5);
        var (pronto, r1) = await VueltaAsync(e, [CajaDelPuente]);
        Assert.Empty(pronto.AMano);
        Assert.Equal(0, r1.AManoLigadas);

        _base.Reloj.Ahora = _base.Reloj.Ahora.AddMinutes(10);
        var (vuelta, r2) = await VueltaAsync(e, [CajaDelPuente]);
        Assert.Equal(venta.Id, Assert.Single(vuelta.AMano).VentaId);
        Assert.Contains(vuelta.AMano[0].Tramo, vuelta.Consulta.Tramos);
        Assert.Equal((1, 0, 1), (r2.AManoLigadas, r2.AManoSinDecidir, r2.Quitados));
        Assert.DoesNotContain(30, (await HistorialAsync()).Keys);
        Assert.Contains(31, (await HistorialAsync()).Keys);
        await using (var db = _base.Contexto())
        {
            var mapeo = await db.MapeosImportacion.SingleAsync(x => x.Entidad == HistorialPorTramos.EntidadAMano);
            Assert.Equal(("30", venta.Id), (mapeo.IdOrigen, mapeo.IdNuevo));
        }

        // Ya se decidió: no se vuelve a preguntar, y el ticket sigue fuera.
        _base.Reloj.Ahora = _base.Reloj.Ahora.AddMinutes(5);
        var (siguiente, _) = await VueltaAsync(e, [CajaDelPuente]);
        Assert.Empty(siguiente.AMano);
        Assert.DoesNotContain(30, (await HistorialAsync()).Keys);

        // La importación final, al dejar eleventa, respeta la liga: el 30 es la venta de aquí, no se trae.
        ResultadoImportacionFinal final;
        await using (var db = _base.Contexto())
            final = await ImportacionFinal.AplicarAsync(db, e.Todo());
        Assert.Equal((venta.Id, 1), (final.DelPuente.Tickets[30], final.DelPuente.AManoLigadas));
        Assert.Equal([10, 11, 31], (await HistorialAsync()).Keys.Order());
        Assert.Contains(ImportacionFinal.Describir(final), l => l.Contains("anotadas a mano", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Una_venta_a_mano_con_varios_tickets_que_pueden_ser_ella_o_ninguno_entran_y_queda_sin_decidir()
    {
        var e = new Eleventa();
        var m = await PilotoAsync(e);
        var conDos = await VenderAsync(m);
        e.Agregar(Ticket(30, Local(1), 15, caja: CajaDelPuente), Linea(30, "A1", 1, 15));
        e.Agregar(Ticket(31, Local(2), 15.5, caja: CajaDelPuente), Linea(31, "A1", 1, 15.5));
        await EnvioAsync(conDos, EstadoEnvioEleventa.AMano, cuandoUtc: _base!.Reloj.Ahora.UtcDateTime.AddMinutes(3));
        // La otra, una hora después, se anotó con otro total: ningún ticket puede ser ella.
        _base.Reloj.Ahora = _base.Reloj.Ahora.AddHours(1);
        var sinNinguno = await VenderAsync(m);
        e.Agregar(Ticket(32, Local(1), 40, caja: CajaDelPuente), Linea(32, "A1", 2, 20));
        await EnvioAsync(sinNinguno, EstadoEnvioEleventa.AMano, cuandoUtc: _base.Reloj.Ahora.UtcDateTime.AddMinutes(3));
        _base.Reloj.Ahora = _base.Reloj.Ahora.AddMinutes(20);

        var (_, r) = await VueltaAsync(e, [CajaDelPuente]);

        Assert.Equal((0, 2), (r.AManoLigadas, r.AManoSinDecidir));
        Assert.Equal([10, 11, 30, 31, 32], (await HistorialAsync()).Keys.Order());
        await using var db = _base.Contexto();
        Assert.Equal(new[] { conDos.Id, sinNinguno.Id }.Order(), (await db.MapeosImportacion.Where(x => x.Entidad == HistorialPorTramos.EntidadAManoSinDecidir)
            .Select(x => x.IdNuevo).ToListAsync()).Order());

        // El «!» las dice, de la más vieja a la más nueva, con su folio, cuándo se cobraron y cuánto.
        var sinDecidir = await HistorialPorTramos.AManoSinDecidirAsync(db);
        Assert.Equal([conDos.Id, sinNinguno.Id], sinDecidir.Select(v => v.VentaId));
        var aviso = HistorialPorTramos.AvisoAMano(sinDecidir);
        Assert.StartsWith("2 ventas de la caja 2 se anotaron a mano en eleventa", aviso);
        Assert.Contains($"{sinDecidir[0].Folio} del {HoraMexico.ALocal(conDos.PagadaUtc!.Value):dd/MM/yyyy HH:mm}, $15.00", aviso);
        Assert.Contains(sinDecidir[1].Folio, aviso);

        // Para revisarlas: los tickets que podían ser cada una (con su folio), o ninguno.
        Assert.Equal([new TicketCandidato(30, 130), new TicketCandidato(31, 131)], (await HistorialPorTramos.AManoEnRevisionAsync(db, conDos.Id))!.Candidatos);
        Assert.Empty((await HistorialPorTramos.AManoEnRevisionAsync(db, sinNinguno.Id))!.Candidatos);
    }

    /// <summary>
    /// Revisar una venta «a mano» sin decidir (auditoría 2, D12): «Es esta» saca ese ticket del historial (como con un solo candidato); se puede
    /// volver a decidir, y el que se había elegido regresa; «Ninguna es» los deja todos. La marca no se mueve, y un ticket que no podía ser ella
    /// no se puede elegir.
    /// </summary>
    [Fact]
    public async Task Una_venta_a_mano_sin_decidir_se_decide_en_la_revision_y_se_puede_volver_a_decidir()
    {
        var e = new Eleventa();
        var m = await PilotoAsync(e);
        var venta = await VenderAsync(m);
        e.Agregar(Ticket(30, Local(1), 15, caja: CajaDelPuente), Linea(30, "A1", 1, 15));
        e.Agregar(Ticket(31, Local(2), 15, caja: CajaDelPuente), Linea(31, "A1", 1, 15));
        await EnvioAsync(venta, EstadoEnvioEleventa.AMano, cuandoUtc: _base!.Reloj.Ahora.UtcDateTime.AddMinutes(3));
        _base.Reloj.Ahora = _base.Reloj.Ahora.AddMinutes(20);
        await VueltaAsync(e, [CajaDelPuente]);
        var marca = await MarcaAsync();

        async Task DecidirAsync(int? ticket)
        {
            _base.Reloj.Ahora = _base.Reloj.Ahora.AddMinutes(1);
            var ahora = _base.Reloj.Ahora.UtcDateTime;
            await using var db = _base.Contexto();
            await using var tx = await db.Database.BeginTransactionAsync();
            var revision = (await HistorialPorTramos.AManoEnRevisionAsync(db, venta.Id))!;
            var vuelta = await HistorialPorTramos.DecidirAManoAsync(db, revision, ticket, ahora);
            await db.SaveChangesAsync();
            if (vuelta is not null)
                await HistorialPorTramos.AplicarAsync(db, vuelta, e.Leer(vuelta.Consulta), null, ahora, ahora);
            await tx.CommitAsync();
        }

        await DecidirAsync(30);
        Assert.Equal([10, 11, 31], (await HistorialAsync()).Keys.Order());
        await using (var db = _base.Contexto())
        {
            Assert.Empty(await HistorialPorTramos.AManoSinDecidirAsync(db));
            var revisada = Assert.Single(await HistorialPorTramos.AManoRevisadasAsync(db, DateTime.MinValue, 10));
            Assert.Equal((venta.Id, true, (int?)30), (revisada.Venta.VentaId, revisada.Revisada, revisada.Elegido));
        }
        // La siguiente vuelta no lo regresa.
        _base.Reloj.Ahora = _base.Reloj.Ahora.AddMinutes(5);
        await VueltaAsync(e, [CajaDelPuente]);
        Assert.DoesNotContain(30, (await HistorialAsync()).Keys);

        await DecidirAsync(31);
        Assert.Equal([10, 11, 30], (await HistorialAsync()).Keys.Order());
        await DecidirAsync(null);
        Assert.Equal([10, 11, 30, 31], (await HistorialAsync()).Keys.Order());
        await using (var db = _base.Contexto())
        {
            var revision = (await HistorialPorTramos.AManoEnRevisionAsync(db, venta.Id))!;
            Assert.Equal((true, (int?)null), (revision.Revisada, revision.Elegido));
            await Assert.ThrowsAsync<InvalidOperationException>(() => HistorialPorTramos.DecidirAManoAsync(db, revision, 10, DateTime.UtcNow));
            // Revisada hace más de una semana: ya no sale entre las de esta semana.
            Assert.Empty(await HistorialPorTramos.AManoRevisadasAsync(db, _base.Reloj.Ahora.UtcDateTime.AddMinutes(1), 10));
        }
        var despues = await MarcaAsync();
        Assert.Equal((marca.CompletoDesdeUtc, marca.HastaUtc < despues.HastaUtc), (despues.CompletoDesdeUtc, true));
    }

    [Fact]
    public async Task Con_la_lectura_parada_mas_de_un_tramo_avanza_un_tramo_por_vuelta()
    {
        var e = new Eleventa();
        await PilotoAsync(e);
        await VueltaAsync(e);
        var hasta = HoraMexico.ALocal((await MarcaAsync()).HastaUtc);

        // Cuarenta días sin leer: hacia adelante, solo un tramo, y la orilla de arriba llega a su final (no a la foto).
        _base!.Reloj.Ahora = _base.Reloj.Ahora.AddDays(40);
        var (vuelta, _) = await VueltaAsync(e);
        var desde = hasta - HistorialPorTramos.MargenHaciaAdelante;
        Assert.Equal((desde, (DateTime?)desde.AddDays(14)), (vuelta.Adelante.Desde, vuelta.Adelante.Hasta));
        Assert.Equal(HoraMexico.AUtc(desde.AddDays(14)), (await MarcaAsync()).HastaUtc);
    }

    [Fact]
    public async Task Con_el_historial_apagado_o_en_una_base_que_no_se_armo_con_eleventa_no_se_pide_nada()
    {
        var e = new Eleventa();
        await PilotoAsync(e);
        var ahora = _base!.Reloj.Ahora.UtcDateTime;
        await using (var db = _base.Contexto())
        {
            Assert.Null(await HistorialPorTramos.VueltaAsync(db, 0, ahora));
            Assert.NotNull(await HistorialPorTramos.VueltaAsync(db, 14, ahora));
            await db.MapeosImportacion.Where(x => x.Entidad == nameof(Variante)).ExecuteDeleteAsync();
            Assert.Null(await HistorialPorTramos.VueltaAsync(db, 14, ahora));
        }
    }
}
