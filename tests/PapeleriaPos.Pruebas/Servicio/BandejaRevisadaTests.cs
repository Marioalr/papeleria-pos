using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Control;
using PapeleriaPos.Nucleo.Turnos;
using PapeleriaPos.Nucleo.Ventas;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// Lo que sube con la bandeja de una caja que cobró sin conexión (auditoría 2, grupo 2B), directo contra el servicio:
/// <list type="bullet">
/// <item>se revisa con los permisos del servicio, y lo que en línea no habría pasado entra igual (ya pasó) y queda «Por revisar» en la
/// bitácora (A9-01 y A9-02, decisión D3);</item>
/// <item>el artículo común lo cobra solo quien lo tiene en «Puede», también en línea (A9-03);</item>
/// <item>lo que llega a la vez que el corte Z de su turno entra al corte o queda fuera de él, nunca en ninguno (A3-51);</item>
/// <item>la misma entrada o salida subida a la vez se guarda una (A3-54);</item>
/// <item>el folio impreso encuentra su venta aunque en línea haya quedado con otro (A3-50);</item>
/// <item>la caja principal sin conexión cobra con su letra, sin tocar el consecutivo sin letra (A3-53, decisión D7);</item>
/// <item>quitar o reemplazar la PC de una caja que tiene algo por subir se confirma (A3-54).</item>
/// </list>
/// </summary>
public sealed class BandejaRevisadaTests(ServicioDePrueba servicio) : IClassFixture<ServicioDePrueba>
{
    private sealed record Puesto(HttpClient Http, CajaDto Caja, SesionDto Cajero, SesionDto Encargado, SesionDto Dueno, TurnoDto Turno,
        ProductoVentaDto Producto, long Precio, int UltimoFolio);

    private static async Task<T> Leer<T>(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        return (await r.Content.ReadFromJsonAsync<T>())!;
    }

    private static async Task<ErrorDto> RechazoAsync(HttpResponseMessage r, HttpStatusCode estado)
    {
        Assert.Equal(estado, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<ErrorDto>())!;
    }

