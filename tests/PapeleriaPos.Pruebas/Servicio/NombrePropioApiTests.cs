using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Datos;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Importacion;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// El nombre propio en el POS, por la API (terminar el puente, docs/propuestas/puente-terminacion.md, sección 1): en el piloto, con eleventa
/// mandando en el catálogo, el nombre de un producto de eleventa ya se cambia aquí; la ficha dice cómo se llama allá. Lo demás que pone la
/// lectura sigue con su candado. Los nombres son inventados.
/// </summary>
public class NombrePropioApiTests(ServicioDePrueba servicio) : IClassFixture<ServicioDePrueba>
{
    private static async Task<T> Leer<T>(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        return (await r.Content.ReadFromJsonAsync<T>())!;
    }

    private WebApplicationFactory<Program> Piloto() => servicio.Fabrica.WithWebHostBuilder(b => b.UseSetting("Eleventa:Activo", "true"));

    /// <summary>Un producto de eleventa de una variante (con su número de allá), como lo deja la lectura: con su nombre de allá o sin él.</summary>
    private async Task<(Guid Producto, Guid Variante)> DeEleventaAsync(string nombre, string? enEleventa)
    {
        await using var db = servicio.Base();
        var producto = new Producto { Nombre = nombre, DepartamentoId = await db.Departamentos.Select(d => d.Id).FirstAsync() };
        var variante = new Variante { ProductoId = producto.Id, NombreEnEleventa = enEleventa };
        var pieza = new Presentacion { VarianteId = variante.Id, Nombre = "Pieza", EsBase = true };
        db.AddRange(producto, variante, pieza, new CodigoBarras { Codigo = $"NOM{Guid.NewGuid():N}"[..16], PresentacionId = pieza.Id },
            new Precio { VarianteId = variante.Id, PrecioCentavos = 1500 },
            new MapeoImportacion { Origen = "eleventa", Entidad = nameof(Variante), IdOrigen = Random.Shared.Next(100_000, 999_999).ToString(), IdNuevo = variante.Id });
        await db.SaveChangesAsync();
        return (producto.Id, variante.Id);
    }

    [Fact]
    public async Task Con_eleventa_mandando_el_nombre_se_cambia_aqui_y_la_ficha_dice_el_de_alla()
    {
        await using var piloto = Piloto();
        var http = piloto.CreateClient();
        var caja = (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single();
        var encargado = await Leer<SesionDto>(await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("encargado", "2222")));
        var conNombre = await DeEleventaAsync($"Marcador ejemplo {Guid.NewGuid():N}"[..26], "MARCADOR EJ");
        var sinNombre = await DeEleventaAsync($"Borrador ejemplo {Guid.NewGuid():N}"[..26], null);
        Task<FichaProductoDto> FichaAsync(Guid producto) =>
            http.GetFromJsonAsync<FichaProductoDto>($"api/catalogo/productos/{producto}?sucursalId={caja.SucursalId}&usuarioId={encargado.UsuarioId}")!;

        var ficha = await FichaAsync(conNombre.Producto);
        Assert.Equal("MARCADOR EJ", ficha.Variantes.Single().NombreEnEleventa);
        // Si se vende lo sigue poniendo la lectura; el nombre ya no.
        Assert.True(ficha.ProductoDeEleventa);
        Assert.Equal(TrastiendaEnElPiloto.ProductosEnEleventa, ficha.EnEleventa);

        var renombrada = await Leer<FichaProductoDto>(await http.PostAsJsonAsync("api/catalogo/productos",
            new SolicitudGuardarProducto(encargado.UsuarioId, caja.SucursalId, ficha with { Nombre = "Marcador de pizarrón" })));
        Assert.Equal(("Marcador de pizarrón", "MARCADOR EJ"), (renombrada.Nombre, renombrada.Variantes.Single().NombreEnEleventa));

        // Uno sin el nombre de eleventa guardado (antes de su primera lectura): al renombrarlo se guarda antes el de ahora, que es el de allá.
        var otra = await FichaAsync(sinNombre.Producto);
        Assert.Null(otra.Variantes.Single().NombreEnEleventa);
        var nombreDeAntes = otra.Nombre;
        await Leer<FichaProductoDto>(await http.PostAsJsonAsync("api/catalogo/productos",
            new SolicitudGuardarProducto(encargado.UsuarioId, caja.SucursalId, otra with { Nombre = "Borrador de migajón" })));
        await using (var db = servicio.Base())
            Assert.Equal(nombreDeAntes, (await db.Variantes.AsNoTracking().SingleAsync(v => v.Id == sinNombre.Variante)).NombreEnEleventa);

        // «Se vende» de uno de eleventa sigue con su candado.
        var desactivar = await http.PostAsJsonAsync("api/catalogo/productos",
            new SolicitudGuardarProducto(encargado.UsuarioId, caja.SucursalId, renombrada with { Activo = false }));
        Assert.Equal(HttpStatusCode.BadRequest, desactivar.StatusCode);
        Assert.Equal(TrastiendaEnElPiloto.ProductosEnEleventa, (await desactivar.Content.ReadFromJsonAsync<ErrorDto>())!.Mensaje);
    }

    [Fact]
    public async Task Fuera_del_piloto_la_ficha_no_dice_el_nombre_de_eleventa()
    {
        var http = servicio.Fabrica.CreateClient();
        var caja = (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single();
        var encargado = await Leer<SesionDto>(await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("encargado", "2222")));
        var (producto, _) = await DeEleventaAsync($"Regla ejemplo {Guid.NewGuid():N}"[..24], "REGLA EJ");

        var ficha = await http.GetFromJsonAsync<FichaProductoDto>($"api/catalogo/productos/{producto}?sucursalId={caja.SucursalId}&usuarioId={encargado.UsuarioId}");

        Assert.Null(ficha!.Variantes.Single().NombreEnEleventa);
    }

    [Fact]
    public async Task La_busqueda_de_la_principal_lo_encuentra_tambien_por_su_nombre_de_eleventa()
    {
        var http = servicio.Fabrica.CreateClient();
        var caja = (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single();
        var clave = Guid.NewGuid().ToString("N")[..8];
        await DeEleventaAsync($"Tijeras escolares {clave}", $"TIJ ESC PUNTA ROMA {clave}");

        // Lo recién dado de alta llega a la búsqueda en un momento (se pone al día en segundo plano).
        List<ResultadoBusquedaDto> encontrados = [];
        for (var vez = 0; vez < 100 && encontrados.Count == 0; vez++)
        {
            if (vez > 0)
                await Task.Delay(100);
            encontrados = (await http.GetFromJsonAsync<List<ResultadoBusquedaDto>>(
                $"api/productos/buscar?q={Uri.EscapeDataString($"punta roma {clave}")}&sucursalId={caja.SucursalId}"))!;
        }

        // Se encuentra por el de allá, y se enseña con el de aquí.
        Assert.Equal($"Tijeras escolares {clave}", Assert.Single(encontrados).Descripcion);
    }
}
