using System.Globalization;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Ventas;

namespace PapeleriaPos.Nucleo.Contratos;

/// <summary>El ticket de una venta cobrada. Lo arman igual el servicio y la caja sin conexión.</summary>
public static class ArmadoTicket
{
    /// <param name="presentacion">Nombre de una presentación y si es la base (las que no, salen entre paréntesis).</param>
    /// <param name="cliente">
    /// El cliente registrado del ticket, si hay: sale su nombre, sin sus privilegios («descuento 10 % · mayoreo siempre» es cosa
    /// de la caja; lo que se ahorró ya sale bajo cada producto; dueño, 2026-11-21, por revisar).
    /// </param>
    public static TicketDto Desde(
        Venta v, string caja, string cajero, Func<Guid, (string Nombre, bool EsBase)?> presentacion, IReadOnlyList<string> encabezado,
        IReadOnlyList<string> pie, LogoTicketDto? logo, ClienteRegistradoDto? cliente = null, CreditoTicketDto? credito = null)
    {
        var lineas = v.Lineas.Select(l =>
        {
            var descripcion = l.PresentacionId is { } pid && presentacion(pid) is { EsBase: false } p ? $"{l.Descripcion} ({p.Nombre})" : l.Descripcion;
            return new LineaTicketDto(CantidadTexto(l, esBase: descripcion == l.Descripcion), descripcion, l.PrecioEnElTicketCentavos, l.ImporteCentavos,
                // El porcentaje del descuento, también del que se dio en pesos (dueño, 2026-11-22): «Descuento 8.3 %  -$5.00».
                l.DescuentoCentavos, l.DescuentoCentavos > 0 ? PorcentajeDelDescuento.DeLinea(l) : null,
                l.AhorroMayoreoCentavos, l.MayoreoDesde is not { } desde ? null
                    : l.MayoreoDeCliente ? "Mayoreo de cliente"
                    : $"Mayoreo desde {MayoreoTexto(desde, l.Unidad, esBase: descripcion == l.Descripcion)}",
                // La promoción (fase 3), como se llamaba al cobrar: la reimpresión dice lo mismo aunque después cambie o termine.
                l.AhorroPromocionCentavos, l.TienePromocion ? l.Promocion : null);
        }).ToList();

        return new TicketDto(v.FolioTexto!, HoraMexico.ALocal(v.PagadaUtc!.Value), caja, cajero, lineas, v.NumeroDeArticulos, v.TotalCentavos,
            v.IvaCentavos,
            v.Cobros.OrderBy(c => c.Forma).Select(c => new CobroTicketDto(c.Forma, c.MontoCentavos, c.RecibidoCentavos, c.CambioCentavos, c.Referencia)).ToList(),
            encabezado, pie, logo, v.Id, v.RedondeoCentavos, cliente?.Nombre, credito,
            Nota: v.Nota);
    }

    /// <summary>"Escuela Benito Juárez (descuento 10 % · mayoreo siempre)", o solo el nombre si no tiene privilegios de venta.</summary>
    public static string ClienteTexto(ClienteRegistradoDto cliente) => ClienteTexto(cliente.Nombre, cliente.TextoPrivilegios());

    private static string ClienteTexto(string nombre, string privilegios) => privilegios.Length > 0 ? $"{nombre} ({privilegios})" : nombre;

    /// <summary>"12" piezas (o "12 pzas" en un paquete, para no confundirlas con paquetes); "10 m", "5 kg", "2 l" a granel.</summary>
    public static string MayoreoTexto(Cantidad desde, UnidadBase unidad, bool esBase)
    {
        var numero = desde.EnUnidades.ToString("#,##0.###", CultureInfo.InvariantCulture);
        return unidad switch
        {
            UnidadBase.Metro => $"{numero} m",
            UnidadBase.Kilogramo => $"{numero} kg",
            UnidadBase.Litro => $"{numero} l",
            _ => esBase ? numero : $"{numero} pzas",
        };
    }

    /// <summary>"2" piezas; "1.5 m", "0.25 kg", "0.5 l" a granel.</summary>
    public static string CantidadTexto(VentaLinea l, bool esBase)
    {
        var numero = l.Cantidad.EnUnidades.ToString("0.###", CultureInfo.InvariantCulture);
        if (!esBase)
            return numero;
        return l.Unidad switch
        {
            UnidadBase.Metro => $"{numero} m",
            UnidadBase.Kilogramo => $"{numero} kg",
            UnidadBase.Litro => $"{numero} l",
            _ => numero,
        };
    }
}
