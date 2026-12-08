using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using PapeleriaPos.Impresiones;
using PapeleriaPos.Impresiones.Contratos;
using PapeleriaPos.Impresiones.Medicion;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Interfaz.Componentes;
using PapeleriaPos.Pruebas.Servicio;

namespace PapeleriaPos.Pruebas.Interfaz;

/// <summary>
/// Lo que cuesta de tinta una hoja carta llena de negro según el modelo, en cada impresora (P4 de la investigación de los mosaicos, 2026-12-07):
/// en Configuración › Impresoras e impresiones, para compararlo con lo que se sabe en la tienda. Con los cartuchos (o botellas) de cada impresora
/// y su calibración, a calidad normal en papel normal. Solo se ve: no agrega controles ni calibra nada. Precios inventados (los de fábrica).
/// </summary>
public sealed class HojaLlenaALaVistaTests(ServicioConVariasImpresoras servicio) : IClassFixture<ServicioConVariasImpresoras>
{
    [Fact]
    public void Es_la_tinta_de_una_pagina_con_negro_al_100_con_los_factores_y_la_calibracion_del_negro()
    {
        // De fábrica: el negro a $1200 por 10 000 páginas al 5 % de 93.5 in² (46 750 in²); la hoja, 93.5 in² × 1.10 de limpiezas.
        var cfg = new CostSettings();
        Assert.Equal(2.64m, Math.Round(CostCalculator.FullBlackLetterSheetInk(cfg), 2));

        // Con la calibración del negro, sube con ella; el color no cuenta (la hoja es solo negro).
        cfg.Calibration.K = 1.5;
        cfg.Calibration.C = 3;
        Assert.Equal(3.96m, Math.Round(CostCalculator.FullBlackLetterSheetInk(cfg), 2));

        // Es siempre a calidad normal en papel normal: el factor de borrador no la cambia, el de calidad normal sí.
        cfg.QualityFactors["Draft"] = 0.1;
        Assert.Equal(3.96m, Math.Round(CostCalculator.FullBlackLetterSheetInk(cfg), 2));
        cfg.QualityFactors["Standard"] = 2;
        Assert.Equal(7.92m, Math.Round(CostCalculator.FullBlackLetterSheetInk(cfg), 2));
    }

    [Fact]
    public async Task Cada_impresora_dice_lo_suyo_con_su_calibracion_y_solo_se_lee()
    {
        var (http, caja, cajero, dueno) = await ApiDeImpresoras.AbrirAsync(servicio.Fabrica);
        var ruta = ApiDeImpresoras.Ruta(caja);
        var costos = $"api/sucursales/{caja.SucursalId}/impresiones/costos";
        await ApiDeImpresoras.Leer<EstadoImpresoraDto>(await http.PutAsJsonAsync($"api/sucursales/{caja.SucursalId}/impresora",
            new SolicitudConfiguracionImpresora(dueno.UsuarioId, new ConfiguracionImpresoraDto("wf-de-prueba", 10, 5))));
        var l5590 = await ApiDeImpresoras.Leer<ImpresoraDto>(await http.PostAsJsonAsync(ruta,
            new SolicitudNuevaImpresora(dueno.UsuarioId, "L5590", PerfilImpresora.L5590)));
        // Botellas inventadas: el negro a $259 por 4300 páginas (20 102.5 in²).
        await ApiDeImpresoras.Leer<EstadoCostosImpresionDto>(await http.PutAsJsonAsync($"{ruta}/{l5590.Numero}/consumibles",
            new SolicitudConsumiblesImpresora(dueno.UsuarioId,
                [new("Negro", 259, 4300), new("Cian", 259, 7300), new("Magenta", 259, 7300), new("Amarillo", 259, 7300)])));
        // La WF-6590 con el negro calibrado a ×1.5.
        Assert.True((await http.PutAsJsonAsync($"{ruta}/1/calibracion", new SolicitudCalibracionAMano(dueno.UsuarioId, 1.5, 1, 1, 1, null)))
            .IsSuccessStatusCode);

        var estado = await ApiDeImpresoras.Leer<EstadoCostosImpresionDto>(await http.GetAsync($"{costos}?usuarioId={dueno.UsuarioId}"));
        var delCajero = await http.GetAsync($"{costos}?usuarioId={cajero.UsuarioId}");

        // $2.64 × 1.5 en la WF-6590; en la L5590, $259 × 102.85 / 20 102.5 = $1.33.
        Assert.Equal([new HojaLlenaDto(1, "WF-6590", 396), new HojaLlenaDto(l5590.Numero, "L5590", 133)], estado.HojasLlenas!);
        Assert.Equal(HttpStatusCode.Forbidden, delCajero.StatusCode);

        // En la pantalla: un renglón por impresora, solo texto (nada que se enfoque).
        var pagina = new PaginaQueContesta();
        var conexion = new ConexionCaja { Servicio = new Uri("http://localhost/"), CajaId = caja.Id };
        await using var servicios = new ServiceCollection().AddSingleton(conexion)
            .AddSingleton(new ClienteCaja(servicio.Fabrica.CreateClient(), conexion)).AddSingleton<IJSRuntime>(pagina).BuildServiceProvider();
        var sesion = await servicios.GetRequiredService<ClienteCaja>().EntrarAsync("dueno", "3333");
        await using var p = new PantallaSinNavegador(servicios);
        await p.AbrirAsync<ConfiguracionImpresora>(new() { [nameof(ConfiguracionImpresora.Caja)] = caja, [nameof(ConfiguracionImpresora.Sesion)] = sesion });
        await p.EsperarAsync(t => t.Contains("hoja carta llena de negro", StringComparison.Ordinal), "la hoja llena");

        var texto = PantallaSinNavegador.Limpio(await p.TextoAsync());
        Assert.Contains("Según el modelo, una hoja carta llena de negro cuesta $3.96 de tinta en la WF-6590 (calidad normal, papel normal).", texto);
        Assert.Contains("Según el modelo, una hoja carta llena de negro cuesta $1.33 de tinta en la L5590 (calidad normal, papel normal).", texto);
        var bloque = Assert.Single((await p.LeerAsync()).Elementos, e => e.Id == "hoja-llena");
        Assert.Equal("div", bloque.Etiqueta);
        Assert.Empty(bloque.Eventos);
        Assert.False(bloque.Atributos.ContainsKey("tabindex"));
    }
}
