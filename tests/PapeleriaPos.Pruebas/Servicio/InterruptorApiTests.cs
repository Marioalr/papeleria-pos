using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PapeleriaPos.Datos;
using PapeleriaPos.Eleventa;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Avisos;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Importacion;
using PapeleriaPos.Nucleo.Inventario;
using PapeleriaPos.Nucleo.Ventas;
using PapeleriaPos.Servicio;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// El «Interruptor con eleventa» por la API (terminar el puente, docs/propuestas/puente-terminacion.md, sección 6; PR 3), sin eleventa de
/// verdad: la lectura de antes de prenderlo es de mentiras. Uno por instalación, en la memoria del servicio: reemplaza a «El POS manda en el
/// catálogo» y a «Recibir mercancía en el POS». Apagado, lo de eleventa tiene su candado; prendido, en el piloto se suelta el del catálogo
/// (y se abre recibir), y el del inventario sigue. Lo prende quien tiene el permiso de la pantalla, solo en el piloto con la opción de la PC y
/// el puente escribiendo. Se apaga solo o a mano, y lo que sostiene «Terminando de mandar» lo dice. Los datos son inventados.
/// </summary>
public sealed class InterruptorApiTests(ServicioDePrueba servicio) : IClassFixture<ServicioDePrueba>
{
    private sealed record Caja(HttpClient Http, Guid Id, Guid Sucursal, SesionDto Cajero, SesionDto Encargado, SesionDto Dueno);

    private static async Task<T> Leer<T>(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        return (await r.Content.ReadFromJsonAsync<T>())!;
    }

    private static async Task<string> RechazoAsync(HttpResponseMessage r, HttpStatusCode estado = HttpStatusCode.BadRequest)
    {
        Assert.Equal(estado, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<ErrorDto>())!.Mensaje;
    }

    private static async Task<string?> CodigoAsync(HttpResponseMessage r) => (await r.Content.ReadFromJsonAsync<ErrorDto>())?.Codigo;

    private static async Task<Caja> PrepararAsync(HttpClient http)
    {
        // La de la tienda de prueba (una prueba agrega otra, la «IE»).
        var caja = (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single(c => c.Serie != "IE");
        async Task<SesionDto> Entrar(string usuario, string pin) => await Leer<SesionDto>(await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada(usuario, pin)));
        return new Caja(http, caja.Id, caja.SucursalId, await Entrar("cajero", "1111"), await Entrar("encargado", "2222"), await Entrar("dueno", "3333"));
    }

    /// <summary>
    /// El mismo servicio en el piloto que puede prender el interruptor: lee y escribe en eleventa, con la opción de la PC, y la lectura de antes
    /// de prenderlo de mentiras (<paramref name="lectura"/>; si no, una que lee bien).
    /// </summary>
    private static WebApplicationFactory<Program> Piloto(WebApplicationFactory<Program> fabrica, LecturaParaPrenderDePrueba? lectura = null,
        RelojDePrueba? reloj = null) =>
        fabrica.WithWebHostBuilder(b =>
        {
            b.UseSetting("Eleventa:Activo", "true").UseSetting("Eleventa:Escribir", "true").UseSetting("Eleventa:CatalogoDesdeElPos", "true");
            b.ConfigureTestServices(s =>
            {
                s.AddSingleton<ILecturaParaPrender>(lectura ?? new LecturaParaPrenderDePrueba());
                reloj?.UsarEnElServicio(s);
            });
        });

    private WebApplicationFactory<Program> Piloto(LecturaParaPrenderDePrueba? lectura = null) => Piloto(servicio.Fabrica, lectura);

    private static Task<HttpResponseMessage> PrenderAsync(Caja c, SesionDto quien, PantallaDelInterruptor pantalla = PantallaDelInterruptor.Productos,
        CancellationToken ct = default) =>
        c.Http.PostAsJsonAsync($"api/cajas/{c.Id}/interruptor/prender", new SolicitudPrenderInterruptor(quien.UsuarioId, pantalla), ct);

    private static Task<HttpResponseMessage> ApagarAsync(Caja c, SesionDto quien, bool aunqueSeUse = false) =>
        c.Http.PostAsJsonAsync($"api/cajas/{c.Id}/interruptor/apagar", new SolicitudApagarInterruptor(quien.UsuarioId, aunqueSeUse));

