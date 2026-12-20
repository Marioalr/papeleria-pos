using Microsoft.AspNetCore.Components;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using PapeleriaPos.Datos;
using PapeleriaPos.Impresion;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Interfaz.Componentes;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Control;
using PapeleriaPos.Nucleo.Turnos;
using PapeleriaPos.Nucleo.Ventas;
using PapeleriaPos.Pruebas.Servicio;
using System.Net.Http.Json;

namespace PapeleriaPos.Pruebas.Interfaz;

/// <summary>
/// Filtros por acción y por persona con totales en la bitácora (A9-57) y estado de la cadena/cierre en el corte del día
/// (A9-10 b y c), operados sin ratón en <see cref="PantallaSinNavegador"/>.
/// </summary>
public class BitacoraYCorteIntegridadPantallaTests
{
    private static async Task<(PantallaSinNavegador Pantalla, CajaDto Caja, SesionDto Dueno, SesionDto Encargado, SesionDto Cajero)>
        AbrirBitacoraAsync(ServicioDePrueba servicio, Func<HttpClient, List<CajaDto>, SesionDto, SesionDto, SesionDto, Task>? preparar = null)
    {
        var http = servicio.Fabrica.CreateClient();
        var cajas = (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!;
        var caja = cajas[0];
        var dueno = (await (await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("dueno", "3333"))).Content.ReadFromJsonAsync<SesionDto>())!;
        var encargado = (await (await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("encargado", "2222"))).Content.ReadFromJsonAsync<SesionDto>())!;
        var cajero = (await (await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("cajero", "1111"))).Content.ReadFromJsonAsync<SesionDto>())!;
        if (preparar is not null)
            await preparar(http, cajas, dueno, encargado, cajero);

        var conexion = new ConexionCaja { Servicio = new Uri("http://localhost/") };
        var servicios = new ServiceCollection()
            .AddSingleton(conexion)
            .AddSingleton(new ClienteCaja(servicio.Fabrica.CreateClient(), conexion))
            .AddSingleton<IJSRuntime>(new PaginaQueContesta())
            .AddScoped<ModuloCaja>()
            .BuildServiceProvider();
        var pantalla = new PantallaSinNavegador(servicios);
        await pantalla.AbrirAsync<ConsultaBitacora>(new()
        {
            [nameof(ConsultaBitacora.Caja)] = caja,
            [nameof(ConsultaBitacora.Sesion)] = dueno,
        });
        await pantalla.EsperarElementoAsync("bitacora-totales");
        return (pantalla, caja, dueno, encargado, cajero);
    }

    [Fact]
    public async Task Consulta_bitacora_filtra_por_accion_y_por_persona_con_teclado_y_suma_totales()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync();
        await using (var db = servicio.Base())
        {
            var sucursal = db.Sucursales.First().Id;
            var caja = db.Cajas.First().Id;
            var cajero = db.Usuarios.Single(u => u.NombreUsuario == "cajero").Id;
            var encargado = db.Usuarios.Single(u => u.NombreUsuario == "encargado").Id;
            var ahora = DateTime.UtcNow;
            db.Bitacora.AddRange(
                new Bitacora
                {
                    SucursalId = sucursal, CajaId = caja, UsuarioId = cajero, Accion = AccionControlada.SalidaEfectivo,
                    Detalle = "Salida de prueba 1", MontoCentavos = 12000, Resultado = ResultadoBitacora.Hecho, FechaUtc = ahora.AddMinutes(-5),
                },
                new Bitacora
                {
                    SucursalId = sucursal, CajaId = caja, UsuarioId = encargado, Accion = AccionControlada.SalidaEfectivo,
                    Detalle = "Salida de prueba 2", MontoCentavos = 8000, Resultado = ResultadoBitacora.Hecho, FechaUtc = ahora.AddMinutes(-4),
                },
                new Bitacora
                {
                    SucursalId = sucursal, CajaId = caja, UsuarioId = cajero, Accion = AccionControlada.Reimprimir,
                    Detalle = "Reimpresión del ticket A-9", MontoCentavos = 5000, AutorizoId = encargado, Resultado = ResultadoBitacora.Autorizado, FechaUtc = ahora.AddMinutes(-3),
                },
                new Bitacora
                {
                    SucursalId = sucursal, CajaId = null, UsuarioId = null, Accion = AccionControlada.EditarCatalogo,
                    Detalle = "Precio de «Goma»: $5.00 → $6.00", MontoCentavos = 600, Resultado = ResultadoBitacora.Hecho, FechaUtc = ahora.AddMinutes(-2),
                });
            await db.SaveChangesAsync();
        }

        var (pantalla, _, _, encargadoSes, cajeroSes) = await AbrirBitacoraAsync(servicio);
        await using (pantalla)
        {
            // Sin filtros: 4 registros, suma $256.00.
            await pantalla.EsperarAsync(t => t.Contains("4 registros", StringComparison.Ordinal) && t.Contains("$256.00", StringComparison.Ordinal),
                "totales iniciales de la bitácora");

            // Filtra por acción «SalidaEfectivo» desde el teclado (selector).
            await pantalla.DispararAsync(await pantalla.PorIdAsync("bitacora-accion"), "onchange",
                new ChangeEventArgs { Value = AccionControlada.SalidaEfectivo.ToString() });
            await pantalla.EsperarAsync(t => t.Contains("2 registros", StringComparison.Ordinal) && t.Contains("$200.00", StringComparison.Ordinal),
                "totales filtrados por acción");

            // Combina con filtro por persona (encargado).
            await pantalla.DispararAsync(await pantalla.PorIdAsync("bitacora-persona"), "onchange",
                new ChangeEventArgs { Value = encargadoSes.UsuarioId.ToString() });
            await pantalla.EsperarAsync(t => t.Contains("1 registro", StringComparison.Ordinal) && t.Contains("$80.00", StringComparison.Ordinal),
                "totales filtrados por acción y persona");

            // Quitar filtros vuelve a mostrar los 4.
            await pantalla.OprimirAsync(await pantalla.PorIdAsync("bitacora-limpiar"));
            await pantalla.EsperarAsync(t => t.Contains("4 registros", StringComparison.Ordinal) && t.Contains("$256.00", StringComparison.Ordinal),
                "totales tras quitar filtros");

            // Filtrar por «Sin usuario» muestra el renglón sin usuario (interruptor / lectura).
            await pantalla.DispararAsync(await pantalla.PorIdAsync("bitacora-persona"), "onchange",
                new ChangeEventArgs { Value = "sin-usuario" });
            await pantalla.EsperarAsync(t => t.Contains("1 registro", StringComparison.Ordinal) && t.Contains("$6.00", StringComparison.Ordinal),
                "renglón sin usuario");

            // Cambiar la fecha a ayer (donde no hubo «Sin usuario») limpia el filtro de persona y vuelve a mostrar 0 registros en lugar de quedarse trabado.
            var ayer = DateOnly.FromDateTime(HoraMexico.ALocal(DateTime.UtcNow)).AddDays(-1).ToString("yyyy-MM-dd");
            await pantalla.DispararAsync(await pantalla.PorIdAsync("bitacora-desde"), "onchange", new ChangeEventArgs { Value = ayer });
            await pantalla.DispararAsync(await pantalla.PorIdAsync("bitacora-hasta"), "onchange", new ChangeEventArgs { Value = ayer });
            await pantalla.EsperarAsync(t => t.Contains("0 registros", StringComparison.Ordinal) && t.Contains("No hay registros en esas fechas", StringComparison.Ordinal),
                "limpieza de filtro al cambiar de día");
            Assert.Empty(pantalla.Errores);
        }
    }

    [Fact]
    public async Task Consulta_bitacora_sin_costos_no_suma_montos_de_costo_en_el_total()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync();
        await using (var db = servicio.Base())
        {
            var sucursal = db.Sucursales.First().Id;
            var encargado = db.Usuarios.Single(u => u.NombreUsuario == "encargado").Id;
            var ahora = DateTime.UtcNow;
            db.Bitacora.AddRange(
                new Bitacora
                {
                    SucursalId = sucursal, UsuarioId = encargado, Accion = AccionControlada.AgregarInventario,
                    Detalle = "Agregó 5 «Lápiz» (había 2, quedan 7). Costo: $3.00 → $4.00", MontoCentavos = 2000, Resultado = ResultadoBitacora.Hecho, FechaUtc = ahora.AddMinutes(-2),
                },
                new Bitacora
                {
                    SucursalId = sucursal, UsuarioId = encargado, Accion = AccionControlada.SalidaEfectivo,
                    Detalle = "Salida de prueba", MontoCentavos = 5000, Resultado = ResultadoBitacora.Hecho, FechaUtc = ahora.AddMinutes(-1),
                });
            await db.SaveChangesAsync();
        }

        var http = servicio.Fabrica.CreateClient();
        var caja = (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))![0];
        var encargadoSes = (await (await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("encargado", "2222"))).Content.ReadFromJsonAsync<SesionDto>())!;
        var conexion = new ConexionCaja { Servicio = new Uri("http://localhost/") };
        var servicios = new ServiceCollection()
            .AddSingleton(conexion)
            .AddSingleton(new ClienteCaja(servicio.Fabrica.CreateClient(), conexion))
            .AddSingleton<IJSRuntime>(new PaginaQueContesta())
            .AddScoped<ModuloCaja>()
            .BuildServiceProvider();
        await using var pantalla = new PantallaSinNavegador(servicios);
        await pantalla.AbrirAsync<ConsultaBitacora>(new()
        {
            [nameof(ConsultaBitacora.Caja)] = caja,
            [nameof(ConsultaBitacora.Sesion)] = encargadoSes,
        });
        await pantalla.EsperarElementoAsync("bitacora-totales");
        await pantalla.EsperarAsync(t => t.Contains("2 registros", StringComparison.Ordinal) && t.Contains("$50.00", StringComparison.Ordinal),
            "total sin incluir costos ocultos");
        var texto = await pantalla.TextoAsync();
        Assert.DoesNotContain("$20.00", texto, StringComparison.Ordinal);
        Assert.DoesNotContain("$70.00", texto, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Reportes_del_dia_muestra_integridad_de_bitacora_y_cambio_al_cerrar()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync();
        var http = servicio.Fabrica.CreateClient();
        var cajas = (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!;
        var caja = cajas[0];
        var dueno = (await (await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("dueno", "3333"))).Content.ReadFromJsonAsync<SesionDto>())!;

        // Abre turno, cobra una venta, hace corte Z y cierra el día.
        var turno = (await (await http.PostAsJsonAsync("api/turnos", new SolicitudTurno(caja.Id, dueno.UsuarioId, 10000))).Content.ReadFromJsonAsync<TurnoDto>())!;
        var cobro = await http.PostAsJsonAsync("api/ventas", new SolicitudCobro(caja.Id, turno.Id, dueno.UsuarioId,
            [new LineaSolicitada(null, null, 1000, "Recuerdo", 15000)], [new CobroSolicitado(FormaPago.Efectivo, 15000, null)]));
        Assert.True(cobro.IsSuccessStatusCode);
        var ticket = (await cobro.Content.ReadFromJsonAsync<TicketDto>())!;
        Assert.True((await http.PostAsJsonAsync($"api/turnos/{turno.Id}/corte-z", new SolicitudCorteZ(dueno.UsuarioId, 25000, Pin: "3333"))).IsSuccessStatusCode);
        Assert.True((await http.PostAsJsonAsync($"api/cajas/{caja.Id}/corte-del-dia/cierre", new SolicitudCierreDia(dueno.UsuarioId))).IsSuccessStatusCode);

        var conexion = new ConexionCaja { Servicio = new Uri("http://localhost/"), CajaId = caja.Id };
        var cliente = new ClienteCaja(servicio.Fabrica.CreateClient(), conexion);
        var servicios = new ServiceCollection()
            .AddSingleton(conexion)
            .AddSingleton(cliente)
            .AddSingleton<IImpresora>(new SinImpresora())
            .AddSingleton<IJSRuntime>(new PaginaQueContesta())
            .AddScoped<ModuloCaja>()
            .BuildServiceProvider();

        await using (var pantalla = new PantallaSinNavegador(servicios))
        {
            await pantalla.AbrirAsync<Reportes>(new()
            {
                [nameof(Reportes.Caja)] = caja,
                [nameof(Reportes.Sesion)] = dueno,
                [nameof(Reportes.Estado)] = new ReportesVistos(),
            });
            await pantalla.EsperarElementoAsync("corte-integridad-bitacora");
            await pantalla.EsperarAsync(t => t.Contains(CadenaBitacora.TextoCompleta, StringComparison.Ordinal),
                "estado intacto de la bitácora");
        }

        // Altera un dato del día cerrado y de la bitácora directamente en la base para comprobar ambos avisos.
        await using (var db = servicio.Base())
        {
            await db.Database.ExecuteSqlRawAsync(
                "UPDATE Ventas SET TotalCentavos = 9000 WHERE Id = @id",
                new Microsoft.Data.Sqlite.SqliteParameter("@id", ticket.VentaId!.Value.ToString().ToUpperInvariant()));
            await db.Database.ExecuteSqlRawAsync(
                "UPDATE Cobros SET MontoCentavos = 9000");
            await db.Database.ExecuteSqlRawAsync(
                "UPDATE Bitacora SET Detalle = 'Cambiado' WHERE Id = (SELECT Id FROM Bitacora ORDER BY Huella LIMIT 1)");
        }

        await using (var pantalla = new PantallaSinNavegador(servicios))
        {
            await pantalla.AbrirAsync<Reportes>(new()
            {
                [nameof(Reportes.Caja)] = caja,
                [nameof(Reportes.Sesion)] = dueno,
                [nameof(Reportes.Estado)] = new ReportesVistos(),
            });
            await pantalla.EsperarElementoAsync("rep-cierre-cambio");
            var texto = await pantalla.TextoAsync();
            Assert.Contains("Ya no cuadra con lo que decía al cerrarlo", texto, StringComparison.Ordinal);
            Assert.Contains("$150.00", texto, StringComparison.Ordinal);
            Assert.Contains("cambió algo desde el", texto, StringComparison.OrdinalIgnoreCase);
            var avisoIntegridad = await pantalla.PorIdAsync("corte-integridad-bitacora");
            Assert.Equal("vn-alerta", avisoIntegridad.Atributos.GetValueOrDefault("class")?.ToString());
            Assert.Empty(pantalla.Errores);
        }
    }

    [Fact]
    public async Task Salir_con_teclado_y_para_revisar_hoy_muestran_integridad_cambio_al_cerrar_y_renglones_nuevos()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync();
        var http = servicio.Fabrica.CreateClient();
        var caja = (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))![0];
        var dueno = (await (await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("dueno", "3333"))).Content.ReadFromJsonAsync<SesionDto>())!;

        var turno = (await (await http.PostAsJsonAsync("api/turnos", new SolicitudTurno(caja.Id, dueno.UsuarioId, 10000))).Content.ReadFromJsonAsync<TurnoDto>())!;
        var cobro = await http.PostAsJsonAsync("api/ventas", new SolicitudCobro(caja.Id, turno.Id, dueno.UsuarioId,
            [new LineaSolicitada(null, null, 1000, "Recuerdo", 15000)], [new CobroSolicitado(FormaPago.Efectivo, 15000, null)]));
        Assert.True(cobro.IsSuccessStatusCode);
        var ticket = (await cobro.Content.ReadFromJsonAsync<TicketDto>())!;
        Assert.True((await http.PostAsJsonAsync($"api/turnos/{turno.Id}/corte-z", new SolicitudCorteZ(dueno.UsuarioId, 25000, Pin: "3333"))).IsSuccessStatusCode);
        Assert.True((await http.PostAsJsonAsync($"api/cajas/{caja.Id}/corte-del-dia/cierre", new SolicitudCierreDia(dueno.UsuarioId))).IsSuccessStatusCode);

        // Siembra los 4 tipos nuevos de «Para revisar hoy» (A9-57) y altera la venta cerrada + un renglón previo para probar ambos avisos.
        await using (var db = servicio.Base())
        {
            var sucursal = db.Sucursales.First().Id;
            var cajero = db.Usuarios.Single(u => u.NombreUsuario == "cajero").Id;
            var encargado = db.Usuarios.Single(u => u.NombreUsuario == "encargado").Id;
            var ahora = DateTime.UtcNow;
            db.Bitacora.AddRange(
                new Bitacora
                {
                    SucursalId = sucursal, CajaId = caja.Id, UsuarioId = cajero, Accion = AccionControlada.SalidaEfectivo,
                    Detalle = "Salida de efectivo de $180.00 (papelería)", MontoCentavos = 18000, Resultado = ResultadoBitacora.Hecho, FechaUtc = ahora.AddMinutes(-4),
                },
                new Bitacora
                {
                    SucursalId = sucursal, CajaId = caja.Id, UsuarioId = cajero, Accion = AccionControlada.Reimprimir,
                    Detalle = "Reimpresión del ticket A-7. Motivo: se atoró", MontoCentavos = 7000, AutorizoId = encargado, Resultado = ResultadoBitacora.Autorizado, FechaUtc = ahora.AddMinutes(-3),
                },
                new Bitacora
                {
                    SucursalId = sucursal, CajaId = caja.Id, UsuarioId = encargado, Accion = AccionControlada.AgregarInventario,
                    Detalle = "Agregó 4 «Goma» (había 1, quedan 5). Costo: $5.00 → $6.00", MontoCentavos = 2400, Resultado = ResultadoBitacora.Hecho, FechaUtc = ahora.AddMinutes(-2),
                },
                new Bitacora
                {
                    SucursalId = sucursal, CajaId = null, UsuarioId = encargado, Accion = AccionControlada.EditarCatalogo,
                    Detalle = "Precio de «Goma»: $10.00 → $12.00", MontoCentavos = 1200, Resultado = ResultadoBitacora.Hecho, FechaUtc = ahora.AddMinutes(-1),
                });
            await db.SaveChangesAsync();

            await db.Database.ExecuteSqlRawAsync(
                "UPDATE Ventas SET TotalCentavos = 9000 WHERE Id = @id",
                new SqliteParameter("@id", ticket.VentaId!.Value.ToString().ToUpperInvariant()));
            await db.Database.ExecuteSqlRawAsync("UPDATE Cobros SET MontoCentavos = 9000");
            await db.Database.ExecuteSqlRawAsync(
                "UPDATE Bitacora SET Detalle = 'Alterado' WHERE Id = (SELECT Id FROM Bitacora WHERE Accion = 'CorteDelDia' ORDER BY Huella LIMIT 1)");
        }

        var conexion = new ConexionCaja { Servicio = new Uri("http://localhost/"), CajaId = caja.Id };
        var cliente = new ClienteCaja(new HttpClient(servicio.Fabrica.Server.CreateHandler()), conexion);
        var servicios = new ServiceCollection()
            .AddSingleton(conexion)
            .AddSingleton(cliente)
            .AddSingleton<IImpresora>(new SinImpresora())
            .AddSingleton<IJSRuntime>(new PaginaQueContesta())
            .AddScoped<ModuloCaja>()
            .BuildServiceProvider();

        // 1) Reportes › Hoy (con el día cerrado): «Para revisar hoy» enseña los 4 tipos nuevos de A9-57 y los avisos de cierre e integridad.
        await using (var p = new PantallaSinNavegador(servicios))
        {
            await p.AbrirAsync<Reportes>(new()
            {
                [nameof(Reportes.Caja)] = caja,
                [nameof(Reportes.Sesion)] = dueno,
                [nameof(Reportes.Estado)] = new ReportesVistos(),
            });
            await p.EsperarElementoAsync("rep-cierre-cambio");
            await p.EsperarAsync(t => PantallaSinNavegador.Limpio(t).Contains("Salida de efectivo", StringComparison.Ordinal),
                "renglones nuevos de Para revisar hoy");
            var cambio = PantallaSinNavegador.Limpio((await p.PorIdAsync("rep-cierre-cambio")).Texto);
            Assert.Contains("Ya no cuadra con lo que decía al cerrarlo", cambio, StringComparison.Ordinal);
            var cerrarCambio = PantallaSinNavegador.Limpio((await p.PorIdAsync("cerrar-cierre-cambio")).Texto);
            Assert.Contains("Ya no cuadra con lo que decía al cerrarlo", cerrarCambio, StringComparison.Ordinal);
            var revisar = PantallaSinNavegador.Limpio((await p.PorIdAsync("para-revisar")).Texto);
            Assert.Contains("Salida de efectivo", revisar, StringComparison.Ordinal);
            Assert.Contains("Reimpresión", revisar, StringComparison.Ordinal);
            Assert.Contains("Agregar inventario", revisar, StringComparison.Ordinal);
            Assert.Contains("Precio en catálogo", revisar, StringComparison.Ordinal);
            Assert.Contains("Salida de efectivo de $180.00", revisar, StringComparison.Ordinal);
            Assert.Contains("Reimpresión del ticket A-7", revisar, StringComparison.Ordinal);
            Assert.Empty(p.Errores);
        }

        // 2) Abre otro turno para abrir Salir con Ctrl+S desde PantallaVenta (solo teclado) y comprueba el aviso de bitácora.
        var turno2 = (await (await http.PostAsJsonAsync("api/turnos", new SolicitudTurno(caja.Id, dueno.UsuarioId, 10000))).Content.ReadFromJsonAsync<TurnoDto>())!;
        await using (var p = new PantallaSinNavegador(servicios))
        {
            var venta = await p.AbrirAsync<PantallaVenta>(new()
            {
                [nameof(PantallaVenta.Caja)] = caja,
                [nameof(PantallaVenta.Sesion)] = dueno,
                [nameof(PantallaVenta.Turno)] = turno2,
            });
            await p.EsperarAsync(t => t.Contains("Copia B/N", StringComparison.Ordinal), "los rápidos");
            await p.Dispatcher.InvokeAsync(() => venta.Tecla("Ctrl+S", null));
            await p.EsperarElementoAsync("salir-integridad-bitacora");
            var integridad = await p.PorIdAsync("salir-integridad-bitacora");
            Assert.Contains("cambió algo desde el", PantallaSinNavegador.Limpio(integridad.Texto), StringComparison.OrdinalIgnoreCase);
            Assert.Equal("vn-corte-error", integridad.Atributos.GetValueOrDefault("class")?.ToString());
            await p.Dispatcher.InvokeAsync(() => venta.Tecla("Escape", null));
            Assert.DoesNotContain((await p.LeerAsync()).Elementos, e => e.Id == "salir-venta-de-hoy");
            Assert.Empty(p.Errores);
        }
    }
}
