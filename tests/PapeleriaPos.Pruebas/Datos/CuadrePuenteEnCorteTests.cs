using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Datos;
using PapeleriaPos.Datos.Central;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Central;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Historico;
using PapeleriaPos.Nucleo.Importacion;
using PapeleriaPos.Nucleo.Ventas;
using static PapeleriaPos.Pruebas.Datos.TiendaDeReportes;

namespace PapeleriaPos.Pruebas.Datos;

/// <summary>
/// Renglón «Cobrado en eleventa» (A9-56) y cuadre de punta a punta con eleventa (A11-56) en <see cref="RegistroCorteDelDia"/>,
/// incluidos su uso sin Firebird y la reutilización desde la réplica del central.
/// </summary>
public sealed class CuadrePuenteEnCorteTests
{
    private static readonly DateTime AhoraLocal = new(2026, 10, 21, 18, 0, 0);
    private static readonly DateOnly Hoy = DateOnly.FromDateTime(AhoraLocal);

    private sealed class ConsultaFija(bool puenteEscribiendo, Func<IReadOnlyCollection<int>, LecturaCuadreEleventa> responder)
        : IConsultaCuadreEleventa
    {
        public bool PuenteEscribiendo => puenteEscribiendo;

        public Task<LecturaCuadreEleventa> LeerTicketsAsync(IReadOnlyCollection<int> ticketIds, CancellationToken ct = default) =>
            Task.FromResult(responder(ticketIds));
    }

    private static DateTime Marca(DateTime fechaUtc)
    {
        var local = HoraMexico.ALocal(fechaUtc);
        return new DateTime(local.Ticks - local.Ticks % 1000);
    }

    [Fact]
    public async Task A9_56_Cobrado_en_eleventa_suma_lo_directo_sin_duplicar_el_puente_y_funciona_en_replica()
    {
        await using var t = await TiendaDeReportes.CrearAsync(AhoraLocal);
        var turno = await t.TurnoAsync(t.Ana, A(2026, 10, 21, 8));
        var posVenta = await t.VenderAsync(turno, A(2026, 10, 21, 10), [(t.Cuaderno, 1)]);

        // Dos ventas directas de eleventa ($20 y $10) y una cancelada allá ($40) que no debe contar.
        var h1 = await t.HistorialAsync(A(2026, 10, 21, 9), [(t.Pluma, 2, 400)]);
        var h2 = await t.HistorialAsync(A(2026, 10, 21, 11), [(t.Pluma, 1, 400)]);
        await t.HistorialAsync(A(2026, 10, 21, 12), [(t.Cuaderno, 1, 2500)], cancelada: true);
        // Seguro extra: si una histórica compartiera origen con una venta del puente, tampoco se cuenta dos veces.
        var duplicada = await t.HistorialAsync(A(2026, 10, 21, 10, 1), [(t.Cuaderno, 1, 2500)]);

        await using (var db = t.Contexto())
        {
            db.HistorialesDeEleventa.Add(new HistorialDeEleventa
            {
                SucursalId = t.Matriz.Id,
                CompletoDesdeUtc = A(2026, 10, 1, 0),
                HastaUtc = A(2026, 10, 21, 18),
                ActualizadoUtc = A(2026, 10, 21, 18),
            });
            db.EnviosAEleventa.Add(new EnvioAEleventa
            {
                Tipo = TipoEnvioEleventa.Venta,
                VentaId = posVenta.Id,
                Estado = EstadoEnvioEleventa.Enviada,
                CreadoUtc = A(2026, 10, 21, 10),
                EnviadaUtc = A(2026, 10, 21, 10),
                TicketEleventa = 900,
                FolioEleventa = 900,
            });
            db.MapeosImportacion.AddRange(
                new MapeoImportacion { Origen = "eleventa", Entidad = nameof(Venta), IdOrigen = "900", IdNuevo = posVenta.Id },
                new MapeoImportacion { Origen = "eleventa", Entidad = nameof(VentaHistorica), IdOrigen = "900", IdNuevo = duplicada.Id },
                new MapeoImportacion { Origen = "eleventa", Entidad = nameof(VentaHistorica), IdOrigen = "901", IdNuevo = h1.Id },
                new MapeoImportacion { Origen = "eleventa", Entidad = nameof(VentaHistorica), IdOrigen = "902", IdNuevo = h2.Id });
            await db.SaveChangesAsync();
        }

        await using (var db = t.Contexto())
        {
            var corte = await new RegistroCorteDelDia(db).ArmarAsync(
                t.Matriz.Id, Hoy, new Dictionary<Guid, PresenciaDeCaja>(), piloto: true, porDepartamento: true, conUtilidad: true);

            Assert.Equal(4000L, corte.VendidoCentavos);
            Assert.NotNull(corte.CobradoEnEleventa);
            Assert.Equal((2, 3000L, (DateTime?)new DateTime(2026, 10, 21, 18, 0, 0), (DateTime?)null),
                (corte.CobradoEnEleventa.Tickets, corte.CobradoEnEleventa.TotalCentavos,
                    corte.CobradoEnEleventa.HastaLocal, corte.CobradoEnEleventa.DesdeLocal));

            // Reutilizable desde la réplica / DiasDelCuadre con las partidas consistentes.
            var partidas = PartidasDelCorte.De(corte);
            Assert.Equal((2L, 3000L), (partidas["eleventa.tickets"], partidas["eleventa.cobrado"]));

            var conexion = (SqliteConnection)db.Database.GetDbConnection();
            await conexion.OpenAsync();
            await using var lectura = conexion.BeginTransaction(deferred: true);
            var dias = await DiasDelCuadre.DeUnaLecturaAsync(conexion, lectura, t.Matriz.Id, new CorteQueSeCuadra(A(2026, 10, 21, 18), Piloto: true));
            Assert.Equal(partidas, dias[0].Partidas);
        }
    }

