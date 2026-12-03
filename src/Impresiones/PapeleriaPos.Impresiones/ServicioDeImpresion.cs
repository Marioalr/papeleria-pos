using PapeleriaPos.Nucleo;

namespace PapeleriaPos.Impresiones;

/// <summary>
/// Una o varias impresiones marcadas como un servicio (2026-11-28; docs/propuestas/servicios-en-las-impresiones.md): una CURP, un recibo de CFE,
/// «otro servicio» (una cita, una actualización, una transcripción). Los <b>registrados</b> (CURP, RECIBO, ACTA: los que tienen producto) se
/// cobran con su producto, en su propia línea del ticket, como en eleventa (el dueño, 2026-12-02; <see cref="ServiciosConSuProducto"/>); los
/// demás (o si su producto no está), en la línea «Impresiones», como siempre, y a eleventa como IMP. Lo que se cobró queda en las impresiones
/// (repartido entre ellas) y aquí, con lo que costaba imprimirlas, para ver en unos meses cuántos servicios se hicieron, cuánto se cobraron y
/// cómo eran sus documentos.
/// </summary>
public class ServicioDeImpresion
{
    public const int LargoNota = 120;

    /// <summary>Lo más que se cobra por un servicio ($10,000): más es un error de dedo.</summary>
    public const long MaximoCentavos = 1_000_000;

    /// <summary>Cuántas impresiones a la vez en un servicio.</summary>
    public const int MaximoImpresiones = 50;

    public Guid Id { get; set; } = Ids.Nuevo();
    public Guid SucursalId { get; set; }

    /// <summary>La de <see cref="ServiciosReconocidos"/> («curp», «recibo-cfe») u «otro».</summary>
    public required string Clave { get; set; }

    /// <summary>Como se llamaba al marcarlo («CURP», «Otro servicio»).</summary>
    public required string Nombre { get; set; }

    /// <summary>Lo que escribió el cajero («registro de cita»); en «otro servicio», lo que se hizo.</summary>
    public string? Nota { get; set; }

    /// <summary>Lo que se cobró en total, con la impresión incluida.</summary>
    public long CobradoCentavos { get; set; }

    /// <summary>Lo que costaba imprimir sus impresiones (la suma de sus precios de impresión) al marcarlo.</summary>
    public long PrecioImpresionCentavos { get; set; }

    /// <summary>Lo que sugería F2 por el nombre (la clave), para ver qué tanto acierta; vacío si no sugería nada.</summary>
    public string? Sugerido { get; set; }

    public Guid UsuarioId { get; set; }
    public DateTime MarcadoUtc { get; set; }

    /// <summary>
    /// Reparte lo cobrado entre las impresiones, en proporción a su precio de impresión (todas en cero: por partes iguales); lo que sobra del
    /// redondeo, a la primera. La suma es siempre <paramref name="cobradoCentavos"/>.
    /// </summary>
    public static long[] Repartir(long cobradoCentavos, IReadOnlyList<long> preciosDeImpresion)
    {
        var partes = new long[preciosDeImpresion.Count];
        if (partes.Length == 0)
            return partes;
        var total = preciosDeImpresion.Sum(p => Math.Max(0, p));
        for (var i = 0; i < partes.Length; i++)
            partes[i] = total > 0 ? (long)((Int128)cobradoCentavos * Math.Max(0, preciosDeImpresion[i]) / total) : cobradoCentavos / partes.Length;
        partes[0] += cobradoCentavos - partes.Sum();
        return partes;
    }
}

/// <summary>
/// Un trabajo de Control Print, traído a la base del POS solo para consultar (2026-11-28): el concentrado de lo que imprimió la tienda antes del
/// módulo, para sumarlo con lo de ahora (los servicios reconocidos por el nombre, sus hojas y su precio). Sale de una recopilación
/// (<c>recopilar-control-print</c>) con <c>importar-historial-control-print</c>; nunca se cobra ni sale en F2, y Control Print no se toca.
/// </summary>
public class TrabajoHistorialControlPrint
{
    public Guid Id { get; set; } = Ids.Nuevo();
    public Guid SucursalId { get; set; }

    /// <summary>Su número en Control Print (#2481).</summary>
    public long TrabajoId { get; set; }

    /// <summary>Con el número, lo identifica (Control Print reinstalado repite números).</summary>
    public DateTime DetectadoUtc { get; set; }

    public required string Documento { get; set; }

    /// <summary>
    /// «Impresión N» en el central (paso 3b): el consecutivo del día en la sucursal de los trabajos de Control Print, el mismo que
    /// el de su cobro (<see cref="TrabajoControlPrintCobrado.NumeroDelDia"/>). Se fija al registrarlo y ya no cambia.
    /// </summary>
    public int? NumeroDelDia { get; set; }

    /// <summary>
    /// El día (hora de México) del contador que dio <see cref="NumeroDelDia"/>: se guarda con él para que el central no lo vuelva a
    /// calcular de la hora (revisión del PR #286). Vacío mientras no tiene número.
    /// </summary>
    public DateOnly? DiaDelNumero { get; set; }

    public required string Pc { get; set; }

    /// <summary>La cola de Windows en que se imprimió.</summary>
    public string? Cola { get; set; }

    /// <summary>Como lo dice Control Print: Impreso, Detectado, Cancelado.</summary>
    public required string Estado { get; set; }

    public int Paginas { get; set; }
    public int Copias { get; set; }
    public int Caras { get; set; }
    public int CarasColor { get; set; }
    public int Hojas { get; set; }
    public string? Tamano { get; set; }
    public string? TipoPapel { get; set; }

    /// <summary>Lo que se cobraba (su precio, o el puesto a mano).</summary>
    public long PrecioCentavos { get; set; }

    public long CostoCentavos { get; set; }

    /// <summary>Como lo dice Control Print: PorCobrar, Cobrado, NoVendido (casi todo se cobraba en eleventa: «por cobrar» allá).</summary>
    public required string Cobro { get; set; }

    public DateTime ImportadoUtc { get; set; }
}
