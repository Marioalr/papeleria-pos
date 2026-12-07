using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using PapeleriaPos.Interfaz.Componentes;
using PapeleriaPos.Nucleo.Contratos;

namespace PapeleriaPos.Pruebas.Interfaz;

/// <summary>
/// Lo que pinta «Para revisar hoy» (auditoría 2, A9-50 y A9-53) con lo que manda la caja principal: un grupo por persona con su resumen, cada
/// renglón con su hora, qué fue, el detalle, el monto, la caja y quién autorizó; «sin conexión» en lo que llegó tarde; la nota cuando quien
/// contó también atendió un turno; la nota de los costos para quien no los ve. Y que la tabla se puede enfocar para recorrerla de lado, sin que
/// sus flechas cambien el día de Reportes.
/// </summary>
public sealed class ParaRevisarHoyPintadoTests
{
    private static readonly DateOnly Dia = new(2026, 3, 10);

    private static DateTime A(int hora, int minuto) => Dia.ToDateTime(new TimeOnly(hora, minuto));

    private static async Task<(PantallaSinNavegador Pantalla, ServiceProvider Servicios)> PintarAsync(ParaRevisarDto? datos, string? error = null, bool hoy = true)
    {
        var servicios = new ServiceCollection().AddSingleton<IJSRuntime>(new PaginaQueContesta()).BuildServiceProvider();
        var pantalla = new PantallaSinNavegador(servicios);
        await pantalla.AbrirAsync<ParaRevisarHoy>(new()
        {
            [nameof(ParaRevisarHoy.Datos)] = datos, [nameof(ParaRevisarHoy.Error)] = error, [nameof(ParaRevisarHoy.EsHoy)] = hoy,
            [nameof(ParaRevisarHoy.Id)] = "para-revisar",
        });
        return (pantalla, servicios);
    }

    private static ParaRevisarDto DelDia(bool conCostos) => new(Dia,
    [
        new PersonaParaRevisarDto("Cajero de prueba", AtendioUnTurno: true,
        [
            new RenglonParaRevisarDto(A(9, 5), QueRevisar.Descuento, "Descuento de $10.00 en la venta A-3", 1000, "Caja de prueba", "Encargado de prueba", false),
            new RenglonParaRevisarDto(A(10, 30), QueRevisar.Conteo, "Contó «Lápiz de prueba»: había 5, hay 4", conCostos ? 300 : null, "Caja de prueba", null, false),
            new RenglonParaRevisarDto(A(18, 0), QueRevisar.DespuesDelCorte, "La venta A-9 llegó cuando su turno ya tenía corte", 12000, "Caja dos de prueba", null, true),
        ]),
        new PersonaParaRevisarDto("Encargado de prueba", AtendioUnTurno: false,
        [
            new RenglonParaRevisarDto(A(12, 0), QueRevisar.Conteo, "Contó «Goma de prueba»: había 3, hay 3", null, null, null, false),
        ]),
    ], conCostos);

    [Fact]
    public async Task Pinta_cada_persona_con_sus_renglones_y_sus_notas()
    {
        var (p, servicios) = await PintarAsync(DelDia(conCostos: false));
        await using var _ = servicios;
        await using var __ = p;
        var (texto, elementos) = await p.LeerAsync();
        texto = PantallaSinNavegador.Limpio(texto);

        Assert.StartsWith("Para revisar hoy", texto);
        Assert.Contains("Cajero de prueba · 1 descuento, 1 conteo y 1 llegó después de su corte", texto);
        Assert.Contains("Encargado de prueba · 1 conteo", texto);
        Assert.Contains("09:05 Descuento Descuento de $10.00 en la venta A-3 $10.00 Caja de prueba Encargado de prueba", texto);
        Assert.Contains("18:00 Después del corte · sin conexión La venta A-9", texto);
        // Quien contó y atendió un turno: la nota, solo para él (el encargado contó, pero no atendió).
        var nota = Assert.Single(elementos, e => e.Atributos.ContainsKey("data-conteo"));
        Assert.Equal(ParaRevisarHoy.ConteoDeQuienAtendio("Cajero de prueba", "hoy"), PantallaSinNavegador.Limpio(nota.Texto));
        // Sin «Ver costos»: la nota de los costos.
        Assert.Equal(ConsultaBitacora.SinCostos, PantallaSinNavegador.Limpio((await p.PorIdAsync("para-revisar-sin-costos")).Texto));
        // La tabla se enfoca con Tab para recorrerla de lado si no cabe.
        var desliza = await p.PorIdAsync("para-revisar-desliza");
        Assert.Equal(("0", "region", "Para revisar hoy"), (desliza.Atributos["tabindex"]?.ToString(), desliza.Atributos["role"]?.ToString(),
            desliza.Atributos["aria-label"]?.ToString()));
        // Y ← → se quedan en ella: no llegan a Reportes, que con ellas cambia de día (probado con teclas de verdad en una ventana angosta).
        Assert.Equal(true, desliza.Atributos.GetValueOrDefault("__internal_stopPropagation_onkeydown"));
        // Solo texto: nada que oprimir ni escribir.
        Assert.DoesNotContain(elementos, e => e.Etiqueta is "button" or "input" or "select" or "textarea");
        Assert.Empty(p.Errores);
    }

    [Fact]
    public async Task Con_los_costos_sin_su_nota_y_sin_nada_lo_dice()
    {
        var (conCostos, s1) = await PintarAsync(DelDia(conCostos: true));
        await using (s1)
        await using (conCostos)
        {
            Assert.DoesNotContain((await conCostos.LeerAsync()).Elementos, e => e.Id == "para-revisar-sin-costos");
            Assert.Contains("$3.00", await conCostos.TextoAsync());
        }

        var (vacio, s2) = await PintarAsync(new ParaRevisarDto(Dia, [], false), hoy: false);
        await using (s2)
        await using (vacio)
        {
            var texto = PantallaSinNavegador.Limpio(await vacio.TextoAsync());
            Assert.StartsWith("Para revisar ese día", texto);
            Assert.Contains(ParaRevisarHoy.Nada(hoy: false), texto);
            Assert.DoesNotContain((await vacio.LeerAsync()).Elementos, e => e.Id == "para-revisar-sin-costos");
        }

        var (cargando, s3) = await PintarAsync(null);
        await using (s3)
        await using (cargando)
            Assert.Contains("Cargando…", await cargando.TextoAsync());

        var (conError, s4) = await PintarAsync(null, "No hay conexión con la caja principal.");
        await using (s4)
        await using (conError)
            Assert.Equal("No hay conexión con la caja principal.", PantallaSinNavegador.Limpio((await conError.PorIdAsync("para-revisar-error")).Texto));
    }
}