    [Fact]
    public async Task A9_56_Sin_historial_o_fuera_de_rango_devuelve_nulo_y_con_rango_parcial_indica_limites()
    {
        await using var t = await TiendaDeReportes.CrearAsync(AhoraLocal);
        await t.HistorialAsync(A(2026, 10, 21, 9), [(t.Pluma, 2, 400)]);
        await t.HistorialAsync(A(2026, 10, 21, 16), [(t.Cuaderno, 1, 2500)]);

        // En piloto sin marca: todavía no se reporta cobrado en eleventa.
        await using (var db = t.Contexto())
        {
            var sinMarca = await new RegistroCorteDelDia(db).ArmarAsync(t.Matriz.Id, Hoy, new Dictionary<Guid, PresenciaDeCaja>(), piloto: true);
            Assert.Null(sinMarca.CobradoEnEleventa);
        }

        // Con marca que llega solo hasta las 14:00: solo cuenta la venta de las 9:00 y reporta HastaLocal = 14:00.
        await using (var db = t.Contexto())
        {
            db.HistorialesDeEleventa.Add(new HistorialDeEleventa
            {
                SucursalId = t.Matriz.Id,
                CompletoDesdeUtc = A(2026, 10, 20, 0),
                HastaUtc = A(2026, 10, 21, 14),
                ActualizadoUtc = A(2026, 10, 21, 14),
            });
            await db.SaveChangesAsync();
        }
        await using (var db = t.Contexto())
        {
            var parcial = await new RegistroCorteDelDia(db).ArmarAsync(t.Matriz.Id, Hoy, new Dictionary<Guid, PresenciaDeCaja>(), piloto: true);
            Assert.NotNull(parcial.CobradoEnEleventa);
            Assert.Equal((1, 2000L, (DateTime?)new DateTime(2026, 10, 21, 14, 0, 0)),
                (parcial.CobradoEnEleventa.Tickets, parcial.CobradoEnEleventa.TotalCentavos, parcial.CobradoEnEleventa.HastaLocal));
        }

        // Un día que la marca no cubre (hace 5 días, antes de CompletoDesdeUtc): devuelve nulo.
        await using (var db = t.Contexto())
        {
            var fuera = await new RegistroCorteDelDia(db).ArmarAsync(t.Matriz.Id, Hoy.AddDays(-5), new Dictionary<Guid, PresenciaDeCaja>(), piloto: true);
            Assert.Null(fuera.CobradoEnEleventa);
        }
    }

