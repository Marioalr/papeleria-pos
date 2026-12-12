using ClosedXML.Excel;
using PapeleriaPos.Impresiones.Contratos;
using PapeleriaPos.Interfaz;

namespace PapeleriaPos.Servicio.Excel;

/// <summary>
/// El Excel de «Impresiones por período» (2026-11-20), como el reporte de Control Print: una hoja con los totales y cada tipo, una
/// por cada tabla de la pantalla (por día, por quien atendió, por PC, por impresora, las no vendidas y las hojas que faltaron) y
/// una con cada impresión de esos días. El costo, la utilidad y la pérdida, solo si quien lo exporta los ve (como en la pantalla).
/// </summary>
internal static class ExcelDeImpresiones
{
    public const string HojaResumen = "Resumen";
    public const string HojaPorDia = "Por día";
    public const string HojaPorAtendio = "Por quién atendió";
    public const string HojaPorPc = "Por PC";
    public const string HojaPorImpresora = "Por impresora";
    public const string HojaNoVendidas = "No vendidas";
    public const string HojaFaltaron = "Hojas que faltaron";
    public const string HojaImpresiones = "Impresiones";
    public const string HojaServicios = "Servicios";
    public const string HojaServiciosPorTipo = "Servicios por tipo";
    public const string HojaReconocidos = "Servicios reconocidos";
    public const string HojaPreciosCambiados = "Precios cambiados";
    public const string HojaCuadre = "Cuadre con el corte";
    public const string HojaBitacora = "Bitácora de copias";
    public const string HojaComoLeerLaBitacora = "Cómo leer la bitácora";

    public static byte[] Armar(ImpresionesPorPeriodoDto d, QuienExporta quien, CancellationToken ct = default)
    {
        using var libro = LibroExcel.Nuevo();
        var titulo = $"Impresiones por período: {TextosDeReportes.Periodo(d.Desde, d.Hasta, d.Hoy, conAnio: true)}";
        List<string?> notas =
        [
            d.Piloto ? TextosDeImpresionesPorPeriodo.Piloto : null,
            TextosDeImpresionesPorPeriodo.ComoCuenta,
            d.VeCosto ? TextosDeImpresionesPorPeriodo.ComoCuentaElCosto : null,
        ];
        Resumenes(libro.AddWorksheet(HojaResumen), "TablaPorTipo", "Tipo", d.PorTipo, d, quien, $"{titulo}, por tipo", notas, conTotal: true);
        Resumenes(libro.AddWorksheet(HojaPorDia), "TablaPorDia", null, d.Dias, d, quien, $"{titulo}, por día", notas, conTotal: true);
        Resumenes(libro.AddWorksheet(HojaPorAtendio), "TablaPorAtendio", "Atendió", d.PorAtendio, d, quien, $"{titulo}, por quién atendió", notas);
        Resumenes(libro.AddWorksheet(HojaPorPc), "TablaPorPc", "PC", d.PorPc, d, quien, $"{titulo}, por PC", notas);
        Resumenes(libro.AddWorksheet(HojaPorImpresora), "TablaPorImpresora", "Impresora", d.PorImpresora, d, quien, $"{titulo}, por impresora", notas);
        ct.ThrowIfCancellationRequested();
        NoVendidas(libro.AddWorksheet(HojaNoVendidas), d, quien, titulo, notas);
        Faltaron(libro.AddWorksheet(HojaFaltaron), d, quien, titulo, notas);
        PreciosCambiados(libro.AddWorksheet(HojaPreciosCambiados), d, quien, titulo, notas);
        if (d.Cuadre is { } cuadre)
            Cuadre(libro.AddWorksheet(HojaCuadre), cuadre, quien, titulo);
        ct.ThrowIfCancellationRequested();
        Impresiones(libro.AddWorksheet(HojaImpresiones), d, quien, titulo, notas);
        ct.ThrowIfCancellationRequested();
        Servicios(libro, d, quien, titulo, notas);
        if (d.Bitacora is { } bitacora)
        {
            Bitacora(libro.AddWorksheet(HojaBitacora), bitacora, d, quien, titulo);
            ComoLeer(libro.AddWorksheet(HojaComoLeerLaBitacora), bitacora, quien, titulo);
        }
        return LibroExcel.Bytes(libro);
    }

