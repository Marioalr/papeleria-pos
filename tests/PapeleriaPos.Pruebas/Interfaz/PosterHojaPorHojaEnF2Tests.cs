using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PapeleriaPos.Datos;
using PapeleriaPos.Impresiones;
using PapeleriaPos.Impresiones.Contratos;
using PapeleriaPos.Impresiones.Datos;
using PapeleriaPos.Impresiones.Medicion;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Interfaz.Componentes;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Pruebas.Servicio;

namespace PapeleriaPos.Pruebas.Interfaz;

/// <summary>
/// P3-a de la investigación de los mosaicos (2026-12-07): con póster, la ficha de F2 dice cuánta tinta lleva cada hoja, en un renglón. El precio,
/// el costo, el margen y su tramo, la tinta y «solo lo que salió» salen idénticos con o sin las hojas. Números inventados.
/// </summary>
public sealed class PosterHojaPorHojaEnF2Tests(ServicioConVariasImpresoras servicio) : IClassFixture<ServicioConVariasImpresoras>
{
    /// <summary>Un póster de una página carta en B/N, como lo mandaría el agente; con <paramref name="hojas"/>, la tinta de cada hoja.</summary>
    private static TrabajoMedidoDto Poster(CajaDto caja, string documento, int poster, double tinta, double[]? hojas) =>
        new(Guid.NewGuid(), caja.Id, null, "CAJA2", "Cola de la 1", 9, documento, "cajero", DateTime.UtcNow.AddSeconds(-40), EstadoTrabajo.Impreso,
            new AjustesTrabajoDto("Standard", "Plain", "NorthAmericaLetter", 215.9, 279.4, false, false, 1, 1, true, poster),
            [new CoberturaPaginaDto(0, 0, 0, tinta, tinta, 93.5, false, Hojas: hojas?.Select(h => new CoberturaHojaDto(0, 0, 0, h, h)).ToList())],
            true, null, null, DateTime.UtcNow.AddMinutes(-1));