    [Fact]
    public async Task A11_56_Cuadra_cuando_lo_enviado_coincide_con_eleventa_incluso_con_devoluciones()
    {
        await using var t = await TiendaDeReportes.CrearAsync(AhoraLocal);
        var turno = await t.TurnoAsync(t.Ana, A(2026, 10, 21, 8));
        var v1 = await t.VenderAsync(turno, A(2026, 10, 21, 9), [(t.Pluma, 3)]); // $30
        var dev = await t.DevolverAsync(v1, t.Pluma, 1, turno, A(2026, 10, 21, 10)); // -$10 => neto $20
        var v2 = await t.VenderAsync(turno, A(2026, 10, 21, 11), [(t.Cuaderno, 1)]); // $40
        var canceladaAntes = await t.VenderAsync(turno, A(2026, 10, 21, 12), [(t.Goma, 1)]);
        await t.CancelarAsync(canceladaAntes, A(2026, 10, 21, 12, 5));

        await using (var db = t.Contexto())
        {
            db.EnviosAEleventa.AddRange(
                new EnvioAEleventa
                {
                    Tipo = TipoEnvioEleventa.Venta, VentaId = v1.Id, Estado = EstadoEnvioEleventa.Enviada,
                    CreadoUtc = A(2026, 10, 21, 9), EnviadaUtc = A(2026, 10, 21, 9), TicketEleventa = 101, FolioEleventa = 501,
                },
                new EnvioAEleventa
                {
                    Tipo = TipoEnvioEleventa.Devolucion, VentaId = v1.Id, DevolucionId = dev.Id, Estado = EstadoEnvioEleventa.Enviada,
                    CreadoUtc = A(2026, 10, 21, 10), EnviadaUtc = A(2026, 10, 21, 10), IdEleventa = 201,
                },
                new EnvioAEleventa
                {
                    Tipo = TipoEnvioEleventa.Venta, VentaId = v2.Id, Estado = EstadoEnvioEleventa.Enviada,
                    CreadoUtc = A(2026, 10, 21, 11), EnviadaUtc = A(2026, 10, 21, 11), TicketEleventa = 102, FolioEleventa = 502,
                },
                new EnvioAEleventa
                {
                    Tipo = TipoEnvioEleventa.Venta, VentaId = canceladaAntes.Id, Estado = EstadoEnvioEleventa.Descartada,
                    CreadoUtc = A(2026, 10, 21, 12),
                });
            await db.SaveChangesAsync();
        }

        var consulta = new ConsultaFija(true, ids => new LecturaCuadreEleventa(new Dictionary<int, TicketEnEleventaParaCuadre>
        {
            [101] = new(101, 501, 2000L, false, Marca(v1.CreadaUtc)),
            [102] = new(102, 502, 4000L, false, Marca(v2.CreadaUtc)),
        }, PuenteEscribiendo: true));

        await using (var db = t.Contexto())
        {
            var corte = await new RegistroCorteDelDia(db).ArmarAsync(
                t.Matriz.Id, Hoy, new Dictionary<Guid, PresenciaDeCaja>(), piloto: true, eleventa: consulta);

            Assert.NotNull(corte.CuadreConEleventa);
            Assert.Equal((EstadoCuadreEleventa.Cuadrado, 2, 6000L, (long?)6000L, 0, 0, 0),
                (corte.CuadreConEleventa.Estado, corte.CuadreConEleventa.Enviadas, corte.CuadreConEleventa.TotalEnviadoPosCentavos,
                    corte.CuadreConEleventa.TotalEnEleventaCentavos, corte.CuadreConEleventa.Pendientes,
                    corte.CuadreConEleventa.PorRevisar, corte.CuadreConEleventa.ConDiferencia));
        }
    }

