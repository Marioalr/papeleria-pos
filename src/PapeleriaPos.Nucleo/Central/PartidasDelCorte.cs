using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using PapeleriaPos.Nucleo.Contratos;

namespace PapeleriaPos.Nucleo.Central;

/// <summary>
/// El corte del día como una lista de partidas, para el cuadre (docs/propuestas/central-cuadre.md, «El día cuadra como negocio»): cada
/// número del corte con un nombre fijo. La tienda saca las partidas de su corte y el central las del corte de su réplica, con este
/// mismo código, y se comparan nombre por nombre. Lo que se dice de una partida que no coincide es su nombre, nunca su número.
/// <para>
/// No entran los textos ni lo que depende del momento (<see cref="Excluidos"/>). Cada propiedad del corte está en
/// <see cref="EnPartidas"/> o en <see cref="Excluidos"/>: una prueba lo exige, y quien agregue un número al corte decide dónde va.
/// </para>
/// </summary>
public static class PartidasDelCorte
{
    /// <summary>
    /// El nombre con que se dice una partida que mandó la tienda y este programa no conoce: su texto lo eligió ella, así que ni se
    /// guarda ni se repite.
    /// </summary>
    public const string Desconocida = "desconocida";

    private const string Turnos = "turnos.";
    private const string Departamentos = "departamentos.";

    /// <summary>Las partidas de nombre fijo, cada una como se le dice a una persona.</summary>
    private static readonly Dictionary<string, string> Fijas = new(StringComparer.Ordinal)
    {
        ["ventas.tickets"] = "los tickets",
        ["ventas.vendido"] = "lo vendido",
        ["cobros.efectivo"] = "cobros en efectivo",
        ["cobros.tarjeta"] = "cobros con tarjeta",
        ["cobros.transferencia"] = "cobros por transferencia",
        ["cobros.fiado"] = "lo fiado",
        ["cobros.porVerificar"] = "transferencias por verificar",
        ["cobros.rechazadas"] = "transferencias rechazadas",
        ["cobros.rechazadasImporte"] = "el importe de las transferencias rechazadas",
        ["cobros.redondeo"] = "el redondeo en efectivo",
        ["movimientos.entradas"] = "entradas de efectivo",
        ["movimientos.salidas"] = "cuántas salidas de efectivo",
        ["movimientos.salidasImporte"] = "salidas de efectivo",
        ["devoluciones.cuantas"] = "cuántas devoluciones",
        ["devoluciones.importe"] = "devoluciones",
        ["cancelaciones.cuantas"] = "cuántas cancelaciones",
        ["cancelaciones.importe"] = "cancelaciones",
        ["abonos.cuantos"] = "cuántos abonos",
        ["abonos.importe"] = "abonos",
        ["impresiones.importe"] = "impresiones",
        ["dia.cerrado"] = "si el día se cerró",
        ["turnos.cuantos"] = "cuántos turnos",
        ["utilidad.venta"] = "lo vendido con costo",
        ["utilidad.costo"] = "el costo de lo vendido",
        ["utilidad.serviciosSinCosto"] = "los servicios sin costo",
        ["departamentos.cuantos"] = "cuántos departamentos vendieron",
        ["departamentos.impresiones"] = "impresiones (por departamento)",
        ["departamentos.impresionesCosto"] = "el costo de las impresiones",
        ["departamentos.articuloComun"] = "el artículo común",
        ["eleventa.tickets"] = "los tickets cobrados en eleventa",
        ["eleventa.cobrado"] = "lo cobrado en eleventa",
    };

    /// <summary>Las partidas de cada turno: van después de <c>turnos.&lt;su Id&gt;.</c></summary>
    private static readonly Dictionary<string, string> DeUnTurno = new(StringComparer.Ordinal)
    {
        ["tickets"] = "los tickets de un turno",
        ["vendido"] = "lo vendido de un turno",
        ["tarjeta"] = "la tarjeta de un turno",
        ["transferencia"] = "las transferencias de un turno",
        ["esperado"] = "lo esperado de un turno",
        ["contado"] = "lo contado de un turno",
        ["diferencia"] = "la diferencia de un turno",
        ["cerrado"] = "si un turno cerró",
        ["contingencia"] = "si un turno fue sin conexión",
    };

