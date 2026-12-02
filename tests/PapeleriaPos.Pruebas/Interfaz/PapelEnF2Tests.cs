using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PapeleriaPos.Datos;
using PapeleriaPos.Impresiones.Contratos;
using PapeleriaPos.Impresiones.Medicion;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Interfaz.Componentes;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Pruebas.Servicio;

namespace PapeleriaPos.Pruebas.Interfaz;

/// <summary>
/// El papel de cada impresión en F2 (el dueño, 2026-11-29: «si detectó cartulina pero no fue así, rápidamente elijo el papel correcto»; 2026-11-30:
/// del inventario): P en la tarjeta (o su botón «Papel») abre los papeles del inventario, Enter lo cambia con la tinta medida; Esc regresa.
/// </summary>
public sealed class PapelEnF2Tests(ServicioConVariasImpresoras servicio) : IClassFixture<ServicioConVariasImpresoras>
{
    /// <summary>
    /// P en la tarjeta: los papeles del inventario (el dueño, 2026-11-30: «debería poder seleccionarse un papel del inventario»). Enter lo
    /// cambia: la tinta medida no cambia (ni el tipo del driver); el papel se cobra a su precio por hoja y la tarjeta dice cuál es.
    /// </summary>
    [Fact]
    public async Task Con_P_se_elige_un_papel_del_inventario_y_la_tinta_no_cambia()
    {
        var (http, caja, _, dueno) = await ApiDeImpresoras.AbrirAsync(servicio.Fabrica);
        await using var servicios = CajaConVariasImpresoras.Servicios(servicio, caja);
        var cliente = servicios.GetRequiredService<ClienteCaja>();
        // Una opalina en el departamento de papel de la prueba, a $1.50 la hoja.
        var papeles = await cliente.PapelesDelInventarioAsync();
        var dePapel = (await cliente.OpcionesCatalogoAsync()).Departamentos.First(d => papeles.Departamentos.Contains(d.Nombre));
        await cliente.GuardarProductoAsync(new SolicitudGuardarProducto(dueno.UsuarioId, caja.SucursalId,
            new FichaProductoDto(null, "Opalina F2 de prueba", dePapel.Id, null, PapeleriaPos.Nucleo.Catalogo.TipoProducto.Mercancia,
                PapeleriaPos.Nucleo.Catalogo.Impuesto.Iva16, null, true, false,
                [new VarianteFichaDto(null, "", PapeleriaPos.Nucleo.Catalogo.UnidadBase.Pieza, true, [new PresentacionFichaDto(null, "Hoja", 1000, true, [])],
                    [new PrecioFichaDto(null, 1000, 150)])])));
        var opalina = (await cliente.PapelesDelInventarioAsync()).Variantes.Single(v => v.Nombre == "Opalina F2 de prueba");

        var trabajo = ApiDeImpresoras.Trabajo(caja, "Invitaciones.pdf", 3, DateTime.UtcNow, null);
        await ApiDeImpresoras.Leer<object>(await http.PostAsJsonAsync("api/impresiones", trabajo));
        // El dueño: ve los costos, así que su ficha pide el desglose (y lo vuelve a pedir al cambiar el papel).
        var sesion = await cliente.EntrarAsync("dueno", "3333");
        await using var p = new PantallaSinNavegador(servicios);
        await p.AbrirAsync<ImpresionesPorCobrar>(new() { [nameof(ImpresionesPorCobrar.Caja)] = caja, [nameof(ImpresionesPorCobrar.Sesion)] = sesion });
        var tarjeta = $"imp-m{trabajo.Id:N}";
        await p.EsperarElementoAsync(tarjeta);
        async Task<ImpresionPorCobrarDto> Leida() => (await cliente.ImpresionesPorCobrarAsync(caja.SucursalId, sesion.UsuarioId)).Single(t => t.Id == trabajo.Id);
        var antes = await Leida();
        TrabajoImpresionDeLaBase? Base(Guid id)
        {
            using var db = servicio.Base();
            return db.Set<PapeleriaPos.Impresiones.TrabajoImpresion>().AsNoTracking().Where(t => t.Id == id)
                .Select(t => new TrabajoImpresionDeLaBase(t.CostoTintaCentavos, t.TipoPapel, t.PapelVarianteId)).Single();
        }
        var tintaAntes = Base(trabajo.Id)!.Tinta;

        // P: la lista del inventario. Esc regresa sin cambiar nada.
        await p.TeclaAsync(tarjeta, "p");
        var lista = await p.EsperarElementoAsync("imp-papel-elegir");
        Assert.True(lista.Atributos.ContainsKey("data-solo-flechas"));
        Assert.Contains("Opalina F2 de prueba · $1.50 la hoja", PantallaSinNavegador.Limpio(lista.Texto));
        await p.TeclaAsync("imp-papel-elegir", "Escape");
        await p.EsperarElementoAsync(tarjeta);
        Assert.Equal(antes.PrecioCentavos, (await Leida()).PrecioCentavos);

        // Otra vez, la opalina, con su desglose abierto (revisión del PR #311: se quedaba en «Cargando el desglose…»): Enter la cambia.
        await p.TeclaAsync(tarjeta, "ArrowRight");
        var ficha = $"imp-por-hoja-m{trabajo.Id:N}";
        await CajaConVariasImpresoras.EsperarAsync(async () => PantallaSinNavegador.Limpio((await p.PorIdAsync(ficha)).Texto).Contains("Papel normal"),
            "el desglose con el papel de antes");
        await p.TeclaAsync(tarjeta, "P");
        lista = await p.EsperarElementoAsync("imp-papel-elegir");
        await p.DispararAsync(lista, "onchange", new ChangeEventArgs { Value = opalina.Id.ToString() });
        await p.TeclaAsync("imp-papel-elegir", "Enter");
        await CajaConVariasImpresoras.EsperarAsync(async () => (await Leida()).PapelProducto == "Opalina F2 de prueba", "el papel cambiado");
        var despues = Base(trabajo.Id)!;
        Assert.Equal((tintaAntes, antes.TipoPapel, (Guid?)opalina.Id), (despues.Tinta, despues.TipoPapel, despues.PapelVarianteId));
        await p.EsperarAsync(t => t.Contains("Opalina F2 de prueba"), "el papel en la tarjeta");
        // La ficha abierta pide el desglose nuevo: con la opalina y el precio nuevo.
        var conOpalina = await Leida();
        await CajaConVariasImpresoras.EsperarAsync(async () => PantallaSinNavegador.Limpio((await p.PorIdAsync(ficha)).Texto) is var texto
            && texto.Contains("Opalina F2 de prueba") && texto.Contains(Formato.Dinero(conOpalina.PrecioCentavos)) && !texto.Contains("Cargando"),
            "el desglose con la opalina");
        await p.TeclaAsync(tarjeta, "ArrowLeft");

        // Y de regreso al papel de la Configuración (revisión del PR #258: no se podía): con su precio de antes.
        await p.TeclaAsync(tarjeta, "P");
        await p.OprimirAsync(await p.EsperarElementoAsync("imp-papel-configuracion"));
        await CajaConVariasImpresoras.EsperarAsync(async () => (await Leida()) is { PapelProducto: null } t && t.PrecioCentavos == antes.PrecioCentavos,
            "el papel de la Configuración");
        Assert.Null(Base(trabajo.Id)!.PapelVarianteId);
        Assert.Empty(p.Errores);
    }