    [Fact]
    public async Task A11_56_Reporta_pendientes_y_por_revisar_sin_bloquear_el_corte_del_dia()
    {
        await using var t = await TiendaDeReportes.CrearAsync(AhoraLocal);
        var turno = await t.TurnoAsync(t.Ana, A(2026, 10, 21, 8), A(2026, 10, 21, 17), diferencia: 0);
        var enviada = await t.VenderAsync(turno, A(2026, 10, 21, 9), [(t.Pluma, 2)]);
        var pendiente = await t.VenderAsync(turno, A(2026, 10, 21, 10), [(t.Cuaderno, 1)]);
        var porRevisar = await t.VenderAsync(turno, A(2026, 10, 21, 11), [(t.Goma, 1)]);

        await using (var db = t.Contexto())
        {
            db.EnviosAEleventa.AddRange(
                new EnvioAEleventa
                {
                    Tipo = TipoEnvioEleventa.Venta, VentaId = enviada.Id, Estado = EstadoEnvioEleventa.Enviada,
                    CreadoUtc = A(2026, 10, 21, 9), EnviadaUtc = A(2026, 10, 21, 9), TicketEleventa = 301, FolioEleventa = 701,
                },
                new EnvioAEleventa
                {
                    Tipo = TipoEnvioEleventa.Venta, VentaId = pendiente.Id, Estado = EstadoEnvioEleventa.Pendiente,
                    CreadoUtc = A(2026, 10, 21, 10),
                },
                new EnvioAEleventa
                {
                    Tipo = TipoEnvioEleventa.Venta, VentaId = porRevisar.Id, Estado = EstadoEnvioEleventa.PorRevisar,
                    CreadoUtc = A(2026, 10, 21, 11), Error = "Choque",
                });
            await db.SaveChangesAsync();
        }

        var consulta = new ConsultaFija(true, _ => new LecturaCuadreEleventa(new Dictionary<int, TicketEnEleventaParaCuadre>
        {
            [301] = new(301, 701, 2000L, false, Marca(enviada.CreadaUtc)),
        }, PuenteEscribiendo: true));

        await using (var db = t.Contexto())
        {
            var registro = new RegistroCorteDelDia(db);
            var corte = await registro.ArmarAsync(t.Matriz.Id, Hoy, new Dictionary<Guid, PresenciaDeCaja>(), piloto: false, eleventa: consulta);

            Assert.NotNull(corte.CuadreConEleventa);
            Assert.Equal((EstadoCuadreEleventa.Pendientes, 1, 2000L, (long?)2000L, 1, 1, 0),
                (corte.CuadreConEleventa.Estado, corte.CuadreConEleventa.Enviadas, corte.CuadreConEleventa.TotalEnviadoPosCentavos,
                    corte.CuadreConEleventa.TotalEnEleventaCentavos, corte.CuadreConEleventa.Pendientes,
                    corte.CuadreConEleventa.PorRevisar, corte.CuadreConEleventa.ConDiferencia));
            // Nunca bloquea el cierre del corte del día (por ejemplo, en TurnoPropio).
            Assert.Empty(corte.PorQueNoSeCierra);
            var cierre = await registro.CerrarAsync(t.Matriz.Id, t.Caja.Id, t.Luis.Id, Hoy, new Dictionary<Guid, PresenciaDeCaja>());
            Assert.Equal(t.Luis.Nombre, cierre.CerradoPor);
        }
    }