    /// <summary>Las partidas de cada departamento: van después de <c>departamentos.&lt;la huella de su nombre&gt;.</c></summary>
    private static readonly Dictionary<string, string> DeUnDepartamento = new(StringComparer.Ordinal)
    {
        ["venta"] = "lo vendido de un departamento",
        ["costo"] = "el costo de un departamento",
    };

    private static readonly Regex FormaDelTurno = new(
        @"^turnos\.[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}\.(?<que>[A-Za-z]+)\z", RegexOptions.CultureInvariant);

    private static readonly Regex FormaDelDepartamento = new(@"^departamentos\.[0-9a-f]{16}\.(?<que>[A-Za-z]+)\z", RegexOptions.CultureInvariant);

    /// <summary>
    /// Las propiedades del corte que entran en alguna partida, como <c>Tipo.Propiedad</c>: su número, o que estén o no. El Id de un
    /// turno y el nombre de un departamento entran en el nombre de sus partidas.
    /// </summary>
    public static IReadOnlySet<string> EnPartidas { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        De<CorteDelDiaDto>(nameof(CorteDelDiaDto.Turnos)), De<CorteDelDiaDto>(nameof(CorteDelDiaDto.VendidoCentavos)),
        De<CorteDelDiaDto>(nameof(CorteDelDiaDto.Tickets)), De<CorteDelDiaDto>(nameof(CorteDelDiaDto.EfectivoCentavos)),
        De<CorteDelDiaDto>(nameof(CorteDelDiaDto.TarjetaCentavos)), De<CorteDelDiaDto>(nameof(CorteDelDiaDto.TransferenciaCentavos)),
        De<CorteDelDiaDto>(nameof(CorteDelDiaDto.FiadoCentavos)), De<CorteDelDiaDto>(nameof(CorteDelDiaDto.TransferenciasPorVerificar)),
        De<CorteDelDiaDto>(nameof(CorteDelDiaDto.Salidas)), De<CorteDelDiaDto>(nameof(CorteDelDiaDto.EntradasCentavos)),
        De<CorteDelDiaDto>(nameof(CorteDelDiaDto.Devoluciones)), De<CorteDelDiaDto>(nameof(CorteDelDiaDto.DevolucionesCentavos)),
        De<CorteDelDiaDto>(nameof(CorteDelDiaDto.Cancelaciones)), De<CorteDelDiaDto>(nameof(CorteDelDiaDto.CancelacionesCentavos)),
        De<CorteDelDiaDto>(nameof(CorteDelDiaDto.Abonos)), De<CorteDelDiaDto>(nameof(CorteDelDiaDto.AbonosCentavos)),
        De<CorteDelDiaDto>(nameof(CorteDelDiaDto.ImpresionesCentavos)), De<CorteDelDiaDto>(nameof(CorteDelDiaDto.Cierre)),
        De<CorteDelDiaDto>(nameof(CorteDelDiaDto.Utilidad)), De<CorteDelDiaDto>(nameof(CorteDelDiaDto.PorDepartamento)),
        De<CorteDelDiaDto>(nameof(CorteDelDiaDto.TransferenciasRechazadas)),
        De<CorteDelDiaDto>(nameof(CorteDelDiaDto.TransferenciasRechazadasCentavos)),
        De<CorteDelDiaDto>(nameof(CorteDelDiaDto.RedondeoCentavos)),
        De<CorteDelDiaDto>(nameof(CorteDelDiaDto.CobradoEnEleventa)),

        De<CobradoEnEleventaDto>(nameof(CobradoEnEleventaDto.Tickets)),
        De<CobradoEnEleventaDto>(nameof(CobradoEnEleventaDto.TotalCentavos)),

        De<TurnoDelDiaDto>(nameof(TurnoDelDiaDto.Id)), De<TurnoDelDiaDto>(nameof(TurnoDelDiaDto.CerradoLocal)),
        De<TurnoDelDiaDto>(nameof(TurnoDelDiaDto.Tickets)), De<TurnoDelDiaDto>(nameof(TurnoDelDiaDto.VendidoCentavos)),
        De<TurnoDelDiaDto>(nameof(TurnoDelDiaDto.TarjetaCentavos)), De<TurnoDelDiaDto>(nameof(TurnoDelDiaDto.TransferenciaCentavos)),
        De<TurnoDelDiaDto>(nameof(TurnoDelDiaDto.EsperadoCentavos)), De<TurnoDelDiaDto>(nameof(TurnoDelDiaDto.ContadoCentavos)),
        De<TurnoDelDiaDto>(nameof(TurnoDelDiaDto.DiferenciaCentavos)), De<TurnoDelDiaDto>(nameof(TurnoDelDiaDto.EnContingencia)),

        De<SalidaDelDiaDto>(nameof(SalidaDelDiaDto.Veces)), De<SalidaDelDiaDto>(nameof(SalidaDelDiaDto.MontoCentavos)),

        De<UtilidadDelDiaDto>(nameof(UtilidadDelDiaDto.VentaCentavos)), De<UtilidadDelDiaDto>(nameof(UtilidadDelDiaDto.CostoCentavos)),
        De<UtilidadDelDiaDto>(nameof(UtilidadDelDiaDto.ServiciosSinCostoCentavos)),

        De<VentasPorDepartamentoDto>(nameof(VentasPorDepartamentoDto.Departamentos)),
        De<VentasPorDepartamentoDto>(nameof(VentasPorDepartamentoDto.ImpresionesCentavos)),
        De<VentasPorDepartamentoDto>(nameof(VentasPorDepartamentoDto.ImpresionesCostoCentavos)),
        De<VentasPorDepartamentoDto>(nameof(VentasPorDepartamentoDto.ArticuloComunCentavos)),

        De<DepartamentoDelDiaDto>(nameof(DepartamentoDelDiaDto.Departamento)), De<DepartamentoDelDiaDto>(nameof(DepartamentoDelDiaDto.VentaCentavos)),
        De<DepartamentoDelDiaDto>(nameof(DepartamentoDelDiaDto.CostoCentavos)),
    };

