using System.Reflection;
using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Datos;
using PapeleriaPos.Datos.Central;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Central;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Control;
using PapeleriaPos.Nucleo.Historico;
using PapeleriaPos.Nucleo.Turnos;
using PapeleriaPos.Nucleo.Usuarios;
using PapeleriaPos.Nucleo.Ventas;
using PapeleriaPos.Pruebas.Servicio;

namespace PapeleriaPos.Pruebas.Datos;

/// <summary>
/// Pruebas de datos del paso P4 del panel del central (docs/propuestas/central-panel.md, §2 y §6):
/// paridad contra las cuentas de la tienda, entradas <c>internal</c> no alcanzables desde el servicio,
/// permisos de costos y utilidad, ticket de otra sucursal, y marca del historial de eleventa con las dos orillas.
/// </summary>
public sealed class VentasDelPanelTests : IAsyncDisposable
{
    private readonly RelojDePrueba _reloj = new(new DateTime(2026, 12, 19, 18, 0, 0, DateTimeKind.Utc)); // 12:00 hora México
    private readonly string _carpeta = Path.Combine(Path.GetTempPath(), $"pos-p4-ventas-{Guid.NewGuid():N}");

    public VentasDelPanelTests() => Directory.CreateDirectory(_carpeta);

    public ValueTask DisposeAsync()
    {
        ArchivosDePrueba.BorrarCarpeta(_carpeta);
        return ValueTask.CompletedTask;
    }

    private sealed record Escenario(
        Guid SucursalId,
        Guid OtraSucursalId,
        Guid CajaId,
        Guid DuenoId,
        Guid CajeroId,
        Guid VentaId,
        Guid VentaOtraSucursalId,
        Guid Epoca,
        ReplicasDelCentral Replicas,
        LecturaDeReplicas Lectura,
        VentasDelPanel Ventas);

