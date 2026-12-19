using System.Globalization;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Ventas;

namespace PapeleriaPos.Datos.Central;

/// <summary>Resultado del reporte de ventas de un periodo para el panel del central, con los letreros de eleventa.</summary>
public sealed record ReporteVentasDelPanel(
    ReporteVentasDto Reporte,
    string? MensajeHistorial,
    string? MensajeSinComparar);

/// <summary>Resultado de «Ventas por período» para el panel del central, con el letrero de eleventa.</summary>
public sealed record VentasPorPeriodoDelPanel(
    VentasPorPeriodoDto Ventas,
    string? MensajeHistorial);

/// <summary>Renglón de un ticket en el panel del central (sin costo ni margen).</summary>
public sealed record LineaTicketPanel(
    string Descripcion,
    long CantidadMilesimas,
    UnidadBase Unidad,
    long PrecioCentavos,
    long ImporteCentavos,
    long DescuentoCentavos,
    long CantidadDevueltaMilesimas);

/// <summary>Cobro de un ticket en el panel del central.</summary>
public sealed record CobroTicketPanel(
    FormaPago Forma,
    long MontoCentavos,
    long CambioCentavos);

/// <summary>Detalle completo de un ticket de una sucursal para el panel del central (solo consulta, sin costos).</summary>
public sealed record TicketDelPanel(
    VentaDeUnDiaDto Venta,
    IReadOnlyList<LineaTicketPanel> Lineas,
    IReadOnlyList<CobroTicketPanel> Cobros,
    IReadOnlyList<DevolucionDeLaVentaDto> Devoluciones,
    long RedondeoCentavos,
    string? Nota);

/// <summary>
/// Consultas de Ventas del panel del central (docs/propuestas/central-panel.md, §2 y §5, paso P4):
/// exigen un <see cref="PaseDelPanel"/>, abren la réplica en solo lectura por <see cref="LecturaDeReplicas"/>, usan el reloj del central
/// y reutilizan exactamente las cuentas de la tienda (<see cref="ReportesDeVentas"/>, <see cref="ReporteVentasPorPeriodo"/> y
/// <see cref="VentasDeOtrosDias"/>).
/// </summary>
public sealed class VentasDelPanel
{
    public const string MensajeSoloPos = "Solo lo cobrado en el POS. Lo cobrado en eleventa todavía no llega.";
    public const string MensajeSinCompararAnioAnterior = "Sin comparar: lo de eleventa de hace un año no está completo.";

    private static readonly CultureInfo EsMx = CultureInfo.GetCultureInfo("es-MX");

    private readonly LecturaDeReplicas _lectura;
    private readonly TimeProvider _reloj;

    public VentasDelPanel(LecturaDeReplicas lectura, TimeProvider? reloj = null)
    {
        ArgumentNullException.ThrowIfNull(lectura);
        _lectura = lectura;
        _reloj = reloj ?? TimeProvider.System;
    }

    /// <summary>Arma el reporte de ventas (hoy, semana, mes o año) para la sucursal del <paramref name="pase"/>.</summary>
    public async Task<ReporteVentasDelPanel?> ReporteAsync(
        PaseDelPanel pase,
        PeriodoReporte periodo,
        DateOnly? fecha,
        bool cobraEnEleventa,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(pase);
        var ahoraUtc = _reloj.GetUtcNow().UtcDateTime;
        var reporte = await _lectura.LeerAsync(pase, (db, token) =>
            new ReportesDeVentas(db).ArmarParaPanelAsync(pase.SucursalId, periodo, fecha, pase.VerCostosYGanancia, cobraEnEleventa, ahoraUtc, token), ct);
        if (reporte is null)
            return null;

        var (mensajeHistorial, mensajeSinComparar) = MensajesHistorial(cobraEnEleventa, reporte.Historial, ahoraUtc);
        return new ReporteVentasDelPanel(reporte, mensajeHistorial, mensajeSinComparar);
    }

    /// <summary>Arma la página de «Ventas por período» (de 50 en 50) para la sucursal del <paramref name="pase"/>.</summary>
    public async Task<VentasPorPeriodoDelPanel?> PorPeriodoAsync(
        PaseDelPanel pase,
        DateOnly? desde,
        DateOnly? hasta,
        Guid? deCaja,
        int pagina,
        bool cobraEnEleventa,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(pase);
        var ahoraUtc = _reloj.GetUtcNow().UtcDateTime;
        var ventas = await _lectura.LeerAsync(pase, (db, token) =>
            new ReporteVentasPorPeriodo(db).ArmarParaPanelAsync(
                pase.SucursalId, desde, hasta, deCaja, pagina, cobraEnEleventa, ahoraUtc, LecturaDeReplicas.TamanoPagina, token), ct);
        if (ventas is null)
            return null;

        var (mensajeHistorial, _) = MensajesHistorial(cobraEnEleventa, ventas.Historial, ahoraUtc);
        return new VentasPorPeriodoDelPanel(ventas, mensajeHistorial);
    }

