using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using PapeleriaPos.Datos;
using PapeleriaPos.Impresiones.Contratos;
using PapeleriaPos.Impresiones.Servicio;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Interfaz.Componentes;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Pruebas.Servicio;

namespace PapeleriaPos.Pruebas.Interfaz;

/// <summary>
/// P en F2 sin departamento de papel (el dueño, 2026-12-02: «limitar la tecla P cuando la sucursal no tiene departamento de papel»): antes buscaba
/// en todo el catálogo; ahora solo ofrece los papeles de la Configuración que tienen su producto del inventario. Sin ninguno, lo dice y el cursor
/// queda en «Volver». El servicio rechaza otro producto aunque llegue por la API. Con su propio servicio: aquí se apagan los departamentos de papel.
/// </summary>
public sealed class PapelSinDepartamentoEnF2Tests(ServicioConVariasImpresoras servicio) : IClassFixture<ServicioConVariasImpresoras>
{
    [Fact]
    public async Task Sin_departamento_de_papel_P_solo_ofrece_los_papeles_de_la_Configuracion_con_el_teclado()
    {
        var (http, caja, _, dueno) = await ApiDeImpresoras.AbrirAsync(servicio.Fabrica);
        await using var servicios = CajaConVariasImpresoras.Servicios(servicio, caja);
        var cliente = servicios.GetRequiredService<ClienteCaja>();
        // Sin departamentos de papel: se apagan los de la prueba.
        await using (var db = servicio.Base())
        {
            foreach (var d in db.Departamentos.Where(d => d.Activo).AsEnumerable().Where(d => RegistroCatalogo.EsDePapel(d.Nombre)))
                d.Activo = false;
            await db.SaveChangesAsync();
        }
        Assert.Empty((await cliente.PapelesDelInventarioAsync()).Departamentos);
        // Dos productos de otro departamento: una opalina (será el producto de un papel de la Configuración) y una pluma (nunca).
        var otro = (await cliente.OpcionesCatalogoAsync()).Departamentos.First(d => !RegistroCatalogo.EsDePapel(d.Nombre));
        async Task<Guid> ProductoAsync(string nombre, long precio)
        {
            var ficha = await cliente.GuardarProductoAsync(new SolicitudGuardarProducto(dueno.UsuarioId, caja.SucursalId,
                new FichaProductoDto(null, nombre, otro.Id, null, PapeleriaPos.Nucleo.Catalogo.TipoProducto.Mercancia,
                    PapeleriaPos.Nucleo.Catalogo.Impuesto.Iva16, null, true, false,
                    [new VarianteFichaDto(null, "", PapeleriaPos.Nucleo.Catalogo.UnidadBase.Pieza, true,
                        [new PresentacionFichaDto(null, "Hoja", 1000, true, [])], [new PrecioFichaDto(null, 1000, precio)])])));
            return ficha.Variantes.Single().Id!.Value;
        }
        var opalina = await ProductoAsync("Opalina sin departamento", 150);
        var pluma = await ProductoAsync("Pluma que no es papel", 900);

        var trabajo = ApiDeImpresoras.Trabajo(caja, "Tarjetas.pdf", 2, DateTime.UtcNow, null);
        await ApiDeImpresoras.Leer<object>(await http.PostAsJsonAsync("api/impresiones", trabajo));
        var sesion = await cliente.EntrarAsync("cajero", "1111");
        var pagina = servicios.GetRequiredService<Microsoft.JSInterop.IJSRuntime>() as PaginaQueContesta;
        await using var p = new PantallaSinNavegador(servicios);
        await p.AbrirAsync<ImpresionesPorCobrar>(new() { [nameof(ImpresionesPorCobrar.Caja)] = caja, [nameof(ImpresionesPorCobrar.Sesion)] = sesion });
        var tarjeta = $"imp-m{trabajo.Id:N}";
        await p.EsperarElementoAsync(tarjeta);

        // Ningún papel de la Configuración tiene producto: P lo dice (no busca en el catálogo), el cursor va a «Volver» y Esc regresa.
        await p.TeclaAsync(tarjeta, "p");
        var ninguno = await p.EsperarElementoAsync("imp-papel-ninguno");
        Assert.Equal(ImpresionesPorCobrar.SinPapelesDeLaConfiguracion, PantallaSinNavegador.Limpio(ninguno.Texto));
        var (_, elementos) = await p.LeerAsync();
        Assert.DoesNotContain(elementos, e => e.Id is "imp-papel-buscar" or "imp-papel-elegir" or "imp-papel-guardar");
        if (pagina is not null)
            await CajaConVariasImpresoras.EsperarAsync(() => Task.FromResult(pagina.Llamadas.Any(l => l.Funcion == "enfocar"
                && Equals(l.Argumentos?[0], "#imp-papel-volver"))), "el cursor en «Volver»");
        await p.TeclaAsync("imp-papel-volver", "Escape");
        await p.EsperarElementoAsync(tarjeta);
        await CajaConVariasImpresoras.EsperarAsync(async () => (await p.LeerAsync()).Elementos.All(e => e.Id != "imp-papel-ninguno"), "que regrese");

        // Por la API tampoco: la pluma no es un papel de la Configuración.
        var negado = await http.PostAsJsonAsync($"api/impresiones/{trabajo.Id}/papel", new SolicitudPapelImpresion(sesion.UsuarioId, pluma));
        Assert.Equal(HttpStatusCode.BadRequest, negado.StatusCode);
        Assert.Contains(ApiImpresiones.SinDepartamentoDePapel, await negado.Content.ReadAsStringAsync());

        // El dueño le pone la opalina a un papel de la Configuración: P solo la ofrece a ella, con flechas, y Enter la elige.
        var costos = (await cliente.CostosImpresionAsync(caja.SucursalId, dueno.UsuarioId))!.Costos;
        await cliente.GuardarCostosImpresionAsync(caja.SucursalId, new SolicitudCostosImpresion(dueno.UsuarioId,
            costos with { Papeles = [costos.Papeles[0] with { VarianteId = opalina, Producto = "Opalina sin departamento" }, .. costos.Papeles.Skip(1)] }));
        await p.TeclaAsync(tarjeta, "P");
        var lista = await p.EsperarElementoAsync("imp-papel-elegir");
        Assert.True(lista.Atributos.ContainsKey("data-solo-flechas"));
        Assert.Contains("Papel de la Configuración (sin departamento de papel)", PantallaSinNavegador.Limpio(await p.TextoAsync()));
        Assert.Contains("Opalina sin departamento · $1.50 la hoja", PantallaSinNavegador.Limpio(lista.Texto));
        Assert.DoesNotContain("Pluma que no es papel", PantallaSinNavegador.Limpio(lista.Texto));
        await p.DispararAsync(lista, "onchange", new ChangeEventArgs { Value = opalina.ToString() });
        await p.TeclaAsync("imp-papel-elegir", "Enter");
        await CajaConVariasImpresoras.EsperarAsync(async () =>
            (await cliente.ImpresionesPorCobrarAsync(caja.SucursalId, sesion.UsuarioId)).Single(t => t.Id == trabajo.Id).PapelProducto
            == "Opalina sin departamento", "el papel cambiado");
        Assert.Empty(p.Errores);
    }
}