    private async Task<Escenario> PrepararAsync(HistorialDeEleventa? marca = null, bool incluirHistorial = true)
    {
        await CentralDbContext.PrepararAsync(_carpeta);
        var replicas = new ReplicasDelCentral(_carpeta, _reloj, CentralDePrueba.CopiarPlantillaAsync);
        var sucursalId = Guid.NewGuid();
        var otraSucursalId = Guid.NewGuid();
        var epoca = Guid.NewGuid();

        await using (var central = new CentralDbContext(CentralDbContext.Opciones(_carpeta)))
        {
            central.Sucursales.Add(new SucursalEnlazada
            {
                Id = sucursalId, Nombre = "Matriz", HuellaDeLlave = sucursalId.ToString("N"),
                Epoca = epoca, UltimoLoteUtc = _reloj.AhoraUtc, EnlazadaUtc = _reloj.AhoraUtc,
            });
            central.Cuadres.Add(new CuadreDeSucursal
            {
                SucursalId = sucursalId, Epoca = epoca, Hasta = 10, FechaUtc = _reloj.AhoraUtc,
                Resultado = CuadreDelCentral.Nombre(ResultadoDelCuadre.Cuadra),
                CortaEnEleventa = true, CobraEnEleventa = true,
            });
            await central.SaveChangesAsync();
        }

        await replicas.CrearAsync(sucursalId, epoca, CancellationToken.None);

        var cajaId = Guid.NewGuid();
        var duenoId = Guid.NewGuid();
        var cajeroId = Guid.NewGuid();
        var deptoId = Guid.NewGuid();
        var prodId = Guid.NewGuid();
        var varId = Guid.NewGuid();
        var turnoId = Guid.NewGuid();
        var ventaId = Guid.NewGuid();
        var ventaOtraId = Guid.NewGuid();

        await using (var con = await replicas.AbrirAsync(sucursalId, CancellationToken.None))
        {
            var opciones = new DbContextOptionsBuilder<PosDbContext>().UseSqlite(con).Options;
            await using var db = new PosDbContext(opciones) { Reloj = _reloj };

            db.Sucursales.Add(new Sucursal { Id = sucursalId, Nombre = "Matriz", Clave = "MAT" });
            db.Sucursales.Add(new Sucursal { Id = otraSucursalId, Nombre = "Sucursal 2", Clave = "S2" });
            db.Cajas.Add(new Caja { Id = cajaId, SucursalId = sucursalId, Nombre = "Caja 1", Serie = "A", EsPrincipal = true });
            var dueno = new Usuario { Id = duenoId, Nombre = "Dueño", NombreUsuario = "dueno", Rol = Rol.Dueno, Activo = true };
            dueno.EstablecerPin("1234");
            var cajero = new Usuario { Id = cajeroId, Nombre = "Ana", NombreUsuario = "ana", Rol = Rol.Cajero, SucursalId = sucursalId, Activo = true };
            cajero.EstablecerPin("1234");
            db.Usuarios.AddRange(dueno, cajero);

            var depto = new Departamento { Id = deptoId, Nombre = "Papelería" };
            var prod = new Producto { Id = prodId, Nombre = "Cuaderno", DepartamentoId = deptoId, Tipo = TipoProducto.Mercancia };
            var variante = new Variante { Id = varId, ProductoId = prodId, Descripcion = "Profesional", UnidadBase = UnidadBase.Pieza };
            var pieza = new Presentacion { VarianteId = varId, Nombre = "Pieza", EsBase = true };
            var precio = new Precio { VarianteId = varId, PrecioCentavos = 5000 };
            db.AddRange(depto, prod, variante, pieza, precio);

            db.Turnos.Add(new Turno
            {
                Id = turnoId, SucursalId = sucursalId, CajaId = cajaId, CajeroId = cajeroId,
                AbiertoUtc = _reloj.AhoraUtc.AddHours(-4), FondoCentavos = 50000,
            });

            // Venta POS de hoy (2026-12-19 11:00 hora México = 17:00 UTC): $100.00, costo $60.00
            var pagadaUtc = new DateTime(2026, 12, 19, 17, 0, 0, DateTimeKind.Utc);
            var venta = new Venta { Id = ventaId, SucursalId = sucursalId, CajaId = cajaId, TurnoId = turnoId, CajeroId = cajeroId, Serie = "A", CreadaUtc = pagadaUtc };
            var linea = venta.AgregarProducto(new ProductoEnVenta(varId, "Cuaderno Profesional", Impuesto.Iva16, UnidadBase.Pieza, true), pieza, Cantidad.Piezas(2), [precio]);
            linea.CostoCentavos = 6000;
            venta.Pagar(1, [new CobroSolicitado(FormaPago.Efectivo, venta.TotalCentavos)], pagadaUtc, alPesoDeAntes: false);
            db.Ventas.Add(venta);

            // Venta en otra sucursal (no debe ser visible con pase de Matriz)
            var ventaOtra = new Venta { Id = ventaOtraId, SucursalId = otraSucursalId, CajaId = cajaId, TurnoId = turnoId, CajeroId = cajeroId, Serie = "B", CreadaUtc = pagadaUtc };
            ventaOtra.AgregarProducto(new ProductoEnVenta(varId, "Cuaderno Profesional", Impuesto.Iva16, UnidadBase.Pieza, true), pieza, Cantidad.Piezas(1), [precio]);
            ventaOtra.Pagar(1, [new CobroSolicitado(FormaPago.Efectivo, ventaOtra.TotalCentavos)], pagadaUtc, alPesoDeAntes: false);
            db.Ventas.Add(ventaOtra);

            if (incluirHistorial)
            {
                // Ticket de eleventa de hoy: $75.00
                var hHoy = new VentaHistorica
                {
                    SucursalId = sucursalId, FolioOrigen = "9001",
                    FechaUtc = new DateTime(2026, 12, 19, 16, 30, 0, DateTimeKind.Utc),
                    TotalCentavos = 7500, Cancelada = false,
                };
                hHoy.Lineas.Add(new VentaHistoricaLinea
                {
                    VentaHistoricaId = hHoy.Id, VarianteId = varId,
                    Cantidad = Cantidad.Piezas(1), PrecioCentavos = 7500, ImporteCentavos = 7500, CostoCentavos = 4000,
                });

                // Ticket de eleventa del año pasado (el mismo día de la semana que usa PeriodoDeReporte): $50.00
                var periodoHoy = PapeleriaPos.Nucleo.Reportes.PeriodoDeReporte.De(
                    PeriodoReporte.Hoy, new DateOnly(2026, 12, 19), HoraMexico.ALocal(_reloj.AhoraUtc));
                var fechaAntUtc = HoraMexico.AUtc(periodoHoy.DesdeAnterior.ToDateTime(new TimeOnly(10, 30)));
                var hAnt = new VentaHistorica
                {
                    SucursalId = sucursalId, FolioOrigen = "5001",
                    FechaUtc = fechaAntUtc,
                    TotalCentavos = 5000, Cancelada = false,
                };
                hAnt.Lineas.Add(new VentaHistoricaLinea
                {
                    VentaHistoricaId = hAnt.Id, VarianteId = varId,
                    Cantidad = Cantidad.Piezas(1), PrecioCentavos = 5000, ImporteCentavos = 5000, CostoCentavos = 2500,
                });
                db.VentasHistoricas.AddRange(hHoy, hAnt);
            }

            if (marca is not null)
            {
                marca.SucursalId = sucursalId;
                db.HistorialesDeEleventa.Add(marca);
            }

            await db.SaveChangesAsync();
            await MigracionPermisos.AplicarAsync(db);
        }

        var lectura = new LecturaDeReplicas(replicas);
        var ventas = new VentasDelPanel(lectura, _reloj);
        return new Escenario(sucursalId, otraSucursalId, cajaId, duenoId, cajeroId, ventaId, ventaOtraId, epoca, replicas, lectura, ventas);
    }

