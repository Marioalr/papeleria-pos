using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Datos;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Configuracion;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Importacion;
using PapeleriaPos.Nucleo.Ventas;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// «Recibir mercancía en el POS» por la API, sin eleventa de verdad (corren en el CI; docs/propuestas/recibir-mercancia-con-eleventa.md, R2): el
/// interruptor y su permiso, el candado (apagado, sin el puente escribiendo, la sucursal de la instalación), lo que entra a la bandeja al agregar y
/// al cerrar una compra, y el permiso de las salidas de una recepción por revisar. Lo que llega a eleventa lo prueban RecibirConEleventaApiTests
/// (con el Firebird de prueba). Los datos son inventados.
/// </summary>
public sealed class RecibirEnElPosApiTests
{
    private sealed record Escenario(ServicioDePrueba Servicio, WebApplicationFactory<Program> Piloto, HttpClient Http, CajaDto Caja, SesionDto Cajero,
        SesionDto Encargado, SesionDto Dueno, Guid Variante, Guid Pieza) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            await Piloto.DisposeAsync();
            await Servicio.DisposeAsync();
        }
    }

    private static async Task<T> Leer<T>(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        return (await r.Content.ReadFromJsonAsync<T>())!;
    }

    /// <summary>
    /// Un cuaderno dado de alta antes del piloto (y emparejado con el producto 11 de eleventa); después, el piloto con la lectura prendida y, si se
    /// dice, el puente escribiendo.
    /// </summary>
    private static async Task<Escenario> PrepararAsync(bool escribir = true)
    {
        var servicio = await ServicioDePrueba.CrearAsync();
        var normal = servicio.Fabrica.CreateClient();
        var caja = (await normal.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single();
        var encargado = await Leer<SesionDto>(await normal.PostAsJsonAsync("api/sesion", new SolicitudEntrada("encargado", "2222")));
        var opciones = (await normal.GetFromJsonAsync<OpcionesCatalogoDto>("api/catalogo/opciones"))!;
        var ficha = await Leer<FichaProductoDto>(await normal.PostAsJsonAsync("api/catalogo/productos", new SolicitudGuardarProducto(encargado.UsuarioId, caja.SucursalId,
            new FichaProductoDto(null, "Cuaderno del piloto", opciones.Departamentos[0].Id, null, TipoProducto.Mercancia, Impuesto.Iva16, null, true, false,
                [new VarianteFichaDto(null, "", UnidadBase.Pieza, true, [new PresentacionFichaDto(null, "Pieza", 1000, true, [])], [new PrecioFichaDto(null, 1000, 3000)])]))));
        var variante = ficha.Variantes[0].Id!.Value;
        await using (var db = servicio.Base())
        {
            db.MapeosImportacion.Add(new MapeoImportacion { Origen = "eleventa", Entidad = nameof(Variante), IdOrigen = "11", IdNuevo = variante });
            await db.SaveChangesAsync();
        }
        var piloto = servicio.Fabrica.WithWebHostBuilder(x =>
        {
            x.UseSetting("Eleventa:Activo", "true");
            x.UseSetting("Eleventa:Escribir", escribir ? "true" : "false");
        });
        var http = piloto.CreateClient();
        async Task<SesionDto> Entrar(string usuario, string pin) => await Leer<SesionDto>(await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada(usuario, pin)));
        return new Escenario(servicio, piloto, http, caja, await Entrar("cajero", "1111"), await Entrar("encargado", "2222"), await Entrar("dueno", "3333"),
            variante, ficha.Variantes[0].Presentaciones[0].Id!.Value);
    }

    private static Task<HttpResponseMessage> InterruptorAsync(Escenario e, SesionDto quien, bool recibir) =>
        e.Http.PutAsJsonAsync($"api/cajas/{e.Caja.Id}/configuracion/recibir-en-el-pos", new SolicitudRecibirEnElPos(quien.UsuarioId, recibir));

    private static Task<HttpResponseMessage> AgregarAsync(Escenario e, int piezas = 5) =>
        e.Http.PostAsJsonAsync("api/inventario/agregar",
            new SolicitudAgregarInventario(Guid.NewGuid(), e.Dueno.UsuarioId, e.Caja.SucursalId, e.Variante, piezas * 1000L, 2000, e.Caja.Id));

    private static async Task<string> RechazoAsync(HttpResponseMessage r)
    {
        Assert.False(r.IsSuccessStatusCode);
        return (await r.Content.ReadFromJsonAsync<ErrorDto>())!.Mensaje;
    }

    private static async Task<List<EnvioAEleventa>> RecepcionesAsync(Escenario e)
    {
        await using var db = e.Servicio.Base();
        return await db.EnviosAEleventa.AsNoTracking().Where(x => x.Tipo == TipoEnvioEleventa.Recepcion).OrderBy(x => x.CreadoUtc).ToListAsync();
    }

    [Fact]
    public async Task Apagado_no_se_recibe_lo_prende_quien_puede_y_prendido_agregar_y_cerrar_una_compra_entran_a_la_bandeja()
    {
        await using var e = await PrepararAsync();

        // Apagado de fábrica: cerrado, y dice dónde prenderlo.
        Assert.Contains("Recibir mercancía en el POS", await RechazoAsync(await AgregarAsync(e)));
        Assert.False((await e.Http.GetFromJsonAsync<TrastiendaEnElPilotoDto>("api/catalogo/piloto"))!.SeRecibeAqui);
        // Sin «Configuración de la tienda» no se prende.
        Assert.Equal(HttpStatusCode.Forbidden, (await InterruptorAsync(e, e.Cajero, true)).StatusCode);
        Assert.True((await Leer<RecibirEnElPosDto>(await InterruptorAsync(e, e.Dueno, true))).Recibir);
        Assert.True((await e.Http.GetFromJsonAsync<TrastiendaEnElPilotoDto>("api/catalogo/piloto"))!.SeRecibeAqui);

        // Agregar inventario: sube la existencia y entra a la bandeja con su entrada.
        Assert.Equal(5m, (await Leer<AgregadoDto>(await AgregarAsync(e))).Existencia);
        var agregada = Assert.Single(await RecepcionesAsync(e));
        Assert.NotNull(agregada.EntradaInventarioId);

        // Una compra a ciegas, cerrada: también, con su compra.
        var proveedor = (await e.Http.GetFromJsonAsync<List<ProveedorDto>>("api/proveedores"))!.First();
        var compra = await Leer<CompraDto>(await e.Http.PostAsJsonAsync("api/compras", new SolicitudAbrirCompra(e.Encargado.UsuarioId, e.Caja.SucursalId, proveedor.Id!.Value, null)));
        await Leer<CompraDto>(await e.Http.PostAsJsonAsync($"api/compras/{compra.Id}/conteo", new SolicitudConteo(e.Encargado.UsuarioId, e.Variante, e.Pieza, 3000)));
        await Leer<CompraDto>(await e.Http.PostAsJsonAsync($"api/compras/{compra.Id}/terminar-conteo", new SolicitudCompra(e.Encargado.UsuarioId)));
        await Leer<CompraDto>(await e.Http.PostAsJsonAsync($"api/compras/{compra.Id}/renglones",
            new SolicitudRenglonCompra(e.Encargado.UsuarioId, null, e.Variante, e.Pieza, 3000, 4500)));
        await Leer<CompraDto>(await e.Http.PostAsJsonAsync($"api/compras/{compra.Id}/cerrar", new SolicitudCompra(e.Encargado.UsuarioId)));
        var cerrada = (await RecepcionesAsync(e)).Single(x => x.CompraId == compra.Id);
        await using var db = e.Servicio.Base();
        var renglon = await db.RecepcionesEnEleventa.AsNoTracking().SingleAsync(r => r.EnvioId == cerrada.Id);
        Assert.Equal((11, Cantidad.Piezas(3), 4500L), (renglon.ProductoEleventa, renglon.Cantidad, renglon.CostoCentavos));
        Assert.Equal(8m, (await db.Existencias.AsNoTracking().SingleAsync(x => x.VarianteId == e.Variante)).Cantidad.EnUnidades);

        // Al apagarlo con recepciones sin mandar, lo dice.
        Assert.Equal(2, (await Leer<RecibirEnElPosDto>(await InterruptorAsync(e, e.Dueno, false))).SinMandar);
        Assert.Contains(await db.Bitacora.AsNoTracking().Select(b => b.Detalle).ToListAsync(), d => d.EndsWith("quedan 2 recepciones sin mandar en la bandeja", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Sin_el_puente_escribiendo_el_interruptor_prendido_no_abre_recibir()
    {
        await using var e = await PrepararAsync(escribir: false);
        Assert.True((await Leer<RecibirEnElPosDto>(await InterruptorAsync(e, e.Dueno, true))).Recibir);

        Assert.Equal(TrastiendaEnElPiloto.InventarioEnEleventa, await RechazoAsync(await AgregarAsync(e)));
        Assert.False((await e.Http.GetFromJsonAsync<TrastiendaEnElPilotoDto>("api/catalogo/piloto"))!.SeRecibeAqui);
        Assert.Empty(await RecepcionesAsync(e));
    }

    [Fact]
    public async Task Con_dos_sucursales_vale_el_interruptor_de_la_sucursal_de_la_instalacion()
    {
        await using var e = await PrepararAsync();
        // La otra sucursal lo tiene prendido; la de esta instalación, no.
        await using (var db = e.Servicio.Base())
        {
            var otra = new Sucursal { Clave = "S2", Nombre = "Sucursal 2" };
            db.Sucursales.Add(otra);
            db.ConfiguracionesSucursal.Add(new ConfiguracionSucursal { SucursalId = otra.Id, RecibirEnElPos = true });
            await db.SaveChangesAsync();
        }

        Assert.False((await e.Http.GetFromJsonAsync<RecibirEnElPosDto>($"api/cajas/{e.Caja.Id}/configuracion/recibir-en-el-pos"))!.Recibir);
        Assert.Contains("Recibir mercancía en el POS", await RechazoAsync(await AgregarAsync(e)));
    }

    [Fact]
    public async Task Las_salidas_de_una_recepcion_por_revisar_piden_su_permiso_y_no_se_quita_lo_que_eleventa_tiene_ni_el_ultimo()
    {
        await using var e = await PrepararAsync();
        await Leer<RecibirEnElPosDto>(await InterruptorAsync(e, e.Dueno, true));
        await Leer<AgregadoDto>(await AgregarAsync(e));
        var envio = Assert.Single(await RecepcionesAsync(e)).Id;
        await using (var db = e.Servicio.Base())
        {
            var porRevisar = await db.EnviosAEleventa.SingleAsync(x => x.Id == envio);
            (porRevisar.Estado, porRevisar.Error) = (EstadoEnvioEleventa.PorRevisar, "Eleventa no la tomó.");
            await db.SaveChangesAsync();
        }

        // El cajero no tiene «Recibir con factura: modificar lo que llegó».
        foreach (var salida in new[] { "reintentar", "no-va", $"quitar/{e.Variante}" })
            Assert.Equal(HttpStatusCode.Forbidden,
                (await e.Http.PostAsJsonAsync($"api/eleventa/envios/{envio}/{salida}", new SolicitudRevision(e.Cajero.UsuarioId, null))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await e.Http.PostAsJsonAsync($"api/eleventa/envios/{envio}/a-mano", new SolicitudAnotadoAMano(e.Cajero.UsuarioId, null))).StatusCode);

        // El dueño tampoco quita lo que eleventa sí tiene, ni el último producto.
        Assert.Contains("Eleventa sí tiene ese producto", await RechazoAsync(
            await e.Http.PostAsJsonAsync($"api/eleventa/envios/{envio}/quitar/{e.Variante}", new SolicitudRevision(e.Dueno.UsuarioId, null))));
        await using (var db = e.Servicio.Base())
        {
            (await db.RecepcionesEnEleventa.SingleAsync(r => r.EnvioId == envio)).NoEstaEnEleventa = true;
            await db.SaveChangesAsync();
        }
        Assert.Contains("Es el único producto", await RechazoAsync(
            await e.Http.PostAsJsonAsync($"api/eleventa/envios/{envio}/quitar/{e.Variante}", new SolicitudRevision(e.Dueno.UsuarioId, null))));
        await using (var db = e.Servicio.Base())
            Assert.Null((await db.RecepcionesEnEleventa.AsNoTracking().SingleAsync(r => r.EnvioId == envio)).QuitadoUtc);
    }

    [Fact]
    public async Task Lo_que_agrega_quien_no_ve_los_costos_va_a_eleventa_sin_costo_capturado()
    {
        await using var e = await PrepararAsync();
        await Leer<RecibirEnElPosDto>(await InterruptorAsync(e, e.Dueno, true));

        // El dueño escribe el costo; el cajero no ve los costos y agrega al costo de ahora del POS.
        var delDueno = await Leer<AgregadoDto>(await AgregarAsync(e));
        var delCajero = await Leer<AgregadoDto>(await e.Http.PostAsJsonAsync("api/inventario/agregar",
            new SolicitudAgregarInventario(Guid.NewGuid(), e.Cajero.UsuarioId, e.Caja.SucursalId, e.Variante, 2000, null, e.Caja.Id)));

        // Lo del cajero no le manda a eleventa el promedio de aquí como si fuera el de una nota (revisión de #305): su PCOSTO no se mueve.
        await using var db = e.Servicio.Base();
        var renglones = await db.RecepcionesEnEleventa.AsNoTracking().Join(db.EnviosAEleventa, r => r.EnvioId, x => x.Id, (r, x) => new { x.EntradaInventarioId, r.CostoCapturado })
            .ToListAsync();
        Assert.True(renglones.Single(r => r.EntradaInventarioId == delDueno.Entrada.Id).CostoCapturado);
        Assert.False(renglones.Single(r => r.EntradaInventarioId == delCajero.Entrada.Id).CostoCapturado);
    }
}
