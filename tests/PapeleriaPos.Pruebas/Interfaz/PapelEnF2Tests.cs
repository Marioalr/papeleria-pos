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
    /// tarjeta lo despliega abajo (el total entre sus hojas) y ← lo cierra; la flecha de la tarjeta hace lo mismo.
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
        await p.TeclaAsync(tarjeta, "ArrowLeft");
        await CajaConVariasImpresoras.EsperarAsync(async () => (await p.LeerAsync()).Elementos.All(e => e.Id != $"imp-por-hoja-m{trabajo.Id:N}"),
            "que se cierre");
        // La flecha de la tarjeta, con el mouse.
        await p.OprimirAsync(await p.PorIdAsync($"imp-desglose-m{trabajo.Id:N}"));
        await p.EsperarElementoAsync($"imp-por-hoja-m{trabajo.Id:N}");
        Assert.Empty(p.Errores);
    }
}