    private async Task<PaseDelPanel> CrearPaseAsync(Guid sucursalId, bool verCostos)
    {
        var cuentas = new CuentasDelPanel(_carpeta, _reloj);
        var emitida = await cuentas.CrearCuentaAsync($"user-{Guid.NewGuid():N}"[..16]);
        Assert.IsType<ResultadoCambioContrasena.Cambiada>(
            await cuentas.EstablecerContrasenaConTemporalAsync(emitida.Nombre, emitida.Temporal, "clave-segura-123"));
        await cuentas.EstablecerPermisosAsync(emitida.Nombre, sucursalId, verSucursal: true, verCostosYGanancia: verCostos);
        return (await cuentas.ArmarPaseAsync(emitida.CuentaId, sucursalId))!;
    }

    [Fact]
    public void Entradas_del_panel_en_reportes_no_son_publicas()
    {
        const BindingFlags todos = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
        var m1 = typeof(ReportesDeVentas).GetMethod("ArmarParaPanelAsync", todos);
        var m2 = typeof(ReporteVentasPorPeriodo).GetMethod("ArmarParaPanelAsync", todos);
        var m3 = typeof(VentasDeOtrosDias).GetMethod("UnaParaPanelAsync", todos);

        Assert.NotNull(m1);
        Assert.False(m1!.IsPublic);
        Assert.NotNull(m2);
        Assert.False(m2!.IsPublic);
        Assert.NotNull(m3);
        Assert.False(m3!.IsPublic);
    }