    /// <summary>Un paso del cuadre con el corte: qué es y cuánto.</summary>
    private sealed record PasoDelCuadre(string Paso, long Centavos);

    /// <summary>
    /// Cómo cuadra con el corte (auditoría 2, A8-07): cada paso, del «Cobrado» por el día en que se imprimió al «Impresiones» del corte, y las
    /// ventas en que no cuadra, si hay.
    /// </summary>
    private static void Cuadre(IXLWorksheet hoja, CuadreConElCorteDto c, QuienExporta quien, string titulo)
    {
        List<string?> notas =
        [
            TextosDeImpresionesPorPeriodo.ComoCuadra,
            c.PorRevisar != 0 ? TextosDeImpresionesPorPeriodo.PorRevisar(Formato.Dinero(Math.Abs(c.PorRevisar))) : null,
        ];
        var fila = LibroExcel.Encabezado(hoja, quien, $"{titulo}, cómo cuadra con el corte", notas);
        List<PasoDelCuadre> pasos =
        [
            new("Cobrado de lo impreso en estos días", c.CobradoDeLoImpreso),
            new($"− Se cobró en una venta de otro día ({c.CuantasCobradasOtroDia})", -c.CobradoOtroDia),
            new($"+ Se imprimió otro día y se cobró en estos días ({c.CuantasImpresasOtroDia})", c.ImpresoOtroDia),
            new("= Cobrado en las ventas de estos días", c.CobradoEnEstosDias),
            new("− Servicios con su producto (CURP, RECIBO, ACTA): van en su propio renglón", -c.ConSuProducto),
            new("+ De Control Print, en los mismos renglones", c.DeControlPrint),
            new("+ Devuelto después (el corte lo resta en las devoluciones)", c.Devuelto),
            new("Sin explicar (para revisar)", c.PorRevisar),
            new("= En el corte: «Impresiones» y «Copias»", c.EnElCorte),
        ];
        var ultima = LibroExcel.Tabla(hoja, fila, "TablaCuadre",
        [
            new Columna<PasoDelCuadre>("Paso", p => p.Paso, Ancho: 70),
            new Columna<PasoDelCuadre>("Importe", p => p.Centavos, FormatoCelda.Dinero, 14),
        ], pasos, "Nada cobrado en esos días.");
        if (c.VentasPorRevisar.Count > 0)
            LibroExcel.Tabla(hoja, ultima + 2, "TablaCuadreVentas",
            [
                new Columna<VentaQueNoCuadraDto>("Venta", v => v.Folio, Ancho: 12),
                new Columna<VentaQueNoCuadraDto>("Fecha y hora", v => v.CobradaLocal, FormatoCelda.FechaYHora, 17),
                new Columna<VentaQueNoCuadraDto>("En el renglón", v => v.EnElRenglon, FormatoCelda.Dinero, 14),
                new Columna<VentaQueNoCuadraDto>("Sus impresiones", v => v.DeSusImpresiones, FormatoCelda.Dinero, 14),
            ], c.VentasPorRevisar, "", congelar: false);
    }

