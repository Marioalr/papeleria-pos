using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Control;
using PapeleriaPos.Nucleo.Turnos;
using PapeleriaPos.Nucleo.Ventas;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>La hora de verdad, con lo que la prueba la adelante.</summary>
internal sealed class RelojQueAvanza : TimeProvider
{
    public TimeSpan Adelanto { get; set; }

    public override DateTimeOffset GetUtcNow() => DateTimeOffset.UtcNow + Adelanto;
}

/// <summary>
/// La caja de verdad (cliente, contingencia y base local) contra el servicio de verdad (auditoría 2, grupo 2B): lo que hizo sin conexión
/// sube en orden, y lo que no pudo subir detiene lo que sigue de su turno, también su corte (A3-54); y sin conexión revisa el artículo
/// común como en línea (A9-03).
/// </summary>
public sealed class BandejaEnOrdenTests(ServicioDePrueba servicio) : IClassFixture<ServicioDePrueba>, IDisposable
{
    private readonly string _baseLocal = Path.Combine(Path.GetTempPath(), $"caja-local-{Guid.NewGuid():N}.db");

    public void Dispose() => ArchivosDePrueba.BorrarBase(_baseLocal);

    private sealed record Caja(Interruptor Red, RelojQueAvanza Reloj, Contingencia Contingencia, ClienteCaja Cliente, CajaDto Datos, SesionDto Cajero,
        SesionDto Encargado, ProductoVentaDto Producto);

