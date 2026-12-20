using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using PapeleriaPos.Datos;
using PapeleriaPos.Eleventa;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Control;
using PapeleriaPos.Nucleo.Importacion;
using PapeleriaPos.Nucleo.Turnos;
using PapeleriaPos.Nucleo.Ventas;
using PapeleriaPos.Pruebas.Servicio;
using PapeleriaPos.Servicio;

namespace PapeleriaPos.Pruebas.Datos;

/// <summary>
/// Integridad de la bitácora (auditoría 2, A9-10 b: cadena de huellas sobre todos los renglones, incluidos los de sin usuario
/// del puente) y detección de cambios después de cerrar el día (A9-10 c).
/// </summary>
public class IntegridadBitacoraYCorteTests
{
    private const string AntesDeHuella = "20261211093201_AltaFijaEnEleventa";

    [Fact]
    public async Task Migracion_desde_version_anterior_mantiene_renglones_previos_y_encadena_los_nuevos()
    {
        await using var conexion = new SqliteConnection("Data Source=:memory:");
        await conexion.OpenAsync();
        await using var db = new PosDbContext(new DbContextOptionsBuilder<PosDbContext>().UseSqlite(conexion).Options);
        var migrador = db.GetService<IMigrator>();
        await migrador.MigrateAsync(AntesDeHuella);

        var sucursalId = Ids.Nuevo();
        await db.Database.ExecuteSqlRawAsync(
            "INSERT INTO Sucursales (Id, Clave, Nombre, Activa, Version, ModificadoUtc) VALUES (@id, 'M', 'Matriz', 1, 1, '2026-10-01 00:00:00')",
            new SqliteParameter("@id", sucursalId.ToString().ToUpperInvariant()));
        var previoId = Ids.Nuevo().ToString().ToUpperInvariant();
        await db.Database.ExecuteSqlRawAsync(
            "INSERT INTO Bitacora (Id, SucursalId, Accion, Detalle, Resultado, FechaUtc, EnContingencia) "
            + "VALUES (@id, @suc, 'CorteDelDia', 'Renglón anterior a la migración', 'Hecho', '2026-10-01 18:00:00', 0)",
            new SqliteParameter("@id", previoId),
            new SqliteParameter("@suc", sucursalId.ToString().ToUpperInvariant()));

        await migrador.MigrateAsync();

        await using var db2 = new PosDbContext(new DbContextOptionsBuilder<PosDbContext>().UseSqlite(conexion).Options);
        // Renglón normal y renglón sin usuario/caja (como los que escribe el puente con eleventa).
        db2.Bitacora.Add(new Bitacora
        {
            SucursalId = sucursalId,
            Accion = AccionControlada.SalidaEfectivo,
            Detalle = "Salida posterior a la migración",
            MontoCentavos = 15000,
            Resultado = ResultadoBitacora.Hecho,
            FechaUtc = new DateTime(2026, 10, 2, 18, 0, 0, DateTimeKind.Utc),
        });
        await db2.SaveChangesAsync();

        db2.Bitacora.Add(new Bitacora
        {
            SucursalId = sucursalId,
            CajaId = null,
            UsuarioId = null,
            Accion = AccionControlada.EditarCatalogo,
            Detalle = "Renglón del puente sin usuario",
            Resultado = ResultadoBitacora.Hecho,
            FechaUtc = new DateTime(2026, 10, 2, 18, 5, 0, DateTimeKind.Utc),
        });
        await db2.SaveChangesAsync();

        var todos = await db2.Bitacora.AsNoTracking().OrderBy(b => b.FechaUtc).ToListAsync();
        Assert.Equal(3, todos.Count);
        Assert.Null(todos[0].Huella);
        Assert.NotNull(todos[1].Huella);
        Assert.StartsWith("000000000001:", todos[1].Huella);
        Assert.NotNull(todos[2].Huella);
        Assert.StartsWith("000000000002:", todos[2].Huella);

        var verificacion = CadenaBitacora.Verificar(todos);
        Assert.True(verificacion.Completa, verificacion.Mensaje);
        Assert.Equal(CadenaBitacora.TextoCompleta, verificacion.Mensaje);
    }

    [Fact]
    public async Task Cadena_de_la_bitacora_detecta_renglon_cambiado_quitado_o_sin_huella_y_lo_dice_el_corte()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync();
        Guid sucursalId;
        await using (var db = servicio.Base())
        {
            sucursalId = db.Sucursales.First().Id;
            var cajaId = db.Cajas.First().Id;
            var cajeroId = db.Usuarios.Single(u => u.NombreUsuario == "cajero").Id;
            var control = new ServicioControl(db);
            control.Registrar(sucursalId, cajaId, cajeroId, AccionControlada.SalidaEfectivo, "Salida 1", 10000);
            control.Registrar(sucursalId, null, null, AccionControlada.EditarCatalogo, "Cambio sin usuario", null);
            control.Registrar(sucursalId, cajaId, cajeroId, AccionControlada.Descuento, "Descuento 1", 500);
            await db.SaveChangesAsync();
        }

