using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PapeleriaPos.Impresiones;
using PapeleriaPos.Impresiones.Contratos;
using PapeleriaPos.Impresiones.Datos;
using PapeleriaPos.Interfaz.Componentes;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Avisos;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Control;
using PapeleriaPos.Nucleo.Ventas;
using PapeleriaPos.Servicio.Telegram;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// «Para revisar hoy» (auditoría 2, A9-50, A9-52, A9-53, A0-02 y A8-02; dueño, 2026-12-03, D5 y D6): lo del día por persona, junto al corte del
/// día y en el «!» de quien lo ve, sin Telegram. Cada prueba con su servicio: la bitácora y los avisos son de la sucursal y del día.
/// </summary>
public sealed class ParaRevisarHoyTests
{
    private static async Task<T> Leer<T>(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        return (await r.Content.ReadFromJsonAsync<T>())!;
    }

    private static DateOnly Hoy => DateOnly.FromDateTime(HoraMexico.ALocal(DateTime.UtcNow));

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

    /// <summary>Un renglón de la bitácora a esa hora de ese día, como lo dejaría el servicio.</summary>
    private static Bitacora Renglon(Tienda t, SesionDto? quien, AccionControlada accion, string detalle, long? monto, DateOnly dia, int hora,
        SesionDto? autorizo = null, ResultadoBitacora resultado = ResultadoBitacora.Hecho) =>
        new()
        {
            SucursalId = t.Caja.SucursalId, CajaId = t.Caja.Id, UsuarioId = quien?.UsuarioId, Accion = accion, Detalle = detalle, MontoCentavos = monto,
            AutorizoId = autorizo?.UsuarioId, Resultado = resultado, FechaUtc = HoraMexico.AUtc(dia.ToDateTime(new TimeOnly(hora, 0))),
        };

