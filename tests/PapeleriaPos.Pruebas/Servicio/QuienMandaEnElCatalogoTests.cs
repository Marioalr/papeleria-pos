using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PapeleriaPos.Datos;
using PapeleriaPos.Eleventa;
using PapeleriaPos.Servicio;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Configuracion;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Importacion;
using PapeleriaPos.Nucleo.Inventario;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// «Quién manda en el catálogo» (docs/propuestas/central-catalogo-unico.md, decisión 2, paso A1): un interruptor de la sucursal, en
/// la base, aparte de <c>Eleventa:Activo</c>. Apagado (como llega, o sin configuración guardada), todo queda como hoy: lo de eleventa
/// tiene candado. Prendido, en el piloto se suelta el candado del catálogo y el del inventario sigue. Fuera del piloto no cambia nada.
/// </summary>
public sealed class QuienMandaEnElCatalogoTests(ServicioDePrueba servicio) : IClassFixture<ServicioDePrueba>
{
    private sealed record Caja(HttpClient Http, Guid Sucursal, SesionDto Cajero, SesionDto Encargado);

    private static async Task<T> Leer<T>(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        return (await r.Content.ReadFromJsonAsync<T>())!;
    }

    private static async Task<string> RechazoAsync(HttpResponseMessage r)
    {
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<ErrorDto>())!.Mensaje;
    }

    private static async Task<Caja> PrepararAsync(HttpClient http)
    {
        var caja = (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single();
        return new Caja(http, caja.SucursalId, await Leer<SesionDto>(await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("cajero", "1111"))),
            await Leer<SesionDto>(await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("encargado", "2222"))));
    }

    /// <summary>El mismo servicio, con la lectura de eleventa prendida (sin servidor configurado: no lee nada).</summary>
    private WebApplicationFactory<Program> Piloto() => servicio.Fabrica.WithWebHostBuilder(b => b.UseSetting("Eleventa:Activo", "true"));

    /// <summary>Prende o apaga el interruptor de la sucursal directo en la base; <c>null</c> quita su configuración.</summary>
    private async Task ElPosMandaAsync(Guid sucursal, bool? manda)
    {
        await using var db = servicio.Base();
        var configuracion = await db.ConfiguracionesSucursal.SingleOrDefaultAsync(c => c.SucursalId == sucursal);
        if (manda is null)
        {
            if (configuracion is not null)
                db.ConfiguracionesSucursal.Remove(configuracion);
        }
        else if (configuracion is null)
            db.ConfiguracionesSucursal.Add(new ConfiguracionSucursal { SucursalId = sucursal, ElPosMandaEnElCatalogo = manda.Value });
        else
            configuracion.ElPosMandaEnElCatalogo = manda.Value;
        await db.SaveChangesAsync();
    }

    /// <summary>Un producto como los que llegan de eleventa: pieza con su código y menudeo de $15, con su ID de eleventa.</summary>
    private async Task<FichaProductoDto> DeEleventaAsync(Caja c, string nombre)
    {
        var departamento = (await c.Http.GetFromJsonAsync<OpcionesCatalogoDto>("api/catalogo/opciones"))!.Departamentos[0].Id;
        var ficha = await Leer<FichaProductoDto>(await c.Http.PostAsJsonAsync("api/catalogo/productos", new SolicitudGuardarProducto(c.Encargado.UsuarioId, c.Sucursal,
            new FichaProductoDto(null, nombre, departamento, null, TipoProducto.Mercancia, Impuesto.Iva16, null, true, false,
            [
                new VarianteFichaDto(null, "", UnidadBase.Pieza, true,
                    [new PresentacionFichaDto(null, "Pieza", 1000, true, [new CodigoFichaDto($"QM{Guid.NewGuid():N}"[..16])])],
                    [new PrecioFichaDto(null, 1000, 1500)]),
            ]))));
        await using var db = servicio.Base();
        db.MapeosImportacion.Add(new MapeoImportacion
        {
            Origen = "eleventa", Entidad = nameof(Variante), IdOrigen = Random.Shared.Next(100_000, 999_999).ToString(), IdNuevo = ficha.Variantes[0].Id!.Value,
        });
        await db.SaveChangesAsync();
        return ficha;
    }

    private static async Task<FichaProductoDto> FichaAsync(Caja c, FichaProductoDto producto) =>
        await Leer<FichaProductoDto>(await c.Http.GetAsync($"api/catalogo/productos/{producto.Id}?sucursalId={c.Sucursal}&usuarioId={c.Encargado.UsuarioId}"));

    private static Task<HttpResponseMessage> GuardarAsync(Caja c, FichaProductoDto ficha) =>
        c.Http.PostAsJsonAsync("api/catalogo/productos", new SolicitudGuardarProducto(c.Encargado.UsuarioId, c.Sucursal, ficha));

    private static FichaProductoDto Renombrado(FichaProductoDto f, string nombre, long menudeo) =>
        f with { Nombre = nombre, Variantes = [f.Variantes[0] with { Precios = [new PrecioFichaDto(null, 1000, menudeo)] }] };

    private static Task<HttpResponseMessage> MenudeoAsync(Caja c, Guid variante, long precio) =>
        c.Http.PostAsJsonAsync("api/catalogo/precio-menudeo", new SolicitudPrecioMenudeo(c.Encargado.UsuarioId, c.Sucursal, variante, precio));

    private static Task<HttpResponseMessage> AjusteAsync(Caja c, Guid variante) =>
        c.Http.PostAsJsonAsync("api/inventario/ajustes", new SolicitudAjuste(c.Encargado.UsuarioId, c.Sucursal, variante, 5000, "Conté"));

    private static Task<TrastiendaEnElPilotoDto?> PaginasAsync(Caja c, bool conSucursal = true) =>
        c.Http.GetFromJsonAsync<TrastiendaEnElPilotoDto>(conSucursal ? $"api/catalogo/piloto?sucursalId={c.Sucursal}" : "api/catalogo/piloto");

    [Theory]
    [InlineData(false)]
    [InlineData(null)]
    public async Task Apagado_lo_de_eleventa_sigue_con_candado_como_hoy(bool? manda)
    {
        var normal = await PrepararAsync(servicio.Fabrica.CreateClient());
        var nombre = $"Goma apagada {(manda is null ? "sin configuración" : "en falso")}";
        var goma = await DeEleventaAsync(normal, nombre);
        var variante = goma.Variantes[0].Id!.Value;
        await using var piloto = Piloto();
        var c = await PrepararAsync(piloto.CreateClient());
        await ElPosMandaAsync(c.Sucursal, manda);
        try
        {
            await ApagadoComoHoyAsync(c, goma, variante, nombre);
        }
        finally
        {
            await ElPosMandaAsync(c.Sucursal, false);
        }
    }

    private async Task ApagadoComoHoyAsync(Caja c, FichaProductoDto goma, Guid variante, string nombre)
    {

        var f = await FichaAsync(c, goma);
        Assert.Equal(TrastiendaEnElPiloto.ProductosEnEleventa, f.EnEleventa);
        Assert.True(f.Variantes[0].DeEleventa);
        Assert.Equal(TrastiendaEnElPiloto.ProductosEnEleventa, await RechazoAsync(await GuardarAsync(c, Renombrado(f, "Goma renombrada", 1600))));
        Assert.Equal(TrastiendaEnElPiloto.ProductosEnEleventa, await RechazoAsync(await MenudeoAsync(c, variante, 1700)));
        Assert.Equal(TrastiendaEnElPiloto.ProductosEnEleventa, await RechazoAsync(await c.Http.PostAsJsonAsync("api/catalogo/depuracion/baja",
            new SolicitudBaja(c.Encargado.UsuarioId, c.Sucursal, variante))));
        Assert.Equal(TrastiendaEnElPiloto.InventarioEnEleventa, await RechazoAsync(await AjusteAsync(c, variante)));
        // Las páginas, con o sin la sucursal, dicen lo mismo que antes.
        var antes = new TrastiendaEnElPilotoDto(TrastiendaEnElPiloto.ProductosEnEleventa, TrastiendaEnElPiloto.InventarioEnEleventa);
        Assert.Equal(antes, await PaginasAsync(c));
        Assert.Equal(antes, await PaginasAsync(c, conSucursal: false));
        await using var db = servicio.Base();
        Assert.Equal((nombre, 1500L), (await db.Productos.Where(p => p.Id == goma.Id).Select(p => p.Nombre).SingleAsync(),
            await db.Precios.Where(p => p.VarianteId == variante).Select(p => p.PrecioCentavos).SingleAsync()));
    }

    [Fact]
    public async Task Prendido_en_el_piloto_se_suelta_el_candado_del_catalogo_y_el_del_inventario_sigue()
    {
        var normal = await PrepararAsync(servicio.Fabrica.CreateClient());
        var goma = await DeEleventaAsync(normal, "Goma que manda el POS");
        var otra = await DeEleventaAsync(normal, "Otra goma que manda el POS");
        var variante = goma.Variantes[0].Id!.Value;
        await using var piloto = Piloto();
        var c = await PrepararAsync(piloto.CreateClient());
        await ElPosMandaAsync(c.Sucursal, true);
        try
        {
            var f = await FichaAsync(c, goma);
            Assert.Null(f.EnEleventa);
            Assert.False(f.ProductoDeEleventa || f.Variantes[0].DeEleventa || f.Variantes[0].Precios.Any(p => p.DeEleventa));

            var renombrada = await Leer<FichaProductoDto>(await GuardarAsync(c, Renombrado(f, "Goma renombrada en el POS", 1600)));
            Assert.Equal(("Goma renombrada en el POS", 1600L), (renombrada.Nombre, renombrada.Variantes[0].Precios.Single().PrecioCentavos));
            Assert.Equal(HttpStatusCode.NoContent, (await MenudeoAsync(c, variante, 1700)).StatusCode);
            // La depuración mueve existencias (la baja las deja en cero, juntar las pasa a otro): sigue con el candado de eleventa.
            Assert.Equal(TrastiendaEnElPiloto.ProductosEnEleventa, await RechazoAsync(await c.Http.PostAsJsonAsync("api/catalogo/depuracion/baja",
                new SolicitudBaja(c.Encargado.UsuarioId, c.Sucursal, otra.Variantes[0].Id!.Value))));
            Assert.Equal(TrastiendaEnElPiloto.ProductosEnEleventa, await RechazoAsync(await c.Http.PostAsJsonAsync("api/catalogo/depuracion/juntar",
                new SolicitudJuntar(c.Encargado.UsuarioId, c.Sucursal, otra.Variantes[0].Id!.Value, variante))));
            Assert.Equal(TrastiendaEnElPiloto.ProductosEnEleventa, await RechazoAsync(await c.Http.PostAsJsonAsync("api/catalogo/depuracion/unidad",
                new SolicitudCambiarUnidad(c.Encargado.UsuarioId, c.Sucursal, variante, UnidadBase.Metro, null, 500))));

            // El inventario sigue en eleventa: eso es otro interruptor (decisión 5).
            Assert.Equal(TrastiendaEnElPiloto.InventarioEnEleventa, await RechazoAsync(await AjusteAsync(c, variante)));
            Assert.Equal(new TrastiendaEnElPilotoDto(null, TrastiendaEnElPiloto.InventarioEnEleventa), await PaginasAsync(c));
            // Una caja de antes, que no dice la sucursal, sigue oyendo el candado (no se suelta nada a ciegas).
            Assert.Equal(new TrastiendaEnElPilotoDto(TrastiendaEnElPiloto.ProductosEnEleventa, TrastiendaEnElPiloto.InventarioEnEleventa),
                await PaginasAsync(c, conSucursal: false));
        }
        finally
        {
            await ElPosMandaAsync(c.Sucursal, false);
        }

        // Al regresarlo, el candado vuelve: lo que ya se cambió se queda.
        var deRegreso = await FichaAsync(c, goma);
        Assert.Equal(TrastiendaEnElPiloto.ProductosEnEleventa, deRegreso.EnEleventa);
        Assert.Equal(("Goma renombrada en el POS", 1700L), (deRegreso.Nombre, deRegreso.Variantes[0].Precios.Single().PrecioCentavos));
        Assert.Equal(TrastiendaEnElPiloto.ProductosEnEleventa, await RechazoAsync(await MenudeoAsync(c, variante, 1800)));
    }

    [Fact]
    public async Task Fuera_del_piloto_prenderlo_no_cambia_nada()
    {
        var c = await PrepararAsync(servicio.Fabrica.CreateClient());
        var goma = await DeEleventaAsync(c, "Goma fuera del piloto");
        var variante = goma.Variantes[0].Id!.Value;
        await ElPosMandaAsync(c.Sucursal, true);
        try
        {
            Assert.Equal(new TrastiendaEnElPilotoDto(null, null), await PaginasAsync(c));
            Assert.Null((await FichaAsync(c, goma)).EnEleventa);
            Assert.Equal(HttpStatusCode.NoContent, (await MenudeoAsync(c, variante, 1700)).StatusCode);
            await Leer<AjusteInventarioDto>(await AjusteAsync(c, variante));
        }
        finally
        {
            await ElPosMandaAsync(c.Sucursal, false);
        }
    }

    [Fact]
    public async Task Prendido_los_precios_de_varios_cambian_lo_de_eleventa()
    {
        var normal = await PrepararAsync(servicio.Fabrica.CreateClient());
        var goma = await DeEleventaAsync(normal, "Goma de varios");
        var variante = goma.Variantes[0].Id!.Value;
        await using var piloto = Piloto();
        var c = await PrepararAsync(piloto.CreateClient());
        var solicitud = new SolicitudPreciosDeVarios(c.Encargado.UsuarioId, c.Sucursal, CualesProductos.Marcados, null, null, null, [goma.Id!.Value],
            ComoCambiarPrecios.SubirPorcentaje, 1000, ConMayoreo: false, RedondeoDePrecios.SinRedondear);

        var apagado = await Leer<VistaPreciosDeVariosDto>(await c.Http.PostAsJsonAsync("api/catalogo/precios-de-varios/vista", solicitud));
        await ElPosMandaAsync(c.Sucursal, true);
        try
        {
            var prendido = await Leer<VistaPreciosDeVariosDto>(await c.Http.PostAsJsonAsync("api/catalogo/precios-de-varios/vista", solicitud));

            // Apagado, su menudeo no cambia aquí; prendido, sí.
            Assert.Equal(TrastiendaEnElPiloto.ProductosEnEleventa, apagado.EnEleventa);
            Assert.Empty(apagado.Cambian);
            Assert.Equal(PorQueNoCambia.EnEleventa, apagado.NoCambian.Single().PorQue);
            Assert.Null(prendido.EnEleventa);
            Assert.Equal((false, 1650L), (prendido.Cambian.Single().MenudeoEnEleventa, prendido.Cambian.Single().DespuesCentavos));
        }
        finally
        {
            await ElPosMandaAsync(c.Sucursal, false);
        }
        await using var db = servicio.Base();
        Assert.Equal(1500L, await db.Precios.Where(p => p.VarianteId == variante).Select(p => p.PrecioCentavos).SingleAsync());
    }

    [Fact]
    public async Task Prendido_lo_que_mueve_existencias_sigue_cerrado()
    {
        var normal = await PrepararAsync(servicio.Fabrica.CreateClient());
        var departamento = (await normal.Http.GetFromJsonAsync<OpcionesCatalogoDto>("api/catalogo/opciones"))!.Departamentos[0].Id;
        await using var piloto = Piloto();
        var c = await PrepararAsync(piloto.CreateClient());
        await ElPosMandaAsync(c.Sucursal, true);
        try
        {
            // El alta con «¿Cuántas hay?» entra como un «Agregar inventario»: eso sigue en eleventa.
            var conHay = await c.Http.PostAsJsonAsync("api/catalogo/productos", new SolicitudGuardarProducto(c.Encargado.UsuarioId, c.Sucursal,
                new FichaProductoDto(null, "Goma con existencia", departamento, null, TipoProducto.Mercancia, Impuesto.Iva16, null, true, false,
                [
                    new VarianteFichaDto(null, "", UnidadBase.Pieza, true,
                        [new PresentacionFichaDto(null, "Pieza", 1000, true, [new CodigoFichaDto($"QH{Guid.NewGuid():N}"[..16])])],
                        [new PrecioFichaDto(null, 1000, 1500)], HayMilesimas: 3000),
                ])));
            var conteo = await c.Http.PostAsJsonAsync($"api/sucursales/{c.Sucursal}/conteos-completos", new SolicitudAbrirConteo(c.Encargado.UsuarioId, departamento));

            Assert.Equal(TrastiendaEnElPiloto.InventarioEnEleventa, await RechazoAsync(conHay));
            Assert.Equal(TrastiendaEnElPiloto.InventarioEnEleventa, await RechazoAsync(conteo));
        }
        finally
        {
            await ElPosMandaAsync(c.Sucursal, false);
        }
    }

    [Fact]
    public async Task Prendido_lo_que_tiene_existencia_no_se_da_de_baja_hasta_ajustarla_a_cero()
    {
        var normal = await PrepararAsync(servicio.Fabrica.CreateClient());
        var goma = await DeEleventaAsync(normal, "Goma con tres piezas");
        var variante = goma.Variantes[0].Id!.Value;
        await using (var db = servicio.Base())
        {
            if (await db.Existencias.SingleOrDefaultAsync(e => e.SucursalId == normal.Sucursal && e.VarianteId == variante) is { } ya)
                ya.Cantidad = Cantidad.Piezas(3);
            else
                db.Existencias.Add(new Existencia { SucursalId = normal.Sucursal, VarianteId = variante, Cantidad = Cantidad.Piezas(3) });
            await db.SaveChangesAsync();
        }
        await using var piloto = Piloto();
        var c = await PrepararAsync(piloto.CreateClient());
        await ElPosMandaAsync(c.Sucursal, true);
        try
        {
            var f = await FichaAsync(c, goma);
            Assert.EndsWith(RegistroCatalogo.BajaConExistencia, await RechazoAsync(await GuardarAsync(c, f with { Activo = false })));
            Assert.EndsWith(RegistroCatalogo.BajaConExistencia, await RechazoAsync(await GuardarAsync(c, f with { Variantes = [f.Variantes[0] with { Activa = false }] })));

            // Ya en cero (la lectura trae el ajuste hecho en eleventa), se deja.
            await using (var db = servicio.Base())
            {
                (await db.Existencias.SingleAsync(e => e.SucursalId == c.Sucursal && e.VarianteId == variante)).Cantidad = Cantidad.Cero;
                await db.SaveChangesAsync();
            }
            Assert.False((await Leer<FichaProductoDto>(await GuardarAsync(c, f with { Activo = false }))).Activo);
        }
        finally
        {
            await ElPosMandaAsync(c.Sucursal, false);
        }
    }

    [Fact]
    public async Task Lo_prende_el_duenio_solo_en_el_piloto_con_la_opcion_de_la_pc_y_el_puente_escribiendo()
    {
        var fuera = await PrepararAsync(servicio.Fabrica.CreateClient());
        var caja = (await fuera.Http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single();
        var ruta = $"api/cajas/{caja.Id}/configuracion/catalogo";
        var dueno = await Leer<SesionDto>(await fuera.Http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("dueno", "3333")));
        QuienMandaEnElCatalogoDto Como(HttpClient h) => h.GetFromJsonAsync<QuienMandaEnElCatalogoDto>(ruta).GetAwaiter().GetResult()!;

        Assert.Equal((false, false, false, false), (Como(fuera.Http).EnElPiloto, Como(fuera.Http).ElPosManda, Como(fuera.Http).PuenteEscribe, Como(fuera.Http).OpcionDeLaPc));
        Assert.Contains("no lee eleventa", await RechazoAsync(await fuera.Http.PutAsJsonAsync(ruta, new SolicitudQuienMandaEnElCatalogo(dueno.UsuarioId, true))));

        // Leyendo y escribiendo, pero sin la opción de la PC: no.
        await using var sinOpcion = servicio.Fabrica.WithWebHostBuilder(b => b.UseSetting("Eleventa:Activo", "true").UseSetting("Eleventa:Escribir", "true"));
        Assert.Contains("CatalogoDesdeElPos", await RechazoAsync(await sinOpcion.CreateClient().PutAsJsonAsync(ruta, new SolicitudQuienMandaEnElCatalogo(dueno.UsuarioId, true))));

        // Con la opción pero solo leyendo eleventa (sin el puente escribiendo): no, lo de aquí no llegaría allá.
        await using var soloLee = servicio.Fabrica.WithWebHostBuilder(b => b.UseSetting("Eleventa:Activo", "true").UseSetting("Eleventa:CatalogoDesdeElPos", "true"));
        var http = soloLee.CreateClient();
        Assert.Contains("no le escribe a eleventa", await RechazoAsync(await http.PutAsJsonAsync(ruta, new SolicitudQuienMandaEnElCatalogo(dueno.UsuarioId, true))));

        // Con todo eso, pero falta algo para encender: no.
        static Task<DatosEleventa> Eleventa(ServidorEleventa _, CancellationToken __) => Task.FromResult(new DatosEleventa());
        IWebHostBuilder Puente(IWebHostBuilder b) => b.UseSetting("Eleventa:Activo", "true").UseSetting("Eleventa:Escribir", "true")
            .UseSetting("Eleventa:CatalogoDesdeElPos", "true").UseSetting("Eleventa:Servidor", "127.0.0.1").UseSetting("Eleventa:Puerto", "1").UseSetting("Eleventa:Clave", "x").UseSetting("Eleventa:Base", @"C:\eleventa\PDVDATA.FDB")
            .UseSetting("Eleventa:Caja", "4").UseSetting("Eleventa:Cajero", "7").UseSetting("Eleventa:SegundosEntreEnvios", "3600").UseSetting("Eleventa:Minutos", "600")
            .UseSetting("Eleventa:RespaldoObligatorio", "false");
        await using var conFaltantes = servicio.Fabrica.WithWebHostBuilder(b => Puente(b).ConfigureServices(s => s
            .AddSingleton(new RequisitosDelCatalogo(["Falta algo de prueba para encender."])).AddSingleton(new EnsayoEnVivo(TimeProvider.System) { Leer = Eleventa })));
        var faltan = conFaltantes.CreateClient();
        Assert.Contains("Falta algo de prueba", Como(faltan).Faltan![0]);
        Assert.Contains("Falta algo de prueba", await RechazoAsync(await faltan.PutAsJsonAsync(ruta, new SolicitudQuienMandaEnElCatalogo(dueno.UsuarioId, true))));

        // Ya sin nada que falte: el ensayo en seco es del dueño, y sin uno que haya leído eleventa no se prende.
        await using var piloto = servicio.Fabrica.WithWebHostBuilder(b => Puente(b).ConfigureServices(s => s
            .AddSingleton(new RequisitosDelCatalogo([])).AddSingleton(new EnsayoEnVivo(TimeProvider.System) { Leer = Eleventa })));
        var conPuente = piloto.CreateClient();
        var encargado = await Leer<SesionDto>(await conPuente.PostAsJsonAsync("api/sesion", new SolicitudEntrada("encargado", "2222")));
        Assert.Equal(HttpStatusCode.Forbidden, (await conPuente.PutAsJsonAsync(ruta, new SolicitudQuienMandaEnElCatalogo(encargado.UsuarioId, true))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await conPuente.GetAsync($"{ruta}/ensayo?usuarioId={encargado.UsuarioId}")).StatusCode);
        Assert.Contains("qué cambiaría en eleventa", await RechazoAsync(await conPuente.PutAsJsonAsync(ruta, new SolicitudQuienMandaEnElCatalogo(dueno.UsuarioId, true))));
        var ensayo = await Leer<EnsayoDelCatalogoDto>(await conPuente.GetAsync($"{ruta}/ensayo?usuarioId={dueno.UsuarioId}"));
        Assert.Null(ensayo.Error);
        try
        {
            var prendido = await Leer<QuienMandaEnElCatalogoDto>(await conPuente.PutAsJsonAsync(ruta, new SolicitudQuienMandaEnElCatalogo(dueno.UsuarioId, true)));
            Assert.Equal((true, true, true, true), (prendido.EnElPiloto, prendido.ElPosManda, prendido.PuenteEscribe, prendido.OpcionDeLaPc));
            Assert.Empty(prendido.Faltan!);
            Assert.Equal(new TrastiendaEnElPilotoDto(null, TrastiendaEnElPiloto.InventarioEnEleventa),
                await conPuente.GetFromJsonAsync<TrastiendaEnElPilotoDto>($"api/catalogo/piloto?sucursalId={caja.SucursalId}"));
            await using (var db = servicio.Base())
                Assert.True(await db.Bitacora.AnyAsync(b => b.Detalle == $"Prendió «El POS manda en el catálogo», con la advertencia: {AdvertenciaDelCatalogo.Texto}"
                    && b.UsuarioId == dueno.UsuarioId));

            // Con cambios del catálogo esperando ir a eleventa, apagarlo pide confirmar que se pierden.
            await using (var db = servicio.Base())
            {
                db.EnviosAEleventa.Add(new PapeleriaPos.Nucleo.Ventas.EnvioAEleventa
                {
                    Tipo = PapeleriaPos.Nucleo.Ventas.TipoEnvioEleventa.Producto, VarianteId = await db.Variantes.Select(v => v.Id).FirstAsync(), CreadoUtc = DateTime.UtcNow,
                });
                await db.SaveChangesAsync();
            }
            // Si eleventa ya lo tiene es un cambio que se pierde; si no, un producto nuevo que queda solo en el POS.
            var como = Como(conPuente);
            Assert.Equal(1, como.PorMandar + como.ProductosNuevos);
            var rechazo = await RechazoAsync(await http.PutAsJsonAsync(ruta, new SolicitudQuienMandaEnElCatalogo(dueno.UsuarioId, false)));
            Assert.Contains(AdvertenciaDelCatalogo.AlApagar(como.PorMandar, como.ProductosNuevos), rechazo);
            Assert.EndsWith(AdvertenciaDelCatalogo.Confirmalo, rechazo);
            Assert.True(Como(conPuente).ElPosManda);
        }
        finally
        {
            // Confirmado, se apaga y lo pendiente se descarta (queda dicho en la bitácora). Apagarlo no pide el puente.
            Assert.False((await Leer<QuienMandaEnElCatalogoDto>(await http.PutAsJsonAsync(ruta,
                new SolicitudQuienMandaEnElCatalogo(dueno.UsuarioId, false, AunqueSePierdan: true)))).ElPosManda);
        }
        await using var lectura = servicio.Base();
        Assert.True(await lectura.Bitacora.AnyAsync(b => b.Detalle.Contains("se pierde") || b.Detalle.Contains("queda solo en el POS")));
        Assert.Equal(0, Como(conPuente).PorMandar);
    }
}