    [Fact]
    public async Task Paridad_contra_reportes_de_la_tienda_y_permiso_de_costos()
    {
        var e = await PrepararAsync(marca: null, incluirHistorial: true);
        var paseConCostos = await CrearPaseAsync(e.SucursalId, verCostos: true);
        var paseSinCostos = await CrearPaseAsync(e.SucursalId, verCostos: false);

        ReporteVentasDto tienda;
        VentasPorPeriodoDto periodoTienda;
        await using (var con = await e.Replicas.AbrirSoloLecturaAsync(e.SucursalId, CancellationToken.None))
        {
            var opciones = new DbContextOptionsBuilder<PosDbContext>().UseSqlite(con!).Options;
            await using var db = new PosDbContext(opciones) { Reloj = _reloj };
            tienda = await new ReportesDeVentas(db).ArmarAsync(e.CajaId, e.DuenoId, PeriodoReporte.Hoy, piloto: false);
            periodoTienda = await new ReporteVentasPorPeriodo(db).ArmarAsync(e.CajaId, e.DuenoId, null, null, null, piloto: false);
        }

        var panelConCostos = await e.Ventas.ReporteAsync(paseConCostos, PeriodoReporte.Hoy, null, cobraEnEleventa: false);
        Assert.NotNull(panelConCostos);
        Assert.Equal(tienda.Actual.VentaCentavos, panelConCostos.Reporte.Actual.VentaCentavos);
        Assert.Equal(tienda.Actual.Tickets, panelConCostos.Reporte.Actual.Tickets);
        Assert.Equal(tienda.Actual.Utilidad?.UtilidadCentavos, panelConCostos.Reporte.Actual.Utilidad?.UtilidadCentavos);
        Assert.True(panelConCostos.Reporte.ConUtilidad);
        Assert.Null(panelConCostos.MensajeHistorial);
        Assert.Null(panelConCostos.MensajeSinComparar);

        var panelSinCostos = await e.Ventas.ReporteAsync(paseSinCostos, PeriodoReporte.Hoy, null, cobraEnEleventa: false);
        Assert.NotNull(panelSinCostos);
        Assert.False(panelSinCostos.Reporte.ConUtilidad);
        Assert.Null(panelSinCostos.Reporte.Actual.Utilidad);
        Assert.All(panelSinCostos.Reporte.Departamentos, d => Assert.Null(d.CostoCentavos));

        var periodoPanel = await e.Ventas.PorPeriodoAsync(paseSinCostos, null, null, null, pagina: 0, cobraEnEleventa: false);
        Assert.NotNull(periodoPanel);
        Assert.Equal(periodoTienda.Totales.VentaCentavos, periodoPanel.Ventas.Totales.VentaCentavos);
        Assert.Equal(periodoTienda.Total, periodoPanel.Ventas.Total);
        Assert.Equal(LecturaDeReplicas.TamanoPagina, periodoPanel.Ventas.Tamano);
        Assert.Null(periodoPanel.MensajeHistorial);
    }

    [Fact]
    public async Task Cobra_en_eleventa_sin_marca_muestra_solo_pos_y_no_compara()
    {
        var e = await PrepararAsync(marca: null, incluirHistorial: true);
        var pase = await CrearPaseAsync(e.SucursalId, verCostos: false);

        var res = await e.Ventas.ReporteAsync(pase, PeriodoReporte.Hoy, null, cobraEnEleventa: true);
        Assert.NotNull(res);
        Assert.Equal(10000, res.Reporte.Actual.VentaCentavos); // Solo POS ($100), sin los $75 de eleventa
        Assert.Equal(1, res.Reporte.Actual.Tickets);
        Assert.False(res.Reporte.Compara);
        Assert.Null(res.Reporte.Anterior);
        Assert.Equal(VentasDelPanel.MensajeSoloPos, res.MensajeHistorial);
        Assert.Null(res.MensajeSinComparar);
    }

    [Fact]
    public async Task Marca_a_medio_anio_no_compara_si_anio_anterior_queda_fuera()
    {
        // Marca desde 2026-06-01 hasta 2026-12-19 18:00 UTC: hoy sí entra, pero 2025-12-19 NO entra.
        var marcaParcial = new HistorialDeEleventa
        {
            CompletoDesdeUtc = new DateTime(2026, 6, 1, 6, 0, 0, DateTimeKind.Utc),
            HastaUtc = _reloj.AhoraUtc,
            LlegoAlInicio = false,
            ActualizadoUtc = _reloj.AhoraUtc,
        };
        var e = await PrepararAsync(marca: marcaParcial, incluirHistorial: true);
        var pase = await CrearPaseAsync(e.SucursalId, verCostos: false);

        var resParcial = await e.Ventas.ReporteAsync(pase, PeriodoReporte.Hoy, null, cobraEnEleventa: true);
        Assert.NotNull(resParcial);
        Assert.Equal(17500, resParcial.Reporte.Actual.VentaCentavos); // $100 POS + $75 eleventa
        Assert.Equal(2, resParcial.Reporte.Actual.Tickets);
        Assert.False(resParcial.Reporte.Compara);
        Assert.Null(resParcial.Reporte.Anterior);
        Assert.Contains("Lo cobrado en eleventa llega hasta", resParcial.MensajeHistorial);
        Assert.Equal(VentasDelPanel.MensajeSinCompararAnioAnterior, resParcial.MensajeSinComparar);
    }