    [Fact]
    public async Task Con_o_sin_las_hojas_se_cobra_igual_y_la_ficha_dice_cada_hoja()
    {
        var (http, caja, _, dueno) = await ApiDeImpresoras.AbrirAsync(servicio.Fabrica);
        // Con las curvas, para ver juntas la línea del póster y la del tramo.
        await using (var db = servicio.Base())
        {
            var registro = ImpresionesDelPos.Registro(db);
            var costos = await registro.CostosAsync(caja.SucursalId);
            costos.Scaling = ScalingMode.ByCurves;
            await registro.GuardarCostosAsync(caja.SucursalId, costos);
        }
        // 6 hojas al 90 % y 3 al 30 %: la página, al 70 %.
        double[] seis = [0.9, 0.9, 0.9, 0.9, 0.9, 0.9, 0.3, 0.3, 0.3];
        var sin = Poster(caja, "Mosaico sin hojas.pdf", 9, 0.7, null);
        var con = Poster(caja, "Mosaico con hojas.pdf", 9, 0.7, seis);
        var dos = Poster(caja, "Dos grupos.pdf", 4, 0.6, [0.6, 0.62, 0.58, 0.6]);
        var rango = Poster(caja, "Rango.pdf", 16, 0.5, [0.05, 0.1, 0.2, 0.3, 0.4, 0.5, 0.6, 0.7, 0.8, 0.9, 0.95, 0.9, 0.8, 0.7, 0.6, 0.45]);
        foreach (var t in new[] { sin, con, dos, rango })
            await ApiDeImpresoras.Leer<object>(await http.PostAsJsonAsync("api/impresiones", t));

        // Lo guardado: todo igual salvo las hojas en el detalle.
        await using (var db = servicio.Base())
        {
            var a = await db.Set<TrabajoImpresion>().AsNoTracking().SingleAsync(t => t.Id == sin.Id);
            var b = await db.Set<TrabajoImpresion>().AsNoTracking().SingleAsync(t => t.Id == con.Id);
            Assert.Equal((a.PrecioCentavos, a.CostoCentavos, a.CostoTintaCentavos, a.CostoPapelCentavos, a.CostoOtrosCentavos, a.MargenPorcentaje),
                (b.PrecioCentavos, b.CostoCentavos, b.CostoTintaCentavos, b.CostoPapelCentavos, b.CostoOtrosCentavos, b.MargenPorcentaje));
            Assert.Equal((a.TintaC, a.TintaM, a.TintaY, a.TintaK, a.Caras, a.Hojas), (b.TintaC, b.TintaM, b.TintaY, b.TintaK, b.Caras, b.Hojas));
            Assert.Equal(a.DetalleJson, System.Text.RegularExpressions.Regex.Replace(b.DetalleJson, @",\s*""Hojas"":\s*\[[^\]]*\]", ""));
            // «Solo lo que salió» (5 de las 9 caras): lo mismo.
            var costos = await ImpresionesDelPos.Registro(db).CostosAsync(caja.SucursalId);
            a.CarasContadas = b.CarasContadas = 5;
            Assert.NotNull(RegistroImpresiones.PrecioSoloLoQueSalio(a, costos));
            Assert.Equal(RegistroImpresiones.PrecioSoloLoQueSalio(a, costos), RegistroImpresiones.PrecioSoloLoQueSalio(b, costos));
        }

        // El desglose: el renglón del póster solo con las hojas; lo demás, igual.
        async Task<DesgloseImpresionDto> Desglose(TrabajoMedidoDto t) =>
            await ApiDeImpresoras.Leer<DesgloseImpresionDto>(await http.GetAsync($"api/impresiones/{t.Id}/desglose?usuarioId={dueno.UsuarioId}"));
        var dSin = await Desglose(sin);
        var dCon = await Desglose(con);
        Assert.Null(dSin.Poster);
        Assert.Equal("Póster 3×3: 6 hojas con ≈90 % de tinta y 3 con ≈30 %.", dCon.Poster);
        Assert.Equal(dSin.Costo.Select(r => (r.Nombre, r.Detalle, r.Pesos)), dCon.Costo.Select(r => (r.Nombre, r.Detalle, r.Pesos)));
        Assert.Equal("Póster 2×2: las 4 hojas con ≈60 % de tinta.", (await Desglose(dos)).Poster);
        Assert.Equal("Póster 4×4: 16 hojas de 5 % a 95 % de tinta.", (await Desglose(rango)).Poster);
        // La línea del tramo habla del promedio de la página (70 %): las hojas al ≈90 % y ≈30 % la explican, no la contradicen.
        Assert.Equal("curva: 70 % de tinta → 87.8 % × 100 % (9 caras)", dCon.Costo.Single(r => r.Nombre == "Ganancia").Detalle);

        // En F2, la ficha del dueño lo dice en su renglón, para las tres formas.
        await using var servicios = CajaConVariasImpresoras.Servicios(servicio, caja);
        var cliente = servicios.GetRequiredService<ClienteCaja>();
        var sesion = await cliente.EntrarAsync("dueno", "3333");
        await using var p = new PantallaSinNavegador(servicios);
        await p.AbrirAsync<ImpresionesPorCobrar>(new() { [nameof(ImpresionesPorCobrar.Caja)] = caja, [nameof(ImpresionesPorCobrar.Sesion)] = sesion });
        foreach (var (t, texto) in new[] { (con, dCon.Poster!), (dos, "Póster 2×2: las 4 hojas con ≈60 % de tinta."), (rango, "Póster 4×4: 16 hojas de 5 % a 95 % de tinta.") })
        {
            var tarjeta = $"imp-m{t.Id:N}";
            await p.EsperarElementoAsync(tarjeta);
            await p.TeclaAsync(tarjeta, "ArrowRight");
            await CajaConVariasImpresoras.EsperarAsync(async () => PantallaSinNavegador.Limpio((await p.PorIdAsync($"imp-por-hoja-m{t.Id:N}")).Texto)
                .Contains("Ganancia"), "que llegue el desglose con su costo");
            var ficha = PantallaSinNavegador.Limpio((await p.PorIdAsync($"imp-por-hoja-m{t.Id:N}")).Texto);
            Assert.Contains(texto, ficha);
            await p.TeclaAsync(tarjeta, "ArrowLeft");
        }
        var fichaSin = $"imp-m{sin.Id:N}";
        await p.TeclaAsync(fichaSin, "ArrowRight");
        await CajaConVariasImpresoras.EsperarAsync(async () => PantallaSinNavegador.Limpio((await p.PorIdAsync($"imp-por-hoja-m{sin.Id:N}")).Texto)
            .Contains("Ganancia"), "que llegue el desglose sin hojas");
        Assert.DoesNotContain("Póster", PantallaSinNavegador.Limpio((await p.PorIdAsync($"imp-por-hoja-m{sin.Id:N}")).Texto));
        Assert.Empty(p.Errores);
    }
}