    /// <summary>La caja principal en línea, con su copia, sin turno abierto (si había uno, se le hace su corte).</summary>
    private async Task<Caja> CajaAsync()
    {
        var local = servicio.Fabrica.CreateClient();
        var datos = (await local.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single();
        var red = new Interruptor(servicio.Fabrica.Server.CreateHandler());
        var http = new HttpClient(red);
        var conexion = new ConexionCaja { Servicio = new Uri("http://localhost/"), CajaId = datos.Id };
        var reloj = new RelojQueAvanza();
        var contingencia = new Contingencia(new AlmacenLocal(_baseLocal), http, conexion, reloj);
        var cliente = new ClienteCaja(http, conexion, contingencia);
        await contingencia.LatidoAsync();
        var (cajero, encargado) = (await cliente.EntrarAsync("cajero", "1111"), await cliente.EntrarAsync("encargado", "2222"));
        if (await cliente.TurnoAsync(datos.Id) is { } abierto)
            await cliente.CorteZAsync(abierto.Id, new SolicitudCorteZ(encargado.UsuarioId, 0, Pin: "2222"));
        var busqueda = (await cliente.BuscarAsync("pluma punto fino", datos.SucursalId)).First(r => r.Codigo is not null);
        return new Caja(red, reloj, contingencia, cliente, datos, cajero, encargado, (await cliente.PorCodigoAsync(busqueda.Codigo!, datos.SucursalId))!);
    }

    private static SolicitudCobro Cobro(Caja c, TurnoDto turno, params LineaSolicitada[] lineas) =>
        new(c.Datos.Id, turno.Id, c.Cajero.UsuarioId,
            lineas.Length > 0 ? lineas : [new LineaSolicitada(c.Producto.VarianteId, c.Producto.Presentacion.Id, 1000, c.Producto.Descripcion)],
            [new CobroSolicitado(FormaPago.Efectivo, 100000)]);

    /// <summary>
    /// Sin conexión: una venta y una salida, el corte Z del turno, y otro turno con su venta. Al volver, la salida no se puede guardar.
    /// </summary>
    private async Task<(TurnoDto Turno, TicketDto Venta, CorteDto CorteLocal, TurnoDto Siguiente, TicketDto OtraVenta)> SalidaQueNoSubeAsync(Caja c)
    {
        var turno = await c.Cliente.AbrirTurnoAsync(c.Datos.Id, c.Cajero.UsuarioId, 50000);
        c.Red.Caido = true;
        await c.Contingencia.LatidoAsync();
        var venta = await c.Cliente.CobrarAsync(Cobro(c, turno));
        await c.Cliente.MovimientoAsync(turno.Id, new SolicitudMovimiento(TipoMovimientoCaja.Salida, 10000, "Garrafón de agua", c.Cajero.UsuarioId));
        var encargado = await c.Cliente.EntrarAsync("encargado", "2222");
        var corteLocal = await c.Cliente.CorteZAsync(turno.Id, new SolicitudCorteZ(encargado.UsuarioId, 30000, Pin: "2222"));
        var siguiente = await c.Cliente.AbrirTurnoAsync(c.Datos.Id, c.Cajero.UsuarioId, 30000);
        var otraVenta = await c.Cliente.CobrarAsync(Cobro(c, siguiente));

        c.Red.Rechaza = r => r.RequestUri!.AbsolutePath.EndsWith("/movimientos");
        c.Red.Caido = false;
        await c.Contingencia.LatidoAsync();
        return (turno, venta, corteLocal, siguiente, otraVenta);
    }

    /// <summary>
    /// Vuelve la conexión, pero una salida no se puede guardar esa vez: el corte Z de su turno espera detrás de ella (y el turno que se
    /// abrió después, también). Al guardarse, sube todo en orden y la salida entra al corte: no queda «fuera de corte».
    /// </summary>
    [Fact]
    public async Task Lo_que_no_pudo_subir_detiene_el_corte_de_su_turno()
    {
        var c = await CajaAsync();
        var (turno, venta, corteLocal, siguiente, otraVenta) = await SalidaQueNoSubeAsync(c);

        Assert.Equal(1, c.Contingencia.ConError);
        await using (var db = servicio.Base())
        {
            Assert.True(await db.Ventas.AnyAsync(v => v.Id == venta.VentaId));
            Assert.Null((await db.Turnos.AsNoTracking().SingleAsync(t => t.Id == turno.Id)).CerradoUtc);
            Assert.False(await db.Turnos.AnyAsync(t => t.Id == siguiente.Id));
        }

        c.Red.Rechaza = null;
        await c.Contingencia.LatidoAsync();

        Assert.Equal((0, 0), (c.Contingencia.ConError, c.Contingencia.Pendientes));
        await using var lectura = servicio.Base();
        var corte = await lectura.Cortes.AsNoTracking().SingleAsync(x => x.TurnoId == turno.Id && x.Tipo == TipoCorte.Z);
        var salida = await lectura.MovimientosCaja.AsNoTracking().SingleAsync(m => m.TurnoId == turno.Id && m.Motivo == "Garrafón de agua");
        Assert.Null(salida.FueraDeCorteUtc);
        Assert.Equal((corteLocal.EsperadoCentavos, corteLocal.SalidasCentavos), (corte.EsperadoCentavos, corte.SalidasCentavos));
        Assert.True(await lectura.Ventas.AnyAsync(v => v.Id == otraVenta.VentaId && v.TurnoId == siguiente.Id && v.FueraDeCorteUtc == null));
    }

    /// <summary>
    /// Si lo que falló sigue sin poder subir después de la espera, lo demás sube como antes (el corte, el turno siguiente) y la caja vuelve a
    /// trabajar en línea; lo que falló, cuando se guarda, queda «fuera de corte».
    /// </summary>
    [Fact]
    public async Task Lo_que_sigue_sin_poder_subir_no_deja_a_la_caja_sin_conexion()
    {
        var c = await CajaAsync();
        var (turno, _, _, siguiente, otraVenta) = await SalidaQueNoSubeAsync(c);
        Assert.False(c.Contingencia.EnLinea);

        c.Reloj.Adelanto = Contingencia.EsperaDetrasDeUnError + TimeSpan.FromSeconds(1);
        await c.Contingencia.LatidoAsync();

        Assert.Equal((1, 0), (c.Contingencia.ConError, c.Contingencia.Pendientes));
        Assert.True(c.Contingencia.EnLinea);
        await using (var db = servicio.Base())
        {
            Assert.NotNull((await db.Turnos.AsNoTracking().SingleAsync(t => t.Id == turno.Id)).CerradoUtc);
            Assert.True(await db.Ventas.AnyAsync(v => v.Id == otraVenta.VentaId && v.TurnoId == siguiente.Id));
        }

        c.Red.Rechaza = null;
        await c.Contingencia.SubirAsync();

        Assert.Equal(0, c.Contingencia.ConError);
        await using var lectura = servicio.Base();
        Assert.NotNull((await lectura.MovimientosCaja.AsNoTracking().SingleAsync(m => m.TurnoId == turno.Id && m.Motivo == "Garrafón de agua")).FueraDeCorteUtc);
    }

    /// <summary>Sin conexión, el artículo común lo cobra solo quien lo tiene en «Puede», como en línea; con «Puede», sí.</summary>
    [Fact]
    public async Task Sin_conexion_el_articulo_comun_lo_cobra_solo_quien_lo_tiene_en_puede()
    {
        await using (var db = servicio.Base())
        {
            var cajero = await db.Usuarios.Where(u => u.NombreUsuario == "cajero").Select(u => u.Id).SingleAsync();
            (await db.PermisosUsuario.SingleAsync(p => p.UsuarioId == cajero && p.Accion == AccionControlada.ArticuloComun)).Nivel = NivelPermiso.RequiereAutorizacion;
            await db.SaveChangesAsync();
        }
        try
        {
            var c = await CajaAsync();
            var turno = await c.Cliente.AbrirTurnoAsync(c.Datos.Id, c.Cajero.UsuarioId, 50000);
            var comun = new LineaSolicitada(null, null, 1000, "Artículo de prueba", 1500);
            c.Red.Caido = true;
            await c.Contingencia.LatidoAsync();

            var rechazo = await Assert.ThrowsAsync<ErrorCaja>(() => c.Cliente.CobrarAsync(Cobro(c, turno, comun)));
            var dueno = await c.Cliente.EntrarAsync("dueno", "3333");
            var delDueno = await c.Cliente.CobrarAsync(Cobro(c, turno, comun) with { CajeroId = dueno.UsuarioId });

            Assert.Equal("no-permitido", rechazo.Codigo);
            Assert.Equal(1500, delDueno.TotalCentavos);
        }
        finally
        {
            await using var db = servicio.Base();
            var cajero = await db.Usuarios.Where(u => u.NombreUsuario == "cajero").Select(u => u.Id).SingleAsync();
            (await db.PermisosUsuario.SingleAsync(p => p.UsuarioId == cajero && p.Accion == AccionControlada.ArticuloComun)).Nivel = NivelPermiso.Permitido;
            await db.SaveChangesAsync();
        }
    }
}
