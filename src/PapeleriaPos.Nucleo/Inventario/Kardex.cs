using PapeleriaPos.Nucleo.Catalogo;

namespace PapeleriaPos.Nucleo.Inventario;

/// <summary>Crea los movimientos del kardex con sus reglas. Las cantidades se pasan positivas; el signo lo pone el tipo.</summary>
public static class Kardex
{
    /// <summary>Una entrada lleva su costo real (el de la compra, el del traspaso, el del conteo inicial).</summary>
    public static MovimientoInventario Entrada(
        Guid sucursalId, Variante variante, TipoMovimiento tipo, Cantidad cantidad, long costoCentavos,
        DateTime fechaUtc, string? motivo = null, string? documentoTipo = null, Guid? documentoId = null)
    {
        if (!tipo.PuedeEntrar())
            throw new ArgumentException($"Un movimiento de tipo {tipo} no puede ser entrada.", nameof(tipo));
        if (costoCentavos < 0)
            throw new ArgumentOutOfRangeException(nameof(costoCentavos), "El costo de una entrada no puede ser negativo.");
        Validar(variante, tipo, cantidad, fechaUtc, motivo);

        return new MovimientoInventario
        {
            SucursalId = sucursalId,
            VarianteId = variante.Id,
            FechaUtc = fechaUtc,
            Tipo = tipo,
            Cantidad = cantidad,
            CostoCentavos = costoCentavos,
            Motivo = motivo,
            DocumentoTipo = documentoTipo,
            DocumentoId = documentoId,
        };
    }

    /// <summary>
    /// Una salida lleva el costo promedio de la sucursal por la cantidad. Sin existencia (se permite vender sin ella),
    /// usa el último costo conocido.
    /// </summary>
    public static MovimientoInventario Salida(
        Guid sucursalId, Variante variante, TipoMovimiento tipo, Cantidad cantidad, Existencia existencia,
        long ultimoCostoCentavos, DateTime fechaUtc, string? motivo = null, string? documentoTipo = null,
        Guid? documentoId = null)
    {
        if (!tipo.PuedeSalir())
            throw new ArgumentException($"Un movimiento de tipo {tipo} no puede ser salida.", nameof(tipo));
        if (existencia.SucursalId != sucursalId || existencia.VarianteId != variante.Id)
            throw new ArgumentException("La existencia es de otra sucursal o variante.", nameof(existencia));
        Validar(variante, tipo, cantidad, fechaUtc, motivo);

        return new MovimientoInventario
        {
            SucursalId = sucursalId,
            VarianteId = variante.Id,
            FechaUtc = fechaUtc,
            Tipo = tipo,
            Cantidad = -cantidad,
            CostoCentavos = -CostoDeSalida(existencia, cantidad, ultimoCostoCentavos),
            Motivo = motivo,
            DocumentoTipo = documentoTipo,
            DocumentoId = documentoId,
        };
    }

    /// <summary>
    /// Costo promedio × cantidad, redondeado al centavo. Si sale todo lo que hay, sale todo el valor y el inventario
    /// queda en cero exacto. Sin valor, el promedio no dice nada: el último costo, como sin existencia.
    /// </summary>
    public static long CostoDeSalida(Existencia existencia, Cantidad cantidad, long ultimoCostoCentavos)
    {
        if (existencia.Cantidad.EsPositiva && existencia.CostoCentavos > 0)
            return Redondeo.Dividir((Int128)existencia.CostoCentavos * cantidad.Milesimas, existencia.Cantidad.Milesimas);
        return cantidad.Importe(ultimoCostoCentavos);
    }

