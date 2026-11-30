using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Datos;
using PapeleriaPos.Eleventa;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Configuracion;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Ventas;
using PapeleriaPos.Pruebas.Eleventa;
using static PapeleriaPos.Pruebas.Servicio.PilotoDePrueba;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// El catálogo mandado a eleventa, de punta a punta (central-catalogo-unico.md, paso A3), con un eleventa de verdad (el Firebird de
/// prueba) y la bandeja de verdad: con el POS mandando en el catálogo, un alta en F3 llega a eleventa, su venta ya no va como artículo
/// común, un cambio de precio llega y una baja también. Con el interruptor apagado, nada del catálogo va a eleventa. Los datos son
/// inventados.
/// </summary>
public sealed class CatalogoMandadoAEleventaTests
{
    private static async Task<(EleventaDePrueba E, ServicioDePrueba Servicio, Caja Caja)> TiendaAsync(bool posManda)
    {
        var (e, _) = await EleventaAsync();
        var servicio = await ServicioDePrueba.CrearAsync(Ajustes(e.Servidor));
        var caja = await AbrirAsync(servicio, await MapearAsync(servicio));
        await using var db = servicio.Base();
        if (await db.ConfiguracionesSucursal.SingleOrDefaultAsync(x => x.SucursalId == caja.Datos.SucursalId) is { } ya)
            ya.ElPosMandaEnElCatalogo = posManda;
        else
            db.ConfiguracionesSucursal.Add(new ConfiguracionSucursal { SucursalId = caja.Datos.SucursalId, ElPosMandaEnElCatalogo = posManda });
        // La primera pasada (todo el catálogo sembrado, unas 1,400 variantes) ya se hizo: lo prueba CatalogoParaEleventaTests. Aquí solo lo nuevo.
        var version = await db.Secuencias.Where(x => x.Nombre == Secuencia.Catalogo).Select(x => x.Valor).SingleAsync();
        db.Secuencias.AddRange(new Secuencia { Nombre = CatalogoParaEleventa.Hasta, Valor = version },
            new Secuencia { Nombre = CatalogoParaEleventa.CostosHasta, Valor = DateTime.UtcNow.Ticks });
        await db.SaveChangesAsync();
        return (e, servicio, caja);
    }

    private static async Task<FichaProductoDto> AltaAsync(Caja c, string codigo, string nombre, long precio)
    {
        var departamento = (await c.Http.GetFromJsonAsync<OpcionesCatalogoDto>("api/catalogo/opciones"))!.Departamentos[0].Id;
        return await Leer<FichaProductoDto>(await c.Http.PostAsJsonAsync("api/catalogo/productos", new SolicitudGuardarProducto(c.Encargado.UsuarioId,
            c.Datos.SucursalId, new FichaProductoDto(null, nombre, departamento, null, TipoProducto.Mercancia, Impuesto.Iva16, null, true, false,
            [
                new VarianteFichaDto(null, "", UnidadBase.Pieza, true, [new PresentacionFichaDto(null, "Pieza", 1000, true, [new CodigoFichaDto(codigo)])],
                    [new PrecioFichaDto(null, 1000, precio)]),
            ]))));
    }

    private static Task<HttpResponseMessage> GuardarAsync(Caja c, FichaProductoDto ficha) =>
        c.Http.PostAsJsonAsync("api/catalogo/productos", new SolicitudGuardarProducto(c.Encargado.UsuarioId, c.Datos.SucursalId, ficha));

    private static async Task<Dictionary<string, object?>?> EnEleventaAsync(EleventaDePrueba e, string codigo) =>
        (await e.FilasAsync("SELECT * FROM PRODUCTOS WHERE CODIGO = @c", ("c", codigo))).SingleOrDefault();