    [Fact]
    public async Task A11_56_Detecta_diferencias_si_falta_ticket_cambio_marca_difiere_total_o_sin_envio()
    {
        await using var t = await TiendaDeReportes.CrearAsync(AhoraLocal);
        var turno = await t.TurnoAsync(t.Ana, A(2026, 10, 21, 8));
        var faltante = await t.VenderAsync(turno, A(2026, 10, 21, 9), [(t.Pluma, 2)]);
        var distintaMarca = await t.VenderAsync(turno, A(2026, 10, 21, 10), [(t.Pluma, 3)]);
        var distintoTotal = await t.VenderAsync(turno, A(2026, 10, 21, 11), [(t.Cuaderno, 1)]);
        var sinEnvio = await t.VenderAsync(turno, A(2026, 10, 21, 12), [(t.Goma, 1)]);

        await using (var db = t.Contexto())
        {
            db.EnviosAEleventa.AddRange(
                new EnvioAEleventa
                {
                    Tipo = TipoEnvioEleventa.Venta, VentaId = faltante.Id, Estado = EstadoEnvioEleventa.Enviada,
                    CreadoUtc = A(2026, 10, 21, 9), EnviadaUtc = A(2026, 10, 21, 9), TicketEleventa = 401, FolioEleventa = 801,
                },
                new EnvioAEleventa
                {
                    Tipo = TipoEnvioEleventa.Venta, VentaId = distintaMarca.Id, Estado = EstadoEnvioEleventa.Enviada,
                    CreadoUtc = A(2026, 10, 21, 10), EnviadaUtc = A(2026, 10, 21, 10), TicketEleventa = 402, FolioEleventa = 802,
                },
                new EnvioAEleventa
                {
                    Tipo = TipoEnvioEleventa.Venta, VentaId = distintoTotal.Id, Estado = EstadoEnvioEleventa.Enviada,
                    CreadoUtc = A(2026, 10, 21, 11), EnviadaUtc = A(2026, 10, 21, 11), TicketEleventa = 403, FolioEleventa = 803,
                });
            await db.SaveChangesAsync();
        }

        var consulta = new ConsultaFija(true, _ => new LecturaCuadreEleventa(new Dictionary<int, TicketEnEleventaParaCuadre>
        {
            // 401 no está; 402 tiene otra marca CREADO_EN; 403 tiene $30.00 en vez de $40.00.
            [402] = new(402, 802, 3000L, false, Marca(distintaMarca.CreadaUtc).AddMinutes(5)),
            [403] = new(403, 803, 3000L, false, Marca(distintoTotal.CreadaUtc)),
        }, PuenteEscribiendo: true));

        await using (var db = t.Contexto())
        {
            var corte = await new RegistroCorteDelDia(db).ArmarAsync(
                t.Matriz.Id, Hoy, new Dictionary<Guid, PresenciaDeCaja>(), piloto: true, eleventa: consulta);

            Assert.NotNull(corte.CuadreConEleventa);
            Assert.Equal((EstadoCuadreEleventa.Diferencias, 3, 9000L, (long?)3000L, 4),
                (corte.CuadreConEleventa.Estado, corte.CuadreConEleventa.Enviadas, corte.CuadreConEleventa.TotalEnviadoPosCentavos,
                    corte.CuadreConEleventa.TotalEnEleventaCentavos, corte.CuadreConEleventa.ConDiferencia));
            Assert.Contains("diferencias", corte.CuadreConEleventa.Detalle, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task A11_56_Sin_consulta_o_con_error_de_eleventa_no_falla_y_no_rompe_el_corte_normal()
    {
        await using var t = await TiendaDeReportes.CrearAsync(AhoraLocal);
        var turno = await t.TurnoAsync(t.Ana, A(2026, 10, 21, 8));
        var venta = await t.VenderAsync(turno, A(2026, 10, 21, 9), [(t.Pluma, 2)]);

        // Tienda normal sin puente: CuadreConEleventa queda nulo.
        await using (var db = t.Contexto())
        {
            var normal = await new RegistroCorteDelDia(db).ArmarAsync(t.Matriz.Id, Hoy, new Dictionary<Guid, PresenciaDeCaja>(), piloto: false);
            Assert.Null(normal.CuadreConEleventa);
        }

        // En piloto sin consulta (réplica del central o pruebas sin Firebird): SinConsulta y sin excepciones.
        await using (var db = t.Contexto())
        {
            var replica = await new RegistroCorteDelDia(db).ArmarAsync(t.Matriz.Id, Hoy, new Dictionary<Guid, PresenciaDeCaja>(), piloto: true, eleventa: null);
            Assert.NotNull(replica.CuadreConEleventa);
            Assert.Equal(EstadoCuadreEleventa.SinConsulta, replica.CuadreConEleventa.Estado);
            Assert.Null(replica.CuadreConEleventa.TotalEnEleventaCentavos);
        }

        // Con envío pero consulta que reporta error de red: degrada a SinConsulta sin lanzar.
        await using (var db = t.Contexto())
        {
            db.EnviosAEleventa.Add(new EnvioAEleventa
            {
                Tipo = TipoEnvioEleventa.Venta, VentaId = venta.Id, Estado = EstadoEnvioEleventa.Enviada,
                CreadoUtc = A(2026, 10, 21, 9), EnviadaUtc = A(2026, 10, 21, 9), TicketEleventa = 501, FolioEleventa = 901,
            });
            await db.SaveChangesAsync();
        }
        var conError = new ConsultaFija(true, _ => new LecturaCuadreEleventa(
            new Dictionary<int, TicketEnEleventaParaCuadre>(), "No contesta el eleventa.", PuenteEscribiendo: true));

        await using (var db = t.Contexto())
        {
            var sinRed = await new RegistroCorteDelDia(db).ArmarAsync(
                t.Matriz.Id, Hoy, new Dictionary<Guid, PresenciaDeCaja>(), piloto: true, eleventa: conError);
            Assert.NotNull(sinRed.CuadreConEleventa);
            Assert.Equal(EstadoCuadreEleventa.SinConsulta, sinRed.CuadreConEleventa.Estado);
            Assert.Null(sinRed.CuadreConEleventa.TotalEnEleventaCentavos);
            Assert.Contains("No contesta el eleventa", sinRed.CuadreConEleventa.Detalle);
        }
    }
}