    private sealed record TrabajoImpresionDeLaBase(long Tinta, string TipoPapel, Guid? PapelVarianteId);

    /// <summary>
    /// Su precio por hoja (el dueño, 2026-11-29: «al lateral, similar a como ahora puedes ver variantes de productos con flecha al lado»): → en la
    /// tarjeta desliza su desglose sobre toda la tarjeta (2026-12-02) y ← la regresa; la flecha de la tarjeta hace lo mismo. Sin «Ver costos,
    /// utilidad y margen», el desglose dice con qué salió pero no su costo.
    /// </summary>
    [Fact]
    public async Task Con_la_flecha_se_ve_su_precio_por_hoja()
    {
        var (http, caja, _, _) = await ApiDeImpresoras.AbrirAsync(servicio.Fabrica);
        var trabajo = ApiDeImpresoras.Trabajo(caja, "Constancia de prueba.pdf", 3, DateTime.UtcNow, null);
        await ApiDeImpresoras.Leer<object>(await http.PostAsJsonAsync("api/impresiones", trabajo));
        await using var servicios = CajaConVariasImpresoras.Servicios(servicio, caja);
        var cliente = servicios.GetRequiredService<ClienteCaja>();
        var sesion = await cliente.EntrarAsync("cajero", "1111");
        await using var p = new PantallaSinNavegador(servicios);
        await p.AbrirAsync<ImpresionesPorCobrar>(new() { [nameof(ImpresionesPorCobrar.Caja)] = caja, [nameof(ImpresionesPorCobrar.Sesion)] = sesion });
        var tarjeta = $"imp-m{trabajo.Id:N}";
        await p.EsperarElementoAsync(tarjeta);
        var leida = (await cliente.ImpresionesPorCobrarAsync(caja.SucursalId, sesion.UsuarioId)).Single(t => t.Id == trabajo.Id);
        Assert.Equal(3, leida.Hojas);

        await p.TeclaAsync(tarjeta, "ArrowRight");
        var desglose = await p.EsperarElementoAsync($"imp-por-hoja-m{trabajo.Id:N}");
        Assert.Contains($"{Formato.Dinero(leida.PrecioCentavos / 3)} por hoja (3 hojas)", PantallaSinNavegador.Limpio(desglose.Texto));
        Assert.Equal("false", (await p.PorIdAsync(tarjeta)).Atributos["aria-checked"]);
        // La ficha cubre la tarjeta (caja.css esconde lo demás con «desglosada»).
        Assert.Contains("desglosada", (await p.PorIdAsync(tarjeta)).Clase);
        // Sin «Ver costos, utilidad y margen», solo lo que se cobra (el dueño, 2026-12-02): su precio y por hoja; ni se pide el desglose.
        var sinCosto = PantallaSinNavegador.Limpio((await p.PorIdAsync($"imp-por-hoja-m{trabajo.Id:N}")).Texto);
        Assert.Contains(Formato.Dinero(leida.PrecioCentavos), sinCosto);
        Assert.DoesNotContain("Calidad", sinCosto);
        Assert.DoesNotContain("Cobertura", sinCosto);
        Assert.DoesNotContain("Cargando", sinCosto);
        Assert.DoesNotContain("Tinta negra", sinCosto);
        Assert.DoesNotContain("Ganancia", sinCosto);
        await p.TeclaAsync(tarjeta, "ArrowLeft");
        await CajaConVariasImpresoras.EsperarAsync(async () => (await p.LeerAsync()).Elementos.All(e => e.Id != $"imp-por-hoja-m{trabajo.Id:N}"),
            "que se cierre");
        // Con la ficha abierta, Espacio sigue eligiéndola (y su precio está en la ficha, revisión del PR #311).
        await p.TeclaAsync(tarjeta, "ArrowRight");
        await p.EsperarElementoAsync($"imp-por-hoja-m{trabajo.Id:N}");
        Assert.Contains(Formato.Dinero(leida.PrecioCentavos), PantallaSinNavegador.Limpio((await p.PorIdAsync($"imp-por-hoja-m{trabajo.Id:N}")).Texto));
        await p.TeclaAsync(tarjeta, " ");
        await CajaConVariasImpresoras.EsperarAsync(async () => (await p.PorIdAsync(tarjeta)).Atributos["aria-checked"]?.ToString() == "true", "elegida");
        await p.TeclaAsync(tarjeta, " ");
        await p.TeclaAsync(tarjeta, "ArrowLeft");
        // Y la tarjeta regresa deslizándose.
        Assert.Contains("volvio", (await p.PorIdAsync(tarjeta)).Clase);
        Assert.DoesNotContain("desglosada", (await p.PorIdAsync(tarjeta)).Clase);
        // La flecha de la tarjeta, con el mouse.
        await p.OprimirAsync(await p.PorIdAsync($"imp-desglose-m{trabajo.Id:N}"));
        await p.EsperarElementoAsync($"imp-por-hoja-m{trabajo.Id:N}");
        Assert.Empty(p.Errores);
    }