    private static async Task GuardarAsync(Tienda t, params Bitacora[] renglones)
    {
        await using var db = t.Servicio.Base();
        db.Bitacora.AddRange(renglones);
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
        await using var t = await AbrirAsync();
        // El cajero atendió un turno hoy; el encargado, no.
        await Leer<TurnoDto>(await t.Http.PostAsJsonAsync("api/turnos", new SolicitudTurno(t.Caja.Id, t.Cajero.UsuarioId, 50000)));
        var (hoy, ayer) = (Hoy, Hoy.AddDays(-1));
        await GuardarAsync(t,
            Renglon(t, t.Cajero, AccionControlada.Descuento, "Descuento de $10.00 en la venta A-3", 1000, hoy, 9, autorizo: t.Encargado),
            Renglon(t, t.Cajero, AccionControlada.ContarInventario, "Contó «Lápiz de prueba»: había 5, hay 4", 300, hoy, 10),
            Renglon(t, t.Cajero, AccionControlada.Merma, ParaRevisar.NoVendida("«Impresión 3»", "salió mal", 600, null), 120, hoy, 11),
            Renglon(t, t.Encargado, AccionControlada.CostearCompra,
                "Cerró la compra C-3 de «Proveedor de prueba»: 12 productos por $1,234.00. Diferencias: no llegó «Folder de prueba»", 123400, hoy, 12),
            Renglon(t, null, AccionControlada.Devolucion, "Devolución del ticket 7 de eleventa", 2500, hoy, 14),
            // Lo que no se junta: una compra sin diferencias, lo negado (no se hizo), lo que no es para revisar y lo de otro día.
            Renglon(t, t.Encargado, AccionControlada.CostearCompra, "Cerró la compra C-4 de «Proveedor de prueba»: 2 productos por $50.00", 5000, hoy, 12),
            Renglon(t, t.Encargado, AccionControlada.AjustarInventario, "Ajustó «Lápiz de prueba»: 5 → 1", 400, hoy, 13, resultado: ResultadoBitacora.Negado),
            Renglon(t, t.Cajero, AccionControlada.Reimprimir, "Reimprimió el ticket A-3", null, hoy, 15),
            Renglon(t, t.Cajero, AccionControlada.Descuento, "Descuento de $5.00 en la venta A-1", 500, ayer, 20));

        // El dueño lo ve todo, con los costos, por persona y del primero al último.
        var completo = await ParaRevisarAsync(t, t.Dueno);
        Assert.Equal((hoy, true, 5), (completo.Fecha, completo.ConCostos, completo.Total));
        Assert.Equal(new[] { t.Cajero.Nombre, t.Encargado.Nombre, ParaRevisar.SinUsuario }.OrderBy(n => n, StringComparer.CurrentCulture),
            completo.Personas.Select(p => p.Nombre));
        var cajero = completo.Personas.Single(p => p.Nombre == t.Cajero.Nombre);
        Assert.Equal([(QueRevisar.Descuento, 1000L, t.Encargado.Nombre), (QueRevisar.Conteo, 300L, null), (QueRevisar.NoVendida, 120L, null)],
            cajero.Renglones.Select(r => (r.Que, r.MontoCentavos, r.Autorizo)));
        Assert.All(cajero.Renglones, r => Assert.Equal((t.Caja.Nombre, false), (r.Caja, r.SinConexion)));
        Assert.Equal(new TimeOnly(9, 0), TimeOnly.FromDateTime(cajero.Renglones[0].HoraLocal));
        var encargado = completo.Personas.Single(p => p.Nombre == t.Encargado.Nombre);
        var compra = Assert.Single(encargado.Renglones);
        Assert.Equal((QueRevisar.Compra, 123400L), (compra.Que, compra.MontoCentavos));
        Assert.Contains("12 productos por $1,234.00", compra.Detalle);
        Assert.Equal(QueRevisar.Devolucion, Assert.Single(completo.Personas.Single(p => p.Nombre == ParaRevisar.SinUsuario).Renglones).Que);
        Assert.Equal("2 descuentos", ParaRevisar.Resumen([(QueRevisar.Descuento, 2)]));
        Assert.Equal("1 descuento, 1 devolución, 1 impresión no vendida, 1 producto contado y 1 compra con diferencias", ParaRevisar.Resumen(completo.Cuantos()));

        // Quien contó también atendió un turno: se dice (A9-53), sin impedirlo.
        Assert.Equal((true, false), (cajero.AtendioUnTurno, encargado.AtendioUnTurno));
        Assert.True(ParaRevisarHoy.ContoYAtendio(cajero));
        Assert.False(ParaRevisarHoy.ContoYAtendio(encargado));

        // Otro día, lo de ese día; uno que no ha llegado, no.
        Assert.Equal(QueRevisar.Descuento, Assert.Single(Assert.Single((await ParaRevisarAsync(t, t.Dueno, ayer)).Personas).Renglones).Que);
        Assert.Equal(HttpStatusCode.BadRequest, (await t.Http.GetAsync(Ruta(t, t.Dueno, hoy.AddDays(1)))).StatusCode);

        // Sin «Ver y cerrar el corte del día», no; con él y sin «Ver costos, utilidad y margen», sin los costos (A0-02).
        Assert.Equal(HttpStatusCode.Forbidden, (await t.Http.GetAsync(Ruta(t, t.Encargado))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await t.Http.GetAsync(Ruta(t, t.Cajero))).StatusCode);
        await NivelAsync(t, t.Encargado, AccionControlada.CorteDelDia, NivelPermiso.Permitido);
        var sinCostos = await ParaRevisarAsync(t, t.Encargado);
        Assert.Equal((false, 5), (sinCostos.ConCostos, sinCostos.Total));
        Assert.Equal([1000L, null, null], sinCostos.Personas.Single(p => p.Nombre == t.Cajero.Nombre).Renglones.Select(r => r.MontoCentavos));
        var compraSinCosto = Assert.Single(sinCostos.Personas.Single(p => p.Nombre == t.Encargado.Nombre).Renglones);
        Assert.Equal(("Cerró la compra C-3 de «Proveedor de prueba»: 12 productos. Diferencias: no llegó «Folder de prueba»", (long?)null),
            (compraSinCosto.Detalle, compraSinCosto.MontoCentavos));
        // Lo que no se cobró de la impresión es su precio, no su costo: se queda.
        Assert.Equal("«Impresión 3» no vendida (salió mal): no se cobraron $6.00",
            sinCostos.Personas.Single(p => p.Nombre == t.Cajero.Nombre).Renglones.Single(r => r.Que == QueRevisar.NoVendida).Detalle);
    }

