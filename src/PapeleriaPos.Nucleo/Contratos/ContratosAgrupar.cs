namespace PapeleriaPos.Nucleo.Contratos;

/// <summary>
/// «Mover a otro producto…» de la ficha (terminar el puente con eleventa, docs/propuestas/puente-terminacion.md, sección 2): agrupar una
/// variante en otro producto, o separarla en uno nuevo.
/// </summary>
/// <param name="ProductoDestinoId">El producto al que se mueve; vacío: a uno nuevo («A un producto nuevo», separar).</param>
/// <param name="Nombre">
/// Al mover, cómo se llamará la variante en su nuevo producto; al separar, el nombre del producto nuevo. Vacío: lo que propone el POS
/// (lo dice la vista).
/// </param>
public sealed record SolicitudMoverVariante(Guid UsuarioId, Guid SucursalId, Guid VarianteId, Guid? ProductoDestinoId, string? Nombre = null);

/// <summary>Un producto al que se puede mover una variante: un renglón de la búsqueda de siempre (cualquiera de sus variantes lleva a él).</summary>
public sealed record DestinoParaMoverDto(Guid VarianteId, Guid ProductoId, string Descripcion, string? Codigo, long PrecioCentavos, decimal? Existencia);

/// <summary>Lo que toma del producto de destino y cambia (al mover), o lo que copia del de origen (al separar: <paramref name="Ahora"/> vacío).</summary>
public sealed record CambioAlMoverDto(string Que, string? Ahora, string Queda);

/// <summary>La confirmación de «Mover a otro producto…», antes de hacerlo: con un solo Enter se mueve con el nombre escrito.</summary>
/// <param name="Nombre">Cómo se llama hoy la variante, completa («Cuaderno ejemplo 100 hojas blanco»).</param>
/// <param name="Origen">El nombre de su producto de hoy.</param>
/// <param name="Destino">El nombre del producto al que va; vacío al separar.</param>
/// <param name="Propuesto">Lo que propone el POS: cómo se llamará la variante ahí o, al separar, el producto nuevo.</param>
/// <param name="Toma">Al mover, lo que toma del destino y cambia; al separar, lo que el producto nuevo copia del de origen.</param>
/// <param name="Notas">Lo demás, en renglones: lo que se lleva, lo que no cambia, el producto que queda vacío, las promociones y eleventa.</param>
public sealed record VistaDeMoverDto(Guid VarianteId, string Nombre, string Origen, string? Destino, string Propuesto,
    IReadOnlyList<CambioAlMoverDto> Toma, IReadOnlyList<string> Notas);

/// <summary>Cómo quedó: el producto donde quedó la variante (la ficha lo abre) y lo que se dice arriba.</summary>
public sealed record VarianteMovidaDto(Guid ProductoId, string Aviso);
