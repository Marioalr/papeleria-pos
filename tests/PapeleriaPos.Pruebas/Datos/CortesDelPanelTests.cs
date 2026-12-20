using System.Reflection;
using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Datos;
using PapeleriaPos.Datos.Central;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Control;
using PapeleriaPos.Nucleo.Turnos;
using PapeleriaPos.Nucleo.Usuarios;
using PapeleriaPos.Nucleo.Ventas;
using PapeleriaPos.Pruebas.Servicio;

namespace PapeleriaPos.Pruebas.Datos;

/// <summary>
/// Pruebas del paso P3 del panel del central (docs/propuestas/central-panel.md, §5 y §6):
/// paridad con <see cref="RegistroCorteDelDia"/> y <see cref="HistorialDeCortes"/> sobre la réplica,
/// visibilidad internal de la entrada sin usuario, cero fugas de costos sin permiso, corta en eleventa,
/// día sin ventas y cruce de medianoche / cambio de año con reloj fijo.
/// </summary>
public sealed class CortesDelPanelTests : IDisposable
{
    private readonly string _carpeta = Path.Combine(Path.GetTempPath(), $"pos-p3-cortes-{Guid.NewGuid():N}");

    public CortesDelPanelTests() => Directory.CreateDirectory(_carpeta);

    public void Dispose() => ArchivosDePrueba.BorrarCarpeta(_carpeta);

    private sealed record Escenario(
        Guid SucursalId,
        Guid Caja1Id,
        Guid Caja2Id,
        Guid CajeroId,
        Guid DuenoId,
        DateTime AhoraUtc,
        long CostoEsperadoCentavos,
        long UtilidadEsperadaCentavos,
        string ReplicaRuta);

    private async Task<Escenario> CrearEscenarioAsync(DateTime ahoraUtc, bool conVenta = true, bool conCorteZ = true)
    {
        var replicaRuta = Path.Combine(_carpeta, "sucursales", $"{Guid.NewGuid():N}.db");
        Directory.CreateDirectory(Path.GetDirectoryName(replicaRuta)!);
        await CentralDePrueba.CopiarPlantillaAsync(replicaRuta, CancellationToken.None);

        var sucursalId = Guid.NewGuid();
        var caja1Id = Guid.NewGuid();
        var caja2Id = Guid.NewGuid();
        var cajeroId = Guid.NewGuid();
        var duenoId = Guid.NewGuid();
        var deptoId = Guid.NewGuid();
        var productoId = Guid.NewGuid();
        var varianteId = Guid.NewGuid();
        var presentacionId = Guid.NewGuid();
        var reloj = new RelojDePrueba(ahoraUtc);

        await using (var db = new PosDbContext(new DbContextOptionsBuilder<PosDbContext>().UseSqlite(ReplicasDelCentral.Cadena(replicaRuta)).Options) { Reloj = reloj })
        {
            db.Sucursales.Add(new Sucursal { Id = sucursalId, Clave = "N", Nombre = "Sucursal Norte", Activa = true });
            db.Cajas.AddRange(
                new Caja { Id = caja1Id, SucursalId = sucursalId, Nombre = "Caja 1", Serie = "1", Activa = true },
                new Caja { Id = caja2Id, SucursalId = sucursalId, Nombre = "Caja 2", Serie = "2", Activa = true });
            db.Usuarios.AddRange(
                new Usuario { Id = cajeroId, Nombre = "Ana Cajera", NombreUsuario = "ana", Rol = Rol.Cajero, Activo = true },
                new Usuario { Id = duenoId, Nombre = "Luis Dueño", NombreUsuario = "luis", Rol = Rol.Dueno, Activo = true });
            db.Departamentos.Add(new Departamento { Id = deptoId, Nombre = "Papelería" });
            db.Productos.Add(new Producto
            {
                Id = productoId,
                Nombre = "Cuaderno profesional",
                DepartamentoId = deptoId,
                Activo = true,
            });
            var variante = new Variante
            {
                Id = varianteId,
                ProductoId = productoId,
                Descripcion = "Raya",
                Activa = true,
            };
            var presentacion = new Presentacion
            {
                Id = presentacionId,
                VarianteId = varianteId,
                Nombre = "Pieza",
                EsBase = true,
            };
            db.Variantes.Add(variante);
            db.Presentaciones.Add(presentacion);

            var aperturaUtc = ahoraUtc.AddHours(-3);
            var turno1Id = Guid.NewGuid();
            db.Turnos.Add(new Turno
            {
                Id = turno1Id,
                SucursalId = sucursalId,
                CajaId = caja1Id,
                CajeroId = cajeroId,
                AbiertoUtc = aperturaUtc,
                CerradoUtc = conCorteZ ? ahoraUtc.AddMinutes(-15) : null,
                FondoCentavos = 50000,
            });

            await db.SaveChangesAsync();
            await MigracionPermisos.AplicarAsync(db);

            if (conVenta)
            {
                var pagadaUtc = ahoraUtc.AddHours(-1);
                var venta = new Venta
                {
                    SucursalId = sucursalId,
                    CajaId = caja1Id,
                    TurnoId = turno1Id,
                    CajeroId = cajeroId,
                    Serie = "1",
                    CreadaUtc = pagadaUtc,
                };
                var linea = venta.AgregarProducto(
                    new ProductoEnVenta(varianteId, "Cuaderno profesional", Impuesto.Iva16, UnidadBase.Pieza, LlevaInventario: false),
                    presentacion,
                    Cantidad.Piezas(3),
                    [new Precio { VarianteId = varianteId, PresentacionId = presentacionId, CantidadMinima = Cantidad.Piezas(1), PrecioCentavos = 5000 }]);
                linea.CostoCentavos = 8123;
                venta.Pagar(1, [new CobroSolicitado(FormaPago.Efectivo, 15000)], pagadaUtc);
                db.Ventas.Add(venta);

                db.MovimientosCaja.Add(new MovimientoCaja
                {
                    Id = Guid.NewGuid(),
                    TurnoId = turno1Id,
                    Tipo = TipoMovimientoCaja.Salida,
                    MontoCentavos = 2000,
                    Motivo = "Pago de garrafón",
                    FechaUtc = ahoraUtc.AddMinutes(-45),
                    UsuarioId = cajeroId,
                });

                if (conCorteZ)
                {
                    db.Cortes.Add(new Corte
                    {
                        Id = Guid.NewGuid(),
                        TurnoId = turno1Id,
                        Tipo = TipoCorte.Z,
                        FechaUtc = ahoraUtc.AddMinutes(-15),
                        RealizadoPorId = duenoId,
                        Ventas = 1,
                        FondoCentavos = 50000,
                        EfectivoVentasCentavos = 15000,
                        SalidasCentavos = 2000,
                        EsperadoCentavos = 63000,
                        ContadoCentavos = 62800,
                        DiferenciaCentavos = -200,
                    });
                }

                await db.SaveChangesAsync();
            }
        }

        return new Escenario(sucursalId, caja1Id, caja2Id, cajeroId, duenoId, ahoraUtc, 8123, 15000 - 8123, replicaRuta);
    }