    private static async Task Bien(HttpResponseMessage r) => Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());

    /// <summary>La caja principal con un turno abierto del cajero (con <paramref name="nuevo"/>, uno que no trae nada de otra prueba).</summary>
    private async Task<Puesto> PuestoAsync(bool nuevo = false)
    {
        var http = servicio.Fabrica.CreateClient();
        var caja = (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single(c => c.Serie == Folios.SinLetra);
        async Task<SesionDto> Entrar(string usuario, string pin) => await Leer<SesionDto>(await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada(usuario, pin)));
        var (cajero, encargado, dueno) = (await Entrar("cajero", "1111"), await Entrar("encargado", "2222"), await Entrar("dueno", "3333"));
        var respuesta = await http.GetAsync($"api/cajas/{caja.Id}/turno");
        if (nuevo && respuesta.StatusCode != HttpStatusCode.NoContent)
        {
            await Leer<CorteDto>(await http.PostAsJsonAsync($"api/turnos/{(await Leer<TurnoDto>(respuesta)).Id}/corte-z",
                new SolicitudCorteZ(encargado.UsuarioId, 0, Pin: "2222")));
            respuesta = await http.GetAsync($"api/cajas/{caja.Id}/turno");
        }
        var turno = respuesta.StatusCode == HttpStatusCode.NoContent
            ? await Leer<TurnoDto>(await http.PostAsJsonAsync("api/turnos", new SolicitudTurno(caja.Id, cajero.UsuarioId, 50000)))
            : await Leer<TurnoDto>(respuesta);
        var paquete = (await http.GetFromJsonAsync<PaqueteContingenciaDto>($"api/cajas/{caja.Id}/paquete"))!;
        static long PrecioDe(ProductoVentaDto p) => p.Precios.Where(x => x.PresentacionId == null).MinBy(x => x.CantidadMinimaMilesimas)!.PrecioCentavos;
        var producto = paquete.Productos.First(p => p.Precios.Any(x => x.PresentacionId == null) && PrecioDe(p) is >= 1000 and <= 20000);
        return new Puesto(http, caja, cajero, encargado, dueno, turno, producto, PrecioDe(producto), paquete.UltimoFolio);
    }

    /// <summary>Lo que sube la caja principal de lo que cobró sin conexión: con su letra (D7) y en efectivo de sobra.</summary>
    private static VentaContingenciaDto SinConexion(Puesto p, int folio, IReadOnlyList<LineaContingenciaDto> lineas,
        IReadOnlyList<AutorizacionSinConexionDto>? autorizaciones = null, Guid? cajero = null) =>
        new(Guid.NewGuid(), p.Caja.Id, p.Turno.Id, cajero ?? p.Cajero.UsuarioId, folio, DateTime.UtcNow, lineas,
            [new CobroSolicitado(FormaPago.Efectivo, 100000)], Autorizaciones: autorizaciones, Serie: Folios.SinConexion(p.Caja.Serie));

    private static LineaContingenciaDto Linea(Puesto p, long? precio = null, int? descuento = null, string? motivo = null) =>
        new(p.Producto.VarianteId, p.Producto.Presentacion.Id, p.Producto.Descripcion, 1000, precio ?? p.Precio, DescuentoCentesimas: descuento,
            MotivoDescuento: motivo);

    /// <summary>Le pone a <paramref name="usuario"/> otro nivel en <paramref name="accion"/> mientras dura; al soltarlo, regresa el de antes.</summary>
    private async Task<IAsyncDisposable> PermisoAsync(string usuario, AccionControlada accion, NivelPermiso nivel)
    {
        await using var db = servicio.Base();
        var permiso = await db.PermisosUsuario.SingleAsync(p => p.Accion == accion && db.Usuarios.Any(u => u.Id == p.UsuarioId && u.NombreUsuario == usuario));
        var antes = permiso.Nivel;
        permiso.Nivel = nivel;
        await db.SaveChangesAsync();
        return new AlSoltar(async () =>
        {
            await using var otra = servicio.Base();
            (await otra.PermisosUsuario.SingleAsync(p => p.Id == permiso.Id)).Nivel = antes;
            await otra.SaveChangesAsync();
        });
    }

    private sealed class AlSoltar(Func<Task> accion) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync() => await accion();
    }

    private async Task<List<Bitacora>> PorRevisarAsync(Guid? ventaId = null, Guid? cajaId = null, DateTime? desde = null)
    {
        await using var db = servicio.Base();
        return await db.Bitacora.AsNoTracking()
            .Where(b => b.Resultado == ResultadoBitacora.PorRevisar && (ventaId == null || b.VentaId == ventaId) && (cajaId == null || b.CajaId == cajaId)
                && (desde == null || b.FechaUtc >= desde))
            .ToListAsync();
    }

    /// <summary>
    /// Lo cobrado sin conexión no se rechaza (ya se cobró), pero lo que en línea habría pedido un permiso que el cajero no tiene, o una
    /// autorización que no trae de quien la puede dar, queda en la bitácora «Por revisar», con su venta. Lo autorizado por quien sí puede,
    /// como lo hace la caja con el PIN del dueño, pasa limpio.
    /// </summary>
    [Fact]
    public async Task Lo_cobrado_sin_conexion_que_pedia_permiso_entra_y_queda_por_revisar()
    {
        var p = await PuestoAsync();
        var otroPrecio = p.Precio + 100;
        var sinAutorizacion = SinConexion(p, p.UltimoFolio + 1, [Linea(p, otroPrecio)]);
        var deQuienNoPuede = SinConexion(p, p.UltimoFolio + 2, [Linea(p, otroPrecio)], [new(AccionControlada.CambiarPrecio, p.Encargado.UsuarioId)]);
        var delDueno = SinConexion(p, p.UltimoFolio + 3, [Linea(p, otroPrecio)], [new(AccionControlada.CambiarPrecio, p.Dueno.UsuarioId)]);
        var conDescuento = SinConexion(p, p.UltimoFolio + 4, [Linea(p, descuento: 5000, motivo: "Amigo")]);
        var comun = SinConexion(p, p.UltimoFolio + 5, [new LineaContingenciaDto(null, null, "Artículo de prueba", 1000, 1500)]);

        foreach (var venta in new[] { sinAutorizacion, deQuienNoPuede, delDueno, conDescuento })
            await Bien(await p.Http.PostAsJsonAsync("api/bandeja/ventas", venta));
        await using (await PermisoAsync("cajero", AccionControlada.ArticuloComun, NivelPermiso.RequiereAutorizacion))
            await Bien(await p.Http.PostAsJsonAsync("api/bandeja/ventas", comun));

        await using var db = servicio.Base();
        foreach (var venta in new[] { sinAutorizacion, deQuienNoPuede, delDueno, conDescuento, comun })
            Assert.Equal(EstadoVenta.Pagada, (await db.Ventas.AsNoTracking().SingleAsync(v => v.Id == venta.Id)).Estado);
        Assert.Equal([AccionControlada.CambiarPrecio], (await PorRevisarAsync(sinAutorizacion.Id)).Select(b => b.Accion));
        var mal = Assert.Single(await PorRevisarAsync(deQuienNoPuede.Id));
        Assert.Equal((AccionControlada.CambiarPrecio, p.Caja.Id, p.Cajero.UsuarioId), (mal.Accion, mal.CajaId!.Value, mal.UsuarioId!.Value));
        Assert.Contains("sin conexión", mal.Detalle);
        Assert.Empty(await PorRevisarAsync(delDueno.Id));
        Assert.Contains(AccionControlada.Descuento, (await PorRevisarAsync(conDescuento.Id)).Select(b => b.Accion));
        Assert.Equal([AccionControlada.ArticuloComun], (await PorRevisarAsync(comun.Id)).Select(b => b.Accion));
    }

    /// <summary>Una salida de efectivo hecha sin conexión, sin motivo o por quien no tiene el permiso: se guarda (ya salió) y queda por revisar.</summary>
    [Fact]
    public async Task La_salida_sin_conexion_sin_motivo_o_sin_permiso_entra_y_queda_por_revisar()
    {
        var p = await PuestoAsync();
        MovimientoContingenciaDto Salida(long monto, string motivo) =>
            new(Guid.NewGuid(), TipoMovimientoCaja.Salida, monto, motivo, p.Cajero.UsuarioId, DateTime.UtcNow);
        var (sinMotivo, sinPermiso, bien) = (Salida(5100, " "), Salida(5200, "Garrafón de agua"), Salida(5300, "Garrafón de agua"));
        string Ruta() => $"api/bandeja/turnos/{p.Turno.Id}/movimientos";

        await Bien(await p.Http.PostAsJsonAsync(Ruta(), sinMotivo));
        await using (await PermisoAsync("cajero", AccionControlada.SalidaEfectivo, NivelPermiso.NoPermitido))
            await Bien(await p.Http.PostAsJsonAsync(Ruta(), sinPermiso));
        await Bien(await p.Http.PostAsJsonAsync(Ruta(), bien));

        await using var db = servicio.Base();
        Assert.Equal(3, await db.MovimientosCaja.CountAsync(m => m.Id == sinMotivo.Id || m.Id == sinPermiso.Id || m.Id == bien.Id));
        var porRevisar = (await PorRevisarAsync(cajaId: p.Caja.Id)).Where(b => b.Accion == AccionControlada.SalidaEfectivo).ToList();
        Assert.Contains(porRevisar, b => b.MontoCentavos == 5100 && b.Detalle.Contains("sin motivo"));
        Assert.Contains(porRevisar, b => b.MontoCentavos == 5200 && b.Detalle.Contains("sin el permiso"));
        Assert.DoesNotContain(porRevisar, b => b.MontoCentavos == 5300);
    }

    /// <summary>
    /// El corte Z hecho sin conexión cierra el turno (ya se contó el dinero), pero el de otro cajero hecho por quien no tiene ese permiso, o
    /// con una hora que todavía no llega, queda por revisar; y el turno se cierra con la hora de ahora, no con la que traía.
    /// </summary>
    [Fact]
    public async Task El_corte_sin_conexion_de_quien_no_puede_o_con_otra_hora_cierra_y_queda_por_revisar()
    {
        var p = await PuestoAsync(nuevo: true);
        var antes = DateTime.UtcNow;
        var corte = new CorteContingenciaDto(Guid.NewGuid(), p.Encargado.UsuarioId, null, DateTime.UtcNow.AddDays(2), ContadoCentavos: 50000);

        await using (await PermisoAsync("encargado", AccionControlada.CorteZ, NivelPermiso.NoPermitido))
            await Bien(await p.Http.PostAsJsonAsync($"api/bandeja/turnos/{p.Turno.Id}/corte-z", corte));

        await using var db = servicio.Base();
        var turno = await db.Turnos.AsNoTracking().SingleAsync(t => t.Id == p.Turno.Id);
        Assert.NotNull(turno.CerradoUtc);
        Assert.True(turno.CerradoUtc < DateTime.UtcNow.AddMinutes(1), $"Se cerró con la hora que traía: {turno.CerradoUtc:O}.");
        var mal = Assert.Single(await PorRevisarAsync(cajaId: p.Caja.Id, desde: antes), b => b.Accion == AccionControlada.CorteZ);
        Assert.Equal(p.Encargado.UsuarioId, mal.UsuarioId);
    }

    /// <summary>
    /// Un celular nunca abre turnos, tampoco por la bandeja (que no usa); una caja de Windows que ya dijo su impresora sí abre el primero sin
    /// conexión.
    /// </summary>
    [Fact]
    public async Task La_bandeja_no_abre_turnos_de_un_celular()
    {
        var p = await PuestoAsync();
        var (celular, nueva) = (new Caja { SucursalId = p.Caja.SucursalId, Nombre = "Celular de prueba", Serie = "CEL" },
            new Caja { SucursalId = p.Caja.SucursalId, Nombre = "Caja nueva de prueba", Serie = "N" });
        nueva.PonerImpresoraDeTickets("");
        await using (var db = servicio.Base())
        {
            db.Cajas.AddRange(celular, nueva);
            await db.SaveChangesAsync();
        }
        TurnoContingenciaDto Turno(Caja caja) => new(Guid.NewGuid(), caja.Id, p.Cajero.UsuarioId, 0, DateTime.UtcNow);
        var (delCelular, deLaNueva) = (Turno(celular), Turno(nueva));

        var rechazo = await RechazoAsync(await p.Http.PostAsJsonAsync("api/bandeja/turnos", delCelular), HttpStatusCode.BadRequest);
        await Bien(await p.Http.PostAsJsonAsync("api/bandeja/turnos", deLaNueva));

        Assert.Contains("un celular no abre turnos", rechazo.Mensaje);
        await using var lectura = servicio.Base();
        Assert.False(await lectura.Turnos.AnyAsync(t => t.Id == delCelular.Id));
        Assert.True(await lectura.Turnos.AnyAsync(t => t.Id == deLaNueva.Id));
    }

    /// <summary>
    /// Los renglones de la bitácora que sube la bandeja se guardan con la sucursal de la caja y «subió sin conexión»; lo que la caja no anota
    /// sin conexión (un cierre del día, algo de administración), una autorización de quien no la puede dar o alguien que no es de la tienda
    /// quedan por revisar y ya no cuentan como lo que dicen: el día no queda cerrado.
    /// </summary>
    [Fact]
    public async Task La_bitacora_de_la_bandeja_no_cierra_el_dia_ni_autoriza_por_nadie()
    {
        var p = await PuestoAsync();
        var otraSucursal = Guid.NewGuid();
        BitacoraContingenciaDto Renglon(AccionControlada accion, ResultadoBitacora resultado, Guid? usuario, Guid? autorizo = null, Guid? venta = null) =>
            new(Guid.NewGuid(), otraSucursal, p.Caja.Id, usuario, accion, "Renglón de prueba", 1000, autorizo, resultado, DateTime.UtcNow, venta);
        var cierre = Renglon(AccionControlada.CorteDelDia, ResultadoBitacora.Hecho, p.Dueno.UsuarioId);
        var administracion = Renglon(AccionControlada.AdministrarCajas, ResultadoBitacora.Hecho, p.Dueno.UsuarioId);
        var autorizoQuienNoPuede = Renglon(AccionControlada.CambiarPrecio, ResultadoBitacora.Autorizado, p.Cajero.UsuarioId, p.Cajero.UsuarioId, Guid.NewGuid());
        var nadie = Renglon(AccionControlada.SalidaEfectivo, ResultadoBitacora.Hecho, Guid.NewGuid());
        var negado = Renglon(AccionControlada.CambiarPrecio, ResultadoBitacora.Negado, p.Cajero.UsuarioId);

        foreach (var renglon in new[] { cierre, administracion, autorizoQuienNoPuede, nadie, negado })
            await Bien(await p.Http.PostAsJsonAsync("api/bandeja/bitacora", renglon));

        await using var db = servicio.Base();
        var guardados = await db.Bitacora.AsNoTracking().Where(b => b.Detalle.StartsWith("Renglón de prueba")).ToDictionaryAsync(b => b.Id);
        Assert.All(guardados.Values, b => Assert.Equal((p.Caja.SucursalId, true), (b.SucursalId, b.Detalle.EndsWith("subió sin conexión"))));
        Assert.Equal(
            [ResultadoBitacora.PorRevisar, ResultadoBitacora.PorRevisar, ResultadoBitacora.PorRevisar, ResultadoBitacora.PorRevisar, ResultadoBitacora.Negado],
            new[] { cierre, administracion, autorizoQuienNoPuede, nadie, negado }.Select(r => guardados[r.Id].Resultado));
        Assert.Null(guardados[nadie.Id].UsuarioId);
        Assert.False(await db.Bitacora.AnyAsync(b => b.Accion == AccionControlada.CorteDelDia && b.Resultado == ResultadoBitacora.Hecho
            && b.SucursalId == p.Caja.SucursalId));
    }

    /// <summary>
    /// El artículo común lo cobra solo quien lo tiene en «Puede», como en el celular: en «Con autorización» o «No», el servicio no lo
    /// cobra (antes solo lo revisaba la pantalla).
    /// </summary>
    [Fact]
    public async Task El_articulo_comun_en_linea_lo_cobra_solo_quien_lo_tiene_en_puede()
    {
        var p = await PuestoAsync();
        SolicitudCobro Cobro() => new(p.Caja.Id, p.Turno.Id, p.Cajero.UsuarioId, [new LineaSolicitada(null, null, 1000, "Artículo de prueba", 1500)],
            [new CobroSolicitado(FormaPago.Efectivo, 2000)]);

        foreach (var nivel in new[] { NivelPermiso.RequiereAutorizacion, NivelPermiso.NoPermitido })
            await using (await PermisoAsync("cajero", AccionControlada.ArticuloComun, nivel))
            {
                var rechazo = await RechazoAsync(await p.Http.PostAsJsonAsync("api/ventas", Cobro()), HttpStatusCode.Forbidden);
                Assert.Equal("no-permitido", rechazo.Codigo);
            }
        var ticket = await Leer<TicketDto>(await p.Http.PostAsJsonAsync("api/ventas", Cobro()));

        Assert.Equal(1500, ticket.TotalCentavos);
    }

    /// <summary>
    /// Cada ronda: ventas y salidas de la bandeja suben a la vez que el corte Z de su turno. Cada una entra al corte o queda «fuera de corte»;
    /// ninguna se queda sin contar.
    /// </summary>
    [Fact]
    public async Task Lo_que_sube_a_la_vez_que_el_corte_Z_entra_al_corte_o_queda_fuera_de_el()
    {
        for (var ronda = 1; ronda <= 8; ronda++)
        {
            var p = await PuestoAsync(nuevo: true);
            var ventas = Enumerable.Range(1, 4).Select(k => SinConexion(p, p.UltimoFolio + k, [Linea(p)])).ToList();
            var salidas = Enumerable.Range(1, 3)
                .Select(k => new MovimientoContingenciaDto(Guid.NewGuid(), TipoMovimientoCaja.Salida, 1000 * k, "Garrafón de agua", p.Cajero.UsuarioId, DateTime.UtcNow))
                .ToList();
            var todo = ventas.Select(v => (Func<Task<HttpResponseMessage>>)(() => p.Http.PostAsJsonAsync("api/bandeja/ventas", v)))
                .Concat(salidas.Select(m => (Func<Task<HttpResponseMessage>>)(() => p.Http.PostAsJsonAsync($"api/bandeja/turnos/{p.Turno.Id}/movimientos", m))))
                .Append(() => p.Http.PostAsJsonAsync($"api/turnos/{p.Turno.Id}/corte-z", new SolicitudCorteZ(p.Encargado.UsuarioId, 0, Pin: "2222")))
                .ToList();

            var respuestas = await Task.WhenAll(todo.Select(Task.Run));

            foreach (var respuesta in respuestas)
                await Bien(respuesta);
            await using var db = servicio.Base();
            var corte = await db.Cortes.AsNoTracking().SingleAsync(c => c.TurnoId == p.Turno.Id && c.Tipo == TipoCorte.Z);
            var ventasDentro = await db.Ventas.AsNoTracking().CountAsync(v => v.TurnoId == p.Turno.Id && v.FueraDeCorteUtc == null);
            var salidasDentro = await db.MovimientosCaja.AsNoTracking()
                .Where(m => m.TurnoId == p.Turno.Id && m.Tipo == TipoMovimientoCaja.Salida && m.FueraDeCorteUtc == null).SumAsync(m => m.MontoCentavos);
            Assert.True((corte.Ventas, corte.SalidasCentavos) == (ventasDentro, salidasDentro),
                $"Ronda {ronda}: el corte cuenta {corte.Ventas} ventas y {corte.SalidasCentavos} de salidas; sin «fuera de corte» hay {ventasDentro} y {salidasDentro}.");
        }
    }

    /// <summary>La misma entrada o salida que sube varias veces a la vez (la caja la reintenta): se guarda una y ninguna da error.</summary>
    [Fact]
    public async Task La_misma_entrada_o_salida_subida_a_la_vez_se_guarda_una()
    {
        var p = await PuestoAsync();
        foreach (var tipo in new[] { TipoMovimientoCaja.Entrada, TipoMovimientoCaja.Salida })
        {
            var movimiento = new MovimientoContingenciaDto(Guid.NewGuid(), tipo, 2500, "Cambio de prueba", p.Cajero.UsuarioId, DateTime.UtcNow);

            var respuestas = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ =>
                Task.Run(() => p.Http.PostAsJsonAsync($"api/bandeja/turnos/{p.Turno.Id}/movimientos", movimiento))));

            foreach (var respuesta in respuestas)
                await Bien(respuesta);
            await using var db = servicio.Base();
            Assert.Equal(1, await db.MovimientosCaja.CountAsync(m => m.Id == movimiento.Id));
        }
    }

    /// <summary>
    /// El cobro en línea quedó, pero la caja dejó de esperar y su ticket salió sin conexión con otro folio: al subir la misma venta, ese
    /// folio la encuentra (para devolver o cancelar), y el que tiene la venta también.
    /// </summary>
    [Fact]
    public async Task El_folio_impreso_sin_conexion_encuentra_la_venta_que_quedo_en_linea()
    {
        var p = await PuestoAsync();
        var ventaId = Guid.NewGuid();
        var enLinea = await Leer<TicketDto>(await p.Http.PostAsJsonAsync("api/ventas", new SolicitudCobro(p.Caja.Id, p.Turno.Id, p.Cajero.UsuarioId,
            [new LineaSolicitada(p.Producto.VarianteId, p.Producto.Presentacion.Id, 1000)], [new CobroSolicitado(FormaPago.Efectivo, 100000)], ventaId)));
        var impreso = SinConexion(p, p.UltimoFolio + 1, [Linea(p)]) with { Id = ventaId };

        await Bien(await p.Http.PostAsJsonAsync("api/bandeja/ventas", impreso));
        await Bien(await p.Http.PostAsJsonAsync("api/bandeja/ventas", impreso));

        Task<HttpResponseMessage> PorFolio(string folio) => p.Http.GetAsync($"api/sucursales/{p.Caja.SucursalId}/ventas/folio/{Uri.EscapeDataString(folio)}");
        Assert.Equal(ventaId, (await Leer<VentaParaDevolverDto>(await PorFolio(Folios.Texto(impreso.Serie, impreso.Folio)))).Id);
        Assert.Equal(ventaId, (await Leer<VentaParaDevolverDto>(await PorFolio(Folios.Inequivoco(enLinea.Folio)))).Id);
        await using var db = servicio.Base();
        var nota = (await db.Ventas.AsNoTracking().SingleAsync(v => v.Id == ventaId)).Nota;
        Assert.Equal(1, System.Text.RegularExpressions.Regex.Matches(nota ?? "", "salió con el folio").Count);
    }

    /// <summary>
    /// Sin conexión, la caja principal cobra con su letra (D7): el mismo número que ya tiene una venta en línea no choca, cada folio
    /// encuentra la suya, y el último folio que avisa no mueve el consecutivo sin letra. Ninguna caja nueva puede tomar esa letra.
    /// </summary>
    [Fact]
    public async Task La_principal_sin_conexion_cobra_con_su_letra_sin_tocar_el_consecutivo_en_linea()
    {
        var p = await PuestoAsync();
        SolicitudCobro EnLinea() => new(p.Caja.Id, p.Turno.Id, p.Cajero.UsuarioId, [new LineaSolicitada(p.Producto.VarianteId, p.Producto.Presentacion.Id, 1000)],
            [new CobroSolicitado(FormaPago.Efectivo, 100000)]);
        var enLinea = await Leer<TicketDto>(await p.Http.PostAsJsonAsync("api/ventas", EnLinea()));
        var numero = Folios.Leer(enLinea.Folio)!.Numero;
        var sinConexion = SinConexion(p, numero, [Linea(p)]);

        await Bien(await p.Http.PostAsJsonAsync("api/bandeja/ventas", sinConexion));
        await Bien(await p.Http.PostAsJsonAsync($"api/cajas/{p.Caja.Id}/folio-usado", new FolioUsadoDto(numero + 500, sinConexion.Serie)));
        var despues = await Leer<TicketDto>(await p.Http.PostAsJsonAsync("api/ventas", EnLinea()));
        var conLaP = await p.Http.PostAsJsonAsync("api/alta?tipo=caja",
            new SolicitudAltaCaja("dueno", "3333", p.Caja.SucursalId, null, "Caja de prueba", Folios.PrincipalSinConexion, "PC-P"));

        await using var db = servicio.Base();
        var guardada = await db.Ventas.AsNoTracking().SingleAsync(v => v.Id == sinConexion.Id);
        Assert.Equal((Folios.PrincipalSinConexion, numero), (guardada.Serie, guardada.Folio));
        Assert.DoesNotContain("salió con el folio", guardada.Nota ?? "");
        async Task<VentaParaDevolverDto> PorFolio(string folio) =>
            await Leer<VentaParaDevolverDto>(await p.Http.GetAsync($"api/sucursales/{p.Caja.SucursalId}/ventas/folio/{Uri.EscapeDataString(folio)}"));
        Assert.Equal(sinConexion.Id, (await PorFolio(Folios.Texto(Folios.PrincipalSinConexion, numero))).Id);
        Assert.Equal(enLinea.VentaId, (await PorFolio(Folios.Inequivoco(enLinea.Folio))).Id);
        Assert.Equal((Folios.SinLetra, numero + 1), (Folios.Leer(despues.Folio)!.Serie ?? Folios.SinLetra, Folios.Leer(despues.Folio)!.Numero));
        Assert.Equal(HttpStatusCode.BadRequest, conLaP.StatusCode);
        Assert.Contains("cuando cobra sin conexión", (await conLaP.Content.ReadFromJsonAsync<ErrorDto>())!.Mensaje);
    }

    /// <summary>
    /// Confirmado, pero con un PIN malo (revisión del #358, R1): se rechaza por el PIN, con su código, y la PC de la caja se queda. El orden
    /// de la ruta: la sesión, que tenga equipo, lo que tiene por subir, el PIN vacío y el PIN.
    /// </summary>
    [Fact]
    public async Task Quitar_la_pc_confirmado_con_un_pin_malo_se_rechaza_por_el_pin_y_la_pc_se_queda()
    {
        var p = await PuestoAsync();
        var alta = await Leer<AltaCajaDto>(await p.Http.PostAsJsonAsync("api/alta?tipo=caja",
            new SolicitudAltaCaja("dueno", "3333", p.Caja.SucursalId, null, "Caja T", "T", "PC-T")));
        var suya = servicio.Fabrica.CreateClient();
        suya.DefaultRequestHeaders.Add(ClienteCaja.EncabezadoLlave, alta.Llave);
        await Bien(await suya.GetAsync($"api/estado?caja={alta.Caja.Id}&porSubir=2&conError=0"));

        var malo = await RechazoAsync(await p.Http.PostAsJsonAsync($"api/cajas/{alta.Caja.Id}/quitar-equipo",
            new SolicitudQuitarEquipo(p.Dueno.UsuarioId, "9999", Confirmado: true)), HttpStatusCode.BadRequest);

        Assert.Equal(RechazosDeQuitarEquipo.Pin, malo.Codigo);
        await using var db = servicio.Base();
        Assert.True((await db.Cajas.AsNoTracking().SingleAsync(c => c.Id == alta.Caja.Id)).TieneEquipo);
    }

    /// <summary>Las llamadas de una caja de otra PC de la red, con su llave, por la red cifrada (auditoría 2, 2G).</summary>
    private HttpClient DesdeOtraPc(string? llave = null)
    {
        var http = servicio.Fabrica.WithWebHostBuilder(b => b.ConfigureServices(s => s.AddSingleton<IStartupFilter, DesdeLaRed>()))
            .CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://192.168.1.10:5082/") });
        if (llave is not null)
            http.DefaultRequestHeaders.Add(ClienteCaja.EncabezadoLlave, llave);
        return http;
    }

    /// <summary>
    /// Quitar o reemplazar la PC de una caja que en su latido dijo que tiene algo por subir de cuando estuvo sin conexión: se dice (eso se
    /// quedaría allá) y solo se hace si se confirma.
    /// </summary>
    [Fact]
    public async Task Quitar_la_pc_de_una_caja_con_algo_por_subir_se_confirma()
    {
        var p = await PuestoAsync();
        SolicitudAltaCaja Alta(Guid? caja = null, bool confirmado = false) =>
            new("dueno", "3333", p.Caja.SucursalId, caja, "Caja S", "S", caja is null ? "PC-S" : "PC-S2", Confirmado: confirmado);
        // El alta, como desde la misma PC (el dueño de prueba tiene un PIN de antes: desde otra PC primero pondría el nuevo; auditoría 2, 2G).
        var alta = await Leer<AltaCajaDto>(await p.Http.PostAsJsonAsync("api/alta?tipo=caja", Alta()));
        // Su latido, con su llave (al mismo servicio: lo que dice queda en su memoria): 2 por subir y 1 que no pudo subir.
        var suya = servicio.Fabrica.CreateClient();
        suya.DefaultRequestHeaders.Add(ClienteCaja.EncabezadoLlave, alta.Llave);
        await Bien(await suya.GetAsync($"api/estado?caja={alta.Caja.Id}&porSubir=2&conError=1"));

        var quitar = await RechazoAsync(await p.Http.PostAsJsonAsync($"api/cajas/{alta.Caja.Id}/quitar-equipo",
            new SolicitudQuitarEquipo(p.Dueno.UsuarioId, "3333")), HttpStatusCode.Conflict);
        var reemplazar = await RechazoAsync(await p.Http.PostAsJsonAsync("api/alta?tipo=caja", Alta(alta.Caja.Id)), HttpStatusCode.Conflict);
        var sigue = await DesdeOtraPc(alta.Llave).GetAsync("api/cajas");
        var confirmado = await p.Http.PostAsJsonAsync($"api/cajas/{alta.Caja.Id}/quitar-equipo", new SolicitudQuitarEquipo(p.Dueno.UsuarioId, "3333", Confirmado: true));

        Assert.Equal((SolicitudQuitarEquipo.CodigoPorSubir, SolicitudQuitarEquipo.CodigoPorSubir), (quitar.Codigo, reemplazar.Codigo));
        Assert.Contains("3 cosas por subir", quitar.Mensaje);
        Assert.Equal(HttpStatusCode.OK, sigue.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, confirmado.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await DesdeOtraPc(alta.Llave).GetAsync("api/cajas")).StatusCode);
    }
}
