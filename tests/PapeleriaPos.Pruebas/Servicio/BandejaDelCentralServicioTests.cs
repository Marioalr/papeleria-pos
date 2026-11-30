using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PapeleriaPos.Datos;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Ventas;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// La bandeja del central en el servicio (docs/propuestas/central-subida-y-cuadre.md, paso 3): como viene, apagada, el servicio
/// no pone ningún disparador; con <c>Central:Bandeja</c>, los pone al arrancar y una venta cobrada sale de la caja ya con su
/// marca, la de su cobro y la de sus renglones, en la misma transacción.
/// </summary>
public sealed class BandejaDelCentralServicioTests(ServicioDePrueba servicio) : IClassFixture<ServicioDePrueba>
{
    private static async Task<T> Leer<T>(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        return (await r.Content.ReadFromJsonAsync<T>())!;
    }

    [Fact]
    public async Task Como_viene_no_pone_ningun_disparador()
    {
        using var alcance = servicio.Fabrica.Services.CreateScope();
        var db = alcance.ServiceProvider.GetRequiredService<PosDbContext>();
        Assert.Empty(await BandejaDelCentral.EnLaBaseAsync(db));
    }

    /// <summary>La base del modo de prueba no es la de la tienda: aunque la configuración la encienda, la bandeja va apagada.</summary>
    [Fact]
    public async Task En_el_modo_de_prueba_va_apagada_aunque_se_encienda()
    {
        await using var deLaPrueba = await ServicioDePrueba.CrearAsync(("Central:Bandeja", "true"), ("Prueba:Activa", "true"));
        using var alcance = deLaPrueba.Fabrica.Services.CreateScope();
        Assert.Empty(await BandejaDelCentral.EnLaBaseAsync(alcance.ServiceProvider.GetRequiredService<PosDbContext>()));
    }

    [Fact]
    public async Task Encendida_la_venta_cobrada_queda_marcada_con_su_cobro_y_sus_renglones()
    {
        await using var conBandeja = await ServicioDePrueba.CrearAsync(("Central:Bandeja", "true"));
        var http = conBandeja.Fabrica.CreateClient();
        var caja = (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single();
        var cajero = await Leer<SesionDto>(await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("cajero", "1111")));
        var respuesta = await http.GetAsync($"api/cajas/{caja.Id}/turno");
        var turno = respuesta.StatusCode == HttpStatusCode.NoContent
            ? await Leer<TurnoDto>(await http.PostAsJsonAsync("api/turnos", new SolicitudTurno(caja.Id, cajero.UsuarioId, 50000)))
            : await Leer<TurnoDto>(respuesta);
        var copia = (await http.GetFromJsonAsync<PaqueteContingenciaDto>($"api/cajas/{caja.Id}/paquete"))!;
        var producto = copia.Productos.First(p => p is { Unidad: UnidadBase.Pieza, Presentacion.EsBase: true });
        using (var alcance = conBandeja.Fabrica.Services.CreateScope())
            await alcance.ServiceProvider.GetRequiredService<PosDbContext>().PorSubir.ExecuteDeleteAsync();

        var ventaId = Guid.NewGuid();
        await Leer<TicketDto>(await http.PostAsJsonAsync("api/ventas", new SolicitudCobro(caja.Id, turno.Id, cajero.UsuarioId,
            [new LineaSolicitada(producto.VarianteId, producto.Presentacion.Id, 1000)], [new CobroSolicitado(FormaPago.Efectivo, 1_000_000)],
            VentaId: ventaId)));

        using var lectura = conBandeja.Fabrica.Services.CreateScope();
        var db = lectura.ServiceProvider.GetRequiredService<PosDbContext>();
        Assert.Equal(BandejaDelCentral.Disparadores(db.Model), await BandejaDelCentral.EnLaBaseAsync(db));
        var marcas = await db.PorSubir.ToListAsync();
        Assert.Contains(marcas, m => m.Tabla == "Ventas" && m.Llave == $"[\"{ventaId.ToString().ToUpperInvariant()}\"]");
        Assert.Contains(marcas, m => m.Tabla == "Cobros");
        Assert.Contains(marcas, m => m.Tabla == "VentasLineas");
        // Una fila, una marca: la venta se escribe y se completa en el mismo cobro, y espera una sola vez.
        Assert.Equal(marcas.Count, marcas.Select(m => (m.Tabla, m.Llave)).Distinct().Count());
    }
}