    /// <summary>
    /// La bitácora de copias (docs/propuestas/cuenta-de-copias.md, paso 1), con «Rastreo de copias» encendido: cada hora, el total de cada día y lo
    /// cobrado por producto, servicio y cajero. Lo contado son caras; lo cobrado, piezas.
    /// </summary>
    private static void Bitacora(IXLWorksheet hoja, BitacoraDeCopiasDto b, ImpresionesPorPeriodoDto d, QuienExporta quien, string titulo)
    {
        List<string?> notas =
        [
            "Lo contado son caras (una copia a doble cara cuenta 2); lo cobrado, piezas (se cobra 1). Vacío: sin dato (la impresora no separa las copias, o no se pudo contar).",
            d.Piloto ? "Solo las ventas del POS: las copias cobradas en eleventa no se cuentan aquí." : "Solo las ventas del POS.",
            b.SinProductosDeCopias ? "La sucursal no ha dicho qué productos son copias: solo cuentan las de F2." : null,
            b.SinVentasDelPos ? TextosDeLaBitacora.SinVentasDelPosEnElPeriodo : null,
            "Lo contado no tiene cajero (la impresora no sabe quién la usó): por cajero, solo lo cobrado.",
            TextosDeLaBitacora.Cobraban,
        ];
        var fila = LibroExcel.Encabezado(hoja, quien, $"{titulo}, bitácora de copias", notas);
        List<Columna<HoraDeLaBitacoraDto>> Columnas(bool porDia) =>
        [
            porDia ? new("Día", h => DateOnly.FromDateTime(h.Inicio), FormatoCelda.Fecha, 13) : new("Hora", h => h.Inicio, FormatoCelda.FechaYHora, 17),
            new("Contó la impresora", h => h.Contado, FormatoCelda.Entero, 12),
            new("Caras copiadas", h => h.CarasCopiadas, FormatoCelda.Entero, 12),
            new("De ellas, a color", h => h.CarasCopiadasColor, FormatoCelda.Entero, 12),
            new("Impreso", h => h.Impreso, FormatoCelda.Entero, 10),
            new("Desde las PC", h => h.DesdePc, FormatoCelda.Entero, 11),
            new("Impreso sin PC", h => h.SinPc, FormatoCelda.Entero, 11),
            new("Copias cobradas", h => h.CopiasCobradas, FormatoCelda.Cantidad, 12),
            new("Posible sin cobrar (aprox.)", h => h.PosibleSinCobrar, FormatoCelda.Entero, 13),
            new("Tarjetas cobradas (caras)", h => h.TarjetasCobradas, FormatoCelda.Entero, 13),
            new("Servicios vendidos", h => h.ServiciosVendidos, FormatoCelda.Cantidad, 12),
            new("Cobrado por monto", h => h.PorMontoCentavos, FormatoCelda.Dinero, 13),
            new("Cobraban", h => string.Join(", ", h.Cobraban ?? []), Ancho: 24),
            new("Fuera de lo normal", h => h.FueraDeLoNormal, Ancho: 40),
            new("Notas", h => string.Join(" ", new[] { h.SinEstimar }.Concat(h.Notas).OfType<string>()), Ancho: 50),
        ];
        var ultima = LibroExcel.Tabla(hoja, fila, "TablaBitacoraPorDia", Columnas(true), b.Dias, "Nada contado ni cobrado en esos días.");
        ultima = LibroExcel.Tabla(hoja, ultima + 2, "TablaBitacora", Columnas(false), b.Horas, "Nada contado ni cobrado en esos días.", congelar: false);
        List<Columna<CobradoEnLaBitacoraDto>> cobrado =
        [
            new("Producto, servicio o cajero", c => c.Nombre, Ancho: 30),
            new("Cuántos", c => c.Cantidad, FormatoCelda.Cantidad, 11),
            new("Importe", c => c.ImporteCentavos, FormatoCelda.Dinero, 13),
        ];
        ultima = LibroExcel.Tabla(hoja, ultima + 2, "TablaBitacoraProductos", cobrado, b.Productos, "Sin copias ni cobros por monto.", congelar: false);
        ultima = LibroExcel.Tabla(hoja, ultima + 2, "TablaBitacoraServicios", cobrado, b.Servicios, "Sin servicios vendidos.", congelar: false);
        LibroExcel.Tabla(hoja, ultima + 2, "TablaBitacoraPorCajero",
        [
            new("Cajero", c => c.Nombre, Ancho: 30),
            new("Copias cobradas", c => c.Cantidad, FormatoCelda.Cantidad, 12),
            new("Cobrado por monto", c => c.ImporteCentavos, FormatoCelda.Dinero, 13),
        ], b.PorCajero, "Nadie cobró copias.", congelar: false);
    }