    [Fact]
    public async Task Marca_que_cubre_el_anio_anterior_si_compara()
    {
        var marcaCompleta = new HistorialDeEleventa
        {
            CompletoDesdeUtc = new DateTime(2025, 1, 1, 6, 0, 0, DateTimeKind.Utc),
            HastaUtc = _reloj.AhoraUtc,
            LlegoAlInicio = false,
            ActualizadoUtc = _reloj.AhoraUtc,
        };
        var e = await PrepararAsync(marca: marcaCompleta, incluirHistorial: true);
        var pase = await CrearPaseAsync(e.SucursalId, verCostos: false);

        var res = await e.Ventas.ReporteAsync(pase, PeriodoReporte.Hoy, null, cobraEnEleventa: true);
        Assert.NotNull(res);
        Assert.Equal(17500, res.Reporte.Actual.VentaCentavos);
        Assert.True(res.Reporte.Compara);
        Assert.NotNull(res.Reporte.Anterior);
        Assert.Equal(5000, res.Reporte.Anterior!.VentaCentavos);
        Assert.Contains("Lo cobrado en eleventa llega hasta", res.MensajeHistorial);
        Assert.Null(res.MensajeSinComparar);
    }

    [Fact]
    public async Task Marca_sin_primera_orilla_no_compara_nada()
    {
        var marcaSinOrilla = new HistorialDeEleventa
        {
            CompletoDesdeUtc = default,
            HastaUtc = _reloj.AhoraUtc,
            LlegoAlInicio = false,
            ActualizadoUtc = _reloj.AhoraUtc,
        };
        var e = await PrepararAsync(marca: marcaSinOrilla, incluirHistorial: true);
        var pase = await CrearPaseAsync(e.SucursalId, verCostos: false);

        var res = await e.Ventas.ReporteAsync(pase, PeriodoReporte.Hoy, null, cobraEnEleventa: true);
        Assert.NotNull(res);
        Assert.False(res.Reporte.Compara);
        Assert.Null(res.Reporte.Anterior);
        Assert.Equal(VentasDelPanel.MensajeSinCompararAnioAnterior, res.MensajeSinComparar);
    }

    [Fact]
    public async Task Ticket_de_otra_sucursal_devuelve_null()
    {
        var e = await PrepararAsync();
        var pase = await CrearPaseAsync(e.SucursalId, verCostos: false);

        var propio = await e.Ventas.TicketAsync(pase, e.VentaId);
        Assert.NotNull(propio);
        Assert.Equal("A-1", propio.Venta.Folio);
        Assert.Single(propio.Lineas);

        var ajeno = await e.Ventas.TicketAsync(pase, e.VentaOtraSucursalId);
        Assert.Null(ajeno);
    }

    [Fact]
    public void Cobra_en_eleventa_nulo_cuenta_como_true()
    {
        var estado = new QueTanAlDiaDeSucursal(
            Guid.NewGuid(), "Sucursal 2", EstadoAlDia.AlDiaYCuadrada, "ok", true,
            _reloj.AhoraUtc, 1, Guid.NewGuid(), _reloj.AhoraUtc, "cuadra",
            CortaEnEleventa: null, CobraEnEleventa: null);
        Assert.True(estado.CobraEnEleventaEfectivo);
    }
}