    /// <summary>
    /// El desglose como el de Control Print (el dueño, 2026-12-02): quien ve los costos ve cada tinta, el papel, la caja de mantenimiento, la luz,
    /// la depreciación, el costo, la ganancia y el precio. Cada grupo suma lo guardado de la impresión, y el costo y el precio son los suyos.
    /// </summary>
    [Fact]
    public async Task El_desglose_de_una_impresion_es_el_de_Control_Print()
    {
        var (http, caja, cajero, dueno) = await ApiDeImpresoras.AbrirAsync(servicio.Fabrica);
        var trabajo = ApiDeImpresoras.Trabajo(caja, "Desglose de prueba.pdf", 4, DateTime.UtcNow, null);
        await ApiDeImpresoras.Leer<object>(await http.PostAsJsonAsync("api/impresiones", trabajo));

        // Por la API: el cajero, sin el costo.
        var delCajero = await ApiDeImpresoras.Leer<DesgloseImpresionDto>(await http.GetAsync($"api/impresiones/{trabajo.Id}/desglose?usuarioId={cajero.UsuarioId}"));
        Assert.Equal("Calidad normal · Papel normal · Carta · 4 hojas", delCajero.Ajustes);
        Assert.Empty(delCajero.Costo);
        var delDueno = await ApiDeImpresoras.Leer<DesgloseImpresionDto>(await http.GetAsync($"api/impresiones/{trabajo.Id}/desglose?usuarioId={dueno.UsuarioId}"));
        var leida = (await ApiDeImpresoras.Leer<List<ImpresionPorCobrarDto>>(await http.GetAsync(
            $"api/sucursales/{caja.SucursalId}/impresiones/por-cobrar?usuarioId={dueno.UsuarioId}"))).Single(t => t.Id == trabajo.Id);
        var costo = leida.Costo!;
        decimal Suma(params string[] nombres) => delDueno.Costo.Where(r => nombres.Contains(r.Nombre)).Sum(r => r.Pesos);
        // En blanco y negro, solo la negra.
        Assert.DoesNotContain(delDueno.Costo, r => r.Nombre == "Tinta cian");
        // Cada grupo es lo guardado; el que sea mayor puede llevar el centavo que les falte para el costo (revisión del PR #311).
        Assert.InRange(Suma("Tinta negra") - costo.TintaCentavos / 100m, -0.01m, 0.01m);
        Assert.InRange(Suma("Papel") - costo.PapelCentavos / 100m, -0.01m, 0.01m);
        Assert.Equal(costo.TotalCentavos / 100m, delDueno.Costo.TakeWhile(r => r.Nombre != "Costo").Sum(r => r.Pesos));
        Assert.Equal("4 hojas carta", delDueno.Costo.Single(r => r.Nombre == "Papel").Detalle);
        Assert.InRange(Suma("Caja de mantenimiento", "Luz", "Extras", "Depreciación de la impresora") - costo.OtrosCentavos / 100m, -0.01m, 0.01m);
        Assert.Contains(delDueno.Costo, r => r.Nombre == "Caja de mantenimiento" && r.Detalle == "4 caras");
        Assert.Equal(costo.TotalCentavos / 100m, delDueno.Costo.Single(r => r.Nombre == "Costo" && r.Resaltado).Pesos);
        Assert.Equal((leida.PrecioCentavos - costo.TotalCentavos) / 100m, delDueno.Costo.Single(r => r.Nombre == "Ganancia").Pesos);
        Assert.Equal(leida.PrecioCentavos / 100m, delDueno.Costo.Single(r => r.Nombre == "Precio" && r.Resaltado).Pesos);
        Assert.Equal(["Tinta negra", "Papel", "Caja de mantenimiento"], delDueno.Costo.Select(r => r.Nombre).Take(3));
        Assert.Equal(["Costo", "Ganancia", "Precio"], delDueno.Costo.Select(r => r.Nombre).TakeLast(3));
        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync($"api/impresiones/{Guid.NewGuid()}/desglose?usuarioId={dueno.UsuarioId}")).StatusCode);

        // En F2, el dueño la ve en la ficha.
        await using var servicios = CajaConVariasImpresoras.Servicios(servicio, caja);
        var cliente = servicios.GetRequiredService<ClienteCaja>();
        var sesion = await cliente.EntrarAsync("dueno", "3333");
        await using var p = new PantallaSinNavegador(servicios);
        await p.AbrirAsync<ImpresionesPorCobrar>(new() { [nameof(ImpresionesPorCobrar.Caja)] = caja, [nameof(ImpresionesPorCobrar.Sesion)] = sesion });
        var tarjeta = $"imp-m{trabajo.Id:N}";
        await p.EsperarElementoAsync(tarjeta);
        await p.TeclaAsync(tarjeta, "ArrowRight");
        await CajaConVariasImpresoras.EsperarAsync(async () => PantallaSinNavegador.Limpio((await p.PorIdAsync($"imp-por-hoja-m{trabajo.Id:N}")).Texto)
            .Contains("Ganancia"), "que llegue el desglose con su costo");
        var ficha = PantallaSinNavegador.Limpio((await p.PorIdAsync($"imp-por-hoja-m{trabajo.Id:N}")).Texto);
        Assert.Contains("Tinta negra", ficha);
        Assert.Contains("Caja de mantenimiento", ficha);
        Assert.Contains(Formato.Dinero(costo.TotalCentavos), ficha);
        Assert.Contains("Desglose de prueba", ficha);
        Assert.Empty(p.Errores);
    }

    /// <summary>
    /// El desglose en los casos de la revisión del PR #311: a color, cada tinta y que los renglones sumen el costo exacto; con el precio
    /// cambiado a mano, la ganancia sin su margen; con un detalle que no se lee (como las del contador), los tres grupos.
    /// </summary>
    [Fact]
    public async Task El_desglose_a_color_cambiado_a_mano_y_sin_detalle()
    {
        var (http, caja, _, dueno) = await ApiDeImpresoras.AbrirAsync(servicio.Fabrica);
        var base0 = ApiDeImpresoras.Trabajo(caja, "Folleto a color.pdf", 3, DateTime.UtcNow, null);
        var color = base0 with
        {
            Ajustes = base0.Ajustes with { Color = true },
            Paginas = [.. Enumerable.Range(0, 3).Select(_ => new CoberturaPaginaDto(0.12, 0.09, 0.07, 0.05, 0.02, 93.5, true))],
        };
        await ApiDeImpresoras.Leer<object>(await http.PostAsJsonAsync("api/impresiones", color));
        async Task<DesgloseImpresionDto> Desglose(Guid id) =>
            await ApiDeImpresoras.Leer<DesgloseImpresionDto>(await http.GetAsync($"api/impresiones/{id}/desglose?usuarioId={dueno.UsuarioId}"));
        var d = await Desglose(color.Id);
        Assert.Equal(["Tinta cian", "Tinta magenta", "Tinta amarilla", "Tinta negra"],
            d.Costo.Select(r => r.Nombre).Where(n => n.StartsWith("Tinta", StringComparison.Ordinal)));
        var costo = d.Costo.Single(r => r.Nombre == "Costo").Pesos;
        Assert.Equal(costo, d.Costo.TakeWhile(r => r.Nombre != "Costo").Sum(r => r.Pesos));
        Assert.All(d.Costo, r => Assert.Equal(r.Pesos, Math.Round(r.Pesos, 2)));
        // Lo de menos de un centavo no sale (seguimiento del #311: «$0.00»).
        Assert.DoesNotContain(d.Costo, r => r.Pesos == 0 && r.Nombre is not ("Papel" or "Ganancia" or "Precio" or "Costo"));
        Assert.True(d.ConCostosDeHoy);
        Assert.NotEqual("", d.Costo.Single(r => r.Nombre == "Ganancia").Detalle);

        // Cambiado a mano (el dueño puede sin autorización): la ganancia, sin su margen.
        await ApiDeImpresoras.Leer<object>(await http.PostAsJsonAsync($"api/sucursales/{caja.SucursalId}/impresiones/precio",
            new SolicitudPrecioImpresiones(dueno.UsuarioId, [color.Id], 4200, "de prueba", null, caja.Id)));
        d = await Desglose(color.Id);
        Assert.Equal(("cambiado a mano", 42m), d.Costo.Single(r => r.Nombre == "Precio") is var precio ? (precio.Detalle, precio.Pesos) : default);
        Assert.Equal("", d.Costo.Single(r => r.Nombre == "Ganancia").Detalle);

        // Sin detalle que se lea: los grupos, con lo guardado.
        var sinDetalle = ApiDeImpresoras.Trabajo(caja, "Sin detalle.pdf", 2, DateTime.UtcNow, null);
        await ApiDeImpresoras.Leer<object>(await http.PostAsJsonAsync("api/impresiones", sinDetalle));
        using (var db = servicio.Base())
        {
            var t = db.Set<PapeleriaPos.Impresiones.TrabajoImpresion>().Single(x => x.Id == sinDetalle.Id);
            t.DetalleJson = "{roto";
            db.SaveChanges();
        }
        d = await Desglose(sinDetalle.Id);
        Assert.False(d.ConCostosDeHoy);
        Assert.Equal(["Tinta", "Papel", "Lo demás (mantenimiento, luz, depreciación)", "Costo", "Ganancia", "Precio"], d.Costo.Select(r => r.Nombre));
        Assert.Equal(d.Costo.Single(r => r.Nombre == "Costo").Pesos, d.Costo.Take(3).Sum(r => r.Pesos));
    }

    /// <summary>
    /// Seguimiento del #311: con la ficha abierta, Enter agrega la tarjeta al ticket como siempre; y una impresión marcada como servicio dice
    /// en su precio «su parte del servicio», con la ganancia sin su margen.
    /// </summary>
    [Fact]
    public async Task Con_la_ficha_abierta_Enter_la_agrega_y_el_servicio_se_dice()
    {
        var (http, caja, _, dueno) = await ApiDeImpresoras.AbrirAsync(servicio.Fabrica);
        var trabajo = ApiDeImpresoras.Trabajo(caja, "Acta de prueba.pdf", 1, DateTime.UtcNow, null);
        await ApiDeImpresoras.Leer<object>(await http.PostAsJsonAsync("api/impresiones", trabajo));
        await using var servicios = CajaConVariasImpresoras.Servicios(servicio, caja);
        var cliente = servicios.GetRequiredService<ClienteCaja>();
        var sesion = await cliente.EntrarAsync("dueno", "3333");
        ImpresionesPorCobrar.Elegidas? agregadas = null;
        await using var p = new PantallaSinNavegador(servicios);
        await p.AbrirAsync<ImpresionesPorCobrar>(new()
        {
            [nameof(ImpresionesPorCobrar.Caja)] = caja, [nameof(ImpresionesPorCobrar.Sesion)] = sesion,
            [nameof(ImpresionesPorCobrar.AlAgregar)] = EventCallback.Factory.Create<ImpresionesPorCobrar.Elegidas>(this, e => agregadas = e),
        });
        var tarjeta = $"imp-m{trabajo.Id:N}";
        await p.EsperarElementoAsync(tarjeta);
        await p.TeclaAsync(tarjeta, "ArrowRight");
        await CajaConVariasImpresoras.EsperarAsync(async () => PantallaSinNavegador.Limpio((await p.PorIdAsync($"imp-por-hoja-m{trabajo.Id:N}")).Texto)
            .Contains("Ganancia"), "el desglose");
        await p.TeclaAsync(tarjeta, "Enter");
        await CajaConVariasImpresoras.EsperarAsync(() => Task.FromResult(agregadas is not null), "que la agregue");
        Assert.Equal([trabajo.Id], agregadas!.DelModulo.Select(i => i.Id));
        Assert.Empty(p.Errores);

        // Marcada como servicio (lo que se cobró, $50): su precio es su parte del servicio.
        await ApiDeImpresoras.Leer<object>(await http.PostAsJsonAsync($"api/sucursales/{caja.SucursalId}/impresiones/servicio",
            new SolicitudServicioImpresion(dueno.UsuarioId, [trabajo.Id], "otro", "de prueba", 5000)));
        var d = await ApiDeImpresoras.Leer<DesgloseImpresionDto>(await http.GetAsync($"api/impresiones/{trabajo.Id}/desglose?usuarioId={dueno.UsuarioId}"));
        Assert.Equal(("su parte del servicio", 50m), d.Costo.Single(r => r.Nombre == "Precio") is var precio ? (precio.Detalle, precio.Pesos) : default);
        Assert.Equal("", d.Costo.Single(r => r.Nombre == "Ganancia").Detalle);
    }
}