    /// <summary>Las propiedades del corte que no entran en ninguna partida, como <c>Tipo.Propiedad</c>, cada una con su porqué.</summary>
    public static IReadOnlyDictionary<string, string> Excluidos { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [De<CorteDelDiaDto>(nameof(CorteDelDiaDto.Fecha))] = "Es el día del que son las partidas: va junto a ellas, no dentro.",
        [De<CorteDelDiaDto>(nameof(CorteDelDiaDto.PorQueNoSeCierra))] = "Texto, y depende del momento y de las cajas conectadas.",
        [De<CorteDelDiaDto>(nameof(CorteDelDiaDto.Avisos))] = "Texto, y depende del momento y de las cajas conectadas.",
        [De<CorteDelDiaDto>(nameof(CorteDelDiaDto.Piloto))] = "No se calcula: lo dice la tienda, y con eso se repite la cuenta.",
        [De<CorteDelDiaDto>(nameof(CorteDelDiaDto.DeOtroDia))] = "Sale del día y de la hora, que ya son los mismos en los dos lados.",
        [De<CorteDelDiaDto>(nameof(CorteDelDiaDto.Copias))] = "Texto: el renglón de la cuenta de copias.",
        [De<CorteDelDiaDto>(nameof(CorteDelDiaDto.IntegridadBitacora))] = "Texto: la comprobación de la cadena de la bitácora.",
        [De<CorteDelDiaDto>(nameof(CorteDelDiaDto.CuadreConEleventa))] = "Estado local del puente: la bandeja y Firebird solo están en la tienda, no en la réplica del central.",

        [De<CobradoEnEleventaDto>(nameof(CobradoEnEleventaDto.HastaLocal))] = "Una hora: los límites del rango ya están en la marca que subió.",
        [De<CobradoEnEleventaDto>(nameof(CobradoEnEleventaDto.DesdeLocal))] = "Una hora: los límites del rango ya están en la marca que subió.",

        [De<CuadreConEleventaDto>(nameof(CuadreConEleventaDto.Estado))] = "Estado local del puente: no sube al central.",
        [De<CuadreConEleventaDto>(nameof(CuadreConEleventaDto.Enviadas))] = "Cuenta local de la bandeja del puente: no sube al central.",
        [De<CuadreConEleventaDto>(nameof(CuadreConEleventaDto.TotalEnviadoPosCentavos))] = "Cuenta local de la bandeja del puente: no sube al central.",
        [De<CuadreConEleventaDto>(nameof(CuadreConEleventaDto.TotalEnEleventaCentavos))] = "Lectura directa de Firebird en la tienda: no existe en la réplica del central.",
        [De<CuadreConEleventaDto>(nameof(CuadreConEleventaDto.Pendientes))] = "Cuenta local de la bandeja del puente: no sube al central.",
        [De<CuadreConEleventaDto>(nameof(CuadreConEleventaDto.PorRevisar))] = "Cuenta local de la bandeja del puente: no sube al central.",
        [De<CuadreConEleventaDto>(nameof(CuadreConEleventaDto.ConDiferencia))] = "Lectura local de Firebird y bandeja: no existe en la réplica del central.",
        [De<CuadreConEleventaDto>(nameof(CuadreConEleventaDto.Detalle))] = "Texto: resumen del cuadre con eleventa.",

        [De<TurnoDelDiaDto>(nameof(TurnoDelDiaDto.CajaId))] = "Un identificador, no una cuenta: lo cuida la comparación de filas.",
        [De<TurnoDelDiaDto>(nameof(TurnoDelDiaDto.Caja))] = "Un nombre.",
        [De<TurnoDelDiaDto>(nameof(TurnoDelDiaDto.Cajero))] = "Un nombre.",
        [De<TurnoDelDiaDto>(nameof(TurnoDelDiaDto.AbiertoLocal))] = "Una hora, no una cuenta: la cuida la comparación de filas.",
        [De<TurnoDelDiaDto>(nameof(TurnoDelDiaDto.CorteEnEleventa))] = "Texto, y no lo llena el corte: lo agrega el servicio en el piloto.",

        [De<SalidaDelDiaDto>(nameof(SalidaDelDiaDto.Motivo))] = "Texto escrito a mano: las salidas entran sumadas, sin su motivo.",

        [De<UtilidadDelDiaDto>(nameof(UtilidadDelDiaDto.UtilidadCentavos))] = "Sale de la venta y del costo, que ya son partidas.",
        [De<UtilidadDelDiaDto>(nameof(UtilidadDelDiaDto.MargenCentesimas))] = "Sale de la venta y del costo, que ya son partidas.",

        [De<VentasPorDepartamentoDto>(nameof(VentasPorDepartamentoDto.TotalCentavos))] = "Es la suma de lo que ya son partidas.",
        [De<VentasPorDepartamentoDto>(nameof(VentasPorDepartamentoDto.ImpresionesUtilidadCentavos))] = "Sale de dos partidas.",
        [De<VentasPorDepartamentoDto>(nameof(VentasPorDepartamentoDto.ImpresionesMargenCentesimas))] = "Sale de dos partidas.",

        [De<DepartamentoDelDiaDto>(nameof(DepartamentoDelDiaDto.UtilidadCentavos))] = "Sale de la venta y del costo, que ya son partidas.",
        [De<DepartamentoDelDiaDto>(nameof(DepartamentoDelDiaDto.MargenCentesimas))] = "Sale de la venta y del costo, que ya son partidas.",

        [De<CierreDelDiaDto>(nameof(CierreDelDiaDto.CerradoLocal))] = "Una hora: de un cierre entra solo que lo haya.",
        [De<CierreDelDiaDto>(nameof(CierreDelDiaDto.CerradoPor))] = "Un nombre.",
        [De<CierreDelDiaDto>(nameof(CierreDelDiaDto.Resumen))] = "Solo viene en la respuesta al cerrar el día.",
        [De<CierreDelDiaDto>(nameof(CierreDelDiaDto.CambioAlCerrar))] = "Texto: qué decía el día al cerrarlo si luego dejó de cuadrar.",
    };