    [FactConFirebird]
    public async Task Con_el_pos_mandando_el_alta_el_cambio_y_la_baja_llegan_a_eleventa()
    {
        var (e, servicio, c) = await TiendaAsync(posManda: true);
        await using var _ = e;
        await using var __ = servicio;

        var lapiz = await AltaAsync(c, "LAP-NUEVO", "Lápiz bicolor", 850);
        if (CatalogoParaEleventa.FaltaParaEncender.Count > 0)
        {
            // Todavía falta para poder encender (la lectura nueva, A4): aunque el interruptor esté prendido en la base, nada del catálogo va.
            await Leer<TicketDto>(await c.Http.PostAsJsonAsync("api/ventas", new SolicitudCobro(c.Datos.Id, c.Turno.Id, c.Sesion.UsuarioId,
                [new LineaSolicitada(lapiz.Variantes[0].Id!.Value, null, 1000)], [new CobroSolicitado(FormaPago.Efectivo, 10000)])));
            await EnEleventaDespuesAsync(c, () => e.ValorAsync("SELECT COUNT(*) FROM VENTATICKETS_ARTICULOS WHERE PRODUCTO_NOMBRE LIKE 'L%pi%bicolor%'"),
                n => Convert.ToInt32(n) > 0);
            Assert.Null(await EnEleventaAsync(e, "LAP-NUEVO"));
            await using var db = servicio.Base();
            Assert.False(await db.EnviosAEleventa.AnyAsync(x => x.Tipo == TipoEnvioEleventa.Producto));
            return;
        }
        var fila = await EnEleventaDespuesAsync(c, () => EnEleventaAsync(e, "LAP-NUEVO"), f => f is not null);
        var envios = await MandarAsync(c);

        Assert.Equal(("Lápiz bicolor", 8.5), ((string)fila["DESCRIPCION"]!, Convert.ToDouble(fila["PFINAL"])));
        var id = Convert.ToInt32(fila["ID"]);
        Assert.Equal(id, await LeerIdAsync(servicio, lapiz.Variantes[0].Id!.Value));
        Assert.DoesNotContain(envios.PorAtender, x => x.Tipo == TipoEnvioEleventa.Producto && x.Descripcion.Contains("Lápiz bicolor"));

        // Su venta ya va con su producto, no como artículo común.
        await Leer<TicketDto>(await c.Http.PostAsJsonAsync("api/ventas", new SolicitudCobro(c.Datos.Id, c.Turno.Id, c.Sesion.UsuarioId,
            [new LineaSolicitada(lapiz.Variantes[0].Id!.Value, null, 2000)], [new CobroSolicitado(FormaPago.Efectivo, 10000)])));
        await EnEleventaDespuesAsync(c, () => e.ValorAsync("SELECT COUNT(*) FROM VENTATICKETS_ARTICULOS WHERE PRODUCTO_NOMBRE LIKE 'L%pi%bicolor%'"),
            n => Convert.ToInt32(n) > 0);
        Assert.Equal(1, Convert.ToInt32(await e.ValorAsync("SELECT COUNT(*) FROM VENTATICKETS_ARTICULOS WHERE PRODUCTO_CODIGO = 'LAP-NUEVO'")));

        // El precio y el nombre cambian aquí y llegan allá.
        var ficha = await Leer<FichaProductoDto>(await c.Http.GetAsync(
            $"api/catalogo/productos/{lapiz.Id}?sucursalId={c.Datos.SucursalId}&usuarioId={c.Encargado.UsuarioId}"));
        await Leer<FichaProductoDto>(await GuardarAsync(c, ficha with
        {
            Nombre = "Lápiz bicolor rojo/azul", Variantes = [ficha.Variantes[0] with { Precios = [new PrecioFichaDto(null, 1000, 900)] }],
        }));
        fila = await EnEleventaDespuesAsync(c, () => EnEleventaAsync(e, "LAP-NUEVO"), f => f?["DESCRIPCION"] is "Lápiz bicolor rojo/azul");
        Assert.Equal(("Lápiz bicolor rojo/azul", 9d, 8.5), ((string)fila!["DESCRIPCION"]!, Convert.ToDouble(fila["PFINAL"]), Convert.ToDouble(fila["PVENTA_ANTERIOR"])));

        // Se deja de vender: allá se elimina como lo hace eleventa.
        ficha = await Leer<FichaProductoDto>(await c.Http.GetAsync(
            $"api/catalogo/productos/{lapiz.Id}?sucursalId={c.Datos.SucursalId}&usuarioId={c.Encargado.UsuarioId}"));
        await Leer<FichaProductoDto>(await GuardarAsync(c, ficha with { Activo = false }));
        Assert.Null(await EnEleventaDespuesAsync(c, () => EnEleventaAsync(e, "LAP-NUEVO"), f => f is null));
        Assert.NotNull(await e.ValorAsync("SELECT ELIMINADO_EN FROM PRODUCTOS WHERE ID = @id", ("id", id)));
    }

