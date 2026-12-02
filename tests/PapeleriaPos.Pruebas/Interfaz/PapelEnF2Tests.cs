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
        var sesion = await cliente.EntrarAsync("cajero", "1111");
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

        // Otra vez, la opalina: Enter la cambia.
        await p.TeclaAsync(tarjeta, "P");
        lista = await p.EsperarElementoAsync("imp-papel-elegir");
        await p.DispararAsync(lista, "onchange", new ChangeEventArgs { Value = opalina.Id.ToString() });
        await p.TeclaAsync("imp-papel-elegir", "Enter");
        await CajaConVariasImpresoras.EsperarAsync(async () => (await Leida()).PapelProducto == "Opalina F2 de prueba", "el papel cambiado");
        var despues = Base(trabajo.Id)!;
        Assert.Equal((tintaAntes, antes.TipoPapel, (Guid?)opalina.Id), (despues.Tinta, despues.TipoPapel, despues.PapelVarianteId));
        await p.EsperarAsync(t => t.Contains("Opalina F2 de prueba"), "el papel en la tarjeta");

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
        await CajaConVariasImpresoras.EsperarAsync(async () => PantallaSinNavegador.Limpio((await p.PorIdAsync($"imp-por-hoja-m{trabajo.Id:N}")).Texto)
            .Contains("Cobertura medida página por página"), "que llegue el desglose");
        var sinCosto = PantallaSinNavegador.Limpio((await p.PorIdAsync($"imp-por-hoja-m{trabajo.Id:N}")).Texto);
        Assert.Contains("Calidad normal", sinCosto);
        Assert.DoesNotContain("Tinta negra", sinCosto);
        Assert.DoesNotContain("Ganancia", sinCosto);
        await p.TeclaAsync(tarjeta, "ArrowLeft");
        await CajaConVariasImpresoras.EsperarAsync(async () => (await p.LeerAsync()).Elementos.All(e => e.Id != $"imp-por-hoja-m{trabajo.Id:N}"),
            "que se cierre");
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
        Assert.Equal(costo.TintaCentavos / 100m, Suma("Tinta negra"));
        Assert.Equal(costo.PapelCentavos / 100m, Suma("Papel"));
        Assert.Equal("4 hojas carta", delDueno.Costo.Single(r => r.Nombre == "Papel").Detalle);
        Assert.Equal(costo.OtrosCentavos / 100m, Math.Round(Suma("Caja de mantenimiento", "Luz", "Extras", "Depreciación de la impresora"), 6));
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
}