    /// <summary>Cómo leer la bitácora (el dueño, 2026-12-01): los tres casos, dónde se ve cada uno, los cuidados y lo usual.</summary>
    private static void ComoLeer(IXLWorksheet hoja, BitacoraDeCopiasDto b, QuienExporta quien, string titulo)
    {
        var fila = LibroExcel.Encabezado(hoja, quien, $"{titulo}, {TextosDeLaBitacora.Titulo.ToLowerInvariant()}", []);
        hoja.Column(1).Width = 60;
        hoja.Column(2).Width = 90;
        foreach (var (caso, donde) in TextosDeLaBitacora.Casos)
        {
            hoja.Cell(fila, 1).Value = caso;
            hoja.Cell(fila, 2).Value = donde;
            hoja.Row(fila).Style.Alignment.SetWrapText();
            fila++;
        }
        fila++;
        foreach (var cuidado in TextosDeLaBitacora.Cuidados)
        {
            hoja.Cell(fila, 1).Value = cuidado;
            fila++;
        }
        fila++;
        hoja.Cell(fila, 1).Value = b.LoNormal;
    }

    /// <summary>Las columnas de cada grupo: lo que se imprimió, su cobro y, con el permiso, su costo y su utilidad.</summary>
    public static List<Columna<ResumenImpresionesDto>> Columnas(string? grupo, bool veCosto)
    {
        var columnas = new List<Columna<ResumenImpresionesDto>>
        {
            grupo is null ? new("Día", r => r.Fecha, FormatoCelda.Fecha, 13) : new(grupo, r => r.Nombre, Ancho: 26),
            new("Impresiones", r => r.Trabajos, FormatoCelda.Entero, 12),
            new("Caras", r => r.Caras, FormatoCelda.Entero, 9),
            new("En color", r => r.CarasColor, FormatoCelda.Entero, 9),
            new("Hojas", r => r.Hojas, FormatoCelda.Entero, 9),
            new("Cobradas", r => r.Cobradas, FormatoCelda.Entero, 10),
            new("Cobrado", r => r.CobradoCentavos, FormatoCelda.Dinero, 13),
            new("Por cobrar", r => r.PorCobrar, FormatoCelda.Entero, 10),
            new("Su precio", r => r.PorCobrarCentavos, FormatoCelda.Dinero, 13),
            new("No vendidas", r => r.NoVendidas, FormatoCelda.Entero, 11),
            new("Sin cobrar", r => r.NoVendidasCentavos, FormatoCelda.Dinero, 13),
            new("En trámite", r => r.EnTramite, FormatoCelda.Entero, 10),
        };
        if (veCosto)
            columnas.AddRange(
            [
                new("Costo", r => r.CostoCentavos, FormatoCelda.Dinero, 13),
                new("Costo de lo cobrado", r => r.CostoCobradoCentavos, FormatoCelda.Dinero, 15),
                new("Utilidad", r => r.UtilidadCentavos, FormatoCelda.Dinero, 13),
                new("Pérdida", r => r.PerdidaCentavos, FormatoCelda.Dinero, 13),
            ]);
        return columnas;
    }

    private static void Resumenes(IXLWorksheet hoja, string tabla, string? grupo, IReadOnlyList<ResumenImpresionesDto> renglones, ImpresionesPorPeriodoDto d,
        QuienExporta quien, string titulo, List<string?> notas, bool conTotal = false)
    {
        var fila = LibroExcel.Encabezado(hoja, quien, titulo, notas);
        var columnas = Columnas(grupo, d.VeCosto);
        var ultima = LibroExcel.Tabla(hoja, fila, tabla, columnas, renglones, "No se imprimió nada en esos días.");
        if (!conTotal || renglones.Count == 0)
            return;
        // El total, debajo de cada columna (fuera de la tabla: al ordenarla o filtrarla se queda abajo).
        var total = ultima + 1;
        hoja.Cell(total, 1).Value = "Total";
        for (var c = 1; c < columnas.Count; c++)
            LibroExcel.Valor(hoja.Cell(total, c + 1), columnas[c].Valor(d.Totales), columnas[c].Formato);
        hoja.Row(total).Style.Font.SetBold();
    }

    private static void NoVendidas(IXLWorksheet hoja, ImpresionesPorPeriodoDto d, QuienExporta quien, string titulo, List<string?> notas)
    {
        var fila = LibroExcel.Encabezado(hoja, quien, $"{titulo}, las no vendidas por motivo", notas);
        var columnas = new List<Columna<NoVendidasPorMotivoDto>>
        {
            new("Motivo", n => TextosDeImpresionesPorPeriodo.Motivo(n.Motivo), Ancho: 24),
            new("Cuántas", n => n.Cuantas, FormatoCelda.Entero, 10),
            new("Caras", n => n.Caras, FormatoCelda.Entero, 9),
            new("Sin cobrar", n => n.PrecioCentavos, FormatoCelda.Dinero, 13),
        };
        if (d.VeCosto)
            columnas.Add(new("Pérdida", n => n.CostoCentavos, FormatoCelda.Dinero, 13));
        LibroExcel.Tabla(hoja, fila, "TablaNoVendidas", columnas, d.NoVendidas, "No hubo no vendidas en esos días.");
    }