    /// <summary>
    /// Las partidas de un corte del día: un nombre y un número entero (tickets, veces, centavos, o 1 y 0 para un sí y un no). Lo que
    /// el corte no trae (lo contado de un turno abierto, la utilidad sin su permiso) no es una partida en cero: no está.
    /// </summary>
    public static SortedDictionary<string, long> De(CorteDelDiaDto corte)
    {
        var partidas = new SortedDictionary<string, long>(StringComparer.Ordinal)
        {
            ["ventas.tickets"] = corte.Tickets,
            ["ventas.vendido"] = corte.VendidoCentavos,
            ["cobros.efectivo"] = corte.EfectivoCentavos,
            ["cobros.tarjeta"] = corte.TarjetaCentavos,
            ["cobros.transferencia"] = corte.TransferenciaCentavos,
            ["cobros.fiado"] = corte.FiadoCentavos,
            ["cobros.porVerificar"] = corte.TransferenciasPorVerificar,
            ["cobros.rechazadas"] = corte.TransferenciasRechazadas,
            ["cobros.rechazadasImporte"] = corte.TransferenciasRechazadasCentavos,
            ["cobros.redondeo"] = corte.RedondeoCentavos,
            ["movimientos.entradas"] = corte.EntradasCentavos,
            ["movimientos.salidas"] = corte.Salidas.Sum(s => (long)s.Veces),
            ["movimientos.salidasImporte"] = corte.Salidas.Sum(s => s.MontoCentavos),
            ["devoluciones.cuantas"] = corte.Devoluciones,
            ["devoluciones.importe"] = corte.DevolucionesCentavos,
            ["cancelaciones.cuantas"] = corte.Cancelaciones,
            ["cancelaciones.importe"] = corte.CancelacionesCentavos,
            ["abonos.cuantos"] = corte.Abonos,
            ["abonos.importe"] = corte.AbonosCentavos,
            ["impresiones.importe"] = corte.ImpresionesCentavos,
            ["dia.cerrado"] = corte.Cierre is null ? 0 : 1,
            ["turnos.cuantos"] = corte.Turnos.Count,
        };
        foreach (var turno in corte.Turnos)
        {
            var suyo = $"{Turnos}{turno.Id:D}.";
            Sumar(partidas, suyo + "tickets", turno.Tickets);
            Sumar(partidas, suyo + "vendido", turno.VendidoCentavos);
            Sumar(partidas, suyo + "tarjeta", turno.TarjetaCentavos);
            Sumar(partidas, suyo + "transferencia", turno.TransferenciaCentavos);
            Sumar(partidas, suyo + "esperado", turno.EsperadoCentavos);
            Sumar(partidas, suyo + "contado", turno.ContadoCentavos);
            Sumar(partidas, suyo + "diferencia", turno.DiferenciaCentavos);
            Sumar(partidas, suyo + "cerrado", turno.CerradoLocal is null ? 0 : 1);
            Sumar(partidas, suyo + "contingencia", turno.EnContingencia ? 1 : 0);
        }
        if (corte.Utilidad is { } utilidad)
        {
            partidas["utilidad.venta"] = utilidad.VentaCentavos;
            partidas["utilidad.costo"] = utilidad.CostoCentavos;
            partidas["utilidad.serviciosSinCosto"] = utilidad.ServiciosSinCostoCentavos;
        }
        if (corte.PorDepartamento is { } porDepartamento)
        {
            partidas["departamentos.cuantos"] = porDepartamento.Departamentos.Count;
            partidas["departamentos.impresiones"] = porDepartamento.ImpresionesCentavos;
            Sumar(partidas, "departamentos.impresionesCosto", porDepartamento.ImpresionesCostoCentavos);
            partidas["departamentos.articuloComun"] = porDepartamento.ArticuloComunCentavos;
            foreach (var departamento in porDepartamento.Departamentos)
            {
                // Dos departamentos con el mismo nombre suman en la misma partida: el orden en que vengan no cambia nada.
                var suyo = $"{Departamentos}{Huella(departamento.Departamento)}.";
                Sumar(partidas, suyo + "venta", departamento.VentaCentavos);
                Sumar(partidas, suyo + "costo", departamento.CostoCentavos);
            }
        }
        if (corte.CobradoEnEleventa is { } eleventa)
        {
            partidas["eleventa.tickets"] = eleventa.Tickets;
            partidas["eleventa.cobrado"] = eleventa.TotalCentavos;
        }
        return partidas;
    }

