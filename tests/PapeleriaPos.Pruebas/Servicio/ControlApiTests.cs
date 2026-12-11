using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Impresion;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Control;
using PapeleriaPos.Nucleo.Turnos;
using PapeleriaPos.Nucleo.Usuarios;
using PapeleriaPos.Nucleo.Ventas;

namespace PapeleriaPos.Pruebas.Servicio;

public class ControlApiTests(ServicioDePrueba servicio) : IClassFixture<ServicioDePrueba>
{
    private async Task<(HttpClient Http, CajaDto Caja, SesionDto Cajero, TurnoDto Turno)> PrepararAsync()
    {
        var http = servicio.Fabrica.CreateClient();
        var caja = (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single();
        var cajero = (await (await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("cajero", "1111"))).Content.ReadFromJsonAsync<SesionDto>())!;
        var respuesta = await http.GetAsync($"api/cajas/{caja.Id}/turno");
        var turno = respuesta.StatusCode == HttpStatusCode.NoContent
            ? (await (await http.PostAsJsonAsync("api/turnos", new SolicitudTurno(caja.Id, cajero.UsuarioId, 0))).Content.ReadFromJsonAsync<TurnoDto>())!
            : (await respuesta.Content.ReadFromJsonAsync<TurnoDto>())!;
        return (http, caja, cajero, turno);
    }

    [Fact]
    public async Task La_caja_pregunta_permisos_y_el_encargado_autoriza()
    {
        var (http, caja, cajero, _) = await PrepararAsync();

        var decision = await (await http.PostAsJsonAsync("api/permisos", new SolicitudPermiso(cajero.UsuarioId, caja.SucursalId, AccionControlada.CancelarTicket)))
            .Content.ReadFromJsonAsync<DecisionDto>();
        var negada = await http.PostAsJsonAsync("api/autorizaciones",
            new SolicitudAutorizacion(AccionControlada.CancelarTicket, caja.SucursalId, caja.Id, cajero.UsuarioId, "encargado", "0000", 1000, "Cancelar"));
        var autorizada = await http.PostAsJsonAsync("api/autorizaciones",
            new SolicitudAutorizacion(AccionControlada.CancelarTicket, caja.SucursalId, caja.Id, cajero.UsuarioId, "encargado", "2222", 1000, "Cancelar"));

        Assert.Equal(NivelPermiso.RequiereAutorizacion, decision!.Nivel);
        Assert.Equal(HttpStatusCode.BadRequest, negada.StatusCode);
        Assert.Equal("Encargado de prueba", (await autorizada.Content.ReadFromJsonAsync<AutorizacionDto>())!.Autorizo);
    }

