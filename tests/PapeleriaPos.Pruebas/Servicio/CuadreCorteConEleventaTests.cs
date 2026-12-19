using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Eleventa;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Ventas;
using PapeleriaPos.Pruebas.Eleventa;
using static PapeleriaPos.Pruebas.Servicio.PilotoDePrueba;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// Pruebas contra Firebird real (<c>firebird-pruebas</c>) de los dos renglones del puente en el corte del día:
/// «Cobrado en eleventa» (A9-56) y «Cuadre con eleventa» (A11-56).
/// </summary>
public sealed class CuadreCorteConEleventaTests
{
    private static (string, string)[] ConHistorial(ServidorEleventa e) =>
        [.. Ajustes(e, leer: true), ("Eleventa:DiasDeHistorialPorVuelta", "14")];

    private static readonly CajaEnEleventa Principal = new(1, 7);

    private static VentaParaEleventa Plumas(DateTime cobrada, int plumas) =>
        new(cobrada.AddMinutes(-1), cobrada, 100, new TurnoParaEleventa(HoraLocal(90), 500),
            [new ArticuloParaEleventa(10, "Pluma", plumas, 9m * plumas)]);

    [FactConFirebird]
    public async Task A9_56_y_A11_56_Corte_con_Firebird_muestra_cobrado_en_eleventa_sin_duplicar_y_cuadra_y_detecta_diferencia()
    {
        var (e, _) = await PilotoDePrueba.EleventaAsync();
        await using var eleventa = e;
        await using var servicio = await ServicioDePrueba.CrearAsync(ConHistorial(e.Servidor));
        var c = await AbrirAsync(servicio, await MapearAsync(servicio));
        var dueno = await Leer<SesionDto>(await c.Http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("dueno", "3333")));
        await EsperarPrimeraLecturaAsync(c);

        // 1) Eleventa vende 4 plumas ($36.00) directo allá, y el POS vende 2 plumas ($20.00 en catálogo POS) por el puente.
        var enEleventa = await EnvioEleventa.MandarAsync(e.Conexion, Principal, Plumas(HoraLocal(5), 4));
        var enPos = await CobrarAsync(c, plumas: 2);
        await MandarAsync(c);
        await LeerAsync(c);

        var corteCuadrado = await Leer<CorteDelDiaDto>(await c.Http.GetAsync($"api/cajas/{c.Datos.Id}/corte-del-dia?usuarioId={dueno.UsuarioId}"));

        // A9-56: lo cobrado en eleventa trae los $36.00 directos de eleventa, sin contar dos veces la venta del POS.
        Assert.Equal(enPos.TotalCentavos, corteCuadrado.VendidoCentavos);
        Assert.NotNull(corteCuadrado.CobradoEnEleventa);
        Assert.Equal(3600L, corteCuadrado.CobradoEnEleventa.TotalCentavos);
        Assert.True(corteCuadrado.CobradoEnEleventa.Tickets >= 1);

        // A11-56: la venta enviada del POS cuadra peso a peso contra Firebird.
        Assert.NotNull(corteCuadrado.CuadreConEleventa);
        Assert.Equal(EstadoCuadreEleventa.Cuadrado, corteCuadrado.CuadreConEleventa.Estado);
        Assert.Equal((1, enPos.TotalCentavos, (long?)enPos.TotalCentavos, 0, 0, 0),
            (corteCuadrado.CuadreConEleventa.Enviadas,
                corteCuadrado.CuadreConEleventa.TotalEnviadoPosCentavos,
                corteCuadrado.CuadreConEleventa.TotalEnEleventaCentavos,
                corteCuadrado.CuadreConEleventa.Pendientes,
                corteCuadrado.CuadreConEleventa.PorRevisar,
                corteCuadrado.CuadreConEleventa.ConDiferencia));

        // 2) Si alguien altera en Firebird el ticket que mandó el POS, el corte detecta la diferencia de punta a punta.
        int ticketEleventa;
        await using (var db = servicio.Base())
        {
            ticketEleventa = await db.EnviosAEleventa
                .Where(x => x.Tipo == TipoEnvioEleventa.Venta && x.VentaId == enPos.VentaId)
                .Select(x => x.TicketEleventa!.Value)
                .SingleAsync();
        }
        await e.EjecutarAsync("UPDATE VENTATICKETS SET TOTAL = 5 WHERE ID = @id", ("id", ticketEleventa));

        var corteConDiferencia = await Leer<CorteDelDiaDto>(await c.Http.GetAsync($"api/cajas/{c.Datos.Id}/corte-del-dia?usuarioId={dueno.UsuarioId}"));

        Assert.NotNull(corteConDiferencia.CuadreConEleventa);
        Assert.Equal(EstadoCuadreEleventa.Diferencias, corteConDiferencia.CuadreConEleventa.Estado);
        Assert.Equal((1, enPos.TotalCentavos, (long?)500L, 1),
            (corteConDiferencia.CuadreConEleventa.Enviadas,
                corteConDiferencia.CuadreConEleventa.TotalEnviadoPosCentavos,
                corteConDiferencia.CuadreConEleventa.TotalEnEleventaCentavos,
                corteConDiferencia.CuadreConEleventa.ConDiferencia));
        Assert.Contains("diferencia", corteConDiferencia.CuadreConEleventa.Detalle, StringComparison.OrdinalIgnoreCase);
        Assert.True(enEleventa.TicketId > 0);
    }

    [FactConFirebird]
    public async Task A11_56_Corte_con_Firebird_reporta_pendientes_cuando_hay_venta_sin_enviar_y_enviada_cuadrada()
    {
        var (e, _) = await PilotoDePrueba.EleventaAsync();
        await using var eleventa = e;
        await using var servicio = await ServicioDePrueba.CrearAsync(ConHistorial(e.Servidor));
        var c = await AbrirAsync(servicio, await MapearAsync(servicio));
        var dueno = await Leer<SesionDto>(await c.Http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("dueno", "3333")));
        await EsperarPrimeraLecturaAsync(c);

        var enviada = await CobrarAsync(c, plumas: 1);
        await MandarAsync(c);

        // Simula una segunda venta que sigue pendiente en la bandeja.
        var otra = await CobrarAsync(c, plumas: 2);
        await using (var db = servicio.Base())
        {
            var envioOtra = await db.EnviosAEleventa.SingleAsync(x => x.Tipo == TipoEnvioEleventa.Venta && x.VentaId == otra.VentaId);
            envioOtra.Estado = EstadoEnvioEleventa.Pendiente;
            envioOtra.TicketEleventa = null;
            envioOtra.FolioEleventa = null;
            envioOtra.EnviadaUtc = null;
            await db.SaveChangesAsync();
        }

        var corte = await Leer<CorteDelDiaDto>(await c.Http.GetAsync($"api/cajas/{c.Datos.Id}/corte-del-dia?usuarioId={dueno.UsuarioId}"));

        Assert.NotNull(corte.CuadreConEleventa);
        Assert.Equal(EstadoCuadreEleventa.Pendientes, corte.CuadreConEleventa.Estado);
        Assert.Equal((1, enviada.TotalCentavos, (long?)enviada.TotalCentavos, 1, 0),
            (corte.CuadreConEleventa.Enviadas,
                corte.CuadreConEleventa.TotalEnviadoPosCentavos,
                corte.CuadreConEleventa.TotalEnEleventaCentavos,
                corte.CuadreConEleventa.Pendientes,
                corte.CuadreConEleventa.ConDiferencia));
    }
}