        var fecha = DateOnly.FromDateTime(HoraMexico.ALocal(DateTime.UtcNow));
        await using (var db = servicio.Base())
        {
            var corte = await new RegistroCorteDelDia(db).ArmarAsync(sucursalId, fecha, new Dictionary<Guid, PresenciaDeCaja>());
            Assert.Equal(CadenaBitacora.TextoCompleta, corte.IntegridadBitacora);
        }

        // Caso 1: un renglón de en medio cambió su detalle directamente en SQLite.
        await using (var db = servicio.Base())
        {
            var segundo = await db.Bitacora.Where(b => b.Detalle == "Cambio sin usuario").SingleAsync();
            await db.Database.ExecuteSqlRawAsync(
                "UPDATE Bitacora SET Detalle = 'Detalle cambiado' WHERE Id = @id",
                new SqliteParameter("@id", segundo.Id.ToString().ToUpperInvariant()));

            var corte = await new RegistroCorteDelDia(db).ArmarAsync(sucursalId, fecha, new Dictionary<Guid, PresenciaDeCaja>());
            Assert.Contains("cambió algo desde el", corte.IntegridadBitacora, StringComparison.OrdinalIgnoreCase);

            // Restaura el detalle para probar el siguiente caso: quitar un renglón intermedio.
            await db.Database.ExecuteSqlRawAsync(
                "UPDATE Bitacora SET Detalle = 'Cambio sin usuario' WHERE Id = @id",
                new SqliteParameter("@id", segundo.Id.ToString().ToUpperInvariant()));
            await db.Database.ExecuteSqlRawAsync(
                "DELETE FROM Bitacora WHERE Id = @id",
                new SqliteParameter("@id", segundo.Id.ToString().ToUpperInvariant()));

            var trasQuitar = await new RegistroCorteDelDia(db).ArmarAsync(sucursalId, fecha, new Dictionary<Guid, PresenciaDeCaja>());
            Assert.Contains("cambió algo desde el", trasQuitar.IntegridadBitacora, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task Cadena_de_la_bitacora_detecta_renglon_posterior_sin_huella()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync();
        Guid sucursalId;
        DateTime inicialUtc;
        await using (var db = servicio.Base())
        {
            sucursalId = db.Sucursales.First().Id;
            var renglon = new ServicioControl(db).Registrar(sucursalId, null, null, AccionControlada.EditarCatalogo, "Renglón inicial", null);
            await db.SaveChangesAsync();
            inicialUtc = renglon.FechaUtc;
        }

        await using (var db = servicio.Base())
        {
            var despues = inicialUtc.AddMinutes(5);
            await db.Database.ExecuteSqlRawAsync(
                "INSERT INTO Bitacora (Id, SucursalId, Accion, Detalle, Resultado, FechaUtc, EnContingencia, Huella) "
                + "VALUES (@id, @suc, 'SalidaEfectivo', 'Sin huella posterior', 'Hecho', @fecha, 0, NULL)",
                new SqliteParameter("@id", Ids.Nuevo().ToString().ToUpperInvariant()),
                new SqliteParameter("@suc", sucursalId.ToString().ToUpperInvariant()),
                new SqliteParameter("@fecha", despues.ToString("yyyy-MM-dd HH:mm:ss")));

            var resultado = CadenaBitacora.Verificar(await db.Bitacora.AsNoTracking().ToListAsync());
            Assert.False(resultado.Completa);
            Assert.Contains("cambió algo desde el", resultado.Mensaje, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task Dia_cerrado_avisa_si_despues_de_cerrarlo_deja_de_cuadrar_y_dice_que_decia()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync();
        var http = servicio.Fabrica.CreateClient();
        var caja = (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))![0];
        var dueno = (await (await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("dueno", "3333"))).Content.ReadFromJsonAsync<SesionDto>())!;

        var turno = (await (await http.PostAsJsonAsync("api/turnos", new SolicitudTurno(caja.Id, dueno.UsuarioId, 50000))).Content.ReadFromJsonAsync<TurnoDto>())!;
        var ventaResp = await http.PostAsJsonAsync("api/ventas", new SolicitudCobro(caja.Id, turno.Id, dueno.UsuarioId,
            [new LineaSolicitada(null, null, 1000, "Recuerdo", 25000)], [new CobroSolicitado(FormaPago.Efectivo, 25000, null)]));
        Assert.True(ventaResp.IsSuccessStatusCode);
        var ticket = (await ventaResp.Content.ReadFromJsonAsync<TicketDto>())!;
        Assert.True((await http.PostAsJsonAsync($"api/turnos/{turno.Id}/corte-z", new SolicitudCorteZ(dueno.UsuarioId, 75000, Pin: "3333"))).IsSuccessStatusCode);
        Assert.True((await http.PostAsJsonAsync($"api/cajas/{caja.Id}/corte-del-dia/cierre", new SolicitudCierreDia(dueno.UsuarioId))).IsSuccessStatusCode);

        var intacto = (await http.GetFromJsonAsync<CorteDelDiaDto>($"api/cajas/{caja.Id}/corte-del-dia?usuarioId={dueno.UsuarioId}"))!;
        Assert.NotNull(intacto.Cierre);
        Assert.Null(intacto.Cierre.CambioAlCerrar);
        Assert.Equal(CadenaBitacora.TextoCompleta, intacto.IntegridadBitacora);

        // Cambia el monto de la venta después de cerrado el día.
        await using (var db = servicio.Base())
        {
            await db.Database.ExecuteSqlRawAsync(
                "UPDATE Ventas SET TotalCentavos = 10000 WHERE Id = @id",
                new SqliteParameter("@id", ticket.VentaId!.Value.ToString().ToUpperInvariant()));
            await db.Database.ExecuteSqlRawAsync(
                "UPDATE Cobros SET MontoCentavos = 10000");
        }

        var cambiado = (await http.GetFromJsonAsync<CorteDelDiaDto>($"api/cajas/{caja.Id}/corte-del-dia?usuarioId={dueno.UsuarioId}"))!;
        Assert.NotNull(cambiado.Cierre?.CambioAlCerrar);
        Assert.Contains("Ya no cuadra con lo que decía al cerrarlo", cambiado.Cierre.CambioAlCerrar);
        Assert.Contains("$250.00", cambiado.Cierre.CambioAlCerrar);
        Assert.Contains("$100.00", cambiado.Cierre.CambioAlCerrar);
    }

    [Fact]
    public async Task Renglones_del_interruptor_con_eleventa_se_encadenan_en_la_bitacora()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync();
        Guid varianteId;
        await using (var db = servicio.Base())
        {
            varianteId = db.Variantes.First().Id;
            db.MapeosImportacion.Add(new MapeoImportacion { Origen = "eleventa", Entidad = nameof(Variante), IdOrigen = "901", IdNuevo = varianteId });
            db.EnviosAEleventa.Add(new EnvioAEleventa { Tipo = TipoEnvioEleventa.Producto, VarianteId = varianteId, CreadoUtc = DateTime.UtcNow });
            await db.SaveChangesAsync();
        }

        await using var piloto = servicio.Fabrica.WithWebHostBuilder(b =>
        {
            b.UseSetting("Eleventa:Activo", "true").UseSetting("Eleventa:Escribir", "true").UseSetting("Eleventa:CatalogoDesdeElPos", "true");
            b.ConfigureTestServices(s => s.AddSingleton<ILecturaParaPrender>(new LecturaParaPrenderDePrueba()));
        });
        var http = piloto.CreateClient();
        var caja = (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))![0];
        var encargado = (await (await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("encargado", "2222"))).Content.ReadFromJsonAsync<SesionDto>())!;

        var interruptor = piloto.Services.GetRequiredService<InterruptorConEleventa>();
        // 1) Al arrancar con envío pendiente escribe «terminando de mandar» sin usuario/caja.
        await interruptor.RevisarAsync();
        // 2) Al vaciarse la bandeja escribe «apagado · terminó de mandar» sin usuario.
        await using (var db = servicio.Base())
        {
            (await db.EnviosAEleventa.SingleAsync(e => e.VarianteId == varianteId)).Estado = EstadoEnvioEleventa.Enviada;
            await db.SaveChangesAsync();
        }
        await interruptor.RevisarAsync();
        // 3) Al prenderse y apagarse manualmente desde la API también escribe con usuario/caja.
        var prendido = await http.PostAsJsonAsync($"api/cajas/{caja.Id}/interruptor/prender",
            new SolicitudPrenderInterruptor(encargado.UsuarioId, PantallaDelInterruptor.Productos));
        Assert.True(prendido.IsSuccessStatusCode, await prendido.Content.ReadAsStringAsync());
        var apagado = await http.PostAsJsonAsync($"api/cajas/{caja.Id}/interruptor/apagar",
            new SolicitudApagarInterruptor(encargado.UsuarioId, AunqueSeUse: true));
        Assert.True(apagado.IsSuccessStatusCode, await apagado.Content.ReadAsStringAsync());

        await using var lectura = servicio.Base();
        var renglones = await lectura.Bitacora.AsNoTracking().OrderBy(b => b.Huella).ToListAsync();
        Assert.Contains(renglones, b => b.UsuarioId == null && b.Detalle.Contains("terminando de mandar", StringComparison.Ordinal));
        Assert.Contains(renglones, b => b.UsuarioId == null && b.Detalle.Contains("terminó de mandar a eleventa", StringComparison.Ordinal));
        Assert.Contains(renglones, b => b.UsuarioId == encargado.UsuarioId && b.Detalle.Contains("prendido", StringComparison.Ordinal));
        Assert.All(renglones, b => Assert.False(string.IsNullOrEmpty(b.Huella)));
        var verificacion = CadenaBitacora.Verificar(renglones);
        Assert.True(verificacion.Completa, verificacion.Mensaje);
    }
}