    private async Task<(ReplicasDelCentral Replicas, LecturaDeReplicas Lectura, CortesDelPanel Cortes, CuentasDelPanel Cuentas)> PrepararCentralConReplicaAsync(
        Escenario escenario, RelojDePrueba reloj)
    {
        await CentralDbContext.PrepararAsync(_carpeta);
        var enlace = new EnlaceDeSucursales(_carpeta, reloj);
        Assert.IsType<ResultadoDelEnlace.Enlazada>(
            await enlace.EnlazarAsync((await enlace.GenerarCodigoAsync()).Codigo, escenario.SucursalId, "Sucursal Norte"));

        var replicas = new ReplicasDelCentral(_carpeta, reloj);
        var destino = replicas.RutaDe(escenario.SucursalId);
        Directory.CreateDirectory(Path.GetDirectoryName(destino)!);
        File.Copy(escenario.ReplicaRuta, destino, overwrite: true);

        var lectura = new LecturaDeReplicas(replicas, reloj: reloj);
        var cortes = new CortesDelPanel(lectura, reloj);
        var cuentas = new CuentasDelPanel(_carpeta, reloj);
        return (replicas, lectura, cortes, cuentas);
    }

    private static async Task<PaseDelPanel> CrearPaseAsync(CuentasDelPanel cuentas, Guid sucursalId, string nombre, bool verCostos)
    {
        var emitida = await cuentas.CrearCuentaAsync(nombre);
        Assert.IsType<ResultadoCambioContrasena.Cambiada>(
            await cuentas.EstablecerContrasenaConTemporalAsync(nombre, emitida.Temporal, "clave-propia-de-prueba"));
        await cuentas.EstablecerPermisosAsync(nombre, sucursalId, verSucursal: true, verCostosYGanancia: verCostos);
        return (await cuentas.ArmarPaseAsync(emitida.CuentaId, sucursalId))!;
    }