    [Fact]
    public async Task El_aviso_del_dia_lo_ve_quien_ve_el_corte_y_se_va_al_cerrar_el_dia()
    {
        await using var t = await AbrirAsync();
        var hoy = Hoy;
        await GuardarAsync(t,
            Renglon(t, t.Cajero, AccionControlada.CancelarTicket, "Canceló el ticket A-2", 4500, hoy, 9, autorizo: t.Encargado),
            Renglon(t, t.Cajero, AccionControlada.QuitarProducto, "Quitó «Lápiz de prueba» antes de cobrar", 500, hoy, 10),
            Renglon(t, t.Cajero, AccionControlada.QuitarProducto, "Quitó «Goma de prueba» antes de cobrar", 300, hoy, 11),
            Renglon(t, t.Cajero, AccionControlada.Descuento, "Descuento de $10.00 en la venta A-3", 1000, hoy, 12));
        // Una caja dice en su latido que dos cosas de cuando estuvo sin conexión no pudieron subir.
        t.Servicio.Fabrica.Services.GetRequiredService<PresenciaCajas>().Bandeja(t.Caja.Id, 0, 2, DateTime.UtcNow);

        // Una caja de antes no dice quién entró, y el cajero no ve el corte del día: ninguno de «Para revisar».
        Assert.DoesNotContain(await AvisosAsync(t, null), a => a.Modulo == ModulosDeAvisos.Control.Clave);
        Assert.DoesNotContain(await AvisosAsync(t, t.Cajero), a => a.Modulo == ModulosDeAvisos.Control.Clave);

        // El dueño: primero lo que no subió (atención), luego el resumen del día (informativo), con dónde verlo.
        var avisos = (await AvisosAsync(t, t.Dueno)).Where(a => a.Modulo == ModulosDeAvisos.Control.Clave).ToList();
        Assert.Equal([NivelAviso.Atencion, NivelAviso.Informativo], avisos.Select(a => a.Nivel));
        Assert.Equal($"{t.Caja.Nombre}: 2 cosas no pudieron subir", avisos[0].Titulo);
        Assert.Equal(("Hoy: 1 ticket cancelado, 2 eliminados antes de cobrar y 1 descuento", PapeleriaPos.Servicio.ApiAvisos.DondeSeVe), (avisos[1].Titulo, avisos[1].Texto));
        Assert.Equal(new TimeOnly(9, 0), TimeOnly.FromDateTime(avisos[1].DesdeLocal));
        // El mismo aviso en cada consulta: la caja no lo toma por nuevo.
        Assert.Equal(avisos.Select(a => a.Id), (await AvisosAsync(t, t.Dueno)).Where(a => a.Modulo == ModulosDeAvisos.Control.Clave).Select(a => a.Id));

        // Al cerrar el día, el resumen se va; lo que no subió sigue mientras la caja lo diga.
        await Leer<object>(await t.Http.PostAsJsonAsync($"api/cajas/{t.Caja.Id}/corte-del-dia/cierre", new SolicitudCierreDia(t.Dueno.UsuarioId)));
        var despues = Assert.Single(await AvisosAsync(t, t.Dueno), a => a.Modulo == ModulosDeAvisos.Control.Clave);
        Assert.Equal(avisos[0].Id, despues.Id);
        t.Servicio.Fabrica.Services.GetRequiredService<PresenciaCajas>().Bandeja(t.Caja.Id, 0, 0, DateTime.UtcNow);
        Assert.DoesNotContain(await AvisosAsync(t, t.Dueno), a => a.Modulo == ModulosDeAvisos.Control.Clave);
    }

    [Fact]
    public async Task Lo_que_llego_despues_de_su_corte_va_a_nombre_del_cajero_y_avisa()
    {
        await using var t = await AbrirAsync();
        var turno = await Leer<TurnoDto>(await t.Http.PostAsJsonAsync("api/turnos", new SolicitudTurno(t.Caja.Id, t.Cajero.UsuarioId, 50000)));
        var venta = await Leer<TicketDto>(await t.Http.PostAsJsonAsync("api/ventas", new SolicitudCobro(t.Caja.Id, turno.Id, t.Cajero.UsuarioId,
            [new LineaSolicitada(null, null, 1000, "Recuerdo", 12000)], [new CobroSolicitado(FormaPago.Efectivo, 12000)])));
        // Así queda una venta de una caja sin conexión que subió cuando su turno ya tenía corte.
        await using (var db = t.Servicio.Base())
        {
            (await db.Ventas.SingleAsync(v => v.Id == venta.VentaId)).FueraDeCorteUtc = DateTime.UtcNow;
            await db.SaveChangesAsync();
        }

        var renglon = Assert.Single(Assert.Single((await ParaRevisarAsync(t, t.Dueno)).Personas, p => p.Nombre == t.Cajero.Nombre).Renglones);
        Assert.Equal((QueRevisar.DespuesDelCorte, 12000L, true, t.Caja.Nombre), (renglon.Que, renglon.MontoCentavos, renglon.SinConexion, renglon.Caja));
        Assert.StartsWith($"La venta {venta.Folio}, cobrada a las ", renglon.Detalle);
        Assert.EndsWith("llegó cuando su turno ya tenía corte, y ese corte no la incluye", renglon.Detalle);

        var aviso = Assert.Single(await AvisosAsync(t, t.Dueno), a => a.Modulo == ModulosDeAvisos.Control.Clave);
        Assert.Equal((NivelAviso.Atencion, "1 llegó después de su corte"), (aviso.Nivel, aviso.Titulo));
    }

