using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PapeleriaPos.Datos;
using PapeleriaPos.Impresiones;
using PapeleriaPos.Impresiones.Contratos;
using PapeleriaPos.Impresiones.Datos;
using PapeleriaPos.Interfaz.Componentes;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Avisos;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Control;
using PapeleriaPos.Nucleo.Telegram;
using PapeleriaPos.Nucleo.Turnos;
using PapeleriaPos.Nucleo.Ventas;
using PapeleriaPos.Servicio.Telegram;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// «Para revisar hoy» (auditoría 2, A9-50, A9-52, A9-53, A0-02 y A8-02; dueño, 2026-12-03, D5 y D6): lo del día por persona, junto al corte del
/// día y en el «!» de quien lo ve, sin Telegram. Cada prueba con su servicio: la bitácora y los avisos son de la sucursal y del día. Las de «hoy»
/// empiezan lejos de la medianoche (<see cref="LejosDeLaMedianoche"/>), y la que anota algo de hace un rato, ese rato después de ella; la
/// primera usa un día que ya pasó.
/// </summary>
public sealed class ParaRevisarHoyTests
{
    private static async Task<T> Leer<T>(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        return (await r.Content.ReadFromJsonAsync<T>())!;
    }

    private static string Fecha(DateOnly fecha) => fecha.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private sealed record Tienda(ServicioDePrueba Servicio, HttpClient Http, CajaDto Caja, SesionDto Cajero, SesionDto Encargado, SesionDto Dueno) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync() => await Servicio.DisposeAsync();
    }

    private static async Task<Tienda> AbrirAsync()
    {
        var servicio = await ServicioDePrueba.CrearAsync();
        var http = servicio.Fabrica.CreateClient();
        var caja = (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single();
        async Task<SesionDto> Entrar(string usuario, string pin) => await Leer<SesionDto>(await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada(usuario, pin)));
        return new Tienda(servicio, http, caja, await Entrar("cajero", "1111"), await Entrar("encargado", "2222"), await Entrar("dueno", "3333"));
    }

    private static string Ruta(Tienda t, SesionDto quien, DateOnly? fecha = null) =>
        $"api/cajas/{t.Caja.Id}/corte-del-dia/para-revisar?usuarioId={quien.UsuarioId}" + (fecha is { } f ? $"&fecha={Fecha(f)}" : "");

    private static async Task<ParaRevisarDto> ParaRevisarAsync(Tienda t, SesionDto quien, DateOnly? fecha = null) =>
        await Leer<ParaRevisarDto>(await t.Http.GetAsync(Ruta(t, quien, fecha)));

    private static Task<List<AvisoDto>> AvisosAsync(Tienda t, SesionDto? quien) =>
        t.Http.GetFromJsonAsync<List<AvisoDto>>($"api/sucursales/{t.Caja.SucursalId}/avisos?cajaId={t.Caja.Id}"
            + (quien is null ? "" : $"&usuarioId={quien.UsuarioId}"))!;

    private static DateTime A(DateOnly dia, int hora, int minuto = 0) => HoraMexico.AUtc(dia.ToDateTime(new TimeOnly(hora, minuto)));

    /// <summary>Un renglón de la bitácora a esa hora, como lo dejaría el servicio.</summary>
    private static Bitacora Renglon(Tienda t, Guid? quien, AccionControlada accion, string detalle, long? monto, DateTime fechaUtc,
        SesionDto? autorizo = null, ResultadoBitacora resultado = ResultadoBitacora.Hecho) =>
        new()
        {
            SucursalId = t.Caja.SucursalId, CajaId = t.Caja.Id, UsuarioId = quien, Accion = accion, Detalle = detalle, MontoCentavos = monto,
            AutorizoId = autorizo?.UsuarioId, Resultado = resultado, FechaUtc = fechaUtc,
        };

    private static async Task GuardarAsync(Tienda t, params Bitacora[] renglones)
    {
        await using var db = t.Servicio.Base();
        db.Bitacora.AddRange(renglones);
        await db.SaveChangesAsync();
    }

    /// <summary>
    /// Un renglón de alguien que esta tienda no tiene (lo dejó otra caja con un usuario que aquí no existe): la base lo impediría, así que
    /// se guarda sin revisar esa relación, en su propia conexión.
    /// </summary>
    private static async Task GuardarSinSuUsuarioAsync(Tienda t, Bitacora renglon)
    {
        await using var db = t.Servicio.Base();
        await db.Database.OpenConnectionAsync();
        await db.Database.ExecuteSqlRawAsync("PRAGMA foreign_keys = OFF");
        db.Bitacora.Add(renglon);
        await db.SaveChangesAsync();
    }

    private static async Task NivelAsync(Tienda t, SesionDto quien, AccionControlada accion, NivelPermiso nivel)
    {
        await using var db = t.Servicio.Base();
        (await db.PermisosUsuario.SingleAsync(p => p.UsuarioId == quien.UsuarioId && p.Accion == accion)).Nivel = nivel;
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Junta_lo_del_dia_por_persona_con_quien_lo_autorizo_y_sin_costos_para_quien_no_los_ve()
    {
        // Un día que ya pasó: aunque la prueba cruce la medianoche, sigue siendo el mismo.
        var hoy = await LejosDeLaMedianoche.HoyAsync();
        var (dia, antes) = (hoy.AddDays(-2), hoy.AddDays(-3));
        await using var t = await AbrirAsync();
        // El cajero atendió un turno ese día; el encargado, no.
        var turno = await Leer<TurnoDto>(await t.Http.PostAsJsonAsync("api/turnos", new SolicitudTurno(t.Caja.Id, t.Cajero.UsuarioId, 50000)));
        await using (var db = t.Servicio.Base())
        {
            (await db.Turnos.SingleAsync(x => x.Id == turno.Id)).AbiertoUtc = A(dia, 8);
            await db.SaveChangesAsync();
        }
        var desconocido = Guid.NewGuid();
        await GuardarAsync(t,
            Renglon(t, t.Cajero.UsuarioId, AccionControlada.Descuento, "Descuento de $10.00 en la venta A-3", 1000, A(dia, 9), autorizo: t.Encargado),
            Renglon(t, t.Cajero.UsuarioId, AccionControlada.ContarInventario, "Contó «Lápiz de prueba»: había 5, hay 4", 300, A(dia, 10)),
            Renglon(t, t.Cajero.UsuarioId, AccionControlada.Merma, ParaRevisar.NoVendida("«Impresión 3»", "salió mal", 600, null), 120, A(dia, 11)),
            Renglon(t, t.Encargado.UsuarioId, AccionControlada.CostearCompra,
                "Cerró la compra C-3 de «Proveedor de prueba»: 12 productos por $1,234.00. Diferencias: no llegó «Folder de prueba»", 123400, A(dia, 12)),
            // Una compra con productos debajo del margen, sin diferencias: también se revisa.
            Renglon(t, t.Encargado.UsuarioId, AccionControlada.CostearCompra,
                $"Cerró la compra C-5 de «Proveedor de prueba»: 3 productos por $90.00{ParaRevisar.MarcaMargenBajo}1 producto (el precio no cambió)", 9000, A(dia, 13)),
            Renglon(t, null, AccionControlada.Devolucion, "Devolución del ticket 7 de eleventa", 2500, A(dia, 14)),
            // Lo que no se junta: una compra sin diferencias, lo negado (no se hizo), lo que no es para revisar (primera impresión / entrada),
            // un servicio de rutina y lo de otro día.
            Renglon(t, t.Encargado.UsuarioId, AccionControlada.CostearCompra, "Cerró la compra C-4 de «Proveedor de prueba»: 2 productos por $50.00", 5000, A(dia, 12)),
            Renglon(t, t.Encargado.UsuarioId, AccionControlada.AjustarInventario, "Ajustó «Lápiz de prueba»: 5 → 1", 400, A(dia, 13), resultado: ResultadoBitacora.Negado),
            Renglon(t, t.Cajero.UsuarioId, AccionControlada.Reimprimir, "Primera impresión del ticket A-3: no salió al cobrar (no es una reimpresión)", null, A(dia, 15)),
            Renglon(t, t.Cajero.UsuarioId, AccionControlada.CambiarPrecio,
                ParaRevisar.ServicioMarcado("Precio de «Impresión 4»: $3.00 → $25.00", "CURP", debajoDeSuPrecio: false), 2500, A(dia, 16)),
            Renglon(t, t.Cajero.UsuarioId, AccionControlada.Descuento, "Descuento de $5.00 en la venta A-1", 500, A(antes, 20)));
        // Alguien que esta tienda no conoce: aparte de lo de eleventa.
        await GuardarSinSuUsuarioAsync(t, Renglon(t, desconocido, AccionControlada.Descuento, "Descuento de $2.00 en la venta A-8", 200, A(dia, 15)));

        // El dueño lo ve todo, con los costos, por persona y del primero al último.
        var completo = await ParaRevisarAsync(t, t.Dueno, dia);
        Assert.Equal((dia, true, 7), (completo.Fecha, completo.ConCostos, completo.Total));
        var otro = ParaRevisar.UsuarioDesconocido(desconocido);
        Assert.Equal(new[] { t.Cajero.Nombre, t.Encargado.Nombre, ParaRevisar.SinUsuario, otro }.OrderBy(n => n, StringComparer.CurrentCulture),
            completo.Personas.Select(p => p.Nombre));
        var cajero = completo.Personas.Single(p => p.Nombre == t.Cajero.Nombre);
        Assert.Equal([(QueRevisar.Descuento, 1000L, t.Encargado.Nombre), (QueRevisar.Conteo, 300L, null), (QueRevisar.NoVendida, 120L, null)],
            cajero.Renglones.Select(r => (r.Que, r.MontoCentavos, r.Autorizo)));
        Assert.All(cajero.Renglones, r => Assert.Equal((t.Caja.Nombre, false), (r.Caja, r.SinConexion)));
        Assert.Equal(new TimeOnly(9, 0), TimeOnly.FromDateTime(cajero.Renglones[0].HoraLocal));
        var encargado = completo.Personas.Single(p => p.Nombre == t.Encargado.Nombre);
        Assert.Equal([(QueRevisar.Compra, 123400L), (QueRevisar.Compra, 9000L)], encargado.Renglones.Select(r => (r.Que, r.MontoCentavos ?? 0)));
        Assert.Contains("12 productos por $1,234.00", encargado.Renglones[0].Detalle);
        Assert.Equal(QueRevisar.Devolucion, Assert.Single(completo.Personas.Single(p => p.Nombre == ParaRevisar.SinUsuario).Renglones).Que);
        Assert.Equal(QueRevisar.Descuento, Assert.Single(completo.Personas.Single(p => p.Nombre == otro).Renglones).Que);
        Assert.Equal("2 descuentos, 1 devolución, 1 impresión no vendida, 1 conteo y 2 compras para revisar", ParaRevisar.Resumen(completo.Cuantos()));

        // Quien contó también atendió un turno: se dice (A9-53), sin impedirlo.
        Assert.Equal((true, false), (cajero.AtendioUnTurno, encargado.AtendioUnTurno));
        Assert.True(ParaRevisarHoy.ContoYAtendio(cajero));
        Assert.False(ParaRevisarHoy.ContoYAtendio(encargado));

        // Otro día, lo de ese día; uno que no ha llegado, no.
        Assert.Equal(QueRevisar.Descuento, Assert.Single(Assert.Single((await ParaRevisarAsync(t, t.Dueno, antes)).Personas).Renglones).Que);
        Assert.Equal(HttpStatusCode.BadRequest, (await t.Http.GetAsync(Ruta(t, t.Dueno, hoy.AddDays(30)))).StatusCode);

        // Sin «Ver y cerrar el corte del día», no; con él y sin «Ver costos, utilidad y margen», sin los costos (A0-02).
        Assert.Equal(HttpStatusCode.Forbidden, (await t.Http.GetAsync(Ruta(t, t.Encargado, dia))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await t.Http.GetAsync(Ruta(t, t.Cajero, dia))).StatusCode);
        await NivelAsync(t, t.Encargado, AccionControlada.CorteDelDia, NivelPermiso.Permitido);
        var sinCostos = await ParaRevisarAsync(t, t.Encargado, dia);
        Assert.Equal((false, 7), (sinCostos.ConCostos, sinCostos.Total));
        Assert.Equal([1000L, null, null], sinCostos.Personas.Single(p => p.Nombre == t.Cajero.Nombre).Renglones.Select(r => r.MontoCentavos));
        var comprasSinCosto = sinCostos.Personas.Single(p => p.Nombre == t.Encargado.Nombre).Renglones;
        Assert.Equal(("Cerró la compra C-3 de «Proveedor de prueba»: 12 productos. Diferencias: no llegó «Folder de prueba»", (long?)null),
            (comprasSinCosto[0].Detalle, comprasSinCosto[0].MontoCentavos));
        Assert.All(comprasSinCosto, r => Assert.DoesNotContain("$", r.Detalle));
        // Lo que no se cobró de la impresión es su precio, no su costo: se queda.
        Assert.Equal("«Impresión 3» no vendida (salió mal): no se cobraron $6.00",
            sinCostos.Personas.Single(p => p.Nombre == t.Cajero.Nombre).Renglones.Single(r => r.Que == QueRevisar.NoVendida).Detalle);
    }

    [Fact]
    public async Task El_aviso_del_dia_lo_ve_quien_ve_el_corte_y_se_va_al_cerrar_el_dia()
    {
        await LejosDeLaMedianoche.HoyAsync();
        await using var t = await AbrirAsync();
        var ahora = DateTime.UtcNow;
        await GuardarAsync(t,
            Renglon(t, t.Cajero.UsuarioId, AccionControlada.CancelarTicket, "Canceló el ticket A-2", 4500, ahora, autorizo: t.Encargado),
            Renglon(t, t.Cajero.UsuarioId, AccionControlada.QuitarProducto, "Quitó «Lápiz de prueba» antes de cobrar", 500, ahora.AddSeconds(1)),
            Renglon(t, t.Cajero.UsuarioId, AccionControlada.QuitarProducto, "Quitó «Goma de prueba» antes de cobrar", 300, ahora.AddSeconds(2)),
            Renglon(t, t.Cajero.UsuarioId, AccionControlada.Descuento, "Descuento de $10.00 en la venta A-3", 1000, ahora.AddSeconds(3)),
            // Un servicio de rutina queda en la bitácora, pero no en el aviso.
            Renglon(t, t.Cajero.UsuarioId, AccionControlada.CambiarPrecio,
                ParaRevisar.ServicioMarcado("Precio de «Impresión 4»: $3.00 → $25.00", "CURP", debajoDeSuPrecio: false), 2500, ahora.AddSeconds(4)));
        // Una caja dice en su latido que dos cosas de cuando estuvo sin conexión no pudieron subir.
        t.Servicio.Fabrica.Services.GetRequiredService<PresenciaCajas>().Bandeja(t.Caja.Id, 0, 2, DateTime.UtcNow);

        // Una caja de antes no dice quién entró, y el cajero no ve el corte del día: ninguno de «Para revisar».
        Assert.DoesNotContain(await AvisosAsync(t, null), a => a.Modulo == ModulosDeAvisos.Control.Clave);
        Assert.DoesNotContain(await AvisosAsync(t, t.Cajero), a => a.Modulo == ModulosDeAvisos.Control.Clave);

        // El dueño: primero lo que no subió (atención), luego el resumen del día (informativo), con dónde verlo.
        var avisos = (await AvisosAsync(t, t.Dueno)).Where(a => a.Modulo == ModulosDeAvisos.Control.Clave).ToList();
        Assert.Equal([NivelAviso.Atencion, NivelAviso.Informativo], avisos.Select(a => a.Nivel));
        Assert.Equal($"{t.Caja.Nombre}: 2 cosas no pudieron subir", avisos[0].Titulo);
        Assert.Equal(("Hoy: 1 ticket cancelado, 2 eliminados antes de cobrar y 1 descuento", PapeleriaPos.Servicio.ApiAvisos.DondeSeVe),
            (avisos[1].Titulo, avisos[1].Texto));
        Assert.True((avisos[1].DesdeLocal - HoraMexico.ALocal(ahora)).Duration() < TimeSpan.FromSeconds(1), $"Desde {avisos[1].DesdeLocal:O}");
        // El mismo aviso en cada consulta: la caja no lo toma por nuevo.
        Assert.Equal(avisos.Select(a => a.Id), (await AvisosAsync(t, t.Dueno)).Where(a => a.Modulo == ModulosDeAvisos.Control.Clave).Select(a => a.Id));

        // Al cerrar el día, el resumen se va; lo que no subió sigue mientras la caja lo diga.
        await Leer<object>(await t.Http.PostAsJsonAsync($"api/cajas/{t.Caja.Id}/corte-del-dia/cierre", new SolicitudCierreDia(t.Dueno.UsuarioId)));
        var despues = Assert.Single(await AvisosAsync(t, t.Dueno), a => a.Modulo == ModulosDeAvisos.Control.Clave);
        Assert.Equal(avisos[0].Id, despues.Id);
        t.Servicio.Fabrica.Services.GetRequiredService<PresenciaCajas>().Bandeja(t.Caja.Id, 0, 0, DateTime.UtcNow);
        Assert.DoesNotContain(await AvisosAsync(t, t.Dueno), a => a.Modulo == ModulosDeAvisos.Control.Clave);

        // Si los de «Para revisar» no se pueden calcular, el «!» sigue con los guardados de los demás módulos.
        using (var alcance = t.Servicio.Fabrica.Services.CreateScope())
        {
            var db = alcance.ServiceProvider.GetRequiredService<PosDbContext>();
            await new RegistroAvisos(db).PonerAsync(new AvisoNuevo(t.Caja.SucursalId, "inventario", "sin-contar", NivelAviso.Atencion,
                "No se ha contado nada hoy", "Cuenta un departamento antes de cerrar."));
            await db.SaveChangesAsync();
        }
        await using (var db = t.Servicio.Base())
            await db.Database.ExecuteSqlRawAsync("ALTER TABLE \"Bitacora\" RENAME TO \"BitacoraFueraDeLugar\"");
        var guardados = await t.Http.GetAsync($"api/sucursales/{t.Caja.SucursalId}/avisos?cajaId={t.Caja.Id}&usuarioId={t.Dueno.UsuarioId}");
        Assert.Equal("No se ha contado nada hoy", Assert.Single(await Leer<List<AvisoDto>>(guardados)).Titulo);
    }

    [Fact]
    public async Task Lo_que_llego_despues_de_su_corte_va_a_nombre_del_cajero_y_avisa()
    {
        await LejosDeLaMedianoche.HoyAsync();
        await using var t = await AbrirAsync();
        var turno = await Leer<TurnoDto>(await t.Http.PostAsJsonAsync("api/turnos", new SolicitudTurno(t.Caja.Id, t.Cajero.UsuarioId, 50000)));
        var venta = await Leer<TicketDto>(await t.Http.PostAsJsonAsync("api/ventas", new SolicitudCobro(t.Caja.Id, turno.Id, t.Cajero.UsuarioId,
            [new LineaSolicitada(null, null, 1000, "Recuerdo", 12000)], [new CobroSolicitado(FormaPago.Efectivo, 12000)])));
        // Así queda una venta de una caja sin conexión que subió cuando su turno ya tenía corte (de hace un minuto).
        await using (var db = t.Servicio.Base())
        {
            (await db.Turnos.SingleAsync(x => x.Id == turno.Id)).CerradoUtc = DateTime.UtcNow.AddMinutes(-1);
            (await db.Ventas.SingleAsync(v => v.Id == venta.VentaId)).FueraDeCorteUtc = DateTime.UtcNow;
            await db.SaveChangesAsync();
        }

        var renglon = Assert.Single(Assert.Single((await ParaRevisarAsync(t, t.Dueno)).Personas, p => p.Nombre == t.Cajero.Nombre).Renglones);
        Assert.Equal((QueRevisar.DespuesDelCorte, 12000L, true, t.Caja.Nombre), (renglon.Que, renglon.MontoCentavos, renglon.SinConexion, renglon.Caja));
        Assert.StartsWith($"La venta {venta.Folio}, cobrada a las ", renglon.Detalle);
        Assert.EndsWith("llegó cuando su turno ya tenía corte, y ese corte no la incluye", renglon.Detalle);

        var aviso = Assert.Single(await AvisosAsync(t, t.Dueno), a => a.Modulo == ModulosDeAvisos.Control.Clave);
        Assert.Equal((NivelAviso.Atencion, "1 llegó después de su corte"), (aviso.Nivel, aviso.Titulo));

        // Un turno cortado hace más de un mes ya no se busca: es la cota de lo que se lee cada 30 segundos.
        await using (var db = t.Servicio.Base())
        {
            (await db.Turnos.SingleAsync(x => x.Id == turno.Id)).CerradoUtc = DateTime.UtcNow.AddDays(-(RegistroParaRevisar.DiasDespuesDelCorte + 2));
            await db.SaveChangesAsync();
        }
        Assert.Empty((await ParaRevisarAsync(t, t.Dueno)).Personas);
        Assert.DoesNotContain(await AvisosAsync(t, t.Dueno), a => a.Modulo == ModulosDeAvisos.Control.Clave);
    }

    /// <summary>
    /// Lo que subió sin conexión y el servicio dejó «Por revisar» (auditoría 2, A9-01 y A9-02) se junta aquí, de cualquier acción, y cuenta
    /// en el «!»: una salida de efectivo sin motivo, como la subiría la caja.
    /// </summary>
    [Fact]
    public async Task Lo_que_subio_sin_conexion_y_quedo_por_revisar_se_junta_y_avisa()
    {
        await LejosDeLaMedianoche.HoyAsync();
        await using var t = await AbrirAsync();
        var turno = await Leer<TurnoDto>(await t.Http.PostAsJsonAsync("api/turnos", new SolicitudTurno(t.Caja.Id, t.Cajero.UsuarioId, 50000)));
        var salida = new MovimientoContingenciaDto(Guid.NewGuid(), TipoMovimientoCaja.Salida, 5100, " ", t.Cajero.UsuarioId, DateTime.UtcNow);
        var subida = await t.Http.PostAsJsonAsync($"api/bandeja/turnos/{turno.Id}/movimientos", salida);
        Assert.True(subida.IsSuccessStatusCode, await subida.Content.ReadAsStringAsync());

        var renglon = Assert.Single(Assert.Single((await ParaRevisarAsync(t, t.Dueno)).Personas, p => p.Nombre == t.Cajero.Nombre).Renglones);
        Assert.Equal((QueRevisar.PorRevisar, 5100L, true, t.Caja.Nombre), (renglon.Que, renglon.MontoCentavos, renglon.SinConexion, renglon.Caja));
        Assert.Contains("sin motivo", renglon.Detalle);
        Assert.Equal(("Por revisar", "1 por revisar"), (ParaRevisar.Titulo(renglon.Que), ParaRevisar.Cuantos(renglon.Que, 1)));

        var aviso = Assert.Single(await AvisosAsync(t, t.Dueno), a => a.Modulo == ModulosDeAvisos.Control.Clave);
        Assert.Equal((NivelAviso.Atencion, "Hoy: 1 por revisar"), (aviso.Nivel, aviso.Titulo));
    }

    /// <summary>Lo que subiría la bandeja de la caja: un renglón de su bitácora, anotado a esa hora.</summary>
    private static async Task SubirAsync(Tienda t, params BitacoraContingenciaDto[] renglones)
    {
        foreach (var renglon in renglones)
        {
            var subida = await t.Http.PostAsJsonAsync("api/bandeja/bitacora", renglon);
            Assert.True(subida.IsSuccessStatusCode, await subida.Content.ReadAsStringAsync());
        }
    }

    private static string Dia(DateOnly fecha) => fecha.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

    /// <summary>
    /// Lo que la caja anotó otro día y sube hoy (revisión del #354, C5): si queda «Por revisar», sale hoy en «Para revisar hoy» y en el «!»,
    /// sea de ayer o de hace meses, con la hora de la caja en su detalle; el renglón de la caja se queda en su día. Lo de hoy sale una sola
    /// vez, y lo que sube dos veces no se repite.
    /// </summary>
    [Fact]
    public async Task Lo_por_revisar_que_sube_con_fecha_de_otro_dia_sale_el_dia_que_llega()
    {
        // Lo «de hoy» la caja lo anotó hace 5 minutos: para que sea de hoy, la prueba empieza por lo menos 5 minutos después de la medianoche.
        var hoy = await LejosDeLaMedianoche.HoyAsync(TimeSpan.FromMinutes(5));
        await using var t = await AbrirAsync();
        BitacoraContingenciaDto Renglon(string detalle, DateTime fechaUtc) => new(Guid.NewGuid(), t.Caja.SucursalId, t.Caja.Id, t.Cajero.UsuarioId,
            AccionControlada.AdministrarCajas, detalle, null, null, ResultadoBitacora.Hecho, fechaUtc);
        var (deAyer, deMeses, deHoy) = (Renglon("Prueba de ayer", A(hoy.AddDays(-1), 21, 40)), Renglon("Prueba de hace meses", A(hoy.AddMonths(-3), 10)),
            Renglon("Prueba de hoy", DateTime.UtcNow.AddMinutes(-5)));

        await SubirAsync(t, deAyer, deMeses, deHoy, deAyer);

        var renglones = Assert.Single((await ParaRevisarAsync(t, t.Dueno)).Personas, p => p.Nombre == t.Cajero.Nombre).Renglones;
        Assert.Equal(3, renglones.Count);
        Assert.All(renglones, r => Assert.Equal((QueRevisar.PorRevisar, true, t.Caja.Nombre), (r.Que, r.SinConexion, r.Caja)));
        Assert.Contains(renglones, r => r.Detalle.StartsWith("Prueba de hoy") && !r.Detalle.Contains("lo anotó la caja"));
        Assert.Contains(renglones, r => r.Detalle.StartsWith("Prueba de ayer") && r.Detalle.Contains($"lo anotó la caja el {Dia(hoy.AddDays(-1))} a las 21:40"));
        Assert.Contains(renglones, r => r.Detalle.StartsWith("Prueba de hace meses") && r.Detalle.Contains($"lo anotó la caja el {Dia(hoy.AddMonths(-3))} a las 10:00"));
        var aviso = Assert.Single(await AvisosAsync(t, t.Dueno), a => a.Modulo == ModulosDeAvisos.Control.Clave);
        Assert.Equal((NivelAviso.Atencion, "Hoy: 3 por revisar"), (aviso.Nivel, aviso.Titulo));

        var deSuDia = Assert.Single(Assert.Single((await ParaRevisarAsync(t, t.Dueno, hoy.AddDays(-1))).Personas, p => p.Nombre == t.Cajero.Nombre).Renglones);
        Assert.Equal((QueRevisar.PorRevisar, new TimeOnly(21, 40)), (deSuDia.Que, TimeOnly.FromDateTime(deSuDia.HoraLocal)));
        Assert.DoesNotContain("lo anotó la caja", deSuDia.Detalle);
    }

    /// <summary>
    /// Lo demás que se junta en «Para revisar hoy» y la caja anotó otro día también sale el día que llega (revisión del #354, C5; decidido,
    /// por revisar): un eliminado de ayer cuenta hoy como eliminado, en el aviso informativo. Lo negado y lo que no se junta (una salida de
    /// efectivo, que se revisa con su movimiento) no.
    /// </summary>
    [Fact]
    public async Task Lo_para_revisar_que_sube_con_fecha_de_otro_dia_tambien_sale_el_dia_que_llega()
    {
        var hoy = await LejosDeLaMedianoche.HoyAsync();
        await using var t = await AbrirAsync();
        BitacoraContingenciaDto Renglon(AccionControlada accion, ResultadoBitacora resultado, string detalle, long monto) =>
            new(Guid.NewGuid(), t.Caja.SucursalId, t.Caja.Id, t.Cajero.UsuarioId, accion, detalle, monto, null, resultado, A(hoy.AddDays(-1), 20, 15));

        await SubirAsync(t,
            Renglon(AccionControlada.QuitarProducto, ResultadoBitacora.Hecho, "Quitó un renglón de prueba", 2500),
            Renglon(AccionControlada.QuitarProducto, ResultadoBitacora.Negado, "Intentó quitar otro renglón de prueba", 900),
            Renglon(AccionControlada.EntradaEfectivo, ResultadoBitacora.Hecho, "Entrada de prueba", 1000));

        var renglon = Assert.Single(Assert.Single((await ParaRevisarAsync(t, t.Dueno)).Personas, p => p.Nombre == t.Cajero.Nombre).Renglones);
        Assert.Equal((QueRevisar.Eliminado, 2500L, true), (renglon.Que, renglon.MontoCentavos, renglon.SinConexion));
        Assert.Contains($"lo anotó la caja el {Dia(hoy.AddDays(-1))} a las 20:15", renglon.Detalle);
        var aviso = Assert.Single(await AvisosAsync(t, t.Dueno), a => a.Modulo == ModulosDeAvisos.Control.Clave);
        Assert.Equal((NivelAviso.Informativo, "Hoy: 1 eliminado antes de cobrar"), (aviso.Nivel, aviso.Titulo));
    }

    /// <summary>
    /// Lo que una devolución regresa por transferencia no sale de la caja (D4): lo hace quien maneja la cuenta del banco. «Para revisar hoy»
    /// lo dice en el renglón de la devolución, a nombre de quien devolvió.
    /// </summary>
    [Fact]
    public async Task Una_devolucion_de_lo_pagado_por_transferencia_dice_cuanto_se_regresa_por_transferencia()
    {
        await LejosDeLaMedianoche.HoyAsync();
        await using var t = await AbrirAsync();
        var turno = await Leer<TurnoDto>(await t.Http.PostAsJsonAsync("api/turnos", new SolicitudTurno(t.Caja.Id, t.Cajero.UsuarioId, 50000)));
        var referencia = $"REF-{Guid.NewGuid():N}"[..14];
        var ticket = await Leer<TicketDto>(await t.Http.PostAsJsonAsync("api/ventas", new SolicitudCobro(t.Caja.Id, turno.Id, t.Cajero.UsuarioId,
            [new LineaSolicitada(null, null, 1000, "Recuerdo", 4500)], [new CobroSolicitado(FormaPago.Transferencia, 4500, referencia)])));
        var transferencia = Assert.Single((await t.Http.GetFromJsonAsync<List<TransferenciaDto>>($"api/sucursales/{t.Caja.SucursalId}/transferencias"))!,
            x => x.Referencia == referencia);
        Assert.True((await t.Http.PostAsJsonAsync($"api/cobros/{transferencia.CobroId}/verificacion",
            new SolicitudVerificacion(t.Encargado.UsuarioId, true))).IsSuccessStatusCode);
        var venta = (await t.Http.GetFromJsonAsync<VentaParaDevolverDto>($"api/sucursales/{t.Caja.SucursalId}/ventas/folio/{ticket.Folio}"))!;
        await Leer<ComprobanteDevolucionDto>(await t.Http.PostAsJsonAsync($"api/ventas/{venta.Id}/devoluciones",
            new SolicitudDevolucion(t.Dueno.UsuarioId, t.Caja.Id, "No le sirvió", [new LineaDevolucionSolicitada(venta.Lineas.Single().LineaId, 1000)])));

        var renglon = Assert.Single(Assert.Single((await ParaRevisarAsync(t, t.Dueno)).Personas, p => p.Nombre == t.Dueno.Nombre).Renglones);
        Assert.Equal((QueRevisar.Devolucion, 4500L), (renglon.Que, renglon.MontoCentavos));
        Assert.Contains("se regresan $45.00 por transferencia", renglon.Detalle);
    }

    /// <summary>Lo que mandaría el agente de la cola: tantas hojas carta, en color o en B/N, enviadas a esa hora.</summary>
    private static TrabajoMedidoDto Trabajo(CajaDto caja, string documento, int paginas, bool color, DateTime enviadoUtc) =>
        new(Guid.NewGuid(), caja.Id, null, "PC-PRUEBA", "Cola de prueba", 7, documento, "cajero", enviadoUtc, EstadoTrabajo.Impreso,
            new AjustesTrabajoDto("Standard", "Plain", "NorthAmericaLetter", 215.9, 279.4, color, false, 1, 1, true),
            Enumerable.Range(0, paginas).Select(_ => color
                ? new CoberturaPaginaDto(0.05, 0.05, 0.05, 0.05, 0.1, 93.5, true)
                : new CoberturaPaginaDto(0, 0, 0, 0.05, 0.05, 93.5, false)).ToList(), true, null, null);

    [Fact]
    public async Task Una_impresion_no_vendida_y_un_servicio_dejan_su_renglon_y_el_servicio_no_queda_debajo_del_costo()
    {
        var hoy = await LejosDeLaMedianoche.HoyAsync();
        await using var t = await AbrirAsync();
        await Leer<TurnoDto>(await t.Http.PostAsJsonAsync("api/turnos", new SolicitudTurno(t.Caja.Id, t.Cajero.UsuarioId, 50000)));
        // Con un chat de Telegram vinculado: un precio cambiado se avisa; un servicio de rutina, no.
        await using (var db = t.Servicio.Base())
        {
            db.ChatsTelegram.Add(new ChatTelegram { UsuarioId = t.Dueno.UsuarioId, ChatId = 7101, VinculadoUtc = DateTime.UtcNow });
            await db.SaveChangesAsync();
        }
        var enviado = DateTime.UtcNow;
        var corrida = Trabajo(t.Caja, "Salió corrida.pdf", 3, color: true, enviado);
        var color = Trabajo(t.Caja, "Registro de cita.pdf", 3, color: true, enviado.AddSeconds(1));
        var bn = Trabajo(t.Caja, "Recibo de prueba.pdf", 1, color: false, enviado.AddSeconds(2));
        foreach (var trabajo in new[] { corrida, color, bn })
            await Leer<object>(await t.Http.PostAsJsonAsync("api/impresiones", trabajo));
        Dictionary<Guid, (long Costo, long Precio)> datos;
        await using (var db = t.Servicio.Base())
            datos = (await db.Set<TrabajoImpresion>().AsNoTracking().ToListAsync()).ToDictionary(x => x.Id, x => (x.CostoCentavos, x.PrecioDeLaImpresionCentavos));
        Assert.All(datos.Values, d => Assert.True(d.Costo > 0 && d.Precio > d.Costo + 1, $"costo {d.Costo}, precio {d.Precio}"));
        async Task<int> AvisosDePrecioAsync()
        {
            await using var db = t.Servicio.Base();
            return await db.MensajesTelegram.CountAsync(m => m.Tipo == TipoAlerta.CambioPrecio);
        }
        async Task<List<Bitacora>> CambiosDePrecioAsync()
        {
            await using var db = t.Servicio.Base();
            return (await db.Bitacora.AsNoTracking().Where(b => b.Accion == AccionControlada.CambiarPrecio).ToListAsync()).OrderBy(b => b.FechaUtc).ToList();
        }

        // «No vendida» (A9-52): se marca como siempre, y queda su renglón, con lo que costó y lo que no se cobró.
        Assert.Equal(HttpStatusCode.NoContent, (await t.Http.PostAsJsonAsync($"api/impresiones/{corrida.Id}/no-vendida",
            new SolicitudNoVendida(t.Cajero.UsuarioId, MotivoNoVendida.SalioMal, null))).StatusCode);

        // «S» (A8-02): lo cobrado no deja ninguna impresión debajo de lo que cuesta imprimirla, como Ctrl+E; y no se guarda nada.
        var ruta = $"api/sucursales/{t.Caja.SucursalId}/impresiones/servicio";
        async Task SinGuardarNadaAsync()
        {
            await using var db = t.Servicio.Base();
            Assert.Empty(await db.Set<ServicioDeImpresion>().ToListAsync());
            Assert.All(await db.Set<TrabajoImpresion>().AsNoTracking().ToListAsync(), x => Assert.Null(x.ServicioId));
            Assert.Empty(await CambiosDePrecioAsync());
        }
        var debajo = await t.Http.PostAsJsonAsync(ruta, new SolicitudServicioImpresion(t.Cajero.UsuarioId, [color.Id], "otro", "registro de cita", datos[color.Id].Costo - 1));
        Assert.Equal(HttpStatusCode.BadRequest, debajo.StatusCode);
        Assert.Equal(RegistroServiciosDeImpresion.DebajoDelCosto, (await debajo.Content.ReadFromJsonAsync<ErrorDto>())!.Mensaje);
        await SinGuardarNadaAsync();
        // Entre varias: lo cobrado alcanza para el costo de las dos, pero repartido por su precio una queda debajo del suyo.
        long[] precios = [datos[color.Id].Precio, datos[bn.Id].Precio], costos = [datos[color.Id].Costo, datos[bn.Id].Costo];
        var cobrado = Enumerable.Range(0, (int)(precios.Sum() - costos.Sum())).Select(i => costos.Sum() + i)
            .First(c => ServicioDeImpresion.Repartir(c, precios) is var partes && (partes[0] < costos[0] || partes[1] < costos[1]));
        var queda = ServicioDeImpresion.Repartir(cobrado, precios)[0] < costos[0] ? "Registro de cita.pdf" : "Recibo de prueba.pdf";
        var repartido = await t.Http.PostAsJsonAsync(ruta, new SolicitudServicioImpresion(t.Cajero.UsuarioId, [color.Id, bn.Id], "otro", null, cobrado));
        Assert.Equal(HttpStatusCode.BadRequest, repartido.StatusCode);
        Assert.Equal($"Repartido entre ellas, «{queda}» queda debajo de lo que cuesta imprimirla: no se puede.",
            (await repartido.Content.ReadFromJsonAsync<ErrorDto>())!.Mensaje);
        await SinGuardarNadaAsync();

        // A su precio de servicio (rutina: una CURP, un recibo): su renglón, sin aviso y fuera de «Para revisar hoy».
        await Leer<List<ImpresionPorCobrarDto>>(await t.Http.PostAsJsonAsync(ruta,
            new SolicitudServicioImpresion(t.Cajero.UsuarioId, [bn.Id], "otro", "recibo", datos[bn.Id].Precio + 1000)));
        var rutina = Assert.Single(await CambiosDePrecioAsync());
        Assert.True(ParaRevisar.EsServicioDeRutina(rutina.Accion, rutina.Detalle), rutina.Detalle);
        Assert.Null(ParaRevisar.De(rutina.Accion, rutina.Detalle));
        Assert.Equal(0, await AvisosDePrecioAsync());
        // Debajo de su precio de impresión (pero no de su costo): es para revisar y se avisa, como Ctrl+E.
        var rebajado = datos[color.Id].Costo + 1;
        await Leer<List<ImpresionPorCobrarDto>>(await t.Http.PostAsJsonAsync(ruta,
            new SolicitudServicioImpresion(t.Cajero.UsuarioId, [color.Id], "otro", "registro de cita", rebajado)));
        Assert.Equal(1, await AvisosDePrecioAsync());

        var cajero = Assert.Single((await ParaRevisarAsync(t, t.Dueno)).Personas);
        Assert.Equal(t.Cajero.Nombre, cajero.Nombre);
        Assert.Equal([(QueRevisar.NoVendida, datos[corrida.Id].Costo), (QueRevisar.Precio, rebajado)], cajero.Renglones.Select(r => (r.Que, r.MontoCentavos ?? 0)));
        Assert.Matches(@"^«Impresión \d+» no vendida \(salió mal\): no se cobraron \$[\d,]+\.\d{2}$", cajero.Renglones[0].Detalle);
        Assert.EndsWith($"no se cobraron {AlertasTelegram.Dinero(datos[corrida.Id].Precio)}", cajero.Renglones[0].Detalle);
        Assert.Matches(@"^Precio de «Impresión \d+»: \$[\d,]+\.\d{2} → \$[\d,]+\.\d{2} \(servicio: Otro servicio, cobrado debajo de su precio de impresión\)$",
            cajero.Renglones[1].Detalle);

        // En la bitácora, quien no ve los costos no ve lo que costó la impresión (A0-02); el encargado sí la consulta.
        var bitacora = (await t.Http.GetFromJsonAsync<List<BitacoraDto>>(
            $"api/cajas/{t.Caja.Id}/bitacora?usuarioId={t.Encargado.UsuarioId}&desde={Fecha(hoy)}&hasta={Fecha(hoy)}"))!;
        Assert.Null(Assert.Single(bitacora, b => b.Accion == AccionControlada.Merma).MontoCentavos);
        Assert.Equal([datos[bn.Id].Precio + 1000, rebajado],
            bitacora.Where(b => b.Accion == AccionControlada.CambiarPrecio).OrderBy(b => b.FechaLocal).Select(b => b.MontoCentavos ?? 0));
        var delDueno = (await t.Http.GetFromJsonAsync<List<BitacoraDto>>(
            $"api/cajas/{t.Caja.Id}/bitacora?usuarioId={t.Dueno.UsuarioId}&desde={Fecha(hoy)}&hasta={Fecha(hoy)}"))!;
        Assert.Equal(datos[corrida.Id].Costo, Assert.Single(delDueno, b => b.Accion == AccionControlada.Merma).MontoCentavos);
    }

    [Fact]
    public void La_nota_de_una_impresion_no_vendida_va_corta_a_la_bitacora()
    {
        var larga = string.Concat(Enumerable.Repeat("se manchó la hoja ", 20));
        var detalle = ParaRevisar.NoVendida("«Impresión 3»", "otro", 600, larga);
        var nota = detalle[(detalle.IndexOf(". Nota: ", StringComparison.Ordinal) + ". Nota: ".Length)..];
        Assert.True(nota.Length <= ParaRevisar.LargoNotaNoVendida, $"{nota.Length}: {nota}");
        Assert.EndsWith("…", nota);
        Assert.Equal("«Impresión 3» no vendida (otro): no se cobraron $6.00. Nota: corta", ParaRevisar.NoVendida("«Impresión 3»", "otro", 600, "  corta "));
    }

    [Fact]
    public async Task Tambien_incluye_salidas_reimpresiones_entradas_rapidas_y_precios_del_catalogo_sin_contar_primera_impresion()
    {
        await using var t = await AbrirAsync();
        var dia = new DateOnly(2026, 10, 15);
        await GuardarAsync(t,
            Renglon(t, t.Cajero.UsuarioId, AccionControlada.SalidaEfectivo, "Salida de efectivo de $250.00 (papelería)", 25000, A(dia, 9)),
            Renglon(t, t.Cajero.UsuarioId, AccionControlada.Reimprimir, "Reimpresión del ticket A-4. Motivo: se atoró", 8000, A(dia, 10), autorizo: t.Encargado),
            Renglon(t, t.Encargado.UsuarioId, AccionControlada.AgregarInventario, "Agregó 5 «Cuaderno» (había 2, quedan 7). Costo: $10.00 → $12.50", 6250, A(dia, 11)),
            Renglon(t, t.Encargado.UsuarioId, AccionControlada.EditarCatalogo, "Precio de «Cuaderno» (menudeo): $20.00 → $25.00", 2500, A(dia, 12)),
            Renglon(t, t.Encargado.UsuarioId, AccionControlada.EditarCatalogo, "Cambió el precio de 3 productos (+10 %)", null, A(dia, 13)),
            // Excluidos: primera impresión, marcador de «no salió de la impresora» y ediciones de catálogo que no son de precio.
            Renglon(t, t.Cajero.UsuarioId, AccionControlada.Reimprimir, "Primera impresión del ticket A-4: no salió al cobrar (no es una reimpresión)", 8000, A(dia, 14)),
            Renglon(t, t.Cajero.UsuarioId, AccionControlada.Reimprimir, "El ticket A-5 no salió de la impresora y se dejó sin imprimir: su primera impresión no pedirá motivo", null, A(dia, 15)),
            Renglon(t, t.Encargado.UsuarioId, AccionControlada.EditarCatalogo, "Editó «Cuaderno»", null, A(dia, 16)));

        var completo = await ParaRevisarAsync(t, t.Dueno, dia);
        Assert.Equal(5, completo.Total);
        var cajero = completo.Personas.Single(p => p.Nombre == t.Cajero.Nombre);
        Assert.Equal([(QueRevisar.SalidaEfectivo, 25000L), (QueRevisar.Reimpresion, 8000L)],
            cajero.Renglones.Select(r => (r.Que, r.MontoCentavos ?? 0)));
        var encargado = completo.Personas.Single(p => p.Nombre == t.Encargado.Nombre);
        Assert.Equal([QueRevisar.AgregarInventario, QueRevisar.PrecioCatalogo, QueRevisar.PrecioCatalogo],
            encargado.Renglones.Select(r => r.Que));
        Assert.Equal(6250L, encargado.Renglones[0].MontoCentavos);

        // Sin «Ver costos, utilidad y margen», el costo de Agregar inventario no sale ni en monto ni en el texto.
        await NivelAsync(t, t.Encargado, AccionControlada.CorteDelDia, NivelPermiso.Permitido);
        var sinCostos = await ParaRevisarAsync(t, t.Encargado, dia);
        var entradaSinCostos = sinCostos.Personas.Single(p => p.Nombre == t.Encargado.Nombre).Renglones.First(r => r.Que == QueRevisar.AgregarInventario);
        Assert.Null(entradaSinCostos.MontoCentavos);
        Assert.DoesNotContain("$12.50", entradaSinCostos.Detalle);
        Assert.Contains("Cambió su costo", entradaSinCostos.Detalle);
    }
}