    [Fact]
    public void DelDiaSinPermisoAsync_no_es_publica_en_el_ensamblado()
    {
        var metodo = typeof(HistorialDeCortes).GetMethod(
            "DelDiaSinPermisoAsync",
            BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

        Assert.NotNull(metodo);
        Assert.False(metodo!.IsPublic);
        Assert.True(metodo.IsAssembly);
    }

    [Fact]
    public async Task CorteDelDia_del_panel_coincide_con_la_tienda_y_no_filtra_costos_sin_permiso()
    {
        var ahoraUtc = new DateTime(2026, 12, 19, 18, 0, 0, DateTimeKind.Utc); // 12:00 hora México
        var reloj = new RelojDePrueba(ahoraUtc);
        var escenario = await CrearEscenarioAsync(ahoraUtc);
        var (_, _, cortes, cuentas) = await PrepararCentralConReplicaAsync(escenario, reloj);

        var hoy = DateOnly.FromDateTime(HoraMexico.ALocal(ahoraUtc));
        var paseSinCostos = await CrearPaseAsync(cuentas, escenario.SucursalId, "encargado", verCostos: false);
        var paseConCostos = await CrearPaseAsync(cuentas, escenario.SucursalId, "dueno", verCostos: true);

        CorteDelDiaDto esperadoSinCostos;
        CorteDelDiaDto esperadoConCostos;
        await using (var dbOriginal = new PosDbContext(
            new DbContextOptionsBuilder<PosDbContext>().UseSqlite(ReplicasDelCentral.Cadena(escenario.ReplicaRuta)).Options) { Reloj = reloj })
        {
            var registro = new RegistroCorteDelDia(dbOriginal);
            var vacio = new Dictionary<Guid, PresenciaDeCaja>();
            esperadoSinCostos = await registro.ArmarAsync(escenario.SucursalId, hoy, vacio, piloto: false, porDepartamento: true, conUtilidad: false);
            esperadoConCostos = await registro.ArmarAsync(escenario.SucursalId, hoy, vacio, piloto: false, porDepartamento: true, conUtilidad: true);
        }

        var delPanelSinCostos = await cortes.CorteDelDiaAsync(paseSinCostos, hoy, cortaEnEleventa: false);
        var delPanelConCostos = await cortes.CorteDelDiaAsync(paseConCostos, hoy, cortaEnEleventa: false);

        Assert.NotNull(delPanelSinCostos);
        Assert.Equal(esperadoSinCostos.VendidoCentavos, delPanelSinCostos!.VendidoCentavos);
        Assert.Equal(esperadoSinCostos.Tickets, delPanelSinCostos.Tickets);
        Assert.Equal(esperadoSinCostos.EfectivoCentavos, delPanelSinCostos.EfectivoCentavos);
        Assert.Equal(esperadoSinCostos.Turnos.Count, delPanelSinCostos.Turnos.Count);
        Assert.Equal(esperadoSinCostos.Salidas, delPanelSinCostos.Salidas);
        Assert.Null(delPanelSinCostos.Utilidad);
        Assert.NotNull(delPanelSinCostos.PorDepartamento);
        Assert.All(delPanelSinCostos.PorDepartamento!.Departamentos, d => Assert.Null(d.CostoCentavos));
        Assert.Null(delPanelSinCostos.PorDepartamento.ImpresionesCostoCentavos);

        Assert.NotNull(delPanelConCostos);
        Assert.NotNull(delPanelConCostos!.Utilidad);
        Assert.Equal(esperadoConCostos.Utilidad!.CostoCentavos, delPanelConCostos.Utilidad!.CostoCentavos);
        Assert.Equal(esperadoConCostos.Utilidad.UtilidadCentavos, delPanelConCostos.Utilidad.UtilidadCentavos);
        Assert.Equal(escenario.CostoEsperadoCentavos, delPanelConCostos.Utilidad.CostoCentavos);
        Assert.Equal(escenario.UtilidadEsperadaCentavos, delPanelConCostos.Utilidad.UtilidadCentavos);
    }

    [Fact]
    public async Task Historial_del_panel_coincide_con_la_tienda_con_y_sin_filtros_y_en_piloto()
    {
        var ahoraUtc = new DateTime(2026, 12, 19, 18, 0, 0, DateTimeKind.Utc);
        var reloj = new RelojDePrueba(ahoraUtc);
        var escenario = await CrearEscenarioAsync(ahoraUtc, conVenta: true, conCorteZ: false);
        var (_, _, cortes, cuentas) = await PrepararCentralConReplicaAsync(escenario, reloj);

        var hoy = DateOnly.FromDateTime(HoraMexico.ALocal(ahoraUtc));
        var pase = await CrearPaseAsync(cuentas, escenario.SucursalId, "encargado", verCostos: false);

        HistorialCortesDto esperadoNormal;
        HistorialCortesDto esperadoPiloto;
        HistorialCortesDto esperadoOtraCaja;
        await using (var dbOriginal = new PosDbContext(
            new DbContextOptionsBuilder<PosDbContext>().UseSqlite(ReplicasDelCentral.Cadena(escenario.ReplicaRuta)).Options) { Reloj = reloj })
        {
            var historial = new HistorialDeCortes(dbOriginal);
            esperadoNormal = await historial.DelDiaAsync(escenario.Caja1Id, escenario.DuenoId, hoy, null, null, piloto: false);
            esperadoPiloto = await historial.DelDiaAsync(escenario.Caja1Id, escenario.DuenoId, hoy, null, null, piloto: true);
            esperadoOtraCaja = await historial.DelDiaAsync(escenario.Caja1Id, escenario.DuenoId, hoy, escenario.Caja2Id, null, piloto: false);
        }

        var delPanelNormal = await cortes.HistorialAsync(pase, hoy, null, null, cortaEnEleventa: false);
        var delPanelPiloto = await cortes.HistorialAsync(pase, hoy, null, null, cortaEnEleventa: true);
        var delPanelOtraCaja = await cortes.HistorialAsync(pase, hoy, escenario.Caja2Id, null, cortaEnEleventa: false);

        Assert.NotNull(delPanelNormal);
        Assert.Equal(esperadoNormal.Turnos, delPanelNormal!.Turnos);
        Assert.False(Assert.Single(delPanelNormal.Turnos).CorteEnEleventa);

        Assert.NotNull(delPanelPiloto);
        Assert.Equal(esperadoPiloto.Turnos, delPanelPiloto!.Turnos);
        Assert.True(Assert.Single(delPanelPiloto.Turnos).CorteEnEleventa);

        Assert.NotNull(delPanelOtraCaja);
        Assert.Empty(delPanelOtraCaja!.Turnos);
        Assert.Equal(esperadoOtraCaja.Cajas, delPanelOtraCaja.Cajas);
    }

    [Fact]
    public async Task Dia_sin_ventas_fecha_futura_y_cambio_de_anio_por_medianoche()
    {
        // 2026-12-31 23:30 hora México = 2027-01-01 05:30 UTC
        var finDeAnioUtc = new DateTime(2027, 1, 1, 5, 30, 0, DateTimeKind.Utc);
        var reloj = new RelojDePrueba(finDeAnioUtc);
        var escenario = await CrearEscenarioAsync(finDeAnioUtc, conVenta: false, conCorteZ: false);
        var (_, _, cortes, cuentas) = await PrepararCentralConReplicaAsync(escenario, reloj);

        var pase = await CrearPaseAsync(cuentas, escenario.SucursalId, "encargado", verCostos: false);
        var hoyMexico = new DateOnly(2026, 12, 31);
        Assert.Equal(hoyMexico, cortes.Hoy);

        var vacio = await cortes.CorteDelDiaAsync(pase, hoyMexico);
        Assert.NotNull(vacio);
        Assert.Equal(0, vacio!.VendidoCentavos);
        Assert.Equal(0, vacio.Tickets);

        // El 2027-01-01 aún no llega en México aunque en UTC ya sea 2027-01-01.
        await Assert.ThrowsAsync<ArgumentException>(() => cortes.CorteDelDiaAsync(pase, new DateOnly(2027, 1, 1)));
        await Assert.ThrowsAsync<ArgumentException>(() => cortes.HistorialAsync(pase, new DateOnly(2027, 1, 1)));

        // Al avanzar 45 min en UTC ya es 2027-01-01 00:15 en México.
        reloj.Avanzar(TimeSpan.FromMinutes(45));
        Assert.Equal(new DateOnly(2027, 1, 1), cortes.Hoy);
        var nuevoAnio = await cortes.CorteDelDiaAsync(pase, new DateOnly(2027, 1, 1));
        Assert.NotNull(nuevoAnio);
        Assert.Equal(new DateOnly(2027, 1, 1), nuevoAnio!.Fecha);
    }
}