    private static void Faltaron(IXLWorksheet hoja, ImpresionesPorPeriodoDto d, QuienExporta quien, string titulo, List<string?> notas)
    {
        var fila = LibroExcel.Encabezado(hoja, quien, $"{titulo}, las hojas que faltaron",
            [.. notas, "La impresora contó menos caras de las que se mandaron: un atasco o una cancelación en el panel."]);
        LibroExcel.Tabla(hoja, fila, "TablaFaltaron",
        [
            new("Fecha y hora", f => f.FechaLocal, FormatoCelda.FechaYHora, 17),
            new("Documento", f => f.Documento, Ancho: 36),
            new("Impresión del día", f => f.NumeroDelDia, FormatoCelda.Entero, 10),
            new("PC", f => f.Pc, Ancho: 14),
            new("Impresora", f => f.Impresora, Ancho: 16),
            new("Atendió", f => f.Atendio, Ancho: 18),
            new("Caras mandadas", f => f.Caras, FormatoCelda.Entero, 11),
            new("Caras que salieron", f => f.CarasContadas, FormatoCelda.Entero, 11),
            new("Cobro", f => TextosDeImpresionesPorPeriodo.Cobro(f.Cobro), Ancho: 13),
            new("Solo lo que salió", f => f.SoloLoQueSalio ? "Sí" : "No", Ancho: 11),
            new("Precio", f => f.PrecioCentavos, FormatoCelda.Dinero, 12),
        ], d.Faltaron, "No faltaron hojas en esos días.");
    }