    /// <summary>El límite de efectivo, con la sesión de quien entró (la Configuración nueva, entrega 7): lo demás se queda como está.</summary>
    private static async Task<HttpResponseMessage> LimiteAsync(HttpClient http, CajaDto caja, string usuario, string pin, long? limite)
    {
        var sesion = (await (await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada(usuario, pin))).Content.ReadFromJsonAsync<SesionDto>())!;
        var actual = (await http.GetFromJsonAsync<ConfiguracionSucursalDto>($"api/sucursales/{caja.SucursalId}/configuracion"))!;
        return await http.PutAsJsonAsync($"api/cajas/{caja.Id}/configuracion",
            new SolicitudConfiguracionSucursal(sesion.UsuarioId, actual with { LimiteEfectivoCentavos = limite }));
    }

    [Fact]
    public async Task La_salida_de_efectivo_regresa_su_comprobante_y_el_aviso_de_retiro_aparece_al_limite()
    {
        var (http, caja, cajero, turno) = await PrepararAsync();
        var porEncargado = await LimiteAsync(http, caja, "encargado", "2222", 100);
        Assert.Equal(HttpStatusCode.Forbidden, porEncargado.StatusCode); // solo el dueño, con «Configuración de la tienda»
        Assert.True((await LimiteAsync(http, caja, "dueno", "3333", 100)).IsSuccessStatusCode);

        var entrada = await http.PostAsJsonAsync($"api/turnos/{turno.Id}/movimientos", new SolicitudMovimiento(TipoMovimientoCaja.Entrada, 500, "Cambio", cajero.UsuarioId));
        Assert.True(entrada.IsSuccessStatusCode, await entrada.Content.ReadAsStringAsync());
        var efectivo = await http.GetFromJsonAsync<EfectivoCajaDto>($"api/turnos/{turno.Id}/efectivo");
        Assert.True(efectivo!.PideRetiro);
        // Dice que hay que retirar, no cuánto hay: el corte es a ciegas (auditoría 2, A9-54). Va el límite, que la caja ya sabe.
        Assert.Equal(100, efectivo.EsperadoCentavos);
        // Debajo del límite (lo de cada venta), tampoco: cero, y no pide retiro.
        Assert.True((await LimiteAsync(http, caja, "dueno", "3333", 100_000_000)).IsSuccessStatusCode);
        var debajo = (await http.GetFromJsonAsync<EfectivoCajaDto>($"api/turnos/{turno.Id}/efectivo"))!;
        Assert.Equal((0L, false), (debajo.EsperadoCentavos, debajo.PideRetiro));
        Assert.True((await LimiteAsync(http, caja, "dueno", "3333", 100)).IsSuccessStatusCode);

        var sinMonto = await http.PostAsJsonAsync($"api/turnos/{turno.Id}/movimientos", new SolicitudMovimiento(TipoMovimientoCaja.Salida, 0, "Garrafón", cajero.UsuarioId));
        Assert.Equal(HttpStatusCode.BadRequest, sinMonto.StatusCode);
        Assert.Equal("El monto debe ser mayor a cero.", (await sinMonto.Content.ReadFromJsonAsync<ErrorDto>())!.Mensaje); // sin « (Parameter …)»

        var salida = await http.PostAsJsonAsync($"api/turnos/{turno.Id}/movimientos", new SolicitudMovimiento(TipoMovimientoCaja.Salida, 300, "Garrafón", cajero.UsuarioId));
        var comprobante = (await salida.Content.ReadFromJsonAsync<ComprobanteMovimientoDto>())!;
        Assert.Equal((300L, "Garrafón"), (comprobante.MontoCentavos, comprobante.Motivo));
        var texto = TicketTexto.Generar(DisenoComprobante.Movimiento(comprobante));
        Assert.Contains("SALIDA DE EFECTIVO", texto);
        Assert.Contains("Firma de quien recibe el efectivo", texto);

        Assert.True((await LimiteAsync(http, caja, "dueno", "3333", null)).IsSuccessStatusCode);
    }

    [Fact]
    public async Task Reimprimir_pide_motivo_y_queda_registrado()
    {
        var (http, caja, cajero, turno) = await PrepararAsync();
        var ticket = (await (await http.PostAsJsonAsync("api/ventas", new SolicitudCobro(caja.Id, turno.Id, cajero.UsuarioId,
            [new LineaSolicitada(null, null, 1000, "Recuerdo", 1000)], [new CobroSolicitado(FormaPago.Efectivo, 1000)]))).Content.ReadFromJsonAsync<TicketDto>())!;

        var sinMotivo = await http.PostAsJsonAsync($"api/ventas/{ticket.VentaId}/reimpresion", new SolicitudReimpresion(cajero.UsuarioId, caja.Id, null));
        var conMotivo = await http.PostAsJsonAsync($"api/ventas/{ticket.VentaId}/reimpresion", new SolicitudReimpresion(cajero.UsuarioId, caja.Id, "El cliente la perdió"));

        Assert.Equal(HttpStatusCode.BadRequest, sinMotivo.StatusCode);
        Assert.Equal(ticket.Folio, (await conMotivo.Content.ReadFromJsonAsync<TicketDto>())!.Folio);
    }

    [Fact]
    public async Task La_caja_solo_reporta_quitar_productos_a_la_bitacora()
    {
        var (http, caja, cajero, _) = await PrepararAsync();

        var quitar = await http.PostAsJsonAsync("api/bitacora", new SolicitudBitacora(cajero.UsuarioId, caja.SucursalId, caja.Id, AccionControlada.QuitarProducto, "Quitó una goma", 500));
        var falsa = await http.PostAsJsonAsync("api/bitacora", new SolicitudBitacora(cajero.UsuarioId, caja.SucursalId, caja.Id, AccionControlada.CorteZ, "Inventado"));

        Assert.True(quitar.IsSuccessStatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, falsa.StatusCode);
    }

    /// <summary>
    /// «Quitar un producto» guardado en «Con autorización» (se podía poner, y no tiene ventana): la caja lo quitaba sin pedir nada y el servicio
    /// rechazaba su renglón, así que no quedaba rastro. Ahora vale «Puede» y el renglón queda (auditoría 2, A9-05).
    /// </summary>
    [Fact]
    public async Task Quitar_un_producto_guardado_con_autorizacion_deja_su_renglon()
    {
        var (http, caja, cajero, _) = await PrepararAsync();
        await PonerAsync(NivelPermiso.RequiereAutorizacion);
        try
        {
            var permisos = (await http.GetFromJsonAsync<List<PermisoDeSesion>>($"api/usuarios/{cajero.UsuarioId}/permisos?sucursalId={caja.SucursalId}"))!;
            var quitar = await http.PostAsJsonAsync("api/bitacora",
                new SolicitudBitacora(cajero.UsuarioId, caja.SucursalId, caja.Id, AccionControlada.QuitarProducto, "Quitó un sacapuntas de prueba", 700));

            Assert.Equal(NivelPermiso.Permitido, permisos.Single(p => p.Accion == AccionControlada.QuitarProducto).Nivel);
            Assert.True(quitar.IsSuccessStatusCode, await quitar.Content.ReadAsStringAsync());
            await using var db = servicio.Base();
            Assert.True(await db.Bitacora.AnyAsync(b => b.UsuarioId == cajero.UsuarioId && b.Detalle == "Quitó un sacapuntas de prueba"
                && b.Resultado == ResultadoBitacora.Hecho));
        }
        finally
        {
            await PonerAsync(NivelPermiso.Permitido);
        }

        async Task PonerAsync(NivelPermiso nivel)
        {
            await using var db = servicio.Base();
            (await db.PermisosUsuario.SingleAsync(p => p.UsuarioId == cajero.UsuarioId && p.Accion == AccionControlada.QuitarProducto)).Nivel = nivel;
            await db.SaveChangesAsync();
        }
    }

    [Fact]
    public async Task La_caja_pide_en_una_consulta_todo_lo_que_puede_quien_entro()
    {
        var (http, caja, cajero, _) = await PrepararAsync();

        var permisos = (await http.GetFromJsonAsync<List<PermisoDeSesion>>($"api/usuarios/{cajero.UsuarioId}/permisos?sucursalId={caja.SucursalId}"))!
            .ToDictionary(p => p.Accion);

        Assert.Equal(NivelPermiso.RequiereAutorizacion, permisos[AccionControlada.CancelarTicket].Nivel);
        var cancelar = permisos[AccionControlada.CancelarTicket].Autorizan.Select(a => a.Nombre).ToList();
        Assert.Contains("Encargado de prueba", cancelar);
        Assert.DoesNotContain("Cajero de prueba", cancelar);
        var precio = permisos[AccionControlada.CambiarPrecio].Autorizan;
        Assert.Contains("Dueño de prueba", precio.Select(a => a.Nombre));
        Assert.DoesNotContain("Encargado de prueba", precio.Select(a => a.Nombre));
        // Con su usuario: la caja le pide a quien autoriza solo su PIN.
        Assert.All(precio, a => Assert.False(string.IsNullOrWhiteSpace(a.Usuario)));
        Assert.Equal(NivelPermiso.NoPermitido, permisos[AccionControlada.CorteZ].Nivel);
    }

    /// <summary>
    /// Quien tiene «Usuarios y permisos» (el dueño) cambia un permiso del cajero desde la sesión de la caja, sin volver a
    /// escribir su PIN, y el servicio decide con él al momento; quien no lo tiene, no puede.
    /// </summary>
    [Fact]
    public async Task El_dueno_cambia_un_permiso_y_el_cambio_se_aplica()
    {
        var (http, caja, cajero, _) = await PrepararAsync();
        var dueno = (await (await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("dueno", "3333"))).Content.ReadFromJsonAsync<SesionDto>())!;
        var encargado = (await (await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("encargado", "2222"))).Content.ReadFromJsonAsync<SesionDto>())!;
        var url = $"api/cajas/{caja.Id}/usuarios-y-permisos/{cajero.UsuarioId}";
        var antes = (await http.GetFromJsonAsync<List<Permiso>>($"{url}?usuarioId={dueno.UsuarioId}"))!;
        Assert.Equal(NivelPermiso.Permitido, antes.Single(p => p.Accion == AccionControlada.Reimprimir).Nivel);

        var porEncargado = await http.PutAsJsonAsync(url, new SolicitudPermisoUsuario(encargado.UsuarioId, AccionControlada.Reimprimir, NivelPermiso.NoPermitido));
        var porDueno = await http.PutAsJsonAsync(url, new SolicitudPermisoUsuario(dueno.UsuarioId, AccionControlada.Reimprimir, NivelPermiso.NoPermitido, PinDeQuienEntro: "3333"));
        var decision = await (await http.PostAsJsonAsync("api/permisos", new SolicitudPermiso(cajero.UsuarioId, caja.SucursalId, AccionControlada.Reimprimir)))
            .Content.ReadFromJsonAsync<DecisionDto>();

        Assert.Equal(HttpStatusCode.Forbidden, porEncargado.StatusCode);
        Assert.True(porDueno.IsSuccessStatusCode, await porDueno.Content.ReadAsStringAsync());
        Assert.Equal(NivelPermiso.NoPermitido, decision!.Nivel);

        (await http.PutAsJsonAsync(url, new SolicitudPermisoUsuario(dueno.UsuarioId, AccionControlada.Reimprimir, NivelPermiso.Permitido, PinDeQuienEntro: "3333"))).EnsureSuccessStatusCode();
    }

    /// <summary>
    /// Sin «Ver y cerrar el corte del día» (o sin usuario), /turnos/{id}/resumen ya no da lo esperado ni la diferencia (auditoría 2,
    /// A9-07), aunque la cuenta sin conexión de la caja sigue recibiendo lo que necesita; con el permiso, sí lo da.
    /// </summary>
    [Fact]
    public async Task El_resumen_del_turno_solo_da_lo_esperado_a_quien_ve_el_corte_del_dia()
    {
        var (http, caja, cajero, turno) = await PrepararAsync();
        var encargado = (await (await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("encargado", "2222"))).Content.ReadFromJsonAsync<SesionDto>())!;
        var dueno = (await (await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("dueno", "3333"))).Content.ReadFromJsonAsync<SesionDto>())!;
        (await http.PostAsJsonAsync("api/ventas", new SolicitudCobro(caja.Id, turno.Id, cajero.UsuarioId,
            [new LineaSolicitada(null, null, 1000, "Recuerdo", 1200)], [new CobroSolicitado(FormaPago.Efectivo, 1200)]))).EnsureSuccessStatusCode();

        var sinUsuario = (await http.GetFromJsonAsync<CorteDto>($"api/turnos/{turno.Id}/resumen"))!;
        var deCajero = (await http.GetFromJsonAsync<CorteDto>($"api/turnos/{turno.Id}/resumen?usuarioId={cajero.UsuarioId}"))!;
        var deEncargado = (await http.GetFromJsonAsync<CorteDto>($"api/turnos/{turno.Id}/resumen?usuarioId={encargado.UsuarioId}"))!;
        var deDueno = (await http.GetFromJsonAsync<CorteDto>($"api/turnos/{turno.Id}/resumen?usuarioId={dueno.UsuarioId}"))!;

        Assert.True(deDueno.EsperadoCentavos >= 1200);
        Assert.Null(deDueno.DiferenciaCentavos);
        foreach (var restringido in new[] { sinUsuario, deCajero, deEncargado })
        {
            Assert.Equal(0L, restringido.EsperadoCentavos);
            Assert.Null(restringido.ContadoCentavos);
            Assert.Null(restringido.DiferenciaCentavos);
            // Lo que necesita la caja para llevar su cuenta sin conexión (BaseTurno) sigue llegando intacto.
            Assert.Equal((deDueno.FondoCentavos, deDueno.EfectivoVentasCentavos, deDueno.Ventas),
                (restringido.FondoCentavos, restringido.EfectivoVentasCentavos, restringido.Ventas));
        }
    }
}