    private static Task<HttpResponseMessage> LatidoAsync(HttpClient http, Guid caja, PantallaDelInterruptor pantalla, bool salir = false) =>
        http.PostAsJsonAsync($"api/cajas/{caja}/interruptor/latido", new LatidoDelInterruptor(pantalla, salir));

    private static async Task<InterruptorDto> ComoEstaAsync(Caja c) => (await c.Http.GetFromJsonAsync<InterruptorDto>($"api/cajas/{c.Id}/interruptor"))!;

    /// <summary>Un producto como los que llegan de eleventa: pieza con su código y menudeo de $15, con su ID de eleventa.</summary>
    private async Task<FichaProductoDto> DeEleventaAsync(Caja c, string nombre)
    {
        var departamento = (await c.Http.GetFromJsonAsync<OpcionesCatalogoDto>("api/catalogo/opciones"))!.Departamentos[0].Id;
        var ficha = await Leer<FichaProductoDto>(await c.Http.PostAsJsonAsync("api/catalogo/productos", new SolicitudGuardarProducto(c.Encargado.UsuarioId, c.Sucursal,
            new FichaProductoDto(null, nombre, departamento, null, TipoProducto.Mercancia, Impuesto.Iva16, null, true, false,
            [
                new VarianteFichaDto(null, "", UnidadBase.Pieza, true,
                    [new PresentacionFichaDto(null, "Pieza", 1000, true, [new CodigoFichaDto($"IE{Guid.NewGuid():N}"[..16])])],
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

    private static Task<TrastiendaEnElPilotoDto?> PaginasAsync(Caja c) =>
        c.Http.GetFromJsonAsync<TrastiendaEnElPilotoDto>($"api/catalogo/piloto?sucursalId={c.Sucursal}");

    [Fact]
    public async Task Apagado_lo_de_eleventa_sigue_con_candado_y_al_guardar_dice_que_se_apago()
    {
        var normal = await PrepararAsync(servicio.Fabrica.CreateClient());
        var goma = await DeEleventaAsync(normal, "Goma con el interruptor apagado");
        var variante = goma.Variantes[0].Id!.Value;
        await using var piloto = Piloto();
        var c = await PrepararAsync(piloto.CreateClient());
        // Apagado, o terminando de mandar si otra prueba de la clase dejó algo en la bandeja: sin prender, en los dos.
        Assert.NotEqual(EstadoDelInterruptor.Prendido, (await ComoEstaAsync(c)).Estado);

        var f = await FichaAsync(c, goma);
        Assert.Equal(TrastiendaEnElPiloto.ProductosEnEleventa, f.EnEleventa);
        Assert.True(f.Variantes[0].DeEleventa);
        // Lo de eleventa no se guarda: como esta caja principal lo puede prender, dice que se apagó (la pantalla ofrece prenderlo otra vez, M8).
        var guardar = await GuardarAsync(c, Renombrado(f, "Goma renombrada", 1600));
        Assert.Equal((HttpStatusCode.Conflict, TextosDelInterruptor.CodigoApagado), (guardar.StatusCode, await CodigoAsync(guardar)));
        var menudeo = await MenudeoAsync(c, variante, 1700);
        Assert.Equal((HttpStatusCode.Conflict, TextosDelInterruptor.CodigoApagado), (menudeo.StatusCode, await CodigoAsync(menudeo)));
        // El nombre solo sí: renombrar no toca eleventa (sección 12).
        Assert.Equal("Goma renombrada", (await Leer<FichaProductoDto>(await GuardarAsync(c, f with { Nombre = "Goma renombrada" }))).Nombre);
        // La depuración y lo que mueve existencias, como siempre.
        Assert.Equal(TrastiendaEnElPiloto.ProductosEnEleventa, await RechazoAsync(await c.Http.PostAsJsonAsync("api/catalogo/depuracion/baja",
            new SolicitudBaja(c.Encargado.UsuarioId, c.Sucursal, variante))));
        Assert.Equal(TrastiendaEnElPiloto.InventarioEnEleventa, await RechazoAsync(await AjusteAsync(c, variante)));
        Assert.Equal(new TrastiendaEnElPilotoDto(TrastiendaEnElPiloto.ProductosEnEleventa, TrastiendaEnElPiloto.InventarioEnEleventa), await PaginasAsync(c));
        await using var db = servicio.Base();
        Assert.Equal(1500L, await db.Precios.Where(p => p.VarianteId == variante).Select(p => p.PrecioCentavos).SingleAsync());
        Assert.False(await db.EnviosAEleventa.AnyAsync(e => e.VarianteId == variante && e.Estado == EstadoEnvioEleventa.Pendiente));
    }

    [Fact]
    public async Task Prendido_se_suelta_el_candado_del_catalogo_su_cambio_entra_a_la_bandeja_y_el_del_inventario_sigue()
    {
        var normal = await PrepararAsync(servicio.Fabrica.CreateClient());
        var goma = await DeEleventaAsync(normal, "Goma que manda el POS");
        var otra = await DeEleventaAsync(normal, "Otra goma que manda el POS");
        var variante = goma.Variantes[0].Id!.Value;
        await using var piloto = Piloto();
        var c = await PrepararAsync(piloto.CreateClient());
        Assert.Equal(EstadoDelInterruptor.Prendido, (await Leer<InterruptorDto>(await PrenderAsync(c, c.Encargado))).Estado);

        var f = await FichaAsync(c, goma);
        Assert.Null(f.EnEleventa);
        Assert.False(f.ProductoDeEleventa || f.Variantes[0].DeEleventa || f.Variantes[0].Precios.Any(p => p.DeEleventa));
        var renombrada = await Leer<FichaProductoDto>(await GuardarAsync(c, Renombrado(f, "Goma renombrada en el POS", 1600)));
        Assert.Equal(("Goma renombrada en el POS", 1600L), (renombrada.Nombre, renombrada.Variantes[0].Precios.Single().PrecioCentavos));
        Assert.Equal(HttpStatusCode.NoContent, (await MenudeoAsync(c, variante, 1700)).StatusCode);
        await using (var db = servicio.Base())
            Assert.True(await db.EnviosAEleventa.AnyAsync(e => e.Tipo == TipoEnvioEleventa.Producto && e.VarianteId == variante && e.Estado == EstadoEnvioEleventa.Pendiente));
        // El código de la pieza sigue fijo: allá es su llave (sección 7). Otro sí se le agrega.
        var conCodigo = await FichaAsync(c, goma);
        Assert.True(conCodigo.Variantes[0].EnEleventa);
        var pieza = conCodigo.Variantes[0].Presentaciones.Single(p => p.EsBase);
        Assert.Contains("ya está en eleventa: no se cambia desde aquí", await RechazoAsync(await GuardarAsync(c, conCodigo with
        {
            Variantes = [conCodigo.Variantes[0] with { Presentaciones = [pieza with { Codigos = [new CodigoFichaDto("IE-OTRO-CODIGO")] }] }],
        })));
        Assert.Equal(2, (await Leer<FichaProductoDto>(await GuardarAsync(c, conCodigo with
        {
            Variantes = [conCodigo.Variantes[0] with { Presentaciones = [pieza with { Codigos = [.. pieza.Codigos, new CodigoFichaDto($"IE{Guid.NewGuid():N}"[..16])] }] }],
        }))).Variantes[0].Presentaciones.Single(p => p.EsBase).Codigos.Count);
        // La depuración mueve existencias (la baja las deja en cero, juntar las pasa a otro): sigue con el candado de eleventa.
        Assert.Equal(TrastiendaEnElPiloto.ProductosEnEleventa, await RechazoAsync(await c.Http.PostAsJsonAsync("api/catalogo/depuracion/baja",
            new SolicitudBaja(c.Encargado.UsuarioId, c.Sucursal, otra.Variantes[0].Id!.Value))));
        // Los ajustes siguen en eleventa: el interruptor abre recibir, no lo demás del inventario.
        Assert.Equal(TrastiendaEnElPiloto.InventarioEnEleventa, await RechazoAsync(await AjusteAsync(c, variante)));
        Assert.Equal(new TrastiendaEnElPilotoDto(null, TrastiendaEnElPiloto.InventarioEnEleventa, SeRecibeAqui: true), await PaginasAsync(c));

        // Al apagarlo, con el cambio esperando, queda terminando de mandar y el candado vuelve: lo que ya se cambió se queda.
        var apagado = await Leer<InterruptorDto>(await ApagarAsync(c, c.Encargado));
        Assert.Equal(EstadoDelInterruptor.TerminandoDeMandar, apagado.Estado);
        var deRegreso = await FichaAsync(c, goma);
        Assert.Equal(TrastiendaEnElPiloto.ProductosEnEleventa, deRegreso.EnEleventa);
        Assert.Equal(("Goma renombrada en el POS", 1700L), (deRegreso.Nombre, deRegreso.Variantes[0].Precios.Single().PrecioCentavos));
        Assert.Equal(TextosDelInterruptor.CodigoApagado, await CodigoAsync(await MenudeoAsync(c, variante, 1800)));
    }

    [Fact]
    public async Task Las_herramientas_de_golpe_siguen_cerradas_en_el_piloto_aunque_este_prendido()
    {
        // Respuesta 7 de la revisora del PR 3: hasta el PR 3, con «El POS manda» se abrían; desde aquí, no (por revisar con el dueño).
        var normal = await PrepararAsync(servicio.Fabrica.CreateClient());
        var goma = await DeEleventaAsync(normal, "Goma de varios");
        var variante = goma.Variantes[0].Id!.Value;
        await using var piloto = Piloto();
        var c = await PrepararAsync(piloto.CreateClient());
        await Leer<InterruptorDto>(await PrenderAsync(c, c.Encargado));
        var solicitud = new SolicitudPreciosDeVarios(c.Encargado.UsuarioId, c.Sucursal, CualesProductos.Marcados, null, null, null, [goma.Id!.Value],
            ComoCambiarPrecios.SubirPorcentaje, 1000, ConMayoreo: false, RedondeoDePrecios.SinRedondear);

        var vista = await Leer<VistaPreciosDeVariosDto>(await c.Http.PostAsJsonAsync("api/catalogo/precios-de-varios/vista", solicitud));

        Assert.Equal(TrastiendaEnElPiloto.ProductosEnEleventa, vista.EnEleventa);
        Assert.Empty(vista.Cambian);
        Assert.Equal(PorQueNoCambia.EnEleventa, vista.NoCambian.Single().PorQue);
        await using var db = servicio.Base();
        Assert.Equal(1500L, await db.Precios.Where(p => p.VarianteId == variante).Select(p => p.PrecioCentavos).SingleAsync());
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
        await Leer<InterruptorDto>(await PrenderAsync(c, c.Encargado));

        var f = await FichaAsync(c, goma);
        Assert.EndsWith(RegistroCatalogo.BajaConExistencia, await RechazoAsync(await GuardarAsync(c, f with { Activo = false })));
        await using (var db = servicio.Base())
        {
            (await db.Existencias.SingleAsync(e => e.SucursalId == c.Sucursal && e.VarianteId == variante)).Cantidad = Cantidad.Cero;
            await db.SaveChangesAsync();
        }
        Assert.False((await Leer<FichaProductoDto>(await GuardarAsync(c, f with { Activo = false }))).Activo);
    }

    [Fact]
    public async Task Lo_prende_quien_tiene_el_permiso_de_la_pantalla_solo_en_el_piloto_con_la_opcion_de_la_pc_y_el_puente_escribiendo()
    {
        var fuera = await PrepararAsync(servicio.Fabrica.CreateClient());
        Assert.False((await ComoEstaAsync(fuera)).EnElPiloto);
        Assert.Contains("no lee eleventa", await RechazoAsync(await PrenderAsync(fuera, fuera.Dueno)));

        // Leyendo y escribiendo, pero sin la opción de la PC: no.
        await using var sinOpcion = servicio.Fabrica.WithWebHostBuilder(b => b.UseSetting("Eleventa:Activo", "true").UseSetting("Eleventa:Escribir", "true"));
        var c1 = await PrepararAsync(sinOpcion.CreateClient());
        Assert.Contains("CatalogoDesdeElPos", (await ComoEstaAsync(c1)).NoSePrende);
        Assert.Contains("CatalogoDesdeElPos", await RechazoAsync(await PrenderAsync(c1, c1.Dueno)));
        // Con la opción pero solo leyendo eleventa: no, lo de aquí no llegaría allá.
        await using var soloLee = servicio.Fabrica.WithWebHostBuilder(b => b.UseSetting("Eleventa:Activo", "true").UseSetting("Eleventa:CatalogoDesdeElPos", "true"));
        var c2 = await PrepararAsync(soloLee.CreateClient());
        Assert.Contains("no le escribe a eleventa", await RechazoAsync(await PrenderAsync(c2, c2.Dueno)));
        // Con todo eso, pero falta algo para encender: no.
        await using var conFaltantes = Piloto().WithWebHostBuilder(b => b.ConfigureTestServices(s =>
            s.AddSingleton(new RequisitosDelCatalogo(["Falta algo de prueba para encender."]))));
        var c3 = await PrepararAsync(conFaltantes.CreateClient());
        Assert.Contains("Falta algo de prueba", await RechazoAsync(await PrenderAsync(c3, c3.Dueno)));

        // Ya sin nada que falte: lo prende quien tiene el permiso de su pantalla. El cajero no edita el catálogo, así que desde Productos no.
        await using var piloto = Piloto();
        var c = await PrepararAsync(piloto.CreateClient());
        Assert.Equal(HttpStatusCode.Forbidden, (await PrenderAsync(c, c.Cajero)).StatusCode);
        var prendido = await Leer<InterruptorDto>(await PrenderAsync(c, c.Encargado));
        Assert.Equal((EstadoDelInterruptor.Prendido, "Encargado de prueba", false), (prendido.Estado, prendido.PorQuien, prendido.SinLeer));
        Assert.Equal(prendido.DesdeLocal!.Value.AddMinutes(15), prendido.SeApagaLocal);
        // Quien lo prendió está en esa pantalla.
        Assert.Equal([PantallaDelInterruptor.Productos], prendido.EnUso.Select(u => u.Pantalla));
        await using var db = servicio.Base();
        var renglon = await db.Bitacora.AsNoTracking().Where(b => b.UsuarioId == c.Encargado.UsuarioId && b.Detalle.StartsWith("Interruptor con eleventa · prendido"))
            .OrderByDescending(b => b.FechaUtc).FirstAsync();
        Assert.Equal((c.Id, PapeleriaPos.Nucleo.Control.AccionControlada.EditarCatalogo), (renglon.CajaId, renglon.Accion));
        Assert.Equal($"Interruptor con eleventa · prendido · en «Productos»; se apaga solo a las {TextosDelInterruptor.Hora(prendido.SeApagaLocal!.Value)}", renglon.Detalle);
        // Desde ahí cuenta el costo capturado a mano de lo que ya está en eleventa.
        Assert.NotNull(await db.Secuencias.AsNoTracking().SingleOrDefaultAsync(s => s.Nombre == CatalogoParaEleventa.Encendido));
    }

    [Fact]
    public async Task Si_eleventa_no_contesta_se_prende_con_aviso_y_si_no_se_pudo_leer_por_otra_cosa_no()
    {
        var noContesta = new LecturaParaPrenderDePrueba(ComoSeLeyo.NoContesto, "no contestó en 120 segundos");
        await using var piloto = Piloto(noContesta);
        var c = await PrepararAsync(piloto.CreateClient());

        // M7 (respuesta del dueño: «Prender con aviso»): se prende sin esa lectura, y la franja y el «!» lo dicen.
        var prendido = await Leer<InterruptorDto>(await PrenderAsync(c, c.Encargado, PantallaDelInterruptor.AgregarInventario));
        Assert.Equal((EstadoDelInterruptor.Prendido, true), (prendido.Estado, prendido.SinLeer));
        Assert.StartsWith("Prendido, pero eleventa no contesta: se prendió sin leerla.", TextosDelInterruptor.Franja(prendido));
        var aviso = (await c.Http.GetFromJsonAsync<List<AvisoDto>>($"api/sucursales/{c.Sucursal}/avisos?cajaId={c.Id}"))!
            .Single(a => a.Clave == InterruptorConEleventa.ClaveDelAviso);
        Assert.Equal(TextosDelInterruptor.TituloDelAviso, aviso.Titulo);
        Assert.StartsWith("Se prendió sin leer eleventa, que no contesta", aviso.Texto);

        // Por otra cosa (el puente detenido, un error de eleventa), no se prende.
        await using var otro = Piloto(new LecturaParaPrenderDePrueba(ComoSeLeyo.NoSePudo, "El puente con eleventa está detenido"));
        var c2 = await PrepararAsync(otro.CreateClient());
        Assert.Contains("No se prendió: El puente con eleventa está detenido", await RechazoAsync(await PrenderAsync(c2, c2.Encargado)));
        Assert.Equal(EstadoDelInterruptor.Apagado, (await ComoEstaAsync(c2)).Estado);
    }

    [Fact]
    public async Task Esc_mientras_lee_eleventa_no_lo_prende()
    {
        var lenta = new LecturaParaPrenderDePrueba { Soltar = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously) };
        await using var piloto = Piloto(lenta);
        var c = await PrepararAsync(piloto.CreateClient());

        // La caja corta la petición mientras se lee (Esc): no se prende.
        using var esc = new CancellationTokenSource();
        var prender = PrenderAsync(c, c.Encargado, ct: esc.Token);
        for (var vez = 0; vez < 100 && lenta.Lecturas == 0; vez++)
            await Task.Delay(50);
        Assert.Equal(1, lenta.Lecturas);
        await esc.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => prender);
        lenta.Soltar.SetResult();
        await Task.Delay(200);

        Assert.Equal(EstadoDelInterruptor.Apagado, (await ComoEstaAsync(c)).Estado);
    }

    [Fact]
    public async Task Apagar_ahora_con_otra_caja_capturando_pide_confirmarlo()
    {
        await using var piloto = Piloto();
        var c = await PrepararAsync(piloto.CreateClient());
        Guid otra;
        await using (var db = servicio.Base())
        {
            var caja2 = await db.Cajas.FirstOrDefaultAsync(x => x.Serie == "IE") ?? db.Cajas.Add(new PapeleriaPos.Nucleo.Turnos.Caja { SucursalId = c.Sucursal, Nombre = "Caja de prueba 2", Serie = "IE" }).Entity;
            await db.SaveChangesAsync();
            otra = caja2.Id;
        }
        await Leer<InterruptorDto>(await PrenderAsync(c, c.Encargado));
        await Leer<InterruptorDto>(await LatidoAsync(c.Http, otra, PantallaDelInterruptor.RecibirConFactura));

        // Otra caja está en una de sus pantallas: lo dice y pide confirmarlo (maqueta 9b).
        var enUso = await ApagarAsync(c, c.Encargado);
        Assert.Equal((HttpStatusCode.Conflict, TextosDelInterruptor.CodigoEnUso), (enUso.StatusCode, await CodigoAsync(enUso)));
        Assert.StartsWith("Caja de prueba 2 está capturando en «Recibir con factura». Si lo apagas, al guardar le dirá que se apagó",
            await RechazoAsync(await ApagarAsync(c, c.Encargado), HttpStatusCode.Conflict));
        Assert.Equal(EstadoDelInterruptor.Prendido, (await ComoEstaAsync(c)).Estado);

        // Confirmado, se apaga; su renglón dice quién. Lo apaga quien puede prenderlo: el cajero, por «Agregar inventario», también podría.
        var apagado = await Leer<InterruptorDto>(await ApagarAsync(c, c.Encargado, aunqueSeUse: true));
        Assert.NotEqual(EstadoDelInterruptor.Prendido, apagado.Estado);
        Assert.Equal((MotivoDeApagado.AMano, "Encargado de prueba"), (apagado.Apagado!.Motivo, apagado.Apagado.Quien));
        await using var lectura = servicio.Base();
        Assert.True(await lectura.Bitacora.AnyAsync(b => b.Detalle.StartsWith("Interruptor con eleventa · ") && b.Detalle.Contains(" · lo apagó Encargado de prueba")));
        // La otra caja se va de la pantalla: avisa al salir.
        Assert.Empty((await Leer<InterruptorDto>(await LatidoAsync(c.Http, otra, PantallaDelInterruptor.RecibirConFactura, salir: true))).EnUso
            .Where(u => u.CajaId == otra));
    }

    [Fact]
    public async Task Se_apaga_solo_tras_15_minutos_sin_guardar_o_5_despues_de_que_nadie_esta_en_sus_pantallas()
    {
        await using var propio = await ServicioDePrueba.CrearAsync();
        var reloj = RelojDePrueba.AlMediodia();
        await using var piloto = Piloto(propio.Fabrica, reloj: reloj);
        var c = await PrepararAsync(piloto.CreateClient());
        var interruptor = piloto.Services.GetRequiredService<InterruptorConEleventa>();
        await Leer<InterruptorDto>(await PrenderAsync(c, c.Encargado, PantallaDelInterruptor.AgregarInventario));

        // Con alguien en la pantalla: 15 minutos sin guardar. Cada guardado lo recorre (y la hora que se ve es la que aplica).
        reloj.Avanzar(TimeSpan.FromMinutes(10));
        await LatidoAsync(c.Http, c.Id, PantallaDelInterruptor.AgregarInventario);
        interruptor.Guardo();
        var recorrido = await ComoEstaAsync(c);
        Assert.Equal(HoraMexico.ALocal(reloj.AhoraUtc).AddMinutes(15), recorrido.SeApagaLocal);
        reloj.Avanzar(TimeSpan.FromMinutes(14));
        await LatidoAsync(c.Http, c.Id, PantallaDelInterruptor.AgregarInventario);
        await interruptor.RevisarAsync();
        Assert.Equal(EstadoDelInterruptor.Prendido, interruptor.Estado);
        reloj.Avanzar(TimeSpan.FromMinutes(1));
        await interruptor.RevisarAsync();
        var vencido = await ComoEstaAsync(c);
        Assert.Equal((EstadoDelInterruptor.Apagado, MotivoDeApagado.SinGuardar), (vencido.Estado, vencido.Apagado!.Motivo));
        Assert.Equal($"Ahora: apagado. Se apagó solo a las {TextosDelInterruptor.Hora(HoraMexico.ALocal(reloj.AhoraUtc))} (15 minutos sin guardar).",
            TextosDelInterruptor.Ahora(vencido));

        // Al salir de la pantalla, 5 minutos desde la salida.
        await Leer<InterruptorDto>(await PrenderAsync(c, c.Encargado, PantallaDelInterruptor.AgregarInventario));
        reloj.Avanzar(TimeSpan.FromMinutes(1));
        var salida = await Leer<InterruptorDto>(await LatidoAsync(c.Http, c.Id, PantallaDelInterruptor.AgregarInventario, salir: true));
        Assert.Equal(HoraMexico.ALocal(reloj.AhoraUtc).AddMinutes(5), salida.SeApagaLocal);
        reloj.Avanzar(TimeSpan.FromMinutes(4));
        await interruptor.RevisarAsync();
        Assert.Equal(EstadoDelInterruptor.Prendido, interruptor.Estado);
        reloj.Avanzar(TimeSpan.FromMinutes(1));
        await interruptor.RevisarAsync();
        Assert.Equal(MotivoDeApagado.SinNadie, (await ComoEstaAsync(c)).Apagado!.Motivo);

        // Una caja que desapareció sin avisar deja de contar 70 segundos después de su último latido; los 5 minutos, desde ahí.
        await Leer<InterruptorDto>(await PrenderAsync(c, c.Encargado, PantallaDelInterruptor.AgregarInventario));
        var ultimo = reloj.AhoraUtc;
        reloj.Avanzar(TimeSpan.FromSeconds(69));
        Assert.Single((await ComoEstaAsync(c)).EnUso);
        reloj.Avanzar(TimeSpan.FromSeconds(1));
        var sinNadie = await ComoEstaAsync(c);
        Assert.Empty(sinNadie.EnUso);
        Assert.Equal(HoraMexico.ALocal(ultimo).AddSeconds(70).AddMinutes(5), sinNadie.SeApagaLocal);
        reloj.Avanzar(TimeSpan.FromMinutes(5));
        await interruptor.RevisarAsync();
        Assert.Equal(EstadoDelInterruptor.Apagado, interruptor.Estado);
        await using var db = propio.Base();
        Assert.Equal(3, await db.Bitacora.CountAsync(b => b.Detalle.StartsWith("Interruptor con eleventa · apagado · ")));
    }

    [Fact]
    public async Task Al_arrancar_lo_que_sostiene_terminando_de_mandar_sale_de_la_bandeja_y_el_aviso_lo_dice()
    {
        await using var propio = await ServicioDePrueba.CrearAsync();
        Guid cambio, alta, baja;
        await using (var db = propio.Base())
        {
            var variantes = await db.Variantes.Where(v => db.Productos.Any(p => p.Id == v.ProductoId && p.Tipo == TipoProducto.Mercancia))
                .OrderBy(v => v.Id).Select(v => v.Id).Take(3).ToListAsync();
            (cambio, alta, baja) = (variantes[0], variantes[1], variantes[2]);
            // Lo que eleventa ya tiene: un cambio que espera (lo sostiene) y una baja que espera a que una caja de eleventa cobre (no).
            db.MapeosImportacion.AddRange(
                new MapeoImportacion { Origen = "eleventa", Entidad = nameof(Variante), IdOrigen = "801", IdNuevo = cambio },
                new MapeoImportacion { Origen = "eleventa", Entidad = nameof(Variante), IdOrigen = "803", IdNuevo = baja });
            var ahora = DateTime.UtcNow;
            db.EnviosAEleventa.AddRange(
                new EnvioAEleventa { Tipo = TipoEnvioEleventa.Producto, VarianteId = cambio, CreadoUtc = ahora },
                // Un alta sola (sin recepción que la espere) no lo sostiene, nazca cuando nazca (N2, respuesta 2 de la revisora).
                new EnvioAEleventa { Tipo = TipoEnvioEleventa.Producto, VarianteId = alta, CreadoUtc = ahora.AddTicks(1) },
                new EnvioAEleventa
                {
                    Tipo = TipoEnvioEleventa.Producto, VarianteId = baja, CreadoUtc = ahora.AddTicks(2), Intentos = 1,
                    Error = $"«Folder» está en la venta que la caja 4 de eleventa tiene en pantalla: {EnvioEleventa.EsperaQueCobren}",
                });
            await db.SaveChangesAsync();
        }
        await using var piloto = Piloto(propio.Fabrica);
        var c = await PrepararAsync(piloto.CreateClient());
        var interruptor = piloto.Services.GetRequiredService<InterruptorConEleventa>();
        await interruptor.RevisarAsync();

        // G2 b: con algo de lo que lo sostiene, arranca terminando de mandar, y solo cuenta eso.
        var arranco = await ComoEstaAsync(c);
        Assert.Equal((EstadoDelInterruptor.TerminandoDeMandar, 1), (arranco.Estado, arranco.Faltan));
        Assert.Equal("Terminando de mandar: falta 1 cambio por llegar a eleventa. Mientras, aquí no se captura.", TextosDelInterruptor.Franja(arranco));
        // El «!» se calcula al pedirlo (G2 d): con lo que de verdad falta.
        var aviso = (await c.Http.GetFromJsonAsync<List<AvisoDto>>($"api/sucursales/{c.Sucursal}/avisos?cajaId={c.Id}"))!
            .Single(a => a.Clave == InterruptorConEleventa.ClaveDelAviso);
        Assert.Equal("Terminando de mandar: falta 1 cambio por llegar.", aviso.Texto);
        await using (var db = propio.Base())
        {
            Assert.Single(await db.Bitacora.AsNoTracking().Select(b => b.Detalle).ToListAsync(),
                d => d == "Interruptor con eleventa · terminando de mandar · se reinició el servicio; falta 1 cambio por llegar a eleventa");
            // Ya llegó: se apaga, con su renglón, y el «!» se va.
            (await db.EnviosAEleventa.SingleAsync(e => e.VarianteId == cambio)).Estado = EstadoEnvioEleventa.Enviada;
            await db.SaveChangesAsync();
        }
        await interruptor.RevisarAsync();
        Assert.Equal(EstadoDelInterruptor.Apagado, interruptor.Estado);
        Assert.DoesNotContain((await c.Http.GetFromJsonAsync<List<AvisoDto>>($"api/sucursales/{c.Sucursal}/avisos?cajaId={c.Id}"))!,
            a => a.Clave == InterruptorConEleventa.ClaveDelAviso);
        await using var lectura = propio.Base();
        Assert.True(await lectura.Bitacora.AnyAsync(b => b.Detalle == "Interruptor con eleventa · apagado · terminó de mandar a eleventa lo que se guardó con él prendido"));
    }

    [Fact]
    public async Task Prendido_el_aviso_dice_a_que_hora_se_apaga_en_todas_las_cajas()
    {
        await using var piloto = Piloto();
        var c = await PrepararAsync(piloto.CreateClient());
        var prendido = await Leer<InterruptorDto>(await PrenderAsync(c, c.Encargado, PantallaDelInterruptor.ComprasYNotas));

        var aviso = (await c.Http.GetFromJsonAsync<List<AvisoDto>>($"api/sucursales/{c.Sucursal}/avisos"))!.Single(a => a.Clave == InterruptorConEleventa.ClaveDelAviso);

        Assert.Equal((TextosDelInterruptor.TituloDelAviso, $"Se apaga solo a las {TextosDelInterruptor.Hora(prendido.SeApagaLocal!.Value)}.", NivelAviso.Atencion),
            (aviso.Titulo, aviso.Texto, aviso.Nivel));
        Assert.Equal(PapeleriaPos.Nucleo.Avisos.ModulosDeAvisos.Eleventa.Nombre, aviso.ModuloNombre);
    }
}