    /// <summary>
    /// Los servicios (2026-11-28; docs/propuestas/servicios-en-las-impresiones.md): los marcados en F2, uno por renglón y por tipo, y lo que se
    /// reconoce por el nombre, del POS y del historial de Control Print. Solo para medir: lo cobrado ya está en las impresiones.
    /// </summary>
    private static void Servicios(XLWorkbook libro, ImpresionesPorPeriodoDto d, QuienExporta quien, string titulo, List<string?> notas)
    {
        List<string?> deServicios = [.. notas, TextosDeImpresionesPorPeriodo.ComoCuentanLosServicios];
        var hoja = libro.AddWorksheet(HojaServicios);
        var fila = LibroExcel.Encabezado(hoja, quien, $"{titulo}, los servicios marcados", deServicios);
        var columnas = new List<Columna<ServicioDelPeriodoDto>>
        {
            new("Impreso", x => x.ImpresoLocal, FormatoCelda.FechaYHora, 17),
            new("Marcado", x => x.MarcadoLocal, FormatoCelda.FechaYHora, 17),
            new("Servicio", x => x.Servicio, Ancho: 20),
            new("Nota", x => x.Nota, Ancho: 28),
            new("Sugería F2", x => x.Sugerido, Ancho: 18),
            new("Impresiones", x => x.Impresiones, FormatoCelda.Entero, 11),
            new("Páginas", x => x.Paginas, FormatoCelda.Entero, 9),
            new("Caras", x => x.Caras, FormatoCelda.Entero, 9),
            new("En color", x => x.CarasColor, FormatoCelda.Entero, 9),
            new("Se cobró", x => x.CobradoCentavos, FormatoCelda.Dinero, 12),
            new("Imprimirlo", x => x.PrecioImpresionCentavos, FormatoCelda.Dinero, 12),
            new("Por el servicio", x => x.CobradoCentavos - x.PrecioImpresionCentavos, FormatoCelda.Dinero, 13),
        };
        if (d.VeCosto)
            columnas.Add(new("Costo", x => x.CostoCentavos, FormatoCelda.Dinero, 12));
        columnas.AddRange(
        [
            new("Documentos", x => x.Documentos, Ancho: 40),
            new("PC", x => x.Pc, Ancho: 14),
            new("Atendió", x => x.Atendio, Ancho: 18),
            new("Cobro", x => TextosDeImpresionesPorPeriodo.Cobro(x.Cobro), Ancho: 13),
        ]);
        LibroExcel.Tabla(hoja, fila, "TablaServicios", columnas, d.Servicios ?? [], "No se marcó ningún servicio en esos días.");

        hoja = libro.AddWorksheet(HojaServiciosPorTipo);
        fila = LibroExcel.Encabezado(hoja, quien, $"{titulo}, los servicios marcados por tipo", deServicios);
        var porTipo = new List<Columna<ServiciosPorTipoDto>>
        {
            new("Servicio", x => x.Servicio, Ancho: 20),
            new("Servicios", x => x.Servicios, FormatoCelda.Entero, 10),
            new("Impresiones", x => x.Impresiones, FormatoCelda.Entero, 11),
            new("Caras", x => x.Caras, FormatoCelda.Entero, 9),
            new("Se cobró", x => x.CobradoCentavos, FormatoCelda.Dinero, 12),
            new("Imprimirlos", x => x.PrecioImpresionCentavos, FormatoCelda.Dinero, 12),
            new("Por el servicio", x => x.CobradoCentavos - x.PrecioImpresionCentavos, FormatoCelda.Dinero, 13),
        };
        if (d.VeCosto)
            porTipo.Add(new("Costo", x => x.CostoCentavos, FormatoCelda.Dinero, 12));
        LibroExcel.Tabla(hoja, fila, "TablaServiciosPorTipo", porTipo, d.ServiciosPorTipo ?? [], "No se marcó ningún servicio en esos días.");

        hoja = libro.AddWorksheet(HojaReconocidos);
        fila = LibroExcel.Encabezado(hoja, quien, $"{titulo}, lo que se reconoce por el nombre", [.. notas, TextosDeImpresionesPorPeriodo.ComoSeReconocen]);
        var reconocidos = new List<Columna<ReconocidosPorTipoDto>>
        {
            new("Servicio", x => x.Servicio, Ancho: 20),
            new("De dónde", x => x.Origen, Ancho: 14),
            new("Impresiones", x => x.Trabajos, FormatoCelda.Entero, 11),
            new("Caras", x => x.Caras, FormatoCelda.Entero, 9),
            new("Imprimirlas", x => x.PrecioCentavos, FormatoCelda.Dinero, 12),
            new("Marcadas como servicio", x => x.Marcados, FormatoCelda.Entero, 12),
        };
        if (d.VeCosto)
            reconocidos.Insert(5, new("Costo", x => x.CostoCentavos, FormatoCelda.Dinero, 12));
        LibroExcel.Tabla(hoja, fila, "TablaReconocidos", reconocidos, d.Reconocidos ?? [], "Nada se reconoce por el nombre en esos días.");
    }

