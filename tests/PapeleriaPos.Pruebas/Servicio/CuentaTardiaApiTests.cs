using System.Net.Http.Json;
using PapeleriaPos.Impresiones;
using PapeleriaPos.Impresiones.Contratos;
using PapeleriaPos.Nucleo.Contratos;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// Una foto lenta (A3, 2026-12-09): la hoja sale después de que se cerró la cuenta, y la vigilancia de la impresora se la acredita. Con el
/// servicio de verdad, su reloj y una impresora de prueba. Nombres y números inventados.
/// </summary>
public sealed class CuentaTardiaApiTests(ServicioConImpresora servicio) : IClassFixture<ServicioConImpresora>
{
    private static async Task<T> Leer<T>(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        return (await r.Content.ReadFromJsonAsync<T>())!;
    }

    private static TrabajoMedidoDto Trabajo(CajaDto caja, string documento, int paginas, DateTime enviadoUtc) =>
        new(Guid.NewGuid(), caja.Id, null, "PC-PRUEBA", "Cola de prueba", 9, documento, "cajero", enviadoUtc.AddSeconds(20), EstadoTrabajo.Impreso,
            new AjustesTrabajoDto("Photo", "Plain", "NorthAmericaLetter", 215.9, 279.4, true, false, 1, 1, true),
            Enumerable.Range(0, paginas).Select(_ => new CoberturaPaginaDto(0.2, 0.2, 0.2, 0.1, 0.05, 50, false)).ToList(), true, null, null, enviadoUtc);

    [Fact]
    public async Task La_hoja_que_sale_tarde_se_acredita_y_vuelve_el_costo()
    {
        var http = servicio.Fabrica.CreateClient();
        var caja = (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single();
        var cajero = await Leer<SesionDto>(await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("cajero", "1111")));
        var dueno = await Leer<SesionDto>(await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("dueno", "3333")));
        await Leer<EstadoImpresoraDto>(await http.PutAsJsonAsync($"api/sucursales/{caja.SucursalId}/impresora",
            new SolicitudConfiguracionImpresora(dueno.UsuarioId, new ConfiguracionImpresoraDto("impresora-de-prueba", 10, 5))));
        async Task LeerImpresora() => await Leer<EstadoImpresoraDto>(await http.PostAsync($"api/sucursales/{caja.SucursalId}/impresora/leer", null));
        async Task<ImpresionPorCobrarDto> Leida(Guid id) => (await http.GetFromJsonAsync<List<ImpresionPorCobrarDto>>(
            $"api/sucursales/{caja.SucursalId}/impresiones/por-cobrar?usuarioId={cajero.UsuarioId}"))!.Single(t => t.Id == id);
        var contador = servicio.Impresora.Estado.LifeCount!.Value;
        await LeerImpresora();

        // Una foto: Windows terminó de mandarla, y la hoja todavía no sale cuando llega la primera lectura.
        servicio.Reloj.Avanzar(TimeSpan.FromMinutes(3));
        var foto = Trabajo(caja, "Foto lenta de prueba.jpg", 1, servicio.Reloj.AhoraUtc);
        await Leer<object>(await http.PostAsJsonAsync("api/impresiones", foto));
        var completa = await Leida(foto.Id);
        servicio.Reloj.Avanzar(TimeSpan.FromSeconds(90));
        await LeerImpresora();
        var corta = await Leida(foto.Id);
        Assert.Equal(0, corta.CarasContadas);

        // Sale la hoja: la siguiente lectura la acredita.
        servicio.Impresora.Estado = servicio.Impresora.Estado with { LifeCount = contador + 1 };
        servicio.Reloj.Avanzar(TimeSpan.FromSeconds(30));
        await LeerImpresora();
        var tarde = await Leida(foto.Id);

        Assert.Equal(1, tarde.CarasContadas);
        Assert.Equal(completa.PrecioCentavos, tarde.PrecioCentavos);
        Assert.Null(tarde.PrecioSoloLoQueSalioCentavos);
        Assert.Equal(completa.Costo, tarde.Costo);
    }
}