    [Fact]
    public async Task Una_impresion_no_vendida_y_un_servicio_dejan_su_renglon_y_el_servicio_no_queda_debajo_del_costo()
    {
        await using var t = await AbrirAsync();
        await Leer<TurnoDto>(await t.Http.PostAsJsonAsync("api/turnos", new SolicitudTurno(t.Caja.Id, t.Cajero.UsuarioId, 50000)));
        static TrabajoMedidoDto Trabajo(CajaDto caja, string documento) =>
            new(Guid.NewGuid(), caja.Id, null, "PC-PRUEBA", "Cola de prueba", 7, documento, "cajero", DateTime.UtcNow, EstadoTrabajo.Impreso,
                new AjustesTrabajoDto("Standard", "Plain", "NorthAmericaLetter", 215.9, 279.4, true, false, 1, 1, true),
                Enumerable.Range(0, 3).Select(_ => new CoberturaPaginaDto(0.05, 0.05, 0.05, 0.05, 0.1, 93.5, true)).ToList(), true, null, null);
        var (corrida, cita) = (Trabajo(t.Caja, "Salió corrida.pdf"), Trabajo(t.Caja, "Registro de cita.pdf"));
        await Leer<object>(await t.Http.PostAsJsonAsync("api/impresiones", corrida));
        await Leer<object>(await t.Http.PostAsJsonAsync("api/impresiones", cita));
        long costo, precio;
        await using (var db = t.Servicio.Base())
        {
            var trabajo = await db.Set<TrabajoImpresion>().AsNoTracking().SingleAsync(x => x.Id == corrida.Id);
            (costo, precio) = (trabajo.CostoCentavos, trabajo.PrecioCentavos);
        }
        Assert.True(costo > 0);

        // «No vendida» (A9-52): se marca como siempre, y queda su renglón, con lo que costó y lo que no se cobró.
        Assert.Equal(HttpStatusCode.NoContent, (await t.Http.PostAsJsonAsync($"api/impresiones/{corrida.Id}/no-vendida",
            new SolicitudNoVendida(t.Cajero.UsuarioId, MotivoNoVendida.SalioMal, null))).StatusCode);

        // «S» (A8-02): lo cobrado no deja la impresión debajo de lo que cuesta imprimirla, como Ctrl+E; y no se guarda nada.
        var ruta = $"api/sucursales/{t.Caja.SucursalId}/impresiones/servicio";
        var debajo = await t.Http.PostAsJsonAsync(ruta, new SolicitudServicioImpresion(t.Cajero.UsuarioId, [cita.Id], "otro", "registro de cita", costo - 1));
        Assert.Equal(HttpStatusCode.BadRequest, debajo.StatusCode);
        Assert.Equal(RegistroServiciosDeImpresion.DebajoDelCosto, (await debajo.Content.ReadFromJsonAsync<ErrorDto>())!.Mensaje);
        await Leer<List<ImpresionPorCobrarDto>>(await t.Http.PostAsJsonAsync(ruta,
            new SolicitudServicioImpresion(t.Cajero.UsuarioId, [cita.Id], "otro", "registro de cita", 3500)));

        var cajero = Assert.Single((await ParaRevisarAsync(t, t.Dueno)).Personas);
        Assert.Equal(t.Cajero.Nombre, cajero.Nombre);
        Assert.Equal([(QueRevisar.NoVendida, (long?)costo), (QueRevisar.Precio, 3500L)], cajero.Renglones.Select(r => (r.Que, r.MontoCentavos)));
        Assert.Matches(@"^«Impresión \d+» no vendida \(salió mal\): no se cobraron \$[\d,]+\.\d{2}$", cajero.Renglones[0].Detalle);
        Assert.EndsWith($"no se cobraron {PapeleriaPos.Datos.AlertasTelegram.Dinero(precio)}", cajero.Renglones[0].Detalle);
        Assert.Matches(@"^Precio de «Impresión \d+»: \$[\d,]+\.\d{2} → \$35\.00 \(servicio: Otro servicio\)$", cajero.Renglones[1].Detalle);

        // En la bitácora, quien no ve los costos no ve lo que costó la impresión (A0-02); el encargado sí la consulta.
        var bitacora = (await t.Http.GetFromJsonAsync<List<BitacoraDto>>(
            $"api/cajas/{t.Caja.Id}/bitacora?usuarioId={t.Encargado.UsuarioId}&desde={Fecha(Hoy)}&hasta={Fecha(Hoy)}"))!;
        Assert.Null(Assert.Single(bitacora, b => b.Accion == AccionControlada.Merma).MontoCentavos);
        Assert.Equal(3500, Assert.Single(bitacora, b => b.Accion == AccionControlada.CambiarPrecio).MontoCentavos);
        var delDueno = (await t.Http.GetFromJsonAsync<List<BitacoraDto>>(
            $"api/cajas/{t.Caja.Id}/bitacora?usuarioId={t.Dueno.UsuarioId}&desde={Fecha(Hoy)}&hasta={Fecha(Hoy)}"))!;
        Assert.Equal(costo, Assert.Single(delDueno, b => b.Accion == AccionControlada.Merma).MontoCentavos);
    }
}