    /// <summary>
    /// Los precios cambiados a mano (2026-11-29): primero cuántos cambió cada quien y cuánto de más o de menos, luego cada uno, con lo que tenía,
    /// lo que se cobra y su nota.
    /// </summary>
    private static void PreciosCambiados(IXLWorksheet hoja, ImpresionesPorPeriodoDto d, QuienExporta quien, string titulo, List<string?> notas)
    {
        var cambiados = d.PreciosCambiados ?? [];
        var fila = LibroExcel.Encabezado(hoja, quien, $"{titulo}, los precios cambiados",
            [.. notas, "Cambiados a mano con Ctrl+E en F2. «De más» y «de menos» son contra el precio que tenían (el calculado, el cotizado o el de solo lo que salió)."]);
        var porQuien = cambiados.GroupBy(c => c.Cambio ?? ReporteDeQuien)
            .Select(g => new CambiosPorQuien(g.Key, g.Count(), g.Where(c => c.DiferenciaCentavos > 0).Sum(c => c.DiferenciaCentavos),
                -g.Where(c => c.DiferenciaCentavos < 0).Sum(c => c.DiferenciaCentavos)))
            .OrderByDescending(c => c.Cambios).ThenBy(c => c.Quien, StringComparer.CurrentCulture).ToList();
        fila = LibroExcel.Tabla(hoja, fila, "TablaPreciosPorQuien",
        [
            new("Lo cambió", c => c.Quien, Ancho: 18),
            new("Impresiones", c => c.Cambios, FormatoCelda.Entero, 12),
            new("De más", c => c.DeMasCentavos, FormatoCelda.Dinero, 12),
            new("De menos", c => c.DeMenosCentavos, FormatoCelda.Dinero, 12),
        ], porQuien, "No se cambió el precio de ninguna en esos días.", congelar: false);
        if (cambiados.Count == 0)
            return;
        LibroExcel.Tabla(hoja, fila + 2, "TablaPreciosCambiados",
        [
            new("Fecha y hora", c => c.FechaLocal, FormatoCelda.FechaYHora, 17),
            new("Documento", c => c.Documento, Ancho: 36),
            new("Impresión del día", c => c.NumeroDelDia, FormatoCelda.Entero, 10),
            new("PC", c => c.Pc, Ancho: 14),
            new("Atendió", c => c.Atendio, Ancho: 18),
            new("Lo cambió", c => c.Cambio, Ancho: 18),
            new("Cuándo", c => c.CuandoLocal, FormatoCelda.FechaYHora, 17),
            new("Precio de antes", c => c.AntesCentavos, FormatoCelda.Dinero, 12),
            new("Precio", c => c.PrecioCentavos, FormatoCelda.Dinero, 12),
            new("Diferencia", c => c.DiferenciaCentavos, FormatoCelda.Dinero, 12),
            new("Nota", c => c.Nota, Ancho: 30),
            new("Cobro", c => TextosDeImpresionesPorPeriodo.Cobro(c.Cobro), Ancho: 13),
        ], cambiados, "", congelar: false);
    }

    private const string ReporteDeQuien = "Sin nombre";

    private sealed record CambiosPorQuien(string Quien, int Cambios, long DeMasCentavos, long DeMenosCentavos);

    private static void Impresiones(IXLWorksheet hoja, ImpresionesPorPeriodoDto d, QuienExporta quien, string titulo, List<string?> notas)
    {
        var fila = LibroExcel.Encabezado(hoja, quien, $"{titulo}, cada impresión", notas);
        var columnas = new List<Columna<TrabajoDelPeriodoDto>>
        {
            new("Fecha y hora", t => t.FechaLocal, FormatoCelda.FechaYHora, 17),
            new("Tipo", t => TextosDeImpresionesPorPeriodo.Tipo(t.Tipo), Ancho: 18),
            new("Documento", t => t.Documento, Ancho: 36),
            new("Impresión del día", t => t.NumeroDelDia, FormatoCelda.Entero, 10),
            new("PC", t => t.Pc, Ancho: 14),
            new("Impresora", t => t.Impresora, Ancho: 16),
            new("Atendió", t => t.Atendio, Ancho: 18),
            new("Páginas", t => t.Paginas, FormatoCelda.Entero, 9),
            new("Copias", t => t.Copias, FormatoCelda.Entero, 9),
            new("Caras", t => t.Caras, FormatoCelda.Entero, 9),
            new("En color", t => t.CarasColor, FormatoCelda.Entero, 9),
            new("Hojas", t => t.Hojas, FormatoCelda.Entero, 9),
            new("Contó la impresora", t => t.CarasContadas, FormatoCelda.Entero, 11),
            new("Tamaño", t => t.Tamano, Ancho: 10),
            new("Papel", t => t.TipoPapel, Ancho: 14),
            new("Cobro", t => TextosDeImpresionesPorPeriodo.Cobro(t.Cobro), Ancho: 13),
            new("Motivo", t => t.Motivo is { } m ? TextosDeImpresionesPorPeriodo.Motivo(m) : null, Ancho: 18),
            new("Precio", t => t.PrecioCentavos, FormatoCelda.Dinero, 12),
        };
        if (d.VeCosto)
            columnas.Add(new("Costo", t => t.CostoCentavos, FormatoCelda.Dinero, 12));
        LibroExcel.Tabla(hoja, fila, "TablaImpresiones", columnas, d.Trabajos, "No se imprimió nada en esos días.");
    }
}