    /// <summary>
    /// Los nombres de las partidas que no coinciden entre las de la tienda y las del central: las que tienen otro número y las que
    /// solo están en un lado. Un nombre que este programa no conoce se dice como <see cref="Desconocida"/>. En orden, sin repetir.
    /// </summary>
    public static IReadOnlyList<string> Distintas(IReadOnlyDictionary<string, long> deLaTienda, IReadOnlyDictionary<string, long> delCentral)
    {
        var distintas = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var (nombre, numero) in delCentral)
            if (!deLaTienda.TryGetValue(nombre, out var suyo) || suyo != numero)
                distintas.Add(EsDeEstePrograma(nombre) ? nombre : Desconocida);
        foreach (var nombre in deLaTienda.Keys)
            if (!delCentral.ContainsKey(nombre))
                distintas.Add(EsDeEstePrograma(nombre) ? nombre : Desconocida);
        return [.. distintas];
    }

    /// <summary>Si es el nombre de una partida de este programa: una fija, la de un turno o la de un departamento.</summary>
    public static bool EsDeEstePrograma(string? nombre) =>
        nombre is not null && (Fijas.ContainsKey(nombre) || nombre == Desconocida
            || FormaDelTurno.Match(nombre) is { Success: true } turno && DeUnTurno.ContainsKey(turno.Groups["que"].Value)
            || FormaDelDepartamento.Match(nombre) is { Success: true } departamento && DeUnDepartamento.ContainsKey(departamento.Groups["que"].Value));

    /// <summary>
    /// Una partida como se le dice a una persona («cobros en efectivo»), sin el Id del turno ni la huella del departamento. La que no
    /// es de este programa, «una partida que este programa no conoce»: su texto no se repite.
    /// </summary>
    public static string EnPalabras(string? nombre)
    {
        if (nombre is not null && Fijas.TryGetValue(nombre, out var fija))
            return fija;
        if (nombre is not null && FormaDelTurno.Match(nombre) is { Success: true } turno && DeUnTurno.TryGetValue(turno.Groups["que"].Value, out var deTurno))
            return deTurno;
        if (nombre is not null && FormaDelDepartamento.Match(nombre) is { Success: true } departamento
            && DeUnDepartamento.TryGetValue(departamento.Groups["que"].Value, out var deDepartamento))
            return deDepartamento;
        return "una partida que este programa no conoce";
    }

    /// <summary>
    /// Los días que no coinciden, en palabras y sin un solo número: «2026-12-03 (cobros en efectivo, lo vendido); 2026-12-02 (…)».
    /// De cada día, a lo más <paramref name="partidasPorDia"/> partidas distintas, y de las demás cuántas son.
    /// </summary>
    public static string EnPalabras(IEnumerable<DiaDistinto> dias, int partidasPorDia = 6) =>
        string.Join("; ", dias.OrderByDescending(d => d.Fecha).Select(d =>
        {
            var palabras = d.Partidas.Select(EnPalabras).Distinct(StringComparer.Ordinal).ToList();
            var dichas = string.Join(", ", palabras.Take(partidasPorDia));
            return palabras.Count == 0 ? $"{d.Fecha:yyyy-MM-dd}"
                : palabras.Count > partidasPorDia ? $"{d.Fecha:yyyy-MM-dd} ({dichas} y {palabras.Count - partidasPorDia} más)"
                : $"{d.Fecha:yyyy-MM-dd} ({dichas})";
        }));

    private static void Sumar(SortedDictionary<string, long> partidas, string nombre, long? numero)
    {
        if (numero is { } n)
            partidas[nombre] = partidas.GetValueOrDefault(nombre) + n;
    }

    /// <summary>La huella del nombre de un departamento: 16 letras y números. El nombre no viaja en el nombre de la partida.</summary>
    private static string Huella(string nombre) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(nombre)).AsSpan(0, 8));

    private static string De<T>(string propiedad) => $"{typeof(T).Name}.{propiedad}";
}