    /// <summary>
    /// Lo que entra con la existencia en cero o negativa (se vendió sin existencia) cruza el cero: lo que queda vale lo que costó
    /// lo que entró, no la suma con lo que faltaba, que se valuó a otro costo. Con −10 a $10 y 12 que llegan a $20 quedan 2 a $20,
    /// no 2 a $70; y a $7, 2 a $7, no a −$8. Lo mismo cuando había existencia positiva sin valor (entró a costo $0 por no saberse
    /// el costo, auditoría 2, A13-54): al entrar mercancía con costo real, la existencia previa no promedia con $0 sino que toma
    /// el costo unitario de lo que entró. El kardex solo se suma: la corrección es otro renglón, de cantidad cero, del mismo
    /// documento. Vacío si no hace falta. Lo mismo arregla una existencia que ya quedó con su valor en negativo.
    /// </summary>
    public static MovimientoInventario? CorreccionAlEntrar(Existencia antes, MovimientoInventario entrada)
    {
        if (!entrada.Cantidad.EsPositiva || (antes.Cantidad.EsPositiva && antes.CostoCentavos > 0))
            return null;
        var queda = antes.Cantidad + entrada.Cantidad;
        var correccion = Redondeo.Dividir((Int128)entrada.CostoCentavos * queda.Milesimas, entrada.Cantidad.Milesimas) - (antes.CostoCentavos + entrada.CostoCentavos);
        var motivo = antes.Cantidad.EsPositiva && antes.CostoCentavos == 0
            ? "Corrige el valor: entró mercancía con la existencia anterior sin valor."
            : "Corrige el valor: entró mercancía con la existencia en negativo, a otro costo.";
        return Correccion(entrada, correccion, motivo);
    }

    /// <summary>
    /// Lo que sale de una existencia sin valor (vino de eleventa a costo $0 y después le capturaron el costo) o con su valor en negativo:
    /// el ticket lleva el último costo, pero el valor no baja de cero, o saldrían un costo promedio negativo y un margen arriba de 100 %.
    /// Queda en cero; si la salida cruza el cero, lo que falta queda a ese costo, como sin existencia. Vacío si no hace falta.
    /// </summary>
    public static MovimientoInventario? CorreccionAlSalir(Existencia antes, MovimientoInventario salida)
    {
        if (salida.Cantidad.Milesimas >= 0 || !antes.Cantidad.EsPositiva || antes.CostoCentavos > 0)
            return null;
        var queda = antes.Cantidad + salida.Cantidad;
        var debeValer = queda.EsPositiva ? 0 : Redondeo.Dividir((Int128)salida.CostoCentavos * queda.Milesimas, salida.Cantidad.Milesimas);
        return Correccion(salida, debeValer - (antes.CostoCentavos + salida.CostoCentavos), "Corrige el valor: salió mercancía de una existencia sin valor.");
    }

    private static MovimientoInventario? Correccion(MovimientoInventario de, long costoCentavos, string motivo) =>
        costoCentavos == 0 ? null : new MovimientoInventario
        {
            SucursalId = de.SucursalId,
            VarianteId = de.VarianteId,
            FechaUtc = de.FechaUtc,
            Tipo = TipoMovimiento.Ajuste,
            CostoCentavos = costoCentavos,
            Motivo = motivo,
            DocumentoTipo = de.DocumentoTipo,
            DocumentoId = de.DocumentoId,
        };

    private static void Validar(Variante variante, TipoMovimiento tipo, Cantidad cantidad, DateTime fechaUtc, string? motivo)
    {
        if (!cantidad.EsPositiva)
            throw new ArgumentOutOfRangeException(nameof(cantidad), "La cantidad debe ser positiva; el signo lo pone el tipo.");
        if (!variante.AdmiteCantidad(cantidad))
            throw new ArgumentException($"Una variante por {variante.UnidadBase} no admite la cantidad {cantidad}.", nameof(cantidad));
        if (fechaUtc.Kind != DateTimeKind.Utc)
            throw new ArgumentException("La fecha debe estar en UTC.", nameof(fechaUtc));
        if (tipo.RequiereMotivo() && string.IsNullOrWhiteSpace(motivo))
            throw new ArgumentException($"Un movimiento de tipo {tipo} requiere motivo.", nameof(motivo));
    }
}