    /// <summary>Obtiene un ticket por su identificador dentro de la sucursal del <paramref name="pase"/>; devuelve <c>null</c> si no existe o es de otra sucursal.</summary>
    public async Task<TicketDelPanel?> TicketAsync(PaseDelPanel pase, Guid ventaId, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(pase);
        var ahoraUtc = _reloj.GetUtcNow().UtcDateTime;
        var una = await _lectura.LeerAsync(pase, async (db, token) =>
            await new VentasDeOtrosDias(db).UnaParaPanelAsync(pase.SucursalId, ventaId, ahoraUtc, token) is { } encontrada
                ? new ContenedorUnaVenta(encontrada)
                : null!, ct);
        if (una?.Valor is not { } encontrada)
            return null;

        var venta = encontrada.Venta;
        var lineas = venta.Lineas
            .Select(l => new LineaTicketPanel(
                l.Descripcion,
                l.Cantidad.Milesimas,
                l.Unidad,
                l.PrecioCentavos,
                l.ImporteCentavos,
                l.DescuentoCentavos,
                l.CantidadDevuelta.Milesimas))
            .ToList();
        var cobros = venta.Cobros
            .Where(c => c.MontoCentavos > 0)
            .OrderBy(c => c.Forma)
            .Select(c => new CobroTicketPanel(c.Forma, c.MontoCentavos, c.CambioCentavos))
            .ToList();

        return new TicketDelPanel(encontrada.Fila, lineas, cobros, encontrada.Devoluciones, venta.RedondeoCentavos, venta.Nota);
    }

    /// <summary>Calcula los letreros de eleventa según si la tienda cobra en eleventa y la marca de su historial.</summary>
    public static (string? MensajeHistorial, string? MensajeSinComparar) MensajesHistorial(
        bool cobraEnEleventa,
        HistorialEnElReporteDto? historial,
        DateTime ahoraUtc)
    {
        if (!cobraEnEleventa)
            return (null, null);
        if (historial is null)
            return (MensajeSoloPos, null);

        var hastaUtc = HoraMexico.AUtc(historial.HastaLocal);
        var cuando = QueTanAlDia.FormatearCuando(hastaUtc, ahoraUtc);
        var mensaje = $"Lo cobrado en eleventa llega hasta {cuando}. De eso no se sabe quién cobró ni cómo se pagó.";
        var sinComparar = historial.Compara ? null : MensajeSinCompararAnioAnterior;
        return (mensaje, sinComparar);
    }

    /// <summary>Formatea centavos como pesos mexicanos (p. ej. <c>$1,234.50</c>).</summary>
    public static string Pesos(long centavos) =>
        (centavos / 100m).ToString("C2", EsMx);

    /// <summary>Formatea una cantidad en milésimas con su unidad base abreviada.</summary>
    public static string CantidadTexto(long milesimas, UnidadBase unidad)
    {
        var valor = milesimas / (decimal)Cantidad.Escala;
        var num = valor % 1 == 0
            ? valor.ToString("N0", EsMx)
            : valor.ToString("0.###", EsMx);
        var sufijo = unidad switch
        {
            UnidadBase.Metro => " m",
            UnidadBase.Kilogramo => " kg",
            UnidadBase.Litro => " L",
            _ => "",
        };
        return num + sufijo;
    }

    /// <summary>Nombre legible de una forma de pago.</summary>
    public static string NombreForma(FormaPago forma) => forma switch
    {
        FormaPago.Efectivo => "Efectivo",
        FormaPago.Tarjeta => "Tarjeta",
        FormaPago.Transferencia => "Transferencia",
        FormaPago.Credito => "Crédito",
        _ => forma.ToString(),
    };

    /// <summary>Nombre legible de un periodo de reporte.</summary>
    public static string NombrePeriodo(PeriodoReporte periodo) => periodo switch
    {
        PeriodoReporte.Hoy => "Hoy",
        PeriodoReporte.Semana => "Semana",
        PeriodoReporte.Mes => "Mes",
        PeriodoReporte.Anio => "Año",
        _ => periodo.ToString(),
    };

    /// <summary>Variación porcentual formateada entre actual y anterior (p. ej. <c>+12.5%</c> o <c>—</c>).</summary>
    public static string VariacionTexto(long actual, long anterior)
    {
        if (anterior == 0)
            return actual == 0 ? "0%" : "—";
        var pct = (actual - anterior) * 100m / Math.Abs(anterior);
        var signo = pct > 0 ? "+" : "";
        return $"{signo}{pct.ToString("0.0", EsMx)}%";
    }

    private sealed record ContenedorUnaVenta(VentasDeOtrosDias.UnaVenta Valor);
}