    [FactConFirebird]
    public async Task Con_el_interruptor_apagado_nada_del_catalogo_va_a_eleventa()
    {
        var (e, servicio, c) = await TiendaAsync(posManda: false);
        await using var _ = e;
        await using var __ = servicio;
        var antes = Convert.ToInt32(await e.ValorAsync("SELECT COUNT(*) FROM PRODUCTOS"));

        var lapiz = await AltaAsync(c, "LAP-APAGADO", "Lápiz sin mandar", 850);
        await Leer<TicketDto>(await c.Http.PostAsJsonAsync("api/ventas", new SolicitudCobro(c.Datos.Id, c.Turno.Id, c.Sesion.UsuarioId,
            [new LineaSolicitada(lapiz.Variantes[0].Id!.Value, null, 1000)], [new CobroSolicitado(FormaPago.Efectivo, 10000)])));
        // La venta llega (la vuelta ya pasó, y con ella la parte del catálogo, que no puso nada).
        await EnEleventaDespuesAsync(c, () => e.ValorAsync("SELECT COUNT(*) FROM VENTATICKETS_ARTICULOS WHERE PRODUCTO_NOMBRE = 'Lápiz sin mandar'"),
            n => Convert.ToInt32(n) > 0);

        Assert.Equal(antes, Convert.ToInt32(await e.ValorAsync("SELECT COUNT(*) FROM PRODUCTOS")));
        Assert.Null(await LeerIdAsync(servicio, lapiz.Variantes[0].Id!.Value));
        await using var db = servicio.Base();
        Assert.False(await db.EnviosAEleventa.AnyAsync(x => x.Tipo == TipoEnvioEleventa.Producto));
        // La venta fue como siempre: como artículo común.
        Assert.Equal(0, Convert.ToInt32(await e.ValorAsync("SELECT COUNT(*) FROM VENTATICKETS_ARTICULOS WHERE PRODUCTO_CODIGO = 'LAP-APAGADO'")));
        Assert.Equal(1, Convert.ToInt32(await e.ValorAsync("SELECT COUNT(*) FROM VENTATICKETS_ARTICULOS WHERE PRODUCTO_NOMBRE = 'Lápiz sin mandar'")));
    }

    /// <summary>Pide la vuelta de la bandeja hasta que en eleventa se vea lo esperado (o se acabe el minuto de <see cref="EsperarAsync"/>).</summary>
    private static Task<T> EnEleventaDespuesAsync<T>(Caja c, Func<Task<T>> leer, Func<T, bool> listo) =>
        EsperarAsync(async () =>
        {
            await c.Http.PostAsync("api/eleventa/enviar", null);
            await Task.Delay(200);
            return await leer();
        }, listo);

    private static async Task<int?> LeerIdAsync(ServicioDePrueba servicio, Guid variante)
    {
        await using var db = servicio.Base();
        return await CatalogoParaEleventa.ProductoDeEleventaAsync(db, variante);
    }
}
